using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dapper;
using Microsoft.AspNetCore.DataProtection;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Một dòng sản lượng gửi HRM (lương sản phẩm): ngày, mã nhân viên, mã công đoạn lương, số làm, số lỗi, mã nguồn (dùng lại khi gửi lại để HRM cập nhật, không thêm dòng).</summary>
public sealed record HrmOutputLine(
    [property: JsonPropertyName("workDate")] string WorkDate,
    [property: JsonPropertyName("employeeCode")] string EmployeeCode,
    [property: JsonPropertyName("operationCode")] string OperationCode,
    [property: JsonPropertyName("quantity")] decimal Quantity,
    [property: JsonPropertyName("defectQty")] decimal DefectQty,
    [property: JsonPropertyName("sourceRef")] string SourceRef,
    [property: JsonPropertyName("note")] string? Note);

public sealed record HrmEmployee(string Code, string Name, string? Department, DateTime? DateOut);

public sealed record HrmSendResult(int Added, int Updated, int Unchanged, List<string> Errors, string Message);

/// <summary>
/// Kết nối HRM (275): khoá API lưu mã hoá; kéo nhân viên (GET /api/public/v1/employees, phạm vi hr.read), gửi sản lượng
/// (POST /api/public/v1/production/outputs, phạm vi production.write, header Idempotency-Key). Phản hồi của HRM dạng { success, message, data, errors }.
/// </summary>
public sealed class HrmClient(IDataProtectionProvider dp)
{
    private readonly IDataProtector _protector = dp.CreateProtector("ScarletSails.Erp.HrmKey.v1");
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string Protect(string key) => _protector.Protect(key);

    public string Unprotect(string enc)
    {
        try { return _protector.Unprotect(enc); }
        catch (CryptographicException) { throw new ErpException("Không đọc được khoá API HRM đã lưu (khoá mã hoá máy chủ đã đổi). Quản trị nhập lại khoá ở thẻ Kết nối HRM.", 503); }
    }

    public sealed record Conn(string BaseUrl, string Key, bool SyncTeam, string SendWhen);

    public async Task<Conn> ConnAsync(System.Data.IDbConnection db, int companyId)
    {
        var r = await db.QuerySingleOrDefaultAsync<(string? Url, string Enc, bool SyncTeam, string SendWhen)>(
            "select base_url, api_key_enc, sync_team, send_when from hrm_connections where company_id = @companyId", new { companyId });
        if (r.Url is null) throw new ErpException("Chưa khai kết nối HRM. Quản trị khai ở Sản lượng công nhân, thẻ Kết nối HRM.");
        return new(r.Url.TrimEnd('/'), Unprotect(r.Enc), r.SyncTeam, r.SendWhen);
    }

    public static string CheckUrl(string? url)
    {
        var u = (url ?? "").Trim().TrimEnd('/');
        if (!Uri.TryCreate(u, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") || !string.IsNullOrEmpty(uri.Query))
            throw new ErpException("Địa chỉ HRM dạng https://hrm.congty.vn (không có đường dẫn API, không có ?).");
        if (uri.Scheme == "http" && !uri.IsLoopback) throw new ErpException("Địa chỉ HRM phải dùng https (khoá API gửi kèm mỗi lần gọi).");
        return u;
    }

    private static HttpRequestMessage Req(HttpMethod m, Conn c, string path)
    {
        var req = new HttpRequestMessage(m, c.BaseUrl + path);
        req.Headers.TryAddWithoutValidation("X-Api-Key", c.Key);
        req.Headers.TryAddWithoutValidation("User-Agent", "ScarletSails-ERP");
        return req;
    }

    private static async Task<JsonElement> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        HttpResponseMessage res;
        try { res = await Http.SendAsync(req, ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new ErpException(ex is TaskCanceledException ? "HRM không trả lời trong 60 giây." : $"Không kết nối được HRM: {ex.Message}", 502);
        }
        using (res)
        {
            var text = await res.Content.ReadAsStringAsync(ct);
            JsonElement body = default;
            try { body = JsonDocument.Parse(text).RootElement.Clone(); } catch (JsonException) { }
            var msg = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
            if (!res.IsSuccessStatusCode)
                throw new ErpException($"HRM trả lỗi {(int)res.StatusCode}: {msg ?? (text.Length > 200 ? text[..200] : text)}", 502);
            if (body.ValueKind != JsonValueKind.Object) throw new ErpException("HRM trả về không đúng dạng.", 502);
            return body;
        }
    }

    public async Task<List<HrmEmployee>> EmployeesAsync(Conn c, CancellationToken ct = default)
    {
        using var req = Req(HttpMethod.Get, c, "/api/public/v1/employees?take=1000");
        var body = await SendAsync(req, ct);
        if (!body.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) throw new ErpException("HRM trả danh sách nhân viên không đúng dạng.", 502);
        static string? S(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        return [.. data.EnumerateArray().Select(e => new HrmEmployee(S(e, "employeeCode")?.Trim() ?? "", S(e, "fullName")?.Trim() ?? "", S(e, "departmentName")?.Trim(),
            DateTime.TryParse(S(e, "dateOut"), out var d) ? d : null)).Where(e => e.Code.Length > 0 && e.Name.Length > 0)];
    }

    public async Task<HrmSendResult> SendOutputsAsync(Conn c, List<HrmOutputLine> lines, bool dryRun, CancellationToken ct = default)
    {
        var payload = JsonSerializer.Serialize(new { lines }, Json);
        using var req = Req(HttpMethod.Post, c, "/api/public/v1/production/outputs" + (dryRun ? "?dryRun=true" : ""));
        req.Content = new StringContent(payload, Encoding.UTF8, "application/json");
        // Cùng nội dung thì cùng khoá: gửi lại khi mất kết nối, HRM trả lại kết quả cũ.
        if (!dryRun) req.Headers.TryAddWithoutValidation("Idempotency-Key", "erp-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)))[..40].ToLowerInvariant());
        var body = await SendAsync(req, ct);
        var data = body.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object ? d : default;
        int N(string k) => data.ValueKind == JsonValueKind.Object && data.TryGetProperty(k, out var v) && v.TryGetInt32(out var n) ? n : 0;
        var errors = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("errors", out var e) && e.ValueKind == JsonValueKind.Array
            ? e.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList() : [];
        return new(N("added"), N("updated"), N("unchanged"), errors, body.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "");
    }

    /// <summary>Lỗi từng dòng HRM trả dạng "Dòng 3 (…): …" — số dòng tính từ 1 theo thứ tự đã gửi.</summary>
    public static Dictionary<int, string> RowErrors(IEnumerable<string> errors)
    {
        var r = new Dictionary<int, string>();
        foreach (var e in errors)
        {
            var m = System.Text.RegularExpressions.Regex.Match(e, @"^Dòng\s+(\d+)");
            if (m.Success && int.TryParse(m.Groups[1].Value, out var n)) r[n] = e.Length > 500 ? e[..500] : e;
        }
        return r;
    }

    public static string LineHash(HrmOutputLine l) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{l.WorkDate}|{l.EmployeeCode}|{l.OperationCode}|{l.Quantity:0.###}|{l.DefectQty:0.###}"))).ToLowerInvariant();
}
