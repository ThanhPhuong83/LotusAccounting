using ClosedXML.Excel;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một chứng từ trừ lương hoàn ứng tạm ứng (Nợ 334x / Có 141x, đã ghi sổ, chưa huỷ) của nhân viên.</summary>
public sealed record PayrollDeductionDoc(int PartnerId, string Code, string Name, long VoucherId, string VoucherNo, DateTime Date, decimal Amount,
    string? Description);

/// <summary>Khoản trừ lương của một nhân viên trong tháng (gộp các chứng từ) — một dòng "gán khấu trừ" bên HRM.</summary>
public sealed record PayrollDeductionRow(int PartnerId, string Code, string Name, decimal Amount, IReadOnlyList<PayrollDeductionDoc> Docs, string Remark);

/// <summary>
/// Chuyển khoản trừ lương hoàn ứng sang bảng lương HRM: gộp theo nhân viên × tháng, xuất tệp Excel đúng mẫu nhập "gán khấu trừ" của HRM
/// (Mã NV, Mã khấu trừ, Số tiền, Từ ngày – Đến ngày = đầu – cuối tháng). HRM ghi đè theo (nhân viên, mã khấu trừ, từ ngày) nên xuất lại cả tháng
/// sau khi có thêm chứng từ không bị cộng trùng. Mã nhân viên HRM = mã đối tượng nhân viên ở ERP.
/// </summary>
public static class AdvancePayroll
{
    public static readonly string[] HrmHeaders =
        ["Mã NV *", "Họ tên", "Phòng ban", "Chức vụ", "Mã khấu trừ *", "Tên khấu trừ", "Số tiền *", "Từ ngày *", "Đến ngày", "Ghi chú"];

    public static (DateTime From, DateTime To) Month(int year, int month)
    {
        if (year is < 2000 or > 2100 || month is < 1 or > 12) throw new ErpException("Tháng không hợp lệ.");
        var from = new DateTime(year, month, 1);
        return (from, from.AddMonths(1).AddDays(-1));
    }

    /// <summary>Gộp theo nhân viên (xếp theo mã), bỏ người có tổng ≤ 0; ghi chú liệt kê số chứng từ (tối đa 500 ký tự).</summary>
    public static List<PayrollDeductionRow> Rows(IEnumerable<PayrollDeductionDoc> docs, int year, int month)
        => docs.GroupBy(d => d.PartnerId)
            .Select(g =>
            {
                var list = g.OrderBy(d => d.Date).ThenBy(d => d.VoucherNo, StringComparer.Ordinal).ToList();
                var remark = $"Hoàn ứng tạm ứng {month:00}/{year}: " + string.Join(", ", list.Select(d => d.VoucherNo));
                return new PayrollDeductionRow(g.Key, list[0].Code, list[0].Name, list.Sum(d => d.Amount), list,
                    remark.Length <= 500 ? remark : remark[..497] + "...");
            })
            .Where(r => r.Amount > 0)
            .OrderBy(r => r.Code, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Mã khoản khấu trừ bên HRM (danh mục khấu trừ của HRM) — bắt buộc, tối đa 50 ký tự.</summary>
    public static string DeductionCode(string? code)
    {
        var c = (code ?? "").Trim();
        if (c.Length == 0) throw new ErpException("Nhập mã khoản khấu trừ trong danh mục khấu trừ của HRM (ví dụ khoản \"Hoàn ứng tạm ứng\").");
        if (c.Length > 50) throw new ErpException("Mã khấu trừ tối đa 50 ký tự.");
        return c;
    }

    /// <summary>
    /// Tệp nhập "gán khấu trừ" của HRM: dòng 1 tiêu đề, dòng 2 ghi tổng (trên đầu cột — HRM đọc mọi dòng dưới đầu cột là dữ liệu), dòng 3 đầu cột,
    /// từ dòng 4 mỗi nhân viên một dòng; ngày là ô kiểu ngày dd/MM/yyyy.
    /// </summary>
    public static byte[] HrmWorkbook(IReadOnlyList<PayrollDeductionRow> rows, int year, int month, string deductionCode, string? deductionName, string? companyName)
    {
        var (from, to) = Month(year, month);
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Assignments");
        var n = HrmHeaders.Length;
        ws.Cell(1, 1).SetValue($"Gán khấu trừ — hoàn ứng tạm ứng tháng {month:00}/{year}");
        ws.Range(1, 1, 1, n).Merge().Style.Font.SetBold().Font.SetFontSize(14).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        ws.Cell(2, 1).SetValue($"{companyName} · {rows.Count} nhân viên · tổng {Pdf.Money(rows.Sum(r => r.Amount))} đ — nhập ở HRM: Thiết lập lương › Gán khấu trừ › Nhập Excel");
        ws.Range(2, 1, 2, n).Merge().Style.Font.SetItalic();
        for (var c = 0; c < n; c++)
            ws.Cell(3, c + 1).SetValue(HrmHeaders[c]).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#E8EFE4"));
        var r = 4;
        foreach (var x in rows)
        {
            ws.Cell(r, 1).SetValue(x.Code);
            ws.Cell(r, 2).SetValue(x.Name);
            ws.Cell(r, 5).SetValue(deductionCode);
            if (!string.IsNullOrWhiteSpace(deductionName)) ws.Cell(r, 6).SetValue(deductionName.Trim());
            ws.Cell(r, 7).SetValue(x.Amount).Style.NumberFormat.SetFormat("#,##0");
            ws.Cell(r, 8).SetValue(from).Style.DateFormat.SetFormat("dd/MM/yyyy");
            ws.Cell(r, 9).SetValue(to).Style.DateFormat.SetFormat("dd/MM/yyyy");
            ws.Cell(r, 10).SetValue(x.Remark);
            r++;
        }
        ws.SheetView.FreezeRows(3);
        ws.Columns(1, n).AdjustToContents(3, Math.Max(3, r - 1), 8, 60);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
