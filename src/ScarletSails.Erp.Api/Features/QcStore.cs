using System.Data;
using System.Globalization;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Kiểm tra chất lượng khi nhập (158) — phần gắn vào chứng từ hàng: lập / cập nhật phiếu kiểm khi phiếu nhập được ghi sổ / sửa / bỏ ghi sổ,
/// chặn sửa phiếu nhập đã có kết luận và chứng từ do xử lý hàng không đạt lập, kiểm serial đang khoá, giữ phiếu kiểm khi chạy lại tính giá thành.
/// </summary>
public static class QcStore
{
    private sealed record Head(string Type, bool PriceOnly, int? PartnerId, DateTime Date, bool Supplier, bool Production, bool Delivery);

    private sealed record Existing(int Id, int LineNo, int ItemId, string Status);

    private sealed record LineRow(int LineNo, int ItemId, int WarehouseId, int? BinId, decimal Quantity);

    private sealed record Settings(bool Purchase, bool Receipt, bool Production, bool Return);

    /// <summary>Nguồn nhập của chứng từ theo tuỳ chọn đơn vị (null = không phải kiểm).</summary>
    private static string? SourceOf(Head h, Settings s) => h.Type switch
    {
        "MH" when s.Purchase => "MH",
        "TL" when !h.PriceOnly && s.Return => "TL",
        "NK" when h.Delivery => s.Return ? "TL" : null,   // hàng giao không nhận nhập lại (318)
        "NK" when h.Production => s.Production ? "SX" : null,
        "NK" when h.PartnerId is not null && h.Supplier && s.Receipt => "NK",
        _ => null,
    };

    /// <summary>
    /// Đồng bộ phiếu kiểm của chứng từ sau khi dựng lại (lưu / ghi sổ / bỏ ghi sổ): dòng nhập đã ghi sổ của mặt hàng phải kiểm có đúng một phiếu kiểm
    /// (theo số dòng); phiếu chờ kiểm theo số lượng / kho / ngày mới; dòng không còn phải kiểm (hoặc chứng từ bỏ ghi sổ) thì bỏ phiếu chờ kiểm.
    /// Phiếu đã kết luận giữ nguyên (chứng từ đã bị chặn sửa).
    /// </summary>
    internal static async Task SyncAsync(IDbConnection conn, IDbTransaction tx, int companyId, long voucherId, bool post)
    {
        var existing = (await conn.QueryAsync<Existing>(
            "select id as \"Id\", line_no as \"LineNo\", item_id as \"ItemId\", status as \"Status\" from qc_inspections where voucher_id = @voucherId",
            new { voucherId }, tx)).ToList();
        var h = await conn.QuerySingleOrDefaultAsync<Head>("""
            select v.voucher_type as "Type", v.price_only as "PriceOnly", v.partner_id as "PartnerId", v.posting_date::timestamp as "Date",
                   coalesce(p.is_supplier, false) as "Supplier",
                   (v.production_order_id is not null
                    or exists(select 1 from period_jobs j where j.voucher2_id = v.id and j.job = 'costing')
                    or exists(select 1 from assembly_orders a where a.in_voucher_id = v.id)) as "Production", v.is_delivery as "Delivery"
            from vouchers v left join partners p on p.id = v.partner_id where v.id = @voucherId
            """, new { voucherId }, tx);
        if (h is null) return;
        if (h.Type is not ("MH" or "TL" or "NK") && existing.Count == 0) return;
        var s = await conn.QuerySingleOrDefaultAsync<Settings>("""
            select qc_on_purchase as "Purchase", qc_on_receipt as "Receipt", qc_on_production as "Production", qc_on_return as "Return"
            from company_settings where company_id = @companyId
            """, new { companyId }, tx) ?? new Settings(true, true, true, true);
        var source = post ? SourceOf(h, s) : null;
        var lines = source is null ? [] : (await conn.QueryAsync<LineRow>("""
            select t.line_no as "LineNo", t.item_id as "ItemId", t.warehouse_id as "WarehouseId", t.bin_id as "BinId", t.quantity as "Quantity"
            from trade_lines t join items i on i.id = t.item_id
            where t.voucher_id = @voucherId and i.qc_required and i.item_type <> 'service' and t.quantity > 0 and t.warehouse_id is not null
              and exists(select 1 from stock_entries e where e.trade_line_id = t.id and e.qty_in > 0)
            order by t.line_no
            """, new { voucherId }, tx)).ToList();
        var keep = lines.Select(l => l.LineNo).ToHashSet();
        foreach (var e in existing.Where(e => e.Status == "pending" && !keep.Contains(e.LineNo)))
            await conn.ExecuteAsync("delete from qc_inspections where id = @id", new { id = e.Id }, tx);
        foreach (var l in lines)
        {
            var e = existing.FirstOrDefault(x => x.LineNo == l.LineNo);
            if (e is { Status: "done" }) continue;
            var args = new { l.ItemId, l.WarehouseId, l.BinId, l.Quantity, date = h.Date, source, partnerId = h.PartnerId };
            if (e is not null)
            {
                await conn.ExecuteAsync("""
                    update qc_inspections set item_id = @ItemId, warehouse_id = @WarehouseId, bin_id = @BinId, quantity = @Quantity, receipt_date = @date::date,
                        source = @source, partner_id = @partnerId
                    where id = @id
                    """, new { args.ItemId, args.WarehouseId, args.BinId, args.Quantity, args.date, args.source, args.partnerId, id = e.Id }, tx);
                if (e.ItemId != l.ItemId) await SnapshotPlanAsync(conn, tx, companyId, e.Id, l.ItemId);
                else await QcSampling.ApplyAsync(conn, tx, "qc_inspections", e.Id);   // số lượng đổi: cỡ lô đổi thì phương án lấy mẫu đổi
                continue;
            }
            var no = await NextNoAsync(conn, tx, companyId, h.Date);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into qc_inspections(company_id, insp_no, voucher_id, line_no, item_id, warehouse_id, bin_id, receipt_date, quantity, source, partner_id)
                values (@companyId, @no, @voucherId, @lineNo, @ItemId, @WarehouseId, @BinId, @date::date, @Quantity, @source, @partnerId)
                returning id
                """, new { companyId, no, voucherId, lineNo = l.LineNo, l.ItemId, l.WarehouseId, l.BinId, date = h.Date, l.Quantity, source, partnerId = h.PartnerId }, tx);
            await SnapshotPlanAsync(conn, tx, companyId, id, l.ItemId);
        }
    }

    /// <summary>Chụp chỉ tiêu của kế hoạch kiểm đang dùng (của mặt hàng, không có thì của nhóm hàng) vào phiếu kiểm.</summary>
    internal static async Task SnapshotPlanAsync(IDbConnection conn, IDbTransaction tx, int companyId, int inspectionId, int itemId)
    {
        var planId = await conn.ExecuteScalarAsync<int?>("""
            select p.id from qc_plans p
            where p.company_id = @companyId and p.is_active and p.usage = 'receipt'
              and (p.item_id = @itemId or p.group_id = (select group_id from items where id = @itemId))
            order by (p.item_id is null), p.id limit 1
            """, new { companyId, itemId }, tx);
        await conn.ExecuteAsync("delete from qc_inspection_results where inspection_id = @inspectionId", new { inspectionId }, tx);
        await conn.ExecuteAsync("delete from qc_spc_signals where inspection_id = @inspectionId", new { inspectionId }, tx);
        await conn.ExecuteAsync("update qc_inspections set plan_id = @planId where id = @inspectionId", new { planId, inspectionId }, tx);
        await QcSampling.ApplyAsync(conn, tx, "qc_inspections", inspectionId);
        if (planId is null) return;
        await conn.ExecuteAsync("""
            insert into qc_inspection_results(inspection_id, seq, name, kind, unit, min_value, max_value, method, subgroup_size)
            select @inspectionId, seq, name, kind, unit, min_value, max_value, method, subgroup_size from qc_plan_criteria where plan_id = @planId
            """, new { inspectionId, planId }, tx);
    }

    private static async Task<string> NextNoAsync(IDbConnection conn, IDbTransaction tx, int companyId, DateTime date)
    {
        await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('qc_inspection_no'), @companyId)", new { companyId }, tx);
        var prefix = QcRules.Number(date, 0)[..7];
        var last = await conn.ExecuteScalarAsync<int?>("""
            select max(substring(insp_no from 8)::int) from qc_inspections
            where company_id = @companyId and insp_no like @like and substring(insp_no from 8) ~ '^[0-9]+$'
            """, new { companyId, like = prefix + "%" }, tx) ?? 0;
        return QcRules.Number(date, last + 1);
    }

    /// <summary>Phiếu nhập có dòng đã kết luận kiểm tra chất lượng: không sửa / xoá / bỏ ghi sổ (kết luận, xử lý hàng không đạt dựa trên dòng nhập).</summary>
    internal static async Task EnsureReceiptFreeAsync(IDbConnection conn, IDbTransaction tx, long voucherId, string action)
    {
        var nos = await conn.ExecuteScalarAsync<string?>(
            "select string_agg(insp_no, ', ' order by insp_no) from qc_inspections where voucher_id = @voucherId and status = 'done'", new { voucherId }, tx);
        if (nos is not null)
            throw new ErpException($"Không {action} được: dòng nhập đã có kết luận kiểm tra chất lượng ({nos}) — huỷ kết luận (và xử lý hàng không đạt) " +
                                   "ở màn Kiểm tra chất lượng trước.", 409);
    }

    /// <summary>Chứng từ do xử lý hàng không đạt lập (trả NCC, giảm giá, xuất huỷ, chuyển kho hàng lỗi): chỉ huỷ bằng huỷ xử lý.</summary>
    internal static async Task EnsureNotDispositionAsync(IDbConnection conn, IDbTransaction tx, long voucherId)
    {
        var no = await conn.ExecuteScalarAsync<string?>("""
            select i.insp_no from qc_dispositions d join qc_inspections i on i.id = d.inspection_id where d.voucher_id = @voucherId limit 1
            """, new { voucherId }, tx);
        if (no is not null)
            throw new ErpException($"Chứng từ này do xử lý hàng không đạt kiểm tra chất lượng (phiếu {no}) lập — hãy huỷ xử lý ở màn Kiểm tra chất lượng.");
    }

    private sealed record SerialHold(long SerialId, string SerialNo, int InspectionId, string InspNo, long ReceiptVoucherId, DateTime ReceiptDate,
        DateTime? DecidedDate, bool Rejected, DateTime? ReleasedDate);

    /// <summary>
    /// Serial đang khoá không được xuất / chuyển: serial của dòng nhập chờ kiểm (từ ngày nhập đến ngày kết luận) và serial không đạt (từ ngày kết luận
    /// đến ngày xử lý khác chuyển kho hàng lỗi). Chỉ chứng từ do xử lý hàng không đạt của phiếu đó được động tới serial đang khoá.
    /// </summary>
    internal static async Task EnsureSerialsAsync(IDbConnection conn, IDbTransaction tx, IEnumerable<long> serialIds)
    {
        var ids = serialIds.Distinct().ToArray();
        if (ids.Length == 0) return;
        var holds = (await conn.QueryAsync<SerialHold>("""
            select m.serial_id as "SerialId", s.serial_no as "SerialNo", i.id as "InspectionId", i.insp_no as "InspNo", i.voucher_id as "ReceiptVoucherId",
                   i.receipt_date::timestamp as "ReceiptDate", i.decided_date::timestamp as "DecidedDate",
                   exists(select 1 from qc_rejected_serials r where r.inspection_id = i.id and r.serial_id = m.serial_id) as "Rejected",
                   (select min(d.disp_date)::timestamp from qc_dispositions d join qc_disposition_serials ds on ds.disposition_id = d.id
                    where d.inspection_id = i.id and ds.serial_id = m.serial_id and d.kind <> 'transfer') as "ReleasedDate"
            from qc_inspections i
            join trade_lines t on t.voucher_id = i.voucher_id and t.line_no = i.line_no
            join trade_line_serials m on m.trade_line_id = t.id
            join serials s on s.id = m.serial_id
            where m.serial_id = any(@ids)
            """, new { ids }, tx)).ToList();
        if (holds.Count == 0) return;
        var inspIds = holds.Select(h => h.InspectionId).Distinct().ToArray();
        var allowed = (await conn.QueryAsync<(int Insp, long Vid)>(
                "select inspection_id, voucher_id from qc_dispositions where voucher_id is not null and inspection_id = any(@inspIds)", new { inspIds }, tx))
            .ToLookup(x => x.Insp, x => x.Vid);
        var moves = await SerialStore.MovesAsync(conn, tx, holds.Select(h => h.SerialId).Distinct().ToArray());
        foreach (var h in holds)
            foreach (var m in moves.GetValueOrDefault(h.SerialId) ?? [])
            {
                if (m.VoucherId == h.ReceiptVoucherId || allowed[h.InspectionId].Contains(m.VoucherId) || m.Date < h.ReceiptDate) continue;
                var pending = h.DecidedDate is not DateTime dd0 || m.Date < dd0;
                var rejected = h.Rejected && h.DecidedDate is DateTime dd && m.Date >= dd && (h.ReleasedDate is not DateTime rd || m.Date < rd);
                if (pending || rejected)
                    throw new ErpException($"Serial {h.SerialNo}: {m.Doc} — serial đang " +
                                           (pending ? "chờ kiểm tra chất lượng" : "không đạt kiểm tra chất lượng, chưa xử lý") +
                                           $" (phiếu {h.InspNo}), chưa xuất / chuyển được.");
            }
    }

    /// <summary>Serial của dòng nhập của phiếu kiểm (kiểm lại sau khi kết luận / huỷ kết luận / xử lý).</summary>
    internal static Task<IEnumerable<long>> LineSerialsAsync(IDbConnection conn, IDbTransaction tx, int inspectionId)
        => conn.QueryAsync<long>("""
            select m.serial_id from qc_inspections i join trade_lines t on t.voucher_id = i.voucher_id and t.line_no = i.line_no
            join trade_line_serials m on m.trade_line_id = t.id where i.id = @inspectionId
            """, new { inspectionId }, tx);

    // ------------------------------------------------------------------ chạy lại tính giá thành

    /// <summary>Tách phiếu kiểm khỏi phiếu nhập thành phẩm sắp lập lại (không khoá hàng trong lúc tách).</summary>
    internal static async Task<List<int>> DetachAsync(IDbConnection conn, IDbTransaction tx, long voucherId)
        => (await conn.QueryAsync<int>("update qc_inspections set voucher_id = null where voucher_id = @voucherId returning id", new { voucherId }, tx)).ToList();

    private sealed record Detached(int Id, string InspNo, int ItemId, string ItemCode, int WarehouseId, decimal Quantity, string Status, bool HasResults,
        DateTime? DecidedDate);

    private sealed record Fresh(int Id, int LineNo, int ItemId, int WarehouseId, int? BinId, decimal Quantity, DateTime ReceiptDate);

    /// <summary>
    /// Gắn lại phiếu kiểm đã tách vào phiếu nhập thành phẩm mới (cùng mặt hàng, kho, số lượng): phiếu đã kết luận / đã ghi kết quả được giữ, thay phiếu
    /// chờ kiểm vừa lập. Phiếu đã kết luận không khớp dòng nào → chặn (phải huỷ kết luận trước); phiếu chờ kiểm không khớp → bỏ.
    /// </summary>
    internal static async Task ReattachAsync(IDbConnection conn, IDbTransaction tx, IReadOnlyCollection<int> detached, long? newVoucherId)
    {
        if (detached.Count == 0) return;
        var ids = detached.ToArray();
        var old = (await conn.QueryAsync<Detached>("""
            select q.id as "Id", q.insp_no as "InspNo", q.item_id as "ItemId", i.code as "ItemCode", q.warehouse_id as "WarehouseId", q.quantity as "Quantity",
                   q.status as "Status", exists(select 1 from qc_inspection_results r where r.inspection_id = q.id and (r.measured is not null or r.passed is not null))
                   or q.inspector is not null or q.result_note is not null as "HasResults", q.decided_date::timestamp as "DecidedDate"
            from qc_inspections q join items i on i.id = q.item_id where q.id = any(@ids)
            order by (q.status = 'done') desc, q.id
            """, new { ids }, tx)).ToList();
        var fresh = newVoucherId is long nv ? (await conn.QueryAsync<Fresh>("""
            select id as "Id", line_no as "LineNo", item_id as "ItemId", warehouse_id as "WarehouseId", bin_id as "BinId", quantity as "Quantity",
                   receipt_date::timestamp as "ReceiptDate"
            from qc_inspections where voucher_id = @nv and status = 'pending' order by line_no
            """, new { nv }, tx)).ToList() : [];
        var used = new HashSet<int>();
        foreach (var o in old)
        {
            var m = fresh.FirstOrDefault(f => !used.Contains(f.Id) && f.ItemId == o.ItemId && f.WarehouseId == o.WarehouseId && f.Quantity == o.Quantity
                                              && (o.DecidedDate is not DateTime d || d >= f.ReceiptDate));
            if (m is null)
            {
                if (o.Status == "done")
                    throw new ErpException($"Thành phẩm {o.ItemCode} đã có kết luận kiểm tra chất lượng (phiếu {o.InspNo}) nhưng lần tính này nhập kho / số lượng " +
                                           "khác — huỷ kết luận ở màn Kiểm tra chất lượng trước rồi chạy lại.", 409);
                await conn.ExecuteAsync("delete from qc_inspections where id = @id", new { id = o.Id }, tx);
                continue;
            }
            used.Add(m.Id);
            await conn.ExecuteAsync("delete from qc_inspections where id = @id", new { id = m.Id }, tx);
            await conn.ExecuteAsync("""
                update qc_inspections set voucher_id = @nv, line_no = @LineNo, bin_id = @BinId, receipt_date = @ReceiptDate::date where id = @id
                """, new { nv = newVoucherId, m.LineNo, m.BinId, m.ReceiptDate, id = o.Id }, tx);
        }
    }

    private static string Fmt(decimal v) => v.ToString("#,0.###", CultureInfo.GetCultureInfo("vi-VN"));

    internal static string HoldText(decimal hold) => $"đang khoá {Fmt(hold)} chờ kiểm / không đạt kiểm tra chất lượng";
}
