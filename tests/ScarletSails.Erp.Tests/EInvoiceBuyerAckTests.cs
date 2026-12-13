using ClosedXML.Excel;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Features;

namespace ScarletSails.Erp.Tests;

/// <summary>
/// 178: căn cứ với người mua trước khi điều chỉnh / thay thế hoá đơn lập sai (điểm b khoản 1 Điều 10 TT 91/2026) và bảng kê kèm hoá đơn điều chỉnh do
/// chiết khấu thương mại (điểm b khoản 5 Điều 10).
/// </summary>
public class EInvoiceBuyerAckTests
{
    private static readonly DateTime Issue = new(2026, 12, 10);
    private static readonly DateTime Orig = new(2026, 12, 1);

    [Theory]
    [InlineData("adjust", 13, false, false, true)]
    [InlineData("replace", 13, false, false, true)]
    [InlineData("replace", 14, false, false, true)]
    [InlineData("adjust", 5, false, false, false)]   // trả lại hàng — khoản 5, có thoả thuận thì lưu
    [InlineData("adjust", 4, false, false, false)]   // chiết khấu thương mại
    [InlineData("replace", 6, false, false, false)]
    [InlineData("original", 13, false, false, false)]
    [InlineData("replace", 13, true, false, false)]  // phiếu xuất kho điện tử
    [InlineData("adjust", 13, false, true, false)]   // ký hiệu chuyển theo bảng tổng hợp (điểm a.1)
    [InlineData("adjust", null, false, false, false)]
    public void Required_only_for_error_reasons(string kind, int? reason, bool stock, bool summary, bool expected)
        => Assert.Equal(expected, BuyerAckRules.Required(kind, reason, stock, summary));

    [Fact]
    public void Missing_ack_on_error_invoice_is_rejected_with_legal_basis()
    {
        var e = BuyerAckRules.Error(true, null, null, null, Issue, Orig);
        Assert.Contains("điểm b khoản 1 Điều 10", e);
        Assert.Null(BuyerAckRules.Error(false, null, null, null, Issue, Orig));
    }

    [Theory]
    [InlineData("agreement", "BB 01/BB", true, null)]
    [InlineData("agreement", null, true, "văn bản thoả thuận")]
    [InlineData("agreement", "BB 01/BB", false, "văn bản thoả thuận")]
    [InlineData("notice", "Email 05/12", true, null)]
    [InlineData("notice", null, true, "thông báo")]
    [InlineData("website", "https://ban.vn/tb", true, null)]
    [InlineData("platform", null, false, null)]
    [InlineData("khac", "x", true, "không hợp lệ")]
    public void Kind_needs_description_and_date(string kind, string? desc, bool withDate, string? error)
    {
        var e = BuyerAckRules.Error(true, kind, desc, withDate ? new DateTime(2026, 12, 5) : null, Issue, Orig);
        if (error is null) Assert.Null(e);
        else Assert.Contains(error, e);
    }

    [Fact]
    public void Ack_date_between_original_and_processing_invoice()
    {
        Assert.Contains("sau ngày lập", BuyerAckRules.Error(true, "agreement", "BB", Issue.AddDays(1), Issue, Orig));
        Assert.Contains("trước ngày lập", BuyerAckRules.Error(true, "agreement", "BB", Orig.AddDays(-1), Issue, Orig));
        Assert.Null(BuyerAckRules.Error(true, "agreement", "BB", Issue, Issue, Orig));
        Assert.Null(BuyerAckRules.Error(true, "agreement", "BB", Orig, Issue, Orig));
        // Hoá đơn xử lý theo bảng kê 01/BK-ĐCTT (nhiều hoá đơn): không có ngày hoá đơn bị xử lý duy nhất.
        Assert.Null(BuyerAckRules.Error(true, "agreement", "BB", Orig.AddDays(-30), Issue, null));
        // Ngày sai vẫn chặn dù không bắt buộc (lý do 5).
        Assert.NotNull(BuyerAckRules.Error(false, "agreement", "BB", Issue.AddDays(1), Issue, Orig));
        Assert.Contains("255", BuyerAckRules.Error(false, "agreement", new string('x', 256), null, Issue, Orig));
    }

    [Fact]
    public void Kind_defaults_to_agreement_when_only_text_given()
    {
        Assert.Equal("agreement", BuyerAckRules.KindOf(null, "BB 01"));
        Assert.Null(BuyerAckRules.KindOf(" ", null));
        Assert.Equal("notice", BuyerAckRules.KindOf(" notice ", null));
    }

    [Fact]
    public void Rebate_list_xlsx_has_invoice_numbers_amounts_tax_and_totals()
    {
        var h = new RebateListHead("Cong ty Ban", "0101112222", "1 Duong A", "Cong ty Mua", "0300000001", "2 Duong B", "CK01", "Chiết khấu năm",
            new DateTime(2026, 1, 1), new DateTime(2026, 3, 31), new DateTime(2026, 4, 2), "1C26TAA số 00000007 ngày 02/04/2026");
        var rows = new List<RebateListRow>
        {
            new("1", "C26TAA", 3, new DateTime(2026, 2, 1), "HD001", "Hàng A", 200_000, 10, 20_000),
            new(null, null, null, null, "HD002", "Hàng B", 100_000, null, 0),
        };
        using var wb = new XLWorkbook(new MemoryStream(RebateListExport.Xlsx(h, rows)));
        var ws = wb.Worksheet(1);
        Assert.Equal(RebateListExport.Title, ws.Cell(1, 1).GetString());
        Assert.Contains("00000007", ws.Cell(2, 1).GetString());
        Assert.Equal("00000003", ws.Cell(14, 4).GetString());
        Assert.Equal("01/02/2026", ws.Cell(14, 5).GetString());
        Assert.Equal(220_000m, ws.Cell(14, 11).GetValue<decimal>());
        Assert.Equal("10%", ws.Cell(14, 9).GetString());
        Assert.Equal("", ws.Cell(15, 4).GetString());
        Assert.Equal("Cộng", ws.Cell(16, 1).GetString());
        Assert.Equal(300_000m, ws.Cell(16, 8).GetValue<decimal>());
        Assert.Equal(20_000m, ws.Cell(16, 10).GetValue<decimal>());
        Assert.Equal(320_000m, ws.Cell(16, 11).GetValue<decimal>());
        Assert.Contains("điểm b khoản 5 Điều 10", ws.Cell(18, 1).GetString());
    }
}
