using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một lần đo tại trạm trong lượt làm: loại (first / periodic / finish / adhoc / count / tool), giờ đo, đạt hay không, số máy đếm trong lượt lúc đo (300).</summary>
public sealed record StationSampleMark(string Kind, DateTime At, bool Passed, decimal? Counter = null);

/// <summary>
/// Đo kiểm tại trạm xưởng (285). Lúc đo theo cấu hình của công đoạn trên quy trình: sản phẩm đầu (phải đạt trước khi kết thúc lượt; lắp khuôn trong lượt
/// thì đo lại), định kỳ mỗi N phút (nhắc, không chặn), khi kết thúc lượt (phải ghi trước khi kết thúc).
/// Theo số sản phẩm (300): mỗi N cái theo bộ đếm máy của trạm (nhắc, không chặn). Sau thay dao (300): thay dao trong lượt thì phải đo đạt sau lần thay trước khi kết thúc.
/// </summary>
public static class StationSampling
{
    public static readonly string[] Kinds = ["first", "periodic", "finish", "adhoc", "count", "tool"];

    public static string KindName(string k) => k switch
    {
        "first" => "Sản phẩm đầu",
        "periodic" => "Định kỳ",
        "finish" => "Khi kết thúc",
        "adhoc" => "Đo thêm",
        "count" => "Theo số sản phẩm",
        "tool" => "Sau thay dao",
        _ => k,
    };

    /// <summary>Cấu hình công đoạn: có lúc đo thì phải có kế hoạch đo; chu kỳ 5–1.440 phút; mỗi N sản phẩm (0 &lt; N ≤ 10.000.000).</summary>
    public static void ValidateConfig(int seq, int? planId, bool first, int? minutes, bool atFinish, decimal? everyQty = null, bool toolChange = false)
    {
        if (minutes is < 5 or > 1440) throw new ErpException($"Công đoạn {seq}: đo định kỳ mỗi 5 đến 1.440 phút.");
        if (everyQty is <= 0 or > 10_000_000) throw new ErpException($"Công đoạn {seq}: đo theo số sản phẩm — số sản phẩm phải lớn hơn 0, tối đa 10.000.000.");
        if (planId is null && (first || minutes is not null || atFinish || everyQty is not null || toolChange))
            throw new ErpException($"Công đoạn {seq}: chọn kế hoạch đo tại trạm trước khi đặt lúc đo.");
    }

    /// <summary>
    /// Số máy đếm (trong lượt) đến hạn đo theo số sản phẩm: N cái sau lần đo gần nhất có số đếm của lượt (mọi loại), chưa đo thì N cái từ đầu lượt.
    /// null = không đặt đo theo số sản phẩm.
    /// </summary>
    public static decimal? NextDueQty(decimal? everyQty, IReadOnlyList<StationSampleMark> samples)
        => everyQty is decimal n ? (samples.Where(s => s.Counter is not null).OrderBy(s => s.At).LastOrDefault()?.Counter ?? 0) + n : null;

    /// <summary>Đã đo đạt sau lần thay dao gần nhất trong lượt (đo sau thay dao hoặc sản phẩm đầu đều được); không thay dao thì đạt.</summary>
    public static bool ToolOk(IReadOnlyList<StationSampleMark> samples, DateTime? lastToolChangeInRun)
        => lastToolChangeInRun is not DateTime t
           || samples.Where(s => s.Kind is "tool" or "first" && s.At >= t).OrderBy(s => s.At).LastOrDefault() is { Passed: true };

    /// <summary>
    /// Sản phẩm đầu đã được chấp nhận: lần đo sản phẩm đầu gần nhất của lượt phải đạt và đo sau lần lắp khuôn gần nhất trong lượt (nếu có).
    /// </summary>
    public static bool FirstPieceOk(IReadOnlyList<StationSampleMark> samples, DateTime? lastMountInRun)
    {
        var last = samples.Where(s => s.Kind == "first").OrderBy(s => s.At).LastOrDefault();
        return last is not null && last.Passed && (lastMountInRun is not DateTime m || last.At >= m);
    }

    /// <summary>Lý do chưa được kết thúc lượt (null = được).</summary>
    public static string? FinishBlock(bool first, bool atFinish, IReadOnlyList<StationSampleMark> samples, DateTime? lastMountInRun, bool toolChange = false, DateTime? lastToolChangeInRun = null)
    {
        if (first && !FirstPieceOk(samples, lastMountInRun))
            return samples.Any(s => s.Kind == "first")
                ? lastMountInRun is DateTime m && samples.Where(s => s.Kind == "first").Max(s => s.At) < m
                    ? "Đã lắp khuôn sau lần đo sản phẩm đầu — đo lại sản phẩm đầu trước khi kết thúc."
                    : "Sản phẩm đầu chưa đạt — chỉnh máy, đo lại sản phẩm đầu đến khi đạt."
                : "Công đoạn phải đo sản phẩm đầu — bấm Đo kiểm trước khi kết thúc.";
        if (toolChange && !ToolOk(samples, lastToolChangeInRun))
            return samples.Any(s => s.Kind is "tool" or "first" && s.At >= lastToolChangeInRun)
                ? "Đo sau thay dao chưa đạt — chỉnh máy, đo lại đến khi đạt."
                : "Đã thay dao — bấm Đo kiểm, chọn Sau thay dao trước khi kết thúc.";
        if (atFinish && !samples.Any(s => s.Kind == "finish")) return "Công đoạn phải đo khi kết thúc — bấm Đo kiểm, chọn Khi kết thúc.";
        return null;
    }

    /// <summary>Giờ đến hạn đo định kỳ: N phút sau lần đo gần nhất của lượt (mọi loại), chưa đo thì sau giờ bắt đầu lượt.</summary>
    public static DateTime? NextDue(int? minutes, DateTime runStart, IReadOnlyList<StationSampleMark> samples)
        => minutes is int n ? (samples.Count > 0 ? samples.Max(s => s.At) : runStart).AddMinutes(n) : null;
}
