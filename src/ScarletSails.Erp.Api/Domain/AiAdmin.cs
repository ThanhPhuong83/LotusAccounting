namespace ScarletSails.Erp.Api.Domain;

/// <summary>Mẫu cấu hình sẵn cho màn Quản trị AI (chọn để điền địa chỉ; mô hình người quản trị tự nhập trừ Claude).</summary>
public sealed record AiPreset(string Code, string Name, string Kind, string Endpoint, string Model, bool Local, string Note);

/// <summary>Cấu hình nhà cung cấp đã giải (khoá đã giải mã). Source: company | system | config | user (máy của chính người hỏi — các trường Cli*).</summary>
public sealed record AiProviderConfig(string Kind, string Model, string? Endpoint, string? ApiKey, string? Effort, int MaxOutputTokens, string Source,
    int? ProviderId = null, int? UserId = null, int? CompanyId = null, string? CliEngine = null, string? CliModel = null);

/// <summary>Quy tắc quản trị AI (183): kiểm cấu hình nhà cung cấp, địa chỉ nội bộ, che khoá, hạn mức tháng.</summary>
public static class AiRules
{
    public const string KindAnthropic = "anthropic", KindOpenAi = "openai", KindCli = "cli";
    /// <summary>Loại khai được ở Quản trị AI; "cli" do từng người tự bật trên máy mình (248).</summary>
    public static readonly string[] Kinds = [KindAnthropic, KindOpenAi];
    public static readonly string[] Efforts = ["low", "medium", "high"];

    public static readonly IReadOnlyDictionary<string, string> KindLabels = new Dictionary<string, string>
    {
        [KindAnthropic] = "Claude (Anthropic)",
        [KindOpenAi] = "Chuẩn OpenAI (chat completions)",
        [KindCli] = "Tài khoản AI trên máy người dùng",
    };

    public static readonly IReadOnlyDictionary<string, string> FeatureLabels = new Dictionary<string, string>
    {
        ["chat"] = "Hỏi đáp số liệu",
        ["insights"] = "Nhận xét tình hình tài chính",
        ["test"] = "Kiểm tra kết nối",
        ["errors"] = "Phân tích nhóm lỗi",
        ["help"] = "Hộp chat hướng dẫn",
        ["scan"] = "Đọc ảnh phiếu nhập kho",
        ["agent"] = "Agent tự động",
    };

    public static readonly IReadOnlyDictionary<string, string> StatusLabels = new Dictionary<string, string>
    {
        ["ok"] = "Thành công",
        ["error"] = "Lỗi",
        ["quota"] = "Hết hạn mức",
        ["disabled"] = "Bị chặn",
        ["blocked"] = "Chặn theo từ khoá",
        ["cancelled"] = "Người dùng dừng",
    };

    public static readonly IReadOnlyList<AiPreset> Presets =
    [
        new("claude", "Claude (Anthropic)", KindAnthropic, "", "claude-opus-5-5", false,
            "Khoá từ console.anthropic.com. Để trống địa chỉ = api.anthropic.com; điền khi đi qua cổng / proxy nội bộ."),
        new("openai", "OpenAI", KindOpenAi, "https://api.openai.com/v1/chat/completions", "", false, "Khoá từ platform.openai.com. Nhập tên mô hình."),
        new("azure-openai", "Azure OpenAI", KindOpenAi,
            "https://<resource>.openai.azure.com/openai/deployments/<deployment>/chat/completions?api-version=<phiên bản>", "", false,
            "Thay <resource>, <deployment>, <phiên bản> theo Azure. Khoá là api-key của Azure."),
        new("ollama", "Ollama (máy nội bộ)", KindOpenAi, "http://localhost:11434/v1/chat/completions", "", true,
            "Chạy trên chính máy chủ ERP; dữ liệu không ra ngoài. Mô hình phải hỗ trợ gọi công cụ (tools). Không cần khoá."),
        new("lmstudio", "LM Studio (máy nội bộ)", KindOpenAi, "http://localhost:1234/v1/chat/completions", "", true,
            "Bật Local Server trong LM Studio; nhập đúng tên mô hình đang nạp. Không cần khoá."),
        new("other", "Dịch vụ khác theo chuẩn OpenAI", KindOpenAi, "https://", "", false, "Địa chỉ đầy đủ tới …/chat/completions."),
    ];

    /// <summary>Địa chỉ trên chính máy chủ (localhost / 127.x / ::1 / host.docker.internal) — cho phép http, không bắt buộc khoá.</summary>
    public static bool IsLocalEndpoint(string? endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint) || !Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var u)) return false;
        return u.IsLoopback || u.Host.Equals("host.docker.internal", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Kiểm cấu hình trước khi lưu. <paramref name="hasKey"/>: đã có khoá lưu hoặc đang nhập khoá mới.</summary>
    public static List<string> ValidateProvider(string kind, string? model, string? endpoint, string? effort, int maxOutputTokens, bool hasKey)
    {
        var errs = new List<string>();
        if (!Kinds.Contains(kind)) errs.Add("Loại nhà cung cấp không hợp lệ.");
        if (string.IsNullOrWhiteSpace(model)) errs.Add("Chưa nhập tên mô hình.");
        else if (model.Trim().Length > 100) errs.Add("Tên mô hình tối đa 100 ký tự.");
        var ep = endpoint?.Trim();
        if (kind == KindOpenAi && string.IsNullOrEmpty(ep)) errs.Add("Chuẩn OpenAI: nhập địa chỉ đầy đủ tới …/chat/completions.");
        if (!string.IsNullOrEmpty(ep))
        {
            if (ep.Length > 500) errs.Add("Địa chỉ tối đa 500 ký tự.");
            else if (!Uri.TryCreate(ep, UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http") || ep.Contains('<'))
                errs.Add("Địa chỉ không hợp lệ.");
            else if (u.Scheme == "http" && !IsLocalEndpoint(ep))
                errs.Add("Địa chỉ phải dùng https (http chỉ cho dịch vụ chạy trên chính máy chủ ERP: localhost).");
            else if (!string.IsNullOrEmpty(u.UserInfo)) errs.Add("Không ghi tên đăng nhập / mật khẩu trong địa chỉ — dùng ô khoá.");
        }
        if (effort is not null && !Efforts.Contains(effort)) errs.Add("Mức suy nghĩ không hợp lệ.");
        if (effort is not null && kind != KindAnthropic) errs.Add("Mức suy nghĩ chỉ dùng cho Claude.");
        if (maxOutputTokens is < 256 or > 64000) errs.Add("Số token trả lời tối đa từ 256 đến 64000.");
        // Claude không khoá: dùng khoá trong biến môi trường máy chủ (ANTHROPIC_API_KEY / Assistant__ApiKey) như trước 183.
        if (kind == KindOpenAi && !hasKey && !IsLocalEndpoint(ep)) errs.Add("Dịch vụ ngoài máy chủ cần khoá API.");
        return errs;
    }

    /// <summary>Che khoá: chỉ hiện 4 ký tự cuối.</summary>
    public static string? MaskKey(string? key)
        => string.IsNullOrEmpty(key) ? null : key.Length <= 8 ? "••••" : "••••" + key[^4..];

    /// <summary>Hạn mức áp dụng: riêng của người dùng (nếu có) hoặc mặc định. 0 = không giới hạn.</summary>
    public static long EffectiveLimit(long? userLimit, long defaultLimit) => userLimit ?? defaultLimit;

    /// <summary>Lý do chặn trước khi gọi AI (null = được gọi).</summary>
    public static string? Block(bool systemEnabled, bool userEnabled, long limit, long used)
    {
        if (!systemEnabled) return "Quản trị đã tắt chức năng AI.";
        if (!userEnabled) return "Tài khoản của bạn đang bị tạm ngừng dùng AI — liên hệ quản trị.";
        if (limit > 0 && used >= limit) return $"Bạn đã dùng hết hạn mức AI tháng này ({used:N0} / {limit:N0} token) — liên hệ quản trị để nâng hạn mức.";
        return null;
    }

    public static List<string> ValidateQuota(long? monthlyTokens)
        => monthlyTokens is < 0 or > 10_000_000_000 ? ["Hạn mức từ 0 (không giới hạn) đến 10 tỷ token / tháng."] : [];
}
