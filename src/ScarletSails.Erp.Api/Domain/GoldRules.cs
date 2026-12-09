namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Vàng tiền tệ: TK 1113x (vàng tại quỹ) và 1123x (vàng gửi ngân hàng) ghi bằng một loại vàng trong danh mục tiền tệ (currencies.kind = gold):
/// số nguyên tệ là khối lượng, tỷ giá là giá vàng VNĐ cho một đơn vị — để sổ có khối lượng cho kiểm kê / xác nhận số dư và đánh giá lại cuối kỳ.
/// </summary>
public static class GoldRules
{
    public static bool IsGoldAccount(string? account)
        => account is not null && (account.StartsWith("1113", StringComparison.Ordinal) || account.StartsWith("1123", StringComparison.Ordinal));

    /// <summary>
    /// Chứng từ người dùng lập (không áp cho chứng từ hệ thống như đánh giá tỷ giá): có TK vàng thì loại tiền phải là loại vàng;
    /// ghi bằng loại vàng thì phải có TK vàng (tránh ghi khối lượng vào TK khác).
    /// </summary>
    public static string? VoucherProblem(IEnumerable<(string Debit, string Credit)> lines, string currency, bool currencyIsGold)
    {
        var goldAccount = lines.SelectMany(l => new[] { l.Debit, l.Credit }).FirstOrDefault(IsGoldAccount);
        if (goldAccount is not null && !currencyIsGold)
            return $"TK {goldAccount} là vàng tiền tệ — chọn loại tiền là một loại vàng (số tiền dòng là khối lượng, tỷ giá là giá vàng).";
        if (goldAccount is null && currencyIsGold)
            return $"{currency} là vàng tiền tệ — chứng từ ghi bằng loại vàng phải có TK 1113 (vàng tại quỹ) hoặc 1123 (vàng gửi ngân hàng).";
        return null;
    }

    /// <summary>Số dư đầu kỳ: TK vàng nhập bằng loại vàng (có khối lượng); loại vàng chỉ dùng cho TK vàng.</summary>
    public static string? OpeningProblem(string account, string currency, bool currencyIsGold)
    {
        if (IsGoldAccount(account) && !currencyIsGold)
            return $"TK {account} là vàng tiền tệ — số dư đầu kỳ nhập theo loại vàng: khối lượng (nguyên tệ) và giá trị VNĐ.";
        if (!IsGoldAccount(account) && currencyIsGold)
            return $"{currency} là vàng tiền tệ — chỉ dùng cho TK 1113 / 1123.";
        return null;
    }

    /// <summary>Tài khoản ngân hàng: TK 1121x tiền gửi VNĐ, 1122x ngoại tệ (không phải vàng), 1123x một loại vàng.</summary>
    public static string? BankAccountProblem(string glAccount, string currency, bool currencyIsGold)
    {
        if (glAccount.StartsWith("1121", StringComparison.Ordinal) && currency != "VND")
            return $"TK {glAccount} là tiền gửi VNĐ — loại tiền phải là VND (ngoại tệ dùng TK 1122, vàng dùng TK 1123).";
        if (glAccount.StartsWith("1122", StringComparison.Ordinal) && (currency == "VND" || currencyIsGold))
            return $"TK {glAccount} là tiền gửi ngoại tệ — chọn một ngoại tệ (USD, EUR…).";
        if (glAccount.StartsWith("1123", StringComparison.Ordinal) && !currencyIsGold)
            return $"TK {glAccount} là vàng gửi ngân hàng — chọn một loại vàng (khai ở Tiền tệ và tỷ giá).";
        if (!glAccount.StartsWith("1123", StringComparison.Ordinal) && currencyIsGold)
            return $"{currency} là vàng tiền tệ — tài khoản gửi vàng dùng TK 1123.";
        return null;
    }
}
