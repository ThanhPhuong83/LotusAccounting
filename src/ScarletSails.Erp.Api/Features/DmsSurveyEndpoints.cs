using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record DmsQuestionInput(int? Id, string? Text, string? Kind, string? Options, bool Required);
public sealed record DmsSurveyInput(string? Code, string? Name, DateTime? ValidFrom, DateTime? ValidTo, int? OutletTypeId, int? AreaId, bool Once, bool IsActive, string? Note,
    List<DmsQuestionInput>? Questions);
public sealed record DmsReturnLinkInput(long VoucherId, string? Note);

/// <summary>
/// Bán hàng hiện trường đợt 2 (311), văn phòng: mẫu khảo sát (câu hỏi, gán loại điểm bán / khu vực) và kết quả; đề nghị trả hàng tại điểm bán
/// → lập phiếu hàng bán bị trả lại ở màn hiện có rồi gắn phiếu, hoặc từ chối. Người chỉ có quyền xem thấy khu vực mình phụ trách.
/// </summary>
public static class DmsSurveyEndpoints
{
    private const string AreaFilter = "(@areas::int[] is null or ot.area_id = any(@areas) or r.area_id = any(@areas))";

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/dms").RequireAuthorization().CompanyScope();

        // ---------------- mẫu khảo sát
        g.MapGet("/surveys", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select s.id, s.code, s.name, s.valid_from, s.valid_to, s.outlet_type_id, t.name as outlet_type, s.area_id, a.name as area_name, s.once, s.is_active, s.note,
                       (select count(*) from dms_survey_questions q where q.survey_id = s.id)::int as questions,
                       (select count(*) from dms_survey_responses x where x.survey_id = s.id)::int as responses
                from dms_surveys s left join dms_outlet_types t on t.id = s.outlet_type_id left join dms_areas a on a.id = s.area_id
                where s.company_id = @c order by s.valid_from desc, s.code
                """, new { c = ctx.CompanyId() }));
        }).RequirePerm(Perm.DmsView);

        g.MapGet("/surveys/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_surveys where id = @id and company_id = @c)", new { id, c = ctx.CompanyId() }))
                throw new ErpException("Không tìm thấy mẫu khảo sát.", 404);
            return Results.Ok(await QuestionsAsync(conn, null, [id]));
        }).RequirePerm(Perm.DmsView);

        g.MapPost("/surveys", async (HttpContext ctx, Db db, DmsSurveyInput i) => Results.Ok(new { id = await SaveSurveyAsync(ctx, db, null, i) })).RequirePerm(Perm.DmsManage);
        g.MapPut("/surveys/{id:int}", async (HttpContext ctx, Db db, int id, DmsSurveyInput i) => Results.Ok(new { id = await SaveSurveyAsync(ctx, db, id, i) })).RequirePerm(Perm.DmsManage);
        g.MapDelete("/surveys/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var n = await conn.QuerySingleOrDefaultAsync<(int Id, int Responses)>("""
                select s.id, (select count(*) from dms_survey_responses x where x.survey_id = s.id)::int from dms_surveys s where s.id = @id and s.company_id = @companyId
                """, new { id, companyId });
            if (n.Id == 0) throw new ErpException("Không tìm thấy mẫu khảo sát.", 404);
            if (n.Responses > 0) throw new ErpException($"Khảo sát đã có {n.Responses} lần trả lời — bỏ chọn Đang dùng thay vì xoá.");
            await conn.ExecuteAsync("delete from dms_surveys where id = @id", new { id });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "dms_surveys", id);
            return Results.Ok();
        }).RequirePerm(Perm.DmsManage);

        // Kết quả: mỗi lần trả lời một dòng, câu trả lời theo câu hỏi; tổng hợp (đếm theo lựa chọn, trung bình / thấp / cao của số, giá).
        g.MapGet("/survey-results", async (HttpContext ctx, Db db, int surveyId, DateTime? from, DateTime? to) =>
        {
            var companyId = ctx.CompanyId();
            var toDate = (to ?? WmsStore.Today()).Date;
            var fromDate = (from ?? toDate.AddDays(-90)).Date;
            if (fromDate > toDate) throw new ErpException("Từ ngày sau đến ngày.");
            await using var conn = await db.OpenAsync();
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_surveys where id = @surveyId and company_id = @companyId)", new { surveyId, companyId }))
                throw new ErpException("Không tìm thấy mẫu khảo sát.", 404);
            var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
            var questions = (await QuestionsAsync(conn, null, [surveyId])).ToList();
            var responses = (await conn.QueryAsync($"""
                select x.id, x.created_at, v.visit_date, v.id as visit_id, coalesce(nullif(u.full_name, ''), u.username) as user_name, p.code as partner_code, p.name as partner_name,
                       a.name as area_name
                from dms_survey_responses x join dms_visits v on v.id = x.visit_id join users u on u.id = x.user_id join partners p on p.id = x.partner_id
                left join dms_outlets ot on ot.partner_id = x.partner_id left join dms_areas a on a.id = ot.area_id left join dms_routes r on r.id = v.route_id
                where x.survey_id = @surveyId and v.visit_date between @fromDate::date and @toDate::date and {AreaFilter}
                order by x.created_at desc limit 10000
                """, new { surveyId, fromDate, toDate, areas })).ToList();
            var ids = responses.Select(r => (int)r.id).ToArray();
            var answers = (await conn.QueryAsync<(int ResponseId, int QuestionId, string? Text, decimal? Num, long? AttachmentId)>("""
                select response_id, question_id, value_text, value_num, attachment_id from dms_survey_answers where response_id = any(@ids)
                """, new { ids })).ToList();
            var byResponse = answers.ToLookup(a => a.ResponseId);
            var rows = responses.Select(r =>
            {
                var d = (IDictionary<string, object?>)r;
                foreach (var a in byResponse[(int)r.id])
                    d[$"q{a.QuestionId}"] = a.Num is decimal n ? n : a.AttachmentId is long at ? $"ảnh #{at}" : a.Text;
                return d;
            }).ToList();
            var summary = questions.Select(q =>
            {
                var qa = answers.Where(a => a.QuestionId == (int)q.id).ToList();
                string kind = q.kind;
                object? detail = kind switch
                {
                    "choice" or "multi" => DmsRules.SurveyOptions((string?)q.options, "Câu hỏi")
                        .Select(o => new { option = o, count = qa.Count(a => (a.Text ?? "").Split("; ").Contains(o)) }).ToList(),
                    "number" or "price" when qa.Any(a => a.Num is not null) => new
                    {
                        avg = decimal.Round(qa.Where(a => a.Num is not null).Average(a => a.Num!.Value), 2),
                        min = qa.Where(a => a.Num is not null).Min(a => a.Num), max = qa.Where(a => a.Num is not null).Max(a => a.Num),
                    },
                    _ => null,
                };
                return new { question_id = (int)q.id, text = (string)q.text, kind, answered = qa.Count, detail };
            }).ToList();
            return Results.Ok(new { questions, rows, summary });
        }).RequirePerm(Perm.DmsView);

        // ---------------- đề nghị trả hàng tại điểm bán
        g.MapGet("/returns", async (HttpContext ctx, Db db, string? status) =>
        {
            await using var conn = await db.OpenAsync();
            var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
            return Results.Ok(await conn.QueryAsync($"""
                select q.id, q.created_at, coalesce(v.visit_date, q.created_at::date) as visit_date, q.visit_id, q.delivery_id, dv.voucher_id as delivery_voucher_id, dx.voucher_no as delivery_voucher_no, coalesce(nullif(u.full_name, ''), u.username) as user_name, q.partner_id, p.code as partner_code,
                       p.name as partner_name, a.name as area_name, q.note, q.status, q.voucher_id, x.voucher_no, x.status as voucher_status, q.decision_note, q.decided_at,
                       coalesce(nullif(d.full_name, ''), d.username) as decided_by_name,
                       (select string_agg(i.code || ' × ' || trim_scale(l.quantity)::text || coalesce(' (lô ' || l.lot_no || ')', ''), '; ' order by l.line_no)
                        from dms_return_lines l join items i on i.id = l.item_id where l.return_id = q.id) as lines,
                       (select count(*) from attachments t where t.dms_visit_id = q.visit_id or t.dms_delivery_id = q.delivery_id)::int as photos
                from dms_returns q left join dms_visits v on v.id = q.visit_id left join dms_deliveries dv on dv.id = q.delivery_id left join vouchers dx on dx.id = dv.voucher_id join users u on u.id = q.user_id join partners p on p.id = q.partner_id
                left join dms_outlets ot on ot.partner_id = q.partner_id left join dms_areas a on a.id = ot.area_id left join dms_routes r on r.id = v.route_id
                left join vouchers x on x.id = q.voucher_id left join users d on d.id = q.decided_by
                where q.company_id = @c and {AreaFilter} and (@status::text is null or q.status = @status)
                order by q.status = 'pending' desc, q.created_at desc limit 5000
                """, new { c = ctx.CompanyId(), areas, status = string.IsNullOrWhiteSpace(status) ? null : status }));
        }).RequirePerm(Perm.DmsView);

        // Dòng đề nghị kèm giá bán gần nhất cho khách (gợi ý đơn giá khi lập phiếu trả lại; văn phòng chọn hoá đơn gốc trên phiếu).
        g.MapGet("/returns/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var q = await LoadReturnAsync(ctx, conn, null, id, false);
            return Results.Ok(new
            {
                lines = await conn.QueryAsync("""
                    select l.line_no, l.item_id, i.code, i.name, i.unit, l.quantity, l.lot_no, l.reason,
                           (select t.unit_price from trade_lines t join vouchers v on v.id = t.voucher_id
                            where v.company_id = @c and v.voucher_type = 'HD' and v.status = 'posted' and v.partner_id = @PartnerId and t.item_id = l.item_id
                            order by v.voucher_date desc, v.id desc limit 1) as last_price
                    from dms_return_lines l join items i on i.id = l.item_id where l.return_id = @id order by l.line_no
                    """, new { c = ctx.CompanyId(), q.PartnerId, id }),
                vouchers = await conn.QueryAsync("""
                    select v.id, v.voucher_no, v.voucher_date, v.status, v.description from vouchers v
                    where v.company_id = @c and v.voucher_type = 'TL' and v.partner_id = @PartnerId and v.voucher_date >= @since::date
                      and not exists(select 1 from dms_returns x where x.voucher_id = v.id and x.id <> @id)
                    order by v.voucher_date desc, v.id desc limit 50
                    """, new { c = ctx.CompanyId(), q.PartnerId, since = q.CreatedAt.Date.AddDays(-1), id }),
            });
        }).RequirePerm(Perm.DmsView);

        g.MapPost("/returns/{id:int}/link", async (HttpContext ctx, Db db, int id, DmsReturnLinkInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var q = await LoadReturnAsync(ctx, conn, tx, id, true);
            var v = await conn.QuerySingleOrDefaultAsync<(long Id, string Type, int? PartnerId, string No)>(
                "select id, voucher_type, partner_id, voucher_no from vouchers where id = @VoucherId and company_id = @companyId", new { i.VoucherId, companyId }, tx);
            if (v.Id == 0) throw new ErpException("Không tìm thấy phiếu.", 404);
            if (v.Type != "TL" || v.PartnerId != q.PartnerId) throw new ErpException("Phải là phiếu hàng bán bị trả lại của chính điểm bán.");
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_returns where voucher_id = @Id and id <> @id)", new { v.Id, id }, tx))
                throw new ErpException($"Phiếu {v.No} đã gắn với đề nghị trả hàng khác.", 409);
            await conn.ExecuteAsync("""
                update dms_returns set status = 'done', voucher_id = @vid, decided_by = @userId, decided_at = now(), decision_note = @note where id = @id
                """, new { vid = v.Id, userId, note = DmsStore.Clean(i.Note, 500, "Ghi chú"), id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "update", "dms_returns", id, $"Gắn phiếu trả lại {v.No}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.DmsView);

        g.MapPost("/returns/{id:int}/reject", async (HttpContext ctx, Db db, int id, DmsRejectInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var note = DmsStore.Clean(i.Note, 500, "Lý do") ?? throw new ErpException("Nhập lý do từ chối.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var q = await LoadReturnAsync(ctx, conn, tx, id, true);
            if (q.Status != "pending") throw new ErpException("Đề nghị đã được xử lý.", 409);
            await conn.ExecuteAsync("update dms_returns set status = 'rejected', decided_by = @userId, decided_at = now(), decision_note = @note where id = @id", new { userId, note, id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "reject", "dms_returns", id, note);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.DmsView);
    }

    private sealed class ReturnRow
    {
        public int Id { get; set; }
        public int PartnerId { get; set; }
        public string Status { get; set; } = "";
        public long? VoucherId { get; set; }
        public DateTime CreatedAt { get; set; }
        public int? AreaId { get; set; }
        public int? RouteArea { get; set; }
    }

    /// <summary>Đề nghị trả hàng trong phạm vi khu vực; edit: còn chờ xử lý, hoặc đã xử lý nhưng phiếu trả lại đã bị xoá (gắn lại phiếu khác).</summary>
    private static async Task<ReturnRow> LoadReturnAsync(HttpContext ctx, NpgsqlConnection conn, NpgsqlTransaction? tx, int id, bool edit)
    {
        var q = await conn.QuerySingleOrDefaultAsync<ReturnRow>($"""
            select q.id as "Id", q.partner_id as "PartnerId", q.status as "Status", q.voucher_id as "VoucherId", q.created_at as "CreatedAt", o.area_id as "AreaId", r.area_id as "RouteArea"
            from dms_returns q left join dms_visits v on v.id = q.visit_id left join dms_outlets o on o.partner_id = q.partner_id left join dms_routes r on r.id = v.route_id
            where q.id = @id and q.company_id = @c {(edit ? "for update of q" : "")}
            """, new { id, c = ctx.CompanyId() }, tx) ?? throw new ErpException("Không tìm thấy đề nghị trả hàng.", 404);
        var areas = await DmsStore.VisibleAreasAsync(ctx, conn, tx);
        if (areas is not null && !(q.AreaId is int a1 && areas.Contains(a1)) && !(q.RouteArea is int a2 && areas.Contains(a2)))
            throw new ErpException("Bạn không phụ trách khu vực của điểm bán này.", 403);
        if (edit && q.Status == "rejected") throw new ErpException("Đề nghị đã bị từ chối.", 409);
        if (edit && q.Status == "done" && q.VoucherId is not null) throw new ErpException("Đề nghị đã gắn phiếu trả lại.", 409);
        return q;
    }

    /// <summary>Câu hỏi của các khảo sát (theo thứ tự).</summary>
    public static async Task<IEnumerable<dynamic>> QuestionsAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int[] surveyIds)
        => await conn.QueryAsync("""
               select q.id, q.survey_id, q.seq, q.text, q.kind, q.options, q.required,
                      exists(select 1 from dms_survey_answers a where a.question_id = q.id) as answered
               from dms_survey_questions q where q.survey_id = any(@surveyIds) order by q.survey_id, q.seq, q.id
               """, new { surveyIds }, tx);

    private static async Task<int> SaveSurveyAsync(HttpContext ctx, Db db, int? id, DmsSurveyInput i)
    {
        var companyId = ctx.CompanyId();
        var code = DmsStore.Clean(i.Code, 30, "Mã khảo sát") ?? throw new ErpException("Nhập mã khảo sát.");
        var name = DmsStore.Clean(i.Name, 200, "Tên khảo sát") ?? throw new ErpException("Nhập tên khảo sát.");
        var note = DmsStore.Clean(i.Note, 500, "Ghi chú");
        var from = (i.ValidFrom ?? throw new ErpException("Nhập ngày bắt đầu.")).Date;
        var to = (i.ValidTo ?? throw new ErpException("Nhập ngày kết thúc.")).Date;
        if (to < from) throw new ErpException("Ngày kết thúc trước ngày bắt đầu.");
        if ((to - from).TotalDays > 731) throw new ErpException("Một khảo sát tối đa 2 năm.");
        var qs = i.Questions ?? [];
        if (qs.Count == 0) throw new ErpException("Khảo sát cần ít nhất một câu hỏi.");
        if (qs.Count > 50) throw new ErpException("Tối đa 50 câu hỏi.");
        var clean = new List<(int? Id, string Text, string Kind, string? Options, bool Required)>();
        for (var k = 0; k < qs.Count; k++)
        {
            var q = qs[k];
            var label = $"Câu {k + 1}";
            var text = DmsStore.Clean(q.Text, 300, label) ?? throw new ErpException($"{label}: nhập câu hỏi.");
            var kind = q.Kind?.Trim() ?? "";
            if (!DmsRules.QuestionKinds.Contains(kind)) throw new ErpException($"{label}: loại câu hỏi không hợp lệ.");
            string? options = null;
            if (kind is "choice" or "multi") options = string.Join("\n", DmsRules.SurveyOptions(q.Options, label));
            if (options?.Length > 2000) throw new ErpException($"{label}: các lựa chọn quá dài.");
            clean.Add((q.Id, text, kind, options, q.Required));
        }
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        if (id is int x0 && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_surveys where id = @x0 and company_id = @companyId)", new { x0, companyId }, tx))
            throw new ErpException("Không tìm thấy mẫu khảo sát.", 404);
        if (i.OutletTypeId is int ot && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_outlet_types where id = @ot and company_id = @companyId)", new { ot, companyId }, tx))
            throw new ErpException("Loại điểm bán không thuộc đơn vị.");
        if (i.AreaId is int ar && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_areas where id = @ar and company_id = @companyId)", new { ar, companyId }, tx))
            throw new ErpException("Khu vực không thuộc đơn vị.");
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_surveys where company_id = @companyId and code = @code and id <> coalesce(@id, 0))", new { companyId, code, id }, tx))
            throw new ErpException($"Mã khảo sát {code} đã có.");
        var args = new { companyId, code, name, from, to, i.OutletTypeId, i.AreaId, i.Once, i.IsActive, note, id, by = ctx.UserId() };
        var sid = id ?? await conn.ExecuteScalarAsync<int>("""
            insert into dms_surveys(company_id, code, name, valid_from, valid_to, outlet_type_id, area_id, once, is_active, note, created_by)
            values (@companyId, @code, @name, @from::date, @to::date, @OutletTypeId, @AreaId, @Once, @IsActive, @note, @by) returning id
            """, args, tx);
        if (id is not null)
            await conn.ExecuteAsync("""
                update dms_surveys set code = @code, name = @name, valid_from = @from::date, valid_to = @to::date, outlet_type_id = @OutletTypeId, area_id = @AreaId,
                    once = @Once, is_active = @IsActive, note = @note where id = @id
                """, args, tx);
        // Câu hỏi: giữ id câu đã có (câu trả lời gắn theo id); câu đã có trả lời không xoá, không đổi loại.
        var old = (await conn.QueryAsync<(int Id, string Kind, bool Answered)>("""
            select q.id, q.kind, exists(select 1 from dms_survey_answers a where a.question_id = q.id) from dms_survey_questions q where q.survey_id = @sid
            """, new { sid }, tx)).ToDictionary(x => x.Id);
        if (clean.Any(c => c.Id is int qid && !old.ContainsKey(qid))) throw new ErpException("Câu hỏi không thuộc khảo sát.");
        if (clean.Where(c => c.Id is not null).GroupBy(c => c.Id).Any(x => x.Count() > 1)) throw new ErpException("Câu hỏi lặp lại.");
        foreach (var o in old.Values.Where(o => o.Answered))
        {
            var c = clean.FirstOrDefault(c => c.Id == o.Id);
            if (c.Text is null) throw new ErpException("Câu hỏi đã có trả lời không xoá được — sửa nội dung hoặc lập khảo sát mới.");
            if (c.Kind != o.Kind) throw new ErpException($"Câu \"{c.Text}\" đã có trả lời — không đổi loại câu hỏi.");
        }
        var keep = clean.Where(c => c.Id is not null).Select(c => c.Id!.Value).ToArray();
        await conn.ExecuteAsync("delete from dms_survey_questions where survey_id = @sid and not (id = any(@keep))", new { sid, keep }, tx);
        for (var k = 0; k < clean.Count; k++)
        {
            var c = clean[k];
            if (c.Id is int qid)
                await conn.ExecuteAsync("update dms_survey_questions set seq = @seq, text = @Text, kind = @Kind, options = @Options, required = @Required where id = @qid",
                    new { seq = k + 1, c.Text, c.Kind, c.Options, c.Required, qid }, tx);
            else
                await conn.ExecuteAsync("insert into dms_survey_questions(survey_id, seq, text, kind, options, required) values (@sid, @seq, @Text, @Kind, @Options, @Required)",
                    new { sid, seq = k + 1, c.Text, c.Kind, c.Options, c.Required }, tx);
        }
        await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), id is null ? "create" : "update", "dms_surveys", sid, $"{code} {name}: {clean.Count} câu hỏi");
        await tx.CommitAsync();
        return sid;
    }
}
