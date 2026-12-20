using Dapper;
using Npgsql;
using QRCoder;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record ShopfloorSettingsInput(bool Enabled);
public sealed record WorkerInput(string? Code, string? Name, string? Team, string? Pin, bool IsActive = true, string? BadgeNo = null, bool IsLeader = false);
public sealed record LoginModeInput(string? Mode);
public sealed record StationInput(string? Code, string? Name, string? Kind, int? WorkCenterId, int? AssetId, bool IsActive = true);
public sealed record DowntimeReasonInput(string? Code, string? Name, bool Planned, bool Maintenance, bool IsActive = true);
public sealed record ShiftBreakInput(string? Start, string? End);
public sealed record ShiftInput(string? Code, string? Name, string? Start, string? End, int BreakMinutes, List<int>? WorkCenterIds, List<ShiftBreakInput>? Breaks = null);
public sealed record ShiftsInput(List<ShiftInput>? Shifts);
public sealed record DowntimeEditInput(int? ReasonId, string? Note);

/// <summary>Điều hành xưởng (274), phần văn phòng: bật tắt, công nhân, trạm, lý do dừng, ca, tình hình xưởng, gọi hỗ trợ, dừng máy, OEE, phiếu công đoạn có mã QR.</summary>
public static class ShopfloorEndpoints
{
    private static string? Clean(string? s, int max, string label)
    {
        s = string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        return s?.Length > max ? throw new ErpException($"{label} tối đa {max} ký tự.") : s;
    }

    private static async Task EnsureOnAsync(NpgsqlConnection conn, int companyId)
    {
        if (!await ShopfloorStore.OnAsync(conn, null, companyId)) throw new ErpException("Đơn vị chưa bật điều hành xưởng. Quản trị bật ở Hệ thống › Phân hệ sử dụng.");
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/shopfloor").RequireAuthorization().CompanyScope();

        g.MapGet("/settings", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(new { enabled = await ShopfloorStore.OnAsync(conn, null, ctx.CompanyId()),
                station_login = await conn.ExecuteScalarAsync<string?>("select station_login from company_settings where company_id = @c", new { c = ctx.CompanyId() }) ?? "pin" });
        });

        // Cách đăng nhập ở trạm: pin (mã nhân viên + PIN) hoặc badge (chỉ quét thẻ, mã thẻ riêng từng người).
        g.MapPut("/login-mode", async (HttpContext ctx, Db db, LoginModeInput i) =>
        {
            if (i.Mode is not ("pin" or "badge")) throw new ErpException("Cách đăng nhập: pin (mã nhân viên và PIN) hoặc badge (quét thẻ).");
            await using var conn = await db.OpenAsync();
            if (i.Mode == "badge" && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_workers where company_id = @c and is_active and badge_no is not null)", new { c = ctx.CompanyId() }))
                throw new ErpException("Chưa công nhân nào có mã thẻ: khai mã thẻ ở thẻ Công nhân trước.");
            await conn.ExecuteAsync("""
                insert into company_settings(company_id, station_login, updated_by, updated_at) values (@c, @Mode, @u, now())
                on conflict (company_id) do update set station_login = excluded.station_login, updated_by = excluded.updated_by, updated_at = now()
                """, new { c = ctx.CompanyId(), i.Mode, u = ctx.UserId() });
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "update", "company_settings", ctx.CompanyId(), $"Đăng nhập ở trạm: {(i.Mode == "badge" ? "quét thẻ" : "mã nhân viên và PIN")}");
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        g.MapPut("/settings", async (HttpContext ctx, Db db, ShopfloorSettingsInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            if (!i.Enabled && await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_runs where company_id = @companyId and status <> 'done') or exists(select 1 from shopfloor_downtimes where company_id = @companyId and ended_at is null)", new { companyId }))
                throw new ErpException("Còn việc đang làm hoặc máy đang dừng ở trạm. Kết thúc trước khi tắt.", 409);
            await conn.ExecuteAsync("""
                insert into company_settings(company_id, shopfloor, updated_by, updated_at) values (@companyId, @Enabled, @u, now())
                on conflict (company_id) do update set shopfloor = excluded.shopfloor, updated_by = excluded.updated_by, updated_at = now()
                """, new { companyId, i.Enabled, u = ctx.UserId() });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", "company_settings", companyId, $"Điều hành xưởng: {(i.Enabled ? "bật" : "tắt")}");
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // ---------------- công nhân
        g.MapGet("/workers", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select k.id, k.code, k.name, k.team, k.is_active, k.is_leader, k.badge_no, k.pin_hash is not null as has_pin, k.locked_until > now() as locked,
                       (select s.code from shopfloor_logins l join shopfloor_stations s on s.id = l.station_id where l.worker_id = k.id and l.logout_at is null) as station_code
                from shopfloor_workers k where k.company_id = @c order by k.code
                """, new { c = ctx.CompanyId() }));
        }).RequirePerm(Perm.VoucherView);
        g.MapPost("/workers", (HttpContext ctx, Db db, WorkerInput i) => SaveWorkerAsync(ctx, db, null, i)).RequirePerm(Perm.CatEdit);
        g.MapPut("/workers/{id:int}", (HttpContext ctx, Db db, int id, WorkerInput i) => SaveWorkerAsync(ctx, db, id, i)).RequirePerm(Perm.CatEdit);
        g.MapDelete("/workers/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await OwnRecord.EnsureAsync(conn, null, "shopfloor_workers", id, ctx.CompanyId(), "Không tìm thấy công nhân.");
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_logins where worker_id = @id) or exists(select 1 from production_report_workers where worker_id = @id or confirmed_worker_id = @id) or exists(select 1 from production_worker_output_history where worker_id = @id)", new { id }))
                throw new ErpException("Công nhân đã có số liệu ở xưởng. Bỏ chọn Đang làm thay vì xoá.", 409);
            if (await conn.ExecuteAsync("delete from shopfloor_workers where id = @id and company_id = @c", new { id, c = ctx.CompanyId() }) == 0) throw new ErpException("Không tìm thấy công nhân.", 404);
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        // ---------------- trạm
        g.MapGet("/stations", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select s.id, s.code, s.name, s.kind, s.work_center_id, w.code as work_center_code, s.asset_id, a.code as asset_code, s.token_hint, s.is_active, s.last_seen
                from shopfloor_stations s left join work_centers w on w.id = s.work_center_id left join fixed_assets a on a.id = s.asset_id where s.company_id = @c order by s.kind desc, s.code
                """, new { c = ctx.CompanyId() }));
        }).RequirePerm(Perm.VoucherView);
        g.MapPost("/stations", (HttpContext ctx, Db db, StationInput i) => SaveStationAsync(ctx, db, null, i)).RequirePerm(Perm.SysAdmin);
        g.MapPut("/stations/{id:int}", (HttpContext ctx, Db db, int id, StationInput i) => SaveStationAsync(ctx, db, id, i)).RequirePerm(Perm.SysAdmin);
        g.MapPost("/stations/{id:int}/token", async (HttpContext ctx, Db db, int id) =>
        {
            var token = ShopfloorStore.NewToken();
            await using var conn = await db.OpenAsync();
            if (await conn.ExecuteAsync("update shopfloor_stations set token_hash = @h, token_hint = @hint where id = @id and company_id = @c", new { h = ShopfloorStore.HashToken(token), hint = token[..6], id, c = ctx.CompanyId() }) == 0)
                throw new ErpException("Không tìm thấy trạm.", 404);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "token", "shopfloor_stations", id, "Cấp lại mã trạm");
            return Results.Ok(new { token });
        }).RequirePerm(Perm.SysAdmin);
        g.MapDelete("/stations/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await OwnRecord.EnsureAsync(conn, null, "shopfloor_stations", id, ctx.CompanyId(), "Không tìm thấy trạm.");
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_runs where station_id = @id) or exists(select 1 from shopfloor_downtimes where station_id = @id) or exists(select 1 from shopfloor_andon where station_id = @id)", new { id }))
                throw new ErpException("Trạm đã có số liệu. Bỏ chọn Đang dùng thay vì xoá.", 409);
            if (await conn.ExecuteAsync("delete from shopfloor_stations where id = @id and company_id = @c", new { id, c = ctx.CompanyId() }) == 0) throw new ErpException("Không tìm thấy trạm.", 404);
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // ---------------- lý do dừng
        g.MapGet("/reasons", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("select r.id, r.code, r.name, r.planned, r.maintenance, r.is_active, exists(select 1 from shopfloor_downtimes d where d.reason_id = r.id) as used from downtime_reasons r where r.company_id = @c order by r.planned, r.code", new { c = ctx.CompanyId() }));
        }).RequirePerm(Perm.VoucherView);
        g.MapPost("/reasons", (HttpContext ctx, Db db, DowntimeReasonInput i) => SaveReasonAsync(ctx, db, null, i)).RequirePerm(Perm.CatEdit);
        g.MapPut("/reasons/{id:int}", (HttpContext ctx, Db db, int id, DowntimeReasonInput i) => SaveReasonAsync(ctx, db, id, i)).RequirePerm(Perm.CatEdit);
        g.MapDelete("/reasons/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await OwnRecord.EnsureAsync(conn, null, "downtime_reasons", id, ctx.CompanyId(), "Không tìm thấy lý do.");
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_downtimes where reason_id = @id)", new { id })) throw new ErpException("Lý do đã dùng. Bỏ chọn Đang dùng thay vì xoá.", 409);
            if (await conn.ExecuteAsync("delete from downtime_reasons where id = @id and company_id = @c", new { id, c = ctx.CompanyId() }) == 0) throw new ErpException("Không tìm thấy lý do.", 404);
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        // ---------------- ca làm việc
        g.MapGet("/shifts", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync("""
                select s.id, s.code, s.name, to_char(s.start_time, 'HH24:MI') as start, to_char(s.end_time, 'HH24:MI') as end, s.break_minutes,
                       coalesce((select array_agg(c.work_center_id order by c.work_center_id) from shopfloor_shift_centers c where c.shift_id = s.id), '{}') as work_center_ids,
                       (select coalesce(json_agg(json_build_object('start', to_char(b.start_time, 'HH24:MI'), 'end', to_char(b.end_time, 'HH24:MI')) order by b.start_time), '[]')::text from shopfloor_shift_breaks b where b.shift_id = s.id) as breaks
                from shopfloor_shifts s where s.company_id = @c order by s.start_time
                """, new { c = ctx.CompanyId() })).ToList();
            foreach (var r in rows) ((IDictionary<string, object?>)r)["breaks"] = System.Text.Json.Nodes.JsonNode.Parse((string)r.breaks);
            return Results.Ok(rows);
        }).RequirePerm(Perm.VoucherView);
        g.MapPut("/shifts", async (HttpContext ctx, Db db, ShiftsInput i) =>
        {
            var companyId = ctx.CompanyId();
            var list = i.Shifts ?? [];
            if (list.GroupBy(s => (s.Code ?? "").Trim()).Any(x => x.Count() > 1)) throw new ErpException("Mã ca bị trùng.");
            var parsed = list.Select(s =>
            {
                var code = Clean(s.Code, 20, "Mã ca") ?? throw new ErpException("Nhập mã ca.");
                if (string.Equals(code, Overtime.Code, StringComparison.OrdinalIgnoreCase)) throw new ErpException($"Mã ca \"{Overtime.Code}\" dành cho làm thêm giờ ngoài ca, hãy đặt mã khác.");
                if (!TimeSpan.TryParse(s.Start, out var a) || !TimeSpan.TryParse(s.End, out var b) || a >= TimeSpan.FromDays(1) || b >= TimeSpan.FromDays(1)) throw new ErpException($"Ca {code}: giờ bắt đầu, kết thúc dạng 06:00.");
                var len = (b > a ? b - a : b + TimeSpan.FromDays(1) - a).TotalMinutes;
                // Giờ nghỉ có giờ cụ thể: nằm trong ca, không chồng nhau; số phút nghỉ = tổng các khoảng.
                var brs = new List<(TimeSpan S, TimeSpan E, double From)>();
                foreach (var x in s.Breaks ?? [])
                {
                    if (!TimeSpan.TryParse(x.Start, out var bs) || !TimeSpan.TryParse(x.End, out var be) || bs >= TimeSpan.FromDays(1) || be >= TimeSpan.FromDays(1) || bs == be) throw new ErpException($"Ca {code}: giờ nghỉ dạng 10:00 đến 10:15.");
                    var from = (bs >= a ? bs - a : bs + TimeSpan.FromDays(1) - a).TotalMinutes;
                    var dur = (be > bs ? be - bs : be + TimeSpan.FromDays(1) - bs).TotalMinutes;
                    if (from + dur > len) throw new ErpException($"Ca {code}: giờ nghỉ {x.Start}–{x.End} phải nằm trong ca.");
                    brs.Add((bs, be, from));
                }
                var sorted = brs.OrderBy(x => x.From).ToList();
                for (var n = 1; n < sorted.Count; n++)
                    if (sorted[n].From < sorted[n - 1].From + ((sorted[n - 1].E > sorted[n - 1].S ? sorted[n - 1].E - sorted[n - 1].S : sorted[n - 1].E + TimeSpan.FromDays(1) - sorted[n - 1].S).TotalMinutes))
                        throw new ErpException($"Ca {code}: giờ nghỉ bị chồng nhau.");
                var breakMinutes = brs.Count > 0 ? (int)Math.Round(sorted.Sum(x => (x.E > x.S ? x.E - x.S : x.E + TimeSpan.FromDays(1) - x.S).TotalMinutes)) : s.BreakMinutes;
                if (breakMinutes < 0 || breakMinutes >= len) throw new ErpException($"Ca {code}: thời gian nghỉ phải nhỏ hơn độ dài ca.");
                return (code, name: Clean(s.Name, 100, "Tên ca") ?? code, a, b, BreakMinutes: breakMinutes, wcs: (s.WorkCenterIds ?? []).Distinct().ToArray(), brs: sorted.Select(x => (x.S, x.E)).ToList());
            }).ToList();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var wcIds = parsed.SelectMany(p => p.wcs).Distinct().ToArray();
            if (wcIds.Length > await conn.ExecuteScalarAsync<int>("select count(*)::int from work_centers where company_id = @companyId and id = any(@wcIds)", new { companyId, wcIds }, tx)) throw new ErpException("Có trung tâm không thuộc đơn vị.");
            await conn.ExecuteAsync("delete from shopfloor_shifts where company_id = @companyId", new { companyId }, tx);
            foreach (var p in parsed)
            {
                var sid = await conn.ExecuteScalarAsync<int>("insert into shopfloor_shifts(company_id, code, name, start_time, end_time, break_minutes) values (@companyId, @code, @name, @a, @b, @BreakMinutes) returning id",
                    new { companyId, p.code, p.name, p.a, p.b, p.BreakMinutes }, tx);
                await conn.ExecuteAsync("insert into shopfloor_shift_centers(shift_id, work_center_id) values (@sid, @w)", p.wcs.Select(w => new { sid, w }).ToList(), tx);
                await conn.ExecuteAsync("insert into shopfloor_shift_breaks(shift_id, start_time, end_time) values (@sid, @S, @E)", p.brs.Select(x => new { sid, x.S, x.E }).ToList(), tx);
            }
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "shopfloor_shifts", companyId, $"{parsed.Count} ca làm việc");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        // ---------------- tình hình xưởng, gọi hỗ trợ, dừng máy
        g.MapGet("/floor", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await ShopfloorStore.FloorAsync(conn, ctx.CompanyId()));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/andon", async (HttpContext ctx, Db db, bool? open, DateTime? from, DateTime? to) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await ShopfloorStore.AndonAsync(conn, ctx.CompanyId(), open ?? true, from is DateTime f ? ShopfloorStore.Utc(f.Date) : null, to is DateTime t ? ShopfloorStore.Utc(t.Date.AddDays(1)) : null));
        }).RequirePerm(Perm.VoucherView);
        g.MapPost("/andon/{id:int}/accept", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            if (await conn.ExecuteAsync("update shopfloor_andon set accepted_at = now(), accepted_by = @u where id = @id and company_id = @c and accepted_at is null and done_at is null", new { id, c = ctx.CompanyId(), u = ctx.UserId() }) == 0)
                throw new ErpException("Lời gọi đã có người nhận hoặc đã xong.", 409);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherView);
        g.MapPost("/andon/{id:int}/done", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            if (await conn.ExecuteAsync("update shopfloor_andon set accepted_at = coalesce(accepted_at, now()), accepted_by = coalesce(accepted_by, @u), done_at = now(), done_by = @u where id = @id and company_id = @c and done_at is null", new { id, c = ctx.CompanyId(), u = ctx.UserId() }) == 0)
                throw new ErpException("Lời gọi đã xong.", 409);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/downtimes", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select d.id, d.started_at, d.ended_at, round(extract(epoch from (coalesce(d.ended_at, now()) - d.started_at)) / 60)::int as minutes, s.code as station_code, w.code as work_center_code, a.code as asset_code, s.asset_id,
                       d.reason_id, r.name as reason_name, r.planned, r.maintenance, k.name as worker_name, d.note, d.source, d.maintenance_order_id, mo.order_no as maintenance_order_no
                from shopfloor_downtimes d join shopfloor_stations s on s.id = d.station_id left join work_centers w on w.id = s.work_center_id left join fixed_assets a on a.id = s.asset_id
                left join downtime_reasons r on r.id = d.reason_id left join shopfloor_workers k on k.id = d.worker_id left join maintenance_orders mo on mo.id = d.maintenance_order_id
                where d.company_id = @c and d.started_at < @to and coalesce(d.ended_at, now()) > @from order by d.started_at desc limit 5000
                """, new { c = ctx.CompanyId(), from = ShopfloorStore.Utc(from.Date), to = ShopfloorStore.Utc(to.Date.AddDays(1)) }));
        }).RequirePerm(Perm.VoucherView);
        g.MapPut("/downtimes/{id:int}", async (HttpContext ctx, Db db, int id, DowntimeEditInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            if (i.ReasonId is int r && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from downtime_reasons where id = @r and company_id = @companyId)", new { r, companyId })) throw new ErpException("Lý do không thuộc đơn vị.");
            var old = await conn.QuerySingleOrDefaultAsync<(int? Reason, string? Note)>("select reason_id, note from shopfloor_downtimes where id = @id and company_id = @companyId", new { id, companyId });
            if (await conn.ExecuteAsync("update shopfloor_downtimes set reason_id = coalesce(@ReasonId, reason_id), note = @note where id = @id and company_id = @companyId", new { id, companyId, i.ReasonId, note = Clean(i.Note, 500, "Ghi chú") }) == 0)
                throw new ErpException("Không tìm thấy lần dừng máy.", 404);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", "shopfloor_downtimes", id, $"Sửa lý do dừng: {old.Reason} → {i.ReasonId}; ghi chú cũ: {old.Note}");
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // Lần dừng máy → lệnh bảo trì người dùng đã lập ở Bảo trì thiết bị (cùng máy của trạm).
        g.MapPut("/downtimes/{id:int}/maintenance-order", async (HttpContext ctx, Db db, int id, DowntimeOrderInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var ok = await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from shopfloor_downtimes d join shopfloor_stations s on s.id = d.station_id join maintenance_orders o on o.id = @MaintenanceOrderId and o.company_id = d.company_id and o.asset_id = s.asset_id
                              where d.id = @id and d.company_id = @companyId)
                """, new { id, companyId, i.MaintenanceOrderId });
            if (!ok) throw new ErpException("Lệnh bảo trì phải của máy gắn với trạm có lần dừng này.");
            await conn.ExecuteAsync("update shopfloor_downtimes set maintenance_order_id = @MaintenanceOrderId where id = @id", new { id, i.MaintenanceOrderId });
            return Results.Ok();
        }).RequirePerm(Perm.MaintenanceEdit);

        // ---------------- OEE
        g.MapGet("/oee", async (HttpContext ctx, Db db, DateTime from, DateTime to, string? by) =>
        {
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            if ((to.Date - from.Date).TotalDays > 366) throw new ErpException("Xem tối đa một năm.");
            var key = by ?? "station";
            if (key is not ("station" or "center" or "day" or "shift")) throw new ErpException("Cách gộp không hợp lệ.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            return Results.Ok(await OeeAsync(conn, companyId, from.Date, to.Date, key));
        }).RequirePerm(Perm.VoucherView);

        // ---------------- phiếu công đoạn có mã QR
        g.MapGet("/orders/{id:int}/tickets.pdf", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var o = await conn.QuerySingleOrDefaultAsync<(string? Code, DateTime OrderDate, DateTime? Due)>("select code, order_date::timestamp, due_date::timestamp from production_orders where id = @id and company_id = @companyId", new { id, companyId });
            if (o.Code is null) throw new ErpException("Không tìm thấy lệnh sản xuất.", 404);
            var ops = (await conn.QueryAsync<(int Id, int Seq, string Name, string Center, string ItemCode, string ItemName, string Unit, decimal Qty, bool Qc)>("""
                select p.id, p.seq, p.name, w.code, i.code, i.name, i.unit, l.quantity, p.qc_required from production_order_operations p join work_centers w on w.id = p.work_center_id
                join production_order_lines l on l.id = p.line_id join items i on i.id = l.item_id where p.order_id = @id order by l.line_no, p.seq
                """, new { id })).ToList();
            if (ops.Count == 0) throw new ErpException("Lệnh chưa có công đoạn.");
            using var gen = new QRCodeGenerator();
            var tickets = ops.Select(p =>
            {
                using var data = gen.CreateQrCode($"OP:{p.Id}", QRCodeGenerator.ECCLevel.M);
                return new OpTicket($"OP:{p.Id}", new PngByteQRCode(data).GetGraphic(8), p.Seq, p.Name, p.Center, p.ItemCode, p.ItemName, p.Unit, p.Qty, p.Qc);
            }).ToList();
            return Results.File(VoucherPrint.OpTickets(o.Code, o.Due, tickets), Pdf.ContentType, $"PhieuCongDoan-{o.Code}.pdf");
        }).RequirePerm(Perm.VoucherView);
    }

    /// <summary>OEE theo trạm, trung tâm, ngày hoặc ca. Trung tâm chưa gắn ca: không có thời gian có kế hoạch, chỉ nêu hiệu suất và chất lượng.</summary>
    private static async Task<object> OeeAsync(NpgsqlConnection conn, int companyId, DateTime from, DateTime to, string by)
    {
        var stations = (await conn.QueryAsync<(int Id, string Code, string Name, int Wc, string WcCode)>("""
            select s.id, s.code, s.name, s.work_center_id, w.code from shopfloor_stations s join work_centers w on w.id = s.work_center_id where s.company_id = @companyId and s.kind = 'station'
            """, new { companyId })).ToList();
        var sc = await ShiftCalendar.LoadAsync(conn, null, companyId, from: from, to: to);
        var cals = await RoutingStore.CalendarsAsync(conn, null, companyId, stations.Select(s => s.Wc).Distinct());
        var runs = (await ShopfloorStore.RunsAsync(conn, companyId, from.AddDays(-1), to.AddDays(2))).ToLookup(r => r.StationId, r => r.Run);
        var downs = (await conn.QueryAsync<(int Station, DateTime Start, DateTime? End, bool? Planned, int? Reason, string? Name)>("""
            select d.station_id, d.started_at, d.ended_at, r.planned, d.reason_id, r.name from shopfloor_downtimes d left join downtime_reasons r on r.id = d.reason_id
            where d.company_id = @companyId and d.started_at < @to and coalesce(d.ended_at, now()) > @from
            """, new { companyId, from = ShopfloorStore.Utc(from.AddDays(-1)), to = ShopfloorStore.Utc(to.AddDays(2)) })).ToList();
        var logins = (await conn.QueryAsync<(int Station, DateTime From, DateTime? To)>("""
            select l.station_id, l.login_at, l.logout_at from shopfloor_logins l join shopfloor_stations s on s.id = l.station_id
            where s.company_id = @companyId and l.login_at < @to and coalesce(l.logout_at, now()) > @from
            """, new { companyId, from = ShopfloorStore.Utc(from.AddDays(-1)), to = ShopfloorStore.Utc(to.AddDays(2)) })).ToList();
        var now = ShopfloorStore.VnNow();
        var cells = new List<(string Key, string Name, OeeSum Sum)>();
        foreach (var s in stations)
        {
            var myRuns = runs[s.Id].ToList();
            var myDowns = downs.Where(d => d.Station == s.Id).Select(d => new OeeDown(new Span(ShopfloorStore.Vn(d.Start), d.End is DateTime e ? ShopfloorStore.Vn(e) : now), d.Planned == true)).ToList();
            // Ca của ngày làm việc + khung làm thêm giờ đã lên kế hoạch (292) — làm thêm là thời gian có kế hoạch.
            var windows = sc.Windows(s.Wc, from, to, d => cals.TryGetValue(s.Wc, out var c) && c.NormalCapacity(d) > 0);
            string K(DateTime day, string shift) => by switch { "station" => s.Code, "center" => s.WcCode, "day" => day.ToString("yyyy-MM-dd"), _ => shift };
            string N(DateTime day, string shift) => by switch { "station" => s.Name, "center" => s.WcCode, "day" => day.ToString("dd/MM/yyyy"), _ => shift == Overtime.Code ? "Làm thêm giờ" : $"Ca {shift}" };
            if (!sc.HasShifts(s.Wc))
            {
                // Trung tâm chưa gắn ca: không có thời gian có kế hoạch, chỉ nêu hiệu suất và chất lượng.
                for (var d = from; d <= to; d = d.AddDays(1))
                    if (Oee.Compute(new Span(d, d.AddDays(1)), 0, false, myRuns, myDowns) is var x && (x.Run > 0 || x.Total > 0)) cells.Add((K(d, "-"), N(d, "chưa khai ca"), x));
                continue;
            }
            // Ca không có hoạt động nào ở trạm (không ai đăng nhập, không chạy, không dừng) là ca không lên kế hoạch sản xuất ở trạm: không tính vào thời gian có kế hoạch (ISO 22400-2).
            var mySpans = logins.Where(l => l.Station == s.Id).Select(l => new Span(ShopfloorStore.Vn(l.From), l.To is DateTime e ? ShopfloorStore.Vn(e) : now))
                .Concat(myRuns.SelectMany(r => r.Running)).Concat(myDowns.Select(d => d.Span)).ToList();
            foreach (var w in windows.Where(w => w.Shift.Window.Start < now && mySpans.Any(x => x.Overlap(w.Shift.Window) > 0)))
                cells.Add((K(w.Day, w.Code), N(w.Day, w.Code), Oee.Compute(w.Shift.Window, w.Shift.BreakMinutes, true, myRuns, myDowns, w.Shift.Breaks)));
            // Chạy ngoài ca (làm thêm giờ): thời gian có kế hoạch bằng thời gian chạy.
            for (var d = from; d <= to; d = d.AddDays(1))
            {
                var spans = windows.Select(w => w.Shift.Window).ToList();
                var outside = myRuns.Select(r => r with { Running = [.. r.Running.SelectMany(x => Cut(x, spans))], End = spans.Any(w => r.End > w.Start && r.End <= w.End) ? DateTime.MinValue : r.End }).ToList();
                var x = Oee.Compute(new Span(d, d.AddDays(1)), 0, false, outside, []);
                if (x.Run > 0 || x.Total > 0) cells.Add((K(d, "ngoai"), N(d, "ngoài ca"), x with { Planned = x.Run }));
            }
        }
        // Khả dụng, OEE chỉ tính trên phần có ca; hiệu suất, chất lượng tính trên mọi lượt làm.
        object Row(string key, string name, List<OeeSum> list)
        {
            var all = list.Select(x => x with { Planned = 0 }).Aggregate(OeeSum.Zero, (a, b) => a.Add(b));
            var sh = list.Where(x => x.Planned is not null).ToList();
            var s = sh.Count == 0 ? null : sh.Aggregate(OeeSum.Zero, (a, b) => a.Add(b));
            return new
            {
                key, name, planned_minutes = s?.Planned is double p ? Math.Round(p) : (double?)null, run_minutes = Math.Round(all.Run), std_minutes = Math.Round(all.Std), total = all.Total, good = all.Good,
                unplanned_minutes = Math.Round(all.Unplanned), availability = s?.Availability, performance = all.Performance, quality = all.Quality, oee = s?.Value, partial = s is not null && sh.Count < list.Count,
            };
        }
        var rows = cells.GroupBy(c => c.Key).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => Row(g.Key, g.First().Name, [.. g.Select(x => x.Sum)])).ToList();
        var pareto = downs.Where(d => d.Planned != true && stations.Any(s => s.Id == d.Station))
            .Select(d => (Name: d.Name ?? "Chưa ghi lý do", Min: new Span(ShopfloorStore.Vn(d.Start), d.End is DateTime e ? ShopfloorStore.Vn(e) : now).Overlap(new Span(from, to.AddDays(1)))))
            .Where(x => x.Min > 0).GroupBy(x => x.Name).Select(g => new { name = g.Key, minutes = Math.Round(g.Sum(x => x.Min)), times = g.Count() }).OrderByDescending(x => x.minutes).ToList();
        var andon = await conn.QueryAsync("""
            select kind, count(*)::int as calls, round(avg(extract(epoch from (coalesce(accepted_at, done_at, now()) - called_at)) / 60), 1) as avg_wait_minutes, count(*) filter (where done_at is null)::int as open_calls
            from shopfloor_andon where company_id = @companyId and called_at >= @f and called_at < @t group by kind order by kind
            """, new { companyId, f = ShopfloorStore.Utc(from), t = ShopfloorStore.Utc(to.AddDays(1)) });
        var noShift = stations.Where(s => !sc.HasShifts(s.Wc)).Select(s => s.WcCode).Distinct().ToList();
        return new { total = Row("", "Tổng", [.. cells.Select(c => c.Sum)]), rows, downtime = pareto, andon, no_shift_centers = noShift };
    }

    /// <summary>Phần của khoảng chạy nằm ngoài các ca.</summary>
    private static IEnumerable<Span> Cut(Span s, List<Span> shifts)
    {
        var parts = new List<Span> { s };
        foreach (var w in shifts)
            parts = [.. parts.SelectMany(p => p.Overlap(w) <= 0 ? [p] : new[] { new Span(p.Start, w.Start), new Span(w.End, p.End) }.Where(x => x.Minutes > 0))];
        return parts;
    }

    /// <param name="wms">Gọi từ Quản lý kho theo việc (307): nhân viên kho dùng chung danh mục, không cần bật điều hành xưởng.</param>
    internal static async Task<IResult> SaveWorkerAsync(HttpContext ctx, Db db, int? id, WorkerInput i, bool wms = false)
    {
        var companyId = ctx.CompanyId();
        var code = Clean(i.Code, 50, "Mã nhân viên") ?? throw new ErpException("Nhập mã nhân viên.");
        var name = Clean(i.Name, 150, "Họ tên") ?? throw new ErpException("Nhập họ tên.");
        var pin = string.IsNullOrWhiteSpace(i.Pin) ? null : i.Pin.Trim();
        if (pin is not null && (pin.Length is < 4 or > 6 || !pin.All(char.IsDigit))) throw new ErpException("PIN gồm 4 đến 6 chữ số.");
        await using var conn = await db.OpenAsync();
        if (!wms) await EnsureOnAsync(conn, companyId);
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_workers where company_id = @companyId and code = @code and id <> coalesce(@id, 0))", new { companyId, code, id })) throw new ErpException($"Mã nhân viên {code} đã có.", 409);
        var badge = Clean(i.BadgeNo, 64, "Mã thẻ");
        if (badge is not null && await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_workers where company_id = @companyId and badge_no = @badge and id <> coalesce(@id, 0))", new { companyId, badge, id }))
            throw new ErpException($"Mã thẻ {badge} đã gán cho công nhân khác.", 409);
        var team = Clean(i.Team, 100, "Tổ");
        // Tổ trưởng (296): duyệt sản lượng của người cùng tổ tại trạm bằng PIN.
        if (i.IsLeader && team is null) throw new ErpException("Tổ trưởng phải có tổ: ghi tên tổ.");
        var row = new { id, companyId, code, name, team, hash = pin is null ? null : PasswordHasher.Hash(pin), i.IsActive, badge, i.IsLeader };
        if (id is null) id = await conn.ExecuteScalarAsync<int>("insert into shopfloor_workers(company_id, code, name, team, pin_hash, is_active, badge_no, is_leader) values (@companyId, @code, @name, @team, @hash, @IsActive, @badge, @IsLeader) returning id", row);
        else if (await conn.ExecuteAsync("update shopfloor_workers set code = @code, name = @name, team = @team, badge_no = @badge, is_leader = @IsLeader, pin_hash = coalesce(@hash, pin_hash), failed_count = case when @hash is null then failed_count else 0 end, locked_until = case when @hash is null then locked_until end, is_active = @IsActive where id = @id and company_id = @companyId", row) == 0)
            throw new ErpException("Không tìm thấy công nhân.", 404);
        if (!i.IsActive) await conn.ExecuteAsync("update shopfloor_logins set logout_at = now() where worker_id = @id and logout_at is null; update wms_logins set logout_at = now() where worker_id = @id and logout_at is null", new { id });
        await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", "shopfloor_workers", id, $"{code} {name}{(i.IsLeader ? ", tổ trưởng" : "")}{(pin is null ? "" : ", đặt PIN")}");
        return Results.Ok(new { id });
    }

    private static async Task<IResult> SaveStationAsync(HttpContext ctx, Db db, int? id, StationInput i)
    {
        var companyId = ctx.CompanyId();
        var code = Clean(i.Code, 30, "Mã trạm") ?? throw new ErpException("Nhập mã trạm.");
        var name = Clean(i.Name, 150, "Tên trạm") ?? throw new ErpException("Nhập tên trạm.");
        var kind = i.Kind ?? "station";
        if (kind is not ("station" or "board")) throw new ErpException("Loại trạm không hợp lệ.");
        if (kind == "station" && i.WorkCenterId is null) throw new ErpException("Chọn trung tâm công việc của trạm.");
        await using var conn = await db.OpenAsync();
        await EnsureOnAsync(conn, companyId);
        var wc = kind == "board" ? null : i.WorkCenterId;
        if (wc is int w && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from work_centers where id = @w and company_id = @companyId)", new { w, companyId })) throw new ErpException("Trung tâm không thuộc đơn vị.");
        var asset = kind == "board" ? null : i.AssetId;
        if (asset is int a && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from work_center_assets where asset_id = @a and work_center_id = @wc)", new { a, wc })) throw new ErpException("Máy không gắn với trung tâm đã chọn. Gắn máy ở Công đoạn & năng lực, thẻ Trung tâm công việc.");
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_stations where company_id = @companyId and code = @code and id <> coalesce(@id, 0))", new { companyId, code, id })) throw new ErpException($"Mã trạm {code} đã có.", 409);
        string? token = null;
        if (id is null)
        {
            token = ShopfloorStore.NewToken();
            id = await conn.ExecuteScalarAsync<int>("""
                insert into shopfloor_stations(company_id, code, name, kind, work_center_id, asset_id, token_hash, token_hint, is_active, created_by) values (@companyId, @code, @name, @kind, @wc, @asset, @h, @hint, @IsActive, @u) returning id
                """, new { companyId, code, name, kind, wc, asset, h = ShopfloorStore.HashToken(token), hint = token[..6], i.IsActive, u = ctx.UserId() });
        }
        else
        {
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_runs where station_id = @id and status <> 'done') and work_center_id is distinct from @wc from shopfloor_stations where id = @id", new { id, wc }))
                throw new ErpException("Trạm đang có việc chưa kết thúc nên không đổi trung tâm.", 409);
            if (await conn.ExecuteAsync("update shopfloor_stations set code = @code, name = @name, kind = @kind, work_center_id = @wc, asset_id = @asset, is_active = @IsActive where id = @id and company_id = @companyId", new { id, companyId, code, name, kind, wc, asset, i.IsActive }) == 0)
                throw new ErpException("Không tìm thấy trạm.", 404);
        }
        await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", "shopfloor_stations", id, $"{code} {name}");
        return Results.Ok(new { id, token });
    }

    private static async Task<IResult> SaveReasonAsync(HttpContext ctx, Db db, int? id, DowntimeReasonInput i)
    {
        var companyId = ctx.CompanyId();
        var code = Clean(i.Code, 30, "Mã lý do") ?? throw new ErpException("Nhập mã lý do.");
        var name = Clean(i.Name, 200, "Tên lý do") ?? throw new ErpException("Nhập tên lý do.");
        await using var conn = await db.OpenAsync();
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from downtime_reasons where company_id = @companyId and code = @code and id <> coalesce(@id, 0))", new { companyId, code, id })) throw new ErpException($"Mã {code} đã có.", 409);
        var row = new { id, companyId, code, name, i.Planned, i.Maintenance, i.IsActive };
        if (id is null) id = await conn.ExecuteScalarAsync<int>("insert into downtime_reasons(company_id, code, name, planned, maintenance, is_active) values (@companyId, @code, @name, @Planned, @Maintenance, @IsActive) returning id", row);
        else if (await conn.ExecuteAsync("update downtime_reasons set code = @code, name = @name, planned = @Planned, maintenance = @Maintenance, is_active = @IsActive where id = @id and company_id = @companyId", row) == 0) throw new ErpException("Không tìm thấy lý do.", 404);
        return Results.Ok(new { id });
    }
}
