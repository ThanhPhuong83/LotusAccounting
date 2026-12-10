using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Tệp đính kèm của chứng từ (mọi loại, cả mua bán / kho), đơn hàng / báo giá, tài sản, khế ước vay, đối tượng (078).
/// Xem: quyền xem màn chủ (chứng từ / đơn hàng: xem chứng từ; tài sản / khế ước / đối tượng: xem danh mục). Thêm: quyền sửa màn chủ.
/// Xoá: thêm điều kiện là người tải lên hoặc người có quyền ghi sổ. Chứng từ thuộc kỳ đã khoá sổ không thêm / xoá được (giữ nguyên hồ sơ đã chốt).
/// </summary>
public static class AttachmentEndpoints
{
    private sealed record FileRow(long Id, string FileName, string ContentType, int SizeBytes, int? UploadedBy, string? UploadedByName, DateTime UploadedAt);

    private sealed record FileOwnerRow(long? VoucherId, int? OrderId, int? AssetId, int? LoanId, int? PartnerId, string FileName, int? UploadedBy);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("").RequireAuthorization().CompanyScope();

        foreach (var owner in AttachmentOwners.All)
        {
            var o = owner;
            g.MapGet($"/{o.Route}/{{id:long}}/attachments", async (HttpContext ctx, Db db, long id) =>
            {
                var companyId = ctx.CompanyId();
                await using var conn = await db.OpenAsync();
                var (_, date) = await OwnerOf(conn, null, o, companyId, id);
                var locked = date is DateTime d && await PeriodLocked(conn, companyId, d);
                var files = await ListAsync(conn, o, id);
                return Results.Ok(new
                {
                    locked,
                    can_add = !locked && ctx.User.HasPerm(o.EditPerm),
                    max_bytes = AttachmentRules.MaxBytes, max_files = AttachmentRules.MaxPerVoucher, extensions = AttachmentRules.Extensions,
                    files = files.Select(f => Shape(ctx, o, f, locked)),
                });
            }).RequirePerm(o.ViewPerm);

            g.MapPost($"/{o.Route}/{{id:long}}/attachments", async (HttpContext ctx, Db db, long id, IFormFile file) =>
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
                // Khoá dòng chủ: hai lần tải cùng lúc không vượt số tệp tối đa / không trùng.
                var (label, date) = await OwnerOf(conn, tx, o, companyId, id, forUpdate: true);
                if (date is DateTime d) await VoucherService.EnsurePeriodOpen(conn, tx, companyId, d);
                var existing = await conn.QuerySingleAsync<(int Count, string? Same)>($"""
                    select count(*)::int, max(file_name) filter (where sha256 = @sha) from attachments where {o.Column} = @id
                    """, new { id, sha }, tx);
                if (existing.Same is not null) throw new ErpException($"Tệp này đã đính kèm vào {o.Label} (\"{existing.Same}\").");
                if (existing.Count >= AttachmentRules.MaxPerVoucher)
                    throw new ErpException($"Mỗi {o.Label} đính kèm tối đa {AttachmentRules.MaxPerVoucher} tệp.");

                var aid = await conn.ExecuteScalarAsync<long>($"""
                    insert into attachments(company_id, {o.Column}, file_name, content_type, size_bytes, sha256, uploaded_by)
                    values (@companyId, @id, @name, @type, @size, @sha, @userId) returning id
                    """, new { companyId, id, name, type = kind.ContentType, size = content.Length, sha, userId }, tx);
                await conn.ExecuteAsync("insert into attachment_data(attachment_id, content) values (@aid, @content)", new { aid, content }, tx);
                await Audit.WriteAsync(conn, tx, companyId, userId, "attach", AuditEntity(o), id, $"{label}: {name} ({content.Length:N0} byte)");
                await tx.CommitAsync();
                var row = (await ListAsync(conn, o, id)).Single(f => f.Id == aid);
                return Results.Ok(Shape(ctx, o, row, false));
            }).RequirePerm(o.EditPerm).DisableAntiforgery();
        }

        // Nội dung tệp: quyền xem theo chủ của tệp.
        g.MapGet("/attachments/{id:long}/content", async (HttpContext ctx, Db db, long id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var a = await FileOwnerAsync(conn, null, companyId, id);
            var (o, _) = AttachmentOwners.Of(a.VoucherId, a.OrderId, a.AssetId, a.LoanId, a.PartnerId);
            if (!ctx.User.HasPerm(o.ViewPerm)) throw new ErpException($"Bạn không có quyền xem tệp đính kèm của {o.Label}.", 403);
            var f = await conn.QuerySingleAsync<(string Name, string Type, byte[] Content)>("""
                select a.file_name, a.content_type, d.content
                from attachments a join attachment_data d on d.attachment_id = a.id
                where a.id = @id
                """, new { id });
            // Loại tệp lấy từ danh sách cho phép (không theo trình duyệt gửi lên); trình duyệt không được đoán lại loại.
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.File(f.Content, f.Type, f.Name);
        });

        g.MapDelete("/attachments/{id:long}", async (HttpContext ctx, Db db, long id) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var a = await FileOwnerAsync(conn, tx, companyId, id);
            var (o, ownerId) = AttachmentOwners.Of(a.VoucherId, a.OrderId, a.AssetId, a.LoanId, a.PartnerId);
            if (!ctx.User.HasPerm(o.EditPerm)) throw new ErpException($"Bạn không có quyền sửa {o.Label} nên không xoá được tệp đính kèm.", 403);
            if (a.UploadedBy != userId && !ctx.User.HasPerm(Perm.VoucherPost))
                throw new ErpException("Chỉ người tải tệp lên hoặc người có quyền ghi sổ mới xoá được tệp đính kèm.", 403);
            var (label, date) = await OwnerOf(conn, tx, o, companyId, ownerId);
            if (date is DateTime d) await VoucherService.EnsurePeriodOpen(conn, tx, companyId, d);
            await conn.ExecuteAsync("delete from attachments where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "detach", AuditEntity(o), ownerId, $"{label}: {a.FileName}");
            await tx.CommitAsync();
            return Results.Ok();
        });

        // Dung lượng tệp đính kèm của đơn vị: theo loại chủ, theo tháng tải lên, tệp lớn nhất, tệp giữ tạm (gói hoá đơn);
        // quản trị xem thêm mọi đơn vị + dung lượng CSDL (tệp nằm trong CSDL nên sao lưu lớn theo).
        g.MapGet("/attachments/usage", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var byOwner = (await conn.QueryAsync<(string Kind, int Files, long Bytes)>("""
                select case when voucher_id is not null then 'voucher' when order_id is not null then 'order' when asset_id is not null then 'asset'
                            when loan_id is not null then 'loan' else 'partner' end, count(*)::int, coalesce(sum(size_bytes), 0)::bigint
                from attachments where company_id = @companyId group by 1
                """, new { companyId })).ToDictionary(x => x.Kind);
            var byVoucherType = await conn.QueryAsync("""
                select v.voucher_type, count(*)::int as files, sum(a.size_bytes)::bigint as bytes
                from attachments a join vouchers v on v.id = a.voucher_id
                where a.company_id = @companyId group by v.voucher_type order by 3 desc
                """, new { companyId });
            var byMonth = await conn.QueryAsync("""
                select to_char(date_trunc('month', uploaded_at at time zone 'Asia/Ho_Chi_Minh'), 'YYYY-MM') as month, count(*)::int as files,
                       sum(size_bytes)::bigint as bytes
                from attachments where company_id = @companyId group by 1 order by 1 desc limit 24
                """, new { companyId });
            // Tệp lớn nhất: chỉ các loại chủ người dùng được xem.
            var kinds = AttachmentOwners.All.Where(o => ctx.User.HasPerm(o.ViewPerm)).Select(o => o.Kind).ToArray();
            var largest = await conn.QueryAsync($"""
                select * from (
                    select a.id, a.file_name, a.content_type, a.size_bytes, a.uploaded_at, u.full_name as uploaded_by_name,
                           case when a.voucher_id is not null then 'voucher' when a.order_id is not null then 'order' when a.asset_id is not null then 'asset'
                                when a.loan_id is not null then 'loan' else 'partner' end as owner_kind,
                           coalesce(a.voucher_id, a.order_id, a.asset_id, a.loan_id, a.partner_id) as owner_id,
                           coalesce({AttachmentOwners.Voucher.NameOf("v")}, {AttachmentOwners.Order.NameOf("o")}, {AttachmentOwners.Asset.NameOf("fa")},
                                    {AttachmentOwners.Loan.NameOf("lc")}, {AttachmentOwners.Partner.NameOf("p")}) as owner_name,
                           v.voucher_type, o.kind as order_kind
                    from attachments a
                    left join users u on u.id = a.uploaded_by
                    left join vouchers v on v.id = a.voucher_id
                    left join orders o on o.id = a.order_id
                    left join fixed_assets fa on fa.id = a.asset_id
                    left join loan_contracts lc on lc.id = a.loan_id
                    left join partners p on p.id = a.partner_id
                    where a.company_id = @companyId
                ) x where owner_kind = any(@kinds)
                order by size_bytes desc, id limit 50
                """, new { companyId, kinds });
            var staging = await conn.QuerySingleAsync<(int Files, long Bytes)>(
                "select count(*)::int, coalesce(sum(size_bytes), 0)::bigint from attachment_staging where company_id = @companyId", new { companyId });
            object? all = null;
            if (ctx.User.IsAdmin() || ctx.User.HasPerm(Perm.SysAdmin))
            {
                var companies = await conn.QueryAsync("""
                    select c.id, c.code, c.name, count(a.id)::int as files, coalesce(sum(a.size_bytes), 0)::bigint as bytes
                    from companies c left join attachments a on a.company_id = c.id
                    group by c.id, c.code, c.name order by 5 desc, c.code
                    """);
                var sizes = await conn.QuerySingleAsync<(long Database, long Data)>("""
                    select pg_database_size(current_database()), pg_total_relation_size('attachment_data')
                    """);
                all = new { companies, database_bytes = sizes.Database, attachment_data_bytes = sizes.Data };
            }
            return Results.Ok(new
            {
                files = byOwner.Values.Sum(x => x.Files), bytes = byOwner.Values.Sum(x => x.Bytes),
                by_owner = AttachmentOwners.All.Select(o => new
                {
                    kind = o.Kind, label = o.Label,
                    files = byOwner.TryGetValue(o.Kind, out var x) ? x.Files : 0, bytes = byOwner.TryGetValue(o.Kind, out var y) ? y.Bytes : 0L,
                }),
                by_voucher_type = byVoucherType, by_month = byMonth, largest,
                staging_files = staging.Files, staging_bytes = staging.Bytes,
                max_bytes = AttachmentRules.MaxBytes, all,
            });
        }).RequirePerm(Perm.VoucherView);
    }

    /// <summary>Nhật ký: tệp của chứng từ giữ tên "voucher" như trước; chủ khác theo tên bảng.</summary>
    private static string AuditEntity(AttachmentOwner o) => o.Kind == "voucher" ? "voucher" : o.Table;

    /// <summary>Tên hiển thị + ngày ghi sổ (chỉ chứng từ — để kiểm kỳ khoá) của chủ; không thuộc đơn vị → 404.</summary>
    private static async Task<(string Label, DateTime? PostingDate)> OwnerOf(IDbConnection conn, IDbTransaction? tx, AttachmentOwner o, int companyId, long id,
        bool forUpdate = false)
    {
        var date = o.PeriodLocked ? "t.posting_date::timestamp" : "null::timestamp";
        var row = await conn.QuerySingleOrDefaultAsync<(string Label, DateTime? PostingDate)?>(
            $"select {o.NameOf("t")}, {date} from {o.Table} t where t.id = @id and t.company_id = @companyId{(forUpdate ? " for update" : "")}",
            new { id, companyId }, tx);
        return row ?? throw new ErpException($"Không tìm thấy {o.Label}.", 404);
    }

    private static async Task<FileOwnerRow> FileOwnerAsync(IDbConnection conn, IDbTransaction? tx, int companyId, long id)
        => await conn.QuerySingleOrDefaultAsync<FileOwnerRow>("""
               select voucher_id as "VoucherId", order_id as "OrderId", asset_id as "AssetId", loan_id as "LoanId", partner_id as "PartnerId",
                      file_name as "FileName", uploaded_by as "UploadedBy"
               from attachments where id = @id and company_id = @companyId
               """, new { id, companyId }, tx)
           ?? throw new ErpException("Không tìm thấy tệp đính kèm.", 404);

    private static Task<bool> PeriodLocked(IDbConnection conn, int companyId, DateTime date)
        => conn.ExecuteScalarAsync<bool>(
            "select exists(select 1 from fiscal_periods where company_id = @companyId and year = @y and month = @m and is_locked)",
            new { companyId, y = date.Year, m = date.Month });

    private static async Task<List<FileRow>> ListAsync(IDbConnection conn, AttachmentOwner o, long ownerId)
        => (await conn.QueryAsync<FileRow>($"""
            select a.id as "Id", a.file_name as "FileName", a.content_type as "ContentType", a.size_bytes as "SizeBytes",
                   a.uploaded_by as "UploadedBy", u.full_name as "UploadedByName", a.uploaded_at as "UploadedAt"
            from attachments a left join users u on u.id = a.uploaded_by
            where a.{o.Column} = @ownerId
            order by a.uploaded_at, a.id
            """, new { ownerId })).ToList();

    private static object Shape(HttpContext ctx, AttachmentOwner o, FileRow f, bool locked) => new
    {
        id = f.Id, file_name = f.FileName, content_type = f.ContentType, size_bytes = f.SizeBytes,
        preview = AttachmentRules.PreviewOf(f.ContentType),
        uploaded_by_name = f.UploadedByName, uploaded_at = f.UploadedAt,
        can_delete = AttachmentOwners.CanDelete(locked, ctx.User.HasPerm(o.EditPerm), f.UploadedBy == ctx.UserId(), ctx.User.HasPerm(Perm.VoucherPost)),
    };
}
