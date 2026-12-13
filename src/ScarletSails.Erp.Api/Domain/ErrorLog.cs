using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một lần lỗi cần ghi (API / tiến trình nền / trình duyệt). Đã chuẩn hoá + che; ghi xuống CSDL ở ErrorLogWriter.</summary>
public sealed record ErrorRecord
{
    public required string Kind { get; init; }
    public required string Ref { get; init; }
    public DateTime At { get; init; } = DateTime.UtcNow;
    public int? CompanyId { get; init; }
    public int? UserId { get; init; }
    public string? Method { get; init; }
    public string? Path { get; init; }
    public string? PathKey { get; init; }
    public int? StatusCode { get; init; }
    public string? Source { get; init; }
    public string? Context { get; init; }
    public required string ExceptionType { get; init; }
    public required string Message { get; init; }
    public string? Detail { get; init; }
    public string? SqlState { get; init; }
    public string? Location { get; init; }
    public string? Ip { get; init; }
    public string? UserAgent { get; init; }
    public required string Fingerprint { get; init; }
}

public sealed record ErrorDiagnosis(string Cause, string Fix);

public sealed record ErrorLogSettingsInput(int RetentionDays, bool NotifyEnabled, string? NotifyEmails, int? NotifyCompanyId, int NotifyIntervalMinutes);

public sealed record ErrorStatusInput(string Status, string? Resolution);

public sealed record ClientErrorInput(string? Message, string? Stack, string? Url, string? Source, int? Line, int? Column, string? Component, string? Kind);

public static partial class ErrorRules
{
    public const string KindApi = "api", KindJob = "job", KindWeb = "web";
    public const int MaxMessage = 2000, MaxDetail = 20000, MaxContext = 2000;
    /// <summary>Mỗi nhóm giữ tối đa chừng này lần gần nhất (xoá bớt khi dọn định kỳ) — lỗi lặp liên tục không làm phình bảng.</summary>
    public const int MaxEventsPerGroup = 500;

    public static readonly IReadOnlyDictionary<string, string> KindLabels = new Dictionary<string, string>
    {
        [KindApi] = "API", [KindJob] = "Tiến trình nền", [KindWeb] = "Trình duyệt",
    };

    public static readonly IReadOnlyDictionary<string, string> StatusLabels = new Dictionary<string, string>
    {
        ["new"] = "Mới", ["reviewed"] = "Đã xem", ["fixed"] = "Đã sửa", ["ignored"] = "Bỏ qua",
    };

    public static string Cut(string? s, int max) => string.IsNullOrEmpty(s) ? "" : s.Length <= max ? s : s[..max] + "…";

    // ---------------- Mã lỗi ----------------

    private const string RefAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    /// <summary>Mã lỗi báo cho người dùng: 10 ký tự dễ đọc (bỏ 0/O, 1/I), dạng XXXXX-XXXXX.</summary>
    public static string NewRef()
    {
        Span<byte> b = stackalloc byte[10];
        RandomNumberGenerator.Fill(b);
        var sb = new StringBuilder(11);
        for (var i = 0; i < 10; i++)
        {
            if (i == 5) sb.Append('-');
            sb.Append(RefAlphabet[b[i] % RefAlphabet.Length]);
        }
        return sb.ToString();
    }

    public static bool IsRef(string? s) => s is not null && RefRe().IsMatch(s.Trim().ToUpperInvariant());

    // ---------------- Chuẩn hoá để gom ----------------

    /// <summary>Thông điệp để gom: số, GUID, chuỗi hex dài → #; khoảng trắng gộp; tối đa 500 ký tự. Giữ tên cột / bảng / ràng buộc.</summary>
    public static string NormalizeMessage(string? message)
    {
        var s = message ?? "";
        s = GuidRe().Replace(s, "#");
        s = HexRe().Replace(s, "#");
        s = NumberRe().Replace(s, "#");
        s = SpaceRe().Replace(s, " ").Trim();
        return s.Length > 500 ? s[..500] : s;
    }

    /// <summary>Đường dẫn để gom: bỏ query / hash-query; đoạn là số / GUID / hex dài → {id}.</summary>
    public static string? NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var p = path.Trim();
        var q = p.IndexOfAny(['?', '#']);
        var hash = "";
        // Đường dẫn web dạng /#/sys/x?… — giữ phần màn hình sau #.
        var h = p.IndexOf("#/", StringComparison.Ordinal);
        if (h >= 0)
        {
            hash = p[(h + 1)..];
            var hq = hash.IndexOf('?');
            if (hq >= 0) hash = hash[..hq];
            p = p[..h];
            q = p.IndexOf('?');
        }
        if (q >= 0) p = p[..q];
        static string Seg(string x) => string.Join('/', x.Split('/').Select(s =>
            s.Length > 0 && (s.All(char.IsAsciiDigit) || GuidRe().IsMatch(s) && GuidRe().Match(s).Length == s.Length || s.Length >= 16 && s.All(char.IsAsciiHexDigit)) ? "{id}" : s));
        var r = Seg(p) + (hash.Length > 0 ? "#" + Seg(hash) : "");
        return r.Length > 300 ? r[..300] : r;
    }

    private static readonly string[] SensitiveKeys = ["code", "state", "token", "ticket", "password", "pass", "secret", "key", "sig", "signature", "otp", "session", "apikey", "access_token"];

    public static bool SensitiveKey(string key)
    {
        var k = key.ToLowerInvariant();
        return SensitiveKeys.Any(s => k == s || k.EndsWith("_" + s, StringComparison.Ordinal) || k.EndsWith(s, StringComparison.Ordinal) && s.Length >= 5);
    }

    /// <summary>Query string để lưu: giá trị của khoá nhạy cảm (mã đăng nhập, token, mật khẩu…) thay bằng ***. Tối đa 500 ký tự.</summary>
    public static string SanitizeQuery(string? query)
    {
        if (string.IsNullOrEmpty(query) || query == "?") return "";
        var body = query.StartsWith('?') ? query[1..] : query;
        var parts = body.Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p =>
        {
            var eq = p.IndexOf('=');
            var key = Uri.UnescapeDataString((eq < 0 ? p : p[..eq]).Replace('+', ' '));
            return eq >= 0 && SensitiveKey(key) ? p[..eq] + "=***" : p;
        });
        var r = "?" + string.Join('&', parts);
        return r.Length > 500 ? r[..500] : r;
    }

    /// <summary>Địa chỉ trang web để lưu: query (cả sau #) chỉ giữ khoá không nhạy cảm.</summary>
    public static string SanitizeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        var u = url.Trim();
        var sb = new StringBuilder();
        var i = 0;
        while (i < u.Length)
        {
            var q = u.IndexOf('?', i);
            if (q < 0) { sb.Append(u, i, u.Length - i); break; }
            sb.Append(u, i, q - i);
            var end = u.IndexOf('#', q);
            if (end < 0) end = u.Length;
            sb.Append(SanitizeQuery(u[q..end]));
            i = end;
        }
        var r = sb.ToString();
        return r.Length > 500 ? r[..500] : r;
    }

    // ---------------- Vị trí trong mã ----------------

    /// <summary>
    /// Dòng stack đầu tiên thuộc phần mềm (.NET: "at ScarletSails.… in …\X.cs:line n"; JS: tệp trong /src/ hoặc /assets/).
    /// Trả (vị trí hiển thị, khoá gom — chỉ tên tệp, không số dòng để gom qua các bản build).
    /// </summary>
    public static (string? Location, string? FileKey) AppFrame(string? stack)
    {
        if (string.IsNullOrEmpty(stack)) return (null, null);
        foreach (var raw in stack.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Contains("ScarletSails.", StringComparison.Ordinal) && line.StartsWith("at ", StringComparison.Ordinal))
            {
                var m = NetFrameRe().Match(line);
                var method = m.Success ? m.Groups["m"].Value : line[3..];
                method = ArgsRe().Replace(method, "()");
                var file = m.Success && m.Groups["f"].Success ? Path.GetFileName(m.Groups["f"].Value.Replace('\\', '/')) : null;
                var ln = m.Success && m.Groups["l"].Success ? m.Groups["l"].Value : null;
                var shortMethod = method.StartsWith("ScarletSails.Erp.Api.", StringComparison.Ordinal) ? method["ScarletSails.Erp.Api.".Length..] : method;
                var loc = file is null ? shortMethod : $"{shortMethod} ({file}{(ln is null ? "" : ":" + ln)})";
                return (Cut(loc, 300), file ?? Cut(MethodKeyRe().Replace(shortMethod, ""), 200));
            }
            var js = JsFrameRe().Match(line);
            if (js.Success && !line.Contains("node_modules", StringComparison.Ordinal))
            {
                var file = js.Groups["f"].Value;
                var name = file[(file.LastIndexOf('/') + 1)..];
                var q = name.IndexOf('?');
                if (q >= 0) name = name[..q];
                var fn = js.Groups["fn"].Success ? js.Groups["fn"].Value.Trim() : null;
                var loc = $"{(string.IsNullOrEmpty(fn) ? "" : fn + " ")}({name}:{js.Groups["l"].Value})";
                // Tệp build có mã băm (index-AbC123.js) → bỏ mã băm khi gom.
                return (Cut(loc, 300), BuildHashRe().Replace(name, "$1$2") + (string.IsNullOrEmpty(fn) ? "" : "|" + fn));
            }
        }
        return (null, null);
    }

    public static string Fingerprint(string kind, string exceptionType, string normalizedMessage, string? fileKey, string? pathKey, string? sqlState)
    {
        var key = string.Join('\u001f', kind, exceptionType, sqlState ?? "", normalizedMessage, fileKey ?? "", pathKey ?? "");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
    }

    // ---------------- Phân tích nhanh (quy tắc cục bộ) ----------------

    /// <summary>Gợi ý nguyên nhân / cách xử lý theo mã lỗi PostgreSQL, loại ngoại lệ, thông điệp. Không đủ căn cứ thì nói rõ.</summary>
    public static ErrorDiagnosis Diagnose(string kind, string? exceptionType, string? message, string? sqlState, string? detail)
    {
        var type = exceptionType ?? "";
        var text = (message ?? "") + "\n" + (detail ?? "");
        bool Has(string s) => text.Contains(s, StringComparison.OrdinalIgnoreCase);

        switch (sqlState)
        {
            case "42703":
            case "42P01":
            case "42883":
                return new("Câu lệnh SQL dùng cột / bảng / hàm không có trong CSDL: CSDL chưa chạy đủ migration hoặc mã truy vấn sai tên.",
                    "Kiểm tra bảng schema_migrations đã có migration mới nhất của bản đang chạy (khởi động lại API để tự chạy migration); nếu đã đủ thì sửa truy vấn ở vị trí nêu trong stack.");
            case "23502":
                return new("Ghi dữ liệu thiếu giá trị cho cột bắt buộc (NOT NULL) mà màn hình / API không kiểm trước.",
                    "Xem tên cột trong thông điệp; bổ sung kiểm tra bắt buộc ở API (báo lỗi nghiệp vụ rõ ràng) hoặc giá trị mặc định đúng nghiệp vụ.");
            case "23514":
                return new("Dữ liệu vi phạm ràng buộc kiểm tra (CHECK) của CSDL — giá trị ngoài miền cho phép.",
                    "Xem tên ràng buộc trong thông điệp; thêm kiểm tra tương ứng ở API để báo lỗi nghiệp vụ thay vì lỗi hệ thống.");
            case "22001":
                return new("Giá trị dài hơn độ dài tối đa của cột.", "Giới hạn độ dài ở màn hình / API theo đúng cột, hoặc nới độ dài cột bằng migration mới nếu nghiệp vụ cần.");
            case "22003":
                return new("Số vượt phạm vi kiểu số của cột (tràn số).", "Kiểm tra dữ liệu nhập (số tiền / số lượng quá lớn) và kiểu cột; thêm kiểm tra giới hạn ở API.");
            case "22P02":
            case "22007":
            case "22008":
                return new("Giá trị không đúng định dạng kiểu dữ liệu (số / ngày) khi CSDL chuyển kiểu.", "Kiểm tra tham số truyền vào truy vấn ở vị trí nêu trong stack.");
            case "40001":
            case "40P01":
                return new("Xung đột giao dịch đồng thời (deadlock / serialization) — hai thao tác cùng ghi một dữ liệu.",
                    "Thường tự hết khi thử lại; lặp lại nhiều thì xem thứ tự khoá dòng của các thao tác cùng lúc (tính giá, ghi sổ, tiến trình nền).");
            case "53300":
            case "53400":
                return new("CSDL hết kết nối cho phép.", "Kiểm tra max_connections của PostgreSQL và Max Pool Size trong chuỗi kết nối; tìm truy vấn treo giữ kết nối (pg_stat_activity).");
            case "57014":
                return new("Truy vấn bị huỷ do quá thời gian chờ (statement_timeout) hoặc bị dừng.", "Xem truy vấn chậm (EXPLAIN ANALYZE), thu hẹp điều kiện lọc hoặc bổ sung chỉ mục.");
            case "57P01":
            case "57P03":
            case "08006":
            case "08001":
                return new("Kết nối CSDL bị ngắt / CSDL đang khởi động lại.", "Kiểm tra dịch vụ PostgreSQL và nhật ký của nó; lỗi thoáng qua khi khởi động lại CSDL thì không cần xử lý.");
            case "53100":
                return new("Máy chủ CSDL hết dung lượng đĩa.", "Giải phóng / mở rộng đĩa của PostgreSQL ngay; kiểm tra bản sao lưu và WAL.");
        }

        if (kind == KindWeb)
        {
            if (Has("Failed to fetch dynamically imported module") || Has("ChunkLoadError") || Has("Importing a module script failed") || Has("error loading dynamically imported module"))
                return new("Trình duyệt đang giữ bản web cũ trong khi máy chủ đã cập nhật bản mới (tệp giao diện cũ không còn).",
                    "Người dùng tải lại trang (Ctrl+F5). Thường xuất hiện ngay sau khi triển khai bản mới, tự hết.");
            if (Has("ResizeObserver loop"))
                return new("Cảnh báo của trình duyệt khi bảng / khung đổi kích thước liên tục — không ảnh hưởng dữ liệu.", "Có thể chuyển nhóm lỗi sang Bỏ qua.");
            if (type is "TypeError" && (Has("undefined") || Has("null")))
                return new("Màn hình đọc thuộc tính của giá trị chưa có (undefined / null) — thường do dữ liệu API thiếu trường hoặc chưa tải xong.",
                    "Xem vị trí trong stack và màn hình (đường dẫn #/…) để tái hiện; bổ sung kiểm tra giá trị rỗng.");
            if (Has("Script error"))
                return new("Lỗi từ tập lệnh khác nguồn (tiện ích trình duyệt / nhúng ngoài) — trình duyệt ẩn chi tiết.", "Thường do tiện ích mở rộng của trình duyệt; lặp nhiều thì hỏi người dùng tắt tiện ích để thử.");
        }

        if (type.Contains("NpgsqlException", StringComparison.Ordinal) || Has("Failed to connect to") || Has("No such host is known") && Has("Npgsql"))
            return new("Không kết nối được CSDL PostgreSQL.", "Kiểm tra dịch vụ PostgreSQL, chuỗi kết nối ConnectionStrings:Erp, tường lửa giữa API và CSDL.");
        if (Has("Error parsing column") || type == "InvalidCastException" && Has("Dapper"))
            return new("Kiểu dữ liệu cột trong CSDL khác kiểu thuộc tính trong mã (đọc bằng Dapper).", "Xem tên cột trong thông điệp; sửa kiểu thuộc tính (vd decimal / long / nullable) hoặc ép kiểu trong câu SQL.");
        if (type is "HttpRequestException" || Has("No connection could be made") || Has("Connection refused"))
            return new("Gọi dịch vụ bên ngoài không thành công (nhà cung cấp HĐĐT, AI, máy chủ thư…).",
                "Kiểm tra địa chỉ / mạng ra ngoài của máy chủ và trạng thái dịch vụ đó; xem tên miền trong chi tiết lỗi.");
        if (type is "TaskCanceledException" or "TimeoutException" || Has("The operation has timed out") || Has("HttpClient.Timeout"))
            return new("Quá thời gian chờ (dịch vụ ngoài hoặc truy vấn chậm).", "Xem lần lỗi có lặp theo giờ cao điểm không; kiểm tra dịch vụ được gọi và truy vấn chậm.");
        if (type is "NullReferenceException")
            return new("Lỗi lập trình: dùng giá trị null chưa kiểm tra.", "Báo đội phát triển kèm vị trí trong stack và mã lỗi; tái hiện bằng đúng thao tác của người dùng.");
        if (type is "OutOfMemoryException" || Has("Insufficient memory"))
            return new("Máy chủ hết bộ nhớ khi xử lý (thường do kết xuất / báo cáo quá lớn).", "Thu hẹp phạm vi kết xuất; kiểm tra bộ nhớ của máy chủ API.");
        if (Has("There is not enough space on the disk") || Has("No space left on device"))
            return new("Máy chủ API hết dung lượng đĩa.", "Giải phóng / mở rộng đĩa (thư mục tệp đính kèm, nhật ký, bản sao lưu).");
        if (type is "UnauthorizedAccessException" || Has("Access to the path"))
            return new("Tiến trình API thiếu quyền đọc / ghi thư mục hoặc tệp.", "Cấp quyền thư mục cho tài khoản chạy dịch vụ (vd Attachments:Path, thư mục khoá Data Protection).");
        if (type is "CryptographicException")
            return new("Không giải mã được dữ liệu đã mã hoá (khoá Data Protection đổi / mất sau khi chuyển máy chủ).",
                "Khôi phục thư mục khoá Data Protection cũ, hoặc nhập lại mật khẩu / khoá bí mật đã lưu (SMTP, AI, LDAP, SSO, HĐĐT).");
        if (type is "JsonException" or "FormatException")
            return new("Dữ liệu không đúng định dạng mong đợi (JSON / số / ngày) — thường từ dịch vụ ngoài hoặc tệp nhập.", "Xem nội dung trong chi tiết lỗi; bổ sung kiểm tra định dạng và báo lỗi nghiệp vụ rõ ràng.");
        if (type is "SmtpException")
            return new("Gửi thư không thành công (máy chủ SMTP từ chối / sai cấu hình).", "Kiểm tra Hệ thống › Cấu hình thư điện tử, gửi thử.");

        return new("Chưa đủ căn cứ để kết luận nguyên nhân bằng quy tắc cục bộ.",
            "Xem chi tiết lỗi và stack, tái hiện thao tác của người dùng (đường dẫn, thời điểm). Có thể dùng Phân tích bằng AI để có gợi ý sâu hơn.");
    }

    // ---------------- Cấu hình ----------------

    /// <summary>Danh sách email nhận báo lỗi (phẩy / chấm phẩy / xuống dòng). Trả lỗi tiếng Việt khi sai.</summary>
    public static List<string> ParseEmails(string? text, out string? error)
    {
        error = null;
        var list = new List<string>();
        foreach (var raw in (text ?? "").Split([',', ';', '\n', '\r', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (raw.Length > 150 || !MailAddress.TryCreate(raw, out var a) || a.Address != raw || !raw.Contains('.'))
            {
                error = $"Email không hợp lệ: {raw}";
                return [];
            }
            if (!list.Contains(raw, StringComparer.OrdinalIgnoreCase)) list.Add(raw);
        }
        if (list.Count > 20) error = "Tối đa 20 email nhận báo lỗi.";
        return list;
    }

    public static string? Validate(ErrorLogSettingsInput i)
    {
        if (i.RetentionDays is < 0 or > 3650) return "Số ngày giữ từ 0 (giữ mãi) đến 3650.";
        if (i.NotifyIntervalMinutes is < 1 or > 1440) return "Giãn cách gửi email từ 1 đến 1440 phút.";
        ParseEmails(i.NotifyEmails, out var err);
        return err;
    }

    [GeneratedRegex(@"^[A-HJ-NP-Z2-9]{5}-[A-HJ-NP-Z2-9]{5}$")] private static partial Regex RefRe();
    [GeneratedRegex(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")] private static partial Regex GuidRe();
    [GeneratedRegex(@"\b[0-9a-fA-F]{16,}\b")] private static partial Regex HexRe();
    [GeneratedRegex(@"\d+(?:[.,]\d+)*")] private static partial Regex NumberRe();
    [GeneratedRegex(@"\s+")] private static partial Regex SpaceRe();
    [GeneratedRegex(@"^at (?<m>.+?)(?: in (?<f>.+?):line (?<l>\d+))?$")] private static partial Regex NetFrameRe();
    [GeneratedRegex(@"\([^()]*\)")] private static partial Regex ArgsRe();
    [GeneratedRegex(@"\.<[^>]*>[^.]*$|<[^>]*>b__[\w]+")] private static partial Regex MethodKeyRe();
    // Chrome: "at fn (http://host/src/x.tsx?t=1:10:5)" / "at http://host/assets/a.js:1:2"; Firefox: "fn@http://host/assets/a.js:1:2".
    [GeneratedRegex(@"^(?:at\s+(?:(?<fn>[^(]+?)\s+\()?|(?<fn>[^@]*)@)(?<f>(?:https?|file)://[^\s)]+?):(?<l>\d+)(?::\d+)?\)?$")] private static partial Regex JsFrameRe();
    [GeneratedRegex(@"^(.+?)-[A-Za-z0-9_]{6,}(\.js)$")] private static partial Regex BuildHashRe();
}
