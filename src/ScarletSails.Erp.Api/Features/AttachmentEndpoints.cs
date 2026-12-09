using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Tệp đính kèm chứng từ (mọi loại chứng từ, cả mua bán / kho). Xem: quyền xem chứng từ. Thêm: quyền sửa chứng từ.
/// Xoá: người tải lên hoặc người có quyền ghi sổ. Kỳ đã khoá sổ không thêm / xoá được (giữ nguyên hồ sơ đã chốt).
/// </summary>
public static class AttachmentEndpoints
{
    private sealed record FileRow(long Id, string FileName, string ContentType, int SizeBytes, int? UploadedBy, string? UploadedByName, DateTime UploadedAt);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("").RequireAuthorization().CompanyScope();

        g.MapGet("/vouchers/{id:long}/attachments", async (HttpContext ctx, Db db, long id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var v = await VoucherOf(conn, companyId, id);
            var locked = await PeriodLocked(conn, companyId, v.PostingDate);
            var files = await ListAsync(conn, id);
            return Results.Ok(new
            {
                locked,
                can_add = !locked && ctx.User.HasPerm(Perm.VoucherEdit),
                max_bytes = AttachmentRules.MaxBytes, max_files = AttachmentRules.MaxPerVoucher, extensions = AttachmentRules.Extensions,
                files = files.Select(f => Shape(ctx, f, locked)),
            });
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/vouchers/{id:long}/attachments", async (HttpContext ctx, Db db, long id, IFormFile file) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            var name = AttachmentRules.SafeName(file.FileName);
            if (file.Length > AttachmentRules.MaxBytes)
                throw new ErpException($"Tệp \"{name}\" lớn hơn {AttachmentRules.MaxBytes / 1024 / 1024} MB — hãy nén / giảm độ phân giải rồi đính kèm lại.");
            byte[] content;
            using (var ms = new MemoryStream((int)file.Length))
            {
                await file.CopyToAsync(ms);
                content = ms.ToArray();
            }
            var kind = AttachmentRules.Detect(name, content);
            var sha = AttachmentRules.Sha256(content);

            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            // Khoá dòng chứng từ: hai lần tải cùng lúc không vượt số tệp tối đa / không trùng.
            var v = await conn.QuerySingleOrDefaultAsync<(string Type, string No, DateTime PostingDate)?>("""
                select voucher_type, voucher_no, posting_date::timestamp from vouchers where id = @id and company_id = @companyId for update
                """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy chứng từ.", 404);
            await VoucherService.EnsurePeriodOpen(conn, tx, companyId, v.PostingDate);
            var existing = await conn.QuerySingleAsync<(int Count, string? Same)>("""
                select count(*)::int, max(file_name) filter (where sha256 = @sha) from attachments where voucher_id = @id
                """, new { id, sha }, tx);
            if (existing.Same is not null) throw new ErpException($"Tệp này đã đính kèm vào chứng từ (\"{existing.Same}\").");
            if (existing.Count >= AttachmentRules.MaxPerVoucher)
                throw new ErpException($"Mỗi chứng từ đính kèm tối đa {AttachmentRules.MaxPerVoucher} tệp.");

            var aid = await conn.ExecuteScalarAsync<long>("""
                insert into attachments(company_id, voucher_id, file_name, content_type, size_bytes, sha256, uploaded_by)
                values (@companyId, @id, @name, @type, @size, @sha, @userId) returning id
                """, new { companyId, id, name, type = kind.ContentType, size = content.Length, sha, userId }, tx);
            await conn.ExecuteAsync("insert into attachment_data(attachment_id, content) values (@aid, @content)", new { aid, content }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "attach", "voucher", id, $"{v.Type} {v.No}: {name} ({content.Length:N0} byte)");
            await tx.CommitAsync();
            var row = (await ListAsync(conn, id)).Single(f => f.Id == aid);
            return Results.Ok(Shape(ctx, row, false));
        }).RequirePerm(Perm.VoucherEdit).DisableAntiforgery();

        g.MapGet("/attachments/{id:long}/content", async (HttpContext ctx, Db db, long id) =>
        {
            await using var conn = await db.OpenAsync();
            var f = await conn.QuerySingleOrDefaultAsync<(string Name, string Type, byte[] Content)?>("""
                select a.file_name, a.content_type, d.content
                from attachments a join attachment_data d on d.attachment_id = a.id
                where a.id = @id and a.company_id = @companyId
                """, new { id, companyId = ctx.CompanyId() }) ?? throw new ErpException("Không tìm thấy tệp đính kèm.", 404);
            // Loại tệp lấy từ danh sách cho phép (không theo trình duyệt gửi lên); trình duyệt không được đoán lại loại.
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.File(f.Content, f.Type, f.Name);
        }).RequirePerm(Perm.VoucherView);

        g.MapDelete("/attachments/{id:long}", async (HttpContext ctx, Db db, long id) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var a = await conn.QuerySingleOrDefaultAsync<(long VoucherId, string Name, int? UploadedBy, string Type, string No, DateTime PostingDate)?>("""
                select a.voucher_id, a.file_name, a.uploaded_by, v.voucher_type, v.voucher_no, v.posting_date::timestamp
                from attachments a join vouchers v on v.id = a.voucher_id
                where a.id = @id and a.company_id = @companyId
                """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy tệp đính kèm.", 404);
            if (a.UploadedBy != userId && !ctx.User.HasPerm(Perm.VoucherPost))
                throw new ErpException("Chỉ người tải tệp lên hoặc người có quyền ghi sổ mới xoá được tệp đính kèm.", 403);
            await VoucherService.EnsurePeriodOpen(conn, tx, companyId, a.PostingDate);
            await conn.ExecuteAsync("delete from attachments where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "detach", "voucher", a.VoucherId, $"{a.Type} {a.No}: {a.Name}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);
    }

    private static async Task<(string Type, DateTime PostingDate)> VoucherOf(System.Data.IDbConnection conn, int companyId, long id)
        => await conn.QuerySingleOrDefaultAsync<(string Type, DateTime PostingDate)?>(
               "select voucher_type, posting_date::timestamp from vouchers where id = @id and company_id = @companyId", new { id, companyId })
           ?? throw new ErpException("Không tìm thấy chứng từ.", 404);

    private static Task<bool> PeriodLocked(System.Data.IDbConnection conn, int companyId, DateTime date)
        => conn.ExecuteScalarAsync<bool>(
            "select exists(select 1 from fiscal_periods where company_id = @companyId and year = @y and month = @m and is_locked)",
            new { companyId, y = date.Year, m = date.Month });

    private static async Task<List<FileRow>> ListAsync(System.Data.IDbConnection conn, long voucherId)
        => (await conn.QueryAsync<FileRow>("""
            select a.id as "Id", a.file_name as "FileName", a.content_type as "ContentType", a.size_bytes as "SizeBytes",
                   a.uploaded_by as "UploadedBy", u.full_name as "UploadedByName", a.uploaded_at as "UploadedAt"
            from attachments a left join users u on u.id = a.uploaded_by
            where a.voucher_id = @voucherId
            order by a.uploaded_at, a.id
            """, new { voucherId })).ToList();

    private static object Shape(HttpContext ctx, FileRow f, bool locked) => new
    {
        id = f.Id, file_name = f.FileName, content_type = f.ContentType, size_bytes = f.SizeBytes,
        preview = AttachmentRules.PreviewOf(f.ContentType),
        uploaded_by_name = f.UploadedByName, uploaded_at = f.UploadedAt,
        can_delete = !locked && ctx.User.HasPerm(Perm.VoucherEdit) && (f.UploadedBy == ctx.UserId() || ctx.User.HasPerm(Perm.VoucherPost)),
    };
}
