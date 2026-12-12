using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Chu kỳ của kế hoạch bảo trì (160): theo ngày hoặc tháng, và / hoặc theo chỉ số sử dụng; báo trước theo số ngày / chỉ số.</summary>
public sealed record MaintenanceCycle(int? IntervalDays, int? IntervalMonths, decimal? MeterInterval, int WarnDays, decimal WarnMeter);

/// <summary>Mốc kế tiếp của kế hoạch và trạng thái tại ngày xét.</summary>
/// <param name="State">overdue (quá hạn / đã vượt chỉ số), due (trong khoảng báo trước), ok, unknown (theo chỉ số mà chưa có số đọc nào).</param>
public sealed record MaintenanceDue(DateTime? NextDate, decimal? NextMeter, decimal? CurrentMeter, string State, int? DaysLeft, decimal? MeterLeft);

/// <summary>Dòng chi phí khác của lệnh (nhân công nội bộ, chi phí khác…): Nợ TK tập hợp của lệnh / Có TK của dòng.</summary>
public sealed record MaintenanceCostLine(string Description, string CreditAccount, int? PartnerId, decimal Amount);

public static class MaintenanceRules
{
    public static readonly string[] Kinds = ["routine", "major", "upgrade"];
    public static readonly string[] Treatments = ["expense", "prepaid"];

    public static string KindName(string k) => k switch
    {
        "routine" => "Bảo dưỡng / sửa chữa thường xuyên",
        "major" => "Sửa chữa lớn",
        "upgrade" => "Nâng cấp",
        _ => k,
    };

    public static string Number(DateTime date, int seq) => $"BT{date:yyMM}-{seq:0000}";

    public static void ValidateCycle(MaintenanceCycle c, string? meterUnit, decimal? startMeter)
    {
        if (c.IntervalDays is not null && c.IntervalMonths is not null) throw new ErpException("Chọn chu kỳ theo ngày hoặc theo tháng, không chọn cả hai.");
        if (c.IntervalDays is <= 0 or > 36500) throw new ErpException("Chu kỳ theo ngày từ 1 đến 36.500 ngày.");
        if (c.IntervalMonths is <= 0 or > 1200) throw new ErpException("Chu kỳ theo tháng từ 1 đến 1.200 tháng.");
        if (c.MeterInterval is not null && c.MeterInterval <= 0) throw new ErpException("Chu kỳ theo chỉ số sử dụng phải lớn hơn 0.");
        if (c.IntervalDays is null && c.IntervalMonths is null && c.MeterInterval is null)
            throw new ErpException("Nhập chu kỳ theo thời gian (ngày / tháng) hoặc theo chỉ số sử dụng.");
        if ((c.MeterInterval is null) != string.IsNullOrWhiteSpace(meterUnit))
            throw new ErpException("Chu kỳ theo chỉ số sử dụng phải có cả đơn vị đo (giờ máy, km…) và số chỉ số mỗi lần.");
        if (c.MeterInterval is not null && startMeter is null) throw new ErpException("Nhập chỉ số tại mốc bắt đầu của kế hoạch.");
        if (startMeter is < 0) throw new ErpException("Chỉ số bắt đầu không âm.");
        if (c.WarnDays is < 0 or > 3650) throw new ErpException("Số ngày báo trước từ 0 đến 3.650.");
        if (c.WarnMeter < 0) throw new ErpException("Chỉ số báo trước không âm.");
        if (c.MeterInterval is decimal mi && c.WarnMeter >= mi) throw new ErpException("Chỉ số báo trước phải nhỏ hơn chu kỳ theo chỉ số.");
    }

    /// <summary>Ngày đến hạn kế tiếp tính từ mốc gần nhất (lần hoàn thành gần nhất, chưa có thì ngày bắt đầu kế hoạch).</summary>
    public static DateTime? NextDate(DateTime baseDate, MaintenanceCycle c)
        => c.IntervalDays is int d ? baseDate.Date.AddDays(d) : c.IntervalMonths is int m ? baseDate.Date.AddMonths(m) : null;

    /// <summary>
    /// Đến hạn theo điều kiện nào đến trước: quá ngày đến hạn hoặc chỉ số hiện tại đã đạt mốc → quá hạn; trong khoảng báo trước (ngày hoặc chỉ số) → sắp đến hạn.
    /// </summary>
    /// <param name="baseMeter">Chỉ số tại mốc gần nhất (lần hoàn thành gần nhất, chưa có thì chỉ số bắt đầu).</param>
    /// <param name="currentMeter">Số đọc gần nhất đến ngày xét; null = chưa ghi chỉ số.</param>
    public static MaintenanceDue Due(MaintenanceCycle c, DateTime baseDate, decimal? baseMeter, decimal? currentMeter, DateTime today)
    {
        var nextDate = NextDate(baseDate, c);
        var nextMeter = c.MeterInterval is decimal mi && baseMeter is decimal bm ? bm + mi : (decimal?)null;
        int? daysLeft = nextDate is DateTime nd ? (int)(nd - today.Date).TotalDays : null;
        decimal? meterLeft = nextMeter is decimal nm && currentMeter is decimal cm ? nm - cm : null;
        string state;
        if (daysLeft < 0 || meterLeft <= 0) state = "overdue";
        else if (daysLeft <= c.WarnDays || meterLeft <= c.WarnMeter) state = "due";
        else if (nextDate is null && meterLeft is null) state = "unknown";
        else state = "ok";
        return new MaintenanceDue(nextDate, nextMeter, currentMeter, state, daysLeft, meterLeft);
    }

    /// <summary>Số giờ dừng máy (làm tròn 2 chữ số); chưa có giờ kết thúc → null.</summary>
    public static decimal? DowntimeHours(DateTime? start, DateTime? end)
        => start is DateTime s && end is DateTime e ? decimal.Round((decimal)(e - s).TotalHours, 2) : null;

    /// <summary>TK tập hợp chi phí của lệnh: thường xuyên — TK chi phí của tài sản; sửa chữa lớn / nâng cấp — TK sửa chữa lớn.</summary>
    public static string Target(string kind, string expenseAccount, string? wipAccount)
        => kind == "routine" ? expenseAccount : wipAccount ?? throw new ErpException("Lệnh chưa có TK tập hợp chi phí sửa chữa lớn.");

    /// <summary>
    /// Bút toán hoàn thành lệnh (một phiếu kế toán): dòng chi phí khác Nợ TK tập hợp / Có TK của dòng; sửa chữa lớn kết chuyển toàn bộ chi phí
    /// (chứng từ gắn lệnh + dòng chi phí khác) Nợ TK chi phí hoặc TK chi phí trả trước / Có TK sửa chữa lớn; nâng cấp Nợ TK nguyên giá / Có TK sửa chữa lớn.
    /// </summary>
    /// <param name="linkedCost">Chi phí đã tập hợp trên TK tập hợp từ chứng từ gắn lệnh (đã ghi sổ).</param>
    public static List<GenLine> CompletionLines(string kind, string? treatment, string target, string expenseAccount, string? prepaidAccount,
        string? assetAccount, IReadOnlyList<MaintenanceCostLine> costs, decimal linkedCost, string label, int? jobId)
    {
        var lines = costs.Select(c => new GenLine(target, c.CreditAccount, c.Amount, $"{c.Description} - {label}", jobId, c.PartnerId)).ToList();
        var total = linkedCost + costs.Sum(c => c.Amount);
        if (total < 0) throw new ErpException($"Chi phí tập hợp của lệnh âm ({total:#,##0}) — kiểm tra chứng từ gắn lệnh.");
        if (kind == "routine") return lines;
        if (total <= 0) throw new ErpException("Lệnh chưa có chi phí nào để kết chuyển.");
        var debit = kind switch
        {
            "major" when treatment == "prepaid" => prepaidAccount ?? throw new ErpException("Chưa chọn TK chi phí trả trước."),
            "major" => expenseAccount,
            "upgrade" => assetAccount ?? throw new ErpException("Thiếu TK nguyên giá của TSCĐ."),
            _ => throw new ErpException($"Loại lệnh '{kind}' không hợp lệ."),
        };
        var text = kind == "upgrade" ? "Tăng nguyên giá do nâng cấp" : treatment == "prepaid" ? "Chi phí sửa chữa lớn chờ phân bổ" : "Kết chuyển chi phí sửa chữa lớn";
        lines.Add(new GenLine(debit, target, total, $"{text} - {label}", jobId));
        return lines;
    }
}
