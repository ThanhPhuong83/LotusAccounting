using System.Text.Json;
using ClosedXML.Excel;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="UnitFactor">1 ĐVT kho = bao nhiêu ĐVT hải quan.</param>
/// <param name="Source">import, domestic, mixed; null = tự nhận theo hoá đơn mua.</param>
public sealed record CustomsItemInput(string? CustomsCode, string? CustomsName, string? CustomsUnit, decimal UnitFactor = 1, string? Source = null, decimal? ImportPercent = null, bool NoNorm = false);
public sealed record CustomsWipInput(int ProductId, int MaterialId, decimal Quantity);
public sealed record CustomsReportInput(DateTime FromDate, DateTime ToDate, string? CustomsOffice = null, string? Note = null, int[]? Products = null, List<CustomsWipInput>? Wip = null);

/// <param name="MaterialId">Khoá vật tư: âm là vật tư khách giao (<see cref="CustomsNorms.SuppliedKey"/>).</param>
/// <param name="Supplied">Vật tư khách giao theo đơn nhận gia công có mã loại hình (E21, E23): nhập khẩu theo hợp đồng gia công.</param>
public sealed record CustomsMaterialView(int MaterialId, string Code, string Name, string Unit, decimal Input, decimal Returned, decimal Wip, decimal WipEstimated, decimal Used, decimal Norm, bool Made, bool Supplied = false);
public sealed record CustomsProductView(int ProductId, string Code, string Name, string Unit, decimal Completed, bool Selected, List<CustomsMaterialView> Materials);
/// <summary>Một dòng của mẫu 16/ĐMTT/GSQL (mẫu 27 bản điện tử). Quantity null = không xây dựng được định mức.</summary>
public sealed record CustomsFormRow(int No, string ProductCode, string ProductName, string ProductUnit, string MaterialCode, string MaterialName, string MaterialUnit, decimal? Quantity, string Note);
public sealed record CustomsReportData(List<CustomsProductView> Products, List<CustomsFormRow> Rows, List<string> Warnings, List<string> Errors);

/// <summary>
/// Định mức thực tế sản phẩm xuất khẩu nộp hải quan (264): tính từ lệnh sản xuất, phiếu xuất / nhập lại vật tư, lệnh gia công ngoài, lệnh của đơn nhận gia công có mã loại hình
/// (vật tư khách giao theo sổ hàng của khách); người dùng chọn sản phẩm xuất khẩu,
/// sửa số dở dang theo kiểm kê, chốt để lưu hồ sơ, xuất Excel theo mẫu 16/ĐMTT/GSQL. Công thức ở <see cref="CustomsNorms"/>.
/// </summary>
public static class CustomsNormEndpoints
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private sealed record ReportRow(int Id, DateTime FromDate, DateTime ToDate, string? CustomsOffice, string? Note, string? Products, string Wip, string Status, string? Snapshot, string? CreatedByName,
        string? FinalizedByName, DateTime? FinalizedAt);
    internal sealed record ItemRow(int Id, string Code, string Name, string Unit, string? CustomsCode, string? CustomsName, string? CustomsUnit, decimal Factor, string? Source, decimal? ImportPercent, bool NoNorm)
    {
        public string FormCode => CustomsCode ?? Code;
        public string FormName => CustomsName ?? Name;
        public string FormUnit => CustomsUnit ?? Unit;
    }

    internal static string? Clean(string? s, int max, string label)
    {
        s = string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        return s?.Length > max ? throw new ErpException($"{label} tối đa {max} ký tự.") : s;
    }

    private static async Task<ReportRow> LoadAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, int id)
        => await conn.QuerySingleOrDefaultAsync<ReportRow>($"""
            select r.id as "Id", r.from_date::timestamp as "FromDate", r.to_date::timestamp as "ToDate", r.customs_office as "CustomsOffice", r.note as "Note", array_to_json(r.products)::text as "Products", r.wip::text as "Wip",
                   r.status as "Status", r.snapshot::text as "Snapshot", cu.full_name as "CreatedByName", fu.full_name as "FinalizedByName", r.finalized_at::timestamp as "FinalizedAt"
            from customs_norm_reports r left join users cu on cu.id = r.created_by left join users fu on fu.id = r.finalized_by where r.id = @id and r.company_id = @companyId {(tx is null ? "" : "for update of r")}
            """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy bảng định mức.", 404);

    /// <summary>Lệnh có sản phẩm thu được tới ngày cuối kỳ. InPeriod: có lần hoàn thành / nhận hàng trong kỳ.</summary>
    private static async Task<List<(bool InPeriod, CustomsOrder Order)>> OrdersAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, DateTime from, DateTime to)
    {
        var p = new { companyId, from, to };
        // Lệnh sản xuất: thu được = số đã báo hoàn thành; đưa vào = phiếu xuất kho gắn lệnh đã ghi sổ; thu hồi = phiếu nhập lại (Có 621) gắn lệnh.
        // Lệnh gia công ngoài: thu được = số đã nhận; đưa vào = vật tư tiêu hao theo lần nhận + phần tính vào giá thành khi quyết toán lệnh.
        // Lệnh của đơn nhận gia công có mã loại hình (E21, E23 — 290): thêm vật tư khách giao = phiếu đưa vào sản xuất − nhập lại từ xưởng của lệnh (sổ hàng của khách, 271),
        // khoá âm; đơn không có mã loại hình là gia công trong nước, không vào bảng. Hỏng, mất ở kho (loss) không gắn lệnh nên không tính.
        var outputs = (await conn.QueryAsync<(string Key, bool Open, int LineId, int ProductId, decimal Planned, decimal Completed, bool InPeriod)>("""
            select 'SX' || o.id, o.status = 'open', l.id, l.item_id, l.quantity, coalesce(sum(c.quantity), 0), coalesce(bool_or(c.completion_date >= @from::date), false)
            from production_orders o join production_order_lines l on l.order_id = o.id left join production_completions c on c.line_id = l.id and c.completion_date <= @to::date
            where o.company_id = @companyId and o.status <> 'cancelled' and not o.is_rework -- lệnh làm lại ra chính sản phẩm đã đếm ở lệnh gốc (272)
              and (o.toll_order_id is null or exists(select 1 from toll_orders t where t.id = o.toll_order_id and t.customs_type is not null))
              and exists(select 1 from production_completions x where x.order_id = o.id and x.completion_date <= @to::date)
            group by o.id, l.id
            union all
            select 'GC' || o.id, false, l.id, l.item_id, sum(rl.quantity), sum(rl.quantity), bool_or(r.receipt_date >= @from::date)
            from subcontract_orders o join subcontract_order_lines l on l.order_id = o.id join subcontract_receipt_lines rl on rl.order_line_id = l.id
            join subcontract_receipts r on r.id = rl.receipt_id and r.receipt_date <= @to::date
            where o.company_id = @companyId and o.status <> 'cancelled' group by o.id, l.id
            """, p, tx)).ToLookup(x => x.Key);
        var norms = (await conn.QueryAsync<(string Key, int LineId, int MaterialId, decimal PerUnit)>("""
            select 'SX' || m.order_id, m.line_id, m.material_id, m.per_unit from production_order_materials m join production_orders o on o.id = m.order_id where o.company_id = @companyId
            union all
            select 'GC' || l.order_id, m.line_id, m.material_id, m.per_unit from subcontract_order_materials m join subcontract_order_lines l on l.id = m.line_id
            join subcontract_orders o on o.id = l.order_id where o.company_id = @companyId
            union all
            select 'SX' || po.id, pl.id, -m.item_id, round(m.per_unit * (1 + m.loss_rate / 100), 10)
            from production_orders po join production_order_lines pl on pl.order_id = po.id
            join toll_order_lines tl on tl.order_id = po.toll_order_id and tl.item_id = pl.item_id join toll_order_materials m on m.line_id = tl.id and m.supplied
            where po.company_id = @companyId
            """, p, tx)).ToLookup(x => (x.Key, x.LineId));
        var issues = (await conn.QueryAsync<(string Key, int MaterialId, decimal Input, decimal Returned)>("""
            select k, item_id, sum(i), sum(r) from (
                select 'SX' || v.production_order_id as k, t.item_id, case when v.voucher_type = 'XK' then t.quantity else 0 end as i, case when v.voucher_type = 'NK' then t.quantity else 0 end as r
                from vouchers v join trade_lines t on t.voucher_id = v.id
                where v.company_id = @companyId and v.production_order_id is not null and v.status = 'posted' and v.posting_date <= @to::date
                  and (v.voucher_type = 'XK' or (v.voucher_type = 'NK' and v.header_account like '621%'))
                union all
                select 'GC' || r.order_id, m.material_id, m.quantity, 0 from subcontract_receipt_materials m join subcontract_receipt_lines rl on rl.id = m.receipt_line_id
                join subcontract_receipts r on r.id = rl.receipt_id join subcontract_orders o on o.id = r.order_id where o.company_id = @companyId and r.receipt_date <= @to::date
                union all
                select 'GC' || s.order_id, t.item_id, t.quantity, 0 from subcontract_settlements s join subcontract_orders o on o.id = s.order_id
                join vouchers v on v.id = s.out_voucher_id and v.status = 'posted' join trade_lines t on t.voucher_id = v.id where o.company_id = @companyId and s.settle_date <= @to::date
                union all
                select 'SX' || d.production_order_id, -l.item_id, case when d.kind = 'use' then l.quantity else 0 end, case when d.kind = 'restore' then l.quantity else 0 end
                from toll_docs d join toll_doc_lines l on l.doc_id = d.id
                where d.company_id = @companyId and d.kind in ('use', 'restore') and d.production_order_id is not null and d.doc_date <= @to::date
            ) x group by 1, 2
            """, p, tx)).ToLookup(x => x.Key);
        return outputs.Select(g => (g.Any(x => x.InPeriod), new CustomsOrder(g.First().Open,
            g.Select(x => new CustomsOutput(x.ProductId, x.Planned, x.Completed, norms[(g.Key, x.LineId)].GroupBy(n => n.MaterialId).ToDictionary(n => n.Key, n => n.Sum(y => y.PerUnit)))).ToList(),
            issues[g.Key].Select(x => new CustomsIssue(x.MaterialId, x.Input, x.Returned)).ToList()))).ToList();
    }

    /// <summary>Số lượng mua nhập khẩu, mua trong nước của từng vật tư tới ngày cuối kỳ — để tự nhận nguồn.</summary>
    internal static async Task<Dictionary<int, (decimal Import, decimal Domestic)>> PurchasesAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, DateTime to)
        => (await conn.QueryAsync<(int ItemId, decimal Import, decimal Domestic)>("""
            select t.item_id, coalesce(sum(t.quantity) filter (where v.is_import), 0), coalesce(sum(t.quantity) filter (where not v.is_import), 0)
            from vouchers v join trade_lines t on t.voucher_id = v.id
            where v.company_id = @companyId and v.voucher_type = 'MH' and v.status = 'posted' and v.posting_date <= @to::date and t.quantity > 0 group by 1
            """, new { companyId, to }, tx)).ToDictionary(x => x.ItemId, x => (x.Import, x.Domestic));

    internal static (string Source, decimal Percent) SourceOf(ItemRow it, Dictionary<int, (decimal Import, decimal Domestic)> bought)
    {
        var (import, domestic) = bought.GetValueOrDefault(it.Id);
        var percent = import > 0 && domestic > 0 ? Math.Clamp(decimal.Round(import * 100 / (import + domestic), 2), 0.01m, 99.99m) : 50;
        var source = it.Source ?? (import > 0 ? domestic > 0 ? "mixed" : "import" : "domestic");
        return (source, it.ImportPercent ?? percent);
    }

    internal static async Task<Dictionary<int, ItemRow>> ItemsAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, int[]? ids)
        => (await conn.QueryAsync<ItemRow>("""
            select i.id as "Id", i.code as "Code", i.name as "Name", i.unit as "Unit", c.customs_code as "CustomsCode", c.customs_name as "CustomsName", c.customs_unit as "CustomsUnit",
                   coalesce(c.unit_factor, 1) as "Factor", c.source as "Source", c.import_percent as "ImportPercent", coalesce(c.no_norm, false) as "NoNorm"
            from items i left join customs_items c on c.item_id = i.id where i.company_id = @companyId and i.item_type <> 'service' and (@ids::int[] is null or i.id = any(@ids)) order by i.code
            """, new { companyId, ids }, tx)).ToDictionary(x => x.Id);

    private static async Task<CustomsReportData> BuildAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, ReportRow r)
    {
        var orders = await OrdersAsync(conn, tx, companyId, r.FromDate, r.ToDate);
        var wip = (JsonSerializer.Deserialize<List<CustomsWipInput>>(r.Wip, Json) ?? []).ToDictionary(w => (w.ProductId, w.MaterialId), w => w.Quantity);
        var norms = CustomsNorms.Compute(orders.Where(o => o.InPeriod).Select(o => o.Order), wip);
        var inPeriod = norms.Keys.ToHashSet();
        // Bán thành phẩm làm từ kỳ trước, kỳ này chỉ lấy ra dùng: lấy định mức thực tế của các lệnh đã làm ra nó.
        foreach (var (id, n) in CustomsNorms.Compute(orders.Select(o => o.Order), wip)) norms.TryAdd(id, n);

        var items = await ItemsAsync(conn, tx, companyId, norms.Keys.Concat(norms.Values.SelectMany(n => n.Materials.Select(m => CustomsNorms.ItemOf(m.MaterialId)))).Distinct().ToArray());
        var bought = await PurchasesAsync(conn, tx, companyId, r.ToDate);
        var selected = ((r.Products is { } picked ? JsonSerializer.Deserialize<int[]>(picked) : null) ?? [.. await conn.QueryAsync<int>("""
            select distinct t.item_id from vouchers v join trade_lines t on t.voucher_id = v.id
            where v.company_id = @companyId and v.voucher_type = 'HD' and v.status = 'posted' and v.posting_date between @from::date and @to::date and t.vat_rate = 0
            union
            select l.item_id from toll_docs d join toll_doc_lines l on l.doc_id = d.id join toll_orders o on o.id = d.order_id
            where d.company_id = @companyId and d.kind = 'deliver' and o.customs_type is not null and d.doc_date between @from::date and @to::date
            """, new { companyId, from = r.FromDate, to = r.ToDate }, tx)]).ToHashSet();

        List<string> warnings = [], errors = [];
        var products = new List<CustomsProductView>();
        var rows = new List<CustomsFormRow>();
        var guessed = new SortedSet<string>(StringComparer.Ordinal);
        var no = 0;
        foreach (var n in norms.Values.Where(n => inPeriod.Contains(n.ProductId)).OrderBy(n => items[n.ProductId].Code, StringComparer.Ordinal))
        {
            var it = items[n.ProductId];
            var on = selected.Contains(it.Id);
            products.Add(new(it.Id, it.Code, it.Name, it.Unit, n.Completed, on, n.Materials.OrderBy(m => items[CustomsNorms.ItemOf(m.MaterialId)].Code, StringComparer.Ordinal).ThenBy(m => m.MaterialId > 0).Select(m =>
            {
                var x = items[CustomsNorms.ItemOf(m.MaterialId)];
                var supplied = CustomsNorms.IsSupplied(m.MaterialId);
                return new CustomsMaterialView(m.MaterialId, x.Code, x.Name, x.Unit, m.Input, m.Returned, m.Wip, m.WipEstimated, m.Used, decimal.Round(m.Used / n.Completed, 6, MidpointRounding.AwayFromZero),
                    !supplied && norms.TryGetValue(x.Id, out var sub) && sub.Materials.Count > 0, supplied);
            }).ToList()));
            if (!on) continue;
            if (n.Materials.Count == 0) { errors.Add($"{it.Code}: lệnh sản xuất chưa có phiếu xuất vật tư nào ghi sổ."); continue; }
            foreach (var m in n.Materials.Where(m => m.Used < 0)) errors.Add($"{it.Code}: vật tư {items[CustomsNorms.ItemOf(m.MaterialId)].Code} có số đã dùng âm, kiểm tra lại phiếu nhập lại và số dở dang.");
            no++;
            foreach (var (mid, per) in CustomsNorms.Expand(it.Id, norms).OrderBy(x => items[CustomsNorms.ItemOf(x.Key)].FormCode, StringComparer.Ordinal).ThenBy(x => x.Key > 0))
            {
                var x = items[CustomsNorms.ItemOf(mid)];
                // Vật tư khách giao theo đơn có mã loại hình E21 / E23: nhập khẩu theo hợp đồng gia công (ghi chú để trống), không xét nguồn mua của đơn vị.
                var (source, percent) = CustomsNorms.IsSupplied(mid) ? ("import", 100m) : SourceOf(x, bought);
                if (!CustomsNorms.IsSupplied(mid) && x.Source is null && !x.NoNorm && !bought.ContainsKey(x.Id)) guessed.Add(x.Code);
                foreach (var (q, note) in CustomsNorms.BySource(per * x.Factor / it.Factor, source, percent, x.NoNorm))
                    rows.Add(new(no, it.FormCode, it.FormName, it.FormUnit, x.FormCode, x.FormName, x.FormUnit, q, note));
            }
        }
        if (no == 0) errors.Add("Chưa chọn sản phẩm xuất khẩu nào.");
        if (products.Any(x => x.Selected && x.Materials.Any(m => m.WipEstimated > 0 && m.Wip == m.WipEstimated)))
            warnings.Add("Có lệnh đang làm dở: số dở dang là ước tính theo định mức. Nhập lại theo kiểm kê cuối kỳ nếu có.");
        if (guessed.Count > 0)
            warnings.Add($"Chưa rõ nguồn của {guessed.Count} vật tư vì không có hoá đơn mua, đang ghi là mua trong nước (X): {string.Join(", ", guessed.Take(8))}{(guessed.Count > 8 ? "…" : "")}. Chọn nguồn ở thẻ Mã khai hải quan.");
        var loose = (await conn.QueryAsync<string>("""
            select voucher_no from vouchers where company_id = @companyId and voucher_type = 'XK' and status = 'posted' and header_account like '621%' and production_order_id is null
              and posting_date between @from::date and @to::date order by posting_date, voucher_no
            """, new { companyId, from = r.FromDate, to = r.ToDate }, tx)).ToList();
        var noSupplied = (await conn.QueryAsync<string>("""
            select po.code from production_orders po join toll_orders t on t.id = po.toll_order_id
            where po.company_id = @companyId and t.customs_type is not null and po.status <> 'cancelled' and not po.is_rework
              and exists(select 1 from production_completions c where c.order_id = po.id and c.completion_date between @from::date and @to::date)
              and exists(select 1 from production_order_lines pl join toll_order_lines tl on tl.order_id = t.id and tl.item_id = pl.item_id join toll_order_materials m on m.line_id = tl.id and m.supplied where pl.order_id = po.id)
              and not exists(select 1 from toll_docs d where d.production_order_id = po.id and d.kind = 'use' and d.doc_date <= @to::date)
            order by po.code
            """, new { companyId, from = r.FromDate, to = r.ToDate }, tx)).ToList();
        if (noSupplied.Count > 0)
            warnings.Add($"{noSupplied.Count} lệnh của đơn nhận gia công đã báo hoàn thành nhưng chưa có phiếu đưa vật tư khách giao vào sản xuất nên định mức thiếu vật tư đó: {string.Join(", ", noSupplied.Take(5))}{(noSupplied.Count > 5 ? "…" : "")}. Ghi phiếu ở màn Nhận gia công cho khách.");
        if (loose.Count > 0)
            warnings.Add($"{loose.Count} phiếu xuất vật tư sản xuất trong kỳ không gắn lệnh nên chưa tính vào định mức: {string.Join(", ", loose.Take(5))}{(loose.Count > 5 ? "…" : "")}. Mở phiếu và chọn lệnh sản xuất.");
        return new(products, rows, warnings, errors);
    }

    private static async Task<CustomsReportData> DataAsync(NpgsqlConnection conn, int companyId, ReportRow r)
        => r.Snapshot is { } s ? JsonSerializer.Deserialize<CustomsReportData>(s, Json)! : await BuildAsync(conn, null, companyId, r);

    private static void CheckPeriod(CustomsReportInput i)
    {
        if (i.ToDate.Date < i.FromDate.Date) throw new ErpException("Đến ngày phải sau từ ngày.");
        if (i.ToDate.Date > i.FromDate.Date.AddMonths(15)) throw new ErpException("Kỳ báo cáo là một năm tài chính, dài nhất 15 tháng.");
        if (i.Wip?.Any(w => w.Quantity < 0) == true) throw new ErpException("Số dở dang không được âm.");
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/customs-norms").RequireAuthorization().CompanyScope();

        // ---------------- bảng quy đổi mã hải quan
        g.MapGet("/items", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var bought = await PurchasesAsync(conn, null, companyId, DateTime.Today);
            return Results.Ok((await ItemsAsync(conn, null, companyId, null)).Values.Select(i =>
            {
                var (source, percent) = SourceOf(i, bought);
                return new
                {
                    id = i.Id, code = i.Code, name = i.Name, unit = i.Unit, customs_code = i.CustomsCode, customs_name = i.CustomsName, customs_unit = i.CustomsUnit, unit_factor = i.Factor, source = i.Source,
                    import_percent = i.ImportPercent, no_norm = i.NoNorm, source_now = source, percent_now = source == "mixed" ? percent : (decimal?)null,
                };
            }));
        }).RequirePerm(Perm.CatView);

        g.MapPut("/items/{itemId:int}", async (HttpContext ctx, Db db, int itemId, CustomsItemInput i) =>
        {
            var companyId = ctx.CompanyId();
            if (i.UnitFactor <= 0) throw new ErpException("Hệ số quy đổi phải lớn hơn 0.");
            if (i.Source is not (null or "import" or "domestic" or "mixed")) throw new ErpException("Nguồn không hợp lệ.");
            if (i.ImportPercent is <= 0 or >= 100) throw new ErpException("Tỷ lệ nhập khẩu phải trên 0 và dưới 100%.");
            await using var conn = await db.OpenAsync();
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from items where id = @itemId and company_id = @companyId)", new { itemId, companyId })) throw new ErpException("Không tìm thấy mặt hàng.", 404);
            await conn.ExecuteAsync("""
                insert into customs_items(item_id, company_id, customs_code, customs_name, customs_unit, unit_factor, source, import_percent, no_norm)
                values (@itemId, @companyId, @code, @name, @unit, @UnitFactor, @Source, @percent, @NoNorm)
                on conflict (item_id) do update set customs_code = excluded.customs_code, customs_name = excluded.customs_name, customs_unit = excluded.customs_unit, unit_factor = excluded.unit_factor,
                    source = excluded.source, import_percent = excluded.import_percent, no_norm = excluded.no_norm
                """, new { itemId, companyId, code = Clean(i.CustomsCode, 50, "Mã hải quan"), name = Clean(i.CustomsName, 300, "Tên khai hải quan"), unit = Clean(i.CustomsUnit, 20, "ĐVT hải quan"), i.UnitFactor, i.Source,
                    percent = i.Source == "mixed" ? i.ImportPercent : null, i.NoNorm });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", "customs_items", itemId);
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        // ---------------- bảng định mức theo kỳ
        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok((await conn.QueryAsync<(int Id, DateTime From, DateTime To, string? Note, string Status, string? By)>("""
                select r.id, r.from_date::timestamp, r.to_date::timestamp, r.note, r.status, u.full_name from customs_norm_reports r left join users u on u.id = r.created_by
                where r.company_id = @companyId order by r.to_date desc, r.id desc
                """, new { companyId = ctx.CompanyId() })).Select(r => new { id = r.Id, from_date = r.From, to_date = r.To, note = r.Note, status = r.Status, created_by_name = r.By, deadline = CustomsNorms.Deadline(r.To) }));
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, CustomsReportInput i) =>
        {
            CheckPeriod(i);
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var office = Clean(i.CustomsOffice, 20, "Mã hải quan nơi nộp") ?? await conn.ExecuteScalarAsync<string?>("select customs_office from customs_norm_reports where company_id = @companyId order by id desc limit 1", new { companyId });
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into customs_norm_reports(company_id, from_date, to_date, customs_office, note, created_by) values (@companyId, @f::date, @t::date, @office, @note, @userId) returning id
                """, new { companyId, f = i.FromDate.Date, t = i.ToDate.Date, office, note = Clean(i.Note, 500, "Ghi chú"), userId = ctx.UserId() });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "create", "customs_norm_reports", id, $"{i.FromDate:dd'/'MM'/'yyyy} – {i.ToDate:dd'/'MM'/'yyyy}");
            return Results.Ok(new { id });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var r = await LoadAsync(conn, null, companyId, id);
            var d = await DataAsync(conn, companyId, r);
            return Results.Ok(new
            {
                id, from_date = r.FromDate, to_date = r.ToDate, customs_office = r.CustomsOffice, note = r.Note, status = r.Status, created_by_name = r.CreatedByName, finalized_by_name = r.FinalizedByName,
                finalized_at = r.FinalizedAt, deadline = CustomsNorms.Deadline(r.ToDate), wip = JsonSerializer.Deserialize<List<CustomsWipInput>>(r.Wip, Json), products = d.Products, rows = d.Rows, warnings = d.Warnings, errors = d.Errors,
            });
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, CustomsReportInput i) =>
        {
            CheckPeriod(i);
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await LoadAsync(conn, tx, companyId, id);
            if (r.Status != "draft") throw new ErpException("Bảng định mức đã chốt: mở lại trước khi sửa.", 409);
            var wip = (i.Wip ?? []).GroupBy(w => (w.ProductId, w.MaterialId)).Select(x => x.Last()).ToList();
            await conn.ExecuteAsync("""
                update customs_norm_reports set from_date = @f::date, to_date = @t::date, customs_office = @office, note = @note, products = @Products, wip = @wip::jsonb where id = @id
                """, new { id, f = i.FromDate.Date, t = i.ToDate.Date, office = Clean(i.CustomsOffice, 20, "Mã hải quan nơi nộp"), note = Clean(i.Note, 500, "Ghi chú"), i.Products, wip = JsonSerializer.Serialize(wip, Json) }, tx);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // Chốt: giữ ảnh chụp số liệu để lưu hồ sơ; mở lại thì tính lại theo sổ hiện tại.
        g.MapPost("/{id:int}/finalize", async (HttpContext ctx, Db db, int id) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await LoadAsync(conn, tx, companyId, id);
            if (r.Status != "draft") throw new ErpException("Bảng định mức đã chốt.", 409);
            var d = await BuildAsync(conn, tx, companyId, r);
            if (d.Errors.Count > 0) throw new ErpException("Chưa chốt được: " + string.Join(" ", d.Errors));
            await conn.ExecuteAsync("update customs_norm_reports set status = 'final', snapshot = @s::jsonb, finalized_by = @userId, finalized_at = now() where id = @id", new { id, userId, s = JsonSerializer.Serialize(d, Json) }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "finalize", "customs_norm_reports", id, $"{d.Rows.Select(x => x.No).Distinct().Count()} sản phẩm, {d.Rows.Count} dòng vật tư");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        g.MapPost("/{id:int}/reopen", async (HttpContext ctx, Db db, int id) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            if (await conn.ExecuteAsync("update customs_norm_reports set status = 'draft', snapshot = null, finalized_by = null, finalized_at = null where id = @id and company_id = @companyId and status = 'final'", new { id, companyId }) == 0)
                throw new ErpException("Bảng định mức chưa chốt.", 409);
            await Audit.WriteAsync(conn, null, companyId, userId, "reopen", "customs_norm_reports", id);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            if (await conn.ExecuteAsync("delete from customs_norm_reports where id = @id and company_id = @companyId and status = 'draft'", new { id, companyId }) == 0)
                throw new ErpException("Chỉ xoá được bảng định mức chưa chốt.", 409);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "customs_norm_reports", id);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapGet("/{id:int}/xlsx", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var r = await LoadAsync(conn, null, companyId, id);
            var d = await DataAsync(conn, companyId, r);
            var c = await conn.QuerySingleAsync<(string Name, string? Address, string? TaxCode)>("select name, address, tax_code from companies where id = @companyId", new { companyId });
            return Results.File(Workbook(c.Name, c.Address, c.TaxCode, r.FromDate, r.ToDate, d.Rows), Excel.ContentType, $"Dinh-muc-thuc-te-{r.ToDate:yyyy}{(r.Status == "final" ? "" : "-nhap")}.xlsx");
        }).RequirePerm(Perm.VoucherView).DataExport(ExportKind.Form);
    }

    /// <summary>Mẫu số 16/ĐMTT/GSQL Phụ lục V (Thông tư 121/2025/TT-BTC): thông tin sản phẩm ghi ở dòng vật tư đầu tiên.</summary>
    private static byte[] Workbook(string company, string? address, string? taxCode, DateTime from, DateTime to, List<CustomsFormRow> rows)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("DMTT");
        ws.Style.Font.SetFontName("Times New Roman").Font.SetFontSize(11);
        ws.Cell(1, 9).SetValue("Mẫu số 16/ĐMTT/GSQL").Style.Font.SetItalic().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
        ws.Cell(2, 1).SetValue($"Tên tổ chức, cá nhân: {company}").Style.Font.SetBold();
        ws.Cell(3, 1).SetValue($"Địa chỉ: {address}");
        ws.Cell(4, 1).SetValue($"Mã số thuế: {taxCode}");
        void Center(int row, string text, bool bold)
        {
            ws.Cell(row, 1).SetValue(text);
            ws.Range(row, 1, row, 9).Merge().Style.Font.SetBold(bold).Font.SetFontSize(bold ? 14 : 11).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        }
        Center(6, "ĐỊNH MỨC THỰC TẾ SẢN XUẤT SẢN PHẨM XUẤT KHẨU", true);
        Center(7, $"Kỳ báo cáo: từ ngày {from:dd'/'MM'/'yyyy} đến ngày {to:dd'/'MM'/'yyyy}", false);
        string[] top = ["Stt", "Mã sản phẩm xuất khẩu/nhập khẩu", "Tên sản phẩm xuất khẩu/nhập khẩu", "Đơn vị tính", "Nguyên liệu, vật tư", "", "", "", "Ghi chú"];
        string[] sub = ["", "", "", "", "Mã", "Tên", "Đơn vị tính", "Lượng NL, VT thực tế sử dụng để sản xuất một sản phẩm", ""];
        for (var k = 0; k < 9; k++)
        {
            ws.Cell(9, k + 1).SetValue(top[k]);
            ws.Cell(10, k + 1).SetValue(sub[k]);
            ws.Cell(11, k + 1).SetValue($"({k + 1})");
            if (k is < 4 or 8) ws.Range(9, k + 1, 10, k + 1).Merge();
        }
        ws.Range(9, 5, 9, 8).Merge();
        ws.Range(9, 1, 11, 9).Style.Font.SetBold().Alignment.SetWrapText().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center).Alignment.SetVertical(XLAlignmentVerticalValues.Center);
        var n = 12;
        var last = 0;
        foreach (var x in rows)
        {
            if (x.No != last)
            {
                ws.Cell(n, 1).SetValue(x.No);
                ws.Cell(n, 2).SetValue(x.ProductCode);
                ws.Cell(n, 3).SetValue(x.ProductName);
                ws.Cell(n, 4).SetValue(x.ProductUnit);
                last = x.No;
            }
            ws.Cell(n, 5).SetValue(x.MaterialCode);
            ws.Cell(n, 6).SetValue(x.MaterialName);
            ws.Cell(n, 7).SetValue(x.MaterialUnit);
            if (x.Quantity is decimal q) ws.Cell(n, 8).SetValue(q).Style.NumberFormat.SetFormat("#,##0.######");
            ws.Cell(n, 9).SetValue(x.Note).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            n++;
        }
        ws.Range(9, 1, Math.Max(11, n - 1), 9).Style.Border.SetInsideBorder(XLBorderStyleValues.Thin).Border.SetOutsideBorder(XLBorderStyleValues.Thin);
        n++;
        void Sign(int col, string title, string hint)
        {
            ws.Cell(n, col).SetValue(title).Style.Font.SetBold().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            ws.Cell(n + 1, col).SetValue(hint).Style.Font.SetItalic().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        }
        Sign(3, "NGƯỜI LẬP", "(Ký, ghi rõ họ tên)");
        Sign(6, "NGƯỜI ĐẠI DIỆN THEO PHÁP LUẬT CỦA TỔ CHỨC, CÁ NHÂN", "(Ký, đóng dấu, ghi rõ họ tên)");
        double[] widths = [6, 18, 30, 10, 18, 34, 10, 20, 12];
        for (var k = 0; k < 9; k++) ws.Column(k + 1).Width = widths[k];
        ws.PageSetup.PageOrientation = XLPageOrientation.Landscape;
        ws.PageSetup.FitToPages(1, 0);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
