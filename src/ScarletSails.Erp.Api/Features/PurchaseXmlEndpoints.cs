using System.Data;
using System.Text;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record PurchaseXmlLineMap(int Stt, int? ItemId, string? NewType, string? ExpenseAccount);
public sealed record PurchaseXmlCreateInput(string Xml, int? WarehouseId, string? HeaderAccount, bool Post, string? Description, List<PurchaseXmlLineMap>? Lines);

/// <summary>
/// Nhập hoá đơn mua vào từ tệp XML hoá đơn điện tử: đọc thử (nhà cung cấp theo MST, ghép mặt hàng — theo lần ghép trước, mã hàng, tên hàng — báo trùng),
/// lập hoá đơn mua (MH) — tạo nhà cung cấp / mặt hàng mới khi cần, ghi nhớ cách ghép cho lần sau.
/// </summary>
public static class PurchaseXmlEndpoints
{
    private sealed record ItemRow(int Id, string Code, string Name, string ItemType);

    private static async Task<string> ReadXml(IFormFile file)
    {
        if (file.Length > 5_000_000) throw new ErpException("Tệp XML quá lớn (tối đa 5 MB).");
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var bytes = ms.ToArray();
        // XML hoá đơn luôn UTF-8; bỏ BOM nếu có.
        return new UTF8Encoding(false).GetString(bytes).TrimStart('﻿');
    }

    private static async Task<(long Id, string No)?> DuplicateAsync(IDbConnection conn, int companyId, EInvoiceReader.Invoice inv, IDbTransaction? tx = null)
    {
        if (string.IsNullOrEmpty(inv.Number)) return null;
        var r = await conn.QuerySingleOrDefaultAsync<(long Id, string No)>("""
            select v.id, v.voucher_no from vouchers v left join partners p on p.id = v.partner_id
            where v.company_id = @companyId and v.voucher_type = 'MH' and ltrim(coalesce(v.invoice_no, ''), '0') = ltrim(@no, '0')
              and coalesce(v.invoice_series, '') = coalesce(@series, '') and nullif(trim(p.tax_code), '') = @mst
            limit 1
            """, new { companyId, no = inv.Number, series = inv.Series ?? "", mst = inv.SellerTaxCode }, tx);
        return r.Id == 0 ? null : r;
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/purchase-xml").RequireAuthorization().CompanyScope();

        g.MapPost("/parse", async (HttpContext ctx, Db db, IFormFile file) =>
        {
            var companyId = ctx.CompanyId();
            var xml = await ReadXml(file);
            var inv = EInvoiceReader.Parse(xml);
            await using var conn = await db.OpenAsync();
            var companyTax = await conn.ExecuteScalarAsync<string?>("select nullif(trim(tax_code), '') from companies where id = @companyId", new { companyId });
            var partner = inv.SellerTaxCode is null ? null : await conn.QuerySingleOrDefaultAsync<(int Id, string Code, string Name)?>(
                "select id, code, name from partners where company_id = @companyId and nullif(trim(tax_code), '') = @mst order by is_supplier desc, id limit 1",
                new { companyId, mst = inv.SellerTaxCode });
            var dup = await DuplicateAsync(conn, companyId, inv);
            var items = (await conn.QueryAsync<ItemRow>(
                "select id as \"Id\", code as \"Code\", name as \"Name\", item_type as \"ItemType\" from items where company_id = @companyId and is_active", new { companyId })).ToList();
            var maps = inv.SellerTaxCode is null ? [] : (await conn.QueryAsync<(string Key, int ItemId)>(
                "select line_key, item_id from purchase_xml_maps where company_id = @companyId and seller_tax_code = @mst", new { companyId, mst = inv.SellerTaxCode }))
                .ToDictionary(x => x.Key, x => x.ItemId);
            var warnings = new List<string>(inv.Warnings);
            if (companyTax is not null && inv.BuyerTaxCode is not null && inv.BuyerTaxCode != companyTax)
                warnings.Insert(0, $"Mã số thuế người mua trên hoá đơn ({inv.BuyerTaxCode}) khác mã số thuế đơn vị ({companyTax}) — hoá đơn không phải của đơn vị?");
            if (dup is { } dd) warnings.Insert(0, $"Hoá đơn này đã nhập: chứng từ {dd.No}.");
            return Results.Ok(new
            {
                xml,
                invoice = new
                {
                    template_code = inv.TemplateCode, series = inv.Series, number = inv.Number, date = inv.Date, currency = inv.Currency, exchange_rate = inv.ExchangeRate,
                    payment_method = inv.PaymentMethod, seller_name = inv.SellerName, seller_tax_code = inv.SellerTaxCode, seller_address = inv.SellerAddress,
                    buyer_name = inv.BuyerName, buyer_tax_code = inv.BuyerTaxCode, total_net = inv.TotalNet, total_vat = inv.TotalVat, total_payment = inv.TotalPayment,
                    authority_code = inv.AuthorityCode,
                },
                partner = partner is { } p ? new { id = p.Id, code = p.Code, name = p.Name } : null,
                duplicate = dup is { } d2 ? new { voucher_id = d2.Id, voucher_no = d2.No } : null,
                lines = inv.Lines.Select(l =>
                {
                    var key = BankRecon.Norm(l.Name);
                    var hit = maps.TryGetValue(key, out var mid) ? items.FirstOrDefault(i => i.Id == mid)
                        : items.FirstOrDefault(i => l.Code is not null && string.Equals(i.Code, l.Code, StringComparison.OrdinalIgnoreCase))
                          ?? items.FirstOrDefault(i => BankRecon.Norm(i.Name) == key);
                    return new
                    {
                        stt = l.Stt, code = l.Code, name = l.Name, unit = l.Unit, quantity = l.Quantity, unit_price = l.UnitPrice, discount = l.Discount, amount = l.Amount,
                        vat_rate = l.VatRate, rate_label = l.RateLabel, item_id = hit?.Id, item_code = hit?.Code, item_name = hit?.Name,
                        matched_by = hit is null ? null : maps.ContainsKey(key) ? "remembered" : string.Equals(hit.Code, l.Code, StringComparison.OrdinalIgnoreCase) ? "code" : "name",
                        suggest_type = hit?.ItemType == "service" || (hit is null && EInvoiceReader.LooksLikeService(l)) ? "service" : "goods",
                    };
                }),
                warnings,
            });
        }).RequirePerm(Perm.VoucherEdit).DisableAntiforgery();

        g.MapPost("/create", async (HttpContext ctx, Db db, TradeService trade, PurchaseXmlCreateInput i) =>
        {
            var companyId = ctx.CompanyId();
            if (i.Post && !ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Bạn không có quyền ghi sổ chứng từ.", 403);
            var inv = EInvoiceReader.Parse(i.Xml ?? "");
            var header = (i.HeaderAccount ?? "331").Trim();
            if (header is not ("331" or "1111")) throw new ErpException("Thanh toán: công nợ (331) hoặc tiền mặt (1111).");
            var maps = (i.Lines ?? []).ToDictionary(x => x.Stt);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('purchase-xml:' || @companyId))", new { companyId }, tx);
            if (await DuplicateAsync(conn, companyId, inv, tx) is { } dup) throw new ErpException($"Hoá đơn này đã nhập: chứng từ {dup.No}.", 409);
            if (i.WarehouseId is int wid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouses where id = @wid and company_id = @companyId)",
                    new { wid, companyId }, tx))
                throw new ErpException("Kho không thuộc đơn vị.");

            // Nhà cung cấp: theo MST; chưa có thì tạo mới (mã = MST).
            var partnerCreated = false;
            int? partnerId = inv.SellerTaxCode is null ? null : await conn.ExecuteScalarAsync<int?>(
                "select id from partners where company_id = @companyId and nullif(trim(tax_code), '') = @mst order by is_supplier desc, id limit 1",
                new { companyId, mst = inv.SellerTaxCode }, tx);
            if (partnerId is null)
            {
                var code = inv.SellerTaxCode ?? $"NCC{DateTime.Now:yyMMddHHmmss}";
                if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where company_id = @companyId and code = @code)", new { companyId, code }, tx))
                    code = $"{code}-{DateTime.Now:HHmmss}";
                partnerId = await conn.ExecuteScalarAsync<int>("""
                    insert into partners(company_id, code, name, tax_code, address, is_supplier) values (@companyId, @code, @name, @mst, @addr, true) returning id
                    """, new { companyId, code = code.Length > 30 ? code[..30] : code, name = inv.SellerName.Length > 250 ? inv.SellerName[..250] : inv.SellerName,
                        mst = inv.SellerTaxCode, addr = inv.SellerAddress }, tx);
                partnerCreated = true;
            }
            else
                await conn.ExecuteAsync("update partners set is_supplier = true where id = @partnerId and not is_supplier", new { partnerId }, tx);

            var lines = new List<TradeLineInput>();
            var itemsCreated = 0;
            foreach (var l in inv.Lines)
            {
                maps.TryGetValue(l.Stt, out var m);
                int itemId;
                string? lineAccount = null;
                bool service;
                if (m?.ItemId is int id)
                {
                    var t = await conn.QuerySingleOrDefaultAsync<string?>("select item_type from items where id = @id and company_id = @companyId", new { id, companyId }, tx)
                        ?? throw new ErpException($"Dòng {l.Stt}: mặt hàng không thuộc đơn vị.");
                    itemId = id;
                    service = t == "service";
                    if (service && !string.IsNullOrWhiteSpace(m.ExpenseAccount)) lineAccount = m.ExpenseAccount.Trim();
                }
                else
                {
                    service = (m?.NewType ?? (EInvoiceReader.LooksLikeService(l) ? "service" : "goods")) == "service";
                    var expense = service ? (string.IsNullOrWhiteSpace(m?.ExpenseAccount) ? "6427" : m.ExpenseAccount.Trim()) : null;
                    var code = string.IsNullOrWhiteSpace(l.Code) ? null : l.Code.Trim();
                    if (code is null || code.Length > 40 || await conn.ExecuteScalarAsync<bool>("select exists(select 1 from items where company_id = @companyId and code = @code)",
                            new { companyId, code }, tx))
                        code = $"X{await conn.ExecuteScalarAsync<int>("select count(*) + 1 from items where company_id = @companyId", new { companyId }, tx):00000}";
                    itemId = await conn.ExecuteScalarAsync<int>("""
                        insert into items(company_id, code, name, unit, item_type, expense_account, vat_rate, purchase_price)
                        values (@companyId, @code, @name, @unit, @type, @expense, @vat, @price) returning id
                        """, new { companyId, code, name = l.Name.Length > 300 ? l.Name[..300] : l.Name, unit = string.IsNullOrWhiteSpace(l.Unit) ? "Cái" : l.Unit,
                            type = service ? "service" : "goods", expense, vat = l.VatRate, price = l.UnitPrice }, tx);
                    itemsCreated++;
                }
                if (!service && i.WarehouseId is null) throw new ErpException($"Dòng {l.Stt} ({l.Name}) là hàng hoá — chọn kho nhập.");
                // Đơn giá theo hoá đơn; nếu số lượng × đơn giá − chiết khấu lệch thành tiền (làm tròn của người bán) thì lấy đơn giá = (thành tiền + chiết khấu) / số lượng.
                var price = Math.Abs(l.Quantity * l.UnitPrice - l.Discount - l.Amount) > 1 ? decimal.Round((l.Amount + l.Discount) / l.Quantity, 2) : l.UnitPrice;
                lines.Add(new TradeLineInput(itemId, service ? null : i.WarehouseId, null, l.Name, l.Quantity, price, null, l.Discount == 0 ? null : l.Discount,
                    l.VatRate, lineAccount, null, null));
                if (inv.SellerTaxCode is not null)
                    await conn.ExecuteAsync("""
                        insert into purchase_xml_maps(company_id, seller_tax_code, line_key, item_id) values (@companyId, @mst, @key, @itemId)
                        on conflict (company_id, seller_tax_code, line_key) do update set item_id = excluded.item_id, updated_at = now()
                        """, new { companyId, mst = inv.SellerTaxCode, key = BankRecon.Norm(l.Name) is { Length: > 300 } k ? k[..300] : BankRecon.Norm(l.Name), itemId }, tx);
            }
            var date = inv.Date ?? DateTime.Today;
            var desc = string.IsNullOrWhiteSpace(i.Description) ? $"Mua hàng theo hoá đơn {inv.Series}-{inv.Number} của {inv.SellerName}" : i.Description.Trim();
            if (desc.Length > 500) desc = desc[..500];
            var vid = await trade.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), new TradeInput("MH", null, date, date, partnerId, null, null, null, desc, header,
                inv.Series, inv.Number, inv.Date, null, null, 0, i.Post, lines, inv.Currency, inv.ExchangeRate));
            var v = await conn.QuerySingleAsync<(string No, decimal Net, decimal Vat)>("""
                select v.voucher_no, coalesce(sum(t.amount - t.discount_amount), 0), coalesce(sum(t.vat_amount), 0)
                from vouchers v left join trade_lines t on t.voucher_id = v.id where v.id = @vid group by v.voucher_no
                """, new { vid }, tx);
            var warnings = new List<string>(inv.Warnings);
            if (Math.Abs(v.Net - inv.TotalNet) > lines.Count) warnings.Add($"Tiền hàng trên chứng từ {DebtSettlementEndpoints.Vnd(v.Net)} lệch hoá đơn {DebtSettlementEndpoints.Vnd(inv.TotalNet)} — kiểm tra đơn giá.");
            if (Math.Abs(v.Vat - inv.TotalVat) > lines.Count) warnings.Add($"Thuế GTGT trên chứng từ {DebtSettlementEndpoints.Vnd(v.Vat)} lệch hoá đơn {DebtSettlementEndpoints.Vnd(inv.TotalVat)} (làm tròn của người bán) — sửa dòng thuế nếu cần.");
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "purchase-xml", vid, $"HĐ {inv.Series}-{inv.Number} MST {inv.SellerTaxCode}");
            await tx.CommitAsync();
            return Results.Ok(new { voucher_id = vid, voucher_no = v.No, partner_id = partnerId, partner_created = partnerCreated, items_created = itemsCreated, warnings });
        }).RequirePerm(Perm.VoucherEdit);
    }
}
