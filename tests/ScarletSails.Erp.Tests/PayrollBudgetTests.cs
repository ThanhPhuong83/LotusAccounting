using System.Text.Json;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

public class PayrollBudgetTests
{
    private static PayrollLine Line(string dep, decimal gross, decimal? net = null) =>
        new(dep, 10, gross, gross * 0.08m, gross * 0.015m, gross * 0.01m, 1_000_000, 0,
            gross * 0.175m, gross * 0.03m, gross * 0.01m, gross * 0.02m, net);

    private static readonly Dictionary<string, PayrollMapping> Maps = new()
    {
        [PayrollRules.Key("Xưởng")] = new("Xưởng", "622", 5),
        [PayrollRules.Key("Văn phòng")] = new("Văn phòng", "6421", null),
    };

    private static decimal Net(List<GenLine> lines, string acc)
        => lines.Where(l => l.Debit == acc).Sum(l => l.Amount) - lines.Where(l => l.Credit == acc).Sum(l => l.Amount);

    [Fact]
    public void Payroll_entries_balance_payable_to_net_pay()
    {
        var lines = PayrollRules.Normalize([Line("Xưởng", 100_000_000), Line(" văn phòng ", 20_000_000)]);
        var gen = PayrollRules.Build(lines, Maps);
        // 3341 còn lại dư Có = thực lĩnh.
        Assert.Equal(-lines.Sum(l => l.Net!.Value), Net(gen, "3341"));
        Assert.Equal(lines.Sum(l => l.Net), 120_000_000 - 120_000_000 * 0.105m - 2_000_000);
        // Chi phí = lương + phần DN đóng 23,5%.
        Assert.Equal(100_000_000 * 1.235m, Net(gen, "622"));
        Assert.Equal(20_000_000 * 1.235m, Net(gen, "6421"));
        // BHXH = NLĐ 8% + DN 17,5%.
        Assert.Equal(-(120_000_000 * 0.255m), Net(gen, "3383"));
        Assert.Equal(-2_000_000, Net(gen, "3335"));
        Assert.All(gen.Where(g => g.Debit == "622"), g => Assert.Equal(5, g.JobId));
    }

    [Fact]
    public void Payroll_other_deductions_go_to_department_account_and_partner()
    {
        // Xưởng: khấu trừ khác 500.000 vào tạm ứng 141 của đối tượng 9; Văn phòng: mặc định 3388.
        var maps = new Dictionary<string, PayrollMapping>
        {
            [PayrollRules.Key("Xưởng")] = new("Xưởng", "622", null, "141", 9),
            [PayrollRules.Key("Văn phòng")] = new("Văn phòng", "6421", null),
        };
        var lines = PayrollRules.Normalize([Line("Xưởng", 10_000_000) with { OtherDeduct = 500_000 }, Line("Văn phòng", 8_000_000) with { OtherDeduct = 200_000 }]);
        var gen = PayrollRules.Build(lines, maps);
        var adv = gen.Single(g => g.Credit == "141");
        Assert.Equal((500_000m, (int?)9, "3341"), (adv.Amount, adv.PartnerId, adv.Debit));
        Assert.Equal(200_000m, gen.Single(g => g.Credit == "3388").Amount);
        Assert.Null(gen.Single(g => g.Credit == "3388").PartnerId);
    }

    [Fact]
    public void Payroll_other_deductions_split_by_employee_partner()
    {
        // Xưởng: 141 không chọn đối tượng chung → khấu trừ từng nhân viên (đối tượng 11: 300.000, đối tượng 12: 200.000); bộ phận khác giữ một dòng.
        var maps = new Dictionary<string, PayrollMapping>
        {
            [PayrollRules.Key("Xưởng")] = new("Xưởng", "622", null, "141", null),
            [PayrollRules.Key("Văn phòng")] = new("Văn phòng", "6421", null, "141", 9),
        };
        var lines = PayrollRules.Normalize([Line("Xưởng", 10_000_000) with { OtherDeduct = 500_000 }, Line("Văn phòng", 8_000_000) with { OtherDeduct = 100_000 }]);
        var splits = new Dictionary<string, List<(int, decimal)>> { [PayrollRules.Key("Xưởng")] = [(11, 300_000), (12, 200_000)] };
        var adv = PayrollRules.Build(lines, maps, splits).Where(g => g.Credit == "141").OrderBy(g => g.PartnerId).Select(g => (g.PartnerId, g.Amount)).ToList();
        Assert.Equal([((int?)9, 100_000m), (11, 300_000m), (12, 200_000m)], adv);
    }

    [Fact]
    public void Payroll_employee_union_fee_goes_to_3388_and_reduces_net()
    {
        var lines = PayrollRules.Normalize([Line("Văn phòng", 10_000_000) with { EmpUnion = 100_000 }]);
        Assert.Equal(10_000_000 - 1_050_000 - 1_000_000 - 100_000, lines[0].Net);
        var union = PayrollRules.Build(lines, Maps).Single(g => g.Description.StartsWith("Đoàn phí"));
        Assert.Equal(("3341", "3388", 100_000m), (union.Debit, union.Credit, union.Amount));
    }

    [Fact]
    public void Payroll_rejects_missing_mapping_wrong_net_and_duplicates()
    {
        var ex = Assert.Throws<ErpException>(() => PayrollRules.Build(PayrollRules.Normalize([Line("Kho", 1_000_000)]), Maps));
        Assert.Contains("Kho", ex.Message);
        Assert.Throws<ErpException>(() => PayrollRules.Normalize([Line("Xưởng", 10_000_000, net: 1)]));
        Assert.Throws<ErpException>(() => PayrollRules.Normalize([Line("Xưởng", 10_000_000), Line("XƯỞNG", 1_000_000)]));
        Assert.Throws<ErpException>(() => PayrollRules.Normalize([Line("Xưởng", 100)]));   // khấu trừ > thu nhập
        Assert.Throws<ErpException>(() => PayrollRules.Normalize([]));
    }

    [Theory]
    [InlineData("5111", 0, 100, 100)]
    [InlineData("711", 10, 100, 90)]
    [InlineData("6421", 100, 10, 90)]
    [InlineData("632", 50, 0, 50)]
    public void Budget_actual_sign_by_account_type(string acc, decimal d, decimal c, decimal expected)
        => Assert.Equal(expected, BudgetRules.Actual(acc, d, c));

    [Fact]
    public void Budget_rate_and_favorable()
    {
        Assert.Null(BudgetRules.Rate(0, 5));
        Assert.Equal(112.5m, BudgetRules.Rate(80, 90));
        Assert.True(BudgetRules.Favorable("5111", 100, 120));
        Assert.False(BudgetRules.Favorable("642", 100, 120));
    }

    [Fact]
    public void Excel_template_round_trips_through_reader()
    {
        var bytes = Excel.Template("Test", ["Bộ phận", "Tổng thu nhập", "Thuế TNCN"], [["Xưởng", 1_000_000m, 50_000m], ["Văn phòng", 2_000_000m, 0m]]);
        var rows = Excel.ReadTable(new MemoryStream(bytes), new Dictionary<string, string[]>
        {
            ["department"] = ["Bo phan"], ["gross"] = ["Tổng lương", "TONG THU NHAP"], ["pit"] = ["Thuế TNCN"],
        });
        Assert.Equal(2, rows.Count);
        Assert.Equal("Văn phòng", rows[1]["department"]);
        Assert.Equal("1000000", rows[0]["gross"]);
    }

    [Fact]
    public void Excel_write_blocks_formula_injection_and_limits()
    {
        JsonElement J(object v) => JsonSerializer.SerializeToElement(v);
        var req = new XlsxRequest("Thử", null, [new("Tên", "text", 120), new("Tiền", "money", 100)],
            [[J("=HYPERLINK(\"x\")"), J(1000)]], null, "t");
        var bytes = Excel.Write(req, "Công ty A");
        using var wb = new ClosedXML.Excel.XLWorkbook(new MemoryStream(bytes));
        var ws = wb.Worksheets.First();
        var cell = ws.CellsUsed().First(c => c.GetString().Contains("HYPERLINK"));
        Assert.False(cell.HasFormula);
        Assert.Equal(ClosedXML.Excel.XLDataType.Text, cell.DataType);
        Assert.True(cell.Style.IncludeQuotePrefix);
        Assert.Throws<ErpException>(() => Excel.Write(req with { Columns = [] }, null));
    }
}
