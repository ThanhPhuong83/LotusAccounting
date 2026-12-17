using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class StationSamplingTests
{
    private static readonly DateTime T0 = new(2026, 12, 17, 1, 0, 0, DateTimeKind.Utc);
    private static StationSampleMark M(string k, int min, bool ok = true) => new(k, T0.AddMinutes(min), ok);

    [Fact]
    public void Config_validation()
    {
        StationSampling.ValidateConfig(10, 5, true, 60, true);
        StationSampling.ValidateConfig(10, 5, false, null, false);     // chỉ đo thêm
        StationSampling.ValidateConfig(10, null, false, null, false);
        Assert.Throws<ErpException>(() => StationSampling.ValidateConfig(10, null, true, null, false));
        Assert.Throws<ErpException>(() => StationSampling.ValidateConfig(10, null, false, 30, false));
        Assert.Throws<ErpException>(() => StationSampling.ValidateConfig(10, 5, false, 4, false));
        Assert.Throws<ErpException>(() => StationSampling.ValidateConfig(10, 5, false, 1441, false));
    }

    [Fact]
    public void First_piece_gate()
    {
        Assert.False(StationSampling.FirstPieceOk([], null));
        Assert.False(StationSampling.FirstPieceOk([M("first", 5, false)], null));
        Assert.True(StationSampling.FirstPieceOk([M("first", 5, false), M("first", 10)], null));
        Assert.False(StationSampling.FirstPieceOk([M("first", 5), M("first", 10, false)], null));   // lần gần nhất không đạt
        Assert.False(StationSampling.FirstPieceOk([M("first", 5)], T0.AddMinutes(20)));               // lắp khuôn sau khi đo
        Assert.True(StationSampling.FirstPieceOk([M("first", 5), M("first", 25)], T0.AddMinutes(20)));
        Assert.False(StationSampling.FirstPieceOk([M("periodic", 5)], null));                         // đo định kỳ không thay sản phẩm đầu
    }

    [Fact]
    public void Finish_block()
    {
        Assert.Null(StationSampling.FinishBlock(false, false, [], null));
        Assert.Contains("phải đo sản phẩm đầu", StationSampling.FinishBlock(true, false, [], null));
        Assert.Contains("chưa đạt", StationSampling.FinishBlock(true, false, [M("first", 5, false)], null));
        Assert.Contains("lắp khuôn", StationSampling.FinishBlock(true, false, [M("first", 5)], T0.AddMinutes(9)));
        Assert.Contains("khi kết thúc", StationSampling.FinishBlock(true, true, [M("first", 5)], null));
        Assert.Null(StationSampling.FinishBlock(true, true, [M("first", 5), M("finish", 50, false)], null));   // đo khi kết thúc chỉ cần ghi
    }

    [Fact]
    public void Next_due()
    {
        Assert.Null(StationSampling.NextDue(null, T0, []));
        Assert.Equal(T0.AddMinutes(30), StationSampling.NextDue(30, T0, []));
        Assert.Equal(T0.AddMinutes(42), StationSampling.NextDue(30, T0, [M("first", 2), M("adhoc", 12)]));
    }
}
