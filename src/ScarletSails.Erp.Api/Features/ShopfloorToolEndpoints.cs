using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record MoldInput(decimal Cavities, decimal? Life, int WarnPct = 90);
public sealed record AutoMeterInput(int AssetId, string? Unit, string? Source, DateTime BaseDate, decimal BaseValue);

/// <summary>
/// Điều hành xưởng (275): khuôn, dụng cụ (tài sản hoặc công cụ dụng cụ khai thêm số sản phẩm mỗi lần dập, tuổi thọ), chỉ số máy tự lấy từ báo cáo công đoạn
/// (giờ chạy, số làm, số lần dập — kế hoạch bảo trì theo chỉ số dùng luôn), truy xuất tại máy (lô vật tư nạp vào máy, ai làm, máy nào, khuôn nào).
/// </summary>
public static class ShopfloorToolEndpoints
{
    public static readonly Dictionary<string, string> Sources = new() { ["run_hours"] = "Giờ chạy", ["output"] = "Số sản phẩm làm", ["shots"] = "Số lần dập của khuôn" };

    /// <summary>Khuôn: tổng số lần dập, số lần từ lần bảo trì xong gần nhất, nơi đang lắp.</summary>
    public const string MoldSql = """
        select f.id, f.code, f.name, f.kind, f.mold_cavities, f.mold_life, f.mold_warn_pct, f.disposal_date is not null as disposed,
               coalesce((select sum(x.shots) from production_report_tools x where x.asset_id = f.id), 0) as shots,
               coalesce((select sum(x.shots) from production_report_tools x join production_operation_reports r on r.id = x.report_id
                         where x.asset_id = f.id and r.report_date > coalesce((select max(o.completed_date) from maintenance_orders o where o.asset_id = f.id and o.status = 'done'), '-infinity')), 0) as shots_since_maintenance,
               (select max(o.completed_date)::timestamp from maintenance_orders o where o.asset_id = f.id and o.status = 'done') as last_maintenance,
               (select s.code from shopfloor_tool_mounts m join shopfloor_stations s on s.id = m.station_id where m.asset_id = f.id and m.removed_at is null) as station_code
        from fixed_assets f where f.company_id = @c and f.mold_cavities is not null
        """;

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/shopfloor").RequireAuthorization().CompanyScope();

        g.MapGet("/tools", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync(MoldSql + " order by f.code", new { c = ctx.CompanyId() })).ToList();
            var routes = (await conn.QueryAsync<(int Asset, string Item, int Seq, string Name)>("""
                select t.asset_id, i.code, ro.seq, ro.name from routing_operation_tools t join routing_operations ro on ro.id = t.routing_operation_id join items i on i.id = ro.item_id
                where ro.company_id = @c order by i.code, ro.seq
                """, new { c = ctx.CompanyId() })).ToLookup(x => x.Asset);
            foreach (var r in rows)
            {
                var d = (IDictionary<string, object?>)r;
                d["operations"] = string.Join(", ", routes[(int)r.id].Select(x => $"{x.Item} CĐ {x.Seq}"));
                d["life_pct"] = r.mold_life is decimal l && l > 0 ? decimal.Round((decimal)r.shots * 100 / l, 1) : null;
            }
            return Results.Ok(rows);
        }).RequirePerm(Perm.VoucherView);

        // Khuôn dùng được cho một công đoạn của lệnh (theo quy trình); trống = công đoạn không cần khuôn.
        g.MapGet("/operations/{opId:int}/tools", async (HttpContext ctx, Db db, int opId) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select f.id, f.code, f.name, f.mold_cavities from routing_operation_tools t join fixed_assets f on f.id = t.asset_id
                join production_order_operations p on p.id = @opId join production_orders o on o.id = p.order_id and o.company_id = @c
                where t.routing_operation_id = order_op_routing(@opId) order by f.code
                """, new { opId, c = ctx.CompanyId() }));
        }).RequirePerm(Perm.VoucherView);

        // In nhãn mã QR cho khuôn (dán lên khuôn, quét khi lắp ở trạm).
        g.MapGet("/tools/labels.pdf", async (HttpContext ctx, Db db, string? ids) =>
        {
            var list = (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => int.TryParse(x, out var n) ? n : 0).Where(n => n > 0).Distinct().ToArray();
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync<(string Code, string Name, decimal Cav, decimal? Life, decimal Shots)>("""
                select f.code, f.name, f.mold_cavities, f.mold_life, coalesce((select sum(x.shots) from production_report_tools x where x.asset_id = f.id), 0)
                from fixed_assets f where f.company_id = @c and f.mold_cavities is not null and (cardinality(@list) = 0 or f.id = any(@list)) order by f.code
                """, new { c = ctx.CompanyId(), list })).ToList();
            if (rows.Count == 0) throw new ErpException("Chưa có khuôn để in nhãn.");
            using var gen = new QRCoder.QRCodeGenerator();
            var labels = rows.Select(r => { using var d = gen.CreateQrCode($"KH:{r.Code}", QRCoder.QRCodeGenerator.ECCLevel.M); return new MoldLabel(r.Code, new QRCoder.PngByteQRCode(d).GetGraphic(8), r.Name, r.Cav, r.Life, r.Shots); }).ToList();
            return Results.File(VoucherPrint.MoldLabels(labels), Pdf.ContentType, "NhanKhuon.pdf");
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/tools/candidates", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("select id, code, name, kind from fixed_assets where company_id = @c and mold_cavities is null and disposal_date is null order by code limit 2000", new { c = ctx.CompanyId() }));
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("/tools/{id:int}", async (HttpContext ctx, Db db, int id, MoldInput i) =>
        {
            if (i.Cavities <= 0 || decimal.Round(i.Cavities, 2) != i.Cavities) throw new ErpException("Số sản phẩm mỗi lần dập lớn hơn 0, tối đa 2 số lẻ.");
            if (i.Life is decimal l && (l <= 0 || decimal.Round(l, 0) != l)) throw new ErpException("Tuổi thọ là số lần dập nguyên, lớn hơn 0.");
            if (i.WarnPct is < 50 or > 100) throw new ErpException("Nhắc khi đạt 50% đến 100% tuổi thọ.");
            await using var conn = await db.OpenAsync();
            var code = await conn.QuerySingleOrDefaultAsync<string>("""
                update fixed_assets set mold_cavities = @Cavities, mold_life = @Life, mold_warn_pct = @WarnPct where id = @id and company_id = @c returning code
                """, new { i.Cavities, i.Life, i.WarnPct, id, c = ctx.CompanyId() }) ?? throw new ErpException("Không tìm thấy tài sản, công cụ.", 404);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "update", "fixed_assets", id, $"Khuôn {code}: {i.Cavities:0.##} sản phẩm mỗi lần dập, tuổi thọ {i.Life:#,0}");
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        g.MapDelete("/tools/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await OwnRecord.EnsureAsync(conn, null, "fixed_assets", id, ctx.CompanyId(), "Không tìm thấy khuôn.");
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from production_report_tools where asset_id = @id) or exists(select 1 from shopfloor_tool_mounts where asset_id = @id) or exists(select 1 from routing_operation_tools where asset_id = @id)", new { id }))
                throw new ErpException("Khuôn đã dùng hoặc đã gắn vào quy trình: không bỏ được.", 409);
            if (await conn.ExecuteAsync("update fixed_assets set mold_cavities = null, mold_life = null where id = @id and company_id = @c and mold_cavities is not null", new { id, c = ctx.CompanyId() }) == 0)
                throw new ErpException("Không tìm thấy khuôn.", 404);
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        // ---------------- chỉ số máy tự lấy từ xưởng
        g.MapGet("/meters", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select m.asset_id, f.code as asset_code, f.name as asset_name, m.unit, m.source, m.base_date::timestamp as base_date, m.base_value,
                       (select r.value from asset_meter_readings r where r.asset_id = m.asset_id and r.unit = m.unit order by r.reading_date desc limit 1) as current_value,
                       (select r.reading_date::timestamp from asset_meter_readings r where r.asset_id = m.asset_id and r.unit = m.unit order by r.reading_date desc limit 1) as current_date,
                       (select count(*) from maintenance_plans p where p.asset_id = m.asset_id and p.meter_unit = m.unit and p.is_active)::int as plans
                from asset_auto_meters m join fixed_assets f on f.id = m.asset_id where f.company_id = @c order by f.code, m.unit
                """, new { c = ctx.CompanyId() }));
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("/meters", async (HttpContext ctx, Db db, AutoMeterInput i) =>
        {
            var companyId = ctx.CompanyId();
            var unit = (i.Unit ?? "").Trim();
            if (unit.Length is 0 or > 30) throw new ErpException("Nhập đơn vị đo (tối đa 30 ký tự), trùng đơn vị ở kế hoạch bảo trì theo chỉ số.");
            if (i.Source is null || !Sources.ContainsKey(i.Source)) throw new ErpException("Chọn nguồn: giờ chạy, số sản phẩm làm hoặc số lần dập.");
            if (i.BaseValue < 0 || decimal.Round(i.BaseValue, 2) != i.BaseValue) throw new ErpException("Chỉ số mốc không âm, tối đa 2 số lẻ.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('asset-meter:' || @AssetId))", new { i.AssetId }, tx);
            var a = await conn.QuerySingleOrDefaultAsync<(string? Code, bool Mold)>("select code, mold_cavities is not null from fixed_assets where id = @AssetId and company_id = @companyId", new { i.AssetId, companyId }, tx);
            if (a.Code is null) throw new ErpException("Không tìm thấy tài sản.", 404);
            if (i.Source == "shots" && !a.Mold) throw new ErpException($"{a.Code} chưa khai là khuôn: số lần dập chỉ dùng cho khuôn.");
            if (await conn.ExecuteScalarAsync<DateTime?>("select max(reading_date)::timestamp from asset_meter_readings where asset_id = @AssetId and unit = @unit and source = 'manual' and reading_date > @d::date",
                    new { i.AssetId, unit, d = i.BaseDate.Date }, tx) is DateTime last)
                throw new ErpException($"Đã có chỉ số {unit} ghi tay đến ngày {last:dd/MM/yyyy}: chọn ngày mốc từ ngày đó trở đi.");
            await conn.ExecuteAsync("""
                insert into asset_auto_meters(asset_id, unit, source, base_date, base_value, created_by) values (@AssetId, @unit, @Source, @d, @BaseValue, @u)
                on conflict (asset_id, unit) do update set source = excluded.source, base_date = excluded.base_date, base_value = excluded.base_value
                """, new { i.AssetId, unit, i.Source, d = i.BaseDate.Date, i.BaseValue, u = ctx.UserId() }, tx);
            await conn.ExecuteAsync("select asset_auto_meter_rebuild(@AssetId)", new { i.AssetId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "asset_auto_meters", i.AssetId, $"{a.Code} {unit}: {Sources[i.Source]}, mốc {i.BaseValue:#,0.##} ngày {i.BaseDate:dd/MM/yyyy}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.MaintenanceEdit);

        // Bỏ tự động: các số đã ghi giữ lại thành số ghi tay (lệnh bảo trì đã dùng làm mốc).
        g.MapDelete("/meters/{assetId:int}/{unit}", async (HttpContext ctx, Db db, int assetId, string unit) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (await conn.ExecuteAsync("delete from asset_auto_meters m using fixed_assets f where f.id = m.asset_id and m.asset_id = @assetId and m.unit = @unit and f.company_id = @c", new { assetId, unit, c = ctx.CompanyId() }, tx) == 0)
                throw new ErpException("Không tìm thấy chỉ số tự động.", 404);
            await conn.ExecuteAsync("update asset_meter_readings set source = 'manual' where asset_id = @assetId and unit = @unit and source = 'auto'", new { assetId, unit }, tx);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.MaintenanceEdit);

        // ---------------- truy xuất tại máy
        // Lô thành phẩm: các lượt làm của dòng lệnh đã làm ra lô (trạm, máy, khuôn, người làm, lô vật tư nạp). Lô vật tư: nạp vào lượt nào, ra lô thành phẩm nào.
        g.MapGet("/trace", async (HttpContext ctx, Db db, string lot, string? kind) =>
        {
            var c = ctx.CompanyId();
            lot = lot.Trim();
            if (lot.Length == 0) throw new ErpException("Nhập số lô.");
            await using var conn = await db.OpenAsync();
            List<int> lines;
            object roots;
            if ((kind ?? "finished") == "finished")
            {
                var comp = (await conn.QueryAsync<(int Line, string Order, string Item, string Name, DateTime Date, decimal Qty)>("""
                    select pc.line_id, o.code, i.code, i.name, pc.completion_date::timestamp, pc.quantity from production_completions pc join production_orders o on o.id = pc.order_id
                    join production_order_lines l on l.id = pc.line_id join items i on i.id = l.item_id where o.company_id = @c and pc.lot_no = @lot order by pc.completion_date
                    """, new { c, lot })).ToList();
                if (comp.Count == 0) throw new ErpException($"Không có lần báo hoàn thành nào ghi lô {lot}.", 404);
                lines = [.. comp.Select(x => x.Line).Distinct()];
                roots = comp.Select(x => new { order_code = x.Order, item_code = x.Item, item_name = x.Name, date = x.Date, quantity = x.Qty });
            }
            else
            {
                var loads = (await conn.QueryAsync<(int Line, string Item, string Name, DateTime At, string Station)>("""
                    select p.line_id, i.code, i.name, m.loaded_at, s.code from shopfloor_material_loads m join production_order_operations p on p.id = m.operation_id
                    join items i on i.id = m.item_id join shopfloor_stations s on s.id = m.station_id where m.company_id = @c and m.lot_no = @lot order by m.loaded_at
                    """, new { c, lot })).ToList();
                if (loads.Count == 0) throw new ErpException($"Lô {lot} chưa được nạp vào máy nào ở trạm.", 404);
                lines = [.. loads.Select(x => x.Line).Distinct()];
                roots = loads.Select(x => new { item_code = x.Item, item_name = x.Name, loaded_at = x.At, station_code = x.Station });
            }
            var runs = await conn.QueryAsync("""
                select r.id as report_id, o.code as order_code, i.code as item_code, p.seq, p.name as operation_name, r.report_date, r.good_qty, r.scrap_qty, r.rework_qty,
                       s.code as station_code, a.code as asset_code, sr.started_at, sr.ended_at,
                       (select string_agg(k.code || ' ' || k.name, ', ' order by k.code) from production_report_workers w join shopfloor_workers k on k.id = w.worker_id where w.report_id = r.id) as workers,
                       (select string_agg(f.code, ', ' order by f.code) from production_report_tools t join fixed_assets f on f.id = t.asset_id where t.report_id = r.id) as tools,
                       (select string_agg(mi.code || ' lô ' || m.lot_no || case when m.issued then '' else ' (chưa xuất cho lệnh)' end, ', ' order by m.loaded_at)
                        from shopfloor_material_loads m join items mi on mi.id = m.item_id where m.run_id = sr.id) as materials,
                       pc.lot_no as finished_lot
                from production_operation_reports r join production_order_operations p on p.id = r.operation_id join production_orders o on o.id = r.order_id
                join production_order_lines l on l.id = p.line_id join items i on i.id = l.item_id left join fixed_assets a on a.id = r.asset_id
                left join shopfloor_runs sr on sr.report_id = r.id left join shopfloor_stations s on s.id = sr.station_id left join production_completions pc on pc.id = r.completion_id
                where o.company_id = @c and p.line_id = any(@lines) and r.qc_check_id is null order by o.code, p.seq, r.report_date, r.id
                """, new { c, lines = lines.ToArray() });
            return Results.Ok(new { roots, runs });
        }).RequireAnyPerm(Perm.ReportView, Perm.VoucherView);
    }
}
