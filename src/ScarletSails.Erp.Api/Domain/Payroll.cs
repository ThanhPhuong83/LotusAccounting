using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một dòng bảng tổng hợp lương theo bộ phận (số VND, đã làm tròn bên HRM).</summary>
/// <param name="EmpUnion">Đoàn phí công đoàn người lao động đóng (trừ lương) → Có 3388; khác KPCĐ doanh nghiệp đóng (CoUnion, Có 3382).</param>
public sealed record PayrollLine(
    string Department, int Headcount, decimal Gross,
    decimal EmpSi, decimal EmpHi, decimal EmpUi, decimal Pit, decimal OtherDeduct,
    decimal CoSi, decimal CoHi, decimal CoUi, decimal CoUnion, decimal? Net, decimal EmpUnion = 0)
{
    public decimal Deductions => EmpSi + EmpHi + EmpUi + Pit + OtherDeduct + EmpUnion;
    public decimal Employer => CoSi + CoHi + CoUi + CoUnion;
}

/// <param name="DeductAccount">TK nhận khoản khấu trừ khác (tạm ứng 141, phải thu 1388…); trống = 3388.</param>
/// <param name="DeductPartnerId">Đối tượng của TK khấu trừ khác khi TK đó theo dõi đối tượng.</param>
public sealed record PayrollMapping(string Department, string ExpenseAccount, int? JobId, string? DeductAccount = null, int? DeductPartnerId = null);

public static class PayrollRules
{
    public const string Payable = "3341";
    public const string Si = "3383", Hi = "3384", Ui = "3386", Union = "3382", PitAcc = "3335", Other = "3388";

    public static string Key(string department) => department.Trim().ToUpperInvariant();

    /// <summary>Kiểm số liệu: không âm, không lẻ đồng, thực lĩnh = tổng thu nhập − khấu trừ, không trùng bộ phận.</summary>
    public static List<PayrollLine> Normalize(IReadOnlyList<PayrollLine> lines)
    {
        if (lines.Count == 0) throw new ErpException("Bảng lương không có dòng nào.");
        var seen = new HashSet<string>();
        var result = new List<PayrollLine>();
        foreach (var l in lines)
        {
            var dep = l.Department?.Trim() ?? "";
            if (dep.Length == 0) throw new ErpException("Có dòng chưa có tên bộ phận.");
            if (!seen.Add(Key(dep))) throw new ErpException($"Bộ phận \"{dep}\" bị trùng — hãy gộp thành một dòng.");
            decimal[] amounts = [l.Gross, l.EmpSi, l.EmpHi, l.EmpUi, l.Pit, l.OtherDeduct, l.CoSi, l.CoHi, l.CoUi, l.CoUnion, l.Net ?? 0, l.EmpUnion];
            if (amounts.Any(a => a < 0)) throw new ErpException($"Bộ phận \"{dep}\": số tiền không được âm.");
            if (amounts.Any(a => decimal.Round(a, 0) != a)) throw new ErpException($"Bộ phận \"{dep}\": số tiền VND không có số lẻ.");
            if (l.Deductions > l.Gross) throw new ErpException($"Bộ phận \"{dep}\": tổng khấu trừ lớn hơn tổng thu nhập.");
            var net = l.Gross - l.Deductions;
            if (l.Net is decimal n && n != 0 && n != net)
                throw new ErpException($"Bộ phận \"{dep}\": thực lĩnh {FinancialReports.Fmt(n)} khác tổng thu nhập − khấu trừ ({FinancialReports.Fmt(net)}).");
            result.Add(l with { Department = dep, Net = net });
        }
        return result;
    }

    /// <summary>
    /// Bút toán: Nợ CP / Có 3341 (tổng thu nhập); Nợ 3341 / Có 3383, 3384, 3386, 3335, TK khấu trừ khác của bộ phận (mặc định 3388);
    /// Nợ CP / Có 3383, 3384, 3386, 3382 (phần DN đóng). Gộp theo cặp TK + vụ việc.
    /// </summary>
    /// <param name="deductSplits">Khấu trừ khác chia theo nhân viên (khoá bộ phận → đối tượng, số tiền): bộ phận có TK khấu trừ theo dõi đối tượng
    /// mà không chọn đối tượng chung — mỗi nhân viên ghi vào đối tượng có mã trùng mã nhân viên (trừ tạm ứng 141 đúng người).</param>
    public static List<GenLine> Build(IReadOnlyList<PayrollLine> lines, IReadOnlyDictionary<string, PayrollMapping> mappings,
        IReadOnlyDictionary<string, List<(int PartnerId, decimal Amount)>>? deductSplits = null)
    {
        var missing = lines.Where(l => !mappings.ContainsKey(Key(l.Department))).Select(l => l.Department).ToList();
        if (missing.Count > 0)
            throw new ErpException($"Chưa khai báo TK chi phí cho bộ phận: {string.Join(", ", missing)}. Vào Hạch toán lương › Bộ phận ↔ TK chi phí.");

        var raw = new List<GenLine>();
        foreach (var l in lines)
        {
            var m = mappings[Key(l.Department)];
            void Add(string debit, string credit, decimal amount, string desc, int? job, int? partner = null)
            {
                if (amount > 0) raw.Add(new GenLine(debit, credit, amount, desc, job, partner));
            }
            Add(m.ExpenseAccount, Payable, l.Gross, "Tiền lương phải trả", m.JobId);
            Add(Payable, Si, l.EmpSi, "Khấu trừ BHXH người lao động", null);
            Add(Payable, Hi, l.EmpHi, "Khấu trừ BHYT người lao động", null);
            Add(Payable, Ui, l.EmpUi, "Khấu trừ BHTN người lao động", null);
            Add(Payable, PitAcc, l.Pit, "Khấu trừ thuế TNCN", null);
            if (deductSplits is not null && deductSplits.TryGetValue(Key(l.Department), out var split))
                foreach (var (partnerId, amount) in split) Add(Payable, m.DeductAccount ?? Other, amount, "Các khoản khấu trừ khác", null, partnerId);
            else Add(Payable, m.DeductAccount ?? Other, l.OtherDeduct, "Các khoản khấu trừ khác", null, m.DeductPartnerId);
            Add(Payable, Other, l.EmpUnion, "Đoàn phí công đoàn người lao động", null);
            Add(m.ExpenseAccount, Si, l.CoSi, "BHXH doanh nghiệp đóng", m.JobId);
            Add(m.ExpenseAccount, Hi, l.CoHi, "BHYT doanh nghiệp đóng", m.JobId);
            Add(m.ExpenseAccount, Ui, l.CoUi, "BHTN doanh nghiệp đóng", m.JobId);
            Add(m.ExpenseAccount, Union, l.CoUnion, "Kinh phí công đoàn", m.JobId);
        }
        return raw.GroupBy(g => (g.Debit, g.Credit, g.JobId, g.PartnerId, g.Description))
            .Select(g => new GenLine(g.Key.Debit, g.Key.Credit, g.Sum(x => x.Amount), g.Key.Description, g.Key.JobId, g.Key.PartnerId))
            .ToList();
    }
}

public static class BudgetRules
{
    /// <summary>TK doanh thu/thu nhập (loại 5, 7) đo bằng phát sinh Có ròng; còn lại phát sinh Nợ ròng.</summary>
    public static bool IsIncome(string account) => account.StartsWith('5') || account.StartsWith('7');

    public static decimal Actual(string account, decimal debit, decimal credit) => IsIncome(account) ? credit - debit : debit - credit;

    /// <summary>Tỷ lệ thực hiện (%) — null khi không có ngân sách.</summary>
    public static decimal? Rate(decimal budget, decimal actual) => budget == 0 ? null : decimal.Round(actual * 100 / budget, 1);

    /// <summary>Chênh lệch có lợi: doanh thu vượt hoặc chi phí thấp hơn ngân sách.</summary>
    public static bool Favorable(string account, decimal budget, decimal actual) => IsIncome(account) ? actual >= budget : actual <= budget;
}
