using System.Globalization;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Trạng thái một nghiệp vụ cuối kỳ của tháng: số cần hạch toán nếu chạy lúc này, đã chạy chưa, số liệu có đổi sau lần chạy.</summary>
public sealed record PeriodJobState(string Job, string Type, string Title, decimal? Fresh, bool Stale, bool HasRun, string? VoucherNo, DateTime? RunAt);

/// <summary>
/// Một mục kiểm tra trước khi khoá sổ. Severity: high = nên xử lý trước khi khoá; warn = cần xem lại; info = lưu ý; ok = đạt.
/// Route: màn hình xử lý (khoá trong registry của web).
/// </summary>
public sealed record CloseCheckItem(string Key, string Severity, string Title, string Detail, int Count = 0, decimal? Amount = null, string? Route = null);

/// <summary>Một tài khoản lệch: tồn kho / chi tiết đối tượng so với số dư sổ cái.</summary>
public sealed record CloseCheckGap(string Account, decimal Detail, decimal Ledger)
{
    public decimal Diff => Detail - Ledger;
}

/// <summary>Số đếm dấu hiệu bất thường theo quy tắc (màn Soát xét chứng từ bất thường).</summary>
public sealed record CloseCheckAnomaly(string Rule, string Name, string Severity, int Count);

/// <summary>Số liệu thô đọc từ sổ để đánh giá danh sách kiểm tra (tách khỏi CSDL để kiểm thử quy tắc).</summary>
public sealed record CloseCheckFacts
{
    public int Year { get; init; }
    public int Month { get; init; }
    public int Drafts { get; init; }
    /// <summary>Hoá đơn mua đọc từ tệp còn ở danh sách Chờ mã hàng (chưa lập chứng từ) có ngày trong tháng.</summary>
    public int ParkedInvoices { get; init; }
    /// <summary>Hoá đơn mua, phiếu nhập kho nhập từ Excel còn chờ mã hàng (251).</summary>
    public int ParkedExcel { get; init; }
    public decimal DraftAmount { get; init; }
    /// <summary>Số cặp hàng–kho tồn âm cuối tháng và ví dụ đầu tiên.</summary>
    public int NegativeStock { get; init; }
    public string? NegativeSample { get; init; }
    /// <summary>Hàng đã hết số lượng nhưng còn giá trị (lệch lẻ do làm tròn / giá xuất chưa tính lại).</summary>
    public int ResidualValue { get; init; }
    public decimal ResidualAmount { get; init; }
    /// <summary>Ngày sớm nhất có nhập / xuất kho thay đổi sau lần tính giá xuất kho gần nhất (null = đã tính).</summary>
    public DateTime? CostDirtyFrom { get; init; }
    public DateTime? RecalcAt { get; init; }
    /// <summary>Số dòng xuất kho trong tháng: hàng bình quân / hàng nhập trước xuất trước, đích danh.</summary>
    public int AverageOut { get; init; }
    public int OtherOut { get; init; }
    public IReadOnlyList<PeriodJobState> Jobs { get; init; } = [];
    /// <summary>Phát sinh Nợ 621, 622, 627 trong tháng (để biết có cần tính giá thành).</summary>
    public decimal ProductionCost { get; init; }
    /// <summary>Phiếu nhập thành phẩm khi báo hoàn thành (242) trong tháng: số phiếu, giá trị đang ghi sổ.</summary>
    public int ProvisionalReceipts { get; init; }
    public decimal ProvisionalAmount { get; init; }
    /// <summary>TK theo dõi đối tượng: số dư phần không gắn đối tượng (Detail = 0, Ledger = phần thiếu).</summary>
    public IReadOnlyList<CloseCheckGap> PartnerGaps { get; init; } = [];
    public int PartnerGapEntries { get; init; }
    /// <summary>TK hàng tồn kho: giá trị trên thẻ kho (Detail) so với số dư sổ cái (Ledger) cuối tháng.</summary>
    public IReadOnlyList<CloseCheckGap> StockGaps { get; init; } = [];
    public int StockAccounts { get; init; }
    public IReadOnlyList<CloseCheckAnomaly> Anomalies { get; init; } = [];
    /// <summary>Tháng trước có chứng từ mà chưa khoá sổ.</summary>
    public bool PreviousOpen { get; init; }
    /// <summary>Đơn vị dùng tỷ giá ghi sổ; ngày sớm nhất chứng từ ngoại tệ thay đổi trước các chứng từ ngoại tệ khác (072);
    /// số chứng từ ngoại tệ trong tháng từ ngày đó (có thể sai VND / chênh lệch 515, 635).</summary>
    public bool FxBook { get; init; }
    public DateTime? FxDirtyFrom { get; init; }
    public int FxStale { get; init; }
    /// <summary>Giao dịch nội bộ (167) của chứng từ gốc trong tháng: số quan hệ đang hoạt động (0 → bỏ mục), phiếu đối ứng nháp ở đơn vị này,
    /// chưa lập được / chưa lập, gốc đổi / huỷ hoặc đối ứng bị xoá.</summary>
    public int IntraRelations { get; init; }
    public int IntraDrafts { get; init; }
    public int IntraErrors { get; init; }
    public int IntraChanged { get; init; }
    /// <summary>Hợp đồng xây dựng (168) có chi phí đến cuối tháng mà chưa ghi nhận đến cuối tháng.</summary>
    public IReadOnlyList<string> ConstructionDue { get; init; } = [];
}

public static class CloseCheckRules
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private static string Money(decimal v) => v.ToString("#,0", Vi);
    private static string Day(DateTime d) => d.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture);
    private static readonly Dictionary<string, int> Rank = new() { ["high"] = 0, ["warn"] = 1, ["info"] = 2, ["ok"] = 3 };

    /// <summary>
    /// Sau khi tính giá xuất kho cho các tháng [first .. lastEnd]: nếu chỗ thay đổi sớm nhất nằm trong khoảng đã tính thì các tháng đó xong,
    /// nhưng các tháng sau vẫn phải tính lại (tồn đầu tháng sau đã đổi). Thay đổi trước khoảng tính hoặc sau khoảng tính: giữ nguyên.
    /// </summary>
    public static DateTime? DirtyAfterRecalc(DateTime? dirty, DateTime first, DateTime lastEnd)
        => dirty is { } d && d.Date >= first.Date && d.Date <= lastEnd.Date ? lastEnd.Date.AddDays(1) : dirty;

    /// <summary>
    /// Có chứng từ đổi trong lúc đang tính lại (từ ngày <paramref name="concurrentFrom"/>): phiên tính có thể chưa thấy dữ liệu đó → dấu "cần tính lại"
    /// không được muộn hơn ngày đó (dùng cho cả giá xuất kho và tỷ giá ghi sổ).
    /// </summary>
    public static DateTime? WithConcurrent(DateTime? next, DateTime? concurrentFrom)
        => concurrentFrom is { } c && (next is not { } n || c.Date < n.Date) ? c.Date : next;

    public static List<CloseCheckItem> Evaluate(CloseCheckFacts f)
    {
        var monthStart = new DateTime(f.Year, f.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        var label = $"{f.Month:00}/{f.Year}";
        var items = new List<CloseCheckItem>();

        // 1. Chứng từ nháp: chưa vào sổ; khoá rồi thì không ghi sổ được nữa.
        items.Add(f.Drafts > 0
            ? new("drafts", "high", $"{f.Drafts} chứng từ chưa ghi sổ trong tháng",
                $"Tổng {Money(f.DraftAmount)} đ chưa vào sổ. Ghi sổ (hoặc xoá chứng từ thừa) trước khi khoá — khoá rồi không ghi sổ được nữa.",
                f.Drafts, f.DraftAmount, "gl/post-batch")
            : new("drafts", "ok", "Chứng từ trong tháng đã ghi sổ hết", "Không còn chứng từ nháp."));
        if (f.ParkedInvoices > 0)
            items.Add(new("purchase-parked", "high", $"{f.ParkedInvoices} hoá đơn mua trong tháng đang chờ mã hàng",
                "Chưa lập chứng từ nên chưa có trong kho, công nợ, thuế GTGT. Thêm mã còn thiếu rồi lập hoá đơn mua.", f.ParkedInvoices, null, "purchase/xml-import"));
        if (f.ParkedExcel > 0)
            items.Add(new("trade-parked", "high", $"{f.ParkedExcel} chứng từ nhập từ Excel trong tháng đang chờ mã hàng",
                "Hoá đơn mua, phiếu nhập kho chưa lập nên chưa có trong kho, công nợ, thuế GTGT. Thêm mã còn thiếu rồi lập chứng từ.", f.ParkedExcel, null, "purchase/excel-import"));

        // 2. Giá xuất kho.
        var outs = f.AverageOut + f.OtherOut;
        if (outs > 0 && f.CostDirtyFrom is { } dirty && dirty.Date <= monthEnd)
        {
            var from = dirty.Date < monthStart ? $"từ tháng {dirty:MM'/'yyyy}" : $"từ ngày {Day(dirty)}";
            items.Add(f.AverageOut > 0
                ? new("cost-recalc", "high", "Chưa tính lại giá xuất kho",
                    $"Nhập / xuất kho thay đổi {from} sau lần tính giá gần nhất — {f.AverageOut} dòng xuất hàng bình quân trong tháng đang theo giá tạm. Chạy Tính giá xuất kho đến hết tháng {label}.",
                    f.AverageOut, null, "inventory/recalc-cost")
                : new("cost-recalc", "warn", "Nên tính lại giá xuất kho",
                    $"Nhập / xuất kho thay đổi {from} sau lần tính giá gần nhất. Hàng nhập trước xuất trước / đích danh: nếu có sửa lùi ngày, giá xuất của {f.OtherOut} dòng có thể chưa đúng.",
                    f.OtherOut, null, "inventory/recalc-cost"));
        }
        else
            items.Add(new("cost-recalc", "ok", outs > 0 ? "Giá xuất kho đã tính" : "Không có xuất kho trong tháng",
                outs > 0 ? (f.RecalcAt is { } at ? $"Lần tính gần nhất ngày {Day(at)}; không có thay đổi kho sau đó." : "Không có thay đổi kho cần tính lại.")
                         : "Không cần tính giá xuất kho."));

        // 3. Tồn kho âm / còn giá trị khi hết số lượng.
        items.Add(f.NegativeStock > 0
            ? new("negative-stock", "high", $"{f.NegativeStock} mặt hàng tồn âm cuối tháng",
                (f.NegativeSample is null ? "" : $"Ví dụ: {f.NegativeSample}. ") + "Kiểm tra chứng từ nhập bị thiếu hoặc xuất nhầm kho.",
                f.NegativeStock, null, "inventory/by-warehouse")
            : new("negative-stock", "ok", "Không có hàng tồn âm", $"Tồn kho cuối ngày {Day(monthEnd)} không âm."));
        if (f.ResidualValue > 0)
            items.Add(new("residual-value", "warn", $"{f.ResidualValue} mặt hàng hết số lượng nhưng còn giá trị",
                $"Tổng {Money(f.ResidualAmount)} đ còn treo trên TK hàng tồn kho. Tính lại giá xuất kho; còn lệch thì điều chỉnh bằng phiếu xuất giá trị.",
                f.ResidualValue, f.ResidualAmount, "inventory/stock-summary"));

        // 4. Tồn kho khớp sổ cái 152, 153, 155, 156.
        var stockGaps = f.StockGaps.Where(g => g.Diff != 0).ToList();
        items.Add(stockGaps.Count > 0
            ? new("stock-gl", "high", $"Giá trị tồn kho lệch sổ cái {stockGaps.Count} tài khoản",
                string.Join("; ", stockGaps.Take(4).Select(g => $"TK {g.Account}: kho {Money(g.Detail)}, sổ cái {Money(g.Ledger)} (lệch {Money(g.Diff)})"))
                + ". Thường do hạch toán thẳng vào TK hàng tồn kho bằng phiếu kế toán, hoặc đổi TK kho của mặt hàng sau khi đã phát sinh.",
                stockGaps.Count, stockGaps.Sum(g => Math.Abs(g.Diff)), "inventory/stock-summary")
            : new("stock-gl", "ok", "Tồn kho khớp sổ cái", f.StockAccounts > 0
                ? $"{f.StockAccounts} TK hàng tồn kho khớp với tổng hợp nhập xuất tồn."
                : "Không có TK hàng tồn kho có số dư."));

        // 5. Chi tiết đối tượng khớp sổ cái (131, 331, 141...).
        var partnerGaps = f.PartnerGaps.Where(g => g.Diff != 0).ToList();
        items.Add(partnerGaps.Count > 0
            ? new("partner-gl", "high", "Sổ chi tiết công nợ lệch sổ cái",
                string.Join("; ", partnerGaps.Take(4).Select(g => $"TK {g.Account}: {Money(Math.Abs(g.Diff))} đ không gắn đối tượng"))
                + (f.PartnerGapEntries > 0 ? $". {f.PartnerGapEntries} dòng hạch toán trong tháng thiếu đối tượng." : ".")
                + " Báo cáo công nợ sẽ không khớp bảng cân đối — bổ sung đối tượng cho các dòng đó.",
                partnerGaps.Count, partnerGaps.Sum(g => Math.Abs(g.Diff)), "gl/summary-partner")
            : new("partner-gl", "ok", "Sổ chi tiết công nợ khớp sổ cái", "Mọi số dư TK theo dõi đối tượng đều gắn đối tượng."));

        // 5b. Tỷ giá ghi sổ: chứng từ ngoại tệ đã thay đổi trước các chứng từ ngoại tệ khác → các chứng từ đó cần tính lại trước khi khoá (khoá rồi không tính lại được).
        if (f.FxBook)
            items.Add(f.FxDirtyFrom is { } fx && fx.Date <= monthEnd && f.FxStale > 0
                ? new("fx-book", "high", "Chưa tính lại tỷ giá ghi sổ",
                    $"Chứng từ ngoại tệ thay đổi {(fx.Date < monthStart ? $"từ tháng {fx:MM'/'yyyy}" : $"từ ngày {Day(fx)}")} (sửa / xoá / thêm lùi ngày, bỏ ghi sổ, huỷ) — "
                    + $"{f.FxStale} chứng từ ngoại tệ trong tháng có thể sai VND và chênh lệch 515 / 635. Tính lại tỷ giá ghi sổ (Thực hiện cuối kỳ) trước khi đánh giá tỷ giá và khoá sổ.",
                    f.FxStale, null, "gl/period-end")
                : new("fx-book", "ok", "Tỷ giá ghi sổ đã khớp", "Không có chứng từ ngoại tệ nào trong tháng cần tính lại tỷ giá ghi sổ."));

        // 6. Nghiệp vụ cuối kỳ.
        var done = new List<string>();
        foreach (var j in f.Jobs)
        {
            if (j.Job == "costing")
            {
                if (!j.HasRun && f.ProvisionalReceipts > 0)
                    items.Add(new("job-costing", "high", "Thành phẩm nhập kho còn giá tạm tính",
                        $"{f.ProvisionalReceipts} phiếu nhập thành phẩm lập khi báo hoàn thành ({Money(f.ProvisionalAmount)} đ) chưa lấy giá thành thực tế — tính giá thành trước khi khoá sổ.",
                        f.ProvisionalReceipts, f.ProvisionalAmount, "costing/run"));
                else if (!j.HasRun && f.ProductionCost > 0)
                    items.Add(new("job-costing", "warn", "Chưa tính giá thành sản phẩm",
                        $"Chi phí sản xuất trong tháng {Money(f.ProductionCost)} đ (621, 622, 627) chưa kết chuyển vào giá thành.",
                        1, f.ProductionCost, "costing/run"));
                else if (j.Stale)
                    items.Add(new("job-costing", "high", "Tính giá thành: chi phí đã đổi sau lần tính",
                        $"Chi phí 621, 622, 623, 627 hoặc dở dang 154 khác lúc tính{(j.RunAt is { } cr ? $" (ngày {Day(cr)})" : "")} — huỷ kết quả và tính lại giá thành, sau đó tính lại giá xuất kho.",
                        1, null, "costing/run"));
                else if (j.HasRun) done.Add(Done(j));
                continue;
            }
            if (j.Stale)
                items.Add(new("job-" + j.Job, "high", $"{j.Title}: số liệu đã đổi sau lần thực hiện",
                    $"Chứng từ {j.VoucherNo}{(j.RunAt is { } r ? $" lập ngày {Day(r)}" : "")} không còn đúng — thực hiện lại để cập nhật"
                    + (j.Fresh is { } fr ? $" (số mới {Money(fr)} đ)." : "."), 1, j.Fresh, "gl/period-end"));
            else if (!j.HasRun && j.Fresh is { } fresh && fresh != 0)
                items.Add(new("job-" + j.Job, j.Job == "fx" && f.Month != 12 ? "info" : "warn", $"{j.Title}: chưa thực hiện",
                    $"Số cần hạch toán {Money(fresh)} đ." + (j.Job == "fx" && f.Month != 12 ? " Bắt buộc đánh giá lại cuối năm; giữa năm tuỳ chính sách đơn vị." : ""),
                    1, fresh, "gl/period-end"));
            else if (j.HasRun) done.Add(Done(j));
        }
        if (!items.Any(i => i.Key.StartsWith("job-", StringComparison.Ordinal)))
            items.Add(new("period-jobs", "ok", "Bút toán cuối kỳ đã đủ",
                done.Count > 0 ? "Đã thực hiện: " + string.Join(", ", done) + "." : "Tháng này không có bút toán cuối kỳ cần lập."));

        // 7. Chứng từ bất thường (chứng từ nháp đã có ở mục 1).
        var anomalies = f.Anomalies.Where(a => a.Count > 0 && a.Rule != "old_draft").ToList();
        var high = anomalies.Where(a => a.Severity == "high").ToList();
        if (anomalies.Count > 0)
            items.Add(new("anomalies", high.Count > 0 ? "warn" : "info", $"{anomalies.Sum(a => a.Count)} dấu hiệu chứng từ bất thường",
                string.Join("; ", anomalies.OrderBy(a => a.Severity == "high" ? 0 : a.Severity == "medium" ? 1 : 2).Select(a => $"{a.Name}: {a.Count}")) + ".",
                anomalies.Sum(a => a.Count), null, "ai/anomalies"));
        else
            items.Add(new("anomalies", "ok", "Không thấy chứng từ bất thường", "Không trùng hoá đơn, quỹ không âm, không bán dưới giá vốn."));

        // 7b. Giao dịch nội bộ: khoá rồi thì không ghi sổ / lập được phiếu đối ứng trong tháng nữa, đối chiếu 136 / 336 sẽ lệch.
        if (f.IntraRelations > 0)
        {
            var n = f.IntraDrafts + f.IntraErrors + f.IntraChanged;
            items.Add(n > 0
                ? new("intra", f.IntraChanged + f.IntraErrors > 0 ? "high" : "warn", $"{n} giao dịch nội bộ trong tháng chưa có đối ứng khớp",
                    string.Join("; ", new[]
                    {
                        f.IntraDrafts > 0 ? $"{f.IntraDrafts} phiếu đối ứng còn nháp" : null,
                        f.IntraErrors > 0 ? $"{f.IntraErrors} chưa lập được / chưa lập đối ứng" : null,
                        f.IntraChanged > 0 ? $"{f.IntraChanged} chứng từ gốc đổi / huỷ sau khi đã ghi sổ đối ứng hoặc đối ứng bị xoá" : null,
                    }.OfType<string>()) + ". Xử lý ở Giao dịch nội bộ trước khi khoá sổ (khoá rồi không lập / sửa được phiếu đối ứng trong tháng).",
                    n, null, "gl/intra")
                : new("intra", "ok", "Giao dịch nội bộ đã có đối ứng khớp", "Mọi chứng từ nội bộ trong tháng đã có phiếu đối ứng ghi sổ ở đơn vị bên kia."));
        }

        // 7c. Hợp đồng xây dựng: doanh thu, giá vốn theo phần công việc hoàn thành đến cuối tháng (VAS 15) — khoá rồi không ghi nhận vào tháng được.
        if (f.ConstructionDue.Count > 0)
            items.Add(new("construction", "warn", $"{f.ConstructionDue.Count} hợp đồng xây dựng chưa ghi nhận doanh thu, chi phí đến {Day(monthEnd)}",
                string.Join(", ", f.ConstructionDue.Take(8)) + (f.ConstructionDue.Count > 8 ? "…" : "") + " — ghi nhận theo phần công việc hoàn thành trước khi khoá sổ.",
                f.ConstructionDue.Count, null, "project/construction"));

        // 8. Khoá theo thứ tự tháng.
        if (f.PreviousOpen)
        {
            var prev = monthStart.AddMonths(-1);
            items.Add(new("previous-open", "info", $"Tháng {prev:MM'/'yyyy} chưa khoá sổ",
                "Nên khoá các tháng trước trước — sửa chứng từ tháng trước sẽ làm đổi tồn kho, giá xuất và số dư đầu tháng này.", 1, null, "gl/periods"));
        }

        return items.OrderBy(i => Rank[i.Severity]).ToList();
    }

    private static string Done(PeriodJobState j) => j.VoucherNo is null ? j.Title : $"{j.Title} ({j.VoucherNo})";
}
