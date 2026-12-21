using System.Data;
using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="ItemId">Mặt hàng dùng cho mã này ở mọi chứng từ chờ; null = bỏ chọn, dò lại theo danh mục.</param>
public sealed record TradeParkedCodeInput(string? Code, int? ItemId);
public sealed record TradeParkedCreateInput(List<long>? Ids, bool Post);

/// <summary>
/// Chứng từ nhập từ Excel chờ mã hàng (251): hoá đơn mua, phiếu nhập kho có mã hàng chưa khai. Chưa lập chứng từ, chưa vào sổ. Mỗi lần mở dò lại danh mục nên
/// thêm hoặc sửa mặt hàng ở đâu cũng cập nhật; chọn một mặt hàng có sẵn cho mã trong tệp thì áp cho mọi chứng từ chờ có mã đó. Đủ mã thì lập chứng từ bằng
/// đúng các bước của màn nhập Excel (<see cref="TradeImportEndpoints.ProcessAsync"/>).
/// </summary>
public static class TradeImportParkedEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    /// <summary>Số chứng từ chờ tối đa của một đơn vị.</summary>
    public const int MaxParked = 1000;

    private sealed class ParkedRow
    {
        public long Id { get; set; }
        public string Type { get; set; } = "";
        public string? No { get; set; }
        public string Rows { get; set; } = "[]";
        public string Codes { get; set; } = "{}";
        public string FileName { get; set; } = "";
        public string? CreatedByName { get; set; }
        public DateTime CreatedAt { get; set; }
        public List<TradeImport.Row> Lines() => JsonSerializer.Deserialize<List<TradeImport.Row>>(Rows, Json) ?? [];
        public Dictionary<string, int> Chosen() => JsonSerializer.Deserialize<Dictionary<string, int>>(Codes) ?? [];
    }

    private const string Columns = """
        p.id as "Id", p.doc_type as "Type", p.doc_no as "No", p.rows::text as "Rows", p.codes::text as "Codes", p.file_name as "FileName",
        u.full_name as "CreatedByName", p.created_at as "CreatedAt"
        """;

    private static string Cut(string? s, int max) => (s ?? "").Trim() is var t && t.Length > max ? t[..max] : t;

    private static Task LockAsync(IDbConnection conn, IDbTransaction tx, int companyId)
        => conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('trade-import:' || @companyId))", new { companyId }, tx);

    /// <summary>Chứng từ cùng loại + số, hoặc hoá đơn mua cùng nhà cung cấp + ký hiệu + số đang ở danh sách chờ (trừ chính nó).</summary>
    internal static async Task<string?> ProblemAsync(IDbConnection conn, IDbTransaction tx, int companyId, TradeImport.Group g, string? partnerCode, string? series, string? invoiceNo)
    {
        const string where = " — lập hoặc xoá ở thẻ Chờ mã hàng.";
        if (g.No is { } no && await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from trade_import_parked where company_id = @companyId and doc_type = @Type and upper(doc_no) = upper(@no) and id is distinct from @ParkedId)
                """, new { companyId, g.Type, no, g.ParkedId }, tx))
            return $"{TradeImport.TypeName(g.Type)} số {no} đang chờ mã hàng{where}";
        if (g.Type == "MH" && invoiceNo is not null && await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from trade_import_parked where company_id = @companyId and doc_type = 'MH' and upper(partner_code) = upper(@partner)
                  and upper(invoice_series) = upper(@series) and invoice_no <> '' and ltrim(invoice_no, '0') = ltrim(@invoiceNo, '0') and id is distinct from @ParkedId)
                """, new { companyId, partner = partnerCode ?? "", series = series ?? "", invoiceNo, g.ParkedId }, tx))
            return $"Hoá đơn {series}{(series is null ? "" : "-")}{invoiceNo} đang chờ mã hàng{where}";
        return null;
    }

    internal static async Task SaveAsync(IDbConnection conn, IDbTransaction tx, int companyId, int userId, TradeImport.Group g, string fileName)
    {
        if (await conn.ExecuteScalarAsync<int>("select count(*)::int from trade_import_parked where company_id = @companyId", new { companyId }, tx) >= MaxParked)
            throw new ErpException($"Danh sách Chờ mã hàng đã có {MaxParked} chứng từ — lập hoặc xoá bớt rồi nhập tiếp.");
        string Any(Func<TradeImport.Row, string?> f) => (g.Rows.Select(f).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? "").Trim();
        var (partner, series, invoice) = (Any(r => r.PartnerCode), Any(r => r.InvoiceSeries), Any(r => r.InvoiceNo));
        if (partner.Length > 60 || series.Length > 30 || invoice.Length > 60) throw new ErpException($"Dòng {g.First.RowNo}: mã đối tượng, ký hiệu hoặc số hoá đơn quá dài.");
        await conn.ExecuteAsync("""
            insert into trade_import_parked(company_id, doc_type, doc_no, doc_date, partner_code, invoice_series, invoice_no, rows, file_name, created_by)
            values (@companyId, @Type, @No, @date::date, @partner, @series, @invoice, @rows::jsonb, @file, @userId)
            """, new { companyId, g.Type, g.No, date = g.Head.Date, partner, series, invoice, rows = JsonSerializer.Serialize(g.Rows, Json), file = Cut(fileName, 255), userId }, tx);
    }

    private static async Task<List<ParkedRow>> LoadAsync(IDbConnection conn, IDbTransaction? tx, int companyId, long[]? ids = null)
        => (await conn.QueryAsync<ParkedRow>($"""
            select {Columns} from trade_import_parked p left join users u on u.id = p.created_by
            where p.company_id = @companyId and (@ids::bigint[] is null or p.id = any(@ids)) order by p.doc_date, p.id
            """, new { companyId, ids }, tx)).ToList();

    private static decimal AmountOf(IEnumerable<TradeImport.Row> rows)
        => rows.Where(r => !r.IsCost).Sum(r => r.Quantity * (r.UnitPrice ?? 0) * (1 - (r.DiscountRate ?? 0) / 100) * (1 + (r.VatRate ?? 0) / 100));

    public static void Map(RouteGroupBuilder g)
    {
        g.MapGet("/parked", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var docs = await LoadAsync(conn, null, companyId);
            if (docs.Count == 0) return Results.Ok(new { docs = Array.Empty<object>(), codes = Array.Empty<object>() });
            var all = (await conn.QueryAsync<(int Id, string Code, string Name, string Type, bool Active)>(
                "select id, code, name, item_type, is_active from items where company_id = @companyId", new { companyId })).ToList();
            var byId = all.ToDictionary(x => x.Id);
            var byCode = all.GroupBy(x => TradeImport.CodeKey(x.Code)).ToDictionary(x => x.Key, x => x.First());
            var partners = (await conn.QueryAsync<(string Code, string Name)>("select code, name from partners where company_id = @companyId", new { companyId }))
                .GroupBy(x => TradeImport.CodeKey(x.Code)).ToDictionary(x => x.Key, x => x.First().Name);
            var match = new InvoiceItemMatch(all.Where(x => x.Active).Select(x => new InvoiceItemMatch.Item(x.Id, x.Code, x.Name, x.Type)));

            // Mã trong tệp → mặt hàng: kế toán đã chọn trước, rồi đến mã trong danh mục.
            (int Id, string Code, string Name, bool Chosen)? Hit(string key, Dictionary<string, int> chosen)
                => chosen.TryGetValue(key, out var id) && byId.TryGetValue(id, out var c) ? (c.Id, c.Code, c.Name, true)
                    : byCode.TryGetValue(key, out var i) ? (i.Id, i.Code, i.Name, false) : null;

            var parsed = docs.Select(d => (Doc: d, Rows: d.Lines(), Chosen: d.Chosen())).ToList();
            var codes = parsed.SelectMany(d => d.Rows.Where(r => !r.IsCost).Select(r => (d.Doc.Id, Row: r, Key: TradeImport.CodeKey(r.ItemCode), Hit: Hit(TradeImport.CodeKey(r.ItemCode), d.Chosen))))
                .GroupBy(x => x.Key).Where(x => x.Any(y => y.Hit is null || y.Hit.Value.Chosen)).Select(x =>
                {
                    var first = x.First();
                    var name = x.Select(y => y.Row.Description).FirstOrDefault(y => !string.IsNullOrWhiteSpace(y))?.Trim();
                    var hit = x.All(y => y.Hit is not null) ? first.Hit : null;
                    return new
                    {
                        code = first.Row.ItemCode.Trim(), name, docs = x.Select(y => y.Id).Distinct().Count(), quantity = x.Sum(y => y.Row.Quantity),
                        item = hit is { } h ? new { id = h.Id, code = h.Code, name = h.Name } : null,
                        suggestions = hit is null ? match.Suggest(first.Row.ItemCode, name).Select(i => new { id = i.Id, code = i.Code, name = i.Name }) : [],
                        // Giá, thuế suất của dòng đầu để điền sẵn khi thêm mặt hàng (giá VND).
                        unit_price = first.Row.Currency is null or "VND" ? first.Row.UnitPrice : null, vat_rate = first.Row.VatRate,
                    };
                }).OrderBy(x => x.item is not null).ThenBy(x => x.code, StringComparer.OrdinalIgnoreCase).ToList();
            return Results.Ok(new
            {
                codes,
                docs = parsed.Select(d =>
                {
                    var grp = new TradeImport.Group(d.Doc.Type, d.Doc.No, d.Rows);
                    string? Any(Func<TradeImport.Row, string?> f) => d.Rows.Select(f).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim();
                    var partner = Any(r => r.PartnerCode);
                    return new
                    {
                        id = d.Doc.Id, type = d.Doc.Type, no = d.Doc.No, date = grp.Head.Date, partner_code = partner,
                        partner_name = partner is null ? null : partners.GetValueOrDefault(TradeImport.CodeKey(partner)),
                        invoice = Any(r => r.InvoiceNo) is { } inv ? $"{Any(r => r.InvoiceSeries)}-{inv}".TrimStart('-') : null, description = grp.Head.Description,
                        currency = grp.Currency ?? "VND", amount = decimal.Round(AmountOf(d.Rows), grp.Currency is null or "VND" ? 0 : 2, MidpointRounding.AwayFromZero),
                        file = d.Doc.FileName, rows = grp.RowsLabel, created_by_name = d.Doc.CreatedByName, created_at = d.Doc.CreatedAt,
                        missing = TradeImport.MissingCodes(grp, c => Hit(TradeImport.CodeKey(c), d.Chosen) is not null),
                        lines = d.Rows.Select(r => new
                        {
                            row = r.RowNo, code = r.IsCost ? null : r.ItemCode, item = r.IsCost ? null : Hit(TradeImport.CodeKey(r.ItemCode), d.Chosen) is { } h ? $"{h.Code} — {h.Name}" : null,
                            description = r.Description, warehouse = r.WarehouseCode, quantity = r.IsCost ? (decimal?)null : r.Quantity, unit_price = r.UnitPrice, vat_rate = r.VatRate,
                            lot = r.LotNo, expiry = r.ExpiryDate, cost_amount = r.CostAmount,
                        }),
                    };
                }),
            });
        }).RequirePerm(Perm.VoucherEdit);

        // Chọn mặt hàng có sẵn cho một mã trong tệp — áp cho mọi chứng từ chờ có mã đó.
        g.MapPut("/parked/codes", async (HttpContext ctx, Db db, TradeParkedCodeInput i) =>
        {
            var companyId = ctx.CompanyId();
            var key = TradeImport.CodeKey(i.Code);
            if (key == "") throw new ErpException("Thiếu mã hàng trong tệp.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await LockAsync(conn, tx, companyId);
            string? code = null;
            if (i.ItemId is int itemId)
                code = await conn.ExecuteScalarAsync<string?>("select code from items where id = @itemId and company_id = @companyId", new { itemId, companyId }, tx)
                    ?? throw new ErpException("Mặt hàng không thuộc đơn vị.");
            var docs = (await LoadAsync(conn, tx, companyId)).Where(d => d.Lines().Any(r => !r.IsCost && TradeImport.CodeKey(r.ItemCode) == key)).ToList();
            if (docs.Count == 0) throw new ErpException("Không còn chứng từ chờ nào có mã này — tải lại danh sách.", 404);
            foreach (var d in docs)
            {
                var map = d.Chosen();
                if (i.ItemId is int id) map[key] = id;
                else map.Remove(key);
                await conn.ExecuteAsync("update trade_import_parked set codes = @codes::jsonb, updated_at = now() where id = @Id", new { d.Id, codes = JsonSerializer.Serialize(map) }, tx);
            }
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "trade-import-parked", null, $"Mã trong tệp {key} → {code ?? "dò theo danh mục"}: {docs.Count} chứng từ chờ");
            await tx.CommitAsync();
            return Results.Ok(new { docs = docs.Count });
        }).RequirePerm(Perm.VoucherEdit);

        // Lập chứng từ: từng chứng từ một — chứng từ lỗi hoặc còn thiếu mã ở lại danh sách kèm lý do, chứng từ khác vẫn lập.
        g.MapPost("/parked/create", async (HttpContext ctx, Db db, TradeService trade, ILoggerFactory logs, TradeParkedCreateInput i) =>
        {
            if (i.Post && !ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Bạn không có quyền ghi sổ chứng từ.", 403);
            var ids = (i.Ids ?? []).Distinct().ToArray();
            if (ids.Length == 0) throw new ErpException("Chưa chọn chứng từ nào.");
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await LockAsync(conn, tx, companyId);
            var docs = await LoadAsync(conn, tx, companyId, ids);
            if (docs.Count != ids.Length) throw new ErpException("Có chứng từ không còn trong danh sách chờ (đã lập hoặc đã xoá) — tải lại danh sách.", 404);
            var items = (await conn.QueryAsync<(int Id, string Code)>("select id, code from items where company_id = @companyId", new { companyId }, tx)).ToDictionary(x => x.Id, x => x.Code);
            var groups = docs.Select(d => new TradeImport.Group(d.Type, d.No,
                TradeImport.Remap(d.Lines(), d.Chosen().Where(x => items.ContainsKey(x.Value)).ToDictionary(x => x.Key, x => items[x.Value]))) { ParkedId = d.Id }).ToList();
            var batch = await TradeImportEndpoints.ProcessAsync(conn, tx, trade, companyId, userId, ctx.User.HasPerm(Perm.CreditOverride), true, i.Post, groups);
            var made = batch.Done.Where(x => x.Item.VoucherId is not null).ToList();
            if (made.Count > 0)
            {
                await conn.ExecuteAsync("delete from trade_import_parked where id = any(@done)", new { done = made.Select(x => x.Group.ParkedId!.Value).ToArray() }, tx);
                await Audit.WriteAsync(conn, tx, companyId, userId, "import", "trade-vouchers", null,
                    $"Từ Chờ mã hàng: {string.Join(", ", made.Take(20).Select(x => x.Item.VoucherNo))}{(made.Count > 20 ? $" và {made.Count - 20} chứng từ khác" : "")}{(i.Post ? ", ghi sổ" : "")}");
                await tx.CommitAsync();
                // Trả kết nối trước khi gửi thông báo (tự mở kết nối, gửi thư / đẩy có thể chậm) — không giữ hai kết nối cùng lúc.
                await tx.DisposeAsync();
                await conn.DisposeAsync();
                await ApprovalEndpoints.NotifyBatchAsync(db, companyId, batch.Pending, logs.CreateLogger("Approval"));
            }
            else await tx.RollbackAsync();
            return Results.Ok(new
            {
                created = made.Count, pending = batch.Pending.Count,
                items = batch.Done.Select(x => new
                {
                    id = x.Group.ParkedId, type = x.Item.Type, voucher_id = x.Item.VoucherId, voucher_no = x.Item.VoucherNo, action = x.Item.Action, message = x.Item.Message,
                }),
            });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/parked/{id:long}", async (HttpContext ctx, Db db, long id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var d = await conn.QuerySingleOrDefaultAsync<(string Type, string? No, DateTime Date, string File)?>("""
                delete from trade_import_parked where id = @id and company_id = @companyId returning doc_type, doc_no, doc_date::timestamp, file_name
                """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy chứng từ chờ.", 404);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "trade-import-parked", id, $"{d.Type} {d.No} ngày {d.Date:dd'/'MM'/'yyyy} ({d.File})");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);
    }
}
