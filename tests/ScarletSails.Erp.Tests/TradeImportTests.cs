using ScarletSails.Erp.Api.Domain;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class TradeImportTests
{
    private static TradeImport.Row R(int row, string type, string? no, string? partner = "KH01", decimal? price = 1000, int day = 5, string? inv = null, string? header = null)
        => new(row, type, no, new DateTime(2026, 3, day), partner, null, inv, null, header, "H01", null, 1, price, null, 10, null, null, null);

    [Theory]
    [InlineData("HD", "HD")]
    [InlineData("Hoá đơn bán", "HD")]
    [InlineData("mua hàng", "MH")]
    [InlineData("Phiếu nhập kho", "NK")]
    [InlineData("xuất kho", "XK")]
    [InlineData("PT", null)]
    public void Type_from_code_or_name(string raw, string? expected) => Assert.Equal(expected, TradeImport.TypeOf(raw));

    [Fact]
    public void Lines_with_same_number_form_one_document()
    {
        var g = TradeImport.GroupRows([R(2, "HD", "A1"), R(3, "HD", "a1"), R(4, "MH", "A1"), R(5, "HD", null), R(6, "HD", null)]);
        Assert.Equal(["2–3", "4", "5", "6"], g.Select(x => x.RowsLabel));
    }

    [Fact]
    public void Header_checks()
    {
        Assert.Null(TradeImport.HeaderProblem(new("HD", "A", [R(2, "HD", "A"), R(3, "HD", "A", partner: null)])));
        Assert.Contains("cùng ngày", TradeImport.HeaderProblem(new("HD", "A", [R(2, "HD", "A"), R(3, "HD", "A", day: 6)])));
        Assert.Contains("cùng một đối tượng", TradeImport.HeaderProblem(new("HD", "A", [R(2, "HD", "A"), R(3, "HD", "A", partner: "KH02")])));
        Assert.Contains("cùng ký hiệu, số, ngày hoá đơn", TradeImport.HeaderProblem(new("MH", "A", [R(2, "MH", "A", inv: "1"), R(3, "MH", "A", inv: "2")])));
        Assert.Contains("cần mã đối tượng", TradeImport.HeaderProblem(new("HD", null, [R(2, "HD", null, partner: null)])));
        Assert.Null(TradeImport.HeaderProblem(new("HD", null, [R(2, "HD", null, partner: null, header: "1111")]))); // bán lẻ thu tiền ngay
        Assert.Contains("cần đơn giá", TradeImport.HeaderProblem(new("MH", null, [R(2, "MH", null, price: null)])));
        Assert.Null(TradeImport.HeaderProblem(new("XK", null, [R(2, "XK", null, partner: null, price: null)])));
    }

    [Theory]
    [InlineData("Hàng bán bị trả lại", "TL")]
    [InlineData("khách trả lại", "TL")]
    [InlineData("Trả lại hàng mua", "TM")]
    [InlineData("TM", "TM")]
    [InlineData("Phiếu chuyển kho", "CK")]
    [InlineData("điều chuyển", "CK")]
    public void Return_and_transfer_types(string raw, string expected) => Assert.Equal(expected, TradeImport.TypeOf(raw));

    [Fact]
    public void Foreign_currency_only_on_invoices_and_same_in_document()
    {
        Assert.Null(TradeImport.HeaderProblem(new("HD", "A", [R(2, "HD", "A") with { Currency = "usd", Rate = 25_400 }, R(3, "HD", "A") with { Currency = "USD" }])));
        Assert.Null(TradeImport.HeaderProblem(new("TM", null, [R(2, "TM", null) with { Currency = "EUR" }])));   // tỷ giá trống = lấy danh mục
        Assert.Contains("cùng loại tiền", TradeImport.HeaderProblem(new("HD", "A", [R(2, "HD", "A") with { Currency = "USD" }, R(3, "HD", "A") with { Currency = "EUR" }])));
        Assert.Contains("cùng tỷ giá", TradeImport.HeaderProblem(new("MH", "A", [R(2, "MH", "A") with { Currency = "USD", Rate = 25_400 }, R(3, "MH", "A") with { Rate = 25_500 }])));
        Assert.Contains("chỉ lập bằng VND", TradeImport.HeaderProblem(new("NK", null, [R(2, "NK", null, partner: null) with { Currency = "USD" }])));
        Assert.Contains("chỉ ghi khi loại tiền khác VND", TradeImport.HeaderProblem(new("HD", null, [R(2, "HD", null) with { Rate = 25_000 }])));
        Assert.Contains("phải lớn hơn 0", TradeImport.HeaderProblem(new("HD", null, [R(2, "HD", null) with { Currency = "USD", Rate = 0 }])));
    }

    [Fact]
    public void Returns_take_partner_price_from_source_document()
    {
        // Có chứng từ gốc: không cần đối tượng, đơn giá (lấy theo chứng từ gốc).
        Assert.Null(TradeImport.HeaderProblem(new("TL", null, [R(2, "TL", null, partner: null, price: null) with { SourceNo = "HD-01" }])));
        Assert.Null(TradeImport.HeaderProblem(new("TM", "T1", [R(2, "TM", "T1", partner: null, price: null) with { SourceNo = "1234" },
            R(3, "TM", "T1", partner: null, price: 500) with { SourceNo = "1234" }])));
        // Không có chứng từ gốc thì như hoá đơn: cần đối tượng và đơn giá.
        Assert.Contains("hoặc chứng từ gốc", TradeImport.HeaderProblem(new("TL", null, [R(2, "TL", null, partner: null)])));
        Assert.Contains("cần đơn giá", TradeImport.HeaderProblem(new("TM", null, [R(2, "TM", null, price: null)])));
        // Một dòng có, một dòng không có chứng từ gốc → cần đối tượng.
        Assert.Contains("cần mã đối tượng", TradeImport.HeaderProblem(new("TL", "A", [R(2, "TL", "A", partner: null) with { SourceNo = "HD-01" },
            R(3, "TL", "A", partner: null)])));
        Assert.Contains("Chứng từ gốc chỉ dùng", TradeImport.HeaderProblem(new("HD", null, [R(2, "HD", null) with { SourceNo = "HD-01" }])));
        Assert.Equal("HD", TradeImport.SourceType("TL"));
        Assert.Equal("MH", TradeImport.SourceType("TM"));
    }

    [Fact]
    public void Transfer_needs_receiving_warehouse_and_no_price()
    {
        Assert.Null(TradeImport.HeaderProblem(new("CK", null, [R(2, "CK", null, partner: null, price: null) with { WarehouseCode = "K1", ToWarehouseCode = "K2", LotNo = "MH-01" }])));
        Assert.Contains("cần Mã kho nhận", TradeImport.HeaderProblem(new("CK", null, [R(2, "CK", null, partner: null, price: null)])));
        Assert.Contains("không ghi đối tượng, đơn giá", TradeImport.HeaderProblem(new("CK", null, [R(2, "CK", null, price: null) with { ToWarehouseCode = "K2" }])));
        Assert.Contains("Mã kho nhận chỉ dùng", TradeImport.HeaderProblem(new("XK", null, [R(2, "XK", null, partner: null, price: null) with { ToWarehouseCode = "K2" }])));
        // Phiếu nhập kho / hoá đơn mua: cột Lô = số lô nhập (hạn dùng theo lô); hàng bán trả lại không ghi lô.
        Assert.Null(TradeImport.HeaderProblem(new("NK", null, [R(2, "NK", null, partner: null) with { LotNo = "L-01", ExpiryDate = new DateTime(2027, 1, 1) }])));
        Assert.Contains("Lô xuất chỉ dùng", TradeImport.HeaderProblem(new("TL", null, [R(2, "TL", null) with { LotNo = "MH-01" }])));
        Assert.Contains("Hạn dùng chỉ dùng", TradeImport.HeaderProblem(new("HD", null, [R(2, "HD", null) with { ExpiryDate = new DateTime(2027, 1, 1) }])));
        Assert.True(TradeImport.TakesLot("TM"));
        Assert.False(TradeImport.TakesLot("TL"));
        // Tự chọn lô: bán bỏ lô hết hạn + thu hồi; xuất vào sản xuất bỏ lô thu hồi; xuất huỷ, trả nhà cung cấp, chuyển kho lấy mọi lô.
        Assert.Equal((true, true), TradeImport.LotSkips("HD", "131"));
        Assert.Equal((false, true), TradeImport.LotSkips("XK", " "));
        Assert.Equal((false, true), TradeImport.LotSkips("XK", "1541"));
        Assert.Equal((false, false), TradeImport.LotSkips("XK", "811"));
        Assert.Equal((false, false), TradeImport.LotSkips("TM", null));
        Assert.Equal((false, false), TradeImport.LotSkips("CK", null));
    }

    /// <summary>Dòng chi phí mua của hoá đơn mua: không mã hàng / số lượng / đơn giá / thuế.</summary>
    private static TradeImport.Row C(int row, string type, string? no, decimal amount = 500_000, string? account = "1111", string? method = null)
        => new(row, type, no, new DateTime(2026, 3, 5), null, null, null, null, null, "", null, 0, null, null, null, "Boc xep", null, null,
            CostAmount: amount, CostAccount: account, CostMethod: method);

    [Fact]
    public void Purchase_invoice_cost_rows()
    {
        // Dòng chi phí đứng trước dòng hàng: thông tin đầu chứng từ lấy theo dòng hàng (TK thanh toán 1111 → không cần đối tượng).
        var g = new TradeImport.Group("MH", "M1", [C(2, "MH", "M1", method: "quantity"), R(3, "MH", "M1", partner: null, header: "1111"), C(4, "MH", "M1", 200_000, "331")]);
        Assert.Null(TradeImport.HeaderProblem(g));
        Assert.Equal(3, g.Head.RowNo);
        Assert.Equal([3], g.GoodsRows.Select(r => r.RowNo));
        Assert.Equal([2, 4], g.CostRows.Select(r => r.RowNo));
        Assert.Equal("quantity", g.CostMethod);

        Assert.Contains("chỉ ghi trên hoá đơn mua", TradeImport.HeaderProblem(new("HD", "A", [R(2, "HD", "A"), C(3, "HD", "A")])));
        Assert.Contains("cần ít nhất một dòng hàng", TradeImport.HeaderProblem(new("MH", null, [C(2, "MH", null)])));
        Assert.Contains("cần TK Có chi phí", TradeImport.HeaderProblem(new("MH", "A", [R(2, "MH", "A"), C(3, "MH", "A", account: null)])));
        Assert.Contains("không ghi đơn giá, thuế, kho", TradeImport.HeaderProblem(new("MH", "A", [R(2, "MH", "A"), C(3, "MH", "A") with { VatRate = 10 }])));
        Assert.Contains("chưa ghi số tiền Chi phí mua", TradeImport.HeaderProblem(new("MH", null, [R(2, "MH", null) with { CostAccount = "1111" }])));
        Assert.Contains("cùng cách phân bổ", TradeImport.HeaderProblem(new("MH", "A", [R(2, "MH", "A") with { CostMethod = "value" }, C(3, "MH", "A", method: "quantity")])));
        Assert.Contains("không có dòng chi phí", TradeImport.HeaderProblem(new("MH", null, [R(2, "MH", null) with { CostMethod = "value" }])));
    }

    [Theory]
    [InlineData("giá trị", "value")]
    [InlineData("Theo số lượng", "quantity")]
    [InlineData("SL", "quantity")]
    [InlineData("", null)]
    public void Cost_method_from_text(string raw, string? expected) => Assert.Equal(expected, TradeImport.CostMethodOf(raw));

    [Fact]
    public void Cost_method_rejects_unknown_text() => Assert.Throws<ScarletSails.Erp.Api.Infrastructure.ErpException>(() => TradeImport.CostMethodOf("trọng lượng"));

    [Theory]
    [InlineData("MH", true)]
    [InlineData("NK", true)]
    [InlineData("HD", false)]
    [InlineData("XK", false)]
    [InlineData("TM", false)]
    [InlineData("CK", false)]
    public void Only_receipts_can_wait_for_item_codes(string type, bool expected) => Assert.Equal(expected, TradeImport.CanWait(type));

    [Fact]
    public void Missing_codes_once_each_and_remap_keeps_other_rows()
    {
        TradeImport.Row[] rows = [R(2, "MH", "A") with { ItemCode = "X1" }, R(3, "MH", "A") with { ItemCode = " x1 " }, R(4, "MH", "A") with { ItemCode = "Y1" }, R(5, "MH", "A"),
            R(6, "MH", "A") with { ItemCode = "", CostAmount = 5 }];
        var g = new TradeImport.Group("MH", "A", [.. rows]);
        Assert.Equal(["X1", "Y1"], TradeImport.MissingCodes(g, c => c == "H01"));
        var m = TradeImport.Remap(rows, new Dictionary<string, string> { ["X1"] = "H02" });
        Assert.Equal(["H02", "H02", "Y1", "H01", ""], m.Select(r => r.ItemCode));
    }
}
