using System.Xml.Linq;
using ScarletSails.Erp.Api.Domain;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class Pain001Tests
{
    private static readonly XNamespace N = Pain001.Ns;
    private static readonly Pain001.Debtor Me = new("Công ty TNHH Đông Á", "0101234567", "0011-0023 456", "Ngân hàng TMCP Ngoại thương", null, "VND");

    [Fact]
    public void Builds_group_header_payment_info_and_transactions_in_schema_order()
    {
        var xml = Pain001.Build("PO1-1", new DateTime(2026, 12, 10, 9, 30, 0), new DateTime(2026, 12, 11), Me,
            [new("BN26120001", 15_000_000, "Công ty Cổ phần Hoà Bình", "1903 4567 8901", "Techcombank", null, "BN26120001 Trả tiền hàng HĐ 123"),
             new("BN26120002", 2_500_000, "Nguyễn Văn Đức", "123456789", "BIDV", "BIDVVNVX", null)], 0);
        var doc = XDocument.Parse(xml);
        var root = doc.Root!.Element(N + "CstmrCdtTrfInitn")!;
        Assert.Equal(["GrpHdr", "PmtInf"], root.Elements().Select(e => e.Name.LocalName));
        var hdr = root.Element(N + "GrpHdr")!;
        Assert.Equal("2", hdr.Element(N + "NbOfTxs")!.Value);
        Assert.Equal("17500000", hdr.Element(N + "CtrlSum")!.Value);
        Assert.Equal("Cong ty TNHH Dong A", hdr.Element(N + "InitgPty")!.Element(N + "Nm")!.Value);
        var pmt = root.Element(N + "PmtInf")!;
        Assert.Equal(["PmtInfId", "PmtMtd", "BtchBookg", "NbOfTxs", "CtrlSum", "ReqdExctnDt", "Dbtr", "DbtrAcct", "DbtrAgt", "ChrgBr", "CdtTrfTxInf", "CdtTrfTxInf"],
            pmt.Elements().Select(e => e.Name.LocalName));
        Assert.Equal("2026-12-11", pmt.Element(N + "ReqdExctnDt")!.Value);
        Assert.Equal("00110023456", pmt.Element(N + "DbtrAcct")!.Descendants(N + "Id").Last().Value);
        var tx = pmt.Elements(N + "CdtTrfTxInf").ToList();
        Assert.Equal(["PmtId", "Amt", "CdtrAgt", "Cdtr", "CdtrAcct", "RmtInf"], tx[0].Elements().Select(e => e.Name.LocalName));
        Assert.Equal("BN26120001", tx[0].Element(N + "PmtId")!.Element(N + "EndToEndId")!.Value);
        Assert.Equal("15000000", tx[0].Element(N + "Amt")!.Element(N + "InstdAmt")!.Value);
        Assert.Equal("VND", tx[0].Element(N + "Amt")!.Element(N + "InstdAmt")!.Attribute("Ccy")!.Value);
        Assert.Equal("Cong ty Co phan Hoa Binh", tx[0].Element(N + "Cdtr")!.Element(N + "Nm")!.Value);
        Assert.Equal("190345678901", tx[0].Element(N + "CdtrAcct")!.Descendants(N + "Id").Last().Value);
        Assert.Equal("Techcombank", tx[0].Element(N + "CdtrAgt")!.Descendants(N + "Nm").Single().Value);
        Assert.Equal("BIDVVNVX", tx[1].Element(N + "CdtrAgt")!.Descendants(N + "BIC").Single().Value);
        Assert.Null(tx[1].Element(N + "RmtInf"));
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", xml, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Foreign_currency_amount_has_two_decimals()
    {
        var xml = Pain001.Build("PO1-2", DateTime.Now, DateTime.Today, Me with { Currency = "USD" }, [new("BN1", 1234.5m, "ACME", "12345", "HSBC", null, null)], 2);
        Assert.Contains(">1234.50</InstdAmt>", xml);
    }

    [Theory]
    [InlineData("Phiếu chi số 1 — trả tiền @ HĐ #12", 140, "Phieu chi so 1 tra tien HD 12")]
    [InlineData("ĐẶNG THỊ Ánh", 140, "DANG THI Anh")]
    [InlineData("abcdefghij", 5, "abcde")]
    public void Latin_strips_diacritics_and_non_swift_characters(string s, int max, string expected) => Assert.Equal(expected, Pain001.Latin(s, max));

    [Fact]
    public void Problems_block_export()
    {
        Assert.Null(Pain001.Problem(new("BN1", 100, "A", "12345", "VCB", null, null), 0));
        Assert.Contains("số tài khoản", Pain001.Problem(new("BN1", 100, "A", "", "VCB", null, null), 0));
        Assert.Contains("tên ngân hàng", Pain001.Problem(new("BN1", 100, "A", "12345", null, null, null), 0));
        Assert.Contains("số lẻ", Pain001.Problem(new("BN1", 100.5m, "A", "12345", "VCB", null, null), 0));
        Assert.Contains("lớn hơn 0", Pain001.Problem(new("BN1", 0, "A", "12345", "VCB", null, null), 0));
    }

    [Fact]
    public void Statement_line_matches_payment_order_by_end_to_end_id_before_amount_and_date()
    {
        // Hai chứng từ cùng số tiền: BN2 cùng ngày sao kê, BN1 trước 10 ngày nhưng đúng EndToEndId → khớp BN1; dòng còn lại khớp BN2 theo ngày.
        BankRecon.BookEntry[] book = [new(1, new DateTime(2026, 12, 1), -5_000_000, "BN26120001", null, "A"), new(2, new DateTime(2026, 12, 11), -5_000_000, "BN26120002", null, "B")];
        BankRecon.StatementLine[] lines = [new(10, new DateTime(2026, 12, 11), -5_000_000, "CK", "FT2634500001", "BN26120001"),
                                           new(11, new DateTime(2026, 12, 11), -5_000_000, "CK", "FT2634500002", null)];
        var m = BankRecon.AutoMatch(lines, book, refs: new Dictionary<long, string> { [1] = "BN26120001", [2] = "BN26120002" });
        Assert.Contains(m, x => x.LineId == 10 && x.VoucherId == 1 && x.DayGap == 10);
        Assert.Contains(m, x => x.LineId == 11 && x.VoucherId == 2);
        // Không có refs: chỉ theo ngày (BN1 lệch 10 ngày > 5 → không khớp).
        Assert.Single(BankRecon.AutoMatch(lines, book));
    }
}
