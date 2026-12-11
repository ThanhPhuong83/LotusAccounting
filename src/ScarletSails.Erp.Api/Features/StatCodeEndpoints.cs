using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Mã thống kê (102): danh mục tự đặt (cây) gắn vào dòng chứng từ tiền / phiếu kế toán; báo cáo ở Tổng hợp phát sinh theo mã thống kê.</summary>
public static class StatCodeEndpoints
{
    internal static readonly CrudSpec Spec = new("/stat-codes", "stat_codes", "mã thống kê",
        [
            new("code", "Mã thống kê", Required: true, MaxLength: 30),
            new("name", "Tên mã thống kê", Required: true, MaxLength: 200),
            new("parent_id", "Mã cha", FieldType.Int),
            new("note", "Ghi chú", MaxLength: 1000),
            new("is_active", "Đang dùng", FieldType.Bool),
        ],
        """
        select e.id, e.code, e.name, e.parent_id, p.code as parent_code, p.name as parent_name, e.note, e.is_active,
               (select count(*) from (select l.voucher_id from voucher_lines l where l.stat_code_id = e.id
                                      union select t.voucher_id from trade_lines t where t.stat_code_id = e.id) u)::int as used
        from stat_codes e left join stat_codes p on p.id = e.parent_id
        where e.company_id = @company_id order by e.code
        """, Validate);

    private static async Task Validate(IDbConnection conn, int companyId, Dictionary<string, object?> v)
    {
        if (v["parent_id"] is not int parent) return;
        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from stat_codes where id = @parent and company_id = @companyId)", new { parent, companyId }))
            throw new ErpException("Mã cha không thuộc đơn vị đang làm việc.");
        // Chặn vòng: mã cha không được là chính nó / mã con của nó (so theo mã, vì lúc thêm mới chưa có id).
        var chain = (await conn.QueryAsync<string>("""
            with recursive up as (
                select id, code, parent_id, 1 as depth from stat_codes where id = @parent
                union all select e.id, e.code, e.parent_id, up.depth + 1 from stat_codes e join up on e.id = up.parent_id where up.depth < 20
            ) select code from up
            """, new { parent })).ToList();
        if (chain.Contains((string)v["code"]!, StringComparer.OrdinalIgnoreCase)) throw new ErpException("Mã cha không được là chính nó hoặc mã con của nó.");
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("").RequireAuthorization().CompanyScope();
        SimpleCrud.Map(g, Spec, Perm.CatView, Perm.CatEdit);
    }
}
