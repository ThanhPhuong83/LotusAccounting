using System.Text;
using System.Text.Json;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="EmailCc">Địa chỉ nhận bản sao khi gửi hoá đơn cho người mua (cách nhau dấu chấm phẩy).</param>
/// <param name="AutoEmail">Phát hành xong tự gửi email hoá đơn cho người mua (có email).</param>
public sealed record EInvoiceSettingsInput(string Provider, string Environment, string TemplateCode, string Serial,
    string? ApiUrl, string? Username, string? SecretEnv, string PaymentMethod, string? EmailCc = null, bool AutoEmail = false);
/// <param name="SeriesId">Ký hiệu khác mặc định (danh mục ký hiệu 130); trống = giữ ký hiệu của bản nháp / mặc định.</param>
public sealed record PrepareInput(long VoucherId, int? SeriesId = null);
/// <summary>Lập một hoá đơn cho nhiều chứng từ bán hàng (HD) cùng khách hàng, cùng loại tiền.</summary>
public sealed record PrepareCombinedInput(List<long> VoucherIds);
/// <param name="AgreementDesc">Văn bản thoả thuận huỷ (tên / số) — bắt buộc với nhà cung cấp yêu cầu.</param>
public sealed record CancelInput(string Reason, string? AgreementDesc = null, DateTime? AgreementDate = null);
/// <param name="AgreementDesc">Hoá đơn thay thế / điều chỉnh: văn bản thoả thuận giữa người bán và người mua (tên / số, ngày).</param>
public sealed record IssueInput(DateTime? IssueDate, int? SeriesId = null, string? AgreementDesc = null, DateTime? AgreementDate = null, string? BuyerAckKind = null);
/// <param name="Reason">Mã lý do điều chỉnh (Phụ lục XVII QĐ 1233/QĐ-CT); null = mặc định (trả lại hàng 5, còn lại 13).</param>
public sealed record AdjustInput(long VoucherId, long? RelatedId, int? Reason = null);
/// <param name="Reason">Mã lý do thay thế (6, 13, 14 — Phụ lục XVII QĐ 1233/QĐ-CT); null = mặc định.</param>
public sealed record ReplaceInput(int? Reason = null);
public sealed record EmailInput(string? To);

/// <summary>
/// Hoá đơn điện tử cho hoá đơn bán hàng (HD) đã ghi sổ: lập XML → phát hành qua nhà cung cấp → huỷ.
/// Khi đã gửi/phát hành, chứng từ HD bị khoá sửa/xoá/bỏ ghi sổ (xem <see cref="EnsureVoucherEditable"/>).
/// </summary>
public sealed partial class EInvoiceService(Db db)
{
    private const long LockBase = 7_428_500;
    internal static readonly string[] LiveIssued = ["sent", "issued", "accepted"];

    private sealed record SettingsRow(string Provider, string Environment, string TemplateCode, string Serial, string? ApiUrl,
        string? Username, string? SecretEnv, string PaymentMethod);
    private sealed record InvRow(long Id, long VoucherId, string Status, string Provider, string Environment, string TemplateCode, string Serial,
        int? InvoiceNo, string? ProviderRef, string Kind, long? RelatedId, DateTime? IssueDate, int? ConnectionId, string? TransactionUuid,
        string? ProviderInvoiceNo, string? ProviderTemplate, DateTime? ProviderIssuedAt, string? SupplierTaxCode, string? AgreementDesc, DateTime? AgreementDate,
        short? AdjustReason, int? ErrorListId, string? Transport, string? BuyerAckKind)
    {
        public EInvoiceRef Ref => new(ProviderRef, TransactionUuid, TemplateCode, Serial, InvoiceNo, ProviderInvoiceNo, ProviderTemplate,
            ProviderIssuedAt is DateTime t ? new DateTimeOffset(DateTime.SpecifyKind(t, DateTimeKind.Utc)) : null, SupplierTaxCode);
    }
    private sealed record HeadRow(string VoucherType, string Status, string VoucherNo, DateTime VoucherDate, string Currency, decimal ExchangeRate,
        string? PartnerName, string? PartnerAddress, string? ContactPerson, string? Description, string? BuyerTaxCode, string? BuyerPhone, string? BuyerEmail,
        string CompanyName, string? CompanyTax, string? CompanyAddress, string? CompanyPhone, string? CompanyEmail);
    private sealed record LiveRow(long Id, string Status);
    private sealed record LineRow(int LineNo, string? Code, string Name, string? Unit, decimal Quantity, decimal UnitPrice, decimal Amount,
        decimal DiscountRate, decimal DiscountAmount, decimal? VatRate, decimal VatAmount);

    /// <summary>Cấu hình hoá đơn điện tử; mẫu số / ký hiệu = ký hiệu mặc định trong danh mục (130), không có thì theo cấu hình.</summary>
    private static async Task<SettingsRow> Settings(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId)
        => await conn.QuerySingleAsync<SettingsRow>("""
            select coalesce(dc.provider, 'none') as "Provider", coalesce(dc.environment, 'test') as "Environment",
                   coalesce(d.template_code, st.template_code, '1') as "TemplateCode", coalesce(d.serial, st.serial, @fallback) as "Serial",
                   dc.api_url as "ApiUrl", dc.username as "Username", dc.secret_env as "SecretEnv", coalesce(st.payment_method, 'TM/CK') as "PaymentMethod"
            from (select @companyId as cid) c
            left join einvoice_settings st on st.company_id = c.cid
            left join einvoice_connections dc on dc.company_id = c.cid and dc.is_default
            left join einvoice_series d on d.company_id = c.cid and d.is_default and d.is_active
            """, new { companyId, fallback = $"C{DateTime.Today.Year % 100:00}TAA" }, tx);

    /// <summary>Kết nối đã dùng phát hành hoá đơn (không có — hoá đơn cũ — thì kết nối của ký hiệu / mặc định).</summary>
    private static async Task<EInvoiceConnectionEndpoints.Row?> ConnectionOf(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, InvRow inv)
        => inv.ConnectionId is int cid ? await EInvoiceConnectionEndpoints.ByIdAsync(conn, tx, companyId, cid)
            : await EInvoiceConnectionEndpoints.ForSeriesAsync(conn, tx, companyId, inv.TemplateCode, inv.Serial);

    private static IEInvoiceProvider ProviderOf(EInvoiceConnectionEndpoints.Row? cn, string fallback)
        => EInvoiceProviders.Get(cn?.Provider ?? fallback);

    /// <summary>
    /// Dựng hoá đơn từ chứng từ hiện tại (luôn đọc lại, nên sửa chứng từ trước khi phát hành vẫn đúng).
    /// Hoá đơn gốc / thay thế: chứng từ HD. Điều chỉnh: HD (điều chỉnh tăng) hoặc TL hàng bán trả lại, giảm giá (điều chỉnh giảm — số âm).
    /// </summary>
    private static async Task<EInvoiceDoc> LoadDoc(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, long voucherId,
        SettingsRow s, string templateCode, string serial, int? no, DateTime issueDate, EInvoiceRelation? rel = null,
        IReadOnlyList<long>? extra = null, EInvoiceListRelation? listed = null)
    {
        var h = await conn.QuerySingleOrDefaultAsync<HeadRow>("""
            select v.voucher_type as "VoucherType", v.status as "Status", v.voucher_no as "VoucherNo", v.voucher_date::timestamp as "VoucherDate",
                   v.currency as "Currency", v.exchange_rate as "ExchangeRate", coalesce(v.partner_name, p.name) as "PartnerName",
                   coalesce(v.partner_address, p.address) as "PartnerAddress", coalesce(v.contact_person, p.contact_person) as "ContactPerson",
                   v.description as "Description", p.tax_code as "BuyerTaxCode", p.phone as "BuyerPhone", p.email as "BuyerEmail",
                   c.name as "CompanyName", c.tax_code as "CompanyTax", c.address as "CompanyAddress", c.phone as "CompanyPhone", c.email as "CompanyEmail"
            from vouchers v join companies c on c.id = v.company_id left join partners p on p.id = v.partner_id
            where v.id = @voucherId and v.company_id = @companyId
            """, new { voucherId, companyId }, tx) ?? throw new ErpException("Không tìm thấy chứng từ.", 404);
        var adjust = rel?.Kind == "adjust" || listed?.Kind == "adjust";
        if (adjust ? h.VoucherType is not ("HD" or "TL") : h.VoucherType != "HD")
            throw new ErpException(adjust ? "Hoá đơn điều chỉnh lập từ hoá đơn bán hàng (HD) hoặc hàng bán trả lại, giảm giá (TL)."
                                          : "Chỉ lập hoá đơn điện tử cho hoá đơn bán hàng (HD).");
        if (h.Status != "posted") throw new ErpException($"Chứng từ {h.VoucherNo} chưa ghi sổ.");
        var lines = (await conn.QueryAsync<LineRow>("""
            select tl.line_no as "LineNo", i.code as "Code", coalesce(nullif(tl.description, ''), i.name) as "Name", coalesce(tl.uom, i.unit) as "Unit",
                   coalesce(tl.uom_qty, tl.quantity) as "Quantity", coalesce(tl.uom_price, tl.unit_price) as "UnitPrice", tl.amount as "Amount", tl.discount_rate as "DiscountRate",
                   tl.discount_amount as "DiscountAmount", tl.vat_rate as "VatRate", tl.vat_amount as "VatAmount"
            from trade_lines tl join items i on i.id = tl.item_id where tl.voucher_id = @voucherId order by tl.line_no
            """, new { voucherId }, tx)).ToList();
        var sign = h.VoucherType == "TL" ? -1 : 1;   // hàng trả lại / giảm giá: điều chỉnh giảm, ghi số âm
        var nos = h.VoucherNo;
        if (extra is { Count: > 0 })
        {
            // Hoá đơn gộp: các chứng từ HD đã ghi sổ cùng khách hàng, loại tiền, tỷ giá — dòng nối tiếp theo thứ tự chứng từ, đánh số lại.
            // Điều chỉnh: chỉ gộp các chứng từ điều chỉnh của bảng kê 01/BK-ĐCTT (cùng loại HD / TL — cùng chiều tăng / giảm).
            if (adjust && listed is null) throw new ErpException("Hoá đơn điều chỉnh lập từ một chứng từ, không gộp.");
            var main = await conn.QuerySingleAsync<(int? PartnerId, string Currency, decimal Rate)>(
                "select partner_id, currency, exchange_rate from vouchers where id = @voucherId", new { voucherId }, tx);
            foreach (var x in extra)
            {
                var e = await conn.QuerySingleOrDefaultAsync<(string Type, string Status, string No, int? PartnerId, string Currency, decimal Rate)>("""
                    select voucher_type, status, voucher_no, partner_id, currency, exchange_rate from vouchers where id = @x and company_id = @companyId
                    """, new { x, companyId }, tx);
                if (e.No is null) throw new ErpException("Không tìm thấy chứng từ gộp.", 404);
                if (e.Type != h.VoucherType)
                    throw new ErpException(adjust ? $"Chứng từ điều chỉnh {e.No} khác loại ({e.Type} / {h.VoucherType}) — một hoá đơn điều chỉnh chỉ tăng hoặc chỉ giảm."
                                                  : $"Chứng từ {e.No} không phải hoá đơn bán hàng (HD).");
                if (e.Status != "posted") throw new ErpException($"Chứng từ {e.No} chưa ghi sổ.");
                if (e.PartnerId != main.PartnerId) throw new ErpException($"Chứng từ {e.No} khác khách hàng — chỉ gộp chứng từ cùng khách hàng.");
                if (e.Currency != main.Currency || e.Rate != main.Rate) throw new ErpException($"Chứng từ {e.No} khác loại tiền / tỷ giá — chỉ gộp chứng từ cùng loại tiền, tỷ giá.");
                lines.AddRange(await conn.QueryAsync<LineRow>("""
                    select tl.line_no as "LineNo", i.code as "Code", coalesce(nullif(tl.description, ''), i.name) as "Name", coalesce(tl.uom, i.unit) as "Unit",
                           coalesce(tl.uom_qty, tl.quantity) as "Quantity", coalesce(tl.uom_price, tl.unit_price) as "UnitPrice", tl.amount as "Amount", tl.discount_rate as "DiscountRate",
                           tl.discount_amount as "DiscountAmount", tl.vat_rate as "VatRate", tl.vat_amount as "VatAmount"
                    from trade_lines tl join items i on i.id = tl.item_id where tl.voucher_id = @x order by tl.line_no
                    """, new { x }, tx));
                nos += ", " + e.No;
            }
            lines = lines.Select((l, i) => l with { LineNo = i + 1 }).ToList();
        }
        // Chiết khấu thương mại theo doanh số trừ trên hoá đơn này (157): dòng TChat 3 sau các dòng hàng.
        var rebateLines = adjust ? [] : (await conn.QueryAsync<LineRow>("""
            select tl.line_no as "LineNo", i.code as "Code", coalesce(nullif(tl.description, ''), 'Chiết khấu thương mại') as "Name", null::text as "Unit",
                   tl.quantity as "Quantity", tl.unit_price as "UnitPrice", tl.amount as "Amount", tl.discount_rate as "DiscountRate",
                   tl.discount_amount as "DiscountAmount", tl.vat_rate as "VatRate", tl.vat_amount as "VatAmount"
            from vouchers r join trade_lines tl on tl.voucher_id = r.id join items i on i.id = tl.item_id
            where r.rebate_invoice_id = any(@ids) and r.status = 'posted' order by r.id, tl.line_no
            """, new { ids = new[] { voucherId }.Concat(extra ?? []).ToArray() }, tx)).ToList();
        var note = listed is not null
            ? $"{(listed.Kind == "replace" ? "Thay thế" : $"Điều chỉnh {(sign < 0 ? "giảm" : "tăng")}")} cho các hoá đơn {string.Join("; ", listed.Invoices.Select(i => i.Label))} "
              + $"theo {listed.Label}. Theo chứng từ {nos}"
            : rel is null ? $"Theo chứng từ {nos}"
            : rel.Kind == "replace" ? $"Thay thế cho hoá đơn {rel.Label}. Theo chứng từ {nos}"
            : $"Điều chỉnh {(sign < 0 ? "giảm" : "tăng")} cho hoá đơn {rel.Label}. Theo chứng từ {nos}";
        return new EInvoiceDoc(templateCode, serial, no, issueDate, h.Currency, h.ExchangeRate, s.PaymentMethod,
            new EInvoiceParty(h.CompanyName, h.CompanyTax, h.CompanyAddress, h.CompanyPhone, h.CompanyEmail, null),
            new EInvoiceParty(h.PartnerName ?? "", h.BuyerTaxCode, h.PartnerAddress, h.BuyerPhone, h.BuyerEmail, h.ContactPerson),
            lines.Select(l => new EInvoiceLine(l.LineNo, l.Code, l.Name, l.Unit, sign * l.Quantity, l.UnitPrice, sign * l.Amount, l.DiscountRate,
                sign * l.DiscountAmount, l.VatRate, sign * l.VatAmount))
                .Concat(rebateLines.Select((l, k) => new EInvoiceLine(lines.Count + k + 1, l.Code, l.Name, l.Unit, l.Quantity, l.UnitPrice, l.Amount,
                    l.DiscountRate, l.DiscountAmount, l.VatRate, l.VatAmount, 3))).ToList(), note,
            rel is null ? null : rel with { Note = rel.Note ?? (rel.Kind == "replace" ? "Thay thế hoá đơn" : sign < 0 ? "Điều chỉnh giảm" : "Điều chỉnh tăng") },
            listed);
    }

    private static void EnsureValid(EInvoiceDoc d)
    {
        var errs = EInvoiceRules.Validate(d);
        if (errs.Count > 0) throw new ErpException("Hoá đơn chưa hợp lệ:\n• " + string.Join("\n• ", errs));
    }

    private static Task Event(NpgsqlConnection conn, NpgsqlTransaction? tx, long id, string action, string status, string? message, int? userId)
        => conn.ExecuteAsync("insert into einvoice_events(einvoice_id, action, status, message, user_id) values (@id, @action, @status, @message, @userId)",
            new { id, action, status, message, userId }, tx);

    private const string InvColumns = """
        id as "Id", voucher_id as "VoucherId", status as "Status", provider as "Provider", environment as "Environment",
        template_code as "TemplateCode", serial as "Serial", invoice_no as "InvoiceNo", provider_ref as "ProviderRef",
        kind as "Kind", related_id as "RelatedId", issue_date::timestamp as "IssueDate", connection_id as "ConnectionId",
        transaction_uuid as "TransactionUuid", provider_invoice_no as "ProviderInvoiceNo", provider_template as "ProviderTemplate",
        (provider_issued_at at time zone 'UTC')::timestamp as "ProviderIssuedAt", supplier_tax_code as "SupplierTaxCode",
        agreement_desc as "AgreementDesc", agreement_date::timestamp as "AgreementDate", adjust_reason as "AdjustReason", error_list_id as "ErrorListId",
        transport::text as "Transport", buyer_ack_kind as "BuyerAckKind"
        """;

    private static async Task<InvRow> Load(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, long id)
        => await conn.QuerySingleOrDefaultAsync<InvRow>($"select {InvColumns} from einvoices where id = @id and company_id = @companyId",
            new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy hoá đơn điện tử.", 404);

    /// <summary>Thông tin hoá đơn liên quan (hoá đơn bị thay thế / bị điều chỉnh) của hoá đơn kind ≠ original.</summary>
    private static async Task<EInvoiceRelation?> RelationOf(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, string kind, long? relatedId, int? reason)
    {
        if (kind == "original" || relatedId is not long rid) return null;
        var r = await Load(conn, tx, companyId, rid);
        if (r.InvoiceNo is not int n || r.IssueDate is not DateTime d) throw new ErpException("Hoá đơn liên quan chưa có số.");
        return new EInvoiceRelation(kind, r.TemplateCode, r.Serial, n, d, Reason: reason);
    }

    /// <summary>Quan hệ "xử lý nhiều hoá đơn theo bảng kê 01/BK-ĐCTT" của hoá đơn xử lý (null nếu không thuộc bảng kê).</summary>
    internal static async Task<EInvoiceListRelation?> ListRelationOf(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, int? listId)
    {
        if (listId is not int lid) return null;
        var h = await conn.QuerySingleOrDefaultAsync<(string Kind, string No, DateTime Date, short Reason)>(
            "select kind, list_no, list_date::timestamp, reason_code from einvoice_error_lists where id = @lid and company_id = @companyId", new { lid, companyId }, tx);
        if (h.Kind is null) throw new ErpException("Không tìm thấy bảng kê 01/BK-ĐCTT.", 404);
        var inv = (await conn.QueryAsync<(string T, string S, int? N, DateTime? D)>("""
            select e.template_code, e.serial, e.invoice_no, e.issue_date::timestamp from einvoice_error_list_items i join einvoices e on e.id = i.einvoice_id
            where i.list_id = @lid order by i.line_no
            """, new { lid }, tx)).ToList();
        if (inv.Any(i => i.N is null || i.D is null)) throw new ErpException("Hoá đơn trên bảng kê chưa có số.");
        return new EInvoiceListRelation(h.Kind, h.No, h.Date, h.Reason, inv.Select(i => new EInvoiceListedInvoice(i.T, i.S, i.N!.Value, i.D!.Value)).ToList());
    }

    /// <summary>Số bảng kê 01/BK-ĐCTT đang chứa hoá đơn (để chặn xử lý đơn lẻ song song).</summary>
    internal static Task<string?> ListOfInvoice(NpgsqlConnection conn, NpgsqlTransaction? tx, long einvoiceId)
        => conn.ExecuteScalarAsync<string?>("""
            select l.list_no from einvoice_error_list_items i join einvoice_error_lists l on l.id = i.list_id where i.einvoice_id = @einvoiceId limit 1
            """, new { einvoiceId }, tx);

    /// <summary>Hoá đơn đang có bản thay thế chưa phát hành (thay thế đơn lẻ hoặc theo bảng kê).</summary>
    internal const string PendingReplaceSql = """
        exists(select 1 from einvoices x where x.kind = 'replace' and x.status in ('draft', 'error')
               and (x.related_id = @id or x.error_list_id in (select list_id from einvoice_error_list_items where einvoice_id = @id)))
        """;

    /// <summary>
    /// Hoá đơn đang ở bảng kê 01/BK-ĐCTT chưa xử lý xong (chưa phát hành hoá đơn xử lý), hoặc đã thay thế / điều chỉnh theo bảng kê
    /// → không xử lý đơn lẻ song song; đã điều chỉnh theo bảng kê thì lần sau chỉ điều chỉnh (điểm a khoản 6 Điều 10 TT 91/2026/TT-BTC).
    /// </summary>
    private static async Task EnsureNotListed(NpgsqlConnection conn, NpgsqlTransaction tx, long einvoiceId, bool forReplace = false)
    {
        var l = await conn.QueryFirstOrDefaultAsync<(string No, string Kind, bool Done)?>("""
            select l.list_no, l.kind, exists(select 1 from einvoices x where x.error_list_id = l.id and x.status in ('sent','issued','accepted'))
            from einvoice_error_list_items t join einvoice_error_lists l on l.id = t.list_id where t.einvoice_id = @einvoiceId
            order by 3, l.id desc limit 1
            """, new { einvoiceId }, tx);
        if (l is not { } x) return;
        if (!x.Done) throw new ErpException($"Hoá đơn đang ở bảng kê 01/BK-ĐCTT số {x.No} — xử lý theo bảng kê (Hoá đơn › Bảng kê hoá đơn đã lập sai) hoặc bỏ hoá đơn khỏi bảng kê.", 409);
        if (forReplace && x.Kind == "adjust")
            throw new ErpException($"Hoá đơn đã điều chỉnh theo bảng kê {x.No} — lần sau tiếp tục điều chỉnh, không thay thế (điểm a khoản 6 Điều 10 TT 91/2026/TT-BTC).", 409);
    }

    /// <summary>Chứng từ đã chọn làm chứng từ điều chỉnh trên bảng kê 01/BK-ĐCTT → chỉ lập hoá đơn theo bảng kê.</summary>
    private static async Task EnsureVoucherNotListed(NpgsqlConnection conn, NpgsqlTransaction tx, long voucherId)
    {
        if (await conn.ExecuteScalarAsync<string?>("""
                select l.list_no from einvoice_error_list_items t join einvoice_error_lists l on l.id = t.list_id where t.adjust_voucher_id = @voucherId limit 1
                """, new { voucherId }, tx) is { } no)
            throw new ErpException($"Chứng từ là chứng từ điều chỉnh của bảng kê 01/BK-ĐCTT số {no} — lập hoá đơn điều chỉnh từ bảng kê.", 409);
    }

    /// <summary>Kiểm mã lý do chọn cho hoá đơn điều chỉnh / thay thế (Phụ lục XVII QĐ 1233/QĐ-CT) theo hoá đơn bị xử lý.</summary>
    private static void CheckReason(string kind, int? reason, string relatedSerial)
    {
        if (reason is int code && EInvoiceAdjustReasons.Error(kind, code, relatedSerial) is { } e) throw new ErpException(e);
    }

    /// <summary>Hoá đơn còn hiệu lực gần nhất của chứng từ (bỏ đã huỷ, đã bị thay thế).</summary>
    private static Task<InvRow?> Current(NpgsqlConnection conn, NpgsqlTransaction tx, long voucherId)
        => conn.QueryFirstOrDefaultAsync<InvRow?>(
            $"""
             select {InvColumns} from einvoices
             where (voucher_id = @voucherId or id in (select einvoice_id from einvoice_vouchers where voucher_id = @voucherId))
               and status not in ('cancelled', 'replaced') order by id desc limit 1
             """,
            new { voucherId }, tx);

    /// <summary>Các chứng từ gộp thêm (ngoài chứng từ chính) của hoá đơn, theo ngày, số chứng từ.</summary>
    internal static async Task<List<long>> Extras(NpgsqlConnection conn, NpgsqlTransaction? tx, long einvoiceId)
        => (await conn.QueryAsync<long>("""
            select x.voucher_id from einvoice_vouchers x join vouchers v on v.id = x.voucher_id
            where x.einvoice_id = @einvoiceId order by v.voucher_date, v.voucher_no
            """, new { einvoiceId }, tx)).ToList();

    /// <summary>Ghi (hoặc ghi lại) bản nháp XML chưa có số cho một hoá đơn. Hoá đơn mới gộp nhiều chứng từ: truyền <paramref name="extras"/>.</summary>
    private static async Task<long> SaveDraft(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, long? id, long voucherId,
        string kind, long? relatedId, IReadOnlyList<long>? extras = null, int? seriesId = null, int? reason = null, int? listId = null,
        EInvoiceTransport? transport = null)
    {
        // Lập lại bản nháp: giữ bảng kê đã gắn.
        if (listId is null && id is long lid0)
            listId = await conn.ExecuteScalarAsync<int?>("select error_list_id from einvoices where id = @lid0", new { lid0 }, tx);
        // Lập lại bản nháp: giữ mã lý do đã chọn.
        if (reason is null && id is long rid0)
            reason = await conn.ExecuteScalarAsync<short?>("select adjust_reason from einvoices where id = @rid0", new { rid0 }, tx);
        var s = await Settings(conn, tx, companyId);
        // Ký hiệu: chọn riêng → theo chọn; lập lại bản nháp → giữ ký hiệu của bản nháp; mới → mặc định.
        if (seriesId is int sid)
        {
            var (t, sr) = await EInvoiceSeriesEndpoints.ActiveAsync(conn, tx, companyId, sid);
            s = s with { TemplateCode = t, Serial = sr };
        }
        else if (id is long keep && await conn.QuerySingleOrDefaultAsync<(string T, string S)>(
                     "select template_code, serial from einvoices where id = @keep", new { keep }, tx) is { T: not null } cur)
            s = s with { TemplateCode = cur.T, Serial = cur.S };
        // Phiếu xuất kho điện tử (176): phiếu chuyển kho → ký hiệu mẫu 6 (thay thế: ký hiệu của phiếu bị thay thế; mới: theo loại phiếu), thông tin vận chuyển.
        var stock = await IsStockVoucher(conn, tx, voucherId);
        if (stock)
        {
            if (seriesId is null && id is null)
            {
                if (relatedId is long rs && await conn.QuerySingleOrDefaultAsync<(string T, string S)>(
                        "select template_code, serial from einvoices where id = @rs", new { rs }, tx) is { T: not null } rser)
                    s = s with { TemplateCode = rser.T, Serial = rser.S };
                else
                {
                    var src = await StockSource(conn, tx, companyId, voucherId);
                    var (st, ss) = await StockSeriesAsync(conn, tx, companyId, AgencyWarehouse(src.To));
                    s = s with { TemplateCode = st, Serial = ss };
                }
            }
            if (transport is null && (id ?? relatedId) is long tid)
                transport = ParseTransport(await conn.ExecuteScalarAsync<string?>("select transport::text from einvoices where id = @tid", new { tid }, tx));
            if (transport is null) throw new ErpException("Nhập thông tin vận chuyển của phiếu xuất kho (Hoá đơn › Phiếu xuất kho điện tử).");
        }
        if (id is long cur0 && await conn.ExecuteScalarAsync<bool>("select transaction_uuid is not null from einvoices where id = @cur0", new { cur0 }, tx))
            throw new ErpException("Lần phát hành trước chưa rõ kết quả — bấm Phát hành lại (phần mềm tra theo mã giao dịch) trước khi lập lại hoá đơn.", 409);
        var cn = await EInvoiceConnectionEndpoints.ForSeriesAsync(conn, tx, companyId, s.TemplateCode, s.Serial);
        s = s with { Provider = cn?.Provider ?? "none", Environment = cn?.Environment ?? "test" };
        var rel = await RelationOf(conn, tx, companyId, kind, relatedId, reason);
        var listed = await ListRelationOf(conn, tx, companyId, listId);
        if (id is long existing) extras = await Extras(conn, tx, existing);
        string xml;
        decimal total;
        if (stock)
        {
            var sd = await LoadStockDoc(conn, tx, companyId, voucherId, s.TemplateCode, s.Serial, null, DateTime.Today, transport!, rel);
            EnsureValid(sd);
            xml = EInvoiceRules.ToText(EInvoiceStockRules.BuildXml(sd));
            total = sd.Total;
        }
        else
        {
            var doc = await LoadDoc(conn, tx, companyId, voucherId, s, s.TemplateCode, s.Serial, null, DateTime.Today, rel, extras, listed);
            EnsureValid(doc);
            xml = EInvoiceRules.ToText(EInvoiceRules.BuildXml(doc));
            total = doc.TotalPayment;
        }
        var p = new { companyId, voucherId, s.Provider, s.Environment, s.TemplateCode, s.Serial, xml, sha = EInvoiceRules.Sha256(xml),
            total, userId, kind, relatedId, id, cid = cn?.Id, reason = kind == "original" || listId is not null ? null : (short?)reason, listId,
            transport = transport is null ? null : JsonSerializer.Serialize(transport, TransportJson) };
        if (id is not null)
            await conn.ExecuteAsync("""
                update einvoices set status = 'draft', provider = @Provider, environment = @Environment, template_code = @TemplateCode, serial = @Serial,
                       xml = @xml, xml_sha256 = @sha, total_payment = @total, error = null, connection_id = @cid, adjust_reason = @reason,
                       transport = coalesce(@transport::jsonb, transport), updated_at = now() where id = @id
                """, p, tx);
        else
        {
            id = await conn.ExecuteScalarAsync<long>("""
                insert into einvoices(company_id, voucher_id, provider, environment, template_code, serial, xml, xml_sha256, total_payment, created_by, kind, related_id,
                    connection_id, adjust_reason, error_list_id, transport)
                values (@companyId, @voucherId, @Provider, @Environment, @TemplateCode, @Serial, @xml, @sha, @total, @userId, @kind, @relatedId, @cid, @reason, @listId,
                    @transport::jsonb)
                returning id
                """, p, tx);
            foreach (var x in extras ?? [])
                await conn.ExecuteAsync("insert into einvoice_vouchers(einvoice_id, voucher_id) values (@id, @x)", new { id, x }, tx);
        }
        await Event(conn, tx, id.Value, "prepare", "draft", kind == "original" ? (stock ? EInvoiceStockRules.Title(s.Serial) : null)
            : (kind == "replace" ? (stock ? "Phiếu xuất kho thay thế" : "Hoá đơn thay thế") : "Hoá đơn điều chỉnh") + (listed is null ? "" : " theo " + listed.Label), userId);
        return id.Value;
    }

    /// <summary>Lập (hoặc lập lại) bản nháp XML chưa có số cho chứng từ (giữ nguyên loại của bản nháp đang có). Trả id hoá đơn điện tử.</summary>
    public async Task<long> PrepareAsync(int companyId, int userId, long voucherId, int? seriesId = null)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var live = await Current(conn, tx, voucherId);
        if (live is null && await conn.ExecuteScalarAsync<bool>("select invoice_external from vouchers where id = @voucherId", new { voucherId }, tx))
            throw new ErpException("Hoá đơn này đã xuất ngoài phần mềm (nhập từ tệp XML hoá đơn điện tử) — không phát hành lại.", 409);
        long id;
        if (live is { } l)
        {
            if (LiveIssued.Contains(l.Status))
            {
                // Hoá đơn đã phát hành nhưng đang có bản nháp thay thế → lập lại bản thay thế đó.
                // (cả bản thay thế nhiều hoá đơn theo bảng kê 01/BK-ĐCTT có chứng từ này).
                var pending = await conn.QueryFirstOrDefaultAsync<long?>("""
                    select x.id from einvoices x where x.kind = 'replace' and x.status in ('draft', 'error')
                      and (x.related_id = @id or x.error_list_id in (select list_id from einvoice_error_list_items where einvoice_id = @id))
                    order by x.id desc limit 1
                    """, new { id = l.Id }, tx);
                if (pending is not long pid) throw new ErpException("Hoá đơn này đã phát hành hoá đơn điện tử.", 409);
                var pr = await Load(conn, tx, companyId, pid);
                id = await SaveDraft(conn, tx, companyId, userId, pid, pr.VoucherId, "replace", pr.RelatedId, seriesId: seriesId);
            }
            else id = await SaveDraft(conn, tx, companyId, userId, l.Id, l.VoucherId, l.Kind, l.RelatedId, seriesId: seriesId);
        }
        else
        {
            await EnsureVoucherNotListed(conn, tx, voucherId);
            id = await SaveDraft(conn, tx, companyId, userId, null, voucherId, "original", null, seriesId: seriesId);
        }
        await tx.CommitAsync();
        return id;
    }

    /// <summary>
    /// Lập một hoá đơn (bản nháp) cho nhiều chứng từ bán hàng: HD đã ghi sổ, cùng khách hàng, loại tiền, tỷ giá, chưa có hoá đơn (nháp / đã phát hành / xuất ngoài).
    /// Chứng từ chính = chứng từ sớm nhất. Lập lại / phát hành / huỷ từ bất kỳ chứng từ nào của hoá đơn.
    /// </summary>
    public async Task<long> PrepareCombinedAsync(int companyId, int userId, IReadOnlyList<long> voucherIds)
    {
        var ids = voucherIds.Distinct().ToList();
        if (ids.Count < 2) throw new ErpException("Chọn ít nhất hai chứng từ bán hàng để lập hoá đơn gộp.");
        if (ids.Count > 200) throw new ErpException("Gộp tối đa 200 chứng từ một hoá đơn.");
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var vs = (await conn.QueryAsync<(long Id, string No, DateTime Date, bool External)>("""
            select id, voucher_no, voucher_date::timestamp, invoice_external from vouchers where id = any(@ids) and company_id = @companyId
            order by voucher_date, voucher_no
            """, new { ids = ids.ToArray(), companyId }, tx)).ToList();
        if (vs.Count != ids.Count) throw new ErpException("Có chứng từ không thuộc đơn vị đang làm việc.", 404);
        foreach (var v in vs)
        {
            if (v.External) throw new ErpException($"Chứng từ {v.No} đã có hoá đơn xuất ngoài phần mềm.", 409);
            if (await Current(conn, tx, v.Id) is { } cur)
                throw new ErpException(LiveIssued.Contains(cur.Status) ? $"Chứng từ {v.No} đã phát hành hoá đơn điện tử."
                                                                       : $"Chứng từ {v.No} đang có bản nháp hoá đơn — bỏ bản nháp trước.", 409);
            await EnsureVoucherNotListed(conn, tx, v.Id);
        }
        var id = await SaveDraft(conn, tx, companyId, userId, null, vs[0].Id, "original", null, vs.Skip(1).Select(v => v.Id).ToList());
        await tx.CommitAsync();
        return id;
    }

    /// <summary>
    /// Lập hoá đơn thay thế cho hoá đơn đã phát hành: bản nháp mới trên cùng chứng từ; chứng từ được mở để sửa tới khi phát hành
    /// bản thay thế; phát hành xong hoá đơn cũ chuyển "đã bị thay thế".
    /// </summary>
    public async Task<long> PrepareReplaceAsync(int companyId, int userId, long originalId, int? reason = null)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var o = await Load(conn, tx, companyId, originalId);
        if (o.Kind == "adjust") throw new ErpException("Không thay thế hoá đơn điều chỉnh — lập hoá đơn điều chỉnh khác.");
        if (!LiveIssued.Contains(o.Status)) throw new ErpException("Chỉ thay thế hoá đơn đã phát hành, còn hiệu lực.", 409);
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from einvoices where related_id = @originalId and status <> 'cancelled')",
                new { originalId }, tx))
            throw new ErpException("Hoá đơn này đã có hoá đơn thay thế hoặc điều chỉnh.", 409);
        await EnsureNotListed(conn, tx, originalId, forReplace: true);
        CheckReason("replace", reason, o.Serial);
        var id = await SaveDraft(conn, tx, companyId, userId, null, o.VoucherId, "replace", originalId, await Extras(conn, tx, originalId),
            reason: reason ?? EInvoiceAdjustReasons.Default("replace", o.Serial));
        await tx.CommitAsync();
        return id;
    }

    /// <summary>
    /// Lập hoá đơn điều chỉnh từ chứng từ HD (điều chỉnh tăng) hoặc TL (điều chỉnh giảm) cho một hoá đơn đã phát hành.
    /// TL không chỉ rõ: tự tìm hoá đơn điện tử của chứng từ HD mà dòng trả lại chỉ tới.
    /// </summary>
    public async Task<long> PrepareAdjustAsync(int companyId, int userId, long voucherId, long? relatedId, int? reason = null)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var v = await conn.QuerySingleOrDefaultAsync<(string Type, int? PartnerId)>(
            "select voucher_type, partner_id from vouchers where id = @voucherId and company_id = @companyId", new { voucherId, companyId }, tx);
        if (v.Type is null) throw new ErpException("Không tìm thấy chứng từ.", 404);
        if (v.Type == "CK") throw new ErpException("Phiếu xuất kho điện tử không lập điều chỉnh — lập phiếu thay thế.");
        if (await conn.ExecuteScalarAsync<string?>("select h.voucher_no from vouchers r join vouchers h on h.id = r.rebate_invoice_id where r.id = @voucherId",
                new { voucherId }, tx) is { } hd)
            throw new ErpException($"Chiết khấu thương mại này trừ trên hoá đơn bán {hd} — thể hiện trên hoá đơn điện tử của hoá đơn đó, không lập hoá đơn điều chỉnh riêng.");
        if (relatedId is null && v.Type == "TL")
        {
            var found = (await conn.QueryAsync<long>("""
                select distinct e.id from trade_lines t join trade_lines s on s.id = t.source_line_id
                join einvoices e on (e.voucher_id = s.voucher_id or e.id in (select einvoice_id from einvoice_vouchers where voucher_id = s.voucher_id))
                                and e.status in ('sent','issued','accepted') and e.kind <> 'adjust'
                where t.voucher_id = @voucherId
                """, new { voucherId }, tx)).ToList();
            if (found.Count > 1) throw new ErpException("Hàng trả lại thuộc nhiều hoá đơn — chọn hoá đơn cần điều chỉnh.");
            relatedId = found.Count == 1 ? found[0]
                : throw new ErpException("Không tìm thấy hoá đơn điện tử gốc (chứng từ trả lại không chỉ ra hoá đơn bán) — chọn hoá đơn cần điều chỉnh.");
        }
        if (relatedId is not long rid) throw new ErpException("Chọn hoá đơn cần điều chỉnh.");
        var o = await Load(conn, tx, companyId, rid);
        if (IsStock(o.TemplateCode)) throw new ErpException("Phiếu xuất kho điện tử lập sai: lập phiếu thay thế (sửa phiếu chuyển kho rồi phát hành phiếu thay thế).");
        if (o.Kind == "adjust") throw new ErpException("Chọn hoá đơn gốc (hoặc hoá đơn thay thế), không chọn hoá đơn điều chỉnh.");
        if (!LiveIssued.Contains(o.Status)) throw new ErpException("Hoá đơn cần điều chỉnh phải còn hiệu lực (đã phát hành, chưa huỷ / thay thế).", 409);
        if (o.VoucherId == voucherId || (await Extras(conn, tx, o.Id)).Contains(voucherId)) throw new ErpException("Hoá đơn điều chỉnh lập từ chứng từ khác (HD bổ sung hoặc TL), không từ chính chứng từ của hoá đơn gốc.");
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from einvoices where related_id = @rid and kind = 'replace' and status <> 'cancelled')", new { rid }, tx))
            throw new ErpException("Hoá đơn đang được thay thế — điều chỉnh trên hoá đơn thay thế.", 409);
        await EnsureNotListed(conn, tx, rid);
        var origPartner = await conn.ExecuteScalarAsync<int?>("select partner_id from vouchers where id = @id", new { id = o.VoucherId }, tx);
        if (origPartner != v.PartnerId) throw new ErpException("Chứng từ điều chỉnh phải cùng khách hàng với hoá đơn gốc.");
        if (await Current(conn, tx, voucherId) is { } cur)
            throw new ErpException(LiveIssued.Contains(cur.Status) ? "Chứng từ này đã phát hành hoá đơn điện tử." : "Chứng từ này đang có bản nháp hoá đơn — bỏ bản nháp trước.", 409);
        await EnsureVoucherNotListed(conn, tx, voucherId);
        CheckReason("adjust", reason, o.Serial);
        // Mặc định: chứng từ trả lại hàng (TL) → 5 (trả lại hàng hoá), còn lại → 13 (hoá đơn đã lập sai).
        var id = await SaveDraft(conn, tx, companyId, userId, null, voucherId, "adjust", rid,
            reason: reason ?? EInvoiceAdjustReasons.Default("adjust", o.Serial, isReturn: v.Type == "TL"));
        await tx.CommitAsync();
        return id;
    }

    /// <summary>
    /// Phát hành: khoá theo đơn vị (cấp số liên tục), dựng lại XML từ chứng từ, gửi nhà cung cấp. Ngày lập: hôm nay hoặc ngày chọn
    /// (không sau hôm nay, không trước hoá đơn đã cấp số gần nhất của ký hiệu — số hoá đơn tăng theo ngày).
    /// Nhà cung cấp báo lỗi → trạng thái "error" (giữ lỗi để sửa rồi phát hành lại).
    /// </summary>
    public async Task<object> IssueAsync(int companyId, int userId, long id, DateTime? issueDate, CancellationToken ct, int? seriesId = null,
        string? agreementDesc = null, DateTime? agreementDate = null, string? ackKindIn = null)
    {
        await using var conn = await db.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await conn.ExecuteAsync("select pg_advisory_xact_lock(@k)", new { k = LockBase + companyId }, tx);
        var inv = await Load(conn, tx, companyId, id);
        if (inv.Status is not ("draft" or "error")) throw new ErpException("Chỉ phát hành được hoá đơn đang ở bản nháp hoặc bị lỗi.", 409);
        var s = await Settings(conn, tx, companyId);
        // Lần gửi trước chưa rõ kết quả (còn mã giao dịch): giữ nguyên ký hiệu, ngày lập — tra theo mã giao dịch trước khi gửi lại.
        var pending = inv.TransactionUuid is not null;
        if (pending && seriesId is not null) throw new ErpException("Hoá đơn đang chờ xác nhận lần gửi trước — không đổi ký hiệu.", 409);
        // Ký hiệu của bản nháp (chọn khi lập) hoặc chọn lại khi phát hành.
        var (tplCode, serialCode) = seriesId is int sid ? await EInvoiceSeriesEndpoints.ActiveAsync(conn, tx, companyId, sid) : (inv.TemplateCode, inv.Serial);
        s = s with { TemplateCode = tplCode, Serial = serialCode };
        var cn = pending && inv.ConnectionId is int pc ? await EInvoiceConnectionEndpoints.ByIdAsync(conn, tx, companyId, pc)
            : await EInvoiceConnectionEndpoints.ForSeriesAsync(conn, tx, companyId, s.TemplateCode, s.Serial);
        if (cn is { IsActive: false }) throw new ErpException($"Kết nối \"{cn.Name}\" đã ngừng dùng — chọn kết nối khác cho ký hiệu {s.TemplateCode}{s.Serial}.");
        var provider = ProviderOf(cn, "none");
        s = s with { Provider = provider.Code, Environment = cn?.Environment ?? "test" };
        if (provider.TestOnly && s.Environment != "test") throw new ErpException("Nhà cung cấp giả lập chỉ dùng ở môi trường thử.");
        var series = await conn.QuerySingleOrDefaultAsync<(string? Tpl, string? Type)>(
            "select provider_template, provider_invoice_type from einvoice_series where company_id = @companyId and template_code = @TemplateCode and serial = @Serial",
            new { companyId, s.TemplateCode, s.Serial }, tx);
        if (provider.NeedsProviderTemplate && string.IsNullOrWhiteSpace(series.Tpl))
            throw new ErpException($"Ký hiệu {s.TemplateCode}{s.Serial} chưa khai mã mẫu trên hệ thống nhà cung cấp (Hoá đơn › Mẫu số, ký hiệu hoá đơn).");
        // Một ký hiệu cấp số trên một hệ thống: không phát hành tiếp qua nhà cung cấp / kết nối khác với các hoá đơn đã cấp số.
        var other = await conn.QueryFirstOrDefaultAsync<string?>("""
            select coalesce(c.name, e.provider) from einvoices e left join einvoice_connections c on c.id = e.connection_id
            where e.company_id = @companyId and e.template_code = @TemplateCode and e.serial = @Serial and e.invoice_no is not null and e.id <> @id
              and (e.provider <> @Provider or coalesce(e.connection_id, 0) <> coalesce(@cid, coalesce(e.connection_id, 0)))
            limit 1
            """, new { companyId, s.TemplateCode, s.Serial, id, s.Provider, cid = cn?.Id }, tx);
        if (other is not null)
            throw new ErpException($"Ký hiệu {s.TemplateCode}{s.Serial} đã cấp số qua kết nối \"{other}\" — mỗi ký hiệu chỉ phát hành qua một kết nối (dùng ký hiệu khác).", 409);
        var last = await conn.QuerySingleAsync<(int No, DateTime? Date)>("""
            select coalesce(max(invoice_no), 0), max(issue_date)::timestamp from einvoices
            where company_id = @companyId and template_code = @TemplateCode and serial = @Serial and invoice_no is not null
            """, new { companyId, s.TemplateCode, s.Serial }, tx);
        var next = last.No + 1;
        var today = DateTime.Today;
        var date = pending && inv.ProviderIssuedAt is DateTime pa
            ? new DateTimeOffset(DateTime.SpecifyKind(pa, DateTimeKind.Utc)).ToOffset(ViettelSInvoiceProvider.VnOffset).Date
            : (issueDate ?? today).Date;
        if (date > today) throw new ErpException("Ngày lập hoá đơn không được sau hôm nay.");
        if (last.Date is DateTime ld && date < ld.Date)
            throw new ErpException($"Ký hiệu {s.TemplateCode}{s.Serial} đã cấp số {last.No} ngày {ld:dd'/'MM'/'yyyy}: ngày lập hoá đơn mới không được trước ngày đó.");
        InvRow? related = null;
        if (inv.RelatedId is long relId)
        {
            related = await Load(conn, tx, companyId, relId);
            if (!LiveIssued.Contains(related.Status)) throw new ErpException("Hoá đơn liên quan không còn hiệu lực (đã huỷ hoặc đã bị thay thế).", 409);
            // Thay thế / điều chỉnh gửi cùng hệ thống đã phát hành hoá đơn gốc (nhà cung cấp, kết nối).
            if (related.Provider != provider.Code || (related.ConnectionId is int rc && cn is not null && rc != cn.Id))
                throw new ErpException("Hoá đơn bị thay thế / điều chỉnh phát hành qua kết nối khác — chọn ký hiệu dùng cùng kết nối với hoá đơn đó.", 409);
        }
        // Thay thế / điều chỉnh cho nhiều hoá đơn theo bảng kê 01/BK-ĐCTT (174).
        var listed = await ListRelationOf(conn, tx, companyId, inv.ErrorListId);
        if (listed is not null && inv.ErrorListId is int elid) await CheckListedIssueAsync(conn, tx, elid, provider, cn?.Id, listed, date);
        // Thông báo ngừng / tạm ngừng sử dụng hoá đơn của cơ quan thuế (01/TB-NSD) đang hiệu lực tại thời điểm lập → không phát hành (179).
        if (await EInvoiceTaxNoticeEndpoints.StopErrorAsync(conn, tx, companyId, date == today ? DateTime.Now : date.AddDays(1).AddSeconds(-1), s.Serial) is { } stopErr)
            throw new ErpException(stopErr, 409);
        // Phiếu xuất kho điện tử (176): dựng từ phiếu chuyển kho + thông tin vận chuyển; nhà cung cấp phải hỗ trợ gửi phiếu xuất kho.
        var stock = await IsStockVoucher(conn, tx, inv.VoucherId);
        // Căn cứ với người mua (thay thế / điều chỉnh): nhập khi phát hành, giữ cho lần phát hành lại. Hoá đơn lập sai (lý do 13 / 14) bắt buộc có
        // văn bản thoả thuận / thông báo người mua (điểm b khoản 1 Điều 10 TT 91/2026), trừ ký hiệu chuyển theo bảng tổng hợp (điểm a.1).
        var agDesc = string.IsNullOrWhiteSpace(agreementDesc) ? inv.AgreementDesc : agreementDesc.Trim();
        var agDate = agreementDate?.Date ?? inv.AgreementDate;
        var ackKind = inv.Kind == "original" ? null : BuyerAckRules.KindOf(string.IsNullOrWhiteSpace(ackKindIn) ? inv.BuyerAckKind : ackKindIn, agDesc);
        if (agDate > today) throw new ErpException("Ngày văn bản thoả thuận không được sau hôm nay.");
        if (inv.Kind != "original")
        {
            int? reason = inv.ErrorListId is int lr
                ? await conn.ExecuteScalarAsync<int>("select reason_code from einvoice_error_lists where id = @lr", new { lr }, tx)
                : inv.AdjustReason is short ar ? ar : related is null ? null : EInvoiceAdjustReasons.Default(inv.Kind, related.Serial);
            var summary = await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from einvoice_series where company_id = @companyId and summary_transfer
                  and ((template_code = @TemplateCode and serial = @Serial) or (template_code = @rt and serial = @rs)))
                """, new { companyId, s.TemplateCode, s.Serial, rt = related?.TemplateCode, rs = related?.Serial }, tx);
            if (BuyerAckRules.Error(BuyerAckRules.Required(inv.Kind, reason, stock, summary), ackKind, agDesc, agDate, date, related?.IssueDate) is { } ackErr)
                throw new ErpException(ackErr);
        }
        else if (agDesc is { Length: > 255 }) throw new ErpException("Văn bản thoả thuận tối đa 255 ký tự.");
        if (inv.Kind != "original" && provider.NeedsAgreement && (agDesc is null || agDate is null))
            throw new ErpException("Nhập văn bản thoả thuận giữa người bán và người mua (tên / số văn bản, ngày) cho hoá đơn thay thế / điều chỉnh.");
        var rel = await RelationOf(conn, tx, companyId, inv.Kind, inv.RelatedId, inv.AdjustReason);
        var extras = await Extras(conn, tx, id);
        EInvoiceStockDoc? stockDoc = null;
        EInvoiceDoc doc;
        string xml;
        if (stock)
        {
            if (!provider.SupportsStockTransfer)
                throw new ErpException($"Nhà cung cấp \"{provider.Name}\" chưa hỗ trợ gửi phiếu xuất kho điện tử qua phần mềm (chưa có tài liệu tích hợp) — lập phiếu trên hệ thống của nhà cung cấp.", 409);
            var tr = ParseTransport(inv.Transport) ?? throw new ErpException("Phiếu xuất kho chưa có thông tin vận chuyển — lập lại phiếu.");
            stockDoc = await LoadStockDoc(conn, tx, companyId, inv.VoucherId, s.TemplateCode, s.Serial, null, date, tr, rel);
            EnsureValid(stockDoc);
            xml = EInvoiceRules.ToText(EInvoiceStockRules.BuildXml(stockDoc));
            doc = Shell(stockDoc);
        }
        else
        {
            doc = await LoadDoc(conn, tx, companyId, inv.VoucherId, s, s.TemplateCode, s.Serial, null, date, rel, extras, listed);
            EnsureValid(doc);
            xml = EInvoiceRules.ToText(EInvoiceRules.BuildXml(doc));
        }
        // Thời điểm lập gửi nhà cung cấp: hôm nay → lúc gửi; ngày trước → cuối ngày đó (giờ Việt Nam; số hoá đơn tăng theo thời điểm).
        var issuedAt = pending && inv.ProviderIssuedAt is DateTime keep ? new DateTimeOffset(DateTime.SpecifyKind(keep, DateTimeKind.Utc))
            : date == today ? DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            : new DateTimeOffset(date.AddDays(1).AddSeconds(-1), ViettelSInvoiceProvider.VnOffset);
        var uuid = inv.TransactionUuid ?? Guid.NewGuid().ToString();
        var connection = cn is null ? new EInvoiceConnection(s.Environment, null, null, null) : EInvoiceConnectionEndpoints.ToConnection(cn);
        var supplier = cn?.SupplierTaxCode ?? doc.Seller.TaxCode;
        // Trạng thái thanh toán gửi kèm (nhà cung cấp có theo dõi; hoá đơn gốc / thay thế): theo sổ tại lúc phát hành.
        bool? paid = !stock && provider.SupportsPaymentStatus && inv.Kind is "original" or "replace"
            ? (await PaidMapAsync(conn, companyId, [id])).GetValueOrDefault(id) : null;

        EInvoiceIssueResult r;
        try
        {
            EInvoiceIssueResult? found = null;
            if (pending)
            {
                found = await provider.FindAsync(inv.Ref with { TransactionUuid = uuid, SupplierTaxCode = supplier, IssuedAt = issuedAt }, connection, ct);
                if (found is not null) await Event(conn, tx, id, "find", found.Status, found.Message, userId);
            }
            r = found ?? await provider.IssueAsync(new EInvoiceIssueRequest(doc, xml, next, connection, uuid, series.Tpl, series.Type, issuedAt,
                related?.Ref, agDesc, agDate, paid ?? false), ct);
        }
        catch (ErpException e)
        {
            // Lỗi đường truyền: giữ mã giao dịch + thời điểm lập để lần sau tra trước, không lập trùng. Nhà cung cấp từ chối: bỏ mã, lần sau gửi mới.
            var uncertain = e is EInvoiceUncertainException;
            await conn.ExecuteAsync("""
                update einvoices set status = 'error', error = @msg, provider = @Provider, environment = @Environment, connection_id = @cid,
                       template_code = @TemplateCode, serial = @Serial, transaction_uuid = @uuid, provider_issued_at = @at, provider_template = @tpl,
                       supplier_tax_code = @supplier, agreement_desc = @agDesc, agreement_date = @agDate, buyer_ack_kind = @ackKind, updated_at = now()
                where id = @id
                """, new { msg = e.Message, s.Provider, s.Environment, cid = cn?.Id, s.TemplateCode, s.Serial, uuid = uncertain ? uuid : null,
                    at = uncertain ? issuedAt.UtcDateTime : (DateTime?)null, tpl = series.Tpl, supplier, agDesc, agDate, ackKind, id }, tx);
            await Event(conn, tx, id, "issue", "error", e.Message, userId);
            await tx.CommitAsync(ct);
            throw;
        }
        if (r.Status is not ("sent" or "issued" or "accepted")) throw new ErpException("Nhà cung cấp trả trạng thái không hợp lệ: " + r.Status);
        var no = r.InvoiceNo;
        var issued = (r.IssueDate ?? date).Date;
        if (no is int taken && await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from einvoices where company_id = @companyId and template_code = @TemplateCode and serial = @Serial and invoice_no = @taken and id <> @id)
                """, new { companyId, s.TemplateCode, s.Serial, taken, id }, tx))
        {
            // Nhà cung cấp cấp số trùng số đã có trong phần mềm (ký hiệu từng dùng nơi khác): vẫn ghi nhận kết quả để không mất hoá đơn đã lập.
            await conn.ExecuteAsync("""
                update einvoices set status = 'error', provider = @Provider, connection_id = @cid, transaction_uuid = @uuid, provider_issued_at = @at,
                       provider_invoice_no = @pno, provider_template = @tpl, supplier_tax_code = @supplier, provider_ref = @ref, lookup_code = @lookup,
                       error = @msg, updated_at = now() where id = @id
                """, new { s.Provider, cid = cn?.Id, uuid, at = issuedAt.UtcDateTime, pno = r.ProviderInvoiceNo, tpl = series.Tpl, supplier, @ref = r.ProviderRef,
                    lookup = r.LookupCode, msg = $"Nhà cung cấp đã lập hoá đơn số {r.ProviderInvoiceNo ?? taken.ToString()} nhưng số này đã có trong phần mềm — kiểm tra ký hiệu, liên hệ quản trị.", id }, tx);
            await Event(conn, tx, id, "issue", "error", $"Trùng số {taken}", userId);
            await tx.CommitAsync(ct);
            throw new ErpException($"Nhà cung cấp cấp số {taken} trùng số đã có trong phần mềm cho ký hiệu {s.TemplateCode}{s.Serial}.", 409);
        }
        var finalXml = r.SignedXml ?? (no is int n
            ? EInvoiceRules.ToText(stockDoc is not null ? EInvoiceStockRules.BuildXml(stockDoc with { InvoiceNo = n, IssueDate = issued })
                                                        : EInvoiceRules.BuildXml(doc with { InvoiceNo = n, IssueDate = issued }))
            : xml);
        await conn.ExecuteAsync("""
            update einvoices set status = @Status, provider = @Provider, environment = @Environment, template_code = @TemplateCode, serial = @Serial,
                   invoice_no = @no, issue_date = @issued, lookup_code = @LookupCode, tax_auth_code = @TaxAuthCode, provider_ref = @ProviderRef,
                   xml = @finalXml, xml_sha256 = @sha, total_payment = @total, error = null, connection_id = @cid,
                   transaction_uuid = @uuid, provider_invoice_no = @pno, provider_template = @tpl, provider_issued_at = @at, supplier_tax_code = @supplier,
                   agreement_desc = @agDesc, agreement_date = @agDate, buyer_ack_kind = @ackKind, provider_paid = @paid, provider_paid_at = case when @paid::boolean is null then null else now() end,
                   updated_at = now()
            where id = @id
            """, new { paid, r.Status, s.Provider, s.Environment, s.TemplateCode, s.Serial, no, issued, r.LookupCode, r.TaxAuthCode,
                r.ProviderRef, finalXml, sha = EInvoiceRules.Sha256(finalXml), total = doc.TotalPayment, id, cid = cn?.Id,
                uuid = provider.Code is "none" or "sandbox" ? null : uuid, pno = r.ProviderInvoiceNo, tpl = series.Tpl,
                at = provider.Code is "none" or "sandbox" ? (DateTime?)null : (r.IssuedAt ?? issuedAt).UtcDateTime, supplier, agDesc, agDate, ackKind }, tx);
        // Ghi số hoá đơn lên chứng từ để sổ sách, bảng kê thuế dùng đúng số (phiếu xuất kho: không ghi lên phiếu chuyển kho — không phải hoá đơn bán).
        if (no is not null && !stock)
            await conn.ExecuteAsync("update vouchers set invoice_series = @serial, invoice_no = @no, invoice_date = @issued where id = any(@vids)",
                new { serial = s.TemplateCode + s.Serial, no = no.Value.ToString("00000000"), issued, vids = extras.Prepend(inv.VoucherId).ToArray() }, tx);
        // Hoá đơn thay thế đã phát hành → hoá đơn cũ hết hiệu lực.
        if (inv.Kind == "replace" && inv.RelatedId is long oldId)
        {
            await conn.ExecuteAsync("update einvoices set status = 'replaced', updated_at = now() where id = @oldId", new { oldId }, tx);
            await Event(conn, tx, oldId, "replaced", "replaced", $"Bị thay thế bởi hoá đơn {s.Serial} số {no}", userId);
        }
        if (inv.Kind == "replace" && listed is not null && inv.ErrorListId is int lid)
        {
            var olds = (await conn.QueryAsync<long>("select einvoice_id from einvoice_error_list_items where list_id = @lid", new { lid }, tx)).ToList();
            await conn.ExecuteAsync("update einvoices set status = 'replaced', updated_at = now() where id = any(@olds)", new { olds = olds.ToArray() }, tx);
            foreach (var oid in olds)
                await Event(conn, tx, oid, "replaced", "replaced", $"Bị thay thế bởi hoá đơn {s.Serial} số {no} theo {listed.Label}", userId);
        }
        await Event(conn, tx, id, "issue", r.Status, r.Message, userId);
        await Audit.WriteAsync(conn, tx, companyId, userId, "einvoice.issue", "einvoices", id, $"{inv.Kind} {s.Serial} {no}");
        await tx.CommitAsync(ct);
        // Lấy bản XML có chữ ký từ nhà cung cấp để lưu trữ; lỗi không làm hỏng việc phát hành (Làm mới để lấy lại).
        await FetchProviderFilesAsync(conn, companyId, userId, id, ct);
        // Thiết lập tự gửi email (133): gửi người mua ngay sau khi phát hành; lỗi gửi không làm hỏng việc phát hành.
        string? emailed = null, emailError = null;
        var autoEmail = !stock && await conn.ExecuteScalarAsync<bool>(
            "select coalesce((select auto_email from einvoice_settings where company_id = @companyId), false)", new { companyId });
        // Trả kết nối trước khi gửi thư (EmailAsync tự mở kết nối) — không giữ hai kết nối cùng lúc.
        await tx.DisposeAsync();
        await conn.DisposeAsync();
        if (autoEmail)
        {
            try
            {
                emailed = await EmailAsync(companyId, userId, id, null, ct);
            }
            catch (ErpException e)
            {
                emailError = e.Message;
                await using var ec = await db.OpenAsync(CancellationToken.None);
                await Event(ec, null, id, "email", "error", e.Message, userId);
            }
        }
        return new { id, status = r.Status, invoice_no = no, serial = s.Serial, issue_date = issued, lookup_code = r.LookupCode, message = r.Message,
            emailed, email_error = emailError, provider_invoice_no = r.ProviderInvoiceNo };
    }

    public async Task<object> RefreshAsync(int companyId, int userId, long id, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var inv = await Load(conn, null, companyId, id);
        if (!LiveIssued.Contains(inv.Status)) return new { status = inv.Status };
        var (status, message) = await RefreshStatusAsync(conn, companyId, userId, inv, ct);
        return new { status, message };
    }

    /// <summary>Tra trạng thái (tiến trình nền: <paramref name="userId"/> null). Trả trạng thái sau khi tra.</summary>
    private static async Task<string> RefreshCoreAsync(NpgsqlConnection conn, int companyId, int? userId, long id, CancellationToken ct)
    {
        var inv = await Load(conn, null, companyId, id);
        return LiveIssued.Contains(inv.Status) ? (await RefreshStatusAsync(conn, companyId, userId, inv, ct)).Status : inv.Status;
    }

    private static async Task<(string Status, string? Message)> RefreshStatusAsync(NpgsqlConnection conn, int companyId, int? userId, InvRow inv, CancellationToken ct)
    {
        var id = inv.Id;
        var cn = await ConnectionOf(conn, null, companyId, inv);
        var r = await ProviderOf(cn, inv.Provider).GetStatusAsync(inv.Ref,
            cn is null ? new EInvoiceConnection(inv.Environment, null, null, null) : EInvoiceConnectionEndpoints.ToConnection(cn), ct);
        // Trạng thái đổi, hoặc cùng trạng thái nhưng nhà cung cấp trả thêm số / mã cơ quan thuế → cập nhật.
        if (r.Status is "sent" or "issued" or "accepted" && (r.Status != inv.Status || r.TaxAuthCode is not null || r.InvoiceNo is not null))
        {
            await conn.ExecuteAsync("""
                update einvoices set status = @Status, invoice_no = coalesce(@InvoiceNo, invoice_no), lookup_code = coalesce(@LookupCode, lookup_code),
                       tax_auth_code = coalesce(@TaxAuthCode, tax_auth_code), updated_at = now() where id = @id
                """, new { r.Status, r.InvoiceNo, r.LookupCode, r.TaxAuthCode, id });
            // Tiến trình nền chỉ ghi lịch sử khi trạng thái đổi.
            if (userId is not null || r.Status != inv.Status) await Event(conn, null, id, "refresh", r.Status, r.Message, userId);
            // Vừa đổi trạng thái (có mã CQT) → lấy lại XML / PDF mang mã; không thì chỉ lấy tệp còn thiếu.
            await FetchProviderFilesAsync(conn, companyId, userId, id, ct, force: r.Status != inv.Status);
            return (r.Status, r.Message);
        }
        // Người dùng tra: lịch sử truyền nhận ghi cả lần hỏi không đổi trạng thái.
        if (userId is not null) await Event(conn, null, id, "refresh", inv.Status, r.Message, userId);
        await FetchProviderFilesAsync(conn, companyId, userId, id, ct);
        return (inv.Status, r.Message);
    }

    /// <summary>
    /// Bản nháp/lỗi: bỏ hẳn. Đã phát hành: từ 01/7/2026 không huỷ — Điều 10 Thông tư 91/2026/TT-BTC chỉ cho thông báo (04/SS-HĐĐT, sai tên, địa chỉ…),
    /// điều chỉnh hoặc thay thế; Điều 24: hoá đơn lập theo Nghị định 123/2020, 70/2025 cũng điều chỉnh / thay thế. Trước ngày đó (dữ liệu cũ):
    /// gửi huỷ qua nhà cung cấp rồi đánh dấu huỷ. Không huỷ: hoá đơn đã bị thay thế, hoá đơn thay thế đã phát hành, hoá đơn đã có thay thế / điều chỉnh.
    /// </summary>
    public async Task CancelAsync(int companyId, int userId, long id, string reason, CancellationToken ct, string? agreementDesc = null, DateTime? agreementDate = null)
    {
        await using var conn = await db.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var inv = await Load(conn, tx, companyId, id);
        if (inv.Status == "cancelled") throw new ErpException("Hoá đơn đã huỷ.", 409);
        if (inv.Status == "replaced") throw new ErpException("Hoá đơn đã bị thay thế — không huỷ được.", 409);
        var cn = await ConnectionOf(conn, tx, companyId, inv);
        var provider = ProviderOf(cn, inv.Provider);
        var connection = cn is null ? new EInvoiceConnection(inv.Environment, null, null, null) : EInvoiceConnectionEndpoints.ToConnection(cn);
        if (inv.Status is "draft" or "error")
        {
            // Lần gửi trước chưa rõ kết quả: tra nhà cung cấp — đã lập thì không bỏ (phát hành lại để ghi nhận số).
            if (inv.TransactionUuid is not null && await provider.FindAsync(inv.Ref, connection, ct) is { } found)
                throw new ErpException($"Nhà cung cấp đã lập hoá đơn này (số {found.ProviderInvoiceNo ?? found.InvoiceNo?.ToString()}) — bấm Phát hành lại để ghi nhận, không bỏ được.", 409);
            await conn.ExecuteAsync("delete from einvoices where id = @id", new { id }, tx);
            await tx.CommitAsync(ct);
            return;
        }
        if (DateTime.Today >= ErrorNoticeRules.Tt91From)
            throw new ErpException("Không huỷ hoá đơn điện tử đã phát hành (Điều 10, Điều 24 Thông tư 91/2026/TT-BTC): sai mã số thuế, số tiền, thuế suất, tiền thuế, "
                                   + "hàng hoá… thì lập hoá đơn điều chỉnh hoặc thay thế; chỉ sai tên, địa chỉ, số tiền bằng chữ… thì lập thông báo 04/SS-HĐĐT "
                                   + "(Hoá đơn › Thông báo hoá đơn đã lập sai).", 409);
        if (inv.Kind == "replace") throw new ErpException("Hoá đơn thay thế đã phát hành không huỷ được — nếu còn sai, lập hoá đơn thay thế cho chính hoá đơn này.", 409);
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from einvoices where related_id = @id and status <> 'cancelled')", new { id }, tx))
            throw new ErpException("Hoá đơn đã có hoá đơn thay thế / điều chỉnh — không huỷ được.", 409);
        if (await ListOfInvoice(conn, tx, id) is { } listNo)
            throw new ErpException($"Hoá đơn ở bảng kê 01/BK-ĐCTT số {listNo} — không huỷ được.", 409);
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 5) throw new ErpException("Nhập lý do huỷ (tối thiểu 5 ký tự).");
        var agDesc = string.IsNullOrWhiteSpace(agreementDesc) ? null : agreementDesc.Trim();
        if (agDesc is { Length: > 255 }) throw new ErpException("Văn bản thoả thuận tối đa 255 ký tự.");
        if (agreementDate?.Date > DateTime.Today) throw new ErpException("Ngày văn bản thoả thuận không được sau hôm nay.");
        if (provider.NeedsAgreement && (agDesc is null || agreementDate is null))
            throw new ErpException("Nhập văn bản thoả thuận huỷ hoá đơn giữa người bán và người mua (tên / số văn bản, ngày).");
        await provider.CancelAsync(new EInvoiceCancelRequest(inv.Ref, reason.Trim(), agDesc, agreementDate?.Date), connection, ct);
        await conn.ExecuteAsync("update einvoices set status = 'cancelled', cancel_reason = @reason, updated_at = now() where id = @id",
            new { reason = reason.Trim(), id }, tx);
        await conn.ExecuteAsync("update vouchers set invoice_series = null, invoice_no = null, invoice_date = null where id = any(@vids)",
            new { vids = (await Extras(conn, tx, id)).Prepend(inv.VoucherId).ToArray() }, tx);
        await Event(conn, tx, id, "cancel", "cancelled", agDesc is null ? reason.Trim() : $"{reason.Trim()} (văn bản: {agDesc}, ngày {agreementDate:dd'/'MM'/'yyyy})", userId);
        await Audit.WriteAsync(conn, tx, companyId, userId, "einvoice.cancel", "einvoices", id, reason.Trim());
        await tx.CommitAsync(ct);
    }

    private sealed record EmailRow(string? Xml, string Status, string Environment, string? TaxAuthCode, string? LookupCode, string Provider,
        string? CancelReason, string TemplateCode, string Serial, int? No, DateTime? IssueDate, decimal Total, string? PartnerEmail, string CompanyName,
        string? PartnerName, string? PartnerCode, string Kind, string? RelatedLabel, string Currency, string VoucherNo, string? CompanyTax, string? CompanyAddress,
        string? CompanyPhone, string? CompanyEmail, string? ProviderXml, byte[]? ProviderPdf = null);

    private const string EmailSql = """
        select e.xml as "Xml", e.status as "Status", e.environment as "Environment", e.tax_auth_code as "TaxAuthCode", e.lookup_code as "LookupCode",
               e.provider as "Provider", e.cancel_reason as "CancelReason", e.template_code as "TemplateCode", e.serial as "Serial", e.invoice_no as "No",
               e.issue_date::timestamp as "IssueDate", e.total_payment as "Total", p.email as "PartnerEmail", c.name as "CompanyName",
               coalesce(v.partner_name, p.name) as "PartnerName", p.code as "PartnerCode", e.kind as "Kind",
               case when r.id is not null then r.template_code || r.serial || ' số ' || lpad(r.invoice_no::text, 8, '0') || ' ngày ' || to_char(r.issue_date, 'DD/MM/YYYY')
                    when e.error_list_id is not null then (select 'các hoá đơn theo bảng kê 01/BK-ĐCTT số ' || l.list_no || ' ngày ' || to_char(l.list_date, 'DD/MM/YYYY')
                                                            from einvoice_error_lists l where l.id = e.error_list_id) end
                   as "RelatedLabel",
               v.currency as "Currency", v.voucher_no as "VoucherNo", c.tax_code as "CompanyTax", c.address as "CompanyAddress", c.phone as "CompanyPhone",
               c.email as "CompanyEmail", e.provider_xml as "ProviderXml", e.provider_pdf as "ProviderPdf"
        from einvoices e join vouchers v on v.id = e.voucher_id join companies c on c.id = e.company_id
        left join partners p on p.id = v.partner_id left join einvoices r on r.id = e.related_id
        """;

    /// <summary>Giá trị các trường của thư gửi hoá đơn (<see cref="MailTemplates.EInvoiceFields"/>).</summary>
    private static Dictionary<string, string> MailValues(EmailRow r) => new()
    {
        ["ten_khach_hang"] = r.PartnerName ?? "Quý khách", ["ma_khach_hang"] = r.PartnerCode ?? "", ["mau_so"] = r.TemplateCode, ["ky_hieu"] = r.Serial,
        ["so_hoa_don"] = r.No is int n ? n.ToString("00000000") : "(chưa cấp số)", ["ngay_hoa_don"] = r.IssueDate is DateTime d ? DebtSettlementEndpoints.Day(d) : "",
        ["tong_thanh_toan"] = Pdf.Money(r.Total), ["loai_tien"] = r.Currency == "VND" ? "đồng" : r.Currency, ["ma_tra_cuu"] = r.LookupCode ?? "",
        ["ma_cqt"] = r.TaxAuthCode ?? "", ["loai_hoa_don"] = r.Kind switch { "replace" => "hoá đơn thay thế", "adjust" => "hoá đơn điều chỉnh", _ => "hoá đơn" },
        ["hoa_don_lien_quan"] = r.RelatedLabel ?? "", ["so_chung_tu"] = r.VoucherNo,
        ["ten_don_vi"] = r.CompanyName, ["ma_so_thue"] = r.CompanyTax ?? "", ["dia_chi"] = r.CompanyAddress ?? "", ["dien_thoai"] = r.CompanyPhone ?? "",
        ["email_don_vi"] = r.CompanyEmail ?? "",
        ["chu_ky"] = DebtReminderService.Signature(r.CompanyName, r.CompanyTax, r.CompanyAddress, r.CompanyPhone, r.CompanyEmail),
    };

    /// <summary>Tiêu đề + nội dung thư gửi hoá đơn theo mẫu của đơn vị (hoặc mẫu truyền vào khi xem thử).</summary>
    internal static async Task<(string Subject, string Html)> RenderMailAsync(NpgsqlConnection conn, int companyId, long id, MailTemplates.Template? custom = null)
    {
        var r = await conn.QuerySingleOrDefaultAsync<EmailRow>(EmailSql + " where e.id = @id and e.company_id = @companyId", new { id, companyId })
                ?? throw new ErpException("Không tìm thấy hoá đơn điện tử.", 404);
        return await RenderMailAsync(conn, companyId, r, custom);
    }

    private static async Task<(string Subject, string Html)> RenderMailAsync(NpgsqlConnection conn, int companyId, EmailRow r, MailTemplates.Template? custom)
    {
        var tpl = custom ?? MailTemplates.Pick(await DebtReminderService.TemplatesAsync(conn, companyId, MailTemplates.EInvoiceKind), 0, MailTemplates.DefaultEInvoice);
        var values = MailValues(r);
        var html = MailTemplates.EInvoiceFields.Where(f => f.Html).Select(f => f.Key).ToHashSet();
        return (MailTemplates.RenderSubject(tpl.Subject, values), MailTemplates.RenderBody(tpl.Body, values, html));
    }

    /// <summary>
    /// Gửi hoá đơn đã phát hành cho người mua qua email theo mẫu thư của đơn vị: bản thể hiện PDF + tệp XML; CC theo thiết lập. Trả địa chỉ đã gửi.
    /// </summary>
    public async Task<string> EmailAsync(int companyId, int userId, long id, string? to, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var r = await conn.QuerySingleOrDefaultAsync<EmailRow>(EmailSql + " where e.id = @id and e.company_id = @companyId", new { id, companyId })
                ?? throw new ErpException("Không tìm thấy hoá đơn điện tử.", 404);
        if (!LiveIssued.Contains(r.Status) || r.Xml is null || r.No is null) throw new ErpException("Chỉ gửi email hoá đơn đã phát hành, còn hiệu lực.", 409);
        var buyerEmail = System.Xml.Linq.XDocument.Parse(r.Xml).Descendants("NMua").SelectMany(x => x.Elements("DCTDTu")).FirstOrDefault()?.Value;
        var address = (string.IsNullOrWhiteSpace(to) ? buyerEmail ?? r.PartnerEmail : to)?.Trim();
        if (!MailEndpoints.IsEmail(address)) throw new ErpException("Người mua chưa có email — nhập địa chỉ nhận.");
        var settings = await Mailer.LoadAsync(conn, companyId);
        Mailer.EnsureReady(settings);
        var cc = await conn.ExecuteScalarAsync<string?>("select email_cc from einvoice_settings where company_id = @companyId", new { companyId });
        var provider = EInvoiceProviders.All.FirstOrDefault(p => p.Code == r.Provider)?.Name ?? r.Provider;
        var pdf = r.ProviderPdf ?? EInvoicePdf.Render(r.Xml, new EInvoicePdfMeta(r.Status, r.Environment, r.TaxAuthCode, r.LookupCode, provider, r.CancelReason));
        var name = $"HDDT_{r.Serial}_{r.No:00000000}";
        var (subject, html) = await RenderMailAsync(conn, companyId, r, null);
        await Mailer.SendAsync(conn, companyId, settings!, "einvoice", address!, subject, html, ct,
            [new MailAttachment(name + ".pdf", pdf, Pdf.ContentType), new MailAttachment(name + ".xml", Encoding.UTF8.GetBytes(r.ProviderXml ?? r.Xml), "application/xml")],
            EInvoiceMail.CcList(cc));
        await conn.ExecuteAsync("update einvoices set emailed_at = now() where id = @id", new { id });
        await Event(conn, null, id, "email", r.Status, address, userId);
        return address!;
    }

    /// <summary>
    /// Gọi từ TradeService trước khi sửa / bỏ ghi sổ / xoá chứng từ.
    /// Đã gửi hoặc phát hành → chặn, trừ khi đang lập hoá đơn thay thế cho hoá đơn đó (sửa chứng từ rồi phát hành bản thay thế).
    /// Xoá: bỏ bản nháp/lỗi; nếu có HĐĐT đã huỷ / bị thay thế thì giữ chứng từ để đối chiếu.
    /// </summary>
    internal static async Task EnsureVoucherEditable(NpgsqlConnection conn, NpgsqlTransaction tx, long voucherId, bool forDelete)
    {
        var rows = (await conn.QueryAsync<(long Id, string Status, string Serial, int? InvoiceNo, string Template)>(
            """
            select id, status, serial, invoice_no, template_code from einvoices
            where voucher_id = @voucherId or id in (select einvoice_id from einvoice_vouchers where voucher_id = @voucherId)
            """, new { voucherId }, tx)).ToList();
        var issued = rows.FirstOrDefault(r => LiveIssued.Contains(r.Status));
        if (issued.Status is not null)
        {
            var replacing = await conn.ExecuteScalarAsync<bool>("select " + PendingReplaceSql, new { issued.Id }, tx);
            if ((forDelete || !replacing) && issued.Template == EInvoiceStockRules.Template)
                throw new ErpException($"Phiếu chuyển kho đã phát hành phiếu xuất kho điện tử {issued.Template}{issued.Serial} số {issued.InvoiceNo} — không sửa, bỏ ghi sổ " +
                                       "hay xoá được. Sai thì lập phiếu thay thế (màn Hoá đơn › Phiếu xuất kho điện tử) để sửa phiếu chuyển kho.", 409);
            if (forDelete || !replacing)
                throw new ErpException($"Hoá đơn đã phát hành hoá đơn điện tử {issued.Serial} số {issued.InvoiceNo} — không sửa, bỏ ghi sổ hay xoá được. " +
                                       "Sai số liệu thì lập hoá đơn thay thế (để sửa chứng từ) hoặc hoá đơn điều chỉnh từ chứng từ khác (màn Hoá đơn điện tử; " +
                                       "nhiều hoá đơn cùng người mua trong tháng: bảng kê 01/BK-ĐCTT).", 409);
        }
        if (!forDelete) return;
        if (rows.Any(r => r.Status is "cancelled" or "replaced"))
            throw new ErpException("Chứng từ có hoá đơn điện tử đã huỷ / bị thay thế — giữ lại để đối chiếu, hãy bỏ ghi sổ thay vì xoá.", 409);
        // Bản nháp / lỗi có chứng từ này (cả hoá đơn gộp) bị bỏ — lập lại cho các chứng từ còn lại.
        await conn.ExecuteAsync("""
            delete from einvoices where voucher_id = @voucherId or id in (select einvoice_id from einvoice_vouchers where voucher_id = @voucherId)
            """, new { voucherId }, tx);
    }
}

public static class EInvoiceEndpoints
{
    private sealed record PdfRow(string? Xml, string Status, string Environment, string? TaxAuthCode, string? LookupCode, string Provider,
        string? CancelReason, string Serial, int? No, string VoucherNo, byte[]? ProviderPdf);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/einvoice").RequireAuthorization().CompanyScope();

        g.MapGet("/providers", () => Results.Ok(EInvoiceProviders.All.Select(p => new
            {
                code = p.Code, name = p.Name, test_only = p.TestOnly, needs_provider_template = p.NeedsProviderTemplate, needs_agreement = p.NeedsAgreement,
                api_url_hint = p.ApiUrlHint,
            })))
            .RequirePerm(Perm.VoucherView);

        g.MapGet("/settings", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await conn.QuerySingleOrDefaultAsync("""
                select st.company_id, coalesce(dc.provider, 'none') as provider, coalesce(dc.environment, 'test') as environment,
                       coalesce(d.template_code, st.template_code) as template_code, coalesce(d.serial, st.serial) as serial,
                       dc.api_url, dc.username, dc.secret_env, st.payment_method, st.updated_by, st.updated_at, st.email_cc, st.auto_email,
                       dc.id as default_connection_id, dc.name as default_connection_name,
                       (select count(*) from einvoice_connections x where x.company_id = st.company_id)::int as connections
                from einvoice_settings st left join einvoice_series d on d.company_id = st.company_id and d.is_default
                left join einvoice_connections dc on dc.company_id = st.company_id and dc.is_default
                where st.company_id = @companyId
                """, new { companyId = ctx.CompanyId() });
            return Results.Ok(s ?? (object)new
            {
                provider = "none", environment = "test", template_code = "1", serial = $"C{DateTime.Today.Year % 100:00}TAA",
                api_url = (string?)null, username = (string?)null, secret_env = (string?)null, payment_method = "TM/CK",
                email_cc = (string?)null, auto_email = false,
            });
        }).RequirePerm(Perm.VoucherView);

        // Cấu hình chung + kết nối mặc định (170: nhà cung cấp / môi trường / tài khoản thuộc kết nối mặc định; kết nối khác ở danh mục kết nối).
        g.MapPut("/settings", async (HttpContext ctx, Db db, EInvoiceSettingsInput i) =>
        {
            // Ký hiệu năm sau được khai trước (cuối năm chuẩn bị ký hiệu mới): kiểm theo ngày 01/01 năm của ký hiệu; còn lại theo hôm nay.
            var serialIn = (i.Serial ?? "").Trim().ToUpperInvariant();
            var probeDate = serialIn.Length >= 3 && int.TryParse(serialIn.AsSpan(1, 2), out var yy) && 2000 + yy == DateTime.Today.Year + 1
                ? new DateTime(DateTime.Today.Year + 1, 1, 1) : DateTime.Today;
            var probe = new EInvoiceDoc(i.TemplateCode, serialIn, null, probeDate, "VND", 1, i.PaymentMethod,
                new("x", "0100000000", "x", null, null, null), new("x", null, null, null, null, null),
                [new(1, null, "x", null, 1, 1, 1, 0, 0, null, 0)], null);
            var errs = EInvoiceRules.Validate(probe).Where(e => e.StartsWith("Ký hiệu")).ToList();
            if (errs.Count > 0) throw new ErpException(string.Join(" ", errs));
            if (EInvoiceMail.CcError(i.EmailCc) is string ccErr) throw new ErpException(ccErr);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var dc = await conn.QuerySingleOrDefaultAsync<(int? Id, string? Name, string? Tax, int Timeout, string? Note)>(
                "select id, name, supplier_tax_code, timeout_seconds, note from einvoice_connections where company_id = @companyId and is_default",
                new { companyId = ctx.CompanyId() }, tx);
            await EInvoiceConnectionEndpoints.SaveAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), dc.Id,
                new EInvoiceConnectionInput(dc.Name ?? "Mặc định", i.Provider, i.Environment, i.ApiUrl, i.Username, i.SecretEnv, dc.Tax,
                    dc.Id is null ? 90 : dc.Timeout, true, true, dc.Note));
            await conn.ExecuteAsync("""
                insert into einvoice_settings(company_id, provider, environment, template_code, serial, api_url, username, secret_env, payment_method, updated_by,
                    email_cc, auto_email)
                values (@companyId, @Provider, @Environment, @TemplateCode, @serial, @ApiUrl, @Username, @SecretEnv, @PaymentMethod, @userId, @cc, @AutoEmail)
                on conflict (company_id) do update set provider = excluded.provider, environment = excluded.environment, template_code = excluded.template_code,
                    serial = excluded.serial, api_url = excluded.api_url, username = excluded.username, secret_env = excluded.secret_env,
                    payment_method = excluded.payment_method, updated_by = excluded.updated_by, updated_at = now(), email_cc = excluded.email_cc,
                    auto_email = excluded.auto_email
                """, new { companyId = ctx.CompanyId(), i.Provider, i.Environment, i.TemplateCode, serial = i.Serial!.Trim().ToUpperInvariant(),
                    ApiUrl = Blank(i.ApiUrl), Username = Blank(i.Username), SecretEnv = Blank(i.SecretEnv), i.PaymentMethod, userId = ctx.UserId(),
                    cc = EInvoiceMail.CcList(i.EmailCc) is { Count: > 0 } l ? string.Join("; ", l) : null, i.AutoEmail }, tx);
            await EInvoiceSeriesEndpoints.SetDefaultAsync(conn, tx, ctx.CompanyId(), i.TemplateCode, i.Serial!.Trim().ToUpperInvariant());
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "update", "einvoice_settings", ctx.CompanyId(), i.Provider);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // 171: tham số đồng bộ với nhà cung cấp (lưu riêng để màn / kịch bản cũ gửi PUT /settings không ghi đè).
        g.MapGet("/sync-settings", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var st = await EInvoiceService.SyncSettingsAsync(conn, ctx.CompanyId());
            return Results.Ok(new { auto_refresh = st.AutoRefresh, refresh_days = st.RefreshDays, payment_sync = st.PaymentSync,
                payment_sync_days = st.PaymentSyncDays, cert_warn_days = st.CertWarnDays });
        }).RequirePerm(Perm.VoucherView);
        g.MapPut("/sync-settings", async (HttpContext ctx, Db db, EInvoiceSyncSettingsInput i) =>
        {
            if (i.RefreshDays is < 1 or > 365) throw new ErpException("Số ngày tự tra mã cơ quan thuế từ 1 đến 365.");
            if (i.PaymentSyncDays is < 1 or > 1095) throw new ErpException("Số ngày theo dõi thanh toán từ 1 đến 1095.");
            if (i.CertWarnDays is < 0 or > 365) throw new ErpException("Số ngày báo trước chứng thư số hết hạn từ 0 đến 365.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var n = await conn.ExecuteAsync("""
                update einvoice_settings set auto_refresh = @AutoRefresh, refresh_days = @RefreshDays, payment_sync = @PaymentSync,
                       payment_sync_days = @PaymentSyncDays, cert_warn_days = @CertWarnDays, updated_by = @userId, updated_at = now()
                where company_id = @companyId
                """, new { i.AutoRefresh, i.RefreshDays, i.PaymentSync, i.PaymentSyncDays, i.CertWarnDays, userId = ctx.UserId(), companyId = ctx.CompanyId() }, tx);
            if (n == 0) throw new ErpException("Lưu cấu hình hoá đơn điện tử (kết nối mặc định, ký hiệu) trước.", 409);
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "update", "einvoice_settings", ctx.CompanyId(),
                $"sync refresh={i.AutoRefresh}/{i.RefreshDays} payment={i.PaymentSync}/{i.PaymentSyncDays} cert={i.CertWarnDays}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        var inv = api.MapGroup("/einvoices").RequireAuthorization().CompanyScope();

        // Danh sách hoá đơn bán hàng trong kỳ kèm trạng thái HĐĐT còn hiệu lực (hoặc bản huỷ gần nhất).
        inv.MapGet("", async (HttpContext ctx, Db db, DateTime from, DateTime to, string? status, int? partnerId) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select v.id as voucher_id, v.voucher_no, v.voucher_date::timestamp as voucher_date, v.status as voucher_status,
                       coalesce(v.partner_name, p.name) as customer, p.tax_code as customer_tax_code,
                       v.total_goods - v.total_discount + v.total_vat as total_payment,
                       e.id, case when e.id is null and v.invoice_external then 'external' else coalesce(e.status, 'none') end as status,
                       e.template_code, coalesce(e.serial, case when v.invoice_external then v.invoice_series end) as serial,
                       coalesce(e.invoice_no, case when v.invoice_external and v.invoice_no ~ '^[0-9]{1,9}$' then v.invoice_no::int end) as invoice_no,
                       coalesce(e.issue_date, case when v.invoice_external then v.invoice_date end)::timestamp as issue_date,
                       e.lookup_code, e.tax_auth_code, e.provider, e.environment, e.error, e.cancel_reason, e.updated_at,
                       v.voucher_type, v.partner_id, e.kind, e.related_id, e.emailed_at,
                       (e.status = 'error' and e.transaction_uuid is not null) as pending, e.provider_invoice_no,
                       e.provider_paid, e.provider_paid_at, (e.provider_pdf is not null) as has_provider_pdf,
                       case when r.id is not null then r.template_code || r.serial || ' số ' || lpad(r.invoice_no::text, 8, '0')
                            when el.id is not null then 'bảng kê 01/BK-ĐCTT số ' || el.list_no end as related_label,
                       (select x.id from einvoices x where x.kind = 'replace' and x.status in ('draft','error')
                          and (x.related_id = e.id or x.error_list_id in (select list_id from einvoice_error_list_items where einvoice_id = e.id))
                        order by x.id desc limit 1) as pending_replace_id,
                       e.error_list_id, el.list_no as error_list_no,
                       (select l.list_no from einvoice_error_list_items t join einvoice_error_lists l on l.id = t.list_id where t.einvoice_id = e.id
                        order by l.id desc limit 1) as in_error_list,
                       e.total_payment as invoice_total,
                       (select case n.status when 'draft' then 'Nháp' when 'sent' then 'Đã gửi' when 'accepted' then 'CQT đã tiếp nhận' else 'Không tiếp nhận' end
                               || ' · ' || case l.nature when 'notify' then 'thông báo' when 'cancel' then 'huỷ' when 'adjust' then 'điều chỉnh' when 'replace' then 'thay thế' else 'giải trình' end
                        from einvoice_error_notice_lines l join einvoice_error_notices n on n.id = l.notice_id
                        where l.einvoice_id = e.id order by n.id desc limit 1) as error_notice,
                       case when exists(select 1 from einvoice_vouchers g where g.einvoice_id = e.id) then
                         (select string_agg(c.voucher_no, ', ' order by c.voucher_date, c.voucher_no) from vouchers c
                          where c.id = e.voucher_id or c.id in (select g.voucher_id from einvoice_vouchers g where g.einvoice_id = e.id)) end as combined_nos
                from vouchers v
                left join partners p on p.id = v.partner_id
                left join lateral (select * from einvoices x
                                   where x.voucher_id = v.id or x.id in (select einvoice_id from einvoice_vouchers where voucher_id = v.id)
                                   order by (x.status in ('cancelled','replaced')), (x.kind = 'replace' and x.status in ('draft','error')), x.id desc limit 1) e on true
                left join einvoices r on r.id = e.related_id
                left join einvoice_error_lists el on el.id = e.error_list_id
                where v.company_id = @companyId and v.voucher_type in ('HD', 'TL') and v.voucher_date between @from and @to
                  and (@partnerId::int is null or v.partner_id = @partnerId)
                  and (@status::text is null or (case when e.id is null and v.invoice_external then 'external' else coalesce(e.status, 'none') end) = @status)
                order by v.voucher_date, v.voucher_no
                """, new { companyId = ctx.CompanyId(), from = from.Date, to = to.Date, status = Blank(status), partnerId }));
        }).RequirePerm(Perm.VoucherView);

        inv.MapGet("/{id:long}", async (HttpContext ctx, Db db, long id) =>
        {
            await using var conn = await db.OpenAsync();
            var e = await conn.QuerySingleOrDefaultAsync("""
                select e.*, e.issue_date::timestamp as issue_date, v.voucher_no,
                       (select string_agg(c.voucher_no, ', ' order by c.voucher_date, c.voucher_no) from einvoice_vouchers g join vouchers c on c.id = g.voucher_id
                        where g.einvoice_id = e.id) as extra_voucher_nos
                from einvoices e join vouchers v on v.id = e.voucher_id
                where e.id = @id and e.company_id = @companyId
                """, new { id, companyId = ctx.CompanyId() }) ?? throw new ErpException("Không tìm thấy hoá đơn điện tử.", 404);
            // Tệp PDF của nhà cung cấp tải riêng qua /pdf — không trả trong JSON.
            var row = (IDictionary<string, object?>)e;
            row["has_provider_pdf"] = row.TryGetValue("provider_pdf", out var pdfBytes) && pdfBytes is not null;
            row.Remove("provider_pdf");
            var events = await conn.QueryAsync("""
                select ev.action, ev.status, ev.message, ev.created_at, u.full_name as user_name
                from einvoice_events ev left join users u on u.id = ev.user_id where ev.einvoice_id = @id order by ev.id
                """, new { id });
            return Results.Ok(new { einvoice = e, events });
        }).RequirePerm(Perm.VoucherView);

        inv.MapGet("/{id:long}/xml", async (HttpContext ctx, Db db, long id) =>
        {
            await using var conn = await db.OpenAsync();
            // Đã có bản XML có chữ ký của nhà cung cấp → trả bản đó (bản lưu trữ hợp lệ).
            var r = await conn.QuerySingleOrDefaultAsync<(string? Xml, string Serial, int? No, string VoucherNo)>("""
                select coalesce(e.provider_xml, e.xml), e.serial, e.invoice_no, v.voucher_no from einvoices e join vouchers v on v.id = e.voucher_id
                where e.id = @id and e.company_id = @companyId
                """, new { id, companyId = ctx.CompanyId() });
            if (r.Xml is null) throw new ErpException("Chưa có XML.", 404);
            var name = r.No is int n ? $"HDDT_{r.Serial}_{n:00000000}.xml" : $"HDDT_nhap_{r.VoucherNo}.xml";
            return Results.File(Encoding.UTF8.GetBytes(r.Xml), "application/xml", name);
        }).RequirePerm(Perm.VoucherView);

        // Bản thể hiện PDF dựng từ chính XML đã lưu (nháp / bản thử / đã huỷ có chữ chìm).
        inv.MapGet("/{id:long}/pdf", async (HttpContext ctx, Db db, long id) =>
        {
            await using var conn = await db.OpenAsync();
            var r = await conn.QuerySingleOrDefaultAsync<PdfRow>("""
                select e.xml as "Xml", e.status as "Status", e.environment as "Environment", e.tax_auth_code as "TaxAuthCode",
                       e.lookup_code as "LookupCode", e.provider as "Provider", e.cancel_reason as "CancelReason",
                       e.serial as "Serial", e.invoice_no as "No", v.voucher_no as "VoucherNo", e.provider_pdf as "ProviderPdf"
                from einvoices e join vouchers v on v.id = e.voucher_id
                where e.id = @id and e.company_id = @companyId
                """, new { id, companyId = ctx.CompanyId() }) ?? throw new ErpException("Không tìm thấy hoá đơn điện tử.", 404);
            if (r.Xml is null) throw new ErpException("Chưa có XML.", 404);
            var provider = EInvoiceProviders.All.FirstOrDefault(p => p.Code == r.Provider)?.Name ?? r.Provider;
            // Hoá đơn còn hiệu lực có bản thể hiện của nhà cung cấp → dùng bản đó; đã huỷ / bị thay thế → bản phần mềm dựng (có chữ chìm trạng thái).
            var bytes = r.ProviderPdf is not null && EInvoiceService.LiveIssued.Contains(r.Status) ? r.ProviderPdf
                : EInvoicePdf.Render(r.Xml, new EInvoicePdfMeta(r.Status, r.Environment, r.TaxAuthCode, r.LookupCode, provider, r.CancelReason));
            var name = r.No is int n ? $"HDDT_{r.Serial}_{n:00000000}.pdf" : $"HDDT_nhap_{r.VoucherNo}.pdf";
            return Results.File(bytes, Pdf.ContentType, name);
        }).RequirePerm(Perm.VoucherView);

        inv.MapPost("/prepare", async (HttpContext ctx, EInvoiceService s, PrepareInput i)
            => Results.Ok(new { id = await s.PrepareAsync(ctx.CompanyId(), ctx.UserId(), i.VoucherId, i.SeriesId) })).RequirePerm(Perm.EInvoiceIssue);
        inv.MapPost("/prepare-combined", async (HttpContext ctx, EInvoiceService s, PrepareCombinedInput i)
            => Results.Ok(new { id = await s.PrepareCombinedAsync(ctx.CompanyId(), ctx.UserId(), i.VoucherIds ?? []) })).RequirePerm(Perm.EInvoiceIssue);
        inv.MapPost("/{id:long}/issue", async (HttpContext ctx, EInvoiceService s, long id, IssueInput? i)
            => Results.Ok(await s.IssueAsync(ctx.CompanyId(), ctx.UserId(), id, i?.IssueDate, ctx.RequestAborted, i?.SeriesId, i?.AgreementDesc, i?.AgreementDate, i?.BuyerAckKind)))
            .RequirePerm(Perm.EInvoiceIssue);
        inv.MapPost("/{id:long}/replace", async (HttpContext ctx, EInvoiceService s, long id, ReplaceInput? i)
            => Results.Ok(new { id = await s.PrepareReplaceAsync(ctx.CompanyId(), ctx.UserId(), id, i?.Reason) })).RequirePerm(Perm.EInvoiceIssue);
        inv.MapPost("/adjust", async (HttpContext ctx, EInvoiceService s, AdjustInput i)
            => Results.Ok(new { id = await s.PrepareAdjustAsync(ctx.CompanyId(), ctx.UserId(), i.VoucherId, i.RelatedId, i.Reason) })).RequirePerm(Perm.EInvoiceIssue);
        // Danh mục lý do điều chỉnh / thay thế (Phụ lục XVII QĐ 1233/QĐ-CT).
        inv.MapGet("/adjust-reasons", () => Results.Ok(EInvoiceAdjustReasons.All.Select(x => new { code = x.Key, label = x.Value.Label, kind = x.Value.Kind })))
            .RequirePerm(Perm.VoucherView);
        inv.MapPost("/{id:long}/email", async (HttpContext ctx, EInvoiceService s, long id, EmailInput? i)
            => Results.Ok(new { to = await s.EmailAsync(ctx.CompanyId(), ctx.UserId(), id, i?.To, ctx.RequestAborted) })).RequirePerm(Perm.EInvoiceIssue);
        // Hoá đơn còn hiệu lực của một khách hàng — chọn hoá đơn cần điều chỉnh.
        inv.MapGet("/live", async (HttpContext ctx, Db db, int partnerId) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select e.id, e.template_code, e.serial, e.invoice_no, e.issue_date::timestamp as issue_date, e.total_payment, e.kind, v.voucher_no
                from einvoices e join vouchers v on v.id = e.voucher_id
                where e.company_id = @companyId and v.partner_id = @partnerId and e.status in ('sent','issued','accepted') and e.kind <> 'adjust'
                order by e.issue_date desc, e.invoice_no desc
                """, new { companyId = ctx.CompanyId(), partnerId }));
        }).RequirePerm(Perm.VoucherView);
        // 171: lấy lại tệp nhà cung cấp, cập nhật trạng thái thanh toán, đồng bộ cả đơn vị ngay (không chờ tiến trình nền).
        inv.MapPost("/{id:long}/files", async (HttpContext ctx, EInvoiceService s, long id)
            => Results.Ok(await s.FetchFilesAsync(ctx.CompanyId(), ctx.UserId(), id, ctx.RequestAborted))).RequirePerm(Perm.EInvoiceIssue);
        inv.MapPost("/{id:long}/payment", async (HttpContext ctx, EInvoiceService s, long id)
            => Results.Ok(await s.SyncPaymentAsync(ctx.CompanyId(), ctx.UserId(), id, ctx.RequestAborted))).RequirePerm(Perm.EInvoiceIssue);
        inv.MapPost("/sync", async (HttpContext ctx, EInvoiceService s)
            => Results.Ok(await s.SyncCompanyAsync(ctx.CompanyId(), ctx.UserId(), true, ctx.RequestAborted))).RequirePerm(Perm.EInvoiceIssue);
        inv.MapPost("/{id:long}/refresh", async (HttpContext ctx, EInvoiceService s, long id)
            => Results.Ok(await s.RefreshAsync(ctx.CompanyId(), ctx.UserId(), id, ctx.RequestAborted))).RequirePerm(Perm.EInvoiceIssue);
        inv.MapPost("/{id:long}/cancel", async (HttpContext ctx, EInvoiceService s, long id, CancelInput i) =>
        {
            await s.CancelAsync(ctx.CompanyId(), ctx.UserId(), id, i.Reason ?? "", ctx.RequestAborted, i.AgreementDesc, i.AgreementDate);
            return Results.Ok();
        }).RequirePerm(Perm.EInvoiceIssue);
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
