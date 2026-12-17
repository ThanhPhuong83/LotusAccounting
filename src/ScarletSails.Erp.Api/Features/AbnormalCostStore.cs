using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Một khoản chi phí trên mức bình thường kế toán xác nhận (273): nhân công (622) hoặc chi phí chung cố định (627), theo TK và vụ việc như số đang có.</summary>
public sealed record CostingAbnormal(string? Kind, string Account, int? JobId, decimal Amount, string? Reason);
public sealed record CapacityInput(int? PlantId, string? Basis, decimal Hours, string? Note);
public sealed record CapacitySettingsBody(List<string>? FixedAccounts, List<CapacityInput>? Capacities);

/// <summary>Nhân công, chi phí chung cố định trên mức bình thường (273): gợi ý, kiểm số kế toán nhập, khai TK cố định và công suất bình thường.</summary>
public static class AbnormalCostStore
{
    public sealed record Line(string Kind, string DebitAccount, string Account, int? JobId, decimal Amount, string Reason, string Description);
    private sealed record Hours(decimal Actual, decimal Standard, decimal Machine);

    /// <summary>
    /// Giờ trong tháng theo vụ việc của lệnh (khoá null = mọi lệnh): giờ công, giờ máy thực tế mọi báo cáo; giờ công chuẩn của các lượt làm lần đầu
    /// (làm lại không có giờ chuẩn nên cả giờ làm lại là vượt).
    /// </summary>
    private static async Task<(Dictionary<int, Hours> ByJob, Hours All, Dictionary<int, Hours> ByPlant)> HoursAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int y, int m)
    {
        var from = new DateTime(y, m, 1);
        var rows = (await conn.QueryAsync<(int? Job, int? Plant, decimal Labor, decimal Machine, decimal Setup, decimal Run, decimal Crew, decimal Qty, bool First, bool Standard)>("""
            select o.job_id, o.plant_id, r.labor_hours, r.machine_hours, p.setup_hours, p.run_hours, p.crew, r.good_qty + r.scrap_qty + r.rework_qty,
                   not exists(select 1 from production_operation_reports x where x.operation_id = r.operation_id and x.rework_for_id is null and x.qc_check_id is null and (x.report_date, x.id) < (r.report_date, r.id)),
                   r.rework_for_id is null and r.qc_check_id is null
            from production_operation_reports r join production_orders o on o.id = r.order_id join production_order_operations p on p.id = r.operation_id
            where o.company_id = @companyId and r.report_date between @from::date and @to::date and r.qc_check_id is null
            """, new { companyId, from, to = from.AddMonths(1).AddDays(-1) }, tx)).ToList();
        Hours Sum(IEnumerable<(int? Job, int? Plant, decimal Labor, decimal Machine, decimal Setup, decimal Run, decimal Crew, decimal Qty, bool First, bool Standard)> xs)
            => new(xs.Sum(x => x.Labor), xs.Where(x => x.Standard).Sum(x => AbnormalCost.StandardLabor(x.Setup, x.Run, x.Crew, x.Qty, x.First)), xs.Sum(x => x.Machine));
        return (rows.Where(r => r.Job is not null).GroupBy(r => r.Job!.Value).ToDictionary(g => g.Key, g => Sum(g)), Sum(rows),
            rows.Where(r => r.Plant is not null).GroupBy(r => r.Plant!.Value).ToDictionary(g => g.Key, g => Sum(g)));
    }

    private sealed record Capacity(int? PlantId, string Basis, decimal Hours, string? Note);

    private static async Task<(List<string> Fixed, List<Capacity> Caps)> SettingsAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
        => ((await conn.QueryAsync<string>("select account from overhead_fixed_accounts where company_id = @companyId order by account", new { companyId }, tx)).ToList(),
            (await conn.QueryAsync<Capacity>("select plant_id as \"PlantId\", basis as \"Basis\", hours as \"Hours\", note as \"Note\" from normal_capacities where company_id = @companyId", new { companyId }, tx)).ToList());

    public sealed record Suggestion(string Kind, string Account, int? JobId, decimal Amount, decimal Suggest, string Basis);

    /// <summary>Gợi ý cho từng khoản 622, 627 cố định đang có trong tháng. Basis: căn cứ để ghi vào lý do.</summary>
    public static async Task<(decimal? LaborRate, List<string> Fixed, List<Suggestion> Rows, object Capacities)> SuggestAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int y, int m, IReadOnlyCollection<CostEntry> costs)
    {
        var rate = await conn.ExecuteScalarAsync<decimal?>("select labor_excess_rate from company_settings where company_id = @companyId", new { companyId }, tx);
        var (fixedAccounts, caps) = await SettingsAsync(conn, tx, companyId);
        var (byJob, all, byPlant) = await HoursAsync(conn, tx, companyId, y, m);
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
            else if (c.Account.StartsWith("627", StringComparison.Ordinal) && AbnormalCost.IsFixed(c.Account, fixedAccounts))
            {
                // Vụ việc chung của nhà máy có công suất riêng thì so với nhà máy, còn lại so với cả đơn vị.
                var plant = c.JobId is int j && plantOfJob.TryGetValue(j, out var p) && caps.Any(x => x.PlantId == p.Id) ? p : null;
                var cap = caps.FirstOrDefault(x => x.PlantId == plant?.Id);
                var h = plant is null ? all : byPlant.GetValueOrDefault(plant.Id) ?? new Hours(0, 0, 0);
                var actual = cap?.Basis == "labor" ? h.Actual : h.Machine;
                rows.Add(new("overhead", c.Account, c.JobId, c.Amount, cap is null ? 0 : AbnormalCost.Idle(c.Amount, actual, cap.Hours),
                    cap is null ? "chưa khai công suất bình thường" : $"{(plant is null ? "" : $"nhà máy {plant.Code}: ")}{(cap.Basis == "labor" ? "giờ công" : "giờ máy")} thực tế {F(actual)}, bình thường {F(cap.Hours)}"));
            }
        }
        var codes = plants?.Plants.ToDictionary(p => p.Id, p => p.Code) ?? [];
        return (rate, fixedAccounts, rows, caps.Select(x => new { plant_id = x.PlantId, plant_code = x.PlantId is int pid ? codes.GetValueOrDefault(pid) : null, basis = x.Basis, hours = x.Hours, note = x.Note,
            actual = x.PlantId is int q ? (x.Basis == "labor" ? byPlant.GetValueOrDefault(q)?.Actual : byPlant.GetValueOrDefault(q)?.Machine) ?? 0 : x.Basis == "labor" ? all.Actual : all.Machine }));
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
            if (g.Kind == "overhead" && !(g.Account.StartsWith("627", StringComparison.Ordinal) && AbnormalCost.IsFixed(g.Account, fixedAccounts))) throw new ErpException($"{label}: chưa khai là chi phí chung cố định.");
            if (g.Kind is not ("labor" or "overhead")) throw new ErpException("Loại chi phí vượt mức không hợp lệ.");
            if (result.Any(x => x.Account == g.Account && x.JobId == g.JobId)) throw new ErpException($"{label} nhập hai lần.");
            if (g.Amount < 0 || decimal.Round(g.Amount, 0) != g.Amount) throw new ErpException($"{label}: số tiền là số nguyên, không âm.");
            var have = costs.Where(c => c.Account == g.Account && c.JobId == g.JobId).Sum(c => c.Amount);
            if (g.Amount > have) throw new ErpException($"{label}: số tiền lớn hơn chi phí trong tháng ({FinancialReports.Fmt(have)}).");
            var reason = string.IsNullOrWhiteSpace(g.Reason) ? throw new ErpException($"{label}: nhập lý do.") : g.Reason.Trim();
            if (reason.Length > 500) throw new ErpException($"{label}: lý do tối đa 500 ký tự.");
            result.Add(new(g.Kind!, debit, g.Account, g.JobId, g.Amount, reason, $"{(g.Kind == "labor" ? "Nhân công" : "Chi phí chung cố định")} trên mức bình thường: {reason}"));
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
            return Results.Ok(new { fixed_accounts = f, capacities = caps.Select(x => new { plant_id = x.PlantId, basis = x.Basis, hours = x.Hours, note = x.Note }) });
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("", async (HttpContext ctx, Db db, CapacitySettingsBody i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var accounts = await VoucherService.LoadAccounts(conn, tx, companyId);
            var fixedAccounts = (i.FixedAccounts ?? []).Select(a => a.Trim()).Where(a => a != "").Distinct().ToList();
            foreach (var a in fixedAccounts)
                if (!a.StartsWith("627", StringComparison.Ordinal) || !accounts.ContainsKey(a)) throw new ErpException($"TK {a} không phải TK 627 có trong hệ thống tài khoản.");
            var caps = i.Capacities ?? [];
            if (caps.GroupBy(c => c.PlantId).Any(x => x.Count() > 1)) throw new ErpException("Mỗi nhà máy (hoặc cả đơn vị) chỉ khai một công suất.");
            var plants = await PlantStore.ContextAsync(conn, tx, companyId);
            foreach (var c in caps)
            {
                if (c.Basis is not ("machine" or "labor")) throw new ErpException("Công suất tính theo giờ máy hoặc giờ công.");
                if (c.Hours <= 0 || decimal.Round(c.Hours, 2) != c.Hours) throw new ErpException("Số giờ một tháng phải lớn hơn 0, tối đa 2 số lẻ.");
                if (c.PlantId is int p && (plants is null || plants.Plants.All(x => x.Id != p))) throw new ErpException("Nhà máy không thuộc đơn vị hoặc đơn vị chưa bật nhiều nhà máy.");
                if (c.Note?.Length > 500) throw new ErpException("Ghi chú tối đa 500 ký tự.");
            }
            if (caps.Count > 0 && fixedAccounts.Count == 0) throw new ErpException("Khai TK chi phí chung cố định trước khi khai công suất.");
            await conn.ExecuteAsync("delete from overhead_fixed_accounts where company_id = @companyId; delete from normal_capacities where company_id = @companyId", new { companyId }, tx);
            await conn.ExecuteAsync("insert into overhead_fixed_accounts(company_id, account) values (@companyId, @a)", fixedAccounts.Select(a => new { companyId, a }).ToList(), tx);
            await conn.ExecuteAsync("insert into normal_capacities(company_id, plant_id, basis, hours, note) values (@companyId, @PlantId, @Basis, @Hours, @note)",
                caps.Select(c => new { companyId, c.PlantId, c.Basis, c.Hours, note = string.IsNullOrWhiteSpace(c.Note) ? null : c.Note.Trim() }).ToList(), tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "normal_capacities", companyId, $"Chi phí chung cố định: {string.Join(", ", fixedAccounts)}; {caps.Count} công suất bình thường");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);
    }
}
