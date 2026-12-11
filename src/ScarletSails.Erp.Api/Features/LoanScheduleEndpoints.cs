using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record LoanScheduleRowInput(DateTime DueDate, decimal Principal, decimal Interest, string? Note);
public sealed record LoanScheduleRowsInput(List<LoanScheduleRowInput>? Rows);

/// <param name="Rate">Khế ước ngoại tệ: tỷ giá của chứng từ trả nợ (trống = tỷ giá trong danh mục tại ngày trả).</param>
public sealed record LoanRepayInput(DateTime Date, decimal? Principal, decimal? Interest, string? CashAccount, int? BankAccountId, string? Description,
    decimal? Rate = null);

/// <summary>
/// Lịch trả nợ khế ước vay (theo cách trả gốc khai ở khế ước) đối chiếu với số đã trả thực tế trên sổ; trả nợ gốc + lãi một bấm
/// (Nợ 341 / Nợ 335 phần lãi đã trích, phần còn lại Nợ 635 / Có 111, 112). Khế ước ngoại tệ: mọi số theo nguyên tệ (dư nợ = Có − Nợ nguyên tệ TK 341
/// của khế ước), trả nợ bằng chứng từ ngoại tệ (1112 / 1122). Lãi quá hạn: gốc quá hạn theo lịch × (lãi suất quá hạn − lãi suất trong hạn).
/// Lãi chậm trả trên tiền lãi: tiền lãi theo lịch đến hạn chưa trả × lãi suất chậm trả (≤ 10%/năm); tiền lãi đã trả = Nợ 335 / 635 của khế ước có TK đối
/// ứng khác 335 / 635 (bút toán trích lãi không tính).
/// </summary>
public static class LoanScheduleEndpoints
{
    /// <param name="Decimals">Số lẻ của loại tiền khế ước.</param>
    internal sealed record Loan(int Id, string Code, string? ContractNo, string? LenderName, string Account, string Currency, decimal Amount, decimal InterestRate,
        DateTime? StartDate, DateTime? EndDate, decimal OpeningBalance, string RepaymentMethod, int? TermMonths, int? PaymentDay, bool AccrueInterest, DateTime CompanyStart,
        decimal? OverdueRate, int Decimals, decimal? LateRate, string Direction = "borrow")
    {
        public bool Foreign => Currency != "VND";
        /// <summary>Khế ước cho vay (121): gốc 128x / 228x dư Nợ, lãi 515, lãi dự thu 1388 — các truy vấn đổi tài khoản và dấu.</summary>
        public bool Lend => Direction == "lend";
        /// <summary>Mẫu TK gốc, TK lãi (635 / 515), TK lãi đã trích / dự thu (335 / 1388); dấu: 1 = vay (Có tăng nợ), −1 = cho vay (Nợ tăng).</summary>
        public string PAcc => Lend ? (Account.StartsWith("228") ? "228%" : "128%") : "341%";
        public string IAcc => Lend ? "515%" : "635%";
        public string AAcc => Lend ? "1388%" : "335%";
        public int S => Lend ? -1 : 1;
        /// <summary>Gốc đã trả trước ngày bắt đầu dùng phần mềm (số vay − dư nợ đầu kỳ) khi khế ước vay trước ngày đó.</summary>
        public decimal RepaidBefore => StartDate is DateTime s && s < CompanyStart ? Math.Max(0, Amount - OpeningBalance) : 0;
    }

    /// <summary>Số theo loại tiền khế ước (khế ước VND: VND); InterestExpense luôn VND, không gồm chênh lệch đánh giá tỷ giá (TG).</summary>
    internal sealed record Position(decimal Outstanding, decimal Drawn, decimal Repaid, decimal InterestExpense, decimal Accrued);

    internal static async Task<Loan> LoadAsync(System.Data.IDbConnection conn, int companyId, int id, System.Data.IDbTransaction? tx = null)
        => await conn.QuerySingleOrDefaultAsync<Loan>("""
            select l.id as "Id", l.code as "Code", l.contract_no as "ContractNo", p.name as "LenderName", l.account as "Account", trim(l.currency) as "Currency",
                   l.amount as "Amount", l.interest_rate as "InterestRate", l.start_date::timestamp as "StartDate", l.end_date::timestamp as "EndDate",
                   l.opening_balance as "OpeningBalance", l.repayment_method as "RepaymentMethod", l.term_months as "TermMonths", l.payment_day as "PaymentDay",
                   l.accrue_interest as "AccrueInterest", c.start_date::timestamp as "CompanyStart", l.overdue_rate as "OverdueRate",
                   coalesce((select cu.decimals::int from currencies cu where cu.code = l.currency), 0) as "Decimals", l.late_interest_rate as "LateRate",
                   l.direction as "Direction"
            from loan_contracts l join companies c on c.id = l.company_id left join partners p on p.id = l.lender_id
            where l.company_id = @companyId and l.id = @id
            """, new { companyId, id }, tx) ?? throw new ErpException("Không tìm thấy khế ước vay.", 404);

    internal static async Task<Position> PositionAsync(System.Data.IDbConnection conn, int companyId, Loan l, DateTime asOf, System.Data.IDbTransaction? tx = null)
    {
        // Khế ước ngoại tệ: cột nguyên tệ của các dòng cùng loại tiền (dòng VND thuần như đánh giá tỷ giá không đổi dư nợ nguyên tệ).
        var p = await conn.QuerySingleAsync<(decimal Drawn, decimal Repaid, decimal Expense, decimal Accrued)>("""
            select coalesce(sum(case when @fx then (case when @s = 1 then credit_fc else debit_fc end) else (case when @s = 1 then credit else debit end) end)
                       filter (where account like @p and (not @fx or trim(currency) = @cur)), 0),
                   coalesce(sum(case when @fx then (case when @s = 1 then debit_fc else credit_fc end) else (case when @s = 1 then debit else credit end) end)
                       filter (where account like @p and (not @fx or trim(currency) = @cur)), 0),
                   coalesce(sum((debit - credit) * @s) filter (where account like @i and voucher_type <> 'TG'), 0),
                   coalesce(sum(case when @fx then credit_fc - debit_fc else credit - debit end * @s) filter (where account like @a and (not @fx or trim(currency) = @cur)), 0)
            from ledger_entries where company_id = @companyId and loan_id = @id and posting_date <= @asOf::date
            """, new { companyId, id = l.Id, asOf = asOf.Date, fx = l.Foreign, cur = l.Currency, p = l.PAcc, i = l.IAcc, a = l.AAcc, s = l.S }, tx);
        return new Position(l.OpeningBalance + p.Drawn - p.Repaid, p.Drawn, p.Repaid, p.Expense, p.Accrued);
    }

    /// <summary>Giải ngân (+) / trả gốc (−) theo ngày, theo loại tiền khế ước.</summary>
    internal static async Task<List<(DateTime Date, decimal Change)>> ChangesAsync(System.Data.IDbConnection conn, int companyId, Loan l, DateTime upTo,
        System.Data.IDbTransaction? tx = null)
        => (await conn.QueryAsync<(DateTime Date, decimal Change)>("""
            select posting_date::timestamp, sum(case when @fx then credit_fc - debit_fc else credit - debit end * @s) from ledger_entries
            where company_id = @companyId and loan_id = @id and account like @p and posting_date <= @upTo::date and (not @fx or trim(currency) = @cur)
            group by 1 having sum(case when @fx then credit_fc - debit_fc else credit - debit end * @s) <> 0 order by 1
            """, new { companyId, id = l.Id, upTo = upTo.Date, fx = l.Foreign, cur = l.Currency, p = l.PAcc, s = l.S }, tx)).ToList();

    /// <summary>Tiền lãi đã trả theo ngày (loại tiền khế ước): Nợ 335 / 635 của khế ước, TK đối ứng khác 335 / 635, bỏ đánh giá tỷ giá.</summary>
    internal static async Task<List<(DateTime Date, decimal Amount)>> InterestPaidAsync(System.Data.IDbConnection conn, int companyId, Loan l, DateTime upTo,
        System.Data.IDbTransaction? tx = null)
        => (await conn.QueryAsync<(DateTime Date, decimal Amount)>("""
            select posting_date::timestamp, sum(case when @fx then debit_fc - credit_fc else debit - credit end * @s) from ledger_entries
            where company_id = @companyId and loan_id = @id and (account like @a or account like @i)
              and coalesce(contra_account, '') not like @a and coalesce(contra_account, '') not like @i and voucher_type <> 'TG'
              and posting_date <= @upTo::date and (not @fx or trim(currency) = @cur)
            group by 1 having sum(case when @fx then debit_fc - credit_fc else debit - credit end * @s) <> 0 order by 1
            """, new { companyId, id = l.Id, upTo = upTo.Date, fx = l.Foreign, cur = l.Currency, a = l.AAcc, i = l.IAcc, s = l.S }, tx)).ToList();

    /// <param name="Penalty">Lãi quá hạn (phần chênh lãi suất trên gốc quá hạn).</param>
    /// <param name="Late">Lãi chậm trả trên tiền lãi đến hạn chưa trả.</param>
    internal sealed record LoanInterest(decimal Normal, decimal Penalty, decimal Late)
    {
        public decimal Total => Normal + Penalty + Late;
    }

    /// <summary>Lãi trong hạn + lãi quá hạn (phần chênh) + lãi chậm trả trên tiền lãi của khoảng [from, to] theo loại tiền khế ước.</summary>
    internal static async Task<LoanInterest> InterestAsync(System.Data.IDbConnection conn, int companyId, Loan l, DateTime from, DateTime to,
        System.Data.IDbTransaction? tx = null)
    {
        if (to < from) return new(0, 0, 0);
        var changes = await ChangesAsync(conn, companyId, l, to, tx);
        var normal = LoanRules.Interest(l.OpeningBalance, changes, from, to, l.InterestRate, l.Decimals);
        var surcharge = LoanRules.Surcharge(l.InterestRate, l.OverdueRate);
        var lateRate = l.LateRate ?? 0;
        if (surcharge <= 0 && lateRate <= 0) return new(normal, 0, 0);
        var plan = await PlanAsync(conn, l, tx);
        var penalty = surcharge > 0
            ? LoanRules.PenaltyInterest(LoanRules.OverdueFunc(plan, l.EndDate, l.OpeningBalance, l.RepaidBefore, changes), from, to, surcharge, l.Decimals)
            : 0;
        decimal late = 0;
        var dues = plan.Count > 0 ? plan : InterestDues(l, changes);
        if (lateRate > 0 && dues.Count > 0)
        {
            var paid = await InterestPaidAsync(conn, companyId, l, to, tx);
            late = LoanRules.PenaltyInterest(d => LoanRules.OverdueInterestOn(d, dues, l.CompanyStart, paid), from, to, lateRate, l.Decimals);
        }
        return new(normal, penalty, late);
    }

    /// <summary>Khế ước không có lịch trả nợ: kỳ trả lãi theo ngày trả lãi / ngày đáo hạn (LoanRules.InterestDues), tính từ ngày vay (không có: ngày dùng phần mềm).</summary>
    internal static List<LoanRules.Installment> InterestDues(Loan l, IReadOnlyList<(DateTime Date, decimal Change)> changes)
        => LoanRules.InterestDues(l.StartDate ?? l.CompanyStart, l.EndDate, l.PaymentDay, l.OpeningBalance, changes, l.InterestRate, l.Decimals);

    /// <summary>Tỷ giá trong danh mục tại ngày (khế ước VND: 1).</summary>
    internal static async Task<decimal?> RateAsync(System.Data.IDbConnection conn, Loan l, DateTime date, System.Data.IDbTransaction? tx = null)
        => l.Foreign ? await CashCountEndpoints.DayRate(conn, tx, l.Currency, date) : 1m;

    internal static async Task<List<LoanRules.ScheduleRow>> RowsAsync(System.Data.IDbConnection conn, int loanId, System.Data.IDbTransaction? tx = null)
        => (await conn.QueryAsync<LoanRules.ScheduleRow>("""
            select due_date::timestamp as "DueDate", principal as "Principal", interest as "Interest", note as "Note"
            from loan_schedule_rows where loan_id = @loanId order by seq
            """, new { loanId }, tx)).ToList();

    /// <summary>Lịch trả nợ của khế ước: theo ngân hàng (custom) hoặc theo công thức; thiếu thông tin → rỗng.</summary>
    internal static async Task<List<LoanRules.Installment>> PlanAsync(System.Data.IDbConnection conn, Loan l, System.Data.IDbTransaction? tx = null)
    {
        if (l.RepaymentMethod == "custom") return LoanRules.FromRows(l.Amount, await RowsAsync(conn, l.Id, tx));
        return l.RepaymentMethod != "none" && l.Amount > 0 && l.StartDate is DateTime sd && l.TermMonths is int tm
            ? LoanRules.Schedule(l.Amount, l.InterestRate, sd, tm, l.PaymentDay, l.RepaymentMethod, l.Decimals) : [];
    }

    internal sealed record LoanDue(int LoanId, string Code, string? LenderName, int? Seq, DateTime Due, decimal Principal, decimal Interest, bool Overdue);

    /// <summary>
    /// Khoản trả nợ vay còn phải trả tính từ ngày asOf (khế ước đang dùng còn dư nợ, VND): theo lịch — gốc còn thiếu của kỳ đã quá hạn, gốc + lãi
    /// dự kiến của các kỳ tới; khế ước chưa khai cách trả nợ → toàn bộ dư nợ gốc vào ngày đáo hạn, tiền lãi theo kỳ trả lãi (ngày trả lãi hằng tháng,
    /// kỳ cuối ngày đáo hạn — InterestDues; kỳ tới tính trên dư nợ tại asOf) — Seq null. Khế ước ngoại tệ quy đổi theo tỷ giá danh mục tại ngày asOf
    /// (chưa có tỷ giá → bỏ qua).
    /// </summary>
    /// <param name="lend">Khế ước cho vay (121): kỳ thu nợ — khoản thu của dự báo dòng tiền.</param>
    internal static async Task<List<LoanDue>> DuesAsync(System.Data.IDbConnection conn, int companyId, DateTime asOf, bool lend = false)
    {
        var list = new List<LoanDue>();
        var ids = await conn.QueryAsync<int>(
            "select id from loan_contracts where company_id = @companyId and is_active and direction = @dir order by code", new { companyId, dir = lend ? "lend" : "borrow" });
        foreach (var id in ids)
        {
            var l = await LoadAsync(conn, companyId, id);
            var pos = await PositionAsync(conn, companyId, l, asOf);
            var plan = await PlanAsync(conn, l);
            var unplanned = plan.Count == 0;
            var dues = unplanned ? InterestDues(l, await ChangesAsync(conn, companyId, l, asOf)) : plan;
            // Đã trả hết gốc: chỉ còn tiền lãi đến hạn quá hạn chưa trả (nếu có).
            if (pos.Outstanding <= 0 && dues.Count == 0) continue;
            if (await RateAsync(conn, l, asOf) is not decimal rate) continue;
            decimal V(decimal x) => decimal.Round(x * rate, 0, MidpointRounding.AwayFromZero);
            if (dues.Count == 0)
            {
                if (l.EndDate is DateTime e) list.Add(new(l.Id, l.Code, l.LenderName, null, e, V(pos.Outstanding), 0, e < asOf.Date));
                continue;
            }
            var repaid = l.RepaidBefore + pos.Repaid;
            var interestLeft = LoanRules.InterestLeft(dues, l.CompanyStart, (await InterestPaidAsync(conn, companyId, l, asOf)).Sum(p => p.Amount));
            decimal cum = 0;
            for (var k = 0; k < dues.Count; k++)
            {
                var i = dues[k];
                cum += i.Principal;
                // Không có lịch: gốc còn nợ trả cả khi đáo hạn (kỳ cuối).
                var left = unplanned ? (k == dues.Count - 1 ? Math.Max(0, pos.Outstanding) : 0) : Math.Max(0, Math.Min(i.Principal, cum - repaid));
                // Kỳ đã quá hạn: gốc + tiền lãi theo lịch còn thiếu (kỳ trước ngày dùng phần mềm: lãi coi như đã trả); kỳ tới: gốc + lãi chưa trả trước.
                if (left + interestLeft[k] <= 0 || pos.Outstanding <= 0 && i.DueDate >= asOf.Date) continue;
                list.Add(new(l.Id, l.Code, l.LenderName, unplanned ? null : i.Seq, i.DueDate, V(left), V(interestLeft[k]), i.DueDate < asOf.Date));
            }
        }
        return list;
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/loans").RequireAuthorization().CompanyScope();

        g.MapGet("/{id:int}/schedule", async (HttpContext ctx, Db db, int id, DateTime? asOf) =>
        {
            var companyId = ctx.CompanyId();
            var date = (asOf ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            var l = await LoadAsync(conn, companyId, id);
            var pos = await PositionAsync(conn, companyId, l, date);
            var warnings = new List<string>();
            var plan = await PlanAsync(conn, l);
            string Money(decimal v) => l.Foreign ? $"{v.ToString("#,0.##", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"))} {l.Currency}" : DebtSettlementEndpoints.Vnd(v);
            if (l.RepaymentMethod == "none")
                warnings.Add("Khế ước chưa khai cách trả nợ gốc — chọn ở danh mục Khế ước vay, hoặc nhập lịch theo ngân hàng.");
            else if (l.RepaymentMethod == "custom" && plan.Count == 0)
                warnings.Add("Chưa nhập lịch trả nợ theo ngân hàng — bấm Lịch theo ngân hàng để nhập hoặc dán từ Excel.");
            else if (plan.Count == 0)
                warnings.Add("Cần khai số tiền vay, ngày vay và số tháng vay để lập lịch trả nợ.");
            if (l.RepaymentMethod == "custom" && plan.Count > 0 && plan.Sum(i => i.Principal) != l.Amount)
                warnings.Add($"Tổng gốc theo lịch ngân hàng {Money(plan.Sum(i => i.Principal))} khác số tiền vay trên khế ước {Money(l.Amount)}.");

            // Gốc đã trả luỹ kế = trả trên sổ + phần đã trả trước ngày bắt đầu dùng phần mềm (số vay − dư nợ đầu kỳ).
            var repaid = l.RepaidBefore + pos.Repaid;
            // Tiền lãi theo lịch đã trả: Nợ 335 / 635 của khế ước (không tính bút toán trích lãi), trừ dần từ kỳ sớm nhất.
            var interestPaid = await InterestPaidAsync(conn, companyId, l, date);
            var interestLeft = LoanRules.InterestLeft(plan, l.CompanyStart, interestPaid.Sum(p => p.Amount));
            decimal cum = 0;
            var rows = plan.Select((i, k) =>
            {
                cum += i.Principal;
                var pLeft = Math.Max(0, Math.Min(i.Principal, cum - repaid));
                var iLeft = interestLeft[k];
                var status = pLeft == 0 && iLeft == 0 ? "paid" : i.DueDate < date ? "overdue" : pLeft < i.Principal || iLeft < i.Interest ? "partial" : "upcoming";
                return new
                {
                    seq = i.Seq, due_date = i.DueDate, opening = i.Opening, principal = i.Principal, interest = i.Interest, payment = i.Payment, closing = i.Closing,
                    principal_left = pLeft, interest_left = iLeft, status,
                };
            }).ToList();
            var overdue = LoanRules.OverduePrincipal(plan, repaid, date);
            if (overdue > 0) warnings.Add($"Gốc quá hạn theo lịch: {Money(overdue)} — kiểm tra đã ghi trả nợ đúng khế ước chưa; gốc quá hạn chịu lãi quá hạn "
                                          + $"{LoanRules.OverdueRate(l.InterestRate, l.OverdueRate):0.##}%/năm.");
            // Tiền lãi đến hạn theo lịch chưa trả (lãi chậm trả trên tiền lãi nếu khế ước có khai). Không có lịch: kỳ trả lãi theo ngày trả lãi / đáo hạn.
            var changes = await ChangesAsync(conn, companyId, l, date);
            var dues = plan.Count > 0 ? plan : InterestDues(l, changes);
            var duesLeft = plan.Count > 0 ? interestLeft : LoanRules.InterestLeft(dues, l.CompanyStart, interestPaid.Sum(p => p.Amount));
            Func<DateTime, decimal> overdueInterestFn = d => LoanRules.OverdueInterestOn(d, dues, l.CompanyStart, interestPaid);
            var overdueInterest = overdueInterestFn(date);
            var interestSince = LoanRules.OverdueSince(overdueInterestFn, l.CompanyStart, date);
            if (overdueInterest > 0)
                warnings.Add($"Tiền lãi đến hạn {(plan.Count > 0 ? "theo lịch" : l.PaymentDay is int pd ? $"(trả lãi ngày {pd} hằng tháng, kỳ cuối ngày đáo hạn)" : "(trả cả lãi khi đáo hạn)")} chưa trả: "
                             + Money(overdueInterest) + (interestSince is DateTime isd ? $" (từ {isd:dd'/'MM'/'yyyy})" : "")
                             + " — kiểm tra đã ghi trả lãi đúng khế ước chưa; "
                             + (l.LateRate is > 0 ? $"tiền lãi chậm trả chịu lãi {l.LateRate:0.##}%/năm." : "khế ước chưa khai lãi chậm trả trên tiền lãi (tối đa 10%/năm)."));
            var next = rows.FirstOrDefault(r => r.status is "upcoming" or "partial");
            if (l.EndDate is DateTime e && e < date && pos.Outstanding > 0)
                warnings.Add($"Khế ước đã quá ngày đáo hạn {e:dd'/'MM'/'yyyy} mà còn dư nợ {Money(pos.Outstanding)}.");
            var planEnd = plan.Count > 0 ? plan[^1].DueDate : (DateTime?)null;
            if (planEnd is DateTime pe && l.EndDate is DateTime ed && pe.Date != ed.Date)
                warnings.Add($"Kỳ trả cuối theo lịch ({pe:dd'/'MM'/'yyyy}) khác ngày đáo hạn trên khế ước ({ed:dd'/'MM'/'yyyy}).");
            // Lãi tạm tính từ đầu tháng đến ngày xem (chưa trích): lãi trong hạn + lãi quá hạn (phần chênh trên gốc quá hạn).
            var monthStart = new DateTime(date.Year, date.Month, 1);
            var from = monthStart < l.CompanyStart ? l.CompanyStart : monthStart;
            var mi = await InterestAsync(conn, companyId, l, from, date);
            // Lãi của tháng đã ghi chi phí 635 (trích lãi LV đã chạy / trả lãi thẳng vào chi phí) — không gợi ý trả trùng.
            var monthBooked = await conn.ExecuteScalarAsync<decimal>("""
                select coalesce(sum(case when @fx then debit_fc - credit_fc else debit - credit end * @s), 0) from ledger_entries
                where company_id = @companyId and loan_id = @id and account like @i and voucher_type <> 'TG'
                  and posting_date between @from::date and @date::date and (not @fx or trim(currency) = @cur)
                """, new { companyId, id = l.Id, from, date, fx = l.Foreign, cur = l.Currency, i = l.IAcc, s = l.S });
            var overdueFn = LoanRules.OverdueFunc(plan, l.EndDate, l.OpeningBalance, l.RepaidBefore, changes);
            var since = LoanRules.OverdueSince(overdueFn, l.CompanyStart, date);
            var rate = await RateAsync(conn, l, date);
            if (l.Foreign && rate is null) warnings.Add($"Chưa có tỷ giá {l.Currency} đến ngày {date:dd'/'MM'/'yyyy} — số quy đổi VND để trống.");
            // Khế ước ngoại tệ: giá trị dư nợ gốc ghi sổ VND (gồm các lần đánh giá lại cuối kỳ đã ghi cho khế ước) và phần chênh lệch chưa đánh giá so với tỷ giá ngày xem.
            decimal? bookVnd = l.Foreign ? (await PeriodEndService.LoanBookVndAsync(conn, companyId, date)).GetValueOrDefault(l.Id) : null;
            decimal? outstandingVnd = rate is decimal r2 ? decimal.Round(pos.Outstanding * r2, 0, MidpointRounding.AwayFromZero) : null;

            return Results.Ok(new
            {
                loan = new
                {
                    id = l.Id, code = l.Code, contract_no = l.ContractNo, lender_name = l.LenderName, account = l.Account, currency = l.Currency, amount = l.Amount,
                    interest_rate = l.InterestRate, start_date = l.StartDate, end_date = l.EndDate, repayment_method = l.RepaymentMethod, term_months = l.TermMonths,
                    payment_day = l.PaymentDay, accrue_interest = l.AccrueInterest, decimals = l.Decimals,
                    overdue_rate = LoanRules.OverdueRate(l.InterestRate, l.OverdueRate), overdue_rate_set = l.OverdueRate is not null,
                    late_interest_rate = l.LateRate,
                },
                as_of = date,
                outstanding = pos.Outstanding, drawn = pos.Drawn, repaid, interest_expense = pos.InterestExpense, accrued_interest = pos.Accrued,
                month_interest = mi.Normal, month_penalty = mi.Penalty, month_late = mi.Late, month_booked = monthBooked, overdue_principal = overdue,
                overdue_interest = overdueInterest, overdue_interest_since = interestSince,
                overdue_interest_days = interestSince is DateTime isd2 ? (date - isd2).Days + 1 : 0,
                // Tiền lãi theo lịch đến hạn tới hết ngày xem (kể cả kỳ đến hạn hôm nay) còn chưa trả — gợi ý số lãi khi trả nợ.
                interest_due = dues.Select((i, k) => i.DueDate <= date ? duesLeft[k] : 0).Sum(),
                overdue_now = overdueFn(date), overdue_since = since, overdue_days = since is DateTime sd2 ? (date - sd2).Days + 1 : 0,
                rate, outstanding_vnd = outstandingVnd, book_vnd = bookVnd,
                unrealized_fx = l.Foreign && outstandingVnd is decimal ov && bookVnd is decimal bv ? ov - bv : (decimal?)null,
                next = next is null ? null : new { next.seq, next.due_date, principal = next.principal_left, next.interest },
                plan_total = new { principal = plan.Sum(i => i.Principal), interest = plan.Sum(i => i.Interest) },
                rows, warnings,
            });
        }).RequirePerm(Perm.ReportView);

        // Lịch theo ngân hàng: đọc (kèm lịch theo công thức để điền sẵn) / lưu (thay cả lịch, chuyển cách trả nợ sang "custom"; danh sách trống = bỏ lịch).
        g.MapGet("/{id:int}/schedule-rows", async (HttpContext ctx, Db db, int id, string? formula) =>
        {
            await using var conn = await db.OpenAsync();
            var l = await LoadAsync(conn, ctx.CompanyId(), id);
            var rows = await RowsAsync(conn, id);
            var method = formula is "bullet" or "equal_principal" or "annuity" ? formula : l.RepaymentMethod is "bullet" or "equal_principal" or "annuity" ? l.RepaymentMethod : "equal_principal";
            var generated = l.Amount > 0 && l.StartDate is DateTime sd && l.TermMonths is int tm
                ? LoanRules.Schedule(l.Amount, l.InterestRate, sd, tm, l.PaymentDay, method, l.Decimals) : [];
            return Results.Ok(new
            {
                loan = new { id = l.Id, code = l.Code, amount = l.Amount, repayment_method = l.RepaymentMethod, start_date = l.StartDate, term_months = l.TermMonths },
                rows = rows.Select(r => new { due_date = r.DueDate, principal = r.Principal, interest = r.Interest, note = r.Note }),
                formula = method,
                generated = generated.Select(i => new { due_date = i.DueDate, principal = i.Principal, interest = i.Interest, note = (string?)null }),
            });
        }).RequirePerm(Perm.ReportView);

        g.MapPut("/{id:int}/schedule-rows", async (HttpContext ctx, Db db, int id, LoanScheduleRowsInput i) =>
        {
            var companyId = ctx.CompanyId();
            var rows = (i.Rows ?? []).Select(r => new LoanRules.ScheduleRow(r.DueDate.Date, r.Principal, r.Interest,
                string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim()[..Math.Min(r.Note.Trim().Length, 200)])).ToList();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var l = await LoadAsync(conn, companyId, id, tx);
            if (rows.Count > 0 && LoanRules.ValidateRows(rows, l.Decimals) is string err) throw new ErpException(err);
            await conn.ExecuteAsync("delete from loan_schedule_rows where loan_id = @id", new { id }, tx);
            var seq = 0;
            foreach (var r in rows)
                await conn.ExecuteAsync("""
                    insert into loan_schedule_rows(loan_id, seq, due_date, principal, interest, note) values (@id, @seq, @DueDate, @Principal, @Interest, @Note)
                    """, new { id, seq = ++seq, r.DueDate, r.Principal, r.Interest, r.Note }, tx);
            var method = rows.Count > 0 ? "custom" : l.RepaymentMethod == "custom" ? "none" : l.RepaymentMethod;
            await conn.ExecuteAsync("update loan_contracts set repayment_method = @method, term_months = coalesce(@term, term_months) where id = @id",
                new { id, method, term = rows.Count > 0 ? rows.Count : (int?)null }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "loan-schedule", id,
                rows.Count > 0 ? $"{l.Code}: lịch ngân hàng {rows.Count} kỳ, gốc {rows.Sum(r => r.Principal):0}" : $"{l.Code}: bỏ lịch ngân hàng");
            await tx.CommitAsync();
            return Results.Ok(new { rows = rows.Count, repayment_method = method });
        }).RequirePerm(Perm.CatEdit);

        // Tổng hợp tình hình khế ước cho vay (121): theo loại tiền khế ước — dư nợ gốc đầu kỳ, cho vay thêm, thu hồi gốc, dư nợ cuối kỳ, gốc quá hạn theo lịch,
        // lãi ghi nhận 515 trong kỳ (VND), lãi đã thu trong kỳ, lãi dự thu còn phải thu (1388) cuối kỳ, đáo hạn.
        api.MapGroup("/reports").RequireAuthorization().CompanyScope().MapGet("/lendings", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var ids = await conn.QueryAsync<int>("select id from loan_contracts where company_id = @companyId and direction = 'lend' order by code", new { companyId });
            var rows = new List<object>();
            foreach (var id in ids)
            {
                var l = await LoadAsync(conn, companyId, id);
                var open = await PositionAsync(conn, companyId, l, from.Date.AddDays(-1));
                var close = await PositionAsync(conn, companyId, l, to.Date);
                var plan = await PlanAsync(conn, l);
                var received = (await InterestPaidAsync(conn, companyId, l, to.Date)).Where(x => x.Date >= from.Date).Sum(x => x.Amount);
                var overdue = plan.Count > 0 ? LoanRules.OverduePrincipal(plan, l.RepaidBefore + close.Repaid, to.Date.AddDays(1))
                    : l.EndDate is DateTime e && e < to.Date ? Math.Max(0, close.Outstanding) : 0;
                rows.Add(new
                {
                    id = l.Id, code = l.Code, contract_no = l.ContractNo, borrower = l.LenderName, account = l.Account, currency = l.Currency, amount = l.Amount,
                    interest_rate = l.InterestRate, start_date = l.StartDate, end_date = l.EndDate,
                    opening = open.Outstanding, disbursed = close.Drawn - open.Drawn, collected = close.Repaid - open.Repaid, closing = close.Outstanding,
                    overdue_principal = overdue, interest_income = close.InterestExpense - open.InterestExpense, interest_received = received,
                    interest_receivable = close.Accrued, days_to_maturity = l.EndDate is DateTime ed ? (ed.Date - to.Date).Days : (int?)null,
                });
            }
            return Results.Ok(rows);
        }).RequirePerm(Perm.ReportView);

        g.MapPost("/{id:int}/repay", async (HttpContext ctx, Db db, VoucherService vouchers, int id, LoanRepayInput i) =>
        {
            var principal = i.Principal ?? 0;
            var interest = i.Interest ?? 0;
            if (principal < 0 || interest < 0) throw new ErpException("Số tiền không được âm.");
            if (principal + interest <= 0) throw new ErpException("Nhập số gốc hoặc số lãi trả.");
            var cash = (i.CashAccount ?? "").Trim();
            if (!cash.StartsWith("111") && !cash.StartsWith("112")) throw new ErpException("TK tiền phải là 111x (tiền mặt) hoặc 112x (ngân hàng).");
            var bank = cash.StartsWith("112");
            if (bank && i.BankAccountId is null) throw new ErpException("Chọn tài khoản ngân hàng.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('loan:' || @id))", new { id }, tx);
            var l = await LoadAsync(conn, companyId, id, tx);
            if (decimal.Round(principal, l.Decimals) != principal || decimal.Round(interest, l.Decimals) != interest)
                throw new ErpException(l.Foreign ? $"Số tiền {l.Currency} tối đa {l.Decimals} số lẻ." : "Số tiền VND không có số lẻ.");
            // Khế ước ngoại tệ: trả bằng tiền ngoại tệ (1112 / 1122) theo tỷ giá chứng từ; chênh lệch tỷ giá xử lý ở bước đánh giá cuối kỳ.
            decimal rate = 1;
            if (l.Foreign)
            {
                if (!cash.StartsWith("1112") && !cash.StartsWith("1122"))
                    throw new ErpException($"Khế ước {l.Currency}: trả bằng tiền ngoại tệ — TK 1112 (tiền mặt ngoại tệ) hoặc 1122 (tiền gửi ngoại tệ).");
                rate = i.Rate ?? await CashCountEndpoints.DayRate(conn, tx, l.Currency, i.Date)
                    ?? throw new ErpException($"Chưa có tỷ giá {l.Currency} đến ngày {i.Date:dd'/'MM'/'yyyy} — nhập tỷ giá trả nợ.");
                if (rate <= 0 || decimal.Round(rate, 4) != rate) throw new ErpException("Tỷ giá phải lớn hơn 0, tối đa 4 số lẻ.");
            }
            var pos = await PositionAsync(conn, companyId, l, i.Date, tx);
            string Money(decimal v) => l.Foreign ? $"{v.ToString("#,0.##", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"))} {l.Currency}" : DebtSettlementEndpoints.Vnd(v);
            if (principal > pos.Outstanding)
                throw new ErpException($"Dư nợ gốc khế ước {l.Code} đến ngày {i.Date:dd'/'MM'/'yyyy} chỉ còn {Money(pos.Outstanding)}.");
            var lines = new List<VoucherLineInput>();
            var fromAccrued = Math.Min(interest, Math.Max(0, pos.Accrued));
            string type;
            if (l.Lend)
            {
                // Thu nợ cho vay (121): Nợ tiền / Có gốc 128x, Có 1388 phần lãi đã trích dự thu, Có 515 phần còn lại.
                var borrower = await conn.ExecuteScalarAsync<int?>("select lender_id from loan_contracts where id = @id", new { id }, tx);
                if (principal > 0) lines.Add(new VoucherLineInput(cash, l.Account, principal, $"Thu nợ gốc khế ước cho vay {l.Code}", borrower, null, LoanId: l.Id));
                if (fromAccrued > 0) lines.Add(new VoucherLineInput(cash, "1388", fromAccrued, $"Thu lãi cho vay đã trích khế ước {l.Code}", borrower, null, LoanId: l.Id));
                if (interest - fromAccrued > 0) lines.Add(new VoucherLineInput(cash, "515", interest - fromAccrued, $"Thu lãi cho vay khế ước {l.Code}", null, null, LoanId: l.Id));
                type = bank ? "BC" : "PT";
            }
            else
            {
                if (principal > 0) lines.Add(new VoucherLineInput(l.Account, cash, principal, $"Trả nợ gốc khế ước {l.Code}", null, null, LoanId: l.Id));
                if (fromAccrued > 0) lines.Add(new VoucherLineInput("335", cash, fromAccrued, $"Trả lãi vay đã trích khế ước {l.Code}", null, null, LoanId: l.Id));
                if (interest - fromAccrued > 0) lines.Add(new VoucherLineInput("635", cash, interest - fromAccrued, $"Trả lãi vay khế ước {l.Code}", null, null, LoanId: l.Id));
                type = bank ? "BN" : "PC";
            }
            var desc = string.IsNullOrWhiteSpace(i.Description) ? (l.Lend ? $"Thu nợ khế ước cho vay {l.Code}" : $"Trả nợ vay khế ước {l.Code}") : i.Description.Trim();
            var vid = await vouchers.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), new VoucherInput(type, null, i.Date.Date, null, null, null, null, null,
                desc, l.Currency, rate, bank ? i.BankAccountId : null, cash, 0, true, lines));
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { id = vid, voucher_no = no, voucher_type = type, from_accrued = fromAccrued, to_expense = interest - fromAccrued, currency = l.Currency, rate });
        }).RequirePerm(Perm.VoucherPost);
    }
}
