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
    [Fact]
    public void Each_reminder_kind_has_valid_default_and_own_fields()
    {
        Assert.Equal(7, Kinds.Length);
        // Thư đề nghị gửi hoá đơn (117), thư gửi hoá đơn điện tử (133), thư gửi đơn hàng (259), yêu cầu báo giá (260) không gắn TK nhắc nợ: không bao giờ chọn theo tài khoản.
        Assert.DoesNotContain(new[] { "131", "1388", "331", "3311", "141" }, a => KindOfAccount(a).Key is InvoiceKind or EInvoiceKind or OrderKind or QuoteRequestKind);
        Assert.Contains("{{bang_tra_truoc}}", Validate([new(0, "A", "{{bang_tra_truoc}}")], InvoiceFields));
        foreach (var k in Kinds)
        {
            Assert.Null(Validate([k.Default], k.Fields));
            Assert.Same(k, KindOf(k.Key));
        }
        Assert.Null(KindOf("debt"));
        // Trường của loại này không dùng được ở loại khác.
        Assert.Contains("{{ten_khach}}", Validate([new(0, "A", "Kính gửi {{ten_khach}}")], OtherFields));
        Assert.Contains("{{bang_hoa_don}}", Validate([new(0, "A", "{{bang_hoa_don}}")], PrepayFields));
        Assert.Contains("tiêu đề không dùng được", Validate([new(0, "{{bang_tra_truoc}}", "B")], PrepayFields));
    }

    [Fact]
    public void Kind_follows_the_reminder_account()
    {
        Assert.Equal(DebtKind, KindOfAccount("131").Key);
        Assert.Equal(DebtKind, KindOfAccount("1311").Key);
        Assert.Equal(OtherKind, KindOfAccount("1368").Key);
        Assert.Equal(OtherKind, KindOfAccount("1388").Key);
        Assert.Equal(PrepayKind, KindOfAccount("3311").Key);
        Assert.Equal("phải thu nội bộ", OtherLabel("1368"));
        Assert.Equal("phải thu khác", OtherLabel("1388"));
    }

    [Fact]
    public void Default_prepay_letter_renders_table_block_and_counts()
    {
        var v = new Dictionary<string, string>
        {
            ["ten_ncc"] = "NCC A", ["ten_don_vi"] = "Công ty X", ["ngay"] = "10/12/2026", ["so_khoan"] = "2", ["tong_qua_han"] = "5.000.000",
            ["bang_tra_truoc"] = "<table><tr><td>BN01</td></tr></table>", ["chu_ky"] = "<p>Trân trọng</p>",
        };
        var html = RenderBody(DefaultPrepay.Body, v, PrepayFields.Where(f => f.Html).Select(f => f.Key).ToHashSet());
        Assert.Contains("Kính gửi NCC A", html);
        Assert.Contains("cho Quý công ty 2 khoản", html);
        Assert.Contains("<div style=\"margin:0 0 12px\"><table><tr><td>BN01</td></tr></table></div>", html);
        Assert.Equal("Công ty X: đề nghị giao hàng / xuất hoá đơn cho khoản đã trả trước đến ngày 10/12/2026", RenderSubject(DefaultPrepay.Subject, v));
    }
}
