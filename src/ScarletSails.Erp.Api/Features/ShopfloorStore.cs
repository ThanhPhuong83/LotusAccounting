using System.Data;
using System.Security.Cryptography;
using System.Text;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Điều hành xưởng (274), phần dùng chung: bật tắt, mã trạm, giờ Việt Nam, khoảng chạy, tình hình xưởng, OEE.</summary>
public static class ShopfloorStore
{
    public static async Task<bool> OnAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
        => await conn.ExecuteScalarAsync<bool?>("select shopfloor from company_settings where company_id = @companyId", new { companyId }, tx) ?? false;

    public static string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token.Trim()))).ToLowerInvariant();

    public static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    /// <summary>Giờ Việt Nam của một thời điểm UTC.</summary>
    public static DateTime Vn(DateTime utc) => TodoDigest.VnNow(utc);

    public static DateTime VnNow() => Vn(DateTime.UtcNow);

    public static readonly Dictionary<string, string> AndonKinds = new() { ["material"] = "Vật tư", ["quality"] = "Chất lượng", ["maintenance"] = "Bảo trì", ["leader"] = "Tổ trưởng" };

    private sealed record RunRow(int Id, int StationId, int OperationId, DateTime StartedAt, DateTime? EndedAt, string Status, decimal? GoodQty, decimal? TotalQty, decimal? StdHours);

    /// <summary>Các lượt làm của trạm có thời gian chạy trùng khoảng [from, to] (giờ Việt Nam), kèm khoảng chạy đã bỏ tạm dừng.</summary>
    public static async Task<List<(int StationId, OeeRun Run)>> RunsAsync(IDbConnection conn, int companyId, DateTime fromVn, DateTime toVn, int[]? stations = null)
    {
        var rows = (await conn.QueryAsync<RunRow>("""
            select id as "Id", station_id as "StationId", operation_id as "OperationId", started_at as "StartedAt", ended_at as "EndedAt", status as "Status", good_qty as "GoodQty", total_qty as "TotalQty", std_hours as "StdHours"
            from shopfloor_runs where company_id = @companyId and started_at < @to and coalesce(ended_at, now()) > @from and (@stations::int[] is null or station_id = any(@stations))
            """, new { companyId, from = Utc(fromVn), to = Utc(toVn), stations })).ToList();
        var events = (await conn.QueryAsync<(int Run, string Kind, DateTime At)>("select run_id, kind, at from shopfloor_run_events where run_id = any(@ids)", new { ids = rows.Select(r => r.Id).ToArray() })).ToLookup(e => e.Run);
        var now = VnNow();
        return [.. rows.Select(r =>
        {
            var end = r.EndedAt is DateTime e ? Vn(e) : now;
            var running = Oee.Running(Vn(r.StartedAt), end, events[r.Id].Select(x => (x.Kind, Vn(x.At))));
            return (r.StationId, new OeeRun(running, r.EndedAt is DateTime e2 ? Vn(e2) : DateTime.MaxValue, r.TotalQty ?? 0, r.GoodQty ?? 0, (double)(r.StdHours ?? 0) * 60));
        })];
    }

    public static DateTime Utc(DateTime vn) => DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(vn, DateTimeKind.Unspecified), TodoDigest.Vn), DateTimeKind.Utc);

    /// <summary>Tình hình từng trạm lúc này: đang chạy, tạm dừng, máy dừng, chờ việc; người có mặt; lượt đang làm; sản lượng đạt trong ngày; gọi hỗ trợ đang chờ.</summary>
    public static async Task<object> FloorAsync(IDbConnection conn, int companyId)
    {
        var today = VnNow().Date;
        var stations = (await conn.QueryAsync("""
            select s.id, s.code, s.name, w.code as work_center_code, a.code as asset_code, s.last_seen, s.work_center_id,
                   coalesce(p.run_hours, (select lp.run_hours from shopfloor_runs lr join production_order_operations lp on lp.id = lr.operation_id where lr.station_id = s.id and lr.status = 'done' order by lr.ended_at desc limit 1)) as std_hours,
                   (select json_agg(json_build_object('id', k.id, 'code', k.code, 'name', k.name) order by l.login_at) from shopfloor_logins l join shopfloor_workers k on k.id = l.worker_id where l.station_id = s.id and l.logout_at is null)::text as workers,
                   r.status as run_status, r.started_at as run_started, o.code as order_code, p.seq, p.name as operation_name, i.code as item_code, i.name as item_name,
                   d.started_at as down_started, dr.name as down_reason,
                   (select coalesce(sum(x.good_qty), 0) from shopfloor_runs x where x.station_id = s.id and x.status = 'done' and x.ended_at >= @from) as good_today,
                   (select count(*) from shopfloor_andon n where n.station_id = s.id and n.done_at is null)::int as andon_open,
                   ml.last_state as machine_state, ml.last_data_at > now() - make_interval(secs => ml.offline_seconds) as machine_online,
                   case when ml.station_id is not null then (select coalesce(sum(mm.counts), 0) from machine_minutes mm where mm.station_id = s.id and mm.minute >= @from) * ml.units_per_count end as machine_qty_today
            from shopfloor_stations s left join work_centers w on w.id = s.work_center_id left join fixed_assets a on a.id = s.asset_id
            left join shopfloor_runs r on r.station_id = s.id and r.status <> 'done' left join production_order_operations p on p.id = r.operation_id left join production_orders o on o.id = p.order_id
            left join production_order_lines ln on ln.id = p.line_id left join items i on i.id = ln.item_id
            left join shopfloor_downtimes d on d.station_id = s.id and d.ended_at is null left join downtime_reasons dr on dr.id = d.reason_id
            left join machine_links ml on ml.station_id = s.id and ml.is_active
            where s.company_id = @companyId and s.kind = 'station' and s.is_active order by w.code, s.code
            """, new { companyId, from = Utc(today) })).ToList();
        // Chỉ tiêu ca (như bảng sản xuất của các hệ thống điều hành xưởng): thời gian có kế hoạch đã trôi trong ca — trừ giờ nghỉ (giờ cụ thể, hoặc chia đều nếu chỉ khai số phút) và lần dừng
        // có kế hoạch — chia thời gian chuẩn một sản phẩm của công đoạn đang làm (hoặc vừa làm); thực tế = số đạt các lượt kết thúc trong ca.
        var nowVn = VnNow();
        var shifts = (await conn.QueryAsync<(int Wc, string Code, TimeSpan Start, TimeSpan End, int Break)>("""
            select c.work_center_id, sh.code, sh.start_time::interval, sh.end_time::interval, sh.break_minutes from shopfloor_shifts sh join shopfloor_shift_centers c on c.shift_id = sh.id where sh.company_id = @companyId
            """, new { companyId })).ToLookup(x => x.Wc);
        var breaks = await BreaksAsync(conn, companyId);
        foreach (var s in stations)
        {
            var row = (IDictionary<string, object?>)s;
            row["shift_code"] = null; row["shift_target"] = null; row["shift_good"] = null;
            if (row["work_center_id"] is int wc && Oee.Windows(nowVn.Date.AddDays(-1), nowVn.Date, shifts[wc].Select(x => (x.Code, x.Start, x.End, x.Break)), _ => true, c => breaks[c])
                    .FirstOrDefault(w => w.Shift.Window.Start <= nowVn && nowVn < w.Shift.Window.End) is { Code: not null } cur)
            {
                var win = cur.Shift.Window;
                var elapsed = (nowVn - win.Start).TotalMinutes;
                var planned = (await conn.QueryAsync<(DateTime Start, DateTime? End)>("""
                    select d.started_at, d.ended_at from shopfloor_downtimes d join downtime_reasons r on r.id = d.reason_id where d.station_id = @id and r.planned and d.started_at < @to and coalesce(d.ended_at, now()) > @from
                    """, new { id = (int)row["id"]!, from = Utc(win.Start), to = Utc(nowVn) })).Sum(d => new Span(Vn(d.Start), d.End is DateTime e ? Vn(e) : nowVn).Overlap(new Span(win.Start, nowVn)));
                // Giờ nghỉ có giờ cụ thể thì trừ đúng phần đã qua; không khai giờ thì chia đều số phút nghỉ theo độ dài ca.
                var minutes = Math.Max(0, elapsed - Oee.BreakMinutes(cur.Shift, new Span(win.Start, nowVn)) - planned);
                row["shift_code"] = cur.Code;
                row["shift_target"] = row["std_hours"] is decimal std && std > 0 ? Math.Floor((decimal)minutes / 60 / std) : null;
                row["shift_good"] = await conn.ExecuteScalarAsync<decimal>("select coalesce(sum(good_qty), 0) from shopfloor_runs where station_id = @id and status = 'done' and ended_at >= @from and ended_at <= now()",
                    new { id = (int)row["id"]!, from = Utc(win.Start) });
            }
            row["workers"] = row["workers"] is string j ? System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(j) : System.Text.Json.JsonDocument.Parse("[]").RootElement;
            row["state"] = row["down_started"] is not null ? "down" : row["run_status"] as string is "running" ? "running" : row["run_status"] as string is "paused" ? "paused" : "idle";
        }
        var andon = await AndonAsync(conn, companyId, true);
        return new { now = VnNow(), stations, andon };
    }

    /// <summary>Giờ nghỉ có giờ cụ thể của các ca, theo mã ca.</summary>
    public static async Task<ILookup<string, (TimeSpan Start, TimeSpan End)>> BreaksAsync(IDbConnection conn, int companyId)
        => (await conn.QueryAsync<(string Code, TimeSpan Start, TimeSpan End)>("""
            select s.code, b.start_time::interval, b.end_time::interval from shopfloor_shift_breaks b join shopfloor_shifts s on s.id = b.shift_id where s.company_id = @companyId order by b.start_time
            """, new { companyId })).ToLookup(x => x.Code, x => (x.Start, x.End));

    public static Task<IEnumerable<dynamic>> AndonAsync(IDbConnection conn, int companyId, bool openOnly, DateTime? from = null, DateTime? to = null)
        => conn.QueryAsync("""
            select n.id, n.kind, n.note, n.called_at, n.accepted_at, n.done_at, s.code as station_code, s.name as station_name, w.code as work_center_code, k.name as worker_name,
                   ua.full_name as accepted_by_name, ud.full_name as done_by_name, extract(epoch from (coalesce(n.accepted_at, now()) - n.called_at))::int / 60 as wait_minutes
            from shopfloor_andon n join shopfloor_stations s on s.id = n.station_id left join work_centers w on w.id = s.work_center_id left join shopfloor_workers k on k.id = n.worker_id
            left join users ua on ua.id = n.accepted_by left join users ud on ud.id = n.done_by
            where n.company_id = @companyId and (not @openOnly or n.done_at is null) and (@from::timestamptz is null or n.called_at >= @from) and (@to::timestamptz is null or n.called_at < @to)
            order by n.called_at desc limit 2000
            """, new { companyId, openOnly, from, to });
}
