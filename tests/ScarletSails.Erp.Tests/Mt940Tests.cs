using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Features;
using ScarletSails.Erp.Api.Infrastructure;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class Mt940Tests
{
    // Hai trang (hai khối {4:}) của cùng tài khoản, xuống dòng CRLF như tệp ngân hàng xuất.
    private const string Sample =
        "{1:F01VCBVVNVXAXXX0000000000}{2:I940XXXXXXXXXXXXN}{4:\r\n" +
        ":20:STMT20260301\r\n" +
        ":25:VCBVVNVX/0011000999888\r\n" +
        ":28C:1/1\r\n" +
        ":60F:C260228VND100000000,\r\n" +
        ":61:2603010301C11000000,NTRFFT26060001//0301ABC\r\n" +
        ":86:CONG TY A THANH TOAN\r\n" +
        "HD 0000123\r\n" +
        ":61:2603020302D11000,NCHGNONREF\r\n" +
        ":86:PHI CHUYEN TIEN\r\n" +
        ":62M:C260302VND110989000,\r\n" +
        "-}{5:{CHK:123456}}\r\n" +
        "{1:F01VCBVVNVXAXXX0000000000}{2:I940XXXXXXXXXXXXN}{4:\r\n" +
        ":20:STMT20260303\r\n" +
        ":25:VCBVVNVX/0011000999888\r\n" +
        ":28C:1/2\r\n" +
        ":60M:C260302VND110989000,\r\n" +
        ":61:260303D5500000,NTRF20260303-01//FT2606003\r\n" +
        "LUONG THANG 2\r\n" +
        ":86:166?00CHUYEN KHOAN?20TRA LUONG T02?21NHAN VIEN?32NGUYEN VAN?33 A\r\n" +
        ":61:2603040304RD100000,NMSCREV001\r\n" +
        ":86:/NAME/CONG TY B/REMI/HOAN TRA PHI/\r\n" +
        ":62F:C260304VND105589000,\r\n" +
        "-}";

    [Fact]
    public void Parses_pages_balances_and_transactions()
    {
        Assert.True(Mt940.Looks(Sample));
        var s = Mt940.Parse(Sample);
        Assert.Equal("VCBVVNVX/0011000999888", s.Account);
        Assert.Equal("VND", s.Currency);
        Assert.Equal(100_000_000, s.Opening);
        Assert.Equal(new DateTime(2026, 2, 28), s.OpeningDate);
        Assert.Equal(105_589_000, s.Closing);
        Assert.Empty(s.Warnings);                                   // đầu + phát sinh = cuối
        Assert.Equal(4, s.Lines.Count);

        var a = s.Lines[0];
        Assert.Equal((new DateTime(2026, 3, 1), 11_000_000m, "FT26060001", "0301ABC"), (a.Date, a.Amount, a.Reference, a.BankReference));
        Assert.Equal("CONG TY A THANH TOAN HD 0000123", a.Description);
        Assert.Equal("NTRF", a.TypeCode);
        Assert.Equal((-11_000m, (string?)null, "PHI CHUYEN TIEN"), (s.Lines[1].Amount, s.Lines[1].Reference, s.Lines[1].Description));
        var salary = s.Lines[2];                                    // :86: có trường con thay dòng chi tiết phụ của :61:
        Assert.Equal((new DateTime(2026, 3, 3), -5_500_000m, "FT2606003"), (salary.Date, salary.Amount, salary.BankReference));
        Assert.Equal(("TRA LUONG T02 NHAN VIEN", "NGUYEN VAN A"), (salary.Description, salary.Counterparty));
        var reversal = s.Lines[3];                                  // RD = huỷ ghi Nợ → tiền vào
        Assert.Equal((100_000m, "HOAN TRA PHI", "CONG TY B"), (reversal.Amount, reversal.Description, reversal.Counterparty));
    }

    [Fact]
    public void Warns_on_unbalanced_or_bad_lines_and_reads_amount_variants()
    {
        var text = ":20:X\n:25:123\n:60F:C260101USD1.000,50\n:61:260102C200,NTRFA1\n:61:BADLINE\n:61:2601050105RC50.25NTRFB2\n:62F:C260105USD1250,50\n";
        var s = Mt940.Parse(text);
        Assert.Equal("USD", s.Currency);
        Assert.Equal(1_000.50m, s.Opening);
        Assert.Equal([200m, -50.25m], s.Lines.Select(l => l.Amount));    // RC = huỷ ghi Có → tiền ra
        Assert.Contains(s.Warnings, w => w.Contains("Dòng 5") && w.Contains("bỏ qua"));
        Assert.Contains(s.Warnings, w => w.Contains("≠ số dư cuối"));        // 1.000,5 + 149,75 ≠ 1.250,5
        Assert.Throws<ErpException>(() => Mt940.Parse("ngày;số tiền\n01/03/2026;100"));
        Assert.False(Mt940.Looks("Ngày giao dịch,Ghi nợ,Ghi có"));
    }

    [Fact]
    public void Statement_account_number_is_compared_by_digits()
    {
        Assert.True(BankReconEndpoints.SameAccount("VCBVVNVX/0011000999888", "0011000999888"));
        Assert.True(BankReconEndpoints.SameAccount("0011000999888", "0011 000 999 888"));
        Assert.True(BankReconEndpoints.SameAccount("VN12345", ""));
        Assert.False(BankReconEndpoints.SameAccount("123456789", "987654321"));
    }
}
