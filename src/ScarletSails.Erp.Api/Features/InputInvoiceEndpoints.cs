using System.Data;
using System.Text;
using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record InputInvoiceIgnoreInput(bool Ignored, string? Note);

/// <summary>
/// Hộp hoá đơn đầu vào (119): tải tệp XML hoá đơn điện tử người bán gửi (nhiều tệp một lần, trùng thì bỏ qua), đối chiếu với sổ — chứng từ mua (MH / CP), lần
/// nhận hoá đơn, dòng thuế ghi tay (PC / PK…) cùng MST người bán + ký hiệu + số: đã hạch toán, lệch tiền / thuế, hạch toán trùng, chưa hạch toán (người bán
/// còn hàng chờ hoá đơn → gợi ý nhận hoá đơn); chiều ngược: chứng từ mua có số hoá đơn mà hộp chưa có hoá đơn.
/// </summary>
public static class InputInvoiceEndpoints
{
    private sealed class Row
    {
        public long Id { get; set; }
        public string SellerTaxCode { get; set; } = "";
        public string SellerName { get; set; } = "";
        public string InvoiceSeries { get; set; } = "";
        public string InvoiceNo { get; set; } = "";
        public DateTime? InvoiceDate { get; set; }
        public string Currency { get; set; } = "VND";
        public decimal ExchangeRate { get; set; }
        public decimal NetAmount { get; set; }
        public decimal VatAmount { get; set; }
        public decimal TotalAmount { get; set; }
        public string Groups { get; set; } = "[]";
        public string Source { get; set; } = "";
        public bool Ignored { get; set; }
        public string? Note { get; set; }
        public string? FileName { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    private sealed record BookedRow(string TaxCode, string Series, string No, long VoucherId, string VoucherType, string VoucherNo, decimal Net, decimal Vat);

    private static string Key(string tax, string? series, string no) => $"{tax.Trim()}|{(series ?? "").Trim().ToUpperInvariant()}|{no.Trim().TrimStart('0')}";

    /// <summary>Chứng từ đã ghi hoá đơn của các MST người bán (đã ghi sổ hoặc nháp): hoá đơn mua / chi phí mua (bỏ hoá đơn mua đã nhận hoá đơn — tính ở lần nhận),
    /// lần nhận hoá đơn, dòng thuế ghi tay.</summary>
    /// <summary>Chứng từ đã hạch toán hoá đơn (chỉ chứng từ đã ghi sổ — khớp tab "Chứng từ chưa có hoá đơn"; nháp chưa tính là đã hạch toán).</summary>
    private static async Task<ILookup<string, InputInvoices.Booked>> BookedAsync(IDbConnection conn, int companyId, string[] taxCodes)
    {
        var rows = await conn.QueryAsync<BookedRow>("""
            select trim(p.tax_code) as "TaxCode", coalesce(v.invoice_series, '') as "Series", v.invoice_no as "No", v.id as "VoucherId", v.voucher_type as "VoucherType",
                   v.voucher_no as "VoucherNo",
                   coalesce((select sum(t.net_vnd) from trade_lines t where t.voucher_id = v.id), 0)
                   + coalesce((select sum(c.amount) from trade_costs c where c.voucher_id = v.id and (c.partner_id is null or c.partner_id = v.partner_id)), 0) as "Net",
                   coalesce((select sum(t.vat_vnd) from trade_lines t where t.voucher_id = v.id), 0)
                   + coalesce((select sum(c.vat_amount) from trade_costs c where c.voucher_id = v.id and (c.partner_id is null or c.partner_id = v.partner_id)), 0) as "Vat"
            from vouchers v join partners p on p.id = v.partner_id
            where v.company_id = @companyId and v.voucher_type in ('MH', 'CP') and not v.price_only and v.invoice_receipt_id is null and v.status = 'posted'
              and coalesce(trim(v.invoice_no), '') <> '' and trim(p.tax_code) = any(@taxCodes)
            union all
            select trim(p.tax_code), coalesce(r.invoice_series, ''), r.invoice_no, coalesce(r.voucher_id, 0), 'NH', coalesce(n.voucher_no, 'Nhận HĐ ' || to_char(r.receipt_date, 'DD/MM/YYYY')),
                   r.net_amount, r.vat_amount
            from invoice_receipts r join partners p on p.id = r.partner_id left join vouchers n on n.id = r.voucher_id
            where r.company_id = @companyId and trim(p.tax_code) = any(@taxCodes) and (n.id is null or n.status = 'posted')
            union all
            select trim(l.invoice_tax_code), coalesce(l.invoice_series, ''), l.invoice_no, v.id, v.voucher_type, v.voucher_no, sum(coalesce(l.vat_base, 0)), sum(l.amount_vnd)
            from voucher_lines l join vouchers v on v.id = l.voucher_id
            where v.company_id = @companyId and v.voucher_type not in ('MH', 'CP', 'TM', 'HD', 'TL', 'NH') and v.reversal_of is null and v.status = 'posted'
              and coalesce(trim(l.invoice_no), '') <> '' and trim(l.invoice_tax_code) = any(@taxCodes)
            group by 1, 2, 3, 4, 5, 6
            """, new { companyId, taxCodes });
        return rows.ToLookup(r => Key(r.TaxCode, r.Series, r.No), r => new InputInvoices.Booked(r.VoucherId, r.VoucherType, r.VoucherNo, r.Net, r.Vat));
    }

    /// <summary>Lưu một hoá đơn vào hộp; đã có (cùng MST + ký hiệu + số) → không đổi, trả null.</summary>
    internal static async Task<long?> InsertAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int userId, EInvoiceReader.Invoice inv, string xml,
        string? fileName, string source)
    {
        if (string.IsNullOrWhiteSpace(inv.SellerTaxCode) || string.IsNullOrWhiteSpace(inv.Number))
            throw new ErpException("Hoá đơn thiếu mã số thuế người bán hoặc số hoá đơn.");
        var rate = inv.Currency == "VND" ? 1m : inv.ExchangeRate;
        var groups = InputInvoices.Groups(inv.Lines.Select(l => (l.VatRate, l.Amount * rate)), inv.TotalNet * rate, inv.TotalVat * rate);
        var note = new List<string>();
        var own = await conn.ExecuteScalarAsync<string?>("select nullif(trim(tax_code), '') from companies where id = @companyId", new { companyId }, tx);
        if (own is not null && !string.IsNullOrWhiteSpace(inv.BuyerTaxCode) && inv.BuyerTaxCode.Trim() != own)
            note.Add($"MST người mua trên hoá đơn {inv.BuyerTaxCode} khác MST đơn vị");
        if (string.IsNullOrWhiteSpace(inv.AuthorityCode)) note.Add("không có mã cơ quan thuế (hoá đơn không mã hoặc chưa cấp mã)");
        return await conn.ExecuteScalarAsync<long?>("""
            insert into input_invoices(company_id, seller_tax_code, seller_name, seller_address, template_code, invoice_series, invoice_no, invoice_date, currency,
                exchange_rate, net_amount, vat_amount, total_amount, groups, xml, file_name, source, note, created_by)
            values (@companyId, @tax, @name, @addr, @tpl, @series, @no, @date::date, @Currency, @rate, @net, @vat, @total, @groups::jsonb, @xml, @fileName, @source, @note, @userId)
            on conflict (company_id, seller_tax_code, invoice_series, invoice_no) do nothing
            returning id
            """, new
        {
            companyId, tax = inv.SellerTaxCode.Trim(), name = Cut(inv.SellerName, 400) ?? "", addr = Cut(inv.SellerAddress, 500), tpl = Cut(inv.TemplateCode, 20),
            series = (inv.Series ?? "").Trim().ToUpperInvariant(), no = inv.Number.Trim(), date = inv.Date?.Date, inv.Currency, rate,
            net = Math.Round(inv.TotalNet * rate, 0), vat = Math.Round(inv.TotalVat * rate, 0), total = Math.Round(inv.TotalPayment * rate, 0),
            groups = JsonSerializer.Serialize(groups.Select(g => new { rate = g.Rate, @base = g.Base, vat = g.Vat })), xml, fileName = Cut(fileName, 255), source,
            note = note.Count == 0 ? null : Cut(string.Join("; ", note), 500), userId,
        }, tx);
    }

    /// <summary>Hoá đơn mua / chi phí mua đã ghi sổ có số hoá đơn mà hộp chưa có tệp, trong khoảng @from – @to.</summary>
    internal static string MissingSql(string columns) => $"select {columns} " + """
        from vouchers v left join partners p on p.id = v.partner_id
        where v.company_id = @companyId and v.voucher_type in ('MH', 'CP') and v.status = 'posted' and not coalesce(v.is_import, false) and not v.price_only
          and coalesce(trim(v.invoice_no), '') <> '' and v.posting_date between @from::date and @to::date
          and not exists (select 1 from input_invoices i where i.company_id = v.company_id and i.seller_tax_code = trim(p.tax_code)
                          and i.invoice_series = upper(trim(coalesce(v.invoice_series, ''))) and ltrim(i.invoice_no, '0') = ltrim(trim(v.invoice_no), '0'))
        order by v.posting_date, v.voucher_no
        """;

    /// <param name="Note">Chứng từ đã hạch toán và số lệch (hoá đơn lệch tiền, hạch toán trùng).</param>
    internal sealed record State(long Id, string Series, string No, DateTime? Date, string Status, string? Note);

    /// <summary>Tình trạng đối chiếu từng hoá đơn trong hộp theo ngày hoá đơn — cùng cách với lưới của màn.</summary>
    internal static async Task<List<State>> StatesAsync(IDbConnection conn, int companyId, DateTime from, DateTime to)
    {
        var rows = (await conn.QueryAsync<Row>("""
            select id as "Id", seller_tax_code as "SellerTaxCode", invoice_series as "InvoiceSeries", invoice_no as "InvoiceNo", invoice_date::timestamp as "InvoiceDate",
                   net_amount as "NetAmount", vat_amount as "VatAmount", ignored as "Ignored"
            from input_invoices where company_id = @companyId and coalesce(invoice_date, created_at::date) between @from::date and @to::date
            """, new { companyId, from, to })).ToList();
        var taxes = rows.Select(r => r.SellerTaxCode).Distinct().ToArray();
        var booked = await BookedAsync(conn, companyId, taxes);
        var pending = await PendingAsync(conn, companyId, taxes);
        return rows.Select(r =>
        {
            var b = booked[Key(r.SellerTaxCode, r.InvoiceSeries, r.InvoiceNo)].ToList();
            return new State(r.Id, r.InvoiceSeries, r.InvoiceNo, r.InvoiceDate, InputInvoices.Status(r.Ignored, r.NetAmount, r.VatAmount, b, pending.Contains(r.SellerTaxCode)),
                b.Count == 0 ? null : string.Join("; ", b.Select(x => $"{x.VoucherNo}: tiền hàng {DebtSettlementEndpoints.Vnd(x.Net)}, thuế {DebtSettlementEndpoints.Vnd(x.Vat)}"))
                    + $". Hoá đơn: tiền hàng {DebtSettlementEndpoints.Vnd(r.NetAmount)}, thuế {DebtSettlementEndpoints.Vnd(r.VatAmount)}.");
        }).ToList();
    }

    /// <summary>Người bán còn hoá đơn mua hàng về trước, chờ hoá đơn.</summary>
    private static async Task<HashSet<string>> PendingAsync(IDbConnection conn, int companyId, string[] taxes) => (await conn.QueryAsync<string>("""
        select distinct trim(p.tax_code) from vouchers v join partners p on p.id = v.partner_id
        where v.company_id = @companyId and v.voucher_type = 'MH' and v.invoice_later and v.invoice_receipt_id is null and v.status = 'posted'
          and trim(p.tax_code) = any(@taxes)
        """, new { companyId, taxes })).ToHashSet();

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/input-invoices").RequireAuthorization().CompanyScope();

        g.MapPost("/upload", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            var form = await ctx.Request.ReadFormAsync();
            if (form.Files.Count == 0) throw new ErpException("Chưa chọn tệp XML hoá đơn.");
            if (form.Files.Count > 500) throw new ErpException("Tối đa 500 tệp một lần.");
            await using var conn = await db.OpenAsync();
            var results = new List<object>();
            foreach (var f in form.Files)
            {
                try
                {
                    if (!f.FileName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) throw new ErpException("Chỉ nhận tệp .xml (gói ZIP / PDF: dùng Nhập hoá đơn mua từ tệp XML).");
                    if (f.Length > InvoiceBundle.MaxXmlBytes) throw new ErpException("Tệp XML quá lớn (tối đa 5 MB).");
                    using var ms = new MemoryStream();
                    await f.CopyToAsync(ms);
                    var xml = new UTF8Encoding(false).GetString(ms.ToArray()).TrimStart('﻿');
                    var inv = EInvoiceReader.Parse(xml);
                    var id = await InsertAsync(conn, null, companyId, ctx.UserId(), inv, xml, f.FileName, "upload");
                    results.Add(new { file = f.FileName, ok = true, added = id is not null, id, invoice = $"{inv.Series}-{inv.Number}", seller = inv.SellerName,
                        message = id is null ? "Đã có trong hộp." : null });
                }
                catch (Exception e) when (e is ErpException or System.Xml.XmlException or FormatException)
                {
                    results.Add(new { file = f.FileName, ok = false, added = false, id = (long?)null, invoice = (string?)null, seller = (string?)null, message = e.Message });
                }
            }
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "upload", "input_invoices", null, $"{form.Files.Count} tệp");
            return Results.Ok(new { results });
        }).RequirePerm(Perm.VoucherEdit).DisableAntiforgery().RecordImport("input-invoices", ImportShape.FileResults, fixedApply: true);

        g.MapGet("", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync<Row>("""
                select id as "Id", seller_tax_code as "SellerTaxCode", seller_name as "SellerName", invoice_series as "InvoiceSeries", invoice_no as "InvoiceNo",
                       invoice_date::timestamp as "InvoiceDate", currency as "Currency", exchange_rate as "ExchangeRate", net_amount as "NetAmount",
                       vat_amount as "VatAmount", total_amount as "TotalAmount", groups::text as "Groups", source as "Source", ignored as "Ignored", note as "Note",
                       file_name as "FileName", created_at as "CreatedAt"
                from input_invoices where company_id = @companyId and coalesce(invoice_date, created_at::date) between @from::date and @to::date
                order by invoice_date desc nulls last, id desc
                """, new { companyId, from = from.Date, to = to.Date })).ToList();
            var taxes = rows.Select(r => r.SellerTaxCode).Distinct().ToArray();
            var booked = await BookedAsync(conn, companyId, taxes);
            var pending = await PendingAsync(conn, companyId, taxes);
            var partners = (await conn.QueryAsync<(string Tax, int Id)>("""
                select trim(tax_code), min(id) from partners where company_id = @companyId and trim(tax_code) = any(@taxes) group by 1
                """, new { companyId, taxes })).ToDictionary(x => x.Tax, x => x.Id);
            var risky = await RiskyTaxpayerEndpoints.ActiveAsync(conn, companyId);
            var parked = (await conn.QueryAsync<(string Tax, string Series, string No)>(
                "select seller_tax_code, invoice_series, invoice_no from purchase_xml_parked where company_id = @companyId", new { companyId }))
                .Select(x => Key(x.Tax, x.Series, x.No)).ToHashSet();
            var files = (await conn.QueryAsync<(long Id, int N)>("select input_invoice_id, count(*)::int from input_invoice_files where company_id = @companyId group by 1", new { companyId }))
                .ToDictionary(x => x.Id, x => x.N);
            return Results.Ok(rows.Select(r =>
            {
                var b = booked[Key(r.SellerTaxCode, r.InvoiceSeries, r.InvoiceNo)].ToList();
                var st = InputInvoices.Status(r.Ignored, r.NetAmount, r.VatAmount, b, pending.Contains(r.SellerTaxCode));
                return new
                {
                    id = r.Id, seller_tax_code = r.SellerTaxCode, seller_name = r.SellerName, partner_id = partners.TryGetValue(r.SellerTaxCode, out var pid) ? pid : (int?)null,
                    invoice_series = r.InvoiceSeries, invoice_no = r.InvoiceNo, invoice_date = r.InvoiceDate, currency = r.Currency,
                    net_amount = r.NetAmount, vat_amount = r.VatAmount, total_amount = r.TotalAmount, source = r.Source, note = r.Note, file_name = r.FileName,
                    files = files.GetValueOrDefault(r.Id), status = st, parked = st is "missing" or "pending" && parked.Contains(Key(r.SellerTaxCode, r.InvoiceSeries, r.InvoiceNo)), booked = b.Select(x => new { voucher_id = x.VoucherId, voucher_type = x.VoucherType, voucher_no = x.VoucherNo, net = x.Net, vat = x.Vat }),
                    booked_net = b.Sum(x => x.Net), booked_vat = b.Sum(x => x.Vat),
                    risk = RiskyTaxpayers.Find(risky, r.SellerTaxCode) is { } h && RiskyTaxpayers.AfterNotice(h, r.InvoiceDate ?? r.CreatedAt.Date) ? h.Label : null,
                };
            }));
        }).RequirePerm(Perm.VoucherView);

        // Chiều ngược: hoá đơn mua / chi phí mua đã ghi sổ có số hoá đơn mà hộp chưa có (thiếu tệp hoá đơn điện tử để lưu, đối chiếu).
        g.MapGet("/missing", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync(MissingSql("""
                v.id as voucher_id, v.voucher_type, v.voucher_no, v.posting_date, v.invoice_series, v.invoice_no, v.invoice_date, p.code as partner_code,
                coalesce(v.partner_name, p.name) as partner_name, p.tax_code, v.total_amount_vnd
                """), new { companyId = ctx.CompanyId(), from = from.Date, to = to.Date }));
        }).RequirePerm(Perm.VoucherView);

        // Bản PDF đi cùng hoá đơn (agent lấy từ hộp thư).
        g.MapGet("/{id:long}/files", async (HttpContext ctx, Db db, long id) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("select id, file_name as name, size_bytes as size from input_invoice_files where input_invoice_id = @id and company_id = @companyId order by id",
                new { id, companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/files/{fileId:long}", async (HttpContext ctx, Db db, long fileId) =>
        {
            await using var conn = await db.OpenAsync();
            var f = await conn.QuerySingleOrDefaultAsync<(string Name, string Type, byte[] Content)?>(
                "select file_name, content_type, content from input_invoice_files where id = @fileId and company_id = @companyId", new { fileId, companyId = ctx.CompanyId() })
                ?? throw new ErpException("Không tìm thấy tệp.", 404);
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.File(f.Content, f.Type, f.Name);
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/{id:long}/ignore", async (HttpContext ctx, Db db, long id, InputInvoiceIgnoreInput i) =>
        {
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("update input_invoices set ignored = @Ignored, note = coalesce(@note, note) where id = @id and company_id = @companyId",
                new { id, i.Ignored, note = Cut(i.Note, 500), companyId = ctx.CompanyId() });
            if (n == 0) throw new ErpException("Không tìm thấy hoá đơn.", 404);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), i.Ignored ? "ignore" : "restore", "input_invoices", id, i.Note);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/{id:long}", async (HttpContext ctx, Db db, long id) =>
        {
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("delete from input_invoices where id = @id and company_id = @companyId", new { id, companyId = ctx.CompanyId() });
            if (n == 0) throw new ErpException("Không tìm thấy hoá đơn.", 404);
            await Audit.WriteAsync(conn, null, ctx.CompanyId(), ctx.UserId(), "delete", "input_invoices", id, null);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapGet("/{id:long}/xml", async (HttpContext ctx, Db db, long id) =>
        {
            await using var conn = await db.OpenAsync();
            var r = await conn.QuerySingleOrDefaultAsync<(string? Xml, string? FileName, string No)>(
                "select xml, file_name, invoice_no from input_invoices where id = @id and company_id = @companyId", new { id, companyId = ctx.CompanyId() });
            if (r.Xml is null) throw new ErpException("Không có tệp XML của hoá đơn này.", 404);
            return Results.Ok(new { xml = r.Xml, file_name = r.FileName ?? $"hoa-don-{r.No}.xml" });
        }).RequirePerm(Perm.VoucherView);

        // Gợi ý nhận hoá đơn: người bán, ký hiệu / số / ngày, hoá đơn mua chờ hoá đơn có tổng tiền hàng khớp; một hoá đơn mua → nhóm thuế theo hoá đơn XML.
        g.MapGet("/{id:long}/receipt", async (HttpContext ctx, Db db, long id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var r = await conn.QuerySingleOrDefaultAsync<Row>("""
                select id as "Id", seller_tax_code as "SellerTaxCode", seller_name as "SellerName", invoice_series as "InvoiceSeries", invoice_no as "InvoiceNo",
                       invoice_date::timestamp as "InvoiceDate", net_amount as "NetAmount", vat_amount as "VatAmount", groups::text as "Groups"
                from input_invoices where id = @id and company_id = @companyId
                """, new { id, companyId }) ?? throw new ErpException("Không tìm thấy hoá đơn.", 404);
            var pid = await conn.ExecuteScalarAsync<int?>("select min(id) from partners where company_id = @companyId and trim(tax_code) = @tax",
                new { companyId, tax = r.SellerTaxCode }) ?? throw new ErpException($"Chưa có nhà cung cấp mã số thuế {r.SellerTaxCode} trong danh mục.");
            var pend = (await conn.QueryAsync<(long Id, decimal Net)>("""
                select v.id, coalesce((select sum(t.net_vnd) from trade_lines t where t.voucher_id = v.id), 0)
                       + coalesce((select sum(c.amount) from trade_costs c where c.voucher_id = v.id and (c.partner_id is null or c.partner_id = v.partner_id)), 0)
                from vouchers v where v.company_id = @companyId and v.partner_id = @pid and v.voucher_type = 'MH' and v.invoice_later and v.invoice_receipt_id is null
                  and v.status = 'posted' order by v.voucher_date, v.voucher_no
                """, new { companyId, pid })).ToList();
            var pick = InputInvoices.PickPurchases(r.NetAmount, pend);
            return Results.Ok(new
            {
                partner_id = pid, invoice_series = r.InvoiceSeries, invoice_no = r.InvoiceNo, invoice_date = r.InvoiceDate, net = r.NetAmount, vat = r.VatAmount,
                purchase_ids = pick, groups = pick.Count == 1 ? JsonSerializer.Deserialize<JsonElement>(r.Groups) : (JsonElement?)null,
                message = pick.Count == 0 ? "Không tìm được hoá đơn mua chờ hoá đơn có tổng tiền hàng bằng hoá đơn — chọn tay." : null,
            });
        }).RequirePerm(Perm.VoucherView);
    }

    private static string? Cut(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length > max ? s.Trim()[..max] : s.Trim();
}
