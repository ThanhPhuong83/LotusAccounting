using System.Data;
using System.Text.RegularExpressions;
using Dapper;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>
/// Nơi lưu nội dung tệp đính kèm (086). Mặc định trong CSDL (bảng attachment_data — có sẵn trong bản sao lưu pg_dump). Cấu hình
/// <c>Attachments__Store=disk</c> + <c>Attachments__Path=/var/lib/scarletsails-erp/attachments</c> → tệp mới ghi ra thư mục: {đơn vị}/{2 ký tự đầu SHA-256}/{SHA-256}
/// (cùng nội dung trong một đơn vị chỉ lưu một bản), attachments.storage = 'disk'. Tệp ghi trước khi commit; không xoá tệp trong giao dịch —
/// <see cref="SweepAsync"/> xoá tệp không còn dòng attachments nào dùng (xoá tệp, xoá chứng từ kéo theo, giao dịch huỷ) sau thời gian chờ.
/// Đọc kiểm lại SHA-256. Tệp cũ trong CSDL chuyển dần ra thư mục bằng <see cref="MoveToDiskAsync"/>.
/// </summary>
public sealed partial class AttachmentStore
{
    /// <summary>Thư mục gốc; null = lưu trong CSDL.</summary>
    public string? Root { get; }

    public bool OnDisk => Root is not null;

    public AttachmentStore(IConfiguration cfg)
    {
        if (!string.Equals(cfg["Attachments:Store"], "disk", StringComparison.OrdinalIgnoreCase)) return;
        var path = cfg["Attachments:Path"];
        if (string.IsNullOrWhiteSpace(path)) throw new InvalidOperationException("Attachments:Store=disk cần Attachments:Path (thư mục lưu tệp đính kèm).");
        Root = Path.GetFullPath(path);
        Directory.CreateDirectory(Root);
    }

    /// <summary>Dùng trong kiểm thử: lưu ra thư mục cho trước (null = trong CSDL).</summary>
    public AttachmentStore(string? root)
    {
        if (root is null) return;
        Root = Path.GetFullPath(root);
        Directory.CreateDirectory(Root);
    }

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex ShaRx();

    public string PathOf(int companyId, string sha)
    {
        if (Root is null) throw new InvalidOperationException("Chưa cấu hình thư mục tệp đính kèm.");
        if (!ShaRx().IsMatch(sha)) throw new ErpException("Mã băm tệp không hợp lệ.");
        return Path.Combine(Root, companyId.ToString(System.Globalization.CultureInfo.InvariantCulture), sha[..2], sha);
    }

    /// <summary>Ghi nội dung tệp vừa thêm (dòng attachments đã có, id <paramref name="attachmentId"/>) vào nơi lưu đang cấu hình.</summary>
    public async Task SaveAsync(IDbConnection conn, IDbTransaction tx, int companyId, long attachmentId, string sha, byte[] content)
    {
        if (!OnDisk)
        {
            await conn.ExecuteAsync("insert into attachment_data(attachment_id, content) values (@attachmentId, @content)", new { attachmentId, content }, tx);
            return;
        }
        await WriteFileAsync(companyId, sha, content);
        await conn.ExecuteAsync("update attachments set storage = 'disk' where id = @attachmentId", new { attachmentId }, tx);
    }

    /// <summary>Ghi tệp (tên tạm rồi đổi tên — không để lại tệp dở); đã có cùng nội dung thì chỉ cập nhật thời điểm (để việc dọn không xoá nhầm).</summary>
    public async Task WriteFileAsync(int companyId, string sha, byte[] content)
    {
        var p = PathOf(companyId, sha);
        if (File.Exists(p) && new FileInfo(p).Length == content.Length)
        {
            File.SetLastWriteTimeUtc(p, DateTime.UtcNow);
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        var tmp = $"{p}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllBytesAsync(tmp, content);
        File.Move(tmp, p, overwrite: true);
    }

    /// <summary>Đọc nội dung tệp theo nơi lưu của dòng (db / disk); tệp trên đĩa mất / hỏng (SHA-256 khác) → lỗi rõ ràng.</summary>
    public async Task<byte[]> ReadAsync(IDbConnection conn, long attachmentId, int companyId, string storage, string sha)
    {
        if (storage != "disk")
            return await conn.QuerySingleAsync<byte[]>("select content from attachment_data where attachment_id = @attachmentId", new { attachmentId });
        if (!OnDisk) throw new ErpException("Tệp được lưu trong thư mục trên máy chủ nhưng máy chủ chưa cấu hình Attachments:Path — báo quản trị.", 500);
        var p = PathOf(companyId, sha);
        if (!File.Exists(p)) throw new ErpException("Không tìm thấy tệp trong thư mục lưu trên máy chủ — báo quản trị khôi phục từ bản sao lưu.", 500);
        var bytes = await File.ReadAllBytesAsync(p);
        if (AttachmentRules.Sha256(bytes) != sha) throw new ErpException("Tệp trong thư mục lưu trên máy chủ đã bị thay đổi / hỏng — báo quản trị khôi phục từ bản sao lưu.", 500);
        return bytes;
    }

    /// <summary>
    /// Xoá tệp trong thư mục không còn dòng attachments (cùng đơn vị, cùng SHA-256, storage = disk) và tệp tạm, chỉ khi đã cũ hơn <paramref name="grace"/>
    /// (tệp vừa ghi của giao dịch chưa commit không bị xoá). Trả số tệp đã xoá.
    /// </summary>
    public async Task<int> SweepAsync(Db db, TimeSpan grace, CancellationToken ct = default)
    {
        if (Root is null) return 0;
        var cutoff = DateTime.UtcNow - grace;
        var removed = 0;
        await using var conn = await db.OpenAsync();
        foreach (var dir in Directory.EnumerateDirectories(Root))
        {
            if (!int.TryParse(Path.GetFileName(dir), out var companyId)) continue;
            var used = (await conn.QueryAsync<string>("select distinct sha256 from attachments where company_id = @companyId and storage = 'disk'",
                new { companyId })).ToHashSet();
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                var name = Path.GetFileName(f);
                if (File.GetLastWriteTimeUtc(f) > cutoff) continue;
                if (name.EndsWith(".tmp", StringComparison.Ordinal) || !used.Contains(name))
                {
                    File.Delete(f);
                    removed++;
                }
            }
        }
        return removed;
    }

    /// <summary>Chuyển tối đa <paramref name="batch"/> tệp đang lưu trong CSDL ra thư mục (ghi tệp, đánh dấu disk, xoá nội dung trong CSDL). Trả (đã chuyển, còn lại).</summary>
    public async Task<(int Moved, int Left)> MoveToDiskAsync(Db db, int batch)
    {
        if (!OnDisk) throw new ErpException("Máy chủ chưa cấu hình lưu tệp ra thư mục (Attachments__Store=disk, Attachments__Path).");
        await using var conn = await db.OpenAsync();
        var rows = (await conn.QueryAsync<(long Id, int CompanyId, string Sha)>(
            "select id, company_id, sha256 from attachments where storage = 'db' order by id limit @batch", new { batch })).ToList();
        var moved = 0;
        foreach (var r in rows)
        {
            await using var tx = await conn.BeginTransactionAsync();
            var content = await conn.QuerySingleOrDefaultAsync<byte[]>(
                "select d.content from attachment_data d join attachments a on a.id = d.attachment_id where a.id = @Id and a.storage = 'db' for update of a", new { r.Id }, tx);
            if (content is null) { await tx.RollbackAsync(); continue; }
            if (AttachmentRules.Sha256(content) != r.Sha) throw new ErpException($"Tệp đính kèm {r.Id}: nội dung trong CSDL không khớp mã băm — dừng chuyển, kiểm tra tay.", 500);
            await WriteFileAsync(r.CompanyId, r.Sha, content);
            await conn.ExecuteAsync("update attachments set storage = 'disk' where id = @Id", new { r.Id }, tx);
            await conn.ExecuteAsync("delete from attachment_data where attachment_id = @Id", new { r.Id }, tx);
            await tx.CommitAsync();
            moved++;
        }
        var left = await conn.ExecuteScalarAsync<int>("select count(*)::int from attachments where storage = 'db'");
        return (moved, left);
    }
}

/// <summary>Dọn tệp đính kèm mồ côi trong thư mục (khi lưu ra đĩa): 10 phút sau khi chạy rồi mỗi 6 giờ; tệp cũ hơn 1 ngày.</summary>
public sealed class AttachmentSweepWorker(AttachmentStore store, Db db, ILogger<AttachmentSweepWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!store.OnDisk) return;
        try { await Task.Delay(TimeSpan.FromMinutes(10), stoppingToken); } catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var n = await store.SweepAsync(db, TimeSpan.FromDays(1), stoppingToken);
                if (n > 0) log.LogInformation("Đã xoá {Count} tệp đính kèm không còn dùng trong thư mục lưu.", n);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Dọn thư mục tệp đính kèm lỗi.");
            }
            try { await Task.Delay(TimeSpan.FromHours(6), stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }
}
