using System.Data;
using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record PeriodJobInput(string Job, int Year, int Month);

/// <summary>Đợt 3: thực hiện cuối kỳ, giá thành, tài sản cố định / công cụ dụng cụ.</summary>
public static class PeriodEndEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        MapPeriodEnd(api.MapGroup("/period-end").RequireAuthorization().CompanyScope());
        MapCosting(api.MapGroup("/costing").RequireAuthorization().CompanyScope());
        MapAssets(api.MapGroup("/assets").RequireAuthorization().CompanyScope());
    }

    private static void MapPeriodEnd(RouteGroupBuilder g)
    {
        g.MapGet("/status", (HttpContext ctx, PeriodEndService s, int year, int month)
            => s.StatusAsync(ctx.CompanyId(), year, month)).RequirePerm(Perm.VoucherView);

        g.MapGet("/preview", async (HttpContext ctx, PeriodEndService s, string job, int year, int month) =>
        {
            var p = await s.PreviewAsync(ctx.CompanyId(), job, year, month);
            return Results.Ok(new { lines = p.Lines, total = p.Total, notes = p.Notes });
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/run", (HttpContext ctx, PeriodEndService s, PeriodJobInput input)
            => s.RunAsync(ctx.CompanyId(), ctx.UserId(), input.Job, input.Year, input.Month)).RequirePerm(Perm.VoucherPost);

        g.MapPost("/undo", async (HttpContext ctx, PeriodEndService s, PeriodJobInput input) =>
        {
            await s.UndoAsync(ctx.CompanyId(), ctx.UserId(), input.Job, input.Year, input.Month);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);
    }

    private static void MapCosting(RouteGroupBuilder g)
    {
        g.MapGet("", (HttpContext ctx, PeriodEndService s, int year, int month)
            => s.CostingInfoAsync(ctx.CompanyId(), year, month)).RequirePerm(Perm.VoucherView);

        g.MapPost("/preview", (HttpContext ctx, PeriodEndService s, CostingInput input)
            => s.PreviewCostingAsync(ctx.CompanyId(), input)).RequirePerm(Perm.VoucherView);

        g.MapPost("/run", (HttpContext ctx, PeriodEndService s, CostingInput input)
            => s.RunCostingAsync(ctx.CompanyId(), ctx.UserId(), input)).RequirePerm(Perm.VoucherPost);

        g.MapDelete("", async (HttpContext ctx, PeriodEndService s, int year, int month) =>
        {
            await s.UndoAsync(ctx.CompanyId(), ctx.UserId(), "costing", year, month);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);
    }

    // ================================================================ tài sản

    internal static IReadOnlyList<FieldSpec> AssetFields => AssetSpec.Fields;

    private static readonly CrudSpec AssetSpec = new("/assets", "fixed_assets", "tài sản",
    [
        new("kind", "Loại", Required: true, MaxLength: 10),
        new("code", "Mã tài sản", Required: true, MaxLength: 40),
        new("name", "Tên tài sản", Required: true, MaxLength: 300),
        new("category", "Nhóm", MaxLength: 150),
        new("asset_account", "TK nguyên giá", Required: true, MaxLength: 20),
        new("dep_account", "TK hao mòn", MaxLength: 20),
        new("expense_account", "TK chi phí", Required: true, MaxLength: 20),
        new("department", "Bộ phận sử dụng", MaxLength: 150),
        new("job_id", "Vụ việc", FieldType.Int),
        new("original_cost", "Nguyên giá", FieldType.Decimal, Required: true),
        new("start_date", "Ngày bắt đầu tính", FieldType.Date, Required: true),
        new("months", "Số tháng", FieldType.Int, Required: true),
        new("accumulated_opening", "Đã khấu hao trước", FieldType.Decimal),
        new("disposal_date", "Ngày ghi giảm", FieldType.Date),
        new("prorate_by_day", "Tính theo ngày", FieldType.Bool),
        new("note", "Ghi chú", MaxLength: 1000),
        new("quantity", "Số lượng", FieldType.Decimal),
        new("unit", "Đơn vị tính", MaxLength: 30),
    ], "");

    private static void MapAssets(RouteGroupBuilder g)
    {
        g.MapGet("", async (HttpContext ctx, Db db, string? kind, DateTime? date) =>
        {
            var companyId = ctx.CompanyId();
            var d = (date ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync("""
                select a.id, a.kind, a.code, a.name, a.category, a.asset_account, a.dep_account, a.expense_account, a.department,
                       a.job_id, j.code as job_code, a.original_cost, a.start_date::timestamp as start_date, a.months,
                       a.accumulated_opening, a.disposal_date::timestamp as disposal_date, a.note, a.prorate_by_day,
                       a.increase_voucher_id, iv.voucher_no as increase_voucher_no, a.disposal_voucher_id, dv.voucher_no as disposal_voucher_no,
                       coalesce(round((rv.new_cost - rv.new_accumulated) / rv.remaining_months, 0), round(a.original_cost / a.months, 0)) as monthly,
                       a.accumulated_opening + coalesce(x.amount, 0) + coalesce(ra.adj, 0) as accumulated,
                       a.original_cost - a.accumulated_opening - coalesce(x.amount, 0) - coalesce(ra.adj, 0) as residual,
                       a.increase_linked, rv.month::timestamp as revalued_month, tr.month::timestamp as transferred_month,
                       a.quantity, a.unit, a.split_from_id, sp.code as split_from_code, a.split_date::timestamp as split_date,
                       (select count(*)::int from fixed_assets c where c.split_from_id = a.id) as split_count,
                       cv.month::timestamp as converted_month, cv.conversion_date::timestamp as converted_date, cv.old_asset_account as lease_account,
                       cvv.voucher_no as converted_voucher_no, cv.voucher_id as converted_voucher_id,
                       coalesce(x.months, 0) as months_run, x.last_period,
                       (select count(*) from depreciation_lines dl where dl.asset_id = a.id) as line_count,
                       (select count(*) from attachments f where f.asset_id = a.id)::int as file_count
                from fixed_assets a
                left join jobs j on j.id = a.job_id
                left join vouchers iv on iv.id = a.increase_voucher_id
                left join vouchers dv on dv.id = a.disposal_voucher_id
                left join fixed_assets sp on sp.id = a.split_from_id
                left join lateral (select * from asset_conversions c where c.asset_id = a.id order by c.month desc, c.id desc limit 1) cv on true
                left join vouchers cvv on cvv.id = cv.voucher_id
                left join lateral (select * from asset_revaluations r where r.asset_id = a.id order by r.month desc, r.id desc limit 1) rv on true
                left join lateral (select sum(r.new_accumulated - r.book_accumulated) as adj from asset_revaluations r
                                   where r.asset_id = a.id and r.month <= @d::date) ra on true
                left join lateral (select t.month from asset_transfers t where t.asset_id = a.id order by t.month desc limit 1) tr on true
                left join lateral (
                    select sum(dl.amount) as amount, count(*)::int as months,
                           to_char(max(make_date(dl.year, dl.month, 1)), 'MM/YYYY') as last_period
                    from depreciation_lines dl
                    where dl.asset_id = a.id and make_date(dl.year, dl.month, 1) <= @d::date
                ) x on true
                where a.company_id = @companyId and (@kind::text is null or a.kind = @kind)
                order by a.kind, a.code
                """, new { companyId, kind, d });
            return Results.Ok(rows);
        }).RequirePerm(Perm.CatView);

        g.MapPost("", async (HttpContext ctx, Db db, JsonElement body) =>
        {
            var companyId = ctx.CompanyId();
            var v = SimpleCrud.Read(AssetSpec, body);
            await using var conn = await db.OpenAsync();
            await ValidateAsset(conn, companyId, v, null);
            var cols = v.Keys.ToList();
            var p = new DynamicParameters(v);
            p.Add("company_id", companyId);
            var id = await conn.ExecuteScalarAsync<int>(
                $"insert into fixed_assets(company_id, {string.Join(", ", cols)}) values (@company_id, {string.Join(", ", cols.Select(c => "@" + c))}) returning id", p);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "create", "fixed_assets", id, (string)v["code"]!);
            return Results.Ok(new { id });
        }).RequirePerm(Perm.CatEdit);

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, JsonElement body) =>
        {
            var companyId = ctx.CompanyId();
            var v = SimpleCrud.Read(AssetSpec, body);
            await using var conn = await db.OpenAsync();
            await ValidateAsset(conn, companyId, v, id);
            await EnsureHistoryFieldsKept(conn, id, v);
            var p = new DynamicParameters(v);
            p.Add("company_id", companyId);
            p.Add("id", id);
            var n = await conn.ExecuteAsync(
                $"update fixed_assets set {string.Join(", ", v.Keys.Select(c => $"{c} = @{c}"))} where id = @id and company_id = @company_id", p);
            if (n == 0) throw new ErpException("Không tìm thấy tài sản.", 404);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", "fixed_assets", id, (string)v["code"]!);
            return Results.Ok(new { id });
        }).RequirePerm(Perm.CatEdit);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await OwnRecord.EnsureAsync(conn, null, "fixed_assets", id, companyId, "Không tìm thấy tài sản.");
            var split = await conn.QuerySingleOrDefaultAsync<(int? From, string? Child)>(
                "select split_from_id, (select code from fixed_assets c where c.split_from_id = a.id order by c.id limit 1) from fixed_assets a where id = @id",
                new { id });
            if (split.From is not null) throw new ErpException("CCDC tách từ CCDC khác: dùng Huỷ tách để gộp lại (không xoá).", 409);
            if (split.Child is not null) throw new ErpException($"Đã tách CCDC {split.Child} từ tài sản này: huỷ tách trước khi xoá.", 409);
            if (await conn.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from fixed_assets where id = @id and (increase_voucher_id is not null or disposal_voucher_id is not null)) or exists(select 1 from asset_revaluations where asset_id = @id)", new { id }))
                throw new ErpException("Tài sản đã có chứng từ ghi tăng / ghi giảm / đánh giá lại: huỷ các chứng từ đó trước khi xoá.", 409);
            if (await conn.ExecuteScalarAsync<string?>("""
                    select coalesce((select 'lệnh bảo trì ' || order_no from maintenance_orders where asset_id = @id order by id limit 1),
                                    (select 'kế hoạch bảo trì ' || code from maintenance_plans where asset_id = @id order by id limit 1),
                                    (select 'chỉ số sử dụng' from asset_meter_readings where asset_id = @id limit 1))
                    """, new { id }) is { } used)
                throw new ErpException($"Tài sản đã có {used}: xoá ở màn Bảo trì thiết bị trước, hoặc nhập Ngày ghi giảm thay vì xoá.", 409);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from depreciation_lines where asset_id = @id)", new { id }))
                throw new ErpException("Tài sản đã được trích khấu hao/phân bổ: huỷ các tháng đã chạy trước, hoặc nhập Ngày ghi giảm thay vì xoá.", 409);
            var n = await conn.ExecuteAsync("delete from fixed_assets where id = @id and company_id = @companyId", new { id, companyId });
            if (n == 0) throw new ErpException("Không tìm thấy tài sản.", 404);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "fixed_assets", id);
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        g.MapPost("/{id:int}/increase", async (HttpContext ctx, AssetService s, int id, AssetIncreaseInput input)
            => Results.Ok(new { voucher_id = await s.IncreaseAsync(ctx.CompanyId(), ctx.UserId(), id, input) })).RequirePerm(Perm.VoucherPost);
        g.MapDelete("/{id:int}/increase", async (HttpContext ctx, AssetService s, int id) =>
        {
            await s.UndoIncreaseAsync(ctx.CompanyId(), ctx.UserId(), id);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);
        g.MapGet("/{id:int}/increase-sources", async (HttpContext ctx, AssetService s, int id)
            => Results.Ok(await s.IncreaseSourcesAsync(ctx.CompanyId(), id))).RequirePerm(Perm.VoucherView);
        g.MapPost("/{id:int}/increase-link", async (HttpContext ctx, AssetService s, int id, AssetLinkInput input) =>
        {
            await s.LinkIncreaseAsync(ctx.CompanyId(), ctx.UserId(), id, input);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);
        g.MapGet("/{id:int}/history", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from fixed_assets where id = @id and company_id = @c)", new { id, c = ctx.CompanyId() }))
                throw new ErpException("Không tìm thấy tài sản.", 404);
            var revaluations = await conn.QueryAsync("""
                select r.id, r.month::timestamp as month, r.voucher_date::timestamp as voucher_date, r.old_cost, r.book_accumulated,
                       r.new_cost, r.new_accumulated, r.remaining_months, r.reason, r.voucher_id, v.voucher_no, r.split_asset_id, s.code as split_code
                from asset_revaluations r left join vouchers v on v.id = r.voucher_id left join fixed_assets s on s.id = r.split_asset_id
                where r.asset_id = @id order by r.month, r.id
                """, new { id });
            var splits = await conn.QueryAsync("""
                select c.id, c.code, c.quantity, c.unit, c.split_date::timestamp as split_date, c.department, c.original_cost,
                       c.disposal_date::timestamp as disposal_date
                from fixed_assets c where c.split_from_id = @id order by c.split_date, c.id
                """, new { id });
            var transfers = await conn.QueryAsync("""
                select t.id, t.month::timestamp as month, t.transfer_date::timestamp as transfer_date, t.old_department, t.old_expense_account,
                       oj.code as old_job_code, t.new_department, t.new_expense_account, nj.code as new_job_code, t.reason
                from asset_transfers t left join jobs oj on oj.id = t.old_job_id left join jobs nj on nj.id = t.new_job_id
                where t.asset_id = @id order by t.month
                """, new { id });
            return Results.Ok(new { revaluations, transfers, splits });
        }).RequirePerm(Perm.CatView);
        g.MapPost("/{id:int}/revalue", async (HttpContext ctx, AssetService s, int id, AssetRevalueInput input)
            => Results.Ok(new { voucher_id = await s.RevalueAsync(ctx.CompanyId(), ctx.UserId(), id, input) })).RequirePerm(Perm.VoucherPost);
        g.MapPost("/{id:int}/adjust", async (HttpContext ctx, AssetService s, int id, AssetAdjustInput input) =>
        {
            await s.AdjustToolAsync(ctx.CompanyId(), ctx.UserId(), id, input);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);
        g.MapDelete("/{id:int}/revalue", async (HttpContext ctx, AssetService s, int id) =>
        {
            await s.UndoRevalueAsync(ctx.CompanyId(), ctx.UserId(), id);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);
        g.MapPost("/{id:int}/transfer", async (HttpContext ctx, AssetService s, int id, AssetTransferInput input)
            => Results.Ok(new { split_id = await s.TransferAsync(ctx.CompanyId(), ctx.UserId(), id, input) })).RequirePerm(Perm.VoucherPost);
        g.MapPost("/{id:int}/convert-lease", async (HttpContext ctx, AssetService s, int id, AssetLeaseConversionInput input)
            => Results.Ok(new { voucher_id = await s.ConvertLeaseAsync(ctx.CompanyId(), ctx.UserId(), id, input) })).RequirePerm(Perm.VoucherPost);
        g.MapDelete("/{id:int}/convert-lease", async (HttpContext ctx, AssetService s, int id) =>
        {
            await s.UndoConvertLeaseAsync(ctx.CompanyId(), ctx.UserId(), id);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);
        // Huỷ tách CCDC (id = CCDC tách): gộp lại vào CCDC gốc, huỷ cả ghi giảm của phần tách nếu có.
        g.MapDelete("/{id:int}/split", async (HttpContext ctx, AssetService s, int id) =>
        {
            await s.UndoSplitAsync(ctx.CompanyId(), ctx.UserId(), id);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);
        g.MapDelete("/{id:int}/transfer", async (HttpContext ctx, AssetService s, int id) =>
        {
            await s.UndoTransferAsync(ctx.CompanyId(), ctx.UserId(), id);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);
        g.MapPost("/{id:int}/disposal/preview", async (HttpContext ctx, AssetService s, int id, AssetDisposalInput input) =>
        {
            var p = await s.PreviewDisposalAsync(ctx.CompanyId(), id, input);
            return Results.Ok(new { lines = p.Lines, accumulated = p.Accumulated, residual = p.Residual, last_month = p.LastMonth, notes = p.Notes });
        }).RequirePerm(Perm.VoucherView);
        g.MapPost("/{id:int}/disposal", async (HttpContext ctx, AssetService s, int id, AssetDisposalInput input)
            => Results.Ok(new { voucher_id = await s.DisposeAsync(ctx.CompanyId(), ctx.UserId(), id, input) })).RequirePerm(Perm.VoucherPost);
        g.MapDelete("/{id:int}/disposal", async (HttpContext ctx, AssetService s, int id) =>
        {
            await s.UndoDisposalAsync(ctx.CompanyId(), ctx.UserId(), id);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        // Bảng tính khấu hao/phân bổ cả năm: tháng đã chạy lấy số thực tế, tháng chưa chạy là dự kiến.
        g.MapGet("/schedule", async (HttpContext ctx, Db db, string kind, int year) =>
        {
            var companyId = ctx.CompanyId();
            if (kind is not ("fixed" or "tool")) throw new ErpException("Loại tài sản không hợp lệ.");
            await using var conn = await db.OpenAsync();
            var assets = (await conn.QueryAsync<ScheduleAsset>("""
                select a.id as "Id", a.code as "Code", a.name as "Name", a.department as "Department", a.expense_account as "ExpenseAccount",
                       a.original_cost as "Cost", a.months as "Months", a.start_date::timestamp as "StartDate",
                       a.disposal_date::timestamp as "DisposalDate", a.prorate_by_day as "ByDay",
                       a.accumulated_opening + coalesce((select sum(amount) from depreciation_lines d where d.asset_id = a.id and d.year < @year), 0) as "AccumulatedBefore"
                from fixed_assets a where a.company_id = @companyId and a.kind = @kind order by a.code
                """, new { companyId, kind, year })).ToList();
            var actual = (await conn.QueryAsync<(int AssetId, int Month, decimal Amount)>("""
                select d.asset_id, d.month, d.amount from depreciation_lines d join fixed_assets a on a.id = d.asset_id
                where a.company_id = @companyId and a.kind = @kind and d.year = @year
                """, new { companyId, kind, year })).ToDictionary(x => (x.AssetId, x.Month), x => x.Amount);

            var revs = await AssetService.Revaluations(conn, null, assets.Select(a => a.Id).ToArray());
            var rows = assets.Select(a =>
            {
                var ar = revs[a.Id].ToList();
                var acc = a.AccumulatedBefore;
                var months = new List<object>();
                for (var m = 1; m <= 12; m++)
                {
                    decimal amount; bool done;
                    if (actual.TryGetValue((a.Id, m), out var real)) { amount = real; done = true; }
                    else
                    {
                        done = false;
                        amount = PeriodEndRules.AssetDepreciation(a.Cost, a.Months, acc, a.StartDate, a.DisposalDate, year, m, a.ByDay, ar);
                    }
                    acc += amount;
                    months.Add(new { month = m, amount, done });
                }
                // Hao mòn trên sổ gồm điều chỉnh của các lần đánh giá lại đến cuối năm.
                var adjBefore = PeriodEndRules.RevaluationAdjustment(ar.Where(r => r.Month.Year < year));
                var adjEnd = PeriodEndRules.RevaluationAdjustment(ar.Where(r => r.Month.Year <= year));
                var costEnd = ar.Where(r => r.Month.Year <= year).Select(r => r.NewCost).LastOrDefault(ar.Count > 0 ? ar[0].OldCost : a.Cost);
                return new
                {
                    id = a.Id, code = a.Code, name = a.Name, department = a.Department, expense_account = a.ExpenseAccount,
                    original_cost = costEnd, accumulated_before = a.AccumulatedBefore + adjBefore, months, year_total = acc - a.AccumulatedBefore,
                    accumulated_end = acc + adjEnd, residual_end = costEnd - acc - adjEnd,
                };
            }).ToList();
            return Results.Ok(rows);
        }).RequirePerm(Perm.ReportView);
    }

    /// <summary>
    /// Đã đánh giá lại: không sửa nguyên giá, số tháng, ngày bắt đầu, khấu hao trước, cách tính ở danh mục (dùng Đánh giá lại);
    /// đã điều chuyển: không sửa bộ phận, TK chi phí, vụ việc (dùng Điều chuyển) — để các tháng cũ vẫn tính đúng.
    /// </summary>
    private static async Task EnsureHistoryFieldsKept(IDbConnection conn, int id, Dictionary<string, object?> v)
    {
        // Chi phí sửa chữa lớn chờ phân bổ do lệnh bảo trì lập (160): giá trị, TK, kỳ phân bổ gắn với phiếu hoàn thành lệnh.
        var mt = await conn.QuerySingleOrDefaultAsync<(string? No, decimal Cost, string AssetAcc, DateTime Start, int Months, string Kind)>("""
            select o.order_no, a.original_cost, a.asset_account, a.start_date::timestamp, a.months, a.kind
            from fixed_assets a left join maintenance_orders o on o.id = a.maintenance_order_id where a.id = @id
            """, new { id });
        if (mt.No is not null)
        {
            static string T(object? o) => o switch { null => "", DateTime d => d.ToString("yyyy-MM-dd"), decimal d => d.ToString("0.##"), _ => o.ToString()!.Trim() };
            bool Changed(string key, object current) => v.TryGetValue(key, out var x) && T(x) != T(current);
            if (Changed("original_cost", mt.Cost) || Changed("asset_account", mt.AssetAcc) || Changed("start_date", mt.Start) || Changed("months", mt.Months)
                || Changed("kind", mt.Kind) || (v.TryGetValue("accumulated_opening", out var ao) && T(ao ?? 0m) != "0"))
                throw new ErpException($"Chi phí trả trước do lệnh sửa chữa lớn {mt.No} lập: không sửa giá trị, TK, tháng bắt đầu, số kỳ ở danh mục — huỷ hoàn thành lệnh để lập lại (đổi số kỳ còn lại dùng Điều chỉnh).", 409);
        }
        // Đã chuyển TSCĐ thuê tài chính thành sở hữu: TK nguyên giá / hao mòn gắn với chứng từ chuyển.
        var conv = await conn.QuerySingleOrDefaultAsync<(string? AssetAcc, string? DepAcc, bool Converted)>(
            "select asset_account, dep_account, exists(select 1 from asset_conversions c where c.asset_id = a.id) from fixed_assets a where id = @id", new { id });
        if (conv.Converted && ((v.TryGetValue("asset_account", out var na) && (string?)na != conv.AssetAcc) || (v.TryGetValue("dep_account", out var nd) && (string?)nd != conv.DepAcc)))
            throw new ErpException("TSCĐ đã chuyển từ thuê tài chính sang sở hữu: không đổi TK nguyên giá / hao mòn ở danh mục — dùng Huỷ chuyển sở hữu.", 409);
        // CCDC đã tách / tách ra: giá trị, số lượng, số đã phân bổ trước gắn với lần tách — không sửa ở danh mục.
        var sp = await conn.QuerySingleOrDefaultAsync<(decimal Qty, decimal Cost, decimal Opening, bool Linked)>("""
            select quantity, original_cost, accumulated_opening,
                   split_from_id is not null or exists(select 1 from fixed_assets c where c.split_from_id = a.id)
            from fixed_assets a where id = @id
            """, new { id });
        static string N(object? o) => o is null ? "" : Convert.ToDecimal(o).ToString("0.###");
        if (sp.Linked && ((v.TryGetValue("quantity", out var q) && q is not null && N(q) != N(sp.Qty))
                || (v.TryGetValue("original_cost", out var c) && N(c) != N(sp.Cost))
                || (v.TryGetValue("accumulated_opening", out var o) && N(o ?? 0m) != N(sp.Opening))))
            throw new ErpException("CCDC đã tách theo số lượng: không sửa số lượng, giá trị, số đã phân bổ trước ở danh mục — dùng Huỷ tách nếu cần.", 409);
        var cur = await conn.QuerySingleOrDefaultAsync<(decimal Cost, int Months, DateTime Start, decimal Opening, bool ByDay,
            string? Dept, string Exp, int? Job, bool Revalued, bool Moved)>("""
            select original_cost, months, start_date::timestamp, accumulated_opening, prorate_by_day, department, expense_account, job_id,
                   exists(select 1 from asset_revaluations where asset_id = a.id), exists(select 1 from asset_transfers where asset_id = a.id)
            from fixed_assets a where id = @id
            """, new { id });
        if (cur.Exp is null) return;
        static string S(object? o) => o switch { null => "", DateTime d => d.ToString("yyyy-MM-dd"), decimal d => d.ToString("0.##"), _ => o.ToString()!.Trim() };
        // Chỉ so trường có gửi lên; số rỗng coi như 0, cờ rỗng coi như không.
        bool Diff(string key, object? current, object? empty = null)
            => v.TryGetValue(key, out var x) && S(x ?? empty) != S(current ?? empty);
        if (cur.Revalued && (Diff("original_cost", cur.Cost) || Diff("months", cur.Months) || Diff("start_date", cur.Start)
                || Diff("accumulated_opening", cur.Opening, 0m) || Diff("prorate_by_day", cur.ByDay, false)))
            throw new ErpException("Tài sản đã đánh giá lại: không sửa nguyên giá, số tháng, ngày bắt đầu, khấu hao trước ở danh mục — dùng Đánh giá lại.", 409);
        if (cur.Moved && (Diff("department", cur.Dept) || Diff("expense_account", cur.Exp) || Diff("job_id", cur.Job)))
            throw new ErpException("Tài sản đã điều chuyển: không sửa bộ phận, TK chi phí, vụ việc ở danh mục — dùng Điều chuyển.", 409);
    }

    private sealed record ScheduleAsset(int Id, string Code, string Name, string? Department, string ExpenseAccount, decimal Cost,
        int Months, DateTime StartDate, DateTime? DisposalDate, bool ByDay, decimal AccumulatedBefore);

    internal static async Task ValidateAsset(IDbConnection conn, int companyId, Dictionary<string, object?> v, int? id)
    {
        var kind = (string)v["kind"]!;
        if (kind is not ("fixed" or "tool")) throw new ErpException("Loại tài sản không hợp lệ.");
        var cost = (decimal)v["original_cost"]!;
        var months = (int)v["months"]!;
        var accumulated = v["accumulated_opening"] as decimal? ?? 0m;
        v["accumulated_opening"] = accumulated;
        if (cost <= 0) throw new ErpException("Nguyên giá phải lớn hơn 0.");
        if (decimal.Round(cost, 0) != cost || decimal.Round(accumulated, 0) != accumulated) throw new ErpException("Số tiền VND không có số lẻ.");
        if (months <= 0 || months > 600) throw new ErpException("Số tháng khấu hao/phân bổ phải từ 1 đến 600.");
        if (accumulated < 0 || accumulated > cost) throw new ErpException("Số đã khấu hao trước phải từ 0 đến nguyên giá.");
        if (v["disposal_date"] is DateTime dd && dd < (DateTime)v["start_date"]!) throw new ErpException("Ngày ghi giảm phải sau ngày bắt đầu tính.");
        if (kind == "fixed" && v["dep_account"] is null) throw new ErpException("TSCĐ phải có TK hao mòn (214x).");
        if (kind == "tool") v["dep_account"] = null;
        if (v["quantity"] is decimal qty)
        {
            if (qty <= 0 || decimal.Round(qty, 3) != qty) throw new ErpException("Số lượng phải lớn hơn 0, tối đa 3 chữ số lẻ.");
        }
        else if (id is null) v["quantity"] = 1m;
        else v.Remove("quantity");
        if (v["unit"] is string u) v["unit"] = u.Trim() is { Length: > 0 } t ? t : null;
        v["prorate_by_day"] = v["prorate_by_day"] as bool? ?? false;

        foreach (var (k, label) in new[] { ("asset_account", "TK nguyên giá"), ("dep_account", "TK hao mòn"), ("expense_account", "TK chi phí") })
        {
            if (v[k] is not string code) continue;
            var ok = await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from accounts a where a.company_id = @companyId and a.code = @code and a.is_active
                    and not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code))
                """, new { companyId, code });
            if (!ok) throw new ErpException($"{label} {code} không có hoặc không phải tài khoản chi tiết.");
        }
        if (v["job_id"] is int jobId && !await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from jobs where id = @jobId and company_id = @companyId)", new { jobId, companyId }))
            throw new ErpException("Vụ việc không thuộc đơn vị đang làm việc.");
        if (await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from fixed_assets where company_id = @companyId and kind = @kind and code = @code and id <> coalesce(@id, 0))
                """, new { companyId, kind, code = v["code"], id }))
            throw new ErpException($"Mã tài sản {v["code"]} đã có.", 409);

        // Đã trích khấu hao: không đổi các số làm sai số đã ghi sổ của tháng trước.
        if (id is int aid)
        {
            var old = await conn.QuerySingleOrDefaultAsync<OldAsset>("""
                select kind as "Kind", original_cost as "Cost", months as "Months", accumulated_opening as "Accumulated", start_date::timestamp as "StartDate",
                       (select count(*) from depreciation_lines d where d.asset_id = a.id)::int as "Lines",
                       asset_account as "AssetAccount", dep_account as "DepAccount", disposal_date::timestamp as "DisposalDate",
                       prorate_by_day as "ByDay", job_id as "JobId",
                       increase_voucher_id is not null as "Increased", disposal_voucher_id is not null as "Disposed"
                from fixed_assets a where id = @aid and company_id = @companyId
                """, new { aid, companyId });
            if (old is null) throw new ErpException("Không tìm thấy tài sản.", 404);
            // Số liệu đã nằm trong chứng từ ghi tăng / ghi giảm: muốn đổi phải huỷ chứng từ đó trước.
            if (old.Increased && (old.Cost != cost || old.AssetAccount != (string)v["asset_account"]! || old.JobId != v["job_id"] as int?))
                throw new ErpException("Tài sản đã có chứng từ ghi tăng: huỷ ghi tăng trước khi đổi nguyên giá, TK nguyên giá, vụ việc.");
            if (old.Disposed && (old.Cost != cost || old.Months != months || old.AssetAccount != (string)v["asset_account"]!
                    || old.DepAccount != v["dep_account"] as string || old.DisposalDate != v["disposal_date"] as DateTime?
                    || old.ByDay != (bool)v["prorate_by_day"]! || old.JobId != v["job_id"] as int?))
                throw new ErpException("Tài sản đã có chứng từ ghi giảm: huỷ ghi giảm trước khi đổi số liệu khấu hao hay ngày ghi giảm.");
            if (old.Lines > 0 && (old.Kind != kind || old.StartDate != (DateTime)v["start_date"]! || old.Accumulated != accumulated))
                throw new ErpException("Tài sản đã trích khấu hao/phân bổ: không đổi loại, ngày bắt đầu, số đã khấu hao trước. Nguyên giá/số tháng đổi được (áp dụng từ tháng chưa chạy).");
        }
    }

    private sealed record OldAsset(string Kind, decimal Cost, int Months, decimal Accumulated, DateTime StartDate, int Lines,
        string AssetAccount, string? DepAccount, DateTime? DisposalDate, bool ByDay, int? JobId, bool Increased, bool Disposed);
}
