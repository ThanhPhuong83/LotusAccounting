using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record StationLeaderInput(string? Code, string? Pin);
public sealed record StationLeaderConfirmInput(string? Code, string? Pin, List<long>? Ids, bool Undo = false);
public sealed record StationLeaderEditInput(string? Code, string? Pin, long Id, decimal Qty, decimal DefectQty, decimal Hours, string? Reason);

/// <summary>
/// Tổ trưởng duyệt sản lượng tại trạm (296): tổ trưởng (công nhân có is_leader, có tổ) nhập mã hoặc quét thẻ và PIN ở trạm — luôn hỏi PIN, kể cả khi đơn vị
/// cho công nhân vào trạm chỉ bằng thẻ, vì đây là xác nhận số tính lương. Mỗi yêu cầu gửi kèm mã, PIN (không giữ phiên); sai PIN 5 lần khoá 5 phút như đăng nhập.
/// Phạm vi: dòng sản lượng của người cùng tổ, 7 ngày gần nhất (giờ Việt Nam), tháng chưa chốt; dòng của chính tổ trưởng chỉ xem — tổ trưởng khác hoặc văn phòng xác nhận.
/// Không đi qua hàng đợi mất mạng: duyệt cần máy chủ trả lời ngay.
/// </summary>
public static partial class StationEndpoints
{
    public const int LeaderDays = 7;

    private sealed record Leader(int Id, string Name, string Team);

    private static async Task<Leader> LeaderAsync(NpgsqlConnection conn, Station s, string? code, string? pin)
    {
        if (s.Kind != "station") throw new ErpException("Màn hình tổng xưởng không dùng để duyệt sản lượng.");
        var c = (code ?? "").Trim();
        if (c.Length == 0 || string.IsNullOrEmpty(pin)) throw new ErpException("Nhập mã tổ trưởng (hoặc quét thẻ) và PIN.");
        await using var tx = await conn.BeginTransactionAsync();
        var w = await conn.QuerySingleOrDefaultAsync<(int Id, string Name, string? Team, string? Pin, DateTime? Locked, bool Active, bool IsLeader)>("""
            select id, name, team, pin_hash, locked_until, is_active, is_leader from shopfloor_workers
            where company_id = @CompanyId and (code = @c or badge_no = @c) order by (code = @c) desc limit 1 for update
            """, new { s.CompanyId, c }, tx);
        if (w.Id == 0 || !w.Active || w.Pin is null) throw new ErpException("Mã tổ trưởng hoặc PIN không đúng.", 401);
        if (w.Locked > DateTime.UtcNow) throw new ErpException("Nhập sai PIN nhiều lần. Đợi 5 phút.", 429);
        if (!PasswordHasher.Verify(pin, w.Pin))
        {
            await conn.ExecuteAsync("update shopfloor_workers set failed_count = failed_count + 1, locked_until = case when failed_count + 1 >= 5 then now() + interval '5 minutes' end where id = @Id", new { w.Id }, tx);
            await tx.CommitAsync();
            throw new ErpException("Mã tổ trưởng hoặc PIN không đúng.", 401);
        }
        await conn.ExecuteAsync("update shopfloor_workers set failed_count = 0, locked_until = null where id = @Id", new { w.Id }, tx);
        await tx.CommitAsync();
        if (!w.IsLeader) throw new ErpException($"{w.Name} chưa được giao làm tổ trưởng (Điều hành xưởng, thẻ Công nhân).", 403);
        if (string.IsNullOrWhiteSpace(w.Team)) throw new ErpException($"{w.Name} chưa có tổ: ghi tổ ở Điều hành xưởng, thẻ Công nhân.", 403);
        return new Leader(w.Id, w.Name, w.Team);
    }

    /// <summary>Điều kiện phạm vi của tổ trưởng: cùng tổ, trong số ngày gần nhất, tháng chưa chốt.</summary>
    private const string LeaderScope = """
        o.company_id = @CompanyId and k.team = @Team and w.work_date between @f::date and @t::date
        and not exists(select 1 from shopfloor_output_closes x where x.company_id = o.company_id and x.month = date_trunc('month', w.work_date)::date)
        """;

    private static (DateTime F, DateTime T) LeaderWindow() { var t = ShopfloorStore.VnNow().Date; return (t.AddDays(-(LeaderDays - 1)), t); }

    private static void MapLeader(RouteGroupBuilder g)
    {
        // Mở sổ duyệt: kiểm tổ trưởng, trả dòng sản lượng của tổ (chưa xác nhận trước).
        g.MapPost("/leader/lines", async (HttpContext ctx, Db db, StationLeaderInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await AuthAsync(ctx, conn);
            var l = await LeaderAsync(conn, s, i.Code, i.Pin);
            var (f, t) = LeaderWindow();
            var rows = (await conn.QueryAsync(ShopfloorOutputEndpoints.LineSelect + $" where {LeaderScope} order by w.status, w.work_date desc, k.code, o.code, p.seq limit 1000",
                new { s.CompanyId, l.Team, f, t })).ToList();
            foreach (var row in rows)
            {
                var d = (IDictionary<string, object?>)row;
                d["self"] = (int)d["worker_id"]! == l.Id;
                d.Remove("sent_hash");
            }
            return Results.Ok(new { leader = new { id = l.Id, name = l.Name, team = l.Team }, from = f, to = t, days = LeaderDays, rows });
        });

        g.MapPost("/leader/confirm", async (HttpContext ctx, Db db, StationLeaderConfirmInput i) =>
        {
            var ids = (i.Ids ?? []).Distinct().ToArray();
            if (ids.Length == 0) throw new ErpException("Chọn dòng sản lượng.");
            if (ids.Length > 1000) throw new ErpException("Tối đa 1.000 dòng một lần.");
            await using var conn = await db.OpenAsync();
            var s = await AuthAsync(ctx, conn);
            var l = await LeaderAsync(conn, s, i.Code, i.Pin);
            var (f, t) = LeaderWindow();
            await using var tx = await conn.BeginTransactionAsync();
            var take = (await conn.QueryAsync<long>($"""
                select w.id from production_report_workers w join shopfloor_workers k on k.id = w.worker_id join production_operation_reports r on r.id = w.report_id
                join production_orders o on o.id = r.order_id where w.id = any(@ids) and w.status = @from and w.worker_id <> @Id and {LeaderScope} for update of w
                """, new { ids, from = i.Undo ? "confirmed" : "draft", l.Id, s.CompanyId, l.Team, f, t }, tx)).ToArray();
            await conn.ExecuteAsync("""
                update production_report_workers set status = @st, confirmed_by = null, confirmed_at = case when @undo then null else now() end,
                    confirmed_worker_id = case when @undo then null else @Id end, confirmed_station_id = case when @undo then null else @sid end where id = any(@take)
                """, new { st = i.Undo ? "draft" : "confirmed", undo = i.Undo, l.Id, sid = s.Id, take }, tx);
            await conn.ExecuteAsync("insert into production_worker_output_history(line_id, kind, worker_id, station_id) select unnest(@take), @kind, @Id, @sid",
                new { take, kind = i.Undo ? "unconfirm" : "confirm", l.Id, sid = s.Id }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { count = take.Length, skipped = ids.Length - take.Length });
        });

        // Sửa số của một người, có lý do: dòng trở về chưa xác nhận (xác nhận lại sau khi sửa), như sửa ở văn phòng khi tháng còn mở.
        g.MapPost("/leader/edit", async (HttpContext ctx, Db db, StationLeaderEditInput i) =>
        {
            var input = new OutputEditInput(i.Qty, i.DefectQty, i.Hours, i.Reason);
            var reason = ShopfloorOutputEndpoints.EditReason(input);
            await using var conn = await db.OpenAsync();
            var s = await AuthAsync(ctx, conn);
            var l = await LeaderAsync(conn, s, i.Code, i.Pin);
            var (f, t) = LeaderWindow();
            await using var tx = await conn.BeginTransactionAsync();
            var cur = await conn.QuerySingleOrDefaultAsync<(long Id, decimal Qty, decimal Defect, decimal Hours, int WorkerId)?>($"""
                select w.id, w.qty, w.defect_qty, w.hours, w.worker_id from production_report_workers w join shopfloor_workers k on k.id = w.worker_id
                join production_operation_reports r on r.id = w.report_id join production_orders o on o.id = r.order_id where w.id = @Id and {LeaderScope} for update of w
                """, new { i.Id, s.CompanyId, l.Team, f, t }, tx) ?? throw new ErpException($"Không có dòng này trong sản lượng {LeaderDays} ngày gần nhất của tổ {l.Team} (tháng chưa chốt).", 404);
            var v = cur;
            if (v.WorkerId == l.Id) throw new ErpException("Không tự sửa số của mình: nhờ tổ trưởng khác hoặc văn phòng.", 403);
            if (v.Qty == i.Qty && v.Defect == i.DefectQty && v.Hours == i.Hours) return Results.Ok(new { changed = false });
            await conn.ExecuteAsync("""
                update production_report_workers set qty = @Qty, defect_qty = @DefectQty, hours = @Hours, edited = true, status = 'draft', confirmed_by = null, confirmed_at = null,
                    confirmed_worker_id = null, confirmed_station_id = null where id = @Id
                """, new { i.Qty, i.DefectQty, i.Hours, i.Id }, tx);
            await conn.ExecuteAsync("""
                insert into production_worker_output_history(line_id, kind, old_qty, new_qty, old_defect, new_defect, old_hours, new_hours, reason, worker_id, station_id)
                values (@Id, 'edit', @oq, @Qty, @od, @DefectQty, @oh, @Hours, @reason, @lid, @sid)
                """, new { i.Id, oq = v.Qty, i.Qty, od = v.Defect, i.DefectQty, oh = v.Hours, i.Hours, reason, lid = l.Id, sid = s.Id }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { changed = true });
        });
    }
}
