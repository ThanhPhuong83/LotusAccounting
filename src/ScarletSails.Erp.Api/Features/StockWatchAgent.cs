using System.Text.Json;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Agent Tồn kho, đặt hàng: hàng dưới tồn tối thiểu gom theo nhà cung cấp (người dùng bấm thì lập đơn mua nháp), hàng xuất đều mà chưa khai tồn tối thiểu, đơn mua nháp chờ xử lý, đơn mua trễ giao,
/// kho dưới mức tối thiểu của kho (bấm thì lập phiếu chuyển kho nháp từ kho còn thừa), lô hết hạn, sắp hết hạn, hàng tồn lâu, vượt tồn tối đa, tồn âm. Chỉ dùng quy tắc; không gửi đơn cho nhà cung cấp, không ghi sổ.
/// </summary>
public sealed class StockWatchAgent(Db db, TradeService trade) : IAgent
{
    public string Code => AgentRules.StockWatch;
    private const int MaxDocs = 30;

    private sealed record Line(int ItemId, string Code, string Name, string? Unit, decimal OnHand, decimal OnOrder, decimal Reserved, decimal Pending, decimal Min, int? Cover, int LeadDays, decimal Quantity, decimal? UnitPrice);

    public void CheckConfig(AgentSetting s)
    {
        StockWatchRules.Config c;
        try { c = s.ConfigAs<StockWatchRules.Config>(); }
        catch (JsonException) { throw new ErpException("Cấu hình agent không hợp lệ."); }
        if (c.SlowDays is < 30 or > 1000) throw new ErpException("Báo hàng tồn lâu từ 30 đến 1.000 ngày.");
        if (c.CoverDays is < 1 or > 180) throw new ErpException("Số ngày đủ dùng từ 1 đến 180.");
    }

    public async Task<AgentOutcome> RunAsync(AgentContext c)
    {
        var cfg = c.Setting.ConfigAs<StockWatchRules.Config>();
        var today = TodoDigest.VnNow(DateTime.UtcNow).Date;
        await using var conn = await db.OpenAsync(c.Ct);
        var items = new List<(AgentItem Item, decimal Count)>();
        void Add(string key, string level, string title, string detail, string route, IReadOnlyList<AgentDoc> docs, decimal? amount = null)
            => items.Add((new("stock", key, level, title, detail, amount, route, new { count = docs.Count, docs = docs.Take(MaxDocs) }), docs.Count));

        // ---- Cần đặt: mỗi nhà cung cấp một việc
        var need = await NeedAsync(conn, c.CompanyId, null);
        var short_ = need.Select(r => (Row: r, Line: ToLine(r))).Where(x => x.Line.Quantity > 0).ToList();
        foreach (var g in short_.Where(x => !x.Row.Make && x.Row.SupplierId is not null).GroupBy(x => x.Row.SupplierId!.Value))
        {
            var lines = g.Select(x => x.Line).OrderBy(l => l.Cover ?? 9999).ToList();
            var level = g.Any(x => StockWatchRules.Level(x.Line.OnHand, x.Row.Available, x.Line.Cover, x.Line.LeadDays) == "high") ? "high" : "warn";
            var total = lines.Sum(l => l.Quantity * (l.UnitPrice ?? 0));
            var noPrice = lines.Count(l => l.UnitPrice is null);
            items.Add((new("reorder", $"reorder:{g.Key}", level, $"{g.First().Row.SupplierName}: {lines.Count} mặt hàng cần đặt thêm",
                $"Lượng khả dụng dưới tồn tối thiểu.{(noPrice > 0 ? $" {noPrice} mặt hàng chưa có giá mua: nhập giá." : "")} Kiểm tra số lượng, đơn giá rồi bấm Lập đơn mua nháp.", total, "purchase/reorder",
                new { supplier_id = g.Key, delivery_date = today.AddDays(lines.Max(l => l.LeadDays)), lines }), TaxReviewRules.Urgency(level) * 1000 + lines.Count));
        }
        var noSupplier = short_.Where(x => !x.Row.Make && x.Row.SupplierId is null).Select(x => Doc(x.Line)).ToList();
        if (noSupplier.Count > 0) Add("no-supplier", "warn", $"{noSupplier.Count} mặt hàng cần đặt thêm, chưa có nhà cung cấp", "Khai nhà cung cấp thường mua trên mặt hàng, hoặc chọn ở Gợi ý đặt hàng.", "purchase/reorder", noSupplier);
        var make = short_.Where(x => x.Row.Make).Select(x => Doc(x.Line)).ToList();
        if (make.Count > 0) Add("make", "warn", $"{make.Count} mặt hàng tự sản xuất dưới tồn tối thiểu", "Có định mức nguyên vật liệu hoặc khai cách cung ứng là sản xuất: lập lệnh sản xuất, không đặt mua.", "inventory/production-orders", make);

        // ---- Kho dưới mức của kho: chuyển từ kho còn thừa
        foreach (var g in (await TransfersAsync(conn, c.CompanyId, today)).GroupBy(t => (t.ToId, t.ToCode, t.ToName)))
        {
            var rows = g.ToList();
            var (can, lack) = (rows.Count(r => r.FromId is not null && !r.ByLot), rows.Count(r => r.FromId is null));
            var level = rows.Any(r => r.Have <= 0) ? "high" : "warn";
            items.Add((new("transfer", $"transfer:{g.Key.ToId}", level, $"Kho {g.Key.ToCode} {g.Key.ToName}: {rows.Select(r => r.ItemId).Distinct().Count()} mặt hàng cần bổ sung",
                "Dưới mức tối thiểu của kho, hoặc không đủ giao đơn bán xuất ở kho này. " + string.Join(" ", new[]
                {
                    can > 0 ? "Kho khác còn thừa: kiểm tra số lượng rồi bấm Lập phiếu chuyển kho nháp." : null, rows.Any(r => r.FromId is not null && r.ByLot) ? "Mặt hàng theo lô: lập ở màn Chuyển kho để chọn lô." : null,
                    lack > 0 ? "Không kho nào còn thừa: đặt mua." : null,
                }.OfType<string>()), null, "inventory/transfers", new { warehouse_id = g.Key.ToId, lines = rows }), TaxReviewRules.Urgency(level) * 1000 + rows.Count));
        }

        // ---- Xuất đều mà chưa khai tồn tối thiểu
        var bare = (await conn.QueryAsync<(string Code, string Name, string? Unit, decimal Available, decimal Issued, int History, int Lead)>("""
            with s as (
                select item_id, sum(qty_in - qty_out) as q, coalesce(sum(qty_out) filter (where voucher_type <> 'CK' and posting_date > @today::date - @days), 0) as out, min(posting_date) as first
                from stock_entries where company_id = @CompanyId and posting_date <= @today::date group by item_id
            )
            select i.code, i.name, i.unit,
                   s.q + coalesce((select sum(o.quantity) from item_openings o where o.item_id = i.id), 0)
                     + coalesce((select sum((case when o.kind = 'SO' then -1 else 1 end) * greatest(ol.quantity - coalesce((select sum(trade_order_qty(v.voucher_type, t.quantity)) from trade_lines t join vouchers v on v.id = t.voucher_id
                                   where t.order_line_id = ol.id and t.delivery_line_id is null and v.status = 'posted'), 0), 0))
                                 from order_lines ol join orders o on o.id = ol.order_id where ol.item_id = i.id and ((o.kind in ('SO', 'PO') and o.status = 'open') or (o.kind = 'PO' and o.status = 'draft'))), 0),
                   s.out, @today::date - least(s.first, case when exists(select 1 from item_openings o where o.item_id = i.id) then c.start_date else s.first end), i.lead_time_days
            from items i join s on s.item_id = i.id join companies c on c.id = i.company_id
            where i.company_id = @CompanyId and i.is_active and i.item_type <> 'service' and item_min_stock(i.id, null) = 0 and s.out > 0
            """, new { c.CompanyId, today, days = StockWatchRules.UseDays })).Select(x => (x, PerDay: StockWatchRules.PerDay(x.Issued, x.History), Want: Math.Max(x.Lead, cfg.CoverDays)))
            .Where(x => x.PerDay is decimal d && x.x.Available < d * x.Want).OrderBy(x => x.x.Available / x.PerDay!.Value).ToList();
        if (bare.Count > 0)
            Add("no-min", "warn", $"{bare.Count} mặt hàng xuất đều, sắp hết mà chưa khai tồn tối thiểu", "Khai tồn tối thiểu trên mặt hàng để agent đề xuất đặt hàng. Mức gợi ý là lượng xuất trong thời gian mua hàng.", "purchase/items",
                bare.Select(x => new AgentDoc(null, null, null, null, $"{x.x.Code} {x.x.Name}: khả dụng {Q(x.x.Available)} {x.x.Unit}, đủ {StockWatchRules.Cover(x.x.Available, x.PerDay)} ngày. Gợi ý tối thiểu {Q(Math.Ceiling(x.PerDay!.Value * x.Want))} ({x.Want} ngày)", null)).ToList());

        // ---- Đơn mua nháp, đơn mua trễ giao
        var orders = (await conn.QueryAsync<(string No, string Partner, string Status, DateTime? Due, DateTime Ordered, int Lines, decimal Value)>("""
            select x.order_no, x.partner, x.status, x.delivery_date::timestamp, x.order_date::timestamp, count(*)::int, round(sum(x.rest * x.price * x.rate), 0) from (
                select o.order_no, p.name as partner, o.status, o.delivery_date, o.order_date, o.exchange_rate as rate, ol.amount / nullif(ol.quantity, 0) as price,
                       ol.quantity - coalesce((select sum(trade_order_qty(v.voucher_type, t.quantity)) from trade_lines t join vouchers v on v.id = t.voucher_id where t.order_line_id = ol.id and t.delivery_line_id is null and v.status = 'posted'), 0) as rest
                from orders o join order_lines ol on ol.order_id = o.id join partners p on p.id = o.partner_id
                where o.company_id = @CompanyId and o.kind = 'PO' and (o.status = 'draft' or (o.status = 'open' and o.delivery_date < @today::date))
            ) x where x.rest > 0 group by 1, 2, 3, 4, 5 order by 4, 5, 1
            """, new { c.CompanyId, today })).ToList();
        var draft = orders.Where(o => o.Status == "draft").Select(o => new AgentDoc(null, null, null, null, $"{o.No}, {o.Partner}: {o.Lines} mặt hàng, lập ngày {D(o.Ordered)}", o.Value)).ToList();
        if (draft.Count > 0) Add("draft-po", "info", $"{draft.Count} đơn mua nháp chờ xử lý", "Kiểm tra, chuyển sang Đang thực hiện khi đã đặt với nhà cung cấp, hoặc xoá nếu không đặt.", "purchase/orders", draft, draft.Sum(d => d.Amount ?? 0));
        var late = orders.Where(o => o.Status == "open").Select(o => new AgentDoc(null, null, null, null, $"{o.No}, {o.Partner}: {o.Lines} mặt hàng chưa về đủ, trễ {(today - o.Due!.Value).Days} ngày (hẹn {D(o.Due.Value)})", o.Value)).ToList();
        if (late.Count > 0) Add("late-po", "warn", $"{late.Count} đơn mua trễ giao", "Lượng này vẫn được tính là sắp về. Hỏi nhà cung cấp, sửa ngày giao, hoặc kết thúc đơn nếu không giao nữa.", "purchase/order-progress", late, late.Sum(d => d.Amount ?? 0));

        // ---- Hạn dùng
        var warn = (await SystemExtraEndpoints.SettingsAsync(conn, c.CompanyId)).ExpiryWarnDays;
        var lots = (await TradeEndpoints.ExpiryLotsAsync(conn, c.CompanyId)).Where(l => l.Status(today, warn) is "expired" or "soon").OrderBy(l => l.ExpiryDate).ToLookup(l => l.Status(today, warn));
        List<AgentDoc> Lots(string status) => lots[status].Select(l => new AgentDoc(null, null, null, null,
            $"{l.ItemCode} {l.ItemName}, lô {l.Lot}{(l.WarehouseCode == "Mọi kho" ? "" : $", kho {l.WarehouseCode}")}: {Q(l.Quantity)} {l.Unit}, hạn {D(l.ExpiryDate!.Value)} ({(l.DaysLeft(today) is < 0 and var n ? $"quá {-n} ngày" : $"còn {l.DaysLeft(today)} ngày")})", l.Value)).ToList();
        if (Lots("expired") is { Count: > 0 } dead) Add("expired", "high", $"{dead.Count} lô đã hết hạn dùng còn tồn", "Không bán. Trả nhà cung cấp hoặc lập phiếu xuất huỷ.", "inventory/lot-expiry", dead, dead.Sum(d => d.Amount ?? 0));
        if (Lots("soon") is { Count: > 0 } soon) Add("expiring", "warn", $"{soon.Count} lô hết hạn dùng trong {warn} ngày tới", "Bán trước các lô này, hoặc thoả thuận trả lại nhà cung cấp.", "inventory/lot-expiry", soon, soon.Sum(d => d.Amount ?? 0));

        // ---- Tồn lâu, vượt tối đa, tồn âm
        var slow = (await conn.QueryAsync<SlowRow>($"select s.item_code as \"ItemCode\", s.item_name as \"ItemName\", s.unit as \"Unit\", s.quantity as \"Quantity\", s.value as \"Value\", s.idle_days as \"IdleDays\" from ({StockEndpoints.SlowSql}) s", new { c.CompanyId, d = today, minDays = cfg.SlowDays, groupId = (int?)null })).ToList();
        if (slow.Count > 0)
            Add("slow", "info", $"{slow.Count} mặt hàng không xuất từ {cfg.SlowDays} ngày trở lên", "Ngừng mua thêm, tìm cách bán. Cuối kỳ xét lập dự phòng nếu giá bán ước tính thấp hơn giá trị ghi sổ.", "inventory/slow-moving",
                slow.Select(s => new AgentDoc(null, null, null, null, $"{s.ItemCode} {s.ItemName}: {Q(s.Quantity)} {s.Unit}, {s.IdleDays} ngày không xuất", s.Value)).ToList(), slow.Sum(s => s.Value));
        var levels = (await conn.QueryAsync<(string Code, string Name, string? Unit, string? Wh, decimal Quantity, decimal Max)>("""
            with q as (
                select item_id, warehouse_id, sum(q) as q from (
                    select item_id, warehouse_id, quantity as q from item_openings where company_id = @CompanyId
                    union all select item_id, warehouse_id, qty_in - qty_out from stock_entries where company_id = @CompanyId and posting_date <= @today::date) x group by 1, 2
            )
            select i.code, i.name, i.unit, w.code, q.q, 0::numeric from q join items i on i.id = q.item_id join warehouses w on w.id = q.warehouse_id where q.q < 0
            union all
            select i.code, i.name, i.unit, null, sum(q.q), i.max_stock from q join items i on i.id = q.item_id where i.is_active and i.max_stock > i.min_stock group by i.id having sum(q.q) > i.max_stock
            union all
            select i.code, i.name, i.unit, w.code, q.q, l.max_stock from q join item_warehouse_levels l on l.item_id = q.item_id and l.warehouse_id = q.warehouse_id join items i on i.id = q.item_id join warehouses w on w.id = q.warehouse_id
            where i.is_active and l.max_stock > 0 and q.q > l.max_stock
            order by 1
            """, new { c.CompanyId, today })).ToList();
        var minus = levels.Where(x => x.Quantity < 0).Select(x => new AgentDoc(null, null, null, null, $"{x.Code} {x.Name}, kho {x.Wh}: {Q(x.Quantity)} {x.Unit}", null)).ToList();
        if (minus.Count > 0) Add("negative", "high", $"{minus.Count} mặt hàng tồn âm", "Ghi sổ phiếu nhập còn thiếu, hoặc sửa kho, số lượng trên phiếu xuất. Tồn âm làm sai giá vốn.", "inventory/by-warehouse", minus);
        // Tồn nhiều nhưng khách đã đặt gần hết, phải mua thêm thì không phải là thừa.
        var lacking = short_.Select(x => x.Row.ItemCode).ToHashSet();
        var over = levels.Where(x => x.Quantity >= 0 && !lacking.Contains(x.Code)).Select(x => new AgentDoc(null, null, null, null, $"{x.Code} {x.Name}{(x.Wh is null ? "" : $", kho {x.Wh}")}: tồn {Q(x.Quantity)} {x.Unit}, tối đa {Q(x.Max)}", null)).ToList();
        if (over.Count > 0) Add("over", "info", $"{over.Count} mặt hàng vượt tồn tối đa", "Xem lại đơn mua đang đặt, hoặc sửa mức tồn tối đa.", "inventory/stock-summary", over);

        await AgentItems.SyncAsync(conn, c.CompanyId, Code, c.RunId, "", items, "Không còn.");
        var waiting = await conn.ExecuteScalarAsync<int>("select count(*)::int from agent_items where company_id = @CompanyId and agent = @Code and status = 'open'", new { c.CompanyId, Code });
        var order = short_.Count(x => !x.Row.Make);
        return new(items.Count, 0, waiting, 0, items.Count == 0 ? "Tồn kho không có việc gì cần xử lý." : $"{items.Count} việc về tồn kho{(order > 0 ? $", {order} mặt hàng cần đặt thêm" : "")}.");
    }

    private sealed record SlowRow(string ItemCode, string ItemName, string? Unit, decimal Quantity, decimal Value, int IdleDays);

    private static async Task<List<PurchaseEndpoints.ReorderRow>> NeedAsync(NpgsqlConnection conn, int companyId, int? supplierId)
        => (await conn.QueryAsync<PurchaseEndpoints.ReorderRow>($"""
            select r.item_id as "ItemId", r.item_code as "ItemCode", r.item_name as "ItemName", r.unit as "Unit", r.on_hand as "OnHand", r.on_order as "OnOrder", r.reserved as "Reserved", r.available as "Available",
                   r.pending as "Pending", r.min_stock as "MinStock", r.max_stock as "MaxStock", r.min_order_qty as "MinOrderQty", r.order_multiple as "OrderMultiple", r.lead_time_days as "LeadDays", r.make as "Make",
                   r.supplier_id as "SupplierId", r.supplier_name as "SupplierName", r.unit_price as "UnitPrice", r.issued as "Issued", r.history as "History" from ({PurchaseEndpoints.ReorderSql}) r
            """, new { companyId, groupId = (int?)null, supplierId })).ToList();

    /// <param name="FromId">Kho lấy hàng; null = không kho nào còn thừa, Quantity là lượng còn thiếu phải mua.</param>
    private sealed record Transfer(int ItemId, string Code, string Name, string? Unit, bool ByLot, int ToId, string ToCode, string ToName, decimal Have, decimal Reserved, decimal Min, decimal Max, int? FromId, string? FromCode, decimal Quantity);

    private static async Task<List<Transfer>> TransfersAsync(NpgsqlConnection conn, int companyId, DateTime today)
    {
        var list = new List<Transfer>();
        foreach (var g in (await StockLevelEndpoints.LoadAsync(conn, companyId, today)).GroupBy(r => r.ItemId))
        {
            var wh = g.ToDictionary(r => r.WarehouseId);
            var (moves, lack) = StockWatchRules.Transfers(g.Select(r => new StockWatchRules.Place(r.WarehouseId, r.Min > 0 || r.Reserved > 0 ? r.Have : Math.Max(r.Have, 0), r.Free, r.Min, r.Max)).ToList());
            Transfer Make(int to, int? from, decimal q) => new(g.Key, wh[to].ItemCode, wh[to].ItemName, wh[to].Unit, wh[to].ByLot, to, wh[to].WarehouseCode, wh[to].WarehouseName, wh[to].Have, wh[to].Reserved, wh[to].Min, wh[to].Max,
                from, from is int f ? wh[f].WarehouseCode : null, q);
            list.AddRange(moves.Select(m => Make(m.To, m.From, m.Quantity)));
            list.AddRange(lack.Select(l => Make(l.Key, null, l.Value)));
        }
        return list.OrderBy(t => t.ToCode).ThenBy(t => t.Code).ThenByDescending(t => t.FromId is not null).ToList();
    }

    private static Line ToLine(PurchaseEndpoints.ReorderRow r) => new(r.ItemId, r.ItemCode, r.ItemName, r.Unit, r.OnHand, r.OnOrder, r.Reserved, r.Pending, r.MinStock,
        StockWatchRules.Cover(r.OnHand, StockWatchRules.PerDay(r.Issued, r.History)), r.LeadDays, StockWatchRules.OrderQty(r.Available, r.Pending, r.MinStock, r.MaxStock, r.MinOrderQty, r.OrderMultiple), r.UnitPrice);

    private static AgentDoc Doc(Line l) => new(null, null, null, null, $"{l.Code} {l.Name}: khả dụng {Q(l.OnHand + l.OnOrder - l.Reserved)} {l.Unit}, tối thiểu {Q(l.Min)}, cần thêm {Q(l.Quantity)}", null);
    private static string Q(decimal v) => v.ToString("#,0.###", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"));
    private static string D(DateTime d) => d.ToString("dd'/'MM'/'yyyy");

    private sealed record PickLine(int ItemId, decimal Quantity, decimal? UnitPrice);
    private sealed record PickInput(DateTime? DeliveryDate, List<PickLine>? Lines, int? WarehouseId = null);
    private sealed record MoveLine(int ItemId, int FromId, decimal Quantity);
    private sealed record MoveInput(List<MoveLine>? Lines);

    public async Task<AgentDecision> ApproveAsync(AgentDecisionContext c)
    {
        if (c.Kind == "transfer") return await TransferAsync(c);
        if (c.Kind != "reorder") throw new ErpException("Việc này không có thao tác duyệt — bấm Mở màn để xử lý.");
        if (!c.User.HasPerm(Perm.VoucherEdit)) throw new ErpException("Bạn không có quyền lập đơn mua.", 403);
        var input = (c.Input is { ValueKind: JsonValueKind.Object } j ? j.Deserialize<PickInput>(InJson) : null) ?? new(null, null);
        var picks = (input.Lines ?? []).Where(l => l.Quantity > 0).ToList();
        if (picks.Count == 0) throw new ErpException("Chưa chọn mặt hàng nào.");
        var supplier = c.Payload.GetProperty("supplier_id").GetInt32();
        var today = TodoDigest.VnNow(DateTime.UtcNow).Date;
        await using var conn = await db.OpenAsync(c.Ct);
        await using var tx = await conn.BeginTransactionAsync(c.Ct);
        // Xét lại lúc bấm: có thể người khác vừa đặt ở màn Gợi ý đặt hàng.
        await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('reorder:' || @CompanyId))", new { c.CompanyId }, tx);
        var still = (await NeedAsync(conn, c.CompanyId, null)).Where(r => ToLine(r).Quantity > 0).Select(r => r.ItemId).ToHashSet();
        if (picks.Any(p => !still.Contains(p.ItemId))) throw new ErpException("Có mặt hàng đã được đặt hoặc đã đủ tồn — tải lại danh sách.", 409);
        var made = await PurchaseEndpoints.CreateOrdersAsync(conn, tx, c.CompanyId, c.UserId, new(today, input.DeliveryDate?.Date, null, picks.Select(p => new ReorderItem(p.ItemId, supplier, p.Quantity, p.UnitPrice)).ToList(), input.WarehouseId), "draft");
        await tx.CommitAsync(c.Ct);
        return new($"Đã lập đơn mua nháp {string.Join(", ", made.Select(m => m.No))}. Kiểm tra rồi chuyển sang Đang thực hiện khi đã đặt với nhà cung cấp.");
    }

    /// <summary>Lập phiếu chuyển kho nháp đến một kho; xét lại tại lúc bấm để không chuyển quá lượng kho nguồn còn thừa.</summary>
    private async Task<AgentDecision> TransferAsync(AgentDecisionContext c)
    {
        if (!c.User.HasPerm(Perm.VoucherEdit)) throw new ErpException("Bạn không có quyền lập phiếu chuyển kho.", 403);
        var picks = ((c.Input is { ValueKind: JsonValueKind.Object } j ? j.Deserialize<MoveInput>(InJson)?.Lines : null) ?? []).Where(l => l.Quantity > 0).ToList();
        if (picks.Count == 0) throw new ErpException("Chưa chọn mặt hàng nào.");
        if (picks.GroupBy(p => (p.ItemId, p.FromId)).Any(g => g.Count() > 1)) throw new ErpException("Mỗi mặt hàng, kho nguồn chỉ một dòng.");
        var to = c.Payload.GetProperty("warehouse_id").GetInt32();
        var today = TodoDigest.VnNow(DateTime.UtcNow).Date;
        await using var conn = await db.OpenAsync(c.Ct);
        await using var tx = await conn.BeginTransactionAsync(c.Ct);
        await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('stock-transfer:' || @CompanyId))", new { c.CompanyId }, tx);
        var rows = (await StockLevelEndpoints.LoadAsync(conn, c.CompanyId, today)).ToDictionary(r => (r.ItemId, r.WarehouseId));
        foreach (var p in picks)
        {
            if (!rows.TryGetValue((p.ItemId, to), out var t) || !t.Short) throw new ErpException("Có mặt hàng kho này đã đủ, đã có phiếu chuyển hoặc đơn mua — tải lại danh sách.", 409);
            if (t.ByLot) throw new ErpException($"{t.ItemCode} theo lô: lập ở màn Chuyển kho để chọn lô.");
            var free = rows.TryGetValue((p.ItemId, p.FromId), out var f) && p.FromId != to ? f.Free : 0;
            if (p.Quantity > free) throw new ErpException($"{t.ItemCode}: kho {f?.WarehouseCode} chỉ chuyển đi được {Q(free)} để còn đủ mức tối thiểu của kho.", 409);
        }
        var name = rows.Values.First(r => r.WarehouseId == to);
        var id = await trade.SaveInTxAsync(conn, tx, c.CompanyId, c.UserId, new TradeInput("CK", null, today, today, null, null, null, null, $"Chuyển hàng bổ sung kho {name.WarehouseCode}", null, null, null, null, null, null, null, false,
            picks.Select(p => new TradeLineInput(p.ItemId, p.FromId, to, null, p.Quantity, null, null, null, null, null, null, null)).ToList(), "VND", 1));
        var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @id", new { id }, tx);
        await tx.CommitAsync(c.Ct);
        return new($"Đã lập phiếu chuyển kho nháp {no}. Kiểm tra rồi ghi sổ khi đã chuyển hàng.", id);
    }

    private static readonly JsonSerializerOptions InJson = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
}
