using ScarletSails.Erp.Api.Features;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>TK của thư nhắc: 131 / 136 / 138 nhắc khoản phải thu quá hạn, 331 nhắc nhà cung cấp giao hàng cho khoản trả trước.</summary>
public class DebtReminderAccountTests
{
    [Theory]
    [InlineData(null, "131")]
    [InlineData(" ", "131")]
    [InlineData("1311", "1311")]
    [InlineData("136", "136")]
    [InlineData("1388", "1388")]
    [InlineData(" 331 ", "331")]
    [InlineData("3311", "3311")]
    public void Accepted_accounts(string? input, string expected) => Assert.Equal(expected, DebtReminderService.AccountOf(input));

    [Theory]
    [InlineData("141")]
    [InlineData("1121")]
    [InlineData("333")]
    [InlineData("131' or '1'='1")]
    [InlineData("131111111111111111111")]
    public void Rejected_accounts(string input) => Assert.Throws<ErpException>(() => DebtReminderService.AccountOf(input));

    [Fact]
    public void Prepay_only_for_331()
    {
        Assert.True(DebtReminderService.IsPrepay("331"));
        Assert.True(DebtReminderService.IsPrepay("3311"));
        Assert.False(DebtReminderService.IsPrepay("1388"));
        Assert.False(DebtReminderService.IsPrepay("131"));
    }
}
