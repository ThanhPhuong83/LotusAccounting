using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record StocktakeCreateInput(DateTime Date, int WarehouseId, string? Description, string? Members, int? GroupId);
public sealed record StocktakeLineInput(int ItemId, decimal? ActualQty, string? Note);
public sealed record StocktakeUpdateInput(string? Description, string? Members, List<StocktakeLineInput> Lines);
public sealed record StocktakeFinishInput(string? SurplusAccount, string? ShortageAccount);

/// <summary>
/// Kho: kiểm kê (biên bản theo kho tại ngày — chụp tồn sổ sách, nhập số thực tế, xử lý chênh lệch bằng phiếu nhập thừa / xuất thiếu đã ghi sổ),
/// tồn kho theo từng kho, hàng chậm luân chuyển.
/// </summary>
public static class StockEndpoints
{
    private sealed record Head(int Id, string StocktakeNo, DateTime StocktakeDate, int WarehouseId, string Status);
    private sealed record Line(int ItemId, string ItemCode, string CostMethod, decimal SystemQty, decimal SystemValue, decimal? ActualQty, decimal PurchasePrice);

    /// <summary>Tồn sổ sách theo mặt hàng của một kho đến hết ngày (tồn đầu kỳ + nhập − xuất đã ghi sổ).</summary>
    private const string StockAt = """
        select item_id, sum(q) as q, sum(v) as v from (
            select item_id, quantity as q, value as v from item_openings where company_id = @companyId and warehouse_id = @wh
            union all
            select item_id, qty_in - qty_out, value_in - value_out from stock_entries
            where company_id = @companyId and warehouse_id = @wh and posting_date <= @d::date
        ) x group by item_id
        """;

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/stocktakes").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db, DateTime? from, DateTime? to) =>
        {
            var toDate = (to ?? DateTime.Today).Date;
            var fromDate = (from ?? new DateTime(toDate.Year, 1, 1)).Date;
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select s.id, s.stocktake_no, s.stocktake_date, s.warehouse_id, w.code as warehouse_code, w.name as warehouse_name, s.description, s.members,
                       s.status, sv.voucher_no as surplus_voucher_no, s.surplus_voucher_id, xv.voucher_no as shortage_voucher_no, s.shortage_voucher_id,
                       count(l.id) as lines, count(l.actual_qty) as counted,
                       count(*) filter (where l.actual_qty is not null and l.actual_qty <> l.system_qty) as diff_lines,
                       coalesce(sum(case when l.actual_qty > l.system_qty then (l.actual_qty - l.system_qty)
                           * case when l.system_qty > 0 and l.system_value > 0 then round(l.system_value / l.system_qty, 2) else it.purchase_price end end), 0) as surplus_value,
                       coalesce(sum(case when l.actual_qty < l.system_qty then (l.system_qty - l.actual_qty) * l.system_value / nullif(l.system_qty, 0) end), 0) as shortage_value
                from stocktakes s join warehouses w on w.id = s.warehouse_id
                left join stocktake_lines l on l.stocktake_id = s.id left join items it on it.id = l.item_id
                left join vouchers sv on sv.id = s.surplus_voucher_id left join vouchers xv on xv.id = s.shortage_voucher_id
                where s.company_id = @companyId and s.stocktake_date between @fromDate::date and @toDate::date
                group by s.id, w.code, w.name, sv.voucher_no, xv.voucher_no
                order by s.stocktake_date desc, s.stocktake_no desc
                """, new { companyId = ctx.CompanyId(), fromDate, toDate }));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var header = await conn.QuerySingleOrDefaultAsync("""
                select s.*, w.code as warehouse_code, w.name as warehouse_name, sv.voucher_no as surplus_voucher_no, xv.voucher_no as shortage_voucher_no
                from stocktakes s join warehouses w on w.id = s.warehouse_id
                left join vouchers sv on sv.id = s.surplus_voucher_id left join vouchers xv on xv.id = s.shortage_voucher_id
                where s.id = @id and s.company_id = @companyId
                """, new { id, companyId = ctx.CompanyId() }) ?? throw new ErpException("Không tìm thấy biên bản kiểm kê.", 404);
            var lines = await conn.QueryAsync("""
                select l.item_id, i.code as item_code, i.name as item_name, i.unit, g.name as group_name, i.cost_method,
                       l.system_qty, l.system_value,
                       case when l.system_qty > 0 and l.system_value > 0 then round(l.system_value / l.system_qty, 2) else i.purchase_price end as unit_cost, l.actual_qty, l.note,
                       l.actual_qty - l.system_qty as diff_qty
                from stocktake_lines l join items i on i.id = l.item_id left join item_groups g on g.id = i.group_id
                where l.stocktake_id = @id order by i.code
                """, new { id });
            return Results.Ok(new { header, lines });
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, StocktakeCreateInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouses where id = @w and company_id = @companyId)", new { w = i.WarehouseId, companyId }, tx))
                throw new ErpException("Kho không thuộc đơn vị đang làm việc.");
            var d = i.Date.Date;
            var seq = await conn.ExecuteScalarAsync<int>("""
                insert into voucher_sequences(company_id, voucher_type, period, last_no) values (@companyId, 'KK', @p, 1)
                on conflict (company_id, voucher_type, period) do update set last_no = voucher_sequences.last_no + 1 returning last_no
                """, new { companyId, p = d.ToString("yyMM") }, tx);
            var no = VoucherRules.FormatNumber("KK", d, seq);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into stocktakes(company_id, stocktake_no, stocktake_date, warehouse_id, description, members, created_by)
                values (@companyId, @no, @d::date, @w, @desc, @members, @u) returning id
                """, new { companyId, no, d, w = i.WarehouseId, desc = i.Description?.Trim(), members = i.Members?.Trim(), u = ctx.UserId() }, tx);
            // Mọi mặt hàng (không phải dịch vụ) đang có tồn sổ sách ở kho; lọc nhóm nếu chọn.
            var n = await conn.ExecuteAsync($"""
                insert into stocktake_lines(stocktake_id, item_id, system_qty, system_value)
                select @id, s.item_id, s.q, s.v from ({StockAt}) s join items it on it.id = s.item_id
                where it.item_type <> 'service' and (s.q <> 0 or s.v <> 0) and (@groupId::int is null or it.group_id = @groupId)
                """, new { id, companyId, wh = i.WarehouseId, d, groupId = i.GroupId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "stocktake", id, $"{no} ({n} mặt hàng)");
            await tx.CommitAsync();
            return Results.Ok(new { id, stocktake_no = no, lines = n });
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
                var n = await conn.ExecuteAsync("update stocktake_lines set actual_qty = @a, note = @note where stocktake_id = @id and item_id = @item",
                    new { id, item = l.ItemId, a = l.ActualQty, note = l.Note?.Trim() }, tx);
                if (n > 0) continue;
                // Mặt hàng có ở kho nhưng sổ sách không có tồn: thêm dòng, tồn sổ sách theo ngày kiểm kê.
                var ok = await conn.ExecuteScalarAsync<bool>("select exists(select 1 from items where id = @item and company_id = @companyId and item_type <> 'service')",
                    new { item = l.ItemId, companyId }, tx);
                if (!ok) throw new ErpException("Mặt hàng không hợp lệ (phải là hàng tồn kho của đơn vị).");
                await conn.ExecuteAsync($"""
                    insert into stocktake_lines(stocktake_id, item_id, system_qty, system_value, actual_qty, note)
                    select @id, @item, coalesce(s.q, 0), coalesce(s.v, 0), @a, @note
                    from (select 1) one left join ({StockAt}) s on s.item_id = @item
                    """, new { id, item = l.ItemId, a = l.ActualQty, note = l.Note?.Trim(), companyId, wh = h.WarehouseId, d = h.StocktakeDate }, tx);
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
            var lines = (await conn.QueryAsync<Line>("""
                select l.item_id as "ItemId", i.code as "ItemCode", i.cost_method as "CostMethod", l.system_qty as "SystemQty", l.system_value as "SystemValue",
                       l.actual_qty as "ActualQty", i.purchase_price as "PurchasePrice"
                from stocktake_lines l join items i on i.id = l.item_id where l.stocktake_id = @id order by i.code
                """, new { id }, tx)).ToList();
            var missing = lines.Where(l => l.ActualQty is null).Select(l => l.ItemCode).ToList();
            if (missing.Count > 0) throw new ErpException($"Còn {missing.Count} mặt hàng chưa nhập số thực tế: {string.Join(", ", missing.Take(10))}{(missing.Count > 10 ? "…" : "")}.");
            var diff = lines.Where(l => l.ActualQty != l.SystemQty).ToList();
            var specific = diff.Where(l => l.CostMethod == "specific" && l.ActualQty < l.SystemQty).Select(l => l.ItemCode).ToList();
            if (specific.Count > 0)
                throw new ErpException($"Mặt hàng tính giá đích danh bị thiếu ({string.Join(", ", specific)}): lập phiếu xuất kho bằng tay để chọn lô, rồi kiểm kê lại.");
            long? surplusId = null, shortageId = null;
            var desc = $"Xử lý chênh lệch kiểm kê {h.StocktakeNo} ngày {h.StocktakeDate:dd'/'MM'/'yyyy}";
            var plus = diff.Where(l => l.ActualQty > l.SystemQty).ToList();
            if (plus.Count > 0)
                surplusId = await trade.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), Doc("NK", h, surplusAcc, $"{desc} — hàng thừa",
                    plus.Select(l => new TradeLineInput(l.ItemId, h.WarehouseId, null, "Thừa khi kiểm kê", l.ActualQty!.Value - l.SystemQty,
                        l.SystemQty > 0 && l.SystemValue > 0 ? decimal.Round(l.SystemValue / l.SystemQty, 2) : l.PurchasePrice, null, null, null, null, null, null)).ToList()));
            var minus = diff.Where(l => l.ActualQty < l.SystemQty).ToList();
            if (minus.Count > 0)
                shortageId = await trade.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), Doc("XK", h, shortageAcc, $"{desc} — hàng thiếu",
                    minus.Select(l => new TradeLineInput(l.ItemId, h.WarehouseId, null, "Thiếu khi kiểm kê", l.SystemQty - l.ActualQty!.Value,
                        null, null, null, null, null, null, null)).ToList()));
            await conn.ExecuteAsync("""
                update stocktakes set status = 'done', surplus_voucher_id = @surplusId, shortage_voucher_id = @shortageId, updated_by = @u, updated_at = now()
                where id = @id
                """, new { id, surplusId, shortageId, u = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "finish", "stocktake", id, h.StocktakeNo);
            await tx.CommitAsync();
            var nos = await conn.QueryAsync<(long Id, string No)>("select id, voucher_no from vouchers where id = any(@ids)",
                new { ids = new[] { surplusId ?? 0, shortageId ?? 0 } });
            return Results.Ok(new
            {
                surplus_voucher_no = nos.FirstOrDefault(x => x.Id == surplusId).No, shortage_voucher_no = nos.FirstOrDefault(x => x.Id == shortageId).No,
                surplus_lines = plus.Count, shortage_lines = minus.Count,
            });
        }).RequirePerm(Perm.VoucherPost);

        var r = api.MapGroup("/reports").RequireAuthorization().CompanyScope();

        // Tồn kho từng mặt hàng × kho tại ngày (web xoay thành bảng mỗi kho một cột).
        r.MapGet("/stock-by-warehouse", async (HttpContext ctx, Db db, DateTime? date, int? groupId) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select x.item_id, i.code as item_code, i.name as item_name, i.unit, g.name as group_name, i.min_stock,
                       x.warehouse_id, w.code as warehouse_code, w.name as warehouse_name, sum(x.q) as quantity, sum(x.v) as value
                from (
                    select item_id, warehouse_id, quantity as q, value as v from item_openings where company_id = @companyId
                    union all
                    select item_id, warehouse_id, qty_in - qty_out, value_in - value_out from stock_entries where company_id = @companyId and posting_date <= @d::date
                ) x join items i on i.id = x.item_id join warehouses w on w.id = x.warehouse_id left join item_groups g on g.id = i.group_id
                where (@groupId::int is null or i.group_id = @groupId)
                group by x.item_id, i.code, i.name, i.unit, g.name, i.min_stock, x.warehouse_id, w.code, w.name
                having sum(x.q) <> 0 or sum(x.v) <> 0
                order by i.code, w.code
                """, new { companyId = ctx.CompanyId(), d = (date ?? DateTime.Today).Date, groupId }));
        }).RequirePerm(Perm.ReportView);

        // Hàng chậm luân chuyển: còn tồn mà lâu chưa xuất (tính từ lần xuất gần nhất, chưa xuất lần nào thì từ lần nhập gần nhất / ngày bắt đầu).
        r.MapGet("/slow-moving", async (HttpContext ctx, Db db, DateTime? date, int? days, int? groupId) =>
        {
            var d = (date ?? DateTime.Today).Date;
            var minDays = days ?? 90;
            if (minDays < 0) throw new ErpException("Số ngày không được âm.");
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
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
                """, new { companyId = ctx.CompanyId(), d, minDays, groupId }));
        }).RequirePerm(Perm.ReportView);
    }

    private static TradeInput Doc(string type, Head h, string header, string desc, List<TradeLineInput> lines)
        => new(type, null, h.StocktakeDate, h.StocktakeDate, null, null, null, null, desc, header, null, null, null, null, null, 0, true, lines);

    private static async Task<Head> HeadAsync(Npgsql.NpgsqlConnection conn, Npgsql.NpgsqlTransaction tx, int companyId, int id)
        => await conn.QuerySingleOrDefaultAsync<Head>("""
            select id as "Id", stocktake_no as "StocktakeNo", stocktake_date::timestamp as "StocktakeDate", warehouse_id as "WarehouseId", status as "Status"
            from stocktakes where id = @id and company_id = @companyId for update
            """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy biên bản kiểm kê.", 404);
}
