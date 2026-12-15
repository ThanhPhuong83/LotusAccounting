using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record BomLineInput(int MaterialId, decimal Quantity, decimal? LossRate, string? Note);
/// <param name="ValidFrom">Áp dụng từ ngày (085): định mức đang dùng lưu thành định mức cũ đến ngày trước đó. null = sửa định mức đang dùng.</param>
public sealed record BomInput(List<BomLineInput> Lines, DateTime? ValidFrom = null);
public sealed record ExplodeProduct(int ItemId, decimal Quantity);
public sealed record ExplodeInput(int? WarehouseId, DateTime? Date, List<ExplodeProduct> Products);

/// <summary>
/// Giá thành: định mức nguyên vật liệu (BOM), tính NVL cần xuất theo kế hoạch sản xuất, so sánh NVL thực tế với định mức,
/// giá thành sản phẩm qua các kỳ (từ các lần tính giá thành đã chạy).
/// </summary>
public static class CostingExtraEndpoints
{
    private sealed record BomRow(int ProductId, int MaterialId, decimal Quantity, decimal LossRate);
    private sealed record UsageRow(int ItemId, decimal Qty, decimal Value);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/boms").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db, int? productId) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select b.id, b.product_id, p.code as product_code, p.name as product_name, p.unit as product_unit,
                       b.material_id, m.code as material_code, m.name as material_name, m.unit as material_unit,
                       b.quantity, b.loss_rate, round(b.quantity * (1 + b.loss_rate / 100), 6) as gross_quantity, b.note, b.valid_from
                from item_boms b join items p on p.id = b.product_id join items m on m.id = b.material_id
                where b.company_id = @companyId and (@productId::int is null or b.product_id = @productId)
                order by p.code, m.code
                """, new { companyId = ctx.CompanyId(), productId }));
        }).RequirePerm(Perm.CatView);

        g.MapPut("/{productId:int}", async (HttpContext ctx, Db db, int productId, BomInput i) =>
        {
            var companyId = ctx.CompanyId();
            var lines = i.Lines ?? [];
            if (lines.Any(l => l.Quantity <= 0)) throw new ErpException("Định mức phải lớn hơn 0.");
            if (lines.Any(l => l.LossRate is < 0 or >= 100)) throw new ErpException("Tỷ lệ hao hụt từ 0 đến dưới 100%.");
            if (lines.Any(l => l.MaterialId == productId)) throw new ErpException("Nguyên vật liệu không được trùng thành phẩm.");
            if (lines.Select(l => l.MaterialId).Distinct().Count() != lines.Count) throw new ErpException("Mỗi nguyên vật liệu chỉ một dòng.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var ids = lines.Select(l => l.MaterialId).Append(productId).Distinct().ToArray();
            var ok = await conn.ExecuteScalarAsync<int>("select count(*) from items where company_id = @companyId and id = any(@ids) and item_type <> 'service'",
                new { companyId, ids }, tx);
            if (ok != ids.Length) throw new ErpException("Thành phẩm và nguyên vật liệu phải là hàng tồn kho của đơn vị (không phải dịch vụ).");
            // Thời kỳ: định mức đang dùng từ ngày nào, định mức cũ đã lưu đến ngày nào.
            var (hasCurrent, currentFrom) = await conn.QuerySingleAsync<(bool, DateTime?)>("""
                select exists(select 1 from item_boms where company_id = @companyId and product_id = @productId),
                       (select max(valid_from)::timestamp from item_boms where company_id = @companyId and product_id = @productId)
                """, new { companyId, productId }, tx);
            var historyTo = await conn.ExecuteScalarAsync<DateTime?>(
                "select max(valid_to)::timestamp from item_bom_history where company_id = @companyId and product_id = @productId", new { companyId, productId }, tx);
            var (archive, keepFrom) = BomPeriodRules.Plan(i.ValidFrom, hasCurrent, currentFrom, historyTo);
            if (archive && keepFrom is DateTime f)
                await conn.ExecuteAsync("""
                    insert into item_bom_history(company_id, product_id, material_id, quantity, loss_rate, note, valid_from, valid_to, archived_by)
                    select company_id, product_id, material_id, quantity, loss_rate, note, valid_from, @to::date, @userId
                    from item_boms where company_id = @companyId and product_id = @productId
                    """, new { companyId, productId, to = f.AddDays(-1), userId = ctx.UserId() }, tx);
            await conn.ExecuteAsync("delete from item_boms where company_id = @companyId and product_id = @productId", new { companyId, productId }, tx);
            foreach (var l in lines)
                await conn.ExecuteAsync("""
                    insert into item_boms(company_id, product_id, material_id, quantity, loss_rate, note, valid_from)
                    values (@companyId, @productId, @MaterialId, @Quantity, @loss, @note, @keepFrom::date)
                    """, new { companyId, productId, l.MaterialId, l.Quantity, loss = l.LossRate ?? 0, note = l.Note?.Trim(), keepFrom }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "bom", productId,
                $"{lines.Count} dòng" + (keepFrom is DateTime kf ? $", áp dụng từ {kf:dd'/'MM'/'yyyy}" : ""));
            await tx.CommitAsync();
            return Results.Ok(new { lines = lines.Count });
        }).RequirePerm(Perm.CatEdit);

        // Các định mức cũ của thành phẩm (085), mới nhất trước.
        g.MapGet("/{productId:int}/history", async (HttpContext ctx, Db db, int productId) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select h.valid_from, h.valid_to, h.material_id, m.code as material_code, m.name as material_name, m.unit as material_unit,
                       h.quantity, h.loss_rate, h.note
                from item_bom_history h join items m on m.id = h.material_id
                where h.company_id = @companyId and h.product_id = @productId
                order by h.valid_to desc, m.code
                """, new { companyId = ctx.CompanyId(), productId }));
        }).RequirePerm(Perm.CatView);

        // NVL cần cho kế hoạch sản xuất (SL thành phẩm × định mức × (1 + hao hụt)) so với tồn tại kho đến ngày.
        g.MapPost("/explode", async (HttpContext ctx, Db db, ExplodeInput i) =>
        {
            var companyId = ctx.CompanyId();
            var products = (i.Products ?? []).Where(p => p.Quantity > 0).ToList();
            if (products.Count == 0) throw new ErpException("Chưa nhập số lượng thành phẩm cần sản xuất.");
            var d = (i.Date ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            var bom = (await conn.QueryAsync<BomRow>("""
                select product_id as "ProductId", material_id as "MaterialId", quantity as "Quantity", loss_rate as "LossRate"
                from item_boms where company_id = @companyId and product_id = any(@ids)
                """, new { companyId, ids = products.Select(p => p.ItemId).ToArray() })).ToList();
            var noBom = products.Where(p => bom.All(b => b.ProductId != p.ItemId)).Select(p => p.ItemId).ToArray();
            if (noBom.Length > 0)
            {
                var codes = await conn.QueryAsync<string>("select code from items where id = any(@noBom) order by code", new { noBom });
                throw new ErpException($"Chưa khai định mức NVL cho: {string.Join(", ", codes)}.");
            }
            var need = bom.GroupBy(b => b.MaterialId).ToDictionary(x => x.Key,
                x => decimal.Round(x.Sum(b => products.Where(p => p.ItemId == b.ProductId).Sum(p => p.Quantity) * b.Quantity * (1 + b.LossRate / 100)), 3, MidpointRounding.AwayFromZero));
            var rows = await conn.QueryAsync("""
                select i.id as item_id, i.code as item_code, i.name as item_name, i.unit, i.cost_method,
                       coalesce((select sum(q) from (
                           select quantity as q from item_openings o where o.company_id = @companyId and o.item_id = i.id and (@wh::int is null or o.warehouse_id = @wh)
                           union all
                           select qty_in - qty_out from stock_entries s where s.company_id = @companyId and s.item_id = i.id and s.posting_date <= @d::date
                             and (@wh::int is null or s.warehouse_id = @wh)) x), 0) as on_hand
                from items i where i.company_id = @companyId and i.id = any(@ids) order by i.code
                """, new { companyId, ids = need.Keys.ToArray(), wh = i.WarehouseId, d });
            return Results.Ok(rows.Select(r =>
            {
                var x = (IDictionary<string, object?>)r;
                var q = need[(int)x["item_id"]!];
                var onHand = (decimal)x["on_hand"]!;
                return new
                {
                    item_id = (int)x["item_id"]!, item_code = (string)x["item_code"]!, item_name = (string)x["item_name"]!, unit = (string)x["unit"]!,
                    cost_method = (string)x["cost_method"]!, quantity = q, on_hand = onHand, shortage = Math.Max(q - onHand, 0),
                };
            }));
        }).RequirePerm(Perm.VoucherView);

        var r = api.MapGroup("/reports").RequireAuthorization().CompanyScope();

        // NVL thực tế (phiếu xuất kho ghi Nợ 621 đã ghi sổ, trừ NVL dùng không hết nhập lại kho — phiếu nhập ghi Có 621) so với định mức của thành phẩm
        // nhập kho trong kỳ (phiếu nhập kho ghi Có 154), theo định mức có hiệu lực tại ngày nhập kho (085).
        r.MapGet("/material-usage", async (HttpContext ctx, Db db, DateTime? from, DateTime? to) =>
        {
            var companyId = ctx.CompanyId();
            var toDate = (to ?? DateTime.Today).Date;
            var fromDate = (from ?? new DateTime(toDate.Year, toDate.Month, 1)).Date;
            if (fromDate > toDate) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            await using var conn = await db.OpenAsync();
            const string Lines = """
                select t.item_id as "ItemId", sum(t.quantity) as "Qty", sum({0}) as "Value"
                from trade_lines t join vouchers v on v.id = t.voucher_id
                where v.company_id = @companyId and v.status = 'posted' and v.voucher_type = @type and v.header_account like @acc
                  and v.posting_date between @fromDate::date and @toDate::date
                group by t.item_id
                """;
            var issued = (await conn.QueryAsync<UsageRow>(string.Format(Lines, "t.cost_amount"), new { companyId, type = "XK", acc = "621%", fromDate, toDate })).ToList();
            var returned = (await conn.QueryAsync<UsageRow>(string.Format(Lines, "t.quantity * t.unit_price"), new { companyId, type = "NK", acc = "621%", fromDate, toDate })).ToList();
            var actual = issued.Concat(returned.Select(x => new UsageRow(x.ItemId, -x.Qty, -x.Value))).GroupBy(x => x.ItemId)
                .Select(x => new UsageRow(x.Key, x.Sum(y => y.Qty), x.Sum(y => y.Value))).ToList();
            var output = (await conn.QueryAsync<UsageRow>(string.Format(Lines, "t.quantity * t.unit_price"), new { companyId, type = "NK", acc = "154%", fromDate, toDate })).ToList();
            const string BomAtDate = """
                join (select product_id, material_id, quantity, loss_rate, valid_from, null::date as valid_to from item_boms where company_id = @companyId
                      union all
                      select product_id, material_id, quantity, loss_rate, valid_from, valid_to from item_bom_history where company_id = @companyId) b
                  on b.product_id = t.item_id and (b.valid_from is null or b.valid_from <= v.posting_date) and (b.valid_to is null or b.valid_to >= v.posting_date)
                """;
            var need = (await conn.QueryAsync<(int ProductId, int MaterialId, decimal Qty)>($"""
                select t.item_id, b.material_id, round(sum(t.quantity * b.quantity * (1 + b.loss_rate / 100)), 6)
                from trade_lines t join vouchers v on v.id = t.voucher_id
                {BomAtDate}
                where v.company_id = @companyId and v.status = 'posted' and v.voucher_type = 'NK' and v.header_account like '154%'
                  and v.posting_date between @fromDate::date and @toDate::date
                group by t.item_id, b.material_id
                """, new { companyId, fromDate, toDate })).ToList();
            var std = need.GroupBy(x => x.MaterialId).ToDictionary(x => x.Key, x => x.Sum(y => y.Qty));
            var ids = actual.Select(a => a.ItemId).Concat(std.Keys).Concat(output.Select(o => o.ItemId)).Distinct().ToArray();
            var items = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit, decimal Price)>(
                "select id, code, name, unit, purchase_price from items where id = any(@ids)", new { ids })).ToDictionary(x => x.Id);
            var materials = actual.Select(a => a.ItemId).Concat(std.Keys).Distinct().Select(id =>
            {
                var a = actual.FirstOrDefault(x => x.ItemId == id);
                var aq = a?.Qty ?? 0;
                var av = a?.Value ?? 0;
                var sq = decimal.Round(std.GetValueOrDefault(id), 3, MidpointRounding.AwayFromZero);
                var price = aq > 0 ? av / aq : items[id].Price;
                var sv = decimal.Round(sq * price, 0, MidpointRounding.AwayFromZero);
                return new
                {
                    item_id = id, item_code = items[id].Code, item_name = items[id].Name, unit = items[id].Unit,
                    standard_qty = sq, actual_qty = aq, diff_qty = aq - sq, diff_rate = sq > 0 ? decimal.Round((aq - sq) / sq * 100, 1) : (decimal?)null,
                    standard_value = sv, actual_value = av, diff_value = av - sv, has_standard = std.ContainsKey(id),
                };
            }).OrderBy(x => x.item_code).ToList();
            return Results.Ok(new
            {
                from = fromDate, to = toDate, materials,
                products = output.Select(o => new
                {
                    item_id = o.ItemId, item_code = items[o.ItemId].Code, item_name = items[o.ItemId].Name, unit = items[o.ItemId].Unit,
                    quantity = o.Qty, value = o.Value, has_bom = need.Any(b => b.ProductId == o.ItemId),
                }).OrderBy(x => x.item_code),
            });
        }).RequirePerm(Perm.ReportView);

        // Giá thành qua các kỳ: mỗi tháng đã tính giá thành — dở dang, chi phí theo khoản mục, giá thành từng sản phẩm.
        r.MapGet("/cost-history", async (HttpContext ctx, Db db, int? year) =>
        {
            var companyId = ctx.CompanyId();
            var y = year ?? DateTime.Today.Year;
            await using var conn = await db.OpenAsync();
            var runs = (await conn.QueryAsync<(int Month, string? Detail, long? GtId)>("""
                select month, detail::text, voucher_id from period_jobs where company_id = @companyId and job = 'costing' and year = @y order by month
                """, new { companyId, y })).ToList();
            var gtIds = runs.Where(x => x.GtId is not null).Select(x => x.GtId!.Value).ToArray();
            var byAcc = (await conn.QueryAsync<(long VoucherId, string Acc, decimal Amount)>("""
                select voucher_id, left(credit_account, 3), sum(amount_vnd) from voucher_lines
                where voucher_id = any(@gtIds) and left(credit_account, 3) in ('621', '622', '623', '627') group by 1, 2
                """, new { gtIds })).ToList();
            var items = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit)>(
                "select id, code, name, unit from items where company_id = @companyId", new { companyId })).ToDictionary(x => x.Id);
            var months = new List<object>();
            var products = new List<object>();
            foreach (var run in runs)
            {
                if (run.Detail is null) continue;
                using var doc = JsonDocument.Parse(run.Detail);
                var root = doc.RootElement;
                decimal Num(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : 0;
                decimal Acc(string a) => byAcc.Where(x => x.VoucherId == run.GtId && x.Acc == a).Sum(x => x.Amount);
                months.Add(new
                {
                    month = run.Month, mode = root.TryGetProperty("mode", out var md) ? md.GetString() : null,
                    wip_before = Num("wip_before"), c621 = Acc("621"), c622 = Acc("622"), c623 = Acc("623"), c627 = Acc("627"),
                    total_cost = Num("total_cost"), wip_closing = Num("wip_closing"), total = Num("total"),
                });
                if (!root.TryGetProperty("products", out var ps) || ps.ValueKind != JsonValueKind.Array) continue;
                foreach (var grp in ps.EnumerateArray().GroupBy(p => p.GetProperty("item_id").GetInt32()))
                {
                    var qty = grp.Sum(p => p.GetProperty("quantity").GetDecimal());
                    var amount = grp.Sum(p => p.GetProperty("amount").GetDecimal());
                    var it = items.GetValueOrDefault(grp.Key);
                    products.Add(new
                    {
                        month = run.Month, item_id = grp.Key, item_code = it.Code, item_name = it.Name, unit = it.Unit,
                        quantity = qty, amount, unit_cost = qty > 0 ? decimal.Round(amount / qty, 2) : 0,
                    });
                }
            }
            return Results.Ok(new { year = y, months, products });
        }).RequirePerm(Perm.ReportView);
    }
}

/// <summary>Định mức theo thời kỳ (085).</summary>
public static class BomPeriodRules
{
    /// <summary>
    /// Lưu định mức: <paramref name="validFrom"/> null hoặc trùng ngày bắt đầu định mức đang dùng → sửa định mức đang dùng (giữ ngày bắt đầu; chưa có thì
    /// sau định mức cũ cuối cùng). Ngày khác → phải sau ngày bắt đầu định mức đang dùng và sau định mức cũ đã lưu; định mức đang dùng (nếu có) chuyển thành
    /// định mức cũ đến ngày trước đó. Trả (có lưu định mức cũ, ngày bắt đầu của định mức mới).
    /// </summary>
    public static (bool Archive, DateTime? From) Plan(DateTime? validFrom, bool hasCurrent, DateTime? currentFrom, DateTime? historyTo)
    {
        var keep = currentFrom ?? historyTo?.AddDays(1);
        if (validFrom?.Date is not DateTime f || f == currentFrom) return (false, keep);
        var floor = new[] { currentFrom, historyTo }.Max();
        if (floor is DateTime fl && f <= fl)
            throw new ErpException($"Áp dụng từ ngày phải sau {fl:dd'/'MM'/'yyyy} (định mức {(fl == currentFrom ? "đang dùng bắt đầu" : "cũ đã lưu đến")} ngày đó).");
        return (hasCurrent, f);
    }
}
