using System.Data;
using System.Text;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="SourceLineId">Lô xuất đã chọn (dòng nhập) của hàng theo dõi lô / tính giá đích danh; cả hai trống = tự chọn lô (hạn dùng sớm trước, rồi nhập trước).</param>
/// <param name="SourceOpeningId">Lô xuất là lô tồn đầu kỳ.</param>
/// <param name="Serials">Serial xuất bán của dòng (mặt hàng theo dõi serial) — ghi sổ cần đủ bằng số lượng.</param>
public sealed record SalesXmlLineMap(int Stt, int? ItemId, bool NewService = false, long? SourceLineId = null, int? SourceOpeningId = null, List<string>? Serials = null,
    int? BinId = null);
/// <param name="CustomerId">Khách hàng khi hoá đơn không có MST người mua (khách lẻ); có MST thì theo MST (chưa có thì tạo).</param>
/// <param name="CreditOverride">Ghi sổ vượt hạn mức nợ (chế độ chặn) — cần quyền credit.override, ghi nhật ký.</param>
public sealed record SalesXmlCreateInput(string Xml, int? CustomerId, int? WarehouseId, string? HeaderAccount, bool Post, List<SalesXmlLineMap>? Lines,
    bool CreditOverride = false);

/// <summary>
/// Nhập hoá đơn bán từ tệp XML hoá đơn điện tử đơn vị đã xuất ngoài phần mềm (trên cổng nhà cung cấp hoá đơn): chỉ hoá đơn có MST người bán = MST đơn vị;
/// khách hàng theo MST người mua (chưa có thì tạo; không MST → khách lẻ chọn sẵn); hàng hoá ghép mặt hàng có sẵn (mã hàng, tên, lần trước), dòng dịch vụ tạo mới
/// được; chặn trùng ký hiệu + số hoá đơn; lập hoá đơn bán (xuất kho, giá vốn) theo số / ngày hoá đơn.
/// </summary>
public static class SalesXmlEndpoints
{
    private sealed record Created(long VoucherId, string VoucherNo, int CustomerId, bool CustomerCreated, int ItemsCreated, List<string> Warnings);

    private static string MapKey(string ownTax) => "S:" + ownTax;   // dùng chung bảng nhớ ghép dòng với hoá đơn mua, khoá riêng cho hoá đơn bán

    private static async Task<(long Id, string No)?> DuplicateAsync(IDbConnection conn, int companyId, EInvoiceReader.Invoice inv, IDbTransaction? tx = null)
    {
        if (string.IsNullOrEmpty(inv.Number)) return null;
        var r = await conn.QuerySingleOrDefaultAsync<(long Id, string No)>("""
            select id, voucher_no from vouchers
            where company_id = @companyId and voucher_type = 'HD' and ltrim(coalesce(invoice_no, ''), '0') = ltrim(@no, '0')
              and upper(coalesce(invoice_series, '')) = upper(coalesce(@series, ''))
            limit 1
            """, new { companyId, no = inv.Number, series = inv.Series ?? "" }, tx);
        return r.Id == 0 ? null : r;
    }

    private static async Task<string> OwnTaxAsync(IDbConnection conn, int companyId, IDbTransaction? tx = null)
        => await conn.ExecuteScalarAsync<string?>("select nullif(trim(tax_code), '') from companies where id = @companyId", new { companyId }, tx)
           ?? throw new ErpException("Đơn vị chưa khai mã số thuế — khai ở Đơn vị trước khi nhập hoá đơn bán từ XML.");

    private static void CheckSeller(EInvoiceReader.Invoice inv, string own)
    {
        if (inv.SellerTaxCode?.Trim() != own)
            throw new ErpException($"Hoá đơn của người bán MST {inv.SellerTaxCode} — không phải hoá đơn do đơn vị (MST {own}) xuất. Hoá đơn mua nhập ở Nhập hoá đơn mua từ tệp XML.");
        if (string.IsNullOrWhiteSpace(inv.Number)) throw new ErpException("Hoá đơn chưa có số (bản nháp?).");
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/sales-xml").RequireAuthorization().CompanyScope();

        // Đọc nhiều tệp: mỗi hoá đơn → khách hàng gợi ý, dòng hàng ghép sẵn, trùng; tệp lỗi báo riêng.
        g.MapPost("/parse", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            var form = await ctx.Request.ReadFormAsync();
            if (form.Files.Count == 0) throw new ErpException("Chưa chọn tệp XML hoá đơn.");
            if (form.Files.Count > 200) throw new ErpException("Tối đa 200 tệp một lần.");
            await using var conn = await db.OpenAsync();
            var own = await OwnTaxAsync(conn, companyId);
            var items = (await conn.QueryAsync<(int Id, string Code, string Name, string Type)>(
                "select id, code, name, item_type from items where company_id = @companyId and is_active", new { companyId })).ToList();
            var byCode = items.GroupBy(x => x.Code.Trim().ToUpperInvariant()).ToDictionary(x => x.Key, x => x.First());
            var byName = items.GroupBy(x => BankRecon.Norm(x.Name)).ToDictionary(x => x.Key, x => x.First());
            var maps = (await conn.QueryAsync<(string Key, int ItemId)>("select line_key, item_id from purchase_xml_maps where company_id = @companyId and seller_tax_code = @k",
                new { companyId, k = MapKey(own) })).ToDictionary(x => x.Key, x => x.ItemId);
            var results = new List<object>();
            foreach (var f in form.Files)
            {
                try
                {
                    if (!f.FileName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) throw new ErpException("Chỉ nhận tệp .xml.");
                    if (f.Length > InvoiceBundle.MaxXmlBytes) throw new ErpException("Tệp XML quá lớn (tối đa 5 MB).");
                    using var ms = new MemoryStream();
                    await f.CopyToAsync(ms);
                    var xml = new UTF8Encoding(false).GetString(ms.ToArray()).TrimStart('﻿');
                    var inv = EInvoiceReader.Parse(xml);
                    CheckSeller(inv, own);
                    var dup = await DuplicateAsync(conn, companyId, inv);
                    var buyerTax = string.IsNullOrWhiteSpace(inv.BuyerTaxCode) ? null : inv.BuyerTaxCode.Trim();
                    var customer = buyerTax is null ? null : await conn.QuerySingleOrDefaultAsync<(int Id, string Code, string Name)?>(
                        "select id, code, name from partners where company_id = @companyId and nullif(trim(tax_code), '') = @buyerTax order by is_customer desc, id limit 1",
                        new { companyId, buyerTax });
                    results.Add(new
                    {
                        file = f.FileName, ok = true, xml,
                        invoice = new { series = inv.Series, number = inv.Number, date = inv.Date, buyer_name = inv.BuyerName, buyer_tax_code = buyerTax, currency = inv.Currency,
                            total_net = inv.TotalNet, total_vat = inv.TotalVat, total_payment = inv.TotalPayment },
                        customer = customer is { } c ? new { id = c.Id, code = c.Code, name = c.Name } : null,
                        duplicate = dup is { } d ? new { voucher_id = d.Id, voucher_no = d.No } : null,
                        warnings = inv.Warnings,
                        lines = inv.Lines.Select(l =>
                        {
                            var key = BankRecon.Norm(l.Name);
                            int? id = maps.TryGetValue(key, out var mid) ? mid : null;
                            var by = id is null ? null : "remembered";
                            if (id is null && l.Code is { } code && byCode.TryGetValue(code.Trim().ToUpperInvariant(), out var c1)) { id = c1.Id; by = "code"; }
                            if (id is null && byName.TryGetValue(key, out var c2)) { id = c2.Id; by = "name"; }
                            return new { stt = l.Stt, code = l.Code, name = l.Name, unit = l.Unit, quantity = l.Quantity, unit_price = l.UnitPrice, discount = l.Discount,
                                amount = l.Amount, vat_rate = l.VatRate, item_id = id, matched_by = by, looks_service = EInvoiceReader.LooksLikeService(l) };
                        }),
                    });
                }
                catch (Exception e) when (e is ErpException or System.Xml.XmlException or FormatException)
                {
                    results.Add(new { file = f.FileName, ok = false, message = e.Message });
                }
            }
            return Results.Ok(new { results });
        }).RequirePerm(Perm.VoucherEdit).DisableAntiforgery().RecordImport("sales-xml", ImportShape.FileResults, fixedApply: false, alwaysStorePreview: true);

        g.MapPost("/create", async (HttpContext ctx, Db db, TradeService trade, ILoggerFactory logs, SalesXmlCreateInput i) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            if (i.Post && !ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Bạn không có quyền ghi sổ chứng từ.", 403);
            var inv = EInvoiceReader.Parse(i.Xml ?? "");
            var header = (i.HeaderAccount ?? "131").Trim();
            if (header is not ("131" or "1111")) throw new ErpException("Thu tiền: công nợ (131) hoặc tiền mặt (1111).");
            var maps = (i.Lines ?? []).ToDictionary(x => x.Stt);
            Created? done = null;
            Task CreditAsync(Npgsql.NpgsqlConnection c, Npgsql.NpgsqlTransaction t, long id)
                => CreditEndpoints.EnforceInvoiceAsync(c, t, companyId, userId, ctx.User.HasPerm(Perm.CreditOverride), i.CreditOverride, id);
            // Ghi sổ ngay mà hoá đơn cần duyệt: quy trình bật tự gửi duyệt thì lưu nháp + gửi duyệt như màn hoá đơn bán; không bật thì báo lỗi, không lập gì.
            var saved = await ApprovalEndpoints.SaveWithAutoSubmitAsync(db, companyId, userId, i.Post, async post => (done = await SaveAsync(post)).VoucherId,
                id => trade.SetPostedAsync(companyId, userId, id, true, CreditAsync), logs.CreateLogger("Approval"));
            var r = done!;
            if (saved.RequestId is not null) r.Warnings.Insert(0, saved.Message!);
            return Results.Ok(new
            {
                voucher_id = r.VoucherId, voucher_no = r.VoucherNo, customer_id = r.CustomerId, customer_created = r.CustomerCreated, items_created = r.ItemsCreated,
                warnings = r.Warnings,
                approval = saved.RequestId is null ? null : new { request_id = saved.RequestId, status = saved.Status, posted = saved.Posted, message = saved.Message },
            });

            async Task<Created> SaveAsync(bool post)
            {
                await using var conn = await db.OpenAsync();
                await using var tx = await conn.BeginTransactionAsync();
                await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('sales-xml:' || @companyId))", new { companyId }, tx);
                var own = await OwnTaxAsync(conn, companyId, tx);
                CheckSeller(inv, own);
                if (await DuplicateAsync(conn, companyId, inv, tx) is { } dup) throw new ErpException($"Hoá đơn này đã nhập: chứng từ {dup.No}.", 409);
                if (i.WarehouseId is int wid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouses where id = @wid and company_id = @companyId)",
                        new { wid, companyId }, tx))
                    throw new ErpException("Kho không thuộc đơn vị.");

                // Khách hàng: có MST người mua → theo MST (chưa có thì tạo, mã = MST); không MST → khách lẻ chọn.
                var buyerTax = string.IsNullOrWhiteSpace(inv.BuyerTaxCode) ? null : inv.BuyerTaxCode.Trim();
                int customerId;
                var created = false;
                if (buyerTax is null)
                {
                    customerId = i.CustomerId ?? throw new ErpException("Hoá đơn không có MST người mua — chọn khách hàng (khách lẻ).");
                    if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where id = @customerId and company_id = @companyId)", new { customerId, companyId }, tx))
                        throw new ErpException("Khách hàng không thuộc đơn vị.");
                }
                else
                {
                    var found = await conn.ExecuteScalarAsync<int?>(
                        "select id from partners where company_id = @companyId and nullif(trim(tax_code), '') = @buyerTax order by is_customer desc, id limit 1", new { companyId, buyerTax }, tx);
                    if (found is int f) { customerId = f; await conn.ExecuteAsync("update partners set is_customer = true where id = @f and not is_customer", new { f }, tx); }
                    else
                    {
                        var code = buyerTax.Length > 30 ? buyerTax[..30] : buyerTax;
                        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where company_id = @companyId and code = @code)", new { companyId, code }, tx))
                            code = $"{code[..Math.Min(code.Length, 22)]}-{DateTime.Now:HHmmss}";
                        var name = string.IsNullOrWhiteSpace(inv.BuyerName) ? buyerTax : inv.BuyerName.Trim();
                        customerId = await conn.ExecuteScalarAsync<int>("""
                            insert into partners(company_id, code, name, tax_code, is_customer) values (@companyId, @code, @name, @buyerTax, true) returning id
                            """, new { companyId, code, name = name.Length > 250 ? name[..250] : name, buyerTax }, tx);
                        created = true;
                    }
                }

                var lines = new List<TradeLineInput>();
                var itemsCreated = 0;
                var split = false;
                var unitNotes = new List<string>();
                var date = inv.Date ?? DateTime.Today;
                // Lô chọn sẵn ở bất kỳ dòng nào được giữ chỗ trước khi tự chia lô cho các dòng còn lại.
                static string LotKey(long? line, int? opening) => $"{line}|{opening}";
                var usedLot = inv.Lines.Where(l => maps.TryGetValue(l.Stt, out var x) && (x.SourceLineId ?? x.SourceOpeningId) is not null)
                    .GroupBy(l => LotKey(maps[l.Stt].SourceLineId, maps[l.Stt].SourceOpeningId)).ToDictionary(x => x.Key, x => x.Sum(l => l.Quantity == 0 ? 1 : l.Quantity));
                foreach (var l in inv.Lines)
                {
                    maps.TryGetValue(l.Stt, out var m);
                    int itemId;
                    bool service;
                    var needsLot = false;
                    string? itemCode = null;
                    if (m?.ItemId is int id)
                    {
                        var t = await conn.QuerySingleOrDefaultAsync<(string Type, string Code, bool NeedsLot)?>("""
                            select item_type, code, item_type <> 'service' and (track_lot or cost_method = 'specific') from items where id = @id and company_id = @companyId
                            """, new { id, companyId }, tx) ?? throw new ErpException($"Dòng {l.Stt}: mặt hàng không thuộc đơn vị.");
                        itemId = id;
                        service = t.Type == "service";
                        (needsLot, itemCode) = (t.NeedsLot, t.Code);
                    }
                    else if (m?.NewService == true)
                    {
                        var code = await TradeEndpoints.NextItemCodeAsync(conn, tx, companyId, "DV");
                        itemId = await conn.ExecuteScalarAsync<int>("""
                            insert into items(company_id, code, name, unit, item_type, vat_rate, sale_price) values (@companyId, @code, @name, @unit, 'service', @vat, @price) returning id
                            """, new { companyId, code, name = l.Name.Length > 300 ? l.Name[..300] : l.Name, unit = string.IsNullOrWhiteSpace(l.Unit) ? "Lần" : l.Unit,
                                vat = l.VatRate, price = l.UnitPrice }, tx);
                        service = true;
                        itemsCreated++;
                    }
                    else throw new ErpException($"Dòng {l.Stt} ({l.Name}): chọn mặt hàng (hàng hoá phải là mặt hàng có sẵn để xuất kho) hoặc tạo dịch vụ mới.");
                    if (!service && i.WarehouseId is null) throw new ErpException($"Dòng {l.Stt} ({l.Name}) là hàng hoá — chọn kho xuất.");
                    if (!service) await BinEndpoints.EnsureFileLineBinAsync(conn, tx, companyId, $"Dòng {l.Stt} ({l.Name})", i.WarehouseId!.Value, m?.BinId);
                    var price = l.Quantity != 0 && Math.Abs(l.Quantity * l.UnitPrice - l.Discount - l.Amount) > 1 ? decimal.Round((l.Amount + l.Discount) / l.Quantity, 2) : l.UnitPrice;
                    var line = new TradeLineInput(itemId, service ? null : i.WarehouseId, null, l.Name, l.Quantity == 0 ? 1 : l.Quantity, l.Quantity == 0 ? l.Amount : price, null,
                        l.Discount == 0 ? null : l.Discount, l.VatRate, null, null, null, m?.SourceLineId, m?.SourceOpeningId, Serials: m?.Serials,
                        BinId: service ? null : m?.BinId);
                    if (!service && m?.ItemId is not null && await PurchaseXmlEndpoints.UnitAsync(conn, tx, companyId, userId, l.Stt, l.Unit, line.Quantity, itemId, null, post, unitNotes) is { } uom)
                    {
                        // Chia theo lô tính bằng đơn vị kho nên đổi số lượng, đơn giá trước; còn lại giữ đơn vị trên hoá đơn.
                        var factor = needsLot && (line.SourceLineId ?? line.SourceOpeningId) is null
                            ? await conn.ExecuteScalarAsync<decimal>("select factor from item_units where item_id = @itemId and unit = @uom", new { itemId, uom }, tx) : 0;
                        line = factor == 0 ? line with { Uom = uom } : line with { Quantity = line.Quantity * factor, UnitPrice = decimal.Round(line.UnitPrice!.Value / factor, 2) };
                    }
                    if (!needsLot || (line.SourceLineId ?? line.SourceOpeningId) is not null) lines.Add(line);
                    else
                    {
                        // Hàng theo lô, không chọn lô: lấy lô còn bán được ở kho xuất (hạn dùng sớm trước, rồi nhập trước), một dòng hoá đơn có thể thành nhiều dòng lô.
                        var lots = await LotStore.SellableAsync(conn, tx, companyId, itemId, date, i.WarehouseId!.Value);
                        var (parts, shortage) = Assembly.AllocateLots(line.Quantity,
                            lots.Select(x => (x.Lot, x.Available - usedLot.GetValueOrDefault(LotKey(x.Lot.SourceLineId, x.Lot.SourceOpeningId)))));
                        if (shortage > 0)
                            throw new ErpException($"Dòng {l.Stt}: {itemCode} xuất theo lô — các lô còn bán được ở kho xuất đến ngày {date:dd'/'MM'/'yyyy} không đủ {line.Quantity:0.###} "
                                                   + $"(thiếu {shortage:0.###}; không tính lô hết hạn, đang thu hồi, chờ kiểm tra chất lượng).");
                        var serials = SerialRules.Distribute(SerialRules.Normalize($"Dòng {l.Stt}", m?.Serials), parts.Select(p => p.Quantity));
                        var left = l.Discount;
                        for (var k = 0; k < parts.Count; k++)
                        {
                            var (lot, q) = parts[k];
                            // Chiết khấu chia theo số lượng, dòng cuối nhận phần còn lại để tổng đúng hoá đơn.
                            var disc = k == parts.Count - 1 ? left : decimal.Round(l.Discount * q / line.Quantity, inv.Currency == "VND" ? 0 : 2);
                            left -= disc;
                            usedLot[LotKey(lot.SourceLineId, lot.SourceOpeningId)] = usedLot.GetValueOrDefault(LotKey(lot.SourceLineId, lot.SourceOpeningId)) + q;
                            lines.Add(line with { Quantity = q, DiscountAmount = disc == 0 ? null : disc, SourceLineId = lot.SourceLineId, SourceOpeningId = lot.SourceOpeningId, Serials = serials[k] });
                        }
                        split |= parts.Count > 1;
                    }
                    await conn.ExecuteAsync("""
                        insert into purchase_xml_maps(company_id, seller_tax_code, line_key, item_id) values (@companyId, @k, @key, @itemId)
                        on conflict (company_id, seller_tax_code, line_key) do update set item_id = excluded.item_id, updated_at = now()
                        """, new { companyId, k = MapKey(own), key = BankRecon.Norm(l.Name) is { Length: > 300 } kk ? kk[..300] : BankRecon.Norm(l.Name), itemId }, tx);
                }
                var desc = $"Bán hàng theo hoá đơn {inv.Series}-{inv.Number}" + (string.IsNullOrWhiteSpace(inv.BuyerName) ? "" : $" - {inv.BuyerName}");
                if (desc.Length > 500) desc = desc[..500];
                var vid = await trade.SaveCheckedInTxAsync(conn, tx, companyId, userId, null, new TradeInput("HD", null, date, date, customerId,
                    buyerTax is null && !string.IsNullOrWhiteSpace(inv.BuyerName) ? inv.BuyerName.Trim() : null, null, null, desc, header,
                    inv.Series, inv.Number, inv.Date, null, null, 0, post, lines, inv.Currency, inv.ExchangeRate),
                    // Đủ kiểm tra như lưu trên màn hoá đơn bán: vị trí kho, tồn lô, serial; ghi sổ ngay thì thêm hạn mức nợ.
                    post ? CreditAsync : null, enforceBins: true);
                // Hoá đơn đã xuất ngoài phần mềm (120): màn hoá đơn điện tử không phát hành lại.
                await conn.ExecuteAsync("update vouchers set invoice_external = true where id = @vid", new { vid }, tx);
                var v = await conn.QuerySingleAsync<(string No, decimal Net, decimal Vat)>("""
                    select v.voucher_no, coalesce(sum(t.amount - t.discount_amount), 0), coalesce(sum(t.vat_amount), 0)
                    from vouchers v left join trade_lines t on t.voucher_id = v.id where v.id = @vid group by v.voucher_no
                    """, new { vid }, tx);
                var warnings = new List<string>(inv.Warnings.Concat(unitNotes));
                // Một dòng hoá đơn chia nhiều lô: làm tròn theo từng lô có thể lệch vài đồng — báo cả khi lệch nhỏ.
                var tolerance = split ? 0 : lines.Count;
                if (Math.Abs(v.Net - inv.TotalNet) > tolerance) warnings.Add($"Tiền hàng trên chứng từ {DebtSettlementEndpoints.Vnd(v.Net)} lệch hoá đơn {DebtSettlementEndpoints.Vnd(inv.TotalNet)}.");
                if (Math.Abs(v.Vat - inv.TotalVat) > tolerance) warnings.Add($"Thuế GTGT trên chứng từ {DebtSettlementEndpoints.Vnd(v.Vat)} lệch hoá đơn {DebtSettlementEndpoints.Vnd(inv.TotalVat)} — sửa dòng thuế nếu cần.");
                await Audit.WriteAsync(conn, tx, companyId, userId, "create", "sales-xml", vid, $"HĐ {inv.Series}-{inv.Number} người mua {buyerTax ?? inv.BuyerName}");
                await tx.CommitAsync();
                return new Created(vid, v.No, customerId, created, itemsCreated, warnings);
            }
        }).RequirePerm(Perm.VoucherEdit).RecordImport("sales-xml", ImportShape.XmlCreate);
    }
}
