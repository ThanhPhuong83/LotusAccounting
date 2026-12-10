using System.Data;
using System.Text.RegularExpressions;
using Dapper;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>
/// Nơi lưu nội dung tệp đính kèm (086, 099). Mặc định trong CSDL (bảng attachment_data — có sẵn trong bản sao lưu pg_dump). Cấu hình
/// <c>Attachments__Store=disk</c> + <c>Attachments__Path=…</c> → thư mục; <c>Attachments__Store=s3</c> + <c>Attachments__S3__Bucket</c>,
/// <c>__ServiceUrl</c> (trống = AWS theo vùng), <c>__Region</c>, <c>__AccessKey</c>, <c>__SecretKey</c>, <c>__PathStyle</c> → kho đối tượng S3 / tương thích.
/// Khoá {đơn vị}/{2 ký tự đầu SHA-256}/{SHA-256} (cùng nội dung trong một đơn vị chỉ lưu một bản), attachments.storage = 'disk' / 's3'. Tệp ghi trước
/// khi commit; không xoá trong giao dịch — <see cref="SweepAsync"/> xoá tệp không còn dòng attachments nào dùng sau thời gian chờ. Đọc kiểm lại SHA-256.
/// Tệp cũ trong CSDL chuyển dần ra nơi lưu đang cấu hình bằng <see cref="MoveToStoreAsync"/>.
/// </summary>
public sealed partial class AttachmentStore
{
    /// <summary>Thư mục gốc (lưu ra thư mục); null nếu không cấu hình thư mục.</summary>
    public string? Root { get; }

    /// <summary>Kho S3 (lưu ra kho đối tượng); null nếu không cấu hình.</summary>
    public S3Client? S3 { get; }

    /// <summary>Nơi lưu tệp MỚI: db / disk / s3.</summary>
    public string Mode { get; } = "db";

    public bool OnDisk => Mode == "disk";

    /// <summary>Tệp mới không nằm trong CSDL (thư mục hoặc S3).</summary>
    public bool External => Mode != "db";

    public AttachmentStore(IConfiguration cfg, IHttpClientFactory? http = null)
    {
        var mode = (cfg["Attachments:Store"] ?? "db").Trim().ToLowerInvariant();
        var path = cfg["Attachments:Path"];
        // Thư mục vẫn đọc được khi chuyển sang S3 (tệp cũ đã ghi ra thư mục).
        if (!string.IsNullOrWhiteSpace(path)) { Root = Path.GetFullPath(path); Directory.CreateDirectory(Root); }
        if (mode == "disk")
        {
            if (Root is null) throw new InvalidOperationException("Attachments:Store=disk cần Attachments:Path (thư mục lưu tệp đính kèm).");
            Mode = "disk";
        }
        else if (mode == "s3")
        {
            var bucket = cfg["Attachments:S3:Bucket"];
            var region = cfg["Attachments:S3:Region"] ?? "us-east-1";
            var ak = cfg["Attachments:S3:AccessKey"];
            var sk = cfg["Attachments:S3:SecretKey"];
            if (string.IsNullOrWhiteSpace(bucket) || string.IsNullOrWhiteSpace(ak) || string.IsNullOrWhiteSpace(sk))
                throw new InvalidOperationException("Attachments:Store=s3 cần Attachments:S3:Bucket, AccessKey, SecretKey (đặt bằng biến môi trường).");
            var url = cfg["Attachments:S3:ServiceUrl"];
            var endpoint = new Uri(string.IsNullOrWhiteSpace(url) ? $"https://s3.{region}.amazonaws.com" : url);
            var pathStyle = bool.TryParse(cfg["Attachments:S3:PathStyle"], out var ps) ? ps : !string.IsNullOrWhiteSpace(url);
            S3 = new S3Client(http?.CreateClient("s3") ?? new HttpClient(), endpoint, bucket, region, ak, sk, pathStyle);
            Mode = "s3";
        }
    }

    /// <summary>Dùng trong kiểm thử: lưu ra thư mục cho trước (null = trong CSDL).</summary>
    public AttachmentStore(string? root)
    {
        if (root is null) return;
        Root = Path.GetFullPath(root);
        Directory.CreateDirectory(Root);
        Mode = "disk";
    }

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex ShaRx();

    public static string KeyOf(int companyId, string sha)
    {
        if (!ShaRx().IsMatch(sha)) throw new ErpException("Mã băm tệp không hợp lệ.");
        return $"{companyId.ToString(System.Globalization.CultureInfo.InvariantCulture)}/{sha[..2]}/{sha}";
    }

    public string PathOf(int companyId, string sha)
    {
        if (Root is null) throw new InvalidOperationException("Chưa cấu hình thư mục tệp đính kèm.");
        return Path.Combine(Root, KeyOf(companyId, sha).Replace('/', Path.DirectorySeparatorChar));
    }

    /// <summary>Ghi nội dung tệp vừa thêm (dòng attachments đã có, id <paramref name="attachmentId"/>) vào nơi lưu đang cấu hình.</summary>
    public async Task SaveAsync(IDbConnection conn, IDbTransaction tx, int companyId, long attachmentId, string sha, byte[] content)
    {
        if (!External)
        {
            await conn.ExecuteAsync("insert into attachment_data(attachment_id, content) values (@attachmentId, @content)", new { attachmentId, content }, tx);
            return;
        }
        await WriteFileAsync(companyId, sha, content);
        await conn.ExecuteAsync("update attachments set storage = @Mode where id = @attachmentId", new { attachmentId, Mode }, tx);
    }

    /// <summary>
    /// Ghi tệp ra nơi lưu ngoài CSDL. Thư mục: tên tạm rồi đổi tên; đã có cùng nội dung thì chỉ cập nhật thời điểm. S3: luôn ghi lại (cùng khoá, cùng
    /// nội dung) — làm mới thời điểm để việc dọn không xoá nhầm tệp vừa dùng lại.
    /// </summary>
    public async Task WriteFileAsync(int companyId, string sha, byte[] content)
    {
        if (Mode == "s3")
        {
            await S3!.PutAsync(KeyOf(companyId, sha), content);
            return;
        }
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

    /// <summary>Đọc nội dung tệp theo nơi lưu của dòng (db / disk / s3); tệp mất / hỏng (SHA-256 khác) → lỗi rõ ràng.</summary>
    public async Task<byte[]> ReadAsync(IDbConnection conn, long attachmentId, int companyId, string storage, string sha)
    {
        byte[]? bytes;
        switch (storage)
        {
            case "disk":
                if (Root is null) throw new ErpException("Tệp được lưu trong thư mục trên máy chủ nhưng máy chủ chưa cấu hình Attachments:Path — báo quản trị.", 500);
                var p = PathOf(companyId, sha);
                bytes = File.Exists(p) ? await File.ReadAllBytesAsync(p) : null;
                break;
            case "s3":
                if (S3 is null) throw new ErpException("Tệp được lưu trên kho S3 nhưng máy chủ chưa cấu hình Attachments:S3 — báo quản trị.", 500);
                bytes = await S3.GetAsync(KeyOf(companyId, sha));
                break;
            default:
                return await conn.QuerySingleAsync<byte[]>("select content from attachment_data where attachment_id = @attachmentId", new { attachmentId });
        }
        if (bytes is null) throw new ErpException("Không tìm thấy tệp ở nơi lưu ngoài CSDL — báo quản trị khôi phục từ bản sao lưu.", 500);
        if (AttachmentRules.Sha256(bytes) != sha) throw new ErpException("Tệp ở nơi lưu ngoài CSDL đã bị thay đổi / hỏng — báo quản trị khôi phục từ bản sao lưu.", 500);
        return bytes;
    }

    /// <summary>
    /// Xoá tệp ở nơi lưu đang cấu hình (thư mục / S3) không còn dòng attachments (cùng đơn vị, cùng SHA-256, cùng nơi lưu) và tệp tạm, chỉ khi đã cũ hơn
    /// <paramref name="grace"/> (tệp vừa ghi của giao dịch chưa commit không bị xoá). Trả số tệp đã xoá.
    /// </summary>
    public async Task<int> SweepAsync(Db db, TimeSpan grace, CancellationToken ct = default)
    {
        if (!External) return 0;
        var cutoff = DateTime.UtcNow - grace;
        var removed = 0;
        await using var conn = await db.OpenAsync();
        if (Mode == "s3")
        {
            // Cả kho (kể cả đơn vị đã xoá); khoá {đơn vị}/{sha[:2]}/{sha} → còn dùng khi có dòng cùng đơn vị + SHA-256 đang lưu S3.
            var used = (await conn.QueryAsync<string>("select distinct company_id || '/' || sha256 from attachments where storage = 's3'")).ToHashSet();
            foreach (var (key, modified) in await S3!.ListAsync("", ct))
            {
                // Chỉ đụng khoá đúng dạng của ERP — kho dùng chung với dữ liệu khác không bị xoá nhầm.
                var parts = key.Split('/');
                if (parts.Length != 3 || !int.TryParse(parts[0], out _) || parts[2].Length != 64 || !parts[2].StartsWith(parts[1], StringComparison.Ordinal)) continue;
                if (modified > cutoff || used.Contains($"{parts[0]}/{parts[2]}")) continue;
                await S3.DeleteAsync(key, ct);
                removed++;
            }
            return removed;
        }
        foreach (var dir in Directory.EnumerateDirectories(Root!))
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

    /// <summary>
    /// Chuyển tối đa <paramref name="batch"/> tệp đang lưu trong CSDL (và, khi lưu S3, tệp đang ở thư mục) ra nơi lưu đang cấu hình. Trả (đã chuyển, còn lại).
    /// </summary>
    public async Task<(int Moved, int Left)> MoveToStoreAsync(Db db, int batch)
    {
        if (!External) throw new ErpException("Máy chủ chưa cấu hình lưu tệp ngoài CSDL (Attachments__Store=disk hoặc s3).");
        await using var conn = await db.OpenAsync();
        var from = Mode == "s3" && Root is not null ? new[] { "db", "disk" } : ["db"];
        var rows = (await conn.QueryAsync<(long Id, int CompanyId, string Sha, string Storage)>(
            "select id, company_id, sha256, storage from attachments where storage = any(@from) order by id limit @batch", new { from, batch })).ToList();
        var moved = 0;
        foreach (var r in rows)
        {
            await using var tx = await conn.BeginTransactionAsync();
            byte[]? content;
            if (r.Storage == "db")
                content = await conn.QuerySingleOrDefaultAsync<byte[]>(
                    "select d.content from attachment_data d join attachments a on a.id = d.attachment_id where a.id = @Id and a.storage = 'db' for update of a", new { r.Id }, tx);
            else
            {
                await conn.ExecuteAsync("select 1 from attachments where id = @Id for update", new { r.Id }, tx);
                var p = PathOf(r.CompanyId, r.Sha);
                content = File.Exists(p) ? await File.ReadAllBytesAsync(p) : null;
            }
            if (content is null) { await tx.RollbackAsync(); continue; }
            if (AttachmentRules.Sha256(content) != r.Sha) throw new ErpException($"Tệp đính kèm {r.Id}: nội dung không khớp mã băm — dừng chuyển, kiểm tra tay.", 500);
            await WriteFileAsync(r.CompanyId, r.Sha, content);
            await conn.ExecuteAsync("update attachments set storage = @Mode where id = @Id", new { r.Id, Mode }, tx);
            if (r.Storage == "db") await conn.ExecuteAsync("delete from attachment_data where attachment_id = @Id", new { r.Id }, tx);
            await tx.CommitAsync();
            moved++;
        }
        var left = await conn.ExecuteScalarAsync<int>("select count(*)::int from attachments where storage = any(@from)", new { from });
        return (moved, left);
    }

    /// <summary>Giữ tên cũ (086).</summary>
    public Task<(int Moved, int Left)> MoveToDiskAsync(Db db, int batch) => MoveToStoreAsync(db, batch);
}

/// <summary>Dọn tệp đính kèm mồ côi trong thư mục (khi lưu ra đĩa): 10 phút sau khi chạy rồi mỗi 6 giờ; tệp cũ hơn 1 ngày.</summary>
public sealed class AttachmentSweepWorker(AttachmentStore store, Db db, ILogger<AttachmentSweepWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!store.External) return;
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
