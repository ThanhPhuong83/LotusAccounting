using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

public class AssetUsageTests
{
    private static readonly DateTime From = new(2026, 1, 1), To = new(2026, 12, 31);

    [Fact]
    public void Department_follows_transfer_history()
    {
        UsageTransfer[] t = [new(new(2026, 5, 1), "Xuong", "Kho", null), new(new(2026, 8, 1), "Kho", " Van phong ", null)];
        Assert.Equal("Xuong", AssetUsage.DepartmentAt("Van phong", t, new(2026, 4, 30)));
        Assert.Equal("Kho", AssetUsage.DepartmentAt("Van phong", t, new(2026, 5, 1)));
        Assert.Equal("Van phong", AssetUsage.DepartmentAt("Van phong", t, To));
        Assert.Null(AssetUsage.DepartmentAt("  ", [], To));
    }

    [Fact]
    public void Events_in_year_start_transfer_disposal()
    {
        UsageTransfer[] t = [new(new(2026, 5, 1), "Xuong", "Kho", "ly do"), new(new(2026, 6, 1), "Kho", "Kho", null)];
        var e = AssetUsage.Events(new(2026, 2, 1), new(2026, 9, 10), "Kho", t, From, To);
        Assert.Equal([("Xuong", true, "start"), ("Xuong", false, "transfer_out"), ("Kho", true, "transfer_in"), ("Kho", false, "disposal")],
            e.Select(x => (x.Department, x.Increase, x.Kind)).ToArray());
        Assert.Equal("Kho", e[1].Other);
    }

    [Fact]
    public void Events_outside_year_are_skipped()
    {
        var e = AssetUsage.Events(new(2025, 6, 1), new(2027, 1, 5), "Xuong", [new(new(2025, 9, 1), "Kho", "Xuong", null)], From, To);
        Assert.Empty(e);
    }
}
