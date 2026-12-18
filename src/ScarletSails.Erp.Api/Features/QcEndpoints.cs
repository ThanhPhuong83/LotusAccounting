using System.Data;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record QcCriterionInput(string? Name, string? Kind, string? Unit, decimal? MinValue, decimal? MaxValue, string? Method, int? SubgroupSize = null);
public sealed record QcPlanInput(string? Code, string? Name, int? ItemId, int? GroupId, string? Sampling, string? Note, bool IsActive,
    List<QcCriterionInput>? Criteria, string? Usage = null, decimal? Aql = null, string? InspectionLevel = null, bool Switching = true, bool CountDefects = false, string? DefectUnit = null);
/// <param name="Values">Chỉ tiêu có cỡ nhóm con n &gt; 1: đủ n giá trị đo (hoặc để trống cả nhóm).</param>
public sealed record QcResultInput(int Seq, decimal? Measured, bool? Passed, string? Note, List<decimal>? Values = null);
/// <param name="Defectives">Kiểm theo lô lấy mẫu: số đơn vị không phù hợp tìm thấy trong mẫu.</param>
/// <param name="Nonconformities">Tổng số khuyết tật trong mẫu (294); có <paramref name="DefectCounts"/> thì tổng = cộng các dòng.</param>
/// <param name="InspectedUnits">Số đơn vị kiểm cho biểu đồ u; trống = cỡ mẫu.</param>
public sealed record QcResultsInput(decimal? SampleQty, string? Inspector, DateTime? InspectedDate, string? ResultNote, List<QcResultInput>? Results, int? Defectives = null,
    int? Nonconformities = null, decimal? InspectedUnits = null, List<QcDefectCountInput>? DefectCounts = null);
public sealed record QcDefectCountInput(int ReasonId, int Count);
public sealed record QcDecisionInput(decimal AcceptedQty, decimal RejectedQty, DateTime DecidedDate, string? RejectReason, List<long>? RejectedSerials);
/// <param name="Amount">Nhận có điều kiện: số tiền giảm giá hàng mua (trước thuế, VND) — 0 = không giảm giá.</param>
/// <param name="InvoiceSeries">Trả lại / giảm giá: ký hiệu / số / ngày hoá đơn (điều chỉnh) của nhà cung cấp nếu đã có.</param>
public sealed record QcDispositionInput(string? Kind, DateTime Date, decimal Quantity, int FromWarehouseId, int? FromBinId, int? ToWarehouseId, int? ToBinId,
    string? Account, decimal? Amount, decimal? VatRate, string? InvoiceSeries, string? InvoiceNo, DateTime? InvoiceDate, string? Reason, List<long>? Serials, ReworkOrderInput? Rework = null,
    int? ToItemId = null, List<QcCompensationInput>? Compensations = null);
/// <summary>Người bồi thường hàng hỏng: TK 1388 (phải thu khác) hoặc 334 (trừ lương), đối tượng, số tiền.</summary>
public sealed record QcCompensationInput(string? Account, int? PartnerId, decimal Amount, string? Note);
public sealed record NcrCompensationInput(DateTime Date, decimal? Amount, List<QcCompensationInput>? Lines);

/// <summary>
/// Kiểm tra chất lượng khi nhập (158): kế hoạch kiểm theo mặt hàng / nhóm hàng, phiếu kiểm tra (lập tự động khi ghi sổ phiếu nhập của mặt hàng phải kiểm),
/// ghi kết quả từng chỉ tiêu, kết luận số đạt / không đạt (giải phóng phần đạt), xử lý hàng không đạt thành chứng từ (trả NCC — TM, nhận có điều kiện kèm
/// giảm giá hàng mua — CP, xuất huỷ — XK, chuyển kho hàng lỗi — CK), huỷ xử lý / huỷ kết luận; tồn chờ kiểm / không đạt; tỷ lệ không đạt theo NCC.
/// </summary>
public static class QcEndpoints
{
    internal sealed record InspRow(int Id, string InspNo, long? VoucherId, int LineNo, int ItemId, string ItemCode, string ItemName, string Unit,
        bool TrackSerial, string CostMethod, int WarehouseId, int? BinId, DateTime ReceiptDate, decimal Quantity, string Source, int? PartnerId,
        string Status, decimal? AcceptedQty, decimal? RejectedQty, DateTime? DecidedDate, bool TrackLot = false);

    private sealed record DispRow(int Id, string Kind, DateTime DispDate, decimal Quantity, int FromWarehouseId, int? FromBinId, int? ToWarehouseId, int? ToBinId,
        long? VoucherId);

    private sealed record ReceiptLine(long LineId, long VoucherId, string VoucherType, string VoucherNo, int? PartnerId, string Currency, decimal ExchangeRate,
        string? HeaderAccount, decimal UnitPrice, decimal DiscountRate, decimal? VatRate, int? JobId, decimal Quantity, decimal Amount, decimal DiscountAmount)
    {
        /// <summary>Đơn giá trả lại: dòng chiết khấu theo tỷ lệ giữ đơn giá + tỷ lệ; chiết khấu ghi bằng tiền → đơn giá sau chiết khấu.</summary>
        public (decimal Price, decimal? Rate) ReturnPrice => DiscountRate == 0 && DiscountAmount != 0 && Quantity > 0
            ? (Math.Round((Amount - DiscountAmount) / Quantity, 2), null)
            : (UnitPrice, DiscountRate == 0 ? null : DiscountRate);
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private const string InspSelect = """
        select q.id as "Id", q.insp_no as "InspNo", q.voucher_id as "VoucherId", q.line_no as "LineNo", q.item_id as "ItemId", i.code as "ItemCode",
               i.name as "ItemName", i.unit as "Unit", i.track_serial as "TrackSerial", i.cost_method as "CostMethod", q.warehouse_id as "WarehouseId",
               q.bin_id as "BinId", q.receipt_date::timestamp as "ReceiptDate", q.quantity as "Quantity", q.source as "Source", q.partner_id as "PartnerId",
               q.status as "Status", q.accepted_qty as "AcceptedQty", q.rejected_qty as "RejectedQty", q.decided_date::timestamp as "DecidedDate",
               i.track_lot as "TrackLot"
        from qc_inspections q join items i on i.id = q.item_id
        """;

    internal static async Task<InspRow> LoadAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int id, bool forUpdate = false)
    {
        var r = await conn.QuerySingleOrDefaultAsync<InspRow>($"{InspSelect} where q.id = @id and q.company_id = @companyId{(forUpdate ? " for update of q" : "")}",
            new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy phiếu kiểm tra.", 404);
        if (r.VoucherId is null) throw new ErpException("Phiếu kiểm tra đang được gắn lại vào phiếu nhập thành phẩm — thử lại sau.", 409);
        return r;
    }

    private static async Task<List<(DispRow Row, QcMove Move)>> MovesAsync(IDbConnection conn, IDbTransaction? tx, int inspectionId)
    {
        var rows = (await conn.QueryAsync<DispRow>("""
            select id as "Id", kind as "Kind", disp_date::timestamp as "DispDate", quantity as "Quantity", from_warehouse_id as "FromWarehouseId",
                   from_bin_id as "FromBinId", to_warehouse_id as "ToWarehouseId", to_bin_id as "ToBinId", voucher_id as "VoucherId"
            from qc_dispositions where inspection_id = @inspectionId order by disp_date, id
            """, new { inspectionId }, tx)).ToList();
        var ids = rows.Select(r => r.Id).ToArray();
        var serials = (await conn.QueryAsync<(int D, long S)>("select disposition_id, serial_id from qc_disposition_serials where disposition_id = any(@ids)",
            new { ids }, tx)).ToLookup(x => x.D, x => x.S);
        return rows.Select(r => (r, new QcMove(r.Kind, r.Quantity, r.FromWarehouseId, r.FromBinId, r.ToWarehouseId, r.ToBinId, serials[r.Id].ToList()))).ToList();
    }

    private static async Task<List<long>> RejectedSerialsAsync(IDbConnection conn, IDbTransaction? tx, int inspectionId)
        => (await conn.QueryAsync<long>("select serial_id from qc_rejected_serials where inspection_id = @inspectionId", new { inspectionId }, tx)).ToList();

    private static Task<ReceiptLine> ReceiptLineAsync(IDbConnection conn, IDbTransaction? tx, InspRow q)
        => conn.QuerySingleAsync<ReceiptLine>("""
            select t.id as "LineId", v.id as "VoucherId", v.voucher_type as "VoucherType", v.voucher_no as "VoucherNo", v.partner_id as "PartnerId",
                   trim(v.currency) as "Currency", v.exchange_rate as "ExchangeRate", v.header_account as "HeaderAccount", t.unit_price as "UnitPrice",
                   coalesce(t.discount_rate, 0) as "DiscountRate", t.vat_rate as "VatRate", t.job_id as "JobId", t.quantity as "Quantity",
                   coalesce(t.amount, 0) as "Amount", coalesce(t.discount_amount, 0) as "DiscountAmount"
            from trade_lines t join vouchers v on v.id = t.voucher_id where t.voucher_id = @VoucherId and t.line_no = @LineNo
            """, new { q.VoucherId, q.LineNo }, tx);

    /// <summary>Kiểm lại sau khi hàng khoá tăng (huỷ kết luận, huỷ xử lý): tồn dùng được ở các kho liên quan, tồn lô đích danh, serial.</summary>
    private static async Task RecheckAsync(IDbConnection conn, IDbTransaction tx, int companyId, InspRow q, IEnumerable<int> warehouses)
    {
        await TradeService.EnsureNoNegativeStock(conn, tx, companyId, warehouses.Distinct().Select(w => (q.ItemId, w)));
        var line = await conn.ExecuteScalarAsync<long?>("select id from trade_lines where voucher_id = @VoucherId and line_no = @LineNo", new { q.VoucherId, q.LineNo }, tx);
        if (line is long lid) await TradeService.EnsureLotBalances(conn, tx, companyId, ([lid], []));
        await QcStore.EnsureSerialsAsync(conn, tx, await QcStore.LineSerialsAsync(conn, tx, q.Id));
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/qc").RequireAuthorization().CompanyScope();

        // ------------------------------------------------------------------ kế hoạch kiểm

        g.MapGet("/plans", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select p.id, p.code, p.name, p.item_id, i.code as item_code, i.name as item_name, p.group_id, gr.code as group_code, gr.name as group_name,
                       p.sampling, p.note, p.is_active, p.usage, (select count(*) from qc_plan_criteria c where c.plan_id = p.id)::int as criteria_count,
                       ((select count(*) from qc_inspections q where q.plan_id = p.id) + (select count(*) from qc_checks q where q.plan_id = p.id))::int as used_count
                from qc_plans p left join items i on i.id = p.item_id left join item_groups gr on gr.id = p.group_id
                where p.company_id = @companyId order by p.code
                """, new { companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.VoucherView);

        QcSampling.Map(g);
        SpcEndpoints.Map(g);
        SpcSignals.Map(g);
        StationSamples.Map(g);

        g.MapGet("/plans/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var head = await conn.QuerySingleOrDefaultAsync("""
                select id, code, name, item_id, group_id, sampling, note, is_active, usage, aql, inspection_level, switching, count_defects, defect_unit from qc_plans where id = @id and company_id = @companyId
                """, new { id, companyId = ctx.CompanyId() }) ?? throw new ErpException("Không tìm thấy kế hoạch kiểm.", 404);
            var criteria = await conn.QueryAsync("""
                select seq, name, kind, unit, min_value, max_value, method, subgroup_size from qc_plan_criteria where plan_id = @id order by seq
                """, new { id });
            return Results.Ok(new { plan = head, criteria });
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/plans", async (HttpContext ctx, Db db, QcPlanInput i) => Results.Ok(new { id = await SavePlanAsync(db, ctx.CompanyId(), ctx.UserId(), null, i) }))
            .RequirePerm(Perm.QcEdit);
        g.MapPut("/plans/{id:int}", async (HttpContext ctx, Db db, int id, QcPlanInput i) => Results.Ok(new { id = await SavePlanAsync(db, ctx.CompanyId(), ctx.UserId(), id, i) }))
            .RequirePerm(Perm.QcEdit);

        g.MapDelete("/plans/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var code = await conn.ExecuteScalarAsync<string?>("delete from qc_plans where id = @id and company_id = @companyId returning code", new { id, companyId }, tx)
                       ?? throw new ErpException("Không tìm thấy kế hoạch kiểm.", 404);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "qc_plan", id, code);
            await tx.CommitAsync();
            return Results.NoContent();
        }).RequirePerm(Perm.QcEdit);

        // ------------------------------------------------------------------ phiếu kiểm tra

        // status: pending = chờ kiểm; done = đã kết luận; open = còn hàng không đạt chưa xử lý; all.
        g.MapGet("/inspections", async (HttpContext ctx, Db db, string? status, DateTime? from, DateTime? to, int? itemId, int? partnerId) =>
        {
            var st = status ?? "pending";
            if (st is not ("pending" or "done" or "open" or "all")) throw new ErpException("Trạng thái lọc không hợp lệ.");
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync("""
                select x.* from (
                    select q.id, q.insp_no, q.status, q.source, q.receipt_date::timestamp as receipt_date, v.id as voucher_id, v.voucher_type, v.voucher_no,
                           q.line_no, q.item_id, i.code as item_code, i.name as item_name, i.unit, w.code as warehouse_code, b.code as bin_code, q.quantity,
                           q.accepted_qty, q.rejected_qty, q.decided_date::timestamp as decided_date, p.code as partner_code, p.name as partner_name,
                           pl.code as plan_code, q.inspector,
                           (select count(*) from qc_inspection_results r where r.inspection_id = q.id)::int as criteria_count,
                           (select count(*) from qc_inspection_results r where r.inspection_id = q.id
                              and (r.passed is not null or r.measured is not null))::int as recorded_count,
                           (select count(*) from qc_inspection_results r where r.inspection_id = q.id
                              and (r.passed = false or (r.kind = 'measure' and r.measured is not null
                                   and ((r.min_value is not null and r.measured < r.min_value) or (r.max_value is not null and r.measured > r.max_value)))))::int as failed_count,
                           coalesce((select sum(h.qty) from qc_hold_moves h where h.inspection_id = q.id and h.stage = 'rejected'), 0) as rejected_open,
                           (current_date - q.receipt_date) as age_days
                    from qc_inspections q join items i on i.id = q.item_id join warehouses w on w.id = q.warehouse_id
                    join vouchers v on v.id = q.voucher_id
                    left join warehouse_bins b on b.id = q.bin_id left join partners p on p.id = q.partner_id left join qc_plans pl on pl.id = q.plan_id
                    where q.company_id = @companyId
                      and (@from::date is null or q.receipt_date >= @from::date) and (@to::date is null or q.receipt_date <= @to::date)
                      and (@itemId::int is null or q.item_id = @itemId) and (@partnerId::int is null or q.partner_id = @partnerId)
                ) x
                where @st = 'all' or (@st = 'pending' and x.status = 'pending') or (@st = 'done' and x.status = 'done') or (@st = 'open' and x.rejected_open > 0)
                order by x.receipt_date desc, x.insp_no desc
                limit 5000
                """, new { companyId = ctx.CompanyId(), st, from, to, itemId, partnerId });
            return Results.Ok(rows);
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/inspections/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var q = await LoadAsync(conn, null, companyId, id);
            var head = await conn.QuerySingleAsync("""
                select q.id, q.insp_no, q.status, q.source, q.receipt_date::timestamp as receipt_date, q.voucher_id, v.voucher_type, v.voucher_no, q.line_no,
                       q.item_id, i.code as item_code, i.name as item_name, i.unit, i.track_serial, i.cost_method, q.warehouse_id, w.code as warehouse_code,
                       w.name as warehouse_name, q.bin_id, b.code as bin_code, q.quantity, t.lot_no, t.expiry_date::timestamp as expiry_date,
                       q.partner_id, p.code as partner_code, p.name as partner_name, q.plan_id, pl.code as plan_code, pl.name as plan_name, pl.sampling,
                       q.sample_qty, q.aql, q.sample_letter, q.severity, q.ac, q.re, q.full_inspection, q.defectives, q.nonconformities, q.inspected_units, coalesce(pl.count_defects, false) as count_defects, pl.defect_unit, q.inspector, q.inspected_date::timestamp as inspected_date, q.result_note, q.accepted_qty, q.rejected_qty, q.reject_reason,
                       q.decided_date::timestamp as decided_date, du.full_name as decided_by, q.decided_at, uu.full_name as updated_by, q.updated_at,
                       case when t.quantity > 0 then round(coalesce((select sum(e.value_in) from stock_entries e where e.trade_line_id = t.id), 0) / t.quantity, 2) end as unit_cost
                from qc_inspections q join items i on i.id = q.item_id join warehouses w on w.id = q.warehouse_id join vouchers v on v.id = q.voucher_id
                join trade_lines t on t.voucher_id = q.voucher_id and t.line_no = q.line_no
                left join warehouse_bins b on b.id = q.bin_id left join partners p on p.id = q.partner_id left join qc_plans pl on pl.id = q.plan_id
                left join users du on du.id = q.decided_by left join users uu on uu.id = q.updated_by
                where q.id = @id
                """, new { id });
            var results = await conn.QueryAsync("""
                select r.seq, r.name, r.kind, r.unit, r.min_value, r.max_value, r.method, r.measured, r.passed, r.note, r.subgroup_size,
                       (select array_agg(v.value order by v.idx) from qc_inspection_values v where v.inspection_id = r.inspection_id and v.seq = r.seq) as "values"
                from qc_inspection_results r where r.inspection_id = @id order by r.seq
                """, new { id });
            var defectCounts = await DefectCountsAsync(conn, "inspection_id", id);
            var lineSerials = await conn.QueryAsync("""
                select s.id, s.serial_no, exists(select 1 from qc_rejected_serials r where r.inspection_id = @id and r.serial_id = s.id) as rejected
                from qc_inspections q join trade_lines t on t.voucher_id = q.voucher_id and t.line_no = q.line_no
                join trade_line_serials m on m.trade_line_id = t.id join serials s on s.id = m.serial_id
                where q.id = @id order by s.serial_no
                """, new { id });
            var moves = await MovesAsync(conn, null, id);
            var dispositions = await conn.QueryAsync("""
                select d.id, d.kind, d.disp_date::timestamp as disp_date, d.quantity, fw.code as from_warehouse_code, fb.code as from_bin_code,
                       tw.code as to_warehouse_code, tb.code as to_bin_code, d.account, d.amount, d.vat_rate, d.voucher_id, v.voucher_type, v.voucher_no, d.reason, d.production_order_id, (select o.code from production_orders o where o.id = d.production_order_id) as production_order_code,
                       u.full_name as created_by, d.created_at, d.to_item_id, ti.code as to_item_code, ti.name as to_item_name,
                       d.assembly_order_id, ao.order_no as assembly_order_no, d.compensation_voucher_id, cv.voucher_no as compensation_voucher_no,
                       (select sum(l.amount) from voucher_lines l where l.voucher_id = d.compensation_voucher_id) as compensation_amount,
                       (select string_agg(s.serial_no, ', ' order by s.serial_no) from qc_disposition_serials ds join serials s on s.id = ds.serial_id
                        where ds.disposition_id = d.id) as serials
                from qc_dispositions d join warehouses fw on fw.id = d.from_warehouse_id left join warehouse_bins fb on fb.id = d.from_bin_id
                left join warehouses tw on tw.id = d.to_warehouse_id left join warehouse_bins tb on tb.id = d.to_bin_id
                left join vouchers v on v.id = d.voucher_id left join users u on u.id = d.created_by left join items ti on ti.id = d.to_item_id
                left join assembly_orders ao on ao.id = d.assembly_order_id left join vouchers cv on cv.id = d.compensation_voucher_id
                where d.inspection_id = @id order by d.disp_date, d.id
                """, new { id });
            var locations = q.Status == "done" ? QcRules.Locations(q.WarehouseId, q.BinId, q.RejectedQty ?? 0, moves.Select(m => m.Move)) : [];
            var serialAt = q.Status == "done" && q.TrackSerial
                ? QcRules.SerialLocations(q.WarehouseId, q.BinId, await RejectedSerialsAsync(conn, null, id), moves.Select(m => m.Move)) : [];
            var whIds = locations.Select(l => l.WarehouseId).ToArray();
            var binIds = locations.Select(l => l.BinId).OfType<int>().ToArray();
            var whCodes = (await conn.QueryAsync<(int Id, string Code)>("select id, code from warehouses where id = any(@whIds)", new { whIds })).ToDictionary(x => x.Id, x => x.Code);
            var binCodes = (await conn.QueryAsync<(int Id, string Code)>("select id, code from warehouse_bins where id = any(@binIds)", new { binIds })).ToDictionary(x => x.Id, x => x.Code);
            var serialNos = (await conn.QueryAsync<(long Id, string No)>("select id, serial_no from serials where id = any(@ids)", new { ids = serialAt.Keys.ToArray() }))
                .ToDictionary(x => x.Id, x => x.No);
            var attachments = await conn.ExecuteScalarAsync<int>("select count(*)::int from attachments where qc_inspection_id = @id", new { id });
            return Results.Ok(new
            {
                inspection = head, results, defect_counts = defectCounts, line_serials = lineSerials, dispositions, attachments,
                locations = locations.Select(l => new
                {
                    warehouse_id = l.WarehouseId, warehouse_code = whCodes.GetValueOrDefault(l.WarehouseId), bin_id = l.BinId,
                    bin_code = l.BinId is int b ? binCodes.GetValueOrDefault(b) : null, quantity = l.Quantity,
                    serials = serialAt.Where(s => s.Value.WarehouseId == l.WarehouseId && s.Value.BinId == l.BinId)
                        .Select(s => new { id = s.Key, serial_no = serialNos.GetValueOrDefault(s.Key) }).OrderBy(s => s.serial_no, StringComparer.Ordinal),
                }),
                kinds = QcRules.Kinds.Where(k => QcRules.Allows(q.Source, k)).Select(k => new { kind = k, name = QcRules.KindName(k) }),
                discount_allowed = QcRules.FromSupplier(q.Source),
                source_name = QcRules.SourceName(q.Source),
            });
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("/inspections/{id:int}/results", async (HttpContext ctx, Db db, int id, QcResultsInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var q = await LoadAsync(conn, tx, companyId, id, forUpdate: true);
            if (q.Status != "pending") throw new ErpException("Phiếu đã kết luận — huỷ kết luận trước khi sửa kết quả.", 409);
            if (i.SampleQty is decimal sq && (sq < 0 || decimal.Round(sq, 3) != sq)) throw new ErpException("Cỡ mẫu không âm, tối đa 3 số lẻ.");
            if (i.SampleQty > q.Quantity) throw new ErpException("Cỡ mẫu lớn hơn số lượng nhập.");
            if (i.InspectedDate is DateTime idt && idt.Date < q.ReceiptDate) throw new ErpException("Ngày kiểm trước ngày nhập kho.");
            if (Clean(i.Inspector) is { Length: > 150 }) throw new ErpException("Người kiểm tối đa 150 ký tự.");
            var crit = (await conn.QueryAsync<QcResultRow>(
                "select seq, name, kind, min_value as min, max_value as max, subgroup_size from qc_inspection_results where inspection_id = @id", new { id }, tx)).ToDictionary(x => x.Seq);
            foreach (var r in i.Results ?? [])
            {
                if (!crit.TryGetValue(r.Seq, out var c)) throw new ErpException($"Chỉ tiêu số {r.Seq} không có trên phiếu.");
                if (c.Kind == "measure" && r.Passed is not null) throw new ErpException($"{c.Name}: chỉ tiêu định lượng — ghi giá trị đo, phần mềm tự xét đạt.");
                if (c.Kind == "check" && (r.Measured is not null || r.Values is { Count: > 0 })) throw new ErpException($"{c.Name}: chỉ tiêu định tính — chọn đạt / không đạt.");
                await SaveResultAsync(conn, tx, "qc_inspection_results", "qc_inspection_values", "inspection_id", id, c, r);
            }
            await conn.ExecuteAsync("""
                update qc_inspections set sample_qty = @SampleQty, inspector = @inspector, inspected_date = @InspectedDate::date, result_note = @note, defectives = @Defectives,
                    updated_by = @u, updated_at = now() where id = @id
                """, new { i.SampleQty, inspector = Clean(i.Inspector), i.InspectedDate, note = Clean(i.ResultNote), i.Defectives, u = ctx.UserId(), id }, tx);
            await CheckDefectivesAsync(conn, tx, "qc_inspections", id);
            await SaveDefectCountsAsync(conn, tx, companyId, "qc_inspections", id, i);
            var signals = await SpcSignals.EvaluateAsync(conn, tx, companyId, "inspection", id);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "qc_inspection", id, $"{q.InspNo}: ghi kết quả kiểm");
            await tx.CommitAsync();
            return Results.Ok(new { spc_signals = signals });
        }).RequirePerm(Perm.QcEdit);

        g.MapPost("/inspections/{id:int}/decide", async (HttpContext ctx, Db db, int id, QcDecisionInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var q = await LoadAsync(conn, tx, companyId, id, forUpdate: true);
            if (q.Status != "pending") throw new ErpException("Phiếu đã kết luận.", 409);
            var date = i.DecidedDate.Date;
            await VoucherService.EnsurePeriodOpen(conn, tx, companyId, date);
            await QcSampling.EnsureDecisionAsync(conn, tx, "qc_inspections", id, i.AcceptedQty);
            var results = (await conn.QueryAsync<bool?>("select passed from qc_inspection_results where inspection_id = @id", new { id }, tx)).ToList();
            var serials = (i.RejectedSerials ?? []).Distinct().ToList();
            if (serials.Count > 0)
            {
                var line = (await QcStore.LineSerialsAsync(conn, tx, id)).ToHashSet();
                if (serials.Any(s => !line.Contains(s))) throw new ErpException("Có serial không thuộc dòng nhập của phiếu kiểm.");
            }
            QcRules.ValidateDecision(q.Quantity, i.AcceptedQty, i.RejectedQty, q.ReceiptDate, date, i.RejectReason, results, q.TrackSerial, serials.Count);
            await conn.ExecuteAsync("""
                update qc_inspections set status = 'done', accepted_qty = @a, rejected_qty = @r, reject_reason = @reason, decided_date = @date::date,
                    decided_by = @u, decided_at = now() where id = @id
                """, new { a = i.AcceptedQty, r = i.RejectedQty, reason = i.RejectedQty > 0 ? Clean(i.RejectReason) : null, date, u = ctx.UserId(), id }, tx);
            foreach (var s in serials)
                await conn.ExecuteAsync("insert into qc_rejected_serials(inspection_id, serial_id) values (@id, @s)", new { id, s }, tx);
            await RecheckAsync(conn, tx, companyId, q, [q.WarehouseId]);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "decide", "qc_inspection", id,
                $"{q.InspNo}: đạt {FinancialReports.Fmt(i.AcceptedQty)}, không đạt {FinancialReports.Fmt(i.RejectedQty)} ngày {date:dd'/'MM'/'yyyy}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.QcApprove);

        g.MapPost("/inspections/{id:int}/undecide", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var q = await LoadAsync(conn, tx, companyId, id, forUpdate: true);
            if (q.Status != "done") throw new ErpException("Phiếu chưa kết luận.", 409);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from qc_dispositions where inspection_id = @id)", new { id }, tx))
                throw new ErpException("Đã xử lý hàng không đạt — huỷ các lần xử lý trước khi huỷ kết luận.", 409);
            await VoucherService.EnsurePeriodOpen(conn, tx, companyId, q.DecidedDate!.Value);
            await conn.ExecuteAsync("delete from qc_rejected_serials where inspection_id = @id", new { id }, tx);
            await conn.ExecuteAsync("""
                update qc_inspections set status = 'pending', accepted_qty = null, rejected_qty = null, reject_reason = null, decided_date = null,
                    decided_by = null, decided_at = null, updated_by = @u, updated_at = now() where id = @id
                """, new { u = ctx.UserId(), id }, tx);
            // Phần đạt đã giải phóng có thể đã xuất / bán: khoá lại thì tồn dùng được không được âm.
            await RecheckAsync(conn, tx, companyId, q, [q.WarehouseId]);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "undecide", "qc_inspection", id, $"{q.InspNo}: huỷ kết luận");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.QcApprove);

        g.MapPost("/inspections/{id:int}/dispositions", async (HttpContext ctx, Db db, TradeService trade, VoucherService vouchers, int id, QcDispositionInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var res = await DisposeAsync(conn, tx, trade, vouchers, companyId, ctx.UserId(), id, i);
            await tx.CommitAsync();
            return Results.Ok(res);
        }).RequirePerm(Perm.QcApprove);

        g.MapDelete("/dispositions/{did:int}", async (HttpContext ctx, Db db, int did) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await UndisposeAsync(conn, tx, companyId, ctx.UserId(), did);
            await tx.CommitAsync();
            return Results.NoContent();
        }).RequirePerm(Perm.QcApprove);

        // ------------------------------------------------------------------ báo cáo

        // Tồn đang khoá đến ngày: chờ kiểm / không đạt chưa xử lý theo mặt hàng, kho (giá trị theo đơn giá nhập của dòng nhập).
        g.MapGet("/stock", async (HttpContext ctx, Db db, DateTime? date) =>
        {
            var d = (date ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync("""
                with h as (
                    select m.inspection_id, m.item_id, m.warehouse_id, m.stage, sum(m.qty) as qty
                    from qc_hold_moves m where m.company_id = @companyId and m.d <= @d::date
                    group by m.inspection_id, m.item_id, m.warehouse_id, m.stage having sum(m.qty) <> 0
                ), c as (
                    select q.id, case when t.quantity > 0 then coalesce((select sum(e.value_in) from stock_entries e where e.trade_line_id = t.id), 0) / t.quantity else 0 end as unit_cost
                    from qc_inspections q join trade_lines t on t.voucher_id = q.voucher_id and t.line_no = q.line_no
                    where q.id in (select inspection_id from h)
                )
                select h.item_id, i.code as item_code, i.name as item_name, i.unit, h.warehouse_id, w.code as warehouse_code, w.name as warehouse_name,
                       sum(h.qty) filter (where h.stage = 'pending') as pending_qty, sum(h.qty) filter (where h.stage = 'rejected') as rejected_qty,
                       round(sum(h.qty * coalesce(c.unit_cost, 0)) filter (where h.stage = 'pending'), 0) as pending_value,
                       round(sum(h.qty * coalesce(c.unit_cost, 0)) filter (where h.stage = 'rejected'), 0) as rejected_value,
                       count(distinct h.inspection_id)::int as inspections
                from h join items i on i.id = h.item_id join warehouses w on w.id = h.warehouse_id left join c on c.id = h.inspection_id
                group by h.item_id, i.code, i.name, i.unit, h.warehouse_id, w.code, w.name
                order by i.code, w.code
                """, new { companyId = ctx.CompanyId(), d });
            return Results.Ok(new { date = d, rows });
        }).RequireAnyPerm(Perm.ReportView, Perm.VoucherView);   // thẻ của màn Kiểm tra chất lượng (quyền xem chứng từ)

        // Tỷ lệ không đạt theo nhà cung cấp (phiếu kết luận trong kỳ của hàng mua): theo số lượng và theo giá trị nhập.
        g.MapGet("/suppliers", async (HttpContext ctx, Db db, DateTime? from, DateTime? to) =>
        {
            var t = (to ?? DateTime.Today).Date;
            var f = (from ?? new DateTime(t.Year, 1, 1)).Date;
            if (f > t) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            await using var conn = await db.OpenAsync();
            var rows = await SupplierRatesAsync(conn, ctx.CompanyId(), f, t, null);
            return Results.Ok(new { from = f, to = t, rows });
        }).RequireAnyPerm(Perm.ReportView, Perm.VoucherView);
    }

    internal sealed record SupplierRate(int PartnerId, string PartnerCode, string PartnerName, int Inspections, int RejectedInspections, decimal InspectedValue,
        decimal RejectedValue)
    {
        public decimal? RejectRate => InspectedValue > 0 ? Math.Round(100 * RejectedValue / InspectedValue, 2) : null;
    }

    /// <summary>Phiếu kiểm hàng mua của nhà cung cấp kết luận trong kỳ: giá trị kiểm / không đạt theo đơn giá nhập (đánh giá nhà cung cấp — 155).</summary>
    internal static async Task<List<SupplierRate>> SupplierRatesAsync(IDbConnection conn, int companyId, DateTime from, DateTime to, int? partnerId)
        => (await conn.QueryAsync<SupplierRate>("""
            with x as (
                select q.partner_id, q.quantity, q.rejected_qty,
                       case when t.quantity > 0 then coalesce((select sum(e.value_in) from stock_entries e where e.trade_line_id = t.id), 0) / t.quantity else 0 end as unit_cost
                from qc_inspections q join trade_lines t on t.voucher_id = q.voucher_id and t.line_no = q.line_no
                where q.company_id = @companyId and q.status = 'done' and q.source in ('MH', 'NK') and q.partner_id is not null
                  and q.decided_date between @from::date and @to::date and (@partnerId::int is null or q.partner_id = @partnerId)
            )
            select x.partner_id as "PartnerId", p.code as "PartnerCode", p.name as "PartnerName", count(*)::int as "Inspections",
                   (count(*) filter (where x.rejected_qty > 0))::int as "RejectedInspections",
                   round(sum(x.quantity * x.unit_cost), 0) as "InspectedValue", round(sum(x.rejected_qty * x.unit_cost), 0) as "RejectedValue"
            from x join partners p on p.id = x.partner_id
            group by x.partner_id, p.code, p.name
            order by p.code
            """, new { companyId, from, to, partnerId })).ToList();

    /// <summary>Chỉ tiêu trên phiếu kiểm (bảng kết quả của phiếu kiểm nhập kho hoặc phiếu kiểm công đoạn / giao hàng).</summary>
    internal sealed record QcResultRow(int Seq, string Name, string Kind, decimal? Min, decimal? Max, int SubgroupSize);

    /// <summary>Ghi kết quả một chỉ tiêu: định lượng qua <see cref="QcRules.Measure"/> (n giá trị của nhóm con lưu riêng), định tính theo người kiểm chọn.</summary>
    internal static async Task SaveResultAsync(IDbConnection conn, IDbTransaction tx, string table, string valuesTable, string key, int id, QcResultRow c, QcResultInput r)
    {
        var (measured, passed, values) = c.Kind == "measure" ? QcRules.Measure(c.Name, c.SubgroupSize, c.Min, c.Max, r.Measured, r.Values) : (null, r.Passed, []);
        await conn.ExecuteAsync($"update {table} set measured = @measured, passed = @passed, note = @note where {key} = @id and seq = @Seq",
            new { measured, passed, note = Clean(r.Note), id, r.Seq }, tx);
        await conn.ExecuteAsync($"delete from {valuesTable} where {key} = @id and seq = @Seq", new { id, r.Seq }, tx);
        for (var k = 0; k < values.Count; k++)
            await conn.ExecuteAsync($"insert into {valuesTable}({key}, seq, idx, value) values (@id, @Seq, @idx, @v)", new { id, r.Seq, idx = k + 1, v = values[k] }, tx);
    }

    private static async Task<int> SavePlanAsync(Db db, int companyId, int userId, int? id, QcPlanInput i)
    {
        var usage = i.Usage ?? "receipt";
        if (usage is not ("receipt" or "operation" or "delivery")) throw new ErpException("Kế hoạch kiểm dùng khi nhập kho, tại công đoạn hoặc trước khi giao.");
        var criteria = QcRules.ValidatePlan(i.Code, i.Name, i.ItemId, i.GroupId,
            (i.Criteria ?? []).Select(c => new QcCriterion(c.Name ?? "", c.Kind ?? "", c.Unit, c.MinValue, c.MaxValue, c.Method, c.SubgroupSize ?? 1)).ToList(), usage == "operation");
        var isNew = id is null;
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        if (i.ItemId is int itemId && !await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from items where id = @itemId and company_id = @companyId and item_type <> 'service')", new { itemId, companyId }, tx))
            throw new ErpException("Mặt hàng phải là hàng tồn kho của đơn vị.");
        if (i.GroupId is int groupId && !await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from item_groups where id = @groupId and company_id = @companyId)", new { groupId, companyId }, tx))
            throw new ErpException("Nhóm hàng không thuộc đơn vị.");
        if (i.IsActive && usage != "operation" && await conn.ExecuteScalarAsync<string?>("""
                select code from qc_plans where company_id = @companyId and is_active and usage = @usage and id <> coalesce(@id, 0)
                  and (item_id = @ItemId or group_id = @GroupId) limit 1
                """, new { companyId, id, usage, i.ItemId, i.GroupId }, tx) is { } dup)
            throw new ErpException($"{(i.ItemId is null ? "Nhóm hàng" : "Mặt hàng")} này đã có kế hoạch kiểm đang dùng ({dup}) — ngừng dùng kế hoạch đó trước.");
        var code = i.Code!.Trim();
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from qc_plans where company_id = @companyId and code = @code and id <> coalesce(@id, 0))",
                new { companyId, code, id }, tx))
            throw new ErpException($"Mã kế hoạch kiểm {code} đã có.");
        // Kiểm theo lô lấy mẫu (281): AQL trong dãy ưu tiên của bảng 2 (0,010–10 % đơn vị không phù hợp), mức kiểm S-1…S-4, I, II, III.
        if (i.Aql is decimal aq && !Aql.Aqls.Contains(aq)) throw new ErpException("AQL chọn trong dãy 0,010; 0,015; 0,025; 0,040; 0,065; 0,10; 0,15; 0,25; 0,40; 0,65; 1,0; 1,5; 2,5; 4,0; 6,5; 10.");
        var level = i.Aql is null ? null : i.InspectionLevel ?? "II";
        if (level is not null && !Aql.Levels.Contains(level)) throw new ErpException("Mức kiểm: S-1, S-2, S-3, S-4, I, II hoặc III.");
        if (Clean(i.DefectUnit) is { Length: > 30 }) throw new ErpException("Đơn vị kiểm tối đa 30 ký tự.");
        var args = new { companyId, code, name = i.Name!.Trim(), i.ItemId, i.GroupId, sampling = Clean(i.Sampling), note = Clean(i.Note), i.IsActive, userId, id, usage, i.Aql, level, i.Switching,
            i.CountDefects, defectUnit = i.CountDefects ? Clean(i.DefectUnit) : null };
        if (id is not null && usage != "operation" && await conn.ExecuteScalarAsync<bool>("select exists(select 1 from routing_operations where qc_plan_id = @id)", new { id }, tx)) throw new ErpException("Kế hoạch này đang gắn vào quy trình công nghệ nên phải là loại dùng tại công đoạn.");
        if (id is int pid)
        {
            if (await conn.ExecuteAsync("""
                    update qc_plans set code = @code, name = @name, item_id = @ItemId, group_id = @GroupId, sampling = @sampling, note = @note, is_active = @IsActive, usage = @usage,
                        aql = @Aql, inspection_level = @level, switching = @Switching, count_defects = @CountDefects, defect_unit = @defectUnit,
                        updated_by = @userId, updated_at = now() where id = @id and company_id = @companyId
                    """, args, tx) == 0)
                throw new ErpException("Không tìm thấy kế hoạch kiểm.", 404);
            await conn.ExecuteAsync("delete from qc_plan_criteria where plan_id = @pid", new { pid }, tx);
        }
        else
            id = await conn.ExecuteScalarAsync<int>("""
                insert into qc_plans(company_id, code, name, item_id, group_id, sampling, note, is_active, usage, aql, inspection_level, switching, count_defects, defect_unit, created_by)
                values (@companyId, @code, @name, @ItemId, @GroupId, @sampling, @note, @IsActive, @usage, @Aql, @level, @Switching, @CountDefects, @defectUnit, @userId) returning id
                """, args, tx);
        for (var k = 0; k < criteria.Count; k++)
        {
            var c = criteria[k];
            await conn.ExecuteAsync("""
                insert into qc_plan_criteria(plan_id, seq, name, kind, unit, min_value, max_value, method, subgroup_size)
                values (@id, @seq, @Name, @Kind, @Unit, @Min, @Max, @Method, @SubgroupSize)
                """, new { id, seq = k + 1, c.Name, c.Kind, c.Unit, c.Min, c.Max, c.Method, c.SubgroupSize }, tx);
        }
        await Audit.WriteAsync(conn, tx, companyId, userId, isNew ? "create" : "update", "qc_plan", id, $"{code}: {criteria.Count} chỉ tiêu");
        await tx.CommitAsync();
        return id!.Value;
    }

    /// <summary>
    /// Xử lý một phần hàng không đạt ở một chỗ (kho / vị trí): ghi lần xử lý trước (hàng khoá giảm cùng lúc tồn giảm), rồi lập chứng từ đã ghi sổ
    /// cùng ngày — trả lại hàng mua (TM, theo dòng hoá đơn mua; hàng nhập kho từ NCC: theo đơn giá nhập), giảm giá hàng mua (CP, nếu nhận có điều kiện
    /// kèm giảm giá), xuất huỷ (XK, Nợ TK chọn), chuyển kho hàng lỗi (CK, hàng vẫn khoá ở kho đến).
    /// </summary>
    private static async Task<object> DisposeAsync(NpgsqlConnection conn, NpgsqlTransaction tx, TradeService trade, VoucherService vouchers, int companyId, int userId, int id,
        QcDispositionInput i)
    {
        var q = await LoadAsync(conn, tx, companyId, id, forUpdate: true);
        if (q.Status != "done") throw new ErpException("Phiếu chưa kết luận.", 409);
        var kind = (i.Kind ?? "").Trim();
        var date = i.Date.Date;
        await VoucherService.EnsurePeriodOpen(conn, tx, companyId, date);
        var moves = await MovesAsync(conn, tx, id);
        var locations = QcRules.Locations(q.WarehouseId, q.BinId, q.RejectedQty ?? 0, moves.Select(m => m.Move));
        var serialAt = q.TrackSerial ? QcRules.SerialLocations(q.WarehouseId, q.BinId, await RejectedSerialsAsync(conn, tx, id), moves.Select(m => m.Move)) : [];
        var move = new QcMove(kind, i.Quantity, i.FromWarehouseId, i.FromBinId, i.ToWarehouseId, i.ToBinId, (i.Serials ?? []).ToList());
        var amount = i.Amount ?? 0;
        var account = Clean(i.Account);
        QcRules.ValidateMove(q.Source, q.DecidedDate!.Value, date, move, locations, serialAt, q.TrackSerial, account, amount);
        if (account is not null)
        {
            var accounts = await VoucherService.LoadAccounts(conn, tx, companyId);
            if (!accounts.TryGetValue(account, out var acc) || !acc.IsDetail || !acc.IsActive)
                throw new ErpException($"TK {account} không có trong hệ thống tài khoản hoặc không phải TK chi tiết đang dùng.");
        }
        if (i.ToWarehouseId is int tw && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouses where id = @tw and company_id = @companyId)",
                new { tw, companyId }, tx))
            throw new ErpException("Kho đến không thuộc đơn vị.");
        if (i.ToBinId is int tb && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouse_bins where id = @tb and warehouse_id = @tw)",
                new { tb, tw = i.ToWarehouseId }, tx))
            throw new ErpException("Vị trí đến phải thuộc kho đến.");
        if (amount > 0 && (i.VatRate is not decimal vr0 || vr0 < 0 || vr0 > 100 || decimal.Round(vr0, 2) != vr0))
            throw new ErpException("Giảm giá hàng mua: nhập thuế suất GTGT (0–100%) của khoản giảm giá.");
        if (amount > 0 && decimal.Round(amount, 0) != amount) throw new ErpException("Số tiền giảm giá là số nguyên (VND).");
        // Hạ cấp (282): chuyển sang mã khác cùng đơn vị tính, cùng số lượng, giá trị giữ nguyên (giá gốc).
        if (kind == "downgrade")
        {
            if (i.ToItemId is not int toItem) throw new ErpException("Hạ cấp: chọn mặt hàng hạ cấp.");
            if (toItem == q.ItemId) throw new ErpException("Mặt hàng hạ cấp phải khác mã hàng không đạt.");
            var ti = await conn.QuerySingleOrDefaultAsync<(string Unit, string Type, bool Active, bool Serial)>(
                "select unit, item_type, is_active, track_serial from items where id = @toItem and company_id = @companyId", new { toItem, companyId }, tx);
            if (ti.Unit is null) throw new ErpException("Mặt hàng hạ cấp không thuộc đơn vị.");
            if (ti.Type == "service" || !ti.Active) throw new ErpException("Mặt hàng hạ cấp phải là hàng tồn kho đang dùng.");
            var fromUnit = await conn.ExecuteScalarAsync<string>("select unit from items where id = @ItemId", new { q.ItemId }, tx);
            if (!string.Equals(fromUnit?.Trim(), ti.Unit.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new ErpException($"Mặt hàng hạ cấp phải cùng đơn vị tính ({fromUnit}) — hạ cấp giữ nguyên số lượng.");
            if (ti.Serial) throw new ErpException("Mặt hàng hạ cấp theo dõi serial — lập lệnh lắp ráp để khai serial mới.");
        }
        else if (i.ToItemId is not null) throw new ErpException("Chỉ hạ cấp mới chọn mặt hàng hạ cấp.");
        var comps = (i.Compensations ?? []).ToList();
        if (comps.Count > 0)
        {
            if (kind != "scrap") throw new ErpException("Chỉ xuất huỷ mới khai người bồi thường.");
            await ValidateCompensationsAsync(conn, tx, companyId, comps);
        }
        var reason = Clean(i.Reason);
        var line = await ReceiptLineAsync(conn, tx, q);
        var specific = q.CostMethod == "specific" || q.TrackLot;   // hàng theo dõi lô (159): xuất / chuyển chỉ ra lô như đích danh

        var did = await conn.ExecuteScalarAsync<int>("""
            insert into qc_dispositions(company_id, inspection_id, kind, disp_date, quantity, from_warehouse_id, from_bin_id, to_warehouse_id, to_bin_id,
                account, amount, vat_rate, reason, created_by, to_item_id)
            values (@companyId, @id, @kind, @date::date, @Quantity, @FromWarehouseId, @FromBinId, @ToWarehouseId, @ToBinId, @account, @amount, @vat, @reason, @userId, @ToItemId)
            returning id
            """, new { companyId, id, kind, date, i.Quantity, i.FromWarehouseId, i.FromBinId, i.ToWarehouseId, i.ToBinId, account, amount,
                vat = amount > 0 ? i.VatRate : null, reason, userId, i.ToItemId }, tx);
        foreach (var s in move.Serials)
            await conn.ExecuteAsync("insert into qc_disposition_serials(disposition_id, serial_id) values (@did, @s)", new { did, s }, tx);
        var serialNos = move.Serials.Count == 0 ? null : (await conn.QueryAsync<string>(
            "select serial_no from serials where id = any(@ids) order by serial_no", new { ids = move.Serials.ToArray() }, tx)).ToList();

        var desc = $"{QcRules.KindName(kind)} — phiếu kiểm tra {q.InspNo} ({line.VoucherType} {line.VoucherNo})" + (reason is null ? "" : $": {reason}");
        if (desc.Length > 500) desc = desc[..500];
        long? vid = null;
        string? extra = null;
        // Lô (đích danh / theo dõi lô) = dòng nhập (cả khi đã chuyển kho hàng lỗi — chuyển kho mang lô).
        long? lot = specific ? line.LineId : null;
        switch (kind)
        {
            case "return":
            {
                // Hoá đơn mua: trả theo dòng hoá đơn (đơn giá, chiết khấu, thuế suất, loại tiền như hoá đơn). Nhập kho từ NCC (chưa có hoá đơn): theo đơn giá
                // nhập, không thuế, TK đối ứng như phiếu nhập.
                var fromInvoice = line.VoucherType == "MH";
                var tl = new TradeLineInput(q.ItemId, i.FromWarehouseId, null, null, i.Quantity, fromInvoice ? line.ReturnPrice.Price : line.UnitPrice,
                    fromInvoice ? line.ReturnPrice.Rate : null, null,
                    fromInvoice ? line.VatRate : null, null, line.JobId, null, SourceLineId: fromInvoice ? line.LineId : lot, BinId: i.FromBinId, Serials: serialNos);
                vid = await trade.SaveInTxAsync(conn, tx, companyId, userId, new TradeInput("TM", null, date, date, line.PartnerId, null, null, null, desc,
                    fromInvoice ? null : line.HeaderAccount, Clean(i.InvoiceSeries), Clean(i.InvoiceNo), i.InvoiceDate, null, null, null, true, [tl],
                    Currency: fromInvoice ? line.Currency : "VND", ExchangeRate: fromInvoice ? line.ExchangeRate : 1));
                break;
            }
            case "concession" when amount > 0:
            {
                var tl = new TradeLineInput(q.ItemId, null, null, null, 0, null, null, null, null, null, null, null, SourceLineId: line.LineId);
                vid = await trade.SaveInTxAsync(conn, tx, companyId, userId, new TradeInput("CP", null, date, date, line.PartnerId, null, null, null, desc, null,
                    Clean(i.InvoiceSeries), Clean(i.InvoiceNo), i.InvoiceDate, null, null, null, true, [tl], CostMethod: "value",
                    Costs: [new TradeCostInput(desc.Length > 200 ? desc[..200] : desc, null, null, amount, i.VatRate)], PriceOnly: true));
                break;
            }
            case "rework":
            {
                // Lệnh làm lại nhận đúng số hàng lỗi này làm vật tư; lệnh gốc là lệnh đã làm ra hàng (nếu có).
                var of = await conn.ExecuteScalarAsync<int?>("select coalesce(v.production_order_id, c.order_id) from trade_lines t join vouchers v on v.id = t.voucher_id left join production_completions c on c.id = t.completion_id where t.id = @LineId", new { line.LineId }, tx);
                var (po, _) = await ReworkStore.CreateAsync(conn, tx, companyId, userId, (i.Rework ?? new ReworkOrderInput()) with { OfOrderId = of, ItemId = q.ItemId, Quantity = i.Quantity, OrderDate = date, WarehouseId = i.Rework?.WarehouseId ?? i.FromWarehouseId,
                    Description = desc });
                await conn.ExecuteAsync("update qc_dispositions set production_order_id = @po where id = @did", new { po, did }, tx);
                var job = await conn.ExecuteScalarAsync<int?>("select job_id from production_orders where id = @po", new { po }, tx);
                var tl = new TradeLineInput(q.ItemId, i.FromWarehouseId, null, null, i.Quantity, null, null, null, null, null, job, null, SourceLineId: lot, BinId: i.FromBinId, Serials: serialNos);
                vid = await trade.SaveInTxAsync(conn, tx, companyId, userId, new TradeInput("XK", null, date, date, null, null, null, null, desc, account, null, null, null, null, null, null, true, [tl], "VND", 1, ProductionOrderId: po));
                break;
            }
            case "scrap":
            {
                var tl = new TradeLineInput(q.ItemId, i.FromWarehouseId, null, null, i.Quantity, null, null, null, null, null, null, null,
                    SourceLineId: lot, BinId: i.FromBinId, Serials: serialNos);
                vid = await trade.SaveInTxAsync(conn, tx, companyId, userId, new TradeInput("XK", null, date, date, null, null, null, null, desc, account,
                    null, null, null, null, null, null, true, [tl], "VND", 1));
                break;
            }
            case "downgrade":
            {
                // Lệnh lắp ráp một linh kiện (mã không đạt) ra mã hạ cấp cùng số lượng: xuất Nợ 154 rồi nhập Có 154 đúng giá trị đã xuất.
                var ao = await AssemblyEndpoints.CreateConversionAsync(conn, tx, companyId, userId, date, i.ToItemId!.Value, q.ItemId, i.Quantity, i.FromWarehouseId,
                    i.FromBinId, lot, null, desc, serialNos);
                await conn.ExecuteAsync("update qc_dispositions set assembly_order_id = @ao where id = @did", new { ao, did }, tx);
                await AssemblyEndpoints.ExecuteCoreAsync(conn, tx, trade, vouchers, companyId, userId, ao, date, true);
                extra = await conn.ExecuteScalarAsync<string>("""
                    select a.order_no || ' (XK ' || o.voucher_no || ' + NK ' || n.voucher_no || ')' from assembly_orders a
                    join vouchers o on o.id = a.out_voucher_id join vouchers n on n.id = a.in_voucher_id where a.id = @ao
                    """, new { ao }, tx);
                break;
            }
            case "transfer":
            {
                var tl = new TradeLineInput(q.ItemId, i.FromWarehouseId, i.ToWarehouseId, null, i.Quantity, null, null, null, null, null, null, null,
                    SourceLineId: lot, BinId: i.FromBinId, ToBinId: i.ToBinId, Serials: serialNos);
                vid = await trade.SaveInTxAsync(conn, tx, companyId, userId, new TradeInput("CK", null, date, date, null, null, null, null, desc, null,
                    null, null, null, null, null, null, true, [tl], "VND", 1));
                break;
            }
        }
        if (vid is long v)
        {
            await conn.ExecuteAsync("update qc_dispositions set voucher_id = @v where id = @did", new { v, did }, tx);
            // Giảm giá hàng mua của hàng nhận có điều kiện: dựng lại khi đã gắn lần xử lý — giảm hết vào giá trị kho (hàng còn nguyên trong kho).
            if (kind == "concession") await TradeService.RebuildInTxAsync(conn, tx, companyId, userId, v, true);
            await TradeService.EnsureVoucherLotsAsync(conn, tx, companyId, v);
            await SerialStore.EnsureAsync(conn, tx, companyId, v, []);
        }
        var no = vid is long v2 ? await conn.ExecuteScalarAsync<string>("select voucher_type || ' ' || voucher_no from vouchers where id = @v2", new { v2 }, tx) : extra;
        long? compId = null;
        if (comps.Count > 0 && vid is long xk)
        {
            // Bồi thường (TT 99/2025 — nội dung TK 138, 334): Nợ 1388 / 334, Có TK đã ghi Nợ khi xuất huỷ — phần không bồi thường vẫn là chi phí.
            var cost = await conn.ExecuteScalarAsync<decimal>("select coalesce(sum(cost_amount), 0) from trade_lines where voucher_id = @xk", new { xk }, tx);
            if (comps.Sum(c => c.Amount) > cost)
                throw new ErpException($"Tiền bồi thường ({FinancialReports.Fmt(comps.Sum(c => c.Amount))}) lớn hơn giá trị hàng xuất huỷ ({FinancialReports.Fmt(cost)}).");
            var cdesc = $"Bồi thường hàng hỏng — {no}, phiếu kiểm tra {q.InspNo}";
            compId = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, new VoucherInput("PK", null, date, date, null, null, null, null, cdesc, "VND", 1,
                null, null, 0, true, comps.Select(c => new VoucherLineInput(c.Account!.Trim(), account, c.Amount, Clean(c.Note) ?? cdesc, c.PartnerId, null)).ToList()));
            await conn.ExecuteAsync("update qc_dispositions set compensation_voucher_id = @compId where id = @did", new { compId, did }, tx);
            no += " + PK " + await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @compId", new { compId }, tx);
        }
        await Audit.WriteAsync(conn, tx, companyId, userId, "dispose", "qc_inspection", id,
            $"{q.InspNo}: {QcRules.KindName(kind)} {FinancialReports.Fmt(i.Quantity)}" + (amount > 0 ? $", giảm giá {FinancialReports.Fmt(amount)}" : "") +
            (no is null ? "" : $" → {no}"));
        return new { id = did, voucher_id = vid, voucher = no, compensation_voucher_id = compId };
    }

    /// <summary>Dòng bồi thường: TK chi tiết đầu 1388 (phải thu khác) hoặc 334 (phải trả người lao động), người bồi thường, số tiền nguyên dương.</summary>
    internal static async Task ValidateCompensationsAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, List<QcCompensationInput> comps)
    {
        var accounts = await VoucherService.LoadAccounts(conn, tx, companyId);
        foreach (var c in comps)
        {
            var a = Clean(c.Account);
            if (a is null || !(a.StartsWith("1388") || a.StartsWith("334"))) throw new ErpException("Bồi thường: ghi Nợ TK 1388 (phải thu khác) hoặc 334 (trừ vào lương).");
            if (!accounts.TryGetValue(a, out var acc) || !acc.IsDetail || !acc.IsActive) throw new ErpException($"TK {a} không có trong hệ thống tài khoản hoặc không phải TK chi tiết đang dùng.");
            if (c.PartnerId is not int pid) throw new ErpException("Bồi thường: chọn người bồi thường.");
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where id = @pid and company_id = @companyId)", new { pid, companyId }, tx))
                throw new ErpException("Người bồi thường không thuộc đơn vị.");
            if (c.Amount <= 0 || decimal.Round(c.Amount, 0) != c.Amount) throw new ErpException("Tiền bồi thường là số nguyên dương (VND).");
        }
    }

    /// <summary>
    /// Huỷ một lần xử lý: xoá chứng từ đã lập, hàng trở lại khoá không đạt ở chỗ cũ. Chuyển kho hàng lỗi mà hàng ở kho đến đã được xử lý tiếp → huỷ lần
    /// xử lý sau trước.
    /// </summary>
    private static async Task UndisposeAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int did)
    {
        var d = await conn.QuerySingleOrDefaultAsync<(int InspectionId, string Kind, DateTime Date, decimal Quantity, long? VoucherId, int? OrderId, int? AssemblyId, long? CompId)>("""
            select inspection_id, kind, disp_date::timestamp, quantity, voucher_id, production_order_id, assembly_order_id, compensation_voucher_id
            from qc_dispositions where id = @did and company_id = @companyId
            """, new { did, companyId }, tx);
        if (d.Kind is null) throw new ErpException("Không tìm thấy lần xử lý.", 404);
        var q = await LoadAsync(conn, tx, companyId, d.InspectionId, forUpdate: true);
        await VoucherService.EnsurePeriodOpen(conn, tx, companyId, d.Date);
        var moves = await MovesAsync(conn, tx, q.Id);
        var rest = moves.Where(m => m.Row.Id != did).Select(m => m.Move).ToList();
        if (QcRules.Locations(q.WarehouseId, q.BinId, q.RejectedQty ?? 0, rest).Any(l => l.Quantity < 0))
            throw new ErpException("Hàng chuyển kho hàng lỗi ở lần này đã được xử lý tiếp ở kho đến — huỷ lần xử lý sau trước.", 409);
        var whs = moves.Where(m => m.Row.Id == did).SelectMany(m => new[] { m.Row.FromWarehouseId, m.Row.ToWarehouseId ?? m.Row.FromWarehouseId }).ToList();
        // Hạ cấp: huỷ thực hiện và xoá lệnh lắp ráp (mã hạ cấp đã xuất dùng thì bị chặn vì không đủ tồn). Bồi thường: xoá phiếu kế toán.
        if (d.AssemblyId is int ao) await AssemblyEndpoints.DeleteOrderAsync(conn, tx, companyId, ao);
        if (d.CompId is long cv) await VoucherService.DeleteInTxAsync(conn, tx, companyId, userId, cv);
        await conn.ExecuteAsync("delete from qc_dispositions where id = @did", new { did }, tx);
        string? no = null;
        if (d.VoucherId is long vid)
        {
            no = await conn.ExecuteScalarAsync<string>("select voucher_type || ' ' || voucher_no from vouchers where id = @vid", new { vid }, tx);
            await TradeService.DeleteInTxAsync(conn, tx, companyId, vid);
        }
        if (d.OrderId is int rework) await ReworkStore.DeleteAsync(conn, tx, rework);
        await RecheckAsync(conn, tx, companyId, q, whs);
        await Audit.WriteAsync(conn, tx, companyId, userId, "undispose", "qc_inspection", q.Id,
            $"{q.InspNo}: huỷ {QcRules.KindName(d.Kind).ToLowerInvariant()} {FinancialReports.Fmt(d.Quantity)}" + (no is null ? "" : $" ({no})"));
    }

    /// <summary>Số khuyết tật theo loại của phiếu kiểm (294).</summary>
    internal static Task<IEnumerable<dynamic>> DefectCountsAsync(System.Data.IDbConnection conn, string col, int id)
        => conn.QueryAsync($"""
            select d.reason_id, r.code, r.name, d.count from qc_defect_counts d join defect_reasons r on r.id = d.reason_id where d.{col} = @id order by r.code
            """, new { id });

    /// <summary>
    /// Ghi số khuyết tật (sự không phù hợp) tìm thấy trong mẫu (294): theo loại (danh mục lý do hỏng) thì tổng = cộng các dòng, không thì tổng nhập tay;
    /// số đơn vị kiểm trống = cỡ mẫu. Một đơn vị có thể có nhiều khuyết tật nên tổng không bị giới hạn bởi cỡ mẫu.
    /// </summary>
    internal static async Task SaveDefectCountsAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction tx, int companyId, string table, int id, QcResultsInput i)
    {
        var col = table == "qc_inspections" ? "inspection_id" : "check_id";
        var rows = i.DefectCounts ?? [];
        if (rows.Any(r => r.Count <= 0)) throw new ErpException("Số khuyết tật mỗi loại phải lớn hơn 0.");
        if (rows.GroupBy(r => r.ReasonId).Any(g => g.Count() > 1)) throw new ErpException("Mỗi loại khuyết tật ghi một dòng.");
        var ids = rows.Select(r => r.ReasonId).ToArray();
        if (ids.Length > 0 && await conn.ExecuteScalarAsync<int>("select count(*)::int from defect_reasons where id = any(@ids) and company_id = @companyId", new { ids, companyId }, tx) != ids.Length)
            throw new ErpException("Loại khuyết tật không thuộc danh mục lý do hỏng của đơn vị.");
        if (i.Nonconformities < 0) throw new ErpException("Số khuyết tật không âm.");
        var total = rows.Count > 0 ? rows.Sum(r => r.Count) : i.Nonconformities;
        if (i.InspectedUnits is decimal iu && (iu <= 0 || decimal.Round(iu, 3) != iu)) throw new ErpException("Số đơn vị kiểm lớn hơn 0, tối đa 3 số lẻ.");
        var sample = await conn.ExecuteScalarAsync<decimal?>($"select sample_qty from {table} where id = @id", new { id }, tx);
        var units = total is null ? null : i.InspectedUnits ?? (sample > 0 ? sample : null);
        if (total is not null && units is null) throw new ErpException("Ghi cỡ mẫu hoặc số đơn vị kiểm để tính số khuyết tật trên một đơn vị.");
        await conn.ExecuteAsync($"delete from qc_defect_counts where {col} = @id", new { id }, tx);
        if (rows.Count > 0)
            await conn.ExecuteAsync($"insert into qc_defect_counts({col}, reason_id, count) values (@id, @ReasonId, @Count)", rows.Select(r => new { id, r.ReasonId, r.Count }).ToList(), tx);
        await conn.ExecuteAsync($"update {table} set nonconformities = @total, inspected_units = @units where id = @id", new { id, total, units }, tx);
    }

    /// <summary>Số không phù hợp không vượt cỡ mẫu (phương án lấy mẫu).</summary>
    internal static async Task CheckDefectivesAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction tx, string table, int id)
    {
        var r = await conn.QuerySingleAsync<(int? D, decimal? S)>($"select defectives, sample_qty from {(table == "qc_inspections" ? "qc_inspections" : "qc_checks")} where id = @id", new { id }, tx);
        if (r.D is int d && r.S is decimal sq && d > sq) throw new ErpException("Số đơn vị không phù hợp lớn hơn cỡ mẫu.");
    }
}
