using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Số dư một TK chi tiết: dương = dư Nợ, âm = dư Có.</summary>
public sealed record AccountBalance(string Account, decimal NetDebit);

/// <summary>Một dòng bút toán sinh tự động.</summary>
/// <param name="Currency">Loại tiền của số dư được đánh giá lại (chênh lệch tỷ giá) — ghi vào sổ cái để lần sau tính tiếp đúng.</param>
/// <param name="CreditJobSplit">Bên Có ghi vụ việc <paramref name="CreditJobId"/> (có thể null) thay vì JobId.</param>
/// <param name="LoanId">Khế ước vay (dòng lãi vay 635 / 335).</param>
/// <param name="Currency">Loại tiền gắn vào dòng sổ cái của chứng từ VND (bút toán thuộc số dư ngoại tệ).</param>
/// <param name="AmountFc">Nguyên tệ ghi kèm (trích lãi vay ngoại tệ: 335 theo dõi nguyên tệ); null = 0.</param>
public sealed record GenLine(string Debit, string Credit, decimal Amount, string Description, int? JobId = null, int? PartnerId = null,
    string? Currency = null, int? CreditJobId = null, bool CreditJobSplit = false, int? LoanId = null, decimal? AmountFc = null);

/// <summary>Số dư ngoại tệ của một khoản mục tiền tệ: nguyên tệ và VND (dư Nợ dương); LoanId = phần của một khế ước vay (TK 341 / 335).</summary>
public sealed record FxBalance(string Account, int? PartnerId, string Currency, decimal Fc, decimal Vnd, int? LoanId = null);

/// <summary>Số dư ngoại tệ trước khi tách theo khế ước: Opening = số dư đầu kỳ nhập tay (không gắn khế ước); LoanId = dòng sổ ghi khế ước.</summary>
public sealed record FxRow(string Account, int? PartnerId, string Currency, int? LoanId, bool Opening, decimal Fc, decimal Vnd);

/// <summary>Dư nợ gốc đầu kỳ (nguyên tệ, số dương) khai trên khế ước ngoại tệ — để chia số dư đầu kỳ TK vay cho từng khế ước.</summary>
public sealed record LoanOpening(int LoanId, string Account, int? LenderId, string Currency, decimal Fc);

/// <summary>Một lần đánh giá lại tài sản (áp dụng từ ngày 01 tháng Month).</summary>
/// <param name="AccumulatedAt">Luỹ kế đã trích đến hết tháng trước (không gồm điều chỉnh đánh giá lại).</param>
/// <param name="BookAccumulated">Luỹ kế trên sổ lúc đánh giá (gồm điều chỉnh các lần trước).</param>
public sealed record AssetRevaluation(DateTime Month, decimal OldCost, int OldMonths, decimal AccumulatedAt, decimal BookAccumulated,
    decimal NewCost, decimal NewAccumulated, int RemainingMonths);

/// <summary>Số dư một TK theo vụ việc (chi phí sản xuất, dở dang).</summary>
public sealed record CostEntry(string Account, int? JobId, decimal Amount);

/// <summary>So chi phí, dở dang đầu vào của lần tính giá thành với số hiện tại.</summary>
public static class CostEntryRules
{
    /// <summary>Chữ ký chi phí 621–627 và dở dang 154 theo TK × vụ việc (bỏ dòng 0, không phụ thuộc thứ tự).</summary>
    public static string Signature(IEnumerable<CostEntry> costs, IEnumerable<CostEntry> wip)
        => string.Join(";", costs.Concat(wip).GroupBy(e => (e.Account, e.JobId)).Select(g => (g.Key.Account, g.Key.JobId, Amount: g.Sum(x => x.Amount)))
            .Where(x => x.Amount != 0).OrderBy(x => x.Account, StringComparer.Ordinal).ThenBy(x => x.JobId ?? 0)
            .Select(x => $"{x.Account}/{x.JobId}/{x.Amount.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}"));

    /// <summary>Số liệu đã đổi sau lần tính? Lần tính cũ chưa lưu chữ ký thì so tổng chi phí và tổng dở dang đầu vào (thiếu số thì coi như chưa đổi).</summary>
    public static bool Stale(string? savedSig, decimal? savedCost, decimal? savedWip, IReadOnlyCollection<CostEntry> costs, IReadOnlyCollection<CostEntry> wip)
        => savedSig is not null ? savedSig != Signature(costs, wip)
            : (savedCost is decimal c && c != costs.Sum(x => x.Amount)) || (savedWip is decimal w && w != wip.Sum(x => x.Amount));
}

/// <param name="FinishedUnits">SL thành phẩm hoàn thành quy đổi (đánh giá dở dang theo NVL).</param>
public sealed record CostPoolSpec(int? JobId, string WipMethod, decimal WipClosing, decimal WipQuantity, decimal FinishedUnits, string? Label = null);

/// <param name="Material">Chi phí NVL trực tiếp gồm dở dang đầu kỳ (căn cứ đánh giá dở dang theo NVL).</param>
/// <param name="TransferIn">Giá thành bán thành phẩm nhận từ bước trước (giá thành phân bước).</param>
/// <param name="TransferOut">Giá thành bán thành phẩm chuyển sang bước sau (bước này không nhập kho thành phẩm).</param>
/// <param name="ElementCost">Chi phí trong kỳ (trực tiếp + phân bổ) theo khoản mục 621 / 622 / 623 / 627 (<see cref="CostElements"/>).</param>
/// <param name="Recovered">Thu hồi phụ phẩm, phế liệu trong kỳ (266), đã trừ trong Material và Total.</param>
public sealed record CostPoolResult(int? JobId, decimal WipOpen, decimal Direct, decimal Shared, decimal Material, decimal WipClosing,
    decimal Total, List<GenLine> Lines, decimal TransferIn = 0, decimal TransferOut = 0, decimal[]? ElementCost = null, decimal Recovered = 0);

public sealed record AssetAssignment(string? Department, string ExpenseAccount, int? JobId);

/// <summary>Điều chuyển tài sản áp dụng từ ngày 01 tháng Month.</summary>
public sealed record AssetTransfer(DateTime Month, AssetAssignment Old, AssetAssignment New);

public static class PeriodEndRules
{
    /// <summary>Kết chuyển số dư TK sang TK đích (mọi chiều): dư Nợ → Nợ đích/Có TK, dư Có → Nợ TK/Có đích.</summary>
    private static GenLine? Transfer(string account, decimal netDebit, string target, string description)
    {
        if (netDebit == 0 || account == target) return null;
        return netDebit > 0
            ? new GenLine(target, account, netDebit, description)
            : new GenLine(account, target, -netDebit, description);
    }

    private static bool Starts(string acc, params string[] prefixes) => prefixes.Any(p => acc.StartsWith(p, StringComparison.Ordinal));

    /// <summary>
    /// Kết chuyển xác định kết quả kinh doanh từ số dư cuối tháng các TK loại 5–8:
    /// (1) 521 → 511; (2) 511, 515, 711 → 911; (3) 632, 635, 641, 642, 811, 821 → 911; (4) 911 → 4212.
    /// TK 621/622/627/623 không kết chuyển ở đây (thuộc giá thành → 154).
    /// </summary>
    public static List<GenLine> Closing(IReadOnlyList<AccountBalance> balances, string profitAccount = "4212")
    {
        var bal = balances.Where(b => b.NetDebit != 0).ToDictionary(b => b.Account, b => b.NetDebit);
        var lines = new List<GenLine>();
        void Add(GenLine? l)
        {
            if (l is null) return;
            lines.Add(l);
            bal[l.Debit] = bal.GetValueOrDefault(l.Debit) + l.Amount;
            bal[l.Credit] = bal.GetValueOrDefault(l.Credit) - l.Amount;
        }

        // (1) Giảm trừ doanh thu về TK doanh thu có số dư lớn nhất (mặc định 5111).
        var revenueTarget = bal.Where(b => Starts(b.Key, "511") && b.Value < 0).OrderBy(b => b.Value).Select(b => b.Key).FirstOrDefault() ?? "5111";
        foreach (var a in bal.Keys.Where(k => Starts(k, "521")).OrderBy(k => k).ToList())
            Add(Transfer(a, bal[a], revenueTarget, "Kết chuyển các khoản giảm trừ doanh thu"));

        foreach (var a in bal.Keys.Where(k => Starts(k, "511", "515", "711")).OrderBy(k => k).ToList())
            Add(Transfer(a, bal[a], "911", a.StartsWith("511") ? "Kết chuyển doanh thu thuần" : a.StartsWith("515") ? "Kết chuyển doanh thu tài chính" : "Kết chuyển thu nhập khác"));

        foreach (var a in bal.Keys.Where(k => Starts(k, "632", "635", "641", "642", "811", "821")).OrderBy(k => k).ToList())
        {
            var desc = a[..3] switch
            {
                "632" => "Kết chuyển giá vốn hàng bán",
                "635" => "Kết chuyển chi phí tài chính",
                "641" => "Kết chuyển chi phí bán hàng",
                "642" => "Kết chuyển chi phí quản lý doanh nghiệp",
                "811" => "Kết chuyển chi phí khác",
                _ => "Kết chuyển chi phí thuế TNDN",
            };
            Add(Transfer(a, bal[a], "911", desc));
        }

        Add(Transfer("911", bal.GetValueOrDefault("911"), profitAccount, "Kết chuyển lãi/lỗ"));
        return lines;
    }

    /// <summary>Khấu hao/phân bổ đường thẳng một tháng, không vượt giá trị còn lại.</summary>
    public static decimal MonthlyDepreciation(decimal cost, int months, decimal accumulated)
    {
        if (months <= 0) throw new ErpException("Số tháng khấu hao phải lớn hơn 0.");
        var remaining = cost - accumulated;
        if (remaining <= 0) return 0;
        var monthly = decimal.Round(cost / months, 0, MidpointRounding.AwayFromZero);
        // Phần lẻ do làm tròn (tối đa vài đồng) dồn vào tháng cuối để giá trị còn lại về đúng 0.
        return remaining - monthly <= months ? remaining : monthly;
    }

    /// <summary>
    /// Khấu hao/phân bổ của tài sản trong tháng (y, m).
    /// Trọn tháng (mặc định): tính cả tháng bắt đầu, thôi tính từ tháng có ngày ghi giảm.
    /// Theo ngày: tháng bắt đầu tính từ ngày bắt đầu, tháng ghi giảm tính đến hết ngày trước ngày ghi giảm;
    /// số tháng lẻ = khấu hao tháng × số ngày sử dụng / số ngày của tháng.
    /// </summary>
    public static decimal DepreciationForMonth(decimal cost, int months, decimal accumulated, DateTime start, DateTime? disposal,
        int y, int m, bool byDay)
    {
        var first = new DateTime(y, m, 1);
        var last = first.AddMonths(1).AddDays(-1);
        if (start.Date > last) return 0;
        if (!byDay)
            return disposal is DateTime d0 && d0.Date <= last ? 0 : MonthlyDepreciation(cost, months, accumulated);

        var from = start.Date > first ? start.Date : first;
        var to = disposal is DateTime d ? d.Date.AddDays(-1) : last;
        if (to > last) to = last;
        if (to < from) return 0;
        var days = (to - from).Days + 1;
        var inMonth = DateTime.DaysInMonth(y, m);
        if (days == inMonth) return MonthlyDepreciation(cost, months, accumulated);
        var remaining = cost - accumulated;
        if (remaining <= 0) return 0;
        var monthly = decimal.Round(cost / months, 0, MidpointRounding.AwayFromZero);
        return Math.Min(remaining, decimal.Round(monthly * days / inMonth, 0, MidpointRounding.AwayFromZero));
    }

    /// <summary>
    /// Khấu hao / phân bổ tháng (y, m) có tính các lần đánh giá lại: từ tháng đánh giá lại, tài sản tính như tài sản mới có
    /// nguyên giá = giá trị còn lại mới, số tháng = số tháng còn lại, đã khấu hao = phần trích sau lần đánh giá lại;
    /// trước lần đánh giá lại đầu tiên dùng nguyên giá, số tháng cũ.
    /// accumulated: luỹ kế đã trích (trước khi theo dõi + các tháng) đến hết tháng trước, KHÔNG gồm điều chỉnh do đánh giá lại.
    /// </summary>
    public static decimal AssetDepreciation(decimal cost, int months, decimal accumulated, DateTime start, DateTime? disposal,
        int y, int m, bool byDay, IReadOnlyList<AssetRevaluation>? revaluations)
    {
        if (revaluations is null || revaluations.Count == 0)
            return DepreciationForMonth(cost, months, accumulated, start, disposal, y, m, byDay);
        var first = new DateTime(y, m, 1);
        var ordered = revaluations.OrderBy(r => r.Month).ToList();
        var r = ordered.LastOrDefault(x => x.Month <= first);
        if (r is null) return DepreciationForMonth(ordered[0].OldCost, ordered[0].OldMonths, accumulated, start, disposal, y, m, byDay);
        return DepreciationForMonth(r.NewCost - r.NewAccumulated, r.RemainingMonths, accumulated - r.AccumulatedAt, r.Month, disposal, y, m, byDay);
    }

    /// <summary>Phần hao mòn luỹ kế tăng (+) / giảm (−) do các lần đánh giá lại (ngoài số đã trích).</summary>
    public static decimal RevaluationAdjustment(IEnumerable<AssetRevaluation>? revaluations)
        => revaluations?.Sum(r => r.NewAccumulated - r.BookAccumulated) ?? 0;

    /// <summary>
    /// Bút toán đánh giá lại TSCĐ: chênh lệch nguyên giá Nợ TK nguyên giá / Có 412 (tăng) hoặc ngược lại (giảm);
    /// chênh lệch hao mòn Nợ 412 / Có TK hao mòn (tăng) hoặc ngược lại (giảm).
    /// </summary>
    public static List<GenLine> RevaluationLines(string assetAccount, string depAccount, decimal oldCost, decimal bookAccumulated,
        decimal newCost, decimal newAccumulated, string surplus = "412")
    {
        var lines = new List<GenLine>();
        var dc = newCost - oldCost;
        if (dc > 0) lines.Add(new GenLine(assetAccount, surplus, dc, "Đánh giá tăng nguyên giá"));
        if (dc < 0) lines.Add(new GenLine(surplus, assetAccount, -dc, "Đánh giá giảm nguyên giá"));
        var da = newAccumulated - bookAccumulated;
        if (da > 0) lines.Add(new GenLine(surplus, depAccount, da, "Đánh giá tăng hao mòn luỹ kế"));
        if (da < 0) lines.Add(new GenLine(depAccount, surplus, -da, "Đánh giá giảm hao mòn luỹ kế"));
        return lines;
    }

    /// <summary>Bộ phận / TK chi phí / vụ việc của tài sản trong tháng (y, m): lần điều chuyển đầu tiên sau tháng đó giữ giá trị cũ.</summary>
    public static AssetAssignment AssignmentFor(AssetAssignment current, IEnumerable<AssetTransfer> transfers, int y, int m)
    {
        var first = new DateTime(y, m, 1);
        return transfers.Where(t => t.Month > first).OrderBy(t => t.Month).Select(t => t.Old).FirstOrDefault() ?? current;
    }

    /// <summary>
    /// Kết chuyển lợi nhuận chưa phân phối năm nay (4212) sang năm trước (4211) đầu năm mới:
    /// dư Có (lãi) → Nợ 4212 / Có 4211; dư Nợ (lỗ) → Nợ 4211 / Có 4212.
    /// </summary>
    public static GenLine? RetainedCarry(decimal netDebit4212, string from = "4212", string to = "4211")
        => netDebit4212 == 0 ? null
            : netDebit4212 < 0
                ? new GenLine(from, to, -netDebit4212, "Kết chuyển lợi nhuận chưa phân phối năm trước")
                : new GenLine(to, from, netDebit4212, "Kết chuyển lỗ chưa xử lý năm trước");

    /// <summary>
    /// Chênh lệch tỷ giá cuối kỳ của khoản mục tiền tệ có gốc ngoại tệ (tiền, phải thu, phải trả, vay…):
    /// VND đúng = nguyên tệ × tỷ giá cuối kỳ; nguyên tệ đã về 0 thì VND còn lại là chênh lệch đã thực hiện (khi thu, trả tiền).
    /// Lãi (số dư Nợ ròng tăng) → Nợ TK / Có 515; lỗ → Nợ 635 / Có TK. Loại tiền thiếu tỷ giá được bỏ qua và báo lại.
    /// </summary>
    /// <param name="loanCodes">Mã khế ước để ghi vào diễn giải dòng của từng khế ước.</param>
    public static List<GenLine> FxRevaluation(IEnumerable<FxBalance> balances, IReadOnlyDictionary<string, decimal> rates,
        List<string> missingRates, string gain = "515", string loss = "635", IReadOnlyDictionary<int, string>? loanCodes = null)
    {
        var lines = new List<GenLine>();
        foreach (var b in balances.OrderBy(b => b.Account, StringComparer.Ordinal).ThenBy(b => b.PartnerId).ThenBy(b => b.Currency).ThenBy(b => b.LoanId))
        {
            decimal target;
            if (b.Fc == 0) target = 0;
            else if (rates.TryGetValue(b.Currency, out var rate)) target = decimal.Round(b.Fc * rate, 0, MidpointRounding.AwayFromZero);
            else
            {
                if (!missingRates.Contains(b.Currency)) missingRates.Add(b.Currency);
                continue;
            }
            var diff = target - b.Vnd;
            if (diff == 0) continue;
            var desc = b.Fc == 0 ? $"Chênh lệch tỷ giá đã thực hiện ({b.Currency})" : $"Đánh giá lại số dư {b.Currency} cuối kỳ";
            if (b.LoanId is int lid) desc += $" — khế ước {loanCodes?.GetValueOrDefault(lid) ?? lid.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
            lines.Add(diff > 0
                ? new GenLine(b.Account, gain, diff, desc, null, b.PartnerId, b.Currency, LoanId: b.LoanId)
                : new GenLine(loss, b.Account, -diff, desc, null, b.PartnerId, b.Currency, LoanId: b.LoanId));
        }
        return lines;
    }

    /// <summary>
    /// Tách số dư ngoại tệ (theo TK, đối tượng, loại tiền) thành phần của từng khế ước vay để đánh giá tỷ giá riêng từng khế ước:
    /// <list type="bullet">
    /// <item>dòng sổ ghi khế ước → phần của khế ước đó;</item>
    /// <item>số dư đầu kỳ nhập tay (không gắn khế ước) chia cho các khế ước khai dư nợ đầu kỳ cùng TK, bên cho vay, loại tiền theo nguyên tệ (VND theo tỷ lệ
    /// nguyên tệ, phần lẻ làm tròn vào khế ước cuối) — chỉ khi tổng dư nợ đầu kỳ khai trên khế ước không vượt số dư đầu kỳ của TK;</item>
    /// <item>phần còn lại không gắn khế ước giữ riêng; nếu phần đó chỉ còn VND (nguyên tệ = 0 — chênh lệch đánh giá các kỳ trước khi chưa tách khế ước) thì chia
    /// cho các khế ước còn dư nguyên tệ theo nguyên tệ, để không vừa ghi lãi vừa ghi lỗ cho cùng một khoản.</item>
    /// </list>
    /// TK không có khế ước: một dòng như trước (LoanId = null).
    /// </summary>
    public static List<FxBalance> FxByLoan(IEnumerable<FxRow> rows, IReadOnlyList<LoanOpening> openings)
    {
        var result = new List<FxBalance>();
        foreach (var g in rows.GroupBy(r => (r.Account, r.PartnerId, r.Currency)))
        {
            var (account, partner, currency) = g.Key;
            var loans = new SortedDictionary<int, (decimal Fc, decimal Vnd)>();
            void Add(int id, decimal fc, decimal vnd)
            {
                var x = loans.GetValueOrDefault(id);
                loans[id] = (x.Fc + fc, x.Vnd + vnd);
            }
            foreach (var r in g.Where(r => r.LoanId is not null && !r.Opening)) Add(r.LoanId!.Value, r.Fc, r.Vnd);
            var openFc = g.Where(r => r.Opening).Sum(r => r.Fc);
            var openVnd = g.Where(r => r.Opening).Sum(r => r.Vnd);

            // Dư nợ đầu kỳ khai trên khế ước là số dương; trên TK vay (dư Có) nguyên tệ là số âm, TK cho vay 128x / 228x (dư Nợ, 121) là số dương.
            var sign = account.StartsWith("128") || account.StartsWith("228") ? 1 : -1;
            var cands = openings.Where(o => o.Account == account && o.Currency == currency && o.Fc != 0 && (partner is null || o.LenderId == partner))
                .OrderBy(o => o.LoanId).ToList();
            var candFc = cands.Sum(o => sign * o.Fc);
            if (cands.Count > 0 && openFc != 0 && Math.Sign(candFc) == Math.Sign(openFc) && Math.Abs(candFc) <= Math.Abs(openFc))
            {
                decimal restFc = openFc, restVnd = openVnd;
                foreach (var o in cands)
                {
                    var fc = sign * o.Fc;
                    var vnd = decimal.Round(openVnd * fc / openFc, 0, MidpointRounding.AwayFromZero);
                    Add(o.LoanId, fc, vnd);
                    restFc -= fc;
                    restVnd -= vnd;
                }
                if (restFc == 0 && restVnd != 0)
                {
                    Add(cands[^1].LoanId, 0, restVnd);
                    restVnd = 0;
                }
                (openFc, openVnd) = (restFc, restVnd);
            }

            var nullFc = openFc + g.Where(r => r.LoanId is null && !r.Opening).Sum(r => r.Fc);
            var nullVnd = openVnd + g.Where(r => r.LoanId is null && !r.Opening).Sum(r => r.Vnd);
            var live = loans.Where(x => x.Value.Fc != 0).ToList();
            if (nullFc == 0 && nullVnd != 0 && live.Count > 0 && live.Select(x => Math.Sign(x.Value.Fc)).Distinct().Count() == 1)
            {
                var total = live.Sum(x => x.Value.Fc);
                var left = nullVnd;
                for (var i = 0; i < live.Count; i++)
                {
                    var share = i == live.Count - 1 ? left : decimal.Round(nullVnd * live[i].Value.Fc / total, 0, MidpointRounding.AwayFromZero);
                    Add(live[i].Key, 0, share);
                    left -= share;
                }
                nullVnd = 0;
            }

            foreach (var (id, x) in loans)
                if (x.Fc != 0 || x.Vnd != 0) result.Add(new FxBalance(account, partner, currency, x.Fc, x.Vnd, id));
            if (nullFc != 0 || nullVnd != 0) result.Add(new FxBalance(account, partner, currency, nullFc, nullVnd));
        }
        return result;
    }

    /// <summary>Căn cứ phân bổ chi phí chung khi tính giá thành theo vụ việc.</summary>
    public static readonly string[] SharedBases = ["direct", "621", "622", "labor-hours", "machine-hours", "hours"];

    public static string BasisLabel(string basis) => basis switch
    {
        "direct" => "chi phí trực tiếp",
        "621" => "chi phí 621",
        "622" => "chi phí 622",
        "labor-hours" => "giờ công",
        "machine-hours" => "giờ máy",
        _ => "giờ công / giờ máy",
    };

    /// <summary>
    /// Tập hợp chi phí sản xuất theo đối tượng (nhóm giá thành).
    /// byJob = false: một nhóm nhận mọi chi phí 621/622/623/627 và dở dang 154 (giản đơn như trước).
    /// byJob = true: mỗi nhóm là một vụ việc; chi phí ghi đúng vụ việc là chi phí trực tiếp; chi phí không vụ việc (hoặc vụ việc
    /// không tính) là chi phí chung, phân bổ theo căn cứ: "621" NVL trực tiếp, "622" nhân công trực tiếp, "direct" tổng chi phí trực tiếp;
    /// theo giờ thực tế báo cáo công đoạn trong tháng của các lệnh sản xuất thuộc vụ việc (162, <paramref name="hours"/>): "labor-hours" giờ công,
    /// "machine-hours" giờ máy, "hours" chi phí chung 622 theo giờ công còn lại (621 / 623 / 627) theo giờ máy.
    /// Dở dang cuối kỳ: "manual" nhập tay; "material" theo chi phí NVL trực tiếp
    /// = (dở dang đầu kỳ + NVL trong kỳ) × SL dở dang / (SL hoàn thành quy đổi + SL dở dang).
    /// </summary>
    /// <param name="steps">Giá thành phân bước: các nhóm là các bước theo thứ tự; giá thành bước trước (bán thành phẩm) chuyển hết
    /// sang bước sau (Nợ 154 vụ việc sau / Có 154 vụ việc trước) và tính như NVL chính của bước sau khi đánh giá dở dang.</param>
    /// <param name="recovered">Thu hồi phụ phẩm, phế liệu trong kỳ theo vụ việc (số dương): đã làm giảm số dư <paramref name="wip154"/> nên được cộng trả lại vào dở
    /// dang đầu kỳ và trừ vào chi phí NVL trong kỳ (266).</param>
    /// <param name="scope">Vụ việc chung của nhà máy → các vụ việc của nhà máy đó (270): chi phí chung ghi vào vụ việc chung chỉ phân bổ trong nhà máy.</param>
    /// <param name="shops">Vụ việc chi phí chung của phân xưởng → giờ (công, máy) tại trung tâm của phân xưởng theo vụ việc (287): chi phí ghi vụ việc phân xưởng
    /// (không chọn tính) chỉ phân bổ cho vụ việc có giờ tại phân xưởng, theo giờ công (TK 622) hoặc giờ máy (TK khác), không theo căn cứ chung.</param>
    public static List<CostPoolResult> CostPools(IReadOnlyList<CostEntry> costs, IReadOnlyList<CostEntry> wip154,
        IReadOnlyList<CostPoolSpec> pools, bool byJob, string basis = "direct", bool steps = false,
        IReadOnlyDictionary<int, (decimal Labor, decimal Machine)>? hours = null, IReadOnlyList<CostEntry>? recovered = null,
        IReadOnlyDictionary<int, HashSet<int>>? scope = null, IReadOnlyDictionary<int, IReadOnlyDictionary<int, (decimal Labor, decimal Machine)>>? shops = null)
    {
        if (steps && !byJob) throw new ErpException("Giá thành phân bước cần mỗi bước là một vụ việc.");
        if (steps && pools.Count < 2) throw new ErpException("Giá thành phân bước cần ít nhất hai bước.");
        if (pools.Count == 0) throw new ErpException("Chưa có nhóm giá thành.");
        if (!SharedBases.Contains(basis))
            throw new ErpException("Căn cứ phân bổ chi phí chung phải là 621, 622, tổng chi phí trực tiếp, giờ công, giờ máy hoặc giờ công / giờ máy.");
        var lines = pools.Select(_ => new List<GenLine>()).ToArray();
        var direct = new decimal[pools.Count];
        var shared = new decimal[pools.Count];
        var material = new decimal[pools.Count];
        var wipOpen = new decimal[pools.Count];
        var elems = pools.Select(_ => new decimal[CostElements.Keys.Length]).ToArray();
        void Elem(int i, string acc, decimal amt) { var k = CostElements.IndexOf(acc); if (k >= 0) elems[i][k] += amt; }

        GenLine Move(string acc, decimal amt, int? debitJob, int? creditJob, bool split) => amt > 0
            ? new GenLine("154", acc, amt, "Kết chuyển chi phí sản xuất", debitJob, null, null, creditJob, split)
            : new GenLine(acc, "154", -amt, "Kết chuyển chi phí sản xuất", split ? creditJob : debitJob, null, null, split ? debitJob : null, split);

        if (!byJob)
        {
            if (pools.Count != 1) throw new ErpException("Giá thành giản đơn chỉ có một nhóm.");
            foreach (var g in costs.GroupBy(c => c.Account).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var amt = g.Sum(c => c.Amount);
                if (amt == 0) continue;
                lines[0].Add(Move(g.Key, amt, null, null, false));
                direct[0] += amt;
                Elem(0, g.Key, amt);
                if (g.Key.StartsWith("621", StringComparison.Ordinal)) material[0] += amt;
            }
            wipOpen[0] = wip154.Sum(w => w.Amount);
        }
        else
        {
            var jobs = pools.Select(p => p.JobId ?? throw new ErpException("Giá thành theo vụ việc: mỗi nhóm phải chọn vụ việc.")).ToList();
            if (jobs.Distinct().Count() != jobs.Count) throw new ErpException("Một vụ việc được chọn hai lần.");
            for (var i = 0; i < pools.Count; i++)
            {
                foreach (var c in costs.Where(c => c.JobId == jobs[i] && c.Amount != 0).OrderBy(c => c.Account, StringComparer.Ordinal))
                {
                    lines[i].Add(Move(c.Account, c.Amount, jobs[i], null, false));
                    direct[i] += c.Amount;
                    Elem(i, c.Account, c.Amount);
                    if (c.Account.StartsWith("621", StringComparison.Ordinal)) material[i] += c.Amount;
                }
                wipOpen[i] = wip154.Where(w => w.JobId == jobs[i]).Sum(w => w.Amount);
            }
            // Căn cứ của từng khoản chi phí chung: theo chi phí đã tập hợp hoặc theo giờ báo cáo công đoạn (162).
            string KindOf(string account) => basis == "hours" ? (account.StartsWith("622", StringComparison.Ordinal) ? "labor-hours" : "machine-hours") : basis;
            HashSet<int>? Within(int? job) => job is int k && scope is not null && scope.TryGetValue(k, out var set) && jobs.Any(set.Contains) ? set : null;
            decimal[] BasisOf(string kind, HashSet<int>? within = null) => jobs.Select(j => within is not null && !within.Contains(j) ? 0 : kind switch
            {
                "labor-hours" => hours?.GetValueOrDefault(j).Labor ?? 0,
                "machine-hours" => hours?.GetValueOrDefault(j).Machine ?? 0,
                _ => costs.Where(c => c.JobId == j && (kind == "direct" || c.Account.StartsWith(kind, StringComparison.Ordinal))).Sum(c => c.Amount),
            }).ToArray();
            var common = costs.Where(c => c.Amount != 0 && (c.JobId is null || !jobs.Contains(c.JobId.Value))).OrderBy(c => c.Account, StringComparer.Ordinal).ToList();
            bool IsShop(int? job) => job is int k && shops is not null && shops.ContainsKey(k);
            decimal[] ShopBasis(int shop, string account) => jobs.Select(j => shops![shop].TryGetValue(j, out var h) ? (account.StartsWith("622", StringComparison.Ordinal) ? h.Labor : h.Machine) : 0).ToArray();
            foreach (var g in common.Where(c => IsShop(c.JobId)).GroupBy(c => (Shop: c.JobId!.Value, Labor: c.Account.StartsWith("622", StringComparison.Ordinal))))
                if (ShopBasis(g.Key.Shop, g.Key.Labor ? "622" : "627").Sum() <= 0)
                    throw new ErpException($"Có chi phí {FinancialReports.Fmt(g.Sum(c => c.Amount))} của một phân xưởng nhưng các vụ việc tính giá thành chưa có {(g.Key.Labor ? "giờ công" : "giờ máy")} báo cáo công đoạn trong tháng tại trung tâm của phân xưởng đó.");
            foreach (var g in common.Where(c => !IsShop(c.JobId)).GroupBy(c => (Kind: KindOf(c.Account), Plant: Within(c.JobId) is null ? null : c.JobId)))
                if (BasisOf(g.Key.Kind, Within(g.Key.Plant)).Sum() <= 0)
                    throw new ErpException($"Có chi phí chung {FinancialReports.Fmt(g.Sum(c => c.Amount))}{(g.Key.Plant is null ? "" : " của một nhà máy")} nhưng các vụ việc{(g.Key.Plant is null ? "" : " của nhà máy đó")} chưa có {BasisLabel(g.Key.Kind)} để làm căn cứ phân bổ"
                        + (g.Key.Kind.EndsWith("hours", StringComparison.Ordinal) ? " (báo cáo công đoạn trong tháng của lệnh sản xuất thuộc vụ việc)." : "."));
            foreach (var c in common)
            {
                var basisOf = IsShop(c.JobId) ? ShopBasis(c.JobId!.Value, c.Account) : BasisOf(KindOf(c.Account), Within(c.JobId));
                var basisTotal = basisOf.Sum();
                var last = Array.FindLastIndex(basisOf, b => b > 0);
                decimal used = 0;
                for (var i = 0; i < pools.Count; i++)
                {
                    if (basisOf[i] <= 0) continue;
                    var part = i == last ? c.Amount - used : Money0(c.Amount * basisOf[i] / basisTotal);
                    used += part;
                    if (part == 0) continue;
                    lines[i].Add(Move(c.Account, part, jobs[i], c.JobId, true));
                    shared[i] += part;
                    Elem(i, c.Account, part);
                    if (c.Account.StartsWith("621", StringComparison.Ordinal)) material[i] += part;
                }
            }
        }

        var rec = pools.Select(p => (recovered ?? []).Where(r => !byJob || r.JobId == p.JobId).Sum(r => r.Amount)).ToArray();
        for (var i = 0; i < pools.Count; i++)
        {
            wipOpen[i] += rec[i];
            material[i] -= rec[i];
        }

        var result = new List<CostPoolResult>();
        decimal carry = 0;
        for (var i = 0; i < pools.Count; i++)
        {
            var transferIn = steps ? carry : 0;
            var p = pools[i];
            var label = p.JobId is int j ? $"Vụ việc {p.Label ?? j.ToString()}" : "Giá thành";
            decimal wipClose;
            if (p.WipMethod == "material")
            {
                if (p.WipQuantity < 0) throw new ErpException($"{label}: số lượng dở dang không được âm.");
                var units = p.FinishedUnits + p.WipQuantity;
                wipClose = units <= 0 || p.WipQuantity == 0 ? 0 : Money0((wipOpen[i] + material[i] + transferIn) * p.WipQuantity / units);
            }
            else if (p.WipMethod == "manual")
            {
                if (p.WipClosing < 0) throw new ErpException($"{label}: dở dang cuối kỳ không được âm.");
                wipClose = Money0(p.WipClosing);
            }
            else throw new ErpException("Cách đánh giá dở dang phải là nhập tay hoặc theo nguyên vật liệu trực tiếp.");
            var net = wipOpen[i] + direct[i] + shared[i] + transferIn - rec[i];
            var total = net - wipClose;
            if (total < 0) throw new ErpException($"{label}: dở dang cuối kỳ lớn hơn tổng chi phí ({FinancialReports.Fmt(net)}{(rec[i] != 0 ? $", đã trừ thu hồi phụ phẩm, phế liệu {FinancialReports.Fmt(rec[i])}" : "")}).");
            decimal transferOut = 0;
            if (steps && i < pools.Count - 1)
            {
                transferOut = total;
                carry = total;
                if (total > 0)
                    lines[i].Add(new GenLine("154", "154", total, $"Kết chuyển bán thành phẩm {p.Label} sang bước sau",
                        pools[i + 1].JobId, null, null, p.JobId, true));
            }
            result.Add(new CostPoolResult(p.JobId, wipOpen[i], direct[i], shared[i], wipOpen[i] + material[i] + transferIn, wipClose, total, lines[i],
                transferIn, transferOut, elems[i], rec[i]));
        }
        return result;
    }

    private static decimal Money0(decimal v) => decimal.Round(v, 0, MidpointRounding.AwayFromZero);

    /// <summary>Phân bổ tổng giá thành theo số lượng quy đổi (SL × hệ số); dòng cuối nhận phần lẻ.</summary>
    public static List<decimal> Allocate(decimal total, IReadOnlyList<(decimal Quantity, decimal Coefficient)> products)
    {
        if (products.Count == 0) throw new ErpException("Chưa nhập sản phẩm hoàn thành.");
        if (products.Any(p => p.Quantity <= 0 || p.Coefficient <= 0)) throw new ErpException("Số lượng và hệ số sản phẩm phải lớn hơn 0.");
        var units = products.Select(p => p.Quantity * p.Coefficient).ToList();
        var sum = units.Sum();
        var result = new List<decimal>();
        decimal used = 0;
        for (var i = 0; i < units.Count; i++)
        {
            var v = i == units.Count - 1 ? total - used : decimal.Round(total * units[i] / sum, 0, MidpointRounding.AwayFromZero);
            result.Add(v);
            used += v;
        }
        return result;
    }

    /// <summary>
    /// Chỉ tiêu chính tờ khai thuế GTGT khấu trừ (mẫu 01/GTGT).
    /// outputs: (thuế suất — null = không chịu thuế, doanh số chưa thuế, thuế); nhiều dòng cùng thuế suất được cộng dồn.
    /// <paramref name="extras"/> (244): thuế đầu vào không được khấu trừ, doanh thu không phải kê khai [32a], chỉ tiêu khai thêm.
    /// </summary>
    public static Dictionary<string, decimal> VatReturn(decimal carryIn, decimal purchaseNet, decimal purchaseVat,
        IEnumerable<(decimal? Rate, decimal Net, decimal Vat)> outputs, VatExtras? extras = null)
    {
        var x = extras ?? VatExtras.None;
        var list = outputs.ToList();
        (decimal Net, decimal Vat) Pick(Func<decimal?, bool> f) =>
            list.Where(k => f(k.Rate)).Aggregate((Net: 0m, Vat: 0m), (s, k) => (s.Net + k.Net, s.Vat + k.Vat));
        var free = Pick(r => r is null);
        var zero = Pick(r => r == 0);
        var five = Pick(r => r == 5);
        var ten = Pick(r => r is > 5);
        var r = new Dictionary<string, decimal>
        {
            ["22"] = carryIn,
            ["23"] = purchaseNet,
            ["24"] = purchaseVat,
            ["25"] = purchaseVat - x.NotDeductible + x.Of("25"),
            ["26"] = free.Net,
            ["29"] = zero.Net,
            ["30"] = five.Net,
            ["31"] = five.Vat,
            ["32"] = ten.Net,
            ["33"] = ten.Vat,
            ["32a"] = x.Undeclared,
            ["32b"] = x.Of("32b"),
            ["34a"] = x.Of("34a"),
            ["37"] = x.Of("37"),
            ["38"] = x.Of("38"),
            ["39a"] = x.Of("39a"),
        };
        r["27"] = r["29"] + r["30"] + r["32"] + r["32a"] - r["32b"];
        r["28"] = r["31"] + r["33"];
        r["34"] = r["26"] + r["27"] + r["34a"];
        r["35"] = r["28"];
        r["36"] = r["35"] - r["25"];
        // [37] giảm, [38] tăng số thuế còn được khấu trừ của các kỳ trước; [39a] thuế của dự án / đơn vị phụ thuộc chuyển sang.
        var net = r["36"] - r["22"] + r["37"] - r["38"] - r["39a"];
        r["40a"] = Math.Max(0, net);
        r["40b"] = Math.Min(x.Of("40b"), r["40a"]);
        r["40"] = r["40a"] - r["40b"];
        r["41"] = Math.Max(0, -net);
        r["42"] = Math.Min(x.Of("42"), r["41"]);
        r["43"] = r["41"] - r["42"];
        return r;
    }
}
