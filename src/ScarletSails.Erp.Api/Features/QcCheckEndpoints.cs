using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record QcCheckDefectInput(string? Kind, int ReasonId, decimal Quantity);
/// <param name="Scrap">Kiểm công đoạn: phần loại bỏ; <paramref name="Rework"/> phần làm lại.</param>
/// <param name="Rejected">Kiểm trước khi giao: phần không đạt.</param>
public sealed record QcCheckDecisionInput(decimal Accepted, decimal Scrap, decimal Rework, decimal Rejected, DateTime DecidedDate, string? Reason, List<QcCheckDefectInput>? Defects);

/// <summary>Phiếu kiểm tại công đoạn và trước khi giao (272): ghi kết quả, kết luận, huỷ kết luận, kiểm lại phần không đạt.</summary>
public static class QcCheckEndpoints
{
    private sealed record Row(int Id, string No, string Kind, DateTime Date, int ItemId, decimal Quantity, int? OrderId, int? OperationId, int? ReportId, long? VoucherId, int? TollOrderId, string Status,
        decimal? Rejected, string? OrderStatus, string? VoucherStatus);

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static async Task<Row> LoadAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int id)
    {
        await conn.ExecuteAsync("select 1 from qc_checks where id = @id and company_id = @companyId for update", new { id, companyId }, tx);
        return await conn.QuerySingleOrDefaultAsync<Row>("""
            select c.id as "Id", c.check_no as "No", c.kind as "Kind", c.check_date::timestamp as "Date", c.item_id as "ItemId", c.quantity as "Quantity", c.order_id as "OrderId", c.operation_id as "OperationId",
                   c.report_id as "ReportId", c.voucher_id as "VoucherId", c.toll_order_id as "TollOrderId", c.status as "Status", c.rejected_qty as "Rejected", o.status as "OrderStatus", v.status as "VoucherStatus"
            from qc_checks c left join production_orders o on o.id = c.order_id left join vouchers v on v.id = c.voucher_id where c.id = @id and c.company_id = @companyId
            """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy phiếu kiểm.", 404);
    }

    private static Task<int> LineAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Row c) => conn.ExecuteScalarAsync<int>("select line_id from production_order_operations where id = @OperationId", new { c.OperationId }, tx);

    private const string ListSql = """
        select c.id, c.check_no, c.kind, c.check_date, c.item_id, i.code as item_code, i.name as item_name, i.unit, c.quantity, c.status, c.order_id, o.code as order_code, p.seq, p.name as operation_name, w.code as work_center_code,
               r.worker, c.voucher_id, v.voucher_type, v.voucher_no, v.status as voucher_status, c.toll_order_id, t.order_no as toll_order_no, coalesce(pv.code, pt.code) as partner_code, coalesce(pv.name, pt.name) as partner_name,
               c.recheck_of_id, rc.check_no as recheck_of_no, pl.code as plan_code, c.sample_qty, c.aql, c.sample_letter, c.severity, c.ac, c.re, c.full_inspection, c.defectives, c.nonconformities, c.inspected_units, coalesce(pl.count_defects, false) as count_defects, pl.defect_unit, c.inspector, c.inspected_date, c.result_note, c.accepted_qty, c.scrap_qty, c.rework_qty, c.rejected_qty, c.reject_reason, c.decided_date,
               du.full_name as decided_by_name, (current_date - c.check_date) as age_days,
               (select count(*) from qc_check_results x where x.check_id = c.id)::int as criteria_count, (select count(*) from qc_check_results x where x.check_id = c.id and x.passed is not null)::int as recorded_count,
               (select count(*) from qc_check_results x where x.check_id = c.id and not x.passed)::int as failed_count, (select string_agg(n.ncr_no, ', ') from ncrs n where n.qc_check_id = c.id) as ncr_no,
               exists(select 1 from qc_checks y where y.recheck_of_id = c.id) as rechecked
        from qc_checks c join items i on i.id = c.item_id left join production_orders o on o.id = c.order_id left join production_order_operations p on p.id = c.operation_id left join work_centers w on w.id = p.work_center_id
        left join production_operation_reports r on r.id = c.report_id left join vouchers v on v.id = c.voucher_id left join partners pv on pv.id = v.partner_id left join toll_orders t on t.id = c.toll_order_id
        left join partners pt on pt.id = t.partner_id left join qc_checks rc on rc.id = c.recheck_of_id left join qc_plans pl on pl.id = c.plan_id left join users du on du.id = c.decided_by
        """;

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/qc/checks").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db, string? status, string? kind, DateTime? from, DateTime? to) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync($"""
                {ListSql} where c.company_id = @companyId and (@status::text is null or c.status = @status) and (@kind::text is null or c.kind = @kind)
                  and (@from::date is null or c.check_date >= @from::date) and (@to::date is null or c.check_date <= @to::date) order by c.check_date desc, c.id desc limit 5000
                """, new { companyId = ctx.CompanyId(), status = status is "pending" or "done" ? status : null, kind = kind is "op" or "delivery" ? kind : null, from, to }));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var head = await conn.QuerySingleOrDefaultAsync($"{ListSql} where c.id = @id and c.company_id = @companyId", new { id, companyId = ctx.CompanyId() }) ?? throw new ErpException("Không tìm thấy phiếu kiểm.", 404);
            var results = await conn.QueryAsync("select r.seq, r.name, r.kind, r.unit, r.min_value, r.max_value, r.method, r.measured, r.passed, r.note, r.subgroup_size, (select array_agg(v.value order by v.idx) from qc_check_values v where v.check_id = r.check_id and v.seq = r.seq) as \"values\" from qc_check_results r where r.check_id = @id order by r.seq", new { id });
            var defects = await conn.QueryAsync("""
                select d.kind, d.reason_id, r.code, r.name, d.quantity from production_report_defects d join production_operation_reports x on x.id = d.report_id join defect_reasons r on r.id = d.reason_id where x.qc_check_id = @id order by d.kind, r.code
                """, new { id });
            return Results.Ok(new { check = head, results, defects, defect_counts = await QcEndpoints.DefectCountsAsync(conn, "check_id", id) });
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("/{id:int}/results", async (HttpContext ctx, Db db, int id, QcResultsInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var c = await LoadAsync(conn, tx, companyId, id);
            if (c.Status != "pending") throw new ErpException("Phiếu đã kết luận. Huỷ kết luận trước khi sửa kết quả.", 409);
            if (i.SampleQty is decimal sq && (sq < 0 || decimal.Round(sq, 3) != sq || sq > c.Quantity)) throw new ErpException("Cỡ mẫu từ 0 đến số đưa kiểm, tối đa 3 số lẻ.");
            if (Clean(i.Inspector) is { Length: > 150 }) throw new ErpException("Người kiểm tối đa 150 ký tự.");
            if (i.InspectedDate is DateTime d && d.Date < c.Date) throw new ErpException("Ngày kiểm trước ngày đưa kiểm.");
            var crit = (await conn.QueryAsync<QcEndpoints.QcResultRow>("select seq, name, kind, min_value as min, max_value as max, subgroup_size from qc_check_results where check_id = @id", new { id }, tx)).ToDictionary(x => x.Seq);
            foreach (var r in i.Results ?? [])
            {
                if (!crit.TryGetValue(r.Seq, out var x)) throw new ErpException($"Chỉ tiêu số {r.Seq} không có trên phiếu.");
                await QcEndpoints.SaveResultAsync(conn, tx, "qc_check_results", "qc_check_values", "check_id", id, x,
                    x.Kind == "measure" ? r with { Passed = null } : r with { Measured = null, Values = null });
            }
            await conn.ExecuteAsync("update qc_checks set sample_qty = @SampleQty, inspector = @who, inspected_date = @InspectedDate::date, result_note = @note, defectives = @Defectives, updated_by = @u, updated_at = now() where id = @id",
                new { id, i.SampleQty, who = Clean(i.Inspector), i.InspectedDate, note = Clean(i.ResultNote), i.Defectives, u = ctx.UserId() }, tx);
            await QcEndpoints.CheckDefectivesAsync(conn, tx, "qc_checks", id);
            await QcEndpoints.SaveDefectCountsAsync(conn, tx, companyId, "qc_checks", id, i);
            var signals = await SpcSignals.EvaluateAsync(conn, tx, companyId, "check", id);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "qc_checks", id, $"{c.No}: ghi kết quả kiểm");
            await tx.CommitAsync();
            return Results.Ok(new { spc_signals = signals });
        }).RequirePerm(Perm.QcEdit);

        g.MapPost("/{id:int}/decide", async (HttpContext ctx, Db db, int id, QcCheckDecisionInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var c = await LoadAsync(conn, tx, companyId, id);
            if (c.Status != "pending") throw new ErpException("Phiếu đã kết luận.", 409);
            await QcSampling.EnsureDecisionAsync(conn, tx, "qc_checks", id, i.Accepted);
            var op = c.Kind == "op";
            var (scrap, rework) = op ? (i.Scrap, i.Rework) : (0, 0);
            var rejected = op ? scrap + rework : i.Rejected;
            var date = i.DecidedDate.Date;
            if (date > DateTime.Today) throw new ErpException("Ngày kết luận không được sau hôm nay.");
            var defects = (i.Defects ?? []).Select(d => (Kind: d.Kind ?? "", d.ReasonId, d.Quantity)).ToList();
            var results = (await conn.QueryAsync<bool?>("select passed from qc_check_results where check_id = @id", new { id }, tx)).ToList();
            ProductionQuality.ValidateDecision(op, c.Quantity, i.Accepted, scrap, rework, rejected, c.Date, date, results, Clean(i.Reason) is not null || defects.Count > 0);
            if (op && rejected > 0 && c.OrderStatus != "open") throw new ErpException("Lệnh sản xuất không còn đang thực hiện. Mở lại lệnh rồi kết luận phần không đạt.", 409);
            await conn.ExecuteAsync("""
                update qc_checks set status = 'done', accepted_qty = @Accepted, scrap_qty = @scrap, rework_qty = @rework, rejected_qty = @rejected, reject_reason = @reason, decided_date = @date::date, decided_by = @userId, decided_at = now() where id = @id
                """, new { id, i.Accepted, scrap, rework, rejected, reason = rejected > 0 ? Clean(i.Reason) : null, date, userId }, tx);
            if (op)
            {
                if (rejected > 0)
                {
                    // Chuyển phần không đạt từ "đạt" sang hỏng, chờ làm lại bằng một dòng điều chỉnh của công đoạn.
                    var rid = await conn.ExecuteScalarAsync<int>("""
                        insert into production_operation_reports(order_id, operation_id, report_date, good_qty, scrap_qty, rework_qty, asset_id, worker, note, qc_check_id, created_by)
                        select @OrderId, @OperationId, @date::date, -@rejected, @scrap, @rework, r.asset_id, r.worker, @note, @id, @userId from production_operation_reports r where r.id = @ReportId returning id
                        """, new { c.OrderId, c.OperationId, date, rejected, scrap, rework, note = $"Kết luận kiểm {c.No}", id, userId, c.ReportId }, tx);
                    await QcCheckStore.SaveDefectsAsync(conn, tx, companyId, rid, scrap, rework, defects);
                    await SpcSignals.EvaluateDayAsync(conn, tx, companyId, c.OperationId!.Value, date);
                }
                await QcCheckStore.EnsureProgressAsync(conn, tx, await LineAsync(conn, tx, c));
            }
            await Audit.WriteAsync(conn, tx, companyId, userId, "decide", "qc_checks", id, $"{c.No}: đạt {i.Accepted:0.###}, không đạt {rejected:0.###}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.QcApprove);

        g.MapPost("/{id:int}/undecide", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var c = await LoadAsync(conn, tx, companyId, id);
            if (c.Status != "done") throw new ErpException("Phiếu chưa kết luận.", 409);
            if (c.VoucherStatus == "posted") throw new ErpException("Phiếu giao đã ghi sổ theo kết luận này. Bỏ ghi sổ phiếu giao trước.", 409);
            if (await conn.ExecuteScalarAsync<string?>("select check_no from qc_checks where recheck_of_id = @id limit 1", new { id }, tx) is { } again) throw new ErpException($"Phần không đạt đã kiểm lại ở phiếu {again}. Xoá hoặc huỷ phiếu đó trước.", 409);
            // Dòng điều chỉnh bị xoá đổi tỷ lệ hỏng của ngày kết luận ở trung tâm (295).
            var adjusted = (await conn.QueryAsync<(int OperationId, DateTime Date)>("select operation_id, report_date::timestamp from production_operation_reports where qc_check_id = @id", new { id }, tx)).ToList();
            await conn.ExecuteAsync("""
                delete from production_operation_reports where qc_check_id = @id;
                update qc_checks set status = 'pending', accepted_qty = null, scrap_qty = null, rework_qty = null, rejected_qty = null, reject_reason = null, decided_date = null, decided_by = null, decided_at = null, updated_by = @u, updated_at = now() where id = @id
                """, new { id, u = ctx.UserId() }, tx);
            if (c.Kind == "op") await QcCheckStore.EnsureProgressAsync(conn, tx, await LineAsync(conn, tx, c));
            foreach (var a in adjusted) await SpcSignals.EvaluateDayAsync(conn, tx, companyId, a.OperationId, a.Date);
            if (c.TollOrderId is int t) await QcCheckStore.SyncTollAsync(conn, tx, t);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "undecide", "qc_checks", id, $"{c.No}: huỷ kết luận");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.QcApprove);

        // Kiểm lại phần không đạt của phiếu kiểm trước khi giao, sau khi đã sửa hoặc thay hàng.
        g.MapPost("/{id:int}/recheck", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var c = await LoadAsync(conn, tx, companyId, id);
            if (c.Kind != "delivery" || c.Status != "done" || c.Rejected is not > 0) throw new ErpException("Chỉ kiểm lại phần không đạt của phiếu kiểm trước khi giao.");
            if (await conn.ExecuteScalarAsync<string?>("select check_no from qc_checks where recheck_of_id = @id limit 1", new { id }, tx) is { } again) throw new ErpException($"Đã có phiếu kiểm lại {again}.", 409);
            var nid = await QcCheckStore.CreateAsync(conn, tx, companyId, "delivery", DateTime.Today, c.ItemId, c.Rejected!.Value, null, voucherId: c.VoucherId, tollOrderId: c.TollOrderId, recheckOf: id);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "qc_checks", nid, $"Kiểm lại phần không đạt của {c.No}");
            await tx.CommitAsync();
            return Results.Ok(new { id = nid });
        }).RequirePerm(Perm.QcEdit);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var c = await LoadAsync(conn, tx, companyId, id);
            if (c.Status != "pending" || await conn.ExecuteAsync("delete from qc_checks where id = @id and recheck_of_id is not null", new { id }, tx) == 0) throw new ErpException("Chỉ xoá được phiếu kiểm lại chưa kết luận. Phiếu khác tự mất khi xoá báo cáo công đoạn hoặc phiếu giao.", 409);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "qc_checks", id, c.No);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.QcEdit);
    }
}
