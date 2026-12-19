using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Serial và bảo hành (144): chuỗi nhập / xuất / chuyển, hạn bảo hành.</summary>
public class SerialTests
{
    private static SerialMove M(int day, long v, SerialMoveKind k, int? wh, int? to = null, string type = "", int? partner = null, int? months = null)
        => new(new DateTime(2026, 3, day), v, $"CT{v}", k, wh, to, type, partner, months);

    [Fact]
    public void Valid_chain_in_transfer_sale_return()
    {
        var (err, st) = SerialRules.Walk("S1", [
            new SerialMove(DateTime.MinValue, 0, "tồn đầu kỳ", SerialMoveKind.In, 1, null, "DK"),
            M(5, 2, SerialMoveKind.Transfer, 1, 2, "CK"),
            M(10, 3, SerialMoveKind.Out, 2, type: "HD", partner: 7, months: 12),
        ]);
        Assert.Null(err);
        Assert.False(st.InStock);
        Assert.Equal(7, st.LastSale!.PartnerId);
        Assert.Equal(new DateTime(2027, 3, 9), SerialRules.WarrantyUntil(st.LastSale));
        var (err2, st2) = SerialRules.Walk("S1", [M(1, 1, SerialMoveKind.In, 1, type: "MH"), M(10, 3, SerialMoveKind.Out, 1, type: "HD", months: 12),
            M(12, 4, SerialMoveKind.In, 1, type: "TL")]);
        Assert.Null(err2);
        Assert.True(st2.InStock);
        Assert.Null(st2.LastSale);                    // khách trả lại: hết bảo hành lần bán đó
    }

    [Fact]
    public void Sell_twice_or_before_receipt_or_from_other_warehouse_fails()
    {
        Assert.Contains("đã ra khỏi kho", SerialRules.Walk("S1", [M(1, 1, SerialMoveKind.In, 1), M(2, 2, SerialMoveKind.Out, 1), M(3, 3, SerialMoveKind.Out, 1)]).Error);
        Assert.Contains("chưa nhập kho", SerialRules.Walk("S1", [M(5, 1, SerialMoveKind.In, 1), M(1, 2, SerialMoveKind.Out, 1)]).Error);
        Assert.Contains("không ở kho xuất", SerialRules.Walk("S1", [M(1, 1, SerialMoveKind.In, 1), M(2, 2, SerialMoveKind.Out, 2)]).Error);
        Assert.Contains("không nhập lại", SerialRules.Walk("S1", [M(1, 1, SerialMoveKind.In, 1), M(2, 2, SerialMoveKind.In, 1)]).Error);
    }

    [Fact]
    public void Same_day_receipt_comes_before_issue()
    {
        // Xuất lập trước (số chứng từ nhỏ hơn) nhưng cùng ngày với phiếu nhập: vẫn hợp lệ.
        // Giao đi, mang về rồi giao lại trong cùng ngày (318); nhập mua hai lần vẫn báo lỗi.
        var (e3, s3) = SerialRules.Walk("S1", [M(1, 1, SerialMoveKind.In, 1, type: "MH"), M(5, 2, SerialMoveKind.Out, 1, type: "XKGH"), M(5, 3, SerialMoveKind.In, 1, type: "NKGH"), M(5, 4, SerialMoveKind.Out, 1, type: "XKGH")]);
        Assert.Null(e3); Assert.False(s3.InStock); Assert.NotNull(s3.LastSale);
        var (e4, s4) = SerialRules.Walk("S1", [M(1, 1, SerialMoveKind.In, 1, type: "MH"), M(5, 2, SerialMoveKind.Out, 1, type: "HD"), M(5, 3, SerialMoveKind.In, 1, type: "TL")]);
        Assert.Null(e4); Assert.True(s4.InStock); Assert.Null(s4.LastSale);
        Assert.NotNull(SerialRules.Walk("S1", [M(1, 1, SerialMoveKind.In, 1, type: "MH"), M(5, 2, SerialMoveKind.In, 1, type: "NKGH")]).Error);
        Assert.Null(SerialRules.Walk("S1", [M(5, 9, SerialMoveKind.In, 1), M(5, 3, SerialMoveKind.Out, 1)]).Error);
    }

    [Fact]
    public void Warranty_and_normalize()
    {
        Assert.Null(SerialRules.WarrantyUntil(M(1, 1, SerialMoveKind.Out, 1, months: 0)));
        Assert.Null(SerialRules.WarrantyUntil(null));
        Assert.Equal(["A1", "B2"], SerialRules.Normalize("Dòng 1", [" A1 ", "", null, "B2"]));
        Assert.Throws<ErpException>(() => SerialRules.Normalize("Dòng 1", ["A1", "a1"]));
        Assert.Throws<ErpException>(() => SerialRules.Normalize("Dòng 1", [new string('x', 61)]));
    }

    [Fact]
    public void Split_cell_text_into_serials()
    {
        Assert.Equal(["S1", "S2", "S3", "S4"], SerialRules.Split(" S1, S2;S3\r\nS4 ;"));
        Assert.Empty(SerialRules.Split(null));
        Assert.Empty(SerialRules.Split("  "));
    }

    [Fact]
    public void Warranty_card_line_until_end_of_term()
    {
        Assert.Equal(new DateTime(2027, 3, 9), new WarrantyCardLine("A", "A", null, "S1", 1, 12, new DateTime(2026, 3, 10)).Until);
        Assert.Equal(new DateTime(2026, 2, 27), new WarrantyCardLine("A", "A", null, null, 2, 1, new DateTime(2026, 1, 28)).Until);
    }

    [Fact]
    public void Distribute_serials_over_split_lines_in_order()
    {
        var parts = SerialRules.Distribute(["A", "B", "C", "D", "E"], [2m, 1m, 2m]);
        Assert.Equal([["A", "B"], ["C"], ["D", "E"]], parts);
        var short_ = SerialRules.Distribute(["A", "B", "C"], [2m, 2m]);   // thiếu serial: dòng sau nhận ít hơn
        Assert.Equal([["A", "B"], ["C"]], short_);
        Assert.Equal([[], []], SerialRules.Distribute([], [1m, 1m]));
    }
}
