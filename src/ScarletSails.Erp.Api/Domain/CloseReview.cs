namespace ScarletSails.Erp.Api.Domain;

/// <summary>Agent Soát sổ, khoá kỳ: so chi phí, doanh thu từng tài khoản với các tháng trước; tìm khoản phát sinh đều mà tháng này chưa có.</summary>
public static class CloseReviewRules
{
    public sealed class Config
    {
        /// <summary>Soát thêm tháng đang diễn ra từ ngày này của tháng; 0 = không soát.</summary>
        public int CurrentFromDay { get; set; } = 25;
        /// <summary>Biến động đáng xem: chênh ít nhất số tiền này…</summary>
        public decimal MinChange { get; set; } = 10_000_000;
        /// <summary>… và ít nhất tỷ lệ này so với bình quân.</summary>
        public int MinPercent { get; set; } = 30;
        public bool UseAi { get; set; }
    }

    /// <param name="Months">Phát sinh các tháng trước, cũ → mới.</param>
    public sealed record Series(string Account, string Name, decimal[] Months, decimal Current);

    /// <param name="Kind">up, down: tăng, giảm nhiều; missing: ba tháng trước đều có, tháng này không có.</param>
    public sealed record Change(string Account, string Name, string Kind, decimal Current, decimal Average, decimal Diff, int? Percent);

    /// <summary>Ít nhất ba tháng trước có dữ liệu mới so; tài khoản tháng nào cũng có mà tháng này bằng 0 thì báo thiếu (từ một phần năm mức đáng xem).</summary>
    public static List<Change> Changes(IEnumerable<Series> list, decimal minChange, int minPercent)
        => list.Where(s => s.Months.Length >= 3).Select(s =>
        {
            var avg = decimal.Round(s.Months.Average(), 0, MidpointRounding.AwayFromZero);
            var diff = s.Current - avg;
            int? pct = avg == 0 ? null : (int)Math.Clamp(decimal.Round(diff / Math.Abs(avg) * 100, 0, MidpointRounding.AwayFromZero), -9999, 9999);
            if (s.Current == 0 && s.Months.All(m => m != 0)) return Math.Abs(avg) >= minChange / 5 ? new Change(s.Account, s.Name, "missing", 0, avg, diff, -100) : null;
            return Math.Abs(diff) >= minChange && (pct is null || Math.Abs(pct.Value) >= minPercent) ? new Change(s.Account, s.Name, diff > 0 ? "up" : "down", s.Current, avg, diff, pct) : null;
        }).OfType<Change>().OrderBy(c => c.Kind != "missing").ThenByDescending(c => Math.Abs(c.Diff)).ToList();

    /// <summary>Cách xử lý từng mục kiểm tra trước khi khoá sổ, theo khoá của mục.</summary>
    public static string? HowTo(string key) => key switch
    {
        "drafts" => "Ghi sổ chứng từ đúng, xoá chứng từ thừa.",
        "purchase-parked" or "trade-parked" => "Thêm mã hàng còn thiếu rồi lập chứng từ; hoá đơn không dùng thì xoá khỏi danh sách chờ.",
        "partner-gl" => "Mở từng chứng từ dưới đây, chọn đối tượng cho dòng công nợ. Số dư đầu kỳ thiếu đối tượng thì sửa ở số dư đầu kỳ.",
        "stock-gl" => "Các chứng từ dưới đây ghi vào tài khoản hàng tồn kho mà không qua phiếu kho: chuyển thành phiếu nhập, xuất kho hoặc điều chỉnh bút toán.",
        "negative-stock" => "Kiểm tra phiếu nhập ghi thiếu hoặc ghi muộn ngày; xuất nhầm mã, nhầm kho.",
        "residual-value" => "Chạy tính lại giá xuất kho; còn dư thì lập phiếu điều chỉnh giá trị.",
        "cost-recalc" => "Chạy tính lại giá xuất kho trước các bút toán cuối kỳ.",
        _ => null,
    };
}
