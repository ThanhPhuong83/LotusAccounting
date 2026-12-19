using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record DmsCoachScoreInput(int CriterionId, int Score, string? Note);
public sealed record DmsCoachingInput(DateTime? CoachDate, int UserId, int? RouteId, int Outlets, string? Note, List<DmsCoachScoreInput>? Scores);
public sealed record DmsFocusInput(List<int>? ItemIds);
public sealed record DmsTargetRow(int UserId, int? Outlets, int? FocusOutlets);
public sealed record DmsTargetsInput(int Year, int Month, List<DmsTargetRow>? Rows);

/// <summary>
/// Bán hàng hiện trường đợt 2 (311), giám sát: bản đồ các lần ghé trong ngày (đã ghé / chưa ghé / ngoài tuyến / xa điểm bán), phiếu ghé cùng chấm điểm,
/// chỉ số theo nhân viên / tuyến / khu vực / ngày, chỉ tiêu tháng (số điểm có mua, điểm mua hàng trọng điểm; doanh số theo chỉ tiêu đang có), độ phủ hàng trọng điểm.
/// Người có quyền xem nhưng không có quyền thiết lập chỉ thấy khu vực mình phụ trách (và khu vực con).
/// </summary>
public static class DmsMonitorEndpoints
{
    internal static readonly CrudSpec CriteriaSpec = new("/coach-criteria", "dms_coach_criteria", "tiêu chí ghé cùng",
        [new("code", "Mã", Required: true, MaxLength: 30), new("name", "Tiêu chí", Required: true, MaxLength: 200), new("max_score", "Điểm tối đa", FieldType.Int, Required: true),
         new("is_active", "Đang dùng", FieldType.Bool)],
        "select id, code, name, max_score, is_active from dms_coach_criteria where company_id = @company_id order by code",
        (_, _, v) => v.GetValueOrDefault("max_score") is int m && m is >= 1 and <= 100 ? Task.CompletedTask : throw new ErpException("Điểm tối đa từ 1 đến 100."));

    private const int MaxDays = 92;

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/dms").RequireAuthorization().CompanyScope();
        SimpleCrud.Map(g, CriteriaSpec, Perm.DmsView, Perm.DmsManage);

        // ---------------- bản đồ giám sát trong ngày
        g.MapGet("/monitor", async (HttpContext ctx, Db db, IConfiguration cfg, DateTime? date, int? userId) =>
        {
            var companyId = ctx.CompanyId();
            var day = (date ?? WmsStore.Today()).Date;
            await using var conn = await db.OpenAsync();
            var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
            var routes = await RoutesAsync(conn, companyId, areas);
            var hist = await HistoryAsync(conn, routes.Select(r => r.Id).ToArray());
            var plan = (await RouteOutletsAsync(conn, routes.Select(r => r.Id).ToArray()))
                .Where(x => DmsRules.PlannedOn(day, x.Weekday, x.Freq))
                .Select(x => (x, r: routes.First(r => r.Id == x.RouteId)))
                .Where(p => p.r.IsActive)
                .Select(p => (p.x.PartnerId, p.r.Code, p.x.Seq, User: DmsRules.RouteUserOn(hist[p.r.Id].ToList(), p.r.UserId, day)))
                .Where(p => p.User is int && (userId is null || p.User == userId))
                .GroupBy(p => (p.PartnerId, p.User)).Select(x => x.OrderBy(p => p.Code).ThenBy(p => p.Seq).First()).ToList();
            var visits = (await conn.QueryAsync<MonitorVisit>($"""
                select v.id as "Id", v.user_id as "UserId", v.partner_id as "PartnerId", v.checkin_at as "CheckinAt", v.checkout_at as "CheckoutAt",
                       v.checkin_lat as "CheckinLat", v.checkin_lng as "CheckinLng", v.distance_m as "DistanceM", v.in_route as "InRoute", v.off_site as "OffSite",
                       v.result as "Result", rs.name as "Reason", o.order_no as "OrderNo", case when o.status <> 'cancelled' then o.total_amount * o.exchange_rate end as "Amount"
                from dms_visits v left join dms_outlets ot on ot.partner_id = v.partner_id left join dms_routes r on r.id = v.route_id
                left join dms_reasons rs on rs.id = v.reason_id left join dms_visit_orders o on o.visit_id = v.id
                where v.company_id = @companyId and v.visit_date = @day::date and {AreaFilter}
                  and (@userId::int is null or v.user_id = @userId)
                order by v.checkin_at
                """, new { companyId, day, areas, userId })).ToList();
            var pids = plan.Select(p => p.PartnerId).Union(visits.Select(v => v.PartnerId)).ToArray();
            var outlets = (await conn.QueryAsync<(int Id, string Code, string Name, string? Address, decimal? Lat, decimal? Lng)>("""
                select p.id, p.code, p.name, p.address, o.lat, o.lng from partners p join dms_outlets o on o.partner_id = p.id where p.id = any(@pids)
                """, new { pids })).ToDictionary(x => x.Id);
            var uids = plan.Select(p => p.User!.Value).Union(visits.Select(v => v.UserId)).Distinct().ToArray();
            var names = await UserNamesAsync(conn, uids);
            var points = new List<object>();
            foreach (var u in uids)
            {
                var mine = visits.Where(v => v.UserId == u).ToList();
                var planned = plan.Where(p => p.User == u).ToList();
                foreach (var p in planned)
                {
                    var o = outlets[p.PartnerId];
                    var vs = mine.Where(v => v.PartnerId == p.PartnerId).ToList();
                    points.Add(new { user_id = u, partner_id = o.Id, o.Code, o.Name, o.Address, o.Lat, o.Lng, planned = true, route_code = p.Code, p.Seq,
                        status = vs.Count == 0 ? "not_visited" : "visited", off_site = vs.Any(v => v.OffSite), visits = vs.Select(Shape) });
                }
                foreach (var grp in mine.Where(v => planned.All(p => p.PartnerId != v.PartnerId)).GroupBy(v => v.PartnerId))
                {
                    var o = outlets[grp.Key];
                    points.Add(new { user_id = u, partner_id = o.Id, o.Code, o.Name, o.Address, o.Lat, o.Lng, planned = false, route_code = (string?)null, Seq = 0,
                        status = "off_route", off_site = grp.Any(v => v.OffSite), visits = grp.Select(Shape) });
                }
            }
            var users = uids.Select(u =>
            {
                var mine = visits.Where(v => v.UserId == u).ToList();
                var planned = plan.Where(p => p.User == u).Select(p => p.PartnerId).ToHashSet();
                var open = mine.FirstOrDefault(v => v.CheckoutAt is null);
                return new
                {
                    user_id = u, user_name = names.GetValueOrDefault(u, "?"), planned = planned.Count, visited = planned.Count(pid => mine.Any(v => v.PartnerId == pid)),
                    off_route = mine.Where(v => !planned.Contains(v.PartnerId)).Select(v => v.PartnerId).Distinct().Count(),
                    off_site = mine.Count(v => v.OffSite), orders = mine.Count(v => v.OrderNo is not null && v.Amount is not null), amount = mine.Sum(v => v.Amount ?? 0),
                    first_in = mine.Count == 0 ? null : (DateTime?)mine.Min(v => v.CheckinAt),
                    last_out = mine.Where(v => v.CheckoutAt is not null).Select(v => v.CheckoutAt).Max(),
                    now_at = open is null ? null : outlets[open.PartnerId].Name,
                };
            }).OrderBy(x => x.user_name).ToList();
            return Results.Ok(new
            {
                date = day, users, points,
                tiles = string.IsNullOrWhiteSpace(cfg["Dms:MapTiles"]) ? null : cfg["Dms:MapTiles"]!.Trim(),
                attribution = cfg["Dms:MapAttribution"]?.Trim(),
            });
        }).RequirePerm(Perm.DmsView);

        // ---------------- ghé cùng, chấm điểm
        g.MapGet("/coach-staff", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
            return Results.Ok(await conn.QueryAsync("""
                select r.id as route_id, r.code as route_code, r.name as route_name, r.user_id, coalesce(nullif(u.full_name, ''), u.username) as user_name
                from dms_routes r join users u on u.id = r.user_id
                where r.company_id = @c and r.is_active and (@areas::int[] is null or r.area_id = any(@areas)) order by user_name, r.code
                """, new { c = ctx.CompanyId(), areas }));
        }).RequirePerm(Perm.DmsView);

        g.MapGet("/coachings", async (HttpContext ctx, Db db, DateTime? from, DateTime? to) =>
        {
            var toDate = (to ?? WmsStore.Today()).Date;
            var fromDate = (from ?? toDate.AddDays(-30)).Date;
            if (fromDate > toDate) throw new ErpException("Từ ngày sau đến ngày.");
            await using var conn = await db.OpenAsync();
            var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
            return Results.Ok(await conn.QueryAsync("""
                select c.id, c.coach_date, c.supervisor_id, coalesce(nullif(s.full_name, ''), s.username) as supervisor_name, c.user_id,
                       coalesce(nullif(u.full_name, ''), u.username) as user_name, c.route_id, r.code as route_code, c.outlets, c.total_score, c.max_total,
                       case when c.max_total > 0 then round(c.total_score * 100.0 / c.max_total, 1) end as percent, c.note, c.updated_at
                from dms_coachings c join users s on s.id = c.supervisor_id join users u on u.id = c.user_id left join dms_routes r on r.id = c.route_id
                where c.company_id = @c and c.coach_date between @fromDate::date and @toDate::date
                  and (@areas::int[] is null or c.supervisor_id = @me or exists(select 1 from dms_routes x where x.user_id = c.user_id and x.area_id = any(@areas)))
                order by c.coach_date desc, c.id desc limit 5000
                """, new { c = ctx.CompanyId(), fromDate, toDate, areas, me = ctx.UserId() }));
        }).RequirePerm(Perm.DmsView);

        g.MapGet("/coachings/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await LoadCoachingAsync(ctx, conn, null, id, false);
            return Results.Ok(await conn.QueryAsync("""
                select s.criterion_id, k.code, k.name, k.max_score, s.score, s.note from dms_coaching_scores s join dms_coach_criteria k on k.id = s.criterion_id
                where s.coaching_id = @id order by k.code
                """, new { id }));
        }).RequirePerm(Perm.DmsView);

        g.MapPost("/coachings", async (HttpContext ctx, Db db, DmsCoachingInput i) => Results.Ok(new { id = await SaveCoachingAsync(ctx, db, null, i) })).RequirePerm(Perm.DmsView);
        g.MapPut("/coachings/{id:int}", async (HttpContext ctx, Db db, int id, DmsCoachingInput i) => Results.Ok(new { id = await SaveCoachingAsync(ctx, db, id, i) })).RequirePerm(Perm.DmsView);
        g.MapDelete("/coachings/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await LoadCoachingAsync(ctx, conn, tx, id, true);
            await conn.ExecuteAsync("delete from dms_coachings where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "delete", "dms_coachings", id);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.DmsView);

        // ---------------- chỉ số
        g.MapGet("/kpi", async (HttpContext ctx, Db db, DateTime? from, DateTime? to, string? by) =>
        {
            var toDate = (to ?? WmsStore.Today()).Date;
            var fromDate = (from ?? new DateTime(toDate.Year, toDate.Month, 1)).Date;
            if (fromDate > toDate) throw new ErpException("Từ ngày sau đến ngày.");
            if ((toDate - fromDate).TotalDays >= MaxDays) throw new ErpException("Xem tối đa 3 tháng.");
            var mode = by is "route" or "area" or "day" ? by : "user";
            await using var conn = await db.OpenAsync();
            var k = await KpiAsync(ctx, conn, fromDate, toDate, mode);
            return Results.Ok(k);
        }).RequirePerm(Perm.DmsView);

        // ---------------- hàng trọng điểm
        g.MapGet("/focus-items", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select i.id, i.code, i.name, i.unit from dms_focus_items f join items i on i.id = f.item_id where f.company_id = @c order by i.code
                """, new { c = ctx.CompanyId() }));
        }).RequirePerm(Perm.DmsView);

        g.MapPut("/focus-items", async (HttpContext ctx, Db db, DmsFocusInput i) =>
        {
            var companyId = ctx.CompanyId();
            var ids = (i.ItemIds ?? []).Distinct().ToArray();
            if (ids.Length > 200) throw new ErpException("Tối đa 200 mặt hàng trọng điểm.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (await conn.ExecuteScalarAsync<int>("select count(*)::int from items where company_id = @companyId and id = any(@ids)", new { companyId, ids }, tx) != ids.Length)
                throw new ErpException("Mặt hàng không thuộc đơn vị.");
            await conn.ExecuteAsync("delete from dms_focus_items where company_id = @companyId", new { companyId }, tx);
            await conn.ExecuteAsync("insert into dms_focus_items(company_id, item_id) select @companyId, unnest(@ids)", new { companyId, ids }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "dms_focus_items", companyId, $"{ids.Length} mặt hàng trọng điểm");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.DmsManage);

        // Độ phủ từng mặt hàng trọng điểm: số điểm bán (trong phạm vi xem) có đơn mua mặt hàng trong kỳ / tổng điểm bán đang bán.
        g.MapGet("/focus-coverage", async (HttpContext ctx, Db db, DateTime? from, DateTime? to, int? areaId) =>
        {
            var toDate = (to ?? WmsStore.Today()).Date;
            var fromDate = (from ?? new DateTime(toDate.Year, toDate.Month, 1)).Date;
            if (fromDate > toDate) throw new ErpException("Từ ngày sau đến ngày.");
            if ((toDate - fromDate).TotalDays > 366) throw new ErpException("Xem tối đa một năm.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
            var total = await conn.ExecuteScalarAsync<int>("""
                select count(*)::int from dms_outlets o where o.company_id = @companyId and o.status = 'active' and (@areas::int[] is null or o.area_id = any(@areas))
                  and (@areaId::int is null or o.area_id = @areaId)
                """, new { companyId, areas, areaId });
            // Đơn của đơn vị và đơn thứ cấp của nhà phân phối (314) cho điểm bán đang hoạt động trong phạm vi.
            var rows = await conn.QueryAsync("""
                with x as (
                    select ord.partner_id, l.item_id, l.quantity from orders ord join order_lines l on l.order_id = ord.id join dms_outlets o on o.partner_id = ord.partner_id
                    where ord.company_id = @companyId and ord.kind = 'SO' and ord.status <> 'cancelled' and ord.order_date between @fromDate::date and @toDate::date
                      and l.unit_price > 0 and o.status = 'active' and (@areas::int[] is null or o.area_id = any(@areas)) and (@areaId::int is null or o.area_id = @areaId)
                    union all
                    select n.partner_id, l.item_id, l.quantity from dms_npp_orders n join dms_npp_order_lines l on l.order_id = n.id join dms_outlets o on o.partner_id = n.partner_id
                    where n.company_id = @companyId and n.status <> 'cancelled' and n.order_date between @fromDate::date and @toDate::date
                      and not l.gift and o.status = 'active' and (@areas::int[] is null or o.area_id = any(@areas)) and (@areaId::int is null or o.area_id = @areaId))
                select i.id, i.code, i.name, i.unit,
                       (select count(distinct x.partner_id) from x where x.item_id = i.id)::int as outlets,
                       (select coalesce(sum(x.quantity), 0) from x where x.item_id = i.id) as quantity
                from dms_focus_items f join items i on i.id = f.item_id where f.company_id = @companyId order by i.code
                """, new { companyId, fromDate, toDate, areas, areaId });
            return Results.Ok(new { total, rows });
        }).RequirePerm(Perm.DmsView);

        // ---------------- chỉ tiêu tháng
        g.MapGet("/targets", async (HttpContext ctx, Db db, int year, int month) =>
        {
            if (month is < 1 or > 12 || year is < 2000 or > 2100) throw new ErpException("Tháng không hợp lệ.");
            await using var conn = await db.OpenAsync();
            return Results.Ok(await TargetsAsync(ctx, conn, year, month));
        }).RequirePerm(Perm.DmsView);

        g.MapPut("/targets", async (HttpContext ctx, Db db, DmsTargetsInput i) =>
        {
            var companyId = ctx.CompanyId();
            if (i.Month is < 1 or > 12 || i.Year is < 2000 or > 2100) throw new ErpException("Tháng không hợp lệ.");
            var rows = i.Rows ?? [];
            if (rows.Count > 2000) throw new ErpException("Tối đa 2.000 nhân viên.");
            if (rows.GroupBy(r => r.UserId).Any(x => x.Count() > 1)) throw new ErpException("Nhân viên lặp lại.");
            if (rows.Any(r => r.Outlets is <= 0 or > 1_000_000 || r.FocusOutlets is <= 0 or > 1_000_000)) throw new ErpException("Chỉ tiêu số điểm phải lớn hơn 0 (để trống nếu không giao).");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            foreach (var r in rows)
            {
                if (r.Outlets is null && r.FocusOutlets is null)
                {
                    await conn.ExecuteAsync("delete from dms_targets where company_id = @companyId and year = @Year and month = @Month and user_id = @UserId",
                        new { companyId, i.Year, i.Month, r.UserId }, tx);
                    continue;
                }
                if (!await conn.ExecuteScalarAsync<bool>("""
                        select exists(select 1 from users x where x.id = @UserId and (x.is_admin or exists(select 1 from user_companies c where c.user_id = x.id and c.company_id = @companyId)))
                        """, new { r.UserId, companyId }, tx))
                    throw new ErpException("Nhân viên không thuộc đơn vị.");
                await conn.ExecuteAsync("""
                    insert into dms_targets(company_id, year, month, user_id, outlets, focus_outlets, updated_by)
                    values (@companyId, @Year, @Month, @UserId, @Outlets, @FocusOutlets, @by)
                    on conflict (company_id, year, month, user_id) do update set outlets = excluded.outlets, focus_outlets = excluded.focus_outlets,
                        updated_by = excluded.updated_by, updated_at = now()
                    """, new { companyId, i.Year, i.Month, r.UserId, r.Outlets, r.FocusOutlets, by = ctx.UserId() }, tx);
            }
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "dms_targets", companyId, $"Chỉ tiêu tháng {i.Month}/{i.Year}: {rows.Count} nhân viên");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.DmsManage);
    }

    private const string AreaFilter = "(@areas::int[] is null or ot.area_id = any(@areas) or r.area_id = any(@areas))";

    private static object Shape(MonitorVisit v) => new
    {
        id = v.Id, checkin_at = v.CheckinAt, checkout_at = v.CheckoutAt, checkin_lat = v.CheckinLat, checkin_lng = v.CheckinLng, distance_m = v.DistanceM,
        in_route = v.InRoute, off_site = v.OffSite, result = v.Result, reason = v.Reason, order_no = v.OrderNo, amount = v.Amount,
    };

    private sealed class MonitorVisit
    {
        public long Id { get; set; }
        public int UserId { get; set; }
        public int PartnerId { get; set; }
        public DateTime CheckinAt { get; set; }
        public DateTime? CheckoutAt { get; set; }
        public decimal? CheckinLat { get; set; }
        public decimal? CheckinLng { get; set; }
        public int? DistanceM { get; set; }
        public bool InRoute { get; set; }
        public bool OffSite { get; set; }
        public string? Result { get; set; }
        public string? Reason { get; set; }
        public string? OrderNo { get; set; }
        public decimal? Amount { get; set; }
    }

    private sealed record RouteRow(int Id, string Code, string Name, int? AreaId, int? UserId, int? SalespersonId, bool IsActive);
    private sealed record RouteOutlet(int RouteId, int PartnerId, int Weekday, string Freq, int Seq, int? AreaId);

    private static async Task<List<RouteRow>> RoutesAsync(NpgsqlConnection conn, int companyId, int[]? areas)
        => (await conn.QueryAsync<(int Id, string Code, string Name, int? AreaId, int? UserId, int? SalespersonId, bool IsActive)>("""
               select id, code, name, area_id, user_id, salesperson_id, is_active from dms_routes
               where company_id = @companyId and (@areas::int[] is null or area_id = any(@areas)) order by code
               """, new { companyId, areas })).Select(r => new RouteRow(r.Id, r.Code, r.Name, r.AreaId, r.UserId, r.SalespersonId, r.IsActive)).ToList();

    private static async Task<ILookup<int, (DateTime Day, int? UserId)>> HistoryAsync(NpgsqlConnection conn, int[] routeIds)
        => (await conn.QueryAsync<(int RouteId, DateTime Day, int? UserId)>("""
               select route_id, (changed_at at time zone 'Asia/Ho_Chi_Minh')::date::timestamp, user_id from dms_route_history where route_id = any(@routeIds) order by changed_at
               """, new { routeIds })).ToLookup(x => x.RouteId, x => (x.Day, x.UserId));

    private static async Task<List<RouteOutlet>> RouteOutletsAsync(NpgsqlConnection conn, int[] routeIds)
        => (await conn.QueryAsync<(int RouteId, int PartnerId, int Weekday, string Freq, int Seq, int? AreaId)>("""
               select ro.route_id, ro.partner_id, ro.weekday, ro.freq, ro.seq, o.area_id from dms_route_outlets ro join dms_outlets o on o.partner_id = ro.partner_id
               where ro.route_id = any(@routeIds) and o.status = 'active'
               """, new { routeIds })).Select(x => new RouteOutlet(x.RouteId, x.PartnerId, x.Weekday, x.Freq, x.Seq, x.AreaId)).ToList();

    private static async Task<Dictionary<int, string>> UserNamesAsync(NpgsqlConnection conn, int[] ids)
        => (await conn.QueryAsync<(int Id, string Name)>("select id, coalesce(nullif(full_name, ''), username) from users where id = any(@ids)", new { ids }))
            .ToDictionary(x => x.Id, x => x.Name);

    // ------------------------------------------------------------ ghé cùng

    private static async Task<(int SupervisorId, int UserId)> LoadCoachingAsync(HttpContext ctx, NpgsqlConnection conn, NpgsqlTransaction? tx, int id, bool edit)
    {
        var c = await conn.QuerySingleOrDefaultAsync<(int Id, int SupervisorId, int UserId)>(
            "select id, supervisor_id, user_id from dms_coachings where id = @id and company_id = @companyId" + (edit ? " for update" : ""),
            new { id, companyId = ctx.CompanyId() }, tx);
        if (c.Id == 0) throw new ErpException("Không tìm thấy phiếu ghé cùng.", 404);
        if (edit)
        {
            if (c.SupervisorId != ctx.UserId() && !ctx.User.HasPerm(Perm.DmsManage))
                throw new ErpException("Chỉ người chấm hoặc người thiết lập bán hàng hiện trường sửa / xoá được phiếu ghé cùng.", 403);
        }
        else if (c.SupervisorId != ctx.UserId()) await EnsureStaffAsync(ctx, conn, tx, c.UserId);
        return (c.SupervisorId, c.UserId);
    }

    /// <summary>Nhân viên có tuyến thuộc khu vực người dùng phụ trách (người thiết lập: mọi nhân viên).</summary>
    private static async Task EnsureStaffAsync(HttpContext ctx, NpgsqlConnection conn, NpgsqlTransaction? tx, int userId)
    {
        var areas = await DmsStore.VisibleAreasAsync(ctx, conn, tx);
        if (areas is null) return;
        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_routes where company_id = @c and user_id = @userId and area_id = any(@areas))",
                new { c = ctx.CompanyId(), userId, areas }, tx))
            throw new ErpException("Nhân viên không có tuyến thuộc khu vực bạn phụ trách.", 403);
    }

    private static async Task<int> SaveCoachingAsync(HttpContext ctx, Db db, int? id, DmsCoachingInput i)
    {
        var (companyId, me) = (ctx.CompanyId(), ctx.UserId());
        var day = (i.CoachDate ?? WmsStore.Today()).Date;
        if (day > WmsStore.Today()) throw new ErpException("Ngày ghé cùng không được sau hôm nay.");
        if (i.Outlets is < 0 or > 200) throw new ErpException("Số điểm ghé cùng từ 0 đến 200.");
        if (i.UserId == me) throw new ErpException("Không tự chấm cho chính mình.");
        var scores = i.Scores ?? [];
        if (scores.Count == 0) throw new ErpException("Chấm ít nhất một tiêu chí.");
        if (scores.GroupBy(s => s.CriterionId).Any(x => x.Count() > 1)) throw new ErpException("Tiêu chí lặp lại.");
        var note = DmsStore.Clean(i.Note, 1000, "Nhận xét");
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        if (id is int x0) await LoadCoachingAsync(ctx, conn, tx, x0, true);
        await EnsureStaffAsync(ctx, conn, tx, i.UserId);
        if (i.RouteId is int rid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_routes where id = @rid and company_id = @companyId)", new { rid, companyId }, tx))
            throw new ErpException("Tuyến không thuộc đơn vị.");
        var crit = (await conn.QueryAsync<(int Id, string Code, int Max, bool IsActive)>("select id, code, max_score, is_active from dms_coach_criteria where company_id = @companyId",
            new { companyId }, tx)).ToDictionary(x => x.Id);
        foreach (var s in scores)
        {
            if (!crit.TryGetValue(s.CriterionId, out var k)) throw new ErpException("Tiêu chí không thuộc đơn vị.");
            if (s.Score < 0 || s.Score > k.Max) throw new ErpException($"Tiêu chí {k.Code}: điểm từ 0 đến {k.Max}.");
            DmsStore.Clean(s.Note, 300, $"Ghi chú tiêu chí {k.Code}");
        }
        var total = scores.Sum(s => s.Score);
        var max = scores.Sum(s => crit[s.CriterionId].Max);
        var args = new { companyId, day, me, i.UserId, i.RouteId, i.Outlets, total, max, note, id };
        var cid = id ?? await conn.ExecuteScalarAsync<int>("""
            insert into dms_coachings(company_id, coach_date, supervisor_id, user_id, route_id, outlets, total_score, max_total, note)
            values (@companyId, @day::date, @me, @UserId, @RouteId, @Outlets, @total, @max, @note) returning id
            """, args, tx);
        if (id is not null)
            await conn.ExecuteAsync("""
                update dms_coachings set coach_date = @day::date, user_id = @UserId, route_id = @RouteId, outlets = @Outlets, total_score = @total, max_total = @max,
                    note = @note, updated_at = now() where id = @id
                """, args, tx);
        await conn.ExecuteAsync("delete from dms_coaching_scores where coaching_id = @cid", new { cid }, tx);
        foreach (var s in scores)
            await conn.ExecuteAsync("insert into dms_coaching_scores(coaching_id, criterion_id, score, note) values (@cid, @CriterionId, @Score, @n)",
                new { cid, s.CriterionId, s.Score, n = DmsStore.Clean(s.Note, 300, "Ghi chú") }, tx);
        await Audit.WriteAsync(conn, tx, companyId, me, id is null ? "create" : "update", "dms_coachings", cid, $"Ghé cùng ngày {day:dd/MM/yyyy}: {total}/{max} điểm");
        await tx.CommitAsync();
        return cid;
    }

    // ------------------------------------------------------------ chỉ số

    private sealed class KVisit
    {
        public long Id { get; set; }
        public DateTime Day { get; set; }
        public int UserId { get; set; }
        public int? RouteId { get; set; }
        public int PartnerId { get; set; }
        public int? AreaId { get; set; }
        public bool InRoute { get; set; }
        public DateTime CheckinAt { get; set; }
        public DateTime? CheckoutAt { get; set; }
        public bool Ordered { get; set; }
        public decimal Amount { get; set; }
        public int Items { get; set; }
    }

    private sealed record KPlan(DateTime Day, int RouteId, int PartnerId, int User, int? AreaId);

    /// <summary>
    /// Chỉ số theo nhân viên / tuyến / khu vực / ngày. Điểm phải ghé lấy theo lịch hiện tại của tuyến và người giữ tuyến từng ngày (lịch sử giao tuyến);
    /// đã ghé = có lần ghé của chính người đó vào điểm đó trong ngày. Đơn thành công = lần ghé có đơn chưa huỷ. Độ phủ = điểm có đơn bán (mọi nguồn) trong kỳ / điểm đang bán
    /// của nhóm (nhân viên: điểm các tuyến đang giữ; tuyến: điểm của tuyến; khu vực: điểm của khu vực; ngày: mọi điểm trong phạm vi xem). Điểm mua mới = đơn đầu tiên trong kỳ.
    /// </summary>
    private static async Task<object> KpiAsync(HttpContext ctx, NpgsqlConnection conn, DateTime from, DateTime to, string mode)
    {
        var companyId = ctx.CompanyId();
        var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
        var routes = await RoutesAsync(conn, companyId, areas);
        var rids = routes.Select(r => r.Id).ToArray();
        var hist = await HistoryAsync(conn, rids);
        var ro = await RouteOutletsAsync(conn, rids);
        var plan = new List<KPlan>();
        foreach (var r in routes.Where(r => r.IsActive))
        {
            var h = hist[r.Id].ToList();
            foreach (var x in ro.Where(x => x.RouteId == r.Id))
                foreach (var d in DmsRules.PlannedDays(from, to, x.Weekday, x.Freq))
                    if (DmsRules.RouteUserOn(h, r.UserId, d) is int u) plan.Add(new(d, r.Id, x.PartnerId, u, x.AreaId));
        }
        plan = plan.GroupBy(p => (p.Day, p.PartnerId, p.User)).Select(g => g.OrderBy(p => routes.First(r => r.Id == p.RouteId).Code).First()).ToList();
        var visits = (await conn.QueryAsync<KVisit>($"""
            select v.id as "Id", v.visit_date::timestamp as "Day", v.user_id as "UserId", v.route_id as "RouteId", v.partner_id as "PartnerId", ot.area_id as "AreaId",
                   v.in_route as "InRoute", v.checkin_at as "CheckinAt", v.checkout_at as "CheckoutAt",
                   (o.id is not null and o.status <> 'cancelled') as "Ordered", coalesce(case when o.status <> 'cancelled' then o.total_amount * o.exchange_rate end, 0) as "Amount",
                   coalesce(case when o.source = 'SO' then (select count(distinct l.item_id) from order_lines l where l.order_id = o.id and l.unit_price > 0)
                                 else (select count(distinct l.item_id) from dms_npp_order_lines l where l.order_id = o.id and not l.gift) end, 0)::int as "Items"
            from dms_visits v left join dms_outlets ot on ot.partner_id = v.partner_id left join dms_routes r on r.id = v.route_id left join dms_visit_orders o on o.visit_id = v.id
            where v.company_id = @companyId and v.visit_date between @from::date and @to::date and {AreaFilter}
            """, new { companyId, from, to, areas })).ToList();
        var outlets = (await conn.QueryAsync<(int Id, int? AreaId)>("""
            select partner_id, area_id from dms_outlets where company_id = @companyId and status = 'active' and (@areas::int[] is null or area_id = any(@areas))
            """, new { companyId, areas })).ToList();
        var pids = outlets.Select(o => o.Id).ToArray();
        var buys = (await conn.QueryAsync<(int PartnerId, DateTime Day)>("""
            select distinct partner_id, order_date::timestamp from orders where company_id = @companyId and kind = 'SO' and status <> 'cancelled'
              and order_date between @from::date and @to::date and partner_id = any(@pids)
            """, new { companyId, from, to, pids })).ToList();
        var firstBuy = (await conn.QueryAsync<(int PartnerId, DateTime Day)>("""
            select partner_id, min(order_date)::timestamp from orders where company_id = @companyId and kind = 'SO' and status <> 'cancelled' and partner_id = any(@pids) group by partner_id
            """, new { companyId, pids })).ToDictionary(x => x.PartnerId, x => x.Day);

        string Key(int? id) => id?.ToString() ?? "0";
        Func<KPlan, string> pk = mode switch { "route" => p => Key(p.RouteId), "area" => p => Key(p.AreaId), "day" => p => p.Day.ToString("yyyy-MM-dd"), _ => p => Key(p.User) };
        Func<KVisit, string> vk = mode switch { "route" => v => Key(v.RouteId), "area" => v => Key(v.AreaId), "day" => v => v.Day.ToString("yyyy-MM-dd"), _ => v => Key(v.UserId) };
        var allOutlets = outlets.Select(o => o.Id).ToHashSet();
        HashSet<int> OutletsOf(string key) => mode switch
        {
            "user" => routes.Where(r => r.IsActive && Key(r.UserId) == key).SelectMany(r => ro.Where(x => x.RouteId == r.Id).Select(x => x.PartnerId)).Where(allOutlets.Contains).ToHashSet(),
            "route" => ro.Where(x => Key(x.RouteId) == key).Select(x => x.PartnerId).Where(allOutlets.Contains).ToHashSet(),
            "area" => outlets.Where(o => Key(o.AreaId) == key).Select(o => o.Id).ToHashSet(),
            _ => allOutlets,
        };
        HashSet<int> BuyersOf(string key) => (mode == "day" ? buys.Where(b => b.Day.ToString("yyyy-MM-dd") == key) : buys).Select(b => b.PartnerId).ToHashSet();
        bool NewIn(int pid, string key) => firstBuy.TryGetValue(pid, out var d) && (mode == "day" ? d.ToString("yyyy-MM-dd") == key : d >= from && d <= to);

        object Row(string key, string label, List<KPlan> ps, List<KVisit> vs, HashSet<int> pool, Func<int, bool> isNew, HashSet<int> buyers)
        {
            var visitedKeys = vs.Select(v => (v.Day, v.PartnerId, v.UserId)).ToHashSet();
            var ordered = vs.Where(v => v.Ordered).ToList();
            var bought = pool.Count(buyers.Contains);
            var userDays = vs.GroupBy(v => (v.UserId, v.Day)).ToList();
            var closed = vs.Where(v => v.CheckoutAt is not null).ToList();
            var minutes = closed.Sum(v => (v.CheckoutAt!.Value - v.CheckinAt).TotalMinutes);
            return new
            {
                key, label, planned = ps.Count, planned_visited = ps.Count(p => visitedKeys.Contains((p.Day, p.PartnerId, p.User))),
                visit_rate = ps.Count == 0 ? (decimal?)null : decimal.Round(ps.Count(p => visitedKeys.Contains((p.Day, p.PartnerId, p.User))) * 100m / ps.Count, 1),
                visits = vs.Count, in_route = vs.Count(v => v.InRoute), off_route = vs.Count(v => !v.InRoute),
                orders = ordered.Count, success_rate = vs.Count == 0 ? (decimal?)null : decimal.Round(ordered.Count * 100m / vs.Count, 1),
                amount = ordered.Sum(v => v.Amount), items_per_order = ordered.Count == 0 ? (decimal?)null : decimal.Round((decimal)ordered.Average(v => v.Items), 1),
                outlets = pool.Count, buyers = bought, coverage = pool.Count == 0 ? (decimal?)null : decimal.Round(bought * 100m / pool.Count, 1),
                new_buyers = pool.Count(p => buyers.Contains(p) && isNew(p)),
                work_days = userDays.Count,
                first_in = DmsRules.AvgTime(userDays.Select(g => ShopfloorStore.Vn(g.Min(v => v.CheckinAt).ToUniversalTime()).TimeOfDay)),
                last_out = DmsRules.AvgTime(userDays.Where(g => g.Any(v => v.CheckoutAt is not null))
                    .Select(g => ShopfloorStore.Vn(g.Where(v => v.CheckoutAt is not null).Max(v => v.CheckoutAt!.Value).ToUniversalTime()).TimeOfDay)),
                minutes = (int)Math.Round(minutes), avg_minutes = closed.Count == 0 ? (decimal?)null : decimal.Round((decimal)(minutes / closed.Count), 1),
            };
        }

        var keys = plan.Select(pk).Union(visits.Select(vk)).ToList();
        if (mode == "user") keys = keys.Union(routes.Where(r => r.IsActive && r.UserId is not null).Select(r => Key(r.UserId))).ToList();
        if (mode == "route") keys = keys.Union(routes.Where(r => r.IsActive).Select(r => Key(r.Id))).ToList();
        var labels = mode switch
        {
            "user" => (await UserNamesAsync(conn, keys.Select(int.Parse).ToArray())).ToDictionary(x => x.Key.ToString(), x => x.Value),
            "route" => routes.ToDictionary(r => r.Id.ToString(), r => $"{r.Code} · {r.Name}"),
            "area" => (await conn.QueryAsync<(int Id, string Code, string Name)>("select id, code, name from dms_areas where company_id = @companyId", new { companyId }))
                .ToDictionary(a => a.Id.ToString(), a => $"{a.Code} · {a.Name}"),
            _ => new Dictionary<string, string>(),
        };
        string Label(string k) => mode == "day" ? k : labels.GetValueOrDefault(k, mode == "route" ? "(ngoài tuyến)" : mode == "area" ? "(chưa có khu vực)" : "?");
        var rows = keys.OrderBy(k => mode == "day" ? k : Label(k), StringComparer.CurrentCulture)
            .Select(k => Row(k, Label(k), plan.Where(p => pk(p) == k).ToList(), visits.Where(v => vk(v) == k).ToList(), OutletsOf(k), p => NewIn(p, k), BuyersOf(k)))
            .ToList();
        var total = Row("all", "Cộng", plan, visits, allOutlets, p => firstBuy.TryGetValue(p, out var d) && d >= from && d <= to, buys.Select(b => b.PartnerId).ToHashSet());
        return new { from, to, by = mode, rows, total };
    }

    // ------------------------------------------------------------ chỉ tiêu tháng

    /// <summary>
    /// Chỉ tiêu và thực hiện tháng theo nhân viên: số điểm có mua, số điểm mua hàng trọng điểm (điểm các tuyến đang giữ), giá trị đơn của nhân viên,
    /// doanh số theo chỉ tiêu đang có (chỉ tiêu tháng của nhân viên bán hàng ghi trên tuyến — doanh thu thuần hoá đơn như màn Chỉ tiêu doanh số).
    /// </summary>
    private static async Task<object> TargetsAsync(HttpContext ctx, NpgsqlConnection conn, int year, int month)
    {
        var companyId = ctx.CompanyId();
        var from = new DateTime(year, month, 1);
        var to = from.AddMonths(1).AddDays(-1);
        var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
        var routes = (await RoutesAsync(conn, companyId, areas)).Where(r => r.IsActive).ToList();
        var ro = await RouteOutletsAsync(conn, routes.Select(r => r.Id).ToArray());
        var targets = (await conn.QueryAsync<(int UserId, int? Outlets, int? FocusOutlets)>(
            "select user_id, outlets, focus_outlets from dms_targets where company_id = @companyId and year = @year and month = @month", new { companyId, year, month }))
            .ToDictionary(x => x.UserId);
        var users = routes.Where(r => r.UserId is not null).Select(r => r.UserId!.Value).Union(areas is null ? targets.Keys : []).Distinct().ToArray();
        var names = await UserNamesAsync(conn, users);
        var pids = ro.Select(x => x.PartnerId).Distinct().ToArray();
        var buyers = (await conn.QueryAsync<int>("""
            select distinct partner_id from orders where company_id = @companyId and kind = 'SO' and status <> 'cancelled' and order_date between @from::date and @to::date and partner_id = any(@pids)
            union
            select distinct partner_id from dms_npp_orders where company_id = @companyId and status <> 'cancelled' and order_date between @from::date and @to::date and partner_id = any(@pids)
            """, new { companyId, from, to, pids })).ToHashSet();
        var focusBuyers = (await conn.QueryAsync<int>("""
            select distinct o.partner_id from orders o join order_lines l on l.order_id = o.id join dms_focus_items f on f.item_id = l.item_id and f.company_id = o.company_id
            where o.company_id = @companyId and o.kind = 'SO' and o.status <> 'cancelled' and o.order_date between @from::date and @to::date and o.partner_id = any(@pids) and l.unit_price > 0
            union
            select distinct n.partner_id from dms_npp_orders n join dms_npp_order_lines l on l.order_id = n.id join dms_focus_items f on f.item_id = l.item_id and f.company_id = n.company_id
            where n.company_id = @companyId and n.status <> 'cancelled' and n.order_date between @from::date and @to::date and n.partner_id = any(@pids) and not l.gift
            """, new { companyId, from, to, pids })).ToHashSet();
        var orderValue = (await conn.QueryAsync<(int UserId, decimal Amount)>("""
            select v.user_id, coalesce(sum(o.total_amount * o.exchange_rate), 0) from dms_visits v join dms_visit_orders o on o.visit_id = v.id
            where v.company_id = @companyId and v.visit_date between @from::date and @to::date and o.status <> 'cancelled' and v.user_id = any(@users) group by v.user_id
            """, new { companyId, from, to, users })).ToDictionary(x => x.UserId, x => x.Amount);
        var rows = new List<object>();
        foreach (var u in users.OrderBy(u => names.GetValueOrDefault(u, "?"), StringComparer.CurrentCulture))
        {
            var mine = routes.Where(r => r.UserId == u).ToList();
            var pool = ro.Where(x => mine.Any(r => r.Id == x.RouteId)).Select(x => x.PartnerId).ToHashSet();
            var sps = mine.Where(r => r.SalespersonId is not null).Select(r => r.SalespersonId!.Value).Distinct().ToArray();
            decimal? revTarget = null, revActual = null;
            if (sps.Length > 0)
            {
                revTarget = await conn.ExecuteScalarAsync<decimal?>("""
                    select sum(amount) from crm_targets where company_id = @companyId and year = @year and period_kind = 'month' and period_no = @month
                      and scope = 'salesperson' and metric = 'revenue' and subject_id = any(@sps)
                    """, new { companyId, year, month, sps });
                revActual = 0;
                foreach (var sp in sps) revActual += (await CrmTargetEndpoints.MeasureAsync(conn, companyId, "salesperson", sp, "revenue", from, to)).Actual;
            }
            var t = targets.GetValueOrDefault(u);
            var bought = pool.Count(buyers.Contains);
            var focus = pool.Count(focusBuyers.Contains);
            rows.Add(new
            {
                user_id = u, user_name = names.GetValueOrDefault(u, "?"), routes = string.Join(", ", mine.Select(r => r.Code)), outlets_total = pool.Count,
                outlets_target = t.Outlets, outlets_actual = bought, outlets_percent = t.Outlets is int a && a > 0 ? decimal.Round(bought * 100m / a, 1) : (decimal?)null,
                focus_target = t.FocusOutlets, focus_actual = focus, focus_percent = t.FocusOutlets is int b && b > 0 ? decimal.Round(focus * 100m / b, 1) : (decimal?)null,
                order_value = orderValue.GetValueOrDefault(u),
                revenue_target = revTarget, revenue_actual = revActual,
                revenue_percent = revTarget is decimal rt && rt > 0 ? decimal.Round(revActual!.Value * 100 / rt, 1) : (decimal?)null,
                salespeople = sps.Length,
            });
        }
        return new
        {
            year, month, from, to, rows,
            focus_items = await conn.ExecuteScalarAsync<int>("select count(*)::int from dms_focus_items where company_id = @companyId", new { companyId }),
            can_manage = ctx.User.HasPerm(Perm.DmsManage),
        };
    }
}
