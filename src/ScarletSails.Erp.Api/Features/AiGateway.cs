using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;
using Dapper;
using Microsoft.AspNetCore.DataProtection;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Một lượt trả lời của mô hình, quy về dạng khối của Claude Messages API (text / tool_use / thinking…).</summary>
public sealed record AiTurn(List<JsonElement> Blocks, string? Stop, long InputTokens, long OutputTokens);

/// <summary>Tin nhắn hội thoại dạng chuẩn: role user / assistant, nội dung là mảng khối kiểu Claude (lưu trong ai_messages.content).</summary>
public sealed record AiMessage(string Role, JsonElement Content);

/// <summary>Công cụ gửi cho mô hình (tên, mô tả, JSON schema tham số).</summary>
public sealed record AiToolSpec(string Name, string Description, Dictionary<string, object> Properties, List<string> Required);

/// <summary>Lỗi gọi nhà cung cấp AI: thông báo cho người dùng + token đã dùng trước khi lỗi (để ghi nhật ký).</summary>
public sealed class AiCallException(string message, int status) : ErpException(message, status);

/// <summary>
/// Cổng gọi AI (183): giải nhà cung cấp theo đơn vị (dòng của đơn vị → mặc định hệ thống → cấu hình máy chủ), gọi Claude (SDK) hoặc dịch vụ chuẩn OpenAI
/// (HTTP), quy kết quả về dạng khối chung; kiểm hạn mức tháng và ghi nhật ký ai_usage.
/// </summary>
public sealed class AiGateway(AssistantOptions opt, IDataProtectionProvider dp, AiCliRelay cli, ILogger<AiGateway> log)
{
    private readonly IDataProtector _protector = dp.CreateProtector("ScarletSails.Erp.AiKey.v1");
    private readonly ConcurrentDictionary<string, IAnthropicClient> _clients = new();
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(3) };

    public string Protect(string key) => _protector.Protect(key);

    public string? Unprotect(string? enc)
    {
        if (string.IsNullOrEmpty(enc)) return null;
        try { return _protector.Unprotect(enc); }
        catch (System.Security.Cryptography.CryptographicException)
        {
            throw new ErpException("Không đọc được khoá AI đã lưu (khoá mã hoá máy chủ đã thay đổi) — quản trị nhập lại khoá ở Quản trị AI.", 503);
        }
    }

    /// <summary>Máy chủ có khoá Claude qua cấu hình / biến môi trường (dùng khi nhà cung cấp Claude không lưu khoá, hoặc chưa cấu hình gì).</summary>
    public bool ServerClaudeKey => !string.IsNullOrWhiteSpace(opt.ApiKey)
        || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY"))
        || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ANTHROPIC_AUTH_TOKEN"))
        || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ANTHROPIC_PROFILE"))
        || Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "anthropic"));

    private sealed class ProviderRow
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public string Kind { get; set; } = "";
        public string Model { get; set; } = "";
        public string? Endpoint { get; set; }
        public string? ApiKeyEnc { get; set; }
        public string? Effort { get; set; }
        public int MaxOutputTokens { get; set; }
    }

    /// <summary>Nhà cung cấp dùng cho đơn vị. Không giải mã khoá khi <paramref name="withKey"/> = false (màn trạng thái).</summary>
    /// <param name="userId">Người đang hỏi: bật AI trên máy mình và máy đang chạy thì dùng máy đó (248). Việc chạy tự động không truyền.</param>
    public async Task<AiProviderConfig> ResolveAsync(IDbConnection conn, int? companyId, bool withKey = true, int? userId = null)
    {
        if (userId is int uid && companyId is int cid && await AiCliRelay.ResolveAsync(conn, cid, uid) is { } own) return own;
        var rows = await conn.QueryAsync<ProviderRow>("""
            select id as "Id", company_id as "CompanyId", kind as "Kind", model as "Model", endpoint as "Endpoint", api_key_enc as "ApiKeyEnc",
                   effort as "Effort", max_output_tokens as "MaxOutputTokens"
            from ai_providers where is_active and (company_id = @companyId or company_id is null)
            order by company_id is null
            """, new { companyId });
        var r = rows.FirstOrDefault();
        if (r is null)
            return new AiProviderConfig(AiRules.KindAnthropic, opt.Model, opt.BaseUrl, opt.ApiKey, opt.Effort is "low" or "medium" or "high" ? opt.Effort : null,
                16000, "config");
        return new AiProviderConfig(r.Kind, r.Model, r.Endpoint, withKey ? Unprotect(r.ApiKeyEnc) : null, r.Effort, r.MaxOutputTokens,
            r.CompanyId is null ? "system" : "company", r.Id);
    }

    /// <summary>Cấu hình đủ để gọi: Claude có khoá (lưu hoặc của máy chủ); chuẩn OpenAI có địa chỉ (khoá đã kiểm khi lưu).</summary>
    public bool Ready(AiProviderConfig c, bool hasStoredKey)
        => c.Kind == AiRules.KindCli || (c.Kind == AiRules.KindOpenAi ? !string.IsNullOrWhiteSpace(c.Endpoint) : hasStoredKey || ServerClaudeKey);

    // ---------------- Hạn mức + nhật ký ----------------

    public sealed record QuotaState(bool SystemEnabled, bool UserEnabled, long Limit, long Used, bool Custom);

    public static async Task<QuotaState> QuotaAsync(IDbConnection conn, int userId)
    {
        var s = await conn.QuerySingleAsync<(bool Enabled, long Default)>("select enabled, default_monthly_tokens from ai_settings where id = 1");
        var row = await conn.QuerySingleOrDefaultAsync("select monthly_tokens, enabled from ai_user_quotas where user_id = @userId", new { userId });
        (long? Monthly, bool Enabled)? q = row is null ? null : ((long?)row.monthly_tokens, (bool)row.enabled);
        var used = await conn.ExecuteScalarAsync<long>("""
            select coalesce(sum(input_tokens + output_tokens), 0) from ai_usage where user_id = @userId and at >= date_trunc('month', now())
            """, new { userId });
        return new QuotaState(s.Enabled, q?.Enabled ?? true, AiRules.EffectiveLimit(q?.Monthly, s.Default), used, q?.Monthly is not null);
    }

    /// <summary>Kiểm trước khi gọi: tắt hệ thống / người dùng bị chặn / hết hạn mức → ghi nhật ký rồi báo lỗi.</summary>
    public static async Task GuardAsync(IDbConnection conn, int companyId, int userId, string feature)
    {
        var q = await QuotaAsync(conn, userId);
        var reason = AiRules.Block(q.SystemEnabled, q.UserEnabled, q.Limit, q.Used);
        if (reason is null) return;
        var quota = q.SystemEnabled && q.UserEnabled;
        await LogAsync(conn, companyId, userId, feature, null, quota ? "quota" : "disabled", 0, 0, reason, 0);
        throw new ErpException(reason, quota ? 429 : 403);
    }

    /// <summary>Ghi nhật ký sau khi gọi AI bằng kết nối mới, ngắn: nơi gọi không giữ kết nối trong lúc chờ AI trả lời (AI trên máy người dùng cũng mở kết nối).</summary>
    public static async Task LogAsync(Db db, int? companyId, int? userId, string feature, AiProviderConfig? c, string status,
        long inTok, long outTok, string? error, long durationMs, long? conversationId = null, int masked = 0)
    {
        await using var conn = await db.OpenAsync(CancellationToken.None);
        await LogAsync(conn, companyId, userId, feature, c, status, inTok, outTok, error, durationMs, conversationId, masked);
    }

    public static Task LogAsync(IDbConnection conn, int? companyId, int? userId, string feature, AiProviderConfig? c, string status,
        long inTok, long outTok, string? error, long durationMs, long? conversationId = null, int masked = 0)
        => conn.ExecuteAsync("""
            insert into ai_usage(company_id, user_id, feature, provider_kind, provider_source, model, input_tokens, output_tokens, status, error, duration_ms,
                                 conversation_id, masked)
            values (@companyId, @userId, @feature, @kind, @source, @model, @inTok, @outTok, @status, @error, @ms, @conversationId, @masked)
            """, new
        {
            companyId, userId, feature, kind = c?.Kind, source = c?.Source, model = c?.Model, inTok, outTok, status,
            error = error is { Length: > 500 } ? error[..500] : error, ms = (int)Math.Min(durationMs, int.MaxValue), conversationId, masked,
        });

    // ---------------- Bảo vệ dữ liệu (185) ----------------

    public static async Task<AiPrivacySettings> PrivacyAsync(IDbConnection conn)
        => await conn.QuerySingleOrDefaultAsync<AiPrivacySettings>($"select {AiPrivacySettings.SelectColumns} from ai_privacy where id = 1") ?? new AiPrivacySettings();

    /// <summary>Bộ che cho một lượt gọi: nạp danh sách đối tượng của đơn vị khi bật che tên khách hàng / nhà cung cấp.</summary>
    public static async Task<AiMasker> MaskerAsync(IDbConnection conn, int companyId, AiPrivacySettings s)
    {
        var partners = s.MaskPartnerName
            ? await conn.QueryAsync<PartnerRef>("select code as \"Code\", name as \"Name\" from partners where company_id = @companyId", new { companyId })
            : [];
        return new AiMasker(s, partners);
    }

    /// <summary>Câu hỏi chứa từ khoá chặn: ghi nhật ký (không ghi nội dung câu hỏi) rồi báo lỗi.</summary>
    public static async Task BlockCheckAsync(IDbConnection conn, int companyId, int userId, string feature, AiPrivacySettings s, string question)
    {
        if (AiMasker.BlockedKeyword(question, s.BlockedKeywords) is not { } k) return;
        await LogAsync(conn, companyId, userId, feature, null, "blocked", 0, 0, $"từ khoá chặn: {k}", 0);
        throw new ErpException($"Câu hỏi có nội dung bị chặn theo chính sách sử dụng AI (từ khoá \"{k}\"). Hãy hỏi về số liệu kế toán.", 400);
    }

    // ---------------- Gọi mô hình ----------------

    /// <param name="stream">Có thì gọi dạng luồng (187): chữ mô hình viết được đẩy dần qua observer; kết quả cuối giống gọi thường.</param>
    public async Task<AiTurn> CallAsync(AiProviderConfig c, string system, IReadOnlyList<AiMessage> messages, IReadOnlyList<AiToolSpec>? tools,
        CancellationToken ct, int? maxTokens = null, AiStreamObserver? stream = null)
        => c.Kind == AiRules.KindCli ? await cli.CallAsync(c, system, messages, tools, ct, stream)
            : c.Kind == AiRules.KindOpenAi
            ? await CallOpenAiAsync(c, system, messages, tools, maxTokens ?? c.MaxOutputTokens, ct, stream)
            : await CallAnthropicAsync(c, system, messages, tools, maxTokens ?? c.MaxOutputTokens, ct, stream);

    private IAnthropicClient Client(AiProviderConfig c)
    {
        var key = c.ApiKey ?? opt.ApiKey;
        var baseUrl = string.IsNullOrWhiteSpace(c.Endpoint) ? null : c.Endpoint.Trim();
        return _clients.GetOrAdd($"{MfaRules.Hash(key ?? "")}|{baseUrl}", _ =>
        {
            IAnthropicClient cl = string.IsNullOrWhiteSpace(key) ? new AnthropicClient() : new AnthropicClient { ApiKey = key };
            return baseUrl is null ? cl : cl.WithOptions(o => o with { BaseUrl = baseUrl });
        });
    }

    private static BetaMessageParam ToParam(AiMessage m)
    {
        var blocks = m.Content.EnumerateArray().Select(b => new BetaContentBlockParam(b)).ToList();
        return m.Role == "user" ? new BetaUserMessageParam { Content = blocks } : new BetaAssistantMessageParam { Content = blocks };
    }

    private async Task<AiTurn> CallAnthropicAsync(AiProviderConfig c, string system, IReadOnlyList<AiMessage> messages, IReadOnlyList<AiToolSpec>? tools,
        int maxTokens, CancellationToken ct, AiStreamObserver? stream)
    {
        var p = new MessageCreateParams
        {
            Model = c.Model,
            MaxTokens = maxTokens,
            System = system,
            Messages = messages.Select(ToParam).ToList(),
            // Câu hỏi bị bộ lọc an toàn từ chối thì máy chủ tự chuyển mô hình dự phòng trong cùng lượt gọi.
            Betas = ["server-side-fallback-2026-07-01"],
            Fallbacks = new Default(),
        };
        if (tools is { Count: > 0 })
            p = p with
            {
                Tools = tools.Select(t => (BetaToolUnion)new BetaTool
                {
                    Name = t.Name, Description = t.Description,
                    InputSchema = new() { Properties = t.Properties.ToDictionary(x => x.Key, x => JsonSerializer.SerializeToElement(x.Value)), Required = t.Required },
                }).ToList(),
            };
        if (c.Effort is not null)
            p = p with { OutputConfig = new BetaOutputConfig { Effort = c.Effort switch { "low" => Effort.Low, "high" => Effort.High, _ => Effort.Medium } } };
        try
        {
            if (stream is not null)
            {
                // Luồng: gom sự kiện thô (JSON) — giữ đủ mọi loại khối (thinking + chữ ký, redacted_thinking, fallback…) để gửi lại đúng như API trả.
                var acc = new AnthropicStreamAccumulator();
                await foreach (var ev in Client(c).Beta.Messages.CreateStreaming(p, ct))
                {
                    var text = acc.Apply(ev.Json);
                    if (acc.InputTokens > 0) stream.PartialInputTokens = acc.InputTokens;
                    if (!string.IsNullOrEmpty(text)) await stream.Text(text);
                }
                return acc.Result();
            }
            var resp = await Client(c).Beta.Messages.Create(p, ct);
            return new AiTurn(resp.Content.Select(b => b.Json).ToList(), resp.StopReason?.Raw(), resp.Usage.InputTokens, resp.Usage.OutputTokens);
        }
        catch (AnthropicUnauthorizedException) { throw new AiCallException("Khoá Claude API không hợp lệ — kiểm tra ở Quản trị AI.", 503); }
        catch (AnthropicRateLimitException) { throw new AiCallException("Claude API đang giới hạn lượt gọi — thử lại sau ít phút.", 429); }
        catch (Anthropic5xxException e)
        {
            log.LogWarning(e, "Claude API lỗi phía máy chủ / quá tải");
            throw new AiCallException("Claude API đang bận hoặc quá tải — thử lại sau ít phút.", 503);
        }
        catch (AnthropicBadRequestException e)
        {
            log.LogWarning(e, "Claude API từ chối yêu cầu");
            throw new AiCallException("Claude API từ chối yêu cầu (kiểm tra tên mô hình / mức suy nghĩ ở Quản trị AI, hoặc mở hội thoại mới).", 502);
        }
        catch (AnthropicServiceException e)
        {
            log.LogWarning(e, "Claude API lỗi");
            throw new AiCallException("Không gọi được Claude API — thử lại sau.", 502);
        }
        catch (AnthropicIOException e)
        {
            log.LogWarning(e, "Không kết nối được Claude API");
            throw new AiCallException("Máy chủ không kết nối được Claude API — kiểm tra mạng / địa chỉ.", 502);
        }
    }

    // ---------------- Chuẩn OpenAI (chat completions) ----------------

    /// <summary>Đổi hội thoại dạng khối Claude sang messages của chuẩn OpenAI (bỏ khối suy nghĩ; tool_use → tool_calls; tool_result → role tool).</summary>
    public static JsonArray ToOpenAiMessages(string system, IReadOnlyList<AiMessage> messages)
    {
        var arr = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = system } };
        foreach (var m in messages)
        {
            var blocks = m.Content.ValueKind == JsonValueKind.Array ? m.Content.EnumerateArray().ToList() : [];
            string Type(JsonElement b) => b.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
            var text = string.Join("\n\n", blocks.Where(b => Type(b) == "text").Select(b => b.GetProperty("text").GetString()).Where(s => !string.IsNullOrEmpty(s)));
            if (m.Role == "user")
            {
                foreach (var tr in blocks.Where(b => Type(b) == "tool_result"))
                {
                    var content = tr.TryGetProperty("content", out var cc)
                        ? cc.ValueKind == JsonValueKind.String ? cc.GetString()
                          : string.Join("\n", cc.EnumerateArray().Where(x => Type(x) == "text").Select(x => x.GetProperty("text").GetString()))
                        : "";
                    var isErr = tr.TryGetProperty("is_error", out var e) && e.ValueKind == JsonValueKind.True;
                    arr.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = tr.GetProperty("tool_use_id").GetString(), ["content"] = (isErr ? "LỖI: " : "") + content });
                }
                var images = blocks.Where(b => Type(b) == "image").Select(b => b.GetProperty("source")).ToList();
                if (images.Count > 0)
                {
                    // Ảnh (247): khối image của Claude → image_url kiểu data URL.
                    var parts = new JsonArray(images.Select(s => (JsonNode)new JsonObject
                    {
                        ["type"] = "image_url",
                        ["image_url"] = new JsonObject { ["url"] = $"data:{s.GetProperty("media_type").GetString()};base64,{s.GetProperty("data").GetString()}" },
                    }).ToArray());
                    if (text.Length > 0) parts.Add(new JsonObject { ["type"] = "text", ["text"] = text });
                    arr.Add(new JsonObject { ["role"] = "user", ["content"] = parts });
                }
                else if (text.Length > 0) arr.Add(new JsonObject { ["role"] = "user", ["content"] = text });
            }
            else
            {
                var calls = blocks.Where(b => Type(b) == "tool_use").Select(b => (JsonNode)new JsonObject
                {
                    ["id"] = b.GetProperty("id").GetString(), ["type"] = "function",
                    ["function"] = new JsonObject { ["name"] = b.GetProperty("name").GetString(), ["arguments"] = b.GetProperty("input").GetRawText() },
                }).ToArray();
                var msg = new JsonObject { ["role"] = "assistant", ["content"] = text.Length > 0 ? text : null };
                if (calls.Length > 0) msg["tool_calls"] = new JsonArray(calls);
                if (text.Length > 0 || calls.Length > 0) arr.Add(msg);
            }
        }
        return arr;
    }

    /// <summary>Đổi trả lời chuẩn OpenAI về khối Claude + lý do dừng tương ứng.</summary>
    public static AiTurn FromOpenAi(JsonElement root)
    {
        var choice = root.GetProperty("choices")[0];
        var msg = choice.GetProperty("message");
        var blocks = new List<JsonElement>();
        if (msg.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(c.GetString()))
            blocks.Add(JsonSerializer.SerializeToElement(new { type = "text", text = c.GetString() }));
        if (msg.TryGetProperty("tool_calls", out var calls) && calls.ValueKind == JsonValueKind.Array)
            foreach (var call in calls.EnumerateArray())
            {
                var fn = call.GetProperty("function");
                var args = fn.TryGetProperty("arguments", out var a) ? a.ValueKind == JsonValueKind.String ? a.GetString() : a.GetRawText() : "{}";
                JsonElement input;
                try { input = JsonDocument.Parse(string.IsNullOrWhiteSpace(args) ? "{}" : args).RootElement.Clone(); }
                catch (JsonException) { input = JsonSerializer.SerializeToElement(new { }); }
                if (input.ValueKind != JsonValueKind.Object) input = JsonSerializer.SerializeToElement(new { });
                var id = call.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString() : "call_" + Guid.NewGuid().ToString("N")[..12];
                blocks.Add(JsonSerializer.SerializeToElement(new { type = "tool_use", id, name = fn.GetProperty("name").GetString(), input }));
            }
        var finish = choice.TryGetProperty("finish_reason", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
        var hasCalls = blocks.Any(b => b.GetProperty("type").GetString() == "tool_use");
        var stop = finish switch
        {
            "length" => "max_tokens",
            "content_filter" => "refusal",
            _ when hasCalls => "tool_use",
            _ => "end_turn",
        };
        long inTok = 0, outTok = 0;
        if (root.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object)
        {
            if (u.TryGetProperty("prompt_tokens", out var pt) && pt.ValueKind == JsonValueKind.Number) inTok = pt.GetInt64();
            if (u.TryGetProperty("completion_tokens", out var ctk) && ctk.ValueKind == JsonValueKind.Number) outTok = ctk.GetInt64();
        }
        return new AiTurn(blocks, stop, inTok, outTok);
    }

    private async Task<AiTurn> CallOpenAiAsync(AiProviderConfig c, string system, IReadOnlyList<AiMessage> messages, IReadOnlyList<AiToolSpec>? tools,
        int maxTokens, CancellationToken ct, AiStreamObserver? stream)
    {
        var body = new JsonObject
        {
            ["model"] = c.Model,
            ["messages"] = ToOpenAiMessages(system, messages),
            ["max_completion_tokens"] = maxTokens,
        };
        if (stream is not null)
        {
            body["stream"] = true;
            body["stream_options"] = new JsonObject { ["include_usage"] = true };   // số token ở đoạn cuối (OpenAI, Azure, Ollama, LM Studio…)
        }
        if (tools is { Count: > 0 })
            body["tools"] = new JsonArray(tools.Select(t => (JsonNode)new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject
                {
                    ["name"] = t.Name, ["description"] = t.Description,
                    ["parameters"] = JsonSerializer.SerializeToNode(new { type = "object", properties = t.Properties, required = t.Required }),
                },
            }).ToArray());
        using var req = new HttpRequestMessage(HttpMethod.Post, c.Endpoint!.Trim()) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        if (!string.IsNullOrEmpty(c.ApiKey))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", c.ApiKey);
            req.Headers.TryAddWithoutValidation("api-key", c.ApiKey);   // Azure OpenAI dùng api-key
        }
        HttpResponseMessage resp;
        try { resp = await Http.SendAsync(req, stream is null ? HttpCompletionOption.ResponseContentRead : HttpCompletionOption.ResponseHeadersRead, ct); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new AiCallException("Dịch vụ AI không trả lời kịp (quá 3 phút).", 504); }
        catch (HttpRequestException e)
        {
            log.LogWarning(e, "Không kết nối được dịch vụ AI chuẩn OpenAI");
            throw new AiCallException("Máy chủ không kết nối được dịch vụ AI — kiểm tra địa chỉ / mạng.", 502);
        }
        using (resp)
        {
            if (stream is not null && resp.IsSuccessStatusCode)
                return await ReadOpenAiStreamAsync(resp, stream, ct);
            var text = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                log.LogWarning("Dịch vụ AI chuẩn OpenAI trả {Status}: {Body}", (int)resp.StatusCode, text.Length > 500 ? text[..500] : text);
                throw resp.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new AiCallException("Khoá API không hợp lệ hoặc không có quyền — kiểm tra ở Quản trị AI.", 503),
                    HttpStatusCode.TooManyRequests => new AiCallException("Dịch vụ AI đang giới hạn lượt gọi — thử lại sau ít phút.", 429),
                    HttpStatusCode.NotFound => new AiCallException("Dịch vụ AI báo không tìm thấy (kiểm tra địa chỉ / tên mô hình ở Quản trị AI).", 502),
                    >= HttpStatusCode.InternalServerError => new AiCallException("Dịch vụ AI đang bận hoặc lỗi — thử lại sau.", 503),
                    _ => new AiCallException("Dịch vụ AI từ chối yêu cầu: " + ErrorText(text), 502),
                };
            }
            try { return FromOpenAi(JsonDocument.Parse(text).RootElement); }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
            {
                log.LogWarning(e, "Trả lời dịch vụ AI không đúng chuẩn OpenAI");
                throw new AiCallException("Trả lời của dịch vụ AI không đúng chuẩn chat completions.", 502);
            }
        }
    }

    /// <summary>Đọc luồng SSE chuẩn chat completions: từng dòng "data: {…}" tới "data: [DONE]".</summary>
    private async Task<AiTurn> ReadOpenAiStreamAsync(HttpResponseMessage resp, AiStreamObserver stream, CancellationToken ct)
    {
        var acc = new OpenAiStreamAccumulator();
        using var reader = new StreamReader(await resp.Content.ReadAsStreamAsync(ct), Encoding.UTF8);
        try
        {
            while (await reader.ReadLineAsync(ct) is { } line)
            {
                if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                var data = line[5..].Trim();
                if (data == "[DONE]") break;
                if (data.Length == 0) continue;
                var text = acc.Apply(data);
                if (acc.PromptTokens is long pt) stream.PartialInputTokens = pt;
                if (!string.IsNullOrEmpty(text)) await stream.Text(text);
            }
        }
        catch (JsonException e)
        {
            log.LogWarning(e, "Luồng trả lời dịch vụ AI không đúng chuẩn OpenAI");
            throw new AiCallException("Trả lời của dịch vụ AI không đúng chuẩn chat completions.", 502);
        }
        catch (IOException e) when (!ct.IsCancellationRequested)
        {
            log.LogWarning(e, "Mất kết nối khi đọc luồng dịch vụ AI");
            throw new AiCallException("Mất kết nối với dịch vụ AI giữa chừng — thử lại.", 502);
        }
        return acc.Result();
    }

    /// <summary>Thông báo lỗi ngắn từ thân trả lời ({error:{message}}), không lộ toàn bộ thân.</summary>
    private static string ErrorText(string body)
    {
        try
        {
            var r = JsonDocument.Parse(body).RootElement;
            if (r.TryGetProperty("error", out var e))
            {
                var m = e.ValueKind == JsonValueKind.String ? e.GetString() : e.TryGetProperty("message", out var mm) ? mm.GetString() : null;
                if (!string.IsNullOrWhiteSpace(m)) return m.Length > 200 ? m[..200] : m;
            }
        }
        catch (JsonException) { }
        return "(không rõ lý do)";
    }

    /// <summary>Kiểm tra kết nối: một lượt gọi rất ngắn; trả chữ mô hình trả lời + thời gian.</summary>
    public async Task<(string Text, long In, long Out, long Ms)> TestAsync(AiProviderConfig c, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var turn = await CallAsync(c with { Effort = null }, "Bạn là công cụ kiểm tra kết nối.",
            [new AiMessage("user", JsonSerializer.SerializeToElement(new[] { new { type = "text", text = "Trả lời đúng một từ: OK" } }))], null, ct, 256);
        var text = string.Join(" ", turn.Blocks.Where(b => b.GetProperty("type").GetString() == "text").Select(b => b.GetProperty("text").GetString()));
        return (text.Length > 200 ? text[..200] : text, turn.InputTokens, turn.OutputTokens, sw.ElapsedMilliseconds);
    }
}
