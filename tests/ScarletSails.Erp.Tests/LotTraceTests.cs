using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Truy xuất lô, thu hồi (159): mẫu số lô, truy xuôi / truy ngược trên đồ thị giả, quy tắc hồ sơ thu hồi.</summary>
public class LotTraceTests
{
    [Fact]
    public void Lot_number_template_validates_and_formats()
    {
        LotNumbers.Validate("LO", "yyMM", 4);
        LotNumbers.Validate("", "none", 2);
        Assert.Throws<ErpException>(() => LotNumbers.Validate("L 1", "yyMM", 4));          // khoảng trắng
        Assert.Throws<ErpException>(() => LotNumbers.Validate("LÔ", "yyMM", 4));           // có dấu
        Assert.Throws<ErpException>(() => LotNumbers.Validate("ABCDEFGHIJK", "yyMM", 4));  // quá 10 ký tự
        Assert.Throws<ErpException>(() => LotNumbers.Validate("L", "MMyy", 4));
        Assert.Throws<ErpException>(() => LotNumbers.Validate("L", "yyMM", 1));
        Assert.Throws<ErpException>(() => LotNumbers.Validate("L", "yyMM", 9));
        var d = new DateTime(2026, 3, 7);
        Assert.Equal("LO2603", LotNumbers.Period("LO", "yyMM", d));
        Assert.Equal("LO-260307", LotNumbers.Period("LO-", "yyMMdd", d));
        Assert.Equal("L2026", LotNumbers.Period("L", "yyyy", d));
        Assert.Equal("L", LotNumbers.Period("L", "none", d));
        Assert.Equal("LO2603007", LotNumbers.Format("LO2603", 7, 3));
        Assert.Equal("LO26031000", LotNumbers.Format("LO2603", 1000, 3));                  // vượt số chữ số: không cắt
        Assert.Null(LotNumbers.Clean("   ", "Dòng 1"));
        Assert.Equal("A-1", LotNumbers.Clean(" A-1 ", "Dòng 1"));
        Assert.Throws<ErpException>(() => LotNumbers.Clean(new string('x', 61), "Dòng 1"));
    }

    /// <summary>Đồ thị giả: lô (khoá) → mặt hàng + số lô; lần xuất; sản phẩm; hàng trả lại; lô vào.</summary>
    private sealed class FakeGraph : ILotGraph
    {
        public Dictionary<string, (LotNode Node, string Lot)> Lots { get; } = [];
        public List<LotUse> Uses { get; } = [];
        public List<LotLink> Products { get; } = [];
        public List<LotReturn> Returns { get; } = [];
        public List<LotLink> Parents { get; } = [];
        public int UseCalls { get; private set; }

        public LotNode Lot(long id, string lot)
        {
            var n = LotNode.Line(id);
            Lots[n.Key] = (n, lot);
            return n;
        }

        public LotUse Use(long id, LotNode from, string kind, int? partner = null, decimal qty = 1)
        {
            var u = new LotUse(id, from, kind, id, kind == "sale" ? "HD" : "XK", $"V{id}", 1, new DateTime(2026, 1, 1).AddDays(id), qty, partner, null);
            Uses.Add(u);
            return u;
        }

        public Task<IReadOnlyList<LotNode>> SameLotAsync(IReadOnlyCollection<LotNode> nodes)
        {
            var lots = nodes.Select(n => Lots[n.Key].Lot).ToHashSet();
            return Task.FromResult<IReadOnlyList<LotNode>>(nodes.Concat(Lots.Values.Where(l => lots.Contains(l.Lot)).Select(l => l.Node)).DistinctBy(n => n.Key).ToList());
        }

        public Task<IReadOnlyList<LotUse>> UsesAsync(IReadOnlyCollection<LotNode> nodes)
        {
            UseCalls++;
            var keys = nodes.Select(n => n.Key).ToHashSet();
            return Task.FromResult<IReadOnlyList<LotUse>>(Uses.Where(u => keys.Contains(u.From.Key)).ToList());
        }

        public Task<IReadOnlyList<LotLink>> ProductsAsync(IReadOnlyCollection<LotUse> uses)
        {
            var ids = uses.Select(u => u.LineId).ToHashSet();
            return Task.FromResult<IReadOnlyList<LotLink>>(Products.Where(p => p.UseLineId is long l && ids.Contains(l)).ToList());
        }

        public Task<IReadOnlyList<LotReturn>> ReturnsAsync(IReadOnlyCollection<LotUse> sales)
        {
            var ids = sales.Select(u => u.LineId).ToHashSet();
            return Task.FromResult<IReadOnlyList<LotReturn>>(Returns.Where(r => ids.Contains(r.SaleLineId)).ToList());
        }

        public Task<IReadOnlyList<LotLink>> ParentsAsync(IReadOnlyCollection<LotNode> nodes)
        {
            var keys = nodes.Select(n => n.Key).ToHashSet();
            return Task.FromResult<IReadOnlyList<LotLink>>(Parents.Where(p => keys.Contains(p.Child.Key)).ToList());
        }
    }

    [Fact]
    public async Task Forward_trace_follows_same_lot_production_and_returns()
    {
        var g = new FakeGraph();
        var m1 = g.Lot(1, "M-A");      // NVL lô M-A nhập 2 lần
        var m2 = g.Lot(2, "M-A");
        g.Lot(3, "M-B");               // lô khác: không liên quan
        var tp = g.Lot(10, "TP-1");    // thành phẩm làm từ M-A
        var tl = g.Lot(20, "TP-1");    // khách trả lại thành phẩm (cùng số lô)
        var x = g.Use(100, m2, "production");
        g.Products.Add(new LotLink(m2, tp, "production", "LSX1", x.LineId));
        g.Use(101, m1, "sale", partner: 7, qty: 4);
        var s = g.Use(102, tp, "sale", partner: 8, qty: 5);
        g.Returns.Add(new LotReturn(s.LineId, tl, 2));
        g.Use(103, tl, "sale", partner: 9, qty: 1);          // bán lại hàng trả lại
        g.Use(104, tp, "transfer");

        var r = await LotTrace.ForwardAsync(g, [m1]);
        Assert.False(r.Truncated);
        Assert.Equal(["L1", "L2", "L10", "L20"], r.Nodes.Keys.OrderBy(k => int.Parse(k[1..])).ToList());
        Assert.Equal(("root", 0), (r.Nodes["L2"].Relation, r.Nodes["L2"].Depth));
        Assert.Equal(("derived", 1), (r.Nodes["L10"].Relation, r.Nodes["L10"].Depth));
        Assert.Equal("derived", r.Nodes["L20"].Relation);   // cùng số lô thành phẩm — gộp ở bậc dẫn xuất
        Assert.Equal(5, r.Uses.Count);
        Assert.Contains(r.Links, l => l.Kind == "production" && l.Child.Key == "L10");
        Assert.Contains(r.Links, l => l.Kind == "return" && l.Parent.Key == "L10" && l.Child.Key == "L20");
        var cus = LotTrace.Customers(r);
        Assert.Equal([(7, 4m, 0m), (8, 5m, 2m), (9, 1m, 0m)], cus.Select(c => (c.Sale.PartnerId!.Value, c.Sale.Quantity, c.Returned)).ToList());
    }

    [Fact]
    public async Task Forward_trace_marks_returned_lot_without_same_number_and_stops_on_cycles()
    {
        var g = new FakeGraph();
        var a = g.Lot(1, "A");
        var back = g.Lot(2, "A-TL");                     // lô trả lại khác số (dữ liệu cũ)
        var s = g.Use(10, a, "delivery", partner: 1);
        g.Returns.Add(new LotReturn(s.LineId, back, 1));
        // vòng: A → (lắp ráp) → B → (tháo dỡ) → A
        var b = g.Lot(3, "B");
        var u1 = g.Use(11, a, "assembly");
        g.Products.Add(new LotLink(a, b, "assembly", "LR1", u1.LineId));
        var u2 = g.Use(12, b, "assembly");
        g.Products.Add(new LotLink(b, a, "assembly", "LR2", u2.LineId));
        var r = await LotTrace.ForwardAsync(g, [a]);
        Assert.Equal("returned", r.Nodes["L2"].Relation);
        Assert.Equal("derived", r.Nodes["L3"].Relation);
        Assert.Equal("root", r.Nodes["L1"].Relation);    // không ghi đè lô gốc khi gặp lại
        Assert.False(r.Truncated);
        Assert.True(g.UseCalls <= 3);
    }

    [Fact]
    public async Task Forward_trace_truncates_deep_chains()
    {
        var g = new FakeGraph();
        var prev = g.Lot(1, "C0");
        for (var k = 1; k <= LotTrace.MaxDepth + 5; k++)
        {
            var next = g.Lot(1 + k, $"C{k}");
            var u = g.Use(1000 + k, prev, "production");
            g.Products.Add(new LotLink(prev, next, "production", null, u.LineId));
            prev = next;
        }
        var r = await LotTrace.ForwardAsync(g, [LotNode.Line(1)]);
        Assert.True(r.Truncated);
        Assert.Equal(LotTrace.MaxDepth + 1, r.Nodes.Count);
    }

    [Fact]
    public async Task Backward_trace_finds_sources()
    {
        var g = new FakeGraph();
        var m = g.Lot(1, "M-A");
        var lk = g.Lot(2, "LK-1");
        var tp = g.Lot(3, "TP-1");
        var tp2 = g.Lot(4, "TP-1");
        var tl = g.Lot(5, "TP-1");
        g.Parents.Add(new LotLink(m, tp, "production", "LSX1", 100));
        g.Parents.Add(new LotLink(lk, tp2, "assembly", "LR1", 101));
        g.Parents.Add(new LotLink(tp, tl, "return", "HD1", 102));
        var r = await LotTrace.BackwardAsync(g, [tl]);
        Assert.Equal(["L1", "L2"], r.Nodes.Where(n => n.Value.Relation == "source").Select(n => n.Key).OrderBy(k => k).ToList());
        Assert.Equal(3, r.Nodes.Count(n => n.Value.Relation == "root"));
        Assert.Empty(r.Uses);
    }

    [Fact]
    public void Recall_rules()
    {
        var d = new DateTime(2026, 4, 20);
        RecallRules.ValidateCustomer("pending", null, null, d);
        RecallRules.ValidateCustomer("notified", d, null, d);
        RecallRules.ValidateCustomer("closed", null, "Khach da dung het", d);
        Assert.Throws<ErpException>(() => RecallRules.ValidateCustomer("done", null, null, d));
        Assert.Throws<ErpException>(() => RecallRules.ValidateCustomer("notified", null, null, d));
        Assert.Throws<ErpException>(() => RecallRules.ValidateCustomer("returned", d.AddDays(-1), null, d));
        Assert.Throws<ErpException>(() => RecallRules.ValidateCustomer("closed", null, " ", d));
        RecallRules.ValidateClose(0, 0, false, "Xong");
        RecallRules.ValidateClose(0, 5, true, "Danh gia lai");
        Assert.Throws<ErpException>(() => RecallRules.ValidateClose(1, 0, false, "Xong"));
        Assert.Throws<ErpException>(() => RecallRules.ValidateClose(0, 5, false, "Xong"));
        Assert.Throws<ErpException>(() => RecallRules.ValidateClose(0, 0, false, null));
        Assert.Equal("TH2604-0012", RecallRules.Number(d, 12));
        Assert.Equal("Đã thu hồi", RecallRules.StatusName("returned"));
    }
}
