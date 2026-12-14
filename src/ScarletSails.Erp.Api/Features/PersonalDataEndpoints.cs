using System.Text;
using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record PdpSettingsInput(string? ControllerName, string? DpoName, string? DpoEmail, string? DpoPhone, int? ResponseDays, string? Notes);
public sealed record PdpRequestInput(string? SubjectType, int? PartnerId, string? SubjectName, string? Contact, string? Kind, string? Detail, DateTime? ReceivedOn);
public sealed record PdpRequestUpdate(string? Status, string? Result);
public sealed record PdpAnonymizeInput(string[]? Fields, int? RequestId);

/// <summary>Bảo vệ dữ liệu cá nhân (211): cấu hình, sổ yêu cầu của chủ thể, tra / xuất dữ liệu của đối tượng, ẩn danh trường liên hệ — quản trị.</summary>
public static class PersonalDataEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/pdp").RequireAuthorization().CompanyScope().RequirePerm(Perm.SysAdmin);

        g.MapGet("/meta", () => Results.Ok(new { kinds = PdpRules.Kinds, statuses = PdpRules.Statuses, fields = PdpRules.Fields }));

        g.MapGet("/settings", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await conn.QuerySingleOrDefaultAsync("""
                select controller_name, dpo_name, dpo_email, dpo_phone, response_days, notes, updated_at from pdp_settings where company_id = @companyId
                """, new { companyId = ctx.CompanyId() });
            var company = await conn.ExecuteScalarAsync<string>("select name from companies where id = @companyId", new { companyId = ctx.CompanyId() });
            return Results.Ok(new { settings = s, company });
        });

        g.MapPut("/settings", async (HttpContext ctx, Db db, PdpSettingsInput i) =>
        {
            if (i.ResponseDays is < 1 or > 365) throw new ErpException("Số ngày trả lời yêu cầu từ 1 đến 365 (để trống nếu chưa đặt).");
            if (!string.IsNullOrWhiteSpace(i.DpoEmail) && !System.Net.Mail.MailAddress.TryCreate(i.DpoEmail.Trim(), out _)) throw new ErpException("Email người phụ trách không hợp lệ.");
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                insert into pdp_settings(company_id, controller_name, dpo_name, dpo_email, dpo_phone, response_days, notes)
                values (@companyId, @controller, @dpo, @email, @phone, @ResponseDays, @notes)
                on conflict (company_id) do update set controller_name = excluded.controller_name, dpo_name = excluded.dpo_name, dpo_email = excluded.dpo_email,
                    dpo_phone = excluded.dpo_phone, response_days = excluded.response_days, notes = excluded.notes, updated_at = now()
                """, new
            {
                companyId = ctx.CompanyId(), controller = Cut(i.ControllerName, 200), dpo = Cut(i.DpoName, 150), email = Cut(i.DpoEmail, 200), phone = Cut(i.DpoPhone, 40),
                i.ResponseDays, notes = Cut(i.Notes, 4000),
            });
            return Results.Ok(new { ok = true });
        });

        g.MapGet("/requests", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select r.id, r.subject_type, r.partner_id, p.code as partner_code, r.subject_name, r.contact, r.kind, r.detail, r.received_on, r.due_on, r.status, r.result,
                       hu.full_name as handled_by_name, cu.full_name as created_by_name, r.created_at, r.closed_at,
                       (r.status in ('new', 'in_progress') and r.due_on < (now() at time zone 'Asia/Ho_Chi_Minh')::date) as overdue
                from pdp_requests r left join partners p on p.id = r.partner_id left join users hu on hu.id = r.handled_by left join users cu on cu.id = r.created_by
                where r.company_id = @companyId order by (r.status in ('new', 'in_progress')) desc, r.due_on nulls last, r.id desc limit 2000
                """, new { companyId = ctx.CompanyId() }));
        });

        g.MapPost("/requests", async (HttpContext ctx, Db db, PdpRequestInput i) =>
        {
            var today = TodoDigest.VnNow(DateTime.UtcNow).Date;
            var errors = PdpRules.ValidateRequest(i.SubjectType, i.PartnerId, i.SubjectName, i.Kind, i.ReceivedOn, today);
            if (errors.Count > 0) throw new ErpException(string.Join(" ", errors));
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var name = i.SubjectName?.Trim();
            if (i.SubjectType == "partner")
                name = await conn.ExecuteScalarAsync<string?>("select name from partners where id = @PartnerId and company_id = @companyId", new { i.PartnerId, companyId })
                       ?? throw new ErpException("Không tìm thấy đối tượng.");
            var days = await conn.ExecuteScalarAsync<int?>("select response_days from pdp_settings where company_id = @companyId", new { companyId });
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into pdp_requests(company_id, subject_type, partner_id, subject_name, contact, kind, detail, received_on, due_on, created_by)
                values (@companyId, @SubjectType, @partnerId, @name, @contact, @Kind, @detail, @ReceivedOn, @due, @userId) returning id
                """, new
            {
                companyId, i.SubjectType, partnerId = i.SubjectType == "partner" ? i.PartnerId : null, name = name!.Length > 200 ? name[..200] : name, contact = Cut(i.Contact, 200),
                i.Kind, detail = Cut(i.Detail, 4000), ReceivedOn = i.ReceivedOn!.Value.Date, due = PdpRules.DueOn(i.ReceivedOn.Value, days), userId = ctx.UserId(),
            });
            return Results.Ok(new { id, due_on = PdpRules.DueOn(i.ReceivedOn.Value, days) });
        });

        g.MapPut("/requests/{id:int}", async (HttpContext ctx, Db db, int id, PdpRequestUpdate u) =>
        {
            if (u.Status is null || !PdpRules.Statuses.ContainsKey(u.Status)) throw new ErpException("Trạng thái không có.");
            if (u.Status is "done" or "rejected" && string.IsNullOrWhiteSpace(u.Result)) throw new ErpException("Ghi kết quả / lý do khi đóng yêu cầu.");
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("""
                update pdp_requests set status = @Status, result = @result, handled_by = @userId,
                       closed_at = case when @Status in ('done', 'rejected') then coalesce(closed_at, now()) else null end
                where id = @id and company_id = @companyId
                """, new { id, companyId = ctx.CompanyId(), u.Status, result = Cut(u.Result, 4000), userId = ctx.UserId() });
            if (n == 0) throw new ErpException("Không tìm thấy yêu cầu.", 404);
            return Results.Ok(new { ok = true });
        });

        // Dữ liệu của đối tượng nằm ở đâu: số dòng theo từng bảng có cột partner_id.
        g.MapGet("/subjects/partner/{id:int}/map", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var p = await PartnerAsync(conn, ctx.CompanyId(), id);
            return Results.Ok(new { partner = p, tables = await MapAsync(conn, id) });
        });

        // Xuất dữ liệu của đối tượng (JSON): bản ghi danh mục, số dòng theo bảng, danh sách chứng từ (tối đa 5.000), hoạt động CRM, tin nhắn đã gửi.
        g.MapGet("/subjects/partner/{id:int}/export", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var p = await PartnerAsync(conn, companyId, id);
            var vouchers = await conn.QueryAsync("""
                select voucher_type, voucher_no, voucher_date, description, total_amount_vnd, status from vouchers where partner_id = @id and company_id = @companyId
                order by voucher_date, id limit 5000
                """, new { id, companyId });
            var crm = await conn.QueryAsync("select * from crm_activities where partner_id = @id order by id limit 5000", new { id });
            var contacts = await conn.QueryAsync("select * from crm_contacts where partner_id = @id order by id", new { id });
            var cases = await conn.QueryAsync("select * from crm_cases where partner_id = @id order by id", new { id });
            var sms = await conn.QueryAsync("select kind, to_phone, body, status, at from sms_log where partner_id = @id order by id limit 5000", new { id });
            // Đồng ý / từ chối nhận quảng cáo (232) của khách và người liên hệ của khách, kèm lịch sử.
            var consents = await conn.QueryAsync("""
                select c.channel, c.address, c.status, c.method, c.evidence, c.updated_at,
                       (select json_agg(json_build_object('status', e.status, 'method', e.method, 'source', e.source, 'at', e.at) order by e.id) from crm_consent_events e
                        where e.company_id = c.company_id and e.channel = c.channel and e.address = c.address) as history
                from crm_consents c where c.company_id = @companyId
                  and (c.partner_id = @id or c.contact_id in (select ct.id from crm_contacts ct where ct.partner_id = @id)) order by c.id
                """, new { id, companyId });
            var doc = new
            {
                generated_at = DateTime.UtcNow, company_id = companyId, partner = p, tables = await MapAsync(conn, id), vouchers, crm_activities = crm, crm_contacts = contacts, crm_cases = cases, crm_consents = consents, sms,
            };
            var json = JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "export", "pdp_subject", id, $"xuất dữ liệu cá nhân của đối tượng {p.Code}");
            return Results.File(Encoding.UTF8.GetBytes(json), "application/json", $"du-lieu-ca-nhan-{p.Code}.json");
        });

        // Ẩn danh trường liên hệ / định danh của đối tượng (tên, mã số thuế, chứng từ đã lập giữ nguyên). Ghi kết quả vào yêu cầu nếu có.
        g.MapPost("/subjects/partner/{id:int}/anonymize", async (HttpContext ctx, Db db, int id, PdpAnonymizeInput i) =>
        {
            var fields = (i.Fields ?? []).Distinct().ToArray();
            var errors = PdpRules.ValidateFields(fields);
            if (errors.Count > 0) throw new ErpException(string.Join(" ", errors));
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var p = await PartnerAsync(conn, companyId, id);
            await using var tx = await conn.BeginTransactionAsync();
            // Tên cột từ danh sách cố định PdpRules.Fields.
            await conn.ExecuteAsync($"update partners set {string.Join(", ", fields.Select(f => $"{f} = null"))} where id = @id and company_id = @companyId",
                new { id, companyId }, tx);
            var note = $"Ẩn danh {string.Join(", ", fields.Select(f => PdpRules.Fields[f]))} của đối tượng {p.Code} ngày {TodoDigest.VnNow(DateTime.UtcNow):dd'/'MM'/'yyyy}.";
            if (i.RequestId is int rid)
            {
                var n = await conn.ExecuteAsync("""
                    update pdp_requests set result = concat_ws(E'\n', nullif(result, ''), @note), handled_by = @userId where id = @rid and company_id = @companyId and partner_id = @id
                    """, new { rid, companyId, id, note, userId = ctx.UserId() }, tx);
                if (n == 0) throw new ErpException("Yêu cầu không thuộc đối tượng này.");
            }
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "anonymize", "pdp_subject", id, note);
            await tx.CommitAsync();
            return Results.Ok(new { ok = true, note });
        });
    }

    public sealed class PartnerRow
    {
        public int Id { get; set; }
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public string? TaxCode { get; set; }
        public string? Address { get; set; }
        public string? Phone { get; set; }
        public string? Email { get; set; }
        public string? ContactPerson { get; set; }
        public string? IdCardNo { get; set; }
        public string? BankAccountNo { get; set; }
        public string? BankName { get; set; }
        public string? Note { get; set; }
        public bool IsCustomer { get; set; }
        public bool IsSupplier { get; set; }
        public bool IsEmployee { get; set; }
    }

    private static async Task<PartnerRow> PartnerAsync(Npgsql.NpgsqlConnection conn, int companyId, int id)
        => await conn.QuerySingleOrDefaultAsync<PartnerRow>("""
            select id, code, name, tax_code, address, phone, email, contact_person, id_card_no, bank_account_no, bank_name, note, is_customer, is_supplier, is_employee
            from partners where id = @id and company_id = @companyId
            """, new { id, companyId }) ?? throw new ErpException("Không tìm thấy đối tượng.", 404);

    private static async Task<List<object>> MapAsync(Npgsql.NpgsqlConnection conn, int id)
    {
        var tables = await conn.QueryAsync<string>("""
            select c.table_name from information_schema.columns c join information_schema.tables t on t.table_name = c.table_name and t.table_schema = c.table_schema
            where c.table_schema = 'public' and c.column_name = 'partner_id' and t.table_type = 'BASE TABLE' order by 1
            """);
        var list = new List<object>();
        foreach (var t in tables)
        {
            var n = await conn.ExecuteScalarAsync<long>($"select count(*) from \"{t.Replace("\"", "")}\" where partner_id = @id", new { id });
            if (n > 0) list.Add(new { table = t, label = ChangeLogRules.TableLabel(t), rows = n });
        }
        return list;
    }

    private static string? Cut(string? s, int n) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length <= n ? s.Trim() : s.Trim()[..n];
}
