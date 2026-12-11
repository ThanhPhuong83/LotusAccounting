using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

public class AssetCardTests
{
    private static readonly AssetCard.Reval[] Revals =
    [
        new(new DateTime(2026, 7, 31), "DGL07", "Nâng cấp", 150_000_000m, 5_000_000m),
    ];

    [Fact]
    public void Costs_list_increase_then_each_revaluation()
    {
        var c = AssetCard.Costs("Máy cắt", 120_000_000m, new DateTime(2025, 3, 1), "GT03", new DateTime(2025, 2, 25), Revals);
        Assert.Equal(2, c.Count);
        Assert.Equal(("GT03", new DateTime(2025, 2, 25), 120_000_000m), (c[0].VoucherNo, c[0].Date, c[0].Cost));
        Assert.Equal("Ghi tăng Máy cắt", c[0].Description);
        Assert.Equal(("DGL07", 150_000_000m, "Đánh giá lại: Nâng cấp"), (c[1].VoucherNo, c[1].Cost, c[1].Description));

        var noVoucher = AssetCard.Costs("Xe", 1m, new DateTime(2024, 1, 1), null, null, []);
        Assert.Equal(new DateTime(2024, 1, 1), noVoucher.Single().Date);
        Assert.Contains("bắt đầu theo dõi", noVoucher.Single().Description);
    }

    [Fact]
    public void Years_accumulate_from_opening_and_include_revaluation_adjustment()
    {
        var y = AssetCard.Years(10_000_000m, [(2025, 20_000_000m), (2026, 12_000_000m), (2026, 3_000_000m)], Revals);
        Assert.Equal(["Trước khi theo dõi", "2025", "2026"], y.Select(x => x.Label));
        Assert.Equal([10_000_000m, 20_000_000m, 20_000_000m], y.Select(x => x.Amount));
        Assert.Equal([10_000_000m, 30_000_000m, 50_000_000m], y.Select(x => x.Cumulative));

        Assert.Empty(AssetCard.Years(0m, [], []));
    }

    [Fact]
    public void Card_sheet_renders_pdf()
    {
        var company = new PrintCompany("Công ty A", "Hà Nội", "0101234567", "Giám đốc", "KTT", null);
        var pdf = VoucherPrint.AssetCardSheet(new AssetCardDoc(company, "TS01", "Máy cắt", "Máy móc", "Xưởng", "2112",
            new DateTime(2025, 3, 1), 60,
            AssetCard.Costs("Máy cắt", 120_000_000m, new DateTime(2025, 3, 1), "GT03", null, Revals),
            AssetCard.Years(0m, [(2025, 20_000_000m)], Revals),
            new DateTime(2026, 12, 31), "GG12", "Thanh lý", null));
        Assert.True(pdf.Length > 1000 && System.Text.Encoding.ASCII.GetString(pdf, 0, 4) == "%PDF");
    }
}
