using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Nhập hoá đơn bán, hoá đơn mua, hàng bán trả lại, trả lại hàng mua, phiếu nhập / xuất / chuyển kho từ Excel: mỗi dòng Excel là một dòng hàng; các dòng cùng
/// loại + cùng số chứng từ gộp thành một chứng từ nhiều dòng hàng, dòng để trống số là một chứng từ riêng (số tự cấp).
/// Hoá đơn mua: dòng ghi "Chi phí mua" (không mã hàng) là chi phí mua của hoá đơn cùng số (TK Có riêng, VND) — phân bổ vào giá kho như lập tay.
/// </summary>
public static class TradeImport
{
    public static readonly string[] Types = ["HD", "MH", "TL", "TM", "NK", "XK", "CK"];

    /// <param name="SourceNo">Hàng trả lại: số chứng từ / số hoá đơn gốc (hoá đơn bán với TL, hoá đơn mua với TM).</param>
    /// <param name="LotNo">Hàng tính giá đích danh: lô xuất / chuyển (số chứng từ nhập hoặc số lô tồn đầu kỳ); trống = nhập trước xuất trước.</param>
    /// <param name="CostAmount">Dòng chi phí mua (VND) của hoá đơn mua — khi có thì dòng không có mã hàng / số lượng (ItemCode = "").</param>
    /// <param name="CostMethod">Cách phân bổ chi phí mua: "value" / "quantity" (ghi ở dòng nào của chứng từ cũng được).</param>
    public sealed record Row(
        int RowNo, string Type, string? No, DateTime Date, string? PartnerCode, string? InvoiceSeries, string? InvoiceNo, DateTime? InvoiceDate,
        string? HeaderAccount, string ItemCode, string? WarehouseCode, decimal Quantity, decimal? UnitPrice, decimal? DiscountRate, decimal? VatRate,
        string? Description, string? JobCode, string? Account, string? Currency = null, decimal? Rate = null, string? ToWarehouseCode = null,
        string? SourceNo = null, string? LotNo = null, decimal? CostAmount = null, string? CostAccount = null, string? CostPartnerCode = null,
        string? CostMethod = null, DateTime? ExpiryDate = null, bool CostInCurrency = false, string? StatCode = null, string? BinCode = null, string? ToBinCode = null,
        string? Serials = null)
    {
        public bool IsCost => CostAmount is not null;
    }

    public sealed record Group(string Type, string? No, List<Row> Rows)
    {
        /// <summary>Chứng từ lấy từ danh sách Chờ mã hàng (251).</summary>
        public long? ParkedId { get; init; }
        public Row First => Rows[0];
        /// <summary>Dòng lấy thông tin đầu chứng từ (ngày, TK công nợ, diễn giải…): dòng hàng đầu tiên (dòng chi phí mua có thể đứng trước).</summary>
        public Row Head => Rows.FirstOrDefault(r => !r.IsCost) ?? Rows[0];
        public string RowsLabel => Rows.Count == 1 ? $"{First.RowNo}" : $"{First.RowNo}–{Rows[^1].RowNo}";
        public string? Currency => Rows.Select(r => r.Currency).FirstOrDefault(c => !string.IsNullOrWhiteSpace(c))?.Trim().ToUpperInvariant();
        public decimal? Rate => Rows.Select(r => r.Rate).FirstOrDefault(r => r is not null);
        public List<Row> GoodsRows => Rows.Where(r => !r.IsCost).ToList();
        public List<Row> CostRows => Rows.Where(r => r.IsCost).ToList();
        public string? CostMethod => Rows.Select(r => r.CostMethod).FirstOrDefault(m => m is not null);
    }

    /// <summary>Cách phân bổ chi phí mua ghi trong Excel → "value" / "quantity"; trống → null; chữ khác → lỗi.</summary>
    public static string? CostMethodOf(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return ImportRules.Plain(raw).Replace("theo ", "").Trim() switch
        {
            "gia tri" or "value" or "gia" or "tien" => "value",
            "so luong" or "quantity" or "sl" or "luong" => "quantity",
            _ => throw new ErpException($"cách phân bổ chi phí \"{raw.Trim()}\" không hợp lệ (ghi \"giá trị\" hoặc \"số lượng\")."),
        };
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

    /// <summary>
    /// Tự chọn lô: loại lô phải bỏ qua. Bán: lô hết hạn và lô đang thu hồi. Xuất kho vào sản xuất (TK đối ứng 621 — mặc định khi trống — hoặc 154): lô đang thu hồi.
    /// Xuất khác (vd xuất huỷ), trả lại nhà cung cấp, chuyển kho: mọi lô.
    /// </summary>
    public static (bool Expired, bool Recalled) LotSkips(string type, string? headerAccount)
    {
        var h = string.IsNullOrWhiteSpace(headerAccount) ? "621" : headerAccount.Trim();
        return type switch
        {
            "HD" => (true, true),
            "XK" => (false, h.StartsWith("621", StringComparison.Ordinal) || h.StartsWith("154", StringComparison.Ordinal)),
            _ => (false, false),
        };
    }

    /// <summary>Chứng từ nhập tạo lô mới: cột Lô = số lô, cột Hạn dùng = hạn dùng của lô (mặt hàng theo dõi hạn dùng).</summary>
    public static bool ReceivesLot(string type) => type is "MH" or "NK";

    /// <summary>Chứng từ có mã hàng chưa khai được lưu chờ thêm mã (251): hoá đơn mua, phiếu nhập kho — hàng mới về. Loại khác phải có hàng sẵn nên vẫn là lỗi.</summary>
    public static bool CanWait(string type) => type is "MH" or "NK";

    /// <summary>Mã hàng của chứng từ chưa có trong danh mục, mỗi mã một lần theo thứ tự dòng.</summary>
    public static List<string> MissingCodes(Group g, Func<string, bool> known)
        => g.GoodsRows.Select(r => r.ItemCode.Trim()).Where(c => !known(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Thay mã hàng trong tệp bằng mã mặt hàng kế toán đã chọn.</summary>
    /// <param name="chosen">Khoá = mã trong tệp viết hoa.</param>
    public static List<Row> Remap(IEnumerable<Row> rows, IReadOnlyDictionary<string, string> chosen)
        => rows.Select(r => !r.IsCost && chosen.TryGetValue(CodeKey(r.ItemCode), out var code) ? r with { ItemCode = code } : r).ToList();

    public static string CodeKey(string? code) => (code ?? "").Trim().ToUpperInvariant();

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
        var f = g.Head;
        var name = TypeName(g.Type).ToLowerInvariant();
        static bool Same(string? a, string? b) => string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)
            || string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        foreach (var r in g.Rows.Where(r => !ReferenceEquals(r, f)))
        {
            if (r.Date != f.Date) return $"Các dòng cùng số chứng từ {g.No} phải cùng ngày chứng từ (dòng {r.RowNo} khác dòng {f.RowNo}).";
            if (!Same(r.PartnerCode, f.PartnerCode)) return $"Các dòng cùng số chứng từ {g.No} phải cùng một đối tượng (dòng {r.RowNo}).";
            if (!Same(r.HeaderAccount, f.HeaderAccount)) return $"Các dòng cùng số chứng từ {g.No} phải cùng TK công nợ / thanh toán (dòng {r.RowNo}).";
            if (!Same(r.InvoiceNo, f.InvoiceNo) || !Same(r.InvoiceSeries, f.InvoiceSeries) || (r.InvoiceDate is not null && f.InvoiceDate is not null && r.InvoiceDate != f.InvoiceDate))
                return $"Các dòng cùng số chứng từ {g.No} phải cùng ký hiệu, số, ngày hoá đơn (dòng {r.RowNo}).";
            if (!Same(r.Currency, g.Currency)) return $"Các dòng cùng số chứng từ {g.No} phải cùng loại tiền (dòng {r.RowNo}).";
            if (r.Rate is not null && g.Rate is not null && r.Rate != g.Rate) return $"Các dòng cùng số chứng từ {g.No} phải cùng tỷ giá (dòng {r.RowNo}).";
        }
        if (g.CostRows.Count > 0)
        {
            var c0 = g.CostRows[0];
            if (g.Type != "MH")
                return $"Dòng {c0.RowNo}: chi phí mua chỉ ghi trên hoá đơn mua (MH) — chi phí có hoá đơn riêng nhập ở màn Nhập chi phí mua hàng.";
            if (g.GoodsRows.Count == 0)
                return $"Dòng {c0.RowNo}: hoá đơn mua chỉ có dòng chi phí — cần ít nhất một dòng hàng cùng số chứng từ.";
            if (g.CostRows.FirstOrDefault(r => string.IsNullOrWhiteSpace(r.CostAccount)) is { } noAcc)
                return $"Dòng {noAcc.RowNo}: chi phí mua cần TK Có chi phí (vd 1111 trả tiền mặt, 331 nợ đơn vị vận chuyển).";
            if (g.CostRows.FirstOrDefault(r => r.UnitPrice is not null || r.VatRate is not null || r.DiscountRate is not null
                                               || !string.IsNullOrWhiteSpace(r.WarehouseCode) || !string.IsNullOrWhiteSpace(r.LotNo)) is { } extra)
                return $"Dòng {extra.RowNo}: dòng chi phí mua chỉ ghi số tiền, TK Có, đối tượng chi phí, diễn giải — không ghi đơn giá, thuế, kho "
                       + "(thuế GTGT của chi phí có hoá đơn riêng lập ở chứng từ Chi phí mua hàng).";
        }
        else if (g.Rows.FirstOrDefault(r => !string.IsNullOrWhiteSpace(r.CostAccount) || !string.IsNullOrWhiteSpace(r.CostPartnerCode)) is { } stray)
            return $"Dòng {stray.RowNo}: có TK Có / đối tượng chi phí nhưng chưa ghi số tiền Chi phí mua.";
        if (g.Rows.Where(r => r.CostMethod is not null).Select(r => r.CostMethod).Distinct().Count() > 1)
            return $"Các dòng cùng số chứng từ {g.No} phải cùng cách phân bổ chi phí.";
        if (g.CostMethod is not null && g.CostRows.Count == 0)
            return $"Dòng {g.Rows.First(r => r.CostMethod is not null).RowNo}: ghi cách phân bổ chi phí nhưng chứng từ không có dòng chi phí mua.";

        var foreign = g.Currency is { } cur && cur != "VND";
        if (foreign && !IsInvoice(g.Type)) return $"Dòng {f.RowNo}: {name} chỉ lập bằng VND (ngoại tệ dùng cho hoá đơn bán, mua và hàng trả lại).";
        if (g.Rate is decimal rate && (rate <= 0 || (!foreign && rate != 1)))
            return $"Dòng {f.RowNo}: tỷ giá {(rate <= 0 ? "phải lớn hơn 0" : "chỉ ghi khi loại tiền khác VND")}.";

        if (!IsReturn(g.Type) && g.Rows.FirstOrDefault(r => !string.IsNullOrWhiteSpace(r.SourceNo)) is { } src)
            return $"Dòng {src.RowNo}: cột Chứng từ gốc chỉ dùng cho hàng bán trả lại (TL) và trả lại hàng mua (TM).";
        if (!TakesLot(g.Type) && !ReceivesLot(g.Type) && g.Rows.FirstOrDefault(r => !string.IsNullOrWhiteSpace(r.LotNo)) is { } lot)
            return $"Dòng {lot.RowNo}: cột Lô xuất chỉ dùng khi bán, xuất kho, trả lại hàng mua, chuyển kho.";
        if (!ReceivesLot(g.Type) && g.Rows.FirstOrDefault(r => r.ExpiryDate is not null) is { } ex)
            return $"Dòng {ex.RowNo}: cột Hạn dùng chỉ dùng cho hoá đơn mua, phiếu nhập kho.";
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
        if (NeedsPrice(g.Type) && g.GoodsRows.FirstOrDefault(r => r.UnitPrice is null && !(IsReturn(g.Type) && !string.IsNullOrWhiteSpace(r.SourceNo))) is { } np)
            return $"Dòng {np.RowNo}: {name} cần đơn giá" + (IsReturn(g.Type) ? " (hoặc ghi chứng từ gốc để lấy đơn giá gốc)." : ".");
        return null;
    }
}
