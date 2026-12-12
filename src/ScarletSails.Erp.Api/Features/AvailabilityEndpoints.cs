using System.Data;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="Quantity">Số lượng theo Uom (đơn vị quy đổi của dòng; trống / đơn vị cơ bản = theo đơn vị cơ bản).</param>
public sealed record AtpCheckLine(int ItemId, decimal Quantity, string? Uom = null);
/// <param name="Date">Ngày cần giao (ngày giao của đơn; trống = hôm nay).</param>
/// <param name="OrderId">Đơn bán đang sửa: xét ở chỗ của chính đơn (thay nhu cầu đã lưu của đơn bằng số đang sửa), chỉ phần còn phải giao.</param>
public sealed record AtpCheckInput(DateTime? Date, int? OrderId, List<AtpCheckLine>? Lines);

/// <summary>
/// Khả năng đáp ứng đơn bán (156): kiểm số lượng cần giao vào ngày (dải trên đơn bán hàng), diễn biến tồn / số hứa giao được của mặt hàng, phân bổ hàng cho các
/// dòng đơn bán đang mở (đến hạn trước giao trước) — dòng không đủ hàng giao đúng hạn, ngày đủ hàng. Nguồn / nhu cầu như MRP (không gồm dự báo, đề nghị mua):
/// tồn đến hết hôm nay, đơn bán / đơn mua đang mở phần còn lại (theo ngày giao của đơn), lệnh sản xuất đang thực hiện, chứng từ kho ghi sổ ngày sau.
/// </summary>
public static class AvailabilityEndpoints
{
    internal sealed record SoLine(long Id, int OrderId, string OrderNo, DateTime OrderDate, DateTime? DeliveryDate, DateTime DueDate, int PartnerId,
        string PartnerCode, string PartnerName, int ItemId, string ItemCode, string ItemName, string Unit, decimal Quantity, decimal Remaining);
    internal sealed record Data(DateTime Start, Dictionary<int, decimal> OnHand, ILookup<int, AtpFlow> Flows, Dictionary<long, SoLine> SoLines);
    internal sealed record SoRow(SoLine Line, AtpAllocation Alloc)
    {
        /// <summary>ok = đủ đúng hạn; late = đủ nhưng sau ngày giao; none = các nguồn đã có không đủ.</summary>
        public string State => Alloc.Short <= 0 ? "ok" : Alloc.FullDate is null ? "none" : "late";
    }

    private static readonly DateTime Epoch = new(2000, 1, 1);

    /// <summary>Tuỳ chọn đơn vị (158): hàng chờ kiểm tra chất lượng tính vào tồn dùng được khi kiểm đáp ứng đơn bán / hoạch định vật tư.</summary>
    internal static async Task<bool> QcPendingAvailableAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
        => await conn.ExecuteScalarAsync<bool?>("select qc_pending_available from company_settings where company_id = @companyId", new { companyId }, tx) ?? false;

    /// <summary>Tồn và luồng hàng của các mặt hàng (null = mọi mặt hàng có luồng hàng).</summary>
    internal static async Task<Data> LoadAsync(NpgsqlConnection conn, int companyId, DateTime start, int[]? itemIds)
    {
        start = start.Date;
        var p = new { companyId, start, items = itemIds };
        var so = (await conn.QueryAsync<SoLine>("""
            select x.* from (
                select ol.id as "Id", o.id as "OrderId", o.order_no as "OrderNo", o.order_date::timestamp as "OrderDate", o.delivery_date::timestamp as "DeliveryDate",
                       coalesce(o.delivery_date, o.order_date)::timestamp as "DueDate", p.id as "PartnerId", p.code as "PartnerCode", p.name as "PartnerName",
                       ol.item_id as "ItemId", i.code as "ItemCode", i.name as "ItemName", i.unit as "Unit", ol.quantity as "Quantity",
                       ol.quantity - coalesce((select sum(t.quantity) from trade_lines t join vouchers v on v.id = t.voucher_id
                                               where t.order_line_id = ol.id and t.delivery_line_id is null and v.status = 'posted'), 0) as "Remaining"
                from orders o join order_lines ol on ol.order_id = o.id join items i on i.id = ol.item_id join partners p on p.id = o.partner_id
                where o.company_id = @companyId and o.kind = 'SO' and o.status = 'open' and i.item_type <> 'service'
                  and (@items::int[] is null or ol.item_id = any(@items))
            ) x where x."Remaining" > 0
            """, p)).ToList();
        // Cùng ngày giao: đơn đặt trước được giao trước (rồi theo thứ tự nhập dòng).
        var flows = so.Select(l => (l.ItemId, Flow: new AtpFlow(l.DueDate, l.Remaining, false, "SO", $"Đơn bán {l.OrderNo} · {l.PartnerCode}", l.Id,
            (l.OrderDate - Epoch).Days * 10_000_000_000L + l.Id))).ToList();

        flows.AddRange((await conn.QueryAsync<(int ItemId, DateTime Date, decimal Qty, string Source)>("""
            select x.item_id, x.d, x.q, x.src from (
                select ol.item_id, coalesce(o.delivery_date, o.order_date)::timestamp as d, 'Đơn mua ' || o.order_no || ' · ' || p.code as src,
                       ol.quantity - coalesce((select sum(t.quantity) from trade_lines t join vouchers v on v.id = t.voucher_id
                                               where t.order_line_id = ol.id and t.delivery_line_id is null and v.status = 'posted'), 0) as q
                from orders o join order_lines ol on ol.order_id = o.id join items i on i.id = ol.item_id join partners p on p.id = o.partner_id
                where o.company_id = @companyId and o.kind = 'PO' and o.status = 'open' and i.item_type <> 'service'
                  and (@items::int[] is null or ol.item_id = any(@items))
            ) x where x.q > 0
            """, p)).Select(r => (r.ItemId, new AtpFlow(r.Date, r.Qty, true, "PO", r.Source))));

        var (ps, pd) = await MrpEndpoints.ProductionFlowsAsync(conn, null, companyId, start);
        var want = itemIds?.ToHashSet();
        flows.AddRange(ps.Where(f => want is null || want.Contains(f.ItemId)).Select(f => (f.ItemId, new AtpFlow(f.Date, f.Quantity, true, f.Kind, f.Source))));
        flows.AddRange(pd.Where(f => want is null || want.Contains(f.ItemId)).Select(f => (f.ItemId, new AtpFlow(f.Date, f.Quantity, false, "MAT", f.Source))));

        foreach (var s in await conn.QueryAsync<(int ItemId, DateTime Date, decimal In, decimal Out, string No)>("""
                select item_id, posting_date::timestamp, qty_in, qty_out, voucher_type || ' ' || voucher_no from stock_entries
                where company_id = @companyId and posting_date > @start::date and (@items::int[] is null or item_id = any(@items))
                """, p))
        {
            if (s.In > 0) flows.Add((s.ItemId, new AtpFlow(s.Date, s.In, true, "IN", $"Nhập kho {s.No}")));
            if (s.Out > 0) flows.Add((s.ItemId, new AtpFlow(s.Date, s.Out, false, "OUT", $"Xuất kho {s.No}")));
        }

        // Hàng khoá kiểm tra chất lượng (158): không đạt chưa xử lý luôn trừ; chờ kiểm trừ trừ khi đơn vị chọn tính vào tồn dùng được.
        var pendingOk = await QcPendingAvailableAsync(conn, null, companyId);
        var hp = new { companyId, start, items = itemIds, pendingOk };
        foreach (var h in await conn.QueryAsync<(int ItemId, DateTime Date, decimal Qty, string No)>("""
                select m.item_id, m.d::timestamp, sum(m.qty), q.insp_no from qc_hold_moves m join qc_inspections q on q.id = m.inspection_id
                where m.company_id = @companyId and m.d > @start::date and (@items::int[] is null or m.item_id = any(@items))
                  and (not @pendingOk or m.stage = 'rejected')
                group by m.item_id, m.d, q.insp_no having sum(m.qty) <> 0
                """, hp))
            flows.Add((h.ItemId, h.Qty > 0
                ? new AtpFlow(h.Date, h.Qty, false, "QC", $"Khoá kiểm tra chất lượng {h.No}")
                : new AtpFlow(h.Date, -h.Qty, true, "QC", $"Giải phóng / xử lý hàng kiểm {h.No}")));

        var onHand = (await conn.QueryAsync<(int ItemId, decimal Qty)>("""
            select item_id, sum(q) from (
                select item_id, quantity as q from item_openings where company_id = @companyId and (@items::int[] is null or item_id = any(@items))
                union all
                select item_id, qty_in - qty_out from stock_entries where company_id = @companyId and posting_date <= @start::date
                  and (@items::int[] is null or item_id = any(@items))
                union all
                select item_id, -qty from qc_hold_moves where company_id = @companyId and d <= @start::date
                  and (@items::int[] is null or item_id = any(@items)) and (not @pendingOk or stage = 'rejected')
                union all
                -- Lô đang thu hồi có chặn (159): không bán / đưa vào sản xuất được — trừ tồn của lô đến ngày tính.
                select m.item_id, -m.quantity from lot_moves m left join vouchers v on v.id = m.move_voucher_id
                where m.company_id = @companyId and (@items::int[] is null or m.item_id = any(@items)) and (v.id is null or v.posting_date <= @start::date)
                  and exists(select 1 from lot_recall_blocked b where b.company_id = m.company_id and (b.lot_line_id = m.lot_line_id or b.lot_opening_id = m.lot_opening_id))
            ) x group by item_id
            """, hp)).ToDictionary(x => x.ItemId, x => x.Qty);
        return new Data(start, onHand, flows.ToLookup(x => x.ItemId, x => x.Flow), so.ToDictionary(l => l.Id));
    }

    /// <summary>Phân bổ hàng cho mọi dòng đơn bán đang mở (của mặt hàng itemId nếu có).</summary>
    internal static async Task<List<SoRow>> SalesOrderRowsAsync(NpgsqlConnection conn, int companyId, DateTime start, int? itemId = null)
    {
        var d = await LoadAsync(conn, companyId, start, itemId is int x ? [x] : null);
        var rows = new List<SoRow>();
        foreach (var item in d.SoLines.Values.Select(l => l.ItemId).Distinct())
            foreach (var a in Atp.Allocate(d.OnHand.GetValueOrDefault(item), d.Start, d.Flows[item]))
                rows.Add(new SoRow(d.SoLines[a.Ref], a));
        return rows.OrderBy(r => r.Line.DueDate).ThenBy(r => r.Line.OrderDate).ThenBy(r => r.Line.Id).ToList();
    }

    private static object RowJson(SoRow r, DateTime today) => new
    {
        line_id = r.Line.Id, order_id = r.Line.OrderId, order_no = r.Line.OrderNo, order_date = r.Line.OrderDate, delivery_date = r.Line.DeliveryDate,
        due_date = r.Line.DueDate, partner_id = r.Line.PartnerId, partner_code = r.Line.PartnerCode, partner_name = r.Line.PartnerName,
        item_id = r.Line.ItemId, item_code = r.Line.ItemCode, item_name = r.Line.ItemName, unit = r.Line.Unit, quantity = r.Line.Quantity,
        remaining = r.Line.Remaining, on_time = r.Alloc.OnTime, @short = r.Alloc.Short, full_date = r.Alloc.FullDate, state = r.State,
        days_late = r.Alloc.FullDate is DateTime f && f > r.Line.DueDate ? (f - r.Line.DueDate).Days : (int?)null,
        overdue = r.Line.DueDate < today,
    };

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/atp").RequireAuthorization().CompanyScope();

        // Kiểm các dòng (đơn bán đang lập / sửa) giao vào một ngày: cộng theo mặt hàng, quy về đơn vị cơ bản.
        g.MapPost("/check", async (HttpContext ctx, Db db, AtpCheckInput i) =>
        {
            var companyId = ctx.CompanyId();
            var lines = (i.Lines ?? []).Where(l => l.ItemId > 0 && l.Quantity > 0).ToList();
            if (lines.Count > 500) throw new ErpException("Tối đa 500 dòng.");
            await using var conn = await db.OpenAsync();
            var settings = await SystemExtraEndpoints.SettingsAsync(conn, companyId);
            var ids = lines.Select(l => l.ItemId).Distinct().ToArray();
            var items = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit)>(
                "select id, code, name, unit from items where company_id = @companyId and id = any(@ids) and item_type <> 'service'", new { companyId, ids }))
                .ToDictionary(x => x.Id);
            var factors = (await conn.QueryAsync<(int ItemId, string Unit, decimal Factor)>(
                "select item_id, unit, factor from item_units where company_id = @companyId and item_id = any(@ids)", new { companyId, ids }))
                .ToDictionary(x => (x.ItemId, x.Unit.ToLowerInvariant()), x => x.Factor);
            var need = lines.Where(l => items.ContainsKey(l.ItemId))
                .GroupBy(l => l.ItemId)
                .ToDictionary(gr => gr.Key, gr => gr.Sum(l => l.Quantity * (string.IsNullOrWhiteSpace(l.Uom) ? 1
                    : factors.GetValueOrDefault((l.ItemId, l.Uom.Trim().ToLowerInvariant()), 1m))));
            // Đơn đang sửa đã giao một phần: chỉ kiểm phần còn phải giao.
            if (i.OrderId is int oid)
                foreach (var (itemId, done) in await conn.QueryAsync<(int, decimal)>("""
                        select ol.item_id, sum(t.quantity) from orders o join order_lines ol on ol.order_id = o.id
                        join trade_lines t on t.order_line_id = ol.id join vouchers v on v.id = t.voucher_id
                        where o.id = @oid and o.company_id = @companyId and t.delivery_line_id is null and v.status = 'posted'
                        group by ol.item_id
                        """, new { oid, companyId }))
                    if (need.ContainsKey(itemId)) need[itemId] = Math.Max(0, need[itemId] - done);
            foreach (var k in need.Where(x => x.Value <= 0).Select(x => x.Key).ToList()) need.Remove(k);
            var today = DateTime.Today;
            var date = (i.Date ?? today).Date;
            var d = await LoadAsync(conn, companyId, today, need.Keys.ToArray());
            // Đơn mới: nhu cầu thêm, không lấy hàng đã hứa cho các đơn đã có. Đơn đã có (đang sửa): xét như phân bổ (đến hạn trước giao trước) ở chỗ của
            // chính đơn (thứ tự theo ngày đặt) với số lượng / ngày giao đang sửa — để mở lại một đơn đang đủ hàng không bị báo thiếu.
            var orderDate = i.OrderId is int oid2
                ? await conn.ExecuteScalarAsync<DateTime?>("select order_date::timestamp from orders where id = @oid2 and company_id = @companyId", new { oid2, companyId })
                : null;
            var res = need.Select(n =>
            {
                var it = items[n.Key];
                var onHand = d.OnHand.GetValueOrDefault(n.Key);
                AtpCheck c;
                if (orderDate is DateTime od)
                {
                    var own = d.Flows[n.Key].Where(f => f.Ref is long r && d.SoLines[r].OrderId == i.OrderId).ToList();
                    var prio = own.Count > 0 ? own.Min(f => f.Priority) : (od - Epoch).Days * 10_000_000_000L + 9_999_999_999L;
                    var a = Atp.Allocate(onHand, today, d.Flows[n.Key].Where(f => !own.Contains(f))
                        .Append(new AtpFlow(date, n.Value, false, "SO", "Đơn đang sửa", -1, prio))).First(x => x.Ref == -1);
                    c = new AtpCheck(a.Date, a.OnTime, a.FullDate);
                }
                else c = Atp.Check(onHand, today, d.Flows[n.Key], date, n.Value);
                return new
                {
                    item_id = n.Key, item_code = it.Code, item_name = it.Name, unit = it.Unit, quantity = decimal.Round(n.Value, 3),
                    on_hand = d.OnHand.GetValueOrDefault(n.Key), available = c.Available, ok = c.Ok(n.Value), earliest_date = c.EarliestDate,
                    @short = Math.Max(0, decimal.Round(n.Value - c.Available, 3)),
                };
            }).OrderBy(x => x.ok).ThenBy(x => x.item_code).ToList();
            return Results.Ok(new { enabled = settings.AtpCheck, today, date = date < today ? today : date, items = res });
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        // Diễn biến tồn dự kiến / số hứa giao được của một mặt hàng + phân bổ cho các dòng đơn bán của nó.
        g.MapGet("/items/{itemId:int}", async (HttpContext ctx, Db db, int itemId) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var item = await conn.QuerySingleOrDefaultAsync<(int Id, string Code, string Name, string Unit)>(
                "select id, code, name, unit from items where id = @itemId and company_id = @companyId and item_type <> 'service'", new { itemId, companyId });
            if (item.Id == 0) throw new ErpException("Không tìm thấy mặt hàng tồn kho.", 404);
            var today = DateTime.Today;
            var d = await LoadAsync(conn, companyId, today, [itemId]);
            var onHand = d.OnHand.GetValueOrDefault(itemId);
            var alloc = Atp.Allocate(onHand, today, d.Flows[itemId]).ToDictionary(a => a.Ref);
            var points = Atp.Timeline(onHand, today, d.Flows[itemId]).Select(x => new
            {
                date = x.Date, kind = x.Kind, source = x.Source, @in = x.In, @out = x.Out, balance = x.Balance, available = x.Available,
                line_id = x.Ref, order_id = x.Ref is long r ? d.SoLines[r].OrderId : (int?)null,
                @short = x.Ref is long r2 && alloc.TryGetValue(r2, out var a) ? a.Short : (decimal?)null,
                full_date = x.Ref is long r3 && alloc.TryGetValue(r3, out var a3) ? a3.FullDate : null,
            }).ToList();
            var daily = Atp.Daily(onHand, today, d.Flows[itemId]);
            return Results.Ok(new
            {
                item_id = item.Id, item_code = item.Code, item_name = item.Name, unit = item.Unit, today, on_hand = onHand,
                available_now = Atp.AvailableOn(daily, today), ending = daily[^1].Balance, points,
            });
        }).RequirePerm(Perm.VoucherView);

        // Các dòng đơn bán đang mở: đáp ứng đúng hạn được bao nhiêu, ngày đủ hàng.
        g.MapGet("/sales-orders", async (HttpContext ctx, Db db, DateTime? to, int? partnerId, int? itemId, bool? onlyShort) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var today = DateTime.Today;
            var rows = (await SalesOrderRowsAsync(conn, companyId, today, itemId))
                .Where(r => (to is null || r.Line.DueDate <= to.Value.Date) && (partnerId is null || r.Line.PartnerId == partnerId)
                            && (onlyShort != true || r.Alloc.Short > 0))
                .ToList();
            return Results.Ok(new { today, rows = rows.Select(r => RowJson(r, today)) });
        }).RequirePerm(Perm.VoucherView);
    }
}
