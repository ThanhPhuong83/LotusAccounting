using Dapper;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record JobEstimateLine(string Account, decimal Amount, string? Note);
public sealed record JobEstimateInput(List<JobEstimateLine> Lines);
public sealed record JobCostTransferInput(DateTime Date, string? Method, decimal? Amount, string? Description);

/// <summary>
/// Dự án: dự toán chi phí cả đời dự án, tình hình thực hiện (luỹ kế: xuất hoá đơn / giá trị hợp đồng, chi phí / dự toán, lãi dự kiến – thực tế,
/// cảnh báo), kết chuyển chi phí dở dang dự án (154) sang giá vốn (632) toàn bộ hoặc theo tỷ lệ doanh thu.
/// </summary>
public static class ProjectExtraEndpoints
{
    private const string Revenue = "^(511|515|711)";
    private const string PlCost = "^(63|64|811)";

    private sealed record Job(int Id, string Code, string Name, string Status, string? PartnerName, decimal ContractValue, DateTime? StartDate, DateTime? EndDate);
    private sealed record Est(int JobId, string Account, decimal Amount, string? Note);
    private sealed record Move(int JobId, string Account, string? Contra, decimal D, decimal C);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/projects").RequireAuthorization().CompanyScope();

        g.MapGet("/{id:int}/estimates", async (HttpContext ctx, Db db, int id, DateTime? asOf) =>
        {
            var companyId = ctx.CompanyId();
            var d = (asOf ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            await JobAsync(conn, companyId, id);
            var est = await EstimatesAsync(conn, companyId, id);
            var moves = await MovesAsync(conn, companyId, d, id);
            var names = (await conn.QueryAsync<(string Code, string Name)>("select code, name from accounts where company_id = @companyId", new { companyId }))
                .ToDictionary(x => x.Code, x => x.Name);
            var lines = est.Select(e =>
            {
                var actual = Actual(moves, e.Account);
                return new
                {
                    account = e.Account, name = names.GetValueOrDefault(e.Account), amount = e.Amount, note = e.Note, actual,
                    remaining = e.Amount - actual, rate = e.Amount == 0 ? (decimal?)null : decimal.Round(actual * 100 / e.Amount, 1),
                };
            }).ToList();
            // Chi phí phát sinh ở TK chưa có dự toán (để biết còn sót khoản nào).
            var other = moves.Where(m => System.Text.RegularExpressions.Regex.IsMatch(m.Account, "^(62|63|64|811)") && !IsCogs(m))
                .Where(m => !est.Any(e => m.Account.StartsWith(e.Account, StringComparison.Ordinal)))
                .GroupBy(m => m.Account).Select(x => new { account = x.Key, name = names.GetValueOrDefault(x.Key), actual = x.Sum(m => m.D - m.C) })
                .Where(x => x.actual != 0).OrderBy(x => x.account).ToList();
            return Results.Ok(new { lines, other });
        }).RequirePerm(Perm.ReportView);

        g.MapPut("/{id:int}/estimates", async (HttpContext ctx, Db db, int id, JobEstimateInput i) =>
        {
            var companyId = ctx.CompanyId();
            var lines = (i.Lines ?? []).Select(l => l with { Account = (l.Account ?? "").Trim() }).ToList();
            if (lines.Any(l => l.Account.Length == 0)) throw new ErpException("Có dòng dự toán chưa chọn TK.");
            if (lines.Any(l => l.Amount < 0 || decimal.Round(l.Amount, 0) != l.Amount)) throw new ErpException("Số dự toán không âm, không có số lẻ.");
            if (lines.Select(l => l.Account).Distinct().Count() != lines.Count) throw new ErpException("Mỗi TK chỉ một dòng dự toán.");
            if (lines.Any(l => !System.Text.RegularExpressions.Regex.IsMatch(l.Account, "^(154|62|63|64|811)")))
                throw new ErpException("Dự toán chi phí chỉ dùng TK 154, 62x, 63x, 64x, 811.");
            var overlap = lines.FirstOrDefault(a => lines.Any(b => b.Account != a.Account && a.Account.StartsWith(b.Account, StringComparison.Ordinal)));
            if (overlap is not null) throw new ErpException($"TK {overlap.Account} nằm trong TK cấp trên đã có dự toán — chỉ dự toán ở một cấp để không cộng trùng.");
            await using var conn = await db.OpenAsync();
            await JobAsync(conn, companyId, id);
            await using var tx = await conn.BeginTransactionAsync();
            var unknown = new List<string>();
            foreach (var l in lines)
                if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from accounts where company_id = @companyId and code = @a)", new { companyId, a = l.Account }, tx))
                    unknown.Add(l.Account);
            if (unknown.Count > 0) throw new ErpException($"TK không có trong hệ thống tài khoản: {string.Join(", ", unknown)}.");
            await conn.ExecuteAsync("delete from job_estimates where company_id = @companyId and job_id = @id", new { companyId, id }, tx);
            foreach (var l in lines)
                await conn.ExecuteAsync("insert into job_estimates(company_id, job_id, account, amount, note) values (@companyId, @id, @Account, @Amount, @note)",
                    new { companyId, id, l.Account, l.Amount, note = l.Note?.Trim() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "job-estimate", id, $"{lines.Count} dòng, {lines.Sum(l => l.Amount):0}");
            await tx.CommitAsync();
            return Results.Ok(new { lines = lines.Count, total = lines.Sum(l => l.Amount) });
        }).RequirePerm(Perm.BudgetEdit);

        // ---- Kết chuyển chi phí dở dang dự án sang giá vốn
        g.MapGet("/{id:int}/cost-transfer", async (HttpContext ctx, Db db, int id, DateTime? date, string? method) =>
            Results.Ok(await TransferPlanAsync(ctx, db, id, (date ?? DateTime.Today).Date, method))).RequirePerm(Perm.ReportView);

        g.MapPost("/{id:int}/cost-transfer", async (HttpContext ctx, Db db, VoucherService vouchers, int id, JobCostTransferInput i) =>
        {
            var companyId = ctx.CompanyId();
            var plan = await TransferPlanAsync(ctx, db, id, i.Date.Date, i.Method);
            var amount = i.Amount ?? plan.Suggested;
            if (amount <= 0) throw new ErpException("Không có chi phí dở dang cần kết chuyển.");
            if (decimal.Round(amount, 0) != amount) throw new ErpException("Số tiền VND không có số lẻ.");
            if (amount > plan.Wip154) throw new ErpException($"Chỉ còn {DebtSettlementEndpoints.Vnd(plan.Wip154)} chi phí dở dang trên TK 154 của dự án.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var desc = string.IsNullOrWhiteSpace(i.Description) ? $"Kết chuyển giá vốn dự án {plan.Code}" : i.Description.Trim();
            var vid = await vouchers.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), new VoucherInput("PK", null, i.Date.Date, null, null, null, null, null,
                desc, "VND", 1, null, null, 0, true, [new("632", "154", amount, desc, null, id)]));
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { id = vid, voucher_no = no, amount });
        }).RequirePerm(Perm.VoucherPost);

        // ---- Tình hình thực hiện dự án (luỹ kế đến ngày)
        api.MapGroup("/reports").RequireAuthorization().CompanyScope().MapGet("/project-progress", async (HttpContext ctx, Db db, DateTime? asOf, string? status) =>
        {
            var companyId = ctx.CompanyId();
            var d = (asOf ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            var jobs = (await conn.QueryAsync<Job>("""
                select j.id as "Id", j.code as "Code", j.name as "Name", j.status as "Status", p.name as "PartnerName", j.contract_value as "ContractValue",
                       j.start_date::timestamp as "StartDate", j.end_date::timestamp as "EndDate"
                from jobs j left join partners p on p.id = j.partner_id
                where j.company_id = @companyId and (@status::text is null or j.status = @status) order by j.code
                """, new { companyId, status })).ToList();
            var est = (await conn.QueryAsync<Est>("""
                select job_id as "JobId", account as "Account", amount as "Amount", note as "Note" from job_estimates where company_id = @companyId
                """, new { companyId })).ToLookup(x => x.JobId);
            var moves = (await MovesAsync(conn, companyId, d, null)).ToLookup(m => m.JobId);
            var wip = (await conn.QueryAsync<(int JobId, decimal Wip)>("""
                select job_id, sum(v) from (
                    select job_id, debit - credit as v from ledger_entries
                    where company_id = @companyId and job_id is not null and account ~ '^(154|62)' and posting_date <= @d::date
                    union all
                    select job_id, material + labor + machine + overhead from wip_openings where company_id = @companyId and job_id is not null
                    union all
                    -- Số dư đầu kỳ 154 ghi theo vụ việc (245) — chỉ khi chưa khai dở dang đầu kỳ theo đối tượng (128), như tính giá thành.
                    select job_id, debit - credit from opening_balances where company_id = @companyId and job_id is not null and account like '154%'
                      and not exists(select 1 from wip_openings w where w.company_id = @companyId)
                ) x group by job_id
                """, new { companyId, d })).ToDictionary(x => x.JobId, x => x.Wip);
            return Results.Ok(jobs.Select(j =>
            {
                var m = moves[j.Id].ToList();
                var e = est[j.Id].ToList();
                var revenue = m.Where(x => System.Text.RegularExpressions.Regex.IsMatch(x.Account, Revenue)).Sum(x => x.C - x.D);
                var plCost = m.Where(x => System.Text.RegularExpressions.Regex.IsMatch(x.Account, PlCost)).Sum(x => x.D - x.C);
                var estimate = e.Sum(x => x.Amount);
                var spent = e.Sum(x => Actual(m, x.Account));
                decimal? Rate(decimal a, decimal b) => b == 0 ? null : decimal.Round(a * 100 / b, 1);
                var billed = Rate(revenue, j.ContractValue);
                var costRate = Rate(spent, estimate);
                var warnings = new List<string>();
                if (estimate > 0 && spent > estimate) warnings.Add($"Vượt dự toán {DebtSettlementEndpoints.Vnd(spent - estimate)}");
                if (j.ContractValue > 0 && revenue > j.ContractValue) warnings.Add("Doanh thu vượt giá trị hợp đồng");
                if (j.Status is "active" or "planned" && j.EndDate is DateTime end && end < d) warnings.Add($"Quá hạn {(d - end).Days} ngày");
                if (costRate is decimal cr && billed is decimal br && cr - br >= 20) warnings.Add("Chi phí đi trước doanh thu ≥ 20 điểm %");
                return new
                {
                    id = j.Id, code = j.Code, name = j.Name, status = j.Status, partner_name = j.PartnerName, end_date = j.EndDate,
                    days_left = j.EndDate is DateTime ed && j.Status is "active" or "planned" ? (ed - d).Days : (int?)null,
                    contract_value = j.ContractValue, estimate, revenue, billed_rate = billed, spent, cost_rate = costRate,
                    wip = wip.GetValueOrDefault(j.Id), pl_cost = plCost, profit = revenue - plCost,
                    expected_profit = j.ContractValue > 0 && estimate > 0 ? j.ContractValue - estimate : (decimal?)null,
                    expected_margin = j.ContractValue > 0 && estimate > 0 ? Rate(j.ContractValue - estimate, j.ContractValue) : null,
                    warnings = string.Join("; ", warnings),
                };
            }));
        }).RequirePerm(Perm.ReportView);
    }

    private sealed record TransferPlan(int JobId, string Code, decimal ContractValue, decimal Estimate, decimal Revenue, decimal Wip154, decimal Recognized,
        string Method, decimal Target, decimal Suggested);

    /// <summary>
    /// Đề xuất số kết chuyển: "all" = toàn bộ số dư 154 của dự án; "revenue" = dự toán × doanh thu luỹ kế / giá trị hợp đồng − giá vốn đã kết chuyển
    /// (không vượt số dư 154).
    /// </summary>
    private static async Task<TransferPlan> TransferPlanAsync(HttpContext ctx, Db db, int id, DateTime d, string? method)
    {
        var companyId = ctx.CompanyId();
        var mth = method is "revenue" ? "revenue" : "all";
        await using var conn = await db.OpenAsync();
        var job = await JobAsync(conn, companyId, id);
        var moves = await MovesAsync(conn, companyId, d, id);
        var revenue = moves.Where(x => System.Text.RegularExpressions.Regex.IsMatch(x.Account, Revenue)).Sum(x => x.C - x.D);
        var wip154 = await conn.ExecuteScalarAsync<decimal>("""
            select coalesce((select sum(debit - credit) from ledger_entries
                             where company_id = @companyId and job_id = @id and account like '154%' and posting_date <= @d::date), 0)
                 + coalesce((select sum(material + labor + machine + overhead) from wip_openings where company_id = @companyId and job_id = @id), 0)
                 + coalesce((select sum(debit - credit) from opening_balances where company_id = @companyId and job_id = @id and account like '154%'
                              and not exists(select 1 from wip_openings w where w.company_id = @companyId)), 0)
            """, new { companyId, id, d });
        var recognized = moves.Where(IsCogs).Sum(x => x.D - x.C);
        var estimate = (await EstimatesAsync(conn, companyId, id)).Sum(x => x.Amount);
        decimal target;
        if (mth == "revenue")
        {
            if (job.ContractValue <= 0) throw new ErpException("Dự án chưa có giá trị hợp đồng để kết chuyển theo tỷ lệ doanh thu.");
            if (estimate <= 0) throw new ErpException("Dự án chưa có dự toán chi phí để kết chuyển theo tỷ lệ doanh thu.");
            target = decimal.Round(estimate * Math.Min(revenue / job.ContractValue, 1), 0, MidpointRounding.AwayFromZero);
        }
        else target = recognized + wip154;
        var suggested = Math.Max(Math.Min(target - recognized, wip154), 0);
        return new TransferPlan(id, job.Code, job.ContractValue, estimate, revenue, wip154, recognized, mth, target, suggested);
    }

    private static bool IsCogs(Move m) => m.Account.StartsWith("632") && (m.Contra ?? "").StartsWith("154");

    /// <summary>Thực hiện theo một TK dự toán (tiền tố): phát sinh Nợ − Có, không tính kết chuyển (KC, GT) và chuyển dở dang 154 → 632.</summary>
    private static decimal Actual(IEnumerable<Move> moves, string account)
        => moves.Where(m => m.Account.StartsWith(account, StringComparison.Ordinal) && !(account.StartsWith("63") && IsCogs(m))).Sum(m => m.D - m.C);

    private static async Task<List<Move>> MovesAsync(System.Data.IDbConnection conn, int companyId, DateTime d, int? jobId)
        => (await conn.QueryAsync<Move>("""
            select job_id as "JobId", account as "Account", contra_account as "Contra", sum(debit) as "D", sum(credit) as "C"
            from ledger_entries
            where company_id = @companyId and job_id is not null and (@jobId::int is null or job_id = @jobId)
              and voucher_type not in ('KC', 'GT') and posting_date <= @d::date
            group by job_id, account, contra_account
            """, new { companyId, d, jobId })).ToList();

    private static async Task<List<Est>> EstimatesAsync(System.Data.IDbConnection conn, int companyId, int jobId)
        => (await conn.QueryAsync<Est>("""
            select job_id as "JobId", account as "Account", amount as "Amount", note as "Note" from job_estimates
            where company_id = @companyId and job_id = @jobId order by account
            """, new { companyId, jobId })).ToList();

    private static async Task<Job> JobAsync(System.Data.IDbConnection conn, int companyId, int id)
        => await conn.QuerySingleOrDefaultAsync<Job>("""
            select j.id as "Id", j.code as "Code", j.name as "Name", j.status as "Status", null as "PartnerName", j.contract_value as "ContractValue",
                   j.start_date::timestamp as "StartDate", j.end_date::timestamp as "EndDate"
            from jobs j where j.id = @id and j.company_id = @companyId
            """, new { id, companyId }) ?? throw new ErpException("Không tìm thấy dự án.", 404);
}
