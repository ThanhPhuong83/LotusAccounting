using System.Data;
using System.Text;
using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record EInvoiceRegistrationInput(string Kind, DateTime RegDate, bool WithCode, bool WithoutCode, bool CashRegister, string? SendMethod,
    string? DataMode, List<string>? InvoiceTypes, string? ContactName, string? ContactAddress, string? ContactEmail, string? ContactPhone, string? Place,
    string? Signer, List<EInvoiceCertificate>? Certificates, string? Note,
    List<string>? DataModes = null, bool CashRegisterNoCode = false, bool HardArea = false, bool PublicAssetBody = false, bool ForeignPlatform = false,
    string? RepPhone = null, string? RepIdNo = null, string? RepPassport = null, string? RepNationalityCode = null, string? RepNationality = null,
    DateTime? RepBirthDate = null, List<EInvoiceServiceOrg>? Providers = null, List<EInvoiceServiceOrg>? Transmitters = null,
    string? DelegationRole = null, List<EInvoiceDelegation>? Delegations = null);
public sealed record EInvoiceRegistrationStep(DateTime? Date, string? Reference, string? Reason);

/// <summary>
/// Tờ khai đăng ký / thay đổi thông tin sử dụng hoá đơn điện tử 01/ĐKTĐ-HĐĐT (131; mẫu TT 91/2026 + XML 2.1.1 từ 01/7/2026 — 175): lập (điền sẵn từ thông tin đơn vị, ký hiệu, tờ khai trước), tải XML,
/// ghi nhận đã gửi (ngày, mã giao dịch) và kết quả của cơ quan thuế (chấp nhận — số thông báo, hoặc không chấp nhận — lý do); cảnh báo lệch với ký hiệu đang dùng.
/// </summary>
public static class EInvoiceRegistrationEndpoints
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private sealed record Row(int Id, string Kind, DateTime RegDate, string Status, bool WithCode, bool WithoutCode, bool CashRegister, string? SendMethod,
        string ModesCsv, string TypesCsv, string? ContactName, string? ContactAddress, string? ContactEmail, string? ContactPhone, string? Place,
        string? Signer, string Certificates, DateTime? SentDate, string? TransactionNo, DateTime? AcceptedDate, string? NoticeNo, string? RejectReason,
        string? Note, string CompanyName, string? TaxCode, string? TaxOfficeCode, string? TaxOfficeName,
        bool CashRegisterNoCode, bool HardArea, bool PublicAssetBody, bool ForeignPlatform, string? RepPhone, string? RepIdNo, string? RepPassport,
        string RepNationalityCode, string RepNationality, DateTime? RepBirthDate, string Providers, string Transmitters,
        string? DelegationRole, string Delegations)
    {
        public string[] InvoiceTypes => TypesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries);
        public string[] DataModes => ModesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries);
    }

    private const string RowSql = """
        select r.id as "Id", r.kind as "Kind", r.reg_date::timestamp as "RegDate", r.status as "Status", r.with_code as "WithCode", r.without_code as "WithoutCode",
               r.cash_register as "CashRegister", r.send_method as "SendMethod", array_to_string(r.data_modes, ',') as "ModesCsv", array_to_string(r.invoice_types, ',') as "TypesCsv",
               r.contact_name as "ContactName", r.contact_address as "ContactAddress", r.contact_email as "ContactEmail", r.contact_phone as "ContactPhone",
               r.place as "Place", r.signer as "Signer", r.certificates::text as "Certificates", r.sent_date::timestamp as "SentDate",
               r.transaction_no as "TransactionNo", r.accepted_date::timestamp as "AcceptedDate", r.notice_no as "NoticeNo", r.reject_reason as "RejectReason",
               r.note as "Note", c.name as "CompanyName", c.tax_code as "TaxCode", c.tax_office_code as "TaxOfficeCode", c.tax_office_name as "TaxOfficeName",
               r.cash_register_no_code as "CashRegisterNoCode", r.hard_area as "HardArea", r.public_asset_body as "PublicAssetBody",
               r.foreign_platform as "ForeignPlatform", r.rep_phone as "RepPhone", r.rep_id_no as "RepIdNo", r.rep_passport as "RepPassport",
               r.rep_nationality_code as "RepNationalityCode", r.rep_nationality as "RepNationality", r.rep_birth_date::timestamp as "RepBirthDate",
               r.providers::text as "Providers", r.transmitters::text as "Transmitters",
               r.delegation_role as "DelegationRole", r.delegations::text as "Delegations"
        from einvoice_registrations r join companies c on c.id = r.company_id
        """;

    private static EInvoiceRegistrationDoc Doc(Row r) => new(r.Kind, r.RegDate, r.CompanyName, r.TaxCode, r.TaxOfficeCode, r.TaxOfficeName,
        r.ContactName, r.ContactAddress, r.ContactEmail, r.ContactPhone, r.Place, r.Signer, r.WithCode, r.WithoutCode, r.CashRegister, r.SendMethod, null,
        r.InvoiceTypes, JsonSerializer.Deserialize<List<EInvoiceCertificate>>(r.Certificates, Json) ?? [],
        r.CashRegisterNoCode, r.HardArea, r.PublicAssetBody, r.ForeignPlatform, r.DataModes, r.RepPhone, r.RepIdNo, r.RepPassport,
        r.RepNationalityCode, r.RepNationality, r.RepBirthDate,
        JsonSerializer.Deserialize<List<EInvoiceServiceOrg>>(r.Providers, Json) ?? [], JsonSerializer.Deserialize<List<EInvoiceServiceOrg>>(r.Transmitters, Json) ?? [],
        r.DelegationRole, JsonSerializer.Deserialize<List<EInvoiceDelegation>>(r.Delegations, Json) ?? []);

    private static object OrgView(EInvoiceServiceOrg o) => new { name = o.Name, tax_code = o.TaxCode, from = o.From, to = o.To, note = o.Note };
    private static object DelegationView(EInvoiceDelegation x) => new
    {
        invoice_type_name = x.InvoiceTypeName, template_code = x.TemplateCode, serial = x.Serial, party_tax_code = x.PartyTaxCode, party_name = x.PartyName,
        purpose = x.Purpose, from = x.From, to = x.To, payment_method = x.PaymentMethod,
    };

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
            send_method = r.SendMethod, data_modes = r.DataModes, data_mode = r.DataModes.Length == 1 ? r.DataModes[0] : null, invoice_types = r.InvoiceTypes, contact_name = r.ContactName, contact_address = r.ContactAddress,
            contact_email = r.ContactEmail, contact_phone = r.ContactPhone, place = r.Place, signer = r.Signer, certificates = d.Certificates.Select(c => new
            {
                issuer = c.Issuer, serial = c.Serial, from = c.From, to = c.To, action = c.Action,
            }),
            sent_date = r.SentDate, transaction_no = r.TransactionNo, accepted_date = r.AcceptedDate, notice_no = r.NoticeNo, reject_reason = r.RejectReason,
            note = r.Note, company_name = r.CompanyName, tax_code = r.TaxCode, tax_office_code = r.TaxOfficeCode, tax_office_name = r.TaxOfficeName,
            cash_register_no_code = r.CashRegisterNoCode, hard_area = r.HardArea, public_asset_body = r.PublicAssetBody, foreign_platform = r.ForeignPlatform,
            rep_phone = r.RepPhone, rep_id_no = r.RepIdNo, rep_passport = r.RepPassport, rep_nationality_code = r.RepNationalityCode,
            rep_nationality = r.RepNationality, rep_birth_date = r.RepBirthDate,
            providers = d.Providers!.Select(OrgView), transmitters = d.Transmitters!.Select(OrgView),
            delegation_role = r.DelegationRole, delegations = d.Delegations!.Select(DelegationView),
            legacy = EInvoiceRegistrationRules.IsLegacy(r.RegDate),
            format_version = EInvoiceRegistrationRules.IsLegacy(r.RegDate) ? EInvoiceRegistrationRules.LegacyFormatVersion : EInvoiceRegistrationRules.FormatVersion,
            errors = r.Status == "draft" ? EInvoiceRegistrationRules.Validate(d) : [],
        };
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static DateTime TrimMs(DateTime d) => new(d.Year, d.Month, d.Day, d.Hour, d.Minute, d.Second);

    /// <summary>Kiểm tra cơ bản khi lưu nháp (đủ để lưu); kiểm tra đầy đủ khi ghi nhận đã gửi.</summary>
    private static object Params(int companyId, int userId, EInvoiceRegistrationInput i)
    {
        if (i.Kind is not ("new" or "change")) throw new ErpException("Loại tờ khai phải là đăng ký mới hoặc thay đổi thông tin.");
        if (i.RegDate.Date > DateTime.Today) throw new ErpException("Ngày lập tờ khai không được sau hôm nay.");
        var role = Clean(i.DelegationRole);
        if (role is not null)
        {
            // Khoản 3 Điều 9 TT 91/2026: ủy nhiệm là thay đổi thông tin đăng ký; mẫu / XML riêng (QĐ 1233/QĐ-CT Phần II mục I.2) chỉ có từ 01/7/2026.
            if (!EInvoiceRegistrationRules.DelegationRoles.ContainsKey(role)) throw new ErpException("Vai trò ủy nhiệm phải là ủy nhiệm hoặc nhận ủy nhiệm lập hoá đơn.");
            if (i.Kind != "change") throw new ErpException("Tờ khai ủy nhiệm lập hoá đơn là tờ khai thay đổi thông tin (điểm a khoản 3 Điều 9 TT 91/2026).");
            if (EInvoiceRegistrationRules.IsLegacy(i.RegDate)) throw new ErpException("Tờ khai ủy nhiệm lập hoá đơn theo mẫu Thông tư 91/2026/TT-BTC — ngày lập từ 01/7/2026.");
            i = i with { WithCode = false, WithoutCode = false, CashRegister = false, CashRegisterNoCode = false, HardArea = false, PublicAssetBody = false,
                ForeignPlatform = false, SendMethod = null, DataMode = null, DataModes = [], InvoiceTypes = [], Providers = [], Transmitters = [] };
        }
        var delegations = role is null ? [] : (i.Delegations ?? []).Select(x => new EInvoiceDelegation(
            x.InvoiceTypeName?.Trim() ?? "", x.TemplateCode?.Trim() ?? "", x.Serial?.Trim().ToUpperInvariant() ?? "", x.PartyTaxCode?.Trim() ?? "",
            x.PartyName?.Trim() ?? "", x.Purpose?.Trim() ?? "", x.From?.Date, x.To?.Date, x.PaymentMethod?.Trim() ?? "")).ToList();
        if (delegations.Count > 500) throw new ErpException("Tối đa 500 dòng ủy nhiệm trên một tờ khai.");
        var types = (i.InvoiceTypes ?? []).Distinct().ToArray();
        if (types.Any(t => !EInvoiceRegistrationRules.InvoiceTypes.ContainsKey(t))) throw new ErpException("Loại hoá đơn sử dụng không hợp lệ.");
        var legacy = EInvoiceRegistrationRules.IsLegacy(i.RegDate);
        if (legacy && types.Any(t => !EInvoiceRegistrationRules.InvoiceTypes[t].Legacy))
            throw new ErpException("Loại hoá đơn này chỉ có trên mẫu Thông tư 91/2026/TT-BTC (tờ khai lập từ 01/7/2026).");
        if (i.SendMethod is not (null or "direct" or "provider")) throw new ErpException("Cách gửi dữ liệu không hợp lệ.");
        // data_mode (một giá trị) giữ cho bên gọi cũ; data_modes (chọn nhiều) ưu tiên khi có.
        var modes = (i.DataModes is { Count: > 0 } ? i.DataModes : i.DataMode is null ? [] : [i.DataMode]).Distinct().ToArray();
        if (modes.Any(m => !EInvoiceRegistrationRules.DataModeTags.ContainsKey(m))) throw new ErpException("Phương thức chuyển dữ liệu không hợp lệ.");
        if (legacy && (modes.Length > 1 || modes.Any(m => !EInvoiceRegistrationRules.DataModeTags[m].Legacy)))
            throw new ErpException("Tờ khai lập trước 01/7/2026 (mẫu cũ): chỉ chọn một phương thức — đầy đủ từng hoá đơn hoặc bảng tổng hợp.");
        if (legacy && (i.CashRegisterNoCode || i.HardArea || i.PublicAssetBody || i.ForeignPlatform))
            throw new ErpException("Hoá đơn không mã từ máy tính tiền, mục 2a và tổ chức nước ngoài qua nền tảng chỉ có trên mẫu Thông tư 91/2026/TT-BTC (từ 01/7/2026).");
        var certs = (i.Certificates ?? []).Select(c => c with { Issuer = c.Issuer?.Trim() ?? "", Serial = c.Serial?.Trim() ?? "",
            // Mẫu mới khai thời hạn chứng thư đến giây (QĐ 1233/QĐ-CT); mẫu cũ chỉ ngày.
            From = legacy ? c.From.Date : TrimMs(c.From), To = legacy ? c.To.Date : TrimMs(c.To),
            Action = string.IsNullOrWhiteSpace(c.Action) ? "add" : c.Action }).ToList();
        if (certs.Count > 20) throw new ErpException("Tối đa 20 chứng thư số.");
        static List<EInvoiceServiceOrg> Orgs(List<EInvoiceServiceOrg>? l, string what)
        {
            var r = (l ?? []).Select(o => new EInvoiceServiceOrg(o.Name?.Trim() ?? "", o.TaxCode?.Trim() ?? "", o.From.Date, o.To?.Date, Clean(o.Note))).ToList();
            if (r.Count > 20) throw new ErpException($"Tối đa 20 dòng {what}.");
            return r;
        }
        var providers = legacy ? [] : Orgs(i.Providers, "tổ chức cung cấp dịch vụ");
        var transmitters = legacy ? [] : Orgs(i.Transmitters, "đơn vị truyền nhận");
        var noCode = i.WithoutCode || (!legacy && i.CashRegisterNoCode);
        var nation = Clean(i.RepNationalityCode)?.ToUpperInvariant() ?? "VN";
        if (nation.Length > 2) throw new ErpException("Mã quốc tịch tối đa 2 ký tự (Phụ lục XIX QĐ 1233/QĐ-CT).");
        string? Max(string? v, int n, string label) => Clean(v) is { } x && x.Length > n ? throw new ErpException($"{label} tối đa {n} ký tự.") : Clean(v);
        return new
        {
            companyId, userId, kind = i.Kind, regDate = i.RegDate.Date, withCode = i.WithCode, withoutCode = i.WithoutCode, cashRegister = i.CashRegister,
            sendMethod = noCode ? i.SendMethod : null, modes = noCode ? modes : [], types,
            contactName = Clean(i.ContactName), contactAddress = Clean(i.ContactAddress), contactEmail = Clean(i.ContactEmail), contactPhone = Clean(i.ContactPhone),
            place = Clean(i.Place), signer = Clean(i.Signer), certs = JsonSerializer.Serialize(certs, Json), note = Clean(i.Note),
            cashRegisterNoCode = !legacy && i.CashRegisterNoCode, hardArea = !legacy && i.HardArea, publicAssetBody = !legacy && i.PublicAssetBody,
            foreignPlatform = !legacy && noCode && i.ForeignPlatform,
            repPhone = Max(i.RepPhone, 20, "Điện thoại người đại diện"), repIdNo = Max(i.RepIdNo, 12, "Số định danh cá nhân"),
            repPassport = Max(i.RepPassport, 20, "Số hộ chiếu"), repNationalityCode = nation,
            repNationality = Max(i.RepNationality, 50, "Quốc tịch") ?? (nation == "VN" ? "Việt Nam" : ""), repBirthDate = i.RepBirthDate?.Date,
            providers = JsonSerializer.Serialize(providers, Json), transmitters = JsonSerializer.Serialize(transmitters, Json),
            delegationRole = role, delegations = JsonSerializer.Serialize(delegations, Json),
        };
    }

    /// <summary>Tờ khai đã được chấp nhận gần nhất (thông tin hiện hành đã đăng ký) — không tính tờ khai ủy nhiệm lập hoá đơn (mục 6, chỉ khai việc ủy nhiệm).</summary>
    private static async Task<Row?> AcceptedAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int? except = null)
        => await conn.QueryFirstOrDefaultAsync<Row>(RowSql + "\n" + """
             where r.company_id = @companyId and r.status = 'accepted' and r.delegation_role is null and r.id <> coalesce(@except, 0)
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
                data_modes = acc?.DataModes ?? (series.Any(x => x.S.StartsWith('K')) ? ["full"] : []),
                cash_register_no_code = acc?.CashRegisterNoCode ?? false, hard_area = acc?.HardArea ?? false,
                public_asset_body = acc?.PublicAssetBody ?? false, foreign_platform = acc?.ForeignPlatform ?? false,
                rep_phone = acc?.RepPhone, rep_id_no = acc?.RepIdNo, rep_passport = acc?.RepPassport,
                rep_nationality_code = acc?.RepNationalityCode ?? "VN", rep_nationality = acc?.RepNationality ?? "Việt Nam", rep_birth_date = acc?.RepBirthDate,
                providers = acc is null ? [] : Doc(acc).Providers!.Select(OrgView).ToArray(),
                transmitters = acc is null ? [] : Doc(acc).Transmitters!.Select(OrgView).ToArray(),
                invoice_types = acc?.InvoiceTypes ?? (types.Count > 0 ? types.ToArray() : ["vat"]),
                delegation_role = (string?)null, delegations = Array.Empty<object>(),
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
                insert into einvoice_registrations(company_id, kind, reg_date, with_code, without_code, cash_register, send_method, data_modes, invoice_types,
                    contact_name, contact_address, contact_email, contact_phone, place, signer, certificates, note, created_by,
                    cash_register_no_code, hard_area, public_asset_body, foreign_platform, rep_phone, rep_id_no, rep_passport,
                    rep_nationality_code, rep_nationality, rep_birth_date, providers, transmitters, delegation_role, delegations)
                values (@companyId, @kind, @regDate, @withCode, @withoutCode, @cashRegister, @sendMethod, @modes, @types,
                    @contactName, @contactAddress, @contactEmail, @contactPhone, @place, @signer, @certs::jsonb, @note, @userId,
                    @cashRegisterNoCode, @hardArea, @publicAssetBody, @foreignPlatform, @repPhone, @repIdNo, @repPassport,
                    @repNationalityCode, @repNationality, @repBirthDate, @providers::jsonb, @transmitters::jsonb, @delegationRole, @delegations::jsonb)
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
                    send_method = @sendMethod, data_modes = @modes, invoice_types = @types, contact_name = @contactName, contact_address = @contactAddress,
                    contact_email = @contactEmail, contact_phone = @contactPhone, place = @place, signer = @signer, certificates = @certs::jsonb, note = @note,
                    cash_register_no_code = @cashRegisterNoCode, hard_area = @hardArea, public_asset_body = @publicAssetBody, foreign_platform = @foreignPlatform,
                    rep_phone = @repPhone, rep_id_no = @repIdNo, rep_passport = @repPassport, rep_nationality_code = @repNationalityCode,
                    rep_nationality = @repNationality, rep_birth_date = @repBirthDate, providers = @providers::jsonb, transmitters = @transmitters::jsonb,
                    delegation_role = @delegationRole, delegations = @delegations::jsonb, updated_at = now()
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
