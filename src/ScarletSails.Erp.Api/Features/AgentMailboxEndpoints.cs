using Dapper;
using MailKit;
using MailKit.Search;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="Secret">Mật khẩu ứng dụng / khoá bí mật; trống khi sửa = giữ như cũ. Không bao giờ trả về.</param>
public sealed record MailboxInput(string? Name, string? Auth, string? Host, int Port, bool UseTls, string? Username, string? Secret, string? TenantId, string? ClientId, string? Folder,
    string? AfterRead, string? MoveTo, DateTime Since, bool IsActive);

/// <summary>Hộp thư nhận hoá đơn của agent Lấy hoá đơn (252) và sổ thư đã đọc.</summary>
public static class AgentMailboxEndpoints
{
    public static void Map(RouteGroupBuilder g, RouteGroupBuilder admin)
    {
        admin.MapGet("/mailboxes", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select id, name, auth, host, port, use_tls, username, secret_enc is not null as has_secret, tenant_id, client_id, folder, after_read, move_to, since, is_active, last_read_at, last_error
                from agent_mailboxes where company_id = @companyId order by id
                """, new { companyId = ctx.CompanyId() }));
        });

        admin.MapPost("/mailboxes", async (HttpContext ctx, Db db, MailboxClient mail, MailboxInput i) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(new { id = await SaveAsync(conn, ctx, Shape(i, new MailboxRow { CompanyId = ctx.CompanyId() }, mail)) });
        });

        admin.MapPut("/mailboxes/{id:int}", async (HttpContext ctx, Db db, MailboxClient mail, int id, MailboxInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var old = await LoadAsync(conn, ctx.CompanyId(), id);
            // Đổi máy chủ / tài khoản thì phải nhập lại mật khẩu: không để mật khẩu đã lưu bị gửi tới máy chủ khác.
            if (string.IsNullOrEmpty(i.Secret) && ((i.Host ?? "").Trim() != old.Host || i.Port != old.Port || i.UseTls != old.UseTls || (i.Username ?? "").Trim() != old.Username
                || (i.Auth ?? "password") != old.Auth || (i.TenantId ?? "").Trim() != (old.TenantId ?? "")))
                throw new ErpException("Đổi máy chủ hoặc tài khoản thì nhập lại mật khẩu.");
            await SaveAsync(conn, ctx, Shape(i, old, mail));
            return Results.Ok(new { id });
        });

        admin.MapDelete("/mailboxes/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var m = await LoadAsync(conn, ctx.CompanyId(), id);
            await conn.ExecuteAsync("delete from agent_mailboxes where id = @id", new { id });
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "delete", "agent-mailbox", id, $"{m.Username} ({m.Host})");
            return Results.Ok();
        });

        admin.MapPost("/mailboxes/{id:int}/test", async (HttpContext ctx, Db db, MailboxClient mail, int id) =>
        {
            MailboxRow m;
            await using (var conn = await db.OpenAsync()) m = await LoadAsync(conn, ctx.CompanyId(), id);
            var ct = ctx.RequestAborted;
            using var c = await mail.OpenAsync(m, ct);
            var f = await MailboxClient.FolderAsync(c, m.Folder, ct);
            await f.OpenAsync(FolderAccess.ReadOnly, ct);
            var n = (await f.SearchAsync(SearchQuery.DeliveredAfter(m.Since.Date.AddDays(-1)), ct)).Count;
            if (m.AfterRead == "move") await MailboxClient.FolderAsync(c, m.MoveTo ?? "", ct);
            await c.DisconnectAsync(true, ct);
            return Results.Ok(new { messages = n });
        });

        g.MapGet("/mails", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select a.id, b.name as mailbox, a.sender, a.subject, a.received_at, a.status, a.added, a.detail, a.links, a.read_at
                from agent_mails a join agent_mailboxes b on b.id = a.mailbox_id where a.company_id = @companyId order by a.id desc limit 500
                """, new { companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.VoucherEdit).RequireAnyPerm(Perm.AiAgent, Perm.AiAdmin);
    }

    private static async Task<MailboxRow> LoadAsync(NpgsqlConnection conn, int companyId, int id)
        => await conn.QuerySingleOrDefaultAsync<MailboxRow>($"select {MailboxRow.Cols} from agent_mailboxes where id = @id and company_id = @companyId", new { id, companyId })
           ?? throw new ErpException("Không tìm thấy hộp thư.", 404);

    private static MailboxRow Shape(MailboxInput i, MailboxRow m, MailboxClient mail)
    {
        static string T(string? s, int max, string label, bool required = true)
        {
            var t = (s ?? "").Trim();
            if (required && t == "") throw new ErpException($"Chưa nhập {label}.");
            return t.Length > max ? throw new ErpException($"Ô {label} quá dài.") : t;
        }
        var auth = i.Auth ?? "password";
        if (auth is not ("password" or "microsoft")) throw new ErpException("Cách đăng nhập không hợp lệ.");
        var after = i.AfterRead ?? "keep";
        if (after is not ("keep" or "seen" or "move")) throw new ErpException("Cách xử lý thư sau khi đọc không hợp lệ.");
        if (i.Port is < 1 or > 65535) throw new ErpException("Cổng không hợp lệ.");
        if (i.Since < new DateTime(2020, 1, 1) || i.Since > DateTime.Today.AddDays(1)) throw new ErpException("Ngày bắt đầu đọc thư không hợp lệ.");
        var host = T(i.Host, 200, "máy chủ IMAP");
        var user = T(i.Username, 200, "địa chỉ thư");
        var folder = T(string.IsNullOrWhiteSpace(i.Folder) ? "INBOX" : i.Folder, 200, "thư mục");
        // Đổi hộp thư, thư mục hoặc lùi ngày bắt đầu: đọc lại từ đầu; thư đã đọc nhận ra nhờ mã thư.
        if (host != m.Host || user != m.Username || folder != m.Folder || i.Since.Date < m.Since.Date) (m.UidValidity, m.LastUid) = (null, 0);
        (m.Name, m.Auth, m.Host, m.Port, m.UseTls, m.Username) = (T(i.Name, 100, "tên hộp thư"), auth, host, i.Port, i.UseTls, user);
        (m.TenantId, m.ClientId) = (T(i.TenantId, 100, "mã thư mục (tenant)", auth == "microsoft"), T(i.ClientId, 100, "mã ứng dụng", auth == "microsoft"));
        (m.Folder, m.AfterRead, m.MoveTo) = (folder, after, T(i.MoveTo, 200, "thư mục chuyển đến", after == "move"));
        (m.Since, m.IsActive) = (i.Since.Date, i.IsActive);
        if (!string.IsNullOrEmpty(i.Secret)) m.SecretEnc = mail.Protect(i.Secret.Length > 500 ? throw new ErpException("Mật khẩu quá dài.") : i.Secret);
        if (m.SecretEnc is null) throw new ErpException(auth == "microsoft" ? "Chưa nhập khoá bí mật của ứng dụng." : "Chưa nhập mật khẩu.");
        return m;
    }

    private static async Task<int> SaveAsync(NpgsqlConnection conn, HttpContext ctx, MailboxRow m)
    {
        try
        {
            var id = m.Id != 0
                ? await conn.ExecuteScalarAsync<int>("""
                    update agent_mailboxes set name = @Name, auth = @Auth, host = @Host, port = @Port, use_tls = @UseTls, username = @Username, secret_enc = @SecretEnc,
                        tenant_id = nullif(@TenantId, ''), client_id = nullif(@ClientId, ''), folder = @Folder, after_read = @AfterRead, move_to = nullif(@MoveTo, ''),
                        since = @Since::date, is_active = @IsActive, uid_validity = @UidValidity, last_uid = @LastUid, last_error = null where id = @Id returning id
                    """, m)
                : await conn.ExecuteScalarAsync<int>("""
                    insert into agent_mailboxes(company_id, name, auth, host, port, use_tls, username, secret_enc, tenant_id, client_id, folder, after_read, move_to, since, is_active)
                    values (@CompanyId, @Name, @Auth, @Host, @Port, @UseTls, @Username, @SecretEnc, nullif(@TenantId, ''), nullif(@ClientId, ''), @Folder, @AfterRead,
                            nullif(@MoveTo, ''), @Since::date, @IsActive) returning id
                    """, m);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), m.Id != 0 ? "update" : "create", "agent-mailbox", id, $"{m.Username} ({m.Host}, {m.Folder})");
            return id;
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { throw new ErpException("Hộp thư và thư mục này đã khai.", 409); }
    }
}
