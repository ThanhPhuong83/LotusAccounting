using System.Globalization;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record ReverseInput(DateTime Date, string? Description);

/// <summary>
/// Phân hệ Tổng hợp: lọc tìm số liệu (tổng hợp phát sinh theo đối tượng / vụ việc / tiểu khoản / khế ước, theo TK đối ứng),
/// chứng từ ghi sổ + sổ đăng ký, kết quả kinh doanh theo vụ việc, phân tích báo cáo tài chính, ghi sổ hàng loạt, bút toán huỷ (đảo).
/// </summary>
public static class GeneralExtraEndpoints
{
    private sealed record SumRow(string? K, decimal Op, decimal Dr, decimal Cr);
    private sealed record CtgsLine(DateTime Month, string VoucherType, string Debit, string Credit, decimal Amount, int Vouchers);
    private sealed record PlRow(int? JobId, decimal Rev, decimal Ded, decimal Cogs, decimal FinIn, decimal FinExp, decimal Sell, decimal Admin,
        decimal OtherIn, decimal OtherExp);
    private sealed record OrigLine(string DebitAccount, string CreditAccount, decimal Amount, string? Description, int? PartnerId, int? JobId, int? LoanId, decimal AmountVnd = 0, bool FxAdjust = false, string? FxContra = null, int? ExpenseItemId = null, int? StatCodeId = null);
    private sealed record OrigHead(string VoucherType, string VoucherNo, string Status, int? PartnerId, string? Description, string Currency,
        decimal ExchangeRate, long? ReversalOf);

    private static void CheckRange(DateTime from, DateTime to)
    {
        if (to.Date < from.Date) throw new ErpException("Đến ngày phải sau Từ ngày.");
        if ((to - from).TotalDays > 3700) throw new ErpException("Khoảng thời gian tối đa 10 năm.");
    }

    private static (decimal D, decimal C) Split(decimal net) => net >= 0 ? (net, 0) : (0, -net);

    /// <summary>
    /// Tổng hợp theo mã thống kê dạng cây: mã cha có mã con phát sinh thành dòng nhóm (is_group, cộng cả mã con — không vào dòng tổng cộng), số hạch toán
    /// thẳng vào mã cha thành dòng riêng ngay dưới; mã không con là dòng thường. level = độ sâu (0 = gốc). Dòng không mã ở cuối.
    /// </summary>
    private static async Task<List<object>> StatTreeAsync(System.Data.IDbConnection conn, int companyId, List<(string? K, decimal Op, decimal Dr, decimal Cr)> sums,
        bool showZero, string empty)
    {
        var codes = (await conn.QueryAsync<(int Id, string Code, string Name, int? ParentId)>(
            "select id, code, name, parent_id from stat_codes where company_id = @companyId", new { companyId })).ToList();
        var own = sums.Where(s => s.K is not null).ToDictionary(s => s.K!, s => (s.Op, s.Dr, s.Cr));
        var kids = codes.ToLookup(c => c.ParentId);
        object Row(string? key, string code, string name, int level, bool group, decimal op, decimal dr, decimal cr)
        {
            var (od, oc) = Split(op);
            var (cd, cc) = Split(op + dr - cr);
            return new { key, code, name, level, is_group = group, opening_debit = od, opening_credit = oc, debit = dr, credit = cr, closing_debit = cd, closing_credit = cc };
        }
        bool Shown(decimal op, decimal dr, decimal cr) => showZero || op != 0 || dr != 0 || cr != 0;
        (List<object> Rows, decimal Op, decimal Dr, decimal Cr) Walk((int Id, string Code, string Name, int? ParentId) c, int level)
        {
            var (op, dr, cr) = own.GetValueOrDefault(c.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var sub = level < 20 ? kids[c.Id].OrderBy(k => k.Code, StringComparer.Ordinal).Select(k => Walk(k, level + 1)).Where(w => w.Rows.Count > 0).ToList() : [];
            var key = c.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (sub.Count == 0)
                return (Shown(op, dr, cr) ? [Row(key, c.Code, c.Name, level, false, op, dr, cr)] : [], op, dr, cr);
            var (gop, gdr, gcr) = (op + sub.Sum(w => w.Op), dr + sub.Sum(w => w.Dr), cr + sub.Sum(w => w.Cr));
            var rows = new List<object> { Row("g" + key, c.Code, c.Name, level, true, gop, gdr, gcr) };
            if (op != 0 || dr != 0 || cr != 0) rows.Add(Row(key, c.Code, c.Name + " (hạch toán thẳng vào mã này)", level + 1, false, op, dr, cr));
            foreach (var w in sub) rows.AddRange(w.Rows);
            return (rows, gop, gdr, gcr);
        }
        var result = kids[null].OrderBy(k => k.Code, StringComparer.Ordinal).SelectMany(c => Walk(c, 0).Rows).ToList();
        var none = sums.FirstOrDefault(s => s.K is null);
        if (sums.Any(s => s.K is null) && Shown(none.Op, none.Dr, none.Cr)) result.Add(Row(null, "", empty, 0, false, none.Op, none.Dr, none.Cr));
        return result;
    }

    public static void Map(RouteGroupBuilder api)
    {
        var r = api.MapGroup("/reports").RequireAuthorization().CompanyScope().RequirePerm(Perm.ReportView);

        // Tổng hợp phát sinh theo đối tượng / vụ việc / tiểu khoản / khế ước của một TK (tiền tố). Nhóm theo tiểu khoản + bỏ trống TK = số dư mọi TK.
        r.MapGet("/account-summary", async (HttpContext ctx, Db db, string? account, string groupBy, DateTime from, DateTime to, bool? showZero, bool? tree) =>
        {
            CheckRange(from, to);
            var by = groupBy is "partner" or "job" or "loan" or "stat" ? groupBy : "account";
            var acc = (account ?? "").Trim();
            if (by != "account" && acc.Length == 0) throw new ErpException("Chọn tài khoản.");
            var companyId = ctx.CompanyId();
            var (ob, le) = by switch
            {
                "partner" => ("partner_id::text", "partner_id::text"),
                "job" => ("null::text", "job_id::text"),
                "loan" => ("null::text", "loan_id::text"),
                "stat" => ("null::text", "stat_code_id::text"),
                _ => ("account", "account"),
            };
            await using var conn = await db.OpenAsync();
            var loanOpen = by == "loan" ? """
                union all select id::text, case when direction = 'lend' then opening_balance else -opening_balance end, 0, 0 from loan_contracts where company_id = @companyId and account like @prefix
                union all select null, coalesce(sum(case when direction = 'lend' then -opening_balance else opening_balance end), 0), 0, 0 from loan_contracts where company_id = @companyId and account like @prefix
                """ : "";
            var sums = (await conn.QueryAsync<SumRow>($"""
                with x as (
                    select {ob} as k, debit - credit as op, 0::numeric as dr, 0::numeric as cr
                    from opening_balances where company_id = @companyId and account like @prefix
                    {loanOpen}
                    union all
                    select {le}, case when posting_date < @from::date then debit - credit else 0 end,
                           case when posting_date >= @from::date then debit else 0 end, case when posting_date >= @from::date then credit else 0 end
                    from ledger_entries where company_id = @companyId and account like @prefix and posting_date <= @to::date
                )
                select k as "K", sum(op) as "Op", sum(dr) as "Dr", sum(cr) as "Cr" from x group by k
                """, new { companyId, prefix = acc + "%", from = from.Date, to = to.Date })).ToList();
            var names = (by switch
            {
                "partner" => await conn.QueryAsync<(string Id, string Code, string Name)>("select id::text, code, name from partners where company_id = @companyId", new { companyId }),
                "job" => await conn.QueryAsync<(string Id, string Code, string Name)>("select id::text, code, name from jobs where company_id = @companyId", new { companyId }),
                "loan" => await conn.QueryAsync<(string Id, string Code, string Name)>(
                    "select id::text, code, coalesce(contract_no, code) from loan_contracts where company_id = @companyId", new { companyId }),
                "stat" => await conn.QueryAsync<(string Id, string Code, string Name)>("select id::text, code, name from stat_codes where company_id = @companyId", new { companyId }),
                _ => await conn.QueryAsync<(string Id, string Code, string Name)>("select code, code, name from accounts where company_id = @companyId", new { companyId }),
            }).ToDictionary(x => x.Id, x => (x.Code, x.Name));
            var empty = by switch { "partner" => "(không đối tượng)", "job" => "(không vụ việc)", "loan" => "(chưa ghi khế ước)", "stat" => "(không mã thống kê)", _ => "" };
            if (by == "stat" && tree == true) return Results.Ok(await StatTreeAsync(conn, companyId, sums.Select(s => (s.K, s.Op, s.Dr, s.Cr)).ToList(), showZero == true, empty));
            var rows = sums.Select(s =>
            {
                var (code, name) = s.K is { } k && names.TryGetValue(k, out var n) ? n : (s.K ?? "", empty);
                var (od, oc) = Split(s.Op);
                var (cd, cc) = Split(s.Op + s.Dr - s.Cr);
                return new { key = s.K, code, name, opening_debit = od, opening_credit = oc, debit = s.Dr, credit = s.Cr, closing_debit = cd, closing_credit = cc };
            })
            .Where(x => showZero == true || x.opening_debit != 0 || x.opening_credit != 0 || x.debit != 0 || x.credit != 0)
            .OrderBy(x => x.key is null).ThenBy(x => x.code, StringComparer.Ordinal)
            .ToList();
            return Results.Ok(rows);
        });

        // Tổng hợp phát sinh theo tài khoản và tài khoản đối ứng.
        r.MapGet("/contra-summary", async (HttpContext ctx, Db db, string? account, DateTime from, DateTime to) =>
        {
            CheckRange(from, to);
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select l.account, a.name as account_name, l.contra_account, c.name as contra_name, sum(l.debit) as debit, sum(l.credit) as credit,
                       count(distinct l.voucher_id) as vouchers
                from ledger_entries l
                left join accounts a on a.company_id = l.company_id and a.code = l.account
                left join accounts c on c.company_id = l.company_id and c.code = l.contra_account
                where l.company_id = @companyId and l.account like @prefix and l.posting_date between @from::date and @to::date
                group by 1, 2, 3, 4 order by 1, 3
                """, new { companyId = ctx.CompanyId(), prefix = (account ?? "").Trim() + "%", from = from.Date, to = to.Date }));
        });

        // Chứng từ ghi sổ (mẫu S02a-DN): mỗi tháng × loại chứng từ một CTGS, gộp theo cặp TK; kèm sổ đăng ký CTGS (S02b-DN).
        r.MapGet("/ctgs", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            CheckRange(from, to);
            await using var conn = await db.OpenAsync();
            var lines = (await conn.QueryAsync<CtgsLine>("""
                select date_trunc('month', v.posting_date)::timestamp as "Month", v.voucher_type as "VoucherType", l.debit_account as "Debit",
                       l.credit_account as "Credit", sum(l.amount_vnd) as "Amount", count(distinct v.id)::int as "Vouchers"
                from voucher_lines l join vouchers v on v.id = l.voucher_id
                where v.company_id = @companyId and v.status = 'posted' and v.posting_date between @from::date and @to::date and l.amount_vnd <> 0
                group by 1, 2, 3, 4 order by 1, 2, 3, 4
                """, new { companyId = ctx.CompanyId(), from = from.Date, to = to.Date })).ToList();
            var counts = (await conn.QueryAsync<(DateTime Month, string Type, int N)>("""
                select date_trunc('month', posting_date)::timestamp, voucher_type, count(*)::int from vouchers
                where company_id = @companyId and status = 'posted' and posting_date between @from::date and @to::date group by 1, 2
                """, new { companyId = ctx.CompanyId(), from = from.Date, to = to.Date })).ToDictionary(x => (x.Month, x.Type), x => x.N);
            static string Name(string t) => VoucherTypes.All.FirstOrDefault(x => x.Code == t)?.Name ?? TradeTypes.All.FirstOrDefault(x => x.Code == t)?.Name ?? t;
            var list = lines.GroupBy(l => (l.Month, l.VoucherType)).OrderBy(g => g.Key.Month).ThenBy(g => g.Key.VoucherType).Select((g, i) => new
            {
                no = $"{g.Key.VoucherType}-{g.Key.Month:MM}/{g.Key.Month:yyyy}", seq = i + 1, date = g.Key.Month.AddMonths(1).AddDays(-1),
                voucher_type = g.Key.VoucherType, summary = $"{Name(g.Key.VoucherType)} tháng {g.Key.Month:MM}/{g.Key.Month:yyyy}",
                total = g.Sum(x => x.Amount), vouchers = counts.GetValueOrDefault((g.Key.Month, g.Key.VoucherType)),
                lines = g.Select(x => new { debit = x.Debit, credit = x.Credit, amount = x.Amount }),
            }).ToList();
            return Results.Ok(list);
        });

        // Kết quả kinh doanh theo vụ việc / bộ phận (không tính bút toán kết chuyển KC).
        r.MapGet("/pl-by-job", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            CheckRange(from, to);
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync<PlRow>("""
                select job_id as "JobId",
                       sum(case when account like '511%' then credit - debit else 0 end) as "Rev",
                       sum(case when account like '521%' then debit - credit else 0 end) as "Ded",
                       sum(case when account like '632%' then debit - credit else 0 end) as "Cogs",
                       sum(case when account like '515%' then credit - debit else 0 end) as "FinIn",
                       sum(case when account like '635%' then debit - credit else 0 end) as "FinExp",
                       sum(case when account like '641%' then debit - credit else 0 end) as "Sell",
                       sum(case when account like '642%' then debit - credit else 0 end) as "Admin",
                       sum(case when account like '711%' then credit - debit else 0 end) as "OtherIn",
                       sum(case when account like '811%' then debit - credit else 0 end) as "OtherExp"
                from ledger_entries
                where company_id = @companyId and posting_date between @from::date and @to::date and voucher_type <> 'KC'
                  and account ~ '^(511|521|632|515|635|641|642|711|811)'
                group by job_id
                """, new { companyId, from = from.Date, to = to.Date });
            var jobs = (await conn.QueryAsync<(int Id, string Code, string Name)>("select id, code, name from jobs where company_id = @companyId", new { companyId }))
                .ToDictionary(j => j.Id);
            return Results.Ok(rows.Select(x =>
            {
                var net = x.Rev - x.Ded;
                var gross = net - x.Cogs;
                var op = gross + x.FinIn - x.FinExp - x.Sell - x.Admin;
                var other = x.OtherIn - x.OtherExp;
                var j = x.JobId is int id && jobs.TryGetValue(id, out var jj) ? jj : (0, "", "(không vụ việc)");
                return new
                {
                    job_id = x.JobId, job_code = j.Item2, job_name = j.Item3, revenue = x.Rev, deductions = x.Ded, net_revenue = net, cogs = x.Cogs,
                    gross_profit = gross, fin_income = x.FinIn, fin_expense = x.FinExp, selling = x.Sell, admin = x.Admin, operating_profit = op,
                    other_income = x.OtherIn, other_expense = x.OtherExp, other_profit = other, profit_before_tax = op + other,
                };
            }).OrderBy(x => x.job_id is null).ThenBy(x => x.job_code, StringComparer.Ordinal));
        });

        // Phân tích báo cáo tài chính: chỉ số kỳ này (B01 cuối kỳ / đầu năm, B02 trong kỳ) và cùng kỳ năm trước.
        r.MapGet("/financial-ratios", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            CheckRange(from, to);
            var days = (to.Date - from.Date).Days + 1;
            var b01 = await FinancialEndpoints.BuildFinancial(ctx, db, "B01", from, to);
            var b02 = await FinancialEndpoints.BuildFinancial(ctx, db, "B02", from, to);
            var p01 = await FinancialEndpoints.BuildFinancial(ctx, db, "B01", from.AddYears(-1), to.AddYears(-1));
            var cur = FinancialRatios.Compute(b01.Current, b01.Previous, b02.Current, days);
            var prev = FinancialRatios.Compute(p01.Current, p01.Previous, b02.Previous, days);
            return Results.Ok(new
            {
                days,
                rows = cur.Select((c, i) => new
                {
                    group = c.Def.Group, code = c.Def.Code, name = c.Def.Name, unit = c.Def.Unit, formula = c.Def.Formula, hint = c.Def.Hint,
                    current = c.Value, previous = prev[i].Value,
                }),
                basis = new
                {
                    assets = b01.Current.GetValueOrDefault("270"), liabilities = b01.Current.GetValueOrDefault("300"), equity = b01.Current.GetValueOrDefault("400"),
                    revenue = b02.Current.GetValueOrDefault("10"), profit_after_tax = b02.Current.GetValueOrDefault("60"),
                },
            });
        });

        // ---------------- Ghi sổ hàng loạt, bút toán huỷ ----------------
        var v = api.MapGroup("/vouchers").RequireAuthorization().CompanyScope();

        // Chứng từ còn nháp trong khoảng ngày (chứng từ thường và chứng từ hàng hoá) — giao diện ghi sổ lần lượt qua /post của từng loại.
        v.MapGet("/drafts", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            CheckRange(from, to);
            await using var conn = await db.OpenAsync();
            var trade = TradeTypes.All.Select(t => t.Code).ToArray();
            return Results.Ok(await conn.QueryAsync("""
                select v.id, v.voucher_type, v.voucher_no, v.voucher_date, v.posting_date, v.description, coalesce(v.partner_name, p.name) as partner_name,
                       v.total_amount_vnd, v.voucher_type = any(@trade) as is_trade, u.full_name as created_by_name
                from vouchers v left join partners p on p.id = v.partner_id left join users u on u.id = v.created_by
                where v.company_id = @companyId and v.status = 'draft' and v.posting_date between @from::date and @to::date
                order by v.posting_date, v.voucher_no
                """, new { companyId = ctx.CompanyId(), from = from.Date, to = to.Date, trade }));
        }).RequirePerm(Perm.VoucherView);

        v.MapGet("/reversals", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            CheckRange(from, to);
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select r.id, r.voucher_no, r.voucher_date, r.description, r.total_amount_vnd, r.status, o.id as original_id, o.voucher_no as original_no,
                       o.voucher_type as original_type, o.voucher_date as original_date, u.full_name as created_by_name
                from vouchers r join vouchers o on o.id = r.reversal_of left join users u on u.id = r.created_by
                where r.company_id = @companyId and r.voucher_date between @from::date and @to::date
                order by r.voucher_date desc, r.voucher_no desc
                """, new { companyId = ctx.CompanyId(), from = from.Date, to = to.Date }));
        }).RequirePerm(Perm.VoucherView);

        // Tìm chứng từ để huỷ theo số (chứng từ thường đã ghi sổ, chưa bị huỷ).
        v.MapGet("/reversible", async (HttpContext ctx, Db db, string q) =>
        {
            await using var conn = await db.OpenAsync();
            var trade = TradeTypes.All.Select(t => t.Code).ToArray();
            var sys = VoucherTypes.All.Where(t => t.System).Select(t => t.Code).ToArray();
            return Results.Ok(await conn.QueryAsync("""
                select v.id, v.voucher_type, v.voucher_no, v.voucher_date, v.description, v.total_amount_vnd, coalesce(v.partner_name, p.name) as partner_name
                from vouchers v left join partners p on p.id = v.partner_id
                where v.company_id = @companyId and v.status = 'posted' and not (v.voucher_type = any(@trade)) and not (v.voucher_type = any(@sys))
                  and v.reversal_of is null and not exists(select 1 from vouchers r where r.reversal_of = v.id)
                  and (v.voucher_no ilike '%' || @q || '%' or coalesce(v.description, '') ilike '%' || @q || '%')
                order by v.voucher_date desc limit 30
                """, new { companyId = ctx.CompanyId(), q = q.Trim(), trade, sys }));
        }).RequirePerm(Perm.VoucherView);

        v.MapPost("/{id:long}/reverse", async (HttpContext ctx, Db db, VoucherService vouchers, long id, ReverseInput input) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await conn.QuerySingleOrDefaultAsync<OrigHead>("""
                select voucher_type as "VoucherType", voucher_no as "VoucherNo", status as "Status", partner_id as "PartnerId", description as "Description",
                       currency as "Currency", exchange_rate as "ExchangeRate", reversal_of as "ReversalOf"
                from vouchers where id = @id and company_id = @companyId for update
                """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy chứng từ.", 404);
            if (TradeTypes.IsTrade(h.VoucherType))
                throw new ErpException("Chứng từ mua, bán, kho: dùng hàng bán trả lại / trả lại hàng mua, hoặc bỏ ghi sổ chứng từ.");
            if (VoucherTypes.All.FirstOrDefault(t => t.Code == h.VoucherType)?.System == true)
                throw new ErpException("Chứng từ do phần mềm tự lập: chạy lại hoặc huỷ ở màn đã lập ra nó.");
            if (h.Status != "posted") throw new ErpException("Chỉ huỷ được chứng từ đã ghi sổ (chứng từ nháp thì xoá).");
            if (h.ReversalOf is not null) throw new ErpException("Đây là bút toán huỷ — không huỷ tiếp được (xoá nó nếu lập nhầm).");
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from vouchers where reversal_of = @id)", new { id }, tx))
                throw new ErpException($"Chứng từ {h.VoucherNo} đã có bút toán huỷ.");
            var lines = (await conn.QueryAsync<OrigLine>("""
                select debit_account as "DebitAccount", credit_account as "CreditAccount", amount as "Amount", description as "Description",
                       partner_id as "PartnerId", job_id as "JobId", loan_id as "LoanId", amount_vnd as "AmountVnd", fx_adjust as "FxAdjust", fx_contra as "FxContra",
                       expense_item_id as "ExpenseItemId", stat_code_id as "StatCodeId"
                from voucher_lines where voucher_id = @id order by line_no
                """, new { id }, tx)).ToList();
            var desc = string.IsNullOrWhiteSpace(input.Description) ? $"Huỷ bút toán {h.VoucherNo}{(h.Description is { Length: > 0 } d ? ": " + d : "")}" : input.Description.Trim();
            var rid = await vouchers.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), new VoucherInput("PK", null, input.Date.Date, null, h.PartnerId, null, null, null,
                desc.Length > 500 ? desc[..500] : desc, h.Currency, h.Currency == "VND" ? 1 : h.ExchangeRate, null, null, 0, true,
                // Sao lại đúng VND từng dòng gốc (kể cả dòng chênh lệch tỷ giá ghi sổ) để huỷ trọn bút toán.
                lines.Select(l => new VoucherLineInput(l.CreditAccount, l.DebitAccount, l.Amount, l.Description, l.PartnerId, l.JobId, LoanId: l.LoanId,
                    AmountVnd: h.Currency == "VND" ? null : l.AmountVnd, FxAdjust: l.FxAdjust, FxContra: l.FxContra, ExpenseItemId: l.ExpenseItemId, StatCodeId: l.StatCodeId)).ToList()));
            await conn.ExecuteAsync("update vouchers set reversal_of = @id where id = @rid", new { id, rid }, tx);
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @rid", new { rid }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "reverse", "voucher", id, $"{h.VoucherNo} → {no}");
            await tx.CommitAsync();
            return Results.Ok(new { id = rid, voucher_no = no });
        }).RequirePerm(Perm.VoucherPost);
    }

    internal static string Vnd(decimal v) => v.ToString("#,0", CultureInfo.GetCultureInfo("vi-VN"));
}
