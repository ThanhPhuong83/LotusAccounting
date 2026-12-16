using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Dapper;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MailKit.Security;
using Microsoft.AspNetCore.DataProtection;
using MimeKit;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed class MailboxRow
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public string Name { get; set; } = "";
    public string Auth { get; set; } = "password";
    public string Host { get; set; } = "";
    public int Port { get; set; } = 993;
    public bool UseTls { get; set; } = true;
    public string Username { get; set; } = "";
    public string? SecretEnc { get; set; }
    public string? TenantId { get; set; }
    public string? ClientId { get; set; }
    public string Folder { get; set; } = "INBOX";
    public string AfterRead { get; set; } = "keep";
    public string? MoveTo { get; set; }
    public DateTime Since { get; set; }
    public bool IsActive { get; set; } = true;
    public long? UidValidity { get; set; }
    public long LastUid { get; set; }

    public const string Cols = """
        id as "Id", company_id as "CompanyId", name as "Name", auth as "Auth", host as "Host", port as "Port", use_tls as "UseTls", username as "Username",
        secret_enc as "SecretEnc", tenant_id as "TenantId", client_id as "ClientId", folder as "Folder", after_read as "AfterRead", move_to as "MoveTo",
        since::timestamp as "Since", is_active as "IsActive", uid_validity as "UidValidity", last_uid as "LastUid"
        """;
}

/// <summary>Mở hộp thư IMAP: mật khẩu ứng dụng, hoặc ứng dụng Microsoft 365 (OAuth client credentials). Lỗi trả lời bằng tiếng Việt, không lộ mật khẩu.</summary>
public sealed class MailboxClient(IDataProtectionProvider dp, IConfiguration cfg)
{
    private readonly IDataProtector _protector = dp.CreateProtector("ScarletSails.Erp.Mailbox.v1");
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly ConcurrentDictionary<string, (string Token, DateTime Until)> _tokens = new();

    public string Protect(string secret) => _protector.Protect(secret);

    private string Secret(MailboxRow m)
    {
        if (string.IsNullOrEmpty(m.SecretEnc)) throw new ErpException($"Hộp thư {m.Name}: chưa nhập mật khẩu.");
        try { return _protector.Unprotect(m.SecretEnc); }
        catch (System.Security.Cryptography.CryptographicException) { throw new ErpException($"Hộp thư {m.Name}: không đọc được mật khẩu đã lưu (khoá máy chủ đã đổi) — nhập lại.", 503); }
    }

    public async Task<ImapClient> OpenAsync(MailboxRow m, CancellationToken ct)
    {
        var c = new ImapClient { Timeout = 60_000 };
        try
        {
            // Không mã hoá chỉ dùng được khi máy chủ cho phép rõ (thử trên máy phát triển).
            if (!m.UseTls && !string.Equals(cfg["Agents:AllowPlainImap"], "true", StringComparison.OrdinalIgnoreCase))
                throw new ErpException($"Hộp thư {m.Name}: phải dùng kết nối mã hoá (TLS).");
            await c.ConnectAsync(m.Host.Trim(), m.Port, !m.UseTls ? SecureSocketOptions.None : m.Port == 143 ? SecureSocketOptions.StartTls : SecureSocketOptions.SslOnConnect, ct);
            if (m.Auth == "microsoft") await c.AuthenticateAsync(new SaslMechanismOAuth2(m.Username.Trim(), await TokenAsync(m, ct)), ct);
            else await c.AuthenticateAsync(m.Username.Trim(), Secret(m), ct);
            return c;
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            c.Dispose();
            throw e switch
            {
                ErpException => e,
                AuthenticationException => new ErpException($"Hộp thư {m.Name}: máy chủ thư không nhận đăng nhập. "
                    + (m.Auth == "microsoft" ? "Kiểm tra quyền IMAP.AccessAsApp, dịch vụ chính (service principal) và quyền vào hộp thư." : "Kiểm tra tên đăng nhập, mật khẩu ứng dụng và IMAP đã bật.")),
                SslHandshakeException => new ErpException($"Hộp thư {m.Name}: chứng thư bảo mật của máy chủ thư không hợp lệ hoặc sai cổng."),
                _ => new ErpException($"Hộp thư {m.Name}: không kết nối được {m.Host}:{m.Port}."),
            };
        }
    }

    private async Task<string> TokenAsync(MailboxRow m, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(m.TenantId) || string.IsNullOrWhiteSpace(m.ClientId)) throw new ErpException($"Hộp thư {m.Name}: thiếu mã thư mục (tenant) hoặc mã ứng dụng.");
        var secret = Secret(m);
        var key = $"{m.TenantId}|{m.ClientId}|{MfaRules.Hash(secret)}";
        if (_tokens.TryGetValue(key, out var t) && t.Until > DateTime.UtcNow) return t.Token;
        using var r = await Http.PostAsync($"https://login.microsoftonline.com/{Uri.EscapeDataString(m.TenantId.Trim())}/oauth2/v2.0/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = m.ClientId.Trim(), ["client_secret"] = secret, ["grant_type"] = "client_credentials", ["scope"] = "https://outlook.office365.com/.default",
        }), ct);
        if (!r.IsSuccessStatusCode) throw new ErpException($"Hộp thư {m.Name}: Microsoft không cấp quyền truy cập — kiểm tra mã thư mục, mã ứng dụng, khoá bí mật.");
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        var token = doc.RootElement.GetProperty("access_token").GetString()!;
        _tokens[key] = (token, DateTime.UtcNow.AddSeconds(Math.Max(60, doc.RootElement.GetProperty("expires_in").GetInt32() - 300)));
        return token;
    }

    public static async Task<IMailFolder> FolderAsync(ImapClient c, string name, CancellationToken ct)
    {
        try { return string.Equals(name.Trim(), "INBOX", StringComparison.OrdinalIgnoreCase) ? c.Inbox! : await c.GetFolderAsync(name.Trim(), ct); }
        catch (FolderNotFoundException) { throw new ErpException($"Hộp thư không có thư mục \"{name}\"."); }
    }
}

/// <summary>
/// Agent Lấy hoá đơn (252): đọc thư mới trong hộp thư nhận hoá đơn, lấy tệp XML / ZIP / RAR / 7z / PDF đính kèm (kể cả thư chuyển tiếp dạng tệp .eml) vào hộp hoá đơn đầu vào.
/// Chỉ dùng quy tắc, không gửi nội dung thư cho AI; không mở đường dẫn trong thư (hiện đường dẫn để người dùng tự tải); chỉ nhận hoá đơn ghi đúng mã số thuế của đơn vị.
/// </summary>
public sealed class InvoiceFetchAgent(Db db, MailboxClient mail, ILogger<InvoiceFetchAgent> log) : IAgent
{
    public string Code => AgentRules.InvoiceFetch;
    /// <summary>Đã ghi sổ mà chưa có tệp hoá đơn: xét các hoá đơn mua trong số ngày này.</summary>
    public const int MissingDays = 90;

    private sealed record Found(int Added, int Duplicate, int Rejected, string Status);

    public async Task<AgentOutcome> RunAsync(AgentContext c)
    {
        List<MailboxRow> boxes;
        await using (var conn = await db.OpenAsync(c.Ct))
            boxes = (await conn.QueryAsync<MailboxRow>($"select {MailboxRow.Cols} from agent_mailboxes where company_id = @CompanyId and is_active order by id", new { c.CompanyId })).ToList();
        if (boxes.Count == 0) throw new ErpException("Chưa khai hộp thư nhận hoá đơn — bấm Cấu hình để thêm.");
        int read = 0, added = 0, dup = 0, errors = 0;
        var notes = new List<string>();
        foreach (var m in boxes)
        {
            try
            {
                var r = await ReadAsync(c, m);
                read += r.Read; added += r.Added; dup += r.Duplicate; errors += r.Errors;
                await SetErrorAsync(m.Id, null);
            }
            catch (ErpException e) { errors++; notes.Add(e.Message); await SetErrorAsync(m.Id, e.Message); }
            catch (Exception e) when (e is ImapProtocolException or ImapCommandException or IOException or MailKit.ServiceNotConnectedException)
            {
                log.LogWarning(e, "Đọc hộp thư {Id} lỗi", m.Id);
                errors++;
                var why = $"Hộp thư {m.Name}: kết nối bị ngắt giữa chừng — lượt sau đọc tiếp.";
                notes.Add(why);
                await SetErrorAsync(m.Id, why);
            }
        }
        await using var end = await db.OpenAsync(c.Ct);
        await MissingAsync(end, c);
        var waiting = await end.ExecuteScalarAsync<int>("select count(*)::int from agent_items where company_id = @CompanyId and agent = @Code and status = 'open'", new { c.CompanyId, Code });
        notes.Insert(0, read == 0 ? "Không có thư mới." : $"Đọc {read} thư: thêm {added} hoá đơn{(dup > 0 ? $", {dup} hoá đơn đã có" : "")}.");
        return new(read, added, waiting, errors, string.Join(" ", notes));
    }

    private async Task SetErrorAsync(int id, string? error)
    {
        await using var conn = await db.OpenAsync();
        await conn.ExecuteAsync("update agent_mailboxes set last_read_at = now(), last_error = @error where id = @id", new { id, error = error is null ? null : AgentRules.Cut(error, 1000) });
    }

    private async Task<(int Read, int Added, int Duplicate, int Errors)> ReadAsync(AgentContext c, MailboxRow m)
    {
        using var client = await mail.OpenAsync(m, c.Ct);
        var folder = await MailboxClient.FolderAsync(client, m.Folder, c.Ct);
        await folder.OpenAsync(m.AfterRead == "keep" ? FolderAccess.ReadOnly : FolderAccess.ReadWrite, c.Ct);
        // Máy chủ đánh số lại thư (UIDVALIDITY đổi): đọc lại từ đầu, thư cũ nhận ra nhờ Message-ID.
        var last = m.UidValidity == folder.UidValidity ? m.LastUid : 0;
        var query = SearchQuery.DeliveredAfter(m.Since.Date.AddDays(-1));
        var uids = (await folder.SearchAsync(last > 0 ? SearchQuery.And(query, SearchQuery.Uids(new UniqueIdRange(new UniqueId((uint)last + 1), UniqueId.MaxValue))) : query, c.Ct))
            .Where(u => u.Id > last).OrderBy(u => u.Id).Take(InvoiceMailRules.BatchSize).ToList();
        // Thư lượt trước chưa lưu hết hoá đơn vì lỗi khi lưu: tìm lại theo Message-ID (máy chủ vừa đánh số lại thì đã đọc lại từ đầu).
        if (m.UidValidity == folder.UidValidity)
        {
            List<string> keys;
            await using (var conn = await db.OpenAsync(c.Ct))
                keys = (await conn.QueryAsync<string>("select message_key from agent_mails where mailbox_id = @Id and status = 'error' and retry > 0 order by id limit 20", new { m.Id })).ToList();
            var again = new List<UniqueId>();
            foreach (var k in keys)
                again.AddRange(k.StartsWith($"{folder.UidValidity}:", StringComparison.Ordinal) && uint.TryParse(k[(k.IndexOf(':') + 1)..], out var n) ? [new UniqueId(n)]
                    : await folder.SearchAsync(SearchQuery.HeaderContains("Message-ID", k), c.Ct));
            uids = again.Where(u => u.Id <= last).Distinct().Concat(uids).ToList();
        }
        IMailFolder? target = m.AfterRead == "move" ? await MailboxClient.FolderAsync(client, m.MoveTo ?? "", c.Ct) : null;
        int read = 0, added = 0, dup = 0, errors = 0;
        foreach (var uid in uids)
        {
            c.Ct.ThrowIfCancellationRequested();
            var sum = (await folder.FetchAsync([uid], MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope | MessageSummaryItems.Size | MessageSummaryItems.InternalDate, c.Ct)).FirstOrDefault();
            if (sum is not null)
            {
                read++;
                try
                {
                    var msg = sum.Size > InvoiceMailRules.MaxMessageBytes ? null : await folder.GetMessageAsync(uid, c.Ct);
                    var f = await SaveAsync(c, m, $"{folder.UidValidity}:{uid.Id}", sum, msg);
                    added += f.Added; dup += f.Duplicate;
                    if (f.Status == "error") errors++;
                    // Chỉ đụng tới thư có hoá đơn; thư khác giữ nguyên để người đọc.
                    if (f.Status is "invoice" or "duplicate" && m.AfterRead != "keep")
                    {
                        await folder.AddFlagsAsync(uid, MessageFlags.Seen, true, c.Ct);
                        if (target is not null) await folder.MoveToAsync(uid, target, c.Ct);
                    }
                }
                catch (Exception e) when (e is FormatException or ParseException or MessageNotFoundException)
                {
                    errors++;
                    await using var conn = await db.OpenAsync(c.Ct);
                    await LogAsync(conn, null, c, m, $"{folder.UidValidity}:{uid.Id}", sum, "error", 0, "Không đọc được nội dung thư.", []);
                }
            }
            if (uid.Id <= last) continue;
            await using var up = await db.OpenAsync(c.Ct);
            await up.ExecuteAsync("update agent_mailboxes set uid_validity = @v, last_uid = @u where id = @Id", new { m.Id, v = (long)folder.UidValidity, u = (long)uid.Id });
        }
        await client.DisconnectAsync(true, c.Ct);
        return (read, added, dup, errors);
    }

    private static Task LogAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, AgentContext c, MailboxRow m, string key, IMessageSummary s, string status, int added, string? detail, List<string> links, bool retry = false)
        => conn.ExecuteAsync("""
            insert into agent_mails(company_id, mailbox_id, message_key, sender, subject, received_at, status, added, detail, links, retry)
            values (@CompanyId, @Id, @key, @sender, @subject, @at, @status, @added, @detail, @links, @left)
            on conflict (mailbox_id, message_key) do update set status = excluded.status, added = agent_mails.added + excluded.added, retry = case when @left > 0 then greatest(agent_mails.retry - 1, 0) else 0 end, detail = excluded.detail, links = excluded.links, read_at = now()
            """, new
        {
            c.CompanyId, m.Id, key, sender = AgentRules.Cut(Clean(s.Envelope?.From?.ToString()), 300), subject = AgentRules.Cut(Clean(s.Envelope?.Subject), 500), at = s.InternalDate?.UtcDateTime, status, added,
            detail = detail is null ? null : AgentRules.Cut(detail, 1000), links = links.ToArray(), left = retry ? InvoiceMailRules.SaveRetries : 0,
        }, tx);

    private static string? Clean(string? s) => s?.Replace("\0", "");

    /// <summary>Tệp đính kèm của thư, kể cả trong thư chuyển tiếp dạng tệp. Bỏ tệp vượt cỡ cho phép.</summary>
    private static void Files(MimeEntity? e, List<(string Name, byte[] Content)> files, List<string> skipped, int depth = 0)
    {
        if (depth > 10) return;
        switch (e)
        {
            case Multipart mp: foreach (var x in mp) Files(x, files, skipped, depth + 1); break;
            case MessagePart { Message: { } inner }: Files(inner.Body, files, skipped, depth + 1); break;
            case MimePart p:
                var name = p.FileName ?? (p.ContentType.IsMimeType("*", "xml") ? "hoa-don.xml" : null);
                if (name is null || p.Content is null || files.Count >= 200) return;
                var ext = InvoiceBundle.ExtOf(name);
                if (ext is not ("xml" or "pdf") && !InvoiceBundle.IsArchive(ext)) return;
                using (var ms = new MemoryStream())
                {
                    p.Content.DecodeTo(ms);
                    if (ms.Length > InvoiceBundle.CapOf(ext)) { skipped.Add($"{name} {InvoiceBundle.TooLarge(ext)}"); return; }
                    files.Add((name, ms.ToArray()));
                }
                break;
        }
    }

    private async Task<Found> SaveAsync(AgentContext c, MailboxRow m, string uidKey, IMessageSummary sum, MimeMessage? msg)
    {
        var key = Clean(msg?.MessageId ?? sum.Envelope?.MessageId?.Trim('<', '>')) is { Length: > 0 } mid ? AgentRules.Cut(mid, 300) : uidKey;
        await using var conn = await db.OpenAsync(c.Ct);
        var itemKey = $"mail:{m.Id}:{AgentRules.Cut(key, 160)}";
        var from = AgentRules.Cut(Clean((msg?.From ?? sum.Envelope?.From)?.Mailboxes.FirstOrDefault()?.Address) ?? "không rõ người gửi", 150);
        var subject = AgentRules.Cut(Clean(msg?.Subject ?? sum.Envelope?.Subject), 250);
        if (msg is null)
        {
            await LogAsync(conn, null, c, m, key, sum, "error", 0, "Thư quá lớn (trên 40 MB), chưa đọc.", []);
            await AgentItems.PutAsync(conn, null, c.CompanyId, Code, c.RunId, new("mail", itemKey, "warn", $"Thư quá lớn: {subject}", $"Từ {from}. Thư trên 40 MB, mở hộp thư để tải tệp."));
            return new(0, 0, 0, "error");
        }
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from agent_mails where mailbox_id = @Id and message_key = @key and status <> 'error')", new { m.Id, key }))
            return new(0, 0, 0, "other");   // đã đọc (máy chủ đánh số lại thư, hoặc thư gửi hai lần)

        var raw = new List<(string, byte[])>();
        var problems = new List<string>();
        Files(msg.Body, raw, problems);
        var (files, skipped) = InvoiceBundle.Expand(raw);
        problems.AddRange(skipped.Where(s => InvoiceBundle.ExtOf(s.Path) is "xml" or "pdf" or "zip" or "rar" or "7z").Select(s => $"{s.Path}: {s.Reason}"));
        var tax = await conn.ExecuteScalarAsync<string?>("select nullif(trim(tax_code), '') from companies where id = @CompanyId", new { c.CompanyId });

        var xmls = new List<(BundleXml Ref, EInvoiceReader.Invoice Inv, string Xml)>();
        foreach (var f in files.Where(f => InvoiceBundle.ExtOf(f.Path) == "xml"))
            try
            {
                var xml = new UTF8Encoding(false).GetString(f.Content).TrimStart('﻿').Replace("\0", "");
                var inv = EInvoiceReader.Parse(xml);
                xmls.Add((new(f.Path, inv.Series, inv.Number, inv.SellerTaxCode), inv, xml));
            }
            catch (ErpException e) { problems.Add($"{f.Path}: {e.Message}"); }
        var pdfs = files.Where(f => InvoiceBundle.ExtOf(f.Path) == "pdf").ToList();
        var pair = InvoiceBundle.Pair(xmls.Select(x => x.Ref).ToList(), pdfs.Select(p => p.Path).ToList());

        int added = 0, dup = 0, rejected = 0, unsaved = 0;
        await using var tx = await conn.BeginTransactionAsync(c.Ct);
        foreach (var (r, inv, xml) in xmls)
        {
            var label = $"{inv.Series}-{inv.Number}".Trim('-');
            if (InvoiceMailRules.NotOurs(tax, inv.BuyerTaxCode, inv.SellerTaxCode) is { } why) { rejected++; problems.Add($"{label}: {why}"); continue; }
            if (string.IsNullOrWhiteSpace(inv.SellerTaxCode) || string.IsNullOrWhiteSpace(inv.Number)) { problems.Add($"{r.Path}: thiếu mã số thuế người bán hoặc số hoá đơn"); continue; }
            await tx.SaveAsync("inv", c.Ct);
            try
            {
                var id = await InputInvoiceEndpoints.InsertAsync(conn, tx, c.CompanyId, c.RunAs, inv, xml, r.Path[(r.Path.LastIndexOf('/') + 1)..], "email");
                var isNew = id is not null;
                id ??= await InputInvoiceFiles.FindAsync(conn, tx, c.CompanyId, inv);
                if (id is long iid)
                    foreach (var p in pdfs.Where(p => pair.ByXml.GetValueOrDefault(r.Path)?.Contains(p.Path) == true))
                        if (await InputInvoiceFiles.AddAsync(conn, tx, c.CompanyId, iid, p.Path[(p.Path.LastIndexOf('/') + 1)..], p.Content) is { } over) problems.Add($"{label}: {over}");
                await tx.ReleaseAsync("inv", c.Ct);
                // Đếm sau khi cả hoá đơn và bản PDF đã lưu: lỗi giữa chừng thì hoàn tác cả hai.
                if (isNew) added++; else dup++;
            }
            catch (PostgresException e) { await tx.RollbackAsync("inv", c.Ct); unsaved++; problems.Add($"{label}: không lưu được ({e.MessageText})"); }
        }
        var body = msg.TextBody;
        var mentions = InvoiceMailRules.MentionsInvoice(msg.Subject, body ?? msg.HtmlBody);
        var links = InvoiceMailRules.Links(body, msg.HtmlBody);
        var status = InvoiceMailRules.Status(added, dup, xmls.Count > 0, pdfs.Count > 0, mentions, links.Count > 0);
        var failed = xmls.Count == 0 && problems.Count > 0 && mentions;
        if (failed || unsaved > 0) status = "error";
        await LogAsync(conn, tx, c, m, key, sum, status, added, problems.Count == 0 ? null : string.Join("; ", problems.Take(8)), status is "link" or "pdf_only" or "error" ? links : [], unsaved > 0);
        var (title, detail, level) = status switch
        {
            "link" => ($"Thư chỉ có đường dẫn tải hoá đơn: {subject}", "Mở đường dẫn, tải tệp XML rồi tải lên Hộp hoá đơn đầu vào. Phần mềm không tự mở đường dẫn trong thư.", "warn"),
            "pdf_only" => ($"Thư chỉ có bản PDF, chưa có tệp XML: {subject}", "Xin người bán gửi tệp XML — bản PDF không phải hoá đơn điện tử gốc.", "warn"),
            "error" when unsaved > 0 => ($"Chưa lưu được hoá đơn trong thư: {subject}", $"{string.Join("; ", problems.Take(5))}. Phần mềm tự thử lại ở các lượt sau.", "high"),
            "error" => ($"Không đọc được tệp trong thư: {subject}", string.Join("; ", problems.Take(5)), "warn"),
            _ when rejected > 0 && added == 0 => ($"Hoá đơn không phải của đơn vị: {subject}", string.Join("; ", problems.Take(5)), "warn"),
            _ => ("", "", ""),
        };
        if (title != "")
            await AgentItems.PutAsync(conn, tx, c.CompanyId, Code, c.RunId, new("mail", itemKey, level, title, $"Từ {from}, hộp thư {m.Name}. {detail}", null, "purchase/input-invoices", new { links }));
        else await AgentItems.CloseAsync(conn, tx, c.CompanyId, Code, [itemKey], "Đã lấy được hoá đơn.");
        await tx.CommitAsync(c.Ct);
        return new(added, dup, rejected, status);
    }

    /// <summary>Hoá đơn mua đã ghi sổ mà hộp chưa có tệp: gom một việc, tự đóng khi đủ tệp.</summary>
    private async Task MissingAsync(NpgsqlConnection conn, AgentContext c)
    {
        var to = TodoDigest.VnNow(DateTime.UtcNow).Date;
        var rows = (await conn.QueryAsync<(string No, string? Partner, string? Series, string Invoice, decimal Total)>(InputInvoiceEndpoints.MissingSql("""
            v.voucher_no, coalesce(v.partner_name, p.name), v.invoice_series, v.invoice_no, v.total_amount_vnd
            """), new { c.CompanyId, from = to.AddDays(-MissingDays), to })).ToList();
        if (rows.Count == 0) { await AgentItems.CloseAsync(conn, null, c.CompanyId, Code, ["missing"], "Đã đủ tệp hoá đơn."); return; }
        // Người dùng đã bỏ qua thì chỉ nhắc lại khi số lượng tăng.
        await conn.ExecuteAsync("""
            update agent_items set status = 'open', decided_at = null, decided_by = null where company_id = @CompanyId and agent = @Code and item_key = 'missing'
              and (status = 'done' or (status = 'dismissed' and coalesce((payload->>'count')::int, 0) < @n))
            """, new { c.CompanyId, Code, n = rows.Count });
        await AgentItems.PutAsync(conn, null, c.CompanyId, Code, c.RunId, new("missing", "missing", "warn", $"{rows.Count} hoá đơn mua đã ghi sổ chưa có tệp hoá đơn điện tử",
            $"Trong {MissingDays} ngày gần đây: " + string.Join("; ", rows.Take(8).Select(r => $"{r.No} (HĐ {r.Series}-{r.Invoice}, {r.Partner})")) + (rows.Count > 8 ? "…" : "") + ". Xin người bán gửi lại tệp XML.",
            rows.Sum(r => r.Total), "purchase/input-invoices", new { count = rows.Count }));
    }
}

/// <summary>Bản PDF đi cùng hoá đơn trong hộp hoá đơn đầu vào.</summary>
public static class InputInvoiceFiles
{
    internal static Task<long?> FindAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, EInvoiceReader.Invoice inv)
        => conn.ExecuteScalarAsync<long?>("""
            select id from input_invoices where company_id = @companyId and seller_tax_code = @tax and invoice_series = @series and invoice_no = @no
            """, new { companyId, tax = inv.SellerTaxCode?.Trim(), series = (inv.Series ?? "").Trim().ToUpperInvariant(), no = inv.Number?.Trim() }, tx);

    /// <returns>null = đã lưu (hoặc đã có); chuỗi = lý do không lưu.</returns>
    internal static async Task<string?> AddAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, long invoiceId, string name, byte[] content)
    {
        name = AttachmentRules.SafeName(name);
        if (!content.AsSpan().StartsWith("%PDF"u8)) return $"{name} không phải tệp PDF";
        var q = await AttachmentEndpoints.QuotaAsync(conn, tx, companyId);
        if (AttachmentRules.QuotaError(q.Used, content.Length, q.QuotaMb, q.Staged) is not null) return $"{name} chưa lưu vì hết dung lượng tệp của đơn vị";
        await conn.ExecuteAsync("""
            insert into input_invoice_files(company_id, input_invoice_id, file_name, content_type, size_bytes, sha256, content)
            values (@companyId, @invoiceId, @name, 'application/pdf', @size, @sha, @content) on conflict (input_invoice_id, sha256) do nothing
            """, new { companyId, invoiceId, name, size = content.Length, sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(content)), content }, tx);
        return null;
    }
}
