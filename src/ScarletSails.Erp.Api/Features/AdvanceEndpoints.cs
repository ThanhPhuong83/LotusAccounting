using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record AdvanceExpenseInput(string? Account, decimal Amount, decimal? VatRate, decimal? Vat, string? Description, int? JobId,
    string? InvoiceSeries = null, string? InvoiceNo = null, DateTime? InvoiceDate = null, string? InvoicePartnerName = null, string? InvoiceTaxCode = null);

/// <param name="Advances">Khoá các khoản tạm ứng được thanh toán ("v{id}", "o{id}", "r"); null = mọi khoản còn phải hoàn ứng.</param>
/// <param name="DiffAction">keep | refund | payroll | pay — xem <see cref="AdvanceDiff"/>.</param>
public sealed record AdvanceSettleInput(int PartnerId, string? Account, DateTime Date, string? Description, List<string>? Advances,
    List<AdvanceExpenseInput>? Lines, string? DiffAction, string? CashAccount, int? BankAccountId, string? PayrollAccount, int? Attachments);

public sealed record AdvanceDueInput(long VoucherId, DateTime? DueDate);
public sealed record AdvanceReminderInput(int PartnerId, string? To);

/// <summary>
/// Theo dõi tạm ứng nhân viên (TK 141): khoản còn phải hoàn ứng theo từng người, hạn hoàn ứng (ghi trên phiếu tạm ứng hoặc số ngày mặc định của
/// đơn vị), quá hạn; gia hạn; giấy thanh toán tạm ứng (04-TT) lập phiếu kế toán chi phí + thu hồi / trừ lương / chi bù và đối trừ đích danh;
/// nhắc hoàn ứng qua email (tay hoặc tự động cùng lượt nhắc nợ).
/// </summary>
public static class AdvanceEndpoints
{
    public const string DefaultAccount = "141";

    /// <summary>Số ngày hoàn ứng làm hạn mặc định khi tuổi nợ / đối trừ tính trên TK tạm ứng; TK khác trả null (theo số ngày được nợ của đối tượng).</summary>
    internal static async Task<int?> TermsOverrideAsync(IDbConnection conn, int companyId, string account)
        => account.StartsWith(DefaultAccount, StringComparison.Ordinal) ? (await SystemExtraEndpoints.SettingsAsync(conn, companyId)).AdvanceDays : null;

    private static string AccountOf(string? account)
    {
        var acc = string.IsNullOrWhiteSpace(account) ? DefaultAccount : account.Trim();
        return acc.StartsWith(DefaultAccount, StringComparison.Ordinal) ? acc : throw new ErpException("TK tạm ứng phải là TK 141 hoặc TK chi tiết của 141.");
    }

    private static string KeyOf(DebtOpenDoc d) => d.Kind switch
    {
        "voucher" => $"v{d.VoucherId}",
        "opening-invoice" => $"o{d.OpeningId}",
        _ => "r",
    };

    /// <summary>Các khoản tạm ứng còn phải hoàn ứng của một người tại ngày (theo tuổi nợ: đối trừ đích danh trước, phần còn lại theo hạn sớm nhất).</summary>
    internal static async Task<List<AdvanceOpen>> OpenAsync(IDbConnection conn, int companyId, string account, int partnerId, DateTime asOf)
    {
        var r = await DebtEndpoints.AgingAsync(conn, companyId, account, asOf, partnerId);
        var p = r.Partners.FirstOrDefault();
        return p is null
            ? []
            : p.Docs.Select(d => new AdvanceOpen(KeyOf(d), d.VoucherId, d.OpeningId, d.DocNo, d.DocDate, d.DueDate, d.Amount, d.Remaining,
                d.Paid > 0 || d.Kind != "voucher")).ToList();
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/advances").RequireAuthorization().CompanyScope();

        // Tạm ứng còn phải hoàn ứng theo người + từng khoản.
        g.MapGet("", async (HttpContext ctx, Db db, DateTime? date, string? account) =>
        {
            var companyId = ctx.CompanyId();
            var acc = AccountOf(account);
            var asOf = (date ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            var settings = await SystemExtraEndpoints.SettingsAsync(conn, companyId);
            var report = await DebtEndpoints.AgingAsync(conn, companyId, acc, asOf, null);
            // Chỉ người còn khoản phải hoàn ứng hoặc còn số dư (kể cả đơn vị còn nợ do chi quá) — người đã hoàn ứng hết không hiện.
            report = report with { Partners = report.Partners.Where(p => p.Docs.Count > 0 || p.Balance != 0).ToList() };
            var info = (await conn.QueryAsync<(int Id, bool IsEmployee, string? Phone)>(
                "select id, is_employee, phone from partners where company_id = @companyId", new { companyId })).ToDictionary(x => x.Id);
            var reminded = (await conn.QueryAsync<(int PartnerId, DateTime At)>("""
                select partner_id, max(sent_at) from debt_reminders where company_id = @companyId and account like '141%' and status = 'sent' group by 1
                """, new { companyId })).ToDictionary(x => x.PartnerId, x => x.At);
            var ids = report.Partners.SelectMany(p => p.Docs).Select(d => d.VoucherId).OfType<long>().Distinct().ToArray();
            var vouchers = (await conn.QueryAsync<(long Id, string? Description, bool DueSet)>(
                "select id, description, due_date is not null from vouchers where id = any(@ids)", new { ids })).ToDictionary(x => x.Id);
            return Results.Ok(new
            {
                as_of = asOf, account = acc, advance_days = settings.AdvanceDays,
                rows = report.Partners.Select(p => new
                {
                    partner_id = p.PartnerId, partner_code = p.PartnerCode, partner_name = p.PartnerName, email = p.Email,
                    phone = info.GetValueOrDefault(p.PartnerId).Phone, is_employee = info.GetValueOrDefault(p.PartnerId).IsEmployee,
                    balance = p.Balance, open = p.Docs.Sum(d => d.Remaining), owed = p.Advance, count = p.Docs.Count,
                    not_due = p.ByBucket[0], overdue = p.ByBucket.Skip(1).Sum(), max_days_overdue = p.MaxDaysOverdue, oldest_due = p.OldestDue,
                    next_due = p.Docs.Where(d => d.DaysOverdue == 0).Select(d => (DateTime?)d.DueDate).Min(),
                    last_reminded_at = reminded.TryGetValue(p.PartnerId, out var at) ? at : (DateTime?)null,
                }),
                docs = report.Partners.SelectMany(p => p.Docs.Select(d => new
                {
                    key = KeyOf(d), partner_id = p.PartnerId, kind = d.Kind, voucher_id = d.VoucherId, voucher_type = d.VoucherType, doc_no = d.DocNo,
                    doc_date = d.DocDate, due_date = d.DueDate, amount = d.Amount, paid = d.Paid, remaining = d.Remaining, days_overdue = d.DaysOverdue,
                    description = d.VoucherId is long v ? vouchers.GetValueOrDefault(v).Description : null,
                    due_set = d.VoucherId is long v2 && vouchers.GetValueOrDefault(v2).DueSet,
                })),
            });
        }).RequirePerm(Perm.ReportView);

        // Gia hạn / đặt hạn hoàn ứng cho một chứng từ tạm ứng (không cần sửa chứng từ đã ghi sổ). Trống = về hạn mặc định.
        g.MapPost("/due", async (HttpContext ctx, Db db, AdvanceDueInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var v = await conn.QuerySingleOrDefaultAsync<(DateTime Date, string Type, string No)?>("""
                select v.voucher_date::timestamp, v.voucher_type, v.voucher_no from vouchers v
                where v.id = @VoucherId and v.company_id = @companyId
                  and exists(select 1 from voucher_lines l where l.voucher_id = v.id and l.debit_account like '141%')
                """, new { i.VoucherId, companyId })
                ?? throw new ErpException("Không tìm thấy chứng từ tạm ứng (có dòng Nợ TK 141).", 404);
            if (TradeTypes.IsTrade(v.Type)) throw new ErpException("Chứng từ mua, bán, kho — đổi hạn thanh toán ở màn chứng từ đó.");
            if (i.DueDate is DateTime d && d.Date < v.Date.Date) throw new ErpException("Hạn hoàn ứng không được trước ngày chứng từ.");
            await conn.ExecuteAsync("update vouchers set due_date = @due::date, updated_by = @userId, updated_at = now() where id = @VoucherId",
                new { due = i.DueDate?.Date, userId = ctx.UserId(), i.VoucherId });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "advance-due", "voucher", i.VoucherId,
                $"{v.Type} {v.No} → {(i.DueDate is DateTime x ? x.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture) : "mặc định")}");
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // Giấy thanh toán tạm ứng: lập + ghi sổ phiếu kế toán chi phí và chứng từ chênh lệch, đối trừ đích danh với các khoản tạm ứng.
        g.MapPost("/settle", async (HttpContext ctx, Db db, VoucherService vouchers, AdvanceSettleInput i) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            var date = i.Date.Date;
            var action = AdvanceRules.ParseDiff(i.DiffAction);
            if ((i.Lines?.Count ?? 0) > 200) throw new ErpException("Tối đa 200 khoản chi một giấy thanh toán.");
            if (i.Attachments is < 0 or > 999) throw new ErpException("Số chứng từ gốc kèm theo từ 0 đến 999.");
            var desc = Cut(i.Description, 500);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var acc = await DebtSettlementEndpoints.CheckAccount(conn, tx, companyId, AccountOf(i.Account));
            var emp = await conn.QuerySingleOrDefaultAsync<(string Code, string Name)?>(
                "select code, name from partners where id = @PartnerId and company_id = @companyId", new { i.PartnerId, companyId }, tx)
                ?? throw new ErpException("Nhân viên không thuộc đơn vị đang làm việc.", 404);
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('settle:' || @companyId || ':' || @PartnerId))", new { companyId, i.PartnerId }, tx);

            var open = await OpenAsync(conn, companyId, acc, i.PartnerId, date);
            var selected = open;
            if (i.Advances is not null)
            {
                var keys = i.Advances.Select(k => (k ?? "").Trim()).Where(k => k.Length > 0).ToHashSet();
                if (keys.Any(k => open.All(o => o.Key != k)))
                    throw new ErpException("Có khoản tạm ứng đã chọn không còn phải hoàn ứng tại ngày thanh toán — tải lại danh sách.");
                selected = open.Where(o => keys.Contains(o.Key)).ToList();
            }
            var expenses = (i.Lines ?? []).Select(l => new AdvanceExpense((l.Account ?? "").Trim(), l.Amount, l.VatRate, l.Vat ?? 0, l.Description, l.JobId,
                l.InvoiceSeries, l.InvoiceNo, l.InvoiceDate, l.InvoicePartnerName, l.InvoiceTaxCode)).ToList();
            var plan = AdvanceRules.Plan(acc, i.PartnerId, selected, expenses, action);

            string? cash = null;
            var bank = false;
            if (plan.DiffKind is AdvanceDiff.Refund or AdvanceDiff.Pay)
            {
                cash = (i.CashAccount ?? "").Trim();
                if (!cash.StartsWith("111") && !cash.StartsWith("112")) throw new ErpException("TK tiền thu hồi / chi bù phải là 111x hoặc 112x.");
                bank = cash.StartsWith("112");
                if (bank && i.BankAccountId is null) throw new ErpException("Chọn tài khoản ngân hàng.");
            }
            var payrollAcc = string.IsNullOrWhiteSpace(i.PayrollAccount) ? AdvanceRules.PayrollAccount : i.PayrollAccount.Trim();
            if (plan.DiffKind == AdvanceDiff.Payroll && !payrollAcc.StartsWith("334")) throw new ErpException("TK trừ lương phải là TK 334x.");

            // Chi bù lập trước (ghi tăng 141) để phiếu chi phí đối trừ được cả phần chi quá.
            long? diffId = null;
            string? diffType = null;
            if (plan.DiffKind == AdvanceDiff.Pay)
            {
                diffType = bank ? "BN" : "PC";
                diffId = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, new VoucherInput(diffType, null, date, null, i.PartnerId, null, null, emp.Name,
                    $"Chi bù số chi quá tạm ứng — {emp.Name}", "VND", 1, bank ? i.BankAccountId : null, cash, 0, true,
                    [new VoucherLineInput(acc, null, plan.DiffAmount, "Chi bù số chi quá tạm ứng", i.PartnerId, null)]));
            }
            long? mainId = null;
            if (plan.ExpenseLines.Count > 0)
                mainId = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, new VoucherInput("PK", null, date, null, i.PartnerId, null, null, null,
                    desc ?? $"Thanh toán tạm ứng — {emp.Name}", "VND", 1, null, null, i.Attachments ?? 0, true, plan.ExpenseLines));
            if (plan.DiffKind == AdvanceDiff.Refund)
            {
                diffType = bank ? "BC" : "PT";
                diffId = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, new VoucherInput(diffType, null, date, null, i.PartnerId, null, null, emp.Name,
                    $"Thu hồi tạm ứng chi không hết — {emp.Name}", "VND", 1, bank ? i.BankAccountId : null, cash, 0, true,
                    [new VoucherLineInput(null, acc, plan.DiffAmount, "Thu hồi tạm ứng chi không hết", i.PartnerId, null)]));
            }
            else if (plan.DiffKind == AdvanceDiff.Payroll)
            {
                diffType = "PK";
                diffId = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, new VoucherInput("PK", null, date, null, i.PartnerId, null, null, null,
                    $"Trừ lương hoàn ứng tạm ứng — {emp.Name}", "VND", 1, null, null, 0, true,
                    [new VoucherLineInput(payrollAcc, acc, plan.DiffAmount, "Trừ vào lương số tạm ứng chi không hết", i.PartnerId, null)]));
            }

            // Đối trừ đích danh (số dư đầu kỳ chưa chi tiết không có chứng từ để trỏ — phần đó trừ theo hạn như thường).
            var items = new List<SettlementItem>();
            static SettlementItem? Item(long payment, AdvanceOpen a, decimal amount)
                => a.VoucherId is null && a.OpeningInvoiceId is null ? null : new SettlementItem(payment, a.VoucherId, a.OpeningInvoiceId, amount);
            if (mainId is long m)
            {
                items.AddRange(plan.MainLinks.Select(x => Item(m, x.Advance, x.Amount)).OfType<SettlementItem>());
                if (plan.MainToPay > 0 && diffId is long pay) items.Add(new SettlementItem(m, pay, null, plan.MainToPay));
            }
            if (diffId is long dv && plan.DiffKind is AdvanceDiff.Refund or AdvanceDiff.Payroll)
                items.AddRange(plan.DiffLinks.Select(x => Item(dv, x.Advance, x.Amount)).OfType<SettlementItem>());
            if (items.Count > 0) await DebtSettlementEndpoints.SaveItemsAsync(conn, tx, companyId, userId, acc, i.PartnerId, items);

            var snapshot = JsonSerializer.Serialize(selected.Select(a => new
            {
                key = a.Key, doc_no = a.DocNo, doc_date = a.DocDate.ToString("yyyy'-'MM'-'dd", CultureInfo.InvariantCulture), amount = a.Remaining, prior = a.UsedBefore,
            }));
            var id = await conn.ExecuteScalarAsync<long>("""
                insert into advance_settlements(company_id, partner_id, account, settle_date, description, voucher_id, diff_kind, diff_voucher_id,
                                                advance_total, spent, advances, created_by)
                values (@companyId, @PartnerId, @acc, @date::date, @desc, @mainId, @kind, @diffId, @Target, @Spent, @snapshot::jsonb, @userId) returning id
                """, new { companyId, i.PartnerId, acc, date, desc, mainId, kind = AdvanceRules.DiffCode(plan.DiffKind), diffId, plan.Target, plan.Spent, snapshot, userId }, tx);
            var nos = (await conn.QueryAsync<(long Id, string No)>("select id, voucher_no from vouchers where id = any(@ids)",
                new { ids = new[] { mainId, diffId }.OfType<long>().ToArray() }, tx)).ToDictionary(x => x.Id, x => x.No);
            await Audit.WriteAsync(conn, tx, companyId, userId, "create", "advance_settlements", id,
                $"{emp.Code}: tạm ứng {plan.Target:0}, đã chi {plan.Spent:0}, {AdvanceRules.DiffCode(plan.DiffKind)} {plan.DiffAmount:0}");
            await tx.CommitAsync();
            return Results.Ok(new
            {
                id, target = plan.Target, spent = plan.Spent, diff = plan.Diff, diff_kind = AdvanceRules.DiffCode(plan.DiffKind), diff_amount = plan.DiffAmount,
                voucher_id = mainId, voucher_no = mainId is long a ? nos[a] : null,
                diff_voucher_id = diffId, diff_voucher_type = diffType, diff_voucher_no = diffId is long b ? nos[b] : null,
            });
        }).RequirePerm(Perm.VoucherPost);

        g.MapGet("/settlements", async (HttpContext ctx, Db db, DateTime? from, DateTime? to, int? partnerId) =>
        {
            var toDate = (to ?? DateTime.Today).Date;
            var fromDate = (from ?? new DateTime(toDate.Year, 1, 1)).Date;
            if (fromDate > toDate) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select s.id, s.settle_date, s.partner_id, p.code as partner_code, p.name as partner_name, s.account, s.description, s.diff_kind,
                       s.advance_total, s.spent, s.advance_total - s.spent as diff, s.voucher_id, v.voucher_no, v.voucher_type,
                       s.diff_voucher_id, dv.voucher_no as diff_voucher_no, dv.voucher_type as diff_voucher_type, u.full_name as created_by_name, s.created_at,
                       coalesce(s.voucher_id, s.diff_voucher_id) as attach_voucher_id,
                       (select count(*) from attachments a where a.voucher_id = coalesce(s.voucher_id, s.diff_voucher_id))::int as file_count
                from advance_settlements s join partners p on p.id = s.partner_id
                left join vouchers v on v.id = s.voucher_id left join vouchers dv on dv.id = s.diff_voucher_id left join users u on u.id = s.created_by
                where s.company_id = @companyId and s.settle_date between @fromDate::date and @toDate::date and (@partnerId::int is null or s.partner_id = @partnerId)
                order by s.settle_date desc, s.id desc
                """, new { companyId = ctx.CompanyId(), fromDate, toDate, partnerId }));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/settlements/{id:long}/pdf", async (HttpContext ctx, Db db, long id) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await PrintDocAsync(conn, ctx.CompanyId(), id);
            return Results.File(VoucherPrint.AdvanceSettlement(d), Pdf.ContentType, $"Thanh_toan_tam_ung_{new string(d.No.Where(char.IsLetterOrDigit).ToArray())}.pdf");
        }).RequirePerm(Perm.VoucherView);

        // Huỷ giấy thanh toán: xoá các chứng từ đã lập (cùng kiểm tra như xoá tay — kỳ đã khoá thì không xoá được).
        g.MapDelete("/settlements/{id:long}", async (HttpContext ctx, Db db, long id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var s = await conn.QuerySingleOrDefaultAsync<(long? VoucherId, long? DiffId)?>(
                "select voucher_id, diff_voucher_id from advance_settlements where id = @id and company_id = @companyId for update", new { id, companyId }, tx)
                ?? throw new ErpException("Không tìm thấy giấy thanh toán tạm ứng.", 404);
            foreach (var vid in new[] { s.DiffId, s.VoucherId }.OfType<long>())
                await VoucherService.DeleteInTxAsync(conn, tx, companyId, ctx.UserId(), vid);
            await conn.ExecuteAsync("delete from advance_settlements where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "advance_settlements", id);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // ---- Nhắc hoàn ứng ----
        g.MapGet("/reminders/preview", async (HttpContext ctx, Db db, int partnerId, DateTime? date) =>
        {
            await using var conn = await db.OpenAsync();
            var m = await AdvanceReminders.BuildAsync(conn, ctx.CompanyId(), partnerId, (date ?? DateTime.Today).Date);
            return Results.Ok(new { to = m.To, subject = m.Subject, html = m.Html, overdue = m.Overdue, count = m.Count });
        }).RequirePerm(Perm.ReportView);

        // ---------------- Trừ lương hoàn ứng → bảng lương HRM ----------------
        g.MapGet("/payroll-deductions", async (HttpContext ctx, Db db, int year, int month, string? account) =>
        {
            await using var conn = await db.OpenAsync();
            var (from, to) = AdvancePayroll.Month(year, month);
            var rows = AdvancePayroll.Rows(await PayrollDocsAsync(conn, ctx.CompanyId(), AccountOf(account), from, to), year, month);
            return Results.Ok(new { year, month, from, to, total = rows.Sum(r => r.Amount), rows = rows.Select(PayrollJson) });
        }).RequirePerm(Perm.ReportView);

        g.MapGet("/payroll-deductions/xlsx", async (HttpContext ctx, Db db, int year, int month, string? deductionCode, string? deductionName, string? account) =>
        {
            var code = AdvancePayroll.DeductionCode(deductionCode);
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var (from, to) = AdvancePayroll.Month(year, month);
            var rows = AdvancePayroll.Rows(await PayrollDocsAsync(conn, companyId, AccountOf(account), from, to), year, month);
            if (rows.Count == 0) throw new ErpException($"Tháng {month:00}/{year} không có khoản trừ lương hoàn ứng nào (Nợ 334 / Có 141) đã ghi sổ.");
            var company = await conn.ExecuteScalarAsync<string>("select name from companies where id = @companyId", new { companyId });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "export-hrm", "advance_payroll", null,
                $"Khấu trừ hoàn ứng {month:00}/{year}: {rows.Count} nhân viên, {rows.Sum(r => r.Amount):#,0} đ, mã {code}");
            return Results.File(AdvancePayroll.HrmWorkbook(rows, year, month, code, deductionName, company), Excel.ContentType,
                $"gan-khau-tru-hoan-ung-{year}-{month:00}.xlsx");
        }).RequirePerm(Perm.ReportView).DataExport(ExportKind.Data);

        // HRM lấy khoản trừ lương hoàn ứng của tháng: header X-Api-Key (khoá phạm vi payroll — cùng khoá gửi bảng lương), không dùng phiên đăng nhập.
        api.MapGet("/integrations/payroll-deductions", async (HttpContext ctx, Db db, int year, int month) =>
        {
            await using var conn = await db.OpenAsync();
            if (await PayrollEndpoints.ApiKeyCompanyAsync(ctx, conn) is not int companyId)
                return Results.Json(new { message = "Thiếu khoá API, khoá không hợp lệ hoặc đã thu hồi." }, statusCode: 401);
            var (from, to) = AdvancePayroll.Month(year, month);
            var rows = AdvancePayroll.Rows(await PayrollDocsAsync(conn, companyId, DefaultAccount, from, to), year, month);
            return Results.Ok(new
            {
                year, month, from_date = from, to_date = to, total = rows.Sum(r => r.Amount),
                rows = rows.Select(r => new
                {
                    employee_code = r.Code, employee_name = r.Name, amount = r.Amount, remark = r.Remark,
                    vouchers = r.Docs.Select(d => new { voucher_no = d.VoucherNo, date = d.Date, amount = d.Amount }),
                }),
            });
        }).AllowAnonymous();

        g.MapPost("/reminders/send", async (HttpContext ctx, Db db, AdvanceReminderInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var m = await AdvanceReminders.SendOneAsync(conn, ctx.CompanyId(), i.PartnerId, i.To, ctx.UserId(), DateTime.Today);
            return Results.Ok(new { to = m.To, overdue = m.Overdue, count = m.Count });
        }).RequirePerm(Perm.VoucherPost);
    }

    private static object PayrollJson(PayrollDeductionRow r) => new
    {
        partner_id = r.PartnerId, partner_code = r.Code, partner_name = r.Name, amount = r.Amount, remark = r.Remark,
        docs = r.Docs.Select(d => new { voucher_id = d.VoucherId, voucher_no = d.VoucherNo, date = d.Date, amount = d.Amount, description = d.Description }),
    };

    /// <summary>
    /// Khoản trừ lương hoàn ứng trong khoảng ngày: chứng từ tự lập (không phải chứng từ hệ thống như bảng lương từ HRM) đã ghi sổ, có dòng Nợ 334x / Có TK
    /// tạm ứng, chưa huỷ (không phải bút toán huỷ, chưa có bút toán huỷ) — gồm chứng từ trừ lương của giấy thanh toán tạm ứng và phiếu kế toán ghi tay.
    /// </summary>
    internal static async Task<List<PayrollDeductionDoc>> PayrollDocsAsync(IDbConnection conn, int companyId, string account, DateTime from, DateTime to)
        => (await conn.QueryAsync<PayrollDeductionDoc>("""
            select p.id as "PartnerId", p.code as "Code", p.name as "Name", v.id as "VoucherId", v.voucher_no as "VoucherNo",
                   v.posting_date::timestamp as "Date", sum(l.amount_vnd) as "Amount", min(coalesce(l.description, v.description)) as "Description"
            from vouchers v
            join voucher_lines l on l.voucher_id = v.id
            join partners p on p.id = coalesce(l.partner_id, v.partner_id)
            where v.company_id = @companyId and v.status = 'posted' and v.voucher_type <> all(@system)
              and l.debit_account like '334%' and l.credit_account like @acc
              and v.posting_date between @from::date and @to::date
              and v.reversal_of is null and not exists(select 1 from vouchers r where r.reversal_of = v.id)
            group by p.id, p.code, p.name, v.id, v.voucher_no, v.posting_date
            """, new { companyId, acc = account + "%", from, to, system = VoucherTypes.All.Where(t => t.System).Select(t => t.Code).ToArray() })).ToList();

    /// <summary>Số liệu in giấy thanh toán: khoản tạm ứng theo bản chụp lúc lập, số đã chi theo dòng phiếu kế toán hiện tại (Có TK tạm ứng).</summary>
    internal static async Task<AdvanceSettlementDoc> PrintDocAsync(IDbConnection conn, int companyId, long id)
    {
        var s = await conn.QuerySingleOrDefaultAsync<(int PartnerId, string Account, DateTime Date, string? Description, long? VoucherId, string DiffKind,
                long? DiffId, string Advances, int? CreatedBy)?>("""
            select partner_id, account, settle_date::timestamp, description, voucher_id, diff_kind, diff_voucher_id, advances::text, created_by
            from advance_settlements where id = @id and company_id = @companyId
            """, new { id, companyId })
            ?? throw new ErpException("Không tìm thấy giấy thanh toán tạm ứng.", 404);
        var st = s;
        var co = await conn.QuerySingleAsync<PrintCompany>("""
            select name as "Name", address as "Address", tax_code as "TaxCode", director as "Director", chief_accountant as "ChiefAccountant",
                   cashier as "Cashier" from companies where id = @companyId
            """, new { companyId });
        var emp = await conn.QuerySingleAsync<(string Code, string Name, string? Address)>(
            "select code, name, address from partners where id = @PartnerId", new { st.PartnerId });
        var spent = (await conn.QueryAsync<AdvancePrintSpent>("""
            select concat_ws(' — ', coalesce(l.description, v.description),
                       case when l.invoice_no is not null then 'HĐ ' || coalesce(l.invoice_series || '-', '') || l.invoice_no
                            || coalesce(' ngày ' || to_char(l.invoice_date, 'DD/MM/YYYY'), '') || coalesce(', ' || l.invoice_partner_name, '') end) as "Description",
                   l.debit_account as "Account", l.amount_vnd as "Amount"
            from voucher_lines l join vouchers v on v.id = l.voucher_id
            where l.voucher_id = @VoucherId and l.credit_account = @Account order by l.line_no
            """, new { st.VoucherId, st.Account })).ToList();
        var nos = (await conn.QueryAsync<(long Id, string Type, string No)>("select id, voucher_type, voucher_no from vouchers where id = any(@ids)",
            new { ids = new[] { st.VoucherId, st.DiffId }.OfType<long>().ToArray() })).ToDictionary(x => x.Id);
        var advances = new List<AdvancePrintItem>();
        using (var j = JsonDocument.Parse(st.Advances))
            foreach (var e in j.RootElement.EnumerateArray())
                advances.Add(new(e.GetProperty("doc_no").GetString() ?? "",
                    DateTime.ParseExact(e.GetProperty("doc_date").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    e.GetProperty("amount").GetDecimal(), e.GetProperty("prior").GetBoolean()));
        var no = st.VoucherId is long v ? nos[v].No : nos[st.DiffId!.Value].No;
        string? note = null;
        if (st.DiffId is long d && nos.TryGetValue(d, out var dn)) note = $"{AdvanceRules.DiffLabel(st.DiffKind)} — {dn.Type} {dn.No}";
        else if (advances.Sum(a => a.Amount) != spent.Sum(x => x.Amount)) note = AdvanceRules.DiffLabel("none");
        var by = st.CreatedBy is int u ? await conn.ExecuteScalarAsync<string?>("select full_name from users where id = @u", new { u }) : null;
        return new(co, no, st.Date, emp.Code, emp.Name, emp.Address, st.Account, st.Description, advances, spent, note, by);
    }

    private static string? Cut(string? s, int n) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length <= n ? s.Trim() : s.Trim()[..n];
}

/// <summary>
/// Nhắc nhân viên hoàn ứng tạm ứng quá hạn qua email: một thư liệt kê khoản tạm ứng quá hạn còn phải hoàn ứng. Ghi debt_reminders với TK 141.
/// Tự động: đơn vị bật gửi thư + "tự nhắc hoàn ứng", nhân viên có email, chưa nhắc trong <c>remind_advance_days</c> ngày (chạy trong lượt nhắc nợ).
/// </summary>
public static class AdvanceReminders
{
    public sealed record Message(int PartnerId, string? To, string Subject, string Html, decimal Overdue, int Count);

    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private static string Vnd(decimal v) => v.ToString("#,0", Vi);
    private static string Day(DateTime d) => d.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture);

    public static async Task<Message> BuildAsync(IDbConnection conn, int companyId, int partnerId, DateTime asOf)
    {
        var co = await conn.QuerySingleAsync<(string Name, string? Address, string? Phone, string? Email)>(
            "select name, address, phone, email from companies where id = @companyId", new { companyId });
        var who = await conn.QuerySingleOrDefaultAsync<(string Code, string Name, string? Email)?>(
            "select code, name, nullif(trim(email), '') from partners where id = @partnerId and company_id = @companyId", new { partnerId, companyId })
            ?? throw new ErpException("Nhân viên không thuộc đơn vị đang làm việc.", 404);
        var report = await DebtEndpoints.AgingAsync(conn, companyId, AdvanceEndpoints.DefaultAccount, asOf, partnerId);
        var p = report.Partners.FirstOrDefault();
        var overdue = (p?.Docs ?? []).Where(d => d.DaysOverdue > 0).ToList();
        var total = overdue.Sum(d => d.Remaining);
        var balance = (p?.Docs ?? []).Sum(d => d.Remaining);
        var ids = overdue.Select(d => d.VoucherId).OfType<long>().ToArray();
        var desc = (await conn.QueryAsync<(long Id, string? Description)>("select id, description from vouchers where id = any(@ids)", new { ids }))
            .ToDictionary(x => x.Id, x => x.Description);
        string E(string? s) => Mailer.Esc(s);

        var html = new StringBuilder();
        html.Append($"<p>Kính gửi anh/chị <b>{E(who.Name)}</b>,</p>");
        html.Append($"<p>Theo sổ kế toán của {E(co.Name)} đến ngày {Day(asOf)}, anh/chị còn <b>{overdue.Count}</b> khoản tạm ứng đã quá hạn hoàn ứng, "
                    + $"tổng <b>{Vnd(total)}</b> đồng:</p>");
        html.Append("<table cellpadding=\"6\" style=\"border-collapse:collapse;font-size:13px\" border=\"1\"><tr><th>Chứng từ</th><th>Ngày</th><th>Nội dung</th>" +
                    "<th>Hạn hoàn ứng</th><th>Số tạm ứng</th><th>Còn phải hoàn ứng</th><th>Quá hạn (ngày)</th></tr>");
        foreach (var d in overdue)
            html.Append($"<tr><td>{E(d.DocNo)}</td><td>{Day(d.DocDate)}</td><td>{E(d.VoucherId is long v ? desc.GetValueOrDefault(v) : null)}</td>" +
                        $"<td>{Day(d.DueDate)}</td><td align=\"right\">{Vnd(d.Amount)}</td><td align=\"right\">{Vnd(d.Remaining)}</td>" +
                        $"<td align=\"right\">{d.DaysOverdue}</td></tr>");
        html.Append($"<tr><td colspan=\"5\"><b>Cộng quá hạn</b></td><td align=\"right\"><b>{Vnd(total)}</b></td><td></td></tr></table>");
        if (balance > total) html.Append($"<p>Tổng số tạm ứng chưa hoàn ứng (gồm khoản chưa đến hạn): <b>{Vnd(balance)}</b> đồng.</p>");
        html.Append("<p>Đề nghị anh/chị lập giấy thanh toán tạm ứng kèm chứng từ gốc (hoá đơn, vé, biên nhận…) hoặc nộp lại số tiền chưa sử dụng cho "
                    + "phòng kế toán. Khoản tạm ứng quá hạn có thể được trừ vào lương theo quy chế của đơn vị.</p>");
        html.Append("<p>Nếu anh/chị đã thanh toán, xin bỏ qua thư này và báo lại phòng kế toán để đối chiếu.</p>");
        html.Append($"<p>Trân trọng,<br/>Phòng kế toán — {E(co.Name)}");
        if (!string.IsNullOrWhiteSpace(co.Phone)) html.Append($"<br/>Điện thoại: {E(co.Phone)}");
        if (!string.IsNullOrWhiteSpace(co.Email)) html.Append($"<br/>Email: {E(co.Email)}");
        html.Append("</p>");
        return new(partnerId, who.Email, $"Nhắc hoàn ứng tạm ứng quá hạn — {co.Name}", html.ToString(), total, overdue.Count);
    }

    /// <summary>Gửi một thư nhắc (bấm tay: không xét số ngày nhắc lại). Ghi debt_reminders cả khi lỗi.</summary>
    public static async Task<Message> SendOneAsync(IDbConnection conn, int companyId, int partnerId, string? to, int? userId, DateTime asOf,
        CancellationToken ct = default)
    {
        var m = await BuildAsync(conn, companyId, partnerId, asOf);
        var addr = string.IsNullOrWhiteSpace(to) ? m.To : to.Trim();
        if (!MailEndpoints.IsEmail(addr)) throw new ErpException("Nhân viên chưa có email hợp lệ — ghi email ở danh mục nhân viên hoặc nhập địa chỉ nhận.");
        if (m.Count == 0) throw new ErpException("Nhân viên không có khoản tạm ứng nào quá hạn hoàn ứng.");
        var s = await Mailer.LoadAsync(conn, companyId);
        Mailer.EnsureReady(s);
        try
        {
            await Mailer.SendAsync(conn, companyId, s!, "advance-reminder", addr!, m.Subject, m.Html, ct);
            await LogAsync(conn, companyId, partnerId, addr!, m, "sent", null, userId);
        }
        catch (ErpException ex)
        {
            await LogAsync(conn, companyId, partnerId, addr!, m, "failed", ex.Message, userId);
            throw;
        }
        return m with { To = addr };
    }

    private static Task LogAsync(IDbConnection conn, int companyId, int partnerId, string to, Message m, string status, string? error, int? userId)
        => conn.ExecuteAsync("""
            insert into debt_reminders(company_id, partner_id, account, to_address, overdue_amount, invoices, status, error, sent_by)
            values (@companyId, @partnerId, @account, @to, @Overdue, @Count, @status, @error, @userId)
            """, new { companyId, partnerId, account = AdvanceEndpoints.DefaultAccount, to, m.Overdue, m.Count, status, error, userId });

    /// <summary>Lượt nhắc tự động (gọi trong lượt nhắc nợ, đã giữ khoá advisory); trả số thư đã gửi.</summary>
    public static async Task<int> RunAsync(IDbConnection conn, int? onlyCompany, DateTime today, ILogger log, CancellationToken ct = default)
    {
        var companies = (await conn.QueryAsync<(int Id, int Days)>("""
            select company_id, remind_advance_days from mail_settings where enabled and remind_advance and (@onlyCompany::int is null or company_id = @onlyCompany)
            """, new { onlyCompany })).ToList();
        var sent = 0;
        foreach (var (companyId, days) in companies)
        {
            var report = await DebtEndpoints.AgingAsync(conn, companyId, AdvanceEndpoints.DefaultAccount, today, null);
            var recent = (await conn.QueryAsync<int>("""
                select distinct partner_id from debt_reminders
                where company_id = @companyId and account like '141%' and status = 'sent' and sent_at > now() - make_interval(days => @days)
                """, new { companyId, days })).ToHashSet();
            foreach (var p in report.Partners.Where(p => p.Docs.Any(d => d.DaysOverdue > 0) && MailEndpoints.IsEmail(p.Email) && !recent.Contains(p.PartnerId)))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    await SendOneAsync(conn, companyId, p.PartnerId, null, null, today, ct);
                    sent++;
                }
                catch (ErpException ex)
                {
                    log.LogWarning("Nhắc hoàn ứng đơn vị {Company} nhân viên {Partner} lỗi: {Error}", companyId, p.PartnerCode, ex.Message);
                }
            }
        }
        return sent;
    }
}
