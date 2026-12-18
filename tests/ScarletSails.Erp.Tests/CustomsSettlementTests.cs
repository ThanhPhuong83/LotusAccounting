using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

public class CustomsSettlementTests
{
    private const string S = CustomsSettlement.Sxxk;
    private static CustomsStockMove In(string type, string? customs = null, string? header = null, bool prod = false, string? source = null) => new(type, header, customs, source, prod, 10, 0);
    private static CustomsStockMove Out(string type, string? customs = null, string? header = null, bool prod = false, string? source = null) => new(type, header, customs, source, prod, 0, 10);

    [Fact]
    public void Vat_tu_nhap_theo_loai_hinh_xuat_theo_muc_dich()
    {
        // 25.10: chỉ nhập theo E31 và nhập lại vật tư thừa từ xưởng (theo phần nhập khẩu); mua trong nước, A12 không vào.
        Assert.Equal((CustomsCol.In, false), CustomsSettlement.Material(In("MH", "E31"), S));
        Assert.Equal((CustomsCol.In, true), CustomsSettlement.Material(In("NK", header: "621", prod: true), S));
        Assert.Null(CustomsSettlement.Material(In("MH"), S));
        Assert.Null(CustomsSettlement.Material(In("MH", "A12"), S));
        Assert.Null(CustomsSettlement.Material(In("MH", "E21"), S));
        Assert.Null(CustomsSettlement.Material(In("NK", header: "154", prod: true), S));
        // 25.11.1 tái xuất: trả lại hàng mua của tờ khai E31, xuất theo B13; trả lại hàng mua trong nước không vào.
        Assert.Equal((CustomsCol.Out1, false), CustomsSettlement.Material(Out("TM", source: "E31"), S));
        Assert.Null(CustomsSettlement.Material(Out("TM"), S));
        Assert.Equal((CustomsCol.Out1, false), CustomsSettlement.Material(Out("XK", "B13"), S));
        // 25.11.2 bán vật tư trong nước, 25.11.3 xuất cho sản xuất, 25.11.4 xuất khác; chuyển kho không vào.
        Assert.Equal((CustomsCol.Out2, true), CustomsSettlement.Material(Out("HD"), S));
        Assert.Equal((CustomsCol.Out3, true), CustomsSettlement.Material(Out("XK", header: "621", prod: true), S));
        Assert.Equal((CustomsCol.Out4, true), CustomsSettlement.Material(Out("XK", header: "811"), S));
        Assert.Null(CustomsSettlement.Material(Out("CK"), S));
    }

    [Fact]
    public void San_pham_nhap_tu_san_xuat_tai_nhap_xuat_khau()
    {
        Assert.Equal(CustomsCol.In, CustomsSettlement.Product(In("NK", header: "154", prod: true), S));
        Assert.Null(CustomsSettlement.Product(In("NK", header: "621", prod: true), S));
        Assert.Null(CustomsSettlement.Product(In("MH"), S));
        Assert.Equal(CustomsCol.InReturn, CustomsSettlement.Product(In("TL", "A31"), S));
        Assert.Equal(CustomsCol.InReturn, CustomsSettlement.Product(In("TL", source: "E62"), S));
        Assert.Null(CustomsSettlement.Product(In("TL"), S));
        Assert.Equal(CustomsCol.Out2, CustomsSettlement.Product(Out("HD", "E62"), S));
        Assert.Equal(CustomsCol.Out1, CustomsSettlement.Product(Out("HD"), S));
        Assert.Equal(CustomsCol.Out3, CustomsSettlement.Product(Out("HD", "B11"), S));
        Assert.Equal(CustomsCol.Out3, CustomsSettlement.Product(Out("XK"), S));
        // Loại hình gia công: E52 là xuất khẩu, E62 thì không.
        Assert.Equal(CustomsCol.Out2, CustomsSettlement.Product(Out("HD", "E52"), CustomsSettlement.Gc));
        Assert.Equal(CustomsCol.Out3, CustomsSettlement.Product(Out("HD", "E62"), CustomsSettlement.Gc));
    }

    [Fact]
    public void So_hang_cua_khach_vao_cot_gia_cong()
    {
        Assert.Equal([CustomsCol.In, CustomsCol.In, CustomsCol.In], new[] { "receive", "carry_in", "restore" }.Select(k => CustomsSettlement.Toll(k)!.Value));
        Assert.Equal([CustomsCol.Out1, CustomsCol.Out1, CustomsCol.Out2, CustomsCol.Out3, CustomsCol.Out3], new[] { "return", "carry_out", "keep", "use", "loss" }.Select(k => CustomsSettlement.Toll(k)!.Value));
        Assert.Null(CustomsSettlement.Toll("scrap"));
    }

    private static readonly DateTime From = new(2026, 1, 1), To = new(2026, 12, 31);
    private static readonly Dictionary<int, decimal> None = [];

    [Fact]
    public void Ton_dau_ky_theo_ban_chot_truoc_roi_so_nhap_tay_roi_cong_so()
    {
        (int, DateTime, CustomsCol, decimal)[] moves =
        [
            (1, new(2025, 6, 1), CustomsCol.In, 1000), (1, new(2025, 9, 1), CustomsCol.Out3, 400),
            (1, new(2026, 2, 1), CustomsCol.In, 500), (1, new(2026, 3, 1), CustomsCol.Out3, 700), (1, new(2026, 4, 1), CustomsCol.Out1, 50),
            (1, new(2027, 1, 5), CustomsCol.In, 999),
        ];
        var b = Assert.Single(CustomsSettlement.Ledger(moves, From, To, None, None, []));
        Assert.Equal((600m, 500m, 750m, 350m), (b.Opening, b.In, b.OutTotal, b.Closing));
        Assert.Equal(620m, CustomsSettlement.Ledger(moves, From, To, None, new Dictionary<int, decimal> { [1] = 620 }, [])[0].Opening);
        Assert.Equal(610m, CustomsSettlement.Ledger(moves, From, To, new Dictionary<int, decimal> { [1] = 610 }, new Dictionary<int, decimal> { [1] = 620 }, [])[0].Opening);
        // Mặt hàng hết số dư, không biến động trong kỳ: bỏ dòng.
        Assert.Empty(CustomsSettlement.Ledger([(2, new DateTime(2025, 1, 1), CustomsCol.In, 5), (2, new DateTime(2025, 2, 1), CustomsCol.Out4, 5)], From, To, None, None, [2]));
    }

    [Fact]
    public void Ma_loai_hinh_va_han_nop()
    {
        Assert.True(CustomsSettlement.IsCode("E31"));
        Assert.False(CustomsSettlement.IsCode("e31"));
        Assert.False(CustomsSettlement.IsCode("E3"));
        Assert.False(CustomsSettlement.IsCode("31E"));
        Assert.Equal(new DateTime(2027, 3, 31), CustomsSettlement.Deadline(To));
    }
}
