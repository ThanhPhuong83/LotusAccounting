using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class AttachmentOwnerTests
{
    [Fact]
    public void Of_picks_the_single_owner_column()
    {
        Assert.Equal((AttachmentOwners.Voucher, 7L), AttachmentOwners.Of(7, null, null, null, null));
        Assert.Equal((AttachmentOwners.Order, 8L), AttachmentOwners.Of(null, 8, null, null, null));
        Assert.Equal((AttachmentOwners.Asset, 9L), AttachmentOwners.Of(null, null, 9, null, null));
        Assert.Equal((AttachmentOwners.Loan, 10L), AttachmentOwners.Of(null, null, null, 10, null));
        Assert.Equal((AttachmentOwners.Partner, 11L), AttachmentOwners.Of(null, null, null, null, 11));
        Assert.Throws<ErpException>(() => AttachmentOwners.Of(null, null, null, null, null));
    }

    [Fact]
    public void ByKind_and_routes_are_unique()
    {
        foreach (var o in AttachmentOwners.All) Assert.Same(o, AttachmentOwners.ByKind(o.Kind));
        Assert.Throws<ErpException>(() => AttachmentOwners.ByKind("invoice"));
        Assert.Equal(AttachmentOwners.All.Length, AttachmentOwners.All.Select(o => o.Route).Distinct().Count());
        Assert.Equal(AttachmentOwners.All.Length, AttachmentOwners.All.Select(o => o.Column).Distinct().Count());
        // Chỉ chứng từ theo kỳ khoá sổ; quyền theo màn chủ.
        Assert.Equal(["voucher"], AttachmentOwners.All.Where(o => o.PeriodLocked).Select(o => o.Kind));
        Assert.Equal(Perm.VoucherEdit, AttachmentOwners.Order.EditPerm);
        Assert.Equal(Perm.CatView, AttachmentOwners.Partner.ViewPerm);
        Assert.Equal(Perm.CatEdit, AttachmentOwners.Asset.EditPerm);
    }

    [Fact]
    public void NameOf_qualifies_every_column_with_the_alias()
    {
        Assert.Equal("v.voucher_type || ' ' || v.voucher_no", AttachmentOwners.Voucher.NameOf("v"));
        Assert.Equal("t.code || ' — ' || t.name", AttachmentOwners.Partner.NameOf("t"));
        foreach (var o in AttachmentOwners.All)
        {
            var sql = o.NameOf("zz");
            Assert.DoesNotContain("{0}", sql);
            Assert.Contains("zz.", sql);
        }
    }

    [Theory]
    [InlineData(false, true, true, false, true)]   // người tải lên tự xoá
    [InlineData(false, true, false, true, true)]   // người ghi sổ xoá tệp người khác
    [InlineData(false, true, false, false, false)] // chỉ có quyền sửa, tệp người khác
    [InlineData(false, false, true, true, false)]  // không có quyền sửa màn chủ
    [InlineData(true, true, true, true, false)]    // kỳ đã khoá
    public void CanDelete_rules(bool locked, bool canEdit, bool isUploader, bool canPost, bool expected)
        => Assert.Equal(expected, AttachmentOwners.CanDelete(locked, canEdit, isUploader, canPost));
}
