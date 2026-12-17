using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một lần đo tại trạm trong lượt làm: loại (first / periodic / finish / adhoc), giờ đo, đạt hay không.</summary>
public sealed record StationSampleMark(string Kind, DateTime At, bool Passed);

/// <summary>
/// Đo kiểm tại trạm xưởng (285). Lúc đo theo cấu hình của công đoạn trên quy trình: sản phẩm đầu (phải đạt trước khi kết thúc lượt; lắp khuôn trong lượt
/// thì đo lại), định kỳ mỗi N phút (nhắc, không chặn), khi kết thúc lượt (phải ghi trước khi kết thúc).
/// </summary>
public static class StationSampling
{
    public static readonly string[] Kinds = ["first", "periodic", "finish", "adhoc"];

    public static string KindName(string k) => k switch
    {
        "first" => "Sản phẩm đầu",
        "periodic" => "Định kỳ",
        "finish" => "Khi kết thúc",
        "adhoc" => "Đo thêm",
        _ => k,
    };

    /// <summary>Cấu hình công đoạn: có lúc đo thì phải có kế hoạch đo; chu kỳ 5–1.440 phút.</summary>
    public static void ValidateConfig(int seq, int? planId, bool first, int? minutes, bool atFinish)
    {
        if (minutes is < 5 or > 1440) throw new ErpException($"Công đoạn {seq}: đo định kỳ mỗi 5 đến 1.440 phút.");
        if (planId is null && (first || minutes is not null || atFinish)) throw new ErpException($"Công đoạn {seq}: chọn kế hoạch đo tại trạm trước khi đặt lúc đo.");
    }

    /// <summary>
    /// Sản phẩm đầu đã được chấp nhận: lần đo sản phẩm đầu gần nhất của lượt phải đạt và đo sau lần lắp khuôn gần nhất trong lượt (nếu có).
    /// </summary>
    public static bool FirstPieceOk(IReadOnlyList<StationSampleMark> samples, DateTime? lastMountInRun)
    {
        var last = samples.Where(s => s.Kind == "first").OrderBy(s => s.At).LastOrDefault();
        return last is not null && last.Passed && (lastMountInRun is not DateTime m || last.At >= m);
    }

    /// <summary>Lý do chưa được kết thúc lượt (null = được).</summary>
    public static string? FinishBlock(bool first, bool atFinish, IReadOnlyList<StationSampleMark> samples, DateTime? lastMountInRun)
    {
        if (first && !FirstPieceOk(samples, lastMountInRun))
            return samples.Any(s => s.Kind == "first")
                ? lastMountInRun is DateTime m && samples.Where(s => s.Kind == "first").Max(s => s.At) < m
                    ? "Đã lắp khuôn sau lần đo sản phẩm đầu — đo lại sản phẩm đầu trước khi kết thúc."
                    : "Sản phẩm đầu chưa đạt — chỉnh máy, đo lại sản phẩm đầu đến khi đạt."
                : "Công đoạn phải đo sản phẩm đầu — bấm Đo kiểm trước khi kết thúc.";
        if (atFinish && !samples.Any(s => s.Kind == "finish")) return "Công đoạn phải đo khi kết thúc — bấm Đo kiểm, chọn Khi kết thúc.";
        return null;
    }

    /// <summary>Giờ đến hạn đo định kỳ: N phút sau lần đo gần nhất của lượt (mọi loại), chưa đo thì sau giờ bắt đầu lượt.</summary>
    public static DateTime? NextDue(int? minutes, DateTime runStart, IReadOnlyList<StationSampleMark> samples)
        => minutes is int n ? (samples.Count > 0 ? samples.Max(s => s.At) : runStart).AddMinutes(n) : null;
}
