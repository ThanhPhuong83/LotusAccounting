using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Khung agent tự động và phân loại thư hoá đơn (252).</summary>
public class AgentRulesTests
{
    [Fact]
    public void Auto_mode_needs_posting_right()
    {
        var a = new AgentInfo("x", "X", "", [Perm.VoucherEdit], [AgentRules.Suggest, AgentRules.Auto], 30);
        Assert.Equal([Perm.VoucherEdit], AgentRules.PermsFor(a, AgentRules.Suggest));
        Assert.Contains(Perm.VoucherPost, AgentRules.PermsFor(a, AgentRules.Auto));
        Assert.Equal(AgentRules.Suggest, AgentRules.DefaultMode(a));
    }

    [Fact]
    public void Mode_and_interval_are_checked()
    {
        var a = AgentRules.Get(AgentRules.InvoiceFetch);
        AgentRules.Validate(a, AgentRules.Draft, 5);
        Assert.Throws<ErpException>(() => AgentRules.Validate(a, AgentRules.Auto, 30));
        Assert.Throws<ErpException>(() => AgentRules.Validate(a, AgentRules.Draft, 4));
        Assert.Throws<ErpException>(() => AgentRules.Get("khong-co"));
    }

    [Theory]
    [InlineData("0101112223", "0101112223", "0109999999", true)]
    [InlineData("0101112223", "010 111 2223", "0109999999", true)]
    [InlineData("0101112223", "0101112223-001", "0109999999", false)]   // hoá đơn của chi nhánh có mã số thuế riêng
    [InlineData("0101112223", "0305550001", "0109999999", false)]
    [InlineData("0101112223", null, "0109999999", false)]
    [InlineData("0101112223", "0305550001", "0101112223", false)]       // hoá đơn bán ra của đơn vị
    [InlineData(null, "0305550001", "0109999999", true)]                // đơn vị chưa khai mã số thuế: nhận, hộp hoá đơn ghi chú
    public void Only_our_purchase_invoices(string? company, string? buyer, string? seller, bool ours)
        => Assert.Equal(ours, InvoiceMailRules.NotOurs(company, buyer, seller) is null);

    [Fact]
    public void Links_skip_images_and_duplicates()
        => Assert.Equal(["https://tracuu.ncc.vn/?ma=ABC&k=1", "https://hd.vn/x"],
            InvoiceMailRules.Links("Tra cứu https://tracuu.ncc.vn/?ma=ABC&k=1.", "<a href=\"https://tracuu.ncc.vn/?ma=ABC&amp;k=1\">x</a><img src='https://a.vn/logo.PNG'> (https://hd.vn/x) https://www.facebook.com/a"));

    [Theory]
    [InlineData("Hóa đơn điện tử số 5", null, true)]
    [InlineData("HOÁ ĐƠN GTGT", null, true)]
    [InlineData("Your invoice", null, true)]
    [InlineData("Mời họp", "Nội dung họp tuần", false)]
    public void Mentions_invoice(string subject, string? body, bool expected) => Assert.Equal(expected, InvoiceMailRules.MentionsInvoice(subject, body));

    [Theory]
    [InlineData(1, 1, true, true, true, true, "invoice")]
    [InlineData(0, 2, true, false, true, false, "duplicate")]
    [InlineData(0, 0, true, false, true, true, "other")]     // có XML nhưng không phải của đơn vị
    [InlineData(0, 0, false, true, true, true, "pdf_only")]
    [InlineData(0, 0, false, false, true, true, "link")]
    [InlineData(0, 0, false, true, false, true, "other")]    // PDF của thư không nói về hoá đơn
    public void Mail_status(int added, int dup, bool xml, bool pdf, bool mentions, bool links, string expected)
        => Assert.Equal(expected, InvoiceMailRules.Status(added, dup, xml, pdf, mentions, links));
}
