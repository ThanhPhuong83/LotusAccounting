using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record DmsDistributorInput(int PartnerId, int SafetyDays, int SalesDays, string? Note, bool IsActive, List<int>? AreaIds, List<int>? UserIds);
public sealed record DmsNppDeliverLine(int LineId, decimal DeliveredQty);
public sealed record DmsNppDeliverInput(DateTime? Date, string? InvoiceNo, List<DmsNppDeliverLine>? Lines);
public sealed record DmsNppCancelInput(string? Reason);
public sealed record DmsNppReceiptInput(long VoucherId, DateTime? ReceivedDate);
public sealed record DmsNppQtyLine(int ItemId, decimal Quantity);
public sealed record DmsNppCountInput(DateTime? Date, List<DmsNppQtyLine>? Lines, string? Note);
public sealed record DmsNppOrderInput(List<DmsNppQtyLine>? Lines, DateTime? DeliveryDate, string? Note);
public sealed record DmsNppSettlementInput(int DistributorId, DateTime PeriodFrom, DateTime PeriodTo, string? Note);
public sealed record DmsNppSettleInput(long InvoiceId, string? Account);

/// <summary>
/// Nhà phân phối (314): khai nhà phân phối (khách hàng của đơn vị) với khu vực phụ trách và người dùng của nhà phân phối; cổng nhà phân phối (đơn thứ cấp của điểm bán:
/// xác nhận, giao, số hoá đơn của nhà phân phối; nhận hàng từ hoá đơn của đơn vị; tồn số lượng, kiểm kê; gợi ý đặt hàng → đơn bán nháp của đơn vị);
/// quyết toán hỗ trợ khuyến mại / trưng bày nhà phân phối đã trả cho điểm bán → trừ trên hoá đơn bán kế tiếp của đơn vị cho nhà phân phối.
/// Tồn và bán ra của nhà phân phối không thuộc sổ sách của đơn vị — chỉ số lượng để điều hành.
/// </summary>
public static class DmsNppEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/dms").RequireAuthorization().CompanyScope();

        // ---------------- khai nhà phân phối
        g.MapGet("/distributors", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
            var rows = (await conn.QueryAsync<DistRow>("""
                select d.id as "Id", d.partner_id as "PartnerId", p.code as "Code", p.name as "Name", d.safety_days as "SafetyDays", d.sales_days as "SalesDays",
                       d.note as "Note", d.is_active as "IsActive",
                       (select count(*) from dms_npp_orders n where n.distributor_id = d.id and n.status in ('new', 'confirmed'))::int as "OpenOrders",
                       exists(select 1 from dms_npp_orders n where n.distributor_id = d.id) or exists(select 1 from dms_npp_receipts r where r.distributor_id = d.id)
                         or exists(select 1 from dms_npp_counts c where c.distributor_id = d.id) or exists(select 1 from dms_npp_settlements s where s.distributor_id = d.id)
                         or exists(select 1 from dms_display_rewards w where w.distributor_id = d.id) as "Used"
                from dms_distributors d join partners p on p.id = d.partner_id
                where d.company_id = @companyId
                  and (@areas::int[] is null or exists(select 1 from dms_distributor_areas a where a.distributor_id = d.id and a.area_id = any(@areas)))
                order by p.code
                """, new { companyId, areas })).ToList();
            var ids = rows.Select(r => r.Id).ToArray();
            var ar = (await conn.QueryAsync<(int DistributorId, int Id, string Code, string Name)>("""
                select x.distributor_id, a.id, a.code, a.name from dms_distributor_areas x join dms_areas a on a.id = x.area_id where x.distributor_id = any(@ids) order by a.code
                """, new { ids })).ToLookup(x => x.DistributorId);
            var us = (await conn.QueryAsync<(int DistributorId, int Id, string Username, string? FullName)>("""
                select x.distributor_id, u.id, u.username, u.full_name from dms_distributor_users x join users u on u.id = x.user_id
                where x.distributor_id = any(@ids) order by u.username
                """, new { ids })).ToLookup(x => x.DistributorId);
            return Results.Ok(rows.Select(r => new
            {
                id = r.Id, partner_id = r.PartnerId, code = r.Code, name = r.Name, safety_days = r.SafetyDays, sales_days = r.SalesDays, note = r.Note, is_active = r.IsActive,
                open_orders = r.OpenOrders, used = r.Used,
                areas = ar[r.Id].Select(a => new { id = a.Id, code = a.Code, name = a.Name }),
                users = us[r.Id].Select(u => new { id = u.Id, username = u.Username, full_name = u.FullName }),
            }));
        }).RequirePerm(Perm.DmsView);

        g.MapPost("/distributors", async (HttpContext ctx, Db db, DmsDistributorInput i) => Results.Ok(new { id = await SaveDistributorAsync(ctx, db, null, i) })).RequirePerm(Perm.DmsManage);
        g.MapPut("/distributors/{id:int}", async (HttpContext ctx, Db db, int id, DmsDistributorInput i) => Results.Ok(new { id = await SaveDistributorAsync(ctx, db, id, i) })).RequirePerm(Perm.DmsManage);
        g.MapDelete("/distributors/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var name = await conn.ExecuteScalarAsync<string?>("select p.name from dms_distributors d join partners p on p.id = d.partner_id where d.id = @id and d.company_id = @companyId for update of d",
                new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy nhà phân phối.", 404);
            if (await UsedAsync(conn, tx, id)) throw new ErpException($"Nhà phân phối {name} đã có đơn / nhận hàng / kiểm kê / quyết toán — bỏ Đang dùng thay vì xoá.", 409);
            await conn.ExecuteAsync("delete from dms_distributors where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "delete", "dms_distributor", id, name);
            await tx.CommitAsync();
            return Results.NoContent();
        }).RequirePerm(Perm.DmsManage);

        // ---------------- cổng nhà phân phối (người của nhà phân phối: chỉ nhà phân phối mình; văn phòng: chọn nhà phân phối, thao tác thay cần quyền thiết lập)
        var n = api.MapGroup("/dms/npp").RequireAuthorization().CompanyScope();

        n.MapGet("/me", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var own = await conn.ExecuteScalarAsync<int?>("select distributor_id from dms_distributor_users where company_id = @c and user_id = @u",
                new { c = ctx.CompanyId(), u = ctx.UserId() });
            if (own is int o)
            {
                var d = await NppAsync(ctx, conn, null, o, false);
                return Results.Ok(new { own = true, distributors = new[] { new { id = d.Id, code = d.Code, name = d.Name } }, can_act = true });
            }
            if (!ctx.User.HasPerm(Perm.DmsView)) throw new ErpException("Tài khoản chưa được gán nhà phân phối nào — liên hệ đơn vị.", 403);
            var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
            var list = await conn.QueryAsync("""
                select d.id, p.code, p.name from dms_distributors d join partners p on p.id = d.partner_id
                where d.company_id = @c and d.is_active
                  and (@areas::int[] is null or exists(select 1 from dms_distributor_areas a where a.distributor_id = d.id and a.area_id = any(@areas)))
                order by p.code
                """, new { c = ctx.CompanyId(), areas });
            return Results.Ok(new { own = false, distributors = list, can_act = ctx.User.HasPerm(Perm.DmsManage) });
        }).RequireAnyPerm(Perm.DmsNpp, Perm.DmsView);

        n.MapGet("/orders", async (HttpContext ctx, Db db, int? distributorId, string? status, DateTime from, DateTime to) =>
        {
            if ((to - from).TotalDays > 366) throw new ErpException("Xem tối đa 1 năm.");
            await using var conn = await db.OpenAsync();
            var d = await NppAsync(ctx, conn, null, distributorId, false);
            return Results.Ok(await conn.QueryAsync("""
                select n.id, n.order_no, n.order_date, n.delivery_date, n.status, p.code as partner_code, p.name as partner_name, p.address, p.phone, a.name as area_name,
                       coalesce(nullif(u.full_name, ''), u.username) as user_name, n.goods_amount, n.discount_amount, n.vat_amount, n.total_amount, n.delivered_total,
                       n.delivered_date, n.npp_invoice_no, n.note, n.cancel_reason,
                       (select count(*) from dms_npp_order_lines l where l.order_id = n.id)::int as lines,
                       exists(select 1 from dms_npp_settlement_lines x join dms_npp_order_lines l on l.id = x.npp_order_line_id where l.order_id = n.id) as settled
                from dms_npp_orders n join partners p on p.id = n.partner_id left join dms_outlets o on o.partner_id = n.partner_id left join dms_areas a on a.id = o.area_id
                left join users u on u.id = n.user_id
                where n.distributor_id = @Id and n.order_date between @from::date and @to::date and (@status::text is null or n.status = @status)
                order by n.order_date desc, n.id desc limit 5000
                """, new { d.Id, from = from.Date, to = to.Date, status = string.IsNullOrWhiteSpace(status) ? null : status }));
        }).RequireAnyPerm(Perm.DmsNpp, Perm.DmsView);

        n.MapGet("/orders/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var dist = await conn.ExecuteScalarAsync<int?>("select distributor_id from dms_npp_orders where id = @id and company_id = @c", new { id, c = ctx.CompanyId() })
                       ?? throw new ErpException("Không tìm thấy đơn.", 404);
            await NppAsync(ctx, conn, null, dist, false);
            return Results.Ok(await conn.QueryAsync("""
                select l.id, l.line_no, i.code, i.name, i.unit, l.quantity, l.uom, l.uom_quantity, l.unit_price, l.amount, l.discount, l.vat_rate, l.vat, l.gift,
                       pr.code as promotion, l.delivered_qty
                from dms_npp_order_lines l join items i on i.id = l.item_id left join promotions pr on pr.id = l.promotion_id where l.order_id = @id order by l.line_no
                """, new { id }));
        }).RequireAnyPerm(Perm.DmsNpp, Perm.DmsView);

        n.MapPost("/orders/{id:int}/confirm", async (HttpContext ctx, Db db, int id) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var o = await OrderAsync(ctx, conn, tx, id);
            if (o.Status != "new") throw new ErpException($"Đơn {o.No} không ở trạng thái chờ xác nhận.", 409);
            await conn.ExecuteAsync("update dms_npp_orders set status = 'confirmed', confirmed_by = @userId, confirmed_at = now() where id = @id", new { id, userId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "confirm", "dms_npp_order", id, o.No);
            await tx.CommitAsync();
            return Results.NoContent();
        }).RequireAnyPerm(Perm.DmsNpp, Perm.DmsView);

        // Giao: số thực giao từng dòng (không vượt số đặt), ngày giao, số hoá đơn của nhà phân phối (nếu có) → trừ tồn nhà phân phối.
        n.MapPost("/orders/{id:int}/deliver", async (HttpContext ctx, Db db, int id, DmsNppDeliverInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var o = await OrderAsync(ctx, conn, tx, id);
            if (o.Status is not ("new" or "confirmed")) throw new ErpException($"Đơn {o.No} đã giao hoặc đã huỷ.", 409);
            var date = (i.Date ?? WmsStore.Today()).Date;
            if (date < o.OrderDate) throw new ErpException("Ngày giao không được trước ngày đặt.");
            if (date > WmsStore.Today()) throw new ErpException("Ngày giao không được sau hôm nay.");
            var invoiceNo = DmsStore.Clean(i.InvoiceNo, 50, "Số hoá đơn");
            var lines = (await conn.QueryAsync<NLine>("""
                select id as "Id", item_id as "ItemId", quantity as "Quantity", amount as "Amount", discount as "Discount", vat as "Vat" from dms_npp_order_lines where order_id = @id
                """, new { id }, tx)).ToList();
            var input = (i.Lines ?? []).ToDictionary(x => x.LineId, x => x.DeliveredQty);
            if (input.Keys.Except(lines.Select(l => l.Id)).Any()) throw new ErpException("Dòng không thuộc đơn.");
            decimal total = 0;
            foreach (var l in lines)
            {
                var dq = input.TryGetValue(l.Id, out var q) ? q : l.Quantity;
                if (dq < 0 || decimal.Round(dq, 3) != dq) throw new ErpException("Số giao không âm, tối đa 3 số lẻ.");
                if (dq > l.Quantity) throw new ErpException("Số giao không vượt số đặt — giao thêm thì điểm bán đặt đơn mới.");
                total += DmsRules.Prorate(l.Amount - l.Discount, l.Quantity, dq) + DmsRules.Prorate(l.Vat, l.Quantity, dq);
                await conn.ExecuteAsync("update dms_npp_order_lines set delivered_qty = @dq where id = @Id", new { dq, l.Id }, tx);
                if (dq > 0)
                    await conn.ExecuteAsync("""
                        insert into dms_npp_stock(company_id, distributor_id, item_id, move_date, kind, quantity, npp_order_id) values (@companyId, @d, @ItemId, @date::date, 'sale', @q, @id)
                        """, new { companyId, d = o.DistributorId, l.ItemId, date, q = -dq, id }, tx);
            }
            if (lines.All(l => (input.TryGetValue(l.Id, out var q) ? q : l.Quantity) == 0)) throw new ErpException("Không giao mặt hàng nào — huỷ đơn thay vì giao 0.");
            await conn.ExecuteAsync("""
                update dms_npp_orders set status = 'delivered', delivered_total = @total, delivered_date = @date::date, npp_invoice_no = @invoiceNo, delivered_by = @userId, delivered_at = now(),
                    confirmed_by = coalesce(confirmed_by, @userId), confirmed_at = coalesce(confirmed_at, now()) where id = @id
                """, new { id, total, date, invoiceNo, userId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "deliver", "dms_npp_order", id, $"{o.No}: giao {FinancialReports.Fmt(total)}{(invoiceNo is null ? "" : ", hoá đơn " + invoiceNo)}");
            await tx.CommitAsync();
            return Results.Ok(new { delivered_total = total });
        }).RequireAnyPerm(Perm.DmsNpp, Perm.DmsView);

        n.MapPost("/orders/{id:int}/undeliver", async (HttpContext ctx, Db db, int id) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var o = await OrderAsync(ctx, conn, tx, id);
            if (o.Status != "delivered") throw new ErpException($"Đơn {o.No} chưa giao.", 409);
            await EnsureNotSettledAsync(conn, tx, id, o.No);
            await conn.ExecuteAsync("delete from dms_npp_stock where npp_order_id = @id", new { id }, tx);
            await conn.ExecuteAsync("update dms_npp_order_lines set delivered_qty = null where order_id = @id", new { id }, tx);
            await conn.ExecuteAsync("""
                update dms_npp_orders set status = 'confirmed', delivered_total = null, delivered_date = null, npp_invoice_no = null, delivered_by = null, delivered_at = null where id = @id
                """, new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "undeliver", "dms_npp_order", id, o.No);
            await tx.CommitAsync();
            return Results.NoContent();
        }).RequireAnyPerm(Perm.DmsNpp, Perm.DmsView);

        n.MapPost("/orders/{id:int}/cancel", async (HttpContext ctx, Db db, int id, DmsNppCancelInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var reason = DmsStore.Clean(i.Reason, 500, "Lý do") ?? throw new ErpException("Nhập lý do huỷ / từ chối đơn.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var o = await OrderAsync(ctx, conn, tx, id);
            if (o.Status is not ("new" or "confirmed")) throw new ErpException($"Đơn {o.No} đã giao hoặc đã huỷ — huỷ giao trước nếu giao nhầm.", 409);
            await conn.ExecuteAsync("update dms_npp_orders set status = 'cancelled', cancel_reason = @reason, cancelled_by = @userId, cancelled_at = now() where id = @id",
                new { id, reason, userId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "cancel", "dms_npp_order", id, $"{o.No}: {reason}");
            await tx.CommitAsync();
            return Results.NoContent();
        }).RequireAnyPerm(Perm.DmsNpp, Perm.DmsView);

        // ---------------- nhận hàng: hoá đơn bán / phiếu hàng bán bị trả lại của đơn vị cho nhà phân phối đã ghi sổ
        n.MapGet("/receipts", async (HttpContext ctx, Db db, int? distributorId) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await NppAsync(ctx, conn, null, distributorId, false);
            return Results.Ok(await conn.QueryAsync("""
                select v.id as voucher_id, v.voucher_type, v.voucher_no, v.voucher_date, v.total_amount, r.id as receipt_id, r.received_date,
                       coalesce(nullif(u.full_name, ''), u.username) as confirmed_by_name,
                       (select string_agg(i.code || ' ' || trim_scale(t.quantity)::text, ', ' order by i.code) from trade_lines t join items i on i.id = t.item_id
                        where t.voucher_id = v.id and i.item_type <> 'service' and t.quantity <> 0) as goods
                from vouchers v left join dms_npp_receipts r on r.voucher_id = v.id left join users u on u.id = r.confirmed_by
                where v.company_id = @c and v.partner_id = @PartnerId and v.status = 'posted'
                  and (v.voucher_type = 'HD' or (v.voucher_type = 'TL' and not v.price_only))
                  and exists(select 1 from trade_lines t join items i on i.id = t.item_id where t.voucher_id = v.id and i.item_type <> 'service' and t.quantity <> 0)
                  and (r.id is null and v.voucher_date >= current_date - 365 or r.received_date >= current_date - 90)
                order by r.id is not null, v.voucher_date desc, v.voucher_no desc limit 500
                """, new { c = ctx.CompanyId(), d.PartnerId }));
        }).RequireAnyPerm(Perm.DmsNpp, Perm.DmsView);

        n.MapPost("/receipts", async (HttpContext ctx, Db db, DmsNppReceiptInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var v = await conn.QuerySingleOrDefaultAsync<(string No, string Type, string Status, bool PriceOnly, int? PartnerId, DateTime Date)?>("""
                select voucher_no, voucher_type, status, price_only, partner_id, voucher_date::timestamp from vouchers where id = @VoucherId and company_id = @companyId for update
                """, new { i.VoucherId, companyId }, tx) ?? throw new ErpException("Không tìm thấy chứng từ.", 404);
            var dist = await conn.ExecuteScalarAsync<int?>("select id from dms_distributors where company_id = @companyId and partner_id = @PartnerId", new { companyId, v.PartnerId }, tx)
                       ?? throw new ErpException($"Chứng từ {v.No} không phải của nhà phân phối.");
            var d = await NppAsync(ctx, conn, tx, dist, true);
            if (v.Status != "posted" || !(v.Type == "HD" || v.Type == "TL" && !v.PriceOnly))
                throw new ErpException($"Chứng từ {v.No} không phải hoá đơn bán / phiếu hàng bán bị trả lại đã ghi sổ.");
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_npp_receipts where voucher_id = @VoucherId)", new { i.VoucherId }, tx))
                throw new ErpException($"Chứng từ {v.No} đã xác nhận.", 409);
            var date = (i.ReceivedDate ?? WmsStore.Today()).Date;
            if (date < v.Date) throw new ErpException($"Ngày nhận không được trước ngày chứng từ {v.Date:dd'/'MM'/'yyyy}.");
            if (date > WmsStore.Today()) throw new ErpException("Ngày nhận không được sau hôm nay.");
            var rid = await conn.ExecuteScalarAsync<int>("""
                insert into dms_npp_receipts(company_id, distributor_id, voucher_id, received_date, confirmed_by) values (@companyId, @Id, @VoucherId, @date::date, @userId) returning id
                """, new { companyId, d.Id, i.VoucherId, date, userId }, tx);
            var sign = v.Type == "HD" ? 1 : -1;
            await conn.ExecuteAsync("""
                insert into dms_npp_stock(company_id, distributor_id, item_id, move_date, kind, quantity, receipt_id)
                select @companyId, @Id, t.item_id, @date::date, @kind, @sign * sum(t.quantity), @rid
                from trade_lines t join items i on i.id = t.item_id where t.voucher_id = @VoucherId and i.item_type <> 'service' group by t.item_id having sum(t.quantity) <> 0
                """, new { companyId, d.Id, date, kind = sign > 0 ? "receipt" : "return", sign, rid, i.VoucherId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "npp-receive", "voucher", i.VoucherId, $"{d.Name} xác nhận {(sign > 0 ? "nhận hàng" : "trả hàng")} {v.No}");
            await tx.CommitAsync();
            return Results.Ok(new { id = rid });
        }).RequireAnyPerm(Perm.DmsNpp, Perm.DmsView);

        n.MapDelete("/receipts/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await conn.QuerySingleOrDefaultAsync<(int DistributorId, string No)?>("""
                select r.distributor_id, v.voucher_no from dms_npp_receipts r join vouchers v on v.id = r.voucher_id where r.id = @id and r.company_id = @companyId for update of r
                """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy lần xác nhận.", 404);
            await NppAsync(ctx, conn, tx, r.DistributorId, true);
            await conn.ExecuteAsync("delete from dms_npp_receipts where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "npp-unreceive", "dms_npp_receipt", id, r.No);
            await tx.CommitAsync();
            return Results.NoContent();
        }).RequireAnyPerm(Perm.DmsNpp, Perm.DmsView);

        // ---------------- tồn, kiểm kê
        n.MapGet("/stock", async (HttpContext ctx, Db db, int? distributorId, DateTime? date) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await NppAsync(ctx, conn, null, distributorId, false);
            return Results.Ok(await conn.QueryAsync("""
                select i.id as item_id, i.code, i.name, i.unit, sum(s.quantity) as quantity,
                       sum(s.quantity) filter (where s.kind = 'receipt') as received, -sum(s.quantity) filter (where s.kind = 'sale') as sold,
                       sum(s.quantity) filter (where s.kind = 'count') as count_diff, max(s.move_date) as last_move
                from dms_npp_stock s join items i on i.id = s.item_id
                where s.distributor_id = @Id and s.move_date <= @date::date
                group by i.id having sum(s.quantity) <> 0 or bool_or(s.move_date >= @date::date - 30) order by i.code
                """, new { d.Id, date = (date ?? WmsStore.Today()).Date }));
        }).RequireAnyPerm(Perm.DmsNpp, Perm.DmsView);

        n.MapGet("/moves", async (HttpContext ctx, Db db, int? distributorId, int itemId, DateTime from, DateTime to) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await NppAsync(ctx, conn, null, distributorId, false);
            return Results.Ok(await conn.QueryAsync("""
                select s.move_date, s.kind, s.quantity, coalesce(v.voucher_no, n.order_no || coalesce(' · ' || p.name, ''), 'Kiểm kê ' || to_char(c.count_date, 'DD/MM/YYYY')) as ref
                from dms_npp_stock s left join dms_npp_receipts r on r.id = s.receipt_id left join vouchers v on v.id = r.voucher_id
                left join dms_npp_orders n on n.id = s.npp_order_id left join partners p on p.id = n.partner_id left join dms_npp_counts c on c.id = s.count_id
                where s.distributor_id = @Id and s.item_id = @itemId and s.move_date between @from::date and @to::date order by s.move_date, s.id
                """, new { d.Id, itemId, from = from.Date, to = to.Date }));
        }).RequireAnyPerm(Perm.DmsNpp, Perm.DmsView);

        n.MapGet("/counts", async (HttpContext ctx, Db db, int? distributorId) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await NppAsync(ctx, conn, null, distributorId, false);
            return Results.Ok(await conn.QueryAsync("""
                select c.id, c.count_date, c.note, coalesce(nullif(u.full_name, ''), u.username) as created_by_name, c.created_at,
                       (select count(*) from dms_npp_count_lines l where l.count_id = c.id)::int as lines,
                       (select string_agg(i.code || ' ' || trim_scale(l.counted_qty - l.system_qty)::text, ', ' order by i.code) from dms_npp_count_lines l join items i on i.id = l.item_id
                        where l.count_id = c.id and l.counted_qty <> l.system_qty) as diffs
                from dms_npp_counts c left join users u on u.id = c.created_by where c.distributor_id = @Id order by c.count_date desc, c.id desc limit 200
                """, new { d.Id }));
        }).RequireAnyPerm(Perm.DmsNpp, Perm.DmsView);

        // Kiểm kê: số đếm các mặt hàng → chênh lệch so với sổ tồn tới ngày kiểm vào sổ tồn nhà phân phối.
        n.MapPost("/counts", async (HttpContext ctx, Db db, int? distributorId, DmsNppCountInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var lines = i.Lines ?? [];
            if (lines.Count == 0) throw new ErpException("Chưa có mặt hàng.");
            if (lines.Count > 1000) throw new ErpException("Tối đa 1.000 mặt hàng.");
            if (lines.GroupBy(l => l.ItemId).Any(x => x.Count() > 1)) throw new ErpException("Mặt hàng lặp lại.");
            if (lines.Any(l => l.Quantity < 0 || decimal.Round(l.Quantity, 3) != l.Quantity)) throw new ErpException("Số đếm không âm, tối đa 3 số lẻ.");
            var date = (i.Date ?? WmsStore.Today()).Date;
            if (date > WmsStore.Today()) throw new ErpException("Ngày kiểm kê không được sau hôm nay.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var d = await NppAsync(ctx, conn, tx, distributorId, true);
            var ids = lines.Select(l => l.ItemId).ToArray();
            if (await conn.ExecuteScalarAsync<int>("select count(*)::int from items where company_id = @companyId and id = any(@ids) and item_type <> 'service'", new { companyId, ids }, tx) != ids.Length)
                throw new ErpException("Mặt hàng không thuộc đơn vị hoặc là dịch vụ.");
            var sys = (await conn.QueryAsync<(int ItemId, decimal Qty)>("""
                select item_id, sum(quantity) from dms_npp_stock where distributor_id = @Id and item_id = any(@ids) and move_date <= @date::date group by item_id
                """, new { d.Id, ids, date }, tx)).ToDictionary(x => x.ItemId, x => x.Qty);
            var cid = await conn.ExecuteScalarAsync<int>("""
                insert into dms_npp_counts(company_id, distributor_id, count_date, note, created_by) values (@companyId, @Id, @date::date, @note, @userId) returning id
                """, new { companyId, d.Id, date, note = DmsStore.Clean(i.Note, 500, "Ghi chú"), userId }, tx);
            foreach (var l in lines)
            {
                var s = sys.GetValueOrDefault(l.ItemId);
                await conn.ExecuteAsync("insert into dms_npp_count_lines(count_id, item_id, system_qty, counted_qty) values (@cid, @ItemId, @s, @Quantity)", new { cid, l.ItemId, s, l.Quantity }, tx);
                if (l.Quantity != s)
                    await conn.ExecuteAsync("""
                        insert into dms_npp_stock(company_id, distributor_id, item_id, move_date, kind, quantity, count_id) values (@companyId, @Id, @ItemId, @date::date, 'count', @q, @cid)
                        """, new { companyId, d.Id, l.ItemId, date, q = l.Quantity - s, cid }, tx);
            }
            await Audit.WriteAsync(conn, tx, companyId, userId, "npp-count", "dms_npp_count", cid, $"{d.Name} kiểm kê {date:dd'/'MM'/'yyyy}");
            await tx.CommitAsync();
            return Results.Ok(new { id = cid, diff = lines.Count(l => l.Quantity != sys.GetValueOrDefault(l.ItemId)) });
        }).RequireAnyPerm(Perm.DmsNpp, Perm.DmsView);

        n.MapDelete("/counts/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var dist = await conn.ExecuteScalarAsync<int?>("select distributor_id from dms_npp_counts where id = @id and company_id = @companyId for update", new { id, companyId }, tx)
                       ?? throw new ErpException("Không tìm thấy lần kiểm kê.", 404);
            await NppAsync(ctx, conn, tx, dist, true);
            if (await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from dms_npp_counts c join dms_npp_counts x on x.distributor_id = c.distributor_id and (x.count_date, x.id) > (c.count_date, c.id) where c.id = @id)
                    """, new { id }, tx))
                throw new ErpException("Chỉ xoá được lần kiểm kê sau cùng.", 409);
            await conn.ExecuteAsync("delete from dms_npp_counts where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "delete", "dms_npp_count", id, "");
            await tx.CommitAsync();
            return Results.NoContent();
        }).RequireAnyPerm(Perm.DmsNpp, Perm.DmsView);

        // ---------------- gợi ý đặt hàng: bán bình quân ngày × số ngày tồn an toàn − tồn − hàng đang về
        n.MapGet("/suggest", async (HttpContext ctx, Db db, int? distributorId) =>
        {
            await using var conn = await db.OpenAsync();
            var d = await NppAsync(ctx, conn, null, distributorId, false);
            return Results.Ok(new { safety_days = d.SafetyDays, sales_days = d.SalesDays, rows = await SuggestAsync(conn, null, ctx.CompanyId(), d) });
        }).RequireAnyPerm(Perm.DmsNpp, Perm.DmsView);

        // Nhà phân phối đặt hàng đơn vị: đơn đặt hàng bán nháp của đơn vị cho nhà phân phối (giá theo bảng giá của nhà phân phối), văn phòng kiểm tra rồi chuyển thực hiện.
        n.MapPost("/purchase-order", async (HttpContext ctx, Db db, int? distributorId, DmsNppOrderInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var lines = (i.Lines ?? []).Where(l => l.Quantity != 0).ToList();
            if (lines.Count == 0) throw new ErpException("Chưa có mặt hàng.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var d = await NppAsync(ctx, conn, tx, distributorId, true);
            var today = WmsStore.Today();
            var delivery = (i.DeliveryDate ?? today.AddDays(1)).Date;
            if (delivery < today || delivery > today.AddDays(90)) throw new ErpException("Ngày giao từ hôm nay tới 90 ngày sau.");
            var p = await DmsStore.PriceAsync(conn, tx, companyId, d.PartnerId, today, lines.Select(l => new DmsLineInput(l.ItemId, l.Quantity)).ToList());
            var ol = p.Lines.Select(l => new OrderLineInput(l.ItemId, null, l.Quantity, l.UnitPrice, l.DiscountRate, l.DiscountRate is null && l.Discount > 0 ? l.Discount : null,
                l.VatRate, l.PromotionId)).ToList();
            var desc = DmsStore.Clean($"Nhà phân phối đặt hàng (gợi ý theo tồn) — {await DmsStore.UserNameAsync(conn, tx, userId)}" +
                                      (string.IsNullOrWhiteSpace(i.Note) ? "" : ": " + i.Note.Trim()), 500, "Ghi chú");
            var oid = await TradeEndpoints.SaveOrderInTx(conn, tx, companyId, userId, null, new OrderInput("SO", null, today, delivery, d.PartnerId, desc, "draft", ol));
            var no = await conn.ExecuteScalarAsync<string>("select order_no from orders where id = @oid", new { oid }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "npp-po", "order", oid, $"{d.Name} đặt hàng: đơn nháp {no}");
            await tx.CommitAsync();
            return Results.Ok(new { order_id = oid, order_no = no, total = p.Total });
        }).RequireAnyPerm(Perm.DmsNpp, Perm.DmsView);

        // ---------------- báo cáo bán vào / bán ra (văn phòng): bán vào = hoá đơn bán − phiếu trả lại / giảm giá của đơn vị cho nhà phân phối (giá trị chưa thuế);
        // bán ra = đơn thứ cấp đã giao trong kỳ (theo số giao, chưa thuế, sau giảm giá); tồn = sổ số lượng của nhà phân phối.
        g.MapGet("/npp-report", async (HttpContext ctx, Db db, DateTime from, DateTime to, string? by, int? distributorId) =>
        {
            var (f, t) = (from.Date, to.Date);
            if (t < f) throw new ErpException("Đến ngày không được trước từ ngày.");
            if ((t - f).TotalDays > 366) throw new ErpException("Xem tối đa 1 năm.");
            var mode = by ?? "distributor";
            if (mode is not ("distributor" or "item" or "outlet")) throw new ErpException("Cách xem không hợp lệ.");
            await using var conn = await db.OpenAsync();
            var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
            var days = (decimal)(t - f).TotalDays + 1;
            var p = new { c = ctx.CompanyId(), f, t, areas, distributorId };
            const string dist = """
                dist as (select d.id, d.partner_id from dms_distributors d where d.company_id = @c and (@distributorId::int is null or d.id = @distributorId)
                         and (@areas::int[] is null or exists(select 1 from dms_distributor_areas a where a.distributor_id = d.id and a.area_id = any(@areas)))),
                sin as (select dist.id as distributor_id, tl.item_id,
                               sum(case when v.voucher_type = 'HD' then tl.quantity when v.price_only then 0 else -tl.quantity end) as qty,
                               sum(case when v.voucher_type = 'HD' then tl.net_vnd else -tl.net_vnd end) as amount
                        from dist join vouchers v on v.partner_id = dist.partner_id join trade_lines tl on tl.voucher_id = v.id join items i on i.id = tl.item_id
                        where v.company_id = @c and v.status = 'posted' and v.voucher_type in ('HD', 'TL') and v.voucher_date between @f::date and @t::date and i.item_type <> 'service'
                        group by dist.id, tl.item_id),
                sout as (select n.distributor_id, n.partner_id, n.id as order_id, l.item_id, l.gift, l.delivered_qty as qty,
                                case when l.delivered_qty = l.quantity then l.amount - l.discount else round((l.amount - l.discount) * l.delivered_qty / l.quantity, 0) end as amount
                         from dist join dms_npp_orders n on n.distributor_id = dist.id join dms_npp_order_lines l on l.order_id = n.id
                         where n.status = 'delivered' and n.delivered_date between @f::date and @t::date and l.delivered_qty > 0)
                """;
            if (mode == "distributor")
                return Results.Ok(await conn.QueryAsync($"""
                    with {dist}
                    select d.id as distributor_id, p.code, p.name,
                           coalesce((select sum(amount) from sin where sin.distributor_id = d.id), 0) as sell_in,
                           coalesce((select sum(amount) from sout where sout.distributor_id = d.id), 0) as sell_out,
                           (select count(distinct order_id) from sout where sout.distributor_id = d.id)::int as orders,
                           (select count(distinct partner_id) from sout where sout.distributor_id = d.id)::int as outlets,
                           (select count(*) from dms_npp_orders n where n.distributor_id = d.id and n.status in ('new', 'confirmed'))::int as open_orders,
                           (select count(*) from dms_npp_orders n where n.distributor_id = d.id and n.status = 'cancelled' and n.order_date between @f::date and @t::date)::int as cancelled,
                           (select count(*) from (select item_id from dms_npp_stock s where s.distributor_id = d.id and s.move_date <= @t::date group by item_id having sum(quantity) > 0) x)::int as items_in_stock,
                           (select count(*) from dms_npp_receipts r where r.distributor_id = d.id and r.received_date between @f::date and @t::date)::int as received_docs,
                           (select count(*) from vouchers v where v.company_id = @c and v.partner_id = d.partner_id and v.status = 'posted' and v.voucher_type = 'HD'
                              and v.voucher_date between @f::date and @t::date and not exists(select 1 from dms_npp_receipts r where r.voucher_id = v.id))::int as unreceived_docs
                    from dist d join partners p on p.id = d.partner_id order by p.code
                    """, p));
            if (mode == "outlet")
                return Results.Ok(await conn.QueryAsync($"""
                    with {dist}
                    select s.distributor_id, dp.name as distributor_name, s.partner_id, p.code, p.name, a.name as area_name,
                           count(distinct s.order_id)::int as orders, sum(s.amount) as sell_out, count(distinct s.item_id) filter (where not s.gift)::int as items,
                           max(n.delivered_date) as last_delivered
                    from sout s join dms_npp_orders n on n.id = s.order_id join partners p on p.id = s.partner_id
                    join dms_distributors d on d.id = s.distributor_id join partners dp on dp.id = d.partner_id
                    left join dms_outlets o on o.partner_id = s.partner_id left join dms_areas a on a.id = o.area_id
                    group by s.distributor_id, dp.name, s.partner_id, p.code, p.name, a.name order by sum(s.amount) desc, p.code
                    """, p));
            var rows = (await conn.QueryAsync<ItemRow>($"""
                with {dist},
                st as (select s.item_id, sum(s.quantity) filter (where s.move_date < @f::date) as opening,
                              sum(s.quantity) filter (where s.move_date between @f::date and @t::date and s.kind = 'receipt') as received,
                              -sum(s.quantity) filter (where s.move_date between @f::date and @t::date and s.kind = 'return') as returned,
                              sum(s.quantity) filter (where s.move_date between @f::date and @t::date and s.kind = 'count') as count_diff,
                              sum(s.quantity) as closing
                       from dist join dms_npp_stock s on s.distributor_id = dist.id where s.move_date <= @t::date group by s.item_id),
                si as (select item_id, sum(qty) as qty, sum(amount) as amount from sin group by item_id),
                so as (select item_id, sum(qty) filter (where not gift) as sold, sum(qty) filter (where gift) as gift, sum(amount) as amount from sout group by item_id)
                select i.id as "ItemId", i.code as "Code", i.name as "Name", i.unit as "Unit", coalesce(si.qty, 0) as "SellInQty", coalesce(si.amount, 0) as "SellIn",
                       coalesce(st.opening, 0) as "Opening", coalesce(st.received, 0) as "Received", coalesce(st.returned, 0) as "Returned",
                       coalesce(so.sold, 0) as "Sold", coalesce(so.gift, 0) as "Gift", coalesce(so.amount, 0) as "SellOut", coalesce(st.count_diff, 0) as "CountDiff",
                       coalesce(st.closing, 0) as "Closing"
                from items i left join si on si.item_id = i.id left join so on so.item_id = i.id left join st on st.item_id = i.id
                where i.company_id = @c and (si.item_id is not null or so.item_id is not null or st.item_id is not null) order by i.code
                """, p)).ToList();
            return Results.Ok(rows.Select(r =>
            {
                var perDay = decimal.Round((r.Sold + r.Gift) / days, 3);
                return new
                {
                    item_id = r.ItemId, code = r.Code, name = r.Name, unit = r.Unit, sell_in_qty = r.SellInQty, sell_in = r.SellIn, opening = r.Opening, received = r.Received,
                    returned = r.Returned, sold = r.Sold, gift = r.Gift, sell_out = r.SellOut, count_diff = r.CountDiff, closing = r.Closing, per_day = perDay,
                    days_cover = perDay > 0 ? decimal.Round(r.Closing / perDay, 1) : (decimal?)null,
                };
            }));
        }).RequirePerm(Perm.DmsView);

        // ---------------- quyết toán hỗ trợ với nhà phân phối (văn phòng)
        g.MapGet("/npp-settlements", async (HttpContext ctx, Db db, DateTime from, DateTime to, int? distributorId) =>
        {
            await using var conn = await db.OpenAsync();
            var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
            return Results.Ok(await conn.QueryAsync("""
                select s.id, s.distributor_id, p.code as distributor_code, p.name as distributor_name, s.period_from, s.period_to, s.status, s.discount_amount, s.gift_amount,
                       s.display_amount, s.total_amount, s.account, s.invoice_id, hv.voucher_no as invoice_no, s.voucher_id, tv.voucher_no, s.note,
                       coalesce(nullif(u.full_name, ''), u.username) as created_by_name, s.created_at, s.done_at
                from dms_npp_settlements s join dms_distributors d on d.id = s.distributor_id join partners p on p.id = d.partner_id
                left join vouchers hv on hv.id = s.invoice_id left join vouchers tv on tv.id = s.voucher_id left join users u on u.id = s.created_by
                where s.company_id = @c and s.period_to >= @from::date and s.period_from <= @to::date and (@distributorId::int is null or s.distributor_id = @distributorId)
                  and (@areas::int[] is null or exists(select 1 from dms_distributor_areas a where a.distributor_id = d.id and a.area_id = any(@areas)))
                order by s.period_to desc, p.code
                """, new { c = ctx.CompanyId(), from = from.Date, to = to.Date, distributorId, areas }));
        }).RequirePerm(Perm.DmsView);

        g.MapGet("/npp-settlements/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var dist = await conn.ExecuteScalarAsync<int?>("select distributor_id from dms_npp_settlements where id = @id and company_id = @c", new { id, c = ctx.CompanyId() })
                       ?? throw new ErpException("Không tìm thấy bảng đối chiếu.", 404);
            await NppAsync(ctx, conn, null, dist, false);
            return Results.Ok(await conn.QueryAsync("""
                select l.id, l.kind, l.amount, l.quantity, l.unit_price, i.code as item_code, i.name as item_name, pr.code as promotion, l.note,
                       n.order_no, n.delivered_date, pa.name as partner_name
                from dms_npp_settlement_lines l left join items i on i.id = l.item_id left join promotions pr on pr.id = l.promotion_id
                left join dms_npp_order_lines ol on ol.id = l.npp_order_line_id left join dms_npp_orders n on n.id = ol.order_id
                left join dms_display_rewards w on w.id = l.reward_id left join dms_display_regs rg on rg.id = w.reg_id
                left join partners pa on pa.id = coalesce(n.partner_id, rg.partner_id)
                where l.settlement_id = @id order by l.kind, n.delivered_date, n.order_no, l.id
                """, new { id }));
        }).RequirePerm(Perm.DmsView);

        // Lập bảng đối chiếu: khuyến mại trên đơn thứ cấp đã giao trong kỳ (giảm tiền theo số giao, hàng tặng theo giá bán của đơn vị cho nhà phân phối) và thưởng trưng bày
        // nhà phân phối trả cho điểm bán (tháng thưởng kết thúc trong kỳ), chưa vào bảng đối chiếu nào.
        g.MapPost("/npp-settlements", async (HttpContext ctx, Db db, DmsNppSettlementInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var from = i.PeriodFrom.Date;
            var to = i.PeriodTo.Date;
            if (to < from) throw new ErpException("Đến ngày không được trước từ ngày.");
            if (to >= WmsStore.Today()) throw new ErpException("Kỳ đối chiếu phải kết thúc trước hôm nay.");
            if ((to - from).TotalDays > 366) throw new ErpException("Kỳ đối chiếu tối đa 1 năm.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var d = await NppAsync(ctx, conn, tx, i.DistributorId, true);
            var orderLines = (await conn.QueryAsync<SLine>("""
                select l.id as "LineId", l.item_id as "ItemId", l.quantity as "Quantity", l.delivered_qty as "Delivered", l.discount as "Discount", l.gift as "Gift",
                       l.promotion_id as "PromotionId", n.order_no as "OrderNo"
                from dms_npp_order_lines l join dms_npp_orders n on n.id = l.order_id
                where n.distributor_id = @Id and n.status = 'delivered' and n.delivered_date between @from::date and @to::date and l.promotion_id is not null
                  and l.delivered_qty > 0 and (l.gift or l.discount > 0)
                  and not exists(select 1 from dms_npp_settlement_lines x where x.npp_order_line_id = l.id)
                for update of l
                """, new { d.Id, from, to }, tx)).ToList();
            var rewards = (await conn.QueryAsync<(int Id, decimal? Amount, int? GiftItemId, decimal? GiftQty, string Program, int Month, int Year)>("""
                select w.id, w.amount, w.gift_item_id, w.gift_qty, p.code, w.month, w.year
                from dms_display_rewards w join dms_display_regs r on r.id = w.reg_id join dms_display_programs p on p.id = r.program_id
                where w.distributor_id = @Id and (make_date(w.year, w.month, 1) + interval '1 month' - interval '1 day')::date between @from::date and @to::date
                  and not exists(select 1 from dms_npp_settlement_lines x where x.reward_id = w.id)
                for update of w
                """, new { d.Id, from, to }, tx)).ToList();
            if (orderLines.Count == 0 && rewards.Count == 0) throw new ErpException("Trong kỳ không có khoản hỗ trợ nào chưa đối chiếu (khuyến mại trên đơn đã giao, thưởng trưng bày qua nhà phân phối).");
            var giftItems = orderLines.Where(l => l.Gift).Select(l => l.ItemId).Concat(rewards.Where(r => r.GiftItemId is not null).Select(r => r.GiftItemId!.Value)).Distinct().ToList();
            var price = await NppPricesAsync(conn, tx, companyId, d.PartnerId, to, giftItems);
            var sid = await conn.ExecuteScalarAsync<int>("""
                insert into dms_npp_settlements(company_id, distributor_id, period_from, period_to, note, created_by) values (@companyId, @Id, @from::date, @to::date, @note, @userId) returning id
                """, new { companyId, d.Id, from, to, note = DmsStore.Clean(i.Note, 500, "Ghi chú"), userId }, tx);
            decimal disc = 0, gift = 0, disp = 0;
            foreach (var l in orderLines)
            {
                var dq = l.Delivered ?? 0;
                if (l.Gift)
                {
                    var up = price.GetValueOrDefault(l.ItemId);
                    var amt = decimal.Round(dq * up, 0, MidpointRounding.AwayFromZero);
                    gift += amt;
                    await LineAsync(conn, tx, sid, "gift", l.LineId, null, l.ItemId, dq, up, amt, l.PromotionId, $"Hàng tặng đơn {l.OrderNo}");
                }
                else
                {
                    var amt = DmsRules.Prorate(l.Discount, l.Quantity, dq);
                    if (amt <= 0) continue;
                    disc += amt;
                    await LineAsync(conn, tx, sid, "discount", l.LineId, null, l.ItemId, dq, null, amt, l.PromotionId, $"Giảm giá đơn {l.OrderNo}");
                }
            }
            foreach (var r in rewards)
            {
                var up = r.GiftItemId is int gi ? price.GetValueOrDefault(gi) : (decimal?)null;
                var amt = r.Amount ?? decimal.Round((r.GiftQty ?? 0) * (up ?? 0), 0, MidpointRounding.AwayFromZero);
                disp += amt;
                await LineAsync(conn, tx, sid, "display", null, r.Id, r.GiftItemId, r.GiftQty, up, amt, null, $"Thưởng trưng bày {r.Program} tháng {r.Month}/{r.Year}");
            }
            var total = disc + gift + disp;
            if (total <= 0) throw new ErpException("Tổng hỗ trợ của kỳ bằng 0 — không lập bảng đối chiếu.");
            await conn.ExecuteAsync("update dms_npp_settlements set discount_amount = @disc, gift_amount = @gift, display_amount = @disp, total_amount = @total where id = @sid",
                new { sid, disc, gift, disp, total }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "create", "dms_npp_settlement", sid, $"{d.Name} {from:dd'/'MM'/'yyyy} – {to:dd'/'MM'/'yyyy}: {FinancialReports.Fmt(total)}");
            await tx.CommitAsync();
            return Results.Ok(new { id = sid, total });
        }).RequirePerm(Perm.DmsManage);

        g.MapDelete("/npp-settlements/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var s = await SettlementAsync(conn, tx, companyId, id);
            if (s.Status != "draft") throw new ErpException("Bảng đối chiếu đã quyết toán — huỷ quyết toán trước.", 409);
            await conn.ExecuteAsync("delete from dms_npp_settlements where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "delete", "dms_npp_settlement", id, "");
            await tx.CommitAsync();
            return Results.NoContent();
        }).RequirePerm(Perm.DmsManage);

        // Quyết toán: chứng từ giảm giá hàng bán trừ trên hoá đơn bán của đơn vị cho nhà phân phối (ghi sổ, gắn hoá đơn — lên cùng hoá đơn điện tử), Nợ TK chọn.
        g.MapPost("/npp-settlements/{id:int}/settle", async (HttpContext ctx, Db db, TradeService trade, int id, DmsNppSettleInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            if (!ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Cần quyền ghi sổ chứng từ để lập chứng từ giảm giá trừ trên hoá đơn.", 403);
            var account = DmsStore.Clean(i.Account, 20, "Tài khoản") ?? throw new ErpException("Chọn TK ghi Nợ khoản hỗ trợ.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var s = await SettlementAsync(conn, tx, companyId, id);
            if (s.Status != "draft") throw new ErpException("Bảng đối chiếu đã quyết toán.", 409);
            if (!await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from accounts a where a.company_id = @companyId and a.code = @account and a.is_active
                                  and not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code))
                    """, new { companyId, account }, tx))
                throw new ErpException($"TK {account} không có trong hệ thống tài khoản hoặc không phải TK chi tiết đang dùng.");
            var d = await NppAsync(ctx, conn, tx, s.DistributorId, true);
            var desc = $"Hỗ trợ nhà phân phối kỳ {s.PeriodFrom:dd'/'MM'/'yyyy} – {s.PeriodTo:dd'/'MM'/'yyyy}";
            var (vid, doc) = await DmsDisplayEndpoints.AllowanceAsync(conn, tx, trade, companyId, userId, d.PartnerId, i.InvoiceId, s.PeriodFrom, s.Total, account, desc,
                "kỳ đối chiếu", "nhà phân phối");
            await conn.ExecuteAsync("update dms_npp_settlements set status = 'done', account = @account, invoice_id = @InvoiceId, voucher_id = @vid, done_by = @userId, done_at = now() where id = @id",
                new { id, account, i.InvoiceId, vid, userId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "settle", "dms_npp_settlement", id, $"{d.Name}: {doc}");
            await tx.CommitAsync();
            return Results.Ok(new { voucher_id = vid, doc });
        }).RequirePerm(Perm.DmsManage);

        g.MapPost("/npp-settlements/{id:int}/undo", async (HttpContext ctx, Db db, int id) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            if (!ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Cần quyền ghi sổ chứng từ để huỷ chứng từ giảm giá.", 403);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var s = await SettlementAsync(conn, tx, companyId, id);
            if (s.Status != "done") throw new ErpException("Bảng đối chiếu chưa quyết toán.", 409);
            if (s.VoucherId is long vid)
            {
                if (s.InvoiceId is long hid && await conn.ExecuteScalarAsync<string?>("""
                        select v.voucher_no from einvoices e join vouchers v on v.id = @hid
                        where (e.voucher_id = @hid or e.id in (select einvoice_id from einvoice_vouchers where voucher_id = @hid)) and e.status not in ('cancelled', 'replaced') limit 1
                        """, new { hid }, tx) is { } no)
                    throw new ErpException($"Hoá đơn bán {no} đã lập hoá đơn điện tử có dòng hỗ trợ — huỷ / xoá hoá đơn điện tử đó trước khi huỷ quyết toán.", 409);
                var date = await conn.ExecuteScalarAsync<DateTime>("select posting_date::timestamp from vouchers where id = @vid", new { vid }, tx);
                await VoucherService.EnsurePeriodOpen(conn, tx, companyId, date);
                await EInvoiceService.EnsureVoucherEditable(conn, tx, vid, forDelete: true);
                await conn.ExecuteAsync("update dms_npp_settlements set voucher_id = null where id = @id", new { id }, tx);
                await TradeService.DeleteInTxAsync(conn, tx, companyId, vid);
            }
            await conn.ExecuteAsync("update dms_npp_settlements set status = 'draft', invoice_id = null, done_by = null, done_at = null where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "unsettle", "dms_npp_settlement", id, "");
            await tx.CommitAsync();
            return Results.NoContent();
        }).RequirePerm(Perm.DmsManage);
    }

    // ---------------------------------------------------------------- dùng chung

    private sealed class DistRow
    {
        public int Id { get; set; }
        public int PartnerId { get; set; }
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public int SafetyDays { get; set; }
        public int SalesDays { get; set; }
        public string? Note { get; set; }
        public bool IsActive { get; set; }
        public int OpenOrders { get; set; }
        public bool Used { get; set; }
    }

    internal sealed class Npp
    {
        public int Id { get; set; }
        public int PartnerId { get; set; }
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public int SafetyDays { get; set; }
        public int SalesDays { get; set; }
        public bool IsActive { get; set; }
    }

    private sealed class NLine
    {
        public int Id { get; set; }
        public int ItemId { get; set; }
        public decimal Quantity { get; set; }
        public decimal Amount { get; set; }
        public decimal Discount { get; set; }
        public decimal Vat { get; set; }
    }

    private sealed class ItemRow
    {
        public int ItemId { get; set; }
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public string Unit { get; set; } = "";
        public decimal SellInQty { get; set; }
        public decimal SellIn { get; set; }
        public decimal Opening { get; set; }
        public decimal Received { get; set; }
        public decimal Returned { get; set; }
        public decimal Sold { get; set; }
        public decimal Gift { get; set; }
        public decimal SellOut { get; set; }
        public decimal CountDiff { get; set; }
        public decimal Closing { get; set; }
    }

    private sealed class SLine
    {
        public int LineId { get; set; }
        public int ItemId { get; set; }
        public decimal Quantity { get; set; }
        public decimal? Delivered { get; set; }
        public decimal Discount { get; set; }
        public bool Gift { get; set; }
        public int? PromotionId { get; set; }
        public string OrderNo { get; set; } = "";
    }

    private sealed class Settle
    {
        public int DistributorId { get; set; }
        public DateTime PeriodFrom { get; set; }
        public DateTime PeriodTo { get; set; }
        public string Status { get; set; } = "";
        public decimal Total { get; set; }
        public long? InvoiceId { get; set; }
        public long? VoucherId { get; set; }
    }

    /// <summary>
    /// Nhà phân phối được thao tác: người của nhà phân phối → chính nhà phân phối mình; người văn phòng (xem bán hàng hiện trường) → nhà phân phối chọn, trong khu vực
    /// mình phụ trách; thao tác thay nhà phân phối cần quyền thiết lập.
    /// </summary>
    internal static async Task<Npp> NppAsync(HttpContext ctx, NpgsqlConnection conn, NpgsqlTransaction? tx, int? distributorId, bool write)
    {
        var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
        var own = await conn.ExecuteScalarAsync<int?>("select distributor_id from dms_distributor_users where company_id = @companyId and user_id = @userId", new { companyId, userId }, tx);
        int id;
        if (own is int o)
        {
            if (distributorId is int x && x != o) throw new ErpException("Bạn chỉ xem được dữ liệu của nhà phân phối mình.", 403);
            id = o;
        }
        else
        {
            if (!ctx.User.HasPerm(Perm.DmsView)) throw new ErpException("Tài khoản chưa được gán nhà phân phối nào — liên hệ đơn vị.", 403);
            if (write && !ctx.User.HasPerm(Perm.DmsManage)) throw new ErpException("Cần quyền thiết lập bán hàng hiện trường để thao tác thay nhà phân phối.", 403);
            id = distributorId ?? throw new ErpException("Chọn nhà phân phối.");
        }
        var d = await conn.QuerySingleOrDefaultAsync<Npp>($"""
            select d.id as "Id", d.partner_id as "PartnerId", p.code as "Code", p.name as "Name", d.safety_days as "SafetyDays", d.sales_days as "SalesDays", d.is_active as "IsActive"
            from dms_distributors d join partners p on p.id = d.partner_id where d.id = @id and d.company_id = @companyId {(write ? "for update of d" : "")}
            """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy nhà phân phối.", 404);
        if (own is null && await DmsStore.VisibleAreasAsync(ctx, conn, tx) is { } areas
            && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_distributor_areas where distributor_id = @id and area_id = any(@areas))", new { id, areas }, tx))
            throw new ErpException("Nhà phân phối không thuộc khu vực bạn phụ trách.", 403);
        if (write && !d.IsActive) throw new ErpException($"Nhà phân phối {d.Name} đã ngừng hoạt động.", 409);
        return d;
    }

    private static async Task<(int DistributorId, string No, string Status, DateTime OrderDate)> OrderAsync(HttpContext ctx, NpgsqlConnection conn, NpgsqlTransaction tx, int id)
    {
        var o = await conn.QuerySingleOrDefaultAsync<(int DistributorId, string No, string Status, DateTime OrderDate)?>("""
            select distributor_id, order_no, status, order_date::timestamp from dms_npp_orders where id = @id and company_id = @c for update
            """, new { id, c = ctx.CompanyId() }, tx) ?? throw new ErpException("Không tìm thấy đơn.", 404);
        await NppAsync(ctx, conn, tx, o.DistributorId, true);
        return o;
    }

    private static async Task EnsureNotSettledAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int orderId, string no)
    {
        if (await conn.ExecuteScalarAsync<string?>("""
                select to_char(s.period_from, 'DD/MM/YYYY') || ' – ' || to_char(s.period_to, 'DD/MM/YYYY') from dms_npp_settlement_lines x
                join dms_npp_order_lines l on l.id = x.npp_order_line_id join dms_npp_settlements s on s.id = x.settlement_id where l.order_id = @orderId limit 1
                """, new { orderId }, tx) is { } st)
            throw new ErpException($"Khuyến mại của đơn {no} đã vào bảng đối chiếu hỗ trợ kỳ {st} — xoá / huỷ bảng đối chiếu trước.", 409);
    }

    private static async Task<Settle> SettlementAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int id)
        => await conn.QuerySingleOrDefaultAsync<Settle>("""
               select distributor_id as "DistributorId", period_from::timestamp as "PeriodFrom", period_to::timestamp as "PeriodTo", status as "Status", total_amount as "Total",
                      invoice_id as "InvoiceId", voucher_id as "VoucherId"
               from dms_npp_settlements where id = @id and company_id = @companyId for update
               """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy bảng đối chiếu.", 404);

    private static Task LineAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int sid, string kind, int? lineId, int? rewardId, int? itemId, decimal? qty, decimal? price,
        decimal amount, int? promotionId, string note)
        => conn.ExecuteAsync("""
               insert into dms_npp_settlement_lines(settlement_id, kind, npp_order_line_id, reward_id, item_id, quantity, unit_price, amount, promotion_id, note)
               values (@sid, @kind, @lineId, @rewardId, @itemId, @qty, @price, @amount, @promotionId, @note)
               """, new { sid, kind, lineId, rewardId, itemId, qty, price, amount, promotionId, note }, tx);

    /// <summary>Giá bán của đơn vị cho nhà phân phối (bảng giá của nhà phân phối / theo đối tượng / chung, không có thì giá bán của mặt hàng) — tính giá trị hàng tặng.</summary>
    private static async Task<Dictionary<int, decimal>> NppPricesAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int partnerId, DateTime date, List<int> items)
    {
        if (items.Count == 0) return [];
        var active = (await conn.QueryAsync<int>("select id from items where id = any(@ids) and is_active", new { ids = items.ToArray() }, tx)).ToHashSet();
        var result = (await conn.QueryAsync<(int Id, decimal? Price)>("select id, sale_price from items where id = any(@ids)", new { ids = items.ToArray() }, tx))
            .ToDictionary(x => x.Id, x => x.Price ?? 0);
        var ask = items.Where(active.Contains).Select(x => new DmsLineInput(x, 1)).ToList();
        if (ask.Count > 0)
            foreach (var l in (await DmsStore.PriceAsync(conn, null, companyId, partnerId, date, ask)).Lines.Where(l => !l.Gift))
                result[l.ItemId] = l.UnitPrice;
        return result;
    }

    private static async Task<List<object>> SuggestAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, Npp d)
    {
        var today = WmsStore.Today();
        var rows = (await conn.QueryAsync<(int ItemId, string Code, string Name, string Unit, decimal Stock, decimal Sold, decimal OnWay)>("""
            with st as (select item_id, sum(quantity) as stock, -sum(quantity) filter (where kind = 'sale' and move_date > @today::date - @SalesDays) as sold
                        from dms_npp_stock where distributor_id = @Id and move_date <= @today::date group by item_id),
                 way as (select t.item_id, sum(t.quantity) as qty from vouchers v join trade_lines t on t.voucher_id = v.id
                         where v.company_id = @companyId and v.partner_id = @PartnerId and v.voucher_type = 'HD' and v.status = 'posted' and v.voucher_date >= @today::date - 60
                           and not exists(select 1 from dms_npp_receipts r where r.voucher_id = v.id) group by t.item_id
                         union all
                         select l.item_id, sum(greatest(l.quantity - coalesce((select sum(t.quantity) from trade_lines t join vouchers x on x.id = t.voucher_id
                                                                               where t.order_line_id = l.id and x.voucher_type = 'HD'), 0), 0))
                         from orders o join order_lines l on l.order_id = o.id
                         where o.company_id = @companyId and o.partner_id = @PartnerId and o.kind = 'SO' and o.status in ('draft', 'open') group by l.item_id)
            select i.id, i.code, i.name, i.unit, coalesce(st.stock, 0), coalesce(st.sold, 0), coalesce((select sum(qty) from way where way.item_id = i.id), 0)
            from items i left join st on st.item_id = i.id
            where i.company_id = @companyId and i.item_type <> 'service' and (st.item_id is not null or exists(select 1 from way where way.item_id = i.id))
            order by i.code
            """, new { companyId, d.Id, d.PartnerId, d.SalesDays, today }, tx)).ToList();
        return rows.Select(r => (object)new
        {
            item_id = r.ItemId, code = r.Code, name = r.Name, unit = r.Unit, stock = r.Stock, sold = r.Sold, on_way = r.OnWay,
            per_day = decimal.Round(r.Sold / d.SalesDays, 3), days_left = r.Sold > 0 ? decimal.Round(r.Stock / (r.Sold / d.SalesDays), 1) : (decimal?)null,
            suggest = DmsRules.NppSuggest(r.Sold, d.SalesDays, d.SafetyDays, r.Stock, r.OnWay),
        }).ToList();
    }

    private static async Task<bool> UsedAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int id)
        => await conn.ExecuteScalarAsync<bool>("""
               select exists(select 1 from dms_npp_orders where distributor_id = @id) or exists(select 1 from dms_npp_receipts where distributor_id = @id)
                   or exists(select 1 from dms_npp_counts where distributor_id = @id) or exists(select 1 from dms_npp_settlements where distributor_id = @id)
                   or exists(select 1 from dms_display_rewards where distributor_id = @id)
               """, new { id }, tx);

    private static async Task<int> SaveDistributorAsync(HttpContext ctx, Db db, int? id, DmsDistributorInput i)
    {
        var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
        if (i.SafetyDays is < 0 or > 90) throw new ErpException("Số ngày tồn an toàn từ 0 đến 90.");
        if (i.SalesDays is < 7 or > 180) throw new ErpException("Số ngày tính bán bình quân từ 7 đến 180.");
        var areaIds = (i.AreaIds ?? []).Distinct().ToArray();
        var userIds = (i.UserIds ?? []).Distinct().ToArray();
        if (areaIds.Length > 200 || userIds.Length > 100) throw new ErpException("Quá nhiều khu vực / người dùng.");
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var p = await conn.QuerySingleOrDefaultAsync<(string Name, bool IsCustomer, bool IsActive)?>("select name, is_customer, is_active from partners where id = @PartnerId and company_id = @companyId",
            new { i.PartnerId, companyId }, tx) ?? throw new ErpException("Chọn khách hàng là nhà phân phối.");
        if (!p.IsCustomer) throw new ErpException($"{p.Name} không phải khách hàng — đánh dấu khách hàng ở danh mục đối tượng trước.");
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_outlets where partner_id = @PartnerId)", new { i.PartnerId }, tx))
            throw new ErpException($"{p.Name} đang là điểm bán — nhà phân phối không đồng thời là điểm bán.");
        if (id is int x)
        {
            var old = await conn.ExecuteScalarAsync<int?>("select partner_id from dms_distributors where id = @x and company_id = @companyId for update", new { x, companyId }, tx)
                      ?? throw new ErpException("Không tìm thấy nhà phân phối.", 404);
            if (old != i.PartnerId && await UsedAsync(conn, tx, x)) throw new ErpException("Nhà phân phối đã có dữ liệu — không đổi khách hàng được.", 409);
        }
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_distributors where company_id = @companyId and partner_id = @PartnerId and id <> coalesce(@id, 0))",
                new { companyId, i.PartnerId, id }, tx))
            throw new ErpException($"{p.Name} đã là nhà phân phối.", 409);
        if (await conn.ExecuteScalarAsync<int>("select count(*)::int from dms_areas where company_id = @companyId and id = any(@areaIds)", new { companyId, areaIds }, tx) != areaIds.Length)
            throw new ErpException("Khu vực không thuộc đơn vị.");
        if (await conn.ExecuteScalarAsync<string?>("""
                select a.code || ' (' || p.name || ')' from dms_distributor_areas x join dms_areas a on a.id = x.area_id join dms_distributors d on d.id = x.distributor_id
                join partners p on p.id = d.partner_id where x.area_id = any(@areaIds) and x.distributor_id <> coalesce(@id, 0) limit 1
                """, new { areaIds, id }, tx) is { } taken)
            throw new ErpException($"Khu vực {taken} đã giao cho nhà phân phối khác — mỗi khu vực một nhà phân phối.", 409);
        foreach (var u in userIds)
        {
            await DmsEndpoints.EnsureUserAsync(conn, tx, companyId, u, "Người của nhà phân phối");
            if (await conn.ExecuteScalarAsync<string?>("""
                    select p.name from dms_distributor_users x join dms_distributors d on d.id = x.distributor_id join partners p on p.id = d.partner_id
                    where x.company_id = @companyId and x.user_id = @u and x.distributor_id <> coalesce(@id, 0)
                    """, new { companyId, u, id }, tx) is { } other)
                throw new ErpException($"Người dùng đã thuộc nhà phân phối {other}.", 409);
            if (await conn.ExecuteScalarAsync<bool>("select is_admin from users where id = @u", new { u }, tx))
                throw new ErpException("Không gán quản trị hệ thống làm người của nhà phân phối.");
        }
        var note = DmsStore.Clean(i.Note, 500, "Ghi chú");
        var did = id ?? 0;
        if (id is null)
            did = await conn.ExecuteScalarAsync<int>("""
                insert into dms_distributors(company_id, partner_id, safety_days, sales_days, note, is_active) values (@companyId, @PartnerId, @SafetyDays, @SalesDays, @note, @IsActive) returning id
                """, new { companyId, i.PartnerId, i.SafetyDays, i.SalesDays, note, i.IsActive }, tx);
        else
            await conn.ExecuteAsync("update dms_distributors set partner_id = @PartnerId, safety_days = @SafetyDays, sales_days = @SalesDays, note = @note, is_active = @IsActive where id = @did",
                new { did, i.PartnerId, i.SafetyDays, i.SalesDays, note, i.IsActive }, tx);
        await conn.ExecuteAsync("delete from dms_distributor_areas where distributor_id = @did and area_id <> all(@areaIds)", new { did, areaIds }, tx);
        await conn.ExecuteAsync("insert into dms_distributor_areas(distributor_id, area_id) select @did, unnest(@areaIds) on conflict do nothing", new { did, areaIds }, tx);
        await conn.ExecuteAsync("delete from dms_distributor_users where distributor_id = @did and user_id <> all(@userIds)", new { did, userIds }, tx);
        await conn.ExecuteAsync("insert into dms_distributor_users(company_id, user_id, distributor_id) select @companyId, unnest(@userIds), @did on conflict do nothing",
            new { companyId, did, userIds }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, id is null ? "create" : "update", "dms_distributor", did, p.Name);
        await tx.CommitAsync();
        return did;
    }
}
