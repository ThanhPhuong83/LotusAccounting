using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Kết quả một lượt hỏi trong hộp chat hướng dẫn: câu trả lời, công cụ đã tra (nếu bật "Tra dữ liệu thật"), token.</summary>
public sealed record HelpChatResult(string Answer, List<AssistantService.ToolTrace> Tools, bool UsedData, ChatUsage Usage);

public sealed partial class AssistantService
{
    /// <summary>
    /// Hộp chat hướng dẫn (241): trả lời theo đoạn hướng dẫn màn hình trình duyệt gửi kèm; bật "Tra dữ liệu thật" thì thêm công cụ tra số liệu
    /// chỉ đọc theo quyền. Không có công cụ đề xuất chứng từ, không lưu hội thoại; vẫn kiểm hạn mức, từ khoá chặn, che dữ liệu, ghi nhật ký 'help'.
    /// </summary>
    public async Task<HelpChatResult> HelpAsync(int companyId, int userId, Func<string, bool> can, HelpChatInput input, CancellationToken ct)
    {
        var text = HelpChatRules.Question(input.Message);
        var gate = Busy.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0, ct)) throw new ErpException("Trợ lý đang trả lời câu trước — chờ xong rồi hỏi tiếp.", 429);
        try
        {
            await using var conn = await db.OpenAsync(ct);
            var privacy = await AiGateway.PrivacyAsync(conn);
            await AiGateway.BlockCheckAsync(conn, companyId, userId, "help", privacy, text);
            var cfg = await PrepareAsync(conn, companyId, userId, "help");
            var masker = await AiGateway.MaskerAsync(conn, companyId, privacy);
            var assistant = await ConfigAsync(conn, companyId);
            var docs = await AssistantTools.KnowledgeDocsAsync(conn, companyId);
            var usable = UsableTools(can, assistant, docs.Count > 0);
            // Không bật tra dữ liệu: chỉ còn tra kho kiến thức nội bộ (quy chế, quy trình) — không đụng sổ sách.
            var allowed = input.WithData ? usable : usable.Where(n => n == AssistantTools.KnowledgeToolName).ToHashSet();
            var tools = Tools.Where(t => allowed.Contains(t.Name)).ToList();
            var companyName = await conn.ExecuteScalarAsync<string>("select name from companies where id = @companyId", new { companyId }) ?? "";
            // Trả kết nối trước khi gọi AI và chạy công cụ (mỗi công cụ tự mở kết nối) — không giữ hai kết nối cùng lúc.
            await conn.DisposeAsync();

            var sources = HelpChatRules.Sources(input.Sources);
            var masked = sources.Select(s => s with { Text = masker.MaskText(s.Text ?? "") }).ToList();
            var system = HelpChatRules.SystemPrompt(companyName, DateTime.Today, HelpChatRules.Clip(input.Route, 120), masked,
                    tools.Any(t => t.Name != AssistantTools.KnowledgeToolName))
                + PrivacyNote(masker, privacy, input.WithData && PermLimited(can))
                + ConfigNote(assistant, masker, allowed.Contains(AssistantTools.KnowledgeToolName), "");

            var messages = HelpChatRules.History(input.History)
                .Select(h => new AiMessage(h.Role, Block(new[] { new { type = "text", text = masker.MaskText(h.Content) } }))).ToList();
            messages.Add(new AiMessage("user", Block(new[] { new { type = "text", text = masker.MaskText(text) } })));

            var traces = new List<ToolTrace>();
            long inTok = 0, outTok = 0;
            string answer;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (var round = 0; ; round++)
            {
                AiTurn resp;
                try { resp = await gw.CallAsync(cfg, system, messages, tools.Count > 0 ? tools : null, ct); }
                catch (AiCallException e)
                {
                    await AiGateway.LogAsync(db, companyId, userId, "help", cfg, "error", inTok, outTok, e.Message, sw.ElapsedMilliseconds, masked: masker.Count);
                    throw;
                }
                inTok += resp.InputTokens;
                outTok += resp.OutputTokens;
                var stop = resp.Stop;
                var texts = masker.Unmask(string.Join("\n\n", resp.Blocks.Where(b => Type(b) == "text")
                    .Select(b => b.GetProperty("text").GetString()).Where(t => !string.IsNullOrWhiteSpace(t))));
                var uses = resp.Blocks.Where(b => Type(b) == "tool_use")
                    .Select(b => (ID: b.GetProperty("id").GetString()!, Name: b.GetProperty("name").GetString()!, Input: ToolInput(b.GetProperty("input")))).ToList();

                if (stop == "refusal") { answer = "Mình không trả lời được câu này. Bạn thử hỏi về cách dùng phần mềm hoặc số liệu kế toán nhé."; break; }
                if (stop == "pause_turn") { messages.Add(new AiMessage("assistant", Block(resp.Blocks))); continue; }
                if (uses.Count == 0)
                {
                    answer = string.IsNullOrWhiteSpace(texts) ? "(Trợ lý không trả lời nội dung.)" : texts;
                    if (stop == "max_tokens") answer += "\n\n(Câu trả lời bị cắt do quá dài.)";
                    break;
                }
                if (round >= opt.MaxToolRounds || stop != "tool_use")
                {
                    answer = (texts + (stop == "tool_use" ? "\n\n(Đã tra cứu quá nhiều bước — hãy hỏi cụ thể hơn.)" : "\n\n(Câu trả lời bị cắt — hãy hỏi hẹp hơn.)")).Trim();
                    break;
                }
                messages.Add(new AiMessage("assistant", Block(resp.Blocks)));
                // Chỉ công cụ đọc có trong lượt này; tên khác (kể cả công cụ đề xuất chứng từ) bị RunAsync từ chối vì không thuộc allowed.
                var outs = await Task.WhenAll(uses.Select(async u =>
                {
                    var (o, e) = await AssistantTools.RunAsync(db, companyId, u.Name, u.Input, log, allowed, new ToolCaller(userId, can));
                    return (output: e ? masker.MaskText(o) : masker.MaskJson(o), isError: e);
                }));
                for (var k = 0; k < uses.Count; k++)
                    traces.Add(new ToolTrace(uses[k].Name, JsonSerializer.SerializeToElement(uses[k].Input), outs[k].isError,
                        outs[k].isError ? outs[k].output : $"{outs[k].output.Length:N0} ký tự số liệu"));
                messages.Add(new AiMessage("user", Block(uses.Select((u, k) => new { type = "tool_result", tool_use_id = u.ID, content = outs[k].output, is_error = outs[k].isError }).ToList())));
            }
            await AiGateway.LogAsync(db, companyId, userId, "help", cfg, "ok", inTok, outTok, null, sw.ElapsedMilliseconds, masked: masker.Count);
            return new HelpChatResult(answer, traces, traces.Any(t => t.Name != AssistantTools.KnowledgeToolName), new ChatUsage(inTok, outTok));
        }
        finally
        {
            gate.Release();
        }
    }
}
