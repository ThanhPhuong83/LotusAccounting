using System.Data;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record TaxNoticeDoneInput(DateTime? ReplyDate, string? ReplyNote);
public sealed record TaxNoticeReplyInput(DateTime? NoticeDate, string? Place);

/// <summary>
/// Sổ thông báo của cơ quan thuế về hoá đơn điện tử (179 — <see cref="TaxNoticeRules"/>): ghi thông báo nhận được (mẫu Phụ lục IV TT 91/2026), hạn xử lý,
/// trạng thái đang mở / đã xử lý; 01/TB-RSĐT lập 04/SS-HĐĐT loại 2 (giải trình) từ các hoá đơn nêu trên thông báo — gửi 04/SS thì coi là đã trả lời.
/// Danh sách gộp thêm kết quả đã ghi ở chứng từ gửi đi (01/ĐKTĐ → 01/TB-ĐKĐT, 04/SS → 01/TB-SSĐT, 01/TH-HĐĐT → 01/TB-KTDL) để thành một sổ.
/// </summary>
public static class EInvoiceTaxNoticeEndpoints
{
    private sealed record Head(int Id, string Form, string NoticeNo, DateTime NoticeDate, DateTime ReceivedDate, string? Authority, string? Content, string? Result,
        DateTime? DueDate, DateTime? EffectiveFrom, DateTime? EffectiveTo, string? Scope, string Status, DateTime? ReplyDate, string? ReplyNote,
        int? ReplyErrorNoticeId, string? ReplyStatus, DateTime? ReplyNoticeDate, string? Note, string? CreatedBy, DateTime CreatedAt);
    private sealed record LineRow(int NoticeId, int LineNo, string TemplateCode, string Serial, int InvoiceNo, DateTime? InvoiceDate, string? ApplyType,
        string? Reason, long? EinvoiceId, string? EinvoiceStatus, string? EinvoiceKind, string? VoucherNo, string? Customer);

    private const string HeadSql = """
        select t.id as "Id", t.form as "Form", t.notice_no as "NoticeNo", t.notice_date::timestamp as "NoticeDate", t.received_date::timestamp as "ReceivedDate",
               t.authority as "Authority", t.content as "Content", t.result as "Result", t.due_date::timestamp as "DueDate", t.effective_from as "EffectiveFrom",
               t.effective_to as "EffectiveTo", t.scope as "Scope", t.status as "Status", t.reply_date::timestamp as "ReplyDate", t.reply_note as "ReplyNote",
               t.reply_error_notice_id as "ReplyErrorNoticeId", n.status as "ReplyStatus", n.notice_date::timestamp as "ReplyNoticeDate", t.note as "Note",
               u.full_name as "CreatedBy", t.created_at as "CreatedAt"
        from einvoice_tax_notices t left join einvoice_error_notices n on n.id = t.reply_error_notice_id left join users u on u.id = t.created_by
        """;

    private static async Task<List<LineRow>> LinesAsync(IDbConnection conn, IDbTransaction? tx, int[] ids) => (await conn.QueryAsync<LineRow>("""
        select l.notice_id as "NoticeId", l.line_no as "LineNo", l.template_code as "TemplateCode", l.serial as "Serial", l.invoice_no as "InvoiceNo",
               l.invoice_date::timestamp as "InvoiceDate", l.apply_type as "ApplyType", l.reason as "Reason", l.einvoice_id as "EinvoiceId",
               e.status as "EinvoiceStatus", e.kind as "EinvoiceKind", v.voucher_no as "VoucherNo", p.name as "Customer"
        from einvoice_tax_notice_lines l left join einvoices e on e.id = l.einvoice_id left join vouchers v on v.id = e.voucher_id
        left join partners p on p.id = v.partner_id
        where l.notice_id = any(@ids) order by l.notice_id, l.line_no
        """, new { ids }, tx)).ToList();

    private static async Task<(Head Head, List<LineRow> Lines)> LoadAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int id, bool forUpdate = false)
    {
        var h = await conn.QuerySingleOrDefaultAsync<Head>(HeadSql + " where t.id = @id and t.company_id = @companyId" + (forUpdate ? " for update of t" : ""),
                    new { id, companyId }, tx)
                ?? throw new ErpException("Không tìm thấy thông báo của cơ quan thuế.", 404);
        return (h, await LinesAsync(conn, tx, [id]));
    }

    /// <summary>01/TB-RSĐT đã trả lời: 04/SS giải trình gắn với thông báo đã gửi / được tiếp nhận.</summary>
    private static bool Replied(Head h) => h.ReplyStatus is "sent" or "accepted";

    private static object Dto(Head h, List<LineRow> lines, DateTime today)
    {
        var f = TaxNoticeRules.Of(h.Form)!;
        var open = h.Status == "open" && !Replied(h);
        return new
        {
            id = h.Id, source = "notice", form = h.Form, form_code = f.Form, form_title = f.Title, notice_no = h.NoticeNo, notice_date = h.NoticeDate,
            received_date = h.ReceivedDate, authority = h.Authority, content = h.Content, result = h.Result,
            result_label = h.Result is null ? null : h.Result == "accepted" ? f.AcceptLabel : f.RejectLabel,
            due_date = h.DueDate, overdue = open && h.DueDate is DateTime d && d.Date < today, effective_from = h.EffectiveFrom, effective_to = h.EffectiveTo,
            scope = h.Scope, status = h.Status == "open" && Replied(h) ? "replied" : h.Status, reply_date = h.ReplyDate, reply_note = h.ReplyNote, reply_error_notice_id = h.ReplyErrorNoticeId,
            reply_status = h.ReplyStatus, reply_notice_date = h.ReplyNoticeDate, note = h.Note, created_by = h.CreatedBy, created_at = h.CreatedAt,
            lines = lines.Select(l => new
            {
                line_no = l.LineNo, template_code = l.TemplateCode, serial = l.Serial, invoice_no = l.InvoiceNo, invoice_date = l.InvoiceDate, apply_type = l.ApplyType,
                reason = l.Reason, einvoice_id = l.EinvoiceId, einvoice_status = l.EinvoiceStatus, einvoice_kind = l.EinvoiceKind, voucher_no = l.VoucherNo, customer = l.Customer,
            }),
            unmatched = lines.Count(l => l.EinvoiceId is null),
        };
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static async Task<int> SaveAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int? id, TaxNoticeInput i)
    {
        var errs = TaxNoticeRules.Validate(i, DateTime.Today);
        if (errs.Count > 0) throw new ErpException(string.Join("\n", errs));
        var f = TaxNoticeRules.Of(i.Form)!;
        var no = i.NoticeNo!.Trim();
        if (await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from einvoice_tax_notices where company_id = @companyId and form = @form and notice_no = @no and notice_date = @date
                  and id <> coalesce(@id, 0))
                """, new { companyId, form = f.Code, no, date = i.NoticeDate!.Value.Date, id }, tx))
            throw new ErpException($"Đã ghi thông báo {f.Form} số {no} ngày {i.NoticeDate:dd'/'MM'/'yyyy}.", 409);
        var p = new
        {
            companyId, userId, id, form = f.Code, no, date = i.NoticeDate.Value.Date, received = i.ReceivedDate!.Value.Date, authority = Clean(i.Authority),
            content = Clean(i.Content), result = i.Result, due = i.DueDate?.Date ?? TaxNoticeRules.DefaultDue(f.Code, i.ReceivedDate.Value),
            from = i.EffectiveFrom, to = i.EffectiveTo, scope = i.Scope, note = Clean(i.Note), status = TaxNoticeRules.InitialStatus(f, i.Result),
        };
        if (id is null)
            id = await conn.ExecuteScalarAsync<int>("""
                insert into einvoice_tax_notices(company_id, form, notice_no, notice_date, received_date, authority, content, result, due_date, effective_from,
                    effective_to, scope, status, note, created_by)
                values (@companyId, @form, @no, @date, @received, @authority, @content, @result, @due, @from, @to, @scope, @status, @note, @userId) returning id
                """, p, tx);
        else
        {
            await conn.ExecuteAsync("""
                update einvoice_tax_notices set form = @form, notice_no = @no, notice_date = @date, received_date = @received, authority = @authority, content = @content,
                    result = @result, due_date = @due, effective_from = @from, effective_to = @to, scope = @scope, note = @note,
                    status = case when status = 'done' and reply_date is not null then status else @status end, updated_at = now()
                where id = @id
                """, p, tx);
            await conn.ExecuteAsync("delete from einvoice_tax_notice_lines where notice_id = @id", new { id }, tx);
        }
        var lines = i.Lines ?? [];
        for (var k = 0; k < lines.Count; k++)
        {
            var l = lines[k];
            var tpl = l.TemplateCode!.Trim();
            var serial = l.Serial!.Trim().ToUpperInvariant();
            // Hoá đơn của đơn vị trong phần mềm (đã cấp số): ký hiệu mẫu + ký hiệu + số.
            var eid = await conn.ExecuteScalarAsync<long?>("""
                select id from einvoices where company_id = @companyId and template_code = @tpl and serial = @serial and invoice_no = @no2 limit 1
                """, new { companyId, tpl, serial, no2 = l.InvoiceNo }, tx);
            await conn.ExecuteAsync("""
                insert into einvoice_tax_notice_lines(notice_id, line_no, template_code, serial, invoice_no, invoice_date, apply_type, reason, einvoice_id)
                values (@id, @n, @tpl, @serial, @no2, @d, @apply, @reason, @eid)
                """, new { id, n = k + 1, tpl, serial, no2 = l.InvoiceNo, d = l.InvoiceDate?.Date, apply = Clean(l.ApplyType), reason = Clean(l.Reason), eid }, tx);
        }
        return id.Value;
    }

    /// <summary>Kết quả cơ quan thuế đã ghi ở chứng từ gửi đi — dòng chỉ đọc của sổ (sửa ở màn chứng từ đó).</summary>
    private static async Task<List<object>> DerivedAsync(IDbConnection conn, int companyId, DateTime from, DateTime to)
    {
        var rows = await conn.QueryAsync<(string Source, int SourceId, string Form, string? No, DateTime Date, string Result, string Content, string? Reason, string Screen)>("""
            select 'registration', r.id, 'dkdt', r.notice_no, coalesce(r.accepted_date, r.updated_at::date)::timestamp, r.status,
                   'Tờ khai 01/ĐKTĐ-HĐĐT ' || case when r.delegation_role = 'delegator' then 'ủy nhiệm lập hoá đơn' when r.delegation_role = 'receiver' then 'nhận ủy nhiệm lập hoá đơn'
                       when r.kind = 'new' then 'đăng ký mới' else 'thay đổi thông tin' end || ' ngày ' || to_char(r.reg_date, 'DD/MM/YYYY'),
                   r.reject_reason, 'sales/einvoice-registration'
            from einvoice_registrations r where r.company_id = @companyId and r.status in ('accepted', 'rejected')
            union all
            select 'error_notice', n.id, 'ssdt', n.result_no, coalesce(n.result_date, n.updated_at::date)::timestamp, n.status,
                   'Thông báo 04/SS-HĐĐT ngày ' || to_char(n.notice_date, 'DD/MM/YYYY') || case when n.kind = 2 then ' (giải trình theo thông báo của CQT)' else '' end,
                   n.reject_reason, 'sales/einvoice-error-notices'
            from einvoice_error_notices n where n.company_id = @companyId and n.status in ('accepted', 'rejected')
            union all
            select 'summary', m.id, 'ktdl', m.result_no, coalesce(m.result_date, m.updated_at::date)::timestamp, m.status,
                   'Bảng tổng hợp 01/TH-HĐĐT ' || case when m.period_type = 'T' then 'tháng ' else 'quý ' end || m.period_no || '/' || m.period_year || ' số ' || m.seq_no,
                   m.reject_reason, 'invoice/summaries'
            from einvoice_summaries m where m.company_id = @companyId and m.status in ('accepted', 'rejected')
            """, new { companyId });
        return rows.Where(r => r.Date.Date >= from && r.Date.Date <= to).OrderByDescending(r => r.Date).Select(r =>
        {
            var f = TaxNoticeRules.Of(r.Form)!;
            return (object)new
            {
                id = $"{r.Source}-{r.SourceId}", source = r.Source, source_id = r.SourceId, screen = r.Screen, form = r.Form, form_code = f.Form, form_title = f.Title,
                notice_no = r.No, notice_date = r.Date, received_date = r.Date, content = r.Content + (r.Reason is null ? "" : " — " + r.Reason),
                result = r.Result, result_label = r.Result == "accepted" ? f.AcceptLabel : f.RejectLabel, status = "done", overdue = false,
                lines = Array.Empty<object>(), unmatched = 0,
            };
        }).ToList();
    }

    /// <summary>Thông báo ngừng / tiếp tục sử dụng hoá đơn của đơn vị (dùng khi phát hành).</summary>
    internal static async Task<string?> StopErrorAsync(IDbConnection conn, IDbTransaction? tx, int companyId, DateTime at, string serial)
    {
        var list = await conn.QueryAsync<StopNotice>("""
            select form as "Form", notice_no as "NoticeNo", notice_date::timestamp as "NoticeDate", effective_from as "From", effective_to as "To", scope as "Scope"
            from einvoice_tax_notices where company_id = @companyId and form in ('nsd', 'sd') and effective_from is not null
            """, new { companyId }, tx);
        return TaxNoticeRules.Stopped(list, at, EInvoiceAdjustReasons.CashRegister(serial));
    }

    /// <summary>Việc cần làm: thông báo đang mở (quá hạn / còn hạn), thông báo ngừng sử dụng đang hiệu lực.</summary>
    internal static async Task<(int Open, int Overdue, DateTime? NextDue, string? Forms)> OpenAsync(IDbConnection conn, int companyId, DateTime today)
    {
        var rows = (await conn.QueryAsync<(int Id, string Form, DateTime? Due, string? ReplyStatus)>("""
            select t.id, t.form, t.due_date::timestamp, n.status from einvoice_tax_notices t left join einvoice_error_notices n on n.id = t.reply_error_notice_id
            where t.company_id = @companyId and t.status = 'open'
            """, new { companyId })).Where(r => r.ReplyStatus is not ("sent" or "accepted")).ToList();
        return (rows.Count, rows.Count(r => r.Due < today), rows.Where(r => r.Due >= today).Min(r => r.Due),
            string.Join(", ", rows.Select(r => TaxNoticeRules.Of(r.Form)!.Form).Distinct()));
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/einvoice/tax-notices").RequireAuthorization().CompanyScope();

        g.MapGet("/forms", () => Results.Ok(TaxNoticeRules.Forms.Select(f => new
        {
            code = f.Code, form = f.Form, title = f.Title, action = f.Action, result = f.Result, effective = f.Effective, lines = f.Lines,
            accept_label = f.AcceptLabel, reject_label = f.RejectLabel, default_due_days = f.Code == "rsdt" ? TaxNoticeRules.RsdtDays : (int?)null,
        })));

        g.MapGet("", async (HttpContext ctx, Db db, int? year, bool? openOnly) =>
        {
            var companyId = ctx.CompanyId();
            var y = year ?? DateTime.Today.Year;
            var from = new DateTime(y, 1, 1);
            var to = new DateTime(y, 12, 31);
            var today = DateTime.Today;
            await using var conn = await db.OpenAsync();
            // Thông báo đang mở của năm trước vẫn hiện (chưa xử lý xong).
            var heads = (await conn.QueryAsync<Head>(HeadSql + """
                 where t.company_id = @companyId and ((t.received_date between @from and @to) or t.status = 'open')
                 order by t.received_date desc, t.id desc
                """, new { companyId, from, to })).ToList();
            var lines = (await LinesAsync(conn, null, heads.Select(h => h.Id).ToArray())).ToLookup(l => l.NoticeId);
            var list = heads.Where(h => openOnly != true || (h.Status == "open" && !Replied(h))).Select(h => Dto(h, lines[h.Id].ToList(), today)).ToList();
            if (openOnly != true) list.AddRange(await DerivedAsync(conn, companyId, from, to));
            return Results.Ok(list);
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var (h, l) = await LoadAsync(conn, null, ctx.CompanyId(), id);
            return Results.Ok(Dto(h, l, DateTime.Today));
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, TaxNoticeInput i) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var id = await SaveAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), null, i);
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "create", "einvoice_tax_notices", id, i.NoticeNo);
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.EInvoiceIssue);

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, TaxNoticeInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var (h, _) = await LoadAsync(conn, tx, companyId, id, true);
            if (h.ReplyErrorNoticeId is not null && i.Form != h.Form)
                throw new ErpException("Thông báo đã lập 04/SS giải trình — không đổi mẫu thông báo.", 409);
            await SaveAsync(conn, tx, companyId, ctx.UserId(), id, i);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "einvoice_tax_notices", id);
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.EInvoiceIssue);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var (h, _) = await LoadAsync(conn, null, companyId, id);
            if (Replied(h)) throw new ErpException("Thông báo đã trả lời bằng 04/SS đã gửi — không xoá.", 409);
            await conn.ExecuteAsync("delete from einvoice_tax_notices where id = @id", new { id });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "einvoice_tax_notices", id, h.NoticeNo);
            return Results.Ok();
        }).RequirePerm(Perm.EInvoiceIssue);

        // Đã xử lý: ngày + nội dung (VD đã điều chỉnh / thay thế hoá đơn, đã gửi văn bản giải trình, đã chuyển sang hoá đơn có mã).
        g.MapPost("/{id:int}/done", async (HttpContext ctx, Db db, int id, TaxNoticeDoneInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var (h, _) = await LoadAsync(conn, null, companyId, id);
            if (h.Status == "done") throw new ErpException("Thông báo đã ở trạng thái đã xử lý.", 409);
            var date = (i.ReplyDate ?? throw new ErpException("Nhập ngày xử lý.")).Date;
            if (date > DateTime.Today) throw new ErpException("Ngày xử lý không được sau hôm nay.");
            if (date < h.ReceivedDate.Date) throw new ErpException("Ngày xử lý không được trước ngày nhận thông báo.");
            var note = Clean(i.ReplyNote);
            if (note is null || note.Length < 5) throw new ErpException("Nhập nội dung đã xử lý (tối thiểu 5 ký tự).");
            if (note.Length > 1000) throw new ErpException("Nội dung đã xử lý tối đa 1000 ký tự.");
            await conn.ExecuteAsync("update einvoice_tax_notices set status = 'done', reply_date = @date, reply_note = @note, updated_at = now() where id = @id",
                new { id, date, note });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "done", "einvoice_tax_notices", id, note);
            return Results.Ok();
        }).RequirePerm(Perm.EInvoiceIssue);

        g.MapPost("/{id:int}/reopen", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var (h, _) = await LoadAsync(conn, null, companyId, id);
            if (h.Status != "done") throw new ErpException("Thông báo đang mở.", 409);
            await conn.ExecuteAsync("update einvoice_tax_notices set status = 'open', reply_date = null, reply_note = null, updated_at = now() where id = @id", new { id });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "reopen", "einvoice_tax_notices", id);
            return Results.Ok();
        }).RequirePerm(Perm.EInvoiceIssue);

        // 01/TB-RSĐT → 04/SS-HĐĐT loại 2 (cột 8 "giải trình", số / ngày thông báo của CQT); nội dung giải trình người dùng nhập ở màn 04/SS.
        g.MapPost("/{id:int}/reply-notice", async (HttpContext ctx, Db db, int id, TaxNoticeReplyInput? i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var (h, lines) = await LoadAsync(conn, tx, companyId, id, true);
            if (h.Form != "rsdt") throw new ErpException("Chỉ lập 04/SS giải trình từ thông báo hoá đơn điện tử cần rà soát (01/TB-RSĐT).");
            if (h.ReplyErrorNoticeId is int existing) { await tx.RollbackAsync(); return Results.Ok(new { id = existing, existing = true }); }
            var found = lines.Where(l => l.EinvoiceId is not null).ToList();
            if (found.Count == 0)
                throw new ErpException("Không hoá đơn nào trên thông báo có trong phần mềm (theo ký hiệu mẫu, ký hiệu, số) — kiểm tra lại dòng thông báo.");
            var date = (i?.NoticeDate ?? DateTime.Today).Date;
            if (date < h.ReceivedDate.Date) throw new ErpException("Ngày lập 04/SS không được trước ngày nhận thông báo của cơ quan thuế.");
            var place = Clean(i?.Place);
            var nid = await conn.ExecuteScalarAsync<int>("""
                insert into einvoice_error_notices(company_id, kind, notice_date, place, tax_notice_no, tax_notice_date, note, created_by)
                values (@companyId, 2, @date, @place, @no, @tdate, @note, @userId) returning id
                """, new { companyId, date, place, no = h.NoticeNo, tdate = h.NoticeDate.Date, note = $"Lập từ sổ thông báo của cơ quan thuế (01/TB-RSĐT số {h.NoticeNo})",
                userId = ctx.UserId() }, tx);
            for (var k = 0; k < found.Count; k++)
                await conn.ExecuteAsync("insert into einvoice_error_notice_lines(notice_id, line_no, einvoice_id, nature, reason) values (@nid, @n, @e, 'explain', '')",
                    new { nid, n = k + 1, e = found[k].EinvoiceId }, tx);
            await conn.ExecuteAsync("update einvoice_tax_notices set reply_error_notice_id = @nid, updated_at = now() where id = @id", new { nid, id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "reply", "einvoice_tax_notices", id, $"04/SS #{nid}");
            await tx.CommitAsync();
            return Results.Ok(new { id = nid, existing = false, skipped = lines.Count - found.Count });
        }).RequirePerm(Perm.EInvoiceIssue);
    }
}
