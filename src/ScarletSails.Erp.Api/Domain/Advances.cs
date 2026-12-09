using MigraDoc.DocumentObjectModel;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Một khoản tạm ứng còn phải hoàn ứng (theo tuổi nợ TK 141). <paramref name="Key"/>: "v{voucher_id}" chứng từ tạm ứng, "o{id}" hoá đơn / chứng từ
/// đầu kỳ, "r" số dư đầu kỳ chưa chi tiết. <paramref name="UsedBefore"/>: đã hoàn ứng một phần trước đó (tạm ứng các đợt trước chưa chi hết).
/// </summary>
public sealed record AdvanceOpen(string Key, long? VoucherId, int? OpeningInvoiceId, string DocNo, DateTime DocDate, DateTime DueDate, decimal Amount,
    decimal Remaining, bool UsedBefore);

/// <summary>
/// Một khoản đã chi trên giấy thanh toán tạm ứng: TK chi phí / tài sản, tiền chưa thuế, thuế GTGT (Nợ 1331). Hoá đơn (ký hiệu, số, ngày,
/// tên + MST người bán) ghi vào dòng thuế để bảng kê mua vào đứng đúng tên người bán thay vì tên nhân viên.
/// </summary>
public sealed record AdvanceExpense(string Account, decimal Amount, decimal? VatRate, decimal Vat, string? Description, int? JobId,
    string? InvoiceSeries = null, string? InvoiceNo = null, DateTime? InvoiceDate = null, string? InvoicePartnerName = null, string? InvoiceTaxCode = null);

/// <summary>Xử lý chênh lệch giữa số tạm ứng và số đã chi.</summary>
public enum AdvanceDiff
{
    /// <summary>Để lại: còn thừa thì vẫn theo dõi phải hoàn ứng, chi quá thì đơn vị còn nợ nhân viên (dư Có 141).</summary>
    Keep,
    /// <summary>Thu hồi phần chi không hết bằng phiếu thu / giấy báo có (Nợ 111 / 112 — Có 141).</summary>
    Refund,
    /// <summary>Trừ phần chi không hết vào lương (Nợ 3341 — Có 141).</summary>
    Payroll,
    /// <summary>Chi bù phần chi quá bằng phiếu chi / giấy báo nợ (Nợ 141 — Có 111 / 112).</summary>
    Pay,
}

/// <summary>
/// Kế hoạch lập chứng từ của giấy thanh toán tạm ứng: dòng phiếu kế toán chi phí (Có TK tạm ứng), chứng từ chênh lệch và số đối trừ đích danh
/// từng khoản tạm ứng. <see cref="MainLinks"/>: phiếu chi phí trả khoản tạm ứng nào bao nhiêu; <see cref="MainToPay"/>: phần phiếu chi phí trả cho
/// phiếu chi bù; <see cref="DiffLinks"/>: chứng từ thu hồi / trừ lương trả khoản tạm ứng nào.
/// </summary>
public sealed record AdvancePlan(decimal Target, decimal Spent, decimal Diff, AdvanceDiff DiffKind, decimal DiffAmount, List<VoucherLineInput> ExpenseLines,
    List<(AdvanceOpen Advance, decimal Amount)> MainLinks, decimal MainToPay, List<(AdvanceOpen Advance, decimal Amount)> DiffLinks);

public static class AdvanceRules
{
    /// <summary>TK thuế GTGT đầu vào được khấu trừ của khoản chi có hoá đơn.</summary>
    public const string VatAccount = "1331";

    /// <summary>TK phải trả người lao động nhận khoản trừ lương.</summary>
    public const string PayrollAccount = "3341";

    public static readonly decimal[] VatRates = [0, 5, 8, 10];

    /// <summary>Hạn hoàn ứng: hạn ghi trên chứng từ tạm ứng, không có thì ngày chứng từ + số ngày hoàn ứng mặc định của đơn vị.</summary>
    public static DateTime Due(DateTime docDate, DateTime? due, int days) => DebtAging.DueOf(docDate, due, days);

    public static AdvanceDiff ParseDiff(string? s) => (s ?? "").Trim().ToLowerInvariant() switch
    {
        "" or "keep" or "none" => AdvanceDiff.Keep,
        "refund" => AdvanceDiff.Refund,
        "payroll" => AdvanceDiff.Payroll,
        "pay" => AdvanceDiff.Pay,
        _ => throw new ErpException("Cách xử lý chênh lệch không hợp lệ (keep / refund / payroll / pay)."),
    };

    public static string DiffCode(AdvanceDiff d) => d switch
    {
        AdvanceDiff.Refund => "refund",
        AdvanceDiff.Payroll => "payroll",
        AdvanceDiff.Pay => "pay",
        _ => "none",
    };

    public static string DiffLabel(string code) => code switch
    {
        "refund" => "Thu hồi tiền tạm ứng chi không hết",
        "payroll" => "Trừ vào lương số tạm ứng chi không hết",
        "pay" => "Chi bù số chi quá tạm ứng",
        _ => "Chuyển theo dõi tiếp",
    };

    /// <summary>
    /// Lập kế hoạch: dòng chi phí → Nợ TK chi phí / Có TK tạm ứng (thuế: Nợ 1331 có thuế suất + giá trị chưa thuế cho bảng kê); chênh lệch = số tạm ứng các
    /// khoản đã chọn − số đã chi. Phiếu chi phí trả các khoản tạm ứng theo thứ tự đã chọn (hạn sớm trước), phần vượt trả phiếu chi bù; thu hồi / trừ lương
    /// trả phần còn lại. Số VND không có số lẻ.
    /// </summary>
    public static AdvancePlan Plan(string account, int partnerId, IReadOnlyList<AdvanceOpen> selected, IReadOnlyList<AdvanceExpense> expenses, AdvanceDiff action)
    {
        var lines = new List<VoucherLineInput>();
        for (var i = 0; i < expenses.Count; i++)
        {
            var e = expenses[i];
            var n = i + 1;
            var acc = (e.Account ?? "").Trim();
            if (acc.Length == 0) throw new ErpException($"Dòng {n}: chưa chọn TK chi phí.");
            if (acc.StartsWith("11")) throw new ErpException($"Dòng {n}: TK {acc} là TK tiền — khoản chi từ tiền tạm ứng ghi vào TK chi phí, hàng hoá, tài sản.");
            if (acc.StartsWith(account) || account.StartsWith(acc)) throw new ErpException($"Dòng {n}: TK chi phí không được là TK tạm ứng {account}.");
            if (acc.StartsWith("133")) throw new ErpException($"Dòng {n}: thuế GTGT nhập ở cột Tiền thuế của dòng chi, không lập dòng 133 riêng.");
            if (e.Amount < 0 || e.Vat < 0) throw new ErpException($"Dòng {n}: số tiền, tiền thuế không được âm.");
            if (e.Amount + e.Vat <= 0) throw new ErpException($"Dòng {n}: chưa nhập số tiền.");
            if (decimal.Round(e.Amount, 0) != e.Amount || decimal.Round(e.Vat, 0) != e.Vat) throw new ErpException($"Dòng {n}: số tiền VND không có số lẻ.");
            if (e.VatRate is decimal r && !VatRates.Contains(r)) throw new ErpException($"Dòng {n}: thuế suất chỉ 0%, 5%, 8%, 10%.");
            if (e.Vat > 0 && e.VatRate is null) throw new ErpException($"Dòng {n}: có tiền thuế GTGT thì chọn thuế suất (để lên bảng kê, tờ khai).");
            var desc = string.IsNullOrWhiteSpace(e.Description) ? null : e.Description.Trim();
            if (desc is { Length: > 500 }) throw new ErpException($"Dòng {n}: diễn giải tối đa 500 ký tự.");
            var inv = VoucherRules.InvoiceOf(n, VatAccount, account, new VoucherLineInput(VatAccount, account, e.Vat, null, null, null,
                InvoiceSeries: e.InvoiceSeries, InvoiceNo: e.InvoiceNo, InvoiceDate: e.InvoiceDate, InvoicePartnerName: e.InvoicePartnerName,
                InvoiceTaxCode: e.InvoiceTaxCode));
            if (inv is not null && e.Vat <= 0)
                throw new ErpException($"Dòng {n}: số hoá đơn, người bán chỉ ghi khi có tiền thuế GTGT (để lên bảng kê mua vào) — không có thuế thì ghi ở diễn giải.");
            if (e.Amount > 0) lines.Add(new(acc, account, e.Amount, desc, partnerId, e.JobId));
            if (e.Vat > 0)
            {
                var vd = desc is null ? "Thuế GTGT" : "Thuế GTGT — " + desc;
                lines.Add(new(VatAccount, account, e.Vat, vd.Length <= 500 ? vd : vd[..500], partnerId, e.JobId, VatRate: e.VatRate, VatBase: e.Amount,
                    InvoiceSeries: inv?.Series, InvoiceNo: inv?.No, InvoiceDate: inv?.Date, InvoicePartnerName: inv?.PartnerName, InvoiceTaxCode: inv?.TaxCode));
            }
        }

        var target = selected.Sum(a => a.Remaining);
        var spent = expenses.Sum(e => e.Amount + e.Vat);
        var diff = target - spent;
        if (diff == 0) action = AdvanceDiff.Keep;
        if (diff > 0 && action == AdvanceDiff.Pay)
            throw new ErpException("Số đã chi nhỏ hơn số tạm ứng — không có tiền chi bù; chọn thu hồi, trừ lương hoặc để lại.");
        if (diff < 0 && action is AdvanceDiff.Refund or AdvanceDiff.Payroll)
            throw new ErpException("Số đã chi lớn hơn số tạm ứng — không còn gì để thu hồi / trừ lương; chọn chi bù hoặc để lại.");
        if (lines.Count == 0 && action == AdvanceDiff.Keep)
            throw new ErpException(target > 0 ? "Chưa nhập khoản chi nào và không thu hồi / trừ lương — không có gì để lập." : "Chưa nhập khoản chi nào.");

        // Phiếu chi phí trả các khoản tạm ứng đã chọn theo thứ tự, phần vượt trả phiếu chi bù.
        var left = spent;
        var used = new Dictionary<string, decimal>();
        var mainLinks = new List<(AdvanceOpen, decimal)>();
        foreach (var a in selected)
        {
            if (left <= 0) break;
            var x = Math.Min(a.Remaining, left);
            if (x <= 0) continue;
            mainLinks.Add((a, x));
            used[a.Key] = x;
            left -= x;
        }
        var diffAmount = action == AdvanceDiff.Keep ? 0 : Math.Abs(diff);
        var mainToPay = action == AdvanceDiff.Pay ? Math.Min(left, diffAmount) : 0;

        var diffLinks = new List<(AdvanceOpen, decimal)>();
        if (action is AdvanceDiff.Refund or AdvanceDiff.Payroll)
        {
            var rest = diffAmount;
            foreach (var a in selected)
            {
                if (rest <= 0) break;
                var x = Math.Min(a.Remaining - used.GetValueOrDefault(a.Key), rest);
                if (x <= 0) continue;
                diffLinks.Add((a, x));
                rest -= x;
            }
        }
        return new(target, spent, diff, action, diffAmount, lines, mainLinks, mainToPay, diffLinks);
    }
}

/// <summary>Khoản tạm ứng trên giấy thanh toán: chứng từ, ngày, số còn phải hoàn ứng lúc lập, đã chi dở kỳ trước chưa.</summary>
public sealed record AdvancePrintItem(string DocNo, DateTime DocDate, decimal Amount, bool Prior);

/// <summary>Một khoản đã chi (dòng phiếu kế toán Có TK tạm ứng).</summary>
public sealed record AdvancePrintSpent(string? Description, string Account, decimal Amount);

/// <param name="No">Số giấy thanh toán = số phiếu kế toán chi phí (hoặc chứng từ chênh lệch nếu chỉ thu hồi / trừ lương).</param>
/// <param name="DiffNote">Chứng từ xử lý chênh lệch, ví dụ "Thu hồi tiền tạm ứng chi không hết — PT2612-0003".</param>
public sealed record AdvanceSettlementDoc(PrintCompany Company, string No, DateTime Date, string EmployeeCode, string EmployeeName, string? Department,
    string Account, string? Description, IReadOnlyList<AdvancePrintItem> Advances, IReadOnlyList<AdvancePrintSpent> Spent, string? DiffNote, string? CreatedBy);

public static partial class VoucherPrint
{
    /// <summary>
    /// Giấy thanh toán tiền tạm ứng (mẫu 04-TT, A4 dọc): I. số tạm ứng (các đợt trước chưa chi hết + từng phiếu tạm ứng kỳ này), II. số đã chi,
    /// III. chênh lệch (chi không hết I − II / chi quá II − I), cách xử lý chênh lệch, chữ ký.
    /// </summary>
    public static byte[] AdvanceSettlement(AdvanceSettlementDoc d)
    {
        var doc = Pdf.NewDocument($"Giấy thanh toán tạm ứng {d.No}");
        const double width = 190;
        var sec = Page(doc, 210, 297);
        Header(sec, d.Company, width, "04-TT");
        var debits = string.Join(", ", d.Spent.Select(s => s.Account).Distinct());
        TitleRow(sec, width, "GIẤY THANH TOÁN TIỀN TẠM ỨNG", d.Date, [$"Số: {d.No}", $"Nợ: {debits}", $"Có: {d.Account}"]);
        sec.AddParagraph().Format.SpaceAfter = Unit.FromPoint(2);
        Field(sec, "- Họ và tên người thanh toán", $"{d.EmployeeName} ({d.EmployeeCode})", bold: true);
        Field(sec, "- Bộ phận (hoặc địa chỉ)", d.Department ?? "");
        if (!string.IsNullOrWhiteSpace(d.Description)) Field(sec, "- Nội dung", d.Description);
        Field(sec, "- Số tiền tạm ứng được thanh toán theo bảng dưới đây", "");
        sec.AddParagraph().Format.SpaceAfter = Unit.FromPoint(3);

        var t = Grid(sec, [("Diễn giải", 150, ParagraphAlignment.Left), ("Số tiền", 40, ParagraphAlignment.Right)]);
        var ab = t.AddRow();
        ab.Format.Font.Italic = true;
        ab.Cells[0].AddParagraph("A").Format.Alignment = ParagraphAlignment.Center;
        ab.Cells[1].AddParagraph("1").Format.Alignment = ParagraphAlignment.Center;
        void Row(string text, decimal? amount, bool bold = false, double indent = 0)
        {
            var r = t.AddRow();
            r.Format.Font.Bold = bold;
            var p = r.Cells[0].AddParagraph(text);
            p.Format.LeftIndent = Unit.FromMillimeter(indent);
            r.Cells[1].AddParagraph(amount is decimal a ? Pdf.Money(a) : "");
        }
        var prior = d.Advances.Where(a => a.Prior).Sum(a => a.Amount);
        var current = d.Advances.Where(a => !a.Prior).ToList();
        var total = d.Advances.Sum(a => a.Amount);
        var spent = d.Spent.Sum(s => s.Amount);
        Row("I. Số tiền tạm ứng", total, bold: true);
        Row("1. Số tạm ứng các đợt trước chưa chi hết", prior, indent: 3);
        Row("2. Số tạm ứng kỳ này:", current.Sum(a => a.Amount), indent: 3);
        foreach (var a in current) Row($"- Chứng từ số {a.DocNo} ngày {Day(a.DocDate)}", a.Amount, indent: 7);
        Row("II. Số tiền đã chi", spent, bold: true);
        for (var i = 0; i < d.Spent.Count; i++) Row($"{i + 1}. {d.Spent[i].Description ?? "Khoản chi"} (TK {d.Spent[i].Account})", d.Spent[i].Amount, indent: 3);
        Row("III. Chênh lệch", null, bold: true);
        Row("1. Số tạm ứng chi không hết (I − II)", Math.Max(total - spent, 0), indent: 3);
        Row("2. Chi quá số tạm ứng (II − I)", Math.Max(spent - total, 0), indent: 3);
        if (!string.IsNullOrWhiteSpace(d.DiffNote)) Field(sec, "Xử lý chênh lệch", d.DiffNote, italic: true);
        Signers(sec, width, d.Date,
        [
            ("Giám đốc", d.Company.Director), ("Kế toán trưởng", d.Company.ChiefAccountant), ("Kế toán thanh toán", d.CreatedBy),
            ("Người đề nghị thanh toán", d.EmployeeName),
        ]);
        return Pdf.Render(doc);
    }
}
