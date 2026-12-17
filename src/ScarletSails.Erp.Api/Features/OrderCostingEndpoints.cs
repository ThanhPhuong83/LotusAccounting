using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="JobId">Vụ việc có sẵn để gắn; trống = tạo vụ việc mới từ đơn.</param>
public sealed record OrderJobInput(int? JobId);

/// <summary>
/// Đơn đặt hàng bán là đối tượng tập hợp chi phí (129): gắn / tạo vụ việc cho đơn, tổng hợp chi phí – giá thành – doanh thu – lãi gộp theo đơn;
/// gợi ý phương pháp tính giá thành theo số liệu tháng.
/// </summary>
public static class OrderCostingEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/orders").RequireAuthorization().CompanyScope();

        g.MapPost("/{id:int}/job", async (HttpContext ctx, Db db, int id, OrderJobInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var o = await conn.QuerySingleOrDefaultAsync<(string Kind, string OrderNo, string Status, int PartnerId, string PartnerName, string? Description,
                    DateTime OrderDate, DateTime? DeliveryDate, decimal Value, int? JobId)>("""
                select o.kind, o.order_no, o.status, o.partner_id, p.name, o.description, o.order_date::timestamp, o.delivery_date::timestamp,
                       round((o.total_goods - o.total_discount) * o.exchange_rate, 0), o.job_id
                from orders o join partners p on p.id = o.partner_id where o.id = @id and o.company_id = @companyId for update of o
                """, new { id, companyId }, tx);
            if (o.Kind is null) throw new ErpException("Không tìm thấy đơn hàng.", 404);
            if (o.Kind != "SO") throw new ErpException("Chỉ đơn đặt hàng bán làm đối tượng tập hợp chi phí.");
            if (o.Status == "cancelled") throw new ErpException("Đơn đã huỷ.");
            int jobId;
            if (i.JobId is int jid)
            {
                var j = await conn.QuerySingleOrDefaultAsync<(string Code, int? PartnerId, string Status)>(
                    "select code, partner_id, status from jobs where id = @jid and company_id = @companyId", new { jid, companyId }, tx);
                if (j.Code is null) throw new ErpException("Vụ việc không thuộc đơn vị đang làm việc.");
                if (j.PartnerId is int jp && jp != o.PartnerId) throw new ErpException($"Vụ việc {j.Code} thuộc khách hàng khác.");
                var other = await conn.ExecuteScalarAsync<string?>("select order_no from orders where job_id = @jid and id <> @id", new { jid, id }, tx);
                if (other is not null) throw new ErpException($"Vụ việc {j.Code} đã là đối tượng của đơn {other}.", 409);
                jobId = jid;
            }
            else
            {
                if (o.JobId is not null) throw new ErpException("Đơn đã gắn vụ việc.", 409);
                var taken = (await conn.QueryAsync<string>("select code from jobs where company_id = @companyId", new { companyId }, tx)).ToHashSet();
                var code = OrderCosting.JobCode(o.OrderNo, taken);
                jobId = await conn.ExecuteScalarAsync<int>("""
                    insert into jobs(company_id, code, name, start_date, end_date, partner_id, contract_value, status, note)
                    values (@companyId, @code, @name, @start::date, @end::date, @partnerId, @value, 'active', @note) returning id
                    """, new { companyId, code, name = OrderCosting.JobName(o.OrderNo, o.PartnerName, o.Description), start = o.OrderDate,
                        end = o.DeliveryDate, partnerId = o.PartnerId, value = o.Value, note = $"Tạo từ đơn đặt hàng {o.OrderNo}" }, tx);
                await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "jobs", jobId, $"từ đơn {o.OrderNo}");
            }
            await conn.ExecuteAsync("update orders set job_id = @jobId, updated_by = @u, updated_at = now() where id = @id",
                new { jobId, id, u = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "job", "order", id, jobId.ToString());
            await tx.CommitAsync();
            var job = await conn.QuerySingleAsync("select id, code, name from jobs where id = @jobId", new { jobId });
            return Results.Ok(job);
        }).RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/{id:int}/job", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("update orders set job_id = null, updated_by = @u, updated_at = now() where id = @id and company_id = @companyId and job_id is not null",
                new { id, companyId, u = ctx.UserId() });
            if (n == 0) throw new ErpException("Đơn chưa gắn vụ việc.", 404);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "job", "order", id, "bỏ gắn");
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // ---- Tổng hợp chi phí, giá thành, lãi gộp theo đơn hàng (luỹ kế đến ngày)
        api.MapGroup("/reports").RequireAuthorization().CompanyScope().MapGet("/order-costing", async (HttpContext ctx, Db db, DateTime? asOf, string? status, int? orderId) =>
        {
            var companyId = ctx.CompanyId();
            var d = (asOf ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            var orders = (await conn.QueryAsync<OrderRow>("""
                select o.id as "Id", o.order_no as "OrderNo", o.order_date::timestamp as "OrderDate", o.delivery_date::timestamp as "DeliveryDate", o.status as "Status",
                       p.code as "PartnerCode", p.name as "PartnerName", o.job_id as "JobId", j.code as "JobCode",
                       round((o.total_goods - o.total_discount) * o.exchange_rate, 0) as "Value",
                       coalesce(q.ordered, 0) as "Ordered", coalesce(q.delivered, 0) as "Delivered"
                from orders o join partners p on p.id = o.partner_id join jobs j on j.id = o.job_id
                left join lateral (
                    select sum(ol.quantity) as ordered,
                           sum((select coalesce(sum(t.quantity), 0) from trade_lines t join vouchers v on v.id = t.voucher_id
                                where t.order_line_id = ol.id and t.delivery_line_id is null and v.status = 'posted' and v.posting_date <= @d::date)) as delivered
                    from order_lines ol where ol.order_id = o.id
                ) q on true
                where o.company_id = @companyId and o.kind = 'SO' and (@status::text is null or o.status = @status) and (@orderId::int is null or o.id = @orderId)
                order by o.order_date desc, o.order_no desc
                """, new { companyId, status, orderId, d })).ToList();
            var jobIds = orders.Select(o => o.JobId).ToArray();
            var moves = (await conn.QueryAsync<(int JobId, string Account, string? Contra, bool Recovery, decimal D, decimal C)>($"""
                select job_id, account, contra_account, {PeriodEndService.RecoverySql}, sum(debit), sum(credit) from ledger_entries e
                where company_id = @companyId and job_id = any(@jobIds) and voucher_type <> 'KC' and posting_date <= @d::date
                  and account ~ '^(154|62|511|521|632)'
                group by 1, 2, 3, 4
                """, new { companyId, jobIds, d })).ToLookup(x => x.JobId, x => new JobMove(x.Account, x.Contra, x.D, x.C, x.Recovery));
            var openings = (await conn.QueryAsync<(int JobId, decimal Amount)>("""
                select job_id, sum(material + labor + machine + overhead) from wip_openings where company_id = @companyId and job_id = any(@jobIds) group by job_id
                """, new { companyId, jobIds })).ToDictionary(x => x.JobId, x => x.Amount);
            return Results.Ok(orders.Select(o =>
            {
                var s = OrderCosting.Summarize(moves[o.JobId], openings.GetValueOrDefault(o.JobId));
                return new
                {
                    id = o.Id, order_no = o.OrderNo, order_date = o.OrderDate, delivery_date = o.DeliveryDate, status = o.Status,
                    partner_code = o.PartnerCode, partner_name = o.PartnerName, job_id = o.JobId, job_code = o.JobCode, value = o.Value,
                    delivered_rate = o.Ordered == 0 ? 0 : decimal.Round(o.Delivered * 100 / o.Ordered, 1),
                    incurred = s.Incurred, wip = s.Wip, output = s.Output, revenue = s.Revenue, cogs = s.Cogs, gross = s.Gross, margin = s.Margin,
                    // Lãi dự kiến: giá trị đơn − chi phí đã tập hợp (khi đã giao đủ, so với doanh thu thực tế).
                    expected = o.Value - s.Incurred,
                };
            }));
        }).RequirePerm(Perm.ReportView);

        // ---- Gợi ý phương pháp tính giá thành theo số liệu tháng
        api.MapGroup("/costing").RequireAuthorization().CompanyScope().MapGet("/suggest", async (HttpContext ctx, Db db, int year, int month) =>
        {
            var companyId = ctx.CompanyId();
            if (month is < 1 or > 12) throw new ErpException("Tháng không hợp lệ.");
            await using var conn = await db.OpenAsync();
            var signals = await SignalsAsync(conn, companyId, year, month);
            var s = CostingAdvisor.Suggest(signals);
            return Results.Ok(new
            {
                mode = s.Mode, alloc_method = s.AllocMethod, wip_method = s.WipMethod, shared_basis = s.SharedBasis, reasons = s.Reasons, warnings = s.Warnings,
                signals = new
                {
                    jobs = signals.Jobs, order_jobs = signals.OrderJobs, contract_jobs = signals.ContractJobs, direct_cost = signals.DirectCost,
                    shared_cost = signals.SharedCost, material_cost = signals.MaterialCost, labor_cost = signals.LaborCost, products = signals.Products,
                    semi_finished = signals.SemiFinished, previous_mode = signals.PreviousMode,
                },
            });
        }).RequirePerm(Perm.VoucherView);
    }

    private sealed record OrderRow(int Id, string OrderNo, DateTime OrderDate, DateTime? DeliveryDate, string Status, string PartnerCode, string PartnerName,
        int JobId, string JobCode, decimal Value, decimal Ordered, decimal Delivered);

    /// <summary>Số liệu tháng cho gợi ý: chi phí 621–627 theo vụ việc, dở dang, thành phẩm hoàn thành, bán thành phẩm, lần tính trước.</summary>
    internal static async Task<CostingSignals> SignalsAsync(IDbConnection conn, int companyId, int y, int m)
    {
        var from = new DateTime(y, m, 1);
        var to = from.AddMonths(1).AddDays(-1);
        var costs = (await conn.QueryAsync<(int? JobId, string Acc, decimal Amount)>("""
            select job_id, left(account, 3), sum(debit - credit) from ledger_entries
            where company_id = @companyId and account ~ '^62' and voucher_type not in ('GT', 'KC') and posting_date between @from::date and @to::date
            group by 1, 2
            """, new { companyId, from, to })).ToList();
        // Vụ việc có dở dang đầu tháng (khai báo + số dư 154 / 62x trước tháng) hoặc ghi thẳng 154 trong tháng.
        var wipJobs = await conn.QueryAsync<int>("""
            select job_id from (
                select job_id, material + labor + machine + overhead as v from wip_openings where company_id = @companyId and job_id is not null
                union all
                select job_id, debit - credit from opening_balances where company_id = @companyId and job_id is not null and account like '154%'
                  and not exists(select 1 from wip_openings w where w.company_id = @companyId)
                union all
                select job_id, debit - credit from ledger_entries
                where company_id = @companyId and job_id is not null and account ~ '^(154|62)' and posting_date < @from::date
            ) x group by job_id having sum(v) <> 0
            union
            select distinct job_id from ledger_entries
            where company_id = @companyId and job_id is not null and account like '154%' and debit <> 0 and voucher_type not in ('GT', 'KC')
              and posting_date between @from::date and @to::date
            """, new { companyId, from, to });
        var jobs = costs.Where(c => c.JobId is not null && c.Amount != 0).Select(c => c.JobId!.Value).Concat(wipJobs).Distinct().ToArray();
        var links = await conn.QuerySingleAsync<(int Orders, int Contracts)>("""
            select (select count(distinct job_id) from orders where company_id = @companyId and kind = 'SO' and job_id = any(@jobs))::int,
                   (select count(distinct job_id) from contracts where company_id = @companyId and kind = 'sale' and job_id = any(@jobs)
                       and not exists(select 1 from orders o where o.job_id = contracts.job_id))::int
            """, new { companyId, jobs });
        var done = (await conn.QueryAsync<(int? JobId, int ItemId)>("""
            select distinct o.job_id, l.item_id from production_completions c
            join production_orders o on o.id = c.order_id join production_order_lines l on l.id = c.line_id
            where o.company_id = @companyId and c.completion_date between @from::date and @to::date
            """, new { companyId, from, to })).ToList();
        var semi = await conn.ExecuteScalarAsync<bool>("""
            select exists(
                select 1 from trade_lines t join vouchers v on v.id = t.voucher_id
                where v.company_id = @companyId and v.voucher_type = 'XK' and v.status = 'posted' and t.account like '621%'
                  and v.voucher_date between @from::date and @to::date
                  and t.item_id in (select l.item_id from production_completions c
                                    join production_orders o on o.id = c.order_id join production_order_lines l on l.id = c.line_id
                                    where o.company_id = @companyId and c.completion_date between @from::date and @to::date))
            """, new { companyId, from, to });
        var prev = await conn.QuerySingleOrDefaultAsync<(string? Mode, string? Alloc, string? Wip)>("""
            select detail->>'mode', detail->>'alloc_method', detail->>'wip_method' from period_jobs
            where company_id = @companyId and job = 'costing' and (year < @y or (year = @y and month < @m))
            order by year desc, month desc limit 1
            """, new { companyId, y, m });
        var byJob = jobs.Length > 0;
        var perJob = done.GroupBy(x => byJob ? x.JobId ?? 0 : 0).Select(g => g.Select(x => x.ItemId).Distinct().Count()).DefaultIfEmpty(0).Max();
        return new CostingSignals(jobs.Length, links.Orders, links.Contracts,
            costs.Where(c => c.JobId is not null).Sum(c => c.Amount), costs.Where(c => c.JobId is null).Sum(c => c.Amount),
            costs.Where(c => c.Acc == "621").Sum(c => c.Amount), costs.Where(c => c.Acc == "622").Sum(c => c.Amount),
            done.Select(x => x.ItemId).Distinct().Count(), perJob, semi, prev.Mode, prev.Alloc, prev.Wip);
    }
}
