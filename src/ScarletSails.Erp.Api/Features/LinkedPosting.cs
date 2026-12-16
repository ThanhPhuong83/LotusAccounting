using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Ghi sổ bộ phiếu nháp do một lệnh lập (lắp ráp / tháo dỡ, kiểm kê, gia công ngoài): các phiếu của một lần thực hiện phụ thuộc giá trị nhau
/// (xuất linh kiện → chi phí thêm → nhập hàng đúng bằng tổng) nên ghi sổ một phiếu = ghi sổ cả bộ, đúng thứ tự, trong một giao dịch.
/// Giữ nguyên phiếu đã gửi duyệt (không lập lại) → dùng được với quy trình duyệt: lập nháp, gửi duyệt, duyệt xong ghi sổ.
/// </summary>
internal static class LinkedPosting
{
    private enum Kind { Assembly, Stocktake, Transfer, Receipt, Settlement, Completion }

    private sealed record Group(Kind Kind, int Id, long?[] Before, long? Last);

    /// <summary>Trả true nếu chứng từ thuộc bộ phiếu của một lệnh (đã ghi sổ cả bộ); phiếu đã ghi sổ trong bộ giữ nguyên.</summary>
    internal static async Task<bool> PostAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, long voucherId)
    {
        if (await FindAsync(conn, tx, companyId, voucherId) is not { } g) return false;
        if (g.Kind == Kind.Stocktake) await BinEndpoints.SkipCapacityCheckAsync(conn, tx);
        foreach (var v in g.Before) await PostOneAsync(conn, tx, companyId, userId, v, production: g.Kind is Kind.Assembly or Kind.Receipt);
        if (g is { Kind: Kind.Settlement, Last: not null } && await conn.ExecuteScalarAsync<string?>("""
                select v.voucher_no from subcontract_settlements s join subcontract_receipts r on r.order_id = s.order_id join vouchers v on v.id = r.in_voucher_id
                where s.id = @id and v.status <> 'posted' order by r.receipt_no limit 1
                """, new { id = g.Id }, tx) is { } no)
            throw new ErpException($"Phiếu nhập thành phẩm {no} của lệnh chưa ghi sổ — ghi sổ trước khi tính NVL còn lại vào giá thành.");
        await SyncLastAsync(conn, tx, companyId, userId, g);
        await PostOneAsync(conn, tx, companyId, userId, g.Last, production: false);
        return true;
    }

    /// <summary>
    /// Trước khi gửi duyệt một phiếu nháp của bộ: tính lại giá trị phiếu theo giá xuất hiện tại — số tiền trình duyệt đúng số sẽ ghi sổ
    /// (giá đổi sau khi lập nháp mà không tính lại thì duyệt xong vẫn bị chặn vì tổng tiền vượt số đã duyệt).
    /// </summary>
    internal static async Task RefreshDraftAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, long voucherId)
    {
        if (await FindAsync(conn, tx, companyId, voucherId) is not { } g) return;
        var drafts = (await conn.QueryAsync<(long Id, string Type)>("select id, voucher_type from vouchers where id = any(@ids) and status = 'draft'",
            new { ids = g.Before.Append(g.Last).OfType<long>().ToArray() }, tx)).ToDictionary(x => x.Id, x => x.Type);
        if (!drafts.ContainsKey(voucherId)) return;
        foreach (var v in g.Before.OfType<long>().Where(v => drafts.TryGetValue(v, out var t) && TradeTypes.IsTrade(t)))
            await TradeService.RebuildInTxAsync(conn, tx, companyId, userId, v, false);
        await SyncLastAsync(conn, tx, companyId, userId, g);
    }

    /// <summary>Giá xuất có thể đã đổi từ lúc lập nháp: phiếu nhập / chi phí cuối bộ lấy lại giá trị đúng bằng phần đã xuất.</summary>
    private static async Task SyncLastAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, Group g)
    {
        switch (g.Kind)
        {
            case Kind.Assembly:
                await AssemblyEndpoints.SyncOneAsync(conn, tx, companyId, userId, g.Id);
                break;
            case Kind.Receipt:
                await SubcontractEndpoints.SyncReceiptAsync(conn, tx, companyId, userId, g.Id);
                break;
            case Kind.Settlement when g.Last is not null:
                await SubcontractEndpoints.SyncSettlementAsync(conn, tx, companyId, userId, g.Id);
                break;
        }
    }

    private static async Task<Group?> FindAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, long id)
    {
        var p = new { id, companyId };
        if (await conn.QuerySingleOrDefaultAsync<(int Id, long? Out, long? Cost, long? In)?>("""
                select id, out_voucher_id, cost_voucher_id, in_voucher_id from assembly_orders
                where company_id = @companyId and @id in (out_voucher_id, cost_voucher_id, in_voucher_id) for update
                """, p, tx) is { } a)
            return new(Kind.Assembly, a.Id, [a.Out, a.Cost], a.In);
        if (await conn.QuerySingleOrDefaultAsync<(int Id, long? Surplus, long? Shortage)?>("""
                select id, surplus_voucher_id, shortage_voucher_id from stocktakes
                where company_id = @companyId and @id in (surplus_voucher_id, shortage_voucher_id) for update
                """, p, tx) is { } s)
            return new(Kind.Stocktake, s.Id, [s.Surplus], s.Shortage);
        // Nhập kho thành phẩm theo lần báo hoàn thành (250): phiếu nháp vì cần duyệt, duyệt xong ghi sổ.
        if (await conn.ExecuteScalarAsync<int?>("""
                select c.id from production_completions c join production_orders o on o.id = c.order_id where c.receipt_voucher_id = @id and o.company_id = @companyId for update of c
                """, p, tx) is int cid)
            return new(Kind.Completion, cid, [], id);
        if (await conn.ExecuteScalarAsync<int?>(
                "select subcontract_order_id from vouchers where id = @id and company_id = @companyId", p, tx) is not int oid) return null;
        await conn.ExecuteAsync("select 1 from subcontract_orders where id = @oid for update", new { oid }, tx);
        if (await conn.ExecuteScalarAsync<int?>("select id from subcontract_transfers where order_id = @oid and voucher_id = @id", new { oid, id }, tx) is int tid)
            return new(Kind.Transfer, tid, [], id);
        if (await conn.QuerySingleOrDefaultAsync<(int Id, long? Out, long? Fee, long? Cost, long? In)?>("""
                select id, out_voucher_id, fee_voucher_id, cost_voucher_id, in_voucher_id from subcontract_receipts
                where order_id = @oid and @id in (out_voucher_id, fee_voucher_id, cost_voucher_id, in_voucher_id)
                """, new { oid, id }, tx) is { } r)
            return new(Kind.Receipt, r.Id, [r.Out, r.Fee, r.Cost], r.In);
        if (await conn.QuerySingleOrDefaultAsync<(int Id, long? Return, long? Claim, long? Out, long? Cost)?>("""
                select id, return_voucher_id, claim_voucher_id, out_voucher_id, cost_voucher_id from subcontract_settlements
                where order_id = @oid and @id in (return_voucher_id, claim_voucher_id, out_voucher_id, cost_voucher_id)
                """, new { oid, id }, tx) is { } t)
            return new(Kind.Settlement, t.Id, [t.Return, t.Claim, t.Out], t.Cost);
        return null;
    }

    private static async Task PostOneAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, long? voucherId, bool production)
    {
        if (voucherId is not long id) return;
        var v = await conn.QuerySingleAsync<(string Type, string No, DateTime Date, string Status)>(
            "select voucher_type, voucher_no, posting_date::timestamp, status from vouchers where id = @id and company_id = @companyId for update", new { id, companyId }, tx);
        if (v.Status == "posted") return;
        await VoucherService.EnsurePeriodOpen(conn, tx, companyId, v.Date);
        if (TradeTypes.IsTrade(v.Type))
        {
            await TradeService.RebuildInTxAsync(conn, tx, companyId, userId, id, true);
            await InvoiceMatchStore.RefreshAsync(conn, tx, companyId, id);
            await TradeService.EnsureVoucherLotsAsync(conn, tx, companyId, id);
            await SerialStore.EnsureAsync(conn, tx, companyId, id, []);
            if (production && v.Type == "XK") await LotStore.EnsureNotRecalledAsync(conn, tx, companyId, id, production: true);
        }
        else
        {
            await conn.ExecuteAsync("delete from ledger_entries where voucher_id = @id", new { id }, tx);
            await VoucherService.WriteLedger(conn, tx, id);
            await conn.ExecuteAsync("update vouchers set status = 'posted', posted_by = @userId, posted_at = now() where id = @id", new { id, userId }, tx);
        }
        await Audit.WriteAsync(conn, tx, companyId, userId, "post", "voucher", id, $"{v.Type} {v.No}");
    }
}
