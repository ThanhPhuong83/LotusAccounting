using System.Security.Cryptography;
using System.Text;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Loại tệp nhận đính kèm. Preview: image | pdf | text | null (chỉ tải về).</summary>
public sealed record AttachmentKind(string Extension, string ContentType, string? Preview);

/// <summary>
/// Chủ của tệp đính kèm (078): chứng từ, đơn hàng / báo giá, tài sản, khế ước vay, đối tượng, đề nghị thu / chi (080). Route = đường dẫn API
/// (<c>/{Route}/{id}/attachments</c>), Column = cột khoá ngoại ở bảng attachments, NameSql = biểu thức tên hiển thị trên bảng chủ,
/// {0} = bí danh bảng (khai báo trong mã nên ghép được vào SQL). Xem / thêm theo quyền của màn chủ; chỉ chứng từ bị khoá theo kỳ khoá sổ.
/// IdColumn = cột khoá chính của bảng chủ. FrozenSql (nếu có) = điều kiện trên bảng chủ khiến bộ tệp bị khoá (chỉ xem), FrozenMessage = lý do báo người dùng.
/// </summary>
public sealed record AttachmentOwner(string Kind, string Route, string Column, string Table, string Label, string ViewPerm, string EditPerm, string NameSql,
    string? FrozenSql = null, string? FrozenMessage = null, string IdColumn = "id")
{
    public bool PeriodLocked => Kind == "voucher";

    public string NameOf(string alias) => string.Format(System.Globalization.CultureInfo.InvariantCulture, NameSql, alias);

    /// <summary>Biểu thức SQL kiểu boolean: bộ tệp đang bị khoá theo trạng thái chủ (không có điều kiện → false).</summary>
    public string FrozenOf(string alias) => FrozenSql is null ? "false" : string.Format(System.Globalization.CultureInfo.InvariantCulture, FrozenSql, alias);
}

public static class AttachmentOwners
{
    public static readonly AttachmentOwner Voucher = new("voucher", "vouchers", "voucher_id", "vouchers", "chứng từ", Perm.VoucherView, Perm.VoucherEdit,
        "{0}.voucher_type || ' ' || {0}.voucher_no");
    public static readonly AttachmentOwner Order = new("order", "orders", "order_id", "orders", "đơn hàng", Perm.VoucherView, Perm.VoucherEdit,
        "case {0}.kind when 'QT' then 'Báo giá ' when 'PO' then 'Đơn mua hàng ' when 'PR' then 'Đề nghị mua hàng ' when 'RQ' then 'Báo giá NCC ' else 'Đơn đặt hàng ' end || {0}.order_no");
    public static readonly AttachmentOwner Asset = new("asset", "assets", "asset_id", "fixed_assets", "tài sản", Perm.CatView, Perm.CatEdit,
        "case {0}.kind when 'tool' then 'CCDC ' else 'TSCĐ ' end || {0}.code || ' — ' || {0}.name");
    public static readonly AttachmentOwner Loan = new("loan", "loans", "loan_id", "loan_contracts", "khế ước vay", Perm.CatView, Perm.CatEdit,
        "'Khế ước ' || {0}.code || coalesce(' — ' || {0}.contract_no, '')");
    public static readonly AttachmentOwner Partner = new("partner", "partners", "partner_id", "partners", "đối tượng", Perm.CatView, Perm.CatEdit,
        "{0}.code || ' — ' || {0}.name");
    /// <summary>Đề nghị thu / chi: tệp là hồ sơ người duyệt xem — chỉ thêm / xoá khi đề nghị còn nháp hoặc bị từ chối (gửi duyệt lại).</summary>
    public static readonly AttachmentOwner CashRequest = new("cash_request", "cash-requests", "cash_request_id", "cash_requests", "đề nghị thu / chi",
        Perm.VoucherView, Perm.VoucherEdit,
        "case {0}.kind when 'receipt' then 'Đề nghị thu ' else 'Đề nghị chi ' end || {0}.request_no",
        "{0}.status not in ('draft', 'rejected')",
        "Đề nghị đã gửi duyệt / đã duyệt — chỉ xem tệp; thêm / xoá tệp khi đề nghị còn nháp hoặc bị từ chối.");

    /// <summary>Dự án, vụ việc, hợp đồng (093): hợp đồng ký, phụ lục, biên bản nghiệm thu.</summary>
    public static readonly AttachmentOwner Job = new("job", "jobs", "job_id", "jobs", "dự án, hợp đồng", Perm.CatView, Perm.CatEdit,
        "{0}.code || ' — ' || {0}.name");

    /// <summary>Phiếu kiểm tra chất lượng khi nhập (158): biên bản kiểm tra, phiếu kết quả phòng thí nghiệm, ảnh hàng lỗi.</summary>
    public static readonly AttachmentOwner QcInspection = new("qc", "qc/inspections", "qc_inspection_id", "qc_inspections", "phiếu kiểm tra chất lượng",
        Perm.VoucherView, Perm.QcEdit, "'Phiếu kiểm tra ' || {0}.insp_no");

    /// <summary>Việc khoá sổ cuối kỳ (163): biên bản đối chiếu, sao kê, bảng tính làm bằng chứng hoàn thành; kỳ đã khoá sổ thì chỉ xem.</summary>
    public static readonly AttachmentOwner CloseTask = new("close_task", "close/tasks", "close_task_id", "close_tasks", "việc khoá sổ", Perm.VoucherView,
        Perm.VoucherView, "'Việc khoá sổ ' || lpad({0}.month::text, 2, '0') || '/' || {0}.year || ': ' || {0}.title",
        "exists(select 1 from fiscal_periods f where f.company_id = {0}.company_id and f.year = {0}.year and f.month = {0}.month and f.is_locked)",
        "Kỳ đã khoá sổ — chỉ xem tệp của việc khoá sổ.");

    /// <summary>Bộ định mức (263): bản vẽ, quy cách, hướng dẫn kỹ thuật.</summary>
    public static readonly AttachmentOwner Bom = new("bom", "boms/sets", "bom_id", "boms", "bộ định mức", Perm.CatView, Perm.CatEdit,
        "'Định mức ' || (select i.code from items i where i.id = {0}.product_id) || ' · ' || {0}.code");

    /// <summary>Phiếu không phù hợp (272): ảnh hàng lỗi, biên bản, bằng chứng đã khắc phục.</summary>
    public static readonly AttachmentOwner Ncr = new("ncr", "qc/ncrs", "ncr_id", "ncrs", "phiếu không phù hợp", Perm.VoucherView, Perm.QcEdit, "'Phiếu ' || {0}.ncr_no",
        "{0}.status <> 'open'", "Phiếu đã đóng, chỉ xem tệp.");

    /// <summary>Lần ghé điểm bán (310): ảnh chụp tại điểm bán gửi từ điện thoại; văn phòng xem, người thiết lập thêm / xoá.</summary>
    public static readonly AttachmentOwner DmsVisit = new("dms_visit", "dms/visits", "dms_visit_id", "dms_visits", "lần ghé điểm bán", Perm.DmsView, Perm.DmsManage,
        "'Ghé ' || (select p.name from partners p where p.id = {0}.partner_id) || ' ' || to_char({0}.visit_date, 'DD/MM/YYYY')");

    /// <summary>Đề xuất điểm bán mới / đổi toạ độ (310): ảnh mặt tiền; đã duyệt / từ chối thì chỉ xem.</summary>
    public static readonly AttachmentOwner DmsRequest = new("dms_request", "dms/requests", "dms_request_id", "dms_outlet_requests", "đề xuất điểm bán", Perm.DmsView,
        Perm.DmsManage, "'Đề xuất ' || coalesce({0}.name, (select p.name from partners p where p.id = {0}.partner_id))",
        "{0}.status <> 'pending'", "Đề xuất đã duyệt / từ chối — chỉ xem tệp.");

    /// <summary>Điểm bán (315): ảnh mặt tiền — nhân viên chụp khi đang ở điểm, hoặc chuyển từ đề xuất điểm mới khi duyệt; văn phòng thêm / xoá.</summary>
    public static readonly AttachmentOwner DmsOutlet = new("dms_outlet", "dms/outlets", "dms_outlet_id", "dms_outlets", "điểm bán", Perm.DmsView, Perm.DmsManage,
        "'Điểm bán ' || (select p.code || ' — ' || p.name from partners p where p.id = {0}.partner_id)", IdColumn: "partner_id");

    /// <summary>Giao hàng điểm bán (318): ảnh người giao chụp khi xác nhận (biên nhận có chữ ký, hàng hỏng); văn phòng thêm / xoá.</summary>
    public static readonly AttachmentOwner DmsDelivery = new("dms_delivery", "dms/deliveries", "dms_delivery_id", "dms_deliveries", "lần giao hàng", Perm.DmsView, Perm.DmsManage,
        "'Giao hàng ' || (select v.voucher_no from vouchers v where v.id = {0}.voucher_id)");

    public static readonly AttachmentOwner[] All = [Voucher, Order, Asset, Loan, Partner, CashRequest, Job, QcInspection, CloseTask, Bom, Ncr, DmsVisit, DmsRequest, DmsOutlet, DmsDelivery];

    public static AttachmentOwner ByKind(string kind)
        => All.FirstOrDefault(o => o.Kind == kind) ?? throw new ErpException("Loại chủ tệp đính kèm không hợp lệ.");

    /// <summary>Chủ của một tệp theo các cột khoá ngoại (đúng một cột có giá trị — ràng buộc attachments_one_owner).</summary>
    public static (AttachmentOwner Owner, long Id) Of(long? voucherId, int? orderId, int? assetId, int? loanId, int? partnerId, int? cashRequestId = null,
        int? jobId = null, int? qcInspectionId = null, int? closeTaskId = null, int? bomId = null, int? ncrId = null, long? dmsVisitId = null, int? dmsRequestId = null,
        int? dmsOutletId = null, int? dmsDeliveryId = null)
        => voucherId is long v ? (Voucher, v)
         : orderId is int o ? (Order, o)
         : assetId is int a ? (Asset, a)
         : loanId is int l ? (Loan, l)
         : partnerId is int p ? (Partner, p)
         : cashRequestId is int c ? (CashRequest, c)
         : jobId is int j ? (Job, j)
         : qcInspectionId is int q ? (QcInspection, q)
         : closeTaskId is int ct ? (CloseTask, ct)
         : bomId is int b ? (Bom, b)
         : ncrId is int n ? (Ncr, n)
         : dmsVisitId is long dv ? (DmsVisit, dv)
         : dmsRequestId is int dr ? (DmsRequest, dr)
         : dmsOutletId is int dt ? (DmsOutlet, dt)
         : dmsDeliveryId is int dd ? (DmsDelivery, dd)
         : throw new ErpException("Tệp đính kèm không có chủ.");

    /// <summary>SQL loại chủ của dòng attachments (bí danh {alias}) — dùng cho thống kê dung lượng.</summary>
    public static string KindSql(string alias)
        => "case " + string.Join(" ", All.Select(o => $"when {alias}.{o.Column} is not null then '{o.Kind}'")) + " end";

    /// <summary>Xoá tệp: có quyền sửa màn chủ, kỳ chưa khoá, và là người tải lên hoặc người có quyền ghi sổ.</summary>
    public static bool CanDelete(bool locked, bool canEdit, bool isUploader, bool canPost) => !locked && canEdit && (isUploader || canPost);
}

/// <summary>
/// Quy tắc tệp đính kèm chứng từ: chỉ nhận loại trong danh sách, kiểm "chữ ký" đầu tệp khớp đuôi tệp (không tin loại do trình duyệt gửi),
/// không nhận HTML / SVG / tệp chạy được. Chỉ PDF và ảnh thông dụng được xem trực tiếp; XML / văn bản xem dạng chữ thường.
/// </summary>
public static class AttachmentRules
{
    public const int MaxBytes = 10 * 1024 * 1024;
    /// <summary>Số tệp tối đa của một chủ (chứng từ, đơn hàng, tài sản…).</summary>
    public const int MaxPerVoucher = 30;
    public const long Mb = 1024 * 1024;

    /// <summary>
    /// Hạn mức dung lượng tệp của đơn vị (080, company_settings.attachment_quota_mb; null = không giới hạn): thêm tệp {adding} byte khi đơn vị
    /// đã dùng {used} byte. Vượt → lý do (tiếng Việt), không vượt → null.
    /// </summary>
    /// <param name="used">Đã dùng — tệp đính kèm + tệp gói hoá đơn đang giữ tạm (<paramref name="staged"/> là phần giữ tạm, chỉ để ghi trong thông báo).</param>
    public static string? QuotaError(long used, long adding, int? quotaMb, long staged = 0)
    {
        if (quotaMb is not int q) return null;
        var limit = q * Mb;
        if (used + adding <= limit) return null;
        return $"Đơn vị đã dùng {MbText(used)} / {q:N0} MB dung lượng tệp đính kèm"
             + (staged > 0 ? $" (kể cả {MbText(staged)} tệp gói hoá đơn mua đang giữ tạm chờ lập chứng từ)" : "")
             + $" — thêm tệp {MbText(adding)} sẽ vượt hạn mức. "
             + "Xoá bớt tệp không cần (xem Dung lượng tệp đính kèm) hoặc nhờ quản trị tăng hạn mức ở Tuỳ chọn đơn vị.";
    }

    /// <summary>Còn bao nhiêu byte trong hạn mức (null = không giới hạn).</summary>
    public static long? Room(long used, int? quotaMb) => quotaMb is int q ? Math.Max(0, q * Mb - used) : null;

    /// <summary>Dung lượng dễ đọc: dưới 0,1 MB ghi KB (tệp 30 KB không thành "0,0 MB").</summary>
    internal static string MbText(long bytes)
    {
        var vi = System.Globalization.CultureInfo.GetCultureInfo("vi-VN");
        return bytes < Mb / 10 ? Math.Max(1, (long)Math.Ceiling(bytes / 1024.0)).ToString("N0", vi) + " KB" : (bytes / (double)Mb).ToString("N1", vi) + " MB";
    }
    public const int MaxNameLength = 200;

    private static readonly Dictionary<string, (string Type, string? Preview, Func<byte[], bool> Sig)> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["pdf"] = ("application/pdf", "pdf", IsPdf),
        ["jpg"] = ("image/jpeg", "image", b => Starts(b, 0xFF, 0xD8, 0xFF)),
        ["jpeg"] = ("image/jpeg", "image", b => Starts(b, 0xFF, 0xD8, 0xFF)),
        ["png"] = ("image/png", "image", b => Starts(b, 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)),
        ["gif"] = ("image/gif", "image", b => Ascii(b, 0, "GIF87a") || Ascii(b, 0, "GIF89a")),
        ["webp"] = ("image/webp", "image", b => Ascii(b, 0, "RIFF") && Ascii(b, 8, "WEBP")),
        ["heic"] = ("image/heic", null, b => Ascii(b, 4, "ftyp")),
        ["heif"] = ("image/heif", null, b => Ascii(b, 4, "ftyp")),
        ["tif"] = ("image/tiff", null, IsTiff),
        ["tiff"] = ("image/tiff", null, IsTiff),
        ["xml"] = ("application/xml", "text", IsXml),
        ["txt"] = ("text/plain", "text", IsText),
        ["csv"] = ("text/csv", "text", IsText),
        ["doc"] = ("application/msword", null, IsOle),
        ["xls"] = ("application/vnd.ms-excel", null, IsOle),
        ["docx"] = ("application/vnd.openxmlformats-officedocument.wordprocessingml.document", null, IsZip),
        ["xlsx"] = ("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", null, IsZip),
        ["zip"] = ("application/zip", null, IsZip),
    };

    /// <summary>Chuỗi cho thuộc tính accept của ô chọn tệp.</summary>
    public static IEnumerable<string> Extensions => Kinds.Keys;

    public static string? PreviewOf(string contentType)
        => Kinds.Values.FirstOrDefault(k => k.Type == contentType).Preview;

    /// <summary>Bỏ đường dẫn, ký tự điều khiển và ký tự cấm trong tên tệp; rút gọn nhưng giữ đuôi.</summary>
    public static string SafeName(string? name)
    {
        var n = (name ?? "").Replace('\\', '/');
        n = n[(n.LastIndexOf('/') + 1)..];
        var sb = new StringBuilder(n.Length);
        foreach (var c in n.Normalize(NormalizationForm.FormC))
            sb.Append(char.IsControl(c) || "<>:\"|?*".Contains(c) ? '_' : c);
        n = sb.ToString().Trim().Trim('.').Trim();
        if (n.Length == 0) n = "tep";
        if (n.Length > MaxNameLength)
        {
            var ext = Path.GetExtension(n);
            n = n[..(MaxNameLength - ext.Length)].TrimEnd() + ext;
        }
        return n;
    }

    /// <summary>Loại tệp theo đuôi, kiểm nội dung khớp đuôi. Sai thì báo lỗi tiếng Việt cho người dùng.</summary>
    public static AttachmentKind Detect(string fileName, byte[] content)
    {
        if (content.Length == 0) throw new ErpException($"Tệp \"{fileName}\" rỗng.");
        if (content.Length > MaxBytes) throw new ErpException($"Tệp \"{fileName}\" lớn hơn {MaxBytes / 1024 / 1024} MB — hãy nén / giảm độ phân giải rồi đính kèm lại.");
        var ext = Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant();
        if (!Kinds.TryGetValue(ext, out var k))
            throw new ErpException($"Không nhận tệp \"{fileName}\": chỉ đính kèm PDF, ảnh (JPG, PNG, GIF, WEBP, HEIC, TIFF), XML, TXT / CSV, Word, Excel, ZIP.");
        if (!k.Sig(content))
            throw new ErpException($"Nội dung tệp \"{fileName}\" không đúng định dạng .{ext} (tệp hỏng hoặc bị đổi đuôi).");
        return new AttachmentKind(ext, k.Type, k.Preview);
    }

    public static string Sha256(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    // ------------------------------------------------------------------ chữ ký tệp

    private static bool Starts(byte[] b, params byte[] sig) => b.Length >= sig.Length && b.AsSpan(0, sig.Length).SequenceEqual(sig);

    private static bool Ascii(byte[] b, int at, string s)
        => b.Length >= at + s.Length && b.AsSpan(at, s.Length).SequenceEqual(Encoding.ASCII.GetBytes(s));

    /// <summary>"%PDF-" trong 1 KB đầu (một số máy quét ghi rác trước phần đầu).</summary>
    private static bool IsPdf(byte[] b) => b.AsSpan(0, Math.Min(b.Length, 1024)).IndexOf("%PDF-"u8) >= 0;

    private static bool IsTiff(byte[] b) => Starts(b, 0x49, 0x49, 0x2A, 0x00) || Starts(b, 0x4D, 0x4D, 0x00, 0x2A);

    private static bool IsOle(byte[] b) => Starts(b, 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1);

    private static bool IsZip(byte[] b) => Starts(b, 0x50, 0x4B, 0x03, 0x04) || Starts(b, 0x50, 0x4B, 0x05, 0x06);

    /// <summary>Văn bản: không có byte 0 trong 8 KB đầu (UTF-16 không nhận — hoá đơn, sao kê đều UTF-8 / ANSI).</summary>
    private static bool IsText(byte[] b) => b.AsSpan(0, Math.Min(b.Length, 8192)).IndexOf((byte)0) < 0;

    /// <summary>XML: văn bản, ký tự đầu tiên (sau BOM, khoảng trắng) là "&lt;".</summary>
    private static bool IsXml(byte[] b)
    {
        if (!IsText(b)) return false;
        var i = Starts(b, 0xEF, 0xBB, 0xBF) ? 3 : 0;
        while (i < b.Length && b[i] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') i++;
        return i < b.Length && b[i] == (byte)'<';
    }
}
