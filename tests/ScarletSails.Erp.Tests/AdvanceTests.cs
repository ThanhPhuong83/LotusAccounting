using ClosedXML.Excel;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace ScarletSails.Erp.Tests;

/// <summary>Tạm ứng (TK 141): hạn hoàn ứng, giấy thanh toán tạm ứng — dòng phiếu kế toán, chênh lệch, đối trừ từng khoản, bản in 04-TT.</summary>
public class AdvanceTests
{
    private static DateTime D(int y, int m, int d) => new(y, m, d);

    private static AdvanceOpen Adv(string no, decimal remaining, long id, bool prior = false)
        => new($"v{id}", id, null, no, D(2026, 3, 1), D(2026, 3, 31), remaining, remaining, prior);

    private static AdvanceExpense Exp(string acc, decimal amount, decimal vat = 0, decimal? rate = null, string? desc = null)
        => new(acc, amount, rate, vat, desc, null);

    [Fact]
    public void Due_uses_voucher_due_date_or_default_days()
    {
        Assert.Equal(D(2026, 4, 30), AdvanceRules.Due(D(2026, 3, 31), null, 30));
        Assert.Equal(D(2026, 4, 10), AdvanceRules.Due(D(2026, 3, 31), D(2026, 4, 10), 30));
    }

    [Fact]
    public void Expenses_credit_advance_account_with_vat_line()
    {
        var a = Adv("PC1", 10_000_000, id: 11);
        var p = AdvanceRules.Plan("141", 7, [a], [Exp("6427", 6_000_000, 600_000, 10, "Vé máy bay"), Exp("6428", 500_000)], AdvanceDiff.Refund);
        Assert.Equal(3, p.ExpenseLines.Count);
        Assert.All(p.ExpenseLines, l => { Assert.Equal("141", l.CreditAccount); Assert.Equal(7, l.PartnerId); });
        var vat = p.ExpenseLines[1];
        Assert.Equal("1331", vat.DebitAccount);
        Assert.Equal(600_000, vat.Amount);
        Assert.Equal(10, vat.VatRate);
        Assert.Equal(6_000_000, vat.VatBase);
        Assert.Equal("Thuế GTGT — Vé máy bay", vat.Description);
        Assert.Equal(10_000_000, p.Target);
        Assert.Equal(7_100_000, p.Spent);
        Assert.Equal(2_900_000, p.Diff);
        Assert.Equal(AdvanceDiff.Refund, p.DiffKind);
        Assert.Equal(2_900_000, p.DiffAmount);
        Assert.Equal([7_100_000m], p.MainLinks.Select(x => x.Amount));
        Assert.Equal([2_900_000m], p.DiffLinks.Select(x => x.Amount));
        Assert.Equal(0, p.MainToPay);
    }

    [Fact]
    public void Main_settles_advances_in_order_then_payroll_takes_rest()
    {
        var a = Adv("PC1", 5_000_000, id: 1);
        var b = Adv("PC2", 8_000_000, id: 2);
        var p = AdvanceRules.Plan("141", 7, [a, b], [Exp("6428", 7_000_000)], AdvanceDiff.Payroll);
        Assert.Equal([(1L, 5_000_000m), (2L, 2_000_000m)], p.MainLinks.Select(x => (x.Advance.VoucherId!.Value, x.Amount)));
        Assert.Equal([(2L, 6_000_000m)], p.DiffLinks.Select(x => (x.Advance.VoucherId!.Value, x.Amount)));
        Assert.Equal(AdvanceDiff.Payroll, p.DiffKind);
        Assert.Equal(6_000_000, p.DiffAmount);
    }

    [Fact]
    public void Overspent_is_paid_back_and_settled_against_pay_voucher()
    {
        var p = AdvanceRules.Plan("141", 7, [Adv("PC1", 5_000_000, id: 1)], [Exp("6427", 7_000_000)], AdvanceDiff.Pay);
        Assert.Equal(-2_000_000, p.Diff);
        Assert.Equal(2_000_000, p.DiffAmount);
        Assert.Equal([5_000_000m], p.MainLinks.Select(x => x.Amount));
        Assert.Equal(2_000_000, p.MainToPay);
        Assert.Empty(p.DiffLinks);
    }

    [Fact]
    public void Keep_leaves_difference_open()
    {
        var over = AdvanceRules.Plan("141", 7, [Adv("PC1", 5_000_000, id: 1)], [Exp("6427", 7_000_000)], AdvanceDiff.Keep);
        Assert.Equal(0, over.DiffAmount);
        Assert.Equal(0, over.MainToPay);
        Assert.Equal([5_000_000m], over.MainLinks.Select(x => x.Amount));
        var under = AdvanceRules.Plan("141", 7, [Adv("PC1", 5_000_000, id: 1)], [Exp("6427", 3_000_000)], AdvanceDiff.Keep);
        Assert.Equal(2_000_000, under.Diff);
        Assert.Equal([3_000_000m], under.MainLinks.Select(x => x.Amount));
        Assert.Empty(under.DiffLinks);
    }

    [Fact]
    public void Refund_only_without_expenses()
    {
        var p = AdvanceRules.Plan("141", 7, [Adv("PC1", 1_000_000, id: 1), Adv("PC2", 2_000_000, id: 2)], [], AdvanceDiff.Refund);
        Assert.Empty(p.ExpenseLines);
        Assert.Empty(p.MainLinks);
        Assert.Equal(3_000_000, p.DiffAmount);
        Assert.Equal([1_000_000m, 2_000_000m], p.DiffLinks.Select(x => x.Amount));
    }

    [Fact]
    public void Exact_spend_has_no_difference()
    {
        var p = AdvanceRules.Plan("141", 7, [Adv("PC1", 2_000_000, id: 1)], [Exp("6427", 2_000_000)], AdvanceDiff.Refund);
        Assert.Equal(AdvanceDiff.Keep, p.DiffKind);
        Assert.Equal(0, p.DiffAmount);
    }

    [Fact]
    public void Expense_without_advance_can_be_reimbursed()
    {
        var p = AdvanceRules.Plan("141", 7, [], [Exp("6427", 1_500_000)], AdvanceDiff.Pay);
        Assert.Equal(1_500_000, p.DiffAmount);
        Assert.Equal(1_500_000, p.MainToPay);
        Assert.Empty(p.MainLinks);
    }

    [Theory]
    [InlineData("pay", 3_000_000, "không có tiền chi bù")]
    [InlineData("refund", 7_000_000, "không còn gì để thu hồi")]
    [InlineData("payroll", 7_000_000, "không còn gì để thu hồi")]
    public void Diff_action_must_match_sign(string action, int spent, string message)
    {
        var e = Assert.Throws<ErpException>(() =>
            AdvanceRules.Plan("141", 7, [Adv("PC1", 5_000_000, id: 1)], [Exp("6427", spent)], AdvanceRules.ParseDiff(action)));
        Assert.Contains(message, e.Message);
    }

    [Fact]
    public void Nothing_to_do_is_rejected()
    {
        Assert.Contains("không có gì để lập", Assert.Throws<ErpException>(() => AdvanceRules.Plan("141", 7, [Adv("PC1", 5_000_000, id: 1)], [], AdvanceDiff.Keep)).Message);
        Assert.Contains("Chưa nhập khoản chi", Assert.Throws<ErpException>(() => AdvanceRules.Plan("141", 7, [], [], AdvanceDiff.Refund)).Message);
    }

    [Theory]
    [InlineData("1111", 100, 0, null, "TK tiền")]
    [InlineData("141", 100, 0, null, "TK tạm ứng")]
    [InlineData("1331", 100, 0, null, "cột Tiền thuế")]
    [InlineData("", 100, 0, null, "chưa chọn TK")]
    [InlineData("6427", 0, 0, null, "chưa nhập số tiền")]
    [InlineData("6427", -5, 0, null, "không được âm")]
    [InlineData("6427", 100.5, 0, null, "không có số lẻ")]
    [InlineData("6427", 100, 10, null, "chọn thuế suất")]
    [InlineData("6427", 100, 7, 7, "thuế suất chỉ")]
    public void Expense_line_validation(string acc, double amount, double vat, int? rate, string message)
    {
        var e = Assert.Throws<ErpException>(() =>
            AdvanceRules.Plan("141", 7, [Adv("PC1", 5_000_000, id: 1)], [Exp(acc, (decimal)amount, (decimal)vat, rate)], AdvanceDiff.Keep));
        Assert.StartsWith("Dòng 1:", e.Message);
        Assert.Contains(message, e.Message);
    }

    [Fact]
    public void Parse_diff()
    {
        Assert.Equal(AdvanceDiff.Keep, AdvanceRules.ParseDiff(null));
        Assert.Equal(AdvanceDiff.Pay, AdvanceRules.ParseDiff(" PAY "));
        Assert.Throws<ErpException>(() => AdvanceRules.ParseDiff("x"));
        Assert.Equal("payroll", AdvanceRules.DiffCode(AdvanceDiff.Payroll));
    }

    [Fact]
    public void Settlement_pdf_shows_sections()
    {
        var co = new PrintCompany("Công ty Thử", "Hà Nội", "0100000000", "Nguyễn Giám Đốc", "Trần Kế Toán", "Lê Thủ Quỹ");
        var d = new AdvanceSettlementDoc(co, "PK2603-0001", D(2026, 3, 20), "NV001", "Nguyễn Thị Lan", "Phòng kinh doanh", "141", "Công tác Đà Nẵng",
            [new("PC2602-0003", D(2026, 2, 10), 2_000_000, true), new("PC2603-0001", D(2026, 3, 1), 10_000_000, false)],
            [new("Vé máy bay", "6427", 6_000_000), new("Thuế GTGT — Vé máy bay", "1331", 600_000), new("Khách sạn", "6427", 3_000_000)],
            "Thu hồi tiền tạm ứng chi không hết — PT PT2603-0002", "Kế toán A");
        var pdf = VoucherPrint.AdvanceSettlement(d);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
        using var doc = PdfDocument.Open(pdf);
        var text = string.Join("\n", doc.GetPages().Select(p => ContentOrderTextExtractor.GetText(p)));
        Assert.Contains("GIẤY THANH TOÁN TIỀN TẠM ỨNG", text);
        Assert.Contains("Mẫu số 04-TT", text);
        Assert.Contains("Nguyễn Thị Lan (NV001)", text);
        Assert.Contains("Số tạm ứng các đợt trước chưa chi hết", text);
        Assert.Contains("Chứng từ số PC2603-0001 ngày 01/03/2026", text);
        Assert.Contains("12.000.000", text);   // I
        Assert.Contains("9.600.000", text);    // II
        Assert.Contains("2.400.000", text);    // III.1
        Assert.Contains("PT2603-0002", text);
        Assert.Contains("Người đề nghị thanh toán", text);
    }

    [Fact]
    public void Vat_line_carries_seller_invoice_for_purchase_list()
    {
        var a = Adv("PC1", 5_000_000, id: 11);
        var e = new AdvanceExpense("6427", 2_000_000, 10, 200_000, "Khách sạn", null, " c26tab ", "0000123", D(2026, 3, 5), " Khách sạn Biển Xanh ", "0312345678");
        var p = AdvanceRules.Plan("141", 7, [a], [e, Exp("6428", 300_000)], AdvanceDiff.Keep);
        var vat = p.ExpenseLines.Single(l => l.DebitAccount == "1331");
        Assert.Equal("C26TAB", vat.InvoiceSeries);
        Assert.Equal("0000123", vat.InvoiceNo);
        Assert.Equal(D(2026, 3, 5), vat.InvoiceDate);
        Assert.Equal("Khách sạn Biển Xanh", vat.InvoicePartnerName);
        Assert.Equal("0312345678", vat.InvoiceTaxCode);
        Assert.Equal(7, vat.PartnerId);                       // vế 141 vẫn theo nhân viên
        Assert.All(p.ExpenseLines.Where(l => l.DebitAccount != "1331"), l => Assert.Null(l.InvoiceNo));
    }

    [Theory]
    [InlineData(200_000, null, "Cty A", "0312345678", "chưa nhập số hoá đơn")]
    [InlineData(200_000, "123", "Cty A", "03123", "mã số thuế 03123 không hợp lệ")]
    [InlineData(200_000, "123", null, "0312345678", "có mã số thuế thì ghi tên")]
    [InlineData(0, "123", "Cty A", null, "chỉ ghi khi có tiền thuế")]
    public void Seller_invoice_is_validated(int vat, string? no, string? name, string? tax, string message)
    {
        var e = new AdvanceExpense("6427", 2_000_000, vat > 0 ? 10 : null, vat, null, null, null, no, null, name, tax);
        var ex = Assert.Throws<ErpException>(() => AdvanceRules.Plan("141", 7, [Adv("PC1", 5_000_000, id: 11)], [e], AdvanceDiff.Keep));
        Assert.StartsWith("Dòng 1:", ex.Message);
        Assert.Contains(message, ex.Message);
    }

    private static PayrollDeductionDoc Ded(int pid, string code, string no, int day, decimal amount)
        => new(pid, code, $"NV {code}", day, no, D(2026, 3, day), amount, null);

    [Fact]
    public void Payroll_deductions_group_by_employee_for_hrm()
    {
        var rows = AdvancePayroll.Rows([Ded(2, "NV02", "PK26030009", 20, 700_000), Ded(1, "NV01", "PK26030005", 15, 1_000_000),
            Ded(2, "NV02", "PK26030003", 10, 300_000), Ded(3, "NV03", "PK26030011", 25, 0)], 2026, 3);
        Assert.Equal(["NV01", "NV02"], rows.Select(r => r.Code));             // NV03 tổng 0: bỏ
        Assert.Equal(1_000_000, rows[1].Amount);
        Assert.Equal("Hoàn ứng tạm ứng 03/2026: PK26030003, PK26030009", rows[1].Remark);
        Assert.Equal((D(2026, 2, 1), D(2026, 2, 28)), AdvancePayroll.Month(2026, 2));
        Assert.Throws<ErpException>(() => AdvancePayroll.Month(2026, 13));
        Assert.Throws<ErpException>(() => AdvancePayroll.DeductionCode("  "));
        Assert.Equal("HU", AdvancePayroll.DeductionCode(" HU "));
    }

    [Fact]
    public void Hrm_workbook_matches_deduction_import_template()
    {
        var rows = AdvancePayroll.Rows([Ded(1, "NV01", "PK26030005", 15, 1_250_000), Ded(2, "NV02", "PK26030009", 20, 700_000)], 2026, 3);
        using var wb = new XLWorkbook(new MemoryStream(AdvancePayroll.HrmWorkbook(rows, 2026, 3, "HU", "Hoàn ứng tạm ứng", "Cty A")));
        var ws = wb.Worksheets.First();
        Assert.Equal(AdvancePayroll.HrmHeaders, Enumerable.Range(1, 10).Select(c => ws.Cell(3, c).GetString()));
        Assert.Equal("NV01", ws.Cell(4, 1).GetString());
        Assert.Equal("HU", ws.Cell(4, 5).GetString());
        Assert.Equal("Hoàn ứng tạm ứng", ws.Cell(4, 6).GetString());
        Assert.Equal(1_250_000m, ws.Cell(4, 7).GetValue<decimal>());
        Assert.Equal(D(2026, 3, 1), ws.Cell(4, 8).GetDateTime());
        Assert.Equal(D(2026, 3, 31), ws.Cell(4, 9).GetDateTime());
        Assert.Equal("NV02", ws.Cell(5, 1).GetString());
        Assert.True(ws.Cell(6, 1).IsEmpty());                                   // không có dòng tổng dưới dữ liệu (HRM đọc là dòng nhân viên)
        Assert.Contains("1.950.000", ws.Cell(2, 1).GetString());
    }
}
