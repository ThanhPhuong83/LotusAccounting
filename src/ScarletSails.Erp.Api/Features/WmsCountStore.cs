using System.Data;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Đếm trên máy cầm tay (đợt 3, 309): biên bản kiểm kê theo vị trí (149) và đếm luân phiên theo vị trí (169) đang kiểm của kho bật quản lý theo việc hiện trên máy.
/// Nhân viên quét vị trí → quét hàng (lô, serial) → số đếm; máy không hiện số sổ sách (đếm mù). Số thực tế của dòng biên bản (mặt hàng × vị trí) = tổng các lần quét;
/// "Xong ô" ghi 0 cho mặt hàng sổ sách có ở ô mà không quét thấy. Xử lý chênh lệch vẫn ở màn kiểm kê.
/// </summary>
public static class WmsCountStore
{
    private sealed record Head(int Id, string No, DateTime Date, int WarehouseId, string Status, bool ByBin, bool Cycle);

    private static async Task<Head> LockAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int id, int? warehouseId)
    {
        var h = await conn.QuerySingleOrDefaultAsync<Head>("""
            select id as "Id", stocktake_no as "No", stocktake_date::timestamp as "Date", warehouse_id as "WarehouseId", status as "Status", by_bin as "ByBin", cycle as "Cycle"
            from stocktakes where id = @id and company_id = @companyId and (@warehouseId::int is null or warehouse_id = @warehouseId) for update
            """, new { id, companyId, warehouseId }, tx) ?? throw new ErpException("Không tìm thấy biên bản kiểm kê.", 404);
        if (!h.ByBin) throw new ErpException("Biên bản không kiểm kê theo vị trí — nhập số đếm ở màn kiểm kê.");
        if (h.Status != "draft") throw new ErpException($"Biên bản {h.No} đã xử lý chênh lệch.", 409);
        return h;
    }

    /// <summary>Biên bản theo vị trí của kho (mặc định đang kiểm) kèm tiến độ: số ô cần đếm / đã đếm xong, số dòng đã có số đếm, lần quét gần nhất.</summary>
    public static Task<IEnumerable<dynamic>> ListAsync(IDbConnection conn, int companyId, int warehouseId, bool all)
        => conn.QueryAsync("""
            select s.id, s.stocktake_no, s.stocktake_date, s.description, s.cycle, s.blind, s.status,
                   (select count(distinct l.bin_id) from stocktake_lines l where l.stocktake_id = s.id and l.bin_id is not null)::int as bins,
                   (select count(*) from wms_count_bins c where c.stocktake_id = s.id)::int as bins_done,
                   (select count(*) from stocktake_lines l where l.stocktake_id = s.id)::int as lines,
                   (select count(*) from stocktake_lines l where l.stocktake_id = s.id and l.actual_qty is not null)::int as counted,
                   (select count(*) from stocktake_lines l where l.stocktake_id = s.id and l.bin_id is null and l.actual_qty is null)::int as unbinned_open,
                   (select count(*) from wms_count_scans x where x.stocktake_id = s.id)::int as scans,
                   (select max(x.scanned_at) from wms_count_scans x where x.stocktake_id = s.id) as last_scan
            from stocktakes s
            where s.company_id = @companyId and s.warehouse_id = @warehouseId and s.by_bin and (s.status = 'draft' or (@all and s.stocktake_date > current_date - 90))
            order by s.status, s.stocktake_date desc, s.id desc
            """, new { companyId, warehouseId, all });

    /// <summary>
    /// Vị trí cần đếm của biên bản theo thứ tự đi: vị trí có trên dòng biên bản, đã quét hoặc đã đếm xong; kiểm kê toàn kho (không phải đếm luân phiên) thêm mọi vị trí
    /// đang dùng của kho (đếm cả ô sổ sách trống để tìm hàng để nhầm chỗ). Không trả số sổ sách.
    /// </summary>
    public static async Task<List<dynamic>> BinsAsync(IDbConnection conn, int stocktakeId)
        => (await conn.QueryAsync("""
            with s as (select id, warehouse_id, cycle from stocktakes where id = @stocktakeId),
            b as (
                select l.bin_id from stocktake_lines l where l.stocktake_id = @stocktakeId and l.bin_id is not null
                union select bin_id from wms_count_scans where stocktake_id = @stocktakeId
                union select bin_id from wms_count_bins where stocktake_id = @stocktakeId
                union select wb.id from warehouse_bins wb join s on s.warehouse_id = wb.warehouse_id where not s.cycle and wb.is_active)
            select wb.id as bin_id, wb.code as bin_code, z.kind as zone_kind, wb.walk_seq,
                   exists(select 1 from stocktake_lines l where l.stocktake_id = @stocktakeId and l.bin_id = wb.id) as expected,
                   c.done_at, k.name as done_by,
                   (select count(*) from wms_count_scans x where x.stocktake_id = @stocktakeId and x.bin_id = wb.id)::int as scans
            from b join warehouse_bins wb on wb.id = b.bin_id left join wms_zones z on z.id = wb.zone_id
            left join wms_count_bins c on c.stocktake_id = @stocktakeId and c.bin_id = wb.id left join shopfloor_workers k on k.id = c.worker_id
            order by wb.walk_seq nulls last, wb.code
            """, new { stocktakeId })).ToList();

    /// <summary>Các lần quét của biên bản (lọc theo vị trí), mới nhất trước.</summary>
    public static Task<IEnumerable<dynamic>> ScansAsync(IDbConnection conn, int stocktakeId, int? binId)
        => conn.QueryAsync("""
            select x.id, x.bin_id, b.code as bin_code, x.item_id, i.code as item_code, i.name as item_name, i.unit, x.lot_no, x.serial_no, x.quantity,
                   k.name as worker_name, d.code as device_code, x.scanned_at
            from wms_count_scans x join warehouse_bins b on b.id = x.bin_id join items i on i.id = x.item_id
            left join shopfloor_workers k on k.id = x.worker_id left join wms_devices d on d.id = x.device_id
            where x.stocktake_id = @stocktakeId and (@binId::int is null or x.bin_id = @binId)
            order by x.scanned_at desc, x.id desc
            """, new { stocktakeId, binId });

    /// <summary>Số thực tế của dòng mặt hàng × vị trí = tổng lần quét; chưa có dòng thì thêm (tồn sổ sách theo ngày kiểm kê); hết lần quét thì để trống lại.</summary>
    private static async Task SetLineAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, Head h, int binId, int itemId)
    {
        var sum = await conn.ExecuteScalarAsync<decimal?>("select sum(quantity) from wms_count_scans where stocktake_id = @Id and bin_id = @binId and item_id = @itemId",
            new { h.Id, binId, itemId }, tx);
        if (await conn.ExecuteAsync("update stocktake_lines set actual_qty = @sum where stocktake_id = @Id and item_id = @itemId and bin_id = @binId",
                new { sum, h.Id, itemId, binId }, tx) > 0 || sum is null) return;
        var sys = (await StockEndpoints.SystemLinesAsync(conn, tx, companyId, h.WarehouseId, h.Date, true, null, itemId)).FirstOrDefault(x => x.BinId == binId);
        await conn.ExecuteAsync("""
            insert into stocktake_lines(stocktake_id, item_id, bin_id, system_qty, system_value, actual_qty, note) values (@Id, @itemId, @binId, @q, @v, @sum, 'Đếm trên máy cầm tay')
            """, new { h.Id, itemId, binId, q = sys?.Qty ?? 0, v = sys?.Value ?? 0, sum }, tx);
    }

    private static async Task EnsureBinOpenAsync(IDbConnection conn, IDbTransaction tx, int stocktakeId, int binId, string binCode)
    {
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from wms_count_bins where stocktake_id = @stocktakeId and bin_id = @binId)", new { stocktakeId, binId }, tx))
            throw new ErpException($"Ô {binCode} đã đếm xong — văn phòng cho đếm lại nếu cần.", 409);
    }

    /// <summary>
    /// Một lần quét đếm: vị trí của kho, chưa đếm xong; mặt hàng tồn kho của đơn vị (đếm luân phiên: phải có trong biên bản); theo dõi lô thì ghi lô; theo dõi serial
    /// thì mỗi lần một serial, không trùng trong biên bản. Cập nhật số thực tế của dòng.
    /// </summary>
    public static async Task<object> ScanAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int warehouseId, int deviceId, int workerId, int stocktakeId,
        string? binCode, int itemId, string? lotNo, string? serial, decimal quantity, Guid clientId)
    {
        if (await conn.ExecuteScalarAsync<long?>("select id from wms_count_scans where client_id = @clientId", new { clientId }, tx) is long same)
            return new { id = same, repeated = true };
        var h = await LockAsync(conn, tx, companyId, stocktakeId, warehouseId);
        var bin = await WmsStore.FindBinAsync(conn, tx, companyId, warehouseId, binCode);
        await EnsureBinOpenAsync(conn, tx, h.Id, bin.Id, bin.Code);
        var it = await conn.QuerySingleOrDefaultAsync<(int Id, string Code, bool Lot, bool Serial, string Type)>(
            "select id, code, track_lot, track_serial, item_type from items where id = @itemId and company_id = @companyId", new { itemId, companyId }, tx);
        if (it.Id == 0 || it.Type == "service") throw new ErpException("Mặt hàng không hợp lệ (phải là hàng tồn kho của đơn vị).");
        if (h.Cycle && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from stocktake_lines where stocktake_id = @Id and item_id = @itemId)", new { h.Id, itemId }, tx))
            throw new ErpException($"{it.Code} không thuộc lần đếm luân phiên {h.No} — chỉ đếm các mặt hàng của biên bản.");
        if (quantity <= 0 || decimal.Round(quantity, 3) != quantity) throw new ErpException("Số đếm lớn hơn 0, tối đa 3 số lẻ.");
        var lot = string.IsNullOrWhiteSpace(lotNo) ? null : lotNo.Trim();
        if (lot is { Length: > 60 }) throw new ErpException("Số lô tối đa 60 ký tự.");
        if (it.Lot && lot is null) throw new ErpException($"{it.Code} theo dõi lô — quét nhãn lô hoặc nhập số lô.");
        if (!it.Lot) lot = null;
        var ser = string.IsNullOrWhiteSpace(serial) ? null : serial.Trim();
        if (it.Serial)
        {
            if (ser is null) throw new ErpException($"{it.Code} theo dõi serial — quét serial từng cái.");
            if (ser.Length > 100) throw new ErpException("Serial tối đa 100 ký tự.");
            if (quantity != 1) throw new ErpException("Hàng theo dõi serial: mỗi lần quét một serial.");
            if (await conn.ExecuteScalarAsync<string?>("""
                    select b.code from wms_count_scans x join warehouse_bins b on b.id = x.bin_id where x.stocktake_id = @Id and x.item_id = @itemId and upper(x.serial_no) = upper(@ser)
                    """, new { h.Id, itemId, ser }, tx) is { } where)
                throw new ErpException($"Serial {ser} đã đếm ở ô {where}.");
        }
        else ser = null;
        var id = await conn.ExecuteScalarAsync<long>("""
            insert into wms_count_scans(company_id, stocktake_id, bin_id, item_id, lot_no, serial_no, quantity, worker_id, device_id, client_id)
            values (@companyId, @Id, @bin, @itemId, @lot, @ser, @quantity, @workerId, @deviceId, @clientId) returning id
            """, new { companyId, h.Id, bin = bin.Id, itemId, lot, ser, quantity, workerId, deviceId, clientId }, tx);
        await SetLineAsync(conn, tx, companyId, h, bin.Id, itemId);
        var total = await conn.ExecuteScalarAsync<decimal>("select coalesce(sum(quantity), 0) from wms_count_scans where stocktake_id = @Id and bin_id = @bin and item_id = @itemId",
            new { h.Id, bin = bin.Id, itemId }, tx);
        return new { id, bin_code = bin.Code, item_code = it.Code, total };
    }

    /// <summary>Bỏ một lần quét nhầm (ô chưa đếm xong).</summary>
    public static async Task RemoveScanAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int warehouseId, int stocktakeId, long scanId)
    {
        var h = await LockAsync(conn, tx, companyId, stocktakeId, warehouseId);
        var s = await conn.QuerySingleOrDefaultAsync<(long Id, int Bin, int Item, string Code)>("""
            select x.id, x.bin_id, x.item_id, b.code from wms_count_scans x join warehouse_bins b on b.id = x.bin_id where x.id = @scanId and x.stocktake_id = @Id
            """, new { scanId, h.Id }, tx);
        if (s.Id == 0) throw new ErpException("Không tìm thấy lần quét.", 404);
        await EnsureBinOpenAsync(conn, tx, h.Id, s.Bin, s.Code);
        await conn.ExecuteAsync("delete from wms_count_scans where id = @scanId", new { scanId }, tx);
        await SetLineAsync(conn, tx, companyId, h, s.Bin, s.Item);
    }

    /// <summary>Xong ô: mặt hàng sổ sách có ở ô mà chưa có số đếm thì ghi 0 (ô trống: mọi dòng của ô ghi 0). Gọi lại không đổi gì.</summary>
    public static async Task<object> BinDoneAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int warehouseId, int stocktakeId, string? binCode, int workerId)
    {
        var h = await LockAsync(conn, tx, companyId, stocktakeId, warehouseId);
        var bin = await WmsStore.FindBinAsync(conn, tx, companyId, warehouseId, binCode);
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from wms_count_bins where stocktake_id = @Id and bin_id = @bin)", new { h.Id, bin = bin.Id }, tx))
            return new { bin_code = bin.Code, zeroed = 0, repeated = true };
        var zeroed = await conn.ExecuteAsync("update stocktake_lines set actual_qty = 0 where stocktake_id = @Id and bin_id = @bin and actual_qty is null", new { h.Id, bin = bin.Id }, tx);
        await conn.ExecuteAsync("insert into wms_count_bins(stocktake_id, bin_id, worker_id) values (@Id, @bin, @workerId)", new { h.Id, bin = bin.Id, workerId }, tx);
        return new { bin_code = bin.Code, zeroed };
    }

    /// <summary>
    /// Văn phòng cho đếm lại một ô: xoá các lần quét và trạng thái "đã đếm xong" của ô; dòng của ô để trống số thực tế (dòng chỉ do máy thêm — sổ sách 0 — thì bỏ).
    /// </summary>
    public static async Task RecountAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int stocktakeId, int binId)
    {
        var h = await LockAsync(conn, tx, companyId, stocktakeId, null);
        var items = (await conn.QueryAsync<int>("select distinct item_id from wms_count_scans where stocktake_id = @Id and bin_id = @binId", new { h.Id, binId }, tx)).ToArray();
        await conn.ExecuteAsync("""
            delete from wms_count_scans where stocktake_id = @Id and bin_id = @binId;
            delete from wms_count_bins where stocktake_id = @Id and bin_id = @binId;
            delete from stocktake_lines where stocktake_id = @Id and bin_id = @binId and system_qty = 0 and item_id = any(@items);
            update stocktake_lines set actual_qty = null where stocktake_id = @Id and bin_id = @binId;
            """, new { h.Id, binId, items }, tx);
        var code = await conn.ExecuteScalarAsync<string>("select code from warehouse_bins where id = @binId", new { binId }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "recount", "stocktake", h.Id, $"{h.No}: đếm lại ô {code}");
    }
}
