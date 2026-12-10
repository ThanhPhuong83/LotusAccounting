using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class AttachmentStoreTests
{
    [Fact]
    public async Task Disk_store_writes_by_company_and_hash_and_verifies_on_read()
    {
        var root = Path.Combine(Path.GetTempPath(), "erp-attach-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new AttachmentStore(root);
            Assert.True(store.OnDisk);
            var content = "%PDF-1.4 thu"u8.ToArray();
            var sha = AttachmentRules.Sha256(content);
            await store.WriteFileAsync(7, sha, content);
            var path = store.PathOf(7, sha);
            Assert.Equal(Path.Combine(Path.GetFullPath(root), "7", sha[..2], sha), path);
            Assert.Equal(content, await store.ReadAsync(null!, 1, 7, "disk", sha));
            // Ghi lại cùng nội dung: không tạo bản thứ hai, không để lại tệp tạm.
            await store.WriteFileAsync(7, sha, content);
            Assert.Single(Directory.GetFiles(Path.Combine(root, "7"), "*", SearchOption.AllDirectories));
            // Tệp bị sửa / mất → lỗi rõ ràng; mã băm lạ (đường dẫn) bị chặn.
            await File.WriteAllBytesAsync(path, "khac"u8.ToArray());
            Assert.Contains("bị thay đổi", (await Assert.ThrowsAsync<ErpException>(() => store.ReadAsync(null!, 1, 7, "disk", sha))).Message);
            File.Delete(path);
            Assert.Contains("Không tìm thấy", (await Assert.ThrowsAsync<ErpException>(() => store.ReadAsync(null!, 1, 7, "disk", sha))).Message);
            Assert.Throws<ErpException>(() => store.PathOf(7, "../../etc/passwd"));
            Assert.Throws<ErpException>(() => store.PathOf(7, sha.ToUpperInvariant()));
            // Chưa cấu hình thư mục mà dòng ghi "disk" → báo quản trị.
            Assert.Contains("chưa cấu hình", (await Assert.ThrowsAsync<ErpException>(() => new AttachmentStore((string?)null).ReadAsync(null!, 1, 7, "disk", sha))).Message);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
