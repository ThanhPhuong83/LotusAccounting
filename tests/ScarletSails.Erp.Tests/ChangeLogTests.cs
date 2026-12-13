using System.Text.Json.Nodes;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Nhật ký thay đổi theo trường (191): gộp dòng con xoá rồi ghi lại, hiển thị giá trị, quyền xem theo bảng.</summary>
public class ChangeLogTests
{
    private static long _id;

    private static ChangeEntry E(string table, string row, string op, string changes, string? parent = null, string? parentId = null)
        => new() { Id = ++_id, TxId = 1, TableName = table, RowId = row, Op = op, Changes = changes, ParentTable = parent, ParentId = parentId };

    private static ChangeEntry Line(string op, int id, int no, decimal amount, string desc = "x")
    {
        var side = op == "I" ? "[null, {0}]" : "[{0}, null]";
        string V(string v) => string.Format(side, v);
        return E("voucher_lines", id.ToString(), op,
            $$"""{"id": {{V(id.ToString())}}, "voucher_id": {{V("7")}}, "line_no": {{V(no.ToString())}}, "amount": {{V(amount.ToString(System.Globalization.CultureInfo.InvariantCulture))}}, "description": {{V($"\"{desc}\"")}}}""",
            "vouchers", "7");
    }

    [Fact]
    public void Collapses_rewritten_lines()
    {
        var entries = new List<ChangeEntry>
        {
            E("vouchers", "7", "U", """{"total_amount": [300, 400]}"""),
            Line("D", 1, 1, 100), Line("D", 2, 2, 200),
            Line("I", 3, 1, 150), Line("I", 4, 2, 200), Line("I", 5, 3, 50, "mới"),
        };
        var items = ChangeLogRules.Collapse(entries);
        Assert.Equal(3, items.Count);
        Assert.Equal(("vouchers", "U"), (items[0].Table, items[0].Op));
        var l1 = items.Single(i => i.Line == 1);
        Assert.Equal("U", l1.Op);
        Assert.Equal("3", l1.RowId);                                   // khoá mới của dòng ghi lại
        var f = Assert.Single(l1.Fields);
        Assert.Equal(("amount", "100", "150"), (f.Field, ChangeLogRules.Display(f.Old), ChangeLogRules.Display(f.New)));
        Assert.DoesNotContain(items, i => i.Line == 2);               // dòng 2 y nguyên → bỏ
        Assert.Equal("I", items.Single(i => i.Line == 3).Op);
    }

    [Fact]
    public void Pairs_lines_without_line_numbers_by_order_and_reports_leftovers()
    {
        static ChangeEntry L(string op, int id, decimal amount)
        {
            var side = op == "I" ? "[null, {0}]" : "[{0}, null]";
            return E("trade_lines", id.ToString(), op,
                $$"""{"id": {{string.Format(side, id)}}, "amount": {{string.Format(side, amount)}}}""", "vouchers", "9");
        }
        var items = ChangeLogRules.Collapse([L("D", 1, 10), L("D", 2, 20), L("D", 3, 30), L("I", 4, 11)]);
        Assert.Equal(3, items.Count);
        Assert.Single(items, i => i.Op == "U");
        Assert.Equal(2, items.Count(i => i.Op == "D"));
    }

    [Fact]
    public void Keeps_create_and_delete_of_parent_with_all_lines()
    {
        var created = ChangeLogRules.Collapse([E("vouchers", "7", "I", """{"voucher_no": [null, "PK001"]}"""), Line("I", 1, 1, 100), Line("I", 2, 2, 200)]);
        Assert.Equal(["I", "I", "I"], created.Select(i => i.Op));
        var deleted = ChangeLogRules.Collapse([Line("D", 1, 1, 100), E("vouchers", "7", "D", """{"voucher_no": ["PK001", null]}""")]);
        Assert.Equal(["D", "D"], deleted.Select(i => i.Op));
    }

    [Fact]
    public void Displays_values()
    {
        Assert.Null(ChangeLogRules.Display(null));
        Assert.Equal("Có", ChangeLogRules.Display(JsonValue.Create(true)));
        Assert.Equal("Không", ChangeLogRules.Display(JsonNode.Parse("false")));
        Assert.Equal("200000", ChangeLogRules.Display(JsonNode.Parse("200000.00")));
        Assert.Equal("0.5", ChangeLogRules.Display(JsonNode.Parse("0.50")));
        Assert.Equal("Hà Nội", ChangeLogRules.Display(JsonNode.Parse("\"Hà Nội\"")));
        Assert.Equal("[\"a\",\"b\"]", ChangeLogRules.Display(JsonNode.Parse("[\"a\", \"b\"]")));
        var parsed = ChangeLogRules.Parse("""{"is_active": [true, false]}""");
        Assert.Equal(("Có", "Không"), (ChangeLogRules.Display(parsed["is_active"][0]), ChangeLogRules.Display(parsed["is_active"][1])));
    }

    [Fact]
    public void Hides_identity_and_default_flags_when_adding()
    {
        var item = new ChangeItem("voucher_lines", "5", "I", 1, [
            new FieldChange("id", null, JsonValue.Create(5)), new FieldChange("voucher_id", null, JsonValue.Create(7)),
            new FieldChange("fx_adjust", null, JsonValue.Create(false)), new FieldChange("amount", null, JsonValue.Create(10)),
        ]);
        Assert.Equal(["amount"], ChangeLogRules.Visible(item).Select(f => f.Field));
        var upd = item with { Op = "U", Fields = [new FieldChange("fx_adjust", JsonValue.Create(true), JsonValue.Create(false))] };
        Assert.Single(ChangeLogRules.Visible(upd));                       // sửa thành Không vẫn hiện
    }

    [Theory]
    [InlineData("partners", "cat.view")]
    [InlineData("accounts", "cat.view")]
    [InlineData("vouchers", "voucher.view")]
    [InlineData("users", "sys.admin")]
    [InlineData("ai_providers", "ai.admin")]
    [InlineData("ledger_entries", null)]
    public void Maps_view_permission(string table, string? perm) => Assert.Equal(perm, ChangeLogRules.ViewPermission(table));

    [Fact]
    public void Labels_fields_and_tables()
    {
        Assert.Equal("Điện thoại", ChangeLogRules.FieldLabel("phone"));
        Assert.Equal("cot_moi", ChangeLogRules.FieldLabel("cot_moi"));
        Assert.Equal("Dòng hạch toán", ChangeLogRules.TableLabel("voucher_lines"));
    }
}
