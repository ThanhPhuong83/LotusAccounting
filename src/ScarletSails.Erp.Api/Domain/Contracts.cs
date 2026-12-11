namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Chứng từ gắn hợp đồng. Hoá đơn / chứng từ mua bán: số ghi tăng (âm với hàng trả lại) trên TK công nợ / tiền đầu chứng từ, <paramref name="Remaining"/> =
/// số còn nợ theo tuổi nợ. Phiếu thu / chi, báo có / báo nợ (<paramref name="IsPayment"/>): số ghi giảm công nợ 131 / 331 của đối tượng,
/// <paramref name="Remaining"/> = phần chưa trừ vào hoá đơn nào (tiền ứng trước còn lại).
/// </summary>
public sealed record ContractDoc(long VoucherId, decimal Amount, decimal Remaining, bool IsPayment = false);

/// <summary>Tình hình thực hiện một hợp đồng tại một ngày.</summary>
public sealed record ContractProgress(decimal Ordered, decimal Invoiced, decimal Paid, decimal Outstanding, decimal RemainingValue,
    decimal? Percent, int? DaysLeft, string? Alert, decimal Advance = 0);

/// <summary>
/// Hợp đồng mua / bán: đã xuất (nhận) hoá đơn = số đã thực hiện trước khi dùng phần mềm + chứng từ đã ghi sổ (trả lại ghi âm);
/// còn phải thu (trả) = phần chưa thanh toán của các hoá đơn theo đối trừ công nợ (đích danh nếu có, còn lại theo hạn sớm nhất);
/// ứng trước = phần chưa trừ vào hoá đơn của phiếu thu / chi gắn hợp đồng; đã thu (chi) = đã xuất − còn phải thu + ứng trước. Cảnh báo: quá hạn, sắp hết hạn (≤ 30 ngày), vượt giá trị hợp đồng.
/// </summary>
public static class Contracts
{
    public const int ExpiringDays = 30;

    public static ContractProgress Progress(decimal value, decimal priorInvoiced, decimal priorPaid, string status, DateTime? endDate, DateTime asOf,
        decimal ordered, IEnumerable<ContractDoc> docs)
    {
        var all = docs.ToList();
        var list = all.Where(d => !d.IsPayment).ToList();
        var invoiced = priorInvoiced + list.Sum(d => d.Amount);
        var outstanding = Math.Max(0, priorInvoiced - priorPaid) + list.Where(d => d.Amount > 0).Sum(d => Math.Max(0, d.Remaining));
        var advance = all.Where(d => d.IsPayment).Sum(d => Math.Max(0, d.Remaining));
        var paid = invoiced - outstanding + advance;
        int? daysLeft = endDate is DateTime e ? (int)(e.Date - asOf.Date).TotalDays : null;
        string? alert = null;
        if (status == "active")
        {
            if (value > 0 && invoiced > value) alert = "over";
            else if (daysLeft < 0) alert = "expired";
            else if (daysLeft <= ExpiringDays) alert = "expiring";
        }
        return new(ordered, invoiced, paid, outstanding, value - invoiced, value > 0 ? decimal.Round(invoiced * 100 / value, 1) : null, daysLeft, alert, advance);
    }

    /// <summary>Loại hợp đồng mà một loại chứng từ mua bán gắn được (null = không gắn hợp đồng).</summary>
    public static string? KindOfVoucher(string voucherType) => voucherType switch
    {
        "HD" or "TL" => "sale",
        "MH" or "TM" or "CP" => "purchase",
        _ => null,
    };

    /// <summary>Phiếu thu / chi tiền mặt, giấy báo có / nợ gắn được hợp đồng bán hoặc mua của cùng đối tượng.</summary>
    public static readonly string[] PaymentTypes = ["PT", "PC", "BC", "BN"];

    /// <summary>Đơn đặt hàng (SO) → hợp đồng bán, đơn mua hàng (PO) → hợp đồng mua; báo giá không gắn hợp đồng.</summary>
    public static string? KindOfOrder(string orderKind) => orderKind switch { "SO" => "sale", "PO" => "purchase", _ => null };

    /// <summary>Số hợp đồng tự cấp: HDB / HDM + năm ký (2 số) + "-" + số thứ tự 3 chữ số.</summary>
    public static string NextCode(string kind, DateTime signDate, IEnumerable<string> existing)
    {
        var prefix = $"{(kind == "sale" ? "HDB" : "HDM")}{signDate:yy}-";
        var max = existing.Where(c => c.StartsWith(prefix, StringComparison.Ordinal))
            .Select(c => int.TryParse(c[prefix.Length..], out var n) ? n : 0).DefaultIfEmpty(0).Max();
        return prefix + (max + 1).ToString("D3");
    }
}
