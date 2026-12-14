using System.Text.Json.Nodes;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Khôi phục giá trị cũ từ nhật ký thay đổi.</summary>
public class ChangeRestoreTests
{
    private static ChangeEntry E(long id, string op, string changes) => new() { Id = id, Op = op, Changes = changes, TableName = "partners", RowId = "5" };

    [Fact]
    public void Combine_takes_first_old_and_last_new_and_drops_round_trips()
    {
        var c = ChangeRestoreRules.Combine([
            E(2, "U", """{"name": ["B", "C"], "phone": ["2", "1"]}"""),
            E(1, "U", """{"name": ["A", "B"], "phone": ["1", "2"]}"""),
            E(3, "I", """{"code": [null, "X"]}"""),
        ]);
        var name = Assert.Single(c);
        Assert.Equal("name", name.Field);
        Assert.Equal("A", name.Old!.GetValue<string>());
        Assert.Equal("C", name.New!.GetValue<string>());
    }

    [Fact]
    public void Plan_statuses()
    {
        var current = JsonNode.Parse("""{"id": 5, "company_id": 1, "name": "C", "phone": "9", "email": "a@b.vn", "credit_limit": 100.00, "note": "x"}""")!.AsObject();
        var longText = new string('x', 1000) + "…";
        var plan = ChangeRestoreRules.Plan([
            ("name", JsonValue.Create("A"), JsonValue.Create("C")),
            ("phone", JsonValue.Create("1"), JsonValue.Create("2")),
            ("email", JsonValue.Create("a@b.vn"), JsonValue.Create("z@b.vn")),
            ("company_id", JsonValue.Create(2), JsonValue.Create(1)),
            ("gone_col", JsonValue.Create(1), JsonValue.Create(2)),
            ("note", JsonValue.Create(longText), JsonValue.Create("x")),
            ("credit_limit", JsonValue.Create(50), JsonValue.Create(100)),
        ], current);
        string S(string f) => plan.Single(p => p.Field == f).Status;
        Assert.Equal(ChangeRestoreRules.Ok, S("name"));
        Assert.Equal(ChangeRestoreRules.Changed, S("phone"));
        Assert.Equal(ChangeRestoreRules.Same, S("email"));
        Assert.Equal(ChangeRestoreRules.Blocked, S("company_id"));
        Assert.Equal(ChangeRestoreRules.Gone, S("gone_col"));
        Assert.Equal(ChangeRestoreRules.Truncated, S("note"));
        Assert.Equal(ChangeRestoreRules.Ok, S("credit_limit"));   // 100 = 100.00

        Assert.Null(ChangeRestoreRules.CheckSelection(plan, ["name", "credit_limit"]));
        Assert.Contains("đã bị sửa tiếp", ChangeRestoreRules.CheckSelection(plan, ["phone"]));
        Assert.Contains("không có trong lần sửa", ChangeRestoreRules.CheckSelection(plan, ["tax_code"]));
        Assert.Contains("ít nhất một trường", ChangeRestoreRules.CheckSelection(plan, []));
    }

    [Fact]
    public void Null_values_and_tables()
    {
        var current = JsonNode.Parse("""{"id": 1, "address": null}""")!.AsObject();
        var plan = ChangeRestoreRules.Plan([("address", JsonValue.Create("12 Lê Lợi"), null)], current);
        Assert.Equal(ChangeRestoreRules.Ok, plan[0].Status);
        Assert.True(ChangeRestoreRules.TableAllowed("partners"));
        Assert.False(ChangeRestoreRules.TableAllowed("vouchers"));
        Assert.False(ChangeRestoreRules.TableAllowed("users"));
        Assert.False(ChangeRestoreRules.TableAllowed("accounts"));
    }
}
