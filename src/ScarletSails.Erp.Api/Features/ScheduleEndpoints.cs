using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record ScheduleSwitch(int OperationId, int WorkCenterId);
/// <param name="Early">true: xếp sớm nhất có thể; false: xếp sát ngày phải xong, không đủ giờ mới xếp sớm nhất.</param>
/// <param name="Keep">Lệnh giữ nguyên lịch hiện tại (vẫn chiếm giờ máy).</param>
/// <param name="Switches">Công đoạn chuyển sang trung tâm làm thay.</param>
/// <param name="Token">Dấu của bản xem trước; khi lưu phải khớp để không lưu một lịch khác bản người dùng đã xem.</param>
/// <param name="PlantId">Chỉ xếp lệnh của nhà máy này (270).</param>
public sealed record ScheduleInput(bool Early = false, int[]? Keep = null, List<ScheduleSwitch>? Switches = null, string? Token = null, int? PlantId = null);
public sealed record OpMoveInput(DateTime Date, int? WorkCenterId = null);
/// <param name="Start">Giờ bắt đầu ghim (giờ Việt Nam).</param>
/// <param name="WorkCenterId">Thả sang trung tâm khác: phải là trung tâm làm thay đã khai.</param>
/// <param name="Mode">Cách thả (299): insert — chèn (mặc định), gap — chỉ giờ trống, overlap — cho chồng.</param>
/// <param name="Chain">Ghim cả các công đoạn sau của chuỗi (300): mỗi công đoạn sau ghim nối tiếp lúc công đoạn trước xong, cùng cách thả.</param>
public sealed record OpPinInput(DateTime Start, int? WorkCenterId = null, string? Mode = null, bool Chain = false);

/// <summary>
/// Xếp lịch công đoạn theo giờ máy còn trống (269): xem trước rồi lưu, bảng lịch trung tâm × ngày, dời công đoạn sang ngày / trung tâm khác, đánh dấu vật tư chưa về.
/// </summary>
public static class ScheduleEndpoints
{
    internal sealed record OpRow(int Id, int OrderId, int LineId, string Code, int Priority, DateTime OrderDate, DateTime? Due, int ItemId, string ItemCode, string ItemName, string Unit, decimal Quantity,
        int Seq, string Name, int CenterId, decimal Setup, decimal Run, decimal Crew, int Machines, int Move, DateTime? Start, DateTime? End, bool Manual, bool Late, decimal Good, decimal Scrap, bool Reported,
        int? SetupGroup = null, decimal? ShiftSetup = null)
    {
        /// <summary>Giờ chuẩn bị tính vào giờ còn lại: theo bảng giờ, ca lần xếp gần nhất (ma trận chuẩn bị, 303), chưa có thì của quy trình.</summary>
        public decimal SetupUsed => ShiftSetup ?? Setup;
        public decimal Hours => Routing.Remaining(SetupUsed, Run, Quantity, Good, Scrap, Reported, false);
    }

    internal sealed record AltRow(int OperationId, int CenterId, decimal Setup, decimal Run, decimal Crew, int Machines);

    /// <summary>Vật tư của lệnh chưa có đủ vào ngày bắt đầu. Arrive null: chưa biết ngày về.</summary>
    internal sealed record MaterialGap(int OrderId, int ItemId, decimal Quantity, string Kind, int? Doc, string Source, DateTime? Arrive, bool Overdue);

    private sealed class Data
    {
        public required List<OpRow> Ops { get; init; }
        public required ILookup<int, AltRow> Alts { get; init; }
        public required Dictionary<int, WorkCalendar> Calendars { get; init; }
        public required Dictionary<int, Dictionary<DateTime, decimal>> Days { get; init; }
        public required Dictionary<int, (string Code, string Name, bool Active)> Centers { get; init; }
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/production-ops").RequireAuthorization().CompanyScope();

        g.MapPost("/schedule/preview", async (HttpContext ctx, Db db, ScheduleInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var b = await BuildAsync(conn, null, ctx.CompanyId(), i);
            return Results.Ok(await PresentAsync(conn, ctx.CompanyId(), b));
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/schedule/save", async (HttpContext ctx, Db db, ScheduleInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('schedule:' || @companyId))", new { companyId }, tx);
            await conn.ExecuteAsync("select 1 from production_orders where company_id = @companyId and status = 'open' order by id for update", new { companyId }, tx);
            var b = await BuildAsync(conn, tx, companyId, i);
            if (i.Token != b.Token) throw new ErpException("Lệnh, báo cáo hoặc lịch máy đã đổi từ lúc xem trước. Xem trước lại rồi lưu.", 409);
            var orders = new HashSet<int>();
            foreach (var (op, center) in b.Switched) await SwitchAsync(conn, tx, op, b.Data.Alts[op.Id].First(a => a.CenterId == center));
            foreach (var r in b.Results)
                foreach (var p in r.Ops)
                {
                    var late = r.LateDays > 0;
                    if (p.Fixed)
                    {
                        await conn.ExecuteAsync("update production_order_operations set late = @late where id = @id and late <> @late", new { late, id = p.OpId }, tx);
                        continue;
                    }
                    orders.Add(r.Chain.OrderId);
                    await WriteAsync(conn, tx, p.OpId, Begin(b.Data.Ops.First(o => o.Id == p.OpId), p), p.End, p.Days, late, false);
                }
            foreach (var id in orders)
                await Audit.WriteAsync(conn, tx, companyId, userId, "schedule", "production_orders", id, $"{b.Data.Ops.First(o => o.OrderId == id).Code}: xếp lịch theo giờ máy còn trống");
            // Xếp giờ, ca theo lịch ngày vừa lưu (289).
            await ShiftPlanStore.RebuildAsync(conn, tx, companyId);
            await tx.CommitAsync();
            return Results.Ok(new { orders = orders.Count, operations = b.Results.Sum(r => r.Ops.Count(o => !o.Fixed)) });
        }).RequirePerm(Perm.VoucherEdit);

        // Bảng lịch: giờ có / giờ đã xếp từng trung tâm từng ngày và các công đoạn trong ô.
        g.MapGet("/board", async (HttpContext ctx, Db db, DateTime? from, int? days, int? plantId) =>
        {
            var companyId = ctx.CompanyId();
            var today = DateTime.Today;
            var n = days ?? 14;
            if (n is < 1 or > 62) throw new ErpException("Bảng lịch xem từ 1 đến 62 ngày.");
            var f = from is DateTime x && x.Date > today ? x.Date : today;
            var t = f.AddDays(n - 1);
            await using var conn = await db.OpenAsync();
            var d = await LoadAsync(conn, null, companyId, plantId);
            var cells = d.Ops.Where(o => o.Start is not null).ToDictionary(o => o.Id, o => Routing.Allocate(Load(d, o), d.Days.GetValueOrDefault(o.Id), today, t, out _)
                .Where(kv => kv.Key >= f).ToDictionary(kv => kv.Key, kv => kv.Value));
            var byCenter = d.Ops.ToLookup(o => o.CenterId);
            return Results.Ok(new
            {
                from = f, to = t, today,
                centers = d.Centers.Where(c => c.Value.Active || byCenter[c.Key].Any()).OrderBy(c => c.Value.Code, StringComparer.Ordinal).Select(c => new
                {
                    id = c.Key, code = c.Value.Code, name = c.Value.Name,
                    days = Enumerable.Range(0, n).Select(k =>
                    {
                        var day = f.AddDays(k);
                        var load = byCenter[c.Key].Sum(o => cells.GetValueOrDefault(o.Id)?.GetValueOrDefault(day) ?? 0);
                        var cap = d.Calendars[c.Key].Capacity(day);
                        return new { date = day, capacity = decimal.Round(cap, 2), load = decimal.Round(load, 2), over = load > cap + 0.005m,
                            overtime = decimal.Round(d.Calendars[c.Key].OvertimeCapacity(day), 2) };
                    }),
                }),
                operations = d.Ops.Where(o => o.Start is null || cells[o.Id].Count > 0).Select(o => new
                {
                    id = o.Id, order_id = o.OrderId, order_code = o.Code, priority = o.Priority, due_date = o.Due, item_code = o.ItemCode, item_name = o.ItemName, seq = o.Seq, name = o.Name,
                    work_center_id = o.CenterId, start_date = o.Start, end_date = o.End, hours = o.Hours, manual = o.Manual,
                    setup_hours = o.Reported ? (decimal?)null : o.ShiftSetup, routing_setup_hours = o.Setup, late = o.Late, running = o.Reported,
                    overdue = o.End is DateTime e && e < today, planned = d.Days.ContainsKey(o.Id),
                    days = (cells.GetValueOrDefault(o.Id) ?? []).OrderBy(kv => kv.Key).Select(kv => new { date = kv.Key, hours = decimal.Round(kv.Value, 2) }),
                    alternatives = d.Alts[o.Id].Select(a => new { work_center_id = a.CenterId, code = d.Centers[a.CenterId].Code, name = d.Centers[a.CenterId].Name,
                        hours = Routing.Load(a.Setup, a.Run, o.Quantity) }),
                }),
            });
        }).RequirePerm(Perm.VoucherView);

        // Lệnh bắt đầu khi vật tư chưa về (theo lịch đang lưu).
        g.MapGet("/board/materials", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var d = await LoadAsync(conn, null, companyId);
            var gaps = await GapsAsync(conn, null, companyId, d.Ops.Where(o => o.Start is not null).GroupBy(o => o.OrderId).ToDictionary(x => x.Key, x => x.Min(o => o.Start!.Value)),
                d.Ops.Where(o => o.End is not null).GroupBy(o => o.LineId).ToDictionary(x => x.Key, x => x.Max(o => o.End!.Value)));
            return Results.Ok(await GapViewAsync(conn, companyId, gaps));
        }).RequirePerm(Perm.VoucherView);

        // Dời công đoạn: bắt đầu ngày đã chọn, có thể đổi sang trung tâm làm thay. Người dùng quyết định nên không chặn khi quá tải hoặc chồng công đoạn, chỉ báo.
        g.MapPut("/{opId:int}/move", async (HttpContext ctx, Db db, int opId, OpMoveInput i) =>
        {
            var companyId = ctx.CompanyId();
            var date = i.Date.Date;
            if (date < DateTime.Today) throw new ErpException("Không xếp công đoạn vào ngày đã qua.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var orderId = await conn.ExecuteScalarAsync<int?>("""
                select o.id from production_order_operations p join production_orders o on o.id = p.order_id where p.id = @opId and o.company_id = @companyId for update of o
                """, new { opId, companyId }, tx) ?? throw new ErpException("Không tìm thấy công đoạn.", 404);
            var d = await LoadAsync(conn, tx, companyId);
            var op = d.Ops.FirstOrDefault(o => o.Id == opId) ?? throw new ErpException("Công đoạn đã xong, đã kết thúc hoặc lệnh không còn đang thực hiện.");
            var moved = await SwitchToAsync(conn, tx, d, op, i.WorkCenterId);
            var cal = d.Calendars[moved.CenterId];
            if (cal.Rate(date, moved.Machines) <= 0) throw new ErpException($"Trung tâm {cal.Spec.Code} không làm việc ngày {date:dd'/'MM'/'yyyy}.");
            var placed = new FiniteSchedule(date, d.Calendars).Run([new(0, orderId, 1, date, null, [new(opId, moved.CenterId, moved.Hours, moved.Machines, 0)])], true)[0].Ops.Single();
            var start = op.Reported && op.Start < placed.Start ? op.Start!.Value : placed.Start;
            var chain = d.Ops.Where(o => o.LineId == op.LineId).OrderBy(o => o.Seq).ToList();
            var end = chain.Where(o => o.Id != opId).Select(o => o.End ?? DateTime.MinValue).Append(placed.End).Max();
            var late = op.Due is DateTime due && end > due.Date;
            await WriteAsync(conn, tx, opId, start, placed.End, placed.Days, late, true);
            await conn.ExecuteAsync("update production_order_operations set late = @late where id = any(@ids)", new { late, ids = chain.Select(o => o.Id).ToArray() }, tx);

            var notes = new List<string>();
            var k = chain.FindIndex(o => o.Id == opId);
            if (k > 0 && chain[k - 1].End is DateTime pe && pe > placed.Start) notes.Add($"Công đoạn {chain[k - 1].Seq} {chain[k - 1].Name} đến {pe:dd'/'MM} mới xong.");
            if (k < chain.Count - 1 && chain[k + 1].Start is DateTime ns && ns < placed.End)
                notes.Add($"Công đoạn {chain[k + 1].Seq} {chain[k + 1].Name} đang xếp bắt đầu {ns:dd'/'MM}, trước khi công đoạn này xong ({placed.End:dd'/'MM}).");
            if (late) notes.Add($"Lệnh {op.Code} phải xong {op.Due:dd'/'MM}, lịch xong {end:dd'/'MM}.");
            var others = d.Ops.Where(o => o.Id != opId && o.CenterId == moved.CenterId && o.Start is not null)
                .Select(o => Routing.Allocate(Load(d, o), d.Days.GetValueOrDefault(o.Id), DateTime.Today, placed.End, out _)).ToList();
            var over = placed.Days.Keys.Where(day => others.Sum(x => x.GetValueOrDefault(day)) + placed.Days[day] > cal.Capacity(day) + 0.005m).Order().ToList();
            if (over.Count > 0) notes.Add($"Trung tâm {cal.Spec.Code} quá tải ngày {string.Join(", ", over.Select(x => x.ToString("dd'/'MM")))}.");
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "op-dates", "production_orders", orderId,
                $"{op.Code} công đoạn {op.Seq}: {start:dd'/'MM'/'yyyy} – {placed.End:dd'/'MM'/'yyyy}{(moved.CenterId != op.CenterId ? $", chuyển từ {d.Centers[op.CenterId].Code} sang {cal.Spec.Code}" : "")}");
            await ShiftPlanStore.RebuildAsync(conn, tx, companyId);
            await tx.CommitAsync();
            return Results.Ok(new { start_date = start, end_date = placed.End, notes });
        }).RequirePerm(Perm.VoucherEdit);

        // Kéo thả trên bảng giờ, ca (293): ghim công đoạn vào giờ bắt đầu đã chọn (có thể sang trung tâm làm thay), xếp lại giờ, ca. Giờ đã có việc đang chạy / công đoạn
        // ghim khác thì lấy giờ trống kế tiếp; việc khác dời ra sau. Không chặn khi trước công đoạn trước hay trễ hạn, chỉ báo.
        // Cách thả (299): chèn như trên; chỉ giờ trống — tìm khoảng trống đầu tiên từ giờ thả đủ cho cả công đoạn theo giờ, ca đang xếp rồi ghim chèn vào đó (việc khác giữ nguyên);
        // cho chồng — đặt đúng giờ thả dù máy đã có việc, không giữ chỗ (việc khác không dời), báo chạy chồng.
        g.MapPut("/{opId:int}/pin", async (HttpContext ctx, Db db, int opId, OpPinInput i) =>
        {
            var companyId = ctx.CompanyId();
            var at = new DateTime(i.Start.Year, i.Start.Month, i.Start.Day, i.Start.Hour, i.Start.Minute, 0);
            var nowVn = ShopfloorStore.VnNow();
            if (at < nowVn.AddMinutes(-1)) throw new ErpException("Không xếp công đoạn vào giờ đã qua.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('schedule:' || @companyId))", new { companyId }, tx);
            var orderId = await conn.ExecuteScalarAsync<int?>("""
                select o.id from production_order_operations p join production_orders o on o.id = p.order_id where p.id = @opId and o.company_id = @companyId for update of o
                """, new { opId, companyId }, tx) ?? throw new ErpException("Không tìm thấy công đoạn.", 404);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from shopfloor_runs where operation_id = @opId and status <> 'done')", new { opId }, tx))
                throw new ErpException("Công đoạn đang chạy ở trạm — giờ theo thực tế, không kéo sang giờ khác được.");
            var d = await LoadAsync(conn, tx, companyId);
            var op = d.Ops.FirstOrDefault(o => o.Id == opId) ?? throw new ErpException("Công đoạn đã xong, đã kết thúc hoặc lệnh không còn đang thực hiện.");
            if (op.Hours <= 0) throw new ErpException("Công đoạn không còn giờ phải làm.");
            var mode = (i.Mode ?? "insert").Trim().ToLowerInvariant();
            if (mode is not ("insert" or "gap" or "overlap")) throw new ErpException("Cách thả phải là chèn (insert), chỉ giờ trống (gap) hoặc cho chồng (overlap).");
            var user = ctx.UserId();
            var r = await PinOneAsync(conn, tx, companyId, user, d, op, orderId, at, i.WorkCenterId, mode, nowVn, null);
            var notes = r.Notes;
            var chain = new List<object>();
            // Ghim cả chuỗi (300): công đoạn sau ghim lúc công đoạn trước xong; đang chạy ở trạm thì bỏ qua (giờ theo thực tế), trung tâm chưa gán ca thì dừng.
            if (i.Chain && r.End is DateTime prevEnd)
            {
                var running = (await conn.QueryAsync<int>("select distinct operation_id from shopfloor_runs where operation_id = any(@ids) and status <> 'done'",
                    new { ids = d.Ops.Where(o => o.LineId == op.LineId).Select(o => o.Id).ToArray() }, tx)).ToHashSet();
                var late = notes.Where(n => n.StartsWith("Lệnh ")).ToList();
                notes.RemoveAll(n => late.Contains(n) || n.Contains("ghim kèm cả công đoạn sau"));
                foreach (var next in d.Ops.Where(o => o.LineId == op.LineId && o.Seq > op.Seq && o.Hours > 0).OrderBy(o => o.Seq))
                {
                    if (running.Contains(next.Id)) { notes.Add($"Công đoạn {next.Seq} {next.Name} đang chạy ở trạm — không ghim, giờ theo thực tế."); continue; }
                    if (!(await ShiftCalendar.LoadAsync(conn, tx, companyId, next.CenterId, prevEnd.Date, prevEnd.Date)).HasShifts(next.CenterId))
                    {
                        notes.Add($"Công đoạn {next.Seq} {next.Name}: trung tâm {d.Centers.GetValueOrDefault(next.CenterId).Code} chưa gán ca — dừng ghim chuỗi từ đây.");
                        break;
                    }
                    var t0 = prevEnd < nowVn ? nowVn : prevEnd;
                    t0 = new DateTime(t0.Ticks / TimeSpan.TicksPerMinute * TimeSpan.TicksPerMinute + (t0.Ticks % TimeSpan.TicksPerMinute > 0 ? TimeSpan.TicksPerMinute : 0));
                    var rn = await PinOneAsync(conn, tx, companyId, user, d, next, orderId, t0, null, mode, nowVn, op.Seq);
                    chain.Add(new { operation_id = next.Id, seq = next.Seq, name = next.Name, start = rn.Start, end = rn.End });
                    late = rn.Notes.Where(n => n.StartsWith("Lệnh ")).ToList();
                    notes.AddRange(rn.Notes.Where(n => !n.StartsWith("Lệnh ") && !n.StartsWith("Công đoạn ")).Select(n => $"Công đoạn {next.Seq}: {n}"));
                    if (rn.End is not DateTime e) break;
                    prevEnd = e;
                }
                notes.AddRange(late);
            }
            await tx.CommitAsync();
            return Results.Ok(new { start = r.Start, end = r.End, notes, chain });
        }).RequirePerm(Perm.VoucherEdit);

        // Bỏ ghim: giờ, ca xếp tự động lại; ngày của lịch ngày vẫn giữ (dời tay). chain = true: bỏ cả ghim của các công đoạn sau trong chuỗi (300).
        g.MapDelete("/{opId:int}/pin", async (HttpContext ctx, Db db, int opId, bool? chain) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('schedule:' || @companyId))", new { companyId }, tx);
            var op = await conn.QuerySingleOrDefaultAsync<(int OrderId, string Code, int Seq, DateTime? Pin, int LineId)>("""
                select o.id, o.code, p.seq, p.shift_pin_at, p.line_id from production_order_operations p join production_orders o on o.id = p.order_id
                where p.id = @opId and o.company_id = @companyId for update of p
                """, new { opId, companyId }, tx);
            if (op.Code is null) throw new ErpException("Không tìm thấy công đoạn.", 404);
            var after = chain == true
                ? (await conn.QueryAsync<int>("select seq from production_order_operations where line_id = @LineId and seq > @Seq and shift_pin_at is not null order by seq", new { op.LineId, op.Seq }, tx)).ToList()
                : [];
            if (op.Pin is null && after.Count == 0) throw new ErpException(chain == true ? "Công đoạn và các công đoạn sau không ghim giờ." : "Công đoạn không ghim giờ.");
            await conn.ExecuteAsync("""
                update production_order_operations set shift_pin_at = null, shift_pin_set_at = null, shift_pin_overlap = false
                where shift_pin_at is not null and (id = @opId or (@chain and line_id = @LineId and seq > @Seq))
                """, new { opId, chain = chain == true, op.LineId, op.Seq }, tx);
            await ShiftPlanStore.RebuildAsync(conn, tx, companyId);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "op-pin", "production_orders", op.OrderId,
                $"{op.Code} công đoạn {op.Seq}: bỏ ghim giờ{(after.Count > 0 ? $" (cả công đoạn {string.Join(", ", after)})" : "")}");
            await tx.CommitAsync();
            return Results.Ok(new { cleared = (op.Pin is null ? 0 : 1) + after.Count });
        }).RequirePerm(Perm.VoucherEdit);
    }

    /// <summary>Ghim một công đoạn (293, 299): kiểm ca, đổi trung tâm làm thay, tìm khoảng trống (chỉ giờ trống), ghi ghim, xếp lại giờ, ca, lưu ý, nhật ký.
    /// <paramref name="after"/>: ghim theo chuỗi từ công đoạn này (300).</summary>
    private static async Task<(DateTime? Start, DateTime? End, List<string> Notes)> PinOneAsync(IDbConnection conn, IDbTransaction tx, int companyId, int userId, Data d, OpRow op, int orderId,
        DateTime at, int? workCenterId, string mode, DateTime nowVn, int? after)
    {
        var center = workCenterId ?? op.CenterId;
        if (!(await ShiftCalendar.LoadAsync(conn, tx, companyId, center, at.Date, at.Date)).HasShifts(center))
            throw new ErpException($"Trung tâm {d.Centers.GetValueOrDefault(center).Code ?? center.ToString()} chưa gán ca — không xếp giờ được. Gán ở Điều hành xưởng, thẻ Ca làm việc.");
        var moved = await SwitchToAsync(conn, tx, d, op, workCenterId);
        var want = at;
        if (mode == "gap")
        {
            // Đoạn giờ, ca đang xếp của việc khác ở trung tâm (kể cả việc đang chạy, công đoạn ghim) — công đoạn này bỏ ra vì đang được dời.
            var busy = (await conn.QueryAsync<(DateTime S, DateTime E, int L)>("""
                select s.start_at, s.end_at, s.lanes from production_operation_slots s join production_order_operations p on p.id = s.operation_id
                where p.work_center_id = @center and s.operation_id <> @Id and s.end_at > @from
                """, new { center = moved.CenterId, op.Id, from = ShopfloorStore.Utc(at) }, tx)).Select(b => (ShopfloorStore.Vn(b.S), ShopfloorStore.Vn(b.E), b.L)).ToList();
            var sc = await ShiftCalendar.LoadAsync(conn, tx, companyId, from: nowVn.Date);
            var cals = d.Calendars;
            var gap = ShiftPlan.FirstGap(new ShiftOp(op.Id, 0, moved.Seq, null, moved.CenterId, Math.Max(1, moved.Machines), new Dictionary<DateTime, decimal> { [at.Date] = moved.Hours }, PinAt: at),
                ShiftPlanStore.Windows(sc, cals), c => cals[c].Spec.Units, c => cals[c].Spec.Efficiency, nowVn, busy)
                ?? throw new ErpException("Không còn khoảng trống đủ cho cả công đoạn trong 60 ngày tới — thả bằng cách Chèn hoặc Cho chồng.");
            at = new DateTime(gap.Ticks / TimeSpan.TicksPerMinute * TimeSpan.TicksPerMinute + (gap.Ticks % TimeSpan.TicksPerMinute > 0 ? TimeSpan.TicksPerMinute : 0));
        }
        // Lịch ngày giữ khi xếp lịch lại (dời tay); xếp giờ, ca viết lại giờ từng ngày theo giờ đã ghim.
        await conn.ExecuteAsync("""
            update production_order_operations set shift_pin_at = @pin, shift_pin_set_at = clock_timestamp(), shift_pin_overlap = @overlap, manual_dates = true,
                   start_date = coalesce(start_date, @day::date), end_date = coalesce(end_date, @day::date)
            where id = @Id
            """, new { op.Id, pin = ShopfloorStore.Utc(at), day = at.Date, overlap = mode == "overlap" }, tx);
        await ShiftPlanStore.RebuildAsync(conn, tx, companyId);
        var cal = d.Calendars[moved.CenterId];
        var r = await PinResultAsync(conn, tx, op, want, mode, moved.CenterId, Math.Max(1, Math.Min(moved.Machines, cal.Spec.Units)), cal.Spec.Units, cal.Spec.Code);
        await Audit.WriteAsync(conn, tx, companyId, userId, "op-pin", "production_orders", orderId,
            $"{op.Code} công đoạn {op.Seq}: ghim giờ bắt đầu {want:HH:mm dd'/'MM'/'yyyy}{(mode == "gap" ? ", chỉ giờ trống" : mode == "overlap" ? ", cho chồng" : "")}{(after is int a ? $", theo chuỗi từ công đoạn {a}" : "")}{(r.Start is DateTime s && Math.Abs((s - want).TotalMinutes) >= 1 ? $" (bắt đầu {s:HH:mm dd'/'MM})" : "")}"
            + (moved.CenterId != op.CenterId ? $", chuyển từ {d.Centers[op.CenterId].Code} sang {d.Centers[moved.CenterId].Code}" : ""));
        return r;
    }

    private sealed record PinChainRow(int Id, int Seq, string Name, DateTime? S, DateTime? E, DateTime? EndDate, bool Spill, bool Closed);

    /// <summary>Sau khi ghim: giờ đã xếp, cập nhật trễ hạn của chuỗi, các lưu ý (giờ chọn bận / ngoài ca, trước công đoạn trước, trễ hạn, không đủ ca).</summary>
    private static async Task<(DateTime? Start, DateTime? End, List<string> Notes)> PinResultAsync(IDbConnection conn, IDbTransaction tx, OpRow op, DateTime at, string mode,
        int center, int lanes, int units, string centerCode)
    {
        var chain = (await conn.QueryAsync<PinChainRow>("""
            select id as "Id", seq as "Seq", name as "Name", planned_start_at as "S", planned_end_at as "E", end_date::timestamp as "EndDate", shift_spill as "Spill", closed as "Closed"
            from production_order_operations where line_id = @LineId order by seq
            """, new { op.LineId }, tx)).Select(x => x with { S = x.S is DateTime a ? ShopfloorStore.Vn(a) : null, E = x.E is DateTime b ? ShopfloorStore.Vn(b) : null }).ToList();
        var me = chain.First(x => x.Id == op.Id);
        var notes = new List<string>();
        if (me.S is DateTime s && Math.Abs((s - at).TotalMinutes) >= 1)
            notes.Add(mode == "gap" ? $"Chỉ giờ trống: lúc {at:HH:mm dd'/'MM} máy bận hoặc ngoài ca — xếp vào khoảng trống từ {s:HH:mm dd'/'MM}."
                : mode == "overlap" ? $"Lúc {at:HH:mm dd'/'MM} ngoài ca — bắt đầu {s:HH:mm dd'/'MM}."
                : $"Lúc {at:HH:mm dd'/'MM} máy đã có việc đang chạy / công đoạn ghim khác hoặc ngoài ca — bắt đầu {s:HH:mm dd'/'MM}.");
        if (mode == "overlap")
        {
            // Cho chồng: việc khác cùng trung tâm trùng giờ làm số máy cần vượt số máy của trung tâm.
            var mine = (await conn.QueryAsync<(DateTime S, DateTime E)>("select start_at, end_at from production_operation_slots where operation_id = @Id", new { op.Id }, tx)).ToList();
            var others = (await conn.QueryAsync<(DateTime S, DateTime E, int L, string Code, int Seq)>("""
                select s.start_at, s.end_at, s.lanes, o.code, p.seq from production_operation_slots s join production_order_operations p on p.id = s.operation_id join production_orders o on o.id = p.order_id
                where p.work_center_id = @center and s.operation_id <> @Id and s.end_at > @a and s.start_at < @b
                """, new { center, op.Id, a = mine.Count > 0 ? mine.Min(x => x.S) : DateTime.MaxValue, b = mine.Count > 0 ? mine.Max(x => x.E) : DateTime.MinValue }, tx)).ToList();
            if (ShiftPlan.Conflict(mine.Select(x => (x.S, x.E)), lanes, [.. others.Select(x => (x.S, x.E, x.L))], units) is not null)
            {
                var with = others.Where(x => mine.Any(m => x.S < m.E && m.S < x.E)).Select(x => $"{x.Code} CĐ {x.Seq}").Distinct().ToList();
                notes.Add($"Cho chồng: {centerCode} chạy chồng với {string.Join(", ", with.Take(5))}{(with.Count > 5 ? $" và {with.Count - 5} việc khác" : "")} — vượt {units} máy, việc khác không dời.");
            }
        }
        if (me.S is null) notes.Add("Không còn ca nào để xếp công đoạn này (60 ngày tới).");
        else if (me.Spill) notes.Add("Không đủ ca để xếp hết giờ của công đoạn trong 60 ngày tới.");
        var k = chain.IndexOf(me);
        var prev = chain.Take(k).LastOrDefault(x => !x.Closed);
        if (prev is not null && me.S is DateTime ms && prev.E is DateTime pe && pe > ms)
            notes.Add($"Công đoạn {prev.Seq} {prev.Name} xếp xong {pe:HH:mm dd'/'MM}, sau giờ bắt đầu công đoạn này.");
        // Công đoạn sau đã ghim / đang chạy trước khi công đoạn này xong (300).
        var next = chain.Skip(k + 1).FirstOrDefault(x => !x.Closed);
        if (next is not null && next.S is DateTime ns && me.E is DateTime myEnd && ns < myEnd)
            notes.Add($"Công đoạn {next.Seq} {next.Name} xếp bắt đầu {ns:HH:mm dd'/'MM}, trước khi công đoạn này xong — ghim kèm cả công đoạn sau để dời theo.");
        var end = chain.Where(x => !x.Closed && x.EndDate is not null).Select(x => x.EndDate!.Value).DefaultIfEmpty(DateTime.MinValue).Max();
        var late = op.Due is DateTime due && end > due.Date;
        await conn.ExecuteAsync("update production_order_operations set late = @late where line_id = @LineId", new { late, op.LineId }, tx);
        if (late) notes.Add($"Lệnh {op.Code} phải xong {op.Due:dd'/'MM}, lịch xong {end:dd'/'MM}.");
        return (me.S, me.E, notes);
    }

    /// <summary>Chuyển công đoạn sang trung tâm làm thay đã khai (null / trùng trung tâm hiện tại: giữ nguyên).</summary>
    private static async Task<OpRow> SwitchToAsync(IDbConnection conn, IDbTransaction tx, Data d, OpRow op, int? center)
    {
        if (center is not int wc || wc == op.CenterId) return op;
        if (op.Reported) throw new ErpException("Công đoạn đang làm nên không đổi trung tâm được, chỉ dời ngày, giờ.");
        var alt = d.Alts[op.Id].FirstOrDefault(a => a.CenterId == wc)
            ?? throw new ErpException($"Trung tâm {d.Centers.GetValueOrDefault(wc).Code ?? wc.ToString()} chưa khai làm thay cho công đoạn này. Khai ở Quy trình công nghệ (lệnh lập sau đó mới có) hoặc sửa công đoạn của lệnh.");
        await SwitchAsync(conn, tx, op, alt);
        return Apply(op, alt);
    }

    // ================================================================ nạp, ghi

    /// <summary>
    /// Lịch ngày đang lưu cho xếp giờ, ca (289): công đoạn chưa xong, giờ từng ngày (đã xếp theo giờ máy còn trống, hoặc rải theo năng lực từ ngày bắt đầu đến
    /// ngày kết thúc như bảng lịch), lịch năng lực, thứ tự xếp lệnh của đơn vị.
    /// </summary>
    internal static async Task<(List<OpRow> Ops, Dictionary<int, Dictionary<DateTime, decimal>> Cells, Dictionary<int, WorkCalendar> Calendars, string Order)> DayPlanAsync(
        IDbConnection conn, IDbTransaction? tx, int companyId, DateTime today)
    {
        var d = await LoadAsync(conn, tx, companyId);
        var ops = d.Ops.Where(o => o.Start is not null && o.End is not null).ToList();
        var to = ops.Count == 0 ? today : ops.Max(o => o.End!.Value) > today ? ops.Max(o => o.End!.Value) : today;
        var cells = ops.ToDictionary(o => o.Id, o => Routing.Allocate(Load(d, o), d.Days.GetValueOrDefault(o.Id), today, to, out _));
        var order = await conn.ExecuteScalarAsync<string?>("select schedule_order from company_settings where company_id = @companyId", new { companyId }, tx) ?? FiniteSchedule.Orders[0];
        return (ops, cells, d.Calendars, order);
    }

    private static async Task<Data> LoadAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int? plantId = null)
    {
        var ops = (await conn.QueryAsync<OpRow>("""
            select p.id as "Id", p.order_id as "OrderId", p.line_id as "LineId", o.code as "Code", o.priority::int as "Priority", o.order_date::timestamp as "OrderDate", o.due_date::timestamp as "Due",
                   l.item_id as "ItemId", i.code as "ItemCode", i.name as "ItemName", i.unit as "Unit", l.quantity as "Quantity", p.seq as "Seq", p.name as "Name", p.work_center_id as "CenterId",
                   p.setup_hours as "Setup", p.run_hours as "Run", p.crew as "Crew", p.machines as "Machines", p.move_days as "Move", p.start_date::timestamp as "Start", p.end_date::timestamp as "End",
                   p.manual_dates as "Manual", p.late as "Late", coalesce(r.good, 0) as "Good", coalesce(r.scrap, 0) as "Scrap", r.op is not null as "Reported",
                   p.setup_group_id as "SetupGroup", case when p.setup_group_id is not null then p.shift_setup_hours end as "ShiftSetup"
            from production_order_operations p join production_orders o on o.id = p.order_id join production_order_lines l on l.id = p.line_id join items i on i.id = l.item_id
            left join (select operation_id as op, sum(good_qty) as good, sum(scrap_qty) as scrap from production_operation_reports group by operation_id) r on r.op = p.id
            where o.company_id = @companyId and o.status = 'open' and not p.closed and (@plantId::int is null or o.plant_id = @plantId) order by o.code, l.line_no, p.seq
            """, new { companyId, plantId }, tx)).Where(o => o.Good + o.Scrap < o.Quantity).ToList();
        var ids = ops.Select(o => o.Id).ToArray();
        return new Data
        {
            Ops = ops,
            Alts = (await conn.QueryAsync<AltRow>("""
                select a.operation_id as "OperationId", a.work_center_id as "CenterId", a.setup_hours as "Setup", a.run_hours as "Run", a.crew as "Crew", a.machines as "Machines"
                from production_operation_alternatives a join work_centers w on w.id = a.work_center_id where a.operation_id = any(@ids) and w.is_active order by w.code
                """, new { ids }, tx)).ToLookup(a => a.OperationId),
            Calendars = await RoutingStore.CalendarsAsync(conn, tx, companyId),
            Days = await DaysAsync(conn, tx, ids),
            Centers = (await conn.QueryAsync<(int Id, string Code, string Name, bool Active)>("select id, code, name, is_active from work_centers where company_id = @companyId and (@plantId::int is null or plant_id = @plantId)", new { companyId, plantId }, tx))
                .ToDictionary(c => c.Id, c => (c.Code, c.Name, c.Active)),
        };
    }

    /// <summary>Giờ từng ngày của các công đoạn đã xếp.</summary>
    internal static async Task<Dictionary<int, Dictionary<DateTime, decimal>>> DaysAsync(IDbConnection conn, IDbTransaction? tx, int[] ids)
        => (await conn.QueryAsync<(int Id, DateTime Day, decimal Hours)>("select operation_id, day::timestamp, hours from production_operation_days where operation_id = any(@ids)", new { ids }, tx))
            .GroupBy(x => x.Id).ToDictionary(x => x.Key, x => x.ToDictionary(y => y.Day.Date, y => y.Hours));

    private static LoadOp Load(Data d, OpRow o) => new(o.Id, d.Calendars[o.CenterId], o.Machines, o.Start!.Value, o.End!.Value, o.Hours);

    /// <summary>Công đoạn đang làm xếp lại phần còn lại: ngày bắt đầu vẫn là ngày đã bắt đầu.</summary>
    private static DateTime Begin(OpRow o, FinitePlaced p) => !p.Fixed && o.Reported && o.Start < p.Start ? o.Start!.Value : p.Start;

    /// <summary>Sang trung tâm làm thay: giờ chuẩn bị theo quy trình của trung tâm đó (giờ của bảng giờ, ca tính cho trung tâm cũ).</summary>
    private static OpRow Apply(OpRow o, AltRow a) => o with { CenterId = a.CenterId, Setup = a.Setup, Run = a.Run, Crew = a.Crew, Machines = a.Machines, ShiftSetup = null };

    /// <summary>Đổi công đoạn sang trung tâm làm thay; trung tâm cũ thành trung tâm làm thay để đổi lại được.</summary>
    private static Task SwitchAsync(IDbConnection conn, IDbTransaction tx, OpRow op, AltRow alt)
        => conn.ExecuteAsync("""
            delete from production_operation_alternatives where operation_id = @Id and work_center_id = @toCenter;
            insert into production_operation_alternatives(operation_id, work_center_id, setup_hours, run_hours, crew, machines) values (@Id, @CenterId, @Setup, @Run, @Crew, @Machines);
            update production_order_operations set work_center_id = @toCenter, setup_hours = @toSetup, run_hours = @toRun, crew = @toCrew, machines = @toMachines,
                shift_setup_hours = null, shift_setup_from = null where id = @Id
            """, new { op.Id, op.CenterId, op.Setup, op.Run, op.Crew, op.Machines, toCenter = alt.CenterId, toSetup = alt.Setup, toRun = alt.Run, toCrew = alt.Crew, toMachines = alt.Machines }, tx);

    private static async Task WriteAsync(IDbConnection conn, IDbTransaction tx, int opId, DateTime start, DateTime end, IReadOnlyDictionary<DateTime, decimal> days, bool late, bool manual)
    {
        await conn.ExecuteAsync("""
            update production_order_operations set start_date = @start::date, end_date = @end::date, late = @late, manual_dates = @manual, shift_pin_at = null, shift_pin_set_at = null, shift_pin_overlap = false where id = @opId;
            delete from production_operation_days where operation_id = @opId
            """, new { opId, start, end, late, manual }, tx);
        if (days.Count > 0)
            await conn.ExecuteAsync("insert into production_operation_days(operation_id, day, hours) values (@opId, @day::date, @hours)",
                days.Where(d => d.Value > 0).Select(d => new { opId, day = d.Key, hours = d.Value }).ToList(), tx);
    }

    // ================================================================ xếp lịch

    private sealed record Built(Data Data, List<FiniteResult> Results, FiniteSchedule Plan, bool Early, string Order, List<(OpRow Op, int Center)> Switched, HashSet<int> Keep, string Token);

    private static async Task<Built> BuildAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, ScheduleInput i)
    {
        var today = DateTime.Today;
        var d = await LoadAsync(conn, tx, companyId, i.PlantId);
        var keep = (i.Keep ?? []).ToHashSet();
        var switched = new List<(OpRow, int)>();
        if ((i.Switches ?? []).GroupBy(s => s.OperationId).Any(x => x.Count() > 1)) throw new ErpException("Mỗi công đoạn chỉ chọn một trung tâm làm thay.");
        var to = (i.Switches ?? []).ToDictionary(s => s.OperationId, s => s.WorkCenterId);
        // Đang làm / đã dời tay thì giữ ngày; nhưng ngày kết thúc đã qua mà chưa xong thì phần còn lại phải xếp lại từ hôm nay.
        bool IsFixed(OpRow o) => o.Start is not null && (keep.Contains(o.OrderId) || (o.Reported || o.Manual) && o.End >= today);
        FiniteOp Make(OpRow o)
        {
            if (to.Remove(o.Id, out var wc) && wc != o.CenterId)
            {
                if (o.Reported || IsFixed(o)) throw new ErpException($"Lệnh {o.Code} công đoạn {o.Seq} đang làm, đã dời tay hoặc giữ nguyên nên không đổi trung tâm ở đây.");
                var alt = d.Alts[o.Id].FirstOrDefault(a => a.CenterId == wc) ?? throw new ErpException($"Lệnh {o.Code} công đoạn {o.Seq}: trung tâm đã chọn không khai làm thay.");
                switched.Add((o, wc));
                o = Apply(o, alt);
            }
            var op = new FiniteOp(o.Id, o.CenterId, o.Hours, o.Machines, o.Move);
            return IsFixed(o)
                ? op with { Fixed = true, Start = o.Start, End = o.End, Days = Routing.Allocate(Load(d, o), d.Days.GetValueOrDefault(o.Id), today, DateTime.MaxValue.Date.AddDays(-1), out _) }
                : op;
        }
        var order = await conn.ExecuteScalarAsync<string?>("select schedule_order from company_settings where company_id = @companyId", new { companyId }, tx) ?? FiniteSchedule.Orders[0];
        var made = d.Ops.GroupBy(o => o.LineId)
            .Select(x => new FiniteChain(x.Key, x.First().OrderId, x.First().Priority, x.First().OrderDate, x.First().Due, [.. x.OrderBy(o => o.Seq).Select(Make)])).ToList();
        if (to.Count > 0) throw new ErpException("Có công đoạn chọn làm thay không còn trong danh sách chưa xong. Xem trước lại.", 409);
        var plan = new FiniteSchedule(today, d.Calendars);
        var results = plan.Run(FiniteSchedule.Order(made, order), i.Early);
        var seal = JsonSerializer.Serialize(results.Select(r => r.Ops.Select(o =>
            $"{o.OpId}:{o.CenterId}:{o.Start:yyyyMMdd}:{o.End:yyyyMMdd}:{string.Join(',', o.Days.OrderBy(x => x.Key).Select(x => $"{x.Key:MMdd}={x.Value:0.###}"))}")));
        var token = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(today.ToString("yyyyMMdd") + seal)))[..24];
        return new(d, [.. results], plan, i.Early, order, switched, keep, token);
    }

    private static async Task<object> PresentAsync(NpgsqlConnection conn, int companyId, Built b)
    {
        var (d, today) = (b.Data, DateTime.Today);
        var rows = d.Ops.ToDictionary(o => o.Id);
        string Center(int id) => d.Centers[id].Code;

        // Trung tâm làm thay: chỉ thử cho lệnh trễ, công đoạn phải chờ giờ máy; nêu khi xong sớm hơn.
        var offers = new List<object>();
        foreach (var r in b.Results.Where(r => r.LateDays > 0))
            foreach (var p in r.Ops.Where(p => !p.Fixed && p.WaitDays > 0 && !rows[p.OpId].Reported && b.Switched.All(s => s.Op.Id != p.OpId)))
            {
                var o = rows[p.OpId];
                var best = d.Alts[p.OpId].Where(a => a.CenterId != p.CenterId)
                    .Select(a => (Alt: a, Result: b.Plan.Try(r, new FiniteOp(p.OpId, a.CenterId, Routing.Load(a.Setup, a.Run, o.Quantity), a.Machines, o.Move), b.Early)))
                    .Where(x => x.Result.End < r.End).OrderBy(x => x.Result.End).ThenBy(x => x.Alt.Run).ToList();
                if (best.Count > 0)
                    offers.Add(new { operation_id = p.OpId, order_code = o.Code, item_code = o.ItemCode, seq = o.Seq, name = o.Name, from_code = Center(p.CenterId), work_center_id = best[0].Alt.CenterId, to_code = Center(best[0].Alt.CenterId),
                        hours = p.Days.Values.Sum(), alt_hours = Routing.Load(best[0].Alt.Setup, best[0].Alt.Run, o.Quantity), end_date = r.End, alt_end_date = best[0].Result.End, late_days = r.LateDays, alt_late_days = best[0].Result.LateDays });
            }

        var done = b.Results.Where(r => r.Ops.Count > 0).ToList();
        var gaps = await GapsAsync(conn, null, companyId, done.GroupBy(r => r.Chain.OrderId).ToDictionary(x => x.Key, x => x.Min(r => r.Ops.Min(o => o.Start))), done.ToDictionary(r => r.Chain.Key, r => r.End!.Value));
        var horizon = today.AddDays(await RoutingEndpoints.HorizonAsync(conn, null, companyId) - 1);
        var span = Enumerable.Range(0, (horizon - today).Days + 1).Select(n => today.AddDays(n)).ToList();
        return new
        {
            token = b.Token, early = b.Early, order = b.Order, horizon_to = horizon, offers, materials = await GapViewAsync(conn, companyId, gaps),
            lines = b.Results.Select(r =>
            {
                var mine = r.Chain.Ops.Select(o => rows[o.Id]).ToList();
                var old = mine.All(o => o.End is not null) ? mine.Max(o => o.End) : null;
                return new
                {
                    order_id = r.Chain.OrderId, line_id = r.Chain.Key, order_code = mine[0].Code, item_code = mine[0].ItemCode, item_name = mine[0].ItemName, priority = r.Chain.Priority, due_date = r.Chain.Due,
                    keep = b.Keep.Contains(r.Chain.OrderId), failed = r.Ops.Count == 0, overlap = r.Overlap, old_start = mine.Min(o => o.Start), old_end = old,
                    start_date = r.Ops.Count == 0 ? (DateTime?)null : r.Ops.Min(o => Begin(rows[o.OpId], o)), end_date = r.End, late_days = r.LateDays,
                    old_late_days = old is DateTime oe && r.Chain.Due is DateTime du && oe > du.Date ? (oe - du.Date).Days : 0,
                    changed = r.Ops.Any(o => !o.Fixed && (rows[o.OpId].Start != Begin(rows[o.OpId], o) || rows[o.OpId].End != o.End || rows[o.OpId].CenterId != o.CenterId)),
                    operations = r.Ops.Select(o => new { id = o.OpId, seq = rows[o.OpId].Seq, name = rows[o.OpId].Name, work_center_code = Center(o.CenterId), old_center_code = rows[o.OpId].CenterId == o.CenterId ? null : Center(rows[o.OpId].CenterId),
                        old_start = rows[o.OpId].Start, old_end = rows[o.OpId].End, start_date = Begin(rows[o.OpId], o), end_date = o.End, hours = o.Days.Values.Sum(), wait_days = o.WaitDays, @fixed = o.Fixed, running = rows[o.OpId].Reported, manual = rows[o.OpId].Manual }),
                };
            }),
            centers = d.Centers.Select(c =>
            {
                var here = b.Results.SelectMany(r => r.Ops.Where(o => o.CenterId == c.Key).Select(o => (R: r, O: o))).ToList();
                var cal = d.Calendars[c.Key];
                return new
                {
                    code = c.Value.Code, name = c.Value.Name, active = here.Count > 0, capacity = decimal.Round(span.Sum(x => cal.Capacity(x)), 2), load = decimal.Round(span.Sum(x => b.Plan.Used(c.Key, x)), 2),
                    full_days = span.Count(x => cal.Capacity(x) > 0 && b.Plan.Used(c.Key, x) >= cal.Capacity(x) - 0.005m), wait_days = here.Sum(x => x.O.WaitDays),
                    late_orders = here.Where(x => x.R.LateDays > 0 && x.O.WaitDays > 0).Select(x => x.R.Chain.OrderId).Distinct().Count(),
                };
            }).Where(c => c.active).OrderByDescending(c => c.late_orders).ThenByDescending(c => c.wait_days).ThenBy(c => c.code, StringComparer.Ordinal),
        };
    }

    // ================================================================ vật tư chưa về

    /// <summary>
    /// Vật tư còn phải xuất của lệnh so với ngày lệnh bắt đầu theo lịch: lấy tồn kho và các nguồn sắp về theo thứ tự ngày (dùng chung bộ tính hoạch định vật tư); phần nào
    /// về sau ngày bắt đầu hoặc chưa có chứng từ thì nêu ra.
    /// </summary>
    private static async Task<List<MaterialGap>> GapsAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, Dictionary<int, DateTime> starts, Dictionary<int, DateTime> ends)
    {
        if (starts.Count == 0) return [];
        var today = DateTime.Today;
        var end = ends.Values.Concat(starts.Values).Append(today.AddDays(90)).Max();
        var x = await MrpEndpoints.InputsAsync(conn, tx, companyId, today, end, new MrpRunInput(null, null, null, UseSafetyStock: false, IncludeForecasts: false), null, []);
        DateTime Day(DateTime d) => d < today ? today : d;
        var demands = x.Demands.Select(f => f.Kind == "MO" && f.Doc is int o && starts.TryGetValue(o, out var s) ? f with { Date = Day(s) } : f).ToList();
        var supplies = x.Supplies.Select(f => f.Kind == "MO" && f.Line is int l && ends.TryGetValue(l, out var e) ? f with { Date = Day(e) } : f).ToList();
        // Nhắc điều chỉnh bật: đơn đang có mà về muộn vẫn tính là nguồn của lệnh, để nêu đúng đơn và ngày về thay vì nêu là chưa đặt.
        // Phụ phẩm về khi thành phẩm cuối của lệnh xong.
        var done = x.Supplies.Where(f => f.Kind == "MO" && f.Doc is not null && f.Line is int l && ends.ContainsKey(l)).GroupBy(f => f.Doc!.Value).ToDictionary(g => g.Key, g => g.Max(f => ends[f.Line!.Value]));
        supplies = [.. supplies.Select(f => f.Kind == "BY" && f.Doc is int o && done.TryGetValue(o, out var e) ? f with { Date = Day(e) } : f)];
        var r = Mrp.Run(today, end, "day", x.Items, x.Bom, demands, supplies, x.Release, new MrpOptions { Advice = new() });
        var planned = r.Orders.ToDictionary(o => o.Seq);
        int Real(int key) => x.Keys.Back(key).ItemId;
        var gaps = new List<MaterialGap>();
        foreach (var p in r.Pegs.Where(p => p.ToKind == "MO" && p.ToDoc is int o && starts.ContainsKey(o) && p.FromKind is not ("OH" or "WIP")))
        {
            var (order, need) = (p.ToDoc!.Value, p.ToDate);
            if (p.FromKind == "PLAN")
            {
                var o = planned[p.FromDoc!.Value];
                // Chưa có đơn mua / lệnh: đặt hôm nay thì về sau số ngày mua; hàng sản xuất không kịp thì chưa biết ngày.
                var transfer = x.Items[p.ItemId].TransferFrom;
                DateTime? arrive = !o.Late ? o.NeedDate : o.Make && transfer is null ? null : today.AddDays(x.Items[p.ItemId].LeadTimeDays);
                gaps.Add(new(order, Real(p.ItemId), p.Quantity, "PLAN", null, transfer is not null ? $"Chưa điều chuyển từ {transfer}" : o.Make ? "Chưa có lệnh sản xuất" : "Chưa đặt mua", arrive, o.Late));
            }
            else if (p.FromKind == "NONE") gaps.Add(new(order, Real(p.ItemId), p.Quantity, "NONE", null, "Chưa có nguồn", null, true));
            else if (p.FromDate < today) gaps.Add(new(order, Real(p.ItemId), p.Quantity, p.FromKind, p.FromDoc, p.FromSource, null, true));
            else if (p.FromDate > need) gaps.Add(new(order, Real(p.ItemId), p.Quantity, p.FromKind, p.FromDoc, p.FromSource, p.FromDate, false));
        }
        // Vật tư khách giao của đơn nhận gia công (271): nhắc khách giao, không đề xuất mua.
        foreach (var s in await TollStore.ShortagesAsync(conn, tx, companyId, starts))
            if (s.Expected is not DateTime due || due < today || due > starts[s.ProductionOrderId])
                gaps.Add(new(s.ProductionOrderId, s.ItemId, s.Short, "TOLL", s.TollOrderId, $"Khách chưa giao, đơn {s.No}", s.Expected, s.Expected < today));
        return gaps;
    }

    private static async Task<object> GapViewAsync(NpgsqlConnection conn, int companyId, List<MaterialGap> gaps)
    {
        var items = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit)>("select id, code, name, unit from items where company_id = @companyId and id = any(@ids)",
            new { companyId, ids = gaps.Select(g => g.ItemId).Distinct().ToArray() })).ToDictionary(x => x.Id);
        return gaps.GroupBy(g => g.OrderId).Select(g => new
        {
            order_id = g.Key,
            items = g.Select(m => new { item_code = items[m.ItemId].Code, item_name = items[m.ItemId].Name, unit = items[m.ItemId].Unit, quantity = m.Quantity, kind = m.Kind, doc = m.Doc, source = m.Source, arrive_date = m.Arrive, overdue = m.Overdue }),
        });
    }
}
