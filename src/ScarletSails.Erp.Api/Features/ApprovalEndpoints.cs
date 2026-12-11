using System.Data;
using System.Globalization;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Bộ phê duyệt nhiều cấp dùng chung (101): quy trình duyệt theo loại chứng từ / đề nghị thu chi + ngưỡng số tiền, mỗi cấp là một người dùng
/// hoặc một vai trò; gửi duyệt → duyệt lần lượt từng cấp → xong. Chứng từ khớp quy trình không ghi sổ được khi chưa duyệt (trigger CSDL).
/// Đề nghị thu / chi khớp quy trình: trạng thái đề nghị đi theo lần duyệt (chờ duyệt → đã duyệt / từ chối).
/// </summary>
public static class ApprovalEndpoints
{
    public sealed record StepInput(string Name, int? UserId, int? RoleId);
    public sealed record RuleInput(int? Id, string Name, string DocKind, List<string> DocTypes, decimal MinAmount, bool IsActive, string? Note, List<StepInput> Steps);
    public sealed record SubmitInput(long? VoucherId, int? CashRequestId, string? Note);
    public sealed record DecisionInput(string? Note);

    internal sealed record Doc(string Kind, long Id, string Type, string No, decimal Amount, string Status);
    private sealed record Req(long Id, long? VoucherId, int? CashRequestId, string DocType, string? DocNo, decimal Amount, int Levels, int CurrentLevel,
        string Status, int? SubmittedBy, string RuleName);
    private sealed record Step(int Level, string Name, int? UserId, int? RoleId);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("").RequireAuthorization().CompanyScope();

        // ---------- Quy trình duyệt ----------
        g.MapGet("/approval-rules", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var rules = (await conn.QueryAsync("""
                select r.id, r.name, r.doc_kind, r.doc_types, r.min_amount, r.is_active, r.note,
                       (select count(*) from approval_requests a where a.rule_id = r.id and a.status = 'pending')::int as pending
                from approval_rules r where r.company_id = @companyId order by r.doc_kind, r.min_amount, r.name
                """, new { companyId = ctx.CompanyId() })).ToList();
            var steps = (await conn.QueryAsync("""
                select s.rule_id, s.level, s.name, s.user_id, u.full_name as user_name, s.role_id, ro.name as role_name
                from approval_steps s join approval_rules r on r.id = s.rule_id
                left join users u on u.id = s.user_id left join roles ro on ro.id = s.role_id
                where r.company_id = @companyId order by s.rule_id, s.level
                """, new { companyId = ctx.CompanyId() })).ToList();
            return Results.Ok(rules.Select(r => new
            {
                r.id, r.name, r.doc_kind, r.doc_types, r.min_amount, r.is_active, r.note, r.pending,
                steps = steps.Where(s => s.rule_id == r.id).Select(s => new { s.level, s.name, s.user_id, s.user_name, s.role_id, s.role_name }),
            }));
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/approval-rules", async (HttpContext ctx, Db db, RuleInput i) =>
        {
            var companyId = ctx.CompanyId();
            var name = (i.Name ?? "").Trim();
            if (name.Length is 0 or > 150) throw new ErpException("Nhập tên quy trình (tối đa 150 ký tự).");
            if (i.DocKind is not ("voucher" or "cash_request")) throw new ErpException("Đối tượng duyệt không hợp lệ.");
            var types = (i.DocTypes ?? []).Select(t => t.Trim()).Where(t => t.Length > 0).Distinct().ToArray();
            if (types.Length == 0) throw new ErpException("Chọn ít nhất một loại chứng từ / đề nghị.");
            if (i.DocKind == "cash_request" && types.Any(t => t is not ("receipt" or "payment"))) throw new ErpException("Đề nghị chỉ có loại thu (receipt) / chi (payment).");
            if (i.DocKind == "voucher" && types.Any(t => !VoucherTypeOk(t))) throw new ErpException("Có loại chứng từ không hợp lệ.");
            if (i.MinAmount < 0 || decimal.Round(i.MinAmount, 0) != i.MinAmount) throw new ErpException("Số tiền từ phải ≥ 0, không có số lẻ.");
            var steps = i.Steps ?? [];
            if (steps.Count is 0 or > 9) throw new ErpException("Quy trình có từ 1 đến 9 cấp duyệt.");
            for (var k = 0; k < steps.Count; k++)
            {
                var s = steps[k];
                if (string.IsNullOrWhiteSpace(s.Name)) throw new ErpException($"Cấp {k + 1}: nhập tên cấp duyệt.");
                if ((s.UserId is null) == (s.RoleId is null)) throw new ErpException($"Cấp {k + 1}: chọn MỘT người duyệt hoặc MỘT vai trò.");
            }
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var userIds = steps.Select(s => s.UserId).OfType<int>().Distinct().ToArray();
            if (userIds.Length > 0 && await conn.ExecuteScalarAsync<int>("""
                    select count(*) from users u where u.id = any(@userIds) and u.is_active
                      and (u.is_admin or exists(select 1 from user_companies uc where uc.user_id = u.id and uc.company_id = @companyId))
                    """, new { userIds, companyId }, tx) != userIds.Length)
                throw new ErpException("Có người duyệt đã ngừng dùng hoặc không được vào đơn vị này.");
            var roleIds = steps.Select(s => s.RoleId).OfType<int>().Distinct().ToArray();
            if (roleIds.Length > 0 && await conn.ExecuteScalarAsync<int>("select count(*) from roles where id = any(@roleIds)", new { roleIds }, tx) != roleIds.Length)
                throw new ErpException("Có vai trò không tồn tại.");
            int id;
            var args = new { companyId, name, kind = i.DocKind, types, min = i.MinAmount, i.IsActive, note = Cut(i.Note, 1000), i.Id };
            if (i.Id is int existing)
            {
                var n = await conn.ExecuteAsync("""
                    update approval_rules set name = @name, doc_kind = @kind, doc_types = @types, min_amount = @min, is_active = @IsActive, note = @note
                    where id = @Id and company_id = @companyId
                    """, args, tx);
                if (n == 0) throw new ErpException("Không tìm thấy quy trình.", 404);
                await conn.ExecuteAsync("delete from approval_steps where rule_id = @existing", new { existing }, tx);
                id = existing;
            }
            else
                id = await conn.ExecuteScalarAsync<int>("""
                    insert into approval_rules(company_id, name, doc_kind, doc_types, min_amount, is_active, note)
                    values (@companyId, @name, @kind, @types, @min, @IsActive, @note) returning id
                    """, args, tx);
            for (var k = 0; k < steps.Count; k++)
                await conn.ExecuteAsync("insert into approval_steps(rule_id, level, name, user_id, role_id) values (@id, @level, @name, @UserId, @RoleId)",
                    new { id, level = k + 1, name = Cut(steps[k].Name, 100), steps[k].UserId, steps[k].RoleId }, tx);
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
                with me as (select id, role_id from users where id = @userId)
                select a.id, a.voucher_id, a.cash_request_id, case when a.voucher_id is not null then 'voucher' else 'cash_request' end as doc_kind,
                       a.doc_type, a.doc_no, a.amount, a.rule_name, a.levels, a.current_level, a.status, a.submitted_at, a.decided_at, a.submit_note,
                       su.full_name as submitted_by_name,
                       coalesce(v.voucher_date, cr.request_date)::timestamp as doc_date,
                       coalesce(v.partner_name, p.name) as partner_name,
                       coalesce(v.description, cr.reason) as description,
                       coalesce(v.total_amount_vnd, cr.amount) as current_amount,
                       v.status as voucher_status, cr.status as request_status,
                       s.name as step_name, coalesce(u.full_name, ro.name) as approver,
                       (a.status = 'pending' and a.submitted_by is distinct from @userId
                            and (s.user_id = @userId or (s.role_id is not null and s.role_id = (select role_id from me)))) as can_act,
                       (select x.note from approval_actions x where x.request_id = a.id and x.action = 'reject' order by x.id desc limit 1) as reject_note
                from approval_requests a
                join approval_request_steps s on s.request_id = a.id and s.level = a.current_level
                left join users u on u.id = s.user_id left join roles ro on ro.id = s.role_id
                left join users su on su.id = a.submitted_by
                left join vouchers v on v.id = a.voucher_id
                left join cash_requests cr on cr.id = a.cash_request_id left join partners p on p.id = cr.partner_id
                where a.company_id = @companyId
                  and (@status::text is null or a.status = @status)
                  {scope switch
                  {
                      "mine" => "and a.status = 'pending' and a.submitted_by is distinct from @userId and (s.user_id = @userId or (s.role_id is not null and s.role_id = (select role_id from me)))",
                      "sent" => "and a.submitted_by = @userId",
                      _ => "",
                  }}
                order by (a.status = 'pending') desc, a.submitted_at desc
                limit 2000
                """, new { companyId, userId, status = string.IsNullOrWhiteSpace(status) ? null : status });
            return Results.Ok(rows);
        }).RequirePerm(Perm.VoucherView);

        // Trạng thái duyệt của một chứng từ / đề nghị (thanh phê duyệt trên form).
        g.MapGet("/approvals/doc", async (HttpContext ctx, Db db, long? voucherId, int? cashRequestId) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            await using var conn = await db.OpenAsync();
            var d = await LoadDocAsync(conn, null, companyId, voucherId, cashRequestId);
            var ruleId = await RuleForAsync(conn, null, companyId, d);
            var rule = ruleId is int rid ? await conn.QuerySingleAsync<(string Name, decimal Min)>(
                "select name as \"Name\", min_amount as \"Min\" from approval_rules where id = @rid", new { rid }) : default;
            var ruleSteps = ruleId is int rid2 ? (await conn.QueryAsync("""
                select s.level, s.name, coalesce(u.full_name, ro.name) as approver from approval_steps s
                left join users u on u.id = s.user_id left join roles ro on ro.id = s.role_id where s.rule_id = @rid2 order by s.level
                """, new { rid2 })).ToList() : [];
            var req = await LatestAsync(conn, null, d);
            object? request = null;
            var canAct = false;
            if (req is not null)
            {
                var steps = (await conn.QueryAsync("""
                    select s.level, s.name, coalesce(u.full_name, ro.name) as approver,
                           (select json_build_object('action', x.action, 'by', xu.full_name, 'at', x.at, 'note', x.note) from approval_actions x
                              left join users xu on xu.id = x.user_id
                              where x.request_id = s.request_id and x.level = s.level and x.action in ('approve', 'reject') order by x.id desc limit 1)::text as decision
                    from approval_request_steps s left join users u on u.id = s.user_id left join roles ro on ro.id = s.role_id
                    where s.request_id = @id order by s.level
                    """, new { req.Id })).ToList();
                var actions = await conn.QueryAsync("""
                    select x.action, x.level, x.note, x.at, u.full_name as by from approval_actions x left join users u on u.id = x.user_id
                    where x.request_id = @id order by x.id
                    """, new { req.Id });
                canAct = req.Status == "pending" && req.SubmittedBy != userId && await CanActAsync(conn, null, req.Id, req.CurrentLevel, userId);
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
                rule = ruleId is null ? null : new { id = ruleId, name = rule.Name, min_amount = rule.Min, steps = ruleSteps },
                request,
                approved = approvedOk,
                can_submit = ruleId is not null && !hasPending && !approvedOk && SubmittableStatus(d) && ctx.User.HasPerm(Perm.VoucherEdit),
                can_act = canAct,
                can_recall = hasPending && (req!.SubmittedBy == userId || ctx.User.IsAdmin()),
            });
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/approvals/submit", async (HttpContext ctx, Db db, ILoggerFactory logs, SubmitInput i) =>
        {
            var companyId = ctx.CompanyId();
            long reqId;
            await using (var conn = await db.OpenAsync())
            {
                await using var tx = await conn.BeginTransactionAsync();
                var d = await LoadDocAsync(conn, tx, companyId, i.VoucherId, i.CashRequestId, forUpdate: true);
                reqId = await SubmitAsync(conn, tx, companyId, ctx.UserId(), d, i.Note);
                await tx.CommitAsync();
            }
            await NotifyAsync(db, companyId, reqId, logs.CreateLogger("Approval"));
            return Results.Ok(new { id = reqId });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPost("/approvals/{id:long}/approve", (HttpContext ctx, Db db, ILoggerFactory logs, long id, DecisionInput d)
            => Decide(ctx, db, logs, id, true, d.Note)).RequirePerm(Perm.VoucherView);
        g.MapPost("/approvals/{id:long}/reject", (HttpContext ctx, Db db, ILoggerFactory logs, long id, DecisionInput d)
            => Decide(ctx, db, logs, id, false, d.Note)).RequirePerm(Perm.VoucherView);

        g.MapPost("/approvals/{id:long}/recall", async (HttpContext ctx, Db db, long id) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await RecallAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), ctx.User.IsAdmin(), id);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);
    }

    private static async Task<IResult> Decide(HttpContext ctx, Db db, ILoggerFactory logs, long id, bool approve, string? note)
    {
        var companyId = ctx.CompanyId();
        await using (var conn = await db.OpenAsync())
        {
            await using var tx = await conn.BeginTransactionAsync();
            await DecideAsync(conn, tx, companyId, ctx.UserId(), id, approve, note);
            await tx.CommitAsync();
        }
        await NotifyAsync(db, companyId, id, logs.CreateLogger("Approval"));
        return Results.Ok();
    }

    // ------------------------------------------------------------------ nghiệp vụ (dùng chung với đề nghị thu / chi)

    private static bool VoucherTypeOk(string t) => t.Length is > 0 and <= 4 && t.All(char.IsAsciiLetterOrDigit);

    private static bool SubmittableStatus(Doc d) => d.Kind == "voucher" ? d.Status == "draft" : d.Status is "draft" or "rejected";

    internal static async Task<Doc> LoadDocAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, long? voucherId, int? cashRequestId, bool forUpdate = false)
    {
        if ((voucherId is null) == (cashRequestId is null)) throw new ErpException("Chọn một chứng từ hoặc một đề nghị.");
        var lockSql = forUpdate ? " for update" : "";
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

    private static Task<Req?> LatestAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, Doc d, bool forUpdate = false)
        => conn.QuerySingleOrDefaultAsync<Req>($"""
            select id as "Id", voucher_id as "VoucherId", cash_request_id as "CashRequestId", doc_type as "DocType", doc_no as "DocNo", amount as "Amount",
                   levels as "Levels", current_level as "CurrentLevel", status as "Status", submitted_by as "SubmittedBy", rule_name as "RuleName"
            from approval_requests where {(d.Kind == "voucher" ? "voucher_id" : "cash_request_id")} = @Id
            order by id desc limit 1{(forUpdate ? " for update" : "")}
            """, new { d.Id }, tx);

    /// <summary>Lần duyệt đang chờ của đề nghị thu / chi (null = không có — đề nghị duyệt một cấp như cũ).</summary>
    internal static Task<long?> PendingForCashRequestAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int cashRequestId)
        => conn.ExecuteScalarAsync<long?>("select id from approval_requests where cash_request_id = @cashRequestId and status = 'pending'", new { cashRequestId }, tx);

    internal static async Task<long> SubmitAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, Doc d, string? note)
    {
        var ruleId = await RuleForAsync(conn, tx, companyId, d)
            ?? throw new ErpException(d.Kind == "voucher"
                ? $"Chứng từ {d.No} không thuộc quy trình duyệt nào — ghi sổ trực tiếp."
                : $"Đề nghị {d.No} không thuộc quy trình duyệt nhiều cấp nào.");
        if (!SubmittableStatus(d))
            throw new ErpException(d.Kind == "voucher" ? $"Chứng từ {d.No} đã ghi sổ — bỏ ghi sổ trước khi gửi duyệt." : $"Đề nghị {d.No} không ở trạng thái gửi duyệt được.");
        if (await conn.ExecuteScalarAsync<bool>($"""
                select exists(select 1 from approval_requests where {(d.Kind == "voucher" ? "voucher_id" : "cash_request_id")} = @Id and status = 'pending')
                """, new { d.Id }, tx))
            throw new ErpException($"{d.No} đang chờ duyệt.");
        var ruleName = await conn.ExecuteScalarAsync<string>("select name from approval_rules where id = @ruleId", new { ruleId }, tx);
        var levels = await conn.ExecuteScalarAsync<int>("select count(*) from approval_steps where rule_id = @ruleId", new { ruleId }, tx);
        var id = await conn.ExecuteScalarAsync<long>("""
            insert into approval_requests(company_id, voucher_id, cash_request_id, doc_type, doc_no, amount, rule_id, rule_name, levels, status, submitted_by, submit_note)
            values (@companyId, @vid, @cid, @Type, @No, @Amount, @ruleId, @ruleName, @levels, 'pending', @userId, @note) returning id
            """, new { companyId, vid = d.Kind == "voucher" ? d.Id : (long?)null, cid = d.Kind == "cash_request" ? (int?)d.Id : null, d.Type, d.No, d.Amount,
                ruleId, ruleName, levels, userId, note = Cut(note, 500) }, tx);
        await conn.ExecuteAsync("""
            insert into approval_request_steps(request_id, level, name, user_id, role_id) select @id, level, name, user_id, role_id from approval_steps where rule_id = @ruleId
            """, new { id, ruleId }, tx);
        await conn.ExecuteAsync("insert into approval_actions(request_id, level, user_id, action, note) values (@id, null, @userId, 'submit', @note)",
            new { id, userId, note = Cut(note, 500) }, tx);
        if (d.Kind == "cash_request")
            await conn.ExecuteAsync("update cash_requests set status = 'submitted', decided_by = null, decided_at = null, decision_note = null, updated_at = now() where id = @Id",
                new { d.Id }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "submit", "approval", id, $"{d.No} {d.Amount:0} — {ruleName}");
        return id;
    }

    private static async Task<bool> CanActAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, long requestId, int level, int userId)
        => await conn.ExecuteScalarAsync<bool>("""
            select exists(select 1 from approval_request_steps s where s.request_id = @requestId and s.level = @level
                and (s.user_id = @userId or (s.role_id is not null and s.role_id = (select role_id from users where id = @userId))))
            """, new { requestId, level, userId }, tx);

    internal static async Task DecideAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, long requestId, bool approve, string? note)
    {
        var r = await conn.QuerySingleOrDefaultAsync<Req>("""
            select id as "Id", voucher_id as "VoucherId", cash_request_id as "CashRequestId", doc_type as "DocType", doc_no as "DocNo", amount as "Amount",
                   levels as "Levels", current_level as "CurrentLevel", status as "Status", submitted_by as "SubmittedBy", rule_name as "RuleName"
            from approval_requests where id = @requestId and company_id = @companyId for update
            """, new { requestId, companyId }, tx) ?? throw new ErpException("Không tìm thấy lần gửi duyệt.", 404);
        if (r.Status != "pending") throw new ErpException($"{r.DocNo} không còn chờ duyệt.");
        if (r.SubmittedBy == userId) throw new ErpException("Người gửi duyệt không tự duyệt / từ chối chứng từ của mình.", 403);
        var step = await conn.QuerySingleAsync<Step>("""
            select level as "Level", name as "Name", user_id as "UserId", role_id as "RoleId" from approval_request_steps where request_id = @requestId and level = @CurrentLevel
            """, new { requestId, r.CurrentLevel }, tx);
        if (!await CanActAsync(conn, tx, requestId, r.CurrentLevel, userId))
            throw new ErpException($"Bạn không phải người duyệt cấp {r.CurrentLevel} ({step.Name}) của {r.DocNo}.", 403);
        var cleanNote = Cut(note, 500);
        if (!approve && cleanNote is null) throw new ErpException("Ghi lý do từ chối.");
        if (approve)
        {
            // Chứng từ sửa tăng tiền sau khi gửi → phải gửi lại (người duyệt chỉ duyệt đúng số đã gửi).
            var now = r.VoucherId is long vid
                ? await conn.ExecuteScalarAsync<decimal?>("select total_amount_vnd from vouchers where id = @vid", new { vid }, tx)
                : await conn.ExecuteScalarAsync<decimal?>("select amount from cash_requests where id = @cid", new { cid = r.CashRequestId }, tx);
            if (now is decimal cur && cur > r.Amount)
                throw new ErpException($"{r.DocNo} đã sửa tăng số tiền sau khi gửi duyệt ({cur.ToString("N0", Vi)} > {r.Amount.ToString("N0", Vi)}) — người lập thu hồi rồi gửi duyệt lại.");
        }
        await conn.ExecuteAsync("insert into approval_actions(request_id, level, user_id, action, note) values (@requestId, @CurrentLevel, @userId, @action, @cleanNote)",
            new { requestId, r.CurrentLevel, userId, action = approve ? "approve" : "reject", cleanNote }, tx);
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
            $"{r.DocNo} cấp {r.CurrentLevel}/{r.Levels}{(cleanNote is null ? "" : ": " + cleanNote)}");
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
    /// </summary>
    internal static async Task NotifyAsync(Db db, int companyId, long requestId, ILogger log)
    {
        try
        {
            await using var conn = await db.OpenAsync();
            var s = await Mailer.LoadAsync(conn, companyId);
            if (s is null || !s.Enabled) return;
            var r = await conn.QuerySingleOrDefaultAsync<(string Status, string? DocNo, decimal Amount, string RuleName, int Level, int Levels, int? SubmittedBy, string? Submitter)?>("""
                select a.status, a.doc_no, a.amount, a.rule_name, a.current_level, a.levels, a.submitted_by, u.full_name
                from approval_requests a left join users u on u.id = a.submitted_by where a.id = @requestId
                """, new { requestId });
            if (r is null) return;
            var x = r.Value;
            List<string> to;
            string subject, body;
            var money = x.Amount.ToString("N0", Vi);
            if (x.Status == "pending")
            {
                to = (await conn.QueryAsync<string>("""
                    select distinct u.email from approval_request_steps s
                    join users u on (u.id = s.user_id or (s.role_id is not null and u.role_id = s.role_id))
                    where s.request_id = @requestId and s.level = @Level and u.is_active and coalesce(u.email, '') <> '' and u.id is distinct from @SubmittedBy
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
                body = $"<p><b>{Mailer.Esc(x.DocNo)}</b> — {money} đ {(x.Status == "approved" ? "đã duyệt đủ các cấp, có thể ghi sổ / lập phiếu." : "bị từ chối.")}</p>" +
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

    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    private static string? Cut(string? s, int n) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length <= n ? s.Trim() : s.Trim()[..n];
}
