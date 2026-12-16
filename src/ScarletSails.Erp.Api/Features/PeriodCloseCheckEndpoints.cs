using System.Globalization;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Kiểm tra trước khi khoá sổ một tháng: chứng từ nháp, giá xuất kho chưa tính lại, tồn âm, tồn kho / chi tiết công nợ lệch sổ cái,
/// nghiệp vụ cuối kỳ chưa làm hoặc đã cũ, chứng từ bất thường, tháng trước chưa khoá. Chỉ đọc — không sửa số liệu.
/// </summary>
public static class PeriodCloseCheckEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGroup("").RequireAuthorization().CompanyScope()
            .MapGet("/periods/{year:int}/{month:int}/close-check", async (HttpContext ctx, Db db, PeriodEndService pe, int year, int month) =>
            {
                var r = await RunAsync(db, pe, ctx.CompanyId(), year, month);
                return Results.Ok(new
                {
                    year, month, r.Locked, items = r.Items,
                    high = r.Items.Count(i => i.Severity == "high"), warn = r.Items.Count(i => i.Severity == "warn"),
                    info = r.Items.Count(i => i.Severity == "info"),
                });
            }).RequirePerm(Perm.VoucherView);
    }

    internal sealed record Result(bool Locked, List<CloseCheckItem> Items);

    /// <summary>
    /// Giá trị tồn kho theo TK hàng tồn kho của mặt hàng (TK của kho, rồi của mặt hàng, rồi theo loại) so với số dư sổ cái tại ngày (1562 chi phí thu mua không có trên thẻ
    /// kho). Dùng chung: kiểm tra khoá sổ, kiểm tra trước khi xuất báo cáo kho.
    /// </summary>
    internal static async Task<List<CloseCheckGap>> StockGapsAsync(System.Data.IDbConnection conn, int companyId, DateTime to)
        => (await conn.QueryAsync<(string Account, decimal Stock, decimal Gl)>("""
                with s as (
                    select coalesce(nullif(trim(w.inventory_account), ''), nullif(trim(i.inventory_account), ''), case i.item_type when 'material' then '152' when 'tool' then '153' when 'finished' then '155' else '1561' end) as account, sum(x.v) as v
                    from (select item_id, warehouse_id, value as v from item_openings where company_id = @companyId
                          union all
                          select item_id, warehouse_id, value_in - value_out from stock_entries where company_id = @companyId and posting_date <= @to::date) x
                    join items i on i.id = x.item_id left join warehouses w on w.id = x.warehouse_id
                    group by 1
                ), b as (
                    select account, sum(debit - credit) as v from (
                        select account, debit, credit from opening_balances where company_id = @companyId and account like '15%'
                        union all
                        select account, debit, credit from ledger_entries where company_id = @companyId and account like '15%' and posting_date <= @to::date
                    ) y group by account
                )
                select coalesce(s.account, b.account), coalesce(s.v, 0), coalesce(b.v, 0)
                from s full join b on b.account = s.account
                where coalesce(s.account, b.account) ~ '^15[1235678]' and coalesce(s.account, b.account) !~ '^1562'
                  and (coalesce(s.v, 0) <> 0 or coalesce(b.v, 0) <> 0)
                order by 1
                """, new { companyId, to }))
            .Select(r => new CloseCheckGap(r.Account, r.Stock, r.Gl)).ToList();

    /// <summary>Dòng hạch toán trong khoảng ngày vào TK theo dõi đối tượng mà không gắn đối tượng — theo TK: số dòng, tổng phát sinh Nợ + Có.</summary>
    internal static async Task<List<(string Account, int Count, decimal Amount)>> PartnerMissingAsync(System.Data.IDbConnection conn, int companyId, DateTime from,
        DateTime to)
        => (await conn.QueryAsync<(string Account, int Count, decimal Amount)>("""
            select l.account, count(*)::int, sum(l.debit + l.credit) from ledger_entries l
            where l.company_id = @companyId and l.partner_id is null and l.posting_date between @from::date and @to::date
              and exists (select 1 from accounts a where a.company_id = @companyId and a.track_partner and l.account like a.code || '%')
            group by l.account order by 1
            """, new { companyId, from, to })).ToList();

    internal static async Task<Result> RunAsync(Db db, PeriodEndService pe, int companyId, int year, int month)
    {
        if (year is < 2000 or > 2100 || month is < 1 or > 12) throw new ErpException("Tháng không hợp lệ.");
        var from = new DateTime(year, month, 1);
        var to = from.AddMonths(1).AddDays(-1);
        var prev = from.AddMonths(-1);
        var (locked, jobs, _) = await pe.JobStatesAsync(companyId, year, month);

        await using var conn = await db.OpenAsync();
        var p = new { companyId, from, to, prevFrom = prev, prevTo = from.AddDays(-1), py = prev.Year, pm = prev.Month };

        var drafts = await conn.QuerySingleAsync<(int Count, decimal Amount)>("""
            select count(*)::int, coalesce(sum(total_amount_vnd), 0) from vouchers
            where company_id = @companyId and status = 'draft' and coalesce(posting_date, voucher_date) between @from::date and @to::date
            """, p);

        var parked = await conn.ExecuteScalarAsync<int>(
            "select count(*)::int from purchase_xml_parked where company_id = @companyId and coalesce(invoice_date, created_at::date) between @from::date and @to::date", p);

        var parkedExcel = await conn.ExecuteScalarAsync<int>(
            "select count(*)::int from trade_import_parked where company_id = @companyId and doc_date between @from::date and @to::date", p);

        // Tồn từng hàng–kho cuối tháng.
        var stock = (await conn.QueryAsync<(int ItemId, int Wh, string Item, string WhCode, decimal Qty, decimal Value)>("""
            select b.item_id, b.warehouse_id, i.code, w.code, b.q, b.v
            from (select item_id, warehouse_id, sum(q) as q, sum(v) as v from (
                      select item_id, warehouse_id, quantity as q, value as v from item_openings where company_id = @companyId
                      union all
                      select item_id, warehouse_id, qty_in - qty_out, value_in - value_out from stock_entries
                      where company_id = @companyId and posting_date <= @to::date
                  ) x group by item_id, warehouse_id) b
            join items i on i.id = b.item_id join warehouses w on w.id = b.warehouse_id
            where b.q <> 0 or b.v <> 0
            order by i.code, w.code
            """, p)).ToList();
        var negative = stock.Where(s => s.Qty < 0).ToList();
        var perWh = await TradeService.CostByWarehouse(conn, null, companyId);
        var residual = perWh
            ? stock.Where(s => s.Qty == 0 && Math.Abs(s.Value) >= 1).Select(s => s.Value).ToList()
            : stock.GroupBy(s => s.ItemId).Where(g => g.Sum(s => s.Qty) == 0 && Math.Abs(g.Sum(s => s.Value)) >= 1).Select(g => g.Sum(s => s.Value)).ToList();

        var cost = await conn.QuerySingleOrDefaultAsync<(DateTime? Dirty, DateTime? At)>(
            "select dirty_from::timestamp, recalc_at from cost_recalc_state where company_id = @companyId", p);
        var outs = await conn.QuerySingleAsync<(int Average, int Other)>("""
            select count(*) filter (where i.cost_method = 'average')::int, count(*) filter (where i.cost_method <> 'average')::int
            from stock_entries s join items i on i.id = s.item_id
            where s.company_id = @companyId and s.posting_date between @from::date and @to::date and s.qty_out > 0
            """, p);

        var production = await conn.ExecuteScalarAsync<decimal>("""
            select coalesce(sum(debit), 0) from ledger_entries
            where company_id = @companyId and posting_date between @from::date and @to::date
              and (account like '621%' or account like '622%' or account like '627%')
            """, p);

        // TK theo dõi đối tượng (131, 331, 141...): phần số dư không gắn đối tượng thì sổ chi tiết không cộng ra được.
        var partnerGaps = (await conn.QueryAsync<(string Account, decimal Balance)>("""
            select x.account, sum(x.debit - x.credit)
            from (select account, debit, credit from opening_balances where company_id = @companyId and partner_id is null
                  union all
                  select account, debit, credit from ledger_entries where company_id = @companyId and partner_id is null and posting_date <= @to::date) x
            where exists (select 1 from accounts a where a.company_id = @companyId and a.track_partner and x.account like a.code || '%')
            group by x.account having sum(x.debit - x.credit) <> 0
            order by 1
            """, p)).Select(r => new CloseCheckGap(r.Account, 0, r.Balance)).ToList();
        var partnerGapEntries = (await PartnerMissingAsync(conn, companyId, from, to)).Sum(x => x.Count);

        var stockGaps = await StockGapsAsync(conn, companyId, to);

        var anomalies = (await AnomalyEndpoints.FindAsync(conn, companyId, from, to))
            .GroupBy(a => a.Rule)
            .Select(g => new CloseCheckAnomaly(g.Key, AnomalyEndpoints.Rules[g.Key].Name, AnomalyEndpoints.Rules[g.Key].Severity, g.Count()))
            .ToList();

        var previousOpen = await conn.ExecuteScalarAsync<bool>("""
            select (select start_date from companies where id = @companyId) <= @prevTo::date
               and exists(select 1 from vouchers where company_id = @companyId and posting_date between @prevFrom::date and @prevTo::date)
               and not exists(select 1 from fiscal_periods where company_id = @companyId and year = @py and month = @pm and is_locked)
            """, p);

        // Tỷ giá ghi sổ: chứng từ ngoại tệ (không kể chứng từ tự lập cuối kỳ) trong tháng từ ngày "cần tính lại" của chính loại tiền đó (083).
        var fxBook = (await SystemExtraEndpoints.SettingsAsync(conn, companyId)).FxRateMode == "book";
        var fxDirty = fxBook ? await conn.ExecuteScalarAsync<DateTime?>("select dirty_from::timestamp from fx_book_state where company_id = @companyId", p) : null;
        var system = VoucherTypes.All.Where(x => x.System).Select(x => x.Code).ToArray();
        var fxStale = fxDirty is { } fxd && fxd.Date <= to
            ? await conn.ExecuteScalarAsync<int>("""
                select count(*)::int from vouchers v
                join fx_book_dirty d on d.company_id = v.company_id and d.currency = trim(v.currency) and d.dirty_from is not null
                where v.company_id = @companyId and v.currency <> 'VND' and v.posting_date between greatest(d.dirty_from, @from::date) and @to::date
                  and v.voucher_type <> all(@system)
                """, new { companyId, from, to, system })
            : 0;

        var intra = await IntraService.IssuesAsync(conn, companyId, from, to);
        var construction = (await ConstructionEndpoints.DueAsync(conn, companyId, to)).Select(x => x.Code).ToList();

        var provisional = await CompletionReceipts.MonthAsync(conn, null, companyId, year, month);

        var facts = new CloseCheckFacts
        {
            Year = year, Month = month,
            Drafts = drafts.Count, DraftAmount = drafts.Amount, ParkedInvoices = parked, ParkedExcel = parkedExcel,
            NegativeStock = negative.Count,
            NegativeSample = negative.Count == 0 ? null
                : $"{negative[0].Item} ở kho {negative[0].WhCode} còn {negative[0].Qty.ToString("#,0.###", CultureInfo.GetCultureInfo("vi-VN"))}",
            ResidualValue = residual.Count, ResidualAmount = residual.Sum(Math.Abs),
            CostDirtyFrom = cost.Dirty, RecalcAt = cost.At, AverageOut = outs.Average, OtherOut = outs.Other,
            Jobs = jobs, ProductionCost = production,
            ProvisionalReceipts = provisional.Count,
            ProvisionalAmount = provisional.Sum(r => decimal.Round(r.Quantity * r.UnitCost, 0, MidpointRounding.AwayFromZero)),
            PartnerGaps = partnerGaps, PartnerGapEntries = partnerGapEntries,
            StockGaps = stockGaps, StockAccounts = stockGaps.Count,
            Anomalies = anomalies,
            PreviousOpen = previousOpen,
            FxBook = fxBook, FxDirtyFrom = fxDirty, FxStale = fxStale,
            IntraRelations = intra.Relations, IntraDrafts = intra.Drafts, IntraErrors = intra.Errors, IntraChanged = intra.Changed,
            ConstructionDue = construction,
        };
        return new Result(locked, CloseCheckRules.Evaluate(facts));
    }

    /// <summary>Tóm tắt các mục chưa đạt để ghi vào nhật ký khi khoá sổ.</summary>
    internal static string Summary(IEnumerable<CloseCheckItem> items)
    {
        var open = items.Where(i => i.Severity is "high" or "warn").ToList();
        return open.Count == 0 ? "Kiểm tra trước khoá sổ: đạt" : "Khoá khi còn: " + string.Join(", ", open.Select(i => $"{i.Key}({i.Severity})"));
    }
}
