using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Kiểm phạm vi dữ liệu (164) trên chứng từ / đơn hàng / đề nghị đã có (hàm SQL *_in_user_scope) và trên dữ liệu nhập.</summary>
public static class DataScopeGuard
{
    /// <summary>Điều kiện SQL lọc danh sách: tham số @scoped (bool), @scopeUser (int).</summary>
    public const string VoucherFilter = " and (not @scoped or voucher_in_user_scope(v.id, @scopeUser))";
    public const string OrderFilter = " and (not @scoped or order_in_user_scope(o.id, @scopeUser))";
    public const string CashRequestFilter = " and (not @scoped or cash_request_in_user_scope(r.id, @scopeUser))";

    public static bool Scoped(this HttpContext ctx) => ctx.DataScope().Restricted;

    public static async Task VoucherAsync(HttpContext ctx, IDbConnection conn, long id, IDbTransaction? tx = null)
    {
        if (!ctx.Scoped()) return;
        if (!await conn.ExecuteScalarAsync<bool>("select voucher_in_user_scope(@id, @u)", new { id, u = ctx.UserId() }, tx))
            throw new ErpException(DataScopeRules.OutOfScope, 403);
    }

    public static async Task OrderAsync(HttpContext ctx, IDbConnection conn, int id, IDbTransaction? tx = null)
    {
        if (!ctx.Scoped()) return;
        if (!await conn.ExecuteScalarAsync<bool>("select order_in_user_scope(@id, @u)", new { id, u = ctx.UserId() }, tx))
            throw new ErpException("Đơn hàng ngoài phạm vi dữ liệu của bạn.", 403);
    }

    public static async Task CashRequestAsync(HttpContext ctx, IDbConnection conn, int id, IDbTransaction? tx = null)
    {
        if (!ctx.Scoped()) return;
        if (!await conn.ExecuteScalarAsync<bool>("select cash_request_in_user_scope(@id, @u)", new { id, u = ctx.UserId() }, tx))
            throw new ErpException("Đề nghị ngoài phạm vi dữ liệu của bạn.", 403);
    }

    public static async Task VoucherAsync(HttpContext ctx, Db db, long id)
    {
        if (!ctx.Scoped()) return;
        await using var conn = await db.OpenAsync();
        await VoucherAsync(ctx, conn, id);
    }

    public static async Task OrderAsync(HttpContext ctx, Db db, int id)
    {
        if (!ctx.Scoped()) return;
        await using var conn = await db.OpenAsync();
        await OrderAsync(ctx, conn, id);
    }

    public static async Task CashRequestAsync(HttpContext ctx, Db db, int id)
    {
        if (!ctx.Scoped()) return;
        await using var conn = await db.OpenAsync();
        await CashRequestAsync(ctx, conn, id);
    }

    public static void Input(HttpContext ctx, VoucherInput input)
    {
        if (input.Lines is null) throw new ErpException("Chứng từ chưa có dòng nào.");
        var err = DataScopeRules.CheckVoucher(ctx.DataScope(),
            input.Lines.Select(l => new ScopeLine(null, null, l.JobId, l.StatCodeId, l.CreditJobSplit ? l.CreditJobId : null)).ToList(), trade: false);
        if (err is not null) throw new ErpException(err, 403);
    }

    public static void Input(HttpContext ctx, TradeInput input)
    {
        if (input.Lines is null) throw new ErpException("Chứng từ chưa có dòng nào.");
        var err = DataScopeRules.CheckVoucher(ctx.DataScope(),
            input.Lines.Select(l => new ScopeLine(l.WarehouseId, l.ToWarehouseId, l.JobId, l.StatCodeId)).ToList(), trade: true);
        if (err is not null) throw new ErpException(err, 403);
    }

    /// <summary>Đơn hàng: sửa đơn có sẵn phải thuộc phạm vi; vụ việc của đơn giữ theo đơn đang lưu.</summary>
    public static async Task OrderInputAsync(HttpContext ctx, Db db, int? id, OrderInput input)
    {
        if (!ctx.Scoped()) return;
        await using var conn = await db.OpenAsync();
        await OrderInputAsync(ctx, conn, id, input);
    }

    /// <summary>Như trên, trên kết nối người gọi đang giữ.</summary>
    public static async Task OrderInputAsync(HttpContext ctx, IDbConnection conn, int? id, OrderInput input)
    {
        if (!ctx.Scoped()) return;
        int? job = null;
        if (id is int oid)
        {
            await OrderAsync(ctx, conn, oid);
            job = await conn.ExecuteScalarAsync<int?>("select job_id from orders where id = @oid", new { oid });
        }
        var kind = input.Kind?.Trim().ToUpperInvariant();
        var lineJobs = kind is "PR" or "PO" or "RQ" ? (input.Lines ?? []).Select(l => l.JobId).ToList() : null;
        if (kind is "PR" or "PO" or "SO" && (input.Lines ?? []).Any(l => !ctx.DataScope().WarehouseOk(l.WarehouseId))) throw new ErpException("Kho nhận / kho xuất ngoài phạm vi dữ liệu của bạn.", 403);
        var err = DataScopeRules.CheckOrder(ctx.DataScope(), job, (input.Lines ?? []).Select(l => l.StatCodeId).ToList(), lineJobs);
        if (err is not null) throw new ErpException(err, 403);
    }

    /// <summary>
    /// Kho được xem trên báo cáo kho: chọn một kho → [kho] (phải thuộc phạm vi); không chọn → kho trong phạm vi (null = mọi kho, người không giới hạn).
    /// Người bị giới hạn mà phạm vi không có kho → chặn (tồn kho không phân theo bộ phận / dự án).
    /// </summary>
    public static int[]? Warehouses(HttpContext ctx, int? warehouseId)
    {
        var s = ctx.DataScope();
        if (s.Restricted && s.Warehouses is null) throw new ErpException("Phạm vi dữ liệu của bạn không có kho — không xem được báo cáo kho.", 403);
        if (warehouseId is int w)
        {
            if (!s.WarehouseOk(w)) throw new ErpException("Kho ngoài phạm vi dữ liệu của bạn.", 403);
            return [w];
        }
        return s.Warehouses;
    }

    /// <summary>Lọc danh mục kho / mã thống kê / vụ việc theo phạm vi (danh mục khác giữ nguyên).</summary>
    public static IEnumerable<dynamic> FilterCatalog(HttpContext ctx, string table, IEnumerable<dynamic> rows)
    {
        var s = ctx.DataScope();
        int[]? ids = table switch
        {
            "warehouses" => s.Warehouses,
            "stat_codes" => s.StatCodes,
            "jobs" => s.Jobs,
            _ => null,
        };
        if (table == "warehouse_bins" && s.Warehouses is int[] w)
            return rows.Where(r => ((IDictionary<string, object?>)r).TryGetValue("warehouse_id", out var v) && v is int wid && w.Contains(wid));
        if (ids is null) return rows;
        return rows.Where(r => ((IDictionary<string, object?>)r).TryGetValue("id", out var v) && v is int id && ids.Contains(id));
    }
}
