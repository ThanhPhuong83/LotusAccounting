using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Giá đề nghị tại điểm bán (317): danh sách theo khu vực phụ trách, duyệt (đơn mở theo giá đề nghị, qua hạn mức nợ và quy trình phê duyệt như đơn thường) / từ chối (huỷ đơn).
/// Người đề nghị không tự duyệt.
/// </summary>
public static class DmsPriceEndpoints
{
    private sealed record Head(int Id, string Status, int UserId, int OrderId, string OrderNo, string OrderStatus, long? VisitId, int? AreaId, int? RouteAreaId);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/dms/price-requests").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db, string? status, DateTime? from, DateTime? to) =>
        {
            await using var conn = await db.OpenAsync();
            var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
            return Results.Ok(await conn.QueryAsync("""
                select q.id, q.status, q.created_at, coalesce(nullif(u.full_name, ''), u.username) as user_name, q.user_id = @me as mine, p.code as partner_code, p.name as partner_name,
                       a.name as area_name, o.id as order_id, o.order_no, o.total_amount, o.status as order_status, v.order_hold, q.decided_at, q.decision_note,
                       coalesce(nullif(d.full_name, ''), d.username) as decided_by_name,
                       (select string_agg(i.code || ' ' || trim_scale(l.price)::text || ' / ' || trim_scale(l.list_price)::text, '; ' order by l.line_no)
                        from dms_price_request_lines l join items i on i.id = l.item_id where l.request_id = q.id) as lines,
                       (select min(case when l.list_price > 0 then round((l.price - l.list_price) * 100 / l.list_price, 2) end) from dms_price_request_lines l where l.request_id = q.id) as worst_pct
                from dms_price_requests q join users u on u.id = q.user_id join partners p on p.id = q.partner_id join orders o on o.id = q.order_id
                left join dms_visits v on v.id = q.visit_id left join dms_routes r on r.id = v.route_id left join dms_outlets ol on ol.partner_id = q.partner_id
                left join dms_areas a on a.id = ol.area_id left join users d on d.id = q.decided_by
                where q.company_id = @c and (@areas::int[] is null or ol.area_id = any(@areas) or r.area_id = any(@areas))
                  and (@status::text is null or q.status = @status) and (@from::date is null or q.created_at >= @from::date) and (@to::date is null or q.created_at < @to::date + 1)
                order by q.status = 'pending' desc, q.created_at desc limit 2000
                """, new { c = ctx.CompanyId(), me = ctx.UserId(), areas, status = string.IsNullOrWhiteSpace(status) ? null : status, from = from?.Date, to = to?.Date }));
        }).RequirePerm(Perm.DmsView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var h = await HeadAsync(ctx, conn, null, id);
            return Results.Ok(new
            {
                lines = await conn.QueryAsync("""
                    select i.code, i.name, coalesce(l.uom, i.unit) as unit, l.quantity, l.list_price, l.price, l.reason,
                           case when l.list_price > 0 then round((l.price - l.list_price) * 100 / l.list_price, 2) end as pct
                    from dms_price_request_lines l join items i on i.id = l.item_id where l.request_id = @id order by l.line_no
                    """, new { id }),
                order_lines = await conn.QueryAsync("""
                    select i.code, i.name, coalesce(l.uom, i.unit) as unit, coalesce(nullif(l.uom_qty, 0), l.quantity) as quantity, coalesce(nullif(l.uom_price, 0), l.unit_price) as unit_price,
                           l.amount, l.discount_amount, pr.code as promotion
                    from order_lines l join items i on i.id = l.item_id left join promotions pr on pr.id = l.promotion_id where l.order_id = @OrderId order by l.line_no
                    """, new { h.OrderId }),
            });
        }).RequirePerm(Perm.DmsView);

        g.MapPost("/{id:int}/approve", async (HttpContext ctx, Db db, ILoggerFactory logs, int id, DmsRejectInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var note = DmsStore.Clean(i.Note, 500, "Ghi chú");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await PendingAsync(ctx, conn, tx, id);
            await conn.ExecuteAsync("update dms_price_requests set status = 'approved', decided_by = @userId, decided_at = now(), decision_note = @note where id = @id", new { userId, note, id }, tx);
            var (hold, approvalId) = await DmsStore.OpenHeldOrderAsync(conn, tx, companyId, userId, h.OrderId, h.UserId);
            if (h.VisitId is long vid)
                await conn.ExecuteAsync("update dms_visits set order_hold = @hold where id = @vid", new { hold = DmsStore.Cut(hold, 500), vid }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "approve", "dms_price_requests", id, $"Duyệt giá đề nghị, đơn {h.OrderNo}{(hold is null ? "" : $" — còn chờ: {hold}")}");
            await tx.CommitAsync();
            // Trả kết nối trước khi gửi thông báo (tự mở kết nối, gửi thư / đẩy có thể chậm) — không giữ hai kết nối cùng lúc.
            await tx.DisposeAsync();
            await conn.DisposeAsync();
            if (approvalId is long rid) await ApprovalEndpoints.NotifyAsync(db, companyId, rid, logs.CreateLogger("Approval"));
            return Results.Ok(new { hold });
        }).RequirePerm(Perm.DmsView);

        g.MapPost("/{id:int}/reject", async (HttpContext ctx, Db db, int id, DmsRejectInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var note = DmsStore.Clean(i.Note, 400, "Lý do") ?? throw new ErpException("Nhập lý do từ chối.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await PendingAsync(ctx, conn, tx, id);
            await conn.ExecuteAsync("update dms_price_requests set status = 'rejected', decided_by = @userId, decided_at = now(), decision_note = @note where id = @id", new { userId, note, id }, tx);
            await conn.ExecuteAsync("update orders set status = 'cancelled', auto_done = false, updated_by = @userId, updated_at = now() where id = @OrderId", new { userId, h.OrderId }, tx);
            if (h.VisitId is long vid)
                await conn.ExecuteAsync("update dms_visits set order_hold = @hold where id = @vid", new { hold = $"Giá đề nghị bị từ chối, đơn đã huỷ: {note}", vid }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "reject", "dms_price_requests", id, $"Từ chối giá đề nghị, huỷ đơn {h.OrderNo}: {note}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.DmsView);
    }

    private static async Task<Head> HeadAsync(HttpContext ctx, NpgsqlConnection conn, NpgsqlTransaction? tx, int id)
    {
        var h = await conn.QuerySingleOrDefaultAsync<Head>($"""
            select q.id as "Id", q.status as "Status", q.user_id as "UserId", q.order_id as "OrderId", o.order_no as "OrderNo", o.status as "OrderStatus", q.visit_id as "VisitId",
                   (select area_id from dms_outlets x where x.partner_id = q.partner_id) as "AreaId",
                   (select r.area_id from dms_visits v join dms_routes r on r.id = v.route_id where v.id = q.visit_id) as "RouteAreaId"
            from dms_price_requests q join orders o on o.id = q.order_id where q.id = @id and q.company_id = @c{(tx is null ? "" : " for update of q, o")}
            """, new { id, c = ctx.CompanyId() }, tx) ?? throw new ErpException("Không tìm thấy đề nghị giá.", 404);
        var areas = await DmsStore.VisibleAreasAsync(ctx, conn, tx);
        if (areas is not null && !(h.AreaId is int a && areas.Contains(a)) && !(h.RouteAreaId is int b && areas.Contains(b)))
            throw new ErpException("Bạn không phụ trách khu vực của đề nghị giá này.", 403);
        return h;
    }

    private static async Task<Head> PendingAsync(HttpContext ctx, NpgsqlConnection conn, NpgsqlTransaction tx, int id)
    {
        var h = await HeadAsync(ctx, conn, tx, id);
        if (h.Status != "pending") throw new ErpException("Đề nghị giá đã được xử lý.", 409);
        if (h.UserId == ctx.UserId()) throw new ErpException("Không tự duyệt giá mình đề nghị — người phụ trách khu vực khác hoặc người thiết lập bán hàng hiện trường duyệt.", 403);
        return h;
    }
}
