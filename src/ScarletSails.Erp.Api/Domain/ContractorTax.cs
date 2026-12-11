using MigraDoc.DocumentObjectModel;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Thuế nhà thầu nước ngoài theo phương pháp trực tiếp (bên Việt Nam khấu trừ, nộp thay): thuế GTGT = doanh thu tính thuế GTGT × tỷ lệ % GTGT trên doanh thu,
/// thuế TNDN = doanh thu tính thuế TNDN × tỷ lệ % TNDN theo ngành nghề.
/// <list type="bullet">
/// <item>Giá đã gồm thuế (gross — nhà thầu chịu thuế): doanh thu tính GTGT = số tiền hợp đồng; doanh thu tính TNDN = số tiền − thuế GTGT; nhà thầu nhận
/// số tiền − GTGT − TNDN.</item>
/// <item>Giá nhà thầu thực nhận (net — bên Việt Nam chịu thuế): doanh thu tính TNDN = số thực nhận / (1 − tỷ lệ TNDN); doanh thu tính GTGT = doanh thu
/// tính TNDN / (1 − tỷ lệ GTGT); nhà thầu nhận đúng số thực nhận.</item>
/// </list>
/// </summary>
public static class ContractorTax
{
    public sealed record BusinessType(string Code, string Name, decimal VatRate, decimal CitRate, string? Note = null);

    /// <summary>Tỷ lệ % theo ngành nghề (thông tư hướng dẫn thuế nhà thầu) — người dùng sửa được khi hợp đồng có trường hợp riêng.</summary>
    public static readonly BusinessType[] Types =
    [
        new("service", "Dịch vụ, cho thuê máy móc thiết bị, bảo hiểm", 5, 5),
        new("hotel", "Dịch vụ quản lý nhà hàng, khách sạn, casino", 5, 10),
        new("construction", "Xây dựng, lắp đặt không bao thầu nguyên vật liệu, máy móc, thiết bị", 5, 2),
        new("construction_mat", "Xây dựng, lắp đặt có bao thầu nguyên vật liệu, máy móc, thiết bị", 3, 2),
        new("production", "Sản xuất, vận tải, dịch vụ gắn với hàng hoá", 3, 2),
        new("trade", "Phân phối, cung cấp hàng hoá tại Việt Nam", 0, 1, "Thuế GTGT đã nộp ở khâu nhập khẩu"),
        new("royalty", "Tiền bản quyền", 0, 10, "Chuyển giao công nghệ, quyền sở hữu trí tuệ, phần mềm thường không chịu thuế GTGT"),
        new("interest", "Lãi tiền vay", 0, 5, "Lãi tiền vay không chịu thuế GTGT"),
        new("lease_vessel", "Cho thuê tàu bay, động cơ, phụ tùng tàu bay, tàu biển", 0, 2),
        new("securities", "Tái bảo hiểm ra nước ngoài, chuyển nhượng chứng khoán", 0, 0.1m),
        new("other", "Hoạt động kinh doanh khác", 2, 2),
    ];

    public sealed record Result(decimal VatRevenue, decimal Vat, decimal CitRevenue, decimal Cit, decimal NetPayable);

    public static Result Compute(string method, decimal amount, decimal vatRate, decimal citRate)
    {
        if (amount <= 0) throw new ErpException("Số tiền phải lớn hơn 0.");
        if (vatRate is < 0 or >= 100 || citRate is < 0 or >= 100) throw new ErpException("Tỷ lệ % phải từ 0 đến dưới 100.");
        static decimal R(decimal x) => decimal.Round(x, 0, MidpointRounding.AwayFromZero);
        amount = R(amount);
        if (method == "gross")
        {
            var vat = R(amount * vatRate / 100);
            var cit = R((amount - vat) * citRate / 100);
            return new(amount, vat, amount - vat, cit, amount - vat - cit);
        }
        if (method != "net") throw new ErpException("Cách tính phải là gross (giá đã gồm thuế) hoặc net (giá nhà thầu thực nhận).");
        var citRevenue = R(amount / (1 - citRate / 100));
        var vatRevenue = R(citRevenue / (1 - vatRate / 100));
        return new(vatRevenue, vatRevenue - citRevenue, citRevenue, citRevenue - amount, amount);
    }

    public sealed record Accounts(string Expense, string Payable, string Vat, string Cit, string? InputVat);

    /// <summary>Dòng bút toán theo nguyên tệ: số nguyên tệ và VNĐ cố định (thuế tính trên VNĐ quy đổi).</summary>
    public sealed record FcLine(string Debit, string Credit, decimal AmountFc, decimal AmountVnd, string Description, bool IsVat);

    /// <summary>
    /// Hợp đồng bằng ngoại tệ: VNĐ từng dòng như <see cref="Lines"/> (trên số VNĐ quy đổi); nguyên tệ dòng thuế = VNĐ / tỷ giá (2 số lẻ), dòng chi phí nhận
    /// phần còn lại để phải trả nhà thầu đúng nguyên tệ — giá gồm thuế: ghi Có 331 đúng số hợp đồng, còn phải trả = hợp đồng − thuế; giá thực nhận: còn phải
    /// trả đúng số nhà thầu thực nhận.
    /// </summary>
    public static List<FcLine> ForeignLines(string method, decimal amountFc, decimal rate, Result r, Accounts a, bool deferVat = false)
    {
        decimal Fc(decimal vnd) => decimal.Round(vnd / rate, 2, MidpointRounding.AwayFromZero);
        var vnd = Lines(r, a, deferVat);
        var vatFc = r.Vat > 0 ? Fc(r.Vat) : 0;
        var citFc = r.Cit > 0 ? Fc(r.Cit) : 0;
        var creditFc = method == "gross" ? amountFc : amountFc + vatFc + citFc;   // tổng ghi Có 331
        var inputVatFc = a.InputVat is not null && r.Vat > 0 ? vatFc : 0;
        return vnd.Select((l, i) =>
        {
            var fc = i == 0 ? creditFc - inputVatFc
                : l.IsVat ? inputVatFc
                : l.Credit == a.Vat ? vatFc
                : citFc;
            return new FcLine(l.Debit, l.Credit, fc, l.Amount, l.Description, l.IsVat);
        }).ToList();
    }

    /// <summary>Bút toán (VND): chi phí / tài sản theo giá chưa thuế GTGT (thuế GTGT nộp thay vào Nợ 133 nếu được khấu trừ, không thì vào chi phí)
    /// đối ứng phải trả nhà thầu; khấu trừ thuế GTGT, TNDN từ phải trả. <paramref name="deferVat"/> (115): khấu trừ khi đã nộp thuế — chưa ghi dòng Nợ 133
    /// (lập sau bằng chứng từ khấu trừ Nợ 133 / Có 331 khi có chứng từ nộp thuế).</summary>
    public static List<(string Debit, string Credit, decimal Amount, string Description, bool IsVat)> Lines(Result r, Accounts a, bool deferVat = false)
    {
        var list = new List<(string, string, decimal, string, bool)>();
        if (a.InputVat is not null && r.Vat > 0)
        {
            list.Add((a.Expense, a.Payable, r.VatRevenue - r.Vat, "Giá trị hợp đồng nhà thầu (chưa gồm thuế GTGT)", false));
            if (!deferVat) list.Add((a.InputVat, a.Payable, r.Vat, "Thuế GTGT nộp thay nhà thầu được khấu trừ", true));
        }
        else list.Add((a.Expense, a.Payable, r.VatRevenue, "Giá trị hợp đồng nhà thầu", false));
        if (r.Vat > 0) list.Add((a.Payable, a.Vat, r.Vat, "Thuế GTGT nhà thầu nước ngoài phải nộp thay", false));
        if (r.Cit > 0) list.Add((a.Payable, a.Cit, r.Cit, "Thuế TNDN nhà thầu nước ngoài phải nộp thay", false));
        return list;
    }
}

public sealed record ContractorDeclLine(string Contractor, string? TaxCode, string? ContractNo, string Business, decimal VatRevenue, decimal VatRate, decimal Vat,
    decimal CitRevenue, decimal CitRate, decimal Cit);

public static partial class VoucherPrint
{
    /// <summary>Tờ khai thuế nhà thầu nước ngoài (mẫu 01/NTNN) — bản nháp đối chiếu, A4 ngang.</summary>
    public static byte[] ContractorDeclaration(PrintCompany company, DateTime from, DateTime to, IReadOnlyList<ContractorDeclLine> lines)
    {
        var doc = Pdf.NewDocument("Tờ khai 01/NTNN");
        const double width = 277;
        var sec = Page(doc, 297, 210);
        Header(sec, company, width, "01/NTNN");
        var title = sec.AddParagraph("TỜ KHAI THUẾ NHÀ THẦU NƯỚC NGOÀI");
        title.Format.Alignment = ParagraphAlignment.Center;
        title.Format.Font.Size = 14;
        title.Format.Font.Bold = true;
        title.Format.SpaceBefore = Unit.FromPoint(8);
        var sub = sec.AddParagraph($"(Áp dụng cho bên Việt Nam khấu trừ và nộp thuế thay nhà thầu nước ngoài) — kỳ tính thuế từ {from:dd'/'MM'/'yyyy} đến {to:dd'/'MM'/'yyyy}");
        sub.Format.Alignment = ParagraphAlignment.Center;
        sub.Format.Font.Italic = true;
        sub.Format.SpaceAfter = Unit.FromPoint(6);
        Field(sec, "Người nộp thuế (bên Việt Nam khấu trừ, nộp thay)", company.Name ?? "", bold: true);
        Field(sec, "Mã số thuế", company.TaxCode ?? "");
        Field(sec, "Địa chỉ", company.Address ?? "");
        sec.AddParagraph().Format.SpaceAfter = Unit.FromPoint(3);

        var t = Grid(sec,
        [
            ("STT", 9, ParagraphAlignment.Center), ("Tên nhà thầu nước ngoài", 44, ParagraphAlignment.Left), ("MST nhà thầu (nếu có)", 24, ParagraphAlignment.Left),
            ("Số hợp đồng", 24, ParagraphAlignment.Left), ("Ngành nghề", 40, ParagraphAlignment.Left),
            ("Doanh thu tính thuế GTGT", 26, ParagraphAlignment.Right), ("Tỷ lệ % GTGT", 13, ParagraphAlignment.Right), ("Thuế GTGT phải nộp", 23, ParagraphAlignment.Right),
            ("Doanh thu tính thuế TNDN", 26, ParagraphAlignment.Right), ("Tỷ lệ % TNDN", 13, ParagraphAlignment.Right), ("Thuế TNDN phải nộp", 23, ParagraphAlignment.Right),
        ]);
        var no = 0;
        foreach (var l in lines)
        {
            var r = t.AddRow();
            r.Cells[0].AddParagraph((++no).ToString());
            r.Cells[1].AddParagraph(l.Contractor);
            r.Cells[2].AddParagraph(l.TaxCode ?? "");
            r.Cells[3].AddParagraph(l.ContractNo ?? "");
            r.Cells[4].AddParagraph(l.Business);
            r.Cells[5].AddParagraph(Pdf.Money(l.VatRevenue));
            r.Cells[6].AddParagraph(Pdf.Money(l.VatRate, 2));
            r.Cells[7].AddParagraph(Pdf.Money(l.Vat));
            r.Cells[8].AddParagraph(Pdf.Money(l.CitRevenue));
            r.Cells[9].AddParagraph(Pdf.Money(l.CitRate, 2));
            r.Cells[10].AddParagraph(Pdf.Money(l.Cit));
        }
        var tot = t.AddRow();
        tot.Format.Font.Bold = true;
        tot.Cells[0].MergeRight = 4;
        tot.Cells[0].AddParagraph("Tổng cộng");
        tot.Cells[5].AddParagraph(Pdf.Money(lines.Sum(x => x.VatRevenue)));
        tot.Cells[7].AddParagraph(Pdf.Money(lines.Sum(x => x.Vat)));
        tot.Cells[8].AddParagraph(Pdf.Money(lines.Sum(x => x.CitRevenue)));
        tot.Cells[10].AddParagraph(Pdf.Money(lines.Sum(x => x.Cit)));
        var sum = sec.AddParagraph($"Tổng số thuế phải nộp: {Pdf.Money(lines.Sum(x => x.Vat + x.Cit))} đồng (thuế GTGT {Pdf.Money(lines.Sum(x => x.Vat))}, thuế TNDN {Pdf.Money(lines.Sum(x => x.Cit))}).");
        sum.Format.SpaceBefore = Unit.FromPoint(4);
        sum.Format.Font.Bold = true;
        var note = sec.AddParagraph("Bản nháp để đối chiếu — nộp tờ khai chính thức qua phần mềm hỗ trợ kê khai của cơ quan thuế.");
        note.Format.Font.Italic = true;
        note.Format.Font.Size = 8;
        Signers(sec, width, DateTime.Today, [("NGƯỜI LẬP", null), ("KẾ TOÁN TRƯỞNG", company.ChiefAccountant), ("NGƯỜI ĐẠI DIỆN THEO PHÁP LUẬT", company.Director)]);
        return Pdf.Render(doc);
    }
}
