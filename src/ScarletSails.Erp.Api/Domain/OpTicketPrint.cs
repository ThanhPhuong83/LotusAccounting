using MigraDoc.DocumentObjectModel;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <param name="Qr">Ảnh PNG mã QR của <paramref name="Code"/>.</param>
public sealed record OpTicket(string Code, byte[] Qr, int Seq, string Name, string Center, string ItemCode, string ItemName, string Unit, decimal Quantity, bool QcRequired);

/// <summary>Phiếu công đoạn có mã QR (274): đi kèm hàng trên chuyền, trạm quét để bắt đầu công đoạn.</summary>
public static partial class VoucherPrint
{
    public static byte[] OpTickets(string orderCode, DateTime? due, List<OpTicket> tickets)
    {
        var doc = Pdf.NewDocument($"Phiếu công đoạn {orderCode}");
        var sec = Page(doc, 210, 297);
        var t = sec.AddTable();
        t.Borders.Width = 0.5;
        foreach (var w in new[] { 40d, 150d }) t.AddColumn(Unit.FromMillimeter(w));
        foreach (var k in tickets)
        {
            var r = t.AddRow();
            r.Height = Unit.FromMillimeter(42);
            r.KeepWith = 0;
            var img = r.Cells[0].AddImage("base64:" + Convert.ToBase64String(k.Qr));
            img.Width = Unit.FromMillimeter(36);
            img.LockAspectRatio = true;
            var c = r.Cells[1];
            var h = c.AddParagraph($"Lệnh {orderCode} · công đoạn {k.Seq}: {k.Name}");
            h.Format.Font.Size = 13;
            h.Format.Font.Bold = true;
            c.AddParagraph($"{k.ItemCode} {k.ItemName}").Format.Font.Size = 11;
            c.AddParagraph($"Số lượng {Qty(k.Quantity)} {k.Unit} · trung tâm {k.Center}{(due is DateTime d ? $" · hạn {d:dd'/'MM'/'yyyy}" : "")}").Format.Font.Size = 10;
            if (k.QcRequired) c.AddParagraph("Phải kiểm đạt mới chuyển công đoạn sau").Format.Font.Italic = true;
            var code = c.AddParagraph(k.Code);
            code.Format.Font.Size = 8;
            code.Format.SpaceBefore = Unit.FromPoint(4);
        }
        return Pdf.Render(doc);
    }
}

/// <summary>Nhãn khuôn (280): mã QR "KH:mã" để quét khi lắp ở trạm, tên, số sản phẩm mỗi lần dập, tuổi thọ, số lần đã dập lúc in.</summary>
public sealed record MoldLabel(string Code, byte[] Qr, string Name, decimal Cavities, decimal? Life, decimal Shots);

public static partial class VoucherPrint
{
    public static byte[] MoldLabels(List<MoldLabel> labels)
    {
        var doc = Pdf.NewDocument("Nhãn khuôn");
        var sec = Page(doc, 210, 297);
        var t = sec.AddTable();
        t.Borders.Width = 0.5;
        foreach (var w in new[] { 30d, 65d, 30d, 65d }) t.AddColumn(Unit.FromMillimeter(w));
        for (var i = 0; i < labels.Count; i += 2)
        {
            var r = t.AddRow();
            r.Height = Unit.FromMillimeter(34);
            for (var j = 0; j < 2 && i + j < labels.Count; j++)
            {
                var k = labels[i + j];
                var img = r.Cells[j * 2].AddImage("base64:" + Convert.ToBase64String(k.Qr));
                img.Width = Unit.FromMillimeter(28);
                img.LockAspectRatio = true;
                var c = r.Cells[j * 2 + 1];
                var h = c.AddParagraph(k.Code);
                h.Format.Font.Size = 14;
                h.Format.Font.Bold = true;
                c.AddParagraph(k.Name).Format.Font.Size = 10;
                c.AddParagraph($"{Qty(k.Cavities)} sản phẩm / lần dập").Format.Font.Size = 9;
                c.AddParagraph(k.Life is decimal l ? $"Tuổi thọ {Qty(l)} lần · đã dập {Qty(k.Shots)}" : $"Đã dập {Qty(k.Shots)} lần").Format.Font.Size = 9;
                c.AddParagraph($"Quét KH:{k.Code} khi lắp").Format.Font.Size = 7;
            }
        }
        return Pdf.Render(doc);
    }
}
