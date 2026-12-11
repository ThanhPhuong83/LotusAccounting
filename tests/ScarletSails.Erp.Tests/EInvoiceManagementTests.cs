using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Quản lý hoá đơn điện tử: danh mục ký hiệu (130) và các phần nghiệp vụ đi kèm.</summary>
public class EInvoiceManagementTests
{
    [Theory]
    [InlineData("1", "C26TAA", null)]
    [InlineData("2", "K27MBB", null)]
    [InlineData("3", "C26TAA", "Mẫu số")]
    [InlineData("1", "C26XAA", "không đúng dạng")]
    [InlineData("1", "c26taa", "không đúng dạng")]
    [InlineData("1", "C26TA", "không đúng dạng")]
    public void SeriesError_checks_template_and_serial(string template, string serial, string? error)
    {
        var e = EInvoiceRules.SeriesError(template, serial);
        if (error is null) Assert.Null(e);
        else Assert.Contains(error, e);
    }

    [Fact]
    public void SeriesYear_reads_two_digit_year()
    {
        Assert.Equal(2026, EInvoiceRules.SeriesYear("C26TAA"));
        Assert.Equal(2031, EInvoiceRules.SeriesYear("K31TBB"));
    }

    private static EInvoiceRegistrationDoc Reg(bool withCode = true, bool withoutCode = false, string? send = null, string? mode = null,
        string[]? types = null, EInvoiceCertificate[]? certs = null) => new(
        "new", new DateTime(2026, 3, 10), "Công ty A", "0101112224", "10113", "Chi cục Thuế Ba Đình", "Nguyễn Văn A", "1 Đường Thử", "kt@example.com",
        "0241234567", "Hà Nội", "Nguyễn Văn A", withCode, withoutCode, false, send, mode, types ?? ["vat"],
        certs ?? [new EInvoiceCertificate("CA thử", "5404FFFE", new DateTime(2026, 1, 1), new DateTime(2027, 12, 31))]);

    [Fact]
    public void Registration_valid_and_xml_flags()
    {
        var d = Reg(withoutCode: true, send: "provider", mode: "summary", types: ["vat", "sales"]);
        Assert.Empty(EInvoiceRegistrationRules.Validate(d));
        var x = EInvoiceRules.ToText(EInvoiceRegistrationRules.BuildXml(d));
        Assert.Contains("<CMa>1</CMa>", x);
        Assert.Contains("<KCMa>1</KCMa>", x);
        Assert.Contains("<CDLQTCTN>1</CDLQTCTN>", x);
        Assert.Contains("<CDLTTDCQT>0</CDLTTDCQT>", x);
        Assert.Contains("<CBTHop>1</CBTHop>", x);
        Assert.Contains("<HDBHang>1</HDBHang>", x);
        Assert.Contains("<HDBTSCong>0</HDBTSCong>", x);
        Assert.Contains("<TNgay>2026-01-01</TNgay>", x);
        Assert.Contains("<HThuc>1</HThuc>", x);
    }

    [Fact]
    public void Registration_collects_errors()
    {
        var errs = EInvoiceRegistrationRules.Validate(Reg(withCode: false, withoutCode: true, types: [], certs: []) with { ContactEmail = "x", TaxOfficeName = null });
        Assert.Contains(errs, e => e.Contains("cách gửi dữ liệu"));
        Assert.Contains(errs, e => e.Contains("phương thức chuyển"));
        Assert.Contains(errs, e => e.Contains("loại hoá đơn"));
        Assert.Contains(errs, e => e.Contains("chứng thư số"));
        Assert.Contains(errs, e => e.Contains("Thư điện tử"));
        Assert.Contains(errs, e => e.Contains("cơ quan thuế"));
        Assert.Contains(EInvoiceRegistrationRules.Validate(Reg(withCode: false)), e => e.Contains("hình thức hoá đơn"));
        var dup = new EInvoiceCertificate("CA", "AB", new DateTime(2026, 1, 1), new DateTime(2026, 2, 1));
        var e2 = EInvoiceRegistrationRules.Validate(Reg(certs: [dup, dup with { Action = "stop" }]));
        Assert.Contains(e2, e => e.Contains("đã hết hạn"));
        Assert.Contains(e2, e => e.Contains("trùng số sê-ri"));
    }

    [Fact]
    public void Registration_series_warnings()
    {
        Assert.Contains(EInvoiceRegistrationRules.SeriesWarnings(null, [("1", "C26TAA")]), w => w.Contains("Chưa có tờ khai"));
        Assert.Empty(EInvoiceRegistrationRules.SeriesWarnings(null, []));
        var acc = Reg();
        Assert.Empty(EInvoiceRegistrationRules.SeriesWarnings(acc, [("1", "C26TAA")]));
        var w = EInvoiceRegistrationRules.SeriesWarnings(acc, [("2", "K26TBB")]);
        Assert.Contains(w, x => x.Contains("không mã"));
        Assert.Contains(w, x => x.Contains("hoá đơn bán hàng"));
    }

    private static ErrorNoticeDoc Notice(int kind = 1, params ErrorNoticeLine[] lines) => new(kind, new DateTime(2026, 3, 15), "Hà Nội",
        kind == 2 ? "123/TB" : null, kind == 2 ? new DateTime(2026, 3, 14) : null, "10113", "Chi cục Thuế", "Công ty A", "0101112224", lines);

    private static ErrorNoticeLine NLine(string nature = "cancel", string reason = "Sai tên người mua", int no = 1, int day = 2)
        => new("1", "C26TAA", no, new DateTime(2026, 3, day), null, nature, reason);

    [Fact]
    public void ErrorNotice_xml_and_valid()
    {
        var d = Notice(2, NLine(), NLine("explain", "Giải trình sai địa chỉ", 2));
        Assert.Empty(ErrorNoticeRules.Validate(d));
        var x = EInvoiceRules.ToText(ErrorNoticeRules.BuildXml(d));
        Assert.Contains("<Loai>2</Loai>", x);
        Assert.Contains("<So>123/TB</So>", x);
        Assert.Contains("<NTBCCQT>2026-03-14</NTBCCQT>", x);
        Assert.Contains("<TCTBao>1</TCTBao>", x);
        Assert.Contains("<TCTBao>4</TCTBao>", x);
        Assert.Contains("<SHDon>2</SHDon>", x);
        Assert.DoesNotContain("<So>", EInvoiceRules.ToText(ErrorNoticeRules.BuildXml(Notice(1, NLine()))));
    }

    [Fact]
    public void ErrorNotice_errors()
    {
        Assert.Contains(ErrorNoticeRules.Validate(Notice(1)), e => e.Contains("ít nhất một hoá đơn"));
        var e = ErrorNoticeRules.Validate(Notice(2, NLine(reason: "ab"), NLine(day: 20), NLine("x")) with { TaxNoticeNo = null, TaxOfficeName = null });
        Assert.Contains(e, x => x.Contains("số thông báo của cơ quan thuế"));
        Assert.Contains(e, x => x.Contains("lý do"));
        Assert.Contains(e, x => x.Contains("sau ngày thông báo"));
        Assert.Contains(e, x => x.Contains("tính chất"));
        Assert.Contains(e, x => x.Contains("trùng"));
        Assert.Contains(e, x => x.Contains("cơ quan thuế quản lý"));
    }

    [Fact]
    public void Problems_classify()
    {
        var now = new DateTime(2026, 3, 20, 12, 0, 0);
        EInvoiceProblem? C(string status, string serial = "C26TAA", string? code = null, double hours = 1, bool notice = false)
            => EInvoiceProblems.Classify(new EInvoiceState(status, serial, code, now.AddHours(-hours), now.AddHours(-hours), notice), now);
        Assert.Equal("error", C("error")!.Code);
        Assert.Equal("high", C("error")!.Severity);
        Assert.Null(C("sent", hours: 23));
        Assert.Equal("refresh", C("sent", hours: 25)!.Action);
        Assert.Equal("no_code", C("accepted")!.Code);
        Assert.Null(C("accepted", code: "M1"));
        Assert.Null(C("issued", serial: "K26TAA"));
        Assert.Equal("notice", C("cancelled")!.Action);
        Assert.Null(C("cancelled", notice: true));
        Assert.Null(C("cancelled", serial: "K26TAA"));
        Assert.Null(C("draft", hours: 48));
        Assert.Equal("stale_draft", C("draft", hours: 73)!.Code);
        Assert.Null(C("replaced"));
    }

    [Fact]
    public void Mail_cc_and_default_template()
    {
        Assert.Equal(["a@x.vn", "b@y.vn"], EInvoiceMail.CcList(" a@x.vn; b@y.vn, A@X.VN "));
        Assert.Null(EInvoiceMail.CcError(null));
        Assert.Null(EInvoiceMail.CcError("a@x.vn;b@y.vn"));
        Assert.Contains("không đúng dạng", EInvoiceMail.CcError("a@x.vn; sai"));
        Assert.Contains("Tối đa 5", EInvoiceMail.CcError("a@x.vn b@x.vn c@x.vn d@x.vn e@x.vn f@x.vn"));
        Assert.Null(MailTemplates.Validate([MailTemplates.DefaultEInvoice], MailTemplates.EInvoiceFields));
        Assert.Equal(MailTemplates.EInvoiceKind, MailTemplates.KindOf("einvoice")!.Key);
    }
}
