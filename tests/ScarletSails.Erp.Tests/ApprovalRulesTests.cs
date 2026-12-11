using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

public class ApprovalRulesTests
{
    [Theory]
    [InlineData(10_000_000, 1)]   // ≤ hạn mức cấp 1 → duyệt xong ở cấp 1
    [InlineData(50_000_000, 1)]   // đúng bằng hạn mức vẫn trong hạn mức
    [InlineData(50_000_001, 2)]
    [InlineData(200_000_000, 2)]
    [InlineData(200_000_001, 3)]  // vượt mọi hạn mức → đủ các cấp
    public void Han_muc_tung_cap(decimal amount, int levels)
        => Assert.Equal(levels, ApprovalRules.LevelsNeeded(amount, [50_000_000m, 200_000_000m, null]));

    [Fact]
    public void Khong_han_muc_thi_du_moi_cap()
        => Assert.Equal(3, ApprovalRules.LevelsNeeded(1, [null, null, null]));

    [Fact]
    public void Cap_giua_khong_han_muc_bo_qua()
    {
        // Cấp 1 không hạn mức, cấp 2 có: khoản nhỏ duyệt xong ở cấp 2.
        Assert.Equal(2, ApprovalRules.LevelsNeeded(5_000_000, [null, 20_000_000m, null]));
        Assert.Equal(3, ApprovalRules.LevelsNeeded(30_000_000, [null, 20_000_000m, null]));
    }
}
