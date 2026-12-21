using System.Globalization;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Nhập hàng loạt hoá đơn bán, hoá đơn mua, hàng bán trả lại, trả lại hàng mua, phiếu nhập / xuất / chuyển kho từ Excel (mỗi dòng một dòng hàng,
/// cùng số = một chứng từ). Hoá đơn và hàng trả lại lập được bằng ngoại tệ; hàng trả lại chỉ ra chứng từ gốc; hàng đích danh tự chia lô nhập trước xuất trước.
/// Hoá đơn mua: dòng ghi "Chi phí mua (VND)" thay cho mã hàng là chi phí mua của hoá đơn cùng số (TK Có riêng) — phân bổ vào giá kho.
/// Kiểm tra (apply=false) chạy đủ như lưu thật — giá vốn, tồn kho, lô, hạn mức nợ, thuế, quy trình duyệt — rồi huỷ; nhập (apply=true) chỉ ghi khi không có
/// chứng từ lỗi. Hoá đơn mua, phiếu nhập kho có mã hàng chưa khai không phải lỗi: lưu vào danh sách Chờ mã hàng (251), chưa lập chứng từ. Ghi sổ luôn mà chứng từ cần duyệt: quy trình bật tự gửi duyệt → lưu nháp và gửi duyệt; không bật → dòng báo lỗi ngay ở bước Kiểm tra.
/// </summary>
public static class TradeImportEndpoints
{
    private const int MaxRows = 5000;

    private static readonly ImportColumn[] Columns =
    [
        new("type", "Loại chứng từ", true, "HD hoá đơn bán, MH hoá đơn mua, TL hàng bán bị trả lại, TM trả lại hàng mua, NK phiếu nhập kho, XK phiếu xuất kho, "
                                           + "CK phiếu chuyển kho (ghi chữ \"Hoá đơn bán\", \"Chuyển kho\"… cũng được)", ["Loại CT"]),
        new("no", "Số chứng từ", Hint: "các dòng cùng loại + cùng số gộp thành một chứng từ nhiều dòng hàng; để trống = mỗi dòng một chứng từ, số tự cấp", Aliases: ["Số CT"]),
        new("date", "Ngày chứng từ", true, "dd/mm/yyyy", ["Ngày CT", "Ngày"]),
        new("partner", "Mã đối tượng", Hint: "mã khách hàng (bán, hàng bán trả lại) / nhà cung cấp (mua, trả lại hàng mua); hàng trả lại có chứng từ gốc: trống = đối tượng của chứng từ gốc",
            Aliases: ["Mã KH", "Mã NCC", "Đối tượng"]),
        new("invoice_series", "Ký hiệu hoá đơn", Aliases: ["Ký hiệu HĐ", "Ký hiệu"]),
        new("invoice_no", "Số hoá đơn", Aliases: ["Số HĐ"]),
        new("invoice_date", "Ngày hoá đơn", Hint: "trống = ngày chứng từ", Aliases: ["Ngày HĐ"]),
        new("header", "TK công nợ / thanh toán", Hint: "bán, hàng bán trả lại: trống = 131; mua, trả lại hàng mua: trống = 331; ghi 1111 / 1121 nếu thu / trả tiền ngay. "
                                                       + "Nhập kho: TK đối ứng (trống = 154); xuất kho: trống = 621; chuyển kho: bỏ trống",
            Aliases: ["TK công nợ", "TK thanh toán", "TK đối ứng"]),
        new("currency", "Loại tiền", Hint: "trống = VND (hàng trả lại có chứng từ gốc: trống = loại tiền của chứng từ gốc); ngoại tệ chỉ dùng cho HD, MH, TL, TM",
            Aliases: ["Mã tiền tệ", "Tiền tệ"]),
        new("rate", "Tỷ giá", Hint: "trống = tỷ giá của chứng từ gốc (hàng trả lại) hoặc tỷ giá trong danh mục tại ngày chứng từ", Aliases: ["Tỷ giá quy đổi"]),
        new("source_no", "Chứng từ gốc", Hint: "TL: số chứng từ hoặc số hoá đơn bán gốc; TM: số chứng từ hoặc số hoá đơn mua gốc — lấy giá vốn / giá nhập gốc, "
                                                + "đơn giá, thuế suất, kho gốc khi để trống", Aliases: ["Số CT gốc", "Hoá đơn gốc", "Số HĐ gốc"]),
        new("item", "Mã hàng", true, "mã mặt hàng, vật tư, dịch vụ đã có trong danh mục", ["Mã vật tư", "Mã hàng hoá"]),
        new("warehouse", "Mã kho", Hint: "trống = kho duy nhất của đơn vị (hàng dịch vụ không cần kho); chuyển kho: kho xuất", Aliases: ["Kho", "Kho xuất"]),
        new("to_warehouse", "Mã kho nhận", Hint: "chỉ phiếu chuyển kho (bắt buộc)", Aliases: ["Kho nhận", "Kho đến"]),
        new("lot", "Lô xuất", Hint: "hàng tính giá đích danh: số chứng từ nhập của lô (hoặc số lô tồn đầu kỳ); trống = tự lấy lô hạn dùng sớm trước rồi nhập trước còn ở kho (bán hàng bỏ qua lô hết hạn, đang thu hồi)",
            Aliases: ["Lô", "Số lô"]),
        new("quantity", "Số lượng", true, Aliases: ["SL"]),
        new("unit_price", "Đơn giá", Hint: "theo loại tiền của chứng từ. Bán / mua / nhập kho: bắt buộc; hàng trả lại: trống = đơn giá gốc; xuất, chuyển kho: bỏ trống (giá vốn tự tính)",
            Aliases: ["Giá"]),
        new("discount_rate", "Tỷ lệ chiết khấu (%)", Aliases: ["Chiết khấu (%)", "CK (%)"]),
        new("vat_rate", "Thuế suất GTGT", Hint: "0, 5, 8, 10; trống = không chịu thuế (hàng trả lại có chứng từ gốc: trống = thuế suất gốc)", Aliases: ["Thuế suất"]),
        new("description", "Diễn giải", Aliases: ["Nội dung"]),
        new("job", "Mã vụ việc", Aliases: ["Mã dự án", "Vụ việc"]),
        new("account", "TK hàng / doanh thu", Hint: "trống = theo mặt hàng (TK kho, doanh thu, chi phí)", Aliases: ["TK doanh thu", "TK hàng"]),
        new("cost_amount", "Chi phí mua (VND)", Hint: "chỉ hoá đơn mua: dòng chi phí mua (vận chuyển, bốc xếp… không có hoá đơn riêng) của hoá đơn cùng số — bỏ trống Mã hàng, "
                                                       + "Số lượng, Đơn giá; số tiền VND kể cả hoá đơn ngoại tệ; phân bổ vào giá kho các dòng hàng",
            Aliases: ["Chi phí mua", "Chi phí"]),
        new("cost_account", "TK Có chi phí", Hint: "dòng chi phí mua: 1111 trả tiền mặt, 1121 chuyển khoản, 331 nợ đơn vị vận chuyển…", Aliases: ["TK chi phí"]),
        new("cost_partner", "Đối tượng chi phí", Hint: "dòng chi phí mua: mã đối tượng nhận tiền khi TK Có theo dõi theo đối tượng (vd 331 đơn vị vận chuyển); trống = nhà cung cấp của hoá đơn",
            Aliases: ["Mã đối tượng chi phí"]),
        new("cost_method", "Phân bổ chi phí", Hint: "giá trị (trống) hoặc số lượng — ghi ở một dòng của chứng từ", Aliases: ["Cách phân bổ"]),
        new("expiry", "Hạn dùng", Hint: "hoá đơn mua, phiếu nhập kho của mặt hàng theo dõi hạn dùng: hạn dùng của lô (bắt buộc); cột Lô xuất khi đó là số lô nhập",
            Aliases: ["HSD", "Hạn sử dụng", "Ngày hết hạn"]),
        new("cost_fc", "Chi phí theo loại tiền HĐ", Hint: "x = số tiền Chi phí mua ghi theo loại tiền của hoá đơn mua ngoại tệ (quy đổi theo tỷ giá hoá đơn); trống = VND",
            Aliases: ["Chi phí ngoại tệ"]),
        new("stat_code", "Mã thống kê", Hint: "mã trong danh mục Mã thống kê — mang xuống mọi bút toán của dòng hàng; trống = không mã", Aliases: ["Thống kê"]),
        new("bin", "Vị trí", Hint: "mã vị trí (ngăn / kệ) trong kho của dòng — nhập: nơi để hàng, xuất / chuyển kho: nơi lấy hàng; kho bắt buộc ghi vị trí thì phải có",
            Aliases: ["Mã vị trí", "Ngăn kệ"]),
        new("to_bin", "Vị trí kho nhận", Hint: "chỉ phiếu chuyển kho: mã vị trí ở kho nhận", Aliases: ["Vị trí nhận"]),
        new("serials", "Serial", Hint: "mặt hàng theo dõi serial: các số serial của dòng, cách nhau bởi dấu phẩy / chấm phẩy / xuống dòng — ghi sổ cần đủ số serial "
                                       + "bằng số lượng; nhập kho: serial mới, xuất / chuyển / trả lại: serial đang có", Aliases: ["Số serial", "Danh sách serial"]),
    ];

    private static Dictionary<string, string[]> Headers() => Columns.ToDictionary(c => c.Key, c => (string[])[c.Title, c.Key, .. c.Aliases ?? []]);

    private sealed record Item(int Id, string Code, string Type, string Method);

    /// <summary>Dòng hoá đơn gốc của hàng trả lại: còn được trả bao nhiêu, giá, thuế, kho, công nợ của chứng từ gốc.</summary>
    private sealed record SourceLine(long Id, string VoucherNo, int? PartnerId, string Currency, decimal Rate, string? HeaderAccount, int? WarehouseId,
        decimal UnitPrice, decimal DiscountRate, decimal? VatRate, decimal Remaining, bool ByVoucherNo);

    /// <summary>Kết quả ngoại tệ của chứng từ (bảng xem trước hiện cột nguyên tệ).</summary>
    internal sealed record Fc(string Currency, decimal Rate, decimal Amount);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/trade-import").RequireAuthorization().CompanyScope();
        TradeImportParkedEndpoints.Map(g);

        g.MapGet("/template", () => Results.File(Template(), Excel.ContentType, "Mau_nhap_hoa_don_phieu_kho.xlsx")).RequirePerm(Perm.VoucherView);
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
            var canOverride = ctx.User.HasPerm(Perm.CreditOverride);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('trade-import:' || @companyId))", new { companyId }, tx);

            var result = new List<VoucherImportEndpoints.ResultItem>();
            var rows = new List<TradeImport.Row>();
            foreach (var (rowNo, c) in cells)
            {
                try { rows.Add(ReadRow(rowNo, c)); }
                catch (ErpException e)
                {
                    result.Add(new($"{rowNo}", rowNo, TradeImport.TypeOf(Text(c, "type")) ?? Text(c, "type") ?? "", Text(c, "no"), null, Text(c, "partner"),
                        Text(c, "description"), 1, 0, "error", $"Dòng {rowNo}: {e.Message}", null));
                }
            }

            var batch = await ProcessAsync(conn, tx, trade, companyId, userId, canOverride, apply == true, post == true, TradeImport.GroupRows(rows));
            result.AddRange(batch.Done.Select(x => x.Item));
            var (fcOf, pendingApprovals) = (batch.FcOf, batch.Pending);

            result = result.OrderBy(i => i.Row).ToList();
            var errors = result.Count(i => i.Action == "error");
            var waiting = result.Count(i => i.Action == WaitAction);
            var applied = apply == true && errors == 0;
            if (applied)
            {
                foreach (var (grp, _) in batch.Done.Where(x => x.Item.Action == WaitAction))
                    await TradeImportParkedEndpoints.SaveAsync(conn, tx, companyId, userId, grp, file.FileName);
                await Audit.WriteAsync(conn, tx, companyId, userId, "import", "trade-vouchers", null, $"{file.FileName}: {result.Count - waiting} chứng từ{(post == true ? ", ghi sổ" : "")}"
                    + (pendingApprovals.Count > 0 ? $", {pendingApprovals.Count} chờ duyệt" : "")
                    + (waiting > 0 ? $", {waiting} chờ mã hàng" : ""));
                await tx.CommitAsync();
                // Trả kết nối trước khi gửi thông báo (tự mở kết nối, gửi thư / đẩy có thể chậm) — không giữ hai kết nối cùng lúc.
                await tx.DisposeAsync();
                await conn.DisposeAsync();
                await ApprovalEndpoints.NotifyBatchAsync(db, companyId, pendingApprovals, logs.CreateLogger("Approval"));
            }
            else await tx.RollbackAsync();
            return Results.Ok(new
            {
                applied, posted = applied && post == true, rows = cells.Count, vouchers = result.Count(i => i.Action == "create"), errors, warnings = 0, waiting,
                pending = pendingApprovals.Count,
                amount = result.Where(i => i.Action == "create").Sum(i => i.Amount),
                by_type = result.Where(i => i.Action == "create").GroupBy(i => i.Type).Select(x => new { type = x.Key, count = x.Count(), amount = x.Sum(i => i.Amount) }),
                items = result.Select(i => new
                {
                    rows = i.Rows, type = i.Type, voucher_no = i.VoucherNo, date = i.Date, partner = i.Partner, description = i.Description, lines = i.Lines,
                    amount = i.Amount, action = i.Action, message = i.Message, voucher_id = applied ? i.VoucherId : null,
                    currency = fcOf.GetValueOrDefault(i)?.Currency, rate = fcOf.GetValueOrDefault(i)?.Rate, amount_fc = fcOf.GetValueOrDefault(i)?.Amount,
                }),
            });
        }).RequirePerm(Perm.VoucherEdit).DisableAntiforgery().RecordImport("trade-import", ImportShape.VoucherSet);
    }

    internal const string WaitAction = "wait";

    /// <param name="Done">Mỗi nhóm dòng một kết quả: create (VoucherId), error, wait (chờ mã hàng).</param>
    internal sealed record Batch(List<(TradeImport.Group Group, VoucherImportEndpoints.ResultItem Item)> Done, Dictionary<VoucherImportEndpoints.ResultItem, Fc> FcOf,
        List<long> Pending);

    /// <summary>
    /// Lập chứng từ cho từng nhóm dòng trong giao dịch đang mở (nhóm lỗi được huỷ riêng, nhóm khác giữ nguyên). Dùng chung cho tệp Excel và danh sách Chờ mã hàng.
    /// </summary>
    internal static async Task<Batch> ProcessAsync(NpgsqlConnection conn, NpgsqlTransaction tx, TradeService trade, int companyId, int userId, bool canOverride,
        bool apply, bool post, IReadOnlyList<TradeImport.Group> groups)
    {
        var partners = (await conn.QueryAsync<(string Code, int Id, string Name)>("select code, id, name from partners where company_id = @companyId", new { companyId }, tx))
            .ToDictionary(x => x.Code.Trim(), x => (x.Id, x.Name), StringComparer.OrdinalIgnoreCase);
        var partnerById = partners.ToDictionary(p => p.Value.Id, p => $"{p.Key} — {p.Value.Name}");
        var items = (await conn.QueryAsync<Item>(
                "select id as \"Id\", code as \"Code\", item_type as \"Type\", case when track_lot then 'specific' else cost_method end as \"Method\" from items where company_id = @companyId", new { companyId }, tx))
            .ToDictionary(x => x.Code.Trim(), StringComparer.OrdinalIgnoreCase);
        var whs = (await conn.QueryAsync<(string Code, int Id, bool Active)>("select code, id, is_active from warehouses where company_id = @companyId", new { companyId }, tx)).ToList();
        var whByCode = whs.ToDictionary(w => w.Code.Trim(), w => w.Id, StringComparer.OrdinalIgnoreCase);
        var whCode = whs.ToDictionary(w => w.Id, w => w.Code.Trim());
        var onlyWh = whs.Count(w => w.Active) == 1 ? whs.Single(w => w.Active).Id : (int?)null;
        // Vị trí trong kho (148): mã vị trí theo kho.
        var binIds = (await conn.QueryAsync<(int Wh, string Code, int Id)>("select warehouse_id, code, id from warehouse_bins where company_id = @companyId",
                new { companyId }, tx)).ToDictionary(b => (b.Wh, b.Code.Trim().ToUpperInvariant()), b => b.Id);
        int? BinOf(int rowNo, int? whId, string? code, string label)
        {
            if (string.IsNullOrWhiteSpace(code)) return null;
            if (whId is not int w) throw new ErpException($"Dòng {rowNo}: ghi {label} thì phải xác định được kho.");
            return binIds.TryGetValue((w, code.Trim().ToUpperInvariant()), out var id) ? id
                : throw new ErpException($"Dòng {rowNo}: kho {whCode[w]} không có vị trí \"{code.Trim()}\".");
        }
        var jobs = (await conn.QueryAsync<(string Code, int Id)>("select code, id from jobs where company_id = @companyId", new { companyId }, tx))
            .ToDictionary(x => x.Code.Trim(), x => x.Id, StringComparer.OrdinalIgnoreCase);
        var statCodes = (await conn.QueryAsync<(string Code, int Id)>("select code, id from stat_codes where company_id = @companyId", new { companyId }, tx))
            .ToDictionary(x => x.Code.Trim(), x => x.Id, StringComparer.OrdinalIgnoreCase);
        var accounts = (await conn.QueryAsync<(string Code, bool Active, bool Detail)>("""
                select code, is_active, not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code)
                from accounts a where company_id = @companyId
                """, new { companyId }, tx))
            .ToDictionary(a => a.Code.Trim(), a => (a.Active, a.Detail));
        var currencies = (await conn.QueryAsync<(string Code, string Kind)>("select trim(code), kind from currencies"))
            .ToDictionary(x => x.Code, x => x.Kind, StringComparer.OrdinalIgnoreCase);

        // Kho, kho nhận, vụ việc, mã thống kê của dòng theo mã trong danh mục.
        (int? Wh, int? ToWh, int? Job, int? Stat) CodesOf(TradeImport.Row r)
        {
            int? Find(string? code, Dictionary<string, int> list, string label) => string.IsNullOrWhiteSpace(code) ? null
                : list.TryGetValue(code.Trim(), out var id) ? id : throw new ErpException($"Dòng {r.RowNo}: không có {label} \"{code}\".");
            return (Find(r.WarehouseCode, whByCode, "kho mã"), Find(r.ToWarehouseCode, whByCode, "kho nhận mã"), Find(r.JobCode, jobs, "vụ việc mã"),
                Find(r.StatCode, statCodes, "mã thống kê"));
        }

        var result = new List<VoucherImportEndpoints.ResultItem>();
        var fcOf = new Dictionary<VoucherImportEndpoints.ResultItem, Fc>(ReferenceEqualityComparer.Instance);
        var pendingApprovals = new List<long>();
        var waitingInvoices = new HashSet<string>();

        async Task OneAsync(TradeImport.Group grp)
        {
            var f = grp.Head;
            // Số tiền ước tính (VND) của chứng từ lỗi; chứng từ ngoại tệ lỗi chưa quy đổi được → 0.
            var amount = grp.Currency is { } gc && gc != "VND" ? 0
                : grp.Rows.Sum(r => decimal.Round(r.Quantity * (r.UnitPrice ?? 0) * (1 - (r.DiscountRate ?? 0) / 100) * (1 + (r.VatRate ?? 0) / 100), 0));
            string? partnerLabel = f.PartnerCode;
            VoucherImportEndpoints.ResultItem Fail(string msg) => new(grp.RowsLabel, f.RowNo, grp.Type, grp.No, f.Date, partnerLabel, f.Description, grp.Rows.Count,
                amount, "error", msg, null);
            try
            {
                if (TradeImport.HeaderProblem(grp) is { } problem) { result.Add(Fail(problem)); return; }
                if (grp.No is { } no)
                {
                    if (no.Length > 30) { result.Add(Fail($"Số chứng từ {no} dài quá 30 ký tự.")); return; }
                    if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from vouchers where company_id = @companyId and voucher_type = @t and voucher_no = @no)",
                            new { companyId, t = grp.Type, no }, tx))
                    { result.Add(Fail($"{TradeImport.TypeName(grp.Type)} số {no} đã có trong phần mềm.")); return; }
                }
                var partnerCode = grp.Rows.Select(r => r.PartnerCode).FirstOrDefault(p => !string.IsNullOrWhiteSpace(p))?.Trim();
                int? partnerId = null;
                if (partnerCode is not null)
                {
                    if (!partners.TryGetValue(partnerCode, out var p)) { result.Add(Fail($"Dòng {f.RowNo}: không có đối tượng mã \"{partnerCode}\".")); return; }
                    partnerId = p.Id;
                    partnerLabel = $"{partnerCode} — {p.Name}";
                }

                var invNo = grp.Rows.Select(r => r.InvoiceNo).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim();
                var invSeries = grp.Rows.Select(r => r.InvoiceSeries).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim();
                async Task<string?> InvoiceTakenAsync() => invNo is not null && grp.Type is "HD" or "MH" ? await conn.ExecuteScalarAsync<string?>("""
                    select voucher_no from vouchers where company_id = @companyId and voucher_type = @t and ltrim(coalesce(invoice_no, ''), '0') = ltrim(@invNo, '0')
                      and upper(trim(coalesce(invoice_series, ''))) = upper(trim(coalesce(@invSeries, ''))) and (@t = 'HD' or partner_id is not distinct from @partnerId) limit 1
                    """, new { companyId, t = grp.Type, invNo, invSeries, partnerId }, tx) : null;
                string InvoiceTaken(string at) => $"Hoá đơn {invSeries}{(invSeries is null ? "" : "-")}{invNo} {at}.";

                // Hoá đơn mua, phiếu nhập kho có mã hàng chưa khai (251): không phải lỗi — chờ thêm mã, chưa lập chứng từ. Các lỗi khác vẫn báo ngay.
                if (TradeImport.CanWait(grp.Type))
                {
                    if (await TradeImportParkedEndpoints.ProblemAsync(conn, tx, companyId, grp, partnerCode, invSeries, invNo) is { } parked) { result.Add(Fail(parked)); return; }
                    var lost = TradeImport.MissingCodes(grp, items.ContainsKey);
                    if (lost.Count > 0)
                    {
                        foreach (var r in grp.GoodsRows)
                            if (CodesOf(r).Wh is null && onlyWh is null && !(items.TryGetValue(r.ItemCode.Trim(), out var known) && known.Type == "service"))
                                throw new ErpException($"Dòng {r.RowNo}: đơn vị có nhiều kho — ghi cột Mã kho.");
                        if (await InvoiceTakenAsync() is { } taken) { result.Add(Fail(InvoiceTaken($"đã nhập ở chứng từ {taken}"))); return; }
                        if (invNo is not null && grp.Type == "MH" && !waitingInvoices.Add($"{partnerCode}|{invSeries}|{invNo.TrimStart('0')}".ToUpperInvariant()))
                        { result.Add(Fail(InvoiceTaken("có ở hai chứng từ trong tệp"))); return; }
                        result.Add(new(grp.RowsLabel, f.RowNo, grp.Type, grp.No, f.Date, partnerLabel, f.Description, grp.Rows.Count, amount, WaitAction,
                            $"Mã hàng chưa có trong danh mục: {string.Join(", ", lost)} — {(grp.ParkedId is not null ? "còn ở" : apply ? "đã lưu ở" : "sẽ lưu ở")} Chờ mã hàng, chưa lập chứng từ.", null));
                        return;
                    }
                }

                // Dòng hàng: hàng trả lại chia vào dòng hoá đơn gốc; hàng đích danh xuất / chuyển chia vào lô (nhập trước xuất trước nếu không ghi lô).
                var lines = new List<TradeLineInput>();
                var lineRows = new List<int>();
                var sources = new List<SourceLine>();
                var usedSource = new Dictionary<long, decimal>();
                var usedLot = new Dictionary<string, decimal>();
                // Serial của dòng Excel chia cho các dòng hàng tách ra từ nó (lô / dòng hoá đơn gốc) theo thứ tự.
                void AddSerials(int start, TradeImport.Row r, List<string> serials)
                {
                    if (serials.Count == 0) return;
                    var parts = SerialRules.Distribute(serials, lines.Skip(start).Select(l => l.Quantity));
                    for (var k = 0; k < parts.Count; k++) lines[start + k] = lines[start + k] with { Serials = parts[k] };
                }
                foreach (var r in grp.GoodsRows)
                {
                    var lineStart = lines.Count;
                    var rowSerials = SerialRules.Normalize($"Dòng {r.RowNo}", SerialRules.Split(r.Serials));
                    if (rowSerials.Count > r.Quantity)
                        throw new ErpException($"Dòng {r.RowNo}: {rowSerials.Count} serial nhiều hơn số lượng {Fmt(r.Quantity)}.");
                    if (!items.TryGetValue(r.ItemCode.Trim(), out var it)) throw new ErpException($"Dòng {r.RowNo}: không có mặt hàng mã \"{r.ItemCode}\".");
                    var (wh, toWh, job, stat) = CodesOf(r);
                    var price = TradeImport.NeedsPrice(grp.Type) ? r.UnitPrice : null;
                    var vat = TradeImport.IsInvoice(grp.Type) ? r.VatRate : null;

                    if (TradeImport.IsReturn(grp.Type) && !string.IsNullOrWhiteSpace(r.SourceNo))
                    {
                        var found = await SourceLinesAsync(conn, tx, companyId, grp.Type, it.Id, r.SourceNo.Trim(), partnerId);
                        if (found.Count == 0)
                            throw new ErpException($"Dòng {r.RowNo}: không thấy {it.Code} trên {TradeImport.TypeName(TradeImport.SourceType(grp.Type)).ToLowerInvariant()} "
                                                   + $"\"{r.SourceNo}\" đã ghi sổ{(partnerId is null ? "" : " của đối tượng này")}.");
                        if (found.Select(x => x.VoucherNo).Distinct().Count() > 1)
                            throw new ErpException($"Dòng {r.RowNo}: số \"{r.SourceNo}\" khớp nhiều chứng từ ({string.Join(", ", found.Select(x => x.VoucherNo).Distinct())}) "
                                                   + "— ghi số chứng từ thay cho số hoá đơn, hoặc ghi mã đối tượng.");
                        if (wh is int whPick) found = found.Where(x => x.WarehouseId == whPick || x.WarehouseId is null).ToList();
                        var (parts, shortage) = Assembly.AllocateLots(r.Quantity, found.Select(x => (x, x.Remaining - usedSource.GetValueOrDefault(x.Id))));
                        if (shortage > 0)
                            throw new ErpException($"Dòng {r.RowNo}: {it.Code} trên {found[0].VoucherNo} chỉ còn trả lại được "
                                                   + $"{Fmt(r.Quantity - shortage)} (dòng này {Fmt(r.Quantity)}).");
                        foreach (var (src, q) in parts)
                        {
                            usedSource[src.Id] = usedSource.GetValueOrDefault(src.Id) + q;
                            sources.Add(src);
                            lines.Add(new TradeLineInput(it.Id, wh ?? src.WarehouseId, null, r.Description, q, price ?? src.UnitPrice,
                                r.DiscountRate ?? (price is null ? src.DiscountRate : null), null, vat ?? src.VatRate, Clean(r.Account), job, null, src.Id, StatCodeId: stat,
                                BinId: BinOf(r.RowNo, wh ?? src.WarehouseId, r.BinCode, "vị trí")));
                            lineRows.Add(r.RowNo);
                        }
                        AddSerials(lineStart, r, rowSerials);
                        continue;
                    }

                    if (it.Type != "service" && wh is null)
                        wh = onlyWh ?? throw new ErpException($"Dòng {r.RowNo}: đơn vị có nhiều kho — ghi cột Mã kho.");
                    if (it.Method == "specific" && it.Type != "service" && TradeImport.TakesLot(grp.Type))
                    {
                        // Tự chọn lô: bỏ lô không dùng được cho loại chứng từ này. Ghi rõ lô: giữ nguyên để bước lưu báo đúng lý do (hết hạn, đang thu hồi).
                        var auto = string.IsNullOrWhiteSpace(r.LotNo);
                        var (skipExpired, skipRecalled) = auto ? TradeImport.LotSkips(grp.Type, f.HeaderAccount) : (false, false);
                        var lots = await LotStore.UsableAsync(conn, tx, companyId, it.Id, f.Date, wh!.Value, skipExpired, skipRecalled);
                        if (!auto)
                        {
                            lots = lots.Where(x => LotMatches(x.Lot, r.LotNo!.Trim())).ToList();
                            if (lots.Count == 0)
                                throw new ErpException($"Dòng {r.RowNo}: {it.Code} không có lô \"{r.LotNo}\" còn hàng ở kho {whCode[wh!.Value]} đến ngày {f.Date:dd'/'MM'/'yyyy}.");
                        }
                        static string Key(TradeEndpoints.LotRow x) => $"{x.SourceLineId}|{x.SourceOpeningId}|{x.WarehouseId}";
                        var (parts, shortage) = Assembly.AllocateLots(r.Quantity,
                            lots.Select(x => (x.Lot, x.Available - usedLot.GetValueOrDefault(Key(x.Lot)))));
                        if (shortage > 0)
                            throw new ErpException($"Dòng {r.RowNo}: {it.Code} xuất theo lô — {(auto ? "các lô" : $"lô \"{r.LotNo}\"")} "
                                                   + $"còn ở kho {whCode[wh!.Value]} đến ngày {f.Date:dd'/'MM'/'yyyy} không đủ {Fmt(r.Quantity)} (thiếu {Fmt(shortage)}; không tính "
                                                   + $"{(skipExpired ? "lô hết hạn, " : "")}{(skipRecalled ? "lô đang thu hồi, " : "")}phần chờ kiểm tra chất lượng).");
                        foreach (var (lot, q) in parts)
                        {
                            usedLot[Key(lot)] = usedLot.GetValueOrDefault(Key(lot)) + q;
                            lines.Add(new TradeLineInput(it.Id, wh, toWh, r.Description, q, price, r.DiscountRate, null, vat, Clean(r.Account), job, null,
                                lot.SourceLineId, lot.SourceOpeningId, StatCodeId: stat,
                                BinId: BinOf(r.RowNo, wh, r.BinCode, "vị trí"), ToBinId: BinOf(r.RowNo, toWh, r.ToBinCode, "vị trí kho nhận")));
                            lineRows.Add(r.RowNo);
                        }
                        AddSerials(lineStart, r, rowSerials);
                        continue;
                    }
                    lines.Add(new TradeLineInput(it.Id, it.Type == "service" ? null : wh, toWh, r.Description, r.Quantity, price, r.DiscountRate, null, vat,
                        Clean(r.Account), job, null, LotNo: TradeImport.ReceivesLot(grp.Type) ? Clean(r.LotNo) : null, ExpiryDate: r.ExpiryDate, StatCodeId: stat,
                        BinId: BinOf(r.RowNo, it.Type == "service" ? null : wh, r.BinCode, "vị trí"), ToBinId: BinOf(r.RowNo, toWh, r.ToBinCode, "vị trí kho nhận")));
                    lineRows.Add(r.RowNo);
                    AddSerials(lineStart, r, rowSerials);
                }

                // Chi phí mua của hoá đơn mua (VND, TK Có riêng): đối tượng theo mã trong danh mục.
                var costs = new List<TradeCostInput>();
                var costRows = new List<int>();
                foreach (var r in grp.CostRows)
                {
                    // TK Có kiểm tra theo dòng Excel (lỗi ở bút toán chỉ ra số dòng bút toán).
                    var acc = r.CostAccount!.Trim();
                    if (!accounts.TryGetValue(acc, out var ai)) throw new ErpException($"Dòng {r.RowNo}: TK Có chi phí {acc} không có trong hệ thống tài khoản.");
                    if (!ai.Active) throw new ErpException($"Dòng {r.RowNo}: TK Có chi phí {acc} đã ngừng sử dụng.");
                    if (!ai.Detail) throw new ErpException($"Dòng {r.RowNo}: TK Có chi phí {acc} là tài khoản tổng hợp — ghi tài khoản chi tiết (vd 1111, 3311).");
                    int? cp = null;
                    if (!string.IsNullOrWhiteSpace(r.CostPartnerCode))
                        cp = partners.TryGetValue(r.CostPartnerCode.Trim(), out var p) ? p.Id
                            : throw new ErpException($"Dòng {r.RowNo}: không có đối tượng chi phí mã \"{r.CostPartnerCode}\".");
                    if (r.CostInCurrency && grp.Currency is null or "VND")
                        throw new ErpException($"Dòng {r.RowNo}: chi phí theo loại tiền hoá đơn chỉ dùng cho hoá đơn mua ngoại tệ.");
                    costs.Add(new TradeCostInput(r.Description, Clean(r.CostAccount), cp, r.CostAmount!.Value, InCurrency: r.CostInCurrency));
                    costRows.Add(r.RowNo);
                }

                // Hàng trả lại: đối tượng, TK công nợ, loại tiền, tỷ giá theo chứng từ gốc khi để trống.
                var src0 = sources.FirstOrDefault();
                if (partnerId is null && sources.Select(x => x.PartnerId).Distinct().ToList() is { Count: > 0 } srcPartners)
                {
                    if (srcPartners.Count > 1) { result.Add(Fail($"Dòng {f.RowNo}: các chứng từ gốc thuộc nhiều đối tượng — tách thành nhiều chứng từ hoặc ghi mã đối tượng.")); return; }
                    partnerId = srcPartners[0];
                    if (partnerId is int sp) partnerLabel = partnerById.GetValueOrDefault(sp);
                }
                var currency = grp.Currency ?? src0?.Currency ?? "VND";
                if (!currencies.TryGetValue(currency, out var kind)) { result.Add(Fail($"Dòng {f.RowNo}: loại tiền {currency} không có trong danh mục.")); return; }
                if (kind == "gold") { result.Add(Fail($"Dòng {f.RowNo}: {currency} là vàng tiền tệ — hoá đơn mua bán không lập bằng vàng.")); return; }
                if (sources.FirstOrDefault(x => x.Currency != currency) is { } otherCur)
                { result.Add(Fail($"Dòng {f.RowNo}: chứng từ gốc {otherCur.VoucherNo} lập bằng {otherCur.Currency} — hàng trả lại phải cùng loại tiền.")); return; }
                decimal rate = 1;
                if (currency != "VND")
                {
                    var dayRate = grp.Rate ?? src0?.Rate ?? await CashCountEndpoints.DayRate(conn, tx, currency, f.Date);
                    if (dayRate is not decimal dr)
                    { result.Add(Fail($"Dòng {f.RowNo}: chưa có tỷ giá {currency} đến ngày {f.Date:dd'/'MM'/'yyyy} — ghi cột Tỷ giá hoặc khai ở danh mục Tỷ giá.")); return; }
                    rate = dr;
                }

                if (await InvoiceTakenAsync() is { } dupNo) { result.Add(Fail(InvoiceTaken($"đã nhập ở chứng từ {dupNo}"))); return; }

                var header = Clean(f.HeaderAccount) ?? (sources.Select(x => x.HeaderAccount).Distinct().Count() == 1 ? Clean(src0?.HeaderAccount) : null);
                var isInvoice = TradeImport.IsInvoice(grp.Type);
                var input = new TradeInput(grp.Type, grp.No, f.Date, f.Date, partnerId, null, null, null, f.Description, header, invSeries, invNo,
                    isInvoice ? (f.InvoiceDate ?? (invNo is null ? null : f.Date)) : null, null, null, 0, post, lines, currency, rate,
                    CostMethod: costs.Count > 0 ? grp.CostMethod ?? "value" : null, Costs: costs.Count > 0 ? costs : null, CreditOverride: canOverride);

                await tx.SaveAsync("t");
                long vid;
                string? creditNote = null, approvalNote = null;
                async Task<long> SaveAsync(TradeInput x)
                {
                    var id = await trade.SaveInTxAsync(conn, tx, companyId, userId, x, enforceBins: true);
                    await TradeService.EnsureVoucherLotsAsync(conn, tx, companyId, id);
                    // Serial (144): đủ serial khi ghi sổ, chuỗi nhập / xuất của từng serial hợp lệ — như lưu trên màn hình.
                    await SerialStore.EnsureAsync(conn, tx, companyId, id, []);
                    return id;
                }
                try
                {
                    vid = await SaveAsync(input);
                    // Hạn mức nợ khi ghi sổ hoá đơn bán: người có quyền duyệt vượt thì được nhập (ghi nhật ký duyệt vượt), không có quyền thì dòng báo lỗi.
                    // Các hoá đơn trước trong cùng tệp đã tính vào dư nợ (cùng giao dịch).
                    if (post) creditNote = await CreditEndpoints.EnforceInvoiceAsync(conn, tx, companyId, userId, canOverride, canOverride, vid);
                    // Quy trình duyệt: CSDL chỉ chặn lúc commit nên phải xét ở đây — bước Kiểm tra báo trước đúng dòng.
                    var gate = await ApprovalEndpoints.ImportGateAsync(conn, tx, companyId, userId, vid, post, apply, async () =>
                    {
                        await tx.RollbackAsync("t");
                        return await SaveAsync(input with { Post = false });
                    });
                    (vid, approvalNote) = (gate.Id, gate.Note);
                    if (gate.PendingRequestId is long rq)
                    {
                        pendingApprovals.Add(rq);
                        if (creditNote is not null) approvalNote += $" Vượt hạn mức nợ, ghi sổ cần duyệt vượt: {creditNote}";
                        creditNote = null;
                    }
                }
                catch (ErpException e) { await tx.RollbackAsync("t"); result.Add(Fail(ExcelRow(e.Message, lineRows, costRows))); return; }
                catch (PostgresException e) { await tx.RollbackAsync("t"); result.Add(Fail($"Không lưu được: {e.MessageText}")); return; }
                await tx.ReleaseAsync("t");
                var v = await conn.QuerySingleAsync<(string No, decimal Total, decimal TotalFc)>(
                    "select voucher_no, total_amount_vnd, total_amount from vouchers where id = @vid", new { vid }, tx);
                var ok = new VoucherImportEndpoints.ResultItem(grp.RowsLabel, f.RowNo, grp.Type, v.No, f.Date, partnerLabel, f.Description, lines.Count, v.Total,
                    "create", string.Join(" ", new[] { approvalNote, creditNote is null ? null : $"Duyệt vượt: {creditNote}" }.OfType<string>()) is { Length: > 0 } m ? m : null, vid);
                result.Add(ok);
                if (currency != "VND") fcOf[ok] = new Fc(currency, rate, v.TotalFc);
            }
            catch (ErpException e) { result.Add(Fail(e.Message)); }
        }

        var done = new List<(TradeImport.Group Group, VoucherImportEndpoints.ResultItem Item)>();
        foreach (var grp in groups)
        {
            await OneAsync(grp);
            done.Add((grp, result[^1]));
        }
        return new(done, fcOf, pendingApprovals);
    }

    /// <summary>
    /// Dòng hoá đơn gốc (đã ghi sổ) của mặt hàng theo số chứng từ hoặc số hoá đơn, kèm số còn trả lại được; khớp số chứng từ thì bỏ các dòng chỉ khớp số hoá đơn.
    /// </summary>
    private static async Task<List<SourceLine>> SourceLinesAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, string returnType, int itemId,
        string no, int? partnerId)
    {
        var found = (await conn.QueryAsync<SourceLine>("""
            select t.id as "Id", v.voucher_no as "VoucherNo", v.partner_id as "PartnerId", trim(v.currency) as "Currency", v.exchange_rate as "Rate",
                   v.header_account as "HeaderAccount", t.warehouse_id as "WarehouseId", t.unit_price as "UnitPrice", t.discount_rate as "DiscountRate",
                   t.vat_rate as "VatRate",
                   t.quantity - coalesce((select sum(r.quantity) from trade_lines r join vouchers rv on rv.id = r.voucher_id
                                          where r.source_line_id = t.id and rv.voucher_type = @returnType), 0) as "Remaining",
                   upper(v.voucher_no) = upper(@no) as "ByVoucherNo"
            from trade_lines t join vouchers v on v.id = t.voucher_id
            where v.company_id = @companyId and v.voucher_type = @sourceType and v.status = 'posted' and t.item_id = @itemId
              and (upper(v.voucher_no) = upper(@no) or (coalesce(v.invoice_no, '') <> '' and ltrim(v.invoice_no, '0') = ltrim(@no, '0')))
              and (@partnerId::int is null or v.partner_id = @partnerId)
            order by v.voucher_date, v.voucher_no, t.line_no
            """, new { companyId, returnType, sourceType = TradeImport.SourceType(returnType), itemId, no, partnerId }, tx)).ToList();
        return found.Any(x => x.ByVoucherNo) ? found.Where(x => x.ByVoucherNo).ToList() : found;
    }

    /// <summary>Lô ghi trong Excel: số chứng từ nhập của lô, số lô tồn đầu kỳ, hoặc "ĐK" / "Tồn đầu kỳ" (mọi lô tồn đầu kỳ).</summary>
    private static bool LotMatches(TradeEndpoints.LotRow lot, string text)
    {
        if (string.Equals(lot.VoucherNo, text, StringComparison.OrdinalIgnoreCase) || string.Equals(lot.LotNo, text, StringComparison.OrdinalIgnoreCase)) return true;
        if (lot.SourceOpeningId is null) return false;
        var plain = ImportRules.Plain(text);
        return plain is "dk" or "ton dau ky" || lot.VoucherNo.EndsWith("— lô " + text, StringComparison.OrdinalIgnoreCase);
    }

    private static TradeImport.Row ReadRow(int rowNo, Dictionary<string, Excel.Cell> c)
    {
        var typeText = Text(c, "type");
        var type = TradeImport.TypeOf(typeText)
                   ?? throw new ErpException(string.IsNullOrWhiteSpace(typeText) ? "chưa ghi loại chứng từ." : $"loại chứng từ \"{typeText}\" không hợp lệ (HD, MH, TL, TM, NK, XK, CK).");
        var date = ImportRules.Date(c.GetValueOrDefault("date"), "Ngày chứng từ") ?? throw new ErpException("chưa ghi ngày chứng từ.");
        var cost = ImportRules.Number(c.GetValueOrDefault("cost_amount"), "Chi phí mua");
        var costMethod = TradeImport.CostMethodOf(Text(c, "cost_method"));
        var costFc = ImportRules.Plain(Text(c, "cost_fc") ?? "") is "x" or "co" or "1" or "true" or "yes";
        var item = Text(c, "item");
        var qtyRaw = ImportRules.Number(c.GetValueOrDefault("quantity"), "Số lượng");
        if (cost is decimal ca)
        {
            if (item is not null || qtyRaw is not null)
                throw new ErpException("dòng chi phí mua bỏ trống Mã hàng, Số lượng (mỗi chi phí một dòng riêng, cùng số chứng từ với hoá đơn mua).");
            if (ca <= 0) throw new ErpException("chi phí mua phải lớn hơn 0.");
            if (!costFc && decimal.Round(ca, 0) != ca) throw new ErpException("chi phí mua VND không có số lẻ (chi phí theo loại tiền hoá đơn: ghi x ở cột Chi phí theo loại tiền HĐ).");
        }
        else
        {
            if (item is null) throw new ErpException("chưa ghi mã hàng.");
            if (qtyRaw is null) throw new ErpException("chưa ghi số lượng.");
            if (qtyRaw <= 0) throw new ErpException("số lượng phải lớn hơn 0.");
        }
        var qty = qtyRaw ?? 0;
        return new TradeImport.Row(rowNo, type, Text(c, "no"), date.Date, Text(c, "partner"), Text(c, "invoice_series"), Text(c, "invoice_no"),
            ImportRules.Date(c.GetValueOrDefault("invoice_date"), "Ngày hoá đơn")?.Date, Text(c, "header"), item ?? "", Text(c, "warehouse"), qty,
            ImportRules.Number(c.GetValueOrDefault("unit_price"), "Đơn giá"), ImportRules.Number(c.GetValueOrDefault("discount_rate")?.Text.TrimEnd('%'), "Chiết khấu"),
            ImportRules.Number(c.GetValueOrDefault("vat_rate")?.Text.TrimEnd('%'), "Thuế suất"), Text(c, "description"), Text(c, "job"), Text(c, "account"),
            Text(c, "currency"), ImportRules.Number(c.GetValueOrDefault("rate"), "Tỷ giá"), Text(c, "to_warehouse"), Text(c, "source_no"), Text(c, "lot"),
            cost, Text(c, "cost_account"), Text(c, "cost_partner"), costMethod, ImportRules.Date(c.GetValueOrDefault("expiry"), "Hạn dùng")?.Date, costFc,
            Text(c, "stat_code"), Text(c, "bin"), Text(c, "to_bin"), Text(c, "serials"));
    }

    /// <summary>
    /// Lỗi "Dòng n:" của chứng từ (n = dòng hàng, có thể nhiều dòng hàng cho một dòng Excel khi chia lô) → dòng Excel;
    /// "Chi phí mua dòng n:" → dòng Excel của chi phí đó.
    /// </summary>
    private static string ExcelRow(string message, List<int> lineRows, List<int> costRows)
    {
        var mc = System.Text.RegularExpressions.Regex.Match(message, @"^Chi phí mua dòng (\d+):");
        if (mc.Success && int.TryParse(mc.Groups[1].Value, out var k) && k >= 1 && k <= costRows.Count)
            return $"Dòng {costRows[k - 1]}: chi phí mua —" + message[mc.Length..];
        var m = System.Text.RegularExpressions.Regex.Match(message, @"^Dòng (\d+):");
        if (!m.Success || !int.TryParse(m.Groups[1].Value, out var n) || n < 1 || n > lineRows.Count) return message;
        return $"Dòng {lineRows[n - 1]}:" + message[m.Length..];
    }

    private static string Fmt(decimal v) => v.ToString("#,0.###", CultureInfo.GetCultureInfo("vi-VN"));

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
        // type, no, date, partner, invoice_series, invoice_no, invoice_date, header, currency, rate, source_no, item, warehouse, to_warehouse, lot,
        // quantity, unit_price, discount_rate, vat_rate, description, job, account, cost_amount, cost_account, cost_partner, cost_method (+ expiry, cost_fc: cột mới thêm cuối — mẫu để trống)
        object[][] samples =
        [
            ["HD", "HD-T3-01", "05/03/2026", "KH01", "C26TAA", "15", "05/03/2026", "", "", "", "", "H01", "", "", "", 10m, 150_000m, "", 10m, "Bán hàng theo đơn số 7", "", ""],
            ["HD", "HD-T3-01", "05/03/2026", "KH01", "C26TAA", "15", "05/03/2026", "", "", "", "", "H02", "", "", "", 5m, 80_000m, 5m, 10m, "", "", ""],
            ["HD", "", "06/03/2026", "KH02", "C26TAA", "16", "06/03/2026", "", "USD", 25_400m, "", "H01", "", "", "", 4m, 12.5m, "", 0m, "Xuất khẩu theo hợp đồng 03", "", ""],
            ["MH", "MH-T3-01", "08/03/2026", "NCC01", "C26TBB", "1234", "07/03/2026", "331", "", "", "", "VT01", "", "", "", 100m, 25_000m, "", 8m, "Mua vật tư", "", ""],
            ["MH", "MH-T3-01", "08/03/2026", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "Bốc xếp trả tiền mặt", "", "", 500_000m, "1111", "", "giá trị"],
            ["TL", "", "09/03/2026", "", "C26TAA", "21", "09/03/2026", "", "", "", "HD-T3-01", "H01", "", "", "", 2m, "", "", "", "Khách trả lại hàng lỗi", "", ""],
            ["TM", "", "10/03/2026", "", "", "", "", "", "", "", "1234", "VT01", "", "", "", 5m, "", "", "", "Trả lại vật tư kém chất lượng", "", ""],
            ["NK", "", "10/03/2026", "", "", "", "", "154", "", "", "", "TP01", "", "", "", 20m, 300_000m, "", "", "Nhập kho thành phẩm", "", ""],
            ["XK", "", "12/03/2026", "", "", "", "", "621", "", "", "", "VT01", "", "", "", 40m, "", "", "", "Xuất vật tư sản xuất", "", ""],
            ["CK", "", "12/03/2026", "", "", "", "", "", "", "", "", "H01", "KHO1", "KHO2", "", 3m, "", "", "", "Chuyển hàng sang cửa hàng", "", ""],
        ];
        var bytes = Excel.Template("Chung tu", Columns.Select(c => c.Title).ToArray(), samples);
        using var ms = new MemoryStream(bytes);
        using var wb = new ClosedXML.Excel.XLWorkbook(ms);
        var ws = wb.Worksheet(1);
        for (var i = 0; i < Columns.Length; i++)
        {
            if (Columns[i].Required) ws.Cell(1, i + 1).Style.Fill.SetBackgroundColor(ClosedXML.Excel.XLColor.FromHtml("#D9E4C7"));
            if (Columns[i].Key is "no" or "partner" or "invoice_series" or "invoice_no" or "header" or "currency" or "source_no" or "item" or "warehouse"
                or "to_warehouse" or "lot" or "job" or "account" or "cost_account" or "cost_partner" or "stat_code" or "bin" or "to_bin")
                ws.Column(i + 1).Style.NumberFormat.Format = "@";
        }
        var guide = wb.Worksheets.Add("Huong dan");
        guide.Cell(1, 1).SetValue("NHẬP HOÁ ĐƠN BÁN, MUA, HÀNG TRẢ LẠI, PHIẾU NHẬP / XUẤT / CHUYỂN KHO").Style.Font.SetBold().Font.SetFontSize(13);
        guide.Cell(2, 1).SetValue("Mỗi dòng là một dòng hàng. Các dòng cùng loại và cùng số chứng từ gộp thành một chứng từ nhiều dòng hàng; để trống số thì mỗi dòng là "
                                  + "một chứng từ, phần mềm tự cấp số. Kho, đối tượng phải có sẵn trong danh mục; mặt hàng cũng vậy, riêng hoá đơn mua và "
                                  + "phiếu nhập kho có mã hàng chưa khai thì lưu vào danh sách Chờ mã hàng. Xoá các dòng ví dụ trước khi nhập.");
        guide.Cell(3, 1).SetValue("Ngoại tệ: ghi Loại tiền (USD, EUR…) và đơn giá theo nguyên tệ; trống Tỷ giá thì lấy tỷ giá trong danh mục tại ngày chứng từ. "
                                  + "Hàng trả lại: ghi Chứng từ gốc để lấy đúng giá vốn / giá nhập, đơn giá, thuế suất, đối tượng, loại tiền của chứng từ gốc. "
                                  + "Hàng tính giá đích danh: trống Lô xuất thì phần mềm lấy lô hạn dùng sớm trước, rồi nhập trước còn ở kho (một dòng có thể tách thành nhiều lô). "
                                  + "Chi phí mua trên hoá đơn mua (bốc xếp, vận chuyển không có hoá đơn riêng): thêm dòng cùng số chứng từ, bỏ trống Mã hàng / Số lượng, "
                                  + "ghi Chi phí mua (VND) + TK Có chi phí — phân bổ vào giá kho theo giá trị hoặc số lượng.");
        guide.Cell(4, 1).SetValue("Bấm Kiểm tra để xem trước: phần mềm tính đủ giá vốn, tồn kho, lô, thuế, hạn mức nợ, quy trình duyệt như khi lập tay; chỉ nhập khi không còn lỗi.");
        guide.Cell(6, 1).SetValue("Cột").Style.Font.SetBold();
        guide.Cell(6, 2).SetValue("Bắt buộc").Style.Font.SetBold();
        guide.Cell(6, 3).SetValue("Ghi chú").Style.Font.SetBold();
        for (var i = 0; i < Columns.Length; i++)
        {
            guide.Cell(7 + i, 1).SetValue(Columns[i].Title);
            guide.Cell(7 + i, 2).SetValue(Columns[i].Required ? "x" : "");
            guide.Cell(7 + i, 3).SetValue(Columns[i].Hint ?? "");
        }
        guide.Column(1).Width = 26;
        guide.Column(2).Width = 10;
        guide.Column(3).Width = 120;
        using var outMs = new MemoryStream();
        wb.SaveAs(outMs);
        return outMs.ToArray();
    }
}
