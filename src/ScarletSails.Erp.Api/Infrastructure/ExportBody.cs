using System.Globalization;
using System.Text.Json;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>
/// Đọc yêu cầu kết xuất (cột + dòng web đang hiển thị) bằng MỘT JsonDocument: các ô chỉ là chỉ số trỏ vào tài liệu chung,
/// không chép từng ô thành tài liệu riêng như khi gắn kiểu tự động (190 nghìn dòng × 11 cột từng tốn > 1 GB bộ nhớ).
/// Thân yêu cầu có thể nén gzip / br (web nén bảng lớn để lọt giới hạn tải lên của máy chủ web) — giải nén ở middleware,
/// giới hạn sau giải nén = <see cref="MaxBytes"/>.
/// </summary>
public sealed class ExportBody : IDisposable
{
    /// <summary>Giới hạn thân yêu cầu kết xuất (sau giải nén): 500 nghìn dòng sổ chi tiết ~70 MB JSON.</summary>
    public const long MaxBytes = 128L * 1024 * 1024;

    private readonly JsonDocument doc;
    public XlsxRequest Request { get; }

    private ExportBody(JsonDocument doc, XlsxRequest request)
    {
        this.doc = doc;
        Request = request;
    }

    public void Dispose() => doc.Dispose();

    /// <summary>Kiểm số dòng trước khi dựng danh sách dòng (vượt <paramref name="maxRows"/> → báo lỗi ngay, không tốn bộ nhớ).</summary>
    public static async Task<ExportBody> ReadAsync(Stream body, int maxRows, string tooManyRows, CancellationToken ct)
    {
        JsonDocument doc;
        try
        {
            doc = await JsonDocument.ParseAsync(body, new JsonDocumentOptions { MaxDepth = 16 }, ct);
        }
        catch (JsonException)
        {
            throw new ErpException("Dữ liệu kết xuất không hợp lệ.");
        }
        catch (InvalidDataException)
        {
            throw new ErpException("Dữ liệu nén gửi lên bị hỏng — thử lại.");
        }
        try
        {
            return new ExportBody(doc, Parse(doc.RootElement, maxRows, tooManyRows));
        }
        catch
        {
            doc.Dispose();
            throw;
        }
    }

    public static XlsxRequest Parse(JsonElement root, int maxRows, string tooManyRows)
    {
        if (root.ValueKind != JsonValueKind.Object) throw new ErpException("Dữ liệu kết xuất không hợp lệ.");
        var rowsEl = Prop(root, "rows");
        var count = rowsEl.ValueKind == JsonValueKind.Array ? rowsEl.GetArrayLength() : 0;
        if (count > maxRows) throw new ErpException(string.Format(CultureInfo.GetCultureInfo("vi-VN"), tooManyRows, maxRows));

        var columns = new List<XlsxColumn>();
        var colsEl = Prop(root, "columns");
        if (colsEl.ValueKind == JsonValueKind.Array)
            foreach (var c in colsEl.EnumerateArray())
            {
                if (c.ValueKind != JsonValueKind.Object) throw new ErpException("Dữ liệu kết xuất không hợp lệ (cột).");
                var w = Prop(c, "width");
                columns.Add(new XlsxColumn(Str(Prop(c, "title")) ?? "", Str(Prop(c, "type")),
                    w.ValueKind == JsonValueKind.Number && w.TryGetDouble(out var wd) ? wd : null));
            }

        var rows = new List<List<JsonElement>>(count);
        if (count > 0)
            foreach (var r in rowsEl.EnumerateArray())
            {
                if (r.ValueKind != JsonValueKind.Array) throw new ErpException("Dữ liệu kết xuất không hợp lệ (dòng).");
                var cells = new List<JsonElement>(r.GetArrayLength());
                foreach (var v in r.EnumerateArray()) cells.Add(v);
                rows.Add(cells);
            }

        var totalsEl = Prop(root, "totals");
        List<JsonElement>? totals = totalsEl.ValueKind == JsonValueKind.Array ? [.. totalsEl.EnumerateArray()] : null;
        var fileName = Prop(root, "file_name");
        if (fileName.ValueKind == JsonValueKind.Undefined) fileName = Prop(root, "fileName");
        return new XlsxRequest(Str(Prop(root, "title")) ?? "", Str(Prop(root, "subtitle")), columns, rows, totals, Str(fileName));
    }

    /// <summary>Tên thuộc tính không phân biệt hoa / thường (web gửi snake_case).</summary>
    private static JsonElement Prop(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out var v)) return v;
        foreach (var p in obj.EnumerateObject())
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p.Value;
        return default;
    }

    private static string? Str(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => v.GetString(),
        JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => v.GetRawText(),
        _ => null,
    };
}
