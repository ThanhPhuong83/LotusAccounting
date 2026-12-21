using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Một mốc trên dòng thời gian của đơn: chứng từ / lệnh / phiếu soạn / lần duyệt / lần thu tiền.</summary>
/// <param name="Open">Cách mở: voucher (DocType + Id), order (báo giá / đơn), production, pick, approval, dms-delivery, einvoice; null = không mở.</param>
public sealed record JourneyEvent(DateTime At, string Stage, string Title, string? Text, string? Status, string? DocType, long? Id, string? Open);

/// <summary>
/// Hành trình đơn đặt hàng bán (21/12/2026): một màn xem đơn đã tới bước nào — báo giá, duyệt, sản xuất, soạn kho, giao, khách nhận,
/// hoá đơn (hoá đơn điện tử), thu tiền — số lượng từng dòng ở mỗi bước và dòng thời gian các chứng từ. Chỉ đọc.
/// </summary>
public static class OrderJourneyEndpoints
{
    private sealed record Head(int Id, string OrderNo, DateTime OrderDate, DateTime? DeliveryDate, string Status, bool AutoDone, string? Description,
        string Currency, decimal ExchangeRate, decimal TotalAmount, int PartnerId, string PartnerCode, string PartnerName, string? SalespersonName,
        int? JobId, string? JobCode, int? QuoteId, string? QuoteNo, DateTime? QuoteDate, DateTime CreatedAt, string? CreatedByName, bool ApprovalOk);

    private sealed record LineRow(long Id, int LineNo, int ItemId, string ItemCode, string ItemName, string? Unit, string? WarehouseCode, decimal Quantity,
        decimal Value, decimal DeliveredQty, decimal DraftDeliveredQty, decimal InvoicedQty, decimal DraftInvoicedQty,
        decimal PickQty, decimal PickedQty, decimal ShortQty, decimal DmsShipped, decimal DmsReceived);

    private sealed record DocRow(long Id, string VoucherType, string VoucherNo, DateTime VoucherDate, string Status, bool IsDelivery, decimal Amount,
        string Account, DateTime CreatedAt, string? EStatus, int? ENo, string? ESerial, DateTime? EIssueDate, string? EError,
        int? DmsId, string? DmsStatus, DateTime? DmsAssignedAt, DateTime? DmsConfirmedAt, string? DmsReceiver, string? DmsUser);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/orders").RequireAuthorization().CompanyScope();

        // Tìm đơn bán theo số đơn / mã, tên khách (mới nhất trước) cho ô chọn đơn.
        g.MapGet("/journey/search", async (HttpContext ctx, Db db, string? q, string? kind) =>
        {
            var k = string.Equals(kind, "PO", StringComparison.OrdinalIgnoreCase) ? "PO" : "SO";
            await using var conn = await db.OpenAsync();
            var text = string.IsNullOrWhiteSpace(q) ? null : "%" + q.Trim() + "%";
            return Results.Ok(await conn.QueryAsync($"""
                select o.id, o.order_no, o.order_date, o.delivery_date, o.status, o.total_amount, o.currency, p.code as partner_code, p.name as partner_name
                from orders o join partners p on p.id = o.partner_id
                where o.company_id = @companyId and o.kind = @k
                  and (@text::text is null or o.order_no ilike @text or p.code ilike @text or p.name ilike @text){DataScopeGuard.OrderFilter}
                order by o.order_date desc, o.id desc limit 50
                """, new { companyId = ctx.CompanyId(), k, text, scoped = ctx.Scoped(), scopeUser = ctx.UserId() }));
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        g.MapGet("/{id:int}/journey", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            var today = DateTime.Today;
            await using var conn = await db.OpenAsync();
            var kind = await conn.ExecuteScalarAsync<string?>("select kind from orders where id = @id and company_id = @companyId", new { id, companyId });
            if (kind == "PO")
            {
                await DataScopeGuard.OrderAsync(ctx, conn, id);
                return Results.Ok(await PurchaseAsync(conn, companyId, id, today));
            }
            var h = await conn.QuerySingleOrDefaultAsync<Head>("""
                select o.id as "Id", o.order_no as "OrderNo", o.order_date::timestamp as "OrderDate", o.delivery_date::timestamp as "DeliveryDate",
                       o.status as "Status", o.auto_done as "AutoDone", o.description as "Description", o.currency as "Currency",
                       o.exchange_rate as "ExchangeRate", o.total_amount as "TotalAmount",
                       p.id as "PartnerId", p.code as "PartnerCode", p.name as "PartnerName", sp.name as "SalespersonName",
                       o.job_id as "JobId", jb.code as "JobCode", q.id as "QuoteId", q.order_no as "QuoteNo", q.order_date::timestamp as "QuoteDate",
                       o.created_at::timestamp as "CreatedAt", coalesce(nullif(u.full_name, ''), u.username) as "CreatedByName",
                       coalesce(approval_order_ok(o.id), true) as "ApprovalOk"
                from orders o join partners p on p.id = o.partner_id
                left join partners sp on sp.id = o.salesperson_id left join jobs jb on jb.id = o.job_id
                left join orders q on q.id = o.source_order_id left join users u on u.id = o.created_by
                where o.id = @id and o.company_id = @companyId and o.kind = 'SO'
                """, new { id, companyId }) ?? throw new ErpException("Không tìm thấy đơn đặt hàng.", 404);
            await DataScopeGuard.OrderAsync(ctx, conn, id);

            // Dòng đơn: đã giao / đã lập hoá đơn như danh sách đơn hàng; soạn kho theo việc; khách xác nhận nhận hàng (giao điểm bán).
            var lines = (await conn.QueryAsync<LineRow>("""
                select ol.id as "Id", ol.line_no as "LineNo", ol.item_id as "ItemId", i.code as "ItemCode", i.name as "ItemName", i.unit as "Unit",
                       (select w.code from warehouses w where w.id = ol.warehouse_id) as "WarehouseCode", ol.quantity as "Quantity",
                       round((ol.amount - ol.discount_amount) * o.exchange_rate, 0) as "Value",
                       (select coalesce(sum(trade_order_qty(v.voucher_type, t.quantity)), 0) from trade_lines t join vouchers v on v.id = t.voucher_id
                        where t.order_line_id = ol.id and t.delivery_line_id is null and v.status = 'posted') as "DeliveredQty",
                       (select coalesce(sum(trade_order_qty(v.voucher_type, t.quantity)), 0) from trade_lines t join vouchers v on v.id = t.voucher_id
                        where t.order_line_id = ol.id and t.delivery_line_id is null and v.status <> 'posted') as "DraftDeliveredQty",
                       (select coalesce(sum(trade_order_qty(v.voucher_type, t.quantity)), 0) from trade_lines t join vouchers v on v.id = t.voucher_id
                        where t.order_line_id = ol.id and not v.is_delivery and v.status = 'posted') as "InvoicedQty",
                       (select coalesce(sum(trade_order_qty(v.voucher_type, t.quantity)), 0) from trade_lines t join vouchers v on v.id = t.voucher_id
                        where t.order_line_id = ol.id and not v.is_delivery and v.status <> 'posted') as "DraftInvoicedQty",
                       (select coalesce(sum(pl.quantity), 0) from wms_pick_lines pl join wms_picks p on p.id = pl.pick_id
                        where pl.order_line_id = ol.id and p.status <> 'cancelled') as "PickQty",
                       (select coalesce(sum(t.quantity), 0) from wms_pick_tasks t join wms_pick_lines pl on pl.id = t.pick_line_id join wms_picks p on p.id = pl.pick_id
                        where pl.order_line_id = ol.id and p.status <> 'cancelled' and t.status = 'done') as "PickedQty",
                       (select coalesce(sum(pl.short_qty), 0) from wms_pick_lines pl join wms_picks p on p.id = pl.pick_id
                        where pl.order_line_id = ol.id and p.status <> 'cancelled') as "ShortQty",
                       (select coalesce(sum(dl.shipped), 0) from dms_delivery_lines dl join dms_deliveries d on d.id = dl.delivery_id
                        join trade_lines t on t.id = dl.trade_line_id where t.order_line_id = ol.id and d.status = 'confirmed') as "DmsShipped",
                       (select coalesce(sum(dl.received), 0) from dms_delivery_lines dl join dms_deliveries d on d.id = dl.delivery_id
                        join trade_lines t on t.id = dl.trade_line_id where t.order_line_id = ol.id and d.status = 'confirmed') as "DmsReceived"
                from order_lines ol join orders o on o.id = ol.order_id join items i on i.id = ol.item_id
                where ol.order_id = @id order by ol.line_no
                """, new { id })).ToList();

            // Sản xuất: lệnh sản xuất theo vụ việc của đơn (lập lệnh từ đơn gắn vụ việc của đơn); số theo mặt hàng chia cho dòng cùng mặt hàng.
            var production = h.JobId is int jobId
                ? (await conn.QueryAsync<(int Id, string Code, DateTime OrderDate, DateTime? DueDate, string Status, DateTime CreatedAt, decimal Planned,
                        decimal Produced, DateTime? LastDone)>("""
                    select po.id, po.code, po.order_date::timestamp, po.due_date::timestamp, po.status, po.created_at::timestamp,
                           (select coalesce(sum(l.quantity), 0) from production_order_lines l where l.order_id = po.id),
                           (select coalesce(sum(c.quantity), 0) from production_completions c where c.order_id = po.id),
                           (select max(c.completion_date)::timestamp from production_completions c where c.order_id = po.id)
                    from production_orders po where po.company_id = @companyId and po.job_id = @jobId order by po.order_date, po.id
                    """, new { companyId, jobId })).ToList()
                : [];
            var byItem = h.JobId is int j2 && production.Count > 0
                ? (await conn.QueryAsync<(int ItemId, decimal Planned, decimal Produced)>("""
                    select l.item_id, sum(l.quantity), coalesce(sum((select sum(c.quantity) from production_completions c where c.line_id = l.id)), 0)
                    from production_order_lines l join production_orders po on po.id = l.order_id
                    where po.company_id = @companyId and po.job_id = @jobId and po.status <> 'cancelled' group by l.item_id
                    """, new { companyId, jobId = j2 })).ToDictionary(x => x.ItemId)
                : [];
            var planned = new Dictionary<long, (decimal Need, decimal Done)>();
            foreach (var grp in lines.GroupBy(l => l.ItemId))
            {
                if (!byItem.TryGetValue(grp.Key, out var p)) continue;
                var qty = grp.Select(l => l.Quantity).ToList();
                var need = OrderJourneyRules.Allocate(qty, p.Planned);
                var done = OrderJourneyRules.Allocate(qty, p.Produced);
                var k = 0;
                foreach (var l in grp) { planned[l.Id] = (need[k], done[k]); k++; }
            }

            // Chứng từ lập theo đơn (giao, hoá đơn, trả lại, nhập lại phần khách không nhận) kèm hoá đơn điện tử và giao điểm bán.
            var docs = (await conn.QueryAsync<DocRow>("""
                select v.id as "Id", v.voucher_type as "VoucherType", v.voucher_no as "VoucherNo", v.voucher_date::timestamp as "VoucherDate",
                       v.status as "Status", v.is_delivery as "IsDelivery", v.total_amount_vnd as "Amount",
                       coalesce(nullif(v.header_account, ''), '131') as "Account", v.created_at::timestamp as "CreatedAt",
                       e.status as "EStatus", e.invoice_no as "ENo", e.serial as "ESerial", e.issue_date::timestamp as "EIssueDate", e.error as "EError",
                       d.id as "DmsId", d.status as "DmsStatus", d.assigned_at::timestamp as "DmsAssignedAt", d.confirmed_at::timestamp as "DmsConfirmedAt",
                       d.receiver as "DmsReceiver", coalesce(nullif(du.full_name, ''), du.username) as "DmsUser"
                from vouchers v
                left join lateral (select x.status, x.invoice_no, x.serial, x.issue_date, x.error from einvoices x
                                   where x.voucher_id = v.id and x.status <> 'cancelled' order by x.id desc limit 1) e on true
                left join dms_deliveries d on d.voucher_id = v.id left join users du on du.id = d.user_id
                where v.company_id = @companyId
                  and (v.order_id = @id or exists (select 1 from trade_lines t join order_lines ol on ol.id = t.order_line_id
                                                   where t.voucher_id = v.id and ol.order_id = @id))
                order by v.voucher_date, v.id
                """, new { companyId, id })).ToList();

            var approvals = (await conn.QueryAsync<(long Id, string Status, DateTime SubmittedAt, DateTime? DecidedAt, decimal Amount, int Levels, int CurrentLevel,
                    string? SubmittedBy)>("""
                select a.id, a.status, a.submitted_at::timestamp, a.decided_at::timestamp, a.amount, a.levels, a.current_level,
                       coalesce(nullif(u.full_name, ''), u.username)
                from approval_requests a left join users u on u.id = a.submitted_by where a.order_id = @id order by a.submitted_at, a.id
                """, new { id })).ToList();

            var picks = (await conn.QueryAsync<(int Id, string PickNo, string Status, DateTime CreatedAt, DateTime? ShippedAt, string Warehouse)>("""
                select p.id, p.pick_no, p.status, p.created_at::timestamp, p.shipped_at::timestamp, w.code
                from wms_picks p join warehouses w on w.id = p.warehouse_id where p.order_id = @id order by p.created_at, p.id
                """, new { id })).ToList();

            // Thu tiền: công nợ của các hoá đơn đã ghi sổ lập từ đơn (đối trừ đích danh + tự trừ theo hạn, như sổ theo dõi thanh toán hoá đơn).
            var invoices = docs.Where(d => d.VoucherType == "HD" && !d.IsDelivery && d.Status == "posted").ToList();
            var debts = new List<DebtOpenDoc>();
            foreach (var acc in invoices.Select(d => d.Account).Distinct())
            {
                var aging = await DebtEndpoints.AgingAsync(conn, companyId, acc, today, h.PartnerId);
                var ids = invoices.Where(d => d.Account == acc).Select(d => d.Id).ToHashSet();
                debts.AddRange(aging.Partners.SelectMany(p => p.AllDocs).Where(d => d.VoucherId is long v && ids.Contains(v)));
            }
            var invoiceIds = invoices.Select(d => d.Id).ToArray();
            var settlements = invoiceIds.Length == 0 ? [] : (await conn.QueryAsync<(long PaymentId, string Type, string No, DateTime Date, decimal Amount, long InvoiceId)>("""
                select pv.id, pv.voucher_type, pv.voucher_no, pv.posting_date::timestamp, s.amount, s.invoice_voucher_id
                from debt_settlements s join vouchers pv on pv.id = s.payment_voucher_id
                where s.company_id = @companyId and s.invoice_voucher_id = any(@invoiceIds) and pv.status = 'posted'
                order by pv.posting_date, pv.voucher_no
                """, new { companyId, invoiceIds })).ToList();
            await conn.DisposeAsync();

            // ---- tổng hợp từng dòng, từng bước
            var jl = lines.Select(l =>
            {
                var p = planned.TryGetValue(l.Id, out var x) ? x : ((decimal Need, decimal Done)?)null;
                return new JourneyLine(l.Quantity, l.Value, p?.Need, p?.Done, l.PickQty, l.PickedQty, l.ShortQty, l.DeliveredQty, l.DraftDeliveredQty,
                    l.DmsShipped, l.DmsReceived, l.InvoicedQty, l.DraftInvoicedQty);
            }).ToList();
            var approval = ApprovalState(h.ApprovalOk, approvals.Select(a => a.Status).ToList());
            var dms = docs.Where(d => d.DmsId is not null).ToList();
            var withE = invoices.Where(d => d.EStatus is not null).ToList();
            var head = new JourneyHead(h.Status, h.DeliveryDate, today, h.QuoteNo, approval,
                production.Count(p => p.Status != "cancelled"),
                production.Count(p => p.Status == "open" && p.DueDate is { } due && due.Date < today),
                picks.Count(p => p.Status != "cancelled"), dms.Count, dms.Count(d => d.DmsStatus != "confirmed"),
                invoices.Count, withE.Count, withE.Count(d => d.EStatus is "issued" or "accepted"), withE.Count(d => d.EStatus == "error"),
                debts.Sum(d => d.Amount), debts.Sum(d => d.Paid), debts.Where(d => d.DaysOverdue > 0).Sum(d => d.Remaining),
                debts.Where(d => d.DaysOverdue > 0 && d.Remaining > 0).Select(d => d.DaysOverdue).DefaultIfEmpty(0).Max());
            var stages = OrderJourneyRules.Stages(head, jl);

            // ---- dòng thời gian
            var ev = new List<JourneyEvent>();
            if (h.QuoteId is int qid)
                ev.Add(new(h.QuoteDate ?? h.OrderDate, "quote", $"Báo giá {h.QuoteNo}", null, null, "QT", qid, "order"));
            ev.Add(new(h.OrderDate, "order", $"Lập đơn {h.OrderNo}", h.CreatedByName is null ? null : $"Người lập: {h.CreatedByName}",
                h.Status, "SO", h.Id, null));
            foreach (var a in approvals)
            {
                ev.Add(new(a.SubmittedAt, "approval", "Gửi duyệt", $"{a.SubmittedBy} — {a.Levels} cấp, số tiền {M(a.Amount)}", "pending", null, a.Id, "approval"));
                if (a.DecidedAt is { } dt)
                    ev.Add(new(dt, "approval", a.Status switch { "approved" => "Duyệt xong", "rejected" => "Từ chối duyệt", _ => "Rút lại đề nghị duyệt" },
                        null, a.Status, null, a.Id, "approval"));
            }
            foreach (var p in production)
            {
                ev.Add(new(p.OrderDate, "production", $"Lệnh sản xuất {p.Code}",
                    $"Sản xuất {N(p.Planned)}" + (p.DueDate is { } d ? $", hoàn thành dự kiến {Day(d)}" : ""), p.Status, null, p.Id, "production"));
                if (p.LastDone is { } ld)
                    ev.Add(new(ld, "production", $"Báo hoàn thành lệnh {p.Code}", $"Đã hoàn thành {N(p.Produced)}/{N(p.Planned)}",
                        p.Status, null, p.Id, "production"));
            }
            foreach (var p in picks)
            {
                ev.Add(new(p.CreatedAt, "pick", $"Phiếu soạn {p.PickNo}", $"Kho {p.Warehouse}", p.Status, null, p.Id, "pick"));
                if (p.ShippedAt is { } sa) ev.Add(new(sa, "pick", $"Xác nhận giao phiếu soạn {p.PickNo}", null, p.Status, null, p.Id, "pick"));
            }
            foreach (var d in docs)
            {
                var stage = d.VoucherType == "HD" && !d.IsDelivery ? "invoice" : d.VoucherType == "TL" ? "return" : "delivery";
                var name = TradeTypes.All.FirstOrDefault(t => t.Code == d.VoucherType)?.Name ?? d.VoucherType;
                if (d.IsDelivery && d.VoucherType == "XK") name = "Phiếu giao hàng";
                if (d.IsDelivery && d.VoucherType == "NK") name = "Nhập lại hàng khách không nhận";
                ev.Add(new(d.VoucherDate, stage, $"{name} {d.VoucherNo}", d.Amount != 0 ? $"{M(d.Amount)} đ" : null,
                    d.Status, d.VoucherType, d.Id, "voucher"));
                if (d.DmsId is int dmsId)
                {
                    ev.Add(new(d.DmsAssignedAt ?? d.VoucherDate, "delivery", $"Giao cho người giao {d.DmsUser}", $"Chứng từ {d.VoucherNo}", "assigned",
                        null, dmsId, "dms-delivery"));
                    if (d.DmsConfirmedAt is { } ca)
                        ev.Add(new(ca, "delivery", "Khách xác nhận nhận hàng", d.DmsReceiver is null ? $"Chứng từ {d.VoucherNo}" : $"Người nhận: {d.DmsReceiver}",
                            "confirmed", null, dmsId, "dms-delivery"));
                }
                if (d.EStatus is not null)
                    ev.Add(new(d.EIssueDate ?? d.VoucherDate, "invoice",
                        d.EStatus switch { "issued" or "accepted" => "Phát hành hoá đơn điện tử", "error" => "Hoá đơn điện tử lỗi", _ => "Hoá đơn điện tử chờ phát hành" },
                        d.ENo is int no ? $"{d.ESerial} số {no}" : d.EError, d.EStatus, d.VoucherType, d.Id, "einvoice"));
            }
            foreach (var s in settlements)
                ev.Add(new(s.Date, "payment", $"Thu tiền {s.No}", $"{M(s.Amount)} đ trả cho hoá đơn {docs.FirstOrDefault(d => d.Id == s.InvoiceId)?.VoucherNo}",
                    "posted", s.Type, s.PaymentId, "voucher"));
            // Phần đã thu không đối trừ đích danh: tự trừ theo hạn sớm nhất — không chỉ ra được phiếu thu cụ thể.
            var auto = debts.Sum(d => d.AutoPaid);
            if (auto > 0)
                ev.Add(new(today, "payment", "Đã thu (tự trừ theo hạn)", $"{M(auto)} đ — tiền khách trả chung, không đối trừ đích danh hoá đơn", "posted", null, null, null));

            return Results.Ok(new
            {
                kind = "SO",
                header = h,
                current = OrderJourneyRules.Current(stages),
                stages,
                lines = lines.Select((l, i) => new
                {
                    l.Id, l.LineNo, l.ItemCode, l.ItemName, l.Unit, l.WarehouseCode, l.Quantity, l.Value,
                    production_qty = jl[i].ProduceNeed, produced_qty = jl[i].Produced,
                    pick_qty = l.PickQty, picked_qty = l.PickedQty, short_qty = l.ShortQty,
                    delivered_qty = l.DeliveredQty, draft_delivered_qty = l.DraftDeliveredQty,
                    received_qty = dms.Count > 0 ? l.DmsReceived : (decimal?)null, dms_shipped = l.DmsShipped,
                    invoiced_qty = l.InvoicedQty, draft_invoiced_qty = l.DraftInvoicedQty,
                    remaining_qty = Math.Max(l.Quantity - l.DeliveredQty, 0),
                }),
                payment = new
                {
                    invoiced = debts.Sum(d => d.Amount), paid = debts.Sum(d => d.Paid), remaining = debts.Sum(d => d.Remaining),
                    overdue = head.Overdue, max_days_overdue = head.MaxDaysOverdue,
                },
                events = ev.OrderBy(e => e.At).ThenBy(e => StageOrder(e.Stage)).ToList(),
            });
        }).RequirePerm(Perm.VoucherView).ScopeAware();
    }

    private sealed record PHead(int Id, string OrderNo, DateTime OrderDate, DateTime? DeliveryDate, string Status, bool AutoDone, string? Description,
        string Currency, decimal TotalAmount, int PartnerId, string PartnerCode, string PartnerName, int? RequestId, string? RequestNo, DateTime? RequestDate,
        int? QuoteId, string? QuoteNo, DateTime? QuoteDate, string? CreatedByName, bool ApprovalOk);

    private sealed record PLine(long Id, int LineNo, string ItemCode, string ItemName, string? Unit, string? WarehouseCode, decimal Quantity, decimal Value,
        decimal ReceivedQty, decimal DraftReceivedQty, decimal InvoicedQty, decimal DraftInvoicedQty, decimal AwaitInvoiceQty);

    private sealed record PDoc(long Id, string VoucherType, string VoucherNo, DateTime VoucherDate, string Status, bool IsDelivery, bool InvoiceLater,
        long? InvoiceReceiptId, decimal Amount, string Account);

    /// <summary>Hành trình đơn mua hàng: đề nghị mua → báo giá NCC → đơn → duyệt → nhận hàng → kiểm tra chất lượng → hoá đơn → trả tiền.</summary>
    private static async Task<object> PurchaseAsync(System.Data.Common.DbConnection conn, int companyId, int id, DateTime today)
    {
        var h = await conn.QuerySingleAsync<PHead>("""
            select o.id as "Id", o.order_no as "OrderNo", o.order_date::timestamp as "OrderDate", o.delivery_date::timestamp as "DeliveryDate",
                   o.status as "Status", o.auto_done as "AutoDone", o.description as "Description", o.currency as "Currency", o.total_amount as "TotalAmount",
                   p.id as "PartnerId", p.code as "PartnerCode", p.name as "PartnerName",
                   r.id as "RequestId", r.order_no as "RequestNo", r.order_date::timestamp as "RequestDate",
                   q.id as "QuoteId", q.order_no as "QuoteNo", q.order_date::timestamp as "QuoteDate",
                   coalesce(nullif(u.full_name, ''), u.username) as "CreatedByName", coalesce(approval_order_ok(o.id), true) as "ApprovalOk"
            from orders o join partners p on p.id = o.partner_id
            left join orders r on r.id = o.request_id left join orders q on q.id = o.source_order_id left join users u on u.id = o.created_by
            where o.id = @id
            """, new { id });

        // Đã nhận / đã ghi sổ hoá đơn như danh sách đơn mua; chờ hoá đơn = hoá đơn mua "hàng về trước" chưa nhận hoá đơn.
        var lines = (await conn.QueryAsync<PLine>("""
            select ol.id as "Id", ol.line_no as "LineNo", i.code as "ItemCode", i.name as "ItemName", i.unit as "Unit",
                   (select w.code from warehouses w where w.id = ol.warehouse_id) as "WarehouseCode", ol.quantity as "Quantity",
                   round((ol.amount - ol.discount_amount) * o.exchange_rate, 0) as "Value",
                   (select coalesce(sum(trade_order_qty(v.voucher_type, t.quantity)), 0) from trade_lines t join vouchers v on v.id = t.voucher_id
                    where t.order_line_id = ol.id and t.delivery_line_id is null and v.status = 'posted') as "ReceivedQty",
                   (select coalesce(sum(trade_order_qty(v.voucher_type, t.quantity)), 0) from trade_lines t join vouchers v on v.id = t.voucher_id
                    where t.order_line_id = ol.id and t.delivery_line_id is null and v.status <> 'posted') as "DraftReceivedQty",
                   (select coalesce(sum(trade_order_qty(v.voucher_type, t.quantity)), 0) from trade_lines t join vouchers v on v.id = t.voucher_id
                    where t.order_line_id = ol.id and not v.is_delivery and v.status = 'posted') as "InvoicedQty",
                   (select coalesce(sum(trade_order_qty(v.voucher_type, t.quantity)), 0) from trade_lines t join vouchers v on v.id = t.voucher_id
                    where t.order_line_id = ol.id and not v.is_delivery and v.status <> 'posted') as "DraftInvoicedQty",
                   (select coalesce(sum(t.quantity), 0) from trade_lines t join vouchers v on v.id = t.voucher_id
                    where t.order_line_id = ol.id and v.status = 'posted' and v.voucher_type = 'MH' and v.invoice_later and v.invoice_receipt_id is null) as "AwaitInvoiceQty"
            from order_lines ol join orders o on o.id = ol.order_id join items i on i.id = ol.item_id
            where ol.order_id = @id order by ol.line_no
            """, new { id })).ToList();

        var docs = (await conn.QueryAsync<PDoc>("""
            select v.id as "Id", v.voucher_type as "VoucherType", v.voucher_no as "VoucherNo", v.voucher_date::timestamp as "VoucherDate",
                   v.status as "Status", v.is_delivery as "IsDelivery", v.invoice_later as "InvoiceLater", v.invoice_receipt_id as "InvoiceReceiptId",
                   v.total_amount_vnd as "Amount", coalesce(nullif(v.header_account, ''), '331') as "Account"
            from vouchers v
            where v.company_id = @companyId
              and (v.order_id = @id or exists (select 1 from trade_lines t join order_lines ol on ol.id = t.order_line_id
                                               where t.voucher_id = v.id and ol.order_id = @id))
            order by v.voucher_date, v.id
            """, new { companyId, id })).ToList();
        var docIds = docs.Select(d => d.Id).ToArray();

        var approvals = (await conn.QueryAsync<(long Id, string Status, DateTime SubmittedAt, DateTime? DecidedAt, decimal Amount, int Levels, string? SubmittedBy)>("""
            select a.id, a.status, a.submitted_at::timestamp, a.decided_at::timestamp, a.amount, a.levels, coalesce(nullif(u.full_name, ''), u.username)
            from approval_requests a left join users u on u.id = a.submitted_by where a.order_id = @id order by a.submitted_at, a.id
            """, new { id })).ToList();

        var wms = (await conn.QueryAsync<(int Id, string No, string Status, DateTime StartedAt, DateTime? DoneAt, string Warehouse)>("""
            select r.id, r.receipt_no, r.status, r.started_at::timestamp, r.done_at::timestamp, w.code
            from wms_receipts r join warehouses w on w.id = r.warehouse_id where r.order_id = @id order by r.started_at, r.id
            """, new { id })).ToList();

        var qc = docIds.Length == 0 ? [] : (await conn.QueryAsync<(int Id, string No, string Status, DateTime ReceiptDate, DateTime? InspectedDate, string ItemCode,
                decimal Quantity, decimal? Accepted, decimal? Rejected, decimal Disposed)>("""
            select q.id, q.insp_no, q.status, q.receipt_date::timestamp, q.inspected_date::timestamp, i.code, q.quantity, q.accepted_qty, q.rejected_qty,
                   (select coalesce(sum(d.quantity), 0) from qc_dispositions d where d.inspection_id = q.id)
            from qc_inspections q join items i on i.id = q.item_id where q.voucher_id = any(@docIds) order by q.receipt_date, q.id
            """, new { docIds })).ToList();
        // Xử lý hàng không đạt có chứng từ (trả nhà cung cấp, xuất huỷ, giảm giá…): chứng từ không gắn đơn nên lấy qua phiếu kiểm.
        var qcIds = qc.Select(x => x.Id).ToArray();
        var disposals = qcIds.Length == 0 ? [] : (await conn.QueryAsync<(DateTime Date, string Kind, decimal Quantity, long VoucherId, string VoucherType, string VoucherNo,
                string Status, decimal Amount, string InspNo)>("""
            select d.disp_date::timestamp, d.kind, d.quantity, v.id, v.voucher_type, v.voucher_no, v.status, v.total_amount_vnd, q.insp_no
            from qc_dispositions d join qc_inspections q on q.id = d.inspection_id join vouchers v on v.id = d.voucher_id
            where d.inspection_id = any(@qcIds) order by d.disp_date, d.id
            """, new { qcIds })).ToList();

        var receiptIds = docs.Where(d => d.InvoiceReceiptId is not null).Select(d => d.InvoiceReceiptId!.Value).Distinct().ToArray();
        var invReceipts = receiptIds.Length == 0 ? [] : (await conn.QueryAsync<(long Id, DateTime Date, string? Series, string No, DateTime InvoiceDate, long? VoucherId,
                decimal Vat)>("""
            select ir.id, ir.receipt_date::timestamp, ir.invoice_series, ir.invoice_no, ir.invoice_date::timestamp, ir.voucher_id, ir.vat_amount
            from invoice_receipts ir where ir.id = any(@receiptIds) order by ir.receipt_date, ir.id
            """, new { receiptIds })).ToList();

        // Trả tiền: công nợ của các hoá đơn mua đã ghi sổ (và chứng từ nhận hoá đơn — tiền thuế) lập theo đơn.
        var invoices = docs.Where(d => d.VoucherType == "MH" && !d.IsDelivery && d.Status == "posted").Select(d => (d.Id, d.Account)).ToList();
        invoices.AddRange(invReceipts.Where(r => r.VoucherId is not null).Select(r => (r.VoucherId!.Value, "331")));
        var debts = new List<DebtOpenDoc>();
        foreach (var acc in invoices.Select(d => d.Item2).Distinct())
        {
            var aging = await DebtEndpoints.AgingAsync(conn, companyId, acc, today, h.PartnerId);
            var ids = invoices.Where(d => d.Item2 == acc).Select(d => d.Item1).ToHashSet();
            debts.AddRange(aging.Partners.SelectMany(p => p.AllDocs).Where(d => d.VoucherId is long v && ids.Contains(v)));
        }
        var invoiceIds = invoices.Select(d => d.Item1).ToArray();
        var settlements = invoiceIds.Length == 0 ? [] : (await conn.QueryAsync<(long PaymentId, string Type, string No, DateTime Date, decimal Amount, long InvoiceId)>("""
            select pv.id, pv.voucher_type, pv.voucher_no, pv.posting_date::timestamp, s.amount, s.invoice_voucher_id
            from debt_settlements s join vouchers pv on pv.id = s.payment_voucher_id
            where s.company_id = @companyId and s.invoice_voucher_id = any(@invoiceIds) and pv.status = 'posted'
            order by pv.posting_date, pv.voucher_no
            """, new { companyId, invoiceIds })).ToList();
        await conn.DisposeAsync();

        var jl = lines.Select(l => new JourneyLine(l.Quantity, l.Value, null, null, 0, 0, 0, l.ReceivedQty, l.DraftReceivedQty, 0, 0,
            l.InvoicedQty, l.DraftInvoicedQty, l.AwaitInvoiceQty)).ToList();
        var approval = ApprovalState(h.ApprovalOk, approvals.Select(a => a.Status).ToList());
        var head = new PurchaseJourneyHead(h.Status, h.DeliveryDate, today, h.RequestNo, h.QuoteNo, approval,
            wms.Count(w => w.Status == "open"), qc.Count, qc.Count(x => x.Status == "pending"),
            qc.Sum(x => Math.Max((x.Rejected ?? 0) - x.Disposed, 0)),
            docs.Count(d => d.VoucherType == "MH" && d.Status == "posted" && d.InvoiceLater && d.InvoiceReceiptId is null),
            debts.Sum(d => d.Amount), debts.Sum(d => d.Paid), debts.Where(d => d.DaysOverdue > 0).Sum(d => d.Remaining),
            debts.Where(d => d.DaysOverdue > 0 && d.Remaining > 0).Select(d => d.DaysOverdue).DefaultIfEmpty(0).Max());
        var stages = OrderJourneyRules.PurchaseStages(head, jl);

        var ev = new List<JourneyEvent>();
        if (h.RequestId is int rid) ev.Add(new(h.RequestDate ?? h.OrderDate, "request", $"Đề nghị mua {h.RequestNo}", null, null, "PR", rid, "order"));
        if (h.QuoteId is int qid) ev.Add(new(h.QuoteDate ?? h.OrderDate, "quote", $"Báo giá nhà cung cấp {h.QuoteNo}", null, null, "RQ", qid, "order"));
        ev.Add(new(h.OrderDate, "order", $"Lập đơn mua {h.OrderNo}", h.CreatedByName is null ? null : $"Người lập: {h.CreatedByName}", h.Status, "PO", h.Id, null));
        foreach (var a in approvals)
        {
            ev.Add(new(a.SubmittedAt, "approval", "Gửi duyệt", $"{a.SubmittedBy} — {a.Levels} cấp, số tiền {M(a.Amount)}", "pending", null, a.Id, "approval"));
            if (a.DecidedAt is { } dt)
                ev.Add(new(dt, "approval", a.Status switch { "approved" => "Duyệt xong", "rejected" => "Từ chối duyệt", _ => "Rút lại đề nghị duyệt" },
                    null, a.Status, null, a.Id, "approval"));
        }
        foreach (var w in wms)
        {
            ev.Add(new(w.StartedAt, "receive", $"Nhận hàng trên máy kho {w.No}", $"Kho {w.Warehouse}", w.Status, null, w.Id, "wms-receipt"));
            if (w.DoneAt is { } da) ev.Add(new(da, "receive", $"Xong phiếu nhận {w.No}", null, w.Status, null, w.Id, "wms-receipt"));
        }
        foreach (var d in docs)
        {
            var (stage, name) = d.VoucherType switch
            {
                "MH" when d.InvoiceLater && d.InvoiceReceiptId is null => ("receive", "Nhận hàng (chờ hoá đơn)"),
                "MH" => ("invoice", "Hoá đơn mua hàng"),
                "TM" => ("return", "Trả lại hàng mua"),
                "NK" => ("receive", "Phiếu nhập kho"),
                _ => ("receive", TradeTypes.All.FirstOrDefault(t => t.Code == d.VoucherType)?.Name ?? d.VoucherType),
            };
            ev.Add(new(d.VoucherDate, stage, $"{name} {d.VoucherNo}", d.Amount != 0 ? $"{M(d.Amount)} đ" : null, d.Status, d.VoucherType, d.Id, "voucher"));
        }
        foreach (var r in invReceipts)
            ev.Add(new(r.Date, "invoice", $"Nhận hoá đơn {r.Series}{(r.Series is null ? "" : " ")}số {r.No}", $"Ngày hoá đơn {Day(r.InvoiceDate)}, thuế {M(r.Vat)} đ",
                "posted", "NH", r.VoucherId, "invoice-receipt"));
        foreach (var x in qc)
        {
            ev.Add(new(x.InspectedDate ?? x.ReceiptDate, "qc", $"Phiếu kiểm {x.No} — {x.ItemCode}",
                x.Status == "done" ? $"Đạt {N(x.Accepted ?? 0)}, không đạt {N(x.Rejected ?? 0)}" + (x.Disposed > 0 ? $", đã xử lý {N(x.Disposed)}" : "")
                    : $"Chờ kiểm {N(x.Quantity)}",
                x.Status == "pending" ? "waiting" : (x.Rejected ?? 0) > x.Disposed ? "rejected-open" : "done", null, x.Id, "qc"));
        }
        foreach (var x in disposals)
            ev.Add(new(x.Date, x.Kind == "return" ? "return" : "qc", $"{QcRules.KindName(x.Kind)} {x.VoucherNo}",
                $"{N(x.Quantity)} hàng không đạt, phiếu kiểm {x.InspNo}" + (x.Amount != 0 ? $" — {M(x.Amount)} đ" : ""), x.Status, x.VoucherType, x.VoucherId, "voucher"));
        foreach (var s2 in settlements)
            ev.Add(new(s2.Date, "payment", $"Trả tiền {s2.No}", $"{M(s2.Amount)} đ trả cho hoá đơn {docs.FirstOrDefault(d => d.Id == s2.InvoiceId)?.VoucherNo}",
                "posted", s2.Type, s2.PaymentId, "voucher"));
        var auto = debts.Sum(d => d.AutoPaid);
        if (auto > 0)
            ev.Add(new(today, "payment", "Đã trả (tự trừ theo hạn)", $"{M(auto)} đ — tiền trả chung, trả lại hàng hoặc giảm giá ghi giảm nợ nhà cung cấp, không đối trừ đích danh hoá đơn", "posted", null, null, null));

        return new
        {
            kind = "PO",
            header = new
            {
                h.Id, h.OrderNo, h.OrderDate, h.DeliveryDate, h.Status, h.AutoDone, h.Description, h.Currency, h.TotalAmount, h.PartnerCode, h.PartnerName,
                h.RequestNo, h.QuoteNo,
            },
            current = OrderJourneyRules.Current(stages),
            stages,
            lines = lines.Select(l => new
            {
                l.Id, l.LineNo, l.ItemCode, l.ItemName, l.Unit, l.WarehouseCode, l.Quantity, l.Value,
                delivered_qty = l.ReceivedQty, draft_delivered_qty = l.DraftReceivedQty,
                invoiced_qty = l.InvoicedQty - l.AwaitInvoiceQty, await_invoice_qty = l.AwaitInvoiceQty, draft_invoiced_qty = l.DraftInvoicedQty,
                remaining_qty = Math.Max(l.Quantity - l.ReceivedQty, 0),
            }),
            payment = new
            {
                invoiced = debts.Sum(d => d.Amount), paid = debts.Sum(d => d.Paid), remaining = debts.Sum(d => d.Remaining),
                overdue = head.Overdue, max_days_overdue = head.MaxDaysOverdue,
            },
            events = ev.OrderBy(e => e.At).ThenBy(e => StageOrder(e.Stage)).ToList(),
        };
    }

    /// <summary>Trạng thái duyệt của đơn từ lần gửi duyệt gần nhất và việc đơn có còn phải duyệt (số đã duyệt đủ tổng tiền hiện tại) không.</summary>
    private static string ApprovalState(bool ok, IReadOnlyList<string> statuses) =>
        statuses.Count == 0 ? (ok ? "none" : "required")
        : statuses[^1] switch
        {
            "pending" => "pending",
            "rejected" => ok ? "approved" : "rejected",
            "approved" => ok ? "approved" : "stale",
            _ => ok ? (statuses.Contains("approved") ? "approved" : "none") : "required",
        };

    private static readonly System.Globalization.CultureInfo Vn = System.Globalization.CultureInfo.GetCultureInfo("vi-VN");
    private static string M(decimal v) => v.ToString("#,##0", Vn);
    private static string N(decimal v) => v.ToString("#,##0.###", Vn);
    private static string Day(DateTime d) => d.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);

    private static int StageOrder(string s) => s switch
    {
        "request" => 0, "quote" => 1, "order" => 2, "approval" => 3, "production" => 4, "pick" => 5, "delivery" => 6, "receive" => 6, "qc" => 7,
        "invoice" => 8, "return" => 9, _ => 10,
    };
}
