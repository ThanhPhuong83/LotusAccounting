using ScarletSails.Erp.Api.Domain;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class PdfStatementTests
{
    [Fact]
    public void Vietnamese_layout_debit_then_credit_with_wrapped_descriptions_and_page_header()
    {
        string[] lines =
        [
            "NGÂN HÀNG TMCP NGOẠI THƯƠNG VIỆT NAM",
            "SAO KÊ TÀI KHOẢN",
            "Số tài khoản: 0011 0009 01   Loại tiền: VND",
            "Từ ngày 01/03/2026 đến ngày 31/03/2026",
            "Số dư đầu kỳ: 100.000.000",
            "STT Ngày giao dịch Số tham chiếu Diễn giải Số tiền ghi nợ Số tiền ghi có Số dư",
            "1 02/03/2026 FT26061ABC123 Cong ty A thanh toan HD 0000123 0 25.000.000 125.000.000",
            "2 05/03/2026 FT26064XYZ789 Chuyen tien tra NCC B 10.000.000 0 115.000.000",
            "theo hop dong so 12/2026",
            "Trang 1/2",
            "STT Ngày giao dịch Số tham chiếu Diễn giải Số tiền ghi nợ Số tiền ghi có Số dư",
            "3 10/03/2026 Phi quan ly tai khoan 11.000 0 114.989.000",
            "Tổng cộng 10.011.000 25.000.000",
            "Số dư cuối kỳ: 114.989.000",
        ];
        var st = PdfStatement.Parse(lines);
        Assert.Equal(("0011000901", "VND", 100_000_000m, 114_989_000m), (st.Account, st.Currency, st.Opening, st.Closing));
        Assert.Equal([25_000_000m, -10_000_000m, -11_000m], st.Lines.Select(l => l.Amount));
        Assert.Equal([new DateTime(2026, 3, 2), new DateTime(2026, 3, 5), new DateTime(2026, 3, 10)], st.Lines.Select(l => l.Date));
        Assert.Equal("FT26061ABC123", st.Lines[0].Reference);
        Assert.Equal("FT26064XYZ789 Chuyen tien tra NCC B theo hop dong so 12/2026", st.Lines[1].Description);
        Assert.Equal("Phi quan ly tai khoan", st.Lines[2].Description);
        Assert.Empty(st.Warnings);
    }

    [Fact]
    public void International_number_format_credit_column_first_without_opening_line()
    {
        string[] lines =
        [
            "Account No: 19034567890123  Currency: VND",
            "Transaction date Description Credit Debit Balance",
            "01-04-2026 08:15:22 Deposit from customer 1,500,000.00 0.00 3,500,000.00",
            "03-04-2026 14:02:10 ATM withdrawal 0.00 500,000.00 3,000,000.00",
            "Closing balance 3,000,000.00",
        ];
        var st = PdfStatement.Parse(lines);
        Assert.Equal((2_000_000m, 3_000_000m), (st.Opening, st.Closing));   // dòng đầu: cột Có đứng trước theo tiêu đề
        Assert.Equal([1_500_000m, -500_000m], st.Lines.Select(l => l.Amount));
        Assert.Equal("19034567890123", st.Account);
        Assert.Empty(st.Warnings);
    }

    [Fact]
    public void Mismatches_and_missing_rows_are_reported()
    {
        string[] lines =
        [
            "Số dư đầu kỳ 1.000.000",
            "05/03/2026 Thu tien 300.000 1.300.000",
            "06/03/2026 Dong doc sai so tien 99.999 1.200.000",   // chênh lệch −100.000 không có trên dòng
            "07/03/2026 Chi chi co mot so 50.000",
            "Số dư cuối kỳ 1.500.000",
        ];
        var st = PdfStatement.Parse(lines);
        Assert.Equal([300_000m, -100_000m], st.Lines.Select(l => l.Amount));
        Assert.Contains(st.Warnings, w => w.Contains("không khớp số tiền in trên dòng"));
        Assert.Contains(st.Warnings, w => w.Contains("không thấy đủ số tiền"));
        Assert.Contains(st.Warnings, w => w.Contains("Số dư cuối kỳ in trên sao kê 1.500.000"));
        Assert.Equal((1_234_567.89m, 1_234_567.89m, 1_234_567m, -50m), (PdfStatement.ParseAmount("1.234.567,89"), PdfStatement.ParseAmount("1,234,567.89"),
            PdfStatement.ParseAmount("1.234.567"), PdfStatement.ParseAmount("-50,00")));
    }
}
