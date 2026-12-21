using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>Hành trình đơn đặt hàng bán: tiến độ từng bước, bước đang dừng, chia số sản xuất cho dòng.</summary>
public class OrderJourneyTests
{
    private static readonly DateTime Today = new(2026, 12, 21);

    private static JourneyHead Head(string status = "open", DateTime? delivery = null, string? quote = null, string approval = "none",
        int prod = 0, int prodLate = 0, int picks = 0, int dms = 0, int dmsPending = 0, int invoices = 0, int eUsed = 0, int eIssued = 0, int eErr = 0,
        decimal invAmount = 0, decimal paid = 0, decimal overdue = 0, int maxDays = 0) =>
        new(status, delivery, Today, quote, approval, prod, prodLate, picks, dms, dmsPending, invoices, eUsed, eIssued, eErr, invAmount, paid, overdue, maxDays);

    private static JourneyLine Line(decimal qty, decimal value = 100, decimal? produceNeed = null, decimal? produced = null, decimal pickNeed = 0,
        decimal picked = 0, decimal shortQty = 0, decimal delivered = 0, decimal draftDelivered = 0, decimal dmsShipped = 0, decimal dmsReceived = 0,
        decimal invoiced = 0, decimal draftInvoiced = 0) =>
        new(qty, value, produceNeed, produced, pickNeed, picked, shortQty, delivered, draftDelivered, dmsShipped, dmsReceived, invoiced, draftInvoiced);

    private static JourneyStage S(List<JourneyStage> s, string key) => s.Single(x => x.Key == key);

    [Fact]
    public void New_order_waits_at_delivery_and_skips_steps_not_used()
    {
        var s = OrderJourneyRules.Stages(Head(), [Line(10)]);
        Assert.Equal(["quote", "order", "approval", "production", "pick", "delivery", "invoice", "payment"], s.Select(x => x.Key));
        Assert.Equal(OrderJourneyRules.Skip, S(s, "quote").State);
        Assert.Equal(OrderJourneyRules.Skip, S(s, "approval").State);
        Assert.Equal(OrderJourneyRules.Skip, S(s, "production").State);
        Assert.Equal(OrderJourneyRules.Skip, S(s, "pick").State);
        Assert.Equal(OrderJourneyRules.Todo, S(s, "delivery").State);
        Assert.Equal("delivery", OrderJourneyRules.Current(s)!.Key);
    }

    [Fact]
    public void Progress_is_weighted_by_line_value()
    {
        // Dòng 1 (giá trị 300) giao đủ, dòng 2 (giá trị 100) giao một nửa → 87,5% giá trị.
        var p = OrderJourneyRules.Progress([(10m, 10m, 300m), (4m, 2m, 100m)]);
        Assert.Equal(2, p.Lines);
        Assert.Equal(1, p.Full);
        Assert.Equal(1, p.Partial);
        Assert.Equal(87.5m, p.Percent);
        // Giao vượt số đặt không vượt 100%; dòng tặng (giá trị 0) vẫn được tính.
        var q = OrderJourneyRules.Progress([(5m, 8m, 0m), (5m, 0m, 0m)]);
        Assert.Equal(50m, q.Percent);
        Assert.Equal(1, q.Full);
    }

    [Fact]
    public void Late_delivery_is_a_problem_only_while_order_is_open()
    {
        var late = OrderJourneyRules.Stages(Head(delivery: Today.AddDays(-3)), [Line(10, delivered: 4)]);
        var d = S(late, "delivery");
        Assert.Equal(OrderJourneyRules.Problem, d.State);
        Assert.Contains("Trễ hạn giao 3 ngày", d.Issue);
        Assert.Equal(40m, d.Percent);

        var done = OrderJourneyRules.Stages(Head(delivery: Today.AddDays(-3)), [Line(10, delivered: 10)]);
        Assert.Equal(OrderJourneyRules.Done, S(done, "delivery").State);
        Assert.Equal("Đã giao đủ", S(done, "delivery").Text);

        var two = OrderJourneyRules.Stages(Head(), [Line(10, 300, delivered: 10), Line(4, 100, delivered: 2)]);
        Assert.Equal("Đã giao 87,5% giá trị (1/2 dòng đủ, 1/2 dòng một phần)", S(two, "delivery").Text);

        var cancelled = OrderJourneyRules.Stages(Head("cancelled", Today.AddDays(-3)), [Line(10, delivered: 4)]);
        Assert.NotEqual(OrderJourneyRules.Problem, S(cancelled, "delivery").State);
        Assert.Equal(OrderJourneyRules.Problem, S(cancelled, "order").State);
    }

    [Fact]
    public void Approval_states()
    {
        Assert.Equal(OrderJourneyRules.Todo, S(OrderJourneyRules.Stages(Head(approval: "required"), [Line(1)]), "approval").State);
        Assert.Equal(OrderJourneyRules.Doing, S(OrderJourneyRules.Stages(Head(approval: "pending"), [Line(1)]), "approval").State);
        Assert.Equal(OrderJourneyRules.Done, S(OrderJourneyRules.Stages(Head(approval: "approved"), [Line(1)]), "approval").State);
        var stale = S(OrderJourneyRules.Stages(Head(approval: "stale"), [Line(1)]), "approval");
        Assert.Equal(OrderJourneyRules.Problem, stale.State);
        Assert.NotNull(stale.Issue);
        // Chưa gửi duyệt: đơn dừng ở bước duyệt dù chưa giao.
        Assert.Equal("approval", OrderJourneyRules.Current(OrderJourneyRules.Stages(Head(approval: "required"), [Line(1)]))!.Key);
    }

    [Fact]
    public void Production_and_picking_steps()
    {
        var s = OrderJourneyRules.Stages(Head(prod: 1, picks: 1),
            [Line(10, produceNeed: 10, produced: 6, pickNeed: 6, picked: 6), Line(5, pickNeed: 5, picked: 0)]);
        Assert.Equal(OrderJourneyRules.Doing, S(s, "production").State);
        Assert.Equal(60m, S(s, "production").Percent);
        Assert.Equal(OrderJourneyRules.Doing, S(s, "pick").State);
        Assert.Equal("production", OrderJourneyRules.Current(s)!.Key);

        var late = OrderJourneyRules.Stages(Head(prod: 2, prodLate: 1), [Line(10, produceNeed: 10, produced: 2)]);
        Assert.Equal(OrderJourneyRules.Problem, S(late, "production").State);

        var shortPick = OrderJourneyRules.Stages(Head(picks: 1), [Line(10, pickNeed: 10, picked: 8, shortQty: 2)]);
        Assert.Equal(OrderJourneyRules.Problem, S(shortPick, "pick").State);
    }

    [Fact]
    public void Customer_short_receipt_and_einvoice_error_are_problems()
    {
        var s = OrderJourneyRules.Stages(Head(dms: 1, invoices: 1, eUsed: 1, eErr: 1, invAmount: 1000),
            [Line(10, delivered: 10, dmsShipped: 10, dmsReceived: 8, invoiced: 10)]);
        Assert.Equal(OrderJourneyRules.Problem, S(s, "delivery").State);
        Assert.Contains("nhận thiếu", S(s, "delivery").Issue);
        Assert.Equal(OrderJourneyRules.Problem, S(s, "invoice").State);
    }

    [Fact]
    public void Payment_follows_invoices()
    {
        var none = OrderJourneyRules.Stages(Head(), [Line(10)]);
        Assert.Equal(OrderJourneyRules.Todo, S(none, "payment").State);

        var part = OrderJourneyRules.Stages(Head(invoices: 1, invAmount: 1000, paid: 400), [Line(10, delivered: 10, invoiced: 10)]);
        Assert.Equal(OrderJourneyRules.Doing, S(part, "payment").State);
        Assert.Equal(40m, S(part, "payment").Percent);
        Assert.Equal("payment", OrderJourneyRules.Current(part)!.Key);

        // Đã thu hết hoá đơn đã lập nhưng đơn còn phần chưa lập hoá đơn: chưa xong.
        var notAll = OrderJourneyRules.Stages(Head(invoices: 1, invAmount: 500, paid: 500), [Line(10, delivered: 10, invoiced: 5)]);
        Assert.Equal(OrderJourneyRules.Doing, S(notAll, "payment").State);

        var overdue = OrderJourneyRules.Stages(Head(invoices: 1, invAmount: 1000, paid: 0, overdue: 1000, maxDays: 12),
            [Line(10, delivered: 10, invoiced: 10)]);
        Assert.Equal(OrderJourneyRules.Problem, S(overdue, "payment").State);
        Assert.Contains("12 ngày", S(overdue, "payment").Issue);

        var all = OrderJourneyRules.Stages(Head("done", invoices: 1, invAmount: 1000, paid: 1000), [Line(10, delivered: 10, invoiced: 10)]);
        Assert.Null(OrderJourneyRules.Current(all));
    }

    [Fact]
    public void Allocate_fills_lines_in_order_and_puts_excess_on_last()
    {
        Assert.Equal([10m, 3m], OrderJourneyRules.Allocate([10m, 5m], 13m));
        Assert.Equal([10m, 7m], OrderJourneyRules.Allocate([10m, 5m], 17m));
        Assert.Equal([0m, 0m], OrderJourneyRules.Allocate([10m, 5m], 0m));
        Assert.Equal([4m], OrderJourneyRules.Allocate([10m], 4m));
    }

    private static PurchaseJourneyHead PHead(string status = "open", DateTime? delivery = null, string? request = null, string? quote = null,
        string approval = "none", int wmsOpen = 0, int qc = 0, int qcPending = 0, decimal qcRejected = 0, int await_ = 0,
        decimal invAmount = 0, decimal paid = 0, decimal overdue = 0, int maxDays = 0) =>
        new(status, delivery, Today, request, quote, approval, wmsOpen, qc, qcPending, qcRejected, await_, invAmount, paid, overdue, maxDays);

    private static JourneyLine PLine(decimal qty, decimal value = 100, decimal received = 0, decimal draftReceived = 0, decimal invoiced = 0,
        decimal draftInvoiced = 0, decimal awaitInvoice = 0) =>
        new(qty, value, null, null, 0, 0, 0, received, draftReceived, 0, 0, invoiced, draftInvoiced, awaitInvoice);

    [Fact]
    public void Purchase_order_steps_and_current()
    {
        var s = OrderJourneyRules.PurchaseStages(PHead(request: "DN01", quote: "BG01"), [PLine(10)]);
        Assert.Equal(["request", "quote", "order", "approval", "receive", "qc", "invoice", "payment"], s.Select(x => x.Key));
        Assert.Equal(OrderJourneyRules.Done, S(s, "request").State);
        Assert.Equal(OrderJourneyRules.Done, S(s, "quote").State);
        Assert.Equal(OrderJourneyRules.Skip, S(s, "qc").State);
        Assert.Equal("receive", OrderJourneyRules.Current(s)!.Key);
        Assert.Equal("Chưa nhận", S(s, "receive").Text);
        Assert.Equal("Trả tiền", S(s, "payment").Label);
    }

    [Fact]
    public void Late_supplier_and_goods_before_invoice()
    {
        var late = OrderJourneyRules.PurchaseStages(PHead(delivery: Today.AddDays(-4)), [PLine(10, received: 6)]);
        Assert.Equal(OrderJourneyRules.Problem, S(late, "receive").State);
        Assert.Contains("giao trễ 4 ngày", S(late, "receive").Issue);

        // Hàng về đủ trên hoá đơn mua "hàng về trước": chưa tính là đã nhận hoá đơn.
        var s = OrderJourneyRules.PurchaseStages(PHead(await_: 1, invAmount: 1000), [PLine(10, received: 10, invoiced: 10, awaitInvoice: 10)]);
        Assert.Equal(OrderJourneyRules.Done, S(s, "receive").State);
        Assert.Equal(OrderJourneyRules.Todo, S(s, "invoice").State);
        Assert.Contains("chờ hoá đơn", S(s, "invoice").Text);
        Assert.Equal("invoice", OrderJourneyRules.Current(s)!.Key);
    }

    [Fact]
    public void Quality_check_states()
    {
        Assert.Equal(OrderJourneyRules.Doing, S(OrderJourneyRules.PurchaseStages(PHead(qc: 2, qcPending: 1), [PLine(10, received: 10)]), "qc").State);
        Assert.Equal(OrderJourneyRules.Done, S(OrderJourneyRules.PurchaseStages(PHead(qc: 2), [PLine(10, received: 10)]), "qc").State);
        var bad = S(OrderJourneyRules.PurchaseStages(PHead(qc: 1, qcRejected: 3), [PLine(10, received: 10)]), "qc");
        Assert.Equal(OrderJourneyRules.Problem, bad.State);
        Assert.Contains("3 hàng không đạt", bad.Issue);
    }

    [Fact]
    public void Supplier_payment_wording_and_overdue()
    {
        var s = OrderJourneyRules.PurchaseStages(PHead(invAmount: 1_000_000, paid: 400_000, overdue: 600_000, maxDays: 5),
            [PLine(10, received: 10, invoiced: 10)]);
        var p = S(s, "payment");
        Assert.Equal(OrderJourneyRules.Problem, p.State);
        Assert.Equal("Đã trả 400.000/1.000.000 đ của hoá đơn đã nhận", p.Text);
        Assert.Contains("Quá hạn trả nhà cung cấp 600.000 đ", p.Issue);

        var done = OrderJourneyRules.PurchaseStages(PHead("done", invAmount: 1000, paid: 1000), [PLine(10, received: 10, invoiced: 10)]);
        Assert.Null(OrderJourneyRules.Current(done));
    }
}
