using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record StationLoginInput(string? Code, string? Pin, string? Badge = null);
public sealed record StationWorkerInput(int WorkerId);
/// <param name="At">Giờ trên máy tính bảng lúc bấm (trạm gửi bù khi mất mạng); trống = bây giờ.</param>
public sealed record StationRunInput(Guid ClientId, int OperationId, DateTimeOffset? At);
public sealed record StationEventInput(Guid ClientId, DateTimeOffset? At);
public sealed record StationFinishInput(Guid ClientId, DateTimeOffset? At, decimal Good, decimal Scrap, decimal Rework, List<QcCheckDefectInput>? Defects, string? Note, string? LotNo = null, DateTime? ExpiryDate = null);
public sealed record StationDownInput(Guid ClientId, DateTimeOffset? At, int? ReasonId, string? Note);
public sealed record StationAndonInput(Guid ClientId, string? Kind, string? Note);
public sealed record StationScanInput(string? Code);
public sealed record StationMountInput(Guid ClientId, string? Code, DateTimeOffset? At);
/// <summary>Thay dao / dụng cụ cắt tại trạm (300). Reason: wear / break / planned / other.</summary>
public sealed record StationToolChangeInput(Guid ClientId, DateTimeOffset? At, string? Tool, string? Reason, int? WorkerId, string? Note);
public sealed record StationLoadInput(Guid ClientId, string? Code, int? ItemId, decimal? Quantity, DateTimeOffset? At);

/// <summary>
/// Trạm ở xưởng (274): máy tính bảng xác thực bằng mã trạm (header X-Station-Token), không dùng tài khoản. Công nhân đăng nhập bằng mã nhân viên và PIN. Mọi thao tác có mã client_id
/// để trạm gửi lại khi mất mạng mà máy chủ không ghi hai lần.
/// </summary>
public static partial class StationEndpoints
{
    private sealed record Station(int Id, int CompanyId, string Code, string Name, string Kind, int? WorkCenterId, int? AssetId, int CreatedBy, string CompanyName);

    private static async Task<Station> AuthAsync(HttpContext ctx, NpgsqlConnection conn)
    {
        var token = ctx.Request.Headers["X-Station-Token"].ToString();
        if (string.IsNullOrWhiteSpace(token)) throw new ErpException("Chưa gắn mã trạm.", 401);
        var s = await conn.QuerySingleOrDefaultAsync<Station>("""
            update shopfloor_stations s set last_seen = now() from companies c where c.id = s.company_id and s.token_hash = @h and s.is_active
            returning s.id as "Id", s.company_id as "CompanyId", s.code as "Code", s.name as "Name", s.kind as "Kind", s.work_center_id as "WorkCenterId", s.asset_id as "AssetId", s.created_by as "CreatedBy", c.name as "CompanyName"
            """, new { h = ShopfloorStore.HashToken(token) }) ?? throw new ErpException("Mã trạm không đúng hoặc trạm đã ngừng dùng.", 401);
        if (!await ShopfloorStore.OnAsync(conn, null, s.CompanyId)) throw new ErpException("Đơn vị chưa bật điều hành xưởng.", 403);
        return s;
    }

    /// <summary>Giờ của thao tác (UTC): không sau bây giờ quá 2 phút, không cũ quá 3 ngày.</summary>
    private static DateTime At(DateTimeOffset? at)
    {
        var now = DateTime.UtcNow;
        var t = at?.UtcDateTime ?? now;
        if (t > now.AddMinutes(2)) throw new ErpException("Giờ trên máy tính bảng nhanh hơn giờ máy chủ. Chỉnh lại giờ máy tính bảng.");
        if (t < now.AddDays(-3)) throw new ErpException("Thao tác đã quá 3 ngày, không ghi được. Báo tổ trưởng nhập ở văn phòng.");
        return t > now ? now : t;
    }

    private static async Task<List<int>> WorkersAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int stationId)
        => (await conn.QueryAsync<int>("select worker_id from shopfloor_logins where station_id = @stationId and logout_at is null", new { stationId }, tx)).ToList();

    private sealed record Run(int Id, int OperationId, DateTime StartedAt, string Status);

    private static async Task<Run> RunAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Station s, Guid key)
        => await conn.QuerySingleOrDefaultAsync<Run>("""
            select id as "Id", operation_id as "OperationId", started_at as "StartedAt", status as "Status" from shopfloor_runs where run_key = @key and station_id = @Id for update
            """, new { key, s.Id }, tx) ?? throw new ErpException("Không tìm thấy lượt làm của trạm này.", 404);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/station");

        g.MapGet("/me", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await AuthAsync(ctx, conn);
            // Kết nối máy (277): trạng thái, số máy đếm từ lúc bắt đầu lượt làm.
            var ml = await conn.QuerySingleOrDefaultAsync<(string? State, DateTime? Data, string? Error, int Offline)?>("select last_state, last_data_at, last_error, offline_seconds from machine_links where station_id = @Id and is_active", new { s.Id });
            var runStart = await conn.ExecuteScalarAsync<DateTime?>("select started_at from shopfloor_runs where station_id = @Id and status <> 'done'", new { s.Id });
            var cur = (await conn.QueryAsync<(int Id, int OperationId, DateTime StartedAt)>("select id, operation_id, started_at from shopfloor_runs where station_id = @Id and status <> 'done'", new { s.Id }))
                .Cast<(int Id, int OperationId, DateTime StartedAt)?>().FirstOrDefault();
            object? machine = ml is { } m ? new { state = m.State, online = m.Data > DateTime.UtcNow.AddSeconds(-m.Offline), last_data_at = m.Data, error = m.Error,
                qty_run = runStart is DateTime rs ? await MachineEndpoints.QtySinceAsync(conn, null, s.Id, rs) : null } : null;
            return Results.Ok(new
            {
                id = s.Id, code = s.Code, name = s.Name, kind = s.Kind, company_name = s.CompanyName, server_time = DateTime.UtcNow,
                login_mode = await conn.ExecuteScalarAsync<string?>("select station_login from company_settings where company_id = @CompanyId", new { s.CompanyId }) ?? "pin",
                // Tổ trưởng duyệt tại trạm (296): có tổ trưởng thì hiện nút.
                has_leaders = await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_workers where company_id = @CompanyId and is_leader and is_active)", new { s.CompanyId }),
                work_center = await conn.QuerySingleOrDefaultAsync("select code, name from work_centers where id = @WorkCenterId", new { s.WorkCenterId }),
                asset = await conn.QuerySingleOrDefaultAsync("select code, name from fixed_assets where id = @AssetId", new { s.AssetId }),
                workers = await conn.QueryAsync("select k.id, k.code, k.name, k.team from shopfloor_logins l join shopfloor_workers k on k.id = l.worker_id where l.station_id = @Id and l.logout_at is null order by l.login_at", new { s.Id }),
                run = await conn.QuerySingleOrDefaultAsync("""
                    select r.run_key, r.status, r.started_at, r.operation_id, o.code as order_code, p.seq, p.name as operation_name, i.code as item_code, i.name as item_name, i.unit,
                           (select max(at) filter (where kind = 'pause') > coalesce(max(at) filter (where kind = 'resume'), '-infinity') from shopfloor_run_events e where e.run_id = r.id) as paused
                    from shopfloor_runs r join production_order_operations p on p.id = r.operation_id join production_orders o on o.id = p.order_id join production_order_lines ln on ln.id = p.line_id join items i on i.id = ln.item_id
                    where r.station_id = @Id and r.status <> 'done'
                    """, new { s.Id }),
                downtime = await conn.QuerySingleOrDefaultAsync("select d.down_key, d.started_at, d.reason_id, r.name as reason_name from shopfloor_downtimes d left join downtime_reasons r on r.id = d.reason_id where d.station_id = @Id and d.ended_at is null", new { s.Id }),
                reasons = await conn.QueryAsync("select id, code, name, planned, maintenance from downtime_reasons where company_id = @CompanyId and is_active order by planned, code", new { s.CompanyId }),
                defect_reasons = await conn.QueryAsync("select id, code, name, repairable from defect_reasons where company_id = @CompanyId and is_active order by code", new { s.CompanyId }),
                andon = await conn.QueryAsync("select client_id, kind, called_at, accepted_at from shopfloor_andon where station_id = @Id and done_at is null order by called_at", new { s.Id }),
                tools = await conn.QueryAsync(ToolsSql, new { s.Id }),
                machine,
                // Đo kiểm tại trạm (285): lúc đo, chỉ tiêu, đến hạn, còn chặn kết thúc không.
                sampling = cur is { } cr ? await StationSamples.StateAsync(conn, s.Id, cr.Id, cr.OperationId, cr.StartedAt) : null,
                unexplained = await conn.QueryAsync("""
                    select down_key, started_at, ended_at, source from shopfloor_downtimes where station_id = @Id and reason_id is null and ended_at is not null and started_at > now() - interval '2 days' order by started_at
                    """, new { s.Id }),
                loads = await conn.QueryAsync("""
                    select m.client_id, i.code as item_code, i.name as item_name, m.lot_no, m.quantity, m.loaded_at, m.issued from shopfloor_material_loads m join items i on i.id = m.item_id
                    join shopfloor_runs r on r.id = m.run_id where m.station_id = @Id and r.status <> 'done' order by m.loaded_at
                    """, new { s.Id }),
            });
        });

        g.MapPost("/login", async (HttpContext ctx, Db db, StationLoginInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await AuthAsync(ctx, conn);
            if (s.Kind != "station") throw new ErpException("Màn hình tổng xưởng không cho công nhân đăng nhập.");
            await using var tx = await conn.BeginTransactionAsync();
            // Đơn vị chọn quét thẻ: chỉ cần mã thẻ (mỗi người một thẻ), không hỏi PIN.
            if (await conn.ExecuteScalarAsync<string?>("select station_login from company_settings where company_id = @CompanyId", new { s.CompanyId }, tx) == "badge")
            {
                var badge = (i.Badge ?? i.Code ?? "").Trim();
                var bw = await conn.QuerySingleOrDefaultAsync<(int Id, string Name)?>("select id, name from shopfloor_workers where company_id = @CompanyId and badge_no = @badge and is_active", new { s.CompanyId, badge }, tx)
                    ?? throw new ErpException("Thẻ không có trong danh sách công nhân đang làm.", 401);
                await conn.ExecuteAsync("""
                    update shopfloor_logins set logout_at = now() where worker_id = @w and logout_at is null;
                    insert into shopfloor_logins(station_id, worker_id, login_at) values (@s, @w, now())
                    """, new { w = bw.Id, s = s.Id }, tx);
                await tx.CommitAsync();
                return Results.Ok(new { id = bw.Id, name = bw.Name });
            }
            var w = await conn.QuerySingleOrDefaultAsync<(int Id, string Name, string? Pin, int Failed, DateTime? Locked, bool Active)>(
                "select id, name, pin_hash, failed_count, locked_until, is_active from shopfloor_workers where company_id = @CompanyId and code = @code for update", new { s.CompanyId, code = (i.Code ?? "").Trim() }, tx);
            if (w.Id == 0 || !w.Active || w.Pin is null) throw new ErpException("Mã nhân viên hoặc PIN không đúng.", 401);
            if (w.Locked > DateTime.UtcNow) throw new ErpException("Nhập sai PIN nhiều lần. Đợi 5 phút hoặc báo tổ trưởng.", 429);
            if (!PasswordHasher.Verify(i.Pin ?? "", w.Pin))
            {
                await conn.ExecuteAsync("update shopfloor_workers set failed_count = failed_count + 1, locked_until = case when failed_count + 1 >= 5 then now() + interval '5 minutes' end where id = @Id", new { w.Id }, tx);
                await tx.CommitAsync();
                throw new ErpException("Mã nhân viên hoặc PIN không đúng.", 401);
            }
            // Một người chỉ có mặt ở một trạm: đăng nhập trạm này thì rời trạm cũ.
            await conn.ExecuteAsync("""
                update shopfloor_workers set failed_count = 0, locked_until = null where id = @w;
                update shopfloor_logins set logout_at = now() where worker_id = @w and logout_at is null;
                insert into shopfloor_logins(station_id, worker_id, login_at) values (@s, @w, now())
                """, new { w = w.Id, s = s.Id }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { id = w.Id, name = w.Name });
        });

        g.MapPost("/logout", async (HttpContext ctx, Db db, StationWorkerInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await AuthAsync(ctx, conn);
            await conn.ExecuteAsync("update shopfloor_logins set logout_at = now() where station_id = @Id and worker_id = @WorkerId and logout_at is null", new { s.Id, i.WorkerId });
            return Results.Ok();
        });

        // Việc của trạm: công đoạn chưa xong của trung tâm, theo lịch đã xếp và mức ưu tiên.
        g.MapGet("/jobs", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await AuthAsync(ctx, conn);
            return Results.Ok(await conn.QueryAsync("""
                select p.id as operation_id, o.code as order_code, o.priority, o.due_date, p.seq, p.name as operation_name, i.code as item_code, i.name as item_name, i.unit, l.quantity as planned,
                       coalesce(r.good, 0) as good, coalesce(r.scrap, 0) as scrap, coalesce(r.pending, 0) as pending_rework, p.start_date, p.end_date, p.qc_required,
                       (p.planned_start_at at time zone 'Asia/Ho_Chi_Minh') as planned_start, (p.planned_end_at at time zone 'Asia/Ho_Chi_Minh') as planned_end, p.shift_spill,
                       case when pv.id is null then null else greatest(0, (case when pv.qc_required then coalesce((select sum(c.accepted_qty) from qc_checks c where c.operation_id = pv.id and c.status = 'done'), 0)
                                                                           else coalesce((select sum(x.good_qty) from production_operation_reports x where x.operation_id = pv.id), 0) end)
                                                                     - coalesce(r.good, 0) - coalesce(r.scrap, 0) - coalesce(r.pending, 0)) end as available,
                       exists(select 1 from vouchers v where v.production_order_id = o.id and v.voucher_type = 'XK' and v.status = 'posted') as issued
                from production_order_operations p join production_orders o on o.id = p.order_id join production_order_lines l on l.id = p.line_id join items i on i.id = l.item_id
                left join lateral (select x.id, x.qc_required from production_order_operations x where x.line_id = p.line_id and x.seq < p.seq order by x.seq desc limit 1) pv on true
                left join (select operation_id, sum(good_qty) as good, sum(scrap_qty) as scrap, sum(rework_qty) - coalesce(sum(good_qty + scrap_qty) filter (where rework_for_id is not null), 0) as pending
                           from production_operation_reports group by operation_id) r on r.operation_id = p.id
                where o.company_id = @CompanyId and o.status = 'open' and p.work_center_id = @WorkCenterId and not p.closed and coalesce(r.good, 0) + coalesce(r.scrap, 0) + coalesce(r.pending, 0) < l.quantity
                order by p.planned_start_at nulls last, p.start_date nulls last, o.priority, o.due_date nulls last, o.code, p.seq limit 100
                """, new { s.CompanyId, s.WorkCenterId }));
        });

        // Quét phiếu công đoạn: mã "OP:123" in trên phiếu.
        g.MapPost("/scan", async (HttpContext ctx, Db db, StationScanInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await AuthAsync(ctx, conn);
            var code = (i.Code ?? "").Trim();
            if (!code.StartsWith("OP:", StringComparison.OrdinalIgnoreCase) || !int.TryParse(code[3..], out var opId)) throw new ErpException("Mã quét không phải phiếu công đoạn.");
            var op = await conn.QuerySingleOrDefaultAsync<(int Id, int Wc, string Status, string Center)>("""
                select p.id, p.work_center_id, o.status, w.code from production_order_operations p join production_orders o on o.id = p.order_id join work_centers w on w.id = p.work_center_id where p.id = @opId and o.company_id = @CompanyId
                """, new { opId, s.CompanyId });
            if (op.Id == 0) throw new ErpException("Không tìm thấy công đoạn.", 404);
            if (op.Wc != s.WorkCenterId) throw new ErpException($"Công đoạn này làm ở trung tâm {op.Center}, không phải trạm này.");
            if (op.Status != "open") throw new ErpException("Lệnh sản xuất không còn đang thực hiện.");
            return Results.Ok(new { operation_id = op.Id });
        });

        g.MapPost("/runs", async (HttpContext ctx, Db db, StationRunInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_runs where run_key = @ClientId)", new { i.ClientId }, tx)) return Results.Ok();
            if ((await WorkersAsync(conn, tx, s.Id)).Count == 0) throw new ErpException("Chưa có công nhân đăng nhập ở trạm.");
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_runs where station_id = @Id and status <> 'done')", new { s.Id }, tx)) throw new ErpException("Trạm đang có việc chưa kết thúc.");
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_downtimes where station_id = @Id and ended_at is null)", new { s.Id }, tx)) throw new ErpException("Máy đang dừng. Bấm Chạy lại trước.");
            var ok = await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from production_order_operations p join production_orders o on o.id = p.order_id where p.id = @OperationId and o.company_id = @CompanyId and o.status = 'open' and not p.closed and p.work_center_id = @WorkCenterId)
                """, new { i.OperationId, s.CompanyId, s.WorkCenterId }, tx);
            if (!ok) throw new ErpException("Công đoạn không thuộc trạm này, đã kết thúc hoặc lệnh không còn đang thực hiện.");
            // Công đoạn cần khuôn (275): phải lắp một trong các khuôn khai ở quy trình.
            var need = (await conn.QueryAsync<(int Id, string Code, bool Mounted)>("""
                select f.id, f.code, exists(select 1 from shopfloor_tool_mounts m where m.asset_id = f.id and m.station_id = @Id and m.removed_at is null)
                from routing_operation_tools t join fixed_assets f on f.id = t.asset_id where t.routing_operation_id = order_op_routing(@OperationId) order by f.code
                """, new { s.Id, i.OperationId }, tx)).ToList();
            if (need.Count > 0 && !need.Any(x => x.Mounted)) throw new ErpException($"Công đoạn cần khuôn {string.Join(" hoặc ", need.Select(x => x.Code))}. Lắp khuôn ở trạm trước khi bắt đầu.");
            await conn.ExecuteAsync("insert into shopfloor_runs(company_id, run_key, station_id, operation_id, started_at) values (@CompanyId, @ClientId, @Id, @OperationId, @at)",
                new { s.CompanyId, i.ClientId, s.Id, i.OperationId, at = At(i.At) }, tx);
            await tx.CommitAsync();
            return Results.Ok();
        });

        g.MapPost("/runs/{key:guid}/pause", (HttpContext ctx, Db db, Guid key, StationEventInput i) => EventAsync(ctx, db, key, i, "pause"));
        g.MapPost("/runs/{key:guid}/resume", (HttpContext ctx, Db db, Guid key, StationEventInput i) => EventAsync(ctx, db, key, i, "resume"));

        g.MapPost("/runs/{key:guid}/finish", async (HttpContext ctx, Db db, TradeService trade, ILoggerFactory logs, Guid key, StationFinishInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            var r = await RunAsync(conn, tx, s, key);
            if (r.Status == "done") return Results.Ok();
            var end = At(i.At);
            if (end < r.StartedAt) throw new ErpException("Giờ kết thúc trước giờ bắt đầu.");
            // Đo kiểm tại trạm (285): sản phẩm đầu phải đạt, phải đo khi kết thúc nếu công đoạn đặt như vậy; sau thay dao phải đo đạt (300).
            if (await StationSamples.FinishBlockAsync(conn, tx, s.Id, r.Id, r.OperationId, r.StartedAt) is { } block)
                throw new ErpException(block, 409);
            var events = (await conn.QueryAsync<(string Kind, DateTime At)>("select kind, at from shopfloor_run_events where run_id = @Id", new { r.Id }, tx)).ToList();
            var running = Oee.Running(r.StartedAt, end, events);
            var logins = (await conn.QueryAsync<(int Worker, string Name, DateTime From, DateTime? To)>("""
                select l.worker_id, k.name, l.login_at, l.logout_at from shopfloor_logins l join shopfloor_workers k on k.id = l.worker_id where l.station_id = @Id and l.login_at < @end and coalesce(l.logout_at, 'infinity') > @start
                """, new { s.Id, end, start = r.StartedAt }, tx)).ToList();
            var labor = Oee.LaborMinutes(running, logins.Select(l => (l.Worker, new Span(l.From, l.To ?? end))));
            var mh = decimal.Round((decimal)running.Sum(x => x.Minutes) / 60, 3);
            var lh = decimal.Round((decimal)labor.Values.Sum() / 60, 3);
            var names = string.Join(", ", logins.Where(l => labor.GetValueOrDefault(l.Worker) > 0).Select(l => l.Name).Distinct());
            var day = ShopfloorStore.Vn(end).Date;
            // Khuôn lắp ở trạm trong lúc làm (275): đếm số lần dập theo số làm.
            var toolIds = (await conn.QueryAsync<int>("select distinct asset_id from shopfloor_tool_mounts where station_id = @Id and mounted_at < @end and coalesce(removed_at, 'infinity') > @start",
                new { s.Id, end, start = r.StartedAt }, tx)).ToList();
            var rep = await RoutingEndpoints.CreateReportAsync(conn, tx, trade, s.CompanyId, s.CreatedBy, r.OperationId, new OpReportInput(day, i.Good, i.Scrap, mh, lh, names.Length > 200 ? names[..200] : names,
                string.Join(". ", new[] { $"Trạm {s.Code}", i.Note?.Trim() }.Where(x => !string.IsNullOrEmpty(x))), i.LotNo, i.ExpiryDate, Rework: i.Rework, Defects: i.Defects, AssetId: s.AssetId,
                ToolIds: toolIds.Count > 0 ? toolIds : null));
            var run = await conn.ExecuteScalarAsync<decimal>("select run_hours from production_order_operations where id = @OperationId", new { r.OperationId }, tx);
            var machineQty = await MachineEndpoints.QtySinceAsync(conn, tx, s.Id, r.StartedAt, end);
            await conn.ExecuteAsync("""
                update shopfloor_runs set status = 'done', ended_at = @end, report_id = @rid, good_qty = @good, total_qty = @total, std_hours = @std, machine_qty = @machineQty where id = @Id
                """, new { r.Id, end, rid = rep.Id, good = i.Good, total = i.Good + i.Scrap + i.Rework, std = decimal.Round(run * (i.Good + i.Scrap + i.Rework), 5), machineQty }, tx);
            // Phần của từng người (275): số làm, số lỗi chia theo giờ có mặt; ca theo giờ bắt đầu.
            var shift = await ShiftOfAsync(conn, tx, s, ShopfloorStore.Vn(r.StartedAt));
            var shares = Oee.Shares(labor.Where(x => x.Value > 0).ToDictionary(x => x.Key, x => x.Value), i.Good + i.Scrap + i.Rework, i.Scrap + i.Rework);
            await conn.ExecuteAsync("insert into production_report_workers(report_id, worker_id, hours, work_date, shift_code, qty, defect_qty) values (@rid, @w, @h, @day, @shift, @q, @d)",
                shares.Select(x => new { rid = rep.Id, w = x.Worker, h = decimal.Round((decimal)labor[x.Worker] / 60, 3), day, shift, q = x.Qty, d = x.Defect }).ToList(), tx);
            await tx.CommitAsync();
            // Trả kết nối trước khi gửi thông báo (tự mở kết nối, gửi thư / đẩy có thể chậm) — không giữ hai kết nối cùng lúc.
            await tx.DisposeAsync();
            await conn.DisposeAsync();
            if (rep.Receipt?.PendingRequestId is long rq) await ApprovalEndpoints.NotifyBatchAsync(db, s.CompanyId, [rq], logs.CreateLogger("Approval"));
            return Results.Ok(new { report_id = rep.Id, machine_hours = mh, labor_hours = lh, spc_signals = rep.SpcSignals });
        });

        g.MapPost("/runs/{key:guid}/samples", async (HttpContext ctx, Db db, Guid key, StationSampleInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            var r = await RunAsync(conn, tx, s, key);
            if (r.Status == "done") throw new ErpException("Lượt làm đã kết thúc.", 409);
            var res = await StationSamples.CreateAsync(conn, tx, s.CompanyId, s.Id, r.Id, r.OperationId, r.StartedAt, At(i.At), await WorkersAsync(conn, tx, s.Id), i);
            await tx.CommitAsync();
            return Results.Ok(res);
        });

        g.MapPost("/downtimes", async (HttpContext ctx, Db db, StationDownInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_downtimes where down_key = @ClientId)", new { i.ClientId }, tx)) return Results.Ok();
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_downtimes where station_id = @Id and ended_at is null)", new { s.Id }, tx)) throw new ErpException("Máy đang dừng rồi.");
            var reason = await ReasonAsync(conn, tx, s, i.ReasonId);
            var at = At(i.At);
            var worker = (await WorkersAsync(conn, tx, s.Id)).FirstOrDefault() is var w and > 0 ? w : (int?)null;
            var did = await conn.ExecuteScalarAsync<int>("""
                insert into shopfloor_downtimes(company_id, down_key, station_id, reason_id, started_at, worker_id, note) values (@CompanyId, @ClientId, @Id, @ReasonId, @at, @worker, @note) returning id
                """, new { s.CompanyId, i.ClientId, s.Id, i.ReasonId, at, worker, note = Clean(i.Note) }, tx);
            // Máy dừng thì lượt đang làm tạm dừng theo.
            await conn.ExecuteAsync("""
                insert into shopfloor_run_events(run_id, kind, at, client_id) select r.id, 'pause', greatest(@at, r.started_at), gen_random_uuid() from shopfloor_runs r where r.station_id = @Id and r.status = 'running';
                update shopfloor_runs set status = 'paused' where station_id = @Id and status = 'running'
                """, new { at, s.Id }, tx);
            // Lý do thuộc bảo trì: gọi bảo trì luôn.
            if (reason?.Maintenance == true)
                await conn.ExecuteAsync("insert into shopfloor_andon(company_id, client_id, station_id, kind, note, worker_id, called_at, downtime_id) values (@CompanyId, gen_random_uuid(), @Id, 'maintenance', @note, @worker, @at, @did)",
                    new { s.CompanyId, s.Id, note = $"Máy dừng: {reason.Value.Name}", worker, at, did }, tx);
            await tx.CommitAsync();
            return Results.Ok();
        });

        g.MapPost("/downtimes/{key:guid}/end", async (HttpContext ctx, Db db, Guid key, StationDownInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            var d = await conn.QuerySingleOrDefaultAsync<(int Id, DateTime Start, DateTime? End, int? Reason)>("select id, started_at, ended_at, reason_id from shopfloor_downtimes where down_key = @key and station_id = @Id for update", new { key, s.Id }, tx);
            if (d.Id == 0) throw new ErpException("Không tìm thấy lần dừng máy của trạm này.", 404);
            if (d.End is not null) return Results.Ok();
            var reasonId = i.ReasonId ?? d.Reason;
            if (reasonId is null) throw new ErpException("Chọn lý do dừng máy trước khi chạy lại.");
            await ReasonAsync(conn, tx, s, reasonId);
            var at = At(i.At);
            await conn.ExecuteAsync("update shopfloor_downtimes set ended_at = greatest(@at, started_at), reason_id = @reasonId, note = coalesce(@note, note) where id = @Id", new { at, reasonId, note = Clean(i.Note), d.Id }, tx);
            // Công nhân đã kết thúc lần dừng: máy có còn báo dừng cũng không mở lại lần dừng này (277).
            await conn.ExecuteAsync("update machine_links set stop_since = null where station_id = @Id", new { s.Id }, tx);
            await tx.CommitAsync();
            return Results.Ok();
        });

        // Lần dừng đã kết thúc mà chưa có lý do (máy tự ghi): công nhân chọn lý do.
        g.MapPost("/downtimes/{key:guid}/reason", async (HttpContext ctx, Db db, Guid key, StationDownInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            if (i.ReasonId is null) throw new ErpException("Chọn lý do dừng máy.");
            await ReasonAsync(conn, tx, s, i.ReasonId);
            if (await conn.ExecuteAsync("update shopfloor_downtimes set reason_id = @ReasonId, note = coalesce(@note, note) where down_key = @key and station_id = @Id and reason_id is null", new { i.ReasonId, note = Clean(i.Note), key, s.Id }, tx) == 0)
                throw new ErpException("Lần dừng đã có lý do hoặc không thuộc trạm này.", 409);
            await tx.CommitAsync();
            return Results.Ok();
        });

        g.MapPost("/andon", async (HttpContext ctx, Db db, StationAndonInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await AuthAsync(ctx, conn);
            if (!ShopfloorStore.AndonKinds.ContainsKey(i.Kind ?? "")) throw new ErpException("Chọn loại hỗ trợ.");
            var worker = (await WorkersAsync(conn, null, s.Id)).FirstOrDefault() is var w and > 0 ? w : (int?)null;
            await conn.ExecuteAsync("""
                insert into shopfloor_andon(company_id, client_id, station_id, kind, note, worker_id, called_at) values (@CompanyId, @ClientId, @Id, @Kind, @note, @worker, now()) on conflict (client_id) do nothing
                """, new { s.CompanyId, i.ClientId, s.Id, i.Kind, note = Clean(i.Note), worker });
            return Results.Ok();
        });

        // ---------------- khuôn (275): lắp, tháo ở trạm bằng quét mã khuôn
        g.MapPost("/tools/mount", async (HttpContext ctx, Db db, StationMountInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await AuthAsync(ctx, conn);
            if (s.Kind != "station") throw new ErpException("Màn hình tổng xưởng không lắp khuôn.");
            await using var tx = await conn.BeginTransactionAsync();
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_tool_mounts where client_id = @ClientId)", new { i.ClientId }, tx)) return Results.Ok();
            var code = (i.Code ?? "").Trim();
            if (code.StartsWith("KH:", StringComparison.OrdinalIgnoreCase)) code = code[3..];
            var t = await conn.QuerySingleOrDefaultAsync<(int Id, string Code, bool Disposed, decimal? Life, decimal Shots)?>("""
                select f.id, f.code, f.disposal_date is not null, f.mold_life, coalesce((select sum(x.shots) from production_report_tools x where x.asset_id = f.id), 0)
                from fixed_assets f where f.company_id = @CompanyId and lower(f.code) = lower(@code) and f.mold_cavities is not null
                """, new { s.CompanyId, code }, tx) ?? throw new ErpException($"Không có khuôn mã {code}.", 404);
            if (t.Disposed) throw new ErpException($"Khuôn {t.Code} đã ghi giảm, không dùng được.");
            var at = At(i.At);
            // Khuôn đang lắp ở trạm khác thì tháo ra trước.
            await conn.ExecuteAsync("update shopfloor_tool_mounts set removed_at = greatest(@at, mounted_at) where asset_id = @id and removed_at is null", new { at, id = t.Id }, tx);
            var worker = (await WorkersAsync(conn, tx, s.Id)).FirstOrDefault() is var w and > 0 ? w : (int?)null;
            await conn.ExecuteAsync("insert into shopfloor_tool_mounts(company_id, client_id, asset_id, station_id, mounted_at, worker_id) values (@CompanyId, @ClientId, @aid, @Id, @at, @worker)",
                new { s.CompanyId, i.ClientId, aid = t.Id, s.Id, at, worker }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { code = t.Code, over_life = t.Life is decimal l && t.Shots >= l });
        });

        // Thay dao (300): dao / dụng cụ cắt không quản lý như khuôn — ghi lần thay vào lượt đang làm; công đoạn đặt đo sau thay dao thì phải đo đạt trước khi kết thúc.
        g.MapPost("/tools/change", async (HttpContext ctx, Db db, StationToolChangeInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await AuthAsync(ctx, conn);
            if (s.Kind != "station") throw new ErpException("Màn hình tổng xưởng không ghi thay dao.");
            await using var tx = await conn.BeginTransactionAsync();
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_tool_changes where client_id = @ClientId)", new { i.ClientId }, tx)) return Results.Ok(new { duplicate = true });
            var tool = (i.Tool ?? "").Trim();
            if (tool.Length == 0) throw new ErpException("Ghi dao / dụng cụ đã thay (ví dụ Dao phay D10).");
            if (tool.Length > 100) throw new ErpException("Tên dao tối đa 100 ký tự.");
            var reason = (i.Reason ?? "").Trim().ToLowerInvariant();
            if (reason is not ("wear" or "break" or "planned" or "other")) throw new ErpException("Chọn lý do thay: mòn, gãy / mẻ, định kỳ hoặc khác.");
            if (i.Note is { Length: > 300 }) throw new ErpException("Ghi chú tối đa 300 ký tự.");
            var at = At(i.At);
            var workers = await WorkersAsync(conn, tx, s.Id);
            if (workers.Count == 0) throw new ErpException("Chưa có công nhân đăng nhập ở trạm.");
            var worker = i.WorkerId ?? workers[0];
            if (!workers.Contains(worker)) throw new ErpException("Người thay dao phải đang đăng nhập ở trạm.");
            var run = await conn.ExecuteScalarAsync<int?>("select id from shopfloor_runs where station_id = @Id and status <> 'done' and started_at <= @at", new { s.Id, at }, tx);
            await conn.ExecuteAsync("""
                insert into shopfloor_tool_changes(company_id, client_id, station_id, run_id, at, tool, reason, worker_id, note) values (@CompanyId, @ClientId, @Id, @run, @at, @tool, @reason, @worker, @note)
                """, new { s.CompanyId, i.ClientId, s.Id, run, at, tool, reason, worker, note = Clean(i.Note) }, tx);
            var must = run is int rid && (await StationSamples.ConfigAsync(conn, tx,
                await conn.ExecuteScalarAsync<int>("select operation_id from shopfloor_runs where id = @rid", new { rid }, tx))).ToolChange;
            await tx.CommitAsync();
            return Results.Ok(new { measure = must });
        });

        g.MapPost("/tools/{code}/remove", async (HttpContext ctx, Db db, string code, StationEventInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await AuthAsync(ctx, conn);
            await conn.ExecuteAsync("""
                update shopfloor_tool_mounts m set removed_at = greatest(@at, m.mounted_at) from fixed_assets f
                where f.id = m.asset_id and m.station_id = @Id and m.removed_at is null and lower(f.code) = lower(@code)
                """, new { at = At(i.At), s.Id, code });
            return Results.Ok();
        });

        // Tra số lô vừa quét: các mặt hàng theo dõi lô có số lô này (nhiều mặt hàng thì trạm cho chọn).
        g.MapGet("/runs/{key:guid}/lots", async (HttpContext ctx, Db db, Guid key, string code) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await AuthAsync(ctx, conn);
            var op = await conn.ExecuteScalarAsync<int?>("select operation_id from shopfloor_runs where run_key = @key and station_id = @Id", new { key, s.Id }) ?? throw new ErpException("Không tìm thấy lượt làm của trạm này.", 404);
            var c = await LotCandidatesAsync(conn, null, s.CompanyId, op, code.Trim(), null);
            return Results.Ok(c.Select(x => new { item_id = x.Id, item_code = x.Code, item_name = x.Name, issued = x.Issued }));
        });

        // ---------------- nạp lô vật tư vào máy (275): quét số lô trên nhãn
        g.MapPost("/runs/{key:guid}/loads", async (HttpContext ctx, Db db, Guid key, StationLoadInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await AuthAsync(ctx, conn);
            await using var tx = await conn.BeginTransactionAsync();
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_material_loads where client_id = @ClientId)", new { i.ClientId }, tx)) return Results.Ok();
            var r = await RunAsync(conn, tx, s, key);
            if (r.Status == "done") throw new ErpException("Việc đã kết thúc.");
            if (i.Quantity is decimal q && (q <= 0 || decimal.Round(q, 3) != q)) throw new ErpException("Số lượng nạp lớn hơn 0, tối đa 3 số lẻ.");
            var lot = (i.Code ?? "").Trim();
            if (lot.Length is 0 or > 60) throw new ErpException("Quét hoặc nhập số lô.");
            // Mặt hàng theo dõi lô có số lô này (đã nhập kho); ưu tiên vật tư đã xuất cho lệnh.
            var cands = await LotCandidatesAsync(conn, tx, s.CompanyId, r.OperationId, lot, i.ItemId);
            if (cands.Count == 0) throw new ErpException($"Không tìm thấy lô {lot} của mặt hàng theo dõi lô.", 404);
            var pick = cands.Where(c => c.Issued).ToList() is { Count: 1 } one ? one[0] : cands.Count == 1 ? cands[0]
                : throw new ErpException("Nhiều mặt hàng cùng số lô: chọn mặt hàng. " + string.Join(", ", cands.Select(c => $"{c.Code} {c.Name}")), 409);
            if (await conn.ExecuteScalarAsync<string?>("""
                select string_agg(distinct b.recall_no, ', ') from lot_recall_blocked b left join trade_lines t on t.id = b.lot_line_id left join item_openings o on o.id = b.lot_opening_id
                where b.company_id = @CompanyId and b.item_id = @id and coalesce(t.lot_no, o.lot_no) = @lot
                """, new { s.CompanyId, id = pick.Id, lot }, tx) is { } recall)
                throw new ErpException($"Lô {lot} đang bị thu hồi ({recall}). Không đưa vào sản xuất.");
            var worker = (await WorkersAsync(conn, tx, s.Id)).FirstOrDefault() is var w and > 0 ? w : (int?)null;
            await conn.ExecuteAsync("""
                insert into shopfloor_material_loads(company_id, client_id, run_id, station_id, operation_id, item_id, lot_no, quantity, loaded_at, worker_id, issued)
                values (@CompanyId, @ClientId, @rid, @Id, @OperationId, @item, @lot, @Quantity, @at, @worker, @issued)
                """, new { s.CompanyId, i.ClientId, rid = r.Id, s.Id, r.OperationId, item = pick.Id, lot, i.Quantity, at = At(i.At), worker, issued = pick.Issued }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { item_code = pick.Code, item_name = pick.Name, issued = pick.Issued });
        });

        // Màn hình tổng xưởng (trạm loại board) và trạm đều xem được.
        g.MapGet("/floor", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await AuthAsync(ctx, conn);
            return Results.Ok(await ShopfloorStore.FloorAsync(conn, s.CompanyId));
        });

        MapLeader(g);
    }

    private static async Task<List<(int Id, string Code, string Name, bool Issued)>> LotCandidatesAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int CompanyId, int OperationId, string lot, int? ItemId)
        => (await conn.QueryAsync<(int Id, string Code, string Name, bool Issued)>("""
                select i.id, i.code, i.name, exists(select 1 from trade_lines x join vouchers v on v.id = x.voucher_id join production_order_operations p on p.order_id = v.production_order_id
                                                    where p.id = @OperationId and v.voucher_type = 'XK' and v.status = 'posted' and x.item_id = i.id and x.lot_no = @lot)
                from items i where i.company_id = @CompanyId and i.track_lot and (@ItemId::int is null or i.id = @ItemId)
                  and (exists(select 1 from trade_lines t join vouchers v on v.id = t.voucher_id where t.item_id = i.id and t.lot_no = @lot and v.company_id = @CompanyId)
                       or exists(select 1 from item_openings o where o.item_id = i.id and o.lot_no = @lot and o.company_id = @CompanyId))
                """, new { OperationId, lot, CompanyId, ItemId }, tx)).ToList();

    private const string ToolsSql = """
        select f.id, f.code, f.name, f.mold_cavities, f.mold_life, m.mounted_at, coalesce((select sum(x.shots) from production_report_tools x where x.asset_id = f.id), 0) as shots
        from shopfloor_tool_mounts m join fixed_assets f on f.id = m.asset_id where m.station_id = @Id and m.removed_at is null order by f.code
        """;

    /// <summary>Ca (hoặc khung làm thêm giờ — 292) của trung tâm chứa giờ bắt đầu (giờ Việt Nam); ca qua nửa đêm tính cho ngày bắt đầu ca.</summary>
    private static async Task<string?> ShiftOfAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Station s, DateTime startVn)
    {
        if (s.WorkCenterId is not int wc) return null;
        return (await ShiftCalendar.LoadAsync(conn, tx, s.CompanyId, wc, startVn.Date, startVn.Date)).At(wc, startVn)?.Code;
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length > 300 ? s.Trim()[..300] : s.Trim();

    private static async Task<(string Name, bool Maintenance)?> ReasonAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Station s, int? reasonId)
    {
        if (reasonId is null) return null;
        var r = await conn.QuerySingleOrDefaultAsync<(string? Name, bool Maintenance)>("select name, maintenance from downtime_reasons where id = @reasonId and company_id = @CompanyId and is_active", new { reasonId, s.CompanyId }, tx);
        return r.Name is null ? throw new ErpException("Lý do dừng không có trong danh mục.") : (r.Name, r.Maintenance);
    }

    private static async Task<IResult> EventAsync(HttpContext ctx, Db db, Guid key, StationEventInput i, string kind)
    {
        await using var conn = await db.OpenAsync();
        var s = await AuthAsync(ctx, conn);
        await using var tx = await conn.BeginTransactionAsync();
        var r = await RunAsync(conn, tx, s, key);
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_run_events where client_id = @ClientId)", new { i.ClientId }, tx)) return Results.Ok();
        if (r.Status == "done") throw new ErpException("Việc đã kết thúc.");
        if ((kind == "pause") != (r.Status == "running")) return Results.Ok();
        if (kind == "resume" && await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_downtimes where station_id = @Id and ended_at is null)", new { s.Id }, tx)) throw new ErpException("Máy đang dừng. Bấm Chạy lại trước.");
        var at = At(i.At);
        await conn.ExecuteAsync("insert into shopfloor_run_events(run_id, kind, at, client_id) values (@rid, @kind, greatest(@at, @start), @ClientId); update shopfloor_runs set status = @st where id = @rid",
            new { rid = r.Id, kind, at, start = r.StartedAt, i.ClientId, st = kind == "pause" ? "paused" : "running" }, tx);
        await tx.CommitAsync();
        return Results.Ok();
    }
}
