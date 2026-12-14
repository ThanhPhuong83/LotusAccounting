using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record AssetCountCreateInput(DateTime Date, string? Kind, string? Department, string? Description, string? Members);
public sealed record AssetCountLineInput(int AssetId, string? Status, string? Location, string? Note, decimal? ActualQuantity = null);
public sealed record AssetCountUpdateInput(string? Description, string? Members, List<AssetCountLineInput> Lines);

/// <summary>
/// Tài sản: báo cáo tăng giảm (nguyên giá / hao mòn đầu kỳ, tăng, giảm, khấu hao, đánh giá lại, cuối kỳ), khấu hao / phân bổ theo bộ phận,
/// TK chi phí, vụ việc (theo điều chuyển từng tháng), kiểm kê tài sản.
/// </summary>
public static class AssetExtraEndpoints
{
    private sealed record Asset(int Id, string Kind, string Code, string Name, string? Category, string? Department, string AssetAccount,
        decimal OriginalCost, DateTime StartDate, int Months, decimal AccumulatedOpening, DateTime? DisposalDate);
    /// <param name="StartDate">CCDC tách: ngày tách (có mặt ở bộ phận từ ngày đó).</param>
    /// <param name="SplitMove">CCDC tách sau ngày bắt đầu của CCDC gốc: vào bộ phận bằng điều chuyển từ CCDC gốc, không phải đưa vào sử dụng.</param>
    private sealed record UsageAsset(int Id, string Kind, string Code, string Name, string? Department, decimal OriginalCost, DateTime StartDate,
        decimal AccumulatedOpening, DateTime? DisposalDate, string? IncNo, DateTime? IncDate, string? DisNo, DateTime? DisDate, string? DisReason,
        decimal Quantity, int? SplitFromId, bool SplitMove);
    private sealed record SplitChild(int Id, int ParentId, decimal Quantity, DateTime SplitDate, decimal FirstCost, bool RevMode);
    /// <param name="SplitAssetId">Dòng do tách CCDC theo số lượng (CCDC tách).</param>
    internal sealed record Reval(int AssetId, DateTime Month, decimal OldCost, decimal NewCost, decimal BookAccumulated, decimal NewAccumulated,
        int? SplitAssetId);
    internal sealed record Dep(int AssetId, DateTime Period, decimal Amount);
    private sealed record RegRow(int Id, string Code, string Name, string Category, string? Department, string AssetAccount, decimal OriginalCost,
        DateTime StartDate, int Months, decimal AccumulatedOpening, DateTime? DisposalDate, string? IncNo, DateTime? IncDate, string? DisNo, string? DisReason,
        string? Note);

    /// <summary>
    /// Giá trị tại cuối ngày d (bỏ qua ghi giảm nếu ignoreDisposal): nguyên giá theo lần đánh giá lại gần nhất (trước lần đầu: nguyên giá cũ của lần đầu,
    /// vì đánh giá lại ghi đè fixed_assets.original_cost), hao mòn = luỹ kế ban đầu + khấu hao các kỳ đến tháng chứa d + điều chỉnh hao mòn khi đánh giá lại.
    /// </summary>
    internal static (decimal Cost, decimal Acc) ValueAt(int id, DateTime start, decimal originalCost, decimal accOpening, DateTime? disposal,
        ILookup<int, Reval> revals, ILookup<int, Dep> deps, DateTime d, bool ignoreDisposal = false)
    {
        if (start > d || (!ignoreDisposal && disposal is DateTime dd && dd <= d)) return (0, 0);
        var rv = revals[id].LastOrDefault(x => x.Month <= d);
        var cost = rv?.NewCost ?? revals[id].FirstOrDefault()?.OldCost ?? originalCost;
        var acc = accOpening + deps[id].Where(x => x.Period <= d).Sum(x => x.Amount)
            + revals[id].Where(x => x.Month <= d).Sum(x => x.NewAccumulated - x.BookAccumulated);
        return (cost, acc);
    }

    /// <summary>
    /// Đối chiếu sổ TSCĐ với sổ cái tại cuối ngày d (kiểm tra trước khi xuất TSCĐ phân tích): nguyên giá còn theo dõi theo TK nguyên giá (211 / 212 / 213 / 217)
    /// so với dư Nợ, hao mòn luỹ kế theo TK hao mòn (214x) so với dư Có — gồm số dư đầu kỳ khai khi bắt đầu dùng phần mềm. Chỉ TSCĐ (CCDC theo dõi ở 242 / 153).
    /// </summary>
    internal static async Task<List<CloseCheckGap>> GlGapsAsync(System.Data.IDbConnection conn, int companyId, DateTime d)
    {
        var assets = (await conn.QueryAsync<(int Id, string AssetAccount, string? DepAccount, decimal OriginalCost, DateTime StartDate, decimal AccumulatedOpening,
            DateTime? DisposalDate)>("""
            select id, trim(asset_account), nullif(trim(dep_account), ''), original_cost, start_date::timestamp, accumulated_opening, disposal_date::timestamp
            from fixed_assets where company_id = @companyId and kind = 'fixed' and start_date <= @d::date
            """, new { companyId, d })).ToList();
        var ids = assets.Select(a => a.Id).ToArray();
        var revals = (await conn.QueryAsync<Reval>("""
            select asset_id as "AssetId", month::timestamp as "Month", old_cost as "OldCost", new_cost as "NewCost",
                   book_accumulated as "BookAccumulated", new_accumulated as "NewAccumulated", split_asset_id as "SplitAssetId"
            from asset_revaluations where asset_id = any(@ids) order by month, id
            """, new { ids })).ToLookup(x => x.AssetId);
        var deps = (await conn.QueryAsync<Dep>("""
            select asset_id as "AssetId", make_date(year, month, 1)::timestamp as "Period", amount as "Amount" from depreciation_lines where asset_id = any(@ids)
            """, new { ids })).ToLookup(x => x.AssetId);
        var detail = new Dictionary<string, decimal>();
        foreach (var a in assets)
        {
            var v = ValueAt(a.Id, a.StartDate, a.OriginalCost, a.AccumulatedOpening, a.DisposalDate, revals, deps, d);
            detail[a.AssetAccount] = detail.GetValueOrDefault(a.AssetAccount) + v.Cost;
            if (a.DepAccount is { } da) detail[da] = detail.GetValueOrDefault(da) + v.Acc;
        }
        var ledger = (await conn.QueryAsync<(string Account, decimal Balance)>("""
            select account, sum(case when account like '214%' then credit - debit else debit - credit end) from (
                select account, debit, credit from opening_balances where company_id = @companyId and account ~ '^(211|212|213|214|217)'
                union all
                select account, debit, credit from ledger_entries where company_id = @companyId and account ~ '^(211|212|213|214|217)' and posting_date <= @d::date
            ) y group by account
            """, new { companyId, d })).ToDictionary(x => x.Account, x => x.Balance);
        return detail.Keys.Union(ledger.Keys).Order(StringComparer.Ordinal)
            .Select(k => new CloseCheckGap(k, detail.GetValueOrDefault(k), ledger.GetValueOrDefault(k)))
            .Where(g => g.Detail != 0 || g.Ledger != 0).ToList();
    }

    private static readonly string[] CountStatuses = ["ok", "damaged", "unused", "missing"];

    public static void Map(RouteGroupBuilder api)
    {
        var r = api.MapGroup("/reports").RequireAuthorization().CompanyScope();

        r.MapGet("/asset-movement", async (HttpContext ctx, Db db, string? kind, DateTime? from, DateTime? to) =>
        {
            var companyId = ctx.CompanyId();
            var k = kind is "tool" ? "tool" : "fixed";
            var toDate = (to ?? DateTime.Today).Date;
            var fromDate = (from ?? new DateTime(toDate.Year, 1, 1)).Date;
            if (fromDate > toDate) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            await using var conn = await db.OpenAsync();
            var assets = (await conn.QueryAsync<Asset>("""
                select id as "Id", kind as "Kind", code as "Code", name as "Name", category as "Category", department as "Department",
                       asset_account as "AssetAccount", original_cost as "OriginalCost", start_date::timestamp as "StartDate", months as "Months",
                       accumulated_opening as "AccumulatedOpening", disposal_date::timestamp as "DisposalDate"
                from fixed_assets where company_id = @companyId and kind = @k and start_date <= @toDate::date
                  and (disposal_date is null or disposal_date >= @fromDate::date)
                order by code
                """, new { companyId, k, fromDate, toDate })).ToList();
            var ids = assets.Select(a => a.Id).ToArray();
            var revals = (await conn.QueryAsync<Reval>("""
                select asset_id as "AssetId", month::timestamp as "Month", old_cost as "OldCost", new_cost as "NewCost",
                       book_accumulated as "BookAccumulated", new_accumulated as "NewAccumulated", split_asset_id as "SplitAssetId"
                from asset_revaluations where asset_id = any(@ids) order by month, id
                """, new { ids })).ToLookup(x => x.AssetId);
            var deps = (await conn.QueryAsync<Dep>("""
                select asset_id as "AssetId", make_date(year, month, 1)::timestamp as "Period", amount as "Amount"
                from depreciation_lines where asset_id = any(@ids)
                """, new { ids })).ToLookup(x => x.AssetId);

            (decimal Cost, decimal Acc) At(Asset a, DateTime d, bool ignoreDisposal = false)
                => ValueAt(a.Id, a.StartDate, a.OriginalCost, a.AccumulatedOpening, a.DisposalDate, revals, deps, d, ignoreDisposal);
            var before = fromDate.AddDays(-1);
            var rows = assets.Select(a =>
            {
                var open = At(a, before);
                var close = At(a, toDate);
                // CCDC tách sau tháng bắt đầu không phải tăng mới: chênh lệch nằm ở cột tách / đánh giá lại (bù trừ với CCDC gốc).
                var isNew = a.StartDate >= fromDate && !revals[a.Id].Any(x => x.SplitAssetId == a.Id);
                var disposed = a.DisposalDate is DateTime d && d >= fromDate && d <= toDate;
                var disp = disposed ? At(a, toDate, true) : (0m, 0m);
                var incCost = isNew ? revals[a.Id].FirstOrDefault()?.OldCost ?? a.OriginalCost : 0;
                var incAcc = isNew ? a.AccumulatedOpening : 0;
                var dep = deps[a.Id].Where(x => x.Period >= new DateTime(fromDate.Year, fromDate.Month, 1) && x.Period <= toDate).Sum(x => x.Amount);
                var revalCost = close.Cost + disp.Item1 - open.Cost - incCost;
                var revalAcc = close.Acc + disp.Item2 - open.Acc - incAcc - dep;
                return new
                {
                    id = a.Id, code = a.Code, name = a.Name, category = a.Category ?? "(Chưa phân nhóm)", department = a.Department,
                    asset_account = a.AssetAccount, start_date = a.StartDate, disposal_date = a.DisposalDate,
                    open_cost = open.Cost, increase_cost = incCost, reval_cost = revalCost, decrease_cost = disp.Item1, close_cost = close.Cost,
                    open_acc = open.Acc, increase_acc = incAcc, depreciation = dep, reval_acc = revalAcc, decrease_acc = disp.Item2, close_acc = close.Acc,
                    close_residual = close.Cost - close.Acc,
                    fully_depreciated = close.Cost > 0 && close.Cost - close.Acc <= 0,
                };
            }).ToList();
            return Results.Ok(rows);
        }).RequirePerm(Perm.ReportView);

        // Sổ tài sản cố định (mẫu S21-DN) của một năm: tài sản dùng trong năm theo nhóm — ghi tăng (chứng từ, ngày, tháng năm đưa vào sử dụng, nguyên giá),
        // khấu hao (tỷ lệ %/năm, mức khấu hao trong năm, đã tính đến khi ghi giảm), ghi giảm (chứng từ, ngày, lý do = diễn giải chứng từ ghi giảm).
        r.MapGet("/asset-register", async (HttpContext ctx, Db db, int? year) =>
        {
            var y = year ?? DateTime.Today.Year;
            if (y is < 1990 or > 2100) throw new ErpException("Năm không hợp lệ.");
            var from = new DateTime(y, 1, 1);
            var to = new DateTime(y, 12, 31);
            await using var conn = await db.OpenAsync();
            var assets = (await conn.QueryAsync<RegRow>("""
                select f.id as "Id", f.code as "Code", f.name as "Name", coalesce(nullif(trim(f.category), ''), '(Chưa phân nhóm)') as "Category",
                       f.department as "Department", f.asset_account as "AssetAccount", f.original_cost as "OriginalCost", f.start_date::timestamp as "StartDate",
                       f.months as "Months", f.accumulated_opening as "AccumulatedOpening", f.disposal_date::timestamp as "DisposalDate",
                       iv.voucher_no as "IncNo", iv.voucher_date::timestamp as "IncDate", dv.voucher_no as "DisNo", dv.description as "DisReason", f.note as "Note"
                from fixed_assets f left join vouchers iv on iv.id = f.increase_voucher_id left join vouchers dv on dv.id = f.disposal_voucher_id
                where f.company_id = @companyId and f.kind = 'fixed' and f.start_date <= @to::date and (f.disposal_date is null or f.disposal_date >= @from::date)
                order by 4, f.start_date, f.code
                """, new { companyId = ctx.CompanyId(), from, to })).ToList();
            var ids = assets.Select(a => a.Id).ToArray();
            var revals = (await conn.QueryAsync<Reval>("""
                select asset_id as "AssetId", month::timestamp as "Month", old_cost as "OldCost", new_cost as "NewCost",
                       book_accumulated as "BookAccumulated", new_accumulated as "NewAccumulated", split_asset_id as "SplitAssetId"
                from asset_revaluations where asset_id = any(@ids) order by month, id
                """, new { ids })).ToLookup(x => x.AssetId);
            var deps = (await conn.QueryAsync<Dep>("""
                select asset_id as "AssetId", make_date(year, month, 1)::timestamp as "Period", amount as "Amount"
                from depreciation_lines where asset_id = any(@ids)
                """, new { ids })).ToLookup(x => x.AssetId);
            return Results.Ok(assets.Select(a =>
            {
                var disposedInYear = a.DisposalDate is DateTime dd && dd <= to;
                var end = disposedInYear ? a.DisposalDate!.Value : to;
                var v = ValueAt(a.Id, a.StartDate, a.OriginalCost, a.AccumulatedOpening, a.DisposalDate, revals, deps, end, ignoreDisposal: true);
                return new
                {
                    id = a.Id, category = a.Category, code = a.Code, name = a.Name, department = a.Department, asset_account = a.AssetAccount,
                    increase_no = a.IncNo, increase_date = a.IncDate ?? a.StartDate, start_date = a.StartDate, original_cost = v.Cost,
                    rate = a.Months > 0 ? decimal.Round(1200m / a.Months, 2) : 0,
                    depreciation = deps[a.Id].Where(x => x.Period.Year == y).Sum(x => x.Amount),
                    accumulated = v.Acc, residual = v.Cost - v.Acc,
                    accumulated_at_disposal = disposedInYear ? v.Acc : (decimal?)null,
                    disposal_no = disposedInYear ? a.DisNo : null, disposal_date = disposedInYear ? a.DisposalDate : null,
                    disposal_reason = disposedInYear ? a.DisReason : null,
                };
            }));
        }).RequirePerm(Perm.ReportView);

        // Sổ theo dõi TSCĐ và công cụ dụng cụ tại nơi sử dụng (S22-DN) của một năm: theo bộ phận — đầu năm, ghi tăng (đưa vào sử dụng, nhận điều chuyển),
        // ghi giảm (điều chuyển đi, ghi giảm / thanh lý), cuối năm; số tiền = nguyên giá (giá trị công cụ) tại ngày phát sinh, số lượng theo tài sản
        // (CCDC tách theo số lượng: trước ngày tách phần tách vẫn tính ở CCDC gốc, tách sang bộ phận khác là điều chuyển).
        r.MapGet("/asset-usage", async (HttpContext ctx, Db db, int? year, string? kind) =>
        {
            var y = year ?? DateTime.Today.Year;
            if (y is < 1990 or > 2100) throw new ErpException("Năm không hợp lệ.");
            var k = kind is "fixed" or "tool" ? kind : null;
            var from = new DateTime(y, 1, 1);
            var to = new DateTime(y, 12, 31);
            await using var conn = await db.OpenAsync();
            var assets = (await conn.QueryAsync<UsageAsset>("""
                select f.id as "Id", f.kind as "Kind", f.code as "Code", f.name as "Name", f.department as "Department", f.original_cost as "OriginalCost",
                       greatest(f.start_date, coalesce(f.split_date, f.start_date))::timestamp as "StartDate", f.accumulated_opening as "AccumulatedOpening",
                       f.disposal_date::timestamp as "DisposalDate",
                       iv.voucher_no as "IncNo", iv.voucher_date::timestamp as "IncDate", dv.voucher_no as "DisNo", dv.voucher_date::timestamp as "DisDate",
                       dv.description as "DisReason", f.quantity as "Quantity", f.split_from_id as "SplitFromId",
                       coalesce(f.split_date > p.start_date, false) as "SplitMove"
                from fixed_assets f left join vouchers iv on iv.id = f.increase_voucher_id left join vouchers dv on dv.id = f.disposal_voucher_id
                left join fixed_assets p on p.id = f.split_from_id
                where f.company_id = @companyId and (@k::text is null or f.kind = @k) and coalesce(f.split_date, f.start_date) <= @to::date
                  and (f.disposal_date is null or f.disposal_date >= @from::date)
                order by f.code
                """, new { companyId = ctx.CompanyId(), k, from, to })).ToList();
            var ids = assets.Select(a => a.Id).ToArray();
            var transfers = (await conn.QueryAsync<(int AssetId, DateTime Date, string? From, string? To, string? Reason)>("""
                select asset_id, transfer_date::timestamp, old_department, new_department, reason from asset_transfers where asset_id = any(@ids)
                order by transfer_date, id
                """, new { ids })).ToLookup(x => x.AssetId, x => new UsageTransfer(x.Date, x.From, x.To, x.Reason));
            var revals = (await conn.QueryAsync<Reval>("""
                select asset_id as "AssetId",
                       (case when split_asset_id is not null then voucher_date else month end)::timestamp as "Month", old_cost as "OldCost",
                       new_cost as "NewCost", book_accumulated as "BookAccumulated", new_accumulated as "NewAccumulated", split_asset_id as "SplitAssetId"
                from asset_revaluations where asset_id = any(@ids) order by 2, id
                """, new { ids })).ToLookup(x => x.AssetId);
            var noDeps = Array.Empty<Dep>().ToLookup(x => x.AssetId);
            // CCDC tách theo số lượng: trước ngày tách, số lượng (và giá trị — tách trong tháng bắt đầu) của phần tách vẫn thuộc CCDC gốc.
            var children = (await conn.QueryAsync<SplitChild>("""
                select c.id as "Id", c.split_from_id as "ParentId", c.quantity as "Quantity", c.split_date::timestamp as "SplitDate",
                       coalesce((select r.old_cost from asset_revaluations r where r.asset_id = c.id order by r.month, r.id limit 1), c.original_cost) as "FirstCost",
                       exists(select 1 from asset_revaluations r where r.split_asset_id = c.id and r.asset_id = c.split_from_id) as "RevMode"
                from fixed_assets c where c.split_from_id = any(@ids)
                """, new { ids })).ToLookup(x => x.ParentId);
            decimal QtyAt(UsageAsset a, DateTime d) => a.Quantity + children[a.Id].Where(c => c.SplitDate.Date > d.Date).Sum(c => c.Quantity);
            decimal CostAt(UsageAsset a, DateTime d) => ValueAt(a.Id, a.StartDate, a.OriginalCost, a.AccumulatedOpening, a.DisposalDate, revals, noDeps,
                d < a.StartDate ? a.StartDate : d, ignoreDisposal: true).Cost
                + children[a.Id].Where(c => !c.RevMode && c.SplitDate.Date > d.Date).Sum(c => c.FirstCost);
            var byId = assets.ToDictionary(a => a.Id);
            const string None = "(Chưa ghi bộ phận)";
            var rows = new List<object>();
            var sums = new Dictionary<string, decimal[]>();   // [đầu năm SL, tiền, tăng SL, tiền, giảm SL, tiền, cuối năm SL, tiền]
            decimal[] Sum(string? dept) => sums.TryGetValue(dept ?? None, out var v) ? v : sums[dept ?? None] = new decimal[8];
            foreach (var a in assets)
            {
                var tr = transfers[a.Id].ToList();
                var inUseAtStart = a.StartDate < from && (a.DisposalDate is null || a.DisposalDate >= from);
                if (inUseAtStart)
                {
                    var s0 = Sum(AssetUsage.DepartmentAt(a.Department, tr, from.AddDays(-1)));
                    s0[0] += QtyAt(a, from.AddDays(-1)); s0[1] += CostAt(a, from.AddDays(-1));
                }
                if (a.DisposalDate is null || a.DisposalDate > to)
                {
                    var s1 = Sum(AssetUsage.DepartmentAt(a.Department, tr, to));
                    s1[6] += QtyAt(a, to); s1[7] += CostAt(a, to);
                }
                var events = AssetUsage.Events(a.StartDate, a.DisposalDate, a.Department, tr, from, to);
                if (a.SplitMove)
                {
                    // Tách từ CCDC gốc: không phải đưa vào sử dụng — khác bộ phận thì là điều chuyển từ bộ phận của CCDC gốc.
                    events.RemoveAll(e => e.Kind == "start");
                    if (a.StartDate >= from && a.StartDate <= to && byId.TryGetValue(a.SplitFromId!.Value, out var parent))
                    {
                        var pd = AssetUsage.DepartmentAt(parent.Department, transfers[parent.Id].ToList(), a.StartDate);
                        var cd = AssetUsage.DepartmentAt(a.Department, tr, a.StartDate);
                        if (pd != cd)
                        {
                            var why = $"tách {parent.Code} → {a.Code}";
                            events.Add(new UsageEvent(pd, false, a.StartDate, "transfer_out", cd, why));
                            events.Add(new UsageEvent(cd, true, a.StartDate, "transfer_in", pd, why));
                        }
                    }
                }
                foreach (var e in events.OrderBy(e => e.Date))
                {
                    var cost = CostAt(a, e.Date);
                    var qty = QtyAt(a, e.Date);
                    var sm = Sum(e.Department);
                    if (e.Increase) { sm[2] += qty; sm[3] += cost; } else { sm[4] += qty; sm[5] += cost; }
                    var (no, date, reason) = e.Kind switch
                    {
                        "start" => (a.IncNo, a.IncDate ?? a.StartDate, "Đưa vào sử dụng"),
                        "disposal" => (a.DisNo, a.DisDate ?? a.DisposalDate!.Value, a.DisReason ?? "Ghi giảm"),
                        "transfer_in" => ((string?)null, e.Date, $"Nhận điều chuyển từ {e.Other ?? None}" + (string.IsNullOrWhiteSpace(e.Reason) ? "" : $" — {e.Reason}")),
                        _ => ((string?)null, e.Date, $"Điều chuyển sang {e.Other ?? None}" + (string.IsNullOrWhiteSpace(e.Reason) ? "" : $" — {e.Reason}")),
                    };
                    rows.Add(new
                    {
                        department = e.Department ?? None, asset_id = a.Id, kind = a.Kind, code = a.Code, name = a.Name, increase = e.Increase, event_kind = e.Kind,
                        doc_no = no, doc_date = date, reason, quantity = qty, unit_price = qty == 0 ? cost : decimal.Round(cost / qty, 0, MidpointRounding.AwayFromZero),
                        amount = cost,
                    });
                }
            }
            return Results.Ok(new
            {
                year = y,
                departments = sums.OrderBy(x => x.Key == None ? 1 : 0).ThenBy(x => x.Key, StringComparer.CurrentCulture).Select(x => new
                {
                    department = x.Key, open_count = x.Value[0], open_cost = x.Value[1], increase_count = x.Value[2], increase_cost = x.Value[3],
                    decrease_count = x.Value[4], decrease_cost = x.Value[5], close_count = x.Value[6], close_cost = x.Value[7],
                }),
                rows,
            });
        }).RequirePerm(Perm.ReportView);

        // Thẻ tài sản cố định (S23-DN) — PDF.
        api.MapGroup("/assets").RequireAuthorization().CompanyScope().MapGet("/{id:int}/card-pdf", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var a = await conn.QuerySingleOrDefaultAsync<RegRow>("""
                select f.id as "Id", f.code as "Code", f.name as "Name", coalesce(nullif(trim(f.category), ''), '') as "Category",
                       f.department as "Department", f.asset_account as "AssetAccount", f.original_cost as "OriginalCost", f.start_date::timestamp as "StartDate",
                       f.months as "Months", f.accumulated_opening as "AccumulatedOpening", f.disposal_date::timestamp as "DisposalDate",
                       iv.voucher_no as "IncNo", iv.voucher_date::timestamp as "IncDate", dv.voucher_no as "DisNo", dv.description as "DisReason", f.note as "Note"
                from fixed_assets f left join vouchers iv on iv.id = f.increase_voucher_id left join vouchers dv on dv.id = f.disposal_voucher_id
                where f.id = @id and f.company_id = @companyId and f.kind = 'fixed'
                """, new { id, companyId }) ?? throw new ErpException("Không tìm thấy tài sản cố định.", 404);
            var rows = (await conn.QueryAsync<(DateTime Date, string? VoucherNo, string? Reason, decimal OldCost, decimal NewCost, decimal AccAdjust)>("""
                select coalesce(r.voucher_date, r.month)::timestamp, v.voucher_no, r.reason, r.old_cost, r.new_cost, r.new_accumulated - r.book_accumulated
                from asset_revaluations r left join vouchers v on v.id = r.voucher_id where r.asset_id = @id order by r.month
                """, new { id })).ToList();
            var revals = rows.Select(x => new AssetCard.Reval(x.Date, x.VoucherNo, x.Reason, x.NewCost, x.AccAdjust)).ToList();
            // Đánh giá lại ghi đè fixed_assets.original_cost → nguyên giá lúc ghi tăng là nguyên giá cũ của lần đánh giá lại đầu tiên.
            var initialCost = rows.Count > 0 ? rows[0].OldCost : a.OriginalCost;
            var deps = await conn.QueryAsync<(int Year, decimal Amount)>(
                "select year, sum(amount) from depreciation_lines where asset_id = @id group by year order by year", new { id });
            var company = await conn.QuerySingleAsync<PrintCompany>("""
                select name as "Name", address as "Address", tax_code as "TaxCode", director as "Director", chief_accountant as "ChiefAccountant",
                       cashier as "Cashier" from companies where id = @companyId
                """, new { companyId });
            var pdf = VoucherPrint.AssetCardSheet(new AssetCardDoc(company, a.Code, a.Name, a.Category, a.Department, a.AssetAccount, a.StartDate, a.Months,
                AssetCard.Costs(a.Name, initialCost, a.StartDate, a.IncNo, a.IncDate, revals), AssetCard.Years(a.AccumulatedOpening, deps, revals),
                a.DisposalDate, a.DisNo, a.DisReason, a.Note));
            return Results.File(pdf, Pdf.ContentType, $"The_TSCD_{a.Code}.pdf");
        }).RequirePerm(Perm.CatView);

        // Khấu hao / phân bổ theo bộ phận, TK chi phí, vụ việc áp dụng ở từng tháng (điều chuyển: tháng trước ngày điều chuyển dùng nơi cũ).
        r.MapGet("/depreciation-by-department", async (HttpContext ctx, Db db, string? kind, DateTime? from, DateTime? to) =>
        {
            var toDate = (to ?? DateTime.Today).Date;
            var fromDate = (from ?? new DateTime(toDate.Year, 1, 1)).Date;
            if (fromDate > toDate) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                with l as (
                    select dl.asset_id, make_date(dl.year, dl.month, 1) as period, dl.amount
                    from depreciation_lines dl join fixed_assets a on a.id = dl.asset_id
                    where dl.company_id = @companyId and (@kind::text is null or a.kind = @kind)
                      and make_date(dl.year, dl.month, 1) between date_trunc('month', @fromDate::date)::date and @toDate::date
                )
                select l.asset_id, a.code, a.name, a.kind, l.period::timestamp as period, l.amount,
                       coalesce(cur.new_department, nxt.old_department, a.department) as department,
                       coalesce(cur.new_expense_account, nxt.old_expense_account, a.expense_account) as expense_account,
                       j.code as job_code
                from l join fixed_assets a on a.id = l.asset_id
                left join lateral (select * from asset_transfers t where t.asset_id = l.asset_id and t.month <= l.period order by t.month desc limit 1) cur on true
                left join lateral (select * from asset_transfers t where t.asset_id = l.asset_id and t.month > l.period order by t.month limit 1) nxt on true
                left join jobs j on j.id = case when cur.id is not null then cur.new_job_id when nxt.id is not null then nxt.old_job_id else a.job_id end
                order by department nulls last, a.code, l.period
                """, new { companyId = ctx.CompanyId(), kind = kind is "fixed" or "tool" ? kind : null, fromDate, toDate }));
        }).RequirePerm(Perm.ReportView);

        // ---- Kiểm kê tài sản
        var g = api.MapGroup("/asset-counts").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db, DateTime? from, DateTime? to) =>
        {
            var toDate = (to ?? DateTime.Today).Date;
            var fromDate = (from ?? new DateTime(toDate.Year, 1, 1)).Date;
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select c.id, c.count_no, c.count_date, c.kind, c.department, c.description, c.members, c.status,
                       count(l.id) as lines, count(l.status) as checked,
                       count(*) filter (where l.status = 'ok') as ok, count(*) filter (where l.status = 'damaged') as damaged,
                       count(*) filter (where l.status = 'unused') as unused, count(*) filter (where l.status = 'missing') as missing,
                       count(*) filter (where l.actual_quantity < l.book_quantity) as short
                from asset_counts c left join asset_count_lines l on l.count_id = c.id
                where c.company_id = @companyId and c.count_date between @fromDate::date and @toDate::date
                group by c.id order by c.count_date desc, c.count_no desc
                """, new { companyId = ctx.CompanyId(), fromDate, toDate }));
        }).RequirePerm(Perm.CatView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var header = await conn.QuerySingleOrDefaultAsync("select * from asset_counts where id = @id and company_id = @companyId",
                new { id, companyId = ctx.CompanyId() }) ?? throw new ErpException("Không tìm thấy biên bản kiểm kê tài sản.", 404);
            var lines = await conn.QueryAsync("""
                select l.asset_id, a.code, a.name, a.category, a.department, a.original_cost, a.start_date::timestamp as start_date,
                       l.status, l.location, l.note, a.unit, l.book_quantity, l.actual_quantity
                from asset_count_lines l join fixed_assets a on a.id = l.asset_id where l.count_id = @id order by a.code
                """, new { id });
            return Results.Ok(new { header, lines });
        }).RequirePerm(Perm.CatView);

        g.MapPost("", async (HttpContext ctx, Db db, AssetCountCreateInput i) =>
        {
            var companyId = ctx.CompanyId();
            var kind = i.Kind is "tool" ? "tool" : "fixed";
            var d = i.Date.Date;
            var dept = string.IsNullOrWhiteSpace(i.Department) ? null : i.Department.Trim();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var seq = await conn.ExecuteScalarAsync<int>("""
                insert into voucher_sequences(company_id, voucher_type, period, last_no) values (@companyId, 'KT', @p, 1)
                on conflict (company_id, voucher_type, period) do update set last_no = voucher_sequences.last_no + 1 returning last_no
                """, new { companyId, p = d.ToString("yyMM") }, tx);
            var no = VoucherRules.FormatNumber("KT", d, seq);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into asset_counts(company_id, count_no, count_date, kind, department, description, members, created_by)
                values (@companyId, @no, @d::date, @kind, @dept, @desc, @members, @u) returning id
                """, new { companyId, no, d, kind, dept, desc = i.Description?.Trim(), members = i.Members?.Trim(), u = ctx.UserId() }, tx);
            // Tài sản đang theo dõi tại ngày kiểm kê (đã bắt đầu, chưa ghi giảm); lọc bộ phận sử dụng nếu chọn.
            var n = await conn.ExecuteAsync("""
                insert into asset_count_lines(count_id, asset_id, book_quantity)
                select @id, a.id, a.quantity + coalesce((select sum(c.quantity) from fixed_assets c where c.split_from_id = a.id and c.split_date > @d::date), 0)
                from fixed_assets a
                where a.company_id = @companyId and a.kind = @kind and coalesce(a.split_date, a.start_date) <= @d::date
                  and (a.disposal_date is null or a.disposal_date > @d::date)
                  and (@dept::text is null or lower(trim(a.department)) = lower(@dept))
                """, new { id, companyId, kind, d, dept }, tx);
            if (n == 0) throw new ErpException("Không có tài sản nào đang theo dõi để kiểm kê (kiểm tra loại, bộ phận, ngày).");
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "asset-count", id, $"{no} ({n} tài sản)");
            await tx.CommitAsync();
            return Results.Ok(new { id, count_no = no, lines = n });
        }).RequirePerm(Perm.CatEdit);

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, AssetCountUpdateInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var status = await StatusAsync(conn, tx, companyId, id);
            if (status != "draft") throw new ErpException("Biên bản đã chốt, không sửa được.");
            await conn.ExecuteAsync("update asset_counts set description = @desc, members = @members, updated_by = @u, updated_at = now() where id = @id",
                new { id, desc = i.Description?.Trim(), members = i.Members?.Trim(), u = ctx.UserId() }, tx);
            foreach (var l in i.Lines ?? [])
            {
                if (l.Status is not null && !CountStatuses.Contains(l.Status)) throw new ErpException("Tình trạng phải là đang dùng tốt, hỏng, không dùng hoặc mất.");
                if (l.ActualQuantity is < 0) throw new ErpException("Số lượng thực tế không âm.");
                var n = await conn.ExecuteAsync("""
                    update asset_count_lines set status = @Status, location = @loc, note = @note, actual_quantity = @ActualQuantity
                    where count_id = @id and asset_id = @AssetId
                    """, new { id, l.AssetId, l.Status, loc = l.Location?.Trim(), note = l.Note?.Trim(), l.ActualQuantity }, tx);
                if (n == 0) throw new ErpException("Có tài sản không thuộc biên bản kiểm kê.");
            }
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        g.MapPost("/{id:int}/finish", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var status = await StatusAsync(conn, tx, companyId, id);
            if (status != "draft") throw new ErpException("Biên bản đã chốt.");
            var left = await conn.ExecuteScalarAsync<int>("select count(*) from asset_count_lines where count_id = @id and status is null", new { id }, tx);
            if (left > 0) throw new ErpException($"Còn {left} tài sản chưa ghi tình trạng.");
            await conn.ExecuteAsync("update asset_counts set status = 'done', updated_by = @u, updated_at = now() where id = @id", new { id, u = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "finish", "asset-count", id);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var status = await StatusAsync(conn, tx, companyId, id);
            if (status != "draft") throw new ErpException("Biên bản đã chốt, không xoá được.");
            await conn.ExecuteAsync("delete from asset_counts where id = @id", new { id }, tx);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);
    }

    private static async Task<string> StatusAsync(Npgsql.NpgsqlConnection conn, Npgsql.NpgsqlTransaction tx, int companyId, int id)
        => await conn.ExecuteScalarAsync<string?>("select status from asset_counts where id = @id and company_id = @companyId for update",
            new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy biên bản kiểm kê tài sản.", 404);
}
