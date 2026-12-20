using System.Collections.Concurrent;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Chuông thông báo (242): gom việc của chính người dùng (chờ mình duyệt, kết quả phê duyệt, góp ý / báo lỗi, việc CRM, cảnh báo vận hành) và việc cần làm
/// của đơn vị. Không lưu thông báo — tính từ dữ liệu nghiệp vụ; chỉ lưu phần đã đọc (notification_reads). Nguồn nào lỗi thì bỏ qua, không hỏng cả chuông.
/// </summary>
public static class NotificationEndpoints
{
    /// <param name="Key">Khoá ổn định của thông báo; việc gộp (Count &gt; 1) giữ nguyên khoá, số tăng thì thành chưa đọc.</param>
    /// <param name="Scope">me = của chính người dùng; company = việc của đơn vị.</param>
    /// <param name="DocKind">Có khi bấm mở thẳng được chứng từ (voucher / order / cash_request).</param>
    public sealed record Item(string Key, string Scope, string Severity, string Title, string? Detail, int Count, DateTime? At, string Route,
        string? DocKind = null, string? DocType = null, long? VoucherId = null, int? OrderId = null);
    public sealed record ReadKey(string Key, int Count);
    public sealed record ReadInput(List<ReadKey>? Items);

    /// <summary>Kết quả phê duyệt, góp ý cũ hơn số ngày này không báo nữa.</summary>
    private const int RecentDays = 14;
    private const int MaxRows = 50;

    /// <summary>Việc cần làm của đơn vị chạy nhiều truy vấn (tuổi nợ, thuế…) — giữ 5 phút, dùng chung mọi người trong đơn vị.</summary>
    private static readonly TimeSpan TodoFor = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan TodoRefreshFor = TimeSpan.FromSeconds(20);
    private static readonly ConcurrentDictionary<int, (DateTime At, Lazy<Task<List<TodoEndpoints.TodoItem>>> Items)> Todos = new();

    private static string Money(decimal v) => v.ToString("#,0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"));

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/notifications").RequireAuthorization().CompanyScope();

        // refresh: người dùng bấm tải lại — tính lại việc của đơn vị (không dùng bản giữ 5 phút).
        g.MapGet("", async (HttpContext ctx, Db db, ILoggerFactory logs, bool? refresh) =>
        {
            var log = logs.CreateLogger("Notifications");
            // Việc của đơn vị tính trên toàn đơn vị: người bị giới hạn phạm vi dữ liệu không được xem (như màn Việc cần làm).
            // Lấy trước khi mở kết nối: hàm này tự mở kết nối riêng, không giữ hai kết nối cùng lúc.
            var todos = ctx.User.HasPerm(Perm.VoucherView) && !ctx.DataScope().Restricted ? await TodoAsync(db, ctx.CompanyId(), refresh == true, log) : null;
            await using var conn = await db.OpenAsync();
            var items = await PersonalAsync(conn, ctx, log);
            if (todos is not null)
                items.AddRange(todos
                    .Where(t => t.Key != "approvals")   // đã có mục chờ chính mình duyệt
                    .Select(t => new Item("todo:" + t.Key, "company", t.Severity, t.Title, t.Detail, t.Count, null, t.Route)));

            var me = new { userId = ctx.UserId(), companyId = ctx.CompanyId() };
            var reads = (await conn.QueryAsync<(string Key, int Count)>(
                "select key, count from notification_reads where user_id = @userId and company_id = @companyId", me)).ToDictionary(x => x.Key, x => x.Count);
            // Việc đã hết → bỏ dấu đã đọc (lần sau có lại là mới); số giảm → hạ mốc để lần tăng sau vẫn báo.
            var counts = items.ToDictionary(i => i.Key, i => i.Count);
            var gone = reads.Keys.Where(k => !counts.ContainsKey(k)).ToArray();
            var lower = reads.Where(r => counts.TryGetValue(r.Key, out var c) && c < r.Value).Select(r => r.Key).ToArray();
            if (gone.Length > 0)
                await conn.ExecuteAsync("delete from notification_reads where user_id = @userId and company_id = @companyId and key = any(@gone)", new { me.userId, me.companyId, gone });
            if (lower.Length > 0)
                await conn.ExecuteAsync("""
                    update notification_reads r set count = x.c from unnest(@lower, @now) as x(k, c)
                    where r.user_id = @userId and r.company_id = @companyId and r.key = x.k
                    """, new { me.userId, me.companyId, lower, now = lower.Select(k => counts[k]).ToArray() });
            return Results.Ok(new
            {
                items = items.Select(i => new
                {
                    key = i.Key, scope = i.Scope, severity = i.Severity, title = i.Title, detail = i.Detail, count = i.Count, at = i.At, route = i.Route,
                    doc = i.DocKind is null ? null : new { doc_kind = i.DocKind, doc_type = i.DocType, voucher_id = i.VoucherId, order_id = i.OrderId },
                    unread = !reads.TryGetValue(i.Key, out var seen) || i.Count > seen,
                }),
            });
        }).ScopeAware();

        // Đánh dấu đã đọc đúng số lượng người dùng đang thấy.
        g.MapPost("/read", async (HttpContext ctx, Db db, ReadInput input) =>
        {
            var rows = (input.Items ?? []).Where(x => x.Key is { Length: > 0 and <= 150 }).GroupBy(x => x.Key).Select(x => x.First()).Take(500).ToList();
            if (rows.Count == 0) return Results.Ok();
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                insert into notification_reads(user_id, company_id, key, count)
                select @userId, @companyId, k, greatest(c, 0) from unnest(@keys, @counts) as x(k, c)
                on conflict (user_id, company_id, key) do update set count = excluded.count, read_at = now()
                """, new { userId = ctx.UserId(), companyId = ctx.CompanyId(), keys = rows.Select(x => x.Key).ToArray(), counts = rows.Select(x => x.Count).ToArray() });
            return Results.Ok();
        }).ScopeAware();
    }

    private static Task<List<TodoEndpoints.TodoItem>> TodoAsync(Db db, int companyId, bool refresh, ILogger log)
    {
        var now = DateTime.UtcNow;
        var max = refresh ? TodoRefreshFor : TodoFor;
        // Nhiều người hỏi cùng lúc chỉ tính một lần (Lazy); qua ngày mới thì tính lại.
        bool Fresh((DateTime At, Lazy<Task<List<TodoEndpoints.TodoItem>>> Items) e)
            => now - e.At < max && e.At.ToLocalTime().Date == DateTime.Today && !(e.Items.IsValueCreated && e.Items.Value.IsFaulted);
        (DateTime, Lazy<Task<List<TodoEndpoints.TodoItem>>>) New() => (now, new(async () =>
        {
            await using var conn = await db.OpenAsync();
            return await TodoEndpoints.BuildAsync(conn, companyId, DateTime.Today, log);
        }));
        return Safe(Todos.AddOrUpdate(companyId, _ => New(), (_, e) => Fresh(e) ? e : New()).Items);

        async Task<List<TodoEndpoints.TodoItem>> Safe(Lazy<Task<List<TodoEndpoints.TodoItem>>> t)
        {
            try { return await t.Value; }
            catch (Exception e) { log.LogWarning(e, "Thông báo: việc cần làm lỗi"); return []; }
        }
    }

    private static async Task<List<Item>> PersonalAsync(NpgsqlConnection conn, HttpContext ctx, ILogger log)
    {
        var companyId = ctx.CompanyId();
        var userId = ctx.UserId();
        var items = new List<Item>();

        async Task Try(string name, bool allowed, Func<Task> f)
        {
            if (!allowed) return;
            try { await f(); }
            catch (Exception e) { log.LogWarning(e, "Thông báo {Name} lỗi", name); }
        }

        // Chờ chính mình duyệt (kể cả duyệt thay) — cùng điều kiện với tab "Chờ tôi duyệt".
        await Try("approvals", ctx.User.HasPerm(Perm.VoucherView), async () =>
        {
            var rows = await conn.QueryAsync<(long Id, int Level, string? No, decimal Amount, string? By, DateTime Since, string Step, bool Overdue)>($"""
                select a.id, a.current_level, a.doc_no, a.amount, su.full_name, approval_level_since(a.id), s.name,
                       coalesce(rs.enabled, false) and now() - approval_level_since(a.id) >= make_interval(hours => rs.overdue_hours)
                from approval_requests a join approval_request_steps s on s.request_id = a.id and s.level = a.current_level
                left join approval_reminder_settings rs on rs.company_id = a.company_id left join users su on su.id = a.submitted_by
                where a.company_id = @companyId and a.status = 'pending' and a.submitted_by is distinct from @userId
                  and approval_actor_for(a.id, a.current_level, @userId, current_date) is not null and (not @scoped or {ApprovalEndpoints.ScopeSql})
                order by a.id desc limit {MaxRows}
                """, new { companyId, userId, scoped = ctx.Scoped() });
            items.AddRange(rows.Select(r => new Item($"appr:{r.Id}:{r.Level}", "me", r.Overdue ? "high" : "warn", $"{r.No} chờ bạn duyệt",
                $"{Money(r.Amount)} đ — {r.Step}" + (r.By is null ? "" : $", {r.By} gửi") + (r.Overdue ? ", đã quá hạn duyệt" : ""), 1, r.Since, "overview/approvals")));
        });

        // Giá đề nghị tại điểm bán (317) chờ duyệt, thuộc khu vực mình phụ trách.
        await Try("dms-prices", ctx.User.HasPerm(Perm.DmsView), async () =>
        {
            var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
            var (n, at) = await conn.QuerySingleAsync<(int, DateTime?)>("""
                select count(*)::int, max(q.created_at) from dms_price_requests q left join dms_outlets ol on ol.partner_id = q.partner_id
                left join dms_visits v on v.id = q.visit_id left join dms_routes r on r.id = v.route_id
                where q.company_id = @companyId and q.status = 'pending' and q.user_id <> @userId and (@areas::int[] is null or ol.area_id = any(@areas) or r.area_id = any(@areas))
                """, new { companyId, userId, areas });
            if (n > 0) items.Add(new Item("dms-prices", "me", "warn", $"{n} đơn có giá đề nghị chờ duyệt", "Ghé thăm, đơn hiện trường › Giá đề nghị", n, at, "sales/dms-visits"));
        });

        // Giao hàng (318): khách nhận thiếu, phần thiếu chưa nhập lại kho (hoá đơn bán: chờ ở Trả hàng).
        await Try("dms-deliveries", ctx.User.HasPerm(Perm.DmsView), async () =>
        {
            var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
            var (n, at) = await conn.QuerySingleAsync<(int, DateTime?)>("""
                select count(*)::int, max(d.confirmed_at) from dms_deliveries d join vouchers v on v.id = d.voucher_id left join dms_outlets ol on ol.partner_id = v.partner_id
                where d.company_id = @companyId and d.status = 'confirmed' and (@areas::int[] is null or ol.area_id = any(@areas))
                  and exists(select 1 from dms_delivery_lines l where l.delivery_id = d.id and l.received < l.shipped)
                  and case when v.voucher_type = 'XK' then d.return_voucher_id is null else exists(select 1 from dms_returns q where q.delivery_id = d.id and (q.status = 'pending' or q.status = 'done' and q.voucher_id is null)) end
                """, new { companyId, areas });
            if (n > 0) items.Add(new Item("dms-deliveries", "me", "warn", $"{n} lần giao hàng khách nhận thiếu, chưa xử lý phần thiếu", "Giao hàng điểm bán › Giao thiếu", n, at, "sales/dms-deliveries"));
        });

        // Kết quả những gì mình gửi duyệt, do người khác quyết định.
        await Try("approval-results", ctx.User.HasPerm(Perm.VoucherView), async () =>
        {
            var rows = await conn.QueryAsync<(long Id, string Status, string? No, decimal Amount, DateTime At, string? By, string? Note, string DocKind, string DocType,
                long? VoucherId, int? OrderId, bool Draft)>($"""
                select a.id, a.status, a.doc_no, a.amount, a.decided_at, u.full_name, x.note,
                       case when a.voucher_id is not null then 'voucher' when a.order_id is not null then 'order' else 'cash_request' end, a.doc_type,
                       a.voucher_id, a.order_id, coalesce(v.status = 'draft', false)
                from approval_requests a
                join lateral (select user_id, note from approval_actions where request_id = a.id and action in ('approve', 'reject') order by id desc limit 1) x on true
                left join users u on u.id = x.user_id left join vouchers v on v.id = a.voucher_id
                where a.company_id = @companyId and a.submitted_by = @userId and a.status in ('approved', 'rejected') and x.user_id is distinct from @userId
                  and a.decided_at > now() - make_interval(days => {RecentDays}) and (not @scoped or {ApprovalEndpoints.ScopeSql})
                  -- Đã gửi duyệt lại thì kết quả lần trước không còn việc gì.
                  and not exists(select 1 from approval_requests n where n.id > a.id and n.company_id = a.company_id
                                 and (n.voucher_id = a.voucher_id or n.order_id = a.order_id or n.cash_request_id = a.cash_request_id))
                order by a.decided_at desc limit {MaxRows}
                """, new { companyId, userId, scoped = ctx.Scoped() });
            items.AddRange(rows.Select(r =>
            {
                var rejected = r.Status == "rejected";
                return new Item($"res:{r.Id}", "me", rejected ? "high" : r.Draft ? "warn" : "info", $"{r.No} {(rejected ? "bị từ chối" : "đã được duyệt")}",
                    $"{Money(r.Amount)} đ" + (r.By is null ? "" : $" — {r.By}") + (string.IsNullOrWhiteSpace(r.Note) ? "" : $": {r.Note}")
                    + (!rejected && r.Draft ? " — chứng từ còn nháp, chưa ghi sổ" : ""), 1, r.At, "overview/approvals", r.DocKind, r.DocType, r.VoucherId, r.OrderId);
            }));
        });

        // Góp ý / báo lỗi: phiếu của mình có trả lời / đổi trạng thái; quản trị: phiếu được giao cho mình và phiếu mới chưa giao (người khác quản trị không mở được phiếu của người khác).
        var admin = ctx.User.HasPerm(Perm.SysAdmin);
        await Try("issues", true, async () =>
        {
            // c = trả lời cuối của người khác; answered = mình đã trả lời sau đó.
            var rows = await conn.QueryAsync<(int Id, string Title, string Status, DateTime At, bool Mine, bool Assigned, long? Cid, DateTime? CAt, string? By, bool Answered, string? Creator)>($"""
                select i.id, i.title, i.status, i.updated_at, i.created_by is not distinct from @userId, i.assigned_to is not distinct from @userId, c.id, c.at, c.full_name,
                       exists(select 1 from issue_comments m where m.issue_id = i.id and m.user_id = @userId and m.id > c.id), cu.full_name
                from issues i left join users cu on cu.id = i.created_by
                left join lateral (select c.id, c.at, u.full_name from issue_comments c left join users u on u.id = c.user_id
                                   where c.issue_id = i.id and c.user_id is distinct from @userId order by c.id desc limit 1) c on true
                where i.company_id = @companyId
                  and ((i.created_by = @userId and i.updated_at > now() - make_interval(days => {RecentDays}))
                       or (@admin and i.created_by is distinct from @userId and i.status in ('open', 'in_progress')
                           and (i.assigned_to = @userId or (i.assigned_to is null and i.status = 'open'))))
                order by i.updated_at desc limit {MaxRows}
                """, new { companyId, userId, admin });
            foreach (var r in rows)
            {
                if (!r.Mine)
                {
                    items.Add(new Item($"issue-{(r.Assigned ? "as" : "new")}:{r.Id}:{r.Cid}", "me", "warn", r.Assigned ? $"Góp ý #{r.Id} được giao cho bạn" : $"Góp ý #{r.Id} chưa giao người xử lý",
                        r.Title + (r.Creator is null ? "" : $" — {r.Creator}"), 1, r.At, "sys/issues"));
                    continue;
                }
                if (r.Cid is not null && !r.Answered)
                    items.Add(new Item($"issue-cm:{r.Cid}", "me", "info", $"Góp ý #{r.Id}: {r.By ?? "quản trị"} đã trả lời", r.Title, 1, r.CAt, "sys/issues"));
                // Quản trị tự đổi trạng thái phiếu của mình thì không cần báo.
                if (!admin && (r.Status is "in_progress" or "resolved"))
                    items.Add(new Item($"issue-st:{r.Id}:{r.Status}", "me", "info", $"Góp ý #{r.Id}: {IssueRules.Statuses[r.Status].ToLowerInvariant()}", r.Title, 1, r.At, "sys/issues"));
            }
        });

        await Try("crm", ctx.User.HasPerm(Perm.CrmView) && !ctx.DataScope().Restricted, async () =>
        {
            var a = await conn.QuerySingleAsync<(int Due, int Late)>("""
                select count(*)::int, (count(*) filter (where due_at < now()))::int from crm_activities
                where company_id = @companyId and user_id = @userId and not done and due_at < current_date + 1
                """, new { companyId, userId });
            if (a.Due > 0)
                items.Add(new Item("crm-act", "me", a.Late > 0 ? "high" : "warn", $"{a.Due} việc chăm sóc khách hàng của bạn đến hạn",
                    a.Late > 0 ? $"{a.Late} việc đã quá giờ hẹn." : "Hẹn trong hôm nay.", a.Due, null, "crm/activities"));
            var c = await conn.QuerySingleAsync<(int Open, int Late)>("""
                select count(*)::int, (count(*) filter (where resolve_due < now() or (first_responded_at is null and first_response_due < now())))::int from crm_cases
                where company_id = @companyId and owner_id = @userId and status in ('new', 'in_progress')
                """, new { companyId, userId });
            if (c.Open > 0)
                items.Add(new Item("crm-case", "me", c.Late > 0 ? "high" : "warn", $"{c.Open} phiếu yêu cầu / khiếu nại bạn phụ trách chưa xong",
                    c.Late > 0 ? $"{c.Late} phiếu quá hạn phản hồi hoặc xử lý." : null, c.Open, null, "crm/cases"));
        });

        // Cảnh báo vận hành đang mở (sao lưu, tác vụ nền, ổ đĩa…) — quản trị hệ thống.
        await Try("ops", admin, async () =>
        {
            var rows = await conn.QueryAsync<(string Key, string Level, string Title, string Message, DateTime At)>(
                $"select key, level, title, message, first_at from ops_alerts where resolved_at is null order by first_at desc limit {MaxRows}");
            items.AddRange(rows.Select(r => new Item($"ops:{new DateTimeOffset(r.At).ToUnixTimeSeconds()}:{r.Level}:{r.Key}", "me", r.Level == "crit" ? "high" : "warn",
                r.Title, r.Message, 1, r.At, "sys/ops")));
        });

        return items;
    }
}
