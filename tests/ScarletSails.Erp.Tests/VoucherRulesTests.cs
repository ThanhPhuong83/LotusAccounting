using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

public class VoucherRulesTests
{
    private static readonly Dictionary<string, AccountInfo> Accounts = new()
    {
        ["111"] = new("111", "Tiền mặt", false, false, true),
        ["1111"] = new("1111", "Tiền VN", true, false, true),
        ["1112"] = new("1112", "Ngoại tệ", true, false, true),
        ["131"] = new("131", "Phải thu KH", true, true, true),
        ["6428"] = new("6428", "Chi phí khác", true, false, true),
        ["5113"] = new("5113", "Doanh thu DV", true, false, true),
        ["9999"] = new("9999", "Ngừng dùng", true, false, false),
    };

    private static VoucherTypeDef T(string code) => VoucherTypes.Get(code);

    [Fact]
    public void Receipt_puts_cash_account_on_debit_side_and_ignores_typed_debit()
    {
        var lines = VoucherRules.NormalizeLines(T("PT"), null, 5, "VND", 1,
            [new("6428", "131", 1_000_000, " Thu nợ ", null, null)], Accounts);
        var l = Assert.Single(lines);
        Assert.Equal("1111", l.DebitAccount);
        Assert.Equal("131", l.CreditAccount);
        Assert.Equal(5, l.PartnerId);            // lấy đối tượng ở đầu phiếu
        Assert.Equal("Thu nợ", l.Description);
        Assert.Equal(1_000_000, l.AmountVnd);
    }

    [Fact]
    public void Payment_puts_cash_account_on_credit_side()
    {
        var l = Assert.Single(VoucherRules.NormalizeLines(T("PC"), "1112", null, "USD", 25_400m,
            [new("6428", null, 100.55m, null, null, null)], Accounts));
        Assert.Equal(("6428", "1112"), (l.DebitAccount, l.CreditAccount));
        Assert.Equal(2_553_970m, l.AmountVnd);   // 100,55 × 25.400 làm tròn đồng
    }

    [Theory]
    [InlineData("111", "5113", "tổng hợp")]
    [InlineData("9999", "5113", "ngừng sử dụng")]
    [InlineData("1234", "5113", "không có trong hệ thống")]
    [InlineData("5113", "5113", "không được trùng")]
    public void General_journal_rejects_bad_accounts(string debit, string credit, string expected)
    {
        var ex = Assert.Throws<ErpException>(() => VoucherRules.NormalizeLines(T("PK"), null, null, "VND", 1,
            [new(debit, credit, 1000, null, null, null)], Accounts));
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void Partner_is_required_for_partner_tracked_accounts()
    {
        var ex = Assert.Throws<ErpException>(() => VoucherRules.NormalizeLines(T("PK"), null, null, "VND", 1,
            [new("131", "5113", 1000, null, null, null)], Accounts));
        Assert.Contains("131", ex.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(10.5)]   // VND không có số lẻ
    public void Rejects_invalid_amounts(decimal amount)
    {
        Assert.Throws<ErpException>(() => VoucherRules.NormalizeLines(T("PK"), null, null, "VND", 1,
            [new("6428", "1111", amount, null, null, null)], Accounts));
    }

    [Fact]
    public void Rejects_empty_voucher_and_unknown_type()
    {
        Assert.Throws<ErpException>(() => VoucherRules.NormalizeLines(T("PK"), null, null, "VND", 1, [], Accounts));
        Assert.Throws<ErpException>(() => VoucherTypes.Get("XX"));
    }

    [Fact]
    public void Number_format_is_prefix_yymm_and_four_digits()
        => Assert.Equal("PT26120007", VoucherRules.FormatNumber("PT", new DateTime(2026, 12, 7), 7));

    [Theory]
    [InlineData("0312345678", true)]
    [InlineData("0312345678-001", true)]
    [InlineData("079123456789", true)]
    [InlineData("031234567", false)]
    [InlineData("0312345678-1", false)]
    [InlineData("MST0312345678", false)]
    public void Tax_code_format(string code, bool ok) => Assert.Equal(ok, VoucherRules.IsTaxCode(code));

    [Fact]
    public void Line_invoice_only_on_vat_lines()
    {
        var inv = new VoucherLineInput("1331", "141", 100_000, null, null, null, InvoiceNo: "12", InvoicePartnerName: "Cty B", InvoiceTaxCode: "0312345678");
        Assert.Equal("Cty B", VoucherRules.InvoiceOf(1, "1331", "141", inv)!.PartnerName);
        Assert.Equal("Cty B", VoucherRules.InvoiceOf(1, "1111", "33311", inv)!.PartnerName);     // đầu ra: người mua
        Assert.Null(VoucherRules.InvoiceOf(1, "1331", "141", inv with { InvoiceNo = " ", InvoicePartnerName = null, InvoiceTaxCode = null }));
        var ex = Assert.Throws<ErpException>(() => VoucherRules.InvoiceOf(2, "6428", "1111", inv));
        Assert.Contains("Dòng 2", ex.Message);
        Assert.Throws<ErpException>(() => VoucherRules.InvoiceOf(1, "1331", "33311", inv));    // bút toán khấu trừ không phải dòng thuế
    }
}
