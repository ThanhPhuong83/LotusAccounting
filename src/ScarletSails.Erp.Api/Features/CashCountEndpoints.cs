using System.Data;
using System.Text.Json;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record CashCountInput(DateTime CountDate, string? CountTime, string? Account, List<CashCount.Member>? Members,
    List<CashCount.Denom>? Denominations, string? Reason, string? Conclusion, string? Currency = null, decimal? Rate = null);
public sealed record CashCountSettleInput(bool Post);

/// <summary>
/// Kiểm kê quỹ tiền mặt: VND (mẫu 08a-TT) ở TK 1111, ngoại tệ ở TK 1112 và vàng tiền tệ ở TK 1113 (mẫu 08b-TT) — mỗi bảng một loại tiền / loại vàng.
/// Lập bảng kiểm kê (số dư sổ quỹ tự lấy tại ngày kiểm kê), in PDF, lập phiếu thu / chi xử lý chênh lệch
/// (thừa Nợ 111 / Có 3381, thiếu Nợ 1381 / Có 111; ngoại tệ ghi bằng nguyên tệ theo tỷ giá quy đổi của bảng).
/// </summary>
public static class CashCountEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private sealed record Row(int Id, string CountNo, DateTime CountDate, string? CountTime, string Account, decimal BookBalance, decimal CountedAmount,
        string Members, string Denominations, string? Reason, string? Conclusion, long? VoucherId, string Currency, decimal BookFc, decimal CountedFc, decimal? Rate);

    /// <summary>
    /// Quỹ được kiểm kê: TK tiền mặt chi tiết + loại tiền (VND, một ngoại tệ hoặc một loại vàng tiền tệ) + số lẻ, tên;
    /// vàng có đơn vị tính (GoldUnit) — nguyên tệ là khối lượng, tỷ giá là giá VNĐ / đơn vị.
    /// </summary>
    private sealed record Fund(string Account, string Currency, int Decimals, string? Name = null, string? GoldUnit = null)
    {
        public bool Foreign => Currency != "VND";
        public bool Gold => GoldUnit is not null;
        public string Kind => Gold ? "gold" : "currency";
    }

    /// <summary>Số dư một loại tiền trên quỹ: nguyên tệ và VNĐ ghi sổ.</summary>
    private sealed record FundBalance(string Currency, decimal Fc, decimal Vnd);

    private sealed record Amounts(decimal BookVnd, decimal CountedVnd, decimal BookFc, decimal CountedFc, decimal? Rate);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/cash-counts").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db, int? year) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync("""
                select c.id, c.count_no, c.count_date::timestamp as count_date, c.count_time, c.account, trim(c.currency) as currency, cur.decimals,
                       case when cur.kind = 'gold' then cur.unit end as unit,
                       c.book_balance, c.counted_amount, c.book_balance - c.counted_amount as difference,
                       c.book_fc, c.counted_fc, c.book_fc - c.counted_fc as difference_fc,
                       c.voucher_id, v.voucher_no, v.voucher_type, c.conclusion
                from cash_counts c
                join currencies cur on cur.code = c.currency
                left join vouchers v on v.id = c.voucher_id
                where c.company_id = @companyId and (@year::int is null or extract(year from c.count_date) = @year)
                order by c.count_date desc, c.id desc
                """, new { companyId, year });
            return Results.Ok(rows);
        }).RequirePerm(Perm.VoucherView);

        // Số dư sổ quỹ tại cuối ngày (chứng từ đã ghi sổ) + số chứng từ tiền mặt chưa ghi sổ đến ngày đó (nhắc ghi sổ trước khi kiểm kê).
        // Quỹ ngoại tệ: số dư từng loại tiền; chưa chọn loại tiền thì lấy loại đang có số dư lớn nhất (không có thì USD).
        g.MapGet("/book-balance", async (HttpContext ctx, Db db, string? account, string? currency, DateTime date) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var acc = await CashAccount(conn, companyId, account);
            List<FundBalance> balances = [];
            if (IsForeignAccount(acc))
            {
                var kind = IsGoldAccount(acc) ? "gold" : "currency";
                balances = await ForeignBalances(conn, companyId, acc, kind, date);
                if (string.IsNullOrWhiteSpace(currency) || currency.Trim().Equals("VND", StringComparison.OrdinalIgnoreCase))
                    currency = balances.Where(b => b.Fc > 0).OrderByDescending(b => b.Vnd).FirstOrDefault()?.Currency
                               ?? (kind == "gold"
                                   ? await conn.ExecuteScalarAsync<string?>("select code from currencies where kind = 'gold' order by code limit 1")
                                     ?? throw new ErpException("Chưa khai báo loại vàng tiền tệ — thêm ở Danh mục › Tiền tệ và tỷ giá.")
                                   : "USD");
            }
            var fund = await ResolveFund(conn, companyId, acc, currency);
            if (!fund.Foreign)
                return Results.Ok(new
                {
                    account = acc, currency = "VND", foreign = false, kind = "vnd", unit = (string?)null, currency_name = (string?)null, decimals = 0,
                    balance = await Book(conn, null, companyId, acc, date), balance_fc = 0m, book_rate = (decimal?)null, day_rate = (decimal?)null,
                    drafts = await Drafts(conn, companyId, fund, date), currencies = balances, standard = CashCount.Standard("VND"),
                });
            var (fc, vnd) = await BookForeign(conn, null, companyId, acc, fund.Currency, date);
            return Results.Ok(new
            {
                account = acc, currency = fund.Currency, foreign = true, kind = fund.Kind, unit = fund.GoldUnit, currency_name = fund.Name,
                decimals = fund.Decimals, balance = vnd, balance_fc = fc,
                book_rate = CashCount.BookRate(fc, vnd), day_rate = await DayRate(conn, null, fund.Currency, date),
                drafts = await Drafts(conn, companyId, fund, date), currencies = balances, standard = CashCount.Standard(fund.Currency, fund.GoldUnit),
            });
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var r = await Load(conn, null, companyId, id);
            var fund = await ResolveFund(conn, companyId, r.Account, r.Currency, checkAccount: false);
            var voucher = r.VoucherId is long vid
                ? await conn.QuerySingleOrDefaultAsync<(string No, string Type, string Status)?>("select voucher_no, voucher_type, status from vouchers where id = @vid", new { vid })
                : null;
            var current = await Current(conn, null, companyId, fund, r.CountDate);
            return Results.Ok(new
            {
                id = r.Id, count_no = r.CountNo, count_date = r.CountDate, count_time = r.CountTime, account = r.Account,
                currency = fund.Currency, foreign = fund.Foreign, kind = fund.Foreign ? fund.Kind : "vnd", unit = fund.GoldUnit, currency_name = fund.Name,
                decimals = fund.Decimals,
                book_balance = r.BookBalance, counted_amount = r.CountedAmount, difference = CashCount.Difference(r.BookBalance, r.CountedAmount),
                book_fc = r.BookFc, counted_fc = r.CountedFc, difference_fc = r.BookFc - r.CountedFc, rate = r.Rate,
                book_rate = fund.Foreign ? CashCount.BookRate(r.BookFc, r.BookBalance) : null,
                day_rate = fund.Foreign ? await DayRate(conn, null, fund.Currency, r.CountDate) : null,
                members = JsonSerializer.Deserialize<List<CashCount.Member>>(r.Members, Json),
                denominations = CashCount.Normalize(JsonSerializer.Deserialize<List<CashCount.Denom>>(r.Denominations, Json), fund.Currency, fund.GoldUnit),
                reason = r.Reason, conclusion = r.Conclusion, voucher_id = r.VoucherId, voucher_no = voucher?.No, voucher_type = voucher?.Type,
                voucher_status = voucher?.Status,
                // Đã lập phiếu xử lý thì chính phiếu đó làm đổi sổ quỹ — không coi là bảng cũ, không đếm phiếu đó là chứng từ nháp.
                current_book = current.Vnd, current_book_fc = current.Fc,
                stale = r.VoucherId is null && (current.Vnd != r.BookBalance || current.Fc != r.BookFc),
                drafts = await Drafts(conn, companyId, fund, r.CountDate, r.VoucherId),
            });
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}/pdf", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var r = await Load(conn, null, companyId, id);
            var fund = await ResolveFund(conn, companyId, r.Account, r.Currency, checkAccount: false);
            var company = await conn.QuerySingleAsync<PrintCompany>("""
                select name as "Name", address as "Address", tax_code as "TaxCode", director as "Director", chief_accountant as "ChiefAccountant",
                       cashier as "Cashier" from companies where id = @companyId
                """, new { companyId });
            var vno = r.VoucherId is long vid ? await conn.ExecuteScalarAsync<string?>("select voucher_no from vouchers where id = @vid", new { vid }) : null;
            var pdf = VoucherPrint.CashCountSheet(new CashCountDoc(company, r.CountNo, r.CountDate, r.CountTime, r.Account, r.BookBalance,
                CashCount.Normalize(JsonSerializer.Deserialize<List<CashCount.Denom>>(r.Denominations, Json), fund.Currency, fund.GoldUnit),
                JsonSerializer.Deserialize<List<CashCount.Member>>(r.Members, Json) ?? [], r.Reason, r.Conclusion, vno,
                fund.Foreign ? new CashCountForeignDoc(fund.Currency, fund.Decimals, r.BookFc, r.CountedFc, r.Rate, fund.GoldUnit, fund.Name) : null));
            return Results.File(pdf, Pdf.ContentType, $"Kiem_ke_quy_{r.CountNo}.pdf");
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, CashCountInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var fund = await ResolveFund(conn, companyId, await CashAccount(conn, companyId, i.Account), i.Currency);
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('cash-count:' || @companyId))", new { companyId }, tx);
            var (denoms, members) = Valid(i, fund);
            var prefix = "KKQ" + i.CountDate.ToString("yyMM");
            var last = await conn.ExecuteScalarAsync<int?>("""
                select max(substring(count_no from length(@prefix) + 1)::int) from cash_counts
                where company_id = @companyId and count_no like @prefix || '%' and substring(count_no from length(@prefix) + 1) ~ '^[0-9]+$'
                """, new { companyId, prefix }, tx) ?? 0;
            var no = $"{prefix}{last + 1:000}";
            var a = await Compute(conn, tx, companyId, fund, i.CountDate, denoms, i.Rate);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into cash_counts(company_id, count_no, count_date, count_time, account, book_balance, counted_amount, members, denominations, reason, conclusion,
                                        created_by, currency, book_fc, counted_fc, rate)
                values (@companyId, @no, @date::date, @time, @acc, @book, @counted, @members::jsonb, @denoms::jsonb, @reason, @conclusion,
                        @uid, @currency, @bookFc, @countedFc, @rate) returning id
                """, new
            {
                companyId, no, date = i.CountDate.Date, time = Clean(i.CountTime), acc = fund.Account, book = a.BookVnd, counted = a.CountedVnd,
                members = JsonSerializer.Serialize(members, Json), denoms = JsonSerializer.Serialize(denoms.Where(d => d.Count > 0), Json),
                reason = Clean(i.Reason), conclusion = Clean(i.Conclusion), uid = ctx.UserId(),
                currency = fund.Currency, bookFc = a.BookFc, countedFc = a.CountedFc, rate = a.Rate,
            }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "cash-count", id, fund.Foreign ? $"{no} ({fund.Currency})" : no);
            await tx.CommitAsync();
            return Results.Ok(new { id, count_no = no, book_balance = a.BookVnd, book_fc = a.BookFc, rate = a.Rate });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, CashCountInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var fund = await ResolveFund(conn, companyId, await CashAccount(conn, companyId, i.Account), i.Currency);
            await using var tx = await conn.BeginTransactionAsync();
            var r = await Load(conn, tx, companyId, id, forUpdate: true);
            if (r.VoucherId is not null) throw new ErpException("Đã lập phiếu xử lý chênh lệch — xoá phiếu đó trước khi sửa bảng kiểm kê.");
            var (denoms, members) = Valid(i, fund);
            var a = await Compute(conn, tx, companyId, fund, i.CountDate, denoms, i.Rate);
            await conn.ExecuteAsync("""
                update cash_counts set count_date = @date::date, count_time = @time, account = @acc, book_balance = @book, counted_amount = @counted,
                    members = @members::jsonb, denominations = @denoms::jsonb, reason = @reason, conclusion = @conclusion,
                    currency = @currency, book_fc = @bookFc, counted_fc = @countedFc, rate = @rate
                where id = @id
                """, new
            {
                id, date = i.CountDate.Date, time = Clean(i.CountTime), acc = fund.Account, book = a.BookVnd, counted = a.CountedVnd,
                members = JsonSerializer.Serialize(members, Json), denoms = JsonSerializer.Serialize(denoms.Where(d => d.Count > 0), Json),
                reason = Clean(i.Reason), conclusion = Clean(i.Conclusion),
                currency = fund.Currency, bookFc = a.BookFc, countedFc = a.CountedFc, rate = a.Rate,
            }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "cash-count", id, r.CountNo);
            await tx.CommitAsync();
            return Results.Ok(new { id, book_balance = a.BookVnd, book_fc = a.BookFc, rate = a.Rate });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await Load(conn, tx, companyId, id, forUpdate: true);
            if (r.VoucherId is not null) throw new ErpException("Đã lập phiếu xử lý chênh lệch — xoá phiếu đó trước khi xoá bảng kiểm kê.");
            await conn.ExecuteAsync("delete from cash_counts where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "cash-count", id, r.CountNo);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // Lập phiếu thu (thừa) / phiếu chi (thiếu) đưa chênh lệch vào TK chờ xử lý; quỹ ngoại tệ lập phiếu bằng nguyên tệ theo tỷ giá quy đổi của bảng.
        g.MapPost("/{id:int}/settle", async (HttpContext ctx, Db db, VoucherService vouchers, int id, CashCountSettleInput i) =>
        {
            var companyId = ctx.CompanyId();
            if (i.Post && !ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Bạn không có quyền ghi sổ chứng từ.", 403);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await Load(conn, tx, companyId, id, forUpdate: true);
            if (r.VoucherId is not null) throw new ErpException("Đã lập phiếu xử lý chênh lệch cho bảng kiểm kê này.");
            var fund = await ResolveFund(conn, companyId, r.Account, r.Currency, checkAccount: false);
            // Sổ quỹ đổi sau khi lập bảng thì số chênh lệch trên bảng không còn đúng.
            var current = await Current(conn, tx, companyId, fund, r.CountDate);
            if (current.Vnd != r.BookBalance || current.Fc != r.BookFc)
                throw new ErpException("Sổ quỹ đến ngày kiểm kê đã thay đổi từ lúc lập bảng — mở bảng kiểm kê, bấm Lưu để cập nhật số dư rồi lập phiếu.");
            var s = (fund.Foreign
                        ? CashCount.Settle(r.BookFc, r.CountedFc, r.Account, r.CountNo, r.CountDate, fund.Currency, fund.Gold)
                        : CashCount.Settle(r.BookBalance, r.CountedAmount, r.Account, r.CountNo, r.CountDate))
                    ?? throw new ErpException("Số tiền thực tế khớp sổ quỹ — không có chênh lệch cần xử lý.");
            var rate = fund.Foreign ? r.Rate ?? throw new ErpException(fund.Gold ? "Bảng kiểm kê chưa có giá vàng quy đổi — nhập giá rồi Lưu."
                : "Bảng kiểm kê chưa có tỷ giá quy đổi — nhập tỷ giá rồi Lưu.") : 1m;
            var cashier = await conn.ExecuteScalarAsync<string?>("select cashier from companies where id = @companyId", new { companyId }, tx);
            var vid = await vouchers.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), new VoucherInput(s.VoucherType, null, r.CountDate, r.CountDate, null, null, null,
                cashier, s.Description, fund.Currency, rate, null, r.Account, 1, i.Post,
                [new VoucherLineInput(s.VoucherType == "PT" ? null : s.Debit, s.VoucherType == "PT" ? s.Credit : null, s.Amount, s.Description, null, null)]));
            await conn.ExecuteAsync("update cash_counts set voucher_id = @vid where id = @id", new { vid, id }, tx);
            var v = await conn.QuerySingleAsync<(string No, decimal Vnd)>("select voucher_no, total_amount_vnd from vouchers where id = @vid", new { vid }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "settle", "cash-count", id, $"{r.CountNo}: {v.No}");
            await tx.CommitAsync();
            return Results.Ok(new { voucher_id = vid, voucher_no = v.No, voucher_type = s.VoucherType, amount = s.Amount, amount_vnd = v.Vnd, currency = fund.Currency });
        }).RequirePerm(Perm.VoucherEdit);
    }

    private static (List<CashCount.Denom> Denoms, List<CashCount.Member> Members) Valid(CashCountInput i, Fund fund)
    {
        var raw = (i.Denominations ?? []).ToList();
        if (CashCount.Problem(raw, fund.Currency, fund.Decimals, fund.GoldUnit) is { } p) throw new ErpException(p);
        var members = (i.Members ?? []).Where(m => !string.IsNullOrWhiteSpace(m.Name))
            .Select(m => new CashCount.Member(m.Name!.Trim(), Clean(m.Position), Clean(m.Represent))).ToList();
        if (members.Count > 10) throw new ErpException("Ban kiểm kê tối đa 10 người.");
        return (CashCount.Normalize(raw, fund.Currency, fund.GoldUnit), members);
    }

    /// <summary>
    /// Số dư sổ, số thực tế quy VNĐ và tỷ giá quy đổi. Quỹ ngoại tệ: tỷ giá gõ tay, không có thì tỷ giá ghi sổ bình quân của quỹ,
    /// quỹ đã hết ngoại tệ thì tỷ giá gần nhất trong danh mục; có chênh lệch mà không có tỷ giá → báo nhập.
    /// </summary>
    private static async Task<Amounts> Compute(IDbConnection conn, IDbTransaction tx, int companyId, Fund fund, DateTime date, List<CashCount.Denom> denoms, decimal? inputRate)
    {
        var counted = CashCount.Total(denoms);
        if (!fund.Foreign) return new(await Book(conn, tx, companyId, fund.Account, date), counted, 0, 0, null);
        var what = fund.Gold ? "Giá vàng" : "Tỷ giá";
        if (inputRate is <= 0m) throw new ErpException($"{what} quy đổi phải lớn hơn 0.");
        if (inputRate is decimal typed && decimal.Round(typed, 4) != typed) throw new ErpException($"{what} có tối đa 4 số lẻ.");
        var (fc, vnd) = await BookForeign(conn, tx, companyId, fund.Account, fund.Currency, date);
        var rate = inputRate ?? CashCount.BookRate(fc, vnd) ?? await DayRate(conn, tx, fund.Currency, date);
        if (rate is null && fc != counted)
            throw new ErpException(fund.Gold
                ? $"Chưa có giá vàng {fund.Currency} để quy đổi chênh lệch — nhập giá quy đổi (hoặc thêm giá ở Tiền tệ và tỷ giá)."
                : $"Chưa có tỷ giá {fund.Currency} để quy đổi chênh lệch — nhập tỷ giá quy đổi (hoặc thêm tỷ giá ở Tiền tệ và tỷ giá).");
        var x = CashCount.ForeignResult(fc, vnd, counted, rate ?? 0);
        return new(vnd, x.CountedVnd, fc, counted, rate);
    }

    /// <summary>TK 1112x quỹ ngoại tệ, TK 1113x quỹ vàng tiền tệ — cả hai theo dõi nguyên tệ theo từng loại.</summary>
    private static bool IsForeignAccount(string account) => account.StartsWith("1112", StringComparison.Ordinal) || IsGoldAccount(account);

    private static bool IsGoldAccount(string account) => account.StartsWith("1113", StringComparison.Ordinal);

    /// <summary>TK tiền mặt chi tiết (111x) của đơn vị; trống = 1111.</summary>
    private static async Task<string> CashAccount(IDbConnection conn, int companyId, string? account)
    {
        var acc = string.IsNullOrWhiteSpace(account) ? "1111" : account.Trim();
        if (!acc.StartsWith("111", StringComparison.Ordinal)) throw new ErpException("Kiểm kê quỹ dùng TK tiền mặt 111x.");
        if (!await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from accounts a where a.company_id = @companyId and a.code = @acc
                              and not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code))
                """, new { companyId, acc }))
            throw new ErpException($"TK {acc} không có hoặc là tài khoản tổng hợp — chọn TK tiền mặt chi tiết (1111, 1112, 1113…).");
        return acc;
    }

    /// <summary>
    /// Loại tiền của quỹ: TK 1112x bắt buộc một ngoại tệ, TK 1113x bắt buộc một loại vàng tiền tệ (có trong danh mục); TK tiền mặt khác là VND.
    /// </summary>
    private static async Task<Fund> ResolveFund(IDbConnection conn, int companyId, string account, string? currency, bool checkAccount = true)
    {
        var cur = string.IsNullOrWhiteSpace(currency) ? "VND" : currency.Trim().ToUpperInvariant();
        var gold = IsGoldAccount(account);
        if (!IsForeignAccount(account))
        {
            if (checkAccount && cur != "VND") throw new ErpException($"TK {account} là quỹ tiền Việt — ngoại tệ kiểm kê ở TK 1112, vàng tiền tệ ở TK 1113.");
            return new(account, "VND", 0);
        }
        if (checkAccount && cur == "VND")
            throw new ErpException(gold ? $"TK {account} là quỹ vàng tiền tệ — chọn loại vàng cần kiểm kê." : $"TK {account} là quỹ ngoại tệ — chọn loại ngoại tệ cần kiểm kê.");
        var c = await conn.QuerySingleOrDefaultAsync<(short Decimals, string Name, string Kind, string? Unit)?>(
                    "select decimals, name, kind, unit from currencies where code = @cur", new { cur })
                ?? throw new ErpException($"Loại tiền {cur} không có trong danh mục.");
        if (checkAccount && gold && c.Kind != "gold")
            throw new ErpException($"{cur} không phải vàng tiền tệ — TK {account} chỉ kiểm kê vàng (ngoại tệ kiểm kê ở TK 1112).");
        if (checkAccount && !gold && c.Kind == "gold")
            throw new ErpException($"{cur} là vàng tiền tệ — kiểm kê ở TK 1113.");
        return new(account, cur, c.Decimals, c.Name, c.Kind == "gold" ? c.Unit ?? "" : null);
    }

    internal static async Task<decimal> Book(IDbConnection conn, IDbTransaction? tx, int companyId, string account, DateTime date)
        => await conn.ExecuteScalarAsync<decimal>("""
            select coalesce(sum(d), 0) from (
                select debit - credit as d from opening_balances where company_id = @companyId and account = @account
                union all
                select debit - credit from ledger_entries where company_id = @companyId and account = @account and posting_date <= @date::date
            ) x
            """, new { companyId, account, date = date.Date }, tx);

    /// <summary>Số dư một ngoại tệ trên quỹ đến hết ngày: nguyên tệ và VNĐ ghi sổ (kể cả đánh giá lại tỷ giá đã gắn loại tiền).</summary>
    internal static async Task<(decimal Fc, decimal Vnd)> BookForeign(IDbConnection conn, IDbTransaction? tx, int companyId, string account, string currency, DateTime date)
        => await conn.QuerySingleAsync<(decimal Fc, decimal Vnd)>("""
            select coalesce(sum(fc), 0), coalesce(sum(vnd), 0) from (
                select debit_fc - credit_fc as fc, debit - credit as vnd from opening_balances
                where company_id = @companyId and account = @account and currency = @currency
                union all
                select debit_fc - credit_fc, debit - credit from ledger_entries
                where company_id = @companyId and account = @account and currency = @currency and posting_date <= @date::date
            ) x
            """, new { companyId, account, currency, date = date.Date }, tx);

    private static async Task<List<FundBalance>> ForeignBalances(IDbConnection conn, int companyId, string account, string kind, DateTime date)
        => (await conn.QueryAsync<FundBalance>("""
            select trim(x.currency) as "Currency", sum(fc) as "Fc", sum(vnd) as "Vnd" from (
                select currency, debit_fc - credit_fc as fc, debit - credit as vnd from opening_balances
                where company_id = @companyId and account = @account and currency <> 'VND'
                union all
                select currency, debit_fc - credit_fc, debit - credit from ledger_entries
                where company_id = @companyId and account = @account and currency <> 'VND' and posting_date <= @date::date
            ) x join currencies c on c.code = x.currency and c.kind = @kind
            group by trim(x.currency) having sum(fc) <> 0 or sum(vnd) <> 0 order by 1
            """, new { companyId, account, kind, date = date.Date })).ToList();

    /// <summary>Sổ quỹ hiện tại đến ngày kiểm kê (VND: Fc = 0) — so với số đã lưu để biết bảng kiểm kê có cũ không.</summary>
    private static async Task<(decimal Fc, decimal Vnd)> Current(IDbConnection conn, IDbTransaction? tx, int companyId, Fund fund, DateTime date)
        => fund.Foreign ? await BookForeign(conn, tx, companyId, fund.Account, fund.Currency, date) : (0m, await Book(conn, tx, companyId, fund.Account, date));

    internal static Task<decimal?> DayRate(IDbConnection conn, IDbTransaction? tx, string currency, DateTime date)
        => conn.ExecuteScalarAsync<decimal?>("""
            select rate from exchange_rates where currency = @currency and rate_date <= @date::date order by rate_date desc limit 1
            """, new { currency, date = date.Date }, tx);

    private static async Task<int> Drafts(IDbConnection conn, int companyId, Fund fund, DateTime date, long? exceptVoucher = null)
        => await conn.ExecuteScalarAsync<int>("""
            select count(distinct v.id)::int from vouchers v join voucher_lines l on l.voucher_id = v.id
            where v.company_id = @companyId and v.status = 'draft' and v.posting_date <= @date::date
              and (l.debit_account = @account or l.credit_account = @account) and (not @foreign or v.currency = @currency)
              and v.id <> coalesce(@exceptVoucher, 0)
            """, new { companyId, account = fund.Account, foreign = fund.Foreign, currency = fund.Currency, date = date.Date, exceptVoucher });

    private static async Task<Row> Load(IDbConnection conn, IDbTransaction? tx, int companyId, int id, bool forUpdate = false)
        => await conn.QuerySingleOrDefaultAsync<Row>($"""
            select id as "Id", count_no as "CountNo", count_date::timestamp as "CountDate", count_time as "CountTime", account as "Account",
                   book_balance as "BookBalance", counted_amount as "CountedAmount", members::text as "Members", denominations::text as "Denominations",
                   reason as "Reason", conclusion as "Conclusion", voucher_id as "VoucherId", trim(currency) as "Currency", book_fc as "BookFc",
                   counted_fc as "CountedFc", rate as "Rate"
            from cash_counts where id = @id and company_id = @companyId {(forUpdate ? "for update" : "")}
            """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy bảng kiểm kê quỹ.", 404);

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
