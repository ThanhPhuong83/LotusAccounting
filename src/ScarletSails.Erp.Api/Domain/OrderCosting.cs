using System.Text.RegularExpressions;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một nhóm bút toán sổ cái của một vụ việc (đã gộp theo TK, TK đối ứng); không gồm chứng từ kết chuyển lãi lỗ (KC).</summary>
/// <param name="Recovery">Thu hồi phụ phẩm, phế liệu (266): Có 154 làm giảm chi phí, không phải giá thành đã ra.</param>
public sealed record JobMove(string Account, string? Contra, decimal Debit, decimal Credit, bool Recovery = false);

/// <summary>Chi phí, giá thành, doanh thu luỹ kế của một đối tượng tập hợp chi phí (đơn hàng).</summary>
/// <param name="Incurred">Chi phí sản xuất đã tập hợp (gồm dở dang đầu kỳ khai báo và chi phí chung được phân bổ) = dở dang hiện tại + đã chuyển ra khỏi 154.</param>
/// <param name="Wip">Dở dang: dở dang đầu kỳ + số dư 154, 621, 622, 623, 627 của đối tượng.</param>
/// <param name="Output">Giá thành đã chuyển ra khỏi 154 (nhập kho thành phẩm, kết chuyển giá vốn).</param>
public sealed record JobCostSummary(decimal Incurred, decimal Wip, decimal Output, decimal Revenue, decimal Cogs, decimal Gross, decimal? Margin);

/// <summary>Đơn đặt hàng bán là đối tượng tập hợp chi phí (129): vụ việc tạo từ đơn, tổng hợp chi phí – giá thành – lãi gộp theo đơn.</summary>
public static class OrderCosting
{
    private static readonly Regex Production = new("^(154|62)", RegexOptions.Compiled);

    /// <summary>Mã vụ việc tạo từ đơn: số đơn; trùng thì thêm hậu tố -2, -3… (tối đa 30 ký tự).</summary>
    public static string JobCode(string orderNo, ISet<string> taken)
    {
        var baseCode = orderNo.Trim();
        if (baseCode.Length > 30) baseCode = baseCode[..30];
        if (!taken.Contains(baseCode)) return baseCode;
        for (var n = 2; ; n++)
        {
            var suffix = $"-{n}";
            var code = (baseCode.Length + suffix.Length > 30 ? baseCode[..(30 - suffix.Length)] : baseCode) + suffix;
            if (!taken.Contains(code)) return code;
        }
    }

    /// <summary>Tên vụ việc tạo từ đơn (tối đa 250 ký tự).</summary>
    public static string JobName(string orderNo, string partnerName, string? description)
    {
        var name = $"Đơn hàng {orderNo.Trim()} – {partnerName.Trim()}";
        if (!string.IsNullOrWhiteSpace(description)) name += $" ({description.Trim()})";
        return name.Length > 250 ? name[..249] + "…" : name;
    }

    /// <summary>
    /// Tổng hợp theo đối tượng. Dở dang = dở dang đầu kỳ + Σ(Nợ − Có) 154/62x. Giá thành đã ra = Σ Có 154 đối ứng ngoài 154/62x.
    /// Thu hồi phụ phẩm, phế liệu trừ thẳng vào chi phí.
    /// Chi phí đã tập hợp = dở dang + đã ra (chuyển nội bộ 62x → 154 cùng đối tượng tự triệt tiêu; chi phí chung phân bổ vào 154 được tính).
    /// Doanh thu = Σ(Có − Nợ) 511, 521; giá vốn = Σ(Nợ − Có) 632.
    /// </summary>
    public static JobCostSummary Summarize(IEnumerable<JobMove> moves, decimal wipOpening)
    {
        decimal wip = wipOpening, output = 0, revenue = 0, cogs = 0;
        foreach (var m in moves)
        {
            if (Production.IsMatch(m.Account))
            {
                wip += m.Debit - m.Credit;
                if (m.Account.StartsWith("154") && !m.Recovery && !Production.IsMatch(m.Contra ?? "")) output += m.Credit;
            }
            else if (m.Account.StartsWith("511") || m.Account.StartsWith("521")) revenue += m.Credit - m.Debit;
            else if (m.Account.StartsWith("632")) cogs += m.Debit - m.Credit;
        }
        var gross = revenue - cogs;
        return new JobCostSummary(wip + output, wip, output, revenue, cogs, gross, revenue == 0 ? null : decimal.Round(gross * 100 / revenue, 1));
    }
}

/// <summary>Số liệu của tháng dùng để gợi ý phương pháp tính giá thành.</summary>
/// <param name="Jobs">Số đối tượng (vụ việc) có chi phí trực tiếp 621–627 / 154 hoặc dở dang trong tháng.</param>
/// <param name="OrderJobs">Trong đó: vụ việc gắn đơn đặt hàng bán.</param>
/// <param name="ContractJobs">Trong đó: vụ việc gắn hợp đồng bán.</param>
/// <param name="DirectCost">Chi phí 621–627 ghi đúng vụ việc trong tháng.</param>
/// <param name="SharedCost">Chi phí 621–627 không ghi vụ việc trong tháng.</param>
/// <param name="MaterialCost">Chi phí NVL trực tiếp (621) trong tháng.</param>
/// <param name="LaborCost">Chi phí nhân công trực tiếp (622) trong tháng.</param>
/// <param name="Products">Số thành phẩm khác nhau báo hoàn thành trong tháng (lệnh sản xuất).</param>
/// <param name="MaxProductsPerJob">Số thành phẩm nhiều nhất của một vụ việc (hoặc cả kỳ khi không theo vụ việc).</param>
/// <param name="SemiFinished">Có mặt hàng vừa hoàn thành từ sản xuất vừa được xuất cho sản xuất (621) trong tháng → bán thành phẩm.</param>
/// <param name="PreviousMode">Cách tính của lần tính giá thành gần nhất trước tháng (null: chưa tính).</param>
public sealed record CostingSignals(int Jobs, int OrderJobs, int ContractJobs, decimal DirectCost, decimal SharedCost, decimal MaterialCost, decimal LaborCost,
    int Products, int MaxProductsPerJob, bool SemiFinished, string? PreviousMode, string? PreviousAlloc, string? PreviousWip);

public sealed record CostingSuggestion(string Mode, string AllocMethod, string WipMethod, string SharedBasis, List<string> Reasons, List<string> Warnings);

/// <summary>Gợi ý phương pháp tính giá thành từ số liệu thực tế của tháng (đối tượng tập hợp chi phí, sản phẩm, cơ cấu chi phí).</summary>
public static class CostingAdvisor
{
    public static readonly IReadOnlyDictionary<string, string> ModeNames = new Dictionary<string, string>
    {
        ["simple"] = "giản đơn", ["job"] = "theo đối tượng (vụ việc / đơn hàng / công trình / hợp đồng)", ["step"] = "phân bước",
    };

    private static string Pct(decimal part, decimal total) => total == 0 ? "0%" : $"{decimal.Round(part * 100 / total, 0)}%";

    public static CostingSuggestion Suggest(CostingSignals s)
    {
        var reasons = new List<string>();
        var warnings = new List<string>();
        var total = s.DirectCost + s.SharedCost;

        // Tháng chưa có số liệu sản xuất: giữ phương pháp kỳ trước (nhất quán), không gợi ý đổi.
        if (total == 0 && s.Jobs == 0 && s.Products == 0)
        {
            reasons.Add(s.PreviousMode is string keep
                ? $"Tháng chưa có chi phí 621–627, dở dang hay thành phẩm hoàn thành → giữ phương pháp kỳ trước ({ModeNames.GetValueOrDefault(keep, keep)})."
                : "Tháng chưa có chi phí 621–627, dở dang hay thành phẩm hoàn thành.");
            return new CostingSuggestion(s.PreviousMode ?? "simple", s.PreviousAlloc ?? "coefficient", s.PreviousWip ?? "manual", "direct", reasons, warnings);
        }
        string mode;
        if (s.SemiFinished && s.Jobs >= 2)
        {
            mode = "step";
            reasons.Add("Có bán thành phẩm hoàn thành rồi được xuất tiếp cho sản xuất trong tháng → quy trình nhiều bước: tính giá thành phân bước, mỗi bước là một vụ việc.");
        }
        else if (s.Jobs > 0 && (s.OrderJobs + s.ContractJobs > 0 || s.DirectCost >= s.SharedCost))
        {
            mode = "job";
            var src = new List<string>();
            if (s.OrderJobs > 0) src.Add($"{s.OrderJobs} đơn đặt hàng");
            if (s.ContractJobs > 0) src.Add($"{s.ContractJobs} hợp đồng");
            reasons.Add(src.Count > 0
                ? $"Chi phí tháng ghi theo {s.Jobs} vụ việc ({string.Join(", ", src)}) → tính giá thành theo đối tượng tập hợp chi phí."
                : $"{Pct(s.DirectCost, total)} chi phí 621–627 đã ghi đúng {s.Jobs} vụ việc → tính giá thành theo đối tượng tập hợp chi phí.");
        }
        else
        {
            mode = "simple";
            reasons.Add(s.Jobs == 0
                ? "Chi phí 621–627 không ghi theo vụ việc → quy trình sản xuất liên tục: tính giá thành giản đơn cả kỳ."
                : $"Chỉ {Pct(s.DirectCost, total)} chi phí ghi theo vụ việc, phần lớn là chi phí chung → tính giản đơn (hoặc ghi vụ việc cho chi phí để tính theo đối tượng).");
        }

        string alloc;
        if (s.MaxProductsPerJob > 1)
        {
            alloc = s.PreviousAlloc == "norm" ? "norm" : "coefficient";
            reasons.Add(alloc == "norm"
                ? $"Một quy trình ra {s.MaxProductsPerJob} thành phẩm, kỳ trước chia theo giá thành định mức → giữ phương pháp tỷ lệ (định mức)."
                : $"Một quy trình ra {s.MaxProductsPerJob} thành phẩm → phương pháp hệ số (khai hệ số quy đổi); có giá thành định mức thì chọn tỷ lệ.");
        }
        else
        {
            alloc = s.PreviousAlloc ?? "coefficient";
            if (s.Products > 0) reasons.Add("Mỗi đối tượng một thành phẩm → không cần chia giá thành giữa các sản phẩm.");
        }

        string wip;
        if (total > 0 && s.MaterialCost >= total * 0.7m)
        {
            wip = "material";
            reasons.Add($"NVL trực tiếp chiếm {Pct(s.MaterialCost, total)} chi phí → đánh giá sản phẩm dở dang theo chi phí NVL trực tiếp (nhập SL dở dang).");
        }
        else
        {
            wip = "manual";
            if (total > 0) reasons.Add($"NVL trực tiếp chỉ chiếm {Pct(s.MaterialCost, total)} chi phí → nhập giá trị dở dang cuối kỳ theo kiểm kê / ước tính hoàn thành tương đương.");
        }

        var basis = "direct";
        if (mode != "simple" && s.SharedCost > 0)
        {
            basis = s.MaterialCost >= s.LaborCost && s.MaterialCost >= total * 0.5m ? "621" : s.LaborCost > s.MaterialCost ? "622" : "direct";
            reasons.Add($"Chi phí chung chưa ghi vụ việc {Pct(s.SharedCost, total)} → phân bổ theo "
                + (basis == "621" ? "NVL trực tiếp (621)." : basis == "622" ? "nhân công trực tiếp (622)." : "tổng chi phí trực tiếp."));
        }
        if (mode != "simple" && total > 0 && s.SharedCost > s.DirectCost)
            warnings.Add($"Chi phí chung ({Pct(s.SharedCost, total)}) lớn hơn chi phí trực tiếp — kiểm tra lại việc ghi vụ việc trên phiếu xuất NVL, bảng lương.");
        if (s.PreviousMode is string pm && pm != mode)
            warnings.Add($"Kỳ trước tính {ModeNames.GetValueOrDefault(pm, pm)} — đổi phương pháp trong niên độ phải có lý do và thuyết minh trên báo cáo tài chính (nguyên tắc nhất quán).");
        if (mode == "simple" && s.Products == 0 && total > 0)
            warnings.Add("Tháng có chi phí sản xuất nhưng lệnh sản xuất chưa báo hoàn thành — nhập SL thành phẩm khi tính.");
        return new CostingSuggestion(mode, alloc, wip, basis, reasons, warnings);
    }
}
