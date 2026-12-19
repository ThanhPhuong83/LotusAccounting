using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record DmsAssignInput(List<long>? VoucherIds, int UserId, DateTime? PlanDate, string? Note);
/// <param name="Received">Số khách nhận theo đơn vị tính của dòng (thùng, chai…).</param>
public sealed record DmsConfirmLine(int LineNo, decimal Received, int? ReasonId, string? Note);
public sealed record DmsConfirmInput(Guid ClientId, string? Receiver, string? Note, List<DmsConfirmLine>? Lines, DateTimeOffset? At = null);
public sealed record DmsDeliveryReturnLine(int LineNo, List<string>? Serials);
public sealed record DmsDeliveryReturnInput(DateTime? Date, List<DmsDeliveryReturnLine>? Lines);

/// <summary>
/// Giao hàng điểm bán (318). Văn phòng (theo khu vực phụ trách) giao phiếu giao hàng / hoá đơn bán kiêm xuất kho cho người giao; người giao (quyền dms.deliver)
/// xác nhận trên điện thoại số khách nhận, lý do giao thiếu, người nhận, ảnh. Phiếu giao chưa lập hoá đơn: hoá đơn lập theo số đã nhận, phần thiếu nhập lại kho
/// bằng phiếu nhập gắn dòng phiếu giao (Nợ 15x / Có 157). Đã có hoá đơn: phần thiếu thành đề nghị trả hàng để văn phòng lập phiếu hàng bán bị trả lại.
/// </summary>
public static class DmsDeliveryEndpoints
{
    /// <summary>Chứng từ giao được cho người giao: của điểm bán, đã ghi sổ, còn nguyên hàng (phiếu giao chưa lập hoá đơn; hoá đơn kiêm xuất kho, không phải bán trên xe).</summary>
    private const string Candidate = """
        (v.status = 'posted' and exists(select 1 from dms_outlets o0 where o0.partner_id = v.partner_id)
        and (v.voucher_type = 'XK' and v.is_delivery
             and not exists(select 1 from trade_lines t0 where t0.voucher_id = v.id
                            and exists(select 1 from trade_lines b join vouchers bv on bv.id = b.voucher_id
                                       where b.delivery_line_id = t0.id or (b.source_line_id = t0.id and bv.voucher_type = 'NK' and bv.is_delivery)))
          or v.voucher_type = 'HD' and not v.price_only
             and not exists(select 1 from trade_lines t0 where t0.voucher_id = v.id and (t0.delivery_line_id is not null
                            or exists(select 1 from trade_lines b join vouchers bv on bv.id = b.voucher_id where b.source_line_id = t0.id and bv.voucher_type = 'TL')))
             and not exists(select 1 from dms_visits dv0 where dv0.invoice_id = v.id))
        and exists(select 1 from trade_lines t0 join items i0 on i0.id = t0.item_id where t0.voucher_id = v.id and i0.item_type <> 'service' and t0.quantity > 0))
        """;

    /// <summary>Số lô của dòng (bí danh t): ghi trên dòng, hoặc của lô nhập / tồn đầu kỳ được chọn xuất.</summary>
    private const string LotSql = "coalesce(t.lot_no, (select s.lot_no from trade_lines s where s.id = t.source_line_id), (select o.lot_no from item_openings o where o.id = t.source_opening_id))";

    private const string LineSql = $"""
        select t.voucher_id, t.line_no, t.id as trade_line_id, t.item_id, i.code, i.name, coalesce(t.uom, i.unit) as unit,
               round(t.quantity / coalesce(t.uom_factor, 1), 3) as shipped, {LotSql} as lot_no,
               (select string_agg(s.serial_no, ', ' order by s.serial_no) from trade_line_serials m join serials s on s.id = m.serial_id where m.trade_line_id = t.id) as serials
        from trade_lines t join items i on i.id = t.item_id
        where t.voucher_id = any(@ids) and i.item_type <> 'service' and t.quantity > 0 order by t.voucher_id, t.line_no
        """;

    private sealed record Head(int Id, string Status, long VoucherId, int UserId, Guid? ClientId, string VoucherNo, string VoucherType, string VoucherStatus, int PartnerId, string PartnerName,
        int? AreaId, DateTime PostingDate, long? ReturnVoucherId);

    private sealed record ShipLine(int LineNo, long TradeLineId, int ItemId, string Code, decimal Quantity, decimal Factor, string? LotNo);

    private sealed record ShortLine(int LineNo, long TradeLineId, int ItemId, string Code, decimal Missing, int? BinId, bool TrackSerial, string? Serials);

    private sealed record Person(int Id, string Username, string? FullName);

    public static void Map(RouteGroupBuilder api)
    {
        MapOffice(api.MapGroup("/dms/deliveries").RequireAuthorization().CompanyScope());
        MapPhone(api.MapGroup("/dms/deliver").RequireAuthorization().CompanyScope());
    }

    // ---------------------------------------------------------------- văn phòng

    private static void MapOffice(RouteGroupBuilder g)
    {
        // view: new = chờ phân người giao, assigned = đang giao, confirmed = đã xác nhận, diff = giao thiếu chưa xử lý (chưa nhập lại kho / chưa lập phiếu trả lại).
        g.MapGet("", async (HttpContext ctx, Db db, string? view, DateTime? from, DateTime? to, int? userId) =>
        {
            var c = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
            var t = (to ?? WmsStore.Today()).Date;
            var f = (from ?? t.AddDays(-30)).Date;
            if (f > t) throw new ErpException("Từ ngày sau đến ngày.");
            if (view == "new")
                return Results.Ok(await conn.QueryAsync($"""
                    select v.id as voucher_id, v.voucher_type, v.voucher_no, v.voucher_date, v.posting_date, v.partner_id, p.code as partner_code, p.name as partner_name, p.address,
                           a.name as area_name, od.order_no, od.delivery_date, v.total_amount, v.description,
                           (select string_agg(i.code || ' × ' || trim_scale(coalesce(nullif(tl.uom_qty, 0), tl.quantity))::text || ' ' || coalesce(tl.uom, i.unit), '; ' order by tl.line_no)
                            from trade_lines tl join items i on i.id = tl.item_id where tl.voucher_id = v.id and i.item_type <> 'service') as lines
                    from vouchers v join partners p on p.id = v.partner_id join dms_outlets ol on ol.partner_id = v.partner_id left join dms_areas a on a.id = ol.area_id
                    left join orders od on od.id = v.order_id
                    where v.company_id = @c and v.voucher_type in ('XK', 'HD') and v.voucher_date between @f::date and @t::date and (@areas::int[] is null or ol.area_id = any(@areas))
                      and not exists(select 1 from dms_deliveries d where d.voucher_id = v.id) and {Candidate}
                    order by v.voucher_date, v.voucher_no limit 2000
                    """, new { c, f, t, areas }));
            return Results.Ok(await conn.QueryAsync("""
                select x.* from (
                select d.id, d.status, d.voucher_id, v.voucher_type, v.voucher_no, v.voucher_date, v.posting_date, v.status as voucher_status, v.partner_id, p.code as partner_code, p.name as partner_name,
                       p.address, a.name as area_name, v.total_amount, d.user_id, coalesce(nullif(u.full_name, ''), u.username) as user_name, d.plan_date, d.note, d.assigned_at,
                       d.confirmed_at, d.receiver, d.confirm_note,
                       (select string_agg(i.code || ': ' || trim_scale(l.received)::text || '/' || trim_scale(l.shipped)::text || ' ' || i.unit || ' (' || r.name || coalesce(', ' || l.note, '') || ')', '; ' order by l.line_no)
                        from dms_delivery_lines l join items i on i.id = l.item_id left join dms_reasons r on r.id = l.reason_id where l.delivery_id = d.id and l.received < l.shipped) as diff,
                       d.return_voucher_id, rv.voucher_no as return_voucher_no, rq.id as return_request_id, rq.status as return_request_status, rtv.voucher_no as return_request_voucher_no,
                       exists(select 1 from trade_lines b join trade_lines t on t.id = b.delivery_line_id where t.voucher_id = v.id) as invoiced,
                       (select count(*) from attachments t where t.dms_delivery_id = d.id)::int as photos
                from dms_deliveries d join vouchers v on v.id = d.voucher_id join partners p on p.id = v.partner_id join users u on u.id = d.user_id
                left join dms_outlets ol on ol.partner_id = v.partner_id left join dms_areas a on a.id = ol.area_id
                left join vouchers rv on rv.id = d.return_voucher_id left join dms_returns rq on rq.delivery_id = d.id left join vouchers rtv on rtv.id = rq.voucher_id
                where d.company_id = @c and (@areas::int[] is null or ol.area_id = any(@areas)) and (@userId::int is null or d.user_id = @userId)) x
                where case @view
                        when 'diff' then x.status = 'confirmed' and x.diff is not null and case when x.voucher_type = 'XK' then x.return_voucher_id is null
                             else x.return_request_status = 'pending' or (x.return_request_status = 'done' and x.return_request_voucher_no is null) end
                        when 'assigned' then x.status = 'assigned'
                        when 'confirmed' then x.status = 'confirmed' and (x.confirmed_at at time zone 'Asia/Ho_Chi_Minh')::date between @f::date and @t::date
                        else x.plan_date between @f::date and @t::date end
                order by x.plan_date desc, x.id desc limit 5000
                """, new { c, f, t, areas, userId, view = view ?? "" }));
        }).RequirePerm(Perm.DmsView);

        g.MapGet("/people", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await PeopleAsync(conn, null, ctx.CompanyId()));
        }).RequirePerm(Perm.DmsView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var h = await OfficeHeadAsync(ctx, conn, null, id);
            return Results.Ok(new
            {
                lines = await conn.QueryAsync($"""
                    select t.line_no, i.code, i.name, coalesce(t.uom, i.unit) as unit, round(t.quantity / coalesce(t.uom_factor, 1), 3) as shipped,
                           round(l.received / coalesce(t.uom_factor, 1), 3) as received, l.shipped - l.received as missing_base, i.unit as base_unit, r.name as reason, l.note,
                           {LotSql} as lot_no, i.track_serial, w.code as warehouse_code,
                           (select string_agg(s.serial_no, ', ' order by s.serial_no) from trade_line_serials m join serials s on s.id = m.serial_id where m.trade_line_id = t.id) as serials
                    from trade_lines t join items i on i.id = t.item_id left join warehouses w on w.id = t.warehouse_id
                    left join dms_delivery_lines l on l.trade_line_id = t.id and l.delivery_id = @id left join dms_reasons r on r.id = l.reason_id
                    where t.voucher_id = @VoucherId and i.item_type <> 'service' and t.quantity > 0 order by t.line_no
                    """, new { id, h.VoucherId }),
            });
        }).RequirePerm(Perm.DmsView);

        g.MapPost("/assign", async (HttpContext ctx, Db db, DmsAssignInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var ids = (i.VoucherIds ?? []).Distinct().Order().ToArray();
            if (ids.Length == 0) throw new ErpException("Chọn chứng từ cần giao.");
            if (ids.Length > 200) throw new ErpException("Mỗi lần giao tối đa 200 chứng từ.");
            var plan = (i.PlanDate ?? WmsStore.Today()).Date;
            if (plan < WmsStore.Today() || plan > WmsStore.Today().AddDays(60)) throw new ErpException("Ngày giao từ hôm nay đến 60 ngày tới.");
            var note = DmsStore.Clean(i.Note, 300, "Ghi chú");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (!(await PeopleAsync(conn, tx, companyId)).Any(p => p.Id == i.UserId))
                throw new ErpException("Người giao phải là tài khoản đang dùng của đơn vị, có quyền Giao hàng trên điện thoại (dms.deliver).");
            await conn.ExecuteAsync("select 1 from vouchers where id = any(@ids) order by id for update", new { ids }, tx);
            await LockLinesAsync(conn, tx, ids);
            var found = (await conn.QueryAsync<(long Id, string No, int? AreaId, bool Ok, bool Given)>($"""
                select v.id, v.voucher_type || ' ' || v.voucher_no, (select area_id from dms_outlets x where x.partner_id = v.partner_id), {Candidate},
                       exists(select 1 from dms_deliveries d where d.voucher_id = v.id)
                from vouchers v where v.id = any(@ids) and v.company_id = @companyId
                """, new { ids, companyId }, tx)).ToList();
            if (found.Count != ids.Length) throw new ErpException("Có chứng từ không tìm thấy.", 404);
            var areas = await DmsStore.VisibleAreasAsync(ctx, conn, tx);
            foreach (var v in found)
            {
                if (areas is not null && !(v.AreaId is int a && areas.Contains(a))) throw new ErpException($"Bạn không phụ trách khu vực của {v.No}.", 403);
                if (v.Given) throw new ErpException($"{v.No} đã phân người giao.", 409);
                if (!v.Ok) throw new ErpException($"{v.No} không giao được: phải là phiếu giao hàng chưa lập hoá đơn hoặc hoá đơn bán kiêm xuất kho của điểm bán, đã ghi sổ, chưa có hàng trả lại.", 409);
            }
            await conn.ExecuteAsync("""
                insert into dms_deliveries(company_id, voucher_id, user_id, plan_date, note, assigned_by) select @companyId, x, @person, @plan::date, @note, @userId from unnest(@ids) x
                """, new { companyId, ids, person = i.UserId, plan, note, userId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "create", "dms_deliveries", i.UserId, $"Giao {found.Count} chứng từ ngày {plan:dd'/'MM'/'yyyy}: {DmsStore.Cut(string.Join(", ", found.Select(v => v.No)), 800)}");
            await tx.CommitAsync();
            return Results.Ok(new { count = found.Count });
        }).RequirePerm(Perm.DmsView);

        // Bỏ giao (chưa xác nhận): chứng từ trở lại chờ phân người giao, lập hoá đơn được theo số đã xuất.
        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await OfficeHeadAsync(ctx, conn, tx, id);
            if (h.Status != "assigned") throw new ErpException("Đã xác nhận giao — dùng Huỷ xác nhận.", 409);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from attachments where dms_delivery_id = @id)", new { id }, tx) && !ctx.User.HasPerm(Perm.DmsManage))
                throw new ErpException("Người giao đã gửi ảnh của lần giao này — người thiết lập bán hàng hiện trường mới bỏ giao được.", 403);
            await conn.ExecuteAsync("delete from dms_deliveries where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "delete", "dms_deliveries", id, $"Bỏ giao {h.VoucherType} {h.VoucherNo}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.DmsView);

        // Huỷ xác nhận: về đang giao để người giao xác nhận lại. Đã nhập lại kho thì huỷ nhập lại trước; đã lập hoá đơn / phiếu trả lại thì không huỷ được.
        g.MapPost("/{id:int}/unconfirm", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await OfficeHeadAsync(ctx, conn, tx, id);
            if (h.Status != "confirmed") throw new ErpException("Lần giao này chưa xác nhận.", 409);
            if (h.ReturnVoucherId is not null) throw new ErpException("Đã nhập lại phần thiếu — huỷ nhập lại trước.", 409);
            await LockLinesAsync(conn, tx, [h.VoucherId]);
            if (await conn.ExecuteScalarAsync<string?>("""
                    select string_agg(distinct bv.voucher_no, ', ') from trade_lines t join trade_lines b on b.delivery_line_id = t.id join vouchers bv on bv.id = b.voucher_id where t.voucher_id = @VoucherId
                    """, new { h.VoucherId }, tx) is { } inv)
                throw new ErpException($"Phiếu giao đã lập hoá đơn {inv} — xoá hoặc sửa hoá đơn trước.", 409);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_returns where delivery_id = @id and status = 'done' and voucher_id is not null)", new { id }, tx))
                throw new ErpException("Đề nghị trả hàng của lần giao đã lập phiếu trả lại — xoá phiếu trả lại trước.", 409);
            await conn.ExecuteAsync("""
                delete from dms_returns where delivery_id = @id;
                delete from dms_delivery_lines where delivery_id = @id;
                update dms_deliveries set status = 'assigned', client_id = null, confirmed_by = null, confirmed_at = null, receiver = null, confirm_note = null where id = @id
                """, new { id }, tx);
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "update", "dms_deliveries", id, $"Huỷ xác nhận giao {h.VoucherType} {h.VoucherNo}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.DmsManage);

        // Nhập lại phần khách không nhận của phiếu giao hàng: phiếu nhập kho ghi sổ, đúng kho, vị trí, lô của dòng phiếu giao; hàng theo serial thì chỉ ra serial mang về.
        g.MapPost("/{id:int}/return", async (HttpContext ctx, Db db, TradeService trade, int id, DmsDeliveryReturnInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            RequireVoucher(ctx);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await OfficeHeadAsync(ctx, conn, tx, id);
            if (h.VoucherType != "XK") throw new ErpException("Hoá đơn bán: xử lý phần thiếu bằng đề nghị trả hàng (Ghé thăm, đơn hiện trường › Trả hàng).");
            if (h.Status != "confirmed") throw new ErpException("Người giao chưa xác nhận.", 409);
            if (h.ReturnVoucherId is not null) throw new ErpException("Phần thiếu đã nhập lại kho.", 409);
            var shorts = (await conn.QueryAsync<ShortLine>("""
                select l.line_no as "LineNo", l.trade_line_id as "TradeLineId", l.item_id as "ItemId", i.code as "Code", l.shipped - l.received as "Missing", t.bin_id as "BinId", i.track_serial as "TrackSerial",
                       (select string_agg(s.serial_no, E'\n' order by s.serial_no) from trade_line_serials m join serials s on s.id = m.serial_id where m.trade_line_id = t.id) as "Serials"
                from dms_delivery_lines l join trade_lines t on t.id = l.trade_line_id join items i on i.id = l.item_id
                where l.delivery_id = @id and l.received < l.shipped order by l.line_no
                """, new { id }, tx)).ToList();
            if (shorts.Count == 0) throw new ErpException("Lần giao không có phần thiếu.");
            var lines = new List<TradeLineInput>();
            foreach (var s in shorts)
            {
                List<string>? serials = null;
                if (s.TrackSerial)
                {
                    var have = SerialRules.Split(s.Serials);
                    serials = SerialRules.Normalize(s.Code, i.Lines?.FirstOrDefault(x => x.LineNo == s.LineNo)?.Serials);
                    if (serials.Count == 0 && s.Missing == have.Count) serials = have;
                    if (serials.FirstOrDefault(x => !have.Contains(x, StringComparer.OrdinalIgnoreCase)) is { } odd) throw new ErpException($"Serial {odd} không có trên dòng {s.Code} của phiếu giao.");
                    if (serials.Count != s.Missing) throw new ErpException($"{s.Code} theo dõi serial — chọn đủ {s.Missing:0.###} serial mang về (đang chọn {serials.Count}).");
                }
                lines.Add(new TradeLineInput(s.ItemId, null, null, null, s.Missing, null, null, null, null, null, null, null, SourceLineId: s.TradeLineId, Serials: serials, BinId: s.BinId));
            }
            var date = (i.Date ?? WmsStore.Today()).Date;
            if (date < h.PostingDate.Date) throw new ErpException($"Ngày nhập lại trước ngày giao ({h.PostingDate:dd'/'MM'/'yyyy}).");
            if (date > WmsStore.Today()) throw new ErpException("Ngày nhập lại sau hôm nay.");
            var account = await conn.ExecuteScalarAsync<string?>("select header_account from vouchers where id = @VoucherId", new { h.VoucherId }, tx) ?? "157";
            var vid = await trade.SaveCheckedInTxAsync(conn, tx, companyId, userId, null, new TradeInput("NK", null, date, date, h.PartnerId, null, null, null,
                $"Nhập lại hàng giao không nhận — phiếu giao {h.VoucherNo}, {h.PartnerName}", account, null, null, null, null, null, 0, true, lines, Delivery: true));
            await conn.ExecuteAsync("update dms_deliveries set return_voucher_id = @vid where id = @id", new { vid, id }, tx);
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "create", "voucher", vid, $"NK {no}: nhập lại phần khách không nhận của phiếu giao {h.VoucherNo}");
            await tx.CommitAsync();
            return Results.Ok(new { voucher_id = vid, voucher_no = no });
        }).RequirePerm(Perm.DmsView);

        g.MapDelete("/{id:int}/return", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            RequireVoucher(ctx);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await OfficeHeadAsync(ctx, conn, tx, id);
            if (h.ReturnVoucherId is not long vid) throw new ErpException("Lần giao chưa nhập lại phần thiếu.", 409);
            var (no, posting) = await conn.QuerySingleAsync<(string, DateTime)>("select voucher_no, posting_date::timestamp from vouchers where id = @vid for update", new { vid }, tx);
            await VoucherService.EnsurePeriodOpen(conn, tx, companyId, posting);
            await conn.ExecuteAsync("update dms_deliveries set return_voucher_id = null where id = @id", new { id }, tx);
            await TradeService.DeleteInTxAsync(conn, tx, companyId, vid);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "voucher", vid, $"NK {no}: huỷ nhập lại của phiếu giao {h.VoucherNo}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.DmsView);
    }

    private static void RequireVoucher(HttpContext ctx)
    {
        if (!ctx.User.HasPerm(Perm.VoucherEdit) || !ctx.User.HasPerm(Perm.VoucherPost))
            throw new ErpException("Cần quyền lập và ghi sổ chứng từ để nhập lại kho.", 403);
    }

    // ---------------------------------------------------------------- điện thoại của người giao

    private static void MapPhone(RouteGroupBuilder g)
    {
        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            var s = await DmsStore.SettingsAsync(conn, null, companyId);
            var rows = (await conn.QueryAsync("""
                select d.id, d.status, d.plan_date, d.note, d.voucher_id, v.voucher_type, v.voucher_no, v.voucher_date, v.status = 'posted' as ready, p.code as partner_code, p.name as partner_name, p.address, p.phone,
                       ol.lat, ol.lng, case when v.voucher_type = 'HD' then v.total_amount end as total_amount, d.confirmed_at, d.receiver, d.confirm_note,
                       (select count(*) from attachments t where t.dms_delivery_id = d.id)::int as photos
                from dms_deliveries d join vouchers v on v.id = d.voucher_id join partners p on p.id = v.partner_id left join dms_outlets ol on ol.partner_id = v.partner_id
                where d.company_id = @companyId and d.user_id = @userId and (d.status = 'assigned' or d.confirmed_at >= now() - interval '7 days')
                order by d.status, case when d.status = 'assigned' then d.plan_date end, d.confirmed_at desc, d.id limit 300
                """, new { companyId, userId })).ToList();
            var ids = rows.Select(r => (long)r.voucher_id).ToArray();
            var lines = (await conn.QueryAsync(LineSql, new { ids })).ToLookup(l => (long)l.voucher_id);
            var got = (await conn.QueryAsync("""
                select l.delivery_id, l.line_no, round(l.received / coalesce(t.uom_factor, 1), 3) as received, r.name as reason, l.note
                from dms_delivery_lines l join trade_lines t on t.id = l.trade_line_id left join dms_reasons r on r.id = l.reason_id where l.delivery_id = any(@dids)
                """, new { dids = rows.Select(r => (int)r.id).ToArray() })).ToLookup(l => (int)l.delivery_id);
            return Results.Ok(new
            {
                user = new { id = userId, name = await DmsStore.UserNameAsync(conn, null, userId) },
                company = await conn.ExecuteScalarAsync<string>("select name from companies where id = @companyId", new { companyId }),
                today = WmsStore.Today(),
                photo_required = s.DeliveryPhoto,
                reasons = await conn.QueryAsync("select id, code, name from dms_reasons where company_id = @companyId and kind = 'delivery' and is_active order by code", new { companyId }),
                rows = rows.Select(r => new
                {
                    r.id, r.status, r.plan_date, r.note, r.voucher_type, r.voucher_no, r.voucher_date, r.ready, r.partner_code, r.partner_name, r.address, r.phone, r.lat, r.lng, r.total_amount,
                    r.confirmed_at, r.receiver, r.confirm_note, r.photos,
                    lines = lines[(long)r.voucher_id].Select(l => new { l.line_no, l.code, l.name, l.unit, l.shipped, l.lot_no, l.serials }),
                    received = got[(int)r.id].Select(l => new { l.line_no, l.received, l.reason, l.note }),
                }),
            });
        }).RequirePerm(Perm.DmsDeliver);

        // Ảnh giao hàng: trước khi xác nhận, hoặc bổ sung trong một ngày sau khi xác nhận.
        g.MapPost("/{id:int}/photos", async (HttpContext ctx, Db db, AttachmentStore store, int id, DmsPhotoInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var d = await conn.QuerySingleOrDefaultAsync<(int Id, bool Closed)>("""
                select id, status = 'confirmed' and confirmed_at < now() - interval '1 day' from dms_deliveries where id = @id and company_id = @companyId and user_id = @userId for update
                """, new { id, companyId, userId }, tx);
            if (d.Id == 0) throw new ErpException("Lần giao này không còn giao cho bạn.", 404);
            if (d.Closed && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_photos where client_id = @c and company_id = @companyId)", new { c = i.ClientId, companyId }, tx))
                throw new ErpException("Đã xác nhận giao quá một ngày — gửi ảnh cho văn phòng đính kèm.", 409);
            var aid = await DmsStore.SavePhotoAsync(conn, tx, store, companyId, userId, "dms_delivery_id", id, i.ClientId, i.FileName, i.Data);
            await tx.CommitAsync();
            return Results.Ok(new { id = aid });
        }).RequirePerm(Perm.DmsDeliver);

        g.MapPost("/{id:int}/confirm", async (HttpContext ctx, Db db, int id, DmsConfirmInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            if (i.ClientId == Guid.Empty) throw new ErpException("Thiếu mã thao tác.");
            var receiver = DmsStore.Clean(i.Receiver, 150, "Người nhận") ?? throw new ErpException("Nhập tên người nhận hàng.");
            var note = DmsStore.Clean(i.Note, 500, "Ghi chú");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await HeadAsync(conn, tx, companyId, id);
            if (h is null || h.UserId != userId) throw new ErpException("Lần giao này không còn giao cho bạn.", 404);
            if (h.Status == "confirmed")
                return h.ClientId == i.ClientId ? Results.Ok(new { id }) : throw new ErpException($"{h.VoucherNo} đã xác nhận giao.", 409);
            if (h.VoucherStatus != "posted") throw new ErpException($"Chứng từ {h.VoucherNo} đang bỏ ghi sổ để sửa — liên hệ văn phòng.", 409);
            await LockLinesAsync(conn, tx, [h.VoucherId]);
            var lines = (await conn.QueryAsync<ShipLine>($"""
                select t.line_no as "LineNo", t.id as "TradeLineId", t.item_id as "ItemId", i.code as "Code", t.quantity as "Quantity", coalesce(t.uom_factor, 1) as "Factor", {LotSql} as "LotNo"
                from trade_lines t join items i on i.id = t.item_id where t.voucher_id = @VoucherId and i.item_type <> 'service' and t.quantity > 0 order by t.line_no
                """, new { h.VoucherId }, tx)).ToList();
            var got = (i.Lines ?? []).GroupBy(l => l.LineNo).ToDictionary(x => x.Key, x => x.Count() == 1 ? x.First() : throw new ErpException($"Dòng {x.Key} gửi trùng."));
            if (lines.Any(l => !got.ContainsKey(l.LineNo)) || got.Count != lines.Count) throw new ErpException("Chứng từ đã đổi dòng hàng — tải lại rồi xác nhận.", 409);
            var reasons = (await conn.QueryAsync<(int Id, string Name)>("select id, name from dms_reasons where company_id = @companyId and kind = 'delivery'", new { companyId }, tx)).ToDictionary(r => r.Id, r => r.Name);
            var rows = new List<(ShipLine L, decimal Received, int? Reason, string? Note)>();
            foreach (var l in lines)
            {
                var x = got[l.LineNo];
                var whole = decimal.Round(l.Quantity / l.Factor, 3, MidpointRounding.AwayFromZero);
                if (x.Received < 0 || decimal.Round(x.Received, 3) != x.Received) throw new ErpException($"{l.Code}: số nhận không hợp lệ.");
                if (x.Received > whole) throw new ErpException($"{l.Code}: nhận {x.Received:0.###} nhiều hơn số giao {whole:0.###}.");
                // Đủ theo đơn vị của dòng thì lấy đúng số đơn vị gốc của chứng từ (không lệch do làm tròn quy đổi).
                var received = x.Received == whole ? l.Quantity : Math.Min(l.Quantity, decimal.Round(x.Received * l.Factor, 3, MidpointRounding.AwayFromZero));
                var full = received == l.Quantity;
                if (!full && (x.ReasonId is not int rid || !reasons.ContainsKey(rid))) throw new ErpException($"{l.Code}: giao thiếu — chọn lý do.");
                rows.Add((l, received, full ? null : x.ReasonId, full ? null : DmsStore.Clean(x.Note, 300, l.Code)));
            }
            if ((await DmsStore.SettingsAsync(conn, tx, companyId)).DeliveryPhoto && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from attachments where dms_delivery_id = @id)", new { id }, tx))
                throw new ErpException("Đơn vị yêu cầu chụp ít nhất một ảnh giao hàng trước khi xác nhận.", 409);
            var at = DmsRules.ActionTime(i.At, DateTimeOffset.UtcNow);
            await conn.ExecuteAsync("""
                update dms_deliveries set status = 'confirmed', client_id = @ClientId, confirmed_by = @userId, confirmed_at = greatest(@at, assigned_at), receiver = @receiver, confirm_note = @note where id = @id
                """, new { i.ClientId, userId, at = at.UtcDateTime, receiver, note, id }, tx);
            await conn.ExecuteAsync("""
                insert into dms_delivery_lines(delivery_id, line_no, trade_line_id, item_id, shipped, received, reason_id, note) values (@id, @LineNo, @TradeLineId, @ItemId, @Quantity, @Received, @Reason, @Note)
                """, rows.Select(r => new { id, r.L.LineNo, r.L.TradeLineId, r.L.ItemId, r.L.Quantity, r.Received, r.Reason, r.Note }), tx);
            var shorts = rows.Where(r => r.Received < r.L.Quantity).ToList();
            if (h.VoucherType == "HD" && shorts.Count > 0)
            {
                // Đã xuất hoá đơn: phần khách không nhận đi theo đề nghị trả hàng, văn phòng lập phiếu hàng bán bị trả lại.
                var rq = await conn.ExecuteScalarAsync<int>("""
                    insert into dms_returns(company_id, client_id, delivery_id, user_id, partner_id, note) values (@companyId, @ClientId, @id, @userId, @PartnerId, @text) returning id
                    """, new { companyId, i.ClientId, id, userId, h.PartnerId, text = DmsStore.Cut($"Giao thiếu hoá đơn {h.VoucherNo}{(note is null ? "" : $": {note}")}", 500) }, tx);
                await conn.ExecuteAsync("insert into dms_return_lines(return_id, line_no, item_id, quantity, lot_no, reason) values (@rq, @n, @ItemId, @q, @LotNo, @reason)",
                    shorts.Select((r, n) => new { rq, n = n + 1, r.L.ItemId, q = r.L.Quantity - r.Received, LotNo = DmsStore.Cut(r.L.LotNo, 50),
                        reason = DmsStore.Cut(reasons[r.Reason!.Value] + (r.Note is null ? "" : $" — {r.Note}"), 200) }), tx);
            }
            await Audit.WriteAsync(conn, tx, companyId, userId, "confirm", "dms_deliveries", id,
                DmsStore.Cut($"Xác nhận giao {h.VoucherType} {h.VoucherNo}, người nhận {receiver}{(shorts.Count == 0 ? ", đủ hàng" : $", thiếu {string.Join("; ", shorts.Select(r => $"{r.L.Code} {r.Received:0.###}/{r.L.Quantity:0.###}"))}")}", 900));
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.DmsDeliver);
    }

    // ---------------------------------------------------------------- dùng chung

    /// <summary>Tài khoản nhận giao hàng được: đang dùng, thuộc đơn vị, có quyền dms.deliver.</summary>
    private static async Task<List<Person>> PeopleAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId)
        => (await conn.QueryAsync<Person>("""
               select u.id as "Id", u.username as "Username", u.full_name as "FullName" from users u left join roles r on r.id = u.role_id
               where u.is_active and (u.is_admin or 'dms.deliver' = any(coalesce(r.permissions, '{}')) and exists(select 1 from user_companies c where c.user_id = u.id and c.company_id = @companyId))
               order by u.username
               """, new { companyId }, tx)).ToList();

    /// <summary>Khoá dòng hàng của chứng từ (cùng khoá với lập hoá đơn từ phiếu giao): phân người giao, xác nhận và lập hoá đơn không chạy chồng nhau.</summary>
    private static Task LockLinesAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long[] ids)
        => conn.ExecuteAsync("select 1 from trade_lines where voucher_id = any(@ids) order by id for update", new { ids }, tx);

    private static async Task<Head?> HeadAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, int id)
        => await conn.QuerySingleOrDefaultAsync<Head>($"""
               select d.id as "Id", d.status as "Status", d.voucher_id as "VoucherId", d.user_id as "UserId", d.client_id as "ClientId", v.voucher_no as "VoucherNo", v.voucher_type as "VoucherType",
                      v.status as "VoucherStatus", v.partner_id as "PartnerId", p.name as "PartnerName", (select area_id from dms_outlets x where x.partner_id = v.partner_id) as "AreaId",
                      v.posting_date::timestamp as "PostingDate", d.return_voucher_id as "ReturnVoucherId"
               from dms_deliveries d join vouchers v on v.id = d.voucher_id join partners p on p.id = v.partner_id
               where d.id = @id and d.company_id = @companyId{(tx is null ? "" : " for update of d, v")}
               """, new { id, companyId }, tx);

    private static async Task<Head> OfficeHeadAsync(HttpContext ctx, NpgsqlConnection conn, NpgsqlTransaction? tx, int id)
    {
        var h = await HeadAsync(conn, tx, ctx.CompanyId(), id) ?? throw new ErpException("Không tìm thấy lần giao.", 404);
        await DmsStore.EnsureAreaAsync(ctx, conn, tx, h.AreaId);
        return h;
    }
}
