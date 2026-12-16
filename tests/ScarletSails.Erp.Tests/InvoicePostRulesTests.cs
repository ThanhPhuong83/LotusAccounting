using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Agent Kiểm tra, hạch toán hoá đơn mua (253): chữ ký số, kiểm hoá đơn, điều kiện tự ghi sổ.</summary>
public class InvoicePostRulesTests
{
    private const string Tax = "0109999999";

    private static string Signed(string subject, string? subjectNode = null, bool tamper = false, string uri = "#data")
    {
        using var rsa = RSA.Create(2048);
        using var cert = new CertificateRequest(subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1).CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(1));
        var doc = new XmlDocument { PreserveWhitespace = true };
        doc.LoadXml("<HDon><DLHDon Id=\"data\"><TTChung><SHDon>5</SHDon></TTChung></DLHDon><TTKhac Id=\"other\">x</TTKhac><DSCKS><NBan/></DSCKS></HDon>");
        var sx = new SignedXml(doc) { SigningKey = rsa };
        sx.AddReference(new Reference(uri));
        sx.KeyInfo.AddClause(new KeyInfoX509Data(cert));
        sx.ComputeSignature();
        doc.SelectSingleNode(subjectNode ?? "//NBan")!.AppendChild(doc.ImportNode(sx.GetXml(), true));
        return tamper ? doc.OuterXml.Replace("<SHDon>5</SHDon>", "<SHDon>6</SHDon>") : doc.OuterXml;
    }

    [Fact]
    public void Signature_states()
    {
        Assert.Equal("valid", InvoiceSignature.Check(Signed($"CN=Cong ty A, OID.0.9.2342.19200300.100.1.1=MST:{Tax}"), Tax).State);
        Assert.Equal("other", InvoiceSignature.Check(Signed("CN=Cong ty B, OID.0.9.2342.19200300.100.1.1=MST:0301234567"), Tax).State);
        Assert.Equal("invalid", InvoiceSignature.Check(Signed($"CN=A, OID.0.9.2342.19200300.100.1.1=MST:{Tax}", tamper: true), Tax).State);
        Assert.Equal("none", InvoiceSignature.Check("<HDon><DLHDon Id=\"data\"/></HDon>", Tax).State);
        // Chữ ký đúng nhưng ký phần khác của tệp, không trùm lên nội dung hoá đơn.
        Assert.Equal("none", InvoiceSignature.Check(Signed($"CN=A, OID.0.9.2342.19200300.100.1.1=MST:{Tax}", uri: "#other"), Tax).State);
    }

    [Theory]
    [InlineData("UID=MST:0109999999, CN=A", true)]
    [InlineData("UID=MST:0109999999-001", false)]
    [InlineData("UID=MST:01099999990", false)]
    [InlineData("CN=A", false)]
    public void Subject_tax_is_whole_code(string subject, bool expected) => Assert.Equal(expected, InvoiceSignature.SubjectHasTax(subject, Tax));

    [Theory]
    [InlineData("Tiền điện tháng 3/2026", "Tiền điện tháng 4 năm 2026", true)]
    [InlineData("Cước internet kỳ 01-31/03", "Cước Internet kỳ 01-30/04", true)]
    [InlineData("Tiền điện tháng 3", "Tiền nước tháng 3", false)]
    public void Service_key_ignores_period(string a, string b, bool same) => Assert.Equal(same, InvoicePostRules.ServiceKey(a) == InvoicePostRules.ServiceKey(b));

    [Theory]
    [InlineData("C26TAA", true)]
    [InlineData("1C26TAA", true)]
    [InlineData("K26TAA", false)]
    public void Series_with_authority_code(string series, bool expected) => Assert.Equal(expected, InvoicePostRules.NeedsAuthorityCode(series));

    [Theory]
    [InlineData("<TTChung><TTHDLQuan><TCHDon>1</TCHDon></TTHDLQuan></TTChung>", true)]
    [InlineData("<TTChung><TTHDLQuan /></TTChung>", false)]
    [InlineData("<TTChung><TTHDLQuan/></TTChung>", false)]
    [InlineData("<TTChung></TTChung>", false)]
    public void Correction_invoice(string xml, bool expected) => Assert.Equal(expected, InvoicePostRules.IsCorrection(xml));

    private static EInvoiceReader.Invoice Inv(DateTime? date = null, string? buyer = "0101112223", decimal qty = 1, decimal? rate = 10, decimal vat = 10, string? code = "00A")
        => new("1", "C26TAA", "5", date ?? new DateTime(2026, 3, 5), "VND", 1, null, "A", Tax, null, "B", buyer, [new(1, "X", "Hàng", "Cái", qty, 100, 0, 100, rate, "10%")], 100, vat, 110, code, []);

    private static InvoicePostRules.Checks Check(EInvoiceReader.Invoice i, string sign = "valid", string? risk = null, bool locked = false)
        => InvoicePostRules.Check(i, "<x/>", new(sign, "chữ ký"), "0101112223", risk, locked, new DateTime(2026, 3, 10));

    [Fact]
    public void Blocks_and_warnings()
    {
        var ok = Check(Inv());
        Assert.Empty(ok.Blocks);
        Assert.Empty(ok.Warnings);
        Assert.Single(Check(Inv(), "invalid").Blocks);
        Assert.Single(Check(Inv(), "none").Warnings);
        Assert.Single(Check(Inv(), risk: "Rủi ro").Blocks);
        Assert.Single(Check(Inv(), locked: true).Blocks);
        Assert.Single(Check(Inv(buyer: "0305550001")).Blocks);
        Assert.Single(Check(Inv(qty: -1)).Blocks);
        Assert.Single(Check(Inv(rate: 7)).Blocks);
        Assert.Single(Check(Inv(new DateTime(2026, 4, 1))).Blocks);
        Assert.Equal(2, Check(Inv(vat: 8)).Warnings.Count);       // 100 + 8 ≠ 110; dòng 10% ra 10 ≠ 8
        Assert.Single(Check(Inv(code: null)).Warnings);
    }

    [Fact]
    public void Auto_posting_needs_every_condition()
    {
        var c = new InvoicePostRules.Config { MaxAmount = 1000, MinHistory = 3 };
        Assert.Null(InvoicePostRules.WhyNotAuto(c, 1000, 0, false, 3, true, true, true));
        Assert.NotNull(InvoicePostRules.WhyNotAuto(c, 1001, 0, false, 3, true, true, true));
        Assert.NotNull(InvoicePostRules.WhyNotAuto(c, 1000, 1, false, 3, true, true, true));
        Assert.NotNull(InvoicePostRules.WhyNotAuto(c, 1000, 0, true, 3, true, true, true));
        Assert.NotNull(InvoicePostRules.WhyNotAuto(c, 1000, 0, false, 2, true, true, true));
        Assert.NotNull(InvoicePostRules.WhyNotAuto(c, 1000, 0, false, 3, true, false, true));
        Assert.NotNull(InvoicePostRules.WhyNotAuto(c, 1000, 0, false, 3, true, true, false));
        Assert.Null(InvoicePostRules.WhyNotAuto(c, 1000, 0, false, 3, false, false, true));                                  // chỉ dịch vụ: không cần đơn mua
        Assert.Null(InvoicePostRules.WhyNotAuto(new() { MaxAmount = 1000, RequireOrder = false }, 1000, 0, false, 3, true, false, true));
    }

    private static EInvoiceReader.Invoice One(decimal qty, decimal price, decimal amount, decimal rate, decimal vat, string unit = "Cái")
        => Inv() with { Lines = [new(1, "A", "A", unit, qty, price, 0, amount, rate, $"{rate}%")], TotalNet = amount, TotalVat = vat, TotalPayment = amount + vat };

    [Fact]
    public void Line_tax_is_compared_with_the_invoice_tax()
    {
        var odd = One(2, 2_300_000, 4_600_000, 10, 368_000);
        Assert.Contains("460.000", Assert.Single(Check(odd).Warnings));
        Assert.Equal(5_060_000, InvoicePostRules.BookedTotal(odd));
        Assert.Empty(Check(One(2, 2_300_000, 4_600_000, 10, 460_000)).Warnings);
        Assert.Empty(Check(One(3, 3_333, 9_999, 8, 799)).Warnings);                       // người bán làm tròn lệch 1 đồng
        Assert.Equal(1_100_000, InvoicePostRules.BookedTotal(One(3, 333_333.3m, 1_000_000, 10, 100_000)));   // đơn giá tính lại theo thành tiền
    }

    [Theory]
    [InlineData("cái", null, 1)]
    [InlineData("Cai", null, 1)]
    [InlineData(null, null, 1)]
    [InlineData("thùng", "Thùng", 24)]
    [InlineData("Kiện", "Kiện", null)]
    public void Units(string? onInvoice, string? unit, int? factor)
        => Assert.Equal((unit, (decimal?)factor), InvoicePostRules.UnitOf(onInvoice, "Cái", new Dictionary<string, decimal> { ["Thùng"] = 24 }));
}
