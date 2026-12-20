using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record OpeningSerialsInput(List<string> Serials);
/// <summary>Phiếu dịch vụ (144, mở rộng 146): thiết bị theo serial hoặc mặt hàng (hoặc theo hợp đồng), loại, kỹ thuật viên, ưu tiên, hạn xử lý, tiền công.</summary>
public sealed record WarrantyClaimInput(string? ClaimNo, DateTime ReceivedDate, long? SerialId, int? PartnerId, string? Contact, string Issue,
    string? Status, string? Resolution, DateTime? ReturnedDate, decimal Cost, string? Note, string? Kind = null, int? ItemId = null, int? TechnicianId = null,
    string? Priority = null, DateTime? DueDate = null, int? ContractId = null, DateTime? PlannedDate = null, decimal LaborAmount = 0);

/// <summary>Serial và bảo hành (144): tra cứu serial (tình trạng, lịch sử, hạn bảo hành), serial chọn được khi xuất / trả lại, serial tồn đầu kỳ, phiếu bảo hành.</summary>
public static class SerialEndpoints
{
    private static readonly string[] ClaimStatuses = ["received", "repairing", "done", "returned", "rejected"];
    private static readonly string[] ClaimKinds = ["warranty", "repair", "maintenance", "install"];
    private static readonly string[] Priorities = ["low", "normal", "high", "urgent"];

    private sealed record SerialRow(long Id, string SerialNo, int ItemId, string ItemCode, string ItemName, int WarrantyMonths);
    private sealed record ClaimPrintRow(string No, string Kind, DateTime Received, string Priority, string Status, string? Customer, string? CustomerAddress,
        string? CustomerPhone, string? Contact, string? ItemCode, string? ItemName, string? SerialNo, string Coverage, DateTime? WarrantyUntil, string? ContractCode,
        string? ContractName, DateTime? PlannedDate, string Issue, string? Technician, DateTime? DueDate, string? Resolution, DateTime? ReturnedDate, decimal Labor,
        decimal Cost, string? Note, string? Maker);

    /// <summary>Tình trạng của danh sách serial: kho đang giữ / đã bán cho ai, ngày bán, hạn bảo hành.</summary>
    private static async Task<List<object>> DescribeAsync(System.Data.IDbConnection conn, int companyId, List<SerialRow> serials, DateTime today)
    {
        var moves = await SerialStore.MovesAsync(conn, null, serials.Select(s => s.Id).ToArray());
        var wh = (await conn.QueryAsync<(int Id, string Code)>("select id, code from warehouses where company_id = @companyId", new { companyId })).ToDictionary(x => x.Id, x => x.Code);
        var partners = (await conn.QueryAsync<(int Id, string Name)>("select id, name from partners where company_id = @companyId", new { companyId })).ToDictionary(x => x.Id, x => x.Name);
        return serials.Select(s =>
        {
            var (err, st) = SerialRules.Walk(s.SerialNo, moves.GetValueOrDefault(s.Id) ?? []);
            var until = SerialRules.WarrantyUntil(st.LastSale);
            var status = st.Last is null ? "new" : st.InStock ? "in_stock" : st.LastSale is not null && st.Last == st.LastSale ? "sold"
                : st.Last.VoucherType == "TM" ? "returned_supplier" : "issued";
            return (object)new
            {
                id = s.Id, serial_no = s.SerialNo, item_id = s.ItemId, item_code = s.ItemCode, item_name = s.ItemName, status,
                warehouse_id = st.Warehouse, warehouse_code = st.Warehouse is int w && wh.TryGetValue(w, out var wc) ? wc : null,
                last_doc = st.Last?.Doc, last_voucher_id = st.Last?.VoucherId is long lv && lv > 0 ? lv : (long?)null,
                customer_id = st.LastSale?.PartnerId, customer_name = st.LastSale?.PartnerId is int pid && partners.TryGetValue(pid, out var pn) ? pn : null,
                sale_date = st.LastSale?.Date, sale_doc = st.LastSale?.Doc, warranty_until = until,
                in_warranty = until is DateTime u && u >= today.Date, error = err,
            };
        }).ToList();
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("").RequireAuthorization().CompanyScope();

        // Tra cứu serial: theo mặt hàng / chuỗi serial; status: in_stock | sold | issued | returned_supplier.
        g.MapGet("/serials", async (HttpContext ctx, Db db, int? itemId, string? q, string? status) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            // Tình trạng tính từ các lần nhập / xuất nên lọc sau khi đọc: đọc từng đợt tới khi đủ số dòng trả về (không lọc trên 5.000 dòng đầu).
            const int Max = 5000;
            var list = new List<object>();
            for (var offset = 0; list.Count < Max; offset += Max)
            {
                var rows = (await conn.QueryAsync<SerialRow>("""
                select s.id, s.serial_no, i.id as item_id, i.code as item_code, i.name as item_name, i.warranty_months
                from serials s join items i on i.id = s.item_id
                where s.company_id = @companyId and (@itemId::int is null or s.item_id = @itemId)
                  and (@q::text is null or s.serial_no ilike '%' || @q || '%' or i.code ilike '%' || @q || '%')
                  and (exists(select 1 from trade_line_serials m where m.serial_id = s.id) or exists(select 1 from opening_serials o where o.serial_id = s.id))
                order by i.code, s.serial_no, s.id limit @Max offset @offset
                """, new { companyId, itemId, q = string.IsNullOrWhiteSpace(q) ? null : q.Trim(), Max, offset })).ToList();
                var part = await DescribeAsync(conn, companyId, rows, DateTime.Today);
                list.AddRange(string.IsNullOrWhiteSpace(status) ? part : part.Where(x => ((dynamic)x).status == status));
                if (rows.Count < Max) break;
            }
            return Results.Ok(list.Take(Max));
        }).RequirePerm(Perm.VoucherView);

        // Lịch sử một serial: các lần nhập / xuất / chuyển (kể cả chứng từ chưa ghi sổ), phiếu bảo hành.
        g.MapGet("/serials/{id:long}", async (HttpContext ctx, Db db, long id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var row = await conn.QuerySingleOrDefaultAsync<SerialRow>("""
                select s.id, s.serial_no, i.id as item_id, i.code as item_code, i.name as item_name, i.warranty_months
                from serials s join items i on i.id = s.item_id where s.id = @id and s.company_id = @companyId
                """, new { id, companyId }) ?? throw new ErpException("Không tìm thấy serial.", 404);
            var info = (await DescribeAsync(conn, companyId, [row], DateTime.Today))[0];
            var history = await conn.QueryAsync("""
                select v.id as voucher_id, v.voucher_type, v.voucher_no, v.posting_date, v.status, v.is_delivery, p.name as partner_name,
                       w.code as warehouse_code, w2.code as to_warehouse_code, m.warranty_months
                from trade_line_serials m join trade_lines t on t.id = m.trade_line_id join vouchers v on v.id = t.voucher_id
                left join partners p on p.id = v.partner_id left join warehouses w on w.id = t.warehouse_id left join warehouses w2 on w2.id = t.to_warehouse_id
                where m.serial_id = @id
                union all
                select null, 'DK', 'Tồn đầu kỳ', null, 'posted', false, null, w.code, null, null
                from opening_serials s join item_openings o on o.id = s.opening_id join warehouses w on w.id = o.warehouse_id where s.serial_id = @id
                order by 4 nulls first, 1
                """, new { id });
            var claims = await conn.QueryAsync("""
                select id, claim_no, received_date, status, issue, resolution, in_warranty from warranty_claims where serial_id = @id order by received_date desc
                """, new { id });
            return Results.Ok(new { info, history, claims });
        }).RequirePerm(Perm.VoucherView);

        // Serial chọn được trên dòng chứng từ: out = đang ở kho xuất tới ngày; return = đã bán (cho khách) chưa trả lại. Bỏ chứng từ đang sửa.
        g.MapGet("/serials/available", async (HttpContext ctx, Db db, int itemId, int? warehouseId, DateTime? date, long? voucherId, string? mode, int? partnerId) =>
        {
            var companyId = ctx.CompanyId();
            var day = (date ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            var ids = (await conn.QueryAsync<(long Id, string No)>(
                "select id, serial_no from serials where company_id = @companyId and item_id = @itemId order by serial_no", new { companyId, itemId })).ToList();
            var moves = await SerialStore.MovesAsync(conn, null, ids.Select(x => x.Id).ToArray(), voucherId);
            var result = new List<string>();
            foreach (var (sid, no) in ids)
            {
                var (_, st) = SerialRules.Walk(no, (moves.GetValueOrDefault(sid) ?? []).Where(m => m.Date <= day));
                if (mode == "return" ? !st.InStock && st.LastSale is not null && (partnerId is null || st.LastSale.PartnerId == partnerId)
                                     : st.InStock && (warehouseId is null || st.Warehouse == warehouseId))
                    result.Add(no);
            }
            return Results.Ok(result);
        }).RequirePerm(Perm.VoucherView);

        // Giấy bảo hành của một serial đã bán: theo chứng từ bán gần nhất (hoá đơn / phiếu giao) của serial.
        g.MapGet("/serials/{id:long}/warranty-pdf", async (HttpContext ctx, Db db, long id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var no = await conn.ExecuteScalarAsync<string?>("select serial_no from serials where id = @id and company_id = @companyId", new { id, companyId })
                     ?? throw new ErpException("Không tìm thấy serial.", 404);
            var (_, st) = SerialRules.Walk(no, (await SerialStore.MovesAsync(conn, null, [id])).GetValueOrDefault(id) ?? []);
            if (st.LastSale is not { } sale || st.Last != sale) throw new ErpException($"Serial {no} chưa bán cho khách (hoặc khách đã trả lại) — không in giấy bảo hành.");
            var h = await conn.QuerySingleAsync<(string Type, string VoucherNo, string? Maker)>(
                "select v.voucher_type, v.voucher_no, u.full_name from vouchers v left join users u on u.id = v.created_by where v.id = @vid",
                new { vid = sale.VoucherId });
            var lines = await PrintEndpoints.WarrantyLinesAsync(conn, sale.VoucherId, id);
            if (lines.Count == 0) throw new ErpException($"Serial {no} bán không kèm thời hạn bảo hành.");
            var doc = await PrintEndpoints.WarrantyDocAsync(conn, companyId, h.VoucherNo, h.Type == "HD" ? "Hoá đơn bán hàng" : "Phiếu giao hàng", sale.Date,
                sale.PartnerId, h.Maker, lines);
            return Results.File(VoucherPrint.WarrantyCard(doc), Pdf.ContentType, $"Bao_hanh_{no}.pdf");
        }).RequirePerm(Perm.VoucherView);

        // ---- Serial tồn đầu kỳ ----
        g.MapGet("/item-openings/{id:int}/serials", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync<string>("""
                select s.serial_no from opening_serials x join serials s on s.id = x.serial_id join item_openings o on o.id = x.opening_id
                where x.opening_id = @id and o.company_id = @companyId order by s.serial_no
                """, new { id, companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.CatView);

        g.MapPut("/item-openings/{id:int}/serials", async (HttpContext ctx, Db db, int id, OpeningSerialsInput input) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var item = await conn.QuerySingleOrDefaultAsync<(string Code, bool Track)>(
                "select i.code, i.track_serial from item_openings o join items i on i.id = o.item_id where o.id = @id and o.company_id = @companyId", new { id, companyId }, tx);
            if (item.Code is not null && !item.Track) throw new ErpException($"Mặt hàng {item.Code} không theo dõi serial.");
            var count = await SerialStore.SetOpeningAsync(conn, tx, companyId, id, input.Serials, "Tồn đầu kỳ");
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "serials", "item_openings", id, $"{count} serial");
            await tx.CommitAsync();
            return Results.Ok(new { count });
        }).RequirePerm(Perm.CatEdit);

        // ---- Phiếu bảo hành ----
        g.MapGet("/warranty-claims", async (HttpContext ctx, Db db, DateTime? from, DateTime? to, string? status, string? kind) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select c.*, s.serial_no, i.code as item_code, i.name as item_name, p.code as partner_code, p.name as partner_name,
                       t.code as technician_code, t.name as technician_name, sc.code as contract_code,
                       -- Linh kiện xuất (giá vốn phiếu xuất kho) và doanh thu hoá đơn tính phí lập theo phiếu (146).
                       coalesce((select sum(tl.cost_amount) from vouchers v join trade_lines tl on tl.voucher_id = v.id
                                 where v.service_ticket_id = c.id and v.voucher_type = 'XK' and v.status = 'posted'), 0) as parts_cost,
                       coalesce((select sum(tl.net_vnd) from vouchers v join trade_lines tl on tl.voucher_id = v.id
                                 where v.service_ticket_id = c.id and v.voucher_type = 'HD' and v.status = 'posted'), 0) as revenue,
                       (select string_agg(v.voucher_no, ', ' order by v.voucher_no) from vouchers v where v.service_ticket_id = c.id) as vouchers,
                       c.status not in ('done', 'returned', 'rejected') and c.due_date < current_date as overdue
                from warranty_claims c left join serials s on s.id = c.serial_id left join items i on i.id = coalesce(s.item_id, c.item_id)
                left join partners p on p.id = c.partner_id left join partners t on t.id = c.technician_id left join service_contracts sc on sc.id = c.contract_id
                where c.company_id = @companyId and (@from::date is null or c.received_date >= @from::date) and (@to::date is null or c.received_date <= @to::date)
                  and (@status::text is null or c.status = @status
                       or @status in ('open', 'overdue') and c.status not in ('done', 'returned', 'rejected') and (@status = 'open' or c.due_date < current_date))
                  and (@kind::text is null or c.kind = @kind)
                order by received_date desc, claim_no desc
                """, new { companyId = ctx.CompanyId(), status = string.IsNullOrWhiteSpace(status) ? null : status, kind = string.IsNullOrWhiteSpace(kind) ? null : kind,
                    // Đang mở / quá hạn hạn xử lý (việc cần làm): mọi ngày nhận — phiếu tồn từ năm trước vẫn hiện.
                    from = status is "open" or "overdue" ? null : from?.Date, to = status is "open" or "overdue" ? null : to?.Date }));
        }).RequirePerm(Perm.VoucherView);

        // In phiếu dịch vụ (A4): khách ký nhận khi tiếp nhận và khi trả thiết bị.
        g.MapGet("/warranty-claims/{id:int}/pdf", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var c = await conn.QuerySingleOrDefaultAsync<ClaimPrintRow>("""
                select c.claim_no as "No", c.kind as "Kind", c.received_date::timestamp as "Received", c.priority as "Priority", c.status as "Status",
                       p.name as "Customer", p.address as "CustomerAddress", p.phone as "CustomerPhone", c.contact as "Contact",
                       i.code as "ItemCode", i.name as "ItemName", s.serial_no as "SerialNo", c.coverage as "Coverage", c.warranty_until::timestamp as "WarrantyUntil",
                       sc.code as "ContractCode", sc.name as "ContractName", c.planned_date::timestamp as "PlannedDate", c.issue as "Issue", t.name as "Technician",
                       c.due_date::timestamp as "DueDate", c.resolution as "Resolution", c.returned_date::timestamp as "ReturnedDate", c.labor_amount as "Labor",
                       c.cost as "Cost", c.note as "Note", u.full_name as "Maker"
                from warranty_claims c left join serials s on s.id = c.serial_id left join items i on i.id = coalesce(s.item_id, c.item_id)
                left join partners p on p.id = c.partner_id left join partners t on t.id = c.technician_id left join service_contracts sc on sc.id = c.contract_id
                left join users u on u.id = c.created_by
                where c.id = @id and c.company_id = @companyId
                """, new { id, companyId }) ?? throw new ErpException("Không tìm thấy phiếu dịch vụ.", 404);
            var company = await conn.QuerySingleAsync<PrintCompany>("""
                select name as "Name", address as "Address", tax_code as "TaxCode", director as "Director", chief_accountant as "ChiefAccountant",
                       cashier as "Cashier" from companies where id = @companyId
                """, new { companyId });
            var parts = (await conn.QueryAsync<ServiceTicketPart>("""
                select i.code as "ItemCode", i.name as "ItemName", i.unit as "Unit", tl.quantity as "Quantity", v.voucher_no as "VoucherNo"
                from vouchers v join trade_lines tl on tl.voucher_id = v.id join items i on i.id = tl.item_id
                where v.service_ticket_id = @id and v.voucher_type = 'XK' order by v.voucher_date, v.voucher_no, tl.line_no
                """, new { id })).ToList();
            var invoices = (await conn.QueryAsync<(string No, decimal Amount)>("""
                select voucher_no, total_amount_vnd from vouchers where service_ticket_id = @id and voucher_type = 'HD' order by voucher_date, voucher_no
                """, new { id })).ToList();
            var pdf = VoucherPrint.ServiceTicket(new ServiceTicketDoc(company, c.No, c.Kind, c.Received, c.Priority, c.Status, c.Customer, c.CustomerAddress,
                c.CustomerPhone, c.Contact, c.ItemCode, c.ItemName, c.SerialNo, c.Coverage, c.WarrantyUntil, c.ContractCode, c.ContractName, c.PlannedDate, c.Issue,
                c.Technician, c.DueDate, c.Resolution, c.ReturnedDate, c.Labor, c.Cost, c.Note, parts, invoices, c.Maker));
            return Results.File(pdf, Pdf.ContentType, $"Phieu_dich_vu_{c.No}.pdf");
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/warranty-claims", async (HttpContext ctx, Db db, WarrantyClaimInput input) =>
            Results.Ok(new { id = await SaveClaimAsync(db, ctx.CompanyId(), ctx.UserId(), null, input) })).RequirePerm(Perm.VoucherEdit);
        g.MapPut("/warranty-claims/{id:int}", async (HttpContext ctx, Db db, int id, WarrantyClaimInput input) =>
            Results.Ok(new { id = await SaveClaimAsync(db, ctx.CompanyId(), ctx.UserId(), id, input) })).RequirePerm(Perm.VoucherEdit);
        g.MapDelete("/warranty-claims/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await OwnRecord.EnsureAsync(conn, null, "warranty_claims", id, ctx.CompanyId(), "Không tìm thấy phiếu bảo hành.");
            if (await conn.ExecuteScalarAsync<string?>("select string_agg(voucher_no, ', ') from vouchers where service_ticket_id = @id", new { id }) is string vs)
                throw new ErpException($"Phiếu dịch vụ đã có chứng từ {vs} — xoá chứng từ (hoặc bỏ gắn phiếu) trước.", 409);
            var n = await conn.ExecuteAsync("delete from warranty_claims where id = @id and company_id = @companyId", new { id, companyId = ctx.CompanyId() });
            if (n == 0) throw new ErpException("Không tìm thấy phiếu bảo hành.", 404);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "delete", "warranty-claim", id);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);
    }

    /// <summary>
    /// Phiếu dịch vụ: thiết bị theo serial (hoặc mặt hàng / hợp đồng). Diện chi trả theo ngày nhận: còn bảo hành (lần bán gần nhất) → bảo hành; thiết bị thuộc hợp đồng
    /// dịch vụ còn hiệu lực (hoặc phiếu bảo trì theo hợp đồng) → theo hợp đồng; còn lại → tính phí. Khách hàng mặc định là khách đã mua / khách của hợp đồng.
    /// </summary>
    private static async Task<int> SaveClaimAsync(Db db, int companyId, int userId, int? id, WarrantyClaimInput i)
    {
        if (string.IsNullOrWhiteSpace(i.Issue)) throw new ErpException("Chưa nhập tình trạng / yêu cầu của khách.");
        var status = string.IsNullOrWhiteSpace(i.Status) ? "received" : i.Status.Trim();
        if (!ClaimStatuses.Contains(status)) throw new ErpException("Trạng thái phiếu dịch vụ không hợp lệ.");
        var kind = string.IsNullOrWhiteSpace(i.Kind) ? "warranty" : i.Kind.Trim();
        if (!ClaimKinds.Contains(kind)) throw new ErpException("Loại phiếu dịch vụ không hợp lệ.");
        var priority = string.IsNullOrWhiteSpace(i.Priority) ? "normal" : i.Priority.Trim();
        if (!Priorities.Contains(priority)) throw new ErpException("Mức ưu tiên không hợp lệ.");
        if (i.Cost < 0 || i.LaborAmount < 0) throw new ErpException("Chi phí, tiền công không được âm.");
        if (i.ReturnedDate is DateTime rd && rd.Date < i.ReceivedDate.Date) throw new ErpException("Ngày trả khách không được trước ngày nhận.");
        if (i.DueDate is DateTime dd && dd.Date < i.ReceivedDate.Date) throw new ErpException("Hạn xử lý không được trước ngày nhận.");
        if (i.SerialId is null && i.ItemId is null && i.ContractId is null) throw new ErpException("Chọn serial, mặt hàng hoặc hợp đồng dịch vụ của phiếu.");
        if (kind == "warranty" && i.SerialId is null) throw new ErpException("Phiếu bảo hành cần serial của thiết bị.");
        if (i.PlannedDate is not null && (kind != "maintenance" || i.ContractId is null)) throw new ErpException("Kỳ bảo trì chỉ ghi ở phiếu bảo trì theo hợp đồng.");
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        SerialRow? serial = null;
        DateTime? until = null;
        int? buyer = null;
        if (i.SerialId is long sidIn)
        {
            serial = await conn.QuerySingleOrDefaultAsync<SerialRow>("""
                select s.id, s.serial_no, i.id as item_id, i.code as item_code, i.name as item_name, i.warranty_months
                from serials s join items i on i.id = s.item_id where s.id = @sid and s.company_id = @companyId
                """, new { sid = sidIn, companyId }, tx) ?? throw new ErpException("Serial không thuộc đơn vị đang làm việc.");
            var moves = await SerialStore.MovesAsync(conn, tx, [serial.Id]);
            var (_, st) = SerialRules.Walk(serial.SerialNo, (moves.GetValueOrDefault(serial.Id) ?? []).Where(m => m.Date <= i.ReceivedDate.Date));
            until = SerialRules.WarrantyUntil(st.LastSale);
            buyer = st.LastSale?.PartnerId;
        }
        var itemId = serial?.ItemId ?? i.ItemId;
        if (serial is null && i.ItemId is int iid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from items where id = @iid and company_id = @companyId)", new { iid, companyId }, tx))
            throw new ErpException("Mặt hàng không thuộc đơn vị đang làm việc.");
        // Hợp đồng: chọn trên phiếu, hoặc tự tìm hợp đồng còn hiệu lực có serial này.
        var contractId = i.ContractId ?? (serial is null ? null : await conn.ExecuteScalarAsync<int?>("""
            select c.id from service_contracts c join service_contract_serials x on x.contract_id = c.id
            where x.serial_id = @sid and c.company_id = @companyId and c.is_active and @d::date between c.start_date and c.end_date order by c.start_date desc limit 1
            """, new { sid = serial.Id, companyId, d = i.ReceivedDate.Date }, tx));
        int? contractPartner = null;
        var contractActive = false;
        if (contractId is int cid)
        {
            var c = await conn.QuerySingleOrDefaultAsync<(int PartnerId, DateTime Start, DateTime End, bool Active)>(
                "select partner_id, start_date::timestamp, end_date::timestamp, is_active from service_contracts where id = @cid and company_id = @companyId",
                new { cid, companyId }, tx);
            if (c.PartnerId == 0) throw new ErpException("Hợp đồng dịch vụ không thuộc đơn vị đang làm việc.");
            contractPartner = c.PartnerId;
            var day = (i.PlannedDate ?? i.ReceivedDate).Date;
            contractActive = c.Active && day >= c.Start && day <= c.End;
            if (i.ContractId is not null && serial is not null && !await conn.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from service_contract_serials where contract_id = @cid and serial_id = @sid)", new { cid, sid = serial.Id }, tx)
                && await conn.ExecuteScalarAsync<bool>("select exists(select 1 from service_contract_serials where contract_id = @cid)", new { cid }, tx))
                throw new ErpException($"Serial {serial.SerialNo} không thuộc hợp đồng dịch vụ đã chọn.");
        }
        var inWarranty = until is DateTime u && u >= i.ReceivedDate.Date;
        var coverage = kind == "maintenance" && contractActive ? "contract" : inWarranty ? "warranty" : contractActive ? "contract" : "paid";
        var partner = i.PartnerId ?? buyer ?? contractPartner;
        if (partner is int pid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where id = @pid and company_id = @companyId)", new { pid, companyId }, tx))
            throw new ErpException("Khách hàng không thuộc đơn vị đang làm việc.");
        if (i.TechnicianId is int tid && !await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from partners where id = @tid and company_id = @companyId and is_employee)", new { tid, companyId }, tx))
            throw new ErpException("Kỹ thuật viên phải là đối tượng được đánh dấu nhân viên.");
        var no = i.ClaimNo?.Trim();
        if (string.IsNullOrEmpty(no) && id is null)
        {
            var seq = await conn.ExecuteScalarAsync<int>("""
                insert into voucher_sequences(company_id, voucher_type, period, last_no) values (@companyId, 'BH', @p, 1)
                on conflict (company_id, voucher_type, period) do update set last_no = voucher_sequences.last_no + 1 returning last_no
                """, new { companyId, p = i.ReceivedDate.ToString("yyMM") }, tx);
            no = VoucherRules.FormatNumber("BH", i.ReceivedDate, seq);
        }
        if (string.IsNullOrEmpty(no)) throw new ErpException("Chưa nhập số phiếu.");
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warranty_claims where company_id = @companyId and claim_no = @no and id <> coalesce(@id, 0))",
                new { companyId, no, id }, tx))
            throw new ErpException($"Số phiếu {no} đã có.");
        if (i.PlannedDate is DateTime pd && await conn.ExecuteScalarAsync<string?>(
                "select claim_no from warranty_claims where contract_id = @contractId and planned_date = @pd::date and id <> coalesce(@id, 0)",
                new { contractId, pd = pd.Date, id }, tx) is string dup)
            throw new ErpException($"Kỳ bảo trì {pd.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)} của hợp đồng đã có phiếu {dup}.");
        var p = new
        {
            companyId, userId, id, no, received = i.ReceivedDate.Date, sid = serial?.Id, itemId = serial is null ? itemId : null, partner, contact = Clean(i.Contact),
            issue = i.Issue.Trim(), status, inWarranty, until, resolution = Clean(i.Resolution), returned = i.ReturnedDate?.Date, i.Cost, note = Clean(i.Note),
            kind, tech = i.TechnicianId, priority, due = i.DueDate?.Date, contractId, planned = i.PlannedDate?.Date, labor = i.LaborAmount, coverage,
        };
        int rid;
        if (id is int eid)
        {
            var n = await conn.ExecuteAsync("""
                update warranty_claims set claim_no = @no, received_date = @received, serial_id = @sid, item_id = @itemId, partner_id = @partner, contact = @contact,
                    issue = @issue, status = @status, in_warranty = @inWarranty, warranty_until = @until, resolution = @resolution, returned_date = @returned,
                    cost = @Cost, note = @note, kind = @kind, technician_id = @tech, priority = @priority, due_date = @due, contract_id = @contractId,
                    planned_date = @planned, labor_amount = @labor, coverage = @coverage, updated_by = @userId, updated_at = now()
                where id = @id and company_id = @companyId
                """, p, tx);
            if (n == 0) throw new ErpException("Không tìm thấy phiếu dịch vụ.", 404);
            rid = eid;
        }
        else
            rid = await conn.ExecuteScalarAsync<int>("""
                insert into warranty_claims(company_id, claim_no, received_date, serial_id, item_id, partner_id, contact, issue, status, in_warranty, warranty_until,
                    resolution, returned_date, cost, note, kind, technician_id, priority, due_date, contract_id, planned_date, labor_amount, coverage, created_by)
                values (@companyId, @no, @received, @sid, @itemId, @partner, @contact, @issue, @status, @inWarranty, @until, @resolution, @returned, @Cost, @note,
                    @kind, @tech, @priority, @due, @contractId, @planned, @labor, @coverage, @userId)
                returning id
                """, p, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, id is null ? "create" : "update", "warranty-claim", rid, $"{no} {kind} {serial?.SerialNo} {status}");
        await tx.CommitAsync();
        return rid;
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
