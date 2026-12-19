using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Tệp đính kèm của chứng từ (mọi loại, cả mua bán / kho), đơn hàng / báo giá, tài sản, khế ước vay, đối tượng (078), đề nghị thu / chi (080).
/// Xem: quyền xem màn chủ (chứng từ / đơn hàng / đề nghị: xem chứng từ; tài sản / khế ước / đối tượng: xem danh mục). Thêm: quyền sửa màn chủ.
/// Xoá: thêm điều kiện là người tải lên hoặc người có quyền ghi sổ. Chứng từ thuộc kỳ đã khoá sổ, đề nghị đã gửi duyệt / đã duyệt không thêm / xoá được
/// (giữ nguyên hồ sơ đã chốt). Tổng dung lượng tệp của đơn vị không vượt hạn mức ở Tuỳ chọn đơn vị (080).
/// </summary>
public static class AttachmentEndpoints
{
    private sealed record FileRow(long Id, string FileName, string ContentType, int SizeBytes, int? UploadedBy, string? UploadedByName, DateTime UploadedAt);

    private sealed record FileOwnerRow(long? VoucherId, int? OrderId, int? AssetId, int? LoanId, int? PartnerId, int? CashRequestId, int? JobId, string FileName, int? UploadedBy,
        int? QcInspectionId = null, int? CloseTaskId = null, int? BomId = null, int? NcrId = null, long? DmsVisitId = null, int? DmsRequestId = null, int? DmsOutletId = null,
        int? DmsDeliveryId = null)
    {
        public (AttachmentOwner Owner, long Id) Owner
            => AttachmentOwners.Of(VoucherId, OrderId, AssetId, LoanId, PartnerId, CashRequestId, JobId, QcInspectionId, CloseTaskId, BomId, NcrId, DmsVisitId, DmsRequestId, DmsOutletId, DmsDeliveryId);
    }

    private sealed record OwnerRow(string Label, DateTime? PostingDate, bool Frozen);

    /// <summary>Phạm vi dữ liệu (164): tệp của chứng từ / đơn hàng / đề nghị theo phạm vi của chủ; chủ khác (tài sản, khế ước…) chỉ người không giới hạn.</summary>
    private static async Task ScopeAsync(HttpContext ctx, IDbConnection conn, IDbTransaction? tx, AttachmentOwner o, long id)
    {
        if (o.Column is "dms_visit_id" or "dms_request_id" or "dms_outlet_id" or "dms_delivery_id")
        {
            // Bán hàng hiện trường: giới hạn theo khu vực phụ trách (310), không theo phạm vi dữ liệu.
            await DmsStore.EnsureOwnerAreaAsync(ctx, conn, tx, o.Column, id);
            return;
        }
        if (!ctx.Scoped()) return;
        switch (o.Column)
        {
            case "voucher_id": await DataScopeGuard.VoucherAsync(ctx, conn, id, tx); break;
            case "order_id": await DataScopeGuard.OrderAsync(ctx, conn, (int)id, tx); break;
            case "cash_request_id": await DataScopeGuard.CashRequestAsync(ctx, conn, (int)id, tx); break;
            default: throw new ErpException(DataScopeRules.Denied, 403);
        }
    }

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
                await ScopeAsync(ctx, conn, null, o, id);
                var (_, date, frozen) = await OwnerOf(conn, null, o, companyId, id);
                var periodLocked = date is DateTime d && await PeriodLocked(conn, companyId, d);
                var locked = periodLocked || frozen;
                var files = await ListAsync(conn, o, id);
                return Results.Ok(new
                {
                    locked,
                    locked_reason = periodLocked ? "Kỳ đã khoá sổ — chỉ xem, không thêm / xoá tệp." : frozen ? o.FrozenMessage : null,
                    can_add = !locked && ctx.User.HasPerm(o.EditPerm),
                    max_bytes = AttachmentRules.MaxBytes, max_files = AttachmentRules.MaxPerVoucher, extensions = AttachmentRules.Extensions,
                    files = files.Select(f => Shape(ctx, o, f, locked)),
                });
            }).RequirePerm(o.ViewPerm).ScopeAware();

            g.MapPost($"/{o.Route}/{{id:long}}/attachments", async (HttpContext ctx, Db db, AttachmentStore store, long id, IFormFile file) =>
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
                await ScopeAsync(ctx, conn, tx, o, id);
                // Khoá dòng chủ: hai lần tải cùng lúc không vượt số tệp tối đa / không trùng.
                var (label, date, frozen) = await OwnerOf(conn, tx, o, companyId, id, forUpdate: true);
                if (date is DateTime d) await VoucherService.EnsurePeriodOpen(conn, tx, companyId, d);
                if (frozen) throw new ErpException(o.FrozenMessage!);
                var existing = await conn.QuerySingleAsync<(int Count, string? Same)>($"""
                    select count(*)::int, max(file_name) filter (where sha256 = @sha) from attachments where {o.Column} = @id
                    """, new { id, sha }, tx);
                if (existing.Same is not null) throw new ErpException($"Tệp này đã đính kèm vào {o.Label} (\"{existing.Same}\").");
                if (existing.Count >= AttachmentRules.MaxPerVoucher)
                    throw new ErpException($"Mỗi {o.Label} đính kèm tối đa {AttachmentRules.MaxPerVoucher} tệp.");
                var quota = await QuotaAsync(conn, tx, companyId);
                if (AttachmentRules.QuotaError(quota.Used, content.Length, quota.QuotaMb, quota.Staged) is string over) throw new ErpException(over);

                var aid = await conn.ExecuteScalarAsync<long>($"""
                    insert into attachments(company_id, {o.Column}, file_name, content_type, size_bytes, sha256, uploaded_by)
                    values (@companyId, @id, @name, @type, @size, @sha, @userId) returning id
                    """, new { companyId, id, name, type = kind.ContentType, size = content.Length, sha, userId }, tx);
                await store.SaveAsync(conn, tx, companyId, aid, sha, content);
                await Audit.WriteAsync(conn, tx, companyId, userId, "attach", AuditEntity(o), id, $"{label}: {name} ({content.Length:N0} byte)");
                await tx.CommitAsync();
                var row = (await ListAsync(conn, o, id)).Single(f => f.Id == aid);
                return Results.Ok(Shape(ctx, o, row, false));
            }).RequirePerm(o.EditPerm).DisableAntiforgery().ScopeAware();
        }

        // Nội dung tệp: quyền xem theo chủ của tệp.
        g.MapGet("/attachments/{id:long}/content", async (HttpContext ctx, Db db, AttachmentStore store, long id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var a = await FileOwnerAsync(conn, null, companyId, id);
            var (o, oid) = a.Owner;
            if (!ctx.User.HasPerm(o.ViewPerm)) throw new ErpException($"Bạn không có quyền xem tệp đính kèm của {o.Label}.", 403);
            await ScopeAsync(ctx, conn, null, o, oid);
            var f = await conn.QuerySingleAsync<(string Name, string Type, string Storage, string Sha)>(
                "select file_name, content_type, storage, sha256 from attachments where id = @id", new { id });
            var content = await store.ReadAsync(conn, id, companyId, f.Storage, f.Sha);
            // Loại tệp lấy từ danh sách cho phép (không theo trình duyệt gửi lên); trình duyệt không được đoán lại loại.
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.File(content, f.Type, f.Name);
        }).ScopeAware();

        g.MapDelete("/attachments/{id:long}", async (HttpContext ctx, Db db, long id) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var a = await FileOwnerAsync(conn, tx, companyId, id);
            var (o, ownerId) = a.Owner;
            if (!ctx.User.HasPerm(o.EditPerm)) throw new ErpException($"Bạn không có quyền sửa {o.Label} nên không xoá được tệp đính kèm.", 403);
            await ScopeAsync(ctx, conn, tx, o, ownerId);
            if (a.UploadedBy != userId && !ctx.User.HasPerm(Perm.VoucherPost))
                throw new ErpException("Chỉ người tải tệp lên hoặc người có quyền ghi sổ mới xoá được tệp đính kèm.", 403);
            var (label, date, frozen) = await OwnerOf(conn, tx, o, companyId, ownerId, forUpdate: true);
            if (date is DateTime d) await VoucherService.EnsurePeriodOpen(conn, tx, companyId, d);
            if (frozen) throw new ErpException(o.FrozenMessage!);
            await conn.ExecuteAsync("delete from attachments where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "detach", AuditEntity(o), ownerId, $"{label}: {a.FileName}");
            await tx.CommitAsync();
            return Results.Ok();
        }).ScopeAware();

        // Dung lượng tệp đính kèm của đơn vị: theo loại chủ, theo tháng tải lên, tệp lớn nhất, tệp giữ tạm (gói hoá đơn);
        // quản trị xem thêm mọi đơn vị + dung lượng CSDL (tệp nằm trong CSDL nên sao lưu lớn theo).
        // Chuyển dần tệp cũ đang lưu trong CSDL ra thư mục (khi đã cấu hình lưu ra thư mục) — quản trị hệ thống, mỗi lần tối đa batch tệp.
        async Task<IResult> Move(HttpContext ctx, Db db, AttachmentStore store, int? batch)
        {
            if (!(ctx.User.IsAdmin() || ctx.User.HasPerm(Perm.SysAdmin))) throw new ErpException("Chỉ quản trị hệ thống chuyển nơi lưu tệp.", 403);
            var (moved, left) = await store.MoveToStoreAsync(db, Math.Clamp(batch ?? 200, 1, 2000));
            await using var conn = await db.OpenAsync();
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "attach-move", "attachment", 0,
                $"Chuyển {moved} tệp ra {(store.Mode == "s3" ? "kho S3" : "thư mục")}, còn {left}");
            return Results.Ok(new { moved, left, store = store.Mode });
        }
        g.MapPost("/attachments/storage/move-to-disk", Move);
        g.MapPost("/attachments/storage/move-to-store", Move);

        // Dọn ngay tệp không còn dùng trong thư mục lưu (việc nền tự chạy mỗi 6 giờ) — tệp cũ hơn 1 ngày.
        g.MapPost("/attachments/storage/sweep", async (HttpContext ctx, Db db, AttachmentStore store) =>
        {
            if (!(ctx.User.IsAdmin() || ctx.User.HasPerm(Perm.SysAdmin))) throw new ErpException("Chỉ quản trị hệ thống dọn thư mục tệp.", 403);
            return Results.Ok(new { removed = await store.SweepAsync(db, TimeSpan.FromDays(1)) });
        });

        g.MapGet("/attachments/usage", async (HttpContext ctx, Db db, AttachmentStore store) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var byOwner = (await conn.QueryAsync<(string Kind, int Files, long Bytes)>($"""
                select {AttachmentOwners.KindSql("a")}, count(*)::int, coalesce(sum(size_bytes), 0)::bigint
                from attachments a where company_id = @companyId group by 1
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
            // Mỗi loại chủ một bí danh o0, o1…: o0 = chứng từ, o1 = đơn hàng (thứ tự AttachmentOwners.All).
            var owners = AttachmentOwners.All;
            var largest = await conn.QueryAsync($"""
                select * from (
                    select a.id, a.file_name, a.content_type, a.size_bytes, a.uploaded_at, u.full_name as uploaded_by_name,
                           {AttachmentOwners.KindSql("a")} as owner_kind,
                           coalesce({string.Join(", ", owners.Select(o => "a." + o.Column))}) as owner_id,
                           coalesce({string.Join(", ", owners.Select((o, i) => o.NameOf("o" + i)))}) as owner_name,
                           o0.voucher_type, o1.kind as order_kind
                    from attachments a
                    left join users u on u.id = a.uploaded_by
                    {string.Join("\n", owners.Select((o, i) => $"left join {o.Table} o{i} on o{i}.{o.IdColumn} = a.{o.Column}"))}
                    where a.company_id = @companyId
                ) x where owner_kind = any(@kinds)
                order by size_bytes desc, id limit 50
                """, new { companyId, kinds });
            var quotaMb = await conn.ExecuteScalarAsync<int?>("select attachment_quota_mb from company_settings where company_id = @companyId", new { companyId });
            var staging = await conn.QuerySingleAsync<(int Files, long Bytes)>(
                """
                select count(*)::int, coalesce(sum(size_bytes), 0)::bigint from (
                    select size_bytes from attachment_staging where company_id = @companyId and (parked_id is not null or created_at >= now() - interval '1 day')
                    union all select size_bytes from receipt_scans where company_id = @companyId) x
                """,
                new { companyId });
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
                var disk = await conn.QuerySingleAsync<(int Files, long Bytes, int DbFiles)>("""
                    select count(*) filter (where storage <> 'db')::int, coalesce(sum(size_bytes) filter (where storage <> 'db'), 0)::bigint,
                           count(*) filter (where storage = 'db')::int
                    from attachments
                    """);
                all = new
                {
                    companies, database_bytes = sizes.Database, attachment_data_bytes = sizes.Data,
                    store = store.Mode, disk_files = disk.Files, disk_bytes = disk.Bytes, db_files = disk.DbFiles,
                };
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
                max_bytes = AttachmentRules.MaxBytes, quota_bytes = quotaMb * AttachmentRules.Mb, all,
            });
        }).RequirePerm(Perm.VoucherView);
    }

    /// <summary>Nhật ký: tệp của chứng từ giữ tên "voucher" như trước; chủ khác theo tên bảng.</summary>
    private static string AuditEntity(AttachmentOwner o) => o.Kind == "voucher" ? "voucher" : o.Table;

    /// <summary>
    /// Tên hiển thị + ngày ghi sổ (chỉ chứng từ — để kiểm kỳ khoá) + bộ tệp đang bị khoá theo trạng thái chủ (đề nghị đã gửi duyệt…);
    /// không thuộc đơn vị → 404.
    /// </summary>
    private static async Task<OwnerRow> OwnerOf(IDbConnection conn, IDbTransaction? tx, AttachmentOwner o, int companyId, long id, bool forUpdate = false)
    {
        var date = o.PeriodLocked ? "t.posting_date::timestamp" : "null::timestamp";
        var row = await conn.QuerySingleOrDefaultAsync<OwnerRow>(
            $"""select {o.NameOf("t")} as "Label", {date} as "PostingDate", {o.FrozenOf("t")} as "Frozen" from {o.Table} t """
            + $"where t.{o.IdColumn} = @id and t.company_id = @companyId{(forUpdate ? " for update" : "")}",
            new { id, companyId }, tx);
        return row ?? throw new ErpException($"Không tìm thấy {o.Label}.", 404);
    }

    /// <summary>
    /// Hạn mức (MB, null = không giới hạn) và dung lượng tệp đơn vị đang dùng = tệp đính kèm + tệp gói hoá đơn mua đang giữ tạm (Staged — giữ chỗ cho tệp
    /// sẽ đính kèm khi lập hoá đơn; quá 1 ngày tự xoá). Khoá dòng tuỳ chọn đơn vị để hai lần tải cùng lúc không cùng lọt hạn mức.
    /// </summary>
    internal static async Task<(int? QuotaMb, long Used, long Staged)> QuotaAsync(IDbConnection conn, IDbTransaction tx, int companyId)
    {
        var quota = await conn.ExecuteScalarAsync<int?>(
            "select attachment_quota_mb from company_settings where company_id = @companyId for update", new { companyId }, tx);
        if (quota is null) return (null, 0, 0);
        var (files, staged) = await conn.QuerySingleAsync<(long Files, long Staged)>("""
            select (select coalesce(sum(size_bytes), 0)::bigint from attachments where company_id = @companyId),
                   (select coalesce(sum(size_bytes), 0)::bigint from attachment_staging where company_id = @companyId and (parked_id is not null or created_at >= now() - interval '1 day'))
                   + (select coalesce(sum(size_bytes), 0)::bigint from receipt_scans where company_id = @companyId)
                   + (select coalesce(sum(size_bytes), 0)::bigint from input_invoice_files where company_id = @companyId)
            """, new { companyId }, tx);
        return (quota, files + staged, staged);
    }

    private static async Task<FileOwnerRow> FileOwnerAsync(IDbConnection conn, IDbTransaction? tx, int companyId, long id)
        => await conn.QuerySingleOrDefaultAsync<FileOwnerRow>("""
               select voucher_id as "VoucherId", order_id as "OrderId", asset_id as "AssetId", loan_id as "LoanId", partner_id as "PartnerId",
                      cash_request_id as "CashRequestId", job_id as "JobId", file_name as "FileName", uploaded_by as "UploadedBy",
                      qc_inspection_id as "QcInspectionId", close_task_id as "CloseTaskId", bom_id as "BomId", ncr_id as "NcrId",
                      dms_visit_id as "DmsVisitId", dms_request_id as "DmsRequestId",
                      dms_outlet_id as "DmsOutletId", dms_delivery_id as "DmsDeliveryId"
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
