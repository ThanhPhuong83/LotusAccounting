using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Hồ sơ khách hàng 360° (229): thông tin, chỉ số (doanh số, công nợ, phân hạng như màn Phân hạng khách hàng), người liên hệ và dòng thời gian gộp
/// chứng từ, đơn hàng, hợp đồng, bảo hành, nhắc nợ (cần quyền tương ứng) với cơ hội, hoạt động chăm sóc, phiếu yêu cầu, khách tiềm năng đã chuyển
/// (theo phạm vi CRM 227). Nguồn không có quyền được báo trong <c>hidden</c>, không lộ số liệu.
/// </summary>
public static class Crm360Endpoints
{
    public sealed class Item
    {
        public DateTime At { get; set; }
        public string Kind { get; set; } = "";
        public string? RefType { get; set; }
        public long? RefId { get; set; }
        public string Title { get; set; } = "";
        public string? Detail { get; set; }
        public decimal? Amount { get; set; }
        public string? Status { get; set; }
        public string? UserName { get; set; }
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/crm/customers").RequireAuthorization().CompanyScope();

        g.MapGet("/{id:int}/360", async (HttpContext ctx, Db db, int id, int? months) =>
        {
            var m = Customer360Rules.Months(months);
            var companyId = ctx.CompanyId();
            var today = DateTime.Today;
            var from = today.AddMonths(-m).AddDays(1);
            await using var conn = await db.OpenAsync();
            var partner = await conn.QuerySingleOrDefaultAsync("""
                select p.id, p.code, p.name, p.tax_code, p.address, p.phone, p.email, p.contact_person, p.is_customer, p.is_supplier, p.is_active,
                       pg.name as group_name, p.credit_limit, p.payment_terms_days
                from partners p left join partner_groups pg on pg.id = p.group_id where p.id = @id and p.company_id = @companyId
                """, new { id, companyId }) ?? throw new ErpException("Không tìm thấy khách hàng.", 404);
            var vis = await CrmScope.VisibleAsync(conn, ctx);
            var p = new { companyId, id, from, vis, me = ctx.UserId() };
            var canVoucher = ctx.User.HasPerm(Perm.VoucherView);
            var canReport = ctx.User.HasPerm(Perm.ReportView);
            var hidden = new List<string>();
            var items = new List<Item>();

            if (canVoucher)
            {
                var vs = await conn.QueryAsync("""
                    select v.voucher_date::timestamp as at, v.voucher_type, v.id, v.voucher_no, v.description, v.total_amount_vnd, v.status, v.price_only, u.full_name
                    from vouchers v left join users u on u.id = v.created_by
                    where v.company_id = @companyId and v.partner_id = @id and v.voucher_date >= @from::date
                    order by v.voucher_date desc, v.id desc limit 400
                    """, p);
                items.AddRange(vs.Select(v => new Item
                {
                    At = v.at, Kind = "voucher", RefType = v.voucher_type, RefId = v.id, Title = $"{Customer360Rules.VoucherName((string)v.voucher_type, (bool)v.price_only)} {v.voucher_no}",
                    Detail = v.description, Amount = v.total_amount_vnd, Status = v.status, UserName = v.full_name,
                }));
                var os = await conn.QueryAsync("""
                    select o.order_date::timestamp as at, o.kind, o.id, o.order_no, o.description, round(o.total_amount * coalesce(o.exchange_rate, 1), 0) as amount, o.status, u.full_name
                    from orders o left join users u on u.id = o.created_by
                    where o.company_id = @companyId and o.partner_id = @id and o.order_date >= @from::date
                    order by o.order_date desc, o.id desc limit 400
                    """, p);
                items.AddRange(os.Select(o => new Item
                {
                    At = o.at, Kind = "order", RefType = o.kind, RefId = o.id, Title = $"{Customer360Rules.OrderName((string)o.kind)} {o.order_no}", Detail = o.description,
                    Amount = o.amount, Status = o.status, UserName = o.full_name,
                }));
                var cs = await conn.QueryAsync("""
                    select coalesce(c.sign_date, c.start_date, c.created_at::date)::timestamp as at, c.id, c.code, c.name, c.value, c.status
                    from contracts c where c.company_id = @companyId and c.partner_id = @id and coalesce(c.sign_date, c.start_date, c.created_at::date) >= @from::date
                    limit 200
                    """, p);
                items.AddRange(cs.Select(c => new Item { At = c.at, Kind = "contract", RefId = c.id, Title = $"Hợp đồng {c.code}", Detail = c.name, Amount = c.value, Status = c.status }));
                var ws = await conn.QueryAsync("""
                    select w.received_date::timestamp as at, w.id, w.claim_no, w.issue, w.status, w.kind
                    from warranty_claims w where w.company_id = @companyId and w.partner_id = @id and w.received_date >= @from::date
                    limit 200
                    """, p);
                items.AddRange(ws.Select(w => new Item { At = w.at, Kind = "warranty", RefType = w.kind, RefId = w.id, Title = $"Phiếu bảo hành / sửa chữa {w.claim_no}", Detail = w.issue, Status = w.status }));
            }
            else hidden.Add("voucher");

            if (canReport)
            {
                var rs = await conn.QueryAsync("""
                    select r.sent_at as at, r.id, r.overdue_amount, r.status, r.to_address, coalesce(u.full_name, 'Tự động') as full_name
                    from debt_reminders r left join users u on u.id = r.sent_by
                    where r.company_id = @companyId and r.partner_id = @id and r.account like '131%' and r.sent_at >= @from
                    limit 100
                    """, p);
                items.AddRange(rs.Select(r => new Item
                {
                    At = r.at, Kind = "reminder", RefId = r.id, Title = "Email nhắc nợ quá hạn", Detail = r.to_address, Amount = r.overdue_amount, Status = r.status, UserName = r.full_name,
                }));
            }
            else hidden.Add("reminder");

            var opps = (await conn.QueryAsync($"""
                select o.id, o.code, o.name, o.stage, coalesce(s.name, o.stage) as stage_name, o.expected_value, o.probability, o.created_at, o.closed_at, o.lost_reason,
                       u.full_name
                from crm_opportunities o left join crm_stages s on s.pipeline_id = o.pipeline_id and s.code = o.stage left join users u on u.id = o.owner_id
                where o.company_id = @companyId and o.partner_id = @id and {CrmScope.Opp}
                """, p)).ToList();
            foreach (var o in opps)
            {
                if (o.created_at >= from)
                    items.Add(new Item { At = o.created_at, Kind = "opportunity", RefId = o.id, Title = $"Cơ hội {o.code}: {o.name}", Detail = "Giai đoạn: " + o.stage_name,
                        Amount = o.expected_value, Status = o.stage, UserName = o.full_name });
                DateTime? closedAt = o.closed_at;
                string stage = o.stage;
                if (closedAt is DateTime closed && closed >= from && stage is "won" or "lost")
                    items.Add(new Item { At = closed, Kind = "opportunity", RefId = o.id, Title = (o.stage == "won" ? "Thắng cơ hội " : "Mất cơ hội ") + o.code,
                        Detail = o.stage == "lost" ? o.lost_reason : o.name, Amount = o.expected_value, Status = o.stage, UserName = o.full_name });
            }
            var acts = await conn.QueryAsync($"""
                select coalesce(a.due_at, a.created_at) as at, a.id, a.kind, a.subject, a.note, a.done, a.opportunity_id, u.full_name, ct.full_name as contact_name
                from crm_activities a left join users u on u.id = a.user_id left join crm_contacts ct on ct.id = a.contact_id
                where a.company_id = @companyId and a.partner_id = @id and coalesce(a.due_at, a.created_at) >= @from and {CrmScope.Activity}
                order by 1 desc limit 400
                """, p);
            items.AddRange(acts.Select(a => new Item
            {
                At = a.at, Kind = "activity", RefType = a.kind, RefId = a.opportunity_id is null ? null : (long?)a.opportunity_id, Title = a.subject,
                Detail = a.contact_name is null ? a.note : $"Với {a.contact_name}" + (a.note is null ? "" : " — " + a.note), Status = a.done ? "done" : "open", UserName = a.full_name,
            }));
            var cases = await conn.QueryAsync($"""
                select c.received_at, c.resolved_at, c.id, c.code, c.subject, c.status, c.resolution, c.satisfaction, u.full_name
                from crm_cases c left join users u on u.id = c.owner_id
                where c.company_id = @companyId and c.partner_id = @id and {CrmScope.Case} and (c.received_at >= @from or c.resolved_at >= @from)
                limit 400
                """, p);
            foreach (var c in cases)
            {
                if (c.received_at >= from)
                    items.Add(new Item { At = c.received_at, Kind = "case", RefId = c.id, Title = $"Phiếu yêu cầu {c.code}: {c.subject}", Status = c.status, UserName = c.full_name });
                DateTime? resolvedAt = c.resolved_at;
                if (resolvedAt is DateTime r && r >= from)
                    items.Add(new Item { At = r, Kind = "case", RefId = c.id, Title = $"Giải quyết phiếu {c.code}", Detail = c.resolution
                        + (c.satisfaction is null ? "" : $" (hài lòng {c.satisfaction}/5)"), Status = "resolved", UserName = c.full_name });
            }
            var leads = await conn.QueryAsync($"""
                select l.converted_at, l.id, l.code, l.full_name, l.company_name, l.source, u.full_name as owner_name
                from crm_leads l left join users u on u.id = l.owner_id
                where l.company_id = @companyId and l.converted_partner_id = @id and l.converted_at >= @from and {CrmScope.Lead}
                """, p);
            items.AddRange(leads.Select(l => new Item
            {
                At = l.converted_at, Kind = "lead", RefId = l.id, Title = $"Chuyển từ khách tiềm năng {l.code}", Detail = l.source is null ? l.full_name : $"{l.full_name} — nguồn {l.source}",
                UserName = l.owner_name,
            }));

            var timeline = items.OrderByDescending(x => x.At).ThenByDescending(x => x.RefId).Take(Customer360Rules.MaxItems).ToList();

            // Chỉ số: doanh số / công nợ / phân hạng tính như màn Phân hạng khách hàng (12 tháng); cơ hội, phiếu, chăm sóc theo phạm vi CRM.
            var seg = (await CrmExtraEndpoints.SegmentsAsync(conn, companyId, today, 12)).FirstOrDefault(s => s.PartnerId == id);
            var crm = await conn.QuerySingleAsync($"""
                select (select count(*) from crm_opportunities o where o.company_id = @companyId and o.partner_id = @id and o.stage not in ('won', 'lost') and {CrmScope.Opp})::int as open_opps,
                       (select coalesce(sum(round(o.expected_value * o.probability / 100, 0)), 0) from crm_opportunities o
                         where o.company_id = @companyId and o.partner_id = @id and o.stage not in ('won', 'lost') and {CrmScope.Opp}) as weighted,
                       (select count(*) from crm_cases c where c.company_id = @companyId and c.partner_id = @id and c.status in ('new', 'in_progress', 'waiting_customer') and {CrmScope.Case})::int as open_cases,
                       (select count(*) from crm_cases c where c.company_id = @companyId and c.partner_id = @id and c.status in ('new', 'in_progress', 'waiting_customer')
                          and now() > c.resolve_due and {CrmScope.Case})::int as breached_cases,
                       (select max(coalesce(a.due_at, a.created_at)) from crm_activities a where a.company_id = @companyId and a.partner_id = @id and a.done and {CrmScope.Activity}) as last_contact,
                       (select min(a.due_at) from crm_activities a where a.company_id = @companyId and a.partner_id = @id and not a.done and a.due_at is not null and {CrmScope.Activity}) as next_activity,
                       (select round(avg(c.satisfaction), 1) from crm_cases c where c.company_id = @companyId and c.partner_id = @id and c.satisfaction is not null and {CrmScope.Case}) as satisfaction
                """, p);
            var contacts = await conn.QueryAsync("""
                select id, full_name, title, department, phone, mobile, email, birthday, decision_role, is_primary
                from crm_contacts where company_id = @companyId and partner_id = @id and is_active order by is_primary desc, full_name
                """, p);

            return Results.Ok(new
            {
                partner,
                kpi = new
                {
                    revenue_12m = seg?.Revenue, prev_revenue_12m = seg?.PrevRevenue, growth = seg?.Growth, orders_12m = seg?.Orders, avg_order = seg?.AvgOrder,
                    first_date = seg?.FirstDate, last_date = seg?.LastDate, recency_days = seg?.RecencyDays, receivable = seg?.Receivable, segment = seg?.Segment,
                    crm.open_opps, crm.weighted, crm.open_cases, crm.breached_cases, crm.last_contact, crm.next_activity, crm.satisfaction,
                },
                contacts,
                timeline,
                truncated = items.Count > timeline.Count,
                hidden,
                months = m,
            });
        }).RequirePerm(Perm.CrmView);
    }
}
