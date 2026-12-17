using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="Kind">first / periodic / finish / adhoc.</param>
/// <param name="WorkerId">Công nhân đo (đang đăng nhập ở trạm); trống khi trạm chỉ có một người.</param>
public sealed record StationSampleInput(Guid ClientId, DateTimeOffset? At, string? Kind, int? WorkerId, List<QcResultInput>? Results, string? Note);

/// <summary>
/// Đo kiểm tại trạm (285): cấu hình theo quy trình của công đoạn (order_op_routing), phiếu đo chụp chỉ tiêu của kế hoạch lúc đo. Không chặn số lượng công đoạn;
/// sản phẩm đầu / đo khi kết thúc chặn việc kết thúc lượt (StationEndpoints). Kết quả đưa vào biểu đồ kiểm soát và xét điểm bất thường.
/// </summary>
public static class StationSamples
{
    internal sealed record Config(int? PlanId, bool First, int? Minutes, bool AtFinish, string? PlanCode, string? PlanName);

    internal static async Task<Config> ConfigAsync(IDbConnection conn, IDbTransaction? tx, int operationId)
        => await conn.QuerySingleOrDefaultAsync<Config>("""
            select r.sample_plan_id as "PlanId", r.sample_first as "First", r.sample_minutes as "Minutes", r.sample_at_finish as "AtFinish", p.code as "PlanCode", p.name as "PlanName"
            from routing_operations r left join qc_plans p on p.id = r.sample_plan_id and p.is_active where r.id = order_op_routing(@operationId)
            """, new { operationId }, tx) ?? new Config(null, false, null, false, null, null);

    internal static async Task<List<StationSampleMark>> MarksAsync(IDbConnection conn, IDbTransaction? tx, int runId)
        => (await conn.QueryAsync<(string Kind, DateTime At, bool Passed)>("select kind, at, passed from qc_station_samples where run_id = @runId order by at", new { runId }, tx))
            .Select(x => new StationSampleMark(x.Kind, x.At, x.Passed)).ToList();

    /// <summary>Lần lắp khuôn gần nhất ở trạm sau khi lượt bắt đầu (lắp khuôn trong lượt thì đo lại sản phẩm đầu).</summary>
    internal static Task<DateTime?> LastMountAsync(IDbConnection conn, IDbTransaction? tx, int stationId, DateTime runStart)
        => conn.ExecuteScalarAsync<DateTime?>("select max(mounted_at) from shopfloor_tool_mounts where station_id = @stationId and mounted_at > @runStart", new { stationId, runStart }, tx);

    /// <summary>Trạng thái đo của lượt đang làm cho màn trạm (null = công đoạn không đo tại trạm).</summary>
    internal static async Task<object?> StateAsync(IDbConnection conn, int stationId, int runId, int operationId, DateTime runStart)
    {
        var c = await ConfigAsync(conn, null, operationId);
        if (c.PlanId is not int planId || c.PlanCode is null) return null;
        var marks = await MarksAsync(conn, null, runId);
        var mount = await LastMountAsync(conn, null, stationId, runStart);
        return new
        {
            plan_id = planId, plan_code = c.PlanCode, plan_name = c.PlanName, first = c.First, minutes = c.Minutes, at_finish = c.AtFinish,
            first_ok = StationSampling.FirstPieceOk(marks, mount), finish_done = marks.Any(m => m.Kind == "finish"), next_due = StationSampling.NextDue(c.Minutes, runStart, marks),
            finish_block = StationSampling.FinishBlock(c.First, c.AtFinish, marks, mount),
            criteria = await conn.QueryAsync("select seq, name, kind, unit, min_value, max_value, method, subgroup_size from qc_plan_criteria where plan_id = @planId order by seq", new { planId }),
            samples = await conn.QueryAsync("select sample_no, kind, at, passed from qc_station_samples where run_id = @runId order by at desc limit 10", new { runId }),
        };
    }

    /// <summary>Ghi một lần đo: đủ kết quả mọi chỉ tiêu (định lượng n giá trị theo cỡ nhóm con, định tính đạt / không), trả kết quả và điểm bất thường.</summary>
    internal static async Task<object> CreateAsync(IDbConnection conn, IDbTransaction tx, int companyId, int stationId, int runId, int operationId, DateTime runStart, DateTime at,
        List<int> workers, StationSampleInput i)
    {
        if ((await conn.QueryAsync<(int Id, string No, bool Passed)>("select id, sample_no, passed from qc_station_samples where client_id = @ClientId", new { i.ClientId }, tx))
                .Cast<(int Id, string No, bool Passed)?>().FirstOrDefault() is { } dup)
            return new { id = dup.Id, sample_no = dup.No, passed = dup.Passed, failed = Array.Empty<string>(), spc_signals = new List<object>() };
        var c = await ConfigAsync(conn, tx, operationId);
        if (c.PlanId is not int planId || c.PlanCode is null) throw new ErpException("Công đoạn chưa có kế hoạch đo tại trạm (khai ở quy trình công nghệ).");
        var kind = (i.Kind ?? "").Trim();
        if (!StationSampling.Kinds.Contains(kind)) throw new ErpException("Chọn lúc đo: sản phẩm đầu, định kỳ, khi kết thúc hoặc đo thêm.");
        if (kind == "first" && !c.First || kind == "finish" && !c.AtFinish || kind == "periodic" && c.Minutes is null)
            throw new ErpException($"Công đoạn không đặt đo {StationSampling.KindName(kind).ToLowerInvariant()} — chọn Đo thêm.");
        if (at < runStart) throw new ErpException("Giờ đo trước giờ bắt đầu lượt.");
        if (workers.Count == 0) throw new ErpException("Chưa có công nhân đăng nhập ở trạm.");
        var worker = i.WorkerId ?? (workers.Count == 1 ? workers[0] : throw new ErpException("Chọn người đo."));
        if (!workers.Contains(worker)) throw new ErpException("Người đo phải đang đăng nhập ở trạm.");
        if (i.Note is { Length: > 500 }) throw new ErpException("Ghi chú tối đa 500 ký tự.");
        var crit = (await conn.QueryAsync<(int Seq, string Name, string Kind, string? Unit, decimal? Min, decimal? Max, string? Method, int SubgroupSize)>("""
            select seq, name, kind, unit, min_value, max_value, method, subgroup_size from qc_plan_criteria where plan_id = @planId order by seq
            """, new { planId }, tx)).ToList();
        if (crit.Count == 0) throw new ErpException("Kế hoạch đo tại trạm chưa có chỉ tiêu.");
        var input = (i.Results ?? []).GroupBy(r => r.Seq).ToDictionary(g => g.Key, g => g.Last());
        var rows = new List<(int Seq, decimal? Measured, bool Passed, List<decimal> Values, string? Note)>();
        foreach (var k in crit)
        {
            var r = input.GetValueOrDefault(k.Seq);
            if (k.Kind == "measure")
            {
                var (m, p, vals) = QcRules.Measure(k.Name, k.SubgroupSize, k.Min, k.Max, r?.Measured, r?.Values);
                if (m is null || p is null) throw new ErpException(k.SubgroupSize > 1 ? $"{k.Name}: ghi đủ {k.SubgroupSize} giá trị đo." : $"{k.Name}: ghi giá trị đo.");
                rows.Add((k.Seq, m, p.Value, vals, r?.Note));
            }
            else rows.Add((k.Seq, null, r?.Passed ?? throw new ErpException($"{k.Name}: chọn đạt hoặc không đạt."), [], r?.Note));
        }
        var passed = rows.All(x => x.Passed);
        var item = await conn.QuerySingleAsync<(int OrderId, int ItemId)>("select p.order_id, l.item_id from production_order_operations p join production_order_lines l on l.id = p.line_id where p.id = @operationId", new { operationId }, tx);
        var day = ShopfloorStore.Vn(at).Date;
        await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('qc_station_sample_no'), @companyId)", new { companyId }, tx);
        var prefix = $"DT{day:yyMM}-";
        var last = await conn.ExecuteScalarAsync<int?>("select max(substring(sample_no from 8)::int) from qc_station_samples where company_id = @companyId and sample_no like @like",
            new { companyId, like = prefix + "%" }, tx) ?? 0;
        var no = $"{prefix}{last + 1:0000}";
        var id = await conn.ExecuteScalarAsync<int>("""
            insert into qc_station_samples(company_id, sample_no, client_id, station_id, run_id, order_id, operation_id, item_id, plan_id, kind, at, sample_date, worker_id, passed, note)
            values (@companyId, @no, @ClientId, @stationId, @runId, @OrderId, @operationId, @ItemId, @planId, @kind, @at, @day::date, @worker, @passed, @note) returning id
            """, new { companyId, no, i.ClientId, stationId, runId, item.OrderId, operationId, item.ItemId, planId, kind, at, day, worker, passed, note = string.IsNullOrWhiteSpace(i.Note) ? null : i.Note.Trim() }, tx);
        foreach (var (row, k) in rows.Zip(crit))
        {
            await conn.ExecuteAsync("""
                insert into qc_station_sample_results(sample_id, seq, name, kind, unit, min_value, max_value, method, subgroup_size, measured, passed, note)
                values (@id, @Seq, @Name, @Kind, @Unit, @Min, @Max, @Method, @SubgroupSize, @measured, @passed, @note)
                """, new { id, k.Seq, k.Name, k.Kind, k.Unit, k.Min, k.Max, k.Method, k.SubgroupSize, measured = row.Measured, passed = row.Passed, note = string.IsNullOrWhiteSpace(row.Note) ? null : row.Note.Trim() }, tx);
            for (var n = 0; n < row.Values.Count; n++)
                await conn.ExecuteAsync("insert into qc_station_sample_values(sample_id, seq, idx, value) values (@id, @Seq, @idx, @v)", new { id, k.Seq, idx = n + 1, v = row.Values[n] }, tx);
        }
        var signals = await SpcSignals.EvaluateAsync(conn, tx, companyId, "sample", id);
        return new { id, sample_no = no, passed, failed = rows.Where(x => !x.Passed).Select(x => crit.First(k => k.Seq == x.Seq).Name).ToList(), spc_signals = signals };
    }

    private const string ListSql = """
        select s.id, s.sample_no, s.kind, s.at, s.sample_date, s.passed, s.note, st.code as station_code, st.name as station_name, o.code as order_code, p.seq, p.name as operation_name,
               i.code as item_code, i.name as item_name, pl.code as plan_code, w.code as worker_code, w.name as worker_name, s.order_id, s.operation_id, s.item_id
        from qc_station_samples s join shopfloor_stations st on st.id = s.station_id join production_orders o on o.id = s.order_id join production_order_operations p on p.id = s.operation_id
             join items i on i.id = s.item_id left join qc_plans pl on pl.id = s.plan_id left join shopfloor_workers w on w.id = s.worker_id
        """;

    /// <summary>Văn phòng xem phiếu đo tại trạm (chỉ đọc).</summary>
    public static void Map(RouteGroupBuilder g)
    {
        g.MapGet("/station-samples", async (HttpContext ctx, Db db, DateTime? from, DateTime? to, int? stationId, bool? failedOnly) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync($"""
                {ListSql}
                where s.company_id = @companyId and (@from::date is null or s.sample_date >= @from::date) and (@to::date is null or s.sample_date <= @to::date)
                  and (@stationId::int is null or s.station_id = @stationId) and (not @failed or not s.passed)
                order by s.at desc limit 1000
                """, new { companyId = ctx.CompanyId(), from, to, stationId, failed = failedOnly == true });
            return Results.Ok(rows.Select(r => new
            {
                r.id, r.sample_no, r.kind, kind_name = StationSampling.KindName(r.kind), r.at, r.sample_date, r.passed, r.note, r.station_code, r.station_name, r.order_code, r.seq, r.operation_name,
                r.item_code, r.item_name, r.plan_code, r.worker_code, r.worker_name,
            }));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/station-samples/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var head = await conn.QuerySingleOrDefaultAsync($"{ListSql} where s.id = @id and s.company_id = @companyId", new { id, companyId = ctx.CompanyId() })
                ?? throw new ErpException("Không tìm thấy phiếu đo.", 404);
            var results = await conn.QueryAsync("""
                select r.seq, r.name, r.kind, r.unit, r.min_value, r.max_value, r.method, r.subgroup_size, r.measured, r.passed, r.note,
                       (select array_agg(v.value order by v.idx) from qc_station_sample_values v where v.sample_id = r.sample_id and v.seq = r.seq) as "values"
                from qc_station_sample_results r where r.sample_id = @id order by r.seq
                """, new { id });
            return Results.Ok(new { sample = head, kind_name = StationSampling.KindName((string)head.kind), results });
        }).RequirePerm(Perm.VoucherView);
    }
}
