using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Chiều kho của chứng từ hàng hoá.</summary>
public enum StockMove { None, In, Out, Transfer }

/// <summary>Nhóm nghiệp vụ, quyết định cách sinh bút toán.</summary>
/// <remarks>SaleAllowance: giảm giá hàng bán (114) — chứng từ TL đánh dấu chỉ giảm giá: không nhập lại kho, không đảo giá vốn, Nợ 5213.</remarks>
public enum TradeKind { Sale, SaleReturn, Purchase, PurchaseReturn, StockIn, StockOut, Transfer, PurchaseCost, SaleAllowance }

/// <param name="HeaderDefault">TK công nợ/tiền ở đầu chứng từ (bán, mua) hoặc TK đối ứng mặc định (nhập/xuất khác).</param>
/// <param name="HasPrice">Dòng có đơn giá người dùng nhập (không phải giá vốn tự tính).</param>
/// <param name="HasVat">Có thuế GTGT.</param>
/// <param name="AllowService">Cho phép mặt hàng dịch vụ (không theo dõi kho).</param>
public sealed record TradeTypeDef(
    string Code, string Name, TradeKind Kind, StockMove Move, string HeaderDefault,
    bool HasPrice, bool HasVat, bool AllowService);

public static class TradeTypes
{
    public const string VatOutput = "33311";
    public const string VatInput = "1331";
    public const string SalesReturn = "5212";
    public const string SalesAllowance = "5213";
    /// <summary>Thuế GTGT hàng nhập khẩu (phải nộp khi nhập khẩu, được khấu trừ qua 1331).</summary>
    public const string ImportVat = "33312";
    public const string Excise = "3332";
    public const string ImportExportDuty = "3333";
    /// <summary>Thuế bảo vệ môi trường và các loại thuế khác.</summary>
    public const string EnvTax = "3338";

    public static readonly TradeTypeDef[] All =
    [
        new("HD", "Hoá đơn bán hàng", TradeKind.Sale, StockMove.Out, "131", true, true, true),
        new("TL", "Hàng bán bị trả lại", TradeKind.SaleReturn, StockMove.In, "131", true, true, true),
        new("MH", "Hoá đơn mua hàng", TradeKind.Purchase, StockMove.In, "331", true, true, true),
        new("TM", "Trả lại hàng mua", TradeKind.PurchaseReturn, StockMove.Out, "331", true, true, false),
        new("NK", "Phiếu nhập kho", TradeKind.StockIn, StockMove.In, "154", true, false, false),
        new("XK", "Phiếu xuất kho", TradeKind.StockOut, StockMove.Out, "621", false, false, false),
        new("CK", "Phiếu chuyển kho", TradeKind.Transfer, StockMove.Transfer, "", false, false, false),
        // Chi phí mua về sau (vận chuyển, bốc xếp… có hoá đơn riêng): dòng hàng là dòng nhập kho được cộng chi phí,
        // chỉ tăng giá trị kho (không đổi số lượng).
        new("CP", "Chi phí mua hàng", TradeKind.PurchaseCost, StockMove.None, "331", false, true, false),
    ];

    public static bool IsTrade(string? code) => All.Any(t => t.Code == code);

    /// <summary>Hàng bán bị trả lại đánh dấu chỉ giảm giá (114): giảm giá hàng bán — không theo kho, ghi Nợ 5213.</summary>
    /// Chi phí mua hàng đánh dấu giảm giá (115): giảm giá hàng mua — như chi phí mua về sau nhưng số âm (giảm giá trị kho / giá vốn, thuế đầu vào).
    public static TradeTypeDef Effective(TradeTypeDef def, bool priceOnly) => (priceOnly, def.Code) switch
    {
        (true, "TL") => def with { Name = "Giảm giá hàng bán", Kind = TradeKind.SaleAllowance, Move = StockMove.None },
        (true, "CP") => def with { Name = "Giảm giá hàng mua" },
        _ => def,
    };

    public static TradeTypeDef Get(string? code)
        => All.FirstOrDefault(t => t.Code == code?.Trim().ToUpperInvariant())
           ?? throw new ErpException($"Loại chứng từ hàng hoá '{code}' không hợp lệ.");

    /// <summary>Chứng từ có công nợ với khách / nhà cung cấp (cả chi phí mua về sau — 081): lập được bằng ngoại tệ.</summary>
    public static bool AllowsForeignCurrency(TradeKind kind) =>
        kind is TradeKind.Sale or TradeKind.SaleReturn or TradeKind.SaleAllowance or TradeKind.Purchase or TradeKind.PurchaseReturn or TradeKind.PurchaseCost;

    /// <summary>Giá vốn của dòng do phần mềm tính (bình quân), không phải giá người dùng nhập.</summary>
    public static bool CostDriven(TradeKind kind) =>
        kind is TradeKind.Sale or TradeKind.SaleReturn or TradeKind.StockOut or TradeKind.Transfer;

    /// <summary>Loại chứng từ được (TL, TM, CP) hoặc phải (xuất đích danh) chỉ ra dòng nguồn — và loại chứng từ của dòng nguồn.</summary>
    public static string[] SourceTypes(TradeKind kind) => kind switch
    {
        TradeKind.SaleReturn => ["HD"],
        TradeKind.PurchaseReturn => ["MH"],
        TradeKind.PurchaseCost => ["MH", "NK"],
        _ => [],
    };

    /// <summary>Chứng từ nhập tạo lô (giá đích danh, nhập trước xuất trước).</summary>
    public static readonly string[] LotTypes = ["MH", "NK", "TL"];

    /// <summary>Chứng từ xuất tiêu hao lô (chuyển kho không đổi lô của cả đơn vị).</summary>
    public static readonly string[] ConsumeTypes = ["HD", "XK", "TM"];
}

public sealed record ItemInfo(
    int Id, string Code, string Name, string Unit, string ItemType,
    string? InventoryAccount, string? RevenueAccount, string? CogsAccount, string? ExpenseAccount,
    decimal PurchasePrice, bool IsActive, string CostMethod = "average", decimal? ExciseRate = null, bool TrackExpiry = false, bool TrackLot = false)
{
    public bool IsStock => ItemType != "service";
    public bool IsFifo => CostMethod == "fifo";
    public bool IsSpecific => CostMethod == "specific";
    /// <summary>Xuất / chuyển kho / trả lại hàng mua phải chỉ ra lô: hàng tính giá đích danh hoặc theo dõi lô (159 — giá vẫn theo cách tính giá).</summary>
    public bool NeedsLot => IsSpecific || TrackLot;
    public string LotReason => IsSpecific ? "tính giá đích danh" : "theo dõi lô";

    public string InventoryAcc => Pick(InventoryAccount) ?? ItemType switch
    {
        "material" => "152",
        "tool" => "153",
        "finished" => "155",
        _ => "1561",
    };

    public string RevenueAcc => Pick(RevenueAccount) ?? ItemType switch
    {
        "finished" => "5112",
        "service" => "5113",
        _ => "5111",
    };

    public string CogsAcc => Pick(CogsAccount) ?? "632";

    public string? ExpenseAcc => Pick(ExpenseAccount);

    private static string? Pick(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

public sealed record TradeLineInput(
    int ItemId,
    int? WarehouseId,
    int? ToWarehouseId,
    string? Description,
    decimal Quantity,
    decimal? UnitPrice,
    decimal? DiscountRate,
    decimal? DiscountAmount,
    decimal? VatRate,
    string? Account,
    int? JobId,
    long? OrderLineId,
    long? SourceLineId = null,
    int? SourceOpeningId = null,
    decimal? CustomsValue = null,
    decimal? ImportRate = null,
    decimal? ImportTax = null,
    decimal? ExciseRate = null,
    decimal? ExciseTax = null,
    decimal? EnvTax = null,
    decimal? ImportVat = null,
    decimal? ExportRate = null,
    decimal? ExportTax = null,
    string? LotNo = null,
    DateTime? ExpiryDate = null,
    int? PromotionId = null,
    int? StatCodeId = null,
    string? Uom = null,
    decimal? UomQuantity = null,
    decimal? UomPrice = null,
    decimal? UomFactor = null,
    long? DeliveryLineId = null,
    List<string>? Serials = null,
    int? BinId = null,
    int? ToBinId = null,
    int? CompletionId = null,
    int? ExpenseItemId = null);

/// <summary>Dòng hàng đã tính tiền. UnitCost/CostAmount điền sau (giá vốn) với dòng tính theo giá vốn.</summary>
public sealed record TradeLine(
    int LineNo, ItemInfo Item, int? WarehouseId, int? ToWarehouseId, string? Description,
    decimal Quantity, decimal UnitPrice, decimal Amount, decimal DiscountRate, decimal DiscountAmount,
    decimal? VatRate, decimal VatAmount, string Account, int? JobId, long? OrderLineId)
{
    public decimal UnitCost { get; set; }
    public decimal CostAmount { get; set; }
    /// <summary>Tiền hàng sau chiết khấu / thuế quy đổi VND (bằng Net / VatAmount với chứng từ VND).</summary>
    public decimal NetVnd { get; set; }
    public decimal VatVnd { get; set; }
    /// <summary>Chi phí mua phân bổ vào dòng (VND) — cộng vào giá nhập kho.</summary>
    public decimal ExtraCost { get; set; }
    /// <summary>Chứng từ chi phí mua về sau: số lượng dòng nguồn không còn trong kho trước chứng từ (đã xuất + đã trả lại), phần chi phí vào thẳng giá vốn.</summary>
    public decimal SoldQty { get; set; }
    /// <summary>Phần của <see cref="SoldQty"/> là hàng nhập trước xuất trước đã trả lại nhà cung cấp theo dòng gốc (phần cuối lô).</summary>
    public decimal ReturnedQty { get; set; }
    public decimal ExpensedCost { get; set; }
    /// <summary>Dòng nguồn: dòng hoá đơn gốc (trả lại), dòng nhập được cộng chi phí (CP) hoặc lô xuất đích danh.</summary>
    public long? SourceLineId { get; init; }
    /// <summary>Mã thống kê của dòng (102) — mang xuống mọi bút toán của dòng.</summary>
    public int? StatCodeId { get; init; }
    /// <summary>Khoản mục phí của dòng (165) — mang xuống mọi bút toán của dòng như mã thống kê.</summary>
    public int? ExpenseItemId { get; init; }
    /// <summary>Đơn vị tính quy đổi đã nhập (140): đơn vị, hệ số ra đơn vị cơ bản, số lượng và đơn giá theo đơn vị đó; null = nhập theo đơn vị cơ bản.</summary>
    public string? Uom { get; init; }
    public decimal? UomFactor { get; init; }
    public decimal? UomQuantity { get; init; }
    public decimal? UomPrice { get; init; }
    /// <summary>Hoá đơn bán lập từ phiếu giao hàng (141): dòng phiếu giao — không xuất kho, giá vốn theo giá trị phiếu giao, ghi Có TK của phiếu giao (157).</summary>
    public long? DeliveryLineId { get; init; }
    public int? SourceOpeningId { get; init; }
    /// <summary>Hoá đơn mua hàng nhập khẩu: thuế khâu nhập khẩu của dòng (VND). VatVnd là thuế GTGT hàng nhập khẩu, VatAmount = 0 (không trả người bán).</summary>
    public ImportTaxRules.Taxes? Import { get; set; }
    /// <summary>Thuế khâu nhập khẩu cộng vào giá kho (nhập khẩu, TTĐB, bảo vệ môi trường).</summary>
    public decimal TaxCost => Import?.Cost ?? 0;
    /// <summary>Hoá đơn bán / hàng bán bị trả lại: thuế TTĐB đầu ra + thuế xuất khẩu (VND) — ghi giảm doanh thu.</summary>
    public SalesTaxRules.Taxes? SalesTax { get; set; }
    public decimal SalesTaxTotal => SalesTax?.Total ?? 0;
    public decimal Net => Amount - DiscountAmount;
    public bool IsStock => Item.IsStock;
    /// <summary>TK kho riêng của kho xuất / nhập (113, vd 157 hàng gửi bán) — null: theo TK kho của mặt hàng.</summary>
    public string? WarehouseAccount { get; init; }
    public string? ToWarehouseAccount { get; init; }
    /// <summary>TK kho của dòng: TK riêng của kho, không có thì TK kho của mặt hàng.</summary>
    public string InvAcc => WarehouseAccount ?? Item.InventoryAcc;
    public string ToInvAcc => ToWarehouseAccount ?? Item.InventoryAcc;
}

/// <param name="Amount">Số tiền VND.</param>
/// <param name="AmountFc">Nguyên tệ của chứng từ (bút toán công nợ, doanh thu, thuế); 0 = bút toán chỉ có VND (giá vốn, chi phí mua).</param>
/// <param name="PartnerId">Đối tượng riêng của bút toán (chi phí mua trả cho nhà cung cấp khác); null = đối tượng đầu chứng từ.</param>
/// <param name="VatRate">Thuế suất của bút toán thuế ghi theo chi phí mua (lên bảng kê qua dòng thuế của bút toán).</param>
public sealed record Posting(string Debit, string Credit, decimal Amount, string Description, int? JobId, decimal AmountFc = 0, int? PartnerId = null,
    decimal? VatRate = null, decimal VatBase = 0, int? StatCodeId = null, int? ExpenseItemId = null);

/// <summary>
/// Chi phí mua phân bổ vào giá kho (Amount, VatAmount: VND). Chứng từ chi phí mua lập bằng ngoại tệ (081): AmountFc / VatAmountFc = nguyên tệ theo hoá đơn
/// của chi phí (Amount = AmountFc × tỷ giá); chứng từ VND / chi phí trên hoá đơn mua: 0.
/// </summary>
public sealed record TradeCost(int LineNo, string? Description, string Account, int? PartnerId, decimal Amount,
    decimal? VatRate = null, decimal VatAmount = 0, decimal AmountFc = 0, decimal VatAmountFc = 0);

/// <summary>Lớp hàng nhập (lô) theo thứ tự nhập: số lượng và giá trị VND (đã cộng chi phí mua về sau).</summary>
public sealed record CostLayer(decimal Quantity, decimal Value);

/// <summary>Một dòng của bảng giá thoả mặt hàng, loại tiền, ngày.</summary>
/// <param name="Spec">Bảng giá bán theo đối tượng (312): số điều kiện kênh / khu vực / loại điểm bán đã khai (đều khớp khách) — 0 = bảng giá chung.</param>
public sealed record PriceCandidate(int ListId, string ListCode, int? PartnerId, DateTime? ValidFrom, decimal MinQty, decimal Price, decimal DiscountRate, int Spec = 0);

public static class TradeRules
{
    public static decimal Money(decimal v, int decimals = 0) => decimal.Round(v, decimals, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Giá vốn của dòng hoá đơn lập từ phiếu giao hàng (141): phần giá trị còn lại của dòng phiếu giao chia theo số lượng;
    /// lấy hết số còn lại thì nhận toàn bộ giá trị còn lại (không lệch làm tròn, TK 157 về 0).
    /// </summary>
    public static decimal DeliveryCost(decimal leftQty, decimal leftCost, decimal quantity)
        => leftQty <= 0 ? 0 : quantity >= leftQty ? leftCost : Money(leftCost * quantity / leftQty);

    /// <summary>
    /// Giá trị hàng giao không nhận nhập lại kho (318), tính dồn theo giá vốn dòng phiếu giao: phần của <paramref name="quantity"/> sau khi đã nhập lại
    /// <paramref name="before"/>. Không phụ thuộc hoá đơn đã lập (tính lại giá xuất theo thứ tự nào cũng ra cùng số); nhập lại hết thì bằng toàn bộ giá vốn.
    /// </summary>
    public static decimal DeliveryReturnCost(decimal shippedQty, decimal shippedCost, decimal before, decimal quantity)
    {
        decimal Upto(decimal q) => shippedQty <= 0 || q <= 0 ? 0 : q >= shippedQty ? shippedCost : Money(q * shippedCost / shippedQty);
        return Upto(before + quantity) - Upto(before);
    }

    /// <summary>
    /// Kiểm và tính tiền một dòng hàng (thành tiền, chiết khấu, thuế, TK dòng).
    /// decimals: số lẻ của tiền theo loại tiền chứng từ (VND 0, USD 2…). Số quy đổi VND điền sau bằng <see cref="Convert"/>.
    /// </summary>
    public static TradeLine ComputeLine(TradeTypeDef type, int lineNo, TradeLineInput input, ItemInfo item, int? defaultWarehouse, int decimals = 0,
        IReadOnlyDictionary<int, string>? warehouseAccounts = null)
    {
        decimal M(decimal v) => Money(v, decimals);
        var row = $"Dòng {lineNo}";
        if (!item.IsActive) throw new ErpException($"{row}: mặt hàng {item.Code} đã ngừng sử dụng.");
        if (!item.IsStock && !type.AllowService)
            throw new ErpException($"{row}: {item.Code} là dịch vụ, không dùng được cho {type.Name.ToLowerInvariant()}.");
        // Đơn vị quy đổi (140): số lượng / đơn giá nhập theo đơn vị đó; số lượng kho = số lượng × hệ số; thành tiền = số lượng × đơn giá đã nhập.
        var uom = string.IsNullOrWhiteSpace(input.Uom) || input.UomFactor is not decimal uf || uf == 1 && input.Uom!.Trim() == item.Unit ? null : input.Uom.Trim();
        decimal uomQty = 0, uomPrice = 0, factor = 1;
        if (uom is not null)
        {
            factor = input.UomFactor!.Value;
            if (factor <= 0) throw new ErpException($"{row}: hệ số quy đổi của đơn vị {uom} không hợp lệ.");
            uomQty = input.UomQuantity ?? 0;
            if (uomQty <= 0) throw new ErpException($"{row}: số lượng phải lớn hơn 0.");
            if (decimal.Round(uomQty, 3) != uomQty) throw new ErpException($"{row}: số lượng tối đa 3 số lẻ.");
            var baseQty = uomQty * factor;
            if (decimal.Round(baseQty, 3) != baseQty)
                throw new ErpException($"{row}: {uomQty:0.###} {uom} = {baseQty:0.######} {item.Unit} — số lượng quy đổi quá 3 số lẻ, nhập theo {item.Unit}.");
            input = input with { Quantity = baseQty };
            uomPrice = input.UomPrice ?? 0;
        }
        if (input.Quantity <= 0) throw new ErpException($"{row}: số lượng phải lớn hơn 0.");
        if (decimal.Round(input.Quantity, 3) != input.Quantity) throw new ErpException($"{row}: số lượng tối đa 3 số lẻ.");

        int? wh = null, toWh = null;
        if (item.IsStock && type.Kind != TradeKind.SaleAllowance)
        {
            wh = input.WarehouseId ?? defaultWarehouse ?? throw new ErpException($"{row}: chưa chọn kho.");
            if (type.Kind == TradeKind.Transfer)
            {
                toWh = input.ToWarehouseId ?? throw new ErpException($"{row}: chưa chọn kho nhận.");
                if (toWh == wh) throw new ErpException($"{row}: kho xuất và kho nhận phải khác nhau.");
            }
        }

        decimal price = 0, amount = 0, discRate = 0, disc = 0, vat = 0;
        decimal? vatRate = null;
        if (type.HasPrice)
        {
            if (uom is not null)
            {
                if (uomPrice < 0) throw new ErpException($"{row}: đơn giá không được âm.");
                if (decimal.Round(uomPrice, 2) != uomPrice) throw new ErpException($"{row}: đơn giá tối đa 2 số lẻ.");
                amount = M(uomQty * uomPrice);
                price = decimal.Round(uomPrice / factor, 2, MidpointRounding.AwayFromZero);   // đơn giá theo đơn vị cơ bản (tham khảo)
            }
            else
            {
                price = input.UnitPrice ?? 0;
                if (price < 0) throw new ErpException($"{row}: đơn giá không được âm.");
                if (decimal.Round(price, 2) != price) throw new ErpException($"{row}: đơn giá tối đa 2 số lẻ.");
                amount = M(input.Quantity * price);
            }

            if (type.Kind != TradeKind.StockIn)
            {
                discRate = input.DiscountRate ?? 0;
                if (discRate is < 0 or > 100) throw new ErpException($"{row}: tỷ lệ chiết khấu phải từ 0 đến 100%.");
                disc = discRate > 0 ? M(amount * discRate / 100) : M(input.DiscountAmount ?? 0);
                if (disc < 0 || disc > amount) throw new ErpException($"{row}: tiền chiết khấu không hợp lệ.");
            }

            if (type.HasVat && input.VatRate is decimal r && r > 0)
            {
                if (r > 100) throw new ErpException($"{row}: thuế suất không hợp lệ.");
                vatRate = r;
                vat = M((amount - disc) * r / 100);
            }
            else if (type.HasVat && input.VatRate is decimal z && z == 0)
            {
                vatRate = 0;
            }
        }

        string? whAcc = wh is int w1 && warehouseAccounts?.TryGetValue(w1, out var a1) == true ? a1 : null;
        string? toWhAcc = toWh is int w2 && warehouseAccounts?.TryGetValue(w2, out var a2) == true ? a2 : null;
        var invAcc = whAcc ?? item.InventoryAcc;
        var account = type.Kind switch
        {
            TradeKind.Sale or TradeKind.SaleReturn or TradeKind.SaleAllowance => Pick(input.Account) ?? item.RevenueAcc,
            TradeKind.Purchase => Pick(input.Account) ?? (item.IsStock ? invAcc : item.ExpenseAcc)
                ?? throw new ErpException($"{row}: dịch vụ {item.Code} chưa khai báo TK chi phí, hãy nhập TK ở dòng."),
            TradeKind.PurchaseCost => Pick(input.Account) ?? invAcc,
            _ => invAcc,
        };

        var line = new TradeLine(lineNo, item, wh, toWh, Pick(input.Description), input.Quantity, price, amount,
            discRate, disc, vatRate, vat, account, input.JobId, input.OrderLineId)
        {
            SourceLineId = input.SourceLineId,
            SourceOpeningId = input.SourceOpeningId,
            StatCodeId = input.StatCodeId,
            ExpenseItemId = input.ExpenseItemId,
            DeliveryLineId = type.Kind == TradeKind.Sale ? input.DeliveryLineId : null,
            Uom = uom,
            UomFactor = uom is null ? null : factor,
            UomQuantity = uom is null ? null : uomQty,
            UomPrice = uom is null ? null : (type.HasPrice ? uomPrice : 0),
            WarehouseAccount = whAcc,
            ToWarehouseAccount = toWhAcc,
        };
        line.NetVnd = line.Net;
        line.VatVnd = vat;
        return line;
    }

    /// <summary>Quy đổi tiền hàng, thuế của từng dòng sang VND theo tỷ giá chứng từ (làm tròn từng dòng).</summary>
    public static void Convert(IEnumerable<TradeLine> lines, decimal rate)
    {
        foreach (var l in lines)
        {
            l.NetVnd = Money(l.Net * rate);
            l.VatVnd = Money(l.VatAmount * rate);
        }
    }

    /// <summary>
    /// Phân bổ chi phí mua vào các dòng hàng tồn kho theo giá trị (VND sau chiết khấu) hoặc số lượng; dòng cuối nhận phần lẻ.
    /// Trả về phần phân bổ của từng chi phí cho từng dòng: [chi phí][dòng].
    /// </summary>
    /// <param name="valueBasis">Giá trị làm căn cứ phân bổ theo giá trị (chi phí mua về sau: giá trị nhập của dòng nguồn); null = tiền hàng VND của dòng.</param>
    public static decimal[][] AllocateCosts(IReadOnlyList<TradeLine> lines, IReadOnlyList<TradeCost> costs, string method, IReadOnlyList<decimal>? valueBasis = null)
    {
        if (method is not ("value" or "quantity")) throw new ErpException("Cách phân bổ chi phí mua phải là theo giá trị hoặc theo số lượng.");
        var result = costs.Select(_ => new decimal[lines.Count]).ToArray();
        if (costs.Count == 0) return result;
        var basis = lines.Select((l, i) => !l.IsStock ? 0m : method == "value" ? valueBasis?[i] ?? l.NetVnd : l.Quantity).ToArray();
        var total = basis.Sum();
        if (total <= 0)
            throw new ErpException(method == "value"
                ? "Không phân bổ được chi phí mua theo giá trị: chứng từ chưa có dòng hàng tồn kho có giá trị."
                : "Không phân bổ được chi phí mua: chứng từ chưa có dòng hàng tồn kho.");
        var lastIdx = Array.FindLastIndex(basis, b => b > 0);
        for (var c = 0; c < costs.Count; c++)
        {
            decimal used = 0;
            for (var i = 0; i < lines.Count; i++)
            {
                if (basis[i] <= 0) continue;
                var v = i == lastIdx ? costs[c].Amount - used : Money(costs[c].Amount * basis[i] / total);
                result[c][i] = v;
                used += v;
            }
        }
        for (var i = 0; i < lines.Count; i++) lines[i].ExtraCost = result.Sum(r => r[i]);
        return result;
    }

    /// <summary>
    /// Chia số nguyên tệ <paramref name="fc"/> theo tỷ lệ các phần VND; phần khác 0 cuối cùng nhận số lẻ còn lại (tổng đúng bằng fc).
    /// fc = 0 hoặc không có phần nào khác 0 → toàn 0.
    /// </summary>
    public static decimal[] SplitFc(decimal fc, IReadOnlyList<decimal> vndParts, int decimals)
    {
        var result = new decimal[vndParts.Count];
        var total = vndParts.Sum();
        if (fc == 0 || total == 0) return result;
        var last = -1;
        for (var i = 0; i < vndParts.Count; i++) if (vndParts[i] != 0) last = i;
        decimal used = 0;
        for (var i = 0; i < vndParts.Count; i++)
        {
            if (vndParts[i] == 0) continue;
            result[i] = i == last ? fc - used : Money(fc * vndParts[i] / total, decimals);
            used += result[i];
        }
        return result;
    }

    /// <summary>
    /// Sinh bút toán từ dòng hàng (giá vốn đã điền). Gộp theo cặp TK + vụ việc, bỏ dòng 0 đồng.
    /// header: TK công nợ/tiền (bán, mua) hoặc TK đối ứng (nhập/xuất kho khác).
    /// </summary>
    /// <param name="expensed">Phần của từng chi phí × dòng vào thẳng giá vốn (hàng đã xuất trước khi có chi phí mua về sau).</param>
    /// <param name="fcDecimals">Số lẻ của nguyên tệ (chia nguyên tệ chi phí mua ngoại tệ).</param>
    /// <param name="allowanceAccount">Giảm giá hàng bán: TK ghi Nợ thay 5213 (chiết khấu thương mại theo doanh số — 157, TK do đơn vị chọn).</param>
    public static List<Posting> BuildPostings(TradeTypeDef type, string header, IEnumerable<TradeLine> lines,
        IReadOnlyList<TradeCost>? costs = null, decimal[][]? allocation = null, decimal[][]? expensed = null, int fcDecimals = 2,
        string? allowanceAccount = null)
    {
        var list = lines.ToList();
        var raw = new List<Posting>();
        foreach (var l in list)
        {
            var first = raw.Count;
            switch (type.Kind)
            {
                case TradeKind.Sale:
                    // Doanh thu không gồm thuế gián thu: TTĐB, thuế xuất khẩu tách ra Có 3332 / 3333 (nguyên tệ của công nợ giữ ở dòng doanh thu).
                    raw.Add(new(header, l.Account, l.NetVnd - l.SalesTaxTotal, "Doanh thu bán hàng", l.JobId, l.Net));
                    if (l.SalesTax is { } st)
                    {
                        raw.Add(new(header, TradeTypes.Excise, st.Excise, "Thuế TTĐB phải nộp", l.JobId));
                        raw.Add(new(header, TradeTypes.ImportExportDuty, st.Export, "Thuế xuất khẩu phải nộp", l.JobId));
                    }
                    raw.Add(new(header, TradeTypes.VatOutput, l.VatVnd, "Thuế GTGT đầu ra", l.JobId, l.VatAmount));
                    if (l.IsStock) raw.Add(new(l.Item.CogsAcc, l.InvAcc, l.CostAmount, "Giá vốn hàng bán", l.JobId));
                    break;
                case TradeKind.SaleReturn:
                    raw.Add(new(TradeTypes.SalesReturn, header, l.NetVnd - l.SalesTaxTotal, "Hàng bán bị trả lại", l.JobId, l.Net));
                    if (l.SalesTax is { } rt)
                    {
                        raw.Add(new(TradeTypes.Excise, header, rt.Excise, "Giảm thuế TTĐB hàng bán bị trả lại", l.JobId));
                        raw.Add(new(TradeTypes.ImportExportDuty, header, rt.Export, "Giảm thuế xuất khẩu hàng bán bị trả lại", l.JobId));
                    }
                    raw.Add(new(TradeTypes.VatOutput, header, l.VatVnd, "Giảm thuế GTGT đầu ra", l.JobId, l.VatAmount));
                    if (l.IsStock) raw.Add(new(l.InvAcc, l.Item.CogsAcc, l.CostAmount, "Nhập lại kho hàng bán trả lại", l.JobId));
                    break;
                case TradeKind.SaleAllowance:
                    // Giảm giá hàng bán (hoá đơn điều chỉnh giảm): giảm doanh thu và thuế GTGT đầu ra, không ảnh hưởng kho / giá vốn.
                    raw.Add(new(allowanceAccount ?? TradeTypes.SalesAllowance, header, l.NetVnd,
                        allowanceAccount is null ? "Giảm giá hàng bán" : "Chiết khấu thương mại", l.JobId, l.Net));
                    raw.Add(new(TradeTypes.VatOutput, header, l.VatVnd, "Giảm thuế GTGT đầu ra", l.JobId, l.VatAmount));
                    break;
                case TradeKind.Purchase:
                    raw.Add(new(l.Account, header, l.NetVnd, l.IsStock ? "Mua hàng nhập kho" : "Mua dịch vụ", l.JobId, l.Net));
                    if (l.Import is { } im)
                    {
                        // Hàng nhập khẩu: thuế NK, TTĐB, BVMT vào giá hàng; thuế GTGT hàng nhập khẩu nộp cho hải quan, được khấu trừ.
                        raw.Add(new(l.Account, TradeTypes.ImportExportDuty, im.ImportTax, "Thuế nhập khẩu", l.JobId));
                        raw.Add(new(l.Account, TradeTypes.Excise, im.ExciseTax, "Thuế TTĐB hàng nhập khẩu", l.JobId));
                        raw.Add(new(l.Account, TradeTypes.EnvTax, im.EnvTax, "Thuế bảo vệ môi trường hàng nhập khẩu", l.JobId));
                        raw.Add(new(TradeTypes.VatInput, TradeTypes.ImportVat, l.VatVnd, "Thuế GTGT hàng nhập khẩu", l.JobId));
                    }
                    else raw.Add(new(TradeTypes.VatInput, header, l.VatVnd, "Thuế GTGT được khấu trừ", l.JobId, l.VatAmount));
                    break;
                case TradeKind.PurchaseReturn:
                    raw.Add(new(header, l.InvAcc, l.NetVnd, "Trả lại hàng mua", l.JobId, l.Net));
                    raw.Add(new(header, TradeTypes.VatInput, l.VatVnd, "Giảm thuế GTGT được khấu trừ", l.JobId, l.VatAmount));
                    // Giá trị kho xuất trả (giá nhập thực tế: lô, nhập trước xuất trước, dòng hoá đơn gốc) khác tiền được giảm nợ:
                    // chênh lệch vào giá vốn.
                    if (l.IsStock && l.CostAmount != l.NetVnd)
                        raw.Add(l.CostAmount > l.NetVnd
                            ? new(l.Item.CogsAcc, l.InvAcc, l.CostAmount - l.NetVnd, "Chênh lệch giá trị hàng trả lại", l.JobId)
                            : new(l.InvAcc, l.Item.CogsAcc, l.NetVnd - l.CostAmount, "Chênh lệch giá trị hàng trả lại", l.JobId));
                    break;
                case TradeKind.StockIn:
                    raw.Add(new(l.InvAcc, header, l.Amount, "Nhập kho", l.JobId, l.Amount));
                    break;
                case TradeKind.StockOut:
                    raw.Add(new(header, l.InvAcc, l.CostAmount, "Xuất kho", l.JobId));
                    break;
                case TradeKind.Transfer:
                    // Chuyển kho cùng TK: không hạch toán; khác TK (gửi hàng cho đại lý 157, nhận lại…): Nợ TK kho nhận / Có TK kho xuất theo giá xuất.
                    if (l.IsStock && l.InvAcc != l.ToInvAcc)
                        raw.Add(new(l.ToInvAcc, l.InvAcc, l.CostAmount, l.ToWarehouseAccount is not null ? "Chuyển hàng gửi bán" : "Nhận lại hàng gửi bán", l.JobId));
                    break;
                case TradeKind.PurchaseCost:
                    break; // chi phí mua về sau: hạch toán theo chi phí bên dưới
            }
            if (l.StatCodeId is not null || l.ExpenseItemId is not null)
                for (var k = first; k < raw.Count; k++) raw[k] = raw[k] with { StatCodeId = l.StatCodeId, ExpenseItemId = l.ExpenseItemId };
        }

        // Chi phí mua: Nợ TK kho của dòng / Có TK chi phí (đối tượng riêng của chi phí). Chi phí ngoại tệ: nguyên tệ chia theo phần VND từng bút toán
        // (cộng đúng bằng nguyên tệ của chi phí — công nợ nhà cung cấp theo nguyên tệ khớp hoá đơn).
        if (costs is not null && allocation is not null)
            for (var c = 0; c < costs.Count; c++)
            {
                var parts = new List<decimal>();
                for (var i = 0; i < list.Count; i++)
                {
                    var e = expensed?[c][i] ?? 0;
                    parts.Add(allocation[c][i] - e);
                    parts.Add(e);
                }
                var fc = SplitFc(costs[c].AmountFc, parts, fcDecimals);
                for (var i = 0; i < list.Count; i++)
                {
                    var e = expensed?[c][i] ?? 0;
                    var desc = costs[c].Description ?? "Chi phí mua hàng";
                    raw.Add(new(list[i].Account, costs[c].Account, allocation[c][i] - e, desc, list[i].JobId, fc[2 * i], costs[c].PartnerId, StatCodeId: list[i].StatCodeId, ExpenseItemId: list[i].ExpenseItemId));
                    if (e != 0) raw.Add(new(list[i].Item.CogsAcc, costs[c].Account, e, desc + " (hàng đã bán)", list[i].JobId, fc[2 * i + 1], costs[c].PartnerId, StatCodeId: list[i].StatCodeId, ExpenseItemId: list[i].ExpenseItemId));
                }
            }
        // Thuế GTGT đầu vào của chi phí mua (hoá đơn riêng của chi phí): Nợ 1331 / Có TK của chi phí, kèm thuế suất + giá chưa thuế.
        if (costs is not null)
            foreach (var c in costs.Where(c => c.VatAmount != 0))
                raw.Add(new(TradeTypes.VatInput, c.Account, c.VatAmount, "Thuế GTGT của chi phí mua", null, c.VatAmountFc, c.PartnerId, c.VatRate, c.Amount));

        // Bút toán số âm (giảm giá hàng mua — chi phí mua âm) ghi đảo chiều với số dương.
        raw = raw.Select(p => p.Amount < 0 || (p.Amount == 0 && p.AmountFc < 0)
            ? p with { Debit = p.Credit, Credit = p.Debit, Amount = -p.Amount, AmountFc = -p.AmountFc, VatBase = -p.VatBase }
            : p).ToList();
        return raw
            .Where(p => (p.Amount != 0 || p.AmountFc != 0) && p.Debit != p.Credit)
            .GroupBy(p => (p.Debit, p.Credit, p.JobId, p.PartnerId, p.VatRate, p.StatCodeId, p.ExpenseItemId))
            .Select(g => new Posting(g.Key.Debit, g.Key.Credit, g.Sum(p => p.Amount), g.First().Description, g.Key.JobId,
                g.Sum(p => p.AmountFc), g.Key.PartnerId, g.Key.VatRate, g.Sum(p => p.VatBase), g.Key.StatCodeId, g.Key.ExpenseItemId))
            .ToList();
    }

    /// <summary>
    /// Giá trị của <paramref name="units"/> đơn vị đầu tiên lấy lần lượt từ các lớp (lô) — phần lẻ của lớp tính theo đơn giá lớp.
    /// Vượt quá tổng các lớp: phần vượt lấy đơn giá lớp cuối (không có lớp: giá dự phòng).
    /// </summary>
    public static decimal CumulativeValue(IReadOnlyList<CostLayer> layers, decimal units, decimal fallbackUnit)
    {
        decimal value = 0, left = units;
        foreach (var l in layers)
        {
            if (left <= 0) break;
            if (l.Quantity <= 0) continue;
            if (left >= l.Quantity) { value += l.Value; left -= l.Quantity; }
            else { value += Money(l.Value * left / l.Quantity); left = 0; }
        }
        if (left > 0)
        {
            var last = layers.LastOrDefault(l => l.Quantity > 0);
            value += Money(left * (last is null ? fallbackUnit : last.Value / last.Quantity));
        }
        return value;
    }

    /// <summary>
    /// Giá trị xuất theo nhập trước xuất trước (cũng dùng cho một lô đích danh):
    /// đã xuất trước đó <paramref name="consumedBefore"/> đơn vị, nay xuất <paramref name="qty"/> → hiệu giá trị luỹ kế,
    /// nên cộng dồn các lần xuất luôn đúng bằng giá trị các lớp (không lệch số lẻ).
    /// </summary>
    public static decimal FifoCost(IReadOnlyList<CostLayer> layers, decimal consumedBefore, decimal qty, decimal fallbackUnit)
        => CumulativeValue(layers, consumedBefore + qty, fallbackUnit) - CumulativeValue(layers, consumedBefore, fallbackUnit);

    /// <summary>
    /// Phần chi phí mua về sau vào thẳng giá vốn: với mỗi dòng, tỷ lệ số lượng đã xuất trước chứng từ chi phí
    /// (<paramref name="soldShare"/>, 0..1) nhân phần phân bổ của từng chi phí. Trả về [chi phí][dòng].
    /// </summary>
    public static decimal[][] ExpensedPart(decimal[][] allocation, IReadOnlyList<decimal> soldShare)
        => allocation.Select(row => row.Select((a, i) =>
        {
            var s = Math.Clamp(soldShare[i], 0, 1);
            return s >= 1 ? a : Money(a * s);
        }).ToArray()).ToArray();

    /// <summary>
    /// Các lớp giá của một lô (dòng nhập) có chi phí mua về sau: chi phí (phần vào kho) chỉ rải cho các đơn vị còn trong kho lúc có chi phí —
    /// sau số đã xuất ở đầu lô (<c>SoldAt</c>) và trước phần cuối lô đã trả lại nhà cung cấp theo dòng gốc (<c>Returned</c>, nhập trước xuất
    /// trước). Đơn vị đã xuất / đã trả lại trước đó giữ giá cũ (phần chi phí của chúng đã vào giá vốn).
    /// Giá trị luỹ kế tại các điểm chia làm tròn đồng rồi lấy hiệu, nên tổng các lớp đúng bằng giá trị lô + chi phí.
    /// </summary>
    public static List<CostLayer> LotLayers(decimal qty, decimal value, IEnumerable<(decimal SoldAt, decimal Value, decimal Returned)> extras)
    {
        if (qty <= 0) return [new CostLayer(qty, value + extras.Sum(e => e.Value))];
        var ex = extras.Where(e => e.Value != 0).Select(e =>
        {
            var start = Math.Clamp(e.SoldAt, 0, qty);
            var end = qty - Math.Clamp(e.Returned, 0, qty);
            // Chi phí đến khi lô không còn hàng (phần vào kho thường bằng 0): At(qty) vẫn cộng đủ, lớp cuối nhận — không mất giá trị.
            return end <= start ? (Start: qty, End: qty, e.Value) : (Start: start, End: end, e.Value);
        }).ToList();
        if (ex.Count == 0) return [new CostLayer(qty, value)];
        static decimal Part((decimal Start, decimal End, decimal Value) e, decimal x)
            => x <= e.Start ? 0 : x >= e.End ? e.Value : e.Value * (x - e.Start) / (e.End - e.Start);
        decimal At(decimal x) => x >= qty ? value + ex.Sum(e => e.Value) : Money(value * x / qty + ex.Sum(e => Part(e, x)));
        var points = ex.SelectMany(e => new[] { e.Start, e.End }).Where(p => p > 0 && p < qty).Append(0).Append(qty).Distinct().Order().ToList();
        var layers = new List<CostLayer>();
        for (var k = 0; k + 1 < points.Count; k++)
            layers.Add(new CostLayer(points[k + 1] - points[k], At(points[k + 1]) - At(points[k])));
        return layers;
    }

    /// <summary>
    /// Chọn giá từ bảng giá: bảng riêng của đối tượng trước, rồi bảng theo kênh / khu vực / loại điểm bán (khớp nhiều điều kiện hơn trước), rồi bảng chung; trong cùng nhóm lấy mức số lượng tối thiểu
    /// lớn nhất không vượt số lượng; cùng mức thì bảng có ngày hiệu lực mới hơn. Không có → null.
    /// </summary>
    public static PriceCandidate? PickPrice(IEnumerable<PriceCandidate> candidates, int? partnerId, decimal quantity)
        => candidates
            .Where(c => (c.PartnerId is null || c.PartnerId == partnerId) && c.MinQty <= Math.Max(quantity, 0))
            .OrderByDescending(c => c.PartnerId is not null)
            .ThenByDescending(c => c.Spec)
            .ThenByDescending(c => c.MinQty)
            .ThenByDescending(c => c.ValidFrom ?? DateTime.MinValue)
            .ThenByDescending(c => c.ListId)
            .FirstOrDefault();

    /// <summary>Giá trị xuất theo giá bình quân; hết hàng thì lấy trọn giá trị còn lại để không lệch số lẻ.</summary>
    public static decimal CostOf(decimal qty, decimal avgCost, decimal stockQty, decimal stockValue)
    {
        if (stockQty > 0 && qty >= stockQty) return stockValue;
        return Money(qty * avgCost);
    }

    /// <summary>
    /// Bỏ <paramref name="qty"/> đơn vị ở cuối lô (hàng trả lại nhà cung cấp theo dòng nhập gốc lấy phần cuối của lô).
    /// Giá trị phần còn lại = giá trị luỹ kế đến (tổng − qty) nên cộng với <see cref="TailCost"/> luôn khớp giá trị lô.
    /// </summary>
    public static List<CostLayer> DropTail(IReadOnlyList<CostLayer> layers, decimal qty)
    {
        if (qty <= 0) return [.. layers];
        var keep = layers.Sum(l => Math.Max(l.Quantity, 0)) - qty;
        var result = new List<CostLayer>();
        decimal cum = 0, cumValue = 0;
        foreach (var l in layers)
        {
            if (keep <= cum || l.Quantity <= 0) break;
            var take = Math.Min(l.Quantity, keep - cum);
            var v = take == l.Quantity ? l.Value : CumulativeValue(layers, cum + take, 0) - cumValue;
            result.Add(new CostLayer(take, v));
            cum += take;
            cumValue += v;
        }
        return result;
    }

    /// <summary>Giá trị <paramref name="qty"/> đơn vị cuối lô khi đã trả lại trước đó <paramref name="returnedBefore"/> đơn vị cuối.</summary>
    public static decimal TailCost(IReadOnlyList<CostLayer> lot, decimal returnedBefore, decimal qty)
    {
        var total = lot.Sum(l => Math.Max(l.Quantity, 0));
        var unit = total > 0 ? lot.Sum(l => l.Value) / total : 0;
        return CumulativeValue(lot, total - returnedBefore, unit) - CumulativeValue(lot, Math.Max(0, total - returnedBefore - qty), unit);
    }

    /// <summary>
    /// Bình quân cả tháng theo từng kho: (tồn đầu + nhập trong tháng + hàng chuyển kho đến × đơn giá kho đi) / số lượng.
    /// Chuyển kho qua lại giữa các kho làm đơn giá phụ thuộc lẫn nhau → lặp tới khi ổn định (tối đa 200 vòng).
    /// </summary>
    /// <param name="baseRows">(mặt hàng, kho) → số lượng, giá trị chưa gồm chuyển kho đến trong tháng.</param>
    /// <param name="transfers">Chuyển kho trong tháng: mặt hàng, kho đi, kho đến, số lượng.</param>
    public static Dictionary<(int Item, int Wh), decimal> MonthlyAverages(
        IReadOnlyDictionary<(int Item, int Wh), (decimal Qty, decimal Value)> baseRows,
        IReadOnlyList<(int Item, int From, int To, decimal Qty)> transfers,
        IReadOnlyDictionary<int, decimal> fallback)
    {
        var keys = baseRows.Keys.Concat(transfers.Select(x => (x.Item, x.To))).Concat(transfers.Select(x => (x.Item, x.From))).Distinct().ToList();
        decimal Fb(int item) => fallback.GetValueOrDefault(item);
        var avg = keys.ToDictionary(k => k, k => baseRows.TryGetValue(k, out var b) ? AverageCost(b.Qty, b.Value, Fb(k.Item)) : Fb(k.Item));
        var incoming = transfers.GroupBy(x => (x.Item, x.To)).ToDictionary(g => g.Key, g => g.ToList());
        for (var round = 0; round < 200; round++)
        {
            var changed = false;
            foreach (var k in keys)
            {
                if (!incoming.TryGetValue(k, out var ins)) continue;
                var b = baseRows.GetValueOrDefault(k);
                var q = b.Qty + ins.Sum(x => x.Qty);
                var v = b.Value + ins.Sum(x => x.Qty * avg[(x.Item, x.From)]);
                var next = AverageCost(q, v, Fb(k.Item));
                if (next != avg[k]) { avg[k] = next; changed = true; }
            }
            if (!changed) break;
        }
        return avg;
    }

    /// <summary>Đơn giá bình quân; số lượng không dương thì dùng giá dự phòng (giá mua khai báo).</summary>
    public static decimal AverageCost(decimal qty, decimal value, decimal fallback)
        => qty > 0 ? decimal.Round(value / qty, 4, MidpointRounding.AwayFromZero) : fallback;

    private static string? Pick(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
