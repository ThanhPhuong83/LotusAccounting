using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một tháng trong lịch phân bổ doanh thu chưa thực hiện: số theo lịch và luỹ kế.</summary>
public sealed record DeferredPeriod(int Year, int Month, decimal Amount, decimal Cumulative);

/// <summary>Doanh thu chưa thực hiện (TK 3387) phân bổ đều theo tháng (143).</summary>
public static class DeferredRevenueRules
{
    /// <summary>Số tháng từ tháng bắt đầu đến tháng (y, m), tính cả hai đầu (tháng bắt đầu = 1; trước đó ≤ 0).</summary>
    public static int Elapsed(DateTime start, int y, int m) => (y - start.Year) * 12 + (m - start.Month) + 1;

    /// <summary>Luỹ kế theo lịch đến hết tháng thứ k: tổng × k / số tháng (làm tròn đồng), tháng cuối = tổng.</summary>
    public static decimal Cumulative(decimal amount, int months, int k)
        => k <= 0 ? 0 : k >= months ? amount : decimal.Round(amount * k / months, 0, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Số phân bổ tháng (y, m): luỹ kế theo lịch đến tháng đó − đã phân bổ (trước khi dùng phần mềm + các tháng trước trên sổ) — tháng bị bỏ sót được bù;
    /// không vượt phần còn lại, không âm.
    /// </summary>
    public static decimal Due(decimal amount, int months, DateTime start, decimal allocatedBefore, decimal allocatedInBooks, int y, int m)
    {
        var done = allocatedBefore + allocatedInBooks;
        var due = Cumulative(amount, months, Elapsed(start, y, m)) - done;
        return Math.Max(0, Math.Min(due, amount - done));
    }

    /// <summary>Lịch phân bổ dự kiến từng tháng (không tính số đã phân bổ trước khi dùng phần mềm).</summary>
    public static List<DeferredPeriod> Schedule(decimal amount, int months, DateTime start)
    {
        var list = new List<DeferredPeriod>(months);
        decimal prev = 0;
        for (var k = 1; k <= months; k++)
        {
            var d = start.AddMonths(k - 1);
            var cum = Cumulative(amount, months, k);
            list.Add(new DeferredPeriod(d.Year, d.Month, cum - prev, cum));
            prev = cum;
        }
        return list;
    }

    public static void Validate(string? code, string? name, decimal amount, int months, decimal allocatedBefore, string? deferredAccount, string? revenueAccount)
    {
        if (string.IsNullOrWhiteSpace(code)) throw new ErpException("Chưa nhập mã khoản doanh thu chưa thực hiện.");
        if (string.IsNullOrWhiteSpace(name)) throw new ErpException("Chưa nhập tên / nội dung.");
        if (amount <= 0) throw new ErpException("Số tiền phải lớn hơn 0.");
        if (decimal.Round(amount, 0) != amount) throw new ErpException("Số tiền theo VND, không có số lẻ.");
        if (months is < 1 or > 600) throw new ErpException("Số tháng phân bổ từ 1 đến 600.");
        if (allocatedBefore < 0 || allocatedBefore > amount) throw new ErpException("Số đã phân bổ trước không được âm hoặc lớn hơn số tiền.");
        if (string.IsNullOrWhiteSpace(deferredAccount) || !deferredAccount.Trim().StartsWith("3387"))
            throw new ErpException("TK doanh thu chưa thực hiện phải là 3387 (hoặc TK con).");
        if (string.IsNullOrWhiteSpace(revenueAccount) || !(revenueAccount.Trim().StartsWith('5') || revenueAccount.Trim().StartsWith('7')))
            throw new ErpException("TK doanh thu phải là TK loại 5 (511, 515…) hoặc 711.");
    }
}
