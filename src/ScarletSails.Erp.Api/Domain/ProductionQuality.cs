using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Số của một công đoạn khi kiểm tiến độ: đạt, hỏng, đang chờ làm lại; công đoạn phải kiểm thì Released = số đã kiểm đạt.</summary>
public sealed record OpState(int Seq, string Name, decimal Good, decimal Scrap, decimal Pending, bool QcRequired, decimal Released);

/// <summary>Việc khắc phục của phiếu không phù hợp: ngày xong, ngày lập (để biết có việc mới sau lần kiểm không đạt).</summary>
public sealed record NcrAction(DateTime? Done, DateTime CreatedAt);

/// <param name="At">Thời điểm ghi lần kiểm lại.</param>
public sealed record NcrVerification(bool Effective, DateTime At);

/// <summary>Chất lượng trong sản xuất (272): lý do hỏng, làm lại, kiểm tại công đoạn, trước khi giao, phiếu không phù hợp.</summary>
public static class ProductionQuality
{
    private static bool Dec3(decimal v) => decimal.Round(v, 3) == v;

    private static string N(decimal v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Số theo từng lý do: dương, tối đa 3 số lẻ, không trùng, cộng lại không quá số khai; bắt buộc lý do thì phải đủ.</summary>
    public static void ValidateDefects(string label, decimal total, IReadOnlyCollection<(int ReasonId, decimal Quantity)> defects, bool required)
    {
        if (defects.GroupBy(d => d.ReasonId).Any(g => g.Count() > 1)) throw new ErpException($"{label}: một lý do chỉ ghi một dòng.");
        if (defects.Any(d => d.Quantity <= 0 || !Dec3(d.Quantity))) throw new ErpException($"{label}: số theo lý do phải lớn hơn 0, tối đa 3 số lẻ.");
        var sum = defects.Sum(d => d.Quantity);
        if (sum > total) throw new ErpException($"{label}: cộng theo lý do {N(sum)}, nhiều hơn số đã nhập {N(total)}.");
        if (required && sum < total) throw new ErpException($"{label}: mới ghi lý do cho {N(sum)} trong {N(total)}. Đơn vị bắt buộc ghi lý do.");
    }

    /// <summary>
    /// Tiến độ các công đoạn của một thành phẩm: đạt của công đoạn sau không quá công đoạn trước; công đoạn trước phải kiểm thì cả số đã làm ở công đoạn sau (đạt, hỏng, chờ làm lại) không quá
    /// số đã kiểm đạt; không làm lại quá số chờ làm lại. Trả về thông báo lỗi hoặc null.
    /// </summary>
    public static string? ProgressProblem(IReadOnlyList<OpState> ops)
    {
        var sorted = ops.OrderBy(o => o.Seq).ToList();
        if (sorted.FirstOrDefault(o => o.Pending < 0) is { } neg) return $"Công đoạn {neg.Seq}: làm lại nhiều hơn số đang chờ làm lại {N(-neg.Pending)}.";
        if (sorted.FirstOrDefault(o => o.Good < 0) is { } bad) return $"Công đoạn {bad.Seq}: số đạt không đủ để chuyển sang hỏng, làm lại.";
        for (var i = 1; i < sorted.Count; i++)
        {
            var (prev, cur) = (sorted[i - 1], sorted[i]);
            if (prev.QcRequired && cur.Good + cur.Scrap + cur.Pending > prev.Released)
                return $"Công đoạn {cur.Seq}: đã làm {N(cur.Good + cur.Scrap + cur.Pending)}, công đoạn {prev.Seq} {prev.Name} mới kiểm đạt {N(prev.Released)}. Kiểm ở màn Kiểm công đoạn, giao hàng trước.";
            if (cur.Good > prev.Good) return $"Công đoạn {cur.Seq}: SL đạt luỹ kế {cur.Good:0.###} vượt SL đạt của công đoạn {prev.Seq} ({prev.Good:0.###}).";
        }
        return null;
    }

    /// <summary>Công đoạn cuối không đặt kiểm: thành phẩm đã có kiểm khi nhập kho và kiểm trước khi giao.</summary>
    public static void EnsureQcNotLast(IReadOnlyCollection<(int Seq, bool Qc)> ops, string prefix = "")
    {
        if (ops.Count > 0 && ops.MaxBy(o => o.Seq) is { Qc: true } last)
            throw new ErpException($"{prefix}Công đoạn {last.Seq} là công đoạn cuối nên không đặt Phải kiểm. Kiểm thành phẩm bằng ô Kiểm tra chất lượng khi nhập hoặc Kiểm trước khi giao trên mặt hàng.");
    }

    /// <summary>Kết luận phiếu kiểm: các phần cộng lại đúng số đưa kiểm, đã ghi đủ chỉ tiêu, có phần không đạt thì có lý do.</summary>
    public static void ValidateDecision(bool op, decimal quantity, decimal accepted, decimal scrap, decimal rework, decimal rejected, DateTime checkDate, DateTime decided, IReadOnlyCollection<bool?> results, bool hasReason)
    {
        foreach (var v in new[] { accepted, scrap, rework, rejected })
            if (v < 0 || !Dec3(v)) throw new ErpException("Số lượng không âm, tối đa 3 số lẻ.");
        if (op && accepted + scrap + rework != quantity) throw new ErpException($"Đạt {N(accepted)} + hỏng {N(scrap)} + làm lại {N(rework)} phải bằng số đưa kiểm {N(quantity)}.");
        if (!op && accepted + rejected != quantity) throw new ErpException($"Đạt {N(accepted)} + không đạt {N(rejected)} phải bằng số đưa kiểm {N(quantity)}.");
        if (decided.Date < checkDate.Date) throw new ErpException($"Ngày kết luận trước ngày đưa kiểm ({checkDate:dd'/'MM'/'yyyy}).");
        if (results.Count(r => r is null) is > 0 and var missing) throw new ErpException($"Còn {missing} chỉ tiêu chưa ghi kết quả.");
        if (accepted < quantity && !hasReason) throw new ErpException("Có phần không đạt. Ghi lý do.");
    }

    public static string CheckNo(DateTime date, int seq) => $"KC{date:yyMM}-{seq:0000}";
    public static string NcrNo(DateTime date, int seq) => $"KPH{date:yyMM}-{seq:000}";

    // ---------------------------------------------------------------- phiếu không phù hợp

    public static readonly Dictionary<string, string> Sources = new() { ["operation"] = "Tại công đoạn", ["receipt"] = "Khi nhập kho", ["delivery"] = "Trước khi giao", ["customer"] = "Khách khiếu nại", ["other"] = "Nguồn khác" };
    public static readonly Dictionary<string, string> Severities = new() { ["minor"] = "Nhẹ", ["major"] = "Nặng", ["critical"] = "Nghiêm trọng" };
    public static readonly Dictionary<string, string> Treatments = new() { ["rework"] = "Làm lại", ["scrap"] = "Loại bỏ", ["concession"] = "Chấp nhận có điều kiện", ["return"] = "Trả nhà cung cấp", ["other"] = "Cách khác" };
    public static readonly Dictionary<string, string> ActionKinds = new() { ["contain"] = "Xử lý ngay", ["correct"] = "Khắc phục nguyên nhân", ["prevent"] = "Phòng ngừa" };

    /// <summary>Phiếu đang ở bước nào: new chưa có việc, acting còn việc chưa xong hoặc lần kiểm lại gần nhất chưa hiệu lực, verifying chờ kiểm lại, ready đã kiểm lại đạt.</summary>
    public static string Stage(string status, IReadOnlyCollection<NcrAction> actions, NcrVerification? last, bool noAction)
    {
        if (status != "open") return status;
        if (actions.Any(a => a.Done is null)) return "acting";
        if (last is { Effective: true } && actions.All(a => a.CreatedAt <= last.At)) return "ready";
        if (last is { Effective: false } && actions.All(a => a.CreatedAt <= last.At)) return "acting";
        if (actions.Count == 0) return noAction ? "ready" : "new";
        return "verifying";
    }

    /// <summary>Lý do chưa đóng được phiếu, null = đóng được: có cách xử lý hàng lỗi, có nguyên nhân, việc khắc phục đã xong và kiểm lại có hiệu lực (hoặc ghi lý do không cần khắc phục).</summary>
    public static string? CloseProblem(string? treatment, string? rootCause, string stage)
        => string.IsNullOrWhiteSpace(treatment) ? "Chọn cách xử lý hàng không phù hợp."
         : string.IsNullOrWhiteSpace(rootCause) ? "Ghi nguyên nhân."
         : stage switch
         {
             "ready" => null,
             "new" => "Thêm việc khắc phục, hoặc ghi lý do không cần khắc phục.",
             "acting" => "Còn việc chưa xong, hoặc lần kiểm lại gần nhất chưa hiệu lực mà chưa có việc mới.",
             "verifying" => "Ghi kết quả kiểm lại trước khi đóng.",
             _ => "Phiếu không còn mở.",
         };

    /// <summary>Tỷ lệ phần trăm, 2 số lẻ; mẫu số 0 thì null.</summary>
    public static decimal? Rate(decimal part, decimal whole) => whole <= 0 ? null : decimal.Round(part * 100 / whole, 2, MidpointRounding.AwayFromZero);
}
