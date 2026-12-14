using System.Data;
using System.Text.Json.Nodes;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record ChangeLogSettingsInput(int RetentionYears);
public sealed record ChangeRestoreInput(string Table, string Id, long TxId, List<string> Fields);

/// <summary>
/// Nhật ký thay đổi theo trường (191): đọc change_log, gộp theo lần lưu (tx_id) + bản ghi, đổi mã số khoá ngoại thành "mã - tên".
/// Khoá ngoại đọc từ pg_constraint (một lần, giữ trong bộ nhớ) — bảng mới có khoá ngoại tự hiện tên, không phải khai báo tay.
/// </summary>
public sealed class ChangeLogService
{
    private Dictionary<string, string>? _fk;                       // "bảng.cột" → bảng được trỏ
    private Dictionary<string, string?>? _display;                // bảng → biểu thức hiển thị (null = không có)
    private HashSet<string>? _companyTables;                      // bảng có cột company_id
    private readonly SemaphoreSlim _lock = new(1, 1);

    private async Task LoadAsync(IDbConnection conn)
    {
        if (_fk is not null) return;
        await _lock.WaitAsync();
        try
        {
            if (_fk is not null) return;
            var fks = await conn.QueryAsync<(string T, string C, string R)>("""
                select c.conrelid::regclass::text, a.attname::text, c.confrelid::regclass::text
                from pg_constraint c join pg_attribute a on a.attrelid = c.conrelid and a.attnum = c.conkey[1]
                where c.contype = 'f' and array_length(c.conkey, 1) = 1
                  and exists (select 1 from pg_attribute ra where ra.attrelid = c.confrelid and ra.attnum = c.confkey[1] and ra.attname = 'id')
                """);
            var cols = (await conn.QueryAsync<(string T, string C)>(
                    "select table_name::text, column_name::text from information_schema.columns where table_schema = 'public'"))
                .GroupBy(x => x.T).ToDictionary(g => g.Key, g => g.Select(x => x.C).ToHashSet());
            _display = cols.ToDictionary(kv => kv.Key, kv => DisplayExpr(kv.Value));
            _companyTables = cols.Where(kv => kv.Value.Contains("company_id")).Select(kv => kv.Key).ToHashSet();
            _fk = fks.ToDictionary(x => x.T + "." + x.C, x => x.R);
        }
        finally { _lock.Release(); }
    }

    private static string? DisplayExpr(HashSet<string> c)
    {
        if (!c.Contains("id")) return null;
        if (c.Contains("username") && c.Contains("full_name")) return "username || ' - ' || full_name";
        if (c.Contains("voucher_no")) return "voucher_no";
        if (c.Contains("code") && c.Contains("name")) return "coalesce(code || ' - ', '') || name";
        if (c.Contains("order_no")) return "order_no";
        if (c.Contains("code")) return "code";
        if (c.Contains("name")) return "name";
        return null;
    }

    public async Task<bool> HasCompanyAsync(IDbConnection conn, string table)
    {
        await LoadAsync(conn);
        return _companyTables!.Contains(table);
    }

    private sealed record Ref(string Table, int Id);

    /// <summary>Hiển thị các nhóm (mới trước). Nhóm = một lần lưu + một bản ghi chính (dòng con theo chứng từ cha).</summary>
    public async Task<List<object>> RenderAsync(IDbConnection conn, List<ChangeEntry> entries)
    {
        await LoadAsync(conn);
        var groups = entries
            .GroupBy(e => (e.TxId, Table: e.ParentTable ?? e.TableName, Row: e.ParentTable is null ? e.RowId : e.ParentId ?? ""))
            .OrderByDescending(g => g.Max(e => e.Id))
            .Select(g => (g.Key, Rows: g.ToList(), Items: ChangeLogRules.Collapse(g)))
            .Where(g => g.Items.Count > 0 && g.Items.Any(i => i.Fields.Count > 0 || i.Op != "U"))
            .ToList();

        // Gom mọi mã số cần đổi thành tên: khoá ngoại trong trường, bản ghi chính của nhóm, người sửa.
        var refs = new HashSet<Ref>();
        foreach (var g in groups)
        {
            if (int.TryParse(g.Key.Row, out var rid)) refs.Add(new Ref(g.Key.Table, rid));
            foreach (var i in g.Items)
                foreach (var f in i.Fields)
                    if (_fk!.TryGetValue(i.Table + "." + f.Field, out var rt))
                        foreach (var v in new[] { f.Old, f.New })
                            if (v is not null && int.TryParse(v.ToJsonString().Trim('"'), out var id)) refs.Add(new Ref(rt, id));
            foreach (var u in g.Rows.Select(r => r.UserId).OfType<int>()) refs.Add(new Ref("users", u));
        }
        var names = new Dictionary<Ref, string>();
        foreach (var t in refs.GroupBy(r => r.Table))
        {
            if (_display!.GetValueOrDefault(t.Key) is not { } expr) continue;
            var rows = await conn.QueryAsync<(int Id, string? Label)>($"select id, {expr} from \"{t.Key}\" where id = any(@ids)",
                new { ids = t.Select(r => r.Id).ToArray() });
            foreach (var r in rows) if (r.Label is not null) names[new Ref(t.Key, r.Id)] = r.Label;
        }

        string? Show(string table, string field, JsonNode? v)
        {
            var s = ChangeLogRules.Display(v);
            if (s is not null && _fk!.TryGetValue(table + "." + field, out var rt) && int.TryParse(s, out var id))
                return names.TryGetValue(new Ref(rt, id), out var n) ? n : $"#{id} (đã xoá)";
            return s;
        }

        return groups.Select(g =>
        {
            var first = g.Rows.OrderBy(r => r.Id).First();
            var main = g.Items.FirstOrDefault(i => i.Table == g.Key.Table && i.RowId == g.Key.Row);
            // Tên bản ghi: còn trong CSDL → tra; đã xoá → lấy từ giá trị đã ghi (mã / tên / số chứng từ).
            var record = int.TryParse(g.Key.Row, out var rid) && names.TryGetValue(new Ref(g.Key.Table, rid), out var rn) ? rn
                : main?.Fields.Where(f => f.Field is "voucher_no" or "code" or "username" or "name" or "full_name")
                    .Select(f => ChangeLogRules.Display(f.Old ?? f.New)).FirstOrDefault(x => x is not null);
            return (object)new
            {
                tx_id = g.Key.TxId, at = first.At, user_id = first.UserId,
                user = first.UserId is int u ? names.GetValueOrDefault(new Ref("users", u)) ?? $"#{u}" : null,
                source = first.Source, table = g.Key.Table, table_label = ChangeLogRules.TableLabel(g.Key.Table), row_id = g.Key.Row, record,
                op = main?.Op ?? "U",
                can_restore = (main?.Op ?? "U") == "U" && main is not null && ChangeRestoreRules.TableAllowed(g.Key.Table),
                items = g.Items.Where(i => i.Fields.Count > 0 || i.Op != "U").Select(i => new
                {
                    table = i.Table, table_label = ChangeLogRules.TableLabel(i.Table), row_id = i.RowId, op = i.Op, op_label = ChangeLogRules.OpLabels[i.Op],
                    line = i.Line, child = i.Table != g.Key.Table,
                    fields = ChangeLogRules.Visible(i).Select(f => new
                    {
                        field = f.Field, label = ChangeLogRules.FieldLabel(f.Field), old = Show(i.Table, f.Field, f.Old), @new = Show(i.Table, f.Field, f.New),
                    }),
                }),
            };
        }).ToList();
    }
}

public static class ChangeLogEndpoints
{
    private const string Cols = "id, at, tx_id, company_id, user_id, source, table_name, row_id, parent_table, parent_id, op, changes::text as changes";
    public const int MaxRows = 2000;

    public static void Map(RouteGroupBuilder root)
    {
        var api = root.MapGroup("").RequireAuthorization().CompanyScope();
        MapAdmin(root.MapGroup("/admin").RequireAuthorization().CompanyScope().RequirePerm(Perm.SysAdmin));
        MapRestore(api);
        // Lịch sử một bản ghi (nút "Lịch sử thay đổi"): bản ghi + dòng con. Quyền theo bảng; bảng theo đơn vị thì bản ghi phải của đơn vị đang làm việc.
        api.MapGet("/change-log/record", async (HttpContext ctx, Db db, ChangeLogService svc, string table, string id) =>
        {
            var perm = ChangeLogRules.ViewPermission(table) ?? throw new ErpException("Bảng không có nhật ký thay đổi.", 404);
            if (!ctx.User.HasPerm(perm)) throw new ErpException("Bạn không có quyền xem lịch sử thay đổi này.", 403);
            await using var conn = await db.OpenAsync();
            if (await svc.HasCompanyAsync(conn, table))
            {
                var cid = await conn.QueryFirstOrDefaultAsync<int?>("""
                    select company_id from change_log where table_name = @table and row_id = @id and company_id is not null order by id desc limit 1
                    """, new { table, id });
                if (cid is int c && c != ctx.CompanyId()) throw new ErpException("Không tìm thấy bản ghi.", 404);
            }
            var rows = (await conn.QueryAsync<ChangeEntry>($"""
                select {Cols} from change_log
                where (table_name = @table and row_id = @id) or (parent_table = @table and parent_id = @id)
                order by id desc limit {MaxRows}
                """, new { table, id })).ToList();
            return Results.Ok(new { groups = await svc.RenderAsync(conn, rows), truncated = rows.Count >= MaxRows });
        });
    }

    /// <summary>Đọc lần sửa (tx) của bản ghi danh mục + dòng hiện tại (khoá dòng khi khôi phục) → phương án khôi phục.</summary>
    private static async Task<(List<RestoreField> Plan, DateTime At)> RestorePlanAsync(IDbConnection conn, IDbTransaction? tx, HttpContext ctx, string table, string id, long txId)
    {
        if (!ChangeRestoreRules.TableAllowed(table))
            throw new ErpException("Bảng này không khôi phục từ nhật ký — sửa trên màn nghiệp vụ (chứng từ, cấu hình, người dùng… phải qua kiểm tra riêng).");
        if (!ctx.User.HasPerm(Perm.CatEdit)) throw new ErpException("Bạn không có quyền sửa danh mục.", 403);
        var entries = (await conn.QueryAsync<ChangeEntry>($"""
            select {Cols} from change_log where table_name = @table and row_id = @id and tx_id = @txId and company_id = @cid order by id
            """, new { table, id, txId, cid = ctx.CompanyId() }, tx)).ToList();
        if (entries.Count == 0) throw new ErpException("Không tìm thấy lần thay đổi này.", 404);
        if (entries.All(e => e.Op != "U")) throw new ErpException("Chỉ khôi phục được lần sửa (không khôi phục lần thêm / xoá bản ghi).");
        // Tên bảng trong danh sách cho phép (không lấy từ người dùng trực tiếp vào SQL).
        var t = ChangeRestoreRules.Tables.First(x => x == table);
        var json = await conn.QuerySingleOrDefaultAsync<string>($"""
            select to_jsonb(r)::text from "{t}" r where r.id::text = @id and r.company_id = @cid {(tx is null ? "" : "for update")}
            """, new { id, cid = ctx.CompanyId() }, tx) ?? throw new ErpException("Bản ghi đã bị xoá — không khôi phục được.", 404);
        var plan = ChangeRestoreRules.Plan(ChangeRestoreRules.Combine(entries), (JsonNode.Parse(json) as JsonObject)!);
        return (plan, entries[0].At);
    }

    private static object RestoreJson(RestoreField f) => new
    {
        field = f.Field, label = ChangeLogRules.FieldLabel(f.Field), old = ChangeLogRules.Display(f.Old), @new = ChangeLogRules.Display(f.New),
        current = ChangeLogRules.Display(f.Current), status = f.Status, status_label = ChangeRestoreRules.StatusLabels[f.Status], restorable = f.Restorable,
    };

    /// <summary>Khôi phục giá trị cũ: xem phương án, rồi ghi các trường đã chọn trong một giao dịch (kiểm lại giá trị hiện tại khi đã khoá dòng).</summary>
    private static void MapRestore(RouteGroupBuilder api)
    {
        api.MapGet("/change-log/restore", async (HttpContext ctx, Db db, string table, string id, long tx) =>
        {
            await using var conn = await db.OpenAsync();
            var (plan, at) = await RestorePlanAsync(conn, null, ctx, table, id, tx);
            return Results.Ok(new { table, table_label = ChangeLogRules.TableLabel(table), id, tx_id = tx, at, fields = plan.Select(RestoreJson) });
        });

        api.MapPost("/change-log/restore", async (HttpContext ctx, Db db, ChangeRestoreInput i) =>
        {
            var fields = (i.Fields ?? []).Distinct().ToList();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var (plan, at) = await RestorePlanAsync(conn, tx, ctx, i.Table, i.Id, i.TxId);
            if (ChangeRestoreRules.CheckSelection(plan, fields) is { } err) throw new ErpException(err, 409);
            var t = ChangeRestoreRules.Tables.First(x => x == i.Table);
            var chosen = plan.Where(p => fields.Contains(p.Field)).ToList();
            var values = new JsonObject();
            foreach (var f in chosen) values[f.Field] = f.Old?.DeepClone();
            // Tên cột lấy từ dòng hiện tại (to_jsonb) — có thật trong bảng; giá trị ép kiểu theo cột bằng jsonb_populate_record.
            var cols = string.Join(", ", chosen.Select(f => "\"" + f.Field.Replace("\"", "\"\"") + "\""));
            try
            {
                await conn.ExecuteAsync($"""
                    update "{t}" set ({cols}) = (select {cols} from jsonb_populate_record(null::"{t}", @v::jsonb)) where id::text = @id and company_id = @cid
                    """, new { v = values.ToJsonString(), id = i.Id, cid = ctx.CompanyId() }, tx);
            }
            catch (Npgsql.PostgresException e) when (e.SqlState is "23505" or "23503" or "23514" or "23502")
            {
                var why = e.SqlState switch
                {
                    "23505" => "giá trị cũ đang được bản ghi khác dùng (trùng mã / khoá)",
                    "23503" => "giá trị cũ trỏ tới bản ghi đã bị xoá",
                    "23502" => "trường bắt buộc không được để trống",
                    _ => "giá trị cũ không còn thoả ràng buộc của dữ liệu",
                };
                throw new ErpException($"Không khôi phục được — {why}.", 409);
            }
            await Audit.WriteAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), "restore", t, int.TryParse(i.Id, out var rid) ? rid : null,
                $"khôi phục {chosen.Count} trường từ lần sửa lúc {TodoDigest.VnNow(at).ToString("HH:mm dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)}: "
                + string.Join(", ", chosen.Select(f => $"{ChangeLogRules.FieldLabel(f.Field)} → {ChangeLogRules.Display(f.Old) ?? "(trống)"}")));
            await tx.CommitAsync();
            return Results.Ok(new { restored = chosen.Count });
        });
    }

    /// <summary>Quản trị (/admin, sys.admin): tra cứu chung + số năm giữ.</summary>
    private static void MapAdmin(RouteGroupBuilder g)
    {
        g.MapGet("/change-log", async (HttpContext ctx, Db db, ChangeLogService svc, DateTime? from, DateTime? to, string? table, int? userId, string? op,
            string? field, string? q) =>
        {
            var toDate = (to ?? DateTime.Today).Date;
            var fromDate = (from ?? toDate.AddDays(-30)).Date;
            if (fromDate > toDate) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            await using var conn = await db.OpenAsync();
            var p = new
            {
                companyId = ctx.CompanyId(), fromDate, toEnd = toDate.AddDays(1), table = Blank(table), userId, op = Blank(op)?.ToUpperInvariant(),
                field = Blank(field), q = Blank(q) is { } s ? "%" + s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%" : null,
            };
            // Lọc theo bảng: gồm cả dòng con của bảng đó (vd chứng từ → dòng hạch toán / dòng hàng).
            var rows = (await conn.QueryAsync<ChangeEntry>($"""
                select {Cols} from change_log
                where (company_id = @companyId or company_id is null) and at >= @fromDate and at < @toEnd
                  and (@table::text is null or table_name = @table or parent_table = @table)
                  and (@userId::int is null or user_id = @userId)
                  and (@op::text is null or op = @op)
                  and (@field::text is null or changes ? @field)
                  and (@q::text is null or changes::text ilike @q or row_id ilike @q)
                order by id desc limit {MaxRows}
                """, p)).ToList();
            return Results.Ok(new
            {
                groups = await svc.RenderAsync(conn, rows), truncated = rows.Count >= MaxRows,
                tables = ChangeLogRules.TableLabels.Select(kv => new { code = kv.Key, label = kv.Value }).OrderBy(x => x.label),
            });
        });

        g.MapGet("/change-log/settings", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await conn.QuerySingleAsync<(int Years, DateTime? UpdatedAt)>("select retention_years, updated_at from change_log_settings where id = 1");
            var stats = await conn.QuerySingleAsync<(long Count, DateTime? Oldest)>("select count(*), min(at) from change_log");
            return Results.Ok(new { retention_years = s.Years, updated_at = s.UpdatedAt, total = stats.Count, oldest = stats.Oldest });
        });

        g.MapPut("/change-log/settings", async (HttpContext ctx, Db db, ChangeLogSettingsInput i) =>
        {
            if (i.RetentionYears is < 0 or > 100) throw new ErpException("Số năm giữ từ 0 (giữ mãi) đến 100.");
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("update change_log_settings set retention_years = @y, updated_at = now(), updated_by = @by where id = 1",
                new { y = i.RetentionYears, by = ctx.UserId() });
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "update", "change_log_settings", 1,
                i.RetentionYears == 0 ? "giữ nhật ký thay đổi mãi" : $"giữ nhật ký thay đổi {i.RetentionYears} năm");
            return Results.Ok();
        });

        // Xoá ngay nhật ký quá số năm giữ (không chờ tiến trình nền).
        g.MapPost("/change-log/purge", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var n = await PurgeAsync(conn);
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "purge", "change_log_settings", 1, $"xoá {n} dòng nhật ký thay đổi quá hạn");
            return Results.Ok(new { deleted = n });
        });
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Xoá nhật ký quá số năm giữ (theo lô). Trả số dòng đã xoá.</summary>
    public static async Task<long> PurgeAsync(IDbConnection conn, CancellationToken ct = default)
    {
        var years = await conn.ExecuteScalarAsync<int>("select retention_years from change_log_settings where id = 1");
        if (years <= 0) return 0;
        long total = 0;
        while (!ct.IsCancellationRequested)
        {
            var n = await conn.ExecuteAsync("""
                delete from change_log where id in (select id from change_log where at < now() - make_interval(years => @years) order by id limit 10000)
                """, new { years });
            total += n;
            if (n < 10000) break;
        }
        return total;
    }
}
