using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

public class IssueTests
{
    [Theory]
    [InlineData("bug", "Lỗi lưu", "Bấm lưu thì báo lỗi", null)]
    [InlineData("x", "A", "B", "Chọn loại")]
    [InlineData(null, "A", "B", "Chọn loại")]
    [InlineData("question", " ", "B", "Tiêu đề")]
    [InlineData("request", "A", "", "Nội dung")]
    public void Validate_new(string? kind, string title, string body, string? error)
    {
        var e = IssueRules.ValidateNew(kind, title, body);
        if (error is null) Assert.Empty(e); else Assert.Contains(e, x => x.Contains(error));
    }

    [Fact]
    public void Title_max_200() => Assert.Contains(IssueRules.ValidateNew("bug", new string('a', 201), "b"), x => x.Contains("Tiêu đề"));

    [Theory]
    [InlineData("open", "in_progress", true, false, true)]
    [InlineData("closed", "open", true, false, true)]
    [InlineData("open", "closed", false, true, true)]
    [InlineData("in_progress", "closed", false, true, true)]
    [InlineData("resolved", "open", false, true, true)]
    [InlineData("closed", "open", false, true, true)]
    [InlineData("open", "resolved", false, true, false)]
    [InlineData("in_progress", "open", false, true, false)]
    [InlineData("open", "closed", false, false, false)]
    [InlineData("open", "open", false, false, true)]
    [InlineData("open", "nope", true, false, false)]
    public void Status_change(string from, string to, bool admin, bool owner, bool ok)
        => Assert.Equal(ok, IssueRules.CanSetStatus(from, to, admin, owner) is null);
}
