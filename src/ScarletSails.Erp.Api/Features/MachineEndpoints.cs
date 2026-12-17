using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record GatewayInput(string? Code, string? Name, bool IsActive = true);
public sealed record MachineLinkInput(int StationId, int GatewayId, string? Protocol, JsonElement Config, decimal UnitsPerCount = 1, bool AutoDowntime = true, int MinStopSeconds = 120, bool IsActive = true);
public sealed record GatewayMinute(DateTime Minute, decimal Counts, int RunSeconds);
public sealed record GatewayState(DateTime At, string? State);
public sealed record GatewayLinkData(int StationId, List<GatewayMinute>? Minutes, List<GatewayState>? States, string? Error);
public sealed record GatewayDataInput(string? Version, int? Buffered, List<GatewayLinkData>? Links);

/// <summary>
/// Kết nối máy (277): bộ thu số liệu đặt tại xưởng (header X-Gateway-Token, chỉ lưu bản băm) lấy cấu hình các máy nó đọc, gửi số đếm, số giây chạy theo phút và lúc
/// máy chuyển chạy / dừng. Máy dừng quá ngưỡng thì tự ghi dừng máy (công nhân chọn lý do), máy chạy lại thì đóng; trạm tự điền số làm từ bộ đếm.
/// </summary>
public static class MachineEndpoints
{
    private sealed record Gateway(int Id, int CompanyId, string Code, string Name);

    private static async Task<Gateway> AuthAsync(HttpContext ctx, NpgsqlConnection conn)
    {
        var token = ctx.Request.Headers["X-Gateway-Token"].ToString();
        if (string.IsNullOrWhiteSpace(token)) throw new ErpException("Chưa có mã bộ thu.", 401);
        var g = await conn.QuerySingleOrDefaultAsync<Gateway>("""
            update machine_gateways set last_seen = now(), last_ip = @ip where token_hash = @h and is_active
            returning id as "Id", company_id as "CompanyId", code as "Code", name as "Name"
            """, new { h = ShopfloorStore.HashToken(token), ip = ctx.Connection.RemoteIpAddress?.ToString() }) ?? throw new ErpException("Mã bộ thu không đúng hoặc bộ thu đã ngừng dùng.", 401);
        if (!await ShopfloorStore.OnAsync(conn, null, g.CompanyId)) throw new ErpException("Đơn vị chưa bật điều hành xưởng.", 403);
        return g;
    }

    public static void Map(RouteGroupBuilder api)
    {
        // ---------------- bộ thu số liệu (không dùng tài khoản)
        var gw = api.MapGroup("/gateway");
        gw.MapGet("/config", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var g = await AuthAsync(ctx, conn);
            var links = (await conn.QueryAsync<(int StationId, string Code, string Protocol, string Config, decimal Units)>("""
                select l.station_id, s.code, l.protocol, l.config::text, l.units_per_count from machine_links l join shopfloor_stations s on s.id = l.station_id
                where l.gateway_id = @Id and l.is_active and s.is_active order by s.code
                """, new { g.Id })).Select(l => new { station_id = l.StationId, station_code = l.Code, protocol = l.Protocol, config = JsonNode.Parse(l.Config), units_per_count = l.Units });
            return Results.Ok(new { gateway = new { code = g.Code, name = g.Name }, server_time = DateTime.UtcNow, links });
        });

        gw.MapPost("/data", async (HttpContext ctx, Db db, GatewayDataInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var g = await AuthAsync(ctx, conn);
            var data = i.Links ?? [];
            if (data.Count > 200 || data.Sum(x => (x.Minutes?.Count ?? 0) + (x.States?.Count ?? 0)) > 20000) throw new ErpException("Gửi tối đa 200 máy, 20.000 dòng một lần.");
            await conn.ExecuteAsync("update machine_gateways set version = @v, buffered = @b where id = @Id",
                new { v = i.Version is { Length: > 30 } v0 ? v0[..30] : i.Version, b = i.Buffered, g.Id });
            var now = DateTime.UtcNow;
            var accepted = new List<int>();
            foreach (var d in data)
            {
                await using var tx = await conn.BeginTransactionAsync();
                var ok = await IngestAsync(conn, tx, g, d, now);
                await tx.CommitAsync();
                if (ok) accepted.Add(d.StationId);
            }
            return Results.Ok(new { accepted, ignored = data.Select(x => x.StationId).Except(accepted) });
        });

        // ---------------- văn phòng
        var g = api.MapGroup("/shopfloor/machines").RequireAuthorization().CompanyScope();
        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var c = ctx.CompanyId();
            var gateways = await conn.QueryAsync("select id, code, name, token_hint, is_active, last_seen, last_ip, version, buffered from machine_gateways where company_id = @c order by code", new { c });
            var links = (await conn.QueryAsync("""
                select l.station_id, s.code as station_code, s.name as station_name, l.gateway_id, gw.code as gateway_code, l.protocol, l.config::text as config, l.units_per_count, l.auto_downtime,
                       l.min_stop_seconds, l.is_active, l.last_data_at, l.last_state, l.last_state_at, l.last_error, l.last_error_at,
                       (select coalesce(sum(m.counts), 0) * l.units_per_count from machine_minutes m where m.station_id = l.station_id and m.minute >= @from) as qty_today,
                       (select coalesce(sum(m.run_seconds), 0) from machine_minutes m where m.station_id = l.station_id and m.minute >= @from) as run_seconds_today
                from machine_links l join shopfloor_stations s on s.id = l.station_id join machine_gateways gw on gw.id = l.gateway_id where l.company_id = @c order by s.code
                """, new { c, from = ShopfloorStore.Utc(ShopfloorStore.VnNow().Date) })).ToList();
            foreach (var l in links) { var d = (IDictionary<string, object?>)l; d["config"] = JsonNode.Parse((string)l.config); }
            return Results.Ok(new { gateways, links });
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/gateways", async (HttpContext ctx, Db db, GatewayInput i) =>
        {
            var (code, name) = Names(i);
            var token = ShopfloorStore.NewToken();
            await using var conn = await db.OpenAsync();
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from machine_gateways where company_id = @c and code = @code)", new { c = ctx.CompanyId(), code })) throw new ErpException($"Mã bộ thu {code} đã có.", 409);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into machine_gateways(company_id, code, name, token_hash, token_hint, is_active, created_by) values (@c, @code, @name, @h, @hint, @IsActive, @u) returning id
                """, new { c = ctx.CompanyId(), code, name, h = ShopfloorStore.HashToken(token), hint = token[..6], i.IsActive, u = ctx.UserId() });
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "create", "machine_gateways", id, $"{code} {name}");
            return Results.Ok(new { id, token });
        }).RequirePerm(Perm.SysAdmin);

        g.MapPut("/gateways/{id:int}", async (HttpContext ctx, Db db, int id, GatewayInput i) =>
        {
            var (code, name) = Names(i);
            await using var conn = await db.OpenAsync();
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from machine_gateways where company_id = @c and code = @code and id <> @id)", new { c = ctx.CompanyId(), code, id })) throw new ErpException($"Mã bộ thu {code} đã có.", 409);
            if (await conn.ExecuteAsync("update machine_gateways set code = @code, name = @name, is_active = @IsActive where id = @id and company_id = @c", new { code, name, i.IsActive, id, c = ctx.CompanyId() }) == 0)
                throw new ErpException("Không tìm thấy bộ thu.", 404);
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        g.MapPost("/gateways/{id:int}/token", async (HttpContext ctx, Db db, int id) =>
        {
            var token = ShopfloorStore.NewToken();
            await using var conn = await db.OpenAsync();
            if (await conn.ExecuteAsync("update machine_gateways set token_hash = @h, token_hint = @hint where id = @id and company_id = @c", new { h = ShopfloorStore.HashToken(token), hint = token[..6], id, c = ctx.CompanyId() }) == 0)
                throw new ErpException("Không tìm thấy bộ thu.", 404);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "token", "machine_gateways", id, "Cấp lại mã bộ thu");
            return Results.Ok(new { token });
        }).RequirePerm(Perm.SysAdmin);

        g.MapDelete("/gateways/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from machine_links where gateway_id = @id)", new { id })) throw new ErpException("Bộ thu còn máy gắn vào: bỏ kết nối máy trước, hoặc bỏ chọn Đang dùng.", 409);
            if (await conn.ExecuteAsync("delete from machine_gateways where id = @id and company_id = @c", new { id, c = ctx.CompanyId() }) == 0) throw new ErpException("Không tìm thấy bộ thu.", 404);
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        g.MapPut("/links", async (HttpContext ctx, Db db, MachineLinkInput i) =>
        {
            var c = ctx.CompanyId();
            var protocol = i.Protocol ?? "";
            var config = NormalizeConfig(protocol, i.Config);
            if (i.UnitsPerCount <= 0 || decimal.Round(i.UnitsPerCount, 4) != i.UnitsPerCount) throw new ErpException("Số sản phẩm mỗi lần đếm lớn hơn 0, tối đa 4 số lẻ.");
            if (i.MinStopSeconds is < 0 or > 86400) throw new ErpException("Dừng bao lâu thì ghi dừng máy: 0 đến 86.400 giây.");
            await using var conn = await db.OpenAsync();
            await ShopfloorEndpointsGuard(conn, c);
            var st = await conn.QuerySingleOrDefaultAsync<(string? Code, string Kind)>("select code, kind from shopfloor_stations where id = @StationId and company_id = @c", new { i.StationId, c });
            if (st.Code is null) throw new ErpException("Không tìm thấy trạm.", 404);
            if (st.Kind != "station") throw new ErpException("Màn hình tổng xưởng không gắn máy.");
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from machine_gateways where id = @GatewayId and company_id = @c)", new { i.GatewayId, c })) throw new ErpException("Không tìm thấy bộ thu.", 404);
            await conn.ExecuteAsync("""
                insert into machine_links(station_id, company_id, gateway_id, protocol, config, units_per_count, auto_downtime, min_stop_seconds, is_active, updated_by)
                values (@StationId, @c, @GatewayId, @protocol, @config::jsonb, @UnitsPerCount, @AutoDowntime, @MinStopSeconds, @IsActive, @u)
                on conflict (station_id) do update set gateway_id = excluded.gateway_id, protocol = excluded.protocol, config = excluded.config, units_per_count = excluded.units_per_count,
                    auto_downtime = excluded.auto_downtime, min_stop_seconds = excluded.min_stop_seconds, is_active = excluded.is_active, updated_by = excluded.updated_by, updated_at = now(),
                    stop_since = case when excluded.is_active and excluded.auto_downtime then machine_links.stop_since end
                """, new { i.StationId, c, i.GatewayId, protocol, config = config.ToJsonString(), i.UnitsPerCount, i.AutoDowntime, i.MinStopSeconds, i.IsActive, u = ctx.UserId() });
            await Audit.WriteAsync(conn, null, c, ctx.UserId(), "update", "machine_links", i.StationId, $"Trạm {st.Code}: {protocol} {config.ToJsonString()}");
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        g.MapDelete("/links/{stationId:int}", async (HttpContext ctx, Db db, int stationId) =>
        {
            await using var conn = await db.OpenAsync();
            if (await conn.ExecuteAsync("delete from machine_links where station_id = @stationId and company_id = @c", new { stationId, c = ctx.CompanyId() }) == 0) throw new ErpException("Không tìm thấy kết nối máy.", 404);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "delete", "machine_links", stationId, "Bỏ kết nối máy");
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // Số đếm theo giờ trong ngày của một máy (xem nhanh máy có gửi đều không).
        g.MapGet("/{stationId:int}/hours", async (HttpContext ctx, Db db, int stationId, DateTime? date) =>
        {
            var day = (date ?? ShopfloorStore.VnNow()).Date;
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select extract(hour from m.minute at time zone 'Asia/Ho_Chi_Minh')::int as hour, sum(m.counts) * l.units_per_count as qty, sum(m.run_seconds)::int as run_seconds, count(*)::int as minutes
                from machine_minutes m join machine_links l on l.station_id = m.station_id
                where m.station_id = @stationId and l.company_id = @c and m.minute >= @f and m.minute < @t group by 1, l.units_per_count order by 1
                """, new { stationId, c = ctx.CompanyId(), f = ShopfloorStore.Utc(day), t = ShopfloorStore.Utc(day.AddDays(1)) }));
        }).RequirePerm(Perm.VoucherView);
    }

    private static async Task ShopfloorEndpointsGuard(NpgsqlConnection conn, int companyId)
    {
        if (!await ShopfloorStore.OnAsync(conn, null, companyId)) throw new ErpException("Đơn vị chưa bật điều hành xưởng. Quản trị bật ở Hệ thống › Phân hệ sử dụng.");
    }

    private static (string Code, string Name) Names(GatewayInput i)
    {
        var code = (i.Code ?? "").Trim();
        var name = (i.Name ?? "").Trim();
        if (code.Length is 0 or > 30) throw new ErpException("Mã bộ thu 1 đến 30 ký tự.");
        if (name.Length is 0 or > 150) throw new ErpException("Tên bộ thu 1 đến 150 ký tự.");
        return (code, name);
    }

    /// <summary>Kiểm và chuẩn hoá cấu hình đọc máy. Mật khẩu MQTT không lưu ở ERP: chỉ ghi tên biến môi trường trên máy chạy bộ thu.</summary>
    public static JsonObject NormalizeConfig(string protocol, JsonElement cfg)
    {
        if (cfg.ValueKind != JsonValueKind.Object) throw new ErpException("Nhập cấu hình đọc máy.");
        string? S(JsonElement o, string k) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && v.GetString()!.Trim().Length > 0 ? v.GetString()!.Trim() : null;
        int I(JsonElement o, string k, int def, int min, int max, string label)
        {
            if (o.ValueKind != JsonValueKind.Object || !o.TryGetProperty(k, out var v) || v.ValueKind == JsonValueKind.Null) return def;
            if (!v.TryGetInt32(out var n) || n < min || n > max) throw new ErpException($"{label}: số nguyên từ {min} đến {max}.");
            return n;
        }
        JsonElement O(JsonElement o, string k) => o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Object ? v : default;
        var host = S(cfg, "host") ?? throw new ErpException("Nhập địa chỉ (IP hoặc tên máy) của máy, PLC hoặc máy chủ MQTT.");
        if (host.Length > 100 || host.Any(char.IsWhiteSpace)) throw new ErpException("Địa chỉ không hợp lệ.");
        var idle = I(cfg, "idle_seconds", 60, 5, 3600, "Không đếm thêm bao lâu thì coi là dừng");
        switch (protocol)
        {
            case "modbus":
            {
                var counter = O(cfg, "counter");
                if (counter.ValueKind != JsonValueKind.Object) throw new ErpException("Nhập thanh ghi bộ đếm.");
                var area = S(counter, "area") ?? "holding";
                if (area is not ("holding" or "input")) throw new ErpException("Bộ đếm đọc từ thanh ghi holding hoặc input.");
                var words = I(counter, "words", 1, 1, 2, "Số thanh ghi của bộ đếm");
                var order = S(counter, "word_order") ?? "big";
                if (order is not ("big" or "little")) throw new ErpException("Thứ tự thanh ghi: big hoặc little.");
                var c = new JsonObject { ["area"] = area, ["address"] = I(counter, "address", -1, 0, 65535, "Địa chỉ bộ đếm"), ["words"] = words, ["word_order"] = order };
                var run = O(cfg, "run");
                JsonNode? r = null;
                if (run.ValueKind == JsonValueKind.Object)
                {
                    var ra = S(run, "area") ?? "coil";
                    if (ra is not ("coil" or "discrete" or "holding" or "input")) throw new ErpException("Tín hiệu chạy đọc từ coil, discrete, holding hoặc input.");
                    r = new JsonObject { ["area"] = ra, ["address"] = I(run, "address", -1, 0, 65535, "Địa chỉ tín hiệu chạy"), ["bit"] = ra is "holding" or "input" ? I(run, "bit", 0, 0, 15, "Bit") : null, ["run_value"] = I(run, "run_value", 1, 0, 1, "Giá trị khi chạy") };
                }
                return new JsonObject { ["host"] = host, ["port"] = I(cfg, "port", 502, 1, 65535, "Cổng"), ["unit_id"] = I(cfg, "unit_id", 1, 0, 255, "Unit ID"), ["poll_ms"] = I(cfg, "poll_ms", 1000, 200, 60000, "Chu kỳ đọc (ms)"),
                    ["idle_seconds"] = idle, ["counter"] = c, ["run"] = r };
            }
            case "mqtt":
            {
                var ct = S(cfg, "counter_topic") ?? throw new ErpException("Nhập chủ đề (topic) bộ đếm.");
                var mode = S(cfg, "counter_mode") ?? "total";
                if (mode is not ("total" or "delta")) throw new ErpException("Bộ đếm gửi số cộng dồn (total) hoặc số tăng thêm (delta).");
                var env = S(cfg, "password_env");
                if (env is not null && !System.Text.RegularExpressions.Regex.IsMatch(env, "^[A-Za-z_][A-Za-z0-9_]{0,60}$")) throw new ErpException("Tên biến môi trường chứa mật khẩu chỉ gồm chữ, số, gạch dưới.");
                if (cfg.TryGetProperty("password", out _)) throw new ErpException("Không lưu mật khẩu MQTT ở ERP: đặt mật khẩu vào biến môi trường trên máy chạy bộ thu, ghi tên biến ở ô Biến môi trường chứa mật khẩu.");
                var values = cfg.TryGetProperty("run_values", out var rv) && rv.ValueKind == JsonValueKind.Array ? rv.EnumerateArray().Select(x => x.ToString()).Where(x => x.Length > 0).Take(10).ToArray() : ["1", "true", "run", "RUN", "on", "ON"];
                return new JsonObject
                {
                    ["host"] = host, ["port"] = I(cfg, "port", 1883, 1, 65535, "Cổng"), ["tls"] = cfg.TryGetProperty("tls", out var tls) && tls.ValueKind == JsonValueKind.True,
                    ["username"] = S(cfg, "username"), ["password_env"] = env, ["counter_topic"] = ct, ["counter_mode"] = mode, ["counter_field"] = S(cfg, "counter_field"),
                    ["run_topic"] = S(cfg, "run_topic"), ["run_field"] = S(cfg, "run_field"), ["run_values"] = new JsonArray([.. values.Select(v => (JsonNode)v)]), ["idle_seconds"] = idle,
                };
            }
            default: throw new ErpException("Giao thức: modbus (Modbus TCP) hoặc mqtt.");
        }
    }

    /// <summary>Ghi số liệu một máy; false nếu máy không gắn với bộ thu này (bỏ qua).</summary>
    private static async Task<bool> IngestAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Gateway g, GatewayLinkData d, DateTime now)
    {
        var l = await conn.QuerySingleOrDefaultAsync<(int Station, decimal Units, bool Auto, int MinStop, DateTime? StopSince, DateTime? LastStateAt)?>("""
            select station_id, units_per_count, auto_downtime, min_stop_seconds, stop_since, last_state_at from machine_links where station_id = @StationId and gateway_id = @Id and is_active for update
            """, new { d.StationId, g.Id }, tx);
        if (l is null) return false;
        var link = l.Value;
        var minutes = (d.Minutes ?? []).Where(m => m.Minute <= now.AddMinutes(2) && m.Minute >= now.AddDays(-7) && m.Counts >= 0 && m.RunSeconds is >= 0 and <= 60)
            .Select(m => new { minute = DateTime.SpecifyKind(new DateTime(m.Minute.ToUniversalTime().Ticks / TimeSpan.TicksPerMinute * TimeSpan.TicksPerMinute), DateTimeKind.Utc), counts = decimal.Round(m.Counts, 3), run = m.RunSeconds, d.StationId })
            .GroupBy(m => m.minute).Select(x => x.Last()).ToList();
        await conn.ExecuteAsync("""
            insert into machine_minutes(station_id, minute, counts, run_seconds) values (@StationId, @minute, @counts, @run)
            on conflict (station_id, minute) do update set counts = excluded.counts, run_seconds = excluded.run_seconds, received_at = now()
            """, minutes, tx);
        var states = (d.States ?? []).Where(s => s.State is "run" or "stop" && s.At <= now.AddMinutes(2) && s.At >= now.AddDays(-7)).Select(s => (At: s.At.ToUniversalTime(), State: s.State!)).ToList();
        await conn.ExecuteAsync("insert into machine_states(station_id, at, state) values (@st, @At, @State) on conflict do nothing", states.Select(s => new { st = link.Station, s.At, s.State }).ToList(), tx);

        var open = await conn.QuerySingleOrDefaultAsync<(int Id, string Source, DateTime Start)?>("select id, source, started_at from shopfloor_downtimes where station_id = @Station and ended_at is null", new { link.Station }, tx);
        var (actions, stopSince, lastAt, last) = MachineRules.Apply(new MachineRules.State(link.StopSince, link.LastStateAt, open?.Source == "machine", open?.Source == "station"), states, link.MinStop, now);
        if (link.Auto)
            foreach (var a in actions)
                switch (a)
                {
                    case MachineAction.Open o: await OpenDownAsync(conn, tx, g.CompanyId, link.Station, o.Start, null); break;
                    case MachineAction.AddClosed c: await OpenDownAsync(conn, tx, g.CompanyId, link.Station, c.Start, c.End); break;
                    case MachineAction.CloseOpen c: await CloseDownAsync(conn, tx, link.Station, open!.Value.Id, open.Value.Start, c.At); break;
                }
        await conn.ExecuteAsync("""
            update machine_links set stop_since = @stopSince, last_state_at = coalesce(@lastAt, last_state_at), last_state = coalesce(@last, last_state), last_data_at = now(),
                last_error = @err, last_error_at = case when @err is null then last_error_at else now() end where station_id = @Station
            """, new { stopSince = link.Auto ? stopSince : null, lastAt, last, err = d.Error is { Length: > 500 } e ? e[..500] : d.Error, link.Station }, tx);
        return true;
    }

    /// <summary>Ghi lần dừng do máy báo; lượt đang chạy tạm dừng từ lúc máy dừng (lần dừng đã kết thúc thì tạm dừng rồi tiếp tục).</summary>
    private static async Task OpenDownAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int station, DateTime start, DateTime? end)
    {
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_downtimes where station_id = @station and started_at < coalesce(@end::timestamptz, 'infinity') and coalesce(ended_at, 'infinity') > @start)",
                new { station, start, end }, tx)) return;
        var worker = await conn.ExecuteScalarAsync<int?>("select worker_id from shopfloor_logins where station_id = @station and logout_at is null order by login_at limit 1", new { station }, tx);
        await conn.ExecuteAsync("""
            insert into shopfloor_downtimes(company_id, down_key, station_id, started_at, ended_at, worker_id, note, source) values (@companyId, gen_random_uuid(), @station, @start, @end, @worker, 'Máy báo dừng', 'machine')
            """, new { companyId, station, start, end, worker }, tx);
        var run = await conn.QuerySingleOrDefaultAsync<(int Id, DateTime Started, string Status)?>("select id, started_at, status from shopfloor_runs where station_id = @station and status <> 'done'", new { station }, tx);
        if (run is not { } r || r.Started >= (end ?? start)) return;
        if (end is DateTime e)
        {
            if (r.Status != "running") return;
            await conn.ExecuteAsync("insert into shopfloor_run_events(run_id, kind, at, client_id) values (@Id, 'pause', greatest(@start, @Started), gen_random_uuid()), (@Id, 'resume', @e, gen_random_uuid())",
                new { r.Id, start, r.Started, e }, tx);
            return;
        }
        if (r.Status == "running")
            await conn.ExecuteAsync("insert into shopfloor_run_events(run_id, kind, at, client_id) values (@Id, 'pause', greatest(@start, @Started), gen_random_uuid()); update shopfloor_runs set status = 'paused' where id = @Id",
                new { r.Id, start, r.Started }, tx);
    }

    /// <summary>Máy chạy lại: đóng lần dừng do máy mở; lượt làm tiếp tục nếu tạm dừng vì lần dừng này (công nhân tự tạm dừng trước đó thì giữ nguyên).</summary>
    private static async Task CloseDownAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int station, int downId, DateTime start, DateTime at)
    {
        await conn.ExecuteAsync("update shopfloor_downtimes set ended_at = greatest(@at, started_at) where id = @downId", new { at, downId }, tx);
        var run = await conn.QuerySingleOrDefaultAsync<(int Id, DateTime? LastPause)?>("""
            select r.id, (select max(e.at) from shopfloor_run_events e where e.run_id = r.id and e.kind = 'pause') from shopfloor_runs r where r.station_id = @station and r.status = 'paused'
            """, new { station }, tx);
        if (run is { } r && r.LastPause >= start)
            await conn.ExecuteAsync("insert into shopfloor_run_events(run_id, kind, at, client_id) values (@Id, 'resume', greatest(@at, @LastPause), gen_random_uuid()); update shopfloor_runs set status = 'running' where id = @Id",
                new { r.Id, at, r.LastPause }, tx);
    }

    /// <summary>Số máy đếm được (đã nhân số sản phẩm mỗi lần đếm) trong khoảng. Số lưu theo phút: phút bắt đầu thuộc lượt này, trừ khi lượt trước của trạm kết thúc trong phút đó (thì thuộc lượt trước) — hai lượt nối tiếp không chia trùng một phút.</summary>
    public static async Task<decimal?> QtySinceAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction? tx, int stationId, DateTime fromUtc, DateTime? toUtc = null)
        => await conn.ExecuteScalarAsync<decimal?>("""
            select (select coalesce(sum(m.counts), 0) from machine_minutes m where m.station_id = l.station_id and m.minute <= coalesce(@toUtc::timestamptz, now())
                and m.minute >= date_trunc('minute', @fromUtc) + case when exists(select 1 from shopfloor_runs r where r.station_id = l.station_id and r.status = 'done'
                    and r.ended_at >= date_trunc('minute', @fromUtc) and r.ended_at <= @fromUtc) then interval '1 minute' else interval '0' end) * l.units_per_count
            from machine_links l where l.station_id = @stationId and l.is_active
            """, new { stationId, fromUtc, toUtc }, tx);
}
