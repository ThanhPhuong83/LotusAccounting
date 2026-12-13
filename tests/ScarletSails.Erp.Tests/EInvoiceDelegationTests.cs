using System.Xml.Linq;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Mục 6 "Đăng ký ủy nhiệm lập hóa đơn" mẫu 01/ĐKTĐ-HĐĐT (khoản 3 Điều 9 TT 91/2026; XML QĐ 1233/QĐ-CT Phần II mục I.2) — 180.</summary>
public class EInvoiceDelegationTests
{
    private static EInvoiceDelegation Row(string serial = "C26TAA", string tax = "0109998887", string template = "1", DateTime? to = null) => new(
        "Hóa đơn giá trị gia tăng", template, serial, tax, "Công ty Nhận Ủy Nhiệm", "Lập hoá đơn bán hàng qua sàn", new DateTime(2026, 8, 1),
        to ?? new DateTime(2027, 7, 31), "Bên nhận ủy nhiệm thu tiền");

    private static EInvoiceRegistrationDoc Doc(string? role = "delegator", string kind = "change", params EInvoiceDelegation[] rows) => new(
        kind, new DateTime(2026, 7, 20), "Công ty A", "0101112224", "10113", "Thuế cơ sở 1 Hà Nội", null, "1 Đường Thử", "kt@example.com",
        null, "Hà Nội", "Nguyễn Văn A", false, false, false, null, null, [],
        [new EInvoiceCertificate("CA thử", "5404FFFE", new DateTime(2026, 1, 1, 8, 0, 0), new DateTime(2027, 12, 31, 23, 59, 59)),
         new EInvoiceCertificate("CA thử", "5404AAAA", new DateTime(2026, 2, 1, 8, 0, 0), new DateTime(2027, 12, 31, 23, 59, 59))])
    {
        RepPhone = "0912345678", RepIdNo = "001090012345", RepBirthDate = new DateTime(1980, 5, 20),
        DelegationRole = role, Delegations = rows.Length == 0 ? [Row()] : rows,
    };

    [Fact]
    public void Valid_delegation_needs_no_invoice_forms_or_types()
    {
        // Tờ khai ủy nhiệm không khai mục 1–4 (XML mục I.2 không có HTHDon / LHDSDung).
        Assert.Empty(EInvoiceRegistrationRules.Validate(Doc()));
        Assert.Empty(EInvoiceRegistrationRules.Validate(Doc("receiver")));
    }

    [Fact]
    public void Delegation_must_be_change_and_tt91()
    {
        Assert.Contains(EInvoiceRegistrationRules.Validate(Doc(kind: "new")), e => e.Contains("thay đổi thông tin"));
        var old = Doc() with { RegDate = new DateTime(2026, 6, 20) };
        Assert.Contains(EInvoiceRegistrationRules.Validate(old), e => e.Contains("01/7/2026"));
        Assert.Contains(EInvoiceRegistrationRules.Validate(Doc("x")), e => e.Contains("Vai trò"));
    }

    [Fact]
    public void Rows_required_and_checked()
    {
        Assert.Contains(EInvoiceRegistrationRules.Validate(Doc() with { Delegations = [] }), e => e.Contains("ít nhất một dòng"));
        var errs = EInvoiceRegistrationRules.Validate(Doc("delegator", "change",
            new EInvoiceDelegation("", "0", "C26TA", "123", "", "", new DateTime(2026, 8, 1), null, "")));
        Assert.Contains(errs, e => e.Contains("tên loại hoá đơn"));
        Assert.Contains(errs, e => e.Contains("ký hiệu mẫu"));
        Assert.Contains(errs, e => e.Contains("6 ký tự"));
        Assert.Contains(errs, e => e.Contains("bên nhận ủy nhiệm chưa có hoặc không đúng dạng"));
        Assert.Contains(errs, e => e.Contains("chưa nhập tên bên nhận ủy nhiệm"));
        Assert.Contains(errs, e => e.Contains("mục đích"));
        Assert.Contains(errs, e => e.Contains("thời hạn"));
        Assert.Contains(errs, e => e.Contains("phương thức thanh toán"));
    }

    [Fact]
    public void Receiver_row_names_delegator_and_rejects_self_dup_and_reverse_term()
    {
        var errs = EInvoiceRegistrationRules.Validate(Doc("receiver", "change", Row(tax: "0101112224")));
        Assert.Contains(errs, e => e.Contains("bên ủy nhiệm không được là chính đơn vị"));
        Assert.Contains(EInvoiceRegistrationRules.Validate(Doc("delegator", "change", Row(), Row())), e => e.Contains("trùng dòng"));
        Assert.Contains(EInvoiceRegistrationRules.Validate(Doc("delegator", "change", Row(to: new DateTime(2026, 7, 1)))), e => e.Contains("đến ngày trước"));
        // Số định danh cá nhân 12 số (bên ủy nhiệm là cá nhân / hộ kinh doanh — điểm b.2, c khoản 3 Điều 9) và chữ X / F hợp lệ.
        Assert.Empty(EInvoiceRegistrationRules.Validate(Doc("receiver", "change", Row(tax: "001090012399", serial: "K26XAB", template: "7"))));
    }

    [Fact]
    public void Xml_follows_qd1233_section_i2()
    {
        var x = EInvoiceRegistrationRules.BuildXml(Doc("receiver"));
        var tt = x.Root!.Element("DLTKhai")!.Element("TTChung")!;
        Assert.Equal(["PBan", "MSo", "Ten", "LDKUNhiem", "TNNT", "MST", "CQTQLy", "MCQTQLy", "TNDDPLuat", "DTDDPLuat", "CCCDan", "MQTNDDPLuat",
            "QTDDPLuat", "NSDDPLuat", "DCLHe", "DCTDTu", "DDanh", "NLap"], tt.Elements().Select(e => e.Name.LocalName));
        Assert.Equal("2", tt.Element("LDKUNhiem")!.Value);
        Assert.Equal("2.1.1", tt.Element("PBan")!.Value);
        Assert.Null(tt.Element("HThuc"));
        var nd = x.Root!.Element("DLTKhai")!.Element("NDTKhai")!;
        Assert.Equal(["DSCTSSDung", "DSDKUNhiem"], nd.Elements().Select(e => e.Name.LocalName));
        Assert.Equal(2, nd.Element("DSCTSSDung")!.Elements("CTS").Count());
        var r = nd.Element("DSDKUNhiem")!.Element("DKUNhiem")!;
        Assert.Equal(["STT", "TLHDon", "KHMSHDon", "KHHDon", "MST", "TTChuc", "MDich", "TNgay", "DNgay", "PThuc"], r.Elements().Select(e => e.Name.LocalName));
        Assert.Equal("C26TAA", r.Element("KHHDon")!.Value);
        Assert.Equal("2026-08-01", r.Element("TNgay")!.Value);
        Assert.Equal("2027-07-31", r.Element("DNgay")!.Value);
        Assert.Equal("1", EInvoiceRegistrationRules.BuildXml(Doc()).Root!.Descendants("LDKUNhiem").Single().Value);
    }

    [Fact]
    public void Normal_registration_unchanged()
    {
        var d = Doc() with { DelegationRole = null, Delegations = null, WithCode = true, InvoiceTypes = ["vat"] };
        Assert.Empty(EInvoiceRegistrationRules.Validate(d));
        var x = EInvoiceRules.ToText(EInvoiceRegistrationRules.BuildXml(d));
        Assert.DoesNotContain("LDKUNhiem", x);
        Assert.DoesNotContain("DSDKUNhiem", x);
        Assert.Contains("<HThuc>2</HThuc>", x);
    }
}
