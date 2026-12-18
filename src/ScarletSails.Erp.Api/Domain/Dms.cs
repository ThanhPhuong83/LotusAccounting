using System.Globalization;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Bán hàng hiện trường (310): khoảng cách vào điểm, lịch ghé theo tần suất, giờ làm (ngoài giờ không lấy vị trí), thời điểm thao tác gửi bù khi mất mạng.
/// </summary>
public static class DmsRules
{
    public static readonly string[] Freqs = ["w", "odd", "even", "m1", "m2", "m3", "m4"];

    public static string FreqName(string f) => f switch
    {
        "w" => "Mỗi tuần", "odd" => "Tuần lẻ", "even" => "Tuần chẵn",
        "m1" => "Tuần thứ 1 trong tháng", "m2" => "Tuần thứ 2 trong tháng", "m3" => "Tuần thứ 3 trong tháng", "m4" => "Tuần thứ 4 trong tháng",
        _ => f,
    };

    /// <summary>Thứ trong tuần kiểu ISO: 1 = thứ Hai … 7 = Chủ nhật.</summary>
    public static int IsoWeekday(DateTime d) => d.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)d.DayOfWeek;

    /// <summary>
    /// Ngày <paramref name="d"/> có phải ghé điểm theo lịch (thứ, tần suất) không. Tuần lẻ / chẵn theo số tuần ISO 8601;
    /// tuần thứ n trong tháng = lần thứ n của thứ đó trong tháng (ngày 1–7 là lần 1…; lần thứ 5 không ghé theo lịch tháng).
    /// </summary>
    public static bool PlannedOn(DateTime d, int weekday, string freq)
    {
        if (IsoWeekday(d) != weekday) return false;
        return freq switch
        {
            "w" => true,
            "odd" => ISOWeek.GetWeekOfYear(d) % 2 == 1,
            "even" => ISOWeek.GetWeekOfYear(d) % 2 == 0,
            "m1" or "m2" or "m3" or "m4" => (d.Day - 1) / 7 + 1 == freq[1] - '0',
            _ => false,
        };
    }

    /// <summary>Khoảng cách theo đường tròn lớn (mét), bán kính Trái Đất 6.371 km.</summary>
    public static double DistanceM(double lat1, double lng1, double lat2, double lng2)
    {
        static double Rad(double x) => x * Math.PI / 180;
        var dLat = Rad(lat2 - lat1);
        var dLng = Rad(lng2 - lng1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        return 6_371_000 * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }

    public sealed record Checkin(int? DistanceM, bool OffSite, bool FirstLocation, string? Error);

    /// <summary>
    /// Vào điểm: điểm chưa có toạ độ thì lấy toạ độ lần này làm toạ độ điểm (lần đầu); có toạ độ thì so khoảng cách với bán kính cho phép —
    /// xa hơn: chặn (đơn vị chọn chặn) hoặc ghi "ngoài vị trí". Không lấy được vị trí (ngoài giờ làm / điện thoại từ chối): không so, ghi không có vị trí.
    /// </summary>
    public static Checkin EvaluateCheckin(decimal? outletLat, decimal? outletLng, decimal? lat, decimal? lng, int radiusM, bool block)
    {
        if (lat is not decimal la || lng is not decimal lo) return new(null, false, false, null);
        if (outletLat is not decimal ola || outletLng is not decimal olo) return new(null, false, true, null);
        var d = (int)Math.Round(DistanceM((double)ola, (double)olo, (double)la, (double)lo));
        if (d <= radiusM) return new(d, false, false, null);
        return block
            ? new(d, true, false, $"Bạn đang cách điểm bán khoảng {d:N0} m (cho phép {radiusM:N0} m) — đến đúng điểm bán rồi vào điểm, hoặc đề nghị cập nhật vị trí điểm bán.")
            : new(d, true, false, null);
    }

    /// <summary>
    /// Thời điểm của thao tác: điện thoại gửi giờ lúc bấm (thao tác chờ gửi khi mất mạng); chấp nhận nếu trong 48 giờ trước đến 5 phút sau giờ máy chủ,
    /// ngoài khoảng đó (giờ điện thoại sai) lấy giờ máy chủ.
    /// </summary>
    public static DateTimeOffset ActionTime(DateTimeOffset? device, DateTimeOffset now)
        => device is DateTimeOffset t && t >= now.AddHours(-48) && t <= now.AddMinutes(5) ? t : now;

    /// <summary>Giờ Việt Nam của thời điểm thao tác có nằm trong giờ làm [từ, đến) không.</summary>
    public static bool InWorkHours(DateTime vnLocal, TimeSpan from, TimeSpan to) => vnLocal.TimeOfDay >= from && vnLocal.TimeOfDay < to;

    public static decimal? Coord(decimal? v, decimal min, decimal max, string label)
    {
        if (v is not decimal x) return null;
        if (x < min || x > max) throw new ErpException($"{label} không hợp lệ.");
        return decimal.Round(x, 6);
    }
}
