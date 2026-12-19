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

    // ------------------------------------------------------------ đợt 2 (311): chỉ số, khảo sát

    /// <summary>
    /// Nhân viên phụ trách tuyến vào ngày <paramref name="day"/> theo lịch sử giao tuyến (lần đổi gần nhất không sau ngày đó).
    /// Tuyến lập sau ngày đó (mọi lần giao đều sau) thì chưa có lịch ghé — trả null. Không có lịch sử thì lấy người đang giữ tuyến.
    /// </summary>
    public static int? RouteUserOn(IReadOnlyList<(DateTime Day, int? UserId)> history, int? current, DateTime day)
    {
        if (history.Count == 0) return current;
        int? user = null;
        var found = false;
        foreach (var h in history.OrderBy(x => x.Day))
        {
            if (h.Day.Date > day.Date) break;
            user = h.UserId;
            found = true;
        }
        return found ? user : null;
    }

    /// <summary>Các ngày trong [from, to] phải ghé theo lịch (thứ, tần suất).</summary>
    public static IEnumerable<DateTime> PlannedDays(DateTime from, DateTime to, int weekday, string freq)
    {
        for (var d = from.Date; d <= to.Date; d = d.AddDays(1))
            if (PlannedOn(d, weekday, freq)) yield return d;
    }

    public static readonly string[] QuestionKinds = ["choice", "multi", "number", "price", "text", "photo"];

    public static string QuestionKindName(string k) => k switch
    {
        "choice" => "Chọn một", "multi" => "Chọn nhiều", "number" => "Số", "price" => "Giá (đồng)", "text" => "Chữ", "photo" => "Ảnh", _ => k,
    };

    /// <summary>Các lựa chọn của câu hỏi chọn: mỗi dòng một lựa chọn (bỏ dòng trống, trùng); 2–30 lựa chọn, mỗi lựa chọn tối đa 100 ký tự.</summary>
    public static List<string> SurveyOptions(string? options, string label)
    {
        var list = (options ?? "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (list.Count < 2) throw new ErpException($"{label}: câu hỏi chọn cần ít nhất 2 lựa chọn (mỗi dòng một lựa chọn).");
        if (list.Count > 30) throw new ErpException($"{label}: tối đa 30 lựa chọn.");
        if (list.Any(x => x.Length > 100)) throw new ErpException($"{label}: mỗi lựa chọn tối đa 100 ký tự.");
        return list;
    }

    public sealed record Answer(string? Text, decimal? Number);

    /// <summary>
    /// Kiểm một câu trả lời: chọn một / nhiều phải nằm trong các lựa chọn (nhiều lựa chọn ghi cách nhau "; "), số / giá không âm (giá không lẻ đồng),
    /// chữ tối đa 1.000 ký tự; ảnh kiểm ở nơi gọi (cần ảnh của lần ghé). Câu bắt buộc phải có trả lời. Trả null khi không trả lời.
    /// </summary>
    public static Answer? CheckAnswer(string kind, string? options, bool required, string label, string? text, decimal? number, IReadOnlyList<string>? choices)
    {
        text = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        switch (kind)
        {
            case "choice":
            case "multi":
            {
                var opts = SurveyOptions(options, label);
                var picked = (choices ?? (text is null ? [] : [text])).Select(x => x.Trim()).Where(x => x.Length > 0).Distinct().ToList();
                if (picked.Count == 0) return required ? throw new ErpException($"{label}: chưa chọn.") : null;
                if (kind == "choice" && picked.Count > 1) throw new ErpException($"{label}: chỉ chọn một.");
                var bad = picked.FirstOrDefault(p => !opts.Contains(p, StringComparer.OrdinalIgnoreCase));
                if (bad is not null) throw new ErpException($"{label}: \"{bad}\" không có trong các lựa chọn.");
                // Ghi đúng chữ của lựa chọn, theo thứ tự khai báo.
                return new(string.Join("; ", opts.Where(o => picked.Contains(o, StringComparer.OrdinalIgnoreCase))), null);
            }
            case "number":
            case "price":
                if (number is not decimal n) return required ? throw new ErpException($"{label}: chưa nhập số.") : null;
                if (n < 0 || n > 1_000_000_000_000m) throw new ErpException($"{label}: số không hợp lệ.");
                if (kind == "price" && decimal.Round(n, 0) != n) throw new ErpException($"{label}: giá nhập theo đồng, không có số lẻ.");
                if (decimal.Round(n, 3) != n) throw new ErpException($"{label}: tối đa 3 số lẻ.");
                return new(null, n);
            case "text":
                if (text is null) return required ? throw new ErpException($"{label}: chưa trả lời.") : null;
                if (text.Length > 1000) throw new ErpException($"{label}: tối đa 1.000 ký tự.");
                return new(text, null);
            default:
                throw new ErpException($"{label}: loại câu hỏi không hợp lệ.");
        }
    }

    /// <summary>Khảo sát có áp cho điểm bán không: loại điểm bán (nếu khai) trùng; khu vực (nếu khai) là khu vực của điểm hoặc khu vực cha của nó.</summary>
    public static bool SurveyApplies(int? surveyTypeId, IReadOnlyCollection<int>? surveyAreas, int? outletTypeId, int? outletAreaId)
        => (surveyTypeId is null || surveyTypeId == outletTypeId)
           && (surveyAreas is null || outletAreaId is int a && surveyAreas.Contains(a));

    /// <summary>Trung bình các giờ trong ngày (giờ vào điểm đầu / ra điểm cuối) dạng hh:mm; không có thì null.</summary>
    public static string? AvgTime(IEnumerable<TimeSpan> times)
    {
        var list = times.ToList();
        if (list.Count == 0) return null;
        var t = TimeSpan.FromMinutes(Math.Round(list.Average(x => x.TotalMinutes)));
        return $"{(int)t.TotalHours:00}:{t.Minutes:00}";
    }

    /// <summary>
    /// Chia số tiền (đồng, không lẻ) theo trọng số: phần nguyên theo tỷ lệ, phần dư chia cho dòng có phần lẻ lớn nhất (bằng nhau: dòng trước).
    /// Tổng các phần đúng bằng số tiền; trọng số 0 nhận 0.
    /// </summary>
    public static List<decimal> Spread(decimal amount, IReadOnlyList<decimal> weights)
    {
        if (amount < 0 || decimal.Round(amount, 0) != amount) throw new ArgumentException("amount");
        var total = weights.Sum();
        if (weights.Count == 0 || total <= 0) throw new ArgumentException("weights");
        var exact = weights.Select(w => amount * w / total).ToList();
        var parts = exact.Select(e => decimal.Floor(e)).ToList();
        var left = amount - parts.Sum();
        foreach (var k in exact.Select((e, k) => (Frac: e - decimal.Floor(e), k)).OrderByDescending(x => x.Frac).ThenBy(x => x.k).Select(x => x.k).Take((int)left))
            parts[k] += 1;
        return parts;
    }

    /// <summary>Kết quả kỳ trưng bày: đủ số lần đạt → "pass"; chưa đủ nhưng còn lần chụp chờ chấm có thể đủ → "pending"; còn lại "fail".</summary>
    public static string DisplayOutcome(int passes, int pending, int minPasses)
        => passes >= minPasses ? "pass" : passes + pending >= minPasses ? "pending" : "fail";

    /// <summary>Đăng ký trưng bày có hiệu lực trong khoảng ngày (giao nhau).</summary>
    public static bool Overlaps(DateTime from, DateTime? to, DateTime rangeFrom, DateTime rangeTo)
        => from.Date <= rangeTo.Date && (to is null || to.Value.Date >= rangeFrom.Date);

    /// <summary>
    /// Quyết toán xe (313): số trả về kho nguồn của một mặt hàng không âm, tối đa 3 số lẻ, không vượt số nhân viên đếm được và tồn sổ sách của kho xe
    /// (phần đếm thừa so với sổ sách để lại trên xe tới khi biên bản kiểm kê xử lý). Hợp lệ → null.
    /// </summary>
    /// <summary>
    /// Phần theo số thực giao của một khoản trên dòng đơn thứ cấp (314): khoản × giao / đặt, làm tròn đồng; giao đủ thì đúng bằng khoản.
    /// </summary>
    public static decimal Prorate(decimal value, decimal ordered, decimal delivered)
    {
        if (ordered <= 0) throw new ArgumentException("ordered");
        if (delivered < 0 || delivered > ordered) throw new ArgumentException("delivered");
        return delivered == ordered ? value : decimal.Round(value * delivered / ordered, 0, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Gợi ý số đặt của nhà phân phối (314): bán bình quân ngày × số ngày tồn an toàn − tồn hiện có − hàng đang về (hoá đơn của đơn vị chưa xác nhận nhận,
    /// đơn đặt chưa giao); không âm, làm tròn lên 3 số lẻ.
    /// </summary>
    public static decimal NppSuggest(decimal soldInWindow, int windowDays, int safetyDays, decimal stock, decimal onTheWay)
    {
        if (windowDays <= 0) throw new ArgumentException("windowDays");
        var need = soldInWindow / windowDays * safetyDays - stock - onTheWay;
        return need <= 0 ? 0 : decimal.Ceiling(need * 1000) / 1000;
    }

    /// <summary>
    /// Giá đề nghị có phải chờ duyệt không (317): lệch giá quy định (sau chiết khấu / khuyến mại, trước thuế) theo cả hai chiều quá ngưỡng % của đơn vị;
    /// ngưỡng 0 = mọi mức lệch. Mặt hàng chưa có giá quy định thì luôn chờ duyệt.
    /// </summary>
    public static bool PriceNeedsApproval(decimal listPrice, decimal price, decimal tolerancePct)
        => listPrice <= 0 || Math.Abs(price - listPrice) * 100 > tolerancePct * listPrice;

    public static string? VanReturnProblem(string code, decimal system, decimal counted, decimal ret)
    {
        if (ret < 0 || decimal.Round(ret, 3) != ret) return $"{code}: số trả về kho không âm, tối đa 3 số lẻ.";
        if (ret > counted) return $"{code}: trả về {ret:0.###} nhiều hơn số đếm được {counted:0.###}.";
        if (ret > system) return $"{code}: trả về {ret:0.###} nhiều hơn tồn sổ sách của xe {system:0.###} — phần thừa xử lý ở biên bản kiểm kê trước.";
        return null;
    }
}
