using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using static ScarletSails.Erp.Api.Domain.TaxDebtRules;

namespace ScarletSails.Erp.Api.Features;

public sealed record LateInterestInput(string Kind, decimal Amount, DateTime Date, string? Description);

/// <param name="PeriodType">Kỳ tính thuế của số nộp (243): M / Q / Y / D / O cùng <paramref name="PeriodEnd"/>; trống = chưa ghi kỳ (<see cref="TaxDebtRules.NoAutoFrom"/>).</param>
public sealed record TaxPayInput(string Kind, decimal Amount, DateTime Date, string? CashAccount, int? BankAccountId, string? Description,
    string? PeriodType = null, DateTime? PeriodEnd = null);

/// <summary>
/// Theo dõi nộp thuế GTGT, GTGT hàng nhập khẩu, xuất nhập khẩu, TTĐB, TNDN, TNCN, bảo vệ môi trường, phí: số phải nộp từng kỳ lấy từ sổ (phát sinh Có TK 333x trừ phát sinh Nợ không phải tiền), số đã nộp là
/// Nợ 333x / Có 111, 112; đối trừ theo kỳ đã ghi, ra số còn nợ, quá hạn, tiền chậm nộp ước tính. Lập giấy báo nợ / phiếu chi nộp thuế.
/// </summary>
public static class TaxPaymentEndpoints
{
    /// <param name="Immediate">Phải nộp ngay khi phát sinh (thuế khâu nhập khẩu, tiền chậm nộp, phí…): mỗi ngày ghi nhận là một khoản, hạn = chính ngày đó,
    /// không ước tính chậm nộp (số chính thức theo thông báo của hải quan / cơ quan thuế).</param>
    /// <param name="Monthly">Luôn khai theo tháng (TTĐB, bảo vệ môi trường, tài nguyên) dù thuế GTGT khai theo quý.</param>
    /// <param name="Contractor">Thuế nộp thay nhà thầu nước ngoài: số phải nộp lấy từ chứng từ NT trên cùng TK với thuế của đơn vị, số đã nộp theo loại thuế ghi trên
    /// chứng từ nộp (243).</param>
    /// <param name="ImmediateTypes">Loại chứng từ có phần thuế phải nộp ngay (hoá đơn mua hàng nhập khẩu: TTĐB, bảo vệ môi trường khâu nhập khẩu).</param>
    internal sealed record TaxKind(string Code, string Name, string Prefix, string PayAccount, bool Immediate = false, bool Monthly = false,
        string[]? ImmediateTypes = null, bool Contractor = false);

    internal const string ContractorVat = "contractor_vat", ContractorCit = "contractor_cit";

    internal static readonly TaxKind[] Kinds =
    [
        new("vat", "Thuế GTGT", "33311", "33311"),
        new("vat_import", "Thuế GTGT hàng nhập khẩu", "33312", "33312", Immediate: true),
        new("customs", "Thuế xuất khẩu, nhập khẩu", "3333", "3333", Immediate: true),
        new("excise", "Thuế tiêu thụ đặc biệt", "3332", "3332", Monthly: true, ImmediateTypes: ["MH"]),
        new("cit", "Thuế TNDN", "3334", "3334"),
        new("pit", "Thuế TNCN", "3335", "3335"),
        new("env", "Thuế bảo vệ môi trường, thuế khác", "3338", "3338", Monthly: true, ImmediateTypes: ["MH"]),
        new("resource", "Thuế tài nguyên", "3336", "3336", Monthly: true),
        new("other", "Phí, lệ phí, tiền chậm nộp", "3339", "3339", true),
        new(ContractorVat, "Thuế GTGT nhà thầu nước ngoài", "33311", "33311", Contractor: true),
        new(ContractorCit, "Thuế TNDN nhà thầu nước ngoài", "3334", "3334", Contractor: true),
    ];

    internal static TaxKind KindOf(string? code) => Kinds.FirstOrDefault(x => x.Code == code) ?? throw new ErpException("Loại thuế không hợp lệ.");

    /// <summary>Kỳ tính thuế chứa ngày d của một loại thuế khai theo kỳ, kèm khoá kỳ.</summary>
    internal static (string Key, string Label, DateTime End, DateTime Due) PeriodFor(TaxKind k, DateTime d, CompanySettings s, HashSet<DateTime> off)
    {
        if (k.Contractor)
        {
            var c = ContractorPeriod(d, s.ContractorTaxPeriod == "M");
            return (PeriodKey(c.Type, c.End), PeriodLabel(c.Type, c.End), c.End, TaxExtraEndpoints.NextWorkingDay(c.Due, off));
        }
        var quarterly = s.VatPeriod == "Q" && !k.Monthly;
        var cit = k.Code == "cit";
        var p = PeriodOf(d, quarterly, cit, off);
        return (PeriodKey(quarterly || cit ? 'Q' : 'M', p.End), p.Label, p.End, p.Due);
    }

    /// <summary>Kỳ "phải nộp ngay" (theo ngày phát sinh) — không ước tính chậm nộp, không báo quá hạn.</summary>
    private const string DayPrefix = "Ngày ";

    /// <summary>Kỳ chứa ngày d: nhãn, ngày cuối kỳ, hạn nộp (GTGT / TNCN theo tháng hoặc quý; TNDN tạm nộp theo quý, ngày 30 tháng đầu quý sau).</summary>
    internal static (string Label, DateTime End, DateTime Due) PeriodOf(DateTime d, bool quarterly, bool cit, HashSet<DateTime> off)
    {
        if (quarterly || cit)
        {
            var q = (d.Month - 1) / 3 + 1;
            var end = new DateTime(d.Year, q * 3, DateTime.DaysInMonth(d.Year, q * 3));
            var next = end.AddDays(1);
            var due = cit ? new DateTime(next.Year, next.Month, 30) : new DateTime(next.Year, next.Month, DateTime.DaysInMonth(next.Year, next.Month));
            return ($"Quý {q}/{d.Year}", end, TaxExtraEndpoints.NextWorkingDay(due, off));
        }
        var mEnd = new DateTime(d.Year, d.Month, DateTime.DaysInMonth(d.Year, d.Month));
        var nx = mEnd.AddDays(1);
        return ($"Tháng {d.Month:00}/{d.Year}", mEnd, TaxExtraEndpoints.NextWorkingDay(new DateTime(nx.Year, nx.Month, 20), off));
    }

    internal sealed record KindStatus(TaxKind Kind, Result Result, decimal Ledger);

    internal static async Task<List<KindStatus>> StatusAsync(IDbConnection conn, int companyId, DateTime asOf, CompanySettings s)
    {
        var off = s.Holidays.Select(d => d.Date).ToHashSet();
        var start = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId });
        var list = new List<KindStatus>();
        var allocations = await TaxAllocations.LoadAsync(conn, null, companyId, asOf);
        foreach (var k in Kinds)
        {
            var quarterly = s.VatPeriod == "Q" && !k.Monthly;
            var cit = k.Code == "cit";
            // Số dư đầu kỳ coi là thuế của đơn vị.
            var opening = k.Contractor ? 0 : await conn.ExecuteScalarAsync<decimal>(
                "select coalesce(sum(credit - debit), 0) from opening_balances where company_id = @companyId and account like @p",
                new { companyId, p = k.Prefix + "%" });
            // Thuế nhà thầu cùng TK (33311, 3334): số phải nộp = chứng từ NT, số đã nộp = tiền nộp đã ghi loại thuế nhà thầu.
            var shared = Kinds.Any(x => x.Contractor && x.Prefix == k.Prefix);
            // Nộp thuế = Nợ 333x đối ứng tiền; mọi phát sinh khác (kể cả Có 333x đối ứng tiền như bán lẻ thu tiền ngay) là nghĩa vụ của kỳ.
            // Hàng bán bị trả lại và bút toán huỷ ghi Nợ 333x / Có tiền là giảm số phải nộp của kỳ, không phải tiền nộp ngân sách. Chứng từ nộp thuế đã huỷ: bỏ cả
            // chứng từ lẫn bút toán huỷ (không thì thành nộp X và phải nộp thêm X).
            // Settle: bút toán chênh lệch quyết toán TNDN (lập ở màn 03/TNDN) — kỳ riêng "Quyết toán năm", hạn ngày cuối tháng thứ 3 năm sau.
            var moves = (await conn.QueryAsync<(DateTime Date, bool Now, bool Settle, decimal Due, decimal Paid)>("""
                select posting_date::timestamp, voucher_type = any(@now),
                       exists(select 1 from cit_settlements s where s.voucher_id = ledger_entries.voucher_id),
                       sum(credit) - coalesce(sum(debit) filter (where coalesce(contra_account, '') not like '11%' or voucher_type = 'TL' or rv.of_id is not null), 0),
                       coalesce(sum(debit) filter (where contra_account like '11%' and voucher_type <> 'TL' and rv.of_id is null), 0)
                from ledger_entries
                left join lateral (select v.reversal_of as of_id from vouchers v where v.id = ledger_entries.voucher_id) rv on true
                where company_id = @companyId and account like @p and posting_date <= @asOf::date
                  and (@nt::boolean is null or (voucher_type = 'NT') = @nt)
                  and not (coalesce(contra_account, '') like '11%' and (
                        (debit <> 0 and voucher_type <> 'TL' and rv.of_id is null and exists (select 1 from vouchers r
                            where r.reversal_of = ledger_entries.voucher_id and r.status = 'posted' and r.posting_date <= @asOf::date))
                     or (credit <> 0 and rv.of_id is not null and exists (select 1 from vouchers o where o.id = rv.of_id and o.voucher_type <> 'TL'))))
                group by 1, 2, 3
                """, new { companyId, p = k.Prefix + "%", asOf = asOf.Date, now = k.ImmediateTypes ?? [], nt = shared ? k.Contractor : (bool?)null })).ToList();
            var own = allocations.Where(a => a.Kind == k.Code).ToList();
            var obligations = new List<Obligation>();
            if (opening != 0)
            {
                var prev = PeriodOf(start.AddDays(-1), quarterly, cit, off);
                obligations.Add(new Obligation("Số dư đầu kỳ", start.AddDays(-1), prev.Due, opening, PeriodKey('O', start.AddDays(-1))));
            }
            obligations.AddRange(moves.Where(m => m.Due != 0 && (k.Immediate || m.Now))
                .GroupBy(m => m.Date)
                .Select(g => new Obligation($"{DayPrefix}{g.Key:dd'/'MM'/'yyyy}", g.Key, g.Key, g.Sum(m => m.Due), PeriodKey('D', g.Key)))
                .Where(o => o.Amount != 0));
            var periodic = moves.Where(m => m.Due != 0 && !(k.Immediate || m.Now || m.Settle))
                .GroupBy(m => PeriodFor(k, m.Date, s, off))
                .Select(g => new Obligation(g.Key.Label, g.Key.End, g.Key.Due, g.Sum(m => m.Due), g.Key.Key))
                .Where(o => o.Amount != 0).ToList();
            foreach (var g in moves.Where(m => m.Due != 0 && m.Settle && !k.Immediate).GroupBy(m => m.Date.Year))
            {
                var amount = g.Sum(m => m.Due);
                if (amount == 0) continue;
                var end = new DateTime(g.Key, 12, 31);
                // TNDN: tạm nộp 4 quý thấp hơn tỷ lệ tối thiểu số quyết toán → phần thiếu hạn như tạm nộp quý 4 (tính chậm nộp từ sau 30/01).
                var shortfall = cit ? CitPrepayShortfall(periodic.Where(o => o.PeriodEnd.Year == g.Key).Sum(o => o.Amount), amount, s.CitPrepayMinPercent) : 0;
                if (shortfall > 0)
                    obligations.Add(new Obligation($"Quyết toán năm {g.Key} — tạm nộp thiếu (dưới {s.CitPrepayMinPercent:0.##}%)", end,
                        TaxExtraEndpoints.NextWorkingDay(CitQ4Due(g.Key), off), shortfall, PeriodKey('Y', end)));
                if (amount - shortfall != 0)
                    obligations.Add(new Obligation($"Quyết toán năm {g.Key}", end, TaxExtraEndpoints.NextWorkingDay(CitSettlementDue(g.Key), off), amount - shortfall, PeriodKey('Y', end)));
            }
            obligations.AddRange(periodic);
            // Tiền nộp: phần đã ghi kỳ trừ đúng kỳ (ghi kiểu kỳ khác kiểu đang khai — đổi tháng ↔ quý — thì coi như chưa ghi kỳ); phần chưa ghi loại thuế là của đơn vị.
            var type = k.Contractor ? (s.ContractorTaxPeriod == "M" ? "M" : "D") : quarterly || cit ? "Q" : "M";
            string? KeyOf(TaxAllocations.Allocation a) => a.PeriodType is null || (a.PeriodType is "M" or "Q" && a.PeriodType != type)
                || (k.Contractor && a.PeriodType != type) ? null : a.Key;
            // Nộp từ 01/07/2026 chưa ghi kỳ: để riêng, không tự trừ (trừ khoản phải nộp ngay — nộp theo tờ khai / thông báo).
            bool Hold(DateTime d) => !k.Immediate && d.Date >= NoAutoFrom;
            var payments = own.Select(a => new Payment(a.Date, a.Amount, KeyOf(a), a.PeriodType is null && Hold(a.Date))).ToList();
            decimal paidTotal = own.Sum(a => a.Amount);
            if (!k.Contractor)
            {
                // Số nộp theo ngày trên sổ − mọi phần đã ghi loại thuế của TK này trong ngày.
                var tagged = allocations.Where(a => KindOf(a.Kind).Prefix == k.Prefix).GroupBy(a => a.Date.Date).ToDictionary(g => g.Key, g => g.Sum(a => a.Amount));
                foreach (var g in moves.Where(m => m.Paid != 0).GroupBy(m => m.Date.Date))
                {
                    var rest = g.Sum(m => m.Paid) - tagged.GetValueOrDefault(g.Key);
                    if (rest != 0) payments.Add(new Payment(g.Key, rest, null, Hold(g.Key)));
                    paidTotal += rest;
                }
            }
            var ledger = opening + moves.Sum(m => m.Due) - paidTotal;
            var settled = Settle(obligations, payments, asOf);
            // Khoản phải nộp ngay (thuế khâu nhập khẩu, tiền chậm nộp, phí): nộp theo tờ khai / thông báo, không ước tính chậm nộp, không báo quá hạn
            // (hiện "chưa nộp").
            settled = settled with
            {
                Rows = settled.Rows.Select(r => r.Period.StartsWith(DayPrefix, StringComparison.Ordinal)
                    ? r with { Interest = 0, AccruingInterest = 0, PaidLate = 0, LateDays = 0, OverdueDays = 0 } : r).ToList(),
            };
            list.Add(new KindStatus(k, settled, ledger));
        }
        return list;
    }

    public static void Map(RouteGroupBuilder api)
    {
        var t = api.MapGroup("/tax").RequireAuthorization().CompanyScope();
        TaxAllocations.Map(t);

        t.MapGet("/payment-status", async (HttpContext ctx, Db db, DateTime? asOf) =>
        {
            var companyId = ctx.CompanyId();
            var date = (asOf ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            var s = await SystemExtraEndpoints.SettingsAsync(conn, companyId);
            var all = await StatusAsync(conn, companyId, date, s);
            static string Status(Settled r, DateTime d) =>
                r.Unpaid <= 0 ? (r.PaidLate > 0 ? "late_paid" : "paid") : r.PeriodEnd > d ? "open" : r.OverdueDays > 0 ? "overdue" : "due";
            var rows = all.SelectMany(k => k.Result.Rows.Select(r => new
            {
                kind = k.Kind.Code, kind_name = k.Kind.Name, period_key = r.Key, period = r.Period, period_end = r.PeriodEnd, due = r.Due, amount = r.Amount, paid = r.Paid,
                paid_late = r.PaidLate, last_paid = r.LastPaid, late_days = r.LateDays, interest = r.Interest, unpaid = r.Unpaid, overdue_days = r.OverdueDays,
                accruing = r.AccruingInterest, status = Status(r, date), immediate = r.Period.StartsWith(DayPrefix, StringComparison.Ordinal),
            })).OrderBy(r => r.due).ThenBy(r => r.kind).ToList();
            var summary = all.Select(k => new
            {
                kind = k.Kind.Code, kind_name = k.Kind.Name, account = k.Kind.PayAccount,
                // Loại thuế chính luôn hiện; loại khác chỉ khi có phát sinh / số dư.
                used = k.Kind.Code is "vat" or "cit" or "pit" || k.Result.Rows.Count > 0 || k.Ledger != 0,
                immediate = k.Kind.Immediate,
                amount = k.Result.Rows.Sum(r => r.Amount), paid = k.Result.Rows.Sum(r => r.Paid), unpaid = k.Result.Rows.Sum(r => r.Unpaid),
                overdue = k.Result.Rows.Where(r => r.OverdueDays > 0).Sum(r => r.Unpaid),
                due_soon = k.Result.Rows.Where(r => r.Unpaid > 0 && r.OverdueDays == 0 && r.PeriodEnd <= date).Sum(r => r.Unpaid),
                interest = k.Result.Rows.Sum(r => r.Interest + r.AccruingInterest), advance = k.Result.Advance, unassigned = k.Result.Unassigned,
                ledger_balance = k.Ledger,
            }).ToList();

            var warnings = new List<string>();
            // Thuế nhà thầu còn nợ mà có tiền nộp chưa ghi loại thuế trên cùng TK: có thể đã nộp nhưng đang trừ vào thuế của đơn vị.
            var tags = await TaxAllocations.LoadAsync(conn, null, companyId, date);
            foreach (var k in all.Where(x => x.Kind.Contractor && x.Result.Rows.Any(r => r.Unpaid > 0)))
            {
                var paid = await conn.ExecuteScalarAsync<decimal>($"""
                    select coalesce(sum(l.amount_vnd), 0) from voucher_lines l join vouchers v on v.id = l.voucher_id
                    where v.company_id = @companyId and v.status = 'posted' and v.posting_date <= @date::date and {TaxAllocations.NotReversed}
                      and l.debit_account like @p and l.credit_account like '11%'
                    """, new { companyId, date, p = k.Kind.Prefix + "%" });
                var untagged = paid - tags.Where(a => KindOf(a.Kind).Prefix == k.Kind.Prefix).Sum(a => a.Amount);
                if (untagged > 0)
                    warnings.Add($"{k.Kind.Name} còn {DebtSettlementEndpoints.Vnd(k.Result.Rows.Sum(r => r.Unpaid))} chưa nộp, trong khi có {DebtSettlementEndpoints.Vnd(untagged)} tiền nộp TK {k.Kind.Prefix} "
                        + "chưa ghi loại thuế (đang tính là thuế của đơn vị) — nếu đã nộp thay nhà thầu thì ghi loại thuế, kỳ ở Chứng từ nộp thuế.");
            }
            foreach (var k in all.Where(x => x.Result.Unassigned > 0))
                warnings.Add($"{k.Kind.Name}: {DebtSettlementEndpoints.Vnd(k.Result.Unassigned)} đã nộp từ {NoAutoFrom:dd'/'MM'/'yyyy} chưa ghi kỳ nên chưa trừ vào kỳ nào"
                    + $"{(k.Result.Rows.Any(r => r.Unpaid > 0) ? " — số còn nợ, quá hạn, tiền chậm nộp dưới đây có thể cao hơn thực tế" : "")}. Ghi kỳ ở Chứng từ nộp thuế.");
            foreach (var r in rows.Where(r => r.status == "overdue"))
                warnings.Add($"{r.kind_name} {r.period.ToLowerInvariant()} quá hạn {r.overdue_days} ngày (hạn {r.due:dd'/'MM'/'yyyy}), còn nợ {DebtSettlementEndpoints.Vnd(r.unpaid)} — "
                    + $"tiền chậm nộp tạm tính {DebtSettlementEndpoints.Vnd(r.accruing)}.");
            // Kỳ có thuế đầu ra và đầu vào nhưng chưa lập bút toán khấu trừ (KT): số GTGT phải nộp đang cao hơn thực tế.
            if (all.First(k => k.Kind.Code == "vat").Result.Rows.Count > 0)
            {
                var quarterly = s.VatPeriod == "Q";
                var off = s.Holidays.Select(d => d.Date).ToHashSet();
                var months = await conn.QueryAsync<(DateTime Date, bool HasOut, bool HasIn, bool HasKt)>("""
                    select date_trunc('month', posting_date)::timestamp,
                           bool_or(account like '33311%' and credit > 0), bool_or(account like '133%' and debit > 0 and voucher_type <> 'KT'),
                           bool_or(voucher_type = 'KT')
                    from ledger_entries where company_id = @companyId and posting_date <= @date::date and (account like '33311%' or account like '133%')
                    group by 1
                    """, new { companyId, date });
                foreach (var g in months.GroupBy(m => PeriodOf(m.Date, quarterly, false, off)).Where(g => g.Key.End <= date))
                    if (g.Any(m => m.HasOut) && g.Any(m => m.HasIn) && !g.Any(m => m.HasKt))
                        warnings.Add($"Thuế GTGT {g.Key.Label.ToLowerInvariant()}: chưa lập bút toán khấu trừ thuế đầu vào (màn Khấu trừ thuế GTGT cuối kỳ) — số phải nộp đang tính trên thuế đầu ra.");
            }
            return Results.Ok(new
            {
                as_of = date, vat_period = s.VatPeriod, no_auto_from = NoAutoFrom, rows, summary, warnings,
                totals = new { unpaid = summary.Sum(x => x.unpaid), overdue = summary.Sum(x => x.overdue), interest = summary.Sum(x => x.interest), advance = summary.Sum(x => x.advance),
                    unassigned = summary.Sum(x => x.unassigned) },
                note = "Tiền chậm nộp là số ước tính (0,03%/ngày trên số nộp chậm, từ ngày tiếp theo hạn nộp đến ngày liền kề trước ngày nộp) — số chính thức theo "
                    + "thông báo của cơ quan thuế. TNDN theo số ghi nhận từng quý, hạn ngày 30 tháng đầu quý sau; bút toán chênh lệch quyết toán năm (lập ở màn Quyết toán 03/TNDN) "
                    + "hạn ngày cuối tháng thứ 3 năm sau — riêng phần làm tổng tạm nộp 4 quý thấp hơn tỷ lệ tối thiểu (Hệ thống › Tuỳ chọn, mặc định 80%) hạn như tạm nộp quý 4. "
                    + (s.ContractorTaxPeriod == "M" ? "Thuế nhà thầu nước ngoài khai theo tháng, hạn ngày 20 tháng sau. " : "Thuế nhà thầu nước ngoài khai từng lần phát sinh, hạn ngày thứ 10. ")
                    + $"Tiền nộp từ {NoAutoFrom:dd'/'MM'/'yyyy} trừ đúng khoản người nộp thuế chọn, không tự trừ vào khoản đến hạn sớm nhất (Điều 14 Luật 108/2025/QH15). "
                    + "Thuế khâu nhập khẩu (GTGT, xuất nhập khẩu, TTĐB, bảo vệ môi trường của hàng nhập khẩu) phải nộp ngay theo tờ khai — không ước tính chậm nộp.",
            });
        }).RequirePerm(Perm.ReportView);

        // Ghi nhận tiền chậm nộp (theo ước tính hoặc thông báo của cơ quan thuế): Nợ 811 / Có 3339, ghi sổ ngay.
        t.MapPost("/late-interest", async (HttpContext ctx, Db db, VoucherService vouchers, LateInterestInput i) =>
        {
            var k = Kinds.FirstOrDefault(x => x.Code == i.Kind && !x.Immediate) ?? throw new ErpException("Loại thuế không hợp lệ.");
            if (i.Amount <= 0) throw new ErpException("Số tiền chậm nộp phải lớn hơn 0.");
            if (decimal.Round(i.Amount, 0) != i.Amount) throw new ErpException("Số tiền VND không có số lẻ.");
            var companyId = ctx.CompanyId();
            var desc = string.IsNullOrWhiteSpace(i.Description)
                ? $"Tiền chậm nộp {char.ToLowerInvariant(k.Name[0])}{k.Name[1..]} đến ngày {i.Date:dd'/'MM'/'yyyy}"
                : i.Description.Trim();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var vid = await vouchers.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), new VoucherInput("PK", null, i.Date.Date, null, null, null, null, null,
                desc, "VND", 1, null, null, 0, true, [new VoucherLineInput("811", "3339", i.Amount, desc, null, null)]));
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { id = vid, voucher_no = no, voucher_type = "PK" });
        }).RequirePerm(Perm.VoucherPost);

        t.MapPost("/payments", async (HttpContext ctx, Db db, VoucherService vouchers, TaxPayInput i) =>
        {
            var k = Kinds.FirstOrDefault(x => x.Code == i.Kind) ?? throw new ErpException("Loại thuế không hợp lệ.");
            if (i.Amount <= 0) throw new ErpException("Số tiền nộp phải lớn hơn 0.");
            if (decimal.Round(i.Amount, 0) != i.Amount) throw new ErpException("Số tiền VND không có số lẻ.");
            var cash = (i.CashAccount ?? "").Trim();
            if (!cash.StartsWith("111") && !cash.StartsWith("112")) throw new ErpException("TK tiền phải là 111x (tiền mặt) hoặc 112x (ngân hàng).");
            var bank = cash.StartsWith("112");
            if (bank && i.BankAccountId is null) throw new ErpException("Chọn tài khoản ngân hàng.");
            var companyId = ctx.CompanyId();
            var desc = string.IsNullOrWhiteSpace(i.Description) ? $"Nộp {char.ToLowerInvariant(k.Name[0])}{k.Name[1..]}" : i.Description.Trim(); // "Nộp thuế GTGT"
            var type = bank ? "BN" : "PC";
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var vid = await vouchers.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), new VoucherInput(type, null, i.Date.Date, null, null, null, null, null,
                desc, "VND", 1, bank ? i.BankAccountId : null, cash, 0, true, [new VoucherLineInput(k.PayAccount, cash, i.Amount, desc, null, null)]));
            await TaxAllocations.SaveAsync(conn, tx, companyId, ctx.UserId(), vid, [new TaxAllocationInput(k.Code, i.PeriodType, i.PeriodEnd?.Date, i.Amount)]);
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { id = vid, voucher_no = no, voucher_type = type });
        }).RequirePerm(Perm.VoucherPost);
    }
}
