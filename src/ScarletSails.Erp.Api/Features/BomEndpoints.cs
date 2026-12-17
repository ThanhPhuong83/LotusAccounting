using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="Quantity">SL vật tư cho BaseQuantity sản phẩm.</param>
/// <param name="FixedLoss">Hao cố định mỗi lệnh sản xuất (265), không chia theo BaseQuantity.</param>
public sealed record BomLineInput(int MaterialId, decimal Quantity, decimal? LossRate, string? Note, decimal? FixedLoss = null, List<BomSubstituteInput>? Substitutes = null);
/// <param name="Factor">1 đơn vị vật tư chính bằng bao nhiêu đơn vị vật tư thay.</param>
public sealed record BomSubstituteInput(int MaterialId, decimal Factor, int Priority = 1, DateTime? ValidFrom = null, DateTime? ValidTo = null, string? Note = null);
/// <param name="Quantity">SL phụ phẩm, phế liệu dự kiến thu được khi làm BaseQuantity sản phẩm (266).</param>
/// <param name="Price">Giá thu hồi ước tính một đơn vị; null = chưa ước tính.</param>
public sealed record BomByproductInput(int ItemId, decimal Quantity, decimal? Price = null, string? Note = null);
/// <param name="BomId">Bộ cần sửa; null = bộ mặc định của sản phẩm (chưa có bộ nào thì tạo bộ 01).</param>
/// <param name="ValidFrom">Áp dụng từ ngày; null = sửa bản đang dùng.</param>
/// <param name="Reason">Lý do đổi; bắt buộc khi bộ đã có bản đang dùng.</param>
/// <param name="Byproducts">Phụ phẩm, phế liệu; null = giữ như bản đang dùng của bộ, rỗng = không có.</param>
public sealed record BomInput(List<BomLineInput>? Lines, DateTime? ValidFrom = null, decimal BaseQuantity = 1, int? BomId = null, string? Reason = null, List<BomByproductInput>? Byproducts = null);
public sealed record BomSetInput(string? Code, string? Name, string? Note, string? Kind = null, List<BomLineInput>? Lines = null, DateTime? ValidFrom = null, decimal BaseQuantity = 1, string? Reason = null, List<BomByproductInput>? Byproducts = null);
public sealed record BomSetEditInput(string? Code, string? Name, string? Note, bool? IsActive = null);
/// <param name="BomId">null = ngừng dùng định mức của sản phẩm từ ngày này.</param>
public sealed record BomDefaultInput(string? Kind, int? BomId, DateTime? ValidFrom);
public sealed record BomRejectInput(string? Note);
public sealed record BomApplyInput(int[]? LineIds);
public sealed record BomSettingsInput(bool Approval);

/// <summary>
/// Quản lý định mức (263): nhiều bộ cho một sản phẩm, mỗi bộ nhiều bản theo ngày, lý do đổi, duyệt (tuỳ chọn), đưa bản mới vào lệnh đang mở, cây cấu trúc, nơi dùng.
/// Sửa không ghi đè: luôn thêm bản mới, bản bị thay thành "replaced".
/// </summary>
public static class BomEndpoints
{
    private static string? Clean(string? s, int max, string label)
    {
        s = string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        return s?.Length > max ? throw new ErpException($"{label} tối đa {max} ký tự.") : s;
    }

    private static async Task<bool> ApprovalAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId)
        => await conn.ExecuteScalarAsync<bool?>("select bom_approval from company_settings where company_id = @companyId", new { companyId }, tx) ?? false;

    private static Task LockAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId)
        => conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('bom:' || @companyId))", new { companyId }, tx);

    /// <summary>Đơn vị phải duyệt định mức: đổi bộ mặc định, ngừng dùng, bỏ bản sắp áp dụng cũng là đổi định mức nên cần quyền duyệt.</summary>
    private static async Task EnsureCanSwitchAsync(HttpContext ctx, NpgsqlConnection conn, NpgsqlTransaction tx)
    {
        if (await ApprovalAsync(conn, tx, ctx.CompanyId()) && !ctx.User.HasPerm(Perm.BomApprove))
            throw new ErpException("Đơn vị bật duyệt định mức: việc này cần quyền Duyệt định mức.", 403);
    }

    private sealed record SetRow(int Id, int ProductId, string Code, string Name, string Kind, bool Active);

    private static async Task<SetRow> SetAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int id)
        => await conn.QuerySingleOrDefaultAsync<SetRow>("""
            select id as "Id", product_id as "ProductId", code as "Code", name as "Name", kind as "Kind", is_active as "Active" from boms where id = @id and company_id = @companyId
            """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy bộ định mức.", 404);

    private sealed record VersionRow(int Id, int BomId, int No, DateTime? From, string Status, int? CreatedBy);

    private static async Task<VersionRow> VersionAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int id)
        => await conn.QuerySingleOrDefaultAsync<VersionRow>("""
            select id as "Id", bom_id as "BomId", version_no as "No", valid_from::timestamp as "From", status as "Status", created_by as "CreatedBy"
            from bom_versions where id = @id and company_id = @companyId
            """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy bản định mức.", 404);

    /// <summary>Bản đang dùng hôm nay của bộ.</summary>
    private static async Task<(bool Has, DateTime? From)> CurrentAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int bomId)
    {
        var r = (await conn.QueryAsync<DateTime?>("""
            select valid_from::timestamp from bom_versions where bom_id = @bomId and status = 'active' and (valid_from is null or valid_from <= current_date)
            order by valid_from desc nulls last limit 1
            """, new { bomId }, tx)).ToList();
        return (r.Count > 0, r.FirstOrDefault());
    }

    /// <summary>Định mức mặc định hiện tại và sắp áp dụng của mọi sản phẩm — để phát hiện lặp vòng.</summary>
    private static async Task EnsureNoCycleAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int productId, int[] materials)
    {
        var edges = await conn.QueryAsync<(int, int)>("select distinct product_id, material_id from bom_norms where company_id = @companyId and (valid_to is null or valid_to >= current_date)", new { companyId }, tx);
        if (Boms.Cycle(productId, materials, edges) is not { } cycle) return;
        var codes = (await conn.QueryAsync<(int Id, string Code)>("select id, code from items where id = any(@c)", new { c = cycle.Distinct().ToArray() }, tx)).ToDictionary(x => x.Id, x => x.Code);
        throw new ErpException($"Định mức lặp vòng: {string.Join(" → ", cycle.Select(c => codes[c]))}. Một sản phẩm không thể là vật tư của chính nó.");
    }

    private static async Task CheckLinesAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int productId, List<BomLineInput> lines, decimal baseQuantity)
    {
        if (lines.Count == 0) throw new ErpException("Định mức phải có ít nhất một vật tư. Không dùng định mức nữa thì bấm Ngừng dùng.");
        if (baseQuantity <= 0) throw new ErpException("Số lượng sản phẩm của định mức phải lớn hơn 0.");
        if (lines.Any(l => l.Quantity <= 0)) throw new ErpException("Định mức phải lớn hơn 0.");
        if (lines.Any(l => l.LossRate is < 0 or >= 100)) throw new ErpException("Tỷ lệ hao hụt từ 0 đến dưới 100%.");
        if (lines.Any(l => l.MaterialId == productId)) throw new ErpException("Nguyên vật liệu không được trùng thành phẩm.");
        if (lines.Select(l => l.MaterialId).Distinct().Count() != lines.Count) throw new ErpException("Mỗi nguyên vật liệu chỉ một dòng.");
        if (lines.Any(l => l.FixedLoss < 0)) throw new ErpException("Hao cố định mỗi lệnh không được âm.");
        foreach (var l in lines.Where(l => l.Substitutes is { Count: > 0 }))
        {
            if (l.Substitutes!.Any(s => s.MaterialId == l.MaterialId)) throw new ErpException("Vật tư thay không được trùng vật tư chính.");
            if (l.Substitutes!.Any(s => s.MaterialId == productId)) throw new ErpException("Vật tư thay không được trùng thành phẩm.");
            if (l.Substitutes!.Select(s => s.MaterialId).Distinct().Count() != l.Substitutes!.Count) throw new ErpException("Mỗi vật tư thay chỉ khai một lần cho một vật tư chính.");
            if (l.Substitutes!.Any(s => s.Factor <= 0)) throw new ErpException("Tỷ lệ thay phải lớn hơn 0.");
            if (l.Substitutes!.Any(s => s.Priority is < 1 or > 99)) throw new ErpException("Thứ tự ưu tiên từ 1 đến 99.");
            if (l.Substitutes!.Any(s => s.ValidTo < s.ValidFrom)) throw new ErpException("Vật tư thay: đến ngày phải sau từ ngày.");
        }
        var ids = lines.Select(l => l.MaterialId).Concat(lines.SelectMany(l => l.Substitutes ?? []).Select(s => s.MaterialId)).Distinct().ToArray();
        if (await conn.ExecuteScalarAsync<int>("select count(*) from items where company_id = @companyId and id = any(@ids) and item_type <> 'service'", new { companyId, ids }, tx) != ids.Length)
            throw new ErpException("Nguyên vật liệu phải là hàng tồn kho của đơn vị (không phải dịch vụ).");
        await EnsureNoCycleAsync(conn, tx, companyId, productId, ids);
    }

    private static async Task CheckByproductsAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int productId, List<BomByproductInput> list)
    {
        if (list.Any(b => b.Quantity <= 0)) throw new ErpException("Số lượng phụ phẩm, phế liệu phải lớn hơn 0.");
        if (list.Any(b => b.Price is decimal p && (p < 0 || decimal.Round(p, 2) != p))) throw new ErpException("Giá thu hồi ước tính không âm, tối đa 2 số lẻ.");
        if (list.Any(b => b.ItemId == productId)) throw new ErpException("Phụ phẩm, phế liệu không được trùng thành phẩm.");
        var ids = list.Select(b => b.ItemId).Distinct().ToArray();
        if (ids.Length != list.Count) throw new ErpException("Mỗi phụ phẩm, phế liệu chỉ một dòng.");
        if (await conn.ExecuteScalarAsync<int>("select count(*) from items where company_id = @companyId and id = any(@ids) and item_type <> 'service'", new { companyId, ids }, tx) != ids.Length)
            throw new ErpException("Phụ phẩm, phế liệu phải là hàng tồn kho của đơn vị (không phải dịch vụ).");
    }

    /// <summary>Thêm bản mới vào bộ: không phải duyệt thì dùng ngay (thay bản cùng ngày bắt đầu), phải duyệt thì lưu nháp (thay bản nháp trước).</summary>
    private static async Task<(int Id, int No, bool Draft)> AddVersionAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, SetRow set, List<BomLineInput> lines, decimal baseQuantity,
        DateTime? validFrom, string? reason, List<BomByproductInput>? byproducts)
    {
        await CheckLinesAsync(conn, tx, companyId, set.ProductId, lines, baseQuantity);
        var (has, from) = await CurrentAsync(conn, tx, set.Id);
        // Không gửi phụ phẩm: giữ như bản đang dùng, quy theo số sản phẩm của bản mới.
        byproducts ??= (await conn.QueryAsync<BomByproductInput>("""
            select b.item_id as "ItemId", round(b.quantity / v.base_quantity * @baseQuantity, 6) as "Quantity", b.price as "Price", b.note as "Note"
            from bom_byproducts b join bom_versions v on v.id = b.version_id
            where v.id = (select id from bom_versions where bom_id = @Id and status = 'active' and (valid_from is null or valid_from <= current_date) order by valid_from desc nulls last limit 1)
            order by b.line_no
            """, new { set.Id, baseQuantity }, tx)).ToList();
        await CheckByproductsAsync(conn, tx, companyId, set.ProductId, byproducts);
        var start = Boms.Start(validFrom, has, from);
        reason = Clean(reason, 500, "Lý do đổi");
        if (has && reason is null) throw new ErpException("Nhập lý do đổi định mức.");
        var draft = await ApprovalAsync(conn, tx, companyId);
        await conn.ExecuteAsync("delete from bom_versions where bom_id = @Id and status = 'draft'", new { set.Id }, tx);
        if (!draft) await conn.ExecuteAsync("update bom_versions set status = 'replaced' where bom_id = @Id and status = 'active' and valid_from is not distinct from @start::date", new { set.Id, start }, tx);
        var (id, no) = await conn.QuerySingleAsync<(int, int)>("""
            insert into bom_versions(company_id, bom_id, version_no, valid_from, base_quantity, status, reason, created_by, approved_by, approved_at)
            values (@companyId, @bomId, (select coalesce(max(version_no), 0) + 1 from bom_versions where bom_id = @bomId), @start::date, @baseQuantity, @status, @reason, @userId,
                    case when @draft then null else @userId end, case when @draft then null else now() end) returning id, version_no
            """, new { companyId, bomId = set.Id, start, baseQuantity, status = draft ? "draft" : "active", reason, userId, draft }, tx);
        var n = 0;
        foreach (var l in lines)
        {
            var lineId = await conn.ExecuteScalarAsync<int>("""
                insert into bom_lines(company_id, version_id, line_no, material_id, quantity, loss_rate, note, fixed_loss) values (@companyId, @id, @n, @MaterialId, @Quantity, @loss, @note, @fixedLoss) returning id
                """, new { companyId, id, n = ++n, l.MaterialId, l.Quantity, loss = l.LossRate ?? 0, note = Clean(l.Note, 500, "Ghi chú"), fixedLoss = l.FixedLoss ?? 0 }, tx);
            foreach (var s in l.Substitutes ?? [])
                await conn.ExecuteAsync("""
                    insert into bom_substitutes(company_id, line_id, material_id, factor, priority, valid_from, valid_to, note) values (@companyId, @lineId, @MaterialId, @Factor, @Priority, @f::date, @t::date, @note)
                    """, new { companyId, lineId, s.MaterialId, s.Factor, s.Priority, f = s.ValidFrom?.Date, t = s.ValidTo?.Date, note = Clean(s.Note, 300, "Ghi chú vật tư thay") }, tx);
        }
        n = 0;
        foreach (var b in byproducts)
            await conn.ExecuteAsync("insert into bom_byproducts(company_id, version_id, line_no, item_id, quantity, price, note) values (@companyId, @id, @n, @ItemId, @Quantity, @Price, @note)",
                new { companyId, id, n = ++n, b.ItemId, b.Quantity, b.Price, note = Clean(b.Note, 300, "Ghi chú phụ phẩm") }, tx);
        return (id, no, draft);
    }

    private static string FromText(DateTime? d) => d is DateTime x ? $"từ {x:dd'/'MM'/'yyyy}" : "từ đầu";

    /// <summary>Đặt bộ mặc định (null = ngừng dùng định mức) từ ngày; lần đầu thì từ đầu. Không sửa lùi: các kỳ trước đã tính theo bộ cũ.</summary>
    private static async Task SetDefaultAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int productId, string kind, int? bomId, DateTime? validFrom)
    {
        var rows = (await conn.QueryAsync<(int Id, DateTime? From)>(
            "select id, valid_from::timestamp from bom_defaults where product_id = @productId and kind = @kind order by valid_from nulls first", new { productId, kind }, tx)).ToList();
        DateTime? from = rows.Count == 0 ? null : (validFrom ?? DateTime.Today).Date;
        var current = rows.LastOrDefault(r => r.From is null || r.From <= DateTime.Today);
        if (current.From is DateTime c && from < c)
            throw new ErpException($"Đổi bộ mặc định phải từ {c:dd'/'MM'/'yyyy} trở đi (bộ mặc định đang dùng bắt đầu ngày đó).");
        // Từ ngày này trở đi chỉ còn lựa chọn mới: bỏ các lần đổi sắp áp dụng đã đặt trước đó.
        await conn.ExecuteAsync("delete from bom_defaults where product_id = @productId and kind = @kind and valid_from >= @from::date", new { productId, kind, from }, tx);
        await conn.ExecuteAsync("insert into bom_defaults(company_id, product_id, kind, bom_id, valid_from, created_by) values (@companyId, @productId, @kind, @bomId, @from::date, @userId)",
            new { companyId, productId, kind, bomId, from, userId }, tx);
    }

    private static Task<int?> DefaultSetAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int productId, string kind)
        => conn.ExecuteScalarAsync<int?>("""
            select bom_id from bom_defaults where product_id = @productId and kind = @kind and (valid_from is null or valid_from <= current_date) order by valid_from desc nulls last limit 1
            """, new { productId, kind }, tx);

    private static async Task<SetRow> CreateSetAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int productId, string? code, string? name, string kind, string? note)
    {
        if (!Boms.Kinds.ContainsKey(kind)) throw new ErpException("Loại định mức không hợp lệ.");
        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from items where id = @productId and company_id = @companyId and item_type <> 'service')", new { productId, companyId }, tx))
            throw new ErpException("Thành phẩm phải là hàng tồn kho của đơn vị (không phải dịch vụ).");
        var codes = (await conn.QueryAsync<string>("select code from boms where product_id = @productId", new { productId }, tx)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        code = Clean(code, 20, "Mã bộ định mức") ?? Enumerable.Range(1, 999).Select(n => n.ToString("00")).First(c => !codes.Contains(c));
        if (codes.Contains(code)) throw new ErpException($"Sản phẩm đã có bộ định mức {code}.", 409);
        name = Clean(name, 200, "Tên bộ định mức") ?? (codes.Count == 0 && kind == "production" ? "Định mức chính" : Boms.Kinds[kind]);
        var id = await conn.ExecuteScalarAsync<int>(
            "insert into boms(company_id, product_id, code, name, kind, note, created_by) values (@companyId, @productId, @code, @name, @kind, @note, @userId) returning id",
            new { companyId, productId, code, name, kind, note = Clean(note, 500, "Ghi chú"), userId }, tx);
        // Bộ đầu tiên của loại sản xuất / gia công thành mặc định.
        if (kind != "trial" && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from bom_defaults where product_id = @productId and kind = @kind)", new { productId, kind }, tx))
            await SetDefaultAsync(conn, tx, companyId, userId, productId, kind, id, null);
        return new(id, productId, code, name, kind, true);
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/boms").RequireAuthorization().CompanyScope();

        // Định mức mặc định có hiệu lực tại ngày (hôm nay nếu không ghi).
        g.MapGet("", async (HttpContext ctx, Db db, int? productId, DateTime? date) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync($"""
                select n.line_id as id, n.bom_id, n.version_id, n.product_id, p.code as product_code, p.name as product_name, p.unit as product_unit,
                       n.material_id, m.code as material_code, m.name as material_name, m.unit as material_unit,
                       n.quantity, n.loss_rate, round(n.quantity * (1 + n.loss_rate / 100), 6) as gross_quantity, n.note, n.valid_from
                from bom_norms n join items p on p.id = n.product_id join items m on m.id = n.material_id
                where n.company_id = @companyId and n.kind = 'production' and (@productId::int is null or n.product_id = @productId) and {BomStore.At("@d::date")}
                order by p.code, m.code
                """, new { companyId = ctx.CompanyId(), productId, d = (date ?? DateTime.Today).Date }));
        }).RequirePerm(Perm.CatView);

        // Danh sách sản phẩm cho màn định mức: thành phẩm + mọi mặt hàng đã có bộ định mức.
        g.MapGet("/products", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var products = await conn.QueryAsync($"""
                select i.id, i.code, i.name, i.unit, (select count(*)::int from boms b where b.product_id = i.id and b.is_active) as sets, coalesce(c.lines, 0) as lines,
                       exists(select 1 from boms b join bom_versions v on v.bom_id = b.id where b.product_id = i.id and v.status = 'draft') as draft
                from items i left join (select n.product_id, count(*)::int as lines from bom_norms n
                                        where n.company_id = @companyId and n.kind = 'production' and {BomStore.At("current_date")} group by 1) c on c.product_id = i.id
                where i.company_id = @companyId and ((i.is_active and i.item_type = 'finished') or exists(select 1 from boms b where b.product_id = i.id))
                order by i.code
                """, new { companyId });
            return Results.Ok(new { approval = await ApprovalAsync(conn, null, companyId), products });
        }).RequirePerm(Perm.CatView);

        g.MapPut("/settings", async (HttpContext ctx, Db db, BomSettingsInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("insert into company_settings(company_id, bom_approval) values (@companyId, @Approval) on conflict (company_id) do update set bom_approval = excluded.bom_approval",
                new { companyId, i.Approval });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", "settings", companyId, i.Approval ? "Định mức phải duyệt" : "Định mức không phải duyệt");
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // Mọi bộ, mọi bản của một sản phẩm.
        g.MapGet("/{productId:int}/sets", async (HttpContext ctx, Db db, int productId) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var p = new { companyId, productId };
            var sets = await conn.QueryAsync("""
                select b.id, b.code, b.name, b.kind, b.is_active, b.note, (select count(*)::int from attachments a where a.bom_id = b.id) as files,
                       (select count(*)::int from production_order_lines l join bom_versions v on v.id = l.bom_version_id where v.bom_id = b.id) as orders
                from boms b where b.company_id = @companyId and b.product_id = @productId order by b.code
                """, p);
            var versions = await conn.QueryAsync("""
                select v.id, v.bom_id, v.version_no, v.valid_from,
                       case when v.status = 'active' then lead(v.valid_from) over (partition by v.bom_id, v.status order by v.valid_from nulls first) - 1 end as valid_to,
                       v.status, v.base_quantity, v.reason, v.reject_note, v.created_by, cu.full_name as created_by_name, v.created_at, au.full_name as approved_by_name, v.approved_at
                from bom_versions v join boms b on b.id = v.bom_id left join users cu on cu.id = v.created_by left join users au on au.id = v.approved_by
                where v.company_id = @companyId and b.product_id = @productId order by v.bom_id, v.version_no desc
                """, p);
            var lines = (await conn.QueryAsync("""
                select l.version_id, l.material_id, m.code as material_code, m.name as material_name, m.unit as material_unit, l.quantity, l.loss_rate, l.note, l.fixed_loss
                from bom_lines l join bom_versions v on v.id = l.version_id join boms b on b.id = v.bom_id join items m on m.id = l.material_id
                where l.company_id = @companyId and b.product_id = @productId order by l.version_id, l.line_no
                """, p)).ToList();
            var defaults = await conn.QueryAsync("""
                select d.kind, d.bom_id, b.code, d.valid_from, lead(d.valid_from) over (partition by d.kind order by d.valid_from nulls first) - 1 as valid_to
                from bom_defaults d left join boms b on b.id = d.bom_id where d.company_id = @companyId and d.product_id = @productId order by d.kind, d.valid_from nulls first
                """, p);
            var substitutes = await conn.QueryAsync("""
                select l.version_id, l.material_id as main_id, s.material_id, m.code as material_code, m.name as material_name, m.unit as material_unit, s.factor, s.priority, s.valid_from, s.valid_to, s.note
                from bom_substitutes s join bom_lines l on l.id = s.line_id join bom_versions v on v.id = l.version_id join boms b on b.id = v.bom_id join items m on m.id = s.material_id
                where s.company_id = @companyId and b.product_id = @productId order by s.priority, m.code
                """, p);
            var byproducts = await conn.QueryAsync("""
                select x.version_id, x.item_id, m.code as item_code, m.name as item_name, m.unit as item_unit, x.quantity, x.price, x.note
                from bom_byproducts x join bom_versions v on v.id = x.version_id join boms b on b.id = v.bom_id join items m on m.id = x.item_id
                where x.company_id = @companyId and b.product_id = @productId order by x.version_id, x.line_no
                """, p);
            return Results.Ok(new { sets, versions, lines, defaults, substitutes, byproducts });
        }).RequirePerm(Perm.CatView);

        // Giá ước tính của các vật tư (so sánh tiền vật tư giữa hai bản).
        g.MapGet("/prices", async (HttpContext ctx, Db db, string ids) =>
        {
            await using var conn = await db.OpenAsync();
            var list = ids.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => int.TryParse(x, out var n) ? n : 0).ToArray();
            // Bán thành phẩm có định mức: cộng từ vật tư của nó, như cây cấu trúc.
            var edges = (await BomStore.DefaultAsync(conn, null, ctx.CompanyId(), DateTime.Today)).Select(n => new BomEdge(n.ProductId, n.MaterialId, n.PerUnit)).ToList();
            var prices = await BomStore.PricesAsync(conn, ctx.CompanyId(), [.. list, .. edges.Select(e => e.MaterialId)]);
            var made = edges.ToLookup(e => e.ProductId);
            return Results.Ok(list.Distinct().Select(id => new
            {
                item_id = id, price = made.Contains(id) ? Boms.Tree(id, made[id].ToList(), edges, prices).Where(r => r.Level == 1).Sum(r => r.Amount) : prices.GetValueOrDefault(id),
            }));
        }).RequirePerm(Perm.CatView);

        // Lưu định mức: thêm bản mới cho bộ (null = bộ mặc định).
        g.MapPut("/{productId:int}", async (HttpContext ctx, Db db, int productId, BomInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var lines = i.Lines ?? [];
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await LockAsync(conn, tx, companyId);
            SetRow set;
            if (i.BomId is int bid) set = await SetAsync(conn, tx, companyId, bid);
            else if (await DefaultSetAsync(conn, tx, productId, "production") is int def) set = await SetAsync(conn, tx, companyId, def);
            else if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from boms where product_id = @productId and kind = 'production')", new { productId }, tx))
                throw new ErpException("Sản phẩm đang ngừng dùng định mức: chọn bộ định mức và đặt làm mặc định trước.");
            else set = await CreateSetAsync(conn, tx, companyId, userId, productId, null, null, "production", null);
            if (set.ProductId != productId) throw new ErpException("Bộ định mức không thuộc sản phẩm này.");
            if (!set.Active) throw new ErpException($"Bộ định mức {set.Code} đã ngừng dùng: bật lại trước khi sửa.");
            var v = await AddVersionAsync(conn, tx, companyId, userId, set, lines, i.BaseQuantity, i.ValidFrom, i.Reason, i.Byproducts);
            var reason = Clean(i.Reason, 500, "Lý do đổi");
            await Audit.WriteAsync(conn, tx, companyId, userId, "update", "bom", productId,
                $"Bộ {set.Code} bản {v.No}{(v.Draft ? " (chờ duyệt)" : "")}, {lines.Count} vật tư{(i.ValidFrom is DateTime f ? ", áp dụng " + FromText(f) : "")}{(reason is null ? "" : $": {reason}")}");
            await tx.CommitAsync();
            return Results.Ok(new { bom_id = set.Id, version_id = v.Id, version_no = v.No, draft = v.Draft });
        }).RequirePerm(Perm.CatEdit);

        g.MapPost("/{productId:int}/sets", async (HttpContext ctx, Db db, int productId, BomSetInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await LockAsync(conn, tx, companyId);
            var set = await CreateSetAsync(conn, tx, companyId, userId, productId, i.Code, i.Name, i.Kind ?? "production", i.Note);
            var v = await AddVersionAsync(conn, tx, companyId, userId, set, i.Lines ?? [], i.BaseQuantity, i.ValidFrom, i.Reason, i.Byproducts);
            await Audit.WriteAsync(conn, tx, companyId, userId, "create", "bom", productId, $"Thêm bộ {set.Code} {set.Name} ({Boms.Kinds[set.Kind].ToLowerInvariant()}){(v.Draft ? ", chờ duyệt" : "")}");
            await tx.CommitAsync();
            return Results.Ok(new { bom_id = set.Id, version_id = v.Id, version_no = v.No, draft = v.Draft });
        }).RequirePerm(Perm.CatEdit);

        // Đổi mã, tên, ghi chú; ngừng dùng / dùng lại bộ.
        g.MapPut("/sets/{id:int}", async (HttpContext ctx, Db db, int id, BomSetEditInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await LockAsync(conn, tx, companyId);
            var set = await SetAsync(conn, tx, companyId, id);
            var code = Clean(i.Code, 20, "Mã bộ định mức") ?? set.Code;
            var name = Clean(i.Name, 200, "Tên bộ định mức") ?? set.Name;
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from boms where product_id = @ProductId and lower(code) = lower(@code) and id <> @id)", new { set.ProductId, code, id }, tx))
                throw new ErpException($"Sản phẩm đã có bộ định mức {code}.", 409);
            var active = i.IsActive ?? set.Active;
            if (set.Active && !active)
            {
                await EnsureCanSwitchAsync(ctx, conn, tx);
                // Đang hoặc sắp là mặc định: từ hôm nay sản phẩm không còn định mức mặc định; các kỳ trước giữ nguyên.
                await conn.ExecuteAsync("delete from bom_defaults where product_id = @ProductId and bom_id = @id and valid_from > current_date", new { set.ProductId, id }, tx);
                if (set.Kind != "trial" && await DefaultSetAsync(conn, tx, set.ProductId, set.Kind) == id)
                    await SetDefaultAsync(conn, tx, companyId, userId, set.ProductId, set.Kind, null, DateTime.Today);
            }
            await conn.ExecuteAsync("update boms set code = @code, name = @name, note = @note, is_active = @active where id = @id", new { id, code, name, note = Clean(i.Note, 500, "Ghi chú"), active }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "update", "bom", set.ProductId, $"Bộ {code}{(active == set.Active ? ": sửa tên, ghi chú" : active ? ": dùng lại" : ": ngừng dùng")}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        g.MapDelete("/sets/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await LockAsync(conn, tx, companyId);
            var set = await SetAsync(conn, tx, companyId, id);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from production_order_lines l join bom_versions v on v.id = l.bom_version_id where v.bom_id = @id)", new { id }, tx))
                throw new ErpException($"Bộ định mức {set.Code} đã dùng ở lệnh sản xuất: chỉ ngừng dùng được.", 409);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from bom_norms where company_id = @companyId and bom_id = @id)", new { companyId, id }, tx))
                throw new ErpException($"Bộ định mức {set.Code} đang hoặc từng là mặc định: chỉ ngừng dùng được, để số liệu các kỳ trước không đổi.", 409);
            await conn.ExecuteAsync("delete from boms where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "bom", set.ProductId, $"Xoá bộ {set.Code} {set.Name}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        g.MapPut("/{productId:int}/default", async (HttpContext ctx, Db db, int productId, BomDefaultInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var kind = i.Kind ?? "production";
            if (kind is not ("production" or "subcontract")) throw new ErpException("Chỉ định mức sản xuất, gia công ngoài có bộ mặc định.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await LockAsync(conn, tx, companyId);
            await EnsureCanSwitchAsync(ctx, conn, tx);
            SetRow? set = null;
            if (i.BomId is int id)
            {
                set = await SetAsync(conn, tx, companyId, id);
                if (set.ProductId != productId || set.Kind != kind) throw new ErpException("Bộ định mức không đúng sản phẩm hoặc loại.");
                if (!set.Active) throw new ErpException($"Bộ định mức {set.Code} đã ngừng dùng.");
                var materials = (await conn.QueryAsync<int>(
                    "select distinct l.material_id from bom_lines l join bom_versions v on v.id = l.version_id where v.bom_id = @id and v.status = 'active'", new { id }, tx)).ToArray();
                if (materials.Length == 0) throw new ErpException($"Bộ định mức {set.Code} chưa có bản nào được duyệt.");
                await EnsureNoCycleAsync(conn, tx, companyId, productId, materials);
            }
            else if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from bom_defaults where product_id = @productId and company_id = @companyId and kind = @kind)", new { productId, companyId, kind }, tx))
                throw new ErpException("Sản phẩm chưa có định mức.", 404);
            await SetDefaultAsync(conn, tx, companyId, userId, productId, kind, i.BomId, i.ValidFrom);
            await Audit.WriteAsync(conn, tx, companyId, userId, "update", "bom", productId,
                $"{(set is null ? "Ngừng dùng định mức" : $"Bộ {set.Code} làm mặc định")} {Boms.Kinds[kind].ToLowerInvariant()} {FromText((i.ValidFrom ?? DateTime.Today).Date)}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        g.MapPost("/versions/{id:int}/approve", async (HttpContext ctx, Db db, int id) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await LockAsync(conn, tx, companyId);
            var v = await VersionAsync(conn, tx, companyId, id);
            if (v.Status != "draft") throw new ErpException("Bản định mức này không chờ duyệt.");
            if (v.CreatedBy == userId) throw new ErpException("Người lập không tự duyệt định mức của mình.", 403);
            var set = await SetAsync(conn, tx, companyId, v.BomId);
            var (has, from) = await CurrentAsync(conn, tx, set.Id);
            Boms.Start(v.From, has, from);
            var materials = (await conn.QueryAsync<int>("""
                select material_id from bom_lines where version_id = @id union select s.material_id from bom_substitutes s join bom_lines l on l.id = s.line_id where l.version_id = @id
                """, new { id }, tx)).ToArray();
            await EnsureNoCycleAsync(conn, tx, companyId, set.ProductId, materials);
            await conn.ExecuteAsync("update bom_versions set status = 'replaced' where bom_id = @BomId and status = 'active' and valid_from is not distinct from @From::date", new { v.BomId, v.From }, tx);
            await conn.ExecuteAsync("update bom_versions set status = 'active', reject_note = null, approved_by = @userId, approved_at = now() where id = @id", new { id, userId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "approve", "bom", set.ProductId, $"Duyệt bộ {set.Code} bản {v.No}, áp dụng {FromText(v.From)}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.BomApprove);

        g.MapPost("/versions/{id:int}/reject", async (HttpContext ctx, Db db, int id, BomRejectInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var note = Clean(i.Note, 500, "Lý do trả lại") ?? throw new ErpException("Nhập lý do trả lại.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await LockAsync(conn, tx, companyId);
            var v = await VersionAsync(conn, tx, companyId, id);
            if (v.Status != "draft") throw new ErpException("Bản định mức này không chờ duyệt.");
            var set = await SetAsync(conn, tx, companyId, v.BomId);
            await conn.ExecuteAsync("update bom_versions set reject_note = @note where id = @id", new { id, note }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "reject", "bom", set.ProductId, $"Trả lại bộ {set.Code} bản {v.No}: {note}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.BomApprove);

        // Bỏ bản chờ duyệt, hoặc bản sắp áp dụng (chưa tới ngày, chưa lệnh nào dùng).
        g.MapDelete("/versions/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await LockAsync(conn, tx, companyId);
            var v = await VersionAsync(conn, tx, companyId, id);
            var set = await SetAsync(conn, tx, companyId, v.BomId);
            if (v.Status != "draft")
            {
                if (v.Status != "active" || v.From is not DateTime f || f <= DateTime.Today) throw new ErpException("Chỉ bỏ được bản chờ duyệt hoặc bản chưa tới ngày áp dụng.");
                if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from production_order_lines where bom_version_id = @id)", new { id }, tx))
                    throw new ErpException("Đã có lệnh sản xuất dùng bản này.", 409);
                await EnsureCanSwitchAsync(ctx, conn, tx);
            }
            await conn.ExecuteAsync("delete from bom_versions where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "delete", "bom", set.ProductId, $"Bỏ bộ {set.Code} bản {v.No} ({(v.Status == "draft" ? "chờ duyệt" : "sắp áp dụng")})");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);

        // Lệnh sản xuất đang mở của sản phẩm: lệnh nào lấy được bản này.
        g.MapGet("/versions/{id:int}/orders", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok((await conn.QueryAsync<OpenOrder>(OpenOrderSql, new { id, companyId = ctx.CompanyId() })).Select(o => new
            {
                line_id = o.LineId, order_id = o.OrderId, code = o.Code, order_date = o.OrderDate, due_date = o.DueDate, quantity = o.Quantity, completed = o.Completed, bom = o.Bom,
                blocked = o.Blocked,
            }));
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/versions/{id:int}/apply", async (HttpContext ctx, Db db, int id, BomApplyInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var ids = (i.LineIds ?? []).Distinct().ToArray();
            if (ids.Length == 0) throw new ErpException("Chưa chọn lệnh sản xuất.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var v = await VersionAsync(conn, tx, companyId, id);
            if (v.Status != "active") throw new ErpException("Bản định mức chưa được dùng.");
            await conn.ExecuteAsync("select 1 from production_orders o join production_order_lines l on l.order_id = o.id where l.id = any(@ids) and o.company_id = @companyId for update of o",
                new { ids, companyId }, tx);
            var open = (await conn.QueryAsync<OpenOrder>(OpenOrderSql, new { id, companyId }, tx)).ToDictionary(o => o.LineId);
            foreach (var lid in ids)
            {
                if (!open.TryGetValue(lid, out var o)) throw new ErpException("Lệnh sản xuất không còn mở hoặc không làm sản phẩm này.", 409);
                if (o.Blocked is { } why) throw new ErpException($"Lệnh {o.Code}: {why}.", 409);
            }
            var norms = await BomStore.VersionAsync(conn, tx, companyId, id);
            foreach (var lid in ids)
            {
                await ProductionOrderEndpoints.SnapshotBomAsync(conn, tx, open[lid].OrderId, lid, norms);
                await Audit.WriteAsync(conn, tx, companyId, userId, "update", "production_orders", open[lid].OrderId, $"{open[lid].Code}: lấy định mức bản {v.No}");
            }
            await tx.CommitAsync();
            return Results.Ok(new { applied = ids.Length });
        }).RequirePerm(Perm.VoucherEdit);

        // Bộ định mức chọn được cho lệnh sản xuất lập ngày này.
        g.MapGet("/options", async (HttpContext ctx, Db db, DateTime? date) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select b.id, b.product_id, b.code, b.name, b.kind,
                       b.id is not distinct from (select d.bom_id from bom_defaults d where d.product_id = b.product_id and d.kind = 'production' and (d.valid_from is null or d.valid_from <= @d::date)
                                                  order by d.valid_from desc nulls last limit 1) as is_default
                from boms b where b.company_id = @companyId and b.is_active and b.kind in ('production', 'trial')
                  and exists(select 1 from bom_versions v where v.bom_id = b.id and v.status = 'active' and (v.valid_from is null or v.valid_from <= @d::date))
                order by b.product_id, b.code
                """, new { companyId = ctx.CompanyId(), d = (date ?? DateTime.Today).Date }));
        }).RequirePerm(Perm.VoucherView);

        // Cây cấu trúc nhiều cấp; versionId: xem theo bản cụ thể, không ghi thì định mức mặc định tại ngày.
        g.MapGet("/{productId:int}/tree", async (HttpContext ctx, Db db, int productId, DateTime? date, int? versionId) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var edges = (await BomStore.DefaultAsync(conn, null, companyId, date ?? DateTime.Today)).Select(n => new BomEdge(n.ProductId, n.MaterialId, n.PerUnit)).ToList();
            var root = versionId is int vid
                ? (await BomStore.VersionAsync(conn, null, companyId, vid)).Where(n => n.ProductId == productId).Select(n => new BomEdge(n.ProductId, n.MaterialId, n.PerUnit)).ToList()
                : edges.Where(e => e.ProductId == productId).ToList();
            var ids = edges.Concat(root).Select(e => e.MaterialId).Distinct().ToArray();
            var items = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit)>("select id, code, name, unit from items where id = any(@ids)", new { ids })).ToDictionary(x => x.Id);
            var prices = await BomStore.PricesAsync(conn, companyId, ids);
            var rows = Boms.Tree(productId, root, edges, prices);
            return Results.Ok(new
            {
                amount = decimal.Round(rows.Where(r => r.Level == 1).Sum(r => r.Amount), 2),
                rows = rows.Select((r, k) => new
                {
                    id = k + 1, level = r.Level, item_id = r.ItemId, item_code = items[r.ItemId].Code, item_name = items[r.ItemId].Name, unit = items[r.ItemId].Unit, per_parent = r.PerParent,
                    per_root = decimal.Round(r.PerRoot, 6), has_bom = r.HasBom, price = r.HasBom ? (decimal?)null : prices.GetValueOrDefault(r.ItemId), amount = decimal.Round(r.Amount, 2),
                }),
            });
        }).RequirePerm(Perm.CatView);

        // Vật tư nằm trong những sản phẩm nào: trực tiếp thì từng bộ đang dùng một dòng, qua bán thành phẩm thì theo bộ mặc định sản xuất.
        g.MapGet("/where-used/{itemId:int}", async (HttpContext ctx, Db db, int itemId, DateTime? date) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var norms = (await conn.QueryAsync<(int ProductId, int MaterialId, decimal Quantity, decimal LossRate, string Code, string Kind, bool IsDefault)>("""
                select b.product_id, l.material_id, round(l.quantity / v.base_quantity, 10), l.loss_rate, b.code, b.kind,
                       b.id is not distinct from (select d.bom_id from bom_defaults d where d.product_id = b.product_id and d.kind = b.kind and (d.valid_from is null or d.valid_from <= @d::date)
                                                  order by d.valid_from desc nulls last limit 1)
                from boms b join lateral (select id, base_quantity from bom_versions x where x.bom_id = b.id and x.status = 'active' and (x.valid_from is null or x.valid_from <= @d::date)
                                          order by x.valid_from desc nulls last limit 1) v on true
                join bom_lines l on l.version_id = v.id where b.company_id = @companyId and b.is_active
                """, new { companyId, d = (date ?? DateTime.Today).Date })).ToList();
            var direct = norms.Where(n => n.MaterialId == itemId).ToList();
            // Khai làm vật tư thay cho vật tư khác (265).
            var asSubstitute = (await conn.QueryAsync<(int ProductId, string Main, decimal Per, string Code, string Kind)>("""
                select b.product_id, i.code, round(l.quantity / v.base_quantity * (1 + l.loss_rate / 100) * s.factor, 10), b.code, b.kind
                from boms b join lateral (select id, base_quantity from bom_versions x where x.bom_id = b.id and x.status = 'active' and (x.valid_from is null or x.valid_from <= @d::date)
                                          order by x.valid_from desc nulls last limit 1) v on true
                join bom_lines l on l.version_id = v.id join bom_substitutes s on s.line_id = l.id join items i on i.id = l.material_id
                where b.company_id = @companyId and b.is_active and s.material_id = @itemId and (s.valid_to is null or s.valid_to >= @d::date)
                """, new { companyId, itemId, d = (date ?? DateTime.Today).Date })).ToList();
            var edges = norms.Where(n => n.IsDefault && n.Kind == "production").Select(n => new BomEdge(n.ProductId, n.MaterialId, ProductionOrders.PerUnit(n.Quantity, n.LossRate))).ToList();
            var above = Boms.WhereUsed(itemId, edges).Where(u => u.Level > 1).ToList();
            var ids = direct.Select(n => n.ProductId).Concat(asSubstitute.Select(x => x.ProductId)).Concat(above.SelectMany(u => new[] { u.ProductId, u.ViaId })).Distinct().ToArray();
            var items = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit)>("select id, code, name, unit from items where id = any(@ids)", new { ids })).ToDictionary(x => x.Id);
            return Results.Ok(direct.Select(n => (Level: 1, n.ProductId, Via: (string?)null, Per: ProductionOrders.PerUnit(n.Quantity, n.LossRate), Set: $"{n.Code} · {Boms.Kinds[n.Kind]}", n.IsDefault))
                .Concat(asSubstitute.Select(x => (Level: 1, x.ProductId, Via: (string?)null, x.Per, Set: $"{x.Code} · {Boms.Kinds[x.Kind]} · thay cho {x.Main}", IsDefault: false)))
                .Concat(above.Select(u => (u.Level, u.ProductId, Via: (string?)items[u.ViaId].Code, Per: u.PerUnit, Set: "", IsDefault: true)))
                .OrderBy(x => x.Level).ThenBy(x => items[x.ProductId].Code, StringComparer.Ordinal)
                .Select((x, k) => new
                {
                    id = k + 1, level = x.Level, product_id = x.ProductId, product_code = items[x.ProductId].Code, product_name = items[x.ProductId].Name, product_unit = items[x.ProductId].Unit,
                    via = x.Via, per_unit = decimal.Round(x.Per, 6), bom = x.Set, is_default = x.IsDefault,
                }));
        }).RequirePerm(Perm.CatView);
    }

    private sealed record OpenOrder(int LineId, int OrderId, string Code, DateTime OrderDate, DateTime? DueDate, decimal Quantity, decimal Completed, string? Bom, string? Blocked);

    private const string OpenOrderSql = """
        select l.id as "LineId", o.id as "OrderId", o.code as "Code", o.order_date::timestamp as "OrderDate", o.due_date::timestamp as "DueDate", l.quantity as "Quantity", c.q as "Completed",
               b.code || ' · bản ' || cv.version_no as "Bom",
               case when l.bom_version_id = t.id then 'đang dùng bản này'
                    when exists(select 1 from vouchers v where v.production_order_id = o.id and v.voucher_type = 'XK') then 'đã xuất vật tư'
                    when c.q > 0 then 'đã báo hoàn thành' end as "Blocked"
        from bom_versions t join boms tb on tb.id = t.bom_id
        join production_order_lines l on l.item_id = tb.product_id join production_orders o on o.id = l.order_id and o.company_id = t.company_id and o.status = 'open' and o.toll_order_id is null and not o.is_rework -- lệnh gia công lấy định mức ở đơn (271), lệnh làm lại có vật tư riêng (272)
        cross join lateral (select coalesce(sum(quantity), 0) as q from production_completions where line_id = l.id) c
        left join bom_versions cv on cv.id = l.bom_version_id left join boms b on b.id = cv.bom_id
        where t.id = @id and t.company_id = @companyId order by o.order_date, o.code
        """;
}
