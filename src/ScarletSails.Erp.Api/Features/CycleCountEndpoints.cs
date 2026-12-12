using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record CyclePolicyInput(string Basis, int Months, decimal APct, decimal BPct, int CountsA, int CountsB, int CountsC, decimal TolA, decimal TolB,
    decimal TolC, decimal TolValue, DateTime? StartDate, bool Blind);

public sealed record AbcRunInput(DateTime? AsOf);

public sealed record AbcOverrideInput(string AbcClass, string? Reason);

public sealed record CycleCountCreateInput(int WarehouseId, DateTime Date, List<int>? ItemIds, bool ByBin, bool? Blind, string? Description, string? Members);

/// <summary>
/// Kiểm kê kho luân phiên (169): chính sách, phân loại ABC (tự động theo lần phân loại + gán tay có lý do), lịch đếm từng mặt hàng × kho (đến hạn theo nhóm),
/// lập biên bản đếm luân phiên (dùng biên bản kiểm kê sẵn có — xử lý chênh lệch như kiểm kê thường), độ chính xác tồn kho theo nhóm.
/// </summary>
public static class CycleCountEndpoints
{
    private const int MinReason = 10;

    private sealed class TolLine
    {
        public string Code { get; set; } = "";
        public string? Bin { get; set; }
        public string? Cls { get; set; }
        public decimal Sq { get; set; }
        public decimal Sv { get; set; }
        public decimal? Aq { get; set; }
        public decimal Price { get; set; }
        public string? Note { get; set; }
    }

    private sealed class CountRow
    {
        public int StocktakeId { get; set; }
        public string No { get; set; } = "";
        public DateTime Date { get; set; }
        public bool Cycle { get; set; }
        public int ItemId { get; set; }
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public string Cls { get; set; } = "C";
        public decimal Sq { get; set; }
        public decimal Sv { get; set; }
        public decimal Aq { get; set; }
        public decimal Price { get; set; }
    }

    internal static async Task<CycleCount.Policy?> PolicyAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction? tx, int companyId)
        => await conn.QuerySingleOrDefaultAsync<CycleCount.Policy>("""
            select basis, months, a_pct, b_pct, counts_a, counts_b, counts_c, tol_a, tol_b, tol_c, tol_value, start_date::timestamp as start_date, blind
            from cycle_count_policies where company_id = @companyId
            """, new { companyId }, tx);

    public sealed class SchedRow
    {
        public int WarehouseId { get; set; }
        public string WarehouseCode { get; set; } = "";
        public int ItemId { get; set; }
        public string ItemCode { get; set; } = "";
        public string ItemName { get; set; } = "";
        public string? Unit { get; set; }
        public string AbcClass { get; set; } = "C";
        public bool Manual { get; set; }
        public decimal Quantity { get; set; }
        public decimal Value { get; set; }
        public DateTime? LastCount { get; set; }
        public string? OpenCount { get; set; }
        public int? OpenCountId { get; set; }
        public DateTime NextDue { get; set; }
        public int IntervalDays { get; set; }
        public string State { get; set; } = "";
        public int DaysLate { get; set; }
    }

    /// <summary>
    /// Lịch đếm tại ngày: mặt hàng × kho đang có tồn sổ sách hoặc có nhập / xuất trong số tháng xét phân loại; ngày đến hạn theo nhóm ABC (chưa xếp nhóm = C),
    /// dời sang ngày làm việc kế tiếp của đơn vị. Trạng thái: overdue (quá hạn), due (đến hạn hôm nay), upcoming.
    /// </summary>
    internal static async Task<List<SchedRow>> ScheduleAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction? tx, int companyId, int? warehouseId,
        DateTime asOf, CycleCount.Policy p)
    {
        var rows = (await conn.QueryAsync<SchedRow>("""
            with stock as (
                select warehouse_id, item_id, sum(q) as q, sum(v) as v from (
                    select warehouse_id, item_id, quantity as q, value as v from item_openings where company_id = @companyId
                    union all
                    select warehouse_id, item_id, qty_in - qty_out, value_in - value_out from stock_entries where company_id = @companyId and posting_date <= @d::date
                ) x group by warehouse_id, item_id
            ), moved as (
                select distinct warehouse_id, item_id from stock_entries
                where company_id = @companyId and posting_date <= @d::date and posting_date > (@d::date - make_interval(months => @months))::date
            ), u as (
                select warehouse_id, item_id from stock where q <> 0 or v <> 0
                union select warehouse_id, item_id from moved
            ), lastc as (
                select s.warehouse_id, l.item_id, max(s.stocktake_date) as last from stocktakes s join stocktake_lines l on l.stocktake_id = s.id
                where s.company_id = @companyId and s.status = 'done' and l.actual_qty is not null and s.stocktake_date <= @d::date
                group by s.warehouse_id, l.item_id
            ), openc as (
                select distinct on (s.warehouse_id, l.item_id) s.warehouse_id, l.item_id, s.stocktake_no, s.id
                from stocktakes s join stocktake_lines l on l.stocktake_id = s.id
                where s.company_id = @companyId and s.status = 'draft' order by s.warehouse_id, l.item_id, s.stocktake_date desc
            )
            select u.warehouse_id, w.code as warehouse_code, u.item_id, i.code as item_code, i.name as item_name, i.unit,
                   coalesce(a.abc_class, 'C') as abc_class, coalesce(a.manual, false) as manual, coalesce(st.q, 0) as quantity, coalesce(st.v, 0) as value,
                   lc.last::timestamp as last_count, oc.stocktake_no as open_count, oc.id as open_count_id
            from u join items i on i.id = u.item_id and i.item_type <> 'service' join warehouses w on w.id = u.warehouse_id
            left join stock st on st.warehouse_id = u.warehouse_id and st.item_id = u.item_id
            left join item_abc a on a.item_id = u.item_id
            left join lastc lc on lc.warehouse_id = u.warehouse_id and lc.item_id = u.item_id
            left join openc oc on oc.warehouse_id = u.warehouse_id and oc.item_id = u.item_id
            where (@wh::int is null or u.warehouse_id = @wh)
            """, new { companyId, d = asOf.Date, months = p.Months, wh = warehouseId }, tx)).ToList();
        var cal = await CloseChecklistEndpoints.CalendarAsync(conn, tx, companyId);
        var start = p.StartDate ?? await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId }, tx);
        // Chưa đếm lần nào: rải đều trong khoảng cách đầu tiên theo từng kho × nhóm, giá trị tồn lớn đếm trước.
        foreach (var g in rows.Where(r => r.LastCount is null).GroupBy(r => (r.WarehouseId, r.AbcClass)))
        {
            var list = g.OrderByDescending(r => Math.Abs(r.Value)).ThenBy(r => r.ItemCode).ToList();
            var interval = p.IntervalDays(g.Key.AbcClass);
            for (var k = 0; k < list.Count; k++) list[k].NextDue = CycleCount.NextDue(null, interval, start, k, list.Count);
        }
        foreach (var r in rows)
        {
            r.IntervalDays = p.IntervalDays(r.AbcClass);
            if (r.LastCount is not null) r.NextDue = CycleCount.NextDue(r.LastCount, r.IntervalDays, start, 0, 1);
            r.NextDue = cal.OnOrAfter(r.NextDue);
            r.State = r.NextDue < asOf.Date ? "overdue" : r.NextDue == asOf.Date ? "due" : "upcoming";
            r.DaysLate = Math.Max(0, (asOf.Date - r.NextDue).Days);
        }
        return rows.OrderBy(r => r.NextDue).ThenBy(r => r.AbcClass).ThenBy(r => r.WarehouseCode).ThenBy(r => r.ItemCode).ToList();
    }

    /// <summary>Xử lý chênh lệch biên bản đếm luân phiên: dòng vượt dung sai của nhóm phải ghi nguyên nhân / kết quả đếm lại (ít nhất 10 ký tự).</summary>
    internal static async Task EnsureToleranceAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction tx, int companyId, int stocktakeId)
    {
        var p = await PolicyAsync(conn, tx, companyId) ?? CycleCount.Policy.Default;
        var lines = await conn.QueryAsync<TolLine>("""
            select i.code as "Code", b.code as "Bin", l.abc_class as "Cls", l.system_qty as "Sq", l.system_value as "Sv", l.actual_qty as "Aq",
                   i.purchase_price as "Price", l.note as "Note"
            from stocktake_lines l join items i on i.id = l.item_id left join warehouse_bins b on b.id = l.bin_id where l.stocktake_id = @stocktakeId
            """, new { stocktakeId }, tx);
        var bad = lines.Where(l => l.Aq is { } a && CycleCount.OverTolerance(l.Sq, a, l.Sq > 0 && l.Sv > 0 ? l.Sv / l.Sq : l.Price, p.Tolerance(l.Cls ?? "C"), p.TolValue)
                                   && (l.Note?.Trim().Length ?? 0) < MinReason)
            .Select(l => l.Bin is null ? l.Code : $"{l.Code} ({l.Bin})").ToList();
        if (bad.Count > 0)
            throw new ErpException($"{bad.Count} dòng chênh lệch vượt dung sai chưa ghi nguyên nhân / kết quả đếm lại (ít nhất {MinReason} ký tự ở cột ghi chú): "
                                   + $"{string.Join(", ", bad.Take(10))}{(bad.Count > 10 ? "…" : "")}.", 409);
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/cycle-count").RequireAuthorization().CompanyScope();

        g.MapGet("/policy", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var p = await PolicyAsync(conn, null, ctx.CompanyId());
            return Results.Ok(new { configured = p is not null, policy = p ?? CycleCount.Policy.Default, bases = CycleCount.Bases.Select(k => new { code = k.Key, name = k.Value }) });
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("/policy", async (HttpContext ctx, Db db, CyclePolicyInput i) =>
        {
            var p = new CycleCount.Policy(i.Basis, i.Months, i.APct, i.BPct, i.CountsA, i.CountsB, i.CountsC, i.TolA, i.TolB, i.TolC, i.TolValue, i.StartDate?.Date, i.Blind);
            p.Validate();
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("""
                insert into cycle_count_policies(company_id, basis, months, a_pct, b_pct, counts_a, counts_b, counts_c, tol_a, tol_b, tol_c, tol_value, start_date, blind,
                    updated_by, updated_at)
                values (@companyId, @Basis, @Months, @APct, @BPct, @CountsA, @CountsB, @CountsC, @TolA, @TolB, @TolC, @TolValue, @StartDate::date, @Blind, @u, now())
                on conflict (company_id) do update set basis = excluded.basis, months = excluded.months, a_pct = excluded.a_pct, b_pct = excluded.b_pct,
                    counts_a = excluded.counts_a, counts_b = excluded.counts_b, counts_c = excluded.counts_c, tol_a = excluded.tol_a, tol_b = excluded.tol_b,
                    tol_c = excluded.tol_c, tol_value = excluded.tol_value, start_date = excluded.start_date, blind = excluded.blind, updated_by = @u, updated_at = now()
                """, new { companyId, p.Basis, p.Months, p.APct, p.BPct, p.CountsA, p.CountsB, p.CountsC, p.TolA, p.TolB, p.TolC, p.TolValue, p.StartDate, p.Blind, u = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "cycle-policy", companyId,
                $"{p.Basis} {p.Months} tháng, A {p.APct}% / B {p.BPct}%, đếm {p.CountsA}/{p.CountsB}/{p.CountsC} lần năm, dung sai {p.TolA}/{p.TolB}/{p.TolC}% − {p.TolValue:#,0}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        // ---------------- phân loại ABC ----------------
        g.MapGet("/abc", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var run = await conn.QueryFirstOrDefaultAsync("""
                select r.id, r.as_of::timestamp as as_of, r.basis, r.months, r.a_pct, r.b_pct, r.items, r.a_count, r.b_count, r.c_count, r.total, r.created_at,
                       u.full_name as created_by_name
                from abc_runs r left join users u on u.id = r.created_by where r.company_id = @companyId order by r.id desc limit 1
                """, new { companyId });
            var items = await conn.QueryAsync("""
                select a.item_id, i.code as item_code, i.name as item_name, i.unit, g.name as group_name, a.abc_class, a.computed_class, a.metric, a.share,
                       a.cum_share, a.rank, a.manual, a.reason, a.updated_at, u.full_name as updated_by_name
                from item_abc a join items i on i.id = a.item_id left join item_groups g on g.id = i.group_id left join users u on u.id = a.updated_by
                where a.company_id = @companyId order by a.rank nulls last, i.code
                """, new { companyId });
            return Results.Ok(new { run, items });
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/abc/run", async (HttpContext ctx, Db db, AbcRunInput i) =>
        {
            var companyId = ctx.CompanyId();
            var asOf = (i.AsOf ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(169, @companyId)", new { companyId }, tx);
            var p = await PolicyAsync(conn, tx, companyId) ?? throw new ErpException("Chưa khai chính sách kiểm kê luân phiên — lưu chính sách trước.");
            // Chỉ tiêu: xuất kho đã ghi sổ trong số tháng xét (không tính điều chuyển kho, phiếu xuất xử lý thiếu khi kiểm kê).
            var metrics = (await conn.QueryAsync<(int ItemId, decimal Metric)>("""
                with out_ as (
                    select se.item_id, se.value_out, se.voucher_id from stock_entries se
                    where se.company_id = @companyId and se.qty_out > 0 and se.voucher_type <> 'CK' and se.posting_date <= @d::date
                      and se.posting_date > (@d::date - make_interval(months => @months))::date
                      and not exists (select 1 from stocktakes s where s.shortage_voucher_id = se.voucher_id)
                )
                select i.id, coalesce(case when @basis = 'hits' then (select count(distinct o.voucher_id) from out_ o where o.item_id = i.id)
                                           else (select sum(o.value_out) from out_ o where o.item_id = i.id) end, 0)
                from items i where i.company_id = @companyId and i.item_type <> 'service' and i.is_active
                """, new { companyId, d = asOf, months = p.Months, basis = p.Basis }, tx)).ToList();
            if (metrics.Count == 0) throw new ErpException("Đơn vị chưa có mặt hàng tồn kho để phân loại.");
            var res = CycleCount.Classify(metrics, p.APct, p.BPct);
            var runId = await conn.ExecuteScalarAsync<int>("""
                insert into abc_runs(company_id, as_of, basis, months, a_pct, b_pct, items, a_count, b_count, c_count, total, created_by)
                values (@companyId, @asOf::date, @Basis, @Months, @APct, @BPct, @n, @a, @b, @c, @total, @u) returning id
                """, new { companyId, asOf, p.Basis, p.Months, p.APct, p.BPct, n = res.Count, a = res.Count(r => r.Class == "A"), b = res.Count(r => r.Class == "B"),
                       c = res.Count(r => r.Class == "C"), total = res.Where(r => r.Metric > 0).Sum(r => r.Metric), u = ctx.UserId() }, tx);
            foreach (var r in res)
                await conn.ExecuteAsync("""
                    insert into item_abc(item_id, company_id, abc_class, computed_class, metric, share, cum_share, rank, run_id, manual, updated_by, updated_at)
                    values (@ItemId, @companyId, @Class, @Class, @Metric, @Share, @CumShare, @Rank, @runId, false, @u, now())
                    on conflict (item_id) do update set computed_class = excluded.computed_class, metric = excluded.metric, share = excluded.share,
                        cum_share = excluded.cum_share, rank = excluded.rank, run_id = excluded.run_id,
                        abc_class = case when item_abc.manual then item_abc.abc_class else excluded.abc_class end,
                        updated_by = case when item_abc.manual then item_abc.updated_by else excluded.updated_by end,
                        updated_at = case when item_abc.manual then item_abc.updated_at else now() end
                    """, new { r.ItemId, companyId, r.Class, r.Metric, r.Share, r.CumShare, r.Rank, runId, u = ctx.UserId() }, tx);
            var manual = await conn.ExecuteScalarAsync<int>("select count(*)::int from item_abc where company_id = @companyId and manual and abc_class <> computed_class",
                new { companyId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "run", "abc", runId, $"Phân loại ABC đến {asOf:dd'/'MM'/'yyyy}: {res.Count} mặt hàng");
            await tx.CommitAsync();
            return Results.Ok(new { id = runId, items = res.Count, a = res.Count(r => r.Class == "A"), b = res.Count(r => r.Class == "B"),
                                    c = res.Count(r => r.Class == "C"), manual_kept = manual });
        }).RequirePerm(Perm.VoucherPost);

        g.MapPut("/abc/{itemId:int}", async (HttpContext ctx, Db db, int itemId, AbcOverrideInput i) =>
        {
            var cls = i.AbcClass?.Trim().ToUpperInvariant();
            if (cls is not ("A" or "B" or "C")) throw new ErpException("Nhóm phải là A, B hoặc C.");
            if ((i.Reason?.Trim().Length ?? 0) < MinReason) throw new ErpException($"Ghi lý do gán nhóm (ít nhất {MinReason} ký tự).");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var code = await conn.ExecuteScalarAsync<string?>("select code from items where id = @itemId and company_id = @companyId and item_type <> 'service'",
                new { itemId, companyId }, tx) ?? throw new ErpException("Mặt hàng không hợp lệ.", 404);
            await conn.ExecuteAsync("""
                insert into item_abc(item_id, company_id, abc_class, manual, reason, updated_by, updated_at) values (@itemId, @companyId, @cls, true, @reason, @u, now())
                on conflict (item_id) do update set abc_class = @cls, manual = true, reason = @reason, updated_by = @u, updated_at = now()
                """, new { itemId, companyId, cls, reason = i.Reason!.Trim(), u = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "override", "abc", itemId, $"{code} → {cls}: {i.Reason!.Trim()}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        g.MapDelete("/abc/{itemId:int}", async (HttpContext ctx, Db db, int itemId) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var n = await conn.ExecuteAsync("""
                update item_abc set abc_class = coalesce(computed_class, 'C'), manual = false, reason = null, updated_by = @u, updated_at = now()
                where item_id = @itemId and company_id = @companyId and manual
                """, new { itemId, companyId, u = ctx.UserId() }, tx);
            if (n == 0) throw new ErpException("Mặt hàng không có nhóm gán tay.", 404);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "unoverride", "abc", itemId, "Bỏ gán tay — theo lần phân loại");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        // ---------------- lịch đếm ----------------
        g.MapGet("/schedule", async (HttpContext ctx, Db db, int? warehouseId, DateTime? asOf, int? days) =>
        {
            var companyId = ctx.CompanyId();
            var d = (asOf ?? DateTime.Today).Date;
            var horizon = Math.Clamp(days ?? 14, 1, 366);
            await using var conn = await db.OpenAsync();
            var configured = await PolicyAsync(conn, null, companyId);
            var p = configured ?? CycleCount.Policy.Default;
            var rows = await ScheduleAsync(conn, null, companyId, warehouseId, d, p);
            var until = d.AddDays(horizon);
            var load = rows.Where(r => r.NextDue > d && r.NextDue <= until).GroupBy(r => r.NextDue)
                .Select(x => new { date = x.Key, items = x.Count(), a = x.Count(r => r.AbcClass == "A"), b = x.Count(r => r.AbcClass == "B"), c = x.Count(r => r.AbcClass == "C") })
                .OrderBy(x => x.date);
            var byClass = rows.GroupBy(r => r.AbcClass).OrderBy(x => x.Key).Select(x => new
            {
                abc_class = x.Key, items = x.Count(), counts_per_year = p.Counts(x.Key), interval_days = p.IntervalDays(x.Key),
                overdue = x.Count(r => r.State == "overdue"), due = x.Count(r => r.State == "due"),
                // Khối lượng đếm bình quân mỗi ngày làm việc (khoảng 250 ngày / năm) để đạt số lần đếm của nhóm.
                per_day = Math.Round(x.Count() * p.Counts(x.Key) / 250m, 1),
            });
            return Results.Ok(new { configured = configured is not null, as_of = d, rows = rows.Where(r => r.NextDue <= until), load, by_class = byClass,
                                    total = rows.Count });
        }).RequirePerm(Perm.VoucherView);

        // Lập biên bản đếm luân phiên: mặt hàng chọn, không chọn = mọi mặt hàng đến hạn / quá hạn đến ngày đếm của kho (chưa nằm trong biên bản đang mở).
        g.MapPost("/counts", async (HttpContext ctx, Db db, CycleCountCreateInput i) =>
        {
            var companyId = ctx.CompanyId();
            var d = i.Date.Date;
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouses where id = @w and company_id = @companyId)", new { w = i.WarehouseId, companyId }, tx))
                throw new ErpException("Kho không thuộc đơn vị đang làm việc.");
            if (i.ByBin && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouse_bins where warehouse_id = @w)", new { w = i.WarehouseId }, tx))
                throw new ErpException("Kho chưa khai báo vị trí — không đếm theo vị trí được.");
            var p = await PolicyAsync(conn, tx, companyId) ?? throw new ErpException("Chưa khai chính sách kiểm kê luân phiên — lưu chính sách trước.");
            var sched = await ScheduleAsync(conn, tx, companyId, i.WarehouseId, d, p);
            List<(int ItemId, string Cls)> pick;
            if (i.ItemIds is { Count: > 0 } ids)
            {
                var known = sched.ToDictionary(r => r.ItemId);
                var cls = (await conn.QueryAsync<(int Id, string Code, string? Cls)>("""
                    select i.id, i.code, a.abc_class from items i left join item_abc a on a.item_id = i.id
                    where i.company_id = @companyId and i.id = any(@ids) and i.item_type <> 'service'
                    """, new { companyId, ids = ids.Distinct().ToArray() }, tx)).ToList();
                if (cls.Count != ids.Distinct().Count()) throw new ErpException("Có mặt hàng không hợp lệ (phải là hàng tồn kho của đơn vị).");
                var open = cls.Where(c => known.TryGetValue(c.Id, out var r) && r.OpenCount is not null).Select(c => $"{c.Code} ({known[c.Id].OpenCount})").ToList();
                if (open.Count > 0) throw new ErpException($"Mặt hàng đang nằm trong biên bản kiểm kê chưa xử lý: {string.Join(", ", open.Take(10))}.", 409);
                pick = cls.Select(c => (c.Id, c.Cls ?? "C")).ToList();
            }
            else
            {
                pick = sched.Where(r => r.NextDue <= d && r.OpenCount is null).Select(r => (r.ItemId, r.AbcClass)).ToList();
                if (pick.Count == 0) throw new ErpException($"Không có mặt hàng đến hạn đếm đến ngày {d:dd'/'MM'/'yyyy} ở kho này.");
            }
            var blind = i.Blind ?? p.Blind;
            var desc = string.IsNullOrWhiteSpace(i.Description) ? $"Kiểm kê luân phiên ngày {d:dd'/'MM'/'yyyy} — {pick.Count} mặt hàng" : i.Description;
            var (id, no) = await StockEndpoints.CreateHeaderAsync(conn, tx, companyId, ctx.UserId(), i.WarehouseId, d, desc, i.Members, i.ByBin, true, blind);
            var n = 0;
            foreach (var (itemId, cls) in pick)
            {
                var sys = await StockEndpoints.SystemLinesAsync(conn, tx, companyId, i.WarehouseId, d, i.ByBin, null, itemId);
                if (sys.Count == 0) sys = [new StockEndpoints.SysLine(itemId, null, 0, 0)];
                foreach (var l in sys)
                {
                    await conn.ExecuteAsync("""
                        insert into stocktake_lines(stocktake_id, item_id, bin_id, system_qty, system_value, abc_class) values (@id, @ItemId, @BinId, @Qty, @Value, @cls)
                        """, new { id, l.ItemId, l.BinId, l.Qty, l.Value, cls }, tx);
                    n++;
                }
            }
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "stocktake", id, $"{no} luân phiên ({pick.Count} mặt hàng{(blind ? ", đếm mù" : "")})");
            await tx.CommitAsync();
            return Results.Ok(new { id, stocktake_no = no, items = pick.Count, lines = n, blind });
        }).RequirePerm(Perm.VoucherEdit);

        // ---------------- độ chính xác ----------------
        // Theo từng lần đếm một mặt hàng (chênh lệch ròng các vị trí): đúng khi không vượt dung sai của nhóm; độ chính xác = số lần đúng / số lần đếm;
        // giá trị chênh lệch tuyệt đối / tổng giá trị sổ sách đếm. Tuân thủ lịch: số lần đếm / số lần cần đếm theo tần suất trong khoảng ngày.
        g.MapGet("/accuracy", async (HttpContext ctx, Db db, DateTime? from, DateTime? to, int? warehouseId) =>
        {
            var companyId = ctx.CompanyId();
            var toD = (to ?? DateTime.Today).Date;
            var fromD = (from ?? toD.AddMonths(-3).AddDays(1)).Date;
            if (fromD > toD) throw new ErpException("Từ ngày phải trước đến ngày.");
            await using var conn = await db.OpenAsync();
            var p = await PolicyAsync(conn, null, companyId) ?? CycleCount.Policy.Default;
            var counts = (await conn.QueryAsync<CountRow>("""
                select s.id as "StocktakeId", s.stocktake_no as "No", s.stocktake_date::timestamp as "Date", s.cycle as "Cycle", l.item_id as "ItemId",
                       i.code as "Code", i.name as "Name", coalesce(max(l.abc_class), max(a.abc_class), 'C') as "Cls", sum(l.system_qty) as "Sq",
                       sum(l.system_value) as "Sv", sum(l.actual_qty) as "Aq", max(i.purchase_price) as "Price"
                from stocktakes s join stocktake_lines l on l.stocktake_id = s.id join items i on i.id = l.item_id left join item_abc a on a.item_id = l.item_id
                where s.company_id = @companyId and s.status = 'done' and s.stocktake_date between @fromD::date and @toD::date
                  and (@wh::int is null or s.warehouse_id = @wh)
                group by s.id, s.stocktake_no, s.stocktake_date, s.cycle, l.item_id, i.code, i.name
                """, new { companyId, fromD, toD, wh = warehouseId })).ToList();
            var detail = counts.Select(c =>
            {
                var cost = c.Sq > 0 && c.Sv > 0 ? c.Sv / c.Sq : c.Price;
                var over = CycleCount.OverTolerance(c.Sq, c.Aq, cost, p.Tolerance(c.Cls), p.TolValue);
                return new
                {
                    stocktake_id = c.StocktakeId, stocktake_no = c.No, date = c.Date, cycle = c.Cycle, item_id = c.ItemId, item_code = c.Code, item_name = c.Name,
                    abc_class = c.Cls, system_qty = c.Sq, actual_qty = c.Aq, diff_qty = c.Aq - c.Sq, diff_value = decimal.Round((c.Aq - c.Sq) * cost, 0),
                    system_value = c.Sv, within = !over,
                };
            }).ToList();
            var days = (toD - fromD).Days + 1;
            var sched = await ScheduleAsync(conn, null, companyId, warehouseId, toD, p);
            var population = sched.GroupBy(r => r.AbcClass).ToDictionary(x => x.Key, x => x.Count());
            var byClass = new[] { "A", "B", "C" }.Select(cls =>
            {
                var x = detail.Where(d => d.abc_class == cls).ToList();
                var required = Math.Round(population.GetValueOrDefault(cls) * p.Counts(cls) * days / 365m, 1);
                var sysVal = x.Sum(d => Math.Abs(d.system_value));
                return new
                {
                    abc_class = cls, counts = x.Count, within = x.Count(d => d.within), accuracy = x.Count > 0 ? Math.Round(x.Count(d => d.within) * 100m / x.Count, 2) : (decimal?)null,
                    abs_diff_value = x.Sum(d => Math.Abs(d.diff_value)), net_diff_value = x.Sum(d => d.diff_value), system_value = sysVal,
                    value_accuracy = sysVal > 0 ? Math.Round(Math.Max(0, 100 - x.Sum(d => Math.Abs(d.diff_value)) * 100 / sysVal), 2) : (decimal?)null,
                    tolerance = p.Tolerance(cls), items = population.GetValueOrDefault(cls), required,
                    compliance = required > 0 ? Math.Round(Math.Min(100, x.Count * 100m / required), 2) : (decimal?)null,
                };
            });
            return Results.Ok(new { from = fromD, to = toD, by_class = byClass, detail = detail.OrderBy(d => d.date).ThenBy(d => d.item_code) });
        }).RequirePerm(Perm.ReportView);
    }

    /// <summary>Việc cần làm: số mặt hàng × kho quá hạn đếm (chỉ khi đơn vị đã khai chính sách).</summary>
    internal static async Task<(int Overdue, int A)> OverdueAsync(System.Data.IDbConnection conn, int companyId, DateTime asOf)
    {
        var p = await PolicyAsync(conn, null, companyId);
        if (p is null) return (0, 0);
        var rows = await ScheduleAsync(conn, null, companyId, null, asOf, p);
        var o = rows.Where(r => r.State == "overdue" && r.OpenCount is null).ToList();
        return (o.Count, o.Count(r => r.AbcClass == "A"));
    }
}
