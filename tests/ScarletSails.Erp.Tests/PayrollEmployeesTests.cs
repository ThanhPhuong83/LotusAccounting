using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

public class PayrollEmployeesTests
{
    private static PayrollEmployee Emp(string code, string dep, decimal gross, decimal pit, string? residency = null, decimal? taxable = null,
        decimal si = 0, decimal family = 0, decimal? net = null, decimal? assessable = null) =>
        new(code, "Nhan vien " + code, null, null, dep, residency, 26, gross, gross, taxable, si, 0, 0, 0, 0, family, assessable, pit, 0, net, si * 2, 0, 0, 0);

    [Fact]
    public void Normalize_fills_taxable_assessable_net_and_residency()
    {
        var r = PayrollEmployees.Normalize([Emp(" NV1 ", " Xưởng ", 20_000_000, 300_000, si: 1_000_000, family: 15_500_000)])[0];
        Assert.Equal("NV1", r.EmployeeCode);
        Assert.Equal("Xưởng", r.Department);
        Assert.Equal("contract", r.Residency);
        Assert.Equal(20_000_000, r.Taxable);
        Assert.Equal(3_500_000, r.Assessable);            // 20tr − 1tr BH − 15,5tr giảm trừ
        Assert.Equal(18_700_000, r.Net);
        Assert.Equal(0, PayrollEmployees.Normalize([Emp("NV2", "X", 10_000_000, 0, family: 15_500_000)])[0].Assessable);
    }

    [Fact]
    public void Normalize_rejects_bad_rows()
    {
        Assert.Throws<ErpException>(() => PayrollEmployees.Normalize([Emp("NV1", "X", 1, 0), Emp("nv1", "Y", 1, 0)]));     // trùng mã
        Assert.Throws<ErpException>(() => PayrollEmployees.Normalize([Emp("NV1", "", 1, 0)]));
        Assert.Throws<ErpException>(() => PayrollEmployees.Normalize([Emp("NV1", "X", 10, 0, taxable: 11)]));
        Assert.Throws<ErpException>(() => PayrollEmployees.Normalize([Emp("NV1", "X", 10_000_000, 0, net: 9_000_000)]));
        Assert.Throws<ErpException>(() => PayrollEmployees.Normalize([Emp("NV1", "X", 10_000_000, 100, taxable: 0)]));
        Assert.Throws<ErpException>(() => PayrollEmployees.Normalize([Emp("NV1", "X", 10_000_000, 0, assessable: 10_000_001)]));
    }

    [Theory]
    [InlineData(null, "contract")]
    [InlineData("Có HĐLĐ từ 3 tháng", "contract")]
    [InlineData("Không HĐLĐ / dưới 3 tháng", "casual")]
    [InlineData("Thời vụ", "casual")]
    [InlineData("Không cư trú", "nonresident")]
    [InlineData("nonresident", "nonresident")]
    public void Residency_parses_vietnamese(string? raw, string expected) => Assert.Equal(expected, PayrollEmployees.Residency(raw));

    [Fact]
    public void ByDepartment_sums_and_compare_reports_differences()
    {
        var emps = PayrollEmployees.Normalize([Emp("A", "Xưởng", 10_000_000, 100_000, si: 800_000), Emp("B", "xưởng ", 12_000_000, 0, si: 960_000),
            Emp("C", "Văn phòng", 15_000_000, 500_000)]);
        var lines = PayrollEmployees.ByDepartment(emps);
        Assert.Equal(2, lines.Count);
        var x = lines.Single(l => l.Department == "Xưởng");
        Assert.Equal((2, 22_000_000m, 1_760_000m, 100_000m, 3_520_000m), (x.Headcount, x.Gross, x.EmpSi, x.Pit, x.CoSi));
        Assert.Empty(PayrollEmployees.Compare(lines, lines));
        var diffs = PayrollEmployees.Compare([lines[0] with { Pit = 1 }], lines);
        Assert.Contains(diffs, d => d.Contains("thuế TNCN"));
        Assert.Contains(diffs, d => d.Contains("Văn phòng"));
    }

    [Fact]
    public void Declare_counts_people_once_per_period()
    {
        var d = PayrollEmployees.Declare(
        [
            new PitRow("A", "contract", 20_000_000, 300_000), new PitRow("A", "contract", 20_000_000, 300_000),
            new PitRow("B", "contract", 10_000_000, 0), new PitRow("C", "casual", 5_000_000, 500_000), new PitRow("D", "nonresident", 30_000_000, 6_000_000),
        ]);
        Assert.Equal((4, 2, 3, 2, 1), (d.Employees, d.ContractEmployees, d.Withheld, d.WithheldResident, d.WithheldNonResident));
        Assert.Equal((85_000_000m, 50_000_000m, 5_000_000m, 30_000_000m), (d.Taxable, d.TaxableContract, d.TaxableCasual, d.TaxableNonResident));
        Assert.Equal((75_000_000m, 45_000_000m, 30_000_000m), (d.TaxableWithheld, d.TaxableWithheldResident, d.TaxableWithheldNonResident));
        Assert.Equal((7_100_000m, 1_100_000m, 6_000_000m), (d.Pit, d.PitResident, d.PitNonResident));
    }
}
