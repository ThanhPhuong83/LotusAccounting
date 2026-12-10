using Dapper;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Một dấu hiệu bất thường. Severity: high | medium | low.</summary>
public sealed record Anomaly(string Rule, string RuleName, string Severity, long? VoucherId, string? VoucherType, string? VoucherNo, DateTime? VoucherDate,
    string? PartnerName, decimal Amount, string Detail);

/// <summary>
/// Soát xét chứng từ bất thường bằng quy tắc (không dùng AI): trùng số hoá đơn mua / bán, quỹ tiền mặt âm, bán dưới giá vốn, hoá đơn mua thiếu
/// số hoá đơn / mã số thuế, chứng từ nháp tồn lâu, chi tiền mặt lớn (số ngày / ngưỡng theo Tuỳ chọn đơn vị). Dùng cho màn Soát xét và làm công cụ tra cứu của trợ lý AI.
/// </summary>
public static class AnomalyEndpoints
{
    public static readonly Dictionary<string, (string Name, string Severity)> Rules = new()
    {
        ["dup_purchase_invoice"] = ("Trùng số hoá đơn mua của cùng nhà cung cấp", "high"),
        ["dup_sales_invoice"] = ("Trùng ký hiệu + số hoá đơn bán", "high"),
        ["negative_cash"] = ("Quỹ tiền mặt bị âm", "high"),
        ["below_cost"] = ("Bán dưới giá vốn", "medium"),
        ["purchase_missing_info"] = ("Hoá đơn mua có thuế thiếu số hoá đơn / mã số thuế người bán", "medium"),
        ["old_draft"] = ("Chứng từ nháp tồn lâu chưa ghi sổ", "low"),
        ["large_cash_payment"] = ("Chi tiền mặt lớn", "low"),
    };

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGroup("/reports").RequireAuthorization().CompanyScope().MapGet("/voucher-anomalies", async (HttpContext ctx, Db db, DateTime from, DateTime to,
            string? rule) =>
        {
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            await using var conn = await db.OpenAsync();
            var rows = await FindAsync(conn, ctx.CompanyId(), from.Date, to.Date);
            var summary = Rules.Select(r => new { rule = r.Key, name = r.Value.Name, severity = r.Value.Severity, count = rows.Count(x => x.Rule == r.Key) });
            // Phân trang phía máy chủ: đếm theo dấu hiệu trên toàn bộ; trang theo dấu hiệu đang chọn (rule) + lọc / sắp xếp như lưới web.
            if (GridQuery.From(ctx.Request) is { } q)
            {
                var pg = q.Apply(string.IsNullOrEmpty(rule) ? rows : rows.Where(r => r.Rule == rule).ToList(), Columns);
                return Results.Ok(new { rows = pg.Rows, total = pg.Total, totals = pg.Totals, all = rows.Count, summary });
            }
            return Results.Ok(new { rows, summary });
        }).RequirePerm(Perm.ReportView);
    }

    private static readonly Dictionary<string, string> SeverityLabel = new() { ["high"] = "Cao", ["medium"] = "Trung bình", ["low"] = "Thấp" };

    /// <summary>Cột màn Soát xét chứng từ bất thường (AnomalyScreen) cho phân trang phía máy chủ.</summary>
    private static readonly GridColumn<Anomaly>[] Columns =
    [
        new("severity", "text", r => SeverityLabel.GetValueOrDefault(r.Severity, r.Severity)), new("rule_name", "text", r => r.RuleName),
        new("voucher_date", "date", r => r.VoucherDate), new("voucher_no", "text", r => r.VoucherNo), new("partner_name", "text", r => r.PartnerName),
        new("amount", "money", r => r.Amount), new("detail", "text", r => r.Detail),
    ];

    private sealed record Row(long? VoucherId, string? VoucherType, string? VoucherNo, DateTime? VoucherDate, string? PartnerName, decimal Amount, string Detail);

    internal static async Task<List<Anomaly>> FindAsync(System.Data.IDbConnection conn, int companyId, DateTime from, DateTime to)
    {
        var s = await SystemExtraEndpoints.SettingsAsync(conn, companyId);
        var p = new { companyId, from, to, today = DateTime.Today, draftAge = s.DraftAgeDays, largeCash = s.LargeCashThreshold };
        var list = new List<Anomaly>();
        async Task Add(string rule, string sql)
        {
            foreach (var r in await conn.QueryAsync<Row>(sql, p))
                list.Add(new Anomaly(rule, Rules[rule].Name, Rules[rule].Severity, r.VoucherId, r.VoucherType, r.VoucherNo, r.VoucherDate, r.PartnerName, r.Amount, r.Detail));
        }
        const string Cols = """
            v.id as "VoucherId", v.voucher_type as "VoucherType", v.voucher_no as "VoucherNo", v.voucher_date::timestamp as "VoucherDate",
            coalesce(v.partner_name, pt.name) as "PartnerName"
            """;

        // Trùng hoá đơn mua: cùng nhà cung cấp + ký hiệu + số hoá đơn, ít nhất một chứng từ trong kỳ.
        await Add("dup_purchase_invoice", $"""
            with k as (
                select v.partner_id, upper(trim(coalesce(v.invoice_series, ''))) as s, upper(trim(v.invoice_no)) as n
                from vouchers v where v.company_id = @companyId and v.status = 'posted' and v.voucher_type in ('MH', 'CP')
                  and coalesce(trim(v.invoice_no), '') <> '' and v.partner_id is not null
                group by 1, 2, 3 having count(*) > 1 and bool_or(v.posting_date between @from and @to)
            )
            select {Cols}, v.total_amount_vnd as "Amount",
                   'Hoá đơn ' || coalesce(nullif(k.s, '') || ' ', '') || k.n || ' xuất hiện ' ||
                   (select count(*) from vouchers x where x.company_id = v.company_id and x.status = 'posted' and x.voucher_type in ('MH', 'CP')
                      and x.partner_id = k.partner_id and upper(trim(coalesce(x.invoice_series, ''))) = k.s and upper(trim(x.invoice_no)) = k.n) || ' lần' as "Detail"
            from vouchers v join k on k.partner_id = v.partner_id and k.s = upper(trim(coalesce(v.invoice_series, ''))) and k.n = upper(trim(v.invoice_no))
            left join partners pt on pt.id = v.partner_id
            where v.company_id = @companyId and v.status = 'posted' and v.voucher_type in ('MH', 'CP')
            order by v.posting_date, v.voucher_no
            """);

        // Trùng ký hiệu + số hoá đơn bán.
        await Add("dup_sales_invoice", $"""
            with k as (
                select upper(trim(coalesce(v.invoice_series, ''))) as s, upper(trim(v.invoice_no)) as n
                from vouchers v where v.company_id = @companyId and v.status = 'posted' and v.voucher_type = 'HD' and coalesce(trim(v.invoice_no), '') <> ''
                group by 1, 2 having count(*) > 1 and bool_or(v.posting_date between @from and @to)
            )
            select {Cols}, v.total_amount_vnd as "Amount", 'Số hoá đơn ' || coalesce(nullif(k.s, '') || ' ', '') || k.n || ' dùng cho nhiều chứng từ bán' as "Detail"
            from vouchers v join k on k.s = upper(trim(coalesce(v.invoice_series, ''))) and k.n = upper(trim(v.invoice_no))
            left join partners pt on pt.id = v.partner_id
            where v.company_id = @companyId and v.status = 'posted' and v.voucher_type = 'HD'
            order by v.posting_date, v.voucher_no
            """);

        // Quỹ tiền mặt âm cuối ngày (theo từng TK 111x): ngày âm đầu tiên trong kỳ và số âm lớn nhất.
        await Add("negative_cash", """
            with d as (
                select account, posting_date, sum(debit - credit) as amt from ledger_entries
                where company_id = @companyId and account like '111%' and posting_date <= @to group by 1, 2
            ), ob as (
                select account, sum(debit - credit) as bal from opening_balances where company_id = @companyId and account like '111%' group by 1
            ), run as (
                select d.account, d.posting_date, coalesce(ob.bal, 0) + sum(d.amt) over (partition by d.account order by d.posting_date) as bal
                from d left join ob on ob.account = d.account
            )
            select null::bigint as "VoucherId", null as "VoucherType", account as "VoucherNo", min(posting_date)::timestamp as "VoucherDate",
                   null as "PartnerName", min(bal) as "Amount",
                   'TK ' || account || ' âm ' || count(*) || ' ngày trong kỳ, từ ' || to_char(min(posting_date), 'DD/MM/YYYY') as "Detail"
            from run where posting_date between @from and @to and bal < 0 group by account order by account
            """);

        // Bán dưới giá vốn (chứng từ bán đã ghi sổ: doanh thu thuần < giá vốn).
        await Add("below_cost", $"""
            select {Cols}, sum(t.cost_amount) - sum(t.net_vnd) as "Amount",
                   'Doanh thu ' || to_char(sum(t.net_vnd), 'FM999G999G999G999') || ' < giá vốn ' || to_char(sum(t.cost_amount), 'FM999G999G999G999') as "Detail"
            from vouchers v join trade_lines t on t.voucher_id = v.id left join partners pt on pt.id = v.partner_id
            where v.company_id = @companyId and v.status = 'posted' and v.voucher_type = 'HD' and v.posting_date between @from and @to
            group by v.id, pt.name having sum(t.cost_amount) > sum(t.net_vnd) and sum(t.cost_amount) > 0
            order by 6 desc
            """);

        // Hoá đơn mua có thuế GTGT thiếu số hoá đơn hoặc người bán chưa có mã số thuế → khó khấu trừ thuế đầu vào.
        await Add("purchase_missing_info", $"""
            select {Cols}, v.total_vat as "Amount",
                   concat_ws(', ', case when coalesce(trim(v.invoice_no), '') = '' then 'thiếu số hoá đơn' end,
                                   case when coalesce(trim(pt.tax_code), '') = '' then 'người bán chưa có mã số thuế' end) as "Detail"
            from vouchers v left join partners pt on pt.id = v.partner_id
            where v.company_id = @companyId and v.status = 'posted' and v.voucher_type = 'MH' and v.total_vat > 0 and v.posting_date between @from and @to
              and (coalesce(trim(v.invoice_no), '') = '' or coalesce(trim(pt.tax_code), '') = '')
            order by v.posting_date, v.voucher_no
            """);

        // Chứng từ nháp tồn quá 30 ngày (tính đến hôm nay), ngày chứng từ không sau cuối kỳ.
        await Add("old_draft", $"""
            select {Cols}, coalesce(v.total_amount_vnd, 0) as "Amount", 'Nháp đã ' || (@today::date - v.voucher_date) || ' ngày' as "Detail"
            from vouchers v left join partners pt on pt.id = v.partner_id
            where v.company_id = @companyId and v.status = 'draft' and v.voucher_date <= @to and v.voucher_date < @today::date - @draftAge
            order by v.voucher_date, v.voucher_no
            """);

        // Phiếu chi tiền mặt từ 20 triệu (đối chiếu quy định thanh toán không dùng tiền mặt).
        await Add("large_cash_payment", $"""
            select {Cols}, v.total_amount_vnd as "Amount",
                   'Từ ngưỡng ' || to_char(@largeCash, 'FM999G999G999G999') || ' đ' || coalesce(' — ' || nullif(v.description, ''), '') as "Detail"
            from vouchers v left join partners pt on pt.id = v.partner_id
            where v.company_id = @companyId and v.status = 'posted' and v.voucher_type = 'PC' and v.posting_date between @from and @to
              and v.total_amount_vnd >= @largeCash
            order by v.total_amount_vnd desc
            """);
        return list;
    }
}
