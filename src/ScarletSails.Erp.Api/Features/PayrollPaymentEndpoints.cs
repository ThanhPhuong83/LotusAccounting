using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record PayrollPayItem(string Kind, decimal Amount);

/// <param name="CashAccount">111x lập phiếu chi, 112x lập giấy báo nợ (kèm TK ngân hàng).</param>
public sealed record PayrollPayInput(int Year, int Month, string CashAccount, int? BankAccountId, DateTime Date, string? Description, List<PayrollPayItem> Items);

/// <summary>
/// Tiền lương: trả lương và nộp bảo hiểm, kinh phí công đoàn, thuế TNCN theo từng kỳ lương đã hạch toán (phải trả — đã trả — còn lại),
/// tổng hợp chi phí tiền lương theo bộ phận và tháng.
/// </summary>
public static class PayrollPaymentEndpoints
{
    /// <summary>Khoản thanh toán → TK nợ phải trả + tên.</summary>
    internal static readonly Dictionary<string, (string Account, string Name)> Kinds = new()
    {
        ["salary"] = (PayrollRules.Payable, "Tiền lương"),
        ["si"] = (PayrollRules.Si, "BHXH"),
        ["hi"] = (PayrollRules.Hi, "BHYT"),
        ["ui"] = (PayrollRules.Ui, "BHTN"),
        ["union"] = (PayrollRules.Union, "Kinh phí công đoàn"),
        ["pit"] = (PayrollRules.PitAcc, "Thuế TNCN"),
    };

    private sealed record Due(int Year, int Month, decimal Salary, decimal Si, decimal Hi, decimal Ui, decimal Union, decimal Pit);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/payroll").RequireAuthorization().CompanyScope();

        g.MapGet("/payments/status", async (HttpContext ctx, Db db, int year) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var dues = (await DuesAsync(conn, null, companyId, year, null)).ToList();
            var paid = (await conn.QueryAsync<(int Month, string Kind, decimal Amount)>("""
                select p.month, p.kind, sum(p.amount) from payroll_payments p join vouchers v on v.id = p.voucher_id and v.status = 'posted'
                where p.company_id = @companyId and p.year = @year group by 1, 2
                """, new { companyId, year })).ToList();
            decimal P(int m, string k) => paid.Where(x => x.Month == m && x.Kind == k).Sum(x => x.Amount);
            var rows = dues.Select(d =>
            {
                var due = new Dictionary<string, decimal> { ["salary"] = d.Salary, ["si"] = d.Si, ["hi"] = d.Hi, ["ui"] = d.Ui, ["union"] = d.Union, ["pit"] = d.Pit };
                return new
                {
                    year = d.Year, month = d.Month,
                    items = Kinds.Keys.Select(k => new { kind = k, name = Kinds[k].Name, account = Kinds[k].Account, due = due[k], paid = P(d.Month, k), left = due[k] - P(d.Month, k) }),
                };
            }).ToList();
            // Số dư cuối năm trên sổ cái các TK phải trả (để đối chiếu với tổng còn phải trả theo kỳ).
            var end = new DateTime(year, 12, 31);
            var balances = (await PeriodEndService.Balances(conn, null, companyId, end, []))
                .Where(b => Kinds.Values.Any(k => b.Account.StartsWith(k.Account)))
                .GroupBy(b => Kinds.First(k => b.Account.StartsWith(k.Value.Account)).Key)
                .ToDictionary(x => x.Key, x => -x.Sum(b => b.NetDebit));
            return Results.Ok(new { year, rows, gl_balances = balances });
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/payments", async (HttpContext ctx, Db db, int year) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select p.id, p.year, p.month, p.kind, p.amount, p.voucher_id, v.voucher_no, v.voucher_type, v.voucher_date::timestamp as voucher_date, v.description, v.status
                from payroll_payments p join vouchers v on v.id = p.voucher_id
                where p.company_id = @companyId and p.year = @year order by v.voucher_date, v.voucher_no, p.kind
                """, new { companyId = ctx.CompanyId(), year }));
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/payments", async (HttpContext ctx, Db db, VoucherService vouchers, PayrollPayInput i) =>
        {
            var companyId = ctx.CompanyId();
            var items = (i.Items ?? []).Where(x => x.Amount > 0).ToList();
            if (items.Count == 0) throw new ErpException("Chưa nhập số tiền trả.");
            if (items.Any(x => !Kinds.ContainsKey(x.Kind))) throw new ErpException("Khoản thanh toán không hợp lệ.");
            if (items.Select(x => x.Kind).Distinct().Count() != items.Count) throw new ErpException("Mỗi khoản chỉ một dòng.");
            if (items.Any(x => decimal.Round(x.Amount, 0) != x.Amount)) throw new ErpException("Số tiền VND không có số lẻ.");
            var cash = (i.CashAccount ?? "").Trim();
            if (!cash.StartsWith("111") && !cash.StartsWith("112")) throw new ErpException("TK tiền phải là 111x (tiền mặt) hoặc 112x (ngân hàng).");
            var bank = cash.StartsWith("112");
            if (bank && i.BankAccountId is null) throw new ErpException("Chọn tài khoản ngân hàng.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('payroll:' || @companyId))", new { companyId }, tx);
            var due = (await DuesAsync(conn, tx, companyId, i.Year, i.Month)).FirstOrDefault()
                ?? throw new ErpException($"Tháng {i.Month:00}/{i.Year} chưa hạch toán lương.");
            var paid = (await conn.QueryAsync<(string Kind, decimal Amount)>("""
                select p.kind, sum(p.amount) from payroll_payments p join vouchers v on v.id = p.voucher_id and v.status = 'posted'
                where p.company_id = @companyId and p.year = @Year and p.month = @Month group by 1
                """, new { companyId, i.Year, i.Month }, tx)).ToDictionary(x => x.Kind, x => x.Amount);
            var dueBy = new Dictionary<string, decimal> { ["salary"] = due.Salary, ["si"] = due.Si, ["hi"] = due.Hi, ["ui"] = due.Ui, ["union"] = due.Union, ["pit"] = due.Pit };
            foreach (var it in items)
            {
                var left = dueBy[it.Kind] - paid.GetValueOrDefault(it.Kind);
                if (left <= 0) throw new ErpException($"{Kinds[it.Kind].Name} tháng {i.Month:00}/{i.Year} đã {(it.Kind == "salary" ? "trả" : "nộp")} đủ.");
                if (it.Amount > left)
                    throw new ErpException($"{Kinds[it.Kind].Name} tháng {i.Month:00}/{i.Year} chỉ còn phải {(it.Kind == "salary" ? "trả" : "nộp")} {DebtSettlementEndpoints.Vnd(left)}.");
            }
            var salaryOnly = items.All(x => x.Kind == "salary");
            var desc = string.IsNullOrWhiteSpace(i.Description)
                ? salaryOnly ? $"Trả lương tháng {i.Month:00}/{i.Year}" : $"Nộp {string.Join(", ", items.Select(x => Kinds[x.Kind].Name))} tháng {i.Month:00}/{i.Year}"
                : i.Description.Trim();
            var type = bank ? "BN" : "PC";
            var lines = items.Select(x => new VoucherLineInput(Kinds[x.Kind].Account, cash, x.Amount, $"{(x.Kind == "salary" ? "Trả" : "Nộp")} {Kinds[x.Kind].Name.ToLowerInvariant()} tháng {i.Month:00}/{i.Year}", null, null)).ToList();
            var vid = await vouchers.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), new VoucherInput(type, null, i.Date.Date, null, null, null, null, null,
                desc, "VND", 1, bank ? i.BankAccountId : null, cash, 0, true, lines));
            foreach (var it in items)
                await conn.ExecuteAsync("""
                    insert into payroll_payments(company_id, year, month, kind, voucher_id, amount, created_by)
                    values (@companyId, @Year, @Month, @Kind, @vid, @Amount, @u)
                    """, new { companyId, i.Year, i.Month, it.Kind, vid, it.Amount, u = ctx.UserId() }, tx);
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { id = vid, voucher_no = no, voucher_type = type, total = items.Sum(x => x.Amount) });
        }).RequirePerm(Perm.VoucherPost);

        // Tổng hợp tiền lương theo bộ phận × tháng: số người, tổng thu nhập, phần DN đóng (BHXH, BHYT, BHTN, KPCĐ), tổng chi phí, thực lĩnh, thuế TNCN.
        api.MapGroup("/reports").RequireAuthorization().CompanyScope().MapGet("/payroll-summary", async (HttpContext ctx, Db db, int year) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select b.month, l.department, l.headcount, l.gross, l.emp_si + l.emp_hi + l.emp_ui as emp_insurance, l.pit, l.other_deduct + l.emp_union as other_deduct,
                       l.co_si + l.co_hi + l.co_ui as co_insurance, l.co_union, l.gross + l.co_si + l.co_hi + l.co_ui + l.co_union as total_cost, l.net
                from payroll_batches b join payroll_batch_lines l on l.batch_id = b.id
                where b.company_id = @companyId and b.year = @year order by b.month, l.department
                """, new { companyId = ctx.CompanyId(), year }));
        }).RequirePerm(Perm.ReportView);
    }

    private static Task<IEnumerable<Due>> DuesAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction? tx, int companyId, int year, int? month)
        => conn.QueryAsync<Due>("""
            select b.year as "Year", b.month as "Month", sum(l.net) as "Salary", sum(l.emp_si + l.co_si) as "Si", sum(l.emp_hi + l.co_hi) as "Hi",
                   sum(l.emp_ui + l.co_ui) as "Ui", sum(l.co_union) as "Union", sum(l.pit) as "Pit"
            from payroll_batches b join payroll_batch_lines l on l.batch_id = b.id
            where b.company_id = @companyId and b.year = @year and (@month::int is null or b.month = @month)
            group by b.year, b.month order by b.month
            """, new { companyId, year, month }, tx);
}
