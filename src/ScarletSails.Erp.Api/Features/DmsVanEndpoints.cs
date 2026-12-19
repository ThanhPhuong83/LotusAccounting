using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record DmsVanInput(string? Code, string? Name, string? PlateNo, int? WarehouseId, int? HomeWarehouseId, int? UserId, int? EinvoiceSeriesId, string? Note, bool IsActive);
public sealed record DmsVanQtyLine(int ItemId, decimal Quantity);
public sealed record DmsVanLoadInput(DateTime? Date, List<DmsVanQtyLine>? Lines, string? Note);
public sealed record DmsVanSaleInput(Guid ClientId, List<DmsLineInput>? Lines, string? Note);
public sealed record DmsVanSettleInput(decimal Cash, List<DmsVanQtyLine>? Lines, string? Note);
public sealed record DmsVanConfirmInput(List<DmsVanQtyLine>? Returns, string? Note);

/// <summary>
/// Bán trên xe (313): xe là một kho giao cho nhân viên; xuất lên xe bằng phiếu chuyển kho từ kho nguồn; bán tại điểm = đơn bán + hoá đơn bán ghi sổ từ đơn, xuất kho xe
/// (lô tự chọn: hạn dùng sớm trước, nhập trước); phát hành hoá đơn điện tử theo ký hiệu của xe (nếu khai); cuối ngày nhân viên đếm hàng, tiền → văn phòng xác nhận:
/// chuyển hàng về kho nguồn, chênh lệch thành biên bản kiểm kê kho xe.
/// </summary>
public static class DmsVanEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/dms").RequireAuthorization().CompanyScope();

        g.MapGet("/vans", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select x.id, x.code, x.name, x.plate_no, x.warehouse_id, w.code as warehouse_code, w.name as warehouse_name, x.home_warehouse_id, h.code as home_code,
                       h.name as home_name, x.user_id, coalesce(nullif(u.full_name, ''), u.username) as user_name, x.einvoice_series_id, s.serial as einvoice_serial,
                       x.note, x.is_active,
                       (select coalesce(sum(e.qty_in - e.qty_out), 0) from stock_entries e where e.company_id = x.company_id and e.warehouse_id = x.warehouse_id) as stock_qty,
                       exists(select 1 from dms_visits v where v.van_id = x.id) or exists(select 1 from dms_van_settlements t where t.van_id = x.id) as used
                from dms_vans x join warehouses w on w.id = x.warehouse_id join warehouses h on h.id = x.home_warehouse_id left join users u on u.id = x.user_id
                left join einvoice_series s on s.id = x.einvoice_series_id
                where x.company_id = @c order by x.code
                """, new { c = ctx.CompanyId() }));
        }).RequirePerm(Perm.DmsView);

        g.MapPost("/vans", async (HttpContext ctx, Db db, DmsVanInput i) => Results.Ok(new { id = await SaveVanAsync(ctx, db, null, i) })).RequirePerm(Perm.DmsManage);
        g.MapPut("/vans/{id:int}", async (HttpContext ctx, Db db, int id, DmsVanInput i) => Results.Ok(new { id = await SaveVanAsync(ctx, db, id, i) })).RequirePerm(Perm.DmsManage);

        g.MapDelete("/vans/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var code = await conn.ExecuteScalarAsync<string?>("select code from dms_vans where id = @id and company_id = @companyId for update", new { id, companyId }, tx)
                       ?? throw new ErpException("Không tìm thấy xe.", 404);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_visits where van_id = @id) or exists(select 1 from dms_van_settlements where van_id = @id)", new { id }, tx))
                throw new ErpException("Xe đã có bán hàng / quyết toán — không xoá được (bỏ tích Đang dùng).");
            await conn.ExecuteAsync("delete from dms_vans where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "dms_vans", id, code);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.DmsManage);

        // Hàng đang trên xe (tồn sổ sách kho xe đến ngày).
        g.MapGet("/vans/{id:int}/stock", async (HttpContext ctx, Db db, int id, DateTime? date) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var van = await VanAsync(conn, tx, companyId, id, false);
            return Results.Ok(await StockLinesAsync(conn, tx, companyId, van.WarehouseId, (date ?? WmsStore.Today()).Date));
        }).RequirePerm(Perm.DmsView);

        // Chứng từ của xe: lên xe, trả về kho (phiếu chuyển kho), bán (hoá đơn bán) trong khoảng ngày.
        g.MapGet("/vans/{id:int}/moves", async (HttpContext ctx, Db db, int id, DateTime from, DateTime to) =>
        {
            var companyId = ctx.CompanyId();
            if ((to - from).TotalDays > 93) throw new ErpException("Xem tối đa 3 tháng.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var van = await VanAsync(conn, tx, companyId, id, false);
            return Results.Ok(await conn.QueryAsync("""
                select v.id, v.voucher_type, v.voucher_no, v.voucher_date, v.status, v.total_amount, p.name as partner_name,
                       case when v.voucher_type = 'CK' and exists(select 1 from trade_lines t where t.voucher_id = v.id and t.to_warehouse_id = @wh) then 'load'
                            when v.voucher_type = 'CK' then 'return' when v.voucher_type = 'HD' then 'sale' else 'other' end as kind,
                       (select sum(t.quantity) from trade_lines t where t.voucher_id = v.id) as quantity,
                       e.status as einvoice_status, e.invoice_no as einvoice_no, dv.einvoice_error
                from vouchers v left join partners p on p.id = v.partner_id
                left join lateral (select x.status, x.invoice_no from einvoices x where x.voucher_id = v.id order by x.id desc limit 1) e on true
                left join dms_visits dv on dv.invoice_id = v.id
                where v.company_id = @companyId and v.voucher_date between @from::date and @to::date
                  and exists(select 1 from trade_lines t where t.voucher_id = v.id and (t.warehouse_id = @wh or t.to_warehouse_id = @wh))
                order by v.voucher_date desc, v.id desc
                """, new { companyId, wh = van.WarehouseId, from = from.Date, to = to.Date }, tx));
        }).RequirePerm(Perm.DmsView);

        // Xuất hàng lên xe: phiếu chuyển kho kho nguồn → kho xe, ghi sổ (lô tự chọn ở kho nguồn).
        g.MapPost("/vans/{id:int}/load", async (HttpContext ctx, Db db, TradeService trade, int id, DmsVanLoadInput i) =>
        {
            if (!ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Cần quyền ghi sổ chứng từ để xuất hàng lên xe.", 403);
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var date = (i.Date ?? WmsStore.Today()).Date;
            var lines = QtyLines(i.Lines, "Số lượng xuất lên xe");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var van = await VanAsync(conn, tx, companyId, id, true);
            if (!van.IsActive) throw new ErpException("Xe đã ngừng dùng.", 409);
            await EnsureNoBinWarehouseAsync(conn, tx, van.HomeWarehouseId, "Kho nguồn");
            var note = DmsStore.Clean(i.Note, 300, "Ghi chú");
            var vid = await TransferAsync(conn, tx, trade, companyId, userId, date, van.HomeWarehouseId, van.WarehouseId, lines,
                $"Xuất hàng lên xe {van.Code}{(van.PlateNo is null ? "" : " (" + van.PlateNo + ")")}{(note is null ? "" : " — " + note)}", sell: true);
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "dms-van-load", "dms_vans", id, $"{van.Code}: {no}");
            await tx.CommitAsync();
            return Results.Ok(new { voucher_id = vid, voucher_no = no });
        }).RequirePerm(Perm.DmsView);

        // ---------------- quyết toán xe
        g.MapGet("/van-settlements", async (HttpContext ctx, Db db, DateTime from, DateTime to, int? vanId, string? status) =>
        {
            if ((to - from).TotalDays > 93) throw new ErpException("Xem tối đa 3 tháng.");
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync($"""
                select s.id, s.van_id, x.code as van_code, x.name as van_name, s.settle_date, s.user_id, coalesce(nullif(u.full_name, ''), u.username) as user_name, s.status,
                       s.cash_counted, s.note, s.submitted_at, s.done_at, coalesce(nullif(d.full_name, ''), d.username) as done_by_name,
                       s.return_voucher_id, rv.voucher_no as return_voucher_no, s.stocktake_id, st.stocktake_no, st.status as stocktake_status,
                       {SalesSql} as sales, {CashSql} as collected,
                       (select count(*) from dms_van_settlement_lines l where l.settlement_id = s.id and l.counted_qty <> l.system_qty)::int as diff_lines
                from dms_van_settlements s join dms_vans x on x.id = s.van_id left join users u on u.id = s.user_id left join users d on d.id = s.done_by
                left join vouchers rv on rv.id = s.return_voucher_id left join stocktakes st on st.id = s.stocktake_id
                where s.company_id = @c and s.settle_date between @from::date and @to::date and (@vanId::int is null or s.van_id = @vanId)
                  and (@status::text is null or s.status = @status)
                order by s.settle_date desc, x.code
                """, new { c = ctx.CompanyId(), from = from.Date, to = to.Date, vanId, status = string.IsNullOrWhiteSpace(status) ? null : status }));
        }).RequirePerm(Perm.DmsView);

        g.MapGet("/van-settlements/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var s = await SettlementAsync(conn, tx, companyId, id, false);
            var van = await VanAsync(conn, tx, companyId, s.VanId, false);
            var now = (await StockLinesAsync(conn, tx, companyId, van.WarehouseId, s.SettleDate)).ToDictionary(x => x.ItemId, x => x.Quantity);
            var lines = (await conn.QueryAsync<(int ItemId, string Code, string Name, string Unit, decimal SystemQty, decimal CountedQty, decimal ReturnQty)>("""
                select l.item_id, i.code, i.name, i.unit, l.system_qty, l.counted_qty, l.return_qty
                from dms_van_settlement_lines l join items i on i.id = l.item_id where l.settlement_id = @id order by i.code
                """, new { id }, tx)).ToList();
            return Results.Ok(new
            {
                lines = lines.Select(l => new
                {
                    item_id = l.ItemId, code = l.Code, name = l.Name, unit = l.Unit, system_qty = l.SystemQty, counted_qty = l.CountedQty, return_qty = l.ReturnQty,
                    // Đã xác nhận: tồn hiện tại đã trừ phần trả về kho — hiện tồn lúc nộp.
                    current_qty = s.Status == "done" ? l.SystemQty : now.GetValueOrDefault(l.ItemId),
                }),
                sales = await conn.QueryAsync("""
                    select v.id, v.voucher_no, p.name as partner_name, v.total_amount, e.status as einvoice_status, e.invoice_no as einvoice_no, dv.einvoice_error
                    from dms_visits dv join vouchers v on v.id = dv.invoice_id join partners p on p.id = v.partner_id
                    left join lateral (select x.status, x.invoice_no from einvoices x where x.voucher_id = v.id order by x.id desc limit 1) e on true
                    where dv.van_id = @VanId and dv.visit_date = @SettleDate::date order by v.id
                    """, new { s.VanId, s.SettleDate }, tx),
                collections = await conn.QueryAsync("""
                    select c.id, p.name as partner_name, c.amount, x.voucher_no, x.status
                    from dms_collections c join dms_visits v on v.id = c.visit_id join partners p on p.id = c.partner_id left join vouchers x on x.id = c.voucher_id
                    where c.user_id = @UserId and v.visit_date = @SettleDate::date and c.company_id = @companyId order by c.id
                    """, new { s.UserId, s.SettleDate, companyId }, tx),
            });
        }).RequirePerm(Perm.DmsView);

        // Xác nhận quyết toán: chuyển hàng về kho nguồn (số trả về từng mặt hàng), chênh lệch đếm / sổ sách → biên bản kiểm kê kho xe (nháp).
        g.MapPost("/van-settlements/{id:int}/confirm", async (HttpContext ctx, Db db, TradeService trade, int id, DmsVanConfirmInput i) =>
        {
            if (!ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Cần quyền ghi sổ chứng từ để xác nhận quyết toán xe.", 403);
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var s = await SettlementAsync(conn, tx, companyId, id, true);
            if (s.Status == "done") throw new ErpException("Quyết toán đã xác nhận.", 409);
            var van = await VanAsync(conn, tx, companyId, s.VanId, true);
            var counted = (await conn.QueryAsync<(int ItemId, decimal Counted, string Code)>("""
                select l.item_id, l.counted_qty, i.code from dms_van_settlement_lines l join items i on i.id = l.item_id where l.settlement_id = @id
                """, new { id }, tx)).ToDictionary(x => x.ItemId);
            var system = (await StockLinesAsync(conn, tx, companyId, van.WarehouseId, s.SettleDate)).ToDictionary(x => x.ItemId, x => x.Quantity);
            var returns = (i.Returns ?? []).Where(r => r.Quantity != 0).ToList();
            if (returns.GroupBy(r => r.ItemId).Any(x => x.Count() > 1)) throw new ErpException("Mặt hàng trả về lặp lại.");
            foreach (var r in returns)
            {
                if (!counted.TryGetValue(r.ItemId, out var c)) throw new ErpException("Mặt hàng trả về không có trong bảng đếm của nhân viên.");
                if (DmsRules.VanReturnProblem(c.Code, system.GetValueOrDefault(r.ItemId), c.Counted, r.Quantity) is { } p) throw new ErpException(p);
            }
            long? back = null;
            if (returns.Count > 0)
            {
                await EnsureNoBinWarehouseAsync(conn, tx, van.HomeWarehouseId, "Kho nguồn");
                back = await TransferAsync(conn, tx, trade, companyId, userId, s.SettleDate, van.WarehouseId, van.HomeWarehouseId, returns,
                    $"Trả hàng từ xe {van.Code} về kho — quyết toán ngày {s.SettleDate:dd/MM/yyyy}", sell: false);
            }
            foreach (var c in counted.Values)
                await conn.ExecuteAsync("update dms_van_settlement_lines set system_qty = @sq, return_qty = @rq where settlement_id = @id and item_id = @ItemId",
                    new { id, c.ItemId, sq = system.GetValueOrDefault(c.ItemId), rq = returns.FirstOrDefault(r => r.ItemId == c.ItemId)?.Quantity ?? 0 }, tx);
            // Chênh lệch: biên bản kiểm kê kho xe tại ngày quyết toán (tồn sổ sách đã trừ phần trả về; thực tế = đếm − trả về) — xử lý thừa / thiếu ở màn Kiểm kê.
            int? stocktake = null;
            var diff = counted.Values.Where(c => c.Counted != system.GetValueOrDefault(c.ItemId)).Select(c => c.ItemId)
                .Concat(system.Where(x => x.Value != 0 && !counted.ContainsKey(x.Key)).Select(x => x.Key)).ToList();
            if (diff.Count > 0)
            {
                var (sid, sno) = await StockEndpoints.CreateHeaderAsync(conn, tx, companyId, userId, van.WarehouseId, s.SettleDate,
                    $"Chênh lệch quyết toán xe {van.Code} ngày {s.SettleDate:dd/MM/yyyy}", await DmsStore.UserNameAsync(conn, tx, s.UserId ?? userId), false, false, false);
                var sys = (await StockEndpoints.SystemLinesAsync(conn, tx, companyId, van.WarehouseId, s.SettleDate, false, null, null)).ToDictionary(x => x.ItemId);
                foreach (var item in diff)
                {
                    var ret = returns.FirstOrDefault(r => r.ItemId == item)?.Quantity ?? 0;
                    var actual = (counted.TryGetValue(item, out var c) ? c.Counted : 0) - ret;
                    sys.TryGetValue(item, out var sl);
                    await conn.ExecuteAsync("""
                        insert into stocktake_lines(stocktake_id, item_id, system_qty, system_value, actual_qty, note) values (@sid, @item, @q, @v, @actual, @note)
                        """, new { sid, item, q = sl?.Qty ?? 0, v = sl?.Value ?? 0, actual, note = "Nhân viên đếm khi quyết toán xe" }, tx);
                }
                stocktake = sid;
            }
            await conn.ExecuteAsync("""
                update dms_van_settlements set status = 'done', return_voucher_id = @back, stocktake_id = @stocktake, done_by = @userId, done_at = now(),
                    note = coalesce(@note, note) where id = @id
                """, new { id, back, stocktake, userId, note = DmsStore.Clean(i.Note, 500, "Ghi chú") }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "dms-van-settle", "dms_van_settlements", id, $"{van.Code} {s.SettleDate:dd/MM/yyyy}");
            await tx.CommitAsync();
            return Results.Ok(new { return_voucher_id = back, stocktake_id = stocktake });
        }).RequirePerm(Perm.DmsView);

        // Huỷ xác nhận: xoá phiếu trả về kho, biên bản kiểm kê (chưa xử lý) → quyết toán về trạng thái đã nộp.
        g.MapPost("/van-settlements/{id:int}/undo", async (HttpContext ctx, Db db, int id) =>
        {
            if (!ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Cần quyền ghi sổ chứng từ.", 403);
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var s = await SettlementAsync(conn, tx, companyId, id, true);
            if (s.Status != "done") throw new ErpException("Quyết toán chưa xác nhận.", 409);
            if (s.StocktakeId is int st)
            {
                var k = await conn.QuerySingleAsync<(string No, string Status)>("select stocktake_no, status from stocktakes where id = @st for update", new { st }, tx);
                if (k.Status != "draft") throw new ErpException($"Biên bản kiểm kê {k.No} đã xử lý chênh lệch — Huỷ xử lý ở màn Kiểm kê kho trước.", 409);
                await conn.ExecuteAsync("delete from stocktakes where id = @st", new { st }, tx);
            }
            if (s.ReturnVoucherId is long vid)
            {
                var date = await conn.ExecuteScalarAsync<DateTime>("select posting_date::timestamp from vouchers where id = @vid", new { vid }, tx);
                await VoucherService.EnsurePeriodOpen(conn, tx, companyId, date);
                await EInvoiceService.EnsureVoucherEditable(conn, tx, vid, forDelete: true);
                await conn.ExecuteAsync("update dms_van_settlements set return_voucher_id = null where id = @id", new { id }, tx);
                await TradeService.DeleteInTxAsync(conn, tx, companyId, vid);
            }
            await conn.ExecuteAsync("update dms_van_settlements set status = 'submitted', return_voucher_id = null, stocktake_id = null, done_by = null, done_at = null where id = @id",
                new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "dms-van-unsettle", "dms_van_settlements", id);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.DmsView);

        // ---------------- điện thoại
        var f = api.MapGroup("/dms/field").RequireAuthorization().CompanyScope();

        // Xe của nhân viên: hàng trên xe, bán hôm nay, quyết toán hôm nay.
        f.MapGet("/van", async (HttpContext ctx, Db db) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var id = await conn.ExecuteScalarAsync<int?>("select id from dms_vans where company_id = @companyId and user_id = @userId and is_active", new { companyId, userId }, tx);
            if (id is not int vid) return Results.Ok(new { van = (object?)null });
            var van = await VanAsync(conn, tx, companyId, vid, false);
            var today = WmsStore.Today();
            var settle = await conn.QuerySingleOrDefaultAsync("select id, status, cash_counted, note from dms_van_settlements where van_id = @vid and settle_date = @today::date",
                new { vid, today }, tx);
            return Results.Ok(new
            {
                van = new { id = vid, code = van.Code, name = van.Name, plate_no = van.PlateNo, einvoice = van.EinvoiceSeriesId is not null },
                stock = await StockLinesAsync(conn, tx, companyId, van.WarehouseId, today),
                sales = await conn.ExecuteScalarAsync<decimal>("""
                    select coalesce(sum(x.total_amount), 0) from dms_visits v join vouchers x on x.id = v.invoice_id where v.van_id = @vid and v.visit_date = @today::date
                    """, new { vid, today }, tx),
                collected = await conn.ExecuteScalarAsync<decimal>("""
                    select coalesce(sum(c.amount), 0) from dms_collections c join dms_visits v on v.id = c.visit_id where c.user_id = @userId and v.visit_date = @today::date
                    """, new { userId, today }, tx),
                settlement = settle,
                counted = settle is null ? [] : await conn.QueryAsync("select item_id, counted_qty from dms_van_settlement_lines where settlement_id = @id", new { id = (int)settle.id }, tx),
            });
        }).RequirePerm(Perm.DmsField);

        // Bán trên xe tại điểm bán: đơn bán (giá / khuyến mại như đặt hàng) + hoá đơn bán từ đơn, ghi sổ, xuất kho xe. Không bán chịu vượt hạn mức, không qua quy trình duyệt.
        f.MapPost("/visits/{cid:guid}/sale", async (HttpContext ctx, Db db, TradeService trade, EInvoiceService einv, Guid cid, DmsVanSaleInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            long invoiceId;
            int? seriesId;
            await using (var conn = await db.OpenAsync())
            {
                await using var tx = await conn.BeginTransactionAsync();
                var v = await DmsStore.MyVisitAsync(conn, tx, companyId, userId, cid);
                if (v.OrderId is int existing)
                {
                    if (v.OrderClientId == i.ClientId) return Results.Ok(await SaleResultAsync(conn, tx, v.Id));
                    throw new ErpException("Lần ghé này đã có đơn / hoá đơn — ghé lần khác để bán tiếp.", 409);
                }
                if (v.NppOrderId is not null) throw new ErpException("Lần ghé này đã có đơn gửi nhà phân phối — ghé lần khác để bán tiếp.", 409);
                if (v.CheckoutAt is not null) throw new ErpException("Lần ghé đã kết thúc — vào điểm lại để bán.", 409);
                if (await DmsStore.DistributorForAsync(conn, tx, v.PartnerId) is { } npp)
                    throw new ErpException($"Điểm bán thuộc nhà phân phối {npp.Name} — đặt hàng để nhà phân phối giao, không bán trên xe của đơn vị.", 409);
                var vanId = await conn.ExecuteScalarAsync<int?>("select id from dms_vans where company_id = @companyId and user_id = @userId and is_active for update",
                    new { companyId, userId }, tx) ?? throw new ErpException("Bạn không giữ xe bán hàng nào — đặt hàng thay cho bán trên xe.", 403);
                var van = await VanAsync(conn, tx, companyId, vanId, false);
                var s = await DmsStore.SettingsAsync(conn, tx, companyId);
                if (await conn.ExecuteScalarAsync<string?>("select status from dms_van_settlements where van_id = @vanId and settle_date = @d::date", new { vanId, d = v.VisitDate }, tx) == "done")
                    throw new ErpException("Xe đã quyết toán ngày hôm nay — văn phòng huỷ xác nhận quyết toán mới bán tiếp được.", 409);
                var routes = await DmsStore.MyRoutesForAsync(conn, tx, companyId, userId, v.PartnerId, v.VisitDate);
                var route = (routes.FirstOrDefault(r => r.RouteId == v.RouteId) ?? routes.FirstOrDefault()) is { } rt ? rt with { WarehouseId = van.WarehouseId }
                    : new DmsStore.RouteHit(0, null, van.WarehouseId, null, false);
                var input = i.Lines ?? [];
                if (input.Count == 0) throw new ErpException("Chưa có mặt hàng.");
                var ids = input.Select(l => l.ItemId).Distinct().ToArray();
                if (await conn.ExecuteScalarAsync<string?>("select string_agg(code, ', ') from items where company_id = @companyId and id = any(@ids) and track_serial", new { companyId, ids }, tx) is { } ser)
                    throw new ErpException($"{ser} theo dõi số serial — chưa bán trên xe được, đặt hàng để văn phòng giao.");
                var o = await DmsStore.CreateOrderAsync(conn, tx, companyId, userId, await DmsStore.UserNameAsync(conn, tx, userId), v, route, s, input, v.VisitDate,
                    DmsStore.Clean($"Bán trên xe {van.Code}" + (string.IsNullOrWhiteSpace(i.Note) ? "" : ": " + i.Note.Trim()), 300, "Ghi chú"));
                if (o.Hold is not null || o.Status != "open")
                    throw new ErpException($"Không bán trên xe được: {o.Hold ?? "đơn chưa duyệt"} Đặt hàng để văn phòng xử lý.", 409);
                invoiceId = await InvoiceFromOrderAsync(conn, tx, trade, companyId, userId, o.OrderId, v.PartnerId, v.VisitDate, van, route.SalespersonId);
                var doc = await ApprovalEndpoints.LoadDocAsync(conn, tx, companyId, invoiceId, null);
                if (await ApprovalEndpoints.RuleForAsync(conn, tx, companyId, doc) is int)
                    throw new ErpException("Hoá đơn bán thuộc quy trình phê duyệt — không bán trên xe được. Đặt hàng để văn phòng xử lý.", 409);
                await conn.ExecuteAsync("""
                    update dms_visits set order_id = @OrderId, order_client_id = @c, order_hold = null, invoice_id = @invoiceId, van_id = @vanId, result = 'order', reason_id = null
                    where id = @Id
                    """, new { o.OrderId, c = i.ClientId, invoiceId, vanId, v.Id }, tx);
                await Audit.WriteAsync(conn, tx, companyId, userId, "dms-van-sale", "voucher", invoiceId, $"Bán trên xe {van.Code} tại {v.PartnerName}");
                await tx.CommitAsync();
                seriesId = van.EinvoiceSeriesId;
            }
            // Phát hành hoá đơn điện tử theo ký hiệu của xe; lỗi thì ghi lại để văn phòng phát hành ở màn hoá đơn điện tử (hoá đơn bán vẫn giữ).
            if (seriesId is int sid)
            {
                string? err = null;
                try
                {
                    var eid = await einv.PrepareAsync(companyId, userId, invoiceId, sid);
                    await einv.IssueAsync(companyId, userId, eid, null, ctx.RequestAborted, sid);
                }
                catch (Exception ex) when (ex is ErpException or HttpRequestException or TaskCanceledException or InvalidOperationException)
                {
                    err = ex.Message.Length > 480 ? ex.Message[..480] : ex.Message;
                }
                await using var c2 = await db.OpenAsync();
                await c2.ExecuteAsync("update dms_visits set einvoice_error = @err where invoice_id = @invoiceId", new { err, invoiceId });
            }
            await using var c3 = await db.OpenAsync();
            await using var t3 = await c3.BeginTransactionAsync();
            var id = await c3.ExecuteScalarAsync<long>("select id from dms_visits where invoice_id = @invoiceId", new { invoiceId }, t3);
            return Results.Ok(await SaleResultAsync(c3, t3, id));
        }).RequirePerm(Perm.DmsField);

        // Nhân viên nộp quyết toán cuối ngày: số đếm từng mặt hàng còn trên xe, tiền mặt đang giữ. Nộp lại được tới khi văn phòng xác nhận.
        f.MapPost("/van/settle", async (HttpContext ctx, Db db, DmsVanSettleInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            if (i.Cash < 0 || decimal.Round(i.Cash, 0) != i.Cash) throw new ErpException("Tiền mặt đang giữ không âm, không có số lẻ.");
            var lines = i.Lines ?? [];
            if (lines.Count > 1000) throw new ErpException("Tối đa 1.000 mặt hàng.");
            if (lines.Any(l => l.Quantity < 0 || decimal.Round(l.Quantity, 3) != l.Quantity)) throw new ErpException("Số đếm không âm, tối đa 3 số lẻ.");
            if (lines.GroupBy(l => l.ItemId).Any(x => x.Count() > 1)) throw new ErpException("Mặt hàng lặp lại.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var vanId = await conn.ExecuteScalarAsync<int?>("select id from dms_vans where company_id = @companyId and user_id = @userId and is_active for update", new { companyId, userId }, tx)
                        ?? throw new ErpException("Bạn không giữ xe bán hàng nào.", 403);
            var van = await VanAsync(conn, tx, companyId, vanId, false);
            var today = WmsStore.Today();
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_visits where company_id = @companyId and user_id = @userId and checkout_at is null)", new { companyId, userId }, tx))
                throw new ErpException("Bạn đang ở điểm bán — ra điểm trước khi quyết toán xe.", 409);
            var prev = await conn.QuerySingleOrDefaultAsync<(int Id, string Status)?>("select id, status from dms_van_settlements where van_id = @vanId and settle_date = @today::date for update",
                new { vanId, today }, tx);
            if (prev?.Status == "done") throw new ErpException("Văn phòng đã xác nhận quyết toán hôm nay.", 409);
            var system = (await StockLinesAsync(conn, tx, companyId, van.WarehouseId, today)).ToDictionary(x => x.ItemId, x => x.Quantity);
            var ids = lines.Select(l => l.ItemId).ToArray();
            if (await conn.ExecuteScalarAsync<int>("select count(*)::int from items where company_id = @companyId and id = any(@ids) and item_type <> 'service'", new { companyId, ids }, tx) != ids.Length)
                throw new ErpException("Mặt hàng không thuộc đơn vị hoặc là dịch vụ.");
            if (system.Where(x => x.Value != 0).Select(x => x.Key).Except(ids).Any())
                throw new ErpException("Đếm đủ mọi mặt hàng đang có trên xe (hết hàng thì ghi 0).");
            var note = DmsStore.Clean(i.Note, 500, "Ghi chú");
            var sid = prev?.Id ?? await conn.ExecuteScalarAsync<int>("""
                insert into dms_van_settlements(company_id, van_id, settle_date, user_id, cash_counted, note) values (@companyId, @vanId, @today::date, @userId, @Cash, @note) returning id
                """, new { companyId, vanId, today, userId, i.Cash, note }, tx);
            if (prev is not null)
                await conn.ExecuteAsync("update dms_van_settlements set cash_counted = @Cash, note = @note, user_id = @userId, submitted_at = now() where id = @sid", new { sid, i.Cash, note, userId }, tx);
            await conn.ExecuteAsync("delete from dms_van_settlement_lines where settlement_id = @sid", new { sid }, tx);
            foreach (var l in lines)
                await conn.ExecuteAsync("insert into dms_van_settlement_lines(settlement_id, item_id, system_qty, counted_qty) values (@sid, @ItemId, @sq, @Quantity)",
                    new { sid, l.ItemId, sq = system.GetValueOrDefault(l.ItemId), l.Quantity }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { id = sid, diff = lines.Count(l => l.Quantity != system.GetValueOrDefault(l.ItemId)) });
        }).RequirePerm(Perm.DmsField);
    }

    // ---------------------------------------------------------------- dùng chung

    private const string SalesSql = """
        (select coalesce(sum(x.total_amount), 0) from dms_visits v join vouchers x on x.id = v.invoice_id where v.van_id = s.van_id and v.visit_date = s.settle_date)
        """;
    private const string CashSql = """
        (select coalesce(sum(c.amount), 0) from dms_collections c join dms_visits v on v.id = c.visit_id where c.user_id = s.user_id and v.visit_date = s.settle_date)
        """;

    private sealed class Van
    {
        public int Id { get; set; }
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public string? PlateNo { get; set; }
        public int WarehouseId { get; set; }
        public int HomeWarehouseId { get; set; }
        public int? UserId { get; set; }
        public int? EinvoiceSeriesId { get; set; }
        public bool IsActive { get; set; }
    }

    private static async Task<Van> VanAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int id, bool forUpdate)
        => await conn.QuerySingleOrDefaultAsync<Van>($"""
               select id as "Id", code as "Code", name as "Name", plate_no as "PlateNo", warehouse_id as "WarehouseId", home_warehouse_id as "HomeWarehouseId",
                      user_id as "UserId", einvoice_series_id as "EinvoiceSeriesId", is_active as "IsActive"
               from dms_vans where id = @id and company_id = @companyId {(forUpdate ? "for update" : "")}
               """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy xe.", 404);

    private sealed record Settle(int Id, int VanId, DateTime SettleDate, int? UserId, string Status, long? ReturnVoucherId, int? StocktakeId);

    private static async Task<Settle> SettlementAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int id, bool forUpdate)
        => await conn.QuerySingleOrDefaultAsync<Settle>($"""
               select id, van_id, settle_date::timestamp, user_id, status, return_voucher_id, stocktake_id
               from dms_van_settlements where id = @id and company_id = @companyId {(forUpdate ? "for update" : "")}
               """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy quyết toán xe.", 404);

    public sealed record StockLine(int ItemId, string Code, string Name, string Unit, decimal Quantity);

    /// <summary>Tồn sổ sách của kho xe đến ngày (khác 0).</summary>
    private static async Task<List<StockLine>> StockLinesAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int warehouseId, DateTime date)
    {
        var sys = await StockEndpoints.SystemLinesAsync(conn, tx, companyId, warehouseId, date, false, null, null);
        var ids = sys.Where(x => x.Qty != 0).Select(x => x.ItemId).ToArray();
        var items = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit)>("select id, code, name, unit from items where id = any(@ids)", new { ids }, tx)).ToDictionary(x => x.Id);
        return sys.Where(x => x.Qty != 0).Select(x => new StockLine(x.ItemId, items[x.ItemId].Code, items[x.ItemId].Name, items[x.ItemId].Unit, x.Qty))
            .OrderBy(x => x.Code, StringComparer.Ordinal).ToList();
    }

    private static List<DmsVanQtyLine> QtyLines(List<DmsVanQtyLine>? lines, string label)
    {
        var l = (lines ?? []).Where(x => x.Quantity != 0).ToList();
        if (l.Count == 0) throw new ErpException("Chưa có mặt hàng.");
        if (l.Count > 500) throw new ErpException("Tối đa 500 mặt hàng.");
        if (l.Any(x => x.Quantity < 0 || decimal.Round(x.Quantity, 3) != x.Quantity)) throw new ErpException($"{label} phải lớn hơn 0, tối đa 3 số lẻ.");
        if (l.GroupBy(x => x.ItemId).Any(x => x.Count() > 1)) throw new ErpException("Mặt hàng lặp lại.");
        return l;
    }

    private static async Task EnsureNoBinWarehouseAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int warehouseId, string label)
    {
        var w = await conn.QuerySingleAsync<(string Code, bool Wms, bool RequireBin)>("select code, wms, require_bin from warehouses where id = @warehouseId", new { warehouseId }, tx);
        if (w.Wms || w.RequireBin)
            throw new ErpException($"{label} {w.Code} quản lý theo vị trí / theo việc — chuyển hàng bằng lệnh điều chuyển (màn Soạn hàng, giao hàng) hoặc phiếu chuyển kho có vị trí.", 409);
    }

    /// <summary>
    /// Phiếu chuyển kho ghi sổ; hàng theo lô / giá đích danh tự chọn lô ở kho xuất (hạn dùng sớm trước, nhập trước). <paramref name="sell"/>: lên xe chỉ lấy lô còn bán được
    /// (bỏ lô hết hạn, đang thu hồi, chờ kiểm tra chất lượng); trả về kho lấy mọi lô.
    /// </summary>
    private static async Task<long> TransferAsync(NpgsqlConnection conn, NpgsqlTransaction tx, TradeService trade, int companyId, int userId, DateTime date, int from, int to,
        List<DmsVanQtyLine> lines, string desc, bool sell)
    {
        var items = await TradeService.LoadItems(conn, tx, companyId, lines.Select(l => l.ItemId));
        if (await conn.ExecuteScalarAsync<string?>("select string_agg(code, ', ') from items where id = any(@ids) and track_serial", new { ids = lines.Select(l => l.ItemId).ToArray() }, tx) is { } ser)
            throw new ErpException($"{ser} theo dõi số serial — chuyển bằng phiếu chuyển kho ở màn chứng từ (ghi số serial).");
        var result = new List<TradeLineInput>();
        var used = new Dictionary<(long?, int?), decimal>();
        foreach (var l in lines)
        {
            var it = items[l.ItemId];
            if (!it.IsStock) throw new ErpException($"{it.Code} là dịch vụ, không chuyển kho.");
            var line = new TradeLineInput(l.ItemId, from, to, null, l.Quantity, null, null, null, null, null, null, null);
            result.AddRange(await LotSplitAsync(conn, tx, companyId, it, line, date, from, sell, used));
        }
        return await trade.SaveInTxAsync(conn, tx, companyId, userId, new TradeInput("CK", null, date, date, null, null, null, null, desc.Length > 500 ? desc[..500] : desc,
            null, null, null, null, null, null, 0, true, result));
    }

    /// <summary>Chia dòng theo lô còn dùng được ở kho (bán: bỏ lô hết hạn, đang thu hồi); chiết khấu tiền chia theo số lượng, dòng cuối nhận phần làm tròn.</summary>
    private static async Task<List<TradeLineInput>> LotSplitAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, ItemInfo it, TradeLineInput line, DateTime date,
        int warehouseId, bool sell, Dictionary<(long?, int?), decimal>? used = null)
    {
        if (!it.NeedsLot) return [line];
        used ??= [];
        var lots = sell ? await LotStore.SellableAsync(conn, tx, companyId, it.Id, date, warehouseId)
            : await LotStore.UsableAsync(conn, tx, companyId, it.Id, date, warehouseId, skipExpired: false, skipRecalled: false);
        var (parts, shortage) = Assembly.AllocateLots(line.Quantity,
            lots.Select(x => (x.Lot, x.Available - used.GetValueOrDefault((x.Lot.SourceLineId, x.Lot.SourceOpeningId)))));
        if (shortage > 0)
            throw new ErpException($"{it.Code}: các lô {(sell ? "còn bán được" : "còn")} ở kho không đủ {line.Quantity:0.###} (thiếu {shortage:0.###}" +
                                   (sell ? "; không tính lô hết hạn, đang thu hồi, chờ kiểm tra chất lượng)." : ")."), 409);
        var result = new List<TradeLineInput>();
        var left = line.DiscountAmount ?? 0;
        for (var k = 0; k < parts.Count; k++)
        {
            var (lot, q) = parts[k];
            var disc = line.DiscountAmount is null ? (decimal?)null : k == parts.Count - 1 ? left : decimal.Round(line.DiscountAmount.Value * q / line.Quantity, 0);
            left -= disc ?? 0;
            used[(lot.SourceLineId, lot.SourceOpeningId)] = used.GetValueOrDefault((lot.SourceLineId, lot.SourceOpeningId)) + q;
            result.Add(line with { Quantity = q, DiscountAmount = disc, SourceLineId = lot.SourceLineId, SourceOpeningId = lot.SourceOpeningId });
        }
        return result;
    }

    /// <summary>Hoá đơn bán ghi sổ lập từ đơn vừa đặt: mọi dòng (kể cả hàng tặng giá 0) xuất kho xe; dòng theo đơn vị quy đổi mà phải chia lô thì ghi theo đơn vị cơ bản.</summary>
    private static async Task<long> InvoiceFromOrderAsync(NpgsqlConnection conn, NpgsqlTransaction tx, TradeService trade, int companyId, int userId, int orderId, int partnerId,
        DateTime date, Van van, int? salespersonId)
    {
        var ol = (await conn.QueryAsync<(long Id, int ItemId, decimal Quantity, decimal UnitPrice, decimal? DiscountRate, decimal? DiscountAmount, decimal? VatRate, int? PromotionId,
            int? StatCodeId, string? Uom, decimal? UomFactor, decimal? UomQty, decimal? UomPrice)>("""
            select id, item_id, quantity, unit_price, discount_rate, discount_amount, vat_rate, promotion_id, stat_code_id, uom, uom_factor, uom_qty, uom_price
            from order_lines where order_id = @orderId order by line_no
            """, new { orderId }, tx)).ToList();
        var items = await TradeService.LoadItems(conn, tx, companyId, ol.Select(l => l.ItemId));
        var used = new Dictionary<(long?, int?), decimal>();
        var lines = new List<TradeLineInput>();
        foreach (var l in ol)
        {
            var it = items[l.ItemId];
            var rate = l.DiscountRate is > 0 ? l.DiscountRate : null;
            var amt = rate is null && l.DiscountAmount is > 0 ? l.DiscountAmount : null;
            var line = new TradeLineInput(l.ItemId, van.WarehouseId, null, null, l.Quantity, l.UnitPrice, rate, amt, l.VatRate, null, null, l.Id,
                PromotionId: l.PromotionId, StatCodeId: l.StatCodeId);
            if (l.Uom is not null && !it.NeedsLot)
                line = line with { Uom = l.Uom, UomQuantity = l.UomQty, UomPrice = l.UomPrice, UomFactor = l.UomFactor };
            lines.AddRange(await LotSplitAsync(conn, tx, companyId, it, line, date, van.WarehouseId, sell: true, used));
        }
        var no = await conn.ExecuteScalarAsync<string>("select order_no from orders where id = @orderId", new { orderId }, tx);
        return await trade.SaveCheckedInTxAsync(conn, tx, companyId, userId, null, new TradeInput("HD", null, date, date, partnerId, null, null, null,
            $"Bán trên xe {van.Code} theo đơn {no}", "131", null, null, null, null, orderId, 0, true, lines, SalespersonId: salespersonId));
    }

    private static async Task<object> SaleResultAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long visitId)
        => await conn.QuerySingleAsync("""
               select o.id as order_id, o.order_no, x.id as invoice_id, x.voucher_no as invoice_no, x.total_amount as total, e.status as einvoice_status, e.invoice_no as einvoice_no,
                      e.lookup_code, v.einvoice_error
               from dms_visits v join orders o on o.id = v.order_id left join vouchers x on x.id = v.invoice_id
               left join lateral (select y.status, y.invoice_no, y.lookup_code from einvoices y where y.voucher_id = x.id order by y.id desc limit 1) e on true
               where v.id = @visitId
               """, new { visitId }, tx);

    private static async Task<int> SaveVanAsync(HttpContext ctx, Db db, int? id, DmsVanInput i)
    {
        var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
        var code = DmsStore.Clean(i.Code, 30, "Mã xe") ?? throw new ErpException("Nhập mã xe.");
        var name = DmsStore.Clean(i.Name, 200, "Tên xe") ?? throw new ErpException("Nhập tên xe.");
        var plate = DmsStore.Clean(i.PlateNo, 20, "Biển số");
        if (i.WarehouseId is not int wh) throw new ErpException("Chọn kho xe.");
        if (i.HomeWarehouseId is not int home) throw new ErpException("Chọn kho nguồn (kho xuất hàng lên xe, nhận hàng trả về).");
        if (wh == home) throw new ErpException("Kho xe phải khác kho nguồn.");
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var prev = id is int x ? await conn.QuerySingleOrDefaultAsync<(int Id, int WarehouseId)?>("select id, warehouse_id from dms_vans where id = @x and company_id = @companyId for update",
            new { x, companyId }, tx) ?? throw new ErpException("Không tìm thấy xe.", 404) : ((int Id, int WarehouseId)?)null;
        foreach (var (w, label) in new[] { (wh, "Kho xe"), (home, "Kho nguồn") })
        {
            var r = await conn.QuerySingleOrDefaultAsync<(string Code, bool Active, bool Wms, bool RequireBin, bool Transit, bool Sub)?>("""
                select code, is_active, wms, require_bin, is_transit, is_subcontract from warehouses where id = @w and company_id = @companyId
                """, new { w, companyId }, tx) ?? throw new ErpException($"{label} không thuộc đơn vị.");
            if (!r.Active) throw new ErpException($"{label} {r.Code} đã ngừng dùng.");
            if (r.Wms || r.RequireBin) throw new ErpException($"{label} {r.Code} quản lý theo vị trí / theo việc — chọn kho không bắt buộc vị trí.");
            if (r.Transit || r.Sub) throw new ErpException($"{label} {r.Code} là kho hàng đi đường / kho gia công.");
        }
        if (await conn.ExecuteScalarAsync<string?>("select code from dms_vans where company_id = @companyId and (warehouse_id = @wh or home_warehouse_id = @wh) and id <> coalesce(@id, 0) limit 1",
                new { companyId, wh, id }, tx) is { } other)
            throw new ErpException($"Kho xe đang dùng cho xe {other}.");
        if (await conn.ExecuteScalarAsync<string?>("select code from dms_vans where company_id = @companyId and warehouse_id = @home and id <> coalesce(@id, 0) limit 1",
                new { companyId, home, id }, tx) is { } other2)
            throw new ErpException($"Kho nguồn là kho của xe {other2}.");
        if (prev is { } p && p.WarehouseId != wh
            && await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_visits where van_id = @id) or exists(select 1 from dms_van_settlements where van_id = @id)", new { id }, tx))
            throw new ErpException("Xe đã có bán hàng / quyết toán — không đổi kho xe được.");
        await DmsEndpoints.EnsureUserAsync(conn, tx, companyId, i.UserId, "Nhân viên giữ xe");
        if (i.UserId is int u && i.IsActive
            && await conn.ExecuteScalarAsync<string?>("select code from dms_vans where user_id = @u and is_active and id <> coalesce(@id, 0)", new { u, id }, tx) is { } held)
            throw new ErpException($"Nhân viên đang giữ xe {held} — bỏ nhân viên ở xe đó trước.");
        if (i.EinvoiceSeriesId is int es && !await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from einvoice_series where id = @es and company_id = @companyId and is_active and template_code in ('1', '2'))
                """, new { es, companyId }, tx))
            throw new ErpException("Ký hiệu hoá đơn điện tử phải là ký hiệu hoá đơn GTGT / hoá đơn bán hàng đang dùng của đơn vị.");
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_vans where company_id = @companyId and code = @code and id <> coalesce(@id, 0))", new { companyId, code, id }, tx))
            throw new ErpException($"Mã xe {code} đã có.");
        var args = new { companyId, code, name, plate, wh, home, i.UserId, i.EinvoiceSeriesId, note = DmsStore.Clean(i.Note, 500, "Ghi chú"), i.IsActive, id };
        var vid = id ?? await conn.ExecuteScalarAsync<int>("""
            insert into dms_vans(company_id, code, name, plate_no, warehouse_id, home_warehouse_id, user_id, einvoice_series_id, note, is_active)
            values (@companyId, @code, @name, @plate, @wh, @home, @UserId, @EinvoiceSeriesId, @note, @IsActive) returning id
            """, args, tx);
        if (id is not null)
            await conn.ExecuteAsync("""
                update dms_vans set code = @code, name = @name, plate_no = @plate, warehouse_id = @wh, home_warehouse_id = @home, user_id = @UserId,
                    einvoice_series_id = @EinvoiceSeriesId, note = @note, is_active = @IsActive where id = @id
                """, args, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, id is null ? "create" : "update", "dms_vans", vid, $"{code} {name}");
        await tx.CommitAsync();
        return vid;
    }
}
