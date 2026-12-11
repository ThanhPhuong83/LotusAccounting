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
}
