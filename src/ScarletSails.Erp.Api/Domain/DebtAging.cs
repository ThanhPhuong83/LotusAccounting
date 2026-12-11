namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Một khoản làm tăng công nợ (hoá đơn đầu kỳ, chứng từ ghi tăng, số dư đầu kỳ chưa chi tiết).
/// <paramref name="Settled"/>: số đã đối trừ đích danh với chứng từ thanh toán (debt_settlements).
/// </summary>
public sealed record DebtDoc(string Kind, long? VoucherId, string? VoucherType, string DocNo, string? InvoiceNo, DateTime DocDate, DateTime DueDate,
    decimal Amount, decimal Settled = 0, int? OpeningId = null);

/// <summary>Khoản công nợ sau khi trừ số đã thanh toán: đích danh (<see cref="Settled"/>) + tự trừ theo hạn (<see cref="AutoPaid"/>).</summary>
public sealed record DebtOpenDoc(string Kind, long? VoucherId, string? VoucherType, string DocNo, string? InvoiceNo, DateTime DocDate, DateTime DueDate,
    decimal Amount, decimal Paid, decimal Remaining, int DaysOverdue, decimal Settled = 0, decimal AutoPaid = 0, int? OpeningId = null);

/// <summary>Chứng từ ghi giảm công nợ (trả tiền, hàng trả lại…) còn dư sau đối trừ đích danh. <paramref name="DueDate"/>: hạn ghi trên chứng từ.</summary>
public sealed record DebtPayment(long VoucherId, string VoucherType, string DocNo, DateTime DocDate, DateTime? DueDate, decimal Left);

/// <summary>
/// Một phần số trả trước / nhận trước (dư ngược chiều chưa trừ vào hoá đơn) gắn với chứng từ ghi giảm sinh ra nó ("voucher"), hoặc số dư đầu kỳ
/// ("opening-rest"). <paramref name="DueDate"/>: hạn giao hàng / xuất hoá đơn; <paramref name="DueSet"/> = hạn ghi riêng trên chứng từ.
/// </summary>
public sealed record DebtPrepaid(string Kind, long? VoucherId, string? VoucherType, string DocNo, DateTime DocDate, DateTime DueDate, bool DueSet,
    decimal Amount, int DaysOverdue);

/// <summary>
/// Tuổi nợ: số giảm công nợ đã đối trừ đích danh thì trừ đúng hoá đơn đó; phần chưa đối trừ (thu / trả tiền, bù trừ, hàng trả lại…)
/// trừ dần vào khoản có hạn sớm nhất trước (cùng hạn thì ngày chứng từ sớm hơn trước).
/// </summary>
public static class DebtAging
{
    /// <summary>Mốc ngày quá hạn của các cột: trong hạn, 1–30, 31–60, 61–90, 91–180, trên 180.</summary>
    public static readonly int[] Buckets = [30, 60, 90, 180];

    /// <summary>Mọi khoản (kể cả đã trả hết). <paramref name="freeDecrease"/> = số giảm chưa đối trừ đích danh.</summary>
    public static (List<DebtOpenDoc> All, decimal Advance) AllocateAll(IEnumerable<DebtDoc> docs, decimal freeDecrease, DateTime asOf)
    {
        var left = Math.Max(freeDecrease, 0);
        var all = new List<DebtOpenDoc>();
        foreach (var d in docs.Where(d => d.Amount > 0)
                     .OrderBy(d => d.DueDate).ThenBy(d => d.DocDate).ThenBy(d => d.VoucherId ?? 0).ThenBy(d => d.DocNo, StringComparer.Ordinal))
        {
            var settled = Math.Clamp(d.Settled, 0, d.Amount);
            var auto = Math.Min(left, d.Amount - settled);
            left -= auto;
            var remaining = d.Amount - settled - auto;
            all.Add(new(d.Kind, d.VoucherId, d.VoucherType, d.DocNo, d.InvoiceNo, d.DocDate, d.DueDate, d.Amount, settled + auto, remaining,
                remaining > 0 ? Math.Max(0, (asOf.Date - d.DueDate.Date).Days) : 0, settled, auto, d.OpeningId));
        }
        return (all, left);
    }

    /// <summary>
    /// Chi tiết số trả trước / nhận trước <paramref name="advance"/>: tiền trả sau cùng là phần chưa trừ vào hoá đơn (tiền trả trước đó đã trừ
    /// các hoá đơn cũ), nên gán cho chứng từ ghi giảm mới nhất trước, mỗi chứng từ không quá phần còn dư; thiếu thì phần còn lại là số dư đầu kỳ
    /// (ngày <paramref name="openingDate"/>). Hạn = hạn ghi trên chứng từ, trống thì ngày chứng từ + <paramref name="termDays"/>. Xếp theo hạn.
    /// </summary>
    public static List<DebtPrepaid> Prepaid(IEnumerable<DebtPayment> payments, decimal advance, DateTime openingDate, int termDays, DateTime asOf)
    {
        var left = Math.Max(advance, 0);
        var list = new List<DebtPrepaid>();
        int Late(DateTime due) => Math.Max(0, (asOf.Date - due.Date).Days);
        foreach (var p in payments.Where(p => p.Left > 0).OrderByDescending(p => p.DocDate).ThenByDescending(p => p.VoucherId))
        {
            if (left <= 0) break;
            var a = Math.Min(left, p.Left);
            left -= a;
            var due = DueOf(p.DocDate, p.DueDate, termDays);
            list.Add(new("voucher", p.VoucherId, p.VoucherType, p.DocNo, p.DocDate.Date, due, p.DueDate is not null, a, Late(due)));
        }
        if (left > 0)
        {
            var due = DueOf(openingDate, null, termDays);
            list.Add(new("opening-rest", null, null, "Số dư đầu kỳ chưa chi tiết", openingDate.Date, due, false, left, Late(due)));
        }
        return list.OrderBy(d => d.DueDate).ThenBy(d => d.DocDate).ThenBy(d => d.VoucherId ?? 0).ToList();
    }

    /// <summary>Chỉ các khoản còn nợ.</summary>
    public static (List<DebtOpenDoc> Open, decimal Advance) Allocate(IEnumerable<DebtDoc> docs, decimal decrease, DateTime asOf)
    {
        var (all, advance) = AllocateAll(docs, decrease, asOf);
        return (all.Where(d => d.Remaining > 0).ToList(), advance);
    }

    /// <summary>Cột tuổi nợ: 0 = trong hạn, 1..5 = 1–30, 31–60, 61–90, 91–180, trên 180 ngày quá hạn.</summary>
    public static int Bucket(int daysOverdue)
    {
        if (daysOverdue <= 0) return 0;
        for (var i = 0; i < Buckets.Length; i++)
            if (daysOverdue <= Buckets[i]) return i + 1;
        return Buckets.Length + 1;
    }

    /// <summary>TK công nợ tăng bên Có (phải trả 33x, nhận trước…) hay bên Nợ (phải thu 13x, tạm ứng 141…).</summary>
    public static bool IncreasesOnCredit(string account) => account.StartsWith('3');

    /// <summary>Hạn thanh toán: hạn ghi trên chứng từ, không có thì ngày chứng từ + số ngày được nợ của đối tượng.</summary>
    public static DateTime DueOf(DateTime docDate, DateTime? due, int? termDays)
        => (due ?? docDate.AddDays(Math.Max(termDays ?? 0, 0))).Date;

    /// <summary>
    /// Gợi ý đối trừ tự động: tiền còn chưa đối trừ của từng chứng từ thanh toán (theo ngày) trả cho hoá đơn còn lại hạn sớm nhất trước.
    /// Trả về (chỉ số thanh toán, chỉ số hoá đơn, số tiền).
    /// </summary>
    /// <summary>
    /// Đối trừ tự động ưu tiên cùng hợp đồng: lượt 1 — chứng từ thanh toán gắn hợp đồng trả các hoá đơn cùng hợp đồng (theo thứ tự hạn); lượt 2 — phần còn lại
    /// như <see cref="Suggest(IReadOnlyList{decimal}, IReadOnlyList{decimal})"/>. Nhóm null = không gắn hợp đồng.
    /// </summary>
    public static List<(int Payment, int Invoice, decimal Amount)> Suggest(IReadOnlyList<decimal> paymentsAvailable, IReadOnlyList<decimal> invoicesRemaining,
        IReadOnlyList<int?> paymentGroups, IReadOnlyList<int?> invoiceGroups)
    {
        var pay = paymentsAvailable.ToArray();
        var inv = invoicesRemaining.ToArray();
        var result = new List<(int Payment, int Invoice, decimal Amount)>();
        for (var i = 0; i < pay.Length; i++)
        {
            if (paymentGroups[i] is not int g) continue;
            for (var j = 0; j < inv.Length && pay[i] > 0; j++)
            {
                if (invoiceGroups[j] != g || inv[j] <= 0) continue;
                var a = Math.Min(pay[i], inv[j]);
                result.Add((i, j, a));
                pay[i] -= a;
                inv[j] -= a;
            }
        }
        result.AddRange(Suggest(pay, inv));
        return result.GroupBy(x => (x.Payment, x.Invoice)).Select(g => (g.Key.Payment, g.Key.Invoice, g.Sum(x => x.Amount))).ToList();
    }

    public static List<(int Payment, int Invoice, decimal Amount)> Suggest(IReadOnlyList<decimal> paymentsAvailable, IReadOnlyList<decimal> invoicesRemaining)
    {
        var inv = invoicesRemaining.ToArray();
        var result = new List<(int, int, decimal)>();
        var j = 0;
        for (var i = 0; i < paymentsAvailable.Count; i++)
        {
            var left = paymentsAvailable[i];
            while (left > 0 && j < inv.Length)
            {
                if (inv[j] <= 0) { j++; continue; }
                var a = Math.Min(left, inv[j]);
                result.Add((i, j, a));
                left -= a;
                inv[j] -= a;
                if (inv[j] <= 0) j++;
            }
        }
        return result;
    }
}
