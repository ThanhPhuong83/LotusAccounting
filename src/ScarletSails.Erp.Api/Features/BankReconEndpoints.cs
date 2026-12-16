using System.Data;
using System.Globalization;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record BankMatchInput(long LineId, long VoucherId);
/// <param name="Rate">Tài khoản ngoại tệ / vàng: tỷ giá (giá vàng) của chứng từ; trống = tiền vào theo tỷ giá danh mục ngày giao dịch, tiền ra theo tỷ giá ghi sổ bình quân.</param>
public sealed record BankCreateLine(long LineId, string Account, int? PartnerId, string? Description, decimal? Rate = null);
public sealed record BankCreateInput(List<BankCreateLine>? Lines);

/// <summary>
/// Đối chiếu ngân hàng: nhập sao kê (Excel hoặc tệp MT940 ngân hàng xuất), tự khớp với chứng từ trên sổ của tài khoản ngân hàng (TK 112x), khớp / bỏ khớp tay,
/// lập giấy báo có / báo nợ cho dòng sao kê chưa có chứng từ, bảng đối chiếu số dư sổ – sao kê.
/// Tài khoản ngoại tệ (1122) / vàng (1123): sao kê ghi theo nguyên tệ / khối lượng — mọi phép so dùng nguyên tệ của đúng loại tiền tài khoản.
/// </summary>
public static class BankReconEndpoints
{
    private static readonly Dictionary<string, string[]> Headers = new()
    {
        ["date"] = ["Ngày", "Ngày giao dịch", "Ngày GD", "Ngày hiệu lực", "Ngày hạch toán", "Ngày thực hiện", "Ngày giá trị", "Transaction date", "Date"],
        ["description"] = ["Diễn giải", "Nội dung", "Nội dung giao dịch", "Mô tả", "Chi tiết giao dịch", "Nội dung chi tiết", "Description", "Details"],
        ["reference"] = ["Số tham chiếu", "Mã giao dịch", "Số giao dịch", "Số bút toán", "Số CT", "Số chứng từ", "Reference", "Ref"],
        ["counterparty"] = ["Đối tác", "Tên đối ứng", "Đơn vị thụ hưởng", "Người chuyển", "Tên người chuyển", "Tài khoản đối ứng", "Counterparty"],
        ["debit"] = ["Ghi nợ", "Số tiền ghi nợ", "Nợ", "Rút ra", "Tiền ra", "Chi", "Phát sinh nợ", "Debit", "Withdrawal"],
        ["credit"] = ["Ghi có", "Số tiền ghi có", "Có", "Gửi vào", "Tiền vào", "Thu", "Phát sinh có", "Credit", "Deposit"],
        ["amount"] = ["Số tiền", "Số tiền giao dịch", "Amount", "Khối lượng", "Số lượng", "Số lượng vàng"],
        ["balance"] = ["Số dư", "Số dư cuối", "Số dư sau giao dịch", "Balance"],
    };

    internal sealed record Bank(int Id, string Code, string AccountNo, string BankName, string GlAccount, bool SharedGl, string Currency, string Kind, string? Unit,
        int Decimals)
    {
        public bool Foreign => Currency != "VND";
        public bool Gold => Kind == "gold";
        /// <summary>Số theo đơn vị của tài khoản: VND "1.234.567", ngoại tệ "1.234,5 USD", vàng "29,5 chỉ".</summary>
        public string Fmt(decimal v) => Foreign ? $"{v.ToString("#,##0.##", Pdf.Vn)} {(Gold ? Unit : Currency)}" : DebtSettlementEndpoints.Vnd(v);
    }
    private sealed record LineRow(long Id, int LineNo, DateTime TxnDate, string? Description, string? Reference, string? Counterparty, decimal Amount,
        decimal? Balance, long? VoucherId, string? MatchKind, string? VoucherNo, string? VoucherType);

    internal static async Task<Bank> BankAsync(IDbConnection conn, int companyId, int id, IDbTransaction? tx = null)
        => await conn.QuerySingleOrDefaultAsync<Bank>("""
            select b.id as "Id", b.code as "Code", b.account_no as "AccountNo", b.bank_name as "BankName", b.gl_account as "GlAccount",
                   (select count(*) from bank_accounts x where x.company_id = b.company_id and x.gl_account = b.gl_account) > 1 as "SharedGl",
                   trim(c.code) as "Currency", c.kind as "Kind", c.unit as "Unit", c.decimals::int as "Decimals"
            from bank_accounts b join currencies c on c.code = b.currency where b.company_id = @companyId and b.id = @id
            """, new { companyId, id }, tx) ?? throw new ErpException("Không tìm thấy tài khoản ngân hàng.", 404);

    /// <summary>
    /// Bút toán trên TK tiền gửi thuộc tài khoản ngân hàng: chứng từ ghi đúng tài khoản đó, hoặc (TK không dùng chung) chứng từ không ghi tài khoản ngân hàng /
    /// ghi tài khoản ngân hàng của TK khác (chuyển tiền giữa hai tài khoản, mua ngoại tệ / vàng từ tài khoản VNĐ…). Ngoại tệ / vàng: chỉ bút toán đúng loại tiền.
    /// </summary>
    private const string BankEntryFilter = """
        (v.bank_account_id = @bankId or ((v.bank_account_id is null or vb.gl_account <> e.account) and not @shared))
        and (not @foreign or e.currency = @currency)
        """;

    /// <summary>Phát sinh theo đơn vị của tài khoản: VND theo VNĐ, ngoại tệ / vàng theo nguyên tệ / khối lượng.</summary>
    private const string AmountExpr = "case when @foreign then e.debit_fc - e.credit_fc else e.debit - e.credit end";

    private static object Args(Bank b, object? extra = null)
    {
        var d = new DynamicParameters(extra);
        d.Add("bankId", b.Id); d.Add("gl", b.GlAccount); d.Add("shared", b.SharedGl); d.Add("foreign", b.Foreign); d.Add("currency", b.Currency);
        return d;
    }

    /// <summary>Chứng từ ghi sổ có phát sinh trên TK tiền gửi của tài khoản ngân hàng (TK dùng chung nhiều tài khoản → chỉ chứng từ ghi đúng tài khoản ngân hàng).</summary>
    internal static async Task<List<BankRecon.BookEntry>> BookAsync(IDbConnection conn, int companyId, Bank b, DateTime from, DateTime to, IDbTransaction? tx = null)
        => (await conn.QueryAsync<BankRecon.BookEntry>($"""
            select v.id as "VoucherId", v.posting_date::timestamp as "Date", sum({AmountExpr}) as "Amount", v.voucher_no as "VoucherNo",
                   v.description as "Description", coalesce(v.partner_name, p.name) as "PartnerName"
            from ledger_entries e join vouchers v on v.id = e.voucher_id left join partners p on p.id = v.partner_id
            left join bank_accounts vb on vb.id = v.bank_account_id
            where e.company_id = @companyId and e.account = @gl and v.status = 'posted' and e.posting_date between @from::date and @to::date
              and {BankEntryFilter}
            group by v.id, v.posting_date, v.voucher_no, v.description, v.partner_name, p.name
            having sum({AmountExpr}) <> 0
            """, Args(b, new { companyId, from = from.Date, to = to.Date }), tx)).ToList();

    /// <summary>Số dư sổ của tài khoản ngân hàng đến hết ngày: theo đơn vị tài khoản (Amount) và VNĐ.</summary>
    private static async Task<(decimal Amount, decimal Vnd)> BookBalanceAsync(IDbConnection conn, int companyId, Bank b, DateTime to, IDbTransaction? tx = null)
        => await conn.QuerySingleAsync<(decimal, decimal)>($"""
            select coalesce(sum(a), 0), coalesce(sum(vnd), 0) from (
                select case when @foreign then debit_fc - credit_fc else debit - credit end as a, debit - credit as vnd
                from opening_balances where company_id = @companyId and account = @gl and (not @foreign or currency = @currency)
                union all
                select {AmountExpr}, e.debit - e.credit
                from ledger_entries e join vouchers v on v.id = e.voucher_id left join bank_accounts vb on vb.id = v.bank_account_id
                where e.company_id = @companyId and e.account = @gl and e.posting_date <= @to::date and {BankEntryFilter}
            ) x
            """, Args(b, new { companyId, to = to.Date }), tx);

    internal static async Task<HashSet<long>> MatchedVouchersAsync(IDbConnection conn, int bankId, IDbTransaction? tx = null)
        => (await conn.QueryAsync<long>("""
            select l.voucher_id from bank_statement_lines l join bank_statements s on s.id = l.statement_id
            where s.bank_account_id = @bankId and l.voucher_id is not null
            """, new { bankId }, tx)).ToHashSet();

    internal static async Task<int> AutoMatchAsync(IDbConnection conn, IDbTransaction tx, int companyId, int statementId)
    {
        var s = await conn.QuerySingleAsync<(int BankId, DateTime From, DateTime To)>(
            "select bank_account_id, from_date::timestamp, to_date::timestamp from bank_statements where id = @statementId", new { statementId }, tx);
        var bank = await BankAsync(conn, companyId, s.BankId, tx);
        var lines = (await conn.QueryAsync<BankRecon.StatementLine>("""
            select id as "Id", txn_date::timestamp as "Date", amount as "Amount", description as "Description", reference as "Reference",
                   client_reference as "ClientReference"
            from bank_statement_lines where statement_id = @statementId and voucher_id is null
            """, new { statementId }, tx)).ToList();
        if (lines.Count == 0) return 0;
        var used = await MatchedVouchersAsync(conn, s.BankId, tx);
        // Chứng từ đã xuất lệnh chi (pain.001) có thể ghi ngày sớm hơn ngày ngân hàng thực hiện → lấy rộng hơn để khớp theo EndToEndId.
        var book = (await BookAsync(conn, companyId, bank, s.From.AddDays(-BankRecon.RefDayGap), s.To.AddDays(BankRecon.MaxDayGap), tx))
            .Where(b => !used.Contains(b.VoucherId)).ToList();
        var ids = book.Select(b => b.VoucherId).ToArray();
        var refs = (await conn.QueryAsync<(long VoucherId, string Ref)>("""
            select distinct on (i.voucher_id) i.voucher_id, i.end_to_end_id from payment_order_items i join payment_orders o on o.id = i.order_id
            where i.voucher_id = any(@ids) and o.bank_account_id = @bankId order by i.voucher_id, o.id desc
            """, new { ids, bankId = s.BankId }, tx)).ToDictionary(x => x.VoucherId, x => x.Ref);
        var matches = BankRecon.AutoMatch(lines, book, refs: refs);
        foreach (var m in matches)
            await conn.ExecuteAsync("update bank_statement_lines set voucher_id = @VoucherId, match_kind = 'auto' where id = @LineId",
                new { m.VoucherId, m.LineId }, tx);
        return matches.Count;
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/bank-statements").RequireAuthorization().CompanyScope();

        g.MapGet("/template", () => Results.File(Excel.Template("Sao ke",
            ["Ngày giao dịch", "Số tham chiếu", "Diễn giải", "Ghi nợ", "Ghi có", "Số dư"],
            [["01/03/2026", "FT26060001", "CONG TY A THANH TOAN HD 0000123", "", 11_000_000m, 111_000_000m],
             ["02/03/2026", "FT26060002", "PHI CHUYEN TIEN", 11_000m, "", 110_989_000m]]), Excel.ContentType, "Mau sao ke ngan hang.xlsx"))
            .RequirePerm(Perm.VoucherView);

        g.MapGet("", async (HttpContext ctx, Db db, int? bankAccountId) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select s.id, s.bank_account_id, b.code as bank_code, b.account_no, trim(b.currency) as currency, case when c.kind = 'gold' then c.unit end as unit,
                       s.from_date, s.to_date, s.opening_balance, s.closing_balance, s.file_name,
                       s.created_at, count(l.id)::int as lines, count(l.voucher_id)::int as matched, coalesce(sum(l.amount) filter (where l.voucher_id is null), 0) as unmatched_amount
                from bank_statements s join bank_accounts b on b.id = s.bank_account_id join currencies c on c.code = b.currency
                left join bank_statement_lines l on l.statement_id = s.id
                where s.company_id = @companyId and (@bankAccountId::int is null or s.bank_account_id = @bankAccountId)
                group by s.id, b.code, b.account_no, b.currency, c.kind, c.unit order by s.to_date desc, s.id desc
                """, new { companyId = ctx.CompanyId(), bankAccountId }));
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/import", async (HttpContext ctx, Db db, OcrService ocr, int bankAccountId, IFormFile file) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var bank = await BankAsync(conn, companyId, bankAccountId);
            using var stream = file.OpenReadStream();
            var parsed = new List<(DateTime Date, string? Desc, string? Ref, string? Cp, decimal Amount, decimal? Balance, string? ClientRef)>();
            var warnings = new List<string>();
            decimal? opening = null, closing = null;
            var format = "excel";
            var lower = (file.FileName ?? "").ToLowerInvariant();
            if (!lower.EndsWith(".xlsx") && !lower.EndsWith(".xlsm"))
            {
                // Tệp chữ: sao kê XML ISO 20022 (camt.053 / .052 / .054, .xml) hoặc MT940 (.sta, .mt940, .940, .txt…); ZIP gồm nhiều tệp camt (sao kê từng ngày).
                var zip = lower.EndsWith(".zip");
                if (file.Length > (zip ? InvoiceBundle.MaxZipBytes : 10 * 1024 * 1024)) throw new ErpException(zip ? "Tệp ZIP tối đa 25 MB." : "Tệp tối đa 10 MB.");
                using var ms = new MemoryStream();
                await stream.CopyToAsync(ms);
                var bytes = ms.ToArray();
                var head = System.Text.Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 4096));
                zip |= bytes.Length > 4 && bytes[0] == 'P' && bytes[1] == 'K' && bytes[2] == 3 && bytes[3] == 4;
                Mt940.Statement st;
                if (zip)
                {
                    (st, format) = CamtZip(file.FileName ?? "sao-ke.zip", bytes, bank, warnings);
                }
                else if (lower.EndsWith(".pdf") || head.StartsWith("%PDF", StringComparison.Ordinal))
                {
                    // Sao kê PDF: bộ đọc chung theo cột số dư (PdfStatement); PDF ảnh quét → nhận dạng chữ (Tesseract trên máy chủ).
                    var lines = PdfText.Lines(bytes);
                    var scanned = false;
                    if (lines.Count == 0 && ocr.ReadPdf(bytes, 20) is string text)
                    {
                        lines = text.Split('\n').ToList();
                        scanned = true;
                    }
                    if (lines.Count == 0)
                        throw new ErpException(ocr.Available
                            ? "Không đọc được chữ trong tệp PDF (hỏng / có mật khẩu / ảnh quét mờ)."
                            : "Tệp PDF là ảnh quét (không có lớp chữ) — máy chủ chưa cài nhận dạng chữ (Tesseract); tải sao kê dạng Excel / XML / PDF bản điện tử.");
                    st = PdfStatement.Parse(lines);
                    if (st.Lines.Count == 0)
                        throw new ErpException("Không nhận ra dòng giao dịch nào trong sao kê PDF (cần dòng bắt đầu bằng ngày và có cột số dư) — "
                                               + "tải sao kê dạng Excel / XML từ ngân hàng điện tử.");
                    format = "pdf";
                    warnings.Add("Sao kê PDF đọc theo bố cục chung (ngày, số tiền theo chênh lệch số dư)" + (scanned ? " từ ảnh quét đã nhận dạng chữ" : "")
                                 + " — đối chiếu số dư đầu / cuối kỳ và vài giao dịch với bản PDF trước khi đối chiếu.");
                }
                else if (Camt053.Looks(head))
                {
                    var cm = Camt053.Parse(bytes);
                    format = cm.MessageType;
                    st = cm.Statements.Count == 1 ? cm.Statements[0]
                        : cm.Statements.FirstOrDefault(s => s.Account is string a && SameAccount(a, bank.AccountNo))
                          ?? throw new ErpException($"Tệp {cm.MessageType} có sao kê của {cm.Statements.Count} tài khoản "
                                                    + $"({string.Join(", ", cm.Statements.Select(s => s.Account ?? "?"))}), không có tài khoản {bank.Code} ({bank.AccountNo}).");
                    warnings.AddRange(cm.Warnings);
                }
                else
                {
                    using var reader = new StreamReader(new MemoryStream(bytes), System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                    var text = await reader.ReadToEndAsync();
                    if (!Mt940.Looks(text))
                        throw new ErpException("Tệp không phải sao kê Excel (.xlsx), PDF, XML ISO 20022 (camt.053 .xml) hay MT940 (.sta / .mt940 / .txt có các trường :20:, :61:…).");
                    st = Mt940.Parse(text);
                    format = "mt940";
                }
                var label = format == "mt940" ? "MT940" : format == "pdf" ? "PDF" : format;
                var bankCur = bank.Currency.Trim();
                if (st.Currency is string sc && sc != bankCur)
                    throw new ErpException($"Sao kê {label} bằng {sc}, tài khoản ngân hàng {bank.Code} theo dõi {bankCur} — chọn đúng tài khoản.");
                if (st.Account is string acc && !SameAccount(acc, bank.AccountNo))
                    warnings.Add($"Số tài khoản trên sao kê ({acc}) khác tài khoản {bank.Code} ({bank.AccountNo}) — kiểm tra đã chọn đúng tài khoản chưa.");
                warnings.AddRange(st.Warnings);
                parsed.AddRange(st.Lines.Where(l => l.Amount != 0).Select(l => (l.Date.Date, Trim(l.Description, 500), Trim(l.BankReference ?? l.Reference, 100),
                    Trim(l.Counterparty, 200), decimal.Round(l.Amount, 2), (decimal?)null, Trim(l.Reference, 100))));
                opening = st.Opening;
                closing = st.Closing;
            }
            else
            {
                var (rows, cols) = Excel.ReadCells(stream, Headers, 5000, 40);
                if (!cols.Contains("date")) throw new ErpException("Không thấy cột ngày giao dịch trong tệp sao kê.");
                if (!cols.Contains("amount") && !cols.Contains("debit") && !cols.Contains("credit"))
                    throw new ErpException("Không thấy cột số tiền (Ghi nợ / Ghi có hoặc Số tiền) trong tệp sao kê.");
                foreach (var (rowNo, c) in rows)
                {
                    var date = c["date"].Date ?? ParseDate(c["date"].Text);
                    decimal? Num(string key) => c.TryGetValue(key, out var v) ? v.Number ?? ParseNumber(v.Text) : null;
                    var amount = cols.Contains("amount") && Num("amount") is decimal a ? a : (Num("credit") ?? 0) - (Num("debit") ?? 0);
                    if (date is null && amount == 0) continue;                 // dòng trống / dòng tổng
                    if (date is null) continue;                                // dòng cộng cuối sao kê
                    if (amount == 0) continue;
                    string? T(string key) => c.TryGetValue(key, out var v) && v.Text.Length > 0 ? v.Text : null;
                    parsed.Add((date.Value, Trim(T("description"), 500), Trim(T("reference"), 100), Trim(T("counterparty"), 200), decimal.Round(amount, 2), Num("balance"), Trim(T("reference"), 100)));
                }
                if (parsed.Count > 0)
                {
                    opening = parsed[0].Balance is decimal fb ? fb - parsed[0].Amount : null;
                    closing = parsed[^1].Balance;
                }
            }
            if (parsed.Count == 0) throw new ErpException("Tệp sao kê không có dòng giao dịch nào (cần ngày và số tiền).");
            var from = parsed.Min(p => p.Date);
            var to = parsed.Max(p => p.Date);
            await using var tx = await conn.BeginTransactionAsync();
            var dup = await conn.ExecuteScalarAsync<int>("""
                select count(*) from bank_statement_lines l join bank_statements s on s.id = l.statement_id
                where s.bank_account_id = @bankAccountId and (l.txn_date, l.amount, coalesce(l.reference, '')) in (select * from unnest(@dates::date[], @amounts::numeric[], @refs::text[]))
                """, new { bankAccountId, dates = parsed.Select(p => p.Date.Date).ToArray(), amounts = parsed.Select(p => p.Amount).ToArray(),
                    refs = parsed.Select(p => p.Ref ?? "").ToArray() }, tx);
            if (dup > 0 && dup >= parsed.Count / 2)
                throw new ErpException($"Sao kê này có vẻ đã nhập rồi ({dup}/{parsed.Count} giao dịch trùng ngày, số tiền, số tham chiếu) — xoá sao kê cũ nếu muốn nhập lại.", 409);
            var sid = await conn.ExecuteScalarAsync<int>("""
                insert into bank_statements(company_id, bank_account_id, from_date, to_date, opening_balance, closing_balance, file_name, created_by)
                values (@companyId, @bankAccountId, @from, @to, @opening, @closing, @name, @u) returning id
                """, new { companyId, bankAccountId, from, to, opening, closing, name = Trim(file.FileName, 200), u = ctx.UserId() }, tx);
            var n = 0;
            foreach (var p in parsed)
                await conn.ExecuteAsync("""
                    insert into bank_statement_lines(statement_id, line_no, txn_date, description, reference, counterparty, amount, balance, client_reference)
                    values (@sid, @n, @Date, @Desc, @Ref, @Cp, @Amount, @Balance, @ClientRef)
                    """, new { sid, n = ++n, p.Date, p.Desc, p.Ref, p.Cp, p.Amount, p.Balance, p.ClientRef }, tx);
            var matched = await AutoMatchAsync(conn, tx, companyId, sid);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "import", "bank-statement", sid, $"{bank.Code}: {parsed.Count} dòng, tự khớp {matched}");
            await tx.CommitAsync();
            return Results.Ok(new { id = sid, lines = parsed.Count, matched, from, to, duplicates = dup, format, opening, closing, warnings });
        }).RequirePerm(Perm.VoucherEdit).DisableAntiforgery().RecordImport("bank-statement", ImportShape.BankStatement, fixedApply: true);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var s = await conn.QuerySingleOrDefaultAsync<(int BankId, DateTime From, DateTime To, decimal? Opening, decimal? Closing, string? FileName)>("""
                select bank_account_id, from_date::timestamp, to_date::timestamp, opening_balance, closing_balance, file_name
                from bank_statements where id = @id and company_id = @companyId
                """, new { id, companyId });
            if (s.BankId == 0) throw new ErpException("Không tìm thấy sao kê.", 404);
            var bank = await BankAsync(conn, companyId, s.BankId);
            var lines = (await conn.QueryAsync<LineRow>("""
                select l.id as "Id", l.line_no as "LineNo", l.txn_date::timestamp as "TxnDate", l.description as "Description", l.reference as "Reference",
                       l.counterparty as "Counterparty", l.amount as "Amount", l.balance as "Balance", l.voucher_id as "VoucherId", l.match_kind as "MatchKind",
                       v.voucher_no as "VoucherNo", v.voucher_type as "VoucherType"
                from bank_statement_lines l left join vouchers v on v.id = l.voucher_id
                where l.statement_id = @id order by l.line_no
                """, new { id })).ToList();
            var used = await MatchedVouchersAsync(conn, s.BankId);
            var bookInPeriod = (await BookAsync(conn, companyId, bank, s.From, s.To)).Where(b => !used.Contains(b.VoucherId)).ToList();
            var (bookBalance, bookVnd) = await BookBalanceAsync(conn, companyId, bank, s.To);
            // Gợi ý tỷ giá cho dòng chưa có chứng từ (ngoại tệ / vàng): tiền vào theo danh mục ngày giao dịch, tiền ra theo ghi sổ bình quân.
            var rateCache = new Dictionary<(DateTime, bool), decimal?>();
            async Task<decimal?> SuggestRate(DateTime date, bool inflow)
            {
                if (!bank.Foreign) return null;
                if (rateCache.TryGetValue((date, inflow), out var hit)) return hit;
                var day = await CashCountEndpoints.DayRate(conn, null, bank.Currency, date);
                var (fc, vnd) = await CashCountEndpoints.BookForeign(conn, null, companyId, bank.GlAccount, bank.Currency, date);
                return rateCache[(date, inflow)] = BankRecon.CreateRate(inflow, day, CashCount.BookRate(fc, vnd));
            }
            var rates = new Dictionary<long, decimal?>();
            foreach (var l in lines.Where(l => l.VoucherId is null)) rates[l.Id] = await SuggestRate(l.TxnDate, l.Amount > 0);
            var stmtUnmatched = lines.Where(l => l.VoucherId is null).Sum(l => l.Amount);
            var sum = BankRecon.Reconcile(bookBalance, stmtUnmatched, bookInPeriod.Sum(b => b.Amount), s.Closing);
            var partners = (await conn.QueryAsync<(int Id, string Code, string Name)>(
                "select id, code, name from partners where company_id = @companyId and is_active", new { companyId })).ToList();
            int? GuessPartner(string? text)
            {
                var t = BankRecon.Norm(text);
                if (t.Length == 0) return null;
                var hits = partners.Where(p => BankRecon.Norm(p.Name) is { Length: >= 6 } n && t.Contains(n, StringComparison.Ordinal)).ToList();
                return hits.Count == 1 ? hits[0].Id : null;
            }
            return Results.Ok(new
            {
                id, bank = new
                {
                    id = bank.Id, code = bank.Code, account_no = bank.AccountNo, bank_name = bank.BankName, gl_account = bank.GlAccount,
                    currency = bank.Currency, kind = bank.Foreign ? bank.Kind : "vnd", unit = bank.Gold ? bank.Unit : null, decimals = bank.Foreign ? Math.Min(bank.Decimals, 2) : 0,
                },
                from = s.From, to = s.To, opening_balance = s.Opening, closing_balance = s.Closing, file_name = s.FileName,
                lines = lines.Select(l => new
                {
                    id = l.Id, line_no = l.LineNo, txn_date = l.TxnDate, description = l.Description, reference = l.Reference, counterparty = l.Counterparty,
                    amount = l.Amount, balance = l.Balance, voucher_id = l.VoucherId, voucher_no = l.VoucherNo, voucher_type = l.VoucherType, match_kind = l.MatchKind,
                    suggest_account = l.VoucherId is null ? BankRecon.SuggestAccount($"{l.Description} {l.Counterparty}", l.Amount) : null,
                    suggest_partner_id = l.VoucherId is null ? GuessPartner($"{l.Description} {l.Counterparty}") : null,
                    suggest_rate = rates.GetValueOrDefault(l.Id),
                }),
                book_unmatched = bookInPeriod.OrderBy(b => b.Date).Select(b => new
                {
                    voucher_id = b.VoucherId, date = b.Date, amount = b.Amount, voucher_no = b.VoucherNo, description = b.Description, partner_name = b.PartnerName,
                }),
                summary = new
                {
                    book_balance = sum.BookBalance, book_balance_vnd = bookVnd, statement_unmatched = sum.StatementUnmatched, book_unmatched = sum.BookUnmatched,
                    statement_closing = sum.StatementClosing, difference = sum.Difference,
                    matched = lines.Count(l => l.VoucherId is not null), lines = lines.Count,
                },
            });
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/{id:int}/auto-match", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await EnsureStatement(conn, tx, ctx.CompanyId(), id);
            var n = await AutoMatchAsync(conn, tx, ctx.CompanyId(), id);
            await tx.CommitAsync();
            return Results.Ok(new { matched = n });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPost("/{id:int}/match", async (HttpContext ctx, Db db, int id, BankMatchInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var bankId = await EnsureStatement(conn, tx, companyId, id);
            var line = await conn.QuerySingleOrDefaultAsync<(long Id, decimal Amount, long? VoucherId)>(
                "select id, amount, voucher_id from bank_statement_lines where id = @LineId and statement_id = @id for update", new { i.LineId, id }, tx);
            if (line.Id == 0) throw new ErpException("Không tìm thấy dòng sao kê.", 404);
            if (line.VoucherId is not null) throw new ErpException("Dòng sao kê đã khớp — bỏ khớp trước.");
            var bank = await BankAsync(conn, companyId, bankId, tx);
            var v = await conn.QuerySingleOrDefaultAsync<(DateTime Date, decimal Amount)>("""
                select v.posting_date::timestamp,
                       coalesce(sum(case when @foreign then e.debit_fc - e.credit_fc else e.debit - e.credit end) filter (where not @foreign or e.currency = @currency), 0)
                from vouchers v left join ledger_entries e on e.voucher_id = v.id and e.account = @gl
                where v.id = @VoucherId and v.company_id = @companyId and v.status = 'posted' group by v.posting_date
                """, new { i.VoucherId, companyId, gl = bank.GlAccount, foreign = bank.Foreign, currency = bank.Currency }, tx);
            if (v.Date == default) throw new ErpException("Không tìm thấy chứng từ đã ghi sổ.", 404);
            if (v.Amount != line.Amount)
                throw new ErpException($"{(bank.Gold ? "Khối lượng" : "Số tiền")} không khớp: sao kê {bank.Fmt(line.Amount)}, chứng từ ghi TK {bank.GlAccount} {bank.Fmt(v.Amount)}.");
            if ((await MatchedVouchersAsync(conn, bankId, tx)).Contains(i.VoucherId)) throw new ErpException("Chứng từ đã khớp với dòng sao kê khác.");
            await conn.ExecuteAsync("update bank_statement_lines set voucher_id = @VoucherId, match_kind = 'manual' where id = @LineId", new { i.VoucherId, i.LineId }, tx);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/{id:int}/lines/{lineId:long}/match", async (HttpContext ctx, Db db, int id, long lineId) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await EnsureStatement(conn, tx, ctx.CompanyId(), id);
            var n = await conn.ExecuteAsync("update bank_statement_lines set voucher_id = null, match_kind = null where id = @lineId and statement_id = @id",
                new { lineId, id }, tx);
            if (n == 0) throw new ErpException("Không tìm thấy dòng sao kê.", 404);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // Lập giấy báo có (tiền vào) / báo nợ (tiền ra) ghi sổ cho các dòng sao kê chưa có chứng từ; dòng được khớp luôn với chứng từ vừa lập.
        g.MapPost("/{id:int}/create-vouchers", async (HttpContext ctx, Db db, VoucherService vouchers, int id, BankCreateInput i) =>
        {
            var companyId = ctx.CompanyId();
            var items = i.Lines ?? [];
            if (items.Count == 0) throw new ErpException("Chưa chọn dòng sao kê.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var created = (await CreateAsync(conn, tx, vouchers, companyId, ctx.UserId(), id, items))
                .Select(x => new { line_id = x.LineId, voucher_id = x.VoucherId, voucher_no = x.VoucherNo, voucher_type = x.VoucherType }).ToList();
            await tx.CommitAsync();
            return Results.Ok(new { created });
        }).RequirePerm(Perm.VoucherPost);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await EnsureStatement(conn, tx, ctx.CompanyId(), id);
            await conn.ExecuteAsync("delete from bank_statements where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "delete", "bank-statement", id, "Xoá sao kê (chứng từ đã lập giữ nguyên)");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);
    }

    /// <summary>Lập giấy báo có / báo nợ đã ghi sổ cho các dòng sao kê chưa có chứng từ và khớp luôn (màn đối chiếu và agent dùng chung).</summary>
    internal static async Task<List<(long LineId, long VoucherId, string VoucherNo, string VoucherType)>> CreateAsync(Npgsql.NpgsqlConnection conn, Npgsql.NpgsqlTransaction tx, VoucherService vouchers,
        int companyId, int userId, int id, IReadOnlyList<BankCreateLine> items)
    {
        var bankId = await EnsureStatement(conn, tx, companyId, id);
        var bank = await BankAsync(conn, companyId, bankId, tx);
        var created = new List<(long LineId, long VoucherId, string VoucherNo, string VoucherType)>();
        foreach (var it in items)
        {
            var acc = (it.Account ?? "").Trim();
            if (acc.Length == 0) throw new ErpException("Chưa nhập TK đối ứng.");
            if (acc.StartsWith("112")) throw new ErpException("TK đối ứng không được là TK tiền gửi (chuyển tiền giữa các tài khoản hãy lập giấy báo nợ / có riêng).");
            var line = await conn.QuerySingleOrDefaultAsync<(long Id, DateTime Date, decimal Amount, string? Description, string? Counterparty, long? VoucherId)>("""
                select id, txn_date::timestamp, amount, description, counterparty, voucher_id from bank_statement_lines
                where id = @LineId and statement_id = @id for update
                """, new { it.LineId, id }, tx);
            if (line.Id == 0) throw new ErpException("Không tìm thấy dòng sao kê.", 404);
            if (line.VoucherId is not null) throw new ErpException("Dòng sao kê đã có chứng từ.");
            var desc = string.IsNullOrWhiteSpace(it.Description) ? (line.Description ?? line.Counterparty ?? "Theo sao kê ngân hàng") : it.Description.Trim();
            if (desc.Length > 500) desc = desc[..500];
            var inflow = line.Amount > 0;
            var type = inflow ? "BC" : "BN";
            var amount = Math.Abs(line.Amount);
            // Ngoại tệ / vàng: chứng từ ghi nguyên tệ / khối lượng theo loại tiền tài khoản; tỷ giá gõ tay, không có thì theo mặc định.
            var rate = 1m;
            if (bank.Foreign)
            {
                if (it.Rate is <= 0m) throw new ErpException($"Dòng {line.Date:dd'/'MM}: {(bank.Gold ? "giá vàng" : "tỷ giá")} phải lớn hơn 0.");
                var (bfc, bvnd) = await CashCountEndpoints.BookForeign(conn, tx, companyId, bank.GlAccount, bank.Currency, line.Date);
                rate = it.Rate ?? BankRecon.CreateRate(inflow, await CashCountEndpoints.DayRate(conn, tx, bank.Currency, line.Date), CashCount.BookRate(bfc, bvnd))
                       ?? throw new ErpException($"Chưa có {(bank.Gold ? "giá vàng" : "tỷ giá")} {bank.Currency} ngày {line.Date:dd'/'MM'/'yyyy} — nhập ở ô tỷ giá hoặc thêm ở Tiền tệ và tỷ giá.");
            }
            var vline = inflow ? new VoucherLineInput(bank.GlAccount, acc, amount, desc, it.PartnerId, null) : new VoucherLineInput(acc, bank.GlAccount, amount, desc, it.PartnerId, null);
            var vid = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, new VoucherInput(type, null, line.Date.Date, null, it.PartnerId, null, null, null,
                desc, bank.Currency, rate, bank.Id, bank.GlAccount, 0, true, [vline]));
            await conn.ExecuteAsync("update bank_statement_lines set voucher_id = @vid, match_kind = 'created' where id = @Id", new { vid, line.Id }, tx);
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            created.Add((line.Id, vid, no!, type));
        }
        return created;
    }

    /// <summary>Chênh lệch còn lại giữa số dư sao kê và số dư sổ sau khi tính các khoản chưa khớp; null = sao kê không có số dư cuối.</summary>
    internal static async Task<decimal?> DifferenceAsync(IDbConnection conn, int companyId, int id)
    {
        var s = await conn.QuerySingleAsync<(int BankId, DateTime From, DateTime To, decimal? Closing)>(
            "select bank_account_id, from_date::timestamp, to_date::timestamp, closing_balance from bank_statements where id = @id and company_id = @companyId", new { id, companyId });
        if (s.Closing is null) return null;
        var bank = await BankAsync(conn, companyId, s.BankId);
        var used = await MatchedVouchersAsync(conn, s.BankId);
        var book = (await BookAsync(conn, companyId, bank, s.From, s.To)).Where(b => !used.Contains(b.VoucherId)).Sum(b => b.Amount);
        var open = await conn.ExecuteScalarAsync<decimal>("select coalesce(sum(amount), 0) from bank_statement_lines where statement_id = @id and voucher_id is null", new { id });
        return BankRecon.Reconcile((await BookBalanceAsync(conn, companyId, bank, s.To)).Amount, open, book, s.Closing).Difference;
    }

    private static async Task<int> EnsureStatement(IDbConnection conn, IDbTransaction tx, int companyId, int id)
        => await conn.ExecuteScalarAsync<int?>("select bank_account_id from bank_statements where id = @id and company_id = @companyId for update",
            new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy sao kê.", 404);

    private static string? Trim(string? s, int max) => s is null ? null : s.Length > max ? s[..max] : s;

    /// <summary>Số tài khoản trên sao kê (có thể kèm mã ngân hàng, IBAN, dấu gạch) và số tài khoản khai báo: so phần chữ số, chứa nhau là cùng.</summary>
    /// <summary>
    /// ZIP sao kê camt (thường một tệp mỗi ngày): giải nén an toàn (ZIP lồng, chặn ZIP bom), đọc mọi tệp XML camt, lấy sao kê của tài khoản đang nhập
    /// (tệp chỉ một sao kê không ghi số tài khoản cũng nhận), gộp theo ngày. Tệp khác / tài khoản khác bỏ qua kèm cảnh báo.
    /// </summary>
    private static (Mt940.Statement Statement, string Format) CamtZip(string name, byte[] bytes, Bank bank, List<string> warnings)
    {
        var (files, skipped) = InvoiceBundle.Expand(name.ToLowerInvariant().EndsWith(".zip") ? name : name + ".zip", bytes);
        var zipName = name.ToLowerInvariant().EndsWith(".zip") ? name : name + ".zip";
        if (files.Count == 0 && skipped.FirstOrDefault(x => x.Path == AttachmentRules.SafeName(zipName)) is { } bad)
            throw new ErpException($"Tệp {name}: {bad.Reason}.");
        var parts = new List<(string Type, Mt940.Statement Statement)>();
        var other = new SortedSet<string>(StringComparer.Ordinal);
        var ignored = skipped.Select(x => x.Path).ToList();
        foreach (var f in files)
        {
            var head = System.Text.Encoding.UTF8.GetString(f.Content, 0, Math.Min(f.Content.Length, 4096));
            if (f.Extension != "xml" || !Camt053.Looks(head)) { ignored.Add(f.Path); continue; }
            Camt053.Parsed cm;
            try
            {
                cm = Camt053.Parse(f.Content);
            }
            catch (ErpException ex)
            {
                throw new ErpException($"{f.Name}: {ex.Message}");
            }
            warnings.AddRange(cm.Warnings.Select(w => $"{f.Name}: {w}"));
            foreach (var s in cm.Statements)
                if (s.Account is null ? cm.Statements.Count == 1 : SameAccount(s.Account, bank.AccountNo)) parts.Add((cm.MessageType, s));
                else other.Add(s.Account ?? "?");
        }
        if (parts.Count == 0)
            throw new ErpException(other.Count > 0
                ? $"Tệp ZIP không có sao kê của tài khoản {bank.Code} ({bank.AccountNo}) — chỉ có tài khoản {string.Join(", ", other)}."
                : "Tệp ZIP không có tệp sao kê XML ISO 20022 (camt.053 / .052 / .054) nào.");
        if (other.Count > 0) warnings.Add($"Bỏ qua sao kê của tài khoản khác: {string.Join(", ", other)}.");
        if (ignored.Count > 0)
            warnings.Add($"Bỏ qua {ignored.Count} tệp không phải sao kê camt: {string.Join(", ", ignored.Take(5).Select(p => p[(p.LastIndexOf('/') + 1)..]))}"
                         + (ignored.Count > 5 ? "…" : "") + ".");
        var kept = Camt053.PreferFinal(parts, warnings);
        var types = parts.Where(p => kept.Any(k => ReferenceEquals(k, p.Statement))).Select(p => p.Type).Distinct().Order(StringComparer.Ordinal);
        return (Camt053.Merge(kept), $"{string.Join(" + ", types)} (ZIP {kept.Count} sao kê)");
    }

    internal static bool SameAccount(string statement, string? declared)
    {
        static string Digits(string? x) => new((x ?? "").Where(char.IsDigit).ToArray());
        var a = Digits(statement);
        var b = Digits(declared);
        return a.Length == 0 || b.Length == 0 || a.Contains(b) || b.Contains(a);
    }

    private static DateTime? ParseDate(string s)
    {
        s = (s ?? "").Trim();
        if (s.Length == 0) return null;
        var part = s.Split(' ', 'T')[0];
        string[] fmts = ["dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy", "yyyy-MM-dd", "dd/MM/yy", "d/M/yy", "dd.MM.yyyy"];
        return DateTime.TryParseExact(part, fmts, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.Date : null;
    }

    /// <summary>Số tiền dạng chữ: "1.234.567", "1,234,567", "1.234.567,50", "(1.000)" (âm).</summary>
    internal static decimal? ParseNumber(string s)
    {
        s = (s ?? "").Trim().Replace(" ", "").Replace("VND", "", StringComparison.OrdinalIgnoreCase).Replace("đ", "");
        if (s.Length == 0 || s == "-") return null;
        var neg = s.StartsWith('(') && s.EndsWith(')') || s.StartsWith('-');
        s = s.Trim('(', ')', '-', '+');
        var lastDot = s.LastIndexOf('.');
        var lastComma = s.LastIndexOf(',');
        string norm;
        if (lastDot >= 0 && lastComma >= 0) norm = lastComma > lastDot ? s.Replace(".", "").Replace(',', '.') : s.Replace(",", "");
        else if (lastComma >= 0) norm = s.Count(c => c == ',') > 1 || s.Length - lastComma == 4 ? s.Replace(",", "") : s.Replace(',', '.');
        else if (lastDot >= 0) norm = s.Count(c => c == '.') > 1 || s.Length - lastDot == 4 ? s.Replace(".", "") : s;
        else norm = s;
        return decimal.TryParse(norm, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? (neg ? -v : v) : null;
    }
}
