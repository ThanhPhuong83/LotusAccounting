using Dapper;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Hạng: vip | loyal | new | regular | at_risk | lost | none.</summary>
public sealed record CustomerSegment(int PartnerId, string Code, string Name, string? Phone, string? Email, string? GroupName, DateTime? FirstDate, DateTime? LastDate,
    int? RecencyDays, int Orders, decimal Revenue, decimal PrevRevenue, decimal? Growth, decimal AvgOrder, decimal Receivable, DateTime? LastContact,
    int OpenOpportunities, string Segment);
public sealed record BulkActivityInput(List<int> PartnerIds, string Kind, string Subject, DateTime? DueAt, string? Note);

/// <summary>
/// CRM: phân hạng khách hàng theo hành vi mua (gần nhất, số lần, doanh số), tạo lịch chăm sóc hàng loạt, hiệu quả bán hàng theo người phụ trách,
/// theo nguồn khách và lý do không thành công.
/// </summary>
public static class CrmExtraEndpoints
{
    private sealed record Cust(int Id, string Code, string Name, string? Phone, string? Email, string? GroupName, DateTime? FirstDate, DateTime? LastDate,
        int Orders, decimal Revenue, decimal PrevRevenue, decimal Receivable, DateTime? LastContact, int OpenOpps);

    private static readonly string[] Kinds = ["call", "meeting", "email", "task", "note"];

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/crm").RequireAuthorization().CompanyScope();

        g.MapGet("/customer-segments", async (HttpContext ctx, Db db, DateTime? date, int? months) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await SegmentsAsync(conn, ctx.CompanyId(), (date ?? DateTime.Today).Date, months ?? 12));
        }).RequirePerm(Perm.CrmView);

        g.MapPost("/activities/bulk", async (HttpContext ctx, Db db, BulkActivityInput i) =>
        {
            var companyId = ctx.CompanyId();
            var ids = (i.PartnerIds ?? []).Distinct().ToArray();
            if (ids.Length == 0) throw new ErpException("Chưa chọn khách hàng.");
            if (ids.Length > 500) throw new ErpException("Tối đa 500 khách hàng một lần.");
            if (!Kinds.Contains(i.Kind)) throw new ErpException("Loại hoạt động không hợp lệ.");
            var subject = (i.Subject ?? "").Trim();
            if (subject.Length is 0 or > 250) throw new ErpException("Nội dung 1–250 ký tự.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var ok = await conn.ExecuteScalarAsync<int>("select count(*) from partners where company_id = @companyId and id = any(@ids)", new { companyId, ids }, tx);
            if (ok != ids.Length) throw new ErpException("Có khách hàng không thuộc đơn vị đang làm việc.");
            var n = await conn.ExecuteAsync("""
                insert into crm_activities(company_id, partner_id, kind, subject, due_at, done, note, user_id)
                select @companyId, unnest(@ids), @Kind, @subject, @DueAt, false, @note, @u
                """, new { companyId, ids, i.Kind, subject, i.DueAt, note = i.Note?.Trim(), u = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "bulk", "crm-activity", null, $"{n} hoạt động: {subject}");
            await tx.CommitAsync();
            return Results.Ok(new { created = n });
        }).RequirePerm(Perm.CrmEdit);

        g.MapGet("/performance", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            // Phạm vi CRM (227): không có crm.all → chỉ số liệu của mình và nhóm mình quản lý.
            var p = new { companyId, from = from.Date, to = to.Date.AddDays(1), vis = await CrmScope.VisibleAsync(conn, ctx), me = ctx.UserId() };
            var owners = await conn.QueryAsync("""
                with o as (select * from crm_opportunities o where company_id = @companyId and (@vis::int[] is null or o.owner_id = any(@vis) or (o.owner_id is null and o.created_by = @me)))
                select coalesce(u.full_name, '(Chưa giao)') as owner_name, o.owner_id,
                       count(*) filter (where o.created_at >= @from and o.created_at < @to) as created,
                       count(*) filter (where o.stage = 'won' and o.closed_at >= @from and o.closed_at < @to) as won,
                       count(*) filter (where o.stage = 'lost' and o.closed_at >= @from and o.closed_at < @to) as lost,
                       coalesce(sum(o.expected_value) filter (where o.stage = 'won' and o.closed_at >= @from and o.closed_at < @to), 0) as won_value,
                       count(*) filter (where o.stage not in ('won', 'lost')) as open,
                       coalesce(sum(round(o.expected_value * o.probability / 100, 0)) filter (where o.stage not in ('won', 'lost')), 0) as weighted,
                       round(avg(extract(epoch from o.closed_at - o.created_at) / 86400) filter (where o.stage = 'won' and o.closed_at >= @from and o.closed_at < @to), 1) as avg_days,
                       (select count(*) from crm_activities a where a.company_id = @companyId and a.user_id = o.owner_id and a.done
                          and coalesce(a.due_at, a.created_at) >= @from and coalesce(a.due_at, a.created_at) < @to) as activities_done,
                       (select count(*) from crm_activities a where a.company_id = @companyId and a.user_id = o.owner_id and not a.done and a.due_at < now()) as activities_overdue
                from o left join users u on u.id = o.owner_id
                group by o.owner_id, u.full_name order by won_value desc, owner_name
                """, p);
            var sources = await conn.QueryAsync("""
                select coalesce(nullif(trim(source), ''), '(Không ghi nguồn)') as source,
                       count(*) filter (where created_at >= @from and created_at < @to) as created,
                       count(*) filter (where stage = 'won' and closed_at >= @from and closed_at < @to) as won,
                       count(*) filter (where stage = 'lost' and closed_at >= @from and closed_at < @to) as lost,
                       coalesce(sum(expected_value) filter (where stage = 'won' and closed_at >= @from and closed_at < @to), 0) as won_value
                from crm_opportunities o where company_id = @companyId and (@vis::int[] is null or o.owner_id = any(@vis) or (o.owner_id is null and o.created_by = @me)) group by 1 order by won_value desc, created desc
                """, p);
            var reasons = await conn.QueryAsync("""
                select coalesce(nullif(trim(lost_reason), ''), '(Không ghi lý do)') as reason, count(*) as count, coalesce(sum(expected_value), 0) as value
                from crm_opportunities o where company_id = @companyId and stage = 'lost' and closed_at >= @from and closed_at < @to and (@vis::int[] is null or o.owner_id = any(@vis) or (o.owner_id is null and o.created_by = @me))
                group by 1 order by count desc, value desc
                """, p);
            return Results.Ok(new { owners, sources, reasons });
        }).RequirePerm(Perm.CrmView);
    }

    /// <summary>Phân hạng khách hàng (đang dùng) theo hành vi mua đến ngày d, kỳ phân tích m tháng.</summary>
    internal static async Task<List<CustomerSegment>> SegmentsAsync(System.Data.IDbConnection conn, int companyId, DateTime d, int m)
    {
        if (m is < 1 or > 60) throw new ErpException("Số tháng phân tích từ 1 đến 60.");
        var start = d.AddMonths(-m).AddDays(1);
        var prevStart = start.AddMonths(-m);
        var rows = (await conn.QueryAsync<Cust>("""
            with s as (
                select v.partner_id, v.id, v.voucher_type, v.posting_date,
                       sum(t.net_vnd) * case when v.voucher_type = 'TL' then -1 else 1 end as net
                from vouchers v join trade_lines t on t.voucher_id = v.id
                where v.company_id = @companyId and v.status = 'posted' and v.voucher_type in ('HD', 'TL') and v.posting_date <= @d::date
                  and v.partner_id is not null
                group by v.partner_id, v.id, v.voucher_type, v.posting_date
            ), agg as (
                select partner_id,
                       min(posting_date) filter (where voucher_type = 'HD') as first_date,
                       max(posting_date) filter (where voucher_type = 'HD') as last_date,
                       count(*) filter (where voucher_type = 'HD' and posting_date >= @start::date) as orders,
                       coalesce(sum(net) filter (where posting_date >= @start::date), 0) as revenue,
                       coalesce(sum(net) filter (where posting_date >= @prevStart::date and posting_date < @start::date), 0) as prev_revenue
                from s group by partner_id
            ), ar as (
                select partner_id, sum(dc) as bal from (
                    select partner_id, debit - credit as dc from opening_balances where company_id = @companyId and account like '131%'
                    union all
                    select partner_id, debit - credit from ledger_entries where company_id = @companyId and account like '131%' and posting_date <= @d::date
                ) x where partner_id is not null group by partner_id
            )
            select p.id as "Id", p.code as "Code", p.name as "Name", p.phone as "Phone", p.email as "Email", pg.name as "GroupName",
                   a.first_date::timestamp as "FirstDate", a.last_date::timestamp as "LastDate", coalesce(a.orders, 0)::int as "Orders",
                   coalesce(a.revenue, 0) as "Revenue", coalesce(a.prev_revenue, 0) as "PrevRevenue", coalesce(ar.bal, 0) as "Receivable",
                   (select max(coalesce(c.due_at, c.created_at)) from crm_activities c where c.partner_id = p.id and c.done) as "LastContact",
                   (select count(*) from crm_opportunities o where o.partner_id = p.id and o.stage not in ('won', 'lost'))::int as "OpenOpps"
            from partners p left join partner_groups pg on pg.id = p.group_id
            left join agg a on a.partner_id = p.id left join ar on ar.partner_id = p.id
            where p.company_id = @companyId and p.is_customer and p.is_active
            order by coalesce(a.revenue, 0) desc, p.code
            """, new { companyId, d, start, prevStart })).ToList();
        // Ngưỡng VIP: nhóm 20% khách có doanh số cao nhất trong kỳ (trong số khách có doanh số).
        var buyers = rows.Where(r => r.Revenue > 0).Select(r => r.Revenue).OrderByDescending(x => x).ToList();
        var vipCut = buyers.Count == 0 ? decimal.MaxValue : buyers[Math.Max((int)Math.Ceiling(buyers.Count * 0.2) - 1, 0)];
        return rows.Select(r =>
        {
            var recency = r.LastDate is DateTime l ? (d - l).Days : (int?)null;
            var seg = r.LastDate is null ? "none"
                : recency > 180 ? "lost"
                : recency > 90 ? "at_risk"
                : r.FirstDate is DateTime f && (d - f).Days <= 90 ? "new"
                : r.Revenue >= vipCut && r.Revenue > 0 ? "vip"
                : r.Orders >= 4 ? "loyal"
                : "regular";
            return new CustomerSegment(r.Id, r.Code, r.Name, r.Phone, r.Email, r.GroupName, r.FirstDate, r.LastDate, recency, r.Orders, r.Revenue,
                r.PrevRevenue, r.PrevRevenue > 0 ? decimal.Round((r.Revenue - r.PrevRevenue) * 100 / r.PrevRevenue, 1) : null,
                r.Orders > 0 ? decimal.Round(r.Revenue / r.Orders, 0) : 0, r.Receivable, r.LastContact, r.OpenOpps, seg);
        }).ToList();
    }
}
