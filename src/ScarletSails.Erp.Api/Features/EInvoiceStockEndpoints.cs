using System.Text.Json;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="SeriesId">Ký hiệu mẫu số 6 (chữ N / B theo loại phiếu); trống = ký hiệu đang dùng đầu tiên đúng loại.</param>
public sealed record PrepareStockInput(long VoucherId, int? SeriesId, EInvoiceTransport? Transport);

/// <summary>
/// Phiếu xuất kho điện tử (176) lập từ phiếu chuyển kho (CK) đã ghi sổ: kho nhận là kho hàng gửi bán đại lý (TK 157) → phiếu xuất kho hàng gửi bán đại lý
/// (04/HGĐL, ký hiệu chữ B); còn lại → phiếu xuất kho kiêm vận chuyển nội bộ (03/XKNB, chữ N). Phát hành / làm mới / thay thế dùng chung luồng hoá đơn điện tử.
/// </summary>
public sealed partial class EInvoiceService
{
    internal static readonly JsonSerializerOptions TransportJson = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private sealed record StockHead(string VoucherType, string Status, string VoucherNo, DateTime VoucherDate, string Currency, decimal ExchangeRate,
        string? Description, string CompanyName, string? CompanyTax, string? CompanyAddress, string? CompanyPhone, string? CompanyEmail);
    private sealed record StockLineRow(int LineNo, string? Code, string Name, string? Unit, decimal Quantity, decimal CostAmount, int? FromWh, int? ToWh);
    private sealed record WhRow(int Id, string Name, string? Address, string? Keeper, string? Account, string? PartnerName, string? PartnerTax,
        string? PartnerAddress, string? PartnerContact);

    internal static bool IsStock(string templateCode) => templateCode == EInvoiceStockRules.Template;

    private static async Task<bool> IsStockVoucher(NpgsqlConnection conn, NpgsqlTransaction? tx, long voucherId)
        => await conn.ExecuteScalarAsync<string?>("select voucher_type from vouchers where id = @voucherId", new { voucherId }, tx) == "CK";

    private static async Task<WhRow?> Warehouse(NpgsqlConnection conn, NpgsqlTransaction? tx, int? id)
        => id is null ? null : await conn.QuerySingleOrDefaultAsync<WhRow>("""
            select w.id as "Id", w.name as "Name", w.address as "Address", w.keeper as "Keeper", w.inventory_account as "Account",
                   p.name as "PartnerName", p.tax_code as "PartnerTax", p.address as "PartnerAddress", p.contact_person as "PartnerContact"
            from warehouses w left join partners p on p.id = w.partner_id where w.id = @id
            """, new { id }, tx);

    /// <summary>Kho hàng gửi bán đại lý: kho khai TK hàng gửi đi bán 157 (113).</summary>
    private static bool AgencyWarehouse(WhRow? w) => w?.Account?.StartsWith("157") == true;

    /// <summary>Phiếu chuyển kho: một kho xuất, một kho nhận (một phiếu xuất kho điện tử cho một tuyến vận chuyển).</summary>
    private static async Task<(StockHead H, List<StockLineRow> Lines, WhRow From, WhRow To)> StockSource(NpgsqlConnection conn, NpgsqlTransaction? tx,
        int companyId, long voucherId)
    {
        var h = await conn.QuerySingleOrDefaultAsync<StockHead>("""
            select v.voucher_type as "VoucherType", v.status as "Status", v.voucher_no as "VoucherNo", v.voucher_date::timestamp as "VoucherDate",
                   v.currency as "Currency", v.exchange_rate as "ExchangeRate", v.description as "Description",
                   c.name as "CompanyName", c.tax_code as "CompanyTax", c.address as "CompanyAddress", c.phone as "CompanyPhone", c.email as "CompanyEmail"
            from vouchers v join companies c on c.id = v.company_id where v.id = @voucherId and v.company_id = @companyId
            """, new { voucherId, companyId }, tx) ?? throw new ErpException("Không tìm thấy chứng từ.", 404);
        if (h.VoucherType != "CK") throw new ErpException("Phiếu xuất kho điện tử lập từ phiếu chuyển kho (CK).");
        if (h.Status != "posted") throw new ErpException($"Phiếu chuyển kho {h.VoucherNo} chưa ghi sổ.");
        var lines = (await conn.QueryAsync<StockLineRow>("""
            select tl.line_no as "LineNo", i.code as "Code", coalesce(nullif(tl.description, ''), i.name) as "Name", coalesce(tl.uom, i.unit) as "Unit",
                   coalesce(tl.uom_qty, tl.quantity) as "Quantity", tl.cost_amount as "CostAmount", tl.warehouse_id as "FromWh", tl.to_warehouse_id as "ToWh"
            from trade_lines tl join items i on i.id = tl.item_id where tl.voucher_id = @voucherId order by tl.line_no
            """, new { voucherId }, tx)).ToList();
        if (lines.Count == 0) throw new ErpException($"Phiếu chuyển kho {h.VoucherNo} không có dòng hàng.");
        if (lines.Select(l => (l.FromWh, l.ToWh)).Distinct().Count() > 1)
            throw new ErpException($"Phiếu chuyển kho {h.VoucherNo} có nhiều kho xuất / kho nhận — mỗi phiếu xuất kho điện tử một kho xuất, một kho nhận (tách phiếu chuyển kho).");
        var from = await Warehouse(conn, tx, lines[0].FromWh) ?? throw new ErpException("Phiếu chuyển kho chưa có kho xuất.");
        var to = await Warehouse(conn, tx, lines[0].ToWh) ?? throw new ErpException("Phiếu chuyển kho chưa có kho nhận.");
        return (h, lines, from, to);
    }

    /// <summary>Thông tin vận chuyển điền sẵn từ danh mục kho / đối tượng (đại lý) — người dùng sửa, bổ sung lệnh điều động / hợp đồng, phương tiện.</summary>
    /// <summary>
    /// Lần xuất / trả lại của lệnh điều chuyển giữa nhà máy (270, 288): phiếu chuyển kho đi qua kho đi đường, nhưng hàng đi tới kho của nhà máy nhận (trả lại: về kho xuất).
    /// Lệnh điều chuyển là lệnh điều động nội bộ ghi trên phiếu xuất kho 03/XKNB.
    /// </summary>
    private sealed record TransferRef(string No, DateTime OrderDate, string Kind, int FromWh, int ToWh);

    private static async Task<TransferRef?> TransferOfAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, long voucherId)
        => (await conn.QueryAsync<TransferRef>("""
            select t.transfer_no as "No", t.order_date::timestamp as "OrderDate", m.kind as "Kind", t.from_warehouse_id as "FromWh", t.to_warehouse_id as "ToWh"
            from plant_transfer_moves m join plant_transfers t on t.id = m.transfer_id where m.voucher_id = @voucherId and m.kind in ('ship', 'return')
            """, new { voucherId }, tx)).FirstOrDefault();

    private static EInvoiceTransport DefaultTransport(StockHead h, WhRow from, WhRow to, TransferRef? tr = null)
    {
        var agency = AgencyWarehouse(to);
        return new EInvoiceTransport(tr is null ? null : $"Lệnh điều chuyển {tr.No} ngày {tr.OrderDate:dd'/'MM'/'yyyy}", null, null, null, from.Keeper, null, null, from.Address,
            agency ? to.PartnerName : to.PartnerName ?? h.CompanyName, agency ? to.PartnerTax : to.PartnerName is null ? h.CompanyTax : to.PartnerTax,
            to.Address ?? (agency ? to.PartnerAddress : null), to.Keeper ?? (agency ? to.PartnerContact : null));
    }

    /// <summary>Dựng phiếu xuất kho từ phiếu chuyển kho hiện tại (luôn đọc lại). Kiểm loại phiếu (ký hiệu N / B) khớp kho nhận.</summary>
    private static async Task<EInvoiceStockDoc> LoadStockDoc(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, long voucherId, string templateCode,
        string serial, int? no, DateTime issueDate, EInvoiceTransport transport, EInvoiceRelation? rel)
    {
        var (h, lines, from, to) = await StockSource(conn, tx, companyId, voucherId);
        var tr = await TransferOfAsync(conn, tx, voucherId);
        if (tr is not null && await Warehouse(conn, tx, tr.Kind == "ship" ? tr.ToWh : tr.FromWh) is { } real) to = real;
        if (EInvoiceStockRules.IsStockSerial(serial) && AgencyWarehouse(to) != EInvoiceStockRules.IsAgency(serial))
            throw new ErpException(AgencyWarehouse(to)
                ? $"Kho nhận \"{to.Name}\" là kho hàng gửi bán đại lý (TK 157) — dùng ký hiệu phiếu xuất kho hàng gửi bán đại lý (chữ B, VD: K{issueDate.Year % 100:00}BAA)."
                : $"Kho nhận \"{to.Name}\" không phải kho hàng gửi bán đại lý — dùng ký hiệu phiếu xuất kho kiêm vận chuyển nội bộ (chữ N, VD: K{issueDate.Year % 100:00}NAA).");
        var agency = AgencyWarehouse(to);
        // Đơn giá / thành tiền: giá vốn xuất kho của phiếu chuyển kho (04/HGĐL bắt buộc; 03/XKNB tuỳ chọn ghi).
        var docLines = lines.Select((l, i) => new EInvoiceStockLine(i + 1, l.Code, l.Name, l.Unit, l.Quantity,
            l.Quantity == 0 ? 0 : decimal.Round(l.CostAmount / l.Quantity, 2, MidpointRounding.AwayFromZero), l.CostAmount)).ToList();
        if (agency && docLines.Any(l => l.Amount <= 0))
            throw new ErpException($"Phiếu chuyển kho {h.VoucherNo} chưa có giá vốn xuất kho — phiếu gửi bán đại lý phải ghi đơn giá, thành tiền (tính giá xuất kho trước).");
        var note = (rel is null ? "" : $"Thay thế cho phiếu {rel.Label}. ") + $"Theo phiếu chuyển kho {h.VoucherNo} từ {from.Name} đến {to.Name}" + (tr is null ? "" : $", lệnh điều chuyển {tr.No}");
        return new EInvoiceStockDoc(templateCode, serial, no, issueDate, h.Currency, h.ExchangeRate,
            new EInvoiceParty(h.CompanyName, h.CompanyTax, h.CompanyAddress, h.CompanyPhone, h.CompanyEmail, null), transport, docLines, note,
            rel is null ? null : rel with { Note = rel.Note ?? "Thay thế phiếu xuất kho" });
    }

    /// <summary>Bản "hoá đơn" tương ứng để gửi nhà cung cấp / tính tổng (không thuế, người mua = người nhận hàng).</summary>
    private static EInvoiceDoc Shell(EInvoiceStockDoc d) => new(d.TemplateCode, d.Serial, d.InvoiceNo, d.IssueDate, d.Currency, d.ExchangeRate, "",
        d.Sender, new EInvoiceParty(d.Transport.ReceiverName ?? "", d.Transport.ReceiverTaxCode, d.Transport.ToAddress, null, null, d.Transport.ReceiverContact),
        d.Lines.Select(l => new EInvoiceLine(l.LineNo, l.Code, l.Name, l.Unit, l.Quantity, l.UnitPrice, l.Amount, 0, 0, null, 0)).ToList(), d.Note, d.Related);

    private static void EnsureValid(EInvoiceStockDoc d)
    {
        var errs = EInvoiceStockRules.Validate(d);
        if (errs.Count > 0) throw new ErpException("Phiếu xuất kho chưa hợp lệ:\n• " + string.Join("\n• ", errs));
    }

    private static EInvoiceTransport? ParseTransport(string? json)
        => string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<EInvoiceTransport>(json, TransportJson);

    private static EInvoiceTransport CleanTransport(EInvoiceTransport t)
    {
        static string? C(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        return new EInvoiceTransport(C(t.OrderRef), C(t.ContractNo), t.ContractDate?.Date, C(t.TransportContract), C(t.Shipper), C(t.Carrier), C(t.Vehicle),
            C(t.FromAddress), C(t.ReceiverName), C(t.ReceiverTaxCode), C(t.ToAddress), C(t.ReceiverContact), t.ShowPrice);
    }

    /// <summary>Ký hiệu mẫu 6 đang dùng đúng loại phiếu (N / B) — chọn theo ký hiệu năm hiện tại trước.</summary>
    private static async Task<(string T, string S)> StockSeriesAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, bool agency)
    {
        var letter = agency ? "B" : "N";
        var s = await conn.QueryFirstOrDefaultAsync<(string T, string S)?>("""
            select template_code, serial from einvoice_series
            where company_id = @companyId and is_active and template_code = '6' and substr(serial, 4, 1) = @letter
            order by (substr(serial, 2, 2) = to_char(current_date, 'YY')) desc, id
            limit 1
            """, new { companyId, letter }, tx);
        return s ?? throw new ErpException($"Chưa khai ký hiệu {(agency ? EInvoiceStockRules.AgencyTitle : EInvoiceStockRules.InternalTitle).ToLowerInvariant()} "
                                           + $"(mẫu số 6, chữ {letter} — VD: K{DateTime.Today.Year % 100:00}{letter}AA) ở Hoá đơn › Mẫu số, ký hiệu hoá đơn.");
    }

    /// <summary>Lập (hoặc lập lại) bản nháp phiếu xuất kho điện tử cho phiếu chuyển kho, với thông tin vận chuyển nhập trên hộp lập.</summary>
    public async Task<long> PrepareStockAsync(int companyId, int userId, long voucherId, int? seriesId, EInvoiceTransport? transport)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        if (!await IsStockVoucher(conn, tx, voucherId)) throw new ErpException("Phiếu xuất kho điện tử lập từ phiếu chuyển kho (CK).");
        var t = transport is null ? null : CleanTransport(transport);
        long id;
        if (await Current(conn, tx, voucherId) is { } l)
        {
            if (LiveIssued.Contains(l.Status))
            {
                var pending = await conn.QueryFirstOrDefaultAsync<long?>(
                    "select id from einvoices where kind = 'replace' and status in ('draft', 'error') and related_id = @id order by id desc limit 1", new { id = l.Id }, tx);
                if (pending is not long pid) throw new ErpException("Phiếu chuyển kho này đã phát hành phiếu xuất kho điện tử.", 409);
                var pr = await Load(conn, tx, companyId, pid);
                id = await SaveDraft(conn, tx, companyId, userId, pid, pr.VoucherId, "replace", pr.RelatedId, seriesId: seriesId, transport: t);
            }
            else id = await SaveDraft(conn, tx, companyId, userId, l.Id, l.VoucherId, l.Kind, l.RelatedId, seriesId: seriesId, transport: t);
        }
        else id = await SaveDraft(conn, tx, companyId, userId, null, voucherId, "original", null, seriesId: seriesId, transport: t);
        await tx.CommitAsync();
        return id;
    }

    /// <summary>Thông tin điền sẵn hộp lập phiếu: loại phiếu theo kho nhận, ký hiệu gợi ý, thông tin vận chuyển (đã lưu → giữ, chưa có → từ danh mục).</summary>
    public async Task<object> StockDefaultsAsync(int companyId, long voucherId)
    {
        await using var conn = await db.OpenAsync();
        var (h, lines, from, to) = await StockSource(conn, null, companyId, voucherId);
        // Lệnh điều chuyển giữa nhà máy: kho nhận thật là kho của nhà máy nhận (trả lại: kho xuất ban đầu), không phải kho đi đường.
        var tr = await TransferOfAsync(conn, null, voucherId);
        if (tr is not null && await Warehouse(conn, null, tr.Kind == "ship" ? tr.ToWh : tr.FromWh) is { } real) to = real;
        var agency = AgencyWarehouse(to);
        var saved = await conn.QueryFirstOrDefaultAsync<(long Id, string? Transport, string Serial, string Template)?>("""
            select id, transport::text, serial, template_code from einvoices where voucher_id = @voucherId and transport is not null order by id desc limit 1
            """, new { voucherId });
        var series = (await conn.QueryAsync<(int Id, string Code)>("""
            select id, template_code || serial from einvoice_series
            where company_id = @companyId and is_active and template_code = '6' and substr(serial, 4, 1) = @letter order by serial desc
            """, new { companyId, letter = agency ? "B" : "N" })).Select(x => new { id = x.Id, code = x.Code }).ToList();
        return new
        {
            voucher_no = h.VoucherNo, voucher_date = h.VoucherDate, agency, form = agency ? "04/HGĐL" : "03/XKNB",
            title = agency ? EInvoiceStockRules.AgencyTitle : EInvoiceStockRules.InternalTitle,
            from_warehouse = from.Name, to_warehouse = to.Name, lines = lines.Count, total_cost = lines.Sum(l => l.CostAmount),
            transport = ParseTransport(saved?.Transport) ?? DefaultTransport(h, from, to, tr), series, transfer_no = tr?.No,
        };
    }
}

public static class EInvoiceStockEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/einvoices/stock").RequireAuthorization().CompanyScope();

        // Phiếu chuyển kho trong kỳ kèm phiếu xuất kho điện tử còn hiệu lực (hoặc bản nháp / bị thay thế gần nhất).
        g.MapGet("", async (HttpContext ctx, Db db, DateTime from, DateTime to, string? status) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select v.id as voucher_id, v.voucher_no, v.voucher_date::timestamp as voucher_date, v.status as voucher_status, v.description,
                       fw.name as from_warehouse, tw.name as to_warehouse, coalesce(tw.inventory_account, '') like '157%' as agency,
                       (select sum(cost_amount) from trade_lines where voucher_id = v.id) as total_cost,
                       e.id, coalesce(e.status, 'none') as status, e.template_code, e.serial, e.invoice_no, e.issue_date::timestamp as issue_date,
                       e.lookup_code, e.tax_auth_code, e.provider, e.environment, e.error, e.kind, e.related_id, e.updated_at,
                       (e.status = 'error' and e.transaction_uuid is not null) as pending,
                       case when r.id is not null then r.template_code || r.serial || ' số ' || lpad(r.invoice_no::text, 8, '0') end as related_label,
                       (select x.id from einvoices x where x.kind = 'replace' and x.status in ('draft','error') and x.related_id = e.id order by x.id desc limit 1) as pending_replace_id,
                       e.transport->>'vehicle' as vehicle, coalesce(e.transport->>'receiver_name', '') as receiver
                from vouchers v
                left join lateral (select warehouse_id, to_warehouse_id from trade_lines where voucher_id = v.id order by line_no limit 1) l on true
                left join warehouses fw on fw.id = l.warehouse_id
                left join warehouses tw on tw.id = l.to_warehouse_id
                left join lateral (select * from einvoices x where x.voucher_id = v.id
                                   order by (x.status in ('cancelled','replaced')), (x.kind = 'replace' and x.status in ('draft','error')), x.id desc limit 1) e on true
                left join einvoices r on r.id = e.related_id
                where v.company_id = @companyId and v.voucher_type = 'CK' and v.voucher_date between @from and @to
                  and (@status::text is null or coalesce(e.status, 'none') = @status)
                order by v.voucher_date, v.voucher_no
                """, new { companyId = ctx.CompanyId(), from = from.Date, to = to.Date, status = string.IsNullOrWhiteSpace(status) ? null : status.Trim() }));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/defaults", async (HttpContext ctx, EInvoiceService s, long voucherId)
            => Results.Ok(await s.StockDefaultsAsync(ctx.CompanyId(), voucherId))).RequirePerm(Perm.VoucherView);

        g.MapPost("/prepare", async (HttpContext ctx, EInvoiceService s, PrepareStockInput i)
            => Results.Ok(new { id = await s.PrepareStockAsync(ctx.CompanyId(), ctx.UserId(), i.VoucherId, i.SeriesId, i.Transport) }))
            .RequirePerm(Perm.EInvoiceIssue);
    }
}
