using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record DefectReasonInput(string? Code, string? Name, bool Repairable, string? Note, bool IsActive = true);
public sealed record DefectSettingsInput(bool ReasonRequired);

/// <summary>Lý do hỏng, tỷ lệ hỏng theo công đoạn, máy, lý do, sản phẩm, và chi phí làm lại (272).</summary>
public static class DefectEndpoints
{
    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static async Task<int> SaveAsync(HttpContext ctx, Db db, int? id, DefectReasonInput i)
    {
        var companyId = ctx.CompanyId();
        var code = Clean(i.Code) ?? throw new ErpException("Nhập mã lý do.");
        var name = Clean(i.Name) ?? throw new ErpException("Nhập tên lý do.");
        if (code.Length > 30 || name.Length > 200 || Clean(i.Note) is { Length: > 500 }) throw new ErpException("Mã tối đa 30, tên tối đa 200, ghi chú tối đa 500 ký tự.");
        await using var conn = await db.OpenAsync();
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from defect_reasons where company_id = @companyId and code = @code and id <> coalesce(@id, 0))", new { companyId, code, id })) throw new ErpException($"Mã {code} đã có.", 409);
        if (id is int k && !i.Repairable && await conn.ExecuteScalarAsync<bool>("select exists(select 1 from production_report_defects where reason_id = @k and kind = 'rework')", new { k }))
            throw new ErpException("Lý do này đã dùng cho hàng cần làm lại nên không đổi thành không sửa được. Thêm lý do khác.", 409);
        var row = new { id, companyId, code, name, i.Repairable, note = Clean(i.Note), i.IsActive };
        if (id is null) id = await conn.ExecuteScalarAsync<int>("insert into defect_reasons(company_id, code, name, repairable, note, is_active) values (@companyId, @code, @name, @Repairable, @note, @IsActive) returning id", row);
        else if (await conn.ExecuteAsync("update defect_reasons set code = @code, name = @name, repairable = @Repairable, note = @note, is_active = @IsActive where id = @id and company_id = @companyId", row) == 0) throw new ErpException("Không tìm thấy lý do.", 404);
        await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", "defect_reasons", id, $"{code} {name}");
        return id.Value;
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/production-ops/defects").RequireAuthorization().CompanyScope();

        g.MapGet("/reasons", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(new
            {
                required = await conn.ExecuteScalarAsync<bool?>("select defect_reason_required from company_settings where company_id = @c", new { c = ctx.CompanyId() }) ?? false,
                reasons = await conn.QueryAsync("""
                    select r.id, r.code, r.name, r.repairable, r.note, r.is_active, (exists(select 1 from production_report_defects d where d.reason_id = r.id) or exists(select 1 from ncrs n where n.reason_id = r.id)) as used
                    from defect_reasons r where r.company_id = @c order by r.code
                    """, new { c = ctx.CompanyId() }),
            });
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/reasons", async (HttpContext ctx, Db db, DefectReasonInput i) => Results.Ok(new { id = await SaveAsync(ctx, db, null, i) })).RequirePerm(Perm.CatEdit);
        g.MapPut("/reasons/{id:int}", async (HttpContext ctx, Db db, int id, DefectReasonInput i) => Results.Ok(new { id = await SaveAsync(ctx, db, id, i) })).RequirePerm(Perm.CatEdit);

        g.MapDelete("/reasons/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await OwnRecord.EnsureAsync(conn, null, "defect_reasons", id, ctx.CompanyId(), "Không tìm thấy lý do.");
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from production_report_defects where reason_id = @id) or exists(select 1 from ncrs where reason_id = @id)", new { id })) throw new ErpException("Lý do đã dùng. Bỏ chọn Đang dùng thay vì xoá.", 409);
            if (await conn.ExecuteAsync("delete from defect_reasons where id = @id and company_id = @c", new { id, c = ctx.CompanyId() }) == 0) throw new ErpException("Không tìm thấy lý do.", 404);
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        g.MapPut("/settings", async (HttpContext ctx, Db db, DefectSettingsInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                insert into company_settings(company_id, defect_reason_required, updated_by, updated_at) values (@companyId, @ReasonRequired, @u, now())
                on conflict (company_id) do update set defect_reason_required = excluded.defect_reason_required, updated_by = excluded.updated_by, updated_at = now()
                """, new { companyId, i.ReasonRequired, u = ctx.UserId() });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", "company_settings", companyId, $"Bắt buộc lý do hỏng: {(i.ReasonRequired ? "có" : "không")}");
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        g.MapGet("/machines", async (HttpContext ctx, Db db, int workCenterId) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("select a.id, a.code, a.name from work_center_assets x join fixed_assets a on a.id = x.asset_id join work_centers w on w.id = x.work_center_id where w.id = @workCenterId and w.company_id = @c order by a.code", new { workCenterId, c = ctx.CompanyId() }));
        }).RequirePerm(Perm.VoucherView);

        // Đã làm = đạt + hỏng + cần làm lại của lần làm đầu (không tính báo cáo làm lại; dòng điều chỉnh do kiểm cộng lại bằng 0). Hỏng gồm cả hỏng khi làm lại.
        g.MapGet("/report", async (HttpContext ctx, Db db, DateTime from, DateTime to, string? by, int? itemId, int? workCenterId) =>
        {
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            var (code, name) = (by ?? "operation") switch
            {
                "operation" => ("p.name", "p.name"), "center" => ("w.code", "w.name"), "asset" => ("coalesce(a.code, '')", "coalesce(a.name, 'Chưa ghi máy')"), "item" => ("i.code", "i.name"),
                "month" => ("to_char(r.report_date, 'YYYY-MM')", "to_char(r.report_date, 'MM/YYYY')"), "worker" => ("coalesce(r.worker, '')", "coalesce(r.worker, 'Chưa ghi người làm')"), "order" => ("o.code", "o.code"),
                "reason" => ("", ""), _ => throw new ErpException("Cách gộp không hợp lệ."),
            };
            var args = new { companyId = ctx.CompanyId(), from = from.Date, to = to.Date, itemId, workCenterId };
            const string joins = """
                from production_operation_reports r join production_orders o on o.id = r.order_id join production_order_operations p on p.id = r.operation_id join work_centers w on w.id = p.work_center_id
                join production_order_lines l on l.id = p.line_id join items i on i.id = l.item_id left join fixed_assets a on a.id = r.asset_id
                """;
            const string where = "where o.company_id = @companyId and r.report_date between @from::date and @to::date and (@itemId::int is null or l.item_id = @itemId) and (@workCenterId::int is null or p.work_center_id = @workCenterId)";
            const string sums = "coalesce(sum(r.good_qty + r.scrap_qty + r.rework_qty) filter (where r.rework_for_id is null), 0), coalesce(sum(r.scrap_qty), 0), coalesce(sum(r.rework_qty), 0)";
            await using var conn = await db.OpenAsync();
            var all = await conn.QuerySingleAsync<(decimal Done, decimal Scrap, decimal Rework)>($"select {sums} {joins} {where}", args);
            object Row(string c, string n, decimal done, decimal scrap, decimal rework) => new
            {
                key = c == "" ? n : c, code = c, name = n, done, scrap, rework, scrap_rate = ProductionQuality.Rate(scrap, done), rework_rate = ProductionQuality.Rate(rework, done),
            };
            if (by == "reason")
            {
                var rows = (await conn.QueryAsync<(string Code, string Name, decimal Scrap, decimal Rework)>($"""
                    select dr.code, dr.name, coalesce(sum(d.quantity) filter (where d.kind = 'scrap'), 0), coalesce(sum(d.quantity) filter (where d.kind = 'rework'), 0)
                    {joins} join production_report_defects d on d.report_id = r.id join defect_reasons dr on dr.id = d.reason_id {where} group by dr.code, dr.name order by sum(d.quantity) desc, dr.code
                    """, args)).ToList();
                var (s, w) = (all.Scrap - rows.Sum(r => r.Scrap), all.Rework - rows.Sum(r => r.Rework));
                if (s > 0 || w > 0) rows.Add(("", "Chưa ghi lý do", s, w));
                return Results.Ok(new { total = Row("", "Tổng", all.Done, all.Scrap, all.Rework), rows = rows.Select(r => Row(r.Code, r.Name, all.Done, r.Scrap, r.Rework)) });
            }
            var list = await conn.QueryAsync<(string Code, string Name, decimal Done, decimal Scrap, decimal Rework)>($"select {code}, {name}, {sums} {joins} {where} group by 1, 2 order by {(by == "month" ? "1" : "4 desc, 1")}", args);
            return Results.Ok(new { total = Row("", "Tổng", all.Done, all.Scrap, all.Rework), rows = list.Where(r => r.Done != 0 || r.Scrap != 0 || r.Rework != 0).Select(r => Row(r.Code, r.Name, r.Done, r.Scrap, r.Rework)) });
        }).RequirePerm(Perm.VoucherView);

        // Tốn cho làm lại: giờ của báo cáo làm lại và của lệnh làm lại theo đơn giá giờ trung tâm; vật tư thêm xuất cho lệnh làm lại (không gồm giá trị hàng lỗi đưa vào).
        g.MapGet("/rework", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                with x as (
                    select r.order_id, r.good_qty, r.scrap_qty, r.machine_hours, r.labor_hours, r.labor_hours * w.labor_rate + r.machine_hours * (w.machine_rate + w.overhead_rate) as cost, 0::numeric as material
                    from production_operation_reports r join production_orders o on o.id = r.order_id join production_order_operations p on p.id = r.operation_id join work_centers w on w.id = p.work_center_id
                    where o.company_id = @companyId and r.report_date between @from::date and @to::date and (r.rework_for_id is not null or o.is_rework)
                    union all
                    select v.production_order_id, 0, 0, 0, 0, 0, sum(e.value_out - e.value_in) from vouchers v join production_orders o on o.id = v.production_order_id join trade_lines t on t.voucher_id = v.id join stock_entries e on e.trade_line_id = t.id
                    where o.company_id = @companyId and o.is_rework and v.status = 'posted' and v.voucher_type = 'XK' and v.posting_date between @from::date and @to::date
                      and not exists(select 1 from production_order_lines l where l.order_id = o.id and l.item_id = t.item_id) group by v.production_order_id)
                select o.id as order_id, o.code as order_code, o.is_rework, src.code as source_code, (select string_agg(distinct i.code, ', ') from production_order_lines l join items i on i.id = l.item_id where l.order_id = o.id) as items,
                       case when o.is_rework then coalesce((select sum(c.quantity) from production_completions c where c.order_id = o.id and c.completion_date between @from::date and @to::date), 0) else sum(x.good_qty) end as good,
                       sum(x.scrap_qty) as scrap, sum(x.machine_hours) as machine_hours, sum(x.labor_hours) as labor_hours, round(sum(x.cost), 0) as hour_cost, round(sum(x.material), 0) as material_cost, round(sum(x.cost + x.material), 0) as total
                from x join production_orders o on o.id = x.order_id left join production_orders src on src.id = o.rework_of_id group by o.id, src.code order by total desc, o.code
                """, new { companyId = ctx.CompanyId(), from = from.Date, to = to.Date }));
        }).RequirePerm(Perm.VoucherView);
    }
}
