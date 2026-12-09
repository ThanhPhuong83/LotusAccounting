using System.Data;
using Dapper;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>
/// Khoá advisory của phiên tính lại dài (giá xuất kho, tỷ giá ghi sổ) theo đơn vị — khoá hai số (loại, id đơn vị), giữ đến hết giao dịch.
/// Trigger đánh dấu "cần tính lại" (077) lấy khoá chia sẻ cùng loại: lấy được = không có phiên tính (phiên tính mới chờ giao dịch lưu đó commit);
/// không được = đang tính → ghi dòng chờ, áp vào trạng thái lúc commit, phiên tính thấy conc_seq tăng thì giữ dấu.
/// </summary>
public static class RecalcLock
{
    /// <summary>Loại khoá — phải khớp số trong <c>Sql/077_recalc_concurrent_changes.sql</c>.</summary>
    public const int Cost = 77001;
    public const int FxBook = 77002;

    /// <summary>
    /// Giữ khoá riêng. Đã có phiên tính khác của đơn vị (khoá riêng đang giữ) → 409 <paramref name="busy"/>;
    /// chỉ có giao dịch lưu chứng từ đang giữ khoá chia sẻ → chờ chúng commit (thường rất ngắn).
    /// </summary>
    public static async Task AcquireAsync(IDbConnection conn, IDbTransaction tx, int kind, int companyId, string busy)
    {
        if (await conn.ExecuteScalarAsync<bool>("select pg_try_advisory_xact_lock(@kind, @companyId)", new { kind, companyId }, tx)) return;
        var running = await conn.ExecuteScalarAsync<bool>("""
            select exists(select 1 from pg_locks where locktype = 'advisory' and objsubid = 2 and classid::bigint = @kind and objid::bigint = @companyId
                          and mode = 'ExclusiveLock' and granted)
            """, new { kind, companyId }, tx);
        if (running) throw new ErpException(busy, 409);
        await conn.ExecuteAsync("select pg_advisory_xact_lock(@kind, @companyId)", new { kind, companyId }, tx, commandTimeout: 300);
    }
}
