using System.Data;
using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="Lines">Ghép dòng: ItemId null = dò theo danh mục, 0 = bỏ mã tự ghép; NewType = tạo mặt hàng theo hoá đơn khi lập.</param>
public sealed record PurchaseXmlParkInput(string? Xml, int? WarehouseId, string? HeaderAccount, List<PurchaseXmlLineMap>? Lines, List<Guid>? AttachmentTokens = null);
public sealed record PurchaseXmlMatchLine(int Stt, string? Code, string? Name);
public sealed record PurchaseXmlMatchInvoice(string? SellerTaxCode, List<PurchaseXmlMatchLine>? Lines);
public sealed record PurchaseXmlMatchInput(List<PurchaseXmlMatchInvoice>? Invoices);
public sealed record PurchaseXmlMapInput(string? SellerTaxCode, string? Name, string? LineKey, int ItemId);

/// <summary>
/// Hoá đơn mua chờ mã hàng (246): hoá đơn đọc từ tệp có dòng chưa có trong danh mục vẫn lưu được, chưa lập chứng từ, chưa vào sổ. Mỗi lần mở dò lại danh mục
/// và bảng ghép mã nên thêm / sửa mặt hàng ở đâu thì hoá đơn chờ cũng cập nhật; đủ mã thì lập hoá đơn mua qua /purchase-xml/create (parked_id).
/// Bảng ghép mã: tên hàng trên hoá đơn của từng người bán ↔ mặt hàng, xem / sửa / xoá.
/// </summary>
public static class PurchaseXmlParkedEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    /// <summary>Số hoá đơn chờ tối đa của một đơn vị.</summary>
    public const int MaxParked = 1000;

    internal sealed class ParkedRow
    {
        public long Id { get; set; }
        public string Xml { get; set; } = "";
        public int? WarehouseId { get; set; }
        public string HeaderAccount { get; set; } = "331";
        public string Lines { get; set; } = "[]";
        public string? CreatedByName { get; set; }
        public DateTime CreatedAt { get; set; }
        public List<PurchaseXmlLineMap> Maps() => JsonSerializer.Deserialize<List<PurchaseXmlLineMap>>(Lines, Json) ?? [];
    }

    private const string Columns = """
        p.id as "Id", p.xml as "Xml", p.warehouse_id as "WarehouseId", p.header_account as "HeaderAccount", p.lines::text as "Lines",
        u.full_name as "CreatedByName", p.created_at as "CreatedAt"
        """;

    internal static async Task<ParkedRow> LoadAsync(IDbConnection conn, int companyId, long id, IDbTransaction? tx = null)
        => await conn.QuerySingleOrDefaultAsync<ParkedRow>(
               $"select {Columns} from purchase_xml_parked p left join users u on u.id = p.created_by where p.id = @id and p.company_id = @companyId", new { id, companyId }, tx)
           ?? throw new ErpException("Hoá đơn chờ không còn (đã lập chứng từ hoặc đã xoá) — tải lại danh sách.", 404);

    internal static async Task<long?> FindAsync(IDbConnection conn, int companyId, EInvoiceReader.Invoice inv, IDbTransaction? tx = null)
        => string.IsNullOrWhiteSpace(inv.Number) ? null : await conn.ExecuteScalarAsync<long?>("""
            select id from purchase_xml_parked where company_id = @companyId and seller_tax_code = @tax
              and upper(invoice_series) = upper(@series) and ltrim(invoice_no, '0') = ltrim(@no, '0') and invoice_no <> '' limit 1
            """, new { companyId, tax = inv.SellerTaxCode?.Trim() ?? "", series = inv.Series?.Trim() ?? "", no = inv.Number.Trim() }, tx);

    /// <summary>Nhớ ghép tên hàng trên hoá đơn của người bán với mặt hàng.</summary>
    internal static Task RememberAsync(IDbConnection conn, IDbTransaction? tx, int companyId, string sellerTax, string name, int itemId)
        => conn.ExecuteAsync("""
            insert into purchase_xml_maps(company_id, seller_tax_code, line_key, line_name, item_id) values (@companyId, @sellerTax, @key, @name, @itemId)
            on conflict (company_id, seller_tax_code, line_key) do update set item_id = excluded.item_id, line_name = excluded.line_name, updated_at = now()
            """, new { companyId, sellerTax, key = InvoiceItemMatch.Key(name), name = name.Length > 300 ? name[..300] : name, itemId }, tx);

    private static string Header(string? s)
        => string.IsNullOrWhiteSpace(s) ? "331" : s.Trim() is "331" or "1111" ? s.Trim() : throw new ErpException("Thanh toán: công nợ (331) hoặc tiền mặt (1111).");

    private static string Cut(string? s, int max) => (s ?? "").Trim() is var t && t.Length > max ? t[..max] : t;

    /// <summary>
    /// Kiểm tra các dòng người dùng gửi; mã chọn tay ghi vào bảng ghép mã của người bán (mọi hoá đơn chờ khác cùng tên hàng cập nhật theo), chỉ giữ riêng ở dòng khi
    /// hoá đơn không có MST người bán hoặc cùng tên hàng mà các dòng không cùng một mã.
    /// </summary>
    private static async Task<string> CleanLinesAsync(IDbConnection conn, IDbTransaction tx, int companyId, EInvoiceReader.Invoice inv, List<PurchaseXmlLineMap>? lines)
    {
        var byStt = inv.Lines.ToDictionary(l => l.Stt);
        var kept = (lines ?? []).Where(m => byStt.ContainsKey(m.Stt)).GroupBy(m => m.Stt).Select(g => g.Last()).ToList();
        foreach (var m in kept)
            if (!string.IsNullOrWhiteSpace(m.NewType) && m.NewType is not ("goods" or "service")) throw new ErpException($"Dòng {m.Stt}: loại mặt hàng tạo mới không hợp lệ.");
        var ids = kept.Where(m => m.ItemId is > 0).Select(m => m.ItemId!.Value).Distinct().ToArray();
        var own = (await conn.QueryAsync<int>("select id from items where company_id = @companyId and id = any(@ids)", new { companyId, ids }, tx)).ToHashSet();
        if (kept.FirstOrDefault(m => m.ItemId is > 0 && !own.Contains(m.ItemId.Value)) is { } bad) throw new ErpException($"Dòng {bad.Stt}: mặt hàng không thuộc đơn vị.");
        if (!string.IsNullOrWhiteSpace(inv.SellerTaxCode))
            foreach (var g in kept.Where(m => m.ItemId is > 0).GroupBy(m => InvoiceItemMatch.Key(byStt[m.Stt].Name)).ToList())
            {
                var all = inv.Lines.Count(l => InvoiceItemMatch.Key(l.Name) == g.Key);
                if (g.Key == "" || g.Count() < all || g.Select(m => m.ItemId).Distinct().Count() > 1) continue;
                await RememberAsync(conn, tx, companyId, inv.SellerTaxCode.Trim(), byStt[g.First().Stt].Name, g.First().ItemId!.Value);
                foreach (var m in g) kept[kept.IndexOf(m)] = m with { ItemId = null };
            }
        return JsonSerializer.Serialize(kept, Json);
    }

    private static async Task EnsureWarehouseAsync(IDbConnection conn, IDbTransaction tx, int companyId, int? warehouseId)
    {
        if (warehouseId is int id && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouses where id = @id and company_id = @companyId)", new { id, companyId }, tx))
            throw new ErpException("Kho không thuộc đơn vị.");
    }

    public static void Map(RouteGroupBuilder g)
    {
        g.MapGet("/parked", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync<ParkedRow>($"""
                select {Columns} from purchase_xml_parked p left join users u on u.id = p.created_by where p.company_id = @companyId order by p.invoice_date nulls last, p.id
                """, new { companyId })).ToList();
            var files = (await conn.QueryAsync<(long ParkedId, Guid Token, string Name, string Type, int Size)>("""
                select parked_id, token, file_name, content_type, size_bytes from attachment_staging where company_id = @companyId and parked_id is not null
                order by (content_type like '%xml%') desc, file_name
                """, new { companyId })).ToLookup(f => f.ParkedId);
            var lookup = new PurchaseXmlEndpoints.ParseLookup(conn, companyId);
            var list = new List<object>();
            foreach (var r in rows)
            {
                var maps = r.Maps();
                list.Add(new
                {
                    id = r.Id, warehouse_id = r.WarehouseId, header_account = r.HeaderAccount, created_by_name = r.CreatedByName, created_at = r.CreatedAt, maps,
                    attachments = files[r.Id].Select(f => new { token = f.Token, name = f.Name, path = f.Name, size = f.Size, content_type = f.Type, preview = AttachmentRules.PreviewOf(f.Type) }),
                    data = await lookup.ShapeAsync(r.Xml, EInvoiceReader.Parse(r.Xml), maps.ToDictionary(m => m.Stt), checkParked: false),
                });
            }
            return Results.Ok(list);
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPost("/parked", async (HttpContext ctx, Db db, PurchaseXmlParkInput i) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            var xml = i.Xml ?? "";
            if (System.Text.Encoding.UTF8.GetByteCount(xml) > InvoiceBundle.MaxXmlBytes) throw new ErpException("Tệp XML quá lớn (tối đa 5 MB).");
            var inv = EInvoiceReader.Parse(xml);
            var header = Header(i.HeaderAccount);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('purchase-xml:' || @companyId))", new { companyId }, tx);
            if (await PurchaseXmlEndpoints.DuplicateAsync(conn, companyId, inv, tx) is { } dup) throw new ErpException($"Hoá đơn này đã nhập: chứng từ {dup.No}.", 409);
            if (await FindAsync(conn, companyId, inv, tx) is not null) throw new ErpException("Hoá đơn này đang ở danh sách Chờ mã hàng.", 409);
            if (await conn.ExecuteScalarAsync<int>("select count(*)::int from purchase_xml_parked where company_id = @companyId", new { companyId }, tx) >= MaxParked)
                throw new ErpException($"Danh sách Chờ mã hàng đã có {MaxParked} hoá đơn — lập hoặc xoá bớt rồi thêm tiếp.");
            await EnsureWarehouseAsync(conn, tx, companyId, i.WarehouseId);
            var lines = await CleanLinesAsync(conn, tx, companyId, inv, i.Lines);
            var id = await conn.ExecuteScalarAsync<long>("""
                insert into purchase_xml_parked(company_id, xml, seller_tax_code, seller_name, invoice_series, invoice_no, invoice_date, warehouse_id, header_account, lines, created_by)
                values (@companyId, @xml, @tax, @name, @series, @no, @date::date, @wh, @header, @lines::jsonb, @userId) returning id
                """, new
            {
                companyId, xml, tax = Cut(inv.SellerTaxCode, 20), name = Cut(inv.SellerName, 400), series = Cut(inv.Series, 20), no = Cut(inv.Number, 30),
                date = inv.Date?.Date, wh = i.WarehouseId, header, lines, userId,
            }, tx);
            var tokens = (i.AttachmentTokens ?? []).Distinct().ToArray();
            var kept = await conn.ExecuteAsync("""
                update attachment_staging set parked_id = @id where token = any(@tokens) and company_id = @companyId and user_id = @userId and parked_id is null
                """, new { id, tokens, companyId, userId }, tx);
            // Hộp hoá đơn đầu vào có ngay hoá đơn để đối chiếu (chưa hạch toán).
            if (!string.IsNullOrWhiteSpace(inv.SellerTaxCode) && !string.IsNullOrWhiteSpace(inv.Number))
                await InputInvoiceEndpoints.InsertAsync(conn, tx, companyId, userId, inv, xml, null, "xml-import");
            await Audit.WriteAsync(conn, tx, companyId, userId, "create", "purchase-xml-parked", id, $"HĐ {inv.Series}-{inv.Number} MST {inv.SellerTaxCode} chờ mã hàng");
            await tx.CommitAsync();
            return Results.Ok(new { id, attachments_kept = kept, attachments_missing = tokens.Length - kept });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPut("/parked/{id:long}", async (HttpContext ctx, Db db, long id, PurchaseXmlParkInput i) =>
        {
            var companyId = ctx.CompanyId();
            var header = Header(i.HeaderAccount);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var row = await LoadAsync(conn, companyId, id, tx);
            await EnsureWarehouseAsync(conn, tx, companyId, i.WarehouseId);
            var lines = await CleanLinesAsync(conn, tx, companyId, EInvoiceReader.Parse(row.Xml), i.Lines);
            await conn.ExecuteAsync("update purchase_xml_parked set warehouse_id = @wh, header_account = @header, lines = @lines::jsonb, updated_at = now() where id = @id",
                new { id, wh = i.WarehouseId, header, lines }, tx);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/parked/{id:long}", async (HttpContext ctx, Db db, long id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var inv = await conn.QuerySingleOrDefaultAsync<(string Series, string No, string Tax)?>("""
                delete from purchase_xml_parked where id = @id and company_id = @companyId returning invoice_series, invoice_no, seller_tax_code
                """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy hoá đơn chờ.", 404);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "purchase-xml-parked", id, $"HĐ {inv.Series}-{inv.No} MST {inv.Tax}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // Dò lại mã cho hoá đơn đã đọc mà chưa lưu (vừa thêm mặt hàng, sửa bảng ghép mã).
        g.MapPost("/match", async (HttpContext ctx, Db db, PurchaseXmlMatchInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var lookup = new PurchaseXmlEndpoints.ParseLookup(conn, ctx.CompanyId());
            var list = new List<object>();
            foreach (var inv in i.Invoices ?? [])
            {
                var rows = new List<object>();
                foreach (var l in inv.Lines ?? [])
                {
                    var hit = await lookup.ResolveAsync(inv.SellerTaxCode, null, l.Code, l.Name);
                    rows.Add(new { stt = l.Stt, item_id = hit.Item?.Id, item_code = hit.Item?.Code, item_name = hit.Item?.Name, matched_by = hit.By });
                }
                list.Add(rows);
            }
            return Results.Ok(list);
        }).RequirePerm(Perm.VoucherEdit);

        // Bảng ghép mã theo người bán (khoá "S:" hoá đơn bán, "P:" / "K:" phiếu nhập kho từ ảnh — không hiện).
        g.MapGet("/maps", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select m.seller_tax_code, m.line_key, coalesce(m.line_name, m.line_key) as line_name, m.item_id, i.code as item_code, i.name as item_name, i.unit as item_unit,
                       i.is_active as item_active, m.updated_at,
                       (select p.name from partners p where p.company_id = m.company_id and trim(p.tax_code) = m.seller_tax_code order by p.is_supplier desc, p.id limit 1) as seller_name
                from purchase_xml_maps m join items i on i.id = m.item_id
                where m.company_id = @companyId and m.seller_tax_code not like '_:%' order by m.updated_at desc, m.line_key
                """, new { companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPut("/maps", async (HttpContext ctx, Db db, PurchaseXmlMapInput i) =>
        {
            var companyId = ctx.CompanyId();
            var tax = (i.SellerTaxCode ?? "").Trim();
            var key = string.IsNullOrWhiteSpace(i.LineKey) ? InvoiceItemMatch.Key(i.Name) : i.LineKey;
            if (tax.Length is 0 or > 20 || tax.Contains(':') || key == "") throw new ErpException("Thiếu mã số thuế người bán hoặc tên hàng trên hoá đơn.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var code = await conn.ExecuteScalarAsync<string?>("select code from items where id = @ItemId and company_id = @companyId", new { i.ItemId, companyId }, tx)
                ?? throw new ErpException("Mặt hàng không thuộc đơn vị.");
            if (string.IsNullOrWhiteSpace(i.LineKey)) await RememberAsync(conn, tx, companyId, tax, i.Name!.Trim(), i.ItemId);
            else if (await conn.ExecuteAsync("""
                         update purchase_xml_maps set item_id = @ItemId, updated_at = now() where company_id = @companyId and seller_tax_code = @tax and line_key = @key
                         """, new { companyId, tax, key, i.ItemId }, tx) == 0) throw new ErpException("Không tìm thấy dòng ghép mã.", 404);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "purchase-xml-map", null, $"MST {tax}: {key} → {code}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/maps", async (HttpContext ctx, Db db, string seller, string key) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("""
                delete from purchase_xml_maps where company_id = @companyId and seller_tax_code = @seller and line_key = @key and seller_tax_code not like '_:%'
                """, new { companyId, seller, key });
            if (n == 0) throw new ErpException("Không tìm thấy dòng ghép mã.", 404);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "purchase-xml-map", null, $"MST {seller}: {key}");
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);
    }
}
