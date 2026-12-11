namespace ScarletSails.Erp.Api.Domain;

/// <summary>Quy tắc phê duyệt dùng chung.</summary>
public static class ApprovalRules
{
    /// <summary>
    /// Số cấp cần duyệt của một khoản (116): cấp đầu tiên có hạn mức ≥ số tiền thì duyệt xong ở đó; không cấp nào → đủ mọi cấp.
    /// </summary>
    public static int LevelsNeeded(decimal amount, IReadOnlyList<decimal?> stepMax)
    {
        for (var i = 0; i < stepMax.Count; i++)
            if (stepMax[i] is decimal m && amount <= m) return i + 1;
        return stepMax.Count;
    }
}
