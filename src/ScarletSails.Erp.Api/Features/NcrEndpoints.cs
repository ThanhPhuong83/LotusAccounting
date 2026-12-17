using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record NcrInput(DateTime Date, string? Source, string? Title, string? Description, string? Severity, int? ItemId, decimal? Quantity, string? LotNo, int? PartnerId, int? ProductionOrderId, int? OperationId,
    int? ReasonId, int? QcCheckId, int? QcInspectionId, int? CrmCaseId, int? ReworkOrderId, string? Treatment, string? TreatmentNote, string? RootCause, string? NoActionReason, int? OwnerId);
public sealed record NcrActionInput(string? Kind, string? Description, string? Assignee, DateTime DueDate, DateTime? DoneDate, string? Result);
public sealed record NcrVerifyInput(DateTime Date, bool Effective, string? Note);
public sealed record NcrCloseInput(DateTime Date);

/// <summary>Phiếu không phù hợp (272): hàng lỗi xử lý thế nào, nguyên nhân, việc khắc phục, kiểm lại hiệu lực. Nối với phiếu kiểm, lệnh sản xuất, khiếu nại của khách.</summary>
public static class NcrEndpoints
{
    private static string? Clean(string? s, int max, string label)
    {
        s = string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        return s?.Length > max ? throw new ErpException($"{label} tối đa {max} ký tự.") : s;
    }

    private sealed record Head(int Id, string No, DateTime Date, string Status, string? Treatment, string? RootCause, string? NoAction);

    private static async Task<Head> LoadAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int id, bool open = true)
    {
        var h = await conn.QuerySingleOrDefaultAsync<Head>("""
            select id as "Id", ncr_no as "No", ncr_date::timestamp as "Date", status as "Status", treatment as "Treatment", root_cause as "RootCause", no_action_reason as "NoAction" from ncrs where id = @id and company_id = @companyId for update
            """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy phiếu không phù hợp.", 404);
        if (open && h.Status != "open") throw new ErpException($"Phiếu {h.No} đã {(h.Status == "closed" ? "đóng" : "huỷ")}. Mở lại rồi sửa.", 409);
        return h;
    }

    private static async Task<Dictionary<int, string>> StagesAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int[] ids)
    {
        var heads = (await conn.QueryAsync<(int Id, string Status, bool NoAction)>("select id, status, no_action_reason is not null from ncrs where id = any(@ids)", new { ids }, tx)).ToList();
        var acts = (await conn.QueryAsync<(int Ncr, DateTime? Done, DateTime At)>("select ncr_id, done_date::timestamp, created_at from ncr_actions where ncr_id = any(@ids)", new { ids }, tx)).ToLookup(a => a.Ncr, a => new NcrAction(a.Done, a.At));
        var last = (await conn.QueryAsync<(int Ncr, bool Effective, DateTime At)>("select distinct on (ncr_id) ncr_id, effective, created_at from ncr_verifications where ncr_id = any(@ids) order by ncr_id, id desc", new { ids }, tx))
            .ToDictionary(v => v.Ncr, v => new NcrVerification(v.Effective, v.At));
        return heads.ToDictionary(h => h.Id, h => ProductionQuality.Stage(h.Status, acts[h.Id].ToList(), last.GetValueOrDefault(h.Id), h.NoAction));
    }

    private const string ListSql = """
        select n.id, n.ncr_no, n.ncr_date, n.source, n.title, n.description, n.severity, n.item_id, i.code as item_code, i.name as item_name, i.unit, n.quantity, n.lot_no, n.partner_id, p.code as partner_code, p.name as partner_name,
               n.production_order_id, o.code as production_order_code, n.operation_id, op.seq, op.name as operation_name, n.reason_id, r.name as reason_name, n.qc_check_id, c.check_no, n.qc_inspection_id, q.insp_no,
               n.crm_case_id, cs.code as case_code, cs.subject as case_subject, n.rework_order_id, ro.code as rework_order_code, n.treatment, n.treatment_note, n.root_cause, n.no_action_reason, n.owner_id, u.full_name as owner_name, n.status, n.closed_date,
               cu.full_name as created_by_name, (select count(*) from ncr_actions a where a.ncr_id = n.id)::int as action_count, (select count(*) from ncr_actions a where a.ncr_id = n.id and a.done_date is not null)::int as done_count,
               (select min(a.due_date) from ncr_actions a where a.ncr_id = n.id and a.done_date is null) as next_due, (select count(*) from attachments t where t.ncr_id = n.id)::int as attachments,
               n.compensation_voucher_id, cv.voucher_no as compensation_voucher_no, cv.posting_date as compensation_date,
               (select sum(l.amount) from voucher_lines l where l.voucher_id = n.compensation_voucher_id) as compensation_amount
        from ncrs n left join vouchers cv on cv.id = n.compensation_voucher_id left join items i on i.id = n.item_id left join partners p on p.id = n.partner_id left join production_orders o on o.id = n.production_order_id left join production_order_operations op on op.id = n.operation_id
        left join defect_reasons r on r.id = n.reason_id left join qc_checks c on c.id = n.qc_check_id left join qc_inspections q on q.id = n.qc_inspection_id left join crm_cases cs on cs.id = n.crm_case_id
        left join production_orders ro on ro.id = n.rework_order_id left join users u on u.id = n.owner_id left join users cu on cu.id = n.created_by
        """;

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/qc/ncrs").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db, string? status, int? caseId) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync($"{ListSql} where n.company_id = @companyId and (@status::text is null or n.status = @status) and (@caseId::int is null or n.crm_case_id = @caseId) order by n.ncr_date desc, n.id desc limit 5000",
                new { companyId = ctx.CompanyId(), status = status is "open" or "closed" or "cancelled" ? status : null, caseId })).ToList();
            var stages = await StagesAsync(conn, null, rows.Select(r => (int)r.id).ToArray());
            foreach (var r in rows) r.stage = stages[(int)r.id];
            return Results.Ok(rows);
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var n = await conn.QuerySingleOrDefaultAsync($"{ListSql} where n.id = @id and n.company_id = @companyId", new { id, companyId = ctx.CompanyId() }) ?? throw new ErpException("Không tìm thấy phiếu không phù hợp.", 404);
            n.stage = (await StagesAsync(conn, null, [id]))[id];
            n.close_problem = ProductionQuality.CloseProblem((string?)n.treatment, (string?)n.root_cause, (string)n.stage);
            return Results.Ok(new
            {
                ncr = n, actions = await conn.QueryAsync("select id, kind, description, assignee, due_date, done_date, result from ncr_actions where ncr_id = @id order by id", new { id }),
                verifications = await conn.QueryAsync("select v.id, v.check_date, v.effective, v.note, u.full_name as checked_by_name from ncr_verifications v left join users u on u.id = v.checked_by where v.ncr_id = @id order by v.id", new { id }),
            });
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/people", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("select u.id, u.full_name from users u where u.is_active and (u.is_admin or exists(select 1 from user_companies c where c.user_id = u.id and c.company_id = @c)) order by u.full_name", new { c = ctx.CompanyId() }));
        }).RequirePerm(Perm.VoucherView);

        // Điền sẵn phiếu từ nơi phát hiện lỗi.
        g.MapGet("/prefill", async (HttpContext ctx, Db db, int? checkId, int? inspectionId, int? caseId, int? reportId, int? sampleId) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            // Phiếu đo tại trạm (285).
            if (sampleId is not null)
                return Results.Ok(await conn.QuerySingleOrDefaultAsync("""
                    select 'operation' as source, left(i.code || ': đo tại trạm ' || s.sample_no || case when s.passed then ' bất thường' else ' không đạt' end, 250) as title, s.item_id,
                           s.order_id as production_order_id, s.operation_id
                    from qc_station_samples s join items i on i.id = s.item_id where s.id = @sampleId and s.company_id = @companyId
                    """, new { sampleId, companyId }));
            if (checkId is not null)
                return Results.Ok(await conn.QuerySingleOrDefaultAsync("""
                    select case c.kind when 'op' then 'operation' else 'delivery' end as source, left(i.code || ': ' || coalesce(c.reject_reason, 'kiểm không đạt'), 250) as title, c.item_id, nullif(c.rejected_qty, 0) as quantity, c.order_id as production_order_id,
                           c.operation_id, c.id as qc_check_id, coalesce(v.partner_id, t.partner_id) as partner_id, case when c.rework_qty > 0 then 'rework' when c.scrap_qty > 0 then 'scrap' end as treatment
                    from qc_checks c join items i on i.id = c.item_id left join vouchers v on v.id = c.voucher_id left join toll_orders t on t.id = c.toll_order_id where c.id = @checkId and c.company_id = @companyId
                    """, new { checkId, companyId }));
            if (inspectionId is not null)
                return Results.Ok(await conn.QuerySingleOrDefaultAsync("""
                    select 'receipt' as source, left(i.code || ': ' || coalesce(q.reject_reason, 'kiểm không đạt'), 250) as title, q.item_id, nullif(q.rejected_qty, 0) as quantity, q.partner_id, q.id as qc_inspection_id, t.lot_no
                    from qc_inspections q join items i on i.id = q.item_id left join trade_lines t on t.voucher_id = q.voucher_id and t.line_no = q.line_no where q.id = @inspectionId and q.company_id = @companyId
                    """, new { inspectionId, companyId }));
            if (caseId is not null)
                return Results.Ok(await conn.QuerySingleOrDefaultAsync("select 'customer' as source, subject as title, description, partner_id, id as crm_case_id from crm_cases where id = @caseId and company_id = @companyId", new { caseId, companyId }));
            return Results.Ok(await conn.QuerySingleOrDefaultAsync("""
                select 'operation' as source, left(i.code || ': lỗi ở công đoạn ' || p.seq || ' ' || p.name, 250) as title, l.item_id, nullif(r.scrap_qty + r.rework_qty, 0) as quantity, r.order_id as production_order_id, r.operation_id,
                       (select d.reason_id from production_report_defects d where d.report_id = r.id order by d.quantity desc limit 1) as reason_id, case when r.rework_qty > 0 then 'rework' when r.scrap_qty > 0 then 'scrap' end as treatment
                from production_operation_reports r join production_order_operations p on p.id = r.operation_id join production_order_lines l on l.id = p.line_id join items i on i.id = l.item_id join production_orders o on o.id = r.order_id
                where r.id = @reportId and o.company_id = @companyId
                """, new { reportId, companyId }));
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, NcrInput i) => Results.Ok(new { id = await SaveAsync(ctx, db, null, i) })).RequirePerm(Perm.QcEdit);
        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, NcrInput i) => Results.Ok(new { id = await SaveAsync(ctx, db, id, i) })).RequirePerm(Perm.QcEdit);

        g.MapDelete("/{id:int}", (HttpContext ctx, Db db, int id) => ChangeAsync(ctx, db, id, async (conn, tx, h) =>
        {
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from ncr_actions where ncr_id = @id) or exists(select 1 from ncr_verifications where ncr_id = @id)", new { id }, tx)) throw new ErpException($"Phiếu {h.No} đã có việc khắc phục. Huỷ phiếu thay vì xoá.", 409);
            if (await conn.ExecuteScalarAsync<bool>("select compensation_voucher_id is not null from ncrs where id = @id", new { id }, tx)) throw new ErpException($"Phiếu {h.No} đã ghi bồi thường — xoá bút toán bồi thường trước.", 409);
            await conn.ExecuteAsync("delete from ncrs where id = @id", new { id }, tx);
            return "xoá";
        })).RequirePerm(Perm.QcEdit);

        // ---------------- bồi thường sản phẩm hỏng (282)
        // Sản phẩm hỏng không sửa chữa được trong sản xuất có người bồi thường (TT 99/2025, nội dung TK 154): Nợ 1388 / 334, Có 154 theo vụ việc của lệnh.
        // Tính giá thành coi khoản Có 154 này như thu hồi — giảm giá thành của lệnh.
        g.MapPost("/{id:int}/compensation", (HttpContext ctx, Db db, VoucherService vouchers, int id, NcrCompensationInput i) => ChangeAsync(ctx, db, id, async (conn, tx, h) =>
        {
            var companyId = ctx.CompanyId();
            var n = await conn.QuerySingleAsync<(int? OrderId, string? Treatment, long? Voucher, string? OrderCode, int? JobId, string? ItemCode)>("""
                select n.production_order_id, n.treatment, n.compensation_voucher_id, o.code, o.job_id, i.code from ncrs n
                left join production_orders o on o.id = n.production_order_id left join items i on i.id = n.item_id where n.id = @id
                """, new { id }, tx);
            if (n.Voucher is not null) throw new ErpException("Phiếu đã ghi bồi thường — xoá bút toán bồi thường cũ trước.", 409);
            if (n.OrderId is null) throw new ErpException("Bồi thường sản phẩm hỏng ghi Có 154 theo lệnh sản xuất — gắn lệnh sản xuất vào phiếu trước.");
            if (n.Treatment != "scrap") throw new ErpException("Chỉ sản phẩm hỏng không sửa chữa được (cách xử lý: loại bỏ) mới ghi bồi thường giảm chi phí sản xuất.");
            var lines = (i.Lines ?? []).ToList();
            if (lines.Count == 0) throw new ErpException("Khai ít nhất một người bồi thường.");
            var date = i.Date.Date;
            if (date < h.Date.Date) throw new ErpException("Ngày ghi bồi thường không trước ngày phiếu.");
            await VoucherService.EnsurePeriodOpen(conn, tx, companyId, date);
            await QcEndpoints.ValidateCompensationsAsync(conn, tx, companyId, lines);
            var desc = $"Bồi thường sản phẩm hỏng — phiếu không phù hợp {h.No}, lệnh {n.OrderCode}" + (n.ItemCode is null ? "" : $", {n.ItemCode}");
            var vid = await vouchers.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), new VoucherInput("PK", null, date, date, null, null, null, null, desc, "VND", 1,
                null, null, 0, true, lines.Select(c => new VoucherLineInput(c.Account!.Trim(), Assembly.WipAccount, c.Amount,
                    string.IsNullOrWhiteSpace(c.Note) ? desc : c.Note.Trim(), c.PartnerId, null, CreditJobSplit: true, CreditJobId: n.JobId)).ToList()));
            await conn.ExecuteAsync("update ncrs set compensation_voucher_id = @vid where id = @id", new { vid, id }, tx);
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            return $"ghi bồi thường {FinancialReports.Fmt(lines.Sum(c => c.Amount))} (PK {no})";
        })).RequirePerm(Perm.QcApprove);

        g.MapDelete("/{id:int}/compensation", (HttpContext ctx, Db db, int id) => ChangeAsync(ctx, db, id, async (conn, tx, h) =>
        {
            var vid = await conn.ExecuteScalarAsync<long?>("select compensation_voucher_id from ncrs where id = @id", new { id }, tx)
                      ?? throw new ErpException("Phiếu chưa ghi bồi thường.", 404);
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            await conn.ExecuteAsync("update ncrs set compensation_voucher_id = null where id = @id", new { id }, tx);
            await VoucherService.DeleteInTxAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), vid);
            return $"xoá bồi thường (PK {no})";
        })).RequirePerm(Perm.QcApprove);

        // ---------------- việc khắc phục
        g.MapPost("/{id:int}/actions", (HttpContext ctx, Db db, int id, NcrActionInput i) => ChangeAsync(ctx, db, id, async (conn, tx, h) =>
        {
            await conn.ExecuteAsync("insert into ncr_actions(ncr_id, kind, description, assignee, due_date, done_date, result) values (@id, @kind, @desc, @who, @due::date, @done::date, @result)", ActionArgs(h, i, id, null), tx);
            return "thêm việc";
        })).RequirePerm(Perm.QcEdit);

        g.MapPut("/{id:int}/actions/{aid:int}", (HttpContext ctx, Db db, int id, int aid, NcrActionInput i) => ChangeAsync(ctx, db, id, async (conn, tx, h) =>
        {
            if (await conn.ExecuteAsync("update ncr_actions set kind = @kind, description = @desc, assignee = @who, due_date = @due::date, done_date = @done::date, result = @result where id = @aid and ncr_id = @id", ActionArgs(h, i, id, aid), tx) == 0)
                throw new ErpException("Không tìm thấy việc.", 404);
            return i.DoneDate is null ? "sửa việc" : "xong việc";
        })).RequirePerm(Perm.QcEdit);

        g.MapDelete("/{id:int}/actions/{aid:int}", (HttpContext ctx, Db db, int id, int aid) => ChangeAsync(ctx, db, id, async (conn, tx, h) =>
        {
            if (await conn.ExecuteAsync("delete from ncr_actions where id = @aid and ncr_id = @id and done_date is null", new { id, aid }, tx) == 0) throw new ErpException("Việc đã xong thì không xoá.", 409);
            return "bỏ việc";
        })).RequirePerm(Perm.QcEdit);

        // ---------------- kiểm lại, đóng
        g.MapPost("/{id:int}/verify", (HttpContext ctx, Db db, int id, NcrVerifyInput i) => ChangeAsync(ctx, db, id, async (conn, tx, h) =>
        {
            if ((await StagesAsync(conn, tx, [id]))[id] != "verifying") throw new ErpException("Chỉ kiểm lại khi mọi việc khắc phục đã xong.", 409);
            var done = await conn.ExecuteScalarAsync<DateTime>("select max(done_date)::timestamp from ncr_actions where ncr_id = @id", new { id }, tx);
            if (i.Date.Date < done) throw new ErpException($"Ngày kiểm lại trước ngày xong việc cuối cùng ({done:dd'/'MM'/'yyyy}).");
            if (i.Date.Date > DateTime.Today) throw new ErpException("Ngày kiểm lại không được sau hôm nay.");
            await conn.ExecuteAsync("insert into ncr_verifications(ncr_id, check_date, effective, note, checked_by) values (@id, @d::date, @Effective, @note, @u)",
                new { id, d = i.Date.Date, i.Effective, note = Clean(i.Note, 1000, "Kết quả kiểm lại") ?? throw new ErpException("Ghi kết quả kiểm lại."), u = ctx.UserId() }, tx);
            return i.Effective ? "kiểm lại: có hiệu lực" : "kiểm lại: chưa hiệu lực";
        })).RequirePerm(Perm.QcApprove);

        g.MapPost("/{id:int}/close", (HttpContext ctx, Db db, int id, NcrCloseInput i) => ChangeAsync(ctx, db, id, async (conn, tx, h) =>
        {
            if (ProductionQuality.CloseProblem(h.Treatment, h.RootCause, (await StagesAsync(conn, tx, [id]))[id]) is { } why) throw new ErpException(why, 409);
            if (i.Date.Date < h.Date || i.Date.Date > DateTime.Today) throw new ErpException("Ngày đóng từ ngày lập phiếu đến hôm nay.");
            await conn.ExecuteAsync("update ncrs set status = 'closed', closed_date = @d::date where id = @id", new { id, d = i.Date.Date }, tx);
            return "đóng";
        })).RequirePerm(Perm.QcApprove);

        g.MapPost("/{id:int}/cancel", (HttpContext ctx, Db db, int id) => ChangeAsync(ctx, db, id, async (conn, tx, h) =>
        {
            await conn.ExecuteAsync("update ncrs set status = 'cancelled' where id = @id", new { id }, tx);
            return "huỷ";
        })).RequirePerm(Perm.QcApprove);

        g.MapPost("/{id:int}/reopen", (HttpContext ctx, Db db, int id) => ChangeAsync(ctx, db, id, async (conn, tx, h) =>
        {
            if (h.Status == "open") throw new ErpException("Phiếu đang mở.");
            await conn.ExecuteAsync("update ncrs set status = 'open', closed_date = null where id = @id", new { id }, tx);
            return "mở lại";
        }, open: false)).RequirePerm(Perm.QcApprove);

        g.MapGet("/{id:int}/print.pdf", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var n = await conn.QuerySingleOrDefaultAsync<PrintRow>("""
                select n.ncr_no as "No", n.ncr_date::timestamp as "Date", n.source as "Source", n.severity as "Severity", n.title as "Title", n.description as "Description", i.code || ' ' || i.name as "Item", i.unit as "Unit", n.quantity as "Quantity", n.lot_no as "Lot",
                       p.name as "Partner", concat_ws(', ', 'lệnh ' || o.code, 'công đoạn ' || op.seq || ' ' || op.name, 'phiếu kiểm ' || c.check_no, 'phiếu kiểm nhập ' || q.insp_no, 'khiếu nại ' || cs.code) as "Found", r.name as "Reason",
                       n.treatment as "Treatment", concat_ws(', ', n.treatment_note, 'lệnh làm lại ' || ro.code) as "TreatmentMore", n.root_cause as "RootCause", n.no_action_reason as "NoAction", u.full_name as "Owner", cu.full_name as "Maker"
                from ncrs n left join items i on i.id = n.item_id left join partners p on p.id = n.partner_id left join production_orders o on o.id = n.production_order_id left join production_order_operations op on op.id = n.operation_id
                left join defect_reasons r on r.id = n.reason_id left join qc_checks c on c.id = n.qc_check_id left join qc_inspections q on q.id = n.qc_inspection_id left join crm_cases cs on cs.id = n.crm_case_id
                left join production_orders ro on ro.id = n.rework_order_id left join users u on u.id = n.owner_id left join users cu on cu.id = n.created_by where n.id = @id and n.company_id = @companyId
                """, new { id, companyId }) ?? throw new ErpException("Không tìm thấy phiếu không phù hợp.", 404);
            var company = await conn.QuerySingleAsync<PrintCompany>("""
                select name as "Name", address as "Address", tax_code as "TaxCode", director as "Director", chief_accountant as "ChiefAccountant", cashier as "Cashier" from companies where id = @companyId
                """, new { companyId });
            var acts = (await conn.QueryAsync<(string Kind, string Desc, string Who, DateTime Due, DateTime? Done, string? Result)>("select kind, description, assignee, due_date::timestamp, done_date::timestamp, result from ncr_actions where ncr_id = @id order by id", new { id })).ToList();
            var checks = (await conn.QueryAsync<(DateTime Date, bool Ok, string Note, string? By)>("select v.check_date::timestamp, v.effective, v.note, u.full_name from ncr_verifications v left join users u on u.id = v.checked_by where v.ncr_id = @id order by v.id", new { id })).ToList();
            return Results.File(VoucherPrint.Ncr(company, n, acts, checks), Pdf.ContentType, $"{n.No}.pdf");
        }).RequirePerm(Perm.VoucherView);
    }

    private static object ActionArgs(Head h, NcrActionInput i, int id, int? aid)
    {
        if (!ProductionQuality.ActionKinds.ContainsKey(i.Kind ?? "")) throw new ErpException("Chọn loại việc.");
        if (i.DoneDate is DateTime d && (d.Date < h.Date || d.Date > DateTime.Today)) throw new ErpException("Ngày xong từ ngày lập phiếu đến hôm nay.");
        var result = Clean(i.Result, 1000, "Kết quả");
        if (i.DoneDate is not null && result is null) throw new ErpException("Việc đã xong thì ghi kết quả.");
        return new { id, aid, kind = i.Kind, desc = Clean(i.Description, 1000, "Nội dung việc") ?? throw new ErpException("Nhập nội dung việc."), who = Clean(i.Assignee, 150, "Người làm") ?? throw new ErpException("Nhập người làm."),
            due = i.DueDate.Date, done = i.DoneDate?.Date, result };
    }

    private static async Task<IResult> ChangeAsync(HttpContext ctx, Db db, int id, Func<NpgsqlConnection, NpgsqlTransaction, Head, Task<string>> work, bool open = true)
    {
        var companyId = ctx.CompanyId();
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var h = await LoadAsync(conn, tx, companyId, id, open);
        var what = await work(conn, tx, h);
        await conn.ExecuteAsync("update ncrs set updated_by = @u, updated_at = now() where id = @id", new { id, u = ctx.UserId() }, tx);
        await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "ncrs", id, $"{h.No}: {what}");
        await tx.CommitAsync();
        return Results.Ok();
    }

    private static async Task<int> SaveAsync(HttpContext ctx, Db db, int? id, NcrInput i)
    {
        var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var old = id is int k ? await LoadAsync(conn, tx, companyId, k) : null;
        var date = i.Date.Date;
        if (date > DateTime.Today) throw new ErpException("Ngày phiếu không được sau hôm nay.");
        if (!ProductionQuality.Sources.ContainsKey(i.Source ?? "")) throw new ErpException("Chọn nơi phát hiện.");
        if (!ProductionQuality.Severities.ContainsKey(i.Severity ?? "minor")) throw new ErpException("Mức độ không hợp lệ.");
        if (i.Treatment is not null && !ProductionQuality.Treatments.ContainsKey(i.Treatment)) throw new ErpException("Cách xử lý không hợp lệ.");
        if (i.Quantity is decimal q && (q <= 0 || decimal.Round(q, 3) != q)) throw new ErpException("Số lượng phải lớn hơn 0, tối đa 3 số lẻ.");
        foreach (var (table, value, label) in new (string, int?, string)[] { ("items", i.ItemId, "Mặt hàng"), ("partners", i.PartnerId, "Đối tượng"), ("production_orders", i.ProductionOrderId, "Lệnh sản xuất"), ("defect_reasons", i.ReasonId, "Lý do"),
                     ("qc_checks", i.QcCheckId, "Phiếu kiểm"), ("qc_inspections", i.QcInspectionId, "Phiếu kiểm nhập"), ("crm_cases", i.CrmCaseId, "Phiếu khiếu nại"), ("production_orders", i.ReworkOrderId, "Lệnh làm lại") })
            if (value is int v && !await conn.ExecuteScalarAsync<bool>($"select exists(select 1 from {table} where id = @v and company_id = @companyId)", new { v, companyId }, tx)) throw new ErpException($"{label} không thuộc đơn vị đang làm việc.");
        if (i.OperationId is int op && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from production_order_operations where id = @op and order_id = @ProductionOrderId)", new { op, i.ProductionOrderId }, tx)) throw new ErpException("Công đoạn không thuộc lệnh sản xuất đã chọn.");
        if (i.OwnerId is int ow && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from users u where u.id = @ow and (u.is_admin or exists(select 1 from user_companies c where c.user_id = u.id and c.company_id = @companyId)))", new { ow, companyId }, tx)) throw new ErpException("Người phụ trách không làm việc ở đơn vị này.");
        var row = new
        {
            id, companyId, date, i.Source, title = Clean(i.Title, 250, "Nội dung lỗi") ?? throw new ErpException("Nhập nội dung lỗi."), desc = Clean(i.Description, 4000, "Mô tả"), sev = i.Severity ?? "minor", i.ItemId, i.Quantity, lot = Clean(i.LotNo, 60, "Số lô"),
            i.PartnerId, i.ProductionOrderId, i.OperationId, i.ReasonId, i.QcCheckId, i.QcInspectionId, i.CrmCaseId, i.ReworkOrderId, i.Treatment, tnote = Clean(i.TreatmentNote, 2000, "Ghi chú xử lý"), cause = Clean(i.RootCause, 4000, "Nguyên nhân"),
            noact = Clean(i.NoActionReason, 500, "Lý do không cần khắc phục"), i.OwnerId, userId, no = (string?)null,
        };
        if (old is null)
        {
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('ncr_no'), @companyId)", new { companyId }, tx);
            var prefix = ProductionQuality.NcrNo(date, 0)[..8];
            var last = await conn.ExecuteScalarAsync<int?>("select max(substring(ncr_no from 9)::int) from ncrs where company_id = @companyId and ncr_no like @like and substring(ncr_no from 9) ~ '^[0-9]+$'", new { companyId, like = prefix + "%" }, tx) ?? 0;
            id = await conn.ExecuteScalarAsync<int>("""
                insert into ncrs(company_id, ncr_no, ncr_date, source, title, description, severity, item_id, quantity, lot_no, partner_id, production_order_id, operation_id, reason_id, qc_check_id, qc_inspection_id, crm_case_id, rework_order_id,
                    treatment, treatment_note, root_cause, no_action_reason, owner_id, created_by)
                values (@companyId, @no, @date::date, @Source, @title, @desc, @sev, @ItemId, @Quantity, @lot, @PartnerId, @ProductionOrderId, @OperationId, @ReasonId, @QcCheckId, @QcInspectionId, @CrmCaseId, @ReworkOrderId,
                    @Treatment, @tnote, @cause, @noact, @OwnerId, @userId) returning id
                """, row with { no = ProductionQuality.NcrNo(date, last + 1) }, tx);
        }
        else
            await conn.ExecuteAsync("""
                update ncrs set ncr_date = @date::date, source = @Source, title = @title, description = @desc, severity = @sev, item_id = @ItemId, quantity = @Quantity, lot_no = @lot, partner_id = @PartnerId, production_order_id = @ProductionOrderId,
                    operation_id = @OperationId, reason_id = @ReasonId, qc_check_id = @QcCheckId, qc_inspection_id = @QcInspectionId, crm_case_id = @CrmCaseId, rework_order_id = @ReworkOrderId, treatment = @Treatment, treatment_note = @tnote,
                    root_cause = @cause, no_action_reason = @noact, owner_id = @OwnerId, updated_by = @userId, updated_at = now() where id = @id
                """, row, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, old is null ? "create" : "update", "ncrs", id, $"{old?.No ?? await conn.ExecuteScalarAsync<string>("select ncr_no from ncrs where id = @id", new { id }, tx)}: {row.title}");
        await tx.CommitAsync();
        return id!.Value;
    }

    /// <summary>Phiếu để in. Found: nơi phát hiện (lệnh, công đoạn, phiếu kiểm, khiếu nại).</summary>
    public sealed record PrintRow(string No, DateTime Date, string Source, string Severity, string Title, string? Description, string? Item, string? Unit, decimal? Quantity, string? Lot, string? Partner, string? Found, string? Reason,
        string? Treatment, string? TreatmentMore, string? RootCause, string? NoAction, string? Owner, string? Maker);
}
