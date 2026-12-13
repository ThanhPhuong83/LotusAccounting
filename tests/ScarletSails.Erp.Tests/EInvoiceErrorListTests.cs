using System.Xml.Linq;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Bảng kê 01/BK-ĐCTT (174): dòng trước / sau / chênh lệch, ghi chú, kiểm tra; XML hoá đơn xử lý TCHDon 3 / 4.</summary>
public class EInvoiceErrorListTests
{
    private static EInvoiceDoc Doc(DateTime date, params EInvoiceLine[] lines) => new(
        "1", "C26TAA", null, date, "VND", 1, "TM/CK",
        new EInvoiceParty("Công ty A", "0100109106", "Hà Nội", null, null, null),
        new EInvoiceParty("Công ty B", "0312345678", "TP HCM", null, null, null),
        lines.Length > 0 ? lines :
        [
            new(1, "A", "Hàng A", "Cái", 2, 100_000, 200_000, 0, 0, 8, 16_000),
            new(2, "B", "Hàng B", "Cái", 3, 33_333, 99_999, 0, 0, 8, 8_000),
        ], null);

    private static EInvoiceListRelation Listed(string kind, int reason = 13, string serial = "C26TAA") => new(kind, "BK-01", new DateTime(2026, 8, 31), reason,
        [new("1", serial, 5, new DateTime(2026, 8, 3)), new("1", serial, 9, new DateTime(2026, 8, 20))]);

    [Fact]
    public void Xml_listed_replace_and_adjust_use_tchdon_3_4_and_list_number()
    {
        // QĐ 1233/QĐ-CT: TTHDLQuan — TCHDon 3 thay thế / 4 điều chỉnh nhiều hoá đơn; SBKCLQuan, NBKCLQuan bắt buộc; không có thông tin hoá đơn đơn lẻ.
        var d = Doc(new DateTime(2026, 9, 2)) with { Listed = Listed("replace") };
        Assert.Empty(EInvoiceRules.Validate(d));
        var lq = EInvoiceRules.BuildXml(d).Descendants("TTHDLQuan").Single();
        Assert.Equal(["TCHDon", "LDDCTThe", "GChu", "SBKCLQuan", "NBKCLQuan"], lq.Elements().Select(e => e.Name.LocalName));
        Assert.Equal(("3", "13", "BK-01", "2026-08-31"), (lq.Element("TCHDon")!.Value, lq.Element("LDDCTThe")!.Value, lq.Element("SBKCLQuan")!.Value,
            lq.Element("NBKCLQuan")!.Value));
        Assert.Contains("2 hoá đơn", lq.Element("GChu")!.Value);
        var a = Doc(new DateTime(2026, 9, 2), new EInvoiceLine(1, "A", "Hàng A", "Cái", -1, 100_000, -100_000, 0, 0, 8, -8_000)) with { Listed = Listed("adjust", 5) };
        Assert.Empty(EInvoiceRules.Validate(a));
        Assert.Equal("4", EInvoiceRules.BuildXml(a).Descendants("TCHDon").Single().Value);
    }

    [Fact]
    public void Listed_validation()
    {
        var d = Doc(new DateTime(2026, 8, 10)) with { Listed = Listed("replace") };
        Assert.Contains(EInvoiceRules.Validate(d), e => e.Contains("muộn nhất"));
        var one = Doc(new DateTime(2026, 9, 2)) with { Listed = Listed("replace") with { Invoices = [new("1", "C26TAA", 5, new DateTime(2026, 8, 3))] } };
        Assert.Contains(EInvoiceRules.Validate(one), e => e.Contains("hai hoá đơn"));
        var both = Doc(new DateTime(2026, 9, 2)) with
        {
            Listed = Listed("replace"), Related = new EInvoiceRelation("replace", "1", "C26TAA", 5, new DateTime(2026, 8, 3)),
        };
        Assert.Contains(EInvoiceRules.Validate(both), e => e.Contains("không kèm"));
        // Hoá đơn máy tính tiền (ký tự thứ 4 = M) chỉ thay thế.
        var cash = Doc(new DateTime(2026, 9, 2)) with { Listed = Listed("adjust", 13, "C26MAA") };
        Assert.Contains(EInvoiceRules.Validate(cash), e => e.Contains("chỉ được thay thế"));
    }

    [Fact]
    public void Parse_xml_lines_allocates_vat_rounding_to_match_rate_totals()
    {
        // Thuế từng dòng không có trong XML: tính theo thuế suất, phần lẻ dồn dòng cuối để khớp TThue theo thuế suất. Dòng chiết khấu (TChat 3) mang dấu trừ.
        var d = Doc(new DateTime(2026, 8, 3),
            new EInvoiceLine(1, "A", "Hàng A", "Cái", 1, 10_005, 10_005, 0, 0, 10, 1_001),
            new EInvoiceLine(2, "B", "Hàng B", "Cái", 1, 10_005, 10_005, 0, 0, 10, 1_000),
            new EInvoiceLine(3, "CK", "Chiết khấu", null, 1, 1_000, 1_000, 0, 0, 10, 100, 3));
        var xml = EInvoiceRules.ToText(EInvoiceRules.BuildXml(d));
        var lines = ErrorListRules.ParseXmlLines(xml);
        Assert.Equal(3, lines.Count);
        Assert.Equal(-1_000, lines[2].Net);
        var tthue = XDocument.Parse(xml).Descendants("LTSuat").Single(x => x.Element("TSuat")!.Value == "10%").Element("TThue")!.Value;
        Assert.Equal(decimal.Parse(tthue), lines.Sum(l => l.Vat));
        Assert.Equal(10m, lines[0].VatRate);
        Assert.Null(ErrorListRules.ParseRate("KCT"));
        Assert.Equal(5.26m, ErrorListRules.ParseRate("KHAC:5.26%"));
    }

    private static ListLine L(string? code, string name, decimal qty, decimal price, decimal? rate = 8)
        => new(code, name, "Cái", qty, price, qty * price, rate, rate is decimal r ? qty * price * r / 100 : 0);

    [Fact]
    public void Replace_rows_pair_by_code_then_name_then_order_with_notes()
    {
        var before = new[] { L("A", "Hàng A", 2, 100), L("B", "Hàng B", 1, 200), L("C", "Hàng C", 4, 150, 10) };
        var after = new[] { L("X", "Hàng X", 3, 500), L("B", "Hàng B", 3, 200), L("C", "Hàng C", 5, 250) };
        var id = new ListInvoiceId("1", "C26TAA", 5);
        var rows = ErrorListRules.Rows("replace", 1, id, before, new ListInvoiceId("1", "C26TAA", null), after);
        Assert.Equal([1, 2, 3], rows.Select(r => r.No));
        Assert.Equal("Thay dòng hàng hóa Hàng A bằng dòng hàng hóa Hàng X", rows[0].Note);
        Assert.Equal("Tăng số lượng từ 1 lên 3", rows[1].Note);
        Assert.Equal("Tăng số lượng từ 4 lên 5, tăng đơn giá từ 150 lên 250, thuế suất từ 10% -> 8%", rows[2].Note);
        Assert.Equal(1250 - 600, rows[2].DiffNet);
        // Dòng chiết khấu (âm) không ghép với dòng hàng (dương).
        var r2 = ErrorListRules.Pair([L("A", "Hàng A", 1, 100)], [L("CK2", "Chiết khấu mới", -1, 20)]);
        Assert.Equal(2, r2.Count);
        Assert.Equal(2, ErrorListRules.Pair([L("A", "Hàng A", 1, 100), L("CK", "Chiết khấu", -1, 10)], [L("CK2", "Chiết khấu mới", -1, 20)]).Count(p => p.Before is not null));
        Assert.Equal("Bỏ dòng hàng hóa Hàng A", ErrorListRules.Note(r2[0].Before, r2[0].After));
    }

    [Fact]
    public void Adjust_rows_apply_difference_and_keep_unchanged_lines()
    {
        var before = new[] { L("A", "Hàng A", 2, 100), L("B", "Hàng B", 1, 200) };
        var diff = new[] { L("B", "Hàng B", -1, 200), L("D", "Hàng D", 1, 50) };
        var rows = ErrorListRules.Rows("adjust", 4, new ListInvoiceId("1", "C26TAA", 5), before, new ListInvoiceId("1", "C26TAA", null), diff);
        Assert.Equal(3, rows.Count);
        Assert.Equal(4, rows[0].No);
        Assert.Equal(0, rows[0].DiffNet);          // dòng không điều chỉnh: sau = trước
        Assert.Equal("", rows[0].Note);
        Assert.Equal(-200, rows[1].DiffNet);
        Assert.Equal(0, rows[1].AfterLine!.Quantity);
        Assert.Equal(200, rows[1].AfterLine!.UnitPrice);   // số lượng 0 → giữ đơn giá
        Assert.Equal("Giảm số lượng từ 1 xuống 0", rows[1].Note);
        Assert.Equal("Thêm dòng hàng hóa Hàng D", rows[2].Note);
        Assert.Equal(-200 + 50, rows.Sum(r => r.DiffNet));
        Assert.Equal(rows.Sum(r => r.DiffNet + r.DiffVat), rows.Sum(r => r.DiffTotal));
    }

    [Fact]
    public void Header_validation()
    {
        var today = new DateTime(2026, 9, 5);
        (string, DateTime)[] two = [("C26TAA", new DateTime(2026, 8, 3)), ("C26TAA", new DateTime(2026, 8, 20))];
        Assert.Empty(ErrorListRules.Validate("replace", "BK-01", new DateTime(2026, 9, 1), "Sai thuế suất", 13, two, today));
        var e = ErrorListRules.Validate("x", " ", new DateTime(2026, 9, 6), "ab", 13, [("C26TAA", new DateTime(2026, 8, 3))], today);
        Assert.Contains(e, x => x.Contains("Loại bảng kê"));
        Assert.Contains(e, x => x.Contains("số bảng kê"));
        Assert.Contains(e, x => x.Contains("sau hôm nay"));
        Assert.Contains(e, x => x.Contains("lý do"));
        Assert.Contains(e, x => x.Contains("hai hoá đơn"));
        Assert.Contains(ErrorListRules.Validate("replace", new string('9', 51), today, "Sai thuế suất", 13, two, today), x => x.Contains("50 ký tự"));
        (string, DateTime)[] months = [("C26TAA", new DateTime(2026, 7, 31)), ("C26TAA", new DateTime(2026, 8, 1))];
        Assert.Contains(ErrorListRules.Validate("adjust", "BK", today, "Sai thuế suất", 13, months, today), x => x.Contains("cùng một tháng"));
        Assert.Contains(ErrorListRules.Validate("adjust", "BK", new DateTime(2026, 8, 10), "Sai thuế suất", 13, two, today), x => x.Contains("muộn nhất"));
        Assert.Contains(ErrorListRules.Validate("replace", "BK", today, "Sai thuế suất", 5, two, today), x => x.Contains("điều chỉnh"));
    }
}
