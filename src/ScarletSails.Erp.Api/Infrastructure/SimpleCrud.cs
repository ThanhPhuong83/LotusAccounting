using System.Data;
using System.Globalization;
using System.Text.Json;
using Dapper;

namespace ScarletSails.Erp.Api.Infrastructure;

public enum FieldType { Text, Bool, Int, Decimal, Date }

public sealed record FieldSpec(string Name, string Label, FieldType Type = FieldType.Text, bool Required = false, int MaxLength = 0);

/// <summary>
/// Khai báo một danh mục thuộc đơn vị (bảng có company_id + id). Tên trường JSON = tên cột.
/// Danh sách trường do code khai báo nên an toàn khi ghép vào SQL.
/// </summary>
public sealed record CrudSpec(
    string Path,
    string Table,
    string Label,
    FieldSpec[] Fields,
    string ListSql,
    Func<IDbConnection, int, Dictionary<string, object?>, Task>? Validate = null);

public static class SimpleCrud
{
    /// <summary>Danh mục người dùng bị giới hạn phạm vi dữ liệu (164) được đọc.</summary>
    /// <summary>Danh mục form chứng từ có nạp nhưng ngoài phạm vi: người bị giới hạn nhận danh sách rỗng.</summary>
    public static readonly HashSet<string> ScopeEmptyTables = ["loan_contracts"];

    public static readonly HashSet<string> ScopeReadable =
        ["partners", "partner_groups", "bank_accounts", "jobs", "expense_items", "promotions", "stat_codes", "item_groups", "warehouses", "items", "warehouse_bins"];

    public static void Map(RouteGroupBuilder group, CrudSpec spec, string viewPerm, string editPerm)
    {
        var get = group.MapGet(spec.Path, async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync(spec.ListSql, new { company_id = ctx.CompanyId() });
            return Results.Ok(ScopeReadable.Contains(spec.Table) ? Features.DataScopeGuard.FilterCatalog(ctx, spec.Table, rows) : rows);
        }).RequirePerm(viewPerm);
        // Phạm vi dữ liệu (164): người bị giới hạn chỉ đọc danh mục dùng khi lập chứng từ (kho / mã thống kê / vụ việc lọc theo phạm vi).
        if (ScopeReadable.Contains(spec.Table)) get.ScopeAware();
        else if (ScopeEmptyTables.Contains(spec.Table)) get.ScopeEmpty();

        group.MapPost(spec.Path, async (HttpContext ctx, Db db, JsonElement body) =>
        {
            var companyId = ctx.CompanyId();
            var values = Read(spec, body);
            await using var conn = await db.OpenAsync();
            var id = await InsertAsync(conn, null, spec, companyId, ctx.UserId(), values);
            return Results.Ok(new { id });
        }).RequirePerm(editPerm);

        group.MapPut(spec.Path + "/{id:int}", async (HttpContext ctx, Db db, int id, JsonElement body) =>
        {
            var companyId = ctx.CompanyId();
            var values = Read(spec, body);
            await using var conn = await db.OpenAsync();
            values["id"] = id;
            if (spec.Validate != null) await spec.Validate(conn, companyId, values);
            values.Remove("id");

            var p = new DynamicParameters(values);
            p.Add("company_id", companyId);
            p.Add("id", id);
            var n = await conn.ExecuteAsync(
                $"update {spec.Table} set {string.Join(", ", values.Keys.Select(c => $"{c} = @{c}"))} where id = @id and company_id = @company_id", p);
            if (n == 0) throw new ErpException($"Không tìm thấy {spec.Label}.", 404);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", spec.Table, id);
            return Results.Ok(new { id });
        }).RequirePerm(editPerm);

        group.MapDelete(spec.Path + "/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync($"delete from {spec.Table} where id = @id and company_id = @companyId", new { id, companyId });
            if (n == 0) throw new ErpException($"Không tìm thấy {spec.Label}.", 404);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", spec.Table, id);
            return Results.Ok();
        }).RequirePerm(editPerm);
    }

    /// <summary>Thêm một dòng danh mục: kiểm (Validate của danh mục) → chèn → nhật ký. Dùng chung cho màn nhập tay và trợ lý AI (219).</summary>
    public static async Task<int> InsertAsync(IDbConnection conn, IDbTransaction? tx, CrudSpec spec, int companyId, int userId, Dictionary<string, object?> values)
    {
        if (spec.Validate != null) await spec.Validate(conn, companyId, values);
        var cols = values.Keys.ToList();
        var p = new DynamicParameters(values);
        p.Add("company_id", companyId);
        var id = await conn.ExecuteScalarAsync<int>(
            $"insert into {spec.Table}(company_id, {string.Join(", ", cols)}) values (@company_id, {string.Join(", ", cols.Select(c => "@" + c))}) returning id", p, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "create", spec.Table, id);
        return id;
    }

    public static Dictionary<string, object?> Read(CrudSpec spec, JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object) throw new ErpException("Dữ liệu gửi lên không hợp lệ.");
        var values = new Dictionary<string, object?>();
        foreach (var f in spec.Fields)
        {
            object? v = null;
            if (body.TryGetProperty(f.Name, out var el) && el.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
                v = Convert(f, el);
            if (f.Type == FieldType.Bool) v ??= false;
            if (f.Required && (v is null || v is string { Length: 0 }))
                throw new ErpException($"Chưa nhập {f.Label}.");
            values[f.Name] = v;
        }
        return values;
    }

    private static object? Convert(FieldSpec f, JsonElement el)
    {
        try
        {
            switch (f.Type)
            {
                case FieldType.Bool:
                    return el.ValueKind == JsonValueKind.True || (el.ValueKind == JsonValueKind.String && el.GetString() == "true");
                case FieldType.Int:
                    if (el.ValueKind == JsonValueKind.String) return string.IsNullOrWhiteSpace(el.GetString()) ? null : int.Parse(el.GetString()!, CultureInfo.InvariantCulture);
                    return el.GetInt32();
                case FieldType.Decimal:
                    if (el.ValueKind == JsonValueKind.String) return string.IsNullOrWhiteSpace(el.GetString()) ? null : decimal.Parse(el.GetString()!, CultureInfo.InvariantCulture);
                    return el.GetDecimal();
                case FieldType.Date:
                    var s = el.GetString();
                    if (string.IsNullOrWhiteSpace(s)) return null;
                    return DateTime.TryParse(s[..Math.Min(10, s.Length)], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && JsonDates.IsValid(d)
                        ? d : throw new ErpException($"{f.Label}: \"{s}\" không phải ngày hợp lệ.");
                default:
                    var text = el.ValueKind == JsonValueKind.String ? el.GetString()?.Trim() : el.ToString();
                    if (string.IsNullOrEmpty(text)) return null;
                    if (f.MaxLength > 0 && text.Length > f.MaxLength)
                        throw new ErpException($"{f.Label} tối đa {f.MaxLength} ký tự.");
                    return text;
            }
        }
        catch (ErpException) { throw; }
        catch (Exception)
        {
            throw new ErpException($"{f.Label} không đúng định dạng.");
        }
    }
}
