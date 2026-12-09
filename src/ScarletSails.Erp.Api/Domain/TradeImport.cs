namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Nhập hoá đơn bán, hoá đơn mua, hàng bán trả lại, trả lại hàng mua, phiếu nhập / xuất / chuyển kho từ Excel: mỗi dòng Excel là một dòng hàng; các dòng cùng
/// loại + cùng số chứng từ gộp thành một chứng từ nhiều dòng hàng, dòng để trống số là một chứng từ riêng (số tự cấp).
/// </summary>
public static class TradeImport
{
    public static readonly string[] Types = ["HD", "MH", "TL", "TM", "NK", "XK", "CK"];

    /// <param name="SourceNo">Hàng trả lại: số chứng từ / số hoá đơn gốc (hoá đơn bán với TL, hoá đơn mua với TM).</param>
    /// <param name="LotNo">Hàng tính giá đích danh: lô xuất / chuyển (số chứng từ nhập hoặc số lô tồn đầu kỳ); trống = nhập trước xuất trước.</param>
    public sealed record Row(
        int RowNo, string Type, string? No, DateTime Date, string? PartnerCode, string? InvoiceSeries, string? InvoiceNo, DateTime? InvoiceDate,
        string? HeaderAccount, string ItemCode, string? WarehouseCode, decimal Quantity, decimal? UnitPrice, decimal? DiscountRate, decimal? VatRate,
        string? Description, string? JobCode, string? Account, string? Currency = null, decimal? Rate = null, string? ToWarehouseCode = null,
        string? SourceNo = null, string? LotNo = null);

    public sealed record Group(string Type, string? No, List<Row> Rows)
    {
        public Row First => Rows[0];
        public string RowsLabel => Rows.Count == 1 ? $"{First.RowNo}" : $"{First.RowNo}–{Rows[^1].RowNo}";
        public string? Currency => Rows.Select(r => r.Currency).FirstOrDefault(c => !string.IsNullOrWhiteSpace(c))?.Trim().ToUpperInvariant();
        public decimal? Rate => Rows.Select(r => r.Rate).FirstOrDefault(r => r is not null);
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
            "hang ban bi tra lai" or "hang ban tra lai" or "ban tra lai" or "tra lai hang ban" or "khach tra lai" or "khach tra hang" => "TL",
            "tra lai hang mua" or "tra hang mua" or "tra lai nha cung cap" or "tra hang nha cung cap" or "tra lai ncc" or "tra hang ncc" => "TM",
            "nhap kho" or "nhap" => "NK",
            "xuat kho" or "xuat" => "XK",
            "chuyen kho" or "dieu chuyen" or "dieu chuyen kho" => "CK",
            _ => null,
        };
    }

    public static string TypeName(string type) => TradeTypes.Get(type).Name;

    /// <summary>Có đơn giá do người dùng ghi (bán, mua, hàng trả lại, nhập kho); xuất / chuyển kho tính giá vốn tự động.</summary>
    public static bool NeedsPrice(string type) => type is "HD" or "MH" or "TL" or "TM" or "NK";

    /// <summary>Hàng trả lại theo chứng từ gốc: TL theo hoá đơn bán, TM theo hoá đơn mua.</summary>
    public static bool IsReturn(string type) => type is "TL" or "TM";

    /// <summary>Có công nợ với khách / nhà cung cấp, có thuế GTGT: lập được bằng ngoại tệ, có hoá đơn.</summary>
    public static bool IsInvoice(string type) => type is "HD" or "MH" or "TL" or "TM";

    /// <summary>Đưa hàng ra khỏi kho (hàng đích danh cần lô): bán, xuất kho, trả lại hàng mua, chuyển kho.</summary>
    public static bool TakesLot(string type) => type is "HD" or "XK" or "TM" or "CK";

    /// <summary>Loại chứng từ gốc của hàng trả lại.</summary>
    public static string SourceType(string type) => type == "TL" ? "HD" : "MH";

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

    /// <summary>
    /// Các dòng cùng chứng từ phải cùng ngày, đối tượng, TK công nợ / thanh toán, ký hiệu / số / ngày hoá đơn, loại tiền, tỷ giá. Bán, mua cần đơn giá
    /// (hàng trả lại ghi chứng từ gốc thì lấy giá gốc); chuyển kho cần kho nhận; ngoại tệ chỉ ở chứng từ có công nợ.
    /// </summary>
    public static string? HeaderProblem(Group g)
    {
        var f = g.First;
        var name = TypeName(g.Type).ToLowerInvariant();
        static bool Same(string? a, string? b) => string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)
            || string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        foreach (var r in g.Rows.Skip(1))
        {
            if (r.Date != f.Date) return $"Các dòng cùng số chứng từ {g.No} phải cùng ngày chứng từ (dòng {r.RowNo} khác dòng {f.RowNo}).";
            if (!Same(r.PartnerCode, f.PartnerCode)) return $"Các dòng cùng số chứng từ {g.No} phải cùng một đối tượng (dòng {r.RowNo}).";
            if (!Same(r.HeaderAccount, f.HeaderAccount)) return $"Các dòng cùng số chứng từ {g.No} phải cùng TK công nợ / thanh toán (dòng {r.RowNo}).";
            if (!Same(r.InvoiceNo, f.InvoiceNo) || !Same(r.InvoiceSeries, f.InvoiceSeries) || (r.InvoiceDate is not null && f.InvoiceDate is not null && r.InvoiceDate != f.InvoiceDate))
                return $"Các dòng cùng số chứng từ {g.No} phải cùng ký hiệu, số, ngày hoá đơn (dòng {r.RowNo}).";
            if (!Same(r.Currency, g.Currency)) return $"Các dòng cùng số chứng từ {g.No} phải cùng loại tiền (dòng {r.RowNo}).";
            if (r.Rate is not null && g.Rate is not null && r.Rate != g.Rate) return $"Các dòng cùng số chứng từ {g.No} phải cùng tỷ giá (dòng {r.RowNo}).";
        }
        var foreign = g.Currency is { } cur && cur != "VND";
        if (foreign && !IsInvoice(g.Type)) return $"Dòng {f.RowNo}: {name} chỉ lập bằng VND (ngoại tệ dùng cho hoá đơn bán, mua và hàng trả lại).";
        if (g.Rate is decimal rate && (rate <= 0 || (!foreign && rate != 1)))
            return $"Dòng {f.RowNo}: tỷ giá {(rate <= 0 ? "phải lớn hơn 0" : "chỉ ghi khi loại tiền khác VND")}.";

        if (!IsReturn(g.Type) && g.Rows.FirstOrDefault(r => !string.IsNullOrWhiteSpace(r.SourceNo)) is { } src)
            return $"Dòng {src.RowNo}: cột Chứng từ gốc chỉ dùng cho hàng bán trả lại (TL) và trả lại hàng mua (TM).";
        if (!TakesLot(g.Type) && g.Rows.FirstOrDefault(r => !string.IsNullOrWhiteSpace(r.LotNo)) is { } lot)
            return $"Dòng {lot.RowNo}: cột Lô xuất chỉ dùng khi bán, xuất kho, trả lại hàng mua, chuyển kho.";
        if (g.Type != "CK" && g.Rows.FirstOrDefault(r => !string.IsNullOrWhiteSpace(r.ToWarehouseCode)) is { } to)
            return $"Dòng {to.RowNo}: cột Mã kho nhận chỉ dùng cho phiếu chuyển kho.";
        if (g.Type == "CK")
        {
            if (g.Rows.FirstOrDefault(r => string.IsNullOrWhiteSpace(r.ToWarehouseCode)) is { } noTo)
                return $"Dòng {noTo.RowNo}: phiếu chuyển kho cần Mã kho nhận.";
            if (g.Rows.FirstOrDefault(r => !string.IsNullOrWhiteSpace(r.PartnerCode) || r.UnitPrice is not null) is { } ckExtra)
                return $"Dòng {ckExtra.RowNo}: phiếu chuyển kho không ghi đối tượng, đơn giá (giá chuyển là giá vốn tự tính).";
        }

        var hasPartner = g.Rows.Any(r => !string.IsNullOrWhiteSpace(r.PartnerCode));
        var payNow = !string.IsNullOrWhiteSpace(f.HeaderAccount) && f.HeaderAccount.Trim().StartsWith("11", StringComparison.Ordinal);
        var fromSource = IsReturn(g.Type) && g.Rows.All(r => !string.IsNullOrWhiteSpace(r.SourceNo));
        if (IsInvoice(g.Type) && !hasPartner && !payNow && !fromSource)
            return $"Dòng {f.RowNo}: {name} cần mã đối tượng (hoặc ghi TK thanh toán tiền mặt / ngân hàng 111x, 112x"
                   + (IsReturn(g.Type) ? ", hoặc chứng từ gốc" : "") + ").";
        if (NeedsPrice(g.Type) && g.Rows.FirstOrDefault(r => r.UnitPrice is null && !(IsReturn(g.Type) && !string.IsNullOrWhiteSpace(r.SourceNo))) is { } np)
            return $"Dòng {np.RowNo}: {name} cần đơn giá" + (IsReturn(g.Type) ? " (hoặc ghi chứng từ gốc để lấy đơn giá gốc)." : ".");
        return null;
    }
}
