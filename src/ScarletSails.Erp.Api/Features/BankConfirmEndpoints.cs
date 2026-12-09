using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="Confirmed">Số ngân hàng xác nhận: VND = số tiền; ngoại tệ = nguyên tệ; vàng = khối lượng theo đơn vị của loại vàng.</param>
public sealed record BankConfirmInput(DateTime ConfirmDate, int BankAccountId, decimal Confirmed, decimal? Rate, string? Reference, string? Reason, string? Conclusion);
public sealed record BankConfirmSettleInput(bool Post);

/// <summary>
/// Xác nhận số dư tiền gửi ngân hàng (VNĐ, ngoại tệ TK 1122, vàng gửi ngân hàng TK 1123): số dư sổ tại ngày (tự lấy) so với số ngân hàng xác nhận
/// (thư xác nhận / sao kê), in bảng đối chiếu, lập giấy báo nợ / báo có đưa chênh lệch chưa rõ nguyên nhân vào 1388 / 3388 (ghi theo số ngân hàng).
/// </summary>
public static class BankConfirmEndpoints
{
    /// <summary>Tài khoản ngân hàng được xác nhận + loại tiền (VND / ngoại tệ / loại vàng có đơn vị tính).</summary>
    private sealed record BankInfo(int Id, string Code, string AccountNo, string BankName, string Gl, string Currency, int Decimals, string CurrencyName, string Kind,
        string? Unit, int SharedWith)
    {
        public bool Foreign => Currency != "VND";
        public bool Gold => Kind == "gold";
        public string Label => $"{Code} · {AccountNo} · {BankName}";
    }

    private sealed record Row(int Id, string ConfirmNo, DateTime ConfirmDate, int BankAccountId, string Account, string Currency, decimal BookFc, decimal BookBalance,
        decimal ConfirmedFc, decimal ConfirmedAmount, decimal? Rate, string? Reference, string? Reason, string? Conclusion, long? VoucherId);

    private sealed record Amounts(decimal BookFc, decimal BookVnd, decimal ConfirmedFc, decimal ConfirmedVnd, decimal? Rate);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/bank-confirmations").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db, int? year) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select c.id, c.confirm_no, c.confirm_date::timestamp as confirm_date, c.bank_account_id, b.code as bank_code, b.account_no, b.bank_name,
                       c.account, trim(c.currency) as currency, cur.decimals, case when cur.kind = 'gold' then cur.unit end as unit,
                       c.book_balance, c.confirmed_amount, c.book_balance - c.confirmed_amount as difference,
                       c.book_fc, c.confirmed_fc, c.book_fc - c.confirmed_fc as difference_fc, c.reference,
                       c.voucher_id, v.voucher_no, v.voucher_type
                from bank_confirmations c
                join bank_accounts b on b.id = c.bank_account_id
                join currencies cur on cur.code = c.currency
                left join vouchers v on v.id = c.voucher_id
                where c.company_id = @companyId and (@year::int is null or extract(year from c.confirm_date) = @year)
                order by c.confirm_date desc, c.id desc
                """, new { companyId, year }));
        }).RequirePerm(Perm.VoucherView);

        // Số dư sổ của tài khoản ngân hàng đến hết ngày + nhắc chứng từ chưa ghi sổ, TK dùng chung, tỷ giá ghi sổ / danh mục.
        g.MapGet("/book", async (HttpContext ctx, Db db, int bankAccountId, DateTime date) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var b = await LoadBank(conn, null, companyId, bankAccountId);
            var (fc, vnd) = await Current(conn, null, companyId, b, date);
            return Results.Ok(new
            {
                bank = Bank(b), balance = vnd, balance_fc = fc,
                book_rate = b.Foreign ? CashCount.BookRate(fc, vnd) : null,
                day_rate = b.Foreign ? await CashCountEndpoints.DayRate(conn, null, b.Currency, date) : null,
                drafts = await Drafts(conn, companyId, b, date, null),
            });
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var r = await Load(conn, null, companyId, id);
            var b = await LoadBank(conn, null, companyId, r.BankAccountId, r.Account, r.Currency);
            var current = await Current(conn, null, companyId, b, r.ConfirmDate);
            var voucher = r.VoucherId is long vid
                ? await conn.QuerySingleOrDefaultAsync<(string No, string Type, string Status)?>("select voucher_no, voucher_type, status from vouchers where id = @vid", new { vid })
                : null;
            return Results.Ok(new
            {
                id = r.Id, confirm_no = r.ConfirmNo, confirm_date = r.ConfirmDate, bank = Bank(b), reference = r.Reference, reason = r.Reason, conclusion = r.Conclusion,
                book_fc = r.BookFc, book_balance = r.BookBalance, confirmed_fc = r.ConfirmedFc, confirmed_amount = r.ConfirmedAmount,
                difference_fc = r.BookFc - r.ConfirmedFc, difference = r.BookBalance - r.ConfirmedAmount, rate = r.Rate,
                book_rate = b.Foreign ? CashCount.BookRate(r.BookFc, r.BookBalance) : null,
                day_rate = b.Foreign ? await CashCountEndpoints.DayRate(conn, null, b.Currency, r.ConfirmDate) : null,
                voucher_id = r.VoucherId, voucher_no = voucher?.No, voucher_type = voucher?.Type, voucher_status = voucher?.Status,
                // Đã lập chứng từ xử lý thì chính chứng từ đó làm đổi sổ — không coi là cũ, không đếm là nháp.
                current_book = current.Vnd, current_book_fc = current.Fc,
                stale = r.VoucherId is null && (current.Vnd != r.BookBalance || current.Fc != r.BookFc),
                drafts = await Drafts(conn, companyId, b, r.ConfirmDate, r.VoucherId),
            });
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}/pdf", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var r = await Load(conn, null, companyId, id);
            var b = await LoadBank(conn, null, companyId, r.BankAccountId, r.Account, r.Currency);
            var company = await conn.QuerySingleAsync<PrintCompany>("""
                select name as "Name", address as "Address", tax_code as "TaxCode", director as "Director", chief_accountant as "ChiefAccountant",
                       cashier as "Cashier" from companies where id = @companyId
                """, new { companyId });
            var maker = await conn.ExecuteScalarAsync<string?>("select u.full_name from bank_confirmations c join users u on u.id = c.created_by where c.id = @id", new { id });
            var vno = r.VoucherId is long vid ? await conn.ExecuteScalarAsync<string?>("select voucher_no from vouchers where id = @vid", new { vid }) : null;
            var pdf = VoucherPrint.BankConfirmSheet(new BankConfirmDoc(company, r.ConfirmNo, r.ConfirmDate, b.Label, r.Account, b.Currency, b.CurrencyName, b.Decimals,
                b.Gold ? b.Unit ?? "" : null, r.BookFc, r.BookBalance, r.ConfirmedFc, r.ConfirmedAmount, r.Rate, r.Reference, r.Reason, r.Conclusion, vno, maker));
            return Results.File(pdf, Pdf.ContentType, $"Xac_nhan_so_du_{r.ConfirmNo}.pdf");
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, BankConfirmInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('bank-confirm:' || @companyId))", new { companyId }, tx);
            var b = await LoadBank(conn, tx, companyId, i.BankAccountId, activeOnly: true);
            var a = await Compute(conn, tx, companyId, b, i);
            var prefix = "XNS" + i.ConfirmDate.ToString("yyMM");
            var last = await conn.ExecuteScalarAsync<int?>("""
                select max(substring(confirm_no from length(@prefix) + 1)::int) from bank_confirmations
                where company_id = @companyId and confirm_no like @prefix || '%' and substring(confirm_no from length(@prefix) + 1) ~ '^[0-9]+$'
                """, new { companyId, prefix }, tx) ?? 0;
            var no = $"{prefix}{last + 1:000}";
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into bank_confirmations(company_id, confirm_no, confirm_date, bank_account_id, account, currency, book_fc, book_balance, confirmed_fc,
                                               confirmed_amount, rate, reference, reason, conclusion, created_by)
                values (@companyId, @no, @date::date, @bankId, @gl, @currency, @BookFc, @BookVnd, @ConfirmedFc, @ConfirmedVnd, @Rate, @reference, @reason, @conclusion, @uid)
                returning id
                """, new
            {
                companyId, no, date = i.ConfirmDate.Date, bankId = b.Id, gl = b.Gl, currency = b.Currency, a.BookFc, a.BookVnd, a.ConfirmedFc, a.ConfirmedVnd, a.Rate,
                reference = Clean(i.Reference), reason = Clean(i.Reason), conclusion = Clean(i.Conclusion), uid = ctx.UserId(),
            }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "bank-confirmation", id, $"{no} {b.Code} ({b.Currency})");
            await tx.CommitAsync();
            return Results.Ok(new { id, confirm_no = no, book_balance = a.BookVnd, book_fc = a.BookFc, rate = a.Rate });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, BankConfirmInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await Load(conn, tx, companyId, id, forUpdate: true);
            if (r.VoucherId is not null) throw new ErpException("Đã lập chứng từ xử lý chênh lệch — xoá chứng từ đó trước khi sửa.");
            var b = await LoadBank(conn, tx, companyId, i.BankAccountId, activeOnly: i.BankAccountId != r.BankAccountId);
            var a = await Compute(conn, tx, companyId, b, i);
            await conn.ExecuteAsync("""
                update bank_confirmations set confirm_date = @date::date, bank_account_id = @bankId, account = @gl, currency = @currency, book_fc = @BookFc,
                    book_balance = @BookVnd, confirmed_fc = @ConfirmedFc, confirmed_amount = @ConfirmedVnd, rate = @Rate, reference = @reference,
                    reason = @reason, conclusion = @conclusion
                where id = @id
                """, new
            {
                id, date = i.ConfirmDate.Date, bankId = b.Id, gl = b.Gl, currency = b.Currency, a.BookFc, a.BookVnd, a.ConfirmedFc, a.ConfirmedVnd, a.Rate,
                reference = Clean(i.Reference), reason = Clean(i.Reason), conclusion = Clean(i.Conclusion),
            }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "bank-confirmation", id, r.ConfirmNo);
            await tx.CommitAsync();
            return Results.Ok(new { id, book_balance = a.BookVnd, book_fc = a.BookFc, rate = a.Rate });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await Load(conn, tx, companyId, id, forUpdate: true);
            if (r.VoucherId is not null) throw new ErpException("Đã lập chứng từ xử lý chênh lệch — xoá chứng từ đó trước khi xoá.");
            await conn.ExecuteAsync("delete from bank_confirmations where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "bank-confirmation", id, r.ConfirmNo);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // Giấy báo nợ (sổ lớn hơn: Nợ 1388) / báo có (sổ nhỏ hơn: Có 3388) theo số ngân hàng; ngoại tệ / vàng ghi nguyên tệ / khối lượng.
        g.MapPost("/{id:int}/settle", async (HttpContext ctx, Db db, VoucherService vouchers, int id, BankConfirmSettleInput i) =>
        {
            var companyId = ctx.CompanyId();
            if (i.Post && !ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Bạn không có quyền ghi sổ chứng từ.", 403);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await Load(conn, tx, companyId, id, forUpdate: true);
            if (r.VoucherId is not null) throw new ErpException("Đã lập chứng từ xử lý chênh lệch cho bảng xác nhận này.");
            var b = await LoadBank(conn, tx, companyId, r.BankAccountId, r.Account, r.Currency);
            var current = await Current(conn, tx, companyId, b, r.ConfirmDate);
            if (current.Vnd != r.BookBalance || current.Fc != r.BookFc)
                throw new ErpException("Sổ tiền gửi đến ngày xác nhận đã thay đổi từ lúc lập bảng — mở bảng, bấm Lưu để cập nhật số dư rồi lập chứng từ.");
            var s = (b.Foreign
                        ? BankConfirm.Settle(r.BookFc, r.ConfirmedFc, r.Account, r.ConfirmNo, r.ConfirmDate, b.Currency, b.Gold)
                        : BankConfirm.Settle(r.BookBalance, r.ConfirmedAmount, r.Account, r.ConfirmNo, r.ConfirmDate))
                    ?? throw new ErpException("Số dư sổ khớp số ngân hàng xác nhận — không có chênh lệch cần xử lý.");
            var rate = b.Foreign ? r.Rate ?? throw new ErpException("Bảng xác nhận chưa có tỷ giá quy đổi — nhập rồi Lưu.") : 1m;
            var vid = await vouchers.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), new VoucherInput(s.VoucherType, null, r.ConfirmDate, r.ConfirmDate, null,
                b.BankName, null, null, s.Description, b.Currency, rate, b.Id, r.Account, 1, i.Post,
                [new VoucherLineInput(s.VoucherType == "BC" ? null : s.Debit, s.VoucherType == "BC" ? s.Credit : null, s.Amount, s.Description, null, null)]));
            await conn.ExecuteAsync("update bank_confirmations set voucher_id = @vid where id = @id", new { vid, id }, tx);
            var v = await conn.QuerySingleAsync<(string No, decimal Vnd)>("select voucher_no, total_amount_vnd from vouchers where id = @vid", new { vid }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "settle", "bank-confirmation", id, $"{r.ConfirmNo}: {v.No}");
            await tx.CommitAsync();
            return Results.Ok(new { voucher_id = vid, voucher_no = v.No, voucher_type = s.VoucherType, amount = s.Amount, amount_vnd = v.Vnd, currency = b.Currency });
        }).RequirePerm(Perm.VoucherEdit);
    }

    private static object Bank(BankInfo b) => new
    {
        id = b.Id, code = b.Code, account_no = b.AccountNo, bank_name = b.BankName, gl_account = b.Gl, currency = b.Currency, currency_name = b.CurrencyName,
        decimals = b.Foreign ? b.Decimals : 0, kind = b.Foreign ? b.Kind : "vnd", unit = b.Gold ? b.Unit : null, shared_with = b.SharedWith,
    };

    /// <summary>
    /// Số dư sổ, số xác nhận quy VNĐ và tỷ giá. VND: số xác nhận là VNĐ. Ngoại tệ / vàng: tỷ giá gõ tay, không có thì ghi sổ bình quân,
    /// không còn số dư thì tỷ giá / giá vàng danh mục; có chênh lệch mà không có tỷ giá → báo nhập.
    /// </summary>
    private static async Task<Amounts> Compute(IDbConnection conn, IDbTransaction tx, int companyId, BankInfo b, BankConfirmInput i)
    {
        if (BankConfirm.AmountProblem(i.Confirmed, b.Currency, b.Decimals, b.Gold ? b.Unit : null) is { } p) throw new ErpException(p);
        if (!b.Foreign) return new(0, await CashCountEndpoints.Book(conn, tx, companyId, b.Gl, i.ConfirmDate), 0, i.Confirmed, null);
        var what = b.Gold ? "Giá vàng" : "Tỷ giá";
        if (i.Rate is <= 0m) throw new ErpException($"{what} quy đổi phải lớn hơn 0.");
        if (i.Rate is decimal typed && decimal.Round(typed, 4) != typed) throw new ErpException($"{what} có tối đa 4 số lẻ.");
        var (fc, vnd) = await CashCountEndpoints.BookForeign(conn, tx, companyId, b.Gl, b.Currency, i.ConfirmDate);
        var rate = i.Rate ?? CashCount.BookRate(fc, vnd) ?? await CashCountEndpoints.DayRate(conn, tx, b.Currency, i.ConfirmDate);
        if (rate is null && fc != i.Confirmed)
            throw new ErpException($"Chưa có {(b.Gold ? "giá vàng" : "tỷ giá")} {b.Currency} để quy đổi chênh lệch — nhập ở ô quy đổi (hoặc thêm ở Tiền tệ và tỷ giá).");
        var x = CashCount.ForeignResult(fc, vnd, i.Confirmed, rate ?? 0);
        return new(fc, vnd, i.Confirmed, x.CountedVnd, rate);
    }

    /// <summary>Số dư sổ hiện tại của TK ngân hàng đến hết ngày (VND: Fc = 0; ngoại tệ / vàng: theo loại tiền của tài khoản).</summary>
    private static async Task<(decimal Fc, decimal Vnd)> Current(IDbConnection conn, IDbTransaction? tx, int companyId, BankInfo b, DateTime date)
        => b.Foreign ? await CashCountEndpoints.BookForeign(conn, tx, companyId, b.Gl, b.Currency, date)
            : (0m, await CashCountEndpoints.Book(conn, tx, companyId, b.Gl, date));

    private static async Task<int> Drafts(IDbConnection conn, int companyId, BankInfo b, DateTime date, long? exceptVoucher)
        => await conn.ExecuteScalarAsync<int>("""
            select count(distinct v.id)::int from vouchers v join voucher_lines l on l.voucher_id = v.id
            where v.company_id = @companyId and v.status = 'draft' and v.posting_date <= @date::date
              and (l.debit_account = @gl or l.credit_account = @gl) and (not @foreign or v.currency = @currency)
              and v.id <> coalesce(@exceptVoucher, 0)
            """, new { companyId, gl = b.Gl, foreign = b.Foreign, currency = b.Currency, date = date.Date, exceptVoucher });

    /// <param name="account">TK / loại tiền đã lưu trên bảng (giữ nguyên dù tài khoản ngân hàng bị sửa sau).</param>
    private static async Task<BankInfo> LoadBank(IDbConnection conn, IDbTransaction? tx, int companyId, int id, string? account = null, string? currency = null,
        bool activeOnly = false)
    {
        var b = await conn.QuerySingleOrDefaultAsync<BankInfo>("""
            select b.id as "Id", b.code as "Code", b.account_no as "AccountNo", b.bank_name as "BankName", coalesce(@account, b.gl_account) as "Gl",
                   c.code as "Currency", c.decimals::int as "Decimals", c.name as "CurrencyName", c.kind as "Kind", c.unit as "Unit",
                   (select count(*)::int from bank_accounts x where x.company_id = b.company_id and x.id <> b.id and x.gl_account = coalesce(@account, b.gl_account)
                      and x.is_active) as "SharedWith"
            from bank_accounts b join currencies c on c.code = coalesce(@currency, trim(b.currency))
            where b.company_id = @companyId and b.id = @id and (not @activeOnly or b.is_active)
            """, new { companyId, id, account, currency, activeOnly }, tx) ?? throw new ErpException("Không tìm thấy tài khoản ngân hàng (hoặc đã ngừng dùng).", 404);
        return b with { Currency = b.Currency.Trim() };
    }

    private static async Task<Row> Load(IDbConnection conn, IDbTransaction? tx, int companyId, int id, bool forUpdate = false)
        => await conn.QuerySingleOrDefaultAsync<Row>($"""
            select id as "Id", confirm_no as "ConfirmNo", confirm_date::timestamp as "ConfirmDate", bank_account_id as "BankAccountId", account as "Account",
                   trim(currency) as "Currency", book_fc as "BookFc", book_balance as "BookBalance", confirmed_fc as "ConfirmedFc",
                   confirmed_amount as "ConfirmedAmount", rate as "Rate", reference as "Reference", reason as "Reason", conclusion as "Conclusion",
                   voucher_id as "VoucherId"
            from bank_confirmations where id = @id and company_id = @companyId {(forUpdate ? "for update" : "")}
            """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy bảng xác nhận số dư.", 404);

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
