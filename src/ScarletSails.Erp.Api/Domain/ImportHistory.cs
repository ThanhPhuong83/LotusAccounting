using System.Text.Json;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Dạng kết quả trả về của từng điểm nhập — để rút số dòng / lỗi / chứng từ tạo ra từ kết quả có sẵn, không sửa luồng nhập.</summary>
public enum ImportShape
{
    /// <summary>/import/{kind}: {applied, total, created, updated, errors, rows:[{row,key,action,message}]}.</summary>
    Catalog,
    /// <summary>/voucher-import, /trade-import, /cost-import: {applied, rows, vouchers, errors, warnings, items:[{rows,voucher_no,action,message,voucher_id}]}.</summary>
    VoucherSet,
    /// <summary>/bank-statements/import: {id, lines, matched, duplicates, warnings:[]}.</summary>
    BankStatement,
    /// <summary>/input-invoices/upload, /sales-xml/parse: {results:[{file, ok, added?, id?, invoice?, message, duplicate?}]}.</summary>
    FileResults,
    /// <summary>/purchase-xml/parse (một tệp): dữ liệu hoá đơn đọc được.</summary>
    XmlSingle,
    /// <summary>/purchase-xml/parse-batch: {invoices:[], unmatched:[], failed:[{file,message}], skipped:[{path,reason}]}.</summary>
    XmlBatch,
    /// <summary>/purchase-xml/create, /sales-xml/create: {voucher_id, voucher_no, warnings:[]} — gắn vào lần đọc tệp (X-Import-Run).</summary>
    XmlCreate,
}

public sealed record ImportSourceInfo(string Code, string Label, string Screen, string? DocKind);

public sealed record ImportIssue(string? Row, string? Key, string Message, string Level = "error");

public sealed record ImportDoc(string Kind, long Id, string? No);

/// <summary>Tóm tắt một lần nhập để ghi import_runs.</summary>
public sealed record ImportSummary(string Mode, string Status, string? Message, int Total, int Created, int Updated, int Errors, int Warnings,
    IReadOnlyList<ImportIssue> Issues, IReadOnlyList<ImportDoc> Docs);

public sealed class ImportSettings
{
    public int FileRetentionDays { get; set; } = 90;
    public int? RunRetentionDays { get; set; }
    public int MaxStoreMb { get; set; } = 50;
    public string StorePreview { get; set; } = "errors";
    public DateTime? UpdatedAt { get; set; }

    public const string SelectColumns = """
        file_retention_days as "FileRetentionDays", run_retention_days as "RunRetentionDays", max_store_mb as "MaxStoreMb",
        store_preview as "StorePreview", updated_at as "UpdatedAt"
        """;
}

public sealed record ImportSettingsInput(int FileRetentionDays, int? RunRetentionDays, int MaxStoreMb, string? StorePreview);

public static class ImportHistoryRules
{
    public const int MaxIssues = 500;
    public const string RunHeader = "X-Import-Run";
    public const string KindVoucher = "voucher", KindTrade = "trade", KindStatement = "statement", KindInputInvoice = "input_invoice";

    /// <summary>Nguồn nhập: mã → tên hiển thị, màn hình (đường dẫn web), loại chứng từ hoàn tác được (trống = không hoàn tác).</summary>
    public static readonly IReadOnlyDictionary<string, ImportSourceInfo> Sources = new[]
    {
        new ImportSourceInfo("voucher-import", "Nhập chứng từ từ Excel", "cash/voucher-import", KindVoucher),
        new ImportSourceInfo("trade-import", "Nhập hoá đơn / phiếu kho từ Excel", "sales/excel-import", KindTrade),
        new ImportSourceInfo("cost-import", "Nhập chi phí mua hàng từ Excel", "purchase/cost-import", KindTrade),
        new ImportSourceInfo("bank-statement", "Nhập sao kê ngân hàng", "cash/bank-reconcile", KindStatement),
        new ImportSourceInfo("input-invoices", "Tải hoá đơn đầu vào (XML)", "purchase/input-invoices", KindInputInvoice),
        new ImportSourceInfo("purchase-xml", "Nhập hoá đơn mua từ tệp XML", "purchase/xml-import", KindTrade),
        new ImportSourceInfo("sales-xml", "Nhập hoá đơn bán từ tệp XML", "sales/xml-import", KindTrade),
    }.ToDictionary(x => x.Code);

    public const string CatalogPrefix = "import:";

    /// <summary>Nguồn của /import/{kind} (danh mục / số dư đầu kỳ…) — không hoàn tác.</summary>
    public static ImportSourceInfo Source(string code, IReadOnlyDictionary<string, string>? catalogLabels = null)
    {
        if (Sources.TryGetValue(code, out var s)) return s;
        if (code.StartsWith(CatalogPrefix, StringComparison.Ordinal))
        {
            var kind = code[CatalogPrefix.Length..];
            var label = catalogLabels?.GetValueOrDefault(kind) ?? kind;
            return new ImportSourceInfo(code, $"Nhập danh mục: {label}", "sys/import", null);
        }
        return new ImportSourceInfo(code, code, "", null);
    }

    public static bool Undoable(string source) => Source(source).DocKind is not null;

    /// <summary>Hoá đơn mua, phiếu nhập kho để ở danh sách Chờ mã hàng (251).</summary>
    private static string Wait(JsonElement r) => Int(r, "waiting") is > 0 and var n ? $", {n} chờ mã hàng" : "";

    /// <summary>Rút tóm tắt từ kết quả trả về (đã chuyển JSON snake_case). <paramref name="applyRequested"/>: người dùng bấm Ghi (không phải Kiểm tra thử).</summary>
    public static ImportSummary Summarize(ImportShape shape, JsonElement r, bool applyRequested, string? docKind)
    {
        var issues = new List<ImportIssue>();
        var docs = new List<ImportDoc>();
        switch (shape)
        {
            case ImportShape.Catalog:
            {
                var errors = Int(r, "errors");
                foreach (var row in Arr(r, "rows"))
                    if (Str(row, "action") == "error") issues.Add(new(Str(row, "row"), Str(row, "key"), Str(row, "message") ?? "Lỗi"));
                var applied = Bool(r, "applied");
                return new(applyRequested ? "apply" : "preview", errors > 0 ? "error" : "ok",
                    errors > 0 ? (applyRequested ? $"Có {errors} dòng lỗi — chưa ghi dòng nào." : $"Kiểm tra: {errors} dòng lỗi.")
                        : applied ? "Đã ghi." : "Kiểm tra: không có lỗi.",
                    Int(r, "total"), Int(r, "created"), Int(r, "updated"), errors, 0, Cap(issues), docs);
            }
            case ImportShape.VoucherSet:
            {
                var errors = Int(r, "errors");
                var applied = Bool(r, "applied");
                foreach (var it in Arr(r, "items"))
                {
                    var action = Str(it, "action");
                    var label = Str(it, "rows");
                    if (action == "error") issues.Add(new(label, Str(it, "voucher_no"), Str(it, "message") ?? "Lỗi"));
                    else if (Str(it, "message") is { Length: > 0 } w) issues.Add(new(label, Str(it, "voucher_no"), w, "warn"));
                    if (applied && Long(it, "voucher_id") is long vid) docs.Add(new(docKind ?? KindVoucher, vid, Str(it, "voucher_no")));
                }
                var made = Int(r, "vouchers");
                return new(applyRequested ? "apply" : "preview", errors > 0 ? "error" : "ok",
                    errors > 0 ? (applyRequested ? $"Có {errors} chứng từ lỗi — chưa ghi chứng từ nào." : $"Kiểm tra: {errors} chứng từ lỗi.")
                        : applied ? $"Đã tạo {made} chứng từ{(Int(r, "pending") is > 0 and var wait ? $", {made - wait} đã ghi sổ, {wait} chờ duyệt" : Bool(r, "posted") ? ", đã ghi sổ" : "")}{Wait(r)}." : $"Kiểm tra: {made} chứng từ hợp lệ{Wait(r)}.",
                    Int(r, "rows"), applied ? made : 0, 0, errors, Int(r, "warnings"), Cap(issues), docs);
            }
            case ImportShape.BankStatement:
            {
                foreach (var w in Arr(r, "warnings")) if (w.ValueKind == JsonValueKind.String) issues.Add(new(null, null, w.GetString()!, "warn"));
                var lines = Int(r, "lines");
                if (Long(r, "id") is long sid) docs.Add(new(KindStatement, sid, null));
                var dup = Int(r, "duplicates");
                return new("apply", "ok", $"{lines} dòng sao kê, tự khớp {Int(r, "matched")}{(dup > 0 ? $", {dup} dòng có thể trùng sao kê trước" : "")}.",
                    lines, lines, 0, 0, issues.Count, Cap(issues), docs);
            }
            case ImportShape.FileResults:
            {
                var results = Arr(r, "results").ToList();
                int ok = 0, added = 0, failed = 0, warns = 0;
                foreach (var x in results)
                {
                    var file = Str(x, "file");
                    if (!Bool(x, "ok")) { failed++; issues.Add(new(file, null, Str(x, "message") ?? "Lỗi")); continue; }
                    ok++;
                    if (Bool(x, "added") && Long(x, "id") is long id) { added++; docs.Add(new(docKind ?? KindInputInvoice, id, Str(x, "invoice"))); }
                    else if (Str(x, "message") is { Length: > 0 } m) { warns++; issues.Add(new(file, Str(x, "invoice"), m, "warn")); }
                    if (x.TryGetProperty("duplicate", out var d) && d.ValueKind == JsonValueKind.Object)
                    { warns++; issues.Add(new(file, null, $"Hoá đơn đã nhập: chứng từ {Str(d, "voucher_no")}.", "warn")); }
                    foreach (var w in Arr(x, "warnings")) if (w.ValueKind == JsonValueKind.String) { warns++; issues.Add(new(file, null, w.GetString()!, "warn")); }
                }
                var status = failed == 0 ? "ok" : ok > 0 ? "partial" : "error";
                var mode = applyRequested ? "apply" : "preview";
                var msg = applyRequested ? $"{results.Count} tệp: thêm {added}, lỗi {failed}." : $"Đọc {results.Count} tệp: được {ok}, lỗi {failed}.";
                return new(mode, status, msg, results.Count, added, 0, failed, warns, Cap(issues), docs);
            }
            case ImportShape.XmlSingle:
                return new("preview", "ok", "Đọc 1 tệp XML.", 1, 0, 0, 0, 0, issues, docs);
            case ImportShape.XmlBatch:
            {
                var invoices = Arr(r, "invoices").Count();
                var loose = Arr(r, "unmatched").Count();
                foreach (var f in Arr(r, "failed")) issues.Add(new(Str(f, "file"), null, Str(f, "message") ?? "Lỗi"));
                var failed = issues.Count;
                foreach (var s in Arr(r, "skipped")) issues.Add(new(Str(s, "path"), null, Str(s, "reason") ?? "Bỏ qua", "warn"));
                var status = failed == 0 ? "ok" : invoices > 0 ? "partial" : "error";
                return new("preview", status, $"Đọc được {invoices} hoá đơn{(loose > 0 ? $", {loose} tệp chưa ghép" : "")}{(failed > 0 ? $", {failed} tệp lỗi" : "")}.",
                    invoices + failed, 0, 0, failed, issues.Count - failed, Cap(issues), docs);
            }
            case ImportShape.XmlCreate:
            {
                foreach (var w in Arr(r, "warnings")) if (w.ValueKind == JsonValueKind.String) issues.Add(new(Str(r, "voucher_no"), null, w.GetString()!, "warn"));
                if (Long(r, "voucher_id") is long vid) docs.Add(new(docKind ?? KindTrade, vid, Str(r, "voucher_no")));
                return new("apply", "ok", $"Đã tạo chứng từ {Str(r, "voucher_no")}.", 1, docs.Count, 0, 0, issues.Count, Cap(issues), docs);
            }
        }
        throw new ArgumentOutOfRangeException(nameof(shape));
    }

    /// <summary>Lần nhập bị từ chối (thiếu cột, sai tệp…) hoặc lỗi hệ thống.</summary>
    public static ImportSummary Failed(bool applyRequested, string message)
        => new(applyRequested ? "apply" : "preview", "failed", message, 0, 0, 0, 0, 0, [], []);

    /// <summary>
    /// Có lưu tệp không: kiểm tra thử theo cấu hình (mặc định chỉ khi có lỗi); lần ghi / bị từ chối luôn lưu; vượt dung lượng thì không.
    /// Trả (lưu?, lý do không lưu).
    /// </summary>
    public static (bool Store, string? Note) ShouldStore(string mode, string status, long size, ImportSettings s, bool alwaysForPreview = false)
    {
        if (size <= 0) return (false, null);
        if (size > (long)s.MaxStoreMb * 1024 * 1024) return (false, $"Tệp lớn hơn {s.MaxStoreMb} MB — không lưu bản gốc.");
        if (mode == "preview" && !alwaysForPreview)
        {
            var hasErrors = status is "error" or "partial" or "failed";
            if (s.StorePreview == "never" || (s.StorePreview == "errors" && !hasErrors))
                return (false, hasErrors ? "Cấu hình không lưu tệp kiểm tra thử." : "Kiểm tra thử không lỗi — không lưu tệp.");
        }
        return (true, null);
    }

    public static string? Validate(ImportSettingsInput i)
    {
        if (i.FileRetentionDays is < 1 or > 3650) return "Số ngày giữ tệp gốc từ 1 đến 3650.";
        if (i.RunRetentionDays is int r && r is < 30 or > 36500) return "Số ngày giữ lịch sử từ 30 đến 36500 (để trống = giữ mãi).";
        if (i.RunRetentionDays is int r2 && r2 < i.FileRetentionDays) return "Số ngày giữ lịch sử không được ít hơn số ngày giữ tệp gốc.";
        if (i.MaxStoreMb is < 1 or > 1024) return "Dung lượng tệp lưu tối đa từ 1 đến 1024 MB.";
        if ((i.StorePreview ?? "errors") is not ("never" or "errors" or "always")) return "Lưu tệp kiểm tra thử: never / errors / always.";
        return null;
    }

    /// <summary>Thời điểm hết hạn tệp gốc.</summary>
    public static DateTime FileExpiry(DateTime startedAt, int retentionDays) => startedAt.AddDays(retentionDays);

    public static string StatusLabel(string status) => status switch
    {
        "ok" => "Thành công", "partial" => "Một phần", "error" => "Có lỗi", "failed" => "Bị từ chối", _ => status,
    };

    private static List<ImportIssue> Cap(List<ImportIssue> issues) => issues.Count <= MaxIssues ? issues : issues.Take(MaxIssues).ToList();

    private static IEnumerable<JsonElement> Arr(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray() : [];

    private static string? Str(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null,
        };
    }

    private static int Int(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : 0;

    private static long? Long(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;

    private static bool Bool(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
