using Dapper;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>
/// Khoá có hạn (bảng app_leases, 321): giữ quyền làm một việc mà không giữ kết nối CSDL trong lúc làm. Lấy / trả bằng kết nối ngắn.
/// Dùng thay khoá tư vấn theo phiên khi việc bên trong tự mở kết nối (giữ khoá phiên = chiếm hai kết nối mỗi lượt).
/// </summary>
public static class Lease
{
    /// <summary>Lấy khoá; đang có người giữ (chưa hết hạn) → null. Dispose để trả khoá (chỉ trả khoá của chính lượt này).</summary>
    public static async Task<IAsyncDisposable?> TryAcquireAsync(Db db, string key, TimeSpan ttl)
    {
        var holder = Guid.NewGuid().ToString("N");
        await using var conn = await db.OpenAsync();
        var got = await conn.ExecuteScalarAsync<bool?>("""
            insert into app_leases(lease_key, holder, expires_at) values (@key, @holder, now() + make_interval(secs => @secs))
            on conflict (lease_key) do update set holder = excluded.holder, expires_at = excluded.expires_at where app_leases.expires_at < now()
            returning true
            """, new { key, holder, secs = ttl.TotalSeconds });
        return got == true ? new Handle(db, key, holder) : null;
    }

    private sealed class Handle(Db db, string key, string holder) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await using var conn = await db.OpenAsync(CancellationToken.None);
            await conn.ExecuteAsync("delete from app_leases where lease_key = @key and holder = @holder", new { key, holder });
        }
    }
}
