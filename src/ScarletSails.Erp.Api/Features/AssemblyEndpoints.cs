using System.Data;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record AssemblyLineInput(int ItemId, decimal Quantity, int? WarehouseId);
/// <summary>Chi phí thêm của lệnh: ghi Nợ 154 / Có <paramref name="Account"/> khi thực hiện, cộng vào giá trị nhập kho.</summary>
public sealed record AssemblyCostInput(string? Description, string? Account, int? PartnerId, decimal Amount);
public sealed record AssemblyInput(string Kind, DateTime OrderDate, int ProductId, decimal Quantity, int WarehouseId, string? Description, List<AssemblyLineInput>? Lines,
    List<AssemblyCostInput>? Costs = null);
public sealed record AssemblyExecuteInput(DateTime? Date, bool Post);

/// <summary>
/// Lệnh lắp ráp / tháo dỡ: lập lệnh (linh kiện lấy theo định mức hoặc nhập tay), thực hiện → phiếu xuất kho + phiếu nhập kho qua TK 154,
/// huỷ thực hiện → xoá hai phiếu. Tính giá xuất kho cuối tháng gọi <see cref="SyncAsync"/> để giá nhập luôn bằng giá xuất.
/// Chi phí thêm (nhân công, thuê gia công, dịch vụ): thực hiện lập phiếu kế toán Nợ 154 / Có TK đối ứng, giá trị nhập = giá trị xuất + chi phí thêm.
/// </summary>
public static class AssemblyEndpoints
{
    private sealed record OrderRow(int Id, string Kind, string OrderNo, DateTime OrderDate, int ProductId, decimal Quantity, int WarehouseId,
        string? Description, string Status, long? OutVoucherId, long? InVoucherId, long? CostVoucherId = null);
    private sealed record CostRow(string? Description, string Account, int? PartnerId, decimal Amount);

    private sealed record LineRow(int Id, int LineNo, int ItemId, decimal Quantity, int WarehouseId, decimal Weight);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/assembly-orders").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db, DateTime? from, DateTime? to) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync("""
                select o.id, o.kind, o.order_no, o.order_date::timestamp as order_date, o.status, o.quantity, o.description,
                       i.code as product_code, i.name as product_name, i.unit, w.code as warehouse_code,
                       (select count(*) from assembly_order_lines l where l.order_id = o.id)::int as lines,
                       o.out_voucher_id, vo.voucher_no as out_voucher_no, o.in_voucher_id, vi.voucher_no as in_voucher_no,
                       (select coalesce(sum(t.cost_amount), 0) from trade_lines t where t.voucher_id = o.out_voucher_id) as value,
                       (select coalesce(sum(c.amount), 0) from assembly_order_costs c where c.order_id = o.id) as extra_cost,
                       o.cost_voucher_id, vc.voucher_no as cost_voucher_no,
                       o.done_date::timestamp as done_date
                from assembly_orders o join items i on i.id = o.product_id join warehouses w on w.id = o.warehouse_id
                left join vouchers vo on vo.id = o.out_voucher_id left join vouchers vi on vi.id = o.in_voucher_id left join vouchers vc on vc.id = o.cost_voucher_id
                where o.company_id = @companyId and (@from::date is null or o.order_date >= @from::date) and (@to::date is null or o.order_date <= @to::date)
                order by o.order_date desc, o.id desc
                """, new { companyId, from, to });
            return Results.Ok(rows);
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var o = await Load(conn, null, companyId, id);
            var lines = await conn.QueryAsync("""
                select l.id, l.line_no, l.item_id, i.code as item_code, i.name as item_name, i.unit, l.quantity, l.warehouse_id, w.code as warehouse_code,
                       t.unit_cost, t.cost_amount
                from assembly_order_lines l join items i on i.id = l.item_id join warehouses w on w.id = l.warehouse_id
                left join lateral (
                    select tl.unit_cost, tl.cost_amount from trade_lines tl
                    where tl.voucher_id = case when @kind = 'assemble' then @outId else @inId end and tl.item_id = l.item_id and tl.line_no = l.line_no
                ) t on true
                where l.order_id = @id order by l.line_no
                """, new { id, kind = o.Kind, outId = o.OutVoucherId, inId = o.InVoucherId });
            return Results.Ok(new
            {
                id = o.Id, kind = o.Kind, order_no = o.OrderNo, order_date = o.OrderDate, product_id = o.ProductId, quantity = o.Quantity,
                warehouse_id = o.WarehouseId, description = o.Description, status = o.Status, out_voucher_id = o.OutVoucherId, in_voucher_id = o.InVoucherId,
                lines,
                costs = (await Costs(conn, null, id)).Select(c => new { description = c.Description, account = c.Account, partner_id = c.PartnerId, amount = c.Amount }),
                cost_voucher_id = o.CostVoucherId,
                cost_voucher_no = o.CostVoucherId is long cv ? await conn.ExecuteScalarAsync<string?>("select voucher_no from vouchers where id = @cv", new { cv }) : null,
            });
        }).RequirePerm(Perm.VoucherView);

        // Linh kiện theo định mức cho số lượng hàng.
        g.MapGet("/bom/{productId:int}", async (HttpContext ctx, Db db, int productId, decimal? quantity) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var bom = await Bom(conn, null, companyId, productId);
            var scaled = Assembly.Scale(bom, quantity is > 0 ? quantity.Value : 1);
            var items = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit)>(
                "select id, code, name, unit from items where id = any(@ids)", new { ids = scaled.Select(s => s.ItemId).ToArray() })).ToDictionary(x => x.Id);
            return Results.Ok(scaled.Select(s => new { item_id = s.ItemId, item_code = items[s.ItemId].Code, item_name = items[s.ItemId].Name, unit = items[s.ItemId].Unit, quantity = s.Quantity }));
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, AssemblyInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('assembly:' || @companyId))", new { companyId }, tx);
            var kind = KindOf(i.Kind);
            var lines = await ValidLines(conn, tx, companyId, i);
            var costs = await ValidCosts(conn, tx, companyId, i);
            var prefix = (kind == "assemble" ? "LR" : "TD") + i.OrderDate.ToString("yyMM");
            var last = await conn.ExecuteScalarAsync<int?>("""
                select max(substring(order_no from length(@prefix) + 1)::int) from assembly_orders
                where company_id = @companyId and order_no like @prefix || '%' and substring(order_no from length(@prefix) + 1) ~ '^[0-9]+$'
                """, new { companyId, prefix }, tx) ?? 0;
            var no = $"{prefix}{last + 1:0000}";
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into assembly_orders(company_id, kind, order_no, order_date, product_id, quantity, warehouse_id, description, created_by)
                values (@companyId, @kind, @no, @date::date, @ProductId, @Quantity, @WarehouseId, @desc, @uid) returning id
                """, new { companyId, kind, no, date = i.OrderDate.Date, i.ProductId, i.Quantity, i.WarehouseId, desc = Clean(i.Description), uid = ctx.UserId() }, tx);
            await SaveLines(conn, tx, id, lines);
            await SaveCosts(conn, tx, id, costs);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "assembly-order", id, no);
            await tx.CommitAsync();
            return Results.Ok(new { id, order_no = no });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, AssemblyInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var o = await Load(conn, tx, companyId, id, forUpdate: true);
            if (o.Status == "done") throw new ErpException("Lệnh đã thực hiện — huỷ thực hiện trước khi sửa.");
            var kind = KindOf(i.Kind);
            if (kind != o.Kind) throw new ErpException("Không đổi được loại lệnh (lắp ráp / tháo dỡ).");
            var lines = await ValidLines(conn, tx, companyId, i);
            var costs = await ValidCosts(conn, tx, companyId, i);
            await conn.ExecuteAsync("""
                update assembly_orders set order_date = @date::date, product_id = @ProductId, quantity = @Quantity, warehouse_id = @WarehouseId, description = @desc
                where id = @id
                """, new { id, date = i.OrderDate.Date, i.ProductId, i.Quantity, i.WarehouseId, desc = Clean(i.Description) }, tx);
            await conn.ExecuteAsync("delete from assembly_order_lines where order_id = @id; delete from assembly_order_costs where order_id = @id", new { id }, tx);
            await SaveLines(conn, tx, id, lines);
            await SaveCosts(conn, tx, id, costs);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "assembly-order", id, o.OrderNo);
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var o = await Load(conn, tx, companyId, id, forUpdate: true);
            if (o.Status == "done") await UndoCore(conn, tx, companyId, o);
            await conn.ExecuteAsync("delete from assembly_orders where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "assembly-order", id, o.OrderNo);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPost("/{id:int}/execute", async (HttpContext ctx, Db db, TradeService trade, VoucherService vouchers, int id, AssemblyExecuteInput i) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            if (i.Post && !ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Bạn không có quyền ghi sổ chứng từ.", 403);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var o = await Load(conn, tx, companyId, id, forUpdate: true);
            if (o.Status == "done") throw new ErpException("Lệnh đã thực hiện.");
            var lines = (await Lines(conn, tx, id)).ToList();
            if (Assembly.Problem(o.ProductId, o.Quantity, lines.Select(l => (l.ItemId, l.Quantity)).ToList()) is { } p) throw new ErpException(p);
            var date = (i.Date ?? o.OrderDate).Date;
            var product = await conn.QuerySingleAsync<(string Code, string Name)>("select code, name from items where id = @id", new { id = o.ProductId }, tx);
            var assemble = o.Kind == "assemble";
            var label = assemble ? "lắp ráp" : "tháo dỡ";

            // 1) Phiếu xuất: linh kiện (lắp ráp) hoặc hàng (tháo dỡ) → Nợ 154.
            var outLines = assemble
                ? lines.Select(l => new TradeLineInput(l.ItemId, l.WarehouseId, null, null, l.Quantity, null, null, null, null, null, null, null)).ToList()
                : [new TradeLineInput(o.ProductId, o.WarehouseId, null, null, o.Quantity, null, null, null, null, null, null, null)];
            var outId = await trade.SaveInTxAsync(conn, tx, companyId, userId, new TradeInput("XK", null, date, date, null, null, null, null,
                $"Xuất {(assemble ? "linh kiện " : "")}{label} {product.Code} theo lệnh {o.OrderNo}", Assembly.WipAccount, null, null, null, null, null, 0, i.Post,
                outLines, "VND", 1));
            var cost = await conn.ExecuteScalarAsync<decimal>("select coalesce(sum(cost_amount), 0) from trade_lines where voucher_id = @outId", new { outId }, tx);

            // 1b) Chi phí thêm (nhân công, thuê gia công, dịch vụ…) → phiếu kế toán Nợ 154 / Có TK đối ứng.
            var extras = await Costs(conn, tx, id);
            long? costId = null;
            if (extras.Count > 0)
            {
                var desc = $"Chi phí {label} {product.Code} theo lệnh {o.OrderNo}";
                costId = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, new VoucherInput("PK", null, date, date, null, null, null, null, desc, "VND", 1,
                    null, null, 0, i.Post, extras.Select(c => new VoucherLineInput(Assembly.WipAccount, c.Account, c.Amount, c.Description ?? desc, c.PartnerId, null)).ToList()));
            }
            var extra = extras.Sum(c => c.Amount);

            // 2) Phiếu nhập: hàng lắp ráp (lắp ráp) hoặc linh kiện chia theo tỷ trọng (tháo dỡ) → Có 154, đúng bằng giá trị đã xuất + chi phí thêm.
            if (!assemble)
            {
                var weights = await Weights(conn, tx, companyId, lines, date);
                for (var k = 0; k < lines.Count; k++)
                    await conn.ExecuteAsync("update assembly_order_lines set weight = @w where id = @id", new { w = weights[k], id = lines[k].Id }, tx);
                lines = lines.Select((l, k) => l with { Weight = weights[k] }).ToList();
            }
            var (inLines, exact) = InLines(o, lines, cost + extra);
            var inId = await trade.SaveInTxAsync(conn, tx, companyId, userId, new TradeInput("NK", null, date, date, null, null, null, null,
                $"Nhập {(assemble ? "hàng " : "linh kiện ")}{label} {product.Code} theo lệnh {o.OrderNo}", Assembly.WipAccount, null, null, null, null, null, 0, i.Post,
                inLines, "VND", 1));
            await conn.ExecuteAsync("""
                update assembly_orders set status = 'done', done_date = @date::date, out_voucher_id = @outId, in_voucher_id = @inId, cost_voucher_id = @costId
                where id = @id
                """, new { id, date, outId, inId, costId }, tx);
            var nos = await conn.QuerySingleAsync<(string Out, string In, string? Cost)>(
                "select (select voucher_no from vouchers where id = @outId), (select voucher_no from vouchers where id = @inId), (select voucher_no from vouchers where id = @costId)",
                new { outId, inId, costId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "execute", "assembly-order", id, $"{o.OrderNo}: {nos.Out} + {nos.In}" + (nos.Cost is null ? "" : $" + {nos.Cost}"));
            await tx.CommitAsync();
            return Results.Ok(new
            {
                out_voucher_id = outId, out_voucher_no = nos.Out, in_voucher_id = inId, in_voucher_no = nos.In, value = cost,
                cost_voucher_id = costId, cost_voucher_no = nos.Cost, extra_cost = extra, total = cost + extra,
                warning = exact ? null : "Giá trị nhập lệch vài đồng so với giá trị xuất do làm tròn đơn giá — kiểm tra số dư TK 154.",
            });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPost("/{id:int}/undo", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var o = await Load(conn, tx, companyId, id, forUpdate: true);
            if (o.Status != "done") throw new ErpException("Lệnh chưa thực hiện.");
            await UndoCore(conn, tx, companyId, o);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "undo", "assembly-order", id, o.OrderNo);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// Sau khi tính lại giá xuất kho: lệnh đã thực hiện trong khoảng ngày có giá trị nhập khác giá trị xuất → sửa đơn giá phiếu nhập và dựng lại.
    /// Trả true nếu có phiếu nhập thay đổi (giá bình quân của hàng nhập đổi theo — cần tính lại lượt nữa).
    /// </summary>
    internal static async Task<bool> SyncAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, DateTime from, DateTime to)
    {
        var orders = (await conn.QueryAsync<OrderRow>("""
            select o.id as "Id", o.kind as "Kind", o.order_no as "OrderNo", o.order_date::timestamp as "OrderDate", o.product_id as "ProductId",
                   o.quantity as "Quantity", o.warehouse_id as "WarehouseId", o.description as "Description", o.status as "Status",
                   o.out_voucher_id as "OutVoucherId", o.in_voucher_id as "InVoucherId", o.cost_voucher_id as "CostVoucherId"
            from assembly_orders o join vouchers v on v.id = o.in_voucher_id
            where o.company_id = @companyId and o.status = 'done' and o.out_voucher_id is not null
              and v.posting_date between @from::date and @to::date
            order by v.posting_date, o.id
            """, new { companyId, from, to }, tx)).ToList();
        var changed = false;
        foreach (var o in orders)
        {
            var cost = await conn.ExecuteScalarAsync<decimal>("select coalesce(sum(cost_amount), 0) from trade_lines where voucher_id = @id", new { id = o.OutVoucherId }, tx);
            // + chi phí thêm đã ghi Nợ 154 (phiếu kế toán của lệnh — không sửa riêng được).
            if (o.CostVoucherId is long cv)
                cost += await conn.ExecuteScalarAsync<decimal>("select coalesce(total_amount_vnd, 0) from vouchers where id = @cv", new { cv }, tx);
            var lines = (await Lines(conn, tx, o.Id)).ToList();
            var (target, _) = InLines(o, lines, cost);
            var current = (await conn.QueryAsync<(long Id, decimal Price)>(
                "select id, unit_price from trade_lines where voucher_id = @id order by line_no", new { id = o.InVoucherId }, tx)).ToList();
            if (current.Count != target.Count) continue;
            var diff = false;
            for (var k = 0; k < current.Count; k++)
                if (current[k].Price != target[k].UnitPrice)
                {
                    await conn.ExecuteAsync("update trade_lines set unit_price = @p where id = @id", new { p = target[k].UnitPrice, id = current[k].Id }, tx);
                    diff = true;
                }
            if (!diff) continue;
            var posted = await conn.ExecuteScalarAsync<string>("select status from vouchers where id = @id", new { id = o.InVoucherId }, tx) == "posted";
            await TradeService.RebuildInTxAsync(conn, tx, companyId, userId, o.InVoucherId!.Value, posted);
            changed = true;
        }
        return changed;
    }

    private static (List<TradeLineInput> Lines, bool Exact) InLines(OrderRow o, List<LineRow> lines, decimal cost)
    {
        if (o.Kind == "assemble")
        {
            var (price, exact) = Assembly.PriceFor(cost, o.Quantity);
            return ([new TradeLineInput(o.ProductId, o.WarehouseId, null, null, o.Quantity, price, null, null, null, null, null, null)], exact);
        }
        var parts = Assembly.Allocate(cost, lines.Select(l => l.Weight).ToList());
        var all = true;
        var result = new List<TradeLineInput>();
        for (var k = 0; k < lines.Count; k++)
        {
            var (price, exact) = Assembly.PriceFor(parts[k], lines[k].Quantity);
            all &= exact;
            result.Add(new TradeLineInput(lines[k].ItemId, lines[k].WarehouseId, null, null, lines[k].Quantity, price, null, null, null, null, null, null));
        }
        return (result, all);
    }

    /// <summary>Tỷ trọng chia giá trị khi tháo dỡ: số lượng × giá mua khai báo; chưa có giá mua thì giá vốn bình quân hiện tại; chưa có nữa thì 1.</summary>
    private static async Task<decimal[]> Weights(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, List<LineRow> lines, DateTime date)
    {
        var info = (await conn.QueryAsync<(int Id, decimal Purchase, decimal Avg)>("""
            select i.id, coalesce(i.purchase_price, 0),
                   coalesce((select case when sum(q) > 0 then sum(v) / sum(q) end from (
                       select quantity as q, value as v from item_openings where company_id = @companyId and item_id = i.id
                       union all
                       select qty_in - qty_out, value_in - value_out from stock_entries where company_id = @companyId and item_id = i.id and posting_date <= @date::date
                   ) x), 0)
            from items i where i.id = any(@ids)
            """, new { companyId, ids = lines.Select(l => l.ItemId).ToArray(), date }, tx)).ToDictionary(x => x.Id);
        return lines.Select(l =>
        {
            var unit = info.TryGetValue(l.ItemId, out var x) ? (x.Purchase > 0 ? x.Purchase : x.Avg > 0 ? x.Avg : 1) : 1;
            return decimal.Round(l.Quantity * unit, 2, MidpointRounding.AwayFromZero);
        }).ToArray();
    }

    private static async Task UndoCore(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, OrderRow o)
    {
        foreach (var vid in new[] { o.InVoucherId, o.OutVoucherId, o.CostVoucherId })
        {
            if (vid is not long v) continue;
            var date = await conn.ExecuteScalarAsync<DateTime?>("select posting_date::timestamp from vouchers where id = @v", new { v }, tx);
            if (date is null) continue;
            await VoucherService.EnsurePeriodOpen(conn, tx, companyId, date.Value);
            await EInvoiceService.EnsureVoucherEditable(conn, tx, v, forDelete: true);
        }
        await conn.ExecuteAsync("""
            update assembly_orders set status = 'draft', done_date = null, out_voucher_id = null, in_voucher_id = null, cost_voucher_id = null where id = @id
            """, new { id = o.Id }, tx);
        // Xoá phiếu nhập trước (linh kiện / hàng đã nhập có thể đã xuất tiếp → kiểm tồn âm báo lỗi), rồi phiếu xuất.
        if (o.InVoucherId is long inId) await TradeService.DeleteInTxAsync(conn, tx, companyId, inId);
        if (o.OutVoucherId is long outId) await TradeService.DeleteInTxAsync(conn, tx, companyId, outId);
        if (o.CostVoucherId is long costId) await conn.ExecuteAsync("delete from vouchers where id = @costId", new { costId }, tx);
    }

    private static string KindOf(string? kind) => kind?.Trim().ToLowerInvariant() switch
    {
        "assemble" or "lr" => "assemble",
        "disassemble" or "td" => "disassemble",
        _ => throw new ErpException("Loại lệnh: lắp ráp hoặc tháo dỡ."),
    };

    private static async Task<List<(int ItemId, decimal Quantity, int WarehouseId)>> ValidLines(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, AssemblyInput i)
    {
        var product = await conn.QuerySingleOrDefaultAsync<(string Type, bool Active)?>(
            "select item_type, is_active from items where id = @id and company_id = @companyId", new { id = i.ProductId, companyId }, tx)
            ?? throw new ErpException("Chưa chọn hàng lắp ráp / tháo dỡ.");
        if (product.Type == "service") throw new ErpException("Hàng lắp ráp / tháo dỡ phải là mặt hàng có theo dõi kho, không phải dịch vụ.");
        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouses where id = @id and company_id = @companyId)", new { id = i.WarehouseId, companyId }, tx))
            throw new ErpException("Chưa chọn kho.");
        var src = i.Lines is { Count: > 0 }
            ? i.Lines.Select(l => (l.ItemId, l.Quantity, l.WarehouseId ?? i.WarehouseId)).ToList()
            : Assembly.Scale(await Bom(conn, tx, companyId, i.ProductId), i.Quantity).Select(s => (s.ItemId, s.Quantity, i.WarehouseId)).ToList();
        if (Assembly.Problem(i.ProductId, i.Quantity, src.Select(s => (s.Item1, s.Item2)).ToList()) is { } p) throw new ErpException(p);
        var ids = src.Select(s => s.Item1).Distinct().ToArray();
        var types = (await conn.QueryAsync<(int Id, string Type, string Code)>(
            "select id, item_type, code from items where company_id = @companyId and id = any(@ids)", new { companyId, ids }, tx)).ToDictionary(x => x.Id);
        if (types.Count != ids.Length) throw new ErpException("Có linh kiện không thuộc đơn vị.");
        if (types.Values.Where(t => t.Type == "service").Select(t => t.Code).FirstOrDefault() is { } svc)
            throw new ErpException($"Linh kiện {svc} là dịch vụ — chỉ dùng mặt hàng có theo dõi kho.");
        var whs = src.Select(s => s.Item3).Distinct().ToArray();
        if (await conn.ExecuteScalarAsync<int>("select count(*) from warehouses where company_id = @companyId and id = any(@whs)", new { companyId, whs }, tx) != whs.Length)
            throw new ErpException("Có kho linh kiện không thuộc đơn vị.");
        return src;
    }

    /// <summary>Chi phí thêm: quy tắc chung + TK chi tiết có trong hệ thống, TK theo dõi đối tượng thì phải chọn đối tượng của đơn vị.</summary>
    private static async Task<List<CostRow>> ValidCosts(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, AssemblyInput i)
    {
        var raw = (i.Costs ?? []).Where(c => !(string.IsNullOrWhiteSpace(c.Account) && c.Amount == 0 && string.IsNullOrWhiteSpace(c.Description))).ToList();
        if (Assembly.CostProblem(raw.Select(c => (c.Account, c.Amount)).ToList()) is { } p) throw new ErpException(p);
        var result = new List<CostRow>();
        for (var k = 0; k < raw.Count; k++)
        {
            var acc = raw[k].Account!.Trim();
            var a = await conn.QuerySingleOrDefaultAsync<(bool Detail, bool TrackPartner)?>("""
                select not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code), a.track_partner
                from accounts a where a.company_id = @companyId and a.code = @acc
                """, new { companyId, acc }, tx) ?? throw new ErpException($"Chi phí dòng {k + 1}: TK {acc} không có trong hệ thống tài khoản.");
            if (!a.Detail) throw new ErpException($"Chi phí dòng {k + 1}: TK {acc} có TK chi tiết — chọn TK chi tiết.");
            if (a.TrackPartner && raw[k].PartnerId is null) throw new ErpException($"Chi phí dòng {k + 1}: TK {acc} theo dõi theo đối tượng — chọn đối tượng.");
            if (raw[k].PartnerId is int pid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where id = @pid and company_id = @companyId)",
                    new { pid, companyId }, tx))
                throw new ErpException($"Chi phí dòng {k + 1}: đối tượng không thuộc đơn vị.");
            result.Add(new CostRow(Clean(raw[k].Description), acc, raw[k].PartnerId, raw[k].Amount));
        }
        return result;
    }

    private static async Task SaveCosts(NpgsqlConnection conn, NpgsqlTransaction tx, int orderId, List<CostRow> costs)
    {
        for (var k = 0; k < costs.Count; k++)
            await conn.ExecuteAsync("""
                insert into assembly_order_costs(order_id, line_no, description, account, partner_id, amount) values (@orderId, @no, @d, @a, @p, @m)
                """, new { orderId, no = k + 1, d = costs[k].Description, a = costs[k].Account, p = costs[k].PartnerId, m = costs[k].Amount }, tx);
    }

    private static async Task<List<CostRow>> Costs(IDbConnection conn, IDbTransaction? tx, int orderId)
        => (await conn.QueryAsync<CostRow>("""
            select description as "Description", account as "Account", partner_id as "PartnerId", amount as "Amount"
            from assembly_order_costs where order_id = @orderId order by line_no
            """, new { orderId }, tx)).ToList();

    private static async Task SaveLines(NpgsqlConnection conn, NpgsqlTransaction tx, int orderId, List<(int ItemId, decimal Quantity, int WarehouseId)> lines)
    {
        for (var k = 0; k < lines.Count; k++)
            await conn.ExecuteAsync("insert into assembly_order_lines(order_id, line_no, item_id, quantity, warehouse_id) values (@orderId, @no, @item, @q, @wh)",
                new { orderId, no = k + 1, item = lines[k].ItemId, q = lines[k].Quantity, wh = lines[k].WarehouseId }, tx);
    }

    private static async Task<List<Assembly.BomLine>> Bom(IDbConnection conn, IDbTransaction? tx, int companyId, int productId)
        => (await conn.QueryAsync<Assembly.BomLine>("""
            select material_id as "MaterialId", quantity as "Quantity", loss_rate as "LossRate" from item_boms
            where company_id = @companyId and product_id = @productId order by id
            """, new { companyId, productId }, tx)).ToList();

    private static async Task<IEnumerable<LineRow>> Lines(IDbConnection conn, IDbTransaction tx, int orderId)
        => await conn.QueryAsync<LineRow>("""
            select id as "Id", line_no as "LineNo", item_id as "ItemId", quantity as "Quantity", warehouse_id as "WarehouseId", weight as "Weight"
            from assembly_order_lines where order_id = @orderId order by line_no
            """, new { orderId }, tx);

    private static async Task<OrderRow> Load(IDbConnection conn, IDbTransaction? tx, int companyId, int id, bool forUpdate = false)
        => await conn.QuerySingleOrDefaultAsync<OrderRow>($"""
            select id as "Id", kind as "Kind", order_no as "OrderNo", order_date::timestamp as "OrderDate", product_id as "ProductId", quantity as "Quantity",
                   warehouse_id as "WarehouseId", description as "Description", status as "Status", out_voucher_id as "OutVoucherId", in_voucher_id as "InVoucherId",
                   cost_voucher_id as "CostVoucherId"
            from assembly_orders where id = @id and company_id = @companyId {(forUpdate ? "for update" : "")}
            """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy lệnh lắp ráp / tháo dỡ.", 404);

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
