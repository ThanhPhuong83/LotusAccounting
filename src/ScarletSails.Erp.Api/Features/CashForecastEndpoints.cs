using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Dự báo dòng tiền: tồn quỹ (TK 111/112/113) hiện tại + thu theo hạn hoá đơn phải thu còn nợ (tuổi nợ 131, đã trừ đối trừ) + phần chưa lập
/// hoá đơn của đơn bán đang mở (ngày giao + số ngày được nợ) − chi theo hạn hoá đơn phải trả (331) − phần chưa lập hoá đơn của đơn mua đang mở
/// − trả nợ vay theo lịch khế ước − thuế còn phải nộp theo hạn nộp ± khoản thu / chi định kỳ nhập tay − lương, bảo hiểm (bảng lương + ước tính).
/// </summary>
public static class CashForecastEndpoints
{
    private sealed record RecurringRow(string Name, string Direction, decimal Amount, string Frequency, int Day, DateTime Start, DateTime? End, string? Account);
    private sealed record OrderRest(string Kind, int PartnerId, string PartnerCode, string PartnerName, string OrderNo, DateTime Due, decimal Rest);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/reports").RequireAuthorization().CompanyScope();
        g.MapGet("/cash-forecast", async (HttpContext ctx, Db db, string? unit, int? count, DateTime? date, bool? includeOverdue, bool? includeOrders,
            bool? includeLoans, bool? includeTaxes, bool? includeRecurring, bool? includePayroll) =>
        {
            var u = unit == "month" ? "month" : "week";
            var n = Math.Clamp(count ?? (u == "month" ? 6 : 12), 1, u == "month" ? 24 : 52);
            var asOf = (date ?? DateTime.Today).Date;
            var overdue = includeOverdue ?? true;
            var orders = includeOrders ?? true;
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var opening = await conn.ExecuteScalarAsync<decimal>("""
                select coalesce((select sum(debit - credit) from opening_balances where company_id = @companyId and account ~ '^11[123]'), 0)
                     + coalesce((select sum(debit - credit) from ledger_entries where company_id = @companyId and account ~ '^11[123]'
                                 and posting_date <= @asOf::date), 0)
                """, new { companyId, asOf });
            var items = new List<CashItem>();
            foreach (var (acc, kind) in new[] { ("131", "ar"), ("331", "ap") })
                foreach (var p in (await DebtEndpoints.AgingAsync(conn, companyId, acc, asOf, null)).Partners)
                    foreach (var d in p.Docs.Where(d => d.Remaining > 0 && (overdue || d.DueDate >= asOf)))
                        items.Add(new(kind, p.PartnerId, p.PartnerCode, p.PartnerName, d.InvoiceNo is { Length: > 0 } i ? $"{d.DocNo} (HĐ {i})" : d.DocNo,
                            d.DueDate, d.Remaining));
            if (orders)
            {
                var rests = await conn.QueryAsync<OrderRest>("""
                    select o.kind as "Kind", p.id as "PartnerId", p.code as "PartnerCode", p.name as "PartnerName", o.order_no as "OrderNo",
                           (coalesce(o.delivery_date, o.order_date) + coalesce(p.payment_terms_days, 0))::timestamp as "Due",
                           round(sum((ol.amount - ol.discount_amount + ol.vat_amount)
                                     * greatest(ol.quantity - coalesce(inv.q, 0), 0) / nullif(ol.quantity, 0)) * o.exchange_rate, 0) as "Rest"
                    from orders o join partners p on p.id = o.partner_id join order_lines ol on ol.order_id = o.id
                    left join lateral (select sum(t.quantity) as q from trade_lines t where t.order_line_id = ol.id) inv on true
                    where o.company_id = @companyId and o.status = 'open' and o.kind in ('SO', 'PO')
                    group by o.id, o.kind, p.id, p.code, p.name, o.order_no, o.delivery_date, o.order_date, p.payment_terms_days, o.exchange_rate
                    """, new { companyId });
                foreach (var r in rests.Where(r => r.Rest > 0 && (overdue || r.Due >= asOf)))
                    items.Add(new(r.Kind == "SO" ? "so" : "po", r.PartnerId, r.PartnerCode, r.PartnerName, r.OrderNo, r.Due, r.Rest));
            }
            var periods = CashForecast.Periods(asOf, u, n);
            var horizon = periods[^1].To;
            if (includeLoans ?? true)
                foreach (var d in await LoanScheduleEndpoints.DuesAsync(conn, companyId, asOf))
                    if (overdue || !d.Overdue)
                        items.Add(new("loan", null, d.Code, d.LenderName, d.Seq is int k
                            ? $"Khế ước {d.Code} kỳ {k}{(d.Overdue ? " (quá hạn)" : "")}: "
                              + string.Join(" + ", new[] { d.Principal > 0 ? $"gốc {DebtSettlementEndpoints.Vnd(d.Principal)}" : null,
                                  d.Interest > 0 ? $"lãi {DebtSettlementEndpoints.Vnd(d.Interest)}" : null }.Where(x => x is not null))
                            : $"Khế ước {d.Code} đáo hạn: gốc {DebtSettlementEndpoints.Vnd(d.Principal)}", d.Due, d.Principal + d.Interest));
            if (includeTaxes ?? true)
            {
                var settings = await SystemExtraEndpoints.SettingsAsync(conn, companyId);
                foreach (var k in await TaxPaymentEndpoints.StatusAsync(conn, companyId, asOf, settings))
                    foreach (var r in k.Result.Rows.Where(r => r.Unpaid > 0 && (overdue || r.Due >= asOf)))
                        items.Add(new("tax", null, k.Kind.PayAccount, "Ngân sách nhà nước", $"{k.Kind.Name} {r.Period.ToLowerInvariant()}", r.Due, r.Unpaid));
            }
            if (includeRecurring ?? true)
            {
                // Dapper không ghép tuple quá 7 phần tử → đọc vào record.
                var rules = await conn.QueryAsync<RecurringRow>("""
                    select name as "Name", direction as "Direction", amount as "Amount", frequency as "Frequency", day_of_month as "Day",
                           start_date::timestamp as "Start", end_date::timestamp as "End", account as "Account"
                    from cash_recurring where company_id = @companyId and is_active
                    """, new { companyId });
                foreach (var r in rules)
                    foreach (var d in CashForecast.Occurrences(new(r.Name, r.Direction, r.Amount, r.Frequency, r.Day, r.Start, r.End), asOf, horizon))
                        items.Add(new(r.Direction == "in" ? "rin" : "rout", null, r.Account, null, r.Name, d, r.Amount));
            }
            var warnings = new List<string>();
            if (includePayroll ?? true)
            {
                var settings = await SystemExtraEndpoints.SettingsAsync(conn, companyId);
                var months = (await conn.QueryAsync<PayrollMonth>("""
                    select b.year as "Year", b.month as "Month", sum(l.net) as "Salary",
                           sum(l.emp_si + l.co_si + l.emp_hi + l.co_hi + l.emp_ui + l.co_ui) as "Insurance", sum(l.co_union) as "Union",
                           coalesce(max(pp.salary), 0) as "SalaryPaid", coalesce(max(pp.ins), 0) as "InsurancePaid", coalesce(max(pp.uni), 0) as "UnionPaid"
                    from payroll_batches b join payroll_batch_lines l on l.batch_id = b.id
                    left join lateral (
                        select sum(p.amount) filter (where p.kind = 'salary') as salary, sum(p.amount) filter (where p.kind in ('si', 'hi', 'ui')) as ins,
                               sum(p.amount) filter (where p.kind = 'union') as uni
                        from payroll_payments p join vouchers v on v.id = p.voucher_id and v.status = 'posted'
                        where p.company_id = b.company_id and p.year = b.year and p.month = b.month
                    ) pp on true
                    where b.company_id = @companyId
                    group by b.year, b.month order by b.year, b.month
                    """, new { companyId })).ToList();
                items.AddRange(CashForecast.PayrollItems(months, asOf, horizon, settings.PayrollPayDay, overdue));
                if (months.Count == 0) warnings.Add("Chưa có bảng lương nào — lương chưa vào dự báo (nhận bảng lương ở Tiền lương, hoặc khai khoản chi định kỳ).");
                if (includeRecurring ?? true)
                {
                    var same = await conn.QueryAsync<string>("""
                        select name from cash_recurring where company_id = @companyId and is_active and direction = 'out' and lower(name) like '%lương%'
                        """, new { companyId });
                    foreach (var name in same)
                        warnings.Add($"Khoản chi định kỳ \"{name}\" giống tiền lương — dự báo đã tính lương theo bảng lương; tắt một trong hai để không tính trùng.");
                }
            }
            var rows = CashForecast.Build(periods, opening, items);
            var beyond = items.Where(i => CashForecast.PeriodOf(periods, i.Date) < 0).ToList();
            return Results.Ok(new
            {
                as_of = asOf, unit = u, opening, warnings,
                periods = rows.Select(r => new
                {
                    index = r.Period.Index, label = r.Period.Label, from = r.Period.From, to = r.Period.To, opening = r.Opening,
                    ar_in = r.ArIn, so_in = r.SoIn, rec_in = r.RecIn, ap_out = r.ApOut, po_out = r.PoOut, loan_out = r.LoanOut, tax_out = r.TaxOut,
                    rec_out = r.RecOut, pay_out = r.PayOut, net = r.Net, closing = r.Closing,
                }),
                beyond_in = beyond.Where(i => CashForecast.IsInflow(i.Kind)).Sum(i => i.Amount),
                beyond_out = beyond.Where(i => !CashForecast.IsInflow(i.Kind)).Sum(i => i.Amount),
                lowest = rows.Count == 0 ? opening : rows.Min(r => r.Closing),
                first_negative = rows.FirstOrDefault(r => r.Closing < 0)?.Period.Label,
                items = items.Select(i => new
                {
                    kind = i.Kind, partner_id = i.PartnerId, partner_code = i.PartnerCode, partner_name = i.PartnerName, doc = i.Doc, date = i.Date,
                    amount = i.Amount, overdue = i.Date < asOf, period = CashForecast.PeriodOf(periods, i.Date),
                }).OrderBy(i => i.date).ThenBy(i => i.kind),
            });
        }).RequirePerm(Perm.ReportView);
    }
}
