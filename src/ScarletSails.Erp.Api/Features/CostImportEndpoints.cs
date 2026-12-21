using System.Globalization;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Nhập hàng loạt chứng từ chi phí mua hàng (CP) từ Excel: mỗi dòng một khoản chi phí + chứng từ nhập được cộng chi phí; cùng số = một chứng từ
/// (xem <see cref="CostImport"/>). Kiểm tra (apply=false) lưu thật rồi huỷ — phân bổ, phần chi phí vào thẳng giá vốn của hàng đã xuất, thuế, kỳ khoá
/// như khi lập tay; nhập (apply=true) chỉ ghi khi không có chứng từ lỗi.
/// </summary>
public static class CostImportEndpoints
{
    private const int MaxRows = 5000;

    private static readonly ImportColumn[] Columns =
    [
        new("no", "Số chứng từ", Hint: "các dòng cùng số gộp thành một chứng từ chi phí (các khoản cộng lại, phân bổ chung); để trống = mỗi dòng một chứng từ, số tự cấp",
            Aliases: ["Số CT"]),
        new("date", "Ngày chứng từ", true, "dd/mm/yyyy — ngày hạch toán chi phí, không trước ngày nhập hàng", ["Ngày CT", "Ngày"]),
        new("partner", "Mã nhà cung cấp", Hint: "người bán dịch vụ (vận chuyển, bốc xếp…); trống được khi trả tiền ngay (TK 111x / 112x)",
            Aliases: ["Mã NCC", "Mã đối tượng", "Đối tượng"]),
        new("invoice_series", "Ký hiệu hoá đơn", Aliases: ["Ký hiệu HĐ", "Ký hiệu"]),
        new("invoice_no", "Số hoá đơn", Aliases: ["Số HĐ"]),
        new("invoice_date", "Ngày hoá đơn", Hint: "trống = ngày chứng từ", Aliases: ["Ngày HĐ"]),
        new("header", "TK công nợ / thanh toán", Hint: "trống = 331; ghi 1111 / 1121 nếu trả tiền ngay", Aliases: ["TK công nợ", "TK thanh toán", "TK Có"]),
        new("source_no", "Chứng từ nhập", true, "số chứng từ hoặc số hoá đơn của hoá đơn mua / phiếu nhập kho đã ghi sổ được cộng chi phí; "
                                                + "nhiều chứng từ cách nhau dấu phẩy", ["Số CT nhập", "Hoá đơn mua", "Phiếu nhập", "Chứng từ gốc"]),
        new("item", "Mã hàng", Hint: "chỉ cộng chi phí vào dòng của mặt hàng này trên chứng từ nhập; trống = mọi dòng hàng tồn kho của chứng từ",
            Aliases: ["Mã vật tư", "Mã hàng hoá"]),
        new("description", "Nội dung chi phí", Hint: "vd Cước vận chuyển, Bốc xếp", Aliases: ["Diễn giải", "Nội dung"]),
        new("amount", "Số tiền", true, "chưa thuế GTGT, theo loại tiền (VND: không có số lẻ)", ["Số tiền chưa thuế", "Tiền chi phí", "Thành tiền"]),
        new("vat_rate", "Thuế suất GTGT", Hint: "0, 5, 8, 10; trống = không chịu thuế", Aliases: ["Thuế suất"]),
        new("method", "Phân bổ theo", Hint: "giá trị (mặc định) hoặc số lượng", Aliases: ["Cách phân bổ", "Phân bổ"]),
        new("currency", "Loại tiền", Hint: "trống = VND; hoá đơn chi phí ngoại tệ (cước vận tải quốc tế…): USD, EUR…", Aliases: ["Tiền tệ", "Mã tiền"]),
        new("rate", "Tỷ giá", Hint: "trống = tỷ giá trong danh mục tại ngày chứng từ", Aliases: ["Tỷ giá quy đổi"]),
    ];

    private static Dictionary<string, string[]> Headers() => Columns.ToDictionary(c => c.Key, c => (string[])[c.Title, c.Key, .. c.Aliases ?? []]);

    /// <summary>Dòng nhập kho (hoá đơn mua / phiếu nhập đã ghi sổ, hàng tồn kho) khớp một số chứng từ / số hoá đơn.</summary>
    private sealed record Target(long Id, long VoucherId, string VoucherNo, string ItemCode, bool ByVoucherNo);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/cost-import").RequireAuthorization().CompanyScope();

        g.MapGet("/template", () => Results.File(Template(), Excel.ContentType, "Mau_nhap_chi_phi_mua_hang.xlsx")).RequirePerm(Perm.VoucherView);
        g.MapGet("/columns", () => Results.Ok(Columns.Select(c => new { title = c.Title, required = c.Required, hint = c.Hint }))).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, TradeService trade, ILoggerFactory logs, IFormFile file, bool? apply, bool? post) =>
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
            // Cùng khoá với nhập hoá đơn: chứng từ nhập nguồn không đổi giữa lúc kiểm và lúc ghi của lượt nhập.
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('trade-import:' || @companyId))", new { companyId }, tx);

            var partners = (await conn.QueryAsync<(string Code, int Id, string Name)>("select code, id, name from partners where company_id = @companyId", new { companyId }, tx))
                .ToDictionary(x => x.Code.Trim(), x => (x.Id, x.Name), StringComparer.OrdinalIgnoreCase);

            var result = new List<VoucherImportEndpoints.ResultItem>();
            var fcOf = new Dictionary<VoucherImportEndpoints.ResultItem, (string Currency, decimal Rate, decimal Amount)>(ReferenceEqualityComparer.Instance);
            var rows = new List<CostImport.Row>();
            var pendingApprovals = new List<long>();
            foreach (var (rowNo, c) in cells)
            {
                try { rows.Add(ReadRow(rowNo, c)); }
                catch (ErpException e)
                {
                    result.Add(new($"{rowNo}", rowNo, "CP", Text(c, "no"), null, Text(c, "partner"), Text(c, "description"), 1,
                        ImportRules.Number(c.GetValueOrDefault("amount"), "Số tiền") ?? 0, "error", $"Dòng {rowNo}: {e.Message}", null));
                }
            }

            foreach (var grp in CostImport.GroupRows(rows))
            {
                var f = grp.First;
                var amount = grp.Currency != "VND" ? 0 : grp.Rows.Sum(r => r.Amount + decimal.Round(r.Amount * (r.VatRate ?? 0) / 100, 0));
                string? partnerLabel = grp.Partner;
                VoucherImportEndpoints.ResultItem Fail(string msg) => new(grp.RowsLabel, f.RowNo, "CP", grp.No, f.Date, partnerLabel, f.Description, grp.Rows.Count,
                    amount, "error", msg, null);
                try
                {
                    if (CostImport.HeaderProblem(grp) is { } problem) { result.Add(Fail(problem)); continue; }
                    if (grp.No is { } no)
                    {
                        if (no.Length > 30) { result.Add(Fail($"Số chứng từ {no} dài quá 30 ký tự.")); continue; }
                        if (await conn.ExecuteScalarAsync<bool>(
                                "select exists(select 1 from vouchers where company_id = @companyId and voucher_type = 'CP' and voucher_no = @no)", new { companyId, no }, tx))
                        { result.Add(Fail($"Chi phí mua hàng số {no} đã có trong phần mềm.")); continue; }
                    }
                    int? partnerId = null;
                    if (grp.Partner is { } pc)
                    {
                        if (!partners.TryGetValue(pc, out var p)) { result.Add(Fail($"Dòng {f.RowNo}: không có đối tượng mã \"{pc}\".")); continue; }
                        partnerId = p.Id;
                        partnerLabel = $"{pc} — {p.Name}";
                    }
                    if (grp.InvoiceNo is { } invNo && await conn.ExecuteScalarAsync<string?>("""
                            select voucher_no from vouchers where company_id = @companyId and voucher_type = 'CP' and ltrim(coalesce(invoice_no, ''), '0') = ltrim(@invNo, '0')
                              and upper(trim(coalesce(invoice_series, ''))) = upper(trim(coalesce(@invSeries, ''))) and partner_id is not distinct from @partnerId limit 1
                            """, new { companyId, invNo, invSeries = grp.InvoiceSeries, partnerId }, tx) is { } dupNo)
                    { result.Add(Fail($"Hoá đơn chi phí {grp.InvoiceSeries}{(grp.InvoiceSeries is null ? "" : "-")}{invNo} đã nhập ở chứng từ {dupNo}.")); continue; }

                    // Dòng nhập được cộng chi phí: gộp theo mọi dòng Excel của chứng từ, mỗi dòng nhập một lần.
                    var targets = new List<Target>();
                    foreach (var r in grp.Rows)
                    {
                        var nos = CostImport.SplitSources(r.SourceNos);
                        if (nos.Count == 0) throw new ErpException($"Dòng {r.RowNo}: chưa ghi chứng từ nhập được cộng chi phí.");
                        foreach (var srcNo in nos)
                        {
                            var found = await TargetsAsync(conn, tx, companyId, srcNo);
                            if (found.Count == 0)
                                throw new ErpException($"Dòng {r.RowNo}: không thấy hoá đơn mua / phiếu nhập kho \"{srcNo}\" đã ghi sổ có hàng tồn kho.");
                            if (found.Select(x => x.VoucherId).Distinct().Count() > 1)
                                throw new ErpException($"Dòng {r.RowNo}: số \"{srcNo}\" khớp nhiều chứng từ ({string.Join(", ", found.Select(x => x.VoucherNo).Distinct())}) "
                                                       + "— ghi số chứng từ thay cho số hoá đơn.");
                            if (!string.IsNullOrWhiteSpace(r.ItemCode))
                            {
                                found = found.Where(x => string.Equals(x.ItemCode.Trim(), r.ItemCode.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
                                if (found.Count == 0)
                                    throw new ErpException($"Dòng {r.RowNo}: {TargetsLabel(srcNo)} không có mặt hàng mã \"{r.ItemCode}\".");
                            }
                            targets.AddRange(found.Where(x => targets.All(t => t.Id != x.Id)));
                        }
                    }
                    if (targets.Count > 500) { result.Add(Fail($"Dòng {f.RowNo}: một chứng từ chi phí cộng vào tối đa 500 dòng nhập (đang {targets.Count}).")); continue; }

                    // Chi phí ngoại tệ: tỷ giá ghi ở tệp, trống = tỷ giá trong danh mục tại ngày chứng từ.
                    var currency = grp.Currency;
                    decimal rate = 1;
                    if (currency != "VND")
                    {
                        if (grp.Rate is decimal gr) rate = gr;
                        else if (await CashCountEndpoints.DayRate(conn, tx, currency, f.Date) is decimal dr) rate = dr;
                        else { result.Add(Fail($"Dòng {f.RowNo}: chưa có tỷ giá {currency} đến ngày {f.Date:dd'/'MM'/'yyyy} — ghi cột Tỷ giá hoặc khai ở danh mục Tỷ giá.")); continue; }
                    }

                    var sourceList = string.Join(", ", targets.Select(t => t.VoucherNo).Distinct());
                    var description = f.Description is { } d && grp.Rows.Count == 1 ? d : $"Chi phí mua hàng — {sourceList}";
                    if (description.Length > 500) description = description[..500];
                    var costs = grp.Rows.Select(r => new TradeCostInput(r.Description ?? "Chi phí mua hàng", null, partnerId, r.Amount, r.VatRate)).ToList();
                    var lines = targets.Select(t => new TradeLineInput(0, null, null, null, 0, null, null, null, null, null, null, null, t.Id)).ToList();
                    var input = new TradeInput("CP", grp.No, f.Date, f.Date, partnerId, null, null, null, description, grp.HeaderAccount, grp.InvoiceSeries, grp.InvoiceNo,
                        grp.InvoiceNo is null ? null : grp.InvoiceDate ?? f.Date, null, null, 0, post == true, lines, currency, rate, grp.Method ?? "value", costs);

                    await tx.SaveAsync("c");
                    long vid;
                    string? approvalNote;
                    try
                    {
                        vid = await trade.SaveInTxAsync(conn, tx, companyId, userId, input);
                        // Quy trình duyệt: CSDL chỉ chặn lúc commit nên phải xét ở đây — bước Kiểm tra báo trước đúng dòng.
                        var gate = await ApprovalEndpoints.ImportGateAsync(conn, tx, companyId, userId, vid, post == true, apply == true, async () =>
                        {
                            await tx.RollbackAsync("c");
                            return await trade.SaveInTxAsync(conn, tx, companyId, userId, input with { Post = false });
                        });
                        (vid, approvalNote) = (gate.Id, gate.Note);
                        if (gate.PendingRequestId is long rq) pendingApprovals.Add(rq);
                    }
                    catch (ErpException e) { await tx.RollbackAsync("c"); result.Add(Fail(CostRow(e.Message, grp))); continue; }
                    catch (PostgresException e) { await tx.RollbackAsync("c"); result.Add(Fail($"Không lưu được: {e.MessageText}")); continue; }
                    await tx.ReleaseAsync("c");
                    var v = await conn.QuerySingleAsync<(string No, decimal Total, decimal TotalFc)>(
                        "select voucher_no, total_amount_vnd, total_amount from vouchers where id = @vid", new { vid }, tx);
                    var how = (grp.Method ?? "value") == "quantity" ? "theo số lượng" : "theo giá trị";
                    var made = new VoucherImportEndpoints.ResultItem(grp.RowsLabel, f.RowNo, "CP", v.No, f.Date, partnerLabel,
                        $"{description} → {targets.Count} dòng nhập ({sourceList}), {how}", targets.Count, v.Total, "create", approvalNote, vid);
                    result.Add(made);
                    if (currency != "VND") fcOf[made] = (currency, rate, v.TotalFc);
                }
                catch (ErpException e) { result.Add(Fail(e.Message)); }
            }

            result = result.OrderBy(i => i.Row).ToList();
            var errors = result.Count(i => i.Action == "error");
            var applied = apply == true && errors == 0;
            if (applied)
            {
                await Audit.WriteAsync(conn, tx, companyId, userId, "import", "purchase-costs", null,
                    $"{file.FileName}: {result.Count} chứng từ chi phí mua{(post == true ? ", ghi sổ" : "")}{(pendingApprovals.Count > 0 ? $", {pendingApprovals.Count} chờ duyệt" : "")}");
                await tx.CommitAsync();
                // Trả kết nối trước khi gửi thông báo (tự mở kết nối, gửi thư / đẩy có thể chậm) — không giữ hai kết nối cùng lúc.
                await tx.DisposeAsync();
                await conn.DisposeAsync();
                await ApprovalEndpoints.NotifyBatchAsync(db, companyId, pendingApprovals, logs.CreateLogger("Approval"));
            }
            else await tx.RollbackAsync();
            var created = result.Where(i => i.Action == "create").ToList();
            return Results.Ok(new
            {
                applied, posted = applied && post == true, rows = cells.Count, vouchers = created.Count, errors, warnings = 0, pending = pendingApprovals.Count, amount = created.Sum(i => i.Amount),
                by_type = created.GroupBy(i => i.Type).Select(x => new { type = x.Key, count = x.Count(), amount = x.Sum(i => i.Amount) }),
                items = result.Select(i => new
                {
                    rows = i.Rows, type = i.Type, voucher_no = i.VoucherNo, date = i.Date, partner = i.Partner, description = i.Description, lines = i.Lines,
                    amount = i.Amount, action = i.Action, message = i.Message, voucher_id = applied ? i.VoucherId : null,
                    currency = fcOf.TryGetValue(i, out var x) ? x.Currency : null, rate = fcOf.TryGetValue(i, out var y) ? y.Rate : (decimal?)null,
                    amount_fc = fcOf.TryGetValue(i, out var z) ? z.Amount : (decimal?)null,
                }),
            });
        }).RequirePerm(Perm.VoucherEdit).DisableAntiforgery().RecordImport("cost-import", ImportShape.VoucherSet);
    }

    /// <summary>
    /// Dòng hàng tồn kho của hoá đơn mua / phiếu nhập kho đã ghi sổ theo số chứng từ, hoặc số hoá đơn (hoá đơn mua); khớp số chứng từ thì bỏ các dòng chỉ khớp số hoá đơn.
    /// </summary>
    private static async Task<List<Target>> TargetsAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, string no)
    {
        var found = (await conn.QueryAsync<Target>("""
            select t.id as "Id", v.id as "VoucherId", v.voucher_no as "VoucherNo", i.code as "ItemCode", upper(v.voucher_no) = upper(@no) as "ByVoucherNo"
            from trade_lines t join vouchers v on v.id = t.voucher_id join items i on i.id = t.item_id
            where v.company_id = @companyId and v.voucher_type in ('MH', 'NK') and v.status = 'posted' and i.item_type <> 'service'
              and (upper(v.voucher_no) = upper(@no) or (v.voucher_type = 'MH' and coalesce(v.invoice_no, '') <> '' and ltrim(v.invoice_no, '0') = ltrim(@no, '0')))
            order by v.voucher_date, v.voucher_no, t.line_no
            """, new { companyId, no }, tx)).ToList();
        return found.Any(x => x.ByVoucherNo) ? found.Where(x => x.ByVoucherNo).ToList() : found;
    }

    private static string TargetsLabel(string no) => $"chứng từ nhập \"{no}\"";

    /// <summary>
    /// Lỗi khi lưu: "Chi phí mua dòng n" (n = khoản chi phí) → dòng Excel của khoản đó; "Dòng n" (n = dòng nhập trong chứng từ, không phải dòng Excel) →
    /// bỏ số đó, chứng từ một dòng Excel thì ghi dòng Excel (chứng từ nhiều dòng: kết quả đã nêu các dòng).
    /// </summary>
    private static string CostRow(string message, CostImport.Group g)
    {
        var m = System.Text.RegularExpressions.Regex.Match(message, @"^Chi phí mua dòng (\d+):\s*");
        if (m.Success && int.TryParse(m.Groups[1].Value, out var n) && n >= 1 && n <= g.Rows.Count) return $"Dòng {g.Rows[n - 1].RowNo}: " + message[m.Length..];
        var plain = System.Text.RegularExpressions.Regex.Replace(message, @"^Dòng \d+:\s*", "");
        return g.Rows.Count == 1 ? $"Dòng {g.First.RowNo}: {plain}" : plain;
    }

    private static CostImport.Row ReadRow(int rowNo, Dictionary<string, Excel.Cell> c)
    {
        var date = ImportRules.Date(c.GetValueOrDefault("date"), "Ngày chứng từ") ?? throw new ErpException("chưa ghi ngày chứng từ.");
        var src = Text(c, "source_no") ?? throw new ErpException("chưa ghi chứng từ nhập được cộng chi phí.");
        var amount = ImportRules.Number(c.GetValueOrDefault("amount"), "Số tiền") ?? throw new ErpException("chưa ghi số tiền.");
        var currency = Text(c, "currency")?.ToUpperInvariant();
        var foreign = currency is not null && currency != "VND";
        // Ngoại tệ: số lẻ theo loại tiền kiểm khi lưu chứng từ.
        if (amount <= 0 || !foreign && decimal.Round(amount, 0) != amount) throw new ErpException("số tiền chi phí (VND) phải lớn hơn 0, không có số lẻ.");
        var vat = ImportRules.Number(c.GetValueOrDefault("vat_rate")?.Text.TrimEnd('%'), "Thuế suất");
        if (vat is decimal vr && !VoucherRules.VatRates.Contains(vr)) throw new ErpException("thuế suất GTGT phải là 0, 5, 8 hoặc 10 (trống = không chịu thuế).");
        return new CostImport.Row(rowNo, Text(c, "no"), date.Date, Text(c, "partner"), Text(c, "invoice_series"), Text(c, "invoice_no"),
            ImportRules.Date(c.GetValueOrDefault("invoice_date"), "Ngày hoá đơn")?.Date, Text(c, "header"), src, Text(c, "item"), Text(c, "description"),
            amount, vat, CostImport.MethodOf(Text(c, "method")), currency, ImportRules.Number(c.GetValueOrDefault("rate"), "Tỷ giá"));
    }

    private static string? Text(Dictionary<string, Excel.Cell> c, string key)
    {
        if (!c.TryGetValue(key, out var cell)) return null;
        if (cell.Number is decimal n && n == decimal.Truncate(n)) return ((long)n).ToString(CultureInfo.InvariantCulture);
        var t = cell.Text?.Trim();
        return string.IsNullOrEmpty(t) ? null : t;
    }

    private static byte[] Template()
    {
        // no, date, partner, invoice_series, invoice_no, invoice_date, header, source_no, item, description, amount, vat_rate, method, currency, rate
        object[][] samples =
        [
            ["CP-T3-01", "12/03/2026", "VT01", "C26TVV", "456", "12/03/2026", "", "MH00015", "", "Cước vận chuyển lô hàng tháng 3", 2_400_000m, 8m, "giá trị"],
            ["CP-T3-01", "12/03/2026", "VT01", "C26TVV", "456", "12/03/2026", "", "MH00015", "", "Bốc xếp", 600_000m, 8m, "giá trị"],
            ["", "15/03/2026", "", "", "", "", "1111", "NK00008, NK00009", "", "Phí kiểm định", 1_000_000m, "", "số lượng"],
            ["", "20/03/2026", "BH01", "C26TBH", "78", "20/03/2026", "331", "1234", "VT05", "Bảo hiểm hàng hoá — chỉ mặt hàng VT05", 350_000m, 0m, ""],
            ["", "22/03/2026", "FW01", "", "INV-2026-031", "21/03/2026", "331", "MH00015", "", "Cước tàu biển quốc tế (USD)", 1_250.50m, "", "giá trị", "USD", 25_400m],
        ];
        var bytes = Excel.Template("Chi phi mua", Columns.Select(c => c.Title).ToArray(), samples);
        using var ms = new MemoryStream(bytes);
        using var wb = new ClosedXML.Excel.XLWorkbook(ms);
        var ws = wb.Worksheet(1);
        for (var i = 0; i < Columns.Length; i++)
        {
            if (Columns[i].Required) ws.Cell(1, i + 1).Style.Fill.SetBackgroundColor(ClosedXML.Excel.XLColor.FromHtml("#D9E4C7"));
            if (Columns[i].Key is "no" or "partner" or "invoice_series" or "invoice_no" or "header" or "source_no" or "item" or "currency")
                ws.Column(i + 1).Style.NumberFormat.Format = "@";
        }
        var guide = wb.Worksheets.Add("Huong dan");
        guide.Cell(1, 1).SetValue("NHẬP CHỨNG TỪ CHI PHÍ MUA HÀNG (VẬN CHUYỂN, BỐC XẾP, BẢO HIỂM… CÓ HOÁ ĐƠN RIÊNG)").Style.Font.SetBold().Font.SetFontSize(13);
        guide.Cell(2, 1).SetValue("Mỗi dòng là một khoản chi phí (số tiền chưa thuế + thuế suất) và chứng từ nhập được cộng chi phí: số chứng từ hoặc số hoá đơn của hoá đơn "
                                  + "mua / phiếu nhập kho đã ghi sổ (nhiều chứng từ cách nhau dấu phẩy). Các dòng cùng số chứng từ gộp thành một chứng từ chi phí: "
                                  + "các khoản cộng lại rồi phân bổ chung cho mọi dòng nhập đã ghi — theo giá trị nhập (mặc định) hoặc theo số lượng.");
        guide.Cell(3, 1).SetValue("Ghi Mã hàng để chỉ cộng vào dòng của mặt hàng đó. Hàng của dòng nhập đã xuất trước ngày chi phí: phần chi phí tương ứng vào thẳng giá vốn "
                                  + "(TK 632), phần còn tồn vào giá trị kho — như khi lập tay. Ngày chứng từ chi phí không được trước ngày nhập hàng. Xoá các dòng ví dụ trước khi nhập.");
        guide.Cell(4, 1).SetValue("Hoá đơn chi phí bằng ngoại tệ (cước vận tải quốc tế, phí giám định của người bán nước ngoài…): ghi Loại tiền và số tiền theo nguyên tệ; "
                                  + "Tỷ giá trống = tỷ giá trong danh mục tại ngày chứng từ. Công nợ nhà cung cấp theo nguyên tệ, giá trị phân bổ vào kho theo VND quy đổi.");
        guide.Cell(5, 1).SetValue("Bấm Kiểm tra để xem trước: phần mềm lưu thử đủ như lập tay (phân bổ, thuế, kỳ khoá sổ, hoá đơn chi phí trùng) rồi huỷ; chỉ nhập khi không còn lỗi.");
        guide.Cell(7, 1).SetValue("Cột").Style.Font.SetBold();
        guide.Cell(7, 2).SetValue("Bắt buộc").Style.Font.SetBold();
        guide.Cell(7, 3).SetValue("Ghi chú").Style.Font.SetBold();
        for (var i = 0; i < Columns.Length; i++)
        {
            guide.Cell(8 + i, 1).SetValue(Columns[i].Title);
            guide.Cell(8 + i, 2).SetValue(Columns[i].Required ? "x" : "");
            guide.Cell(8 + i, 3).SetValue(Columns[i].Hint ?? "");
        }
        guide.Column(1).Width = 26;
        guide.Column(2).Width = 10;
        guide.Column(3).Width = 120;
        using var outMs = new MemoryStream();
        wb.SaveAs(outMs);
        return outMs.ToArray();
    }
}
