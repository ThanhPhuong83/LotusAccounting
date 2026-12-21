using System.Text.Json;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Agent Kiểm tra, hạch toán hoá đơn mua (253): xét từng hoá đơn chưa hạch toán trong hộp hoá đơn đầu vào — người mua, chữ ký số, nhà cung cấp rủi ro, hoá đơn thay thế / điều chỉnh, số học, kỳ khoá
/// sổ; ghép mã hàng (bảng ghép mã, mã, tên, cách ghi dịch vụ lần trước), ghép dòng đơn mua. Đủ thông tin thì lập nháp; mức tự ghi sổ chỉ ghi khi đạt mọi điều kiện ở
/// <see cref="InvoicePostRules.WhyNotAuto"/>. Dòng chưa có mã: AI (nếu bật) gợi ý mã hàng hoặc tài khoản chi phí, người duyệt mới dùng.
/// </summary>
public sealed class InvoicePostAgent(Db db, TradeService trade, AttachmentStore store, AgentAi ai, ILoggerFactory logs) : IAgent
{
    public string Code => AgentRules.InvoicePost;
    private const int MaxPerRun = 200, MaxAiPerRun = 20;
    private readonly ILogger log = logs.CreateLogger<InvoicePostAgent>();

    private sealed record Line(int Stt, string Name, string? Unit, decimal Quantity, decimal UnitPrice, decimal Amount, decimal? VatRate, int? ItemId, string? ItemCode, string? ItemName, string? By,
        bool Service, long? OrderLineId = null, string? OrderNo = null)
    {
        /// <summary>1 đơn vị trên hoá đơn bằng bao nhiêu đơn vị kho; null = chưa khai (AskUnit: đơn vị kho cần hỏi).</summary>
        public decimal? Factor { get; init; } = 1;
        public string? AskUnit { get; init; }
        /// <summary>Kho nhận ghi trên dòng đơn mua đã khớp.</summary>
        public int? WarehouseId { get; init; }
        public string? WarehouseCode { get; init; }
        public int? AiItemId { get; init; }
        public string? AiItem { get; init; }
        public string? AiNew { get; init; }
        public string? AiAccount { get; init; }
        public string? AiReason { get; init; }
    }

    private sealed record InvoiceRow(long Id, string Xml, decimal Net, decimal Vat, decimal Total, string Tax, string Seller, string Series, string No, DateTime? Date);

    public void CheckConfig(AgentSetting s)
    {
        InvoicePostRules.Config c;
        try { c = s.ConfigAs<InvoicePostRules.Config>(); }
        catch (JsonException) { throw new ErpException("Cấu hình agent không hợp lệ."); }
        if (c.NewSupplier is not ("ask" or "create")) throw new ErpException("Cách xử lý nhà cung cấp mới không hợp lệ.");
        if (c.MaxAmount is < 0 or > 1_000_000_000_000m) throw new ErpException("Mức tiền tự ghi sổ không hợp lệ.");
        if (c.MinHistory is < 1 or > 100) throw new ErpException("Số hoá đơn đã ghi sổ của người bán từ 1 đến 100.");
    }

    // ---------------- Dữ liệu dùng chung cho một lượt ----------------
    private sealed class Lookup(NpgsqlConnection conn, int companyId)
    {
        public string? CompanyTax;
        public List<RiskyEntry> Risky = [];
        public HashSet<(int Y, int M)> Locked = [];
        public List<(int Id, bool Active)> Warehouses = [];
        public Dictionary<int, (string Code, string Name, string Type, bool Tracked)> Items = [];
        public PurchaseXmlEndpoints.ParseLookup Parse = new(conn, companyId);
        private readonly Dictionary<string, Dictionary<string, int>> services = [];

        public async Task<Lookup> LoadAsync()
        {
            CompanyTax = await conn.ExecuteScalarAsync<string?>("select nullif(trim(tax_code), '') from companies where id = @companyId", new { companyId });
            Risky = await RiskyTaxpayerEndpoints.ActiveAsync(conn, companyId);
            Locked = (await conn.QueryAsync<(int, int)>("select year::int, month::int from fiscal_periods where company_id = @companyId and is_locked", new { companyId })).ToHashSet();
            Warehouses = (await conn.QueryAsync<(int, bool)>("select id, is_active from warehouses where company_id = @companyId", new { companyId })).ToList();
            Items = (await conn.QueryAsync<(int Id, string Code, string Name, string Type, bool Tracked)>(
                "select id, code, name, item_type, track_lot or track_expiry or track_serial from items where company_id = @companyId and is_active", new { companyId }))
                .ToDictionary(x => x.Id, x => (x.Code, x.Name, x.Type, x.Tracked));
            BaseUnits = (await conn.QueryAsync<(int Id, string? Unit)>("select id, unit from items where company_id = @companyId and is_active", new { companyId })).ToDictionary(x => x.Id, x => x.Unit);
            Units = (await conn.QueryAsync<(int Item, string Unit, decimal Factor)>("select item_id, unit, factor from item_units where company_id = @companyId", new { companyId }))
                .GroupBy(x => x.Item).ToDictionary(g => g.Key, g => g.ToDictionary(x => x.Unit, x => x.Factor));
            return this;
        }

        public Dictionary<int, string?> BaseUnits { get; private set; } = [];
        public Dictionary<int, Dictionary<string, decimal>> Units { get; private set; } = [];

        /// <summary>Dịch vụ đã ghép lần trước của người bán, tên bỏ số / kỳ; một tên ra nhiều mã thì bỏ.</summary>
        public async Task<int?> ServiceAsync(string seller, string name)
        {
            if (!services.TryGetValue(seller, out var map))
                services[seller] = map = (await conn.QueryAsync<(string Name, int Item)>("""
                    select coalesce(m.line_name, m.line_key), m.item_id from purchase_xml_maps m join items i on i.id = m.item_id and i.item_type = 'service' and i.is_active
                    where m.company_id = @companyId and m.seller_tax_code = @seller
                    """, new { companyId, seller })).GroupBy(x => InvoicePostRules.ServiceKey(x.Name)).Where(g => g.Key.Length >= 4 && g.Select(x => x.Item).Distinct().Count() == 1)
                    .ToDictionary(g => g.Key, g => g.First().Item);
            return map.TryGetValue(InvoicePostRules.ServiceKey(name), out var id) ? id : null;
        }
    }

    private static string Key(long id) => $"inv:{id}";

    public async Task<AgentOutcome> RunAsync(AgentContext c)
    {
        var cfg = c.Setting.ConfigAs<InvoicePostRules.Config>();
        var today = TodoDigest.VnNow(DateTime.UtcNow).Date;
        var since = cfg.Since?.Date ?? new DateTime(today.Year, today.Month, 1);
        await using var conn = await db.OpenAsync(c.Ct);
        var look = await new Lookup(conn, c.CompanyId).LoadAsync();
        if (look.CompanyTax is null) throw new ErpException("Đơn vị chưa khai mã số thuế — không kiểm được hoá đơn có phải của đơn vị không.");
        await CloseHandledAsync(conn, c.CompanyId);
        // Việc đang mở có thể của hoá đơn trước khoảng quét (sang tháng mới, người dùng đổi ngày): vẫn xét, không coi là đã xử lý.
        var openItems = (await conn.QueryAsync<(string Key, DateTime At, DateTime? Date)>("""
            select a.item_key, a.updated_at::timestamp, coalesce(i.invoice_date, i.created_at::date)::timestamp
            from agent_items a left join input_invoices i on i.company_id = a.company_id and 'inv:' || i.id = a.item_key
            where a.company_id = @CompanyId and a.agent = @Code and a.status = 'open' and a.kind <> 'review'
            """, new { c.CompanyId, Code })).ToDictionary(x => x.Key);
        var from = openItems.Values.Select(x => x.Date ?? since).Append(since).Min();
        var state = await InputInvoiceEndpoints.StatesAsync(conn, c.CompanyId, from, today);
        // Hoá đơn đã được xử lý ở màn khác, bị bỏ qua hoặc xoá khỏi hộp: đóng việc.
        var alive = state.Where(x => x.Status is "missing" or "pending" or "diff" or "dup").Select(x => Key(x.Id)).ToHashSet();
        if (openItems.Keys.Where(k => !alive.Contains(k)).ToArray() is { Length: > 0 } gone) await AgentItems.CloseAsync(conn, null, c.CompanyId, Code, gone, "Hoá đơn đã được xử lý.");
        var skip = (await conn.QueryAsync<string>("select item_key from agent_items where company_id = @CompanyId and agent = @Code and (status <> 'open' or kind = 'review')", new { c.CompanyId, Code })).ToHashSet();

        int found = 0, drafted = 0, posted = 0, errors = 0, aiCalls = 0;
        string? aiNote = null;
        // Pha 1 (giữ conn — Lookup tra dần trên kết nối này): xét từng hoá đơn, gom hoá đơn đủ điều kiện lập. Pha 2 (đã trả conn): lập chứng từ —
        // luồng lập tự mở kết nối, không giữ hai kết nối cùng lúc.
        var toCreate = new List<(InvoiceRow Row, string Label, InvoicePostRules.Checks Chk, string? Why, int? Wh, List<PurchaseXmlLineMap> Lines)>();
        if (cfg.UseAi && await ai.WhyOffAsync(conn, c.CompanyId) is { } off) (cfg.UseAi, aiNote) = (false, off);
        // Hoá đơn chưa xét lần nào trước, rồi tới việc đang chờ lâu chưa xét lại nhất: nhiều việc chờ không chặn hoá đơn mới.
        foreach (var x in state.Where(x => alive.Contains(Key(x.Id)) && !skip.Contains(Key(x.Id)) && (x.Date is null || x.Date >= since || openItems.ContainsKey(Key(x.Id))))
                     .OrderBy(x => openItems.TryGetValue(Key(x.Id), out var o) ? o.At : DateTime.MinValue).ThenBy(x => x.Date))
        {
            c.Ct.ThrowIfCancellationRequested();
            if (found >= MaxPerRun) break;
            try
            {
                var row = await conn.QuerySingleOrDefaultAsync<InvoiceRow>("""
                    select id as "Id", coalesce(xml, '') as "Xml", net_amount as "Net", vat_amount as "Vat", total_amount as "Total", seller_tax_code as "Tax", seller_name as "Seller",
                           invoice_series as "Series", invoice_no as "No", invoice_date::timestamp as "Date" from input_invoices where id = @Id
                    """, new { x.Id });
                if (row is null || row.Xml == "") continue;
                var label = $"HĐ {row.Series}-{row.No}, {row.Seller}";
                if (x.Status is "diff" or "dup")
                {
                    found++;
                    await Put(new("mismatch", Key(row.Id), "high", $"{label}: {(x.Status == "dup" ? "hạch toán trùng" : "chứng từ lệch tiền so với hoá đơn")}", x.Note, row.Total, "purchase/input-invoices"));
                    continue;
                }
                var inv = EInvoiceReader.Parse(row.Xml);
                // Người dùng đã lập nháp, hoặc đã để ở danh sách Chờ mã hàng: để người dùng làm tiếp.
                if (await PurchaseXmlEndpoints.DuplicateAsync(conn, c.CompanyId, inv) is not null || await PurchaseXmlParkedEndpoints.FindAsync(conn, c.CompanyId, inv) is not null)
                {
                    await AgentItems.CloseAsync(conn, null, c.CompanyId, Code, [Key(row.Id)], "Người dùng đã xử lý ở màn khác.");
                    continue;
                }
                found++;
                var chk = Check(look, inv, row.Xml, today);
                if (x.Status == "pending")
                {
                    await Put(new("receipt", Key(row.Id), "warn", $"{label}: có hàng đã về chờ hoá đơn", "Bấm Mở màn, chọn hoá đơn rồi bấm Nhận hoá đơn. " + string.Join(" ", chk.Blocks.Concat(chk.Warnings)), row.Total, "purchase/input-invoices"));
                    continue;
                }
                if (chk.Blocks.Count > 0)
                {
                    await Put(new("blocked", Key(row.Id), "high", $"{label}: chưa được hạch toán", string.Join(" ", chk.Blocks.Concat(chk.Warnings)), row.Total, "purchase/input-invoices"));
                    continue;
                }
                var lines = await LinesAsync(conn, look, c.CompanyId, inv);
                var missing = lines.Where(l => l.ItemId is null).ToList();
                var partner = await PartnerAsync(conn, c.CompanyId, inv.SellerTaxCode!);
                var goods = lines.Any(l => l.ItemId is not null && !l.Service);
                var wh = WarehouseOf(look, cfg);
                var tracked = lines.Any(l => l.ItemId is int id && look.Items.GetValueOrDefault(id).Tracked);
                if (missing.Count > 0 && cfg.UseAi && aiCalls < MaxAiPerRun)
                {
                    var (done, called, note) = await SuggestAsync(conn, c, look, inv, lines, Key(row.Id));
                    lines = done;
                    if (called) aiCalls++;
                    aiNote ??= note;
                }
                var needs = new List<string>();
                if (missing.Count > 0) needs.Add($"{missing.Count} dòng chưa có mã hàng.");
                needs.AddRange(lines.Where(l => l.AskUnit is not null).Select(l => InvoicePostRules.UnitText(l.Stt, l.Unit!, l.AskUnit)));
                if (partner is null && cfg.NewSupplier == "ask") needs.Add("Nhà cung cấp mới, khi lập sẽ thêm vào danh mục.");
                if (wh is null && lines.Any(l => l.ItemId is not null && !l.Service && l.WarehouseId is null)) needs.Add("Chọn kho nhập.");
                if (tracked) needs.Add("Có mặt hàng theo dõi lô, hạn dùng hoặc serial: lập ở màn Nhập hoá đơn mua từ tệp.");
                var payload = new { invoice_id = row.Id, seller = row.Seller, tax = row.Tax, net = row.Net, vat = row.Vat, total = row.Total, warehouse_id = wh, warnings = chk.Warnings, lines, new_supplier = partner is null, ai_key = AiKey(missing) };
                if (needs.Count > 0 || c.Setting.Mode == AgentRules.Suggest)
                {
                    await Put(new(tracked ? "manual" : "post", Key(row.Id), needs.Count > 0 || chk.Warnings.Count > 0 ? "warn" : "info", $"{label}: {(needs.Count > 0 ? "cần bổ sung" : "đủ thông tin để lập")}",
                        string.Join(" ", needs.Concat(chk.Warnings)), row.Total, tracked ? "purchase/input-invoices" : null, payload));
                    continue;
                }

                var why = c.Setting.Mode == AgentRules.Auto
                    ? InvoicePostRules.WhyNotAuto(cfg, Math.Max(row.Total, InvoicePostRules.BookedTotal(inv)), chk.Warnings.Count, partner is null, partner?.Posted ?? 0, goods, lines.Where(l => !l.Service).All(l => l.OrderLineId is not null),
                        lines.All(l => l.By is not "name"))
                    : "";
                toCreate.Add((row, label, chk, why, wh, lines.Select(l => new PurchaseXmlLineMap(l.Stt, l.ItemId, null, null, OrderLineId: l.OrderLineId)).ToList()));
            }
            catch (ErpException e)
            {
                errors++;
                await Blocked(conn, x.Id, x.Series, x.No, e.Message);
            }
            catch (PostgresException e)
            {
                errors++;
                log.LogWarning(e, "Agent hạch toán: hoá đơn {Id} lỗi", x.Id);
                await Blocked(conn, x.Id, x.Series, x.No, e.SqlState == "ER001" ? e.MessageText : "Lỗi khi lưu chứng từ.");
            }

            Task<bool> Put(AgentItem i) => AgentItems.PutAsync(conn, null, c.CompanyId, Code, c.RunId, i);
        }
        await conn.DisposeAsync();

        foreach (var (row, label, chk, why, wh, maps) in toCreate)
        {
            c.Ct.ThrowIfCancellationRequested();
            try
            {
                var r = await CreateAsync(c.CompanyId, c.RunAs, row, why is null, wh, maps);
                await using var after = await db.OpenAsync(c.Ct);
                await AgentVouchers.RecordAsync(after, null, c.CompanyId, Code, r.Voucher.VoucherId);
                var notes = string.Join(" ", chk.Warnings.Concat(r.Voucher.Warnings).Distinct());
                if (r.Saved.Posted)
                {
                    posted++;
                    await Done(after, Key(row.Id), $"{label}: đã ghi sổ {r.Voucher.VoucherNo}", notes, row.Total, r.Voucher.VoucherId, "Agent tự ghi sổ vì đủ điều kiện.");
                }
                else
                {
                    drafted++;
                    await AgentItems.PutAsync(after, null, c.CompanyId, Code, c.RunId, new("review", Key(row.Id), notes == "" ? "info" : "warn", $"{label}: đã lập nháp {r.Voucher.VoucherNo}",
                        (string.IsNullOrEmpty(why) ? "" : $"Không tự ghi sổ vì {why}. ") + (r.Saved.Message is { } m ? m + " " : "") + notes, row.Total, null, new { pending = r.Saved.RequestId is not null }, r.Voucher.VoucherId));
                }
            }
            catch (ErpException e)
            {
                errors++;
                await using var again = await db.OpenAsync(c.Ct);
                await Blocked(again, row.Id, row.Series, row.No, e.Message);
            }
            catch (PostgresException e)
            {
                errors++;
                log.LogWarning(e, "Agent hạch toán: hoá đơn {Id} lỗi", row.Id);
                await using var again = await db.OpenAsync(c.Ct);
                await Blocked(again, row.Id, row.Series, row.No, e.SqlState == "ER001" ? e.MessageText : "Lỗi khi lưu chứng từ.");
            }
        }
        await using var end = await db.OpenAsync(c.Ct);
        var waiting = await end.ExecuteScalarAsync<int>("select count(*)::int from agent_items where company_id = @CompanyId and agent = @Code and status = 'open'", new { c.CompanyId, Code });
        var msg = found == 0 ? "Không có hoá đơn mới cần hạch toán." : $"Xét {found} hoá đơn: lập nháp {drafted}{(c.Setting.Mode == AgentRules.Auto ? $", tự ghi sổ {posted}" : "")}{(errors > 0 ? $", lỗi {errors}" : "")}.";
        return new(found, drafted + posted, waiting, errors, msg + (aiNote is null ? "" : $" Không dùng được AI: {aiNote}"));

        Task<bool> Blocked(NpgsqlConnection cn, long id, string? series, string? no, string message)
            => AgentItems.PutAsync(cn, null, c.CompanyId, Code, c.RunId, new("blocked", Key(id), "warn", $"HĐ {series}-{no}: chưa lập được", message, null, "purchase/input-invoices"));

        Task Done(NpgsqlConnection cn, string key, string title, string detail, decimal amount, long voucher, string result) => cn.ExecuteAsync("""
            insert into agent_items(company_id, agent, run_id, kind, item_key, level, title, detail, amount, status, result, voucher_id, decided_at)
            values (@CompanyId, @Code, @RunId, 'posted', @key, 'info', @title, @detail, @amount, 'done', @result, @voucher, now())
            on conflict (company_id, agent, item_key) do update set run_id = excluded.run_id, kind = 'posted', title = excluded.title, detail = excluded.detail, amount = excluded.amount, status = 'done',
                result = excluded.result, voucher_id = excluded.voucher_id, decided_at = now(), updated_at = now()
            """, new { c.CompanyId, Code, c.RunId, key, title = AgentRules.Cut(title, 500), detail, amount, voucher, result });
    }

    /// <summary>Nháp agent lập: người dùng đã ghi sổ thì đóng việc; đã xoá nháp thì coi như bỏ qua, không lập lại.</summary>
    private async Task CloseHandledAsync(NpgsqlConnection conn, int companyId) => await conn.ExecuteAsync("""
        update agent_items i set status = 'done', result = 'Đã ghi sổ.', decided_at = now(), updated_at = now() from vouchers v
        where i.company_id = @companyId and i.agent = @Code and i.kind = 'review' and i.status = 'open' and v.id = i.voucher_id and v.status = 'posted';
        update agent_items set status = 'dismissed', result = 'Nháp đã bị xoá.', decided_at = now(), updated_at = now()
        where company_id = @companyId and agent = @Code and kind = 'review' and status = 'open' and voucher_id is null;
        """, new { companyId, Code });

    private static InvoicePostRules.Checks Check(Lookup look, EInvoiceReader.Invoice inv, string xml, DateTime today)
    {
        var risk = RiskyTaxpayers.Find(look.Risky, inv.SellerTaxCode) is { } h && RiskyTaxpayers.AfterNotice(h, inv.Date ?? today) ? h.Label : null;
        return InvoicePostRules.Check(inv, xml, InvoiceSignature.Check(xml, inv.SellerTaxCode), look.CompanyTax, risk, inv.Date is { } d && look.Locked.Contains((d.Year, d.Month)), today);
    }

    private static int? WarehouseOf(Lookup look, InvoicePostRules.Config cfg)
        => cfg.WarehouseId is int w && look.Warehouses.Any(x => x.Id == w && x.Active) ? w : look.Warehouses.Where(x => x.Active).ToList() is [var only] ? only.Id : null;

    private static async Task<(int Id, int Posted)?> PartnerAsync(NpgsqlConnection conn, int companyId, string tax)
        => await conn.QuerySingleOrDefaultAsync<(int, int)?>("""
            select p.id, (select count(*)::int from vouchers v where v.company_id = p.company_id and v.partner_id = p.id and v.voucher_type = 'MH' and v.status = 'posted')
            from partners p where p.company_id = @companyId and trim(p.tax_code) = @tax order by p.is_supplier desc, p.id limit 1
            """, new { companyId, tax = tax.Trim() });

    private async Task<List<Line>> LinesAsync(NpgsqlConnection conn, Lookup look, int companyId, EInvoiceReader.Invoice inv)
    {
        var lines = new List<Line>();
        foreach (var l in inv.Lines)
        {
            var (hit, by) = await look.Parse.ResolveAsync(inv.SellerTaxCode, null, l.Code, l.Name);
            var id = hit?.Id;
            if (id is null && await look.ServiceAsync(inv.SellerTaxCode!.Trim(), l.Name) is int s) (id, by) = (s, "history");
            var it = id is int k && look.Items.TryGetValue(k, out var f) ? f : default;
            var stock = it.Code is not null && it.Type != "service";
            var factor = stock ? InvoicePostRules.UnitOf(l.Unit, look.BaseUnits.GetValueOrDefault(id!.Value), look.Units.GetValueOrDefault(id.Value)).Factor : 1;
            lines.Add(new(l.Stt, l.Name, l.Unit, l.Quantity, l.UnitPrice, l.Amount, l.VatRate, it.Code is null ? null : id, it.Code, it.Name, it.Code is null ? null : by,
                it.Code is null ? EInvoiceReader.LooksLikeService(l) : it.Type == "service") { Factor = factor, AskUnit = factor is null ? look.BaseUnits.GetValueOrDefault(id!.Value) : null });
        }
        return await OrdersAsync(conn, companyId, inv, lines);
    }

    /// <summary>Ghép dòng đơn mua đang mở của người bán: cùng mặt hàng, cùng loại tiền, đúng một dòng đơn còn đủ số lượng chưa có hoá đơn.</summary>
    private static async Task<List<Line>> OrdersAsync(NpgsqlConnection conn, int companyId, EInvoiceReader.Invoice inv, List<Line> lines)
    {
        var items = lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value).Distinct().ToArray();
        if (items.Length == 0) return lines;
        var open = (await conn.QueryAsync<(long Id, string No, int Item, decimal Left, int? Wh, string? WhCode)>("""
            select ol.id, o.order_no, ol.item_id, ol.quantity - coalesce((select sum(t.quantity - t.returned_qty) from trade_lines t join vouchers v on v.id = t.voucher_id
                                                                          where t.order_line_id = ol.id and v.voucher_type = 'MH'), 0),
                   ol.warehouse_id, (select w.code from warehouses w where w.id = ol.warehouse_id)
            from orders o join order_lines ol on ol.order_id = o.id join partners p on p.id = o.partner_id
            where o.company_id = @companyId and o.kind = 'PO' and o.status = 'open' and trim(p.tax_code) = @tax and trim(o.currency) = @Currency and ol.item_id = any(@items)
            """, new { companyId, tax = inv.SellerTaxCode!.Trim(), inv.Currency, items })).Where(x => x.Left > 0).ToList();
        var used = new Dictionary<long, decimal>();
        return lines.Select(l =>
        {
            // Số lượng trên đơn theo đơn vị kho.
            if (l.ItemId is null || l.Factor is not decimal f || open.Where(o => o.Item == l.ItemId && o.Left - used.GetValueOrDefault(o.Id) >= l.Quantity * f).ToList() is not [var o]) return l;
            used[o.Id] = used.GetValueOrDefault(o.Id) + l.Quantity * f;
            return l with { OrderLineId = o.Id, OrderNo = o.No, WarehouseId = o.Wh, WarehouseCode = o.WhCode };
        }).ToList();
    }

    // ---------------- AI gợi ý cho dòng chưa có mã ----------------
    private const string Prompt = """
        Bạn giúp kế toán Việt Nam (hệ thống tài khoản doanh nghiệp) ghép dòng trên hoá đơn mua với mã mặt hàng có sẵn, hoặc chọn tài khoản chi phí cho dịch vụ.
        Với mỗi dòng trong "lines":
        - Nếu có mặt hàng trong "candidates" của dòng đúng là hàng đó (cùng loại, cùng quy cách, cùng đơn vị tính): trả item_code. Khác quy cách thì không chọn.
        - Nếu là dịch vụ hoặc khoản chi dùng ngay: trả kind "service" và account là một mã trong "accounts" hợp với bản chất khoản chi.
        - Nếu là hàng hoá, vật tư chưa có mã: trả kind "goods".
        - Không chắc: để item_code và account là null.
        Khuôn trả lời: {"lines": [{"stt": số dòng, "item_code": mã hoặc null, "kind": "service" hoặc "goods", "account": mã tài khoản hoặc null, "reason": lý do, tối đa 20 từ}]}
        """;

    private static string AiKey(List<Line> missing) => string.Join("|", missing.Select(l => InvoiceItemMatch.Key(l.Name)));

    private async Task<(List<Line> Lines, bool Called, string? Note)> SuggestAsync(NpgsqlConnection conn, AgentContext c, Lookup look, EInvoiceReader.Invoice inv, List<Line> lines, string key)
    {
        var missing = lines.Where(l => l.ItemId is null).ToList();
        // Lượt trước đã hỏi cùng các dòng này thì dùng lại, không hỏi AI lần nữa.
        var old = await conn.ExecuteScalarAsync<string?>("select payload::text from agent_items where company_id = @CompanyId and agent = @Code and item_key = @key", new { c.CompanyId, Code, key });
        if (old is not null)
        {
            using var d = JsonDocument.Parse(old);
            if (d.RootElement.TryGetProperty("ai_key", out var k) && k.GetString() == AiKey(missing) && d.RootElement.TryGetProperty("lines", out var ls) && ls.EnumerateArray().Any(x => x.TryGetProperty("ai_reason", out var r) && r.ValueKind == JsonValueKind.String))
            {
                var by = ls.EnumerateArray().ToDictionary(x => x.GetProperty("stt").GetInt32());
                return (lines.Select(l => l.ItemId is null && by.TryGetValue(l.Stt, out var o) ? l with
                {
                    AiItemId = Int(o, "ai_item_id") is int i && look.Items.ContainsKey(i) ? i : null, AiItem = Str(o, "ai_item"), AiNew = Str(o, "ai_new"), AiAccount = Str(o, "ai_account"), AiReason = Str(o, "ai_reason"),
                } : l).ToList(), false, null);
            }
        }
        var accounts = (await conn.QueryAsync<(string Code, string Name)>("""
            select a.code, a.name from accounts a where a.company_id = @CompanyId and a.is_active and a.code ~ '^(154|241|242|627|635|641|642|811)'
              and not exists(select 1 from accounts x where x.company_id = a.company_id and x.parent_code = a.code) order by a.code limit 80
            """, new { c.CompanyId })).ToList();
        var words = look.Items.ToDictionary(x => x.Key, x => InvoiceItemMatch.Key(x.Value.Name).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet());
        var data = new
        {
            seller = inv.SellerName, accounts = accounts.Select(a => new { code = a.Code, name = a.Name }),
            lines = missing.Select(l =>
            {
                var w = InvoiceItemMatch.Key(l.Name).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
                return new
                {
                    stt = l.Stt, name = l.Name, unit = l.Unit, quantity = l.Quantity, unit_price = l.UnitPrice,
                    candidates = words.Select(x => (x.Key, Score: x.Value.Count(w.Contains) / (double)Math.Max(1, Math.Max(w.Count, x.Value.Count)))).Where(x => x.Score > 0.2).OrderByDescending(x => x.Score)
                        .ThenBy(x => x.Key).Take(12).Select(x => new { code = look.Items[x.Key].Code, name = look.Items[x.Key].Name }),
                };
            }),
        };
        try
        {
            if (await ai.AskAsync(conn, c.CompanyId, c.RunAs, Prompt, data, c.Ct) is not { } a || !a.Json.TryGetProperty("lines", out var ans) || ans.ValueKind != JsonValueKind.Array)
                return (lines, true, null);
            var byCode = look.Items.GroupBy(x => x.Value.Code, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Key, StringComparer.OrdinalIgnoreCase);
            var got = ans.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object && Int(x, "stt") is not null).GroupBy(x => Int(x, "stt")!.Value).ToDictionary(g => g.Key, g => g.First());
            return (lines.Select(l =>
            {
                if (l.ItemId is not null || !got.TryGetValue(l.Stt, out var o)) return l;
                // Chỉ nhận mã có thật trong danh mục, tài khoản có trong danh sách đã gửi.
                int? item = Str(o, "item_code") is { } code && byCode.TryGetValue(code.Trim(), out var id) ? id : null;
                var account = Str(o, "account") is { } acc && accounts.Any(x => x.Code == acc.Trim()) ? acc.Trim() : null;
                var kind = item is not null ? null : Str(o, "kind") is "service" ? "service" : Str(o, "kind") is "goods" ? "goods" : null;
                return l with
                {
                    AiItemId = item, AiItem = item is int k ? $"{look.Items[k].Code} — {look.Items[k].Name}" : null, AiNew = kind, AiAccount = kind == "service" ? account : null,
                    AiReason = AgentRules.Cut(a.Masker.Unmask(Str(o, "reason") ?? "không nêu lý do"), 200),
                };
            }).ToList(), true, null);
        }
        catch (ErpException e) { return (lines, true, e.Message); }
    }

    private static string? Str(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static int? Int(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;

    // ---------------- Lập chứng từ, duyệt ----------------
    /// <summary>Lập hoá đơn mua kèm tệp XML gốc và bản PDF của hoá đơn trong hộp.</summary>
    private async Task<PurchaseXmlEndpoints.CreateResult> CreateAsync(int companyId, int userId, InvoiceRow row, bool post, int? warehouseId, List<PurchaseXmlLineMap> lines)
    {
        var tokens = new List<Guid>();
        await using (var conn = await db.OpenAsync())
        {
            var files = (await conn.QueryAsync<(string Name, string Type, byte[] Content)>("select file_name, content_type, content from input_invoice_files where input_invoice_id = @Id order by id", new { row.Id })).ToList();
            files.Insert(0, (AttachmentRules.SafeName($"HD-{row.Series}-{row.No}.xml"), "application/xml", System.Text.Encoding.UTF8.GetBytes(row.Xml)));
            foreach (var f in files)
                tokens.Add(await conn.ExecuteScalarAsync<Guid>("""
                    insert into attachment_staging(token, company_id, user_id, file_name, content_type, size_bytes, sha256, content)
                    values (gen_random_uuid(), @companyId, @userId, @Name, @Type, @size, @sha, @Content) returning token
                    """, new { companyId, userId, f.Name, f.Type, size = f.Content.Length, sha = AttachmentRules.Sha256(f.Content), f.Content }));
        }
        try { return await PurchaseXmlEndpoints.CreateAsync(db, trade, store, log, companyId, userId, new(row.Xml, warehouseId, "331", post, null, lines, tokens)); }
        catch
        {
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("delete from attachment_staging where token = any(@t)", new { t = tokens.ToArray() });
            throw;
        }
    }

    /// <param name="Lines">Cách xử lý từng dòng người dùng đã chọn; trống = theo mã agent ghép được.</param>
    private sealed record PostInput(bool Post, int? WarehouseId, List<PurchaseXmlLineMap>? Lines);
    private static readonly JsonSerializerOptions InJson = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public async Task<AgentDecision> ApproveAsync(AgentDecisionContext c)
    {
        if (c.Kind == "review")
        {
            if (!c.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Bạn không có quyền ghi sổ chứng từ.", 403);
            (long Id, string No, string Status) v;
            await using (var conn = await db.OpenAsync())   // trả kết nối trước khi ghi sổ (SetPostedAsync tự mở kết nối)
                v = await conn.QuerySingleOrDefaultAsync<(long Id, string No, string Status)?>(
                    "select v.id, v.voucher_no, v.status from agent_items i join vouchers v on v.id = i.voucher_id where i.id = @ItemId", new { c.ItemId }) ?? throw new ErpException("Nháp không còn.", 404);
            if (v.Status != "posted")
                try { await trade.SetPostedAsync(c.CompanyId, c.UserId, v.Id, true); }
                catch (PostgresException e) when (e.SqlState == "ER001") { throw new ErpException(e.MessageText); }
            return new($"Đã ghi sổ {v.No}.", v.Id);
        }
        if (c.Kind != "post") throw new ErpException("Việc này không lập được tự động — bấm Mở màn để xử lý.");
        var i = c.Input is { ValueKind: JsonValueKind.Object } j ? j.Deserialize<PostInput>(InJson) ?? new(false, null, null) : new(false, null, null);
        if (i.Post && !c.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Bạn không có quyền ghi sổ chứng từ.", 403);
        InvoiceRow row;
        List<Line> lines;
        int? wh;
        await using (var conn = await db.OpenAsync())
        {
            row = await conn.QuerySingleOrDefaultAsync<InvoiceRow>("""
                select id as "Id", coalesce(xml, '') as "Xml", net_amount as "Net", vat_amount as "Vat", total_amount as "Total", seller_tax_code as "Tax", seller_name as "Seller",
                       invoice_series as "Series", invoice_no as "No", invoice_date::timestamp as "Date" from input_invoices where id = @id and company_id = @CompanyId and not ignored
                """, new { id = c.Payload.GetProperty("invoice_id").GetInt64(), c.CompanyId }) ?? throw new ErpException("Hoá đơn không còn trong hộp hoá đơn đầu vào.", 404);
            var look = await new Lookup(conn, c.CompanyId).LoadAsync();
            var inv = EInvoiceReader.Parse(row.Xml);
            // Xét lại tại lúc duyệt: danh sách rủi ro, kỳ khoá sổ có thể đã đổi.
            if (Check(look, inv, row.Xml, TodoDigest.VnNow(DateTime.UtcNow).Date).Blocks is { Count: > 0 } blocks) throw new ErpException(string.Join(" ", blocks));
            lines = await LinesAsync(conn, look, c.CompanyId, inv);
            wh = i.WarehouseId ?? WarehouseOf(look, (await AgentService.SettingAsync(conn, c.CompanyId, Code)).ConfigAs<InvoicePostRules.Config>());
        }
        var chosen = (i.Lines ?? []).GroupBy(l => l.Stt).ToDictionary(g => g.Key, g => g.Last());
        var maps = lines.Select(l => chosen.TryGetValue(l.Stt, out var m) && (m.ItemId is > 0 || m.NewType is not null)
            ? m with { OrderLineId = m.ItemId == l.ItemId ? l.OrderLineId : null } : new PurchaseXmlLineMap(l.Stt, l.ItemId, null, null, OrderLineId: l.OrderLineId)).ToList();
        var r = await CreateAsync(c.CompanyId, c.UserId, row, i.Post, wh, maps);
        // Agent đã đoán mặt hàng mà người duyệt chọn khác: tính là phải sửa.
        await using (var done = await db.OpenAsync())
            await AgentVouchers.RecordAsync(done, null, c.CompanyId, Code, r.Voucher.VoucherId, lines.Zip(maps).Any(x => x.First.ItemId is > 0 && x.Second.ItemId != x.First.ItemId));
        return new($"{(r.Saved.Posted ? "Đã ghi sổ" : "Đã lập nháp")} {r.Voucher.VoucherNo}.{(r.Saved.Message is { } s ? " " + s : "")}{(r.Voucher.Warnings.Count > 0 ? " " + string.Join(" ", r.Voucher.Warnings) : "")}", r.Voucher.VoucherId);
    }
}
