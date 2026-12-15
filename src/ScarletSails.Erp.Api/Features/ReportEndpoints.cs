using System.Globalization;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Báo cáo kế toán đợt 1. Số dư tại một ngày = số dư đầu kỳ (ngày bắt đầu dùng) + sổ cái trước ngày đó,
/// nên không cần bút toán chuyển số dư sang năm sau.
/// </summary>
public static class ReportEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/reports").RequireAuthorization().CompanyScope().RequirePerm(Perm.ReportView);

        // Bảng cân đối phát sinh các tài khoản
        g.MapGet("/trial-balance", async (HttpContext ctx, Db db, DateTime from, DateTime to, int? level, bool? showZero) =>
        {
            var companyId = ctx.CompanyId();
            CheckRange(from, to);
            await using var conn = await db.OpenAsync();
            var accounts = (await conn.QueryAsync<TbAccount>("""
                select code as "Code", name as "Name", parent_code as "ParentCode", level::int as "Level", track_partner as "TrackPartner"
                from accounts where company_id = @companyId
                """, new { companyId })).ToList();
            var data = await conn.QueryAsync<TbAggregate>("""
                with x as (
                    select account, partner_id, debit - credit as open_net, 0::numeric as pd, 0::numeric as pc
                    from opening_balances where company_id = @companyId
                    union all
                    select account, partner_id, debit - credit, 0, 0
                    from ledger_entries where company_id = @companyId and posting_date < @from::date
                    union all
                    select account, partner_id, 0, debit, credit
                    from ledger_entries where company_id = @companyId and posting_date between @from::date and @to::date
                )
                select account as "Account", coalesce(partner_id, 0) as "PartnerId", sum(open_net) as "OpeningNet",
                       sum(pd) as "PeriodDebit", sum(pc) as "PeriodCredit"
                from x group by account, coalesce(partner_id, 0)
                """, new { companyId, from = from.Date, to = to.Date });
            var (rows, total) = TrialBalanceCalculator.Compute(accounts, data, showZero ?? false, level ?? 99);
            return Results.Ok(new { rows, total });
        });

        // Sổ chi tiết tài khoản / sổ quỹ / sổ tiền gửi / sổ chi tiết công nợ một đối tượng
        // Sổ chữ T của một tài khoản (gồm TK con): số dư đầu kỳ, phát sinh Nợ / Có gộp theo TK đối ứng (chi tiết hoặc cấp contraLevel số đầu), số dư cuối.
        g.MapGet("/t-account", async (HttpContext ctx, Db db, string account, DateTime from, DateTime to, int? contraLevel) =>
        {
            var companyId = ctx.CompanyId();
            CheckRange(from, to);
            if (string.IsNullOrWhiteSpace(account)) throw new ErpException("Chưa chọn tài khoản.");
            var acc = account.Trim();
            var len = contraLevel is >= 1 and <= 8 ? contraLevel.Value : 0;   // 0 = TK đối ứng chi tiết
            await using var conn = await db.OpenAsync();
            var name = await conn.ExecuteScalarAsync<string?>("select name from accounts where company_id = @companyId and code = @acc", new { companyId, acc })
                ?? throw new ErpException($"Không có tài khoản {acc}.", 404);
            var p = new { companyId, prefix = acc + "%", from = from.Date, to = to.Date, len };
            var opening = await conn.ExecuteScalarAsync<decimal>("""
                select coalesce(sum(d), 0) from (
                    select debit - credit as d from opening_balances where company_id = @companyId and account like @prefix
                    union all
                    select debit - credit from ledger_entries where company_id = @companyId and account like @prefix and posting_date < @from::date
                ) x
                """, p);
            var sides = (await conn.QueryAsync<(string Side, string Contra, string? ContraName, decimal Amount, int Vouchers)>("""
                select s.side, s.contra, a.name, s.amount, s.vouchers from (
                    select case when debit <> 0 then 'debit' else 'credit' end as side,
                           case when @len = 0 then coalesce(contra_account, '') else left(coalesce(contra_account, ''), @len) end as contra,
                           sum(debit + credit) as amount, count(distinct voucher_id)::int as vouchers
                    from ledger_entries
                    where company_id = @companyId and account like @prefix and posting_date between @from::date and @to::date and (debit <> 0 or credit <> 0)
                    group by 1, 2
                ) s left join accounts a on a.company_id = @companyId and a.code = s.contra
                order by s.side, s.contra
                """, p)).ToList();
            object Rows(string side) => sides.Where(x => x.Side == side)
                .Select(x => new { contra = x.Contra, contra_name = x.ContraName, amount = x.Amount, vouchers = x.Vouchers, inside = x.Contra.StartsWith(acc) });
            var dr = sides.Where(x => x.Side == "debit").Sum(x => x.Amount);
            var cr = sides.Where(x => x.Side == "credit").Sum(x => x.Amount);
            return Results.Ok(new
            {
                account = acc, name, from = from.Date, to = to.Date, opening, debit_total = dr, credit_total = cr, closing = opening + dr - cr,
                debit = Rows("debit"), credit = Rows("credit"),
            });
        }).RequirePerm(Perm.ReportView);

        g.MapGet("/account-ledger", async (HttpContext ctx, Db db, string account, DateTime from, DateTime to, int? partnerId) =>
        {
            var companyId = ctx.CompanyId();
            CheckRange(from, to);
            if (string.IsNullOrWhiteSpace(account)) throw new ErpException("Chưa chọn tài khoản.");
            var prefix = account.Trim() + "%";
            await using var conn = await db.OpenAsync();
            var p = new { companyId, prefix, from = from.Date, to = to.Date, partnerId };
            var opening = await conn.ExecuteScalarAsync<decimal>("""
                select coalesce(sum(d - c), 0) from (
                    select debit as d, credit as c from opening_balances
                    where company_id = @companyId and account like @prefix and (@partnerId::int is null or partner_id = @partnerId)
                    union all
                    select debit, credit from ledger_entries
                    where company_id = @companyId and account like @prefix and posting_date < @from::date
                      and (@partnerId::int is null or partner_id = @partnerId)
                ) x
                """, p);
            var gq = GridQuery.From(ctx.Request);
            var accName = await conn.ExecuteScalarAsync<string?>(
                "select name from accounts where company_id = @companyId and code = @account", new { companyId, account = account.Trim() });
            // Lật trang không lọc / không sắp xếp (thường gặp nhất): CSDL tính số dư luỹ kế và cắt đúng trang — không đọc cả sổ lên API
            // (sổ TK 131 cả năm ~190 nghìn dòng; kiểm thử nhiều người dùng: docs/KIEM_THU_TAI.md). Trang đầu có dòng số dư đầu kỳ (chỉ số 0).
            if (gq is { Sort: null, Filters.Count: 0 })
            {
                var agg = await conn.QuerySingleAsync<(int Count, decimal Debit, decimal Credit)>("""
                    select count(*)::int, coalesce(sum(debit), 0), coalesce(sum(credit), 0) from ledger_entries
                    where company_id = @companyId and account like @prefix and posting_date between @from::date and @to::date
                      and (@partnerId::int is null or partner_id = @partnerId)
                    """, p);
                var start = (long)gq.Page * gq.Size;
                var offset = Math.Max(0, start - 1);
                var limit = gq.Size - (start == 0 ? 1 : 0);
                var page = (await conn.QueryAsync<LedgerRow>("""
                    select x.*, @opening + sum(x."Debit" - x."Credit") over (order by x.pd, x.vd, x."VoucherNo", x.id) as "Balance",
                           (row_number() over (order by x.pd, x.vd, x."VoucherNo", x.id) - 1)::text as "Key"
                    from (
                        select l.id, l.posting_date as pd, l.voucher_date as vd,
                               l.posting_date::timestamp as "PostingDate", l.voucher_date::timestamp as "VoucherDate", l.voucher_type as "VoucherType",
                               l.voucher_no as "VoucherNo", l.voucher_id as "VoucherId", l.description as "Description",
                               l.account as "Account", l.contra_account as "ContraAccount", l.debit as "Debit", l.credit as "Credit",
                               pa.code as "PartnerCode", pa.name as "PartnerName", j.code as "JobCode"
                        from ledger_entries l
                        left join partners pa on pa.id = l.partner_id
                        left join jobs j on j.id = l.job_id
                        where l.company_id = @companyId and l.account like @prefix
                          and l.posting_date between @from::date and @to::date
                          and (@partnerId::int is null or l.partner_id = @partnerId)
                    ) x
                    order by x.pd, x.vd, x."VoucherNo", x.id
                    offset @offset limit @limit
                    """, new { companyId, prefix, from = from.Date, to = to.Date, partnerId, opening, offset, limit })).ToList();
                if (start == 0) page.Insert(0, new LedgerRow { Description = "Số dư đầu kỳ", Balance = opening, Opening = true, Key = "open" });
                return Results.Ok(new
                {
                    account = account.Trim(), account_name = accName, opening, total_debit = agg.Debit, total_credit = agg.Credit,
                    closing = opening + agg.Debit - agg.Credit, rows = page, total = agg.Count + 1,
                    totals = new Dictionary<string, decimal> { ["debit"] = agg.Debit, ["credit"] = agg.Credit },
                });
            }
            var rows = (await conn.QueryAsync<LedgerRow>("""
                select l.posting_date::timestamp as "PostingDate", l.voucher_date::timestamp as "VoucherDate", l.voucher_type as "VoucherType",
                       l.voucher_no as "VoucherNo", l.voucher_id as "VoucherId", l.description as "Description",
                       l.account as "Account", l.contra_account as "ContraAccount", l.debit as "Debit", l.credit as "Credit",
                       pa.code as "PartnerCode", pa.name as "PartnerName", j.code as "JobCode"
                from ledger_entries l
                left join partners pa on pa.id = l.partner_id
                left join jobs j on j.id = l.job_id
                where l.company_id = @companyId and l.account like @prefix
                  and l.posting_date between @from::date and @to::date
                  and (@partnerId::int is null or l.partner_id = @partnerId)
                order by l.posting_date, l.voucher_date, l.voucher_no, l.id
                """, p)).ToList();
            var running = opening;
            var k = 0;
            foreach (var r in rows)
            {
                running += r.Debit - r.Credit;
                r.Balance = running;
                r.Key = (k++).ToString(CultureInfo.InvariantCulture);
            }
            var head = new { account = account.Trim(), account_name = accName, opening, total_debit = rows.Sum(r => r.Debit), total_credit = rows.Sum(r => r.Credit), closing = running };
            // Phân trang phía máy chủ (lưới web chế độ remote): dòng số dư đầu kỳ đứng đầu như lưới tự thêm, lọc / sắp xếp / tổng trên cả sổ.
            if (gq is { } q)
            {
                var all = new List<LedgerRow>(rows.Count + 1) { new() { Description = "Số dư đầu kỳ", Balance = opening, Opening = true, Key = "open" } };
                all.AddRange(rows);
                var pg = q.Apply(all, LedgerColumns);
                return Results.Ok(new
                {
                    head.account, head.account_name, head.opening, head.total_debit, head.total_credit, head.closing,
                    rows = pg.Rows, total = pg.Total, totals = pg.Totals,
                });
            }
            return Results.Ok(new { head.account, head.account_name, head.opening, head.total_debit, head.total_credit, head.closing, rows });
        });

        // Bảng kê chứng từ (từ sổ cái). partnerId / jobId / loanId / stat = 0: dòng không ghi tiêu thức đó; stat = "g<id>": mã thống kê và mọi mã con.
        g.MapGet("/voucher-register", async (HttpContext ctx, Db db, DateTime from, DateTime to, string? account, string? contra, string? type, int? partnerId, int? jobId,
            int? loanId, string? stat) =>
        {
            CheckRange(from, to);
            var statTree = Blank(stat)?.StartsWith('g') == true;
            int? statId = Blank(stat) is not { } sc ? null : int.TryParse(sc.TrimStart('g'), NumberStyles.None, CultureInfo.InvariantCulture, out var sid) ? sid
                : throw new ErpException("Mã thống kê không hợp lệ.");
            await using var conn = await db.OpenAsync();
            var q = GridQuery.From(ctx.Request);
            var limit = q is null ? 50000 : PagedLimit;
            var rows = (await conn.QueryAsync<RegisterRow>("""
                select l.voucher_date::timestamp as "VoucherDate", l.posting_date::timestamp as "PostingDate", l.voucher_type as "VoucherType",
                       l.voucher_no as "VoucherNo", l.voucher_id as "VoucherId", p.code as "PartnerCode", p.name as "PartnerName",
                       l.description as "Description", l.account as "Account", l.contra_account as "ContraAccount", l.debit as "Debit", l.credit as "Credit",
                       l.currency as "Currency", l.debit_fc as "DebitFc", l.credit_fc as "CreditFc", j.code as "JobCode", j.name as "JobName"
                from ledger_entries l
                left join partners p on p.id = l.partner_id
                left join jobs j on j.id = l.job_id
                where l.company_id = @companyId and l.posting_date between @from::date and @to::date
                  and (@account::text is null or l.account like @account || '%')
                  and (@contra::text is null or l.contra_account like @contra || '%')
                  and (@type::text is null or l.voucher_type = @type)
                  and (@partnerId::int is null or coalesce(l.partner_id, 0) = @partnerId)
                  and (@jobId::int is null or coalesce(l.job_id, 0) = @jobId)
                  and (@loanId::int is null or coalesce(l.loan_id, 0) = @loanId)
                  and (@statId::int is null or case when @statTree then l.stat_code_id in (
                        with recursive t as (select id from stat_codes where company_id = @companyId and id = @statId
                                             union select s.id from stat_codes s join t on s.parent_id = t.id) select id from t)
                      else coalesce(l.stat_code_id, 0) = @statId end)
                order by l.posting_date, l.voucher_no, l.id
                limit @limit
                """, new { companyId = ctx.CompanyId(), from = from.Date, to = to.Date, account = Blank(account), contra = Blank(contra), type = Blank(type), partnerId, jobId,
                       loanId, statId, statTree, limit })).ToList();
            if (q is null) return RowLimit.Ok(ctx, rows, limit);
            for (var k = 0; k < rows.Count; k++) rows[k].Key = k.ToString(CultureInfo.InvariantCulture);
            return Paged(ctx, q, rows, RegisterColumns, limit);
        });

        // Sổ nhật ký chung
        g.MapGet("/general-journal", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            CheckRange(from, to);
            await using var conn = await db.OpenAsync();
            var q = GridQuery.From(ctx.Request);
            var limit = q is null ? 50000 : PagedLimit;
            var rows = (await conn.QueryAsync<JournalRow>("""
                select v.posting_date::timestamp as "PostingDate", v.voucher_date::timestamp as "VoucherDate", v.voucher_type as "VoucherType",
                       v.voucher_no as "VoucherNo", v.id as "VoucherId", coalesce(l.description, v.description) as "Description",
                       l.debit_account as "DebitAccount", l.credit_account as "CreditAccount", l.amount_vnd as "Amount",
                       p.code as "PartnerCode", p.name as "PartnerName"
                from voucher_lines l
                join vouchers v on v.id = l.voucher_id
                left join partners p on p.id = coalesce(l.partner_id, v.partner_id)
                where v.company_id = @companyId and v.status = 'posted'
                  and v.posting_date between @from::date and @to::date
                order by v.posting_date, v.voucher_no, l.line_no
                limit @limit
                """, new { companyId = ctx.CompanyId(), from = from.Date, to = to.Date, limit })).ToList();
            if (q is null) return RowLimit.Ok(ctx, rows, limit);
            for (var k = 0; k < rows.Count; k++) rows[k].Key = k.ToString(CultureInfo.InvariantCulture);
            return Paged(ctx, q, rows, JournalColumns, limit);
        });

        // Tổng hợp công nợ theo đối tượng (131 phải thu, 331 phải trả…)
        g.MapGet("/partner-balances", async (HttpContext ctx, Db db, string account, DateTime from, DateTime to, int? groupId) =>
        {
            CheckRange(from, to);
            if (string.IsNullOrWhiteSpace(account)) throw new ErpException("Chưa chọn tài khoản công nợ.");
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync<PartnerBalanceRow>("""
                with x as (
                    select partner_id, debit - credit as open_net, 0::numeric as pd, 0::numeric as pc
                    from opening_balances where company_id = @companyId and account like @prefix
                    union all
                    select partner_id, debit - credit, 0, 0 from ledger_entries
                    where company_id = @companyId and account like @prefix and posting_date < @from::date
                    union all
                    select partner_id, 0, debit, credit from ledger_entries
                    where company_id = @companyId and account like @prefix and posting_date between @from::date and @to::date
                )
                select x.partner_id as "PartnerId", p.code as "PartnerCode", coalesce(p.name, '(không có đối tượng)') as "PartnerName",
                       p.tax_code as "TaxCode", g.name as "GroupName", sum(open_net) as "OpeningNet", sum(pd) as "PeriodDebit", sum(pc) as "PeriodCredit"
                from x left join partners p on p.id = x.partner_id left join partner_groups g on g.id = p.group_id
                where @groupId::int is null or p.group_id = @groupId
                group by x.partner_id, p.code, p.name, p.tax_code, g.name
                having sum(open_net) <> 0 or sum(pd) <> 0 or sum(pc) <> 0
                order by p.code nulls last
                """, new { companyId = ctx.CompanyId(), prefix = account.Trim() + "%", from = from.Date, to = to.Date, groupId })).ToList();
            foreach (var r in rows) r.Split();
            return Results.Ok(rows);
        });

        // Tổng quan
        g.MapGet("/dashboard", async (HttpContext ctx, Db db, DateTime? date) =>
        {
            var companyId = ctx.CompanyId();
            var at = (date ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            var balances = await conn.QuerySingleAsync("""
                with x as (
                    select account, partner_id, debit - credit as net from opening_balances where company_id = @companyId
                    union all
                    select account, partner_id, debit - credit from ledger_entries where company_id = @companyId and posting_date <= @at::date
                ), pp as (
                    select left(account, 3) as acc3, partner_id, sum(net) as net from x
                    where account like '131%' or account like '331%' group by 1, 2
                )
                select
                    (select coalesce(sum(net), 0) from x where account like '111%') as cash,
                    (select coalesce(sum(net), 0) from x where account like '112%') as bank,
                    (select coalesce(sum(net), 0) from pp where acc3 = '131' and net > 0) as receivable,
                    (select coalesce(-sum(net), 0) from pp where acc3 = '331' and net < 0) as payable
                """, new { companyId, at });
            var monthStart = new DateTime(at.Year, at.Month, 1).AddMonths(-5);
            var months = await conn.QueryAsync("""
                select to_char(date_trunc('month', posting_date), 'YYYY-MM') as month,
                       sum(case when account like '511%' or account like '515%' or account like '711%' then credit - debit else 0 end) as revenue,
                       sum(case when account like '632%' or account like '635%' or account like '641%' or account like '642%'
                                  or account like '811%' or account like '821%' then debit - credit else 0 end) as expense,
                       sum(case when account like '111%' or account like '112%' then debit else 0 end) as cash_in,
                       sum(case when account like '111%' or account like '112%' then credit else 0 end) as cash_out
                from ledger_entries
                where company_id = @companyId and posting_date between @monthStart::date and @at::date
                  and contra_account not like '911%'
                  and not (account like '11%' and contra_account like '11%')
                group by 1 order by 1
                """, new { companyId, monthStart, at });
            var recent = await conn.QueryAsync("""
                select id, voucher_type, voucher_no, voucher_date, coalesce(partner_name, '') as partner_name,
                       description, total_amount_vnd, status
                from vouchers where company_id = @companyId order by created_at desc limit 8
                """, new { companyId });
            var drafts = await conn.ExecuteScalarAsync<int>(
                "select count(*) from vouchers where company_id = @companyId and status = 'draft'", new { companyId });
            return Results.Ok(new { at, balances, months, recent, drafts });
        });
    }

    private static void CheckRange(DateTime from, DateTime to)
    {
        if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
        if ((to - from).TotalDays > 3700) throw new ErpException("Khoảng thời gian tối đa 10 năm.");
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public sealed class LedgerRow
    {
        public DateTime? PostingDate { get; set; }
        public DateTime? VoucherDate { get; set; }
        public string VoucherType { get; set; } = "";
        public string VoucherNo { get; set; } = "";
        public long VoucherId { get; set; }
        public string? Description { get; set; }
        public string Account { get; set; } = "";
        public string ContraAccount { get; set; } = "";
        public decimal Debit { get; set; }
        public decimal Credit { get; set; }
        public string? PartnerCode { get; set; }
        public string? PartnerName { get; set; }
        public string? JobCode { get; set; }
        public decimal Balance { get; set; }
        /// <summary>Dòng "Số dư đầu kỳ" (chỉ có khi phân trang phía máy chủ — lưới web tự thêm khi lấy đủ dòng).</summary>
        public bool Opening { get; set; }
        /// <summary>Khoá dòng trong lưới (thứ tự gốc).</summary>
        public string Key { get; set; } = "";
    }

    /// <summary>Giới hạn dòng khi phân trang phía máy chủ (gọi kiểu cũ: 50.000) — chạm giới hạn vẫn báo X-Truncated.</summary>
    private const int PagedLimit = 300_000;

    /// <summary>Trả một trang (lọc / sắp xếp / tổng trên cả tập) + báo cắt bớt nếu chạm giới hạn.</summary>
    private static IResult Paged<T>(HttpContext ctx, GridQuery q, List<T> rows, IReadOnlyList<GridColumn<T>> columns, int limit)
    {
        if (rows.Count >= limit) ctx.Response.Headers[RowLimit.Header] = limit.ToString(CultureInfo.InvariantCulture);
        var pg = q.Apply(rows, columns);
        return Results.Ok(new { rows = pg.Rows, total = pg.Total, totals = pg.Totals });
    }

    public sealed class RegisterRow
    {
        public string Key { get; set; } = "";
        public DateTime VoucherDate { get; set; }
        public DateTime PostingDate { get; set; }
        public string VoucherType { get; set; } = "";
        public string VoucherNo { get; set; } = "";
        public long VoucherId { get; set; }
        public string? PartnerCode { get; set; }
        public string? PartnerName { get; set; }
        public string? Description { get; set; }
        public string Account { get; set; } = "";
        public string ContraAccount { get; set; } = "";
        public decimal Debit { get; set; }
        public decimal Credit { get; set; }
        public string Currency { get; set; } = "";
        public decimal DebitFc { get; set; }
        public decimal CreditFc { get; set; }
        public string? JobCode { get; set; }
        public string? JobName { get; set; }
    }

    /// <summary>Cột bảng kê chứng từ (RegisterScreen).</summary>
    private static readonly GridColumn<RegisterRow>[] RegisterColumns =
    [
        new("voucher_date", "date", r => r.VoucherDate), new("voucher_type", "text", r => r.VoucherType), new("voucher_no", "text", r => r.VoucherNo),
        new("partner_code", "text", r => r.PartnerCode), new("partner_name", "text", r => r.PartnerName), new("description", "text", r => r.Description),
        new("account", "text", r => r.Account), new("contra_account", "text", r => r.ContraAccount), new("debit", "money", r => r.Debit, true),
        new("credit", "money", r => r.Credit, true), new("job_code", "text", r => r.JobCode), new("posting_date", "date", r => r.PostingDate),
    ];

    public sealed class JournalRow
    {
        public string Key { get; set; } = "";
        public DateTime PostingDate { get; set; }
        public DateTime VoucherDate { get; set; }
        public string VoucherType { get; set; } = "";
        public string VoucherNo { get; set; } = "";
        public long VoucherId { get; set; }
        public string? Description { get; set; }
        public string DebitAccount { get; set; } = "";
        public string CreditAccount { get; set; } = "";
        public decimal Amount { get; set; }
        public string? PartnerCode { get; set; }
        public string? PartnerName { get; set; }
    }

    /// <summary>Cột sổ nhật ký chung (JournalScreen).</summary>
    private static readonly GridColumn<JournalRow>[] JournalColumns =
    [
        new("posting_date", "date", r => r.PostingDate), new("voucher_no", "text", r => r.VoucherNo), new("voucher_date", "date", r => r.VoucherDate),
        new("description", "text", r => r.Description), new("debit_account", "text", r => r.DebitAccount), new("credit_account", "text", r => r.CreditAccount),
        new("amount", "money", r => r.Amount, true), new("partner_code", "text", r => r.PartnerCode),
    ];

    /// <summary>Cột sổ chi tiết tài khoản cho phân trang phía máy chủ — khớp cột LedgerScreen (web).</summary>
    private static readonly GridColumn<LedgerRow>[] LedgerColumns =
    [
        new("posting_date", "date", r => r.PostingDate), new("voucher_no", "text", r => r.VoucherNo), new("voucher_date", "date", r => r.VoucherDate),
        new("description", "text", r => r.Description), new("account", "text", r => r.Account), new("contra_account", "text", r => r.ContraAccount),
        new("debit", "money", r => r.Debit, true), new("credit", "money", r => r.Credit, true), new("balance", "money", r => r.Balance),
        new("bal_d", "money", r => r.Balance > 0 ? r.Balance : null), new("bal_c", "money", r => r.Balance < 0 ? -r.Balance : null),
        new("partner_code", "text", r => r.PartnerCode), new("partner_name", "text", r => r.PartnerName), new("job_code", "text", r => r.JobCode),
    ];

    public sealed class PartnerBalanceRow
    {
        public int? PartnerId { get; set; }
        public string? PartnerCode { get; set; }
        public string PartnerName { get; set; } = "";
        public string? TaxCode { get; set; }
        public string? GroupName { get; set; }
        public decimal OpeningNet { get; set; }
        public decimal PeriodDebit { get; set; }
        public decimal PeriodCredit { get; set; }
        public decimal OpeningDebit { get; set; }
        public decimal OpeningCredit { get; set; }
        public decimal ClosingDebit { get; set; }
        public decimal ClosingCredit { get; set; }

        public void Split()
        {
            OpeningDebit = OpeningNet > 0 ? OpeningNet : 0;
            OpeningCredit = OpeningNet < 0 ? -OpeningNet : 0;
            var close = OpeningNet + PeriodDebit - PeriodCredit;
            ClosingDebit = close > 0 ? close : 0;
            ClosingCredit = close < 0 ? -close : 0;
        }
    }
}
