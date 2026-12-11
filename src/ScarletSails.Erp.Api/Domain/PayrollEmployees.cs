using System.Globalization;
using System.Text;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Một dòng bảng lương chi tiết theo nhân viên (tuỳ chọn, kèm bảng theo bộ phận): HRM tính lương, ERP lưu để in bảng thanh toán tiền lương, tổng hợp lương
/// nhân viên, khấu trừ thuế TNCN. Số VND đã làm tròn.
/// </summary>
/// <param name="Residency">contract = cư trú có HĐLĐ từ 3 tháng (biểu luỹ tiến); casual = cư trú không HĐLĐ / HĐ dưới 3 tháng (khấu trừ 10%);
/// nonresident = không cư trú (20%).</param>
/// <param name="Taxable">Thu nhập chịu thuế (tổng thu nhập trừ khoản không chịu thuế).</param>
/// <param name="Assessable">Thu nhập tính thuế (= thu nhập chịu thuế − bảo hiểm bắt buộc − giảm trừ gia cảnh, không âm).</param>
public sealed record PayrollEmployee(
    string EmployeeCode, string EmployeeName, string? TaxCode, string? IdCardNo, string Department, string? Residency,
    decimal? WorkDays, decimal BaseSalary, decimal Gross, decimal? Taxable,
    decimal EmpSi, decimal EmpHi, decimal EmpUi, decimal EmpUnion,
    int Dependents, decimal FamilyDeduction, decimal? Assessable, decimal Pit, decimal OtherDeduct, decimal? Net,
    decimal CoSi, decimal CoHi, decimal CoUi, decimal CoUnion)
{
    public decimal Insurance => EmpSi + EmpHi + EmpUi;
    public decimal Deductions => Insurance + EmpUnion + Pit + OtherDeduct;
}

/// <summary>Một dòng thuế TNCN của nhân viên trong một tháng (để tổng hợp tờ khai, chứng từ khấu trừ).</summary>
public sealed record PitRow(string Code, string Residency, decimal Taxable, decimal Pit);

/// <summary>Số liệu tờ khai khấu trừ thuế TNCN (tiền lương, tiền công) của một kỳ.</summary>
public sealed record PitDeclaration(
    int Employees, int ContractEmployees, int Withheld, int WithheldResident, int WithheldNonResident,
    decimal Taxable, decimal TaxableContract, decimal TaxableCasual, decimal TaxableNonResident,
    decimal TaxableWithheld, decimal TaxableWithheldResident, decimal TaxableWithheldNonResident,
    decimal Pit, decimal PitResident, decimal PitNonResident);

public static class PayrollEmployees
{
    public static readonly string[] Residencies = ["contract", "casual", "nonresident"];

    public static string ResidencyLabel(string r) => r switch
    {
        "casual" => "Cư trú không HĐLĐ / HĐ dưới 3 tháng",
        "nonresident" => "Không cư trú",
        _ => "Cư trú có HĐLĐ từ 3 tháng",
    };

    /// <summary>Loại hợp đồng / cư trú từ mã hoặc tiếng Việt; trống = cư trú có HĐLĐ từ 3 tháng.</summary>
    public static string Residency(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "contract";
        var p = Plain(raw);
        if (p is "contract" or "casual" or "nonresident") return p;
        if (p.Contains("khong cu tru") || p.Contains("non")) return "nonresident";
        if (p.Contains("thoi vu") || p.Contains("duoi 3") || p.Contains("khong hd") || p.Contains("khong co hd") || p.Contains("vang lai")
            || p.Contains("cong tac vien") || p.Contains("ctv") || p.Contains("10%")) return "casual";
        if (p.Contains("hd") || p.Contains("hop dong") || p.Contains("cu tru") || p.Contains("luy tien")) return "contract";
        throw new ErpException($"Loại hợp đồng \"{raw}\" không hợp lệ — có HĐLĐ từ 3 tháng, không HĐLĐ / dưới 3 tháng, hoặc không cư trú.");
    }

    private static string Plain(string s)
    {
        var d = s.Trim().ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in d)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// Kiểm tra, chuẩn hoá: mã nhân viên không trùng, có tên, bộ phận; số không âm, không lẻ; khấu trừ ≤ tổng thu nhập; thực lĩnh (nếu có) khớp;
    /// thu nhập chịu thuế trống = tổng thu nhập; thu nhập tính thuế trống = chịu thuế − bảo hiểm − giảm trừ gia cảnh (không âm).
    /// </summary>
    public static List<PayrollEmployee> Normalize(IReadOnlyList<PayrollEmployee> rows)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<PayrollEmployee>();
        foreach (var e in rows)
        {
            var code = e.EmployeeCode?.Trim() ?? "";
            var who = code.Length > 0 ? code : e.EmployeeName?.Trim() ?? "?";
            if (code.Length == 0) throw new ErpException($"Nhân viên \"{who}\": thiếu mã nhân viên.");
            if (code.Length > 50) throw new ErpException($"Mã nhân viên \"{code}\" tối đa 50 ký tự.");
            if (!seen.Add(code)) throw new ErpException($"Mã nhân viên \"{code}\" bị trùng.");
            var name = e.EmployeeName?.Trim() ?? "";
            if (name.Length == 0) throw new ErpException($"Nhân viên {code}: thiếu họ tên.");
            var dep = e.Department?.Trim() ?? "";
            if (dep.Length == 0) throw new ErpException($"Nhân viên {code}: thiếu bộ phận.");
            var taxable = e.Taxable ?? e.Gross;
            decimal[] amounts = [e.BaseSalary, e.Gross, taxable, e.EmpSi, e.EmpHi, e.EmpUi, e.EmpUnion, e.FamilyDeduction, e.Assessable ?? 0, e.Pit, e.OtherDeduct,
                e.Net ?? 0, e.CoSi, e.CoHi, e.CoUi, e.CoUnion];
            if (amounts.Any(a => a < 0) || e.Dependents < 0) throw new ErpException($"Nhân viên {code}: số không được âm.");
            if (amounts.Any(a => decimal.Round(a, 0) != a)) throw new ErpException($"Nhân viên {code}: số tiền VND không có số lẻ.");
            if (taxable > e.Gross) throw new ErpException($"Nhân viên {code}: thu nhập chịu thuế lớn hơn tổng thu nhập.");
            if (e.Deductions > e.Gross) throw new ErpException($"Nhân viên {code}: tổng khấu trừ lớn hơn tổng thu nhập.");
            var assessable = e.Assessable ?? Math.Max(0, taxable - e.Insurance - e.FamilyDeduction);
            if (assessable > taxable) throw new ErpException($"Nhân viên {code}: thu nhập tính thuế lớn hơn thu nhập chịu thuế.");
            if (e.Pit > 0 && taxable == 0) throw new ErpException($"Nhân viên {code}: có thuế TNCN nhưng thu nhập chịu thuế bằng 0.");
            var net = e.Gross - e.Deductions;
            if (e.Net is decimal n && n != 0 && n != net)
                throw new ErpException($"Nhân viên {code}: thực lĩnh {FinancialReports.Fmt(n)} khác tổng thu nhập − khấu trừ ({FinancialReports.Fmt(net)}).");
            if (e.WorkDays is < 0 or > 31) throw new ErpException($"Nhân viên {code}: ngày công từ 0 đến 31.");
            string? Clean(string? s, int max, string label)
            {
                var t = s?.Trim();
                if (string.IsNullOrEmpty(t)) return null;
                return t.Length > max ? throw new ErpException($"Nhân viên {code}: {label} tối đa {max} ký tự.") : t;
            }
            result.Add(e with
            {
                EmployeeCode = code, EmployeeName = Clean(name, 200, "họ tên")!, Department = Clean(dep, 150, "bộ phận")!,
                TaxCode = Clean(e.TaxCode, 20, "mã số thuế"), IdCardNo = Clean(e.IdCardNo, 20, "số CCCD"),
                Residency = Residency(e.Residency), Taxable = taxable, Assessable = assessable, Net = net,
            });
        }
        return result;
    }

    /// <summary>Bảng theo bộ phận cộng từ chi tiết nhân viên (số người = số nhân viên của bộ phận) — dùng để hạch toán.</summary>
    public static List<PayrollLine> ByDepartment(IEnumerable<PayrollEmployee> rows)
        => rows.GroupBy(e => PayrollRules.Key(e.Department))
            .Select(g => new PayrollLine(g.First().Department, g.Count(), g.Sum(e => e.Gross), g.Sum(e => e.EmpSi), g.Sum(e => e.EmpHi), g.Sum(e => e.EmpUi),
                g.Sum(e => e.Pit), g.Sum(e => e.OtherDeduct), g.Sum(e => e.CoSi), g.Sum(e => e.CoHi), g.Sum(e => e.CoUi), g.Sum(e => e.CoUnion),
                g.Sum(e => e.Net ?? 0), g.Sum(e => e.EmpUnion)))
            .ToList();

    /// <summary>
    /// Bảng theo bộ phận gửi kèm phải khớp với bảng cộng từ chi tiết nhân viên (từng bộ phận: tổng thu nhập, BH, thuế, khấu trừ, phần DN đóng).
    /// Trả danh sách chênh lệch (rỗng = khớp).
    /// </summary>
    public static List<string> Compare(IReadOnlyList<PayrollLine> given, IReadOnlyList<PayrollLine> fromEmployees)
    {
        var diffs = new List<string>();
        var a = given.ToDictionary(l => PayrollRules.Key(l.Department));
        var b = fromEmployees.ToDictionary(l => PayrollRules.Key(l.Department));
        foreach (var k in a.Keys.Union(b.Keys))
        {
            a.TryGetValue(k, out var x);
            b.TryGetValue(k, out var y);
            var name = x?.Department ?? y!.Department;
            if (x is null) { diffs.Add($"{name}: có nhân viên nhưng không có trong bảng theo bộ phận"); continue; }
            if (y is null) { diffs.Add($"{name}: không có nhân viên nào"); continue; }
            (string Label, decimal A, decimal B)[] f =
            [
                ("tổng thu nhập", x.Gross, y.Gross), ("BHXH NLĐ", x.EmpSi, y.EmpSi), ("BHYT NLĐ", x.EmpHi, y.EmpHi), ("BHTN NLĐ", x.EmpUi, y.EmpUi),
                ("thuế TNCN", x.Pit, y.Pit), ("khấu trừ khác", x.OtherDeduct, y.OtherDeduct), ("đoàn phí", x.EmpUnion, y.EmpUnion),
                ("BHXH DN", x.CoSi, y.CoSi), ("BHYT DN", x.CoHi, y.CoHi), ("BHTN DN", x.CoUi, y.CoUi), ("KPCĐ", x.CoUnion, y.CoUnion),
            ];
            foreach (var (label, va, vb) in f.Where(t => t.A != t.B))
                diffs.Add($"{name}: {label} {FinancialReports.Fmt(va)} ≠ {FinancialReports.Fmt(vb)} theo nhân viên");
        }
        return diffs;
    }

    /// <summary>
    /// Số liệu tờ khai khấu trừ thuế TNCN (tiền lương, tiền công) của một kỳ (tháng / quý) từ các dòng nhân viên × tháng:
    /// số người lao động, số người cư trú có HĐLĐ, số người bị khấu trừ (cư trú / không cư trú), thu nhập chịu thuế trả cho cá nhân
    /// (cư trú có HĐLĐ / cư trú không HĐLĐ / không cư trú), thu nhập chịu thuế của người bị khấu trừ, thuế đã khấu trừ. Một người đếm một lần trong kỳ
    /// (loại theo tháng gần nhất).
    /// </summary>
    public static PitDeclaration Declare(IReadOnlyList<PitRow> rows)
    {
        var people = rows.GroupBy(r => r.Code, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Residency: g.Last().Residency, Taxable: g.Sum(r => r.Taxable), Pit: g.Sum(r => r.Pit))).ToList();
        bool Res(string r) => r != "nonresident";
        var withheld = people.Where(p => p.Pit > 0).ToList();
        return new PitDeclaration(
            people.Count, people.Count(p => p.Residency == "contract"),
            withheld.Count, withheld.Count(p => Res(p.Residency)), withheld.Count(p => !Res(p.Residency)),
            people.Sum(p => p.Taxable), people.Where(p => p.Residency == "contract").Sum(p => p.Taxable),
            people.Where(p => p.Residency == "casual").Sum(p => p.Taxable), people.Where(p => p.Residency == "nonresident").Sum(p => p.Taxable),
            withheld.Sum(p => p.Taxable), withheld.Where(p => Res(p.Residency)).Sum(p => p.Taxable), withheld.Where(p => !Res(p.Residency)).Sum(p => p.Taxable),
            people.Sum(p => p.Pit), people.Where(p => Res(p.Residency)).Sum(p => p.Pit), people.Where(p => !Res(p.Residency)).Sum(p => p.Pit));
    }
}
