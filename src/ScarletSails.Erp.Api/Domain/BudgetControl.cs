namespace ScarletSails.Erp.Api.Domain;

/// <summary>Tuỳ chọn kiểm soát ngân sách của đơn vị (165).</summary>
/// <param name="Mode">off = tắt; warn = cảnh báo, vẫn lưu; block = chặn (người có quyền budget.override vượt được khi ghi lý do).</param>
/// <param name="Period">Kỳ so sánh: month = tháng phát sinh; ytd = luỹ kế từ tháng 1 đến tháng phát sinh; year = cả năm.</param>
/// <param name="WarnPercent">Cảnh báo sớm khi số đã dùng (thực hiện + cam kết) đạt tỷ lệ này của ngân sách; null = không cảnh báo sớm.</param>
public sealed record BudgetControlSettings(string Mode, string Period, decimal? WarnPercent)
{
    public static readonly BudgetControlSettings Default = new("off", "ytd", null);
    public static readonly string[] Modes = ["off", "warn", "block"];
    public static readonly string[] Periods = ["month", "ytd", "year"];
}

/// <summary>Dòng ngân sách chi phí (bản đang dùng của năm). Chiều null = mọi giá trị; khoản mục phí / bộ phận gồm cả mã con.</summary>
public sealed record BudgetLineDef(int Id, int Year, int LineNo, string Account, int? JobId, int? ExpenseItemId, int? StatCodeId, decimal[] Months,
    string? Label = null, string? JobCode = null, string? ExpenseItemCode = null, string? StatCode = null);

/// <summary>Chứng từ cam kết: đề nghị mua (PR), đơn mua (PO), đề nghị chi (CR).</summary>
public sealed record BudgetDocRef(string Kind, int Id);

/// <summary>Một khoản đã dùng ngân sách (VND, không gồm thuế GTGT được khấu trừ): số thực hiện từ sổ cái (Doc = null) hoặc cam kết của một chứng từ.</summary>
public sealed record BudgetSpend(string? Account, int? JobId, int? ExpenseItemId, int? StatCodeId, int Year, int Month, decimal Amount,
    BudgetDocRef? Doc = null, string? DocNo = null);

/// <summary>Kết quả kiểm tra một dòng ngân sách cho chứng từ.</summary>
/// <param name="Committed">Cam kết còn mở của chứng từ khác.</param>
/// <param name="ThisDoc">Cam kết của chính chứng từ (sau khi lưu).</param>
/// <param name="Before">Số đã dùng (thực hiện + mọi cam kết) trước khi lưu chứng từ.</param>
/// <param name="After">Số đã dùng sau khi lưu = Actual + Committed + ThisDoc.</param>
/// <param name="Status">ok / near (đạt ngưỡng cảnh báo sớm) / over (vượt).</param>
/// <param name="Blocks">Đơn vị chọn chặn, dòng vượt và chứng từ làm tăng số đã dùng của dòng.</param>
public sealed record BudgetCheckRow(BudgetLineDef Line, int FromMonth, int ToMonth, decimal Budget, decimal Actual, decimal Committed, decimal ThisDoc,
    decimal Before, decimal After, string Status, bool Blocks)
{
    public decimal Available => Budget - After;
    public decimal Over => Math.Max(0, After - Budget);
}

/// <summary>Cây danh mục (khoản mục phí, mã thống kê): mã con thuộc mã cha.</summary>
public sealed class CodeTree(IReadOnlyDictionary<int, int?> parentOf)
{
    public static readonly CodeTree Empty = new(new Dictionary<int, int?>());

    public bool Under(int? code, int root)
    {
        for (int? c = code, depth = 0; c is int x && depth < 50; c = parentOf.GetValueOrDefault(x), depth++)
            if (x == root) return true;
        return false;
    }
}

/// <summary>Kiểm soát ngân sách khi phát sinh (165) — so khớp dòng ngân sách, kỳ kiểm tra, đánh giá vượt.</summary>
public static class BudgetControl
{
    public const string Marker = "Vượt ngân sách";
    public const int MinReason = 10;

    /// <summary>Kỳ so sánh (tháng đầu, tháng cuối) của năm ngân sách cho khoản phát sinh ở tháng <paramref name="month"/>.</summary>
    public static (int From, int To) Window(string period, int month) => period switch
    {
        "month" => (month, month),
        "year" => (1, 12),
        _ => (1, month),
    };

    /// <summary>
    /// TK mà hoá đơn mua sẽ ghi Nợ cho dòng đề nghị mua / đơn mua (cùng quy tắc mặc định của hoá đơn mua, <see cref="ItemInfo"/>):
    /// hàng có kho → TK kho của mặt hàng (mặc định theo loại); dịch vụ → TK chi phí của mặt hàng (chưa khai báo → null, không so ngân sách).
    /// </summary>
    public static string? PurchaseAccount(string itemType, string? inventoryAccount, string? expenseAccount)
    {
        var info = new ItemInfo(0, "", "", "", itemType, inventoryAccount, null, null, expenseAccount, 0, true);
        return info.IsStock ? info.InventoryAcc : info.ExpenseAcc;
    }

    public static bool Matches(BudgetLineDef line, BudgetSpend s, CodeTree items, CodeTree stats)
        => s.Account is not null && s.Year == line.Year && s.Account.StartsWith(line.Account, StringComparison.Ordinal)
           && (line.JobId is null || s.JobId == line.JobId)
           && (line.ExpenseItemId is not int ei || items.Under(s.ExpenseItemId, ei))
           && (line.StatCodeId is not int sc || stats.Under(s.StatCodeId, sc));

    /// <summary>
    /// Đánh giá các dòng ngân sách mà chứng từ chạm tới (trước hoặc sau khi lưu).
    /// <paramref name="before"/> / <paramref name="after"/>: mọi cam kết còn mở trước / sau khi lưu (sau gồm cam kết của chính chứng từ, đánh dấu Doc = doc).
    /// Kỳ kiểm tra theo tháng của chứng từ (<paramref name="year"/>, <paramref name="month"/>).
    /// </summary>
    public static List<BudgetCheckRow> Evaluate(BudgetControlSettings settings, IReadOnlyList<BudgetLineDef> lines, IReadOnlyList<BudgetSpend> actual,
        IReadOnlyList<BudgetSpend> before, IReadOnlyList<BudgetSpend> after, BudgetDocRef doc, int year, int month, CodeTree items, CodeTree stats)
    {
        var (m1, m2) = Window(settings.Period, month);
        bool In(BudgetSpend s) => s.Year == year && s.Month >= m1 && s.Month <= m2;
        var mineAfter = after.Where(s => s.Doc == doc).ToList();
        var mineBefore = before.Where(s => s.Doc == doc).ToList();
        var rows = new List<BudgetCheckRow>();
        foreach (var l in lines.Where(l => l.Year == year))
        {
            bool M(BudgetSpend s) => Matches(l, s, items, stats);
            if (!mineAfter.Any(M) && !mineBefore.Any(M)) continue;
            var budget = l.Months.Skip(m1 - 1).Take(m2 - m1 + 1).Sum();
            var act = actual.Where(s => In(s) && M(s)).Sum(s => s.Amount);
            var others = after.Where(s => s.Doc != doc && In(s) && M(s)).Sum(s => s.Amount);
            var mine = mineAfter.Where(s => In(s) && M(s)).Sum(s => s.Amount);
            var used0 = act + before.Where(s => In(s) && M(s)).Sum(s => s.Amount);
            var used1 = act + others + mine;
            var status = used1 > budget ? "over"
                : settings.WarnPercent is decimal p && budget > 0 && used1 * 100 >= budget * p ? "near" : "ok";
            var blocks = settings.Mode == "block" && status == "over" && used1 > used0;
            rows.Add(new BudgetCheckRow(l, m1, m2, budget, act, others, mine, used0, used1, status, blocks));
        }
        return rows;
    }

    public static string Describe(BudgetLineDef l)
    {
        var dims = new List<string> { $"TK {l.Account}" };
        if (l.JobCode is not null) dims.Add($"vụ việc {l.JobCode}");
        if (l.ExpenseItemCode is not null) dims.Add($"khoản mục {l.ExpenseItemCode}");
        if (l.StatCode is not null) dims.Add($"bộ phận {l.StatCode}");
        return string.Join(", ", dims);
    }

    private static string Money(decimal v) => v.ToString("#,##0", System.Globalization.CultureInfo.InvariantCulture).Replace(',', '.');

    private static string Months(BudgetCheckRow r) => r.FromMonth == r.ToMonth ? $"tháng {r.FromMonth}/{r.Line.Year}"
        : r.FromMonth == 1 && r.ToMonth == 12 ? $"năm {r.Line.Year}" : $"tháng {r.FromMonth}–{r.ToMonth}/{r.Line.Year}";

    /// <summary>Thông báo cho dòng vượt / đạt ngưỡng: ngân sách, thực hiện, cam kết khác, chứng từ này, vượt bao nhiêu.</summary>
    public static string Message(BudgetCheckRow r)
        => $"{(r.Status == "over" ? Marker : "Sắp hết ngân sách")} {Describe(r.Line)} ({Months(r)}): ngân sách {Money(r.Budget)}, đã thực hiện {Money(r.Actual)}, "
           + $"cam kết khác {Money(r.Committed)}, chứng từ này {Money(r.ThisDoc)}"
           + (r.Status == "over" ? $" — vượt {Money(r.Over)}." : $" — đã dùng {(r.Budget == 0 ? 0 : decimal.Round(r.After * 100 / r.Budget, 1))}%.");

    /// <summary>Lý do vượt ngân sách: bắt buộc, tối thiểu <see cref="MinReason"/> ký tự, tối đa 500.</summary>
    public static string? ValidateReason(string? reason)
    {
        var t = reason?.Trim() ?? "";
        if (t.Length < MinReason) return $"Ghi lý do vượt ngân sách (tối thiểu {MinReason} ký tự).";
        return t.Length > 500 ? "Lý do vượt ngân sách tối đa 500 ký tự." : null;
    }
}
