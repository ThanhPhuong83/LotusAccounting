using ScarletSails.Erp.Api.Domain;
using static ScarletSails.Erp.Api.Domain.DebtCollectRules;

namespace ScarletSails.Erp.Tests;

/// <summary>Agent Thu hồi công nợ (254): mức cần nhắc, bước nên làm, lời nhắn.</summary>
public class DebtCollectRulesTests
{
    private static readonly Facts F = new("A", 10_000_000, 2, 10, 10_000_000, null, null, 0, null, null, 0, true, true);
    private static readonly Promise Missed = new(new(2026, 3, 5), 4_000_000, 1_000_000, new(2026, 3, 1));

    [Fact]
    public void Levels()
    {
        Assert.Equal("info", Level(F));
        Assert.Equal("warn", Level(F with { MaxDays = 31 }));
        Assert.Equal("warn", Level(F with { Reminders = 2, LastReminder = DateTime.Today }));
        Assert.Equal("high", Level(F with { MaxDays = 91 }));
        Assert.Equal("high", Level(F with { Broken = Missed }));
        Assert.Equal("high", Level(F with { Limit = 9_000_000 }));
        Assert.Equal("info", Level(F with { Limit = 0 }));       // 0 = không đặt hạn mức
    }

    [Fact]
    public void Next_steps()
    {
        Assert.Equal("email", Next(F));
        Assert.Equal("call", Next(F with { HasEmail = false }));
        Assert.Equal("call", Next(F with { Broken = Missed }));
        Assert.Equal("call", Next(F with { Reminders = 3 }));
        Assert.Equal("resolve", Next(F with { Cases = 1, Broken = Missed }));   // khiếu nại đứng trước mọi thứ
    }

    [Fact]
    public void Notes_state_only_facts()
    {
        Assert.Equal("", Note(F with { MaxDays = 40 }));
        Assert.Contains("bị sót khi xử lý", Note(F with { UsualLate = 0 }));
        Assert.Contains("đã hẹn thanh toán 4.000.000 đồng vào ngày 05/03/2026, đến ngày hẹn chúng tôi mới nhận được 1.000.000 đồng", Note(F with { Broken = Missed }));
        Assert.Contains("chưa nhận được tiền", Note(F with { Broken = Missed with { Received = 0 } }));
    }

    [Theory]
    [InlineData("Quý khách còn 10.000.000 đồng từ ngày 05/03", true)]
    [InlineData("Quý khách còn 10000000 đồng", true)]
    [InlineData("Kính nhờ Quý khách kiểm tra.", true)]
    [InlineData("Chúng tôi tính thêm 5%", false)]                        // 5 chỉ có trong ngày 05/03
    [InlineData("Quý khách đã hẹn ngày 5/3/2026", true)]
    [InlineData("Quý khách đã hẹn ngày 06/03", false)]
    [InlineData("Chúng tôi sẽ khởi kiện theo pháp luật", false)]
    [InlineData("Có 2 khoản quá hạn", true)]
    [InlineData("Quý khách còn 11.000.000 đồng", false)]
    public void Ai_note_numbers_must_exist(string note, bool ok) => Assert.Equal(ok, NoteAllowed(note, "2 khoản quá hạn, tổng 10.000.000. Hẹn 05/03/2026."));

    [Fact]
    public void Note_goes_after_greeting_as_plain_text()
    {
        Assert.Equal("<div><p>Kính gửi A,</p><p>a &lt;b&gt;<br/>c</p><p>d</p><p>Nội dung</p></div>", Insert("<div><p>Kính gửi A,</p><p>Nội dung</p></div>", " a <b>\nc\n\nd "));
        Assert.Equal("<p>x</p>", Insert("<p>x</p>", "  "));
        Assert.Equal("<p>n</p>không có đoạn", Insert("không có đoạn", "n"));
    }
}
