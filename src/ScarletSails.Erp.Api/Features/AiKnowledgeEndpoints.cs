using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record AssistantConfigInput(string? AssistantName, string? Greeting, string[]? Suggestions, string? Instructions, string[]? DisabledTools,
    int? PinnedMaxChars);
public sealed record KnowledgeInput(int? CompanyId, string Title, string Content, string? SourceKind, string? FileName, bool Pinned, bool IsActive);
public sealed record KnowledgeSearchInput(int CompanyId, string Query);

/// <summary>Quản trị AI › Cấu hình trợ lý + Kho kiến thức (186). Nhóm /admin/ai (quyền ai.admin).</summary>
public static class AiKnowledgeEndpoints
{
    private static async Task EnsureCompanyAsync(System.Data.IDbConnection conn, int? companyId)
    {
        if (companyId is int id && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from companies where id = @id)", new { id }))
            throw new ErpException("Không tìm thấy đơn vị.", 404);
    }

    private static string Short(string description) { var i = description.IndexOf(". ", StringComparison.Ordinal); return i > 0 ? description[..i] : description; }

    public static void Map(RouteGroupBuilder g)
    {
        // ---------------- Cấu hình trợ lý ----------------
        g.MapGet("/assistant-config", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync<AssistantConfigRow>($"""
                select {AssistantConfigRow.SelectColumns} from ai_assistant_settings s left join users u on u.id = s.updated_by
                """)).ToList();
            var companies = (await conn.QueryAsync<(int Id, string Code, string Name)>("select id, code, name from companies order by code")).ToList();
            var docs = (await conn.QueryAsync<(int? CompanyId, bool Pinned, long N)>(
                "select company_id, pinned, count(*) from ai_knowledge where is_active group by 1, 2")).ToList();
            var sys = rows.FirstOrDefault(r => r.CompanyId is null);
            object Shape(AssistantConfigRow r) => new
            {
                company_id = r.CompanyId, assistant_name = r.AssistantName, greeting = r.Greeting, suggestions = r.Suggestions, instructions = r.Instructions,
                disabled_tools = r.DisabledTools, pinned_max_chars = r.PinnedMaxChars, updated_at = r.UpdatedAt, updated_by_name = r.UpdatedByName,
            };
            return Results.Ok(new
            {
                system = sys is null ? null : Shape(sys),
                companies = companies.Select(c =>
                {
                    var own = rows.FirstOrDefault(r => r.CompanyId == c.Id);
                    var eff = AssistantConfig.Merge(sys, own);
                    return new
                    {
                        id = c.Id, code = c.Code, name = c.Name, row = own is null ? null : Shape(own),
                        effective = new
                        {
                            name = eff.Name, greeting = eff.Greeting, suggestions = eff.Suggestions, disabled_tools = eff.DisabledTools.Order(),
                            instructions = (eff.SystemInstructions is null ? 0 : 1) + (eff.CompanyInstructions is null ? 0 : 1),
                            documents = docs.Where(d => d.CompanyId is null || d.CompanyId == c.Id).Sum(d => d.N),
                            pinned = docs.Where(d => d.Pinned && (d.CompanyId is null || d.CompanyId == c.Id)).Sum(d => d.N),
                        },
                    };
                }),
                tools = AssistantTools.All.Select(t => new { name = t.Name, description = Short(t.Description) }),
                defaults = new { name = AssistantConfig.DefaultName, greeting = AssistantConfig.DefaultGreeting, suggestions = AssistantConfig.DefaultSuggestions,
                                 pinned_max_chars = AssistantConfig.DefaultPinnedMaxChars },
                limits = new { name = AssistantConfig.MaxName, greeting = AssistantConfig.MaxGreeting, suggestions = AssistantConfig.MaxSuggestions,
                               suggestion = AssistantConfig.MaxSuggestion, instructions = AssistantConfig.MaxInstructions, pinned_max_chars = AssistantConfig.MaxPinnedMaxChars },
            });
        });

        // scope 0 = chung hệ thống; khác 0 = id đơn vị. Giới hạn ký tự tài liệu ghim chỉ đặt ở cấu hình chung.
        g.MapPut("/assistant-config/{scope:int}", async (HttpContext ctx, Db db, int scope, AssistantConfigInput i) =>
        {
            var known = AssistantTools.All.Select(t => t.Name).ToHashSet();
            var errs = AssistantConfig.Validate(i.AssistantName, i.Greeting, i.Suggestions, i.Instructions, i.DisabledTools,
                scope == 0 ? i.PinnedMaxChars : null, known, out var sugg, out var disabled);
            if (errs.Count > 0) throw new ErpException(string.Join(" ", errs));
            int? companyId = scope == 0 ? null : scope;
            await using var conn = await db.OpenAsync();
            await EnsureCompanyAsync(conn, companyId);
            static string? N(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
            await conn.ExecuteAsync("""
                insert into ai_assistant_settings(company_id, assistant_name, greeting, suggestions, instructions, disabled_tools, pinned_max_chars, updated_by)
                values (@companyId, @name, @greeting, @sugg, @instructions, @disabled, @pinned, @by)
                on conflict on constraint ai_assistant_settings_company_uq do update set assistant_name = excluded.assistant_name, greeting = excluded.greeting,
                    suggestions = excluded.suggestions, instructions = excluded.instructions, disabled_tools = excluded.disabled_tools,
                    pinned_max_chars = excluded.pinned_max_chars, updated_at = now(), updated_by = excluded.updated_by
                """, new
            {
                companyId, name = N(i.AssistantName), greeting = N(i.Greeting), sugg, instructions = N(i.Instructions), disabled,
                pinned = scope == 0 ? i.PinnedMaxChars ?? AssistantConfig.DefaultPinnedMaxChars : AssistantConfig.DefaultPinnedMaxChars, by = ctx.UserId(),
            });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", "ai_assistant_config", scope,
                $"tên {N(i.AssistantName) ?? "(mặc định)"}; {sugg.Length} gợi ý; hướng dẫn {N(i.Instructions)?.Length ?? 0} ký tự; tắt {disabled.Length} công cụ" +
                (scope == 0 ? $"; tài liệu ghim tối đa {i.PinnedMaxChars ?? AssistantConfig.DefaultPinnedMaxChars} ký tự" : ""));
            return Results.Ok();
        });

        g.MapDelete("/assistant-config/{scope:int}", async (HttpContext ctx, Db db, int scope) =>
        {
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("delete from ai_assistant_settings where company_id is not distinct from @companyId",
                new { companyId = scope == 0 ? (int?)null : scope });
            if (n == 0) throw new ErpException("Chưa có cấu hình để xoá.", 404);
            await Audit.WriteAsync(conn, null, scope == 0 ? null : scope, ctx.UserId(), "delete", "ai_assistant_config", scope);
            return Results.Ok();
        });

        // ---------------- Kho kiến thức ----------------
        g.MapGet("/knowledge", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select k.id, k.company_id, c.code as company_code, c.name as company_name, k.title, k.source_kind, k.file_name, k.pinned, k.is_active,
                       length(k.content) as chars, k.created_at, k.updated_at, u.full_name as updated_by_name
                from ai_knowledge k left join companies c on c.id = k.company_id left join users u on u.id = k.updated_by
                order by k.company_id nulls first, k.pinned desc, k.title
                """));
        });

        g.MapGet("/knowledge/{id:int}", async (Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QuerySingleOrDefaultAsync("""
                select id, company_id, title, content, source_kind, file_name, pinned, is_active, created_at, updated_at from ai_knowledge where id = @id
                """, new { id }) ?? throw new ErpException("Không tìm thấy tài liệu.", 404));
        });

        // Đọc chữ trong tệp để xem / sửa trước khi lưu — chưa ghi gì.
        g.MapPost("/knowledge/extract", async (IFormFile file) =>
        {
            if (file.Length > KnowledgeBase.MaxFileBytes) throw new ErpException($"Tệp lớn hơn {KnowledgeBase.MaxFileBytes / 1024 / 1024} MB.");
            using var ms = new MemoryStream();
            await file.CopyToAsync(ms);
            var name = Path.GetFileName(file.FileName ?? "tai-lieu");
            var x = KnowledgeBase.Extract(name, ms.ToArray());
            var title = Path.GetFileNameWithoutExtension(name);
            return Results.Ok(new
            {
                title = title.Length > KnowledgeBase.MaxTitle ? title[..KnowledgeBase.MaxTitle] : title, content = x.Content, source_kind = x.Kind,
                file_name = name.Length > 255 ? name[..255] : name, chars = x.Content.Length, truncated = x.Truncated,
            });
        }).DisableAntiforgery();

        static void Check(KnowledgeInput i)
        {
            var errs = new List<string>();
            if (string.IsNullOrWhiteSpace(i.Title)) errs.Add("Chưa nhập tên tài liệu.");
            else if (i.Title.Trim().Length > KnowledgeBase.MaxTitle) errs.Add($"Tên tài liệu tối đa {KnowledgeBase.MaxTitle} ký tự.");
            if (string.IsNullOrWhiteSpace(i.Content)) errs.Add("Chưa có nội dung.");
            else if (i.Content.Length > KnowledgeBase.MaxContent) errs.Add("Nội dung tối đa 200.000 ký tự — hãy tách thành nhiều tài liệu.");
            if (i.SourceKind is not null && i.SourceKind is not ("text" or "txt" or "md" or "docx" or "pdf")) errs.Add("Loại nguồn không hợp lệ.");
            if ((i.FileName?.Length ?? 0) > 255) errs.Add("Tên tệp tối đa 255 ký tự.");
            if (errs.Count > 0) throw new ErpException(string.Join(" ", errs));
        }

        g.MapPost("/knowledge", async (HttpContext ctx, Db db, KnowledgeInput i) =>
        {
            Check(i);
            await using var conn = await db.OpenAsync();
            await EnsureCompanyAsync(conn, i.CompanyId);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into ai_knowledge(company_id, title, content, source_kind, file_name, pinned, is_active, created_by, updated_by)
                values (@CompanyId, @title, @content, @kind, @FileName, @Pinned, @IsActive, @by, @by) returning id
                """, new { i.CompanyId, title = i.Title.Trim(), content = KnowledgeBase.Tidy(i.Content), kind = i.SourceKind ?? "text", i.FileName, i.Pinned, i.IsActive,
                           by = ctx.UserId() });
            await Audit.WriteAsync(conn, null, i.CompanyId, ctx.UserId(), "create", "ai_knowledge", id, $"{i.Title.Trim()} ({i.Content.Length} ký tự)");
            return Results.Ok(new { id });
        });

        g.MapPut("/knowledge/{id:int}", async (HttpContext ctx, Db db, int id, KnowledgeInput i) =>
        {
            Check(i);
            await using var conn = await db.OpenAsync();
            await EnsureCompanyAsync(conn, i.CompanyId);
            var n = await conn.ExecuteAsync("""
                update ai_knowledge set company_id = @CompanyId, title = @title, content = @content, source_kind = coalesce(@kind, source_kind),
                    file_name = coalesce(@FileName, file_name), pinned = @Pinned, is_active = @IsActive, updated_at = now(), updated_by = @by
                where id = @id
                """, new { id, i.CompanyId, title = i.Title.Trim(), content = KnowledgeBase.Tidy(i.Content), kind = i.SourceKind, i.FileName, i.Pinned, i.IsActive,
                           by = ctx.UserId() });
            if (n == 0) throw new ErpException("Không tìm thấy tài liệu.", 404);
            await Audit.WriteAsync(conn, null, i.CompanyId, ctx.UserId(), "update", "ai_knowledge", id, $"{i.Title.Trim()} ({i.Content.Length} ký tự)");
            return Results.Ok();
        });

        g.MapDelete("/knowledge/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var title = await conn.ExecuteScalarAsync<string?>("delete from ai_knowledge where id = @id returning title", new { id })
                ?? throw new ErpException("Không tìm thấy tài liệu.", 404);
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "delete", "ai_knowledge", id, title);
            return Results.Ok();
        });

        // Thử tìm như công cụ knowledge_search của đơn vị (đã che như khi gửi AI) + xem tài liệu ghim nào được đưa vào chỉ dẫn.
        g.MapPost("/knowledge/search", async (Db db, KnowledgeSearchInput i) =>
        {
            await using var conn = await db.OpenAsync();
            await EnsureCompanyAsync(conn, i.CompanyId);
            var docs = await AssistantTools.KnowledgeDocsAsync(conn, i.CompanyId);
            var cfg = await AssistantService.ConfigAsync(conn, i.CompanyId);
            var masker = await AiGateway.MaskerAsync(conn, i.CompanyId, await AiGateway.PrivacyAsync(conn));
            var pinnedDocs = docs.Where(d => d.Pinned).ToList();
            var (block, used) = KnowledgeBase.PinnedBlock(pinnedDocs, cfg.PinnedMaxChars);
            var hits = KnowledgeBase.Search(docs, i.Query ?? "");
            return Results.Ok(new
            {
                results = hits.Select(h => new { doc_id = h.DocId, title = h.Title, part = h.Chunk, score = h.Score, text = masker.MaskText(h.Text) }),
                pinned = new { documents = pinnedDocs.Count, used, chars = block.Length, max_chars = cfg.PinnedMaxChars,
                               titles = pinnedDocs.Take(used).Select(d => d.Title), left_out = pinnedDocs.Skip(used).Select(d => d.Title) },
            });
        });
    }
}
