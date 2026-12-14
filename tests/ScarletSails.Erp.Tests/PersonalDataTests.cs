using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

public class PersonalDataTests
{
    private static readonly DateTime Today = new(2026, 12, 14);

    [Fact]
    public void Due_on_from_configured_days()
    {
        Assert.Equal(new DateTime(2026, 12, 24), PdpRules.DueOn(new DateTime(2026, 12, 14, 15, 30, 0), 10));
        Assert.Null(PdpRules.DueOn(Today, null));
        Assert.Null(PdpRules.DueOn(Today, 0));
    }

    [Theory]
    [InlineData("partner", 5, null, "access", true, null)]
    [InlineData("other", null, "Nguyen Van A", "delete", true, null)]
    [InlineData("partner", null, null, "access", true, "Chọn đối tượng")]
    [InlineData("other", null, " ", "access", true, "tên chủ thể")]
    [InlineData("x", null, "A", "access", true, "Chọn chủ thể")]
    [InlineData("other", null, "A", "sell", true, "loại yêu cầu")]
    [InlineData("other", null, "A", "access", false, "ngày nhận")]
    public void Validate_request(string type, int? partner, string? name, string kind, bool hasDate, string? error)
    {
        var e = PdpRules.ValidateRequest(type, partner, name, kind, hasDate ? Today : null, Today);
        if (error is null) Assert.Empty(e); else Assert.Contains(e, x => x.Contains(error));
    }

    [Fact]
    public void Received_not_in_future() => Assert.Contains(PdpRules.ValidateRequest("other", null, "A", "access", Today.AddDays(1), Today), x => x.Contains("sau hôm nay"));

    [Fact]
    public void Anonymize_fields_whitelist()
    {
        Assert.Empty(PdpRules.ValidateFields(["phone", "email", "id_card_no"]));
        Assert.Contains(PdpRules.ValidateFields([]), x => x.Contains("ít nhất một"));
        Assert.Contains(PdpRules.ValidateFields(["name"]), x => x.Contains("không ẩn danh được"));
        Assert.Contains(PdpRules.ValidateFields(["tax_code"]), x => x.Contains("không ẩn danh được"));
        Assert.Contains(PdpRules.ValidateFields(["phone; drop table partners"]), x => x.Contains("không ẩn danh được"));
    }
}
