using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record BudgetLineInput(string Account, int? JobId, string? Label, decimal[] Months, int? ExpenseItemId = null, int? StatCodeId = null);
public sealed record BudgetInput(int Year, string Name, bool IsActive, string? Note, List<BudgetLineInput> Lines);

/// <summary>Dự án (vụ việc có hợp đồng, khách hàng) và ngân sách — thực hiện lấy từ sổ cái theo TK và vụ việc.</summary>
public static class ProjectBudgetEndpoints
{
    private const string Revenue = "^(511|515|711)";
    /// <summary>TK chi phí liên quan dự án: chi phí sản xuất 62x và các TK chi phí vào kết quả (632, 635, 641, 642, 811).</summary>
    private const string Cost = "^(62|63|64|811)";
    /// <summary>Chi phí vào lãi lỗ dự án (đã thành giá vốn / chi phí kỳ). 62x không tính: nó thành giá vốn qua 154 → 155/632.</summary>
    private const string PlCost = "^(63|64|811)";

    public static void Map(RouteGroupBuilder api)
    {
        MapProjects(api.MapGroup("/projects").RequireAuthorization().CompanyScope().RequirePerm(Perm.ReportView));
        MapBudgets(api.MapGroup("/budgets").RequireAuthorization().CompanyScope());
    }

    private sealed record BudgetCell(int? JobId, string Account, int Year, decimal[] Months);

    /// <summary>Dòng ngân sách của các bản đang dùng, các năm giao với kỳ.</summary>
    private static async Task<List<BudgetCell>> ActiveBudget(IDbConnection conn, int companyId, DateTime from, DateTime to)
        => (await conn.QueryAsync<BudgetRow>("""
            select l.job_id as "JobId", l.account as "Account", b.year as "Year",
                   l.m1 as "M1", l.m2 as "M2", l.m3 as "M3", l.m4 as "M4", l.m5 as "M5", l.m6 as "M6",
                   l.m7 as "M7", l.m8 as "M8", l.m9 as "M9", l.m10 as "M10", l.m11 as "M11", l.m12 as "M12"
            from budget_lines l join budgets b on b.id = l.budget_id
            where b.company_id = @companyId and b.is_active and b.year between @y1 and @y2
            """, new { companyId, y1 = from.Year, y2 = to.Year }))
            .Select(r => new BudgetCell(r.JobId, r.Account, r.Year, r.Months)).ToList();

    private static decimal InRange(BudgetCell b, DateTime from, DateTime to)
    {
        decimal s = 0;
        for (var m = 1; m <= 12; m++)
        {
            var d = new DateTime(b.Year, m, 1);
            if (d >= new DateTime(from.Year, from.Month, 1) && d <= to) s += b.Months[m - 1];
        }
        return s;
    }

    // ================================================================ dự án

    private static void MapProjects(RouteGroupBuilder g)
    {
        g.MapGet("/summary", async (HttpContext ctx, Db db, DateTime from, DateTime to, string? status) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var jobs = (await conn.QueryAsync<ProjectRow>("""
                select j.id as "Id", j.code as "Code", j.name as "Name", j.status as "Status", j.manager as "Manager",
                       p.name as "PartnerName", j.contract_value as "ContractValue",
                       j.start_date::timestamp as "StartDate", j.end_date::timestamp as "EndDate"
                from jobs j left join partners p on p.id = j.partner_id
                where j.company_id = @companyId and (@status::text is null or j.status = @status)
                order by j.code
                """, new { companyId, status })).ToList();
            // Phát sinh theo dự án × TK; bỏ kết chuyển cuối kỳ (KC) và kết chuyển giá thành (GT) — chỉ là chuyển chi phí giữa các TK.
            var moves = (await conn.QueryAsync<(int JobId, string Account, decimal D, decimal C)>($"""
                select job_id, account, sum(debit), sum(credit) from ledger_entries
                where company_id = @companyId and job_id is not null and voucher_type not in ('KC', 'GT')
                  and posting_date between @from::date and @to::date and (account ~ '{Revenue}' or account ~ '{Cost}')
                group by job_id, account
                """, new { companyId, from = from.Date, to = to.Date })).ToLookup(m => m.JobId);
            // Chi phí dở dang đến cuối kỳ: số dư 154 + 62x chưa kết chuyển.
            var wip = (await conn.QueryAsync<(int JobId, decimal Wip)>("""
                select job_id, sum(debit - credit) from ledger_entries
                where company_id = @companyId and job_id is not null and account ~ '^(154|62)' and posting_date <= @to::date
                group by job_id
                """, new { companyId, to = to.Date })).ToDictionary(w => w.JobId, w => w.Wip);
            var budget = (await ActiveBudget(conn, companyId, from, to)).Where(b => b.JobId != null).ToList();
            return Results.Ok(jobs.Select(r =>
            {
                var m = moves[r.Id].ToList();
                decimal Sum(string pattern, bool income) => m.Where(x => System.Text.RegularExpressions.Regex.IsMatch(x.Account, pattern))
                    .Sum(x => income ? x.C - x.D : x.D - x.C);
                var revenue = Sum(Revenue, true);
                var cost = Sum(PlCost, false);
                var production = Sum("^62", false);
                var mine = budget.Where(b => b.JobId == r.Id).ToList();
                var bRev = mine.Where(b => BudgetRules.IsIncome(b.Account)).Sum(b => InRange(b, from, to));
                var costBudget = mine.Where(b => !BudgetRules.IsIncome(b.Account)).ToList();
                var bCost = costBudget.Sum(b => InRange(b, from, to));
                // % thực hiện ngân sách chi phí: chỉ so trên các TK có lập ngân sách (ngân sách ở 62x so với 62x, ở 632 so với 632…)
                // → không cộng hai lần chi phí sản xuất và giá vốn của chính hàng đó.
                var prefixes = costBudget.Select(b => b.Account).Distinct().ToList();
                var budgetedActual = m.Where(x => prefixes.Any(pf => x.Account.StartsWith(pf, StringComparison.Ordinal))).Sum(x => x.D - x.C);
                var profit = revenue - cost;
                return new
                {
                    id = r.Id, code = r.Code, name = r.Name, status = r.Status, manager = r.Manager, partner_name = r.PartnerName,
                    contract_value = r.ContractValue, start_date = r.StartDate, end_date = r.EndDate,
                    revenue, cost, profit, production, wip = wip.GetValueOrDefault(r.Id),
                    margin = revenue == 0 ? (decimal?)null : decimal.Round(profit * 100 / revenue, 1),
                    budget_revenue = bRev, budget_cost = bCost, budget_actual = budgetedActual,
                    cost_rate = BudgetRules.Rate(bCost, budgetedActual),
                    billed_rate = BudgetRules.Rate(r.ContractValue, revenue),
                };
            }));
        });

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id, DateTime from, DateTime to) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var job = await conn.QuerySingleOrDefaultAsync("""
                select j.id, j.code, j.name, j.status, j.manager, j.contract_value, j.note, p.name as partner_name,
                       j.start_date::timestamp as start_date, j.end_date::timestamp as end_date
                from jobs j left join partners p on p.id = j.partner_id where j.id = @id and j.company_id = @companyId
                """, new { id, companyId }) ?? throw new ErpException("Không tìm thấy dự án.", 404);
            var byAccount = (await conn.QueryAsync<AccRow>($"""
                select e.account as "Account", a.name as "Name", sum(e.debit) as "Debit", sum(e.credit) as "Credit"
                from ledger_entries e left join accounts a on a.company_id = e.company_id and a.code = e.account
                where e.company_id = @companyId and e.job_id = @id and e.voucher_type not in ('KC', 'GT')
                  and e.posting_date between @from::date and @to::date and (e.account ~ '{Revenue}' or e.account ~ '{Cost}')
                group by e.account, a.name order by e.account
                """, new { companyId, id, from = from.Date, to = to.Date })).ToList();
            var budget = (await ActiveBudget(conn, companyId, from, to)).Where(b => b.JobId == id).ToList();
            var names = (await conn.QueryAsync<(string Code, string Name)>("select code, name from accounts where company_id = @companyId", new { companyId }))
                .ToDictionary(a => a.Code, a => a.Name);
            // Ngân sách theo tiền tố: dòng TK cấp trên (vd 627) gom thực hiện của mọi TK con; TK phát sinh không có ngân sách hiện riêng.
            var planned = budget.GroupBy(b => b.Account).OrderBy(x => x.Key).Select(x => new
            {
                account = x.Key, name = names.GetValueOrDefault(x.Key), income = BudgetRules.IsIncome(x.Key),
                actual = byAccount.Where(a => a.Account.StartsWith(x.Key)).Sum(a => BudgetRules.Actual(x.Key, a.Debit, a.Credit)),
                budget = x.Sum(b => InRange(b, from, to)),
            });
            var unplanned = byAccount.Where(a => !budget.Any(b => a.Account.StartsWith(b.Account))).Select(a => new
            {
                account = a.Account, name = a.Name ?? names.GetValueOrDefault(a.Account), income = BudgetRules.IsIncome(a.Account),
                actual = BudgetRules.Actual(a.Account, a.Debit, a.Credit), budget = 0m,
            });
            var lines = planned.Concat(unplanned).OrderBy(l => l.account).ToList();
            var entries = await conn.QueryAsync($"""
                select e.posting_date::timestamp as posting_date, e.voucher_id, e.voucher_type, e.voucher_no, e.account, e.contra_account,
                       e.debit, e.credit, e.description
                from ledger_entries e
                where e.company_id = @companyId and e.job_id = @id and e.voucher_type not in ('KC', 'GT')
                  and e.posting_date between @from::date and @to::date and (e.account ~ '{Revenue}' or e.account ~ '{Cost}')
                order by e.posting_date, e.voucher_no limit 3000
                """, new { companyId, id, from = from.Date, to = to.Date });
            return Results.Ok(new { project = job, lines, entries });
        });
    }

    // ================================================================ ngân sách

    private static void MapBudgets(RouteGroupBuilder g)
    {
        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select b.id, b.year, b.name, b.is_active, b.note, b.created_at,
                       (select count(*) from budget_lines l where l.budget_id = b.id) as line_count,
                       (select coalesce(sum(m1+m2+m3+m4+m5+m6+m7+m8+m9+m10+m11+m12), 0) from budget_lines l
                        where l.budget_id = b.id and l.account !~ '^[57]') as total_cost,
                       (select coalesce(sum(m1+m2+m3+m4+m5+m6+m7+m8+m9+m10+m11+m12), 0) from budget_lines l
                        where l.budget_id = b.id and l.account ~ '^[57]') as total_income
                from budgets b where b.company_id = @companyId order by b.year desc, b.name
                """, new { companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.ReportView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var head = await conn.QuerySingleOrDefaultAsync("select id, year, name, is_active, note from budgets where id = @id and company_id = @companyId",
                new { id, companyId = ctx.CompanyId() }) ?? throw new ErpException("Không tìm thấy ngân sách.", 404);
            var lines = (await conn.QueryAsync<BudgetRow>("""
                select l.account as "Account", l.job_id as "JobId", l.label as "Label", l.expense_item_id as "ExpenseItemId", l.stat_code_id as "StatCodeId",
                       l.m1 as "M1", l.m2 as "M2", l.m3 as "M3", l.m4 as "M4", l.m5 as "M5", l.m6 as "M6",
                       l.m7 as "M7", l.m8 as "M8", l.m9 as "M9", l.m10 as "M10", l.m11 as "M11", l.m12 as "M12"
                from budget_lines l where l.budget_id = @id order by l.line_no
                """, new { id })).Select(r => new { account = r.Account, job_id = r.JobId, label = r.Label, expense_item_id = r.ExpenseItemId, stat_code_id = r.StatCodeId, months = r.Months });
            return Results.Ok(new { header = head, lines });
        }).RequirePerm(Perm.ReportView);

        g.MapPost("", (HttpContext ctx, Db db, BudgetInput input) => SaveBudget(ctx, db, null, input)).RequirePerm(Perm.BudgetEdit);
        g.MapPut("/{id:int}", (HttpContext ctx, Db db, int id, BudgetInput input) => SaveBudget(ctx, db, id, input)).RequirePerm(Perm.BudgetEdit);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("delete from budgets where id = @id and company_id = @companyId", new { id, companyId = ctx.CompanyId() });
            if (n == 0) throw new ErpException("Không tìm thấy ngân sách.", 404);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "delete", "budgets", id);
            return Results.Ok();
        }).RequirePerm(Perm.BudgetEdit);

        // Gợi ý lập ngân sách từ số thực hiện năm trước (TK doanh thu, chi phí) × (1 + tăng trưởng %).
        g.MapGet("/suggest", async (HttpContext ctx, Db db, int year, decimal? growth) =>
        {
            var companyId = ctx.CompanyId();
            var k = 1 + (growth ?? 0) / 100;
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync<(string Account, string Name, int Month, decimal D, decimal C)>("""
                select e.account, a.name, extract(month from e.posting_date)::int, sum(e.debit), sum(e.credit)
                from ledger_entries e join accounts a on a.company_id = e.company_id and a.code = e.account
                where e.company_id = @companyId and extract(year from e.posting_date) = @prev and e.voucher_type not in ('KC', 'GT')
                  and e.account ~ '^(5|6|7|8)' and e.account !~ '^(911|154)'
                group by e.account, a.name, 3
                """, new { companyId, prev = year - 1 });
            var lines = rows.GroupBy(r => (r.Account, r.Name)).OrderBy(x => x.Key.Account).Select(x =>
            {
                var months = new decimal[12];
                foreach (var r in x) months[r.Month - 1] = decimal.Round(BudgetRules.Actual(x.Key.Account, r.D, r.C) * k / 1000, 0, MidpointRounding.AwayFromZero) * 1000;  // tròn nghìn đồng
                return new { account = x.Key.Account, job_id = (int?)null, label = x.Key.Name, months };
            }).Where(l => l.months.Any(m => m != 0));
            return Results.Ok(lines);
        }).RequirePerm(Perm.ReportView);

        // So sánh ngân sách – thực hiện cho các tháng [fromMonth, toMonth] của năm ngân sách.
        g.MapGet("/{id:int}/compare", async (HttpContext ctx, Db db, int id, int? fromMonth, int? toMonth) =>
        {
            var companyId = ctx.CompanyId();
            var (m1, m2) = (fromMonth ?? 1, toMonth ?? 12);
            if (m1 is < 1 or > 12 || m2 is < 1 or > 12 || m2 < m1) throw new ErpException("Khoảng tháng không hợp lệ.");
            await using var conn = await db.OpenAsync();
            var year = await conn.QuerySingleOrDefaultAsync<int?>("select year from budgets where id = @id and company_id = @companyId", new { id, companyId })
                ?? throw new ErpException("Không tìm thấy ngân sách.", 404);
            var lines = (await conn.QueryAsync<BudgetRow>("""
                select l.id as "Id", l.account as "Account", l.job_id as "JobId", l.label as "Label", j.code as "JobCode", a.name as "AccountName",
                       l.expense_item_id as "ExpenseItemId", (select ei.code from expense_items ei where ei.id = l.expense_item_id) as "ExpenseItemCode",
                       l.stat_code_id as "StatCodeId", (select sc.code from stat_codes sc where sc.id = l.stat_code_id) as "StatCode",
                       l.m1 as "M1", l.m2 as "M2", l.m3 as "M3", l.m4 as "M4", l.m5 as "M5", l.m6 as "M6",
                       l.m7 as "M7", l.m8 as "M8", l.m9 as "M9", l.m10 as "M10", l.m11 as "M11", l.m12 as "M12"
                from budget_lines l left join jobs j on j.id = l.job_id
                left join accounts a on a.company_id = @companyId and a.code = l.account
                where l.budget_id = @id order by l.line_no
                """, new { id, companyId })).ToList();
            var actual = (await conn.QueryAsync<(string Account, int? JobId, int? ItemId, int? StatId, int Month, decimal D, decimal C)>("""
                select account, job_id, expense_item_id, stat_code_id, extract(month from posting_date)::int, sum(debit), sum(credit) from ledger_entries
                where company_id = @companyId and extract(year from posting_date) = @year and voucher_type not in ('KC', 'GT')
                group by account, job_id, expense_item_id, stat_code_id, 5
                """, new { companyId, year })).ToList();
            // Khoản mục phí, bộ phận (mã thống kê) của dòng ngân sách gồm cả mã con.
            var (items, stats) = await BudgetControlService.TreesAsync(conn, null, companyId);
            // Cam kết chi còn mở (165): đề nghị mua, đơn mua, đề nghị chi — chỉ dòng chi phí.
            var commits = (await BudgetControlService.CommitmentsAsync(conn, null, companyId)).Where(c => c.Year == year && c.Month >= m1 && c.Month <= m2).ToList();
            var rows = lines.Select(l =>
            {
                var income = BudgetRules.IsIncome(l.Account);
                var def = new BudgetLineDef(l.Id, year, 0, l.Account, l.JobId, l.ExpenseItemId, l.StatCodeId, l.Months);
                var monthsActual = new decimal[12];
                foreach (var a in actual.Where(a => a.Account.StartsWith(l.Account) && (l.JobId is null || a.JobId == l.JobId)
                                                    && (l.ExpenseItemId is not int ei || items.Under(a.ItemId, ei))
                                                    && (l.StatCodeId is not int sc || stats.Under(a.StatId, sc))))
                    monthsActual[a.Month - 1] += BudgetRules.Actual(l.Account, a.D, a.C);
                var plan = l.Months.Skip(m1 - 1).Take(m2 - m1 + 1).Sum();
                var act = monthsActual.Skip(m1 - 1).Take(m2 - m1 + 1).Sum();
                var committed = income ? 0 : commits.Where(c => BudgetControl.Matches(def, c, items, stats)).Sum(c => c.Amount);
                return new
                {
                    id = l.Id, account = l.Account, account_name = l.AccountName, label = l.Label ?? l.AccountName, job_code = l.JobCode,
                    expense_item_code = l.ExpenseItemCode, stat_code = l.StatCode,
                    income, budget = plan, actual = act, diff = act - plan,
                    rate = BudgetRules.Rate(plan, act), favorable = BudgetRules.Favorable(l.Account, plan, act),
                    committed, available = income ? (decimal?)null : plan - act - committed,
                    budget_months = l.Months, actual_months = monthsActual,
                };
            }).ToList();
            return Results.Ok(new { year, from_month = m1, to_month = m2, rows });
        }).RequirePerm(Perm.ReportView);
    }

    private static async Task<IResult> SaveBudget(HttpContext ctx, Db db, int? id, BudgetInput input)
    {
        var companyId = ctx.CompanyId();
        if (input.Year is < 2000 or > 2100) throw new ErpException("Năm không hợp lệ.");
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 150) throw new ErpException("Tên ngân sách 1–150 ký tự.");
        var lines = input.Lines ?? [];
        if (lines.Count == 0) throw new ErpException("Ngân sách chưa có dòng nào.");
        if (lines.Count > 2000) throw new ErpException("Tối đa 2.000 dòng.");
        if (lines.Any(l => l.Months is null || l.Months.Length != 12)) throw new ErpException("Mỗi dòng phải có đủ 12 tháng.");
        if (lines.Any(l => l.Months.Any(m => decimal.Round(m, 0) != m))) throw new ErpException("Số tiền VND không có số lẻ.");
        var dup = lines.GroupBy(l => (l.Account.Trim(), l.JobId, l.ExpenseItemId, l.StatCodeId)).FirstOrDefault(x => x.Count() > 1);
        if (dup is not null) throw new ErpException($"TK {dup.Key.Item1} bị nhập trùng (cùng vụ việc, khoản mục phí, bộ phận) — gộp thành một dòng.");

        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var codes = (await conn.QueryAsync<string>("select code from accounts where company_id = @companyId and is_active", new { companyId }, tx)).ToHashSet();
        var bad = lines.Select(l => l.Account.Trim()).FirstOrDefault(a => !codes.Contains(a));
        if (bad is not null) throw new ErpException($"TK {bad} không có trong hệ thống tài khoản.");
        var jobIds = lines.Where(l => l.JobId is not null).Select(l => l.JobId!.Value).Distinct().ToArray();
        if (jobIds.Length > 0 && await conn.ExecuteScalarAsync<int>("select count(*) from jobs where company_id = @companyId and id = any(@jobIds)", new { companyId, jobIds }, tx) != jobIds.Length)
            throw new ErpException("Có vụ việc không thuộc đơn vị đang làm việc.");
        var itemIds = lines.Select(l => l.ExpenseItemId).OfType<int>().Distinct().ToArray();
        if (itemIds.Length > 0 && await conn.ExecuteScalarAsync<int>("select count(*) from expense_items where company_id = @companyId and id = any(@itemIds)", new { companyId, itemIds }, tx) != itemIds.Length)
            throw new ErpException("Có khoản mục phí không thuộc đơn vị đang làm việc.");
        var statIds = lines.Select(l => l.StatCodeId).OfType<int>().Distinct().ToArray();
        if (statIds.Length > 0 && await conn.ExecuteScalarAsync<int>("select count(*) from stat_codes where company_id = @companyId and id = any(@statIds)", new { companyId, statIds }, tx) != statIds.Length)
            throw new ErpException("Có mã thống kê (bộ phận) không thuộc đơn vị đang làm việc.");
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from budgets where company_id = @companyId and year = @Year and name = @name and id <> coalesce(@id, 0))",
                new { companyId, input.Year, name = input.Name.Trim(), id }, tx))
            throw new ErpException($"Năm {input.Year} đã có ngân sách tên \"{input.Name.Trim()}\".", 409);

        // Mỗi năm chỉ một bản "đang dùng" để so sánh thực hiện.
        if (input.IsActive)
            await conn.ExecuteAsync("update budgets set is_active = false where company_id = @companyId and year = @Year and id <> coalesce(@id, 0)",
                new { companyId, input.Year, id }, tx);
        if (id is null)
            id = await conn.ExecuteScalarAsync<int>("insert into budgets(company_id, year, name, is_active, note) values (@companyId, @Year, @name, @IsActive, @Note) returning id",
                new { companyId, input.Year, name = input.Name.Trim(), input.IsActive, input.Note }, tx);
        else
        {
            var n = await conn.ExecuteAsync("update budgets set year = @Year, name = @name, is_active = @IsActive, note = @Note where id = @id and company_id = @companyId",
                new { companyId, input.Year, name = input.Name.Trim(), input.IsActive, input.Note, id }, tx);
            if (n == 0) throw new ErpException("Không tìm thấy ngân sách.", 404);
            await conn.ExecuteAsync("delete from budget_lines where budget_id = @id", new { id }, tx);
        }
        var no = 0;
        foreach (var l in lines)
        {
            var m = l.Months;
            await conn.ExecuteAsync("""
                insert into budget_lines(budget_id, line_no, account, job_id, label, m1, m2, m3, m4, m5, m6, m7, m8, m9, m10, m11, m12, expense_item_id, stat_code_id)
                values (@id, @no, @account, @JobId, @Label, @a1, @a2, @a3, @a4, @a5, @a6, @a7, @a8, @a9, @a10, @a11, @a12, @ExpenseItemId, @StatCodeId)
                """, new { id, no = ++no, account = l.Account.Trim(), l.JobId, l.ExpenseItemId, l.StatCodeId, Label = string.IsNullOrWhiteSpace(l.Label) ? null : l.Label.Trim(),
                    a1 = m[0], a2 = m[1], a3 = m[2], a4 = m[3], a5 = m[4], a6 = m[5], a7 = m[6], a8 = m[7], a9 = m[8], a10 = m[9], a11 = m[10], a12 = m[11] }, tx);
        }
        await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "save", "budgets", id, $"{input.Year} {input.Name.Trim()} {lines.Count} dòng");
        await tx.CommitAsync();
        return Results.Ok(new { id });
    }

    private sealed record ProjectRow(int Id, string Code, string Name, string Status, string? Manager, string? PartnerName, decimal ContractValue,
        DateTime? StartDate, DateTime? EndDate);
    private sealed record AccRow(string Account, string? Name, decimal Debit, decimal Credit);

    private sealed class BudgetRow
    {
        public string Account { get; set; } = "";
        public int? JobId { get; set; }
        public int Year { get; set; }
        public string? Label { get; set; }
        public string? JobCode { get; set; }
        public string? AccountName { get; set; }
        public int? ExpenseItemId { get; set; }
        public string? ExpenseItemCode { get; set; }
        public int Id { get; set; }
        public int? StatCodeId { get; set; }
        public string? StatCode { get; set; }
        public decimal M1 { get; set; } public decimal M2 { get; set; } public decimal M3 { get; set; } public decimal M4 { get; set; }
        public decimal M5 { get; set; } public decimal M6 { get; set; } public decimal M7 { get; set; } public decimal M8 { get; set; }
        public decimal M9 { get; set; } public decimal M10 { get; set; } public decimal M11 { get; set; } public decimal M12 { get; set; }
        public decimal[] Months => [M1, M2, M3, M4, M5, M6, M7, M8, M9, M10, M11, M12];
    }
}
