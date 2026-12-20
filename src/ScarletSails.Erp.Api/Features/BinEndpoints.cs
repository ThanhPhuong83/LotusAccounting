using System.Data;
using System.Globalization;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record BinMoveLineInput(int ItemId, int? FromBinId, int? ToBinId, decimal Quantity, string? Note);
public sealed record BinMoveInput(string? MoveNo, DateTime MoveDate, int WarehouseId, string? Description, List<BinMoveLineInput> Lines);

/// <summary>
/// Vị trí trong kho (148): danh mục ngăn / kệ theo kho; vị trí trên dòng chứng từ hàng (kiểm vị trí thuộc kho, kho bắt buộc ghi vị trí); phiếu điều chuyển vị trí
/// trong cùng kho (chỉ số lượng); tồn theo vị trí, sổ chi tiết vị trí; tồn từng vị trí không được âm tại bất kỳ ngày nào.
/// </summary>
public static class BinEndpoints
{
    internal static readonly CrudSpec Spec = new("/warehouse-bins", "warehouse_bins", "vị trí kho",
    [
        new("warehouse_id", "Kho", FieldType.Int, Required: true),
        new("code", "Mã vị trí", Required: true, MaxLength: 30),
        new("name", "Tên / mô tả", MaxLength: 200),
        new("note", "Ghi chú", MaxLength: 500),
        new("capacity", "Sức chứa", FieldType.Decimal),
        new("capacity_block", "Chặn khi vượt sức chứa", FieldType.Bool),
        new("is_active", "Đang dùng", FieldType.Bool),
    ],
    """
    with f as (
        select bin_id, item_id, qty_in - qty_out as q from stock_entries where company_id = @company_id and bin_id is not null
        union all
        select l.from_bin_id, l.item_id, -l.quantity from bin_moves m join bin_move_lines l on l.move_id = m.id where m.company_id = @company_id and l.from_bin_id is not null
        union all
        select l.to_bin_id, l.item_id, l.quantity from bin_moves m join bin_move_lines l on l.move_id = m.id where m.company_id = @company_id and l.to_bin_id is not null
    ), y as (select bin_id, item_id, sum(q) as q from f group by bin_id, item_id),
    q as (select bin_id, sum(q) as qty, count(*) filter (where q <> 0)::int as items from y group by bin_id)
    select b.id, b.warehouse_id, w.code as warehouse_code, w.name as warehouse_name, b.code, b.name, b.note, b.is_active,
           coalesce(q.qty, 0) as quantity, coalesce(q.items, 0) as items, b.capacity, b.capacity_block,
           b.capacity - coalesce(q.qty, 0) as free, round(100 * coalesce(q.qty, 0) / b.capacity, 1) as fill_pct
    from warehouse_bins b join warehouses w on w.id = b.warehouse_id left join q on q.bin_id = b.id
    where b.company_id = @company_id order by w.code, b.code
    """, Validate);

    private static async Task Validate(IDbConnection conn, int companyId, Dictionary<string, object?> v)
    {
        v["code"] = ((string)v["code"]!).Trim().ToUpperInvariant();
        // Sức chứa: số dương, tối đa 3 số lẻ; không có sức chứa thì không chặn.
        if (v.TryGetValue("capacity", out var cap) && cap is decimal c && (c <= 0 || decimal.Round(c, 3) != c))
            throw new ErpException("Sức chứa phải lớn hơn 0, tối đa 3 số lẻ (để trống = không giới hạn).");
        if (v.ContainsKey("capacity_block") && (!v.TryGetValue("capacity", out var c2) || c2 is null)) v["capacity_block"] = false;
        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouses where id = @w and company_id = @companyId)", new { w = v["warehouse_id"], companyId }))
            throw new ErpException("Kho không thuộc đơn vị đang làm việc.");
        var id = v.TryGetValue("id", out var x) ? x as int? : null;
        if (id is int bid && await conn.ExecuteScalarAsync<int?>("select warehouse_id from warehouse_bins where id = @bid and company_id = @companyId", new { bid, companyId })
                is int oldWh && oldWh != (int)v["warehouse_id"]!
            && await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from trade_lines where bin_id = @bid or to_bin_id = @bid)
                    or exists(select 1 from bin_move_lines where from_bin_id = @bid or to_bin_id = @bid)
                """, new { bid }))
            throw new ErpException("Vị trí đã có chứng từ — không đổi sang kho khác được (lập vị trí mới ở kho kia).");
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouse_bins where warehouse_id = @w and code = @code and id <> coalesce(@id, 0))",
                new { w = v["warehouse_id"], code = v["code"], id }))
            throw new ErpException($"Kho đã có vị trí {v["code"]}.", 409);
    }

    /// <summary>
    /// Luồng số lượng theo vị trí: bút toán kho (bin_id), tồn đầu kỳ (chưa xếp vị trí, ngày trước ngày bắt đầu), phiếu điều chuyển vị trí (đi âm, đến dương).
    /// </summary>
    private const string FlowSql = """
        flow as (
            select s.item_id, s.warehouse_id, s.bin_id, s.posting_date as d, s.qty_in - s.qty_out as q, s.voucher_type || ' ' || s.voucher_no as doc,
                   s.voucher_id, null::int as move_id, s.id as seq
            from stock_entries s where s.company_id = @companyId and s.qty_in - s.qty_out <> 0
            union all
            select o.item_id, o.warehouse_id, null, c.start_date - 1, o.quantity, 'Tồn đầu kỳ', null, null, 0
            from item_openings o join companies c on c.id = o.company_id where o.company_id = @companyId and o.quantity <> 0
            union all
            select l.item_id, m.warehouse_id, l.from_bin_id, m.move_date, -l.quantity, 'Điều chuyển vị trí ' || m.move_no, null, m.id, l.id
            from bin_moves m join bin_move_lines l on l.move_id = m.id where m.company_id = @companyId
            union all
            select l.item_id, m.warehouse_id, l.to_bin_id, m.move_date, l.quantity, 'Điều chuyển vị trí ' || m.move_no, null, m.id, l.id
            from bin_moves m join bin_move_lines l on l.move_id = m.id where m.company_id = @companyId
        )
        """;

    public static void Map(RouteGroupBuilder api)
    {
        var cat = api.MapGroup("").RequireAuthorization().CompanyScope();
        SimpleCrud.Map(cat, Spec, Perm.CatView, Perm.CatEdit);

        // Tồn từng vị trí của một mặt hàng trong kho (ô chọn vị trí trên chứng từ).
        cat.MapGet("/warehouse-bins/stock", async (HttpContext ctx, Db db, int warehouseId, int itemId, DateTime? date) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync($"""
                with {FlowSql}
                select b.id as bin_id, b.code, b.name, b.is_active, coalesce(sum(f.q), 0) as quantity
                from warehouse_bins b left join flow f on f.bin_id = b.id and f.item_id = @itemId and f.d <= @d::date
                where b.company_id = @companyId and b.warehouse_id = @warehouseId
                group by b.id order by coalesce(sum(f.q), 0) desc, b.code
                """, new { companyId = ctx.CompanyId(), warehouseId, itemId, d = (date ?? DateTime.Today).Date }));
        }).RequirePerm(Perm.VoucherView);

        // Tồn mọi vị trí × mặt hàng tại ngày (gợi ý tồn trên ô vị trí của màn chứng từ).
        cat.MapGet("/warehouse-bins/on-hand", async (HttpContext ctx, Db db, DateTime? date) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync($"""
                with {FlowSql}
                select bin_id, item_id, sum(q) as quantity from flow where bin_id is not null and d <= @d::date
                group by bin_id, item_id having sum(q) <> 0
                """, new { companyId = ctx.CompanyId(), d = (date ?? DateTime.Today).Date }));
        }).RequirePerm(Perm.VoucherView);

        var r = api.MapGroup("/reports").RequireAuthorization().CompanyScope();

        // Tồn kho theo vị trí tại ngày (số lượng); vị trí trống = chưa xếp vị trí.
        r.MapGet("/bin-stock", async (HttpContext ctx, Db db, DateTime? date, int? warehouseId, int? binId, int? itemId, int? groupId) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync($"""
                with {FlowSql}
                select f.warehouse_id, w.code as warehouse_code, w.name as warehouse_name, f.bin_id, b.code as bin_code, b.name as bin_name,
                       f.item_id, i.code as item_code, i.name as item_name, i.unit, g.name as group_name, sum(f.q) as quantity
                from flow f join warehouses w on w.id = f.warehouse_id join items i on i.id = f.item_id left join item_groups g on g.id = i.group_id
                left join warehouse_bins b on b.id = f.bin_id
                where f.d <= @d::date and (@warehouseId::int is null or f.warehouse_id = @warehouseId) and (@binId::int is null or f.bin_id = @binId)
                  and (@itemId::int is null or f.item_id = @itemId) and (@groupId::int is null or i.group_id = @groupId)
                group by f.warehouse_id, w.code, w.name, f.bin_id, b.code, b.name, f.item_id, i.code, i.name, i.unit, g.name
                having sum(f.q) <> 0
                order by w.code, b.code nulls first, i.code
                """, new { companyId = ctx.CompanyId(), d = (date ?? DateTime.Today).Date, warehouseId, binId, itemId, groupId }));
        }).RequirePerm(Perm.ReportView);

        // Sổ chi tiết vị trí: mặt hàng × kho × vị trí (unassigned = chưa xếp vị trí) — tồn đầu, từng lần nhập / xuất / điều chuyển, tồn lũy kế.
        r.MapGet("/bin-ledger", async (HttpContext ctx, Db db, int itemId, int warehouseId, int? binId, bool? unassigned, DateTime? from, DateTime? to) =>
        {
            var toDate = (to ?? DateTime.Today).Date;
            var fromDate = (from ?? new DateTime(toDate.Year, toDate.Month, 1)).Date;
            if (fromDate > toDate) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            if (binId is null && unassigned != true) throw new ErpException("Chọn vị trí (hoặc chưa xếp vị trí).");
            var bin = unassigned == true ? null : binId;
            await using var conn = await db.OpenAsync();
            var p = new { companyId = ctx.CompanyId(), itemId, warehouseId, bin, fromDate, toDate };
            var opening = await conn.ExecuteScalarAsync<decimal>($"""
                with {FlowSql}
                select coalesce(sum(q), 0) from flow where item_id = @itemId and warehouse_id = @warehouseId and bin_id is not distinct from @bin and d < @fromDate::date
                """, p);
            var rows = (await conn.QueryAsync<(DateTime D, string Doc, long? VoucherId, int? MoveId, decimal Q, string? Description)>($"""
                with {FlowSql}
                select f.d::timestamp, f.doc, f.voucher_id, f.move_id, f.q, coalesce(v.description, m.description)
                from flow f left join vouchers v on v.id = f.voucher_id left join bin_moves m on m.id = f.move_id
                where f.item_id = @itemId and f.warehouse_id = @warehouseId and f.bin_id is not distinct from @bin and f.d between @fromDate::date and @toDate::date
                order by f.d, case when f.q > 0 then 0 else 1 end, f.seq
                """, p)).ToList();
            var bal = opening;
            return Results.Ok(new
            {
                opening,
                lines = rows.Select(x =>
                {
                    bal += x.Q;
                    return new { date = x.D, doc = x.Doc, voucher_id = x.VoucherId, move_id = x.MoveId, description = x.Description,
                        qty_in = Math.Max(x.Q, 0), qty_out = Math.Max(-x.Q, 0), balance = bal };
                }).ToList(),
                closing = bal,
            });
        }).RequirePerm(Perm.ReportView);

        MapMoves(api.MapGroup("/bin-moves").RequireAuthorization().CompanyScope());
    }

    private static void MapMoves(RouteGroupBuilder g)
    {
        g.MapGet("", async (HttpContext ctx, Db db, DateTime? from, DateTime? to, int? warehouseId) =>
        {
            var toDate = (to ?? DateTime.Today).Date;
            var fromDate = (from ?? new DateTime(toDate.Year, 1, 1)).Date;
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select m.id, m.move_no, m.move_date, m.warehouse_id, w.code as warehouse_code, w.name as warehouse_name, m.description,
                       (select count(*) from bin_move_lines l where l.move_id = m.id)::int as line_count,
                       (select sum(l.quantity) from bin_move_lines l where l.move_id = m.id) as quantity, u.full_name as created_by_name
                from bin_moves m join warehouses w on w.id = m.warehouse_id left join users u on u.id = m.created_by
                where m.company_id = @companyId and m.move_date between @fromDate::date and @toDate::date and (@warehouseId::int is null or m.warehouse_id = @warehouseId)
                order by m.move_date desc, m.move_no desc
                """, new { companyId = ctx.CompanyId(), fromDate, toDate, warehouseId }));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var h = await conn.QuerySingleOrDefaultAsync("""
                select m.id, m.move_no, m.move_date, m.warehouse_id, w.code as warehouse_code, w.name as warehouse_name, m.description
                from bin_moves m join warehouses w on w.id = m.warehouse_id where m.id = @id and m.company_id = @companyId
                """, new { id, companyId = ctx.CompanyId() }) ?? throw new ErpException("Không tìm thấy phiếu điều chuyển vị trí.", 404);
            var lines = await conn.QueryAsync("""
                select l.id, l.line_no, l.item_id, i.code as item_code, i.name as item_name, i.unit, l.from_bin_id, fb.code as from_bin_code,
                       l.to_bin_id, tb.code as to_bin_code, l.quantity, l.note
                from bin_move_lines l join items i on i.id = l.item_id left join warehouse_bins fb on fb.id = l.from_bin_id
                left join warehouse_bins tb on tb.id = l.to_bin_id where l.move_id = @id order by l.line_no
                """, new { id });
            return Results.Ok(new { header = h, lines });
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, BinMoveInput i) => Results.Ok(await SaveMoveAsync(db, ctx.CompanyId(), ctx.UserId(), null, i)))
            .RequirePerm(Perm.VoucherEdit);
        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, BinMoveInput i) => Results.Ok(await SaveMoveAsync(db, ctx.CompanyId(), ctx.UserId(), id, i)))
            .RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var m = await conn.QuerySingleOrDefaultAsync<(string No, int Wh)>("select move_no, warehouse_id from bin_moves where id = @id and company_id = @companyId for update",
                new { id, companyId }, tx);
            if (m.No is null) throw new ErpException("Không tìm thấy phiếu điều chuyển vị trí.", 404);
            await EnsureNotStocktakeAsync(conn, tx, id);
            await EnsureNotWmsAsync(conn, tx, id);
            var items = (await conn.QueryAsync<int>("select distinct item_id from bin_move_lines where move_id = @id", new { id }, tx)).ToList();
            await conn.ExecuteAsync("delete from bin_moves where id = @id", new { id }, tx);
            await EnsureBinBalancesAsync(conn, tx, companyId, items.Select(x => (x, m.Wh)));
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "bin_moves", id, m.No);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);
    }

    /// <summary>Phiếu điều chuyển do xử lý kiểm kê lập: chỉ bỏ bằng Huỷ xử lý ở biên bản.</summary>
    private static async Task EnsureNotStocktakeAsync(IDbConnection conn, IDbTransaction tx, int moveId)
    {
        if (await conn.ExecuteScalarAsync<string?>("select stocktake_no from stocktakes where bin_move_id = @moveId limit 1", new { moveId }, tx) is { } no)
            throw new ErpException($"Phiếu này do biên bản kiểm kê {no} lập — hãy Huỷ xử lý ở màn Kiểm kê kho.", 409);
    }

    private static async Task<object> SaveMoveAsync(Db db, int companyId, int userId, int? id, BinMoveInput i)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        if (id is int own) await OwnRecord.EnsureAsync(conn, tx, "bin_moves", own, companyId, "Không tìm thấy phiếu điều chuyển vị trí.");
        if (id is int eid) await EnsureNotWmsAsync(conn, tx, eid);
        var r = await SaveMoveInTxAsync(conn, tx, companyId, userId, id, i);
        await tx.CommitAsync();
        return new { id = r.Id, move_no = r.No };
    }

    /// <summary>Phiếu do xác nhận cất hàng (WMS, 307) lập: chỉ bỏ bằng Huỷ cất ở màn Nhận hàng, việc kho.</summary>
    internal static async Task EnsureNotWmsAsync(IDbConnection conn, IDbTransaction tx, int moveId)
    {
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from wms_tasks where bin_move_id = @moveId)", new { moveId }, tx))
            throw new ErpException("Phiếu này do xác nhận cất hàng trên máy cầm tay lập — hãy Huỷ cất ở màn Nhận hàng, việc kho.", 409);
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from wms_pick_tasks where bin_move_id = @moveId)", new { moveId }, tx))
            throw new ErpException("Phiếu này do xác nhận soạn hàng trên máy cầm tay lập — hãy Huỷ việc đã lấy ở màn Soạn hàng, giao hàng.", 409);
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from wms_replenishments where bin_move_id = @moveId)", new { moveId }, tx))
            throw new ErpException("Phiếu này do xác nhận bổ sung ô trên máy cầm tay lập — hãy Huỷ đã chuyển ở màn Nhận hàng, việc kho, thẻ Bổ sung ô soạn.", 409);
    }

    /// <summary>Lưu phiếu điều chuyển vị trí trong giao dịch của bên gọi (không commit) — cất hàng trên máy cầm tay (307).</summary>
    internal static async Task<(int Id, string No)> SaveMoveInTxAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int? id, BinMoveInput i)
    {
        var lines = (i.Lines ?? []).ToList();
        BinRules.ValidateMove(lines.Select(l => new BinMoveLine(l.ItemId, l.FromBinId, l.ToBinId, l.Quantity)).ToList());
        var date = i.MoveDate.Date;
        var start = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId }, tx);
        if (date < start) throw new ErpException("Ngày điều chuyển trước ngày bắt đầu sử dụng phần mềm.");
        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouses where id = @w and company_id = @companyId)", new { w = i.WarehouseId, companyId }, tx))
            throw new ErpException("Kho không thuộc đơn vị đang làm việc.");
        var itemIds = lines.Select(l => l.ItemId).Distinct().ToArray();
        if (await conn.ExecuteScalarAsync<int>("select count(*) from items where company_id = @companyId and id = any(@itemIds) and item_type <> 'service'",
                new { companyId, itemIds }, tx) != itemIds.Length)
            throw new ErpException("Mặt hàng phải là hàng tồn kho của đơn vị.");
        var binIds = lines.SelectMany(l => new[] { l.FromBinId, l.ToBinId }).OfType<int>().Distinct().ToArray();
        if (await conn.ExecuteScalarAsync<int>("select count(*) from warehouse_bins where company_id = @companyId and warehouse_id = @w and id = any(@binIds)",
                new { companyId, w = i.WarehouseId, binIds }, tx) != binIds.Length)
            throw new ErpException("Vị trí phải thuộc kho của phiếu.");
        int? oldWh = null;
        List<int> oldItems = [];
        string no;
        var isNew = id is null;
        if (id is int mid)
        {
            var old = await conn.QuerySingleOrDefaultAsync<(string No, int Wh)>("select move_no, warehouse_id from bin_moves where id = @mid and company_id = @companyId for update",
                new { mid, companyId }, tx);
            if (old.No is null) throw new ErpException("Không tìm thấy phiếu điều chuyển vị trí.", 404);
            await EnsureNotStocktakeAsync(conn, tx, mid);
            oldWh = old.Wh;
            oldItems = (await conn.QueryAsync<int>("select distinct item_id from bin_move_lines where move_id = @mid", new { mid }, tx)).ToList();
            no = Clean(i.MoveNo) ?? old.No;
            await conn.ExecuteAsync("""
                update bin_moves set move_no = @no, move_date = @date::date, warehouse_id = @w, description = @desc, updated_by = @userId, updated_at = now() where id = @mid
                """, new { no, date, w = i.WarehouseId, desc = Clean(i.Description), userId, mid }, tx);
            await conn.ExecuteAsync("delete from bin_move_lines where move_id = @mid", new { mid }, tx);
        }
        else
        {
            no = Clean(i.MoveNo) ?? await NextNoAsync(conn, tx, companyId, date);
            id = await conn.ExecuteScalarAsync<int>("""
                insert into bin_moves(company_id, move_no, move_date, warehouse_id, description, created_by) values (@companyId, @no, @date::date, @w, @desc, @userId) returning id
                """, new { companyId, no, date, w = i.WarehouseId, desc = Clean(i.Description), userId }, tx);
        }
        if (no.Length > 30) throw new ErpException("Số phiếu tối đa 30 ký tự.");
        var n = 0;
        foreach (var l in lines)
            await conn.ExecuteAsync("""
                insert into bin_move_lines(move_id, line_no, item_id, from_bin_id, to_bin_id, quantity, note) values (@id, @n, @ItemId, @FromBinId, @ToBinId, @Quantity, @note)
                """, new { id, n = ++n, l.ItemId, l.FromBinId, l.ToBinId, l.Quantity, note = Clean(l.Note) }, tx);
        // Vị trí không âm ở mọi ngày; hàng lấy từ "chưa xếp vị trí" phải còn đủ tại ngày điều chuyển.
        var pairs = itemIds.Select(x => (x, i.WarehouseId)).Concat(oldWh is int ow ? oldItems.Select(x => (x, ow)) : []).ToList();
        await EnsureBinBalancesAsync(conn, tx, companyId, pairs);
        foreach (var itemId in lines.Where(l => l.FromBinId is null).Select(l => l.ItemId).Distinct())
            await EnsureUnbinnedAsync(conn, tx, companyId, itemId, i.WarehouseId, date, id!.Value);
        await Audit.WriteAsync(conn, tx, companyId, userId, isNew ? "create" : "update", "bin_moves", id!.Value, no);
        return (id!.Value, no);
    }

    /// <summary>
    /// Hàng lấy từ "chưa xếp vị trí" phải còn đủ tại ngày điều chuyển; phiếu lùi ngày không được làm thiếu hàng chưa xếp ở các ngày sau
    /// (ngày sau đã thiếu sẵn từ trước — chứng từ xuất không ghi vị trí — thì không tính cho phiếu này).
    /// </summary>
    internal static async Task EnsureUnbinnedAsync(IDbConnection conn, IDbTransaction tx, int companyId, int itemId, int warehouseId, DateTime date, int moveId)
    {
        var taken = await conn.ExecuteScalarAsync<decimal>(
            "select coalesce(sum(case when from_bin_id is null then quantity else -quantity end), 0) from bin_move_lines where move_id = @moveId and item_id = @itemId and (from_bin_id is null or to_bin_id is null)",
            new { moveId, itemId }, tx);
        var bad = await conn.QueryFirstOrDefaultAsync<(DateTime Day, decimal Balance)?>($"""
            with {FlowSql},
            x as (select greatest(d, @date::date) as d, sum(q) as q from flow where item_id = @itemId and warehouse_id = @warehouseId and bin_id is null group by 1),
            r as (select d, sum(q) over (order by d) as bal from x)
            select d::timestamp, bal from r where bal < 0 and (d = @date::date or bal + @taken >= 0) order by d limit 1
            """, new { companyId, itemId, warehouseId, date, taken }, tx);
        if (bad is not { } b) return;
        var code = await conn.ExecuteScalarAsync<string>("select code from items where id = @itemId", new { itemId }, tx);
        throw new ErpException($"{code}: hàng chưa xếp vị trí ngày {b.Day:dd'/'MM'/'yyyy} không đủ (thiếu {(-b.Balance).ToString("#,0.###", CultureInfo.GetCultureInfo("vi-VN"))}).");
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    internal static async Task<string> NextNoAsync(IDbConnection conn, IDbTransaction tx, int companyId, DateTime date)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var seq = await conn.ExecuteScalarAsync<int>("""
                insert into voucher_sequences(company_id, voucher_type, period, last_no) values (@companyId, 'VT', @p, 1)
                on conflict (company_id, voucher_type, period) do update set last_no = voucher_sequences.last_no + 1 returning last_no
                """, new { companyId, p = date.ToString("yyMM") }, tx);
            var no = VoucherRules.FormatNumber("VT", date, seq);
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from bin_moves where company_id = @companyId and move_no = @no)", new { companyId, no }, tx))
                return no;
        }
        throw new ErpException("Không cấp được số phiếu, hãy nhập số tay.");
    }

    private sealed record BinRef(int Id, int WarehouseId, string Code);

    /// <summary>
    /// Vị trí trên dòng chứng từ hàng (theo chỉ số dòng nhập): chỉ dòng hàng tồn kho có chuyển động kho; vị trí phải thuộc kho của dòng (chuyển kho: vị trí đến thuộc
    /// kho đến). <paramref name="enforce"/> (lưu từ màn chứng từ): kho bắt buộc ghi vị trí thì dòng phải có vị trí — chứng từ phần mềm tự lập không bị chặn.
    /// </summary>
    internal static async Task<(int? Bin, int? ToBin)[]> ResolveLineBinsAsync(IDbConnection conn, IDbTransaction tx, int companyId, TradeTypeDef def,
        IReadOnlyList<TradeLine> lines, IReadOnlyList<TradeLineInput> inputs, bool enforce)
    {
        var result = new (int? Bin, int? ToBin)[inputs.Count];
        var slots = new List<(int Row, BinSlot Slot)>();
        foreach (var l in lines)
        {
            var idx = l.LineNo - 1;
            if (idx < 0 || idx >= inputs.Count) continue;
            var inp = inputs[idx];
            if (!l.Item.IsStock || l.DeliveryLineId is not null || def.Kind == TradeKind.PurchaseCost || def.Move == StockMove.None)
            {
                if (inp.BinId is not null || inp.ToBinId is not null) throw new ErpException($"Dòng {l.LineNo}: chứng từ / dòng này không nhập xuất kho — không ghi vị trí.");
                continue;
            }
            result[idx] = (inp.BinId, def.Move == StockMove.Transfer ? inp.ToBinId : null);
            slots.AddRange(BinRules.Slots(def.Move, l.WarehouseId, l.ToWarehouseId, result[idx].Bin, result[idx].ToBin).Select(s => (l.LineNo, s)));
        }
        var ids = slots.Select(s => s.Slot.BinId).OfType<int>().Distinct().ToArray();
        var bins = ids.Length == 0 ? [] : (await conn.QueryAsync<BinRef>(
            "select id as \"Id\", warehouse_id as \"WarehouseId\", code as \"Code\" from warehouse_bins where company_id = @companyId and id = any(@ids)",
            new { companyId, ids }, tx)).ToDictionary(b => b.Id);
        var whs = slots.Select(s => s.Slot.WarehouseId).Distinct().ToArray();
        var wh = whs.Length == 0 ? [] : (await conn.QueryAsync<(int Id, string Code, bool Require)>(
            "select id, code, require_bin from warehouses where id = any(@whs)", new { whs }, tx)).ToDictionary(x => x.Id);
        foreach (var (row, s) in slots)
        {
            if (s.BinId is int b)
            {
                if (!bins.TryGetValue(b, out var br)) throw new ErpException($"Dòng {row}: vị trí không thuộc đơn vị đang làm việc.");
                if (br.WarehouseId != s.WarehouseId)
                    throw new ErpException($"Dòng {row}: vị trí {br.Code} không thuộc kho {wh.GetValueOrDefault(s.WarehouseId).Code}.");
            }
            else if (enforce && wh.TryGetValue(s.WarehouseId, out var w) && w.Require)
                throw new ErpException($"Dòng {row}: kho {w.Code} bắt buộc ghi vị trí (ngăn / kệ).");
        }
        return result;
    }

    /// <summary>
    /// Kiểm vị trí của một dòng hàng nhập từ tệp (XML hoá đơn) trước khi chia lô / lập chứng từ — báo theo tên dòng trên tệp (<paramref name="label"/>), vì số dòng chứng từ
    /// có thể khác. Cùng quy tắc với <see cref="ResolveLineBinsAsync"/>: vị trí thuộc kho của đơn vị; kho bắt buộc ghi vị trí thì phải có.
    /// </summary>
    internal static async Task EnsureFileLineBinAsync(IDbConnection conn, IDbTransaction tx, int companyId, string label, int warehouseId, int? binId)
    {
        var (code, require) = await conn.QuerySingleAsync<(string Code, bool Require)>("select code, require_bin from warehouses where id = @warehouseId", new { warehouseId }, tx);
        if (binId is null)
        {
            if (require) throw new ErpException($"{label}: kho {code} bắt buộc ghi vị trí (ngăn / kệ).");
            return;
        }
        var bin = await conn.QuerySingleOrDefaultAsync<BinRef>(
            "select id as \"Id\", warehouse_id as \"WarehouseId\", code as \"Code\" from warehouse_bins where company_id = @companyId and id = @binId", new { companyId, binId }, tx)
            ?? throw new ErpException($"{label}: vị trí không thuộc đơn vị đang làm việc.");
        if (bin.WarehouseId != warehouseId) throw new ErpException($"{label}: vị trí {bin.Code} không thuộc kho {code}.");
    }

    private sealed record NegativeBin(DateTime Date, decimal Balance, string Bin, string Item, string Wh);

    /// <summary>Tồn từng vị trí (của các cặp mặt hàng × kho) không âm tại mọi ngày — trong ngày nhập trước xuất sau. Kho chưa có vị trí nào: bỏ qua.</summary>
    internal static async Task EnsureBinBalancesAsync(IDbConnection conn, IDbTransaction tx, int companyId, IEnumerable<(int ItemId, int WarehouseId)> pairs)
    {
        var list = pairs.Distinct().ToList();
        if (list.Count == 0) return;
        var whs = list.Select(p => p.WarehouseId).Distinct().ToArray();
        var withBins = (await conn.QueryAsync<int>("select distinct warehouse_id from warehouse_bins where warehouse_id = any(@whs)", new { whs }, tx)).ToHashSet();
        foreach (var (itemId, warehouseId) in list.Where(p => withBins.Contains(p.WarehouseId)))
        {
            var bad = await conn.QueryFirstOrDefaultAsync<NegativeBin>("""
                with f as (
                    select bin_id, posting_date as d, qty_in - qty_out as q from stock_entries
                    where company_id = @companyId and item_id = @itemId and warehouse_id = @warehouseId and bin_id is not null
                    union all
                    select l.from_bin_id, m.move_date, -l.quantity from bin_moves m join bin_move_lines l on l.move_id = m.id
                    where m.company_id = @companyId and m.warehouse_id = @warehouseId and l.item_id = @itemId and l.from_bin_id is not null
                    union all
                    select l.to_bin_id, m.move_date, l.quantity from bin_moves m join bin_move_lines l on l.move_id = m.id
                    where m.company_id = @companyId and m.warehouse_id = @warehouseId and l.item_id = @itemId and l.to_bin_id is not null
                ), d as (select bin_id, d, sum(q) as q from f group by bin_id, d),
                r as (select bin_id, d, sum(q) over (partition by bin_id order by d) as bal from d)
                select r.d::timestamp as "Date", r.bal as "Balance", b.code as "Bin", i.code as "Item", w.code as "Wh"
                from r join warehouse_bins b on b.id = r.bin_id, items i, warehouses w
                where r.bal < 0 and i.id = @itemId and w.id = @warehouseId
                order by r.d limit 1
                """, new { companyId, itemId, warehouseId }, tx);
            if (bad is not null)
                throw new ErpException($"Vị trí {bad.Bin} (kho {bad.Wh}) không đủ hàng {bad.Item}: ngày {bad.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)} " +
                                       $"tồn sẽ là {bad.Balance.ToString("#,0.###", CultureInfo.GetCultureInfo("vi-VN"))}.");
        }
        await EnsureBinCapacityAsync(conn, tx, companyId, whs);
    }

    /// <summary>Bỏ kiểm sức chứa vị trí cho phần còn lại của giao dịch hiện tại (kiểm kê — ghi nhận thực tế).</summary>
    internal static Task SkipCapacityCheckAsync(IDbConnection conn, IDbTransaction tx)
        => conn.ExecuteAsync("select set_config('erp.skip_bin_capacity', 'on', true)", transaction: tx);

    private sealed record OverBin(DateTime Date, decimal Balance, decimal Capacity, string Bin, string Wh);

    /// <summary>
    /// Sức chứa (151): vị trí bật "chặn khi vượt sức chứa" của các kho — tổng số lượng mọi mặt hàng không vượt sức chứa ở ngày có hàng vào thêm
    /// (ngày chỉ lấy bớt hàng ra khỏi vị trí đang quá đầy thì không chặn). Chỉ xét từ ngày sớm nhất mà giao dịch đang lưu ghi vào vị trí (dòng bút toán kho /
    /// điều chuyển mới ghi trong giao dịch hiện tại — xmin): vượt sẵn từ trước (hạ sức chứa, kiểm kê thừa) không chặn chứng từ khác ngày trước đó.
    /// </summary>
    private static async Task EnsureBinCapacityAsync(IDbConnection conn, IDbTransaction tx, int companyId, int[] whs)
    {
        if (await conn.ExecuteScalarAsync<bool>("select coalesce(current_setting('erp.skip_bin_capacity', true), '') = 'on'", transaction: tx)) return;
        var bins = (await conn.QueryAsync<int>("""
            select id from warehouse_bins where company_id = @companyId and warehouse_id = any(@whs) and capacity_block and capacity is not null
            """, new { companyId, whs }, tx)).ToArray();
        if (bins.Length == 0) return;
        var over = await conn.QueryFirstOrDefaultAsync<OverBin>("""
            with f as (
                select bin_id, posting_date as d, qty_in - qty_out as q from stock_entries where company_id = @companyId and bin_id = any(@bins)
                union all
                select l.from_bin_id, m.move_date, -l.quantity from bin_moves m join bin_move_lines l on l.move_id = m.id
                where m.company_id = @companyId and l.from_bin_id = any(@bins)
                union all
                select l.to_bin_id, m.move_date, l.quantity from bin_moves m join bin_move_lines l on l.move_id = m.id
                where m.company_id = @companyId and l.to_bin_id = any(@bins)
            ), n as (
                select bin_id, min(d) as d0 from (
                    select bin_id, posting_date as d from stock_entries
                    where company_id = @companyId and bin_id = any(@bins) and xmin::text::bigint = txid_current() % 4294967296
                    union all
                    select x.bin_id, m.move_date from bin_moves m join bin_move_lines l on l.move_id = m.id
                    cross join lateral (values (l.from_bin_id), (l.to_bin_id)) x(bin_id)
                    where m.company_id = @companyId and x.bin_id = any(@bins) and l.xmin::text::bigint = txid_current() % 4294967296
                ) t group by bin_id
            ), d as (select bin_id, d, sum(q) as q from f group by bin_id, d),
            r as (select bin_id, d, q, sum(q) over (partition by bin_id order by d) as bal from d)
            select r.d::timestamp as "Date", r.bal as "Balance", b.capacity as "Capacity", b.code as "Bin", w.code as "Wh"
            from r join n on n.bin_id = r.bin_id join warehouse_bins b on b.id = r.bin_id join warehouses w on w.id = b.warehouse_id
            where r.d >= n.d0 and r.q > 0 and r.bal > b.capacity
            order by r.d, b.code limit 1
            """, new { companyId, bins }, tx);
        if (over is not null)
        {
            var vi = CultureInfo.GetCultureInfo("vi-VN");
            throw new ErpException($"Vị trí {over.Bin} (kho {over.Wh}) vượt sức chứa: ngày {over.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)} sẽ chứa " +
                                   $"{over.Balance.ToString("#,0.###", vi)} / sức chứa {over.Capacity.ToString("#,0.###", vi)} — chọn vị trí khác hoặc chia dòng.");
        }
    }
}
