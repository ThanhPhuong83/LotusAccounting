using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Một khoản chi phí trên mức bình thường kế toán xác nhận (273): nhân công (622) hoặc chi phí chung cố định (627), theo TK và vụ việc như số đang có.</summary>
public sealed record CostingAbnormal(string? Kind, string Account, int? JobId, decimal Amount, string? Reason);
public sealed record CapacityMonthInput(int Year, int Month, decimal Hours);
/// <param name="JobId">Phân xưởng (286): vụ việc tập hợp chi phí chung của phân xưởng; đi cùng <paramref name="CenterIds"/> (trung tâm thuộc phân xưởng).</param>
/// <param name="Months">Công suất riêng từng tháng (286); tháng không khai dùng <paramref name="Hours"/>.</param>
public sealed record CapacityInput(int? PlantId, string? Basis, decimal Hours, string? Note, int? JobId = null, List<int>? CenterIds = null, List<CapacityMonthInput>? Months = null);
public sealed record CapacitySettingsBody(List<string>? FixedAccounts, List<CapacityInput>? Capacities);

/// <summary>Nhân công, chi phí chung cố định trên mức bình thường (273): gợi ý, kiểm số kế toán nhập, khai TK cố định và công suất bình thường.</summary>
public static class AbnormalCostStore
{
    public sealed record Line(string Kind, string DebitAccount, string Account, int? JobId, decimal Amount, string Reason, string Description);
    private sealed record Hours(decimal Actual, decimal Standard, decimal Machine);
    private static readonly Hours NoHours = new(0, 0, 0);

    /// <summary>
    /// Giờ trong tháng theo vụ việc của lệnh (khoá null = mọi lệnh): giờ công, giờ máy thực tế mọi báo cáo; giờ công chuẩn của các lượt làm lần đầu
    /// (làm lại không có giờ chuẩn nên cả giờ làm lại là vượt).
    /// </summary>
    private static async Task<(Dictionary<int, Hours> ByJob, Hours All, Dictionary<int, Hours> ByPlant, Dictionary<int, Hours> ByCenter)> HoursAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int y, int m)
    {
        var from = new DateTime(y, m, 1);
        var rows = (await conn.QueryAsync<(int? Job, int? Plant, int Center, decimal Labor, decimal Machine, decimal Setup, decimal Run, decimal Crew, decimal Qty, bool First, bool Standard)>("""
            select o.job_id, o.plant_id, p.work_center_id, r.labor_hours, r.machine_hours, p.setup_hours, p.run_hours, p.crew, r.good_qty + r.scrap_qty + r.rework_qty,
                   not exists(select 1 from production_operation_reports x where x.operation_id = r.operation_id and x.rework_for_id is null and x.qc_check_id is null and (x.report_date, x.id) < (r.report_date, r.id)),
                   r.rework_for_id is null and r.qc_check_id is null
            from production_operation_reports r join production_orders o on o.id = r.order_id join production_order_operations p on p.id = r.operation_id
            where o.company_id = @companyId and r.report_date between @from::date and @to::date and r.qc_check_id is null
            """, new { companyId, from, to = from.AddMonths(1).AddDays(-1) }, tx)).ToList();
        Hours Sum(IEnumerable<(int? Job, int? Plant, int Center, decimal Labor, decimal Machine, decimal Setup, decimal Run, decimal Crew, decimal Qty, bool First, bool Standard)> xs)
            => new(xs.Sum(x => x.Labor), xs.Where(x => x.Standard).Sum(x => AbnormalCost.StandardLabor(x.Setup, x.Run, x.Crew, x.Qty, x.First)), xs.Sum(x => x.Machine));
        return (rows.Where(r => r.Job is not null).GroupBy(r => r.Job!.Value).ToDictionary(g => g.Key, g => Sum(g)), Sum(rows),
            rows.Where(r => r.Plant is not null).GroupBy(r => r.Plant!.Value).ToDictionary(g => g.Key, g => Sum(g)),
            rows.GroupBy(r => r.Center).ToDictionary(g => g.Key, g => Sum(g)));
    }

    private sealed class Capacity
    {
        public int Id { get; init; } public int? PlantId { get; init; } public int? JobId { get; init; } public string Basis { get; init; } = "machine"; public decimal Hours { get; init; }
        public string? Note { get; init; } public string? JobCode { get; init; }
        public List<int> Centers { get; set; } = [];
        /// <summary>Trung tâm lấy theo vụ việc chi phí chung của trung tâm (không lưu ở dòng công suất).</summary>
        public bool Derived { get; set; }
        public Dictionary<(int Year, int Month), decimal> Months { get; set; } = [];
    }

    private static async Task<(List<string> Fixed, List<Capacity> Caps)> SettingsAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
    {
        var caps = (await conn.QueryAsync<Capacity>("""
            select c.id, c.plant_id, c.job_id, c.basis, c.hours, c.note, j.code as job_code from normal_capacities c left join jobs j on j.id = c.job_id where c.company_id = @companyId order by c.id
            """, new { companyId }, tx)).ToList();
        var ids = caps.Select(c => c.Id).ToArray();
        var centers = (await conn.QueryAsync<(int Cap, int Wc)>("select capacity_id, work_center_id from normal_capacity_centers where capacity_id = any(@ids)", new { ids }, tx)).ToLookup(x => x.Cap, x => x.Wc);
        var months = (await conn.QueryAsync<(int Cap, int Year, int Month, decimal Hours)>("select capacity_id, year, month, hours from normal_capacity_months where capacity_id = any(@ids)", new { ids }, tx)).ToLookup(x => x.Cap);
        // Phân xưởng không chọn trung tâm: lấy các trung tâm gắn vụ việc chi phí chung này (287).
        var byCostJob = (await conn.QueryAsync<(int Job, int Wc)>("select cost_job_id, id from work_centers where company_id = @companyId and cost_job_id is not null", new { companyId }, tx)).ToLookup(x => x.Job, x => x.Wc);
        foreach (var c in caps)
        {
            c.Centers = [.. centers[c.Id].Order()];
            c.Derived = c.JobId is int dj && c.Centers.Count == 0;
            if (c.Derived) c.Centers = [.. byCostJob[c.JobId!.Value].Order()];
            c.Months = months[c.Id].ToDictionary(x => (x.Year, x.Month), x => x.Hours);
        }
        return ((await conn.QueryAsync<string>("select account from overhead_fixed_accounts where company_id = @companyId order by account", new { companyId }, tx)).ToList(), caps);
    }

    public sealed record Suggestion(string Kind, string Account, int? JobId, decimal Amount, decimal Suggest, string Basis);

    /// <summary>Gợi ý cho từng khoản 622, 627 cố định đang có trong tháng. Basis: căn cứ để ghi vào lý do.</summary>
    public static async Task<(decimal? LaborRate, List<string> Fixed, List<Suggestion> Rows, object Capacities)> SuggestAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int y, int m, IReadOnlyCollection<CostEntry> costs)
    {
        var rate = await conn.ExecuteScalarAsync<decimal?>("select labor_excess_rate from company_settings where company_id = @companyId", new { companyId }, tx);
        var (fixedAccounts, caps) = await SettingsAsync(conn, tx, companyId);
        var (byJob, all, byPlant, byCenter) = await HoursAsync(conn, tx, companyId, y, m);
        Hours CenterHours(Capacity c) => c.Centers.Select(w => byCenter.GetValueOrDefault(w) ?? NoHours).Aggregate(NoHours, (a, b) => new(a.Actual + b.Actual, a.Standard + b.Standard, a.Machine + b.Machine));
        Hours ScopeHours(Capacity c) => c.JobId is not null ? CenterHours(c) : c.PlantId is int pid ? byPlant.GetValueOrDefault(pid) ?? NoHours : all;
        var plants = await PlantStore.ContextAsync(conn, tx, companyId);
        var plantOfJob = plants?.Plants.Where(p => p.JobId is not null).ToDictionary(p => p.JobId!.Value, p => p) ?? [];
        string F(decimal v) => v.ToString("#,0.##", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"));
        var rows = new List<Suggestion>();
        foreach (var c in costs.Where(c => c.Amount > 0))
        {
            if (c.Account.StartsWith("622", StringComparison.Ordinal))
            {
                // Vụ việc của lệnh thì lấy giờ của lệnh thuộc vụ việc đó; chi phí chung (không vụ việc) hoặc vụ việc chung của nhà máy thì lấy giờ của mọi lệnh / của nhà máy.
                var h = c.JobId is int j ? byJob.GetValueOrDefault(j) ?? (plantOfJob.TryGetValue(j, out var pj) ? byPlant.GetValueOrDefault(pj.Id) : null) : all;
                var over = h is null || rate is not decimal r ? 0 : AbnormalCost.LaborExcessHours(h.Actual, h.Standard, r);
                rows.Add(new("labor", c.Account, c.JobId, c.Amount, h is null ? 0 : AbnormalCost.Share(c.Amount, over, h.Actual),
                    h is null ? "không có báo cáo công đoạn" : $"giờ công thực tế {F(h.Actual)}, chuẩn {F(h.Standard)}{(rate is decimal r2 ? $", cho phép vượt {F(r2)}%" : "")}, vượt {F(over)} giờ"));
            }
            else if ((c.Account.StartsWith("627", StringComparison.Ordinal) || c.Account.StartsWith("623", StringComparison.Ordinal)) && AbnormalCost.IsFixed(c.Account, fixedAccounts))
            {
                // Phạm vi so công suất (286): phân xưởng có vụ việc này → nhà máy có vụ việc chung này → cả đơn vị. TK 623 chỉ so với phân xưởng đã khai trung tâm
                // (giờ máy thi công không có ở báo cáo công đoạn).
                var cap = c.JobId is int j ? caps.FirstOrDefault(x => x.JobId == j) : null;
                if (cap is null && !c.Account.StartsWith("623", StringComparison.Ordinal))
                {
                    var plant = c.JobId is int j2 && plantOfJob.TryGetValue(j2, out var p) && caps.Any(x => x.PlantId == p.Id) ? p : null;
                    cap = caps.FirstOrDefault(x => x.PlantId == plant?.Id && x.JobId is null);
                }
                if (cap is null)
                {
                    rows.Add(new("overhead", c.Account, c.JobId, c.Amount, 0, c.Account.StartsWith("623", StringComparison.Ordinal)
                        ? "giờ máy thi công chưa theo dõi trong phần mềm — kế toán tự tính theo nhật trình máy" : "chưa khai công suất bình thường"));
                    continue;
                }
                var h = ScopeHours(cap);
                var actual = cap.Basis == "labor" ? h.Actual : h.Machine;
                var normal = AbnormalCost.HoursFor(cap.Hours, cap.Months, y, m);
                var scope = cap.JobId is not null ? $"phân xưởng {cap.JobCode}: " : cap.PlantId is int cp ? $"nhà máy {plants?.Plants.FirstOrDefault(x => x.Id == cp)?.Code}: " : "";
                rows.Add(new("overhead", c.Account, c.JobId, c.Amount, AbnormalCost.Idle(c.Amount, actual, normal),
                    $"{scope}{(cap.Basis == "labor" ? "giờ công" : "giờ máy")} thực tế {F(actual)}, bình thường tháng {m}/{y} {F(normal)}"));
            }
        }
        var codes = plants?.Plants.ToDictionary(p => p.Id, p => p.Code) ?? [];
        return (rate, fixedAccounts, rows, caps.Select(x => new { plant_id = x.PlantId, plant_code = x.PlantId is int pid ? codes.GetValueOrDefault(pid) : null, job_id = x.JobId, job_code = x.JobCode,
            basis = x.Basis, hours = AbnormalCost.HoursFor(x.Hours, x.Months, y, m), note = x.Note,
            actual = x.Basis == "labor" ? ScopeHours(x).Actual : ScopeHours(x).Machine }));
    }

    /// <summary>Kiểm số kế toán nhập: đúng khoản 622 / 627 cố định đang có, không quá số tiền, có lý do, không trùng.</summary>
    public static async Task<List<Line>> LinesAsync(IDbConnection conn, IDbTransaction tx, int companyId, IReadOnlyCollection<CostingAbnormal>? input, IReadOnlyCollection<CostEntry> costs, string? excessAccount)
    {
        var given = (input ?? []).Where(x => x.Amount != 0).ToList();
        if (given.Count == 0) return [];
        var cogs = (await VoucherService.LoadAccounts(conn, tx, companyId)).Values.Where(a => a.Code.StartsWith("632", StringComparison.Ordinal) && a.IsDetail && a.IsActive).Select(a => a.Code).ToList();
        var debit = string.IsNullOrWhiteSpace(excessAccount) ? cogs.Count == 1 ? cogs[0] : throw new ErpException("Chọn TK 632 để ghi chi phí vượt mức.") : excessAccount.Trim();
        if (!cogs.Contains(debit)) throw new ErpException($"TK {debit} không phải TK 632 chi tiết đang dùng.");
        var (fixedAccounts, _) = await SettingsAsync(conn, tx, companyId);
        var jobs = (await conn.QueryAsync<(int Id, string Code)>("select id, code from jobs where company_id = @companyId and id = any(@ids)", new { companyId, ids = given.Select(g => g.JobId).OfType<int>().ToArray() }, tx)).ToDictionary(x => x.Id, x => x.Code);
        var result = new List<Line>();
        foreach (var g in given)
        {
            var label = $"TK {g.Account}{(g.JobId is int j ? $" vụ việc {jobs.GetValueOrDefault(j)}" : "")}";
            if (g.Kind == "labor" && !g.Account.StartsWith("622", StringComparison.Ordinal)) throw new ErpException($"{label}: nhân công vượt mức chỉ ghi giảm TK 622.");
            if (g.Kind == "overhead" && !((g.Account.StartsWith("627", StringComparison.Ordinal) || g.Account.StartsWith("623", StringComparison.Ordinal)) && AbnormalCost.IsFixed(g.Account, fixedAccounts)))
                throw new ErpException($"{label}: chưa khai là chi phí cố định (TK 627 / 623).");
            if (g.Kind is not ("labor" or "overhead")) throw new ErpException("Loại chi phí vượt mức không hợp lệ.");
            if (result.Any(x => x.Account == g.Account && x.JobId == g.JobId)) throw new ErpException($"{label} nhập hai lần.");
            if (g.Amount < 0 || decimal.Round(g.Amount, 0) != g.Amount) throw new ErpException($"{label}: số tiền là số nguyên, không âm.");
            var have = costs.Where(c => c.Account == g.Account && c.JobId == g.JobId).Sum(c => c.Amount);
            if (g.Amount > have) throw new ErpException($"{label}: số tiền lớn hơn chi phí trong tháng ({FinancialReports.Fmt(have)}).");
            var reason = string.IsNullOrWhiteSpace(g.Reason) ? throw new ErpException($"{label}: nhập lý do.") : g.Reason.Trim();
            if (reason.Length > 500) throw new ErpException($"{label}: lý do tối đa 500 ký tự.");
            result.Add(new(g.Kind!, debit, g.Account, g.JobId, g.Amount, reason,
                $"{(g.Kind == "labor" ? "Nhân công" : g.Account.StartsWith("623", StringComparison.Ordinal) ? "Chi phí máy thi công cố định" : "Chi phí chung cố định")} trên mức bình thường: {reason}"));
        }
        return result;
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/costing/capacity").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var (f, caps) = await SettingsAsync(conn, null, ctx.CompanyId());
            return Results.Ok(new { fixed_accounts = f, capacities = caps.Select(x => new { plant_id = x.PlantId, job_id = x.JobId, job_code = x.JobCode, basis = x.Basis, hours = x.Hours, note = x.Note,
                center_ids = x.Derived ? [] : x.Centers, derived_center_ids = x.Derived ? x.Centers : [], months = x.Months.OrderBy(k => k.Key).Select(k => new { year = k.Key.Year, month = k.Key.Month, hours = k.Value }) }) });
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("", async (HttpContext ctx, Db db, CapacitySettingsBody i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var accounts = await VoucherService.LoadAccounts(conn, tx, companyId);
            var fixedAccounts = (i.FixedAccounts ?? []).Select(a => a.Trim()).Where(a => a != "").Distinct().ToList();
            foreach (var a in fixedAccounts)
                if (!(a.StartsWith("627", StringComparison.Ordinal) || a.StartsWith("623", StringComparison.Ordinal)) || !accounts.ContainsKey(a)) throw new ErpException($"TK {a} không phải TK 627 / 623 có trong hệ thống tài khoản.");
            var caps = i.Capacities ?? [];
            if (caps.GroupBy(c => (c.PlantId, c.JobId)).Any(x => x.Count() > 1)) throw new ErpException("Mỗi phạm vi (cả đơn vị, một nhà máy, một phân xưởng) chỉ khai một công suất.");
            var plants = await PlantStore.ContextAsync(conn, tx, companyId);
            foreach (var c in caps)
            {
                if (c.Basis is not ("machine" or "labor")) throw new ErpException("Công suất tính theo giờ máy hoặc giờ công.");
                if (c.Hours <= 0 || decimal.Round(c.Hours, 2) != c.Hours) throw new ErpException("Số giờ một tháng phải lớn hơn 0, tối đa 2 số lẻ.");
                if (c.PlantId is int p && (plants is null || plants.Plants.All(x => x.Id != p))) throw new ErpException("Nhà máy không thuộc đơn vị hoặc đơn vị chưa bật nhiều nhà máy.");
                if (c.Note?.Length > 500) throw new ErpException("Ghi chú tối đa 500 ký tự.");
                if (c.JobId is int jid)
                {
                    if (c.PlantId is not null) throw new ErpException("Một dòng công suất áp cho một nhà máy hoặc một phân xưởng, không cả hai.");
                    if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from jobs where id = @jid and company_id = @companyId)", new { jid, companyId }, tx))
                        throw new ErpException("Vụ việc của phân xưởng không thuộc đơn vị.");
                    var wcs = (c.CenterIds ?? []).Distinct().ToArray();
                    if (wcs.Length == 0 && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from work_centers where company_id = @companyId and cost_job_id = @jid)", new { companyId, jid }, tx))
                        throw new ErpException("Phân xưởng phải chọn trung tâm công việc, hoặc gắn vụ việc này làm Vụ việc chi phí chung ở các trung tâm (Công đoạn & năng lực, thẻ Trung tâm công việc).");
                    if (wcs.Length != await conn.ExecuteScalarAsync<int>("select count(*)::int from work_centers where company_id = @companyId and id = any(@wcs)", new { companyId, wcs }, tx))
                        throw new ErpException("Trung tâm công việc không thuộc đơn vị.");
                }
                else if (c.CenterIds is { Count: > 0 }) throw new ErpException("Chỉ dòng phân xưởng mới chọn trung tâm công việc.");
                var ms = c.Months ?? [];
                if (ms.GroupBy(x => (x.Year, x.Month)).Any(x => x.Count() > 1)) throw new ErpException("Mỗi tháng chỉ khai một số công suất.");
                if (ms.Any(x => x.Year is < 2000 or > 2100 || x.Month is < 1 or > 12)) throw new ErpException("Tháng công suất không hợp lệ.");
                if (ms.Any(x => x.Hours <= 0 || decimal.Round(x.Hours, 2) != x.Hours)) throw new ErpException("Công suất từng tháng phải lớn hơn 0, tối đa 2 số lẻ.");
            }
            var wcInUse = caps.Where(c => c.JobId is not null).SelectMany(c => (c.CenterIds ?? []).Distinct()).GroupBy(x => x).FirstOrDefault(x => x.Count() > 1);
            if (wcInUse is not null) throw new ErpException("Một trung tâm công việc chỉ thuộc một phân xưởng.");
            if (caps.Count > 0 && fixedAccounts.Count == 0) throw new ErpException("Khai TK chi phí chung cố định trước khi khai công suất.");
            await conn.ExecuteAsync("delete from overhead_fixed_accounts where company_id = @companyId; delete from normal_capacities where company_id = @companyId", new { companyId }, tx);
            await conn.ExecuteAsync("insert into overhead_fixed_accounts(company_id, account) values (@companyId, @a)", fixedAccounts.Select(a => new { companyId, a }).ToList(), tx);
            foreach (var c in caps)
            {
                var cid = await conn.ExecuteScalarAsync<int>("insert into normal_capacities(company_id, plant_id, job_id, basis, hours, note) values (@companyId, @PlantId, @JobId, @Basis, @Hours, @note) returning id",
                    new { companyId, c.PlantId, c.JobId, c.Basis, c.Hours, note = string.IsNullOrWhiteSpace(c.Note) ? null : c.Note.Trim() }, tx);
                await conn.ExecuteAsync("insert into normal_capacity_centers(capacity_id, work_center_id) values (@cid, @w)", (c.CenterIds ?? []).Distinct().Select(w => new { cid, w }).ToList(), tx);
                await conn.ExecuteAsync("insert into normal_capacity_months(capacity_id, year, month, hours) values (@cid, @Year, @Month, @Hours)", (c.Months ?? []).Select(x => new { cid, x.Year, x.Month, x.Hours }).ToList(), tx);
            }
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "normal_capacities", companyId, $"Chi phí chung cố định: {string.Join(", ", fixedAccounts)}; {caps.Count} công suất bình thường");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // Gợi ý công suất từng tháng theo lịch năng lực các trung tâm (286): giờ năng lực ngày làm việc, ngày lễ, ngày ngoại lệ; không trừ dừng máy.
        // Trung tâm: danh sách chọn (phân xưởng), hoặc các trung tâm của nhà máy, hoặc mọi trung tâm đang dùng.
        g.MapGet("/calendar", async (HttpContext ctx, Db db, int year, int? plantId, string? centerIds) =>
        {
            if (year is < 2000 or > 2100) throw new ErpException("Năm không hợp lệ.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var ids = (centerIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => int.TryParse(x, out var v) ? v : 0).Where(v => v > 0).ToList();
            if (ids.Count == 0)
                ids = (await conn.QueryAsync<int>("select id from work_centers where company_id = @companyId and is_active and (@plantId::int is null or plant_id = @plantId)", new { companyId, plantId })).ToList();
            var cals = ids.Count == 0 ? [] : await RoutingStore.CalendarsAsync(conn, null, companyId, ids);
            var months = Enumerable.Range(1, 12).Select(mo =>
            {
                var first = new DateTime(year, mo, 1);
                var hours = Enumerable.Range(0, DateTime.DaysInMonth(year, mo)).Sum(d => cals.Values.Sum(c => c.PlannedCapacity(first.AddDays(d))));
                var days = cals.Count == 0 ? 0 : Enumerable.Range(0, DateTime.DaysInMonth(year, mo)).Count(d => cals.Values.Any(c => c.PlannedCapacity(first.AddDays(d)) > 0));
                return new { month = mo, hours = decimal.Round(hours, 2), work_days = days };
            }).ToList();
            return Results.Ok(new { year, centers = cals.Values.Select(c => c.Spec.Code).Order(), months });
        }).RequirePerm(Perm.VoucherView);
    }
}
