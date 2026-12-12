using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Đánh giá nhà cung cấp (155): điểm từng tiêu chí, tổng theo trọng số, xếp hạng.</summary>
public class SupplierScoreTests
{
    [Fact]
    public void Price_penalises_only_above_average()
    {
        Assert.Equal(100m, SupplierScore.Price(-8));
        Assert.Equal(100m, SupplierScore.Price(0));
        Assert.Equal(80m, SupplierScore.Price(10));
        Assert.Equal(0m, SupplierScore.Price(70));
        Assert.Null(SupplierScore.Price(null));
    }

    [Fact]
    public void Ratio_and_quality()
    {
        Assert.Equal(75m, SupplierScore.Ratio(3_000_000, 4_000_000));
        Assert.Equal(100m, SupplierScore.Ratio(5, 4));
        Assert.Null(SupplierScore.Ratio(0, 0));
        Assert.Equal(90m, SupplierScore.Quality(10_000_000, 200_000));   // 2% → −10
        Assert.Equal(0m, SupplierScore.Quality(1_000_000, 300_000));
        Assert.Null(SupplierScore.Quality(0, 0));
    }

    [Fact]
    public void Combine_renormalises_missing_criteria()
    {
        var s = SupplierScore.Combine(80, null, 100, 90, SupplierWeights.Default);
        // (80×30 + 100×20 + 90×20) / 70 = 88,57
        Assert.Equal(88.6m, s.Total);
        Assert.Equal("A", s.Grade);
        var none = SupplierScore.Combine(null, null, null, null, SupplierWeights.Default);
        Assert.Null(none.Total);
        Assert.Null(none.Grade);
        // Trọng số 0 bỏ tiêu chí dù có số liệu.
        Assert.Equal(50m, SupplierScore.Combine(50, 100, null, null, new SupplierWeights(1, 0, 0, 0)).Total);
    }

    [Theory]
    [InlineData(85, "A")]
    [InlineData(84.9, "B")]
    [InlineData(70, "B")]
    [InlineData(50, "C")]
    [InlineData(49.9, "D")]
    public void Grades(decimal total, string grade) => Assert.Equal(grade, SupplierScore.Grade(total));

    [Fact]
    public void Weights_validated()
    {
        SupplierWeights.Default.Validate();
        Assert.Throws<ErpException>(() => new SupplierWeights(0, 0, 0, 0).Validate());
        Assert.Throws<ErpException>(() => new SupplierWeights(-1, 10, 10, 10).Validate());
        Assert.Throws<ErpException>(() => new SupplierWeights(101, 0, 0, 0).Validate());
    }
}
