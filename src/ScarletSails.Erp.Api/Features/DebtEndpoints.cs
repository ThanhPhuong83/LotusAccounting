using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record OpeningInvoiceInput(int? Id, string Account, int PartnerId, string InvoiceNo, DateTime InvoiceDate, DateTime? DueDate,
    decimal Amount, string? Note);

/// <summary>
/// Công nợ theo hoá đơn: công nợ đầu kỳ chi tiết từng hoá đơn (hạn thanh toán) và báo cáo tuổi nợ / quá hạn.
/// Số thanh toán trừ vào hoá đơn có hạn sớm nhất trước (DebtAging).
/// </summary>
public static class DebtEndpoints
{
    /// <summary>
    /// Hoá đơn đầu kỳ đã được đối trừ đích danh với chứng từ thu / trả tiền: không xoá, không đổi TK / đối tượng, không giảm số còn nợ dưới số đã đối trừ
    /// (xoá sẽ mất luôn dòng đối trừ — debt_settlements on delete cascade). account / partnerId null = xoá; amount = số mới.
    /// </summary>
    internal static async Task EnsureSettledKeptAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction tx, int companyId, int id,
        string? account, int? partnerId, decimal amount)
    {
        var cur = await conn.QuerySingleOrDefaultAsync<(string Account, int PartnerId, string InvoiceNo)?>(
            "select account, partner_id, invoice_no from opening_invoices where id = @id and company_id = @companyId", new { id, companyId }, tx);
        if (cur is not { } c) return;
        var settled = (await conn.QueryAsync<(string No, decimal Amount)>("""
            select v.voucher_no, sum(s.amount) from debt_settlements s join vouchers v on v.id = s.payment_voucher_id
            where s.opening_invoice_id = @id group by v.voucher_no order by v.voucher_no
            """, new { id }, tx)).ToList();
        if (settled.Count == 0) return;
        var total = settled.Sum(x => x.Amount);
        var list = string.Join(", ", settled.Take(5).Select(x => x.No)) + (settled.Count > 5 ? "…" : "");
        var hint = $"Hoá đơn đầu kỳ {c.InvoiceNo} đã đối trừ {DebtSettlementEndpoints.Vnd(total)} với {list}";
        if (account is null)
            throw new ErpException($"{hint} — bỏ đối trừ ở màn Đối trừ chứng từ trước khi xoá.");
        if (account != c.Account || partnerId != c.PartnerId)
            throw new ErpException($"{hint} — không đổi tài khoản / đối tượng; bỏ đối trừ trước nếu cần đổi.");
        if (amount < total)
            throw new ErpException($"{hint} — số còn nợ không được nhỏ hơn số đã đối trừ.");
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("").RequireAuthorization().CompanyScope();

        g.MapGet("/opening-invoices", async (HttpContext ctx, Db db, string? account) =>
        {
            var companyId = ctx.CompanyId();
            var prefix = (account ?? "").Trim() + "%";
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync("""
                select oi.id, oi.account, oi.partner_id, p.code as partner_code, p.name as partner_name, oi.invoice_no, oi.invoice_date,
                       oi.due_date, coalesce(oi.due_date, oi.invoice_date + coalesce(p.payment_terms_days, 0)) as effective_due,
                       oi.amount, oi.note
                from opening_invoices oi join partners p on p.id = oi.partner_id
                where oi.company_id = @companyId and oi.account like @prefix
                order by oi.account, p.code, oi.invoice_date, oi.invoice_no
                """, new { companyId, prefix });
            // Đối chiếu: tổng hoá đơn của TK × đối tượng với số dư đầu kỳ (phần chưa chi tiết hết vẫn được tính tuổi nợ từ ngày bắt đầu).
            var check = await conn.QueryAsync("""
                with i as (select account, partner_id, sum(amount) as inv from opening_invoices
                           where company_id = @companyId and account like @prefix group by 1, 2),
                     b as (select account, partner_id, sum(case when account like '3%' then credit - debit else debit - credit end) as bal
                           from opening_balances where company_id = @companyId and account like @prefix and partner_id is not null
                           group by 1, 2)
                select i.account, i.partner_id, p.code as partner_code, p.name as partner_name, i.inv as invoices, coalesce(b.bal, 0) as balance
                from i left join b on b.account = i.account and b.partner_id = i.partner_id
                join partners p on p.id = i.partner_id
                where i.inv <> coalesce(b.bal, 0)
                order by 1, p.code
                """, new { companyId, prefix });
            return Results.Ok(new { rows, check });
        }).RequirePerm(Perm.CatView);

        g.MapPost("/opening-invoices", async (HttpContext ctx, Db db, OpeningInvoiceInput input) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var v = await Validate(conn, tx, companyId, input.Account, input.PartnerId, input.InvoiceNo, input.InvoiceDate, input.DueDate, input.Amount);
            if (await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from opening_invoices where company_id = @companyId and account = @Account and partner_id = @PartnerId
                                  and invoice_no = @InvoiceNo and id <> coalesce(@Id, 0))
                    """, new { companyId, v.Account, input.PartnerId, v.InvoiceNo, input.Id }, tx))
                throw new ErpException($"Đã có hoá đơn {v.InvoiceNo} của đối tượng này trên TK {v.Account}.");
            var note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
            if (note is { Length: > 250 }) throw new ErpException("Ghi chú tối đa 250 ký tự.");
            if (input.Id is int editId)
                await EnsureSettledKeptAsync(conn, tx, companyId, editId, v.Account, input.PartnerId, input.Amount);
            var args = new { companyId, input.Id, v.Account, input.PartnerId, v.InvoiceNo, invoiceDate = input.InvoiceDate.Date, dueDate = input.DueDate?.Date, input.Amount, note };
            var id = input.Id is int existing
                ? await conn.ExecuteScalarAsync<int?>("""
                    update opening_invoices set account = @Account, partner_id = @PartnerId, invoice_no = @InvoiceNo, invoice_date = @invoiceDate,
                        due_date = @dueDate, amount = @Amount, note = @note
                    where id = @Id and company_id = @companyId returning id
                    """, args, tx) ?? throw new ErpException("Không tìm thấy hoá đơn đầu kỳ.", 404)
                : await conn.ExecuteScalarAsync<int>("""
                    insert into opening_invoices(company_id, account, partner_id, invoice_no, invoice_date, due_date, amount, note)
                    values (@companyId, @Account, @PartnerId, @InvoiceNo, @invoiceDate, @dueDate, @Amount, @note) returning id
                    """, args, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), input.Id is null ? "create" : "update", "opening_invoices", id,
                $"{v.Account} / {v.InvoiceNo} / {input.Amount:0}");
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.CatEdit);

        g.MapDelete("/opening-invoices/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await EnsureSettledKeptAsync(conn, tx, companyId, id, null, null, 0);
            var no = await conn.ExecuteScalarAsync<string?>("delete from opening_invoices where id = @id and company_id = @companyId returning invoice_no",
                new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy hoá đơn đầu kỳ.", 404);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "opening_invoices", id, no);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        // Tuổi nợ tại một ngày: còn nợ theo cột trong hạn / quá hạn 1–30 … trên 180 ngày; detail = kèm từng chứng từ còn nợ.
        g.MapGet("/reports/debt-aging", async (HttpContext ctx, Db db, string account, DateTime? date, int? partnerId, bool? detail, int? groupId) =>
        {
            if (string.IsNullOrWhiteSpace(account)) throw new ErpException("Chưa chọn tài khoản công nợ.");
            await using var conn = await db.OpenAsync();
            var report = await AgingAsync(conn, ctx.CompanyId(), account.Trim(), (date ?? DateTime.Today).Date, partnerId);
            var groups = (await conn.QueryAsync<(int Id, int? GroupId, string? GroupName)>(
                "select p.id, p.group_id, g.name from partners p left join partner_groups g on g.id = p.group_id where p.company_id = @companyId",
                new { companyId = ctx.CompanyId() })).ToDictionary(x => x.Id);
            return Results.Ok(new
            {
                report.AsOf, report.Account,
                rows = report.Partners.Where(p => (p.Docs.Count > 0 || p.Advance != 0) && (groupId is null || groups.GetValueOrDefault(p.PartnerId).GroupId == groupId))
                    .Select(p => new
                {
                    p.PartnerId, p.PartnerCode, p.PartnerName, group_name = groups.GetValueOrDefault(p.PartnerId).GroupName, p.Balance, p.Advance, not_due = p.ByBucket[0], d1_30 = p.ByBucket[1], d31_60 = p.ByBucket[2],
                    d61_90 = p.ByBucket[3], d91_180 = p.ByBucket[4], over_180 = p.ByBucket[5], overdue = p.ByBucket.Skip(1).Sum(), p.MaxDaysOverdue, p.OldestDue,
                }),
                docs = detail == true || partnerId is not null
                    ? report.Partners.SelectMany(p => p.Docs.Select(d => new
                    {
                        p.PartnerId, p.PartnerCode, p.PartnerName, d.Kind, d.VoucherId, d.VoucherType, d.DocNo, d.InvoiceNo, d.DocDate, d.DueDate,
                        d.Amount, d.Paid, d.Settled, d.AutoPaid, d.Remaining, d.DaysOverdue, bucket = DebtAging.Bucket(d.DaysOverdue),
                    }))
                    : null,
                // Chi tiết số trả trước / nhận trước (dư ngược chiều): chứng từ trả tiền, hạn giao hàng / xuất hoá đơn.
                prepaid = detail == true || partnerId is not null
                    ? report.Partners.SelectMany(p => (p.Prepaid ?? []).Select(d => new
                    {
                        p.PartnerId, p.PartnerCode, p.PartnerName, d.Kind, d.VoucherId, d.VoucherType, d.DocNo, d.DocDate, d.DueDate, d.DueSet, d.Amount, d.DaysOverdue,
                    }))
                    : null,
                prepay_days = (await SystemExtraEndpoints.SettingsAsync(conn, ctx.CompanyId())).PrepayDaysFor(account),
            });
        }).RequirePerm(Perm.ReportView);
    }

    public sealed record AgingPartner(int PartnerId, string PartnerCode, string PartnerName, string? Email, decimal Balance, decimal Advance, decimal[] ByBucket,
        int MaxDaysOverdue, DateTime? OldestDue, List<DebtOpenDoc> Docs, List<DebtOpenDoc> AllDocs, List<DebtPrepaid>? Prepaid = null)
    {
        /// <summary>Khoản trả trước / nhận trước đã quá hạn giao hàng / xuất hoá đơn.</summary>
        public List<DebtPrepaid> PrepaidOverdue => (Prepaid ?? []).Where(d => d.DaysOverdue > 0).ToList();
    }

    public sealed record AgingReport(DateTime AsOf, string Account, List<AgingPartner> Partners);

    private sealed record LedgerDoc(int PartnerId, long VoucherId, string VoucherType, string VoucherNo, DateTime VoucherDate, string? InvoiceNo,
        DateTime? DueDate, decimal Net);

    private sealed record OpenInv(int Id, int PartnerId, string InvoiceNo, DateTime InvoiceDate, DateTime? DueDate, decimal Amount);

    private sealed record SettleRow(long Id, int PartnerId, long PaymentVoucherId, long? InvoiceVoucherId, int? OpeningInvoiceId, decimal Amount);

    /// <summary>
    /// Tính tuổi nợ: hoá đơn đầu kỳ + phần số dư đầu kỳ chưa chi tiết + chứng từ ghi tăng. Số đã đối trừ đích danh (debt_settlements,
    /// chứng từ thanh toán đã ghi sổ đến ngày) trừ đúng hoá đơn — không vượt số giảm của chứng từ thanh toán / số của hoá đơn;
    /// phần ghi giảm còn lại trừ theo hạn sớm nhất.
    /// </summary>
    /// <param name="excludeVoucherId">Bỏ một chứng từ khỏi số liệu (kiểm hạn mức nợ: hoá đơn đang ghi sổ không tự tính là nợ quá hạn của khách).</param>
    public static async Task<AgingReport> AgingAsync(IDbConnection conn, int companyId, string account, DateTime asOf, int? partnerId,
        long? excludeVoucherId = null)
    {
        var prefix = account + "%";
        var credit = DebtAging.IncreasesOnCredit(account);
        var start = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId });
        var partners = (await conn.QueryAsync<(int Id, string Code, string Name, int? Terms, string? Email)>(
                "select id, code, name, payment_terms_days, nullif(trim(email), '') from partners where company_id = @companyId and (@partnerId::int is null or id = @partnerId)",
                new { companyId, partnerId }))
            .ToDictionary(p => p.Id);
        // Tạm ứng (141): hạn hoàn ứng mặc định theo tuỳ chọn đơn vị, không theo số ngày được nợ của đối tượng.
        var advanceDays = await AdvanceEndpoints.TermsOverrideAsync(conn, companyId, account);
        int? prepayDays = null;   // hạn giao hàng / hoá đơn của số trả trước — chỉ đọc khi có số dư ngược chiều
        var ledger = (await conn.QueryAsync<LedgerDoc>("""
            select l.partner_id as "PartnerId", v.id as "VoucherId", v.voucher_type as "VoucherType", v.voucher_no as "VoucherNo",
                   v.voucher_date::timestamp as "VoucherDate", nullif(v.invoice_no, '') as "InvoiceNo", v.due_date::timestamp as "DueDate",
                   sum(case when @credit then l.credit - l.debit else l.debit - l.credit end) as "Net"
            -- Dòng cộng công nợ vào chứng từ khác (thuế của lần nhận hoá đơn → hoá đơn mua gốc, 118).
            from ledger_entries l left join voucher_lines dl on dl.id = l.line_id
            join vouchers v on v.id = coalesce(dl.debt_voucher_id, l.voucher_id)
            where l.company_id = @companyId and l.account like @prefix and l.posting_date <= @asOf::date and l.partner_id is not null
              and (@partnerId::int is null or l.partner_id = @partnerId) and (@excludeVoucherId::bigint is null or v.id <> @excludeVoucherId)
            group by 1, 2, 3, 4, 5, 6, 7
            """, new { companyId, prefix, asOf, credit, partnerId, excludeVoucherId })).ToList();
        var openings = (await conn.QueryAsync<(int PartnerId, decimal Net)>("""
            select partner_id, sum(case when @credit then credit - debit else debit - credit end)
            from opening_balances where company_id = @companyId and account like @prefix and partner_id is not null
              and (@partnerId::int is null or partner_id = @partnerId)
            group by 1
            """, new { companyId, prefix, credit, partnerId })).ToDictionary(x => x.PartnerId, x => x.Net);
        var invoices = (await conn.QueryAsync<OpenInv>("""
            select id as "Id", partner_id as "PartnerId", invoice_no as "InvoiceNo", invoice_date::timestamp as "InvoiceDate",
                   due_date::timestamp as "DueDate", amount as "Amount"
            from opening_invoices where company_id = @companyId and account like @prefix and (@partnerId::int is null or partner_id = @partnerId)
            """, new { companyId, prefix, partnerId })).ToLookup(x => x.PartnerId);
        var settles = (await conn.QueryAsync<SettleRow>("""
            select id as "Id", partner_id as "PartnerId", payment_voucher_id as "PaymentVoucherId", invoice_voucher_id as "InvoiceVoucherId",
                   opening_invoice_id as "OpeningInvoiceId", amount as "Amount"
            from debt_settlements where company_id = @companyId and account like @prefix and (@partnerId::int is null or partner_id = @partnerId)
            order by id
            """, new { companyId, prefix, partnerId })).ToLookup(x => x.PartnerId);

        var result = new List<AgingPartner>();
        // Nhóm sẵn theo đối tượng (trước đây lọc cả sổ cho từng đối tượng: 1.000 khách × ~150 nghìn chứng từ — docs/KIEM_THU_TAI.md).
        var byPartner = ledger.ToLookup(l => l.PartnerId);
        var ids = ledger.Select(l => l.PartnerId).Concat(openings.Keys).Concat(invoices.Select(i => i.Key)).Distinct();
        foreach (var pid in ids)
        {
            if (!partners.TryGetValue(pid, out var p)) continue;
            var mine = byPartner[pid].ToList();
            // Số giảm còn đối trừ được của từng chứng từ thanh toán; số tăng của từng hoá đơn (khoá "v{id}" / "o{id}").
            var payLeft = mine.Where(l => l.Net < 0).ToDictionary(l => l.VoucherId, l => -l.Net);
            var docLeft = mine.Where(l => l.Net > 0).ToDictionary(l => $"v{l.VoucherId}", l => l.Net);
            var inv = invoices[pid].ToList();
            foreach (var i in inv) docLeft[$"o{i.Id}"] = i.Amount;
            var settled = new Dictionary<string, decimal>();
            foreach (var s in settles[pid])
            {
                var key = s.InvoiceVoucherId is long iv ? $"v{iv}" : $"o{s.OpeningInvoiceId}";
                if (!payLeft.TryGetValue(s.PaymentVoucherId, out var pl) || !docLeft.TryGetValue(key, out var dl)) continue;
                var a = Math.Min(s.Amount, Math.Min(pl, dl));
                if (a <= 0) continue;
                payLeft[s.PaymentVoucherId] = pl - a;
                docLeft[key] = dl - a;
                settled[key] = settled.GetValueOrDefault(key) + a;
            }

            var docs = new List<DebtDoc>();
            decimal decrease = 0;
            foreach (var i in inv)
                docs.Add(new("opening-invoice", null, null, i.InvoiceNo, i.InvoiceNo, i.InvoiceDate, DebtAging.DueOf(i.InvoiceDate, i.DueDate, advanceDays ?? p.Terms), i.Amount,
                    settled.GetValueOrDefault($"o{i.Id}"), i.Id));
            var rest = openings.GetValueOrDefault(pid) - inv.Sum(i => i.Amount);
            if (rest > 0) docs.Add(new("opening-rest", null, null, "Số dư đầu kỳ chưa chi tiết", null, start, start, rest));
            else decrease -= rest;
            foreach (var l in mine.Where(l => l.Net > 0))
                docs.Add(new("voucher", l.VoucherId, l.VoucherType, l.VoucherNo, l.InvoiceNo, l.VoucherDate, DebtAging.DueOf(l.VoucherDate, l.DueDate, advanceDays ?? p.Terms),
                    l.Net, settled.GetValueOrDefault($"v{l.VoucherId}")));
            decrease += payLeft.Values.Sum();   // phần ghi giảm chưa đối trừ đích danh
            var (all, advance) = DebtAging.AllocateAll(docs, decrease, asOf);
            var open = all.Where(d => d.Remaining > 0).ToList();
            if (all.Count == 0 && advance == 0) continue;
            List<DebtPrepaid> prepaid = [];
            if (advance > 0)
            {
                prepayDays ??= (await SystemExtraEndpoints.SettingsAsync(conn, companyId)).PrepayDaysFor(account);
                prepaid = DebtAging.Prepaid(mine.Where(l => l.Net < 0)
                        .Select(l => new DebtPayment(l.VoucherId, l.VoucherType, l.VoucherNo, l.VoucherDate, l.DueDate, payLeft.GetValueOrDefault(l.VoucherId))),
                    advance, start, prepayDays.Value, asOf);
            }
            var by = new decimal[DebtAging.Buckets.Length + 2];
            foreach (var d in open) by[DebtAging.Bucket(d.DaysOverdue)] += d.Remaining;
            result.Add(new(pid, p.Code, p.Name, p.Email, open.Sum(d => d.Remaining) - advance, advance, by,
                open.Count == 0 ? 0 : open.Max(d => d.DaysOverdue), open.Count == 0 ? null : open.Min(d => d.DueDate), open, all, prepaid));
        }
        return new(asOf, account, result.OrderByDescending(r => r.ByBucket.Skip(1).Sum()).ThenBy(r => r.PartnerCode, StringComparer.Ordinal).ToList());
    }

    public sealed record ValidInvoice(string Account, string InvoiceNo);

    private sealed record AccInfo(bool Detail, bool TrackPartner);

    /// <summary>Kiểm một hoá đơn công nợ đầu kỳ (dùng chung cho form và nhập Excel).</summary>
    public static async Task<ValidInvoice> Validate(IDbConnection conn, IDbTransaction tx, int companyId, string? account, int partnerId, string? invoiceNo,
        DateTime invoiceDate, DateTime? dueDate, decimal amount)
    {
        var acc = (account ?? "").Trim();
        var no = (invoiceNo ?? "").Trim();
        if (acc.Length == 0) throw new ErpException("Thiếu tài khoản công nợ.");
        var a = await conn.QueryFirstOrDefaultAsync<AccInfo>("""
            select not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code) as "Detail",
                   a.track_partner as "TrackPartner"
            from accounts a where a.company_id = @companyId and a.code = @acc
            """, new { companyId, acc }, tx) ?? throw new ErpException($"Tài khoản {acc} không có trong hệ thống tài khoản.");
        if (!a.Detail) throw new ErpException($"TK {acc} có TK chi tiết — chọn TK chi tiết.");
        if (!a.TrackPartner) throw new ErpException($"TK {acc} không theo dõi theo đối tượng — chỉ TK công nợ (131, 331, 141…).");
        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where id = @partnerId and company_id = @companyId)", new { partnerId, companyId }, tx))
            throw new ErpException("Đối tượng không thuộc đơn vị đang làm việc.");
        if (no.Length == 0) throw new ErpException("Thiếu số hoá đơn / chứng từ.");
        if (no.Length > 40) throw new ErpException("Số hoá đơn tối đa 40 ký tự.");
        var start = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId }, tx);
        if (invoiceDate.Date > start.Date) throw new ErpException($"Hoá đơn đầu kỳ phải có ngày trước ngày bắt đầu dùng phần mềm ({start:dd'/'MM'/'yyyy}).");
        if (invoiceDate.Year < 1990) throw new ErpException("Ngày hoá đơn không hợp lệ.");
        if (dueDate is DateTime d && d.Date < invoiceDate.Date) throw new ErpException("Hạn thanh toán không được trước ngày hoá đơn.");
        if (amount <= 0) throw new ErpException("Số còn nợ phải lớn hơn 0.");
        if (decimal.Round(amount, 0) != amount) throw new ErpException("Số tiền VND không có số lẻ.");
        return new(acc, no);
    }
}
