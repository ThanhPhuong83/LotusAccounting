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

    /// <summary>
    /// Khoá riêng theo PHIÊN KẾT NỐI (giữ qua nhiều giao dịch — tính lại mỗi tháng một giao dịch). Cùng ý nghĩa với AcquireAsync: phiên tính khác đang
    /// chạy → 409; chỉ có giao dịch lưu chứng từ giữ khoá chia sẻ → chờ. Dispose (cả khi lỗi) thì mở khoá.
    /// </summary>
    public static async Task<IAsyncDisposable> AcquireSessionAsync(IDbConnection conn, int kind, int companyId, string busy)
    {
        if (!await conn.ExecuteScalarAsync<bool>("select pg_try_advisory_lock(@kind, @companyId)", new { kind, companyId }))
        {
            var running = await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from pg_locks where locktype = 'advisory' and objsubid = 2 and classid::bigint = @kind and objid::bigint = @companyId
                              and mode = 'ExclusiveLock' and granted)
                """, new { kind, companyId });
            if (running) throw new ErpException(busy, 409);
            await conn.ExecuteAsync("select pg_advisory_lock(@kind, @companyId)", new { kind, companyId }, commandTimeout: 300);
        }
        return new SessionLock(conn, kind, companyId);
    }

    private sealed class SessionLock(IDbConnection conn, int kind, int companyId) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try { await conn.ExecuteAsync("select pg_advisory_unlock(@kind, @companyId)", new { kind, companyId }); }
            catch (Exception) { /* kết nối hỏng: trả về vùng kết nối sẽ DISCARD ALL — khoá phiên cũng được mở */ }
        }
    }

    /// <summary>Số giây tối đa giao dịch sửa / xoá chứng từ chờ khoá dòng khi đơn vị đang có phiên tính lại.</summary>
    public const int EditWaitSeconds = 3;

    /// <summary>Đơn vị đang có phiên "Tính giá xuất kho" hoặc "Tính lại tỷ giá ghi sổ" ở phiên kết nối KHÁC (khoá riêng đang giữ) — chính phiên tính
    /// (ghi lại chứng từ qua cùng hàm lưu) không tính.</summary>
    public static Task<bool> RunningAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
        => conn.ExecuteScalarAsync<bool>("""
            select exists(select 1 from pg_locks where locktype = 'advisory' and objsubid = 2 and classid::bigint in (@cost, @fx)
                          and objid::bigint = @companyId and mode = 'ExclusiveLock' and granted and pid <> pg_backend_pid())
            """, new { cost = Cost, fx = FxBook, companyId }, tx);

    /// <summary>
    /// Sửa / xoá chứng từ trong lúc đang có phiên tính lại: phiên tính giữ khoá dòng các chứng từ đã ghi lại đến hết phiên (có thể vài phút) →
    /// không chờ quá <see cref="EditWaitSeconds"/> giây (lock_timeout của giao dịch; ErrorMiddleware đổi lỗi 55P03 thành 409 dễ hiểu).
    /// </summary>
    public static async Task FailFastWhileRecalcAsync(IDbConnection conn, IDbTransaction tx, int companyId)
    {
        if (await RunningAsync(conn, tx, companyId))
            await conn.ExecuteAsync($"set local lock_timeout = '{EditWaitSeconds}s'", transaction: tx);
    }
}
