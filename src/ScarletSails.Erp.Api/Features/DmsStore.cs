using System.Data;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Tuỳ chọn bán hàng hiện trường của đơn vị (310); chưa lưu thì theo mặc định của bảng.</summary>
public sealed class DmsSettings
{
    public int CheckinRadiusM { get; set; } = 200;
    public bool RadiusBlock { get; set; }
    public bool PhotoRequired { get; set; }
    public TimeSpan WorkFrom { get; set; } = new(6, 0, 0);
    public TimeSpan WorkTo { get; set; } = new(20, 0, 0);
    public string CashAccount { get; set; } = "1111";
    public int? WarehouseId { get; set; }
    public int DeliveryDays { get; set; } = 1;
    public int? RetentionDays { get; set; }
    public bool PriceRequest { get; set; } = true;
    public decimal PriceTolerance { get; set; }
    /// <summary>Giao hàng (318): phải có ảnh trước khi xác nhận.</summary>
    public bool DeliveryPhoto { get; set; }
}

/// <param name="Price">Giá đề nghị (317): đơn giá cuối trước thuế theo đơn vị của dòng — thay bảng giá, dòng không cộng chiết khấu / khuyến mại.</param>
public sealed record DmsLineInput(int ItemId, decimal Quantity, string? Uom = null, decimal? Price = null, string? Reason = null);

/// <summary>Giá đề nghị của một dòng: giá quy định (sau chiết khấu / khuyến mại, trước thuế, theo đơn vị của dòng) và giá nhân viên đề nghị.</summary>
public sealed record DmsPriceAsk(decimal ListPrice, decimal Price, string Reason);

/// <summary>Dòng đơn tính ở máy chủ: giá theo bảng giá (hoặc giá bán của mặt hàng), khuyến mại tự áp, hàng tặng giá 0.</summary>
public sealed record DmsPricedLine(int ItemId, string Code, string Name, string Unit, decimal Quantity, decimal UnitPrice, decimal Amount, decimal? DiscountRate,
    decimal Discount, decimal? VatRate, decimal Vat, int? PromotionId, bool Gift, string? PriceList, string? Uom, decimal? UomQuantity, decimal? UomPrice, DmsPriceAsk? Ask = null);

public sealed record DmsPricing(List<DmsPricedLine> Lines, List<object> Applied, decimal Goods, decimal Discount, decimal Vat, decimal Total, List<object>? Stopped = null);

/// <summary>
/// Bán hàng hiện trường (310), phần dùng chung giữa văn phòng và điện thoại: tuỳ chọn, phạm vi theo khu vực (người phụ trách thấy khu vực mình và khu vực con),
/// điểm bán trong tuyến của nhân viên, tính giá / khuyến mại cho đơn, lập đơn đặt hàng bán theo quy trình hiện có, phiếu thu nháp, lưu ảnh.
/// </summary>
public static class DmsStore
{
    public static async Task<DmsSettings> SettingsAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
        => await conn.QuerySingleOrDefaultAsync<DmsSettings>("""
               select checkin_radius_m as "CheckinRadiusM", radius_block as "RadiusBlock", photo_required as "PhotoRequired", work_from::interval as "WorkFrom",
                      work_to::interval as "WorkTo", cash_account as "CashAccount", warehouse_id as "WarehouseId", delivery_days as "DeliveryDays", retention_days as "RetentionDays",
                      price_request as "PriceRequest", price_tolerance as "PriceTolerance", delivery_photo as "DeliveryPhoto"
               from dms_settings where company_id = @companyId
               """, new { companyId }, tx) ?? new DmsSettings();

    public static string? Cut(string? s, int max) => s is null || s.Length <= max ? s : s[..(max - 1)] + "…";

    public static string? Clean(string? s, int max, string label)
    {
        s = string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        return s?.Length > max ? throw new ErpException($"{label} tối đa {max} ký tự.") : s;
    }

    /// <summary>Khu vực người dùng được xem / duyệt: null = mọi khu vực (quyền thiết lập); còn lại = khu vực mình phụ trách và khu vực con.</summary>
    public static async Task<int[]?> VisibleAreasAsync(HttpContext ctx, IDbConnection conn, IDbTransaction? tx = null)
    {
        if (ctx.User.HasPerm(Perm.DmsManage)) return null;
        return (await conn.QueryAsync<int>("""
            with recursive a as (
                select id from dms_areas where company_id = @c and supervisor_user_id = @u
                union select d.id from dms_areas d join a on d.parent_id = a.id
            ) select id from a
            """, new { c = ctx.CompanyId(), u = ctx.UserId() }, tx)).ToArray();
    }

    /// <summary>Người dùng có được duyệt / xem dữ liệu thuộc khu vực này không (không có khu vực: chỉ người thiết lập).</summary>
    public static async Task EnsureAreaAsync(HttpContext ctx, IDbConnection conn, IDbTransaction? tx, int? areaId)
    {
        var areas = await VisibleAreasAsync(ctx, conn, tx);
        if (areas is null) return;
        if (areaId is not int a || !areas.Contains(a))
            throw new ErpException("Bạn không phụ trách khu vực này — người thiết lập bán hàng hiện trường hoặc người phụ trách khu vực mới làm được.", 403);
    }

    /// <summary>
    /// Ảnh lần ghé / đề xuất / điểm bán (đính kèm): người chỉ có quyền xem chỉ mở được của khu vực mình phụ trách — khu vực của điểm bán hoặc của tuyến.
    /// Không tìm thấy thì để phần đính kèm báo 404.
    /// </summary>
    public static async Task EnsureOwnerAreaAsync(HttpContext ctx, IDbConnection conn, IDbTransaction? tx, string column, long id)
    {
        var areas = await VisibleAreasAsync(ctx, conn, tx);
        if (areas is null) return;
        var sql = column == "dms_outlet_id"
            ? "select o.area_id, null::int from dms_outlets o where o.partner_id = @id and o.company_id = @c"
            : column == "dms_delivery_id"
            ? "select o.area_id, null::int from dms_deliveries d join vouchers v on v.id = d.voucher_id left join dms_outlets o on o.partner_id = v.partner_id where d.id = @id and d.company_id = @c"
            : column == "dms_visit_id"
            ? "select o.area_id, r.area_id from dms_visits v left join dms_outlets o on o.partner_id = v.partner_id left join dms_routes r on r.id = v.route_id where v.id = @id and v.company_id = @c"
            : "select q.area_id, r.area_id from dms_outlet_requests q left join dms_routes r on r.id = q.route_id where q.id = @id and q.company_id = @c";
        var hit = await conn.QuerySingleOrDefaultAsync<(int? A1, int? A2)?>(sql, new { id, c = ctx.CompanyId() }, tx);
        if (hit is not { } h) return;
        if (!(h.A1 is int a1 && areas.Contains(a1)) && !(h.A2 is int a2 && areas.Contains(a2)))
            throw new ErpException("Bạn không phụ trách khu vực của lần ghé / đề xuất / điểm bán / lần giao này.", 403);
    }

    /// <summary>Tuyến đang dùng của nhân viên chứa điểm bán (thứ tự: tuyến có lịch ghé hôm nay trước).</summary>
    public sealed record RouteHit(int RouteId, int? SalespersonId, int? WarehouseId, int? AreaId, bool Planned);

    public static async Task<List<RouteHit>> MyRoutesForAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int userId, int partnerId, DateTime day)
    {
        var rows = await conn.QueryAsync<(int RouteId, int? SalespersonId, int? WarehouseId, int? AreaId, int Weekday, string Freq)>("""
            select r.id, r.salesperson_id, r.warehouse_id, r.area_id, ro.weekday, ro.freq
            from dms_routes r join dms_route_outlets ro on ro.route_id = r.id
            where r.company_id = @companyId and r.user_id = @userId and r.is_active and ro.partner_id = @partnerId
            order by r.code
            """, new { companyId, userId, partnerId }, tx);
        return rows.GroupBy(r => r.RouteId)
            .Select(g => new RouteHit(g.Key, g.First().SalespersonId, g.First().WarehouseId, g.First().AreaId, g.Any(x => DmsRules.PlannedOn(day, x.Weekday, x.Freq))))
            .OrderByDescending(r => r.Planned).ToList();
    }

    /// <summary>Lần ghé của nhân viên theo mã thao tác của điện thoại (khoá dòng).</summary>
    public sealed class Visit
    {
        public long Id { get; set; }
        public int PartnerId { get; set; }
        public int? RouteId { get; set; }
        public DateTime VisitDate { get; set; }
        public DateTime CheckinAt { get; set; }
        public DateTime? CheckoutAt { get; set; }
        public int? OrderId { get; set; }
        public int? NppOrderId { get; set; }
        public Guid? OrderClientId { get; set; }
        public string PartnerName { get; set; } = "";
    }

    public static async Task<Visit> MyVisitAsync(IDbConnection conn, IDbTransaction tx, int companyId, int userId, Guid clientId)
        => await conn.QuerySingleOrDefaultAsync<Visit>("""
               select v.id as "Id", v.partner_id as "PartnerId", v.route_id as "RouteId", v.visit_date::timestamp as "VisitDate", v.checkin_at as "CheckinAt",
                      v.checkout_at as "CheckoutAt", v.order_id as "OrderId", v.npp_order_id as "NppOrderId", v.order_client_id as "OrderClientId",
                      p.name as "PartnerName"
               from dms_visits v join partners p on p.id = v.partner_id
               where v.client_id = @clientId and v.company_id = @companyId and v.user_id = @userId for update of v
               """, new { clientId, companyId, userId }, tx)
           ?? throw new ErpException("Không tìm thấy lần ghé (có thể lần vào điểm chưa gửi được) — gửi lại các thao tác chờ hoặc vào điểm lại.", 404);

    /// <summary>
    /// Giá cho các dòng đơn của khách: bảng giá bán VND theo khách / chung (số lượng tối thiểu theo đơn vị cơ bản), không có thì giá bán của mặt hàng;
    /// chiết khấu của bảng giá; khuyến mại đang hiệu lực (nhóm khách, mặt hàng / nhóm hàng) thay chiết khấu của dòng được khuyến mại; hàng tặng thêm dòng giá 0.
    /// Đơn vị quy đổi: số lượng × hệ số ra đơn vị cơ bản, đơn giá theo đơn vị = giá cơ bản × hệ số.
    /// </summary>
    public static async Task<DmsPricing> PriceAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int partnerId, DateTime date, IReadOnlyList<DmsLineInput> input)
    {
        if (input.Count == 0) throw new ErpException("Đơn chưa có mặt hàng.");
        if (input.Count > 200) throw new ErpException("Một đơn tối đa 200 dòng.");
        // Giá đề nghị: giá quy định lấy từ lần tính không có đề nghị; trùng giá quy định thì coi như không đề nghị.
        var asks = new Dictionary<int, DmsPriceAsk>();
        if (input.Any(l => l.Price is not null))
        {
            var std = await PriceAsync(conn, tx, companyId, partnerId, date, input.Select(l => l with { Price = null, Reason = null }).ToList());
            for (var i = 0; i < input.Count; i++)
            {
                if (input[i].Price is not decimal ask) continue;
                var row = $"Dòng {i + 1} ({std.Lines[i].Code})";
                if (ask <= 0 || ask > 1_000_000_000_000m || decimal.Round(ask, 2) != ask) throw new ErpException($"{row}: giá đề nghị phải lớn hơn 0, tối đa 2 số lẻ.");
                var sl = std.Lines[i];
                var list = decimal.Round((sl.Amount - sl.Discount) / (sl.UomQuantity ?? sl.Quantity), 2, MidpointRounding.AwayFromZero);
                if (ask == list) continue;
                asks[i] = new(list, ask, Clean(input[i].Reason, 300, "Lý do") ?? throw new ErpException($"{row}: nhập lý do đề nghị giá."));
            }
            if (asks.Count == 0) return std;
        }
        var ids = input.Select(l => l.ItemId).Distinct().ToArray();
        var items = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit, decimal? SalePrice, decimal? VatRate, int? GroupId, bool IsActive, string ItemType)>("""
            select id, code, name, unit, sale_price, vat_rate, group_id, is_active, item_type from items where company_id = @companyId and id = any(@ids)
            """, new { companyId, ids }, tx)).ToDictionary(x => x.Id);
        var units = (await conn.QueryAsync<(int ItemId, string Unit, decimal Factor)>(
            "select item_id, unit, factor from item_units where company_id = @companyId and item_id = any(@ids)", new { companyId, ids }, tx))
            .ToDictionary(x => (x.ItemId, x.Unit.ToLowerInvariant()), x => (x.Unit, x.Factor));
        var lines = new List<(int ItemId, decimal BaseQty, string? Uom, decimal? UomQty, decimal Factor)>();
        for (var i = 0; i < input.Count; i++)
        {
            var l = input[i];
            var row = $"Dòng {i + 1}";
            if (!items.TryGetValue(l.ItemId, out var it)) throw new ErpException($"{row}: mặt hàng không thuộc đơn vị.");
            if (!it.IsActive) throw new ErpException($"{row}: mặt hàng {it.Code} đã ngừng sử dụng.");
            if (l.Quantity <= 0 || decimal.Round(l.Quantity, 3) != l.Quantity) throw new ErpException($"{row}: số lượng phải lớn hơn 0, tối đa 3 số lẻ.");
            var uom = string.IsNullOrWhiteSpace(l.Uom) || string.Equals(l.Uom.Trim(), it.Unit, StringComparison.OrdinalIgnoreCase) ? null : l.Uom.Trim();
            if (uom is null) { lines.Add((l.ItemId, l.Quantity, null, null, 1)); continue; }
            if (!units.TryGetValue((l.ItemId, uom.ToLowerInvariant()), out var u)) throw new ErpException($"{row}: {it.Code} không có đơn vị {uom}.");
            var baseQty = l.Quantity * u.Factor;
            if (decimal.Round(baseQty, 3) != baseQty) throw new ErpException($"{row}: số lượng quy đổi quá 3 số lẻ, nhập theo {it.Unit}.");
            lines.Add((l.ItemId, baseQty, u.Unit, l.Quantity, u.Factor));
        }
        // Bảng giá riêng của khách → theo kênh / khu vực / loại điểm bán (312) → chung.
        var cands = (await conn.QueryAsync<(int ItemId, int ListId, string ListCode, int? PartnerId, DateTime? ValidFrom, decimal MinQty, decimal Price, decimal DiscountRate, int Spec)>($"""
            {PromotionStore.TargetCte}
            select x.item_id, l.id, l.code, l.partner_id, l.valid_from::timestamp, x.min_qty, x.price, x.discount_rate, {PromotionStore.TargetSpec("l")}
            from price_list_items x join price_lists l on l.id = x.price_list_id left join ctx on true
            where l.company_id = @companyId and l.is_active and l.side = 'sale' and l.currency = 'VND'
              and (l.partner_id is null or l.partner_id = @partnerId) and {PromotionStore.TargetMatch("l")}
              and (l.valid_from is null or l.valid_from <= @date::date) and (l.valid_to is null or l.valid_to >= @date::date)
              and x.item_id = any(@ids)
            """, new { companyId, partnerId, date = date.Date, ids }, tx))
            .ToLookup(r => r.ItemId, r => new PriceCandidate(r.ListId, r.ListCode, r.PartnerId, r.ValidFrom, r.MinQty, r.Price, r.DiscountRate, r.Spec));
        var priced = lines.Select((l, k) =>
        {
            if (asks.TryGetValue(k, out var a)) return (l, Price: l.Uom is null ? a.Price : decimal.Round(a.Price / l.Factor, 2, MidpointRounding.AwayFromZero), Disc: (decimal?)null, List: (string?)null);
            var best = TradeRules.PickPrice(cands[l.ItemId], partnerId, l.BaseQty);
            return (l, Price: best?.Price ?? items[l.ItemId].SalePrice ?? 0, Disc: best?.DiscountRate is > 0 ? best.DiscountRate : (decimal?)null, List: best?.ListCode);
        }).ToList();

        // Chương trình theo nhóm khách, kênh / khu vực / loại điểm bán của điểm bán, ngân sách còn lại (312); lập đơn (có giao dịch) thì khoá chương trình có ngân sách.
        var promos = await PromotionStore.CandidatesAsync(conn, tx, companyId, partnerId, date, lockBudget: tx is not null);
        var noPromo = await PromotionStore.NoPromotionItemsAsync(conn, tx, companyId, ids);
        var promo = PromotionRules.Apply(promos, priced.Select((p, k) => new PromotionRules.Line(k, p.l.ItemId, items[p.l.ItemId].GroupId, p.l.BaseQty, p.Price,
            noPromo.Contains(p.l.ItemId) || asks.ContainsKey(k))).ToList());
        var discByIndex = promo.Discounts.ToDictionary(d => d.Index);

        static decimal M(decimal v) => decimal.Round(v, 0, MidpointRounding.AwayFromZero);
        var result = new List<DmsPricedLine>();
        for (var k = 0; k < priced.Count; k++)
        {
            var (l, price, listDisc, list) = priced[k];
            var it = items[l.ItemId];
            var uomPrice = l.Uom is null ? (decimal?)null : asks.TryGetValue(k, out var ask) ? ask.Price : decimal.Round(price * l.Factor, 2, MidpointRounding.AwayFromZero);
            var amount = l.Uom is null ? M(l.BaseQty * price) : M(l.UomQty!.Value * uomPrice!.Value);
            decimal? rate = listDisc;
            int? promoId = null;
            decimal disc;
            if (discByIndex.TryGetValue(k, out var pd))
            {
                promoId = pd.PromotionId;
                rate = pd.Rate;
                disc = pd.Rate is decimal r ? M(amount * r / 100) : Math.Min(amount, M(pd.Amount ?? 0));
            }
            else disc = rate is decimal r ? M(amount * r / 100) : 0;
            var vat = it.VatRate is decimal v && v > 0 ? M((amount - disc) * v / 100) : 0;
            result.Add(new(l.ItemId, it.Code, it.Name, it.Unit, l.BaseQty, price, amount, rate, disc, it.VatRate, vat, promoId, false, list, l.Uom, l.UomQty, uomPrice, asks.GetValueOrDefault(k)));
        }
        if (promo.Gifts.Count > 0)
        {
            var giftIds = promo.Gifts.Select(g => g.ItemId).Distinct().ToArray();
            var gi = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit, decimal? VatRate)>(
                "select id, code, name, unit, vat_rate from items where company_id = @companyId and id = any(@giftIds)", new { companyId, giftIds }, tx)).ToDictionary(x => x.Id);
            foreach (var g in promo.Gifts)
                if (gi.TryGetValue(g.ItemId, out var x))
                    result.Add(new(g.ItemId, x.Code, x.Name, x.Unit, g.Quantity, 0, 0, null, 0, x.VatRate, 0, g.PromotionId, true, null, null, null, null));
        }
        var goods = result.Sum(x => x.Amount);
        var discount = result.Sum(x => x.Discount);
        var vatSum = result.Sum(x => x.Vat);
        return new(result, promo.Applied.Select(PromotionStore.Json).ToList(), goods, discount, vatSum, goods - discount + vatSum, promo.Stopped.Select(PromotionStore.Json).ToList());
    }

    public sealed record OrderResult(int OrderId, string OrderNo, decimal Total, string Status, string? Hold, long? ApprovalRequestId);

    /// <summary>
    /// Lập đơn đặt hàng bán từ điểm bán: giá / khuyến mại tính ở máy chủ, nhân viên bán hàng và kho xuất theo tuyến (trống: theo tuỳ chọn).
    /// Lưu đơn đang thực hiện; vượt hạn mức nợ (chế độ chặn) thì để nháp kèm lý do — văn phòng duyệt vượt rồi chuyển. Đơn thuộc quy trình phê duyệt thì gửi duyệt ngay.
    /// </summary>
    public static async Task<OrderResult> CreateOrderAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, string userName,
        Visit v, RouteHit? route, DmsSettings s, IReadOnlyList<DmsLineInput> input, DateTime? deliveryDate, string? note)
    {
        if (!s.PriceRequest && input.Any(l => l.Price is not null)) throw new ErpException("Đơn vị không cho đề nghị giá khi đặt tại điểm bán.");
        var p = await PriceAsync(conn, tx, companyId, v.PartnerId, v.VisitDate, input);
        var delivery = (deliveryDate ?? v.VisitDate.AddDays(s.DeliveryDays)).Date;
        if (delivery < v.VisitDate.Date) throw new ErpException("Ngày giao không được trước ngày đặt.");
        if (delivery > v.VisitDate.Date.AddDays(90)) throw new ErpException("Ngày giao tối đa 90 ngày sau ngày đặt.");
        var wh = route?.WarehouseId ?? s.WarehouseId;
        var stat = await conn.ExecuteScalarAsync<int?>("""
            select coalesce(o.channel_id, a.stat_code_id) from dms_outlets o left join dms_areas a on a.id = o.area_id where o.partner_id = @pid
            """, new { pid = v.PartnerId }, tx);
        var lines = p.Lines.Select(l => new OrderLineInput(l.ItemId, null, l.Uom is null ? l.Quantity : 0, l.UnitPrice, l.DiscountRate,
            l.DiscountRate is null && l.Discount > 0 ? l.Discount : null, l.VatRate, l.PromotionId, stat, l.Uom, l.UomQuantity, l.UomPrice, WarehouseId: wh)).ToList();
        var desc = Clean($"Đặt tại điểm bán — {userName}{(string.IsNullOrWhiteSpace(note) ? "" : ": " + note.Trim())}", 500, "Ghi chú")!;
        OrderInput Make(string status) => new("SO", null, v.VisitDate, delivery, v.PartnerId, desc, status, lines, SalespersonId: route?.SalespersonId);
        string? hold = null;
        int orderId;
        var asked = p.Lines.Where(l => l.Ask is not null).ToList();
        var waiting = asked.Where(l => DmsRules.PriceNeedsApproval(l.Ask!.ListPrice, l.Ask.Price, s.PriceTolerance)).ToList();
        if (waiting.Count > 0)
        {
            // Chờ duyệt giá (317): đơn để nháp; hạn mức nợ, quy trình phê duyệt kiểm khi giá được duyệt.
            orderId = await TradeEndpoints.SaveOrderInTx(conn, tx, companyId, userId, null, Make("draft"));
            await SavePriceRequestAsync(conn, tx, companyId, userId, v, orderId, asked, "pending");
            var vi = System.Globalization.CultureInfo.GetCultureInfo("vi-VN");
            hold = Cut("Giá đề nghị chờ duyệt: " + string.Join("; ", waiting.Select(l => string.Create(vi, $"{l.Code} {l.Ask!.Price:#,0.##} ({(l.Ask.ListPrice > 0 ? $"quy định {l.Ask.ListPrice.ToString("#,0.##", vi)}" : "chưa có giá quy định")})"))) + ".", 500);
            var w = await conn.QuerySingleAsync<(string No, decimal Total, string Status)>("select order_no, total_amount, status from orders where id = @orderId", new { orderId }, tx);
            return new(orderId, w.No, w.Total, w.Status, hold, null);
        }
        await tx.SaveAsync("dms_order");
        try
        {
            orderId = await TradeEndpoints.SaveOrderInTx(conn, tx, companyId, userId, null, Make("open"));
        }
        catch (ErpException ex) when (ex.Status == 409)
        {
            // Vượt hạn mức nợ / nợ quá hạn: không chặn nhân viên tại điểm bán, để nháp cho văn phòng xử lý.
            await tx.RollbackAsync("dms_order");
            hold = ex.Message;
            orderId = await TradeEndpoints.SaveOrderInTx(conn, tx, companyId, userId, null, Make("draft"));
        }
        if (asked.Count > 0) await SavePriceRequestAsync(conn, tx, companyId, userId, v, orderId, asked, "auto");
        long? requestId = null;
        var d = await ApprovalEndpoints.LoadDocAsync(conn, tx, companyId, null, null, orderId: orderId);
        if (await ApprovalEndpoints.RuleForAsync(conn, tx, companyId, d) is int)
        {
            requestId = await ApprovalEndpoints.SubmitAsync(conn, tx, companyId, userId, d, "Đơn đặt tại điểm bán (bán hàng hiện trường)");
            hold = (hold is null ? "" : hold + " ") + "Đơn chờ duyệt theo quy trình phê duyệt.";
        }
        var o = await conn.QuerySingleAsync<(string No, decimal Total, string Status)>("select order_no, total_amount, status from orders where id = @orderId", new { orderId }, tx);
        return new(orderId, o.No, o.Total, o.Status, hold, requestId);
    }

    private static async Task SavePriceRequestAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, Visit v, int orderId, List<DmsPricedLine> asked, string status)
    {
        var id = await conn.ExecuteScalarAsync<int>("""
            insert into dms_price_requests(company_id, order_id, visit_id, user_id, partner_id, status) values (@companyId, @orderId, @Id, @userId, @PartnerId, @status) returning id
            """, new { companyId, orderId, v.Id, userId, v.PartnerId, status }, tx);
        for (var k = 0; k < asked.Count; k++)
            await conn.ExecuteAsync("""
                insert into dms_price_request_lines(request_id, line_no, item_id, quantity, uom, list_price, price, reason) values (@id, @n, @ItemId, @Qty, @Uom, @ListPrice, @Price, @Reason)
                """, new { id, n = k + 1, asked[k].ItemId, Qty = asked[k].UomQuantity ?? asked[k].Quantity, asked[k].Uom, asked[k].Ask!.ListPrice, asked[k].Ask!.Price, asked[k].Ask!.Reason }, tx);
    }

    /// <summary>
    /// Mở đơn nháp sau khi duyệt giá (317): vượt hạn mức nợ thì vẫn để nháp kèm lý do; đơn thuộc quy trình phê duyệt thì gửi duyệt (người gửi = nhân viên đặt).
    /// Trả lý do còn chờ (null = đơn đã mở, không phải duyệt gì thêm).
    /// </summary>
    public static async Task<(string? Hold, long? ApprovalRequestId)> OpenHeldOrderAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int orderId, int submitter)
    {
        var o = await conn.QuerySingleAsync<(int PartnerId, string No, string Status)>("select partner_id, order_no, status from orders where id = @orderId for update", new { orderId }, tx);
        if (o.Status != "draft") throw new ErpException($"Đơn {o.No} không còn ở trạng thái nháp.", 409);
        string? hold = null;
        await tx.SaveAsync("dms_open");
        try
        {
            await conn.ExecuteAsync("update orders set status = 'open', updated_by = @userId, updated_at = now() where id = @orderId", new { userId, orderId }, tx);
            var rest = (await CreditEndpoints.OpenOrdersAsync(conn, companyId, o.PartnerId, null, orderId, tx)).GetValueOrDefault(o.PartnerId);
            await CreditEndpoints.EnforceAsync(conn, tx, companyId, userId, false, false, o.PartnerId, rest, null, $"đơn bán {o.No}", orderId, rest);
        }
        catch (ErpException ex) when (ex.Status == 409)
        {
            await tx.RollbackAsync("dms_open");
            hold = ex.Message;
        }
        long? requestId = null;
        var d = await ApprovalEndpoints.LoadDocAsync(conn, tx, companyId, null, null, orderId: orderId);
        if (await ApprovalEndpoints.RuleForAsync(conn, tx, companyId, d) is int)
        {
            requestId = await ApprovalEndpoints.SubmitAsync(conn, tx, companyId, submitter, d, "Đơn đặt tại điểm bán, giá đề nghị đã duyệt (bán hàng hiện trường)");
            hold = (hold is null ? "" : hold + " ") + "Đơn chờ duyệt theo quy trình phê duyệt.";
        }
        return (hold, requestId);
    }

    /// <summary>Phiếu thu tiền mặt nháp (Nợ TK tiền mặt theo tuỳ chọn / Có 131 khách) — thủ quỹ ghi sổ khi nhân viên nộp tiền.</summary>
    public static async Task<long> CashReceiptAsync(NpgsqlConnection conn, NpgsqlTransaction tx, VoucherService vs, int companyId, int userId, string userName,
        DmsSettings s, int partnerId, DateTime date, decimal amount, string? note)
    {
        var desc = Clean($"Thu tiền tại điểm bán — {userName}{(string.IsNullOrWhiteSpace(note) ? "" : ": " + note.Trim())}", 500, "Ghi chú");
        return await vs.SaveInTxAsync(conn, tx, companyId, userId, new VoucherInput("PT", null, date.Date, date.Date, partnerId, null, null, null, desc, "VND", 1, null,
            s.CashAccount, 0, false, [new VoucherLineInput(s.CashAccount, "131", amount, desc, partnerId, null)]));
    }

    /// <summary>Ảnh từ điện thoại (base64, đã nén): chỉ ảnh JPEG / PNG / WebP, tối đa 3 MB; gửi lại cùng mã thao tác thì không lưu trùng.</summary>
    public static async Task<long> SavePhotoAsync(NpgsqlConnection conn, NpgsqlTransaction tx, AttachmentStore store, int companyId, int userId, string column, long ownerId,
        Guid clientId, string? fileName, string? data)
    {
        var done = await conn.ExecuteScalarAsync<long?>("select attachment_id from dms_photos where client_id = @clientId and company_id = @companyId", new { clientId, companyId }, tx);
        if (done is long a0) return a0;
        if (string.IsNullOrWhiteSpace(data)) throw new ErpException("Chưa có ảnh.");
        var b64 = data.Contains(',') ? data[(data.IndexOf(',') + 1)..] : data;
        byte[] content;
        try { content = Convert.FromBase64String(b64); } catch (FormatException) { throw new ErpException("Ảnh gửi lên không hợp lệ."); }
        if (content.Length > 3 * 1024 * 1024) throw new ErpException("Ảnh lớn hơn 3 MB — chụp lại với độ phân giải thấp hơn.");
        var name = AttachmentRules.SafeName(string.IsNullOrWhiteSpace(fileName) ? $"anh-{DateTime.UtcNow:yyyyMMddHHmmss}.jpg" : fileName);
        var kind = AttachmentRules.Detect(name, content);
        if (kind.Preview != "image") throw new ErpException("Chỉ nhận ảnh (JPEG, PNG, WebP).");
        var count = await conn.ExecuteScalarAsync<int>($"select count(*)::int from attachments where {column} = @ownerId", new { ownerId }, tx);
        if (count >= AttachmentRules.MaxPerVoucher) throw new ErpException(column == "dms_outlet_id"
            ? $"Điểm bán đã có {count} ảnh mặt tiền (tối đa {AttachmentRules.MaxPerVoucher}) — văn phòng xoá bớt ảnh cũ ở màn Điểm bán."
            : $"Mỗi lần ghé / đề xuất / giao hàng tối đa {AttachmentRules.MaxPerVoucher} ảnh.");
        var quota = await AttachmentEndpoints.QuotaAsync(conn, tx, companyId);
        if (AttachmentRules.QuotaError(quota.Used, content.Length, quota.QuotaMb, quota.Staged) is string over) throw new ErpException(over);
        var sha = AttachmentRules.Sha256(content);
        var aid = await conn.ExecuteScalarAsync<long>($"""
            insert into attachments(company_id, {column}, file_name, content_type, size_bytes, sha256, uploaded_by)
            values (@companyId, @ownerId, @name, @type, @size, @sha, @userId) returning id
            """, new { companyId, ownerId, name, type = kind.ContentType, size = content.Length, sha, userId }, tx);
        await store.SaveAsync(conn, tx, companyId, aid, sha, content);
        await conn.ExecuteAsync("insert into dms_photos(client_id, company_id, attachment_id) values (@clientId, @companyId, @aid)", new { clientId, companyId, aid }, tx);
        return aid;
    }

    /// <summary>
    /// Nhà phân phối của điểm bán (314): nhà phân phối đang dùng phụ trách khu vực gần nhất của điểm bán (chính khu vực, rồi khu vực cha…). Không có: đơn vị bán thẳng.
    /// </summary>
    public static async Task<(int Id, int PartnerId, string Name)?> DistributorForAsync(IDbConnection conn, IDbTransaction? tx, int partnerId)
        => await conn.QuerySingleOrDefaultAsync<(int Id, int PartnerId, string Name)?>("""
               with recursive up as (
                   select a.id, a.parent_id, 0 as depth from dms_outlets o join dms_areas a on a.id = o.area_id where o.partner_id = @partnerId
                   union all
                   select a.id, a.parent_id, up.depth + 1 from dms_areas a join up on a.id = up.parent_id where up.depth < 30)
               select d.id, d.partner_id, p.name from up join dms_distributor_areas da on da.area_id = up.id
               join dms_distributors d on d.id = da.distributor_id and d.is_active join partners p on p.id = d.partner_id
               where d.partner_id <> @partnerId
               order by up.depth limit 1
               """, new { partnerId }, tx);

    public sealed record NppOrderResult(int OrderId, string OrderNo, decimal Total, string Distributor);

    /// <summary>
    /// Đơn thứ cấp (314): đơn của điểm bán thuộc nhà phân phối — giá, khuyến mại (ngân sách khoá như đặt hàng) tính như đơn của đơn vị; không qua hạn mức nợ,
    /// quy trình duyệt, tồn kho của đơn vị (nhà phân phối giao từ kho của mình). Số đơn NPP + năm tháng + số thứ tự trong đơn vị.
    /// </summary>
    public static async Task<NppOrderResult> CreateNppOrderAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int? userId, int distributorId, string distributor,
        int partnerId, DateTime orderDate, DateTime? deliveryDate, int deliveryDays, IReadOnlyList<DmsLineInput> input, string? note)
    {
        var p = await PriceAsync(conn, tx, companyId, partnerId, orderDate, input);
        var delivery = (deliveryDate ?? orderDate.AddDays(deliveryDays)).Date;
        if (delivery < orderDate.Date) throw new ErpException("Ngày giao không được trước ngày đặt.");
        if (delivery > orderDate.Date.AddDays(90)) throw new ErpException("Ngày giao tối đa 90 ngày sau ngày đặt.");
        await conn.ExecuteAsync("select pg_advisory_xact_lock(314, @companyId)", new { companyId }, tx);
        var prefix = $"NPP{orderDate:yyMM}";
        var last = await conn.ExecuteScalarAsync<string?>("select max(order_no) from dms_npp_orders where company_id = @companyId and order_no like @like",
            new { companyId, like = prefix + "%" }, tx);
        var seq = last is not null && int.TryParse(last[prefix.Length..], out var n) ? n + 1 : 1;
        var no = $"{prefix}{seq:0000}";
        var id = await conn.ExecuteScalarAsync<int>("""
            insert into dms_npp_orders(company_id, distributor_id, order_no, order_date, delivery_date, partner_id, user_id, note, goods_amount, discount_amount, vat_amount, total_amount)
            values (@companyId, @distributorId, @no, @orderDate::date, @delivery::date, @partnerId, @userId, @note, @Goods, @Discount, @Vat, @Total) returning id
            """, new { companyId, distributorId, no, orderDate, delivery, partnerId, userId, note, p.Goods, p.Discount, p.Vat, p.Total }, tx);
        var k = 0;
        foreach (var l in p.Lines)
            await conn.ExecuteAsync("""
                insert into dms_npp_order_lines(order_id, line_no, item_id, quantity, uom, uom_quantity, unit_price, amount, discount_rate, discount, vat_rate, vat, promotion_id, gift)
                values (@id, @k, @ItemId, @Quantity, @Uom, @UomQuantity, @UnitPrice, @Amount, @DiscountRate, @Discount, @VatRate, @Vat, @PromotionId, @Gift)
                """, new { id, k = ++k, l.ItemId, l.Quantity, l.Uom, l.UomQuantity, l.UnitPrice, l.Amount, l.DiscountRate, l.Discount, l.VatRate, l.Vat, l.PromotionId, l.Gift }, tx);
        return new(id, no, p.Total, distributor);
    }

    /// <summary>Tên hiển thị của người dùng.</summary>
    public static async Task<string> UserNameAsync(IDbConnection conn, IDbTransaction? tx, int userId)
        => await conn.ExecuteScalarAsync<string?>("select coalesce(nullif(full_name, ''), username) from users where id = @userId", new { userId }, tx) ?? "?";

    /// <summary>
    /// Thời hạn lưu (tác vụ nền): lần ghé cũ hơn số ngày đơn vị đặt thì xoá toạ độ (vào / ra điểm, đề xuất đã xử lý) và ảnh chụp tại điểm bán.
    /// Toạ độ của chính điểm bán (dms_outlets) giữ lại — là địa điểm kinh doanh, không phải vị trí của nhân viên.
    /// </summary>
    public static async Task<int> PurgeAsync(Db db, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var n = await conn.ExecuteScalarAsync<long>(new CommandDefinition("""
            with s as (select company_id, (now() at time zone 'Asia/Ho_Chi_Minh')::date - retention_days as before from dms_settings where retention_days is not null),
            a as (delete from attachments t using dms_visits v, s where t.dms_visit_id = v.id and v.company_id = s.company_id and v.visit_date < s.before returning 1),
            v as (update dms_visits v set checkin_lat = null, checkin_lng = null, checkout_lat = null, checkout_lng = null
                  from s where v.company_id = s.company_id and v.visit_date < s.before and (v.checkin_lat is not null or v.checkout_lat is not null) returning 1),
            r as (update dms_outlet_requests r set lat = null, lng = null from s
                  where r.company_id = s.company_id and r.kind = 'new' and r.status <> 'pending' and r.created_at::date < s.before and r.lat is not null returning 1)
            select (select count(*) from a) + (select count(*) from v) + (select count(*) from r)
            """, cancellationToken: ct));
        return (int)n;
    }
}
