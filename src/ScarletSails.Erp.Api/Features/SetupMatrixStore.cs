using System.Data;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record SetupGroupInput(string? Code, string? Name, string? Note, bool IsActive = true);
/// <param name="WorkCenterId">Trống = mọi trung tâm.</param>
/// <param name="FromGroupId">Trống = từ bất kỳ nhóm nào.</param>
public sealed record SetupRuleInput(int? WorkCenterId, int? FromGroupId, int ToGroupId, decimal Hours, string? Note);
public sealed record SetupMatrixInput(List<SetupRuleInput>? Rules);
/// <param name="CenterIds">Các trung tâm tự gom việc cùng nhóm chuẩn bị (302); trung tâm khác của đơn vị tắt.</param>
public sealed record SetupSequenceInput(List<int>? CenterIds);

/// <summary>
/// Thời gian chuẩn bị phụ thuộc thứ tự (301): nhóm chuẩn bị (khuôn, màu, cỡ) gắn vào công đoạn quy trình / công đoạn lệnh, ma trận giờ đổi nhóm.
/// Bảng giờ, ca dùng ma trận khi xếp (<see cref="ShiftPlan"/>); lưu nhóm / ma trận thì xếp lại giờ, ca.
/// </summary>
public static class SetupMatrixStore
{
    /// <summary>Ma trận của đơn vị; null khi chưa khai dòng nào và chưa có nhóm (không đổi gì khi xếp).</summary>
    internal static async Task<SetupMatrix?> LoadAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
    {
        var rules = (await conn.QueryAsync<(int? Center, int? From, int To, decimal Hours)>(
            "select work_center_id, from_group_id, to_group_id, hours from setup_matrix where company_id = @companyId", new { companyId }, tx)).ToList();
        if (rules.Count == 0 && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from setup_groups where company_id = @companyId)", new { companyId }, tx)) return null;
        var sequenced = await conn.QueryAsync<int>("select id from work_centers where company_id = @companyId and setup_sequence", new { companyId }, tx);
        return new SetupMatrix(rules.Select(r => new SetupRule(r.Center, r.From, r.To, r.Hours)), sequenced);
    }

    /// <summary>Nhóm chuẩn bị chọn cho công đoạn phải thuộc đơn vị (quy trình: đang dùng).</summary>
    internal static async Task EnsureGroupsAsync(IDbConnection conn, IDbTransaction tx, int companyId, IEnumerable<int?> ids, bool activeOnly = true)
    {
        var g = ids.Where(x => x is not null).Select(x => x!.Value).Distinct().ToArray();
        if (g.Length == 0) return;
        if (g.Length > await conn.ExecuteScalarAsync<int>("select count(*)::int from setup_groups where company_id = @companyId and id = any(@g) and (is_active or not @activeOnly)",
                new { companyId, g, activeOnly }, tx))
            throw new ErpException(activeOnly ? "Nhóm chuẩn bị phải là nhóm đang dùng của đơn vị." : "Nhóm chuẩn bị không thuộc đơn vị.");
    }

    private static Task LockAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId)
        => conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('schedule:' || @companyId))", new { companyId }, tx);

    private static (string Code, string Name, string? Note) Clean(SetupGroupInput i)
    {
        var code = (i.Code ?? "").Trim();
        var name = (i.Name ?? "").Trim();
        if (code.Length == 0 || name.Length == 0) throw new ErpException("Nhập mã và tên nhóm chuẩn bị.");
        if (code.Length > 30) throw new ErpException("Mã nhóm tối đa 30 ký tự.");
        if (name.Length > 200) throw new ErpException("Tên nhóm tối đa 200 ký tự.");
        var note = string.IsNullOrWhiteSpace(i.Note) ? null : i.Note.Trim();
        if (note is { Length: > 300 }) throw new ErpException("Ghi chú tối đa 300 ký tự.");
        return (code, name, note);
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/production-ops/setup").RequireAuthorization().CompanyScope();

        // Nhóm chuẩn bị (kèm số công đoạn quy trình, công đoạn lệnh đang mở dùng) và các dòng ma trận.
        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var groups = await conn.QueryAsync("""
                select g.id, g.code, g.name, g.note, g.is_active,
                       (select count(*)::int from routing_operations r where r.setup_group_id = g.id) as routing_ops,
                       (select count(*)::int from production_order_operations p join production_orders o on o.id = p.order_id where p.setup_group_id = g.id and o.status = 'open' and not p.closed) as open_ops
                from setup_groups g where g.company_id = @companyId order by g.code
                """, new { companyId });
            var rules = await conn.QueryAsync("""
                select m.id, m.work_center_id, w.code as work_center_code, m.from_group_id, f.code as from_code, m.to_group_id, t.code as to_code, m.hours, m.note
                from setup_matrix m left join work_centers w on w.id = m.work_center_id left join setup_groups f on f.id = m.from_group_id join setup_groups t on t.id = m.to_group_id
                where m.company_id = @companyId order by w.code nulls first, f.code nulls first, t.code
                """, new { companyId });
            // Trung tâm (kèm cờ tự gom theo nhóm chuẩn bị 302, có khai ca — bảng giờ, ca chỉ xếp trung tâm có ca).
            var centers = await conn.QueryAsync("""
                select w.id, w.code, w.name, w.is_active, w.setup_sequence, exists(select 1 from shopfloor_shift_centers c where c.work_center_id = w.id) as has_shifts
                from work_centers w where w.company_id = @companyId and (w.is_active or w.setup_sequence) order by w.code
                """, new { companyId });
            return Results.Ok(new { groups, rules, centers });
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/groups", async (HttpContext ctx, Db db, SetupGroupInput i) =>
        {
            var companyId = ctx.CompanyId();
            var (code, name, note) = Clean(i);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from setup_groups where company_id = @companyId and lower(code) = lower(@code))", new { companyId, code }, tx))
                throw new ErpException($"Đã có nhóm chuẩn bị mã {code}.", 409);
            var id = await conn.ExecuteScalarAsync<int>("insert into setup_groups(company_id, code, name, note, is_active) values (@companyId, @code, @name, @note, @IsActive) returning id",
                new { companyId, code, name, note, i.IsActive }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "setup_groups", id, $"Nhóm chuẩn bị {code} {name}");
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPut("/groups/{id:int}", async (HttpContext ctx, Db db, int id, SetupGroupInput i) =>
        {
            var companyId = ctx.CompanyId();
            var (code, name, note) = Clean(i);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from setup_groups where company_id = @companyId and lower(code) = lower(@code) and id <> @id)", new { companyId, code, id }, tx))
                throw new ErpException($"Đã có nhóm chuẩn bị mã {code}.", 409);
            if (await conn.ExecuteAsync("update setup_groups set code = @code, name = @name, note = @note, is_active = @IsActive where id = @id and company_id = @companyId",
                    new { id, companyId, code, name, note, i.IsActive }, tx) == 0)
                throw new ErpException("Không tìm thấy nhóm chuẩn bị.", 404);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "setup_groups", id, $"Nhóm chuẩn bị {code} {name}{(i.IsActive ? "" : " (ngừng dùng)")}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // Xoá nhóm: không xoá khi quy trình / lệnh đang mở còn dùng (ngừng dùng thay vì xoá); dòng ma trận của nhóm xoá theo.
        g.MapDelete("/groups/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await LockAsync(conn, tx, companyId);
            var code = await conn.ExecuteScalarAsync<string?>("select code from setup_groups where id = @id and company_id = @companyId", new { id, companyId }, tx)
                ?? throw new ErpException("Không tìm thấy nhóm chuẩn bị.", 404);
            var used = await conn.QuerySingleAsync<(int Routing, int Open)>("""
                select (select count(*)::int from routing_operations where setup_group_id = @id),
                       (select count(*)::int from production_order_operations p join production_orders o on o.id = p.order_id where p.setup_group_id = @id and o.status = 'open' and not p.closed)
                """, new { id }, tx);
            if (used.Routing + used.Open > 0)
                throw new ErpException($"Nhóm {code} đang dùng ở {used.Routing} công đoạn quy trình, {used.Open} công đoạn lệnh đang mở — bỏ nhóm ở đó trước, hoặc đánh dấu ngừng dùng.", 409);
            await conn.ExecuteAsync("delete from setup_groups where id = @id", new { id }, tx);
            await ShiftPlanStore.RebuildAsync(conn, tx, companyId);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "setup_groups", id, $"Xoá nhóm chuẩn bị {code}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // Trung tâm tự gom việc cùng nhóm chuẩn bị trong ngày (302): lưu danh sách bật, xếp lại giờ, ca.
        g.MapPut("/sequence", async (HttpContext ctx, Db db, SetupSequenceInput i) =>
        {
            var companyId = ctx.CompanyId();
            var ids = (i.CenterIds ?? []).Distinct().ToArray();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await LockAsync(conn, tx, companyId);
            var found = (await conn.QueryAsync<(int Id, string Code, bool Active, bool On)>("select id, code, is_active, setup_sequence from work_centers where company_id = @companyId and id = any(@ids)",
                new { companyId, ids }, tx)).ToList();
            if (found.Count != ids.Length) throw new ErpException("Trung tâm không thuộc đơn vị.");
            if (found.FirstOrDefault(c => !c.Active && !c.On) is { Code: { } off }) throw new ErpException($"Trung tâm {off} ngừng dùng — không bật gom được.");
            var changed = (await conn.QueryAsync<(string Code, bool On)>("""
                update work_centers set setup_sequence = (id = any(@ids)) where company_id = @companyId and setup_sequence <> (id = any(@ids)) returning code, setup_sequence
                """, new { companyId, ids }, tx)).ToList();
            var placed = 0;
            if (changed.Count > 0)
            {
                (placed, _) = await ShiftPlanStore.RebuildAsync(conn, tx, companyId);
                await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "work_centers", null,
                    "Gom theo nhóm chuẩn bị: " + string.Join(", ", changed.OrderBy(c => c.Code).Select(c => $"{c.Code} {(c.On ? "bật" : "tắt")}")) + $"; xếp lại giờ, ca {placed} công đoạn");
            }
            await tx.CommitAsync();
            return Results.Ok(new { changed = changed.Count, placed });
        }).RequirePerm(Perm.VoucherEdit);

        // Lưu cả ma trận (thay toàn bộ dòng), xếp lại giờ, ca.
        g.MapPut("/matrix", async (HttpContext ctx, Db db, SetupMatrixInput i) =>
        {
            var companyId = ctx.CompanyId();
            var rules = i.Rules ?? [];
            if (rules.Count > 5000) throw new ErpException("Ma trận tối đa 5.000 dòng.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await LockAsync(conn, tx, companyId);
            var groups = (await conn.QueryAsync<int>("select id from setup_groups where company_id = @companyId", new { companyId }, tx)).ToHashSet();
            var centers = (await conn.QueryAsync<int>("select id from work_centers where company_id = @companyId", new { companyId }, tx)).ToHashSet();
            var seen = new HashSet<(int, int, int)>();
            for (var n = 0; n < rules.Count; n++)
            {
                var r = rules[n];
                var at = $"Dòng {n + 1}: ";
                if (!groups.Contains(r.ToGroupId) || r.FromGroupId is int f && !groups.Contains(f)) throw new ErpException(at + "chọn nhóm chuẩn bị của đơn vị.");
                if (r.WorkCenterId is int w && !centers.Contains(w)) throw new ErpException(at + "trung tâm không thuộc đơn vị.");
                if (r.Hours is < 0 or > 1000) throw new ErpException(at + "giờ chuẩn bị từ 0 đến 1.000.");
                if (decimal.Round(r.Hours, 3) != r.Hours) throw new ErpException(at + "giờ chuẩn bị tối đa 3 chữ số thập phân.");
                if (r.Note is { Length: > 200 }) throw new ErpException(at + "ghi chú tối đa 200 ký tự.");
                if (!seen.Add((r.WorkCenterId ?? 0, r.FromGroupId ?? 0, r.ToGroupId))) throw new ErpException(at + "trùng trung tâm, từ nhóm, sang nhóm với dòng trên.");
            }
            await conn.ExecuteAsync("delete from setup_matrix where company_id = @companyId", new { companyId }, tx);
            await conn.ExecuteAsync("insert into setup_matrix(company_id, work_center_id, from_group_id, to_group_id, hours, note) values (@companyId, @WorkCenterId, @FromGroupId, @ToGroupId, @Hours, @note)",
                rules.Select(r => new { companyId, r.WorkCenterId, r.FromGroupId, r.ToGroupId, r.Hours, note = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim() }).ToList(), tx);
            var (placed, _) = await ShiftPlanStore.RebuildAsync(conn, tx, companyId);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "setup_matrix", null, $"Ma trận chuẩn bị: {rules.Count} dòng; xếp lại giờ, ca {placed} công đoạn");
            await tx.CommitAsync();
            return Results.Ok(new { rules = rules.Count, placed });
        }).RequirePerm(Perm.VoucherEdit);
    }
}
