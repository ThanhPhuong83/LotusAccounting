using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record DmsDisplayLevelInput(int? Id, string? Name, int Facings, string? Position, decimal? RewardAmount, int? GiftItemId, decimal? GiftQty, List<int>? Items);
public sealed record DmsDisplayProgramInput(string? Code, string? Name, DateTime? ValidFrom, DateTime? ValidTo, int? OutletTypeId, int? AreaId, string? RewardKind,
    string? AllowanceAccount, int MinPasses, string? Note, bool IsActive, List<DmsDisplayLevelInput>? Levels);
public sealed record DmsDisplayRegInput(int ProgramId, int LevelId, int PartnerId, DateTime FromDate, DateTime? ToDate, string? Note);
public sealed record DmsDisplayEndInput(DateTime? ToDate);
public sealed record DmsDisplayReviewInput(string? Result, string? Note);
public sealed record DmsDisplaySettleRow(int RegId, long? InvoiceId);
public sealed record DmsDisplaySettleInput(int ProgramId, int Year, int Month, List<DmsDisplaySettleRow>? Rows);
public sealed record DmsDisplayCheckInput(Guid ClientId, int RegId, int Facings, List<int>? Missing, string? Note);

/// <summary>
/// Chương trình trưng bày (312): mức trưng bày (số mặt kệ, vị trí, hàng bắt buộc, thưởng mỗi tháng), đăng ký điểm bán, nhân viên chụp trưng bày khi ghé
/// (ảnh của lần ghé, số mặt kệ, hàng bắt buộc còn thiếu) → người phụ trách khu vực chấm đạt / không đạt; tháng đạt khi đủ số lần đạt tối thiểu →
/// thưởng: trừ vào hoá đơn bán kế tiếp (chứng từ giảm giá gắn hoá đơn — dòng giảm trừ lên hoá đơn điện tử của hoá đơn đó, như chiết khấu thương mại
/// theo doanh số trừ trên hoá đơn) hoặc tặng hàng (đơn bán nháp, hàng giá 0, văn phòng giao và lập hoá đơn như hiện nay). Không trả tiền mặt.
/// </summary>
public static class DmsDisplayEndpoints
{
    private const string AreaFilter = "(@areas::int[] is null or o.area_id = any(@areas))";

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/dms").RequireAuthorization().CompanyScope();

        // ---------------- chương trình
        g.MapGet("/display-programs", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select p.id, p.code, p.name, p.valid_from, p.valid_to, p.outlet_type_id, t.name as outlet_type, p.area_id, a.name as area_name, p.reward_kind,
                       p.allowance_account, p.min_passes, p.note, p.is_active,
                       (select count(*) from dms_display_levels l where l.program_id = p.id)::int as levels,
                       (select count(*) from dms_display_regs r where r.program_id = p.id and (r.to_date is null or r.to_date >= current_date))::int as regs
                from dms_display_programs p left join dms_outlet_types t on t.id = p.outlet_type_id left join dms_areas a on a.id = p.area_id
                where p.company_id = @c order by p.valid_from desc, p.code
                """, new { c = ctx.CompanyId() }));
        }).RequirePerm(Perm.DmsView);

        g.MapGet("/display-programs/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_display_programs where id = @id and company_id = @c)", new { id, c = ctx.CompanyId() }))
                throw new ErpException("Không tìm thấy chương trình trưng bày.", 404);
            return Results.Ok(await LevelsAsync(conn, null, [id]));
        }).RequirePerm(Perm.DmsView);

        g.MapPost("/display-programs", async (HttpContext ctx, Db db, DmsDisplayProgramInput i) => Results.Ok(new { id = await SaveProgramAsync(ctx, db, null, i) }))
            .RequirePerm(Perm.DmsManage);
        g.MapPut("/display-programs/{id:int}", async (HttpContext ctx, Db db, int id, DmsDisplayProgramInput i) => Results.Ok(new { id = await SaveProgramAsync(ctx, db, id, i) }))
            .RequirePerm(Perm.DmsManage);

        g.MapDelete("/display-programs/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var code = await conn.ExecuteScalarAsync<string?>("select code from dms_display_programs where id = @id and company_id = @companyId for update", new { id, companyId }, tx)
                ?? throw new ErpException("Không tìm thấy chương trình trưng bày.", 404);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_display_regs where program_id = @id)", new { id }, tx))
                throw new ErpException("Chương trình đã có điểm bán đăng ký — không xoá được (bỏ tích Đang dùng).");
            await conn.ExecuteAsync("delete from dms_display_programs where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "dms_display_program", id, code);
            await tx.CommitAsync();
            return Results.NoContent();
        }).RequirePerm(Perm.DmsManage);

        // ---------------- đăng ký điểm bán
        g.MapGet("/display-regs", async (HttpContext ctx, Db db, int? programId, bool? all) =>
        {
            await using var conn = await db.OpenAsync();
            var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
            var today = WmsStore.Today();
            var first = new DateTime(today.Year, today.Month, 1);
            return Results.Ok(await conn.QueryAsync($"""
                select r.id, r.program_id, p.code as program_code, p.name as program_name, r.level_id, l.name as level_name, l.facings, r.partner_id, pa.code as partner_code,
                       pa.name as partner_name, a.name as area_name, r.from_date, r.to_date, coalesce(r.to_date, p.valid_to) as end_date, r.note,
                       (select count(*) from dms_display_checks c join dms_visits v on v.id = c.visit_id where c.reg_id = r.id and v.visit_date >= @first)::int as month_checks,
                       (select count(*) from dms_display_checks c join dms_visits v on v.id = c.visit_id where c.reg_id = r.id and v.visit_date >= @first and c.result = 'pass')::int as month_passes,
                       exists(select 1 from dms_display_checks c where c.reg_id = r.id) as used
                from dms_display_regs r join dms_display_programs p on p.id = r.program_id join dms_display_levels l on l.id = r.level_id
                join partners pa on pa.id = r.partner_id left join dms_outlets o on o.partner_id = r.partner_id left join dms_areas a on a.id = o.area_id
                where r.company_id = @c and (@programId::int is null or r.program_id = @programId) and {AreaFilter}
                  and (@all or coalesce(r.to_date, p.valid_to) >= @today::date)
                order by p.code, pa.code, r.from_date
                """, new { c = ctx.CompanyId(), programId, areas, all = all ?? false, today, first }));
        }).RequirePerm(Perm.DmsView);

        g.MapPost("/display-regs", async (HttpContext ctx, Db db, DmsDisplayRegInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var note = DmsStore.Clean(i.Note, 500, "Ghi chú");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var p = await conn.QuerySingleOrDefaultAsync<(string Code, DateTime From, DateTime To, int? OutletTypeId, int? AreaId, bool IsActive)?>("""
                select code, valid_from::timestamp, valid_to::timestamp, outlet_type_id, area_id, is_active from dms_display_programs where id = @ProgramId and company_id = @companyId for update
                """, new { i.ProgramId, companyId }, tx) ?? throw new ErpException("Không tìm thấy chương trình trưng bày.", 404);
            if (!p.IsActive) throw new ErpException("Chương trình không còn dùng.");
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_display_levels where id = @LevelId and program_id = @ProgramId)", new { i.LevelId, i.ProgramId }, tx))
                throw new ErpException("Chọn mức trưng bày của chương trình.");
            var outlet = await conn.QuerySingleOrDefaultAsync<(int? OutletTypeId, int? AreaId, string Status, string Name)?>("""
                select o.outlet_type_id, o.area_id, o.status, p.name from dms_outlets o join partners p on p.id = o.partner_id where o.partner_id = @PartnerId and p.company_id = @companyId
                """, new { i.PartnerId, companyId }, tx) ?? throw new ErpException("Khách hàng chưa là điểm bán (thêm ở màn Điểm bán).");
            if (outlet.Status != "active") throw new ErpException($"Điểm bán {outlet.Name} không còn hoạt động.");
            await DmsStore.EnsureAreaAsync(ctx, conn, tx, outlet.AreaId);
            if (!DmsRules.SurveyApplies(p.OutletTypeId, p.AreaId is int a ? await DmsFieldEndpoints.SubAreasAsync(conn, a, tx) : null, outlet.OutletTypeId, outlet.AreaId))
                throw new ErpException("Điểm bán không thuộc loại điểm bán / khu vực của chương trình.");
            var from = i.FromDate.Date;
            var to = i.ToDate?.Date;
            if (from < p.From || from > p.To) throw new ErpException($"Ngày bắt đầu phải trong thời gian chương trình ({p.From:dd/MM/yyyy} – {p.To:dd/MM/yyyy}).");
            if (to is DateTime t && (t < from || t > p.To)) throw new ErpException("Ngày kết thúc phải từ ngày bắt đầu đến hết chương trình (để trống = đến hết chương trình).");
            var others = await conn.QueryAsync<(DateTime From, DateTime? To)>("select from_date::timestamp, to_date::timestamp from dms_display_regs where program_id = @ProgramId and partner_id = @PartnerId",
                new { i.ProgramId, i.PartnerId }, tx);
            if (others.Any(o => DmsRules.Overlaps(o.From, o.To, from, to ?? p.To)))
                throw new ErpException("Điểm bán đã đăng ký chương trình này trong khoảng thời gian đó — kết thúc đăng ký cũ trước khi đổi mức.", 409);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into dms_display_regs(company_id, program_id, level_id, partner_id, from_date, to_date, note, created_by)
                values (@companyId, @ProgramId, @LevelId, @PartnerId, @from, @to, @note, @userId) returning id
                """, new { companyId, i.ProgramId, i.LevelId, i.PartnerId, from, to, note, userId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "create", "dms_display_reg", id, $"{p.Code} — {outlet.Name}");
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.DmsView);

        g.MapPost("/display-regs/{id:int}/end", async (HttpContext ctx, Db db, int id, DmsDisplayEndInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await LoadRegAsync(ctx, conn, tx, id);
            var to = (i.ToDate ?? throw new ErpException("Nhập ngày kết thúc.")).Date;
            if (to < r.FromDate || to > r.ProgramTo) throw new ErpException("Ngày kết thúc phải từ ngày bắt đầu đăng ký đến hết chương trình.");
            if (await conn.ExecuteScalarAsync<DateTime?>("""
                    select max(v.visit_date)::timestamp from dms_display_checks c join dms_visits v on v.id = c.visit_id where c.reg_id = @id
                    """, new { id }, tx) is DateTime last && last > to)
                throw new ErpException($"Đã có lần chụp trưng bày ngày {last:dd/MM/yyyy} — ngày kết thúc không được trước ngày đó.");
            if (await conn.ExecuteScalarAsync<DateTime?>("select max(make_date(year, month, 1))::timestamp from dms_display_rewards where reg_id = @id", new { id }, tx) is DateTime rm
                && rm.AddMonths(1).AddDays(-1) > to)
                throw new ErpException($"Đã quyết toán thưởng tháng {rm:MM/yyyy} — ngày kết thúc không được trước cuối tháng đó.");
            await conn.ExecuteAsync("update dms_display_regs set to_date = @to where id = @id", new { id, to }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "end", "dms_display_reg", id, $"kết thúc {to:dd/MM/yyyy}");
            await tx.CommitAsync();
            return Results.NoContent();
        }).RequirePerm(Perm.DmsView);

        g.MapDelete("/display-regs/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await LoadRegAsync(ctx, conn, tx, id);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_display_checks where reg_id = @id)", new { id }, tx))
                throw new ErpException("Đăng ký đã có lần chụp trưng bày — không xoá được (dùng Kết thúc).");
            await conn.ExecuteAsync("delete from dms_display_regs where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "dms_display_reg", id, r.PartnerName);
            await tx.CommitAsync();
            return Results.NoContent();
        }).RequirePerm(Perm.DmsView);

        // ---------------- lần chụp trưng bày, chấm đạt / không đạt
        g.MapGet("/display-checks", async (HttpContext ctx, Db db, string? status, DateTime? from, DateTime? to, int? programId) =>
        {
            await using var conn = await db.OpenAsync();
            var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
            var today = WmsStore.Today();
            var f = (from ?? today.AddDays(-30)).Date;
            var t = (to ?? today).Date;
            if (t < f || (t - f).TotalDays > 366) throw new ErpException("Khoảng ngày tối đa một năm.");
            return Results.Ok(await conn.QueryAsync($"""
                select c.id, c.reg_id, c.visit_id, v.visit_date, v.checkin_at, c.user_id, coalesce(nullif(u.full_name, ''), u.username) as user_name, r.partner_id, pa.code as partner_code, pa.name as partner_name,
                       a.name as area_name, p.code as program_code, p.name as program_name, l.name as level_name, l.facings as required_facings, l.position,
                       (select string_agg(i.code, ', ' order by i.code) from dms_display_level_items li join items i on i.id = li.item_id where li.level_id = l.id) as required_items,
                       c.facings, c.missing_items, c.note, c.photos, c.result, c.reviewed_by, coalesce(nullif(ru.full_name, ''), ru.username) as reviewed_by_name, c.reviewed_at, c.review_note,
                       (c.user_id = @me) as mine,
                       exists(select 1 from dms_display_rewards w where w.reg_id = c.reg_id and w.year = extract(year from v.visit_date) and w.month = extract(month from v.visit_date)) as rewarded
                from dms_display_checks c join dms_visits v on v.id = c.visit_id join dms_display_regs r on r.id = c.reg_id
                join dms_display_programs p on p.id = r.program_id join dms_display_levels l on l.id = r.level_id join partners pa on pa.id = r.partner_id
                join users u on u.id = c.user_id left join users ru on ru.id = c.reviewed_by
                left join dms_outlets o on o.partner_id = r.partner_id left join dms_areas a on a.id = o.area_id
                where c.company_id = @c and v.visit_date between @f::date and @t::date and {AreaFilter}
                  and (@status::text is null or c.result = @status) and (@programId::int is null or r.program_id = @programId)
                order by v.checkin_at desc
                """, new { c = ctx.CompanyId(), me = ctx.UserId(), areas, f, t, status = string.IsNullOrWhiteSpace(status) ? null : status, programId }));
        }).RequirePerm(Perm.DmsView);

        g.MapPost("/display-checks/{id:long}/review", async (HttpContext ctx, Db db, long id, DmsDisplayReviewInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var result = i.Result?.Trim() ?? "";
            if (result is not ("pass" or "fail")) throw new ErpException("Chọn đạt hoặc không đạt.");
            var note = DmsStore.Clean(i.Note, 500, "Nhận xét");
            if (result == "fail" && note is null) throw new ErpException("Không đạt: ghi lý do để nhân viên và điểm bán biết.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var c = await conn.QuerySingleOrDefaultAsync<(int RegId, int UserId, int? AreaId, DateTime Day)?>("""
                select c.reg_id, c.user_id, o.area_id, v.visit_date::timestamp from dms_display_checks c join dms_visits v on v.id = c.visit_id
                join dms_display_regs r on r.id = c.reg_id left join dms_outlets o on o.partner_id = r.partner_id
                where c.id = @id and c.company_id = @companyId for update of c
                """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy lần chụp trưng bày.", 404);
            await DmsStore.EnsureAreaAsync(ctx, conn, tx, c.AreaId);
            if (c.UserId == userId) throw new ErpException("Không chấm lần chụp trưng bày của chính mình.", 403);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_display_rewards where reg_id = @RegId and year = @y and month = @m)",
                    new { c.RegId, y = c.Day.Year, m = c.Day.Month }, tx))
                throw new ErpException($"Tháng {c.Day:MM/yyyy} của đăng ký này đã quyết toán thưởng — huỷ quyết toán trước khi chấm lại.", 409);
            await conn.ExecuteAsync("update dms_display_checks set result = @result, review_note = @note, reviewed_by = @userId, reviewed_at = now() where id = @id",
                new { id, result, note, userId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "review", "dms_display_check", id, result == "pass" ? "đạt" : "không đạt: " + note);
            await tx.CommitAsync();
            return Results.NoContent();
        }).RequirePerm(Perm.DmsView);

        // ---------------- thưởng theo tháng
        g.MapGet("/display-rewards", async (HttpContext ctx, Db db, int programId, int year, int month) =>
        {
            await using var conn = await db.OpenAsync();
            var areas = await DmsStore.VisibleAreasAsync(ctx, conn);
            return Results.Ok(await RewardRowsAsync(conn, null, ctx.CompanyId(), areas, programId, year, month));
        }).RequirePerm(Perm.DmsView);

        // Hoá đơn bán trừ được thưởng: đã ghi sổ, VND, của điểm bán, từ đầu tháng thưởng, chưa lập hoá đơn điện tử; phần còn trừ được theo thuế suất.
        g.MapGet("/display-rewards/invoices", async (HttpContext ctx, Db db, int partnerId, int year, int month) =>
        {
            await using var conn = await db.OpenAsync();
            var first = new DateTime(year, month, 1);
            var rows = (await conn.QueryAsync<(long Id, string No, DateTime Date, decimal Net)>("""
                select v.id, v.voucher_no, v.voucher_date::timestamp,
                       coalesce((select sum(t.net_vnd) from trade_lines t where t.voucher_id = v.id), 0)
                       - coalesce((select sum(t.net_vnd) from vouchers r join trade_lines t on t.voucher_id = r.id where r.rebate_invoice_id = v.id and r.status = 'posted'), 0)
                from vouchers v
                where v.company_id = @c and v.voucher_type = 'HD' and v.status = 'posted' and v.partner_id = @partnerId and v.currency = 'VND' and v.voucher_date >= @first::date
                  and not exists(select 1 from einvoices e where (e.voucher_id = v.id or e.id in (select einvoice_id from einvoice_vouchers where voucher_id = v.id))
                                 and e.status not in ('cancelled', 'replaced'))
                order by v.voucher_date, v.voucher_no limit 50
                """, new { c = ctx.CompanyId(), partnerId, first })).ToList();
            return Results.Ok(rows.Select(r => new { id = r.Id, voucher_no = r.No, voucher_date = r.Date, room = r.Net }));
        }).RequirePerm(Perm.DmsView);

        g.MapPost("/display-rewards/settle", async (HttpContext ctx, Db db, TradeService trade, DmsDisplaySettleInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            if (i.Month is < 1 or > 12 || i.Year is < 2000 or > 2100) throw new ErpException("Tháng / năm không hợp lệ.");
            var first = new DateTime(i.Year, i.Month, 1);
            var last = first.AddMonths(1).AddDays(-1);
            if (last >= WmsStore.Today()) throw new ErpException($"Tháng {i.Month}/{i.Year} chưa kết thúc — quyết toán thưởng sau ngày cuối tháng.");
            var rows = i.Rows ?? [];
            if (rows.Count == 0) throw new ErpException("Chọn điểm bán cần quyết toán thưởng.");
            if (rows.Count > 200) throw new ErpException("Mỗi lần quyết toán tối đa 200 điểm bán.");
            if (rows.GroupBy(r => r.RegId).Any(x => x.Count() > 1)) throw new ErpException("Một đăng ký chọn hai lần.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var p = await conn.QuerySingleOrDefaultAsync<(string Code, string Name, string Kind, string? Account, int MinPasses)?>("""
                select code, name, reward_kind, allowance_account, min_passes from dms_display_programs where id = @ProgramId and company_id = @companyId for update
                """, new { i.ProgramId, companyId }, tx) ?? throw new ErpException("Không tìm thấy chương trình trưng bày.", 404);
            if (p.Kind == "allowance" ? !ctx.User.HasPerm(Perm.VoucherPost) : !ctx.User.HasPerm(Perm.VoucherEdit))
                throw new ErpException(p.Kind == "allowance" ? "Cần quyền ghi sổ chứng từ để lập chứng từ giảm giá trừ trên hoá đơn." : "Cần quyền lập chứng từ để lập đơn bán hàng tặng.", 403);
            var all = (await RewardRowsAsync(conn, tx, companyId, null, i.ProgramId, i.Year, i.Month)).ToDictionary(r => r.RegId);
            var created = new List<object>();
            foreach (var row in rows)
            {
                if (!all.TryGetValue(row.RegId, out var r)) throw new ErpException("Đăng ký không thuộc chương trình hoặc không có hiệu lực trong tháng.");
                var label = $"{r.PartnerCode} · {r.PartnerName}";
                await conn.ExecuteAsync("select id from dms_display_regs where id = @RegId for update", new { row.RegId }, tx);
                if (r.RewardId is not null) throw new ErpException($"{label}: tháng {i.Month}/{i.Year} đã quyết toán.", 409);
                if (r.Outcome != "pass") throw new ErpException($"{label}: chưa đủ {p.MinPasses} lần chấm đạt trong tháng ({r.Passes} đạt, {r.Pending} chờ chấm).");
                var desc = $"Thưởng trưng bày {p.Code} tháng {i.Month}/{i.Year} — {r.LevelName}";
                long? voucherId = null, invoiceId = null;
                int? orderId = null, nppId = null;
                string doc;
                // Điểm bán thuộc nhà phân phối (314): nhà phân phối trả thưởng cho điểm bán, đơn vị quyết toán lại với nhà phân phối (màn Nhà phân phối).
                if (await DmsStore.DistributorForAsync(conn, tx, r.PartnerId) is { } npp)
                {
                    if (p.Kind == "allowance" && r.RewardAmount is null) throw new ErpException($"{label}: mức trưng bày chưa có số tiền thưởng.");
                    if (p.Kind == "gift" && r.GiftItemId is null) throw new ErpException($"{label}: mức trưng bày chưa có hàng tặng.");
                    nppId = npp.Id;
                    doc = $"nhà phân phối {npp.Name} trả, quyết toán với nhà phân phối";
                }
                else if (p.Kind == "allowance")
                {
                    var amount = r.RewardAmount ?? throw new ErpException($"{label}: mức trưng bày chưa có số tiền thưởng.");
                    var account = p.Account ?? throw new ErpException("Chương trình chưa chọn TK ghi Nợ khoản thưởng trừ trên hoá đơn.");
                    invoiceId = row.InvoiceId ?? throw new ErpException($"{label}: chọn hoá đơn bán được trừ thưởng.");
                    (voucherId, doc) = await AllowanceAsync(conn, tx, trade, companyId, userId, r.PartnerId, invoiceId.Value, first, amount, account, desc);
                }
                else
                {
                    var gift = r.GiftItemId ?? throw new ErpException($"{label}: mức trưng bày chưa có hàng tặng.");
                    var vat = await conn.ExecuteScalarAsync<decimal?>("select vat_rate from items where id = @gift", new { gift }, tx);
                    var today = WmsStore.Today();
                    orderId = await TradeEndpoints.SaveOrderInTx(conn, tx, companyId, userId, null, new OrderInput("SO", null, today, today, r.PartnerId, desc, "draft",
                        [new OrderLineInput(gift, desc, r.GiftQty ?? 0, 0, null, null, vat)]));
                    doc = "đơn " + await conn.ExecuteScalarAsync<string>("select order_no from orders where id = @orderId", new { orderId }, tx);
                }
                var rid = await conn.ExecuteScalarAsync<int>("""
                    insert into dms_display_rewards(company_id, reg_id, year, month, passes, amount, gift_item_id, gift_qty, invoice_id, voucher_id, order_id, distributor_id, created_by)
                    values (@companyId, @RegId, @Year, @Month, @Passes, @amount, @gift, @qty, @invoiceId, @voucherId, @orderId, @nppId, @userId) returning id
                    """, new { companyId, row.RegId, i.Year, i.Month, r.Passes, amount = p.Kind == "allowance" ? r.RewardAmount : null,
                        gift = p.Kind == "gift" ? r.GiftItemId : null, qty = p.Kind == "gift" ? r.GiftQty : null, invoiceId, voucherId, orderId, nppId, userId }, tx);
                await Audit.WriteAsync(conn, tx, companyId, userId, "settle", "dms_display_reward", rid, $"{desc} — {label}: {doc}");
                created.Add(new { reg_id = row.RegId, reward_id = rid, doc });
            }
            await tx.CommitAsync();
            return Results.Ok(created);
        }).RequirePerm(Perm.DmsManage);

        g.MapDelete("/display-rewards/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await conn.QuerySingleOrDefaultAsync<(long? VoucherId, long? InvoiceId, int? OrderId, int Month, int Year, string Code)?>("""
                select w.voucher_id, w.invoice_id, w.order_id, w.month, w.year, p.code from dms_display_rewards w join dms_display_regs g on g.id = w.reg_id
                join dms_display_programs p on p.id = g.program_id where w.id = @id and w.company_id = @companyId for update of w
                """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy lần quyết toán thưởng.", 404);
            if (await conn.ExecuteScalarAsync<string?>("""
                    select to_char(s.period_from, 'DD/MM/YYYY') || ' – ' || to_char(s.period_to, 'DD/MM/YYYY') from dms_npp_settlement_lines l
                    join dms_npp_settlements s on s.id = l.settlement_id where l.reward_id = @id limit 1
                    """, new { id }, tx) is { } st)
                throw new ErpException($"Thưởng này đã vào bảng đối chiếu hỗ trợ nhà phân phối kỳ {st} — xoá / huỷ bảng đối chiếu đó trước.", 409);
            if (r.VoucherId is long vid)
            {
                if (!ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Cần quyền ghi sổ chứng từ để huỷ chứng từ giảm giá.", 403);
                if (r.InvoiceId is long hid && await conn.ExecuteScalarAsync<string?>("""
                        select v.voucher_no from einvoices e join vouchers v on v.id = @hid
                        where (e.voucher_id = @hid or e.id in (select einvoice_id from einvoice_vouchers where voucher_id = @hid)) and e.status not in ('cancelled', 'replaced') limit 1
                        """, new { hid }, tx) is { } no)
                    throw new ErpException($"Hoá đơn bán {no} đã lập hoá đơn điện tử có dòng thưởng trưng bày — huỷ / xoá hoá đơn điện tử đó trước khi huỷ quyết toán.", 409);
                var date = await conn.ExecuteScalarAsync<DateTime>("select posting_date::timestamp from vouchers where id = @vid", new { vid }, tx);
                await VoucherService.EnsurePeriodOpen(conn, tx, companyId, date);
                await EInvoiceService.EnsureVoucherEditable(conn, tx, vid, forDelete: true);
                await conn.ExecuteAsync("update dms_display_rewards set voucher_id = null where id = @id", new { id }, tx);
                await TradeService.DeleteInTxAsync(conn, tx, companyId, vid);
            }
            if (r.OrderId is int oid && await conn.QuerySingleAsync<(string No, string Status)>("select order_no, status from orders where id = @oid", new { oid }, tx) is { } o
                && o.Status != "cancelled")
                throw new ErpException($"Thưởng đã lập đơn bán hàng tặng {o.No} — xoá hoặc huỷ đơn đó trước khi huỷ quyết toán.", 409);
            await conn.ExecuteAsync("delete from dms_display_rewards where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "unsettle", "dms_display_reward", id, $"{r.Code} tháng {r.Month}/{r.Year}");
            await tx.CommitAsync();
            return Results.NoContent();
        }).RequirePerm(Perm.DmsManage);

        // ---------------- điện thoại
        var f = api.MapGroup("/dms/field").RequireAuthorization().CompanyScope();

        // Đăng ký trưng bày còn hiệu lực hôm nay của các điểm bán trong tuyến của nhân viên.
        f.MapGet("/displays", async (HttpContext ctx, Db db) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var today = WmsStore.Today();
            var first = new DateTime(today.Year, today.Month, 1);
            await using var conn = await db.OpenAsync();
            var regs = (await conn.QueryAsync<(int RegId, int PartnerId, string Program, string Level, int LevelId, int Facings, string? Position, int MonthChecks, string? LastResult)>("""
                select r.id, r.partner_id, p.name, l.name, l.id, l.facings, l.position,
                       (select count(*) from dms_display_checks c join dms_visits v on v.id = c.visit_id where c.reg_id = r.id and v.visit_date >= @first)::int,
                       (select c.result from dms_display_checks c where c.reg_id = r.id order by c.id desc limit 1)
                from dms_display_regs r join dms_display_programs p on p.id = r.program_id join dms_display_levels l on l.id = r.level_id
                where r.company_id = @companyId and p.is_active and @today::date between r.from_date and coalesce(r.to_date, p.valid_to)
                  and @today::date between p.valid_from and p.valid_to
                  and r.partner_id in (select ro.partner_id from dms_routes x join dms_route_outlets ro on ro.route_id = x.id where x.user_id = @userId and x.is_active and x.company_id = @companyId)
                order by r.partner_id, p.code
                """, new { companyId, userId, today, first })).ToList();
            var items = (await conn.QueryAsync<(int LevelId, int Id, string Code, string Name)>("""
                select li.level_id, i.id, i.code, i.name from dms_display_level_items li join items i on i.id = li.item_id where li.level_id = any(@ids) order by i.code
                """, new { ids = regs.Select(r => r.LevelId).Distinct().ToArray() })).ToLookup(x => x.LevelId);
            return Results.Ok(regs.Select(r => new
            {
                reg_id = r.RegId, partner_id = r.PartnerId, program = r.Program, level = r.Level, facings = r.Facings, position = r.Position,
                month_checks = r.MonthChecks, last_result = r.LastResult, items = items[r.LevelId].Select(x => new { id = x.Id, code = x.Code, name = x.Name }),
            }));
        }).RequirePerm(Perm.DmsField);

        f.MapPost("/visits/{cid:guid}/display", async (HttpContext ctx, Db db, Guid cid, DmsDisplayCheckInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var note = DmsStore.Clean(i.Note, 500, "Ghi chú");
            if (i.Facings is < 0 or > 1000) throw new ErpException("Số mặt kệ từ 0 đến 1000.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (await conn.ExecuteScalarAsync<long?>("select id from dms_display_checks where client_id = @c and company_id = @companyId", new { c = i.ClientId, companyId }, tx) is long done)
                return Results.Ok(new { id = done });
            var v = await DmsStore.MyVisitAsync(conn, tx, companyId, userId, cid);
            if (v.CheckoutAt is not null) throw new ErpException("Lần ghé đã kết thúc — vào điểm lại để chụp trưng bày.", 409);
            var r = await conn.QuerySingleOrDefaultAsync<(int PartnerId, int LevelId, bool Active)?>("""
                select r.partner_id, r.level_id, (p.is_active and @d::date between r.from_date and coalesce(r.to_date, p.valid_to) and @d::date between p.valid_from and p.valid_to)
                from dms_display_regs r join dms_display_programs p on p.id = r.program_id where r.id = @RegId and r.company_id = @companyId
                """, new { i.RegId, companyId, d = v.VisitDate }, tx) ?? throw new ErpException("Không tìm thấy đăng ký trưng bày.", 404);
            if (r.PartnerId != v.PartnerId) throw new ErpException("Đăng ký trưng bày không phải của điểm bán đang ghé.");
            if (!r.Active) throw new ErpException("Đăng ký trưng bày không còn hiệu lực.", 409);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_display_checks where reg_id = @RegId and visit_id = @Id)", new { i.RegId, v.Id }, tx))
                throw new ErpException("Lần ghé này đã ghi trưng bày cho chương trình này.", 409);
            var photos = await conn.ExecuteScalarAsync<int>("select count(*)::int from attachments where dms_visit_id = @Id", new { v.Id }, tx);
            if (photos == 0) throw new ErpException("Chụp ảnh trưng bày trước (nút Chụp ảnh) rồi ghi trưng bày.", 409);
            var required = (await conn.QueryAsync<(int Id, string Code)>("select i.id, i.code from dms_display_level_items li join items i on i.id = li.item_id where li.level_id = @LevelId",
                new { r.LevelId }, tx)).ToDictionary(x => x.Id, x => x.Code);
            var missing = (i.Missing ?? []).Distinct().ToList();
            if (missing.Any(m => !required.ContainsKey(m))) throw new ErpException("Hàng thiếu phải là hàng bắt buộc của mức trưng bày.");
            var missingText = missing.Count == 0 ? null : string.Join(", ", missing.Select(m => required[m]).Order(StringComparer.Ordinal));
            var id = await conn.ExecuteScalarAsync<long>("""
                insert into dms_display_checks(company_id, client_id, reg_id, visit_id, user_id, facings, missing_items, note, photos)
                values (@companyId, @ClientId, @RegId, @Id, @userId, @Facings, @missingText, @note, @photos) returning id
                """, new { companyId, i.ClientId, i.RegId, v.Id, userId, i.Facings, missingText, note, photos }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.DmsField);
    }

    // ---------------------------------------------------------------- dùng chung

    private sealed record RegRow(int Id, int ProgramId, DateTime FromDate, DateTime ProgramTo, string PartnerName);

    private static async Task<RegRow> LoadRegAsync(HttpContext ctx, NpgsqlConnection conn, NpgsqlTransaction tx, int id)
    {
        var r = await conn.QuerySingleOrDefaultAsync<(int ProgramId, DateTime From, DateTime ProgramTo, string Name, int? AreaId)?>("""
            select r.program_id, r.from_date::timestamp, p.valid_to::timestamp, pa.name, o.area_id from dms_display_regs r join dms_display_programs p on p.id = r.program_id
            join partners pa on pa.id = r.partner_id left join dms_outlets o on o.partner_id = r.partner_id where r.id = @id and r.company_id = @c for update of r
            """, new { id, c = ctx.CompanyId() }, tx) ?? throw new ErpException("Không tìm thấy đăng ký trưng bày.", 404);
        await DmsStore.EnsureAreaAsync(ctx, conn, tx, r.AreaId);
        return new(id, r.ProgramId, r.From, r.ProgramTo, r.Name);
    }

    public sealed class RewardRow
    {
        public int RegId { get; set; }
        public int PartnerId { get; set; }
        public string PartnerCode { get; set; } = "";
        public string PartnerName { get; set; } = "";
        public string? AreaName { get; set; }
        public string LevelName { get; set; } = "";
        public int Facings { get; set; }
        public decimal? RewardAmount { get; set; }
        public int? GiftItemId { get; set; }
        public string? GiftItemCode { get; set; }
        public decimal? GiftQty { get; set; }
        public DateTime FromDate { get; set; }
        public DateTime? ToDate { get; set; }
        public int Passes { get; set; }
        public int Fails { get; set; }
        public int Pending { get; set; }
        public int MinPasses { get; set; }
        public string Outcome { get; set; } = "";
        public int? RewardId { get; set; }
        public long? VoucherId { get; set; }
        public string? VoucherNo { get; set; }
        public long? InvoiceId { get; set; }
        public string? InvoiceNo { get; set; }
        public int? OrderId { get; set; }
        public string? OrderNo { get; set; }
        public decimal? SettledAmount { get; set; }
        public decimal? SettledGiftQty { get; set; }
        public string? Distributor { get; set; }
    }

    /// <summary>Đăng ký có hiệu lực trong tháng: số lần chấm đạt / không đạt / chờ chấm của tháng, kết quả, thưởng đã quyết toán.</summary>
    private static async Task<List<RewardRow>> RewardRowsAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, int[]? areas, int programId, int year, int month)
    {
        if (month is < 1 or > 12 || year is < 2000 or > 2100) throw new ErpException("Tháng / năm không hợp lệ.");
        var first = new DateTime(year, month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        var rows = (await conn.QueryAsync<RewardRow>($"""
            select r.id as "RegId", r.partner_id as "PartnerId", pa.code as "PartnerCode", pa.name as "PartnerName", a.name as "AreaName", l.name as "LevelName",
                   l.facings as "Facings", l.reward_amount as "RewardAmount", l.gift_item_id as "GiftItemId", gi.code as "GiftItemCode", l.gift_qty as "GiftQty",
                   r.from_date::timestamp as "FromDate", r.to_date::timestamp as "ToDate", p.min_passes as "MinPasses",
                   count(c.id) filter (where c.result = 'pass')::int as "Passes", count(c.id) filter (where c.result = 'fail')::int as "Fails",
                   count(c.id) filter (where c.result = 'pending')::int as "Pending",
                   w.id as "RewardId", w.voucher_id as "VoucherId", tv.voucher_no as "VoucherNo", w.invoice_id as "InvoiceId", hv.voucher_no as "InvoiceNo",
                   w.order_id as "OrderId", od.order_no as "OrderNo", w.amount as "SettledAmount", w.gift_qty as "SettledGiftQty"
            from dms_display_regs r join dms_display_programs p on p.id = r.program_id join dms_display_levels l on l.id = r.level_id
            join partners pa on pa.id = r.partner_id left join items gi on gi.id = l.gift_item_id
            left join dms_outlets o on o.partner_id = r.partner_id left join dms_areas a on a.id = o.area_id
            left join (dms_display_checks c join dms_visits v on v.id = c.visit_id and v.visit_date between @first::date and @last::date) on c.reg_id = r.id
            left join dms_display_rewards w on w.reg_id = r.id and w.year = @year and w.month = @month
            left join vouchers tv on tv.id = w.voucher_id left join vouchers hv on hv.id = w.invoice_id left join orders od on od.id = w.order_id
            where r.company_id = @companyId and r.program_id = @programId and r.from_date <= @last::date and coalesce(r.to_date, p.valid_to) >= @first::date and {AreaFilter}
            group by r.id, pa.id, a.id, l.id, gi.id, p.id, w.id, tv.id, hv.id, od.id
            order by pa.code
            """, new { companyId, programId, year, month, first, last, areas }, tx)).ToList();
        foreach (var r in rows)
        {
            r.Outcome = DmsRules.DisplayOutcome(r.Passes, r.Pending, r.MinPasses);
            r.Distributor = (await DmsStore.DistributorForAsync(conn, tx, r.PartnerId))?.Name;
        }
        return rows;
    }

    /// <summary>
    /// Chứng từ giảm giá hàng bán (TL, chỉ giá) trừ thưởng trên hoá đơn bán đã ghi sổ của điểm bán: chia theo giá trị từng mặt hàng × thuế suất × vụ việc
    /// của hoá đơn, không vượt phần còn lại của từng thuế suất (đã trừ khoản giảm trừ khác trên hoá đơn đó); ngày chứng từ = ngày hoá đơn; Nợ TK của chương trình.
    /// </summary>
    internal static async Task<(long Id, string Doc)> AllowanceAsync(NpgsqlConnection conn, NpgsqlTransaction tx, TradeService trade, int companyId, int userId, int partnerId,
        long invoiceId, DateTime first, decimal amount, string account, string desc, string periodLabel = "tháng thưởng", string partnerLabel = "điểm bán")
    {
        var hd = await conn.QuerySingleOrDefaultAsync<(string No, string Type, string Status, int? PartnerId, DateTime Date, string Currency)?>("""
            select voucher_no, voucher_type, status, partner_id, voucher_date::timestamp, currency from vouchers where id = @invoiceId and company_id = @companyId for update
            """, new { invoiceId, companyId }, tx) ?? throw new ErpException("Không tìm thấy hoá đơn bán.", 404);
        if (hd.Type != "HD" || hd.Status != "posted" || hd.PartnerId != partnerId)
            throw new ErpException($"Hoá đơn {hd.No} không phải hoá đơn bán đã ghi sổ của chính {partnerLabel}.");
        if (hd.Currency != "VND") throw new ErpException($"Hoá đơn {hd.No} không lập bằng VND.");
        if (hd.Date < first) throw new ErpException($"Hoá đơn {hd.No} ngày {hd.Date:dd/MM/yyyy} trước {periodLabel} — chọn hoá đơn từ {periodLabel} trở đi.");
        if (await conn.ExecuteScalarAsync<string?>("""
                select status from einvoices where (voucher_id = @invoiceId or id in (select einvoice_id from einvoice_vouchers where voucher_id = @invoiceId))
                  and status not in ('cancelled', 'replaced') limit 1
                """, new { invoiceId }, tx) is { } st)
            throw new ErpException($"Hoá đơn {hd.No} đã có hoá đơn điện tử ({(st is "draft" or "error" ? "bản nháp — xoá bản nháp trước" : "đã phát hành")}) — dòng thưởng phải nằm trên hoá đơn điện tử lập sau.", 409);
        var groups = (await conn.QueryAsync<(int ItemId, decimal? VatRate, int? JobId, decimal Net)>("""
            select item_id, vat_rate, job_id, sum(net_vnd) from trade_lines where voucher_id = @invoiceId group by item_id, vat_rate, job_id having sum(net_vnd) > 0
            order by item_id, vat_rate, job_id
            """, new { invoiceId }, tx)).ToList();
        if (groups.Count == 0) throw new ErpException($"Hoá đơn {hd.No} không có giá trị hàng hoá để trừ.");
        var used = (await conn.QueryAsync<(decimal? Rate, decimal Net)>("""
            select t.vat_rate, sum(t.net_vnd) from vouchers r join trade_lines t on t.voucher_id = r.id where r.rebate_invoice_id = @invoiceId and r.status = 'posted' group by t.vat_rate
            """, new { invoiceId }, tx)).ToDictionary(x => x.Rate ?? -1, x => x.Net);
        var parts = DmsRules.Spread(amount, groups.Select(x => x.Net).ToList());
        foreach (var rate in groups.Select((x, k) => (x.VatRate, Part: parts[k], x.Net)).GroupBy(x => x.VatRate))
        {
            var room = rate.Sum(x => x.Net) - used.GetValueOrDefault(rate.Key ?? -1);
            if (rate.Sum(x => x.Part) > room)
                throw new ErpException($"Số trừ {FinancialReports.Fmt(amount)} vượt giá trị hàng hoá còn trừ được trên hoá đơn {hd.No} (thuế suất " +
                                       $"{(rate.Key is decimal k ? k.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "%" : "không chịu thuế")}: còn {FinancialReports.Fmt(room)}) — chọn hoá đơn khác.");
        }
        var names = (await conn.QueryAsync<(int Id, string Name)>("select id, name from items where id = any(@ids)", new { ids = groups.Select(x => x.ItemId).Distinct().ToArray() }, tx))
            .ToDictionary(x => x.Id, x => x.Name);
        var lines = groups.Select((x, k) => (x, part: parts[k])).Where(x => x.part > 0)
            .Select(x => new TradeLineInput(x.x.ItemId, null, null, $"{desc} — {names[x.x.ItemId]}", 1, x.part, null, null, x.x.VatRate, null, x.x.JobId, null)).ToList();
        var vid = await trade.SaveInTxAsync(conn, tx, companyId, userId, new TradeInput("TL", null, hd.Date, null, partnerId, null, null, null,
            $"{desc} — trừ trên hoá đơn {hd.No}", null, null, null, null, null, null, null, false, lines, PriceOnly: true));
        await conn.ExecuteAsync("update vouchers set allowance_account = @account, rebate_invoice_id = @invoiceId where id = @vid", new { account, invoiceId, vid }, tx);
        await TradeService.RebuildInTxAsync(conn, tx, companyId, userId, vid, true);
        var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
        return (vid, $"chứng từ giảm giá {no} trừ trên hoá đơn {hd.No}");
    }

    private static async Task<object> LevelsAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int[] programIds)
    {
        var levels = (await conn.QueryAsync("""
            select l.id, l.program_id, l.seq, l.name, l.facings, l.position, l.reward_amount, l.gift_item_id, gi.code as gift_item_code, gi.name as gift_item_name, l.gift_qty,
                   exists(select 1 from dms_display_regs r where r.level_id = l.id) as used
            from dms_display_levels l left join items gi on gi.id = l.gift_item_id where l.program_id = any(@programIds) order by l.program_id, l.seq
            """, new { programIds }, tx)).ToList();
        var items = (await conn.QueryAsync<(int LevelId, int Id, string Code, string Name)>("""
            select li.level_id, i.id, i.code, i.name from dms_display_level_items li join items i on i.id = li.item_id
            where li.level_id in (select id from dms_display_levels where program_id = any(@programIds)) order by i.code
            """, new { programIds }, tx)).ToLookup(x => x.LevelId);
        return levels.Select(l => new
        {
            id = (int)l.id, seq = (int)l.seq, name = (string)l.name, facings = (int)l.facings, position = (string?)l.position, reward_amount = (decimal?)l.reward_amount,
            gift_item_id = (int?)l.gift_item_id, gift_item_code = (string?)l.gift_item_code, gift_item_name = (string?)l.gift_item_name, gift_qty = (decimal?)l.gift_qty,
            used = (bool)l.used, items = items[(int)l.id].Select(x => new { id = x.Id, code = x.Code, name = x.Name }),
        }).ToList();
    }

    private static async Task<int> SaveProgramAsync(HttpContext ctx, Db db, int? id, DmsDisplayProgramInput i)
    {
        var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
        var code = DmsStore.Clean(i.Code, 30, "Mã chương trình") ?? throw new ErpException("Nhập mã chương trình.");
        var name = DmsStore.Clean(i.Name, 200, "Tên chương trình") ?? throw new ErpException("Nhập tên chương trình.");
        var note = DmsStore.Clean(i.Note, 1000, "Ghi chú");
        var from = (i.ValidFrom ?? throw new ErpException("Nhập ngày bắt đầu.")).Date;
        var to = (i.ValidTo ?? throw new ErpException("Nhập ngày kết thúc.")).Date;
        if (to < from) throw new ErpException("Ngày kết thúc trước ngày bắt đầu.");
        if ((to - from).TotalDays > 1100) throw new ErpException("Một chương trình tối đa 3 năm.");
        var kind = i.RewardKind?.Trim() ?? "";
        if (kind is not ("allowance" or "gift")) throw new ErpException("Cách thưởng phải là trừ vào hoá đơn kế tiếp hoặc tặng hàng.");
        if (i.MinPasses is < 1 or > 31) throw new ErpException("Số lần chấm đạt tối thiểu mỗi tháng từ 1 đến 31.");
        var account = kind == "allowance" ? DmsStore.Clean(i.AllowanceAccount, 20, "TK ghi Nợ") ?? throw new ErpException("Chọn TK ghi Nợ khoản thưởng trừ trên hoá đơn.") : null;
        var levels = i.Levels ?? [];
        if (levels.Count == 0) throw new ErpException("Chương trình cần ít nhất một mức trưng bày.");
        if (levels.Count > 10) throw new ErpException("Tối đa 10 mức trưng bày.");
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        if (id is int x0)
        {
            var old = await conn.QuerySingleOrDefaultAsync<(string Kind, int Id)?>("select reward_kind, id from dms_display_programs where id = @x0 and company_id = @companyId for update",
                new { x0, companyId }, tx) ?? throw new ErpException("Không tìm thấy chương trình trưng bày.", 404);
            if (old.Kind != kind && await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_display_rewards w join dms_display_regs r on r.id = w.reg_id where r.program_id = @x0)", new { x0 }, tx))
                throw new ErpException("Chương trình đã quyết toán thưởng — không đổi cách thưởng.");
            if (await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from dms_display_regs where program_id = @x0 and (from_date < @from::date or from_date > @to::date or to_date > @to::date))
                    """, new { x0, from, to }, tx))
                throw new ErpException("Có điểm bán đăng ký ngoài thời gian mới của chương trình — sửa / kết thúc đăng ký trước.");
        }
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_display_programs where company_id = @companyId and code = @code and id <> coalesce(@id, 0))", new { companyId, code, id }, tx))
            throw new ErpException("Mã chương trình đã có.");
        if (i.OutletTypeId is int ot && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_outlet_types where id = @ot and company_id = @companyId)", new { ot, companyId }, tx))
            throw new ErpException("Loại điểm bán không thuộc đơn vị.");
        if (i.AreaId is int ar && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_areas where id = @ar and company_id = @companyId)", new { ar, companyId }, tx))
            throw new ErpException("Khu vực không thuộc đơn vị.");
        if (account is not null && !await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from accounts a where a.company_id = @companyId and a.code = @account and a.is_active
                              and not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code))
                """, new { companyId, account }, tx))
            throw new ErpException($"TK {account} không có trong hệ thống tài khoản hoặc không phải TK chi tiết đang dùng.");
        var clean = new List<(int? Id, string Name, int Facings, string? Position, decimal? Amount, int? Gift, decimal? GiftQty, List<int> Items)>();
        for (var k = 0; k < levels.Count; k++)
        {
            var l = levels[k];
            var label = $"Mức {k + 1}";
            var lname = DmsStore.Clean(l.Name, 200, label) ?? throw new ErpException($"{label}: nhập tên mức.");
            if (l.Facings is < 1 or > 1000) throw new ErpException($"{label}: số mặt kệ từ 1 đến 1000.");
            var pos = DmsStore.Clean(l.Position, 200, $"{label}: vị trí");
            decimal? amount = null, gq = null;
            int? gift = null;
            if (kind == "allowance")
            {
                amount = l.RewardAmount is > 0 && decimal.Round(l.RewardAmount.Value, 0) == l.RewardAmount ? l.RewardAmount
                    : throw new ErpException($"{label}: tiền thưởng mỗi tháng phải lớn hơn 0, không số lẻ.");
            }
            else
            {
                gift = l.GiftItemId ?? throw new ErpException($"{label}: chọn hàng tặng.");
                gq = l.GiftQty is > 0 && decimal.Round(l.GiftQty.Value, 3) == l.GiftQty ? l.GiftQty : throw new ErpException($"{label}: số lượng tặng phải lớn hơn 0, tối đa 3 số lẻ.");
                if (await conn.ExecuteScalarAsync<string?>("select item_type from items where id = @gift and company_id = @companyId", new { gift, companyId }, tx) is not { } gt)
                    throw new ErpException($"{label}: hàng tặng không thuộc đơn vị.");
                if (gt == "service") throw new ErpException($"{label}: hàng tặng phải là hàng có tồn kho (không phải dịch vụ).");
            }
            var its = (l.Items ?? []).Distinct().ToList();
            if (its.Count > 50) throw new ErpException($"{label}: tối đa 50 mặt hàng bắt buộc.");
            if (its.Count > 0 && await conn.ExecuteScalarAsync<int>("select count(*) from items where company_id = @companyId and id = any(@its)", new { companyId, its = its.ToArray() }, tx) != its.Count)
                throw new ErpException($"{label}: mặt hàng bắt buộc không thuộc đơn vị.");
            clean.Add((l.Id, lname, l.Facings, pos, amount, gift, gq, its));
        }
        int pid;
        if (id is int x)
        {
            pid = x;
            await conn.ExecuteAsync("""
                update dms_display_programs set code = @code, name = @name, valid_from = @from, valid_to = @to, outlet_type_id = @OutletTypeId, area_id = @AreaId, reward_kind = @kind,
                    allowance_account = @account, min_passes = @MinPasses, note = @note, is_active = @IsActive where id = @x
                """, new { x, code, name, from, to, i.OutletTypeId, i.AreaId, kind, account, i.MinPasses, note, i.IsActive }, tx);
        }
        else
            pid = await conn.ExecuteScalarAsync<int>("""
                insert into dms_display_programs(company_id, code, name, valid_from, valid_to, outlet_type_id, area_id, reward_kind, allowance_account, min_passes, note, is_active, created_by)
                values (@companyId, @code, @name, @from, @to, @OutletTypeId, @AreaId, @kind, @account, @MinPasses, @note, @IsActive, @userId) returning id
                """, new { companyId, code, name, from, to, i.OutletTypeId, i.AreaId, kind, account, i.MinPasses, note, i.IsActive, userId }, tx);
        // Mức đang có giữ id (đăng ký trỏ vào mức); mức đã có điểm bán đăng ký không xoá được.
        var existing = (await conn.QueryAsync<int>("select id from dms_display_levels where program_id = @pid", new { pid }, tx)).ToHashSet();
        if (clean.Any(c => c.Id is int lid && !existing.Contains(lid))) throw new ErpException("Mức trưng bày không thuộc chương trình.");
        var keep = clean.Where(c => c.Id is not null).Select(c => c.Id!.Value).ToHashSet();
        var drop = existing.Where(e => !keep.Contains(e)).ToArray();
        if (drop.Length > 0)
        {
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from dms_display_regs where level_id = any(@drop))", new { drop }, tx))
                throw new ErpException("Mức trưng bày đã có điểm bán đăng ký — không bỏ được.");
            await conn.ExecuteAsync("delete from dms_display_levels where id = any(@drop)", new { drop }, tx);
        }
        for (var k = 0; k < clean.Count; k++)
        {
            var c = clean[k];
            var lid = c.Id ?? 0;
            if (c.Id is null)
                lid = await conn.ExecuteScalarAsync<int>("""
                    insert into dms_display_levels(program_id, seq, name, facings, position, reward_amount, gift_item_id, gift_qty)
                    values (@pid, @seq, @Name, @Facings, @Position, @Amount, @Gift, @GiftQty) returning id
                    """, new { pid, seq = k + 1, c.Name, c.Facings, c.Position, c.Amount, c.Gift, c.GiftQty }, tx);
            else
                await conn.ExecuteAsync("""
                    update dms_display_levels set seq = @seq, name = @Name, facings = @Facings, position = @Position, reward_amount = @Amount, gift_item_id = @Gift, gift_qty = @GiftQty
                    where id = @lid
                    """, new { lid, seq = k + 1, c.Name, c.Facings, c.Position, c.Amount, c.Gift, c.GiftQty }, tx);
            await conn.ExecuteAsync("delete from dms_display_level_items where level_id = @lid", new { lid }, tx);
            foreach (var it in c.Items)
                await conn.ExecuteAsync("insert into dms_display_level_items(level_id, item_id) values (@lid, @it)", new { lid, it }, tx);
        }
        await Audit.WriteAsync(conn, tx, companyId, userId, id is null ? "create" : "update", "dms_display_program", pid, $"{code} — {name}");
        await tx.CommitAsync();
        return pid;
    }
}
