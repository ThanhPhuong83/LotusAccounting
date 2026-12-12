using System.Globalization;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Hợp đồng xây dựng theo Chuẩn mực kế toán số 15 (168). Luỹ kế từ khởi công đến cuối kỳ (đoạn 36); phần chênh lệch với kỳ trước là số ghi nhận kỳ này.
/// <list type="bullet">
/// <item>Thanh toán theo tiến độ kế hoạch (đoạn 22a): doanh thu = tỷ lệ hoàn thành nhà thầu tự xác định × tổng doanh thu, không phụ thuộc hoá đơn (Nợ 337 / Có 511).</item>
/// <item>Thanh toán theo giá trị khối lượng thực hiện (đoạn 22b): doanh thu = phần khách hàng xác nhận trên hoá đơn đã lập (đã ghi sổ ở hoá đơn), tỷ lệ = doanh thu đó / tổng doanh thu.</item>
/// <item>Phương pháp (đoạn 30): chi phí đã phát sinh (trừ chi phí cho công việc tương lai, tạm ứng nhà thầu phụ — đoạn 31) / tổng chi phí dự toán; đánh giá phần
/// công việc (%); khối lượng hoàn thành / tổng khối lượng.</item>
/// <item>Không ước tính được đáng tin cậy (đoạn 32–33): doanh thu = chi phí đã phát sinh có khả năng thu hồi, chi phí = chi phí đã phát sinh, không ghi lợi nhuận.</item>
/// </list>
/// Giá vốn luỹ kế theo tỷ lệ × tổng chi phí dự toán nhưng không vượt chi phí đã phát sinh (không để TK dở dang âm); phương pháp chi phí: đúng bằng chi phí đã tính tỷ lệ.
/// </summary>
public static class Construction
{
    public static readonly Dictionary<string, string> BillingMethods = new()
    {
        ["plan"] = "Thanh toán theo tiến độ kế hoạch (doanh thu theo phần hoàn thành nhà thầu tự xác định — Nợ 337 / Có 511)",
        ["volume"] = "Thanh toán theo giá trị khối lượng thực hiện được khách hàng xác nhận (doanh thu theo hoá đơn)",
    };

    public static readonly Dictionary<string, string> ProgressMethods = new()
    {
        ["cost"] = "Tỷ lệ chi phí đã phát sinh so với tổng chi phí dự toán",
        ["survey"] = "Đánh giá phần công việc đã hoàn thành",
        ["physical"] = "Tỷ lệ khối lượng đã hoàn thành so với tổng khối lượng",
    };

    public static readonly Dictionary<string, string> VariationKinds = new()
    {
        ["variation"] = "Thay đổi theo yêu cầu của khách hàng (đoạn 13)",
        ["bonus"] = "Tiền thưởng (đoạn 14)",
        ["claim"] = "Khoản thanh toán khác — bồi thường chi phí ngoài giá hợp đồng (đoạn 15)",
    };

    public sealed record Inputs(
        string BillingMethod, string ProgressMethod, bool Reliable,
        decimal TotalRevenue, decimal TotalCost,
        decimal CostIncurred, decimal ExcludedCost,
        decimal? SurveyPercent, decimal? PhysicalDone, decimal? PhysicalTotal,
        decimal? RecoverableCost, decimal InvoicedRevenue,
        decimal PrevRevenue, decimal PrevCost);

    public sealed record Result(decimal? Percent, decimal CumRevenue, decimal CumCost, decimal RevenueThis, decimal CostThis,
        decimal ExpectedProfit, List<string> Warnings);

    public static Result Compute(Inputs i)
    {
        var warnings = new List<string>();
        if (i.ExcludedCost < 0) throw new ErpException("Chi phí loại trừ không được âm.");
        if (i.ExcludedCost > i.CostIncurred) throw new ErpException("Chi phí loại trừ lớn hơn chi phí đã phát sinh.");
        decimal? pct = null;
        decimal cumRevenue, cumCost;
        if (!i.Reliable)
        {
            var recoverable = i.RecoverableCost ?? i.CostIncurred;
            if (recoverable < 0) throw new ErpException("Chi phí có khả năng thu hồi không được âm.");
            if (recoverable > i.CostIncurred) throw new ErpException("Chi phí có khả năng thu hồi không vượt chi phí đã phát sinh.");
            cumRevenue = i.BillingMethod == "volume" ? i.InvoicedRevenue : recoverable;
            cumCost = i.CostIncurred;
            if (i.BillingMethod == "volume" && i.InvoicedRevenue > recoverable)
                warnings.Add("Không ước tính được kết quả đáng tin cậy nhưng doanh thu theo hoá đơn đã vượt chi phí có khả năng thu hồi — kế toán xem lại (đoạn 32–33).");
            if (recoverable < i.CostIncurred)
                warnings.Add($"Chi phí không có khả năng thu hồi {Fmt(i.CostIncurred - recoverable)} ghi nhận ngay vào chi phí (đoạn 34).");
        }
        else
        {
            if (i.TotalRevenue <= 0) throw new ErpException("Chưa có tổng doanh thu hợp đồng (dự toán) — không xác định được doanh thu theo phần hoàn thành.");
            decimal p;
            if (i.BillingMethod == "volume")
                p = i.InvoicedRevenue / i.TotalRevenue;
            else
                p = i.ProgressMethod switch
                {
                    "cost" => i.TotalCost > 0 ? (i.CostIncurred - i.ExcludedCost) / i.TotalCost
                        : throw new ErpException("Chưa có tổng chi phí dự toán — không dùng được phương pháp tỷ lệ chi phí."),
                    "survey" => (i.SurveyPercent ?? throw new ErpException("Nhập tỷ lệ phần công việc đã hoàn thành theo đánh giá (%).")) / 100m,
                    "physical" => i.PhysicalTotal is > 0
                        ? (i.PhysicalDone ?? throw new ErpException("Nhập khối lượng đã hoàn thành.")) / i.PhysicalTotal.Value
                        : throw new ErpException("Hợp đồng chưa khai tổng khối lượng phải hoàn thành."),
                    _ => throw new ErpException("Phương pháp xác định phần hoàn thành không hợp lệ."),
                };
            if (p < 0) throw new ErpException("Tỷ lệ hoàn thành không được âm.");
            if (p > 1)
            {
                if (i.BillingMethod == "plan")
                    throw new ErpException(i.ProgressMethod == "cost"
                        ? "Chi phí đã phát sinh vượt tổng chi phí dự toán — điều chỉnh dự toán (thay đổi ước tính, đoạn 36) trước khi ghi nhận."
                        : "Tỷ lệ hoàn thành vượt 100%.");
                warnings.Add("Doanh thu theo hoá đơn đã vượt tổng doanh thu hợp đồng — cập nhật dự toán / khoản thay đổi đã được chấp thuận.");
            }
            pct = decimal.Round(p * 100, 4);
            cumRevenue = i.BillingMethod == "volume" ? i.InvoicedRevenue : decimal.Round(Math.Min(p, 1) * i.TotalRevenue, 0);
            var costByPct = i.BillingMethod == "plan" && i.ProgressMethod == "cost"
                ? i.CostIncurred - i.ExcludedCost
                : decimal.Round(Math.Min(p, 1) * i.TotalCost, 0);
            cumCost = Math.Min(costByPct, i.CostIncurred);
            if (costByPct > i.CostIncurred)
                warnings.Add($"Giá vốn theo tỷ lệ ({Fmt(costByPct)}) lớn hơn chi phí đã phát sinh ({Fmt(i.CostIncurred)}) — chỉ ghi nhận bằng chi phí đã phát sinh; "
                             + "xem lại dự toán hoặc chi phí chưa tập hợp.");
        }
        var expected = i.TotalRevenue - i.TotalCost;
        if (i.TotalRevenue > 0 && expected < 0)
            warnings.Add($"Tổng chi phí dự toán vượt tổng doanh thu hợp đồng — lỗ dự kiến {Fmt(-expected)}. Chuẩn mực 15 không quy định trích trước khoản lỗ này; "
                         + "nếu chính sách kế toán của đơn vị ghi nhận ngay thì lập bút toán riêng.");
        var revenueThis = cumRevenue - i.PrevRevenue;
        var costThis = cumCost - i.PrevCost;
        if (revenueThis < 0) warnings.Add($"Doanh thu luỹ kế giảm so với kỳ trước — ghi giảm doanh thu {Fmt(-revenueThis)} (thay đổi ước tính, đoạn 36).");
        if (costThis < 0) warnings.Add($"Giá vốn luỹ kế giảm so với kỳ trước — ghi giảm giá vốn {Fmt(-costThis)}.");
        return new(pct, cumRevenue, cumCost, revenueThis, costThis, expected, warnings);
    }

    /// <summary>Dòng phiếu kế toán ghi nhận kỳ: doanh thu (chỉ thanh toán theo tiến độ kế hoạch) Nợ 337 / Có 511; giá vốn Nợ 632 / Có 154; số âm thì đảo vế.</summary>
    public static List<(string Debit, string Credit, decimal Amount, string Description)> Entries(string billingMethod, decimal revenueThis, decimal costThis,
        string billingAccount, string revenueAccount, string costAccount, string wipAccount)
    {
        var list = new List<(string, string, decimal, string)>();
        if (billingMethod == "plan" && revenueThis != 0)
            list.Add(revenueThis > 0
                ? (billingAccount, revenueAccount, revenueThis, "Doanh thu theo phần công việc hoàn thành")
                : (revenueAccount, billingAccount, -revenueThis, "Ghi giảm doanh thu theo phần công việc hoàn thành"));
        if (costThis != 0)
            list.Add(costThis > 0
                ? (costAccount, wipAccount, costThis, "Giá vốn tương ứng phần công việc hoàn thành")
                : (wipAccount, costAccount, -costThis, "Ghi giảm giá vốn tương ứng phần công việc hoàn thành"));
        return list;
    }

    /// <summary>Trình bày theo đoạn 37–41: phải thu theo tiến độ kế hoạch = doanh thu luỹ kế − hoá đơn luỹ kế khi dương; phải trả theo tiến độ kế hoạch khi âm.</summary>
    public static (decimal Receivable, decimal Payable) Progress(decimal cumRevenue, decimal billed)
        => cumRevenue >= billed ? (cumRevenue - billed, 0) : (0, billed - cumRevenue);

    public static string[] Prefixes(string csv)
        => csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToArray();

    private static string Fmt(decimal v) => v.ToString("#,0", CultureInfo.GetCultureInfo("vi-VN"));
}
