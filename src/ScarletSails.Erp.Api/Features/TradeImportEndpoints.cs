using System.Globalization;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Nhập hàng loạt hoá đơn bán, hoá đơn mua, phiếu nhập kho, phiếu xuất kho từ Excel (mỗi dòng một dòng hàng, cùng số = một chứng từ).
/// Kiểm tra (apply=false) chạy đủ như lưu thật — giá vốn, tồn kho, hạn mức nợ, thuế — rồi huỷ; nhập (apply=true) chỉ ghi khi không có chứng từ lỗi.
/// </summary>
public static class TradeImportEndpoints
{
    private const int MaxRows = 5000;

    private static readonly ImportColumn[] Columns =
    [
        new("type", "Loại chứng từ", true, "HD hoá đơn bán, MH hoá đơn mua, NK phiếu nhập kho, XK phiếu xuất kho (ghi chữ \"Hoá đơn bán\"… cũng được)", ["Loại CT"]),
        new("no", "Số chứng từ", Hint: "các dòng cùng loại + cùng số gộp thành một chứng từ nhiều dòng hàng; để trống = mỗi dòng một chứng từ, số tự cấp", Aliases: ["Số CT"]),
        new("date", "Ngày chứng từ", true, "dd/mm/yyyy", ["Ngày CT", "Ngày"]),
        new("partner", "Mã đối tượng", Hint: "mã khách hàng (bán) / nhà cung cấp (mua)", Aliases: ["Mã KH", "Mã NCC", "Đối tượng"]),
        new("invoice_series", "Ký hiệu hoá đơn", Aliases: ["Ký hiệu HĐ", "Ký hiệu"]),
        new("invoice_no", "Số hoá đơn", Aliases: ["Số HĐ"]),
        new("invoice_date", "Ngày hoá đơn", Hint: "trống = ngày chứng từ", Aliases: ["Ngày HĐ"]),
        new("header", "TK công nợ / thanh toán", Hint: "bán: trống = 131; mua: trống = 331; ghi 1111 / 1121 nếu trả ngay. Nhập kho: TK đối ứng (trống = 154); xuất kho: trống = 621",
            Aliases: ["TK công nợ", "TK thanh toán", "TK đối ứng"]),
        new("item", "Mã hàng", true, "mã mặt hàng, vật tư, dịch vụ đã có trong danh mục", ["Mã vật tư", "Mã hàng hoá"]),
        new("warehouse", "Mã kho", Hint: "trống = kho duy nhất của đơn vị (hàng dịch vụ không cần kho)", Aliases: ["Kho"]),
        new("quantity", "Số lượng", true, Aliases: ["SL"]),
        new("unit_price", "Đơn giá", Hint: "bán / mua / nhập kho: bắt buộc; xuất kho: bỏ trống (giá vốn tự tính)", Aliases: ["Giá"]),
        new("discount_rate", "Tỷ lệ chiết khấu (%)", Aliases: ["Chiết khấu (%)", "CK (%)"]),
        new("vat_rate", "Thuế suất GTGT", Hint: "0, 5, 8, 10; trống = không chịu thuế", Aliases: ["Thuế suất"]),
        new("description", "Diễn giải", Aliases: ["Nội dung"]),
        new("job", "Mã vụ việc", Aliases: ["Mã dự án", "Vụ việc"]),
        new("account", "TK hàng / doanh thu", Hint: "trống = theo mặt hàng (TK kho, doanh thu, chi phí)", Aliases: ["TK doanh thu", "TK hàng"]),
    ];

    private static Dictionary<string, string[]> Headers() => Columns.ToDictionary(c => c.Key, c => (string[])[c.Title, c.Key, .. c.Aliases ?? []]);

    private sealed record Item(int Id, string Code, string Type);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/trade-import").RequireAuthorization().CompanyScope();

        g.MapGet("/template", () => Results.File(Template(), Excel.ContentType, "Mau_nhap_hoa_don_phieu_kho.xlsx")).RequirePerm(Perm.VoucherView);
        g.MapGet("/columns", () => Results.Ok(Columns.Select(c => new { title = c.Title, required = c.Required, hint = c.Hint }))).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, TradeService trade, IFormFile file, bool? apply, bool? post) =>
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
            var canOverride = ctx.User.HasPerm(Perm.CreditOverride);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('trade-import:' || @companyId))", new { companyId }, tx);

            var partners = (await conn.QueryAsync<(string Code, int Id, string Name)>("select code, id, name from partners where company_id = @companyId", new { companyId }, tx))
                .ToDictionary(x => x.Code.Trim(), x => (x.Id, x.Name), StringComparer.OrdinalIgnoreCase);
            var items = (await conn.QueryAsync<Item>("select id as \"Id\", code as \"Code\", item_type as \"Type\" from items where company_id = @companyId", new { companyId }, tx))
                .ToDictionary(x => x.Code.Trim(), StringComparer.OrdinalIgnoreCase);
            var whs = (await conn.QueryAsync<(string Code, int Id, bool Active)>("select code, id, is_active from warehouses where company_id = @companyId", new { companyId }, tx)).ToList();
            var whByCode = whs.ToDictionary(w => w.Code.Trim(), w => w.Id, StringComparer.OrdinalIgnoreCase);
            var onlyWh = whs.Count(w => w.Active) == 1 ? whs.Single(w => w.Active).Id : (int?)null;
            var jobs = (await conn.QueryAsync<(string Code, int Id)>("select code, id from jobs where company_id = @companyId", new { companyId }, tx))
                .ToDictionary(x => x.Code.Trim(), x => x.Id, StringComparer.OrdinalIgnoreCase);

            var result = new List<VoucherImportEndpoints.ResultItem>();
            var rows = new List<TradeImport.Row>();
            foreach (var (rowNo, c) in cells)
            {
                try { rows.Add(ReadRow(rowNo, c)); }
                catch (ErpException e)
                {
                    result.Add(new($"{rowNo}", rowNo, Text(c, "type") ?? "", Text(c, "no"), null, Text(c, "partner"), Text(c, "description"), 1, 0, "error", $"Dòng {rowNo}: {e.Message}", null));
                }
            }

            foreach (var grp in TradeImport.GroupRows(rows))
            {
                var f = grp.First;
                var amount = grp.Rows.Sum(r => decimal.Round(r.Quantity * (r.UnitPrice ?? 0) * (1 - (r.DiscountRate ?? 0) / 100) * (1 + (r.VatRate ?? 0) / 100), 0));
                string? partnerLabel = f.PartnerCode;
                VoucherImportEndpoints.ResultItem Fail(string msg) => new(grp.RowsLabel, f.RowNo, grp.Type, grp.No, f.Date, partnerLabel, f.Description, grp.Rows.Count,
                    amount, "error", msg, null);
                try
                {
                    if (TradeImport.HeaderProblem(grp) is { } problem) { result.Add(Fail(problem)); continue; }
                    if (grp.No is { } no)
                    {
                        if (no.Length > 30) { result.Add(Fail($"Số chứng từ {no} dài quá 30 ký tự.")); continue; }
                        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from vouchers where company_id = @companyId and voucher_type = @t and voucher_no = @no)",
                                new { companyId, t = grp.Type, no }, tx))
                        { result.Add(Fail($"{TradeImport.TypeName(grp.Type)} số {no} đã có trong phần mềm.")); continue; }
                    }
                    var partnerCode = grp.Rows.Select(r => r.PartnerCode).FirstOrDefault(p => !string.IsNullOrWhiteSpace(p))?.Trim();
                    int? partnerId = null;
                    if (partnerCode is not null)
                    {
                        if (!partners.TryGetValue(partnerCode, out var p)) { result.Add(Fail($"Dòng {f.RowNo}: không có đối tượng mã \"{partnerCode}\".")); continue; }
                        partnerId = p.Id;
                        partnerLabel = $"{partnerCode} — {p.Name}";
                    }
                    var invNo = grp.Rows.Select(r => r.InvoiceNo).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim();
                    var invSeries = grp.Rows.Select(r => r.InvoiceSeries).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim();
                    if (invNo is not null && grp.Type is "HD" or "MH" && await conn.ExecuteScalarAsync<string?>("""
                            select voucher_no from vouchers where company_id = @companyId and voucher_type = @t and ltrim(coalesce(invoice_no, ''), '0') = ltrim(@invNo, '0')
                              and coalesce(invoice_series, '') = coalesce(@invSeries, '') and (@t = 'HD' or partner_id is not distinct from @partnerId) limit 1
                            """, new { companyId, t = grp.Type, invNo, invSeries, partnerId }, tx) is { } dupNo)
                    { result.Add(Fail($"Hoá đơn {invSeries}{(invSeries is null ? "" : "-")}{invNo} đã nhập ở chứng từ {dupNo}.")); continue; }

                    var lines = new List<TradeLineInput>();
                    foreach (var r in grp.Rows)
                    {
                        if (!items.TryGetValue(r.ItemCode.Trim(), out var it)) throw new ErpException($"Dòng {r.RowNo}: không có mặt hàng mã \"{r.ItemCode}\".");
                        int? wh = null;
                        if (it.Type != "service")
                        {
                            if (!string.IsNullOrWhiteSpace(r.WarehouseCode))
                                wh = whByCode.TryGetValue(r.WarehouseCode.Trim(), out var w) ? w : throw new ErpException($"Dòng {r.RowNo}: không có kho mã \"{r.WarehouseCode}\".");
                            else wh = onlyWh ?? throw new ErpException($"Dòng {r.RowNo}: đơn vị có nhiều kho — ghi cột Mã kho.");
                        }
                        int? job = null;
                        if (!string.IsNullOrWhiteSpace(r.JobCode))
                            job = jobs.TryGetValue(r.JobCode.Trim(), out var j) ? j : throw new ErpException($"Dòng {r.RowNo}: không có vụ việc mã \"{r.JobCode}\".");
                        lines.Add(new TradeLineInput(it.Id, wh, null, r.Description, r.Quantity, TradeImport.NeedsPrice(grp.Type) ? r.UnitPrice : null,
                            r.DiscountRate, null, grp.Type is "HD" or "MH" ? r.VatRate : null, Clean(r.Account), job, null));
                    }
                    var header = Clean(f.HeaderAccount);
                    var input = new TradeInput(grp.Type, grp.No, f.Date, f.Date, partnerId, null, null, null, f.Description, header, invSeries, invNo,
                        grp.Type is "HD" or "MH" ? (f.InvoiceDate ?? (invNo is null ? null : f.Date)) : null, null, null, 0, post == true, lines, "VND", 1,
                        CreditOverride: canOverride);

                    await tx.SaveAsync("t");
                    long vid;
                    try { vid = await trade.SaveInTxAsync(conn, tx, companyId, userId, input); }
                    catch (ErpException e) { await tx.RollbackAsync("t"); result.Add(Fail(ExcelRow(e.Message, grp))); continue; }
                    catch (PostgresException e) { await tx.RollbackAsync("t"); result.Add(Fail($"Không lưu được: {e.MessageText}")); continue; }
                    await tx.ReleaseAsync("t");
                    var v = await conn.QuerySingleAsync<(string No, decimal Total)>("select voucher_no, total_amount_vnd from vouchers where id = @vid", new { vid }, tx);
                    result.Add(new(grp.RowsLabel, f.RowNo, grp.Type, v.No, f.Date, partnerLabel, f.Description, grp.Rows.Count, v.Total, "create", null, vid));
                }
                catch (ErpException e) { result.Add(Fail(e.Message)); }
            }

            result = result.OrderBy(i => i.Row).ToList();
            var errors = result.Count(i => i.Action == "error");
            var applied = apply == true && errors == 0;
            if (applied)
            {
                await Audit.WriteAsync(conn, tx, companyId, userId, "import", "trade-vouchers", null, $"{file.FileName}: {result.Count} chứng từ{(post == true ? ", ghi sổ" : "")}");
                await tx.CommitAsync();
            }
            else await tx.RollbackAsync();
            return Results.Ok(new
            {
                applied, posted = applied && post == true, rows = cells.Count, vouchers = result.Count(i => i.Action == "create"), errors, warnings = 0,
                amount = result.Where(i => i.Action == "create").Sum(i => i.Amount),
                by_type = result.Where(i => i.Action == "create").GroupBy(i => i.Type).Select(x => new { type = x.Key, count = x.Count(), amount = x.Sum(i => i.Amount) }),
                items = result.Select(i => new
                {
                    rows = i.Rows, type = i.Type, voucher_no = i.VoucherNo, date = i.Date, partner = i.Partner, description = i.Description, lines = i.Lines,
                    amount = i.Amount, action = i.Action, message = i.Message, voucher_id = applied ? i.VoucherId : null,
                }),
            });
        }).RequirePerm(Perm.VoucherEdit).DisableAntiforgery();
    }

    private static TradeImport.Row ReadRow(int rowNo, Dictionary<string, Excel.Cell> c)
    {
        var typeText = Text(c, "type");
        var type = TradeImport.TypeOf(typeText)
                   ?? throw new ErpException(string.IsNullOrWhiteSpace(typeText) ? "chưa ghi loại chứng từ." : $"loại chứng từ \"{typeText}\" không hợp lệ (HD, MH, NK, XK).");
        var date = ImportRules.Date(c.GetValueOrDefault("date"), "Ngày chứng từ") ?? throw new ErpException("chưa ghi ngày chứng từ.");
        var item = Text(c, "item") ?? throw new ErpException("chưa ghi mã hàng.");
        var qty = ImportRules.Number(c.GetValueOrDefault("quantity"), "Số lượng") ?? throw new ErpException("chưa ghi số lượng.");
        if (qty <= 0) throw new ErpException("số lượng phải lớn hơn 0.");
        return new TradeImport.Row(rowNo, type, Text(c, "no"), date.Date, Text(c, "partner"), Text(c, "invoice_series"), Text(c, "invoice_no"),
            ImportRules.Date(c.GetValueOrDefault("invoice_date"), "Ngày hoá đơn")?.Date, Text(c, "header"), item, Text(c, "warehouse"), qty,
            ImportRules.Number(c.GetValueOrDefault("unit_price"), "Đơn giá"), ImportRules.Number(c.GetValueOrDefault("discount_rate")?.Text.TrimEnd('%'), "Chiết khấu"),
            ImportRules.Number(c.GetValueOrDefault("vat_rate")?.Text.TrimEnd('%'), "Thuế suất"), Text(c, "description"), Text(c, "job"), Text(c, "account"));
    }

    private static string ExcelRow(string message, TradeImport.Group g)
    {
        var m = System.Text.RegularExpressions.Regex.Match(message, @"^Dòng (\d+):");
        if (!m.Success || !int.TryParse(m.Groups[1].Value, out var n) || n < 1 || n > g.Rows.Count) return message;
        return $"Dòng {g.Rows[n - 1].RowNo}:" + message[m.Length..];
    }

    private static string? Text(Dictionary<string, Excel.Cell> c, string key)
    {
        if (!c.TryGetValue(key, out var cell)) return null;
        if (cell.Number is decimal n && n == decimal.Truncate(n)) return ((long)n).ToString(CultureInfo.InvariantCulture);
        var t = cell.Text?.Trim();
        return string.IsNullOrEmpty(t) ? null : t;
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static byte[] Template()
    {
        object[][] samples =
        [
            ["HD", "HD-T3-01", "05/03/2026", "KH01", "C26TAA", "15", "05/03/2026", "", "H01", "", 10m, 150_000m, "", 10m, "Bán hàng theo đơn số 7", "", ""],
            ["HD", "HD-T3-01", "05/03/2026", "KH01", "C26TAA", "15", "05/03/2026", "", "H02", "", 5m, 80_000m, 5m, 10m, "", "", ""],
            ["MH", "", "08/03/2026", "NCC01", "C26TBB", "1234", "07/03/2026", "331", "VT01", "", 100m, 25_000m, "", 8m, "Mua vật tư", "", ""],
            ["NK", "", "10/03/2026", "", "", "", "", "154", "TP01", "", 20m, 300_000m, "", "", "Nhập kho thành phẩm", "", ""],
            ["XK", "", "12/03/2026", "", "", "", "", "621", "VT01", "", 40m, "", "", "", "Xuất vật tư sản xuất", "", ""],
        ];
        var bytes = Excel.Template("Chung tu", Columns.Select(c => c.Title).ToArray(), samples);
        using var ms = new MemoryStream(bytes);
        using var wb = new ClosedXML.Excel.XLWorkbook(ms);
        var ws = wb.Worksheet(1);
        for (var i = 0; i < Columns.Length; i++)
        {
            if (Columns[i].Required) ws.Cell(1, i + 1).Style.Fill.SetBackgroundColor(ClosedXML.Excel.XLColor.FromHtml("#D9E4C7"));
            if (Columns[i].Key is "no" or "partner" or "invoice_series" or "invoice_no" or "header" or "item" or "warehouse" or "job" or "account")
                ws.Column(i + 1).Style.NumberFormat.Format = "@";
        }
        var guide = wb.Worksheets.Add("Huong dan");
        guide.Cell(1, 1).SetValue("NHẬP HOÁ ĐƠN BÁN, HOÁ ĐƠN MUA, PHIẾU NHẬP KHO, PHIẾU XUẤT KHO").Style.Font.SetBold().Font.SetFontSize(13);
        guide.Cell(2, 1).SetValue("Mỗi dòng là một dòng hàng. Các dòng cùng loại và cùng số chứng từ gộp thành một chứng từ nhiều dòng hàng; để trống số thì mỗi dòng là "
                                  + "một chứng từ, phần mềm tự cấp số. Mặt hàng, kho, đối tượng phải có sẵn trong danh mục. Xoá các dòng ví dụ trước khi nhập.");
        guide.Cell(3, 1).SetValue("Bấm Kiểm tra để xem trước: phần mềm tính đủ giá vốn, tồn kho, thuế, hạn mức nợ như khi lập tay; chỉ nhập khi không còn lỗi.");
        guide.Cell(5, 1).SetValue("Cột").Style.Font.SetBold();
        guide.Cell(5, 2).SetValue("Bắt buộc").Style.Font.SetBold();
        guide.Cell(5, 3).SetValue("Ghi chú").Style.Font.SetBold();
        for (var i = 0; i < Columns.Length; i++)
        {
            guide.Cell(6 + i, 1).SetValue(Columns[i].Title);
            guide.Cell(6 + i, 2).SetValue(Columns[i].Required ? "x" : "");
            guide.Cell(6 + i, 3).SetValue(Columns[i].Hint ?? "");
        }
        guide.Column(1).Width = 26;
        guide.Column(2).Width = 10;
        guide.Column(3).Width = 110;
        using var outMs = new MemoryStream();
        wb.SaveAs(outMs);
        return outMs.ToArray();
    }
}
