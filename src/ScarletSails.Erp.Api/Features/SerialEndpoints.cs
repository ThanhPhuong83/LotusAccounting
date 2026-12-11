using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record OpeningSerialsInput(List<string> Serials);
public sealed record WarrantyClaimInput(string? ClaimNo, DateTime ReceivedDate, long SerialId, int? PartnerId, string? Contact, string Issue,
    string? Status, string? Resolution, DateTime? ReturnedDate, decimal Cost, string? Note);

/// <summary>Serial và bảo hành (144): tra cứu serial (tình trạng, lịch sử, hạn bảo hành), serial chọn được khi xuất / trả lại, serial tồn đầu kỳ, phiếu bảo hành.</summary>
public static class SerialEndpoints
{
    private static readonly string[] ClaimStatuses = ["received", "repairing", "done", "returned", "rejected"];

    private sealed record SerialRow(long Id, string SerialNo, int ItemId, string ItemCode, string ItemName, int WarrantyMonths);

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
            var rows = (await conn.QueryAsync<SerialRow>("""
                select s.id, s.serial_no, i.id as item_id, i.code as item_code, i.name as item_name, i.warranty_months
                from serials s join items i on i.id = s.item_id
                where s.company_id = @companyId and (@itemId::int is null or s.item_id = @itemId)
                  and (@q::text is null or s.serial_no ilike '%' || @q || '%' or i.code ilike '%' || @q || '%')
                  and (exists(select 1 from trade_line_serials m where m.serial_id = s.id) or exists(select 1 from opening_serials o where o.serial_id = s.id))
                order by i.code, s.serial_no limit 5000
                """, new { companyId, itemId, q = string.IsNullOrWhiteSpace(q) ? null : q.Trim() })).ToList();
            var list = await DescribeAsync(conn, companyId, rows, DateTime.Today);
            if (!string.IsNullOrWhiteSpace(status)) list = list.Where(x => ((dynamic)x).status == status).ToList();
            return Results.Ok(list);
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
            var o = await conn.QuerySingleOrDefaultAsync<(int ItemId, decimal Quantity, bool Track, string Code)>("""
                select o.item_id, o.quantity, i.track_serial, i.code from item_openings o join items i on i.id = o.item_id
                where o.id = @id and o.company_id = @companyId for update of o
                """, new { id, companyId }, tx);
            if (o.Code is null) throw new ErpException("Không tìm thấy dòng tồn đầu kỳ.", 404);
            if (!o.Track) throw new ErpException($"Mặt hàng {o.Code} không theo dõi serial.");
            var serials = SerialRules.Normalize("Tồn đầu kỳ", input.Serials);
            if (serials.Count > o.Quantity) throw new ErpException($"{serials.Count} serial nhiều hơn số lượng tồn đầu kỳ {o.Quantity:0.###}.");
            var old = (await conn.QueryAsync<long>("select serial_id from opening_serials where opening_id = @id", new { id }, tx)).ToList();
            await conn.ExecuteAsync("delete from opening_serials where opening_id = @id", new { id }, tx);
            var now = new List<long>();
            foreach (var s in serials)
            {
                var sid = await conn.ExecuteScalarAsync<long>("""
                    insert into serials(company_id, item_id, serial_no) values (@companyId, @item, @s)
                    on conflict (company_id, item_id, serial_no) do update set serial_no = excluded.serial_no returning id
                    """, new { companyId, item = o.ItemId, s }, tx);
                await conn.ExecuteAsync("insert into opening_serials(opening_id, serial_id) values (@id, @sid)", new { id, sid }, tx);
                now.Add(sid);
            }
            await SerialStore.EnsureAsync(conn, tx, companyId, null, old.Concat(now));
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "serials", "item_openings", id, $"{serials.Count} serial");
            await tx.CommitAsync();
            return Results.Ok(new { count = serials.Count });
        }).RequirePerm(Perm.CatEdit);

        // ---- Phiếu bảo hành ----
        g.MapGet("/warranty-claims", async (HttpContext ctx, Db db, DateTime? from, DateTime? to, string? status) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select c.*, s.serial_no, i.id as item_id, i.code as item_code, i.name as item_name, p.code as partner_code, p.name as partner_name
                from warranty_claims c join serials s on s.id = c.serial_id join items i on i.id = s.item_id left join partners p on p.id = c.partner_id
                where c.company_id = @companyId and (@from::date is null or c.received_date >= @from::date) and (@to::date is null or c.received_date <= @to::date)
                  and (@status::text is null or c.status = @status)
                order by c.received_date desc, c.claim_no desc
                """, new { companyId = ctx.CompanyId(), from = from?.Date, to = to?.Date, status = string.IsNullOrWhiteSpace(status) ? null : status }));
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/warranty-claims", async (HttpContext ctx, Db db, WarrantyClaimInput input) =>
            Results.Ok(new { id = await SaveClaimAsync(db, ctx.CompanyId(), ctx.UserId(), null, input) })).RequirePerm(Perm.VoucherEdit);
        g.MapPut("/warranty-claims/{id:int}", async (HttpContext ctx, Db db, int id, WarrantyClaimInput input) =>
            Results.Ok(new { id = await SaveClaimAsync(db, ctx.CompanyId(), ctx.UserId(), id, input) })).RequirePerm(Perm.VoucherEdit);
        g.MapDelete("/warranty-claims/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("delete from warranty_claims where id = @id and company_id = @companyId", new { id, companyId = ctx.CompanyId() });
            if (n == 0) throw new ErpException("Không tìm thấy phiếu bảo hành.", 404);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "delete", "warranty-claim", id);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);
    }

    /// <summary>
    /// Phiếu bảo hành: serial của đơn vị; còn bảo hành hay không xét theo ngày nhận với hạn bảo hành của lần bán gần nhất (lưu lại lúc lập / sửa);
    /// khách hàng mặc định là khách đã mua.
    /// </summary>
    private static async Task<int> SaveClaimAsync(Db db, int companyId, int userId, int? id, WarrantyClaimInput i)
    {
        if (string.IsNullOrWhiteSpace(i.Issue)) throw new ErpException("Chưa nhập tình trạng / lỗi khách báo.");
        var status = string.IsNullOrWhiteSpace(i.Status) ? "received" : i.Status.Trim();
        if (!ClaimStatuses.Contains(status)) throw new ErpException("Trạng thái phiếu bảo hành không hợp lệ.");
        if (i.Cost < 0) throw new ErpException("Chi phí không được âm.");
        if (i.ReturnedDate is DateTime rd && rd.Date < i.ReceivedDate.Date) throw new ErpException("Ngày trả khách không được trước ngày nhận.");
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var serial = await conn.QuerySingleOrDefaultAsync<SerialRow>("""
            select s.id, s.serial_no, i.id as item_id, i.code as item_code, i.name as item_name, i.warranty_months
            from serials s join items i on i.id = s.item_id where s.id = @sid and s.company_id = @companyId
            """, new { sid = i.SerialId, companyId }, tx) ?? throw new ErpException("Serial không thuộc đơn vị đang làm việc.");
        var moves = await SerialStore.MovesAsync(conn, tx, [serial.Id]);
        var (_, st) = SerialRules.Walk(serial.SerialNo, (moves.GetValueOrDefault(serial.Id) ?? []).Where(m => m.Date <= i.ReceivedDate.Date));
        var until = SerialRules.WarrantyUntil(st.LastSale);
        var inWarranty = until is DateTime u && u >= i.ReceivedDate.Date;
        var partner = i.PartnerId ?? st.LastSale?.PartnerId;
        if (partner is int pid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where id = @pid and company_id = @companyId)", new { pid, companyId }, tx))
            throw new ErpException("Khách hàng không thuộc đơn vị đang làm việc.");
        var no = i.ClaimNo?.Trim();
        if (string.IsNullOrEmpty(no) && id is null)
        {
            var seq = await conn.ExecuteScalarAsync<int>("""
                insert into voucher_sequences(company_id, voucher_type, period, last_no) values (@companyId, 'BH', @p, 1)
                on conflict (company_id, voucher_type, period) do update set last_no = voucher_sequences.last_no + 1 returning last_no
                """, new { companyId, p = i.ReceivedDate.ToString("yyMM") }, tx);
            no = VoucherRules.FormatNumber("BH", i.ReceivedDate, seq);
        }
        if (string.IsNullOrEmpty(no)) throw new ErpException("Chưa nhập số phiếu bảo hành.");
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warranty_claims where company_id = @companyId and claim_no = @no and id <> coalesce(@id, 0))",
                new { companyId, no, id }, tx))
            throw new ErpException($"Số phiếu {no} đã có.");
        var p = new
        {
            companyId, userId, id, no, received = i.ReceivedDate.Date, sid = serial.Id, partner, contact = Clean(i.Contact), issue = i.Issue.Trim(), status,
            inWarranty, until, resolution = Clean(i.Resolution), returned = i.ReturnedDate?.Date, i.Cost, note = Clean(i.Note),
        };
        int rid;
        if (id is int eid)
        {
            var n = await conn.ExecuteAsync("""
                update warranty_claims set claim_no = @no, received_date = @received, serial_id = @sid, partner_id = @partner, contact = @contact, issue = @issue,
                    status = @status, in_warranty = @inWarranty, warranty_until = @until, resolution = @resolution, returned_date = @returned, cost = @Cost,
                    note = @note, updated_by = @userId, updated_at = now()
                where id = @id and company_id = @companyId
                """, p, tx);
            if (n == 0) throw new ErpException("Không tìm thấy phiếu bảo hành.", 404);
            rid = eid;
        }
        else
            rid = await conn.ExecuteScalarAsync<int>("""
                insert into warranty_claims(company_id, claim_no, received_date, serial_id, partner_id, contact, issue, status, in_warranty, warranty_until,
                    resolution, returned_date, cost, note, created_by)
                values (@companyId, @no, @received, @sid, @partner, @contact, @issue, @status, @inWarranty, @until, @resolution, @returned, @Cost, @note, @userId)
                returning id
                """, p, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, id is null ? "create" : "update", "warranty-claim", rid, $"{no} {serial.SerialNo} {status}");
        await tx.CommitAsync();
        return rid;
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
