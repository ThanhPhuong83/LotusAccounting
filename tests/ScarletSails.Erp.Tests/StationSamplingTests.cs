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

    [Fact]
    public void Count_based_due_and_config()
    {
        Assert.Null(StationSampling.NextDueQty(null, []));
        Assert.Equal(500m, StationSampling.NextDueQty(500, []));                                     // chưa đo: 500 cái từ đầu lượt
        // Lần đo gần nhất có số đếm 620 (mọi loại): đến hạn ở 1.120; lần đo không có số đếm (trạm mất nối) không tính.
        Assert.Equal(1120m, StationSampling.NextDueQty(500, [M("first", 1) with { Counter = 3 }, M("count", 30) with { Counter = 620 }, M("adhoc", 40)]));
        Assert.Throws<ErpException>(() => StationSampling.ValidateConfig(10, 1, false, null, false, 0));
        Assert.Throws<ErpException>(() => StationSampling.ValidateConfig(10, null, false, null, false, 100));
        Assert.Throws<ErpException>(() => StationSampling.ValidateConfig(10, null, false, null, false, null, true));
        StationSampling.ValidateConfig(10, 1, false, null, false, 100, true);
        Assert.Equal("Sau thay dao", StationSampling.KindName("tool"));
    }

    [Fact]
    public void Tool_change_gate()
    {
        var change = T0.AddMinutes(20);
        Assert.True(StationSampling.ToolOk([], null));                                               // không thay dao
        Assert.False(StationSampling.ToolOk([M("tool", 10)], change));                               // đo trước lần thay không tính
        Assert.False(StationSampling.ToolOk([M("tool", 25, false)], change));                        // đo sau thay chưa đạt
        Assert.True(StationSampling.ToolOk([M("tool", 25, false), M("tool", 30)], change));
        Assert.True(StationSampling.ToolOk([M("first", 25)], change));                               // đo sản phẩm đầu sau thay cũng được
        Assert.False(StationSampling.ToolOk([M("periodic", 25)], change));
        Assert.Contains("Đã thay dao", StationSampling.FinishBlock(false, false, [M("periodic", 25)], null, true, change));
        Assert.Contains("chưa đạt", StationSampling.FinishBlock(false, false, [M("tool", 25, false)], null, true, change));
        Assert.Null(StationSampling.FinishBlock(false, false, [M("tool", 25)], null, true, change));
        Assert.Null(StationSampling.FinishBlock(false, false, [], null, false, change));              // công đoạn không đặt đo sau thay dao
    }
}
