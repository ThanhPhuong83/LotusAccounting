using System.Data;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Gắn chứng từ với lệnh bảo trì (160) và khoá chứng từ của lệnh đã hoàn thành.</summary>
public static class MaintenanceStore
{
    /// <summary>Loại chứng từ gắn được lệnh: xuất vật tư / nhập lại vật tư thừa, hoá đơn mua dịch vụ thuê ngoài, phiếu chi, báo nợ, phiếu kế toán.</summary>
    public static readonly string[] LinkTypes = ["XK", "NK", "MH", "PC", "BN", "PK"];

    internal sealed record OrderHead(int Id, string OrderNo, string Status, string Kind, string ExpenseAccount, string? WipAccount)
    {
        public string Target => MaintenanceRules.Target(Kind, ExpenseAccount, WipAccount);
    }

    internal static Task<OrderHead?> HeadAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int id)
        => conn.QuerySingleOrDefaultAsync<OrderHead>("""
            select id as "Id", order_no as "OrderNo", status as "Status", kind as "Kind", expense_account as "ExpenseAccount", wip_account as "WipAccount"
            from maintenance_orders where id = @id and company_id = @companyId
            """, new { id, companyId }, tx);

    /// <summary>
    /// Ghi / gỡ lệnh bảo trì của chứng từ (sau khi đã lưu dòng). Chứng từ phải hạch toán vào TK tập hợp của lệnh: phiếu xuất ghi Nợ, phiếu nhập lại ghi Có
    /// TK tập hợp ở đầu phiếu; hoá đơn mua có dòng ghi Nợ TK tập hợp; phiếu chi / báo nợ / phiếu kế toán có dòng Nợ TK tập hợp. Chỉ gắn thêm vào lệnh đang mở.
    /// </summary>
    internal static async Task LinkAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, long voucherId, string voucherType, int? orderId)
    {
        var previous = await conn.ExecuteScalarAsync<int?>("select maintenance_order_id from vouchers where id = @voucherId", new { voucherId }, tx);
        if (orderId is null && previous is null) return;
        if (orderId is int oid)
        {
            if (!LinkTypes.Contains(voucherType))
                throw new ErpException("Chỉ phiếu xuất kho / nhập kho, hoá đơn mua hàng, phiếu chi, giấy báo nợ, phiếu kế toán gắn được lệnh bảo trì.");
            var o = await HeadAsync(conn, tx, companyId, oid) ?? throw new ErpException("Lệnh bảo trì không thuộc đơn vị đang làm việc.");
            if (o.Status != "open" && previous != oid)
                throw new ErpException($"Lệnh bảo trì {o.OrderNo} đã {(o.Status == "done" ? "hoàn thành" : "huỷ")} — không gắn thêm chứng từ.");
            var target = o.Target;
            var ok = voucherType switch
            {
                "XK" or "NK" => await conn.ExecuteScalarAsync<bool>(
                    "select coalesce(header_account, '') like @t || '%' from vouchers where id = @voucherId", new { voucherId, t = target }, tx),
                "MH" => await conn.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from trade_lines where voucher_id = @voucherId and account like @t || '%')", new { voucherId, t = target }, tx),
                _ => await conn.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from voucher_lines where voucher_id = @voucherId and not fx_adjust and debit_account like @t || '%')", new { voucherId, t = target }, tx),
            };
            if (!ok)
                throw new ErpException(voucherType switch
                {
                    "XK" => $"Phiếu xuất gắn lệnh {o.OrderNo} phải ghi Nợ TK {target} (TK tập hợp chi phí của lệnh) ở đầu phiếu.",
                    "NK" => $"Phiếu nhập lại vật tư gắn lệnh {o.OrderNo} phải ghi Có TK {target} (TK tập hợp chi phí của lệnh) ở đầu phiếu.",
                    "MH" => $"Hoá đơn mua gắn lệnh {o.OrderNo} phải có dòng hạch toán Nợ TK {target} (TK tập hợp chi phí của lệnh).",
                    _ => $"Chứng từ gắn lệnh {o.OrderNo} phải có dòng Nợ TK {target} (TK tập hợp chi phí của lệnh).",
                });
        }
        if (previous is int p && p != orderId && await conn.ExecuteScalarAsync<string?>(
                "select order_no from maintenance_orders where id = @p and status = 'done'", new { p }, tx) is { } doneNo)
            throw new ErpException($"Lệnh bảo trì {doneNo} đã hoàn thành — huỷ hoàn thành lệnh trước khi gỡ chứng từ.", 409);
        await conn.ExecuteAsync("update vouchers set maintenance_order_id = @orderId where id = @voucherId", new { orderId, voucherId }, tx);
    }

    /// <summary>
    /// Phiếu hoàn thành do lệnh bảo trì lập chỉ huỷ bằng huỷ hoàn thành; chứng từ gắn lệnh đã hoàn thành không sửa / xoá / bỏ ghi sổ
    /// (chi phí đã kết chuyển / tăng nguyên giá theo số liệu lúc hoàn thành).
    /// </summary>
    internal static async Task EnsureVoucherFreeAsync(IDbConnection conn, IDbTransaction tx, long voucherId)
    {
        if (await conn.ExecuteScalarAsync<string?>("select order_no from maintenance_orders where completion_voucher_id = @voucherId limit 1", new { voucherId }, tx) is { } no)
            throw new ErpException($"Phiếu này do hoàn thành lệnh bảo trì {no} lập — hãy huỷ hoàn thành ở màn Bảo trì thiết bị.", 409);
        if (await conn.ExecuteScalarAsync<string?>("""
                select o.order_no from vouchers v join maintenance_orders o on o.id = v.maintenance_order_id where v.id = @voucherId and o.status = 'done'
                """, new { voucherId }, tx) is { } done)
            throw new ErpException($"Chứng từ gắn lệnh bảo trì {done} đã hoàn thành — huỷ hoàn thành lệnh trước khi sửa / xoá / bỏ ghi sổ.", 409);
    }

    /// <summary>Chi phí đã tập hợp trên TK tập hợp của lệnh từ chứng từ gắn lệnh đã ghi sổ (Nợ − Có), theo lệnh.</summary>
    internal static async Task<Dictionary<int, decimal>> LinkedCostAsync(IDbConnection conn, IDbTransaction? tx, int[] orderIds, DateTime? through = null)
        => (await conn.QueryAsync<(int Id, decimal Amount)>("""
            select o.id, coalesce(sum(l.debit - l.credit), 0)
            from maintenance_orders o
            join vouchers v on v.maintenance_order_id = o.id and v.status = 'posted' and (@through::date is null or v.posting_date <= @through::date)
            join ledger_entries l on l.voucher_id = v.id
                and l.account like (case when o.kind = 'routine' then o.expense_account else o.wip_account end) || '%'
            where o.id = any(@orderIds)
            group by o.id
            """, new { orderIds, through }, tx)).ToDictionary(x => x.Id, x => x.Amount);
}
