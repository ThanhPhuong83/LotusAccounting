using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Văn bản pháp luật + soát tham số (205). Danh mục văn bản dùng chung mọi đơn vị: mọi người đăng nhập xem được (tra cứu căn cứ), quản trị hệ thống thêm / sửa / xoá.
/// Soát tham số (chỉ quản trị): tham số có sẵn (LegalParams.All, giá trị đọc từ mã nguồn) + mục tự thêm, gắn văn bản căn cứ, chu kỳ soát, đánh dấu đã soát.
/// </summary>
public static class LegalEndpoints
{
    public static readonly string[] DocTypes = ["law", "decree", "circular", "decision", "resolution", "dispatch", "standard", "other"];
    public static readonly string[] Statuses = ["draft", "active", "amended", "replaced", "expired"];

    public sealed class DocRow
    {
        public int Id { get; set; }
        public string DocNo { get; set; } = "";
        public string Title { get; set; } = "";
        public string DocType { get; set; } = "";
        public string? Issuer { get; set; }
        public DateTime? IssuedOn { get; set; }
        public DateTime? EffectiveFrom { get; set; }
        public DateTime? EffectiveTo { get; set; }
        public string Status { get; set; } = "";
        public int? ReplacedBy { get; set; }
        public string? ReplacedByNo { get; set; }
        public string? Url { get; set; }
        public string? Summary { get; set; }
        public string[] Areas { get; set; } = [];
        public int Params { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    public sealed record DocInput(string? DocNo, string? Title, string? DocType, string? Issuer, DateTime? IssuedOn, DateTime? EffectiveFrom, DateTime? EffectiveTo,
        string? Status, int? ReplacedBy, string? Url, string? Summary, string[]? Areas);

    public sealed class ReviewRow
    {
        public string ParamCode { get; set; } = "";
        public string? Label { get; set; }
        public string? Area { get; set; }
        public string? CurrentValue { get; set; }
        public int? LegalDocumentId { get; set; }
        public int ReviewMonths { get; set; }
        public DateTime? ReviewedAt { get; set; }
        public string? ReviewedByName { get; set; }
        public DateTime? NextReviewOn { get; set; }
        public string? Note { get; set; }
    }

    public sealed record ParamInput(string? Label, string? Area, string? CurrentValue, int? LegalDocumentId, int? ReviewMonths, string? Note);
    public sealed record ReviewInput(string? Note, DateTime? ReviewedOn);

    private const string DocSelect = """
        select d.id as Id, d.doc_no as DocNo, d.title as Title, d.doc_type as DocType, d.issuer as Issuer, d.issued_on::timestamp as IssuedOn,
               d.effective_from::timestamp as EffectiveFrom, d.effective_to::timestamp as EffectiveTo, d.status as Status, d.replaced_by as ReplacedBy,
               r.doc_no as ReplacedByNo, d.url as Url, d.summary as Summary, d.areas as Areas, d.updated_at as UpdatedAt,
               (select count(*)::int from legal_param_reviews p where p.legal_document_id = d.id) as Params
        from legal_documents d left join legal_documents r on r.id = d.replaced_by
        """;

    private static async Task<List<ReviewRow>> ReviewsAsync(IDbConnection conn) => (await conn.QueryAsync<ReviewRow>("""
        select p.param_code as ParamCode, p.label as Label, p.area as Area, p.current_value as CurrentValue, p.legal_document_id as LegalDocumentId,
               p.review_months as ReviewMonths, p.reviewed_at as ReviewedAt, u.full_name as ReviewedByName, p.next_review_on::timestamp as NextReviewOn, p.note as Note
        from legal_param_reviews p left join users u on u.id = p.reviewed_by
        """)).ToList();

    public sealed record DocRef(int Id, string DocNo, string Title, string Status, DateTime? EffectiveTo, string? ReplacedByNo);

    public sealed record ParamView(string Code, string Area, string Label, string? Value, string? UsedIn, string? Basis, DateTime? ValidUntil, bool BuiltIn,
        DocRef? Document, int ReviewMonths, DateTime? ReviewedAt, string? ReviewedBy, DateTime? NextReviewOn, string? Note, List<string> Issues);

    /// <summary>Danh sách tham số (có sẵn + tự thêm) kèm văn bản căn cứ và các vấn đề cần xử lý.</summary>
    public static async Task<List<ParamView>> ParamsAsync(IDbConnection conn, DateTime today)
    {
        var reviews = (await ReviewsAsync(conn)).ToDictionary(r => r.ParamCode);
        var docs = (await conn.QueryAsync<DocRow>(DocSelect)).ToDictionary(d => d.Id);
        ParamView Item(string code, string area, string label, string? value, string? usedIn, string? basis, DateTime? validUntil, bool builtIn)
        {
            var r = reviews.GetValueOrDefault(code);
            var doc = r?.LegalDocumentId is { } did ? docs.GetValueOrDefault(did) : null;
            return new(code, area, label, value, usedIn, basis, validUntil, builtIn,
                doc is null ? null : new DocRef(doc.Id, doc.DocNo, doc.Title, doc.Status, doc.EffectiveTo, doc.ReplacedByNo),
                r?.ReviewMonths ?? 12, r?.ReviewedAt, r?.ReviewedByName, r?.NextReviewOn, r?.Note,
                LegalParams.Issues(today, r?.NextReviewOn, r?.ReviewedAt, doc?.Status, doc?.EffectiveTo, validUntil));
        }
        var list = LegalParams.All.Select(p => Item(p.Code, p.Area, p.Label, p.Value, p.UsedIn, p.Basis, p.ValidUntil, true)).ToList();
        list.AddRange(reviews.Values.Where(r => r.ParamCode.StartsWith(LegalParams.UserPrefix, StringComparison.Ordinal)).OrderBy(r => r.ParamCode)
            .Select(r => Item(r.ParamCode, r.Area ?? "other", r.Label ?? r.ParamCode, r.CurrentValue, null, null, null, false)));
        return list;
    }

    /// <summary>Số tham số đang có vấn đề (quá hạn soát, văn bản hết hiệu lực / bị thay thế, giá trị hết hạn) — cho Việc cần làm / vận hành.</summary>
    public static async Task<int> IssueCountAsync(IDbConnection conn, DateTime today)
        => (await ParamsAsync(conn, today)).Count(p => p.Issues.Any(i => !i.StartsWith("Sắp", StringComparison.Ordinal) && !i.Contains("theo dõi", StringComparison.Ordinal)));

    private static DateTime Today() => TodoDigest.VnNow(DateTime.UtcNow).Date;

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/legal").RequireAuthorization();

        g.MapGet("/documents", async (Db db, string? q, string? status, string? area) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync<DocRow>(DocSelect + """
                 where (@q::text is null or d.doc_no ilike '%' || @q || '%' or d.title ilike '%' || @q || '%' or d.summary ilike '%' || @q || '%')
                   and (@status::text is null or d.status = @status) and (@area::text is null or @area = any(d.areas))
                 order by coalesce(d.effective_from, d.issued_on) desc nulls last, d.doc_no
                """, new { q = string.IsNullOrWhiteSpace(q) ? null : q.Trim(), status = string.IsNullOrWhiteSpace(status) ? null : status, area = string.IsNullOrWhiteSpace(area) ? null : area });
            return Results.Ok(new
            {
                items = rows, areas = LegalParams.Areas.Select(a => new { code = a.Code, label = a.Label }), today = Today(),
            });
        });

        var a = g.MapGroup("").RequirePerm(Perm.SysAdmin);
        a.MapPost("/documents", async (HttpContext ctx, Db db, DocInput input) =>
        {
            await using var conn = await db.OpenAsync();
            var x = await ValidateDocAsync(conn, input, null);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into legal_documents(doc_no, title, doc_type, issuer, issued_on, effective_from, effective_to, status, replaced_by, url, summary, areas, created_by)
                values (@DocNo, @Title, @DocType, @Issuer, @IssuedOn, @EffectiveFrom, @EffectiveTo, @Status, @ReplacedBy, @Url, @Summary, @Areas, @userId) returning id
                """, new { x.DocNo, x.Title, x.DocType, x.Issuer, x.IssuedOn, x.EffectiveFrom, x.EffectiveTo, x.Status, x.ReplacedBy, x.Url, x.Summary, x.Areas, userId = ctx.UserId() });
            return Results.Ok(new { id });
        });
        a.MapPut("/documents/{id:int}", async (Db db, int id, DocInput input) =>
        {
            await using var conn = await db.OpenAsync();
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from legal_documents where id = @id)", new { id })) throw new ErpException("Không có văn bản này.", 404);
            var x = await ValidateDocAsync(conn, input, id);
            await conn.ExecuteAsync("""
                update legal_documents set doc_no = @DocNo, title = @Title, doc_type = @DocType, issuer = @Issuer, issued_on = @IssuedOn, effective_from = @EffectiveFrom,
                    effective_to = @EffectiveTo, status = @Status, replaced_by = @ReplacedBy, url = @Url, summary = @Summary, areas = @Areas, updated_at = now()
                where id = @id
                """, new { id, x.DocNo, x.Title, x.DocType, x.Issuer, x.IssuedOn, x.EffectiveFrom, x.EffectiveTo, x.Status, x.ReplacedBy, x.Url, x.Summary, x.Areas });
            return Results.Ok(new { id });
        });
        a.MapDelete("/documents/{id:int}", async (Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var used = await conn.ExecuteScalarAsync<int>("select count(*)::int from legal_param_reviews where legal_document_id = @id", new { id });
            if (used > 0) throw new ErpException($"Văn bản đang làm căn cứ cho {used} tham số — bỏ liên kết trước khi xoá.");
            if (await conn.ExecuteAsync("delete from legal_documents where id = @id", new { id }) == 0) throw new ErpException("Không có văn bản này.", 404);
            return Results.Ok(new { id });
        });

        a.MapGet("/params", async (Db db, DateTime? today) =>
        {
            await using var conn = await db.OpenAsync();
            var t = (today ?? Today()).Date;
            return Results.Ok(new { items = await ParamsAsync(conn, t), today = t, areas = LegalParams.Areas.Select(x => new { code = x.Code, label = x.Label }) });
        });
        // Gắn văn bản căn cứ / chu kỳ soát / ghi chú; mục tự thêm (mã user.*) cần tên và nhóm.
        a.MapPut("/params/{code}", async (Db db, string code, ParamInput input) =>
        {
            code = code.Trim().ToLowerInvariant();
            var builtIn = LegalParams.Find(code);
            if (builtIn is null)
            {
                if (!code.StartsWith(LegalParams.UserPrefix, StringComparison.Ordinal)) throw new ErpException("Không có tham số này.", 404);
                LegalParams.ValidateUserCode(code);
                if (string.IsNullOrWhiteSpace(input.Label)) throw new ErpException("Nhập tên tham số.");
            }
            if (input.ReviewMonths is { } m && (m < 1 || m > 60)) throw new ErpException("Chu kỳ soát từ 1 đến 60 tháng.");
            var area = builtIn?.Area ?? (LegalParams.Areas.Any(x => x.Code == input.Area) ? input.Area : "other");
            await using var conn = await db.OpenAsync();
            if (input.LegalDocumentId is { } did && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from legal_documents where id = @did)", new { did }))
                throw new ErpException("Không có văn bản căn cứ này.");
            await conn.ExecuteAsync("""
                insert into legal_param_reviews(param_code, label, area, current_value, legal_document_id, review_months, next_review_on, note)
                values (@code, @label, @area, @value, @doc, @months, null, @note)
                on conflict (param_code) do update set label = excluded.label, area = excluded.area, current_value = excluded.current_value,
                    legal_document_id = excluded.legal_document_id, review_months = excluded.review_months, note = excluded.note, updated_at = now(),
                    next_review_on = case when legal_param_reviews.reviewed_at is null then null
                                          else (legal_param_reviews.reviewed_at at time zone 'Asia/Ho_Chi_Minh')::date + make_interval(months => excluded.review_months) end
                """, new
            {
                code, label = builtIn is null ? input.Label!.Trim()[..Math.Min(200, input.Label!.Trim().Length)] : null, area,
                value = builtIn is null ? Cut(input.CurrentValue, 300) : null, doc = input.LegalDocumentId, months = input.ReviewMonths ?? 12, note = Cut(input.Note, 2000),
            });
            return Results.Ok(new { code });
        });
        // Đánh dấu đã soát (mặc định hôm nay): hạn soát tiếp = ngày soát + chu kỳ.
        a.MapPost("/params/{code}/review", async (HttpContext ctx, Db db, string code, ReviewInput input) =>
        {
            code = code.Trim().ToLowerInvariant();
            await using var conn = await db.OpenAsync();
            var exists = await conn.ExecuteScalarAsync<bool>("select exists(select 1 from legal_param_reviews where param_code = @code)", new { code });
            if (LegalParams.Find(code) is null && !exists) throw new ErpException("Không có tham số này.", 404);
            var on = (input.ReviewedOn ?? Today()).Date;
            if (on > Today()) throw new ErpException("Ngày soát không được sau hôm nay.");
            var months = await conn.ExecuteScalarAsync<int?>("select review_months from legal_param_reviews where param_code = @code", new { code }) ?? 12;
            var next = LegalParams.NextReview(on, months);
            var note = Cut(input.Note, 2000);
            await conn.ExecuteAsync("""
                insert into legal_param_reviews(param_code, area, review_months, reviewed_at, reviewed_by, next_review_on, note)
                values (@code, @area, @months, @at, @userId, @next, @note)
                on conflict (param_code) do update set reviewed_at = excluded.reviewed_at, reviewed_by = excluded.reviewed_by, next_review_on = excluded.next_review_on,
                    note = coalesce(excluded.note, legal_param_reviews.note), updated_at = now()
                """, new
            {
                code, area = LegalParams.Find(code)?.Area, months, at = DateTime.SpecifyKind(on.AddHours(12) - TimeSpan.FromHours(7), DateTimeKind.Utc), userId = ctx.UserId(),
                next, note,
            });
            return Results.Ok(new { code, next_review_on = next });
        });
        a.MapDelete("/params/{code}", async (Db db, string code) =>
        {
            code = code.Trim().ToLowerInvariant();
            await using var conn = await db.OpenAsync();
            // Tham số có sẵn: xoá = về chưa soát / chưa gắn văn bản; mục tự thêm: xoá hẳn.
            if (await conn.ExecuteAsync("delete from legal_param_reviews where param_code = @code", new { code }) == 0) throw new ErpException("Không có tham số này.", 404);
            return Results.Ok(new { code });
        });
    }

    private static string? Cut(string? s, int n) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length > n ? s.Trim()[..n] : s.Trim();

    private static async Task<DocInput> ValidateDocAsync(IDbConnection conn, DocInput i, int? id)
    {
        var no = (i.DocNo ?? "").Trim();
        var title = (i.Title ?? "").Trim();
        if (no.Length == 0) throw new ErpException("Nhập số hiệu văn bản.");
        if (no.Length > 60) throw new ErpException("Số hiệu tối đa 60 ký tự.");
        if (title.Length == 0) throw new ErpException("Nhập trích yếu / tên văn bản.");
        if (title.Length > 300) throw new ErpException("Trích yếu tối đa 300 ký tự.");
        if (!DocTypes.Contains(i.DocType)) throw new ErpException("Chọn loại văn bản.");
        var status = i.Status ?? "active";
        if (!Statuses.Contains(status)) throw new ErpException("Trạng thái văn bản không hợp lệ.");
        if (i.EffectiveFrom is { } f && i.EffectiveTo is { } t && t < f) throw new ErpException("Ngày hết hiệu lực phải sau ngày có hiệu lực.");
        if (i.IssuedOn is { } iss && i.EffectiveFrom is { } f2 && f2 < iss) throw new ErpException("Ngày có hiệu lực không trước ngày ban hành.");
        if (i.ReplacedBy is { } rb)
        {
            if (rb == id) throw new ErpException("Văn bản không thể thay thế chính nó.");
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from legal_documents where id = @rb)", new { rb })) throw new ErpException("Không có văn bản thay thế này.");
        }
        if (status == "replaced" && i.ReplacedBy is null) throw new ErpException("Văn bản bị thay thế: chọn văn bản thay thế.");
        var url = Cut(i.Url, 500);
        if (url is not null && !(Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == "https" || u.Scheme == "http")))
            throw new ErpException("Đường dẫn văn bản phải là địa chỉ http / https.");
        var areas = (i.Areas ?? []).Where(x => LegalParams.Areas.Any(a => a.Code == x)).Distinct().ToArray();
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from legal_documents where lower(doc_no) = lower(@no) and id <> coalesce(@id, 0))", new { no, id }))
            throw new ErpException($"Đã có văn bản số {no}.");
        return i with { DocNo = no, Title = title, Status = status, Issuer = Cut(i.Issuer, 150), Url = url, Summary = Cut(i.Summary, 5000), Areas = areas,
            ReplacedBy = i.ReplacedBy, IssuedOn = i.IssuedOn?.Date, EffectiveFrom = i.EffectiveFrom?.Date, EffectiveTo = i.EffectiveTo?.Date };
    }
}
