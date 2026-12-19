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
        Assert.Equal((AttachmentOwners.CashRequest, 12L), AttachmentOwners.Of(null, null, null, null, null, 12));
        Assert.Equal((AttachmentOwners.CloseTask, 13L), AttachmentOwners.Of(null, null, null, null, null, closeTaskId: 13));
        Assert.Equal((AttachmentOwners.DmsVisit, 14L), AttachmentOwners.Of(null, null, null, null, null, dmsVisitId: 14));
        Assert.Equal((AttachmentOwners.DmsRequest, 15L), AttachmentOwners.Of(null, null, null, null, null, dmsRequestId: 15));
        Assert.Equal((AttachmentOwners.DmsOutlet, 16L), AttachmentOwners.Of(null, null, null, null, null, dmsOutletId: 16));
        Assert.Equal((AttachmentOwners.DmsDelivery, 17L), AttachmentOwners.Of(null, null, null, null, null, dmsDeliveryId: 17));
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
        Assert.Equal(Perm.VoucherEdit, AttachmentOwners.CashRequest.EditPerm);
    }

    [Fact]
    public void Only_cash_requests_freeze_their_files_by_status()
    {
        // Đề nghị thu / chi theo trạng thái; việc khoá sổ (163) theo kỳ của danh mục đã khoá sổ; phiếu không phù hợp (272) đã đóng; đề xuất điểm bán (310) đã duyệt / từ chối.
        Assert.Equal(["cash_request", "close_task", "ncr", "dms_request"], AttachmentOwners.All.Where(o => o.FrozenSql is not null).Select(o => o.Kind));
        Assert.Contains("f.year = t.year and f.month = t.month and f.is_locked", AttachmentOwners.CloseTask.FrozenOf("t"));
        Assert.Equal("r.status not in ('draft', 'rejected')", AttachmentOwners.CashRequest.FrozenOf("r"));
        Assert.Equal("false", AttachmentOwners.Partner.FrozenOf("r"));
        Assert.All(AttachmentOwners.All.Where(o => o.FrozenSql is not null), o => Assert.False(string.IsNullOrWhiteSpace(o.FrozenMessage)));
    }

    [Fact]
    public void KindSql_names_every_owner_column()
    {
        var sql = AttachmentOwners.KindSql("a");
        foreach (var o in AttachmentOwners.All) Assert.Contains($"when a.{o.Column} is not null then '{o.Kind}'", sql);
        Assert.StartsWith("case ", sql);
        Assert.EndsWith(" end", sql);
    }

    [Theory]
    [InlineData(0L, 1L, null, false)]                       // không đặt hạn mức
    [InlineData(0L, 10L * 1024 * 1024, 10, false)]          // vừa khít hạn mức
    [InlineData(1L, 10L * 1024 * 1024, 10, true)]           // vượt 1 byte
    [InlineData(500L * 1024 * 1024, 1L, 500, true)]         // đã đầy
    [InlineData(400L * 1024 * 1024, 5L * 1024 * 1024, 500, false)]
    public void QuotaError_checks_used_plus_new_file(long used, long adding, int? quotaMb, bool blocked)
    {
        var err = AttachmentRules.QuotaError(used, adding, quotaMb);
        Assert.Equal(blocked, err is not null);
        if (err is not null) Assert.Contains($"{quotaMb:N0} MB", err);
    }

    [Fact]
    public void Quota_counts_staged_bundle_files_and_reports_room()
    {
        const long mb = 1024 * 1024;
        // 90 MB đính kèm + 8 MB giữ tạm (Used = 98 MB) → còn 2 MB; tệp 3 MB vượt, thông báo nêu phần giữ tạm.
        var err = AttachmentRules.QuotaError(98 * mb, 3 * mb, 100, staged: 8 * mb);
        Assert.NotNull(err);
        Assert.Contains("đang giữ tạm", err);
        Assert.DoesNotContain("giữ tạm", AttachmentRules.QuotaError(98 * mb, 3 * mb, 100)!);
        Assert.Equal(2 * mb, AttachmentRules.Room(98 * mb, 100));
        Assert.Equal(0, AttachmentRules.Room(120 * mb, 100));          // đã vượt (giảm hạn mức) → không âm
        Assert.Null(AttachmentRules.Room(98 * mb, null));               // không giới hạn
        Assert.Contains("thêm tệp 30 KB", AttachmentRules.QuotaError(100 * mb, 30 * 1024, 100));   // tệp nhỏ không thành "0,0 MB"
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
            if (o.FrozenSql is not null) Assert.Contains("zz.", o.FrozenOf("zz"));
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
