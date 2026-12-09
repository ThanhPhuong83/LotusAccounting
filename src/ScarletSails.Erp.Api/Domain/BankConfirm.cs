namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Xác nhận số dư tiền gửi ngân hàng (VNĐ, ngoại tệ, vàng gửi ngân hàng): so số dư trên sổ với số ngân hàng xác nhận tại một ngày.
/// Chênh lệch chưa rõ nguyên nhân ghi theo số của ngân hàng: sổ lớn hơn → giấy báo nợ Nợ 1388 / Có 112x; sổ nhỏ hơn → giấy báo có Nợ 112x / Có 3388.
/// Ngoại tệ / vàng: chênh lệch tính theo nguyên tệ / khối lượng, quy VNĐ như kiểm kê quỹ (<see cref="CashCount.ForeignResult"/>).
/// </summary>
public static class BankConfirm
{
    public const string ShortageAccount = "1388";
    public const string SurplusAccount = "3388";

    /// <param name="book">Số dư sổ (VND; ngoại tệ / vàng: nguyên tệ / khối lượng).</param>
    /// <param name="confirmed">Số ngân hàng xác nhận, cùng đơn vị với <paramref name="book"/>.</param>
    public static CashCount.Settlement? Settle(decimal book, decimal confirmed, string bankAccount, string confirmNo, DateTime date, string currency = "VND", bool gold = false)
    {
        var diff = confirmed - book;
        var day = date.ToString("dd'/'MM'/'yyyy", System.Globalization.CultureInfo.InvariantCulture);
        var what = gold ? $"vàng {currency} gửi ngân hàng" : currency == "VND" ? "tiền gửi" : $"tiền gửi {currency}";
        if (diff > 0) return new("BC", bankAccount, SurplusAccount, diff, $"Số dư {what} theo ngân hàng lớn hơn sổ (xác nhận {confirmNo} ngày {day}), chờ xử lý");
        if (diff < 0) return new("BN", ShortageAccount, bankAccount, -diff, $"Số dư {what} theo ngân hàng nhỏ hơn sổ (xác nhận {confirmNo} ngày {day}), chờ xử lý");
        return null;
    }

    /// <summary>Số ngân hàng xác nhận: VND không số lẻ; ngoại tệ / vàng tối đa số lẻ của loại tiền (≤ 2).</summary>
    public static string? AmountProblem(decimal confirmed, string currency, int decimals, string? goldUnit)
    {
        if (confirmed < 0) return goldUnit is not null ? "Khối lượng ngân hàng xác nhận không được âm." : "Số dư ngân hàng xác nhận không được âm.";
        var places = currency == "VND" ? 0 : Math.Clamp(decimals, 0, 2);
        if (decimal.Round(confirmed, places) != confirmed)
            return places == 0 ? $"Số dư {currency} không có số lẻ." : $"Số dư {(goldUnit is not null ? $"vàng ({goldUnit})" : currency)} có tối đa {places} số lẻ.";
        return null;
    }
}
