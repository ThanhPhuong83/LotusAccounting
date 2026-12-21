using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="At">Giờ điện thoại lúc bấm (thao tác chờ gửi khi mất mạng); sai lệch quá thì lấy giờ máy chủ.</param>
public sealed record DmsCheckinInput(Guid ClientId, int PartnerId, decimal? Lat, decimal? Lng, int? Accuracy, DateTimeOffset? At);
public sealed record DmsCheckoutInput(decimal? Lat, decimal? Lng, DateTimeOffset? At, int? ReasonId, string? Note);
public sealed record DmsStockLine(int ItemId, decimal Quantity);
public sealed record DmsStockInput(List<DmsStockLine>? Lines);
public sealed record DmsPhotoInput(Guid ClientId, string? FileName, string? Data);
public sealed record DmsQuoteInput(int PartnerId, List<DmsLineInput>? Lines);
public sealed record DmsOrderInput(Guid ClientId, List<DmsLineInput>? Lines, DateTime? DeliveryDate, string? Note);
public sealed record DmsCollectInput(Guid ClientId, decimal Amount, string? Note);
public sealed record DmsCoordsInput(Guid ClientId, decimal Lat, decimal Lng, string? Note);
public sealed record DmsAnswerInput(int QuestionId, string? Text, decimal? Number, List<string>? Choices, Guid? PhotoClientId);
public sealed record DmsSurveyAnswerInput(Guid ClientId, int SurveyId, List<DmsAnswerInput>? Answers);
public sealed record DmsReturnLineInput(int ItemId, decimal Quantity, string? LotNo, string? Reason);
public sealed record DmsReturnInput(Guid ClientId, string? Note, List<DmsReturnLineInput>? Lines);
public sealed record DmsNewOutletInput(Guid ClientId, string? Name, string? OwnerName, string? Phone, string? Address, string? TaxCode, int? OutletTypeId,
    int RouteId, int? Weekday, decimal? Lat, decimal? Lng, string? Note);

/// <summary>
/// Bán hàng hiện trường trên điện thoại (310, /#/ban): tài khoản người dùng của nhân viên (quyền dms.field), chỉ điểm bán trong tuyến của mình.
/// Mọi thao tác ghi có mã thao tác của điện thoại (client_id) — gửi lại khi mất mạng không ghi trùng; lần ghé được gọi theo mã của lần vào điểm.
/// </summary>
public static class DmsFieldEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/dms/field").RequireAuthorization().CompanyScope();

        g.MapGet("/me", async (HttpContext ctx, Db db) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            var s = await DmsStore.SettingsAsync(conn, null, companyId);
            var today = WmsStore.Today();
            return Results.Ok(new
            {
                user = new { id = userId, name = await DmsStore.UserNameAsync(conn, null, userId) },
                company = await conn.ExecuteScalarAsync<string>("select name from companies where id = @companyId", new { companyId }),
                today,
                settings = new
                {
                    checkin_radius_m = s.CheckinRadiusM, radius_block = s.RadiusBlock, photo_required = s.PhotoRequired,
                    work_from = s.WorkFrom.ToString(@"hh\:mm"), work_to = s.WorkTo.ToString(@"hh\:mm"), delivery_days = s.DeliveryDays,
                    price_request = s.PriceRequest, price_tolerance = s.PriceTolerance,
                },
                routes = await conn.QueryAsync("""
                    select r.id, r.code, r.name, a.name as area_name, (select count(distinct partner_id) from dms_route_outlets x where x.route_id = r.id)::int as outlets
                    from dms_routes r left join dms_areas a on a.id = r.area_id
                    where r.company_id = @companyId and r.user_id = @userId and r.is_active order by r.code
                    """, new { companyId, userId }),
                reasons = await conn.QueryAsync("select id, code, name from dms_reasons where company_id = @companyId and kind = 'no_order' and is_active order by code", new { companyId }),
                outlet_types = await conn.QueryAsync("select id, code, name from dms_outlet_types where company_id = @companyId and is_active order by code", new { companyId }),
                open_visit = await conn.QuerySingleOrDefaultAsync("""
                    select v.client_id, v.partner_id, p.name as partner_name, v.checkin_at, coalesce(v.order_id, v.npp_order_id) as order_id from dms_visits v join partners p on p.id = v.partner_id
                    where v.company_id = @companyId and v.user_id = @userId and v.checkout_at is null
                    """, new { companyId, userId }),
                cash_holding = await conn.ExecuteScalarAsync<decimal>("""
                    select coalesce(sum(c.amount), 0) from dms_collections c join vouchers x on x.id = c.voucher_id
                    where c.company_id = @companyId and c.user_id = @userId and x.status = 'draft'
                    """, new { companyId, userId }),
                // Giá đề nghị vừa được duyệt / từ chối (3 ngày) — điện thoại báo cho nhân viên đến khi bấm đã xem.
                price_news = await conn.QueryAsync("""
                    select q.id, p.name, q.status, q.decision_note, o.order_no from dms_price_requests q join partners p on p.id = q.partner_id join orders o on o.id = q.order_id
                    where q.company_id = @companyId and q.user_id = @userId and q.status in ('approved', 'rejected') and q.decided_at >= now() - interval '3 days' order by q.decided_at desc limit 20
                    """, new { companyId, userId }),
                pending_requests = await conn.ExecuteScalarAsync<int>(
                    "select count(*)::int from dms_outlet_requests where company_id = @companyId and user_id = @userId and status = 'pending'", new { companyId, userId }),
            });
        }).RequirePerm(Perm.DmsField);

        // Điểm phải ghé trong ngày theo lịch các tuyến của mình (thứ, tần suất, thứ tự) + lần ghé trong ngày (cả ngoài tuyến).
        g.MapGet("/today", async (HttpContext ctx, Db db, DateTime? date) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var day = (date ?? WmsStore.Today()).Date;
            await using var conn = await db.OpenAsync();
            var plan = (await conn.QueryAsync<(int RouteId, string RouteCode, int PartnerId, int Weekday, string Freq, int Seq)>("""
                select r.id, r.code, ro.partner_id, ro.weekday, ro.freq, ro.seq from dms_routes r join dms_route_outlets ro on ro.route_id = r.id
                join dms_outlets o on o.partner_id = ro.partner_id
                where r.company_id = @companyId and r.user_id = @userId and r.is_active and o.status = 'active'
                """, new { companyId, userId }))
                .Where(x => DmsRules.PlannedOn(day, x.Weekday, x.Freq))
                .GroupBy(x => x.PartnerId).Select(g => g.OrderBy(x => x.RouteCode).ThenBy(x => x.Seq).First()).ToList();
            var ids = plan.Select(x => x.PartnerId).ToArray();
            var visits = (await conn.QueryAsync("""
                select v.client_id, v.partner_id, v.checkin_at, v.checkout_at, v.result, v.in_route, v.off_site, o.order_no, o.total_amount, o.status as order_status, v.order_hold
                from dms_visits v left join dms_visit_orders o on o.visit_id = v.id
                where v.company_id = @companyId and v.user_id = @userId and v.visit_date = @day::date order by v.checkin_at
                """, new { companyId, userId, day })).ToList();
            var all = ids.Union(visits.Select(v => (int)v.partner_id)).ToArray();
            var outlets = (await conn.QueryAsync("""
                select p.id, p.code, p.name, p.address, p.phone, p.contact_person, o.lat, o.lng, t.name as outlet_type
                from partners p join dms_outlets o on o.partner_id = p.id left join dms_outlet_types t on t.id = o.outlet_type_id
                where p.company_id = @companyId and p.id = any(@all)
                """, new { companyId, all })).ToDictionary(x => (int)x.id);
            var rows = plan.OrderBy(x => x.RouteCode).ThenBy(x => x.Seq).Select(x => new { planned = true, route_code = x.RouteCode, seq = x.Seq, outlet = outlets.GetValueOrDefault(x.PartnerId),
                    visits = visits.Where(v => (int)v.partner_id == x.PartnerId).ToList() })
                .Concat(visits.Select(v => (int)v.partner_id).Distinct().Where(pid => !ids.Contains(pid)).Select(pid => new { planned = false, route_code = (string)"", seq = 0,
                    outlet = outlets.GetValueOrDefault(pid), visits = visits.Where(v => (int)v.partner_id == pid).ToList() }))
                .ToList();
            return Results.Ok(new
            {
                date = day, rows,
                planned = plan.Count, visited = plan.Count(x => visits.Any(v => (int)v.partner_id == x.PartnerId)),
                orders = visits.Count(v => v.order_no is not null), amount = visits.Where(v => v.total_amount is not null).Sum(v => (decimal)v.total_amount),
            });
        }).RequirePerm(Perm.DmsField);

        // Mọi điểm bán trong các tuyến của mình (ghé ngoài tuyến, lưu sẵn trên điện thoại).
        g.MapGet("/outlets", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select p.id, p.code, p.name, p.address, p.phone, o.lat, o.lng,
                       string_agg(distinct r.code || ' ' || ro.weekday, ', ') as schedule
                from dms_routes r join dms_route_outlets ro on ro.route_id = r.id join partners p on p.id = ro.partner_id join dms_outlets o on o.partner_id = p.id
                where r.company_id = @c and r.user_id = @u and r.is_active and o.status = 'active'
                group by p.id, o.lat, o.lng order by p.name limit 3000
                """, new { c = ctx.CompanyId(), u = ctx.UserId() }));
        }).RequirePerm(Perm.DmsField);

        g.MapGet("/outlets/{partnerId:int}", async (HttpContext ctx, Db db, int partnerId) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            if ((await DmsStore.MyRoutesForAsync(conn, null, companyId, userId, partnerId, WmsStore.Today())).Count == 0)
                throw new ErpException("Điểm bán không thuộc tuyến của bạn.", 403);
            var credit = await CreditEndpoints.StateAsync(conn, companyId, partnerId, 0, null);
            return Results.Ok(new
            {
                outlet = await conn.QuerySingleAsync("""
                    select p.id, p.code, p.name, p.address, p.phone, p.contact_person, p.tax_code, o.lat, o.lng, o.opening_hours, t.name as outlet_type, a.name as area_name
                    from partners p join dms_outlets o on o.partner_id = p.id left join dms_outlet_types t on t.id = o.outlet_type_id left join dms_areas a on a.id = o.area_id
                    where p.id = @partnerId
                    """, new { partnerId }),
                debt = new { balance = credit.Balance, overdue = credit.OverdueAmount, max_days_overdue = credit.MaxDaysOverdue, limit = credit.Limit },
                orders = await conn.QueryAsync("""
                    select * from (
                        select o.order_no, o.order_date, o.delivery_date, o.total_amount, o.status, o.created_at from orders o
                        where o.company_id = @companyId and o.kind = 'SO' and o.partner_id = @partnerId
                        union all
                        select n.order_no, n.order_date, n.delivery_date, coalesce(n.delivered_total, n.total_amount),
                               case n.status when 'cancelled' then 'cancelled' when 'delivered' then 'done' else 'open' end, n.created_at
                        from dms_npp_orders n where n.company_id = @companyId and n.partner_id = @partnerId) x
                    order by order_date desc, created_at desc limit 5
                    """, new { companyId, partnerId }),
                usual = await conn.QueryAsync("""
                    select i.id as item_id, i.code, i.name, i.unit, sum(o.quantity) as quantity, count(distinct (o.src, o.id))::int as orders
                    from (select 'SO' as src, o.id, l.item_id, l.quantity from orders o join order_lines l on l.order_id = o.id
                          where o.company_id = @companyId and o.kind = 'SO' and o.partner_id = @partnerId and o.status <> 'cancelled'
                            and o.order_date >= current_date - 90 and l.unit_price > 0
                          union all
                          select 'NPP', n.id, l.item_id, coalesce(l.delivered_qty, l.quantity) from dms_npp_orders n join dms_npp_order_lines l on l.order_id = n.id
                          where n.company_id = @companyId and n.partner_id = @partnerId and n.status <> 'cancelled' and n.order_date >= current_date - 90 and not l.gift) o
                    join items i on i.id = o.item_id
                    group by i.id order by count(distinct (o.src, o.id)) desc, sum(o.quantity) desc limit 10
                    """, new { companyId, partnerId }),
                // Đề nghị giá (317): theo tuỳ chọn đơn vị; điểm bán của nhà phân phối theo giá quy định.
                can_ask_price = (await DmsStore.SettingsAsync(conn, null, companyId)).PriceRequest && await DmsStore.DistributorForAsync(conn, null, partnerId) is null,
                // Tồn chuẩn (316): mức riêng của điểm bán, không có thì mức của loại điểm bán; 0 = không cần mặt hàng đó.
                par = (await DmsParEndpoints.RowsAsync(conn, null, companyId, null, partnerId, activeOnly: true)).Select(x => new { item_id = x.ItemId, x.Code, x.Name, x.Unit, qty = x.OwnPar ?? x.TypePar ?? 0 })
                    .Where(x => x.qty > 0),
                photos = await conn.QueryAsync("select id, uploaded_at from attachments where dms_outlet_id = @partnerId and content_type like 'image/%' order by uploaded_at desc, id desc limit 6",
                    new { partnerId }),
                last_visits = await conn.QueryAsync("""
                    select v.visit_date, v.result, r.name as reason, coalesce(nullif(u.full_name, ''), u.username) as user_name
                    from dms_visits v left join dms_reasons r on r.id = v.reason_id join users u on u.id = v.user_id
                    where v.partner_id = @partnerId order by v.checkin_at desc limit 5
                    """, new { partnerId }),
            });
        }).RequirePerm(Perm.DmsField);

        // Ảnh mặt tiền (315): nhân viên chỉ mở được ảnh của điểm bán thuộc tuyến mình (không cần quyền xem tệp của văn phòng).
        g.MapGet("/outlets/{partnerId:int}/photos/{id:long}", async (HttpContext ctx, Db db, AttachmentStore store, int partnerId, long id) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            if ((await DmsStore.MyRoutesForAsync(conn, null, companyId, userId, partnerId, WmsStore.Today())).Count == 0)
                throw new ErpException("Điểm bán không thuộc tuyến của bạn.", 403);
            var f = await conn.QuerySingleOrDefaultAsync<(string? Type, string Storage, string Sha)>(
                "select content_type, storage, sha256 from attachments where id = @id and company_id = @companyId and dms_outlet_id = @partnerId and content_type like 'image/%'",
                new { id, companyId, partnerId });
            if (f.Type is null) throw new ErpException("Không tìm thấy ảnh.", 404);
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.File(await store.ReadAsync(conn, id, companyId, f.Storage, f.Sha), f.Type);
        }).RequirePerm(Perm.DmsField);

        // Danh mục hàng bán kèm giá chung (tạm tính khi mất mạng — giá chốt tính lại ở máy chủ theo khách khi đặt).
        g.MapGet("/catalog", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var items = (await conn.QueryAsync("""
                select i.id, i.code, i.name, i.unit, i.barcode, i.vat_rate,
                       coalesce((select x.price from price_list_items x join price_lists l on l.id = x.price_list_id
                                 where l.company_id = @companyId and l.is_active and l.side = 'sale' and l.currency = 'VND' and l.partner_id is null and x.min_qty = 0
                                   and (l.valid_from is null or l.valid_from <= current_date) and (l.valid_to is null or l.valid_to >= current_date) and x.item_id = i.id
                                 order by l.valid_from desc nulls last limit 1), i.sale_price, 0) as price,
                       coalesce((select json_agg(json_build_object('unit', u.unit, 'factor', u.factor) order by u.factor) from item_units u where u.item_id = i.id), '[]')::text as units
                from items i where i.company_id = @companyId and i.is_active and i.item_type in ('goods', 'finished') order by i.code limit 5000
                """, new { companyId })).ToList();
            // Cột json Dapper đọc thành chuỗi — trả mảng đơn vị tính thật.
            foreach (IDictionary<string, object?> r in items)
                r["units"] = System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>((string?)r["units"] ?? "[]");
            return Results.Ok(items);
        }).RequirePerm(Perm.DmsField);

        // Tính đơn trước khi đặt: giá theo bảng giá của khách, khuyến mại, hàng tặng, thuế.
        g.MapPost("/quote", async (HttpContext ctx, Db db, DmsQuoteInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            if ((await DmsStore.MyRoutesForAsync(conn, null, companyId, userId, i.PartnerId, WmsStore.Today())).Count == 0)
                throw new ErpException("Điểm bán không thuộc tuyến của bạn.", 403);
            var p = await DmsStore.PriceAsync(conn, null, companyId, i.PartnerId, WmsStore.Today(), i.Lines ?? []);
            return Results.Ok(Shape(p));
        }).RequirePerm(Perm.DmsField);

        // ---------------- vào điểm
        g.MapPost("/checkin", async (HttpContext ctx, Db db, DmsCheckinInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var done = await conn.QuerySingleOrDefaultAsync("select client_id, distance_m, off_site, first_location, in_route from dms_visits where client_id = @c and company_id = @companyId and user_id = @userId",
                new { c = i.ClientId, companyId, userId }, tx);
            if (done is not null) return Results.Ok(done);
            var s = await DmsStore.SettingsAsync(conn, tx, companyId);
            var at = DmsRules.ActionTime(i.At, DateTimeOffset.UtcNow);
            var local = ShopfloorStore.Vn(at.UtcDateTime);
            var day = local.Date;
            var routes = await DmsStore.MyRoutesForAsync(conn, tx, companyId, userId, i.PartnerId, day);
            if (routes.Count == 0) throw new ErpException("Điểm bán không thuộc tuyến của bạn.", 403);
            var open = await conn.QuerySingleOrDefaultAsync<string?>("""
                select p.name from dms_visits v join partners p on p.id = v.partner_id where v.company_id = @companyId and v.user_id = @userId and v.checkout_at is null
                """, new { companyId, userId }, tx);
            if (open is not null) throw new ErpException($"Bạn đang ở điểm {open} — ra điểm trước khi vào điểm khác.", 409);
            var outlet = await conn.QuerySingleAsync<(decimal? Lat, decimal? Lng, string Status)>("select lat, lng, status from dms_outlets where partner_id = @p for update",
                new { p = i.PartnerId }, tx);
            if (outlet.Status != "active") throw new ErpException("Điểm bán đã ngừng.", 409);
            var offHours = !DmsRules.InWorkHours(local, s.WorkFrom, s.WorkTo);
            // Ngoài giờ làm không lấy vị trí (Luật Bảo vệ dữ liệu cá nhân): bỏ toạ độ điện thoại gửi lên.
            var lat = offHours ? null : DmsRules.Coord(i.Lat, -90, 90, "Vĩ độ");
            var lng = offHours ? null : DmsRules.Coord(i.Lng, -180, 180, "Kinh độ");
            if (lat is null != lng is null) throw new ErpException("Vị trí thiếu kinh độ hoặc vĩ độ.");
            var c = DmsRules.EvaluateCheckin(outlet.Lat, outlet.Lng, lat, lng, s.CheckinRadiusM, s.RadiusBlock);
            if (c.Error is not null) throw new ErpException(c.Error, 409);
            if (c.FirstLocation)
                await conn.ExecuteAsync("update dms_outlets set lat = @lat, lng = @lng where partner_id = @p", new { lat, lng, p = i.PartnerId }, tx);
            var route = routes[0];
            await conn.ExecuteAsync("""
                insert into dms_visits(company_id, client_id, user_id, route_id, partner_id, visit_date, in_route, off_hours, checkin_at, checkin_lat, checkin_lng, checkin_accuracy,
                    distance_m, off_site, first_location)
                values (@companyId, @ClientId, @userId, @RouteId, @PartnerId, @day::date, @Planned, @offHours, @at, @lat, @lng, @acc, @DistanceM, @OffSite, @FirstLocation)
                """, new { companyId, i.ClientId, userId, route.RouteId, i.PartnerId, day, route.Planned, offHours, at, lat, lng,
                    acc = i.Accuracy is int a && a >= 0 ? Math.Min(a, 100_000) : (int?)null, c.DistanceM, c.OffSite, c.FirstLocation }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { client_id = i.ClientId, distance_m = c.DistanceM, off_site = c.OffSite, first_location = c.FirstLocation, in_route = route.Planned, off_hours = offHours });
        }).RequirePerm(Perm.DmsField);

        // Hàng còn trên kệ (thay toàn bộ danh sách của lần ghé).
        g.MapPost("/visits/{cid:guid}/stock", async (HttpContext ctx, Db db, Guid cid, DmsStockInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var lines = i.Lines ?? [];
            if (lines.Count > 300) throw new ErpException("Tối đa 300 mặt hàng.");
            if (lines.Any(l => l.Quantity < 0 || decimal.Round(l.Quantity, 3) != l.Quantity)) throw new ErpException("Số lượng trên kệ không âm, tối đa 3 số lẻ.");
            if (lines.GroupBy(l => l.ItemId).Any(x => x.Count() > 1)) throw new ErpException("Mặt hàng lặp lại.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var v = await DmsStore.MyVisitAsync(conn, tx, companyId, userId, cid);
            var ids = lines.Select(l => l.ItemId).ToArray();
            if (await conn.ExecuteScalarAsync<int>("select count(*)::int from items where company_id = @companyId and id = any(@ids)", new { companyId, ids }, tx) != ids.Length)
                throw new ErpException("Mặt hàng không thuộc đơn vị.");
            await conn.ExecuteAsync("delete from dms_visit_stock where visit_id = @Id", new { v.Id }, tx);
            var par = (await DmsParEndpoints.RowsAsync(conn, tx, companyId, null, v.PartnerId, activeOnly: false)).ToDictionary(x => x.ItemId, x => x.OwnPar ?? x.TypePar);
            foreach (var l in lines)
                await conn.ExecuteAsync("insert into dms_visit_stock(visit_id, item_id, quantity, par_qty) values (@Id, @ItemId, @Quantity, @Par)",
                    new { v.Id, l.ItemId, l.Quantity, Par = par.GetValueOrDefault(l.ItemId) }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { lines = lines.Count });
        }).RequirePerm(Perm.DmsField);

        g.MapPost("/visits/{cid:guid}/photos", async (HttpContext ctx, Db db, AttachmentStore store, Guid cid, DmsPhotoInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var v = await DmsStore.MyVisitAsync(conn, tx, companyId, userId, cid);
            var id = await DmsStore.SavePhotoAsync(conn, tx, store, companyId, userId, "dms_visit_id", v.Id, i.ClientId, i.FileName, i.Data);
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.DmsField);

        // Ảnh mặt tiền của điểm bán (315), chụp khi đang ở điểm: thuộc điểm bán, không tính là ảnh của lần ghé.
        g.MapPost("/visits/{cid:guid}/outlet-photo", async (HttpContext ctx, Db db, AttachmentStore store, Guid cid, DmsPhotoInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var v = await DmsStore.MyVisitAsync(conn, tx, companyId, userId, cid);
            await conn.ExecuteAsync("select 1 from dms_outlets where partner_id = @PartnerId for update", new { v.PartnerId }, tx);
            var id = await DmsStore.SavePhotoAsync(conn, tx, store, companyId, userId, "dms_outlet_id", v.PartnerId, i.ClientId, i.FileName, i.Data);
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.DmsField);

        // Đặt hàng tại điểm bán: một đơn mỗi lần ghé.
        g.MapPost("/visits/{cid:guid}/order", async (HttpContext ctx, Db db, ILoggerFactory logs, Guid cid, DmsOrderInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var v = await DmsStore.MyVisitAsync(conn, tx, companyId, userId, cid);
            if (v.NppOrderId is int nppExisting)
            {
                var o = await conn.QuerySingleAsync("""
                    select n.id as order_id, n.order_no, n.total_amount as total, 'open' as status, null::text as hold, p.name as distributor
                    from dms_npp_orders n join dms_distributors d on d.id = n.distributor_id join partners p on p.id = d.partner_id where n.id = @nppExisting
                    """, new { nppExisting }, tx);
                if (v.OrderClientId == i.ClientId) return Results.Ok(o);
                throw new ErpException($"Lần ghé này đã có đơn {o.order_no} — ghé lần khác để đặt thêm.", 409);
            }
            if (v.OrderId is int existing)
            {
                var o = await conn.QuerySingleAsync("select o.id as order_id, o.order_no, o.total_amount as total, o.status, v.order_hold as hold from orders o join dms_visits v on v.order_id = o.id where o.id = @existing",
                    new { existing }, tx);
                if (v.OrderClientId == i.ClientId) return Results.Ok(o);
                throw new ErpException($"Lần ghé này đã có đơn {o.order_no} — sửa đơn ở văn phòng hoặc ghé lần khác.", 409);
            }
            if (v.CheckoutAt is not null) throw new ErpException("Lần ghé đã kết thúc — vào điểm lại để đặt hàng.", 409);
            var s = await DmsStore.SettingsAsync(conn, tx, companyId);
            // Điểm bán thuộc nhà phân phối (314): đơn thứ cấp gửi nhà phân phối giao, không phải đơn bán của đơn vị.
            if (await DmsStore.DistributorForAsync(conn, tx, v.PartnerId) is { } npp)
            {
                // Nhà phân phối bán theo giá đơn vị quy định: đơn vị không duyệt thay giá bán của nhà phân phối.
                if ((i.Lines ?? []).Any(l => l.Price is not null))
                    throw new ErpException($"Điểm bán thuộc nhà phân phối {npp.Name} — không đề nghị giá riêng, bỏ giá đề nghị rồi đặt lại.");
                var n = await DmsStore.CreateNppOrderAsync(conn, tx, companyId, userId, npp.Id, npp.Name, v.PartnerId, v.VisitDate, i.DeliveryDate, s.DeliveryDays, i.Lines ?? [],
                    DmsStore.Clean(i.Note, 300, "Ghi chú"));
                await conn.ExecuteAsync("update dms_visits set npp_order_id = @OrderId, order_client_id = @c, order_hold = null, result = 'order', reason_id = null where id = @Id",
                    new { n.OrderId, c = i.ClientId, v.Id }, tx);
                await Audit.WriteAsync(conn, tx, companyId, userId, "dms-npp-order", "dms_npp_order", n.OrderId, $"Đơn {n.OrderNo} của {v.PartnerName} gửi nhà phân phối {npp.Name}");
                await tx.CommitAsync();
                return Results.Ok(new { order_id = n.OrderId, order_no = n.OrderNo, total = n.Total, status = "open", hold = (string?)null, distributor = n.Distributor });
            }
            var routes = await DmsStore.MyRoutesForAsync(conn, tx, companyId, userId, v.PartnerId, v.VisitDate);
            var route = routes.FirstOrDefault(r => r.RouteId == v.RouteId) ?? routes.FirstOrDefault();
            var r = await DmsStore.CreateOrderAsync(conn, tx, companyId, userId, await DmsStore.UserNameAsync(conn, tx, userId), v, route, s, i.Lines ?? [], i.DeliveryDate,
                DmsStore.Clean(i.Note, 300, "Ghi chú"));
            await conn.ExecuteAsync("update dms_visits set order_id = @OrderId, order_client_id = @c, order_hold = @Hold, result = 'order', reason_id = null where id = @Id",
                new { r.OrderId, c = i.ClientId, r.Hold, v.Id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "dms-order", "order", r.OrderId, $"Đơn {r.OrderNo} đặt tại điểm bán {v.PartnerName}");
            await tx.CommitAsync();
            // Trả kết nối trước khi gửi thông báo (tự mở kết nối, gửi thư / đẩy có thể chậm) — không giữ hai kết nối cùng lúc.
            await tx.DisposeAsync();
            await conn.DisposeAsync();
            if (r.ApprovalRequestId is long rid) await ApprovalEndpoints.NotifyAsync(db, companyId, rid, logs.CreateLogger("Approval"));
            return Results.Ok(new { order_id = r.OrderId, order_no = r.OrderNo, total = r.Total, status = r.Status, hold = r.Hold });
        }).RequirePerm(Perm.DmsField);

        // Thu tiền tại điểm bán → phiếu thu nháp.
        g.MapPost("/visits/{cid:guid}/collect", async (HttpContext ctx, Db db, VoucherService vs, Guid cid, DmsCollectInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            if (i.Amount <= 0 || decimal.Round(i.Amount, 0) != i.Amount) throw new ErpException("Số tiền thu phải lớn hơn 0, không có số lẻ.");
            if (i.Amount > 100_000_000_000m) throw new ErpException("Số tiền thu quá lớn.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var done = await conn.QuerySingleOrDefaultAsync("""
                select c.id, x.voucher_no, c.amount from dms_collections c left join vouchers x on x.id = c.voucher_id where c.client_id = @c and c.company_id = @companyId
                """, new { c = i.ClientId, companyId }, tx);
            if (done is not null) return Results.Ok(done);
            var v = await DmsStore.MyVisitAsync(conn, tx, companyId, userId, cid);
            if (v.CheckoutAt is not null) throw new ErpException("Lần ghé đã kết thúc — vào điểm lại để thu tiền.", 409);
            var s = await DmsStore.SettingsAsync(conn, tx, companyId);
            var note = DmsStore.Clean(i.Note, 300, "Ghi chú");
            var vid = await DmsStore.CashReceiptAsync(conn, tx, vs, companyId, userId, await DmsStore.UserNameAsync(conn, tx, userId), s, v.PartnerId, v.VisitDate, i.Amount, note);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into dms_collections(company_id, client_id, visit_id, user_id, partner_id, amount, note, voucher_id)
                values (@companyId, @c, @Id, @userId, @PartnerId, @Amount, @note, @vid) returning id
                """, new { companyId, c = i.ClientId, v.Id, userId, v.PartnerId, i.Amount, note, vid }, tx);
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { id, voucher_no = no, amount = i.Amount });
        }).RequirePerm(Perm.DmsField);

        // Ra điểm: không đặt hàng thì phải chọn lý do; đơn vị bắt buộc ảnh thì phải có ảnh.
        g.MapPost("/visits/{cid:guid}/checkout", async (HttpContext ctx, Db db, Guid cid, DmsCheckoutInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var v = await DmsStore.MyVisitAsync(conn, tx, companyId, userId, cid);
            if (v.CheckoutAt is not null) return Results.Ok(new { checkout_at = v.CheckoutAt });
            var s = await DmsStore.SettingsAsync(conn, tx, companyId);
            if (s.PhotoRequired && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from attachments where dms_visit_id = @Id)", new { v.Id }, tx))
                throw new ErpException("Đơn vị yêu cầu chụp ít nhất một ảnh tại điểm bán trước khi ra điểm.", 409);
            if (v.OrderId is null && v.NppOrderId is null)
            {
                if (i.ReasonId is not int rid || !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_reasons where id = @rid and company_id = @companyId and kind = 'no_order')", new { rid, companyId }, tx))
                    throw new ErpException("Không đặt hàng — chọn lý do trước khi ra điểm.");
            }
            var at = DmsRules.ActionTime(i.At, DateTimeOffset.UtcNow);
            if (at.UtcDateTime < v.CheckinAt.ToUniversalTime()) at = new DateTimeOffset(v.CheckinAt.ToUniversalTime(), TimeSpan.Zero);
            var offHours = !DmsRules.InWorkHours(ShopfloorStore.Vn(at.UtcDateTime), s.WorkFrom, s.WorkTo);
            var lat = offHours ? null : DmsRules.Coord(i.Lat, -90, 90, "Vĩ độ");
            var lng = offHours ? null : DmsRules.Coord(i.Lng, -180, 180, "Kinh độ");
            await conn.ExecuteAsync("""
                update dms_visits set checkout_at = @at, checkout_lat = @lat, checkout_lng = @lng, result = case when order_id is null and npp_order_id is null then 'no_order' else 'order' end,
                    reason_id = case when order_id is null and npp_order_id is null then @rid end, note = coalesce(@note, note) where id = @Id
                """, new { at, lat = lat is null || lng is null ? null : lat, lng = lat is null || lng is null ? null : lng, rid = i.ReasonId,
                    note = DmsStore.Clean(i.Note, 500, "Ghi chú"), v.Id }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { checkout_at = at });
        }).RequirePerm(Perm.DmsField);

        // Đề nghị cập nhật vị trí điểm bán (điểm đã có toạ độ) — người phụ trách khu vực duyệt.
        g.MapPost("/visits/{cid:guid}/coords", async (HttpContext ctx, Db db, Guid cid, DmsCoordsInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (await conn.ExecuteScalarAsync<int?>("select id from dms_outlet_requests where client_id = @c and company_id = @companyId", new { c = i.ClientId, companyId }, tx) is int done)
                return Results.Ok(new { id = done });
            var v = await DmsStore.MyVisitAsync(conn, tx, companyId, userId, cid);
            var s = await DmsStore.SettingsAsync(conn, tx, companyId);
            if (!DmsRules.InWorkHours(ShopfloorStore.VnNow(), s.WorkFrom, s.WorkTo)) throw new ErpException("Ngoài giờ làm — không lấy vị trí.");
            var lat = DmsRules.Coord(i.Lat, -90, 90, "Vĩ độ");
            var lng = DmsRules.Coord(i.Lng, -180, 180, "Kinh độ");
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_outlet_requests where partner_id = @PartnerId and kind = 'coords' and status = 'pending')", new { v.PartnerId }, tx))
                throw new ErpException("Điểm bán đã có đề nghị cập nhật vị trí đang chờ duyệt.", 409);
            var area = await conn.ExecuteScalarAsync<int?>("select area_id from dms_outlets where partner_id = @PartnerId", new { v.PartnerId }, tx);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into dms_outlet_requests(company_id, client_id, kind, user_id, partner_id, area_id, lat, lng, note)
                values (@companyId, @c, 'coords', @userId, @PartnerId, @area, @lat, @lng, @note) returning id
                """, new { companyId, c = i.ClientId, userId, v.PartnerId, area, lat, lng, note = DmsStore.Clean(i.Note, 500, "Ghi chú") }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.DmsField);

        // Đề xuất điểm bán mới (người phụ trách khu vực duyệt mới thành khách hàng).
        g.MapPost("/requests", async (HttpContext ctx, Db db, DmsNewOutletInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var name = DmsStore.Clean(i.Name, 250, "Tên điểm bán") ?? throw new ErpException("Nhập tên điểm bán.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (await conn.ExecuteScalarAsync<int?>("select id from dms_outlet_requests where client_id = @c and company_id = @companyId", new { c = i.ClientId, companyId }, tx) is int done)
                return Results.Ok(new { id = done });
            var area = await conn.QuerySingleOrDefaultAsync<int?>("select area_id from dms_routes where id = @RouteId and company_id = @companyId and user_id = @userId and is_active",
                new { i.RouteId, companyId, userId }, tx);
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_routes where id = @RouteId and company_id = @companyId and user_id = @userId and is_active)",
                    new { i.RouteId, companyId, userId }, tx))
                throw new ErpException("Chọn một tuyến của bạn.");
            if (i.Weekday is int wd && wd is < 1 or > 7) throw new ErpException("Thứ ghé không hợp lệ.");
            if (i.OutletTypeId is int ot && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_outlet_types where id = @ot and company_id = @companyId)", new { ot, companyId }, tx))
                throw new ErpException("Loại điểm bán không thuộc đơn vị.");
            var s = await DmsStore.SettingsAsync(conn, tx, companyId);
            var inHours = DmsRules.InWorkHours(ShopfloorStore.VnNow(), s.WorkFrom, s.WorkTo);
            var lat = inHours ? DmsRules.Coord(i.Lat, -90, 90, "Vĩ độ") : null;
            var lng = inHours ? DmsRules.Coord(i.Lng, -180, 180, "Kinh độ") : null;
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into dms_outlet_requests(company_id, client_id, kind, user_id, name, owner_name, phone, address, tax_code, outlet_type_id, area_id, route_id, weekday, lat, lng, note)
                values (@companyId, @c, 'new', @userId, @name, @owner, @phone, @address, @tax, @OutletTypeId, @area, @RouteId, @Weekday, @lat, @lng, @note) returning id
                """, new { companyId, c = i.ClientId, userId, name, owner = DmsStore.Clean(i.OwnerName, 150, "Chủ điểm bán"), phone = DmsStore.Clean(i.Phone, 50, "Điện thoại"),
                    address = DmsStore.Clean(i.Address, 500, "Địa chỉ"), tax = DmsStore.Clean(i.TaxCode, 20, "Mã số thuế"), i.OutletTypeId, area, i.RouteId, i.Weekday,
                    lat = lat is null || lng is null ? null : lat, lng = lat is null || lng is null ? null : lng, note = DmsStore.Clean(i.Note, 500, "Ghi chú") }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.DmsField);

        g.MapPost("/requests/{cid:guid}/photos", async (HttpContext ctx, Db db, AttachmentStore store, Guid cid, DmsPhotoInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await conn.QuerySingleOrDefaultAsync<(int Id, string Status, string Kind, int? PartnerId)>(
                "select id, status, kind, partner_id from dms_outlet_requests where client_id = @cid and company_id = @companyId and user_id = @userId for update", new { cid, companyId, userId }, tx);
            if (r.Id == 0) throw new ErpException("Không tìm thấy đề xuất (có thể chưa gửi được) — gửi lại các thao tác chờ.", 404);
            // Điểm mới đã duyệt trước khi ảnh tới (mất mạng): ảnh vào thẳng điểm bán.
            var approved = r is { Status: "approved", Kind: "new", PartnerId: not null };
            if (r.Status != "pending" && !approved && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_photos where client_id = @c)", new { c = i.ClientId }, tx))
                throw new ErpException("Đề xuất đã được xử lý — không thêm ảnh.", 409);
            var id = await DmsStore.SavePhotoAsync(conn, tx, store, companyId, userId, approved ? "dms_outlet_id" : "dms_request_id", approved ? r.PartnerId!.Value : r.Id, i.ClientId, i.FileName, i.Data);
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.DmsField);

        // Khảo sát đang chạy hôm nay áp cho các điểm bán của mình (loại điểm bán, khu vực và khu vực con); khảo sát một lần: bỏ điểm đã trả lời.
        g.MapGet("/surveys", async (HttpContext ctx, Db db) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var today = WmsStore.Today();
            await using var conn = await db.OpenAsync();
            var surveys = (await conn.QueryAsync<(int Id, string Code, string Name, bool Once, int? OutletTypeId, int? AreaId, string? Note)>("""
                select id, code, name, once, outlet_type_id, area_id, note from dms_surveys
                where company_id = @companyId and is_active and @today::date between valid_from and valid_to order by code
                """, new { companyId, today })).ToList();
            if (surveys.Count == 0) return Results.Ok(Array.Empty<object>());
            var outlets = (await conn.QueryAsync<(int PartnerId, int? OutletTypeId, int? AreaId)>("""
                select distinct o.partner_id, o.outlet_type_id, o.area_id from dms_routes r join dms_route_outlets ro on ro.route_id = r.id join dms_outlets o on o.partner_id = ro.partner_id
                where r.company_id = @companyId and r.user_id = @userId and r.is_active and o.status = 'active'
                """, new { companyId, userId })).ToList();
            var ids = surveys.Select(x => x.Id).ToArray();
            var pids = outlets.Select(o => o.PartnerId).ToArray();
            var done = (await conn.QueryAsync<(int SurveyId, int PartnerId)>(
                "select distinct survey_id, partner_id from dms_survey_responses where survey_id = any(@ids) and partner_id = any(@pids)", new { ids, pids })).ToHashSet();
            var questions = (await DmsSurveyEndpoints.QuestionsAsync(conn, null, ids)).ToList();
            var result = new List<object>();
            foreach (var x in surveys)
            {
                var areas = x.AreaId is int a ? await SubAreasAsync(conn, a) : null;
                var hit = outlets.Where(o => DmsRules.SurveyApplies(x.OutletTypeId, areas, o.OutletTypeId, o.AreaId)).Select(o => o.PartnerId).ToList();
                if (hit.Count == 0) continue;
                result.Add(new
                {
                    id = x.Id, code = x.Code, name = x.Name, once = x.Once, note = x.Note,
                    outlets = x.Once ? hit.Where(pid => !done.Contains((x.Id, pid))).ToList() : hit,
                    questions = questions.Where(q => (int)q.survey_id == x.Id).Select(q => new { id = (int)q.id, text = (string)q.text, kind = (string)q.kind,
                        options = q.options is string o ? o.Split('\n') : Array.Empty<string>(), required = (bool)q.required }),
                });
            }
            return Results.Ok(result);
        }).RequirePerm(Perm.DmsField);

        // Trả lời khảo sát trong lần ghé; câu ảnh = ảnh đã gửi của lần ghé (theo mã thao tác của ảnh).
        g.MapPost("/visits/{cid:guid}/survey", async (HttpContext ctx, Db db, Guid cid, DmsSurveyAnswerInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (await conn.ExecuteScalarAsync<int?>("select id from dms_survey_responses where client_id = @c and company_id = @companyId", new { c = i.ClientId, companyId }, tx) is int done)
                return Results.Ok(new { id = done });
            var v = await DmsStore.MyVisitAsync(conn, tx, companyId, userId, cid);
            if (v.CheckoutAt is not null) throw new ErpException("Lần ghé đã kết thúc — vào điểm lại để trả lời khảo sát.", 409);
            var sv = await conn.QuerySingleOrDefaultAsync<(int Id, string Code, bool Once, int? OutletTypeId, int? AreaId)>("""
                select id, code, once, outlet_type_id, area_id from dms_surveys
                where id = @SurveyId and company_id = @companyId and is_active and @d::date between valid_from and valid_to
                """, new { i.SurveyId, companyId, d = v.VisitDate }, tx);
            if (sv.Id == 0) throw new ErpException("Khảo sát không còn chạy.", 409);
            var outlet = await conn.QuerySingleAsync<(int? OutletTypeId, int? AreaId)>("select outlet_type_id, area_id from dms_outlets where partner_id = @PartnerId", new { v.PartnerId }, tx);
            if (!DmsRules.SurveyApplies(sv.OutletTypeId, sv.AreaId is int a ? await SubAreasAsync(conn, a, tx) : null, outlet.OutletTypeId, outlet.AreaId))
                throw new ErpException("Khảo sát không áp cho điểm bán này.", 409);
            if (await conn.ExecuteScalarAsync<bool>(sv.Once
                    ? "select exists(select 1 from dms_survey_responses where survey_id = @sid and partner_id = @PartnerId)"
                    : "select exists(select 1 from dms_survey_responses where survey_id = @sid and visit_id = @Id)", new { sid = sv.Id, v.PartnerId, v.Id }, tx))
                throw new ErpException(sv.Once ? "Điểm bán đã trả lời khảo sát này." : "Lần ghé này đã trả lời khảo sát này.", 409);
            var qs = (await conn.QueryAsync<(int Id, int Seq, string Text, string Kind, string? Options, bool Required)>(
                "select id, seq, text, kind, options, required from dms_survey_questions where survey_id = @sid order by seq", new { sid = sv.Id }, tx)).ToList();
            var given = i.Answers ?? [];
            if (given.Any(a => qs.All(q => q.Id != a.QuestionId))) throw new ErpException("Câu trả lời không thuộc khảo sát.");
            if (given.GroupBy(a => a.QuestionId).Any(x => x.Count() > 1)) throw new ErpException("Câu hỏi trả lời hai lần.");
            var rows = new List<(int QuestionId, string? Text, decimal? Num, long? AttachmentId)>();
            foreach (var q in qs)
            {
                var ga = given.FirstOrDefault(x => x.QuestionId == q.Id);
                var label = $"Câu {q.Seq} ({q.Text})";
                if (q.Kind == "photo")
                {
                    if (ga?.PhotoClientId is not Guid pc) { if (q.Required) throw new ErpException($"{label}: chưa chụp ảnh."); continue; }
                    var att = await conn.ExecuteScalarAsync<long?>("""
                        select p.attachment_id from dms_photos p join attachments t on t.id = p.attachment_id where p.client_id = @pc and p.company_id = @companyId and t.dms_visit_id = @Id
                        """, new { pc, companyId, v.Id }, tx) ?? throw new ErpException($"{label}: không tìm thấy ảnh của lần ghé (ảnh chưa gửi được) — gửi lại các thao tác chờ.", 409);
                    rows.Add((q.Id, null, null, att));
                    continue;
                }
                var ans = DmsRules.CheckAnswer(q.Kind, q.Options, q.Required, label, ga?.Text, ga?.Number, ga?.Choices);
                if (ans is not null) rows.Add((q.Id, ans.Text, ans.Number, null));
            }
            if (rows.Count == 0) throw new ErpException("Chưa trả lời câu nào.");
            var rid = await conn.ExecuteScalarAsync<int>("""
                insert into dms_survey_responses(company_id, client_id, survey_id, visit_id, user_id, partner_id) values (@companyId, @c, @sid, @Id, @userId, @PartnerId) returning id
                """, new { companyId, c = i.ClientId, sid = sv.Id, v.Id, userId, v.PartnerId }, tx);
            foreach (var r in rows)
                await conn.ExecuteAsync("insert into dms_survey_answers(response_id, question_id, value_text, value_num, attachment_id) values (@rid, @QuestionId, @Text, @Num, @AttachmentId)",
                    new { rid, r.QuestionId, r.Text, r.Num, r.AttachmentId }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { id = rid });
        }).RequirePerm(Perm.DmsField);

        // Đề nghị trả hàng tại điểm bán (văn phòng lập phiếu hàng bán bị trả lại); ảnh hàng trả = ảnh của lần ghé.
        g.MapPost("/visits/{cid:guid}/return", async (HttpContext ctx, Db db, Guid cid, DmsReturnInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var lines = i.Lines ?? [];
            if (lines.Count == 0) throw new ErpException("Chưa có mặt hàng trả.");
            if (lines.Count > 50) throw new ErpException("Tối đa 50 dòng.");
            for (var k = 0; k < lines.Count; k++)
            {
                var l = lines[k];
                if (l.Quantity <= 0 || decimal.Round(l.Quantity, 3) != l.Quantity) throw new ErpException($"Dòng {k + 1}: số lượng phải lớn hơn 0, tối đa 3 số lẻ.");
                DmsStore.Clean(l.LotNo, 50, $"Dòng {k + 1}: lô");
                DmsStore.Clean(l.Reason, 200, $"Dòng {k + 1}: lý do");
            }
            var note = DmsStore.Clean(i.Note, 500, "Ghi chú");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (await conn.ExecuteScalarAsync<int?>("select id from dms_returns where client_id = @c and company_id = @companyId", new { c = i.ClientId, companyId }, tx) is int done)
                return Results.Ok(new { id = done });
            var v = await DmsStore.MyVisitAsync(conn, tx, companyId, userId, cid);
            if (v.CheckoutAt is not null) throw new ErpException("Lần ghé đã kết thúc — vào điểm lại để ghi đề nghị trả hàng.", 409);
            var ids = lines.Select(l => l.ItemId).Distinct().ToArray();
            if (await conn.ExecuteScalarAsync<int>("select count(*)::int from items where company_id = @companyId and id = any(@ids) and item_type in ('goods', 'finished')", new { companyId, ids }, tx) != ids.Length)
                throw new ErpException("Mặt hàng không thuộc đơn vị (chỉ hàng hoá, thành phẩm).");
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into dms_returns(company_id, client_id, visit_id, user_id, partner_id, note) values (@companyId, @c, @Id, @userId, @PartnerId, @note) returning id
                """, new { companyId, c = i.ClientId, v.Id, userId, v.PartnerId, note }, tx);
            for (var k = 0; k < lines.Count; k++)
                await conn.ExecuteAsync("insert into dms_return_lines(return_id, line_no, item_id, quantity, lot_no, reason) values (@id, @n, @ItemId, @Quantity, @lot, @reason)",
                    new { id, n = k + 1, lines[k].ItemId, lines[k].Quantity, lot = DmsStore.Clean(lines[k].LotNo, 50, "Lô"), reason = DmsStore.Clean(lines[k].Reason, 200, "Lý do") }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.DmsField);

        // Lịch sử trong ngày của mình: lần ghé, đơn (trạng thái, lý do chờ), tiền thu; đề xuất của mình; tiền đang giữ.
        g.MapGet("/history", async (HttpContext ctx, Db db, DateTime? date) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var day = (date ?? WmsStore.Today()).Date;
            await using var conn = await db.OpenAsync();
            return Results.Ok(new
            {
                date = day,
                visits = await conn.QueryAsync("""
                    select v.client_id, p.code, p.name, v.checkin_at, v.checkout_at, v.result, r.name as reason, v.in_route, v.off_site, v.distance_m,
                           o.order_no, o.total_amount, o.status as order_status, v.order_hold,
                           (select count(*) from attachments a where a.dms_visit_id = v.id)::int as photos,
                           (select coalesce(sum(c.amount), 0) from dms_collections c where c.visit_id = v.id) as collected,
                           (select count(*) from dms_survey_responses x where x.visit_id = v.id)::int as surveys
                    from dms_visits v join partners p on p.id = v.partner_id left join dms_reasons r on r.id = v.reason_id left join dms_visit_orders o on o.visit_id = v.id
                    where v.company_id = @companyId and v.user_id = @userId and v.visit_date = @day::date order by v.checkin_at
                    """, new { companyId, userId, day }),
                returns = await conn.QueryAsync("""
                    select q.id, p.name, q.status, q.decision_note, x.voucher_no, q.created_at,
                           (select string_agg(i.name || ' × ' || trim_scale(l.quantity)::text, '; ' order by l.line_no) from dms_return_lines l join items i on i.id = l.item_id where l.return_id = q.id) as lines
                    from dms_returns q join partners p on p.id = q.partner_id left join vouchers x on x.id = q.voucher_id
                    where q.company_id = @companyId and q.user_id = @userId and (q.status = 'pending' or q.decided_at >= now() - interval '7 days') order by q.created_at desc limit 50
                    """, new { companyId, userId }),
                prices = await conn.QueryAsync("""
                    select q.id, p.name, q.status, q.decision_note, o.order_no, q.created_at,
                           (select string_agg(i.name || ': ' || trim_scale(l.price)::text || ' (quy định ' || trim_scale(l.list_price)::text || ')', '; ' order by l.line_no)
                            from dms_price_request_lines l join items i on i.id = l.item_id where l.request_id = q.id) as lines
                    from dms_price_requests q join partners p on p.id = q.partner_id join orders o on o.id = q.order_id
                    where q.company_id = @companyId and q.user_id = @userId and (q.status = 'pending' or q.created_at >= now() - interval '7 days') order by q.created_at desc limit 50
                    """, new { companyId, userId }),
                holding = await conn.QueryAsync("""
                    select c.id, p.name, c.amount, x.voucher_no, x.voucher_date, c.created_at from dms_collections c join vouchers x on x.id = c.voucher_id join partners p on p.id = c.partner_id
                    where c.company_id = @companyId and c.user_id = @userId and x.status = 'draft' order by c.created_at
                    """, new { companyId, userId }),
                requests = await conn.QueryAsync("""
                    select r.id, r.kind, coalesce(r.name, p.name) as name, r.status, r.decision_note, r.created_at from dms_outlet_requests r left join partners p on p.id = r.partner_id
                    where r.company_id = @companyId and r.user_id = @userId and (r.status = 'pending' or r.decided_at >= now() - interval '7 days') order by r.created_at desc limit 50
                    """, new { companyId, userId }),
            });
        }).RequirePerm(Perm.DmsField);
    }

    /// <summary>Khu vực và các khu vực con.</summary>
    internal static async Task<HashSet<int>> SubAreasAsync(System.Data.IDbConnection conn, int areaId, System.Data.IDbTransaction? tx = null)
        => (await conn.QueryAsync<int>("""
               with recursive a as (select id from dms_areas where id = @areaId union select d.id from dms_areas d join a on d.parent_id = a.id) select id from a
               """, new { areaId }, tx)).ToHashSet();

    public static object Shape(DmsPricing p) => new
    {
        lines = p.Lines.Select(l => new
        {
            item_id = l.ItemId, code = l.Code, name = l.Name, unit = l.Uom ?? l.Unit, quantity = l.UomQuantity ?? l.Quantity, unit_price = l.UomPrice ?? l.UnitPrice,
            amount = l.Amount, discount_rate = l.DiscountRate, discount = l.Discount, vat_rate = l.VatRate, vat = l.Vat, promotion_id = l.PromotionId, gift = l.Gift,
            price_list = l.PriceList, ask = l.Ask is null ? null : new { list_price = l.Ask.ListPrice, price = l.Ask.Price },
        }),
        applied = p.Applied, stopped = p.Stopped ?? [], goods = p.Goods, discount = p.Discount, vat = p.Vat, total = p.Total,
    };
}
