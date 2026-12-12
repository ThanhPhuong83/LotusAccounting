using System.Data;
using System.Globalization;
using System.Text;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record SettlementItem(long PaymentVoucherId, long? InvoiceVoucherId, int? OpeningInvoiceId, decimal Amount);
public sealed record SettlementInput(string Account, int PartnerId, List<SettlementItem> Items);
public sealed record SettlementAutoInput(string Account, int PartnerId, bool Apply);
/// <param name="PartnerIds">null / rỗng = mọi đối tượng có phát sinh trên tài khoản.</param>
public sealed record SettlementBatchInput(string Account, List<int>? PartnerIds, bool Apply);
public sealed record SettlementUndoInput(string Account, DateTime From, DateTime To, List<int>? PartnerIds, bool Apply);
/// <param name="Account">131 (mặc định) / 136x / 138x: nhắc khoản phải thu quá hạn; 331x: nhắc nhà cung cấp giao hàng cho khoản trả trước quá hạn.</param>
public sealed record DebtReminderInput(int PartnerId, string? To, bool Attach = true, string? Account = null);

/// <summary>
/// Đối trừ đích danh chứng từ thanh toán với hoá đơn công nợ, sổ theo dõi thanh toán từng hoá đơn, nhắc nợ quá hạn qua email.
/// Đối trừ không ghi sổ — chỉ quyết định hoá đơn nào được coi là đã trả (báo cáo tuổi nợ, sổ theo dõi, thư nhắc nợ).
/// </summary>
public static class DebtSettlementEndpoints
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    internal static string Vnd(decimal v) => v.ToString("#,0", Vi);
    internal static string Day(DateTime d) => d.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture);

    /// <summary>Một hoá đơn trong sổ theo dõi thanh toán (JSON snake_case như trước).</summary>
    internal sealed record PayRow(int PartnerId, string PartnerCode, string PartnerName, string Kind, long? VoucherId, string? VoucherType, string DocNo,
        string? InvoiceNo, DateTime DocDate, DateTime DueDate, decimal Amount, decimal Settled, decimal AutoPaid, decimal Paid, decimal Remaining, int DaysOverdue,
        string Status, string Payments);

    private static readonly Dictionary<string, string> PayStatus = new() { ["paid"] = "Đã trả hết", ["partial"] = "Trả một phần", ["open"] = "Chưa đến hạn", ["overdue"] = "Quá hạn" };

    /// <summary>Cột sổ theo dõi thanh toán (InvoicePaymentScreen) cho phân trang phía máy chủ.</summary>
    private static readonly GridColumn<PayRow>[] PayColumns =
    [
        new("partner_code", "text", r => r.PartnerCode), new("partner_name", "text", r => r.PartnerName), new("doc_no", "text", r => r.DocNo),
        new("invoice_no", "text", r => r.InvoiceNo), new("doc_date", "date", r => r.DocDate), new("due_date", "date", r => r.DueDate),
        new("amount", "money", r => r.Amount, true), new("settled", "money", r => r.Settled, true), new("auto_paid", "money", r => r.AutoPaid, true),
        new("remaining", "money", r => r.Remaining, true), new("days_overdue", "number", r => r.DaysOverdue),
        new("status", "text", r => PayStatus.GetValueOrDefault(r.Status, r.Status)), new("payments", "text", r => r.Payments),
    ];

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("").RequireAuthorization().CompanyScope();

        // ---- Màn đối trừ: hoá đơn còn lại, chứng từ thanh toán còn chưa đối trừ, các lần đã đối trừ ----
        g.MapGet("/debt-settlements/workspace", async (HttpContext ctx, Db db, string account, int partnerId) =>
        {
            await using var conn = await db.OpenAsync();
            var w = await WorkspaceAsync(conn, null, ctx.CompanyId(), await CheckAccount(conn, null, ctx.CompanyId(), account), partnerId);
            var list = await conn.QueryAsync("""
                select s.id, s.amount, s.created_at, pv.voucher_no as payment_no, pv.voucher_date as payment_date,
                       coalesce(iv.voucher_no, oi.invoice_no) as invoice_doc_no, coalesce(nullif(iv.invoice_no, ''), oi.invoice_no) as invoice_no,
                       u.full_name as created_by_name
                from debt_settlements s join vouchers pv on pv.id = s.payment_voucher_id
                left join vouchers iv on iv.id = s.invoice_voucher_id left join opening_invoices oi on oi.id = s.opening_invoice_id
                left join users u on u.id = s.created_by
                where s.company_id = @companyId and s.account = @account and s.partner_id = @partnerId order by s.id desc
                """, new { companyId = ctx.CompanyId(), account = account.Trim(), partnerId });
            return Results.Ok(new { invoices = w.Invoices, payments = w.Payments, settlements = list });
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/debt-settlements", async (HttpContext ctx, Db db, SettlementInput input) =>
        {
            var companyId = ctx.CompanyId();
            if (input.Items is not { Count: > 0 }) throw new ErpException("Chưa có dòng đối trừ nào.");
            if (input.Items.Count > 500) throw new ErpException("Tối đa 500 dòng một lần.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var account = await CheckAccount(conn, tx, companyId, input.Account);
            await Lock(conn, tx, companyId, input.PartnerId);
            var n = await SaveItemsAsync(conn, tx, companyId, ctx.UserId(), account, input.PartnerId, input.Items);
            await tx.CommitAsync();
            return Results.Ok(new { saved = n, total = input.Items.Sum(i => i.Amount) });
        }).RequirePerm(Perm.VoucherPost);

        // Đối trừ tự động: tiền chưa đối trừ của chứng từ thanh toán (theo ngày) trả hoá đơn còn lại hạn sớm nhất trước — chứng từ thanh toán gắn hợp đồng
        // trả hoá đơn cùng hợp đồng trước. Apply = false: chỉ xem.
        g.MapPost("/debt-settlements/auto", async (HttpContext ctx, Db db, SettlementAutoInput input) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var account = await CheckAccount(conn, tx, companyId, input.Account);
            await Lock(conn, tx, companyId, input.PartnerId);
            var (items, pays, invs) = await SuggestAsync(conn, tx, companyId, account, input.PartnerId);
            if (input.Apply && items.Count > 0)
            {
                await SaveItemsAsync(conn, tx, companyId, ctx.UserId(), account, input.PartnerId, items);
                await tx.CommitAsync();
            }
            return Results.Ok(new
            {
                applied = input.Apply && items.Count > 0, total = items.Sum(i => i.Amount),
                items = items.Select(i => new
                {
                    payment_voucher_id = i.PaymentVoucherId, payment_no = pays.First(p => p.VoucherId == i.PaymentVoucherId).VoucherNo,
                    invoice_voucher_id = i.InvoiceVoucherId, opening_invoice_id = i.OpeningInvoiceId,
                    invoice_doc_no = invs.First(v => v.VoucherId == i.InvoiceVoucherId && v.OpeningInvoiceId == i.OpeningInvoiceId).DocNo, amount = i.Amount,
                }),
            });
        }).RequirePerm(Perm.VoucherPost);

        // Đối trừ tự động nhiều đối tượng: xem trước từng đối tượng (số dòng, số tiền) → áp dụng cho các đối tượng chọn, một giao dịch.
        // PartnerIds null = mọi đối tượng có phát sinh trên tài khoản.
        g.MapPost("/debt-settlements/auto-batch", async (HttpContext ctx, Db db, SettlementBatchInput input) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var account = await CheckAccount(conn, tx, companyId, input.Account);
            var ids = input.PartnerIds is { Count: > 0 } l ? l.Distinct().Order().ToList()
                : (await conn.QueryAsync<int>("""
                    select distinct partner_id from ledger_entries where company_id = @companyId and partner_id is not null and account = @account order by 1
                    """, new { companyId, account }, tx)).ToList();
            if (ids.Count > 2000) throw new ErpException("Quá nhiều đối tượng (tối đa 2.000 một lần) — chọn bớt.");
            var rows = new List<object>();
            decimal total = 0;
            foreach (var pid in ids)
            {
                if (input.Apply) await Lock(conn, tx, companyId, pid);
                var (items, _, _) = await SuggestAsync(conn, tx, companyId, account, pid);
                if (items.Count == 0) continue;
                if (input.Apply) await SaveItemsAsync(conn, tx, companyId, ctx.UserId(), account, pid, items);
                var p = await conn.QuerySingleAsync<(string Code, string Name)>("select code, name from partners where id = @pid", new { pid }, tx);
                rows.Add(new { partner_id = pid, partner_code = p.Code, partner_name = p.Name, count = items.Count, total = items.Sum(i => i.Amount) });
                total += items.Sum(i => i.Amount);
            }
            if (input.Apply && rows.Count > 0)
            {
                await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "auto-batch", "debt_settlements", null, $"{account}: {rows.Count} đối tượng, {Vnd(total)}");
                await tx.CommitAsync();
            }
            return Results.Ok(new { applied = input.Apply && rows.Count > 0, total, partners = rows });
        }).RequirePerm(Perm.VoucherPost);

        // Bỏ đối trừ hàng loạt: các dòng đối trừ của chứng từ thanh toán có ngày trong khoảng (một / nhiều / mọi đối tượng). Apply = false: xem trước.
        g.MapPost("/debt-settlements/undo-batch", async (HttpContext ctx, Db db, SettlementUndoInput input) =>
        {
            var companyId = ctx.CompanyId();
            if (input.From.Date > input.To.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var account = await CheckAccount(conn, tx, companyId, input.Account);
            var ids = input.PartnerIds is { Count: > 0 } l ? l.Distinct().ToArray() : null;
            var args = new { companyId, account, from = input.From.Date, to = input.To.Date, ids };
            var rows = (await conn.QueryAsync<(int PartnerId, string Code, string Name, int Count, decimal Total)>("""
                select s.partner_id, p.code, p.name, count(*)::int, sum(s.amount)
                from debt_settlements s join vouchers pv on pv.id = s.payment_voucher_id join partners p on p.id = s.partner_id
                where s.company_id = @companyId and s.account = @account and pv.voucher_date between @from::date and @to::date
                  and (@ids::int[] is null or s.partner_id = any(@ids))
                group by s.partner_id, p.code, p.name order by p.code
                """, args, tx)).ToList();
            if (input.Apply && rows.Count > 0)
            {
                var n = await conn.ExecuteAsync("""
                    delete from debt_settlements s using vouchers pv
                    where pv.id = s.payment_voucher_id and s.company_id = @companyId and s.account = @account and pv.voucher_date between @from::date and @to::date
                      and (@ids::int[] is null or s.partner_id = any(@ids))
                    """, args, tx);
                await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "undo-batch", "debt_settlements", null,
                    $"{account} {Day(input.From)}–{Day(input.To)}: {rows.Count} đối tượng, {n} dòng, {Vnd(rows.Sum(r => r.Total))}");
                await tx.CommitAsync();
            }
            return Results.Ok(new
            {
                applied = input.Apply && rows.Count > 0, total = rows.Sum(r => r.Total),
                partners = rows.Select(r => new { partner_id = r.PartnerId, partner_code = r.Code, partner_name = r.Name, count = r.Count, total = r.Total }),
            });
        }).RequirePerm(Perm.VoucherPost);

        g.MapDelete("/debt-settlements/{id:long}", async (HttpContext ctx, Db db, long id) =>
        {
            await using var conn = await db.OpenAsync();
            var amount = await conn.ExecuteScalarAsync<decimal?>(
                "delete from debt_settlements where id = @id and company_id = @companyId returning amount", new { id, companyId = ctx.CompanyId() })
                ?? throw new ErpException("Không tìm thấy dòng đối trừ.", 404);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "delete", "debt_settlements", id, $"{amount:0}");
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        // ---- Sổ theo dõi thanh toán hoá đơn: mọi khoản tăng công nợ trong kỳ, đã trả (đích danh / tự trừ theo hạn), còn lại ----
        g.MapGet("/reports/invoice-payments", async (HttpContext ctx, Db db, string account, DateTime from, DateTime to, int? partnerId, string? status) =>
        {
            if (string.IsNullOrWhiteSpace(account)) throw new ErpException("Chưa chọn tài khoản công nợ.");
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var report = await DebtEndpoints.AgingAsync(conn, companyId, account.Trim(), to.Date, partnerId);
            var detail = (await conn.QueryAsync<(long? InvoiceVoucherId, int? OpeningInvoiceId, string PaymentNo, DateTime PaymentDate, decimal Amount)>("""
                select s.invoice_voucher_id, s.opening_invoice_id, pv.voucher_no, pv.posting_date::timestamp, s.amount
                from debt_settlements s join vouchers pv on pv.id = s.payment_voucher_id
                where s.company_id = @companyId and s.account like @prefix and pv.status = 'posted' and pv.posting_date <= @to::date
                  and (@partnerId::int is null or s.partner_id = @partnerId)
                order by pv.posting_date, pv.voucher_no
                """, new { companyId, prefix = account.Trim() + "%", to = to.Date, partnerId }))
                .ToLookup(x => x.InvoiceVoucherId is long v ? $"v{v}" : $"o{x.OpeningInvoiceId}");
            var rows = report.Partners.SelectMany(p => p.AllDocs.Select(d => (p, d)))
                .Where(x => x.d.Kind == "opening-rest" ? from.Date <= x.d.DocDate : x.d.DocDate >= from.Date && x.d.DocDate <= to.Date)
                .Select(x =>
                {
                    var d = x.d;
                    var key = d.VoucherId is long v ? $"v{v}" : $"o{d.OpeningId}";
                    var st = d.Remaining <= 0 ? "paid" : d.DaysOverdue > 0 ? "overdue" : d.Paid > 0 ? "partial" : "open";
                    return new PayRow(x.p.PartnerId, x.p.PartnerCode, x.p.PartnerName, d.Kind, d.VoucherId, d.VoucherType, d.DocNo, d.InvoiceNo, d.DocDate,
                        d.DueDate, d.Amount, d.Settled, d.AutoPaid, d.Paid, d.Remaining, d.DaysOverdue, st,
                        string.Join("; ", detail[key].Select(s => $"{s.PaymentNo} {Day(s.PaymentDate)}: {Vnd(s.Amount)}")));
                })
                .Where(r => string.IsNullOrEmpty(status) || status == "all" || r.Status == status || (status == "unpaid" && r.Status != "paid"))
                .OrderBy(r => r.PartnerCode, StringComparer.Ordinal).ThenBy(r => r.DocDate).ThenBy(r => r.DocNo, StringComparer.Ordinal)
                .ToList();
            // Phân trang phía máy chủ (TK 131 cả năm vài chục nghìn hoá đơn): lọc / sắp xếp / tổng như lưới web.
            if (GridQuery.From(ctx.Request) is { } q)
            {
                var pg = q.Apply(rows, PayColumns);
                return Results.Ok(new { rows = pg.Rows, total = pg.Total, totals = pg.Totals });
            }
            return Results.Ok(rows);
        }).RequirePerm(Perm.ReportView);

        // ---- Biên bản đối chiếu công nợ (PDF) ----
        g.MapGet("/reports/debt-confirmation/pdf", async (HttpContext ctx, Db db, string account, int partnerId, DateTime from, DateTime to) =>
        {
            if (string.IsNullOrWhiteSpace(account)) throw new ErpException("Chưa chọn tài khoản công nợ.");
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            await using var conn = await db.OpenAsync();
            var d = await ConfirmationAsync(conn, ctx.CompanyId(), account.Trim(), partnerId, from.Date, to.Date);
            return Results.File(VoucherPrint.DebtConfirmation(d), Pdf.ContentType, ConfirmationFileName(d));
        }).RequirePerm(Perm.ReportView);

        // ---- Nhắc nợ quá hạn (phải thu 131 / 136 / 138) và nhắc nhà cung cấp giao hàng cho khoản trả trước quá hạn (331) ----
        g.MapGet("/debt-reminders/preview", async (HttpContext ctx, Db db, int partnerId, DateTime? date, string? account) =>
        {
            var acc = DebtReminderService.AccountOf(account);
            var asOf = (date ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            var m = await DebtReminderService.BuildForAsync(conn, ctx.CompanyId(), partnerId, asOf, acc);
            return Results.Ok(new { account = acc, prepay = DebtReminderService.IsPrepay(acc), to = m.To, subject = m.Subject, html = m.Html, overdue = m.Overdue,
                invoices = m.Invoices, template_min_days = m.TemplateMinDays, attachment_from = await DebtReminderService.ConfirmFromAsync(conn, ctx.CompanyId(), asOf) });
        }).RequirePerm(Perm.ReportView);

        g.MapPost("/debt-reminders/send", async (HttpContext ctx, Db db, DebtReminderInput input) =>
        {
            var acc = DebtReminderService.AccountOf(input.Account);
            await using var conn = await db.OpenAsync();
            var r = await DebtReminderService.SendOneAsync(conn, ctx.CompanyId(), input.PartnerId, input.To, ctx.UserId(), DateTime.Today, input.Attach, acc);
            return Results.Ok(new { to = r.To, overdue = r.Overdue, invoices = r.Invoices });
        }).RequirePerm(Perm.VoucherPost);

        // Thư nhắc đã gửi theo TK (mặc định 131 phải thu; 136 / 138 phải thu khác; 141 = nhắc hoàn ứng tạm ứng; 331 = nhắc giao hàng cho khoản trả trước).
        g.MapGet("/debt-reminders", async (HttpContext ctx, Db db, int? partnerId, string? account) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select r.id, r.partner_id, p.code as partner_code, p.name as partner_name, r.account, r.to_address, r.overdue_amount, r.invoices, r.status, r.error,
                       r.sent_at, coalesce(u.full_name, 'Tự động') as sent_by_name
                from debt_reminders r join partners p on p.id = r.partner_id left join users u on u.id = r.sent_by
                where r.company_id = @companyId and (@partnerId::int is null or r.partner_id = @partnerId) and r.account like @account || '%'
                order by r.id desc limit 300
                """, new { companyId = ctx.CompanyId(), partnerId, account = string.IsNullOrWhiteSpace(account) ? DebtReminderService.Account : account.Trim() }));
        }).RequirePerm(Perm.ReportView);

        // Chạy ngay lượt nhắc tự động của đơn vị (quản trị; thường do tiến trình nền chạy định kỳ).
        g.MapPost("/debt-reminders/run", async (HttpContext ctx, DebtReminderService s) =>
            Results.Ok(new { sent = await s.RunAsync(ctx.CompanyId()) })).RequirePerm(Perm.SysAdmin);
    }

    // ================================================================ biên bản đối chiếu

    internal static string ConfirmationFileName(DebtConfirmDoc d)
        => $"Doi_chieu_cong_no_{new string(d.PartnerCode.Where(char.IsLetterOrDigit).ToArray())}_{d.To:yyyyMMdd}.pdf";

    /// <summary>Số liệu biên bản đối chiếu: số dư đầu kỳ (số dư ban đầu + sổ trước kỳ), phát sinh trong kỳ gộp theo chứng từ.</summary>
    internal static async Task<DebtConfirmDoc> ConfirmationAsync(IDbConnection conn, int companyId, string account, int partnerId, DateTime from, DateTime to)
    {
        var prefix = account + "%";
        var credit = DebtAging.IncreasesOnCredit(account);
        var p = await conn.QuerySingleOrDefaultAsync<(string Code, string Name, string? Address, string? TaxCode)?>(
            "select code, name, address, tax_code from partners where id = @partnerId and company_id = @companyId", new { partnerId, companyId })
            ?? throw new ErpException("Đối tượng không thuộc đơn vị đang làm việc.", 404);
        var co = await conn.QuerySingleAsync<PrintCompany>("""
            select name as "Name", address as "Address", tax_code as "TaxCode", director as "Director", chief_accountant as "ChiefAccountant",
                   cashier as "Cashier" from companies where id = @companyId
            """, new { companyId });
        var phone = await conn.ExecuteScalarAsync<string?>("select phone from companies where id = @companyId", new { companyId });
        var opening = await conn.ExecuteScalarAsync<decimal>("""
            select coalesce((select sum(case when @credit then credit - debit else debit - credit end) from opening_balances
                             where company_id = @companyId and account like @prefix and partner_id = @partnerId), 0)
                 + coalesce((select sum(case when @credit then credit - debit else debit - credit end) from ledger_entries
                             where company_id = @companyId and account like @prefix and partner_id = @partnerId and posting_date < @from::date), 0)
            """, new { companyId, prefix, partnerId, credit, from });
        var lines = (await conn.QueryAsync<DebtConfirmLine>("""
            select min(l.posting_date)::timestamp as "Date", l.voucher_no as "VoucherNo", nullif(v.invoice_no, '') as "InvoiceNo",
                   coalesce(v.description, min(l.description)) as "Description",
                   sum(case when @credit then l.credit else l.debit end) as "Increase", sum(case when @credit then l.debit else l.credit end) as "Decrease"
            from ledger_entries l join vouchers v on v.id = l.voucher_id
            where l.company_id = @companyId and l.account like @prefix and l.partner_id = @partnerId and l.posting_date between @from::date and @to::date
            group by l.voucher_id, l.voucher_no, v.invoice_no, v.description
            order by 1, 2
            """, new { companyId, prefix, partnerId, credit, from, to })).ToList();
        return new(co, phone, p.Code, p.Name, p.Address, p.TaxCode, account, credit, from, to, opening, lines);
    }

    // ================================================================ đối trừ

    public sealed record WsInvoice(string Kind, long? VoucherId, int? OpeningInvoiceId, string? VoucherType, string DocNo, string? InvoiceNo,
        DateTime DocDate, DateTime DueDate, decimal Amount, decimal Settled, decimal Remaining, string? BlockedReason = null)
    {
        /// <summary>Hoá đơn mua lệch đơn mua, chưa gỡ chặn (154): không đối trừ / trả tiền theo hoá đơn.</summary>
        public bool Blocked => BlockedReason is not null;
    }

    public sealed record WsPayment(long VoucherId, string VoucherType, string VoucherNo, DateTime VoucherDate, string? Description, decimal Amount,
        decimal Settled, decimal Available);

    public sealed record Workspace(List<WsInvoice> Invoices, List<WsPayment> Payments);

    private sealed record NetRow(long VoucherId, string VoucherType, string VoucherNo, DateTime VoucherDate, string? InvoiceNo, DateTime? DueDate,
        string? Description, decimal Net);

    /// <summary>Gợi ý đối trừ tự động của một đối tượng: tiền chưa đối trừ (theo ngày) trả hoá đơn hạn sớm nhất — cùng hợp đồng trước (109).</summary>
    private static async Task<(List<SettlementItem> Items, List<WsPayment> Pays, List<WsInvoice> Invs)> SuggestAsync(NpgsqlConnection conn, NpgsqlTransaction tx,
        int companyId, string account, int partnerId)
    {
        var w = await WorkspaceAsync(conn, tx, companyId, account, partnerId);
        var pays = w.Payments.Where(p => p.Available > 0).ToList();
        var invs = w.Invoices.Where(i => i.Remaining > 0 && !i.Blocked).ToList();
        if (pays.Count == 0 || invs.Count == 0) return ([], pays, invs);
        var vids = pays.Select(p => p.VoucherId).Concat(invs.Select(i => i.VoucherId ?? 0)).ToArray();
        var contractOf = (await conn.QueryAsync<(long Id, int? ContractId)>("select id, contract_id from vouchers where id = any(@vids)", new { vids }, tx))
            .ToDictionary(x => x.Id, x => x.ContractId);
        var items = DebtAging.Suggest(pays.Select(p => p.Available).ToList(), invs.Select(i => i.Remaining).ToList(),
                pays.Select(p => contractOf.GetValueOrDefault(p.VoucherId)).ToList(),
                invs.Select(i => i.VoucherId is long v ? contractOf.GetValueOrDefault(v) : null).ToList())
            .Select(x => new SettlementItem(pays[x.Payment].VoucherId, invs[x.Invoice].VoucherId, invs[x.Invoice].OpeningInvoiceId, x.Amount)).ToList();
        return (items, pays, invs);
    }

    /// <summary>
    /// Hoá đơn (chứng từ ghi tăng + hoá đơn đầu kỳ) và chứng từ thanh toán (ghi giảm) của TK chi tiết × đối tượng, đã ghi sổ, kèm số đã đối trừ.
    /// </summary>
    internal static async Task<Workspace> WorkspaceAsync(IDbConnection conn, IDbTransaction? tx, int companyId, string account, int partnerId)
    {
        var p = await conn.QuerySingleOrDefaultAsync<(int? Terms, int Id)?>(
            "select payment_terms_days, id from partners where id = @partnerId and company_id = @companyId", new { partnerId, companyId }, tx)
            ?? throw new ErpException("Đối tượng không thuộc đơn vị đang làm việc.", 404);
        var credit = DebtAging.IncreasesOnCredit(account);
        var terms = await AdvanceEndpoints.TermsOverrideAsync(conn, companyId, account) ?? p.Terms;
        var nets = (await conn.QueryAsync<NetRow>("""
            select v.id as "VoucherId", v.voucher_type as "VoucherType", v.voucher_no as "VoucherNo", v.voucher_date::timestamp as "VoucherDate",
                   nullif(v.invoice_no, '') as "InvoiceNo", v.due_date::timestamp as "DueDate", v.description as "Description",
                   sum(case when @credit then l.credit - l.debit else l.debit - l.credit end) as "Net"
            -- Thuế của lần nhận hoá đơn cộng vào hoá đơn mua gốc (118).
            from ledger_entries l left join voucher_lines dl on dl.id = l.line_id
            join vouchers v on v.id = coalesce(dl.debt_voucher_id, l.voucher_id)
            where l.company_id = @companyId and l.account = @account and l.partner_id = @partnerId
            group by 1, 2, 3, 4, 5, 6, 7
            """, new { companyId, account, partnerId, credit }, tx)).ToList();
        var settled = (await conn.QueryAsync<(long Payment, long? Invoice, int? Opening, decimal Amount)>("""
            select payment_voucher_id, invoice_voucher_id, opening_invoice_id, amount from debt_settlements
            where company_id = @companyId and account = @account and partner_id = @partnerId
            """, new { companyId, account, partnerId }, tx)).ToList();
        var opening = await conn.QueryAsync<(int Id, string No, DateTime Date, DateTime? Due, decimal Amount)>("""
            select id, invoice_no, invoice_date::timestamp, due_date::timestamp, amount from opening_invoices
            where company_id = @companyId and account = @account and partner_id = @partnerId
            """, new { companyId, account, partnerId }, tx);
        var invoices = new List<WsInvoice>();
        foreach (var o in opening)
        {
            var s = settled.Where(x => x.Opening == o.Id).Sum(x => x.Amount);
            invoices.Add(new("opening-invoice", null, o.Id, null, o.No, o.No, o.Date, DebtAging.DueOf(o.Date, o.Due, terms), o.Amount, s, o.Amount - s));
        }
        var blocked = await InvoiceMatchStore.BlockedAsync(conn, tx, companyId, nets.Where(n => n.Net > 0 && n.VoucherType == "MH").Select(n => n.VoucherId));
        foreach (var n in nets.Where(n => n.Net > 0))
        {
            var s = settled.Where(x => x.Invoice == n.VoucherId).Sum(x => x.Amount);
            invoices.Add(new("voucher", n.VoucherId, null, n.VoucherType, n.VoucherNo, n.InvoiceNo, n.VoucherDate,
                DebtAging.DueOf(n.VoucherDate, n.DueDate, terms), n.Net, s, n.Net - s, blocked.GetValueOrDefault(n.VoucherId)));
        }
        var payments = nets.Where(n => n.Net < 0).Select(n =>
        {
            var s = settled.Where(x => x.Payment == n.VoucherId).Sum(x => x.Amount);
            return new WsPayment(n.VoucherId, n.VoucherType, n.VoucherNo, n.VoucherDate, n.Description, -n.Net, s, -n.Net - s);
        }).OrderBy(x => x.VoucherDate).ThenBy(x => x.VoucherId).ToList();
        return new(invoices.OrderBy(i => i.DueDate).ThenBy(i => i.DocDate).ThenBy(i => i.VoucherId ?? 0).ThenBy(i => i.DocNo, StringComparer.Ordinal).ToList(),
            payments);
    }

    internal static async Task<int> SaveItemsAsync(IDbConnection conn, IDbTransaction tx, int companyId, int userId, string account, int partnerId,
        IReadOnlyList<SettlementItem> items)
    {
        var w = await WorkspaceAsync(conn, tx, companyId, account, partnerId);
        var payLeft = w.Payments.ToDictionary(p => p.VoucherId, p => p.Available);
        var invLeft = w.Invoices.ToDictionary(i => i.VoucherId is long v ? $"v{v}" : $"o{i.OpeningInvoiceId}", i => i.Remaining);
        foreach (var it in items)
        {
            if (it.Amount <= 0) throw new ErpException("Số đối trừ phải lớn hơn 0.");
            if (decimal.Round(it.Amount, 2) != it.Amount) throw new ErpException("Số đối trừ tối đa 2 số lẻ.");
            if ((it.InvoiceVoucherId is null) == (it.OpeningInvoiceId is null)) throw new ErpException("Mỗi dòng đối trừ chọn đúng một hoá đơn.");
            var pay = w.Payments.FirstOrDefault(p => p.VoucherId == it.PaymentVoucherId)
                ?? throw new ErpException("Chứng từ thanh toán không ghi giảm công nợ của đối tượng này trên tài khoản đã chọn.");
            var key = it.InvoiceVoucherId is long v ? $"v{v}" : $"o{it.OpeningInvoiceId}";
            var inv = w.Invoices.FirstOrDefault(i => (i.VoucherId is long iv ? $"v{iv}" : $"o{i.OpeningInvoiceId}") == key)
                ?? throw new ErpException("Hoá đơn không ghi tăng công nợ của đối tượng này trên tài khoản đã chọn.");
            if (inv.Blocked)
                throw new ErpException($"Hoá đơn {inv.DocNo} đang bị chặn thanh toán vì lệch đơn mua — người có quyền gỡ chặn ở màn Hoá đơn mua hàng trước khi trả tiền / đối trừ.");
            if (it.Amount > payLeft[pay.VoucherId])
                throw new ErpException($"{pay.VoucherNo} chỉ còn {Vnd(payLeft[pay.VoucherId])} chưa đối trừ.");
            if (it.Amount > invLeft[key])
                throw new ErpException($"Hoá đơn {inv.DocNo} chỉ còn {Vnd(invLeft[key])} chưa đối trừ.");
            payLeft[pay.VoucherId] -= it.Amount;
            invLeft[key] -= it.Amount;
            var id = await conn.ExecuteScalarAsync<long>("""
                insert into debt_settlements(company_id, account, partner_id, payment_voucher_id, invoice_voucher_id, opening_invoice_id, amount, created_by)
                values (@companyId, @account, @partnerId, @PaymentVoucherId, @InvoiceVoucherId, @OpeningInvoiceId, @Amount, @userId) returning id
                """, new { companyId, account, partnerId, it.PaymentVoucherId, it.InvoiceVoucherId, it.OpeningInvoiceId, it.Amount, userId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "create", "debt_settlements", id, $"{pay.VoucherNo} → {inv.DocNo}: {it.Amount:0}");
        }
        return items.Count;
    }

    /// <summary>TK đối trừ: TK chi tiết theo dõi theo đối tượng (131, 331, 141…).</summary>
    internal static async Task<string> CheckAccount(IDbConnection conn, IDbTransaction? tx, int companyId, string? account)
    {
        var acc = (account ?? "").Trim();
        var ok = await conn.ExecuteScalarAsync<bool>("""
            select exists(select 1 from accounts a where a.company_id = @companyId and a.code = @acc and a.track_partner
                and not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code))
            """, new { companyId, acc }, tx);
        return ok ? acc : throw new ErpException($"TK {acc} không phải TK chi tiết theo dõi theo đối tượng (131, 331, 141…).");
    }

    private static Task Lock(IDbConnection conn, IDbTransaction tx, int companyId, int partnerId)
        => conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('settle:' || @companyId || ':' || @partnerId))", new { companyId, partnerId }, tx);
}

/// <summary>
/// Nhắc khách hàng nợ quá hạn (TK 131) qua email: một thư liệt kê hoá đơn quá hạn còn nợ. Tự động: đơn vị bật gửi thư và bật nhắc nợ,
/// khách có email, chưa nhắc trong <c>remind_debt_days</c> ngày. Cùng mẫu thư: phải thu nội bộ 136 / phải thu khác 138 (bật <c>remind_other</c>).
/// Cùng lượt: nhắc nhân viên hoàn ứng tạm ứng quá hạn (<see cref="AdvanceReminders"/>), nhắc nhà cung cấp giao hàng cho khoản trả trước quá hạn
/// (<see cref="PrepaymentReminders"/>).
/// Nhiều tiến trình API chạy cùng lúc: khoá advisory.
/// </summary>
public sealed class DebtReminderService(Db db, ILogger<DebtReminderService> log)
{
    public const string Account = "131";

    /// <summary>TK phải thu nhắc khoản quá hạn (nhận cả TK chi tiết): khách hàng, phải thu nội bộ, phải thu khác.</summary>
    public static readonly string[] ReceivableAccounts = ["131", "136", "138"];

    /// <summary>Tự nhắc khi bật <c>remind_other</c>: phải thu nội bộ, phải thu khác.</summary>
    public static readonly string[] OtherAccounts = ["136", "138"];

    /// <summary>Phải trả người bán: nhắc nhà cung cấp giao hàng / xuất hoá đơn cho khoản đã trả trước quá hạn.</summary>
    public const string PrepayAccount = "331";

    public static bool IsPrepay(string account) => account.StartsWith(PrepayAccount, StringComparison.Ordinal);

    /// <summary>TK của thư nhắc: trống = 131; nhận 131x / 136x / 138x / 331x.</summary>
    public static string AccountOf(string? account)
    {
        var acc = string.IsNullOrWhiteSpace(account) ? Account : account.Trim();
        if (acc.Length > 20 || !acc.All(char.IsLetterOrDigit)
            || !(ReceivableAccounts.Any(a => acc.StartsWith(a, StringComparison.Ordinal)) || IsPrepay(acc)))
            throw new ErpException("Thư nhắc dùng cho TK 131, 136, 138 (khoản phải thu quá hạn) hoặc 331 (trả trước nhà cung cấp quá hạn giao hàng / hoá đơn).");
        return acc;
    }

    /// <summary>Dựng thư theo TK: 331x = thư nhắc giao hàng cho khoản trả trước, còn lại = thư nhắc nợ theo mẫu.</summary>
    public static Task<Message> BuildForAsync(IDbConnection conn, int companyId, int partnerId, DateTime asOf, string account)
        => IsPrepay(account)
            ? PrepaymentReminders.BuildAsync(conn, companyId, partnerId, asOf, account)
            : BuildAsync(conn, companyId, partnerId, asOf, null, account);

    public sealed record Message(int PartnerId, string? To, string Subject, string Html, decimal Overdue, int Invoices)
    {
        /// <summary>Mức mẫu đã dùng (số ngày quá hạn tối thiểu của mẫu).</summary>
        public int? TemplateMinDays { get; init; }
    }

    /// <summary>Các mức mẫu đơn vị đã soạn cho một loại thư (<see cref="MailTemplates.Kinds"/>); trống = dùng mẫu mặc định của loại đó.</summary>
    public static async Task<List<MailTemplates.Template>> TemplatesAsync(IDbConnection conn, int companyId, string kind = MailTemplates.DebtKind)
        => (await conn.QueryAsync<MailTemplates.Template>("""
            select min_days as "MinDays", subject as "Subject", body as "Body" from mail_templates
            where company_id = @companyId and kind = @kind order by min_days
            """, new { companyId, kind })).ToList();

    /// <summary>
    /// Dựng thư nhắc khoản phải thu quá hạn theo mẫu của đơn vị (mức theo số ngày quá hạn lâu nhất), chưa có mẫu thì dùng mẫu mặc định. TK 131 dùng mẫu
    /// nhắc nợ khách hàng; 136 / 138 dùng mẫu phải thu nội bộ / phải thu khác (bảng không có cột số hoá đơn). <paramref name="custom"/>: mẫu đang soạn để xem thử.
    /// </summary>
    public static async Task<Message> BuildAsync(IDbConnection conn, int companyId, int partnerId, DateTime asOf, MailTemplates.Template? custom = null,
        string account = Account)
    {
        var co = await conn.QuerySingleAsync<(string Name, string? TaxCode, string? Address, string? Phone, string? Email)>(
            "select name, tax_code, address, phone, email from companies where id = @companyId", new { companyId });
        var report = await DebtEndpoints.AgingAsync(conn, companyId, account, asOf, partnerId);
        var p = report.Partners.FirstOrDefault();
        var who = await conn.QuerySingleOrDefaultAsync<(string Code, string Name, string? Email)>(
            "select code, name, nullif(trim(email), '') from partners where id = @partnerId and company_id = @companyId", new { partnerId, companyId });
        if (who.Code is null) throw new ErpException("Đối tượng không thuộc đơn vị đang làm việc.", 404);
        var name = p?.PartnerName ?? who.Name;
        var email = p?.Email ?? who.Email;
        var overdue = (p?.Docs ?? []).Where(d => d.DaysOverdue > 0).ToList();
        var total = overdue.Sum(d => d.Remaining);
        var balance = p?.Balance ?? 0;
        var maxDays = overdue.Count == 0 ? 0 : overdue.Max(d => d.DaysOverdue);
        string E(string? s) => Mailer.Esc(s);
        var kind = MailTemplates.KindOfAccount(account);
        var other = kind.Key == MailTemplates.OtherKind;

        var table = new StringBuilder();
        table.Append("<table cellpadding=\"6\" style=\"border-collapse:collapse;font-size:13px\" border=\"1\"><tr><th>Chứng từ</th>"
                     + (other ? "" : "<th>Số hoá đơn</th>") + "<th>Ngày</th>" +
                     "<th>Hạn thanh toán</th><th>Số tiền</th><th>" + (other ? "Còn phải thu" : "Còn nợ") + "</th><th>Quá hạn (ngày)</th></tr>");
        foreach (var d in overdue)
            table.Append($"<tr><td>{E(d.DocNo)}</td>" + (other ? "" : $"<td>{E(d.InvoiceNo)}</td>")
                         + $"<td>{DebtSettlementEndpoints.Day(d.DocDate)}</td><td>{DebtSettlementEndpoints.Day(d.DueDate)}</td>" +
                         $"<td align=\"right\">{DebtSettlementEndpoints.Vnd(d.Amount)}</td><td align=\"right\">{DebtSettlementEndpoints.Vnd(d.Remaining)}</td>" +
                         $"<td align=\"right\">{d.DaysOverdue}</td></tr>");
        table.Append($"<tr><td colspan=\"{(other ? 4 : 5)}\"><b>{(other ? "Tổng quá hạn" : "Tổng nợ quá hạn")}</b></td>"
                     + $"<td align=\"right\"><b>{DebtSettlementEndpoints.Vnd(total)}</b></td><td></td></tr></table>");
        if (balance > total)
            table.Append($"<p>{(other ? "Tổng còn phải thu" : "Tổng công nợ hiện tại")} (gồm khoản chưa đến hạn): <b>{DebtSettlementEndpoints.Vnd(balance)}</b> đồng.</p>");

        var banks = (await conn.QueryAsync<(string No, string Bank, string? Branch)>("""
            select account_no, bank_name, branch from bank_accounts where company_id = @companyId and is_active and currency = 'VND' order by code
            """, new { companyId })).ToList();
        var bankHtml = string.Join("<br/>", banks.Select(b => $"Số tài khoản <b>{E(b.No)}</b> — {E(b.Bank)}{(string.IsNullOrWhiteSpace(b.Branch) ? "" : ", " + E(b.Branch))}"));
        var sign = Signature(co.Name, co.TaxCode, co.Address, co.Phone, co.Email);

        var values = new Dictionary<string, string>
        {
            ["ten_khach"] = name, ["ma_khach"] = who.Code, ["ten_doi_tuong"] = name, ["ma_doi_tuong"] = who.Code, ["ngay"] = DebtSettlementEndpoints.Day(asOf),
            ["loai_khoan"] = MailTemplates.OtherLabel(account), ["tai_khoan"] = account,
            ["tong_qua_han"] = DebtSettlementEndpoints.Vnd(total), ["so_khoan"] = overdue.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["qua_han_lau_nhat"] = maxDays.ToString(System.Globalization.CultureInfo.InvariantCulture), ["tong_cong_no"] = DebtSettlementEndpoints.Vnd(balance),
            ["ten_don_vi"] = co.Name, ["ma_so_thue"] = co.TaxCode ?? "", ["dia_chi"] = co.Address ?? "", ["dien_thoai"] = co.Phone ?? "",
            ["email_don_vi"] = co.Email ?? "",
            ["bang_hoa_don"] = table.ToString(), ["bang_khoan"] = table.ToString(), ["tai_khoan_nhan"] = bankHtml, ["chu_ky"] = sign,
        };
        var tpl = custom ?? MailTemplates.Pick(await TemplatesAsync(conn, companyId, kind.Key), maxDays, kind.Default);
        var htmlKeys = kind.Fields.Where(f => f.Html).Select(f => f.Key).ToHashSet();
        return new(partnerId, email, MailTemplates.RenderSubject(tpl.Subject, values), MailTemplates.RenderBody(tpl.Body, values, htmlKeys), total, overdue.Count)
        {
            TemplateMinDays = custom is null ? tpl.MinDays : null,
        };
    }

    /// <summary>Khối ký tên đơn vị cuối thư (HTML).</summary>
    internal static string Signature(string name, string? taxCode, string? address, string? phone, string? email)
    {
        string E(string? s) => Mailer.Esc(s);
        var sign = new StringBuilder($"<p>Trân trọng,<br/>{E(name)}");
        if (!string.IsNullOrWhiteSpace(taxCode)) sign.Append($"<br/>Mã số thuế: {E(taxCode)}");
        if (!string.IsNullOrWhiteSpace(address)) sign.Append($"<br/>{E(address)}");
        if (!string.IsNullOrWhiteSpace(phone)) sign.Append($"<br/>Điện thoại: {E(phone)}");
        if (!string.IsNullOrWhiteSpace(email)) sign.Append($"<br/>Email: {E(email)}");
        return sign.Append("</p>").ToString();
    }

    /// <summary>Biên bản đối chiếu kèm thư: từ đầu năm (hoặc ngày bắt đầu dùng phần mềm nếu muộn hơn) đến ngày nhắc.</summary>
    public static async Task<DateTime> ConfirmFromAsync(IDbConnection conn, int companyId, DateTime asOf)
    {
        var start = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId });
        var jan1 = new DateTime(asOf.Year, 1, 1);
        return start > jan1 && start <= asOf ? start : jan1;
    }

    /// <summary>
    /// Gửi một thư nhắc (bấm tay: không xét số ngày nhắc lại), mặc định kèm biên bản đối chiếu PDF của TK <paramref name="account"/>.
    /// Ghi debt_reminders cả khi lỗi.
    /// </summary>
    public static async Task<Message> SendOneAsync(IDbConnection conn, int companyId, int partnerId, string? to, int? userId, DateTime asOf,
        bool attach = true, string account = Account, CancellationToken ct = default)
    {
        var prepay = IsPrepay(account);
        var m = await BuildForAsync(conn, companyId, partnerId, asOf, account);
        var addr = string.IsNullOrWhiteSpace(to) ? m.To : to.Trim();
        if (!MailEndpoints.IsEmail(addr)) throw new ErpException("Đối tượng chưa có email hợp lệ — ghi email ở danh mục đối tượng hoặc nhập địa chỉ nhận.");
        if (m.Invoices == 0)
            throw new ErpException(prepay ? "Nhà cung cấp không có khoản trả trước nào quá hạn giao hàng / xuất hoá đơn." : "Đối tượng không có khoản nào quá hạn.");
        var s = await Mailer.LoadAsync(conn, companyId);
        Mailer.EnsureReady(s);
        try
        {
            List<MailAttachment>? files = null;
            if (attach)
            {
                var d = await DebtSettlementEndpoints.ConfirmationAsync(conn, companyId, account, partnerId, await ConfirmFromAsync(conn, companyId, asOf), asOf);
                files = [new(DebtSettlementEndpoints.ConfirmationFileName(d), VoucherPrint.DebtConfirmation(d), Pdf.ContentType)];
            }
            await Mailer.SendAsync(conn, companyId, s!, prepay ? "prepay-reminder" : "debt-reminder", addr!, m.Subject, m.Html, ct, files);
            await LogAsync(conn, companyId, partnerId, account, addr!, m, "sent", null, userId);
        }
        catch (ErpException ex)
        {
            await LogAsync(conn, companyId, partnerId, account, addr!, m, "failed", ex.Message, userId);
            throw;
        }
        return m with { To = addr };
    }

    private static Task LogAsync(IDbConnection conn, int companyId, int partnerId, string account, string to, Message m, string status, string? error, int? userId)
        => conn.ExecuteAsync("""
            insert into debt_reminders(company_id, partner_id, account, to_address, overdue_amount, invoices, status, error, sent_by)
            values (@companyId, @partnerId, @account, @to, @Overdue, @Invoices, @status, @error, @userId)
            """, new { companyId, partnerId, account, to, m.Overdue, m.Invoices, status, error, userId });

    /// <summary>
    /// Nhắc tự động một TK của một đơn vị: đối tượng có khoản quá hạn (331: khoản trả trước quá hạn giao hàng), có email, chưa nhắc (cùng nhóm TK)
    /// trong <paramref name="days"/> ngày. Trả số thư đã gửi.
    /// </summary>
    internal static async Task<int> RunAccountAsync(IDbConnection conn, int companyId, string account, int days, DateTime today, ILogger log, CancellationToken ct)
    {
        var prepay = IsPrepay(account);
        var report = await DebtEndpoints.AgingAsync(conn, companyId, account, today, null);
        var recent = (await conn.QueryAsync<int>("""
            select distinct partner_id from debt_reminders
            where company_id = @companyId and account like @account || '%' and status = 'sent' and sent_at > now() - make_interval(days => @days)
            """, new { companyId, days, account })).ToHashSet();
        var sent = 0;
        foreach (var p in report.Partners.Where(p => (prepay ? p.PrepaidOverdue.Count > 0 : p.Docs.Any(d => d.DaysOverdue > 0))
                                                     && MailEndpoints.IsEmail(p.Email) && !recent.Contains(p.PartnerId)))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await SendOneAsync(conn, companyId, p.PartnerId, null, null, today, true, account, ct);
                sent++;
            }
            catch (ErpException ex)
            {
                log.LogWarning("Nhắc nợ TK {Account} đơn vị {Company} đối tượng {Partner} lỗi: {Error}", account, companyId, p.PartnerCode, ex.Message);
            }
        }
        return sent;
    }

    /// <summary>Lượt nhắc tự động; trả số thư đã gửi.</summary>
    public async Task<int> RunAsync(int? onlyCompany, CancellationToken ct = default)
    {
        await using var conn = await db.OpenAsync();
        if (!await conn.ExecuteScalarAsync<bool>("select pg_try_advisory_lock(hashtext('debt-reminders'))")) return 0;
        try
        {
            var companies = (await conn.QueryAsync<(int Id, bool Debt, bool Other, int Days, bool Prepay, int PrepayDays)>("""
                select company_id, remind_debt, remind_other, remind_debt_days, remind_prepay, remind_prepay_days from mail_settings
                where enabled and (remind_debt or remind_other or remind_prepay) and (@onlyCompany::int is null or company_id = @onlyCompany)
                """, new { onlyCompany })).ToList();
            var sent = 0;
            var today = DateTime.Today;
            foreach (var c in companies)
            {
                // Phải thu khách hàng (bật nhắc nợ); phải thu nội bộ / khác (bật nhắc phải thu khác) — cùng số ngày nhắc lại.
                foreach (var acc in (c.Debt ? [Account] : Array.Empty<string>()).Concat(c.Other ? OtherAccounts : []))
                    sent += await RunAccountAsync(conn, c.Id, acc, c.Days, today, log, ct);
                // Nhà cung cấp chưa giao hàng / xuất hoá đơn cho khoản đã trả trước quá hạn.
                if (c.Prepay) sent += await RunAccountAsync(conn, c.Id, PrepayAccount, c.PrepayDays, today, log, ct);
            }
            // Nhắc nhân viên hoàn ứng tạm ứng quá hạn (đơn vị bật "tự nhắc hoàn ứng").
            sent += await AdvanceReminders.RunAsync(conn, onlyCompany, today, log, ct);
            return sent;
        }
        finally
        {
            await conn.ExecuteAsync("select pg_advisory_unlock(hashtext('debt-reminders'))");
        }
    }
}

/// <summary>Chạy nhắc nợ định kỳ (mặc định 6 giờ một lần; tắt cùng Reminders:Enabled=false).</summary>
public sealed class DebtReminderWorker(DebtReminderService svc, IConfiguration cfg, ILogger<DebtReminderWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.Equals(cfg["Reminders:Enabled"], "false", StringComparison.OrdinalIgnoreCase)) return;
        var minutes = int.TryParse(cfg["DebtReminders:IntervalMinutes"], out var m) && m > 0 ? m : 360;
        try { await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken); } catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var n = await svc.RunAsync(null, stoppingToken);
                if (n > 0) log.LogInformation("Đã gửi {Count} thư nhắc nợ quá hạn.", n);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Nhắc nợ quá hạn lỗi.");
            }
            try { await Task.Delay(TimeSpan.FromMinutes(minutes), stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }
}
