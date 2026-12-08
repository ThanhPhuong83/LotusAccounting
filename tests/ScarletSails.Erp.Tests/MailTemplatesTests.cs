using ScarletSails.Erp.Api.Domain;
using Xunit;
using static ScarletSails.Erp.Api.Domain.MailTemplates;

namespace ScarletSails.Erp.Tests;

public class MailTemplatesTests
{
    private static readonly Dictionary<string, string> V = new()
    {
        ["ten_khach"] = "Công ty A & B <C>", ["tong_qua_han"] = "1.000.000", ["ngay"] = "08/12/2026",
        ["bang_hoa_don"] = "<table><tr><td>HD1</td></tr></table>", ["chu_ky"] = "<p>Trân trọng</p>",
    };
    private static readonly HashSet<string> Html = ["bang_hoa_don", "chu_ky"];

    [Fact]
    public void Body_escapes_text_fields_and_keeps_block_fields_as_html()
    {
        var html = RenderBody("Kính gửi {{ten_khach}},\nnợ {{tong_qua_han}} đồng\n\n{{bang_hoa_don}}\n\n{{ chu_ky }}", V, Html);
        Assert.Contains("<p>Kính gửi Công ty A &amp; B &lt;C&gt;,<br/>nợ 1.000.000 đồng</p>", html);
        Assert.Contains("<div style=\"margin:0 0 12px\"><table><tr><td>HD1</td></tr></table></div>", html);
        Assert.DoesNotContain("<p><table>", html);
        Assert.Contains("<p>Trân trọng</p>", html);
    }

    [Fact]
    public void Typed_html_in_the_template_is_shown_as_text()
    {
        Assert.Contains("&lt;script&gt;", RenderBody("<script>alert(1)</script>", V, Html));
    }

    [Fact]
    public void Subject_replaces_fields_on_one_line()
    {
        Assert.Equal("Nhắc nợ Công ty A & B <C> ngày 08/12/2026", RenderSubject("Nhắc nợ {{ten_khach}}\nngày {{ngay}}", V));
    }

    [Fact]
    public void Validation_reports_unknown_fields_duplicates_and_blocks_in_subject()
    {
        Assert.Null(Validate([DefaultDebt], DebtFields));
        Assert.Contains("{{ten_kach}}", Validate([new(0, "A", "Kính gửi {{ten_kach}}")], DebtFields));
        Assert.Contains("chỉ một mẫu", Validate([new(0, "A", "B"), new(0, "C", "D")], DebtFields));
        Assert.Contains("tiêu đề không dùng được", Validate([new(30, "{{bang_hoa_don}}", "B")], DebtFields));
        Assert.Contains("không được trống", Validate([new(0, " ", "B")], DebtFields));
    }

    [Fact]
    public void Level_is_the_highest_min_days_not_above_the_overdue_days()
    {
        Template[] list = [new(0, "nhẹ", "x"), new(30, "vừa", "x"), new(60, "gắt", "x")];
        Assert.Equal("nhẹ", Pick(list, 29, DefaultDebt).Subject);
        Assert.Equal("vừa", Pick(list, 30, DefaultDebt).Subject);
        Assert.Equal("gắt", Pick(list, 400, DefaultDebt).Subject);
        Assert.Same(DefaultDebt, Pick([new(30, "vừa", "x")], 10, DefaultDebt));
    }
}
