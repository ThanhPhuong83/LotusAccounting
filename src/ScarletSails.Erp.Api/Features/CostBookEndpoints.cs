using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Sổ giá thành: thẻ tính giá thành sản phẩm, dịch vụ (S37-DN) theo khoản mục từ lần tính giá thành của tháng (110), và sổ chi phí sản xuất,
/// kinh doanh (S36-DN) của một TK chi phí — phát sinh Nợ chia cột theo TK chi tiết (154: theo khoản mục đối ứng 621 / 622 / 623 / 627), ghi Có, số dư.
/// </summary>
public static class CostBookEndpoints
{
    private sealed record ElemRow(int? JobId, string Element, decimal WipOpen, decimal Cost, decimal TransferIn, decimal WipClose, decimal ProductCost);
    private sealed record LedgerRow(DateTime PostingDate, string VoucherNo, DateTime VoucherDate, long VoucherId, string VoucherType, string? Description,
        string Account, string? ContraAccount, decimal Debit, decimal Credit);

    public static void Map(RouteGroupBuilder api)
    {
        var r = api.MapGroup("/reports").RequireAuthorization().CompanyScope();

        // Thẻ tính giá thành (S37-DN) của một tháng đã tính giá thành.
        r.MapGet("/cost-card", async (HttpContext ctx, Db db, int year, int month) =>
        {
            if (month is < 1 or > 12) throw new ErpException("Tháng không hợp lệ.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var run = await conn.QuerySingleOrDefaultAsync<(int Id, string? Detail)>(
                "select id, detail::text from period_jobs where company_id = @companyId and job = 'costing' and year = @year and month = @month",
                new { companyId, year, month });
            if (run.Id == 0) return Results.Ok(new { year, month, run = false, has_elements = false, pools = Array.Empty<object>() });
            var elems = (await conn.QueryAsync<ElemRow>("""
                select job_id as "JobId", element as "Element", wip_open as "WipOpen", cost as "Cost", transfer_in as "TransferIn", wip_close as "WipClose",
                       product_cost as "ProductCost"
                from costing_elements where period_job_id = @id
                """, new { id = run.Id })).ToList();
            var items = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit)>(
                "select id, code, name, unit from items where company_id = @companyId", new { companyId })).ToDictionary(x => x.Id);
            using var doc = JsonDocument.Parse(run.Detail ?? "{}");
            var root = doc.RootElement;
            var mode = root.TryGetProperty("mode", out var md) ? md.GetString() : null;
            var pools = new List<object>();
            if (root.TryGetProperty("pools", out var ps) && ps.ValueKind == JsonValueKind.Array)
                foreach (var p in ps.EnumerateArray())
                {
                    int? jobId = p.TryGetProperty("job_id", out var j) && j.ValueKind == JsonValueKind.Number ? j.GetInt32() : null;
                    string? Str(string n) => p.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                    decimal Num(string n) => p.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : 0;
                    var mine = CostElements.Keys.Select(k => elems.FirstOrDefault(e => e.JobId == jobId && e.Element == k)).ToArray();
                    var has = mine.All(e => e is not null);
                    var products = new List<(int ItemId, decimal Qty, decimal Amount)>();
                    if (p.TryGetProperty("products", out var pr) && pr.ValueKind == JsonValueKind.Array)
                        foreach (var x in pr.EnumerateArray())
                            products.Add((x.GetProperty("item_id").GetInt32(), x.GetProperty("quantity").GetDecimal(), x.GetProperty("amount").GetDecimal()));
                    var byProduct = has
                        ? CostCard.SplitProducts(mine.Select(e => e!.ProductCost).ToArray(), products.Select(x => x.Amount).ToArray())
                        : products.Select(_ => (decimal[]?)null).ToList();
                    pools.Add(new
                    {
                        job_id = jobId, job_code = Str("job_code"), job_name = Str("job_name"), transfer_out = Num("transfer_out"), has_elements = has,
                        wip_open = Num("wip_before"), cost = Num("direct_cost") + Num("shared_cost") + Num("transfer_in"), transfer_in = Num("transfer_in"),
                        wip_close = Num("wip_closing"), total = Num("total"),
                        elements = has ? mine.Select((e, i) => new
                        {
                            element = e!.Element, name = CostElements.Names[i], wip_open = e.WipOpen, cost = e.Cost, transfer_in = e.TransferIn,
                            wip_close = e.WipClose, product_cost = e.ProductCost,
                        }).ToArray() : null,
                        products = products.Select((x, k) =>
                        {
                            var it = items.GetValueOrDefault(x.ItemId);
                            var el = byProduct[k];
                            return new
                            {
                                item_id = x.ItemId, item_code = it.Code, item_name = it.Name, unit = it.Unit, quantity = x.Qty, amount = x.Amount,
                                unit_cost = x.Qty > 0 ? decimal.Round(x.Amount / x.Qty, 2) : 0,
                                elements = el, unit_elements = el?.Select(v => x.Qty > 0 ? decimal.Round(v / x.Qty, 2) : 0).ToArray(),
                            };
                        }),
                    });
                }
            return Results.Ok(new { year, month, run = true, mode, has_elements = elems.Count > 0, pools });
        }).RequirePerm(Perm.ReportView);

        // Sổ chi phí sản xuất, kinh doanh (S36-DN) của một TK chi phí (154, 621, 622, 623, 627, 631, 635, 641, 642…), lọc vụ việc.
        r.MapGet("/production-cost-ledger", async (HttpContext ctx, Db db, string account, DateTime from, DateTime to, int? jobId) =>
        {
            var companyId = ctx.CompanyId();
            var acc = (account ?? "").Trim();
            if (acc.Length == 0) throw new ErpException("Chọn tài khoản chi phí.");
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            await using var conn = await db.OpenAsync();
            var accounts = (await conn.QueryAsync<(string Code, string Name, string? Parent)>(
                "select code, name, parent_code from accounts where company_id = @companyId and code like @p", new { companyId, p = acc + "%" })).ToList();
            var self = accounts.FirstOrDefault(a => a.Code == acc);
            if (self.Code is null) throw new ErpException($"Tài khoản {acc} không có trong hệ thống tài khoản.");
            var byContra = acc.StartsWith("154", StringComparison.Ordinal);
            var details = accounts.Where(a => !accounts.Any(c => c.Parent == a.Code)).OrderBy(a => a.Code, StringComparer.Ordinal).ToList();
            var columns = byContra
                ? CostElements.Keys.Select((k, i) => (Key: k, Title: $"{k} - {CostElements.Names[i]}")).Append((Key: "other", Title: "TK khác")).ToList()
                : details.Select(d => (Key: d.Code, Title: $"{d.Code} - {d.Name}")).ToList();
            string Col(LedgerRow l) => byContra
                ? CostElements.IndexOf(l.ContraAccount ?? "") is var k and >= 0 ? CostElements.Keys[k] : "other"
                : l.Account;

            var opening = await conn.QueryAsync<(string Account, decimal Net)>("""
                select account, sum(d) from (
                    select account, debit - credit as d from opening_balances where company_id = @companyId and account like @p and @jobId::int is null
                    union all
                    select account, debit - credit from ledger_entries
                    where company_id = @companyId and account like @p and posting_date < @from::date and (@jobId::int is null or job_id = @jobId)
                ) x group by account
                """, new { companyId, p = acc + "%", from = from.Date, jobId });
            var rows = (await conn.QueryAsync<LedgerRow>("""
                select posting_date::timestamp as "PostingDate", voucher_no as "VoucherNo", voucher_date::timestamp as "VoucherDate", voucher_id as "VoucherId",
                       voucher_type as "VoucherType", description as "Description", account as "Account", contra_account as "ContraAccount",
                       debit as "Debit", credit as "Credit"
                from ledger_entries
                where company_id = @companyId and account like @p and posting_date between @from::date and @to::date and (@jobId::int is null or job_id = @jobId)
                  and (debit <> 0 or credit <> 0)
                order by posting_date, voucher_date, voucher_no, id
                """, new { companyId, p = acc + "%", from = from.Date, to = to.Date, jobId })).ToList();

            Dictionary<string, decimal> By(IEnumerable<(string Col, decimal Amount)> xs) =>
                xs.GroupBy(x => x.Col).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
            object Line(LedgerRow l, decimal amount) => new
            {
                posting_date = l.PostingDate, voucher_no = l.VoucherNo, voucher_date = l.VoucherDate, voucher_id = l.VoucherId, voucher_type = l.VoucherType,
                description = l.Description, contra_account = l.ContraAccount, account = l.Account, amount, by = new Dictionary<string, decimal> { [Col(l)] = amount },
            };
            var openTotal = opening.Sum(o => o.Net);
            var debits = rows.Where(l => l.Debit != 0).ToList();
            var credits = rows.Where(l => l.Credit != 0).ToList();
            var debitTotal = debits.Sum(l => l.Debit);
            var creditTotal = credits.Sum(l => l.Credit);
            // Số dư chia theo TK chi tiết (154: không chia — dở dang theo khoản mục xem ở thẻ tính giá thành).
            var openBy = byContra ? null : By(opening.Select(o => (o.Account, o.Net)));
            var debitBy = By(debits.Select(l => (Col(l), l.Debit)));
            var creditBy = By(credits.Select(l => (l.Account, l.Credit)));
            var closeBy = byContra ? null : columns.ToDictionary(c => c.Key,
                c => openBy!.GetValueOrDefault(c.Key) + debitBy.GetValueOrDefault(c.Key) - creditBy.GetValueOrDefault(c.Key));
            return Results.Ok(new
            {
                account = acc, account_name = self.Name, by_contra = byContra,
                columns = columns.Select(c => new { key = c.Key, title = c.Title }),
                opening = new { total = openTotal, by = openBy },
                debits = debits.Select(l => Line(l, l.Debit)),
                credits = credits.Select(l => new
                {
                    posting_date = l.PostingDate, voucher_no = l.VoucherNo, voucher_date = l.VoucherDate, voucher_id = l.VoucherId, voucher_type = l.VoucherType,
                    description = l.Description, contra_account = l.ContraAccount, account = l.Account, amount = l.Credit,
                    by = byContra ? null : new Dictionary<string, decimal> { [l.Account] = l.Credit },
                }),
                total_debit = new { total = debitTotal, by = debitBy },
                total_credit = new { total = creditTotal, by = byContra ? null : creditBy },
                closing = new { total = openTotal + debitTotal - creditTotal, by = closeBy },
            });
        }).RequirePerm(Perm.ReportView);
    }
}

/// <summary>Thẻ tính giá thành: chia giá thành từng khoản mục của nhóm cho các sản phẩm theo tỷ lệ giá thành sản phẩm.</summary>
public static class CostCard
{
    /// <summary>
    /// Mỗi sản phẩm (trừ sản phẩm cuối) nhận từng khoản mục theo tỷ lệ giá thành của nó, làm tròn đồng, phần lệch dồn vào khoản mục lớn nhất để cộng đúng
    /// giá thành sản phẩm; sản phẩm cuối nhận phần còn lại của từng khoản mục.
    /// </summary>
    public static List<decimal[]?> SplitProducts(decimal[] elementTotals, decimal[] productAmounts)
    {
        var result = new List<decimal[]?>();
        var total = productAmounts.Sum();
        var used = new decimal[elementTotals.Length];
        for (var p = 0; p < productAmounts.Length; p++)
        {
            decimal[] el;
            if (p == productAmounts.Length - 1) el = elementTotals.Select((t, i) => t - used[i]).ToArray();
            else
            {
                el = elementTotals.Select(t => total == 0 ? 0 : decimal.Round(t * productAmounts[p] / total, 0, MidpointRounding.AwayFromZero)).ToArray();
                var big = Array.IndexOf(el, el.Max());
                if (big >= 0) el[big] += productAmounts[p] - el.Sum();
            }
            for (var i = 0; i < el.Length; i++) used[i] += el[i];
            result.Add(el);
        }
        return result;
    }
}
