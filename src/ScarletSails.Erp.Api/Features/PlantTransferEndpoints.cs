using System.Data;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record PlantTransferLineInput(int ItemId, decimal Quantity, string? Note = null);
public sealed record PlantTransferInput(string? TransferNo, DateTime OrderDate, DateTime ShipDate, DateTime DueDate, int FromWarehouseId, int ToWarehouseId, string? Note, List<PlantTransferLineInput>? Lines);
public sealed record PlantMoveLineInput(int ItemId, decimal Quantity, List<string>? Serials = null, int? BinId = null, int? ToBinId = null);
/// <param name="Kind">ship xuất đi, receive nhận, return trả lại nơi xuất, loss hao hụt (ghi Nợ <paramref name="Account"/>).</param>
public sealed record PlantMoveInput(string? Kind, DateTime Date, List<PlantMoveLineInput>? Lines, string? Reason = null, string? Account = null, bool Post = true);

/// <summary>
/// Điều chuyển giữa các nhà máy (270): xuất khỏi kho đi → kho hàng đi đường → nhận ở kho đến. Mỗi bước một phiếu chuyển kho, hao hụt một phiếu xuất kho; hàng đi đường vẫn là tồn kho
/// của đơn vị. Không sinh doanh thu.
/// </summary>
public static class PlantTransferEndpoints
{
    private sealed record Head(int Id, string No, DateTime OrderDate, DateTime ShipDate, DateTime DueDate, int FromPlant, int ToPlant, int FromWh, int ToWh, int TransitWh, string Status);

    internal sealed record LineQty(int TransferId, int ItemId, decimal Ordered, decimal Shipped, decimal Received, decimal Returned, decimal Lost)
    {
        public decimal InTransit => Shipped - Received - Returned - Lost;
        /// <summary>Còn phải xuất: hàng trả lại tính như chưa xuất.</summary>
        public decimal ToShip => Math.Max(0, Ordered - (Shipped - Returned));
    }

    private static string? Clean(string? s, int max, string label)
    {
        s = string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        return s?.Length > max ? throw new ErpException($"{label} tối đa {max} ký tự.") : s;
    }

    internal static async Task<List<LineQty>> QuantitiesAsync(IDbConnection conn, IDbTransaction? tx, int[] ids)
        => (await conn.QueryAsync<LineQty>("""
            select l.transfer_id as "TransferId", l.item_id as "ItemId", l.quantity as "Ordered", coalesce(sum(t.quantity) filter (where m.kind = 'ship'), 0) as "Shipped",
                   coalesce(sum(t.quantity) filter (where m.kind = 'receive'), 0) as "Received", coalesce(sum(t.quantity) filter (where m.kind = 'return'), 0) as "Returned",
                   coalesce(sum(t.quantity) filter (where m.kind = 'loss'), 0) as "Lost"
            from plant_transfer_lines l left join plant_transfer_moves m on m.transfer_id = l.transfer_id left join trade_lines t on t.voucher_id = m.voucher_id and t.item_id = l.item_id
            where l.transfer_id = any(@ids) group by l.id order by l.transfer_id, l.line_no
            """, new { ids }, tx)).ToList();

    private static async Task<Head> LoadAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int id, bool lockRow = false)
        => await conn.QuerySingleOrDefaultAsync<Head>($"""
            select id as "Id", transfer_no as "No", order_date::timestamp as "OrderDate", ship_date::timestamp as "ShipDate", due_date::timestamp as "DueDate", from_plant_id as "FromPlant", to_plant_id as "ToPlant",
                   from_warehouse_id as "FromWh", to_warehouse_id as "ToWh", transit_warehouse_id as "TransitWh", status as "Status"
            from plant_transfers where id = @id and company_id = @companyId{(lockRow ? " for update" : "")}
            """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy lệnh điều chuyển.", 404);

    /// <summary>Phiếu của lệnh điều chuyển chỉ xoá qua màn Điều chuyển.</summary>
    internal static async Task EnsureVoucherFreeAsync(IDbConnection conn, IDbTransaction tx, long voucherId)
    {
        if (await conn.ExecuteScalarAsync<string?>("select t.transfer_no from plant_transfer_moves m join plant_transfers t on t.id = m.transfer_id where m.voucher_id = @voucherId", new { voucherId }, tx) is { } no)
            throw new ErpException($"Phiếu này do lệnh điều chuyển {no} lập. Muốn bỏ thì xoá lần xuất, nhận ở màn Điều chuyển giữa nhà máy.", 409);
    }

    /// <summary>Kho hàng đi đường của nhà máy nhận; chỉ dùng cho lệnh điều chuyển nên để ngừng dùng, không hiện ở ô chọn kho.</summary>
    private static async Task<int> TransitAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, PlantStore.PlantRow to)
    {
        await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('plants:' || @companyId))", new { companyId }, tx);
        if (await conn.ExecuteScalarAsync<int?>("select id from warehouses where plant_id = @Id and is_transit limit 1", new { to.Id }, tx) is int w) return w;
        var code = $"DD-{to.Code}";
        for (var n = 2; await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouses where company_id = @companyId and code = @code)", new { companyId, code }, tx); n++) code = $"DD{n}-{to.Code}";
        return await conn.ExecuteScalarAsync<int>("insert into warehouses(company_id, code, name, is_active, is_transit, plant_id) values (@companyId, @code, @name, false, true, @plant) returning id",
            new { companyId, code, name = $"Hàng đi đường đến {to.Name}", plant = to.Id }, tx);
    }

    /// <summary>Lập lệnh điều chuyển trong giao dịch có sẵn (màn điều chuyển, hoạch định).</summary>
    internal static async Task<(int Id, string No)> CreateInTxAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, PlantTransferInput i)
    {
        var x = await PlantStore.ContextAsync(conn, tx, companyId) ?? throw new ErpException("Đơn vị chưa bật nhiều nhà máy.");
        var (from, to) = await ValidateAsync(conn, tx, companyId, x, i);
        var transit = await TransitAsync(conn, tx, companyId, to);
        var no = Clean(i.TransferNo, 30, "Số lệnh");
        if (no is null)
        {
            var prefix = $"DC{i.OrderDate:yyMM}-";
            var last = await conn.ExecuteScalarAsync<int?>("""
                select max(substring(transfer_no from length(@prefix) + 1)::int) from plant_transfers where company_id = @companyId and transfer_no ~ ('^' || @prefix || '[0-9]{1,6}$')
                """, new { companyId, prefix }, tx) ?? 0;
            no = $"{prefix}{last + 1:000}";
        }
        else if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from plant_transfers where company_id = @companyId and transfer_no = @no)", new { companyId, no }, tx)) throw new ErpException($"Số lệnh {no} đã có.", 409);
        var id = await conn.ExecuteScalarAsync<int>("""
            insert into plant_transfers(company_id, transfer_no, order_date, ship_date, due_date, from_plant_id, to_plant_id, from_warehouse_id, to_warehouse_id, transit_warehouse_id, note, created_by)
            values (@companyId, @no, @od::date, @sd::date, @dd::date, @from, @to, @FromWarehouseId, @ToWarehouseId, @transit, @note, @userId) returning id
            """, new { companyId, no, od = i.OrderDate.Date, sd = i.ShipDate.Date, dd = i.DueDate.Date, from = from.Id, to = to.Id, i.FromWarehouseId, i.ToWarehouseId, transit, note = Clean(i.Note, 500, "Ghi chú"), userId }, tx);
        await SaveLinesAsync(conn, tx, id, i.Lines!);
        await Audit.WriteAsync(conn, tx, companyId, userId, "create", "plant_transfers", id, $"{no}: {from.Code} sang {to.Code}");
        return (id, no);
    }

    private static Task SaveLinesAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int id, List<PlantTransferLineInput> lines)
        => conn.ExecuteAsync("insert into plant_transfer_lines(transfer_id, line_no, item_id, quantity, note) values (@id, @n, @ItemId, @Quantity, @note)",
            lines.Select((l, n) => new { id, n = n + 1, l.ItemId, l.Quantity, note = Clean(l.Note, 300, "Ghi chú dòng") }).ToList(), tx);

    private static async Task<(PlantStore.PlantRow From, PlantStore.PlantRow To)> ValidateAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, PlantStore.Context x, PlantTransferInput i)
    {
        if (!x.WarehousePlant.TryGetValue(i.FromWarehouseId, out var fp) || !x.WarehousePlant.TryGetValue(i.ToWarehouseId, out var tp)) throw new ErpException("Chọn kho xuất và kho nhận của đơn vị.");
        if (fp == tp) throw new ErpException($"Hai kho cùng thuộc nhà máy {x.Get(fp).Code}. Dùng Phiếu chuyển kho.");
        if (i.ShipDate.Date < i.OrderDate.Date) throw new ErpException("Ngày xuất không được trước ngày lệnh.");
        if (i.DueDate.Date < i.ShipDate.Date) throw new ErpException("Ngày phải đến không được trước ngày xuất.");
        var lines = i.Lines ?? [];
        if (lines.Count == 0) throw new ErpException("Nhập ít nhất một mặt hàng.");
        if (lines.Any(l => l.Quantity <= 0 || decimal.Round(l.Quantity, 3) != l.Quantity)) throw new ErpException("Số lượng phải lớn hơn 0, tối đa 3 số lẻ.");
        if (lines.GroupBy(l => l.ItemId).Any(g => g.Count() > 1)) throw new ErpException("Một mặt hàng chỉ nhập một dòng.");
        var ids = lines.Select(l => l.ItemId).ToArray();
        if (await conn.ExecuteScalarAsync<int>("select count(*)::int from items where company_id = @companyId and id = any(@ids) and item_type <> 'service'", new { companyId, ids }, tx) != ids.Length)
            throw new ErpException("Chỉ điều chuyển mặt hàng có theo dõi kho của đơn vị.");
        return (x.Get(fp), x.Get(tp));
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/plant-transfers").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db, string? status) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync("""
                select t.id, t.transfer_no, t.order_date, t.ship_date, t.due_date, t.status, t.note, fp.code as from_plant, tp.code as to_plant, t.from_warehouse_id, t.to_warehouse_id,
                       fw.code as from_warehouse, tw.code as to_warehouse, (t.due_date < current_date) as past_due,
                       (select string_agg(i.code || ' × ' || trim_scale(l.quantity), ', ' order by l.line_no) from plant_transfer_lines l join items i on i.id = l.item_id where l.transfer_id = t.id) as items
                from plant_transfers t join plants fp on fp.id = t.from_plant_id join plants tp on tp.id = t.to_plant_id join warehouses fw on fw.id = t.from_warehouse_id join warehouses tw on tw.id = t.to_warehouse_id
                where t.company_id = @companyId and (@status::text is null or t.status = @status) and (@wh::int[] is null or t.from_warehouse_id = any(@wh) or t.to_warehouse_id = any(@wh))
                order by t.order_date desc, t.id desc limit 1000
                """, new { companyId = ctx.CompanyId(), status = status is "open" or "done" or "cancelled" ? status : null, wh = ctx.DataScope().Warehouses })).ToList();
            var q = (await QuantitiesAsync(conn, null, rows.Select(r => (int)r.id).ToArray())).ToLookup(l => l.TransferId);
            foreach (var r in rows)
            {
                var ls = q[(int)r.id].ToList();
                r.stage = r.status != "open" ? r.status : ls.All(l => l.Shipped == 0) ? "new" : ls.Any(l => l.InTransit > 0) ? "transit" : ls.Any(l => l.ToShip > 0) ? "partial" : "received";
                r.overdue = r.status == "open" && r.past_due && ls.Any(l => l.ToShip > 0 || l.InTransit > 0);
            }
            return Results.Ok(rows);
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var h = await LoadAsync(conn, null, ctx.CompanyId(), id);
            EnsureScope(ctx, h, null);
            var q = (await QuantitiesAsync(conn, null, [id])).ToDictionary(l => l.ItemId);
            var lines = (await conn.QueryAsync<(int ItemId, string Code, string Name, string Unit, bool Serial, string? Note)>(
                "select i.id, i.code, i.name, i.unit, i.track_serial, l.note from plant_transfer_lines l join items i on i.id = l.item_id where l.transfer_id = @id order by l.line_no", new { id })).ToList();
            var moves = await conn.QueryAsync("""
                select m.id, m.kind, m.move_date, m.reason, m.voucher_id, v.voucher_no, v.voucher_type, v.status as voucher_status, u.full_name as created_by_name,
                       (select string_agg(i.code || ' × ' || trim_scale(s.q), ', ' order by i.code) from (select item_id, sum(quantity) as q from trade_lines where voucher_id = m.voucher_id group by 1) s join items i on i.id = s.item_id) as items,
                       -- Phiếu xuất kho kiêm vận chuyển nội bộ (288): lần xuất, trả lại phải có phiếu đi kèm hàng.
                       e.id as einvoice_id, coalesce(e.status, 'none') as einvoice_status, case when e.invoice_no is not null then e.template_code || e.serial || ' số ' || lpad(e.invoice_no::text, 8, '0') end as einvoice_label
                from plant_transfer_moves m join vouchers v on v.id = m.voucher_id left join users u on u.id = m.created_by
                     left join lateral (select * from einvoices x where x.voucher_id = m.voucher_id and m.kind in ('ship', 'return')
                                        order by (x.status in ('cancelled','replaced')), (x.kind = 'replace' and x.status in ('draft','error')), x.id desc limit 1) e on true
                where m.transfer_id = @id order by m.move_date, m.id
                """, new { id });
            return Results.Ok(new
            {
                id = h.Id, transfer_no = h.No, order_date = h.OrderDate, ship_date = h.ShipDate, due_date = h.DueDate, from_warehouse_id = h.FromWh, to_warehouse_id = h.ToWh, status = h.Status,
                note = await conn.ExecuteScalarAsync<string?>("select note from plant_transfers where id = @id", new { id }), moves,
                lines = lines.Select(l => new
                {
                    item_id = l.ItemId, item_code = l.Code, item_name = l.Name, unit = l.Unit, track_serial = l.Serial, note = l.Note, quantity = q[l.ItemId].Ordered, shipped = q[l.ItemId].Shipped,
                    received = q[l.ItemId].Received, returned = q[l.ItemId].Returned, lost = q[l.ItemId].Lost, in_transit = q[l.ItemId].InTransit, to_ship = q[l.ItemId].ToShip,
                }),
            });
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        g.MapPost("", async (HttpContext ctx, Db db, PlantTransferInput i) =>
        {
            if (!ctx.DataScope().WarehouseOk(i.FromWarehouseId) && !ctx.DataScope().WarehouseOk(i.ToWarehouseId)) throw new ErpException("Cả hai kho ngoài phạm vi dữ liệu của bạn.", 403);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var (id, no) = await CreateInTxAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), i);
            await tx.CommitAsync();
            return Results.Ok(new { id, transfer_no = no });
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, PlantTransferInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await LoadAsync(conn, tx, companyId, id, true);
            EnsureScope(ctx, h, null);
            if (h.Status != "open") throw new ErpException($"Lệnh {h.No} đã {(h.Status == "done" ? "kết thúc" : "huỷ")}.");
            var x = await PlantStore.ContextAsync(conn, tx, companyId) ?? throw new ErpException("Đơn vị chưa bật nhiều nhà máy.");
            var (from, to) = await ValidateAsync(conn, tx, companyId, x, i);
            var q = await QuantitiesAsync(conn, tx, [id]);
            if (q.Any(l => l.Shipped > 0))
            {
                if (i.FromWarehouseId != h.FromWh || i.ToWarehouseId != h.ToWh) throw new ErpException("Lệnh đã xuất hàng nên không đổi kho được.");
                if (q.Any(l => l.Shipped > 0 && (i.Lines!.FirstOrDefault(n => n.ItemId == l.ItemId)?.Quantity ?? 0) < Math.Max(l.Shipped - l.Returned, 0.001m)))
                    throw new ErpException("Không bỏ mặt hàng đã xuất, số lượng không được nhỏ hơn số đã xuất đi.");
            }
            await conn.ExecuteAsync("""
                update plant_transfers set order_date = @od::date, ship_date = @sd::date, due_date = @dd::date, from_plant_id = @from, to_plant_id = @to, from_warehouse_id = @FromWarehouseId, to_warehouse_id = @ToWarehouseId,
                    transit_warehouse_id = @transit, note = @note where id = @id
                """, new { id, od = i.OrderDate.Date, sd = i.ShipDate.Date, dd = i.DueDate.Date, from = from.Id, to = to.Id, i.FromWarehouseId, i.ToWarehouseId,
                    transit = q.Any(l => l.Shipped > 0) ? h.TransitWh : await TransitAsync(conn, tx, companyId, to), note = Clean(i.Note, 500, "Ghi chú") }, tx);
            await conn.ExecuteAsync("delete from plant_transfer_lines where transfer_id = @id", new { id }, tx);
            await SaveLinesAsync(conn, tx, id, i.Lines!);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "plant_transfers", id, h.No);
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();

        // Kết thúc (phần chưa xuất bỏ), huỷ (chưa xuất gì), mở lại.
        g.MapPost("/{id:int}/status", async (HttpContext ctx, Db db, int id, ProductionStatusInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await LoadAsync(conn, tx, companyId, id, true);
            EnsureScope(ctx, h, null);
            if (i.Status is not ("open" or "done" or "cancelled")) throw new ErpException("Trạng thái không hợp lệ.");
            var q = await QuantitiesAsync(conn, tx, [id]);
            if (i.Status == "cancelled" && q.Any(l => l.Shipped > 0)) throw new ErpException("Lệnh đã xuất hàng nên không huỷ được. Nhận hết, trả lại hoặc ghi hao hụt rồi kết thúc.");
            if (i.Status == "done" && q.Any(l => l.InTransit > 0)) throw new ErpException("Còn hàng đang đi đường. Nhận, trả lại hoặc ghi hao hụt hết rồi mới kết thúc.");
            await conn.ExecuteAsync("update plant_transfers set status = @Status where id = @id", new { id, i.Status }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "status", "plant_transfers", id, $"{h.No}: {i.Status}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await LoadAsync(conn, tx, companyId, id, true);
            EnsureScope(ctx, h, null);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from plant_transfer_moves where transfer_id = @id)", new { id }, tx)) throw new ErpException("Lệnh đã có lần xuất, nhận nên không xoá được.", 409);
            await conn.ExecuteAsync("delete from plant_transfers where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "plant_transfers", id, h.No);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();

        g.MapPost("/{id:int}/moves", async (HttpContext ctx, Db db, TradeService trade, int id, PlantMoveInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            if (i.Post && !ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Bạn không có quyền ghi sổ chứng từ.", 403);
            var date = i.Date.Date;
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await LoadAsync(conn, tx, companyId, id, true);
            if (h.Status != "open") throw new ErpException($"Lệnh {h.No} đã {(h.Status == "done" ? "kết thúc" : "huỷ")}. Mở lại trước khi ghi thêm.");
            var (kind, label) = i.Kind switch
            {
                "ship" => ("ship", "Xuất điều chuyển"), "receive" => ("receive", "Nhận điều chuyển"), "return" => ("return", "Trả lại hàng điều chuyển"), "loss" => ("loss", "Hao hụt khi điều chuyển"),
                _ => throw new ErpException("Chọn xuất, nhận, trả lại hoặc hao hụt."),
            };
            EnsureScope(ctx, h, kind is "ship" or "return" ? h.FromWh : h.ToWh);
            if (date < h.OrderDate) throw new ErpException("Ngày không được trước ngày lệnh.");
            if (kind != "ship" && await conn.ExecuteScalarAsync<DateTime?>("select min(move_date)::timestamp from plant_transfer_moves where transfer_id = @id and kind = 'ship'", new { id }, tx) is DateTime first && date < first)
                throw new ErpException($"Ngày không được trước ngày xuất {first:dd'/'MM'/'yyyy}.");
            var reason = Clean(i.Reason, 500, "Lý do");
            if (kind is "return" or "loss" && reason is null) throw new ErpException(kind == "loss" ? "Nhập lý do hao hụt." : "Nhập lý do trả lại.");
            var account = kind == "loss" ? Clean(i.Account, 20, "Tài khoản") ?? throw new ErpException("Chọn tài khoản ghi phần hao hụt.") : null;
            var src = (i.Lines ?? []).Where(l => l.Quantity != 0).ToList();
            if (src.Count == 0) throw new ErpException("Nhập số lượng của ít nhất một mặt hàng.");
            if (src.GroupBy(l => l.ItemId).Any(x => x.Count() > 1)) throw new ErpException("Một mặt hàng chỉ nhập một dòng.");
            var q = (await QuantitiesAsync(conn, tx, [id])).ToDictionary(l => l.ItemId);
            var items = await SubcontractEndpoints.ItemsAsync(conn, tx, companyId, src.Select(l => l.ItemId));
            var (from, to) = kind switch { "ship" => (h.FromWh, (int?)h.TransitWh), "receive" => (h.TransitWh, h.ToWh), "return" => (h.TransitWh, h.FromWh), _ => (h.TransitWh, null) };
            var lines = new List<SubcontractEndpoints.StockLine>();
            for (var n = 0; n < src.Count; n++)
            {
                var l = src[n];
                if (!q.TryGetValue(l.ItemId, out var k)) throw new ErpException("Có mặt hàng không thuộc lệnh điều chuyển.");
                var it = items[l.ItemId];
                if (l.Quantity < 0 || decimal.Round(l.Quantity, 3) != l.Quantity) throw new ErpException($"{it.Code}: số lượng phải lớn hơn 0, tối đa 3 số lẻ.");
                var max = kind == "ship" ? k.ToShip : k.InTransit;
                if (l.Quantity > max) throw new ErpException(kind == "ship" ? $"{it.Code}: chỉ còn {max:0.###} phải xuất." : $"{it.Code}: đang đi đường {max:0.###}, không ghi nhiều hơn được.");
                var serials = SerialRules.Normalize(it.Code, l.Serials);
                // Nhận, trả hết số đang đi đường: serial chính là các serial của lệnh còn ở kho đi đường.
                if (it.TrackSerial && serials.Count == 0 && kind != "ship" && l.Quantity == k.InTransit) serials = await InTransitSerialsAsync(conn, tx, id, l.ItemId);
                lines.Add(new(l.ItemId, l.Quantity, from, null, null, serials.Count > 0 ? serials : null, kind == "ship" ? l.BinId : null, n, kind is "receive" or "return" ? l.ToBinId : null));
            }
            lines = await SubcontractEndpoints.AutoLotsAsync(conn, tx, companyId, lines, date, items);
            var desc = $"{label} {h.No}{(reason is null ? "" : $": {reason}")}";
            var vid = await trade.SaveInTxAsync(conn, tx, companyId, userId, new TradeInput(kind == "loss" ? "XK" : "CK", null, date, date, null, null, null, null, desc, account, null, null, null, null, null, 0, i.Post,
                lines.Select(l => new TradeLineInput(l.ItemId, l.WarehouseId, to, null, l.Quantity, null, null, null, null, null, null, null, l.SourceLineId, l.SourceOpeningId, Serials: l.Serials, BinId: l.BinId,
                    ToBinId: l.ToBinId)).ToList(), "VND", 1) { PlantTransferId = id });
            await TradeService.EnsureVoucherLotsAsync(conn, tx, companyId, vid);
            await SerialStore.EnsureAsync(conn, tx, companyId, vid, []);
            var mid = await conn.ExecuteScalarAsync<int>("insert into plant_transfer_moves(transfer_id, kind, move_date, voucher_id, reason, created_by) values (@id, @kind, @date::date, @vid, @reason, @userId) returning id",
                new { id, kind, date, vid, reason, userId }, tx);
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, kind, "plant_transfers", id, $"{h.No}: {label.ToLowerInvariant()}, {no}");
            await tx.CommitAsync();
            return Results.Ok(new { id = mid, voucher_id = vid, voucher_no = no });
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();

        g.MapDelete("/moves/{mid:int}", async (HttpContext ctx, Db db, int mid) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var m = await conn.QuerySingleOrDefaultAsync<(int TransferId, string Kind, long VoucherId)>("""
                select m.transfer_id, m.kind, m.voucher_id from plant_transfer_moves m join plant_transfers t on t.id = m.transfer_id where m.id = @mid and t.company_id = @companyId
                """, new { mid, companyId }, tx);
            if (m.TransferId == 0) throw new ErpException("Không tìm thấy lần xuất, nhận.", 404);
            var h = await LoadAsync(conn, tx, companyId, m.TransferId, true);
            EnsureScope(ctx, h, m.Kind is "ship" or "return" ? h.FromWh : h.ToWh);
            if (h.Status != "open") throw new ErpException($"Lệnh {h.No} không còn mở. Mở lại trước khi xoá.");
            var v = await conn.QuerySingleAsync<(string No, string Status)>("select voucher_no, status from vouchers where id = @VoucherId", new { m.VoucherId }, tx);
            if (v.Status == "posted" && !ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Phiếu đã ghi sổ, cần quyền ghi sổ để xoá.", 403);
            await conn.ExecuteAsync("delete from plant_transfer_moves where id = @mid", new { mid }, tx);
            if ((await QuantitiesAsync(conn, tx, [h.Id])).Any(l => l.InTransit < 0)) throw new ErpException("Đã có lần nhận, trả hoặc hao hụt của hàng này. Xoá các lần đó trước.", 409);
            await TradeService.DeleteInTxAsync(conn, tx, companyId, m.VoucherId);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete-move", "plant_transfers", h.Id, $"{h.No}: {v.No}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();
    }

    private static void EnsureScope(HttpContext ctx, Head h, int? warehouse)
    {
        var s = ctx.DataScope();
        if (warehouse is int w ? !s.WarehouseOk(w) : !s.WarehouseOk(h.FromWh) && !s.WarehouseOk(h.ToWh)) throw new ErpException("Kho của lệnh điều chuyển ngoài phạm vi dữ liệu của bạn.", 403);
    }

    private static async Task<List<string>> InTransitSerialsAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int transferId, int itemId)
    {
        var rows = (await conn.QueryAsync<(string Kind, string Serial)>("""
            select m.kind, s.serial_no from plant_transfer_moves m join trade_lines t on t.voucher_id = m.voucher_id join trade_line_serials x on x.trade_line_id = t.id join serials s on s.id = x.serial_id
            where m.transfer_id = @transferId and t.item_id = @itemId
            """, new { transferId, itemId }, tx)).ToList();
        var gone = rows.Where(r => r.Kind != "ship").Select(r => r.Serial).ToHashSet();
        return [.. rows.Where(r => r.Kind == "ship" && !gone.Contains(r.Serial)).Select(r => r.Serial).Distinct()];
    }

    /// <summary>
    /// Lệnh điều chuyển đang mở cho hoạch định, khả năng đáp ứng: hàng đang đi đường và chưa xuất về kho nhận ngày phải đến; phần chưa xuất trừ ở kho đi ngày xuất.
    /// Nơi dùng phải bỏ kho hàng đi đường khỏi tồn kho.
    /// </summary>
    internal static async Task<(List<MrpFlow> Supplies, List<MrpFlow> Demands)> FlowsAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId)
    {
        var (supplies, demands) = (new List<MrpFlow>(), new List<MrpFlow>());
        var heads = (await conn.QueryAsync<(int Id, string No, DateTime Ship, DateTime Due, int FromWh, int ToWh)>("""
            select id, transfer_no, ship_date::timestamp, due_date::timestamp, from_warehouse_id, to_warehouse_id from plant_transfers where company_id = @companyId and status = 'open'
            """, new { companyId }, tx)).ToDictionary(h => h.Id);
        if (heads.Count == 0) return (supplies, demands);
        foreach (var l in await QuantitiesAsync(conn, tx, [.. heads.Keys]))
        {
            var h = heads[l.TransferId];
            if (l.InTransit + l.ToShip > 0) supplies.Add(new MrpFlow(l.ItemId, h.Due, l.InTransit + l.ToShip, "TR", $"Điều chuyển {h.No}") { Warehouse = h.ToWh, Doc = h.Id });
            if (l.ToShip > 0) demands.Add(new MrpFlow(l.ItemId, h.Ship, l.ToShip, "TR", $"Điều chuyển {h.No}") { Warehouse = h.FromWh, Doc = h.Id });
        }
        return (supplies, demands);
    }
}
