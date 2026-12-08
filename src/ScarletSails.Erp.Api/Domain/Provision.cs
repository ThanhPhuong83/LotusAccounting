namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Mức trích lập dự phòng nợ phải thu khó đòi theo thời gian quá hạn (Thông tư 48/2019/TT-BTC): từ 6 tháng đến dưới 1 năm 30%,
/// 1 đến dưới 2 năm 50%, 2 đến dưới 3 năm 70%, từ 3 năm trở lên 100%. Ngày quy ước: 6 tháng = 180 ngày, 1 năm = 365 ngày.
/// </summary>
public static class Provision
{
    public static decimal Rate(int daysOverdue) => daysOverdue switch
    {
        >= 1095 => 100m,
        >= 730 => 70m,
        >= 365 => 50m,
        >= 180 => 30m,
        _ => 0m,
    };

    public static string Band(int daysOverdue) => daysOverdue switch
    {
        >= 1095 => "Từ 3 năm trở lên",
        >= 730 => "2 đến dưới 3 năm",
        >= 365 => "1 đến dưới 2 năm",
        >= 180 => "6 tháng đến dưới 1 năm",
        _ => "Dưới 6 tháng",
    };

    /// <summary>Số dự phòng của một khoản (đồng chẵn).</summary>
    public static decimal Amount(decimal remaining, int daysOverdue) => Math.Round(remaining * Rate(daysOverdue) / 100m, 0, MidpointRounding.AwayFromZero);
}
