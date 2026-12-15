using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Quản trị phí (096): danh mục khoản mục phí (cây) và báo cáo chi phí theo khoản mục phí × tháng (sổ cái TK chi phí).</summary>
public static class ExpenseItemEndpoints
{
    internal static readonly CrudSpec Spec = new("/expense-items", "expense_items", "khoản mục phí",
        [
            new("code", "Mã khoản mục phí", Required: true, MaxLength: 30),
            new("name", "Tên khoản mục phí", Required: true, MaxLength: 200),
            new("parent_id", "Khoản mục cha", FieldType.Int),
            new("note", "Ghi chú", MaxLength: 1000),
            new("is_active", "Đang dùng", FieldType.Bool),
        ],
        """
        select e.id, e.code, e.name, e.parent_id, p.code as parent_code, p.name as parent_name, e.note, e.is_active,
               (select count(*) from voucher_lines l where l.expense_item_id = e.id)::int as used
        from expense_items e left join expense_items p on p.id = e.parent_id
        where e.company_id = @company_id order by e.code
        """, Validate);

    private static async Task Validate(IDbConnection conn, int companyId, Dictionary<string, object?> v)
    {
        if (v["parent_id"] is not int parent) return;
        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from expense_items where id = @parent and company_id = @companyId)", new { parent, companyId }))
            throw new ErpException("Khoản mục cha không thuộc đơn vị đang làm việc.");
        // Chặn vòng: khoản mục cha không được là chính nó / khoản mục con của nó (so theo mã, vì lúc thêm mới chưa có id).
        var chain = (await conn.QueryAsync<string>("""
            with recursive up as (
                select id, code, parent_id, 1 as depth from expense_items where id = @parent
                union all select e.id, e.code, e.parent_id, up.depth + 1 from expense_items e join up on e.id = up.parent_id where up.depth < 20
            ) select code from up
            """, new { parent })).ToList();
        if (chain.Contains((string)v["code"]!, StringComparer.OrdinalIgnoreCase)) throw new ErpException("Khoản mục cha không được là chính nó hoặc khoản mục con của nó.");
    }

    private sealed record ItemRow(int Id, string Code, string Name, int? ParentId);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("").RequireAuthorization().CompanyScope();
        SimpleCrud.Map(g, Spec, Perm.CatView, Perm.CatEdit);

        // Chi phí theo khoản mục phí × tháng: phát sinh Nợ − Có trên TK bắt đầu bằng các tiền tố (mặc định 6, 8 — chi phí); khoản mục cha cộng dồn con.
        g.MapGet("/reports/expense-items", async (HttpContext ctx, Db db, DateTime from, DateTime to, string? accounts) =>
        {
            if (from > to) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            var prefixes = (string.IsNullOrWhiteSpace(accounts) ? "6,8" : accounts).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => x + "%").ToArray();
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var items = (await conn.QueryAsync<ItemRow>("select id as \"Id\", code as \"Code\", name as \"Name\", parent_id as \"ParentId\" from expense_items where company_id = @companyId",
                new { companyId })).ToDictionary(x => x.Id);
            var raw = (await conn.QueryAsync<(int? Item, string Month, decimal Amount)>("""
                select expense_item_id, to_char(posting_date, 'YYYY-MM'), sum(debit - credit)
                from ledger_entries where company_id = @companyId and posting_date between @from::date and @to::date and account like any(@prefixes) and voucher_type <> 'KC'
                group by 1, 2 having sum(debit - credit) <> 0
                """, new { companyId, from = from.Date, to = to.Date, prefixes })).ToList();
            var months = new List<string>();
            for (var m = new DateTime(from.Year, from.Month, 1); m <= to; m = m.AddMonths(1)) months.Add(m.ToString("yyyy-MM"));
            // Cộng phát sinh của khoản mục vào chính nó và mọi khoản mục cha.
            var sums = new Dictionary<int, Dictionary<string, decimal>>();
            var own = new Dictionary<int, decimal>();
            decimal unassigned = 0;
            var unassignedBy = new Dictionary<string, decimal>();
            foreach (var r in raw)
            {
                if (r.Item is not int id || !items.ContainsKey(id)) { unassigned += r.Amount; unassignedBy[r.Month] = unassignedBy.GetValueOrDefault(r.Month) + r.Amount; continue; }
                own[id] = own.GetValueOrDefault(id) + r.Amount;
                for (int? cur = id, depth = 0; cur is int c && depth < 20; cur = items[c].ParentId, depth++)
                {
                    var d = sums.TryGetValue(c, out var x) ? x : sums[c] = [];
                    d[r.Month] = d.GetValueOrDefault(r.Month) + r.Amount;
                }
            }
            int Level(int id) { var l = 1; for (var p = items[id].ParentId; p is int pp && l < 20; p = items[pp].ParentId) l++; return l; }
            string Path(int id) { var s = items[id].Code; for (var p = items[id].ParentId; p is int pp && s.Length < 400; p = items[pp].ParentId) s = items[pp].Code + "/" + s; return s; }
            var rows = sums.Keys.OrderBy(Path, StringComparer.Ordinal).Select(id => new
            {
                id, code = items[id].Code, name = items[id].Name, level = Level(id), has_children = items.Values.Any(x => x.ParentId == id),
                total = sums[id].Values.Sum(), own = own.GetValueOrDefault(id), by_month = sums[id],
            }).ToList();
            return Results.Ok(new
            {
                months, rows, unassigned, unassigned_by_month = unassignedBy,
                total = raw.Sum(r => r.Amount),
            });
        }).RequirePerm(Perm.ReportView);
    }
}
