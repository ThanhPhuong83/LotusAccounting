using System.Xml.Linq;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Bảng tổng hợp dữ liệu hoá đơn điện tử 01/TH-HĐĐT (177): kỳ, hạn gửi, dòng từ XML hoá đơn, kiểm tra, XML BTHDLieu (QĐ 1233/QĐ-CT Phần II mục IV.1).</summary>
public class EInvoiceSummaryTests
{
    private static string InvoiceXml(string currency = "VND", decimal rate = 1, EInvoiceRelation? rel = null) => EInvoiceRules.ToText(EInvoiceRules.BuildXml(new EInvoiceDoc(
        "1", "K26TVT", 12, new DateTime(2026, 11, 5), currency, rate, "TM/CK",
        new EInvoiceParty("Cong ty Vien Thong", "0101112222", "1 Duong A", null, null, null),
        new EInvoiceParty("Nguyen Van Mua", "0300000001", "2 Duong Mua", null, null, null),
        [
            new EInvoiceLine(1, "CUOC", "Cước viễn thông tháng 10", "Tháng", 1, 200_000, 200_000, 0, 0, 10, 20_000),
            new EInvoiceLine(2, "TB", "Thiết bị đầu cuối", "Cái", 2, 50_000, 100_000, 0, 0, 8, 8_000),
            new EInvoiceLine(3, "CK", "Chiết khấu", null, 1, 10_000, 10_000, 0, 0, 10, 1_000, 3),
        ], null, rel)));

    private static SummaryDoc Doc(IReadOnlyList<SummaryRow> rows, bool first = true, string? listNo = null) => new("T", 2026, 11, first, first ? null : 1, 3, "VND", 9,
        new DateTime(2026, 12, 2), "Ha Noi", "Cong ty Vien Thong", "0101112222", "1 Duong A", listNo, listNo is null ? null : new DateTime(2026, 11, 20), rows);

    [Theory]
    [InlineData("T", 2026, 11, "11/2026", "2026-11-01", "2026-11-30")]
    [InlineData("T", 2026, 5, "05/2026", "2026-05-01", "2026-05-31")]
    [InlineData("Q", 2026, 3, "3/2026", "2026-07-01", "2026-09-30")]
    public void Period_text_and_range(string type, int y, int no, string text, string from, string to)
    {
        Assert.Equal(text, SummaryRules.PeriodText(type, y, no));
        var (f, t) = SummaryRules.Range(type, y, no);
        Assert.Equal(DateTime.Parse(from), f);
        Assert.Equal(DateTime.Parse(to), t);
    }

    [Fact]
    public void Due_follows_vat_return_deadline_and_working_days()
    {
        Assert.Equal(new DateTime(2026, 12, 21), SummaryRules.Due("T", 2026, 11));          // 20/12/2026 là Chủ nhật → thứ Hai
        Assert.Equal(new DateTime(2026, 10, 20), SummaryRules.Due("T", 2026, 9));
        Assert.Equal(new DateTime(2026, 11, 2), SummaryRules.Due("Q", 2026, 3));            // 31/10/2026 thứ Bảy → 02/11
        Assert.Equal(new DateTime(2027, 2, 1), SummaryRules.Due("Q", 2026, 4));             // 31/01/2027 Chủ nhật
        Assert.Equal(new DateTime(2026, 10, 21), SummaryRules.Due("T", 2026, 9, [new DateTime(2026, 10, 20)]));
    }

    [Fact]
    public void Rows_from_invoice_xml_one_per_line_with_vat_and_buyer()
    {
        var rows = SummaryRules.FromInvoice(InvoiceXml(), 5, 0, "1", "K26TVT", 12, new DateTime(2026, 11, 5), "KH01", null);
        Assert.Equal(3, rows.Count);
        Assert.Equal([5, 6, 7], rows.Select(r => r.No));
        Assert.All(rows, r => Assert.Equal("Nguyen Van Mua", r.BuyerName));
        Assert.All(rows, r => Assert.Equal("0300000001", r.BuyerTaxCode));
        Assert.All(rows, r => Assert.Equal("KH01", r.CustomerCode));
        Assert.Equal(("10%", 200_000m, 20_000m, 220_000m), (rows[0].VatRate, rows[0].Net, rows[0].Vat, rows[0].Total));
        Assert.Equal(("8%", 100_000m, 8_000m, 2m), (rows[1].VatRate, rows[1].Net, rows[1].Vat, rows[1].Quantity!.Value));
        Assert.Equal(-10_000m, rows[2].Net);                                                   // chiết khấu thương mại mang dấu trừ như trên hoá đơn
        Assert.Equal(-1_000m, rows[2].Vat);
        Assert.Null(rows[0].ExchangeRate);
        Assert.Null(rows[0].RelSerial);
    }

    [Fact]
    public void Replacement_rows_carry_related_invoice()
    {
        var rel = new SummaryRelated("1", "K26TVT", 7, new DateTime(2026, 10, 30), 13);
        var rows = SummaryRules.FromInvoice(InvoiceXml(), 1, SummaryRules.StatusOf("replace"), "1", "K26TVT", 12, new DateTime(2026, 11, 5), null, rel);
        Assert.All(rows, r => Assert.Equal(3, r.Status));
        Assert.Equal((5, "1", "K26TVT", 7, 13), (rows[0].RelLegalType!.Value, rows[0].RelTemplate, rows[0].RelSerial, rows[0].RelInvoiceNo!.Value, rows[0].ReasonCode!.Value));
        Assert.Equal(2, SummaryRules.StatusOf("adjust"));
        Assert.Equal(0, SummaryRules.StatusOf("original"));
    }

    [Fact]
    public void Foreign_currency_rows_take_exchange_rate()
    {
        var xml = InvoiceXml("USD", 25_400);
        Assert.Equal("USD", SummaryRules.CurrencyOf(xml));
        var rows = SummaryRules.FromInvoice(xml, 1, 0, "1", "K26TVT", 12, new DateTime(2026, 11, 5), null, null);
        Assert.All(rows, r => Assert.Equal(25_400m, r.ExchangeRate));
    }

    [Fact]
    public void Validate_checks_place_period_list_and_related()
    {
        var rows = SummaryRules.FromInvoice(InvoiceXml(), 1, 0, "1", "K26TVT", 12, new DateTime(2026, 11, 5), null, null);
        Assert.Empty(SummaryRules.Validate(Doc(rows)));
        Assert.Contains(SummaryRules.Validate(Doc(rows) with { Place = null }), e => e.Contains("địa danh"));
        Assert.Contains(SummaryRules.Validate(Doc([])), e => e.Contains("không có hoá đơn"));
        Assert.Contains(SummaryRules.Validate(Doc(rows) with { Date = new DateTime(2026, 10, 31) }), e => e.Contains("từ ngày đầu kỳ"));
        Assert.Contains(SummaryRules.Validate(Doc([rows[0] with { IssueDate = new DateTime(2026, 12, 1) }])), e => e.Contains("ngoài kỳ"));
        Assert.Contains(SummaryRules.Validate(Doc([rows[0] with { Status = 3 }])), e => e.Contains("thiếu thông tin hoá đơn bị thay thế"));
        var two = rows.Concat([rows[0] with { InvoiceNo = 13, Status = 3 }]).ToList();
        Assert.Contains(SummaryRules.Validate(Doc(two, listNo: "BK01")), e => e.Contains("chỉ gồm một hoá đơn"));
        Assert.Empty(SummaryRules.Validate(Doc(rows.Select(r => r with { Status = 3 }).ToList(), listNo: "BK01")));
    }

    private static string[] Names(XElement e) => e.Elements().Select(x => x.Name.LocalName).ToArray();

    [Fact]
    public void Xml_follows_qd1233_order()
    {
        var rows = SummaryRules.FromInvoice(InvoiceXml(), 1, 0, "1", "K26TVT", 12, new DateTime(2026, 11, 5), "KH01", null);
        var x = SummaryRules.BuildXml(Doc(rows)).Root!;
        Assert.Equal("BTHDLieu", x.Name.LocalName);
        Assert.Equal(["DLBTHop", "DSCKS"], Names(x));
        var tt = x.Element("DLBTHop")!.Element("TTChung")!;
        Assert.Equal(["PBan", "MSo", "Ten", "SBTHDLieu", "DDanh", "LKDLieu", "KDLieu", "LDau", "NLap", "TNNT", "MST", "DChi", "DVTTe", "HDDIn", "LHHoa"], Names(tt));
        Assert.Equal(("2.1.1", "01/TH-HĐĐT", "3", "T", "11/2026", "1", "0", "9"),
            (tt.Element("PBan")!.Value, tt.Element("MSo")!.Value, tt.Element("SBTHDLieu")!.Value, tt.Element("LKDLieu")!.Value, tt.Element("KDLieu")!.Value,
             tt.Element("LDau")!.Value, tt.Element("HDDIn")!.Value, tt.Element("LHHoa")!.Value));
        var d = x.Descendants("DLieu").ToList();
        Assert.Equal(3, d.Count);
        Assert.Equal(["STT", "KHMSHDon", "KHHDon", "SHDon", "NLap", "TNMua", "MSTNMua", "DChi", "MKHang", "MHHDVu", "THHDVu", "DVTinh", "SLuong", "TTCThue",
            "TSuat", "TgTThue", "TgTTToan", "TThai"], Names(d[0]));
        Assert.Equal(("200000", "20000", "220000", "0", "12"), (d[0].Element("TTCThue")!.Value, d[0].Element("TgTThue")!.Value, d[0].Element("TgTTToan")!.Value,
            d[0].Element("TThai")!.Value, d[0].Element("SHDon")!.Value));
        Assert.Equal("-10000", d[2].Element("TTCThue")!.Value);
    }

    [Fact]
    public void Xml_supplement_related_and_list()
    {
        var rel = new SummaryRelated("1", "K26TVT", 7, new DateTime(2026, 10, 30), 13);
        var rows = SummaryRules.FromInvoice(InvoiceXml(), 1, 3, "1", "K26TVT", 12, new DateTime(2026, 11, 5), null, rel);
        var x = SummaryRules.BuildXml(Doc(rows, first: false)).Root!;
        var tt = x.Descendants("TTChung").Single();
        Assert.Equal(("0", "1"), (tt.Element("LDau")!.Value, tt.Element("BSLThu")!.Value));
        Assert.Equal(["LDau", "BSLThu", "NLap"], Names(tt).SkipWhile(n => n != "LDau").Take(3));
        var d = x.Descendants("DLieu").First();
        Assert.Equal(["TThai", "LHDCLQuan", "KHMSHDCLQuan", "KHHDCLQuan", "SHDCLQuan", "LDDCTThe"], Names(d).SkipWhile(n => n != "TThai"));
        Assert.Equal(("3", "5", "00000007", "13"), (d.Element("TThai")!.Value, d.Element("LHDCLQuan")!.Value, d.Element("SHDCLQuan")!.Value, d.Element("LDDCTThe")!.Value));

        var listed = SummaryRules.FromInvoice(InvoiceXml(), 1, 3, "1", "K26TVT", 12, new DateTime(2026, 11, 5), null, null);
        var lx = SummaryRules.BuildXml(Doc(listed, listNo: "BK01")).Root!;
        var ltt = lx.Descendants("TTChung").Single();
        Assert.Equal(["SBKCLQuan", "NBKCLQuan"], Names(ltt).TakeLast(2));
        Assert.Equal("2026-11-20", ltt.Element("NBKCLQuan")!.Value);
        Assert.Null(lx.Descendants("LHDCLQuan").FirstOrDefault());
        Assert.Contains("Bảng kê 01/BK-ĐCTT số BK01", SummaryRules.RelatedText(Doc(listed, listNo: "BK01"), listed[0]));
    }

    [Fact]
    public void Xml_foreign_currency_has_rate_per_row()
    {
        var rows = SummaryRules.FromInvoice(InvoiceXml("USD", 25_400), 1, 0, "1", "K26TVT", 12, new DateTime(2026, 11, 5), null, null);
        var x = SummaryRules.BuildXml(Doc(rows) with { Currency = "USD" }).Root!;
        Assert.All(x.Descendants("DLieu"), d => Assert.Equal("25400", d.Element("TGia")!.Value));
    }
}
