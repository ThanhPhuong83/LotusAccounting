using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record PaymentReleaseInput(string? Note);

/// <summary>
/// Đối chiếu hoá đơn mua với đơn mua (154): tính lại khi lưu / ghi sổ hoá đơn mua, đọc hoá đơn đang bị chặn thanh toán, gỡ chặn.
/// </summary>
public static class InvoiceMatchStore
{
    /// <summary>Điều kiện SQL "hoá đơn đang bị chặn thanh toán" trên bảng vouchers bí danh v.</summary>
    public const string BlockedSql = "v.match_issues is not null and v.payment_released_at is null and v.status = 'posted'";

    private sealed record Row(int LineNo, string ItemCode, string OrderNo, long OrderLineId, decimal Quantity, decimal Net, decimal OrderQuantity, decimal OrderNet,
        decimal InvoicedBefore, bool SameCurrency);

    /// <summary>
    /// Tính lại chênh lệch của hoá đơn mua (gọi sau khi lưu dòng / ghi sổ, cùng giao dịch). Nội dung lệch không đổi → giữ lần gỡ chặn; đổi → hết hiệu lực.
    /// Đơn vị chưa bật đối chiếu → xoá chênh lệch.
    /// </summary>
    internal static async Task RefreshAsync(IDbConnection conn, IDbTransaction tx, int companyId, long voucherId)
    {
        var cur = await conn.QuerySingleOrDefaultAsync<(string Type, string? Issues)>(
            "select voucher_type, match_issues from vouchers where id = @voucherId and company_id = @companyId", new { voucherId, companyId }, tx);
        if (cur.Type != "MH") return;
        var s = await conn.QuerySingleOrDefaultAsync<(bool On, decimal Price, decimal Qty)?>(
            "select invoice_match, match_price_percent, match_qty_percent from company_settings where company_id = @companyId", new { companyId }, tx);
        string? text = null;
        if (s is { On: true } st)
        {
            // Gộp theo dòng đơn mua (một dòng đơn có thể chia nhiều dòng hoá đơn — vd lô). Luỹ kế: hoá đơn mua khác đã ghi sổ, trừ số đã trả lại.
            var rows = await conn.QueryAsync<Row>("""
                select min(t.line_no) as "LineNo", i.code as "ItemCode", o.order_no as "OrderNo", ol.id as "OrderLineId",
                       sum(t.quantity) as "Quantity", sum(t.amount - t.discount_amount) as "Net",
                       ol.quantity as "OrderQuantity", ol.amount - ol.discount_amount as "OrderNet",
                       coalesce((select sum(t2.quantity - t2.returned_qty) from trade_lines t2 join vouchers v2 on v2.id = t2.voucher_id
                                 where t2.order_line_id = ol.id and v2.voucher_type = 'MH' and v2.status = 'posted' and v2.id <> @voucherId), 0) as "InvoicedBefore",
                       o.currency = v.currency as "SameCurrency"
                from trade_lines t
                join vouchers v on v.id = t.voucher_id
                join items i on i.id = t.item_id
                join order_lines ol on ol.id = t.order_line_id
                join orders o on o.id = ol.order_id and o.kind = 'PO'
                where t.voucher_id = @voucherId
                group by i.code, o.order_no, ol.id, ol.quantity, ol.amount, ol.discount_amount, o.currency, v.currency
                """, new { voucherId }, tx);
            text = InvoiceMatch.Text(InvoiceMatch.Check(rows.Select(r => new MatchLine(r.LineNo, r.ItemCode, r.OrderNo, r.Quantity, r.Net, r.OrderQuantity,
                r.OrderNet, r.InvoicedBefore, r.SameCurrency)), new MatchTolerance(st.Price, st.Qty)));
        }
        if (text == cur.Issues) return;
        await conn.ExecuteAsync("""
            update vouchers set match_issues = @text, payment_released_by = null, payment_released_at = null, payment_release_note = null where id = @voucherId
            """, new { text, voucherId }, tx);
    }

    /// <summary>Hoá đơn đang bị chặn thanh toán trong các chứng từ cho trước: id → nội dung lệch.</summary>
    internal static async Task<Dictionary<long, string>> BlockedAsync(IDbConnection conn, IDbTransaction? tx, int companyId, IEnumerable<long> ids)
    {
        var arr = ids.Distinct().ToArray();
        if (arr.Length == 0) return [];
        return (await conn.QueryAsync<(long Id, string Issues)>(
                $"select v.id, v.match_issues from vouchers v where v.company_id = @companyId and v.id = any(@arr) and {BlockedSql}", new { companyId, arr }, tx))
            .ToDictionary(x => x.Id, x => x.Issues);
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/trade-vouchers").RequireAuthorization().CompanyScope();

        // Gỡ chặn thanh toán: người có quyền chấp nhận chênh lệch (vd NCC báo tăng giá đã thoả thuận) — ghi người, lúc, lý do, nhật ký.
        g.MapPost("/{id:long}/payment-release", async (HttpContext ctx, Db db, long id, PaymentReleaseInput i) =>
        {
            var companyId = ctx.CompanyId();
            var note = i.Note?.Trim();
            if (string.IsNullOrEmpty(note)) throw new ErpException("Ghi lý do gỡ chặn thanh toán.");
            if (note.Length > 500) throw new ErpException("Lý do gỡ chặn tối đa 500 ký tự.");
            await using var conn = await db.OpenAsync();
            var v = await conn.QuerySingleOrDefaultAsync<(string Type, string No, string? Issues, DateTime? Released)?>("""
                select voucher_type, voucher_no, match_issues, payment_released_at::timestamp from vouchers where id = @id and company_id = @companyId
                """, new { id, companyId }) ?? throw new ErpException("Không tìm thấy chứng từ.", 404);
            if (v.Type != "MH" || v.Issues is null) throw new ErpException("Hoá đơn này không lệch đơn mua — không có gì để gỡ chặn.");
            if (v.Released is not null) throw new ErpException("Hoá đơn đã được gỡ chặn thanh toán.");
            await conn.ExecuteAsync("""
                update vouchers set payment_released_by = @u, payment_released_at = now(), payment_release_note = @note where id = @id
                """, new { u = ctx.UserId(), note, id });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "payment-release", "voucher", id, $"MH {v.No}: {note}");
            return Results.Ok();
        }).RequirePerm(Perm.PaymentRelease);

        // Chặn lại (huỷ lần gỡ chặn) — vd gỡ nhầm.
        g.MapPost("/{id:long}/payment-block", async (HttpContext ctx, Db db, long id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var v = await conn.QuerySingleOrDefaultAsync<(string No, DateTime? Released)?>("""
                select voucher_no, payment_released_at::timestamp from vouchers where id = @id and company_id = @companyId and match_issues is not null
                """, new { id, companyId }) ?? throw new ErpException("Hoá đơn này không lệch đơn mua.", 404);
            if (v.Released is null) throw new ErpException("Hoá đơn đang bị chặn thanh toán.");
            await conn.ExecuteAsync("update vouchers set payment_released_by = null, payment_released_at = null, payment_release_note = null where id = @id", new { id });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "payment-block", "voucher", id, $"MH {v.No}");
            return Results.Ok();
        }).RequirePerm(Perm.PaymentRelease);
    }
}
