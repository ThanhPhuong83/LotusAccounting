using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record CashRequestInput(int? Id, string Kind, DateTime RequestDate, DateTime? DueDate, int? PartnerId, string? Requester, string Account,
    decimal Amount, string Reason, int? StatCodeId = null, int? JobId = null, int? ExpenseItemId = null, string? BudgetOverrideReason = null);
public sealed record CashRequestDecision(string? Note);
public sealed record CashRequestSubmitInput(string? BudgetOverrideReason);
public sealed record CashRequestVoucherInput(string CashAccount, int? BankAccountId, DateTime? Date);

/// <summary>
/// Khế ước vay (danh mục + báo cáo tiền vay theo khế ước) và đề nghị thu / chi tiền: lập → gửi duyệt → duyệt / từ chối → lập phiếu thu / chi.
/// </summary>
public static class CashRequestLoanEndpoints
{
    public static readonly CrudSpec LoanSpec = new("/loans", "loan_contracts", "khế ước vay",
    [
        new("code", "Mã khế ước", Required: true, MaxLength: 30),
        new("contract_no", "Số hợp đồng", MaxLength: 80),
        new("lender_id", "Bên cho vay", FieldType.Int),
        new("account", "TK vay", Required: true, MaxLength: 20),
        new("currency", "Loại tiền", MaxLength: 3),
        new("amount", "Số tiền vay", FieldType.Decimal),
        new("interest_rate", "Lãi suất (%/năm)", FieldType.Decimal),
        new("overdue_rate", "Lãi suất quá hạn (%/năm)", FieldType.Decimal),
        new("late_interest_rate", "Lãi chậm trả trên tiền lãi (%/năm)", FieldType.Decimal),
        new("start_date", "Ngày vay", FieldType.Date),
        new("end_date", "Ngày đáo hạn", FieldType.Date),
        new("opening_balance", "Dư nợ gốc đầu kỳ", FieldType.Decimal),
        new("repayment_method", "Cách trả nợ gốc", MaxLength: 16),
        new("term_months", "Số tháng vay", FieldType.Int),
        new("payment_day", "Ngày trả nợ hằng tháng", FieldType.Int),
        new("accrue_interest", "Trích lãi vay cuối tháng", FieldType.Bool),
        new("note", "Ghi chú", MaxLength: 500),
        new("is_active", "Đang dùng", FieldType.Bool),
        new("direction", "Chiều khế ước", MaxLength: 6),
        new("cap_exempt", "Không áp dụng khống chế lãi vay (điểm c khoản 3 Điều 16 NĐ 255/2026)", MaxLength: 20),
    ],
    """
    select l.id, l.code, l.contract_no, l.lender_id, p.code as lender_code, p.name as lender_name, l.account, l.currency, l.amount, l.interest_rate, l.overdue_rate,
           l.late_interest_rate, l.start_date, l.end_date, l.opening_balance, l.repayment_method, l.term_months, l.payment_day, l.accrue_interest, l.note, l.is_active,
           l.cap_exempt, (select count(*) from attachments f where f.loan_id = l.id)::int as file_count
    from loan_contracts l left join partners p on p.id = l.lender_id
    where l.company_id = @company_id and l.direction = 'borrow' order by l.code
    """, ValidateLoan);

    /// <summary>Khế ước cho vay (121): cùng bảng, chiều 'lend', TK gốc 128x / 228x.</summary>
    public static readonly CrudSpec LendingSpec = new("/lendings", "loan_contracts", "khế ước cho vay",
    [
        new("code", "Mã khế ước", Required: true, MaxLength: 30),
        new("contract_no", "Số hợp đồng", MaxLength: 80),
        new("lender_id", "Bên vay", FieldType.Int),
        new("account", "TK cho vay", Required: true, MaxLength: 20),
        new("currency", "Loại tiền", MaxLength: 3),
        new("amount", "Số tiền cho vay", FieldType.Decimal),
        new("interest_rate", "Lãi suất (%/năm)", FieldType.Decimal),
        new("overdue_rate", "Lãi suất quá hạn (%/năm)", FieldType.Decimal),
        new("late_interest_rate", "Lãi chậm trả trên tiền lãi (%/năm)", FieldType.Decimal),
        new("start_date", "Ngày cho vay", FieldType.Date),
        new("end_date", "Ngày đáo hạn", FieldType.Date),
        new("opening_balance", "Dư nợ gốc đầu kỳ", FieldType.Decimal),
        new("repayment_method", "Cách trả nợ gốc", MaxLength: 16),
        new("term_months", "Số tháng vay", FieldType.Int),
        new("payment_day", "Ngày trả nợ hằng tháng", FieldType.Int),
        new("accrue_interest", "Trích lãi dự thu cuối tháng", FieldType.Bool),
        new("note", "Ghi chú", MaxLength: 500),
        new("is_active", "Đang dùng", FieldType.Bool),
        new("direction", "Chiều khế ước", MaxLength: 6),
    ],
    """
    select l.id, l.code, l.contract_no, l.lender_id, p.code as lender_code, p.name as lender_name, l.account, l.currency, l.amount, l.interest_rate, l.overdue_rate,
           l.late_interest_rate, l.start_date, l.end_date, l.opening_balance, l.repayment_method, l.term_months, l.payment_day, l.accrue_interest, l.note, l.is_active,
           (select count(*) from attachments f where f.loan_id = l.id)::int as file_count
    from loan_contracts l left join partners p on p.id = l.lender_id
    where l.company_id = @company_id and l.direction = 'lend' order by l.code
    """, ValidateLending);

    private sealed record LoanRow(int Id, string Code, string? ContractNo, string? LenderCode, string? LenderName, string Account, string Currency,
        decimal Amount, decimal InterestRate, DateTime? StartDate, DateTime? EndDate, decimal OpeningBalance);
    private sealed record LoanMove(int? LoanId, decimal Before, decimal Drawn, decimal Repaid, decimal Interest, decimal BeforeFc = 0, decimal DrawnFc = 0,
        decimal RepaidFc = 0, decimal Revalued = 0);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("").RequireAuthorization().CompanyScope();
        SimpleCrud.Map(g, LoanSpec, Perm.CatView, Perm.CatEdit);
        SimpleCrud.Map(g, LendingSpec, Perm.CatView, Perm.CatEdit);

        // Báo cáo tiền vay: từng khế ước — dư nợ đầu, vay thêm, trả gốc, dư nợ cuối, lãi đã ghi chi phí, lãi ước tính tháng, đáo hạn.
        // Khế ước ngoại tệ: các số theo nguyên tệ (_fc) + VND: đầu kỳ = giá trị ghi sổ của khế ước (số dư đầu kỳ chia theo dư nợ gốc khai trên khế ước,
        // gồm các lần đánh giá lại cuối kỳ đã ghi cho khế ước), vay / trả theo sổ, đánh giá lại = bút toán đánh giá tỷ giá cuối kỳ trong khoảng (TG),
        // cuối kỳ quy đổi tỷ giá danh mục ngày "đến", fx_diff = phần chênh lệch chưa đánh giá (cuối kỳ quy đổi − giá trị ghi sổ cuối kỳ).
        g.MapGet("/reports/loans", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var loans = (await conn.QueryAsync<LoanRow>("""
                select l.id as "Id", l.code as "Code", l.contract_no as "ContractNo", p.code as "LenderCode", p.name as "LenderName", l.account as "Account",
                       l.currency as "Currency", l.amount as "Amount", l.interest_rate as "InterestRate", l.start_date::timestamp as "StartDate",
                       l.end_date::timestamp as "EndDate", l.opening_balance as "OpeningBalance"
                from loan_contracts l left join partners p on p.id = l.lender_id where l.company_id = @companyId and l.direction = 'borrow' order by l.code
                """, new { companyId })).ToList();
            var moves = (await conn.QueryAsync<LoanMove>("""
                select e.loan_id as "LoanId",
                       sum(case when e.account like '341%' and e.posting_date < @from::date then e.credit - e.debit else 0 end) as "Before",
                       sum(case when e.account like '341%' and e.posting_date >= @from::date and e.voucher_type <> 'TG' then e.credit else 0 end) as "Drawn",
                       sum(case when e.account like '341%' and e.posting_date >= @from::date and e.voucher_type <> 'TG' then e.debit else 0 end) as "Repaid",
                       sum(case when e.account like '635%' and e.posting_date >= @from::date and e.voucher_type <> 'TG' then e.debit - e.credit else 0 end) as "Interest",
                       sum(case when e.account like '341%' and e.posting_date < @from::date and fx.fxon then e.credit_fc - e.debit_fc else 0 end) as "BeforeFc",
                       sum(case when e.account like '341%' and e.posting_date >= @from::date and fx.fxon then e.credit_fc else 0 end) as "DrawnFc",
                       sum(case when e.account like '341%' and e.posting_date >= @from::date and fx.fxon then e.debit_fc else 0 end) as "RepaidFc",
                       sum(case when e.account like '341%' and e.posting_date >= @from::date and e.voucher_type = 'TG' then e.credit - e.debit else 0 end) as "Revalued"
                from ledger_entries e
                left join loan_contracts lc on lc.id = e.loan_id
                cross join lateral (select lc.currency is not null and trim(lc.currency) <> 'VND' and trim(e.currency) = trim(lc.currency) as fxon) fx
                where e.company_id = @companyId and e.posting_date <= @to::date and (e.account like '341%' or (e.account like '635%' and e.loan_id is not null))
                group by e.loan_id
                """, new { companyId, from = from.Date, to = to.Date })).ToDictionary(m => m.LoanId ?? 0);
            // Giá trị ghi sổ VND của khế ước ngoại tệ đầu kỳ (hết ngày trước "từ") và cuối kỳ, tách như bước đánh giá tỷ giá; tỷ giá danh mục ngày "đến".
            var bookOpen = await PeriodEndService.LoanBookVndAsync(conn, companyId, from.Date.AddDays(-1));
            var bookClose = await PeriodEndService.LoanBookVndAsync(conn, companyId, to.Date);
            var toRates = new Dictionary<string, decimal?>();
            foreach (var cur in loans.Select(l => l.Currency.Trim()).Where(c => c != "VND").Distinct())
                toRates[cur] = await CashCountEndpoints.DayRate(conn, null, cur, to.Date);
            var gl341 = await conn.ExecuteScalarAsync<decimal>(
                "select coalesce(sum(credit - debit), 0) from opening_balances where company_id = @companyId and account like '341%'", new { companyId });
            var rows = loans.Select(l =>
            {
                var m = moves.GetValueOrDefault(l.Id) ?? new LoanMove(l.Id, 0, 0, 0, 0);
                var cur = l.Currency.Trim();
                var fx = cur != "VND";
                int? days = l.EndDate is DateTime e ? (e.Date - to.Date).Days : null;
                decimal openFc = 0, closeFc = 0, open, close, book, revalued = 0, fxDiff = 0;
                decimal? rate = null;
                if (fx)
                {
                    openFc = l.OpeningBalance + m.BeforeFc;
                    closeFc = openFc + m.DrawnFc - m.RepaidFc;
                    rate = toRates.GetValueOrDefault(cur);
                    open = bookOpen.GetValueOrDefault(l.Id);
                    book = bookClose.GetValueOrDefault(l.Id);
                    revalued = book - open - m.Drawn + m.Repaid;
                    close = rate is decimal rt ? decimal.Round(closeFc * rt, 0, MidpointRounding.AwayFromZero) : book;
                    fxDiff = close - book;
                }
                else
                {
                    open = l.OpeningBalance + m.Before;
                    close = book = open + m.Drawn - m.Repaid;
                }
                var remaining = fx ? closeFc : close;
                return new
                {
                    loan_id = (int?)l.Id, code = l.Code, contract_no = l.ContractNo, lender_code = l.LenderCode, lender_name = l.LenderName, account = l.Account,
                    currency = cur, amount = l.Amount, interest_rate = l.InterestRate, start_date = l.StartDate, end_date = l.EndDate,
                    opening = open, drawn = m.Drawn, repaid = m.Repaid, revalued, book_closing = book, closing = close, interest = m.Interest,
                    monthly_interest = Math.Round(close * l.InterestRate / 100m / 12m, 0), days_to_maturity = days,
                    status = remaining <= 0 ? "settled" : days is < 0 ? "overdue" : days is <= 30 ? "due_soon" : "active",
                    opening_fc = fx ? openFc : (decimal?)null, drawn_fc = fx ? m.DrawnFc : (decimal?)null, repaid_fc = fx ? m.RepaidFc : (decimal?)null,
                    closing_fc = fx ? closeFc : (decimal?)null, rate, fx_diff = fxDiff,
                };
            }).ToList();
            // Phần TK 341 chưa ghi khế ước (gồm số dư đầu kỳ chưa chia cho khế ước nào) = số dư ghi sổ TK 341 − phần của các khế ước.
            var u = moves.GetValueOrDefault(0) ?? new LoanMove(null, 0, 0, 0, 0);
            var uOpen = gl341 + moves.Values.Sum(x => x.Before) - rows.Sum(x => x.opening);
            var uClose = gl341 + moves.Values.Sum(x => x.Before + x.Drawn - x.Repaid + x.Revalued) - rows.Sum(x => x.book_closing);
            var uRevalued = uClose - uOpen - u.Drawn + u.Repaid;
            if (uOpen != 0 || uClose != 0 || u.Drawn != 0 || u.Repaid != 0)
                rows.Add(new
                {
                    loan_id = (int?)null, code = "(chưa ghi khế ước)", contract_no = (string?)null, lender_code = (string?)null, lender_name = (string?)null,
                    account = "341", currency = "VND", amount = 0m, interest_rate = 0m, start_date = (DateTime?)null, end_date = (DateTime?)null,
                    opening = uOpen, drawn = u.Drawn, repaid = u.Repaid, revalued = uRevalued, book_closing = uClose, closing = uClose, interest = u.Interest,
                    monthly_interest = 0m,
                    days_to_maturity = (int?)null, status = "unassigned",
                    opening_fc = (decimal?)null, drawn_fc = (decimal?)null, repaid_fc = (decimal?)null, closing_fc = (decimal?)null, rate = (decimal?)null, fx_diff = 0m,
                });
            return Results.Ok(rows);
        }).RequirePerm(Perm.ReportView);

        // ---------------- Đề nghị thu / chi ----------------
        var r = g.MapGroup("/cash-requests");

        // id / mine (app điện thoại, 320): một đề nghị / đề nghị do chính mình lập.
        r.MapGet("", async (HttpContext ctx, Db db, string? kind, string? status, DateTime? from, DateTime? to, int? id, bool? mine) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select r.id, r.kind, r.request_no, r.request_date, r.due_date, r.partner_id, p.code as partner_code, p.name as partner_name, r.requester,
                       r.account, r.amount, r.reason, r.status, r.decided_at, d.full_name as decided_by_name, r.decision_note, r.voucher_id,
                       v.voucher_no, v.voucher_type, c.full_name as created_by_name, r.created_at,
                       r.stat_code_id, (select sc.code from stat_codes sc where sc.id = r.stat_code_id) as stat_code_code,
                       r.job_id, (select j.code from jobs j where j.id = r.job_id) as job_code,
                       r.expense_item_id, (select ei.code from expense_items ei where ei.id = r.expense_item_id) as expense_item_code,
                       (select count(*) from attachments f where f.cash_request_id = r.id)::int as file_count,
                       -- Duyệt nhiều cấp (101): lần duyệt đang chờ, cấp hiện tại, người duyệt, tôi có được duyệt cấp này không.
                       ap.id as approval_id, ap.current_level as approval_level, ap.levels as approval_levels, aps.name as approval_step,
                       approval_approver_names(aps.user_id, aps.user_ids, aps.role_id) as approval_approver,
                       (ap.id is not null and ap.submitted_by is distinct from @userId
                           and approval_actor_for(ap.id, ap.current_level, @userId, current_date) is not null) as approval_can_act
                from cash_requests r left join partners p on p.id = r.partner_id left join users d on d.id = r.decided_by
                left join users c on c.id = r.created_by left join vouchers v on v.id = r.voucher_id
                left join approval_requests ap on ap.cash_request_id = r.id and ap.status = 'pending'
                left join approval_request_steps aps on aps.request_id = ap.id and aps.level = ap.current_level
                where r.company_id = @companyId and (@kind::text is null or r.kind = @kind) and (@status::text is null or r.status = @status)
                  and r.request_date between coalesce(@from::date, date '1900-01-01') and coalesce(@to::date, date '2999-12-31')
                  and (not @scoped or cash_request_in_user_scope(r.id, @userId))
                  and (@id::int is null or r.id = @id) and (not @mine or r.created_by = @userId)
                order by r.request_date desc, r.request_no desc
                """, new { companyId = ctx.CompanyId(), userId = ctx.UserId(), kind, status, from = from?.Date, to = to?.Date, scoped = ctx.Scoped(), id, mine = mine == true }));
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        r.MapPost("", async (HttpContext ctx, Db db, ILoggerFactory logs, CashRequestInput i) =>
        {
            var companyId = ctx.CompanyId();
            if (i.Kind is not ("receipt" or "payment")) throw new ErpException("Loại đề nghị không hợp lệ.");
            if (i.Amount <= 0 || decimal.Round(i.Amount, 0) != i.Amount) throw new ErpException("Số tiền phải lớn hơn 0, không có số lẻ.");
            if (string.IsNullOrWhiteSpace(i.Reason)) throw new ErpException("Ghi lý do thu / chi.");
            if (i.DueDate is DateTime dd && dd.Date < i.RequestDate.Date) throw new ErpException("Hạn thanh toán không được trước ngày đề nghị.");
            // Phạm vi dữ liệu (164): bộ phận / dự án của đề nghị phải thuộc phạm vi người lập.
            if (DataScopeRules.CheckCashRequest(ctx.DataScope(), i.JobId, i.StatCodeId) is string scopeErr) throw new ErpException(scopeErr, 403);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (i.Id is int sid) await DataScopeGuard.CashRequestAsync(ctx, conn, sid, tx);
            if (i.StatCodeId is int scid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from stat_codes where id = @scid and company_id = @companyId and is_active)",
                    new { scid, companyId }, tx))
                throw new ErpException("Mã thống kê không có hoặc đã ngừng dùng.");
            if (i.JobId is int jid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from jobs where id = @jid and company_id = @companyId)",
                    new { jid, companyId }, tx))
                throw new ErpException("Vụ việc không thuộc đơn vị đang làm việc.");
            if (i.ExpenseItemId is int eid && !await conn.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from expense_items where id = @eid and company_id = @companyId and is_active)", new { eid, companyId }, tx))
                throw new ErpException("Khoản mục phí không có hoặc đã ngừng dùng.");
            var acc = await conn.QuerySingleOrDefaultAsync<(bool Detail, bool TrackPartner)?>("""
                select not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code), a.track_partner
                from accounts a where a.company_id = @companyId and a.code = @code and a.is_active
                """, new { companyId, code = i.Account.Trim() }, tx);
            if (acc is not { Detail: true }) throw new ErpException($"TK {i.Account} không có hoặc không phải tài khoản chi tiết.");
            if (i.Account.Trim().StartsWith("11")) throw new ErpException("TK đối ứng không được là TK tiền.");
            if (acc.Value.TrackPartner && i.PartnerId is null) throw new ErpException($"TK {i.Account} theo dõi theo đối tượng — chọn đối tượng.");
            if (i.PartnerId is int pid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where id = @pid and company_id = @companyId)",
                    new { pid, companyId }, tx))
                throw new ErpException("Đối tượng không thuộc đơn vị đang làm việc.");
            var args = new
            {
                companyId, i.Id, i.Kind, d = i.RequestDate.Date, due = i.DueDate?.Date, i.PartnerId, requester = Cut(i.Requester, 150),
                account = i.Account.Trim(), i.Amount, reason = Cut(i.Reason, 500), userId = ctx.UserId(), i.StatCodeId, i.JobId, i.ExpenseItemId,
            };
            int id;
            if (i.Id is int existing)
            {
                var st = await conn.ExecuteScalarAsync<string?>("select status from cash_requests where id = @existing and company_id = @companyId for update",
                    new { existing, companyId }, tx) ?? throw new ErpException("Không tìm thấy đề nghị.", 404);
                if (st is not ("draft" or "rejected")) throw new ErpException("Chỉ sửa được đề nghị nháp hoặc bị từ chối.");
                await conn.ExecuteAsync("""
                    update cash_requests set kind = @Kind, request_date = @d, due_date = @due, partner_id = @PartnerId, requester = @requester,
                        account = @account, amount = @Amount, reason = @reason, stat_code_id = @StatCodeId, job_id = @JobId,
                        expense_item_id = @ExpenseItemId, status = 'draft', updated_at = now() where id = @Id
                    """, args, tx);
                id = existing;
            }
            else
            {
                var code = i.Kind == "receipt" ? "DNT" : "DNC";
                var seq = await conn.ExecuteScalarAsync<int>("""
                    insert into voucher_sequences(company_id, voucher_type, period, last_no) values (@companyId, @code, @p, 1)
                    on conflict (company_id, voucher_type, period) do update set last_no = voucher_sequences.last_no + 1 returning last_no
                    """, new { companyId, code, p = i.RequestDate.ToString("yyMM") }, tx);
                id = await conn.ExecuteScalarAsync<int>("""
                    insert into cash_requests(company_id, kind, request_no, request_date, due_date, partner_id, requester, account, amount, reason, created_by,
                        stat_code_id, job_id, expense_item_id)
                    values (@companyId, @Kind, @no, @d, @due, @PartnerId, @requester, @account, @Amount, @reason, @userId, @StatCodeId, @JobId, @ExpenseItemId) returning id
                    """, new { args.companyId, args.Kind, no = VoucherRules.FormatNumber(code, i.RequestDate, seq), args.d, args.due, args.PartnerId,
                        args.requester, args.account, args.Amount, args.reason, args.userId, args.StatCodeId, args.JobId, args.ExpenseItemId }, tx);
            }
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), i.Id is null ? "create" : "update", "cash_requests", id, $"{i.Kind} {i.Amount:0}");
            // Phê duyệt (116): quy trình bật tự gửi duyệt → đề nghị gửi duyệt ngay khi lưu.
            long? reqId = null;
            var d = await ApprovalEndpoints.LoadDocAsync(conn, tx, companyId, null, id, forUpdate: true);
            if (await ApprovalEndpoints.RuleForAsync(conn, tx, companyId, d) is int rid
                && await conn.ExecuteScalarAsync<bool>("select auto_submit from approval_rules where id = @rid", new { rid }, tx))
                reqId = await ApprovalEndpoints.SubmitAsync(conn, tx, companyId, ctx.UserId(), d, "Tự gửi duyệt khi lưu", BudgetOverride.Of(ctx, i.BudgetOverrideReason));
            var approved = reqId is long r0 && await conn.ExecuteScalarAsync<string>("select status from approval_requests where id = @r0", new { r0 }, tx) == "approved";
            await tx.CommitAsync();
            // Trả kết nối trước khi gửi thông báo (tự mở kết nối) — không giữ hai kết nối cùng lúc.
            await tx.DisposeAsync();
            await conn.DisposeAsync();
            if (reqId is long rq && !approved) await ApprovalEndpoints.NotifyAsync(db, companyId, rq, logs.CreateLogger("Approval"));
            return Results.Ok(new { id, submitted = reqId is not null, approved });
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();

        // Đề nghị khớp quy trình duyệt nhiều cấp (101) → gửi / duyệt / từ chối theo quy trình; không khớp → duyệt một cấp (quyền cash.approve) như cũ.
        r.MapPost("/{id:int}/submit", async (HttpContext ctx, Db db, ILoggerFactory logs, int id, CashRequestSubmitInput? si) =>
        {
            var companyId = ctx.CompanyId();
            await DataScopeGuard.CashRequestAsync(ctx, db, id);
            long? reqId = null;
            var budget = BudgetOverride.Of(ctx, si?.BudgetOverrideReason);
            await using (var conn = await db.OpenAsync())
            {
                await using var tx = await conn.BeginTransactionAsync();
                var d = await ApprovalEndpoints.LoadDocAsync(conn, tx, companyId, null, id, forUpdate: true);
                if (await ApprovalEndpoints.RuleForAsync(conn, tx, companyId, d) is not null)
                    reqId = await ApprovalEndpoints.SubmitAsync(conn, tx, companyId, ctx.UserId(), d, null, budget);
                else
                {
                    // Duyệt một cấp: gửi duyệt + kiểm soát ngân sách (165) trong cùng giao dịch.
                    var gate = await BudgetControlService.BeginAsync(conn, tx, companyId);
                    var n = await conn.ExecuteAsync("""
                        update cash_requests set status = 'submitted', updated_at = now()
                        where id = @id and company_id = @companyId and status in ('draft', 'rejected')
                        """, new { id, companyId }, tx);
                    if (n == 0) throw new ErpException("Không gửi duyệt được đề nghị ở trạng thái hiện tại.");
                    if (await conn.ExecuteScalarAsync<string>("select kind from cash_requests where id = @id", new { id }, tx) == "payment")
                        await gate.EnforceAsync(conn, tx, companyId, ctx.UserId(), new BudgetDocRef("CR", id), budget);
                    await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "submitted", "cash_requests", id);
                }
                await tx.CommitAsync();
            }
            if (reqId is long rq) await ApprovalEndpoints.NotifyAsync(db, companyId, rq, logs.CreateLogger("Approval"));
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();
        r.MapPost("/{id:int}/approve", (HttpContext ctx, Db db, ILoggerFactory logs, int id, CashRequestDecision d) => Decide(ctx, db, logs, id, true, d.Note))
            .RequirePerm(Perm.VoucherView).ScopeAware();
        r.MapPost("/{id:int}/reject", (HttpContext ctx, Db db, ILoggerFactory logs, int id, CashRequestDecision d) =>
        {
            if (string.IsNullOrWhiteSpace(d.Note)) throw new ErpException("Ghi lý do từ chối.");
            return Decide(ctx, db, logs, id, false, d.Note);
        }).RequirePerm(Perm.VoucherView).ScopeAware();
        r.MapPost("/{id:int}/cancel", async (HttpContext ctx, Db db, int id) =>
        {
            await DataScopeGuard.CashRequestAsync(ctx, db, id);
            await using (var conn = await db.OpenAsync())
            {
                await using var tx = await conn.BeginTransactionAsync();
                if (await ApprovalEndpoints.PendingForCashRequestAsync(conn, tx, id) is long pending)
                {
                    // Huỷ đề nghị đang chờ duyệt nhiều cấp: thu hồi lần duyệt (người có quyền sửa chứng từ huỷ được như trước).
                    await ApprovalEndpoints.RecallAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), true, pending, "cancelled");
                    await tx.CommitAsync();
                    return Results.Ok();
                }
            }
            return await Move(ctx, db, id, ["draft", "submitted", "approved", "rejected"], "cancelled", null, "huỷ");
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();

        r.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await DataScopeGuard.CashRequestAsync(ctx, conn, id);
            var n = await conn.ExecuteAsync("delete from cash_requests where id = @id and company_id = @companyId and status in ('draft', 'cancelled')",
                new { id, companyId = ctx.CompanyId() });
            if (n == 0) throw new ErpException("Chỉ xoá được đề nghị nháp hoặc đã huỷ.");
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "delete", "cash_requests", id);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();

        // Lập phiếu từ đề nghị đã duyệt: chi → phiếu chi / giấy báo nợ (Nợ TK đề nghị / Có TK tiền); thu → phiếu thu / giấy báo có.
        r.MapPost("/{id:int}/voucher", async (HttpContext ctx, Db db, VoucherService vouchers, int id, CashRequestVoucherInput i) =>
        {
            var companyId = ctx.CompanyId();
            var cash = (i.CashAccount ?? "").Trim();
            if (!cash.StartsWith("111") && !cash.StartsWith("112")) throw new ErpException("TK tiền phải là 111x hoặc 112x.");
            var bank = cash.StartsWith("112");
            if (bank && i.BankAccountId is null) throw new ErpException("Chọn tài khoản ngân hàng.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var q = await conn.QuerySingleOrDefaultAsync<(string Kind, string Status, string No, int? PartnerId, string Account, decimal Amount, string Reason, long? VoucherId, int? StatCodeId, int? JobId, int? ExpenseItemId)?>("""
                select kind, status, request_no, partner_id, account, amount, reason, voucher_id, stat_code_id, job_id, expense_item_id
                from cash_requests where id = @id and company_id = @companyId for update
                """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy đề nghị.", 404);
            await DataScopeGuard.CashRequestAsync(ctx, conn, id, tx);
            var redo = q.Status == "done" && q.VoucherId is null;   // phiếu đã lập rồi bị xoá: cho lập lại
            if (q.Status != "approved" && !redo) throw new ErpException("Chỉ lập phiếu cho đề nghị đã duyệt.");
            var receipt = q.Kind == "receipt";
            var type = receipt ? (bank ? "BC" : "PT") : (bank ? "BN" : "PC");
            // Phiếu mang bộ phận / dự án của đề nghị (phạm vi dữ liệu 164, báo cáo quản trị).
            var line = new VoucherLineInput(receipt ? null : q.Account, receipt ? q.Account : null, q.Amount, $"{q.Reason} (theo {q.No})", q.PartnerId, q.JobId,
                ExpenseItemId: q.ExpenseItemId, StatCodeId: q.StatCodeId);
            var vid = await vouchers.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), new VoucherInput(type, null, (i.Date ?? DateTime.Today).Date, null,
                q.PartnerId, null, null, null, $"{q.Reason} (theo đề nghị {q.No})", "VND", 1, bank ? i.BankAccountId : null, cash, 0, true, [line]));
            await conn.ExecuteAsync("update cash_requests set status = 'done', voucher_id = @vid, updated_at = now() where id = @id", new { vid, id }, tx);
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "voucher", "cash_requests", id, $"{q.No} → {no}");
            await tx.CommitAsync();
            return Results.Ok(new { voucher_id = vid, voucher_no = no, voucher_type = type });
        }).RequirePerm(Perm.VoucherPost).ScopeAware();
    }

    private static async Task<IResult> Decide(HttpContext ctx, Db db, ILoggerFactory logs, int id, bool approve, string? note)
    {
        var companyId = ctx.CompanyId();
        await DataScopeGuard.CashRequestAsync(ctx, db, id);
        long? pending;
        await using (var conn = await db.OpenAsync())
        {
            await using var tx = await conn.BeginTransactionAsync();
            pending = await ApprovalEndpoints.PendingForCashRequestAsync(conn, tx, id);
            if (pending is long p)
            {
                await ApprovalEndpoints.DecideAsync(conn, tx, companyId, ctx.UserId(), p, approve, note);
                await tx.CommitAsync();
            }
        }
        if (pending is long done)
        {
            await ApprovalEndpoints.NotifyAsync(db, companyId, done, logs.CreateLogger("Approval"));
            return Results.Ok();
        }
        if (!ctx.User.HasPerm(Perm.CashApprove)) throw new ErpException("Bạn không có quyền thực hiện thao tác này.", 403);
        return approve
            ? await Move(ctx, db, id, ["submitted"], "approved", note, "duyệt")
            : await Move(ctx, db, id, ["submitted", "approved"], "rejected", note, "từ chối");
    }

    private static async Task<IResult> Move(HttpContext ctx, Db db, int id, string[] from, string to, string? note, string label)
    {
        var companyId = ctx.CompanyId();
        await using var conn = await db.OpenAsync();
        var decided = to is "approved" or "rejected";
        var n = await conn.ExecuteAsync($"""
            update cash_requests set status = @to, updated_at = now()
                {(decided ? ", decided_by = @userId, decided_at = now(), decision_note = @note" : "")}
            where id = @id and company_id = @companyId and status = any(@from)
            """, new { id, companyId, to, from, userId = ctx.UserId(), note = Cut(note, 500) });
        if (n == 0) throw new ErpException($"Không {label} được đề nghị ở trạng thái hiện tại.");
        await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), to, "cash_requests", id, note);
        return Results.Ok();
    }

    private static string? Cut(string? s, int n) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length <= n ? s.Trim() : s.Trim()[..n];

    private static Task ValidateLoan(IDbConnection conn, int companyId, Dictionary<string, object?> v) => ValidateContract(conn, companyId, v, lend: false);

    private static Task ValidateLending(IDbConnection conn, int companyId, Dictionary<string, object?> v) => ValidateContract(conn, companyId, v, lend: true);

    private static async Task ValidateContract(IDbConnection conn, int companyId, Dictionary<string, object?> v, bool lend)
    {
        v["direction"] = lend ? "lend" : "borrow";
        if (!lend && v.TryGetValue("cap_exempt", out var ce))
        {
            var code = (ce as string)?.Trim();
            if (string.IsNullOrEmpty(code)) v["cap_exempt"] = null;
            else if (!RelatedParty.CapExempt.ContainsKey(code)) throw new ErpException("Loại khoản vay không áp dụng khống chế lãi vay không hợp lệ (oda / national_program / social_project).");
            else v["cap_exempt"] = code;
        }
        var acc = ((string)v["account"]!).Trim();
        v["account"] = acc;
        if (!lend && !acc.StartsWith("341")) throw new ErpException("TK vay phải là TK 341x.");
        if (lend && !acc.StartsWith("128") && !acc.StartsWith("228")) throw new ErpException("TK cho vay phải là TK 128x (ngắn hạn, 1283 Cho vay) hoặc 228x (dài hạn).");
        if (!await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from accounts a where a.company_id = @companyId and a.code = @acc
                    and not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code))
                """, new { companyId, acc }))
            throw new ErpException($"TK {acc} không có hoặc không phải tài khoản chi tiết.");
        v["currency"] = v.GetValueOrDefault("currency") is string cur && cur.Trim().Length > 0 ? cur.Trim().ToUpperInvariant() : "VND";
        var currency = (string)v["currency"]!;
        var ck = await conn.QuerySingleOrDefaultAsync<(int Decimals, string Kind)?>("select decimals::int, kind from currencies where code = @currency", new { currency })
            ?? throw new ErpException($"Loại tiền {currency} không có trong danh mục.");
        if (ck.Kind == "gold") throw new ErpException("Khế ước không lập bằng vàng — chọn VND hoặc ngoại tệ.");
        foreach (var k in new[] { "amount", "interest_rate", "opening_balance" })
        {
            v[k] ??= 0m;
            if (v[k] is decimal d && d < 0) throw new ErpException("Số tiền, lãi suất, dư nợ không được âm.");
        }
        foreach (var k in new[] { "amount", "opening_balance" })
            if (v[k] is decimal d && decimal.Round(d, ck.Decimals) != d)
                throw new ErpException(currency == "VND" ? "Số tiền VND không có số lẻ." : $"Số tiền {currency} tối đa {ck.Decimals} số lẻ.");
        if (v.GetValueOrDefault("overdue_rate") is decimal od && (od < 0 || od > 1000 || decimal.Round(od, 4) != od))
            throw new ErpException("Lãi suất quá hạn từ 0 đến 1.000%/năm, tối đa 4 số lẻ.");
        if (v.GetValueOrDefault("overdue_rate") is decimal od2 && v["interest_rate"] is decimal ir && od2 < ir)
            throw new ErpException("Lãi suất quá hạn không thấp hơn lãi suất trong hạn.");
        if (v.GetValueOrDefault("late_interest_rate") is decimal lr && (lr < 0 || lr > LoanRules.MaxLateInterestRate || decimal.Round(lr, 4) != lr))
            throw new ErpException($"Lãi chậm trả trên tiền lãi từ 0 đến {LoanRules.MaxLateInterestRate:0}%/năm (mức tối đa theo quy định), tối đa 4 số lẻ.");
        v["is_active"] ??= true;
        v["accrue_interest"] ??= true;
        var method = (v.GetValueOrDefault("repayment_method") as string)?.Trim();
        v["repayment_method"] = string.IsNullOrEmpty(method) ? "none" : method;
        if (!LoanRules.Methods.Contains((string)v["repayment_method"]!)) throw new ErpException("Cách trả nợ gốc không hợp lệ.");
        if (v.GetValueOrDefault("term_months") is int tm && tm is < 1 or > 600) throw new ErpException("Số tháng vay từ 1 đến 600.");
        if (v.GetValueOrDefault("payment_day") is int pd && pd is < 1 or > 31) throw new ErpException("Ngày trả nợ hằng tháng từ 1 đến 31.");
        if (v.GetValueOrDefault("start_date") is DateTime s && v.GetValueOrDefault("end_date") is DateTime e && e < s)
            throw new ErpException("Ngày đáo hạn không được trước ngày vay.");
        if (v.GetValueOrDefault("lender_id") is int pid && !await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from partners where id = @pid and company_id = @companyId)", new { pid, companyId }))
            throw new ErpException(lend ? "Bên vay không thuộc đơn vị đang làm việc." : "Bên cho vay không thuộc đơn vị đang làm việc.");
    }
}
