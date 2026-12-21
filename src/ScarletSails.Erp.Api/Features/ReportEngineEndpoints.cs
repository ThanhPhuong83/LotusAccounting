using System.Text;
using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Động cơ báo cáo chung (196): GET /report-engine/defs (khai báo các báo cáo người dùng được xem) và mỗi báo cáo một đường dẫn riêng
/// GET /report-engine/&lt;mã&gt;/run — để cổng báo cáo (195) chặn đúng theo cấu hình từng báo cáo. Cộng nhóm làm ở CSDL (GROUP BY theo biểu thức chiều đã khai)
/// rồi ReportEngineRules dựng dòng nhóm / tổng cộng; nguồn tính bằng C# (TSCĐ) gom bằng ReportEngineRules.Aggregate.
/// </summary>
public static class ReportEngineEndpoints
{
    private static string Lit(string s) => "'" + s.Replace("'", "''") + "'";

    public static object Describe(EngineReport r) => new
    {
        r.Code, r.Title, r.Description, r.Note, draft_option = r.DraftOption, default_group1 = r.DefaultGroup1, default_group2 = r.DefaultGroup2,
        dims = r.Dims.Select(d => new { d.Code, d.Label, d.Time, d.Empty }),
        measures = r.Measures.Select(m => new { m.Code, m.Label, type = m.Type.ToString().ToLowerInvariant() }),
        detail = r.Detail.Select(c => new { c.Code, c.Label, type = c.Type.ToString().ToLowerInvariant() }),
        filters = r.Filters.Select(f => new { f.Code, f.Label, f.Kind, f.Default, f.Required, options = f.Options?.Select(o => new { value = o.Value, label = o.Label }) }),
    };

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/report-engine").RequireAuthorization().CompanyScope().RequirePerm(Perm.ReportView);

        g.MapGet("/defs", async (HttpContext ctx, Db db) =>
        {
            var defs = ReportEngineSources.All.Select(r => ReportCatalog.Find(r.Code)).OfType<ReportDef>().Where(d => ctx.User.HasPerm(d.Perm)).ToList();
            await using var conn = await db.OpenAsync();
            var acc = await ReportGate.AccessAsync(conn, ctx.CompanyId(), ctx.UserId(), ctx.User, defs);
            return Results.Ok(ReportEngineSources.All.Where(r => acc.TryGetValue(r.Code, out var a) && a.CanView)
                .Select(r => new { def = Describe(r), can_export = acc[r.Code].CanExport }));
        });

        // Lựa chọn cột theo tài khoản (196) — thiết lập riêng của người dùng, không phải số liệu báo cáo nên không qua cổng báo cáo (không ghi nhật ký xem).
        // Dùng chung mọi đơn vị. GET trả null khi chưa lưu (web dùng khai báo).
        g.MapGet("/prefs", async (HttpContext ctx, Db db, string? code) =>
        {
            await using var conn = await db.OpenAsync();
            var (r, layout) = await PrefsReportAsync(conn, ctx, code);
            var row = await conn.QuerySingleOrDefaultAsync<PrefsRow>("""
                select hidden as "Hidden", col_order as "Order" from report_column_prefs where user_id = @userId and report_code = @code
                """, new { userId = ctx.UserId(), code = r.Code });
            // Báo cáo tự thiết kế (203): chưa chọn cột riêng → cột của thiết kế.
            if (row is null && layout is not null && CustomReportEndpoints.DefaultColumns(r, layout) is { Order.Length: > 0 } dc)
                return Results.Ok(new { code = r.Code, hidden = dc.Hidden, order = dc.Order });
            return Results.Ok(row is null ? null : new { code = r.Code, hidden = row.Hidden, order = row.Order });
        });
        g.MapPut("/prefs", async (HttpContext ctx, Db db, PrefsInput input) =>
        {
            await using var conn = await db.OpenAsync();
            var (r, _) = await PrefsReportAsync(conn, ctx, input.Code);
            var (hidden, order) = ReportEngineRules.ColumnPrefs(r, input.Hidden, input.Order);
            if (hidden.Length == 0 && order.Length == 0)
                await conn.ExecuteAsync("delete from report_column_prefs where user_id = @userId and report_code = @code", new { userId = ctx.UserId(), code = r.Code });
            else
                await conn.ExecuteAsync("""
                    insert into report_column_prefs(user_id, report_code, hidden, col_order) values (@userId, @code, @hidden, @order)
                    on conflict (user_id, report_code) do update set hidden = excluded.hidden, col_order = excluded.col_order, updated_at = now()
                    """, new { userId = ctx.UserId(), code = r.Code, hidden, order });
            return Results.Ok(new { code = r.Code, hidden, order });
        });
        g.MapDelete("/prefs", async (HttpContext ctx, Db db, string? code) =>
        {
            await using var conn = await db.OpenAsync();
            var (r, _) = await PrefsReportAsync(conn, ctx, code);
            await conn.ExecuteAsync("delete from report_column_prefs where user_id = @userId and report_code = @code", new { userId = ctx.UserId(), code = r.Code });
            return Results.Ok(new { code = r.Code });
        });

        // Tệp xuất nền (197) của chính người dùng — không khai ReportCatalog; tải tệp xét lại quyền xuất của báo cáo.
        ReportExportEndpoints.Map(g);

        foreach (var report in ReportEngineSources.All)
        {
            var r = report;
            g.MapGet($"/{r.Code}/run", (HttpContext ctx, Db db, ReportExportQueue queue) => RunAsync(ctx, db, r, queue.Enabled));

            // Kiểm tra dữ liệu trước khi xuất (chỉ đọc): theo kỳ + tuỳ chọn nháp, các kiểm tra khai trên báo cáo (EngineReport.Checks).
            // Có so sánh kỳ (compare, cmp_from, cmp_to như /run) thì kiểm cả kỳ so sánh.
            g.MapGet($"/{r.Code}/check", (HttpContext ctx, Db db, PeriodEndService pe) => CheckAsync(ctx, db, pe, r));

            // Xuất Excel phía máy chủ: chạy lại báo cáo với giới hạn của Excel (500.000 dòng) thay vì 20.000 dòng của màn hình — dùng khi kết quả màn hình bị cắt.
            // Thân: { query: {tham số như /run}, columns: [mã cột theo thứ tự hiện], title, subtitle, label_title, file_name }. Cổng 195 coi là đường dẫn xuất.
            g.MapPost($"/{r.Code}/xlsx", (HttpContext ctx, Db db, ReportExportQueue queue) => XlsxAsync(ctx, db, r, queue));
        }
    }

    /// <summary>Chạy báo cáo theo query string (/run) — dùng chung cho báo cáo có sẵn và báo cáo tự thiết kế (203).</summary>
    public static async Task<IResult> RunAsync(HttpContext ctx, Db db, EngineReport r, bool backgroundExport)
    {
        var x = await ExecuteAsync(ctx.CompanyId(), db, r, k => ctx.Request.Query[k].FirstOrDefault(), ReportEngineRules.MaxRows);
        return Results.Ok(new
        {
            r.Code, r.Title, from = x.Q.From, to = x.Q.To, group1 = x.G1?.Label, group2 = x.G2?.Label, detail = x.Detail, x.Truncated,
            sort = x.Order.Sort?.Label, desc = x.Order.Desc, top = x.Order.Top,
            compare = x.Cmp is null ? null : new
            {
                mode = x.Cmp.Mode, label = x.Cmp.PeriodLabel, from = x.Cmp.From, to = x.Cmp.To, measure = x.Cmp.Measures[0].Code,
                measures = x.Cmp.Measures.Select(m => m.Code),
                // Cột so sánh kèm mã chỉ tiêu được so sánh — web đặt ngay sau chỉ tiêu đó.
                columns = ReportEngineRules.CompareColumnGroups(r, x.Q).SelectMany(g => g.Columns.Select(m => new
                    { m.Code, m.Label, type = m.Type.ToString().ToLowerInvariant(), measure = g.Measure.Code })),
            },
            max_rows = ReportEngineRules.MaxRows, export_max_rows = Excel.MaxRows, background_export = backgroundExport, rows = x.Rows.Select(y => new { y.Kind, y.Level, y.Label, y.Cells }),
        });
    }

    public static async Task<IResult> CheckAsync(HttpContext ctx, Db db, PeriodEndService pe, EngineReport r)
    {
        var q = ParseRequest(r, k => ctx.Request.Query[k].FirstOrDefault());
        if (q.From > q.To) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
        if (q.Draft && !r.DraftOption) throw new ErpException("Báo cáo này chỉ lấy chứng từ đã ghi sổ.");
        var cp = ReportEngineRules.ComparePeriod(q);
        // Điều kiện lọc của báo cáo (f_<mã> như /run) áp vào chứng từ nháp / dòng xuất chưa tính giá / tồn âm.
        ReportEngineRules.Validate(r, q with { Group1 = null, Group2 = null, Top = null, Sort = null, Compare = null, CompareMeasure = null, CompareFrom = null, CompareTo = null });
        var fv = ReportEngineRules.FilterValues(r, q);
        await using var conn = await db.OpenAsync();
        var main = await CheckFactsAsync(conn, r, ctx.CompanyId(), q.From, q.To, q.Draft, pe, fv);
        var cmp = cp is { } c ? await CheckFactsAsync(conn, r, ctx.CompanyId(), c.From, c.To, q.Draft, pe, fv) : null;
        var items = ReportEngineRules.Check(r, main, cmp);
        return Results.Ok(new { items, warn = items.Count(i => i.Severity is "warn" or "high"), info = items.Count(i => i.Severity == "info") });
    }

    /// <summary>Xuất Excel (đồng bộ) hoặc đưa vào hàng chờ xuất nền; queue = null → chỉ xuất Excel đồng bộ (báo cáo tự thiết kế).</summary>
    public static async Task<IResult> XlsxAsync(HttpContext ctx, Db db, EngineReport r, ReportExportQueue? queue)
    {
        var body = await ReadBody(ctx);
        // Xuất nền (197): kiểm tham số ngay, đưa vào hàng chờ — trả mã việc, tệp tải ở /report-engine/exports/<id>/file khi xong.
        // CSV (198), PDF nhiều tệp (199) chỉ xuất nền — có thể rất lớn.
        var format = ReportExportRules.Format(body);
        if (body.TryGetProperty("background", out var bg) && bg.ValueKind == JsonValueKind.True)
        {
            if (queue is null) throw new ErpException("Báo cáo tự thiết kế chỉ xuất Excel trực tiếp (không xuất nền).");
            await using (var c0 = await db.OpenAsync())
                await ctx.RequestServices.GetRequiredService<ScrapeGuard>().PrecheckExportAsync(c0, ctx.UserId(), ctx.CompanyId(), $"/report-engine · {r.Code} (xuất nền)");
            var id = await queue.EnqueueAsync(db, r, ctx.CompanyId(), ctx.UserId(), body);
            return Results.Ok(new { id, status = "queued" });
        }
        if (format != "xlsx") throw new ErpException(queue is null
            ? "Báo cáo tự thiết kế chỉ xuất Excel trực tiếp."
            : $"{format.ToUpperInvariant()} chỉ xuất nền — gửi kèm background: true.");
        var guard = ctx.RequestServices.GetRequiredService<ScrapeGuard>();
        string? stamp;
        await using (var c1 = await db.OpenAsync())
        {
            await guard.PrecheckExportAsync(c1, ctx.UserId(), ctx.CompanyId(), $"/report-engine · {r.Code}");
            stamp = await guard.StampAsync(c1, ctx.UserId());
        }
        var file = await ExportAsync(db, r, ctx.CompanyId(), body, stamp);
        await using (var c2 = await db.OpenAsync())
            await guard.ConsumeExportAsync(c2, ctx.UserId(), ctx.CompanyId(), file.Rows, $"/report-engine · {r.Code}");
        return Results.File(file.Bytes, Excel.ContentType, file.FileName + ".xlsx");
    }

    /// <summary>Số liệu cho kiểm tra trước khi xuất — chỉ đọc những gì báo cáo khai kiểm tra.</summary>
    public static async Task<EngineCheckFacts> CheckFactsAsync(Npgsql.NpgsqlConnection conn, EngineReport r, int companyId, DateTime from, DateTime to, bool draft,
        PeriodEndService? pe = null, IReadOnlyDictionary<string, object?>? fv = null)
    {
        var p = new { companyId, from, to, types = r.DraftTypes ?? [] };
        var (fVoucher, fStock, fParams) = ReportEngineRules.CheckFilters(r, fv ?? new Dictionary<string, object?>());
        DynamicParameters P(object baseParams)
        {
            var dp = new DynamicParameters(baseParams);
            foreach (var (k, v) in fParams) dp.Add(k, v);
            return dp;
        }
        var drafts = (0, 0m);
        if (r.Checks.HasFlag(EngineCheck.Drafts))
            drafts = await conn.QuerySingleAsync<(int, decimal)>($"""
                select count(*)::int, coalesce(sum(v.total_amount_vnd), 0) from vouchers v
                where v.company_id = @companyId and v.status = 'draft' and coalesce(v.posting_date, v.voucher_date) between @from::date and @to::date
                  and (cardinality(@types) = 0 or v.voucher_type = any(@types)){fVoucher}
                """, P(p));
        DateTime? costDirty = null;
        var costOuts = 0;
        if (r.Checks.HasFlag(EngineCheck.Cost)
            && await conn.ExecuteScalarAsync<DateTime?>("select dirty_from::timestamp from cost_recalc_state where company_id = @companyId", p) is { } cd && cd.Date <= to)
        {
            costDirty = cd;
            costOuts = await conn.ExecuteScalarAsync<int>($"""
                select count(*)::int from stock_entries s
                where s.company_id = @companyId and s.qty_out > 0 and s.posting_date between greatest(@dirty::date, @from::date) and @to::date{fStock}
                """, P(new { companyId, from, to, dirty = cd }));
        }
        var fxBook = false;
        DateTime? fxDirty = null;
        var fxStale = 0;
        if (r.Checks.HasFlag(EngineCheck.FxBook) && (await SystemExtraEndpoints.SettingsAsync(conn, companyId)).FxRateMode == "book")
        {
            fxBook = true;
            fxDirty = await conn.ExecuteScalarAsync<DateTime?>("select dirty_from::timestamp from fx_book_state where company_id = @companyId", p);
            if (fxDirty is { } fd && fd.Date <= to)
                fxStale = await conn.ExecuteScalarAsync<int>("""
                    select count(*)::int from vouchers v
                    join fx_book_dirty d on d.company_id = v.company_id and d.currency = trim(v.currency) and d.dirty_from is not null
                    where v.company_id = @companyId and v.currency <> 'VND' and v.posting_date between greatest(d.dirty_from, @from::date) and @to::date
                      and v.voucher_type <> all(@system)
                    """, new { companyId, from, to, system = VoucherTypes.All.Where(x => x.System).Select(x => x.Code).ToArray() });
        }
        var open = new List<DateTime>();
        if (r.Checks.HasFlag(EngineCheck.Periods))
            open = (await conn.QueryAsync<DateTime>("""
                select m::timestamp from companies c
                cross join lateral generate_series(date_trunc('month', greatest(@from::date, c.start_date)), date_trunc('month', @to::date), interval '1 month') m
                where c.id = @companyId
                  and not exists (select 1 from fiscal_periods f where f.company_id = c.id and f.year = extract(year from m) and f.month = extract(month from m) and f.is_locked)
                order by 1
                """, p)).ToList();
        var neg = (0, (string?)null);
        if (r.Checks.HasFlag(EngineCheck.NegativeStock))
            neg = await conn.QuerySingleAsync<(int, string?)>($"""
                select count(distinct item_id)::int, min(code || ' (' || wh || ': ' || trim_scale(q)::text || ')')
                from (select s.item_id, i.code, w.code as wh, sum(s.q) as q from (
                          select item_id, warehouse_id, quantity as q from item_openings where company_id = @companyId
                          union all
                          select item_id, warehouse_id, qty_in - qty_out from stock_entries where company_id = @companyId and posting_date <= @to::date) s
                      join items i on i.id = s.item_id join warehouses w on w.id = s.warehouse_id
                      where true{fStock}
                      group by s.item_id, i.code, w.code having sum(s.q) < 0) n
                """, P(p));
        // Khấu hao / phân bổ: tháng đã kết thúc (tính đến hôm nay) chưa có lần chạy ở Thực hiện cuối kỳ mà còn tài sản đang dùng, chưa trích hết đầu tháng.
        // Báo cáo có hao mòn luỹ kế (FromStart) xét từ tháng bắt đầu dùng phần mềm, còn lại chỉ các tháng trong kỳ.
        async Task<List<DateTime>?> Missing(EngineCheck flag, string job, string kind) => !r.Checks.HasFlag(flag) ? null : (await conn.QueryAsync<DateTime>("""
            select m::timestamp from companies c
            cross join lateral generate_series(date_trunc('month', case when @fromStart then c.start_date else greatest(@from::date, c.start_date) end),
                                               date_trunc('month', @to::date), interval '1 month') m
            where c.id = @companyId and (m + interval '1 month' - interval '1 day')::date <= @today::date
              and not exists (select 1 from period_jobs j where j.company_id = c.id and j.job = @job and j.year = extract(year from m) and j.month = extract(month from m))
              and exists (select 1 from fixed_assets a
                          where a.company_id = c.id and a.kind = @kind and a.start_date <= (m + interval '1 month' - interval '1 day')::date
                            and (a.disposal_date is null or a.disposal_date > m::date)
                            and a.original_cost > a.accumulated_opening + coalesce((select sum(d.amount) from depreciation_lines d
                                                                                   where d.asset_id = a.id and make_date(d.year, d.month, 1) < m::date), 0))
            order by 1
            """, new { companyId, from, to, today = TodoDigest.VnNow(DateTime.UtcNow).Date, job, kind, fromStart = r.Checks.HasFlag(EngineCheck.FromStart) })).ToList();
        var dep = await Missing(EngineCheck.Depreciation, "depreciation", "fixed");
        var alloc = await Missing(EngineCheck.Allocation, "allocation", "tool");
        // Tháng đã chạy nhưng số liệu đổi sau đó (cùng cách so của màn Thực hiện cuối kỳ), cùng phạm vi tháng như trên.
        var scopeFrom = r.Checks.HasFlag(EngineCheck.FromStart) && (r.Checks & (EngineCheck.Depreciation | EngineCheck.Allocation)) != 0
            ? await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId }) : from;
        async Task<List<DateTime>?> Stale(EngineCheck flag, string job)
            => pe is null || !r.Checks.HasFlag(flag) ? null : await pe.StaleMonthsAsync(conn, companyId, job, scopeFrom, to);
        var depStale = await Stale(EngineCheck.Depreciation, "depreciation");
        var allocStale = await Stale(EngineCheck.Allocation, "allocation");
        // Đối chiếu sổ cái — cùng truy vấn với kiểm tra khoá sổ.
        var stockGaps = r.Checks.HasFlag(EngineCheck.StockGl) ? await PeriodCloseCheckEndpoints.StockGapsAsync(conn, companyId, to) : null;
        var partnerGaps = r.Checks.HasFlag(EngineCheck.PartnerGl)
            ? (await PeriodCloseCheckEndpoints.PartnerMissingAsync(conn, companyId, from, to)).Select(x => new EnginePartnerGap(x.Account, x.Count, x.Amount)).ToList() : null;
        var assetGaps = r.Checks.HasFlag(EngineCheck.AssetGl) ? await AssetExtraEndpoints.GlGapsAsync(conn, companyId, to) : null;
        // Doanh thu: toàn đơn vị theo ngày chứng từ — có điều kiện lọc thì bỏ (sổ cái không tách được theo mặt hàng / kho).
        EngineRevenueGap? revenue = null;
        if (r.Checks.HasFlag(EngineCheck.RevenueGl) && fParams.Count == 0)
        {
            var x = await conn.QuerySingleAsync<(decimal Report, decimal L511, decimal L521)>("""
                select (select coalesce(sum(case when v.voucher_type = 'TL' then -t.net_vnd else t.net_vnd end), 0) from trade_lines t join vouchers v on v.id = t.voucher_id
                        where v.company_id = @companyId and v.voucher_type in ('HD', 'TL') and v.status = 'posted' and v.voucher_date between @from::date and @to::date),
                       (select coalesce(sum(credit - debit), 0) from ledger_entries
                        where company_id = @companyId and account like '511%' and voucher_type <> 'KC' and voucher_date between @from::date and @to::date),
                       (select coalesce(sum(debit - credit), 0) from ledger_entries
                        where company_id = @companyId and account like '521%' and voucher_type <> 'KC' and voucher_date between @from::date and @to::date)
                """, p);
            revenue = new(x.Report, x.L511, x.L521);
        }
        return new(from, to, draft, drafts.Item1, drafts.Item2, costDirty, costOuts, fxBook, fxDirty, fxStale, open, neg.Item1, neg.Item2, dep, alloc,
            depStale, allocStale, stockGaps, partnerGaps, fParams.Count > 0, assetGaps, revenue);
    }

    public sealed record PrefsInput(string? Code, string?[]? Hidden, string?[]? Order);

    // Dapper không dựng record có tham số mảng — đọc qua lớp có thuộc tính.
    private sealed class PrefsRow
    {
        public string[] Hidden { get; set; } = [];
        public string[] Order { get; set; } = [];
    }

    private static async Task<(EngineReport Report, CustomReportLayout? Layout)> PrefsReportAsync(System.Data.IDbConnection conn, HttpContext ctx, string? code)
    {
        if (CustomReportRules.IdOf(code?.Trim()) is { } id)
        {
            var x = await CustomReportEndpoints.LoadAsync(conn, ctx, id);
            return (x.Report, x.Layout);
        }
        return (ReportEngineSources.Find(code?.Trim() ?? "") ?? throw new ErpException("Không có báo cáo phân tích này.", 404), null);
    }

    private static async Task<JsonElement> ReadBody(HttpContext ctx)
    {
        try
        {
            using var doc = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.Clone() : throw new ErpException("Yêu cầu xuất không hợp lệ.");
        }
        catch (JsonException) { throw new ErpException("Yêu cầu xuất không hợp lệ."); }
    }

    /// <summary>Kết quả một lần chạy báo cáo (đã kiểm tham số, ghép kỳ so sánh, dựng dòng).</summary>
    public sealed record EngineRun(EngineRequest Q, EngineDim? G1, EngineDim? G2, bool Detail, EngineOrder Order, EngineCompare? Cmp, List<EngineRow> Rows, bool Truncated);

    /// <summary>Đọc tham số (from, to, group1, group2, detail, total, draft, sort, desc, top, compare, cmp_measure, cmp_from, cmp_to, f_&lt;lọc&gt;) từ nguồn bất kỳ.</summary>
    public static EngineRequest ParseRequest(EngineReport r, Func<string, string?> arg)
    {
        static string? S(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        DateTime D(string k) => DateTime.TryParse(arg(k), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d)
            ? d.Date : throw new ErpException(k == "from" ? "Chọn từ ngày." : "Chọn đến ngày.");
        DateTime? Dn(string k) => S(arg(k)) is { } v
            ? DateTime.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? d.Date
                : throw new ErpException("Ngày của kỳ so sánh không hợp lệ.")
            : null;
        bool? B(string k) => S(arg(k)) is { } v ? bool.TryParse(v, out var b) ? b : throw new ErpException($"Tham số {k} không hợp lệ.") : null;
        int? I(string k) => S(arg(k)) is { } v ? int.TryParse(v, out var n) ? n : throw new ErpException($"Tham số {k} không hợp lệ.") : null;
        return new EngineRequest(D("from"), D("to"), S(arg("group1")), S(arg("group2")), B("detail") ?? false, B("total") ?? true, B("draft") ?? false,
            r.Filters.ToDictionary(f => f.Code, f => arg("f_" + f.Code)), S(arg("sort")), B("desc") ?? true, I("top"), S(arg("compare")), S(arg("cmp_measure")),
            Dn("cmp_from"), Dn("cmp_to"));
    }

    /// <summary>Tham số chạy trong thân yêu cầu xuất ({ query: {...} }) — đọc như query string của /run.</summary>
    public static Func<string, string?> BodyArgs(JsonElement body)
    {
        var query = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("query", out var qe) && qe.ValueKind == JsonValueKind.Object ? qe : default;
        return k => query.ValueKind == JsonValueKind.Object && query.TryGetProperty(k, out var v)
            ? v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Null or JsonValueKind.Undefined => null, _ => v.GetRawText() } : null;
    }

    /// <summary>Kiểm tham số chạy (không đọc dữ liệu) — dùng trước khi đưa việc xuất vào hàng chờ.</summary>
    public static void ValidateArgs(EngineReport r, Func<string, string?> arg)
    {
        var q = ParseRequest(r, arg);
        ReportEngineRules.Validate(r, q);
        ReportEngineRules.FilterValues(r, q);
        ReportEngineRules.Order(r, q);
        ReportEngineRules.Compare(r, q);
    }

    public sealed record ExportFile(byte[] Bytes, string FileName, int Rows, string Ext = "xlsx");

    /// <summary>
    /// PDF nhiều tệp (199, chỉ xuất nền): chạy như Excel (giới hạn Excel.MaxRows), chia dòng thành từng phần ReportExport:PdfRowsPerFile dòng (tối đa PdfMaxFiles tệp),
    /// mỗi phần một tệp PDF đủ tiêu đề + "Phần i / n (dòng a – b / tổng)"; một phần → tệp .pdf, nhiều phần → zip các tệp PDF.
    /// </summary>
    public static async Task<ExportFile> ExportPdfAsync(Db db, EngineReport r, int companyId, JsonElement body, ReportExportOptions o, CancellationToken ct,
        string? stamp = null)
    {
        string? Text(string k, int max)
        {
            if (!body.TryGetProperty(k, out var v) || v.ValueKind != JsonValueKind.String) return null;
            var t = v.GetString()!.Trim();
            return t.Length > max ? t[..max] : t;
        }
        var x = await ExecuteAsync(companyId, db, r, BodyArgs(body), Excel.MaxRows);
        if (x.Truncated || x.Rows.Count > Excel.MaxRows)
            throw new ErpException($"Kết quả quá {Excel.MaxRows:N0} dòng — không xuất được PDF. Thu hẹp điều kiện, hoặc cộng nhóm và bỏ dòng chi tiết.");
        var parts = ReportExportRules.Parts(x.Rows.Count, o.PdfRowsPerFile);
        if (parts.Count > o.PdfMaxFiles)
            throw new ErpException($"Kết quả {x.Rows.Count:N0} dòng cần {parts.Count} tệp PDF — vượt {o.PdfMaxFiles} tệp (ReportExport:PdfMaxFiles). Thu hẹp điều kiện hoặc dùng Excel / CSV.");
        var title = Text("title", 200) is { Length: > 0 } tt ? tt : r.Title.ToUpperInvariant();
        var subtitle = Text("subtitle", 500);
        using var req = ReportEngineExport.Request(r, x, BodyColumns(body), title, subtitle, Text("label_title", 200), Text("file_name", 150));
        string company;
        await using (var conn = await db.OpenAsync(ct))
            company = await conn.ExecuteScalarAsync<string?>("select name from companies where id = @id", new { id = companyId }) ?? "";
        var now = TodoDigest.VnNow(DateTime.UtcNow);
        XlsxRequest Part(int i) => parts.Count == 1 ? req.Request : req.Request with
        {
            Subtitle = ReportExportRules.PartSubtitle(subtitle, i, parts.Count, parts[i].Start, parts[i].Count, x.Rows.Count),
            Rows = req.Request.Rows.GetRange(parts[i].Start, parts[i].Count),
        };
        if (parts.Count == 1) return new(Pdf.WriteTable(Part(0), company, now, stamp), req.FileName, x.Rows.Count, "pdf");
        using var ms = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
            for (var i = 0; i < parts.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var bytes = Pdf.WriteTable(Part(i), company, now, stamp);
                await using var es = zip.CreateEntry(ReportExportRules.PartName(req.FileName, i, parts.Count) + ".pdf", System.IO.Compression.CompressionLevel.Fastest).Open();
                await es.WriteAsync(bytes, ct);
            }
        return new(ms.ToArray(), req.FileName, x.Rows.Count, "zip");
    }

    private static List<string> BodyColumns(JsonElement body) => body.TryGetProperty("columns", out var ce) && ce.ValueKind == JsonValueKind.Array
        ? ce.EnumerateArray().Select(c => c.ValueKind == JsonValueKind.String ? c.GetString() ?? "" : "").ToList() : [];

    /// <summary>
    /// CSV (198, chỉ xuất nền): liệt kê từng dòng → đọc luồng tới ReportExport:CsvMaxRows dòng; có cộng nhóm / so sánh / sắp theo chỉ tiêu → bảng như Excel
    /// (giới hạn Excel.MaxRows). Ghi ra tệp tạm, lớn hơn ReportExport:CsvZipAboveMB thì nén zip.
    /// </summary>
    public static async Task<ExportFile> ExportCsvAsync(Db db, EngineReport r, int companyId, JsonElement body, ReportExportOptions o, CancellationToken ct)
    {
        var arg = BodyArgs(body);
        var q = ParseRequest(r, arg);
        var (g1, _, _) = ReportEngineRules.Validate(r, q);
        var fv = ReportEngineRules.FilterValues(r, q);
        var order = ReportEngineRules.Order(r, q);
        var cmp = ReportEngineRules.Compare(r, q);
        var codes = BodyColumns(body);
        string? Text(string k) => body.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var name = ReportExportRules.FileName(Text("file_name"), r.Title);
        var style = ReportEngineCsv.CsvStyle.Parse(Text("csv_style"));
        var tmp = Path.Combine(Path.GetTempPath(), $"erp-export-{Guid.NewGuid():N}.csv");
        try
        {
            int n;
            await using (var w = ReportEngineCsv.Writer(tmp))
            {
                if (ReportEngineCsv.Streamable(r, g1, cmp, order))
                {
                    await using var conn = await db.OpenAsync(ct);
                    n = await ReportEngineCsv.StreamFlatAsync(conn, w, r, companyId, q, fv, codes, o.CsvMaxRows, ct, style);
                }
                else
                {
                    var x = await ExecuteAsync(companyId, db, r, arg, Excel.MaxRows);
                    if (x.Truncated || x.Rows.Count > Excel.MaxRows)
                        throw new ErpException($"Kết quả quá {Excel.MaxRows:N0} dòng. CSV không giới hạn dòng khi liệt kê từng dòng (không cộng nhóm, không so sánh kỳ, "
                            + "không sắp theo chỉ tiêu); có cộng nhóm thì giới hạn như Excel — thu hẹp điều kiện.");
                    using var req = ReportEngineExport.Request(r, x, codes, r.Title.ToUpperInvariant(), null, Text("label_title"), name);
                    ReportEngineCsv.WriteTable(w, req.Request, x.Rows, x.G1 is not null, style);
                    n = x.Rows.Count;
                }
            }
            var (bytes, ext) = ReportEngineCsv.Pack(tmp, name, o.CsvZipAboveMb);
            return new(bytes, name, n, ext);
        }
        finally
        {
            try { File.Delete(tmp); } catch (IOException) { }
        }
    }

    /// <summary>
    /// Chạy lại báo cáo với giới hạn của Excel (500.000 dòng) và ghi tệp — dùng chung cho xuất ngay và xuất nền.
    /// Thân: { query: {tham số như /run}, columns: [mã cột theo thứ tự hiện], title, subtitle, label_title, file_name }.
    /// </summary>
    public static async Task<ExportFile> ExportAsync(Db db, EngineReport r, int companyId, JsonElement body, string? stamp = null)
    {
        string? Text(string k, int max)
        {
            if (!body.TryGetProperty(k, out var v) || v.ValueKind != JsonValueKind.String) return null;
            var t = v.GetString()!.Trim();
            return t.Length > max ? t[..max] : t;
        }
        var codes = BodyColumns(body);
        var x = await ExecuteAsync(companyId, db, r, BodyArgs(body), Excel.MaxRows);
        if (x.Truncated || x.Rows.Count > Excel.MaxRows)
            throw new ErpException($"Kết quả quá {Excel.MaxRows:N0} dòng — không xuất được Excel. Thu hẹp điều kiện, hoặc cộng nhóm và bỏ dòng chi tiết.");
        var title = Text("title", 200) is { Length: > 0 } tt ? tt : r.Title.ToUpperInvariant();
        using var req = ReportEngineExport.Request(r, x, codes, title, Text("subtitle", 500), Text("label_title", 200), Text("file_name", 150));
        await using var conn = await db.OpenAsync();
        var company = await conn.ExecuteScalarAsync<string?>("select name from companies where id = @id", new { id = companyId });
        return new(Excel.Write(req.Request, company, stamp), req.FileName, x.Rows.Count);
    }

    public static async Task<EngineRun> ExecuteAsync(int companyId, Db db, EngineReport r, Func<string, string?> arg, int maxRows)
    {
        var q = ParseRequest(r, arg);
        var (g1, g2, det) = ReportEngineRules.Validate(r, q);
        var fv = ReportEngineRules.FilterValues(r, q);
        var order = ReportEngineRules.Order(r, q);
        var cmp = ReportEngineRules.Compare(r, q);
        await using var conn = await db.OpenAsync();
        async Task<(List<EngineLeaf>, bool)> Load(DateTime from, DateTime to) => r.Loader is null
            ? await RunSql(conn, r, companyId, q with { From = from, To = to }, fv, g1, g2, det, maxRows)
            : RunLoaded(r, await r.Loader(new(conn, companyId, from, to, q.Draft, fv)), g1, g2, det, maxRows);
        var (leaves, truncated) = await Load(q.From, q.To);
        if (cmp is not null)
        {
            var (prev, t2) = await Load(cmp.From, cmp.To);
            // Cộng nhóm theo tháng: dời tháng của kỳ so sánh để ghép đúng tháng tương ứng (Validate đã bảo đảm có số tháng chênh).
            if (g1?.Time == true || g2?.Time == true) prev = ReportEngineRules.ShiftMonths(prev, g1?.Time == true, g2?.Time == true, cmp.MonthShift!.Value);
            leaves = ReportEngineRules.Merge(leaves, prev);
            truncated |= t2;
        }
        return new(q, g1, g2, det, order, cmp, ReportEngineRules.Build(r, leaves, g1 is not null, g2 is not null, det, q.Total, order, cmp), truncated);
    }

    private static (List<EngineLeaf>, bool) RunLoaded(EngineReport r, List<Dictionary<string, object?>> data, EngineDim? g1, EngineDim? g2, bool detail,
        int maxRows)
    {
        var leaves = ReportEngineRules.Aggregate(r, data, g1, g2, detail);
        return leaves.Count > maxRows ? (leaves.Take(maxRows).ToList(), true) : (leaves, false);
    }

    /// <summary>Câu lệnh chạy: (nguồn) b + lọc → GROUP BY chiều (tổng hợp) hoặc từng dòng (chi tiết), sắp theo khoá nhóm, giới hạn MaxRows + 1.</summary>
    public static string BuildSql(EngineReport r, IReadOnlyDictionary<string, object?> fv, EngineDim? g1, EngineDim? g2, bool detail,
        int maxRows = ReportEngineRules.MaxRows)
    {
        var where = new List<string>();
        foreach (var f in r.Filters)
        {
            if (fv.GetValueOrDefault(f.Code) is null) continue;
            where.Add(f.Kind == "account" ? $"b.{f.Column} like @f_{f.Code} || '%'" : $"b.{f.Column} = @f_{f.Code}");
        }
        var sums = r.Measures.Where(m => m.Sum is not null).ToList();
        var k1 = g1?.Key ?? "null::text";
        var k2 = g2?.Key ?? "null::text";
        string Label(EngineDim? d) => d is null ? "null::text" : detail ? $"coalesce({d.Text}, {Lit(d.Empty)})" : $"coalesce(max({d.Text}), {Lit(d.Empty)})";
        var sb = new StringBuilder("select ");
        sb.Append($"({k1})::text as k1, {Label(g1)} as l1, ({k2})::text as k2, {Label(g2)} as l2");
        foreach (var m in sums) sb.Append(detail ? $", coalesce({m.Sum}, 0)::numeric as m_{m.Code}" : $", coalesce(sum({m.Sum}), 0)::numeric as m_{m.Code}");
        if (detail) foreach (var c in r.Detail) sb.Append($", {c.Expr} as c_{c.Code}");
        sb.Append("\nfrom (\n").Append(r.Sql).Append("\n) b");
        if (where.Count > 0) sb.Append("\nwhere ").Append(string.Join(" and ", where));
        if (!detail) sb.Append("\ngroup by 1, 3");
        sb.Append("\norder by 1 nulls last, 3 nulls last");
        if (detail && r.DetailOrder.Length > 0) sb.Append(", ").Append(r.DetailOrder);
        sb.Append($"\nlimit {maxRows + 1}");
        return sb.ToString();
    }

    private static async Task<(List<EngineLeaf>, bool)> RunSql(System.Data.IDbConnection conn, EngineReport r, int companyId, EngineRequest q,
        IReadOnlyDictionary<string, object?> fv, EngineDim? g1, EngineDim? g2, bool detail, int maxRows)
    {
        var p = new DynamicParameters(new { companyId, from = q.From, to = q.To, draft = q.Draft });
        foreach (var (k, v) in fv) p.Add("f_" + k, v);
        var data = (await conn.QueryAsync(BuildSql(r, fv, g1, g2, detail, maxRows), p, commandTimeout: 300)).Cast<IDictionary<string, object?>>().ToList();
        var truncated = data.Count > maxRows;
        if (truncated) data.RemoveAt(data.Count - 1);
        var sums = r.Measures.Where(m => m.Sum is not null).ToList();
        var leaves = data.Select(d => new EngineLeaf(
            d["k1"] as string, d["l1"] as string, d["k2"] as string, d["l2"] as string,
            sums.ToDictionary(m => m.Code, m => d["m_" + m.Code] is { } v ? Convert.ToDecimal(v) : 0m),
            detail ? r.Detail.ToDictionary(c => c.Code, c => d["c_" + c.Code]) : null)).ToList();
        return (leaves, truncated);
    }
}
