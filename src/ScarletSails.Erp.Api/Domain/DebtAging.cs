namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một khoản làm tăng công nợ (hoá đơn đầu kỳ, chứng từ ghi tăng, số dư đầu kỳ chưa chi tiết).</summary>
public sealed record DebtDoc(string Kind, long? VoucherId, string? VoucherType, string DocNo, string? InvoiceNo, DateTime DocDate, DateTime DueDate,
    decimal Amount);

/// <summary>Khoản còn nợ sau khi trừ số đã thanh toán.</summary>
public sealed record DebtOpenDoc(string Kind, long? VoucherId, string? VoucherType, string DocNo, string? InvoiceNo, DateTime DocDate, DateTime DueDate,
    decimal Amount, decimal Paid, decimal Remaining, int DaysOverdue);

/// <summary>
/// Tuổi nợ: số giảm công nợ (thu / trả tiền, bù trừ, hàng trả lại…) trừ dần vào khoản tăng có hạn sớm nhất trước
/// (cùng hạn thì ngày chứng từ sớm hơn trước) — cách đối trừ mặc định khi chứng từ thanh toán không chỉ đích danh hoá đơn.
/// </summary>
public static class DebtAging
{
    /// <summary>Mốc ngày quá hạn của các cột: trong hạn, 1–30, 31–60, 61–90, 91–180, trên 180.</summary>
    public static readonly int[] Buckets = [30, 60, 90, 180];

    public static (List<DebtOpenDoc> Open, decimal Advance) Allocate(IEnumerable<DebtDoc> docs, decimal decrease, DateTime asOf)
    {
        var left = Math.Max(decrease, 0);
        var open = new List<DebtOpenDoc>();
        foreach (var d in docs.Where(d => d.Amount > 0)
                     .OrderBy(d => d.DueDate).ThenBy(d => d.DocDate).ThenBy(d => d.VoucherId ?? 0).ThenBy(d => d.DocNo, StringComparer.Ordinal))
        {
            var paid = Math.Min(left, d.Amount);
            left -= paid;
            var remaining = d.Amount - paid;
            if (remaining <= 0) continue;
            open.Add(new(d.Kind, d.VoucherId, d.VoucherType, d.DocNo, d.InvoiceNo, d.DocDate, d.DueDate, d.Amount, paid, remaining,
                Math.Max(0, (asOf.Date - d.DueDate.Date).Days)));
        }
        return (open, left);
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
}
