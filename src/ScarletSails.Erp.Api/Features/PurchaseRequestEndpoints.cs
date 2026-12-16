using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Chọn báo giá cho một dòng đề nghị: dòng báo giá NCC và số lượng đặt (theo đơn vị cơ bản).</summary>
public sealed record QuotePick(long RequestLineId, long QuoteLineId, decimal Quantity);
public sealed record QuotePickInput(DateTime OrderDate, List<QuotePick> Picks, string? BudgetOverrideReason = null);

/// <summary>Đề nghị mua hàng (142): so sánh báo giá nhà cung cấp theo dòng, lập đơn mua theo báo giá đã chọn (mỗi báo giá một đơn mua).</summary>
public static class PurchaseRequestEndpoints
{
    private sealed record OfferRow(int QuoteId, long QuoteLineId, long RequestLineId, decimal Quantity, decimal Amount, decimal DiscountAmount,
        decimal ExchangeRate, DateTime QuoteDate, DateTime? ValidUntil, DateTime? DeliveryDate, string Status, decimal UnitPrice, decimal DiscountRate,
        decimal? VatRate, string? Uom, decimal? UomFactor, decimal? UomQty, decimal? UomPrice, int ItemId, string? Description, int PartnerId, string Currency)
    {
        public QuoteOffer Offer => new(QuoteId, QuoteLineId, RequestLineId, Quantity, Amount, DiscountAmount, ExchangeRate, QuoteDate, ValidUntil, DeliveryDate, Status);
    }

    private static Task<IEnumerable<OfferRow>> OffersAsync(System.Data.IDbConnection conn, int requestId, System.Data.IDbTransaction? tx = null)
        => conn.QueryAsync<OfferRow>("""
            select q.id as QuoteId, x.id as QuoteLineId, x.request_line_id as RequestLineId, x.quantity as Quantity, x.amount as Amount,
                   x.discount_amount as DiscountAmount, q.exchange_rate as ExchangeRate, q.order_date::timestamp as QuoteDate, q.valid_until::timestamp as ValidUntil,
                   q.delivery_date::timestamp as DeliveryDate, q.status as Status, x.unit_price as UnitPrice, x.discount_rate as DiscountRate, x.vat_rate as VatRate,
                   x.uom as Uom, x.uom_factor as UomFactor, x.uom_qty as UomQty, x.uom_price as UomPrice, x.item_id as ItemId, x.description as Description,
                   q.partner_id as PartnerId, q.currency as Currency
            from orders q join order_lines x on x.order_id = q.id
            where q.request_id = @requestId and q.kind = 'RQ' and x.request_line_id is not null
            order by q.order_date, q.id, x.line_no
            """, new { requestId }, tx);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/purchase-requests").RequireAuthorization().CompanyScope();

        g.MapGet("/{id:int}/comparison", async (HttpContext ctx, Db db, int id, DateTime? asOf) =>
        {
            var day = (asOf ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            var request = await conn.QuerySingleOrDefaultAsync("""
                select o.id, o.order_no, o.order_date, o.delivery_date, o.status, o.description, p.name as partner_name,
                       coalesce(approval_order_ok(o.id), true) as approved
                from orders o join partners p on p.id = o.partner_id
                where o.id = @id and o.company_id = @companyId and o.kind = 'PR'
                """, new { id, companyId = ctx.CompanyId() }) ?? throw new ErpException("Không tìm thấy đề nghị mua hàng.", 404);
            var quotes = (await conn.QueryAsync("""
                select q.id, q.order_no, q.order_date, q.valid_until, q.delivery_date, q.status, q.currency, q.exchange_rate, q.total_amount,
                       p.id as partner_id, p.code as partner_code, p.name as partner_name,
                       (select d.order_no from orders d where d.source_order_id = q.id) as purchase_order_no
                from orders q join partners p on p.id = q.partner_id
                where q.request_id = @id and q.kind = 'RQ'
                order by q.order_date, q.id
                """, new { id })).ToList();
            var lines = (await conn.QueryAsync<(long Id, int LineNo, int ItemId, string ItemCode, string ItemName, string Unit, decimal Quantity, decimal UnitPrice,
                decimal Purchased)>("""
                select l.id, l.line_no, l.item_id, i.code, i.name, i.unit, l.quantity, l.unit_price,
                       (select coalesce(sum(x.quantity), 0) from order_lines x join orders xo on xo.id = x.order_id
                        where x.request_line_id = l.id and xo.kind = 'PO' and xo.status <> 'cancelled')
                from order_lines l join items i on i.id = l.item_id where l.order_id = @id order by l.line_no
                """, new { id })).ToList();
            var offers = (await OffersAsync(conn, id)).ToList();
            // Xếp hạng đánh giá nhà cung cấp đã lưu gần nhất (155) — tham khảo khi chọn báo giá.
            var grades = await SupplierEvaluationEndpoints.LatestAsync(conn, ctx.CompanyId(), quotes.Select(q => (int)q.partner_id));
            foreach (var q in quotes)
            {
                var row = (IDictionary<string, object?>)q;
                var gr = grades.GetValueOrDefault((int)q.partner_id);
                row["supplier_grade"] = gr?.Grade;
                row["supplier_score"] = gr?.Total;
                row["supplier_grade_to"] = gr?.PeriodTo;
            }
            return Results.Ok(new
            {
                request, quotes,
                // Nhà cung cấp đã hỏi giá mà chưa trả lời (260).
                waiting = await conn.QueryAsync($"select p.name as partner_name, r.reply_by from quote_requests r join partners p on p.id = r.partner_id where r.request_id = @id and {QuoteRequestEndpoints.WaitingSql} order by p.name", new { id }),
                lines = lines.Select(l =>
                {
                    var mine = offers.Where(o => o.RequestLineId == l.Id).ToList();
                    var best = PurchaseQuotes.Best(mine.Select(o => o.Offer), day);
                    return new
                    {
                        id = l.Id, line_no = l.LineNo, item_id = l.ItemId, item_code = l.ItemCode, item_name = l.ItemName, unit = l.Unit,
                        quantity = l.Quantity, estimated_price = l.UnitPrice, purchased_qty = l.Purchased, remaining_qty = Math.Max(0, l.Quantity - l.Purchased),
                        best_quote_line_id = best?.QuoteLineId,
                        offers = mine.Select(o => new
                        {
                            quote_id = o.QuoteId, quote_line_id = o.QuoteLineId, quantity = o.Quantity, unit_price = o.UnitPrice, currency = o.Currency,
                            discount_rate = o.DiscountRate, vat_rate = o.VatRate, uom = o.Uom, uom_price = o.UomPrice,
                            net_unit_price_vnd = PurchaseQuotes.NetUnitPriceVnd(o.Offer), usable = PurchaseQuotes.Usable(o.Offer, day),
                        }),
                    };
                }),
            });
        }).RequirePerm(Perm.VoucherView);

        // Lập đơn mua theo các dòng báo giá đã chọn: gom theo báo giá → mỗi báo giá một đơn mua (giá, chiết khấu, thuế theo báo giá).
        g.MapPost("/{id:int}/purchase-orders", async (HttpContext ctx, Db db, int id, QuotePickInput input) =>
        {
            var companyId = ctx.CompanyId();
            if (input.Picks is null || input.Picks.Count == 0) throw new ErpException("Chưa chọn báo giá cho dòng nào.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var reqNo = await conn.ExecuteScalarAsync<string?>(
                "select order_no from orders where id = @id and company_id = @companyId and kind = 'PR' for update", new { id, companyId }, tx)
                ?? throw new ErpException("Không tìm thấy đề nghị mua hàng.", 404);
            var offers = (await OffersAsync(conn, id, tx)).ToDictionary(o => o.QuoteLineId);
            var picked = new List<(QuotePick Pick, OfferRow Offer)>();
            foreach (var p in input.Picks.Where(p => p.Quantity != 0))
            {
                if (p.Quantity < 0) throw new ErpException("Số lượng đặt phải lớn hơn 0.");
                if (!offers.TryGetValue(p.QuoteLineId, out var o) || o.RequestLineId != p.RequestLineId)
                    throw new ErpException("Dòng báo giá không thuộc đề nghị mua hàng này.");
                if (!PurchaseQuotes.Usable(o.Offer, input.OrderDate))
                    throw new ErpException(o.Status == "open" ? "Báo giá đã hết hiệu lực vào ngày đặt mua." : "Báo giá đã huỷ hoặc đã lập đơn mua.");
                picked.Add((p, o));
            }
            if (picked.Count == 0) throw new ErpException("Chưa chọn báo giá cho dòng nào.");
            // Kho nhận theo dòng đề nghị; kho đã ngừng dùng thì để trống, chọn khi nhập hàng.
            var wh = (await conn.QueryAsync<(long Line, int? Wh)>("select l.id, w.id from order_lines l left join warehouses w on w.id = l.warehouse_id and w.is_active where l.order_id = @id", new { id }, tx)).ToDictionary(x => x.Line, x => x.Wh);
            var created = new List<object>();
            foreach (var grp in picked.GroupBy(x => x.Offer.QuoteId))
            {
                var first = grp.First().Offer;
                var (quoteNo, delivery) = await conn.QuerySingleAsync<(string, DateTime?)>(
                    "select order_no, delivery_date::timestamp from orders where id = @q", new { q = first.QuoteId }, tx);
                var decimals = await conn.ExecuteScalarAsync<int>("select decimals from currencies where code = @c", new { c = first.Currency }, tx);
                var lines = grp.Select(x =>
                {
                    var o = x.Offer;
                    var qty = x.Pick.Quantity;
                    var disc = o.DiscountRate > 0 ? (decimal?)null : PurchaseQuotes.ProrateDiscount(o.DiscountAmount, o.Quantity, qty, decimals);
                    // Báo giá theo đơn vị quy đổi: giữ đơn vị nếu số đặt quy ra đơn vị đó tối đa 3 số lẻ.
                    var f = o.UomFactor ?? 0;
                    var inUom = o.Uom is not null && f > 0 && decimal.Round(qty / f, 3) * f == qty;
                    return new OrderLineInput(o.ItemId, o.Description, inUom ? decimal.Round(qty / f, 3) : qty, inUom ? o.UomPrice : o.UnitPrice,
                        o.DiscountRate > 0 ? o.DiscountRate : null, disc, o.VatRate, Uom: inUom ? o.Uom : null, RequestLineId: x.Pick.RequestLineId, WarehouseId: wh.GetValueOrDefault(x.Pick.RequestLineId));
                }).ToList();
                var rate = await conn.ExecuteScalarAsync<decimal>("select exchange_rate from orders where id = @q", new { q = first.QuoteId }, tx);
                var poId = await TradeEndpoints.SaveOrderInTx(conn, tx, companyId, ctx.UserId(), null, new OrderInput(
                    "PO", null, input.OrderDate.Date, delivery is DateTime dd && dd >= input.OrderDate.Date ? dd : null, first.PartnerId,
                    $"Mua hàng theo đề nghị {reqNo}, báo giá {quoteNo}", "open", lines, first.Currency, rate,
                    SourceOrderId: first.QuoteId, RequestId: id), budget: BudgetOverride.Of(ctx, input.BudgetOverrideReason));
                created.Add(await conn.QuerySingleAsync("""
                    select o.id, o.order_no, p.name as partner_name, o.total_amount, o.currency from orders o join partners p on p.id = o.partner_id where o.id = @poId
                    """, new { poId }, tx));
            }
            await tx.CommitAsync();
            return Results.Ok(created);
        }).RequirePerm(Perm.VoucherEdit);
    }
}
