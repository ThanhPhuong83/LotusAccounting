using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record HrmConnectionInput(string? BaseUrl, string? ApiKey, bool SyncTeam = true, string? SendWhen = "closed");
public sealed record OutputEditInput(decimal Qty, decimal DefectQty, decimal Hours, string? Reason);
public sealed record OutputConfirmInput(List<long>? Ids, bool Undo = false);
public sealed record OutputMonthInput(DateTime Month, bool DryRun = false);

/// <summary>
/// Sản lượng công nhân (275): mỗi dòng là phần của một người trong một báo cáo công đoạn lập ở trạm (chia theo giờ có mặt). Tổ trưởng sửa (có lý do), xác nhận;
/// kế toán chốt tháng; tháng đã chốt chỉ sửa bằng điều chỉnh có lý do. Gửi sang lương sản phẩm của HRM; kéo danh sách công nhân từ HRM hoặc nhập Excel.
/// </summary>
public static class ShopfloorOutputEndpoints
{
    /// <summary>Mã công đoạn lương của dòng: đã gửi thì giữ, chưa thì lấy theo quy trình hiện hành.</summary>
    private const string PayCode = "coalesce(w.pay_code, (select ro.pay_code from routing_operations ro where ro.id = order_op_routing(r.operation_id)))";

    internal const string LineSelect = $"""
        select w.id, w.work_date::timestamp as work_date, w.shift_code, {PayCode} as pay_code, w.qty, w.defect_qty, w.hours, w.status, w.edited, w.sent_at, w.send_error, w.sent_hash,
               k.id as worker_id, k.code as worker_code, k.name as worker_name, k.team, o.code as order_code, i.code as item_code, i.name as item_name, i.unit,
               p.seq, p.name as operation_name, c.code as work_center_code, r.id as report_id, r.good_qty as report_good, r.scrap_qty as report_scrap, r.rework_qty as report_rework,
               exists(select 1 from shopfloor_output_closes x where x.company_id = o.company_id and x.month = date_trunc('month', w.work_date)::date) as closed,
               w.confirmed_at, coalesce(uc.full_name, kc.name || ' (tổ trưởng' || coalesce(', trạm ' || sc.code, '') || ')') as confirmed_name
        from production_report_workers w join shopfloor_workers k on k.id = w.worker_id join production_operation_reports r on r.id = w.report_id
        join production_order_operations p on p.id = r.operation_id join production_orders o on o.id = r.order_id join production_order_lines l on l.id = p.line_id
        join items i on i.id = l.item_id left join work_centers c on c.id = p.work_center_id
        left join users uc on uc.id = w.confirmed_by left join shopfloor_workers kc on kc.id = w.confirmed_worker_id left join shopfloor_stations sc on sc.id = w.confirmed_station_id
        """;

    private static (DateTime From, DateTime To) Month(DateTime m) { var f = new DateTime(m.Year, m.Month, 1); return (f, f.AddMonths(1).AddDays(-1)); }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/shopfloor").RequireAuthorization().CompanyScope();

        // ---------------- kết nối HRM
        g.MapGet("/hrm", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var r = await conn.QuerySingleOrDefaultAsync("select base_url, key_hint, sync_team, send_when, last_sync_at, last_sync_note, updated_at from hrm_connections where company_id = @c", new { c = ctx.CompanyId() });
            return Results.Ok(new { configured = r is not null, connection = r });
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("/hrm", async (HttpContext ctx, Db db, HrmClient hrm, HrmConnectionInput i) =>
        {
            var companyId = ctx.CompanyId();
            var url = HrmClient.CheckUrl(i.BaseUrl);
            var send = i.SendWhen ?? "closed";
            if (send is not ("closed" or "confirmed")) throw new ErpException("Gửi khi: closed (đã chốt tháng) hoặc confirmed (đã xác nhận).");
            var key = string.IsNullOrWhiteSpace(i.ApiKey) ? null : i.ApiKey.Trim();
            if (key is { Length: < 16 or > 500 }) throw new ErpException("Khoá API HRM không hợp lệ.");
            await using var conn = await db.OpenAsync();
            var exists = await conn.ExecuteScalarAsync<bool>("select exists(select 1 from hrm_connections where company_id = @companyId)", new { companyId });
            if (!exists && key is null) throw new ErpException("Nhập khoá API do HRM cấp (phạm vi hr.read và production.write).");
            await conn.ExecuteAsync("""
                insert into hrm_connections(company_id, base_url, api_key_enc, key_hint, sync_team, send_when, updated_by) values (@companyId, @url, @enc, @hint, @SyncTeam, @send, @u)
                on conflict (company_id) do update set base_url = excluded.base_url, api_key_enc = coalesce(@enc, hrm_connections.api_key_enc), key_hint = coalesce(@hint, hrm_connections.key_hint),
                    sync_team = excluded.sync_team, send_when = excluded.send_when, updated_by = excluded.updated_by, updated_at = now()
                """, new { companyId, url, enc = key is null ? null : hrm.Protect(key), hint = key is null ? null : key[..Math.Min(6, key.Length)] + "…", i.SyncTeam, send, u = ctx.UserId() });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", "hrm_connections", companyId, $"Kết nối HRM {url}{(key is null ? "" : ", đổi khoá")}");
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        g.MapDelete("/hrm", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("delete from hrm_connections where company_id = @c", new { c = ctx.CompanyId() });
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "delete", "hrm_connections", ctx.CompanyId(), "Bỏ kết nối HRM");
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // Kéo công nhân từ HRM: thêm người mới (chưa có PIN), cập nhật họ tên, tổ (nếu chọn), người đã nghỉ thì thôi làm. Không xoá: số đã báo vẫn cần cho lương, kế toán.
        g.MapPost("/hrm/sync-workers", async (HttpContext ctx, Db db, HrmClient hrm) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await EnsureOnAsync(conn, companyId);
            var c = await hrm.ConnAsync(conn, companyId);
            var emps = await hrm.EmployeesAsync(c, ctx.RequestAborted);
            int added = 0, updated = 0, left = 0;
            await using var tx = await conn.BeginTransactionAsync();
            foreach (var e in emps.GroupBy(x => x.Code, StringComparer.OrdinalIgnoreCase).Select(x => x.First()))
            {
                var code = e.Code.Length > 50 ? e.Code[..50] : e.Code;
                var name = e.Name.Length > 150 ? e.Name[..150] : e.Name;
                var team = c.SyncTeam && e.Department is { Length: > 0 } d ? (d.Length > 100 ? d[..100] : d) : null;
                var gone = e.DateOut is DateTime o && o.Date <= DateTime.Today;
                var cur = await conn.QuerySingleOrDefaultAsync<(int Id, string Name, string? Team, bool Active)?>("select id, name, team, is_active from shopfloor_workers where company_id = @companyId and lower(code) = lower(@code)", new { companyId, code }, tx);
                if (cur is null)
                {
                    if (gone) continue;
                    await conn.ExecuteAsync("insert into shopfloor_workers(company_id, code, name, team, is_active, hrm_synced_at) values (@companyId, @code, @name, @team, true, now())", new { companyId, code, name, team }, tx);
                    added++;
                    continue;
                }
                var v = cur.Value;
                var newTeam = team ?? v.Team;
                if (v.Name != name || v.Team != newTeam || (gone && v.Active)) { updated++; if (gone && v.Active) left++; }
                await conn.ExecuteAsync("update shopfloor_workers set name = @name, team = @newTeam, is_active = case when @gone then false else is_active end, hrm_synced_at = now() where id = @Id",
                    new { name, newTeam, gone, v.Id }, tx);
                if (gone) await conn.ExecuteAsync("update shopfloor_logins set logout_at = now() where worker_id = @Id and logout_at is null", new { v.Id }, tx);
            }
            var note = $"{emps.Count} nhân viên HRM: thêm {added}, cập nhật {updated} (thôi làm {left}).{(emps.Count >= 1000 ? " HRM trả tối đa 1.000 người một lần: có thể còn thiếu, nhập Excel phần còn lại." : "")}";
            await conn.ExecuteAsync("update hrm_connections set last_sync_at = now(), last_sync_note = @note where company_id = @companyId", new { companyId, note }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "sync", "shopfloor_workers", null, note);
            await tx.CommitAsync();
            return Results.Ok(new { total = emps.Count, added, updated, left, truncated = emps.Count >= 1000, message = note });
        }).RequirePerm(Perm.CatEdit);

        // Nhập công nhân từ Excel: Mã nhân viên, Họ tên, Tổ, PIN (tuỳ chọn). Mã đã có thì cập nhật.
        g.MapPost("/workers/import", async (HttpContext ctx, Db db, IFormFile file) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await EnsureOnAsync(conn, companyId);
            using var stream = file.OpenReadStream();
            var rows = Excel.ReadTable(stream, new Dictionary<string, string[]>
            {
                ["code"] = ["Mã nhân viên", "Mã NV", "Mã"], ["name"] = ["Họ tên", "Họ và tên", "Tên"], ["team"] = ["Tổ", "Tổ / bộ phận", "Bộ phận"], ["pin"] = ["PIN", "Mã PIN"], ["badge"] = ["Mã thẻ", "Số thẻ"], ["leader"] = ["Tổ trưởng"],
            });
            var result = new List<object>();
            int created = 0, updated = 0, errors = 0, n = 1;
            await using var tx = await conn.BeginTransactionAsync();
            foreach (var r in rows)
            {
                n++;
                var code = r.GetValueOrDefault("code")?.Trim() ?? "";
                var name = r.GetValueOrDefault("name")?.Trim() ?? "";
                var team = r.GetValueOrDefault("team")?.Trim();
                var pin = r.GetValueOrDefault("pin")?.Trim();
                var badge = r.GetValueOrDefault("badge")?.Trim() is { Length: > 0 } bd ? bd : null;
                // Cột Tổ trưởng (296): trống = giữ như cũ; x / có / 1 = tổ trưởng; không / 0 = không.
                var lead = r.GetValueOrDefault("leader")?.Trim().ToLowerInvariant() switch { null or "" => (bool?)null, "x" or "có" or "co" or "1" or "true" => true, _ => false };
                string? err = code.Length == 0 ? "Thiếu mã nhân viên." : code.Length > 50 ? "Mã tối đa 50 ký tự." : name.Length == 0 ? "Thiếu họ tên." : name.Length > 150 ? "Họ tên tối đa 150 ký tự."
                    : pin is { Length: > 0 } && (pin.Length is < 4 or > 6 || !pin.All(char.IsDigit)) ? "PIN gồm 4 đến 6 chữ số." : badge is { Length: > 64 } ? "Mã thẻ tối đa 64 ký tự."
                    : lead == true && string.IsNullOrEmpty(team) && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_workers where company_id = @companyId and lower(code) = lower(@code) and team is not null)", new { companyId, code }, tx) ? "Tổ trưởng phải có tổ."
                    : badge is not null && await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_workers where company_id = @companyId and badge_no = @badge and lower(code) <> lower(@code))", new { companyId, badge, code }, tx) ? $"Mã thẻ {badge} đã gán cho công nhân khác." : null;
                if (err is not null) { errors++; result.Add(new { row = n, key = code, action = "error", message = err }); continue; }
                var hash = string.IsNullOrEmpty(pin) ? null : PasswordHasher.Hash(pin);
                var id = await conn.ExecuteScalarAsync<int?>("select id from shopfloor_workers where company_id = @companyId and lower(code) = lower(@code)", new { companyId, code }, tx);
                if (id is null)
                {
                    await conn.ExecuteAsync("insert into shopfloor_workers(company_id, code, name, team, pin_hash, badge_no, is_leader) values (@companyId, @code, @name, @team, @hash, @badge, coalesce(@lead, false))",
                        new { companyId, code, name, team = string.IsNullOrEmpty(team) ? null : team, hash, badge, lead }, tx);
                    created++; result.Add(new { row = n, key = code, action = "created", message = (string?)null });
                }
                else
                {
                    await conn.ExecuteAsync("update shopfloor_workers set name = @name, team = coalesce(@team, team), pin_hash = coalesce(@hash, pin_hash), badge_no = coalesce(@badge, badge_no), is_leader = coalesce(@lead, is_leader) where id = @id",
                        new { name, team = string.IsNullOrEmpty(team) ? null : team, hash, badge, lead, id }, tx);
                    updated++; result.Add(new { row = n, key = code, action = "updated", message = (string?)null });
                }
            }
            if (errors == 0)
            {
                await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "import", "shopfloor_workers", null, $"Nhập Excel: thêm {created}, cập nhật {updated}");
                await tx.CommitAsync();
            }
            return Results.Ok(new { applied = errors == 0, total = rows.Count, created = errors == 0 ? created : 0, updated = errors == 0 ? updated : 0, errors, rows = result });
        }).RequirePerm(Perm.CatEdit).DisableAntiforgery().RecordImport("shopfloor-workers", ImportShape.Catalog);

        // ---------------- sản lượng công nhân
        g.MapGet("/output", async (HttpContext ctx, Db db, DateTime from, DateTime to, string? team, string? status) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync(LineSelect + """
                 where o.company_id = @c and w.work_date between @from::date and @to::date and (@team::text is null or k.team = @team)
                   and (@status::text is null or w.status = @status) order by w.work_date, k.code, o.code, p.seq limit 20000
                """, new { c = ctx.CompanyId(), from = from.Date, to = to.Date, team = string.IsNullOrWhiteSpace(team) ? null : team, status = string.IsNullOrWhiteSpace(status) ? null : status })).ToList();
            foreach (var row in rows)
            {
                var d = (IDictionary<string, object?>)row;
                var hash = d["pay_code"] is string pc ? HrmClient.LineHash(Line(row, pc)) : null;
                d["hrm"] = d["sent_at"] is null ? "unsent" : (string?)d["sent_hash"] == hash ? "sent" : "changed";
                d.Remove("sent_hash");
            }
            var voids = await conn.QueryAsync("""
                select id, work_date, worker_code, pay_code, voided_at, sent_at, send_error from production_worker_output_voids where company_id = @c and work_date between @from::date and @to::date order by work_date
                """, new { c = ctx.CompanyId(), from = from.Date, to = to.Date });
            var closes = await conn.QueryAsync<DateTime>("select month::timestamp from shopfloor_output_closes where company_id = @c order by month desc limit 24", new { c = ctx.CompanyId() });
            var teams = await conn.QueryAsync<string>("select distinct team from shopfloor_workers where company_id = @c and team is not null order by team", new { c = ctx.CompanyId() });
            return Results.Ok(new { rows, voids, closed_months = closes, teams });
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/output/{id:long}/history", async (HttpContext ctx, Db db, long id) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select h.kind, h.old_qty, h.new_qty, h.old_defect, h.new_defect, h.old_hours, h.new_hours, h.reason, h.at,
                       coalesce(u.full_name, hk.name || ' (tổ trưởng' || coalesce(', trạm ' || hs.code, '') || ')') as user_name
                from production_worker_output_history h join production_report_workers w on w.id = h.line_id join production_operation_reports r on r.id = w.report_id
                join production_orders o on o.id = r.order_id left join users u on u.id = h.user_id left join shopfloor_workers hk on hk.id = h.worker_id
                left join shopfloor_stations hs on hs.id = h.station_id where h.line_id = @id and o.company_id = @c order by h.at, h.id
                """, new { id, c = ctx.CompanyId() }));
        }).RequirePerm(Perm.VoucherView);

        // Sửa số của một người (tổ trưởng), kèm lý do. Tháng đã chốt: chỉ người có quyền ghi sổ lập điều chỉnh; số đã gửi HRM sẽ gửi lại.
        g.MapPut("/output/{id:long}", async (HttpContext ctx, Db db, long id, OutputEditInput i) =>
        {
            var companyId = ctx.CompanyId();
            var reason = EditReason(i);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var cur = await conn.QuerySingleOrDefaultAsync<(long Id, decimal Qty, decimal Defect, decimal Hours, string Status, bool Closed)?>("""
                select w.id, w.qty, w.defect_qty, w.hours, w.status, exists(select 1 from shopfloor_output_closes x where x.company_id = o.company_id and x.month = date_trunc('month', w.work_date)::date)
                from production_report_workers w join production_operation_reports r on r.id = w.report_id join production_orders o on o.id = r.order_id
                where w.id = @id and o.company_id = @companyId for update of w
                """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy dòng sản lượng.", 404);
            var v = cur;
            if (v.Closed && !ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Tháng đã chốt: chỉ kế toán (quyền ghi sổ) lập điều chỉnh.", 403);
            if (v.Qty == i.Qty && v.Defect == i.DefectQty && v.Hours == i.Hours) return Results.Ok();
            // Tháng còn mở: sửa xong phải xác nhận lại. Tháng đã chốt: điều chỉnh giữ trạng thái đã xác nhận.
            await conn.ExecuteAsync("update production_report_workers set qty = @Qty, defect_qty = @DefectQty, hours = @Hours, edited = true, status = case when @closed then status else 'draft' end, confirmed_by = case when @closed then confirmed_by end, confirmed_at = case when @closed then confirmed_at end, confirmed_worker_id = case when @closed then confirmed_worker_id end, confirmed_station_id = case when @closed then confirmed_station_id end where id = @id",
                new { i.Qty, i.DefectQty, i.Hours, closed = v.Closed, id }, tx);
            await conn.ExecuteAsync("""
                insert into production_worker_output_history(line_id, kind, old_qty, new_qty, old_defect, new_defect, old_hours, new_hours, reason, user_id) values (@id, @kind, @oq, @Qty, @od, @DefectQty, @oh, @Hours, @reason, @u)
                """, new { id, kind = v.Closed ? "adjust" : "edit", oq = v.Qty, i.Qty, od = v.Defect, i.DefectQty, oh = v.Hours, i.Hours, reason, u = ctx.UserId() }, tx);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPost("/output/confirm", async (HttpContext ctx, Db db, OutputConfirmInput i) =>
        {
            var companyId = ctx.CompanyId();
            var ids = (i.Ids ?? []).Distinct().ToArray();
            if (ids.Length == 0) throw new ErpException("Chọn dòng sản lượng.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var lines = (await conn.QueryAsync<(long Id, bool Closed)>("""
                select w.id, exists(select 1 from shopfloor_output_closes x where x.company_id = o.company_id and x.month = date_trunc('month', w.work_date)::date)
                from production_report_workers w join production_operation_reports r on r.id = w.report_id join production_orders o on o.id = r.order_id
                where w.id = any(@ids) and o.company_id = @companyId and w.status = @from for update of w
                """, new { ids, companyId, from = i.Undo ? "confirmed" : "draft" }, tx)).ToList();
            if (i.Undo && lines.Any(l => l.Closed)) throw new ErpException("Tháng đã chốt: không bỏ xác nhận được.");
            var take = lines.Select(l => l.Id).ToArray();
            await conn.ExecuteAsync("update production_report_workers set status = @st, confirmed_by = @by, confirmed_at = case when @undo then null else now() end, confirmed_worker_id = null, confirmed_station_id = null where id = any(@take)",
                new { st = i.Undo ? "draft" : "confirmed", by = i.Undo ? (int?)null : ctx.UserId(), undo = i.Undo, take }, tx);
            await conn.ExecuteAsync("insert into production_worker_output_history(line_id, kind, user_id) select unnest(@take), @kind, @u", new { take, kind = i.Undo ? "unconfirm" : "confirm", u = ctx.UserId() }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { count = take.Length });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPost("/output/close", async (HttpContext ctx, Db db, OutputMonthInput i) =>
        {
            var companyId = ctx.CompanyId();
            var (f, t) = Month(i.Month);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('sf-output:' || @companyId))", new { companyId }, tx);
            if (t >= ShopfloorStore.VnNow().Date) throw new ErpException($"Tháng {f:MM/yyyy} chưa hết: trạm còn báo số trong tháng. Chốt từ ngày đầu tháng sau.");
            var draft = await conn.QuerySingleAsync<(int N, string? Teams)>("""
                select count(*)::int, string_agg(distinct coalesce(k.team, '(chưa có tổ)'), ', ') from production_report_workers w join shopfloor_workers k on k.id = w.worker_id
                join production_operation_reports r on r.id = w.report_id join production_orders o on o.id = r.order_id
                where o.company_id = @companyId and w.work_date between @f::date and @t::date and w.status = 'draft'
                """, new { companyId, f, t }, tx);
            if (draft.N > 0) throw new ErpException($"Còn {draft.N} dòng sản lượng chưa xác nhận (tổ {draft.Teams}). Tổ trưởng xác nhận hết rồi mới chốt.");
            var running = await conn.ExecuteScalarAsync<int>("select count(*)::int from shopfloor_runs where company_id = @companyId and status <> 'done' and started_at < @end", new { companyId, end = ShopfloorStore.Utc(t.AddDays(1)) }, tx);
            if (running > 0) throw new ErpException($"Còn {running} lượt làm bắt đầu trong tháng chưa kết thúc ở trạm.");
            if (await conn.ExecuteAsync("insert into shopfloor_output_closes(company_id, month, closed_by) values (@companyId, @f, @u) on conflict do nothing", new { companyId, f, u = ctx.UserId() }, tx) == 0)
                throw new ErpException("Tháng này đã chốt.", 409);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "close", "shopfloor_output_closes", null, $"Chốt sản lượng công nhân {f:MM/yyyy}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        g.MapPost("/output/reopen", async (HttpContext ctx, Db db, OutputMonthInput i) =>
        {
            var (f, _) = Month(i.Month);
            await using var conn = await db.OpenAsync();
            if (await conn.ExecuteAsync("delete from shopfloor_output_closes where company_id = @c and month = @f", new { c = ctx.CompanyId(), f }) == 0) throw new ErpException("Tháng này chưa chốt.", 404);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "reopen", "shopfloor_output_closes", null, $"Mở lại sản lượng công nhân {f:MM/yyyy}");
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // Gửi HRM: dòng đã xác nhận (hoặc tháng đã chốt, theo cấu hình) chưa gửi hoặc đã đổi sau lần gửi; dòng đã gửi mà báo cáo bị xoá gửi số 0.
        g.MapPost("/output/send", async (HttpContext ctx, Db db, HrmClient hrm, OutputMonthInput i) =>
        {
            var companyId = ctx.CompanyId();
            var (f, t) = Month(i.Month);
            await using var conn = await db.OpenAsync();
            var c = await hrm.ConnAsync(conn, companyId);
            var closed = await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_output_closes where company_id = @companyId and month = @f)", new { companyId, f });
            if (c.SendWhen == "closed" && !closed) throw new ErpException($"Đơn vị chọn gửi HRM khi đã chốt tháng: chốt sản lượng tháng {f:MM/yyyy} trước.");
            var rows = (await conn.QueryAsync(LineSelect + " where o.company_id = @companyId and w.work_date between @f::date and @t::date and w.status = 'confirmed' order by w.id",
                new { companyId, f, t })).ToList();
            var noCode = rows.Where(r => r.pay_code is null).Select(r => (long)r.id).ToArray();
            var send = rows.Where(r => r.pay_code is string pc && (r.sent_at is null || (string?)r.sent_hash != HrmClient.LineHash(Line(r, pc)))).ToList();
            var voids = (await conn.QueryAsync<(long Id, DateTime Date, string Worker, string? Pay, long Line)>(
                "select id, work_date::timestamp, worker_code, pay_code, line_id from production_worker_output_voids where company_id = @companyId and work_date between @f::date and @t::date and sent_at is null and pay_code is not null",
                new { companyId, f, t })).ToList();
            var lines = send.Select(r => (HrmOutputLine)Line(r, (string)r.pay_code)).Concat(voids.Select(v => new HrmOutputLine(v.Date.ToString("yyyy-MM-dd"), v.Worker, v.Pay!, 0, 0, $"ERP-SL-{v.Line}", "Báo cáo công đoạn đã xoá"))).ToList();
            if (!i.DryRun && noCode.Length > 0)
                await conn.ExecuteAsync("update production_report_workers set send_error = 'Công đoạn chưa có mã công đoạn lương (khai ở quy trình công nghệ).' where id = any(@noCode)", new { noCode });
            if (lines.Count == 0) return Results.Ok(new { sent = 0, added = 0, updated = 0, unchanged = 0, errors = Array.Empty<string>(), no_pay_code = noCode.Length, dry_run = i.DryRun });
            if (lines.Count > 5000) throw new ErpException("Quá 5.000 dòng một lần: gửi theo từng tổ hoặc liên hệ quản trị.");
            var res = await hrm.SendOutputsAsync(c, lines, i.DryRun, ctx.RequestAborted);
            if (!i.DryRun)
            {
                var errs = HrmClient.RowErrors(res.Errors);
                await using var tx = await conn.BeginTransactionAsync();
                for (var n = 0; n < send.Count; n++)
                {
                    var err = errs.GetValueOrDefault(n + 1);
                    await conn.ExecuteAsync(err is null
                        ? "update production_report_workers set pay_code = @pay, sent_at = now(), sent_hash = @hash, send_error = null where id = @id"
                        : "update production_report_workers set send_error = @err where id = @id",
                        new { id = (long)send[n].id, pay = (string)send[n].pay_code, hash = HrmClient.LineHash(lines[n]), err }, tx);
                }
                for (var n = 0; n < voids.Count; n++)
                {
                    var err = errs.GetValueOrDefault(send.Count + n + 1);
                    await conn.ExecuteAsync("update production_worker_output_voids set sent_at = case when @err is null then now() end, send_error = @err where id = @id", new { id = voids[n].Id, err }, tx);
                }
                await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "send-hrm", "production_report_workers", null,
                    $"Gửi HRM sản lượng {f:MM/yyyy}: {lines.Count} dòng — {res.Message}");
                await tx.CommitAsync();
            }
            return Results.Ok(new { sent = lines.Count, res.Added, res.Updated, res.Unchanged, errors = res.Errors, no_pay_code = noCode.Length, dry_run = i.DryRun });
        }).RequirePerm(Perm.VoucherPost);
    }

    /// <summary>Kiểm số sửa (văn phòng và tổ trưởng tại trạm); trả lý do đã cắt khoảng trắng.</summary>
    internal static string EditReason(OutputEditInput i)
    {
        var reason = (i.Reason ?? "").Trim();
        if (reason.Length < 3) throw new ErpException("Ghi lý do sửa.");
        if (reason.Length > 300) throw new ErpException("Lý do tối đa 300 ký tự.");
        if (new[] { i.Qty, i.DefectQty, i.Hours }.Any(v => v < 0 || decimal.Round(v, 3) != v)) throw new ErpException("Số làm, số lỗi, giờ không âm, tối đa 3 số lẻ.");
        if (i.DefectQty > i.Qty) throw new ErpException("Số lỗi không lớn hơn số làm.");
        return reason;
    }

    private static HrmOutputLine Line(dynamic r, string payCode) =>
        new(((DateTime)r.work_date).ToString("yyyy-MM-dd"), (string)r.worker_code, payCode, (decimal)r.qty, (decimal)r.defect_qty, $"ERP-SL-{(long)r.id}",
            $"{r.order_code} CĐ {r.seq} {r.item_code}{(r.shift_code is string s ? $" ca {s}" : "")}");

    private static async Task EnsureOnAsync(NpgsqlConnection conn, int companyId)
    {
        if (!await ShopfloorStore.OnAsync(conn, null, companyId)) throw new ErpException("Đơn vị chưa bật điều hành xưởng. Quản trị bật ở Hệ thống › Phân hệ sử dụng.");
    }
}
