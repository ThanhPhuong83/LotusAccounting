using System.Globalization;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record DmsSettingsInput(int CheckinRadiusM, bool RadiusBlock, bool PhotoRequired, string? WorkFrom, string? WorkTo, string? CashAccount, int? WarehouseId,
    int DeliveryDays, int? RetentionDays, bool? PriceRequest = null, decimal? PriceTolerance = null, bool? DeliveryPhoto = null);
public sealed record DmsAreaInput(string? Code, string? Name, int? ParentId, int? SupervisorUserId, int? StatCodeId, bool IsActive = true);
public sealed record DmsRouteOutletInput(int PartnerId, int Weekday, string? Freq, int Seq);
public sealed record DmsRouteInput(string? Code, string? Name, int? AreaId, int? UserId, int? SalespersonId, int? WarehouseId, bool IsActive, List<DmsRouteOutletInput>? Outlets);
public sealed record DmsOutletInput(int? OutletTypeId, int? ChannelId, int? AreaId, decimal? Lat, decimal? Lng, string? OpeningHours, string? Status);
public sealed record DmsApproveInput(string? Code, string? Name, string? Address, string? Phone, string? TaxCode, string? OwnerName, int? OutletTypeId, int? AreaId,
    int? RouteId, int? Weekday, string? Freq, string? Note);
public sealed record DmsRejectInput(string? Note);

/// <summary>
/// Bán hàng hiện trường (310), phần văn phòng: tuỳ chọn, khu vực, loại điểm bán, lý do không đặt hàng, tuyến và lịch ghé, điểm bán (từ khách hàng),
/// duyệt điểm bán mới / đổi toạ độ, lần ghé (ảnh, hàng trên kệ, đơn, tiền thu), tiền thu chờ nộp (thủ quỹ ghi sổ phiếu thu).
/// Người có quyền xem nhưng không có quyền thiết lập chỉ thấy khu vực mình phụ trách (và khu vực con).
/// </summary>
public static class DmsEndpoints
{
    internal static readonly CrudSpec OutletTypeSpec = new("/outlet-types", "dms_outlet_types", "loại điểm bán",
        [new("code", "Mã", Required: true, MaxLength: 30), new("name", "Tên loại điểm bán", Required: true, MaxLength: 200), new("is_active", "Đang dùng", FieldType.Bool)],
        "select id, code, name, is_active, (select count(*) from dms_outlets o where o.outlet_type_id = t.id)::int as outlets from dms_outlet_types t where company_id = @company_id order by code");

    internal static readonly CrudSpec ReasonSpec = new("/reasons", "dms_reasons", "lý do",
        [new("code", "Mã", Required: true, MaxLength: 30), new("name", "Lý do", Required: true, MaxLength: 200), new("kind", "Dùng cho", MaxLength: 10), new("is_active", "Đang dùng", FieldType.Bool)],
        "select id, code, name, kind, is_active from dms_reasons where company_id = @company_id order by kind desc, code",
        async (conn, companyId, v) =>
        {
            // Dùng cho: no_order = không đặt hàng khi ghé, delivery = giao thiếu / khách không nhận (318). Không gửi: giữ loại đang có.
            var cur = v.TryGetValue("id", out var id) ? await conn.ExecuteScalarAsync<string?>("select kind from dms_reasons where id = @id and company_id = @companyId", new { id = (int)id!, companyId }) : null;
            var kind = v.GetValueOrDefault("kind") as string is { Length: > 0 } k ? k : cur ?? "no_order";
            if (kind is not ("no_order" or "delivery")) throw new ErpException("Lý do dùng cho: không đặt hàng hoặc giao thiếu.");
            if (cur is not null && cur != kind && await conn.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from dms_visits where reason_id = @id) or exists(select 1 from dms_delivery_lines where reason_id = @id)", new { id = (int)id! }))
                throw new ErpException("Lý do đã dùng — không đổi loại; thêm lý do mới và bỏ dùng lý do này.", 409);
            v["kind"] = kind;
        });

    private static TimeSpan Time(string? s, string label)
        => TimeSpan.TryParseExact(s?.Trim() ?? "", [@"hh\:mm", @"h\:mm"], CultureInfo.InvariantCulture, out var t) && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1)
            ? t : throw new ErpException($"{label} dạng giờ:phút (vd 07:30).");

    internal static async Task EnsureUserAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, int? userId, string label)
    {
        if (userId is int u && !await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from users x where x.id = @u and x.is_active and (x.is_admin or exists(select 1 from user_companies c where c.user_id = x.id and c.company_id = @companyId)))
                """, new { u, companyId }, tx))
            throw new ErpException($"{label} phải là người dùng đang hoạt động, được vào đơn vị này.");
    }

    private static string AreaFilter(string outletAlias, string? routeAlias)
        => $"(@areas::int[] is null or {outletAlias}.area_id = any(@areas){(routeAlias is null ? "" : $" or {routeAlias}.area_id = any(@areas)")})";

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/dms").RequireAuthorization().CompanyScope();
        SimpleCrud.Map(g, OutletTypeSpec, Perm.DmsView, Perm.DmsManage);
        SimpleCrud.Map(g, ReasonSpec, Perm.DmsView, Perm.DmsManage);

        // ---------------- tuỳ chọn
        g.MapGet("/settings", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await DmsStore.SettingsAsync(conn, null, ctx.CompanyId());
            return Results.Ok(new
            {
                checkin_radius_m = s.CheckinRadiusM, radius_block = s.RadiusBlock, photo_required = s.PhotoRequired, work_from = s.WorkFrom.ToString(@"hh\:mm"),
                work_to = s.WorkTo.ToString(@"hh\:mm"), cash_account = s.CashAccount, warehouse_id = s.WarehouseId, delivery_days = s.DeliveryDays, retention_days = s.RetentionDays,
                price_request = s.PriceRequest, price_tolerance = s.PriceTolerance, delivery_photo = s.DeliveryPhoto,
                can_manage = ctx.User.HasPerm(Perm.DmsManage),
            });
        }).RequirePerm(Perm.DmsView);

        g.MapPut("/settings", async (HttpContext ctx, Db db, DmsSettingsInput i) =>
        {
            var companyId = ctx.CompanyId();
            if (i.CheckinRadiusM is < 10 or > 5000) throw new ErpException("Khoảng cách cho phép từ 10 đến 5.000 m.");
            if (i.DeliveryDays is < 0 or > 30) throw new ErpException("Số ngày giao từ 0 đến 30.");
            if (i.RetentionDays is int rd && rd is < 30 or > 3650) throw new ErpException("Thời hạn lưu vị trí, ảnh từ 30 đến 3.650 ngày (trống = giữ mãi).");
            if (i.PriceTolerance is decimal pt && (pt is < 0 or > 100 || decimal.Round(pt, 2) != pt)) throw new ErpException("Ngưỡng lệch giá từ 0 đến 100%, tối đa 2 số lẻ.");
            var from = Time(i.WorkFrom, "Giờ làm từ");
            var to = Time(i.WorkTo, "Giờ làm đến");
            if (to <= from) throw new ErpException("Giờ làm đến phải sau giờ làm từ.");
            var cash = i.CashAccount?.Trim() ?? "";
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (!cash.StartsWith("111", StringComparison.Ordinal) || !await conn.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from accounts where company_id = @companyId and code = @cash and is_active)", new { companyId, cash }, tx))
                throw new ErpException("TK tiền mặt của phiếu thu phải là tài khoản 111x đang dùng của đơn vị.");
            if (i.WarehouseId is int wh && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouses where id = @wh and company_id = @companyId and is_active)", new { wh, companyId }, tx))
                throw new ErpException("Kho xuất không thuộc đơn vị.");
            await conn.ExecuteAsync("""
                insert into dms_settings(company_id, checkin_radius_m, radius_block, photo_required, work_from, work_to, cash_account, warehouse_id, delivery_days, retention_days, price_request, price_tolerance, delivery_photo, updated_by, updated_at)
                values (@companyId, @CheckinRadiusM, @RadiusBlock, @PhotoRequired, @from::time, @to::time, @cash, @WarehouseId, @DeliveryDays, @RetentionDays, coalesce(@PriceRequest, true), coalesce(@PriceTolerance, 0), coalesce(@DeliveryPhoto, false), @u, now())
                on conflict (company_id) do update set checkin_radius_m = excluded.checkin_radius_m, radius_block = excluded.radius_block, photo_required = excluded.photo_required,
                    work_from = excluded.work_from, work_to = excluded.work_to, cash_account = excluded.cash_account, warehouse_id = excluded.warehouse_id,
                    delivery_days = excluded.delivery_days, retention_days = excluded.retention_days,
                    price_request = coalesce(@PriceRequest, dms_settings.price_request), price_tolerance = coalesce(@PriceTolerance, dms_settings.price_tolerance),
                    delivery_photo = coalesce(@DeliveryPhoto, dms_settings.delivery_photo), updated_by = excluded.updated_by, updated_at = now()
                """, new { companyId, i.CheckinRadiusM, i.RadiusBlock, i.PhotoRequired, from = from.ToString(@"hh\:mm"), to = to.ToString(@"hh\:mm"), cash, i.WarehouseId, i.DeliveryDays, i.RetentionDays, i.PriceRequest, i.PriceTolerance, i.DeliveryPhoto, u = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "dms_settings", companyId,
                $"Khoảng cách {i.CheckinRadiusM} m{(i.RadiusBlock ? " (chặn)" : "")}, giờ làm {from:hh\\:mm}–{to:hh\\:mm}, TK {cash}{(i.PriceRequest is null ? "" : i.PriceRequest == false ? ", không cho đề nghị giá" : $", đề nghị giá ngưỡng {i.PriceTolerance ?? 0:0.##}%")}{(i.DeliveryPhoto is null ? "" : i.DeliveryPhoto == true ? ", giao hàng phải có ảnh" : ", giao hàng không cần ảnh")}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.DmsManage);

        g.MapGet("/users", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select u.id, u.username, u.full_name from users u
                where u.is_active and (u.is_admin or exists(select 1 from user_companies c where c.user_id = u.id and c.company_id = @c)) order by u.username
                """, new { c = ctx.CompanyId() }));
        }).RequirePerm(Perm.DmsView);

        // ---------------- khu vực
        g.MapGet("/areas", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select a.id, a.code, a.name, a.parent_id, pa.code as parent_code, a.supervisor_user_id, coalesce(nullif(u.full_name, ''), u.username) as supervisor_name,
                       a.stat_code_id, sc.code as stat_code, a.is_active,
                       (select count(*) from dms_outlets o where o.area_id = a.id)::int as outlets, (select count(*) from dms_routes r where r.area_id = a.id)::int as routes
                from dms_areas a left join dms_areas pa on pa.id = a.parent_id left join users u on u.id = a.supervisor_user_id left join stat_codes sc on sc.id = a.stat_code_id
                where a.company_id = @c order by a.code
                """, new { c = ctx.CompanyId() }));
        }).RequirePerm(Perm.DmsView);

        async Task<int> SaveArea(HttpContext ctx, Db db, int? id, DmsAreaInput i)
        {
            var companyId = ctx.CompanyId();
            var code = DmsStore.Clean(i.Code, 30, "Mã khu vực") ?? throw new ErpException("Nhập mã khu vực.");
            var name = DmsStore.Clean(i.Name, 200, "Tên khu vực") ?? throw new ErpException("Nhập tên khu vực.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (id is int x0 && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_areas where id = @x0 and company_id = @companyId)", new { x0, companyId }, tx))
                throw new ErpException("Không tìm thấy khu vực.", 404);
            if (i.ParentId is int pid)
            {
                // Khu vực cha thuộc đơn vị, không phải chính nó hoặc khu vực con của nó (không tạo vòng).
                var chain = (await conn.QueryAsync<int>("""
                    with recursive c as (select id, parent_id from dms_areas where id = @pid and company_id = @companyId
                                         union select a.id, a.parent_id from dms_areas a join c on a.id = c.parent_id) select id from c
                    """, new { pid, companyId }, tx)).ToList();
                if (chain.Count == 0) throw new ErpException("Khu vực cha không thuộc đơn vị.");
                if (id is int self && chain.Contains(self)) throw new ErpException("Khu vực cha không được là chính khu vực này hoặc khu vực con của nó.");
            }
            await EnsureUserAsync(conn, tx, companyId, i.SupervisorUserId, "Người phụ trách");
            if (i.StatCodeId is int sc && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from stat_codes where id = @sc and company_id = @companyId)", new { sc, companyId }, tx))
                throw new ErpException("Mã thống kê không thuộc đơn vị.");
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_areas where company_id = @companyId and code = @code and id <> coalesce(@id, 0))", new { companyId, code, id }, tx))
                throw new ErpException($"Mã khu vực {code} đã có.");
            var args = new { companyId, code, name, i.ParentId, i.SupervisorUserId, i.StatCodeId, i.IsActive, id };
            var rid = id ?? await conn.ExecuteScalarAsync<int>("""
                insert into dms_areas(company_id, code, name, parent_id, supervisor_user_id, stat_code_id, is_active)
                values (@companyId, @code, @name, @ParentId, @SupervisorUserId, @StatCodeId, @IsActive) returning id
                """, args, tx);
            if (id is not null)
                await conn.ExecuteAsync("""
                    update dms_areas set code = @code, name = @name, parent_id = @ParentId, supervisor_user_id = @SupervisorUserId, stat_code_id = @StatCodeId, is_active = @IsActive
                    where id = @id
                    """, args, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), id is null ? "create" : "update", "dms_areas", rid, $"{code} {name}");
            await tx.CommitAsync();
            return rid;
        }
        g.MapPost("/areas", async (HttpContext ctx, Db db, DmsAreaInput i) => Results.Ok(new { id = await SaveArea(ctx, db, null, i) })).RequirePerm(Perm.DmsManage);
        g.MapPut("/areas/{id:int}", async (HttpContext ctx, Db db, int id, DmsAreaInput i) => Results.Ok(new { id = await SaveArea(ctx, db, id, i) })).RequirePerm(Perm.DmsManage);
        g.MapDelete("/areas/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            // Cột đầu luôn 1: khu vực chưa dùng (các số đếm = 0) không bị hiểu nhầm là không tìm thấy.
            var used = await conn.QuerySingleOrDefaultAsync<(int Found, int Children, int Outlets, int Routes, int Requests)>("""
                select 1, (select count(*) from dms_areas x where x.parent_id = a.id)::int, (select count(*) from dms_outlets o where o.area_id = a.id)::int,
                       (select count(*) from dms_routes r where r.area_id = a.id)::int, (select count(*) from dms_outlet_requests q where q.area_id = a.id)::int
                from dms_areas a where a.id = @id and a.company_id = @companyId
                """, new { id, companyId });
            if (used == default) throw new ErpException("Không tìm thấy khu vực.", 404);
            if (used.Children + used.Outlets + used.Routes + used.Requests > 0)
                throw new ErpException($"Khu vực đang có {used.Children} khu vực con, {used.Outlets} điểm bán, {used.Routes} tuyến, {used.Requests} đề xuất — bỏ chọn Đang dùng thay vì xoá.");
            await conn.ExecuteAsync("delete from dms_areas where id = @id", new { id });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "dms_areas", id);
            return Results.Ok();
        }).RequirePerm(Perm.DmsManage);

        // ---------------- tuyến
        g.MapGet("/routes", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
            return Results.Ok(await conn.QueryAsync("""
                select r.id, r.code, r.name, r.area_id, a.name as area_name, r.user_id, coalesce(nullif(u.full_name, ''), u.username) as user_name,
                       r.salesperson_id, sp.code as salesperson_code, sp.name as salesperson_name, r.warehouse_id, w.code as warehouse_code, r.is_active,
                       (select count(distinct x.partner_id) from dms_route_outlets x where x.route_id = r.id)::int as outlets,
                       (select string_agg(distinct x.weekday::text, ',' order by x.weekday::text) from dms_route_outlets x where x.route_id = r.id) as weekdays
                from dms_routes r left join dms_areas a on a.id = r.area_id left join users u on u.id = r.user_id left join partners sp on sp.id = r.salesperson_id
                left join warehouses w on w.id = r.warehouse_id
                where r.company_id = @c and (@areas::int[] is null or r.area_id = any(@areas)) order by r.code
                """, new { c = ctx.CompanyId(), areas }));
        }).RequirePerm(Perm.DmsView);

        g.MapGet("/routes/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var area = await conn.QuerySingleOrDefaultAsync<(int Id, int? AreaId)>("select id, area_id from dms_routes where id = @id and company_id = @companyId", new { id, companyId });
            if (area.Id == 0) throw new ErpException("Không tìm thấy tuyến.", 404);
            await DmsStore.EnsureAreaAsync(ctx, conn, null, area.AreaId);
            return Results.Ok(new
            {
                outlets = await conn.QueryAsync("""
                    select ro.partner_id, p.code, p.name, p.address, ro.weekday, ro.freq, ro.seq, o.lat, o.lng
                    from dms_route_outlets ro join partners p on p.id = ro.partner_id join dms_outlets o on o.partner_id = p.id
                    where ro.route_id = @id order by ro.weekday, ro.seq, p.code
                    """, new { id }),
                history = await conn.QueryAsync("""
                    select h.changed_at, coalesce(nullif(u.full_name, ''), u.username) as user_name, sp.name as salesperson_name, coalesce(nullif(b.full_name, ''), b.username) as changed_by
                    from dms_route_history h left join users u on u.id = h.user_id left join partners sp on sp.id = h.salesperson_id left join users b on b.id = h.changed_by
                    where h.route_id = @id order by h.changed_at desc
                    """, new { id }),
            });
        }).RequirePerm(Perm.DmsView);

        async Task<int> SaveRoute(HttpContext ctx, Db db, int? id, DmsRouteInput i)
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            var code = DmsStore.Clean(i.Code, 30, "Mã tuyến") ?? throw new ErpException("Nhập mã tuyến.");
            var name = DmsStore.Clean(i.Name, 200, "Tên tuyến") ?? throw new ErpException("Nhập tên tuyến.");
            var outlets = i.Outlets ?? [];
            if (outlets.Count > 2000) throw new ErpException("Một tuyến tối đa 2.000 dòng lịch ghé.");
            for (var k = 0; k < outlets.Count; k++)
            {
                var o = outlets[k];
                if (o.Weekday is < 1 or > 7) throw new ErpException($"Dòng {k + 1}: thứ ghé không hợp lệ.");
                if (!DmsRules.Freqs.Contains(o.Freq ?? "w")) throw new ErpException($"Dòng {k + 1}: tần suất không hợp lệ.");
            }
            if (outlets.GroupBy(o => (o.PartnerId, o.Weekday)).FirstOrDefault(x => x.Count() > 1) is { } dup)
                throw new ErpException($"Điểm bán lặp lại cùng thứ {dup.Key.Weekday}.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var prev = id is int x0
                ? await conn.QuerySingleOrDefaultAsync<(int Id, int? UserId, int? SalespersonId)>("select id, user_id, salesperson_id from dms_routes where id = @x0 and company_id = @companyId for update",
                    new { x0, companyId }, tx)
                : default;
            if (id is not null && prev.Id == 0) throw new ErpException("Không tìm thấy tuyến.", 404);
            if (i.AreaId is int ar && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_areas where id = @ar and company_id = @companyId)", new { ar, companyId }, tx))
                throw new ErpException("Khu vực không thuộc đơn vị.");
            await EnsureUserAsync(conn, tx, companyId, i.UserId, "Nhân viên của tuyến");
            if (i.SalespersonId is int sp && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where id = @sp and company_id = @companyId and is_employee)", new { sp, companyId }, tx))
                throw new ErpException("Nhân viên bán hàng ghi trên đơn phải là đối tượng được đánh dấu nhân viên.");
            if (i.WarehouseId is int wh && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouses where id = @wh and company_id = @companyId)", new { wh, companyId }, tx))
                throw new ErpException("Kho xuất không thuộc đơn vị.");
            var pids = outlets.Select(o => o.PartnerId).Distinct().ToArray();
            if (pids.Length > 0 && await conn.ExecuteScalarAsync<int>("select count(*)::int from dms_outlets where company_id = @companyId and partner_id = any(@pids)", new { companyId, pids }, tx) != pids.Length)
                throw new ErpException("Có khách hàng chưa là điểm bán — thêm ở màn Điểm bán trước.");
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_routes where company_id = @companyId and code = @code and id <> coalesce(@id, 0))", new { companyId, code, id }, tx))
                throw new ErpException($"Mã tuyến {code} đã có.");
            var args = new { companyId, code, name, i.AreaId, i.UserId, i.SalespersonId, i.WarehouseId, i.IsActive, id };
            var rid = id ?? await conn.ExecuteScalarAsync<int>("""
                insert into dms_routes(company_id, code, name, area_id, user_id, salesperson_id, warehouse_id, is_active)
                values (@companyId, @code, @name, @AreaId, @UserId, @SalespersonId, @WarehouseId, @IsActive) returning id
                """, args, tx);
            if (id is not null)
                await conn.ExecuteAsync("""
                    update dms_routes set code = @code, name = @name, area_id = @AreaId, user_id = @UserId, salesperson_id = @SalespersonId, warehouse_id = @WarehouseId, is_active = @IsActive
                    where id = @id
                    """, args, tx);
            if (id is null || prev.UserId != i.UserId || prev.SalespersonId != i.SalespersonId)
                await conn.ExecuteAsync("insert into dms_route_history(route_id, user_id, salesperson_id, changed_by) values (@rid, @UserId, @SalespersonId, @by)",
                    new { rid, i.UserId, i.SalespersonId, by = userId }, tx);
            await conn.ExecuteAsync("delete from dms_route_outlets where route_id = @rid", new { rid }, tx);
            foreach (var o in outlets)
                await conn.ExecuteAsync("insert into dms_route_outlets(route_id, partner_id, weekday, freq, seq) values (@rid, @PartnerId, @Weekday, @freq, @Seq)",
                    new { rid, o.PartnerId, o.Weekday, freq = o.Freq ?? "w", o.Seq }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, id is null ? "create" : "update", "dms_routes", rid, $"{code} {name}: {pids.Length} điểm bán, {outlets.Count} dòng lịch");
            await tx.CommitAsync();
            return rid;
        }
        g.MapPost("/routes", async (HttpContext ctx, Db db, DmsRouteInput i) => Results.Ok(new { id = await SaveRoute(ctx, db, null, i) })).RequirePerm(Perm.DmsManage);
        g.MapPut("/routes/{id:int}", async (HttpContext ctx, Db db, int id, DmsRouteInput i) => Results.Ok(new { id = await SaveRoute(ctx, db, id, i) })).RequirePerm(Perm.DmsManage);
        g.MapDelete("/routes/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_routes where id = @id and company_id = @companyId)", new { id, companyId }))
                throw new ErpException("Không tìm thấy tuyến.", 404);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_visits where route_id = @id) or exists(select 1 from dms_outlet_requests where route_id = @id)", new { id }))
                throw new ErpException("Tuyến đã có lần ghé / đề xuất điểm bán — bỏ chọn Đang dùng thay vì xoá.");
            await conn.ExecuteAsync("delete from dms_routes where id = @id", new { id });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "dms_routes", id);
            return Results.Ok();
        }).RequirePerm(Perm.DmsManage);

        // ---------------- điểm bán
        g.MapGet("/outlets", async (HttpContext ctx, Db db, int? areaId, int? routeId, string? status) =>
        {
            await using var conn = await db.OpenAsync();
            var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
            return Results.Ok(await conn.QueryAsync($"""
                select p.id, p.code, p.name, p.address, p.phone, p.contact_person, p.tax_code, o.outlet_type_id, t.name as outlet_type, o.channel_id, ch.code as channel_code,
                       o.area_id, a.name as area_name, o.lat, o.lng, o.opening_hours, o.status,
                       (select string_agg(r.code || ' T' || case ro.weekday when 7 then 'CN' else (ro.weekday + 1)::text end, ', ' order by r.code, ro.weekday)
                        from dms_route_outlets ro join dms_routes r on r.id = ro.route_id where ro.partner_id = p.id) as schedule,
                       (select max(v.visit_date) from dms_visits v where v.partner_id = p.id) as last_visit,
                       (select count(*) from dms_visits v where v.partner_id = p.id and v.visit_date >= current_date - 30)::int as visits_30d,
                       (select coalesce(sum(x.total_amount * x.exchange_rate), 0) from orders x where x.partner_id = p.id and x.kind = 'SO' and x.status <> 'cancelled'
                          and x.order_date >= current_date - 30) as orders_30d,
                       (select count(*) from attachments t where t.dms_outlet_id = p.id)::int as photos
                from dms_outlets o join partners p on p.id = o.partner_id left join dms_outlet_types t on t.id = o.outlet_type_id left join stat_codes ch on ch.id = o.channel_id
                left join dms_areas a on a.id = o.area_id
                where o.company_id = @c and {AreaFilter("o", null)} and (@areaId::int is null or o.area_id = @areaId)
                  and (@routeId::int is null or exists(select 1 from dms_route_outlets ro where ro.partner_id = p.id and ro.route_id = @routeId))
                  and (@status::text is null or o.status = @status)
                order by p.code limit 20000
                """, new { c = ctx.CompanyId(), areas, areaId, routeId, status = string.IsNullOrWhiteSpace(status) ? null : status }));
        }).RequirePerm(Perm.DmsView);

        // Khách hàng chưa là điểm bán (thêm điểm bán từ khách hàng có sẵn).
        g.MapGet("/customers", async (HttpContext ctx, Db db, string? q) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select p.id, p.code, p.name, p.address, p.phone from partners p
                where p.company_id = @c and p.is_customer and p.is_active and not exists(select 1 from dms_outlets o where o.partner_id = p.id)
                  and (@q::text is null or p.code ilike '%' || @q || '%' or p.name ilike '%' || @q || '%')
                order by p.code limit 200
                """, new { c = ctx.CompanyId(), q = string.IsNullOrWhiteSpace(q) ? null : q.Trim() }));
        }).RequirePerm(Perm.DmsManage);

        g.MapPut("/outlets/{partnerId:int}", async (HttpContext ctx, Db db, int partnerId, DmsOutletInput i) =>
        {
            var companyId = ctx.CompanyId();
            var status = i.Status?.Trim() is "inactive" ? "inactive" : "active";
            var lat = DmsRules.Coord(i.Lat, -90, 90, "Vĩ độ");
            var lng = DmsRules.Coord(i.Lng, -180, 180, "Kinh độ");
            if (lat is null != lng is null) throw new ErpException("Nhập cả vĩ độ và kinh độ, hoặc để trống cả hai.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where id = @partnerId and company_id = @companyId and is_customer)", new { partnerId, companyId }, tx))
                throw new ErpException("Điểm bán phải là khách hàng của đơn vị.");
            if (i.OutletTypeId is int ot && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_outlet_types where id = @ot and company_id = @companyId)", new { ot, companyId }, tx))
                throw new ErpException("Loại điểm bán không thuộc đơn vị.");
            if (i.AreaId is int ar && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_areas where id = @ar and company_id = @companyId)", new { ar, companyId }, tx))
                throw new ErpException("Khu vực không thuộc đơn vị.");
            if (i.ChannelId is int ch && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from stat_codes where id = @ch and company_id = @companyId)", new { ch, companyId }, tx))
                throw new ErpException("Kênh (mã thống kê) không thuộc đơn vị.");
            var hours = DmsStore.Clean(i.OpeningHours, 100, "Giờ mở cửa");
            await conn.ExecuteAsync("""
                insert into dms_outlets(partner_id, company_id, outlet_type_id, channel_id, area_id, lat, lng, opening_hours, status, created_by)
                values (@partnerId, @companyId, @OutletTypeId, @ChannelId, @AreaId, @lat, @lng, @hours, @status, @u)
                on conflict (partner_id) do update set outlet_type_id = excluded.outlet_type_id, channel_id = excluded.channel_id, area_id = excluded.area_id,
                    lat = excluded.lat, lng = excluded.lng, opening_hours = excluded.opening_hours, status = excluded.status
                """, new { partnerId, companyId, i.OutletTypeId, i.ChannelId, i.AreaId, lat, lng, hours, status, u = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "dms_outlets", partnerId,
                $"Điểm bán: khu vực {i.AreaId}, loại {i.OutletTypeId}, toạ độ {lat?.ToString(CultureInfo.InvariantCulture) ?? "-"},{lng?.ToString(CultureInfo.InvariantCulture) ?? "-"}, {status}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.DmsManage);

        // ---------------- đề xuất điểm bán mới / đổi toạ độ
        g.MapGet("/requests", async (HttpContext ctx, Db db, string? status) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
            var rows = (await conn.QueryAsync($"""
                select q.id, q.kind, q.status, q.created_at, coalesce(nullif(u.full_name, ''), u.username) as user_name, q.partner_id, p.code as partner_code,
                       coalesce(q.name, p.name) as name, q.owner_name, q.phone, q.address, q.tax_code, q.outlet_type_id, t.name as outlet_type, q.area_id, a.name as area_name,
                       q.route_id, r.code as route_code, q.weekday, q.lat, q.lng, o.lat as old_lat, o.lng as old_lng, q.note, q.decision_note, q.decided_at,
                       coalesce(nullif(d.full_name, ''), d.username) as decided_by_name, (select count(*) from attachments x
                          where x.dms_request_id = q.id or q.kind = 'new' and q.status = 'approved' and x.dms_outlet_id = q.partner_id)::int as photos
                from dms_outlet_requests q join users u on u.id = q.user_id left join partners p on p.id = q.partner_id left join dms_outlets o on o.partner_id = q.partner_id
                left join dms_outlet_types t on t.id = q.outlet_type_id left join dms_areas a on a.id = q.area_id left join dms_routes r on r.id = q.route_id
                left join users d on d.id = q.decided_by
                where q.company_id = @companyId and (@areas::int[] is null or q.area_id = any(@areas) or r.area_id = any(@areas))
                  and (@status::text is null or q.status = @status)
                order by q.status = 'pending' desc, q.created_at desc limit 1000
                """, new { companyId, areas, status = string.IsNullOrWhiteSpace(status) ? null : status })).ToList();
            // Trùng có thể: cùng số điện thoại / mã số thuế với khách hàng có sẵn, hoặc điểm bán trong vòng 30 m.
            var pts = (await conn.QueryAsync<(int Id, string Code, decimal Lat, decimal Lng)>(
                "select p.id, p.code, o.lat, o.lng from dms_outlets o join partners p on p.id = o.partner_id where o.company_id = @companyId and o.lat is not null", new { companyId })).ToList();
            var result = new List<object>();
            foreach (var r in rows)
            {
                string? dups = null;
                if (r.kind == "new" && r.status == "pending")
                {
                    var same = (await conn.QueryAsync<string>("""
                        select code from partners where company_id = @companyId and (@phone::text is not null and regexp_replace(phone, '\D', '', 'g') = regexp_replace(@phone, '\D', '', 'g')
                            or @tax::text is not null and tax_code = @tax) limit 5
                        """, new { companyId, phone = (string?)r.phone, tax = (string?)r.tax_code })).ToList();
                    if (r.lat is decimal la && r.lng is decimal lo)
                        same.AddRange(pts.Where(x => DmsRules.DistanceM((double)la, (double)lo, (double)x.Lat, (double)x.Lng) <= 30).Select(x => x.Code + " (gần)").Take(5));
                    dups = same.Count == 0 ? null : string.Join(", ", same.Distinct());
                }
                var d = (IDictionary<string, object?>)r;
                d["dups"] = dups;
                result.Add(d);
            }
            return Results.Ok(result);
        }).RequirePerm(Perm.DmsView);

        g.MapPost("/requests/{id:int}/approve", async (HttpContext ctx, Db db, int id, DmsApproveInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var q = await conn.QuerySingleOrDefaultAsync<ReqRow>("""
                select q.id as "Id", q.kind as "Kind", q.status as "Status", q.user_id as "UserId", q.partner_id as "PartnerId", q.name as "Name", q.owner_name as "OwnerName",
                       q.phone as "Phone", q.address as "Address", q.tax_code as "TaxCode", q.outlet_type_id as "OutletTypeId", coalesce(q.area_id, r.area_id) as "AreaId",
                       q.route_id as "RouteId", q.weekday as "Weekday", q.lat as "Lat", q.lng as "Lng"
                from dms_outlet_requests q left join dms_routes r on r.id = q.route_id where q.id = @id and q.company_id = @companyId for update of q
                """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy đề xuất.", 404);
            if (q.Status != "pending") throw new ErpException("Đề xuất đã được xử lý.", 409);
            await DmsStore.EnsureAreaAsync(ctx, conn, tx, q.AreaId);
            int partnerId;
            if (q.Kind == "coords")
            {
                partnerId = q.PartnerId!.Value;
                await conn.ExecuteAsync("update dms_outlets set lat = @Lat, lng = @Lng where partner_id = @partnerId", new { q.Lat, q.Lng, partnerId }, tx);
            }
            else
            {
                var code = DmsStore.Clean(i.Code, 30, "Mã khách hàng") ?? throw new ErpException("Nhập mã khách hàng cho điểm bán mới.");
                if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where company_id = @companyId and code = @code)", new { companyId, code }, tx))
                    throw new ErpException($"Mã đối tượng {code} đã có.");
                var areaId = i.AreaId ?? q.AreaId;
                if (i.AreaId is int ar && ar != q.AreaId)
                {
                    if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_areas where id = @ar and company_id = @companyId)", new { ar, companyId }, tx))
                        throw new ErpException("Khu vực không thuộc đơn vị.");
                    await DmsStore.EnsureAreaAsync(ctx, conn, tx, ar);
                }
                var typeId = i.OutletTypeId ?? q.OutletTypeId;
                if (typeId is int ot && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_outlet_types where id = @ot and company_id = @companyId)", new { ot, companyId }, tx))
                    throw new ErpException("Loại điểm bán không thuộc đơn vị.");
                var name = DmsStore.Clean(i.Name, 250, "Tên") ?? q.Name!;
                partnerId = await conn.ExecuteScalarAsync<int>("""
                    insert into partners(company_id, code, name, tax_code, address, phone, contact_person, is_customer, is_active)
                    values (@companyId, @code, @name, @tax, @address, @phone, @owner, true, true) returning id
                    """, new { companyId, code, name, tax = DmsStore.Clean(i.TaxCode, 20, "Mã số thuế") ?? q.TaxCode, address = DmsStore.Clean(i.Address, 500, "Địa chỉ") ?? q.Address,
                        phone = DmsStore.Clean(i.Phone, 50, "Điện thoại") ?? q.Phone, owner = DmsStore.Clean(i.OwnerName, 150, "Chủ điểm bán") ?? q.OwnerName }, tx);
                await conn.ExecuteAsync("""
                    insert into dms_outlets(partner_id, company_id, outlet_type_id, area_id, lat, lng, created_by) values (@partnerId, @companyId, @typeId, @areaId, @Lat, @Lng, @UserId)
                    """, new { partnerId, companyId, typeId, areaId, q.Lat, q.Lng, q.UserId }, tx);
                var routeId = i.RouteId ?? q.RouteId;
                var weekday = i.Weekday ?? q.Weekday;
                if (routeId is int rid && weekday is int wd)
                {
                    if (wd is < 1 or > 7) throw new ErpException("Thứ ghé không hợp lệ.");
                    var freq = i.Freq ?? "w";
                    if (!DmsRules.Freqs.Contains(freq)) throw new ErpException("Tần suất không hợp lệ.");
                    if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_routes where id = @rid and company_id = @companyId)", new { rid, companyId }, tx))
                        throw new ErpException("Tuyến không thuộc đơn vị.");
                    await conn.ExecuteAsync("""
                        insert into dms_route_outlets(route_id, partner_id, weekday, freq, seq)
                        values (@rid, @partnerId, @wd, @freq, coalesce((select max(seq) from dms_route_outlets where route_id = @rid and weekday = @wd), 0) + 1)
                        """, new { rid, partnerId, wd, freq }, tx);
                }
                // Ảnh mặt tiền gửi kèm đề xuất thành ảnh của điểm bán (315).
                await conn.ExecuteAsync("update attachments set dms_outlet_id = @partnerId, dms_request_id = null where dms_request_id = @id", new { partnerId, id }, tx);
                await Audit.WriteAsync(conn, tx, companyId, userId, "create", "partners", partnerId, $"Điểm bán mới {code} {name} (đề xuất #{id})");
            }
            await conn.ExecuteAsync("""
                update dms_outlet_requests set status = 'approved', partner_id = @partnerId, decided_by = @userId, decided_at = now(), decision_note = @note where id = @id
                """, new { partnerId, userId, note = DmsStore.Clean(i.Note, 500, "Ghi chú"), id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "approve", "dms_outlet_requests", id, q.Kind == "coords" ? "Đổi toạ độ điểm bán" : "Điểm bán mới");
            await tx.CommitAsync();
            return Results.Ok(new { partner_id = partnerId });
        }).RequirePerm(Perm.DmsView);

        g.MapPost("/requests/{id:int}/reject", async (HttpContext ctx, Db db, int id, DmsRejectInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var note = DmsStore.Clean(i.Note, 500, "Lý do") ?? throw new ErpException("Nhập lý do từ chối.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var q = await conn.QuerySingleOrDefaultAsync<(int Id, string Status, int? AreaId)>("""
                select q.id, q.status, coalesce(q.area_id, r.area_id) from dms_outlet_requests q left join dms_routes r on r.id = q.route_id
                where q.id = @id and q.company_id = @companyId for update of q
                """, new { id, companyId }, tx);
            if (q.Id == 0) throw new ErpException("Không tìm thấy đề xuất.", 404);
            if (q.Status != "pending") throw new ErpException("Đề xuất đã được xử lý.", 409);
            await DmsStore.EnsureAreaAsync(ctx, conn, tx, q.AreaId);
            await conn.ExecuteAsync("update dms_outlet_requests set status = 'rejected', decided_by = @userId, decided_at = now(), decision_note = @note where id = @id", new { userId, note, id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "reject", "dms_outlet_requests", id, note);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.DmsView);

        // ---------------- lần ghé
        g.MapGet("/visits", async (HttpContext ctx, Db db, DateTime? from, DateTime? to, int? userId, int? routeId, int? areaId) =>
        {
            var toDate = (to ?? WmsStore.Today()).Date;
            var fromDate = (from ?? toDate).Date;
            if (fromDate > toDate) throw new ErpException("Từ ngày sau đến ngày.");
            if ((toDate - fromDate).TotalDays > 92) throw new ErpException("Xem tối đa 3 tháng.");
            await using var conn = await db.OpenAsync();
            var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
            return Results.Ok(await conn.QueryAsync($"""
                select v.id, v.visit_date, v.user_id, coalesce(nullif(u.full_name, ''), u.username) as user_name, r.code as route_code, p.id as partner_id, p.code as partner_code,
                       p.name as partner_name, a.name as area_name, v.checkin_at, v.checkout_at,
                       case when v.checkout_at is not null then round(extract(epoch from v.checkout_at - v.checkin_at) / 60)::int end as minutes,
                       v.in_route, v.off_hours, v.off_site, v.distance_m, v.first_location, v.checkin_lat, v.checkin_lng, v.result, rs.name as reason, v.note,
                       o.id as order_id, o.source as order_source, o.order_no, o.total_amount, o.status as order_status, v.order_hold,
                       nd.id as distributor_id, np.name as distributor_name,
                       (select count(*) from attachments x where x.dms_visit_id = v.id)::int as photos,
                       (select count(*) from dms_visit_stock s where s.visit_id = v.id)::int as stock_lines,
                       (select coalesce(sum(c.amount), 0) from dms_collections c where c.visit_id = v.id) as collected,
                       (select count(*) from dms_survey_responses x where x.visit_id = v.id)::int as surveys,
                       (select count(*) from dms_returns x where x.visit_id = v.id)::int as returns
                from dms_visits v join users u on u.id = v.user_id join partners p on p.id = v.partner_id left join dms_outlets ot on ot.partner_id = v.partner_id
                left join dms_areas a on a.id = ot.area_id left join dms_routes r on r.id = v.route_id left join dms_reasons rs on rs.id = v.reason_id left join dms_visit_orders o on o.visit_id = v.id
                left join dms_npp_orders nn on nn.id = v.npp_order_id left join dms_distributors nd on nd.id = nn.distributor_id left join partners np on np.id = nd.partner_id
                where v.company_id = @c and v.visit_date between @fromDate::date and @toDate::date and {AreaFilter("ot", "r")}
                  and (@userId::int is null or v.user_id = @userId) and (@routeId::int is null or v.route_id = @routeId) and (@areaId::int is null or ot.area_id = @areaId)
                order by v.visit_date desc, user_name, v.checkin_at limit 20000
                """, new { c = ctx.CompanyId(), fromDate, toDate, areas, userId, routeId, areaId }));
        }).RequirePerm(Perm.DmsView);

        g.MapGet("/visits/{id:long}", async (HttpContext ctx, Db db, long id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var area = await conn.QuerySingleOrDefaultAsync<(long Id, int? AreaId, int? RouteArea)>("""
                select v.id, o.area_id, r.area_id from dms_visits v left join dms_outlets o on o.partner_id = v.partner_id left join dms_routes r on r.id = v.route_id
                where v.id = @id and v.company_id = @companyId
                """, new { id, companyId });
            if (area.Id == 0) throw new ErpException("Không tìm thấy lần ghé.", 404);
            var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
            if (areas is not null && !(area.AreaId is int a1 && areas.Contains(a1)) && !(area.RouteArea is int a2 && areas.Contains(a2)))
                throw new ErpException("Bạn không phụ trách khu vực của lần ghé này.", 403);
            return Results.Ok(new
            {
                stock = await conn.QueryAsync("""
                    select i.code, i.name, i.unit, s.quantity, s.par_qty from dms_visit_stock s join items i on i.id = s.item_id where s.visit_id = @id order by i.code
                    """, new { id }),
                order_lines = await conn.QueryAsync("""
                    select i.code, i.name, coalesce(l.uom, i.unit) as unit, coalesce(nullif(l.uom_qty, 0), l.quantity) as quantity, coalesce(nullif(l.uom_price, 0), l.unit_price) as unit_price,
                           l.amount, l.discount_amount, l.vat_amount, pr.code as promotion
                    from dms_visits v join order_lines l on l.order_id = v.order_id join items i on i.id = l.item_id left join promotions pr on pr.id = l.promotion_id
                    where v.id = @id
                    union all
                    select i.code, i.name, coalesce(l.uom, i.unit), coalesce(l.uom_quantity, l.quantity),
                           case when l.uom_quantity > 0 then round(l.amount / l.uom_quantity, 2) else l.unit_price end, l.amount, l.discount, l.vat, pr.code
                    from dms_visits v join dms_npp_order_lines l on l.order_id = v.npp_order_id join items i on i.id = l.item_id left join promotions pr on pr.id = l.promotion_id
                    where v.id = @id
                    """, new { id }),
                collections = await conn.QueryAsync("""
                    select c.id, c.amount, c.note, x.id as voucher_id, x.voucher_no, x.status from dms_collections c left join vouchers x on x.id = c.voucher_id where c.visit_id = @id
                    """, new { id }),
                surveys = await conn.QueryAsync("""
                    select s.code, s.name, q.seq, q.text, q.kind, a.value_text, a.value_num, a.attachment_id
                    from dms_survey_responses x join dms_surveys s on s.id = x.survey_id join dms_survey_answers a on a.response_id = x.id
                    join dms_survey_questions q on q.id = a.question_id
                    where x.visit_id = @id order by s.code, q.seq
                    """, new { id }),
                returns = await conn.QueryAsync("""
                    select q.id, q.status, q.note, x.voucher_no, i.code, i.name, i.unit, l.quantity, l.lot_no, l.reason
                    from dms_returns q join dms_return_lines l on l.return_id = q.id join items i on i.id = l.item_id left join vouchers x on x.id = q.voucher_id
                    where q.visit_id = @id order by q.id, l.line_no
                    """, new { id }),
            });
        }).RequirePerm(Perm.DmsView);

        // ---------------- tiền thu tại điểm bán
        g.MapGet("/collections", async (HttpContext ctx, Db db, bool? all, DateTime? from, DateTime? to) =>
        {
            await using var conn = await db.OpenAsync();
            var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
            var toDate = (to ?? WmsStore.Today()).Date;
            var fromDate = (from ?? toDate.AddDays(-30)).Date;
            return Results.Ok(await conn.QueryAsync($"""
                select c.id, c.created_at, v.visit_date, c.user_id, coalesce(nullif(u.full_name, ''), u.username) as user_name, p.code as partner_code, p.name as partner_name,
                       c.amount, c.note, c.voucher_id, x.voucher_no, x.status as voucher_status, x.posting_date
                from dms_collections c join dms_visits v on v.id = c.visit_id join users u on u.id = c.user_id join partners p on p.id = c.partner_id
                left join vouchers x on x.id = c.voucher_id left join dms_outlets ot on ot.partner_id = c.partner_id left join dms_routes r on r.id = v.route_id
                where c.company_id = @c and {AreaFilter("ot", "r")}
                  and (case when @all then v.visit_date between @fromDate::date and @toDate::date else x.status = 'draft' end)
                order by c.created_at desc limit 5000
                """, new { c = ctx.CompanyId(), areas, all = all == true, fromDate, toDate }));
        }).RequirePerm(Perm.DmsView);

        // Thủ quỹ nhận tiền nhân viên nộp: ghi sổ phiếu thu (kiểm tra kỳ khoá, quy trình duyệt như ghi sổ phiếu thu ở màn chứng từ).
        g.MapPost("/collections/{id:int}/confirm", async (HttpContext ctx, Db db, VoucherService vs, int id) =>
        {
            var companyId = ctx.CompanyId();
            (int Id, long? VoucherId, string? Status) c;
            // Đọc xong trả kết nối: ghi sổ tự mở kết nối riêng.
            await using (var conn = await db.OpenAsync())
                c = await conn.QuerySingleOrDefaultAsync<(int Id, long? VoucherId, string? Status)>("""
                    select c.id, c.voucher_id, x.status from dms_collections c left join vouchers x on x.id = c.voucher_id where c.id = @id and c.company_id = @companyId
                    """, new { id, companyId });
            if (c.Id == 0) throw new ErpException("Không tìm thấy khoản thu.", 404);
            if (c.VoucherId is not long vid) throw new ErpException("Phiếu thu của khoản này đã bị xoá.", 409);
            if (c.Status != "draft") throw new ErpException("Phiếu thu đã ghi sổ.", 409);
            await vs.SetPostedAsync(companyId, ctx.UserId(), vid, true);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);
    }

    private sealed class ReqRow
    {
        public int Id { get; set; }
        public string Kind { get; set; } = "";
        public string Status { get; set; } = "";
        public int UserId { get; set; }
        public int? PartnerId { get; set; }
        public string? Name { get; set; }
        public string? OwnerName { get; set; }
        public string? Phone { get; set; }
        public string? Address { get; set; }
        public string? TaxCode { get; set; }
        public int? OutletTypeId { get; set; }
        public int? AreaId { get; set; }
        public int? RouteId { get; set; }
        public int? Weekday { get; set; }
        public decimal? Lat { get; set; }
        public decimal? Lng { get; set; }
    }
}
