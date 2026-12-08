using ScarletSails.Erp.Api.Domain;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class VoucherImportTests
{
    private static VoucherImport.Row R(int row, string type, string? no, string? debit, string? credit, decimal amount = 1000, int day = 5,
        string? bank = null, string? currency = null)
        => new(row, type, no, new DateTime(2026, 3, day), null, null, null, "x", debit, credit, amount, bank, null, currency, null, null, null);

    [Theory]
    [InlineData("PT", "PT")]
    [InlineData("Phiếu thu", "PT")]
    [InlineData("phieu chi", "PC")]
    [InlineData("Giấy báo có", "BC")]
    [InlineData("Ủy nhiệm chi", "BN")]
    [InlineData("Báo nợ", "BN")]
    [InlineData("Phiếu kế toán", "PK")]
    [InlineData("pk", "PK")]
    [InlineData("Hoá đơn", null)]
    [InlineData("", null)]
    public void Type_from_code_or_vietnamese_name(string raw, string? expected) => Assert.Equal(expected, VoucherImport.TypeOf(raw));

    [Fact]
    public void Rows_with_same_type_and_number_form_one_voucher_and_blank_numbers_stay_separate()
    {
        var groups = VoucherImport.GroupRows([
            R(2, "PT", null, null, "131"), R(3, "PT", null, null, "131"),
            R(4, "BN", "UNC1", "331", null), R(5, "BN", "unc1", "6427", null),
            R(6, "PC", "UNC1", "6427", null), R(7, "BN", "UNC1", "1331", null),
        ]);
        Assert.Equal(["2", "3", "4–7", "6"], groups.Select(g => g.RowsLabel));
        Assert.Equal([4, 5, 7], groups[2].Rows.Select(r => r.RowNo));
        Assert.Equal("PC", groups[3].Type); // cùng số nhưng khác loại → chứng từ khác
    }

    [Fact]
    public void Header_must_agree_across_rows_of_a_voucher()
    {
        Assert.Null(VoucherImport.HeaderProblem(new("BN", "U1", [R(2, "BN", "U1", "331", "1121"), R(3, "BN", "U1", "6427", null)])));
        Assert.Contains("cùng ngày", VoucherImport.HeaderProblem(new("PK", "K1", [R(2, "PK", "K1", "6428", "335"), R(3, "PK", "K1", "6427", "335", day: 6)])));
        Assert.Contains("cùng tài khoản ngân hàng", VoucherImport.HeaderProblem(new("BC", "B1", [R(2, "BC", "B1", null, "131", bank: "VCB"), R(3, "BC", "B1", null, "515", bank: "BIDV")])));
        Assert.Contains("cùng loại tiền", VoucherImport.HeaderProblem(new("PT", "T1", [R(2, "PT", "T1", null, "131"), R(3, "PT", "T1", null, "131", currency: "USD")])));
        Assert.Contains("một phiếu chỉ một TK tiền", VoucherImport.HeaderProblem(new("PC", "C1", [R(2, "PC", "C1", "6427", "1111"), R(3, "PC", "C1", "6427", "1112")])));
    }

    [Fact]
    public void Cash_side_and_contra_account_are_checked()
    {
        // Phiếu thu ghi ngược (Nợ 131 / Có 1111) → báo đúng chiều.
        var swapped = VoucherImport.HeaderProblem(new("PT", null, [R(2, "PT", null, "131", "1111")]));
        Assert.Contains("TK tiền mặt 111x", swapped);
        Assert.Contains("thu tiền ghi Nợ TK tiền", swapped);
        Assert.Contains("TK tiền gửi ngân hàng 112x", VoucherImport.HeaderProblem(new("BN", null, [R(2, "BN", null, "331", "1111")])));
        Assert.Contains("cần TK Nợ", VoucherImport.HeaderProblem(new("PC", null, [R(2, "PC", null, null, "1111")])));
        Assert.Contains("cần cả TK Nợ và TK Có", VoucherImport.HeaderProblem(new("PK", null, [R(2, "PK", null, "6428", null)])));
        Assert.Equal("1121", VoucherImport.CashAccount(new("BC", null, [R(2, "BC", null, null, "131"), R(3, "BC", null, "1121", "515")])));
        Assert.Null(VoucherImport.CashAccount(new("PT", null, [R(2, "PT", null, null, "131")])));
    }
}
