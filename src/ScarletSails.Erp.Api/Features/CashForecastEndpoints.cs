using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Dự báo dòng tiền: tồn quỹ (TK 111/112/113) hiện tại + thu theo hạn hoá đơn phải thu còn nợ (tuổi nợ 131, đã trừ đối trừ) + phần chưa lập
/// hoá đơn của đơn bán đang mở (ngày giao + số ngày được nợ) − chi theo hạn hoá đơn phải trả (331) − phần chưa lập hoá đơn của đơn mua đang mở
/// − trả nợ vay theo lịch khế ước − thuế còn phải nộp theo hạn nộp ± khoản thu / chi định kỳ nhập tay.
/// </summary>
public static class CashForecastEndpoints
{
    private sealed record RecurringRow(string Name, string Direction, decimal Amount, string Frequency, int Day, DateTime Start, DateTime? End, string? Account);
    private sealed record OrderRest(string Kind, int PartnerId, string PartnerCode, string PartnerName, string OrderNo, DateTime Due, decimal Rest);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/reports").RequireAuthorization().CompanyScope();
        g.MapGet("/cash-forecast", async (HttpContext ctx, Db db, string? unit, int? count, DateTime? date, bool? includeOverdue, bool? includeOrders,
            bool? includeLoans, bool? includeTaxes, bool? includeRecurring) =>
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
                            ? $"Khế ước {d.Code} kỳ {k}{(d.Overdue ? " (gốc quá hạn)" : "")}: gốc {DebtSettlementEndpoints.Vnd(d.Principal)}{(d.Interest > 0 ? $" + lãi {DebtSettlementEndpoints.Vnd(d.Interest)}" : "")}"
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
            var rows = CashForecast.Build(periods, opening, items);
            var beyond = items.Where(i => CashForecast.PeriodOf(periods, i.Date) < 0).ToList();
            return Results.Ok(new
            {
                as_of = asOf, unit = u, opening,
                periods = rows.Select(r => new
                {
                    index = r.Period.Index, label = r.Period.Label, from = r.Period.From, to = r.Period.To, opening = r.Opening,
                    ar_in = r.ArIn, so_in = r.SoIn, rec_in = r.RecIn, ap_out = r.ApOut, po_out = r.PoOut, loan_out = r.LoanOut, tax_out = r.TaxOut,
                    rec_out = r.RecOut, net = r.Net, closing = r.Closing,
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
