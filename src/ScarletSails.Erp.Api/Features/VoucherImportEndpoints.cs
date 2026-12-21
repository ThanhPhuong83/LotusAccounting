using System.Globalization;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Nhập hàng loạt phiếu thu, phiếu chi, giấy báo có, giấy báo nợ, phiếu kế toán từ Excel (mỗi dòng một dòng hạch toán, cùng số = một chứng từ).
/// Kiểm tra (apply=false) chạy đủ như lưu thật rồi huỷ; nhập (apply=true) chỉ ghi khi không có chứng từ lỗi — tất cả hoặc không gì cả.
/// </summary>
public static class VoucherImportEndpoints
{
    private const int MaxRows = 5000;

    private static readonly ImportColumn[] Columns =
    [
        new("type", "Loại chứng từ", true, "PT phiếu thu, PC phiếu chi, BC giấy báo có, BN giấy báo nợ, PK phiếu kế toán (ghi chữ \"Phiếu thu\"… cũng được)",
            ["Loại CT", "Loai chung tu"]),
        new("no", "Số chứng từ", Hint: "các dòng cùng loại + cùng số gộp thành một chứng từ nhiều dòng; để trống = mỗi dòng một chứng từ, số tự cấp",
            Aliases: ["Số CT", "So chung tu"]),
        new("date", "Ngày chứng từ", true, "dd/mm/yyyy", ["Ngày CT", "Ngày"]),
        new("posting_date", "Ngày hạch toán", Hint: "trống = ngày chứng từ", Aliases: ["Ngày HT"]),
        new("partner", "Mã đối tượng", Hint: "khách hàng, nhà cung cấp, nhân viên — bắt buộc với TK theo dõi đối tượng (131, 331, 141…)", Aliases: ["Đối tượng", "Mã KH", "Mã NCC"]),
        new("contact", "Người nộp / nhận", Hint: "người nộp tiền (phiếu thu) / người nhận tiền (phiếu chi)", Aliases: ["Người nộp", "Người nhận", "Người nộp tiền", "Người nhận tiền"]),
        new("description", "Diễn giải", Hint: "diễn giải dòng hạch toán; dòng đầu của chứng từ dùng làm lý do thu / chi", Aliases: ["Lý do", "Nội dung"]),
        new("debit", "TK Nợ", Hint: "phiếu thu: trống = 1111; giấy báo có: trống = TK của tài khoản ngân hàng", Aliases: ["Tài khoản Nợ", "Nợ"]),
        new("credit", "TK Có", Hint: "phiếu chi: trống = 1111; giấy báo nợ: trống = TK của tài khoản ngân hàng", Aliases: ["Tài khoản Có", "Có"]),
        new("amount", "Số tiền", true, "số dương; ngoại tệ thì ghi số nguyên tệ", ["Thành tiền", "Số tiền nguyên tệ"]),
        new("bank", "Tài khoản ngân hàng", Hint: "mã hoặc số tài khoản — trống thì lấy theo TK 112x đã ghi, hoặc tài khoản duy nhất của đơn vị",
            Aliases: ["TK ngân hàng", "Mã TK ngân hàng", "Số tài khoản"]),
        new("job", "Mã vụ việc", Hint: "dự án, vụ việc, hợp đồng, bộ phận", Aliases: ["Mã dự án", "Vụ việc"]),
        new("currency", "Loại tiền", Hint: "trống = VND"),
        new("rate", "Tỷ giá", Hint: "bắt buộc khi loại tiền khác VND"),
        new("vat_rate", "Thuế suất GTGT", Hint: "chỉ ở dòng thuế Nợ 133 / Có 3331: 0, 5, 8, 10", Aliases: ["Thuế suất"]),
        new("vat_base", "Giá trị chưa thuế", Hint: "dòng thuế: giá trị hàng hoá, dịch vụ chưa thuế để lên bảng kê"),
        new("expense_item", "Mã khoản mục phí", Hint: "quản trị phí — danh mục Khoản mục phí", Aliases: ["Khoản mục phí", "Mã phí"]),
        new("stat_code", "Mã thống kê", Hint: "danh mục Mã thống kê"),
    ];

    private static Dictionary<string, string[]> Headers() => Columns.ToDictionary(c => c.Key, c => (string[])[c.Title, c.Key, .. c.Aliases ?? []]);

    public sealed record ResultItem(string Rows, int Row, string Type, string? VoucherNo, DateTime? Date, string? Partner, string? Description, int Lines,
        decimal Amount, string Action, string? Message, long? VoucherId);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/voucher-import").RequireAuthorization().CompanyScope();

        g.MapGet("/template", () => Results.File(Template(), Excel.ContentType, "Mau_nhap_chung_tu.xlsx")).RequirePerm(Perm.VoucherView);

        g.MapGet("/columns", () => Results.Ok(Columns.Select(c => new { title = c.Title, required = c.Required, hint = c.Hint }))).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, VoucherService vouchers, ILoggerFactory logs, IFormFile file, bool? apply, bool? post) =>
        {
            if (post == true && !ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Bạn không có quyền ghi sổ chứng từ.", 403);
            if (file.Length > 10 * 1024 * 1024) throw new ErpException("Tệp tối đa 10 MB.");
            await using var s = file.OpenReadStream();
            var (cells, columns) = Excel.ReadCells(s, Headers(), MaxRows);
            var missing = Columns.Where(c => c.Required && !columns.Contains(c.Key)).Select(c => c.Title).ToList();
            if (missing.Count > 0) throw new ErpException($"Tệp thiếu cột: {string.Join(", ", missing)} — tải tệp mẫu để xem đúng tên cột.");
            if (cells.Count == 0) throw new ErpException("Tệp không có dòng dữ liệu nào.");

            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('voucher-import:' || @companyId))", new { companyId }, tx);

            var partners = (await conn.QueryAsync<(string Code, int Id, string Name)>(
                "select code, id, name from partners where company_id = @companyId", new { companyId }, tx))
                .ToDictionary(x => x.Code.Trim(), x => (x.Id, x.Name), StringComparer.OrdinalIgnoreCase);
            var jobs = (await conn.QueryAsync<(string Code, int Id)>("select code, id from jobs where company_id = @companyId", new { companyId }, tx))
                .ToDictionary(x => x.Code.Trim(), x => x.Id, StringComparer.OrdinalIgnoreCase);
            var expenseItems = (await conn.QueryAsync<(string Code, int Id)>("select code, id from expense_items where company_id = @companyId", new { companyId }, tx))
                .ToDictionary(x => x.Code.Trim(), x => x.Id, StringComparer.OrdinalIgnoreCase);
            var statCodes = (await conn.QueryAsync<(string Code, int Id)>("select code, id from stat_codes where company_id = @companyId", new { companyId }, tx))
                .ToDictionary(x => x.Code.Trim(), x => x.Id, StringComparer.OrdinalIgnoreCase);
            var banks = (await conn.QueryAsync<(int Id, string Code, string AccountNo, string Gl)>(
                "select id, code, account_no, gl_account from bank_accounts where company_id = @companyId and is_active", new { companyId }, tx)).ToList();

            // 1) Đọc từng dòng; dòng lỗi đọc ghi ngay kết quả lỗi.
            var items = new List<ResultItem>();
            var rows = new List<VoucherImport.Row>();
            var pendingApprovals = new List<long>();
            var duplicates = 0;
            foreach (var (rowNo, c) in cells)
            {
                try { rows.Add(ReadRow(rowNo, c)); }
                catch (ErpException e)
                {
                    items.Add(new ResultItem($"{rowNo}", rowNo, Text(c, "type") ?? "", Text(c, "no"), null, Text(c, "partner"), Text(c, "description"), 1,
                        ImportRules.Number(c.GetValueOrDefault("amount"), "Số tiền") ?? 0, "error", $"Dòng {rowNo}: {e.Message}", null));
                }
            }

            // 2) Gộp thành chứng từ, lưu từng chứng từ trong savepoint để lỗi của chứng từ này không làm hỏng các chứng từ khác.
            foreach (var grp in VoucherImport.GroupRows(rows))
            {
                var f = grp.First;
                var total = grp.Rows.Sum(r => r.Amount);
                string? partnerLabel = f.PartnerCode;
                ResultItem Fail(string msg) => new(grp.RowsLabel, f.RowNo, grp.Type, grp.No, f.Date, partnerLabel, f.Description, grp.Rows.Count, total, "error", msg, null);
                try
                {
                    if (VoucherImport.HeaderProblem(grp) is { } problem) { items.Add(Fail(problem)); continue; }
                    if (grp.No is { } no)
                    {
                        if (no.Length > 30) { items.Add(Fail($"Số chứng từ {no} dài quá 30 ký tự.")); continue; }
                        if (await conn.ExecuteScalarAsync<bool>(
                                "select exists(select 1 from vouchers where company_id = @companyId and voucher_type = @t and voucher_no = @no)",
                                new { companyId, t = grp.Type, no }, tx))
                        { items.Add(Fail($"{VoucherImport.TypeName(grp.Type)} số {no} đã có trong phần mềm.")); continue; }
                    }

                    int? Partner(string? code, int rowNo)
                    {
                        if (string.IsNullOrWhiteSpace(code)) return null;
                        return partners.TryGetValue(code.Trim(), out var p) ? p.Id : throw new ErpException($"Dòng {rowNo}: không có đối tượng mã \"{code}\".");
                    }
                    int? Job(string? code, int rowNo)
                    {
                        if (string.IsNullOrWhiteSpace(code)) return null;
                        return jobs.TryGetValue(code.Trim(), out var id) ? id : throw new ErpException($"Dòng {rowNo}: không có vụ việc mã \"{code}\".");
                    }
                    int? ExpenseItem(string? code, int rowNo)
                    {
                        if (string.IsNullOrWhiteSpace(code)) return null;
                        return expenseItems.TryGetValue(code.Trim(), out var id) ? id : throw new ErpException($"Dòng {rowNo}: không có khoản mục phí mã \"{code}\".");
                    }
                    int? StatCode(string? code, int rowNo)
                    {
                        if (string.IsNullOrWhiteSpace(code)) return null;
                        return statCodes.TryGetValue(code.Trim(), out var id) ? id : throw new ErpException($"Dòng {rowNo}: không có mã thống kê \"{code}\".");
                    }

                    var headerPartnerCode = grp.Rows.Select(r => r.PartnerCode).FirstOrDefault(p => !string.IsNullOrWhiteSpace(p));
                    var headerPartner = Partner(headerPartnerCode, f.RowNo);
                    if (headerPartner is not null) partnerLabel = $"{headerPartnerCode} — {partners[headerPartnerCode!.Trim()].Name}";
                    var cash = VoucherImport.CashAccount(grp);
                    int? bankId = null;
                    if (grp.Type is "BC" or "BN") bankId = ResolveBank(banks, grp.Rows.Select(r => r.Bank).FirstOrDefault(b => !string.IsNullOrWhiteSpace(b)), cash);

                    var lines = grp.Rows.Select(r => new VoucherLineInput(
                        grp.Type is "PT" or "BC" ? null : r.Debit?.Trim(), grp.Type is "PC" or "BN" ? null : r.Credit?.Trim(), r.Amount, r.Description,
                        Partner(r.PartnerCode, r.RowNo), Job(r.JobCode, r.RowNo), r.VatRate, r.VatBase, ExpenseItemId: ExpenseItem(r.ExpenseItemCode, r.RowNo), StatCodeId: StatCode(r.StatCode, r.RowNo))).ToList();
                    var currency = string.IsNullOrWhiteSpace(f.Currency) ? "VND" : f.Currency.Trim().ToUpperInvariant();
                    if (currency != "VND" && f.Rate is null) { items.Add(Fail($"Dòng {f.RowNo}: loại tiền {currency} cần tỷ giá.")); continue; }

                    var input = new VoucherInput(grp.Type, grp.No, f.Date, f.PostingDate, headerPartner, null, null, f.Contact, f.Description, currency, f.Rate ?? 1,
                        bankId, cash, 0, post == true, lines);

                    // Cảnh báo có thể nhập trùng (cùng loại, ngày, số tiền, đối tượng hoặc diễn giải) — vẫn cho nhập.
                    var dup = await conn.QueryFirstOrDefaultAsync<string?>("""
                        select voucher_no from vouchers
                        where company_id = @companyId and voucher_type = @t and voucher_date = @d::date and total_amount = @total
                          and (partner_id is not distinct from @headerPartner or coalesce(description, '') = coalesce(@desc, ''))
                        limit 1
                        """, new { companyId, t = grp.Type, d = f.Date, total, headerPartner, desc = f.Description?.Trim() }, tx);

                    await tx.SaveAsync("v");
                    long vid;
                    string? approvalNote;
                    try
                    {
                        vid = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, input);
                        // Quy trình duyệt: CSDL chỉ chặn lúc commit nên phải xét ở đây — bước Kiểm tra báo trước đúng dòng.
                        var gate = await ApprovalEndpoints.ImportGateAsync(conn, tx, companyId, userId, vid, post == true, apply == true, async () =>
                        {
                            await tx.RollbackAsync("v");
                            return await vouchers.SaveInTxAsync(conn, tx, companyId, userId, input with { Post = false });
                        });
                        (vid, approvalNote) = (gate.Id, gate.Note);
                        if (gate.PendingRequestId is long rq) pendingApprovals.Add(rq);
                    }
                    catch (ErpException e) { await tx.RollbackAsync("v"); items.Add(Fail(ExcelRow(e.Message, grp))); continue; }
                    catch (PostgresException e) { await tx.RollbackAsync("v"); items.Add(Fail($"Không lưu được: {e.MessageText}")); continue; }
                    await tx.ReleaseAsync("v");
                    var vno = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
                    if (dup is not null) duplicates++;
                    var notes = string.Join(" ", new[] { approvalNote, dup is null ? null : $"Có thể trùng: đã có {dup} cùng ngày, cùng số tiền." }.OfType<string>());
                    items.Add(new ResultItem(grp.RowsLabel, f.RowNo, grp.Type, vno, f.Date, partnerLabel, f.Description, grp.Rows.Count, total, "create",
                        notes.Length > 0 ? notes : null, vid));
                }
                catch (ErpException e) { items.Add(Fail(e.Message)); }
            }

            items = items.OrderBy(i => i.Row).ToList();
            var errors = items.Count(i => i.Action == "error");
            var applied = apply == true && errors == 0;
            if (applied)
            {
                await Audit.WriteAsync(conn, tx, companyId, userId, "import", "vouchers", null,
                    $"{file.FileName}: {items.Count} chứng từ{(post == true ? ", ghi sổ" : "")}{(pendingApprovals.Count > 0 ? $", {pendingApprovals.Count} chờ duyệt" : "")}");
                await tx.CommitAsync();
                // Trả kết nối trước khi gửi thông báo (tự mở kết nối, gửi thư / đẩy có thể chậm) — không giữ hai kết nối cùng lúc.
                await tx.DisposeAsync();
                await conn.DisposeAsync();
                await ApprovalEndpoints.NotifyBatchAsync(db, companyId, pendingApprovals, logs.CreateLogger("Approval"));
            }
            else await tx.RollbackAsync();
            return Results.Ok(new
            {
                applied, posted = applied && post == true, rows = cells.Count, vouchers = items.Count(i => i.Action == "create"), errors,
                warnings = duplicates, pending = pendingApprovals.Count,
                amount = items.Where(i => i.Action == "create").Sum(i => i.Amount),
                by_type = items.Where(i => i.Action == "create").GroupBy(i => i.Type).Select(x => new { type = x.Key, count = x.Count(), amount = x.Sum(i => i.Amount) }),
                items = items.Select(i => new
                {
                    rows = i.Rows, type = i.Type, voucher_no = i.VoucherNo, date = i.Date, partner = i.Partner, description = i.Description, lines = i.Lines,
                    amount = i.Amount, action = i.Action, message = i.Message, voucher_id = applied ? i.VoucherId : null,
                }),
            });
        }).RequirePerm(Perm.VoucherEdit).DisableAntiforgery().RecordImport("voucher-import", ImportShape.VoucherSet);
    }

    private static VoucherImport.Row ReadRow(int rowNo, Dictionary<string, Excel.Cell> c)
    {
        var typeText = Text(c, "type");
        var type = VoucherImport.TypeOf(typeText)
                   ?? throw new ErpException(string.IsNullOrWhiteSpace(typeText) ? "chưa ghi loại chứng từ." : $"loại chứng từ \"{typeText}\" không hợp lệ (PT, PC, BC, BN, PK).");
        var date = ImportRules.Date(c.GetValueOrDefault("date"), "Ngày chứng từ") ?? throw new ErpException("chưa ghi ngày chứng từ.");
        var amount = ImportRules.Number(c.GetValueOrDefault("amount"), "Số tiền") ?? throw new ErpException("chưa ghi số tiền.");
        if (amount <= 0) throw new ErpException("số tiền phải lớn hơn 0.");
        return new VoucherImport.Row(rowNo, type, Text(c, "no"), date.Date, ImportRules.Date(c.GetValueOrDefault("posting_date"), "Ngày hạch toán")?.Date,
            Text(c, "partner"), Text(c, "contact"), Text(c, "description"), Text(c, "debit"), Text(c, "credit"), amount, Text(c, "bank"), Text(c, "job"),
            Text(c, "currency"), ImportRules.Number(c.GetValueOrDefault("rate"), "Tỷ giá"), ImportRules.Number(c.GetValueOrDefault("vat_rate")?.Text.TrimEnd('%'), "Thuế suất"),
            ImportRules.Number(c.GetValueOrDefault("vat_base"), "Giá trị chưa thuế"), Text(c, "expense_item"), Text(c, "stat_code"));
    }

    /// <summary>Lỗi lưu chứng từ ghi "Dòng N" theo thứ tự trong chứng từ → đổi thành số dòng Excel.</summary>
    internal static string ExcelRow(string message, VoucherImport.Group g)
    {
        var m = System.Text.RegularExpressions.Regex.Match(message, @"^Dòng (\d+):");
        if (!m.Success || !int.TryParse(m.Groups[1].Value, out var n) || n < 1 || n > g.Rows.Count) return message;
        return $"Dòng {g.Rows[n - 1].RowNo}:" + message[m.Length..];
    }

    /// <summary>Chữ trong ô; ô kiểu số nguyên (1111.0, mã số) bỏ phần thập phân.</summary>
    private static string? Text(Dictionary<string, Excel.Cell> c, string key)
    {
        if (!c.TryGetValue(key, out var cell)) return null;
        if (cell.Number is decimal n && n == decimal.Truncate(n)) return ((long)n).ToString(CultureInfo.InvariantCulture);
        var t = cell.Text?.Trim();
        return string.IsNullOrEmpty(t) ? null : t;
    }

    /// <summary>Tài khoản ngân hàng: theo mã / số tài khoản ghi trong tệp; trống thì theo TK 112x (nếu chỉ một tài khoản dùng TK đó) hoặc tài khoản duy nhất.</summary>
    private static int ResolveBank(List<(int Id, string Code, string AccountNo, string Gl)> banks, string? raw, string? gl)
    {
        static string Digits(string s) => new(s.Where(char.IsLetterOrDigit).ToArray());
        if (!string.IsNullOrWhiteSpace(raw))
        {
            var key = raw.Trim();
            var hit = banks.Where(b => string.Equals(b.Code, key, StringComparison.OrdinalIgnoreCase)
                                       || string.Equals(Digits(b.AccountNo), Digits(key), StringComparison.OrdinalIgnoreCase)).ToList();
            return hit.Count == 1 ? hit[0].Id : throw new ErpException($"Không có tài khoản ngân hàng \"{raw}\" (ghi mã hoặc số tài khoản).");
        }
        var candidates = gl is null ? banks : banks.Where(b => b.Gl == gl).ToList();
        if (candidates.Count == 1) return candidates[0].Id;
        if (banks.Count == 0) throw new ErpException("Đơn vị chưa có tài khoản ngân hàng — khai báo ở Tiền › Tài khoản ngân hàng trước.");
        throw new ErpException(gl is null
            ? "Đơn vị có nhiều tài khoản ngân hàng — ghi cột Tài khoản ngân hàng (mã hoặc số tài khoản)."
            : $"TK {gl} {(candidates.Count == 0 ? "không gắn với tài khoản ngân hàng nào" : "dùng cho nhiều tài khoản ngân hàng")} — ghi cột Tài khoản ngân hàng.");
    }

    private static byte[] Template()
    {
        var titles = Columns.Select(c => c.Title).ToArray();
        object?[][] samples =
        [
            ["PT", "", "05/03/2026", "", "KH01", "Nguyễn Văn A", "Thu tiền hàng tháng 2", "1111", "131", 11_000_000m, "", "", "", "", "", ""],
            ["PC", "", "06/03/2026", "", "", "Trần Thị B", "Chi tiền điện văn phòng", "6427", "1111", 2_000_000m, "", "", "", "", "", ""],
            ["PC", "", "06/03/2026", "", "", "Trần Thị B", "Thuế GTGT tiền điện", "1331", "1111", 200_000m, "", "", "", "", 10m, 2_000_000m],
            ["BN", "UNC001", "10/03/2026", "", "NCC01", "", "Trả tiền nhà cung cấp", "331", "1121", 30_000_000m, "", "", "", "", "", ""],
            ["BN", "UNC001", "10/03/2026", "", "", "", "Phí chuyển tiền", "6427", "1121", 11_000m, "", "", "", "", "", ""],
            ["BC", "", "12/03/2026", "", "", "", "Lãi tiền gửi tháng 2", "1121", "515", 85_000m, "", "", "", "", "", ""],
            ["PK", "PK-T3-01", "31/03/2026", "", "", "", "Trích trước chi phí kiểm toán", "6428", "335", 15_000_000m, "", "", "", "", "", ""],
        ];
        var bytes = Excel.Template("Chung tu", titles, samples.Select(r => r.Select(x => x ?? (object)"").ToArray()).ToArray());
        // Trang hướng dẫn: ý nghĩa từng cột.
        using var ms = new MemoryStream(bytes);
        using var wb = new ClosedXML.Excel.XLWorkbook(ms);
        var ws = wb.Worksheet(1);
        for (var i = 0; i < Columns.Length; i++)
        {
            if (Columns[i].Required) ws.Cell(1, i + 1).Style.Fill.SetBackgroundColor(ClosedXML.Excel.XLColor.FromHtml("#D9E4C7"));
            if (Columns[i].Key is "no" or "partner" or "debit" or "credit" or "bank" or "job") ws.Column(i + 1).Style.NumberFormat.Format = "@";
        }
        var guide = wb.Worksheets.Add("Huong dan");
        guide.Cell(1, 1).SetValue("NHẬP CHỨNG TỪ THU, CHI, BÁO CÓ, BÁO NỢ, PHIẾU KẾ TOÁN").Style.Font.SetBold().Font.SetFontSize(13);
        guide.Cell(2, 1).SetValue("Mỗi dòng là một dòng hạch toán. Các dòng cùng loại và cùng số chứng từ (để liền nhau) gộp thành một chứng từ nhiều dòng; " +
                                  "để trống số thì mỗi dòng là một chứng từ, phần mềm tự cấp số. Xoá các dòng ví dụ trước khi nhập.");
        guide.Cell(3, 1).SetValue("Phiếu thu / báo có: TK Nợ là TK tiền (111x / 112x), TK Có là TK đối ứng. Phiếu chi / báo nợ: ngược lại. Bấm Kiểm tra để xem trước, " +
                                  "chỉ nhập khi không còn lỗi.");
        guide.Cell(5, 1).SetValue("Cột").Style.Font.SetBold();
        guide.Cell(5, 2).SetValue("Bắt buộc").Style.Font.SetBold();
        guide.Cell(5, 3).SetValue("Ghi chú").Style.Font.SetBold();
        for (var i = 0; i < Columns.Length; i++)
        {
            guide.Cell(6 + i, 1).SetValue(Columns[i].Title);
            guide.Cell(6 + i, 2).SetValue(Columns[i].Required ? "x" : "");
            guide.Cell(6 + i, 3).SetValue(Columns[i].Hint ?? "");
        }
        guide.Column(1).Width = 24;
        guide.Column(2).Width = 10;
        guide.Column(3).Width = 100;
        using var outMs = new MemoryStream();
        wb.SaveAs(outMs);
        return outMs.ToArray();
    }
}
