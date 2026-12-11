using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Lãi lỗ theo bộ phận / kênh / khu vực — theo mã thống kê gắn trên bút toán, phân bổ chi phí chung (báo cáo quản trị, không ghi sổ).</summary>
public static class SegmentProfitEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/reports").RequireAuthorization().CompanyScope();

        // level: leaf = từng mã gắn trên bút toán; top = gộp lên mã gốc (cấp 1) của cây mã thống kê.
        // common: nhóm TK chi phí chung phân bổ (mặc định 641, 642); basis: revenue | gross | cogs | equal | none.
        g.MapGet("/segment-profit", async (HttpContext ctx, Db db, DateTime from, DateTime to, string? level, string? basis, string? common) =>
        {
            if (to < from) throw new ErpException("Đến ngày phải sau từ ngày.");
            var companyId = ctx.CompanyId();
            var top = level == "top";
            var commonGroups = (common ?? "641,642").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(x => SegmentProfitRules.Items.Any(i => !i.Income && i.Group == x)).ToList();
            await using var conn = await db.OpenAsync();
            var codes = (await conn.QueryAsync<(int Id, string Code, string Name, int? ParentId)>(
                "select id, code, name, parent_id from stat_codes where company_id = @companyId", new { companyId })).ToDictionary(c => c.Id);
            int Root(int id)
            {
                var seen = new HashSet<int>();
                while (codes.TryGetValue(id, out var c) && c.ParentId is int p && codes.ContainsKey(p) && seen.Add(id)) id = p;
                return id;
            }
            // Kết chuyển cuối kỳ (KC) chuyển số dư sang 911 — không phải phát sinh doanh thu / chi phí.
            var raw = await conn.QueryAsync<(int? Seg, string Grp, decimal Debit, decimal Credit)>("""
                select stat_code_id, left(account, 3), sum(debit), sum(credit)
                from ledger_entries
                where company_id = @companyId and posting_date between @from::date and @to::date and voucher_type <> 'KC'
                  and left(account, 3) in ('511', '521', '632', '515', '635', '641', '642', '711', '811')
                group by 1, 2
                """, new { companyId, from = from.Date, to = to.Date });
            var amounts = raw.Select(r => new SegmentAmount(r.Seg is int s ? (top ? Root(s) : s) : null, r.Grp, r.Debit, r.Credit))
                .GroupBy(a => (a.Segment, a.Group)).Select(x => new SegmentAmount(x.Key.Segment, x.Key.Group, x.Sum(a => a.Debit), x.Sum(a => a.Credit)))
                .ToList();
            var segments = amounts.Where(a => a.Segment is not null).Select(a => a.Segment!.Value).Distinct()
                .OrderBy(id => codes.TryGetValue(id, out var c) ? c.Code : "", StringComparer.Ordinal).ToList();
            var r = SegmentProfitRules.Build(amounts, segments, basis ?? "revenue", commonGroups);
            return Results.Ok(new
            {
                columns = segments.Select(id => new { id, code = codes.TryGetValue(id, out var c) ? c.Code : "?", name = codes.TryGetValue(id, out var n) ? n.Name : "" }),
                lines = r.Lines.Select(l => new { key = l.Key, name = l.Name, is_total = l.IsTotal, values = l.Values, unassigned = l.Unassigned, total = l.Total }),
                common_pool = r.CommonPool, common_groups = commonGroups, basis = r.Basis, notes = r.Notes,
            });
        }).RequirePerm(Perm.ReportView);
    }
}
