using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record StocktakeCreateInput(DateTime Date, int WarehouseId, string? Description, string? Members, int? GroupId, bool ByBin = false);
public sealed record StocktakeLineInput(int ItemId, decimal? ActualQty, string? Note, int? BinId = null);
public sealed record StocktakeUpdateInput(string? Description, string? Members, List<StocktakeLineInput> Lines);
/// <param name="Post">false: lập phiếu thừa / thiếu ở trạng thái nháp (quy trình duyệt) — ghi sổ sau khi duyệt. Bỏ trống = ghi sổ ngay.</param>
public sealed record StocktakeFinishInput(string? SurplusAccount, string? ShortageAccount, bool? Post = null);

/// <summary>
/// Kho: kiểm kê (biên bản theo kho tại ngày — chụp tồn sổ sách, nhập số thực tế, xử lý chênh lệch bằng phiếu nhập thừa / xuất thiếu đã ghi sổ),
/// tồn kho theo từng kho, hàng chậm luân chuyển. Kiểm kê theo vị trí (149): mỗi dòng là mặt hàng × vị trí; xử lý chênh lệch — hàng để nhầm vị trí thành phiếu
/// điều chuyển vị trí, phần thừa / thiếu thật thành phiếu nhập / xuất ghi đúng vị trí.
/// </summary>
public static class StockEndpoints
{
    private sealed record Head(int Id, string StocktakeNo, DateTime StocktakeDate, int WarehouseId, string Status, bool ByBin, bool Cycle, bool Blind);
    private sealed record Line(int ItemId, string ItemCode, string CostMethod, decimal SystemQty, decimal SystemValue, decimal? ActualQty, decimal PurchasePrice,
        int? BinId, string? BinCode, bool TrackSerial, bool TrackExpiry);
    internal sealed record SysLine(int ItemId, int? BinId, decimal Qty, decimal Value);
    private sealed record BinQty(int ItemId, int? BinId, decimal Qty);

    /// <summary>Tồn sổ sách theo mặt hàng của một kho đến hết ngày (tồn đầu kỳ + nhập − xuất đã ghi sổ).</summary>
    private const string StockAt = """
        select item_id, sum(q) as q, sum(v) as v from (
            select item_id, quantity as q, value as v from item_openings where company_id = @companyId and warehouse_id = @wh
            union all
            select item_id, qty_in - qty_out, value_in - value_out from stock_entries
            where company_id = @companyId and warehouse_id = @wh and posting_date <= @d::date
        ) x group by item_id
        """;

    /// <summary>Số lượng theo vị trí (đã xếp) của một kho đến hết ngày: bút toán kho có vị trí + phiếu điều chuyển vị trí.</summary>
    private const string BinQtyAt = """
        select item_id as "ItemId", bin_id as "BinId", sum(q) as "Qty" from (
            select item_id, bin_id, qty_in - qty_out as q from stock_entries
            where company_id = @companyId and warehouse_id = @wh and posting_date <= @d::date and bin_id is not null
            union all
            select l.item_id, l.from_bin_id, -l.quantity from bin_moves m join bin_move_lines l on l.move_id = m.id
            where m.company_id = @companyId and m.warehouse_id = @wh and m.move_date <= @d::date and l.from_bin_id is not null
            union all
            select l.item_id, l.to_bin_id, l.quantity from bin_moves m join bin_move_lines l on l.move_id = m.id
            where m.company_id = @companyId and m.warehouse_id = @wh and m.move_date <= @d::date and l.to_bin_id is not null
        ) x where (@onlyItem::int is null or item_id = @onlyItem)
        group by item_id, bin_id having sum(q) <> 0
        """;

    /// <summary>
    /// Tồn sổ sách của kho tại ngày theo mặt hàng (byBin = false) hoặc mặt hàng × vị trí (phần chưa xếp vị trí = tồn kho − các vị trí). Giá trị kho không theo vị trí:
    /// chia theo tỷ lệ số lượng, dòng cuối nhận phần làm tròn.
    /// </summary>
    internal static async Task<List<SysLine>> SystemLinesAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction tx, int companyId, int wh, DateTime d,
        bool byBin, int? groupId, int? onlyItem)
    {
        var totals = (await conn.QueryAsync<(int ItemId, decimal Q, decimal V)>($"""
            select s.item_id, s.q, s.v from ({StockAt}) s join items it on it.id = s.item_id
            where it.item_type <> 'service' and (s.q <> 0 or s.v <> 0) and (@groupId::int is null or it.group_id = @groupId)
              and (@onlyItem::int is null or s.item_id = @onlyItem)
            order by it.code
            """, new { companyId, wh, d, groupId, onlyItem }, tx)).ToList();
        if (!byBin) return totals.Select(t => new SysLine(t.ItemId, null, t.Q, t.V)).ToList();
        var bins = (await conn.QueryAsync<BinQty>(BinQtyAt, new { companyId, wh, d, onlyItem }, tx)).ToLookup(b => b.ItemId);
        var result = new List<SysLine>();
        foreach (var t in totals)
        {
            var parts = bins[t.ItemId].Select(b => (b.BinId, b.Qty)).ToList();
            var pool = t.Q - parts.Sum(x => x.Qty);
            if (pool != 0 || parts.Count == 0) parts.Insert(0, (null, pool));
            decimal used = 0;
            for (var k = 0; k < parts.Count; k++)
            {
                var v = k == parts.Count - 1 ? t.V - used : t.Q != 0 ? decimal.Round(t.V * parts[k].Qty / t.Q, 2) : 0;
                used += v;
                result.Add(new SysLine(t.ItemId, parts[k].BinId, parts[k].Qty, v));
            }
        }
        return result;
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/stocktakes").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db, DateTime? from, DateTime? to) =>
        {
            var toDate = (to ?? DateTime.Today).Date;
            var fromDate = (from ?? new DateTime(toDate.Year, 1, 1)).Date;
            await using var conn = await db.OpenAsync();
            // Giá trị thừa / thiếu theo chênh lệch ròng từng mặt hàng (kiểm kê theo vị trí: để nhầm vị trí không tính).
            return Results.Ok(await conn.QueryAsync("""
                with li as (
                    select l.stocktake_id, l.item_id, sum(l.system_qty) as sq, sum(l.system_value) as sv, sum(l.actual_qty - l.system_qty) as dq
                    from stocktake_lines l join stocktakes s on s.id = l.stocktake_id
                    where s.company_id = @companyId and s.stocktake_date between @fromDate::date and @toDate::date
                    group by l.stocktake_id, l.item_id
                ), val as (
                    select li.stocktake_id,
                           coalesce(sum(case when li.dq > 0 then li.dq * case when li.sq > 0 and li.sv > 0 then round(li.sv / li.sq, 2) else it.purchase_price end end), 0) as surplus_value,
                           coalesce(sum(case when li.dq < 0 then -li.dq * li.sv / nullif(li.sq, 0) end), 0) as shortage_value
                    from li join items it on it.id = li.item_id group by li.stocktake_id
                )
                select s.id, s.stocktake_no, s.stocktake_date, s.warehouse_id, w.code as warehouse_code, w.name as warehouse_name, s.description, s.members,
                       s.status, 'draft' in (coalesce(sv.status, ''), coalesce(xv.status, '')) as unposted,
                       sv.voucher_no as surplus_voucher_no, s.surplus_voucher_id, xv.voucher_no as shortage_voucher_no, s.shortage_voucher_id,
                       s.by_bin, s.bin_move_id, bm.move_no as bin_move_no, count(l.id) as lines, count(l.actual_qty) as counted,
                       count(*) filter (where l.actual_qty is not null and l.actual_qty <> l.system_qty) as diff_lines,
                       coalesce(max(val.surplus_value), 0) as surplus_value, coalesce(max(val.shortage_value), 0) as shortage_value
                from stocktakes s join warehouses w on w.id = s.warehouse_id
                left join stocktake_lines l on l.stocktake_id = s.id left join val on val.stocktake_id = s.id
                left join vouchers sv on sv.id = s.surplus_voucher_id left join vouchers xv on xv.id = s.shortage_voucher_id
                left join bin_moves bm on bm.id = s.bin_move_id
                where s.company_id = @companyId and s.stocktake_date between @fromDate::date and @toDate::date
                group by s.id, w.code, w.name, sv.voucher_no, xv.voucher_no, sv.status, xv.status, bm.move_no
                order by s.stocktake_date desc, s.stocktake_no desc
                """, new { companyId = ctx.CompanyId(), fromDate, toDate }));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var header = await conn.QuerySingleOrDefaultAsync("""
                select s.*, w.code as warehouse_code, w.name as warehouse_name, sv.voucher_no as surplus_voucher_no, xv.voucher_no as shortage_voucher_no,
                       bm.move_no as bin_move_no, 'draft' in (coalesce(sv.status, ''), coalesce(xv.status, '')) as unposted
                from stocktakes s join warehouses w on w.id = s.warehouse_id
                left join vouchers sv on sv.id = s.surplus_voucher_id left join vouchers xv on xv.id = s.shortage_voucher_id
                left join bin_moves bm on bm.id = s.bin_move_id
                where s.id = @id and s.company_id = @companyId
                """, new { id, companyId = ctx.CompanyId() }) ?? throw new ErpException("Không tìm thấy biên bản kiểm kê.", 404);
            // Đếm mù (169): biên bản chưa xử lý còn dòng chưa nhập số thực tế → ẩn số sổ sách, đơn giá, chênh lệch.
            var hide = await conn.ExecuteScalarAsync<bool>("""
                select s.blind and s.status = 'draft' and exists (select 1 from stocktake_lines l where l.stocktake_id = s.id and l.actual_qty is null)
                from stocktakes s where s.id = @id
                """, new { id });
            var lines = await conn.QueryAsync("""
                with x as (
                select l.item_id, i.code as item_code, i.name as item_name, i.unit, g.name as group_name, i.cost_method,
                       l.system_qty, l.system_value,
                       -- Đơn giá vốn bình quân của mặt hàng trong kho (theo vị trí: mọi dòng của mặt hàng cùng đơn giá).
                       case when sum(l.system_qty) over w > 0 and sum(l.system_value) over w > 0 then round(sum(l.system_value) over w / sum(l.system_qty) over w, 2)
                            else i.purchase_price end as unit_cost, l.actual_qty, l.note,
                       l.actual_qty - l.system_qty as diff_qty, l.bin_id, b.code as bin_code, b.name as bin_name, l.abc_class
                from stocktake_lines l join items i on i.id = l.item_id left join item_groups g on g.id = i.group_id
                left join warehouse_bins b on b.id = l.bin_id
                where l.stocktake_id = @id
                window w as (partition by l.item_id)
                order by i.code, b.code nulls first)
                select item_id, item_code, item_name, unit, group_name, cost_method, case when @hide then null else system_qty end as system_qty,
                       case when @hide then null else system_value end as system_value, case when @hide then null else unit_cost end as unit_cost, actual_qty, note,
                       case when @hide then null else diff_qty end as diff_qty, bin_id, bin_code, bin_name, abc_class
                from x order by item_code, bin_code nulls first
                """, new { id, hide });
            return Results.Ok(new { header, lines, blind_hidden = hide });
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, StocktakeCreateInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouses where id = @w and company_id = @companyId)", new { w = i.WarehouseId, companyId }, tx))
                throw new ErpException("Kho không thuộc đơn vị đang làm việc.");
            var d = i.Date.Date;
            if (i.ByBin && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouse_bins where warehouse_id = @w)", new { w = i.WarehouseId }, tx))
                throw new ErpException("Kho chưa khai báo vị trí — không kiểm kê theo vị trí được.");
            var (id, no) = await CreateHeaderAsync(conn, tx, companyId, ctx.UserId(), i.WarehouseId, d, i.Description, i.Members, i.ByBin, false, false);
            // Mọi mặt hàng (không phải dịch vụ) đang có tồn sổ sách ở kho (theo vị trí: từng vị trí còn hàng + phần chưa xếp); lọc nhóm nếu chọn.
            var sys = await SystemLinesAsync(conn, tx, companyId, i.WarehouseId, d, i.ByBin, i.GroupId, null);
            foreach (var l in sys)
                await conn.ExecuteAsync("insert into stocktake_lines(stocktake_id, item_id, bin_id, system_qty, system_value) values (@id, @ItemId, @BinId, @Qty, @Value)",
                    new { id, l.ItemId, l.BinId, l.Qty, l.Value }, tx);
            var n = sys.Count;
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "stocktake", id, $"{no} ({n} mặt hàng)");
            await tx.CommitAsync();
            return Results.Ok(new { id, stocktake_no = no, lines = n, items = sys.Select(x => x.ItemId).Distinct().Count() });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, StocktakeUpdateInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await HeadAsync(conn, tx, companyId, id);
            if (h.Status != "draft") throw new ErpException("Biên bản đã xử lý chênh lệch, không sửa được.");
            await conn.ExecuteAsync("update stocktakes set description = @desc, members = @members, updated_by = @u, updated_at = now() where id = @id",
                new { id, desc = i.Description?.Trim(), members = i.Members?.Trim(), u = ctx.UserId() }, tx);
            foreach (var l in i.Lines ?? [])
            {
                if (l.ActualQty is < 0) throw new ErpException("Số thực tế không được âm.");
                if (l.BinId is not null && !h.ByBin) throw new ErpException("Biên bản không kiểm kê theo vị trí.");
                var n = await conn.ExecuteAsync("""
                    update stocktake_lines set actual_qty = @a, note = @note where stocktake_id = @id and item_id = @item and bin_id is not distinct from @bin
                    """, new { id, item = l.ItemId, bin = l.BinId, a = l.ActualQty, note = l.Note?.Trim() }, tx);
                if (n > 0) continue;
                // Mặt hàng có ở kho nhưng sổ sách không có tồn: thêm dòng, tồn sổ sách theo ngày kiểm kê.
                var ok = await conn.ExecuteScalarAsync<bool>("select exists(select 1 from items where id = @item and company_id = @companyId and item_type <> 'service')",
                    new { item = l.ItemId, companyId }, tx);
                if (!ok) throw new ErpException("Mặt hàng không hợp lệ (phải là hàng tồn kho của đơn vị).");
                if (l.BinId is int bid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouse_bins where id = @bid and warehouse_id = @w)",
                        new { bid, w = h.WarehouseId }, tx))
                    throw new ErpException("Vị trí không thuộc kho kiểm kê.");
                // Tồn sổ sách theo ngày kiểm kê (theo vị trí nếu biên bản theo vị trí; không có → 0).
                var sys = (await SystemLinesAsync(conn, tx, companyId, h.WarehouseId, h.StocktakeDate, h.ByBin, null, l.ItemId)).FirstOrDefault(x => x.BinId == l.BinId);
                await conn.ExecuteAsync("""
                    insert into stocktake_lines(stocktake_id, item_id, bin_id, system_qty, system_value, actual_qty, note) values (@id, @item, @bin, @q, @v, @a, @note)
                    """, new { id, item = l.ItemId, bin = l.BinId, q = sys?.Qty ?? 0, v = sys?.Value ?? 0, a = l.ActualQty, note = l.Note?.Trim() }, tx);
            }
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await HeadAsync(conn, tx, companyId, id);
            if (h.Status != "draft") throw new ErpException("Biên bản đã xử lý chênh lệch, không xoá được.");
            await conn.ExecuteAsync("delete from stocktakes where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "stocktake", id, h.StocktakeNo);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // Xử lý chênh lệch: thừa → phiếu nhập kho (Nợ TK kho / Có 3381) theo giá vốn bình quân tại kho; thiếu → phiếu xuất kho (Nợ 1381 / Có TK kho).
        g.MapPost("/{id:int}/finish", async (HttpContext ctx, Db db, TradeService trade, int id, StocktakeFinishInput i) =>
        {
            var companyId = ctx.CompanyId();
            var surplusAcc = string.IsNullOrWhiteSpace(i.SurplusAccount) ? "3381" : i.SurplusAccount.Trim();
            var shortageAcc = string.IsNullOrWhiteSpace(i.ShortageAccount) ? "1381" : i.ShortageAccount.Trim();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await HeadAsync(conn, tx, companyId, id);
            if (h.Status != "draft") throw new ErpException("Biên bản đã xử lý chênh lệch.");
            // Kiểm kê ghi nhận thực tế: phiếu điều chuyển / nhập thừa của biên bản không bị chặn vượt sức chứa vị trí (cờ chỉ trong giao dịch này).
            await BinEndpoints.SkipCapacityCheckAsync(conn, tx);
            var lines = (await conn.QueryAsync<Line>("""
                select l.item_id as "ItemId", i.code as "ItemCode", case when i.track_lot then 'specific' else i.cost_method end as "CostMethod", l.system_qty as "SystemQty", l.system_value as "SystemValue",
                       l.actual_qty as "ActualQty", i.purchase_price as "PurchasePrice", l.bin_id as "BinId", b.code as "BinCode",
                       i.track_serial as "TrackSerial", i.track_expiry as "TrackExpiry"
                from stocktake_lines l join items i on i.id = l.item_id left join warehouse_bins b on b.id = l.bin_id
                where l.stocktake_id = @id order by i.code, b.code nulls first
                """, new { id }, tx)).ToList();
            var missing = lines.Where(l => l.ActualQty is null).Select(l => l.BinCode is null ? l.ItemCode : $"{l.ItemCode} ({l.BinCode})").ToList();
            if (missing.Count > 0) throw new ErpException($"Còn {missing.Count} mặt hàng chưa nhập số thực tế: {string.Join(", ", missing.Take(10))}{(missing.Count > 10 ? "…" : "")}.");
            // Từng mặt hàng: để nhầm vị trí → điều chuyển vị trí; thừa / thiếu thật → nhập / xuất ở đúng vị trí (biên bản không theo vị trí: một dòng / mặt hàng).
            var moves = new List<(int ItemId, int? From, int? To, decimal Qty)>();
            var plus = new List<(Line L, int? Bin, decimal Qty, decimal Cost)>();
            var minus = new List<(Line L, int? Bin, decimal Qty)>();
            foreach (var g in lines.GroupBy(l => l.ItemId))
            {
                var first = g.First();
                decimal sq = g.Sum(l => l.SystemQty), sv = g.Sum(l => l.SystemValue);
                var cost = sq > 0 && sv > 0 ? decimal.Round(sv / sq, 2) : first.PurchasePrice;
                var rec = BinCount.Reconcile(g.Select(l => new BinCountDiff(l.BinId, l.ActualQty!.Value - l.SystemQty)));
                moves.AddRange(rec.Moves.Select(m => (g.Key, m.From, m.To, m.Quantity)));
                plus.AddRange(rec.Surplus.Select(x => (first, x.Bin, x.Quantity, cost)));
                minus.AddRange(rec.Shortage.Select(x => (first, x.Bin, x.Quantity)));
            }
            if (h.Cycle) await CycleCountEndpoints.EnsureToleranceAsync(conn, tx, companyId, id);
            var specific = minus.Where(m => m.L.CostMethod == "specific").Select(m => m.L.ItemCode).Distinct().ToList();
            if (specific.Count > 0)
                throw new ErpException($"Mặt hàng tính giá đích danh / theo dõi lô bị thiếu ({string.Join(", ", specific)}): lập phiếu xuất kho bằng tay để chọn lô, rồi kiểm kê lại.");
            // Serial, hạn dùng: biên bản chỉ có số lượng — tự lập phiếu sẽ lệch danh sách serial / thiếu hạn dùng của lô.
            var serial = plus.Select(x => x.L).Concat(minus.Select(x => x.L)).Where(l => l.TrackSerial).Select(l => l.ItemCode).Distinct().ToList();
            if (serial.Count > 0)
                throw new ErpException($"Mặt hàng theo dõi serial bị thừa / thiếu ({string.Join(", ", serial)}): lập phiếu nhập / xuất kho bằng tay để ghi serial, rồi kiểm kê lại.");
            var expiry = plus.Where(x => x.L.TrackExpiry).Select(x => x.L.ItemCode).Distinct().ToList();
            if (expiry.Count > 0)
                throw new ErpException($"Mặt hàng theo dõi hạn dùng bị thừa ({string.Join(", ", expiry)}): lập phiếu nhập kho bằng tay để ghi hạn dùng của lô, rồi kiểm kê lại.");
            long? surplusId = null, shortageId = null;
            int? moveId = null;
            string? moveNo = null;
            var desc = $"Xử lý chênh lệch kiểm kê {h.StocktakeNo} ngày {h.StocktakeDate:dd'/'MM'/'yyyy}";
            if (moves.Count > 0)
            {
                moveNo = await BinEndpoints.NextNoAsync(conn, tx, companyId, h.StocktakeDate);
                moveId = await conn.ExecuteScalarAsync<int>("""
                    insert into bin_moves(company_id, move_no, move_date, warehouse_id, description, created_by) values (@companyId, @moveNo, @d::date, @w, @desc, @u) returning id
                    """, new { companyId, moveNo, d = h.StocktakeDate, w = h.WarehouseId, desc = $"{desc} — hàng để nhầm vị trí", u = ctx.UserId() }, tx);
                var k = 0;
                foreach (var m in moves)
                    await conn.ExecuteAsync("""
                        insert into bin_move_lines(move_id, line_no, item_id, from_bin_id, to_bin_id, quantity, note) values (@moveId, @n, @ItemId, @From, @To, @Qty, 'Kiểm kê')
                        """, new { moveId, n = ++k, m.ItemId, m.From, m.To, m.Qty }, tx);
            }
            if (plus.Count > 0)
                surplusId = await trade.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), Doc("NK", h, surplusAcc, $"{desc} — hàng thừa", i.Post ?? true,
                    plus.Select(x => new TradeLineInput(x.L.ItemId, h.WarehouseId, null, "Thừa khi kiểm kê", x.Qty, x.Cost, null, null, null, null, null, null,
                        BinId: x.Bin)).ToList()));
            if (minus.Count > 0)
                shortageId = await trade.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), Doc("XK", h, shortageAcc, $"{desc} — hàng thiếu", i.Post ?? true,
                    minus.Select(x => new TradeLineInput(x.L.ItemId, h.WarehouseId, null, "Thiếu khi kiểm kê", x.Qty, null, null, null, null, null, null, null,
                        BinId: x.Bin)).ToList()));
            await BinEndpoints.EnsureBinBalancesAsync(conn, tx, companyId, moves.Select(m => (m.ItemId, h.WarehouseId)));
            await conn.ExecuteAsync("""
                update stocktakes set status = 'done', surplus_voucher_id = @surplusId, shortage_voucher_id = @shortageId, bin_move_id = @moveId,
                    updated_by = @u, updated_at = now()
                where id = @id
                """, new { id, surplusId, shortageId, moveId, u = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "finish", "stocktake", id, h.StocktakeNo);
            await tx.CommitAsync();
            var nos = await conn.QueryAsync<(long Id, string No)>("select id, voucher_no from vouchers where id = any(@ids)",
                new { ids = new[] { surplusId ?? 0, shortageId ?? 0 } });
            return Results.Ok(new
            {
                surplus_voucher_no = nos.FirstOrDefault(x => x.Id == surplusId).No, shortage_voucher_no = nos.FirstOrDefault(x => x.Id == shortageId).No,
                surplus_lines = plus.Count, shortage_lines = minus.Count, bin_move_no = moveNo, move_lines = moves.Count,
            });
        }).RequirePerm(Perm.VoucherPost);

        // Huỷ xử lý: xoá phiếu thừa / thiếu / điều chuyển của biên bản trong một giao dịch, biên bản về "Đang kiểm" (giữ số đếm) để sửa và xử lý lại.
        g.MapPost("/{id:int}/undo", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await HeadAsync(conn, tx, companyId, id);
            if (h.Status != "done") throw new ErpException("Biên bản chưa xử lý chênh lệch.");
            await VoucherService.EnsurePeriodOpen(conn, tx, companyId, h.StocktakeDate);
            var x = await conn.QuerySingleAsync<(long? Surplus, long? Shortage, int? Move)>(
                "select surplus_voucher_id, shortage_voucher_id, bin_move_id from stocktakes where id = @id", new { id }, tx);
            await conn.ExecuteAsync("""
                update stocktakes set status = 'draft', surplus_voucher_id = null, shortage_voucher_id = null, bin_move_id = null, updated_by = @u, updated_at = now()
                where id = @id
                """, new { id, u = ctx.UserId() }, tx);
            // Trả hàng thiếu về kho trước, rồi mới bỏ phiếu hàng thừa (hàng thừa đã xuất tiếp thì báo tồn âm, không huỷ được).
            if (x.Shortage is long sh) await TradeService.DeleteInTxAsync(conn, tx, companyId, sh);
            if (x.Surplus is long su) await TradeService.DeleteInTxAsync(conn, tx, companyId, su);
            var items = (await conn.QueryAsync<int>("select distinct item_id from stocktake_lines where stocktake_id = @id", new { id }, tx)).ToList();
            if (x.Move is int mv) await conn.ExecuteAsync("delete from bin_moves where id = @mv and company_id = @companyId", new { mv, companyId }, tx);
            await BinEndpoints.EnsureBinBalancesAsync(conn, tx, companyId, items.Select(i => (i, h.WarehouseId)));
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "undo", "stocktake", id, h.StocktakeNo);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        var r = api.MapGroup("/reports").RequireAuthorization().CompanyScope();

        // Tồn kho từng mặt hàng × kho tại ngày (web xoay thành bảng mỗi kho một cột).
        // Nhiều nhà máy (270): lọc theo nhà máy (kho thuộc nhà máy), mỗi dòng kèm nhà máy của kho để gộp theo nhà máy.
        r.MapGet("/stock-by-warehouse", async (HttpContext ctx, Db db, DateTime? date, int? groupId, int? plantId) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select x.item_id, i.code as item_code, i.name as item_name, i.unit, g.name as group_name, item_min_stock(i.id, null) as min_stock,
                       max(x.wmin) as warehouse_min, x.warehouse_id, w.code as warehouse_code, w.name as warehouse_name, w.plant_id, pl.code as plant_code, sum(x.q) as quantity, sum(x.v) as value
                from (
                    select item_id, warehouse_id, quantity as q, value as v, 0::numeric as wmin from item_openings where company_id = @companyId
                    union all
                    select item_id, warehouse_id, qty_in - qty_out, value_in - value_out, 0 from stock_entries where company_id = @companyId and posting_date <= @d::date
                    union all
                    select item_id, warehouse_id, 0, 0, min_stock from item_warehouse_levels where company_id = @companyId
                ) x join items i on i.id = x.item_id join warehouses w on w.id = x.warehouse_id left join item_groups g on g.id = i.group_id left join plants pl on pl.id = w.plant_id
                where (@groupId::int is null or i.group_id = @groupId) and (@plantId::int is null or w.plant_id = @plantId)
                group by x.item_id, i.id, g.name, x.warehouse_id, w.code, w.name, w.plant_id, pl.code
                having sum(x.q) <> 0 or sum(x.v) <> 0 or max(x.wmin) > 0
                order by i.code, w.code
                """, new { companyId = ctx.CompanyId(), d = (date ?? DateTime.Today).Date, groupId, plantId }));
        }).RequirePerm(Perm.ReportView);

        // Hàng chậm luân chuyển: còn tồn mà lâu chưa xuất (tính từ lần xuất gần nhất, chưa xuất lần nào thì từ lần nhập gần nhất / ngày bắt đầu).
        r.MapGet("/slow-moving", async (HttpContext ctx, Db db, DateTime? date, int? days, int? groupId) =>
        {
            var d = (date ?? DateTime.Today).Date;
            var minDays = days ?? 90;
            if (minDays < 0) throw new ErpException("Số ngày không được âm.");
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync(SlowSql, new { companyId = ctx.CompanyId(), d, minDays, groupId }));
        }).RequirePerm(Perm.ReportView);
    }

    /// <summary>Hàng còn tồn mà không xuất từ @minDays ngày (màn Hàng chậm luân chuyển và agent Tồn kho dùng chung).</summary>
    internal const string SlowSql = """
        with stock as (
            select item_id, sum(q) as q, sum(v) as v from (
                select item_id, quantity as q, value as v from item_openings where company_id = @companyId
                union all
                select item_id, qty_in - qty_out, value_in - value_out from stock_entries where company_id = @companyId and posting_date <= @d::date
            ) x group by item_id having sum(q) > 0
        ), moves as (
            select item_id, max(posting_date) filter (where qty_out > 0) as last_out, max(posting_date) filter (where qty_in > 0) as last_in,
                   sum(qty_out) filter (where posting_date > @d::date - 365) as out_12m
            from stock_entries where company_id = @companyId and posting_date <= @d::date and voucher_type <> 'CK'
            group by item_id
        )
        select s.item_id, i.code as item_code, i.name as item_name, i.unit, g.name as group_name, s.q as quantity, s.v as value,
               m.last_in::timestamp as last_in, m.last_out::timestamp as last_out, coalesce(m.out_12m, 0) as out_12m,
               (@d::date - coalesce(m.last_out, m.last_in, c.start_date)) as idle_days,
               case when coalesce(m.out_12m, 0) > 0 then round(s.q / (m.out_12m / 12.0), 1) end as months_of_stock
        from stock s join items i on i.id = s.item_id join companies c on c.id = i.company_id
        left join item_groups g on g.id = i.group_id left join moves m on m.item_id = s.item_id
        where (@d::date - coalesce(m.last_out, m.last_in, c.start_date)) >= @minDays and (@groupId::int is null or i.group_id = @groupId)
        order by s.v desc
        """;

    /// <summary>Lập đầu biên bản kiểm kê (số KK theo tháng). Biên bản đếm luân phiên (169): cycle, đếm mù blind.</summary>
    internal static async Task<(int Id, string No)> CreateHeaderAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction tx, int companyId, int userId,
        int warehouseId, DateTime d, string? description, string? members, bool byBin, bool cycle, bool blind)
    {
        var seq = await conn.ExecuteScalarAsync<int>("""
            insert into voucher_sequences(company_id, voucher_type, period, last_no) values (@companyId, 'KK', @p, 1)
            on conflict (company_id, voucher_type, period) do update set last_no = voucher_sequences.last_no + 1 returning last_no
            """, new { companyId, p = d.ToString("yyMM") }, tx);
        var no = VoucherRules.FormatNumber("KK", d, seq);
        var id = await conn.ExecuteScalarAsync<int>("""
            insert into stocktakes(company_id, stocktake_no, stocktake_date, warehouse_id, description, members, created_by, by_bin, cycle, blind)
            values (@companyId, @no, @d::date, @w, @desc, @members, @u, @byBin, @cycle, @blind) returning id
            """, new { companyId, no, d = d.Date, w = warehouseId, desc = description?.Trim(), members = members?.Trim(), u = userId, byBin, cycle, blind }, tx);
        return (id, no);
    }

    private static TradeInput Doc(string type, Head h, string header, string desc, bool post, List<TradeLineInput> lines)
        => new(type, null, h.StocktakeDate, h.StocktakeDate, null, null, null, null, desc, header, null, null, null, null, null, 0, post, lines);

    private static async Task<Head> HeadAsync(Npgsql.NpgsqlConnection conn, Npgsql.NpgsqlTransaction tx, int companyId, int id)
        => await conn.QuerySingleOrDefaultAsync<Head>("""
            select id as "Id", stocktake_no as "StocktakeNo", stocktake_date::timestamp as "StocktakeDate", warehouse_id as "WarehouseId", status as "Status",
                   by_bin as "ByBin", cycle as "Cycle", blind as "Blind"
            from stocktakes where id = @id and company_id = @companyId for update
            """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy biên bản kiểm kê.", 404);
}
