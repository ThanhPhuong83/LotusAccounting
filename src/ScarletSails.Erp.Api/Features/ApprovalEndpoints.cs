using System.Data;
using System.Globalization;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Bộ phê duyệt nhiều cấp dùng chung (101): quy trình duyệt theo loại chứng từ / đề nghị thu chi + ngưỡng số tiền, mỗi cấp là một người dùng
/// hoặc một vai trò; gửi duyệt → duyệt lần lượt từng cấp → xong. Chứng từ khớp quy trình không ghi sổ được khi chưa duyệt (trigger CSDL).
/// Đề nghị thu / chi khớp quy trình: trạng thái đề nghị đi theo lần duyệt (chờ duyệt → đã duyệt / từ chối).
/// Đơn đặt hàng / đơn mua / báo giá (106): chưa duyệt thì không lập hoá đơn từ đơn (trigger CSDL), báo giá chưa duyệt không lập đơn đặt hàng.
/// </summary>
public static class ApprovalEndpoints
{
    /// <param name="UserIds">Nhiều người duyệt cùng cấp (một trong các người duyệt là xong cấp) — dùng thay / cùng <paramref name="UserId"/>.</param>
    /// <param name="MaxAmount">Hạn mức của cấp (116): khoản ≤ hạn mức duyệt xong ở cấp này, không cần các cấp sau; null = không hạn mức.</param>
    public sealed record StepInput(string Name, int? UserId, int? RoleId, List<int>? UserIds = null, decimal? MaxAmount = null);
    /// <param name="AutoSubmit">Tự gửi duyệt khi lưu (116).</param>
    /// <param name="SkipSubmitter">Cấp mà người gửi là người duyệt tự qua (116).</param>
    /// <param name="AutoRecurring">Chứng từ lập từ chứng từ định kỳ đúng số tiền mẫu tự duyệt (116).</param>
    public sealed record RuleInput(int? Id, string Name, string DocKind, List<string> DocTypes, decimal MinAmount, bool IsActive, string? Note, List<StepInput> Steps,
        bool AutoPost = false, bool AutoSubmit = false, bool SkipSubmitter = false, bool AutoRecurring = false);
    public sealed record SubmitInput(long? VoucherId, int? CashRequestId, string? Note, int? OrderId = null, string? BudgetOverrideReason = null);
    public sealed record DecisionInput(string? Note);
    public sealed record BatchInput(List<long> Ids, bool Approve, string? Note);
    public sealed record DelegationInput(int? UserId, int DelegateId, DateTime FromDate, DateTime ToDate, string? Note);

    /// <summary>Kết quả một lần duyệt / từ chối: xong cả quy trình (Final) và chứng từ cần tự ghi sổ.</summary>
    internal sealed record Decision(bool Final, bool Approved, long? VoucherId, bool AutoPost, string? DocNo);

    internal sealed record Doc(string Kind, long Id, string Type, string No, decimal Amount, string Status);
    private sealed record Req(long Id, long? VoucherId, int? CashRequestId, string DocType, string? DocNo, decimal Amount, int Levels, int CurrentLevel,
        string Status, int? SubmittedBy, string RuleName, bool AutoPost = false, int? OrderId = null);

    /// <summary>Loại đơn hàng duyệt được: đơn đặt hàng, đơn mua hàng, báo giá, đề nghị mua hàng (142).</summary>
    private static readonly string[] OrderTypes = ["SO", "PO", "QT", "PR"];

    /// <summary>Cột của approval_requests trỏ tới đối tượng duyệt.</summary>
    private static string Col(string kind) => kind switch { "voucher" => "voucher_id", "order" => "order_id", _ => "cash_request_id" };
    private sealed record Step(int Level, string Name);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("").RequireAuthorization().CompanyScope();

        // ---------- Quy trình duyệt ----------
        g.MapGet("/approval-rules", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var rules = (await conn.QueryAsync("""
                select r.id, r.name, r.doc_kind, r.doc_types, r.min_amount, r.is_active, r.note, r.auto_post, r.auto_submit, r.skip_submitter, r.auto_recurring,
                       (select count(*) from approval_requests a where a.rule_id = r.id and a.status = 'pending')::int as pending
                from approval_rules r where r.company_id = @companyId order by r.doc_kind, r.min_amount, r.name
                """, new { companyId = ctx.CompanyId() })).ToList();
            var steps = (await conn.QueryAsync("""
                select s.rule_id, s.level, s.name, s.user_id, s.role_id, ro.name as role_name, s.max_amount,
                       case when s.user_id is not null then array[s.user_id] || s.user_ids else s.user_ids end as user_ids,
                       approval_approver_names(s.user_id, s.user_ids, s.role_id) as approver
                from approval_steps s join approval_rules r on r.id = s.rule_id
                left join roles ro on ro.id = s.role_id
                where r.company_id = @companyId order by s.rule_id, s.level
                """, new { companyId = ctx.CompanyId() })).ToList();
            return Results.Ok(rules.Select(r => new
            {
                r.id, r.name, r.doc_kind, r.doc_types, r.min_amount, r.is_active, r.note, r.auto_post, r.auto_submit, r.skip_submitter, r.auto_recurring, r.pending,
                steps = steps.Where(s => s.rule_id == r.id).Select(s => new { s.level, s.name, s.user_ids, s.role_id, s.role_name, s.approver, s.max_amount }),
            }));
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/approval-rules", async (HttpContext ctx, Db db, RuleInput i) =>
        {
            var companyId = ctx.CompanyId();
            var name = (i.Name ?? "").Trim();
            if (name.Length is 0 or > 150) throw new ErpException("Nhập tên quy trình (tối đa 150 ký tự).");
            if (i.DocKind is not ("voucher" or "cash_request" or "order")) throw new ErpException("Đối tượng duyệt không hợp lệ.");
            var types = (i.DocTypes ?? []).Select(t => t.Trim()).Where(t => t.Length > 0).Distinct().ToArray();
            if (types.Length == 0) throw new ErpException("Chọn ít nhất một loại chứng từ / đề nghị.");
            if (i.DocKind == "cash_request" && types.Any(t => t is not ("receipt" or "payment"))) throw new ErpException("Đề nghị chỉ có loại thu (receipt) / chi (payment).");
            if (i.DocKind == "voucher" && types.Any(t => !VoucherTypeOk(t))) throw new ErpException("Có loại chứng từ không hợp lệ.");
            if (i.DocKind == "order" && types.Any(t => !OrderTypes.Contains(t))) throw new ErpException("Đơn hàng chỉ có loại SO (đơn đặt hàng), PO (đơn mua), QT (báo giá), PR (đề nghị mua hàng).");
            if (i.MinAmount < 0 || decimal.Round(i.MinAmount, 0) != i.MinAmount) throw new ErpException("Số tiền từ phải ≥ 0, không có số lẻ.");
            var steps = i.Steps ?? [];
            if (steps.Count is 0 or > 9) throw new ErpException("Quy trình có từ 1 đến 9 cấp duyệt.");
            for (var k = 0; k < steps.Count; k++)
            {
                var s = steps[k];
                if (string.IsNullOrWhiteSpace(s.Name)) throw new ErpException($"Cấp {k + 1}: nhập tên cấp duyệt.");
                if (s.UserId is null && s.RoleId is null && (s.UserIds ?? []).Count == 0) throw new ErpException($"Cấp {k + 1}: chọn người duyệt hoặc vai trò.");
                if (StepUsers(s).Count > 20) throw new ErpException($"Cấp {k + 1}: tối đa 20 người duyệt.");
                if (s.MaxAmount is decimal mx)
                {
                    if (mx < 0 || decimal.Round(mx, 0) != mx) throw new ErpException($"Cấp {k + 1}: hạn mức phải ≥ 0, không có số lẻ.");
                    if (k == steps.Count - 1) throw new ErpException($"Cấp {k + 1}: cấp cuối không cần hạn mức (duyệt xong mọi khoản).");
                    if (steps.Take(k).Any(p => p.MaxAmount is decimal pm && pm >= mx))
                        throw new ErpException($"Cấp {k + 1}: hạn mức phải lớn hơn hạn mức các cấp trước.");
                }
            }
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var userIds = steps.SelectMany(StepUsers).Distinct().ToArray();
            if (userIds.Length > 0 && await conn.ExecuteScalarAsync<int>("""
                    select count(*) from users u where u.id = any(@userIds) and u.is_active
                      and (u.is_admin or exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @companyId))
                    """, new { userIds, companyId }, tx) != userIds.Length)
                throw new ErpException("Có người duyệt đã ngừng dùng hoặc không được vào đơn vị này.");
            var roleIds = steps.Select(s => s.RoleId).OfType<int>().Distinct().ToArray();
            if (roleIds.Length > 0 && await conn.ExecuteScalarAsync<int>("select count(*) from roles where id = any(@roleIds)", new { roleIds }, tx) != roleIds.Length)
                throw new ErpException("Có vai trò không tồn tại.");
            int id;
            var args = new { companyId, name, kind = i.DocKind, types, min = i.MinAmount, i.IsActive, note = Cut(i.Note, 1000), i.Id, AutoPost = i.AutoPost && i.DocKind == "voucher",
                AutoSubmit = i.AutoSubmit && i.DocKind is "voucher" or "cash_request", i.SkipSubmitter, AutoRecurring = i.AutoRecurring && i.DocKind == "voucher" };
            if (i.Id is int existing)
            {
                var n = await conn.ExecuteAsync("""
                    update approval_rules set name = @name, doc_kind = @kind, doc_types = @types, min_amount = @min, is_active = @IsActive, note = @note,
                        auto_post = @AutoPost, auto_submit = @AutoSubmit, skip_submitter = @SkipSubmitter, auto_recurring = @AutoRecurring
                    where id = @Id and company_id = @companyId
                    """, args, tx);
                if (n == 0) throw new ErpException("Không tìm thấy quy trình.", 404);
                await conn.ExecuteAsync("delete from approval_steps where rule_id = @existing", new { existing }, tx);
                id = existing;
            }
            else
                id = await conn.ExecuteScalarAsync<int>("""
                    insert into approval_rules(company_id, name, doc_kind, doc_types, min_amount, is_active, note, auto_post, auto_submit, skip_submitter, auto_recurring)
                    values (@companyId, @name, @kind, @types, @min, @IsActive, @note, @AutoPost, @AutoSubmit, @SkipSubmitter, @AutoRecurring) returning id
                    """, args, tx);
            for (var k = 0; k < steps.Count; k++)
            {
                // Một người: user_id (như trước); nhiều người: user_ids.
                var users = StepUsers(steps[k]);
                await conn.ExecuteAsync("""
                    insert into approval_steps(rule_id, level, name, user_id, role_id, user_ids, max_amount) values (@id, @level, @name, @one, @RoleId, @many, @MaxAmount)
                    """, new { id, level = k + 1, name = Cut(steps[k].Name, 100), one = users.Count == 1 ? users[0] : (int?)null, steps[k].RoleId,
                          many = users.Count > 1 ? users.ToArray() : [], steps[k].MaxAmount }, tx);
            }
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), i.Id is null ? "create" : "update", "approval_rules", id,
                $"{name}: {i.DocKind} {string.Join(",", types)} ≥ {i.MinAmount:0}, {steps.Count} cấp");
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.SysAdmin);

        g.MapDelete("/approval-rules/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("delete from approval_rules where id = @id and company_id = @companyId", new { id, companyId = ctx.CompanyId() });
            if (n == 0) throw new ErpException("Không tìm thấy quy trình.", 404);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "delete", "approval_rules", id);
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // ---------- Danh sách lần duyệt ----------
        // scope: mine = đang chờ chính tôi duyệt; sent = tôi gửi; all = tất cả.
        g.MapGet("/approvals", async (HttpContext ctx, Db db, string? scope, string? status) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync($"""
                select a.id, a.voucher_id, a.cash_request_id, a.order_id,
                       case when a.voucher_id is not null then 'voucher' when a.order_id is not null then 'order' else 'cash_request' end as doc_kind,
                       a.doc_type, a.doc_no, a.amount, a.rule_name, a.levels, a.current_level, a.status, a.submitted_at, a.decided_at, a.submit_note,
                       su.full_name as submitted_by_name,
                       coalesce(v.voucher_date, cr.request_date, o.order_date)::timestamp as doc_date,
                       coalesce(v.partner_name, p.name, op.name) as partner_name,
                       coalesce(v.description, cr.reason, o.description) as description,
                       coalesce(v.total_amount_vnd, cr.amount, round(o.total_amount * o.exchange_rate)) as current_amount,
                       v.status as voucher_status, coalesce(cr.status, o.status) as request_status,
                       s.name as step_name, approval_approver_names(s.user_id, s.user_ids, s.role_id) as approver, a.auto_post,
                       (a.status = 'pending' and a.submitted_by is distinct from @userId
                            and approval_actor_for(a.id, a.current_level, @userId, current_date) is not null) as can_act,
                       (select du.full_name from users du where a.status = 'pending' and du.id = nullif(approval_actor_for(a.id, a.current_level, @userId, current_date), 0)) as acting_for,
                       (select x.note from approval_actions x where x.request_id = a.id and x.action = 'reject' order by x.id desc limit 1) as reject_note,
                       -- Nhắc duyệt quá hạn (207): số giờ cấp hiện tại đã chờ; quá hạn theo ngưỡng đơn vị đặt (chỉ khi bật nhắc).
                       case when a.status = 'pending' then round((extract(epoch from now() - approval_level_since(a.id)) / 3600)::numeric, 1) end as waiting_hours,
                       (a.status = 'pending' and coalesce(rs.enabled, false) and now() - approval_level_since(a.id) >= make_interval(hours => rs.overdue_hours)) as overdue
                from approval_requests a
                join approval_request_steps s on s.request_id = a.id and s.level = a.current_level
                left join approval_reminder_settings rs on rs.company_id = a.company_id
                left join users su on su.id = a.submitted_by
                left join vouchers v on v.id = a.voucher_id
                left join cash_requests cr on cr.id = a.cash_request_id left join partners p on p.id = cr.partner_id
                left join orders o on o.id = a.order_id left join partners op on op.id = o.partner_id
                where a.company_id = @companyId
                  and (@status::text is null or a.status = @status)
                  {scope switch
                  {
                      "mine" => "and a.status = 'pending' and a.submitted_by is distinct from @userId and approval_actor_for(a.id, a.current_level, @userId, current_date) is not null",
                      "sent" => "and a.submitted_by = @userId",
                      _ => "",
                  }}
                  and (not @scoped or {ScopeSql})
                order by (a.status = 'pending') desc, a.submitted_at desc
                limit 2000
                """, new { companyId, userId, status = string.IsNullOrWhiteSpace(status) ? null : status, scoped = ctx.Scoped() });
            return Results.Ok(rows);
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        // Trạng thái duyệt của một chứng từ / đề nghị (thanh phê duyệt trên form).
        g.MapGet("/approvals/doc", async (HttpContext ctx, Db db, long? voucherId, int? cashRequestId, int? orderId) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            await using var conn = await db.OpenAsync();
            await DocScopeAsync(ctx, conn, null, voucherId, cashRequestId, orderId);
            var d = await LoadDocAsync(conn, null, companyId, voucherId, cashRequestId, orderId: orderId);
            var ruleId = await RuleForAsync(conn, null, companyId, d);
            var rule = ruleId is int rid ? await conn.QuerySingleAsync<(string Name, decimal Min, bool AutoPost)>(
                "select name as \"Name\", min_amount as \"Min\", auto_post as \"AutoPost\" from approval_rules where id = @rid", new { rid }) : default;
            var ruleSteps = ruleId is int rid2 ? (await conn.QueryAsync("""
                select s.level, s.name, approval_approver_names(s.user_id, s.user_ids, s.role_id) as approver from approval_steps s
                where s.rule_id = @rid2 order by s.level
                """, new { rid2 })).ToList() : [];
            var req = await LatestAsync(conn, null, d);
            object? request = null;
            var canAct = false;
            if (req is not null)
            {
                var steps = (await conn.QueryAsync("""
                    select s.level, s.name, approval_approver_names(s.user_id, s.user_ids, s.role_id) as approver,
                           (select json_build_object('action', x.action, 'by', xu.full_name, 'at', x.at, 'note', x.note, 'on_behalf_of', bu.full_name) from approval_actions x
                              left join users xu on xu.id = x.user_id left join users bu on bu.id = x.on_behalf_of
                              where x.request_id = s.request_id and x.level = s.level and x.action in ('approve', 'reject', 'auto') order by x.id desc limit 1)::text as decision
                    from approval_request_steps s
                    where s.request_id = @id order by s.level
                    """, new { req.Id })).ToList();
                var actions = await conn.QueryAsync("""
                    select x.action, x.level, x.note, x.at, u.full_name as by, bu.full_name as on_behalf_of from approval_actions x
                    left join users u on u.id = x.user_id left join users bu on bu.id = x.on_behalf_of
                    where x.request_id = @id order by x.id
                    """, new { req.Id });
                canAct = req.Status == "pending" && req.SubmittedBy != userId && await ActorAsync(conn, null, req.Id, req.CurrentLevel, userId) is not null;
                request = new
                {
                    id = req.Id, req.Status, rule_name = req.RuleName, req.Levels, current_level = req.CurrentLevel, amount = req.Amount,
                    submitted_by = req.SubmittedBy, steps, actions,
                };
            }
            var hasPending = req?.Status == "pending";
            var approvedOk = req is { Status: "approved" } && req.Amount >= d.Amount;
            return Results.Ok(new
            {
                doc = new { kind = d.Kind, id = d.Id, type = d.Type, no = d.No, amount = d.Amount, status = d.Status },
                rule = ruleId is null ? null : new { id = ruleId, name = rule.Name, min_amount = rule.Min, auto_post = rule.AutoPost, steps = ruleSteps },
                request,
                approved = approvedOk,
                can_submit = ruleId is not null && !hasPending && !approvedOk && SubmittableStatus(d) && ctx.User.HasPerm(Perm.VoucherEdit),
                can_act = canAct,
                can_recall = hasPending && (req!.SubmittedBy == userId || ctx.User.IsAdmin()),
            });
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        g.MapPost("/approvals/submit", async (HttpContext ctx, Db db, VoucherService vs, TradeService ts, ILoggerFactory logs, SubmitInput i) =>
        {
            var companyId = ctx.CompanyId();
            long reqId;
            (string Status, bool AutoPost, string DocNo) st;
            await using (var conn = await db.OpenAsync())
            {
                await using var tx = await conn.BeginTransactionAsync();
                await DocScopeAsync(ctx, conn, tx, i.VoucherId, i.CashRequestId, i.OrderId);
                if (i.VoucherId is long linked) await LinkedPosting.RefreshDraftAsync(conn, tx, companyId, ctx.UserId(), linked);
                var d = await LoadDocAsync(conn, tx, companyId, i.VoucherId, i.CashRequestId, forUpdate: true, orderId: i.OrderId);
                reqId = await SubmitAsync(conn, tx, companyId, ctx.UserId(), d, i.Note, BudgetOverride.Of(ctx, i.BudgetOverrideReason));
                st = await conn.QuerySingleAsync<(string, bool, string)>("select status, auto_post, doc_no from approval_requests where id = @reqId", new { reqId }, tx);
                await tx.CommitAsync();
            }
            if (st.Status != "approved")
            {
                await NotifyAsync(db, companyId, reqId, logs.CreateLogger("Approval"));
                return Results.Ok(new { id = reqId, approved = false, posted = false, post_error = (string?)null });
            }
            // Mọi cấp tự qua (người gửi là người duyệt, 116) → duyệt xong ngay; quy trình tự ghi sổ thì ghi sổ luôn.
            var (posted, err) = st.AutoPost && i.VoucherId is long vid
                ? await AutoPostAsync(db, vs, ts, logs, companyId, ctx.UserId(), ctx.User.HasPerm(Perm.CreditOverride), vid, st.DocNo) : (false, null);
            return Results.Ok(new { id = reqId, approved = true, posted, post_error = err });
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();

        g.MapPost("/approvals/{id:long}/approve", async (HttpContext ctx, Db db, VoucherService vs, TradeService ts, ILoggerFactory logs, long id, DecisionInput d)
            => Results.Ok(await Decide(ctx, db, vs, ts, logs, id, true, d.Note))).RequirePerm(Perm.VoucherView).ScopeAware();
        g.MapPost("/approvals/{id:long}/reject", async (HttpContext ctx, Db db, VoucherService vs, TradeService ts, ILoggerFactory logs, long id, DecisionInput d)
            => Results.Ok(await Decide(ctx, db, vs, ts, logs, id, false, d.Note))).RequirePerm(Perm.VoucherView).ScopeAware();

        // Duyệt / từ chối hàng loạt: từng lần duyệt một giao dịch — lỗi lần nào ghi lý do, lần khác vẫn làm tiếp.
        g.MapPost("/approvals/batch", async (HttpContext ctx, Db db, VoucherService vs, TradeService ts, ILoggerFactory logs, BatchInput i) =>
        {
            var ids = (i.Ids ?? []).Distinct().ToList();
            if (ids.Count is 0 or > 500) throw new ErpException("Chọn từ 1 đến 500 lần gửi duyệt.");
            if (!i.Approve && Cut(i.Note, 500) is null) throw new ErpException("Ghi lý do từ chối.");
            var results = new List<object>();
            foreach (var id in ids)
            {
                try
                {
                    var r = await Decide(ctx, db, vs, ts, logs, id, i.Approve, i.Note);
                    results.Add(new { id, ok = true, error = (string?)null, r.posted, r.post_error, r.final });
                }
                catch (ErpException e) { results.Add(new { id, ok = false, error = (string?)e.Message, posted = false, post_error = (string?)null, final = false }); }
            }
            return Results.Ok(results);
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        // ---------- Uỷ quyền duyệt khi vắng ----------
        g.MapGet("/approval-delegations", async (HttpContext ctx, Db db) =>
        {
            var userId = ctx.UserId();
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select d.id, d.user_id, u.full_name as user_name, d.delegate_id, g.full_name as delegate_name, d.from_date::timestamp as from_date,
                       d.to_date::timestamp as to_date, d.note, cu.full_name as created_by_name, d.created_at,
                       (current_date between d.from_date and d.to_date) as active, (d.to_date < current_date) as expired
                from approval_delegations d join users u on u.id = d.user_id join users g on g.id = d.delegate_id left join users cu on cu.id = d.created_by
                where d.company_id = @companyId and (@admin or d.user_id = @userId or d.delegate_id = @userId)
                order by d.to_date < current_date, d.from_date desc, d.id desc
                """, new { companyId = ctx.CompanyId(), userId, admin = ctx.User.HasPerm(Perm.SysAdmin) }));
        }).RequirePerm(Perm.VoucherView);

        // Người dùng vào được đơn vị (chọn người được uỷ quyền — không cần quyền quản trị như danh sách người dùng).
        g.MapGet("/approval-delegations/users", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select u.id, u.full_name, u.username from users u
                where u.is_active and (u.is_admin or exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @companyId))
                order by u.full_name
                """, new { companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/approval-delegations", async (HttpContext ctx, Db db, DelegationInput i) =>
        {
            var companyId = ctx.CompanyId();
            var me = ctx.UserId();
            var owner = i.UserId ?? me;
            if (owner != me && !ctx.User.HasPerm(Perm.SysAdmin)) throw new ErpException("Chỉ quản trị lập uỷ quyền thay cho người khác.", 403);
            if (owner == i.DelegateId) throw new ErpException("Không tự uỷ quyền cho chính mình.");
            if (i.ToDate.Date < i.FromDate.Date) throw new ErpException("Ngày kết thúc phải sau ngày bắt đầu.");
            if ((i.ToDate.Date - i.FromDate.Date).TotalDays > 366) throw new ErpException("Uỷ quyền tối đa một năm.");
            if (i.ToDate.Date < DateTime.Today) throw new ErpException("Khoảng uỷ quyền đã qua.");
            await using var conn = await db.OpenAsync();
            var ok = await conn.ExecuteScalarAsync<int>("""
                select count(*) from users u where u.id = any(@ids) and u.is_active
                  and (u.is_admin or exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @companyId))
                """, new { ids = new[] { owner, i.DelegateId }, companyId });
            if (ok != 2) throw new ErpException("Người uỷ quyền / người được uỷ quyền đã ngừng dùng hoặc không được vào đơn vị này.");
            if (await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from approval_delegations where company_id = @companyId and user_id = @owner and delegate_id = @DelegateId
                                  and from_date <= @to and to_date >= @from)
                    """, new { companyId, owner, i.DelegateId, from = i.FromDate.Date, to = i.ToDate.Date }))
                throw new ErpException("Đã có uỷ quyền cho người này trùng khoảng ngày.");
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into approval_delegations(company_id, user_id, delegate_id, from_date, to_date, note, created_by)
                values (@companyId, @owner, @DelegateId, @from, @to, @note, @me) returning id
                """, new { companyId, owner, i.DelegateId, from = i.FromDate.Date, to = i.ToDate.Date, note = Cut(i.Note, 500), me });
            await Audit.WriteAsync(conn, null, companyId, me, "create", "approval_delegation", id,
                $"{owner} → {i.DelegateId} {i.FromDate:dd'/'MM'/'yyyy}–{i.ToDate:dd'/'MM'/'yyyy}");
            return Results.Ok(new { id });
        }).RequirePerm(Perm.VoucherView);

        g.MapDelete("/approval-delegations/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var owner = await conn.ExecuteScalarAsync<int?>("select user_id from approval_delegations where id = @id and company_id = @companyId",
                new { id, companyId = ctx.CompanyId() }) ?? throw new ErpException("Không tìm thấy uỷ quyền.", 404);
            if (owner != ctx.UserId() && !ctx.User.HasPerm(Perm.SysAdmin)) throw new ErpException("Chỉ người uỷ quyền (hoặc quản trị) huỷ được.", 403);
            await conn.ExecuteAsync("delete from approval_delegations where id = @id", new { id });
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "delete", "approval_delegation", id);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/approvals/{id:long}/recall", async (HttpContext ctx, Db db, long id) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await RequestScopeAsync(ctx, conn, tx, id);
            await RecallAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), ctx.User.IsAdmin(), id);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit).ScopeAware();
    }

    private sealed record DecideResult(bool final, bool posted, string? post_error);

    /// <summary>Duyệt / từ chối rồi (duyệt xong cấp cuối + quy trình tự ghi sổ + chứng từ còn nháp) ghi sổ chứng từ — lỗi ghi sổ không huỷ lần duyệt.</summary>
    /// <summary>Phạm vi dữ liệu (164): lần gửi duyệt theo chứng từ / đề nghị / đơn hàng của nó (alias a = approval_requests).</summary>
    internal const string ScopeSql = """
        (case when a.voucher_id is not null then voucher_in_user_scope(a.voucher_id, @userId)
              when a.order_id is not null then order_in_user_scope(a.order_id, @userId)
              else cash_request_in_user_scope(a.cash_request_id, @userId) end)
        """;

    private static async Task DocScopeAsync(HttpContext ctx, IDbConnection conn, IDbTransaction? tx, long? voucherId, int? cashRequestId, int? orderId)
    {
        if (voucherId is long v) await DataScopeGuard.VoucherAsync(ctx, conn, v, tx);
        else if (cashRequestId is int c) await DataScopeGuard.CashRequestAsync(ctx, conn, c, tx);
        else if (orderId is int o) await DataScopeGuard.OrderAsync(ctx, conn, o, tx);
    }

    private static async Task RequestScopeAsync(HttpContext ctx, IDbConnection conn, IDbTransaction? tx, long requestId)
    {
        if (!ctx.Scoped()) return;
        if (!await conn.ExecuteScalarAsync<bool>($"select coalesce((select {ScopeSql} from approval_requests a where a.id = @id), false)",
                new { id = requestId, userId = ctx.UserId() }, tx))
            throw new ErpException(DataScopeRules.OutOfScope, 403);
    }

    private static async Task<DecideResult> Decide(HttpContext ctx, Db db, VoucherService vs, TradeService ts, ILoggerFactory logs, long id, bool approve, string? note)
    {
        var companyId = ctx.CompanyId();
        await using (var sc = await db.OpenAsync()) await RequestScopeAsync(ctx, sc, null, id);
        var userId = ctx.UserId();
        Decision r;
        await using (var conn = await db.OpenAsync())
        {
            await using var tx = await conn.BeginTransactionAsync();
            r = await DecideAsync(conn, tx, companyId, userId, id, approve, note);
            await tx.CommitAsync();
        }
        await NotifyAsync(db, companyId, id, logs.CreateLogger("Approval"));
        if (!(r.Final && r.Approved && r.AutoPost && r.VoucherId is long vid)) return new(r.Final, false, null);
        var (posted, err) = await AutoPostAsync(db, vs, ts, logs, companyId, userId, ctx.User.HasPerm(Perm.CreditOverride), vid, r.DocNo);
        return new(true, posted, err);
    }

    /// <summary>
    /// Ghi sổ chứng từ nháp vừa duyệt xong (quy trình tự ghi sổ). Lỗi ghi sổ không huỷ việc duyệt — trả lý do.
    /// Hoá đơn bán kiểm hạn mức nợ như ghi sổ tay (người dùng 15/12); không tự duyệt vượt — vượt hạn mức ở chế độ chặn thì để nháp,
    /// người có quyền mở chứng từ ghi sổ với "Duyệt vượt".
    /// </summary>
    private static async Task<(bool Posted, string? Error)> AutoPostAsync(Db db, VoucherService vs, TradeService ts, ILoggerFactory logs, int companyId, int userId,
        bool canOverrideCredit, long vid, string docNo)
    {
        string? type;
        await using (var conn = await db.OpenAsync())
            type = await conn.ExecuteScalarAsync<string?>("select voucher_type from vouchers where id = @vid and status = 'draft'", new { vid });
        if (type is null) return (false, null);
        try
        {
            if (TradeTypes.IsTrade(type))
                await ts.SetPostedAsync(companyId, userId, vid, true,
                    (c, t, id) => CreditEndpoints.EnforceInvoiceAsync(c, t, companyId, userId, canOverrideCredit, false, id));
            else await vs.SetPostedAsync(companyId, userId, vid, true);
            return (true, null);
        }
        catch (ErpException e)
        {
            logs.CreateLogger("Approval").LogWarning("Tự ghi sổ {No} sau khi duyệt lỗi: {Msg}", docNo, e.Message);
            return (false, $"Đã duyệt nhưng chưa ghi sổ được {docNo}: {e.Message}");
        }
        // Bộ phiếu của lệnh (lắp ráp, gia công, kiểm kê) ghi sổ cùng nhau: còn phiếu khác chưa duyệt thì chờ — duyệt xong phiếu cuối sẽ ghi sổ cả bộ.
        catch (PostgresException e) when (e.SqlState == "ER001")
        {
            return (false, $"Đã duyệt {docNo}, chưa ghi sổ: {e.MessageText}");
        }
    }

    // ------------------------------------------------------------------ nghiệp vụ (dùng chung với đề nghị thu / chi)

    private static bool VoucherTypeOk(string t) => t.Length is > 0 and <= 4 && t.All(char.IsAsciiLetterOrDigit);

    private static List<int> StepUsers(StepInput s) => (s.UserIds ?? []).Concat(s.UserId is int u ? [u] : []).Distinct().ToList();

    private static bool SubmittableStatus(Doc d) => d.Kind switch
    {
        "voucher" => d.Status == "draft",
        "order" => d.Status is "draft" or "open",
        _ => d.Status is "draft" or "rejected",
    };

    internal static async Task<Doc> LoadDocAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, long? voucherId, int? cashRequestId, bool forUpdate = false,
        int? orderId = null)
    {
        if (new object?[] { voucherId, cashRequestId, orderId }.Count(x => x is not null) != 1) throw new ErpException("Chọn một chứng từ, đề nghị hoặc đơn hàng.");
        var lockSql = forUpdate ? " for update" : "";
        if (orderId is int oid)
            return await conn.QuerySingleOrDefaultAsync<Doc>($"""
                select 'order' as "Kind", id::bigint as "Id", kind as "Type", order_no as "No", round(total_amount * exchange_rate) as "Amount", status as "Status"
                from orders where id = @oid and company_id = @companyId{lockSql}
                """, new { oid, companyId }, tx) ?? throw new ErpException("Không tìm thấy đơn hàng.", 404);
        var d = voucherId is long vid
            ? await conn.QuerySingleOrDefaultAsync<Doc>($"""
                select 'voucher' as "Kind", id as "Id", voucher_type as "Type", voucher_no as "No", total_amount_vnd as "Amount", status as "Status"
                from vouchers where id = @vid and company_id = @companyId{lockSql}
                """, new { vid, companyId }, tx)
            : await conn.QuerySingleOrDefaultAsync<Doc>($"""
                select 'cash_request' as "Kind", id::bigint as "Id", kind as "Type", request_no as "No", amount as "Amount", status as "Status"
                from cash_requests where id = @cashRequestId and company_id = @companyId{lockSql}
                """, new { cashRequestId, companyId }, tx);
        return d ?? throw new ErpException("Không tìm thấy chứng từ / đề nghị.", 404);
    }

    internal static Task<int?> RuleForAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, Doc d)
        => conn.ExecuteScalarAsync<int?>("select approval_rule_for(@companyId, @Kind, @Type, @Amount)", new { companyId, d.Kind, d.Type, d.Amount }, tx);

    /// <summary>
    /// Tên quy trình duyệt đang chặn chứng từ / đơn (thuộc quy trình mà chưa có lần duyệt đã duyệt đủ số tiền); null = không chặn.
    /// Máy cầm tay kho (307): đơn mua chưa duyệt không nhận hàng; hoá đơn mua cần duyệt thì để nháp.
    /// </summary>
    internal static async Task<string?> BlockingRuleAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, long? voucherId = null, int? orderId = null)
    {
        var d = await LoadDocAsync(conn, tx, companyId, voucherId, null, orderId: orderId);
        if (await RuleForAsync(conn, tx, companyId, d) is not int ruleId) return null;
        var req = await LatestAsync(conn, tx, d);
        if (req is { Status: "approved" } && req.Amount >= d.Amount) return null;
        return await conn.ExecuteScalarAsync<string>("select name from approval_rules where id = @ruleId", new { ruleId }, tx);
    }

    private static Task<Req?> LatestAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, Doc d, bool forUpdate = false)
        => conn.QuerySingleOrDefaultAsync<Req>($"""
            select id as "Id", voucher_id as "VoucherId", cash_request_id as "CashRequestId", doc_type as "DocType", doc_no as "DocNo", amount as "Amount",
                   levels as "Levels", current_level as "CurrentLevel", status as "Status", submitted_by as "SubmittedBy", rule_name as "RuleName",
                   auto_post as "AutoPost", order_id as "OrderId"
            from approval_requests where {Col(d.Kind)} = @Id
            order by id desc limit 1{(forUpdate ? " for update" : "")}
            """, new { d.Id }, tx);

    /// <summary>Lần duyệt đang chờ của đề nghị thu / chi (null = không có — đề nghị duyệt một cấp như cũ).</summary>
    internal static Task<long?> PendingForCashRequestAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int cashRequestId)
        => conn.ExecuteScalarAsync<long?>("select id from approval_requests where cash_request_id = @cashRequestId and status = 'pending'", new { cashRequestId }, tx);

    internal static async Task<long> SubmitAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, Doc d, string? note,
        BudgetOverride? budget = null)
    {
        // Kiểm soát ngân sách (165): gửi duyệt đề nghị chi làm phát sinh cam kết; đề nghị mua / đơn mua bị từ chối gửi lại thì cam kết quay lại.
        BudgetDocRef? budgetDoc = d.Kind == "cash_request" ? new("CR", (int)d.Id) : d.Kind == "order" && d.Type is "PR" or "PO" ? new(d.Type, (int)d.Id) : null;
        var gate = budgetDoc is null ? null : await BudgetControlService.BeginAsync(conn, tx, companyId);
        var ruleId = await RuleForAsync(conn, tx, companyId, d)
            ?? throw new ErpException(d.Kind switch
            {
                "voucher" => $"Chứng từ {d.No} không thuộc quy trình duyệt nào — ghi sổ trực tiếp.",
                "order" => $"Đơn {d.No} không thuộc quy trình duyệt nào.",
                _ => $"Đề nghị {d.No} không thuộc quy trình duyệt nhiều cấp nào.",
            });
        if (!SubmittableStatus(d))
            throw new ErpException(d.Kind switch
            {
                "voucher" => $"Chứng từ {d.No} đã ghi sổ — bỏ ghi sổ trước khi gửi duyệt.",
                "order" => $"Đơn {d.No} đã hoàn thành / huỷ, không gửi duyệt được.",
                _ => $"Đề nghị {d.No} không ở trạng thái gửi duyệt được.",
            });
        if (await conn.ExecuteScalarAsync<bool>($"""
                select exists(select 1 from approval_requests where {Col(d.Kind)} = @Id and status = 'pending')
                """, new { d.Id }, tx))
            throw new ErpException($"{d.No} đang chờ duyệt.");
        var ruleName = await conn.ExecuteScalarAsync<string>("select name from approval_rules where id = @ruleId", new { ruleId }, tx);
        // Hạn mức từng cấp (116): khoản ≤ hạn mức của một cấp thì duyệt xong ở cấp đó.
        var stepMax = (await conn.QueryAsync<(int Level, decimal? Max)>("select level, max_amount from approval_steps where rule_id = @ruleId order by level",
            new { ruleId }, tx)).ToList();
        var levels = ApprovalRules.LevelsNeeded(d.Amount, stepMax.Select(x => x.Max).ToList());
        var id = await conn.ExecuteScalarAsync<long>("""
            insert into approval_requests(company_id, voucher_id, cash_request_id, order_id, doc_type, doc_no, amount, rule_id, rule_name, levels, status, submitted_by,
                submit_note, auto_post)
            values (@companyId, @vid, @cid, @oid, @Type, @No, @Amount, @ruleId, @ruleName, @levels, 'pending', @userId, @note,
                (select auto_post from approval_rules where id = @ruleId) and @vid::bigint is not null) returning id
            """, new { companyId, vid = d.Kind == "voucher" ? d.Id : (long?)null, cid = d.Kind == "cash_request" ? (int?)d.Id : null,
                oid = d.Kind == "order" ? (int?)d.Id : null, d.Type, d.No, d.Amount, ruleId, ruleName, levels, userId, note = Cut(note, 500) }, tx);
        await conn.ExecuteAsync("""
            insert into approval_request_steps(request_id, level, name, user_id, role_id, user_ids, max_amount)
            select @id, level, name, user_id, role_id, user_ids, max_amount from approval_steps where rule_id = @ruleId
            """, new { id, ruleId }, tx);
        await conn.ExecuteAsync("insert into approval_actions(request_id, level, user_id, action, note) values (@id, null, @userId, 'submit', @note)",
            new { id, userId, note = Cut(note, 500) }, tx);
        if (d.Kind == "cash_request")
            await conn.ExecuteAsync("update cash_requests set status = 'submitted', decided_by = null, decided_at = null, decision_note = null, updated_at = now() where id = @Id",
                new { d.Id }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "submit", "approval", id, $"{d.No} {d.Amount:0} — {ruleName}");
        // Cấp mà người gửi là người duyệt (trực tiếp) tự qua (116).
        if (await conn.ExecuteScalarAsync<bool>("select skip_submitter from approval_rules where id = @ruleId", new { ruleId }, tx))
            await AutoPassSubmitterAsync(conn, tx, companyId, userId, id);
        if (gate is not null) await gate.EnforceAsync(conn, tx, companyId, userId, budgetDoc!, budget);
        return id;
    }

    /// <summary>Tự qua các cấp liên tiếp (từ cấp hiện tại) mà người gửi là người duyệt; qua hết thì lần duyệt xong (đề nghị thu / chi: đã duyệt).</summary>
    private static async Task AutoPassSubmitterAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, long requestId)
    {
        while (true)
        {
            var r = await conn.QuerySingleAsync<(int Level, int Levels, string Status, int? CashRequestId, string? DocNo)>(
                "select current_level, levels, status, cash_request_id, doc_no from approval_requests where id = @requestId", new { requestId }, tx);
            if (r.Status != "pending") return;
            var match = await conn.ExecuteScalarAsync<bool>("""
                select approval_step_matches(s, @userId) from approval_request_steps s where s.request_id = @requestId and s.level = @Level
                """, new { requestId, userId, r.Level }, tx);
            if (!match) return;
            await conn.ExecuteAsync("insert into approval_actions(request_id, level, user_id, action, note) values (@requestId, @Level, @userId, 'auto', @note)",
                new { requestId, r.Level, userId, note = "Tự duyệt: người lập là người duyệt cấp này" }, tx);
            if (r.Level >= r.Levels)
            {
                await conn.ExecuteAsync("update approval_requests set status = 'approved', decided_at = now() where id = @requestId", new { requestId }, tx);
                if (r.CashRequestId is int crid)
                    await conn.ExecuteAsync("""
                        update cash_requests set status = 'approved', decided_by = @userId, decided_at = now(), decision_note = 'Tự duyệt', updated_at = now()
                        where id = @crid and status = 'submitted'
                        """, new { crid, userId }, tx);
                await Audit.WriteAsync(conn, tx, companyId, userId, "auto-approve", "approval", requestId, $"{r.DocNo}: người lập là người duyệt");
                return;
            }
            await conn.ExecuteAsync("update approval_requests set current_level = current_level + 1 where id = @requestId", new { requestId }, tx);
        }
    }

    /// <summary>
    /// Chứng từ lập từ chứng từ định kỳ (116): quy trình bật tự duyệt khoản định kỳ → ghi lần duyệt đã duyệt (số tiền = số đã lập theo mẫu, mọi cấp tự qua).
    /// Gọi trong giao dịch lập chứng từ (trigger chặn ghi sổ kiểm lúc commit). Trả: null = không thuộc quy trình; "approved" = đã tự duyệt;
    /// "needs" = cần duyệt (quy trình không bật tự duyệt định kỳ) — người gọi lập nháp rồi gọi <see cref="SubmitRecurringAsync"/>.
    /// </summary>
    internal static async Task<string?> AutoApproveRecurringAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, long voucherId, string templateName)
    {
        var d = await LoadDocAsync(conn, tx, companyId, voucherId, null);
        if (await RuleForAsync(conn, tx, companyId, d) is not int ruleId) return null;
        var rule = await conn.QuerySingleAsync<(string Name, bool AutoRecurring)>("select name, auto_recurring from approval_rules where id = @ruleId", new { ruleId }, tx);
        if (!rule.AutoRecurring) return "needs";
        await AutoApproveAsync(conn, tx, companyId, userId, d, ruleId, rule.Name, $"chứng từ định kỳ \"{templateName}\"");
        return "approved";
    }

    /// <summary>
    /// Phiếu phần mềm lập khi tính giá thành (số lượng theo lần báo hoàn thành, giá do phần mềm tính): kết chuyển và nhập kho phải ghi sổ cùng lúc nên không chờ duyệt được —
    /// có quy trình áp cho loại phiếu này thì ghi một lần duyệt "tự duyệt" để còn dấu vết.
    /// </summary>
    internal static async Task AutoApproveSystemAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, long voucherId, string reason)
    {
        var d = await LoadDocAsync(conn, tx, companyId, voucherId, null);
        if (await RuleForAsync(conn, tx, companyId, d) is not int ruleId) return;
        await AutoApproveAsync(conn, tx, companyId, userId, d, ruleId, await conn.ExecuteScalarAsync<string>("select name from approval_rules where id = @ruleId", new { ruleId }, tx) ?? "", reason);
    }

    private static async Task AutoApproveAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, Doc d, int ruleId, string ruleName, string reason)
    {
        var levels = await conn.ExecuteScalarAsync<int>("select count(*) from approval_steps where rule_id = @ruleId", new { ruleId }, tx);
        var id = await conn.ExecuteScalarAsync<long>("""
            insert into approval_requests(company_id, voucher_id, doc_type, doc_no, amount, rule_id, rule_name, levels, current_level, status, submitted_by, submit_note,
                decided_at)
            values (@companyId, @Id, @Type, @No, @Amount, @ruleId, @ruleName, @levels, @levels, 'approved', @userId, @note, now()) returning id
            """, new { companyId, d.Id, d.Type, d.No, d.Amount, ruleId, ruleName, levels, userId, note = char.ToUpper(reason[0]) + reason[1..] }, tx);
        await conn.ExecuteAsync("""
            insert into approval_request_steps(request_id, level, name, user_id, role_id, user_ids, max_amount)
            select @id, level, name, user_id, role_id, user_ids, max_amount from approval_steps where rule_id = @ruleId
            """, new { id, ruleId }, tx);
        await conn.ExecuteAsync("""
            insert into approval_actions(request_id, level, user_id, action, note)
            select @id, s.level, @userId, 'auto', @note from approval_request_steps s where s.request_id = @id order by s.level
            """, new { id, userId, note = $"Tự duyệt: {reason}" }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "auto-approve", "approval", id, $"{d.No} {d.Amount:0}: {reason}");
    }

    /// <summary>Chứng từ định kỳ cần duyệt, đã lập nháp: quy trình bật tự gửi duyệt → gửi duyệt (trả lần gửi), không thì null.</summary>
    internal static async Task<long?> SubmitRecurringAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, long voucherId, string templateName)
    {
        var d = await LoadDocAsync(conn, tx, companyId, voucherId, null, forUpdate: true);
        if (await RuleForAsync(conn, tx, companyId, d) is not int ruleId) return null;
        if (!await conn.ExecuteScalarAsync<bool>("select auto_submit from approval_rules where id = @ruleId", new { ruleId }, tx)) return null;
        return await SubmitAsync(conn, tx, companyId, userId, d, $"Chứng từ định kỳ: {templateName}");
    }

    /// <summary>Kết quả lưu chứng từ có tự gửi duyệt: chứng từ, lần gửi duyệt (null = ghi sổ bình thường), trạng thái lần duyệt, đã ghi sổ chưa.</summary>
    internal sealed record AutoSubmitResult(long Id, long? RequestId, string? Status, bool Posted, string? Message);

    /// <summary>
    /// Lưu chứng từ có ghi sổ (116): bị chặn vì cần duyệt (ER001) mà quy trình bật tự gửi duyệt → lưu nháp, gửi duyệt (kèm tự qua cấp của người lập);
    /// duyệt xong ngay thì ghi sổ luôn. Quy trình không bật tự gửi duyệt → lỗi như cũ.
    /// </summary>
    internal static async Task<AutoSubmitResult> SaveWithAutoSubmitAsync(Db db, int companyId, int userId, bool post, Func<bool, Task<long>> save,
        Func<long, Task> postSaved, ILogger log)
    {
        try { return new(await save(post), null, null, post, null); }
        catch (PostgresException e) when (e.SqlState == "ER001" && post && RuleOfHint(e.Hint) is int ruleId)
        {
            await using (var c0 = await db.OpenAsync())
                if (!await c0.ExecuteScalarAsync<bool>("select auto_submit from approval_rules where id = @ruleId and company_id = @companyId", new { ruleId, companyId }))
                    throw;
            var id = await save(false);
            long reqId;
            string status;
            await using (var conn = await db.OpenAsync())
            {
                await using var tx = await conn.BeginTransactionAsync();
                var d = await LoadDocAsync(conn, tx, companyId, id, null, forUpdate: true);
                var pending = await conn.ExecuteScalarAsync<long?>("select id from approval_requests where voucher_id = @id and status = 'pending'", new { id }, tx);
                reqId = pending ?? await SubmitAsync(conn, tx, companyId, userId, d, "Tự gửi duyệt khi lưu");
                status = await conn.ExecuteScalarAsync<string>("select status from approval_requests where id = @reqId", new { reqId }, tx);
                await tx.CommitAsync();
            }
            if (status != "approved") await NotifyAsync(db, companyId, reqId, log);
            if (status == "approved")
            {
                await postSaved(id);
                return new(id, reqId, status, true, "Đã duyệt tự động (người lập là người duyệt) và ghi sổ.");
            }
            await using var c1 = await db.OpenAsync();
            var step = await c1.QuerySingleOrDefaultAsync<(int Level, int Levels, string Name, string? Approver)>("""
                select a.current_level, a.levels, s.name, approval_approver_names(s.user_id, s.user_ids, s.role_id)
                from approval_requests a join approval_request_steps s on s.request_id = a.id and s.level = a.current_level where a.id = @reqId
                """, new { reqId });
            return new(id, reqId, status, false,
                $"Chứng từ cần duyệt — đã lưu nháp và gửi duyệt (cấp {step.Level}/{step.Levels}: {step.Name}{(step.Approver is null ? "" : " — " + step.Approver)}).");
        }
    }

    /// <summary>Kết quả xét duyệt một chứng từ khi nhập hàng loạt: chứng từ (đổi id nếu lưu lại thành nháp), lần gửi đang chờ duyệt, ghi chú hiện ở dòng.</summary>
    internal sealed record ImportGate(long Id, long? PendingRequestId, string? Note);

    /// <summary>
    /// Nhập hàng loạt từ Excel: xét quy trình duyệt của chứng từ vừa lưu trong giao dịch — CSDL chỉ chặn lúc commit nên bước Kiểm tra phải xét ở đây.
    /// Không ghi sổ → chỉ lưu ý. Ghi sổ: quy trình không tự gửi duyệt → lỗi; tự gửi → người nhập là người duyệt mọi cấp thì duyệt xong, giữ chứng từ đã ghi sổ;
    /// chưa xong thì <paramref name="resaveDraft"/> (bỏ bản đã ghi sổ, lưu lại thành nháp, trả id mới) rồi gửi duyệt. Gọi khi savepoint của chứng từ còn mở,
    /// sau khi đã kiểm đủ như ghi sổ; xong lượt nhập thì gọi <see cref="NotifyBatchAsync"/>.
    /// </summary>
    internal static async Task<ImportGate> ImportGateAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, long voucherId, bool post, bool apply,
        Func<Task<long>> resaveDraft)
    {
        var doc = await LoadDocAsync(conn, tx, companyId, voucherId, null);
        if (await RuleForAsync(conn, tx, companyId, doc) is not int ruleId) return new(voucherId, null, null);
        var rule = await conn.QuerySingleAsync<(string Name, bool AutoSubmit)>("select name, auto_submit from approval_rules where id = @ruleId", new { ruleId }, tx);
        if (!post) return new(voucherId, null, $"Cần duyệt theo quy trình \"{rule.Name}\" trước khi ghi sổ — nhập xong mở chứng từ bấm Gửi duyệt.");
        if (!rule.AutoSubmit)
            throw new ErpException($"Cần duyệt theo quy trình \"{rule.Name}\" trước khi ghi sổ (quy trình không bật tự gửi duyệt) — bỏ chọn Ghi sổ luôn để nhập nháp "
                                   + "rồi gửi duyệt, hoặc tách các chứng từ này sang tệp khác.");
        const string note = "Tự gửi duyệt khi nhập từ Excel";
        var id = await SubmitAsync(conn, tx, companyId, userId, doc with { Status = "draft" }, note);
        if (await conn.ExecuteScalarAsync<string>("select status from approval_requests where id = @id", new { id }, tx) == "approved")
            return new(voucherId, null, "Duyệt tự động (người nhập là người duyệt) và ghi sổ.");
        var draft = await resaveDraft();
        id = await SubmitAsync(conn, tx, companyId, userId, await LoadDocAsync(conn, tx, companyId, draft, null), note);
        return new(draft, id, $"Cần duyệt theo quy trình \"{rule.Name}\" — {(apply ? "đã lưu nháp và gửi duyệt" : "khi nhập sẽ lưu nháp và gửi duyệt")}, chưa ghi sổ.");
    }

    private static int? RuleOfHint(string? hint)
        => hint is not null && hint.StartsWith("approval_rule:", StringComparison.Ordinal) && int.TryParse(hint.Split(':')[1], out var r) ? r : null;

    /// <summary>null = không được duyệt cấp này; 0 = duyệt trực tiếp; &gt; 0 = duyệt thay (uỷ quyền) cho người dùng id đó.</summary>
    private static Task<int?> ActorAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, long requestId, int level, int userId)
        => conn.ExecuteScalarAsync<int?>("select approval_actor_for(@requestId, @level, @userId, current_date)", new { requestId, level, userId }, tx);

    internal static async Task<Decision> DecideAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, long requestId, bool approve, string? note)
    {
        var r = await conn.QuerySingleOrDefaultAsync<Req>("""
            select id as "Id", voucher_id as "VoucherId", cash_request_id as "CashRequestId", doc_type as "DocType", doc_no as "DocNo", amount as "Amount",
                   levels as "Levels", current_level as "CurrentLevel", status as "Status", submitted_by as "SubmittedBy", rule_name as "RuleName",
                   auto_post as "AutoPost", order_id as "OrderId"
            from approval_requests where id = @requestId and company_id = @companyId for update
            """, new { requestId, companyId }, tx) ?? throw new ErpException("Không tìm thấy lần gửi duyệt.", 404);
        if (r.Status != "pending") throw new ErpException($"{r.DocNo} không còn chờ duyệt.");
        if (r.SubmittedBy == userId) throw new ErpException("Người gửi duyệt không tự duyệt / từ chối chứng từ của mình.", 403);
        var step = await conn.QuerySingleAsync<Step>("""
            select level as "Level", name as "Name" from approval_request_steps where request_id = @requestId and level = @CurrentLevel
            """, new { requestId, r.CurrentLevel }, tx);
        var actor = await ActorAsync(conn, tx, requestId, r.CurrentLevel, userId)
            ?? throw new ErpException($"Bạn không phải người duyệt cấp {r.CurrentLevel} ({step.Name}) của {r.DocNo}.", 403);
        int? onBehalf = actor > 0 ? actor : null;
        var cleanNote = Cut(note, 500);
        if (!approve && cleanNote is null) throw new ErpException("Ghi lý do từ chối.");
        if (approve)
        {
            // Chứng từ sửa tăng tiền sau khi gửi → phải gửi lại (người duyệt chỉ duyệt đúng số đã gửi).
            var now = r.VoucherId is long vid
                ? await conn.ExecuteScalarAsync<decimal?>("select total_amount_vnd from vouchers where id = @vid", new { vid }, tx)
                : r.OrderId is int oid
                    ? await conn.ExecuteScalarAsync<decimal?>("select round(total_amount * exchange_rate) from orders where id = @oid", new { oid }, tx)
                    : await conn.ExecuteScalarAsync<decimal?>("select amount from cash_requests where id = @cid", new { cid = r.CashRequestId }, tx);
            if (now is decimal cur && cur > r.Amount)
                throw new ErpException($"{r.DocNo} đã sửa tăng số tiền sau khi gửi duyệt ({cur.ToString("N0", Vi)} > {r.Amount.ToString("N0", Vi)}) — người lập thu hồi rồi gửi duyệt lại.");
        }
        await conn.ExecuteAsync("""
            insert into approval_actions(request_id, level, user_id, action, note, on_behalf_of) values (@requestId, @CurrentLevel, @userId, @action, @cleanNote, @onBehalf)
            """, new { requestId, r.CurrentLevel, userId, action = approve ? "approve" : "reject", cleanNote, onBehalf }, tx);
        var final = !approve || r.CurrentLevel >= r.Levels;
        if (final)
            await conn.ExecuteAsync("update approval_requests set status = @st, decided_at = now() where id = @requestId",
                new { requestId, st = approve ? "approved" : "rejected" }, tx);
        else
            await conn.ExecuteAsync("update approval_requests set current_level = current_level + 1 where id = @requestId", new { requestId }, tx);
        if (final && r.CashRequestId is int crid)
            await conn.ExecuteAsync("""
                update cash_requests set status = @st, decided_by = @userId, decided_at = now(), decision_note = @cleanNote, updated_at = now()
                where id = @crid and status = 'submitted'
                """, new { crid, st = approve ? "approved" : "rejected", userId, cleanNote }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, approve ? "approve" : "reject", "approval", requestId,
            $"{r.DocNo} cấp {r.CurrentLevel}/{r.Levels}{(onBehalf is null ? "" : $" (thay cho người dùng {onBehalf})")}{(cleanNote is null ? "" : ": " + cleanNote)}");
        return new Decision(final, approve, r.VoucherId, r.AutoPost, r.DocNo);
    }

    internal static async Task RecallAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, bool isAdmin, long requestId, string cashStatus = "draft")
    {
        var r = await conn.QuerySingleOrDefaultAsync<(string Status, int? SubmittedBy, int? CashRequestId, string? DocNo)?>("""
            select status, submitted_by, cash_request_id, doc_no from approval_requests where id = @requestId and company_id = @companyId for update
            """, new { requestId, companyId }, tx) ?? throw new ErpException("Không tìm thấy lần gửi duyệt.", 404);
        if (r.Status != "pending") throw new ErpException($"{r.DocNo} không còn chờ duyệt.");
        if (r.SubmittedBy != userId && !isAdmin) throw new ErpException("Chỉ người gửi duyệt (hoặc quản trị) thu hồi được.", 403);
        await conn.ExecuteAsync("update approval_requests set status = 'recalled', decided_at = now() where id = @requestId", new { requestId }, tx);
        await conn.ExecuteAsync("insert into approval_actions(request_id, user_id, action) values (@requestId, @userId, 'recall')", new { requestId, userId }, tx);
        if (r.CashRequestId is int crid)
            await conn.ExecuteAsync("update cash_requests set status = @cashStatus, updated_at = now() where id = @crid and status = 'submitted'", new { crid, cashStatus }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "recall", "approval", requestId, r.DocNo);
    }

    /// <summary>
    /// Thư báo (không chặn thao tác nếu chưa cấu hình / gửi lỗi): đang chờ → người duyệt cấp hiện tại; xong / từ chối → người gửi.
    /// Thông báo đẩy tới app điện thoại (320) gửi cùng người nhận, không phụ thuộc đơn vị có bật gửi thư hay không.
    /// </summary>
    internal static async Task NotifyAsync(Db db, int companyId, long requestId, ILogger log)
    {
        try
        {
            await using var conn = await db.OpenAsync();
            var r = await conn.QuerySingleOrDefaultAsync<(string Status, string? DocNo, decimal Amount, string RuleName, int Level, int Levels, int? SubmittedBy, string? Submitter)?>("""
                select a.status, a.doc_no, a.amount, a.rule_name, a.current_level, a.levels, a.submitted_by, u.full_name
                from approval_requests a left join users u on u.id = a.submitted_by where a.id = @requestId
                """, new { requestId });
            if (r is null) return;
            var x = r.Value;
            if (Push.Enabled)
            {
                try { await PushAsync(conn, companyId, requestId, x.Status, x.DocNo, x.Amount, x.Level, x.Levels, x.SubmittedBy, x.Submitter); }
                catch (Exception e) { log.LogWarning("Thông báo đẩy phê duyệt {Req} lỗi: {Msg}", requestId, e.Message); }
            }
            var s = await Mailer.LoadAsync(conn, companyId);
            if (s is null || !s.Enabled) return;
            List<string> to;
            string subject, body;
            var money = x.Amount.ToString("N0", Vi);
            if (x.Status == "pending")
            {
                to = (await conn.QueryAsync<string>("""
                    select distinct u.email from users u
                    where u.is_active and coalesce(u.email, '') <> '' and u.id is distinct from @SubmittedBy
                      and approval_actor_for(@requestId, @Level, u.id, current_date) is not null
                      and (u.is_admin or exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @companyId))
                    """, new { requestId, x.Level, x.SubmittedBy, companyId })).ToList();
                subject = $"[ERP] {x.DocNo} chờ bạn duyệt (cấp {x.Level}/{x.Levels})";
                body = $"<p>{Mailer.Esc(x.Submitter)} gửi duyệt <b>{Mailer.Esc(x.DocNo)}</b> — {money} đ, quy trình \"{Mailer.Esc(x.RuleName)}\".</p>" +
                       "<p>Mở ERP › Tổng quan › Phê duyệt chứng từ để duyệt hoặc từ chối.</p>";
            }
            else if (x.Status is "approved" or "rejected")
            {
                to = (await conn.QueryAsync<string>("select email from users where id = @SubmittedBy and coalesce(email, '') <> ''", new { x.SubmittedBy })).ToList();
                var note = await conn.ExecuteScalarAsync<string?>("select note from approval_actions where request_id = @requestId order by id desc limit 1", new { requestId });
                subject = $"[ERP] {x.DocNo} {(x.Status == "approved" ? "đã được duyệt" : "bị từ chối")}";
                body = $"<p><b>{Mailer.Esc(x.DocNo)}</b> — {money} đ {(x.Status == "approved" ? "đã duyệt đủ các cấp, có thể ghi sổ / lập phiếu / lập hoá đơn." : "bị từ chối.")}</p>" +
                       (string.IsNullOrWhiteSpace(note) ? "" : $"<p>Ghi chú: {Mailer.Esc(note)}</p>");
            }
            else return;
            foreach (var addr in to)
            {
                try { await Mailer.SendAsync(conn, companyId, s, "approval", addr, subject, body); }
                catch (ErpException e) { log.LogWarning("Thư phê duyệt {Req} tới {To} lỗi: {Msg}", requestId, addr, e.Message); }
            }
        }
        catch (Exception e)
        {
            log.LogWarning(e, "Thư phê duyệt {Req} lỗi", requestId);
        }
    }

    /// <summary>
    /// Nhập hàng loạt gửi duyệt nhiều chứng từ: mỗi người duyệt nhận một thư liệt kê (không gửi từng chứng từ một thư). Một chứng từ thì như <see cref="NotifyAsync"/>.
    /// </summary>
    internal static async Task NotifyBatchAsync(Db db, int companyId, IReadOnlyList<long> requestIds, ILogger log)
    {
        if (requestIds.Count == 0) return;
        if (requestIds.Count == 1) { await NotifyAsync(db, companyId, requestIds[0], log); return; }
        try
        {
            await using var conn = await db.OpenAsync();
            if (Push.Enabled)
            {
                try { await PushBatchAsync(conn, companyId, requestIds); }
                catch (Exception e) { log.LogWarning("Thông báo đẩy phê duyệt hàng loạt lỗi: {Msg}", e.Message); }
            }
            var s = await Mailer.LoadAsync(conn, companyId);
            if (s is null || !s.Enabled) return;
            var rows = (await conn.QueryAsync<(string Email, string? DocNo, decimal Amount, string? Submitter)>("""
                select distinct u.email, a.doc_no, a.amount, su.full_name
                from approval_requests a left join users su on su.id = a.submitted_by
                join users u on u.is_active and coalesce(u.email, '') <> '' and u.id is distinct from a.submitted_by
                     and (u.is_admin or exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = a.company_id))
                where a.id = any(@ids) and a.status = 'pending' and approval_actor_for(a.id, a.current_level, u.id, current_date) is not null
                order by 1, 2
                """, new { ids = requestIds.ToArray() })).ToList();
            const int show = 50;
            foreach (var g in rows.GroupBy(x => x.Email, StringComparer.OrdinalIgnoreCase))
            {
                var docs = g.ToList();
                var body = $"<p>{Mailer.Esc(docs[0].Submitter)} nhập từ Excel và gửi duyệt {docs.Count} chứng từ, tổng {docs.Sum(x => x.Amount).ToString("N0", Vi)} đ:</p><ul>"
                           + string.Concat(docs.Take(show).Select(x => $"<li><b>{Mailer.Esc(x.DocNo)}</b> — {x.Amount.ToString("N0", Vi)} đ</li>"))
                           + (docs.Count > show ? $"<li>… và {docs.Count - show} chứng từ khác</li>" : "")
                           + "</ul><p>Mở ERP › Tổng quan › Phê duyệt chứng từ để duyệt hoặc từ chối.</p>";
                try { await Mailer.SendAsync(conn, companyId, s, "approval", g.Key, $"[ERP] {docs.Count} chứng từ chờ bạn duyệt", body); }
                catch (ErpException e) { log.LogWarning("Thư phê duyệt hàng loạt tới {To} lỗi: {Msg}", g.Key, e.Message); }
            }
        }
        catch (Exception e)
        {
            log.LogWarning(e, "Thư phê duyệt hàng loạt ({Count} chứng từ) lỗi", requestIds.Count);
        }
    }

    /// <summary>Thông báo đẩy một lần duyệt: đang chờ → người duyệt cấp hiện tại (kể cả người được uỷ quyền); xong / từ chối → người gửi.</summary>
    private static async Task PushAsync(NpgsqlConnection conn, int companyId, long requestId, string status, string? docNo, decimal amount,
        int level, int levels, int? submittedBy, string? submitter)
    {
        List<int> to;
        string title, body;
        var money = amount.ToString("N0", Vi);
        if (status == "pending")
        {
            to = (await conn.QueryAsync<int>("""
                select u.id from users u
                where u.is_active and u.id is distinct from @submittedBy and approval_actor_for(@requestId, @level, u.id, current_date) is not null
                """, new { requestId, level, submittedBy })).ToList();
            title = $"{docNo} chờ bạn duyệt" + (levels > 1 ? $" (cấp {level}/{levels})" : "");
            body = $"{submitter} gửi duyệt — {money} đ";
        }
        else if (status is "approved" or "rejected" && submittedBy is int sb)
        {
            to = [sb];
            var note = await conn.ExecuteScalarAsync<string?>("select note from approval_actions where request_id = @requestId order by id desc limit 1", new { requestId });
            title = $"{docNo} {(status == "approved" ? "đã được duyệt" : "bị từ chối")}";
            body = $"{money} đ" + (string.IsNullOrWhiteSpace(note) ? "" : $" — {note}");
        }
        else return;
        // Kèm mã chứng từ / đề nghị / đơn hàng để app mở thẳng màn chi tiết khi bấm thông báo.
        var doc = await conn.QuerySingleAsync<(long? VoucherId, int? CashRequestId, int? OrderId)>(
            "select voucher_id, cash_request_id, order_id from approval_requests where id = @requestId", new { requestId });
        var data = new Dictionary<string, string>
        {
            ["type"] = "approval", ["request_id"] = requestId.ToString(CultureInfo.InvariantCulture), ["status"] = status,
        };
        if (doc.VoucherId is long v) (data["doc_kind"], data["doc_id"]) = ("voucher", v.ToString(CultureInfo.InvariantCulture));
        else if (doc.CashRequestId is int c) (data["doc_kind"], data["doc_id"]) = ("cash_request", c.ToString(CultureInfo.InvariantCulture));
        else if (doc.OrderId is int o) (data["doc_kind"], data["doc_id"]) = ("order", o.ToString(CultureInfo.InvariantCulture));
        Push.Enqueue(new PushMessage(companyId, to, title, body, data));
    }

    /// <summary>Nhiều chứng từ cùng gửi duyệt: mỗi người duyệt một thông báo gộp.</summary>
    private static async Task PushBatchAsync(NpgsqlConnection conn, int companyId, IReadOnlyList<long> requestIds)
    {
        var rows = (await conn.QueryAsync<(int UserId, long RequestId, decimal Amount, string? Submitter)>("""
            select distinct u.id, a.id, a.amount, su.full_name
            from approval_requests a left join users su on su.id = a.submitted_by
            join users u on u.is_active and u.id is distinct from a.submitted_by
            where a.id = any(@ids) and a.status = 'pending' and approval_actor_for(a.id, a.current_level, u.id, current_date) is not null
            """, new { ids = requestIds.ToArray() })).ToList();
        foreach (var g in rows.GroupBy(x => x.UserId))
        {
            var list = g.ToList();
            Push.Enqueue(new PushMessage(companyId, [g.Key], $"{list.Count} chứng từ chờ bạn duyệt",
                $"{list[0].Submitter} gửi duyệt, tổng {list.Sum(x => x.Amount).ToString("N0", Vi)} đ", new Dictionary<string, string> { ["type"] = "approvals" }));
        }
    }

    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    private static string? Cut(string? s, int n) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length <= n ? s.Trim() : s.Trim()[..n];
}
