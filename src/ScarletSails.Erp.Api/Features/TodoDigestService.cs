using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Kết quả gửi tóm tắt việc cần làm của một đơn vị.</summary>
public sealed record TodoDigestResult(int Items, int Recipients, int Sent, string? Note);

/// <summary>
/// Email tóm tắt Việc cần làm mỗi sáng: danh sách như Tổng quan › Việc cần làm, gửi cho người dùng còn hoạt động, có email, vào được đơn vị, có quyền
/// lập chứng từ hoặc quản trị, không tự tắt nhận thư. Lượt nền ghi ngày đã gửi trước khi gửi (không gửi hai lần kể cả khi chạy song song).
/// </summary>
public sealed class TodoDigestService(Db db, ILogger<TodoDigestService> log)
{
    public enum Mode { Scheduled, Manual, Test }

    /// <summary>Lượt chạy nền: mọi đơn vị bật gửi thư + bật tóm tắt, đã tới giờ gửi (giờ Việt Nam), hôm nay chưa gửi.</summary>
    public async Task<int> RunAsync(DateTime utcNow, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync();
        if (!await conn.ExecuteScalarAsync<bool>("select pg_try_advisory_lock(hashtext('todo-digest'))")) return 0;
        try
        {
            var vnNow = TodoDigest.VnNow(utcNow);
            var companies = (await conn.QueryAsync<(int Id, int Hour, DateTime? Last)>("""
                select c.id, m.todo_digest_hour, (select max(r.run_date)::timestamp from todo_digest_runs r where r.company_id = c.id)
                from companies c join mail_settings m on m.company_id = c.id
                where c.is_active and m.enabled and m.todo_digest
                """)).ToList();
            var sent = 0;
            foreach (var c in companies.Where(c => TodoDigest.ShouldSend(vnNow, c.Hour, c.Last)))
            {
                ct.ThrowIfCancellationRequested();
                try { sent += (await SendAsync(conn, c.Id, vnNow.Date, Mode.Scheduled, null, ct)).Sent; }
                catch (ErpException ex) { log.LogWarning("Email việc cần làm đơn vị {Company}: {Error}", c.Id, ex.Message); }
            }
            return sent;
        }
        finally
        {
            await conn.ExecuteAsync("select pg_advisory_unlock(hashtext('todo-digest'))");
        }
    }

    /// <param name="mode">Scheduled: chỉ gửi nếu hôm nay chưa gửi (ghi ngày trước). Manual ("Gửi ngay"): gửi mọi người nhận, ghi ngày để lượt nền
    /// không gửi lại. Test: chỉ gửi <paramref name="onlyTo"/>, không ghi ngày.</param>
    public async Task<TodoDigestResult> SendAsync(NpgsqlConnection conn, int companyId, DateTime date, Mode mode, string? onlyTo, CancellationToken ct = default)
    {
        var s = await Mailer.LoadAsync(conn, companyId);
        Mailer.EnsureReady(s);
        if (mode == Mode.Scheduled && await conn.ExecuteAsync("""
                insert into todo_digest_runs(company_id, run_date) values (@companyId, @date::date) on conflict do nothing
                """, new { companyId, date = date.Date }) == 0)
            return new(0, 0, 0, "Hôm nay đã gửi.");
        var items = await TodoEndpoints.BuildAsync(conn, companyId, date.Date, log);
        if (items.Count == 0) return new(0, 0, 0, "Không có việc cần làm — không gửi.");
        var company = await conn.ExecuteScalarAsync<string>("select name from companies where id = @companyId", new { companyId }) ?? "";
        List<(string Name, string Email)> to = mode == Mode.Test
            ? [("bạn", onlyTo!.Trim())]
            : (await conn.QueryAsync<(string Name, string Email)>("""
                select u.full_name, trim(u.email) from users u left join roles r on r.id = u.role_id
                where u.is_active and u.todo_digest and coalesce(trim(u.email), '') <> ''
                  and (u.is_admin or exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @companyId))
                  and (u.is_admin or coalesce(r.permissions && array['voucher.edit', 'sys.admin']::text[], false))
                order by u.full_name
                """, new { companyId })).Where(x => RecurringMail.IsEmail(x.Email)).DistinctBy(x => x.Email.ToLowerInvariant()).ToList();
        var digest = items.Select(i => new TodoDigest.Item(i.Severity, i.Title, i.Detail, i.Amount)).ToList();
        var sent = 0;
        foreach (var (name, email) in to)
        {
            ct.ThrowIfCancellationRequested();
            var (subject, html) = TodoDigest.Build(company, name, digest, date.Date);
            try
            {
                await Mailer.SendAsync(conn, companyId, s!, "todo-digest", email, subject, html, ct);
                sent++;
            }
            catch (ErpException ex)
            {
                if (mode == Mode.Test) throw;
                log.LogWarning("Email việc cần làm tới {To} lỗi: {Error}", email, ex.Message);
            }
        }
        // Ghi ngày đã gửi (lượt nền đã giữ chỗ từ trước; "Gửi ngay" cộng thêm để lượt nền hôm nay không gửi lại).
        if (mode != Mode.Test)
            await conn.ExecuteAsync("""
                insert into todo_digest_runs(company_id, run_date, sent) values (@companyId, @date::date, @sent)
                on conflict (company_id, run_date) do update set sent = todo_digest_runs.sent + excluded.sent
                """, new { companyId, date = date.Date, sent });
        return new(items.Count, to.Count, sent, to.Count == 0 ? "Chưa có người nhận (cần người dùng có email, quyền lập chứng từ / quản trị)." : null);
    }
}

/// <summary>Job nền gửi email việc cần làm mỗi sáng (TodoDigest:Enabled / IntervalMinutes mặc định 15 / StartDelaySeconds mặc định 120).</summary>
public sealed class TodoDigestWorker(TodoDigestService svc, IConfiguration cfg, ILogger<TodoDigestWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.Equals(cfg["TodoDigest:Enabled"], "false", StringComparison.OrdinalIgnoreCase)) return;
        var minutes = int.TryParse(cfg["TodoDigest:IntervalMinutes"], out var m) && m > 0 ? m : 15;
        var delay = int.TryParse(cfg["TodoDigest:StartDelaySeconds"], out var d) && d >= 0 ? d : 120;
        try { await Task.Delay(TimeSpan.FromSeconds(delay), stoppingToken); } catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var n = await svc.RunAsync(DateTime.UtcNow, stoppingToken);
                if (n > 0) log.LogInformation("Đã gửi {Count} email việc cần làm.", n);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Email việc cần làm lỗi.");
            }
            try { await Task.Delay(TimeSpan.FromMinutes(minutes), stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }
}
