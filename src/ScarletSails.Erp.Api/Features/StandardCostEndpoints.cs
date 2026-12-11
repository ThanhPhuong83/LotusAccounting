using System.Data;
using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Giá thành định mức / kế hoạch theo sản phẩm (134): danh mục (một đơn vị sản phẩm theo khoản mục, áp dụng từ ngày) và báo cáo so sánh giá thành thực tế
/// của các tháng đã tính giá thành với định mức.
/// </summary>
public static class StandardCostEndpoints
{
    internal static readonly CrudSpec Spec = new("/standard-costs", "standard_costs", "giá thành định mức",
    [
        new("item_id", "Sản phẩm", FieldType.Int, Required: true),
        new("effective_from", "Áp dụng từ ngày", FieldType.Date, Required: true),
        new("material", "NVL trực tiếp", FieldType.Decimal),
        new("labor", "Nhân công trực tiếp", FieldType.Decimal),
        new("machine", "Máy thi công", FieldType.Decimal),
        new("overhead", "Sản xuất chung", FieldType.Decimal),
        new("note", "Ghi chú", MaxLength: 500),
    ],
    """
    select s.id, s.item_id, i.code as item_code, i.name as item_name, i.unit, s.effective_from, s.material, s.labor, s.machine, s.overhead,
           s.material + s.labor + s.machine + s.overhead as total, s.note,
           not exists(select 1 from standard_costs n where n.company_id = s.company_id and n.item_id = s.item_id
                      and n.effective_from > s.effective_from and n.effective_from <= current_date) and s.effective_from <= current_date as is_current
    from standard_costs s join items i on i.id = s.item_id
    where s.company_id = @company_id order by i.code, s.effective_from desc
    """, Validate);

    private static async Task Validate(IDbConnection conn, int companyId, Dictionary<string, object?> v)
    {
        foreach (var k in new[] { "material", "labor", "machine", "overhead" })
        {
            var a = v[k] as decimal? ?? 0;
            if (a < 0 || decimal.Round(a, 2) != a) throw new ErpException("Giá định mức không âm, tối đa 2 số lẻ.");
            v[k] = a;
        }
        if (new[] { "material", "labor", "machine", "overhead" }.Sum(k => (decimal)v[k]!) == 0) throw new ErpException("Chưa nhập giá định mức của khoản mục nào.");
        var itemType = await conn.ExecuteScalarAsync<string?>("select item_type from items where id = @id and company_id = @companyId",
            new { id = v["item_id"], companyId });
        if (itemType is null) throw new ErpException("Sản phẩm không thuộc đơn vị đang làm việc.");
        if (itemType is not ("finished" or "goods")) throw new ErpException("Giá thành định mức chỉ khai cho thành phẩm / hàng hoá sản xuất.");
        var id = v.TryGetValue("id", out var x) ? x as int? : null;
        if (await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from standard_costs where company_id = @companyId and item_id = @item and effective_from = @d::date and id <> coalesce(@id, 0))
                """, new { companyId, item = v["item_id"], d = v["effective_from"], id }))
            throw new ErpException("Sản phẩm đã có giá định mức áp dụng từ ngày này — sửa dòng đã có.", 409);
    }

    public static void Map(RouteGroupBuilder api)
    {
        SimpleCrud.Map(api.MapGroup("").RequireAuthorization().CompanyScope(), Spec, Perm.CatView, Perm.CatEdit);

        // So sánh giá thành thực tế với định mức: các tháng đã tính giá thành của năm, từng sản phẩm.
        api.MapGroup("/reports").RequireAuthorization().CompanyScope().MapGet("/cost-variance", async (HttpContext ctx, Db db, int year, int? month) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var runs = (await conn.QueryAsync<(int Month, string? Detail)>("""
                select month, detail::text from period_jobs where company_id = @companyId and job = 'costing' and year = @year and (@month::int is null or month = @month)
                order by month
                """, new { companyId, year, month })).ToList();
            var all = (await conn.QueryAsync<StandardCost>("""
                select item_id as "ItemId", effective_from::timestamp as "EffectiveFrom", material as "Material", labor as "Labor", machine as "Machine",
                       overhead as "Overhead"
                from standard_costs where company_id = @companyId
                """, new { companyId })).ToList();
            var items = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit)>(
                "select id, code, name, unit from items where company_id = @companyId", new { companyId })).ToDictionary(x => x.Id);
            var rows = new List<object>();
            foreach (var run in runs)
            {
                if (run.Detail is null) continue;
                using var doc = JsonDocument.Parse(run.Detail);
                if (!doc.RootElement.TryGetProperty("products", out var ps) || ps.ValueKind != JsonValueKind.Array) continue;
                var norms = StandardCosts.Effective(all, new DateTime(year, run.Month, 1).AddMonths(1).AddDays(-1));
                foreach (var grp in ps.EnumerateArray().GroupBy(p => p.GetProperty("item_id").GetInt32()))
                {
                    var qty = grp.Sum(p => p.GetProperty("quantity").GetDecimal());
                    var amount = grp.Sum(p => p.GetProperty("amount").GetDecimal());
                    var n = norms.GetValueOrDefault(grp.Key);
                    var (normAmount, variance, rate) = StandardCosts.Variance(qty, amount, n?.Total);
                    var it = items.GetValueOrDefault(grp.Key);
                    rows.Add(new
                    {
                        month = run.Month, item_id = grp.Key, item_code = it.Code, item_name = it.Name, unit = it.Unit, quantity = qty, amount,
                        unit_cost = qty > 0 ? decimal.Round(amount / qty, 2) : 0, norm_unit = n?.Total, norm_material = n?.Material, norm_labor = n?.Labor,
                        norm_machine = n?.Machine, norm_overhead = n?.Overhead, norm_from = n?.EffectiveFrom, norm_amount = normAmount, variance, rate,
                    });
                }
            }
            return Results.Ok(rows);
        }).RequirePerm(Perm.ReportView);
    }
}
