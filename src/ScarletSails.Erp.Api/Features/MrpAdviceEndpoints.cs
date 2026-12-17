using System.Text.Json;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record MrpSettingsInput(int? FenceDays, bool Advice, int Tolerance = 0, int? Horizon = null);
/// <param name="MoveStart">Dời cả ngày lệnh theo ngày hoàn thành (chỉ lệnh chưa xuất vật tư, chưa báo hoàn thành, chưa báo cáo công đoạn).</param>
public sealed record MrpAdviceApplyInput(int[] Ids, bool MoveStart = true);

/// <summary>
/// Nhắc điều chỉnh chứng từ đang có và truy nhu cầu (268). Đơn mua, đề nghị mua, lệnh gia công: chỉ nhắc, người dùng tự sửa chứng từ sau khi thống nhất với bên ngoài.
/// Lệnh sản xuất: áp dụng được các dòng đã chọn, chỉ khi lệnh chưa đổi từ lúc chạy hoạch định.
/// </summary>
public static class MrpAdviceEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private sealed record AdviceRow(int Id, string Action, string DocKind, int DocId, int LineId, string ItemCode, decimal Quantity, decimal NewQuantity, DateTime OldDate, DateTime? NewDate,
        string Reason, DateTime? AppliedAt);
    private sealed record MoRow(int Id, string Code, string Status, DateTime OrderDate, DateTime? DueDate, bool Issued, bool Reported);
    private sealed record MoLine(int Id, int ItemId, string Code, decimal Quantity, decimal Completed);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/mrp").RequireAuthorization().CompanyScope();

        g.MapGet("/settings", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await MrpEndpoints.SettingsAsync(conn, null, ctx.CompanyId());
            return Results.Ok(new { fence_days = s.FenceDays, advice = s.Advice, tolerance = s.Tolerance, horizon = s.Horizon,
                own_fence = await conn.ExecuteScalarAsync<int>("select count(*)::int from items where company_id = @companyId and is_active and fence_days is not null", new { companyId = ctx.CompanyId() }) });
        }).RequirePerm(Perm.VoucherView);

        g.MapPut("/settings", async (HttpContext ctx, Db db, MrpSettingsInput i) =>
        {
            if (i.FenceDays is < 1 or > 365) throw new ErpException("Số ngày giữ nguyên từ 1 đến 365; để trống là không giữ.");
            if (i.Tolerance is < 0 or > 365) throw new ErpException("Số ngày lệch bỏ qua từ 0 đến 365.");
            if (i.Horizon is < 1 or > 730) throw new ErpException("Số ngày xét kéo sớm từ 1 đến 730; để trống là không giới hạn.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                insert into company_settings(company_id, mrp_fence_days, mrp_advice, mrp_advice_tolerance, mrp_advice_horizon, updated_by, updated_at)
                values (@companyId, @FenceDays, @Advice, @Tolerance, @Horizon, @u, now())
                on conflict (company_id) do update set mrp_fence_days = excluded.mrp_fence_days, mrp_advice = excluded.mrp_advice, mrp_advice_tolerance = excluded.mrp_advice_tolerance,
                    mrp_advice_horizon = excluded.mrp_advice_horizon, updated_by = excluded.updated_by, updated_at = now()
                """, new { companyId, i.FenceDays, i.Advice, i.Tolerance, i.Horizon, u = ctx.UserId() });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", "settings", companyId,
                $"Hoạch định vật tư: giữ nguyên {(i.FenceDays is int f ? $"{f} ngày" : "không")}; nhắc điều chỉnh {(i.Advice ? $"bật, bỏ qua lệch dưới {i.Tolerance} ngày, kéo sớm {(i.Horizon is int h ? $"tối đa {h} ngày" : "không giới hạn")}" : "tắt")}");
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        // Áp dụng nhắc điều chỉnh cho lệnh sản xuất đã chọn: đổi ngày hoàn thành, giảm số lượng, huỷ lệnh không còn cần.
        g.MapPost("/runs/{id:int}/advices/apply", async (HttpContext ctx, Db db, int id, MrpAdviceApplyInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            var ids = (i.Ids ?? []).Distinct().ToArray();
            if (ids.Length == 0) throw new ErpException("Chưa chọn dòng nhắc nào.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var rows = (await conn.QueryAsync<AdviceRow>("""
                select a.id as "Id", a.action as "Action", a.doc_kind as "DocKind", a.doc_id as "DocId", a.line_id as "LineId", i.code as "ItemCode", a.quantity as "Quantity",
                       a.new_quantity as "NewQuantity", a.old_date::timestamp as "OldDate", a.new_date::timestamp as "NewDate", a.reason as "Reason", a.applied_at::timestamp as "AppliedAt"
                from mrp_advices a join mrp_runs r on r.id = a.run_id join items i on i.id = a.item_id
                where a.run_id = @id and r.company_id = @companyId and a.id = any(@ids) for update of a
                """, new { id, companyId, ids }, tx)).ToList();
            if (rows.Count != ids.Length) throw new ErpException("Có dòng nhắc không thuộc lần chạy này.", 404);
            if (rows.Any(r => r.DocKind != "MO")) throw new ErpException("Chỉ áp dụng được cho lệnh sản xuất. Đơn mua, đề nghị mua, lệnh gia công: mở chứng từ, thống nhất với nhà cung cấp rồi sửa.");
            if (rows.FirstOrDefault(r => r.AppliedAt is not null) is { } again) throw new ErpException($"{again.ItemCode}: dòng nhắc này đã áp dụng.", 409);
            var done = new List<object>();
            foreach (var grp in rows.GroupBy(r => r.DocId).OrderBy(x => x.Key))
                done.Add(new { id = grp.Key, text = await ApplyAsync(conn, tx, companyId, userId, grp.Key, [.. grp], i.MoveStart) });
            await conn.ExecuteAsync("update mrp_advices set applied_at = now(), applied_by = @userId where id = any(@ids)", new { ids, userId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "apply", "mrp_runs", id, $"Áp dụng {ids.Length} dòng nhắc điều chỉnh lệnh sản xuất");
            await tx.CommitAsync();
            return Results.Ok(done);
        }).RequirePerm(Perm.VoucherEdit);

        // Truy nhu cầu theo số liệu của một lần chạy (gồm cả lệnh dự kiến của lần chạy đó).
        g.MapGet("/runs/{id:int}/pegging", async (HttpContext ctx, Db db, int id, string kind, int doc) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var r = await conn.QuerySingleOrDefaultAsync<(int Id, string? Pegs, DateTime End)>("select id, pegs::text, end_date::timestamp from mrp_runs where id = @id and company_id = @companyId", new { id, companyId });
            if (r.Id == 0) throw new ErpException("Không tìm thấy lần chạy MRP.", 404);
            if (r.Pegs is null) throw new ErpException("Lần chạy này có trước khi phần mềm ghi nguồn phục vụ nhu cầu. Chạy lại hoạch định để xem.");
            return Results.Ok(await PegViewAsync(conn, companyId, JsonSerializer.Deserialize<List<MrpPeg>>(r.Pegs, Json)!, kind, doc, r.End));
        }).RequirePerm(Perm.VoucherView);

        // Truy nhu cầu tính ngay theo số liệu hiện tại, mọi kho — mở từ màn đơn bán, đơn mua, lệnh sản xuất.
        g.MapGet("/pegging", async (HttpContext ctx, Db db, string kind, int doc) =>
        {
            var companyId = ctx.CompanyId();
            var today = DateTime.Today;
            await using var conn = await db.OpenAsync();
            await CheckDocAsync(conn, companyId, kind, doc);
            // Đủ xa để thấy mọi đơn, lệnh đang mở.
            var far = await conn.ExecuteScalarAsync<DateTime?>("""
                select max(d)::timestamp from (
                    select coalesce(delivery_date, order_date) as d from orders where company_id = @companyId and status = 'open'
                    union all select coalesce(due_date, order_date) from production_orders where company_id = @companyId and status = 'open'
                    union all select coalesce(due_date, order_date) from subcontract_orders where company_id = @companyId and status = 'open') x
                """, new { companyId }) ?? today;
            var end = far < today.AddDays(90) ? today.AddDays(90) : far > today.AddYears(2) ? today.AddYears(2) : far;
            var (result, _, _) = await MrpEndpoints.ComputeAsync(conn, null, companyId, today, end, "day", new MrpRunInput(null, null, null), null);
            return Results.Ok(await PegViewAsync(conn, companyId, result.Pegs, kind, doc, end));
        }).RequirePerm(Perm.VoucherView);
    }

    internal static Task<IEnumerable<dynamic>> ListAsync(NpgsqlConnection conn, int runId) => conn.QueryAsync("""
        select a.id, a.item_id, i.code as item_code, i.name as item_name, i.unit, a.action, a.doc_kind, a.doc_id, a.line_id, a.quantity, a.new_quantity, a.old_date, a.new_date, a.reason,
               a.applied_at, u.full_name as applied_by_name, coalesce(o.order_no, po.code, so.order_no) as doc_no, coalesce(o.status, po.status, so.status) as doc_status,
               coalesce(p.name, sp.name) as partner_name, a.plant_id, pl.code as plant_code
        from mrp_advices a join items i on i.id = a.item_id left join users u on u.id = a.applied_by
        left join orders o on a.doc_kind in ('PO', 'PR') and o.id = a.doc_id left join partners p on p.id = o.partner_id and a.doc_kind = 'PO'
        left join production_orders po on a.doc_kind = 'MO' and po.id = a.doc_id
        left join subcontract_orders so on a.doc_kind = 'SC' and so.id = a.doc_id left join partners sp on sp.id = so.partner_id
        left join plants pl on pl.id = a.plant_id
        where a.run_id = @runId
        order by array_position(array['overdue', 'in', 'cancel', 'reduce', 'out'], a.action::text), coalesce(a.new_date, a.old_date), i.code, a.id
        """, new { runId });

    private static async Task<string> ApplyAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int orderId, List<AdviceRow> advices, bool moveStart)
    {
        var o = await conn.QuerySingleOrDefaultAsync<MoRow>("""
            select id as "Id", code as "Code", status as "Status", order_date::timestamp as "OrderDate", due_date::timestamp as "DueDate",
                   exists(select 1 from vouchers v where v.production_order_id = o.id) as "Issued",
                   (exists(select 1 from production_completions c where c.order_id = o.id) or exists(select 1 from production_operation_reports r where r.order_id = o.id)) as "Reported"
            from production_orders o where id = @orderId and company_id = @companyId for update
            """, new { orderId, companyId }, tx) ?? throw new ErpException("Lệnh sản xuất trong dòng nhắc đã bị xoá. Chạy lại hoạch định.", 409);
        if (o.Status != "open") throw new ErpException($"Lệnh {o.Code} không còn đang thực hiện. Chạy lại hoạch định.", 409);
        var lines = (await conn.QueryAsync<MoLine>("""
            select l.id as "Id", l.item_id as "ItemId", i.code as "Code", l.quantity as "Quantity",
                   coalesce((select sum(c.quantity) from production_completions c where c.line_id = l.id), 0) as "Completed"
            from production_order_lines l join items i on i.id = l.item_id where l.order_id = @orderId
            """, new { orderId }, tx)).ToDictionary(l => l.Id);
        var due = o.DueDate ?? o.OrderDate;
        foreach (var a in advices)
            if (!lines.TryGetValue(a.LineId, out var l) || l.Quantity - l.Completed != a.Quantity || due != a.OldDate)
                throw new ErpException($"Lệnh {o.Code} đã đổi từ lúc chạy hoạch định. Chạy lại rồi áp dụng.", 409);
        var started = o.Issued || o.Reported;
        var open = lines.Values.Where(l => l.Quantity > l.Completed).ToList();
        var by = advices.ToLookup(a => a.LineId);

        // Không còn cần: huỷ khi cả lệnh không còn cần và chưa làm gì.
        var drop = advices.Where(a => a.Action == "cancel").ToList();
        if (drop.Count > 0)
        {
            if (started) throw new ErpException($"Lệnh {o.Code} đã xuất vật tư hoặc đã báo hoàn thành nên không huỷ từ đây được. Mở lệnh để kết thúc và xử lý phần dở dang.");
            if (open.Any(l => by[l.Id].All(a => a.Action != "cancel")))
                throw new ErpException($"Lệnh {o.Code} còn mặt hàng khác phải làm. Mở lệnh để bỏ dòng {string.Join(", ", drop.Select(a => a.ItemCode))}.");
            await conn.ExecuteAsync("update production_orders set status = 'cancelled', updated_by = @userId, updated_at = now() where id = @orderId", new { orderId, userId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "status", "production_orders", orderId, $"{o.Code}: cancelled, theo nhắc điều chỉnh của hoạch định vật tư");
            return $"{o.Code}: đã huỷ";
        }

        var text = new List<string>();
        foreach (var a in advices.Where(a => a.Action == "reduce"))
        {
            var l = lines[a.LineId];
            var q = l.Completed + a.NewQuantity;
            await conn.ExecuteAsync("update production_order_lines set quantity = @q where id = @id", new { q, id = l.Id }, tx);
            text.Add($"{l.Code} từ {l.Quantity:0.###} còn {q:0.###}");
        }

        if (advices.Any(a => a.Action is "in" or "out" or "overdue"))
        {
            // Một lệnh một ngày hoàn thành: lấy ngày sớm nhất trong các mặt hàng còn phải làm; mặt hàng không chọn nhắc thì vẫn cần đúng ngày cũ.
            var target = open.Min(l => by[l.Id].FirstOrDefault(a => a.NewDate is not null)?.NewDate ?? due);
            if (target == due) throw new ErpException($"Lệnh {o.Code} còn mặt hàng khác cần đúng ngày {due:dd'/'MM'/'yyyy} nên không dời được. Tách mặt hàng sang lệnh khác nếu vẫn muốn dời.");
            var start = o.OrderDate;
            if (moveStart && !started)
            {
                start = o.OrderDate.AddDays((target - due).Days);
                // Kéo sớm không đưa ngày lệnh về trước hôm nay.
                if (target < due && start < DateTime.Today) start = o.OrderDate < DateTime.Today ? o.OrderDate : DateTime.Today;
                if (start > target) start = target;
            }
            if (start > target) throw new ErpException($"Lệnh {o.Code}: ngày nên xong {target:dd'/'MM'/'yyyy} trước ngày lệnh {start:dd'/'MM'/'yyyy}. Chọn dời cả ngày lệnh, hoặc mở lệnh để sửa.");
            await conn.ExecuteAsync("update production_orders set order_date = @start::date, due_date = @target::date, updated_by = @userId, updated_at = now() where id = @orderId",
                new { orderId, start, target, userId }, tx);
            text.Add($"ngày xong từ {due:dd'/'MM'/'yyyy} sang {target:dd'/'MM'/'yyyy}{(start != o.OrderDate ? $", ngày lệnh {start:dd'/'MM'/'yyyy}" : "")}");
        }
        await RoutingStore.ScheduleOrderAsync(conn, tx, companyId, orderId);
        var detail = $"{o.Code}: {string.Join("; ", text)}";
        await Audit.WriteAsync(conn, tx, companyId, userId, "update", "production_orders", orderId, $"{detail}, theo nhắc điều chỉnh của hoạch định vật tư");
        return detail;
    }

    // ================================================================ truy nhu cầu

    private static async Task CheckDocAsync(NpgsqlConnection conn, int companyId, string kind, int doc)
    {
        var sql = kind switch
        {
            "SO" or "PO" or "PR" => "select exists(select 1 from orders where id = @doc and company_id = @companyId and kind = @kind)",
            "MO" => "select exists(select 1 from production_orders where id = @doc and company_id = @companyId)",
            "SC" => "select exists(select 1 from subcontract_orders where id = @doc and company_id = @companyId)",
            _ => throw new ErpException("Loại chứng từ không truy được nhu cầu."),
        };
        if (!await conn.ExecuteScalarAsync<bool>(sql, new { doc, companyId, kind })) throw new ErpException("Không tìm thấy chứng từ.", 404);
    }

    private static async Task<object> PegViewAsync(NpgsqlConnection conn, int companyId, List<MrpPeg> pegs, string kind, int doc, DateTime end)
    {
        if (kind is not ("SO" or "PO" or "PR" or "MO" or "SC" or "PLAN")) throw new ErpException("Loại chứng từ không truy được nhu cầu.");
        var (serves, sales) = kind == "SO" ? ([], []) : MrpPegging.Serves(pegs, kind, doc);
        var sources = kind is "PO" or "PR" ? [] : MrpPegging.Sources(pegs, kind, doc);
        var ids = new HashSet<int>();
        void Collect(IEnumerable<PegNode> ns) { foreach (var n in ns) { ids.Add(n.ItemId); Collect(n.Children); } }
        Collect(serves);
        Collect(sources);
        var items = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit)>("select id, code, name, unit from items where company_id = @companyId and id = any(@ids)",
            new { companyId, ids = ids.ToArray() })).ToDictionary(x => x.Id);
        var so = (await conn.QueryAsync<(int Id, string No, string Code, string Name)>("""
            select o.id, o.order_no, p.code, p.name from orders o join partners p on p.id = o.partner_id where o.company_id = @companyId and o.id = any(@ids)
            """, new { companyId, ids = sales.Select(s => s.OrderId).Distinct().ToArray() })).ToDictionary(x => x.Id);
        // Cây trải thành dòng có cấp để bảng hiện thụt lề.
        IEnumerable<object> Flat(IEnumerable<PegNode> ns, int level) => ns.SelectMany(n => new object[]
        {
            new { level, item_code = items[n.ItemId].Code, item_name = items[n.ItemId].Name, unit = items[n.ItemId].Unit, quantity = n.Quantity, kind = n.Kind, doc = n.Doc, source = n.Source, date = n.Date, late_days = n.LateDays },
        }.Concat(Flat(n.Children, level + 1)));
        return new
        {
            end_date = end, serves = Flat(serves, 0), sources = Flat(sources, 0),
            sales = sales.Where(s => so.ContainsKey(s.OrderId)).Select(s => new
            {
                order_id = s.OrderId, order_no = so[s.OrderId].No, partner_code = so[s.OrderId].Code, partner_name = so[s.OrderId].Name,
                item_code = items[s.ItemId].Code, item_name = items[s.ItemId].Name, unit = items[s.ItemId].Unit, date = s.Date, quantity = s.Quantity, late_days = s.LateDays,
            }),
        };
    }
}
