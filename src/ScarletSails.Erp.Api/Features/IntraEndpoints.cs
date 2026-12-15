using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using static ScarletSails.Erp.Api.Domain.IntraGroup;

namespace ScarletSails.Erp.Api.Features;

public sealed record IntraRelationInput(string Kind, int CompanyAId, int CompanyBId, int PartnerAId, int PartnerBId, string? CapitalAccount, DateTime FromDate,
    bool AutoDraft, bool IsActive, string? Note);

public sealed record IntraMapItem(string Side, string Prefix, string Target, string? Dir = null);

public sealed record IntraMapInput(List<IntraMapItem>? Accounts, List<IntraMapItem>? Contra);

public sealed record IntraLinkInput(string? Reason, DateTime? Date, long? VoucherId);

public sealed record IntraReconInput(int RelationId, DateTime AsOf, DateTime? From);

public sealed record IntraNoteInput(string? Note);

/// <summary>
/// Giao dịch nội bộ giữa các đơn vị (167): quan hệ từng cặp đơn vị + bảng ánh xạ TK (quản trị hệ thống), chứng từ nội bộ và phiếu đối ứng tự lập (nháp),
/// xử lý (lập lại, bỏ qua, ghép tay, xác nhận đã xử lý), biên bản đối chiếu hai bên xác nhận, phiếu bù trừ 136 / 336, kết xuất biên bản.
/// </summary>
public static class IntraEndpoints
{
    private const int MinReason = 10;

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/intra").RequireAuthorization().CompanyScope();

        g.MapGet("/meta", () => Results.Ok(new
        {
            kinds = Kinds.Select(k => new { code = k.Key, name = k.Value }),
            states = States.Select(k => new { code = k.Key, name = k.Value }),
        })).RequirePerm(Perm.ReportView);

        // ---------------------------------------------------------------- quan hệ
        g.MapGet("/relations", async (HttpContext ctx, Db db, bool? all) =>
        {
            if (all == true && !ctx.User.HasPerm(Perm.SysAdmin)) throw new ErpException("Chỉ quản trị hệ thống xem được mọi quan hệ nội bộ.", 403);
            await using var conn = await db.OpenAsync();
            var rows = await IntraService.RelationsAsync(conn, null, all == true ? null : ctx.CompanyId(), false);
            return Results.Ok(rows.Select(r => ShapeRelation(r, all == true ? null : ctx.CompanyId())));
        }).RequirePerm(Perm.ReportView);

        g.MapGet("/relations/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var r = await IntraService.RelationAsync(conn, null, id);
            if (!ctx.User.HasPerm(Perm.SysAdmin)) r.SideOf(ctx.CompanyId());
            var (acc, contra) = await IntraService.MapsAsync(conn, null, id);
            return Results.Ok(new
            {
                relation = ShapeRelation(r, null),
                accounts = acc.Select(m => new { side = m.Side, prefix = m.Prefix, target = m.Target }),
                contra = contra.Select(m => new { side = m.Side, prefix = m.Prefix, target = m.Target, dir = m.Dir }),
            });
        }).RequirePerm(Perm.ReportView);

        g.MapPost("/relations", async (HttpContext ctx, Db db, IntraRelationInput i) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var v = await ValidateRelationAsync(conn, tx, null, i);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into intra_relations(kind, company_a_id, company_b_id, partner_a_id, partner_b_id, capital_account, from_date, auto_draft, is_active, note, updated_by)
                values (@Kind, @CompanyAId, @CompanyBId, @PartnerAId, @PartnerBId, @cap, @from::date, @AutoDraft, @IsActive, @note, @u) returning id
                """, new { i.Kind, i.CompanyAId, i.CompanyBId, i.PartnerAId, i.PartnerBId, cap = v.Capital, from = i.FromDate.Date, i.AutoDraft, i.IsActive,
                       note = v.Note, u = ctx.UserId() }, tx);
            var r = await IntraService.RelationAsync(conn, tx, id);
            await SeedDefaultsAsync(conn, tx, r);
            await IntraService.RequeueAsync(conn, tx, r);
            await AuditBothAsync(conn, tx, r, ctx.UserId(), "create", Describe(r));
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.SysAdmin);

        g.MapPut("/relations/{id:int}", async (HttpContext ctx, Db db, int id, IntraRelationInput i) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var old = await IntraService.RelationAsync(conn, tx, id);
            if (old.Kind != i.Kind || old.CompanyAId != i.CompanyAId || old.CompanyBId != i.CompanyBId)
                throw new ErpException("Không đổi loại quan hệ / đơn vị của quan hệ đã lập — ngừng dùng và lập quan hệ mới.");
            var hasLinks = await conn.ExecuteScalarAsync<bool>("select exists(select 1 from intra_links where relation_id = @id)", new { id }, tx);
            if (hasLinks && (old.PartnerAId != i.PartnerAId || old.PartnerBId != i.PartnerBId))
                throw new ErpException("Quan hệ đã có chứng từ nội bộ — không đổi đối tượng đại diện.", 409);
            var v = await ValidateRelationAsync(conn, tx, id, i);
            await conn.ExecuteAsync("""
                update intra_relations set partner_a_id = @PartnerAId, partner_b_id = @PartnerBId, capital_account = @cap, from_date = @from::date,
                       auto_draft = @AutoDraft, is_active = @IsActive, note = @note, updated_by = @u, updated_at = now() where id = @id
                """, new { id, i.PartnerAId, i.PartnerBId, cap = v.Capital, from = i.FromDate.Date, i.AutoDraft, i.IsActive, note = v.Note, u = ctx.UserId() }, tx);
            var r = await IntraService.RelationAsync(conn, tx, id);
            if (old.CapitalAccount != r.CapitalAccount && r.CapitalAccount is not null && old.CapitalAccount is not null)
            {
                await conn.ExecuteAsync("update intra_account_map set target_account = @n where relation_id = @id and from_side = 'a' and source_prefix = '1361' and target_account = @o",
                    new { id, n = r.CapitalAccount, o = old.CapitalAccount }, tx);
                await conn.ExecuteAsync("update intra_account_map set source_prefix = @n where relation_id = @id and from_side = 'b' and source_prefix = @o",
                    new { id, n = r.CapitalAccount, o = old.CapitalAccount }, tx);
            }
            await IntraService.RequeueAsync(conn, tx, r);
            await AuditBothAsync(conn, tx, r, ctx.UserId(), "update", Describe(r));
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        g.MapDelete("/relations/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await IntraService.RelationAsync(conn, tx, id);
            if (await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from intra_links where relation_id = @id) or exists(select 1 from intra_recons where relation_id = @id)
                    """, new { id }, tx))
                throw new ErpException("Quan hệ đã có chứng từ nội bộ / biên bản đối chiếu — chuyển sang ngừng dùng thay vì xoá.", 409);
            await conn.ExecuteAsync("delete from intra_relations where id = @id", new { id }, tx);
            await AuditBothAsync(conn, tx, r, ctx.UserId(), "delete", Describe(r));
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        g.MapPut("/relations/{id:int}/maps", async (HttpContext ctx, Db db, int id, IntraMapInput i) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await IntraService.RelationAsync(conn, tx, id);
            var acc = await ValidateMapAsync(conn, tx, r, i.Accounts, "TK nội bộ");
            if (acc.Count == 0) throw new ErpException("Bảng ánh xạ TK nội bộ không được trống.");
            if (acc.Any(m => m.Dir != "*")) throw new ErpException("TK nội bộ ánh xạ cho cả hai vế Nợ / Có — không chọn vế.");
            var contra = await ValidateMapAsync(conn, tx, r, i.Contra, "TK đối ứng");
            await conn.ExecuteAsync("delete from intra_account_map where relation_id = @id; delete from intra_contra_map where relation_id = @id", new { id }, tx);
            foreach (var m in acc)
                await conn.ExecuteAsync("insert into intra_account_map(relation_id, from_side, source_prefix, target_account) values (@id, @Side, @Prefix, @Target)",
                    new { id, m.Side, m.Prefix, m.Target }, tx);
            foreach (var m in contra)
                await conn.ExecuteAsync("insert into intra_contra_map(relation_id, from_side, source_prefix, source_dir, target_account) values (@id, @Side, @Prefix, @Dir, @Target)",
                    new { id, m.Side, m.Prefix, m.Dir, m.Target }, tx);
            await IntraService.RequeueAsync(conn, tx, r);
            await AuditBothAsync(conn, tx, r, ctx.UserId(), "maps", $"{acc.Count} dòng TK nội bộ, {contra.Count} dòng TK đối ứng");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        g.MapPost("/relations/{id:int}/maps/reset", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await IntraService.RelationAsync(conn, tx, id);
            await conn.ExecuteAsync("delete from intra_account_map where relation_id = @id; delete from intra_contra_map where relation_id = @id", new { id }, tx);
            await SeedDefaultsAsync(conn, tx, r);
            await IntraService.RequeueAsync(conn, tx, r);
            await AuditBothAsync(conn, tx, r, ctx.UserId(), "maps", "Nạp lại bảng ánh xạ mặc định");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // Chọn đối tượng đại diện / TK khi lập quan hệ: danh mục của từng đơn vị (quản trị hệ thống).
        g.MapGet("/companies/{companyId:int}/options", async (Db db, int companyId) =>
        {
            await using var conn = await db.OpenAsync();
            var partners = await conn.QueryAsync("select id, code, name, tax_code from partners where company_id = @companyId and is_active order by code", new { companyId });
            var accounts = await conn.QueryAsync("""
                select a.code, a.name from accounts a where a.company_id = @companyId and a.is_active
                  and not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code) order by a.code
                """, new { companyId });
            return Results.Ok(new { partners, accounts });
        }).RequirePerm(Perm.SysAdmin);

        // ---------------------------------------------------------------- đồng bộ, chứng từ nội bộ
        g.MapPost("/sync", async (IntraService svc) => Results.Ok(new { processed = await svc.ProcessQueueAsync() })).RequirePerm(Perm.VoucherView);

        g.MapGet("/links", async (HttpContext ctx, Db db, int? relationId, DateTime? from, DateTime? to, string? state) =>
        {
            var companyId = ctx.CompanyId();
            var toDate = (to ?? DateTime.Today).Date;
            var fromDate = (from ?? new DateTime(toDate.Year, 1, 1)).Date;
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync("""
                select k.id, k.relation_id, r.kind, k.mode, k.source_company_id, sc.code as source_company_code, k.source_voucher_id, k.source_type, k.source_no,
                       k.source_date::timestamp as source_date, k.target_company_id, tc.code as target_company_code, k.target_voucher_id, t.voucher_no as target_no,
                       t.status as target_status, t.posting_date::timestamp as target_date, k.amount,
                       case when k.state = 'ok' and k.target_voucher_id is null then 'target_deleted' else k.state end as state, k.message, k.reason,
                       case when k.source_company_id = @companyId then 'out' else 'in' end as direction, k.updated_at, u.full_name as updated_by_name
                from intra_links k join intra_relations r on r.id = k.relation_id
                join companies sc on sc.id = k.source_company_id join companies tc on tc.id = k.target_company_id
                left join vouchers t on t.id = k.target_voucher_id left join users u on u.id = k.updated_by
                where @companyId in (k.source_company_id, k.target_company_id) and (@relationId::int is null or k.relation_id = @relationId)
                  and k.source_date between @fromDate::date and @toDate::date
                order by k.source_date desc, k.id desc
                """, new { companyId, relationId, fromDate, toDate });
            var list = rows.Select(r => (IDictionary<string, object?>)r).ToList();
            foreach (var r in list)
            {
                var s = (string)r["state"]!;
                r["state_name"] = s == "ok" && r["target_status"] as string == "draft" ? "Phiếu đối ứng chưa ghi sổ" : States[s];
            }
            return Results.Ok(state is null ? list : list.Where(r => state == "open"
                ? (string)r["state"]! != "ok" || r["target_status"] as string != "posted"
                : (string)r["state"]! == state));
        }).RequirePerm(Perm.ReportView);

        g.MapPost("/links/{id:long}/retry", (HttpContext ctx, Db db, IntraService svc, long id, IntraLinkInput i) => LinkActionAsync(ctx, db, svc, id, "retry", i))
            .RequirePerm(Perm.VoucherEdit);
        g.MapPost("/links/{id:long}/ignore", (HttpContext ctx, Db db, IntraService svc, long id, IntraLinkInput i) => LinkActionAsync(ctx, db, svc, id, "ignore", i))
            .RequirePerm(Perm.VoucherEdit);
        g.MapPost("/links/{id:long}/unignore", (HttpContext ctx, Db db, IntraService svc, long id, IntraLinkInput i) => LinkActionAsync(ctx, db, svc, id, "unignore", i))
            .RequirePerm(Perm.VoucherEdit);
        g.MapPost("/links/{id:long}/match", (HttpContext ctx, Db db, IntraService svc, long id, IntraLinkInput i) => LinkActionAsync(ctx, db, svc, id, "match", i))
            .RequirePerm(Perm.VoucherEdit);
        g.MapPost("/links/{id:long}/unlink", (HttpContext ctx, Db db, IntraService svc, long id, IntraLinkInput i) => LinkActionAsync(ctx, db, svc, id, "unlink", i))
            .RequirePerm(Perm.VoucherEdit);
        g.MapPost("/links/{id:long}/accept", (HttpContext ctx, Db db, IntraService svc, long id, IntraLinkInput i) => LinkActionAsync(ctx, db, svc, id, "accept", i))
            .RequirePerm(Perm.VoucherEdit);

        // Chứng từ chưa có liên kết (lập tay ở bên kia) để ghép: chứng từ của đơn vị đang làm việc có đối tượng đại diện bên kia trên TK nội bộ.
        g.MapGet("/candidates", async (HttpContext ctx, Db db, long linkId) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var link = await conn.QuerySingleOrDefaultAsync<(int RelationId, int TargetCompanyId, DateTime SourceDate, decimal Amount)?>(
                "select relation_id, target_company_id, source_date::timestamp, amount from intra_links where id = @linkId", new { linkId })
                ?? throw new ErpException("Không tìm thấy chứng từ nội bộ.", 404);
            if (link.TargetCompanyId != companyId) throw new ErpException("Ghép tay làm ở đơn vị nhận (đơn vị lập phiếu đối ứng).", 403);
            var r = await IntraService.RelationAsync(conn, null, link.RelationId);
            var side = r.SideOf(companyId);
            var (acc, _) = await IntraService.MapsAsync(conn, null, r.Id);
            var rows = await conn.QueryAsync("""
                select v.id, v.voucher_type, v.voucher_no, v.posting_date::timestamp as posting_date, v.status, v.description, sum(l.debit + l.credit) / 2 as amount
                from ledger_entries l join vouchers v on v.id = l.voucher_id
                where l.company_id = @companyId and l.partner_id = @partner and l.account like any(@likes)
                  and l.posting_date between @d::date - 62 and @d::date + 62
                  and not exists (select 1 from intra_links k where k.target_voucher_id = v.id)
                group by v.id order by abs(sum(l.debit + l.credit) / 2 - @amount), v.posting_date limit 50
                """, new { companyId, partner = r.Partner(side), likes = IntraAccounts(acc, side).Select(p => p + "%").ToArray(), d = link.SourceDate, link.Amount });
            return Results.Ok(rows);
        }).RequirePerm(Perm.VoucherView);

        // ---------------------------------------------------------------- đối chiếu
        g.MapGet("/recon", async (HttpContext ctx, Db db, int relationId, DateTime asOf, DateTime? from) =>
        {
            await using var conn = await db.OpenAsync();
            var r = await IntraService.RelationAsync(conn, null, relationId);
            r.SideOf(ctx.CompanyId());
            var d = await IntraService.ReconAsync(conn, r, (from ?? new DateTime(asOf.Year, 1, 1)).Date, asOf.Date);
            return Results.Ok(ShapeRecon(d, ctx.CompanyId()));
        }).RequirePerm(Perm.ReportView);

        g.MapGet("/recons", async (HttpContext ctx, Db db, int? relationId) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync("""
                select x.id, x.relation_id, ca.code as company_a_code, cb.code as company_b_code, x.as_of::timestamp as as_of, x.a_balance, x.b_balance, x.diff,
                       x.a_confirmed_at, ua.full_name as a_confirmed_by_name, x.a_note, x.b_confirmed_at, ub.full_name as b_confirmed_by_name, x.b_note,
                       x.created_at, uc.full_name as created_by_name, (x.detail ->> 'unresolved')::int as unresolved,
                       (select string_agg(c.code || ' ' || v.voucher_no, ', ') from intra_offsets o join vouchers v on v.id = o.voucher_id
                        join companies c on c.id = o.company_id where o.recon_id = x.id) as offsets,
                       exists(select 1 from intra_offsets o where o.recon_id = x.id and o.company_id = @companyId) as offset_done,
                       case when r.company_a_id = @companyId then 'a' else 'b' end as my_side, r.kind
                from intra_recons x join intra_relations r on r.id = x.relation_id
                join companies ca on ca.id = r.company_a_id join companies cb on cb.id = r.company_b_id
                left join users ua on ua.id = x.a_confirmed_by left join users ub on ub.id = x.b_confirmed_by left join users uc on uc.id = x.created_by
                where @companyId in (r.company_a_id, r.company_b_id) and (@relationId::int is null or x.relation_id = @relationId)
                order by x.as_of desc, x.id desc
                """, new { companyId = ctx.CompanyId(), relationId });
            return Results.Ok(rows);
        }).RequirePerm(Perm.ReportView);

        g.MapPost("/recons", async (HttpContext ctx, Db db, IntraReconInput i) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await IntraService.RelationAsync(conn, tx, i.RelationId);
            r.SideOf(ctx.CompanyId());
            var asOf = i.AsOf.Date;
            var from = (i.From ?? new DateTime(asOf.Year, 1, 1)).Date;
            if (from > asOf) throw new ErpException("Từ ngày phải trước ngày đối chiếu.");
            var old = await conn.QuerySingleOrDefaultAsync<(int Id, DateTime? A, DateTime? B)?>(
                "select id, a_confirmed_at, b_confirmed_at from intra_recons where relation_id = @rel and as_of = @asOf::date for update", new { rel = r.Id, asOf }, tx);
            if (old is { } o)
            {
                if (o.A is not null || o.B is not null) throw new ErpException($"Biên bản đối chiếu ngày {asOf:dd'/'MM'/'yyyy} đã có bên xác nhận — bỏ xác nhận trước khi lập lại.", 409);
                await conn.ExecuteAsync("delete from intra_recons where id = @id", new { id = o.Id }, tx);
            }
            var d = await IntraService.ReconAsync(conn, r, from, asOf);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into intra_recons(relation_id, as_of, a_balance, b_balance, diff, detail, created_by)
                values (@rel, @asOf::date, @a, @b, @diff, @detail::jsonb, @u) returning id
                """, new { rel = r.Id, asOf, a = d.ABalance, b = d.BBalance, diff = d.Diff, detail = IntraService.Snapshot(d), u = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "create", "intra-recon", id,
                $"Biên bản đối chiếu {r.CompanyACode} – {r.CompanyBCode} ngày {asOf:dd'/'MM'/'yyyy}: chênh lệch {d.Diff:0}");
            await tx.CommitAsync();
            return Results.Ok(new { id, diff = d.Diff, unresolved = d.Items.Count });
        }).RequirePerm(Perm.VoucherPost);

        g.MapPost("/recons/{id:int}/confirm", async (HttpContext ctx, Db db, int id, IntraNoteInput i) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var x = await ReconRowAsync(conn, tx, id);
            var r = await IntraService.RelationAsync(conn, tx, x.RelationId);
            var side = r.SideOf(ctx.CompanyId());
            if ((side == "a" ? x.AConfirmedAt : x.BConfirmedAt) is not null) throw new ErpException("Đơn vị đã xác nhận biên bản này.", 409);
            var live = await IntraService.ReconAsync(conn, r, x.From, x.AsOf);
            if (!IntraService.SameBalances(live, x.Detail))
                throw new ErpException("Số dư TK nội bộ đã thay đổi sau khi lập biên bản — lập lại biên bản rồi xác nhận.", 409);
            var note = string.IsNullOrWhiteSpace(i.Note) ? null : i.Note.Trim();
            if ((x.Diff != 0 || x.Unresolved > 0) && (note is null || note.Length < MinReason))
                throw new ErpException($"Biên bản còn chênh lệch / chứng từ chưa đối ứng — ghi ý kiến của đơn vị (ít nhất {MinReason} ký tự).");
            await conn.ExecuteAsync($"update intra_recons set {side}_confirmed_by = @u, {side}_confirmed_at = now(), {side}_note = @note where id = @id",
                new { id, u = ctx.UserId(), note }, tx);
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "confirm", "intra-recon", id, $"Xác nhận biên bản đối chiếu ngày {x.AsOf:dd'/'MM'/'yyyy}" + (note is null ? "" : ": " + note));
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        g.MapPost("/recons/{id:int}/unconfirm", async (HttpContext ctx, Db db, int id, IntraNoteInput i) =>
        {
            var reason = i.Note?.Trim() ?? "";
            if (reason.Length < MinReason) throw new ErpException($"Ghi lý do bỏ xác nhận (ít nhất {MinReason} ký tự).");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var x = await ReconRowAsync(conn, tx, id);
            var r = await IntraService.RelationAsync(conn, tx, x.RelationId);
            var side = r.SideOf(ctx.CompanyId());
            if ((side == "a" ? x.AConfirmedAt : x.BConfirmedAt) is null) throw new ErpException("Đơn vị chưa xác nhận biên bản này.", 409);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from intra_offsets where recon_id = @id)", new { id }, tx))
                throw new ErpException("Đã lập phiếu bù trừ theo biên bản này — xoá phiếu bù trừ trước.", 409);
            await conn.ExecuteAsync($"update intra_recons set {side}_confirmed_by = null, {side}_confirmed_at = null, {side}_note = null where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "unconfirm", "intra-recon", id, reason);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        g.MapDelete("/recons/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var x = await ReconRowAsync(conn, tx, id);
            var r = await IntraService.RelationAsync(conn, tx, x.RelationId);
            r.SideOf(ctx.CompanyId());
            if (x.AConfirmedAt is not null || x.BConfirmedAt is not null) throw new ErpException("Biên bản đã có bên xác nhận — bỏ xác nhận trước khi xoá.", 409);
            await conn.ExecuteAsync("delete from intra_recons where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "delete", "intra-recon", id, $"Biên bản đối chiếu ngày {x.AsOf:dd'/'MM'/'yyyy}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        // Bù trừ 136 / 336 trong sổ đơn vị đang làm việc theo biên bản hai bên đã xác nhận (quan hệ cấp trên – đơn vị trực thuộc).
        g.MapPost("/recons/{id:int}/offset", async (HttpContext ctx, Db db, VoucherService vs, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var x = await ReconRowAsync(conn, tx, id);
            var r = await IntraService.RelationAsync(conn, tx, x.RelationId);
            var side = r.SideOf(companyId);
            if (r.Kind != "branch") throw new ErpException("Bù trừ 136 / 336 chỉ áp dụng cho quan hệ cấp trên – đơn vị trực thuộc.");
            if (x.AConfirmedAt is null || x.BConfirmedAt is null) throw new ErpException("Biên bản chưa được cả hai bên xác nhận.", 409);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from intra_offsets where recon_id = @id and company_id = @companyId)", new { id, companyId }, tx))
                throw new ErpException("Đơn vị đã lập phiếu bù trừ theo biên bản này.", 409);
            var live = await IntraService.ReconAsync(conn, r, x.From, x.AsOf, id);
            if (!IntraService.SameBalances(live, x.Detail))
                throw new ErpException("Số dư TK nội bộ đã thay đổi sau khi lập biên bản — lập lại biên bản và xác nhận lại.", 409);
            var mine = (side == "a" ? live.A : live.B).Where(b => b.Balance != 0).ToList();
            var offsets = Offsets(mine.ToDictionary(b => b.Account, b => b.Balance));
            if (offsets.Count == 0) throw new ErpException("Không có cặp phải thu / phải trả nội bộ cùng nội dung (1368 / 3368, 1362 / 3362, 1363 / 3363) để bù trừ.");
            var lines = new List<VoucherLineInput>();
            foreach (var (recv, pay, amount) in offsets)
            {
                var ra = mine.Where(b => b.Account.StartsWith(recv, StringComparison.Ordinal) && b.Balance > 0).Select(b => b.Account).ToList();
                var pa = mine.Where(b => b.Account.StartsWith(pay, StringComparison.Ordinal) && b.Balance < 0).Select(b => b.Account).ToList();
                if (ra.Count != 1 || pa.Count != 1)
                    throw new ErpException($"TK {recv} / {pay} có nhiều TK chi tiết có số dư — lập phiếu bù trừ bằng tay.");
                lines.Add(new VoucherLineInput(pa[0], ra[0], amount, $"Bù trừ phải thu / phải trả nội bộ theo biên bản đối chiếu ngày {x.AsOf:dd'/'MM'/'yyyy}",
                    r.Partner(side), null));
            }
            var input = new VoucherInput("PK", null, x.AsOf, x.AsOf, r.Partner(side), null, null, null,
                $"Bù trừ 136 / 336 với {r.Name(IntraGroup.Other(side))} theo biên bản đối chiếu ngày {x.AsOf:dd'/'MM'/'yyyy}", "VND", 1, null, null, 0, true, lines);
            var vid = await vs.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), input);
            await conn.ExecuteAsync("insert into intra_offsets(voucher_id, recon_id, company_id) values (@vid, @id, @companyId)", new { vid, id, companyId }, tx);
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "offset", "intra-recon", id, $"Phiếu bù trừ {no}: {offsets.Sum(o => o.Amount):0}");
            await tx.CommitAsync();
            return Results.Ok(new { voucher_id = vid, voucher_no = no, amount = offsets.Sum(o => o.Amount) });
        }).RequirePerm(Perm.VoucherPost);

        g.MapGet("/recons/{id:int}/export", async (HttpContext ctx, Db db, int id, string? format) =>
        {
            await using var conn = await db.OpenAsync();
            var x = await ReconRowAsync(conn, null, id);
            var r = await IntraService.RelationAsync(conn, null, x.RelationId);
            r.SideOf(ctx.CompanyId());
            var d = await IntraPrint.DataAsync(conn, r, x);
            var name = $"Bien ban doi chieu noi bo {r.CompanyACode}-{r.CompanyBCode} {x.AsOf:yyyyMMdd}";
            return format == "pdf"
                ? Results.File(IntraPrint.Pdf(d), "application/pdf", name + ".pdf")
                : Results.File(IntraPrint.Excel(d), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name + ".xlsx");
        }).RequirePerm(Perm.ReportView).DataExport(ExportKind.Form);
    }

    // ---------------------------------------------------------------- xử lý chứng từ nội bộ

    private static async Task<IResult> LinkActionAsync(HttpContext ctx, Db db, IntraService svc, long id, string action, IntraLinkInput i)
    {
        var companyId = ctx.CompanyId();
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var k = await conn.QuerySingleOrDefaultAsync<(int RelationId, int SourceCompanyId, long SourceVoucherId, int TargetCompanyId, long? TargetVoucherId, string Mode,
            string State, string SourceNo, string? TargetStatus, string? TargetNo)?>("""
            select k.relation_id, k.source_company_id, k.source_voucher_id, k.target_company_id, k.target_voucher_id, k.mode, k.state, k.source_no,
                   t.status, t.voucher_no
            from intra_links k left join vouchers t on t.id = k.target_voucher_id where k.id = @id for update of k
            """, new { id }, tx) ?? throw new ErpException("Không tìm thấy chứng từ nội bộ.", 404);
        if (companyId != k.SourceCompanyId && companyId != k.TargetCompanyId) throw new ErpException("Chứng từ nội bộ không thuộc đơn vị đang làm việc.", 404);
        var r = await IntraService.RelationAsync(conn, tx, k.RelationId);
        var reason = i.Reason?.Trim();
        void NeedReason()
        {
            if (reason is null || reason.Length < MinReason) throw new ErpException($"Ghi lý do (ít nhất {MinReason} ký tự).");
        }
        void AtTarget(string what)
        {
            if (companyId != k.TargetCompanyId) throw new ErpException($"{what} làm ở đơn vị nhận ({(k.TargetCompanyId == r.CompanyAId ? r.CompanyACode : r.CompanyBCode)}).", 403);
        }
        async Task DeleteDraftTargetAsync()
        {
            if (k.TargetVoucherId is not long t) return;
            if (k.Mode != "auto") return;
            if (k.TargetStatus == "posted") throw new ErpException($"Phiếu đối ứng {k.TargetNo} đã ghi sổ — bỏ ghi sổ / xoá phiếu đó trước.", 409);
            await VoucherService.DeleteInTxAsync(conn, tx, k.TargetCompanyId, ctx.UserId(), t);
        }
        string detail;
        switch (action)
        {
            case "retry":
                if (k.State is "ignored" or "source_deleted" || k.TargetVoucherId is not null && k.State != "error")
                    throw new ErpException("Chỉ lập lại được chứng từ chưa lập / lập lỗi / phiếu đối ứng đã bị xoá.", 409);
                await conn.ExecuteAsync("update intra_links set state = 'error', signature = null, updated_by = @u where id = @id", new { id, u = ctx.UserId() }, tx);
                await svc.SyncVoucherAsync(conn, tx, k.SourceVoucherId, k.SourceCompanyId, i.Date?.Date, k.RelationId, force: true);
                detail = "Lập lại phiếu đối ứng" + (i.Date is { } dt ? $" ngày {dt:dd'/'MM'/'yyyy}" : "");
                break;
            case "ignore":
                AtTarget("Bỏ qua");
                NeedReason();
                if (k.State == "ignored") throw new ErpException("Chứng từ đã được bỏ qua.", 409);
                await DeleteDraftTargetAsync();
                await conn.ExecuteAsync("""
                    update intra_links set state = 'ignored', reason = @reason, message = null, target_voucher_id = case when mode = 'auto' then null else target_voucher_id end,
                           updated_by = @u, updated_at = now() where id = @id
                    """, new { id, reason, u = ctx.UserId() }, tx);
                detail = "Bỏ qua: " + reason;
                break;
            case "unignore":
                AtTarget("Bỏ đánh dấu bỏ qua");
                if (k.State != "ignored") throw new ErpException("Chứng từ không ở trạng thái bỏ qua.", 409);
                await conn.ExecuteAsync("update intra_links set state = 'error', signature = null, reason = null, updated_by = @u where id = @id", new { id, u = ctx.UserId() }, tx);
                await svc.SyncVoucherAsync(conn, tx, k.SourceVoucherId, k.SourceCompanyId, null, k.RelationId, force: true);
                detail = "Bỏ đánh dấu bỏ qua";
                break;
            case "match":
            {
                AtTarget("Ghép tay");
                NeedReason();
                if (i.VoucherId is not long vid) throw new ErpException("Chọn chứng từ có sẵn để ghép.");
                var target = await conn.QuerySingleOrDefaultAsync<(int CompanyId, string No)?>("select company_id, voucher_no from vouchers where id = @vid", new { vid }, tx);
                if (target is not { } tv || tv.CompanyId != k.TargetCompanyId) throw new ErpException("Chứng từ ghép phải thuộc đơn vị nhận.", 400);
                if (vid == k.TargetVoucherId) throw new ErpException("Chứng từ đã là phiếu đối ứng của chứng từ này.", 409);
                if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from intra_links where target_voucher_id = @vid)", new { vid }, tx))
                    throw new ErpException($"Chứng từ {tv.No} đã là đối ứng của chứng từ nội bộ khác.", 409);
                // Chứng từ lập tay ở bên nhận đã tự lập đối ứng ngược lại: xoá phiếu nháp đó (đã ghi sổ thì phải xử lý trước).
                var back = await conn.QueryFirstOrDefaultAsync<(long Id, long? Target, string Mode, string? Status, string? No)?>("""
                    select k.id, k.target_voucher_id, k.mode, t.status, t.voucher_no from intra_links k left join vouchers t on t.id = k.target_voucher_id
                    where k.source_voucher_id = @vid and k.relation_id = @rel
                    """, new { vid, rel = k.RelationId }, tx);
                if (back is { } b)
                {
                    if (b.Target is long bt)
                    {
                        if (b.Mode != "auto" || b.Status == "posted")
                            throw new ErpException($"Chứng từ {tv.No} đã có đối ứng {b.No} ở đơn vị kia (đã ghi sổ / ghép tay) — xử lý chứng từ đó trước.", 409);
                        await VoucherService.DeleteInTxAsync(conn, tx, k.SourceCompanyId, ctx.UserId(), bt);
                    }
                    await conn.ExecuteAsync("delete from intra_links where id = @bid", new { bid = b.Id }, tx);
                }
                await DeleteDraftTargetAsync();
                var sig = await IntraService.CurrentSignatureAsync(conn, tx, r, k.SourceVoucherId, k.SourceCompanyId);
                await conn.ExecuteAsync("""
                    update intra_links set target_voucher_id = @vid, mode = 'manual', state = 'ok', signature = @sig, reason = @reason, message = null,
                           updated_by = @u, updated_at = now() where id = @id
                    """, new { id, vid, sig, reason, u = ctx.UserId() }, tx);
                detail = $"Ghép tay với {tv.No}: {reason}";
                break;
            }
            case "unlink":
                AtTarget("Bỏ ghép");
                if (k.Mode != "manual") throw new ErpException("Chỉ bỏ ghép được chứng từ ghép tay.", 409);
                await conn.ExecuteAsync("""
                    update intra_links set mode = 'auto', target_voucher_id = null, state = 'error', signature = null, reason = null, updated_by = @u where id = @id
                    """, new { id, u = ctx.UserId() }, tx);
                if (k.TargetVoucherId is long old)
                    await conn.ExecuteAsync("insert into intra_queue(voucher_id, company_id) values (@old, @c) on conflict do nothing", new { old, c = k.TargetCompanyId }, tx);
                await svc.SyncVoucherAsync(conn, tx, k.SourceVoucherId, k.SourceCompanyId, null, k.RelationId, force: true);
                detail = "Bỏ ghép tay";
                break;
            case "accept":
                NeedReason();
                if (k.State == "changed")
                {
                    var sig = await IntraService.CurrentSignatureAsync(conn, tx, r, k.SourceVoucherId, k.SourceCompanyId);
                    await conn.ExecuteAsync("update intra_links set state = 'ok', signature = @sig, message = null, reason = @reason, updated_by = @u, updated_at = now() where id = @id",
                        new { id, sig, reason, u = ctx.UserId() }, tx);
                }
                else if (k.State == "source_deleted")
                    await conn.ExecuteAsync("delete from intra_links where id = @id", new { id }, tx);
                else throw new ErpException("Chỉ xác nhận đã xử lý cho chứng từ gốc đã đổi / đã huỷ.", 409);
                detail = "Xác nhận đã xử lý: " + reason;
                break;
            default:
                throw new ErpException("Thao tác không hợp lệ.");
        }
        await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "intra-" + action, "intra-link", id, $"{k.SourceNo}: {detail}");
        await tx.CommitAsync();
        var now = await conn.QuerySingleOrDefaultAsync("""
            select k.state, k.message, t.voucher_no as target_no, t.status as target_status from intra_links k left join vouchers t on t.id = k.target_voucher_id
            where k.id = @id
            """, new { id });
        return Results.Ok(now);
    }

    // ---------------------------------------------------------------- hỗ trợ

    private sealed record RelationValues(string? Capital, string? Note);

    private static async Task<RelationValues> ValidateRelationAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction tx, int? id, IntraRelationInput i)
    {
        if (!Kinds.ContainsKey(i.Kind ?? "")) throw new ErpException("Loại quan hệ không hợp lệ.");
        if (i.CompanyAId == i.CompanyBId) throw new ErpException("Hai đơn vị của quan hệ phải khác nhau.");
        var cos = (await conn.QueryAsync<(int Id, bool Active)>("select id, is_active from companies where id = any(@ids)",
            new { ids = new[] { i.CompanyAId, i.CompanyBId } }, tx)).ToList();
        if (cos.Count != 2) throw new ErpException("Đơn vị không tồn tại.");
        async Task Partner(int partnerId, int companyId, string label)
        {
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where id = @partnerId and company_id = @companyId)", new { partnerId, companyId }, tx))
                throw new ErpException($"Đối tượng đại diện {label} phải thuộc danh mục đối tượng của đơn vị đó.");
            var used = await conn.ExecuteScalarAsync<string?>("""
                select ca.code || ' – ' || cb.code from intra_relations r join companies ca on ca.id = r.company_a_id join companies cb on cb.id = r.company_b_id
                where @partnerId in (r.partner_a_id, r.partner_b_id) and r.id <> coalesce(@id, 0)
                """, new { partnerId, id }, tx);
            if (used is not null) throw new ErpException($"Đối tượng {label} đã đại diện cho quan hệ {used}.", 409);
        }
        await Partner(i.PartnerAId, i.CompanyAId, "trong sổ đơn vị A");
        await Partner(i.PartnerBId, i.CompanyBId, "trong sổ đơn vị B");
        if (await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from intra_relations where least(company_a_id, company_b_id) = least(@a, @b)
                              and greatest(company_a_id, company_b_id) = greatest(@a, @b) and id <> coalesce(@id, 0))
                """, new { a = i.CompanyAId, b = i.CompanyBId, id }, tx))
            throw new ErpException("Hai đơn vị này đã có quan hệ nội bộ.", 409);
        if (i.FromDate == default) throw new ErpException("Chọn ngày bắt đầu tự lập đối ứng.");
        string? capital = null;
        if (i.Kind == "branch")
        {
            capital = string.IsNullOrWhiteSpace(i.CapitalAccount) ? "3361" : i.CapitalAccount.Trim();
            if (!capital.StartsWith("3361", StringComparison.Ordinal) && !capital.StartsWith("411", StringComparison.Ordinal))
                throw new ErpException("TK ghi vốn kinh doanh được cấp ở đơn vị trực thuộc là 3361 hoặc TK 411 (tuỳ cơ chế phân cấp).");
            var acc = await VoucherService.LoadAccounts(conn, tx, i.CompanyBId);
            if (!acc.TryGetValue(capital, out var info) || !info.IsDetail)
                throw new ErpException($"Đơn vị trực thuộc chưa có TK chi tiết {capital} — thêm ở Hệ thống tài khoản.");
        }
        else if (!string.IsNullOrWhiteSpace(i.CapitalAccount))
            throw new ErpException("TK vốn cấp chỉ dùng cho quan hệ cấp trên – đơn vị trực thuộc.");
        return new RelationValues(capital, string.IsNullOrWhiteSpace(i.Note) ? null : i.Note.Trim());
    }

    /// <summary>Nạp bảng mặc định: chỉ dòng mà bên nguồn có TK đầu đó và bên kia có TK chi tiết đích.</summary>
    private static async Task SeedDefaultsAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction tx, IntraService.Relation r)
    {
        var accs = new Dictionary<string, Dictionary<string, AccountInfo>>
        {
            ["a"] = await VoucherService.LoadAccounts(conn, tx, r.CompanyAId),
            ["b"] = await VoucherService.LoadAccounts(conn, tx, r.CompanyBId),
        };
        bool Ok(MapRow m) => accs[m.Side].Keys.Any(k => k.StartsWith(m.Prefix, StringComparison.Ordinal))
                             && accs[IntraGroup.Other(m.Side)].TryGetValue(m.Target, out var t) && t.IsDetail && t.IsActive;
        foreach (var m in DefaultAccountMap(r.Kind, r.CapitalAccount).Where(Ok))
            await conn.ExecuteAsync("insert into intra_account_map(relation_id, from_side, source_prefix, target_account) values (@id, @Side, @Prefix, @Target) on conflict do nothing",
                new { id = r.Id, m.Side, m.Prefix, m.Target }, tx);
        foreach (var m in DefaultContraMap().Where(Ok))
            await conn.ExecuteAsync("insert into intra_contra_map(relation_id, from_side, source_prefix, source_dir, target_account) values (@id, @Side, @Prefix, @Dir, @Target) on conflict do nothing",
                new { id = r.Id, m.Side, m.Prefix, m.Dir, m.Target }, tx);
    }

    private static async Task<List<MapRow>> ValidateMapAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction tx, IntraService.Relation r,
        List<IntraMapItem>? items, string label)
    {
        var list = new List<MapRow>();
        var accs = new Dictionary<string, Dictionary<string, AccountInfo>>
        {
            ["a"] = await VoucherService.LoadAccounts(conn, tx, r.CompanyAId),
            ["b"] = await VoucherService.LoadAccounts(conn, tx, r.CompanyBId),
        };
        foreach (var m in items ?? [])
        {
            if (m.Side is not ("a" or "b")) throw new ErpException($"{label}: bên không hợp lệ.");
            var p = m.Prefix?.Trim() ?? "";
            var t = m.Target?.Trim() ?? "";
            if (ValidatePrefix(p) is { } e) throw new ErpException($"{label}: '{p}' — {e}");
            var target = IntraGroup.Other(m.Side);
            if (!accs[target].TryGetValue(t, out var info) || !info.IsDetail || !info.IsActive)
                throw new ErpException($"{label}: đơn vị {r.Code(target)} không có TK chi tiết {t}.");
            var dir = string.IsNullOrWhiteSpace(m.Dir) ? "*" : m.Dir.Trim();
            if (!Dirs.Contains(dir)) throw new ErpException($"{label}: vế TK nguồn phải là Nợ, Có hoặc cả hai.");
            if (list.Any(x => x.Side == m.Side && x.Prefix == p && x.Dir == dir))
                throw new ErpException($"{label}: TK {p} của đơn vị {r.Code(m.Side)} khai hai lần.");
            list.Add(new MapRow(m.Side, p, t, dir));
        }
        return list;
    }

    private static async Task AuditBothAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction tx, IntraService.Relation r, int userId, string action, string detail)
    {
        await Audit.WriteAsync(conn, tx, r.CompanyAId, userId, action, "intra-relation", r.Id, detail);
        await Audit.WriteAsync(conn, tx, r.CompanyBId, userId, action, "intra-relation", r.Id, detail);
    }

    private static string Describe(IntraService.Relation r)
        => $"{(r.Kind == "branch" ? "Trực thuộc" : "Tập đoàn")} {r.CompanyACode} ({r.PartnerACode}) – {r.CompanyBCode} ({r.PartnerBCode}), từ {r.FromDate:dd'/'MM'/'yyyy}"
           + (r.CapitalAccount is null ? "" : $", vốn cấp {r.CapitalAccount}") + (r.AutoDraft ? ", tự lập nháp" : ", không tự lập") + (r.IsActive ? "" : ", ngừng dùng");

    private static object ShapeRelation(IntraService.Relation r, int? companyId) => new
    {
        id = r.Id, kind = r.Kind, kind_name = Kinds[r.Kind], company_a_id = r.CompanyAId, company_a_code = r.CompanyACode, company_a_name = r.CompanyAName,
        company_b_id = r.CompanyBId, company_b_code = r.CompanyBCode, company_b_name = r.CompanyBName, partner_a_id = r.PartnerAId, partner_a_code = r.PartnerACode,
        partner_b_id = r.PartnerBId, partner_b_code = r.PartnerBCode, capital_account = r.CapitalAccount, from_date = r.FromDate, auto_draft = r.AutoDraft,
        is_active = r.IsActive, note = r.Note,
        my_side = companyId is int c ? (c == r.CompanyAId ? "a" : "b") : null,
        other_code = companyId is int c2 ? (c2 == r.CompanyAId ? r.CompanyBCode : r.CompanyACode) : null,
        other_name = companyId is int c3 ? (c3 == r.CompanyAId ? r.CompanyBName : r.CompanyAName) : null,
    };

    private static object ShapeRecon(IntraService.ReconData d, int companyId) => new
    {
        relation = ShapeRelation(d.Relation, companyId), from = d.From, as_of = d.AsOf,
        a = d.A.Select(Bal), b = d.B.Select(Bal), a_balance = d.ABalance, b_balance = d.BBalance, diff = d.Diff,
        items = d.Items.Select(i => new
        {
            link_id = i.LinkId, kind = i.Kind, company_id = i.CompanyId, company_code = i.CompanyCode, voucher_id = i.VoucherId, voucher_type = i.VoucherType,
            voucher_no = i.VoucherNo, date = i.Date, amount = i.Amount, state = i.State, state_name = i.StateName, message = i.Message,
            target_voucher_id = i.TargetVoucherId, target_no = i.TargetNo, target_status = i.TargetStatus,
        }),
    };

    private static object Bal(IntraService.SideBalance b) => new { account = b.Account, name = b.Name, opening = b.Opening, debit = b.Debit, credit = b.Credit, balance = b.Balance };

    internal sealed class ReconRow
    {
        public int Id { get; set; }
        public int RelationId { get; set; }
        public DateTime AsOf { get; set; }
        public DateTime From { get; set; }
        public decimal ABalance { get; set; }
        public decimal BBalance { get; set; }
        public decimal Diff { get; set; }
        public string Detail { get; set; } = "{}";
        public int Unresolved { get; set; }
        public DateTime? AConfirmedAt { get; set; }
        public DateTime? BConfirmedAt { get; set; }
        public string? AConfirmedByName { get; set; }
        public string? BConfirmedByName { get; set; }
        public string? ANote { get; set; }
        public string? BNote { get; set; }
    }

    internal static async Task<ReconRow> ReconRowAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction? tx, int id)
        => await conn.QuerySingleOrDefaultAsync<ReconRow>("""
            select x.id, x.relation_id, x.as_of::timestamp as as_of, coalesce((x.detail ->> 'from')::date, make_date(extract(year from x.as_of)::int, 1, 1))::timestamp as "from",
                   x.a_balance, x.b_balance, x.diff, x.detail::text as detail, coalesce((x.detail ->> 'unresolved')::int, 0) as unresolved,
                   x.a_confirmed_at, x.b_confirmed_at, ua.full_name as a_confirmed_by_name, ub.full_name as b_confirmed_by_name, x.a_note, x.b_note
            from intra_recons x left join users ua on ua.id = x.a_confirmed_by left join users ub on ub.id = x.b_confirmed_by where x.id = @id
            """, new { id }, tx) ?? throw new ErpException("Không tìm thấy biên bản đối chiếu.", 404);
}
