using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record GatewayInput(string? Code, string? Name, bool IsActive = true);
public sealed record MachineLinkInput(int StationId, int GatewayId, string? Protocol, JsonElement Config, decimal UnitsPerCount = 1, bool AutoDowntime = true, int MinStopSeconds = 180, bool IsActive = true,
    int OfflineSeconds = 180);
public sealed record GatewayMinute(DateTime Minute, decimal Counts, int RunSeconds);
public sealed record GatewayState(DateTime At, string? State);
public sealed record GatewaySample(DateTime At, decimal Odometer);
public sealed record GatewayLinkData(int StationId, List<GatewayMinute>? Minutes, List<GatewayState>? States, string? Error, List<GatewaySample>? Samples = null);
public sealed record GatewayCert(string? Thumbprint, string? Subject, DateTime? NotAfter);
public sealed record GatewayDataInput(string? Version, int? Buffered, List<GatewayLinkData>? Links, int? Dropped = null, int? Quarantined = null, GatewayCert? OwnCert = null, List<GatewayCert>? RejectedCerts = null, GatewayCert? UserCert = null);
public sealed record MachineSettingsInput(int? RetentionDays);
public sealed record DowntimeOrderInput(int MaintenanceOrderId);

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
            var trusted = await conn.ExecuteScalarAsync<string[]>("select trusted_certs from machine_gateways where id = @Id", new { g.Id });
            return Results.Ok(new { gateway = new { code = g.Code, name = g.Name }, server_time = DateTime.UtcNow, trusted_certs = trusted, links });
        });

        gw.MapPost("/data", async (HttpContext ctx, Db db, GatewayDataInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var g = await AuthAsync(ctx, conn);
            var data = i.Links ?? [];
            if (data.Count > 200 || data.Sum(x => (x.Minutes?.Count ?? 0) + (x.States?.Count ?? 0)) > 20000) throw new ErpException("Gửi tối đa 200 máy, 20.000 dòng một lần.");
            static object? Cert(GatewayCert? c) => c?.Thumbprint is { Length: > 0 and <= 64 } t ? new { thumbprint = t.ToUpperInvariant(), subject = c.Subject is { Length: > 300 } s ? s[..300] : c.Subject, not_after = c.NotAfter } : null;
            await conn.ExecuteAsync("""
                update machine_gateways set version = @v, buffered = @b, dropped = @Dropped, quarantined = @Quarantined, own_cert = @own::jsonb, user_cert = @usr::jsonb,
                    rejected_certs = (select jsonb_agg(x) from jsonb_array_elements(@rej::jsonb) x where not (x->>'thumbprint' = any(trusted_certs))) where id = @Id
                """, new { v = i.Version is { Length: > 30 } v0 ? v0[..30] : i.Version, b = i.Buffered, i.Dropped, i.Quarantined, own = JsonSerializer.Serialize(Cert(i.OwnCert)), usr = JsonSerializer.Serialize(Cert(i.UserCert)),
                    rej = JsonSerializer.Serialize((i.RejectedCerts ?? []).Take(50).Select(Cert).Where(x => x is not null)), g.Id });
            await PruneAsync(conn, g.CompanyId);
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
            var gateways = (await conn.QueryAsync("select id, code, name, token_hint, is_active, last_seen, last_ip, version, buffered, dropped, quarantined, own_cert::text as own_cert, rejected_certs::text as rejected_certs, trusted_certs, user_cert::text as user_cert from machine_gateways where company_id = @c order by code", new { c })).ToList();
            foreach (var gwr in gateways)
            {
                var d = (IDictionary<string, object?>)gwr;
                d["own_cert"] = gwr.own_cert is string oc ? JsonNode.Parse(oc) : null; d["rejected_certs"] = gwr.rejected_certs is string rc ? JsonNode.Parse(rc) : null; d["user_cert"] = gwr.user_cert is string uc ? JsonNode.Parse(uc) : null;
            }
            var settings = await conn.QuerySingleOrDefaultAsync("select machine_retention_days as retention_days, machine_pruned_at as pruned_at from company_settings where company_id = @c", new { c });
            var links = (await conn.QueryAsync("""
                select l.station_id, s.code as station_code, s.name as station_name, l.gateway_id, gw.code as gateway_code, l.protocol, l.config::text as config, l.units_per_count, l.auto_downtime,
                       l.min_stop_seconds, l.offline_seconds, l.is_active, l.last_data_at, l.last_state, l.last_state_at, l.last_error, l.last_error_at,
                       coalesce(l.last_data_at < now() - make_interval(secs => l.offline_seconds), true) as offline,
                       (select coalesce(sum(m.counts), 0) * l.units_per_count from machine_minutes m where m.station_id = l.station_id and m.minute >= @from) as qty_today,
                       (select coalesce(sum(m.run_seconds), 0) from machine_minutes m where m.station_id = l.station_id and m.minute >= @from) as run_seconds_today
                from machine_links l join shopfloor_stations s on s.id = l.station_id join machine_gateways gw on gw.id = l.gateway_id where l.company_id = @c order by s.code
                """, new { c, from = ShopfloorStore.Utc(ShopfloorStore.VnNow().Date) })).ToList();
            foreach (var l in links) { var d = (IDictionary<string, object?>)l; d["config"] = JsonNode.Parse((string)l.config); }
            return Results.Ok(new { gateways, links, settings });
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("/settings", async (HttpContext ctx, Db db, MachineSettingsInput i) =>
        {
            if (i.RetentionDays is < 30 or > 36500) throw new ErpException("Giữ số liệu máy ít nhất 30 ngày, hoặc để trống để giữ hết.");
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                insert into company_settings(company_id, machine_retention_days, updated_by, updated_at) values (@c, @RetentionDays, @u, now())
                on conflict (company_id) do update set machine_retention_days = excluded.machine_retention_days, updated_by = excluded.updated_by, updated_at = now()
                """, new { c = ctx.CompanyId(), i.RetentionDays, u = ctx.UserId() });
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "update", "company_settings", ctx.CompanyId(), $"Giữ số liệu máy: {(i.RetentionDays is int d ? $"{d} ngày" : "giữ hết")}");
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // Tin cậy chứng thư máy chủ OPC UA bộ thu đã báo bị từ chối; bộ thu chuyển sang kho tin cậy ở lần lấy cấu hình sau.
        g.MapPost("/gateways/{id:int}/trust", async (HttpContext ctx, Db db, int id, GatewayCert i) =>
        {
            var t = (i.Thumbprint ?? "").Trim().ToUpperInvariant();
            if (!System.Text.RegularExpressions.Regex.IsMatch(t, "^[0-9A-F]{40,64}$")) throw new ErpException("Dấu vân tay chứng thư không hợp lệ.");
            await using var conn = await db.OpenAsync();
            var subject = await conn.ExecuteScalarAsync<string?>("""
                update machine_gateways set trusted_certs = array_append(array_remove(trusted_certs, @t), @t),
                    rejected_certs = (select jsonb_agg(x) from jsonb_array_elements(coalesce(rejected_certs, '[]')) x where x->>'thumbprint' <> @t)
                where id = @id and company_id = @c returning code
                """, new { t, id, c = ctx.CompanyId() }) ?? throw new ErpException("Không tìm thấy bộ thu.", 404);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "trust", "machine_gateways", id, $"Tin cậy chứng thư máy chủ OPC UA {t}");
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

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
            await OwnRecord.EnsureAsync(conn, null, "machine_gateways", id, ctx.CompanyId(), "Không tìm thấy bộ thu.");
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
            if (i.OfflineSeconds is < 30 or > 86400) throw new ErpException("Không nhận số liệu bao lâu thì báo mất tín hiệu: 30 đến 86.400 giây.");
            await using var conn = await db.OpenAsync();
            await ShopfloorEndpointsGuard(conn, c);
            var st = await conn.QuerySingleOrDefaultAsync<(string? Code, string Kind)>("select code, kind from shopfloor_stations where id = @StationId and company_id = @c", new { i.StationId, c });
            if (st.Code is null) throw new ErpException("Không tìm thấy trạm.", 404);
            if (st.Kind != "station") throw new ErpException("Màn hình tổng xưởng không gắn máy.");
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from machine_gateways where id = @GatewayId and company_id = @c)", new { i.GatewayId, c })) throw new ErpException("Không tìm thấy bộ thu.", 404);
            await conn.ExecuteAsync("""
                insert into machine_links(station_id, company_id, gateway_id, protocol, config, units_per_count, auto_downtime, min_stop_seconds, offline_seconds, is_active, updated_by)
                values (@StationId, @c, @GatewayId, @protocol, @config::jsonb, @UnitsPerCount, @AutoDowntime, @MinStopSeconds, @OfflineSeconds, @IsActive, @u)
                on conflict (station_id) do update set gateway_id = excluded.gateway_id, protocol = excluded.protocol, config = excluded.config, units_per_count = excluded.units_per_count,
                    auto_downtime = excluded.auto_downtime, min_stop_seconds = excluded.min_stop_seconds, offline_seconds = excluded.offline_seconds, is_active = excluded.is_active, updated_by = excluded.updated_by, updated_at = now(),
                    stop_since = case when excluded.is_active and excluded.auto_downtime then machine_links.stop_since end
                """, new { i.StationId, c, i.GatewayId, protocol, config = config.ToJsonString(), i.UnitsPerCount, i.AutoDowntime, i.MinStopSeconds, i.OfflineSeconds, i.IsActive, u = ctx.UserId() });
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
        // Bộ đếm cộng dồn tụt xuống: rollover = quay vòng qua giá trị lớn nhất (cộng phần còn lại), positive = chỉ cộng phần tăng, bỏ qua lần tụt.
        (string Reset, decimal? Max) Reset(JsonElement o, string resetKey, string maxKey, string def, decimal? defMax)
        {
            var r = S(o, resetKey) ?? def;
            if (r is not ("rollover" or "positive")) throw new ErpException("Bộ đếm tụt xuống: rollover (quay vòng) hoặc positive (chỉ cộng phần tăng).");
            decimal? max = o.TryGetProperty(maxKey, out var mv) && mv.ValueKind == JsonValueKind.Number ? mv.GetDecimal() : defMax;
            if (r == "rollover" && (max is null or <= 0 or > uint.MaxValue)) throw new ErpException("Bộ đếm quay vòng: nhập giá trị lớn nhất của bộ đếm (ví dụ 65535, 32767, 999999).");
            return (r, r == "rollover" ? max : null);
        }
        // OPC UA khai bằng địa chỉ điểm cuối opc.tcp://máy:cổng/đường_dẫn; máy, cổng lấy từ đó để hiển thị.
        Uri? opc = null;
        if (protocol == "opcua")
        {
            var u = S(cfg, "endpoint_url") ?? throw new ErpException("Nhập địa chỉ điểm cuối OPC UA, dạng opc.tcp://192.168.1.10:4840.");
            if (!Uri.TryCreate(u, UriKind.Absolute, out opc) || opc.Scheme != "opc.tcp" || u.Length > 300) throw new ErpException("Địa chỉ điểm cuối OPC UA dạng opc.tcp://máy:cổng/đường dẫn.");
        }
        var host = opc?.Host ?? S(cfg, "host") ?? throw new ErpException("Nhập địa chỉ (IP hoặc tên máy) của máy, PLC hoặc máy chủ MQTT.");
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
                var (reset, max) = Reset(counter, "reset", "max", "rollover", words == 2 ? uint.MaxValue : ushort.MaxValue);
                var c = new JsonObject { ["area"] = area, ["address"] = I(counter, "address", -1, 0, 65535, "Địa chỉ bộ đếm"), ["words"] = words, ["word_order"] = order, ["reset"] = reset, ["max"] = max };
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
                var (reset, max) = Reset(cfg, "counter_reset", "counter_max", "positive", null);
                return new JsonObject
                {
                    ["counter_reset"] = reset, ["counter_max"] = max,
                    ["host"] = host, ["port"] = I(cfg, "port", 1883, 1, 65535, "Cổng"), ["tls"] = cfg.TryGetProperty("tls", out var tls) && tls.ValueKind == JsonValueKind.True,
                    ["username"] = S(cfg, "username"), ["password_env"] = env, ["counter_topic"] = ct, ["counter_mode"] = mode, ["counter_field"] = S(cfg, "counter_field"),
                    ["run_topic"] = S(cfg, "run_topic"), ["run_field"] = S(cfg, "run_field"), ["run_values"] = new JsonArray([.. values.Select(v => (JsonNode)v)]), ["idle_seconds"] = idle,
                };
            }
            case "opcua":
            {
                // Mặc định như các bộ đọc OPC UA công nghiệp: SignAndEncrypt, Basic256Sha256 (Basic128Rsa15, Basic256 đã bị loại khỏi chuẩn); không tự tin cậy chứng thư máy chủ.
                var mode = S(cfg, "security_mode") ?? "SignAndEncrypt";
                if (mode is not ("None" or "Sign" or "SignAndEncrypt")) throw new ErpException("Chế độ bảo mật OPC UA: None, Sign hoặc SignAndEncrypt.");
                var policy = S(cfg, "security_policy") ?? (mode == "None" ? "None" : "Basic256Sha256");
                if (cfg.TryGetProperty("auto_accept_server_cert", out _)) throw new ErpException("Không tự tin cậy chứng thư máy chủ OPC UA: bấm Tin cậy ở bộ thu sau khi đối chiếu dấu vân tay chứng thư.");
                if (policy is not ("None" or "Basic256Sha256" or "Aes128_Sha256_RsaOaep" or "Aes256_Sha256_RsaPss")) throw new ErpException("Chính sách bảo mật OPC UA: None, Basic256Sha256, Aes128_Sha256_RsaOaep hoặc Aes256_Sha256_RsaPss.");
                if ((mode == "None") != (policy == "None")) throw new ErpException("Chế độ None đi với chính sách None; Sign, SignAndEncrypt cần chính sách có mã hoá.");
                var cn = S(cfg, "counter_node") ?? throw new ErpException("Nhập mã điểm (NodeId) bộ đếm, dạng ns=2;s=Machine1.Counter.");
                var rn = S(cfg, "run_node");
                foreach (var node in new[] { cn, rn }.OfType<string>())
                    if (node.Length > 300 || !System.Text.RegularExpressions.Regex.IsMatch(node, @"^(ns=\d+;|nsu=[^;]+;)?[isgb]=.+$")) throw new ErpException($"Mã điểm {node} không đúng dạng NodeId (ns=2;s=..., ns=3;i=1001).");
                var cmode = S(cfg, "counter_mode") ?? "total";
                if (cmode is not ("total" or "delta")) throw new ErpException("Bộ đếm là số cộng dồn (total) hoặc số tăng thêm (delta).");
                var env = S(cfg, "password_env");
                if (env is not null && !System.Text.RegularExpressions.Regex.IsMatch(env, "^[A-Za-z_][A-Za-z0-9_]{0,60}$")) throw new ErpException("Tên biến môi trường chứa mật khẩu chỉ gồm chữ, số, gạch dưới.");
                if (cfg.TryGetProperty("password", out _)) throw new ErpException("Không lưu mật khẩu OPC UA ở ERP: đặt vào biến môi trường trên máy chạy bộ thu.");
                // Đăng nhập máy chủ (297): ẩn danh, tên + mật khẩu, hoặc chứng thư người dùng X.509 — bộ thu tự tạo, hoặc tệp PFX đơn vị cấp đặt trên máy bộ thu.
                var auth = S(cfg, "user_auth") ?? (S(cfg, "username") is null ? "anonymous" : "username");
                if (auth is not ("anonymous" or "username" or "certificate")) throw new ErpException("Đăng nhập máy chủ OPC UA: anonymous (ẩn danh), username (tên, mật khẩu) hoặc certificate (chứng thư người dùng).");
                if (auth == "username" && S(cfg, "username") is null) throw new ErpException("Nhập tên đăng nhập máy chủ OPC UA.");
                foreach (var k in new[] { "user_cert_password", "private_key", "user_cert_pfx" })
                    if (cfg.TryGetProperty(k, out _)) throw new ErpException("Không lưu khoá riêng, mật khẩu chứng thư ở ERP: đặt tệp PFX trên máy bộ thu, mật khẩu vào biến môi trường.");
                string? certSource = null, certFile = null, certEnv = null;
                if (auth == "certificate")
                {
                    certSource = S(cfg, "user_cert_source") ?? "auto";
                    if (certSource is not ("auto" or "file")) throw new ErpException("Chứng thư người dùng: auto (bộ thu tự tạo) hoặc file (tệp PFX trên máy bộ thu).");
                    if (certSource == "file")
                    {
                        certFile = S(cfg, "user_cert_file") ?? throw new ErpException("Nhập đường dẫn tệp chứng thư người dùng (.pfx, .p12) trên máy chạy bộ thu.");
                        if (certFile.Length > 260 || certFile.Any(char.IsControl) || !(certFile.EndsWith(".pfx", StringComparison.OrdinalIgnoreCase) || certFile.EndsWith(".p12", StringComparison.OrdinalIgnoreCase))
                            || !System.Text.RegularExpressions.Regex.IsMatch(certFile, @"^([A-Za-z]:[\\/]|\\\\|/)"))
                            throw new ErpException("Tệp chứng thư người dùng: đường dẫn đầy đủ trên máy bộ thu, đuôi .pfx hoặc .p12 (ví dụ C:\\Gateway\\opcua-user.pfx, /etc/gateway/opcua-user.pfx).");
                        certEnv = S(cfg, "user_cert_password_env");
                        if (certEnv is not null && !System.Text.RegularExpressions.Regex.IsMatch(certEnv, "^[A-Za-z_][A-Za-z0-9_]{0,60}$")) throw new ErpException("Tên biến môi trường chứa mật khẩu tệp chứng thư chỉ gồm chữ, số, gạch dưới.");
                    }
                }
                var values = cfg.TryGetProperty("run_values", out var rv) && rv.ValueKind == JsonValueKind.Array ? rv.EnumerateArray().Select(x => x.ToString()).Where(x => x.Length > 0).Take(10).ToArray() : ["true", "1"];
                var (reset, max) = Reset(cfg, "counter_reset", "counter_max", "positive", null);
                var sampling = cfg.TryGetProperty("sampling_ms", out var sm) && sm.ValueKind == JsonValueKind.Number && sm.GetInt32() == -1 ? -1 : I(cfg, "sampling_ms", -1, 50, 60000, "Chu kỳ lấy mẫu (ms; -1 = bằng chu kỳ gửi)");
                return new JsonObject
                {
                    ["endpoint_url"] = opc!.ToString().TrimEnd('/'), ["host"] = host, ["port"] = opc.Port, ["security_mode"] = mode, ["security_policy"] = policy, ["counter_reset"] = reset, ["counter_max"] = max,
                    ["user_auth"] = auth, ["username"] = auth == "username" ? S(cfg, "username") : null, ["password_env"] = auth == "username" ? env : null,
                    ["user_cert_source"] = certSource, ["user_cert_file"] = certFile, ["user_cert_password_env"] = certEnv,
                    ["counter_node"] = cn, ["counter_mode"] = cmode, ["run_node"] = rn,
                    ["run_values"] = new JsonArray([.. values.Select(v => (JsonNode)v)]), ["sampling_ms"] = sampling,
                    ["publishing_ms"] = I(cfg, "publishing_ms", 1000, 100, 60000, "Chu kỳ gửi (ms)"), ["idle_seconds"] = idle,
                };
            }
            default: throw new ErpException("Giao thức: modbus (Modbus TCP), mqtt hoặc opcua.");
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
        await conn.ExecuteAsync("insert into machine_counter_samples(station_id, at, odometer) values (@st, @At, @Odometer) on conflict do nothing",
            (d.Samples ?? []).Where(x => x.Odometer >= 0 && x.At <= now.AddMinutes(2) && x.At >= now.AddDays(-7)).Select(x => new { st = link.Station, At = x.At.ToUniversalTime(), Odometer = decimal.Round(x.Odometer, 3) }).ToList(), tx);

        var open = await conn.QuerySingleOrDefaultAsync<(int Id, string Source, DateTime Start)?>("select id, source, started_at from shopfloor_downtimes where station_id = @Station and ended_at is null", new { link.Station }, tx);
        // Ngưỡng dừng riêng của sản phẩm đang làm (khai ở công đoạn của quy trình), không có thì ngưỡng của máy.
        var minStop = await conn.ExecuteScalarAsync<int?>("""
            select ro.stop_seconds from shopfloor_runs r join routing_operations ro on ro.id = order_op_routing(r.operation_id) where r.station_id = @Station and r.status <> 'done'
            """, new { link.Station }, tx) ?? link.MinStop;
        var (actions, stopSince, lastAt, last) = MachineRules.Apply(new MachineRules.State(link.StopSince, link.LastStateAt, open?.Source == "machine", open?.Source == "station"), states, minStop, now);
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

    /// <summary>
    /// Số máy đếm được trong khoảng (đã nhân số sản phẩm mỗi lần đếm): lấy số cộng dồn của bộ thu ở mẫu cuối cùng trước lúc bắt đầu làm mốc, cộng các phần tăng giữa các mẫu
    /// đến lúc kết thúc (số cộng dồn tụt — bộ thu mất tệp lưu — thì tính từ 0). Sai lệch tối đa một chu kỳ gửi của bộ thu ở mỗi đầu; hai lượt nối tiếp không trùng.
    /// </summary>
    public static async Task<decimal?> QtySinceAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction? tx, int stationId, DateTime fromUtc, DateTime? toUtc = null)
        => await conn.ExecuteScalarAsync<decimal?>("""
            with s as (
                select at, odometer, lag(odometer) over (order by at) as prev from machine_counter_samples
                where station_id = @stationId and at <= coalesce(@toUtc::timestamptz, now())
                  and at >= coalesce((select max(at) from machine_counter_samples where station_id = @stationId and at <= @fromUtc), @fromUtc))
            select (select coalesce(sum(case when odometer >= prev then odometer - prev else odometer end), 0) from s where prev is not null) * l.units_per_count
            from machine_links l where l.station_id = @stationId and l.is_active
            """, new { stationId, fromUtc, toUtc }, tx);

    /// <summary>Xoá số liệu máy cũ hơn số ngày đơn vị khai giữ (mỗi ngày một lần, khi bộ thu gửi số); không khai thì giữ hết.</summary>
    private static async Task PruneAsync(NpgsqlConnection conn, int companyId)
    {
        var days = await conn.ExecuteScalarAsync<int?>("""
            update company_settings set machine_pruned_at = now() where company_id = @companyId and machine_retention_days is not null
              and coalesce(machine_pruned_at, '-infinity') < now() - interval '1 day' returning machine_retention_days
            """, new { companyId });
        if (days is not int d) return;
        await conn.ExecuteAsync("""
            delete from machine_minutes m using shopfloor_stations s where s.id = m.station_id and s.company_id = @companyId and m.minute < now() - make_interval(days => @d);
            delete from machine_counter_samples m using shopfloor_stations s where s.id = m.station_id and s.company_id = @companyId and m.at < now() - make_interval(days => @d);
            delete from machine_states m using shopfloor_stations s where s.id = m.station_id and s.company_id = @companyId and m.at < now() - make_interval(days => @d);
            """, new { companyId, d }, commandTimeout: 300);
    }
}
