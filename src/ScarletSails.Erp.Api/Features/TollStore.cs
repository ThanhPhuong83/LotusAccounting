using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Nhận gia công cho khách (271), phần dùng chung. Vật tư, thành phẩm của khách nằm ở toll_docs, không ở stock_entries: không vào tồn kho, không vào giá xuất, không là nguồn hoạch định.
/// </summary>
public static class TollStore
{
    /// <summary>Dấu của từng loại phiếu lên số vật tư khách đang để ở đơn vị; 0 = chỉ ghi nhận.</summary>
    public const string SignSql = "(case d.kind when 'receive' then 1 when 'restore' then 1 when 'carry_in' then 1 when 'scrap' then 0 when 'deliver' then 0 else -1 end)";

    public static async Task<bool> OnAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
        => await conn.ExecuteScalarAsync<bool?>("select toll_processing from company_settings where company_id = @companyId", new { companyId }, tx) ?? false;

    public sealed record LineRow(int Id, int OrderId, int LineNo, int ItemId, string Code, string Name, string Unit, decimal Quantity, decimal Price, decimal? VatRate, string? Note,
        decimal InProduction, decimal Completed, decimal Delivered, decimal Invoiced)
    {
        public decimal Waiting => Completed - Delivered;
        public decimal ToInvoice => Delivered - Invoiced;
    }

    /// <summary>Sản phẩm của các đơn: số đã lập lệnh sản xuất, đã hoàn thành, đã giao, đã lập hoá đơn.</summary>
    /// <param name="to">Chỉ tính hoàn thành, giao đến hết ngày này.</param>
    public static async Task<List<LineRow>> LinesAsync(IDbConnection conn, IDbTransaction? tx, int[] orderIds, DateTime? to = null)
        => (await conn.QueryAsync<LineRow>("""
            select l.id as "Id", l.order_id as "OrderId", l.line_no as "LineNo", l.item_id as "ItemId", i.code as "Code", i.name as "Name", i.unit as "Unit", l.quantity as "Quantity", l.price as "Price", l.vat_rate as "VatRate",
                   l.note as "Note",
                   coalesce((select sum(pl.quantity) from production_order_lines pl join production_orders o on o.id = pl.order_id where o.toll_order_id = l.order_id and o.status <> 'cancelled' and pl.item_id = l.item_id), 0) as "InProduction",
                   coalesce((select sum(c.quantity) from production_completions c join production_order_lines pl on pl.id = c.line_id join production_orders o on o.id = c.order_id
                             where o.toll_order_id = l.order_id and pl.item_id = l.item_id and (@to::date is null or c.completion_date <= @to::date)), 0) as "Completed",
                   coalesce((select sum(x.quantity) from toll_doc_lines x join toll_docs d on d.id = x.doc_id where d.order_id = l.order_id and d.kind = 'deliver' and x.item_id = l.item_id
                             and (@to::date is null or d.doc_date <= @to::date)), 0) as "Delivered",
                   coalesce((select sum(v.quantity) from toll_invoices v where v.line_id = l.id), 0) as "Invoiced"
            from toll_order_lines l join items i on i.id = l.item_id where l.order_id = any(@orderIds) order by l.order_id, l.line_no
            """, new { orderIds, to }, tx)).ToList();

    public static async Task<List<TollUse>> UsesAsync(IDbConnection conn, IDbTransaction? tx, int orderId)
        => (await conn.QueryAsync<TollUse>("""
            select x.item_id as "ItemId", coalesce(sum(x.quantity) filter (where d.kind in ('receive', 'carry_in')), 0) as "Received",
                   coalesce(sum(case d.kind when 'use' then x.quantity when 'restore' then -x.quantity else 0 end), 0) as "Used", coalesce(sum(x.quantity) filter (where d.kind = 'loss'), 0) as "Lost",
                   coalesce(sum(x.quantity) filter (where d.kind = 'return'), 0) as "Returned", coalesce(sum(x.quantity) filter (where d.kind = 'carry_out'), 0) as "Carried",
                   coalesce(sum(x.quantity) filter (where d.kind = 'keep'), 0) as "Kept"
            from toll_doc_lines x join toll_docs d on d.id = x.doc_id where d.order_id = @orderId and d.kind not in ('deliver', 'scrap') group by x.item_id
            """, new { orderId }, tx)).ToList();

    public static async Task<List<TollNorm>> NormsAsync(IDbConnection conn, IDbTransaction? tx, int orderId)
        => (await conn.QueryAsync<TollNorm>("""
            select m.line_id as "LineId", m.item_id as "ItemId", m.per_unit as "PerUnit", m.loss_rate as "LossRate" from toll_order_materials m join toll_order_lines l on l.id = m.line_id where l.order_id = @orderId and m.supplied
            """, new { orderId }, tx)).ToList();

    public sealed record StockRow(int OrderId, int ItemId, string LotNo, decimal Quantity, string? Spec);

    /// <summary>Vật tư của khách đang để ở đơn vị đến hết ngày, theo đơn, mặt hàng, lô; Spec là quy cách, phẩm chất ghi ở lần nhận gần nhất.</summary>
    public static async Task<List<StockRow>> StockAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int[]? orderIds, DateTime date)
        => (await conn.QueryAsync<StockRow>($"""
            select d.order_id as "OrderId", x.item_id as "ItemId", x.lot_no as "LotNo", sum({SignSql} * x.quantity) as "Quantity",
                   (array_agg(x.spec order by d.doc_date desc, d.id desc) filter (where x.spec is not null))[1] as "Spec"
            from toll_doc_lines x join toll_docs d on d.id = x.doc_id where d.company_id = @companyId and (@orderIds::int[] is null or d.order_id = any(@orderIds)) and d.doc_date <= @date::date and d.kind not in ('scrap', 'deliver')
            group by 1, 2, 3 having sum({SignSql} * x.quantity) <> 0 order by 1, 2, 3
            """, new { companyId, orderIds, date }, tx)).ToList();

    /// <summary>Số của khách không âm ở bất kỳ ngày nào (trong ngày nhận trước, dùng sau); giao không quá số đã làm xong; hoá đơn không quá số đã giao.</summary>
    public static async Task EnsureBalancedAsync(IDbConnection conn, IDbTransaction tx, int orderId)
    {
        var bad = await conn.QuerySingleOrDefaultAsync<(string? Code, string Lot, DateTime Date, decimal Balance)>($"""
            select i.code, t.lot_no, t.d::timestamp, t.b from (
                select x.item_id, x.lot_no, d.doc_date as d, sum(sum({SignSql} * x.quantity)) over (partition by x.item_id, x.lot_no order by d.doc_date) as b
                from toll_doc_lines x join toll_docs d on d.id = x.doc_id where d.order_id = @orderId and d.kind not in ('scrap', 'deliver') group by x.item_id, x.lot_no, d.doc_date
            ) t join items i on i.id = t.item_id where t.b < 0 order by t.d limit 1
            """, new { orderId }, tx);
        if (bad.Code is not null) throw new ErpException($"{bad.Code}{(bad.Lot == "" ? "" : $" lô {bad.Lot}")}: ngày {bad.Date:dd'/'MM'/'yyyy} vật tư của khách không đủ, thiếu {-bad.Balance:0.###}.");
        var out_ = await conn.QuerySingleOrDefaultAsync<(string? Code, DateTime Date, decimal Balance)>("""
            select i.code, t.d::timestamp, t.b from (
                select x.item_id, x.d, sum(sum(x.q)) over (partition by x.item_id order by x.d) as b from (
                    select pl.item_id, c.completion_date as d, c.quantity as q from production_completions c join production_order_lines pl on pl.id = c.line_id join production_orders o on o.id = c.order_id where o.toll_order_id = @orderId
                    union all select l.item_id, d.doc_date, -l.quantity from toll_doc_lines l join toll_docs d on d.id = l.doc_id where d.order_id = @orderId and d.kind = 'deliver') x
                group by x.item_id, x.d) t join items i on i.id = t.item_id where t.b < 0 order by t.d limit 1
            """, new { orderId }, tx);
        if (out_.Code is not null) throw new ErpException($"{out_.Code}: đến ngày {out_.Date:dd'/'MM'/'yyyy} giao cho khách nhiều hơn số đã báo hoàn thành {-out_.Balance:0.###}.");
        if ((await LinesAsync(conn, tx, [orderId])).FirstOrDefault(l => l.ToInvoice < 0) is { } inv)
            throw new ErpException($"{inv.Code}: đã lập hoá đơn {inv.Invoiced:0.###}, số đã giao không được ít hơn. Xoá hoá đơn trước.", 409);
        await QcCheckStore.SyncTollAsync(conn, tx, orderId);
    }

    /// <summary>Sau khi xoá lần báo hoàn thành của lệnh thuộc đơn gia công.</summary>
    public static async Task EnsureCompletionsAsync(IDbConnection conn, IDbTransaction tx, int productionOrderId)
    {
        var t = await conn.QuerySingleOrDefaultAsync<(int Id, string No, string Status)>("select t.id, t.order_no, t.status from production_orders o join toll_orders t on t.id = o.toll_order_id where o.id = @productionOrderId", new { productionOrderId }, tx);
        if (t.Id == 0) return;
        if (t.Status == "done") throw new ErpException($"Đơn nhận gia công {t.No} đã quyết toán. Mở lại đơn trước.", 409);
        await EnsureBalancedAsync(conn, tx, t.Id);
    }

    /// <summary>Gọi sau khi đổi trạng thái lệnh sản xuất, hoặc trước khi xoá (status = null).</summary>
    public static async Task EnsureStatusAsync(IDbConnection conn, IDbTransaction tx, int productionOrderId, string? status)
    {
        var t = await conn.QuerySingleOrDefaultAsync<(int Id, string No, string Status, string Code)>("select t.id, t.order_no, t.status, o.code from production_orders o join toll_orders t on t.id = o.toll_order_id where o.id = @productionOrderId", new { productionOrderId }, tx);
        if (t.Id == 0) return;
        if (t.Status == "done") throw new ErpException($"Đơn nhận gia công {t.No} đã quyết toán. Mở lại đơn trước.", 409);
        if (status is null && await conn.ExecuteScalarAsync<bool>("select exists(select 1 from toll_docs where production_order_id = @productionOrderId)", new { productionOrderId }, tx))
            throw new ErpException($"Lệnh {t.Code} đã có phiếu đưa vật tư của khách vào sản xuất. Xoá các phiếu đó ở đơn {t.No} trước.", 409);
        if (status == "cancelled" && await conn.ExecuteScalarAsync<bool>("select exists(select 1 from toll_doc_lines x join toll_docs d on d.id = x.doc_id where d.production_order_id = @productionOrderId group by x.item_id, x.lot_no having sum(case d.kind when 'use' then x.quantity else -x.quantity end) <> 0)",
                new { productionOrderId }, tx))
            throw new ErpException($"Lệnh {t.Code} còn vật tư của khách trong xưởng. Ghi phiếu Nhập lại từ xưởng ở đơn {t.No} rồi huỷ.", 409);
        if (status == "open" && (await LinesAsync(conn, tx, [t.Id])).FirstOrDefault(l => l.InProduction > l.Quantity) is { } over)
            throw new ErpException($"{over.Code}: mở lại lệnh thì tổng các lệnh {over.InProduction:0.###}, nhiều hơn số lượng đơn {t.No} ({over.Quantity:0.###}).", 409);
    }

    /// <summary>Lệnh sản xuất của đơn gia công: chụp vật tư của đơn vị (phần khách giao không nằm trong định mức xuất kho). false = lệnh thường.</summary>
    public static async Task<bool> SnapshotAsync(IDbConnection conn, IDbTransaction tx, int productionOrderId, int productionLineId, int itemId)
    {
        if (await conn.ExecuteScalarAsync<int?>("select toll_order_id from production_orders where id = @productionOrderId", new { productionOrderId }, tx) is not int orderId) return false;
        await conn.ExecuteAsync("""
            delete from production_order_materials where line_id = @productionLineId;
            delete from production_order_byproducts where line_id = @productionLineId;
            insert into production_order_materials(order_id, line_id, material_id, per_unit, fixed_qty)
            select @productionOrderId, @productionLineId, m.item_id, round(m.per_unit * (1 + m.loss_rate / 100), 10), 0
            from toll_order_materials m join toll_order_lines l on l.id = m.line_id where l.order_id = @orderId and l.item_id = @itemId and not m.supplied
            """, new { productionOrderId, productionLineId, orderId, itemId }, tx);
        return true;
    }

    /// <summary>Lệnh sản xuất của đơn gia công: sản phẩm thuộc đơn, tổng các lệnh không quá số lượng đơn, vụ việc là vụ việc của đơn.</summary>
    public static async Task<ProductionOrderInput> FillOrderAsync(IDbConnection conn, IDbTransaction tx, int companyId, int? productionOrderId, ProductionOrderInput i)
    {
        var tollId = productionOrderId is int pid ? await conn.ExecuteScalarAsync<int?>("select toll_order_id from production_orders where id = @pid and company_id = @companyId", new { pid, companyId }, tx) : i.TollOrderId;
        if (tollId is not int id) return i with { TollOrderId = null };
        var o = await conn.QuerySingleOrDefaultAsync<(string? No, string Status, int JobId)>("select order_no, status, job_id from toll_orders where id = @id and company_id = @companyId for update", new { id, companyId }, tx);
        if (o.No is null) throw new ErpException("Không tìm thấy đơn nhận gia công.", 404);
        if (o.Status != "open") throw new ErpException($"Đơn nhận gia công {o.No} không còn mở.");
        var lines = (await LinesAsync(conn, tx, [id])).ToDictionary(l => l.ItemId);
        var mine = productionOrderId is int p2
            ? (await conn.QueryAsync<(int Item, decimal Qty)>("select l.item_id, l.quantity from production_order_lines l join production_orders o on o.id = l.order_id where l.order_id = @p2 and o.status <> 'cancelled'", new { p2 }, tx)).ToDictionary(x => x.Item, x => x.Qty) : [];
        foreach (var l in i.Lines ?? [])
        {
            if (!lines.TryGetValue(l.ItemId, out var t)) throw new ErpException($"Thành phẩm không thuộc đơn nhận gia công {o.No}. Lập lệnh riêng cho mặt hàng khác.");
            var left = t.Quantity - t.InProduction + mine.GetValueOrDefault(l.ItemId);
            if (l.Quantity > left) throw new ErpException($"{t.Code}: đơn {o.No} chỉ còn {Math.Max(0, left):0.###} chưa lập lệnh. Làm thêm thì sửa số lượng trên đơn trước.");
        }
        return i with { TollOrderId = id, JobId = o.JobId };
    }

    /// <summary>Vụ việc của đơn nhận gia công → số đơn.</summary>
    public static async Task<Dictionary<int, (int OrderId, string No)>> JobsAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
        => (await conn.QueryAsync<(int Job, int Id, string No)>("select job_id, id, order_no from toll_orders where company_id = @companyId", new { companyId }, tx)).ToDictionary(x => x.Job, x => (x.Id, x.No));

    /// <summary>Sản phẩm gia công đã giao trong tháng, làm xong chưa giao cuối tháng, theo vụ việc của đơn; Pending: cuối tháng đơn chưa giao đủ, chưa quyết toán — căn cứ kết chuyển giá vốn và đánh giá dở dang.</summary>
    public static async Task<List<(int JobId, string No, decimal Delivered, decimal Waiting, bool Pending)>> MonthAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int y, int m)
        => (await conn.QueryAsync<(int, string, decimal, decimal, bool)>("""
            select t.job_id, t.order_no,
                   coalesce((select sum(x.quantity) from toll_doc_lines x join toll_docs d on d.id = x.doc_id where d.order_id = t.id and d.kind = 'deliver' and d.doc_date between @from::date and @to::date), 0),
                   coalesce((select sum(c.quantity) from production_completions c join production_orders o on o.id = c.order_id where o.toll_order_id = t.id and c.completion_date <= @to::date), 0)
                   - coalesce((select sum(x.quantity) from toll_doc_lines x join toll_docs d on d.id = x.doc_id where d.order_id = t.id and d.kind = 'deliver' and d.doc_date <= @to::date), 0),
                   not exists(select 1 from toll_settlements s where s.order_id = t.id and s.settle_date <= @to::date) and exists(select 1 from toll_order_lines l where l.order_id = t.id and l.quantity >
                       coalesce((select sum(x.quantity) from toll_doc_lines x join toll_docs d on d.id = x.doc_id where d.order_id = t.id and d.kind = 'deliver' and d.doc_date <= @to::date and x.item_id = l.item_id), 0))
            from toll_orders t where t.company_id = @companyId and t.status <> 'cancelled' order by t.order_no
            """, new { companyId, from = new DateTime(y, m, 1), to = new DateTime(y, m, 1).AddMonths(1).AddDays(-1) }, tx)).ToList();

    /// <summary>Phiếu kế toán, phiếu nhập do đơn nhận gia công lập chỉ bỏ ở màn Nhận gia công. Hoá đơn tiền công thì sửa, xoá như hoá đơn thường.</summary>
    internal static async Task EnsureVoucherFreeAsync(IDbConnection conn, IDbTransaction tx, long voucherId)
    {
        if (await conn.ExecuteScalarAsync<string?>("""
                select t.order_no from toll_orders t where t.id in (select order_id from toll_docs where voucher_id = @voucherId union select order_id from toll_settlements where voucher_id = @voucherId) limit 1
                """, new { voucherId }, tx) is { } no)
            throw new ErpException($"Chứng từ này do đơn nhận gia công {no} lập. Muốn bỏ thì xoá phiếu hoặc huỷ quyết toán ở màn Nhận gia công.", 409);
    }

    /// <summary>Vật tư khách chưa giao đủ cho lệnh sản xuất sắp làm: còn phải đưa vào lệnh nhiều hơn số đang có của đơn. Chia số đang có cho các lệnh theo ngày bắt đầu.</summary>
    public static async Task<List<(int ProductionOrderId, int TollOrderId, string No, int ItemId, decimal Short, DateTime? Expected)>> ShortagesAsync(IDbConnection conn, IDbTransaction? tx, int companyId, IReadOnlyDictionary<int, DateTime> starts)
    {
        var need = (await conn.QueryAsync<(int Mo, int Toll, string No, DateTime? Expected, int Item, decimal Qty)>("""
            select o.id, t.id, t.order_no, t.material_date::timestamp, m.item_id,
                   round(sum(pl.quantity * m.per_unit * (1 + m.loss_rate / 100)), 3)
                   - coalesce((select sum(case d.kind when 'use' then x.quantity else -x.quantity end) from toll_doc_lines x join toll_docs d on d.id = x.doc_id where d.production_order_id = o.id and d.kind in ('use', 'restore') and x.item_id = m.item_id), 0)
            from production_orders o join toll_orders t on t.id = o.toll_order_id join production_order_lines pl on pl.order_id = o.id join toll_order_lines l on l.order_id = t.id and l.item_id = pl.item_id
            join toll_order_materials m on m.line_id = l.id and m.supplied where o.company_id = @companyId and o.status = 'open' group by o.id, t.id, m.item_id
            """, new { companyId }, tx)).Where(n => n.Qty > 0 && starts.ContainsKey(n.Mo)).ToList();
        if (need.Count == 0) return [];
        var have = (await StockAsync(conn, tx, companyId, [.. need.Select(n => n.Toll).Distinct()], DateTime.Today)).GroupBy(s => (s.OrderId, s.ItemId)).ToDictionary(g => g.Key, g => g.Sum(s => s.Quantity));
        var r = new List<(int, int, string, int, decimal, DateTime?)>();
        foreach (var n in need.OrderBy(n => starts[n.Mo]).ThenBy(n => n.Mo))
        {
            var got = Math.Min(n.Qty, have.GetValueOrDefault((n.Toll, n.Item)));
            have[(n.Toll, n.Item)] = have.GetValueOrDefault((n.Toll, n.Item)) - got;
            if (n.Qty > got) r.Add((n.Mo, n.Toll, n.No, n.Item, n.Qty - got, n.Expected));
        }
        return r;
    }
}
