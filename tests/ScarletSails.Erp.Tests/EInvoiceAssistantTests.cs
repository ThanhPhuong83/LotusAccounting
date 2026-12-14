using System.Text.Json;
using System.Xml.Linq;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Features;

namespace ScarletSails.Erp.Tests;

public class EInvoiceAssistantTests
{
    private static EInvoiceDoc Doc(string serial = "C26TAA", string? buyerTax = "0312345678", params EInvoiceLine[] lines) => new(
        "1", serial, null, new DateTime(2026, 3, 15), "VND", 1, "TM/CK",
        new EInvoiceParty("Công ty A", "0100109106", "Hà Nội", null, null, null),
        new EInvoiceParty("Công ty B", buyerTax, buyerTax is null ? null : "TP HCM", null, null, "Anh C"),
        lines.Length > 0 ? lines :
        [
            new(1, "BAN01", "Bàn làm việc", "Cái", 2, 3_000_000, 6_000_000, 10, 600_000, 10, 540_000),
            new(2, "DV01", "Lắp đặt", "Lần", 1, 500_000, 500_000, 0, 0, 8, 40_000),
            new(3, "SACH", "Sách", "Cuốn", 1, 100_000, 100_000, 0, 0, null, 0),
        ], null);

    [Fact]
    public void Adjustment_down_allows_negative_lines_and_links_original()
    {
        var rel = new EInvoiceRelation("adjust", "1", "C26TAA", 12, new DateTime(2026, 3, 1), "Điều chỉnh giảm");
        var d = Doc(lines: [new(1, "BAN01", "Bàn làm việc", "Cái", -1, 3_000_000, -3_000_000, 0, 0, 10, -300_000)]) with { Related = rel };
        Assert.Empty(EInvoiceRules.Validate(d));
        Assert.Equal(-3_300_000m, d.TotalPayment);
        var tt = EInvoiceRules.BuildXml(d).Root!.Element("DLHDon")!.Element("TTChung")!;
        var lq = tt.Element("TTHDLQuan")!;
        Assert.Equal(("2", "C26TAA", "00000012", "2026-03-01"),
            (lq.Element("TCHDon")!.Value, lq.Element("KHHDCLQuan")!.Value, lq.Element("SHDCLQuan")!.Value, lq.Element("NLHDCLQuan")!.Value));
        // Không có quan hệ thì dòng âm bị chặn; điều chỉnh hai chiều bị chặn; ngày lập trước hoá đơn gốc bị chặn.
        Assert.NotEmpty(EInvoiceRules.Validate(d with { Related = null }));
        var mixed = d with { Lines = [.. d.Lines, new(2, "DV01", "Lắp đặt", "Lần", 1, 500_000, 500_000, 0, 0, 8, 40_000)] };
        Assert.Contains(EInvoiceRules.Validate(mixed), e => e.Contains("cùng một chiều"));
        Assert.Contains(EInvoiceRules.Validate(d with { IssueDate = new DateTime(2026, 2, 28) }), e => e.Contains("Ngày lập"));
    }

    [Fact]
    public void Replacement_xml_marks_tchdon_1()
    {
        var d = Doc() with { Related = new EInvoiceRelation("replace", "1", "C26TAA", 3, new DateTime(2026, 3, 10)) };
        Assert.Empty(EInvoiceRules.Validate(d));
        Assert.Equal("1", EInvoiceRules.BuildXml(d).Descendants("TCHDon").Single().Value);
        Assert.Empty(EInvoiceRules.BuildXml(Doc()).Descendants("TTHDLQuan"));
    }

    [Fact]
    public void Xml_211_header_related_type_and_reason()
    {
        // QĐ 1233/QĐ-CT: PBan 2.1.1; HDCTTChinh (mẫu 1) / HDDCKPTQuan (mẫu 2) bắt buộc; LHDCLQuan theo NĐ (Phụ lục VI); LDDCTThe (Phụ lục XVII).
        var tt = EInvoiceRules.BuildXml(Doc()).Root!.Element("DLHDon")!.Element("TTChung")!;
        Assert.Equal("2.1.1", tt.Element("PBan")!.Value);
        Assert.Equal("0", tt.Element("HDCTTChinh")!.Value);
        Assert.Equal("NLap", ((XElement)tt.Element("HDCTTChinh")!.PreviousNode!).Name.LocalName);
        var d2 = Doc(lines: [new(1, "SACH", "Sách", "Cuốn", 1, 100_000, 100_000, 0, 0, null, 0)]) with { TemplateCode = "2" };
        Assert.Equal("0", EInvoiceRules.BuildXml(d2).Descendants("HDDCKPTQuan").Single().Value);
        Assert.Empty(EInvoiceRules.BuildXml(d2).Descendants("HDCTTChinh"));

        XElement Lq(EInvoiceRelation r) => EInvoiceRules.BuildXml(Doc() with { IssueDate = new DateTime(2026, 8, 20), Serial = "C26TAA", Related = r })
            .Descendants("TTHDLQuan").Single();
        var before = Lq(new EInvoiceRelation("replace", "1", "C26TAA", 3, new DateTime(2026, 6, 30)));
        Assert.Equal(("1", "13"), (before.Element("LHDCLQuan")!.Value, before.Element("LDDCTThe")!.Value));
        var after = Lq(new EInvoiceRelation("adjust", "1", "C26TAA", 3, new DateTime(2026, 7, 1), Reason: 5));
        Assert.Equal(("5", "5"), (after.Element("LHDCLQuan")!.Value, after.Element("LDDCTThe")!.Value));
        Assert.Equal("NLHDCLQuan", ((XElement)after.Element("LDDCTThe")!.PreviousNode!).Name.LocalName);
    }

    [Fact]
    public void Adjust_reason_rules()
    {
        Assert.Equal(14, EInvoiceAdjustReasons.All.Count);
        Assert.Equal(13, EInvoiceAdjustReasons.Default("replace", "C26TAA"));
        Assert.Equal(14, EInvoiceAdjustReasons.Default("replace", "C26MAA"));
        Assert.Equal(5, EInvoiceAdjustReasons.Default("adjust", "C26TAA", isReturn: true));
        Assert.Equal(13, EInvoiceAdjustReasons.Default("adjust", "C26TAA"));
        Assert.Null(EInvoiceAdjustReasons.Error("adjust", 4, "C26TAA"));
        Assert.Null(EInvoiceAdjustReasons.Error("replace", 6, "C26TAA"));
        Assert.Contains("thay thế", EInvoiceAdjustReasons.Error("adjust", 6, "C26TAA"));
        Assert.Contains("điều chỉnh", EInvoiceAdjustReasons.Error("replace", 5, "C26TAA"));
        Assert.Contains("máy tính tiền", EInvoiceAdjustReasons.Error("replace", 14, "C26TAA"));
        Assert.Contains("lý do 14", EInvoiceAdjustReasons.Error("replace", 13, "C26MAA"));
        Assert.Contains("chỉ được thay thế", EInvoiceAdjustReasons.Error("adjust", 13, "C26MAA"));
        Assert.Null(EInvoiceAdjustReasons.Error("adjust", 5, "C26MAA"));      // trả lại hàng của hoá đơn máy tính tiền: điều chỉnh
        Assert.Contains("không có trong danh mục", EInvoiceAdjustReasons.Error("adjust", 15, "C26TAA"));
        var d = Doc() with { Related = new EInvoiceRelation("replace", "1", "C26TAA", 3, new DateTime(2026, 3, 10), Reason: 5) };
        Assert.Contains(EInvoiceRules.Validate(d), e => e.Contains("dùng cho hoá đơn điều chỉnh"));
    }

    [Fact]
    public void Valid_invoice_builds_xml_with_totals_by_rate_and_words()
    {
        var d = Doc();
        Assert.Empty(EInvoiceRules.Validate(d));
        Assert.Equal(6_000_000m, d.TotalNet);
        Assert.Equal(6_580_000m, d.TotalPayment);
        var x = EInvoiceRules.BuildXml(d with { InvoiceNo = 7 });
        var tt = x.Root!.Element("DLHDon")!.Element("TTChung")!;
        Assert.Equal("C26TAA", tt.Element("KHHDon")!.Value);
        Assert.Equal("7", tt.Element("SHDon")!.Value);
        Assert.Equal("2026-03-15", tt.Element("NLap")!.Value);
        var toan = x.Root.Element("DLHDon")!.Element("NDHDon")!.Element("TToan")!;
        var rates = toan.Element("THTTLTSuat")!.Elements("LTSuat").Select(e => (e.Element("TSuat")!.Value, e.Element("ThTien")!.Value, e.Element("TThue")!.Value)).ToList();
        Assert.Equal([("KCT", "100000", "0"), ("8%", "500000", "40000"), ("10%", "5400000", "540000")], rates);
        Assert.Equal("6580000", toan.Element("TgTTTBSo")!.Value);
        Assert.Equal("Sáu triệu năm trăm tám mươi nghìn đồng chẵn.", toan.Element("TgTTTBChu")!.Value);
        Assert.Equal(64, EInvoiceRules.Sha256(EInvoiceRules.ToText(x)).Length);
    }

    [Fact]
    public void Validation_collects_all_errors()
    {
        var bad = Doc(serial: "X26TAA", buyerTax: "12345") with { Seller = new("", null, null, null, null, null) };
        var errs = EInvoiceRules.Validate(bad);
        Assert.Contains(errs, e => e.Contains("Ký hiệu hoá đơn"));
        Assert.Contains(errs, e => e.Contains("tên đơn vị bán"));
        Assert.Contains(errs, e => e.Contains("mã số thuế đơn vị bán"));
        Assert.Contains(errs, e => e.Contains("Mã số thuế người mua"));
        Assert.Contains(EInvoiceRules.Validate(Doc(serial: "C25TAA")), e => e.Contains("không khớp năm"));
        Assert.Contains(EInvoiceRules.Validate(Doc(lines: new EInvoiceLine(1, null, "x", null, 1, 10, 10, 0, 20, 10, 0))), e => e.Contains("thành tiền âm"));
        Assert.Empty(EInvoiceRules.Validate(Doc(buyerTax: null)));   // khách lẻ không mã số thuế
    }

    [Theory]
    [InlineData(0, "Không")]
    [InlineData(15, "Mười lăm")]
    [InlineData(21, "Hai mươi mốt")]
    [InlineData(105, "Một trăm linh năm")]
    [InlineData(1_000_014, "Một triệu không trăm mười bốn")]
    [InlineData(2_500_000_000, "Hai tỷ năm trăm triệu")]
    public void Vietnamese_number_words(decimal n, string expected) => Assert.Equal(expected, VnWords.Number(n));

    [Fact]
    public async Task Sandbox_assigns_suggested_number_and_tax_code_for_C_serial()
    {
        var p = EInvoiceProviders.Get("sandbox");
        Assert.True(p.TestOnly);
        var r = await p.IssueAsync(new(Doc(), "<x/>", 12, new("test", null, null, null)), default);
        Assert.Equal("accepted", r.Status);
        Assert.Equal(12, r.InvoiceNo);
        Assert.NotNull(r.TaxAuthCode);
        var k = await p.IssueAsync(new(Doc(serial: "K26TAA"), "<x/>", 1, new("test", null, null, null)), default);
        Assert.Equal("issued", k.Status);
        Assert.Null(k.TaxAuthCode);
        await Assert.ThrowsAsync<ScarletSails.Erp.Api.Infrastructure.ErpException>(() => EInvoiceProviders.Get("none").IssueAsync(new(Doc(), "", 1, new("test", null, null, null)), default));
    }

    private static ToolArgs Args(object o) => new(JsonSerializer.SerializeToElement(o).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone()));

    [Fact]
    public void Tool_args_reject_bad_input()
    {
        Assert.Equal("131", Args(new { account = " 131 " }).Account("account"));
        Assert.Throws<ToolInputException>(() => Args(new { account = "131' or 1=1" }).Account("account"));
        Assert.Throws<ToolInputException>(() => Args(new { from = "15/03/2026" }).Date("from"));
        Assert.Throws<ToolInputException>(() => Args(new { from = "2026-03-01", to = "2026-01-01" }).Range());
        Assert.Throws<ToolInputException>(() => Args(new { from = "2000-01-01", to = "2026-01-01" }).Range());
        Assert.Equal(50, Args(new { top = 999 }).Int("top", 10, 1, 50));
        Assert.Throws<ToolInputException>(() => Args(new { group_by = "drop table" }).Choice("group_by", "customer", "customer", "item"));
        Assert.Equal(new DateTime(2026, 1, 1), Args(new { }).Date("as_of", new DateTime(2026, 1, 1)));
    }

    [Fact]
    public void Every_tool_has_schema_with_required_fields_declared()
    {
        Assert.Equal(AssistantTools.All.Count, AssistantTools.All.Select(t => t.Name).Distinct().Count());
        foreach (var t in AssistantTools.All)
        {
            Assert.Matches("^[a-z_]{3,64}$", t.Name);
            Assert.All(t.Required, r => Assert.True(t.Properties.ContainsKey(r), $"{t.Name}: thiếu thuộc tính {r}"));
        }
    }

    [Fact]
    public void Assistant_has_tools_for_every_module()
    {
        var names = AssistantTools.All.Select(t => t.Name).ToHashSet();
        foreach (var n in new[] { "debt_aging", "cash_position", "payroll_summary", "project_status", "customer_segments", "inventory_alerts", "tax_deadlines", "voucher_anomalies", "knowledge_search" })
            Assert.Contains(n, names);
        foreach (var n in new[] { "crm_pipeline", "crm_forecast", "crm_targets", "crm_customer_overview", "crm_service_queue" }) Assert.Contains(n, names);   // 233
        Assert.Equal(23, names.Count);
    }

    [Fact]
    public void Foreign_currency_invoice_keeps_cents_in_xml()
    {
        var d = Doc(lines: new EInvoiceLine(1, "BAN01", "Bàn", "Cái", 3, 10.15m, 30.45m, 0, 0, 10, 3.05m)) with { Currency = "USD", ExchangeRate = 25_000 };
        var x = EInvoiceRules.BuildXml(d);
        var nd = x.Root!.Element("DLHDon")!.Element("NDHDon")!;
        Assert.Equal("30.45", nd.Element("DSHHDVu")!.Element("HHDVu")!.Element("ThTien")!.Value);
        var pay = nd.Element("TToan")!;
        Assert.Equal("3.05", pay.Element("TgTThue")!.Value);
        Assert.Equal("33.5", pay.Element("TgTTTBSo")!.Value);
        Assert.Equal("25000", x.Root!.Element("DLHDon")!.Element("TTChung")!.Element("TGia")!.Value);
    }
}
