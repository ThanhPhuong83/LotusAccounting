using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

public class AgentQualityTests
{
    private static ChangeEntry E(long id, long tx, string table, string op, string changes)
        => new() { Id = id, TxId = tx, TableName = table, RowId = id.ToString(), ParentTable = table == "vouchers" ? null : "vouchers", ParentId = table == "vouchers" ? null : "1", Op = op, Changes = changes };

    [Fact]
    public void Saving_without_changes_is_not_an_edit()
    {
        // Lưu lại: dòng bị xoá rồi ghi y nguyên (khoá mới), số phần mềm tự tính và diễn giải đổi.
        Assert.Empty(AgentQuality.Edits([
            E(1, 9, "trade_lines", "D", """{"id":[5,null],"line_no":[1,null],"item_id":[7,null],"quantity":[2,null],"cost_amount":[10,null]}"""),
            E(2, 9, "trade_lines", "I", """{"id":[null,6],"line_no":[null,1],"item_id":[null,7],"quantity":[null,2],"cost_amount":[null,12]}"""),
            E(3, 9, "vouchers", "U", """{"description":["a","b"],"status":["posted","draft"],"total_cost":[10,12]}""")], true));
    }

    [Fact]
    public void Edits_list_the_accounting_fields_over_several_saves()
    {
        var r = AgentQuality.Edits([
            E(1, 9, "trade_lines", "D", """{"line_no":[1,null],"item_id":[7,null],"account":["1561",null],"description":["x",null]}"""),
            E(2, 9, "trade_lines", "I", """{"line_no":[null,1],"item_id":[null,8],"account":[null,"1561"],"description":[null,"y"]}"""),
            E(3, 10, "vouchers", "U", """{"partner_id":[1,2]}""")], true);
        Assert.Equal(new[] { "Vật tư hàng hoá", "Đối tượng" }.Order(StringComparer.Ordinal), r);
        Assert.Contains(AgentQuality.Added, AgentQuality.Edits([E(1, 9, "voucher_lines", "I", """{"line_no":[null,2],"amount":[null,5]}""")], false));
        // Bút toán phần mềm dựng lại từ dòng hàng: không phải người sửa.
        Assert.Empty(AgentQuality.Edits([E(1, 9, "voucher_lines", "I", """{"line_no":[null,2],"amount":[null,5]}""")], true));
    }

    [Fact]
    public void Kept_rate_ignores_drafts_still_waiting()
    {
        Assert.Equal(("deleted", "edited", "kept", "pending"), (AgentQuality.State(true, true, false), AgentQuality.State(false, true, true), AgentQuality.State(false, false, true), AgentQuality.State(false, false, false)));
        Assert.Equal(66.7m, AgentQuality.KeptPct(4, 1, 1));
        Assert.Null(AgentQuality.KeptPct(0, 0, 0));
    }
}
