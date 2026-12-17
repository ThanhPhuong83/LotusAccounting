using System.Data;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="SourceLineId">Lô xuất (hàng đích danh, lệnh lắp ráp): dòng nhập; hoặc <paramref name="SourceOpeningId"/> tồn đầu kỳ. Trống = tự chọn khi thực hiện.</param>
/// <param name="BinId">Vị trí trong kho của linh kiện (lắp ráp: nơi lấy; tháo dỡ: nơi để) — thuộc kho của dòng.</param>
/// <param name="Serials">Serial của linh kiện (hàng theo dõi serial): lắp ráp — serial lấy ra; tháo dỡ — serial thu hồi.</param>
/// <param name="LotNo">Tháo dỡ (159): số lô / hạn dùng của linh kiện thu hồi (nhập kho) — mặt hàng theo dõi lô để trống thì tự sinh.</param>
public sealed record AssemblyLineInput(int ItemId, decimal Quantity, int? WarehouseId, long? SourceLineId = null, int? SourceOpeningId = null, int? BinId = null,
    List<string>? Serials = null, string? LotNo = null, DateTime? ExpiryDate = null);
/// <summary>Chi phí thêm của lệnh: ghi Nợ 154 / Có <paramref name="Account"/> khi thực hiện, cộng vào giá trị nhập kho.</summary>
public sealed record AssemblyCostInput(string? Description, string? Account, int? PartnerId, decimal Amount);
/// <param name="SourceLineId">Tháo dỡ hàng đích danh: lô của hàng đem tháo (dòng nhập / <paramref name="SourceOpeningId"/> tồn đầu kỳ); trống = tự chọn.</param>
/// <param name="BinId">Vị trí của hàng chính trong kho của lệnh (lắp ráp: nơi để hàng lắp xong; tháo dỡ: nơi lấy hàng đem tháo).</param>
/// <param name="Serials">Serial của hàng chính (hàng theo dõi serial): lắp ráp — serial hàng lắp xong; tháo dỡ — serial hàng đem tháo.</param>
/// <param name="LotNo">Lắp ráp (159): số lô / hạn dùng của hàng lắp xong (nhập kho) — mặt hàng theo dõi lô để trống thì tự sinh.</param>
public sealed record AssemblyInput(string Kind, DateTime OrderDate, int ProductId, decimal Quantity, int WarehouseId, string? Description, List<AssemblyLineInput>? Lines,
    List<AssemblyCostInput>? Costs = null, long? SourceLineId = null, int? SourceOpeningId = null, int? BinId = null, List<string>? Serials = null,
    string? LotNo = null, DateTime? ExpiryDate = null);
public sealed record AssemblyExecuteInput(DateTime? Date, bool Post);

/// <summary>
/// Lệnh lắp ráp / tháo dỡ: lập lệnh (linh kiện lấy theo định mức hoặc nhập tay), thực hiện → phiếu xuất kho + phiếu nhập kho qua TK 154,
/// huỷ thực hiện → xoá hai phiếu. Tính giá xuất kho cuối tháng gọi <see cref="SyncAsync"/> để giá nhập luôn bằng giá xuất.
/// Chi phí thêm (nhân công, thuê gia công, dịch vụ): thực hiện lập phiếu kế toán Nợ 154 / Có TK đối ứng, giá trị nhập = giá trị xuất + chi phí thêm.
/// </summary>
public static class AssemblyEndpoints
{
    private sealed record OrderRow(int Id, string Kind, string OrderNo, DateTime OrderDate, int ProductId, decimal Quantity, int WarehouseId,
        string? Description, string Status, long? OutVoucherId, long? InVoucherId, long? CostVoucherId = null, long? SourceLineId = null, int? SourceOpeningId = null,
        int? BinId = null, string? SerialText = null, string? LotNo = null, DateTime? ExpiryDate = null)
    {
        // Dapper không khớp được cột varchar[] với tham số hàm dựng → đọc dạng chuỗi nối bằng xuống dòng.
        public string[]? Serials => SerialText?.Split('\n');
    }
    /// <summary>Dòng linh kiện hợp lệ (kèm lô xuất nếu là hàng đích danh).</summary>
    private sealed record OrderLine(int ItemId, decimal Quantity, int WarehouseId, long? SourceLineId = null, int? SourceOpeningId = null, int? BinId = null,
        List<string>? Serials = null, string? LotNo = null, DateTime? ExpiryDate = null);
    private sealed record CostRow(string? Description, string Account, int? PartnerId, decimal Amount);

    private sealed record LineRow(int Id, int LineNo, int ItemId, decimal Quantity, int WarehouseId, decimal Weight, long? SourceLineId, int? SourceOpeningId, int? BinId,
        string? SerialText, string? LotNo, DateTime? ExpiryDate)
    {
        public string[]? Serials => SerialText?.Split('\n');
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/assembly-orders").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db, DateTime? from, DateTime? to) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync("""
                select o.id, o.kind, o.order_no, o.order_date::timestamp as order_date, o.status, o.quantity, o.description,
                       i.code as product_code, i.name as product_name, i.unit, w.code as warehouse_code, (select b.code from warehouse_bins b where b.id = o.bin_id) as bin_code,
                       (select count(*) from assembly_order_lines l where l.order_id = o.id)::int as lines,
                       o.out_voucher_id, vo.voucher_no as out_voucher_no, o.in_voucher_id, vi.voucher_no as in_voucher_no,
                       (select coalesce(sum(t.cost_amount), 0) from trade_lines t where t.voucher_id = o.out_voucher_id) as value,
                       (select coalesce(sum(c.amount), 0) from assembly_order_costs c where c.order_id = o.id) as extra_cost,
                       o.cost_voucher_id, vc.voucher_no as cost_voucher_no,
                       (o.status = 'done' and 'draft' in (vo.status, vi.status, coalesce(vc.status, 'posted'))) as unposted,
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
                       l.bin_id, b.code as bin_code, t.unit_cost, t.cost_amount, l.source_line_id, l.source_opening_id, coalesce(l.serials, '{}') as serials, i.track_serial,
                       case when l.source_line_id is not null then (select coalesce(st.lot_no, sv.voucher_no) from trade_lines st join vouchers sv on sv.id = st.voucher_id where st.id = l.source_line_id)
                            when l.source_opening_id is not null then (select coalesce(so.lot_no, 'Tồn đầu kỳ') from item_openings so where so.id = l.source_opening_id) end as lot,
                       l.lot_no, l.expiry_date, i.track_lot, i.track_expiry
                from assembly_order_lines l join items i on i.id = l.item_id join warehouses w on w.id = l.warehouse_id
                left join warehouse_bins b on b.id = l.bin_id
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
                serials = o.Serials ?? [],
                track_serial = await conn.ExecuteScalarAsync<bool>("select track_serial from items where id = @p", new { p = o.ProductId }),
                bin_id = o.BinId,
                bin_code = o.BinId is int ob ? await conn.ExecuteScalarAsync<string?>("select code from warehouse_bins where id = @ob", new { ob }) : null,
                source_line_id = o.SourceLineId, source_opening_id = o.SourceOpeningId,
                lot = o.SourceLineId is long sl ? await conn.ExecuteScalarAsync<string?>(
                        "select coalesce(t.lot_no, v.voucher_no) from trade_lines t join vouchers v on v.id = t.voucher_id where t.id = @sl", new { sl })
                    : o.SourceOpeningId is int so0 ? await conn.ExecuteScalarAsync<string?>("select coalesce(lot_no, 'Tồn đầu kỳ') from item_openings where id = @so0", new { so0 }) : null,
                lot_no = o.LotNo, expiry_date = o.ExpiryDate,
                costs = (await Costs(conn, null, id)).Select(c => new { description = c.Description, account = c.Account, partner_id = c.PartnerId, amount = c.Amount }),
                cost_voucher_id = o.CostVoucherId,
                cost_voucher_no = o.CostVoucherId is long cv ? await conn.ExecuteScalarAsync<string?>("select voucher_no from vouchers where id = @cv", new { cv }) : null,
            });
        }).RequirePerm(Perm.VoucherView);

        // Linh kiện theo định mức cho số lượng hàng.
        g.MapGet("/bom/{productId:int}", async (HttpContext ctx, Db db, int productId, decimal? quantity, DateTime? date) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var bom = await Bom(conn, null, companyId, productId, date ?? DateTime.Today);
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
            var lines = await ValidLines(conn, tx, companyId, i, kind);
            var costs = await ValidCosts(conn, tx, companyId, i);
            var prefix = (kind == "assemble" ? "LR" : "TD") + i.OrderDate.ToString("yyMM");
            var last = await conn.ExecuteScalarAsync<int?>("""
                select max(substring(order_no from length(@prefix) + 1)::int) from assembly_orders
                where company_id = @companyId and order_no like @prefix || '%' and substring(order_no from length(@prefix) + 1) ~ '^[0-9]+$'
                """, new { companyId, prefix }, tx) ?? 0;
            var no = $"{prefix}{last + 1:0000}";
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into assembly_orders(company_id, kind, order_no, order_date, product_id, quantity, warehouse_id, description, created_by,
                                            source_line_id, source_opening_id, bin_id, serials, lot_no, expiry_date)
                values (@companyId, @kind, @no, @date::date, @ProductId, @Quantity, @WarehouseId, @desc, @uid, @lotLine, @lotOpening, @BinId, @serials,
                        @lotNo, @expiry::date) returning id
                """, new { companyId, kind, no, date = i.OrderDate.Date, i.ProductId, i.Quantity, i.WarehouseId, desc = Clean(i.Description), uid = ctx.UserId(), i.BinId,
                lotNo = ProductLot(i, kind).No, expiry = ProductLot(i, kind).Expiry,
                serials = await ProductSerialsAsync(conn, tx, i),
                lotLine = kind == "disassemble" ? i.SourceLineId : null, lotOpening = kind == "disassemble" ? i.SourceOpeningId : null }, tx);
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
            var lines = await ValidLines(conn, tx, companyId, i, kind);
            var costs = await ValidCosts(conn, tx, companyId, i);
            await conn.ExecuteAsync("""
                update assembly_orders set order_date = @date::date, product_id = @ProductId, quantity = @Quantity, warehouse_id = @WarehouseId, description = @desc,
                    source_line_id = @lotLine, source_opening_id = @lotOpening, bin_id = @BinId, serials = @serials, lot_no = @lotNo, expiry_date = @expiry::date
                where id = @id
                """, new { id, date = i.OrderDate.Date, i.ProductId, i.Quantity, i.WarehouseId, desc = Clean(i.Description), i.BinId,
                lotNo = ProductLot(i, kind).No, expiry = ProductLot(i, kind).Expiry,
                serials = await ProductSerialsAsync(conn, tx, i),
                lotLine = kind == "disassemble" ? i.SourceLineId : null, lotOpening = kind == "disassemble" ? i.SourceOpeningId : null }, tx);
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
            var r = await ExecuteCoreAsync(conn, tx, trade, vouchers, companyId, userId, id, i.Date, i.Post);
            await tx.CommitAsync();
            return Results.Ok(r);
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

    /// <summary>Thực hiện lệnh lắp ráp / tháo dỡ trong giao dịch của người gọi (phiếu xuất, chi phí thêm, phiếu nhập qua TK 154). Dùng chung cho màn lệnh và hạ cấp hàng không đạt.</summary>
    internal static async Task<object> ExecuteCoreAsync(NpgsqlConnection conn, NpgsqlTransaction tx, TradeService trade, VoucherService vouchers, int companyId, int userId, int id, DateTime? dateIn, bool post)
    {
            var o = await Load(conn, tx, companyId, id, forUpdate: true);
            if (o.Status == "done") throw new ErpException("Lệnh đã thực hiện.");
            var lines = (await Lines(conn, tx, id)).ToList();
            if (Assembly.Problem(o.ProductId, o.Quantity, lines.Select(l => (l.ItemId, l.Quantity)).ToList()) is { } p) throw new ErpException(p);
            var date = (dateIn ?? o.OrderDate).Date;
            var product = await conn.QuerySingleAsync<(string Code, string Name)>("select code, name from items where id = @id", new { id = o.ProductId }, tx);
            var assemble = o.Kind == "assemble";
            var label = assemble ? "lắp ráp" : "tháo dỡ";

            // 0) Hàng đích danh chưa chọn lô: tự chọn lô nhập trước xuất trước trong kho (lưu lại trên lệnh).
            if (assemble) lines = await AutoLotsAsync(conn, tx, companyId, id, lines, date);
            else o = await AutoProductLotAsync(conn, tx, companyId, o, date);

            // 1) Phiếu xuất: linh kiện (lắp ráp) hoặc hàng (tháo dỡ) → Nợ 154.
            var outLines = assemble
                ? lines.Select(l => new TradeLineInput(l.ItemId, l.WarehouseId, null, null, l.Quantity, null, null, null, null, null, null, null,
                    l.SourceLineId, l.SourceOpeningId, BinId: l.BinId, Serials: l.Serials?.ToList())).ToList()
                : [new TradeLineInput(o.ProductId, o.WarehouseId, null, null, o.Quantity, null, null, null, null, null, null, null, o.SourceLineId, o.SourceOpeningId,
                    BinId: o.BinId, Serials: o.Serials?.ToList())];
            // Người dùng lập lệnh như lập phiếu: kho bắt buộc ghi vị trí thì dòng phải có vị trí.
            var outId = await trade.SaveInTxAsync(conn, tx, companyId, userId, new TradeInput("XK", null, date, date, null, null, null, null,
                $"Xuất {(assemble ? "linh kiện " : "")}{label} {product.Code} theo lệnh {o.OrderNo}", Assembly.WipAccount, null, null, null, null, null, 0, post,
                outLines, "VND", 1), enforceBins: true);
            // Lô đích danh phải đang ở đúng kho xuất, serial đủ / đang ở kho (SaveInTxAsync không tự kiểm như lập tay).
            await TradeService.EnsureVoucherLotsAsync(conn, tx, companyId, outId);
            await SerialStore.EnsureAsync(conn, tx, companyId, outId, []);
            // Lô đang thu hồi (159) không đưa vào lắp ráp / tháo dỡ.
            await LotStore.EnsureNotRecalledAsync(conn, tx, companyId, outId, production: true);
            var cost = await conn.ExecuteScalarAsync<decimal>("select coalesce(sum(cost_amount), 0) from trade_lines where voucher_id = @outId", new { outId }, tx);

            // 1b) Chi phí thêm (nhân công, thuê gia công, dịch vụ…) → phiếu kế toán Nợ 154 / Có TK đối ứng.
            var extras = await Costs(conn, tx, id);
            long? costId = null;
            if (extras.Count > 0)
            {
                var desc = $"Chi phí {label} {product.Code} theo lệnh {o.OrderNo}";
                costId = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, new VoucherInput("PK", null, date, date, null, null, null, null, desc, "VND", 1,
                    null, null, 0, post, extras.Select(c => new VoucherLineInput(Assembly.WipAccount, c.Account, c.Amount, c.Description ?? desc, c.PartnerId, null)).ToList()));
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
                $"Nhập {(assemble ? "hàng " : "linh kiện ")}{label} {product.Code} theo lệnh {o.OrderNo}", Assembly.WipAccount, null, null, null, null, null, 0, post,
                inLines, "VND", 1), enforceBins: true);
            await SerialStore.EnsureAsync(conn, tx, companyId, inId, []);
            await conn.ExecuteAsync("""
                update assembly_orders set status = 'done', done_date = @date::date, out_voucher_id = @outId, in_voucher_id = @inId, cost_voucher_id = @costId
                where id = @id
                """, new { id, date, outId, inId, costId }, tx);
            // Số lô tự sinh của hàng nhập (159) ghi lại vào lệnh: huỷ thực hiện rồi thực hiện lại giữ nguyên số lô.
            if (assemble)
                await conn.ExecuteAsync("""
                    update assembly_orders o set lot_no = t.lot_no from trade_lines t where o.id = @id and o.lot_no is null and t.voucher_id = @inId and t.line_no = 1
                    """, new { id, inId }, tx);
            else
                await conn.ExecuteAsync("""
                    update assembly_order_lines l set lot_no = t.lot_no from trade_lines t
                    where l.order_id = @id and l.lot_no is null and t.voucher_id = @inId and t.line_no = l.line_no and t.item_id = l.item_id
                    """, new { id, inId }, tx);
            // Phiếu nhập đã gắn với lệnh → lập phiếu kiểm tra chất lượng (thành phẩm nhập từ sản xuất) nếu mặt hàng phải kiểm (158).
            await QcStore.SyncAsync(conn, tx, companyId, inId, post);
            var nos = await conn.QuerySingleAsync<(string Out, string In, string? Cost)>(
                "select (select voucher_no from vouchers where id = @outId), (select voucher_no from vouchers where id = @inId), (select voucher_no from vouchers where id = @costId)",
                new { outId, inId, costId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "execute", "assembly-order", id, $"{o.OrderNo}: {nos.Out} + {nos.In}" + (nos.Cost is null ? "" : $" + {nos.Cost}"));
            return new
            {
                out_voucher_id = outId, out_voucher_no = nos.Out, in_voucher_id = inId, in_voucher_no = nos.In, value = cost,
                cost_voucher_id = costId, cost_voucher_no = nos.Cost, extra_cost = extra, total = cost + extra,
                warning = exact ? null : "Giá trị nhập lệch vài đồng so với giá trị xuất do làm tròn đơn giá — kiểm tra số dư TK 154.",
            };
    }

    /// <summary>Lệnh lắp ráp một linh kiện ra một mặt hàng cùng số lượng (hạ cấp hàng không đạt sang mã khác, giữ giá gốc): lập lệnh, trả id.</summary>
    internal static async Task<int> CreateConversionAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, DateTime date, int toItemId, int fromItemId, decimal quantity,
        int warehouseId, int? binId, long? sourceLineId, int? sourceOpeningId, string description, IReadOnlyList<string>? serials = null)
    {
        await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('assembly:' || @companyId))", new { companyId }, tx);
        var prefix = "LR" + date.ToString("yyMM");
        var last = await conn.ExecuteScalarAsync<int?>("""
            select max(substring(order_no from length(@prefix) + 1)::int) from assembly_orders
            where company_id = @companyId and order_no like @prefix || '%' and substring(order_no from length(@prefix) + 1) ~ '^[0-9]+$'
            """, new { companyId, prefix }, tx) ?? 0;
        var id = await conn.ExecuteScalarAsync<int>("""
            insert into assembly_orders(company_id, kind, order_no, order_date, product_id, quantity, warehouse_id, description, created_by, bin_id)
            values (@companyId, 'assemble', @no, @date::date, @toItemId, @quantity, @warehouseId, @description, @userId, @binId) returning id
            """, new { companyId, no = $"{prefix}{last + 1:0000}", date = date.Date, toItemId, quantity, warehouseId, description = description.Length > 500 ? description[..500] : description, userId, binId }, tx);
        await conn.ExecuteAsync("""
            insert into assembly_order_lines(order_id, line_no, item_id, quantity, warehouse_id, source_line_id, source_opening_id, bin_id, serials)
            values (@id, 1, @fromItemId, @quantity, @warehouseId, @sourceLineId, @sourceOpeningId, @binId, @serials)
            """, new { id, fromItemId, quantity, warehouseId, sourceLineId, sourceOpeningId, binId, serials = serials is { Count: > 0 } ? serials.ToArray() : null }, tx);
        return id;
    }

    /// <summary>Huỷ thực hiện và xoá lệnh (huỷ lần hạ cấp).</summary>
    internal static async Task DeleteOrderAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int id)
    {
        var o = await Load(conn, tx, companyId, id, forUpdate: true);
        if (o.Status == "done") await UndoCore(conn, tx, companyId, o);
        await conn.ExecuteAsync("delete from assembly_orders where id = @id", new { id }, tx);
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// Sau khi tính lại giá xuất kho: lệnh đã thực hiện trong khoảng ngày có giá trị nhập khác giá trị xuất → sửa đơn giá phiếu nhập và dựng lại.
    /// Trả true nếu có phiếu nhập thay đổi (giá bình quân của hàng nhập đổi theo — cần tính lại lượt nữa).
    /// </summary>
    internal static async Task<bool> SyncAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, DateTime from, DateTime to)
    {
        var orders = await DoneOrdersAsync(conn, tx, companyId, from, to, null);
        var changed = false;
        foreach (var o in orders) changed |= await SyncOrderAsync(conn, tx, companyId, userId, o);
        return changed;
    }

    /// <summary>Một lệnh đã thực hiện: lấy lại giá trị phiếu nhập theo giá xuất hiện tại (trước khi ghi sổ bộ phiếu nháp của lệnh).</summary>
    internal static async Task SyncOneAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int orderId)
    {
        foreach (var o in await DoneOrdersAsync(conn, tx, companyId, null, null, orderId)) await SyncOrderAsync(conn, tx, companyId, userId, o);
    }

    private static async Task<List<OrderRow>> DoneOrdersAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, DateTime? from, DateTime? to, int? orderId)
        => (await conn.QueryAsync<OrderRow>("""
            select o.id as "Id", o.kind as "Kind", o.order_no as "OrderNo", o.order_date::timestamp as "OrderDate", o.product_id as "ProductId",
                   o.quantity as "Quantity", o.warehouse_id as "WarehouseId", o.description as "Description", o.status as "Status",
                   o.out_voucher_id as "OutVoucherId", o.in_voucher_id as "InVoucherId", o.cost_voucher_id as "CostVoucherId",
                   o.source_line_id as "SourceLineId", o.source_opening_id as "SourceOpeningId", o.bin_id as "BinId",
                   array_to_string(o.serials, chr(10)) as "SerialText", o.lot_no as "LotNo", o.expiry_date::timestamp as "ExpiryDate"
            from assembly_orders o join vouchers v on v.id = o.in_voucher_id
            where o.company_id = @companyId and o.status = 'done' and o.out_voucher_id is not null
              and (@from::date is null or v.posting_date between @from::date and @to::date) and (@orderId::int is null or o.id = @orderId)
            order by v.posting_date, o.id
            """, new { companyId, from, to, orderId }, tx)).ToList();

    private static async Task<bool> SyncOrderAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, OrderRow o)
    {
        var cost = await conn.ExecuteScalarAsync<decimal>("select coalesce(sum(cost_amount), 0) from trade_lines where voucher_id = @id", new { id = o.OutVoucherId }, tx);
        // + chi phí thêm đã ghi Nợ 154 (phiếu kế toán của lệnh — không sửa riêng được).
        if (o.CostVoucherId is long cv)
            cost += await conn.ExecuteScalarAsync<decimal>("select coalesce(total_amount_vnd, 0) from vouchers where id = @cv", new { cv }, tx);
        var lines = (await Lines(conn, tx, o.Id)).ToList();
        var (target, _) = InLines(o, lines, cost);
        var current = (await conn.QueryAsync<(long Id, decimal Price)>(
            "select id, unit_price from trade_lines where voucher_id = @id order by line_no", new { id = o.InVoucherId }, tx)).ToList();
        if (current.Count != target.Count) return false;
        var diff = false;
        for (var k = 0; k < current.Count; k++)
            if (current[k].Price != target[k].UnitPrice)
            {
                await conn.ExecuteAsync("update trade_lines set unit_price = @p where id = @id", new { p = target[k].UnitPrice, id = current[k].Id }, tx);
                diff = true;
            }
        if (!diff) return false;
        var posted = await conn.ExecuteScalarAsync<string>("select status from vouchers where id = @id", new { id = o.InVoucherId }, tx) == "posted";
        await TradeService.RebuildInTxAsync(conn, tx, companyId, userId, o.InVoucherId!.Value, posted);
        return true;
    }

    private static (List<TradeLineInput> Lines, bool Exact) InLines(OrderRow o, List<LineRow> lines, decimal cost)
    {
        if (o.Kind == "assemble")
        {
            var (price, exact) = Assembly.PriceFor(cost, o.Quantity);
            return ([new TradeLineInput(o.ProductId, o.WarehouseId, null, null, o.Quantity, price, null, null, null, null, null, null, BinId: o.BinId,
                Serials: o.Serials?.ToList(), LotNo: o.LotNo, ExpiryDate: o.ExpiryDate)], exact);
        }
        var parts = Assembly.Allocate(cost, lines.Select(l => l.Weight).ToList());
        var all = true;
        var result = new List<TradeLineInput>();
        for (var k = 0; k < lines.Count; k++)
        {
            var (price, exact) = Assembly.PriceFor(parts[k], lines[k].Quantity);
            all &= exact;
            result.Add(new TradeLineInput(lines[k].ItemId, lines[k].WarehouseId, null, null, lines[k].Quantity, price, null, null, null, null, null, null, BinId: lines[k].BinId,
                Serials: lines[k].Serials?.ToList(), LotNo: lines[k].LotNo, ExpiryDate: lines[k].ExpiryDate));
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

    private static async Task<List<OrderLine>> ValidLines(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, AssemblyInput i, string kind)
    {
        var product = await conn.QuerySingleOrDefaultAsync<(string Type, bool Active)?>(
            "select item_type, is_active from items where id = @id and company_id = @companyId", new { id = i.ProductId, companyId }, tx)
            ?? throw new ErpException("Chưa chọn hàng lắp ráp / tháo dỡ.");
        if (product.Type == "service") throw new ErpException("Hàng lắp ráp / tháo dỡ phải là mặt hàng có theo dõi kho, không phải dịch vụ.");
        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouses where id = @id and company_id = @companyId)", new { id = i.WarehouseId, companyId }, tx))
            throw new ErpException("Chưa chọn kho.");
        var src = i.Lines is { Count: > 0 }
            ? i.Lines.Select((l, k) => new OrderLine(l.ItemId, l.Quantity, l.WarehouseId ?? i.WarehouseId, l.SourceLineId, l.SourceOpeningId, l.BinId,
                SerialRules.Normalize($"Dòng {k + 1}", l.Serials) is { Count: > 0 } sl ? sl : null,
                kind == "disassemble" ? LotNumbers.Clean(l.LotNo, $"Dòng {k + 1}") : null, kind == "disassemble" ? l.ExpiryDate?.Date : null)).ToList()
            : Assembly.Scale(await Bom(conn, tx, companyId, i.ProductId, i.OrderDate), i.Quantity).Select(s => new OrderLine(s.ItemId, s.Quantity, i.WarehouseId)).ToList();
        if (Assembly.Problem(i.ProductId, i.Quantity, src.Select(s => (s.ItemId, s.Quantity)).ToList()) is { } p) throw new ErpException(p);
        var ids = src.Select(s => s.ItemId).Distinct().ToArray();
        var types = (await conn.QueryAsync<(int Id, string Type, string Code, bool Track)>(
            "select id, item_type, code, track_serial from items where company_id = @companyId and id = any(@ids)", new { companyId, ids }, tx)).ToDictionary(x => x.Id);
        if (types.Count != ids.Length) throw new ErpException("Có linh kiện không thuộc đơn vị.");
        for (var k = 0; k < src.Count; k++)
            if (src[k].Serials is { Count: > 0 } ls)
            {
                if (!types[src[k].ItemId].Track) throw new ErpException($"Dòng {k + 1}: linh kiện {types[src[k].ItemId].Code} không theo dõi serial.");
                if (ls.Count > src[k].Quantity) throw new ErpException($"Dòng {k + 1}: {ls.Count} serial nhiều hơn số lượng {src[k].Quantity:0.###}.");
            }
        if (types.Values.Where(t => t.Type == "service").Select(t => t.Code).FirstOrDefault() is { } svc)
            throw new ErpException($"Linh kiện {svc} là dịch vụ — chỉ dùng mặt hàng có theo dõi kho.");
        var whs = src.Select(s => s.WarehouseId).Distinct().ToArray();
        if (await conn.ExecuteScalarAsync<int>("select count(*) from warehouses where company_id = @companyId and id = any(@whs)", new { companyId, whs }, tx) != whs.Length)
            throw new ErpException("Có kho linh kiện không thuộc đơn vị.");
        // Vị trí: hàng chính thuộc kho của lệnh, linh kiện thuộc kho của dòng.
        var binIds = src.Select(s => s.BinId).Append(i.BinId).OfType<int>().Distinct().ToArray();
        if (binIds.Length > 0)
        {
            var bins = (await conn.QueryAsync<(int Id, int Wh, string Code)>("select id, warehouse_id, code from warehouse_bins where company_id = @companyId and id = any(@binIds)",
                new { companyId, binIds }, tx)).ToDictionary(b => b.Id);
            if (i.BinId is int hb && (!bins.TryGetValue(hb, out var hbr) || hbr.Wh != i.WarehouseId))
                throw new ErpException($"Vị trí {(bins.TryGetValue(hb, out var x) ? x.Code + " " : "")}không thuộc kho của hàng {(kind == "assemble" ? "lắp ráp" : "tháo dỡ")}.");
            for (var k = 0; k < src.Count; k++)
                if (src[k].BinId is int lb && (!bins.TryGetValue(lb, out var lbr) || lbr.Wh != src[k].WarehouseId))
                    throw new ErpException($"Dòng {k + 1}: vị trí {(bins.TryGetValue(lb, out var y) ? y.Code + " " : "")}không thuộc kho của dòng.");
        }
        // Lô: lắp ráp chọn ở dòng linh kiện (xuất); tháo dỡ chọn cho hàng đem tháo (linh kiện là hàng nhập vào, không chọn lô).
        var specific = await SpecificItems(conn, tx, companyId, ids.Append(i.ProductId));
        for (var k = 0; k < src.Count; k++)
        {
            if (kind == "assemble" && (i.Lines?[k].LotNo is { Length: > 0 } || i.Lines?[k].ExpiryDate is not null))
                throw new ErpException($"Dòng {k + 1}: linh kiện xuất khi lắp ráp chọn lô xuất, không ghi số lô mới.");
            if (kind == "disassemble" && (src[k].SourceLineId is not null || src[k].SourceOpeningId is not null))
                throw new ErpException($"Dòng {k + 1}: linh kiện nhập lại khi tháo dỡ không chọn lô (lô chọn cho hàng đem tháo).");
            await CheckLot(conn, tx, companyId, src[k].ItemId, specific.Contains(src[k].ItemId), src[k].SourceLineId, src[k].SourceOpeningId, $"Dòng {k + 1}");
        }
        if (kind == "assemble" && (i.SourceLineId is not null || i.SourceOpeningId is not null))
            throw new ErpException("Lệnh lắp ráp: chọn lô ở dòng linh kiện, không chọn lô cho hàng lắp ráp (hàng nhập vào).");
        await CheckLot(conn, tx, companyId, i.ProductId, specific.Contains(i.ProductId), i.SourceLineId, i.SourceOpeningId, "Hàng tháo dỡ");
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

    private static async Task SaveLines(NpgsqlConnection conn, NpgsqlTransaction tx, int orderId, List<OrderLine> lines)
    {
        for (var k = 0; k < lines.Count; k++)
            await conn.ExecuteAsync("""
                insert into assembly_order_lines(order_id, line_no, item_id, quantity, warehouse_id, source_line_id, source_opening_id, bin_id, serials, lot_no, expiry_date)
                values (@orderId, @no, @item, @q, @wh, @sl, @so, @bin, @serials, @lotNo, @expiry::date)
                """, new { orderId, no = k + 1, item = lines[k].ItemId, q = lines[k].Quantity, wh = lines[k].WarehouseId, sl = lines[k].SourceLineId,
                so = lines[k].SourceOpeningId, bin = lines[k].BinId, serials = lines[k].Serials is { Count: > 0 } s ? s.ToArray() : null,
                lotNo = lines[k].LotNo, expiry = lines[k].ExpiryDate }, tx);
    }

    /// <summary>
    /// Lắp ráp: dòng linh kiện đích danh chưa chọn lô → chia vào các lô còn hàng ở kho xuất theo nhập trước xuất trước (tách dòng nếu cần nhiều lô),
    /// trừ phần các dòng khác của lệnh đã chọn cùng lô; lưu lại dòng đã chia. Không đủ hàng trong các lô → báo lỗi.
    /// </summary>
    private static async Task<List<LineRow>> AutoLotsAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int orderId, List<LineRow> lines, DateTime date)
    {
        var specific = await SpecificItems(conn, tx, companyId, lines.Select(l => l.ItemId));
        if (!lines.Any(l => specific.Contains(l.ItemId) && l.SourceLineId is null && l.SourceOpeningId is null)) return lines;
        static string Key(long? line, int? opening, int wh) => $"{line}|{opening}|{wh}";
        var used = new Dictionary<string, decimal>();
        foreach (var l in lines.Where(l => l.SourceLineId is not null || l.SourceOpeningId is not null))
            used[Key(l.SourceLineId, l.SourceOpeningId, l.WarehouseId)] = used.GetValueOrDefault(Key(l.SourceLineId, l.SourceOpeningId, l.WarehouseId)) + l.Quantity;
        var result = new List<OrderLine>();
        foreach (var l in lines)
        {
            if (!specific.Contains(l.ItemId) || l.SourceLineId is not null || l.SourceOpeningId is not null)
            {
                result.Add(new(l.ItemId, l.Quantity, l.WarehouseId, l.SourceLineId, l.SourceOpeningId, l.BinId, l.Serials?.ToList(), l.LotNo, l.ExpiryDate));
                continue;
            }
            var lots = (await TradeEndpoints.LotsAsync(conn, companyId, l.ItemId, date, null, tx)).Where(x => x.WarehouseId == l.WarehouseId).ToList();
            var (parts, shortage) = Assembly.AllocateLots(l.Quantity, lots.Select(x =>
                (x, Math.Min(x.Remaining, x.WarehouseRemaining) - used.GetValueOrDefault(Key(x.SourceLineId, x.SourceOpeningId, x.WarehouseId)))));
            if (shortage > 0)
            {
                var code = await conn.ExecuteScalarAsync<string>("select code from items where id = @id", new { id = l.ItemId }, tx);
                var wh = await conn.ExecuteScalarAsync<string>("select code from warehouses where id = @id", new { id = l.WarehouseId }, tx);
                throw new ErpException($"{code} xuất theo lô: các lô còn ở kho {wh} đến ngày {date:dd'/'MM'/'yyyy} không đủ {l.Quantity:0.###} " +
                                       $"(thiếu {shortage:0.###}) — nhập thêm hàng, chuyển lô về kho {wh} hoặc chọn lô ở kho khác.");
            }
            // Serial của dòng chia theo thứ tự cho các lô (kiểm serial đúng kho khi lập phiếu xuất).
            var serialParts = SerialRules.Distribute(l.Serials ?? [], parts.Select(x => x.Item2));
            for (var n = 0; n < parts.Count; n++)
            {
                var (lot, q) = parts[n];
                result.Add(new(l.ItemId, q, l.WarehouseId, lot.SourceLineId, lot.SourceOpeningId, l.BinId, serialParts[n].Count > 0 ? serialParts[n] : null));
                var k = Key(lot.SourceLineId, lot.SourceOpeningId, lot.WarehouseId);
                used[k] = used.GetValueOrDefault(k) + q;
            }
        }
        await conn.ExecuteAsync("delete from assembly_order_lines where order_id = @orderId", new { orderId }, tx);
        await SaveLines(conn, tx, orderId, result);
        return (await Lines(conn, tx, orderId)).ToList();
    }

    /// <summary>Tháo dỡ hàng đích danh chưa chọn lô: lấy lô nhập trước còn đủ số lượng ở kho; cần nhiều lô → báo tách lệnh (mỗi lệnh một lô).</summary>
    private static async Task<OrderRow> AutoProductLotAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, OrderRow o, DateTime date)
    {
        if (o.SourceLineId is not null || o.SourceOpeningId is not null) return o;
        if (!(await SpecificItems(conn, tx, companyId, [o.ProductId])).Contains(o.ProductId)) return o;
        var lots = (await TradeEndpoints.LotsAsync(conn, companyId, o.ProductId, date, null, tx)).Where(x => x.WarehouseId == o.WarehouseId).ToList();
        var (parts, shortage) = Assembly.AllocateLots(o.Quantity, lots.Select(x => (x, Math.Min(x.Remaining, x.WarehouseRemaining))));
        var code = await conn.ExecuteScalarAsync<string>("select code from items where id = @id", new { id = o.ProductId }, tx);
        if (shortage > 0) throw new ErpException($"{code} xuất theo lô: các lô còn ở kho không đủ {o.Quantity:0.###} để tháo dỡ (thiếu {shortage:0.###}).");
        if (parts.Count > 1)
            throw new ErpException($"{code} xuất theo lô: số lượng tháo dỡ nằm ở {parts.Count} lô — chọn lô cho lệnh, hoặc tách thành nhiều lệnh (mỗi lệnh một lô).");
        var lot = parts[0].Lot;
        await conn.ExecuteAsync("update assembly_orders set source_line_id = @sl, source_opening_id = @so where id = @id",
            new { id = o.Id, sl = lot.SourceLineId, so = lot.SourceOpeningId }, tx);
        return o with { SourceLineId = lot.SourceLineId, SourceOpeningId = lot.SourceOpeningId };
    }

    private static async Task<HashSet<int>> SpecificItems(IDbConnection conn, IDbTransaction tx, int companyId, IEnumerable<int> ids)
        => (await conn.QueryAsync<int>("select id from items where company_id = @companyId and id = any(@ids) and (cost_method = 'specific' or track_lot)",
            new { companyId, ids = ids.Distinct().ToArray() }, tx)).ToHashSet();

    /// <summary>Lô đã chọn: chỉ cho hàng đích danh, một trong hai (dòng nhập / tồn đầu kỳ), đúng mặt hàng của đơn vị.</summary>
    private static async Task CheckLot(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int itemId, bool specific, long? lineId, int? openingId, string row)
    {
        if (lineId is null && openingId is null) return;
        if (!specific) throw new ErpException($"{row}: mặt hàng không tính giá đích danh / không theo dõi lô — không chọn lô.");
        if (lineId is not null && openingId is not null) throw new ErpException($"{row}: chỉ chọn một lô.");
        var ok = lineId is long sl
            ? await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from trade_lines t join vouchers v on v.id = t.voucher_id
                              where t.id = @sl and t.item_id = @itemId and v.company_id = @companyId and v.voucher_type = any(@types))
                """, new { sl, itemId, companyId, types = TradeTypes.LotTypes }, tx)
            : await conn.ExecuteScalarAsync<bool>("select exists(select 1 from item_openings where id = @openingId and item_id = @itemId and company_id = @companyId)",
                new { openingId, itemId, companyId }, tx);
        if (!ok) throw new ErpException($"{row}: lô không đúng mặt hàng.");
    }

    private static async Task<List<Assembly.BomLine>> Bom(IDbConnection conn, IDbTransaction? tx, int companyId, int productId, DateTime date)
        => (await BomStore.DefaultAsync(conn, tx, companyId, date, [productId])).Select(n => new Assembly.BomLine(n.MaterialId, n.Quantity, n.LossRate)).ToList();

    private static async Task<IEnumerable<LineRow>> Lines(IDbConnection conn, IDbTransaction tx, int orderId)
        => await conn.QueryAsync<LineRow>("""
            select id as "Id", line_no as "LineNo", item_id as "ItemId", quantity as "Quantity", warehouse_id as "WarehouseId", weight as "Weight",
                   source_line_id as "SourceLineId", source_opening_id as "SourceOpeningId", bin_id as "BinId", array_to_string(serials, chr(10)) as "SerialText",
                   lot_no as "LotNo", expiry_date::timestamp as "ExpiryDate"
            from assembly_order_lines where order_id = @orderId order by line_no
            """, new { orderId }, tx);

    private static async Task<OrderRow> Load(IDbConnection conn, IDbTransaction? tx, int companyId, int id, bool forUpdate = false)
        => await conn.QuerySingleOrDefaultAsync<OrderRow>($"""
            select id as "Id", kind as "Kind", order_no as "OrderNo", order_date::timestamp as "OrderDate", product_id as "ProductId", quantity as "Quantity",
                   warehouse_id as "WarehouseId", description as "Description", status as "Status", out_voucher_id as "OutVoucherId", in_voucher_id as "InVoucherId",
                   cost_voucher_id as "CostVoucherId", source_line_id as "SourceLineId", source_opening_id as "SourceOpeningId", bin_id as "BinId",
                   array_to_string(serials, chr(10)) as "SerialText", lot_no as "LotNo", expiry_date::timestamp as "ExpiryDate"
            from assembly_orders where id = @id and company_id = @companyId {(forUpdate ? "for update" : "")}
            """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy lệnh lắp ráp / tháo dỡ.", 404);

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Số lô / hạn dùng của hàng chính — chỉ lệnh lắp ráp (hàng nhập vào); tháo dỡ thì hàng chính là hàng xuất (chọn lô).</summary>
    private static (string? No, DateTime? Expiry) ProductLot(AssemblyInput i, string kind)
    {
        if (kind != "assemble")
        {
            if (!string.IsNullOrWhiteSpace(i.LotNo) || i.ExpiryDate is not null) throw new ErpException("Lệnh tháo dỡ: hàng đem tháo chọn lô xuất, không ghi số lô mới.");
            return (null, null);
        }
        return (LotNumbers.Clean(i.LotNo, "Hàng lắp ráp"), i.ExpiryDate?.Date);
    }

    /// <summary>Serial của hàng chính: chuẩn hoá, hàng phải theo dõi serial, không nhiều hơn số lượng lệnh; null = không ghi.</summary>
    private static async Task<string[]?> ProductSerialsAsync(NpgsqlConnection conn, NpgsqlTransaction tx, AssemblyInput i)
    {
        var list = SerialRules.Normalize("Hàng chính", i.Serials);
        if (list.Count == 0) return null;
        var item = await conn.QuerySingleAsync<(string Code, bool Track)>("select code, track_serial from items where id = @id", new { id = i.ProductId }, tx);
        if (!item.Track) throw new ErpException($"Hàng {item.Code} không theo dõi serial.");
        if (list.Count > i.Quantity) throw new ErpException($"Hàng chính: {list.Count} serial nhiều hơn số lượng {i.Quantity:0.###}.");
        return list.ToArray();
    }
}
