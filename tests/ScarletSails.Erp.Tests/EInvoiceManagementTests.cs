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
        // Tờ khai lập trước 01/7/2026: mẫu / XML cũ.
        Assert.Contains("<PBan>2.1.0</PBan>", x);
        Assert.DoesNotContain("TNDDPLuat", x);
        Assert.DoesNotContain("HDTMai", x);
    }

    private static EInvoiceRegistrationDoc Reg91(bool withCode = true, bool withoutCode = false, string? send = null, string[]? modes = null,
        string[]? types = null, string nation = "VN", string? idNo = "001090012345", string? passport = null) => Reg(withCode, withoutCode, send, null, types,
        [new EInvoiceCertificate("CA thử", "5404FFFE", new DateTime(2026, 1, 1, 8, 30, 15), new DateTime(2027, 12, 31, 23, 59, 59))]) with
    {
        RegDate = new DateTime(2026, 7, 15), DataModes = modes ?? [], RepPhone = "0912345678", RepIdNo = idNo, RepPassport = passport,
        RepNationalityCode = nation, RepNationality = nation == "VN" ? "Việt Nam" : "Nhật Bản", RepBirthDate = new DateTime(1980, 5, 20),
    };

    private static List<string> Order(System.Xml.Linq.XElement e) => e.Elements().Select(x => x.Name.LocalName).ToList();

    [Fact]
    public void Registration_tt91_xml_211_order_and_flags()
    {
        var d = Reg91(withoutCode: true, send: "provider", modes: ["full", "transactions"], types: ["vat", "commercial", "foreign_supplier"]) with
        {
            CashRegisterNoCode = true, ForeignPlatform = true,
            Providers = [new EInvoiceServiceOrg("Công ty Dịch vụ HĐĐT", "0102030405", new DateTime(2026, 7, 1), null, "Hợp đồng 01/2026")],
        };
        Assert.Empty(EInvoiceRegistrationRules.Validate(d));
        var doc = EInvoiceRegistrationRules.BuildXml(d);
        var dl = doc.Root!.Element("DLTKhai")!;
        Assert.Equal(["PBan", "MSo", "Ten", "HThuc", "TNNT", "MST", "CQTQLy", "MCQTQLy", "TNDDPLuat", "DTDDPLuat", "CCCDan", "MQTNDDPLuat", "QTDDPLuat",
            "NSDDPLuat", "DCLHe", "DCTDTu", "NLHe", "DTLHe", "DDanh", "NLap"], Order(dl.Element("TTChung")!));
        var nd = dl.Element("NDTKhai")!;
        Assert.Equal(["HTHDon", "HTGDLHDDT", "PThuc", "LHDSDung", "DSCTSSDung", "TTTCGP"], Order(nd));
        Assert.Equal(["CMa", "CMTMTTien", "KCMTMTTien", "KCMa"], Order(nd.Element("HTHDon")!));
        Assert.Equal(["NNTDBKKhan", "CQXLTSCong", "CDLTTDCQT", "CDLQTCTN", "TCNNgoai"], Order(nd.Element("HTGDLHDDT")!));
        Assert.Equal(["CDDu", "CDLTHDThu", "CBTHop", "CTTCTGDich"], Order(nd.Element("PThuc")!));
        Assert.Equal(["HDGTGT", "HDGTGTTHBLai", "HDBHang", "HDBHTHBLai", "HDTMai", "HDNCCNNgoai", "HDBTSCong", "HDBHDTQGia", "HDKhac", "CTu"],
            Order(nd.Element("LHDSDung")!));
        var x = EInvoiceRules.ToText(doc);
        Assert.Contains("<PBan>2.1.1</PBan>", x);
        Assert.Contains("<MSo>01/ĐKTĐ-HĐĐT</MSo>", x);
        Assert.Contains("<TNDDPLuat>Nguyễn Văn A</TNDDPLuat>", x);
        Assert.Contains("<CCCDan>001090012345</CCCDan>", x);
        Assert.Contains("<MQTNDDPLuat>VN</MQTNDDPLuat>", x);
        Assert.Contains("<NSDDPLuat>1980-05-20</NSDDPLuat>", x);
        Assert.Contains("<KCMTMTTien>1</KCMTMTTien>", x);
        Assert.Contains("<TCNNgoai>1</TCNNgoai>", x);
        Assert.Contains("<CDDu>1</CDDu>", x);
        Assert.Contains("<CTTCTGDich>1</CTTCTGDich>", x);
        Assert.Contains("<CBTHop>0</CBTHop>", x);
        Assert.Contains("<HDTMai>1</HDTMai>", x);
        Assert.Contains("<HDNCCNNgoai>1</HDNCCNNgoai>", x);
        Assert.Contains("<HDBHang>0</HDBHang>", x);
        // Thời hạn chứng thư: kiểu ngày giờ YYYY-MM-DDThh:mm:ss.
        Assert.Contains("<TNgay>2026-01-01T08:30:15</TNgay>", x);
        Assert.Contains("<DNgay>2027-12-31T23:59:59</DNgay>", x);
        Assert.Contains("<MSTTCGP>0102030405</MSTTCGP>", x);
        Assert.Contains("<TNgay>2026-07-01</TNgay>", x);
        Assert.Contains("<GChu>Hợp đồng 01/2026</GChu>", x);
        Assert.DoesNotContain("<DNgay>2026", x.Split("<TTTCGP>")[1]);
        Assert.DoesNotContain("TTTCTN", x);
        Assert.DoesNotContain("SHChieu", x);
    }

    [Fact]
    public void Registration_tt91_with_code_only_clears_no_code_flags()
    {
        var d = Reg91(send: "provider", modes: ["full"]) with { HardArea = true };
        var x = EInvoiceRules.ToText(EInvoiceRegistrationRules.BuildXml(d));
        Assert.Contains("<NNTDBKKhan>1</NNTDBKKhan>", x);
        Assert.Contains("<CDLQTCTN>0</CDLQTCTN>", x);
        Assert.Contains("<CDDu>0</CDDu>", x);
        Assert.Contains("<KCMTMTTien>0</KCMTMTTien>", x);
    }

    [Fact]
    public void Registration_tt91_validation()
    {
        Assert.Empty(EInvoiceRegistrationRules.Validate(Reg91()));
        var e = EInvoiceRegistrationRules.Validate(Reg91(idNo: "123") with { RepPhone = null, RepBirthDate = null, TaxOfficeCode = null, Place = null });
        Assert.Contains(e, x => x.Contains("điện thoại của người đại diện"));
        Assert.Contains(e, x => x.Contains("12 chữ số"));
        Assert.Contains(e, x => x.Contains("ngày sinh"));
        Assert.Contains(e, x => x.Contains("mã cơ quan thuế"));
        Assert.Contains(e, x => x.Contains("địa danh"));
        // Người liên hệ / điện thoại liên hệ không bắt buộc trên mẫu mới.
        Assert.Empty(EInvoiceRegistrationRules.Validate(Reg91() with { ContactName = null, ContactPhone = null }));
        // Người nước ngoài: hộ chiếu thay cho số định danh.
        Assert.Contains(EInvoiceRegistrationRules.Validate(Reg91(nation: "JP", idNo: null)), x => x.Contains("hộ chiếu"));
        var jp = Reg91(nation: "JP", idNo: null, passport: "TR1234567");
        Assert.Empty(EInvoiceRegistrationRules.Validate(jp));
        var jx = EInvoiceRules.ToText(EInvoiceRegistrationRules.BuildXml(jp));
        Assert.Contains("<SHChieu>TR1234567</SHChieu>", jx);
        Assert.DoesNotContain("CCCDan", jx);
        Assert.Contains(EInvoiceRegistrationRules.Validate(Reg91(nation: "V1")), x => x.Contains("Mã quốc tịch"));
        // Không mã từ máy tính tiền cũng phải chọn hình thức gửi + phương thức chuyển.
        var nc = EInvoiceRegistrationRules.Validate(Reg91() with { CashRegisterNoCode = true });
        Assert.Contains(nc, x => x.Contains("hình thức gửi dữ liệu"));
        Assert.Contains(nc, x => x.Contains("phương thức chuyển dữ liệu"));
        Assert.Contains(EInvoiceRegistrationRules.Validate(Reg91(withCode: false) with { HardArea = true, WithoutCode = true, SendMethod = "direct", DataModes = ["full"] }),
            x => x.Contains("Mục 2a"));
        var org = EInvoiceRegistrationRules.Validate(Reg91() with
        {
            Transmitters = [new EInvoiceServiceOrg("", "12", new DateTime(2026, 7, 2), new DateTime(2026, 7, 1))],
        });
        Assert.Contains(org, x => x.Contains("Đơn vị truyền nhận dòng 1: chưa nhập tên"));
        Assert.Contains(org, x => x.Contains("mã số thuế"));
        Assert.Contains(org, x => x.Contains("đến ngày trước từ ngày"));
        Assert.Contains(EInvoiceRegistrationRules.Validate(Reg91() with { Signer = new string('A', 51) }), x => x.Contains("tối đa 50"));
    }

    [Fact]
    public void Registration_legacy_rejects_tt91_only_types()
    {
        Assert.Contains(EInvoiceRegistrationRules.Validate(Reg(types: ["commercial"])), x => x.Contains("không có trên mẫu cũ"));
        Assert.True(EInvoiceRegistrationRules.IsLegacy(new DateTime(2026, 6, 30)));
        Assert.False(EInvoiceRegistrationRules.IsLegacy(new DateTime(2026, 7, 1)));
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

    private static ErrorNoticeDoc Notice(int kind = 1, params ErrorNoticeLine[] lines) => NoticeAt(new DateTime(2025, 3, 15), kind, lines);

    private static ErrorNoticeDoc NoticeAt(DateTime date, int kind, params ErrorNoticeLine[] lines) => new(kind, date, "Hà Nội",
        kind == 2 ? "123/TB" : null, kind == 2 ? date.AddDays(-1) : null, "10113", "Chi cục Thuế", "Công ty A", "0101112224", lines);

    private static ErrorNoticeLine NLine(string nature = "cancel", string reason = "Sai tên người mua", int no = 1, int day = 2, int year = 2025, string? status = null)
        => new("1", "C25TAA", no, new DateTime(year, 3, day), null, nature, reason, status);

    [Fact]
    public void ErrorNotice_xml_and_valid()
    {
        // Mẫu trước 01/6/2025 (Thông tư 78/2021): tính chất huỷ / điều chỉnh / thay thế / giải trình, có XML.
        var d = Notice(2, NLine(), NLine("explain", "Giải trình sai địa chỉ", 2));
        Assert.True(ErrorNoticeRules.IsLegacy(d.NoticeDate));
        Assert.Empty(ErrorNoticeRules.Validate(d));
        var x = EInvoiceRules.ToText(ErrorNoticeRules.BuildXml(d));
        Assert.Contains("<Loai>2</Loai>", x);
        Assert.Contains("<So>123/TB</So>", x);
        Assert.Contains("<NTBCCQT>2025-03-14</NTBCCQT>", x);
        Assert.Contains("<TCTBao>1</TCTBao>", x);
        Assert.Contains("<TCTBao>4</TCTBao>", x);
        Assert.Contains("<SHDon>2</SHDon>", x);
        Assert.Contains("có sai sót", x);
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
    public void ErrorNotice_from_2025_06_notify_or_explain()
    {
        // Từ 01/6/2025 (NĐ 70/2025 Phụ lục IA, từ 01/7/2026 TT 91/2026 Phụ lục III): cột (8) "Thông báo/ Giải trình".
        Assert.False(ErrorNoticeRules.IsLegacy(new DateTime(2025, 6, 1)));
        Assert.True(ErrorNoticeRules.IsLegacy(new DateTime(2025, 5, 31)));
        Assert.Contains("70/2025", ErrorNoticeRules.LegalBasis(new DateTime(2026, 6, 30)));
        Assert.Contains("91/2026", ErrorNoticeRules.LegalBasis(new DateTime(2026, 7, 1)));
        var at = new DateTime(2026, 8, 10);
        var ok1 = NoticeAt(at, 1, NLine("notify", "Sai địa chỉ người mua", year: 2026, status: "issued"));
        Assert.Empty(ErrorNoticeRules.Validate(ok1));
        var ok2 = NoticeAt(at, 2, NLine("explain", "Hoá đơn lập đúng hợp đồng", year: 2026));
        Assert.Empty(ErrorNoticeRules.Validate(ok2));
        Assert.Equal("Hoá đơn lập đúng hợp đồng (Thông báo của CQT số 123/TB ngày 09/08/2026)", ErrorNoticeRules.ReasonColumn(ok2, ok2.Lines[0]));
        Assert.Equal("Sai địa chỉ người mua", ErrorNoticeRules.ReasonColumn(ok1, ok1.Lines[0]));
        // Không còn huỷ / điều chỉnh / thay thế trên thông báo; loại 1 chỉ thông báo, loại 2 chỉ giải trình.
        Assert.Contains(ErrorNoticeRules.Validate(NoticeAt(at, 1, NLine("cancel", year: 2026))), x => x.Contains("không còn huỷ"));
        Assert.Contains(ErrorNoticeRules.Validate(NoticeAt(at, 1, NLine("explain", year: 2026))), x => x.Contains("chỉ thông báo"));
        Assert.Contains(ErrorNoticeRules.Validate(NoticeAt(at, 2, NLine("notify", year: 2026))), x => x.Contains("giải trình"));
        // Hoá đơn đã bị thay thế / đã huỷ: không thông báo.
        Assert.Contains(ErrorNoticeRules.Validate(NoticeAt(at, 1, NLine("notify", year: 2026, status: "replaced"))), x => x.Contains("bị thay thế"));
        Assert.Contains(ErrorNoticeRules.Validate(NoticeAt(at, 1, NLine("notify", year: 2026, status: "cancelled"))), x => x.Contains("huỷ"));
        // XML 2.1.1 (QĐ 1233/QĐ-CT): Loai = cột (8); không còn TCTBao; MCCQT; LADHDDT theo ngày lập hoá đơn (Phụ lục VI).
        var x1 = ErrorNoticeRules.BuildXml(ok2);
        var dl = x1.Root!.Element("DLTBao")!;
        Assert.Equal(["PBan", "MSo", "Ten", "Loai", "MCQT", "TCQT", "So", "NTBCCQT", "MST", "TNNT", "DDanh", "NTBao", "DSHDon"],
            dl.Elements().Select(e => e.Name.LocalName).ToArray());
        Assert.Equal(("2.1.1", "2", "123/TB", "2026-08-09"), (dl.Element("PBan")!.Value, dl.Element("Loai")!.Value, dl.Element("So")!.Value, dl.Element("NTBCCQT")!.Value));
        var h = dl.Element("DSHDon")!.Element("HDon")!;
        Assert.Equal(("1", "Hoá đơn lập đúng hợp đồng (Thông báo của CQT số 123/TB ngày 09/08/2026)"), (h.Element("LADHDDT")!.Value, h.Element("LDo")!.Value));
        Assert.Empty(x1.Descendants("TCTBao"));
        var ok3 = NoticeAt(at, 1, new ErrorNoticeLine("1", "C26TAA", 7, new DateTime(2026, 7, 5), "M1-ABC", "notify", "Sai địa chỉ người mua", "issued"));
        var h3 = ErrorNoticeRules.BuildXml(ok3).Descendants("HDon").Single();
        Assert.Equal(("5", "M1-ABC"), (h3.Element("LADHDDT")!.Value, h3.Element("MCCQT")!.Value));
        Assert.Empty(ErrorNoticeRules.BuildXml(ok3).Descendants("So"));
        // Bắt buộc: địa danh, mã cơ quan thuế; lý do (kèm số thông báo CQT) tối đa 255 ký tự.
        var miss = ErrorNoticeRules.Validate(ok1 with { Place = null, TaxOfficeCode = null });
        Assert.Contains(miss, x => x.Contains("địa danh"));
        Assert.Contains(miss, x => x.Contains("mã cơ quan thuế"));
        Assert.Contains(ErrorNoticeRules.Validate(NoticeAt(at, 2, NLine("explain", new string('a', 250), year: 2026))), x => x.Contains("255"));
        Assert.Equal("Thông báo", ErrorNoticeRules.NatureLabel("notify"));
        Assert.Equal("Huỷ", ErrorNoticeRules.NatureLabel("cancel"));
    }

    [Fact]
    public void ErrorNotice_form_xlsx_9_columns()
    {
        var d = NoticeAt(new DateTime(2026, 8, 10), 2, NLine("explain", "Hoá đơn lập đúng hợp đồng", year: 2026));
        using var wb = new ClosedXML.Excel.XLWorkbook(new MemoryStream(ScarletSails.Erp.Api.Features.EInvoiceErrorNoticeEndpoints.FormXlsx(d)));
        var ws = wb.Worksheet(1);
        var text = string.Join("|", ws.CellsUsed().Select(c => c.GetString()));
        Assert.Contains("THÔNG BÁO HÓA ĐƠN ĐIỆN TỬ ĐÃ LẬP SAI", text);
        Assert.Contains("Thông báo/ Giải trình", text);
        Assert.Contains("Lý do/Thông báo của CQT", text);
        Assert.Contains("(9)", text);
        Assert.Contains("Hóa đơn điện tử theo Nghị định 123/2020/NĐ-CP, Nghị định 70/2025/NĐ-CP", text);
        Assert.Contains("Giải trình", text);
        Assert.Contains("91/2026/TT-BTC", text);
        Assert.Contains("(Chữ ký số của người mua nếu có)", text);
    }

    [Fact]
    public void Problems_classify()
    {
        var now = new DateTime(2026, 3, 20, 12, 0, 0);
        EInvoiceProblem? C(string status, string serial = "C26TAA", string? code = null, double hours = 1, bool notice = false, DateTime? issued = null)
            => EInvoiceProblems.Classify(new EInvoiceState(status, serial, code, now.AddHours(-hours), now.AddHours(-hours), notice,
                issued ?? new DateTime(2025, 5, 20)), now);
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
        // Từ 01/6/2025 mẫu 04/SS không còn "Huỷ" — không nhắc thông báo huỷ.
        Assert.Null(C("cancelled", issued: new DateTime(2025, 6, 1)));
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
