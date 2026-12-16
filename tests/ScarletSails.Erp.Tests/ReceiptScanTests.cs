using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Dựng lại phiếu nhập kho từ các chữ có vị trí, đọc số viết tay kiểu Việt Nam, đọc trả lời của AI (247).</summary>
public class ReceiptScanTests
{
    /// <summary>Mỗi dòng: y, rồi các cặp (x, chữ). Chữ rộng 10 điểm mỗi ký tự.</summary>
    private static List<ScanWord> Page(params (double Y, (double X, string T)[] W)[] rows)
        => rows.SelectMany(r => r.W.SelectMany(w =>
        {
            var x = w.X;
            return w.T.Split(' ').Select(t => { var o = new ScanWord(t, x, r.Y, t.Length * 10, 20); x += t.Length * 10 + 6; return o; }).ToList();
        })).ToList();

    private static List<ScanWord> Form(params (double Y, (double X, string T)[] W)[] body) =>
    [
        .. Page((10, [(20, "Đơn vị: Công ty CP Nhận Hàng"), (900, "Mẫu số 01 - VT")]), (50, [(400, "PHIẾU NHẬP KHO")]), (80, [(400, "Ngày 05 tháng 03 năm 2026")]),
            (110, [(450, "Số:PNK015"), (900, "Có: 331")]), (140, [(20, "Họ và tên người giao: Nguyễn Văn Bình")]),
            (170, [(20, "Đơn vị bán: Công ty Minh Long"), (800, "Mã số thuế: 0109999999")]), (200, [(20, "Nhập tại kho: Kho chính")]),
            (240, [(20, "STT"), (150, "Tên, nhãn hiệu, quy cách"), (500, "Mã số"), (620, "Đơn vị"), (740, "Số lượng"), (900, "Đơn giá"), (1040, "Thành tiền")]),
            (268, [(150, "dụng cụ, sản phẩm"), (620, "tính"), (700, "Theo"), (800, "Thực")]), (292, [(690, "chứng từ"), (800, "nhập")]),
            (320, [(25, "A"), (250, "B"), (520, "C"), (640, "D"), (720, "1"), (820, "2"), (930, "3"), (1080, "4")])),
        .. Page(body),
        .. Page((600, [(20, "Số chứng từ gốc kèm theo: 01")]), (640, [(20, "Người lập phiếu"), (300, "Người giao hàng"), (600, "Thủ kho")])),
    ];

    [Fact]
    public void Mau_01_VT_lay_cot_thuc_nhap()
    {
        var d = ReceiptScanParser.Parse(Form(
            (350, [(25, "1"), (70, "Bàn gỗ làm việc"), (500, "BAN01"), (630, "Cái"), (720, "10"), (820, "8"), (880, "1.250.000"), (1040, "10.000.000")]),
            (380, [(25, "2"), (70, "Ghế"), (500, "GHE02"), (630, "Cái"), (720, "20"), (820, "20"), (890, "480.000"), (1040, "9.600.000")]),
            (410, [(200, "Cộng"), (1040, "19.600.000")])));
        Assert.Equal(("PNK015", new DateTime(2026, 3, 5), "Nguyễn Văn Bình", "Công ty Minh Long", "0109999999", "Kho chính", "331"),
            (d.DocNo, d.DocDate, d.Deliverer, d.PartnerName, d.PartnerTax, d.WarehouseText, d.CreditAccount));
        Assert.Equal(2, d.Lines.Count);
        Assert.Equal(("Bàn gỗ làm việc", "BAN01", "Cái", 10m, 8m, 1_250_000m, 10_000_000m),
            (d.Lines[0].Name, d.Lines[0].Code, d.Lines[0].Unit, d.Lines[0].QtyDoc, d.Lines[0].Quantity, d.Lines[0].Price, d.Lines[0].Amount));
        Assert.Equal((19_600_000m, 0, 0), (d.Total, d.Unsure.Count, d.Lines[0].Unsure.Count));
    }

    [Fact]
    public void Ten_hang_xuong_dong_ghep_vao_dong_gan_nhat()
    {
        var d = ReceiptScanParser.Parse(Form(
            (350, [(25, "1"), (70, "Máy in đa năng"), (500, "M1"), (630, "Cái"), (820, "1"), (880, "1.000.000"), (1040, "1.000.000")]),
            (374, [(70, "khổ A4")]),
            (430, [(25, "2"), (70, "Giấy"), (500, "G1"), (630, "Ram"), (820, "5"), (890, "70.000"), (1040, "350.000")])));
        Assert.Equal(["Máy in đa năng khổ A4", "Giấy"], d.Lines.Select(l => l.Name));
        Assert.Null(d.Lines[0].QtyDoc);
    }

    [Fact]
    public void Phieu_mot_dong_so_can_phai_lech_tieu_de_khong_dinh_sang_cot_ben()
    {
        // Vị trí thật của một ảnh đã đọc sai: "8" gần tiêu đề Đơn giá hơn tiêu đề Thực nhập.
        ScanWord W(string t, double x, double y, double w) => new(t, x, y, w, 24);
        var d = ReceiptScanParser.Parse([W("STT", 159, 728, 60), W("Tên", 342, 728, 60), W("Mã", 1204, 728, 50), W("số", 1269, 728, 35), W("tính", 1445, 728, 50), W("Theo", 1636, 728, 64), W("Thực", 1842, 728, 64),
            W("Đơn", 2043, 728, 60), W("giá", 2121, 728, 36), W("Thành", 2271, 728, 85), W("tiền", 2386, 728, 50), W("chứng", 1605, 770, 90), W("từ", 1713, 770, 25), W("nhập", 1844, 770, 66),
            W("1", 188, 915, 10), W("Bàn", 267, 915, 50), W("BAN01", 1183, 915, 110), W("Cái", 1447, 915, 50), W("10", 1725, 915, 32), W("8", 1952, 915, 15), W("1.250.000", 2035, 915, 135), W("10.000.000", 2280, 915, 152)]);
        Assert.Equal((10m, 8m, 1_250_000m, 10_000_000m, 0), (d.Lines[0].QtyDoc, d.Lines[0].Quantity, d.Lines[0].Price, d.Lines[0].Amount, d.Lines[0].Unsure.Count));
    }

    [Fact]
    public void Mat_tieu_de_thi_dung_hang_ky_hieu_cot()
    {
        var words = Form((350, [(25, "1"), (70, "Bàn"), (500, "B1"), (630, "Cái"), (720, "10"), (820, "8"), (880, "1.000.000"), (1040, "8.000.000")]), (380, [(200, "Cộng"), (1040, "8.000.000")]));
        var d = ReceiptScanParser.Parse(words.Where(w => w.Y is < 240 or > 300));
        Assert.Equal((8m, 1_000_000m, "Bàn", 0), (d.Lines.Single().Quantity, d.Lines[0].Price, d.Lines[0].Name, d.Unsure.Count));
    }

    [Fact]
    public void Doc_sot_dong_thi_bao()
    {
        // Dòng 2 mất hết số liệu; "3:" là số thứ tự dính vết bẩn, không phải nhãn; không có dòng Cộng.
        var d = ReceiptScanParser.Parse(Form(
            (350, [(25, "1"), (70, "Bàn"), (500, "B1"), (630, "Cái"), (820, "8"), (880, "1.000.000"), (1040, "8.000.000")]), (390, [(25, "2"), (70, "Ghế")]),
            (430, [(25, "3:"), (70, "Tủ"), (500, "T1"), (630, "Cái"), (820, "1"), (880, "2.000.000"), (1040, "2.000.000")])));
        Assert.Equal(["Bàn", "Ghế", "Tủ"], d.Lines.Select(l => l.Name));
        Assert.Contains("quantity", d.Lines[1].Unsure);
        Assert.Contains("lines", d.Unsure);
        d = ReceiptScanParser.Parse(Form((350, [(25, "4"), (70, "Bàn"), (500, "B1"), (630, "Cái"), (820, "8"), (880, "1.000.000"), (1040, "8.000.000")]), (380, [(200, "Cộng"), (1040, "8.000.000")])));
        Assert.Contains("lines", d.Unsure);
    }

    [Fact]
    public void Tong_khong_khop_va_phep_nhan_khong_khop_thi_danh_dau()
    {
        var d = ReceiptScanParser.Parse(Form(
            (350, [(25, "1"), (70, "Bàn"), (500, "B1"), (630, "Cái"), (820, "8"), (880, "1.000.000"), (1040, "7.000.000")]), (380, [(200, "Cộng"), (1040, "9.000.000")])));
        Assert.Contains("total", d.Unsure);
        Assert.Equal(["quantity", "price", "amount"], d.Lines[0].Unsure);
    }

    [Fact]
    public void Khong_co_bang_thi_khong_bia_dong_hang()
        => Assert.Empty(ReceiptScanParser.Parse(Page((10, [(10, "Giấy đề nghị thanh toán")]), (40, [(10, "Số: 15"), (300, "Số tiền: 5.000.000")]))).Lines);

    [Theory]
    [InlineData("1.250.000", new[] { 1250000.0 })]
    [InlineData("1,250,000", new[] { 1250000.0 })]
    [InlineData("1.250.000,50", new[] { 1250000.5 })]
    [InlineData("12.500", new[] { 12500.0, 12.5 })]
    [InlineData("2,5", new[] { 2.5 })]
    [InlineData("0,250", new[] { 0.25 })]
    [InlineData("1O", new[] { 10.0 })]
    [InlineData("Cái", new double[0])]
    [InlineData("12a", new double[0])]
    public void Doc_so(string text, double[] expect) => Assert.Equal(expect.Select(x => (decimal)x), ReceiptScanParser.Numbers(text));

    [Fact]
    public void Phep_nhan_chon_dung_cach_doc_so()
    {
        var l = new ScanLine();
        ReceiptScanParser.Reconcile(l, ReceiptScanParser.Numbers("1,250"), ReceiptScanParser.Numbers("20.000"), ReceiptScanParser.Numbers("25.000"), 40);
        Assert.Equal((1.25m, 20000m, "quantity,price"), (l.Quantity, l.Price, string.Join(',', l.Unsure)));   // hai cách đọc đều khớp → soát lại
        l = new ScanLine();
        ReceiptScanParser.Reconcile(l, ReceiptScanParser.Numbers("8"), ReceiptScanParser.Numbers("1.250.000"), ReceiptScanParser.Numbers("10.000.000"), 40);
        Assert.Equal((8m, 1_250_000m, 0), (l.Quantity, l.Price, l.Unsure.Count));
    }

    [Fact]
    public void Tra_loi_AI()
    {
        var d = ReceiptScanParser.FromAi("""
            ```json
            {"doc_no":"12","doc_date":"2026-03-05","partner_name":null,"total":300,"unsure":["doc_no","x"],"lines":[
              {"name":"Xi măng","unit":"Bao","quantity":3,"price":100,"amount":300,"unsure":["name"]},{"name":"Cát","quantity":2,"price":50,"amount":90},{"name":null,"code":null,"quantity":null}]}
            ```
            """)!;
        Assert.Equal(("12", 2, "doc_no,total"), (d.DocNo, d.Lines.Count, string.Join(',', d.Unsure)));
        Assert.Equal(["name"], d.Lines[0].Unsure);
        Assert.Equal(["quantity", "price", "amount"], d.Lines[1].Unsure);
        Assert.Null(ReceiptScanParser.FromAi("Tôi không đọc được ảnh."));
        Assert.Null(ReceiptScanParser.FromAi("{\"doc_no\": 1}"));
    }

    [Fact]
    public void Goi_y_ma_gan_giong_khi_doc_sai_ky_tu()
    {
        var m = new InvoiceItemMatch([new(1, "BAN01", "Bàn gỗ làm việc", "goods"), new(2, "GHE02", "Ghế xoay văn phòng", "goods"), new(3, "ZZ9", "Dây điện", "goods")]);
        Assert.Equal("BAN01", m.Suggest("BANOI", null)[0].Code);
        Assert.Equal("GHE02", m.Suggest(null, "Ghé xoay van phong")[0].Code);
        Assert.Empty(m.Suggest("QQ777", "Máy bơm nước"));
    }
}
