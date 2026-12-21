namespace ScarletSails.Erp.Api.Domain;

/// <summary>Số liệu một dòng đơn bán dùng để tính tiến độ từng bước (null = bước không áp dụng cho dòng này).</summary>
/// <param name="Value">Giá trị dòng (VND, sau chiết khấu, chưa thuế) — trọng số khi tính phần trăm.</param>
/// <param name="ProduceNeed">Số đã đưa vào lệnh sản xuất (theo vụ việc của đơn, chia cho các dòng cùng mặt hàng theo thứ tự dòng); null = không sản xuất.</param>
/// <param name="PickNeed">Số cần soạn trên các phiếu soạn kho chưa huỷ; 0 = không soạn qua kho theo việc.</param>
public sealed record JourneyLine(decimal Qty, decimal Value, decimal? ProduceNeed, decimal? Produced, decimal PickNeed, decimal Picked, decimal Short,
    decimal Delivered, decimal DraftDelivered, decimal DmsShipped, decimal DmsReceived, decimal Invoiced, decimal DraftInvoiced);

/// <summary>Số liệu chung của đơn cho từng bước.</summary>
/// <param name="Approval">none: không theo quy trình duyệt; required: phải duyệt mà chưa gửi; pending; approved; rejected;
/// stale: đã duyệt nhưng đơn sửa tăng tiền vượt số đã duyệt.</param>
/// <param name="EInvoiceUsed">Đơn vị có dùng hoá đơn điện tử (có ít nhất một hoá đơn của đơn đã lập hoá đơn điện tử).</param>
public sealed record JourneyHead(string Status, DateTime? DeliveryDate, DateTime Today, string? QuoteNo, string Approval,
    int ProductionOrders, int ProductionLate, int Picks, int DmsDeliveries, int DmsPending,
    int Invoices, int EInvoiceUsed, int EInvoiceIssued, int EInvoiceErrors,
    decimal InvoiceAmount, decimal Paid, decimal Overdue, int MaxDaysOverdue);

/// <param name="State">skip: không áp dụng; todo: chưa làm; doing: đang làm; done: xong; problem: có vướng (xem Issue).</param>
/// <param name="Percent">Phần đã xong theo giá trị dòng (0–100); null khi không tính theo số lượng.</param>
public sealed record JourneyStage(string Key, string Label, string State, string Text, string? Issue, decimal? Percent);

/// <summary>Tiến độ một bước tính trên các dòng: số dòng xong đủ, dòng làm một phần, phần trăm theo giá trị.</summary>
public sealed record JourneyProgress(int Lines, int Full, int Partial, decimal Percent)
{
    public bool None => Full == 0 && Partial == 0;
    public bool All => Lines > 0 && Full == Lines;
}

/// <summary>
/// Hành trình đơn đặt hàng bán: các bước báo giá → đơn → duyệt → sản xuất → soạn kho → giao hàng → hoá đơn → thu tiền,
/// trạng thái từng bước (chưa làm / đang làm / xong / có vướng / không áp dụng) và bước đơn đang dừng.
/// </summary>
public static class OrderJourneyRules
{
    public const string Skip = "skip", Todo = "todo", Doing = "doing", Done = "done", Problem = "problem";

    public static JourneyProgress Progress(IEnumerable<(decimal Need, decimal Got, decimal Value)> rows)
    {
        var list = rows.Where(r => r.Need > 0).ToList();
        if (list.Count == 0) return new JourneyProgress(0, 0, 0, 0);
        int full = 0, part = 0;
        decimal weight = 0, done = 0;
        foreach (var (need, got, value) in list)
        {
            var g = Math.Clamp(got, 0, need);
            if (g >= need) full++;
            else if (g > 0) part++;
            var w = value > 0 ? value : 1;
            weight += w;
            done += w * g / need;
        }
        // Dòng không có giá trị (hàng tặng) tính trọng số 1 để vẫn có mặt; đơn chỉ toàn hàng tặng thì chia đều.
        if (list.All(r => r.Value <= 0)) weight = list.Count;
        return new JourneyProgress(list.Count, full, part, weight == 0 ? 0 : Math.Round(done * 100 / weight, 1));
    }

    private static string StateOf(JourneyProgress p) => p.All ? Done : p.None ? Todo : Doing;

    /// <summary>"Đã giao 60% giá trị (1/2 dòng đủ, 1/2 dòng một phần)"; xong hết: "Đã giao đủ 2 dòng"; chưa: "Chưa giao".</summary>
    private static string Lines(JourneyProgress p, string verb)
    {
        if (p.None) return $"Chưa {verb}";
        if (p.All) return p.Lines == 1 ? $"Đã {verb} đủ" : $"Đã {verb} đủ {p.Lines} dòng";
        if (p.Lines == 1) return $"Đã {verb} một phần ({Pct(p.Percent)}%)";
        var parts = new List<string>();
        if (p.Full > 0) parts.Add($"{p.Full}/{p.Lines} dòng đủ");
        if (p.Partial > 0) parts.Add($"{p.Partial}/{p.Lines} dòng một phần");
        return $"Đã {verb} {Pct(p.Percent)}% giá trị ({string.Join(", ", parts)})";
    }

    public static List<JourneyStage> Stages(JourneyHead h, IReadOnlyList<JourneyLine> lines)
    {
        var open = h.Status == "open";
        var cancelled = h.Status == "cancelled";
        var stages = new List<JourneyStage>();

        // 1. Báo giá
        stages.Add(h.QuoteNo is null
            ? new("quote", "Báo giá", Skip, "Đơn lập thẳng, không qua báo giá", null, null)
            : new("quote", "Báo giá", Done, $"Lập từ báo giá {h.QuoteNo}", null, null));

        // 2. Đơn hàng
        stages.Add(h.Status switch
        {
            "draft" => new("order", "Đơn hàng", Doing, "Đơn nháp — chưa chuyển Đang thực hiện", null, null),
            "cancelled" => new("order", "Đơn hàng", Problem, "Đơn đã huỷ", "Đơn đã huỷ: không giao, không lập hoá đơn tiếp.", null),
            "done" => new("order", "Đơn hàng", Done, "Đơn đã hoàn thành", null, null),
            _ => new("order", "Đơn hàng", Done, "Đơn đang thực hiện", null, null),
        });

        // 3. Phê duyệt
        stages.Add(h.Approval switch
        {
            "required" => new("approval", "Phê duyệt", cancelled ? Skip : Todo, "Đơn thuộc quy trình duyệt nhưng chưa gửi duyệt", null, null),
            "pending" => new("approval", "Phê duyệt", Doing, "Đang chờ duyệt", null, null),
            "approved" => new("approval", "Phê duyệt", Done, "Đã duyệt", null, null),
            "rejected" => new("approval", "Phê duyệt", Problem, "Bị từ chối", "Đơn bị từ chối duyệt: sửa đơn rồi gửi duyệt lại.", null),
            "stale" => new("approval", "Phê duyệt", Problem, "Đã duyệt số tiền nhỏ hơn tổng tiền hiện tại",
                "Đơn đã sửa tăng tiền sau khi duyệt: gửi duyệt lại trước khi giao, lập hoá đơn.", null),
            _ => new("approval", "Phê duyệt", Skip, "Không thuộc quy trình duyệt", null, null),
        });

        // 4. Sản xuất (lệnh theo vụ việc của đơn)
        var prodLines = lines.Where(l => l.ProduceNeed is > 0).ToList();
        if (h.ProductionOrders == 0 || prodLines.Count == 0)
            stages.Add(new("production", "Sản xuất", Skip, "Không có lệnh sản xuất theo đơn", null, null));
        else
        {
            var p = Progress(prodLines.Select(l => (l.ProduceNeed!.Value, l.Produced ?? 0, l.Value)));
            var text = Lines(p, "sản xuất") + $" — {h.ProductionOrders} lệnh";
            var late = h.ProductionLate > 0 && !p.All && !cancelled;
            stages.Add(new("production", "Sản xuất", late ? Problem : StateOf(p), text,
                late ? $"{h.ProductionLate} lệnh sản xuất đã quá ngày hoàn thành dự kiến mà chưa xong." : null, p.Percent));
        }

        // 5. Soạn kho (kho quản lý theo việc)
        var pickLines = lines.Where(l => l.PickNeed > 0).ToList();
        if (h.Picks == 0 || pickLines.Count == 0)
            stages.Add(new("pick", "Soạn kho", Skip, "Không soạn qua kho theo việc", null, null));
        else
        {
            var p = Progress(pickLines.Select(l => (l.PickNeed, l.Picked, l.Value)));
            var shortQty = pickLines.Sum(l => l.Short);
            stages.Add(new("pick", "Soạn kho", shortQty > 0 && !cancelled ? Problem : StateOf(p), Lines(p, "soạn") + $" — {h.Picks} phiếu soạn",
                shortQty > 0 ? "Có hàng soạn thiếu (không tìm được hàng ở vị trí)." : null, p.Percent));
        }

        // 6. Giao hàng
        {
            var p = Progress(lines.Select(l => (l.Qty, l.Delivered, l.Value)));
            var issues = new List<string>();
            var lateDays = open && !p.All && h.DeliveryDate is { } dd && dd.Date < h.Today.Date ? (h.Today.Date - dd.Date).Days : 0;
            if (lateDays > 0) issues.Add($"Trễ hạn giao {lateDays} ngày (hẹn {Day(h.DeliveryDate)}).");
            var draft = lines.Sum(l => l.DraftDelivered);
            var text = Lines(p, "giao");
            if (draft > 0) text += " — có chứng từ giao còn nháp (chưa tính)";
            if (h.DmsDeliveries > 0)
            {
                var shipped = lines.Sum(l => l.DmsShipped);
                var received = lines.Sum(l => l.DmsReceived);
                text += h.DmsPending > 0 ? $" — {h.DmsPending}/{h.DmsDeliveries} phiếu chờ người giao xác nhận" : " — khách đã xác nhận nhận hàng";
                if (received < shipped) issues.Add("Khách nhận thiếu so với số giao (xem phiếu giao điểm bán).");
            }
            stages.Add(new("delivery", "Giao hàng", issues.Count > 0 && !cancelled ? Problem : StateOf(p), text,
                issues.Count > 0 ? string.Join(" ", issues) : null, p.Percent));
        }

        // 7. Hoá đơn
        {
            var p = Progress(lines.Select(l => (l.Qty, l.Invoiced, l.Value)));
            var text = Lines(p, "lập hoá đơn");
            if (lines.Sum(l => l.DraftInvoiced) > 0) text += " — có hoá đơn nháp (chưa tính)";
            string? issue = null;
            if (h.EInvoiceUsed > 0) text += $" — hoá đơn điện tử đã phát hành {h.EInvoiceIssued}/{h.Invoices}";
            if (h.EInvoiceErrors > 0) issue = $"{h.EInvoiceErrors} hoá đơn điện tử bị lỗi khi gửi — mở Hoá đơn điện tử để xử lý.";
            stages.Add(new("invoice", "Hoá đơn", issue is not null ? Problem : StateOf(p), text, issue, p.Percent));
        }

        // 8. Thu tiền (theo công nợ của các hoá đơn lập từ đơn)
        if (h.InvoiceAmount <= 0)
            stages.Add(new("payment", "Thu tiền", cancelled ? Skip : Todo, "Chưa có hoá đơn ghi sổ để thu", null, null));
        else
        {
            var paid = Math.Clamp(h.Paid, 0, h.InvoiceAmount);
            var pct = Math.Round(paid * 100 / h.InvoiceAmount, 1);
            var invoicedAll = stages[^1].State == Done;
            var state = paid >= h.InvoiceAmount ? (invoicedAll ? Done : Doing) : paid > 0 ? Doing : Todo;
            var text = $"Đã thu {Money(paid)}/{Money(h.InvoiceAmount)} đ của hoá đơn đã lập";
            if (paid >= h.InvoiceAmount && !invoicedAll) text += " — còn phần chưa lập hoá đơn";
            string? issue = h.Overdue > 0 ? $"Quá hạn thanh toán {Money(h.Overdue)} đ, lâu nhất {h.MaxDaysOverdue} ngày." : null;
            stages.Add(new("payment", "Thu tiền", issue is not null ? Problem : state, text, issue, pct));
        }
        return stages;

        static string Day(DateTime? d) => d is { } x ? x.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture) : "";
    }

    /// <summary>Bước đơn đang dừng: bước đầu tiên chưa xong (bỏ bước không áp dụng); mọi bước xong thì null.</summary>
    public static JourneyStage? Current(IReadOnlyList<JourneyStage> stages) =>
        stages.FirstOrDefault(s => s.State is Todo or Doing or Problem);

    /// <summary>
    /// Chia số của lệnh sản xuất (theo mặt hàng) cho các dòng đơn cùng mặt hàng theo thứ tự dòng: dòng trước nhận đủ rồi mới tới dòng sau,
    /// dòng cuối nhận phần dư (sản xuất nhiều hơn đặt).
    /// </summary>
    public static decimal[] Allocate(IReadOnlyList<decimal> lineQty, decimal total)
    {
        var r = new decimal[lineQty.Count];
        var left = Math.Max(total, 0);
        for (var i = 0; i < lineQty.Count; i++)
        {
            var take = i == lineQty.Count - 1 ? left : Math.Min(left, Math.Max(lineQty[i], 0));
            r[i] = take;
            left -= take;
        }
        return r;
    }

    private static readonly System.Globalization.CultureInfo Vn = System.Globalization.CultureInfo.GetCultureInfo("vi-VN");
    private static string Money(decimal v) => v.ToString("#,##0", Vn);
    private static string Pct(decimal v) => v.ToString("0.#", Vn);
}
