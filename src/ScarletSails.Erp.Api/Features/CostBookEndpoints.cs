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
    private sealed record ElemRow(int? JobId, string Element, decimal WipOpen, decimal Cost, decimal TransferIn, decimal WipClose, decimal ProductCost, decimal Recovered);
    private sealed record LedgerRow(DateTime PostingDate, string VoucherNo, DateTime VoucherDate, long VoucherId, string VoucherType, string? Description,
        string Account, string? ContraAccount, decimal Debit, decimal Credit, int? ItemId, int? PartnerId);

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
                       product_cost as "ProductCost", recovered as "Recovered"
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
                        wip_close = Num("wip_closing"), total = Num("total"), recovered = Num("recovered"),
                        elements = has ? mine.Select((e, i) => new
                        {
                            element = e!.Element, name = CostElements.Names[i], wip_open = e.WipOpen, cost = e.Cost, transfer_in = e.TransferIn,
                            wip_close = e.WipClose, product_cost = e.ProductCost, recovered = e.Recovered,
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

        // Sổ một TK chia cột: S36-DN chi phí SXKD (154: theo khoản mục đối ứng; TK khác: theo TK chi tiết), S44-DN nguồn vốn kinh doanh (411 — TK dư Có:
        // phát sinh chính là bên Có), S45-DN chi phí đầu tư xây dựng (241 — theo khoản mục phí, lọc công trình = vụ việc). Lọc vụ việc / đối tượng.
        r.MapGet("/production-cost-ledger", async (HttpContext ctx, Db db, string account, DateTime from, DateTime to, int? jobId, int? partnerId, string? by) =>
        {
            var companyId = ctx.CompanyId();
            var acc = (account ?? "").Trim();
            if (acc.Length == 0) throw new ErpException("Chọn tài khoản.");
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            if ((to - from).TotalDays > 3700) throw new ErpException("Khoảng thời gian tối đa 10 năm.");
            await using var conn = await db.OpenAsync();
            var accounts = (await conn.QueryAsync<(string Code, string Name, string? Parent, string Nature)>(
                "select code, name, parent_code, nature from accounts where company_id = @companyId and code like @p", new { companyId, p = acc + "%" })).ToList();
            var self = accounts.FirstOrDefault(a => a.Code == acc);
            if (self.Code is null) throw new ErpException($"Tài khoản {acc} không có trong hệ thống tài khoản.");
            var mode = by is "contra" or "sub" or "item" ? by : acc.StartsWith("154", StringComparison.Ordinal) ? "contra" : acc.StartsWith("241", StringComparison.Ordinal) ? "item" : "sub";
            var creditNature = self.Nature == "C";
            var p = new { companyId, p = acc + "%", from = from.Date, to = to.Date, jobId, partnerId };

            var opening = (await conn.QueryAsync<(string Account, int? ItemId, decimal Net)>("""
                select account, item, sum(d) from (
                    select account, expense_item_id as item, debit - credit as d from opening_balances
                    where company_id = @companyId and account like @p and (@jobId::int is null or job_id = @jobId) and (@partnerId::int is null or partner_id = @partnerId)
                    union all
                    select account, expense_item_id, debit - credit from ledger_entries
                    where company_id = @companyId and account like @p and posting_date < @from::date and (@jobId::int is null or job_id = @jobId)
                      and (@partnerId::int is null or partner_id = @partnerId)
                ) x group by account, item
                """, p)).ToList();
            var rows = (await conn.QueryAsync<LedgerRow>("""
                select posting_date::timestamp as "PostingDate", voucher_no as "VoucherNo", voucher_date::timestamp as "VoucherDate", voucher_id as "VoucherId",
                       voucher_type as "VoucherType", description as "Description", account as "Account", contra_account as "ContraAccount",
                       debit as "Debit", credit as "Credit", expense_item_id as "ItemId", partner_id as "PartnerId"
                from ledger_entries
                where company_id = @companyId and account like @p and posting_date between @from::date and @to::date and (@jobId::int is null or job_id = @jobId)
                  and (@partnerId::int is null or partner_id = @partnerId) and (debit <> 0 or credit <> 0)
                order by posting_date, voucher_date, voucher_no, id
                """, p)).ToList();

            const string NoItem = "none";
            string ItemKey(int? id) => id is int x ? x.ToString() : NoItem;
            List<(string Key, string Title)> columns;
            if (mode == "contra")
                columns = CostElements.Keys.Select((k, i) => (Key: k, Title: $"{k} - {CostElements.Names[i]}")).Append((Key: "other", Title: "TK khác")).ToList();
            else if (mode == "item")
            {
                var ids = opening.Select(o => o.ItemId).Concat(rows.Select(r => r.ItemId)).OfType<int>().Distinct().ToArray();
                var names = (await conn.QueryAsync<(int Id, string Code, string Name)>("select id, code, name from expense_items where id = any(@ids)", new { ids }))
                    .ToDictionary(x => x.Id);
                columns = ids.Where(names.ContainsKey).OrderBy(x => names[x].Code, StringComparer.Ordinal)
                    .Select(x => (Key: x.ToString(), Title: $"{names[x].Code} - {names[x].Name}")).ToList();
                if (opening.Any(o => o.ItemId is null) || rows.Any(r => r.ItemId is null) || columns.Count == 0) columns.Add((NoItem, "Chưa phân khoản mục"));
            }
            else
                columns = accounts.Where(a => !accounts.Any(c => c.Parent == a.Code)).OrderBy(a => a.Code, StringComparer.Ordinal)
                    .Select(d => (Key: d.Code, Title: $"{d.Code} - {d.Name}")).ToList();
            string Col(LedgerRow l) => mode switch
            {
                "contra" => CostElements.IndexOf(l.ContraAccount ?? "") is var k and >= 0 ? CostElements.Keys[k] : "other",
                "item" => ItemKey(l.ItemId),
                _ => l.Account,
            };
            // Số dư / bên giảm chỉ chia theo TK chi tiết; theo khoản mục đối ứng (154) hoặc khoản mục phí (241 — bút toán bàn giao thường không ghi khoản mục)
            // thì chỉ phát sinh tăng chia cột, số dư và bên giảm lấy tổng như mẫu sổ.
            string? BalCol(string account, int? item) => mode == "sub" ? account : null;
            var split = mode == "sub";
            decimal Sign(decimal net) => creditNature ? -net : net;
            decimal Inc(LedgerRow l) => creditNature ? l.Credit : l.Debit;
            decimal Dec(LedgerRow l) => creditNature ? l.Debit : l.Credit;

            Dictionary<string, decimal> By(IEnumerable<(string? Col, decimal Amount)> xs) =>
                xs.Where(x => x.Col is not null).GroupBy(x => x.Col!).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
            object Line(LedgerRow l, decimal amount, string? col) => new
            {
                posting_date = l.PostingDate, voucher_no = l.VoucherNo, voucher_date = l.VoucherDate, voucher_id = l.VoucherId, voucher_type = l.VoucherType,
                description = l.Description, contra_account = l.ContraAccount, account = l.Account, amount,
                by = col is null ? null : new Dictionary<string, decimal> { [col] = amount },
            };
            var openTotal = Sign(opening.Sum(o => o.Net));
            var inc = rows.Where(l => Inc(l) != 0).ToList();
            var dec = rows.Where(l => Dec(l) != 0).ToList();
            var openBy = !split ? null : By(opening.Select(o => (BalCol(o.Account, o.ItemId), Sign(o.Net))));
            var incBy = By(inc.Select(l => ((string?)Col(l), Inc(l))));
            var decBy = !split ? null : By(dec.Select(l => (BalCol(l.Account, l.ItemId), Dec(l))));
            var closeBy = !split ? null : columns.ToDictionary(c => c.Key,
                c => openBy!.GetValueOrDefault(c.Key) + incBy.GetValueOrDefault(c.Key) - decBy!.GetValueOrDefault(c.Key));
            return Results.Ok(new
            {
                account = acc, account_name = self.Name, by_contra = mode == "contra", mode, credit_nature = creditNature,
                columns = columns.Select(c => new { key = c.Key, title = c.Title }),
                opening = new { total = openTotal, by = openBy },
                debits = inc.Select(l => Line(l, Inc(l), Col(l))),
                credits = dec.Select(l => Line(l, Dec(l), BalCol(l.Account, l.ItemId))),
                total_debit = new { total = inc.Sum(Inc), by = incBy },
                total_credit = new { total = dec.Sum(Dec), by = decBy },
                closing = new { total = openTotal + inc.Sum(Inc) - dec.Sum(Dec), by = closeBy },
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
