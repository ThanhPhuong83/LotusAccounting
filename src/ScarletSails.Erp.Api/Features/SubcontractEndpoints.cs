using System.Data;
using System.Globalization;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record SubcontractSettingsInput(string? WipAccount, string? ClaimAccount);
/// <param name="PerUnit">NVL cho một đơn vị thành phẩm (đã gồm hao hụt).</param>
public sealed record SubcontractNormInput(int MaterialId, decimal PerUnit);
/// <param name="Id">Dòng đã có của lệnh (sửa); trống = dòng mới.</param>
/// <param name="Materials">Định mức NVL; null = lấy theo định mức mặt hàng (kể cả hao hụt).</param>
public sealed record SubcontractLineInput(int? Id, int ItemId, decimal Quantity, decimal FeePrice, string? Note, List<SubcontractNormInput>? Materials);
public sealed record SubcontractOrderInput(DateTime OrderDate, DateTime? DueDate, int PartnerId, int WarehouseId, int FinishedWarehouseId, int? FeeItemId,
    string? WipAccount, int? JobId, string? Description, List<SubcontractLineInput>? Lines);
public sealed record SubcontractCancelInput(string? Reason);
/// <param name="BinId">Vị trí lấy hàng trong kho xuất.</param>
/// <param name="ToBinId">Vị trí để hàng trong kho nhận.</param>
public sealed record SubcontractStockLineInput(int ItemId, decimal Quantity, long? SourceLineId = null, int? SourceOpeningId = null, List<string>? Serials = null,
    int? BinId = null, int? ToBinId = null);
/// <param name="Direction">out: giao NVL từ <paramref name="WarehouseId"/> sang kho tại bên gia công; back: nhận lại NVL về <paramref name="WarehouseId"/>.</param>
public sealed record SubcontractTransferInput(string Direction, DateTime Date, int WarehouseId, string? Note, bool Post, List<SubcontractStockLineInput>? Lines);
public sealed record SubcontractUseInput(int MaterialId, decimal Quantity, long? SourceLineId = null, int? SourceOpeningId = null, List<string>? Serials = null);
/// <param name="FeeAmount">Phí gia công của dòng (VND, chưa thuế); trống = SL × đơn giá phí của lệnh.</param>
/// <param name="Materials">NVL tiêu hao; null = định mức của lệnh × SL nhận.</param>
public sealed record SubcontractReceiptLineInput(int OrderLineId, decimal Quantity, decimal? FeeAmount, string? LotNo = null, DateTime? ExpiryDate = null,
    List<string>? Serials = null, int? BinId = null, List<SubcontractUseInput>? Materials = null);
public sealed record SubcontractCostInput(string? Description, string? Account, int? PartnerId, decimal Amount);
public sealed record SubcontractReceiptInput(DateTime Date, int? WarehouseId, string? Note, bool Post, List<SubcontractReceiptLineInput>? Lines,
    List<SubcontractCostInput>? Costs = null);
/// <param name="Serials">Serial của NVL theo dõi serial ứng với cách xử lý này.</param>
/// <param name="ToBinId">Nhận lại kho: vị trí để hàng trong kho nhận lại.</param>
/// <param name="Lots">NVL theo lô / đích danh: lô chọn tay, tổng số lượng = số lượng dòng; trống = tự chọn nhập trước xuất trước.</param>
public sealed record SubcontractSettleLineInput(int MaterialId, string? Treatment, decimal Quantity, List<string>? Serials = null, int? ToBinId = null,
    List<SubcontractLotInput>? Lots = null);
public sealed record SubcontractLotInput(decimal Quantity, long? SourceLineId = null, int? SourceOpeningId = null);
public sealed record SubcontractSettleInput(DateTime Date, string? Note, int? ReturnWarehouseId, bool Post, List<SubcontractSettleLineInput>? Lines);

/// <summary>
/// Gia công ngoài (161): lệnh gia công (thành phẩm, phí gia công, định mức NVL), giao / nhận lại NVL bằng phiếu chuyển kho sang kho tại bên gia công,
/// lần nhận thành phẩm (tiêu hao NVL theo định mức sửa được → phiếu xuất Nợ TK tập hợp; phí gia công → hoá đơn mua dịch vụ chưa nhận hoá đơn; chi phí
/// khác → phiếu kế toán; phiếu nhập thành phẩm Có TK tập hợp đúng bằng tổng), quyết toán NVL còn lại (nhận lại / bắt bồi thường / tính vào giá thành).
/// </summary>
public static class SubcontractEndpoints
{
    private sealed record OrderRow(int Id, string OrderNo, DateTime OrderDate, DateTime? DueDate, int PartnerId, int WarehouseId, int FinishedWarehouseId,
        int? FeeItemId, string WipAccount, int? JobId, string? Description, string Status);
    private sealed record LineRow(int Id, int LineNo, int ItemId, decimal Quantity, decimal FeePrice, string? Note);
    private sealed record NormRow(int LineId, int MaterialId, decimal PerUnit);
    private sealed record ReceiptRow(int Id, int OrderId, int ReceiptNo, DateTime ReceiptDate, int WarehouseId, long? OutVoucherId, long? InVoucherId,
        long? FeeVoucherId, long? CostVoucherId);
    private sealed record SettlementRow(int Id, int OrderId, DateTime SettleDate, long? ReturnVoucherId, long? ClaimVoucherId, long? OutVoucherId, long? CostVoucherId);
    internal sealed record ItemRow(int Id, string Code, string Name, string Unit, string ItemType, bool TrackSerial, bool Specific);
    /// <summary>Dòng xuất / chuyển kho trước khi lập phiếu; Tag = chỉ số dòng gốc (chia lô giữ Tag).</summary>
    internal sealed record StockLine(int ItemId, decimal Quantity, int WarehouseId, long? SourceLineId = null, int? SourceOpeningId = null,
        List<string>? Serials = null, int? BinId = null, int Tag = 0, int? ToBinId = null);
    private sealed record CostRow(string? Description, string Account, int? PartnerId, decimal Amount);

    private const string OrderCols = """
        id as "Id", order_no as "OrderNo", order_date::timestamp as "OrderDate", due_date::timestamp as "DueDate", partner_id as "PartnerId",
        warehouse_id as "WarehouseId", finished_warehouse_id as "FinishedWarehouseId", fee_item_id as "FeeItemId", wip_account as "WipAccount",
        job_id as "JobId", description as "Description", status as "Status"
        """;

    private const string ReceiptColsR = """
        r.id as "Id", r.order_id as "OrderId", r.receipt_no as "ReceiptNo", r.receipt_date::timestamp as "ReceiptDate", r.warehouse_id as "WarehouseId",
        r.out_voucher_id as "OutVoucherId", r.in_voucher_id as "InVoucherId", r.fee_voucher_id as "FeeVoucherId", r.cost_voucher_id as "CostVoucherId"
        """;

    private static string? Clean(string? s, int max, string label)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Trim();
        return t.Length <= max ? t : throw new ErpException($"{label} tối đa {max} ký tự.");
    }

    private static string D(DateTime d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static void Qty(decimal q, string label)
    {
        if (q <= 0 || decimal.Round(q, 3) != q) throw new ErpException($"{label}: số lượng phải lớn hơn 0, tối đa 3 số lẻ.");
    }

    internal static async Task<(string Wip, string Claim)> SettingsAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
    {
        var r = await conn.QuerySingleOrDefaultAsync<(string Wip, string Claim)>(
            "select subcontract_wip_account, subcontract_claim_account from company_settings where company_id = @companyId", new { companyId }, tx);
        return r.Wip is null ? ("154", "1388") : r;
    }

    private static async Task EnsureDetailAccount(IDbConnection conn, IDbTransaction? tx, int companyId, string account, string label)
    {
        if (!await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from accounts a where a.company_id = @companyId and a.code = @account and a.is_active
                    and not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code))
                """, new { companyId, account }, tx))
            throw new ErpException($"TK {label} {account} không có trong hệ thống tài khoản hoặc không phải TK chi tiết đang dùng.");
    }

    // ================================================================== khoá / đồng bộ (gọi từ TradeService, VoucherService)

    /// <summary>Chứng từ do gia công ngoài lập (giao / nhận lại NVL, lần nhận thành phẩm, quyết toán) chỉ sửa / xoá qua màn Gia công ngoài.</summary>
    internal static async Task EnsureVoucherFreeAsync(IDbConnection conn, IDbTransaction tx, long voucherId)
    {
        if (await conn.ExecuteScalarAsync<string?>("""
                select o.order_no from vouchers v join subcontract_orders o on o.id = v.subcontract_order_id where v.id = @voucherId
                """, new { voucherId }, tx) is { } no)
            throw new ErpException($"Chứng từ này do lệnh gia công {no} lập — sửa / xoá ở màn Gia công ngoài (xoá lần giao / nhận, huỷ quyết toán).", 409);
    }

    /// <summary>
    /// Sau khi tính lại giá xuất kho: phiếu nhập thành phẩm của lần nhận trong khoảng ngày lấy lại giá trị = NVL tiêu hao (giá xuất mới) + phí gia công +
    /// chi phí khác; chứng từ chi phí mua của quyết toán (NVL tính vào giá thành) lấy lại số tiền = giá trị NVL xuất. Trả true nếu có chứng từ thay đổi.
    /// </summary>
    internal static Task<bool> SyncAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, DateTime from, DateTime to)
        => SyncCoreAsync(conn, tx, companyId, userId, from, to, null, null);

    /// <summary>Một lần nhận / một quyết toán: lấy lại giá trị theo giá xuất hiện tại (trước khi ghi sổ bộ phiếu nháp).</summary>
    internal static Task SyncReceiptAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int receiptId)
        => SyncCoreAsync(conn, tx, companyId, userId, null, null, receiptId, 0);

    internal static Task SyncSettlementAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int settlementId)
        => SyncCoreAsync(conn, tx, companyId, userId, null, null, 0, settlementId);

    private static async Task<bool> SyncCoreAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, DateTime? from, DateTime? to,
        int? receiptId, int? settlementId)
    {
        var changed = false;
        var receipts = (await conn.QueryAsync<ReceiptRow>($"""
            select {ReceiptColsR}
            from subcontract_receipts r join subcontract_orders o on o.id = r.order_id join vouchers v on v.id = r.in_voucher_id
            where o.company_id = @companyId and (@from::date is null or v.posting_date between @from::date and @to::date) and (@receiptId::int is null or r.id = @receiptId)
            order by v.posting_date, r.id
            """, new { companyId, from, to, receiptId }, tx)).ToList();
        foreach (var r in receipts)
        {
            var target = await ReceiptValuesAsync(conn, tx, r);
            var current = (await conn.QueryAsync<(long Id, int LineNo, decimal Qty, decimal Price)>(
                "select id, line_no, quantity, unit_price from trade_lines where voucher_id = @id order by line_no", new { id = r.InVoucherId }, tx)).ToList();
            var diff = false;
            foreach (var c in current)
            {
                if (!target.TryGetValue(c.LineNo, out var value)) continue;
                var (price, _) = Assembly.PriceFor(value, c.Qty);
                if (price == c.Price) continue;
                await conn.ExecuteAsync("update trade_lines set unit_price = @price where id = @id", new { price, id = c.Id }, tx);
                diff = true;
            }
            if (!diff) continue;
            var posted = await conn.ExecuteScalarAsync<string>("select status from vouchers where id = @id", new { id = r.InVoucherId }, tx) == "posted";
            await TradeService.RebuildInTxAsync(conn, tx, companyId, userId, r.InVoucherId!.Value, posted);
            changed = true;
        }
        var settlements = (await conn.QueryAsync<(long Out, long Cost)>("""
            select s.out_voucher_id, s.cost_voucher_id
            from subcontract_settlements s join subcontract_orders o on o.id = s.order_id join vouchers v on v.id = s.cost_voucher_id
            where o.company_id = @companyId and s.out_voucher_id is not null and (@from::date is null or v.posting_date between @from::date and @to::date)
              and (@settlementId::int is null or s.id = @settlementId)
            """, new { companyId, from, to, settlementId }, tx)).ToList();
        foreach (var s in settlements)
        {
            var amount = decimal.Round(await conn.ExecuteScalarAsync<decimal>(
                "select coalesce(sum(cost_amount), 0) from trade_lines where voucher_id = @id", new { id = s.Out }, tx), 0, MidpointRounding.AwayFromZero);
            var cur = await conn.ExecuteScalarAsync<decimal>("select coalesce(sum(amount), 0) from trade_costs where voucher_id = @id", new { id = s.Cost }, tx);
            if (amount <= 0 || amount == cur) continue;
            await conn.ExecuteAsync("update trade_costs set amount = @amount, vat_amount = 0 where voucher_id = @id and line_no = 1", new { amount, id = s.Cost }, tx);
            var posted = await conn.ExecuteScalarAsync<string>("select status from vouchers where id = @id", new { id = s.Cost }, tx) == "posted";
            await TradeService.RebuildInTxAsync(conn, tx, companyId, userId, s.Cost, posted);
            changed = true;
        }
        return changed;
    }

    /// <summary>Giá trị từng dòng thành phẩm (theo số dòng phiếu nhập) của lần nhận: NVL (giá xuất hiện tại) + phí (dòng hoá đơn) + chi phí khác.</summary>
    private static async Task<Dictionary<int, decimal>> ReceiptValuesAsync(IDbConnection conn, IDbTransaction tx, ReceiptRow r)
    {
        var lines = (await conn.QueryAsync<(int Id, int LineNo, decimal Fee)>(
            "select id, line_no, fee_amount from subcontract_receipt_lines where receipt_id = @id order by line_no", new { id = r.Id }, tx)).ToList();
        var mats = (await conn.QueryAsync<(int LineId, decimal Cost)>("""
            select m.receipt_line_id, coalesce(sum(t.cost_amount), 0)
            from subcontract_receipt_materials m join subcontract_receipt_lines rl on rl.id = m.receipt_line_id
            join trade_lines t on t.voucher_id = @outId and t.line_no = m.line_no
            where rl.receipt_id = @id group by m.receipt_line_id
            """, new { id = r.Id, outId = r.OutVoucherId ?? 0 }, tx)).ToDictionary(x => x.LineId, x => x.Cost);
        // Phí: dòng hoá đơn thứ k = dòng thành phẩm có phí thứ k (giá trị theo hoá đơn — lệch làm tròn đơn giá vẫn khớp TK tập hợp).
        var feeLines = r.FeeVoucherId is long fv
            ? (await conn.QueryAsync<decimal>("select net_vnd from trade_lines where voucher_id = @fv order by line_no", new { fv }, tx)).ToList()
            : [];
        var withFee = lines.Where(l => l.Fee > 0).Select(l => l.Id).ToList();
        decimal FeeOf(int id) => withFee.IndexOf(id) is var k and >= 0 && k < feeLines.Count ? feeLines[k] : 0;
        var extra = r.CostVoucherId is long cv
            ? await conn.ExecuteScalarAsync<decimal>("select coalesce(sum(amount), 0) from subcontract_receipt_costs where receipt_id = @id", new { id = r.Id }, tx)
            : 0;
        var values = SubcontractRules.ProductValues(lines.Select(l => (mats.GetValueOrDefault(l.Id), FeeOf(l.Id))).ToList(), extra);
        return lines.Select((l, k) => (l.LineNo, values[k])).ToDictionary(x => x.LineNo, x => x.Item2);
    }

    // ================================================================== số dư NVL tại bên gia công

    /// <summary>NVL theo lệnh: đã giao, đã nhận lại, đã tiêu hao, đã quyết toán (tới ngày; bỏ lần nhận / quyết toán đang sửa).</summary>
    private static async Task<Dictionary<int, List<SubcontractBalance>>> BalancesAsync(IDbConnection conn, IDbTransaction? tx, int[] orderIds, DateTime? date = null,
        int? exceptReceipt = null, bool withSettlement = true)
    {
        var rows = await conn.QueryAsync<(int OrderId, int ItemId, decimal Sent, decimal Back, decimal Used, decimal Settled)>("""
            select order_id, item_id, sum(sent), sum(back), sum(used), sum(settled) from (
                select t.order_id, l.item_id, case when t.direction = 'out' then l.quantity else 0 end as sent,
                       case when t.direction = 'back' then l.quantity else 0 end as back, 0::numeric as used, 0::numeric as settled
                from subcontract_transfers t join trade_lines l on l.voucher_id = t.voucher_id join vouchers v on v.id = t.voucher_id
                where t.order_id = any(@orderIds) and (@date::date is null or v.posting_date <= @date::date)
                union all
                select r.order_id, m.material_id, 0, 0, m.quantity, 0
                from subcontract_receipts r join subcontract_receipt_lines rl on rl.receipt_id = r.id join subcontract_receipt_materials m on m.receipt_line_id = rl.id
                where r.order_id = any(@orderIds) and (@date::date is null or r.receipt_date <= @date::date) and r.id is distinct from @exceptReceipt
                union all
                select s.order_id, sl.material_id, 0, 0, 0, sl.quantity
                from subcontract_settlements s join subcontract_settlement_lines sl on sl.settlement_id = s.id
                where @withSettlement and s.order_id = any(@orderIds) and (@date::date is null or s.settle_date <= @date::date)
            ) x group by order_id, item_id
            """, new { orderIds, date, exceptReceipt, withSettlement }, tx);
        return rows.GroupBy(r => r.OrderId).ToDictionary(g => g.Key,
            g => g.Select(r => new SubcontractBalance(r.ItemId, r.Sent, r.Back, r.Used, r.Settled)).ToList());
    }

    private static async Task<Dictionary<int, decimal>> ReceivedAsync(IDbConnection conn, IDbTransaction? tx, int orderId, int? exceptReceipt = null)
        => (await conn.QueryAsync<(int LineId, decimal Qty)>("""
            select rl.order_line_id, sum(rl.quantity) from subcontract_receipt_lines rl join subcontract_receipts r on r.id = rl.receipt_id
            where r.order_id = @orderId and r.id is distinct from @exceptReceipt group by rl.order_line_id
            """, new { orderId, exceptReceipt }, tx)).ToDictionary(x => x.LineId, x => x.Qty);

    // ================================================================== nạp

    private static async Task<OrderRow> LoadAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int id, bool forUpdate = false)
        => await conn.QuerySingleOrDefaultAsync<OrderRow>($"select {OrderCols} from subcontract_orders where id = @id and company_id = @companyId {(forUpdate ? "for update" : "")}",
               new { id, companyId }, tx)
           ?? throw new ErpException("Không tìm thấy lệnh gia công.", 404);

    private static async Task<List<LineRow>> LinesAsync(IDbConnection conn, IDbTransaction? tx, int orderId)
        => (await conn.QueryAsync<LineRow>("""
            select id as "Id", line_no as "LineNo", item_id as "ItemId", quantity as "Quantity", fee_price as "FeePrice", note as "Note"
            from subcontract_order_lines where order_id = @orderId order by line_no
            """, new { orderId }, tx)).ToList();

    private static async Task<List<NormRow>> NormsAsync(IDbConnection conn, IDbTransaction? tx, int orderId)
        => (await conn.QueryAsync<NormRow>("""
            select m.line_id as "LineId", m.material_id as "MaterialId", m.per_unit as "PerUnit"
            from subcontract_order_materials m join subcontract_order_lines l on l.id = m.line_id where l.order_id = @orderId order by l.line_no, m.line_no
            """, new { orderId }, tx)).ToList();

    internal static async Task<Dictionary<int, ItemRow>> ItemsAsync(IDbConnection conn, IDbTransaction? tx, int companyId, IEnumerable<int> ids)
        => (await conn.QueryAsync<ItemRow>("""
            select id as "Id", code as "Code", name as "Name", unit as "Unit", item_type as "ItemType", track_serial as "TrackSerial",
                   (cost_method = 'specific' or track_lot) as "Specific"
            from items where company_id = @companyId and id = any(@ids)
            """, new { companyId, ids = ids.Distinct().ToArray() }, tx)).ToDictionary(x => x.Id);

    /// <summary>Định mức gia công ngoài của sản phẩm tại ngày lệnh (263); chưa khai thì dùng định mức sản xuất.</summary>
    private static async Task<List<(int MaterialId, decimal PerUnit)>> BomAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int productId, DateTime date)
    {
        var norms = await BomStore.DefaultAsync(conn, tx, companyId, date, [productId], "subcontract");
        if (norms.Count == 0) norms = await BomStore.DefaultAsync(conn, tx, companyId, date, [productId]);
        return norms.Select(n => (n.MaterialId, n.PerUnit)).Where(x => x.PerUnit > 0).ToList();
    }

    private static Task EnsureOpen(OrderRow o)
        => o.Status == "open" ? Task.CompletedTask
            : throw new ErpException($"Lệnh gia công {o.OrderNo} đã {(o.Status == "closed" ? "quyết toán" : "huỷ")} — không thay đổi được.");

    // ================================================================== map

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/subcontract").RequireAuthorization().CompanyScope();

        // ---------------- tuỳ chọn
        g.MapGet("/settings", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var (wip, claim) = await SettingsAsync(conn, null, ctx.CompanyId());
            return Results.Ok(new { wip_account = wip, claim_account = claim });
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("/settings", async (HttpContext ctx, Db db, SubcontractSettingsInput i) =>
        {
            var companyId = ctx.CompanyId();
            var wip = Clean(i.WipAccount, 20, "TK") ?? throw new ErpException("Chọn TK tập hợp chi phí gia công.");
            var claim = Clean(i.ClaimAccount, 20, "TK") ?? throw new ErpException("Chọn TK phải thu bồi thường NVL thiếu / hỏng.");
            if (wip == claim) throw new ErpException("TK tập hợp và TK phải thu bồi thường phải khác nhau.");
            await using var conn = await db.OpenAsync();
            await EnsureDetailAccount(conn, null, companyId, wip, "tập hợp chi phí gia công");
            await EnsureDetailAccount(conn, null, companyId, claim, "phải thu bồi thường");
            await conn.ExecuteAsync("""
                insert into company_settings(company_id, subcontract_wip_account, subcontract_claim_account, updated_by, updated_at)
                values (@companyId, @wip, @claim, @u, now())
                on conflict (company_id) do update set subcontract_wip_account = excluded.subcontract_wip_account,
                    subcontract_claim_account = excluded.subcontract_claim_account, updated_by = excluded.updated_by, updated_at = now()
                """, new { companyId, wip, claim, u = ctx.UserId() });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", "settings", companyId,
                $"Gia công ngoài: TK tập hợp {wip} (lệnh lập từ nay), TK phải thu bồi thường {claim}");
            return Results.Ok(new { wip_account = wip, claim_account = claim });
        }).RequirePerm(Perm.SysAdmin);

        // ---------------- định mức NVL theo mặt hàng
        g.MapGet("/bom/{productId:int}", async (HttpContext ctx, Db db, int productId, DateTime? date) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var bom = await BomAsync(conn, null, companyId, productId, date ?? DateTime.Today);
            var items = await ItemsAsync(conn, null, companyId, bom.Select(b => b.MaterialId));
            return Results.Ok(bom.Select(b => new
            {
                material_id = b.MaterialId, item_code = items[b.MaterialId].Code, item_name = items[b.MaterialId].Name, unit = items[b.MaterialId].Unit, per_unit = b.PerUnit,
            }));
        }).RequirePerm(Perm.VoucherView);

        // ---------------- lệnh
        g.MapGet("/orders", async (HttpContext ctx, Db db, DateTime? from, DateTime? to, string? status, int? partnerId) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync("""
                select o.id, o.order_no, o.order_date::timestamp as order_date, o.due_date::timestamp as due_date, o.status, o.description,
                       o.partner_id, p.code as partner_code, p.name as partner_name, w.code as warehouse_code, fw.code as finished_warehouse_code,
                       (select count(*) from subcontract_order_lines l where l.order_id = o.id)::int as lines,
                       (select coalesce(sum(l.quantity), 0) from subcontract_order_lines l where l.order_id = o.id) as ordered,
                       (select coalesce(sum(rl.quantity), 0) from subcontract_receipt_lines rl join subcontract_receipts r on r.id = rl.receipt_id where r.order_id = o.id) as received,
                       (select count(*) from subcontract_receipts r where r.order_id = o.id)::int as receipts,
                       (select count(*) from subcontract_transfers t where t.order_id = o.id)::int as transfers,
                       (select coalesce(sum(rl.fee_amount), 0) from subcontract_receipt_lines rl join subcontract_receipts r on r.id = rl.receipt_id where r.order_id = o.id) as fee,
                       (select s.settle_date::timestamp from subcontract_settlements s where s.order_id = o.id) as settle_date,
                       (o.status = 'open' and o.due_date < current_date
                        and exists(select 1 from subcontract_order_lines l where l.order_id = o.id and l.quantity > coalesce((select sum(rl.quantity)
                            from subcontract_receipt_lines rl where rl.order_line_id = l.id), 0))) as overdue
                from subcontract_orders o join partners p on p.id = o.partner_id join warehouses w on w.id = o.warehouse_id
                join warehouses fw on fw.id = o.finished_warehouse_id
                where o.company_id = @companyId and (@from::date is null or o.order_date >= @from::date) and (@to::date is null or o.order_date <= @to::date)
                  and (@status::text is null or o.status = @status) and (@partnerId::int is null or o.partner_id = @partnerId)
                order by o.order_date desc, o.id desc
                """, new { companyId, from, to, status = string.IsNullOrWhiteSpace(status) ? null : status, partnerId });
            return Results.Ok(rows);
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/orders/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var o = await LoadAsync(conn, null, companyId, id);
            return Results.Ok(await DetailAsync(conn, companyId, o));
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/orders", async (HttpContext ctx, Db db, SubcontractOrderInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('subcontract:' || @companyId))", new { companyId }, tx);
            var (wip, _) = await SettingsAsync(conn, tx, companyId);
            wip = Clean(i.WipAccount, 20, "TK") ?? wip;
            var lines = await ValidOrderAsync(conn, tx, companyId, i, wip, null);
            var prefix = $"GC{i.OrderDate:yyMM}-";
            var last = await conn.ExecuteScalarAsync<int?>("""
                select max(substring(order_no from length(@prefix) + 1)::int) from subcontract_orders
                where company_id = @companyId and order_no like @prefix || '%' and substring(order_no from length(@prefix) + 1) ~ '^[0-9]+$'
                """, new { companyId, prefix }, tx) ?? 0;
            var no = SubcontractRules.Number(i.OrderDate, last);
            var oid = await conn.ExecuteScalarAsync<int>("""
                insert into subcontract_orders(company_id, order_no, order_date, due_date, partner_id, warehouse_id, finished_warehouse_id, fee_item_id, wip_account,
                                               job_id, description, created_by)
                values (@companyId, @no, @date::date, @due::date, @PartnerId, @WarehouseId, @FinishedWarehouseId, @FeeItemId, @wip, @JobId, @desc, @u) returning id
                """, new { companyId, no, date = i.OrderDate.Date, due = i.DueDate?.Date, i.PartnerId, i.WarehouseId, i.FinishedWarehouseId, i.FeeItemId, wip, i.JobId,
                desc = Clean(i.Description, 1000, "Diễn giải"), u = ctx.UserId() }, tx);
            await SaveLinesAsync(conn, tx, oid, lines);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "subcontract-order", oid, no);
            await tx.CommitAsync();
            return Results.Ok(new { id = oid, order_no = no });
        }).RequirePerm(Perm.SubcontractEdit);

        g.MapPut("/orders/{id:int}", async (HttpContext ctx, Db db, int id, SubcontractOrderInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var o = await LoadAsync(conn, tx, companyId, id, forUpdate: true);
            await EnsureOpen(o);
            var wip = Clean(i.WipAccount, 20, "TK") ?? o.WipAccount;
            var used = await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from subcontract_transfers where order_id = @id) or exists(select 1 from subcontract_receipts where order_id = @id)
                """, new { id }, tx);
            if (used && (i.PartnerId != o.PartnerId || i.WarehouseId != o.WarehouseId))
                throw new ErpException("Lệnh đã giao NVL / nhận thành phẩm — không đổi bên gia công, kho tại bên gia công được.");
            if (used && wip != o.WipAccount) throw new ErpException("Lệnh đã giao NVL / nhận thành phẩm — không đổi TK tập hợp được.");
            if (await conn.ExecuteScalarAsync<DateTime?>("""
                    select least((select min(transfer_date) from subcontract_transfers where order_id = @id), (select min(receipt_date) from subcontract_receipts where order_id = @id))::timestamp
                    """, new { id }, tx) is DateTime first && i.OrderDate.Date > first)
                throw new ErpException($"Ngày lệnh sau lần giao / nhận đầu tiên ({D(first)}).");
            var lines = await ValidOrderAsync(conn, tx, companyId, i, wip, id);
            await conn.ExecuteAsync("""
                update subcontract_orders set order_date = @date::date, due_date = @due::date, partner_id = @PartnerId, warehouse_id = @WarehouseId,
                    finished_warehouse_id = @FinishedWarehouseId, fee_item_id = @FeeItemId, wip_account = @wip, job_id = @JobId, description = @desc
                where id = @id
                """, new { id, date = i.OrderDate.Date, due = i.DueDate?.Date, i.PartnerId, i.WarehouseId, i.FinishedWarehouseId, i.FeeItemId, wip, i.JobId,
                desc = Clean(i.Description, 1000, "Diễn giải") }, tx);
            await SaveLinesAsync(conn, tx, id, lines);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "subcontract-order", id, o.OrderNo);
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.SubcontractEdit);

        g.MapDelete("/orders/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var o = await LoadAsync(conn, tx, companyId, id, forUpdate: true);
            await EnsureUnused(conn, tx, o, "xoá");
            await conn.ExecuteAsync("delete from subcontract_orders where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "subcontract-order", id, o.OrderNo);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.SubcontractEdit);

        g.MapPost("/orders/{id:int}/cancel", async (HttpContext ctx, Db db, int id, SubcontractCancelInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var o = await LoadAsync(conn, tx, companyId, id, forUpdate: true);
            await EnsureOpen(o);
            var reason = Clean(i.Reason, 500, "Lý do huỷ") ?? throw new ErpException("Nhập lý do huỷ lệnh.");
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from subcontract_receipts where order_id = @id)", new { id }, tx))
                throw new ErpException("Lệnh đã nhận thành phẩm — không huỷ được; quyết toán để đóng lệnh.");
            var bal = (await BalancesAsync(conn, tx, [id])).GetValueOrDefault(id) ?? [];
            if (bal.FirstOrDefault(b => b.Remaining != 0) is { } left)
            {
                var code = await conn.ExecuteScalarAsync<string>("select code from items where id = @m", new { m = left.MaterialId }, tx);
                throw new ErpException($"Còn {left.Remaining:0.###} {code} ở bên gia công của lệnh — nhận lại NVL trước khi huỷ lệnh.");
            }
            await conn.ExecuteAsync("update subcontract_orders set status = 'cancelled', cancel_reason = @reason where id = @id", new { id, reason }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "cancel", "subcontract-order", id, $"{o.OrderNo}: {reason}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.SubcontractEdit);

        g.MapPost("/orders/{id:int}/reopen", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var o = await LoadAsync(conn, tx, companyId, id, forUpdate: true);
            if (o.Status != "cancelled") throw new ErpException("Chỉ mở lại lệnh đã huỷ (lệnh đã quyết toán: huỷ quyết toán).");
            await conn.ExecuteAsync("update subcontract_orders set status = 'open', cancel_reason = null where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "reopen", "subcontract-order", id, o.OrderNo);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.SubcontractEdit);

        // ---------------- giao / nhận lại NVL
        g.MapPost("/orders/{id:int}/transfers", async (HttpContext ctx, Db db, TradeService trade, int id, SubcontractTransferInput i) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            if (i.Post && !ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Bạn không có quyền ghi sổ chứng từ.", 403);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var o = await LoadAsync(conn, tx, companyId, id, forUpdate: true);
            await EnsureOpen(o);
            var dir = i.Direction?.Trim().ToLowerInvariant() switch
            {
                "out" => "out",
                "back" => "back",
                _ => throw new ErpException("Chọn giao NVL cho bên gia công hoặc nhận lại NVL."),
            };
            var date = i.Date.Date;
            if (date < o.OrderDate) throw new ErpException($"Ngày {(dir == "out" ? "giao" : "nhận lại")} trước ngày lệnh ({D(o.OrderDate)}).");
            var own = await conn.QuerySingleOrDefaultAsync<(string Code, bool Sub)?>(
                "select code, is_subcontract from warehouses where id = @w and company_id = @companyId and is_active", new { w = i.WarehouseId, companyId }, tx)
                ?? throw new ErpException("Chọn kho của đơn vị (đang dùng).");
            if (own.Sub || i.WarehouseId == o.WarehouseId) throw new ErpException("Kho giao / nhận lại phải là kho của đơn vị, không phải kho tại bên gia công.");
            var src = (i.Lines ?? []).Where(l => l.Quantity != 0).ToList();
            if (src.Count == 0) throw new ErpException("Chưa có dòng NVL.");
            if (src.Count > 500) throw new ErpException("Một lần tối đa 500 dòng.");
            var items = await ItemsAsync(conn, tx, companyId, src.Select(l => l.ItemId));
            var from = dir == "out" ? i.WarehouseId : o.WarehouseId;
            var to = dir == "out" ? o.WarehouseId : i.WarehouseId;
            var lines = new List<StockLine>();
            for (var k = 0; k < src.Count; k++)
            {
                var l = src[k];
                if (!items.TryGetValue(l.ItemId, out var it)) throw new ErpException($"Dòng {k + 1}: mặt hàng không thuộc đơn vị.");
                if (it.ItemType == "service") throw new ErpException($"Dòng {k + 1}: {it.Code} là dịch vụ — chỉ giao / nhận mặt hàng có theo dõi kho.");
                Qty(l.Quantity, $"Dòng {k + 1}");
                await CheckLotAsync(conn, tx, companyId, it, l.SourceLineId, l.SourceOpeningId, $"Dòng {k + 1}");
                var serials = SerialRules.Normalize($"Dòng {k + 1}", l.Serials);
                if (serials.Count > 0 && !it.TrackSerial) throw new ErpException($"Dòng {k + 1}: {it.Code} không theo dõi serial.");
                if (l.BinId is int b && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouse_bins where id = @b and warehouse_id = @from)", new { b, from }, tx))
                    throw new ErpException($"Dòng {k + 1}: vị trí không thuộc kho xuất.");
                if (l.ToBinId is int tb && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouse_bins where id = @tb and warehouse_id = @to)", new { tb, to }, tx))
                    throw new ErpException($"Dòng {k + 1}: vị trí không thuộc kho nhận.");
                lines.Add(new StockLine(l.ItemId, l.Quantity, from, l.SourceLineId, l.SourceOpeningId, serials.Count > 0 ? serials : null, l.BinId, k, l.ToBinId));
            }
            if (dir == "back")
            {
                var bal = ((await BalancesAsync(conn, tx, [id])).GetValueOrDefault(id) ?? []).ToDictionary(b => b.MaterialId, b => b.Remaining);
                foreach (var grp in lines.GroupBy(l => l.ItemId))
                    if (grp.Sum(l => l.Quantity) > bal.GetValueOrDefault(grp.Key))
                        throw new ErpException($"{items[grp.Key].Code}: nhận lại {grp.Sum(l => l.Quantity):0.###} nhiều hơn còn ở bên gia công của lệnh ({bal.GetValueOrDefault(grp.Key):0.###}).");
            }
            lines = await AutoLotsAsync(conn, tx, companyId, lines, date, items);
            var partner = await conn.ExecuteScalarAsync<string>("select name from partners where id = @p", new { p = o.PartnerId }, tx);
            var desc = Clean(i.Note, 500, "Ghi chú") ?? (dir == "out" ? $"Giao NVL gia công cho {partner} theo lệnh {o.OrderNo}" : $"Nhận lại NVL gia công từ {partner} theo lệnh {o.OrderNo}");
            var vid = await trade.SaveInTxAsync(conn, tx, companyId, userId, new TradeInput("CK", null, date, date, o.PartnerId, null, null, null, desc, null, null, null, null,
                null, null, 0, i.Post, lines.Select(l => new TradeLineInput(l.ItemId, l.WarehouseId, to, null, l.Quantity, null, null, null, null, null, o.JobId, null,
                    l.SourceLineId, l.SourceOpeningId, Serials: l.Serials, BinId: l.BinId, ToBinId: l.ToBinId)).ToList(), "VND", 1));
            await TradeService.EnsureVoucherLotsAsync(conn, tx, companyId, vid);
            await SerialStore.EnsureAsync(conn, tx, companyId, vid, []);
            await conn.ExecuteAsync("update vouchers set subcontract_order_id = @id where id = @vid", new { id, vid }, tx);
            var tid = await conn.ExecuteScalarAsync<int>("""
                insert into subcontract_transfers(order_id, direction, transfer_date, voucher_id, note, created_by) values (@id, @dir, @date::date, @vid, @note, @userId) returning id
                """, new { id, dir, date, vid, note = Clean(i.Note, 500, "Ghi chú"), userId }, tx);
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, dir == "out" ? "dispatch" : "return", "subcontract-order", id, $"{o.OrderNo}: {no}");
            await tx.CommitAsync();
            return Results.Ok(new { id = tid, voucher_id = vid, voucher_no = no });
        }).RequirePerm(Perm.SubcontractEdit);

        g.MapDelete("/transfers/{tid:int}", async (HttpContext ctx, Db db, int tid) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var t = await conn.QuerySingleOrDefaultAsync<(int OrderId, string Direction, long? VoucherId)?>(
                "select order_id, direction, voucher_id from subcontract_transfers where id = @tid", new { tid }, tx) ?? throw new ErpException("Không tìm thấy lần giao / nhận.", 404);
            var o = await LoadAsync(conn, tx, companyId, t.OrderId, forUpdate: true);
            await EnsureOpen(o);
            string? no = null;
            if (t.VoucherId is long vid)
            {
                no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
                await EnsureVoucherRemovable(conn, tx, companyId, vid);
                await TradeService.DeleteInTxAsync(conn, tx, companyId, vid);
            }
            await conn.ExecuteAsync("delete from subcontract_transfers where id = @tid", new { tid }, tx);
            // Bỏ lần giao: phần đã tiêu hao / nhận lại không được vượt phần còn giao.
            if (((await BalancesAsync(conn, tx, [o.Id])).GetValueOrDefault(o.Id) ?? []).FirstOrDefault(b => b.Remaining < 0) is { } neg)
            {
                var code = await conn.ExecuteScalarAsync<string>("select code from items where id = @m", new { m = neg.MaterialId }, tx);
                throw new ErpException($"Bỏ lần giao này thì {code} đã tiêu hao / nhận lại nhiều hơn đã giao ({-neg.Remaining:0.###}) — sửa các lần nhận thành phẩm trước.");
            }
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete-transfer", "subcontract-order", o.Id, $"{o.OrderNo}: {no}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.SubcontractEdit);

        // ---------------- lần nhận thành phẩm
        g.MapGet("/receipts/{rid:int}", async (HttpContext ctx, Db db, int rid) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var r = await ReceiptAsync(conn, null, companyId, rid);
            var lines = (await conn.QueryAsync("""
                select rl.id, rl.line_no, rl.order_line_id, l.item_id, i.code as item_code, i.name as item_name, i.unit, rl.quantity, rl.fee_amount,
                       rl.lot_no, rl.expiry_date::timestamp as expiry_date, coalesce(rl.serials, '{}') as serials, rl.bin_id,
                       t.unit_price as unit_cost, round(t.quantity * t.unit_price) as value
                from subcontract_receipt_lines rl join subcontract_order_lines l on l.id = rl.order_line_id join items i on i.id = l.item_id
                left join trade_lines t on t.voucher_id = @inId and t.line_no = rl.line_no
                where rl.receipt_id = @rid order by rl.line_no
                """, new { rid, inId = r.InVoucherId ?? 0 })).ToList();
            var mats = await conn.QueryAsync("""
                select m.receipt_line_id, m.line_no, m.material_id, i.code as item_code, i.name as item_name, i.unit, m.quantity, m.source_line_id, m.source_opening_id,
                       coalesce(m.serials, '{}') as serials, t.cost_amount,
                       case when m.source_line_id is not null then (select coalesce(st.lot_no, sv.voucher_no) from trade_lines st join vouchers sv on sv.id = st.voucher_id where st.id = m.source_line_id)
                            when m.source_opening_id is not null then (select coalesce(so.lot_no, 'Tồn đầu kỳ') from item_openings so where so.id = m.source_opening_id) end as lot
                from subcontract_receipt_materials m join subcontract_receipt_lines rl on rl.id = m.receipt_line_id join items i on i.id = m.material_id
                left join trade_lines t on t.voucher_id = @outId and t.line_no = m.line_no
                where rl.receipt_id = @rid order by m.line_no
                """, new { rid, outId = r.OutVoucherId ?? 0 });
            var costs = await conn.QueryAsync("""
                select c.description, c.account, c.partner_id, p.code as partner_code, c.amount from subcontract_receipt_costs c left join partners p on p.id = c.partner_id
                where c.receipt_id = @rid order by c.line_no
                """, new { rid });
            return Results.Ok(new
            {
                id = r.Id, order_id = r.OrderId, receipt_no = r.ReceiptNo, receipt_date = r.ReceiptDate, warehouse_id = r.WarehouseId,
                note = await conn.ExecuteScalarAsync<string?>("select note from subcontract_receipts where id = @rid", new { rid }),
                post = await conn.ExecuteScalarAsync<bool>("select coalesce((select status = 'posted' from vouchers where id = @v), true)", new { v = r.InVoucherId ?? 0 }),
                lines, materials = mats, costs,
            });
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/orders/{id:int}/receipts", async (HttpContext ctx, Db db, TradeService trade, VoucherService vouchers, int id, SubcontractReceiptInput i) =>
        {
            var companyId = ctx.CompanyId();
            if (i.Post && !ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Bạn không có quyền ghi sổ chứng từ.", 403);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var o = await LoadAsync(conn, tx, companyId, id, forUpdate: true);
            await EnsureOpen(o);
            var result = await SaveReceiptAsync(conn, tx, trade, vouchers, companyId, ctx.UserId(), o, null, i);
            await tx.CommitAsync();
            return Results.Ok(result);
        }).RequirePerm(Perm.SubcontractEdit);

        g.MapPut("/receipts/{rid:int}", async (HttpContext ctx, Db db, TradeService trade, VoucherService vouchers, int rid, SubcontractReceiptInput i) =>
        {
            var companyId = ctx.CompanyId();
            if (i.Post && !ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Bạn không có quyền ghi sổ chứng từ.", 403);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await ReceiptAsync(conn, tx, companyId, rid);
            var o = await LoadAsync(conn, tx, companyId, r.OrderId, forUpdate: true);
            await EnsureOpen(o);
            await UndoReceiptAsync(conn, tx, companyId, r);
            var result = await SaveReceiptAsync(conn, tx, trade, vouchers, companyId, ctx.UserId(), o, r, i);
            await tx.CommitAsync();
            return Results.Ok(result);
        }).RequirePerm(Perm.SubcontractEdit);

        g.MapDelete("/receipts/{rid:int}", async (HttpContext ctx, Db db, int rid) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await ReceiptAsync(conn, tx, companyId, rid);
            var o = await LoadAsync(conn, tx, companyId, r.OrderId, forUpdate: true);
            await EnsureOpen(o);
            await UndoReceiptAsync(conn, tx, companyId, r);
            await conn.ExecuteAsync("delete from subcontract_receipts where id = @rid", new { rid }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete-receipt", "subcontract-order", o.Id, $"{o.OrderNo}: lần nhận {r.ReceiptNo}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.SubcontractEdit);

        // ---------------- quyết toán
        g.MapPost("/orders/{id:int}/settle", async (HttpContext ctx, Db db, TradeService trade, int id, SubcontractSettleInput i) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            if (i.Post && !ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Bạn không có quyền ghi sổ chứng từ.", 403);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var o = await LoadAsync(conn, tx, companyId, id, forUpdate: true);
            await EnsureOpen(o);
            var result = await SettleAsync(conn, tx, trade, companyId, userId, o, i);
            await tx.CommitAsync();
            return Results.Ok(result);
        }).RequirePerm(Perm.SubcontractApprove);

        g.MapDelete("/orders/{id:int}/settle", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var o = await LoadAsync(conn, tx, companyId, id, forUpdate: true);
            if (o.Status != "closed") throw new ErpException("Lệnh chưa quyết toán.");
            var s = await conn.QuerySingleAsync<SettlementRow>("""
                select id as "Id", order_id as "OrderId", settle_date::timestamp as "SettleDate", return_voucher_id as "ReturnVoucherId",
                       claim_voucher_id as "ClaimVoucherId", out_voucher_id as "OutVoucherId", cost_voucher_id as "CostVoucherId"
                from subcontract_settlements where order_id = @id
                """, new { id }, tx);
            var ids = new[] { s.CostVoucherId, s.OutVoucherId, s.ClaimVoucherId, s.ReturnVoucherId };
            foreach (var v in ids.OfType<long>()) await EnsureVoucherRemovable(conn, tx, companyId, v);
            await conn.ExecuteAsync("delete from subcontract_settlements where id = @sid", new { sid = s.Id }, tx);
            foreach (var v in ids.OfType<long>()) await TradeService.DeleteInTxAsync(conn, tx, companyId, v);
            await conn.ExecuteAsync("update subcontract_orders set status = 'open' where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "undo-settle", "subcontract-order", id, o.OrderNo);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.SubcontractApprove);

        // ---------------- NVL tại bên gia công (đối chiếu)
        g.MapGet("/balances", async (HttpContext ctx, Db db, DateTime? date, int? partnerId) =>
        {
            var companyId = ctx.CompanyId();
            var d = (date ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            var orders = (await conn.QueryAsync<(int Id, string No, int PartnerId, int WarehouseId)>("""
                select id, order_no, partner_id, warehouse_id from subcontract_orders
                where company_id = @companyId and status <> 'cancelled' and order_date <= @d::date and (@partnerId::int is null or partner_id = @partnerId)
                """, new { companyId, d, partnerId })).ToList();
            var bal = await BalancesAsync(conn, null, orders.Select(o => o.Id).ToArray(), d);
            var rows = orders.SelectMany(o => (bal.GetValueOrDefault(o.Id) ?? []).Where(b => b.Remaining != 0)
                .Select(b => (o.Id, o.No, o.PartnerId, o.WarehouseId, b))).ToList();
            var whIds = (await conn.QueryAsync<int>("""
                select id from warehouses where company_id = @companyId and is_subcontract and (@partnerId::int is null or partner_id = @partnerId)
                """, new { companyId, partnerId })).ToArray();
            var stock = (await conn.QueryAsync<(int Wh, int Item, decimal Qty, decimal Value)>("""
                select warehouse_id, item_id, sum(q), sum(v) from (
                    select warehouse_id, item_id, quantity as q, value as v from item_openings where company_id = @companyId and warehouse_id = any(@whIds)
                    union all
                    select warehouse_id, item_id, qty_in - qty_out, value_in - value_out from stock_entries
                    where company_id = @companyId and warehouse_id = any(@whIds) and posting_date <= @d::date
                ) x group by warehouse_id, item_id having sum(q) <> 0
                """, new { companyId, whIds, d })).ToList();
            var items = await ItemsAsync(conn, null, companyId, rows.Select(r => r.b.MaterialId).Concat(stock.Select(s => s.Item)));
            var whs = (await conn.QueryAsync<(int Id, string Code, string Name, int? Partner)>(
                "select id, code, name, partner_id from warehouses where id = any(@whIds)", new { whIds })).ToDictionary(w => w.Id);
            var partners = (await conn.QueryAsync<(int Id, string Code, string Name)>("select id, code, name from partners where company_id = @companyId", new { companyId }))
                .ToDictionary(p => p.Id);
            // Đối chiếu: tồn sổ sách của kho tại bên gia công với tổng phần còn lại của các lệnh (chênh = hàng ở kho không qua lệnh / đã giao nhưng chưa ghi sổ).
            var byWh = rows.GroupBy(r => (r.WarehouseId, r.b.MaterialId)).ToDictionary(gr => gr.Key, gr => gr.Sum(r => r.b.Remaining));
            var keys = byWh.Keys.Concat(stock.Select(s => (s.Wh, s.Item))).Distinct().ToList();
            return Results.Ok(new
            {
                date = d,
                orders = rows.Select(r => new
                {
                    order_id = r.Id, order_no = r.No, partner_code = partners[r.PartnerId].Code, partner_name = partners[r.PartnerId].Name,
                    material_id = r.b.MaterialId, item_code = items[r.b.MaterialId].Code, item_name = items[r.b.MaterialId].Name, unit = items[r.b.MaterialId].Unit,
                    sent = r.b.Sent, returned = r.b.Returned, consumed = r.b.Consumed, settled = r.b.Settled, remaining = r.b.Remaining,
                }).OrderBy(x => x.partner_code).ThenBy(x => x.order_no).ThenBy(x => x.item_code),
                warehouses = keys.Where(k => whs.ContainsKey(k.Item1)).Select(k =>
                {
                    var s = stock.FirstOrDefault(x => x.Wh == k.Item1 && x.Item == k.Item2);
                    var w = whs[k.Item1];
                    var ord = byWh.GetValueOrDefault(k);
                    return new
                    {
                        warehouse_id = w.Id, warehouse_code = w.Code, warehouse_name = w.Name,
                        partner_code = w.Partner is int pp && partners.TryGetValue(pp, out var pr) ? pr.Code : null,
                        material_id = k.Item2, item_code = items[k.Item2].Code, item_name = items[k.Item2].Name, unit = items[k.Item2].Unit,
                        book_quantity = s.Qty, book_value = s.Value, order_quantity = ord, difference = s.Qty - ord,
                    };
                }).OrderBy(x => x.warehouse_code).ThenBy(x => x.item_code),
            });
        }).RequirePerm(Perm.ReportView);
    }

    // ================================================================== chi tiết lệnh

    private static async Task<object> DetailAsync(NpgsqlConnection conn, int companyId, OrderRow o)
    {
        var lines = await LinesAsync(conn, null, o.Id);
        var norms = await NormsAsync(conn, null, o.Id);
        var received = await ReceivedAsync(conn, null, o.Id);
        var bal = (await BalancesAsync(conn, null, [o.Id])).GetValueOrDefault(o.Id) ?? [];
        var atSub = bal.ToDictionary(b => b.MaterialId, b => b.Remaining);
        var toSend = o.Status == "open"
            ? SubcontractRules.ToSend(lines.Select(l => new SubcontractLineQty(l.Id, l.Quantity, received.GetValueOrDefault(l.Id),
                norms.Where(n => n.LineId == l.Id).Select(n => (n.MaterialId, n.PerUnit)).ToList())), atSub)
            : [];
        var items = await ItemsAsync(conn, null, companyId, lines.Select(l => l.ItemId).Concat(norms.Select(n => n.MaterialId)).Concat(bal.Select(b => b.MaterialId)));
        var head = await conn.QuerySingleAsync("""
            select p.code as partner_code, p.name as partner_name, w.code as warehouse_code, w.name as warehouse_name, fw.code as finished_warehouse_code,
                   fi.code as fee_item_code, fi.name as fee_item_name, j.code as job_code, o.cancel_reason
            from subcontract_orders o join partners p on p.id = o.partner_id join warehouses w on w.id = o.warehouse_id join warehouses fw on fw.id = o.finished_warehouse_id
            left join items fi on fi.id = o.fee_item_id left join jobs j on j.id = o.job_id where o.id = @id
            """, new { id = o.Id });
        var transfers = await conn.QueryAsync("""
            select t.id, t.direction, t.transfer_date::timestamp as transfer_date, t.note, t.voucher_id, v.voucher_no, v.status,
                   (select string_agg(i.code || ' ' || trim(to_char(l.quantity, 'FM999999999990.###')), ', ' order by l.line_no) from trade_lines l join items i on i.id = l.item_id
                    where l.voucher_id = t.voucher_id) as summary,
                   (select coalesce(sum(l.cost_amount), 0) from trade_lines l where l.voucher_id = t.voucher_id) as value
            from subcontract_transfers t left join vouchers v on v.id = t.voucher_id where t.order_id = @id order by t.transfer_date, t.id
            """, new { id = o.Id });
        var receipts = await conn.QueryAsync("""
            select r.id, r.receipt_no, r.receipt_date::timestamp as receipt_date, r.note, w.code as warehouse_code,
                   r.out_voucher_id, vo.voucher_no as out_voucher_no, r.in_voucher_id, vi.voucher_no as in_voucher_no, vi.status,
                   r.fee_voucher_id, vf.voucher_no as fee_voucher_no, vf.invoice_receipt_id is not null as invoice_received, vf.invoice_no as fee_invoice_no,
                   r.cost_voucher_id, vc.voucher_no as cost_voucher_no,
                   (select coalesce(sum(rl.quantity), 0) from subcontract_receipt_lines rl where rl.receipt_id = r.id) as quantity,
                   (select coalesce(sum(t.cost_amount), 0) from trade_lines t where t.voucher_id = r.out_voucher_id) as material_value,
                   (select coalesce(sum(rl.fee_amount), 0) from subcontract_receipt_lines rl where rl.receipt_id = r.id) as fee,
                   (select coalesce(sum(c.amount), 0) from subcontract_receipt_costs c where c.receipt_id = r.id) as extra,
                   (select coalesce(sum(round(t.quantity * t.unit_price)), 0) from trade_lines t where t.voucher_id = r.in_voucher_id) as value
            from subcontract_receipts r join warehouses w on w.id = r.warehouse_id
            left join vouchers vo on vo.id = r.out_voucher_id left join vouchers vi on vi.id = r.in_voucher_id
            left join vouchers vf on vf.id = r.fee_voucher_id left join vouchers vc on vc.id = r.cost_voucher_id
            where r.order_id = @id order by r.receipt_no
            """, new { id = o.Id });
        var settlement = await conn.QuerySingleOrDefaultAsync("""
            select s.settle_date::timestamp as settle_date, s.note, s.return_warehouse_id, w.code as return_warehouse_code, s.claim_account,
                   s.return_voucher_id, vr.voucher_no as return_voucher_no, s.claim_voucher_id, vk.voucher_no as claim_voucher_no,
                   s.out_voucher_id, vo.voucher_no as out_voucher_no, s.cost_voucher_id, vc.voucher_no as cost_voucher_no,
                   (select coalesce(sum(t.cost_amount), 0) from trade_lines t where t.voucher_id = s.claim_voucher_id) as claim_value,
                   (select coalesce(sum(t.cost_amount), 0) from trade_lines t where t.voucher_id = s.out_voucher_id) as cost_value,
                   'draft' in (coalesce(vr.status, ''), coalesce(vk.status, ''), coalesce(vo.status, ''), coalesce(vc.status, '')) as unposted
            from subcontract_settlements s left join warehouses w on w.id = s.return_warehouse_id
            left join vouchers vr on vr.id = s.return_voucher_id left join vouchers vk on vk.id = s.claim_voucher_id
            left join vouchers vo on vo.id = s.out_voucher_id left join vouchers vc on vc.id = s.cost_voucher_id
            where s.order_id = @id
            """, new { id = o.Id });
        var settleLines = settlement is null ? [] : (await conn.QueryAsync("""
            select sl.material_id, i.code as item_code, i.name as item_name, i.unit, sl.treatment, sl.quantity
            from subcontract_settlement_lines sl join subcontract_settlements s on s.id = sl.settlement_id join items i on i.id = sl.material_id
            where s.order_id = @id order by i.code, sl.treatment
            """, new { id = o.Id })).ToList();
        return new
        {
            id = o.Id, order_no = o.OrderNo, order_date = o.OrderDate, due_date = o.DueDate, partner_id = o.PartnerId, warehouse_id = o.WarehouseId,
            finished_warehouse_id = o.FinishedWarehouseId, fee_item_id = o.FeeItemId, wip_account = o.WipAccount, job_id = o.JobId, description = o.Description,
            status = o.Status, partner_code = (string)head.partner_code, partner_name = (string)head.partner_name, warehouse_code = (string)head.warehouse_code,
            warehouse_name = (string)head.warehouse_name, finished_warehouse_code = (string)head.finished_warehouse_code,
            fee_item_code = (string?)head.fee_item_code, fee_item_name = (string?)head.fee_item_name, job_code = (string?)head.job_code,
            cancel_reason = (string?)head.cancel_reason,
            lines = lines.Select(l => new
            {
                id = l.Id, line_no = l.LineNo, item_id = l.ItemId, item_code = items[l.ItemId].Code, item_name = items[l.ItemId].Name, unit = items[l.ItemId].Unit,
                track_serial = items[l.ItemId].TrackSerial, quantity = l.Quantity, fee_price = l.FeePrice, note = l.Note,
                received = received.GetValueOrDefault(l.Id), remaining = Math.Max(0, l.Quantity - received.GetValueOrDefault(l.Id)),
                materials = norms.Where(n => n.LineId == l.Id).Select(n => new
                {
                    material_id = n.MaterialId, item_code = items[n.MaterialId].Code, item_name = items[n.MaterialId].Name, unit = items[n.MaterialId].Unit, per_unit = n.PerUnit,
                }),
            }),
            balances = bal.Select(b => b.MaterialId).Union(toSend.Keys).Select(m =>
            {
                var b = bal.FirstOrDefault(x => x.MaterialId == m) ?? new SubcontractBalance(m, 0, 0, 0);
                return new
                {
                    material_id = m, item_code = items[m].Code, item_name = items[m].Name, unit = items[m].Unit, specific = items[m].Specific,
                    track_serial = items[m].TrackSerial, sent = b.Sent, returned = b.Returned, consumed = b.Consumed, settled = b.Settled, remaining = b.Remaining,
                    to_send = toSend.GetValueOrDefault(m),
                };
            }).OrderBy(x => x.item_code),
            transfers, receipts, settlement, settlement_lines = settleLines,
        };
    }

    // ================================================================== lệnh — kiểm, lưu

    private sealed record ValidLine(int? Id, int ItemId, decimal Quantity, decimal FeePrice, string? Note, List<(int MaterialId, decimal PerUnit)> Materials);

    private static async Task<List<ValidLine>> ValidOrderAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, SubcontractOrderInput i, string wip, int? orderId)
    {
        if (i.DueDate is DateTime due && due.Date < i.OrderDate.Date) throw new ErpException("Ngày phải trả hàng trước ngày lệnh.");
        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where id = @p and company_id = @companyId and is_supplier)",
                new { p = i.PartnerId, companyId }, tx))
            throw new ErpException("Bên gia công phải là nhà cung cấp của đơn vị.");
        var wh = await conn.QuerySingleOrDefaultAsync<(string Code, bool Sub, int? Partner, bool Active)?>(
            "select code, is_subcontract, partner_id, is_active from warehouses where id = @w and company_id = @companyId", new { w = i.WarehouseId, companyId }, tx)
            ?? throw new ErpException("Chọn kho tại bên gia công.");
        if (!wh.Sub) throw new ErpException($"Kho {wh.Code} chưa đánh dấu là kho tại bên gia công (danh mục kho).");
        if (wh.Partner != i.PartnerId) throw new ErpException($"Kho {wh.Code} gắn với bên gia công khác — chọn kho tại đúng bên gia công của lệnh.");
        if (!wh.Active) throw new ErpException($"Kho {wh.Code} đã ngừng dùng.");
        var fw = await conn.QuerySingleOrDefaultAsync<(string Code, bool Sub)?>(
            "select code, is_subcontract from warehouses where id = @w and company_id = @companyId and is_active", new { w = i.FinishedWarehouseId, companyId }, tx)
            ?? throw new ErpException("Chọn kho nhận thành phẩm (đang dùng).");
        if (fw.Sub) throw new ErpException("Kho nhận thành phẩm phải là kho của đơn vị, không phải kho tại bên gia công.");
        await EnsureDetailAccount(conn, tx, companyId, wip, "tập hợp chi phí gia công");
        if (i.JobId is int j && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from jobs where id = @j and company_id = @companyId)", new { j, companyId }, tx))
            throw new ErpException("Vụ việc không thuộc đơn vị.");
        if (i.FeeItemId is int fi && await conn.ExecuteScalarAsync<string?>("select item_type from items where id = @fi and company_id = @companyId", new { fi, companyId }, tx) != "service")
            throw new ErpException("Mặt hàng phí gia công phải là dịch vụ của đơn vị.");
        var src = i.Lines ?? [];
        if (src.Count == 0) throw new ErpException("Lệnh gia công phải có ít nhất một thành phẩm.");
        if (src.Count > 200) throw new ErpException("Một lệnh tối đa 200 dòng thành phẩm.");
        var items = await ItemsAsync(conn, tx, companyId, src.Select(l => l.ItemId).Concat(src.SelectMany(l => l.Materials ?? []).Select(m => m.MaterialId)));
        var existing = orderId is int oid ? await LinesAsync(conn, tx, oid) : [];
        var received = orderId is int oid2 ? await ReceivedAsync(conn, tx, oid2) : [];
        var result = new List<ValidLine>();
        for (var k = 0; k < src.Count; k++)
        {
            var l = src[k];
            var row = $"Dòng {k + 1}";
            if (!items.TryGetValue(l.ItemId, out var it)) throw new ErpException($"{row}: chưa chọn thành phẩm (mặt hàng của đơn vị).");
            if (it.ItemType == "service") throw new ErpException($"{row}: {it.Code} là dịch vụ — thành phẩm gia công phải là mặt hàng có theo dõi kho.");
            Qty(l.Quantity, row);
            if (l.FeePrice < 0 || decimal.Round(l.FeePrice, 2) != l.FeePrice) throw new ErpException($"{row}: đơn giá phí gia công không âm, tối đa 2 số lẻ.");
            if (l.FeePrice > 0 && i.FeeItemId is null) throw new ErpException("Có phí gia công — chọn mặt hàng dịch vụ phí gia công cho lệnh.");
            if (l.Id is int lid)
            {
                var old = existing.FirstOrDefault(e => e.Id == lid) ?? throw new ErpException($"{row}: dòng không thuộc lệnh.");
                var got = received.GetValueOrDefault(lid);
                if (got > 0 && old.ItemId != l.ItemId) throw new ErpException($"{row}: đã nhận thành phẩm — không đổi mặt hàng được.");
                if (l.Quantity < got) throw new ErpException($"{row}: số lượng đặt {l.Quantity:0.###} nhỏ hơn đã nhận {got:0.###}.");
            }
            var mats = l.Materials is null
                ? await BomAsync(conn, tx, companyId, l.ItemId, i.OrderDate)
                : l.Materials.Where(m => m.PerUnit != 0).Select(m => (m.MaterialId, m.PerUnit)).ToList();
            var mItems = mats.Count == 0 ? items : await ItemsAsync(conn, tx, companyId, mats.Select(m => m.MaterialId));
            foreach (var (m, per) in mats)
            {
                if (!mItems.TryGetValue(m, out var mi)) throw new ErpException($"{row}: NVL không thuộc đơn vị.");
                if (mi.ItemType == "service") throw new ErpException($"{row}: {mi.Code} là dịch vụ — NVL giao gia công phải là mặt hàng có theo dõi kho.");
                if (m == l.ItemId) throw new ErpException($"{row}: NVL trùng thành phẩm.");
                if (per <= 0 || decimal.Round(per, 6) != per) throw new ErpException($"{row}: định mức {mi.Code} phải lớn hơn 0, tối đa 6 số lẻ.");
            }
            if (mats.GroupBy(m => m.MaterialId).FirstOrDefault(gr => gr.Count() > 1) is { } dup)
                throw new ErpException($"{row}: NVL {mItems[dup.Key].Code} khai hai lần.");
            result.Add(new ValidLine(l.Id, l.ItemId, l.Quantity, l.FeePrice, Clean(l.Note, 500, $"{row}: ghi chú"), mats));
        }
        if (result.Where(r => r.Id is not null).GroupBy(r => r.Id).Any(gr => gr.Count() > 1)) throw new ErpException("Một dòng của lệnh bị gửi hai lần.");
        foreach (var e in existing.Where(e => result.All(r => r.Id != e.Id)))
            if (received.GetValueOrDefault(e.Id) > 0)
                throw new ErpException($"Dòng {e.LineNo} ({(await ItemsAsync(conn, tx, companyId, [e.ItemId]))[e.ItemId].Code}) đã nhận thành phẩm — không bỏ được.");
        return result;
    }

    private static async Task SaveLinesAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int orderId, List<ValidLine> lines)
    {
        var keep = lines.Select(l => l.Id).OfType<int>().ToArray();
        await conn.ExecuteAsync("delete from subcontract_order_lines where order_id = @orderId and not (id = any(@keep))", new { orderId, keep }, tx);
        // Số dòng tạm âm để đổi thứ tự không đụng ràng buộc duy nhất.
        await conn.ExecuteAsync("update subcontract_order_lines set line_no = -line_no where order_id = @orderId", new { orderId }, tx);
        for (var k = 0; k < lines.Count; k++)
        {
            var l = lines[k];
            var lid = l.Id is int id
                ? await conn.ExecuteScalarAsync<int>("""
                    update subcontract_order_lines set line_no = @no, item_id = @item, quantity = @q, fee_price = @fee, note = @note where id = @id returning id
                    """, new { id, no = k + 1, item = l.ItemId, q = l.Quantity, fee = l.FeePrice, note = l.Note }, tx)
                : await conn.ExecuteScalarAsync<int>("""
                    insert into subcontract_order_lines(order_id, line_no, item_id, quantity, fee_price, note) values (@orderId, @no, @item, @q, @fee, @note) returning id
                    """, new { orderId, no = k + 1, item = l.ItemId, q = l.Quantity, fee = l.FeePrice, note = l.Note }, tx);
            await conn.ExecuteAsync("delete from subcontract_order_materials where line_id = @lid", new { lid }, tx);
            for (var n = 0; n < l.Materials.Count; n++)
                await conn.ExecuteAsync("insert into subcontract_order_materials(line_id, line_no, material_id, per_unit) values (@lid, @n, @m, @p)",
                    new { lid, n = n + 1, m = l.Materials[n].MaterialId, p = l.Materials[n].PerUnit }, tx);
        }
    }

    private static async Task EnsureUnused(IDbConnection conn, IDbTransaction tx, OrderRow o, string action)
    {
        if (await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from subcontract_transfers where order_id = @id) or exists(select 1 from subcontract_receipts where order_id = @id)
                    or exists(select 1 from subcontract_settlements where order_id = @id)
                """, new { id = o.Id }, tx))
            throw new ErpException($"Lệnh {o.OrderNo} đã giao NVL / nhận thành phẩm — không {action} được (xoá các lần giao / nhận trước, hoặc huỷ lệnh).");
    }

    // ================================================================== lần nhận

    private static async Task<ReceiptRow> ReceiptAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int rid)
        => await conn.QuerySingleOrDefaultAsync<ReceiptRow>($"""
               select {ReceiptColsR}
               from subcontract_receipts r join subcontract_orders o on o.id = r.order_id where r.id = @rid and o.company_id = @companyId
               """, new { rid, companyId }, tx)
           ?? throw new ErpException("Không tìm thấy lần nhận thành phẩm.", 404);

    /// <summary>Kiểm chứng từ của lệnh còn xoá được: kỳ chưa khoá, chưa phát hành hoá đơn điện tử.</summary>
    private static async Task EnsureVoucherRemovable(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, long v)
    {
        var date = await conn.ExecuteScalarAsync<DateTime?>("select posting_date::timestamp from vouchers where id = @v", new { v }, tx);
        if (date is null) return;
        await VoucherService.EnsurePeriodOpen(conn, tx, companyId, date.Value);
        await EInvoiceService.EnsureVoucherEditable(conn, tx, v, forDelete: true);
    }

    /// <summary>Xoá chứng từ của lần nhận (giữ dòng lần nhận để lập lại hoặc xoá hẳn).</summary>
    private static async Task UndoReceiptAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, ReceiptRow r)
    {
        if (r.FeeVoucherId is long fv && await conn.ExecuteScalarAsync<string?>("""
                select coalesce(v.invoice_no, '') from vouchers v where v.id = @fv and v.invoice_receipt_id is not null
                """, new { fv }, tx) is { } inv)
            throw new ErpException($"Hoá đơn phí gia công của lần nhận {r.ReceiptNo} đã nhận hoá đơn {inv} — xoá lần nhận hoá đơn trước.", 409);
        if (r.InVoucherId is long iv && await conn.ExecuteScalarAsync<string?>(
                "select insp_no from qc_inspections where voucher_id = @iv and status <> 'pending' limit 1", new { iv }, tx) is { } qc)
            throw new ErpException($"Thành phẩm của lần nhận {r.ReceiptNo} đã kết luận kiểm tra chất lượng ({qc}) — không sửa / xoá được.", 409);
        if (await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from subcontract_settlements s join trade_lines t on t.voucher_id = s.cost_voucher_id
                              join trade_lines n on n.id = t.source_line_id where s.order_id = @o and n.voucher_id = @iv)
                """, new { o = r.OrderId, iv = r.InVoucherId ?? 0 }, tx))
            throw new ErpException("Lệnh đã quyết toán — huỷ quyết toán trước.", 409);
        var ids = new[] { r.InVoucherId, r.OutVoucherId, r.FeeVoucherId, r.CostVoucherId };
        foreach (var v in ids.OfType<long>()) await EnsureVoucherRemovable(conn, tx, companyId, v);
        await conn.ExecuteAsync("""
            update subcontract_receipts set in_voucher_id = null, out_voucher_id = null, fee_voucher_id = null, cost_voucher_id = null where id = @id
            """, new { id = r.Id }, tx);
        // Phiếu nhập trước (thành phẩm có thể đã xuất tiếp → kiểm tồn âm báo lỗi), rồi phiếu xuất NVL, hoá đơn phí, phiếu chi phí khác.
        if (r.InVoucherId is long inId) await TradeService.DeleteInTxAsync(conn, tx, companyId, inId);
        if (r.OutVoucherId is long outId) await TradeService.DeleteInTxAsync(conn, tx, companyId, outId);
        if (r.FeeVoucherId is long feeId) await TradeService.DeleteInTxAsync(conn, tx, companyId, feeId);
        if (r.CostVoucherId is long costId) await conn.ExecuteAsync("delete from vouchers where id = @costId", new { costId }, tx);
    }

    private sealed record ReceiptLineDraft(int OrderLineId, int ItemId, decimal Quantity, decimal Fee, string? LotNo, DateTime? Expiry, List<string>? Serials, int? BinId,
        List<StockLine> Materials);

    private static async Task<object> SaveReceiptAsync(NpgsqlConnection conn, NpgsqlTransaction tx, TradeService trade, VoucherService vouchers, int companyId, int userId,
        OrderRow o, ReceiptRow? existing, SubcontractReceiptInput i)
    {
        var date = i.Date.Date;
        if (date < o.OrderDate) throw new ErpException($"Ngày nhận trước ngày lệnh ({D(o.OrderDate)}).");
        var whId = i.WarehouseId ?? o.FinishedWarehouseId;
        var wh = await conn.QuerySingleOrDefaultAsync<(string Code, bool Sub)?>(
            "select code, is_subcontract from warehouses where id = @whId and company_id = @companyId and is_active", new { whId, companyId }, tx)
            ?? throw new ErpException("Chọn kho nhận thành phẩm (đang dùng).");
        if (wh.Sub) throw new ErpException("Kho nhận thành phẩm phải là kho của đơn vị, không phải kho tại bên gia công.");
        var orderLines = (await LinesAsync(conn, tx, o.Id)).ToDictionary(l => l.Id);
        var norms = (await NormsAsync(conn, tx, o.Id)).ToLookup(n => n.LineId);
        var received = await ReceivedAsync(conn, tx, o.Id, existing?.Id);
        var src = (i.Lines ?? []).Where(l => l.Quantity != 0).ToList();
        if (src.Count == 0) throw new ErpException("Chưa nhập số lượng thành phẩm nhận.");
        if (src.Count > 200) throw new ErpException("Một lần nhận tối đa 200 dòng thành phẩm.");
        var ids = src.Select(l => orderLines.TryGetValue(l.OrderLineId, out var ol) ? ol.ItemId : 0)
            .Concat(src.SelectMany(l => l.Materials ?? []).Select(m => m.MaterialId))
            .Concat(orderLines.Values.SelectMany(l => norms[l.Id]).Select(n => n.MaterialId));
        var items = await ItemsAsync(conn, tx, companyId, ids);
        var drafts = new List<ReceiptLineDraft>();
        for (var k = 0; k < src.Count; k++)
        {
            var l = src[k];
            var row = $"Dòng {k + 1}";
            var ol = orderLines.GetValueOrDefault(l.OrderLineId) ?? throw new ErpException($"{row}: không phải dòng thành phẩm của lệnh.");
            var it = items[ol.ItemId];
            Qty(l.Quantity, row);
            var fee = l.FeeAmount ?? decimal.Round(l.Quantity * ol.FeePrice, 0, MidpointRounding.AwayFromZero);
            if (fee < 0 || decimal.Round(fee, 0) != fee) throw new ErpException($"{row}: phí gia công không âm, không có số lẻ.");
            if (fee > 0 && o.FeeItemId is null) throw new ErpException("Có phí gia công — chọn mặt hàng dịch vụ phí gia công cho lệnh trước.");
            var serials = SerialRules.Normalize(row, l.Serials);
            if (serials.Count > 0 && !it.TrackSerial) throw new ErpException($"{row}: {it.Code} không theo dõi serial.");
            if (serials.Count > l.Quantity) throw new ErpException($"{row}: {serials.Count} serial nhiều hơn số lượng {l.Quantity:0.###}.");
            if (l.BinId is int b && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouse_bins where id = @b and warehouse_id = @whId)", new { b, whId }, tx))
                throw new ErpException($"{row}: vị trí không thuộc kho nhận thành phẩm.");
            var lineUses = new List<StockLine>();
            var mats = l.Materials is null
                ? norms[ol.Id].Select(n => new SubcontractUseInput(n.MaterialId, SubcontractRules.Consumption(n.PerUnit, l.Quantity))).Where(m => m.Quantity > 0).ToList()
                : l.Materials.Where(m => m.Quantity != 0).ToList();
            for (var n = 0; n < mats.Count; n++)
            {
                var m = mats[n];
                if (!items.TryGetValue(m.MaterialId, out var mi)) throw new ErpException($"{row}: NVL không thuộc đơn vị.");
                if (mi.ItemType == "service") throw new ErpException($"{row}: {mi.Code} là dịch vụ — không tiêu hao kho.");
                Qty(m.Quantity, $"{row}, NVL {mi.Code}");
                await CheckLotAsync(conn, tx, companyId, mi, m.SourceLineId, m.SourceOpeningId, $"{row}, NVL {mi.Code}");
                var ms = SerialRules.Normalize($"{row}, NVL {mi.Code}", m.Serials);
                if (ms.Count > 0 && !mi.TrackSerial) throw new ErpException($"{row}: {mi.Code} không theo dõi serial.");
                lineUses.Add(new StockLine(m.MaterialId, m.Quantity, o.WarehouseId, m.SourceLineId, m.SourceOpeningId, ms.Count > 0 ? ms : null, null, k));
            }
            drafts.Add(new ReceiptLineDraft(ol.Id, ol.ItemId, l.Quantity, fee, LotNumbers.Clean(l.LotNo, row), l.ExpiryDate?.Date, serials.Count > 0 ? serials : null, l.BinId, lineUses));
        }
        foreach (var grp in drafts.GroupBy(d => d.OrderLineId))
        {
            var ol = orderLines[grp.Key];
            var got = received.GetValueOrDefault(ol.Id);
            if (got + grp.Sum(d => d.Quantity) > ol.Quantity)
                throw new ErpException($"{items[ol.ItemId].Code}: nhận {grp.Sum(d => d.Quantity):0.###} + đã nhận {got:0.###} vượt số lượng đặt {ol.Quantity:0.###} — sửa lệnh nếu bên gia công giao thêm.");
        }
        // NVL tiêu hao không vượt phần còn ở bên gia công của lệnh (đã giao − nhận lại − tiêu hao các lần nhận khác).
        var bal = ((await BalancesAsync(conn, tx, [o.Id], exceptReceipt: existing?.Id)).GetValueOrDefault(o.Id) ?? []).ToDictionary(b => b.MaterialId, b => b.Remaining);
        foreach (var grp in drafts.SelectMany(d => d.Materials).GroupBy(m => m.ItemId))
            if (grp.Sum(m => m.Quantity) > bal.GetValueOrDefault(grp.Key))
                throw new ErpException($"{items[grp.Key].Code}: tiêu hao {grp.Sum(m => m.Quantity):0.###} nhiều hơn còn ở bên gia công của lệnh ({bal.GetValueOrDefault(grp.Key):0.###}) — giao thêm NVL hoặc sửa số tiêu hao.");
        var costs = await ValidCostsAsync(conn, tx, companyId, i.Costs);

        // Lần nhận: số thứ tự giữ nguyên khi sửa.
        var rid = existing?.Id ?? await conn.ExecuteScalarAsync<int>("""
            insert into subcontract_receipts(order_id, receipt_no, receipt_date, warehouse_id, note, created_by)
            values (@oid, coalesce((select max(receipt_no) from subcontract_receipts where order_id = @oid), 0) + 1, @date::date, @whId, @note, @userId) returning id
            """, new { oid = o.Id, date, whId, note = Clean(i.Note, 500, "Ghi chú"), userId }, tx);
        if (existing is not null)
            await conn.ExecuteAsync("""
                update subcontract_receipts set receipt_date = @date::date, warehouse_id = @whId, note = @note where id = @rid;
                delete from subcontract_receipt_lines where receipt_id = @rid; delete from subcontract_receipt_costs where receipt_id = @rid
                """, new { rid, date, whId, note = Clean(i.Note, 500, "Ghi chú") }, tx);
        var receiptNo = await conn.ExecuteScalarAsync<int>("select receipt_no from subcontract_receipts where id = @rid", new { rid }, tx);
        var partner = await conn.ExecuteScalarAsync<string>("select name from partners where id = @p", new { p = o.PartnerId }, tx);
        var label = $"lệnh gia công {o.OrderNo} lần nhận {receiptNo}";

        // 1) NVL tiêu hao: hàng theo lô chưa chọn lô → chia lô nhập trước xuất trước ở kho tại bên gia công.
        var uses = await AutoLotsAsync(conn, tx, companyId, drafts.SelectMany(d => d.Materials).ToList(), date, items);
        var lineIds = new List<int>();
        for (var k = 0; k < drafts.Count; k++)
        {
            var d = drafts[k];
            lineIds.Add(await conn.ExecuteScalarAsync<int>("""
                insert into subcontract_receipt_lines(receipt_id, line_no, order_line_id, quantity, fee_amount, lot_no, expiry_date, serials, bin_id)
                values (@rid, @no, @ol, @q, @fee, @lot, @exp::date, @serials, @bin) returning id
                """, new { rid, no = k + 1, ol = d.OrderLineId, q = d.Quantity, fee = d.Fee, lot = d.LotNo, exp = d.Expiry, serials = d.Serials?.ToArray(), bin = d.BinId }, tx));
        }
        for (var n = 0; n < costs.Count; n++)
            await conn.ExecuteAsync("""
                insert into subcontract_receipt_costs(receipt_id, line_no, description, account, partner_id, amount) values (@rid, @no, @d, @a, @p, @m)
                """, new { rid, no = n + 1, d = costs[n].Description, a = costs[n].Account, p = costs[n].PartnerId, m = costs[n].Amount }, tx);
        for (var n = 0; n < uses.Count; n++)
            await conn.ExecuteAsync("""
                insert into subcontract_receipt_materials(receipt_line_id, line_no, material_id, quantity, source_line_id, source_opening_id, serials)
                values (@lid, @no, @m, @q, @sl, @so, @serials)
                """, new { lid = lineIds[uses[n].Tag], no = n + 1, m = uses[n].ItemId, q = uses[n].Quantity, sl = uses[n].SourceLineId, so = uses[n].SourceOpeningId,
                serials = uses[n].Serials?.ToArray() }, tx);
        long? outId = null;
        if (uses.Count > 0)
        {
            outId = await trade.SaveInTxAsync(conn, tx, companyId, userId, new TradeInput("XK", null, date, date, o.PartnerId, null, null, null,
                $"Xuất NVL tiêu hao gia công tại {partner} — {label}", o.WipAccount, null, null, null, null, null, 0, i.Post,
                uses.Select(u => new TradeLineInput(u.ItemId, u.WarehouseId, null, null, u.Quantity, null, null, null, null, null, o.JobId, null,
                    u.SourceLineId, u.SourceOpeningId, Serials: u.Serials)).ToList(), "VND", 1));
            await TradeService.EnsureVoucherLotsAsync(conn, tx, companyId, outId.Value);
            await SerialStore.EnsureAsync(conn, tx, companyId, outId.Value, []);
            await LotStore.EnsureNotRecalledAsync(conn, tx, companyId, outId.Value, production: true);
        }

        // 2) Phí gia công: hoá đơn mua dịch vụ chưa nhận hoá đơn — Nợ TK tập hợp / Có 331, thuế ghi khi nhận hoá đơn.
        long? feeId = null;
        var withFee = drafts.Where(d => d.Fee > 0).ToList();
        if (withFee.Count > 0)
            feeId = await trade.SaveInTxAsync(conn, tx, companyId, userId, new TradeInput("MH", null, date, date, o.PartnerId, null, null, null,
                $"Phí gia công — {label}", null, null, null, null, null, null, 0, i.Post,
                withFee.Select(d => new TradeLineInput(o.FeeItemId!.Value, null, null, $"Phí gia công {items[d.ItemId].Code}", d.Quantity,
                    Assembly.PriceFor(d.Fee, d.Quantity).Price, null, null, null, o.WipAccount, o.JobId, null)).ToList(), "VND", 1, InvoiceLater: true));

        // 3) Chi phí khác của lần nhận: phiếu kế toán Nợ TK tập hợp / Có TK đối ứng.
        long? costId = null;
        if (costs.Count > 0)
            costId = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, new VoucherInput("PK", null, date, date, null, null, null, null,
                $"Chi phí khác gia công — {label}", "VND", 1, null, null, 0, i.Post,
                costs.Select(c => new VoucherLineInput(o.WipAccount, c.Account, c.Amount, c.Description ?? $"Chi phí gia công — {label}", c.PartnerId, o.JobId)).ToList()));

        // 4) Thành phẩm: Có TK tập hợp = NVL + phí + chi phí khác.
        var matValue = uses.Count == 0 ? new Dictionary<int, decimal>() : (await conn.QueryAsync<(int LineNo, decimal Cost)>(
            "select line_no, cost_amount from trade_lines where voucher_id = @outId", new { outId }, tx)).ToDictionary(x => x.LineNo, x => x.Cost);
        var feeLines = feeId is null ? [] : (await conn.QueryAsync<decimal>("select net_vnd from trade_lines where voucher_id = @feeId order by line_no", new { feeId }, tx)).ToList();
        var parts = drafts.Select((d, k) => (
            Materials: uses.Select((u, n) => (u, n)).Where(x => x.u.Tag == k).Sum(x => matValue.GetValueOrDefault(x.n + 1)),
            Fee: d.Fee > 0 ? feeLines[withFee.IndexOf(d)] : 0m)).ToList();
        var values = SubcontractRules.ProductValues(parts, costs.Sum(c => c.Amount));
        var exact = true;
        var inLines = drafts.Select((d, k) =>
        {
            var (price, ok) = Assembly.PriceFor(values[k], d.Quantity);
            exact &= ok;
            return new TradeLineInput(d.ItemId, whId, null, null, d.Quantity, price, null, null, null, null, o.JobId, null, BinId: d.BinId, Serials: d.Serials,
                LotNo: d.LotNo, ExpiryDate: d.Expiry);
        }).ToList();
        var inId = await trade.SaveInTxAsync(conn, tx, companyId, userId, new TradeInput("NK", null, date, date, o.PartnerId, null, null, null,
            $"Nhập thành phẩm gia công từ {partner} — {label}", o.WipAccount, null, null, null, null, null, 0, i.Post, inLines, "VND", 1));
        await SerialStore.EnsureAsync(conn, tx, companyId, inId, []);
        await conn.ExecuteAsync("""
            update subcontract_receipts set out_voucher_id = @outId, in_voucher_id = @inId, fee_voucher_id = @feeId, cost_voucher_id = @costId where id = @rid;
            update vouchers set subcontract_order_id = @oid where id = any(@vids);
            update subcontract_receipt_lines rl set lot_no = t.lot_no from trade_lines t where rl.receipt_id = @rid and rl.lot_no is null and t.voucher_id = @inId and t.line_no = rl.line_no
            """, new { rid, outId, inId, feeId, costId, oid = o.Id, vids = new[] { outId, inId, feeId, costId }.OfType<long>().ToArray() }, tx);
        // Thành phẩm nhập từ bên gia công (nhà cung cấp) → phiếu kiểm tra chất lượng nếu mặt hàng phải kiểm (158).
        await QcStore.SyncAsync(conn, tx, companyId, inId, i.Post);
        var nos = (await conn.QueryAsync<(long Id, string No)>("select id, voucher_no from vouchers where id = any(@vids)",
            new { vids = new[] { outId, inId, feeId, costId }.OfType<long>().ToArray() }, tx)).ToDictionary(x => x.Id, x => x.No);
        string? No(long? v) => v is long x ? nos[x] : null;
        await Audit.WriteAsync(conn, tx, companyId, userId, existing is null ? "receive" : "update-receipt", "subcontract-order", o.Id,
            $"{o.OrderNo} lần nhận {receiptNo}: {string.Join(" + ", new[] { No(inId), No(outId), No(feeId), No(costId) }.OfType<string>())}");
        return new
        {
            id = rid, receipt_no = receiptNo, in_voucher_id = inId, in_voucher_no = No(inId), out_voucher_id = outId, out_voucher_no = No(outId),
            fee_voucher_id = feeId, fee_voucher_no = No(feeId), cost_voucher_id = costId, cost_voucher_no = No(costId),
            material_value = parts.Sum(p => p.Materials), fee = parts.Sum(p => p.Fee), extra = costs.Sum(c => c.Amount), total = values.Sum(),
            warning = exact ? null : "Giá trị nhập lệch vài đồng so với tổng NVL + phí + chi phí do làm tròn đơn giá — kiểm tra số dư TK tập hợp.",
        };
    }

    private static async Task<List<CostRow>> ValidCostsAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, List<SubcontractCostInput>? input)
    {
        var raw = (input ?? []).Where(c => !(string.IsNullOrWhiteSpace(c.Account) && c.Amount == 0 && string.IsNullOrWhiteSpace(c.Description))).ToList();
        if (Assembly.CostProblem(raw.Select(c => (c.Account, c.Amount)).ToList()) is { } p) throw new ErpException(p);
        var result = new List<CostRow>();
        for (var k = 0; k < raw.Count; k++)
        {
            var acc = raw[k].Account!.Trim();
            var a = await conn.QuerySingleOrDefaultAsync<(bool Detail, bool TrackPartner)?>("""
                select not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code), a.track_partner
                from accounts a where a.company_id = @companyId and a.code = @acc
                """, new { companyId, acc }, tx) ?? throw new ErpException($"Chi phí dòng {k + 1}: TK {acc} không có trong hệ thống tài khoản.");
            if (!a.Detail) throw new ErpException($"Chi phí dòng {k + 1}: TK {acc} có TK chi tiết — chọn TK chi tiết.");
            if (a.TrackPartner && raw[k].PartnerId is null) throw new ErpException($"Chi phí dòng {k + 1}: TK {acc} theo dõi theo đối tượng — chọn đối tượng.");
            if (raw[k].PartnerId is int pid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where id = @pid and company_id = @companyId)",
                    new { pid, companyId }, tx))
                throw new ErpException($"Chi phí dòng {k + 1}: đối tượng không thuộc đơn vị.");
            result.Add(new CostRow(Clean(raw[k].Description, 500, $"Chi phí dòng {k + 1}"), acc, raw[k].PartnerId, raw[k].Amount));
        }
        return result;
    }

    // ================================================================== quyết toán

    private static async Task<object> SettleAsync(NpgsqlConnection conn, NpgsqlTransaction tx, TradeService trade, int companyId, int userId, OrderRow o,
        SubcontractSettleInput i)
    {
        var date = i.Date.Date;
        var last = await conn.ExecuteScalarAsync<DateTime?>("""
            select greatest((select max(transfer_date) from subcontract_transfers where order_id = @id), (select max(receipt_date) from subcontract_receipts where order_id = @id))::timestamp
            """, new { id = o.Id }, tx);
        if (date < (last ?? o.OrderDate)) throw new ErpException($"Ngày quyết toán trước lần giao / nhận cuối của lệnh ({D(last ?? o.OrderDate)}).");
        var bal = (await BalancesAsync(conn, tx, [o.Id], withSettlement: false)).GetValueOrDefault(o.Id) ?? [];
        var lines = (i.Lines ?? []).Where(l => l.Quantity != 0)
            .Select(l => new SubcontractSettleLine(l.MaterialId, l.Treatment?.Trim().ToLowerInvariant() ?? "", l.Quantity)).ToList();
        var items = await ItemsAsync(conn, tx, companyId, bal.Select(b => b.MaterialId).Concat(lines.Select(l => l.MaterialId)));
        if (SubcontractRules.SettlementProblem(bal, lines, m => items.TryGetValue(m, out var it) ? it.Code : $"#{m}") is { } p) throw new ErpException(p);
        // Serial, vị trí theo từng cách xử lý (kiểm đủ serial khi ghi sổ).
        var extras = new Dictionary<(int, string), (List<string>? Serials, int? ToBin, List<SubcontractLotInput> Lots)>();
        foreach (var grp in (i.Lines ?? []).Where(l => l.Quantity != 0).GroupBy(l => (l.MaterialId, l.Treatment?.Trim().ToLowerInvariant() ?? "")))
        {
            var it = items[grp.Key.MaterialId];
            var serials = SerialRules.Normalize(it.Code, grp.SelectMany(l => l.Serials ?? []).ToList());
            if (serials.Count > 0 && !it.TrackSerial) throw new ErpException($"{it.Code} không theo dõi serial.");
            var bin = grp.Select(l => l.ToBinId).FirstOrDefault(b => b is not null);
            if (bin is not null && grp.Key.Item2 != "return") throw new ErpException($"{it.Code}: chỉ chọn vị trí khi nhận lại kho.");
            var lots = grp.SelectMany(l => l.Lots ?? []).Where(x => x.Quantity != 0).ToList();
            foreach (var lot in lots)
            {
                Qty(lot.Quantity, $"{it.Code}, lô");
                if (lot.SourceLineId is null && lot.SourceOpeningId is null) throw new ErpException($"{it.Code}: chọn lô cho từng dòng lô.");
                await CheckLotAsync(conn, tx, companyId, it, lot.SourceLineId, lot.SourceOpeningId, it.Code);
            }
            if (lots.Count > 0 && lots.Sum(x => x.Quantity) != grp.Sum(l => l.Quantity))
                throw new ErpException($"{it.Code} ({SubcontractRules.TreatmentName(grp.Key.Item2)}): số lượng theo lô {lots.Sum(x => x.Quantity):0.###} khác số lượng xử lý {grp.Sum(l => l.Quantity):0.###}.");
            extras[grp.Key] = (serials.Count > 0 ? serials : null, bin, lots);
        }
        var (_, claimAccount) = await SettingsAsync(conn, tx, companyId);
        var partner = await conn.ExecuteScalarAsync<string>("select name from partners where id = @p", new { p = o.PartnerId }, tx);
        var label = $"quyết toán lệnh gia công {o.OrderNo}";
        int? returnWh = null;
        if (lines.Any(l => l.Treatment == "return"))
        {
            var w = await conn.QuerySingleOrDefaultAsync<(string Code, bool Sub)?>(
                "select code, is_subcontract from warehouses where id = @w and company_id = @companyId and is_active", new { w = i.ReturnWarehouseId ?? 0, companyId }, tx)
                ?? throw new ErpException("Chọn kho nhận lại NVL (kho của đơn vị đang dùng).");
            if (w.Sub) throw new ErpException("Kho nhận lại NVL phải là kho của đơn vị, không phải kho tại bên gia công.");
            returnWh = i.ReturnWarehouseId;
        }
        if (lines.Any(l => l.Treatment == "claim")) await EnsureDetailAccount(conn, tx, companyId, claimAccount, "phải thu bồi thường");
        var receiptIns = (await conn.QueryAsync<(long Id, string Status)>("""
            select t.id, v.status from subcontract_receipts r join trade_lines t on t.voucher_id = r.in_voucher_id join vouchers v on v.id = t.voucher_id
            where r.order_id = @id order by r.receipt_no, t.line_no
            """, new { id = o.Id }, tx)).ToList();
        if (lines.Any(l => l.Treatment == "cost"))
        {
            if (receiptIns.Count == 0) throw new ErpException("Lệnh chưa nhận thành phẩm — NVL còn lại không tính vào giá thành được (nhận lại kho hoặc bắt bồi thường).");
            if (receiptIns.Any(r => r.Status != "posted")) throw new ErpException("Có phiếu nhập thành phẩm của lệnh chưa ghi sổ — ghi sổ trước khi tính NVL còn lại vào giá thành.");
        }

        var done = new HashSet<string>();
        async Task<long?> OutAsync(string treatment, Func<List<StockLine>, Task<long>> make)
        {
            var part = new List<StockLine>();
            foreach (var m in lines.Where(l => l.Treatment == treatment).GroupBy(l => l.MaterialId))
            {
                var x = extras[(m.Key, treatment)];
                if (x.Lots.Count == 0)
                {
                    part.Add(new StockLine(m.Key, m.Sum(l => l.Quantity), o.WarehouseId, Serials: x.Serials, ToBinId: x.ToBin));
                    continue;
                }
                var serials = SerialRules.Distribute(x.Serials ?? [], x.Lots.Select(s => s.Quantity));
                part.AddRange(x.Lots.Select((s, n) => new StockLine(m.Key, s.Quantity, o.WarehouseId, s.SourceLineId, s.SourceOpeningId,
                    serials[n].Count > 0 ? serials[n] : null, ToBinId: x.ToBin)));
            }
            if (part.Count == 0) return null;
            // Lô chọn tay ở cách xử lý chưa lập phiếu: chừa lại khi tự chọn lô.
            done.Add(treatment);
            var reserved = extras.Where(x => !done.Contains(x.Key.Item2)).SelectMany(x => x.Value.Lots.Select(s =>
                new StockLine(x.Key.Item1, s.Quantity, o.WarehouseId, s.SourceLineId, s.SourceOpeningId))).ToList();
            var split = await AutoLotsAsync(conn, tx, companyId, part, date, items, reserved);
            var vid = await make(split);
            await TradeService.EnsureVoucherLotsAsync(conn, tx, companyId, vid);
            await SerialStore.EnsureAsync(conn, tx, companyId, vid, []);
            return vid;
        }
        var returnId = await OutAsync("return", split => trade.SaveInTxAsync(conn, tx, companyId, userId, new TradeInput("CK", null, date, date, o.PartnerId, null, null, null,
            $"Nhận lại NVL còn ở {partner} — {label}", null, null, null, null, null, null, 0, i.Post,
            split.Select(s => new TradeLineInput(s.ItemId, s.WarehouseId, returnWh, null, s.Quantity, null, null, null, null, null, o.JobId, null,
                s.SourceLineId, s.SourceOpeningId, Serials: s.Serials, ToBinId: s.ToBinId)).ToList(), "VND", 1)));
        var claimId = await OutAsync("claim", split => trade.SaveInTxAsync(conn, tx, companyId, userId, new TradeInput("XK", null, date, date, o.PartnerId, null, null, null,
            $"NVL thiếu / hỏng bắt {partner} bồi thường — {label}", claimAccount, null, null, null, null, null, 0, i.Post,
            split.Select(s => new TradeLineInput(s.ItemId, s.WarehouseId, null, null, s.Quantity, null, null, null, null, null, null, null,
                s.SourceLineId, s.SourceOpeningId, Serials: s.Serials)).ToList(), "VND", 1)));
        var outId = await OutAsync("cost", split => trade.SaveInTxAsync(conn, tx, companyId, userId, new TradeInput("XK", null, date, date, o.PartnerId, null, null, null,
            $"NVL hao hụt tính vào giá thành — {label}", o.WipAccount, null, null, null, null, null, 0, i.Post,
            split.Select(s => new TradeLineInput(s.ItemId, s.WarehouseId, null, null, s.Quantity, null, null, null, null, null, o.JobId, null,
                s.SourceLineId, s.SourceOpeningId, Serials: s.Serials)).ToList(), "VND", 1)));
        if (outId is long ov) await LotStore.EnsureNotRecalledAsync(conn, tx, companyId, ov, production: true);
        // NVL tính vào giá thành: chứng từ chi phí mua hàng (Có TK tập hợp) cộng giá trị vào các dòng nhập thành phẩm của lệnh theo giá trị nhập.
        long? costId = null;
        if (outId is long cv)
        {
            var amount = decimal.Round(await conn.ExecuteScalarAsync<decimal>("select coalesce(sum(cost_amount), 0) from trade_lines where voucher_id = @cv", new { cv }, tx),
                0, MidpointRounding.AwayFromZero);
            if (amount > 0)
                costId = await trade.SaveInTxAsync(conn, tx, companyId, userId, new TradeInput("CP", null, date, date, o.PartnerId, null, null, null,
                    $"NVL hao hụt cộng vào giá thành phẩm — {label}", o.WipAccount, null, null, null, null, null, 0, i.Post,
                    receiptIns.Select(r => new TradeLineInput(0, null, null, null, 0, null, null, null, null, null, null, null, r.Id)).ToList(), "VND", 1,
                    CostMethod: "value", Costs: [new TradeCostInput($"NVL hao hụt — {label}", o.WipAccount, o.PartnerId, amount)]));
        }
        var sid = await conn.ExecuteScalarAsync<int>("""
            insert into subcontract_settlements(order_id, settle_date, note, return_warehouse_id, return_voucher_id, claim_voucher_id, out_voucher_id, cost_voucher_id,
                                                claim_account, created_by)
            values (@oid, @date::date, @note, @returnWh, @returnId, @claimId, @outId, @costId, @claim, @userId) returning id
            """, new { oid = o.Id, date, note = Clean(i.Note, 1000, "Ghi chú"), returnWh, returnId, claimId, outId, costId,
            claim = claimId is null ? null : claimAccount, userId }, tx);
        foreach (var l in lines)
            await conn.ExecuteAsync("insert into subcontract_settlement_lines(settlement_id, material_id, treatment, quantity) values (@sid, @m, @t, @q)",
                new { sid, m = l.MaterialId, t = l.Treatment, q = l.Quantity }, tx);
        var vids = new[] { returnId, claimId, outId, costId }.OfType<long>().ToArray();
        await conn.ExecuteAsync("update vouchers set subcontract_order_id = @oid where id = any(@vids)", new { oid = o.Id, vids }, tx);
        await conn.ExecuteAsync("update subcontract_orders set status = 'closed' where id = @oid", new { oid = o.Id }, tx);
        var nos = (await conn.QueryAsync<(long Id, string No)>("select id, voucher_no from vouchers where id = any(@vids)", new { vids }, tx)).ToDictionary(x => x.Id, x => x.No);
        string? No(long? v) => v is long x ? nos[x] : null;
        await Audit.WriteAsync(conn, tx, companyId, userId, "settle", "subcontract-order", o.Id,
            $"{o.OrderNo}: {string.Join(", ", lines.Select(l => $"{items[l.MaterialId].Code} {l.Quantity:0.###} {SubcontractRules.TreatmentName(l.Treatment)}"))}"
            + (vids.Length > 0 ? $" — {string.Join(" + ", vids.Select(v => nos[v]))}" : ""));
        return new
        {
            return_voucher_id = returnId, return_voucher_no = No(returnId), claim_voucher_id = claimId, claim_voucher_no = No(claimId),
            out_voucher_id = outId, out_voucher_no = No(outId), cost_voucher_id = costId, cost_voucher_no = No(costId),
        };
    }

    // ================================================================== lô

    /// <summary>Lô đã chọn: chỉ cho hàng đích danh / theo dõi lô, một trong hai (dòng nhập / tồn đầu kỳ), đúng mặt hàng của đơn vị.</summary>
    private static async Task CheckLotAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, ItemRow item, long? lineId, int? openingId, string row)
    {
        if (lineId is null && openingId is null) return;
        if (!item.Specific) throw new ErpException($"{row}: mặt hàng không tính giá đích danh / không theo dõi lô — không chọn lô.");
        if (lineId is not null && openingId is not null) throw new ErpException($"{row}: chỉ chọn một lô.");
        var ok = lineId is long sl
            ? await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from trade_lines t join vouchers v on v.id = t.voucher_id
                              where t.id = @sl and t.item_id = @itemId and v.company_id = @companyId and v.voucher_type = any(@types))
                """, new { sl, itemId = item.Id, companyId, types = TradeTypes.LotTypes }, tx)
            : await conn.ExecuteScalarAsync<bool>("select exists(select 1 from item_openings where id = @openingId and item_id = @itemId and company_id = @companyId)",
                new { openingId, itemId = item.Id, companyId }, tx);
        if (!ok) throw new ErpException($"{row}: lô không đúng mặt hàng.");
    }

    /// <summary>
    /// Dòng hàng đích danh / theo dõi lô chưa chọn lô → chia vào các lô còn hàng ở kho xuất theo nhập trước xuất trước (tách dòng, giữ Tag),
    /// trừ phần các dòng khác đã chọn cùng lô và phần <paramref name="reserved"/>. Không đủ hàng trong các lô → báo lỗi.
    /// </summary>
    internal static async Task<List<StockLine>> AutoLotsAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, List<StockLine> lines, DateTime date,
        Dictionary<int, ItemRow> items, List<StockLine>? reserved = null)
    {
        if (!lines.Any(l => items[l.ItemId].Specific && l.SourceLineId is null && l.SourceOpeningId is null)) return lines;
        static string Key(long? line, int? opening, int wh) => $"{line}|{opening}|{wh}";
        var used = new Dictionary<string, decimal>();
        foreach (var l in lines.Concat(reserved ?? []).Where(l => l.SourceLineId is not null || l.SourceOpeningId is not null))
            used[Key(l.SourceLineId, l.SourceOpeningId, l.WarehouseId)] = used.GetValueOrDefault(Key(l.SourceLineId, l.SourceOpeningId, l.WarehouseId)) + l.Quantity;
        var result = new List<StockLine>();
        foreach (var l in lines)
        {
            if (!items[l.ItemId].Specific || l.SourceLineId is not null || l.SourceOpeningId is not null)
            {
                result.Add(l);
                continue;
            }
            var lots = (await TradeEndpoints.LotsAsync(conn, companyId, l.ItemId, date, null, tx)).Where(x => x.WarehouseId == l.WarehouseId).ToList();
            var (parts, shortage) = Assembly.AllocateLots(l.Quantity, lots.Select(x =>
                (x, Math.Min(x.Remaining, x.WarehouseRemaining) - used.GetValueOrDefault(Key(x.SourceLineId, x.SourceOpeningId, x.WarehouseId)))));
            if (shortage > 0)
            {
                var wh = await conn.ExecuteScalarAsync<string>("select code from warehouses where id = @id", new { id = l.WarehouseId }, tx);
                throw new ErpException($"{items[l.ItemId].Code} xuất theo lô: các lô còn ở kho {wh} đến ngày {D(date)} không đủ {l.Quantity:0.###} (thiếu {shortage:0.###}).");
            }
            var serialParts = SerialRules.Distribute(l.Serials ?? [], parts.Select(x => x.Item2));
            for (var n = 0; n < parts.Count; n++)
            {
                var (lot, q) = parts[n];
                result.Add(l with { Quantity = q, SourceLineId = lot.SourceLineId, SourceOpeningId = lot.SourceOpeningId, Serials = serialParts[n].Count > 0 ? serialParts[n] : null });
                var k = Key(lot.SourceLineId, lot.SourceOpeningId, lot.WarehouseId);
                used[k] = used.GetValueOrDefault(k) + q;
            }
        }
        return result;
    }

    // ================================================================== việc cần làm / nguồn cung MRP

    /// <summary>Lệnh đang mở: thành phẩm còn phải nhận (ngày phải trả), NVL còn phải giao (ngày lệnh) — cho MRP / khả năng đáp ứng.</summary>
    internal static async Task<(List<MrpFlow> Supplies, List<MrpFlow> Demands)> FlowsAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId)
    {
        var supplies = new List<MrpFlow>();
        var demands = new List<MrpFlow>();
        var orders = (await conn.QueryAsync<(int Id, string No, DateTime Date, DateTime Due, int Wh, int FinishedWh)>("""
            select id, order_no, order_date::timestamp, coalesce(due_date, order_date)::timestamp, warehouse_id, finished_warehouse_id from subcontract_orders where company_id = @companyId and status = 'open'
            """, new { companyId }, tx)).ToList();
        if (orders.Count == 0) return (supplies, demands);
        foreach (var o in orders)
        {
            var lines = await LinesAsync(conn, tx, o.Id);
            var norms = await NormsAsync(conn, tx, o.Id);
            var received = await ReceivedAsync(conn, tx, o.Id);
            foreach (var l in lines.Where(l => l.Quantity > received.GetValueOrDefault(l.Id)))
                supplies.Add(new MrpFlow(l.ItemId, o.Due, l.Quantity - received.GetValueOrDefault(l.Id), "SC", $"Lệnh gia công {o.No}") { Warehouse = o.FinishedWh, Doc = o.Id, Line = l.Id, Total = l.Quantity });
            // NVL cho phần thành phẩm còn phải gia công (định mức): NVL đã giao nằm ở kho tại bên gia công — vẫn tính trong tồn kho, nên nhu cầu tính đủ.
            var need = SubcontractRules.ToSend(lines.Select(l => new SubcontractLineQty(l.Id, l.Quantity, received.GetValueOrDefault(l.Id),
                norms.Where(n => n.LineId == l.Id).Select(n => (n.MaterialId, n.PerUnit)).ToList())), new Dictionary<int, decimal>());
            foreach (var (m, q) in need.Where(x => x.Value > 0))
                demands.Add(new MrpFlow(m, o.Date, q, "SC", $"NVL gia công {o.No}") { Warehouse = o.Wh, Doc = o.Id });
        }
        return (supplies, demands);
    }
}
