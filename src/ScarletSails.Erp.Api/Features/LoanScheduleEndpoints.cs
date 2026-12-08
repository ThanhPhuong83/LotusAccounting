using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record LoanRepayInput(DateTime Date, decimal? Principal, decimal? Interest, string? CashAccount, int? BankAccountId, string? Description);

/// <summary>
/// Lịch trả nợ khế ước vay (theo cách trả gốc khai ở khế ước) đối chiếu với số đã trả thực tế trên sổ; trả nợ gốc + lãi một bấm
/// (Nợ 341 / Nợ 335 phần lãi đã trích, phần còn lại Nợ 635 / Có 111, 112).
/// </summary>
public static class LoanScheduleEndpoints
{
    internal sealed record Loan(int Id, string Code, string? ContractNo, string? LenderName, string Account, string Currency, decimal Amount, decimal InterestRate,
        DateTime? StartDate, DateTime? EndDate, decimal OpeningBalance, string RepaymentMethod, int? TermMonths, int? PaymentDay, bool AccrueInterest, DateTime CompanyStart);

    internal sealed record Position(decimal Outstanding, decimal Drawn, decimal Repaid, decimal InterestExpense, decimal Accrued);

    private static async Task<Loan> LoadAsync(System.Data.IDbConnection conn, int companyId, int id, System.Data.IDbTransaction? tx = null)
        => await conn.QuerySingleOrDefaultAsync<Loan>("""
            select l.id as "Id", l.code as "Code", l.contract_no as "ContractNo", p.name as "LenderName", l.account as "Account", trim(l.currency) as "Currency",
                   l.amount as "Amount", l.interest_rate as "InterestRate", l.start_date::timestamp as "StartDate", l.end_date::timestamp as "EndDate",
                   l.opening_balance as "OpeningBalance", l.repayment_method as "RepaymentMethod", l.term_months as "TermMonths", l.payment_day as "PaymentDay",
                   l.accrue_interest as "AccrueInterest", c.start_date::timestamp as "CompanyStart"
            from loan_contracts l join companies c on c.id = l.company_id left join partners p on p.id = l.lender_id
            where l.company_id = @companyId and l.id = @id
            """, new { companyId, id }, tx) ?? throw new ErpException("Không tìm thấy khế ước vay.", 404);

    internal static async Task<Position> PositionAsync(System.Data.IDbConnection conn, int companyId, Loan l, DateTime asOf, System.Data.IDbTransaction? tx = null)
    {
        var p = await conn.QuerySingleAsync<(decimal Drawn, decimal Repaid, decimal Expense, decimal Accrued)>("""
            select coalesce(sum(credit) filter (where account like '341%'), 0), coalesce(sum(debit) filter (where account like '341%'), 0),
                   coalesce(sum(debit - credit) filter (where account like '635%'), 0), coalesce(sum(credit - debit) filter (where account like '335%'), 0)
            from ledger_entries where company_id = @companyId and loan_id = @id and posting_date <= @asOf::date
            """, new { companyId, id = l.Id, asOf = asOf.Date }, tx);
        return new Position(l.OpeningBalance + p.Drawn - p.Repaid, p.Drawn, p.Repaid, p.Expense, p.Accrued);
    }

    internal sealed record LoanDue(int LoanId, string Code, string? LenderName, int? Seq, DateTime Due, decimal Principal, decimal Interest, bool Overdue);

    /// <summary>
    /// Khoản trả nợ vay còn phải trả tính từ ngày asOf (khế ước VND đang dùng còn dư nợ): theo lịch — gốc còn thiếu của kỳ đã quá hạn, gốc + lãi
    /// dự kiến của các kỳ tới; khế ước chưa khai cách trả nợ → toàn bộ dư nợ gốc vào ngày đáo hạn.
    /// </summary>
    internal static async Task<List<LoanDue>> DuesAsync(System.Data.IDbConnection conn, int companyId, DateTime asOf)
    {
        var list = new List<LoanDue>();
        var ids = await conn.QueryAsync<int>(
            "select id from loan_contracts where company_id = @companyId and is_active and trim(currency) = 'VND' order by code", new { companyId });
        foreach (var id in ids)
        {
            var l = await LoadAsync(conn, companyId, id);
            var pos = await PositionAsync(conn, companyId, l, asOf);
            if (pos.Outstanding <= 0) continue;
            var plan = l.RepaymentMethod != "none" && l.Amount > 0 && l.StartDate is DateTime sd && l.TermMonths is int tm
                ? LoanRules.Schedule(l.Amount, l.InterestRate, sd, tm, l.PaymentDay, l.RepaymentMethod) : [];
            if (plan.Count == 0)
            {
                if (l.EndDate is DateTime e) list.Add(new(l.Id, l.Code, l.LenderName, null, e, pos.Outstanding, 0, e < asOf.Date));
                continue;
            }
            var repaid = (l.StartDate is DateTime s && s < l.CompanyStart ? Math.Max(0, l.Amount - l.OpeningBalance) : 0) + pos.Repaid;
            decimal cum = 0;
            foreach (var i in plan)
            {
                cum += i.Principal;
                var left = Math.Max(0, Math.Min(i.Principal, cum - repaid));
                if (i.DueDate < asOf.Date) { if (left > 0) list.Add(new(l.Id, l.Code, l.LenderName, i.Seq, i.DueDate, left, 0, true)); }
                else if (left + i.Interest > 0) list.Add(new(l.Id, l.Code, l.LenderName, i.Seq, i.DueDate, left, i.Interest, false));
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
            List<LoanRules.Installment> plan = [];
            if (l.RepaymentMethod == "none")
                warnings.Add("Khế ước chưa khai cách trả nợ gốc — chọn ở danh mục Khế ước vay để lập lịch trả nợ.");
            else if (l.Amount <= 0 || l.StartDate is null || l.TermMonths is null)
                warnings.Add("Cần khai số tiền vay, ngày vay và số tháng vay để lập lịch trả nợ.");
            else
                plan = LoanRules.Schedule(l.Amount, l.InterestRate, l.StartDate.Value, l.TermMonths.Value, l.PaymentDay, l.RepaymentMethod);

            // Gốc đã trả luỹ kế = trả trên sổ + phần đã trả trước ngày bắt đầu dùng phần mềm (số vay − dư nợ đầu kỳ).
            var before = l.StartDate is DateTime s && s < l.CompanyStart ? Math.Max(0, l.Amount - l.OpeningBalance) : 0;
            var repaid = before + pos.Repaid;
            decimal cum = 0;
            var rows = plan.Select(i =>
            {
                var prevCum = cum;
                cum += i.Principal;
                var status = repaid >= cum ? "paid" : i.DueDate < date ? "overdue" : repaid > prevCum ? "partial" : "upcoming";
                return new
                {
                    seq = i.Seq, due_date = i.DueDate, opening = i.Opening, principal = i.Principal, interest = i.Interest, payment = i.Payment, closing = i.Closing,
                    principal_left = Math.Max(0, Math.Min(i.Principal, cum - repaid)), status,
                };
            }).ToList();
            var overdue = LoanRules.OverduePrincipal(plan, repaid, date);
            if (overdue > 0) warnings.Add($"Gốc quá hạn theo lịch: {DebtSettlementEndpoints.Vnd(overdue)} — kiểm tra đã ghi trả nợ đúng khế ước chưa.");
            var next = rows.FirstOrDefault(r => r.status is "upcoming" or "partial");
            if (l.EndDate is DateTime e && e < date && pos.Outstanding > 0)
                warnings.Add($"Khế ước đã quá ngày đáo hạn {e:dd'/'MM'/'yyyy} mà còn dư nợ {DebtSettlementEndpoints.Vnd(pos.Outstanding)}.");
            var planEnd = plan.Count > 0 ? plan[^1].DueDate : (DateTime?)null;
            if (planEnd is DateTime pe && l.EndDate is DateTime ed && pe.Date != ed.Date)
                warnings.Add($"Kỳ trả cuối theo lịch ({pe:dd'/'MM'/'yyyy}) khác ngày đáo hạn trên khế ước ({ed:dd'/'MM'/'yyyy}).");
            // Lãi tạm tính từ đầu tháng đến ngày xem (chưa trích).
            var monthStart = new DateTime(date.Year, date.Month, 1);
            var moves = await conn.QueryAsync<(DateTime Date, decimal Change)>("""
                select posting_date::timestamp, sum(credit - debit) from ledger_entries
                where company_id = @companyId and loan_id = @id and account like '341%' and posting_date <= @date::date group by 1
                """, new { companyId, id, date });
            var from = monthStart < l.CompanyStart ? l.CompanyStart : monthStart;
            var monthInterest = l.Currency == "VND" ? LoanRules.Interest(l.OpeningBalance, moves, from, date, l.InterestRate) : 0;

            return Results.Ok(new
            {
                loan = new
                {
                    id = l.Id, code = l.Code, contract_no = l.ContractNo, lender_name = l.LenderName, account = l.Account, currency = l.Currency, amount = l.Amount,
                    interest_rate = l.InterestRate, start_date = l.StartDate, end_date = l.EndDate, repayment_method = l.RepaymentMethod, term_months = l.TermMonths,
                    payment_day = l.PaymentDay, accrue_interest = l.AccrueInterest,
                },
                as_of = date,
                outstanding = pos.Outstanding, drawn = pos.Drawn, repaid, interest_expense = pos.InterestExpense, accrued_interest = pos.Accrued,
                month_interest = monthInterest, overdue_principal = overdue,
                next = next is null ? null : new { next.seq, next.due_date, principal = next.principal_left, next.interest },
                plan_total = new { principal = plan.Sum(i => i.Principal), interest = plan.Sum(i => i.Interest) },
                rows, warnings,
            });
        }).RequirePerm(Perm.ReportView);

        g.MapPost("/{id:int}/repay", async (HttpContext ctx, Db db, VoucherService vouchers, int id, LoanRepayInput i) =>
        {
            var principal = i.Principal ?? 0;
            var interest = i.Interest ?? 0;
            if (principal < 0 || interest < 0) throw new ErpException("Số tiền không được âm.");
            if (principal + interest <= 0) throw new ErpException("Nhập số gốc hoặc số lãi trả.");
            if (decimal.Round(principal, 0) != principal || decimal.Round(interest, 0) != interest) throw new ErpException("Số tiền VND không có số lẻ.");
            var cash = (i.CashAccount ?? "").Trim();
            if (!cash.StartsWith("111") && !cash.StartsWith("112")) throw new ErpException("TK tiền phải là 111x (tiền mặt) hoặc 112x (ngân hàng).");
            var bank = cash.StartsWith("112");
            if (bank && i.BankAccountId is null) throw new ErpException("Chọn tài khoản ngân hàng.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('loan:' || @id))", new { id }, tx);
            var l = await LoadAsync(conn, companyId, id, tx);
            if (l.Currency != "VND") throw new ErpException("Khế ước ngoại tệ: lập giấy báo nợ / phiếu chi bằng ngoại tệ ở phân hệ Tiền.");
            var pos = await PositionAsync(conn, companyId, l, i.Date, tx);
            if (principal > pos.Outstanding)
                throw new ErpException($"Dư nợ gốc khế ước {l.Code} đến ngày {i.Date:dd'/'MM'/'yyyy} chỉ còn {DebtSettlementEndpoints.Vnd(pos.Outstanding)}.");
            var lines = new List<VoucherLineInput>();
            if (principal > 0) lines.Add(new VoucherLineInput(l.Account, cash, principal, $"Trả nợ gốc khế ước {l.Code}", null, null, LoanId: l.Id));
            var fromAccrued = Math.Min(interest, Math.Max(0, pos.Accrued));
            if (fromAccrued > 0) lines.Add(new VoucherLineInput("335", cash, fromAccrued, $"Trả lãi vay đã trích khế ước {l.Code}", null, null, LoanId: l.Id));
            if (interest - fromAccrued > 0) lines.Add(new VoucherLineInput("635", cash, interest - fromAccrued, $"Trả lãi vay khế ước {l.Code}", null, null, LoanId: l.Id));
            var desc = string.IsNullOrWhiteSpace(i.Description) ? $"Trả nợ vay khế ước {l.Code}" : i.Description.Trim();
            var type = bank ? "BN" : "PC";
            var vid = await vouchers.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), new VoucherInput(type, null, i.Date.Date, null, null, null, null, null,
                desc, "VND", 1, bank ? i.BankAccountId : null, cash, 0, true, lines));
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { id = vid, voucher_no = no, voucher_type = type, from_accrued = fromAccrued, to_expense = interest - fromAccrued });
        }).RequirePerm(Perm.VoucherPost);
    }
}
