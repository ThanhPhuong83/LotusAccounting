using System.Data;
using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Danh mục mẫu số / ký hiệu hoá đơn điện tử (130): nhiều ký hiệu theo năm, theo loại; một ký hiệu mặc định (dùng khi lập hoá đơn nếu không chọn khác).
/// Ký hiệu đã cấp số: không đổi mẫu số / ký hiệu, không xoá (chỉ ngừng dùng).
/// </summary>
public static class EInvoiceSeriesEndpoints
{
    internal static readonly CrudSpec Spec = new("/einvoice/series", "einvoice_series", "ký hiệu hoá đơn",
    [
        new("template_code", "Mẫu số", Required: true, MaxLength: 10),
        new("serial", "Ký hiệu", Required: true, MaxLength: 10),
        new("name", "Tên gọi", MaxLength: 200),
        new("is_default", "Mặc định", FieldType.Bool),
        new("is_active", "Đang dùng", FieldType.Bool),
        new("note", "Ghi chú", MaxLength: 500),
        new("connection_id", "Kết nối nhà cung cấp", FieldType.Int),
        new("provider_template", "Mã mẫu trên hệ thống nhà cung cấp", MaxLength: 30),
        new("provider_invoice_type", "Loại hoá đơn trên hệ thống nhà cung cấp", MaxLength: 10),
        new("summary_transfer", "Chuyển dữ liệu theo bảng tổng hợp (01/TH-HĐĐT)", FieldType.Bool),
    ],
    """
    select s.id, s.template_code, s.serial, s.template_code || s.serial as code, s.name, s.is_default, s.is_active, s.note,
           s.connection_id, s.provider_template, s.provider_invoice_type, s.summary_transfer,
           coalesce(c.name, dc.name) as connection_name, coalesce(c.provider, dc.provider, 'none') as provider,
           2000 + substr(s.serial, 2, 2)::int as year, left(s.serial, 1) = 'C' as with_code,
           coalesce(u.issued, 0)::int as issued, u.last_no, u.last_date::timestamp as last_date, coalesce(u.drafts, 0)::int as drafts
    from einvoice_series s
    left join einvoice_connections c on c.id = s.connection_id
    left join einvoice_connections dc on dc.company_id = s.company_id and dc.is_default and s.connection_id is null
    left join lateral (
        select count(*) filter (where e.invoice_no is not null) as issued, max(e.invoice_no) as last_no, max(e.issue_date) as last_date,
               count(*) filter (where e.invoice_no is null and e.status in ('draft', 'error')) as drafts
        from einvoices e where e.company_id = s.company_id and e.template_code = s.template_code and e.serial = s.serial
    ) u on true
    where s.company_id = @company_id
    order by s.is_active desc, s.serial desc, s.template_code
    """);

    /// <summary>Ký hiệu còn dùng được, theo id (để lập / phát hành hoá đơn với ký hiệu khác mặc định).</summary>
    internal static async Task<(string Template, string Serial)> ActiveAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int id)
    {
        var r = await conn.QuerySingleOrDefaultAsync<(string Template, string Serial, bool Active)>(
            "select template_code, serial, is_active from einvoice_series where id = @id and company_id = @companyId", new { id, companyId }, tx);
        if (r.Template is null) throw new ErpException("Ký hiệu hoá đơn không thuộc đơn vị đang làm việc.", 404);
        if (!r.Active) throw new ErpException($"Ký hiệu {r.Template}{r.Serial} đã ngừng dùng.");
        return (r.Template, r.Serial);
    }

    /// <summary>Thêm (nếu chưa có) và đặt ký hiệu làm mặc định — dùng khi lưu cấu hình hoá đơn điện tử.</summary>
    internal static async Task SetDefaultAsync(IDbConnection conn, IDbTransaction? tx, int companyId, string template, string serial)
    {
        await conn.ExecuteAsync("update einvoice_series set is_default = false where company_id = @companyId and is_default and not (template_code = @template and serial = @serial)",
            new { companyId, template, serial }, tx);
        await conn.ExecuteAsync("""
            insert into einvoice_series(company_id, template_code, serial, is_default, is_active) values (@companyId, @template, @serial, true, true)
            on conflict (company_id, template_code, serial) do update set is_default = true, is_active = true
            """, new { companyId, template, serial }, tx);
    }

    private static async Task<Dictionary<string, object?>> ValidateAsync(IDbConnection conn, IDbTransaction tx, int companyId, int? id, JsonElement body)
    {
        var v = SimpleCrud.Read(Spec, body);
        v["template_code"] = ((string)v["template_code"]!).Trim();
        v["serial"] = ((string)v["serial"]!).Trim().ToUpperInvariant();
        if (EInvoiceRules.SeriesError((string)v["template_code"]!, (string)v["serial"]!) is string err) throw new ErpException(err);
        if (!body.TryGetProperty("is_active", out _)) v["is_active"] = true;
        v["provider_template"] = (v["provider_template"] as string)?.Trim() is { Length: > 0 } pt ? pt : null;
        v["provider_invoice_type"] = (v["provider_invoice_type"] as string)?.Trim() is { Length: > 0 } it ? it : null;
        if (v["connection_id"] is int cid && !await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from einvoice_connections where id = @cid and company_id = @companyId and is_active)", new { cid, companyId }, tx))
            throw new ErpException("Kết nối nhà cung cấp không thuộc đơn vị hoặc đã ngừng dùng.");
        if ((bool)v["is_default"]! && !(bool)v["is_active"]!) throw new ErpException("Ký hiệu mặc định phải đang dùng.");
        // Bảng tổng hợp 01/TH-HĐĐT: chỉ hoá đơn không mã (điểm a.1 khoản 3 Điều 16 NĐ 254/2026/NĐ-CP), mẫu 1 / 2.
        if ((bool)v["summary_transfer"]! && (!((string)v["serial"]!).StartsWith('K') || (string)v["template_code"]! is not ("1" or "2")))
            throw new ErpException("Chuyển dữ liệu theo bảng tổng hợp chỉ dùng cho ký hiệu hoá đơn không mã (chữ K), mẫu số 1 hoặc 2.");
        // Ký hiệu mặc định dùng khi lập hoá đơn bán hàng; phiếu xuất kho chọn ký hiệu mẫu 6 theo loại phiếu.
        if ((bool)v["is_default"]! && (string)v["template_code"]! == EInvoiceStockRules.Template)
            throw new ErpException("Ký hiệu phiếu xuất kho (mẫu số 6) không đặt làm mặc định — mặc định dùng cho hoá đơn bán hàng.");
        if (await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from einvoice_series where company_id = @companyId and template_code = @t and serial = @s and id <> coalesce(@id, 0))
                """, new { companyId, t = v["template_code"], s = v["serial"], id }, tx))
            throw new ErpException($"Ký hiệu {v["template_code"]}{v["serial"]} đã có trong danh mục.", 409);
        if (id is int oid)
        {
            var old = await conn.QuerySingleOrDefaultAsync<(string Template, string Serial, bool IsDefault)>(
                "select template_code, serial, is_default from einvoice_series where id = @oid and company_id = @companyId for update", new { oid, companyId }, tx);
            if (old.Template is null) throw new ErpException("Không tìm thấy ký hiệu hoá đơn.", 404);
            if ((old.Template != (string)v["template_code"]! || old.Serial != (string)v["serial"]!) && await UsedAsync(conn, tx, companyId, old.Template, old.Serial))
                throw new ErpException($"Ký hiệu {old.Template}{old.Serial} đã có hoá đơn — không đổi mẫu số / ký hiệu (thêm ký hiệu mới).", 409);
            if (old.IsDefault && !(bool)v["is_default"]!) throw new ErpException("Đây là ký hiệu mặc định — chọn ký hiệu khác làm mặc định trước.");
            // Một ký hiệu cấp số trên một hệ thống: đã phát hành qua kết nối này thì không chuyển kết nối / mã mẫu nhà cung cấp.
            var cur = await conn.QuerySingleAsync<(int? Conn, string? Tpl, bool Summary)>(
                "select connection_id, provider_template, summary_transfer from einvoice_series where id = @oid", new { oid }, tx);
            if (cur.Summary && !(bool)v["summary_transfer"]! && await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from einvoice_summary_rows r join einvoice_summaries m on m.id = r.summary_id
                                  where m.company_id = @companyId and r.template_code = @t and r.serial = @s and m.status <> 'rejected')
                    """, new { companyId, t = old.Template, s = old.Serial }, tx))
                throw new ErpException($"Hoá đơn ký hiệu {old.Template}{old.Serial} đã lên bảng tổng hợp — không bỏ phương thức chuyển theo bảng tổng hợp.", 409);
            var newConn = v["connection_id"] as int?;
            if ((cur.Conn != newConn || cur.Tpl != (string?)v["provider_template"]) && await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from einvoices where company_id = @companyId and template_code = @t and serial = @s and invoice_no is not null
                                  and provider not in ('none', 'sandbox'))
                    """, new { companyId, t = old.Template, s = old.Serial }, tx))
                throw new ErpException($"Ký hiệu {old.Template}{old.Serial} đã cấp số qua nhà cung cấp — không đổi kết nối / mã mẫu (thêm ký hiệu mới).", 409);
        }
        return v;
    }

    private static Task<bool> UsedAsync(IDbConnection conn, IDbTransaction? tx, int companyId, string template, string serial)
        => conn.ExecuteScalarAsync<bool>("select exists(select 1 from einvoices where company_id = @companyId and template_code = @template and serial = @serial)",
            new { companyId, template, serial }, tx);

    /// <summary>Ký hiệu mặc định đổi → cấu hình hoá đơn điện tử (nếu đã có) dùng theo.</summary>
    private static Task SyncSettingsAsync(IDbConnection conn, IDbTransaction tx, int companyId)
        => conn.ExecuteAsync("""
            update einvoice_settings st set template_code = s.template_code, serial = s.serial
            from einvoice_series s where s.company_id = st.company_id and s.is_default and st.company_id = @companyId
            """, new { companyId }, tx);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/einvoice/series").RequireAuthorization().CompanyScope();
        g.MapGet("", async (HttpContext ctx, Db db, bool? active) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync(Spec.ListSql, new { company_id = ctx.CompanyId() });
            return Results.Ok(active == true ? rows.Where(r => (bool)r.is_active) : rows);
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, JsonElement body) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var v = await ValidateAsync(conn, tx, companyId, null, body);
            if ((bool)v["is_default"]!) await conn.ExecuteAsync("update einvoice_series set is_default = false where company_id = @companyId", new { companyId }, tx);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into einvoice_series(company_id, template_code, serial, name, is_default, is_active, note, connection_id, provider_template, provider_invoice_type,
                    summary_transfer)
                values (@companyId, @template_code, @serial, @name, @is_default, @is_active, @note, @connection_id, @provider_template, @provider_invoice_type,
                    @summary_transfer) returning id
                """, new { companyId, template_code = v["template_code"], serial = v["serial"], name = v["name"], is_default = v["is_default"],
                    is_active = v["is_active"], note = v["note"], connection_id = v["connection_id"], provider_template = v["provider_template"],
                    provider_invoice_type = v["provider_invoice_type"], summary_transfer = v["summary_transfer"] }, tx);
            await SyncSettingsAsync(conn, tx, companyId);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "einvoice_series", id, $"{v["template_code"]}{v["serial"]}");
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.SysAdmin);

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, JsonElement body) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var v = await ValidateAsync(conn, tx, companyId, id, body);
            if ((bool)v["is_default"]!)
                await conn.ExecuteAsync("update einvoice_series set is_default = false where company_id = @companyId and id <> @id", new { companyId, id }, tx);
            await conn.ExecuteAsync("""
                update einvoice_series set template_code = @template_code, serial = @serial, name = @name, is_default = @is_default, is_active = @is_active, note = @note,
                       connection_id = @connection_id, provider_template = @provider_template, provider_invoice_type = @provider_invoice_type,
                       summary_transfer = @summary_transfer
                where id = @id and company_id = @companyId
                """, new { id, companyId, template_code = v["template_code"], serial = v["serial"], name = v["name"], is_default = v["is_default"],
                    is_active = v["is_active"], note = v["note"], connection_id = v["connection_id"], provider_template = v["provider_template"],
                    provider_invoice_type = v["provider_invoice_type"], summary_transfer = v["summary_transfer"] }, tx);
            await SyncSettingsAsync(conn, tx, companyId);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "einvoice_series", id, $"{v["template_code"]}{v["serial"]}");
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.SysAdmin);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var s = await conn.QuerySingleOrDefaultAsync<(string Template, string Serial, bool IsDefault)>(
                "select template_code, serial, is_default from einvoice_series where id = @id and company_id = @companyId", new { id, companyId });
            if (s.Template is null) throw new ErpException("Không tìm thấy ký hiệu hoá đơn.", 404);
            if (s.IsDefault) throw new ErpException("Không xoá ký hiệu mặc định.", 409);
            if (await UsedAsync(conn, null, companyId, s.Template, s.Serial))
                throw new ErpException($"Ký hiệu {s.Template}{s.Serial} đã có hoá đơn — không xoá được, bỏ chọn \"Đang dùng\" để ngừng dùng.", 409);
            await conn.ExecuteAsync("delete from einvoice_series where id = @id", new { id });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "einvoice_series", id, s.Template + s.Serial);
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);
    }
}
