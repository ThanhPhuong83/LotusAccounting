using System.Globalization;
using ClosedXML.Excel;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record ErrorListItemInput(long EinvoiceId, long? AdjustVoucherId);
public sealed record ErrorListInput(string? Kind, string? ListNo, DateTime ListDate, int PartnerId, int? ReasonCode, string? Reason, string? Note,
    List<ErrorListItemInput>? Items);
public sealed record ErrorListPrepareInput(int? SeriesId);

/// <summary>
/// Bảng kê các hoá đơn điện tử đã lập sai — Mẫu số 01/BK-ĐCTT (khoản 1 Điều 10 Thông tư 91/2026/TT-BTC, xem <see cref="ErrorListRules"/>):
/// một hoá đơn thay thế / điều chỉnh cho nhiều hoá đơn của cùng người mua, cùng tháng. Thay thế: hoá đơn xử lý gộp chứng từ (đã sửa) của các hoá đơn
/// lập sai; điều chỉnh: gộp chứng từ điều chỉnh (HD bổ sung / TL) gắn với từng hoá đơn. XML hoá đơn xử lý: TCHDon 3 / 4 + số, ngày bảng kê.
/// </summary>
public sealed partial class EInvoiceService
{
    internal sealed record ErrorListHead(int Id, string Kind, string ListNo, DateTime ListDate, int PartnerId, short ReasonCode, string Reason, string? Note,
        string? PartnerName, string? PartnerTax, string? PartnerAddress, string CompanyName, string? CompanyTax, string? CompanyAddress);
    internal sealed record ErrorListItem(int ListId, int LineNo, long EinvoiceId, long? AdjustVoucherId, string TemplateCode, string Serial, int? InvoiceNo,
        DateTime? IssueDate, string Status, string Kind, long VoucherId, string? Xml, string VoucherNo, decimal Total, string? AdjustVoucherNo,
        string? AdjustVoucherType, DateTime? AdjustVoucherDate);
    internal sealed record ErrorListProcessing(long Id, string Status, string TemplateCode, string Serial, int? InvoiceNo, DateTime? IssueDate, string Provider);

    private const string ErrorListHeadSql = """
        select l.id as "Id", l.kind as "Kind", l.list_no as "ListNo", l.list_date::timestamp as "ListDate", l.partner_id as "PartnerId",
               l.reason_code as "ReasonCode", l.reason as "Reason", l.note as "Note", p.name as "PartnerName", p.tax_code as "PartnerTax",
               p.address as "PartnerAddress", c.name as "CompanyName", c.tax_code as "CompanyTax", c.address as "CompanyAddress"
        from einvoice_error_lists l join companies c on c.id = l.company_id left join partners p on p.id = l.partner_id
        """;

    internal static Task<IEnumerable<ErrorListItem>> ErrorListItemsAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int[] ids)
        => conn.QueryAsync<ErrorListItem>("""
            select i.list_id as "ListId", i.line_no as "LineNo", i.einvoice_id as "EinvoiceId", i.adjust_voucher_id as "AdjustVoucherId",
                   e.template_code as "TemplateCode", e.serial as "Serial", e.invoice_no as "InvoiceNo", e.issue_date::timestamp as "IssueDate",
                   e.status as "Status", e.kind as "Kind", e.voucher_id as "VoucherId", e.xml as "Xml", v.voucher_no as "VoucherNo",
                   e.total_payment as "Total", a.voucher_no as "AdjustVoucherNo", a.voucher_type as "AdjustVoucherType",
                   a.voucher_date::timestamp as "AdjustVoucherDate"
            from einvoice_error_list_items i join einvoices e on e.id = i.einvoice_id join vouchers v on v.id = e.voucher_id
            left join vouchers a on a.id = i.adjust_voucher_id
            where i.list_id = any(@ids) order by i.list_id, i.line_no
            """, new { ids }, tx);

    internal static async Task<(ErrorListHead Head, List<ErrorListItem> Items)> LoadErrorListAsync(NpgsqlConnection conn, NpgsqlTransaction? tx,
        int companyId, int id, bool forUpdate = false)
    {
        var h = await conn.QuerySingleOrDefaultAsync<ErrorListHead>(ErrorListHeadSql + " where l.id = @id and l.company_id = @companyId" + (forUpdate ? " for update of l" : ""),
                    new { id, companyId }, tx)
                ?? throw new ErpException("Không tìm thấy bảng kê 01/BK-ĐCTT.", 404);
        return (h, (await ErrorListItemsAsync(conn, tx, [id])).ToList());
    }

    /// <summary>Hoá đơn xử lý (thay thế / điều chỉnh) của bảng kê — bản chưa bỏ gần nhất.</summary>
    internal static Task<ErrorListProcessing?> ErrorListProcessingAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int listId)
        => conn.QueryFirstOrDefaultAsync<ErrorListProcessing?>("""
            select id as "Id", status as "Status", template_code as "TemplateCode", serial as "Serial", invoice_no as "InvoiceNo",
                   issue_date::timestamp as "IssueDate", provider as "Provider"
            from einvoices where error_list_id = @listId and status <> 'cancelled' order by id desc limit 1
            """, new { listId }, tx);

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>
    /// Kiểm tra bảng kê theo dữ liệu hiện tại (khi lưu và khi lập hoá đơn xử lý): hoá đơn còn hiệu lực, cùng người mua, không đang xử lý nơi khác,
    /// hình thức xử lý lần sau theo lần đầu (điểm a khoản 6 Điều 10 TT 91); điều chỉnh: chứng từ chênh lệch hợp lệ cho từng hoá đơn.
    /// </summary>
    private static async Task CheckErrorListAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int? listId, string kind, string? listNo,
        DateTime listDate, int partnerId, int reasonCode, string? reason, IReadOnlyList<ErrorListItemInput> items)
    {
        if (items.Select(i => i.EinvoiceId).Distinct().Count() != items.Count) throw new ErpException("Có hoá đơn trùng trên bảng kê.");
        var ids = items.Select(i => i.EinvoiceId).ToArray();
        var invs = (await conn.QueryAsync<(long Id, string Status, string Kind, string Serial, string Tpl, int? No, DateTime? Date, int? PartnerId,
                string Currency, decimal Rate, long VoucherId, string? Provider, int? ConnectionId)>("""
            select e.id, e.status, e.kind, e.serial, e.template_code, e.invoice_no, e.issue_date::timestamp, v.partner_id, v.currency, v.exchange_rate,
                   e.voucher_id, e.provider, e.connection_id
            from einvoices e join vouchers v on v.id = e.voucher_id where e.id = any(@ids) and e.company_id = @companyId
            """, new { ids, companyId }, tx)).ToDictionary(x => x.Id);
        if (invs.Count != ids.Length) throw new ErpException("Có hoá đơn không thuộc đơn vị đang làm việc.", 404);
        var ordered = ids.Select(i => invs[i]).ToList();
        var errs = ErrorListRules.Validate(kind, listNo, listDate, reason, reasonCode,
            ordered.Select(i => (i.Serial, i.Date ?? DateTime.MinValue)).ToList(), DateTime.Today);
        if (errs.Count > 0) throw new ErpException("Bảng kê chưa hợp lệ:\n• " + string.Join("\n• ", errs));
        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where id = @partnerId and company_id = @companyId)",
                new { partnerId, companyId }, tx))
            throw new ErpException("Không tìm thấy người mua.", 404);
        foreach (var i in ordered)
        {
            var label = $"{i.Tpl}{i.Serial} số {i.No:00000000}";
            if (!LiveIssued.Contains(i.Status) || i.No is null) throw new ErpException($"Hoá đơn {label} không còn hiệu lực (chưa phát hành / đã huỷ / đã bị thay thế).", 409);
            if (i.Kind == "adjust") throw new ErpException($"Hoá đơn {label} là hoá đơn điều chỉnh — đưa hoá đơn bị điều chỉnh vào bảng kê.");
            if (i.PartnerId != partnerId) throw new ErpException($"Hoá đơn {label} khác người mua — bảng kê chỉ gồm hoá đơn của cùng một người mua.");
            // Hình thức xử lý lần sau theo lần đầu (điểm a khoản 6 Điều 10 TT 91/2026/TT-BTC).
            if (kind == "adjust" && i.Kind == "replace")
                throw new ErpException($"Hoá đơn {label} là hoá đơn thay thế — đã xử lý bằng hình thức thay thế thì lần sau cũng thay thế (điểm a khoản 6 Điều 10 TT 91/2026/TT-BTC).");
            if (kind == "replace" && await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from einvoices where related_id = @Id and kind = 'adjust' and status <> 'cancelled')
                        or exists(select 1 from einvoice_error_list_items t join einvoices x on x.error_list_id = t.list_id
                                  where t.einvoice_id = @Id and x.kind = 'adjust' and x.status in ('sent', 'issued', 'accepted'))
                    """, new { i.Id }, tx))
                throw new ErpException($"Hoá đơn {label} đã được điều chỉnh — lần sau tiếp tục điều chỉnh, không thay thế (điểm a khoản 6 Điều 10 TT 91/2026/TT-BTC).");
            // Đang xử lý đơn lẻ (bản nháp thay thế / điều chỉnh chưa phát hành).
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from einvoices where related_id = @Id and status in ('draft', 'error'))", new { i.Id }, tx))
                throw new ErpException($"Hoá đơn {label} đang có bản nháp thay thế / điều chỉnh — phát hành hoặc bỏ bản nháp đó trước.", 409);
            // Thuộc bảng kê khác chưa phát hành hoá đơn xử lý.
            if (await conn.ExecuteScalarAsync<string?>("""
                    select l.list_no from einvoice_error_list_items t join einvoice_error_lists l on l.id = t.list_id
                    where t.einvoice_id = @Id and l.id <> coalesce(@listId, 0)
                      and not exists(select 1 from einvoices x where x.error_list_id = l.id and x.status in ('sent', 'issued', 'accepted'))
                    limit 1
                    """, new { i.Id, listId }, tx) is { } other)
                throw new ErpException($"Hoá đơn {label} đang ở bảng kê {other} chưa xử lý xong.", 409);
        }
        // Một hệ thống phát hành (nhà cung cấp / kết nối) cho cả nhóm — hoá đơn xử lý gửi cùng hệ thống với hoá đơn bị xử lý.
        if (ordered.Select(i => (i.Provider, i.ConnectionId)).Distinct().Count() > 1)
            throw new ErpException("Các hoá đơn phát hành qua kết nối / nhà cung cấp khác nhau — một hoá đơn xử lý chỉ gửi qua một kết nối.");
        if (kind == "replace")
        {
            if (items.Any(i => i.AdjustVoucherId is not null)) throw new ErpException("Bảng kê thay thế không dùng chứng từ điều chỉnh (hoá đơn thay thế lập từ chính chứng từ đã sửa).");
            if (ordered.Select(i => (i.Currency, i.Rate)).Distinct().Count() > 1)
                throw new ErpException("Các hoá đơn khác loại tiền / tỷ giá — không gộp được vào một hoá đơn thay thế.");
            return;
        }
        // Điều chỉnh: mỗi hoá đơn một chứng từ chênh lệch (HD điều chỉnh tăng / TL điều chỉnh giảm), cùng loại, cùng người mua, chưa có hoá đơn.
        var types = new HashSet<string>();
        var cur = new HashSet<(string, decimal)>();
        foreach (var it in items)
        {
            var i = invs[it.EinvoiceId];
            var label = $"{i.Tpl}{i.Serial} số {i.No:00000000}";
            if (it.AdjustVoucherId is not long vid) throw new ErpException($"Chọn chứng từ điều chỉnh (HD bổ sung / TL) cho hoá đơn {label}.");
            var v = await conn.QuerySingleOrDefaultAsync<(string Type, string Status, string No, int? PartnerId, string Currency, decimal Rate, bool External, long? Rebate)>("""
                select voucher_type, status, voucher_no, partner_id, currency, exchange_rate, invoice_external, rebate_invoice_id from vouchers
                where id = @vid and company_id = @companyId
                """, new { vid, companyId }, tx);
            if (v.No is null) throw new ErpException("Không tìm thấy chứng từ điều chỉnh.", 404);
            if (v.Type is not ("HD" or "TL")) throw new ErpException($"Chứng từ {v.No} không phải hoá đơn bán hàng (HD) hoặc hàng bán trả lại, giảm giá (TL).");
            if (v.Status != "posted") throw new ErpException($"Chứng từ {v.No} chưa ghi sổ.");
            if (v.PartnerId != partnerId) throw new ErpException($"Chứng từ {v.No} khác người mua.");
            if (v.External) throw new ErpException($"Chứng từ {v.No} đã có hoá đơn xuất ngoài phần mềm.", 409);
            if (v.Rebate is not null) throw new ErpException($"Chứng từ {v.No} là chiết khấu thương mại trừ trên hoá đơn khác — không dùng làm chứng từ điều chỉnh.");
            var own = (await Extras(conn, tx, i.Id)).Prepend(i.VoucherId).ToHashSet();
            if (own.Contains(vid)) throw new ErpException($"Chứng từ {v.No} là chứng từ của chính hoá đơn {label} — chọn chứng từ điều chỉnh khác.");
            if (await Current(conn, tx, vid) is { } ce && ce.ErrorListId != listId)
                throw new ErpException($"Chứng từ {v.No} đã có hoá đơn điện tử ({(LiveIssued.Contains(ce.Status) ? "đã phát hành" : "bản nháp")}).", 409);
            if (await conn.ExecuteScalarAsync<string?>("""
                    select l.list_no from einvoice_error_list_items t join einvoice_error_lists l on l.id = t.list_id
                    where t.adjust_voucher_id = @vid and l.id <> coalesce(@listId, 0) limit 1
                    """, new { vid, listId }, tx) is { } used)
                throw new ErpException($"Chứng từ {v.No} đã dùng ở bảng kê {used}.", 409);
            // Hàng trả lại chỉ rõ hoá đơn bán: phải là chứng từ của chính hoá đơn này.
            if (v.Type == "TL")
            {
                var src = (await conn.QueryAsync<long>("""
                    select distinct s.voucher_id from trade_lines t join trade_lines s on s.id = t.source_line_id where t.voucher_id = @vid
                    """, new { vid }, tx)).ToList();
                if (src.Any(s => !own.Contains(s))) throw new ErpException($"Chứng từ trả lại {v.No} chỉ tới hoá đơn bán khác hoá đơn {label}.");
            }
            types.Add(v.Type);
            cur.Add((v.Currency, v.Rate));
        }
        if (items.Count > 0 && items.Select(i => i.AdjustVoucherId).Distinct().Count() != items.Count) throw new ErpException("Mỗi hoá đơn một chứng từ điều chỉnh riêng.");
        if (types.Count > 1)
            throw new ErpException("Chứng từ điều chỉnh phải cùng loại (cùng HD điều chỉnh tăng hoặc cùng TL điều chỉnh giảm) — một hoá đơn điều chỉnh chỉ tăng hoặc chỉ giảm; lập hai bảng kê.");
        if (cur.Count > 1) throw new ErpException("Chứng từ điều chỉnh khác loại tiền / tỷ giá — không gộp được vào một hoá đơn điều chỉnh.");
    }

    public async Task<int> SaveErrorListAsync(int companyId, int userId, int? id, ErrorListInput i)
    {
        var kind = (i.Kind ?? "").Trim();
        var items = i.Items ?? [];
        var reasonCode = i.ReasonCode ?? 13;
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await conn.ExecuteAsync("select pg_advisory_xact_lock(@k)", new { k = LockBase + companyId }, tx);
        if (id is int lid)
        {
            await LoadErrorListAsync(conn, tx, companyId, lid, true);
            if (await ErrorListProcessingAsync(conn, tx, lid) is { } p)
                throw new ErpException(LiveIssued.Contains(p.Status) || p.Status == "replaced"
                    ? "Bảng kê đã có hoá đơn xử lý phát hành — không sửa."
                    : "Bảng kê đang có bản nháp hoá đơn xử lý — bỏ bản nháp trước khi sửa bảng kê.", 409);
        }
        await CheckErrorListAsync(conn, tx, companyId, id, kind, i.ListNo, i.ListDate.Date, i.PartnerId, reasonCode, i.Reason, items);
        var listNo = i.ListNo!.Trim();
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from einvoice_error_lists where company_id = @companyId and list_no = @listNo and id <> coalesce(@id, 0))",
                new { companyId, listNo, id }, tx))
            throw new ErpException($"Số bảng kê {listNo} đã có.", 409);
        var reason = i.Reason!.Trim();
        if (reason.Length > 500) throw new ErpException("Lý do tối đa 500 ký tự.");
        var note = Clean(i.Note);
        if (note is { Length: > 500 }) throw new ErpException("Ghi chú tối đa 500 ký tự.");
        var prm = new { companyId, userId, id, kind, listNo, date = i.ListDate.Date, i.PartnerId, code = (short)reasonCode, reason, note };
        if (id is null)
            id = await conn.ExecuteScalarAsync<int>("""
                insert into einvoice_error_lists(company_id, kind, list_no, list_date, partner_id, reason_code, reason, note, created_by)
                values (@companyId, @kind, @listNo, @date, @PartnerId, @code, @reason, @note, @userId) returning id
                """, prm, tx);
        else
        {
            await conn.ExecuteAsync("""
                update einvoice_error_lists set kind = @kind, list_no = @listNo, list_date = @date, partner_id = @PartnerId, reason_code = @code,
                       reason = @reason, note = @note, updated_at = now() where id = @id
                """, prm, tx);
            await conn.ExecuteAsync("delete from einvoice_error_list_items where list_id = @id", new { id }, tx);
        }
        for (var k = 0; k < items.Count; k++)
            await conn.ExecuteAsync("""
                insert into einvoice_error_list_items(list_id, line_no, einvoice_id, adjust_voucher_id) values (@id, @n, @e, @a)
                """, new { id, n = k + 1, e = items[k].EinvoiceId, a = kind == "adjust" ? items[k].AdjustVoucherId : null }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, id == prm.id ? "update" : "create", "einvoice_error_lists", id.Value, $"{kind} {listNo}");
        await tx.CommitAsync();
        return id.Value;
    }

    public async Task DeleteErrorListAsync(int companyId, int userId, int id)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var (h, _) = await LoadErrorListAsync(conn, tx, companyId, id, true);
        if (await ErrorListProcessingAsync(conn, tx, id) is not null)
            throw new ErpException("Bảng kê đã có hoá đơn xử lý (bản nháp hoặc đã phát hành) — bỏ bản nháp trước; đã phát hành thì giữ bảng kê.", 409);
        // Hoá đơn xử lý đã huỷ (dữ liệu trước 01/7/2026) vẫn tham chiếu bảng kê → giữ.
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from einvoices where error_list_id = @id)", new { id }, tx))
            throw new ErpException("Bảng kê đã gắn với hoá đơn điện tử — giữ lại để đối chiếu.", 409);
        await conn.ExecuteAsync("delete from einvoice_error_lists where id = @id", new { id }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "delete", "einvoice_error_lists", id, h.ListNo);
        await tx.CommitAsync();
    }

    /// <summary>
    /// Lập (hoặc lập lại) bản nháp hoá đơn xử lý cho bảng kê: thay thế — gộp chứng từ của các hoá đơn lập sai (đã sửa); điều chỉnh — gộp chứng từ chênh lệch.
    /// Chỉ nhà cung cấp hỗ trợ hoá đơn cho nhiều hoá đơn (dựng XML TCHDon 3 / 4).
    /// </summary>
    public async Task<long> PrepareErrorListAsync(int companyId, int userId, int id, int? seriesId)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await conn.ExecuteAsync("select pg_advisory_xact_lock(@k)", new { k = LockBase + companyId }, tx);
        var (h, items) = await LoadErrorListAsync(conn, tx, companyId, id, true);
        var p = await ErrorListProcessingAsync(conn, tx, id);
        if (p is not null && p.Status is not ("draft" or "error"))
            throw new ErpException("Bảng kê đã có hoá đơn xử lý phát hành.", 409);
        await CheckErrorListAsync(conn, tx, companyId, id, h.Kind, h.ListNo, h.ListDate, h.PartnerId, h.ReasonCode, h.Reason,
            items.Select(i => new ErrorListItemInput(i.EinvoiceId, i.AdjustVoucherId)).ToList());
        long eid;
        if (p is not null) eid = await SaveDraft(conn, tx, companyId, userId, p.Id, (await Load(conn, tx, companyId, p.Id)).VoucherId, h.Kind, null, seriesId: seriesId, listId: id);
        else
        {
            List<long> vouchers;
            if (h.Kind == "replace")
            {
                vouchers = [];
                foreach (var i in items) vouchers.AddRange((await Extras(conn, tx, i.EinvoiceId)).Prepend(i.VoucherId));
                vouchers = vouchers.Distinct().ToList();
            }
            else vouchers = items.OrderBy(i => i.AdjustVoucherDate).ThenBy(i => i.AdjustVoucherNo).Select(i => i.AdjustVoucherId!.Value).ToList();
            eid = await SaveDraft(conn, tx, companyId, userId, null, vouchers[0], h.Kind, null, vouchers.Skip(1).ToList(), seriesId, listId: id);
        }
        var prov = await conn.ExecuteScalarAsync<string>("select provider from einvoices where id = @eid", new { eid }, tx);
        if (!EInvoiceProviders.Get(prov).SupportsListedInvoices)
            throw new ErpException(ListedUnsupported(prov), 409);
        await tx.CommitAsync();
        return eid;
    }

    private static string ListedUnsupported(string provider)
        => $"Nhà cung cấp {EInvoiceProviders.All.FirstOrDefault(x => x.Code == provider)?.Name ?? provider} chưa hỗ trợ trong phần mềm việc lập một hoá đơn thay thế / điều chỉnh "
           + "cho nhiều hoá đơn theo bảng kê 01/BK-ĐCTT (chưa có tài liệu tích hợp) — lập trên hệ thống của nhà cung cấp, hoặc xử lý từng hoá đơn.";

    /// <summary>Kiểm tra lúc phát hành hoá đơn xử lý của bảng kê: hoá đơn bị xử lý còn hiệu lực, cùng hệ thống phát hành, ngày lập từ ngày bảng kê.</summary>
    private static async Task CheckListedIssueAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int listId, IEInvoiceProvider provider, int? connectionId,
        EInvoiceListRelation listed, DateTime date)
    {
        if (!provider.SupportsListedInvoices) throw new ErpException(ListedUnsupported(provider.Code), 409);
        if (date.Date < listed.ListDate.Date)
            throw new ErpException($"Ngày lập hoá đơn xử lý không được trước ngày {listed.Label} (bảng kê là căn cứ lập hoá đơn).");
        var bad = await conn.QueryFirstOrDefaultAsync<(string Serial, int? No, string Status, string Provider, int? Cid)?>("""
            select e.serial, e.invoice_no, e.status, e.provider, e.connection_id from einvoice_error_list_items t join einvoices e on e.id = t.einvoice_id
            where t.list_id = @listId and (e.status not in ('sent', 'issued', 'accepted') or e.provider <> @code
                                           or (e.connection_id is not null and @cid::int is not null and e.connection_id <> @cid::int))
            limit 1
            """, new { listId, code = provider.Code, cid = connectionId }, tx);
        if (bad is { } b)
            throw new ErpException(LiveIssued.Contains(b.Status)
                ? $"Hoá đơn {b.Serial} số {b.No:00000000} trên bảng kê phát hành qua kết nối khác — chọn ký hiệu dùng cùng kết nối."
                : $"Hoá đơn {b.Serial} số {b.No:00000000} trên bảng kê không còn hiệu lực.", 409);
    }

    /// <summary>Các dòng bảng kê theo chứng từ hiện tại + lỗi không dựng được (chứng từ chưa ghi sổ…).</summary>
    internal static async Task<(List<ListRow> Rows, List<string> Problems)> ErrorListRowsAsync(NpgsqlConnection conn, int companyId, ErrorListHead h,
        IReadOnlyList<ErrorListItem> items, ErrorListProcessing? p)
    {
        var s = await Settings(conn, null, companyId);
        var after = p is null ? new ListInvoiceId(s.TemplateCode, s.Serial, null) : new ListInvoiceId(p.TemplateCode, p.Serial, p.InvoiceNo);
        var probe = new EInvoiceListRelation("adjust", h.ListNo, h.ListDate, h.ReasonCode, []);
        var rows = new List<ListRow>();
        var problems = new List<string>();
        foreach (var i in items)
        {
            var before = new ListInvoiceId(i.TemplateCode, i.Serial, i.InvoiceNo);
            var beforeLines = i.Xml is null ? [] : ErrorListRules.ParseXmlLines(i.Xml);
            List<ListLine> other = [];
            try
            {
                var doc = h.Kind == "replace"
                    ? await LoadDoc(conn, null, companyId, i.VoucherId, s, s.TemplateCode, s.Serial, null, DateTime.Today, null, await Extras(conn, null, i.EinvoiceId))
                    : i.AdjustVoucherId is long av ? await LoadDoc(conn, null, companyId, av, s, s.TemplateCode, s.Serial, null, DateTime.Today, listed: probe) : null;
                if (doc is not null) other = doc.Lines.Select(ErrorListRules.FromInvoiceLine).ToList();
            }
            catch (ErpException e)
            {
                problems.Add($"Hoá đơn {i.Serial} số {i.InvoiceNo:00000000}: {e.Message}");
            }
            rows.AddRange(ErrorListRules.Rows(h.Kind, rows.Count + 1, before, beforeLines, after, other));
        }
        return (rows, problems);
    }
}

public static class EInvoiceErrorListEndpoints
{
    private static object LineView(ListLine? l) => l is null ? null! : new
    {
        code = l.Code, name = l.Name, unit = l.Unit, quantity = l.Quantity, unit_price = l.UnitPrice, net = l.Net, vat_rate = l.VatRate,
        vat_label = EInvoiceRules.RateLabel(l.VatRate), vat = l.Vat, total = l.Total,
    };

    private static object HeadView(EInvoiceService.ErrorListHead h, List<EInvoiceService.ErrorListItem> items, EInvoiceService.ErrorListProcessing? p) => new
    {
        id = h.Id, kind = h.Kind, list_no = h.ListNo, list_date = h.ListDate, partner_id = h.PartnerId, partner_name = h.PartnerName, partner_tax = h.PartnerTax,
        reason_code = h.ReasonCode, reason_label = EInvoiceAdjustReasons.All.TryGetValue(h.ReasonCode, out var rl) ? rl.Label : null,
        reason = h.Reason, note = h.Note,
        invoices = string.Join(", ", items.Select(i => $"{i.Serial}/{i.InvoiceNo}")),
        processing_id = p?.Id, processing_status = p?.Status, processing_serial = p?.Serial, processing_no = p?.InvoiceNo, processing_date = p?.IssueDate,
        items = items.Select(i => new
        {
            einvoice_id = i.EinvoiceId, template_code = i.TemplateCode, serial = i.Serial, invoice_no = i.InvoiceNo, issue_date = i.IssueDate,
            status = i.Status, kind = i.Kind, voucher_no = i.VoucherNo, total = i.Total,
            adjust_voucher_id = i.AdjustVoucherId, adjust_voucher_no = i.AdjustVoucherNo, adjust_voucher_type = i.AdjustVoucherType,
        }),
    };

    private static string Money(decimal v) => v.ToString("#,##0.##", CultureInfo.GetCultureInfo("vi-VN"));

    /// <summary>Mẫu số 01/BK-ĐCTT dạng Excel đúng bố cục văn bản: tiêu đề, hai bên, bảng 28 cột, lý do, chú thích (*) (**), chú ý, chữ ký hai bên.</summary>
    internal static byte[] FormXlsx(EInvoiceService.ErrorListHead h, List<ListRow> rows)
    {
        const int cols = 28;
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("01-BK-DCTT");
        ws.Style.Font.FontName = "Times New Roman";
        ws.Style.Font.FontSize = 11;
        void Line(int r, string text, bool bold = false, bool center = true, bool italic = false, int from = 1, int to = cols)
        {
            var rg = ws.Range(r, from, r, to).Merge();
            rg.Value = text;
            rg.Style.Font.Bold = bold;
            rg.Style.Font.Italic = italic;
            rg.Style.Alignment.Horizontal = center ? XLAlignmentHorizontalValues.Center : XLAlignmentHorizontalValues.Left;
            rg.Style.Alignment.WrapText = true;
        }
        Line(1, "Mẫu số: " + ErrorListRules.FormCode, from: 21, center: false);
        Line(2, "(Kèm theo Thông tư số 91/2026/TT-BTC ngày 30 tháng 6 năm 2026 của Bộ trưởng Bộ Tài chính)", italic: true, from: 21, center: false);
        Line(4, ErrorListRules.FormName.ToUpper(CultureInfo.GetCultureInfo("vi-VN")), bold: true);
        Line(5, $"Điều chỉnh {(h.Kind == "adjust" ? "☒" : "□")}    Thay thế {(h.Kind == "replace" ? "☒" : "□")}");
        Line(6, $"Ngày {h.ListDate:dd} tháng {h.ListDate:MM} năm {h.ListDate:yyyy}    Số: {h.ListNo}", italic: true);
        Line(8, "Chúng tôi gồm:", center: false);
        Line(9, "Công ty: " + h.CompanyName, center: false);
        Line(10, "Mã số thuế: " + (h.CompanyTax ?? ""), center: false);
        Line(11, "Địa chỉ: " + (h.CompanyAddress ?? ""), center: false);
        Line(12, "Và Công ty: " + (h.PartnerName ?? ""), center: false);
        Line(13, "Mã số thuế: " + (h.PartnerTax ?? ""), center: false);
        Line(14, "Địa chỉ: " + (h.PartnerAddress ?? ""), center: false);
        Line(15, "Hai bên cùng nhau xác nhận điều chỉnh/thay thế các hóa đơn sau:", center: false);
        const int hr = 16;
        ws.Range(hr, 1, hr + 1, 1).Merge().Value = "STT";
        ws.Range(hr, 2, hr, 13).Merge().Value = "Thông tin trước điều chỉnh/thay thế";
        ws.Range(hr, 14, hr, 24).Merge().Value = "Thông tin sau điều chỉnh/thay thế(*)";
        ws.Range(hr, 25, hr, 28).Merge().Value = "Chênh lệch (**)";
        string[] inv = ["Ký hiệu mẫu số hóa đơn", "Ký hiệu hóa đơn", "Số hóa đơn", "Tên hàng hóa dịch vụ", "Số lượng", "Đơn giá", "Thành tiền", "Thuế suất",
            "Thuế GTGT", "Tổng tiền", "Khác"];
        for (var c = 0; c < inv.Length; c++)
        {
            ws.Cell(hr + 1, 2 + c).Value = inv[c];
            ws.Cell(hr + 1, 14 + c).Value = inv[c];
        }
        ws.Cell(hr + 1, 13).Value = "Ghi chú";
        string[] diff = ["Tổng tiền trước thuế", "Thuế GTGT", "Tổng tiền thanh toán", "Khác"];
        for (var c = 0; c < diff.Length; c++) ws.Cell(hr + 1, 25 + c).Value = diff[c];
        for (var c = 1; c <= cols; c++) ws.Cell(hr + 2, c).Value = $"({c})";
        var head = ws.Range(hr, 1, hr + 2, cols);
        head.Style.Font.Bold = true;
        head.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        head.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        head.Style.Alignment.WrapText = true;
        var r = hr + 3;
        void Put(int c, ListInvoiceId id, ListLine? l)
        {
            ws.Cell(r, c).Value = id.TemplateCode;
            ws.Cell(r, c + 1).Value = id.Serial;
            ws.Cell(r, c + 2).Value = id.InvoiceNo is int n ? n.ToString("00000000", CultureInfo.InvariantCulture) : "";
            if (l is null) return;
            ws.Cell(r, c + 3).Value = l.Name;
            ws.Cell(r, c + 4).Value = l.Quantity;
            ws.Cell(r, c + 5).Value = l.UnitPrice;
            ws.Cell(r, c + 6).Value = l.Net;
            ws.Cell(r, c + 7).Value = EInvoiceRules.RateLabel(l.VatRate);
            ws.Cell(r, c + 8).Value = l.Vat;
            ws.Cell(r, c + 9).Value = l.Total;
        }
        foreach (var row in rows)
        {
            ws.Cell(r, 1).Value = row.No;
            Put(2, row.Before, row.BeforeLine);
            ws.Cell(r, 13).Value = row.Note;
            Put(14, row.After, row.AfterLine);
            ws.Cell(r, 25).Value = row.DiffNet;
            ws.Cell(r, 26).Value = row.DiffVat;
            ws.Cell(r, 27).Value = row.DiffTotal;
            foreach (var c in new[] { 2, 3, 4, 14, 15, 16 }) ws.Cell(r, c).Style.NumberFormat.Format = "@";
            r++;
        }
        // Dòng cộng chênh lệch — căn cứ số tiền hoá đơn điều chỉnh.
        ws.Range(r, 1, r, 24).Merge().Value = "Cộng";
        ws.Cell(r, 25).Value = rows.Sum(x => x.DiffNet);
        ws.Cell(r, 26).Value = rows.Sum(x => x.DiffVat);
        ws.Cell(r, 27).Value = rows.Sum(x => x.DiffTotal);
        ws.Range(r, 1, r, cols).Style.Font.Bold = true;
        var table = ws.Range(hr, 1, r, cols);
        table.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        table.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        ws.Range(hr + 3, 1, r, cols).Style.Alignment.WrapText = true;
        foreach (var c in new[] { 6, 7, 8, 10, 11, 18, 19, 20, 22, 23, 25, 26, 27 }) ws.Range(hr + 3, c, r, c).Style.NumberFormat.Format = "#,##0.######;-#,##0.######;0";
        r += 2;
        Line(r++, "Lý do điều chỉnh/thay thế: " + h.Reason
                  + (EInvoiceAdjustReasons.All.TryGetValue(h.ReasonCode, out var rl) ? $" (mã {h.ReasonCode} — {rl.Label})" : ""), center: false);
        Line(r++, "(*) Đối với hóa đơn thay thế cho nhiều hóa đơn thì thông tin ở mục “Thông tin sau điều chỉnh/thay thế” là căn cứ để lập hóa đơn thay thế.", center: false, italic: true);
        Line(r++, "(**) Đối với hóa đơn điều chỉnh cho nhiều hóa đơn thì thông tin ở mục “Chênh lệch” là căn cứ để lập hóa đơn điều chỉnh.", center: false, italic: true);
        Line(r++, "Chú ý: - Hình thức 01 hóa đơn điều chỉnh/thay thế cho nhiều hóa đơn chỉ áp dụng đối với hóa đơn đã lập cho cùng 01 người mua trong cùng 1 tháng và cùng sai "
                  + "thông tin (VD: cùng sai thông tin về thuế suất hoặc cùng sai thông tin về tiền thuế hoặc sai thông tin về tên hàng hóa);", center: false, italic: true);
        Line(r++, "- Trường hợp bên bán là tổ chức tài chính, ngân hàng thì không bắt buộc bên mua phải có ký số;", center: false, italic: true);
        Line(r++, "- Trường hợp bên mua không cung cấp thông tin thì không bắt buộc bên mua phải có ký số.", center: false, italic: true);
        r++;
        Line(r, "…….., ngày……..tháng…….năm……..", italic: true, from: 1, to: 13);
        Line(r, "…….., ngày……..tháng…….năm……..", italic: true, from: 14, to: cols);
        Line(r + 1, "NGƯỜI ĐẠI DIỆN THEO PHÁP LUẬT BÊN MUA", bold: true, from: 1, to: 13);
        Line(r + 1, "NGƯỜI ĐẠI DIỆN THEO PHÁP LUẬT BÊN BÁN", bold: true, from: 14, to: cols);
        Line(r + 2, "(Chữ ký số, chữ ký điện tử)", italic: true, from: 1, to: 13);
        Line(r + 2, "(Chữ ký số, chữ ký điện tử)", italic: true, from: 14, to: cols);
        double[] widths = [5, 8, 9, 10, 22, 8, 12, 14, 7, 12, 14, 7, 28, 8, 9, 10, 22, 8, 12, 14, 7, 12, 14, 7, 14, 12, 14, 7];
        for (var c = 0; c < cols; c++) ws.Column(c + 1).Width = widths[c];
        ws.Row(hr + 1).Height = 45;
        ws.PageSetup.PageOrientation = XLPageOrientation.Landscape;
        ws.PageSetup.PaperSize = XLPaperSize.A3Paper;
        ws.PageSetup.FitToPages(1, 0);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/einvoice/error-lists").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db, DateTime? from, DateTime? to) =>
        {
            await using var conn = await db.OpenAsync();
            var heads = (await conn.QueryAsync<EInvoiceService.ErrorListHead>("""
                select l.id as "Id", l.kind as "Kind", l.list_no as "ListNo", l.list_date::timestamp as "ListDate", l.partner_id as "PartnerId",
                       l.reason_code as "ReasonCode", l.reason as "Reason", l.note as "Note", p.name as "PartnerName", p.tax_code as "PartnerTax",
                       p.address as "PartnerAddress", c.name as "CompanyName", c.tax_code as "CompanyTax", c.address as "CompanyAddress"
                from einvoice_error_lists l join companies c on c.id = l.company_id left join partners p on p.id = l.partner_id
                where l.company_id = @companyId and (@from::date is null or l.list_date >= @from::date) and (@to::date is null or l.list_date <= @to::date)
                order by l.list_date desc, l.id desc
                """, new { companyId = ctx.CompanyId(), from, to })).ToList();
            var items = (await EInvoiceService.ErrorListItemsAsync(conn, null, heads.Select(h => h.Id).ToArray())).ToLookup(i => i.ListId);
            var result = new List<object>();
            foreach (var h in heads) result.Add(HeadView(h, items[h.Id].ToList(), await EInvoiceService.ErrorListProcessingAsync(conn, null, h.Id)));
            return Results.Ok(result);
        }).RequirePerm(Perm.VoucherView);

        // Chi tiết + các dòng 28 cột tính theo chứng từ hiện tại.
        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var (h, items) = await EInvoiceService.LoadErrorListAsync(conn, null, ctx.CompanyId(), id);
            var p = await EInvoiceService.ErrorListProcessingAsync(conn, null, id);
            var (rows, problems) = await EInvoiceService.ErrorListRowsAsync(conn, ctx.CompanyId(), h, items, p);
            return Results.Ok(new
            {
                list = HeadView(h, items, p), problems,
                rows = rows.Select(r => new
                {
                    no = r.No, before_serial = r.Before.TemplateCode + r.Before.Serial, before_no = r.Before.InvoiceNo, before = LineView(r.BeforeLine),
                    after_serial = r.After.TemplateCode + r.After.Serial, after_no = r.After.InvoiceNo, after = LineView(r.AfterLine), note = r.Note,
                    diff_net = r.DiffNet, diff_vat = r.DiffVat, diff_total = r.DiffTotal,
                }),
                total_diff_net = rows.Sum(r => r.DiffNet), total_diff_vat = rows.Sum(r => r.DiffVat), total_diff = rows.Sum(r => r.DiffTotal),
            });
        }).RequirePerm(Perm.VoucherView);

        // Hoá đơn còn hiệu lực của người mua trong tháng (chọn đưa vào bảng kê) + chứng từ điều chỉnh chưa có hoá đơn.
        g.MapGet("/candidates", async (HttpContext ctx, Db db, int partnerId, DateTime month, int? listId) =>
        {
            await using var conn = await db.OpenAsync();
            var from = new DateTime(month.Year, month.Month, 1);
            var invoices = await conn.QueryAsync("""
                select e.id, e.template_code, e.serial, e.invoice_no, e.issue_date::timestamp as issue_date, e.kind, e.total_payment as total, v.voucher_no,
                       (select l.list_no from einvoice_error_list_items t join einvoice_error_lists l on l.id = t.list_id
                        where t.einvoice_id = e.id and l.id <> coalesce(@listId, 0)
                          and not exists(select 1 from einvoices x where x.error_list_id = l.id and x.status in ('sent','issued','accepted')) limit 1) as other_list,
                       exists(select 1 from einvoices x where x.related_id = e.id and x.status in ('draft','error')) as pending
                from einvoices e join vouchers v on v.id = e.voucher_id
                where e.company_id = @companyId and v.partner_id = @partnerId and e.status in ('sent','issued','accepted') and e.kind <> 'adjust'
                  and e.issue_date >= @from and e.issue_date < @to
                order by e.issue_date, e.serial, e.invoice_no
                """, new { companyId = ctx.CompanyId(), partnerId, from, to = from.AddMonths(1), listId });
            var vouchers = await conn.QueryAsync("""
                select v.id, v.voucher_type, v.voucher_no, v.voucher_date::timestamp as voucher_date, v.total_goods - v.total_discount + v.total_vat as total,
                       v.description,
                       (select string_agg(distinct s.voucher_id::text, ',') from trade_lines t join trade_lines s on s.id = t.source_line_id where t.voucher_id = v.id) as source_vouchers
                from vouchers v
                where v.company_id = @companyId and v.partner_id = @partnerId and v.voucher_type in ('HD', 'TL') and v.status = 'posted'
                  and not v.invoice_external and v.rebate_invoice_id is null
                  and not exists(select 1 from einvoices x where (x.voucher_id = v.id or x.id in (select einvoice_id from einvoice_vouchers where voucher_id = v.id))
                                 and x.status not in ('cancelled', 'replaced') and coalesce(x.error_list_id, 0) <> coalesce(@listId, 0))
                order by v.voucher_date desc, v.voucher_no desc
                limit 500
                """, new { companyId = ctx.CompanyId(), partnerId, listId });
            return Results.Ok(new { invoices, vouchers });
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}/xlsx", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var (h, items) = await EInvoiceService.LoadErrorListAsync(conn, null, ctx.CompanyId(), id);
            var p = await EInvoiceService.ErrorListProcessingAsync(conn, null, id);
            var (rows, problems) = await EInvoiceService.ErrorListRowsAsync(conn, ctx.CompanyId(), h, items, p);
            if (problems.Count > 0) throw new ErpException("Chưa dựng được bảng kê:\n• " + string.Join("\n• ", problems));
            var safe = string.Concat(h.ListNo.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
            return Results.File(FormXlsx(h, rows), Excel.ContentType, $"01_BK_DCTT_{safe}.xlsx");
        }).RequirePerm(Perm.VoucherView).DataExport(ExportKind.Form);

        g.MapPost("", async (HttpContext ctx, EInvoiceService s, ErrorListInput i)
            => Results.Ok(new { id = await s.SaveErrorListAsync(ctx.CompanyId(), ctx.UserId(), null, i) })).RequirePerm(Perm.EInvoiceIssue);
        g.MapPut("/{id:int}", async (HttpContext ctx, EInvoiceService s, int id, ErrorListInput i)
            => Results.Ok(new { id = await s.SaveErrorListAsync(ctx.CompanyId(), ctx.UserId(), id, i) })).RequirePerm(Perm.EInvoiceIssue);
        g.MapDelete("/{id:int}", async (HttpContext ctx, EInvoiceService s, int id) =>
        {
            await s.DeleteErrorListAsync(ctx.CompanyId(), ctx.UserId(), id);
            return Results.Ok();
        }).RequirePerm(Perm.EInvoiceIssue);
        // Lập bản nháp hoá đơn xử lý (thay thế / điều chỉnh cho nhiều hoá đơn); phát hành ở màn Hoá đơn điện tử như hoá đơn khác.
        g.MapPost("/{id:int}/prepare", async (HttpContext ctx, EInvoiceService s, int id, ErrorListPrepareInput? i)
            => Results.Ok(new { id = await s.PrepareErrorListAsync(ctx.CompanyId(), ctx.UserId(), id, i?.SeriesId) })).RequirePerm(Perm.EInvoiceIssue);
    }
}
