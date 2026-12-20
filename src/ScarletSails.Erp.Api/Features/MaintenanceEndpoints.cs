using System.Data;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record MaintenanceSettingsInput(string? WipAccount, string? PrepaidAccount);
public sealed record MaintenancePlanInput(string? Code, string? Name, int AssetId, string? Kind, int? IntervalDays, int? IntervalMonths, string? MeterUnit,
    decimal? MeterInterval, int? WarnDays, decimal? WarnMeter, DateTime StartDate, decimal? StartMeter, string? Task, decimal? Estimate, bool IsActive = true);
public sealed record MeterReadingInput(int AssetId, string? Unit, DateTime ReadingDate, decimal Value, string? Note);
public sealed record MaintenanceCostInput(string? Description, string? CreditAccount, int? PartnerId, decimal Amount);
public sealed record MaintenanceOrderInput(int AssetId, int? PlanId, string? Kind, DateTime OrderDate, string? Description, DateTime? PlannedDate, decimal? Estimate,
    string? ExpenseAccount, int? JobId, string? Performer, DateTime? DowntimeStart, DateTime? DowntimeEnd, List<MaintenanceCostInput>? Costs);
/// <param name="Treatment">Sửa chữa lớn: expense (kết chuyển hết vào chi phí) / prepaid (chi phí trả trước, phân bổ <paramref name="PrepaidMonths"/> kỳ).</param>
/// <param name="RemainingMonths">Nâng cấp: số tháng khấu hao còn lại tính từ tháng hoàn thành.</param>
public sealed record MaintenanceCompleteInput(DateTime CompletedDate, decimal? CompletedMeter, string? ResultNote, DateTime? DowntimeEnd, string? Treatment,
    int? PrepaidMonths, string? PrepaidCode, int? RemainingMonths);
public sealed record MaintenanceCancelInput(string? Reason);

/// <summary>
/// Bảo trì thiết bị nội bộ (160): kế hoạch bảo trì TSCĐ / CCDC theo thời gian và / hoặc chỉ số sử dụng, chỉ số sử dụng, lệnh bảo trì (chi phí từ chứng từ
/// gắn lệnh + dòng chi phí khác, dừng máy), hoàn thành lệnh theo loại (thường xuyên — chi phí; sửa chữa lớn — kết chuyển chi phí / chi phí trả trước;
/// nâng cấp — tăng nguyên giá).
/// </summary>
public static class MaintenanceEndpoints
{
    public sealed class PlanRow
    {
        public int Id { get; set; }
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public int AssetId { get; set; }
        public string AssetCode { get; set; } = "";
        public string AssetName { get; set; } = "";
        public string AssetKind { get; set; } = "";
        public DateTime? AssetDisposalDate { get; set; }
        public string Kind { get; set; } = "";
        public int? IntervalDays { get; set; }
        public int? IntervalMonths { get; set; }
        public string? MeterUnit { get; set; }
        public decimal? MeterInterval { get; set; }
        public int WarnDays { get; set; }
        public decimal WarnMeter { get; set; }
        public DateTime StartDate { get; set; }
        public decimal? StartMeter { get; set; }
        public string? Task { get; set; }
        public decimal Estimate { get; set; }
        public bool IsActive { get; set; }
        public string? LastOrderNo { get; set; }
        public DateTime? LastDate { get; set; }
        public decimal? LastMeter { get; set; }
        public decimal? CurrentMeter { get; set; }
        public DateTime? CurrentMeterDate { get; set; }
        public int? OpenOrderId { get; set; }
        public string? OpenOrderNo { get; set; }
        public int OrderCount { get; set; }
        public DateTime? NextDate { get; set; }
        public decimal? NextMeter { get; set; }
        public string State { get; set; } = "";
        public int? DaysLeft { get; set; }
        public decimal? MeterLeft { get; set; }
    }

    private sealed record AssetInfo(int Id, string Kind, string Code, string Name, string AssetAccount, string ExpenseAccount, int? JobId, DateTime? DisposalDate);

    private sealed record OrderRow(int Id, string OrderNo, DateTime OrderDate, int AssetId, int? PlanId, string Kind, string Status, string ExpenseAccount,
        string? WipAccount, int? JobId, DateTime? DowntimeStart, DateTime? DowntimeEnd, string? Treatment, int? PrepaidMonths, int? RemainingMonths,
        long? CompletionVoucherId, int? PrepaidAssetId, string Description);

    private const string OrderCols = """
        id as "Id", order_no as "OrderNo", order_date::timestamp as "OrderDate", asset_id as "AssetId", plan_id as "PlanId", kind as "Kind", status as "Status",
        expense_account as "ExpenseAccount", wip_account as "WipAccount", job_id as "JobId", downtime_start as "DowntimeStart", downtime_end as "DowntimeEnd",
        treatment as "Treatment", prepaid_months as "PrepaidMonths", remaining_months as "RemainingMonths", completion_voucher_id as "CompletionVoucherId",
        prepaid_asset_id as "PrepaidAssetId", description as "Description"
        """;

    private static string? Clean(string? s, int max, string label)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Trim();
        return t.Length <= max ? t : throw new ErpException($"{label} tối đa {max} ký tự.");
    }

    private static void Money(decimal v, string label, bool positive = false)
    {
        if (v < 0 || (positive && v == 0) || decimal.Round(v, 0) != v)
            throw new ErpException($"{label} phải {(positive ? "lớn hơn 0" : "không âm")}, không có số lẻ.");
    }

    private static string D(DateTime d) => d.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);

    internal static async Task<(string Wip, string Prepaid)> SettingsAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
    {
        var r = await conn.QuerySingleOrDefaultAsync<(string Wip, string Prepaid)>(
            "select maintenance_wip_account, maintenance_prepaid_account from company_settings where company_id = @companyId", new { companyId }, tx);
        return r.Wip is null ? ("2413", "242") : r;
    }

    private static async Task EnsureDetailAccount(IDbConnection conn, IDbTransaction? tx, int companyId, string account, string label)
    {
        var accounts = await VoucherService.LoadAccounts(conn, tx!, companyId);
        if (!accounts.TryGetValue(account, out var a) || !a.IsDetail || !a.IsActive)
            throw new ErpException($"TK {label} {account} không có trong hệ thống tài khoản hoặc không phải TK chi tiết đang dùng.");
    }

    private static async Task<AssetInfo> AssetAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int id)
        => await conn.QuerySingleOrDefaultAsync<AssetInfo>("""
               select id as "Id", kind as "Kind", code as "Code", name as "Name", asset_account as "AssetAccount", expense_account as "ExpenseAccount",
                      job_id as "JobId", disposal_date::timestamp as "DisposalDate"
               from fixed_assets where id = @id and company_id = @companyId
               """, new { id, companyId }, tx)
           ?? throw new ErpException("Tài sản không thuộc đơn vị đang làm việc.");

    /// <summary>TK chi phí của tài sản tại ngày (theo các lần điều chuyển bộ phận sử dụng).</summary>
    private static Task<string> ExpenseAccountAtAsync(IDbConnection conn, IDbTransaction? tx, int assetId, DateTime date)
        => conn.ExecuteScalarAsync<string>("""
            select coalesce(
                (select new_expense_account from asset_transfers where asset_id = @assetId and month <= @date::date order by month desc limit 1),
                (select old_expense_account from asset_transfers where asset_id = @assetId and month > @date::date order by month limit 1),
                (select expense_account from fixed_assets where id = @assetId))
            """, new { assetId, date }, tx)!;

    // ------------------------------------------------------------------ kế hoạch

    internal static async Task<List<PlanRow>> PlansAsync(IDbConnection conn, int companyId, DateTime today, int? planId = null, int? assetId = null)
    {
        var rows = (await conn.QueryAsync<PlanRow>("""
            select p.id as "Id", p.code as "Code", p.name as "Name", p.asset_id as "AssetId", a.code as "AssetCode", a.name as "AssetName", a.kind as "AssetKind",
                   a.disposal_date::timestamp as "AssetDisposalDate", p.kind as "Kind", p.interval_days as "IntervalDays", p.interval_months as "IntervalMonths",
                   p.meter_unit as "MeterUnit", p.meter_interval as "MeterInterval", p.warn_days as "WarnDays", p.warn_meter as "WarnMeter",
                   p.start_date::timestamp as "StartDate", p.start_meter as "StartMeter", p.task as "Task", p.estimate as "Estimate", p.is_active as "IsActive",
                   lo.order_no as "LastOrderNo", lo.completed_date::timestamp as "LastDate", lo.completed_meter as "LastMeter",
                   cm.value as "CurrentMeter", cm.reading_date::timestamp as "CurrentMeterDate", oo.id as "OpenOrderId", oo.order_no as "OpenOrderNo",
                   (select count(*)::int from maintenance_orders x where x.plan_id = p.id and x.status <> 'cancelled') as "OrderCount"
            from maintenance_plans p
            join fixed_assets a on a.id = p.asset_id
            left join lateral (select o.order_no, o.completed_date, o.completed_meter from maintenance_orders o
                               where o.plan_id = p.id and o.status = 'done' order by o.completed_date desc, o.id desc limit 1) lo on true
            left join lateral (select o.id, o.order_no from maintenance_orders o where o.plan_id = p.id and o.status = 'open' order by o.id limit 1) oo on true
            left join lateral (select r.value, r.reading_date from asset_meter_readings r
                               where r.asset_id = p.asset_id and r.unit = p.meter_unit and r.reading_date <= @today::date
                               order by r.reading_date desc limit 1) cm on true
            where p.company_id = @companyId and (@planId::int is null or p.id = @planId) and (@assetId::int is null or p.asset_id = @assetId)
            order by p.code
            """, new { companyId, today, planId, assetId })).ToList();
        foreach (var r in rows)
        {
            var cycle = new MaintenanceCycle(r.IntervalDays, r.IntervalMonths, r.MeterInterval, r.WarnDays, r.WarnMeter);
            var due = MaintenanceRules.Due(cycle, r.LastDate ?? r.StartDate, r.LastOrderNo is null ? r.StartMeter : r.LastMeter ?? r.StartMeter,
                r.MeterUnit is null ? null : r.CurrentMeter, today);
            (r.NextDate, r.NextMeter, r.DaysLeft, r.MeterLeft) = (due.NextDate, due.NextMeter, due.DaysLeft, due.MeterLeft);
            r.State = !r.IsActive || r.AssetDisposalDate is not null ? "inactive" : r.OpenOrderId is not null ? "ordered" : due.State;
        }
        return rows;
    }

    private static async Task<(string Code, string Name, string Kind, string? Task, decimal Estimate)> ValidatePlan(IDbConnection conn, int companyId,
        MaintenancePlanInput i)
    {
        var code = Clean(i.Code, 40, "Mã kế hoạch") ?? throw new ErpException("Nhập mã kế hoạch bảo trì.");
        var name = Clean(i.Name, 300, "Tên kế hoạch") ?? throw new ErpException("Nhập tên kế hoạch bảo trì.");
        var kind = i.Kind ?? "routine";
        if (!MaintenanceRules.Kinds.Contains(kind)) throw new ErpException("Loại bảo trì không hợp lệ.");
        var a = await AssetAsync(conn, null, companyId, i.AssetId);
        if (kind != "routine" && a.Kind != "fixed") throw new ErpException("Sửa chữa lớn / nâng cấp chỉ áp dụng cho TSCĐ.");
        if (i.StartDate == default) throw new ErpException("Nhập ngày bắt đầu tính chu kỳ.");
        var unit = Clean(i.MeterUnit, 30, "Đơn vị đo");
        MaintenanceRules.ValidateCycle(new MaintenanceCycle(i.IntervalDays, i.IntervalMonths, i.MeterInterval, i.WarnDays ?? 0, i.WarnMeter ?? 0), unit, i.StartMeter);
        var est = i.Estimate ?? 0;
        Money(est, "Chi phí dự kiến");
        return (code, name, kind, Clean(i.Task, 4000, "Nội dung công việc"), est);
    }

    // ------------------------------------------------------------------ lệnh

    private static async Task<List<Dictionary<string, object?>>> OrderListAsync(IDbConnection conn, int companyId, string? status, int? assetId, int? planId, DateTime? from, DateTime? to, int? id = null)
    {
        var rows = (await conn.QueryAsync("""
            select o.id, o.order_no, o.order_date::timestamp as order_date, o.asset_id, a.code as asset_code, a.name as asset_name, a.kind as asset_kind,
                   o.plan_id, p.code as plan_code, p.name as plan_name, o.kind, o.description, o.planned_date::timestamp as planned_date, o.estimate,
                   o.expense_account, o.wip_account, o.job_id, j.code as job_code, o.performer, o.status, o.downtime_start, o.downtime_end,
                   o.completed_date::timestamp as completed_date, o.completed_meter, o.result_note, o.treatment, o.prepaid_months, o.remaining_months,
                   o.actual_cost, o.completion_voucher_id, cv.voucher_no as completion_voucher_no, o.prepaid_asset_id, pa.code as prepaid_asset_code,
                   o.cancel_reason, p.meter_unit,
                   (select coalesce(sum(c.amount), 0) from maintenance_order_costs c where c.order_id = o.id) as other_cost,
                   (select count(*)::int from vouchers v where v.maintenance_order_id = o.id) as voucher_count,
                   (select count(*)::int from vouchers v where v.maintenance_order_id = o.id and v.status <> 'posted') as draft_count
            from maintenance_orders o
            join fixed_assets a on a.id = o.asset_id
            left join maintenance_plans p on p.id = o.plan_id
            left join jobs j on j.id = o.job_id
            left join vouchers cv on cv.id = o.completion_voucher_id
            left join fixed_assets pa on pa.id = o.prepaid_asset_id
            where o.company_id = @companyId and (@status::text is null or o.status = @status) and (@assetId::int is null or o.asset_id = @assetId)
              and (@planId::int is null or o.plan_id = @planId) and (@from::date is null or o.order_date >= @from::date)
              and (@to::date is null or o.order_date <= @to::date) and (@id::int is null or o.id = @id)
            order by o.order_date desc, o.id desc
            """, new { companyId, status, assetId, planId, from, to, id })).Cast<IDictionary<string, object?>>().ToList();
        var linked = await MaintenanceStore.LinkedCostAsync(conn, null, rows.Select(r => (int)r["id"]!).ToArray());
        return rows.Select(r =>
        {
            var oid = (int)r["id"]!;
            var lc = linked.GetValueOrDefault(oid);
            var other = (decimal)r["other_cost"]!;
            var total = lc + other;
            var actual = r["actual_cost"] as decimal?;
            var d = new Dictionary<string, object?>(r)
            {
                ["linked_cost"] = lc,
                ["total_cost"] = total,
                // Đã hoàn thành mà chứng từ gắn lệnh đổi giá trị sau đó (vd tính lại giá xuất kho): chênh lệch còn nằm trên TK tập hợp.
                ["cost_drift"] = (string)r["status"]! == "done" && actual is decimal ac ? total - ac : 0m,
                ["target_account"] = MaintenanceRules.Target((string)r["kind"]!, (string)r["expense_account"]!, r["wip_account"] as string),
                ["downtime_hours"] = MaintenanceRules.DowntimeHours(r["downtime_start"] as DateTime?, r["downtime_end"] as DateTime?),
                ["kind_name"] = MaintenanceRules.KindName((string)r["kind"]!),
            };
            return d;
        }).ToList();
    }

    private static async Task<OrderRow> LockOrderAsync(IDbConnection conn, IDbTransaction tx, int companyId, int id)
    {
        await RecalcLock.FailFastWhileRecalcAsync(conn, tx, companyId);
        return await conn.QuerySingleOrDefaultAsync<OrderRow>($"select {OrderCols} from maintenance_orders where id = @id and company_id = @companyId for update",
                   new { id, companyId }, tx)
               ?? throw new ErpException("Không tìm thấy lệnh bảo trì.", 404);
    }

    private sealed record OrderValues(string Kind, string Description, DateTime? PlannedDate, decimal Estimate, string ExpenseAccount, string? WipAccount,
        int? JobId, string? Performer, DateTime? DowntimeStart, DateTime? DowntimeEnd, List<MaintenanceCostLine> Costs, AssetInfo Asset);

    private static async Task<OrderValues> ValidateOrder(IDbConnection conn, IDbTransaction tx, int companyId, MaintenanceOrderInput i, int? id, string? keepWip)
    {
        if (i.OrderDate == default) throw new ErpException("Nhập ngày lập lệnh.");
        var a = await AssetAsync(conn, tx, companyId, i.AssetId);
        if (a.DisposalDate is DateTime dd && dd <= i.OrderDate.Date) throw new ErpException($"Tài sản {a.Code} đã ghi giảm ngày {D(dd)}.");
        string kind;
        if (i.PlanId is int pid)
        {
            var p = await conn.QuerySingleOrDefaultAsync<(int AssetId, string Kind, string Code)>(
                "select asset_id, kind, code from maintenance_plans where id = @pid and company_id = @companyId", new { pid, companyId }, tx);
            if (p.Code is null) throw new ErpException("Kế hoạch bảo trì không thuộc đơn vị đang làm việc.");
            if (p.AssetId != a.Id) throw new ErpException($"Kế hoạch {p.Code} là của tài sản khác.");
            if (await conn.ExecuteScalarAsync<string?>("select order_no from maintenance_orders where plan_id = @pid and status = 'open' and id <> coalesce(@id, 0) limit 1",
                    new { pid, id }, tx) is { } openNo)
                throw new ErpException($"Kế hoạch {p.Code} đang có lệnh {openNo} chưa hoàn thành.", 409);
            kind = i.Kind ?? p.Kind;
        }
        else kind = i.Kind ?? "routine";
        if (!MaintenanceRules.Kinds.Contains(kind)) throw new ErpException("Loại lệnh bảo trì không hợp lệ.");
        if (kind != "routine" && a.Kind != "fixed") throw new ErpException("Sửa chữa lớn / nâng cấp chỉ áp dụng cho TSCĐ (CCDC chỉ bảo dưỡng / sửa chữa thường xuyên).");
        var desc = Clean(i.Description, 2000, "Nội dung") ?? throw new ErpException("Nhập nội dung bảo trì.");
        var est = i.Estimate ?? 0;
        Money(est, "Chi phí dự kiến");
        var expense = Clean(i.ExpenseAccount, 20, "TK chi phí") ?? await ExpenseAccountAtAsync(conn, tx, a.Id, i.OrderDate.Date);
        await EnsureDetailAccount(conn, tx, companyId, expense, "chi phí");
        string? wip = null;
        if (kind != "routine")
        {
            wip = keepWip ?? (await SettingsAsync(conn, tx, companyId)).Wip;
            await EnsureDetailAccount(conn, tx, companyId, wip, "tập hợp chi phí sửa chữa lớn");
        }
        var jobId = i.JobId ?? a.JobId;
        if (i.JobId is int jid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from jobs where id = @jid and company_id = @companyId)", new { jid, companyId }, tx))
            throw new ErpException("Vụ việc không thuộc đơn vị đang làm việc.");
        if (i.DowntimeEnd is not null && i.DowntimeStart is null) throw new ErpException("Nhập giờ bắt đầu dừng máy.");
        if (i.DowntimeEnd < i.DowntimeStart) throw new ErpException("Giờ kết thúc dừng máy phải sau giờ bắt đầu.");
        var target = MaintenanceRules.Target(kind, expense, wip);
        var costs = new List<MaintenanceCostLine>();
        foreach (var (c, n) in (i.Costs ?? []).Select((c, n) => (c, n + 1)))
        {
            var cd = Clean(c.Description, 500, $"Diễn giải dòng chi phí {n}") ?? throw new ErpException($"Dòng chi phí {n}: nhập diễn giải.");
            var acc = Clean(c.CreditAccount, 20, "TK") ?? throw new ErpException($"Dòng chi phí {n}: chọn TK Có (334, 338, 331, 111…).");
            if (acc.StartsWith(target) || target.StartsWith(acc)) throw new ErpException($"Dòng chi phí {n}: TK Có phải khác TK tập hợp chi phí {target}.");
            await EnsureDetailAccount(conn, tx, companyId, acc, $"Có dòng chi phí {n}");
            Money(c.Amount, $"Số tiền dòng chi phí {n}", positive: true);
            if (c.PartnerId is int ptn && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where id = @ptn and company_id = @companyId)", new { ptn, companyId }, tx))
                throw new ErpException($"Dòng chi phí {n}: đối tượng không thuộc đơn vị đang làm việc.");
            costs.Add(new MaintenanceCostLine(cd, acc, c.PartnerId, c.Amount));
        }
        return new OrderValues(kind, desc, i.PlannedDate?.Date, est, expense, wip, jobId, Clean(i.Performer, 300, "Người / đơn vị thực hiện"),
            i.DowntimeStart, i.DowntimeEnd, costs, a);
    }

    private static async Task SaveCostsAsync(IDbConnection conn, IDbTransaction tx, int orderId, List<MaintenanceCostLine> costs)
    {
        await conn.ExecuteAsync("delete from maintenance_order_costs where order_id = @orderId", new { orderId }, tx);
        foreach (var (c, n) in costs.Select((c, n) => (c, n + 1)))
            await conn.ExecuteAsync("""
                insert into maintenance_order_costs(order_id, line_no, description, credit_account, partner_id, amount)
                values (@orderId, @n, @Description, @CreditAccount, @PartnerId, @Amount)
                """, new { orderId, n, c.Description, c.CreditAccount, c.PartnerId, c.Amount }, tx);
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/maintenance").RequireAuthorization().CompanyScope();

        // ---------------- tuỳ chọn
        g.MapGet("/settings", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var (wip, prepaid) = await SettingsAsync(conn, null, ctx.CompanyId());
            return Results.Ok(new { wip_account = wip, prepaid_account = prepaid });
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("/settings", async (HttpContext ctx, Db db, MaintenanceSettingsInput i) =>
        {
            var companyId = ctx.CompanyId();
            var wip = Clean(i.WipAccount, 20, "TK") ?? throw new ErpException("Chọn TK tập hợp chi phí sửa chữa lớn / nâng cấp.");
            var prepaid = Clean(i.PrepaidAccount, 20, "TK") ?? throw new ErpException("Chọn TK chi phí trả trước cho chi phí sửa chữa lớn phân bổ nhiều kỳ.");
            if (wip == prepaid) throw new ErpException("TK tập hợp và TK chi phí trả trước phải khác nhau.");
            await using var conn = await db.OpenAsync();
            await EnsureDetailAccount(conn, null, companyId, wip, "tập hợp chi phí sửa chữa lớn");
            await EnsureDetailAccount(conn, null, companyId, prepaid, "chi phí trả trước");
            await conn.ExecuteAsync("""
                insert into company_settings(company_id, maintenance_wip_account, maintenance_prepaid_account, updated_by, updated_at)
                values (@companyId, @wip, @prepaid, @u, now())
                on conflict (company_id) do update set maintenance_wip_account = excluded.maintenance_wip_account,
                    maintenance_prepaid_account = excluded.maintenance_prepaid_account, updated_by = excluded.updated_by, updated_at = now()
                """, new { companyId, wip, prepaid, u = ctx.UserId() });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", "settings", companyId,
                $"Bảo trì thiết bị: TK tập hợp sửa chữa lớn / nâng cấp {wip}, TK chi phí trả trước {prepaid} (áp dụng cho lệnh lập từ nay)");
            return Results.Ok(new { wip_account = wip, prepaid_account = prepaid });
        }).RequirePerm(Perm.SysAdmin);

        // ---------------- kế hoạch
        g.MapGet("/plans", async (HttpContext ctx, Db db, int? assetId, DateTime? date, string? state) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = await PlansAsync(conn, ctx.CompanyId(), (date ?? DateTime.Today).Date, null, assetId);
            return Results.Ok(state is null ? rows : rows.Where(r => state == "attention" ? r.State is "due" or "overdue" : r.State == state).ToList());
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/plans", async (HttpContext ctx, Db db, MaintenancePlanInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var v = await ValidatePlan(conn, companyId, i);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into maintenance_plans(company_id, code, name, asset_id, kind, interval_days, interval_months, meter_unit, meter_interval, warn_days, warn_meter,
                    start_date, start_meter, task, estimate, is_active, created_by)
                values (@companyId, @Code, @Name, @AssetId, @Kind, @IntervalDays, @IntervalMonths, @unit, @MeterInterval, @warnDays, @warnMeter,
                    @StartDate::date, @StartMeter, @Task, @Estimate, @IsActive, @u)
                returning id
                """, new { companyId, v.Code, v.Name, i.AssetId, v.Kind, i.IntervalDays, i.IntervalMonths, unit = Clean(i.MeterUnit, 30, "Đơn vị đo"), i.MeterInterval,
                    warnDays = i.WarnDays ?? 0, warnMeter = i.WarnMeter ?? 0, StartDate = i.StartDate.Date, i.StartMeter, v.Task, v.Estimate, i.IsActive, u = ctx.UserId() });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "create", "maintenance_plan", id, $"{v.Code} - {v.Name}");
            return Results.Ok(new { id });
        }).RequirePerm(Perm.MaintenanceEdit);

        g.MapPut("/plans/{id:int}", async (HttpContext ctx, Db db, int id, MaintenancePlanInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var cur = await conn.QuerySingleOrDefaultAsync<(int AssetId, int Orders)>("""
                select asset_id, (select count(*)::int from maintenance_orders o where o.plan_id = p.id) from maintenance_plans p where id = @id and company_id = @companyId
                """, new { id, companyId });
            if (cur.AssetId == 0) throw new ErpException("Không tìm thấy kế hoạch bảo trì.", 404);
            if (cur.Orders > 0 && cur.AssetId != i.AssetId) throw new ErpException("Kế hoạch đã có lệnh bảo trì: không đổi tài sản (lập kế hoạch mới).", 409);
            var v = await ValidatePlan(conn, companyId, i);
            await conn.ExecuteAsync("""
                update maintenance_plans set code = @Code, name = @Name, asset_id = @AssetId, kind = @Kind, interval_days = @IntervalDays, interval_months = @IntervalMonths,
                    meter_unit = @unit, meter_interval = @MeterInterval, warn_days = @warnDays, warn_meter = @warnMeter, start_date = @StartDate::date,
                    start_meter = @StartMeter, task = @Task, estimate = @Estimate, is_active = @IsActive, updated_by = @u, updated_at = now()
                where id = @id
                """, new { id, v.Code, v.Name, i.AssetId, v.Kind, i.IntervalDays, i.IntervalMonths, unit = Clean(i.MeterUnit, 30, "Đơn vị đo"), i.MeterInterval,
                    warnDays = i.WarnDays ?? 0, warnMeter = i.WarnMeter ?? 0, StartDate = i.StartDate.Date, i.StartMeter, v.Task, v.Estimate, i.IsActive, u = ctx.UserId() });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", "maintenance_plan", id, $"{v.Code}{(i.IsActive ? "" : " (ngừng áp dụng)")}");
            return Results.Ok(new { id });
        }).RequirePerm(Perm.MaintenanceEdit);

        g.MapDelete("/plans/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await OwnRecord.EnsureAsync(conn, null, "maintenance_plans", id, companyId, "Không tìm thấy kế hoạch bảo trì.");
            if (await conn.ExecuteScalarAsync<string?>("select order_no from maintenance_orders where plan_id = @id order by id limit 1", new { id }) is { } no)
                throw new ErpException($"Kế hoạch đã có lệnh {no}: không xoá — bỏ chọn Đang áp dụng để ngừng theo dõi.", 409);
            var code = await conn.ExecuteScalarAsync<string?>("delete from maintenance_plans where id = @id and company_id = @companyId returning code", new { id, companyId })
                       ?? throw new ErpException("Không tìm thấy kế hoạch bảo trì.", 404);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "maintenance_plan", id, code);
            return Results.Ok();
        }).RequirePerm(Perm.MaintenanceEdit);

        // ---------------- chỉ số sử dụng
        g.MapGet("/meters", async (HttpContext ctx, Db db, int? assetId, string? unit, DateTime? from, DateTime? to) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select r.id, r.asset_id, a.code as asset_code, a.name as asset_name, r.unit, r.reading_date::timestamp as reading_date, r.value, r.note,
                       r.value - lag(r.value) over (partition by r.asset_id, r.unit order by r.reading_date) as used
                from asset_meter_readings r join fixed_assets a on a.id = r.asset_id
                where r.company_id = @companyId and (@assetId::int is null or r.asset_id = @assetId) and (@unit::text is null or r.unit = @unit)
                  and (@from::date is null or r.reading_date >= @from::date) and (@to::date is null or r.reading_date <= @to::date)
                order by a.code, r.unit, r.reading_date desc
                """, new { companyId = ctx.CompanyId(), assetId, unit, from, to }));
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/meters", async (HttpContext ctx, Db db, MeterReadingInput i) =>
        {
            var companyId = ctx.CompanyId();
            var unit = Clean(i.Unit, 30, "Đơn vị đo") ?? throw new ErpException("Nhập đơn vị đo (giờ máy, km, sản phẩm…).");
            if (i.ReadingDate == default) throw new ErpException("Nhập ngày ghi chỉ số.");
            if (i.Value < 0) throw new ErpException("Chỉ số không âm.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('asset-meter:' || @AssetId))", new { i.AssetId }, tx);
            var a = await AssetAsync(conn, tx, companyId, i.AssetId);
            var d = i.ReadingDate.Date;
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from asset_auto_meters where asset_id = @AssetId and unit = @unit)", new { i.AssetId, unit }, tx))
                throw new ErpException($"Chỉ số {unit} của {a.Code} tự lấy từ báo cáo công đoạn ở xưởng, không ghi tay. Đổi ở Điều hành xưởng, thẻ Khuôn, chỉ số máy.", 409);
            var near = await conn.QuerySingleAsync<(decimal? Prev, DateTime? PrevDate, decimal? Next, DateTime? NextDate, bool Same)>("""
                select (select value from asset_meter_readings where asset_id = @AssetId and unit = @unit and reading_date < @d::date order by reading_date desc limit 1),
                       (select reading_date::timestamp from asset_meter_readings where asset_id = @AssetId and unit = @unit and reading_date < @d::date order by reading_date desc limit 1),
                       (select value from asset_meter_readings where asset_id = @AssetId and unit = @unit and reading_date > @d::date order by reading_date limit 1),
                       (select reading_date::timestamp from asset_meter_readings where asset_id = @AssetId and unit = @unit and reading_date > @d::date order by reading_date limit 1),
                       exists(select 1 from asset_meter_readings where asset_id = @AssetId and unit = @unit and reading_date = @d::date)
                """, new { i.AssetId, unit, d }, tx);
            if (near.Same) throw new ErpException($"Đã có chỉ số {unit} ngày {D(d)} của {a.Code} — xoá số đọc cũ rồi nhập lại.", 409);
            if (near.Prev is decimal p && i.Value < p) throw new ErpException($"Chỉ số không được nhỏ hơn số đọc ngày {D(near.PrevDate!.Value)} ({p:#,##0.##}).");
            if (near.Next is decimal n && i.Value > n) throw new ErpException($"Chỉ số không được lớn hơn số đọc ngày {D(near.NextDate!.Value)} ({n:#,##0.##}).");
            var id = await conn.ExecuteScalarAsync<long>("""
                insert into asset_meter_readings(company_id, asset_id, unit, reading_date, value, note, created_by)
                values (@companyId, @AssetId, @unit, @d::date, @Value, @note, @u) returning id
                """, new { companyId, i.AssetId, unit, d, i.Value, note = Clean(i.Note, 500, "Ghi chú"), u = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "asset_meter", id, $"{a.Code} {unit} {D(d)}: {i.Value:#,##0.##}");
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.MaintenanceEdit);

        g.MapDelete("/meters/{id:long}", async (HttpContext ctx, Db db, long id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var r = await conn.QuerySingleOrDefaultAsync<(string Code, string Unit, DateTime Date)>("""
                delete from asset_meter_readings r using fixed_assets a where r.id = @id and r.company_id = @companyId and a.id = r.asset_id
                returning a.code, r.unit, r.reading_date::timestamp
                """, new { id, companyId });
            if (r.Code is null) throw new ErpException("Không tìm thấy số đọc chỉ số.", 404);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "asset_meter", id, $"{r.Code} {r.Unit} {D(r.Date)}");
            return Results.Ok();
        }).RequirePerm(Perm.MaintenanceEdit);

        // ---------------- lệnh bảo trì
        g.MapGet("/orders", async (HttpContext ctx, Db db, string? status, int? assetId, int? planId, DateTime? from, DateTime? to) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await OrderListAsync(conn, ctx.CompanyId(), status, assetId, planId, from, to));
        }).RequirePerm(Perm.VoucherView);

        // Lệnh đang mở để gắn chứng từ (phiếu xuất vật tư, hoá đơn mua dịch vụ, phiếu chi…): kèm TK tập hợp chi phí.
        g.MapGet("/orders/open", async (HttpContext ctx, Db db, int? include) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select o.id, o.order_no, o.kind, o.description, a.code as asset_code, a.name as asset_name, o.status, o.job_id,
                       case when o.kind = 'routine' then o.expense_account else o.wip_account end as target_account
                from maintenance_orders o join fixed_assets a on a.id = o.asset_id
                where o.company_id = @companyId and (o.status = 'open' or o.id = @include)
                order by o.order_no desc
                """, new { companyId = ctx.CompanyId(), include }));
        }).RequirePerm(Perm.VoucherView).ScopeEmpty();

        g.MapGet("/orders/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var list = await OrderListAsync(conn, companyId, null, null, null, null, null, id);
            var head = list.FirstOrDefault() ?? throw new ErpException("Không tìm thấy lệnh bảo trì.", 404);
            var target = (string)head["target_account"]!;
            var costs = await conn.QueryAsync("""
                select c.line_no, c.description, c.credit_account, c.partner_id, p.code as partner_code, p.name as partner_name, c.amount
                from maintenance_order_costs c left join partners p on p.id = c.partner_id where c.order_id = @id order by c.line_no
                """, new { id });
            var vouchers = await conn.QueryAsync("""
                select v.id, v.voucher_type, v.voucher_no, v.voucher_date::timestamp as voucher_date, v.posting_date::timestamp as posting_date, v.status,
                       v.description, v.partner_name,
                       coalesce((select sum(l.debit - l.credit) from ledger_entries l where l.voucher_id = v.id and l.account like @target || '%'), 0) as amount
                from vouchers v where v.maintenance_order_id = @id and v.company_id = @companyId
                order by v.posting_date, v.id
                """, new { id, companyId, target });
            var materials = await conn.QueryAsync("""
                select i.code as item_code, i.name as item_name, i.unit,
                       sum(case when v.voucher_type = 'XK' then t.quantity else -t.quantity end) as quantity
                from trade_lines t join vouchers v on v.id = t.voucher_id join items i on i.id = t.item_id
                where v.maintenance_order_id = @id and v.status = 'posted' and v.voucher_type in ('XK', 'NK')
                group by i.code, i.name, i.unit order by i.code
                """, new { id });
            return Results.Ok(new { order = head, costs, vouchers, materials });
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/orders", async (HttpContext ctx, Db db, MaintenanceOrderInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('maintenance-order:' || @companyId))", new { companyId }, tx);
            var v = await ValidateOrder(conn, tx, companyId, i, null, null);
            var d = i.OrderDate.Date;
            var seq = await conn.ExecuteScalarAsync<int>("""
                select coalesce(max(substring(order_no from 8)::int), 0) + 1 from maintenance_orders
                where company_id = @companyId and order_no like @prefix and substring(order_no from 8) ~ '^[0-9]+$'
                """, new { companyId, prefix = MaintenanceRules.Number(d, 0)[..7] + "%" }, tx);
            var no = MaintenanceRules.Number(d, seq);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into maintenance_orders(company_id, order_no, order_date, asset_id, plan_id, kind, description, planned_date, estimate, expense_account,
                    wip_account, job_id, performer, downtime_start, downtime_end, created_by)
                values (@companyId, @no, @d::date, @AssetId, @PlanId, @Kind, @Description, @PlannedDate::date, @Estimate, @ExpenseAccount,
                    @WipAccount, @JobId, @Performer, @DowntimeStart, @DowntimeEnd, @u)
                returning id
                """, new { companyId, no, d, i.AssetId, i.PlanId, v.Kind, v.Description, v.PlannedDate, v.Estimate, v.ExpenseAccount, v.WipAccount, v.JobId,
                    v.Performer, v.DowntimeStart, v.DowntimeEnd, u = ctx.UserId() }, tx);
            await SaveCostsAsync(conn, tx, id, v.Costs);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "maintenance_order", id, $"{no}: {v.Asset.Code} - {MaintenanceRules.KindName(v.Kind)}");
            await tx.CommitAsync();
            return Results.Ok(new { id, order_no = no });
        }).RequirePerm(Perm.MaintenanceEdit);

        g.MapPut("/orders/{id:int}", async (HttpContext ctx, Db db, int id, MaintenanceOrderInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var o = await LockOrderAsync(conn, tx, companyId, id);
            if (o.Status != "open") throw new ErpException($"Lệnh {o.OrderNo} đã {(o.Status == "done" ? "hoàn thành" : "huỷ")} — không sửa.", 409);
            var v = await ValidateOrder(conn, tx, companyId, i, id, o.WipAccount);
            if (i.OrderDate.Date.ToString("yyMM") != o.OrderDate.ToString("yyMM")) throw new ErpException("Không đổi ngày lập lệnh sang tháng khác (số lệnh theo tháng lập).");
            var linked = await conn.ExecuteScalarAsync<int>("select count(*)::int from vouchers where maintenance_order_id = @id", new { id }, tx);
            if (linked > 0 && (i.AssetId != o.AssetId || MaintenanceRules.Target(v.Kind, v.ExpenseAccount, v.WipAccount) != MaintenanceRules.Target(o.Kind, o.ExpenseAccount, o.WipAccount)
                               || (v.Kind == "routine") != (o.Kind == "routine")))
                throw new ErpException($"Lệnh đã có {linked} chứng từ gắn: không đổi tài sản / loại lệnh / TK tập hợp chi phí.", 409);
            await conn.ExecuteAsync("""
                update maintenance_orders set order_date = @d::date, asset_id = @AssetId, plan_id = @PlanId, kind = @Kind, description = @Description,
                    planned_date = @PlannedDate::date, estimate = @Estimate, expense_account = @ExpenseAccount, wip_account = @WipAccount, job_id = @JobId,
                    performer = @Performer, downtime_start = @DowntimeStart, downtime_end = @DowntimeEnd, updated_by = @u, updated_at = now()
                where id = @id
                """, new { id, d = i.OrderDate.Date, i.AssetId, i.PlanId, v.Kind, v.Description, v.PlannedDate, v.Estimate, v.ExpenseAccount, v.WipAccount,
                    v.JobId, v.Performer, v.DowntimeStart, v.DowntimeEnd, u = ctx.UserId() }, tx);
            await SaveCostsAsync(conn, tx, id, v.Costs);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "maintenance_order", id, o.OrderNo);
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.MaintenanceEdit);

        g.MapDelete("/orders/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var o = await LockOrderAsync(conn, tx, companyId, id);
            if (o.Status == "done") throw new ErpException($"Lệnh {o.OrderNo} đã hoàn thành — huỷ hoàn thành trước.", 409);
            if (await conn.ExecuteScalarAsync<string?>("select voucher_no from vouchers where maintenance_order_id = @id order by id limit 1", new { id }, tx) is { } vno)
                throw new ErpException($"Lệnh đã có chứng từ gắn ({vno}…): gỡ lệnh khỏi các chứng từ đó trước khi xoá.", 409);
            await conn.ExecuteAsync("delete from maintenance_orders where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "maintenance_order", id, o.OrderNo);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.MaintenanceEdit);

        g.MapPost("/orders/{id:int}/cancel", async (HttpContext ctx, Db db, int id, MaintenanceCancelInput i) =>
        {
            var companyId = ctx.CompanyId();
            var reason = Clean(i.Reason, 500, "Lý do") ?? throw new ErpException("Ghi lý do huỷ lệnh.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var o = await LockOrderAsync(conn, tx, companyId, id);
            if (o.Status != "open") throw new ErpException($"Chỉ huỷ lệnh đang mở.", 409);
            if (await conn.ExecuteScalarAsync<string?>("select voucher_no from vouchers where maintenance_order_id = @id order by id limit 1", new { id }, tx) is { } vno)
                throw new ErpException($"Lệnh đã có chứng từ gắn ({vno}…): gỡ lệnh khỏi các chứng từ đó, hoặc hoàn thành lệnh.", 409);
            await conn.ExecuteAsync("update maintenance_orders set status = 'cancelled', cancel_reason = @reason, updated_by = @u, updated_at = now() where id = @id",
                new { id, reason, u = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "cancel", "maintenance_order", id, $"{o.OrderNo}: {reason}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.MaintenanceEdit);

        g.MapPost("/orders/{id:int}/reopen", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var o = await LockOrderAsync(conn, tx, companyId, id);
            if (o.Status != "cancelled") throw new ErpException("Chỉ mở lại lệnh đã huỷ.", 409);
            if (o.PlanId is int pid && await conn.ExecuteScalarAsync<string?>("select order_no from maintenance_orders where plan_id = @pid and status = 'open' limit 1",
                    new { pid }, tx) is { } openNo)
                throw new ErpException($"Kế hoạch của lệnh đang có lệnh {openNo} chưa hoàn thành.", 409);
            await conn.ExecuteAsync("update maintenance_orders set status = 'open', cancel_reason = null, updated_by = @u, updated_at = now() where id = @id",
                new { id, u = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "reopen", "maintenance_order", id, o.OrderNo);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.MaintenanceEdit);

        g.MapPost("/orders/{id:int}/complete", async (HttpContext ctx, Db db, VoucherService vouchers, int id, MaintenanceCompleteInput i) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var o = await LockOrderAsync(conn, tx, companyId, id);
            if (o.Status != "open") throw new ErpException($"Lệnh {o.OrderNo} không ở trạng thái đang mở.", 409);
            if (i.CompletedDate == default) throw new ErpException("Nhập ngày hoàn thành.");
            var date = i.CompletedDate.Date;
            if (date < o.OrderDate) throw new ErpException("Ngày hoàn thành không trước ngày lập lệnh.");
            var a = await AssetAsync(conn, tx, companyId, o.AssetId);
            if (a.DisposalDate is DateTime dd && dd <= date) throw new ErpException($"Tài sản {a.Code} đã ghi giảm ngày {D(dd)}.");
            var downEnd = i.DowntimeEnd ?? o.DowntimeEnd;
            if (o.DowntimeStart is not null && downEnd is null) throw new ErpException("Lệnh có giờ bắt đầu dừng máy: nhập giờ kết thúc dừng máy.");
            if (downEnd < o.DowntimeStart) throw new ErpException("Giờ kết thúc dừng máy phải sau giờ bắt đầu.");

            // Chỉ số lúc hoàn thành: bắt buộc khi kế hoạch theo chỉ số (mốc kế tiếp tính từ đây); không trái với các số đọc đã ghi.
            var unit = o.PlanId is int pid ? await conn.ExecuteScalarAsync<string?>("select meter_unit from maintenance_plans where id = @pid", new { pid }, tx) : null;
            if (unit is not null && i.CompletedMeter is null) throw new ErpException($"Kế hoạch theo chỉ số {unit}: nhập chỉ số lúc hoàn thành.");
            if (i.CompletedMeter is < 0) throw new ErpException("Chỉ số lúc hoàn thành không âm.");
            if (unit is not null && i.CompletedMeter is decimal cm)
            {
                var near = await conn.QuerySingleAsync<(decimal? Prev, decimal? Next)>("""
                    select (select max(value) from asset_meter_readings where asset_id = @assetId and unit = @unit and reading_date <= @date::date),
                           (select min(value) from asset_meter_readings where asset_id = @assetId and unit = @unit and reading_date > @date::date)
                    """, new { assetId = a.Id, unit, date }, tx);
                if (cm < near.Prev) throw new ErpException($"Chỉ số lúc hoàn thành nhỏ hơn số đọc {unit} đã ghi đến ngày {D(date)} ({near.Prev:#,##0.##}).");
                if (cm > near.Next) throw new ErpException($"Chỉ số lúc hoàn thành lớn hơn số đọc {unit} sau ngày {D(date)} ({near.Next:#,##0.##}).");
            }

            // Chứng từ gắn lệnh: đã ghi sổ, hạch toán không sau ngày hoàn thành.
            var bad = (await conn.QueryAsync<(string No, string Status, DateTime Posting)>("""
                select voucher_no, status, posting_date::timestamp from vouchers where maintenance_order_id = @id and (status <> 'posted' or posting_date > @date::date)
                order by posting_date, id
                """, new { id, date }, tx)).ToList();
            if (bad.Count > 0)
                throw new ErpException("Chứng từ gắn lệnh chưa ghi sổ hoặc hạch toán sau ngày hoàn thành: "
                    + string.Join(", ", bad.Take(5).Select(b => b.Status != "posted" ? $"{b.No} (chưa ghi sổ)" : $"{b.No} ({D(b.Posting)})")) + (bad.Count > 5 ? "…" : ""));

            var linked = (await MaintenanceStore.LinkedCostAsync(conn, tx, [id])).GetValueOrDefault(id);
            var costs = (await conn.QueryAsync<MaintenanceCostLine>("""
                select description as "Description", credit_account as "CreditAccount", partner_id as "PartnerId", amount as "Amount"
                from maintenance_order_costs where order_id = @id order by line_no
                """, new { id }, tx)).ToList();
            var total = linked + costs.Sum(c => c.Amount);

            string? treatment = null;
            int? prepaidMonths = null, remaining = null;
            string? prepaidAccount = null, prepaidCode = null;
            if (o.Kind == "major")
            {
                treatment = i.Treatment ?? throw new ErpException("Sửa chữa lớn: chọn kết chuyển vào chi phí hoặc chi phí trả trước phân bổ nhiều kỳ.");
                if (!MaintenanceRules.Treatments.Contains(treatment)) throw new ErpException("Cách xử lý chi phí sửa chữa lớn không hợp lệ.");
                if (treatment == "prepaid")
                {
                    prepaidMonths = i.PrepaidMonths is int pm and >= 1 and <= 1200 ? pm : throw new ErpException("Nhập số kỳ phân bổ (1 đến 1200 tháng).");
                    prepaidAccount = (await SettingsAsync(conn, tx, companyId)).Prepaid;
                    await EnsureDetailAccount(conn, tx, companyId, prepaidAccount, "chi phí trả trước");
                    prepaidCode = Clean(i.PrepaidCode, 40, "Mã chi phí trả trước") ?? $"SCL-{o.OrderNo}";
                }
            }
            else if (o.Kind == "upgrade")
                remaining = i.RemainingMonths is int rm and >= 1 and <= 1200 ? rm : throw new ErpException("Nâng cấp: nhập số tháng khấu hao còn lại (1 đến 1200).");

            var label = $"{o.OrderNo} {a.Code}";
            var lines = MaintenanceRules.CompletionLines(o.Kind, treatment, MaintenanceRules.Target(o.Kind, o.ExpenseAccount, o.WipAccount), o.ExpenseAccount,
                prepaidAccount, a.AssetAccount, costs, linked, label, o.JobId);
            long? voucherId = null;
            if (lines.Count > 0)
                voucherId = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, new VoucherInput(
                    "PK", null, date, null, null, null, null, null, $"Hoàn thành lệnh bảo trì {o.OrderNo} - {a.Code} {a.Name}", "VND", 1, null, null, 0, true,
                    lines.Select(l => new VoucherLineInput(l.Debit, l.Credit, l.Amount, l.Description, l.PartnerId, l.JobId)).ToList()));
            int? prepaidAssetId = null;
            if (o.Kind == "upgrade")
                await AssetService.UpgradeInTxAsync(conn, tx, companyId, userId, a.Id, date, total, remaining!.Value, voucherId!.Value, id,
                    $"Nâng cấp theo lệnh {o.OrderNo}: {o.Description}");
            if (treatment == "prepaid")
                prepaidAssetId = await AssetService.CreatePrepaidInTxAsync(conn, tx, companyId, userId, a.Id, prepaidCode!,
                    $"Chi phí sửa chữa lớn {a.Code} - {a.Name}".Length > 300 ? $"Chi phí sửa chữa lớn {a.Code}" : $"Chi phí sửa chữa lớn {a.Code} - {a.Name}",
                    prepaidAccount!, o.ExpenseAccount, o.JobId, total, date, prepaidMonths!.Value, voucherId!.Value, id);

            await conn.ExecuteAsync("""
                update maintenance_orders set status = 'done', completed_date = @date::date, completed_meter = @meter, result_note = @note, downtime_end = @downEnd,
                    treatment = @treatment, prepaid_months = @prepaidMonths, remaining_months = @remaining, actual_cost = @total,
                    completion_voucher_id = @voucherId, prepaid_asset_id = @prepaidAssetId, completed_by = @userId, completed_at = now()
                where id = @id
                """, new { id, date, meter = i.CompletedMeter, note = Clean(i.ResultNote, 4000, "Kết quả"), downEnd, treatment,
                    prepaidMonths, remaining, total, voucherId, prepaidAssetId, userId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "complete", "maintenance_order", id,
                $"{o.OrderNo} {D(date)}: chi phí {FinancialReports.Fmt(total)}" + (o.Kind == "upgrade" ? ", tăng nguyên giá" : treatment == "prepaid" ? $", trả trước {prepaidMonths} kỳ" : ""));
            await tx.CommitAsync();
            return Results.Ok(new { id, voucher_id = voucherId, prepaid_asset_id = prepaidAssetId, actual_cost = total });
        }).RequirePerm(Perm.MaintenanceApprove);

        g.MapPost("/orders/{id:int}/undo-complete", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var o = await LockOrderAsync(conn, tx, companyId, id);
            if (o.Status != "done") throw new ErpException($"Lệnh {o.OrderNo} chưa hoàn thành.", 409);
            if (o.PrepaidAssetId is int tool)
            {
                await conn.ExecuteAsync("update maintenance_orders set prepaid_asset_id = null where id = @id", new { id }, tx);
                await AssetService.DeletePrepaidInTxAsync(conn, tx, companyId, userId, tool);
            }
            if (o.Kind == "upgrade") await AssetService.UndoUpgradeInTxAsync(conn, tx, companyId, userId, o.AssetId, id);
            if (o.CompletionVoucherId is long vid)
            {
                var posting = await conn.ExecuteScalarAsync<DateTime?>("select posting_date::timestamp from vouchers where id = @vid", new { vid }, tx);
                if (posting is DateTime pd) await VoucherService.EnsurePeriodOpen(conn, tx, companyId, pd);
                await conn.ExecuteAsync("update maintenance_orders set completion_voucher_id = null where id = @id", new { id }, tx);
                await conn.ExecuteAsync("delete from vouchers where id = @vid and company_id = @companyId", new { vid, companyId }, tx);
            }
            await conn.ExecuteAsync("""
                update maintenance_orders set status = 'open', completed_date = null, completed_meter = null, actual_cost = null, completed_by = null,
                    completed_at = null, updated_by = @userId, updated_at = now()
                where id = @id
                """, new { id, userId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "undo-complete", "maintenance_order", id, o.OrderNo);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.MaintenanceApprove);

        // ---------------- tổng hợp theo tài sản
        g.MapGet("/summary", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync("""
                select a.id as asset_id, a.code as asset_code, a.name as asset_name, a.kind as asset_kind,
                       count(o.id) filter (where o.status = 'done')::int as done_count,
                       count(o.id) filter (where o.status = 'open')::int as open_count,
                       coalesce(sum(o.actual_cost) filter (where o.status = 'done' and o.kind = 'routine'), 0) as routine_cost,
                       coalesce(sum(o.actual_cost) filter (where o.status = 'done' and o.kind = 'major'), 0) as major_cost,
                       coalesce(sum(o.actual_cost) filter (where o.status = 'done' and o.kind = 'upgrade'), 0) as upgrade_cost,
                       coalesce(sum(o.estimate) filter (where o.status = 'done'), 0) as estimate,
                       round(coalesce(sum(extract(epoch from (o.downtime_end - o.downtime_start)) / 3600) filter (where o.status <> 'cancelled'), 0)::numeric, 2) as downtime_hours
                from maintenance_orders o join fixed_assets a on a.id = o.asset_id
                where o.company_id = @companyId and o.status <> 'cancelled'
                  and coalesce(o.completed_date, o.order_date) between @from::date and @to::date
                group by a.id, a.code, a.name, a.kind
                order by a.code
                """, new { companyId = ctx.CompanyId(), from = from.Date, to = to.Date });
            return Results.Ok(rows);
        }).RequirePerm(Perm.ReportView);
    }
}
