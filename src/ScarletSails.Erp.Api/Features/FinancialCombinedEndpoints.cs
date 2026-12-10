using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Báo cáo tài chính tổng hợp nhiều đơn vị (B01 / B02 / B03 / B03I): cộng từng chỉ tiêu của các đơn vị được chọn, kèm cột từng đơn vị.
/// Chưa loại trừ giao dịch nội bộ — liệt kê công nợ / mua bán giữa các đơn vị trong nhóm (đối tượng có mã số thuế trùng mã số thuế một đơn vị được chọn)
/// để kế toán điều chỉnh khi lập báo cáo hợp nhất.
/// </summary>
public sealed record OwnershipChangeInput(DateTime ChangeDate, decimal OwnershipPercent, decimal Consideration, string? Note = null);

public sealed record ConsolidationLinkInput(int ParentCompanyId, int SubsidiaryCompanyId, decimal OwnershipPercent, DateTime AcquisitionDate,
    decimal? InvestmentCost, decimal? EquityAtAcquisition, int GoodwillYears = 10, string? Note = null, string? Method = null);

public static class FinancialCombinedEndpoints
{
    public static readonly string[] Codes = ["B01", "B02", "B03", "B03I"];
    public const int MaxCompanies = 20;

    private sealed record Co(int Id, string Code, string Name, string? TaxCode);
    private sealed record BalanceRow(string CompanyCode, string PartnerCode, string PartnerName, string? PartnerTaxCode, string Account, decimal Balance);
    private sealed record TradeRow(string CompanyCode, string Kind, string PartnerCode, string PartnerName, string? PartnerTaxCode, decimal Amount);
    private sealed record MixRow(string CompanyCode, string? PartnerTaxCode, string Account, decimal Amount);
    private sealed record StockRow(string Buyer, string? SellerTax, string Item, decimal Qty, decimal Value);
    private sealed record OnHandRow(string Company, string Item, decimal Qty);
    private sealed record MarginRow(string Seller, string? BuyerTax, string Item, decimal Revenue, decimal Cost);
    private sealed record PairAmount(string Company, string? PartnerTax, decimal Amount);

    /// <summary>Điều kiện "đối tượng là đơn vị khác trong nhóm" (theo mã số thuế) cho truy vấn có bí danh p (đối tượng), c (đơn vị).</summary>
    private const string Group = "nullif(trim(p.tax_code), '') = any(@taxCodes) and nullif(trim(p.tax_code), '') is distinct from nullif(trim(c.tax_code), '')";

    /// <summary>Doanh thu / giá vốn đơn vị bán cho đơn vị trong nhóm (HD, trả lại TL âm) theo mã hàng, trong khoảng [from, to] (from null = từ đầu).</summary>
    private static async Task<List<Consolidation.IntraMargin>> MarginsAsync(System.Data.IDbConnection conn, int[] ids, string[] taxCodes, DateTime? from, DateTime to,
        Func<string?, string?> counter)
        => (await conn.QueryAsync<MarginRow>($"""
            select c.code as "Seller", nullif(trim(p.tax_code), '') as "BuyerTax", i.code as "Item",
                   sum(l.net_vnd * s.k) as "Revenue", sum(coalesce(l.cost_amount, 0) * s.k) as "Cost"
            from vouchers v join trade_lines l on l.voucher_id = v.id join partners p on p.id = v.partner_id join companies c on c.id = v.company_id
            join items i on i.id = l.item_id cross join lateral (select case when v.voucher_type = 'TL' then -1 else 1 end as k) s
            where v.company_id = any(@ids) and v.status = 'posted' and v.voucher_type in ('HD', 'TL') and {Group}
              and (@from::date is null or v.posting_date >= @from::date) and v.posting_date <= @to::date
            group by 1, 2, 3
            """, new { ids, taxCodes, from, to })).Where(r => counter(r.BuyerTax) is not null)
            .Select(r => new Consolidation.IntraMargin(r.Seller, counter(r.BuyerTax)!, r.Item, r.Revenue, r.Cost)).ToList();

    /// <summary>Lãi nội bộ chưa thực hiện trong hàng tồn kho tại ngày (hàng mua của đơn vị trong nhóm còn tồn × tỷ lệ lãi gộp người bán).</summary>
    private static async Task<List<(string Seller, string Buyer, decimal Stock, decimal Profit)>> UnrealizedAsync(System.Data.IDbConnection conn, int[] ids,
        string[] taxCodes, DateTime date, Func<string?, string?> counter)
    {
        var bought = (await conn.QueryAsync<StockRow>($"""
            select c.code as "Buyer", nullif(trim(p.tax_code), '') as "SellerTax", i.code as "Item",
                   sum(l.quantity * s.k) as "Qty", sum(l.net_vnd * s.k) as "Value"
            from vouchers v join trade_lines l on l.voucher_id = v.id join partners p on p.id = v.partner_id join companies c on c.id = v.company_id
            join items i on i.id = l.item_id cross join lateral (select case when v.voucher_type = 'TM' then -1 else 1 end as k) s
            where v.company_id = any(@ids) and v.status = 'posted' and v.voucher_type in ('MH', 'TM') and i.item_type <> 'service' and {Group}
              and v.posting_date <= @date::date and left(coalesce(l.account, '15'), 2) = '15'   -- chỉ hàng ghi vào TK hàng tồn kho (không phải TSCĐ / chi phí)
            group by 1, 2, 3
            """, new { ids, taxCodes, date })).ToList();
        if (bought.Count == 0) return [];
        var onHand = (await conn.QueryAsync<OnHandRow>("""
            select c.code as "Company", i.code as "Item", sum(x.q) as "Qty" from (
                select company_id, item_id, quantity as q from item_openings where company_id = any(@ids)
                union all
                select company_id, item_id, qty_in - qty_out from stock_entries where company_id = any(@ids) and posting_date <= @date::date
            ) x join items i on i.id = x.item_id join companies c on c.id = x.company_id
            group by 1, 2
            """, new { ids, date })).ToDictionary(r => (r.Company, r.Item), r => r.Qty);
        var margins = await MarginsAsync(conn, ids, taxCodes, null, date, counter);
        return Consolidation.UnrealizedInventory(
            bought.Where(b => counter(b.SellerTax) is not null)
                .Select(b => new Consolidation.IntraStock(counter(b.SellerTax)!, b.Buyer, b.Item, b.Qty, b.Value, onHand.GetValueOrDefault((b.Buyer, b.Item)))),
            margins);
    }

    /// <summary>Tỷ lệ lãi nội bộ trong tài sản mua trong kỳ theo cặp (lãi / giá trị) — cho phần loại trừ doanh thu + giá vốn ở B02.</summary>
    private static Func<string, string, decimal?> AssetMargin(List<(string Seller, string Buyer, decimal Amount, decimal Profit)> rows)
        => (s, b) => rows.FirstOrDefault(r => r.Seller == s && r.Buyer == b) is { Amount: > 0 } r ? r.Profit / r.Amount : null;

    private sealed record AssetLineRow(long VoucherId, DateTime PostingDate, string Buyer, string? SellerTax, string Item, string Account, decimal Amount);
    private sealed record LinkedRow(long VoucherId, string Code, string Account, decimal OriginalCost, decimal Accumulated, bool Disposed, string? ExpenseAccount);

    /// <summary>Dòng hàng mua của đơn vị trong nhóm ghi vào TSCĐ / XDCB (TK 211 / 213 / 217 / 241) đến ngày, theo chứng từ + TK (trả lại TM âm).</summary>
    private static async Task<List<AssetLineRow>> AssetLinesAsync(System.Data.IDbConnection conn, int[] ids, string[] taxCodes, DateTime to,
        Func<string?, string?> counter)
        => (await conn.QueryAsync<AssetLineRow>($"""
            select v.id as "VoucherId", v.posting_date::timestamp as "PostingDate", c.code as "Buyer", nullif(trim(p.tax_code), '') as "SellerTax",
                   coalesce(i.code, '') as "Item", left(l.account, 3) as "Account",
                   sum(l.net_vnd * case when v.voucher_type = 'TM' then -1 else 1 end) as "Amount"
            from vouchers v join trade_lines l on l.voucher_id = v.id join partners p on p.id = v.partner_id join companies c on c.id = v.company_id
            left join items i on i.id = l.item_id
            where v.company_id = any(@ids) and v.status = 'posted' and v.voucher_type in ('MH', 'TM') and {Group}
              and v.posting_date <= @to::date and left(l.account, 3) in ('211', '213', '217', '241')
            group by 1, 2, 3, 4, 5, 6
            """, new { ids, taxCodes, to })).Where(r => counter(r.SellerTax) is not null).ToList();

    /// <summary>Hàng mua của đơn vị trong nhóm ghi vào TSCĐ / XDCB trong khoảng → lãi nội bộ theo cặp.</summary>
    private static async Task<List<(string Seller, string Buyer, decimal Amount, decimal Profit)>> AssetBuysAsync(System.Data.IDbConnection conn, int[] ids,
        string[] taxCodes, DateTime? from, DateTime to, Func<string?, string?> counter)
    {
        var rows = (await AssetLinesAsync(conn, ids, taxCodes, to, counter)).Where(r => from is null || r.PostingDate >= from).ToList();
        if (rows.Count == 0) return [];
        return Consolidation.UnrealizedAssets(rows.Select(r => new Consolidation.AssetBuy(counter(r.SellerTax)!, r.Buyer, r.Item, r.Amount)),
            await MarginsAsync(conn, ids, taxCodes, null, to, counter));
    }

    /// <summary>
    /// Lãi nội bộ trong từng tài sản tại ngày: tài sản liên kết chứng từ mua nội bộ (Tài sản › Liên kết chứng từ ghi tăng) — hao mòn luỹ kế = hao mòn đầu
    /// + các tháng đã trích đến tháng của ngày; tài sản giảm đến ngày thì lãi đã thực hiện.
    /// </summary>
    private static async Task<List<Consolidation.AssetProfit>> AssetProfitsAsync(System.Data.IDbConnection conn, int[] ids, string[] taxCodes, DateTime date,
        Func<string?, string?> counter)
    {
        var rows = await AssetLinesAsync(conn, ids, taxCodes, date, counter);
        if (rows.Count == 0) return [];
        var vids = rows.Select(r => r.VoucherId).Distinct().ToArray();
        var assets = await conn.QueryAsync<LinkedRow>("""
            select f.increase_voucher_id as "VoucherId", f.code as "Code", f.asset_account as "Account", f.original_cost as "OriginalCost",
                   coalesce(f.accumulated_opening, 0) + coalesce((select sum(d.amount) from depreciation_lines d
                                                                  where d.asset_id = f.id and d.year * 12 + d.month <= @ym), 0) as "Accumulated",
                   (f.disposal_date is not null and f.disposal_date <= @date::date) as "Disposed", f.expense_account as "ExpenseAccount"
            from fixed_assets f
            where f.increase_voucher_id = any(@vids) and f.increase_linked and f.company_id = any(@ids) and left(f.asset_account, 3) in ('211', '213', '217')
            """, new { vids, ids, ym = date.Year * 12 + date.Month, date });
        return Consolidation.AssetProfits(rows.Select(r => new Consolidation.AssetPurchase(r.VoucherId, counter(r.SellerTax)!, r.Buyer, r.Item, r.Account, r.Amount)),
            assets.Select(a => new Consolidation.LinkedAsset(a.VoucherId, a.Code, a.Account, a.OriginalCost, a.Accumulated, a.Disposed, a.ExpenseAccount)),
            await MarginsAsync(conn, ids, taxCodes, null, date, counter));
    }

    /// <summary>Thuế suất TNDN (%) từng đơn vị (Hệ thống › Tham số) theo mã đơn vị.</summary>
    private static async Task<Dictionary<string, decimal>> CitRatesAsync(System.Data.IDbConnection conn, IEnumerable<Co> cos)
    {
        var d = new Dictionary<string, decimal>();
        foreach (var c in cos) d[c.Code] = (await SystemExtraEndpoints.SettingsAsync(conn, c.Id)).CitRate;
        return d;
    }

    private static Consolidation.Result DeferredTaxResult(Dictionary<string, decimal> line, decimal amount, string note)
        => amount == 0 ? new([], [], []) : new(line, line.Select(x => new Consolidation.Elim("deferred-tax", "", "", x.Key, Math.Abs(x.Value))).Take(1).ToList(), [note]);

    /// <summary>Khoản đầu tư (TK 221) vào đơn vị trong nhóm và vốn góp (4111) của đơn vị đó tại ngày.</summary>
    /// <param name="linked">Cặp (công ty mẹ, công ty con) đã khai báo quan hệ hợp nhất — loại trừ đầy đủ ở EliminateSubsidiary, không loại giản lược ở đây.</param>
    /// <param name="amounts">Nhận số dư TK 221 theo cặp (nhà đầu tư, đơn vị nhận đầu tư) — giá phí khi quan hệ không ghi giá phí.</param>
    private static async Task<Consolidation.Result> InvestmentsAsync(System.Data.IDbConnection conn, int[] ids, string[] taxCodes, DateTime date,
        Func<string?, string?> counter, HashSet<(string, string)>? linked = null, Dictionary<(string, string), decimal>? amounts = null)
    {
        const string Bal = """
            from (
                select company_id, account, partner_id, debit - credit as d from opening_balances where company_id = any(@ids)
                union all
                select company_id, account, partner_id, debit - credit from ledger_entries where company_id = any(@ids) and posting_date <= @date::date
            ) x join companies c on c.id = x.company_id left join partners p on p.id = x.partner_id
            """;
        var inv = (await conn.QueryAsync<PairAmount>($"""
            select c.code as "Company", nullif(trim(p.tax_code), '') as "PartnerTax", sum(x.d) as "Amount" {Bal}
            where x.account like '221%' and {Group} group by 1, 2 having sum(x.d) > 0
            """, new { ids, taxCodes, date })).ToList();
        if (amounts is not null)
            foreach (var r in inv.Where(r => counter(r.PartnerTax) is not null)) amounts[(r.Company, counter(r.PartnerTax)!)] = r.Amount;
        if (linked is not null) inv = inv.Where(r => counter(r.PartnerTax) is not string sub || !linked.Contains((r.Company, sub))).ToList();
        if (inv.Count == 0) return new([], [], []);
        var cap = (await conn.QueryAsync<PairAmount>($"""
            select c.code as "Company", nullif(trim(p.tax_code), '') as "PartnerTax", -sum(x.d) as "Amount" {Bal}
            where x.account like '4111%' group by 1, 2
            """, new { ids, taxCodes, date })).ToList();
        return Consolidation.EliminateInvestments(inv.Where(r => counter(r.PartnerTax) is not null).Select(r =>
        {
            var investee = counter(r.PartnerTax)!;
            var investorTax = taxCodes.FirstOrDefault(t => counter(t) == r.Company);
            var own = cap.Where(x => x.Company == investee).ToList();
            var fromInvestor = own.Where(x => x.PartnerTax is not null && x.PartnerTax == investorTax).Sum(x => x.Amount);
            var tracked = own.Any(x => x.PartnerTax is not null);
            return new Consolidation.Investment(r.Company, investee, r.Amount, tracked ? fromInvestor : null, own.Sum(x => x.Amount));
        }));
    }

    /// <summary>
    /// Dòng tiền giữa các đơn vị trong nhóm (B03 trực tiếp): tính các chỉ tiêu B03 trên riêng các bút toán của chứng từ có đối tượng là đơn vị khác
    /// trong nhóm (đối tượng dòng sổ, không có thì đối tượng chứng từ), cộng các đơn vị → trừ ra (chỉ tiêu tổng tính lại).
    /// </summary>
    private static async Task<Consolidation.Result> IntraCashAsync(System.Data.IDbConnection conn, int[] ids, string[] taxCodes, DateTime from, DateTime to,
        FsLine[] lines)
    {
        var movs = (await conn.QueryAsync<(string Company, string Account, string Contra, decimal Debit, decimal Credit)>($"""
            select c.code, le.account,
                   case when le.voucher_type = 'TG' then '#FX'
                        when vl.fx_contra is null then le.contra_account
                        when le.account like '515%' or le.account like '635%' then '#FX'
                        else vl.fx_contra end,
                   sum(case when fx.cash then 0 else le.debit end), sum(case when fx.cash then le.credit - le.debit else le.credit end)
            from ledger_entries le left join voucher_lines vl on vl.id = le.line_id join vouchers v on v.id = le.voucher_id
            join companies c on c.id = le.company_id join partners p on p.id = coalesce(le.partner_id, v.partner_id)
            cross join lateral (select vl.fx_contra is not null and le.account ~ '^11[123]' as cash) fx
            where le.company_id = any(@ids) and le.posting_date between @from::date and @to::date and le.voucher_type <> 'KC' and {Group}
            group by 1, 2, 3
            """, new { ids, taxCodes, from = from.Date, to = to.Date })).ToList();
        var deltas = new Dictionary<string, decimal>();
        var elims = new List<Consolidation.Elim>();
        foreach (var g in movs.GroupBy(m => m.Company))
        {
            var v = FinancialReports.Evaluate(lines, new FsData([], g.Select(m => new FsMovement(m.Account, m.Contra, m.Debit, m.Credit)).ToList()));
            foreach (var l in lines.Where(l => l.Code.Length > 0 && !Consolidation.IsSum(l.Formula)))
            {
                var x = v.GetValueOrDefault(l.Code);
                if (x == 0) continue;
                deltas[l.Code] = deltas.GetValueOrDefault(l.Code) - x;
                elims.Add(new("cash", g.Key, "", l.Code, x));
            }
        }
        var notes = new List<string>();
        var net = -deltas.Where(d => lines.Any(l => l.Code == d.Key && !Consolidation.IsSum(l.Formula) && l.Code is not "60" and not "61")).Sum(d => d.Value);
        if (net != 0)
            notes.Add($"Dòng tiền nội bộ hai bên không khớp (chênh {Consolidation.Fmt(net)}): một đơn vị đã ghi thu / chi mà đơn vị kia chưa ghi — tiền cuối kỳ hợp nhất "
                      + "lệch số dư tiền tương ứng, cần đối chiếu.");
        return new(deltas, elims, notes);
    }

    /// <summary>Số dư công nợ giữa các đơn vị trong nhóm (131, 331, 136, 336, 1388, 3388 theo đối tượng có mã số thuế đơn vị khác) tại ngày.</summary>
    private static async Task<List<BalanceRow>> BalanceRowsAsync(System.Data.IDbConnection conn, int[] ids, string[] taxCodes, DateTime to)
        => (await conn.QueryAsync<BalanceRow>("""
            select c.code as "CompanyCode", p.code as "PartnerCode", p.name as "PartnerName", nullif(trim(p.tax_code), '') as "PartnerTaxCode",
                   left(x.account, 3) as "Account", sum(x.d) as "Balance"
            from (
                select company_id, account, partner_id, debit - credit as d from opening_balances where company_id = any(@ids)
                union all
                select company_id, account, partner_id, debit - credit from ledger_entries where company_id = any(@ids) and posting_date <= @to::date
            ) x
            join partners p on p.id = x.partner_id join companies c on c.id = x.company_id
            where x.account ~ '^(131|331|136|336|1388|3388)' and nullif(trim(p.tax_code), '') = any(@taxCodes)
              and nullif(trim(p.tax_code), '') is distinct from nullif(trim(c.tax_code), '')
            group by 1, 2, 3, 4, 5 having sum(x.d) <> 0 order by 1, 2, 5
            """, new { ids, to, taxCodes })).ToList();

    private static Consolidation.Result BalanceElims(IEnumerable<BalanceRow> rows, Func<string?, string?> counter)
        => Consolidation.EliminateBalances(rows.Where(r => counter(r.PartnerTaxCode) is not null)
            .Select(r => new Consolidation.Balance(r.CompanyCode, counter(r.PartnerTaxCode)!, r.Account, Math.Max(r.Balance, 0), Math.Max(-r.Balance, 0))));

    /// <summary>
    /// B03 gián tiếp hợp nhất: phần II, III (cùng mã với B03 trực tiếp) — loại dòng tiền nội bộ như B03 trực tiếp. Phần I: 01 lợi nhuận trước thuế bớt
    /// thay đổi lãi nội bộ chưa thực hiện (tồn kho, tài sản), phân bổ lợi thế thương mại, cộng lãi mua rẻ; 02 khấu hao bớt phần trên lãi nội bộ, cộng phân
    /// bổ lợi thế thương mại; 07 phần lãi nội bộ tài sản / lãi mua rẻ (không bằng tiền); 10 hàng tồn kho; 09 / 11 phải thu / phải trả nội bộ (thay đổi phần
    /// loại trừ đầu kỳ – cuối kỳ); 16 phần còn lại để lưu chuyển kinh doanh (20) đúng bằng phần loại trừ dòng tiền kinh doanh nội bộ — tiền cuối kỳ không đổi.
    /// </summary>
    private static async Task<Consolidation.Result> IndirectAsync(System.Data.IDbConnection conn, Db db, int[] ids, string[] taxCodes, DateTime from, DateTime to,
        List<Co> cos, List<FinancialEndpoints.FsResult> results, Func<string?, string?> counter, List<string> warnings)
    {
        var direct = await IntraCashAsync(conn, ids, taxCodes, from, to, FinancialReports.CashFlow);
        string[] operating = ["01", "02", "03", "04", "05", "06", "07"];
        var deltas = direct.Deltas.Where(d => !operating.Contains(d.Key) && d.Key is not "20").ToDictionary(d => d.Key, d => d.Value);
        var target = direct.Deltas.Where(d => operating.Contains(d.Key)).Sum(d => d.Value);
        var elims = direct.Rows.Where(r => !operating.Contains(r.Line)).ToList();
        void Add(string line, decimal v, string kind)
        {
            if (v == 0) return;
            deltas[line] = deltas.GetValueOrDefault(line) + v;
            elims.Add(new(kind, "", "", line, v));
        }
        var start = from.AddDays(-1);
        var uEnd = (await UnrealizedAsync(conn, ids, taxCodes, to, counter)).Where(x => x.Profit > 0).Sum(x => x.Profit);
        var uStart = (await UnrealizedAsync(conn, ids, taxCodes, start, counter)).Where(x => x.Profit > 0).Sum(x => x.Profit);
        var apEnd = await AssetProfitsAsync(conn, ids, taxCodes, to, counter);
        var apStart = await AssetProfitsAsync(conn, ids, taxCodes, start, counter);
        var assetNet = Consolidation.AssetGroups(apEnd).Sum(x => x.Profit - x.Depreciated) - Consolidation.AssetGroups(apStart).Sum(x => x.Profit - x.Depreciated);
        var dep = Consolidation.AssetDepreciationInPeriod(apStart, apEnd).Rows.Where(r => r.Kind == "unrealized-asset-dep").Sum(r => r.Amount);
        decimal amort = 0, gain = 0;
        var links = await LinksAsync(conn, ids);
        if (links.Count > 0)
        {
            var amounts = new Dictionary<(string, string), decimal>();
            if (links.Any(l => l.Cost is null)) await InvestmentsAsync(conn, ids, taxCodes, to, counter, null, amounts);
            foreach (var s in await SubsidiariesAsync(db, links, amounts, warnings))
            {
                var p = Consolidation.SubsidiaryPeriod(s, 0, from, to);
                amort += p.Deltas.GetValueOrDefault("26");
                gain += p.Deltas.GetValueOrDefault("31");
            }
        }
        Add("01", -(uEnd - uStart) - assetNet - amort + gain, "unrealized-inventory");
        Add("02", -dep + amort, "unrealized-asset-dep");
        Add("07", assetNet + dep - gain, "unrealized-asset");
        Add("10", uEnd - uStart, "unrealized-inventory");
        // Công nợ nội bộ: phần loại trừ phải thu (131, 132, 136) / phải trả (311, 312, 319) cuối kỳ − đầu kỳ.
        static (decimal Recv, decimal Pay) Of(Consolidation.Result r)
            => (-new[] { "131", "132", "136" }.Sum(c => r.Deltas.GetValueOrDefault(c)), -new[] { "311", "312", "319" }.Sum(c => r.Deltas.GetValueOrDefault(c)));
        var bEnd = Of(BalanceElims(await BalanceRowsAsync(conn, ids, taxCodes, to), counter));
        var bStart = Of(BalanceElims(await BalanceRowsAsync(conn, ids, taxCodes, start), counter));
        Add("09", bEnd.Recv - bStart.Recv, "balance");
        Add("11", -(bEnd.Pay - bStart.Pay), "balance");
        var sofar = new[] { "01", "02", "03", "04", "05", "06", "07", "09", "10", "11", "12", "13", "14", "15" }.Sum(c => deltas.GetValueOrDefault(c));
        Add("16", target - sofar, "cash");
        var notes = direct.Notes.ToList();
        notes.Add("Lưu chuyển tiền tệ gián tiếp hợp nhất: lợi nhuận trước thuế bỏ lãi nội bộ chưa thực hiện tăng trong kỳ, điều chỉnh khấu hao / phân bổ lợi thế "
                  + "thương mại, tồn kho và công nợ nội bộ; chỉ tiêu 16 nhận phần chênh để lưu chuyển kinh doanh khớp loại trừ dòng tiền nội bộ.");
        return new(deltas, elims, notes);
    }

    private sealed record LinkRow(int Id, int ParentId, string ParentCode, int SubId, string SubCode, decimal Percent, DateTime Acquired, decimal? Cost,
        decimal? EquityAtAcq, int GoodwillYears, string Method, string? SubTax);

    private static async Task<List<LinkRow>> LinksAsync(System.Data.IDbConnection conn, int[] ids)
        => (await conn.QueryAsync<LinkRow>("""
            select l.id as "Id", l.parent_company_id as "ParentId", pc.code as "ParentCode", l.subsidiary_company_id as "SubId", sc.code as "SubCode",
                   l.ownership_percent as "Percent", l.acquisition_date::timestamp as "Acquired", l.investment_cost as "Cost",
                   l.equity_at_acquisition as "EquityAtAcq", l.goodwill_years as "GoodwillYears", l.method as "Method",
                   nullif(trim(sc.tax_code), '') as "SubTax"
            from consolidation_links l join companies pc on pc.id = l.parent_company_id join companies sc on sc.id = l.subsidiary_company_id
            where l.parent_company_id = any(@ids) and l.subsidiary_company_id = any(@ids) and l.method = 'full'
            """, new { ids })).ToList();

    /// <summary>
    /// Công ty liên kết (phương pháp vốn chủ sở hữu) của các công ty mẹ được chọn: B01 điều chỉnh 252 / LNST, B02 chỉ tiêu 24. Công ty liên kết không cộng
    /// vào báo cáo (đang chọn → cảnh báo). Giá phí: khai báo hoặc số dư TK 222 của công ty mẹ theo đối tượng có mã số thuế của công ty liên kết.
    /// </summary>
    private static async Task<Consolidation.Result?> AssociatesAsync(System.Data.IDbConnection conn, Db db, int[] ids, List<Co> cos, string code, DateTime from,
        DateTime to, List<string> warnings)
    {
        var links = (await conn.QueryAsync<LinkRow>("""
            select l.id as "Id", l.parent_company_id as "ParentId", pc.code as "ParentCode", l.subsidiary_company_id as "SubId", sc.code as "SubCode",
                   l.ownership_percent as "Percent", l.acquisition_date::timestamp as "Acquired", l.investment_cost as "Cost",
                   l.equity_at_acquisition as "EquityAtAcq", l.goodwill_years as "GoodwillYears", l.method as "Method",
                   nullif(trim(sc.tax_code), '') as "SubTax"
            from consolidation_links l join companies pc on pc.id = l.parent_company_id join companies sc on sc.id = l.subsidiary_company_id
            where l.parent_company_id = any(@ids) and l.method = 'equity' and l.acquisition_date <= @to::date
            """, new { ids, to })).ToList();
        if (links.Count == 0) return null;
        var parts = new List<Consolidation.Result>();
        foreach (var l in links)
        {
            if (cos.Any(c => c.Id == l.SubId))
                warnings.Add($"{l.SubCode} là công ty liên kết (phương pháp vốn chủ sở hữu) — không cộng báo cáo của {l.SubCode}: bỏ chọn đơn vị này.");
            var cost = l.Cost ?? await conn.ExecuteScalarAsync<decimal>("""
                select coalesce(sum(x.d), 0) from (
                    select account, partner_id, debit - credit as d from opening_balances where company_id = @pid
                    union all select account, partner_id, debit - credit from ledger_entries where company_id = @pid and posting_date <= @to::date
                ) x join partners p on p.id = x.partner_id where x.account like '222%' and nullif(trim(p.tax_code), '') = @tax
                """, new { pid = l.ParentId, to, tax = l.SubTax });
            var eqAcq = l.EquityAtAcq ?? (await FinancialEndpoints.BuildFinancial(db, l.SubId, "B01", l.Acquired, l.Acquired)).Current.GetValueOrDefault("400");
            var a = new Consolidation.Subsidiary(l.ParentCode, l.SubCode, l.Percent, l.Acquired, cost, eqAcq, l.GoodwillYears);
            if (code == "B01")
            {
                var b = await FinancialEndpoints.BuildFinancial(db, l.SubId, "B01", from, to);
                parts.Add(Consolidation.EquityPickup(a, b.Current.GetValueOrDefault("400"), b.Previous.GetValueOrDefault("400"), to));
            }
            else
            {
                // Chỉ phần lợi nhuận sau ngày mua.
                var start = l.Acquired.Date > from.Date ? l.Acquired.Date : from.Date;
                var p = await FinancialEndpoints.BuildFinancial(db, l.SubId, "B02", start, to);
                parts.Add(Consolidation.EquityPickupPeriod(a, p.Current.GetValueOrDefault("60")));
            }
        }
        return Consolidation.Merge(parts);
    }

    /// <summary>
    /// Hợp nhất nhiều cấp: phần công ty mẹ cao nhất hưởng trong công ty mẹ trực tiếp của từng công ty con = tích tỷ lệ sở hữu đi ngược lên các cấp
    /// (quan hệ hợp nhất toàn bộ giữa các đơn vị được chọn; tối đa 10 cấp, vòng lặp → dừng).
    /// </summary>
    private static Dictionary<string, decimal> Attributions(List<LinkRow> links, Dictionary<int, List<Consolidation.OwnershipChange>>? changes = null,
        DateTime? at = null)
    {
        decimal Pct(LinkRow l) => changes is not null && at is DateTime d && changes.TryGetValue(l.Id, out var ch)
            ? ch.Where(c => c.Date.Date <= d.Date).OrderBy(c => c.Date).LastOrDefault()?.Percent ?? l.Percent : l.Percent;
        var parentOf = links.ToDictionary(l => l.SubCode, l => (l.ParentCode, Percent: Pct(l)));
        var r = new Dictionary<string, decimal>();
        foreach (var l in links)
        {
            decimal attr = 1;
            var cur = l.ParentCode;
            for (var depth = 0; depth < 10 && parentOf.TryGetValue(cur, out var up) && up.ParentCode != l.SubCode; depth++)
            {
                attr *= up.Percent / 100m;
                cur = up.ParentCode;
            }
            r[l.SubCode] = attr;
        }
        return r;
    }

    /// <summary>Các lần thay đổi tỷ lệ sở hữu (098) theo quan hệ hợp nhất.</summary>
    private static async Task<Dictionary<int, List<Consolidation.OwnershipChange>>> ChangesAsync(System.Data.IDbConnection conn, IEnumerable<LinkRow> links)
    {
        var ids = links.Select(l => l.Id).ToArray();
        return (await conn.QueryAsync<(int LinkId, DateTime Date, decimal Percent, decimal Consideration)>("""
            select link_id, change_date::timestamp, ownership_percent, consideration from consolidation_link_changes where link_id = any(@ids) order by change_date
            """, new { ids })).GroupBy(x => x.LinkId).ToDictionary(g => g.Key, g => g.Select(x => new Consolidation.OwnershipChange(x.Date, x.Percent, x.Consideration)).ToList());
    }

    /// <summary>Số dư TK 221 theo cặp (công ty mẹ, công ty con) tại ngày.</summary>
    private static async Task<Dictionary<(string, string), decimal>> InvestmentAmountsAt(System.Data.IDbConnection conn, int[] ids, string[] taxCodes, DateTime date,
        Func<string?, string?> counter)
    {
        var a = new Dictionary<(string, string), decimal>();
        await InvestmentsAsync(conn, ids, taxCodes, date, counter, null, a);
        return a;
    }

    /// <summary>Công ty con hợp nhất đầy đủ: giá phí (khai báo hoặc số dư 221), vốn chủ sở hữu tại ngày mua (khai báo hoặc theo sổ công ty con).</summary>
    private static async Task<List<Consolidation.Subsidiary>> SubsidiariesAsync(Db db, List<LinkRow> links, Dictionary<(string, string), decimal> amounts, List<string> warnings)
    {
        var r = new List<Consolidation.Subsidiary>();
        foreach (var l in links)
        {
            var cost = l.Cost ?? amounts.GetValueOrDefault((l.ParentCode, l.SubCode));
            if (l.Cost is null && cost == 0)
                warnings.Add($"{l.ParentCode} chưa ghi khoản đầu tư vào {l.SubCode} (TK 221 theo đối tượng có mã số thuế của {l.SubCode}) và quan hệ hợp nhất không ghi giá phí — giá phí coi bằng 0.");
            var eq = l.EquityAtAcq ?? (await FinancialEndpoints.BuildFinancial(db, l.SubId, "B01", l.Acquired, l.Acquired)).Current.GetValueOrDefault("400");
            r.Add(new(l.ParentCode, l.SubCode, l.Percent, l.Acquired, cost, eq, l.GoodwillYears));
        }
        return r;
    }

    public static void Map(RouteGroupBuilder api)
    {
        // Quan hệ công ty mẹ – con cho hợp nhất đầy đủ (dữ liệu nhóm, không thuộc một đơn vị): quản trị hệ thống khai báo.
        var cl = api.MapGroup("/consolidation-links").RequireAuthorization();
        cl.MapGet("", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select l.id, l.parent_company_id, pc.code as parent_code, pc.name as parent_name, l.subsidiary_company_id, sc.code as subsidiary_code,
                       sc.name as subsidiary_name, l.ownership_percent, l.acquisition_date, l.investment_cost, l.equity_at_acquisition, l.goodwill_years, l.note, l.method
                from consolidation_links l join companies pc on pc.id = l.parent_company_id join companies sc on sc.id = l.subsidiary_company_id
                order by pc.code, sc.code
                """));
        }).RequirePerm(Perm.ReportView);
        async Task<IResult> SaveLink(HttpContext ctx, Db db, int? id, ConsolidationLinkInput i)
        {
            if (i.ParentCompanyId == i.SubsidiaryCompanyId) throw new ErpException("Công ty mẹ và công ty con phải khác nhau.");
            if (i.OwnershipPercent is not (> 0 and <= 100)) throw new ErpException("Tỷ lệ sở hữu từ trên 0 đến 100%.");
            if (i.GoodwillYears is < 1 or > 10) throw new ErpException("Lợi thế thương mại phân bổ tối đa 10 năm.");
            if (i.InvestmentCost is < 0) throw new ErpException("Giá phí khoản đầu tư không được âm.");
            var method = string.IsNullOrWhiteSpace(i.Method) ? "full" : i.Method.Trim();
            if (method is not ("full" or "equity")) throw new ErpException("Cách hợp nhất phải là hợp nhất toàn bộ (công ty con) hoặc vốn chủ sở hữu (công ty liên kết).");
            await using var conn = await db.OpenAsync();
            if (await conn.ExecuteScalarAsync<int>("select count(*) from companies where id in (@a, @b)", new { a = i.ParentCompanyId, b = i.SubsidiaryCompanyId }) != 2)
                throw new ErpException("Không tìm thấy công ty mẹ / công ty con.");
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from consolidation_links where subsidiary_company_id = @p and parent_company_id = @s)",
                    new { p = i.ParentCompanyId, s = i.SubsidiaryCompanyId }))
                throw new ErpException("Hai đơn vị đang khai báo theo chiều ngược lại (con là mẹ của mẹ).");
            var args = new { id, i.ParentCompanyId, i.SubsidiaryCompanyId, i.OwnershipPercent, acq = i.AcquisitionDate.Date, i.InvestmentCost, i.EquityAtAcquisition,
                i.GoodwillYears, note = string.IsNullOrWhiteSpace(i.Note) ? null : i.Note.Trim(), u = ctx.UserId(), method };
            try
            {
                var newId = id is null
                    ? await conn.ExecuteScalarAsync<int>("""
                        insert into consolidation_links(parent_company_id, subsidiary_company_id, ownership_percent, acquisition_date, investment_cost,
                            equity_at_acquisition, goodwill_years, note, updated_by, method)
                        values (@ParentCompanyId, @SubsidiaryCompanyId, @OwnershipPercent, @acq, @InvestmentCost, @EquityAtAcquisition, @GoodwillYears, @note, @u, @method)
                        returning id
                        """, args)
                    : await conn.ExecuteAsync("""
                        update consolidation_links set parent_company_id = @ParentCompanyId, subsidiary_company_id = @SubsidiaryCompanyId,
                            ownership_percent = @OwnershipPercent, acquisition_date = @acq, investment_cost = @InvestmentCost,
                            equity_at_acquisition = @EquityAtAcquisition, goodwill_years = @GoodwillYears, note = @note, method = @method, updated_by = @u, updated_at = now()
                        where id = @id
                        """, args) == 1 ? id.Value : throw new ErpException("Không tìm thấy quan hệ hợp nhất.", 404);
                return Results.Ok(new { id = newId });
            }
            catch (Npgsql.PostgresException e) when (e.SqlState == "23505")
            {
                throw new ErpException("Công ty con này đã có công ty mẹ.", 409);
            }
        }
        cl.MapPost("", (HttpContext ctx, Db db, ConsolidationLinkInput i) => SaveLink(ctx, db, null, i)).RequirePerm(Perm.SysAdmin);
        cl.MapPut("/{id:int}", (HttpContext ctx, Db db, int id, ConsolidationLinkInput i) => SaveLink(ctx, db, id, i)).RequirePerm(Perm.SysAdmin);
        // Thay đổi tỷ lệ sở hữu (mua thêm / bán bớt, vẫn kiểm soát).
        cl.MapGet("/{id:int}/changes", async (Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select id, change_date, ownership_percent, consideration, note from consolidation_link_changes where link_id = @id order by change_date
                """, new { id }));
        }).RequirePerm(Perm.ReportView);
        cl.MapPost("/{id:int}/changes", async (HttpContext ctx, Db db, int id, OwnershipChangeInput i) =>
        {
            if (i.OwnershipPercent is not (> 0 and <= 100)) throw new ErpException("Tỷ lệ sở hữu sau thay đổi từ trên 0 đến 100%.");
            if (i.Consideration < 0) throw new ErpException("Số tiền không được âm.");
            await using var conn = await db.OpenAsync();
            var acq = await conn.ExecuteScalarAsync<DateTime?>("select acquisition_date::timestamp from consolidation_links where id = @id", new { id })
                ?? throw new ErpException("Không tìm thấy quan hệ hợp nhất.", 404);
            if (i.ChangeDate.Date <= acq.Date) throw new ErpException("Ngày thay đổi phải sau ngày mua (nắm quyền kiểm soát).");
            try
            {
                var cid = await conn.ExecuteScalarAsync<int>("""
                    insert into consolidation_link_changes(link_id, change_date, ownership_percent, consideration, note)
                    values (@id, @d::date, @OwnershipPercent, @Consideration, @note) returning id
                    """, new { id, d = i.ChangeDate.Date, i.OwnershipPercent, i.Consideration, note = string.IsNullOrWhiteSpace(i.Note) ? null : i.Note.Trim() });
                return Results.Ok(new { id = cid });
            }
            catch (Npgsql.PostgresException e) when (e.SqlState == "23505")
            {
                throw new ErpException("Ngày này đã có một lần thay đổi tỷ lệ.", 409);
            }
        }).RequirePerm(Perm.SysAdmin);
        cl.MapDelete("/changes/{cid:int}", async (Db db, int cid) =>
        {
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("delete from consolidation_link_changes where id = @cid", new { cid });
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);
        cl.MapDelete("/{id:int}", async (Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("delete from consolidation_links where id = @id", new { id });
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // Không qua CompanyScope (một đơn vị): tự kiểm người dùng được vào từng đơn vị chọn.
        var g = api.MapGroup("/reports").RequireAuthorization();

        g.MapGet("/financial-combined", async (HttpContext ctx, Db db, string code, DateTime from, DateTime to, string companies, bool? eliminate) =>
        {
            if (!Codes.Contains(code)) throw new ErpException("Mẫu báo cáo phải là B01, B02, B03 hoặc B03I.");
            var ids = (companies ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => int.TryParse(x, out var v) ? v : throw new ErpException("Danh sách đơn vị không hợp lệ.")).Distinct().ToArray();
            if (ids.Length is < 1 or > MaxCompanies) throw new ErpException($"Chọn từ 1 đến {MaxCompanies} đơn vị.");
            await using var conn = await db.OpenAsync();
            var cos = (await conn.QueryAsync<Co>("""
                select c.id as "Id", c.code as "Code", c.name as "Name", nullif(trim(c.tax_code), '') as "TaxCode" from companies c
                where c.id = any(@ids) and c.is_active
                  and (@admin or exists(select 1 from user_companies uc where uc.company_id = c.id and uc.user_id = @userId))
                order by c.code
                """, new { ids, admin = ctx.User.IsAdmin(), userId = ctx.UserId() })).ToList();
            if (cos.Count != ids.Length) throw new ErpException("Có đơn vị không tồn tại, đã ngừng dùng hoặc bạn không được phép xem.", 403);

            var results = new List<FinancialEndpoints.FsResult>();
            foreach (var c in cos) results.Add(await FinancialEndpoints.BuildFinancial(db, c.Id, code, from, to));
            var first = results[0];
            var warnings = cos.Zip(results).SelectMany(x => x.Second.Warnings.Select(w => $"{x.First.Code}: {w}")).ToList();

            // Giao dịch nội bộ: đối tượng có mã số thuế của một đơn vị khác trong nhóm.
            var taxCodes = cos.Select(c => c.TaxCode).OfType<string>().Distinct().ToArray();
            object intercompany;
            Consolidation.Result? elim = null;
            string? Counter(string? tax) => cos.FirstOrDefault(c => c.TaxCode == tax)?.Code;
            if (taxCodes.Length < 2)
            {
                intercompany = new { kind = "none", rows = Array.Empty<object>() };
                if (cos.Count > 1) warnings.Add("Chưa nhận ra giao dịch nội bộ: cần khai mã số thuế cho các đơn vị (Hệ thống › Đơn vị) và cho đối tượng tương ứng.");
            }
            else if (code == "B01")
            {
                var rows = await BalanceRowsAsync(conn, ids, taxCodes, to.Date);
                if (eliminate == true)
                {
                    var bal = BalanceElims(rows, Counter);
                    // Lãi nội bộ chưa thực hiện trong hàng tồn kho cuối kỳ: hàng tồn kho và LNST kỳ này cùng giảm.
                    var u = await UnrealizedAsync(conn, ids, taxCodes, to.Date, Counter);
                    var inv = new Consolidation.Result(
                        u.Sum(x => x.Profit) is var up and > 0 ? new() { ["141"] = -up, ["421b"] = -up } : [],
                        u.Where(x => x.Profit > 0).Select(x => new Consolidation.Elim("unrealized-inventory", x.Seller, x.Buyer, "141", x.Profit)).ToList(),
                        u.Where(x => x.Profit > 0).Select(x => $"{x.Buyer} còn tồn {Consolidation.Fmt(x.Stock)} hàng mua của {x.Seller}: lãi nội bộ chưa thực hiện "
                                                              + $"{Consolidation.Fmt(x.Profit)} trừ khỏi hàng tồn kho và LNST.").ToList());
                    var ap = await AssetProfitsAsync(conn, ids, taxCodes, to.Date, Counter);
                    // Thuế TNDN hoãn lại: lãi nội bộ chưa thực hiện (tồn kho + tài sản còn lại) × thuế suất của đơn vị đang giữ → tài sản thuế hoãn lại, LNST tăng.
                    var rates = await CitRatesAsync(conn, cos);
                    var dta = Consolidation.DeferredTax(Consolidation.UnrealizedByHolder(u, ap), c => rates.GetValueOrDefault(c, 20));
                    var tax = DeferredTaxResult(new() { ["262"] = dta, ["421b"] = dta }, dta,
                        $"Tài sản thuế TNDN hoãn lại trên lãi nội bộ chưa thực hiện {Consolidation.Fmt(dta)} (lãi còn lại × thuế suất TNDN đơn vị đang giữ hàng / tài sản).");
                    // Lãi nội bộ chưa thực hiện cuối năm trước (tồn kho + tài sản − thuế hoãn lại) thuộc LNST các năm trước (421a), không phải năm nay.
                    var prevYe = new DateTime(to.Year, 1, 1).AddDays(-1);
                    var uPrev = await UnrealizedAsync(conn, ids, taxCodes, prevYe, Counter);
                    var apPrev = await AssetProfitsAsync(conn, ids, taxCodes, prevYe, Counter);
                    var prevNet = uPrev.Where(x => x.Profit > 0).Sum(x => x.Profit) + Consolidation.AssetGroups(apPrev).Sum(x => x.Profit - x.Depreciated)
                                  - Consolidation.DeferredTax(Consolidation.UnrealizedByHolder(uPrev, apPrev), c => rates.GetValueOrDefault(c, 20));
                    var carry = prevNet == 0 ? new Consolidation.Result([], [], [])
                        : new Consolidation.Result(new() { ["421a"] = -prevNet, ["421b"] = prevNet }, [new("unrealized-prior", "", "", "421a", prevNet)],
                            [$"Lãi nội bộ chưa thực hiện còn lại cuối năm {prevYe.Year} (sau thuế hoãn lại) {Consolidation.Fmt(prevNet)} trình bày ở LNST các năm trước (421a)."]);
                    // Công ty con đã khai báo quan hệ hợp nhất: loại trừ đầy đủ (lợi ích cổ đông không kiểm soát, lợi thế thương mại); còn lại loại giản lược.
                    var links = await LinksAsync(conn, ids);
                    var amounts = new Dictionary<(string, string), decimal>();
                    var simple = await InvestmentsAsync(conn, ids, taxCodes, to.Date, Counter, links.Select(l => (l.ParentCode, l.SubCode)).ToHashSet(), amounts);
                    var subs = new List<Consolidation.Result>();
                    var changes = await ChangesAsync(conn, links);
                    var attr = Attributions(links, changes, to.Date);
                    foreach (var (l, s) in links.Zip(await SubsidiariesAsync(db, links, amounts, warnings)))
                    {
                        var sr = results[cos.FindIndex(c => c.Code == s.Sub)];
                        if (!changes.TryGetValue(l.Id, out var ch))
                        {
                            subs.Add(Consolidation.EliminateSubsidiary(s, sr.Current, sr.Previous.GetValueOrDefault("400"), to.Date, attr.GetValueOrDefault(s.Sub, 1)));
                            continue;
                        }
                        // Tỷ lệ đã thay đổi: LTTM tính theo giá phí tại ngày mua; giá phí hiện tại / cuối năm trước theo sổ 221 (hoặc khai báo + các lần thay đổi).

                        var key = (l.ParentCode, l.SubCode);
                        var acqCost = l.Cost ?? (await InvestmentAmountsAt(conn, ids, taxCodes, l.Acquired, Counter)).GetValueOrDefault(key);
                        var sa = s with { Cost = acqCost };
                        var costNow = l.Cost is null ? amounts.GetValueOrDefault(key) : Consolidation.CostAt(sa, ch, to.Date).Cost;
                        var costPrev = l.Cost is null ? (await InvestmentAmountsAt(conn, ids, taxCodes, prevYe, Counter)).GetValueOrDefault(key) : Consolidation.CostAt(sa, ch, prevYe).Cost;
                        subs.Add(Consolidation.EliminateSubsidiaryStepped(sa, ch, sr.Current, sr.Previous.GetValueOrDefault("400"), to.Date, costNow, costPrev,
                            attr.GetValueOrDefault(s.Sub, 1)));
                    }
                    elim = Consolidation.Merge([bal, inv, Consolidation.EliminateAssetProfits(ap), tax, carry, simple, .. subs]);
                }
                intercompany = new
                {
                    kind = "balances",
                    rows = rows.Select(r => new
                    {
                        company_code = r.CompanyCode, partner_code = r.PartnerCode, partner_name = r.PartnerName, partner_tax_code = r.PartnerTaxCode,
                        counterpart = cos.FirstOrDefault(c => c.TaxCode == r.PartnerTaxCode)?.Code, account = r.Account,
                        debit = Math.Max(r.Balance, 0), credit = Math.Max(-r.Balance, 0),
                    }),
                };
            }
            else
            {
                var rows = await conn.QueryAsync<TradeRow>("""
                    select c.code as "CompanyCode", case when v.voucher_type in ('HD', 'TL') then 'sale' else 'purchase' end as "Kind",
                           p.code as "PartnerCode", p.name as "PartnerName", nullif(trim(p.tax_code), '') as "PartnerTaxCode",
                           sum(l.net_vnd * case when v.voucher_type in ('TL', 'TM') then -1 else 1 end) as "Amount"
                    from vouchers v join trade_lines l on l.voucher_id = v.id join partners p on p.id = v.partner_id join companies c on c.id = v.company_id
                    where v.company_id = any(@ids) and v.status = 'posted' and v.voucher_type in ('HD', 'TL', 'MH', 'TM')
                      and v.posting_date between @from::date and @to::date
                      and nullif(trim(p.tax_code), '') = any(@taxCodes) and nullif(trim(p.tax_code), '') is distinct from nullif(trim(c.tax_code), '')
                    group by 1, 2, 3, 4, 5 having sum(l.net_vnd * case when v.voucher_type in ('TL', 'TM') then -1 else 1 end) <> 0 order by 1, 2, 3
                    """, new { ids, from = from.Date, to = to.Date, taxCodes });
                if (eliminate == true && code == "B02")
                {
                    // Bên mua: TK ghi Nợ của hoá đơn mua nội bộ (bỏ thuế GTGT 133), hàng mua trả lại (TM) ghi âm.
                    var mix = await conn.QueryAsync<MixRow>("""
                        select c.code as "CompanyCode", nullif(trim(p.tax_code), '') as "PartnerTaxCode",
                               left(case when v.voucher_type = 'TM' then l.credit_account else l.debit_account end, 3) as "Account",
                               sum(l.amount_vnd * case when v.voucher_type = 'TM' then -1 else 1 end) as "Amount"
                        from vouchers v join voucher_lines l on l.voucher_id = v.id join partners p on p.id = v.partner_id join companies c on c.id = v.company_id
                        where v.company_id = any(@ids) and v.status = 'posted' and v.voucher_type in ('MH', 'TM')
                          and v.posting_date between @from::date and @to::date
                          and nullif(trim(p.tax_code), '') = any(@taxCodes) and nullif(trim(p.tax_code), '') is distinct from nullif(trim(c.tax_code), '')
                          and (case when v.voucher_type = 'TM' then l.credit_account else l.debit_account end) not like '133%'
                          and (case when v.voucher_type = 'TM' then l.debit_account else l.credit_account end) not like '133%'
                        group by 1, 2, 3
                        """, new { ids, from = from.Date, to = to.Date, taxCodes });
                    var trades = Consolidation.EliminateTrades(
                        rows.Where(r => r.Kind == "sale" && Counter(r.PartnerTaxCode) is not null).Select(r => new Consolidation.Trade(r.CompanyCode, Counter(r.PartnerTaxCode)!, r.Amount)),
                        rows.Where(r => r.Kind == "purchase" && Counter(r.PartnerTaxCode) is not null).Select(r => new Consolidation.Trade(Counter(r.PartnerTaxCode)!, r.CompanyCode, r.Amount)),
                        mix.Where(x => Counter(x.PartnerTaxCode) is not null).Select(x => new Consolidation.PurchaseMix(x.CompanyCode, Counter(x.PartnerTaxCode)!, x.Account, x.Amount)),
                        AssetMargin(await AssetBuysAsync(conn, ids, taxCodes, from.Date, to.Date, Counter)));
                    // Lãi nội bộ chưa thực hiện tăng trong kỳ (cuối kỳ − đầu kỳ) → giá vốn tăng.
                    var uEnd = await UnrealizedAsync(conn, ids, taxCodes, to.Date, Counter);
                    var uStart = await UnrealizedAsync(conn, ids, taxCodes, from.Date.AddDays(-1), Counter);
                    var du = uEnd.Sum(x => x.Profit) - uStart.Sum(x => x.Profit);
                    var inv = new Consolidation.Result(du != 0 ? new() { ["11"] = du } : [],
                        du != 0 ? [new("unrealized-inventory", "", "", "11", du)] : [],
                        du != 0 ? [$"Lãi nội bộ chưa thực hiện trong hàng tồn kho: đầu kỳ {Consolidation.Fmt(uStart.Sum(x => x.Profit))}, cuối kỳ "
                                   + $"{Consolidation.Fmt(uEnd.Sum(x => x.Profit))} — giá vốn hợp nhất {(du > 0 ? "tăng" : "giảm")} {Consolidation.Fmt(Math.Abs(du))}."] : []);
                    // Khấu hao trên phần lãi nội bộ trong tài sản, tài sản giảm trong kỳ; thuế TNDN hoãn lại tăng trong kỳ → chi phí thuế hoãn lại giảm.
                    var apEnd = await AssetProfitsAsync(conn, ids, taxCodes, to.Date, Counter);
                    var apStart = await AssetProfitsAsync(conn, ids, taxCodes, from.Date.AddDays(-1), Counter);
                    var rates = await CitRatesAsync(conn, cos);
                    decimal Rate(string c) => rates.GetValueOrDefault(c, 20);
                    var dtaEnd = Consolidation.DeferredTax(Consolidation.UnrealizedByHolder(uEnd, apEnd), Rate);
                    var dtaStart = Consolidation.DeferredTax(Consolidation.UnrealizedByHolder(uStart, apStart), Rate);
                    var tax = DeferredTaxResult(new() { ["52"] = -(dtaEnd - dtaStart) }, dtaEnd - dtaStart,
                        $"Tài sản thuế TNDN hoãn lại trên lãi nội bộ chưa thực hiện: đầu kỳ {Consolidation.Fmt(dtaStart)}, cuối kỳ {Consolidation.Fmt(dtaEnd)} — "
                        + $"chi phí thuế TNDN hoãn lại {(dtaEnd > dtaStart ? "giảm" : "tăng")} {Consolidation.Fmt(Math.Abs(dtaEnd - dtaStart))}.");
                    var links = await LinksAsync(conn, ids);
                    var subs = new List<Consolidation.Result>();
                    // Giá phí theo số dư TK 221 khi quan hệ không ghi giá phí (chỉ lấy số, không dùng phần loại trừ giản lược).
                    var amounts = new Dictionary<(string, string), decimal>();
                    if (links.Any(l => l.Cost is null)) await InvestmentsAsync(conn, ids, taxCodes, to.Date, Counter, null, amounts);
                    var changes = await ChangesAsync(conn, links);
                    var attr = Attributions(links, changes, to.Date);
                    foreach (var (l, s) in links.Zip(await SubsidiariesAsync(db, links, amounts, warnings)))
                    {
                        if (!changes.TryGetValue(l.Id, out var ch))
                        {
                            subs.Add(Consolidation.SubsidiaryPeriod(s, results[cos.FindIndex(c => c.Code == s.Sub)].Current.GetValueOrDefault("60"), from.Date, to.Date,
                                attr.GetValueOrDefault(s.Sub, 1)));
                            continue;
                        }
                        // LNST công ty con theo từng đoạn giữa các lần thay đổi tỷ lệ trong kỳ.
                        var cuts = ch.Select(c => c.Date.Date).Where(d => d > from.Date && d <= to.Date).Distinct().OrderBy(d => d).ToList();
                        var starts = new List<DateTime> { from.Date }; starts.AddRange(cuts);
                        var segments = new List<(DateTime, decimal)>();
                        for (var k = 0; k < starts.Count; k++)
                        {
                            var end = k + 1 < starts.Count ? starts[k + 1].AddDays(-1) : to.Date;
                            segments.Add((starts[k], (await FinancialEndpoints.BuildFinancial(db, l.SubId, "B02", starts[k], end)).Current.GetValueOrDefault("60")));
                        }
                        var key = (l.ParentCode, l.SubCode);
                        var acqCost = l.Cost ?? (await InvestmentAmountsAt(conn, ids, taxCodes, l.Acquired, Counter)).GetValueOrDefault(key);
                        subs.Add(Consolidation.SubsidiaryPeriodStepped(s with { Cost = acqCost }, ch, segments, from.Date, to.Date, attr.GetValueOrDefault(s.Sub, 1)));
                    }
                    elim = Consolidation.Merge([trades, inv, Consolidation.AssetDepreciationInPeriod(apStart, apEnd), tax, .. subs]);
                }
                intercompany = new
                {
                    kind = "trades",
                    rows = rows.Select(r => new
                    {
                        company_code = r.CompanyCode, kind = r.Kind, partner_code = r.PartnerCode, partner_name = r.PartnerName, partner_tax_code = r.PartnerTaxCode,
                        counterpart = cos.FirstOrDefault(c => c.TaxCode == r.PartnerTaxCode)?.Code, amount = r.Amount,
                    }),
                };
            }

            if (eliminate == true && code == "B03" && taxCodes.Length >= 2)
                elim = await IntraCashAsync(conn, ids, taxCodes, from, to, first.Lines.ToArray());
            if (eliminate == true && code == "B03I" && taxCodes.Length >= 2)
                elim = await IndirectAsync(conn, db, ids, taxCodes, from.Date, to.Date, cos, results, Counter, warnings);
            // Có loại trừ: mẫu hợp nhất (lợi thế thương mại, lợi ích cổ đông không kiểm soát, LNST công ty mẹ / cổ đông không kiểm soát).
            if (eliminate == true && code is "B01" or "B02" && await AssociatesAsync(conn, db, ids, cos, code, from.Date, to.Date, warnings) is { } assoc)
                elim = elim is null ? assoc : Consolidation.Merge([elim, assoc]);
            var tpl = elim is not null && code is "B01" or "B02" ? Consolidation.ConsolidatedTemplate(first.Lines) : first.Lines.ToList();
            var totals = tpl.Where(l => l.Code.Length > 0).Select(l => l.Code).Distinct()
                .ToDictionary(c => c, c => results.Sum(r => r.Current.GetValueOrDefault(c)));
            var consolidated = elim is null ? null : Consolidation.Apply(tpl, totals, elim.Deltas);
            return Results.Ok(new
            {
                code = first.Code, title = first.Title, current_label = first.CurrentLabel, previous_label = first.PreviousLabel,
                eliminated = consolidated is not null,
                eliminations = elim?.Rows.Select(e => new { kind = e.Kind, company = e.From, counterpart = e.To, line = e.Line, amount = e.Amount }),
                elimination_notes = elim?.Notes ?? [],
                companies = cos.Select(c => new { id = c.Id, code = c.Code, name = c.Name, tax_code = c.TaxCode }),
                lines = tpl.Select(l => new
                {
                    code = l.Code, name = l.Name, level = l.Level, bold = l.Bold, note = l.Note,
                    values = l.Code.Length > 0 ? results.Select(r => r.Current.GetValueOrDefault(l.Code)).ToArray() : null,
                    total = l.Code.Length > 0 ? results.Sum(r => r.Current.GetValueOrDefault(l.Code)) : (decimal?)null,
                    previous = l.Code.Length > 0 ? results.Sum(r => r.Previous.GetValueOrDefault(l.Code)) : (decimal?)null,
                    elimination = consolidated is not null && l.Code.Length > 0 ? consolidated[l.Code] - totals[l.Code] : (decimal?)null,
                    consolidated = consolidated is not null && l.Code.Length > 0 ? consolidated[l.Code] : (decimal?)null,
                }),
                warnings, intercompany,
                note = consolidated is not null
                    ? "Cột Hợp nhất = tổng cộng − loại trừ giao dịch nội bộ (công nợ đối ứng, doanh thu – chi phí mua bán nội bộ, lãi nội bộ chưa thực hiện trong "
                      + "hàng tồn kho / tài sản cố định và khấu hao trên phần lãi đó, thuế TNDN hoãn lại, đầu tư – vốn góp, dòng tiền nội bộ). Bản giản lược: lãi nội bộ các kỳ "
                      + "trước vẫn trình bày ở LNST kỳ này; chưa tính lợi ích cổ đông không kiểm soát, lợi thế thương mại. Kế toán rà soát trước khi lập báo cáo hợp nhất chính thức."
                    : "Số tổng hợp là cộng giản đơn các đơn vị, chưa loại trừ giao dịch nội bộ (xem bảng giao dịch nội bộ) — không thay báo cáo tài chính hợp nhất.",
            });
        }).RequirePerm(Perm.ReportView);
    }
}
