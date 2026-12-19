using System.Data;
using System.Globalization;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Chặn vượt ngân sách khuyến mại khi lưu đơn bán, hoá đơn bán (kể cả dòng sửa tay) và khi mở lại đơn đã huỷ: <see cref="BeginAsync"/> trước khi ghi
/// (khoá các chương trình có ngân sách trên dòng đang lưu, ghi số đã dùng), <see cref="EnforceAsync"/> sau khi ghi, cùng giao dịch. Chỉ chặn khi lần lưu
/// làm tăng số đã dùng và vượt ngân sách (409) — chứng từ cũ đã vượt vẫn sửa được nếu không dùng thêm. Người có quyền promo.override lưu vượt, ghi nhật ký.
/// </summary>
public sealed class PromotionBudgetGate
{
    private sealed record Row(int Id, string Code, decimal? Budget, decimal? GiftBudget, decimal Used, decimal GiftUsed);

    private readonly int[] _ids;
    private readonly Dictionary<int, Row> _before;

    private PromotionBudgetGate(int[] ids, Dictionary<int, Row> before) => (_ids, _before) = (ids, before);

    public static async Task<PromotionBudgetGate?> BeginAsync(IDbConnection conn, IDbTransaction tx, int companyId, IEnumerable<int?> promotionIds)
    {
        var ids = promotionIds.OfType<int>().Distinct().ToArray();
        if (ids.Length == 0) return null;
        // Cùng thứ tự khoá với PromotionStore.CandidatesAsync (theo id).
        ids = (await conn.QueryAsync<int>("""
            select id from promotions where company_id = @companyId and id = any(@ids) and (budget_amount is not null or budget_gift_qty is not null)
            order by id for update
            """, new { companyId, ids }, tx)).ToArray();
        return ids.Length == 0 ? null : new(ids, await ReadAsync(conn, tx, ids));
    }

    private static async Task<Dictionary<int, Row>> ReadAsync(IDbConnection conn, IDbTransaction tx, int[] ids)
        => (await conn.QueryAsync<Row>($"""
            select pr.id as "Id", pr.code as "Code", pr.budget_amount as "Budget", pr.budget_gift_qty as "GiftBudget",
                   {PromotionStore.UsedAmount(false)} as "Used", {PromotionStore.UsedGift(false)} as "GiftUsed"
            from promotions pr where pr.id = any(@ids)
            """, new { ids }, tx)).ToDictionary(x => x.Id);

    /// <param name="lines">Số dòng của chứng từ — chênh làm tròn từng dòng (tối đa 1 đồng / 1 phần trăm đơn vị nguyên tệ mỗi dòng) không coi là vượt.</param>
    public async Task EnforceAsync(IDbConnection conn, IDbTransaction tx, int companyId, int userId, bool overridden, string label, int lines, decimal rate = 1)
    {
        var tolerance = PromotionRules.BudgetTolerance(lines, rate);
        var vi = CultureInfo.GetCultureInfo("vi-VN");
        var over = new List<(int Id, string Text)>();
        foreach (var a in (await ReadAsync(conn, tx, _ids)).Values.OrderBy(x => x.Code, StringComparer.Ordinal))
        {
            var b = _before[a.Id];
            if (PromotionRules.OverBudget(a.Budget, b.Used, a.Used, tolerance) is { } m)
                over.Add((a.Id, string.Create(vi, $"{a.Code}: ngân sách {a.Budget:#,0}, đã dùng trước lần lưu này {b.Used:#,0}, sau khi lưu {a.Used:#,0}, vượt {m:#,0}")));
            if (PromotionRules.OverBudget(a.GiftBudget, b.GiftUsed, a.GiftUsed, 0) is { } g)
                over.Add((a.Id, string.Create(vi, $"{a.Code}: ngân sách hàng tặng {a.GiftBudget:#,0.####}, đã tặng trước lần lưu này {b.GiftUsed:#,0.####}, sau khi lưu {a.GiftUsed:#,0.####}, vượt {g:#,0.####}")));
        }
        if (over.Count == 0) return;
        if (!overridden)
            throw new ErpException($"Vượt ngân sách khuyến mại — {string.Join("; ", over.Select(x => x.Text))}. Giảm ưu đãi trên dòng, hoặc nhờ người có quyền duyệt vượt ngân sách khuyến mại lưu.", 409);
        foreach (var (id, text) in over)
            await Audit.WriteAsync(conn, tx, companyId, userId, "promo-override", "promotions", id, $"{label}: {text}");
    }
}
