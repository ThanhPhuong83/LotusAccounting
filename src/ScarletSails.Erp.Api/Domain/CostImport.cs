using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Nhập chứng từ chi phí mua hàng (CP — vận chuyển, bốc xếp, bảo hiểm… có hoá đơn riêng, về sau hoá đơn mua) từ Excel: mỗi dòng Excel là một khoản
/// chi phí (số tiền chưa thuế + thuế suất) kèm chứng từ nhập được cộng chi phí (số hoá đơn mua / phiếu nhập kho đã ghi sổ, nhiều số cách nhau dấu phẩy;
/// ghi Mã hàng thì chỉ cộng vào dòng mặt hàng đó). Các dòng cùng số chứng từ gộp thành một chứng từ chi phí: các khoản cộng lại, phân bổ chung cho mọi dòng
/// nhập đã ghi (theo giá trị hoặc số lượng). Dòng để trống số là một chứng từ riêng (số tự cấp).
/// </summary>
public static class CostImport
{
    /// <param name="SourceNos">Số chứng từ / số hoá đơn của hoá đơn mua hoặc phiếu nhập kho được cộng chi phí (một hoặc nhiều, cách nhau , ; hoặc xuống dòng).</param>
    /// <param name="ItemCode">Chỉ cộng vào dòng của mặt hàng này trên các chứng từ nhập (trống = mọi dòng hàng tồn kho).</param>
    /// <param name="Method">"value" | "quantity" | null (theo giá trị).</param>
    public sealed record Row(
        int RowNo, string? No, DateTime Date, string? PartnerCode, string? InvoiceSeries, string? InvoiceNo, DateTime? InvoiceDate, string? HeaderAccount,
        string SourceNos, string? ItemCode, string? Description, decimal Amount, decimal? VatRate, string? Method, string? Currency = null, decimal? Rate = null);

    public sealed record Group(string? No, List<Row> Rows)
    {
        public Row First => Rows[0];
        public string RowsLabel => Rows.Count == 1 ? $"{First.RowNo}" : $"{First.RowNo}–{Rows[^1].RowNo}";
        public string? Method => Rows.Select(r => r.Method).FirstOrDefault(m => m is not null);
        public string? Partner => Rows.Select(r => r.PartnerCode).FirstOrDefault(p => !string.IsNullOrWhiteSpace(p))?.Trim();
        public string? InvoiceNo => Rows.Select(r => r.InvoiceNo).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim();
        public string? InvoiceSeries => Rows.Select(r => r.InvoiceSeries).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim();
        public DateTime? InvoiceDate => Rows.Select(r => r.InvoiceDate).FirstOrDefault(x => x is not null);
        public string? HeaderAccount => Rows.Select(r => r.HeaderAccount).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim();
        /// <summary>Loại tiền của chứng từ (trống = VND) — chi phí ngoại tệ: số tiền theo nguyên tệ (081).</summary>
        public string Currency => Rows.Select(r => r.Currency).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim().ToUpperInvariant() ?? "VND";
        public decimal? Rate => Rows.Select(r => r.Rate).FirstOrDefault(x => x is not null);
    }

    /// <summary>Cách phân bổ ghi trong Excel → "value" / "quantity"; trống → null (theo giá trị); chữ lạ → lỗi.</summary>
    public static string? MethodOf(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return ImportRules.Plain(raw).Replace("theo ", "").Trim() switch
        {
            "gia tri" or "gt" or "value" or "tien" or "gia tri nhap" or "thanh tien" => "value",
            "so luong" or "sl" or "quantity" or "luong" => "quantity",
            _ => throw new ErpException($"cách phân bổ \"{raw.Trim()}\" không hợp lệ (ghi \"giá trị\" hoặc \"số lượng\")."),
        };
    }

    /// <summary>Tách danh sách số chứng từ nhập (, ; xuống dòng), bỏ trống và trùng (không phân biệt hoa thường), giữ thứ tự.</summary>
    public static List<string> SplitSources(string? raw)
        => (raw ?? "").Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public static List<Group> GroupRows(IEnumerable<Row> rows)
    {
        var result = new List<Group>();
        var byNo = new Dictionary<string, Group>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows)
        {
            var no = string.IsNullOrWhiteSpace(r.No) ? null : r.No.Trim();
            if (no is null) { result.Add(new Group(null, [r])); continue; }
            if (byNo.TryGetValue(no, out var g)) g.Rows.Add(r);
            else { g = new Group(no, [r]); byNo[no] = g; result.Add(g); }
        }
        return result;
    }

    /// <summary>
    /// Các dòng cùng chứng từ phải cùng ngày, nhà cung cấp, TK công nợ / thanh toán, hoá đơn chi phí, cách phân bổ; cần nhà cung cấp trừ khi trả tiền ngay
    /// (111x / 112x); tối đa 50 khoản chi phí một chứng từ.
    /// </summary>
    public static string? HeaderProblem(Group g)
    {
        var f = g.First;
        static bool Same(string? a, string? b) => string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)
            || string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        foreach (var r in g.Rows.Skip(1))
        {
            if (r.Date != f.Date) return $"Các dòng cùng số chứng từ {g.No} phải cùng ngày chứng từ (dòng {r.RowNo} khác dòng {f.RowNo}).";
            if (!Same(r.PartnerCode, g.Partner)) return $"Các dòng cùng số chứng từ {g.No} phải cùng một nhà cung cấp (dòng {r.RowNo}).";
            if (!Same(r.HeaderAccount, g.HeaderAccount)) return $"Các dòng cùng số chứng từ {g.No} phải cùng TK công nợ / thanh toán (dòng {r.RowNo}).";
            if (!Same(r.InvoiceNo, g.InvoiceNo) || !Same(r.InvoiceSeries, g.InvoiceSeries)
                || (r.InvoiceDate is not null && g.InvoiceDate is not null && r.InvoiceDate != g.InvoiceDate))
                return $"Các dòng cùng số chứng từ {g.No} phải cùng ký hiệu, số, ngày hoá đơn chi phí (dòng {r.RowNo}).";
            if (r.Method is not null && g.Method is not null && r.Method != g.Method)
                return $"Các dòng cùng số chứng từ {g.No} phải cùng cách phân bổ (dòng {r.RowNo}).";
            if ((string.IsNullOrWhiteSpace(r.Currency) ? "VND" : r.Currency.Trim().ToUpperInvariant()) != g.Currency)
                return $"Các dòng cùng số chứng từ {g.No} phải cùng loại tiền (dòng {r.RowNo}).";
            if (r.Rate is not null && g.Rate is not null && r.Rate != g.Rate) return $"Các dòng cùng số chứng từ {g.No} phải cùng tỷ giá (dòng {r.RowNo}).";
        }
        if (g.Rate is decimal rate && (rate <= 0 || g.Currency == "VND" && rate != 1))
            return $"Dòng {f.RowNo}: tỷ giá {(rate <= 0 ? "phải lớn hơn 0" : "chỉ ghi khi loại tiền khác VND")}.";
        if (g.Rows.Count > 50) return $"Chứng từ {g.No}: tối đa 50 khoản chi phí (đang có {g.Rows.Count} dòng).";
        var payNow = g.HeaderAccount is { } h && h.StartsWith("11", StringComparison.Ordinal);
        if (g.Partner is null && !payNow)
            return $"Dòng {f.RowNo}: chi phí mua hàng cần mã nhà cung cấp (hoặc ghi TK thanh toán tiền mặt / ngân hàng 111x, 112x).";
        return null;
    }
}
