using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Hộp chat hướng dẫn (241): kiểm câu hỏi, làm sạch lịch sử, giới hạn đoạn hướng dẫn, chỉ dẫn hệ thống.</summary>
public class HelpChatRulesTests
{
    [Fact]
    public void Question_trims_and_rejects_empty_or_too_long()
    {
        Assert.Equal("Lập phiếu chi?", HelpChatRules.Question("  Lập phiếu chi?  "));
        Assert.Throws<ErpException>(() => HelpChatRules.Question("   "));
        Assert.Throws<ErpException>(() => HelpChatRules.Question(new string('a', 2001)));
    }

    [Fact]
    public void History_keeps_last_turns_alternating_user_first_assistant_last()
    {
        var turns = new List<HelpTurn>
        {
            new("assistant", "Chào bạn"),            // lời chào mở đầu: bỏ (phải bắt đầu bằng người dùng)
            new("user", "Câu 1"), new("assistant", "Đáp 1"),
            new("user", "Câu 2"), new("user", "bổ sung"), // cùng vai liền nhau: gộp
            new("system", "lạ"), new("assistant", " "), // vai lạ / rỗng: bỏ
            new("assistant", "Đáp 2"),
            new("user", "Câu 3 chưa có trả lời"),      // cuối là người dùng: bỏ (câu mới là lượt kế tiếp)
        };
        var h = HelpChatRules.History(turns);
        Assert.Equal(["user", "assistant", "user", "assistant"], h.Select(x => x.Role));
        Assert.Equal("Câu 2\n\nbổ sung", h[2].Content);
    }

    [Fact]
    public void History_limits_turns_and_length()
    {
        var turns = Enumerable.Range(0, 20).Select(i => new HelpTurn(i % 2 == 0 ? "user" : "assistant", new string('x', 3000))).ToList();
        var h = HelpChatRules.History(turns);
        Assert.True(h.Count <= HelpChatRules.MaxTurns);
        Assert.Equal("user", h[0].Role);
        Assert.All(h, x => Assert.True(x.Content.Length <= HelpChatRules.MaxTurnChars + 1));
        Assert.Empty(HelpChatRules.History(null));
    }

    [Fact]
    public void Sources_limit_count_and_drop_empty()
    {
        var src = Enumerable.Range(0, 8).Select(i => new HelpSource($"k{i}", $"T{i}", i == 0 ? "  " : new string('y', 5000))).ToList();
        var s = HelpChatRules.Sources(src);
        Assert.Equal(HelpChatRules.MaxSources, s.Count);
        Assert.Equal("k1", s[0].Key);
        Assert.All(s, x => Assert.True(x.Text!.Length <= HelpChatRules.MaxSourceChars + 1));
    }

    [Fact]
    public void Prompt_numbers_sources_and_switches_data_note()
    {
        var src = new List<HelpSource> { new("cash/payments", "Phiếu chi", "Bấm Thêm để lập phiếu chi.") };
        var p = HelpChatRules.SystemPrompt("Công ty A", new DateTime(2026, 12, 15), "Phiếu chi", src, data: false);
        Assert.Contains("<huong_dan so=\"1\" man=\"cash/payments\"", p);
        Assert.Contains("Tra dữ liệu thật", p);
        Assert.Contains("15/12/2026", p);
        var d = HelpChatRules.SystemPrompt("Công ty A", DateTime.Today, null, [], data: true);
        Assert.Contains("gọi công cụ tra cứu trước", d);
        Assert.Contains("Không tìm thấy đoạn hướng dẫn", d);
    }
}
