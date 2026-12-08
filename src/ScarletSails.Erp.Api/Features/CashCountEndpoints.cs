using System.Data;
using System.Text.Json;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record CashCountInput(DateTime CountDate, string? CountTime, string? Account, List<CashCount.Member>? Members,
    List<CashCount.Denom>? Denominations, string? Reason, string? Conclusion);
public sealed record CashCountSettleInput(bool Post);

/// <summary>
/// Kiểm kê quỹ tiền mặt (mẫu 08a-TT): lập bảng kiểm kê (số dư sổ quỹ tự lấy tại ngày kiểm kê), in PDF, lập phiếu thu / chi xử lý chênh lệch
/// (thừa Nợ 111 / Có 3381, thiếu Nợ 1381 / Có 111).
/// </summary>
public static class CashCountEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private sealed record Row(int Id, string CountNo, DateTime CountDate, string? CountTime, string Account, decimal BookBalance, decimal CountedAmount,
        string Members, string Denominations, string? Reason, string? Conclusion, long? VoucherId);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/cash-counts").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db, int? year) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync("""
                select c.id, c.count_no, c.count_date::timestamp as count_date, c.count_time, c.account, c.book_balance, c.counted_amount,
                       c.book_balance - c.counted_amount as difference, c.voucher_id, v.voucher_no, v.voucher_type, c.conclusion
                from cash_counts c left join vouchers v on v.id = c.voucher_id
                where c.company_id = @companyId and (@year::int is null or extract(year from c.count_date) = @year)
                order by c.count_date desc, c.id desc
                """, new { companyId, year });
            return Results.Ok(rows);
        }).RequirePerm(Perm.VoucherView);

        // Số dư sổ quỹ tại cuối ngày (chứng từ đã ghi sổ) + số chứng từ tiền mặt chưa ghi sổ đến ngày đó (nhắc ghi sổ trước khi kiểm kê).
        g.MapGet("/book-balance", async (HttpContext ctx, Db db, string? account, DateTime date) =>
        {
            var companyId = ctx.CompanyId();
            var acc = await CashAccount(db, companyId, account);
            await using var conn = await db.OpenAsync();
            return Results.Ok(new { account = acc, balance = await Book(conn, null, companyId, acc, date), drafts = await Drafts(conn, companyId, acc, date) });
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var r = await Load(conn, null, companyId, id);
            var voucher = r.VoucherId is long vid
                ? await conn.QuerySingleOrDefaultAsync<(string No, string Type, string Status)?>("select voucher_no, voucher_type, status from vouchers where id = @vid", new { vid })
                : null;
            return Results.Ok(new
            {
                id = r.Id, count_no = r.CountNo, count_date = r.CountDate, count_time = r.CountTime, account = r.Account, book_balance = r.BookBalance,
                counted_amount = r.CountedAmount, difference = CashCount.Difference(r.BookBalance, r.CountedAmount),
                members = JsonSerializer.Deserialize<List<CashCount.Member>>(r.Members, Json),
                denominations = CashCount.Normalize(JsonSerializer.Deserialize<List<CashCount.Denom>>(r.Denominations, Json)),
                reason = r.Reason, conclusion = r.Conclusion, voucher_id = r.VoucherId, voucher_no = voucher?.No, voucher_type = voucher?.Type,
                voucher_status = voucher?.Status,
                current_book = await Book(conn, null, companyId, r.Account, r.CountDate), drafts = await Drafts(conn, companyId, r.Account, r.CountDate),
            });
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}/pdf", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var r = await Load(conn, null, companyId, id);
            var company = await conn.QuerySingleAsync<PrintCompany>("""
                select name as "Name", address as "Address", tax_code as "TaxCode", director as "Director", chief_accountant as "ChiefAccountant",
                       cashier as "Cashier" from companies where id = @companyId
                """, new { companyId });
            var vno = r.VoucherId is long vid ? await conn.ExecuteScalarAsync<string?>("select voucher_no from vouchers where id = @vid", new { vid }) : null;
            var pdf = VoucherPrint.CashCountSheet(new CashCountDoc(company, r.CountNo, r.CountDate, r.CountTime, r.Account, r.BookBalance,
                CashCount.Normalize(JsonSerializer.Deserialize<List<CashCount.Denom>>(r.Denominations, Json)),
                JsonSerializer.Deserialize<List<CashCount.Member>>(r.Members, Json) ?? [], r.Reason, r.Conclusion, vno));
            return Results.File(pdf, Pdf.ContentType, $"Kiem_ke_quy_{r.CountNo}.pdf");
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, CashCountInput i) =>
        {
            var companyId = ctx.CompanyId();
            var acc = await CashAccount(db, companyId, i.Account);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('cash-count:' || @companyId))", new { companyId }, tx);
            var (denoms, members) = Valid(i);
            var prefix = "KKQ" + i.CountDate.ToString("yyMM");
            var last = await conn.ExecuteScalarAsync<int?>("""
                select max(substring(count_no from length(@prefix) + 1)::int) from cash_counts
                where company_id = @companyId and count_no like @prefix || '%' and substring(count_no from length(@prefix) + 1) ~ '^[0-9]+$'
                """, new { companyId, prefix }, tx) ?? 0;
            var no = $"{prefix}{last + 1:000}";
            var book = await Book(conn, tx, companyId, acc, i.CountDate);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into cash_counts(company_id, count_no, count_date, count_time, account, book_balance, counted_amount, members, denominations, reason, conclusion, created_by)
                values (@companyId, @no, @date::date, @time, @acc, @book, @counted, @members::jsonb, @denoms::jsonb, @reason, @conclusion, @uid) returning id
                """, new
            {
                companyId, no, date = i.CountDate.Date, time = Clean(i.CountTime), acc, book, counted = CashCount.Total(denoms),
                members = JsonSerializer.Serialize(members, Json), denoms = JsonSerializer.Serialize(denoms.Where(d => d.Count > 0), Json),
                reason = Clean(i.Reason), conclusion = Clean(i.Conclusion), uid = ctx.UserId(),
            }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "cash-count", id, no);
            await tx.CommitAsync();
            return Results.Ok(new { id, count_no = no, book_balance = book });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, CashCountInput i) =>
        {
            var companyId = ctx.CompanyId();
            var acc = await CashAccount(db, companyId, i.Account);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await Load(conn, tx, companyId, id, forUpdate: true);
            if (r.VoucherId is not null) throw new ErpException("Đã lập phiếu xử lý chênh lệch — xoá phiếu đó trước khi sửa bảng kiểm kê.");
            var (denoms, members) = Valid(i);
            var book = await Book(conn, tx, companyId, acc, i.CountDate);
            await conn.ExecuteAsync("""
                update cash_counts set count_date = @date::date, count_time = @time, account = @acc, book_balance = @book, counted_amount = @counted,
                    members = @members::jsonb, denominations = @denoms::jsonb, reason = @reason, conclusion = @conclusion
                where id = @id
                """, new
            {
                id, date = i.CountDate.Date, time = Clean(i.CountTime), acc, book, counted = CashCount.Total(denoms),
                members = JsonSerializer.Serialize(members, Json), denoms = JsonSerializer.Serialize(denoms.Where(d => d.Count > 0), Json),
                reason = Clean(i.Reason), conclusion = Clean(i.Conclusion),
            }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "cash-count", id, r.CountNo);
            await tx.CommitAsync();
            return Results.Ok(new { id, book_balance = book });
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

        // Lập phiếu thu (thừa) / phiếu chi (thiếu) đưa chênh lệch vào TK chờ xử lý.
        g.MapPost("/{id:int}/settle", async (HttpContext ctx, Db db, VoucherService vouchers, int id, CashCountSettleInput i) =>
        {
            var companyId = ctx.CompanyId();
            if (i.Post && !ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Bạn không có quyền ghi sổ chứng từ.", 403);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await Load(conn, tx, companyId, id, forUpdate: true);
            if (r.VoucherId is not null) throw new ErpException("Đã lập phiếu xử lý chênh lệch cho bảng kiểm kê này.");
            var s = CashCount.Settle(r.BookBalance, r.CountedAmount, r.Account, r.CountNo, r.CountDate)
                    ?? throw new ErpException("Số tiền thực tế khớp sổ quỹ — không có chênh lệch cần xử lý.");
            var cashier = await conn.ExecuteScalarAsync<string?>("select cashier from companies where id = @companyId", new { companyId }, tx);
            var vid = await vouchers.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), new VoucherInput(s.VoucherType, null, r.CountDate, r.CountDate, null, null, null,
                cashier, s.Description, "VND", 1, null, r.Account, 1, i.Post,
                [new VoucherLineInput(s.VoucherType == "PT" ? null : s.Debit, s.VoucherType == "PT" ? s.Credit : null, s.Amount, s.Description, null, null)]));
            await conn.ExecuteAsync("update cash_counts set voucher_id = @vid where id = @id", new { vid, id }, tx);
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "settle", "cash-count", id, $"{r.CountNo}: {no}");
            await tx.CommitAsync();
            return Results.Ok(new { voucher_id = vid, voucher_no = no, voucher_type = s.VoucherType, amount = s.Amount });
        }).RequirePerm(Perm.VoucherEdit);
    }

    private static (List<CashCount.Denom> Denoms, List<CashCount.Member> Members) Valid(CashCountInput i)
    {
        var raw = (i.Denominations ?? []).ToList();
        if (CashCount.Problem(raw) is { } p) throw new ErpException(p);
        var members = (i.Members ?? []).Where(m => !string.IsNullOrWhiteSpace(m.Name))
            .Select(m => new CashCount.Member(m.Name!.Trim(), Clean(m.Position), Clean(m.Represent))).ToList();
        if (members.Count > 10) throw new ErpException("Ban kiểm kê tối đa 10 người.");
        return (CashCount.Normalize(raw), members);
    }

    /// <summary>TK tiền mặt chi tiết (111x) của đơn vị; trống = 1111.</summary>
    private static async Task<string> CashAccount(Db db, int companyId, string? account)
    {
        var acc = string.IsNullOrWhiteSpace(account) ? "1111" : account.Trim();
        if (!acc.StartsWith("111", StringComparison.Ordinal)) throw new ErpException("Kiểm kê quỹ dùng TK tiền mặt 111x.");
        await using var conn = await db.OpenAsync();
        if (!await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from accounts a where a.company_id = @companyId and a.code = @acc
                              and not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code))
                """, new { companyId, acc }))
            throw new ErpException($"TK {acc} không có hoặc là tài khoản tổng hợp — chọn TK tiền mặt chi tiết (1111, 1112…).");
        return acc;
    }

    internal static async Task<decimal> Book(IDbConnection conn, IDbTransaction? tx, int companyId, string account, DateTime date)
        => await conn.ExecuteScalarAsync<decimal>("""
            select coalesce(sum(d), 0) from (
                select debit - credit as d from opening_balances where company_id = @companyId and account = @account
                union all
                select debit - credit from ledger_entries where company_id = @companyId and account = @account and posting_date <= @date::date
            ) x
            """, new { companyId, account, date = date.Date }, tx);

    private static async Task<int> Drafts(IDbConnection conn, int companyId, string account, DateTime date)
        => await conn.ExecuteScalarAsync<int>("""
            select count(distinct v.id)::int from vouchers v join voucher_lines l on l.voucher_id = v.id
            where v.company_id = @companyId and v.status = 'draft' and v.posting_date <= @date::date and (l.debit_account = @account or l.credit_account = @account)
            """, new { companyId, account, date = date.Date });

    private static async Task<Row> Load(IDbConnection conn, IDbTransaction? tx, int companyId, int id, bool forUpdate = false)
        => await conn.QuerySingleOrDefaultAsync<Row>($"""
            select id as "Id", count_no as "CountNo", count_date::timestamp as "CountDate", count_time as "CountTime", account as "Account",
                   book_balance as "BookBalance", counted_amount as "CountedAmount", members::text as "Members", denominations::text as "Denominations",
                   reason as "Reason", conclusion as "Conclusion", voucher_id as "VoucherId"
            from cash_counts where id = @id and company_id = @companyId {(forUpdate ? "for update" : "")}
            """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy bảng kiểm kê quỹ.", 404);

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
