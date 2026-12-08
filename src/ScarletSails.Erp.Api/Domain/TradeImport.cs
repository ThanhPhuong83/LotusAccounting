namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Nhập hoá đơn bán, hoá đơn mua, phiếu nhập kho, phiếu xuất kho từ Excel: mỗi dòng Excel là một dòng hàng; các dòng cùng loại + cùng số chứng từ gộp
/// thành một chứng từ nhiều dòng hàng, dòng để trống số là một chứng từ riêng (số tự cấp).
/// </summary>
public static class TradeImport
{
    public static readonly string[] Types = ["HD", "MH", "NK", "XK"];

    public sealed record Row(
        int RowNo, string Type, string? No, DateTime Date, string? PartnerCode, string? InvoiceSeries, string? InvoiceNo, DateTime? InvoiceDate,
        string? HeaderAccount, string ItemCode, string? WarehouseCode, decimal Quantity, decimal? UnitPrice, decimal? DiscountRate, decimal? VatRate,
        string? Description, string? JobCode, string? Account);

    public sealed record Group(string Type, string? No, List<Row> Rows)
    {
        public Row First => Rows[0];
        public string RowsLabel => Rows.Count == 1 ? $"{First.RowNo}" : $"{First.RowNo}–{Rows[^1].RowNo}";
    }

    public static string? TypeOf(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var t = ImportRules.Plain(raw).Replace("phieu ", "").Trim();
        if (Types.Contains(t.ToUpperInvariant())) return t.ToUpperInvariant();
        return t switch
        {
            "hoa don ban" or "hoa don ban hang" or "ban hang" or "ban" or "hd ban" => "HD",
            "hoa don mua" or "hoa don mua hang" or "mua hang" or "mua" or "hd mua" => "MH",
            "nhap kho" or "nhap" => "NK",
            "xuat kho" or "xuat" => "XK",
            _ => null,
        };
    }

    public static string TypeName(string type) => type switch
    {
        "HD" => "Hoá đơn bán hàng", "MH" => "Hoá đơn mua hàng", "NK" => "Phiếu nhập kho", _ => "Phiếu xuất kho",
    };

    /// <summary>Có đơn giá do người dùng ghi (bán, mua, nhập kho); phiếu xuất tính giá vốn tự động.</summary>
    public static bool NeedsPrice(string type) => type is "HD" or "MH" or "NK";

    public static List<Group> GroupRows(IEnumerable<Row> rows)
    {
        var result = new List<Group>();
        var byKey = new Dictionary<string, Group>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows)
        {
            var no = string.IsNullOrWhiteSpace(r.No) ? null : r.No.Trim();
            if (no is null) { result.Add(new Group(r.Type, null, [r])); continue; }
            var key = r.Type + "|" + no;
            if (byKey.TryGetValue(key, out var g)) g.Rows.Add(r);
            else { g = new Group(r.Type, no, [r]); byKey[key] = g; result.Add(g); }
        }
        return result;
    }

    /// <summary>Các dòng cùng chứng từ phải cùng ngày, đối tượng, TK công nợ / thanh toán, ký hiệu / số / ngày hoá đơn; bán, mua cần đơn giá.</summary>
    public static string? HeaderProblem(Group g)
    {
        var f = g.First;
        static bool Same(string? a, string? b) => string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)
            || string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        foreach (var r in g.Rows.Skip(1))
        {
            if (r.Date != f.Date) return $"Các dòng cùng số chứng từ {g.No} phải cùng ngày chứng từ (dòng {r.RowNo} khác dòng {f.RowNo}).";
            if (!Same(r.PartnerCode, f.PartnerCode)) return $"Các dòng cùng số chứng từ {g.No} phải cùng một đối tượng (dòng {r.RowNo}).";
            if (!Same(r.HeaderAccount, f.HeaderAccount)) return $"Các dòng cùng số chứng từ {g.No} phải cùng TK công nợ / thanh toán (dòng {r.RowNo}).";
            if (!Same(r.InvoiceNo, f.InvoiceNo) || !Same(r.InvoiceSeries, f.InvoiceSeries) || (r.InvoiceDate is not null && f.InvoiceDate is not null && r.InvoiceDate != f.InvoiceDate))
                return $"Các dòng cùng số chứng từ {g.No} phải cùng ký hiệu, số, ngày hoá đơn (dòng {r.RowNo}).";
        }
        if (g.Type is "HD" or "MH" && string.IsNullOrWhiteSpace(g.Rows.Select(r => r.PartnerCode).FirstOrDefault(p => !string.IsNullOrWhiteSpace(p)))
            && (string.IsNullOrWhiteSpace(f.HeaderAccount) || !f.HeaderAccount.Trim().StartsWith("11", StringComparison.Ordinal)))
            return $"Dòng {f.RowNo}: {TypeName(g.Type).ToLowerInvariant()} cần mã đối tượng (hoặc ghi TK thanh toán tiền mặt / ngân hàng 111x, 112x).";
        if (NeedsPrice(g.Type) && g.Rows.FirstOrDefault(r => r.UnitPrice is null) is { } np)
            return $"Dòng {np.RowNo}: {TypeName(g.Type).ToLowerInvariant()} cần đơn giá.";
        return null;
    }
}
