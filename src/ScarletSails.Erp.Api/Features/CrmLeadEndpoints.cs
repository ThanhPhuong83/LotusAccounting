using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record LeadAssignInput(List<int> Ids, int OwnerId);

/// <summary>
/// CRM — khách tiềm năng (225): tiếp nhận, phân bổ người phụ trách, phát hiện trùng (điện thoại / email / MST với lead khác, khách hàng, người liên hệ —
/// cảnh báo, không chặn), chăm sóc, loại (lý do) hoặc chuyển thành khách hàng (+ người liên hệ, + cơ hội). Xem: crm.view; thao tác: crm.edit.
/// </summary>
public static class CrmLeadEndpoints
{
    public sealed record Duplicate(string Kind, int Id, string? Code, string Name, string Match, int? PartnerId);

    /// <summary>Bản ghi có thể trùng: so 9 chữ số cuối điện thoại (gộp 0… / +84…), email không phân biệt hoa thường, MST.</summary>
    public static async Task<List<Duplicate>> DuplicatesAsync(NpgsqlConnection conn, int companyId, string? phone, string? email, string? tax, int? excludeLeadId,
        NpgsqlTransaction? tx = null)
    {
        var tail = CrmRules.PhoneTail(phone);
        var mail = string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();
        var mst = string.IsNullOrWhiteSpace(tax) ? null : tax.Trim();
        if (tail is null && mail is null && mst is null) return [];
        const string P = "(@tail::text is not null and length(regexp_replace(coalesce({0}, ''), '\\D', '', 'g')) >= 8 and right(regexp_replace({0}, '\\D', '', 'g'), length(@tail)) = @tail)";
        string Ph(string col) => string.Format(P, col);
        var rows = await conn.QueryAsync<Duplicate>($"""
            select 'lead' as "Kind", l.id as "Id", l.code as "Code", coalesce(l.company_name, l.full_name) || coalesce(' — ' || l.full_name, '') as "Name",
                   case when {Ph("l.phone")} then 'điện thoại' when lower(l.email) = @mail then 'email' else 'MST' end as "Match", l.converted_partner_id as "PartnerId"
            from crm_leads l where l.company_id = @companyId and l.id is distinct from @excludeLeadId
              and ({Ph("l.phone")} or lower(l.email) = @mail or l.tax_code = @mst)
            union all
            select 'partner', p.id, p.code, p.name, case when {Ph("p.phone")} then 'điện thoại' when lower(p.email) = @mail then 'email' else 'MST' end, p.id
            from partners p where p.company_id = @companyId and ({Ph("p.phone")} or lower(p.email) = @mail or p.tax_code = @mst)
            union all
            select 'contact', c.id, p.code, c.full_name || ' (' || p.name || ')',
                   case when {Ph("c.phone")} or {Ph("c.mobile")} then 'điện thoại' else 'email' end, c.partner_id
            from crm_contacts c join partners p on p.id = c.partner_id
            where c.company_id = @companyId and ({Ph("c.phone")} or {Ph("c.mobile")} or lower(c.email) = @mail)
            limit 50
            """, new { companyId, tail, mail, mst, excludeLeadId }, tx);
        return rows.ToList();
    }

    private const string ListSql = """
        select l.id, l.code, l.full_name, l.title, l.company_name, l.tax_code, l.phone, l.email, l.address, l.source, l.interest, l.expected_value, l.status,
               l.owner_id, u.full_name as owner_name, l.disqualify_reason, l.note, l.created_at, l.updated_at, l.converted_at,
               l.converted_partner_id, p.code as converted_partner_code, l.converted_opportunity_id, o.code as converted_opportunity_code,
               (select min(a.due_at) from crm_activities a where a.lead_id = l.id and not a.done) as next_activity,
               (select count(*) from crm_activities a where a.lead_id = l.id and not a.done and a.due_at < now())::int as overdue
        from crm_leads l left join users u on u.id = l.owner_id left join partners p on p.id = l.converted_partner_id
        left join crm_opportunities o on o.id = l.converted_opportunity_id
        """;

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/crm/leads").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db, string? status, int? ownerId, string? source, string? q) =>
        {
            await using var conn = await db.OpenAsync();
            var vis = await CrmScope.VisibleAsync(conn, ctx);
            var rows = await conn.QueryAsync($"""
                {ListSql}
                where l.company_id = @companyId and (@status::text is null or l.status = @status or (@status = 'open' and l.status in ('new', 'contacted', 'qualified')))
                  and (@ownerId::int is null or l.owner_id = @ownerId) and (@source::text is null or l.source = @source) and (@vis::int[] is null or l.owner_id = any(@vis) or (l.owner_id is null and l.created_by = @me))
                  and (@q::text is null or l.code ilike '%' || @q || '%' or coalesce(l.full_name, '') ilike '%' || @q || '%' or coalesce(l.company_name, '') ilike '%' || @q || '%'
                       or coalesce(l.email, '') ilike '%' || @q || '%' or (regexp_replace(@q, '\D', '', 'g') <> '' and regexp_replace(coalesce(l.phone, ''), '\D', '', 'g') like '%' || regexp_replace(@q, '\D', '', 'g') || '%'))
                order by l.id desc limit 5000
                """, new { companyId = ctx.CompanyId(), status = string.IsNullOrWhiteSpace(status) ? null : status, ownerId, source, q = string.IsNullOrWhiteSpace(q) ? null : q.Trim(),
                    vis, me = ctx.UserId() });
            return Results.Ok(new { rows, statuses = CrmRules.LeadStatuses.Select(x => new { code = x.Key, label = x.Value }) });
        }).RequirePerm(Perm.CrmView);

        g.MapGet("/next-code", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(new { code = await CrmEndpoints.NextCode(conn, null, ctx.CompanyId(), "LD", "crm_leads") });
        }).RequirePerm(Perm.CrmView);

        // Kiểm trùng trước khi lưu (màn nhập gọi khi rời ô điện thoại / email / MST).
        g.MapGet("/duplicates", async (HttpContext ctx, Db db, string? phone, string? email, string? tax_code, int? exclude_id) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await DuplicatesAsync(conn, ctx.CompanyId(), phone, email, tax_code, exclude_id));
        }).RequirePerm(Perm.CrmView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await CrmScope.EnsureLeadAsync(conn, ctx, id);
            var l = await conn.QuerySingleOrDefaultAsync($"{ListSql} where l.id = @id and l.company_id = @companyId", new { id, companyId = ctx.CompanyId() })
                ?? throw new ErpException("Không tìm thấy khách tiềm năng.", 404);
            var acts = await conn.QueryAsync("""
                select a.id, a.kind, a.subject, a.due_at, a.done, a.note, a.created_at, u.full_name as user_name
                from crm_activities a left join users u on u.id = a.user_id where a.lead_id = @id order by coalesce(a.due_at, a.created_at) desc
                """, new { id });
            var dups = await DuplicatesAsync(conn, ctx.CompanyId(), (string?)l.phone, (string?)l.email, (string?)l.tax_code, id);
            return Results.Ok(new { lead = l, activities = acts, duplicates = dups });
        }).RequirePerm(Perm.CrmView);

        g.MapPost("", async (HttpContext ctx, Db db, LeadInput input) => Results.Ok(await SaveAsync(ctx, db, null, input))).RequirePerm(Perm.CrmEdit);
        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, LeadInput input) => Results.Ok(await SaveAsync(ctx, db, id, input))).RequirePerm(Perm.CrmEdit);

        g.MapPost("/{id:int}/status", async (HttpContext ctx, Db db, int id, LeadStatusInput input) =>
        {
            await using var conn = await db.OpenAsync();
            await CrmScope.EnsureLeadAsync(conn, ctx, id);
            var from = await conn.ExecuteScalarAsync<string?>("select status from crm_leads where id = @id and company_id = @companyId", new { id, companyId = ctx.CompanyId() })
                ?? throw new ErpException("Không tìm thấy khách tiềm năng.", 404);
            if (CrmRules.CheckLeadStatus(from, input.Status, input.Reason) is { } err) throw new ErpException(err);
            await conn.ExecuteAsync("""
                update crm_leads set status = @Status, disqualify_reason = case when @Status = 'disqualified' then @reason end, updated_at = now() where id = @id
                """, new { input.Status, reason = input.Reason?.Trim(), id });
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "status", "crm_leads", id, $"{from} → {input.Status}");
            return Results.Ok();
        }).RequirePerm(Perm.CrmEdit);

        // Phân bổ hàng loạt cho một người phụ trách.
        g.MapPost("/assign", async (HttpContext ctx, Db db, LeadAssignInput input) =>
        {
            if (input.Ids is not { Count: > 0 and <= 1000 }) throw new ErpException("Chọn 1–1000 khách tiềm năng.");
            await using var conn = await db.OpenAsync();
            if (!await CrmEndpoints.UserInCompany(conn, null, input.OwnerId, ctx.CompanyId()))
                throw new ErpException("Người phụ trách phải là người dùng đang hoạt động, được vào đơn vị này.");
            await CrmScope.EnsureAssignableAsync(conn, ctx, input.OwnerId);
            var vis = await CrmScope.VisibleAsync(conn, ctx);
            // Chỉ phân bổ lead trong phạm vi của người phân bổ.
            var n = await conn.ExecuteAsync("""
                update crm_leads l set owner_id = @OwnerId, updated_at = now() where l.company_id = @companyId and l.id = any(@ids) and l.status <> 'converted'
                  and (@vis::int[] is null or l.owner_id = any(@vis) or (l.owner_id is null and l.created_by = @me))
                """, new { input.OwnerId, companyId = ctx.CompanyId(), ids = input.Ids.Distinct().ToArray(), vis, me = ctx.UserId() });
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "assign", "crm_leads", null, $"{n} khách tiềm năng → người dùng #{input.OwnerId}");
            return Results.Ok(new { assigned = n });
        }).RequirePerm(Perm.CrmEdit);

        g.MapPost("/{id:int}/convert", async (HttpContext ctx, Db db, int id, LeadConvertInput input) => Results.Ok(await ConvertAsync(ctx, db, id, input)))
            .RequirePerm(Perm.CrmEdit);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await CrmScope.EnsureLeadAsync(conn, ctx, id);
            var code = await conn.ExecuteScalarAsync<string?>("delete from crm_leads where id = @id and company_id = @companyId and status <> 'converted' returning code",
                new { id, companyId = ctx.CompanyId() }) ?? throw new ErpException("Không xoá được: không tìm thấy hoặc khách tiềm năng đã chuyển thành khách hàng.", 409);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "delete", "crm_leads", id, code);
            return Results.Ok();
        }).RequirePerm(Perm.CrmEdit);
    }

    private static async Task<object> SaveAsync(HttpContext ctx, Db db, int? id, LeadInput input)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var (rid, dups) = await SaveInTxAsync(conn, tx, CrmActor.Of(ctx), id, input);
        await tx.CommitAsync();
        return new { id = rid, duplicates = dups };
    }

    /// <summary>Lưu khách tiềm năng trong giao dịch của người gọi (màn CRM và trợ lý AI). Trả id + bản ghi có thể trùng (cảnh báo, không chặn).</summary>
    public static async Task<(int Id, List<Duplicate> Duplicates)> SaveInTxAsync(NpgsqlConnection conn, NpgsqlTransaction tx, CrmActor actor, int? id, LeadInput input)
    {
        var companyId = actor.CompanyId;
        var i = CrmRules.ValidateLead(input);
        if (i.OwnerId is int uid && !await CrmEndpoints.UserInCompany(conn, tx, uid, companyId))
            throw new ErpException("Người phụ trách phải là người dùng đang hoạt động, được vào đơn vị này.");
        if (id is int lid) await CrmScope.EnsureLeadAsync(conn, actor, lid, tx);
        await CrmScope.EnsureAssignableAsync(conn, actor, i.OwnerId, tx);
        var p = new
        {
            id, companyId, i.FullName, i.Title, i.CompanyName, i.TaxCode, i.Phone, i.Email, i.Address, i.Source, i.Interest, i.ExpectedValue,
            owner = i.OwnerId ?? actor.UserId, i.Note, by = actor.UserId, code = i.Code,
        };
        if (id is null)
        {
            var code = i.Code ?? await CrmEndpoints.NextCode(conn, tx, companyId, "LD", "crm_leads");
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from crm_leads where company_id = @companyId and code = @code)", new { companyId, code }, tx))
                throw new ErpException($"Mã {code} đã có.", 409);
            id = await conn.ExecuteScalarAsync<int>("""
                insert into crm_leads(company_id, code, full_name, title, company_name, tax_code, phone, email, address, source, interest, expected_value, owner_id, note, created_by)
                values (@companyId, @code, @FullName, @Title, @CompanyName, @TaxCode, @Phone, @Email, @Address, @Source, @Interest, @ExpectedValue, @owner, @Note, @by) returning id
                """, new { p.companyId, code, p.FullName, p.Title, p.CompanyName, p.TaxCode, p.Phone, p.Email, p.Address, p.Source, p.Interest, p.ExpectedValue, p.owner, p.Note, p.by }, tx);
        }
        else
        {
            var st = await conn.ExecuteScalarAsync<string?>("select status from crm_leads where id = @id and company_id = @companyId for update", new { id, companyId }, tx)
                ?? throw new ErpException("Không tìm thấy khách tiềm năng.", 404);
            if (st == "converted") throw new ErpException("Khách tiềm năng đã chuyển thành khách hàng — sửa ở khách hàng / cơ hội.");
            await conn.ExecuteAsync("""
                update crm_leads set full_name = @FullName, title = @Title, company_name = @CompanyName, tax_code = @TaxCode, phone = @Phone, email = @Email, address = @Address,
                    source = @Source, interest = @Interest, expected_value = @ExpectedValue, owner_id = @owner, note = @Note, updated_at = now()
                where id = @id
                """, p, tx);
        }
        await Audit.WriteAsync(conn, tx, companyId, actor.UserId, "save", "crm_leads", id, i.CompanyName ?? i.FullName);
        return (id.Value, await DuplicatesAsync(conn, companyId, i.Phone, i.Email, i.TaxCode, id, tx));
    }

    private sealed record LeadRow(int Id, string Code, string? FullName, string? Title, string? CompanyName, string? TaxCode, string? Phone, string? Email,
        string? Address, string? Source, decimal? ExpectedValue, string Status, int? OwnerId);

    /// <summary>
    /// Chuyển lead: khách có sẵn hoặc tạo khách mới (mã KHnnn; MST đã có ở khách khác → chọn khách đó), người liên hệ (người chính nếu khách chưa có),
    /// cơ hội (tuỳ chọn, nguồn = nguồn lead); hoạt động của lead gắn sang khách / người liên hệ / cơ hội. Một giao dịch.
    /// </summary>
    private static async Task<object> ConvertAsync(HttpContext ctx, Db db, int id, LeadConvertInput input)
    {
        await using var conn = await db.OpenAsync();
        await CrmScope.EnsureLeadAsync(conn, ctx, id);
        await using var tx = await conn.BeginTransactionAsync();
        var c = await ConvertInTxAsync(conn, tx, CrmActor.Of(ctx), id, input);
        await tx.CommitAsync();
        return new { partner_id = c.PartnerId, partner_code = c.PartnerCode, contact_id = c.ContactId, opportunity_id = c.OpportunityId, opportunity_code = c.OpportunityCode };
    }

    /// <summary>Kết quả chuyển khách tiềm năng (238).</summary>
    public sealed record ConvertResult(int PartnerId, string PartnerCode, bool NewPartner, int? ContactId, int? OpportunityId, string? OpportunityCode, string? OpportunityName,
        string? Stage);

    /// <summary>Chuyển khách tiềm năng trong giao dịch có sẵn — màn khách tiềm năng và trợ lý AI (chạy thử rồi huỷ / duyệt) dùng chung. Phạm vi CRM theo người thao tác.</summary>
    public static async Task<ConvertResult> ConvertInTxAsync(NpgsqlConnection conn, NpgsqlTransaction tx, CrmActor actor, int id, LeadConvertInput input)
    {
        var companyId = actor.CompanyId;
        await CrmScope.EnsureLeadAsync(conn, actor, id, tx);
        var l = await conn.QuerySingleOrDefaultAsync<LeadRow>("""
            select id as "Id", code as "Code", full_name as "FullName", title as "Title", company_name as "CompanyName", tax_code as "TaxCode", phone as "Phone",
                   email as "Email", address as "Address", source as "Source", expected_value as "ExpectedValue", status as "Status", owner_id as "OwnerId"
            from crm_leads where id = @id and company_id = @companyId for update
            """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy khách tiềm năng.", 404);
        if (l.Status == "converted") throw new ErpException("Khách tiềm năng đã chuyển thành khách hàng.", 409);
        if (l.Status == "disqualified") throw new ErpException("Khách tiềm năng đang bị loại — mở lại trước khi chuyển.");
        if (input.CreateOpportunity && input.ExpectedValue is < 0) throw new ErpException("Giá trị dự kiến không được âm.");

        int partnerId;
        string partnerCode;
        if (input.PartnerId is int pid)
        {
            partnerCode = await conn.ExecuteScalarAsync<string?>("select code from partners where id = @pid and company_id = @companyId", new { pid, companyId }, tx)
                ?? throw new ErpException("Khách hàng không thuộc đơn vị đang làm việc.");
            partnerId = pid;
        }
        else
        {
            if (l.TaxCode is not null && await conn.ExecuteScalarAsync<string?>("select code || ' — ' || name from partners where company_id = @companyId and tax_code = @TaxCode limit 1",
                    new { companyId, l.TaxCode }, tx) is { } same)
                throw new ErpException($"MST {l.TaxCode} đã có ở khách {same} — chọn khách đó thay vì tạo khách mới.", 409);
            partnerCode = await CrmEndpoints.NextPartnerCode(conn, tx, companyId);
            partnerId = await conn.ExecuteScalarAsync<int>("""
                insert into partners(company_id, code, name, tax_code, address, phone, email, contact_person, is_customer, is_active)
                values (@companyId, @partnerCode, @name, @TaxCode, @Address, @Phone, @Email, @FullName, true, true) returning id
                """, new { companyId, partnerCode, name = l.CompanyName ?? l.FullName, l.TaxCode, l.Address, l.Phone, l.Email, l.FullName }, tx);
            await Audit.WriteAsync(conn, tx, companyId, actor.UserId, "create", "partners", partnerId, $"từ khách tiềm năng {l.Code}");
        }

        int? contactId = null;
        if (input.CreateContact && l.FullName is not null)
        {
            var hasPrimary = await conn.ExecuteScalarAsync<bool>("select exists(select 1 from crm_contacts where partner_id = @partnerId and is_primary)", new { partnerId }, tx);
            contactId = await conn.ExecuteScalarAsync<int>("""
                insert into crm_contacts(company_id, partner_id, full_name, title, phone, email, is_primary, created_by)
                values (@companyId, @partnerId, @FullName, @Title, @Phone, @Email, @primary, @by) returning id
                """, new { companyId, partnerId, l.FullName, l.Title, l.Phone, l.Email, primary = !hasPrimary, by = actor.UserId }, tx);
        }

        int? oppId = null;
        string? oppCode = null, oppName = null, stageName = null;
        if (input.CreateOpportunity)
        {
            var name = string.IsNullOrWhiteSpace(input.OpportunityName) ? $"Cơ hội từ {l.Code} — {l.CompanyName ?? l.FullName}" : input.OpportunityName.Trim();
            if (name.Length > 250) throw new ErpException("Tên cơ hội tối đa 250 ký tự.");
            oppCode = await CrmEndpoints.NextCode(conn, tx, companyId);
            var pipe = await CrmPipelineEndpoints.EnsureDefaultAsync(conn, tx, companyId);
            var first = await CrmPipelineEndpoints.FirstOpenAsync(conn, tx, pipe);
            oppName = name;
            stageName = first.Name;
            oppId = await conn.ExecuteScalarAsync<int>("""
                insert into crm_opportunities(company_id, code, name, partner_id, contact_id, source, stage, expected_value, probability, expected_close, owner_id,
                    created_by, lead_id, pipeline_id)
                values (@companyId, @oppCode, @name, @partnerId, @contactId, @Source, @stage, @value, @prob, @close, @owner, @by, @id, @pipe) returning id
                """, new { companyId, oppCode, name, partnerId, contactId, l.Source, stage = first.Code, prob = first.Probability, pipe,
                value = input.ExpectedValue ?? l.ExpectedValue ?? 0, close = input.ExpectedClose?.Date,
                owner = l.OwnerId ?? actor.UserId, by = actor.UserId, id }, tx);
        }

        // Lịch sử chăm sóc của lead đi theo khách / người liên hệ / cơ hội.
        await conn.ExecuteAsync("""
            update crm_activities set partner_id = @partnerId, contact_id = coalesce(contact_id, @contactId), opportunity_id = coalesce(opportunity_id, @oppId) where lead_id = @id
            """, new { partnerId, contactId, oppId, id }, tx);
        await conn.ExecuteAsync("""
            update crm_leads set status = 'converted', converted_partner_id = @partnerId, converted_contact_id = @contactId, converted_opportunity_id = @oppId,
                converted_at = now(), updated_at = now() where id = @id
            """, new { partnerId, contactId, oppId, id }, tx);
        await Audit.WriteAsync(conn, tx, companyId, actor.UserId, "convert", "crm_leads", id, $"→ khách {partnerCode}" + (oppCode is null ? "" : $", cơ hội {oppCode}"));
        return new ConvertResult(partnerId, partnerCode, input.PartnerId is null, contactId, oppId, oppCode, oppName, stageName);
    }
}
