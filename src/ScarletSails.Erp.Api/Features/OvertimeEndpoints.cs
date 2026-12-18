using System.Data;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="WorkCenterIds">Các trung tâm làm thêm (mỗi trung tâm × mỗi ngày một dòng).</param>
/// <param name="To">Đến ngày (trống = chỉ ngày <paramref name="From"/>); tối đa 62 ngày.</param>
/// <param name="Weekdays">7 ký tự 0/1 từ thứ 2 đến chủ nhật: chỉ các thứ này trong khoảng ngày (trống = mọi ngày).</param>
/// <param name="Start">Giờ bắt đầu dạng 17:00; <paramref name="End"/> nhỏ hơn hoặc bằng là qua nửa đêm.</param>
/// <param name="Units">Số máy chạy trong khung làm thêm (298); trống = mọi máy của trung tâm.</param>
public sealed record OvertimeInput(int[]? WorkCenterIds, DateTime From, DateTime? To, string? Start, string? End, int BreakMinutes = 0, string? Note = null, string? Weekdays = null, int? Units = null);
public sealed record OvertimeEditInput(DateTime Day, string? Start, string? End, int BreakMinutes = 0, string? Note = null, int? Units = null);

/// <summary>
/// Làm thêm giờ ngoài ca (292): lên kế hoạch khung làm thêm cho trung tâm (giờ ngoài các ca đã khai, cả ngày nghỉ). Năng lực ngày, xếp giờ, ca, OEE, trạm dùng
/// ngay; lịch ngày (xếp lịch theo giờ máy còn trống) dùng ở lần xếp lịch sau. Mỗi lần thêm / sửa / xoá xếp lại giờ, ca. Cảnh báo giới hạn làm thêm theo luật lao động.
/// </summary>
public static class OvertimeEndpoints
{
    private const int MaxDays = 62;

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/production-ops/overtime").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db, DateTime? from, DateTime? to, int? workCenterId) =>
        {
            var companyId = ctx.CompanyId();
            var f = (from ?? DateTime.Today.AddDays(-DateTime.Today.Day + 1)).Date;
            var t = (to ?? f.AddMonths(1).AddDays(-1)).Date;
            if (t < f || (t - f).TotalDays > 366) throw new ErpException("Khoảng ngày không hợp lệ (tối đa 366 ngày).");
            await using var conn = await db.OpenAsync();
            var rows = await ShiftCalendar.OvertimeAsync(conn, null, companyId, workCenterId is int w ? [w] : null, f, t);
            var centers = (await conn.QueryAsync<(int Id, string Code, string Name, int Units)>("select id, code, name, units from work_centers where company_id = @companyId", new { companyId }))
                .ToDictionary(x => x.Id);
            var users = (await conn.QueryAsync<(int Id, string? By, DateTime At)>("""
                select o.id, u.full_name, o.created_at from work_center_overtime o left join users u on u.id = o.created_by where o.id = any(@ids)
                """, new { ids = rows.Select(r => r.Id).ToArray() })).ToDictionary(x => x.Id);
            var (limit, warnings) = await WarningsAsync(conn, null, companyId, rows.Select(r => r.Center).Distinct().ToArray(), f, t);
            return Results.Ok(new
            {
                from = f, to = t, year_limit = limit, warnings,
                rows = rows.Select(r => new
                {
                    id = r.Id, work_center_id = r.Center, work_center_code = centers.GetValueOrDefault(r.Center).Code, work_center_name = centers.GetValueOrDefault(r.Center).Name,
                    day = r.Day, start = Overtime.Fmt(r.Start), end = Overtime.Fmt(r.End), break_minutes = r.BreakMinutes, hours = r.Hours, overnight = r.End <= r.Start, note = r.Note,
                    // Số máy làm thêm (298): trống = mọi máy; giờ máy = giờ làm thêm × số máy.
                    units = r.Units, center_units = centers.GetValueOrDefault(r.Center).Units,
                    machine_hours = r.Hours * Math.Min(r.Units ?? centers.GetValueOrDefault(r.Center).Units, Math.Max(1, centers.GetValueOrDefault(r.Center).Units)),
                    created_by = users.GetValueOrDefault(r.Id).By, created_at = users.GetValueOrDefault(r.Id).At,
                }),
                // Tổng giờ làm thêm theo trung tâm: trong khoảng xem, trong năm của ngày cuối.
                totals = rows.GroupBy(r => r.Center).Select(gr => new { work_center_id = gr.Key, code = centers.GetValueOrDefault(gr.Key).Code, hours = gr.Sum(r => r.Hours) }).OrderBy(x => x.code),
            });
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, OvertimeInput i) =>
        {
            var companyId = ctx.CompanyId();
            var (start, end) = Times(i.Start, i.End);
            var note = Note(i.Note);
            var to = (i.To ?? i.From).Date;
            var from = i.From.Date;
            if (to < from) throw new ErpException("Đến ngày phải sau từ ngày.");
            if ((to - from).TotalDays >= MaxDays) throw new ErpException($"Mỗi lần thêm tối đa {MaxDays} ngày.");
            var wd = string.IsNullOrWhiteSpace(i.Weekdays) ? "1111111" : i.Weekdays.Trim();
            if (!System.Text.RegularExpressions.Regex.IsMatch(wd, "^[01]{7}$")) throw new ErpException("Thứ trong tuần dạng 7 ký tự 0/1 từ thứ 2 đến chủ nhật.");
            var days = Enumerable.Range(0, (to - from).Days + 1).Select(k => from.AddDays(k)).Where(d => wd[((int)d.DayOfWeek + 6) % 7] == '1').ToList();
            if (days.Count == 0) throw new ErpException("Không có ngày nào trong khoảng đã chọn.");
            var centers = (i.WorkCenterIds ?? []).Distinct().ToArray();
            if (centers.Length == 0) throw new ErpException("Chọn trung tâm làm thêm.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await LockAsync(conn, tx, companyId);
            var codes = await CentersAsync(conn, tx, companyId, centers);
            var rows = centers.SelectMany(c => days.Select(d => new OvertimeRow(0, c, d, start, end, i.BreakMinutes, note, i.Units))).ToList();
            await ValidateAsync(conn, tx, companyId, rows, codes, null);
            foreach (var r in rows)
                await conn.ExecuteAsync("""
                    insert into work_center_overtime(company_id, work_center_id, day, start_time, end_time, break_minutes, note, units, created_by)
                    values (@companyId, @Center, @Day::date, @Start, @End, @BreakMinutes, @Note, @Units, @u)
                    """, new { companyId, r.Center, r.Day, r.Start, r.End, r.BreakMinutes, r.Note, r.Units, u = ctx.UserId() }, tx);
            await ShiftPlanStore.RebuildAsync(conn, tx, companyId);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "work_center_overtime", null,
                $"Làm thêm giờ {Overtime.Fmt(start)}–{Overtime.Fmt(end)} ({rows[0].Hours:0.##} giờ{(i.Units is int u0 ? $", {u0} máy" : "")}) {string.Join(", ", centers.Select(c => codes[c]))}: {days.Count} ngày {from:dd'/'MM'/'yyyy}"
                + (days.Count > 1 ? $"–{days[^1]:dd'/'MM'/'yyyy}" : ""));
            var (_, warnings) = await WarningsAsync(conn, tx, companyId, centers, from, to);
            await tx.CommitAsync();
            return Results.Ok(new { created = rows.Count, warnings });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, OvertimeEditInput i) =>
        {
            var companyId = ctx.CompanyId();
            var (start, end) = Times(i.Start, i.End);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await LockAsync(conn, tx, companyId);
            var center = await conn.ExecuteScalarAsync<int?>("select work_center_id from work_center_overtime where id = @id and company_id = @companyId", new { id, companyId }, tx)
                ?? throw new ErpException("Không tìm thấy lần làm thêm.", 404);
            var codes = await CentersAsync(conn, tx, companyId, [center], editing: true);
            var row = new OvertimeRow(id, center, i.Day.Date, start, end, i.BreakMinutes, Note(i.Note), i.Units);
            await ValidateAsync(conn, tx, companyId, [row], codes, id);
            await conn.ExecuteAsync("""
                update work_center_overtime set day = @Day::date, start_time = @Start, end_time = @End, break_minutes = @BreakMinutes, note = @Note, units = @Units where id = @Id
                """, row, tx);
            await ShiftPlanStore.RebuildAsync(conn, tx, companyId);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "work_center_overtime", id,
                $"Làm thêm giờ {codes[center]} ngày {row.Day:dd'/'MM'/'yyyy} {Overtime.Fmt(start)}–{Overtime.Fmt(end)}{(row.Units is int u1 ? $", {u1} máy" : "")}");
            var (_, warnings) = await WarningsAsync(conn, tx, companyId, [center], row.Day, row.Day);
            await tx.CommitAsync();
            return Results.Ok(new { warnings });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await LockAsync(conn, tx, companyId);
            var r = await conn.QuerySingleOrDefaultAsync<(string Code, DateTime Day)>("""
                delete from work_center_overtime o using work_centers w where o.id = @id and o.company_id = @companyId and w.id = o.work_center_id
                returning w.code, o.day::timestamp
                """, new { id, companyId }, tx);
            if (r.Code is null) throw new ErpException("Không tìm thấy lần làm thêm.", 404);
            await ShiftPlanStore.RebuildAsync(conn, tx, companyId);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "work_center_overtime", id, $"Bỏ làm thêm giờ {r.Code} ngày {r.Day:dd'/'MM'/'yyyy}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);
    }

    /// <summary>Cùng khoá với lưu lịch (269) để xếp lại giờ, ca không chạy chồng.</summary>
    private static Task LockAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId)
        => conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('schedule:' || @companyId))", new { companyId }, tx);

    private static (TimeSpan Start, TimeSpan End) Times(string? start, string? end)
    {
        if (!TimeSpan.TryParse(start, out var a) || !TimeSpan.TryParse(end, out var b) || a < TimeSpan.Zero || b < TimeSpan.Zero || a >= TimeSpan.FromDays(1) || b >= TimeSpan.FromDays(1))
            throw new ErpException("Giờ bắt đầu, kết thúc làm thêm dạng 17:00.");
        if (a == b) throw new ErpException("Giờ bắt đầu và kết thúc làm thêm phải khác nhau.");
        return (new TimeSpan(a.Hours, a.Minutes, 0), new TimeSpan(b.Hours, b.Minutes, 0));
    }

    private static string? Note(string? n) => string.IsNullOrWhiteSpace(n) ? null : n.Trim().Length > 300 ? throw new ErpException("Ghi chú tối đa 300 ký tự.") : n.Trim();

    private static async Task<Dictionary<int, string>> CentersAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int[] ids, bool editing = false)
    {
        var codes = (await conn.QueryAsync<(int Id, string Code)>("select id, code from work_centers where company_id = @companyId and id = any(@ids) and (is_active or @editing)",
            new { companyId, ids, editing }, tx)).ToDictionary(x => x.Id, x => x.Code);
        if (codes.Count != ids.Length) throw new ErpException("Trung tâm công việc không hợp lệ (phải là trung tâm đang dùng của đơn vị).");
        return codes;
    }

    /// <summary>
    /// Không trùng ca của trung tâm (ngày làm việc theo lịch trung tâm, kể cả ca qua nửa đêm của ngày trước) hay khung làm thêm khác (đã có, hoặc cùng lần thêm).
    /// </summary>
    private static async Task ValidateAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, List<OvertimeRow> rows, Dictionary<int, string> codes, int? self)
    {
        foreach (var r in rows)
            if (r.BreakMinutes < 0 || r.BreakMinutes >= r.Window.Minutes) throw new ErpException("Thời gian nghỉ phải nhỏ hơn thời gian làm thêm.");
        var from = rows.Min(r => r.Day).AddDays(-1);
        var to = rows.Max(r => r.Day).AddDays(1);
        var cals = await RoutingStore.CalendarsAsync(conn, tx, companyId, codes.Keys);
        // Số máy làm thêm (298): từ 1 đến số máy của trung tâm.
        foreach (var r in rows.Where(r => r.Units is not null).DistinctBy(r => r.Center))
            if (r.Units < 1 || r.Units > cals[r.Center].Spec.Units)
                throw new ErpException($"{codes[r.Center]}: số máy làm thêm từ 1 đến {cals[r.Center].Spec.Units} (số máy của trung tâm); để trống là mọi máy.");
        var existing = (await ShiftCalendar.OvertimeAsync(conn, tx, companyId, [.. codes.Keys], from, to)).Where(x => x.Id != self).ToList();
        foreach (var g in rows.GroupBy(r => r.Center))
        {
            var sc = await ShiftCalendar.LoadAsync(conn, tx, companyId, g.Key, from, from);  // chỉ cần ca; khung làm thêm lấy theo existing
            var busy = sc.Windows(g.Key, from, to, d => cals[g.Key].PlannedCapacity(d) > 0).Where(w => w.Code != Overtime.Code).Select(w => ($"ca {w.Code}", w.Shift.Window))
                .Concat(existing.Where(x => x.Center == g.Key).Select(x => ("lần làm thêm khác", x.Window))).ToList();
            foreach (var r in g.OrderBy(r => r.Day))
            {
                try { Overtime.Validate(r, busy); }
                catch (ErpException e) { throw new ErpException($"{codes[g.Key]}: {e.Message}"); }
                busy.Add(("lần làm thêm khác", r.Window));
            }
        }
    }

    /// <summary>Cảnh báo giới hạn làm thêm (ngày, tháng, năm) của các trung tâm cho khoảng ngày; trả cả giới hạn năm đang dùng.</summary>
    internal static async Task<(int Limit, List<string> Warnings)> WarningsAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int[] centers, DateTime from, DateTime to)
    {
        var limit = await conn.ExecuteScalarAsync<int?>("select overtime_year_limit from company_settings where company_id = @companyId", new { companyId }, tx) ?? 200;
        if (centers.Length == 0) return (limit, []);
        var rows = (await ShiftCalendar.OvertimeAsync(conn, tx, companyId, centers, new DateTime(from.Year, 1, 1), new DateTime(to.Year, 12, 31))).ToLookup(r => r.Center);
        var cals = await RoutingStore.CalendarsAsync(conn, tx, companyId, centers);
        var sc = await ShiftCalendar.LoadAsync(conn, tx, companyId, null, from, from);
        var w = new List<string>();
        foreach (var c in centers.Where(cals.ContainsKey).OrderBy(c => cals[c].Spec.Code, StringComparer.Ordinal))
        {
            var cal = cals[c];
            // Giờ làm việc bình thường một ngày của người lao động: ca dài nhất của trung tâm (trừ nghỉ); chưa khai ca thì giờ một ca của trung tâm.
            var normal = sc.HasShifts(c)
                ? sc.Shifts(c).Max(s => (decimal)((s.End > s.Start ? s.End - s.Start : s.End + TimeSpan.FromDays(1) - s.Start).TotalMinutes - s.Break) / 60m)
                : cal.Spec.HoursPerShift;
            w.AddRange(Overtime.Warnings(cal.Spec.Code, [.. rows[c]], normal, d => cal.PlannedCapacity(d) > 0, limit, from, to));
        }
        return (limit, w);
    }
}
