using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Sổ thông báo của cơ quan thuế (179): mẫu Phụ lục IV TT 91/2026, hạn 01/TB-RSĐT, kiểm tra nhập, chặn phát hành theo 01/TB-NSD / 01/TB-SD.</summary>
public class EInvoiceTaxNoticeTests
{
    private static readonly DateTime Today = new(2026, 12, 13);

    private static TaxNoticeInput Input(string form, string? result = null, DateTime? due = null, DateTime? from = null, DateTime? to = null, string? scope = null,
        List<TaxNoticeLineInput>? lines = null)
        => new(form, "123/TB-CCT", new DateTime(2026, 12, 10), new DateTime(2026, 12, 11), "Thuế cơ sở 1", null, result, due, from, to, scope, null, lines);

    private static readonly List<TaxNoticeLineInput> OneLine = [new("1", "C26TAA", 5, new DateTime(2026, 12, 1), "Có mã", "Sai thuế suất")];

    [Fact]
    public void Forms_cover_appendix_IV()
    {
        string[] expected = ["01/TB-TNĐT", "01/TB-ĐKĐT", "01/TB-SSĐT", "01/TB-RSĐT", "01/TB-KTDL", "01/TB-BSTT-NNT", "01/TB-NSD", "01/TB-SD", "01/TB-SDPS", "01/TB-KTT"];
        Assert.All(expected, e => Assert.Contains(TaxNoticeRules.Forms, f => f.Form == e));
        Assert.True(TaxNoticeRules.Of("rsdt")!.Action);
        Assert.False(TaxNoticeRules.Of("ssdt")!.Action);
    }

    [Fact]
    public void Rsdt_due_two_days_from_received_others_none()
    {
        Assert.Equal(new DateTime(2026, 12, 13), TaxNoticeRules.DefaultDue("rsdt", new DateTime(2026, 12, 11)));
        Assert.Null(TaxNoticeRules.DefaultDue("bstt", new DateTime(2026, 12, 11)));
        Assert.Null(TaxNoticeRules.DefaultDue("ssdt", new DateTime(2026, 12, 11)));
    }

    [Theory]
    [InlineData("rsdt", null, "open")]
    [InlineData("bstt", null, "open")]
    [InlineData("ktt", null, "open")]
    [InlineData("ssdt", "accepted", "done")]
    [InlineData("ssdt", "rejected", "open")]
    [InlineData("ktdl", "rejected", "open")]
    [InlineData("nsd", null, "done")]
    public void Initial_status(string form, string? result, string expected)
        => Assert.Equal(expected, TaxNoticeRules.InitialStatus(TaxNoticeRules.Of(form)!, result));

    [Fact]
    public void Valid_inputs_pass()
    {
        Assert.Empty(TaxNoticeRules.Validate(Input("rsdt", lines: OneLine), Today));
        Assert.Empty(TaxNoticeRules.Validate(Input("ssdt", "accepted"), Today));
        Assert.Empty(TaxNoticeRules.Validate(Input("bstt", due: new DateTime(2026, 12, 20)), Today));
        Assert.Empty(TaxNoticeRules.Validate(Input("nsd", from: new DateTime(2026, 12, 12, 8, 0, 0), scope: "all"), Today));
        Assert.Empty(TaxNoticeRules.Validate(Input("sd", from: new DateTime(2026, 12, 15)), Today));
    }

    [Theory]
    [InlineData("xx", "Chọn mẫu")]
    [InlineData("ssdt", "Chọn kết quả")]
    [InlineData("rsdt", "hoá đơn cần rà soát")]
    [InlineData("bstt", "hạn gửi")]
    [InlineData("nsd", "thời điểm có hiệu lực")]
    public void Missing_fields_by_form(string form, string error)
        => Assert.Contains(TaxNoticeRules.Validate(Input(form), Today), e => e.Contains(error));

    [Fact]
    public void Field_rules()
    {
        Assert.Contains(TaxNoticeRules.Validate(Input("tndt", "accepted") with { ReceivedDate = new DateTime(2026, 12, 9) }, Today), e => e.Contains("trước ngày thông báo"));
        Assert.Contains(TaxNoticeRules.Validate(Input("tndt", "accepted") with { NoticeDate = Today.AddDays(1), ReceivedDate = Today.AddDays(1) }, Today), e => e.Contains("sau hôm nay"));
        Assert.Contains(TaxNoticeRules.Validate(Input("rsdt", "accepted", lines: OneLine), Today), e => e.Contains("không có kết quả"));
        Assert.Contains(TaxNoticeRules.Validate(Input("sd", from: Today, to: Today.AddDays(2)), Today), e => e.Contains("thời điểm kết thúc"));
        Assert.Contains(TaxNoticeRules.Validate(Input("nsd", from: Today, to: Today.AddHours(-1), scope: "all"), Today), e => e.Contains("phải sau"));
        Assert.Contains(TaxNoticeRules.Validate(Input("nsd", from: Today), Today), e => e.Contains("phạm vi"));
        Assert.Contains(TaxNoticeRules.Validate(Input("ssdt", "accepted", lines: OneLine), Today), e => e.Contains("không nêu danh sách"));
        Assert.Contains(TaxNoticeRules.Validate(Input("rsdt", lines: [new("12", "C26", 0, null, null, null)]), Today), e => e.Contains("ký hiệu mẫu số"));
        Assert.Contains(TaxNoticeRules.Validate(Input("rsdt", lines: [.. OneLine, .. OneLine]), Today), e => e.Contains("trùng"));
        Assert.Contains(TaxNoticeRules.Validate(Input("bstt", due: new DateTime(2026, 12, 1)), Today), e => e.Contains("Hạn xử lý"));
    }

    private static StopNotice Nsd(DateTime from, DateTime? to = null, string scope = "all") => new("nsd", "9/TB", from.Date, from, to, scope);
    private static StopNotice Sd(DateTime from) => new("sd", "10/TB", from.Date, from, null, null);

    [Fact]
    public void Stop_blocks_while_effective_until_continue_notice()
    {
        var at = new DateTime(2026, 12, 12, 10, 0, 0);
        Assert.Null(TaxNoticeRules.Stopped([], at, false));
        Assert.Contains("01/TB-NSD số 9/TB", TaxNoticeRules.Stopped([Nsd(at.AddHours(-1))], at, false));
        Assert.Null(TaxNoticeRules.Stopped([Nsd(at.AddHours(1))], at, false));                                     // chưa hiệu lực
        Assert.Contains("tạm ngừng", TaxNoticeRules.Stopped([Nsd(at.AddHours(-1), at.AddDays(1))], at, false));
        Assert.Null(TaxNoticeRules.Stopped([Nsd(at.AddDays(-2), at.AddDays(-1))], at, false));                     // hết tạm ngừng
        Assert.Null(TaxNoticeRules.Stopped([Nsd(at.AddDays(-2)), Sd(at.AddDays(-1))], at, false));                // đã tiếp tục
        Assert.NotNull(TaxNoticeRules.Stopped([Nsd(at.AddDays(-2)), Sd(at.AddDays(1))], at, false));              // tiếp tục từ ngày mai
        Assert.NotNull(TaxNoticeRules.Stopped([Sd(at.AddDays(-3)), Nsd(at.AddDays(-2))], at, false));             // tiếp tục trước lần ngừng mới
        Assert.Null(TaxNoticeRules.Stopped([Nsd(at.AddHours(-1), scope: "cash_register")], at, false));           // chỉ máy tính tiền
        Assert.Contains("máy tính tiền", TaxNoticeRules.Stopped([Nsd(at.AddHours(-1), scope: "cash_register")], at, true));
    }
}
