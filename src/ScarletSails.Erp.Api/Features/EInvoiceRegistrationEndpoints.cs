using System.Data;
using System.Text;
using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record EInvoiceRegistrationInput(string Kind, DateTime RegDate, bool WithCode, bool WithoutCode, bool CashRegister, string? SendMethod,
    string? DataMode, List<string>? InvoiceTypes, string? ContactName, string? ContactAddress, string? ContactEmail, string? ContactPhone, string? Place,
    string? Signer, List<EInvoiceCertificate>? Certificates, string? Note);
public sealed record EInvoiceRegistrationStep(DateTime? Date, string? Reference, string? Reason);

/// <summary>
/// Tờ khai đăng ký / thay đổi thông tin sử dụng hoá đơn điện tử 01/ĐKTĐ-HĐĐT (131): lập (điền sẵn từ thông tin đơn vị, ký hiệu, tờ khai trước), tải XML,
/// ghi nhận đã gửi (ngày, mã giao dịch) và kết quả của cơ quan thuế (chấp nhận — số thông báo, hoặc không chấp nhận — lý do); cảnh báo lệch với ký hiệu đang dùng.
/// </summary>
public static class EInvoiceRegistrationEndpoints
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private sealed record Row(int Id, string Kind, DateTime RegDate, string Status, bool WithCode, bool WithoutCode, bool CashRegister, string? SendMethod,
        string? DataMode, string TypesCsv, string? ContactName, string? ContactAddress, string? ContactEmail, string? ContactPhone, string? Place,
        string? Signer, string Certificates, DateTime? SentDate, string? TransactionNo, DateTime? AcceptedDate, string? NoticeNo, string? RejectReason,
        string? Note, string CompanyName, string? TaxCode, string? TaxOfficeCode, string? TaxOfficeName)
    {
        public string[] InvoiceTypes => TypesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries);
    }

    private const string RowSql = """
        select r.id as "Id", r.kind as "Kind", r.reg_date::timestamp as "RegDate", r.status as "Status", r.with_code as "WithCode", r.without_code as "WithoutCode",
               r.cash_register as "CashRegister", r.send_method as "SendMethod", r.data_mode as "DataMode", array_to_string(r.invoice_types, ',') as "TypesCsv",
               r.contact_name as "ContactName", r.contact_address as "ContactAddress", r.contact_email as "ContactEmail", r.contact_phone as "ContactPhone",
               r.place as "Place", r.signer as "Signer", r.certificates::text as "Certificates", r.sent_date::timestamp as "SentDate",
               r.transaction_no as "TransactionNo", r.accepted_date::timestamp as "AcceptedDate", r.notice_no as "NoticeNo", r.reject_reason as "RejectReason",
               r.note as "Note", c.name as "CompanyName", c.tax_code as "TaxCode", c.tax_office_code as "TaxOfficeCode", c.tax_office_name as "TaxOfficeName"
        from einvoice_registrations r join companies c on c.id = r.company_id
        """;

    private static EInvoiceRegistrationDoc Doc(Row r) => new(r.Kind, r.RegDate, r.CompanyName, r.TaxCode, r.TaxOfficeCode, r.TaxOfficeName,
        r.ContactName, r.ContactAddress, r.ContactEmail, r.ContactPhone, r.Place, r.Signer, r.WithCode, r.WithoutCode, r.CashRegister, r.SendMethod, r.DataMode,
        r.InvoiceTypes, JsonSerializer.Deserialize<List<EInvoiceCertificate>>(r.Certificates, Json) ?? []);

    private static async Task<Row> LoadAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int id, bool forUpdate = false)
        => await conn.QuerySingleOrDefaultAsync<Row>(RowSql + " where r.id = @id and r.company_id = @companyId" + (forUpdate ? " for update of r" : ""),
               new { id, companyId }, tx)
           ?? throw new ErpException("Không tìm thấy tờ khai đăng ký sử dụng hoá đơn điện tử.", 404);

    private static object View(Row r)
    {
        var d = Doc(r);
        return new
        {
            id = r.Id, kind = r.Kind, reg_date = r.RegDate, status = r.Status, with_code = r.WithCode, without_code = r.WithoutCode, cash_register = r.CashRegister,
            send_method = r.SendMethod, data_mode = r.DataMode, invoice_types = r.InvoiceTypes, contact_name = r.ContactName, contact_address = r.ContactAddress,
            contact_email = r.ContactEmail, contact_phone = r.ContactPhone, place = r.Place, signer = r.Signer, certificates = d.Certificates.Select(c => new
            {
                issuer = c.Issuer, serial = c.Serial, from = c.From, to = c.To, action = c.Action,
            }),
            sent_date = r.SentDate, transaction_no = r.TransactionNo, accepted_date = r.AcceptedDate, notice_no = r.NoticeNo, reject_reason = r.RejectReason,
            note = r.Note, company_name = r.CompanyName, tax_code = r.TaxCode, tax_office_name = r.TaxOfficeName,
            errors = r.Status == "draft" ? EInvoiceRegistrationRules.Validate(d) : [],
        };
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Kiểm tra cơ bản khi lưu nháp (đủ để lưu); kiểm tra đầy đủ khi ghi nhận đã gửi.</summary>
    private static object Params(int companyId, int userId, EInvoiceRegistrationInput i)
    {
        if (i.Kind is not ("new" or "change")) throw new ErpException("Loại tờ khai phải là đăng ký mới hoặc thay đổi thông tin.");
        if (i.RegDate.Date > DateTime.Today) throw new ErpException("Ngày lập tờ khai không được sau hôm nay.");
        var types = (i.InvoiceTypes ?? []).Distinct().ToArray();
        if (types.Any(t => !EInvoiceRegistrationRules.InvoiceTypes.ContainsKey(t))) throw new ErpException("Loại hoá đơn sử dụng không hợp lệ.");
        if (i.SendMethod is not (null or "direct" or "provider")) throw new ErpException("Cách gửi dữ liệu không hợp lệ.");
        if (i.DataMode is not (null or "full" or "summary")) throw new ErpException("Phương thức chuyển dữ liệu không hợp lệ.");
        var certs = (i.Certificates ?? []).Select(c => c with { Issuer = c.Issuer?.Trim() ?? "", Serial = c.Serial?.Trim() ?? "", From = c.From.Date, To = c.To.Date,
            Action = string.IsNullOrWhiteSpace(c.Action) ? "add" : c.Action }).ToList();
        if (certs.Count > 20) throw new ErpException("Tối đa 20 chứng thư số.");
        return new
        {
            companyId, userId, kind = i.Kind, regDate = i.RegDate.Date, withCode = i.WithCode, withoutCode = i.WithoutCode, cashRegister = i.CashRegister,
            sendMethod = i.WithoutCode ? i.SendMethod : null, dataMode = i.WithoutCode ? i.DataMode : null, types,
            contactName = Clean(i.ContactName), contactAddress = Clean(i.ContactAddress), contactEmail = Clean(i.ContactEmail), contactPhone = Clean(i.ContactPhone),
            place = Clean(i.Place), signer = Clean(i.Signer), certs = JsonSerializer.Serialize(certs, Json), note = Clean(i.Note),
        };
    }

    /// <summary>Tờ khai đã được chấp nhận gần nhất (thông tin hiện hành đã đăng ký).</summary>
    private static async Task<Row?> AcceptedAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int? except = null)
        => await conn.QueryFirstOrDefaultAsync<Row>(RowSql + "\n" + """
             where r.company_id = @companyId and r.status = 'accepted' and r.id <> coalesce(@except, 0)
             order by r.accepted_date desc, r.id desc
             """, new { companyId, except }, tx);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/einvoice/registrations").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync<Row>(RowSql + " where r.company_id = @companyId order by r.reg_date desc, r.id desc", new { companyId = ctx.CompanyId() });
            return Results.Ok(rows.Select(View));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(View(await LoadAsync(conn, null, ctx.CompanyId(), id)));
        }).RequirePerm(Perm.VoucherView);

        // Điền sẵn tờ khai mới: thông tin đơn vị, hình thức / loại hoá đơn theo ký hiệu đang dùng, chứng thư số của tờ khai đã chấp nhận.
        g.MapGet("/defaults", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var c = await conn.QuerySingleAsync<(string? Address, string? Phone, string? Email, string? Director, string? Chief, string? Signer)>(
                "select address, phone, email, director, chief_accountant, tax_signer from companies where id = @companyId", new { companyId });
            var series = (await conn.QueryAsync<(string T, string S)>(
                "select template_code, serial from einvoice_series where company_id = @companyId and is_active", new { companyId })).ToList();
            var acc = await AcceptedAsync(conn, null, companyId);
            var types = series.Select(x => x.T == "2" ? "sales" : "vat").Distinct().ToList();
            return Results.Ok(new
            {
                kind = acc is null ? "new" : "change", reg_date = DateTime.Today,
                with_code = acc?.WithCode ?? (series.Count == 0 || series.Any(x => x.S.StartsWith('C'))),
                without_code = acc?.WithoutCode ?? series.Any(x => x.S.StartsWith('K')),
                cash_register = acc?.CashRegister ?? false,
                send_method = acc?.SendMethod ?? (series.Any(x => x.S.StartsWith('K')) ? "provider" : null),
                data_mode = acc?.DataMode ?? (series.Any(x => x.S.StartsWith('K')) ? "full" : null),
                invoice_types = acc?.InvoiceTypes ?? (types.Count > 0 ? types.ToArray() : ["vat"]),
                contact_name = acc?.ContactName ?? c.Chief ?? c.Director, contact_address = acc?.ContactAddress ?? c.Address,
                contact_email = acc?.ContactEmail ?? c.Email, contact_phone = acc?.ContactPhone ?? c.Phone, place = acc?.Place,
                signer = c.Signer ?? c.Director ?? acc?.Signer,
                certificates = acc is null ? [] : Doc(acc).Certificates.Where(x => x.Action != "stop").Select(x => new
                {
                    issuer = x.Issuer, serial = x.Serial, from = x.From, to = x.To, action = "add",
                }).ToArray(),
            });
        }).RequirePerm(Perm.VoucherView);

        // Tình trạng đăng ký hiện hành + cảnh báo lệch với ký hiệu đang dùng.
        g.MapGet("/status", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var acc = await AcceptedAsync(conn, null, companyId);
            var series = await conn.QueryAsync<(string T, string S)>(
                "select template_code, serial from einvoice_series where company_id = @companyId and is_active", new { companyId });
            var pending = await conn.ExecuteScalarAsync<int>("select count(*) from einvoice_registrations where company_id = @companyId and status = 'sent'", new { companyId });
            return Results.Ok(new
            {
                accepted = acc is null ? null : new { id = acc.Id, kind = acc.Kind, accepted_date = acc.AcceptedDate, notice_no = acc.NoticeNo },
                pending, warnings = EInvoiceRegistrationRules.SeriesWarnings(acc is null ? null : Doc(acc), series),
            });
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}/xml", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var r = await LoadAsync(conn, null, ctx.CompanyId(), id);
            var xml = EInvoiceRules.ToText(EInvoiceRegistrationRules.BuildXml(Doc(r)));
            return Results.File(Encoding.UTF8.GetBytes(xml), "application/xml", $"01_DKTD_HDDT_{r.RegDate:yyyyMMdd}_{r.Id}.xml");
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, EInvoiceRegistrationInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into einvoice_registrations(company_id, kind, reg_date, with_code, without_code, cash_register, send_method, data_mode, invoice_types,
                    contact_name, contact_address, contact_email, contact_phone, place, signer, certificates, note, created_by)
                values (@companyId, @kind, @regDate, @withCode, @withoutCode, @cashRegister, @sendMethod, @dataMode, @types,
                    @contactName, @contactAddress, @contactEmail, @contactPhone, @place, @signer, @certs::jsonb, @note, @userId)
                returning id
                """, Params(ctx.CompanyId(), ctx.UserId(), i));
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "create", "einvoice_registrations", id, i.Kind);
            return Results.Ok(new { id });
        }).RequirePerm(Perm.SysAdmin);

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, EInvoiceRegistrationInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await LoadAsync(conn, tx, companyId, id, true);
            if (r.Status != "draft") throw new ErpException("Tờ khai đã gửi — không sửa (mở lại về nháp nếu ghi nhận nhầm).", 409);
            var p = new DynamicParameters(Params(companyId, ctx.UserId(), i));
            p.Add("id", id);
            await conn.ExecuteAsync("""
                update einvoice_registrations set kind = @kind, reg_date = @regDate, with_code = @withCode, without_code = @withoutCode, cash_register = @cashRegister,
                    send_method = @sendMethod, data_mode = @dataMode, invoice_types = @types, contact_name = @contactName, contact_address = @contactAddress,
                    contact_email = @contactEmail, contact_phone = @contactPhone, place = @place, signer = @signer, certificates = @certs::jsonb, note = @note,
                    updated_at = now()
                where id = @id
                """, p, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "einvoice_registrations", id);
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.SysAdmin);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var r = await LoadAsync(conn, null, companyId, id);
            if (r.Status != "draft") throw new ErpException("Chỉ xoá tờ khai nháp.", 409);
            await conn.ExecuteAsync("delete from einvoice_registrations where id = @id", new { id });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "einvoice_registrations", id);
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // Ghi nhận đã gửi cơ quan thuế: kiểm tra đầy đủ; đăng ký mới chỉ khi chưa có tờ khai được chấp nhận, thay đổi phải có.
        g.MapPost("/{id:int}/submit", async (HttpContext ctx, Db db, int id, EInvoiceRegistrationStep s) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await LoadAsync(conn, tx, companyId, id, true);
            if (r.Status != "draft") throw new ErpException("Tờ khai đã gửi.", 409);
            var errs = EInvoiceRegistrationRules.Validate(Doc(r));
            if (errs.Count > 0) throw new ErpException("Tờ khai chưa đủ thông tin: " + string.Join(" ", errs));
            var acc = await AcceptedAsync(conn, tx, companyId, id);
            if (r.Kind == "new" && acc is not null)
                throw new ErpException($"Đã có tờ khai được chấp nhận ngày {acc.AcceptedDate:dd'/'MM'/'yyyy} — lập tờ khai thay đổi thông tin.", 409);
            if (r.Kind == "change" && acc is null) throw new ErpException("Chưa có tờ khai đăng ký được chấp nhận — lập tờ khai đăng ký mới.", 409);
            var date = (s.Date ?? DateTime.Today).Date;
            if (date < r.RegDate.Date || date > DateTime.Today) throw new ErpException("Ngày gửi phải từ ngày lập tờ khai đến hôm nay.");
            await conn.ExecuteAsync("update einvoice_registrations set status = 'sent', sent_date = @date, transaction_no = @no, updated_at = now() where id = @id",
                new { id, date, no = Clean(s.Reference) }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "submit", "einvoice_registrations", id, s.Reference);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        g.MapPost("/{id:int}/accept", async (HttpContext ctx, Db db, int id, EInvoiceRegistrationStep s) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await LoadAsync(conn, tx, companyId, id, true);
            if (r.Status != "sent") throw new ErpException("Chỉ ghi nhận kết quả cho tờ khai đã gửi.", 409);
            var date = (s.Date ?? DateTime.Today).Date;
            if (date < r.SentDate!.Value.Date || date > DateTime.Today) throw new ErpException("Ngày chấp nhận phải từ ngày gửi đến hôm nay.");
            await conn.ExecuteAsync("update einvoice_registrations set status = 'accepted', accepted_date = @date, notice_no = @no, updated_at = now() where id = @id",
                new { id, date, no = Clean(s.Reference) }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "accept", "einvoice_registrations", id, s.Reference);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        g.MapPost("/{id:int}/reject", async (HttpContext ctx, Db db, int id, EInvoiceRegistrationStep s) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var r = await LoadAsync(conn, null, companyId, id);
            if (r.Status != "sent") throw new ErpException("Chỉ ghi nhận kết quả cho tờ khai đã gửi.", 409);
            if (string.IsNullOrWhiteSpace(s.Reason) || s.Reason.Trim().Length < 5) throw new ErpException("Nhập lý do cơ quan thuế không chấp nhận (tối thiểu 5 ký tự).");
            await conn.ExecuteAsync("update einvoice_registrations set status = 'rejected', reject_reason = @reason, updated_at = now() where id = @id",
                new { id, reason = s.Reason.Trim() });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "reject", "einvoice_registrations", id, s.Reason);
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // Ghi nhận nhầm: đã gửi → nháp; đã có kết quả → đã gửi.
        g.MapPost("/{id:int}/reopen", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var r = await LoadAsync(conn, null, companyId, id);
            var sql = r.Status switch
            {
                "sent" => "update einvoice_registrations set status = 'draft', sent_date = null, transaction_no = null, updated_at = now() where id = @id",
                "accepted" or "rejected" => "update einvoice_registrations set status = 'sent', accepted_date = null, notice_no = null, reject_reason = null, updated_at = now() where id = @id",
                _ => throw new ErpException("Tờ khai đang là nháp.", 409),
            };
            await conn.ExecuteAsync(sql, new { id });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "reopen", "einvoice_registrations", id, r.Status);
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);
    }
}
