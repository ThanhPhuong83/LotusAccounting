using System.Text.Json;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>AI trên máy người dùng qua CLI (248): đổi hội thoại sang chữ, đọc trả lời, đọc kết quả claude / codex.</summary>
public class AiCliTests
{
    private static JsonElement J(object o) => JsonSerializer.SerializeToElement(o);
    private static readonly List<(string, JsonElement)> Talk =
    [
        ("user", J(new[] { new { type = "text", text = "Ai nợ nhiều nhất?" } })),
        ("assistant", J(new object[] { new { type = "thinking", thinking = "bí mật" }, new { type = "tool_use", id = "t1", name = "balances", input = new { account = "131" } } })),
        ("user", J(new[] { new { type = "tool_result", tool_use_id = "t1", content = "{\"top\":\"A\"}", is_error = false } })),
    ];

    [Fact]
    public void Hoi_thoai_thanh_chu_bo_khoi_suy_nghi()
    {
        var p = AiCli.Prompt(Talk, true, false);
        Assert.Contains("Người dùng: Ai nợ nhiều nhất?", p);
        Assert.Contains("[Bạn đã gọi công cụ balances với {\"account\":\"131\"}]", p);
        Assert.Contains("[Kết quả công cụ balances]: {\"top\":\"A\"}", p);
        Assert.DoesNotContain("bí mật", p);
        Assert.Contains("không gọi lại công cụ đã gọi", p);
        Assert.Contains("Không gọi công cụ nữa", AiCli.Prompt(Talk, true, true));
        Assert.Equal("Chào", AiCli.Prompt([("user", J(new[] { new { type = "text", text = "Chào" } }))], false, false).Trim());
    }

    [Fact]
    public void Goi_trung_cong_cu_chi_tinh_tu_cau_hoi_gan_nhat()
    {
        Assert.True(AiCli.AlreadyCalled(Talk, "balances", J(new { account = "131" })));
        Assert.False(AiCli.AlreadyCalled(Talk, "balances", J(new { account = "331" })));
        Assert.False(AiCli.AlreadyCalled([.. Talk, ("user", J(new[] { new { type = "text", text = "Hỏi lại" } }))], "balances", J(new { account = "131" })));
    }

    [Fact]
    public void Chi_dan_co_dinh_kem_chu_ky_cong_cu()
    {
        var s = AiCli.System("Bạn là trợ lý.", [("balances", "Số dư", new() { ["account"] = new { type = "string", description = "mã TK" }, ["side"] = new { type = "string", @enum = new[] { "no", "co" } } }, ["account"])]);
        Assert.Contains("- balances(account: string — mã TK; side?: no|co): Số dư", s);
        Assert.Contains("\"answer\"", s);
        Assert.Equal("Bạn là trợ lý.", AiCli.System("Bạn là trợ lý. ", []));   // không có công cụ: không ép khuôn JSON
        Assert.Contains("\"items\"", AiCli.Signature("propose", new() { ["lines"] = new { type = "array", items = new { type = "object" } } }, []));
    }

    [Theory]
    [InlineData("{\"answer\":\"5\"}", null, "5")]
    [InlineData("```json\n{\"answer\": \"a {b}\"}\n```", null, "a {b}")]
    [InlineData("{\"tool\":\"x\",\"input\":{\"a\":1}}", "x", null)]
    [InlineData("Không phải JSON", null, "Không phải JSON")]
    [InlineData("{\"khac\":1}", null, "{\"khac\":1}")]
    public void Doc_tra_loi(string text, string? tool, string? answer)
    {
        var r = AiCli.ParseReply(text);
        Assert.Equal((tool, answer), (r.Tool, r.Answer));
        if (tool is not null) Assert.Equal(1, r.Input.GetProperty("a").GetInt32());
    }

    [Fact]
    public void Ket_qua_claude()
    {
        const string ok = """{"type":"result","is_error":false,"result":"OK","usage":{"input_tokens":3,"cache_creation_input_tokens":100,"cache_read_input_tokens":1000,"output_tokens":7}}""";
        var o = AiCli.Parse("claude", "{\"type\":\"system\"}\n" + ok + "\n", "", 0);
        Assert.Equal(("OK", 203L, 7L, null), (o.Text, o.InputWeighted, o.Out, o.Error));
        Assert.Contains("/login", AiCli.Parse("claude", """{"type":"result","is_error":true,"result":"Invalid API key · Please run /login"}""", "", 1).Error);
        Assert.Contains("không trả kết quả", AiCli.Parse("claude", "rác", "lỗi gì đó", 1).Error);
    }

    [Fact]
    public void Ket_qua_codex()
    {
        var o = AiCli.Parse("codex", """
            {"type":"turn.started"}
            {"type":"item.completed","item":{"type":"reasoning","text":"nghĩ"}}
            {"type":"item.completed","item":{"type":"agent_message","text":"OK"}}
            {"type":"turn.completed","usage":{"input_tokens":1200,"cached_input_tokens":1000,"output_tokens":9}}
            """, "", 0);
        Assert.Equal(("OK", 300L, 9L, null), (o.Text, o.InputWeighted, o.Out, o.Error));
        var e = AiCli.Parse("codex", "{\"type\":\"error\",\"message\":\"{\\\"error\\\":{\\\"message\\\":\\\"The 'x' model is not supported when using Codex\\\",\\\"code\\\":\\\"model_not_found\\\"}}\"}", "", 1).Error!;
        Assert.Contains("cập nhật Codex", e);
    }

    [Fact]
    public void Ten_mo_hinh_khong_chen_duoc_lenh()
    {
        Assert.Equal("sonnet", AiCli.Model("claude", null));
        Assert.Equal("", AiCli.Model("codex", " "));
        foreach (var bad in new[] { "opus & calc", "a|b", "-x", "\"", "a b", "$(x)" }) Assert.Throws<ErpException>(() => AiCli.Model("claude", bad));
        Assert.Equal([("claude", "2.1.179"), ("codex", "")], AiCli.ParseEngines("claude 2.1.179;la 1;codex;claude 1"));
    }
}
