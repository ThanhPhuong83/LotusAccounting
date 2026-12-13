using Dapper;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Công cụ tra kho kiến thức (186): quy chế, quy trình, hướng dẫn nội bộ do quản trị đưa vào (chung hệ thống + riêng đơn vị).</summary>
public static partial class AssistantTools
{
    public const string KnowledgeToolName = "knowledge_search";

    /// <summary>Tài liệu đang dùng của đơn vị: chung hệ thống trước, riêng đơn vị sau; trong mỗi nhóm theo id.</summary>
    public static async Task<List<KnowledgeDoc>> KnowledgeDocsAsync(System.Data.IDbConnection conn, int companyId, bool? pinned = null)
        => (await conn.QueryAsync<KnowledgeDoc>("""
            select id as Id, company_id as CompanyId, title as Title, content as Content, pinned as Pinned from ai_knowledge
            where is_active and (company_id is null or company_id = @companyId) and (@pinned::boolean is null or pinned = @pinned)
            order by company_id nulls first, id
            """, new { companyId, pinned })).ToList();

    private static readonly AiTool KnowledgeTool = new(KnowledgeToolName,
        "Tìm trong kho kiến thức nội bộ của doanh nghiệp (quy chế tài chính, quy trình, chính sách, hướng dẫn hạch toán riêng) theo từ khoá. " +
        "Dùng khi câu hỏi về quy định / cách làm của doanh nghiệp chứ không phải số liệu sổ sách. Trả tối đa 4 đoạn kèm tên tài liệu — khi dùng nội dung " +
        "thì trích nguồn dạng [Nguồn: tên tài liệu].",
        new() { ["query"] = S("Từ khoá / câu hỏi cần tìm (tiếng Việt, có hoặc không dấu).") },
        ["query"],
        async (c, co, a) =>
        {
            var q = a.Str("query", 300) ?? throw new ToolInputException("Thiếu \"query\".");
            var hits = KnowledgeBase.Search(await KnowledgeDocsAsync(c, co), q);
            return new
            {
                query = q,
                results = hits.Select(h => new { source = h.Title, part = h.Chunk, text = h.Text }),
                note = hits.Count == 0 ? "Không tìm thấy đoạn phù hợp trong kho kiến thức — nói rõ với người dùng, không tự suy ra quy định." : null,
            };
        });
}
