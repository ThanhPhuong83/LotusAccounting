using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class EInvoiceReaderTests
{
    internal const string Sample = """
        <?xml version="1.0" encoding="UTF-8"?>
        <HDon>
          <DLHDon Id="data">
            <TTChung><PBan>2.0.0</PBan><KHMSHDon>1</KHMSHDon><KHHDon>C26TAB</KHHDon><SHDon>123</SHDon><NLap>2026-03-15</NLap>
              <DVTTe>VND</DVTTe><TGia>1</TGia><HTTToan>TM/CK</HTTToan></TTChung>
            <NDHDon>
              <NBan><Ten>CÔNG TY TNHH THIẾT BỊ A</Ten><MST>0109876543</MST><DChi>Hà Nội</DChi></NBan>
              <NMua><Ten>Đơn vị mua</Ten><MST>0101112223</MST></NMua>
              <DSHHDVu>
                <HHDVu><TChat>1</TChat><STT>1</STT><MHHDVu>MAYIN01</MHHDVu><THHDVu>Máy in laser</THHDVu><DVTinh>Cái</DVTinh><SLuong>2</SLuong><DGia>5000000</DGia>
                  <TLCKhau>0</TLCKhau><STCKhau>0</STCKhau><ThTien>10000000</ThTien><TSuat>10%</TSuat></HHDVu>
                <HHDVu><TChat>1</TChat><STT>2</STT><THHDVu>Mực in</THHDVu><DVTinh>Hộp</DVTinh><SLuong>4</SLuong><DGia>500000</DGia>
                  <TLCKhau>0</TLCKhau><STCKhau>0</STCKhau><ThTien>2000000</ThTien><TSuat>10%</TSuat></HHDVu>
                <HHDVu><TChat>1</TChat><STT>3</STT><THHDVu>Phí vận chuyển</THHDVu><DVTinh>Lần</DVTinh><SLuong>1</SLuong><DGia>300000</DGia>
                  <ThTien>300000</ThTien><TSuat>8%</TSuat></HHDVu>
                <HHDVu><TChat>2</TChat><STT>4</STT><THHDVu>Giấy in tặng kèm</THHDVu><SLuong>1</SLuong><DGia>0</DGia><ThTien>0</ThTien><TSuat>10%</TSuat></HHDVu>
                <HHDVu><TChat>3</TChat><STT>5</STT><THHDVu>Chiết khấu thương mại</THHDVu><ThTien>600000</ThTien><TSuat>10%</TSuat></HHDVu>
                <HHDVu><TChat>1</TChat><STT>6</STT><THHDVu>Sách hướng dẫn</THHDVu><SLuong>1</SLuong><DGia>100000</DGia><ThTien>100000</ThTien><TSuat>KCT</TSuat></HHDVu>
              </DSHHDVu>
              <TToan><TgTCThue>11800000</TgTCThue><TgTThue>1164000</TgTThue><TgTTTBSo>12964000</TgTTTBSo></TToan>
            </NDHDon>
          </DLHDon>
          <MCCQT>00ABCDEF1234567890</MCCQT>
        </HDon>
        """;

    [Fact]
    public void Reads_header_seller_and_totals()
    {
        var inv = EInvoiceReader.Parse(Sample);
        Assert.Equal(("1", "C26TAB", "123", new DateTime(2026, 3, 15)), (inv.TemplateCode, inv.Series, inv.Number, inv.Date!.Value));
        Assert.Equal(("CÔNG TY TNHH THIẾT BỊ A", "0109876543", "0101112223"), (inv.SellerName, inv.SellerTaxCode, inv.BuyerTaxCode));
        Assert.Equal((11_800_000m, 1_164_000m, 12_964_000m, "00ABCDEF1234567890"), (inv.TotalNet, inv.TotalVat, inv.TotalPayment, inv.AuthorityCode));
    }

    [Fact]
    public void Commercial_discount_is_spread_over_lines_with_the_same_rate_and_promo_lines_are_skipped()
    {
        var inv = EInvoiceReader.Parse(Sample);
        Assert.Equal(new[] { 1, 2, 3, 6 }, inv.Lines.Select(l => l.Stt));
        // 600.000 chiết khấu (10%) chia theo 10 tr : 2 tr → 500.000 và 100.000
        Assert.Equal((500_000m, 9_500_000m), (inv.Lines[0].Discount, inv.Lines[0].Amount));
        Assert.Equal((100_000m, 1_900_000m), (inv.Lines[1].Discount, inv.Lines[1].Amount));
        Assert.Equal((8m, (decimal?)null), (inv.Lines[2].VatRate!.Value, inv.Lines[3].VatRate));
        Assert.Equal(11_800_000m, inv.Lines.Sum(l => l.Amount));
        Assert.Contains(inv.Warnings, w => w.Contains("khuyến mại"));
        Assert.Contains(inv.Warnings, w => w.Contains("chiết khấu thương mại 600.000"));
    }

    [Fact]
    public void Rates_and_service_guess()
    {
        Assert.Equal(10m, EInvoiceReader.Rate("10%"));
        Assert.Equal(3.5m, EInvoiceReader.Rate("KHAC:3,5%"));
        Assert.Null(EInvoiceReader.Rate("KKKNT"));
        var inv = EInvoiceReader.Parse(Sample);
        Assert.True(EInvoiceReader.LooksLikeService(inv.Lines[2]));
        Assert.False(EInvoiceReader.LooksLikeService(inv.Lines[0]));
    }

    [Fact]
    public void Not_an_einvoice_is_rejected()
    {
        Assert.Throws<ErpException>(() => EInvoiceReader.Parse("<abc/>"));
        Assert.Throws<ErpException>(() => EInvoiceReader.Parse("khong phai xml"));
    }
}
