using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Dự báo dòng tiền: tồn quỹ (TK 111/112/113) hiện tại + thu theo hạn hoá đơn phải thu còn nợ (tuổi nợ 131, đã trừ đối trừ) + phần chưa lập
/// hoá đơn của đơn bán đang mở (ngày giao + số ngày được nợ) − chi theo hạn hoá đơn phải trả (331) − phần chưa lập hoá đơn của đơn mua đang mở
/// − trả nợ vay theo lịch khế ước − thuế còn phải nộp theo hạn nộp (GTGT kỳ chưa khấu trừ đã trừ thuế đầu vào) − thuế ước tính các kỳ chưa phát sinh đủ
/// ± khoản thu / chi định kỳ nhập tay − lương, bảo hiểm (bảng lương + ước tính).
/// </summary>
public static class CashForecastEndpoints
{
    private sealed record RecurringRow(string Name, string Direction, decimal Amount, string Frequency, int Day, DateTime Start, DateTime? End, string? Account);
    private sealed record OrderRest(string Kind, int PartnerId, string PartnerCode, string PartnerName, string OrderNo, DateTime Due, decimal Rest);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/reports").RequireAuthorization().CompanyScope();
        g.MapGet("/cash-forecast", async (HttpContext ctx, Db db, string? unit, int? count, DateTime? date, bool? includeOverdue, bool? includeOrders,
            bool? includeLoans, bool? includeTaxes, bool? includeTaxEstimates, bool? includeRecurring, bool? includePayroll) =>
        {
            var u = unit == "month" ? "month" : "week";
            var n = Math.Clamp(count ?? (u == "month" ? 6 : 12), 1, u == "month" ? 24 : 52);
            var asOf = (date ?? DateTime.Today).Date;
            var overdue = includeOverdue ?? true;
            var orders = includeOrders ?? true;
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var periods = CashForecast.Periods(asOf, u, n);
            var horizon = periods[^1].To;
            var (opening, items, warnings) = await LoadAsync(conn, companyId, asOf, horizon, overdue, orders, includeLoans ?? true, includeTaxes ?? true, includeTaxEstimates ?? true,
                includeRecurring ?? true, includePayroll ?? true);
            var rows = CashForecast.Build(periods, opening, items);
            var beyond = items.Where(i => CashForecast.PeriodOf(periods, i.Date) < 0).ToList();
            return Results.Ok(new
            {
                as_of = asOf, unit = u, opening, warnings,
                periods = rows.Select(r => new
                {
                    index = r.Period.Index, label = r.Period.Label, from = r.Period.From, to = r.Period.To, opening = r.Opening,
                    ar_in = r.ArIn, so_in = r.SoIn, rec_in = r.RecIn, lend_in = r.LendIn, ap_out = r.ApOut, po_out = r.PoOut, loan_out = r.LoanOut, tax_out = r.TaxOut,
                    tax_est_out = r.TaxEstOut, rec_out = r.RecOut, pay_out = r.PayOut, net = r.Net, closing = r.Closing,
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

    /// <summary>Tồn quỹ đến ngày <paramref name="asOf"/> và các khoản dự kiến thu, chi (màn Dự báo dòng tiền và agent Dòng tiền dùng chung).</summary>
    internal static async Task<(decimal Opening, List<CashItem> Items, List<string> Warnings)> LoadAsync(IDbConnection conn, int companyId, DateTime asOf, DateTime horizon, bool overdue = true, bool orders = true,
        bool loans = true, bool taxes = true, bool taxEstimates = true, bool recurring = true, bool payroll = true)
    {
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
                left join lateral (select sum(trade_order_qty(tv.voucher_type, t.quantity)) as q from trade_lines t join vouchers tv on tv.id = t.voucher_id where t.order_line_id = ol.id and not tv.is_delivery and tv.status = 'posted') inv on true
                where o.company_id = @companyId and o.status = 'open' and o.kind in ('SO', 'PO')
                group by o.id, o.kind, p.id, p.code, p.name, o.order_no, o.delivery_date, o.order_date, p.payment_terms_days, o.exchange_rate
                """, new { companyId });
            foreach (var r in rests.Where(r => r.Rest > 0 && (overdue || r.Due >= asOf)))
                items.Add(new(r.Kind == "SO" ? "so" : "po", r.PartnerId, r.PartnerCode, r.PartnerName, r.OrderNo, r.Due, r.Rest));
        }
        if (loans)
        {
            foreach (var d in await LoanScheduleEndpoints.DuesAsync(conn, companyId, asOf))
                if (overdue || !d.Overdue)
                    items.Add(new("loan", null, d.Code, d.LenderName, LoanDoc(d), d.Due, d.Principal + d.Interest));
            // Khế ước cho vay (121): kỳ thu nợ gốc + lãi theo lịch là khoản thu.
            foreach (var d in await LoanScheduleEndpoints.DuesAsync(conn, companyId, asOf, lend: true))
                if (overdue || !d.Overdue)
                    items.Add(new("lend", null, d.Code, d.LenderName, LoanDoc(d), d.Due, d.Principal + d.Interest));
        }
        var warnings = new List<string>();
        // Thuế khâu nhập khẩu của đơn mua trước: GTGT hàng nhập khẩu nộp khi hàng về được trừ vào GTGT ước tính của kỳ đó.
        var importVat = orders && taxes && taxEstimates
            ? await ImportTaxItemsAsync(conn, companyId, asOf, overdue, items, warnings) : [];
        if (taxes)
            await TaxItemsAsync(conn, companyId, asOf, horizon, overdue, taxEstimates, items, warnings, importVat);
        if (recurring)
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
            if (taxes && taxEstimates)
                foreach (var r in rules.Where(r => r.Direction == "out" && (r.Name.Contains("thuế", StringComparison.OrdinalIgnoreCase)
                                                                             || (r.Account ?? "").StartsWith("333", StringComparison.Ordinal))))
                    warnings.Add($"Khoản chi định kỳ \"{r.Name}\" giống nộp thuế — dự báo đã tính thuế còn nợ và thuế ước tính các kỳ sau; tắt một trong hai để không tính trùng.");
        }
        if (payroll)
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
            if (recurring)
            {
                var same = await conn.QueryAsync<string>("""
                    select name from cash_recurring where company_id = @companyId and is_active and direction = 'out' and lower(name) like '%lương%'
                    """, new { companyId });
                foreach (var name in same)
                    warnings.Add($"Khoản chi định kỳ \"{name}\" giống tiền lương — dự báo đã tính lương theo bảng lương; tắt một trong hai để không tính trùng.");
            }
        }
        return (opening, items, warnings);
    }

    private static string Vnd(decimal v) => DebtSettlementEndpoints.Vnd(v);

    /// <summary>Diễn giải khoản trả nợ vay: kỳ theo lịch "Khế ước K1 kỳ 2: gốc … + lãi …"; khế ước không có lịch: "đáo hạn" (kỳ cuối, có gốc) hoặc "trả lãi dd/MM".</summary>
    internal static string LoanDoc(LoanScheduleEndpoints.LoanDue d)
    {
        var parts = string.Join(" + ", new[] { d.Principal > 0 ? $"gốc {Vnd(d.Principal)}" : null, d.Interest > 0 ? $"lãi {Vnd(d.Interest)}" : null }
            .Where(x => x is not null));
        var when = d.Seq is int k ? $"kỳ {k}" : d.Principal > 0 ? "đáo hạn" : $"trả lãi {d.Due:dd'/'MM}";
        return $"Khế ước {d.Code} {when}{(d.Overdue ? " (quá hạn)" : "")}: {parts}";
    }

    private sealed record ImportRest(int OrderId, string OrderNo, DateTime Due, int ItemId, decimal RestQty, decimal RestVnd, bool Known,
        decimal? ImportRate, decimal? ExciseRate, decimal? VatRate, decimal EnvPerUnit);

    /// <summary>
    /// Thuế khâu nhập khẩu (NK, TTĐB, BVMT, GTGT hàng nhập khẩu) phải nộp khi hàng về của đơn mua đang mở từ nhà cung cấp đã có hoá đơn hàng nhập khẩu
    /// (ImportTaxRules.Estimate — thuế suất theo lần nhập khẩu gần nhất của mặt hàng), ngày dự kiến = ngày giao hàng của đơn (không có: ngày đơn).
    /// Mặt hàng chưa nhập khẩu lần nào: không ước tính, cảnh báo. Kind taxe (cột thuế ước tính).
    /// </summary>
    private static async Task<List<(DateTime Date, decimal Vat)>> ImportTaxItemsAsync(IDbConnection conn, int companyId, DateTime asOf, bool overdue,
        List<CashItem> items, List<string> warnings)
    {
        var vats = new List<(DateTime, decimal)>();
        var rows = (await conn.QueryAsync<ImportRest>("""
            select o.id as "OrderId", o.order_no as "OrderNo", coalesce(o.delivery_date, o.order_date)::timestamp as "Due", ol.item_id as "ItemId",
                   greatest(ol.quantity - coalesce(inv.q, 0), 0) as "RestQty",
                   (ol.amount - ol.discount_amount) * greatest(ol.quantity - coalesce(inv.q, 0), 0) / nullif(ol.quantity, 0) * o.exchange_rate as "RestVnd",
                   last.item_id is not null as "Known", last.import_rate as "ImportRate", last.excise_rate as "ExciseRate", last.vat_rate as "VatRate",
                   coalesce(last.env_unit, 0) as "EnvPerUnit"
            from orders o join order_lines ol on ol.order_id = o.id
            left join lateral (select sum(trade_order_qty(tv.voucher_type, t.quantity)) as q from trade_lines t join vouchers tv on tv.id = t.voucher_id where t.order_line_id = ol.id and not tv.is_delivery and tv.status = 'posted') inv on true
            left join lateral (
                select t.item_id, t.import_rate, t.excise_rate, t.vat_rate, t.env_tax / nullif(t.quantity, 0) as env_unit
                from trade_lines t join vouchers v on v.id = t.voucher_id
                where v.company_id = @companyId and v.is_import and v.status = 'posted' and v.reversal_of is null and t.item_id = ol.item_id
                order by v.posting_date desc, v.id desc, t.line_no limit 1) last on true
            where o.company_id = @companyId and o.status = 'open' and o.kind = 'PO' and ol.item_id is not null
              and exists (select 1 from vouchers v where v.company_id = @companyId and v.is_import and v.status = 'posted' and v.partner_id = o.partner_id)
            order by o.order_no, ol.line_no
            """, new { companyId })).Where(r => r.RestQty > 0 && r.RestVnd > 0 && (overdue || r.Due >= asOf)).ToList();
        foreach (var o in rows.GroupBy(r => (r.OrderId, r.OrderNo, r.Due)))
        {
            var t = o.Where(r => r.Known)
                .Select(r => ImportTaxRules.Estimate(r.RestVnd, r.RestQty, new(r.ImportRate, r.ExciseRate, r.VatRate, r.EnvPerUnit))).ToList();
            var (imp, exc, env, vat) = (t.Sum(x => x.ImportTax), t.Sum(x => x.ExciseTax), t.Sum(x => x.EnvTax), t.Sum(x => x.Vat));
            var unknown = o.Count(r => !r.Known);
            if (unknown > 0)
                warnings.Add($"Đơn mua {o.Key.OrderNo}: {unknown} mặt hàng chưa nhập khẩu lần nào — chưa ước tính thuế khâu nhập khẩu của các mặt hàng này.");
            if (imp + exc + env + vat <= 0) continue;
            var parts = string.Join(", ", new[] { imp > 0 ? $"NK {Vnd(imp)}" : null, exc > 0 ? $"TTĐB {Vnd(exc)}" : null, env > 0 ? $"BVMT {Vnd(env)}" : null,
                vat > 0 ? $"GTGT hàng NK {Vnd(vat)}" : null }.Where(x => x is not null));
            items.Add(new("taxe", null, "3333", "Ngân sách nhà nước (hải quan)", $"Thuế khâu nhập khẩu đơn mua {o.Key.OrderNo} (ước tính theo lần nhập khẩu trước): {parts}",
                o.Key.Due, imp + exc + env + vat));
            if (vat > 0) vats.Add((o.Key.Due < asOf ? asOf : o.Key.Due, vat));
        }
        return vats;
    }

    /// <summary>Kỳ khai đều đặn (không phải "Số dư đầu kỳ", khoản phải nộp ngay theo ngày, quyết toán năm).</summary>
    private static bool Regular(string period) => period.StartsWith("Tháng ", StringComparison.Ordinal) || period.StartsWith("Quý ", StringComparison.Ordinal);

    /// <summary>Loại thuế ước tính kỳ tới: khai theo kỳ (không phải loại nộp ngay theo từng lần phát sinh).</summary>
    private static readonly string[] EstimateKinds = ["vat", "cit", "pit", "excise", "env", "resource"];

    /// <summary>
    /// Thuế cho dự báo dòng tiền.
    /// (1) Thuế đã ghi nhận còn nợ theo hạn nộp (như màn Theo dõi nộp thuế); riêng GTGT kỳ chưa có bút toán khấu trừ (kỳ đang mở, hoặc kỳ đã qua chưa khấu trừ)
    /// trừ thuế đầu vào còn trên TK 133 — số phải nộp thực tế là đầu ra − đầu vào.
    /// (2) Ước tính (includeEstimates): kỳ đang mở và các kỳ sau có hạn nộp trong khoảng dự báo = bình quân 3 kỳ đã kết thúc gần nhất (GTGT thuần, TNDN,
    /// TNCN, TTĐB, bảo vệ môi trường, tài nguyên) − số đã ghi nhận của kỳ; TNDN quý đã kết thúc chưa ghi nhận = lợi nhuận quý × thuế suất.
    /// Kỳ tính từ ngày phát sinh đầu tiên trên sổ (không trước ngày bắt đầu sử dụng); bình quân bỏ các kỳ đầu chưa phát sinh loại thuế đó.
    /// Số nộp trước / nộp thừa chưa gán kỳ trừ vào kỳ ước tính sớm nhất. Tiền đã nộp chưa ghi kỳ (màn Nộp thuế để riêng) là tiền đã ra khỏi quỹ: trừ vào số còn nợ
    /// theo hạn sớm nhất trước, còn lại trừ vào kỳ ước tính.
    /// </summary>
    private static async Task TaxItemsAsync(IDbConnection conn, int companyId, DateTime asOf, DateTime horizon, bool overdue, bool includeEstimates,
        List<CashItem> items, List<string> warnings, IReadOnlyList<(DateTime Date, decimal Vat)> importVat)
    {
        var s = await SystemExtraEndpoints.SettingsAsync(conn, companyId);
        var status = await TaxPaymentEndpoints.StatusAsync(conn, companyId, asOf, s);
        var off = s.Holidays.Select(d => d.Date).ToHashSet();
        var vatQuarterly = s.VatPeriod == "Q";

        // (1) GTGT: kỳ chưa khấu trừ → trừ thuế đầu vào (TK 133) còn đến cuối kỳ.
        var vat = status.First(k => k.Kind.Code == "vat");
        var net = new Dictionary<string, VatNet>();
        var vatRows = vat.Result.Rows.Where(r => Regular(r.Period)).ToList();
        if (vatRows.Count > 0)
        {
            var open133 = await conn.ExecuteScalarAsync<decimal>(
                "select coalesce(sum(debit - credit), 0) from opening_balances where company_id = @companyId and account like '133%'", new { companyId });
            var flows = (await conn.QueryAsync<(DateTime Date, decimal Amount, bool Kt)>("""
                select posting_date::timestamp, sum(debit - credit), bool_or(voucher_type = 'KT')
                from ledger_entries where company_id = @companyId and account like '133%' and posting_date <= @asOf::date
                group by 1 order by 1
                """, new { companyId, asOf })).ToList();
            var kt = flows.Where(f => f.Kt).Select(f => TaxPaymentEndpoints.PeriodOf(f.Date, vatQuarterly, false, off).Label).ToHashSet();
            decimal Balance(DateTime d) => open133 + flows.Where(f => f.Date.Date <= d.Date).Sum(f => f.Amount);
            foreach (var n in TaxForecast.NetVat(vatRows.Select(r => new VatPeriodIn(r.Period, r.PeriodEnd, r.Amount, r.Unpaid, kt.Contains(r.Period),
                         Balance(r.PeriodEnd < asOf ? r.PeriodEnd : asOf)))))
                net[n.Period] = n;
        }
        var held = status.ToDictionary(k => k.Kind.Code, k => k.Result.Unassigned);
        foreach (var k in status.Where(k => k.Result.Unassigned > 0))
            warnings.Add($"{k.Kind.Name}: {Vnd(k.Result.Unassigned)} đã nộp chưa ghi kỳ — dự báo tạm trừ vào kỳ còn nợ có hạn sớm nhất; ghi kỳ ở màn Nộp thuế.");
        foreach (var k in status)
            foreach (var r in k.Result.Rows.OrderBy(r => r.Due))
            {
                var unpaid = r.Unpaid;
                var doc = $"{k.Kind.Name} {r.Period.ToLowerInvariant()}";
                if (k.Kind.Code == "vat" && net.TryGetValue(r.Period, out var n) && n.Deduction > 0)
                {
                    unpaid = n.Unpaid;
                    doc += $" (đã trừ thuế đầu vào chưa khấu trừ {Vnd(n.Deduction)})";
                }
                var used = Math.Min(held[k.Kind.Code], Math.Max(0, unpaid));
                if (used > 0)
                {
                    held[k.Kind.Code] -= used;
                    unpaid -= used;
                    doc += $" (đã trừ tiền nộp chưa ghi kỳ {Vnd(used)})";
                }
                if (unpaid > 0 && (overdue || r.Due >= asOf))
                    items.Add(new("tax", null, k.Kind.PayAccount, "Ngân sách nhà nước", doc, r.Due, unpaid));
            }
        if (!includeEstimates) return;

        // (2) Ước tính các kỳ chưa phát sinh đủ.
        var (start, firstPosting) = await conn.QuerySingleAsync<(DateTime Start, DateTime? First)>("""
            select c.start_date::timestamp,
                   (select min(posting_date)::timestamp from ledger_entries l where l.company_id = c.id and l.posting_date <= @asOf::date)
            from companies c where c.id = @companyId
            """, new { companyId, asOf });
        var first = firstPosting is DateTime f0 && f0 > start ? f0 : start;
        Dictionary<DateTime, decimal>? profit = null;
        foreach (var k in status.Where(k => EstimateKinds.Contains(k.Kind.Code)))
        {
            var cit = k.Kind.Code == "cit";
            var quarterly = s.VatPeriod == "Q" && !k.Kind.Monthly;
            var recorded = k.Result.Rows.Where(r => Regular(r.Period)).ToDictionary(r => r.Period,
                r => k.Kind.Code == "vat" && net.TryGetValue(r.Period, out var n) ? n.Net : r.Amount);
            if (cit)
                profit ??= (await conn.QueryAsync<(DateTime Q, decimal Profit)>("""
                    select date_trunc('quarter', posting_date)::timestamp, sum(credit - debit)
                    from ledger_entries where company_id = @companyId and posting_date <= @asOf::date and voucher_type <> 'KC'
                      and account ~ '^(511|515|521|632|635|641|642|711|811)'
                    group by 1
                    """, new { companyId, asOf })).ToDictionary(x => x.Q, x => x.Profit);
            // GTGT hàng nhập khẩu dự kiến (nộp khi hàng về) theo kỳ GTGT của ngày hàng về.
            var credits = k.Kind.Code == "vat"
                ? importVat.GroupBy(x => TaxPaymentEndpoints.PeriodOf(x.Date, quarterly, false, off).Label).ToDictionary(g => g.Key, g => g.Sum(x => x.Vat))
                : [];
            var periods = TaxForecast.Periods(d => TaxPaymentEndpoints.PeriodOf(d, quarterly, cit, off), first, asOf, horizon)
                .Select(p =>
                {
                    var rec = recorded.GetValueOrDefault(p.Label);
                    var expected = rec;
                    decimal? projected = null;
                    string? projectedBasis = null;
                    if (cit)
                    {
                        var q = new DateTime(p.End.Year, p.End.Month, 1).AddMonths(-2);
                        // Quý đầu tiên dùng sổ có thể không trọn quý (bắt đầu giữa quý) — vẫn lấy lợi nhuận phần đã ghi sổ.
                        if (rec <= 0) expected = TaxForecast.CitOf(profit!.GetValueOrDefault(q), s.CitRate);
                        // Quý đang mở: theo lợi nhuận đến ngày xem quy ra cả quý (đủ 30 ngày).
                        projected = TaxForecast.CitProjected(profit!.GetValueOrDefault(q), q, p.End, asOf, s.CitRate);
                        if (projected is not null)
                            projectedBasis = $"lợi nhuận quý đến {asOf:dd'/'MM} ({Vnd(profit!.GetValueOrDefault(q))}, {(asOf - q).Days + 1}/{(p.End - q).Days + 1} ngày) "
                                             + $"quy ra cả quý × thuế suất {s.CitRate:0.##}%";
                    }
                    return new TaxPeriodIn(p.Label, p.End, p.Due, rec, expected, credits.GetValueOrDefault(p.Label), projected, projectedBasis);
                }).ToList();
            var closedBasis = cit ? $"lợi nhuận quý × thuế suất {s.CitRate:0.##}%" : "số ghi nhận";
            // Đã có số phát sinh ở kỳ đang mở nhưng chưa có kỳ nào kết thúc có phát sinh → không có căn cứ ước tính.
            if (TaxForecast.History(periods, asOf).Count == 0 && periods.Any(p => p.End >= asOf && p.Recorded > 0))
                warnings.Add($"{k.Kind.Name}: chưa có kỳ khai nào đã kết thúc có phát sinh — chưa ước tính được thuế các kỳ sau (chỉ tính số đã ghi nhận).");
            foreach (var e in TaxForecast.Estimate(periods, asOf, horizon, k.Result.Advance + held[k.Kind.Code], closedBasis))
            {
                var doc = $"{k.Kind.Name} {e.Period.ToLowerInvariant()} — ước tính theo {e.Basis}";
                if (e.Recorded > 0) doc += $", đã ghi nhận {Vnd(e.Recorded)}";
                if (e.CreditUsed > 0) doc += $", trừ GTGT hàng nhập khẩu dự kiến khấu trừ {Vnd(e.CreditUsed)}";
                if (e.AdvanceUsed > 0) doc += $", trừ số đã nộp trước {Vnd(e.AdvanceUsed)}";
                items.Add(new("taxe", null, k.Kind.PayAccount, "Ngân sách nhà nước", doc, e.Due, e.Amount));
            }
        }
    }
}
