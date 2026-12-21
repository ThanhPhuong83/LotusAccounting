using System.Data;
using System.Globalization;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record TradeInput(
    string VoucherType,
    string? VoucherNo,
    DateTime VoucherDate,
    DateTime? PostingDate,
    int? PartnerId,
    string? PartnerName,
    string? PartnerAddress,
    string? ContactPerson,
    string? Description,
    string? HeaderAccount,
    string? InvoiceSeries,
    string? InvoiceNo,
    DateTime? InvoiceDate,
    DateTime? DueDate,
    int? OrderId,
    int? AttachmentsCount,
    bool Post,
    List<TradeLineInput> Lines,
    string? Currency = null,
    decimal? ExchangeRate = null,
    string? CostMethod = null,
    List<TradeCostInput>? Costs = null,
    bool CreditOverride = false,
    int? SalespersonId = null,
    bool IsImport = false,
    string? CustomsNo = null,
    DateTime? CustomsDate = null,
    decimal? CustomsRate = null,
    int? ContractId = null,
    int? ProductionOrderId = null,
    bool PriceOnly = false,
    bool InvoiceLater = false,
    bool Delivery = false,
    int? ServiceTicketId = null,
    int? MaintenanceOrderId = null,
    bool Recovery = false,
    string? CustomsType = null,
    bool Redeliver = false,
    bool PromoOverride = false)
{
    /// <summary>Phiếu của lệnh điều chuyển giữa nhà máy (270), chỉ mã nguồn đặt: được dùng kho hàng đi đường.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int? PlantTransferId { get; init; }
}

/// <summary>Chi phí mua (VND) phân bổ vào giá kho: của hoá đơn mua (TK riêng), hoặc chứng từ chi phí mua về sau (có thuế suất).</summary>
/// <param name="InCurrency">Chi phí trên hoá đơn mua ngoại tệ nhập theo loại tiền của hoá đơn (quy đổi theo tỷ giá hoá đơn); false = VND.
/// Chứng từ chi phí mua (CP) ngoại tệ luôn theo nguyên tệ.</param>
public sealed record TradeCostInput(string? Description, string? Account, int? PartnerId, decimal Amount, decimal? VatRate = null, bool InCurrency = false);

/// <param name="ChangedFrom">Có chứng từ kho lưu / sửa / xoá trong lúc đang tính (từ ngày này) — kết quả có thể chưa gồm chúng, cần tính lại.</param>
public sealed record RecalcResult(int Months, int Vouchers, int Items, DateTime? ChangedFrom = null);

/// <summary>
/// Chứng từ mua, bán, kho. Lưu dòng hàng → tính giá vốn → sinh bút toán (voucher_lines)
/// → khi ghi sổ: biến động kho (stock_entries) + sổ cái. Nháp chỉ có dòng hàng và bút toán dự kiến.
/// </summary>
public sealed class TradeService(Db db)
{
    private static readonly VoucherTypeDef Journal = VoucherTypes.Get("PK");

    /// <param name="beforeCommit">Kiểm thêm trong cùng giao dịch trước khi lưu hẳn (vd hạn mức nợ khi ghi sổ hoá đơn bán).</param>
    /// <param name="promoOverride">Người dùng có quyền promo.override đã chọn lưu vượt ngân sách khuyến mại (bên gọi kiểm quyền; không đọc từ input).</param>
    public async Task<long> SaveAsync(int companyId, int userId, long? id, TradeInput input,
        Func<NpgsqlConnection, NpgsqlTransaction, long, Task>? beforeCommit = null, bool enforceBins = false, bool promoOverride = false)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var voucherId = await SaveCheckedInTxAsync(conn, tx, companyId, userId, id, input, beforeCommit, enforceBins, promoOverride);
        await tx.CommitAsync();
        return voucherId;
    }

    /// <summary>Đủ các kiểm tra của <see cref="SaveAsync"/> trong giao dịch của bên gọi (không commit) — trợ lý AI chạy thử sửa hoá đơn rồi huỷ (221).</summary>
    internal async Task<long> SaveCheckedInTxAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, long? id, TradeInput input,
        Func<NpgsqlConnection, NpgsqlTransaction, long, Task>? beforeCommit = null, bool enforceBins = false, bool promoOverride = false)
    {
        if (id is long existing)
        {
            await EnsureNotPeriodEnd(conn, tx, existing);
            await EInvoiceService.EnsureVoucherEditable(conn, tx, existing, forDelete: false);
            await EnsureNotReferenced(conn, tx, existing, "sửa");
        }
        var oldLots = id is long ex ? await LotKeys(conn, tx, ex) : ([], []);
        var oldSerials = id is long ex2 ? await SerialStore.IdsAsync(conn, tx, ex2) : [];
        var voucherId = await SaveCoreAsync(conn, tx, companyId, userId, id, input, enforceBins, promoOverride);
        await EnsureLotBalances(conn, tx, companyId, oldLots, await LotKeys(conn, tx, voucherId));
        await SerialStore.EnsureAsync(conn, tx, companyId, voucherId, oldSerials);
        if (beforeCommit is not null) await beforeCommit(conn, tx, voucherId);
        return voucherId;
    }

    /// <summary>Lập/xoá trong giao dịch có sẵn (giá thành lập phiếu nhập kho thành phẩm).</summary>
    /// <param name="enforceBins">Kho bắt buộc ghi vị trí: chặn dòng thiếu vị trí (nhập Excel — dữ liệu người dùng nhập); chứng từ phần mềm tự lập không chặn.</param>
    internal Task<long> SaveInTxAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, TradeInput input, bool enforceBins = false)
        => SaveCoreAsync(conn, tx, companyId, userId, null, input, enforceBins);

    /// <summary>Phiếu nhập kho thành phẩm do Tính giá thành lập: chỉ chạy lại/huỷ ở màn giá thành.</summary>
    private static async Task EnsureNotPeriodEnd(NpgsqlConnection conn, NpgsqlTransaction tx, long id)
    {
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from period_jobs where voucher2_id = @id or voucher_id = @id)", new { id }, tx))
            throw new ErpException("Phiếu này do Tính giá thành tự lập — hãy chạy lại hoặc huỷ ở màn Tính giá thành.");
        if (await conn.ExecuteScalarAsync<string?>("select order_no from assembly_orders where out_voucher_id = @id or in_voucher_id = @id limit 1", new { id }, tx) is { } ano)
            throw new ErpException($"Phiếu này do lệnh lắp ráp / tháo dỡ {ano} lập — hãy huỷ thực hiện ở màn Lắp ráp, tháo dỡ.");
        // Chiết khấu thương mại theo doanh số (157): chứng từ do quyết toán lập chỉ huỷ bằng huỷ quyết toán.
        if (await conn.ExecuteScalarAsync<string?>("""
                select a.code || ' kỳ ' || to_char(s.period_from, 'DD/MM/YYYY') || ' – ' || to_char(s.period_to, 'DD/MM/YYYY')
                from vouchers v join rebate_settlements s on s.id = v.rebate_settlement_id join rebate_agreements a on a.id = s.agreement_id where v.id = @id
                """, new { id }, tx) is { } rs)
            throw new ErpException($"Chứng từ này do quyết toán chiết khấu thương mại {rs} lập — hãy huỷ quyết toán ở màn Chiết khấu thương mại theo doanh số.");
        // Thưởng trưng bày (312): chứng từ giảm giá trừ trên hoá đơn kế tiếp chỉ huỷ bằng huỷ quyết toán thưởng.
        if (await conn.ExecuteScalarAsync<string?>("""
                select p.code || ' tháng ' || r.month || '/' || r.year from dms_display_rewards r join dms_display_regs g on g.id = r.reg_id
                join dms_display_programs p on p.id = g.program_id where r.voucher_id = @id limit 1
                """, new { id }, tx) is { } dr)
            throw new ErpException($"Chứng từ này do quyết toán thưởng trưng bày {dr} lập — hãy huỷ quyết toán ở màn Chương trình trưng bày.");
        // Quyết toán xe (313): phiếu trả hàng từ xe về kho chỉ bỏ bằng huỷ xác nhận quyết toán.
        if (await conn.ExecuteScalarAsync<string?>("""
                select x.code || ' ngày ' || to_char(s.settle_date, 'DD/MM/YYYY') from dms_van_settlements s join dms_vans x on x.id = s.van_id where s.return_voucher_id = @id limit 1
                """, new { id }, tx) is { } vs)
            throw new ErpException($"Phiếu này do quyết toán xe {vs} lập — hãy huỷ xác nhận ở màn Xe bán hàng.");
        // Quyết toán hỗ trợ nhà phân phối (314): chứng từ giảm giá trừ trên hoá đơn chỉ huỷ bằng huỷ quyết toán.
        if (await conn.ExecuteScalarAsync<string?>("""
                select p.name || ' kỳ ' || to_char(s.period_from, 'DD/MM/YYYY') || ' – ' || to_char(s.period_to, 'DD/MM/YYYY')
                from dms_npp_settlements s join dms_distributors d on d.id = s.distributor_id join partners p on p.id = d.partner_id where s.voucher_id = @id limit 1
                """, new { id }, tx) is { } ns)
            throw new ErpException($"Chứng từ này do quyết toán hỗ trợ nhà phân phối {ns} lập — hãy huỷ quyết toán ở màn Nhà phân phối.");
        // Xác nhận giao hàng (318): chứng từ đã xác nhận giao, phiếu nhập lại phần khách không nhận — huỷ xác nhận / huỷ nhập lại trước.
        if (await conn.QuerySingleOrDefaultAsync<(string No, bool IsReturn)?>("""
                select v.voucher_no, d.return_voucher_id = @id from dms_deliveries d join vouchers v on v.id = d.voucher_id
                where d.return_voucher_id = @id or (d.voucher_id = @id and d.status = 'confirmed') limit 1
                """, new { id }, tx) is { } dv)
            throw new ErpException(dv.IsReturn
                ? $"Phiếu này nhập lại hàng giao không nhận của {dv.No} — hãy huỷ nhập lại ở màn Giao hàng điểm bán."
                : $"Chứng từ {dv.No} đã xác nhận giao hàng — hãy huỷ xác nhận ở màn Giao hàng điểm bán trước.", 409);
        // Kiểm tra chất lượng khi nhập (158): chứng từ do xử lý hàng không đạt lập chỉ huỷ bằng huỷ xử lý.
        await QcStore.EnsureNotDispositionAsync(conn, tx, id);
        await MaintenanceStore.EnsureVoucherFreeAsync(conn, tx, id);
        // Kiểm kê: phiếu thừa / thiếu chỉ bỏ bằng Huỷ xử lý — xoá lẻ thì biên bản "Đã xử lý" mất phiếu mà không lập lại được.
        if (await conn.ExecuteScalarAsync<string?>("select stocktake_no from stocktakes where surplus_voucher_id = @id or shortage_voucher_id = @id limit 1", new { id }, tx) is { } kk)
            throw new ErpException($"Phiếu này do biên bản kiểm kê {kk} lập — hãy Huỷ xử lý ở màn Kiểm kê kho.", 409);
        // Gia công ngoài (161): chứng từ do lệnh gia công lập chỉ sửa / xoá qua màn Gia công ngoài.
        await SubcontractEndpoints.EnsureVoucherFreeAsync(conn, tx, id);
        await PlantTransferEndpoints.EnsureVoucherFreeAsync(conn, tx, id);
        await TollStore.EnsureVoucherFreeAsync(conn, tx, id);
        // Nhập kho thành phẩm theo lần báo hoàn thành (242).
        await CompletionReceipts.EnsureVoucherFreeAsync(conn, tx, id);
    }

    /// <summary>Dựng lại chứng từ hàng hoá trong giao dịch có sẵn (lệnh lắp ráp đổi đơn giá phiếu nhập sau khi tính giá xuất kho).</summary>
    internal static Task RebuildInTxAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, long voucherId, bool post)
        => RebuildAsync(conn, tx, companyId, userId, voucherId, post, null);

    /// <param name="checkSerials">false: người gọi tự kiểm serial sau khi lập lại chứng từ thay thế (chạy lại tính giá thành).</param>
    internal static async Task DeleteInTxAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, long id, bool checkSerials = true)
    {
        await EnsureNotReferenced(conn, tx, id, "huỷ");
        var pairs = await StockPairs(conn, tx, id);
        var lots = await LotKeys(conn, tx, id);
        var serials = await SerialStore.IdsAsync(conn, tx, id);
        var orders = await OrderStatusSync.OrdersOfVoucherAsync(conn, tx, id);
        await conn.ExecuteAsync("delete from vouchers where id = @id and company_id = @companyId", new { id, companyId }, tx);
        await OrderStatusSync.SyncAsync(conn, tx, orders);
        await EnsureNoNegativeStock(conn, tx, companyId, pairs);
        await EnsureLotBalances(conn, tx, companyId, lots);
        if (checkSerials) await SerialStore.EnsureAsync(conn, tx, companyId, null, serials);
    }

    public async Task DeleteAsync(int companyId, int userId, long id)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await DeleteManualInTxAsync(conn, tx, companyId, userId, id);
        await tx.CommitAsync();
    }

    /// <summary>Xoá chứng từ hàng hoá như người dùng bấm Xoá (kỳ chưa khoá, HĐĐT, chứng từ cuối kỳ…), trong giao dịch người gọi mở.</summary>
    internal static async Task DeleteManualInTxAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, long id)
    {
        var h = await LoadHeader(conn, tx, companyId, id);
        await EnsureNotPeriodEnd(conn, tx, id);
        await VoucherService.EnsurePeriodOpen(conn, tx, companyId, h.PostingDate);
        await EInvoiceService.EnsureVoucherEditable(conn, tx, id, forDelete: true);
        await EnsureNotReferenced(conn, tx, id, "xoá");
        var pairs = await StockPairs(conn, tx, id);
        var lots = await LotKeys(conn, tx, id);
        var serials = await SerialStore.IdsAsync(conn, tx, id);
        var orders = await OrderStatusSync.OrdersOfVoucherAsync(conn, tx, id);
        await conn.ExecuteAsync("delete from vouchers where id = @id", new { id }, tx);
        await OrderStatusSync.SyncAsync(conn, tx, orders);
        await EnsureNoNegativeStock(conn, tx, companyId, pairs);
        await EnsureLotBalances(conn, tx, companyId, lots);
        await SerialStore.EnsureAsync(conn, tx, companyId, null, serials);
        await Audit.WriteAsync(conn, tx, companyId, userId, "delete", "voucher", id, $"{h.VoucherType} {h.VoucherNo}");
    }

    public async Task SetPostedAsync(int companyId, int userId, long id, bool post,
        Func<Npgsql.NpgsqlConnection, Npgsql.NpgsqlTransaction, long, Task>? creditCheck = null)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        // Phiếu do lệnh lắp ráp / kiểm kê / gia công lập: ghi sổ cả bộ phiếu của lần thực hiện.
        if (post && await LinkedPosting.PostAsync(conn, tx, companyId, userId, id))
        {
            await tx.CommitAsync();
            return;
        }
        var h = await LoadHeader(conn, tx, companyId, id);
        await EnsureNotPeriodEnd(conn, tx, id);
        await VoucherService.EnsurePeriodOpen(conn, tx, companyId, h.PostingDate);
        if (!post)
        {
            await EInvoiceService.EnsureVoucherEditable(conn, tx, id, forDelete: false);
            await EnsureNotReferenced(conn, tx, id, "bỏ ghi sổ");
        }
        await RebuildAsync(conn, tx, companyId, userId, id, post, null);
        if (post) await InvoiceMatchStore.RefreshAsync(conn, tx, companyId, id);
        // Ghi sổ từ lưới / sau khi tự duyệt: hoá đơn bán vẫn phải qua kiểm hạn mức nợ như khi lưu có ghi sổ.
        if (post && creditCheck is not null) await creditCheck(conn, tx, id);
        await EnsureLotBalances(conn, tx, companyId, await LotKeys(conn, tx, id));
        await SerialStore.EnsureAsync(conn, tx, companyId, id, []);
        await Audit.WriteAsync(conn, tx, companyId, userId, post ? "post" : "unpost", "voucher", id, $"{h.VoucherType} {h.VoucherNo}");
        await tx.CommitAsync();
    }

    /// <summary>
    /// Dòng hàng của chứng từ đang là dòng nguồn của chứng từ khác (hàng trả lại, chi phí mua về sau, xuất đích danh):
    /// không được sửa / xoá / bỏ ghi sổ (sửa sẽ thay dòng hàng, làm mất liên kết).
    /// </summary>
    internal static async Task EnsureNotReferenced(IDbConnection conn, IDbTransaction tx, long voucherId, string action)
    {
        // Kiểm tra chất lượng khi nhập (158): dòng nhập đã kết luận — kết luận / xử lý hàng không đạt dựa trên dòng nhập.
        await QcStore.EnsureReceiptFreeAsync(conn, tx, voucherId, action);
        await LotStore.EnsureReceiptFreeAsync(conn, tx, voucherId);
        // Hoá đơn mua đã nhận hoá đơn (117): thuế, số hoá đơn tính theo số tiền lúc nhận.
        var receipt = await conn.ExecuteScalarAsync<string?>("""
            select coalesce(r.invoice_series || '-', '') || r.invoice_no || ' ngày ' || to_char(r.invoice_date, 'DD/MM/YYYY')
            from vouchers v join invoice_receipts r on r.id = v.invoice_receipt_id where v.id = @voucherId
            """, new { voucherId }, tx);
        if (receipt is not null)
            throw new ErpException($"Không {action} được: hoá đơn mua này đã nhận hoá đơn {receipt} — xoá lần nhận hoá đơn (Mua hàng › Nhận hoá đơn) trước.");
        // Chiết khấu thương mại theo doanh số (157): hoá đơn đã vào bảng kê quyết toán, hoặc có khoản chiết khấu trừ trên hoá đơn này.
        var rebate = await conn.ExecuteScalarAsync<string?>("""
            select a.code || ' kỳ ' || to_char(s.period_from, 'DD/MM/YYYY') || ' – ' || to_char(s.period_to, 'DD/MM/YYYY')
            from rebate_settlements s join rebate_agreements a on a.id = s.agreement_id
            where exists(select 1 from rebate_settlement_lines l where l.settlement_id = s.id and l.voucher_id = @voucherId)
               or exists(select 1 from vouchers r where r.rebate_settlement_id = s.id and r.rebate_invoice_id = @voucherId)
            limit 1
            """, new { voucherId }, tx);
        if (rebate is not null)
            throw new ErpException($"Không {action} được: hoá đơn này thuộc quyết toán chiết khấu thương mại {rebate} (bảng kê / chiết khấu trừ trên hoá đơn) — huỷ quyết toán trước.", 409);
        // Thưởng trưng bày (312) trừ trên hoá đơn này.
        if (await conn.ExecuteScalarAsync<string?>("""
                select p.code || ' tháng ' || r.month || '/' || r.year from dms_display_rewards r join vouchers t on t.id = r.voucher_id
                join dms_display_regs g on g.id = r.reg_id join dms_display_programs p on p.id = g.program_id where t.rebate_invoice_id = @voucherId limit 1
                """, new { voucherId }, tx) is { } disp)
            throw new ErpException($"Không {action} được: hoá đơn này đang được trừ thưởng trưng bày {disp} — huỷ quyết toán thưởng ở màn Chương trình trưng bày trước.", 409);
        // Nhà phân phối (314): hoá đơn đang được trừ hỗ trợ, hoặc nhà phân phối đã xác nhận nhận / trả hàng theo chứng từ này.
        if (await conn.ExecuteScalarAsync<string?>("""
                select to_char(s.period_from, 'DD/MM/YYYY') || ' – ' || to_char(s.period_to, 'DD/MM/YYYY') from dms_npp_settlements s where s.invoice_id = @voucherId and s.status = 'done' limit 1
                """, new { voucherId }, tx) is { } nppSettle)
            throw new ErpException($"Không {action} được: hoá đơn này đang được trừ hỗ trợ nhà phân phối kỳ {nppSettle} — huỷ quyết toán ở màn Nhà phân phối trước.", 409);
        if (await conn.ExecuteScalarAsync<string?>("""
                select to_char(r.received_date, 'DD/MM/YYYY') from dms_npp_receipts r where r.voucher_id = @voucherId limit 1
                """, new { voucherId }, tx) is { } nppRecv)
            throw new ErpException($"Không {action} được: nhà phân phối đã xác nhận nhận / trả hàng theo chứng từ này ngày {nppRecv} — huỷ xác nhận ở cổng nhà phân phối trước.", 409);
        var billed = (await conn.QueryAsync<string>("""
            select distinct v.voucher_no from trade_lines t join trade_lines s on s.id = t.delivery_line_id join vouchers v on v.id = t.voucher_id
            where s.voucher_id = @voucherId and t.voucher_id <> @voucherId order by 1
            """, new { voucherId }, tx)).ToList();
        if (billed.Count > 0)
            throw new ErpException($"Không {action} được: phiếu giao hàng đã lập hoá đơn {string.Join(", ", billed.Take(5))}" +
                                   $"{(billed.Count > 5 ? $" và {billed.Count - 5} hoá đơn khác" : "")} — xoá hoá đơn (hoặc bỏ dòng lập từ phiếu giao) trước.", 409);
        var refs = (await conn.QueryAsync<string>("""
            select distinct v.voucher_no from trade_lines t
            join trade_lines s on s.id = t.source_line_id
            join vouchers v on v.id = t.voucher_id
            where s.voucher_id = @voucherId and t.voucher_id <> @voucherId
            order by 1
            """, new { voucherId }, tx)).ToList();
        if (refs.Count > 0)
            throw new ErpException($"Không {action} được: dòng hàng của chứng từ này đang được dùng ở {string.Join(", ", refs.Take(5))}" +
                                   $"{(refs.Count > 5 ? $" và {refs.Count - 5} chứng từ khác" : "")} (hàng trả lại, chi phí mua về sau hoặc xuất đích danh) — " +
                                   "hãy xoá chứng từ đó hoặc bỏ dòng tham chiếu trước.");
    }

    public async Task<string> PeekNextNumberAsync(int companyId, string type, DateTime date)
    {
        var def = TradeTypes.Get(type);
        await using var conn = await db.OpenAsync();
        var last = await conn.ExecuteScalarAsync<int?>("""
            select last_no from voucher_sequences where company_id = @companyId and voucher_type = @type and period = @period
            """, new { companyId, type = def.Code, period = date.ToString("yyMM") }) ?? 0;
        return VoucherRules.FormatNumber(def.Code, date, last + 1);
    }

    /// <summary>
    /// Tính giá xuất kho bình quân cuối tháng cho từng tháng trong khoảng (lần lượt, tháng sau dùng kết quả tháng trước).
    /// Giá bình quân = (tồn đầu tháng + nhập mua/nhập khác − trả lại hàng mua) / số lượng tương ứng.
    /// Cập nhật giá vốn bán, xuất kho, chuyển kho, hàng bán trả lại đã ghi sổ và dựng lại bút toán.
    /// </summary>
    public async Task<RecalcResult> RecalcCostAsync(int companyId, int userId, DateTime from, DateTime to)
    {
        var first = new DateTime(from.Year, from.Month, 1);
        var last = new DateTime(to.Year, to.Month, 1);
        if (last < first) throw new ErpException("Khoảng tháng không hợp lệ.");
        if ((last.Year - first.Year) * 12 + last.Month - first.Month > 23) throw new ErpException("Mỗi lần tính tối đa 24 tháng.");

        await using var conn = await db.OpenAsync();
        // Một phiên tính mỗi đơn vị: khoá theo phiên kết nối giữ suốt các tháng; MỖI THÁNG MỘT GIAO DỊCH — khoá dòng chứng từ chỉ trong tháng đang tính
        // (sửa chứng từ tháng đã tính xong không phải chờ cả phiên), lỗi giữa chừng giữ kết quả các tháng đã xong. Chứng từ kho lưu trong lúc tính đi
        // đường dòng chờ (077) → dấu "cần tính lại" đúng (kể cả chứng từ của tháng đã tính xong).
        await using var sessionLock = await RecalcLock.AcquireSessionAsync(conn, RecalcLock.Cost, companyId,
            "Đang có người tính giá xuất kho của đơn vị này — chờ tính xong rồi thử lại.");
        var startDate = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId });
        if (first < new DateTime(startDate.Year, startDate.Month, 1)) first = new DateTime(startDate.Year, startDate.Month, 1);

        int months = 0, vouchers = 0;
        var items = new HashSet<int>();
        var perWh = await CostByWarehouse(conn, null, companyId);
        // Tham số không đổi trong phiên tính (cách tính theo kho, tỷ giá ghi sổ, số lẻ loại tiền, mặt hàng) — đọc một lần thay vì mỗi chứng từ.
        var cache = new RecalcCache(perWh, (await SystemExtraEndpoints.SettingsAsync(conn, companyId)).FxRateMode,
            (await conn.QueryAsync<(string Code, int Decimals)>("select trim(code), decimals from currencies")).ToDictionary(x => x.Code, x => x.Decimals),
            await LoadAllItems(conn, null, companyId), await WarehouseAccountsAsync(conn, null, companyId));
        DateTime? changedFrom = null;
        for (var m = first; m <= last; m = m.AddMonths(1))
        {
            var monthEnd = m.AddMonths(1).AddDays(-1);
            await using var tx = await conn.BeginTransactionAsync();
            var seq0 = await conn.ExecuteScalarAsync<long?>("select conc_seq from cost_recalc_state where company_id = @companyId", new { companyId }, tx) ?? 0;
            // Dòng kho ghi lại khi tính giá không đánh dấu "cần tính lại" (trigger 069 bỏ qua trong giao dịch này).
            await conn.ExecuteAsync("select set_config('erp.cost_recalc', 'on', true)", transaction: tx);
            await VoucherService.EnsurePeriodOpen(conn, tx, companyId, m);
            months++;

            // Chi phí mua về sau: tính lại phần vào giá vốn (hàng đã xuất trước chứng từ) — chỉ phụ thuộc số lượng.
            var cps = (await conn.QueryAsync<long>("""
                select id from vouchers
                where company_id = @companyId and status = 'posted' and voucher_type = 'CP'
                  and posting_date between @m::date and @monthEnd::date
                order by posting_date, id
                """, new { companyId, m, monthEnd }, tx)).ToList();
            foreach (var vid in cps)
            {
                await RebuildAsync(conn, tx, companyId, userId, vid, true, null, recalc: true, cache: cache);
                vouchers++;
            }

            // Lắp ráp / tháo dỡ, gia công ngoài (161): giá trị phiếu nhập theo giá xuất vừa tính → tính lại tối đa 3 lượt cho tới khi khớp.
            for (var pass = 0; pass < 3; pass++)
            {
                var avg = perWh ? await MonthlyAverageByWarehouse(conn, tx, companyId, m, monthEnd) : (await conn.QueryAsync<(int ItemId, decimal Qty, decimal Value, decimal Fallback)>("""
                    select i.id,
                           coalesce(o.q, 0) + coalesce(b.q, 0) + coalesce(n.q, 0),
                           coalesce(o.v, 0) + coalesce(b.v, 0) + coalesce(n.v, 0),
                           i.purchase_price
                    from items i
                    left join (select item_id, sum(quantity) q, sum(value) v from item_openings where company_id = @companyId group by item_id) o on o.item_id = i.id
                    left join (select item_id, sum(qty_in - qty_out) q, sum(value_in - value_out) v from stock_entries
                               where company_id = @companyId and posting_date < @m::date group by item_id) b on b.item_id = i.id
                    left join (select item_id, sum(qty_in - qty_out) q, sum(value_in - value_out) v from stock_entries
                               where company_id = @companyId and posting_date between @m::date and @monthEnd::date
                                 and voucher_type in ('MH','NK','TM','CP') and not (voucher_type = 'NK' and exists(select 1 from vouchers dv where dv.id = voucher_id and dv.is_delivery))
                               group by item_id) n on n.item_id = i.id
                    where i.company_id = @companyId and i.item_type <> 'service'
                    """, new { companyId, m, monthEnd }, tx))
                    .ToDictionary(r => (r.ItemId, 0), r => TradeRules.AverageCost(r.Qty, r.Value, r.Fallback));

                var ids = (await conn.QueryAsync<long>("""
                    select id from vouchers
                    where company_id = @companyId and status = 'posted' and (voucher_type in ('HD','TL','XK','CK','TM') or voucher_type = 'NK' and is_delivery)
                      and posting_date between @m::date and @monthEnd::date
                    order by posting_date, id
                    """, new { companyId, m, monthEnd }, tx)).ToList();
                foreach (var vid in ids)
                {
                    var touched = await RebuildAsync(conn, tx, companyId, userId, vid, true, avg, recalc: true, cache: cache);
                    foreach (var i in touched) items.Add(i);
                    if (pass == 0) vouchers++;
                }
                var assemblyChanged = await AssemblyEndpoints.SyncAsync(conn, tx, companyId, userId, m, monthEnd);
                var subcontractChanged = await SubcontractEndpoints.SyncAsync(conn, tx, companyId, userId, m, monthEnd);
                if (!assemblyChanged && !subcontractChanged) break;
            }
            // Trạng thái cho kiểm tra trước khi khoá sổ: tháng vừa tính xong không còn "cần tính lại".
            // Chứng từ kho đổi trong lúc tính tháng này (conc_seq tăng — dòng chờ 077 đã commit; giao dịch đang áp dòng chờ thì "for update" chờ nó
            // xong): dấu không được muộn hơn ngày đổi sớm nhất. Giao dịch commit sau tháng này áp dòng chờ lên trạng thái mới.
            await conn.ExecuteAsync("insert into cost_recalc_state(company_id) values (@companyId) on conflict do nothing", new { companyId }, tx);
            var s = await conn.QuerySingleAsync<(DateTime? Dirty, long Seq, DateTime? ConcFrom)>(
                "select dirty_from::timestamp, conc_seq, conc_from::timestamp from cost_recalc_state where company_id = @companyId for update", new { companyId }, tx);
            var monthChanged = s.Seq != seq0 ? s.ConcFrom : null;
            if (monthChanged is DateTime mc && (changedFrom is null || mc < changedFrom)) changedFrom = mc;
            var next = CloseCheckRules.WithConcurrent(CloseCheckRules.DirtyAfterRecalc(s.Dirty, m, monthEnd), monthChanged);
            await conn.ExecuteAsync("""
                update cost_recalc_state set dirty_from = @next::date, recalc_at = now(), recalc_by = @userId, recalc_to = @monthEnd::date, conc_from = null
                where company_id = @companyId
                """, new { companyId, next, userId, monthEnd }, tx);
            await tx.CommitAsync();
        }
        await Audit.WriteAsync(conn, null, companyId, userId, "recalc-cost", "inventory", null,
            $"{first:MM'/'yyyy}-{last:MM'/'yyyy}: {vouchers} chứng từ"
            + (changedFrom is DateTime cf ? $"; có chứng từ kho đổi trong lúc tính (từ {cf:dd'/'MM'/'yyyy}) — cần tính lại" : ""));
        return new RecalcResult(months, vouchers, items.Count, changedFrom);
    }

    /// <summary>Đơn vị chọn tính giá xuất kho theo từng kho (bình quân / nhập trước xuất trước riêng mỗi kho).</summary>
    internal static Task<bool> CostByWarehouse(IDbConnection conn, IDbTransaction? tx, int companyId)
        => conn.ExecuteScalarAsync<bool>("select cost_by_warehouse from companies where id = @companyId", new { companyId }, tx);

    /// <summary>Bình quân cả tháng theo từng kho (chuyển kho đến tính theo đơn giá kho đi — xem TradeRules.MonthlyAverages).</summary>
    private static async Task<Dictionary<(int Item, int Wh), decimal>> MonthlyAverageByWarehouse(IDbConnection conn, IDbTransaction tx,
        int companyId, DateTime m, DateTime monthEnd)
    {
        var rows = (await conn.QueryAsync<(int ItemId, int Wh, decimal Qty, decimal Value)>("""
            select item_id, warehouse_id, sum(q), sum(v) from (
                select item_id, warehouse_id, quantity as q, value as v from item_openings where company_id = @companyId
                union all
                select item_id, warehouse_id, qty_in - qty_out, value_in - value_out from stock_entries
                where company_id = @companyId and posting_date < @m::date
                union all
                select item_id, warehouse_id, qty_in - qty_out, value_in - value_out from stock_entries
                where company_id = @companyId and posting_date between @m::date and @monthEnd::date and voucher_type in ('MH','NK','TM','CP')
                  and not (voucher_type = 'NK' and exists(select 1 from vouchers dv where dv.id = voucher_id and dv.is_delivery))
            ) x group by item_id, warehouse_id
            """, new { companyId, m, monthEnd }, tx)).ToDictionary(r => (r.ItemId, r.Wh), r => (r.Qty, r.Value));
        var transfers = (await conn.QueryAsync<(int Item, int From, int To, decimal Qty)>("""
            select t.item_id, t.warehouse_id, t.to_warehouse_id, sum(t.quantity)
            from trade_lines t join vouchers v on v.id = t.voucher_id
            where v.company_id = @companyId and v.voucher_type = 'CK' and v.status = 'posted'
              and v.posting_date between @m::date and @monthEnd::date and t.warehouse_id is not null and t.to_warehouse_id is not null
            group by 1, 2, 3
            """, new { companyId, m, monthEnd }, tx)).ToList();
        var fallback = (await conn.QueryAsync<(int Id, decimal Price)>(
            "select id, purchase_price from items where company_id = @companyId", new { companyId }, tx)).ToDictionary(x => x.Id, x => x.Price);
        return TradeRules.MonthlyAverages(rows, transfers, fallback);
    }

    // ------------------------------------------------------------------

    private async Task<long> SaveCoreAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, long? id, TradeInput input,
        bool enforceBins = false, bool promoOverride = false)
    {
        // Đơn của các dòng cũ (sửa chứng từ thay dòng): xét lại trạng thái tự hoàn thành sau khi lưu (303).
        var oldOrders = id is long prev ? await OrderStatusSync.OrdersOfVoucherAsync(conn, tx, prev) : [];
        var def = TradeTypes.Get(input.VoucherType);
        // Ngân sách khuyến mại: khoá chương trình trước khi ghi, kiểm sau khi ghi dòng hoá đơn.
        var promoGate = def.Code == "HD" ? await PromotionBudgetGate.BeginAsync(conn, tx, companyId, (input.Lines ?? []).Select(l => l.PromotionId)) : null;
        // Giảm giá hàng bán (114): hàng bán bị trả lại đánh dấu chỉ giảm giá — không kho, không dòng hoá đơn gốc.
        if (input.PriceOnly && def.Code is not ("TL" or "CP"))
            throw new ErpException("Chỉ chứng từ hàng bán bị trả lại (giảm giá hàng bán) hoặc chi phí mua hàng (giảm giá hàng mua) mới đánh dấu giảm giá được.");
        def = TradeTypes.Effective(def, input.PriceOnly);
        if (input.PriceOnly && def.Code == "TL")
        {
            // Giảm giá lấy từ dòng hoá đơn bán: dòng không giữ liên kết (giảm giá không trả hàng, không tính vào số đã trả lại) — giữ đơn đặt hàng
            // của các hoá đơn gốc (khi chỉ có một đơn) để lãi lỗ theo đơn trừ đúng đơn, không dồn vào "Bán không theo đơn".
            var srcIds = (input.Lines ?? []).Select(l => l.SourceLineId).OfType<long>().Distinct().ToArray();
            if (input.OrderId is null && srcIds.Length > 0)
            {
                var srcOrders = (await conn.QueryAsync<int?>("""
                    select distinct coalesce(ol.order_id, v.order_id) from trade_lines t join vouchers v on v.id = t.voucher_id
                    left join order_lines ol on ol.id = t.order_line_id
                    where t.id = any(@srcIds) and v.company_id = @companyId and v.voucher_type = 'HD'
                    """, new { srcIds, companyId }, tx)).ToList();
                // Đơn khác loại tiền với chứng từ giảm giá thì không gắn (chứng từ theo đơn phải cùng loại tiền).
                if (srcOrders.Count == 1 && srcOrders[0] is int so0 && await conn.ExecuteScalarAsync<string?>(
                        "select currency from orders where id = @so0", new { so0 }, tx) != ((input.Currency ?? "").Trim() is { Length: > 0 } c0 ? c0.ToUpperInvariant() : "VND"))
                    srcOrders.Clear();
                if (srcOrders.Count == 1 && srcOrders[0] is int so) input = input with { OrderId = so };
            }
            input = input with { Lines = (input.Lines ?? []).Select(l => l with { WarehouseId = null, ToWarehouseId = null, SourceLineId = null, SourceOpeningId = null, BinId = null, ToBinId = null }).ToList() };
        }
        // Hàng về trước, hoá đơn về sau (117): hoá đơn mua chưa có hoá đơn — không số hoá đơn, không thuế GTGT (thuế ghi khi nhận hoá đơn).
        var invoiceLater = input.InvoiceLater;
        if (invoiceLater)
        {
            if (def.Code != "MH") throw new ErpException("Chỉ hoá đơn mua hàng mới đánh dấu chưa nhận hoá đơn.");
            if (input.IsImport) throw new ErpException("Hàng nhập khẩu kê khai theo tờ khai hải quan — không đánh dấu chưa nhận hoá đơn.");
            if ((Clean(input.Currency) ?? "VND").ToUpperInvariant() != "VND")
                throw new ErpException("Hàng về chưa có hoá đơn chỉ lập bằng VND (thuế GTGT ghi theo hoá đơn khi nhận).");
            input = input with
            {
                InvoiceSeries = null, InvoiceNo = null, InvoiceDate = null,
                Lines = (input.Lines ?? []).Select(l => l with { VatRate = null }).ToList(),
                // Chi phí của chính người bán nằm trên hoá đơn sẽ nhận: thuế ghi khi nhận hoá đơn.
                Costs = input.Costs?.Select(c => c.PartnerId is null || c.PartnerId == input.PartnerId ? c with { VatRate = null } : c).ToList(),
            };
        }
        // Phiếu giao hàng (141): phiếu xuất kho cho khách hàng, chờ xuất hoá đơn — mặc định ghi Nợ 157.
        if (input.Delivery)
        {
            // NK: nhập lại hàng giao không nhận (318) — từng dòng chỉ ra dòng phiếu giao.
            if (def.Code is not ("XK" or "NK")) throw new ErpException("Chỉ phiếu xuất kho đánh dấu phiếu giao hàng được.");
            await ModuleEndpoints.EnsureOnAsync(conn, companyId, AppModules.Orders, tx);
            if (input.PartnerId is null) throw new ErpException("Phiếu giao hàng phải chọn khách hàng.");
            if (input.ProductionOrderId is not null) throw new ErpException("Phiếu giao hàng không gắn lệnh sản xuất.");
        }
        // Thu hồi phụ phẩm, phế liệu (266): Nợ 152, 155 / Có 154, trừ vào chi phí NVL khi tính giá thành.
        if (input.Recovery && (def.Code != "NK" || !(Clean(input.HeaderAccount) ?? def.HeaderDefault).StartsWith("154", StringComparison.Ordinal)))
            throw new ErpException("Thu hồi phụ phẩm, phế liệu ghi bằng phiếu nhập kho có TK Có 154.");
        if (input.Recovery && (input.Lines ?? []).Any(l => l.CompletionId is not null))
            throw new ErpException("Phiếu nhập thành phẩm hoàn thành không đánh dấu thu hồi phụ phẩm.");
        if (input.Redeliver && (def.Code != "TM" || input.PriceOnly))
            throw new ErpException("Chỉ phiếu trả lại hàng mua (không phải giảm giá) đánh dấu nhà cung cấp giao bù.");
        if ((input.Lines ?? []).Any(l => l.DeliveryLineId is not null) && def.Code != "HD")
            throw new ErpException("Chỉ hoá đơn bán hàng lập từ phiếu giao hàng.");
        var voucherDate = input.VoucherDate.Date;
        var postingDate = (input.PostingDate ?? input.VoucherDate).Date;
        if (input.Lines is null || input.Lines.Count == 0) throw new ErpException("Chứng từ phải có ít nhất một dòng hàng.");
        if (input.Lines.Count > 500) throw new ErpException("Một chứng từ tối đa 500 dòng hàng.");

        var startDate = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId }, tx);
        if (postingDate < startDate)
            throw new ErpException($"Ngày hạch toán trước ngày bắt đầu sử dụng ({startDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}). Hàng tồn trước ngày này nhập ở Tồn kho đầu kỳ.");

        if (id is long existing)
        {
            var old = await LoadHeader(conn, tx, companyId, existing);
            if (old.VoucherType != def.Code) throw new ErpException("Không được đổi loại chứng từ.");
            await VoucherService.EnsurePeriodOpen(conn, tx, companyId, old.PostingDate);
        }
        await VoucherService.EnsurePeriodOpen(conn, tx, companyId, postingDate);

        // Loại tiền: chỉ chứng từ có công nợ (bán, mua, trả lại) mới lập bằng ngoại tệ; giá trị kho luôn VND.
        var currency = Clean(input.Currency)?.ToUpperInvariant() ?? "VND";
        if (currency != "VND" && !TradeTypes.AllowsForeignCurrency(def.Kind))
            throw new ErpException($"{def.Name} chỉ lập bằng VND.");
        var cur = await conn.QuerySingleOrDefaultAsync<(int Decimals, string Kind)?>("select decimals::int, kind from currencies where code = @currency", new { currency }, tx)
            ?? throw new ErpException($"Loại tiền {currency} không có trong danh mục.");
        if (cur.Kind == "gold") throw new ErpException($"{currency} là vàng tiền tệ — chứng từ mua bán, kho không lập bằng vàng.");
        var decimals = cur.Decimals;
        var rate = currency == "VND" ? 1m : input.ExchangeRate ?? 0m;
        if (rate <= 0) throw new ErpException("Chưa nhập tỷ giá.");
        if (decimal.Round(rate, 4) != rate) throw new ErpException("Tỷ giá tối đa 4 số lẻ.");
        // Hàng nhập khẩu (tờ khai hải quan): chỉ hoá đơn mua; tỷ giá tính thuế trống = tỷ giá chứng từ.
        var isImport = input.IsImport;
        if (isImport && def.Kind != TradeKind.Purchase) throw new ErpException("Chỉ hoá đơn mua hàng mới khai hàng nhập khẩu (tờ khai hải quan).");
        var customsRate = isImport ? input.CustomsRate ?? rate : (decimal?)null;
        if (customsRate is decimal cr && (cr <= 0 || decimal.Round(cr, 4) != cr)) throw new ErpException("Tỷ giá tính thuế phải lớn hơn 0, tối đa 4 số lẻ.");
        // Mã loại hình trên tờ khai (290): hoá đơn mua nhập khẩu; hoá đơn bán xuất khẩu, hàng bán bị trả lại (tái nhập), trả lại hàng mua / phiếu xuất (tái xuất) — để lập báo cáo quyết toán hải quan.
        var customsType = Clean(input.CustomsType)?.ToUpperInvariant();
        if (customsType is not null)
        {
            if (!CustomsSettlement.IsCode(customsType)) throw new ErpException("Mã loại hình gồm một chữ cái và hai chữ số, ví dụ E31, E62.");
            if (!(isImport || CustomsSettlement.CustomsVoucherTypes.Contains(def.Code)) || input.PriceOnly)
                throw new ErpException(def.Kind == TradeKind.Purchase ? "Mã loại hình chỉ ghi khi hoá đơn mua là hàng nhập khẩu." : $"{def.Name} không ghi mã loại hình hải quan.");
        }
        var hasCustoms = isImport || customsType is not null;
        var customsNo = hasCustoms ? Clean(input.CustomsNo) : null;
        if (customsNo?.Length > 50) throw new ErpException("Số tờ khai hải quan tối đa 50 ký tự.");
        if (hasCustoms && input.CustomsDate is DateTime cd && cd.Date > voucherDate.AddDays(60))
            throw new ErpException("Ngày tờ khai hải quan cách ngày chứng từ quá xa — kiểm tra lại.");

        // Chi phí mua phân bổ vào giá kho: hoá đơn mua (TK Có riêng từng dòng) hoặc chứng từ chi phí mua về sau
        // (TK Có, đối tượng theo đầu chứng từ; mỗi chi phí có thuế suất riêng).
        var isCostVoucher = def.Kind == TradeKind.PurchaseCost;
        var headerAccountEarly = Clean(input.HeaderAccount) ?? def.HeaderDefault;
        var costs = (input.Costs ?? [])
            .Where(c => c.Amount != 0 || !string.IsNullOrWhiteSpace(c.Account) || isCostVoucher && !string.IsNullOrWhiteSpace(c.Description))
            .Select(c => isCostVoucher ? c with { Account = headerAccountEarly, PartnerId = input.PartnerId } : c).ToList();
        if (costs.Count > 0 && def.Kind is not (TradeKind.Purchase or TradeKind.PurchaseCost))
            throw new ErpException("Chỉ hoá đơn mua hàng, chứng từ chi phí mua hàng có chi phí mua phân bổ vào giá kho.");
        if (isCostVoucher && costs.Count == 0) throw new ErpException("Chưa nhập chi phí mua.");
        if (costs.Count > 50) throw new ErpException("Tối đa 50 dòng chi phí mua.");
        for (var i = 0; i < costs.Count; i++)
        {
            var c = costs[i];
            if (string.IsNullOrWhiteSpace(c.Account)) throw new ErpException($"Chi phí mua dòng {i + 1}: chưa chọn TK Có.");
            // Chứng từ chi phí mua ngoại tệ: số tiền chi phí theo nguyên tệ của chứng từ; chi phí trên hoá đơn mua luôn VND.
            // Hoá đơn mua ngoại tệ: dòng chi phí chọn theo loại tiền hoá đơn (InCurrency) cũng theo nguyên tệ.
            var costFc = currency != "VND" && (isCostVoucher || c.InCurrency);
            if (c.Amount <= 0 || decimal.Round(c.Amount, costFc ? decimals : 0) != c.Amount)
                throw new ErpException(costFc
                    ? $"Chi phí mua dòng {i + 1}: số tiền {currency} phải lớn hơn 0, tối đa {decimals} số lẻ."
                    : $"Chi phí mua dòng {i + 1}: số tiền VND phải lớn hơn 0, không có số lẻ.");
            if (c.VatRate is decimal vr)
            {
                if (!isCostVoucher) throw new ErpException($"Chi phí mua dòng {i + 1}: thuế GTGT của chi phí ghi ở chứng từ Chi phí mua hàng (hoá đơn riêng của chi phí).");
                if (!VoucherRules.VatRates.Contains(vr)) throw new ErpException($"Chi phí mua dòng {i + 1}: thuế suất phải là 0, 5, 8 hoặc 10%.");
            }
        }
        var costMethod = costs.Count == 0 ? null : Clean(input.CostMethod) ?? "value";
        if (costMethod is not (null or "value" or "quantity")) throw new ErpException("Cách phân bổ chi phí mua phải là theo giá trị hoặc theo số lượng.");
        var costPartners = costs.Select(c => c.PartnerId).OfType<int>().Distinct().ToArray();
        if (costPartners.Length > 0 && await conn.ExecuteScalarAsync<int>(
                "select count(*) from partners where company_id = @companyId and id = any(@costPartners)", new { companyId, costPartners }, tx) != costPartners.Length)
            throw new ErpException("Có đối tượng của chi phí mua không thuộc đơn vị đang làm việc.");

        // Chi phí mua về sau: dòng hàng lấy nguyên mặt hàng, kho, số lượng của dòng nhập nguồn.
        var inputLines = isCostVoucher ? await CostVoucherLines(conn, tx, companyId, input.Lines) : input.Lines;

        // Kiểm sớm dòng hàng (mặt hàng, kho thuộc đơn vị, số lượng, giá) trước khi ghi.
        var items = await LoadItems(conn, tx, companyId, inputLines.Select(l => l.ItemId));
        inputLines = await ResolveUnitsAsync(conn, tx, companyId, inputLines, items);
        await EnsureWarehouses(conn, tx, companyId, inputLines, input.PlantTransferId is not null || input.VoucherType == "CP" || id is long vid0 && await conn.ExecuteScalarAsync<bool>("select exists(select 1 from plant_transfer_moves where voucher_id = @vid0)", new { vid0 }, tx));
        var defaultWh = await conn.ExecuteScalarAsync<int?>(
            "select id from warehouses where company_id = @companyId and is_active order by code limit 1", new { companyId }, tx);
        var whAccounts = await WarehouseAccountsAsync(conn, tx, companyId);
        var lines = inputLines.Select((l, i) => TradeRules.ComputeLine(def, i + 1,
            l, items.TryGetValue(l.ItemId, out var it) ? it : throw new ErpException($"Dòng {i + 1}: chưa chọn mặt hàng."), defaultWh, decimals, whAccounts)).ToList();
        // Thuế khâu nhập khẩu từng dòng (VND, theo tỷ giá tính thuế); thuế GTGT hàng nhập khẩu không trả người bán → thuế trên hoá đơn = 0.
        var importTaxes = lines.Select((l, i) => isImport
            ? ImportTaxRules.Compute($"Dòng {l.LineNo}", l.Net, customsRate!.Value, l.VatRate, new(inputLines[i].CustomsValue, inputLines[i].ImportRate,
                inputLines[i].ImportTax, inputLines[i].ExciseRate, inputLines[i].ExciseTax, inputLines[i].EnvTax, inputLines[i].ImportVat))
            : null).ToList();
        if (isImport) lines = lines.Select(l => l with { VatAmount = 0 }).ToList();
        // Hoá đơn bán / hàng bán bị trả lại: TTĐB đầu ra (thuế suất trống = theo mặt hàng) + thuế xuất khẩu, VND theo tỷ giá chứng từ.
        var salesTaxes = lines.Select((l, i) => def.Kind is TradeKind.Sale or TradeKind.SaleReturn
            ? SalesTaxRules.Compute($"Dòng {l.LineNo}", TradeRules.Money(l.Net * rate), l.VatRate, l.Item.ExciseRate,
                inputLines[i].ExciseRate, inputLines[i].ExciseTax, inputLines[i].ExportRate, inputLines[i].ExportTax)
            : null).ToList();
        // Hoá đơn mua trong nước: TTĐB đã trả của nguyên liệu mua của cơ sở sản xuất (gồm trong giá, không hạch toán) — để khấu trừ trên 01/TTĐB.
        var materialTaxes = lines.Select((l, i) => def.Kind == TradeKind.Purchase && !isImport
            ? SalesTaxRules.Material($"Dòng {l.LineNo}", TradeRules.Money(l.Net * rate), inputLines[i].ExciseRate, inputLines[i].ExciseTax)
            : null).ToList();

        // Đơn đặt hàng bán là đối tượng tập hợp chi phí (129): dòng chưa ghi vụ việc nhận vụ việc của đơn.
        if (input.OrderId is int joid && await conn.ExecuteScalarAsync<int?>(
                "select job_id from orders where id = @joid and company_id = @companyId and kind = 'SO'", new { joid, companyId }, tx) is int orderJob)
            lines = lines.Select(l => l.JobId is null ? l with { JobId = orderJob } : l).ToList();
        // Hoá đơn mua theo đơn mua (165): dòng chưa ghi vụ việc / khoản mục phí nhận theo dòng đơn mua — thực hiện khớp đúng dòng ngân sách đã cam kết.
        var olIds = lines.Where(l => l.OrderLineId is not null && (l.JobId is null || l.ExpenseItemId is null)).Select(l => l.OrderLineId!.Value).ToArray();
        if (def.Kind == TradeKind.Purchase && olIds.Length > 0)
        {
            var ol = (await conn.QueryAsync<(long Id, int? JobId, int? ItemId)>("""
                select l.id, l.job_id, l.expense_item_id from order_lines l join orders o on o.id = l.order_id
                where l.id = any(@olIds) and o.company_id = @companyId and o.kind = 'PO'
                """, new { olIds, companyId }, tx)).ToDictionary(x => x.Id);
            lines = lines.Select(l => l.OrderLineId is long k && ol.TryGetValue(k, out var o)
                ? l with { JobId = l.JobId ?? o.JobId, ExpenseItemId = l.ExpenseItemId ?? o.ItemId } : l).ToList();
        }
        if (lines.Any(l => l.DeliveryLineId is not null))
            lines = await DeliveryLinesAsync(conn, tx, companyId, id, input.PartnerId, lines);
        if (def.Code == "NK")
            lines = input.Delivery ? await DeliveryReturnLinesAsync(conn, tx, companyId, id, input, lines)
                : lines.Select(l => l.OrderLineId is null ? l : l with { OrderLineId = null }).ToList();   // dòng nhập kho thường không tính vào tiến độ đơn (trade_order_qty)
        // Trả lại hàng mua, nhà cung cấp giao bù (304): dòng trả lại gắn dòng đơn mua của dòng hoá đơn gốc → trừ vào đã nhận / đã lập hoá đơn của đơn
        // (trade_order_qty), đơn mở lại phần còn phải nhận. Không giao bù: dòng trả lại không gắn đơn.
        if (def.Code == "TM")
        {
            var srcIds = input.Redeliver ? lines.Select(l => l.SourceLineId).OfType<long>().Distinct().ToArray() : [];
            var srcOrder = srcIds.Length == 0 ? [] : (await conn.QueryAsync<(long Id, long OrderLineId)>("""
                select t.id, t.order_line_id from trade_lines t join order_lines ol on ol.id = t.order_line_id join orders o on o.id = ol.order_id
                where t.id = any(@srcIds) and o.kind = 'PO' and o.company_id = @companyId and o.status <> 'cancelled'
                """, new { srcIds, companyId }, tx)).ToDictionary(x => x.Id, x => x.OrderLineId);
            if (input.Redeliver && srcOrder.Count == 0)
                throw new ErpException("Nhà cung cấp giao bù: các dòng trả lại phải chọn từ hoá đơn mua lập theo đơn mua (đơn chưa huỷ).");
            lines = lines.Select(l => l with { OrderLineId = l.SourceLineId is long s && srcOrder.TryGetValue(s, out var ol) ? ol : null }).ToList();
        }
        var jobIds = lines.Select(l => l.JobId).OfType<int>().Distinct().ToArray();
        if (jobIds.Length > 0 && await conn.ExecuteScalarAsync<int>(
                "select count(*) from jobs where company_id = @companyId and id = any(@jobIds)", new { companyId, jobIds }, tx) != jobIds.Length)
            throw new ErpException("Có vụ việc không thuộc đơn vị đang làm việc.");
        var statIds = lines.Select(l => l.StatCodeId).OfType<int>().Distinct().ToArray();
        if (statIds.Length > 0 && await conn.ExecuteScalarAsync<int>(
                "select count(*) from stat_codes where company_id = @companyId and id = any(@statIds)", new { companyId, statIds }, tx) != statIds.Length)
            throw new ErpException("Có mã thống kê không thuộc đơn vị đang làm việc.");
        var expenseIds = lines.Select(l => l.ExpenseItemId).OfType<int>().Distinct().ToArray();
        if (expenseIds.Length > 0 && await conn.ExecuteScalarAsync<int>(
                "select count(*) from expense_items where company_id = @companyId and id = any(@expenseIds)", new { companyId, expenseIds }, tx) != expenseIds.Length)
            throw new ErpException("Có khoản mục phí không thuộc đơn vị đang làm việc.");

        var partner = input.PartnerId is int pid
            ? await conn.QuerySingleOrDefaultAsync<PartnerRef>(
                  "select name as \"Name\", address as \"Address\" from partners where id = @pid and company_id = @companyId", new { pid, companyId }, tx)
              ?? throw new ErpException("Đối tượng không thuộc đơn vị đang làm việc.")
            : null;
        if (input.SalespersonId is int spId && (def.Kind is TradeKind.Sale or TradeKind.SaleReturn or TradeKind.SaleAllowance) && !await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from partners where id = @spId and company_id = @companyId and is_employee)", new { spId, companyId }, tx))
            throw new ErpException("Nhân viên bán hàng phải là đối tượng được đánh dấu nhân viên.");
        // Hợp đồng (109): hoá đơn theo đơn hàng thuộc hợp đồng thì thuộc hợp đồng đó.
        var contractId = input.ContractId;
        if (input.OrderId is int coid)
        {
            var orderContract = await conn.ExecuteScalarAsync<int?>("select contract_id from orders where id = @coid and company_id = @companyId", new { coid, companyId }, tx);
            if (orderContract is int oc)
            {
                if (contractId is int ic && ic != oc) throw new ErpException("Chứng từ lập theo đơn hàng phải cùng hợp đồng với đơn hàng.");
                contractId = oc;
            }
        }
        var previousContract = id is long pid0
            ? await conn.ExecuteScalarAsync<int?>("select contract_id from vouchers where id = @pid0", new { pid0 }, tx) : null;
        await ContractEndpoints.EnsureLinkAsync(conn, tx, companyId, contractId, Contracts.KindOfVoucher(def.Code), input.PartnerId, previousContract);
        // Lệnh sản xuất (111): phiếu xuất NVL / nhập lại NVL thừa theo lệnh.
        if (input.ProductionOrderId is not null)
            await ProductionOrderEndpoints.EnsureLinkAsync(conn, tx, companyId, input.ProductionOrderId, def.Code, id is long pp
                ? await conn.ExecuteScalarAsync<int?>("select production_order_id from vouchers where id = @pp", new { pp }, tx) : null);
        if (input.OrderId is int oid)
        {
            var orderCurrency = await conn.ExecuteScalarAsync<string?>(
                "select currency from orders where id = @oid and company_id = @companyId and kind in ('SO', 'PO')", new { oid, companyId }, tx)
                ?? throw new ErpException("Chỉ gắn được đơn đặt hàng / đơn mua hàng của đơn vị đang làm việc (không gắn báo giá, đề nghị mua hàng).");
            // Phiếu kho (giao hàng, nhập / xuất theo đơn) chỉ ghi số lượng và giá vốn VND — không đòi cùng loại tiền với đơn ngoại tệ.
            if (orderCurrency != currency && TradeTypes.AllowsForeignCurrency(def.Kind))
                throw new ErpException($"Đơn hàng lập bằng {orderCurrency}, chứng từ phải cùng loại tiền.");
            // Đơn đã huỷ: không giao / nhận / lập hoá đơn mới theo đơn (chứng từ đã gắn đơn từ trước vẫn sửa được; trả lại, giảm giá không chặn).
            if ((def.Kind is TradeKind.Sale or TradeKind.Purchase || input.Delivery && def.Code == "XK")
                && await conn.ExecuteScalarAsync<string?>("""
                    select order_no from orders where id = @oid and status = 'cancelled' and not exists(select 1 from vouchers where id = @self and order_id = @oid)
                    """, new { oid, self = id ?? 0L }, tx) is { } cancelledNo)
                throw new ErpException($"Đơn hàng {cancelledNo} đã huỷ — mở lại đơn trước khi lập chứng từ theo đơn.", 409);
        }
        if (!(def.Code == "NK" && input.Delivery)) await ValidateSources(conn, tx, companyId, id, def, input.PartnerId, postingDate, lines);
        var lotInfo = await LotExpiryAsync(conn, tx, companyId, def, postingDate, lines, inputLines, def.Code == "NK" && input.Delivery);
        var completions = await CompletionLinksAsync(conn, tx, companyId, def, lines, inputLines);
        // Vị trí trong kho (148): thuộc kho của dòng; kho bắt buộc ghi vị trí chỉ chặn khi lưu từ màn chứng từ.
        var bins = await BinEndpoints.ResolveLineBinsAsync(conn, tx, companyId, def, lines, inputLines, enforceBins);
        // Khuyến mại (091): chỉ hoá đơn bán; chương trình phải thuộc đơn vị.
        var promos = inputLines.Select(l => def.Kind == TradeKind.Sale ? l.PromotionId : null).ToArray();
        var promoIds = promos.OfType<int>().Distinct().ToArray();
        if (promoIds.Length > 0 && await conn.ExecuteScalarAsync<int>("select count(*) from promotions where company_id = @companyId and id = any(@promoIds)",
                new { companyId, promoIds }, tx) != promoIds.Length)
            throw new ErpException("Chương trình khuyến mại không thuộc đơn vị đang làm việc.");

        var headerAccount = def.Kind == TradeKind.Transfer ? null : Clean(input.HeaderAccount) ?? (input.Delivery ? "157" : def.HeaderDefault);
        // Sửa chứng từ mà để trống số → giữ số cũ (không cấp số mới).
        var voucherNo = Clean(input.VoucherNo)
            ?? (id is long keep ? await conn.ExecuteScalarAsync<string?>("select voucher_no from vouchers where id = @keep", new { keep }, tx) : null)
            ?? await VoucherService.AllocateNumber(conn, tx, companyId, def.Code, voucherDate);
        var header = new
        {
            companyId, voucherType = def.Code, voucherNo, voucherDate, postingDate,
            partnerId = input.PartnerId,
            partnerName = Clean(input.PartnerName) ?? partner?.Name,
            partnerAddress = Clean(input.PartnerAddress) ?? partner?.Address,
            contactPerson = Clean(input.ContactPerson),
            description = Clean(input.Description),
            headerAccount,
            invoiceSeries = def.HasVat ? Clean(input.InvoiceSeries) : null,
            invoiceNo = def.HasVat ? Clean(input.InvoiceNo) : null,
            invoiceDate = def.HasVat ? input.InvoiceDate?.Date : null,
            dueDate = input.DueDate?.Date,
            orderId = input.OrderId,
            delivery = input.Delivery, recovery = input.Recovery, redeliver = def.Code == "TM" && input.Redeliver,
            salespersonId = def.Kind is TradeKind.Sale or TradeKind.SaleReturn or TradeKind.SaleAllowance ? input.SalespersonId : null,
            priceOnly = def.Kind == TradeKind.SaleAllowance || (def.Kind == TradeKind.PurchaseCost && input.PriceOnly),
            contractId,
            productionOrderId = input.ProductionOrderId,
            attachmentsCount = Math.Max(0, input.AttachmentsCount ?? 0),
            userId, currency, rate, costMethod,
            isImport, customsNo, customsDate = hasCustoms ? input.CustomsDate?.Date : null, customsRate, invoiceLater, customsType,
        };

        long voucherId;
        List<(int, int)> replacedPairs = [];
        if (id is long updateId)
        {
            voucherId = updateId;
            await conn.ExecuteAsync("""
                update vouchers set voucher_no = @voucherNo, voucher_date = @voucherDate::date, posting_date = @postingDate::date,
                    partner_id = @partnerId, partner_name = @partnerName, partner_address = @partnerAddress,
                    contact_person = @contactPerson, description = @description, header_account = @headerAccount,
                    contra_account = @headerAccount, invoice_series = @invoiceSeries, invoice_no = @invoiceNo,
                    invoice_date = @invoiceDate::date, due_date = @dueDate::date, order_id = @orderId, salesperson_id = @salespersonId, contract_id = @contractId, production_order_id = @productionOrderId, price_only = @priceOnly,
                    attachments_count = @attachmentsCount, currency = @currency, exchange_rate = @rate, cost_method = @costMethod,
                    is_import = @isImport, customs_no = @customsNo, customs_date = @customsDate::date, customs_rate = @customsRate, customs_type = @customsType, invoice_later = @invoiceLater,
                    is_delivery = @delivery, recovery = @recovery, redeliver = @redeliver, updated_by = @userId, updated_at = now()
                where id = @id
                """, new { header.voucherNo, header.voucherDate, header.postingDate, header.partnerId, header.partnerName,
                    header.partnerAddress, header.contactPerson, header.description, header.headerAccount, header.invoiceSeries,
                    header.invoiceNo, header.invoiceDate, header.dueDate, header.orderId, header.salespersonId, header.contractId, header.productionOrderId, header.priceOnly, header.attachmentsCount,
                    currency, rate, costMethod, header.isImport, header.customsNo, header.customsDate, header.customsRate, header.customsType, invoiceLater, delivery = input.Delivery, recovery = input.Recovery, header.redeliver, userId, id = updateId }, tx);
            // Kho thay đổi (bớt dòng, đổi kho) phải kiểm lại cả cặp hàng–kho cũ.
            var oldPairs = await StockPairs(conn, tx, updateId);
            await conn.ExecuteAsync("delete from stock_entries where voucher_id = @id", new { id = updateId }, tx);
            await conn.ExecuteAsync("delete from ledger_entries where voucher_id = @id", new { id = updateId }, tx);
            await conn.ExecuteAsync("delete from voucher_lines where voucher_id = @id", new { id = updateId }, tx);
            await conn.ExecuteAsync("delete from trade_lines where voucher_id = @id", new { id = updateId }, tx);
            await conn.ExecuteAsync("delete from trade_costs where voucher_id = @id", new { id = updateId }, tx);
            replacedPairs = oldPairs;
        }
        else
        {
            voucherId = await conn.ExecuteScalarAsync<long>("""
                insert into vouchers(company_id, voucher_type, voucher_no, voucher_date, posting_date, partner_id, partner_name,
                    partner_address, contact_person, description, currency, exchange_rate, header_account, contra_account,
                    invoice_series, invoice_no, invoice_date, due_date, order_id, salesperson_id, contract_id, production_order_id, price_only, attachments_count, cost_method,
                    is_import, customs_no, customs_date, customs_rate, customs_type, invoice_later, is_delivery, recovery, redeliver, status, created_by)
                values (@companyId, @voucherType, @voucherNo, @voucherDate::date, @postingDate::date, @partnerId, @partnerName,
                    @partnerAddress, @contactPerson, @description, @currency, @rate, @headerAccount, @headerAccount,
                    @invoiceSeries, @invoiceNo, @invoiceDate::date, @dueDate::date, @orderId, @salespersonId, @contractId, @productionOrderId, @priceOnly, @attachmentsCount, @costMethod,
                    @isImport, @customsNo, @customsDate::date, @customsRate, @customsType, @invoiceLater, @delivery, @recovery, @redeliver, 'draft', @userId)
                returning id
                """, header, tx);
        }

        foreach (var ((l, im, st), mx) in lines.Zip(importTaxes, salesTaxes).Zip(materialTaxes))
        {
            var lot = lotInfo[l.LineNo - 1];
            await conn.ExecuteAsync("""
                insert into trade_lines(voucher_id, line_no, item_id, warehouse_id, to_warehouse_id, description, quantity, unit_price,
                    amount, discount_rate, discount_amount, vat_rate, vat_amount, account, job_id, order_line_id, source_line_id, source_opening_id,
                    customs_value, import_rate, import_tax, excise_rate, excise_tax, env_tax, import_vat, export_rate, export_tax, lot_no, expiry_date, promotion_id, stat_code_id,
                    uom, uom_factor, uom_qty, uom_price, delivery_line_id, bin_id, to_bin_id, completion_id, expense_item_id)
                values (@voucherId, @LineNo, @ItemId, @WarehouseId, @ToWarehouseId, @Description, @Quantity, @UnitPrice,
                    @Amount, @DiscountRate, @DiscountAmount, @VatRate, @VatAmount, @Account, @JobId, @OrderLineId, @SourceLineId, @SourceOpeningId,
                    @customsValue, @importRate, @importTax, @exciseRate, @exciseTax, @envTax, @importVat, @exportRate, @exportTax, @lotNo, @expiryDate::date, @promotionId, @StatCodeId,
                    @Uom, @UomFactor, @UomQuantity, @UomPrice, @DeliveryLineId, @binId, @toBinId, @completionId, @ExpenseItemId)
                """, new { voucherId, l.ExpenseItemId, completionId = completions[l.LineNo - 1], binId = bins[l.LineNo - 1].Bin, toBinId = bins[l.LineNo - 1].ToBin, l.Uom, l.UomFactor, l.UomQuantity, l.UomPrice, l.DeliveryLineId, lotNo = lot.LotNo, expiryDate = lot.Expiry, promotionId = promos[l.LineNo - 1], l.StatCodeId, l.LineNo, ItemId = l.Item.Id, l.WarehouseId, l.ToWarehouseId, l.Description, l.Quantity,
                    l.UnitPrice, l.Amount, l.DiscountRate, l.DiscountAmount, l.VatRate, l.VatAmount, l.Account, l.JobId, l.OrderLineId,
                    l.SourceLineId, l.SourceOpeningId, customsValue = im?.CustomsValue, importRate = im?.ImportRate, importTax = im?.ImportTax ?? 0,
                    exciseRate = im?.ExciseRate ?? st?.ExciseRate ?? mx?.Rate, exciseTax = im?.ExciseTax ?? st?.Excise ?? mx?.Excise ?? 0, envTax = im?.EnvTax ?? 0,
                    importVat = im?.Vat ?? 0, exportRate = st?.ExportRate, exportTax = st?.Export ?? 0 }, tx);
        }

        // Phiếu dịch vụ (146): phiếu xuất linh kiện / hoá đơn tính phí theo phiếu dịch vụ.
        if (input.ServiceTicketId is int ticketId)
        {
            if (def.Code is not ("XK" or "HD")) throw new ErpException("Chỉ phiếu xuất kho (linh kiện) hoặc hoá đơn bán mới gắn phiếu dịch vụ.");
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warranty_claims where id = @ticketId and company_id = @companyId)", new { ticketId, companyId }, tx))
                throw new ErpException("Phiếu dịch vụ không thuộc đơn vị đang làm việc.");
        }
        await conn.ExecuteAsync("update vouchers set service_ticket_id = @st where id = @voucherId", new { st = input.ServiceTicketId, voucherId }, tx);
        // Bảo trì thiết bị (160): phiếu xuất / nhập lại vật tư, hoá đơn mua dịch vụ theo lệnh bảo trì.
        if (input.MaintenanceOrderId is not null && input.ProductionOrderId is not null)
            throw new ErpException("Chứng từ chỉ gắn lệnh sản xuất hoặc lệnh bảo trì, không gắn cả hai.");
        await MaintenanceStore.LinkAsync(conn, tx, companyId, voucherId, def.Code, input.MaintenanceOrderId);

        // Serial của dòng (144): dòng cũ đã xoá cùng serial — ghi lại theo dữ liệu gửi lên.
        await SerialStore.SaveLinesAsync(conn, tx, companyId, voucherId, def, input.Delivery, inputLines);

        for (var i = 0; i < costs.Count; i++)
        {
            var c = costs[i];
            // Chi phí ngoại tệ (chứng từ CP lập bằng ngoại tệ): thuế tính trên nguyên tệ, VND = nguyên tệ × tỷ giá chứng từ.
            // Dòng chi phí hoá đơn mua chọn theo loại tiền hoá đơn: như chứng từ CP ngoại tệ — bút toán Có TK chi phí mang nguyên tệ.
            var fx = currency != "VND" && (isCostVoucher || c.InCurrency);
            decimal? amountFc = fx ? c.Amount : null;
            decimal? vatFc = fx ? (c.VatRate is decimal fr ? TradeRules.Money(c.Amount * fr / 100, decimals) : 0m) : null;
            var amountVnd = fx ? TradeRules.Money(c.Amount * rate) : c.Amount;
            var vatVnd = fx ? TradeRules.Money(vatFc!.Value * rate) : c.VatRate is decimal vr ? TradeRules.Money(c.Amount * vr / 100) : 0m;
            await conn.ExecuteAsync("""
                insert into trade_costs(voucher_id, line_no, description, account, partner_id, amount, vat_rate, vat_amount, amount_fc, vat_amount_fc)
                values (@voucherId, @lineNo, @description, @account, @partnerId, @amount, @vatRate, @vatAmount, @amountFc, @vatFc)
                """, new { voucherId, lineNo = i + 1, description = Clean(c.Description), account = c.Account!.Trim(), partnerId = c.PartnerId,
                    amount = amountVnd, vatRate = c.VatRate, vatAmount = vatVnd, amountFc, vatFc }, tx);
        }

        if (promoGate is not null) await promoGate.EnforceAsync(conn, tx, companyId, userId, promoOverride, $"hoá đơn {voucherNo}", lines.Count, rate);

        await RebuildAsync(conn, tx, companyId, userId, voucherId, input.Post, null, replacedPairs);
        await OrderStatusSync.SyncAsync(conn, tx, oldOrders);
        // Hoá đơn mua theo đơn mua (154): lệch giá / số lượng quá dung sai → chặn thanh toán.
        await InvoiceMatchStore.RefreshAsync(conn, tx, companyId, voucherId);
        await Audit.WriteAsync(conn, tx, companyId, userId, id is null ? "create" : "update", "voucher", voucherId, $"{def.Code} {voucherNo}");
        return voucherId;
    }

    /// <summary>
    /// Dựng lại toàn bộ phần sinh tự động của một chứng từ hàng hoá từ dòng hàng đã lưu:
    /// giá vốn, bút toán, (khi ghi sổ) biến động kho + sổ cái, tổng tiền, trạng thái.
    /// fixedAvg: giá bình quân tháng (khi tính giá xuất kho); null = bình quân tức thời đến ngày hạch toán.
    /// Trả về các mặt hàng có dòng tính theo giá vốn.
    /// </summary>
    private static async Task<HashSet<int>> RebuildAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId,
        long voucherId, bool post, IReadOnlyDictionary<(int Item, int Wh), decimal>? fixedAvg, IEnumerable<(int, int)>? replacedPairs = null,
        bool recalc = false, RecalcCache? cache = null)
    {
        var perWh = cache?.PerWarehouse ?? await CostByWarehouse(conn, tx, companyId);
        // Khoá tính giá: (mặt hàng, kho) khi tính theo từng kho, (mặt hàng, 0) khi tính chung toàn đơn vị.
        (int, int) K(int item, int? wh) => (item, perWh ? wh ?? 0 : 0);
        int? QWh(int? wh) => perWh ? wh : null;
        var h = await LoadHeader(conn, tx, companyId, voucherId, failFast: cache is null);
        var def = TradeTypes.Effective(TradeTypes.Get(h.VoucherType), h.PriceOnly);
        var rows = (await conn.QueryAsync<StoredLine>("""
            select id as "Id", line_no as "LineNo", item_id as "ItemId", warehouse_id as "WarehouseId", to_warehouse_id as "ToWarehouseId",
                   description as "Description", quantity as "Quantity", unit_price as "UnitPrice", discount_rate as "DiscountRate",
                   discount_amount as "DiscountAmount", vat_rate as "VatRate", account as "Account", job_id as "JobId",
                   order_line_id as "OrderLineId", source_line_id as "SourceLineId", source_opening_id as "SourceOpeningId",
                   customs_value as "CustomsValue", import_rate as "ImportRate", import_tax as "ImportTax", excise_rate as "ExciseRate",
                   excise_tax as "ExciseTax", env_tax as "EnvTax", import_vat as "ImportVat", export_rate as "ExportRate", export_tax as "ExportTax",
                   stat_code_id as "StatCodeId", uom as "Uom", uom_factor as "UomFactor", uom_qty as "UomQty", uom_price as "UomPrice",
                   delivery_line_id as "DeliveryLineId", bin_id as "BinId", to_bin_id as "ToBinId", expense_item_id as "ExpenseItemId"
            from trade_lines where voucher_id = @voucherId order by line_no
            """, new { voucherId }, tx)).ToList();
        var items = cache is not null && rows.All(r => cache.Items.ContainsKey(r.ItemId))
            ? rows.Select(r => r.ItemId).Distinct().ToDictionary(i => i, i => cache.Items[i])
            : await LoadItems(conn, tx, companyId, rows.Select(r => r.ItemId));
        var decimals = cache?.Decimals.GetValueOrDefault(h.Currency.Trim()) is int cd && cache.Decimals.ContainsKey(h.Currency.Trim())
            ? cd : await conn.ExecuteScalarAsync<int>("select decimals from currencies where code = @c", new { c = h.Currency }, tx);
        var whAccounts = cache?.WarehouseAccounts ?? await WarehouseAccountsAsync(conn, tx, companyId);
        var lines = rows.Select(r => TradeRules.ComputeLine(def, r.LineNo,
            new TradeLineInput(r.ItemId, r.WarehouseId, r.ToWarehouseId, r.Description, r.Quantity, r.UnitPrice,
                r.DiscountRate, r.DiscountRate > 0 ? null : r.DiscountAmount, r.VatRate, r.Account, r.JobId, r.OrderLineId,
                r.SourceLineId, r.SourceOpeningId, StatCodeId: r.StatCodeId, Uom: r.Uom, UomQuantity: r.UomQty, UomPrice: r.UomPrice, UomFactor: r.UomFactor,
                DeliveryLineId: r.DeliveryLineId, ExpenseItemId: r.ExpenseItemId),
            items[r.ItemId], null, decimals, whAccounts)).ToList();
        // Hoá đơn lập từ phiếu giao hàng (141): giá vốn ghi Có TK của phiếu giao (157).
        if (lines.Any(l => l.DeliveryLineId is not null))
        {
            var dlIds = lines.Select(l => l.DeliveryLineId).OfType<long>().Distinct().ToArray();
            var accs = (await conn.QueryAsync<(long Id, string Acc)>("""
                select t.id, coalesce(v.header_account, '157') from trade_lines t join vouchers v on v.id = t.voucher_id where t.id = any(@dlIds)
                """, new { dlIds }, tx)).ToDictionary(x => x.Id, x => x.Acc);
            lines = lines.Select(l => l.DeliveryLineId is long d && accs.TryGetValue(d, out var a) ? l with { WarehouseAccount = a } : l).ToList();
        }
        // Nhập lại hàng giao không nhận (318): giá trị theo giá vốn dòng phiếu giao (tính lại giá xuất thì phiếu nhập lại theo).
        if (h is { VoucherType: "NK", IsDelivery: true })
            for (var i = 0; i < lines.Count; i++)
            {
                if (lines[i].SourceLineId is not long dsl) continue;
                var d = await conn.QuerySingleAsync<(decimal Qty, decimal Cost, decimal Before)>("""
                    select t.quantity, t.cost_amount,
                           coalesce((select sum(o.quantity) from trade_lines o join vouchers ov on ov.id = o.voucher_id
                                     where o.source_line_id = t.id and ov.voucher_type = 'NK' and ov.is_delivery and ov.status = 'posted' and o.id < @self and o.voucher_id <> @voucherId), 0)
                         + coalesce((select sum(o.quantity) from trade_lines o where o.source_line_id = t.id and o.voucher_id = @voucherId and o.id < @self), 0)
                    from trade_lines t where t.id = @dsl
                    """, new { dsl, self = rows[i].Id, voucherId }, tx);
                var value = TradeRules.DeliveryReturnCost(d.Qty, d.Cost, d.Before, lines[i].Quantity);
                lines[i] = lines[i] with { Amount = value, UnitPrice = decimal.Round(value / lines[i].Quantity, 4, MidpointRounding.AwayFromZero) };
                await conn.ExecuteAsync("update trade_lines set unit_price = round(@p, 2) where id = @id and unit_price is distinct from round(@p, 2)", new { p = lines[i].UnitPrice, id = rows[i].Id }, tx);
            }
        TradeRules.Convert(lines, h.Currency == "VND" ? 1 : h.ExchangeRate);
        if (h.IsImport)
            lines = lines.Zip(rows).Select(p =>
            {
                var r = p.Second;
                var l = p.First with { VatAmount = 0 };
                l.Import = new ImportTaxRules.Taxes(r.CustomsValue ?? 0, r.ImportRate, r.ImportTax, r.ExciseRate, r.ExciseTax, r.EnvTax,
                    (r.CustomsValue ?? 0) + r.ImportTax + r.ExciseTax + r.EnvTax, r.ImportVat);
                l.VatVnd = r.ImportVat;
                return l;
            }).ToList();
        if (def.Kind is TradeKind.Sale or TradeKind.SaleReturn)
            foreach (var (l, r) in lines.Zip(rows))
                if (r.ExciseRate is not null || r.ExportRate is not null || r.ExciseTax != 0 || r.ExportTax != 0)
                    l.SalesTax = new SalesTaxRules.Taxes(r.ExciseRate, r.ExciseTax, r.ExportRate, r.ExportTax);
        var costs = (await conn.QueryAsync<TradeCost>("""
            select line_no as "LineNo", description as "Description", account as "Account", partner_id as "PartnerId", amount as "Amount",
                   vat_rate as "VatRate", vat_amount as "VatAmount", coalesce(amount_fc, 0) as "AmountFc", coalesce(vat_amount_fc, 0) as "VatAmountFc"
            from trade_costs where voucher_id = @voucherId order by line_no
            """, new { voucherId }, tx)).ToList();
        // Giảm giá hàng mua (115): số giảm lưu dương, tính như chi phí mua âm — giảm giá trị kho phần còn tồn, giảm giá vốn phần đã bán, giảm thuế đầu vào.
        if (h.PriceOnly && def.Kind == TradeKind.PurchaseCost)
            costs = costs.Select(c => c with { Amount = -c.Amount, VatAmount = -c.VatAmount, AmountFc = -c.AmountFc, VatAmountFc = -c.VatAmountFc }).ToList();
        // Chi phí mua về sau phân bổ theo giá trị nhập của dòng nguồn.
        IReadOnlyList<decimal>? basis = null;
        if (def.Kind == TradeKind.PurchaseCost)
        {
            // Giảm giá hàng mua do quyết toán chiết khấu thương mại (157): chia đúng số chiết khấu từng dòng hoá đơn mua trong bảng kê.
            var src = (await conn.QueryAsync<(long Id, decimal Value)>(h.RebateSettlementId is int rsid
                    ? "select trade_line_id, rebate_amount from rebate_settlement_lines where settlement_id = @rsid and trade_line_id = any(@ids)"
                    : "select id, cost_amount from trade_lines where id = any(@ids)",
                new { ids = lines.Select(l => l.SourceLineId ?? 0).ToArray(), rsid = h.RebateSettlementId }, tx)).ToDictionary(x => x.Id, x => x.Value);
            basis = lines.Select(l => src.GetValueOrDefault(l.SourceLineId ?? 0)).ToList();
        }
        var allocation = TradeRules.AllocateCosts(lines, costs, h.CostMethod ?? "value", basis);
        decimal[][]? expensed = null;
        if (def.Kind == TradeKind.PurchaseCost)
        {
            // Phần hàng của dòng nhập đã xuất trước chứng từ chi phí: chi phí tương ứng vào thẳng giá vốn.
            // Giảm giá hàng mua khi nhận có điều kiện hàng không đạt kiểm tra chất lượng (158): giảm giá đúng phần hàng vừa giải phóng — đang khoá tới
            // ngày chứng từ nên còn nguyên trong kho → giảm hết giá trị kho.
            var qcConcession = h.PriceOnly && await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from qc_dispositions where voucher_id = @voucherId and kind = 'concession')", new { voucherId }, tx);
            foreach (var l in lines)
            {
                if (qcConcession) { l.SoldQty = 0; l.ReturnedQty = 0; continue; }
                var (sold, returned) = await SoldBefore(conn, tx, companyId, l, h.PostingDate, voucherId, QWh(l.WarehouseId));
                l.SoldQty = Math.Clamp(sold, 0, l.Quantity);
                l.ReturnedQty = Math.Clamp(returned, 0, l.SoldQty);
            }
            expensed = TradeRules.ExpensedPart(allocation, lines.Select(l => l.Quantity > 0 ? l.SoldQty / l.Quantity : 0).ToList());
            for (var i = 0; i < lines.Count; i++) lines[i].ExpensedCost = expensed.Sum(r => r[i]);
        }

        // Tính lại giá xuất: giá trị đang lưu của từng dòng + điểm lưu — tính xong mà mọi giá trị ghi vào dòng không đổi thì quay về điểm lưu, bỏ qua
        // ghi lại kho / bút toán / sổ cái (kiểm thử tải: phần lớn chứng từ của lần tính lại không đổi). Chứng từ ngoại tệ khi dùng tỷ giá ghi sổ luôn ghi
        // lại (bút toán còn phụ thuộc số dư ngoại tệ trước nó).
        Dictionary<long, LineSnapshot>? before = null;
        if (recalc && (h.Currency == "VND" || (cache?.FxRateMode ?? (await SystemExtraEndpoints.SettingsAsync(conn, companyId)).FxRateMode) != "book"))
        {
            before = (await conn.QueryAsync<LineSnapshot>("""
                select id as "Id", amount as "Amount", discount_amount as "DiscountAmount", vat_amount as "VatAmount", unit_cost as "UnitCost",
                       cost_amount as "CostAmount", account as "Account", net_vnd as "NetVnd", vat_vnd as "VatVnd", extra_cost as "ExtraCost",
                       sold_qty as "SoldQty", expensed_cost as "ExpensedCost", returned_qty as "ReturnedQty"
                from trade_lines where voucher_id = @voucherId
                """, new { voucherId }, tx)).ToDictionary(x => x.Id);
            await tx.SaveAsync("recalc_line");
        }

        // Xoá phần sinh tự động cũ trước khi tính giá vốn (để không tự đếm chính mình).
        // Cặp (mặt hàng, kho) cũ chỉ cần để kiểm tồn âm khi lưu (tính lại không đổi số lượng — không kiểm).
        var oldPairs = recalc ? [] : (await StockPairs(conn, tx, voucherId)).Concat(replacedPairs ?? []).ToList();
        await conn.ExecuteAsync("delete from stock_entries where voucher_id = @voucherId", new { voucherId }, tx);
        await conn.ExecuteAsync("delete from ledger_entries where voucher_id = @voucherId", new { voucherId }, tx);
        await conn.ExecuteAsync("delete from voucher_lines where voucher_id = @voucherId", new { voucherId }, tx);

        // ---- Giá vốn ----
        var costItems = new HashSet<int>();
        var running = new Dictionary<(int, int), (decimal Qty, decimal Value)>();
        var fifoUsed = new Dictionary<(int, int), decimal>();  // đã xuất trong chính chứng từ (nhập trước xuất trước)
        var lotUsed = new Dictionary<string, decimal>();       // đã xuất trong chính chứng từ theo lô (đích danh)
        var deliveredHere = new Dictionary<long, (decimal Qty, decimal Cost)>();   // đã lập hoá đơn trong chính chứng từ theo dòng phiếu giao
        foreach (var l in lines)
        {
            if (!l.IsStock) continue;
            // Hoá đơn lập từ phiếu giao hàng (141): giá vốn = phần giá trị còn lại của dòng phiếu giao theo số lượng (lần cuối nhận hết phần còn lại).
            if (l.DeliveryLineId is long dlId)
            {
                var d = await conn.QuerySingleAsync<(decimal Qty, decimal Cost, decimal UsedQty, decimal UsedCost, decimal Back)>("""
                    select t.quantity, t.cost_amount,
                           coalesce((select sum(o.quantity) from trade_lines o join vouchers ov on ov.id = o.voucher_id
                                     where o.delivery_line_id = t.id and o.voucher_id <> @voucherId and ov.status = 'posted'), 0),
                           coalesce((select sum(o.cost_amount) from trade_lines o join vouchers ov on ov.id = o.voucher_id
                                     where o.delivery_line_id = t.id and o.voucher_id <> @voucherId and ov.status = 'posted'), 0),
                           coalesce((select sum(o.quantity) from trade_lines o join vouchers ov on ov.id = o.voucher_id
                                     where o.source_line_id = t.id and ov.voucher_type = 'NK' and ov.is_delivery and ov.status = 'posted'), 0)
                    from trade_lines t where t.id = @dlId
                    """, new { dlId, voucherId }, tx);
                var inVoucher = deliveredHere.GetValueOrDefault(dlId);
                // Phần khách không nhận đã nhập lại kho (318) ra khỏi TK 157, không vào giá vốn hoá đơn.
                var leftQty = d.Qty - d.UsedQty - d.Back - inVoucher.Qty;
                var leftCost = d.Cost - d.UsedCost - TradeRules.DeliveryReturnCost(d.Qty, d.Cost, 0, d.Back) - inVoucher.Cost;
                l.CostAmount = TradeRules.DeliveryCost(leftQty, leftCost, l.Quantity);
                l.UnitCost = decimal.Round(l.CostAmount / l.Quantity, 4, MidpointRounding.AwayFromZero);
                deliveredHere[dlId] = (inVoucher.Qty + l.Quantity, inVoucher.Cost + l.CostAmount);
                continue;
            }
            // Trả lại hàng mua: xuất kho theo giá nhập thực tế — lô đích danh, nhập trước xuất trước, dòng hoá đơn mua gốc;
            // không có gốc (hàng bình quân) thì theo tiền hàng trên chứng từ.
            if (def.Kind == TradeKind.PurchaseReturn)
            {
                if (l.Item.IsSpecific) l.CostAmount = await SpecificCost(conn, tx, voucherId, h.PostingDate, l, lotUsed);
                // Hàng theo dõi lô (159) nhập trước xuất trước: lô chỉ là lô hàng thật — giá theo hàng đợi như xuất thường.
                else if (l.Item.IsFifo && l.SourceLineId is not null && !l.Item.TrackLot)
                    l.CostAmount = await FifoReturnCost(conn, tx, companyId, voucherId, h.PostingDate, l, QWh(l.WarehouseId),
                        fifoUsed.GetValueOrDefault(K(l.Item.Id, l.WarehouseId)), lotUsed);
                else if (l.Item.IsFifo)
                {
                    var key = K(l.Item.Id, l.WarehouseId);
                    var used = fifoUsed.GetValueOrDefault(key);
                    l.CostAmount = await FifoCost(conn, tx, companyId, voucherId, h.PostingDate, l, used, QWh(l.WarehouseId), lotUsed);
                    fifoUsed[key] = used + l.Quantity;
                }
                else if (l.SourceLineId is not null)
                {
                    var lot = await LotOf(conn, tx, l, h.PostingDate, voucherId);
                    var lq = lot.Sum(x => x.Quantity);
                    l.CostAmount = lq > 0 ? TradeRules.Money(lot.Sum(x => x.Value) * l.Quantity / lq) : l.NetVnd;
                }
                else l.CostAmount = l.NetVnd + l.ExtraCost;
                l.UnitCost = decimal.Round(l.CostAmount / l.Quantity, 4, MidpointRounding.AwayFromZero);
                continue;
            }
            if (!TradeTypes.CostDriven(def.Kind))
            {
                // Nhập mua (cộng chi phí mua phân bổ) / nhập khác / trả lại hàng mua: giá trị VND theo tiền hàng.
                // Chi phí mua về sau: chỉ phần chi phí được phân bổ (tăng giá trị, không tăng số lượng).
                l.CostAmount = def.Kind switch
                {
                    TradeKind.StockIn => l.Amount,
                    TradeKind.PurchaseCost => l.ExtraCost - l.ExpensedCost,
                    _ => l.NetVnd + l.ExtraCost + l.TaxCost,
                };
                l.UnitCost = decimal.Round(l.CostAmount / l.Quantity, 4, MidpointRounding.AwayFromZero);
                continue;
            }
            costItems.Add(l.Item.Id);
            // Hàng bán bị trả lại chỉ rõ dòng hoá đơn gốc: nhập lại kho đúng giá vốn đã xuất.
            if (def.Kind == TradeKind.SaleReturn && l.SourceLineId is long srcLine)
            {
                var unit = await conn.ExecuteScalarAsync<decimal>("select unit_cost from trade_lines where id = @srcLine", new { srcLine }, tx);
                l.UnitCost = unit;
                l.CostAmount = TradeRules.Money(l.Quantity * unit);
                if (running.TryGetValue(K(l.Item.Id, l.WarehouseId), out var cur)) running[K(l.Item.Id, l.WarehouseId)] = (cur.Qty + l.Quantity, cur.Value + l.CostAmount);
                continue;
            }
            // Chuyển kho mang lô / theo thứ tự nhập: giá trị đơn vị kế tiếp của lô (không tính là xuất).
            if (def.Kind is TradeKind.Sale or TradeKind.StockOut or TradeKind.Transfer && l.Item.IsSpecific)
            {
                l.CostAmount = await SpecificCost(conn, tx, voucherId, h.PostingDate, l, def.Kind == TradeKind.Transfer ? new Dictionary<string, decimal>() : lotUsed);
                l.UnitCost = decimal.Round(l.CostAmount / l.Quantity, 4, MidpointRounding.AwayFromZero);
                continue;
            }
            if (def.Kind is TradeKind.Sale or TradeKind.StockOut or TradeKind.Transfer && l.Item.IsFifo)
            {
                var key = K(l.Item.Id, l.WarehouseId);
                var used = fifoUsed.GetValueOrDefault(key);
                l.CostAmount = await FifoCost(conn, tx, companyId, voucherId, h.PostingDate, l, used, QWh(l.WarehouseId), lotUsed);
                l.UnitCost = decimal.Round(l.CostAmount / l.Quantity, 4, MidpointRounding.AwayFromZero);
                // Tính chung toàn đơn vị: chuyển kho không làm giảm hàng đợi; theo từng kho: chuyển đi là xuất khỏi hàng đợi kho đi.
                if (def.Kind != TradeKind.Transfer || perWh) fifoUsed[key] = used + l.Quantity;
                continue;
            }
            if (fixedAvg is not null)
            {
                var a = fixedAvg.TryGetValue(K(l.Item.Id, l.WarehouseId), out var v) ? v
                    : def.Kind == TradeKind.SaleReturn ? await LastUnitCostAsync(conn, tx, companyId, l.Item, QWh(l.WarehouseId), h.PostingDate, voucherId) : l.Item.PurchasePrice;
                l.UnitCost = a;
                l.CostAmount = TradeRules.Money(l.Quantity * a);
                continue;
            }
            var rk = K(l.Item.Id, l.WarehouseId);
            if (!running.TryGetValue(rk, out var st))
            {
                st = await conn.QuerySingleAsync<(decimal Qty, decimal Value)>("""
                    select coalesce((select sum(quantity) from item_openings where company_id = @companyId and item_id = @itemId
                                     and (@wh::int is null or warehouse_id = @wh)), 0)
                         + coalesce((select sum(qty_in - qty_out) from stock_entries where company_id = @companyId and item_id = @itemId
                                     and (@wh::int is null or warehouse_id = @wh) and posting_date <= @d::date), 0),
                           coalesce((select sum(value) from item_openings where company_id = @companyId and item_id = @itemId
                                     and (@wh::int is null or warehouse_id = @wh)), 0)
                         + coalesce((select sum(value_in - value_out) from stock_entries where company_id = @companyId and item_id = @itemId
                                     and (@wh::int is null or warehouse_id = @wh) and posting_date <= @d::date), 0)
                    """, new { companyId, itemId = l.Item.Id, wh = QWh(l.WarehouseId), d = h.PostingDate }, tx);
            }
            // Hàng bán bị trả lại không chỉ dòng hoá đơn gốc khi kho đã hết: giá vốn đơn vị gần nhất của mặt hàng (không có mới lấy giá mua khai báo).
            var avg = TradeRules.AverageCost(st.Qty, st.Value, def.Kind == TradeKind.SaleReturn && st.Qty <= 0
                ? await LastUnitCostAsync(conn, tx, companyId, l.Item, QWh(l.WarehouseId), h.PostingDate, voucherId) : l.Item.PurchasePrice);
            l.UnitCost = avg;
            if (def.Kind == TradeKind.SaleReturn)
            {
                l.CostAmount = TradeRules.Money(l.Quantity * avg);
                running[rk] = (st.Qty + l.Quantity, st.Value + l.CostAmount);
            }
            else
            {
                l.CostAmount = TradeRules.CostOf(l.Quantity, avg, st.Qty, st.Value);
                // Chuyển kho khi tính chung toàn đơn vị không đổi tồn của mặt hàng; theo từng kho: giảm kho đi, tăng kho đến.
                if (def.Kind != TradeKind.Transfer || perWh) running[rk] = (st.Qty - l.Quantity, st.Value - l.CostAmount);
                if (def.Kind == TradeKind.Transfer && perWh && running.TryGetValue(K(l.Item.Id, l.ToWarehouseId), out var dst))
                    running[K(l.Item.Id, l.ToWarehouseId)] = (dst.Qty + l.Quantity, dst.Value + l.CostAmount);
            }
        }

        if (before is not null)
        {
            var same = lines.Zip(rows).All(x => before.TryGetValue(x.Second.Id, out var o) && o.Matches(x.First));
            if (same)
            {
                await tx.RollbackAsync("recalc_line");   // trả lại kho / bút toán / sổ cái đã xoá — giữ nguyên như đang có
                return costItems;
            }
            await tx.ReleaseAsync("recalc_line");
        }

        foreach (var (l, r) in lines.Zip(rows))
        {
            await conn.ExecuteAsync("""
                update trade_lines set amount = @Amount, discount_amount = @DiscountAmount, vat_amount = @VatAmount,
                    unit_cost = @UnitCost, cost_amount = @CostAmount, account = @Account,
                    net_vnd = @NetVnd, vat_vnd = @VatVnd, extra_cost = @ExtraCost, sold_qty = @SoldQty, expensed_cost = @ExpensedCost,
                    returned_qty = @ReturnedQty
                where id = @id
                """, new { l.Amount, l.DiscountAmount, l.VatAmount, l.UnitCost, l.CostAmount, l.Account, l.NetVnd, l.VatVnd, l.ExtraCost,
                    l.SoldQty, l.ExpensedCost, l.ReturnedQty, id = r.Id }, tx);
        }

        // ---- Bút toán ----
        // Số tiền bút toán là VND; cột nguyên tệ (amount) chỉ có ở bút toán công nợ / doanh thu / thuế của chứng từ ngoại tệ.
        var postings = TradeRules.BuildPostings(def, h.HeaderAccount ?? def.HeaderDefault, lines, costs, allocation, expensed, decimals,
                def.Kind == TradeKind.SaleAllowance ? h.AllowanceAccount : null)
            .Where(p => p.Amount > 0).ToList();
        if (postings.Count > 0)
        {
            var accounts = await VoucherService.LoadAccounts(conn, tx, companyId);
            var normalized = VoucherRules.NormalizeLines(Journal, null, h.PartnerId, "VND", 1,
                postings.Select(p => new VoucherLineInput(p.Debit, p.Credit, p.Amount, p.Description, p.PartnerId, p.JobId,
                    p.VatRate, p.VatRate is null ? null : p.VatBase, ExpenseItemId: p.ExpenseItemId, StatCodeId: p.StatCodeId)).ToList(), accounts);
            // Cột amount: nguyên tệ (chứng từ VND: = VND). Đơn vị dùng tỷ giá ghi sổ: trả ngay bằng tiền ngoại tệ (mua hàng, trả lại hàng bán),
            // giảm phải thu (trả lại hàng bán) / giảm phải trả (trả lại hàng mua) theo tỷ giá ghi sổ, chênh lệch thêm dòng 515 / 635 như chứng từ tiền.
            var vlines = normalized.Zip(postings).Select(x => x.First with { Amount = h.Currency == "VND" ? x.First.AmountVnd : x.Second.AmountFc }).ToList();
            if (h.Currency != "VND" && (await SystemExtraEndpoints.SettingsAsync(conn, companyId)).FxRateMode == "book")
                vlines = await VoucherService.ApplyBookRatesAsync(conn, tx, companyId, voucherId, h.Currency, h.PostingDate, vlines);
            foreach (var n in vlines)
            {
                await conn.ExecuteAsync("""
                    insert into voucher_lines(voucher_id, line_no, debit_account, credit_account, amount, amount_vnd, description, partner_id, job_id,
                        vat_rate, vat_base, fx_adjust, fx_contra, fx_base_vnd, stat_code_id, expense_item_id)
                    values (@voucherId, @LineNo, @DebitAccount, @CreditAccount, @Amount, @AmountVnd, @Description, @PartnerId, @JobId, @VatRate, @VatBaseVnd,
                        @FxAdjust, @FxContra, @FxBaseVnd, @StatCodeId, @ExpenseItemId)
                    """, new { voucherId, n.LineNo, n.DebitAccount, n.CreditAccount, n.Amount, n.AmountVnd, n.Description, n.PartnerId, n.JobId,
                        n.VatRate, n.VatBaseVnd, n.FxAdjust, n.FxContra, n.FxBaseVnd, n.StatCodeId, n.ExpenseItemId }, tx);
            }
        }

        // ---- Ghi sổ: kho + sổ cái ----
        if (post)
        {
            foreach (var (l, r) in lines.Zip(rows))
            {
                if (!l.IsStock || l.DeliveryLineId is not null) continue;   // hoá đơn từ phiếu giao: hàng đã xuất ở phiếu giao
                var outWh = def.Move is StockMove.Out or StockMove.Transfer ? l.WarehouseId : null;
                var inWh = def.Move == StockMove.In ? l.WarehouseId : def.Move == StockMove.Transfer ? l.ToWarehouseId : null;
                if (outWh is int ow) await InsertStock(conn, tx, companyId, h, r.Id, l, ow, 0, l.Quantity, 0, l.CostAmount, r.BinId);
                if (inWh is int iw) await InsertStock(conn, tx, companyId, h, r.Id, l, iw, l.Quantity, 0, l.CostAmount, 0,
                    BinRules.EntryBin(def.Move == StockMove.Transfer, r.BinId, r.ToBinId));
                // Chi phí mua về sau: chỉ tăng giá trị hàng ở kho của dòng nhập nguồn.
                if (def.Kind == TradeKind.PurchaseCost && l.WarehouseId is int cw && l.CostAmount != 0)
                    await InsertStock(conn, tx, companyId, h, r.Id, l, cw, 0, 0, Math.Max(l.CostAmount, 0), Math.Max(-l.CostAmount, 0));
            }
            await VoucherService.WriteLedger(conn, tx, voucherId);
        }

        // Tính lại giá xuất chỉ đổi giá trị, không đổi số lượng → không kiểm tồn âm lại (kiểm thử tải: ~400 nghìn lượt / năm, mỗi lượt quét
        // cả lịch sử mặt hàng × kho).
        if (!recalc)
        {
            // Phiếu kiểm tra chất lượng của dòng nhập (158) theo dòng hàng vừa dựng — trước khi kiểm tồn (tồn dùng được = tồn − hàng đang khoá).
            await QcStore.SyncAsync(conn, tx, companyId, voucherId, post);
            // Kiểm trước khi giao (272): bản nháp có phiếu chờ kiểm, ghi sổ phải đủ số kiểm đạt.
            await QcCheckStore.SyncDeliveryAsync(conn, tx, companyId, voucherId, post);
            // Lô đang thu hồi (159): không bán / giao / đưa vào sản xuất.
            await LotStore.EnsureNotRecalledAsync(conn, tx, companyId, voucherId);
            var newPairs = await StockPairs(conn, tx, voucherId);
            await EnsureNoNegativeStock(conn, tx, companyId, oldPairs.Union(newPairs));
        }

        decimal goods = lines.Sum(l => l.Amount), disc = lines.Sum(l => l.DiscountAmount), vat = lines.Sum(l => l.VatAmount);
        // Tiền hàng / thuế ở đầu chứng từ theo nguyên tệ (như hoá đơn mua ngoại tệ).
        if (def.Kind == TradeKind.PurchaseCost)
            (goods, vat) = h.Currency == "VND" ? (costs.Sum(c => c.Amount), costs.Sum(c => c.VatAmount)) : (costs.Sum(c => c.AmountFc), costs.Sum(c => c.VatAmountFc));
        decimal cost = lines.Sum(l => l.CostAmount);
        decimal costTotal = costs.Sum(c => c.Amount + c.VatAmount);
        var total = def.Kind switch
        {
            // Chi phí mua ngoại tệ: tổng nguyên tệ (VND ở total_amount_vnd).
            TradeKind.PurchaseCost => h.Currency == "VND" ? costTotal : costs.Sum(c => c.AmountFc + c.VatAmountFc),
            TradeKind.StockIn => goods,
            TradeKind.StockOut or TradeKind.Transfer => cost,
            _ => goods - disc + vat,
        };
        // Tổng VND: tiền hàng + thuế quy đổi (chi phí mua phân bổ không tính vào tổng hoá đơn).
        var totalVnd = def.Kind switch
        {
            TradeKind.PurchaseCost => costTotal,
            TradeKind.StockIn => goods,
            TradeKind.StockOut or TradeKind.Transfer => cost,
            // Hàng nhập khẩu: thuế GTGT hàng nhập khẩu nộp hải quan, không cộng vào số phải trả người bán.
            _ => lines.Sum(l => l.NetVnd + (l.Import is null ? l.VatVnd : 0)),
        };
        await conn.ExecuteAsync("""
            update vouchers set total_goods = @goods, total_discount = @disc, total_vat = @vat, total_cost = @cost,
                total_amount = @total, total_amount_vnd = @totalVnd,
                status = case when @post then 'posted' else 'draft' end,
                posted_by = case when @post then coalesce(posted_by, @userId) end,
                posted_at = case when @post then coalesce(posted_at, now()) end
            where id = @voucherId
            """, new { goods, disc, vat, cost, total, totalVnd, post, userId, voucherId }, tx);
        // Đơn mua / đơn bán tự hoàn thành / mở lại theo chứng từ đã ghi sổ (303); tính lại giá xuất kho không đổi số lượng.
        if (!recalc) await OrderStatusSync.SyncVoucherAsync(conn, tx, voucherId);
        return costItems;
    }

    /// <summary>Giá trị đang lưu của một dòng hàng — so với kết quả tính lại (giống hệt thì không ghi lại chứng từ).</summary>
    private sealed record LineSnapshot(long Id, decimal? Amount, decimal? DiscountAmount, decimal? VatAmount, decimal? UnitCost, decimal? CostAmount, string? Account,
        decimal? NetVnd, decimal? VatVnd, decimal? ExtraCost, decimal? SoldQty, decimal? ExpensedCost, decimal? ReturnedQty)
    {
        public bool Matches(TradeLine l) => Amount == l.Amount && DiscountAmount == l.DiscountAmount && VatAmount == l.VatAmount && UnitCost == l.UnitCost
            && CostAmount == l.CostAmount && Account == l.Account && NetVnd == l.NetVnd && VatVnd == l.VatVnd && ExtraCost == l.ExtraCost
            && SoldQty == l.SoldQty && ExpensedCost == l.ExpensedCost && ReturnedQty == l.ReturnedQty;
    }

    // ------------------------------------------------------------------ dòng nguồn, lô, nhập trước xuất trước

    private sealed record SourceRow(long Id, long VoucherId, string VoucherType, string VoucherNo, string Status, int CompanyId,
        int? PartnerId, int ItemId, int? WarehouseId, decimal Quantity, string? Account, int? JobId, string ItemType, DateTime PostingDate);

    private static Task<IEnumerable<SourceRow>> LoadSources(IDbConnection conn, IDbTransaction tx, long[] ids)
        => conn.QueryAsync<SourceRow>("""
            select t.id as "Id", t.voucher_id as "VoucherId", v.voucher_type as "VoucherType", v.voucher_no as "VoucherNo",
                   v.status as "Status", v.company_id as "CompanyId", v.partner_id as "PartnerId", t.item_id as "ItemId",
                   t.warehouse_id as "WarehouseId", t.quantity as "Quantity", t.account as "Account", t.job_id as "JobId",
                   i.item_type as "ItemType", v.posting_date::timestamp as "PostingDate"
            from trade_lines t join vouchers v on v.id = t.voucher_id join items i on i.id = t.item_id
            where t.id = any(@ids)
            """, new { ids }, tx);

    /// <summary>Chứng từ chi phí mua về sau: mỗi dòng là một dòng nhập kho (hoá đơn mua / phiếu nhập) đã ghi sổ — lấy nguyên hàng, kho, số lượng.</summary>
    private static async Task<List<TradeLineInput>> CostVoucherLines(IDbConnection conn, IDbTransaction tx, int companyId, List<TradeLineInput> input)
    {
        var ids = input.Select(l => l.SourceLineId).OfType<long>().ToArray();
        if (ids.Length != input.Count) throw new ErpException("Chi phí mua hàng: mỗi dòng phải chọn từ hoá đơn mua / phiếu nhập kho đã ghi sổ.");
        if (ids.Distinct().Count() != ids.Length) throw new ErpException("Chi phí mua hàng: một dòng nhập kho bị chọn hai lần.");
        var src = (await LoadSources(conn, tx, ids)).ToDictionary(r => r.Id);
        return input.Select((l, i) =>
        {
            var r = src.GetValueOrDefault(l.SourceLineId!.Value);
            if (r is null || r.CompanyId != companyId) throw new ErpException($"Dòng {i + 1}: không tìm thấy dòng nhập kho.");
            if (r.VoucherType is not ("MH" or "NK")) throw new ErpException($"Dòng {i + 1}: chỉ cộng chi phí vào dòng của hoá đơn mua hoặc phiếu nhập kho.");
            if (r.Status != "posted") throw new ErpException($"Dòng {i + 1}: chứng từ {r.VoucherNo} chưa ghi sổ.");
            if (r.ItemType == "service") throw new ErpException($"Dòng {i + 1}: dịch vụ không có giá trị kho để cộng chi phí.");
            return new TradeLineInput(r.ItemId, r.WarehouseId, null, l.Description, r.Quantity, null, null, null, null, r.Account,
                l.JobId ?? r.JobId, null, r.Id);
        }).ToList();
    }

    /// <summary>
    /// Kiểm dòng nguồn: hàng trả lại đúng hoá đơn gốc (cùng đối tượng, cùng hàng, không trả quá số đã mua/bán);
    /// xuất hàng tính giá đích danh phải chọn lô (dòng nhập hoặc tồn đầu kỳ) còn đủ số lượng.
    /// </summary>
    private static async Task ValidateSources(IDbConnection conn, IDbTransaction tx, int companyId, long? voucherId, TradeTypeDef def,
        int? partnerId, DateTime postingDate, List<TradeLine> lines)
    {
        var refTypes = TradeTypes.SourceTypes(def.Kind);
        var consumeKind = def.Kind is TradeKind.Sale or TradeKind.StockOut or TradeKind.PurchaseReturn;
        var src = (await LoadSources(conn, tx, lines.Select(l => l.SourceLineId).OfType<long>().Distinct().ToArray())).ToDictionary(r => r.Id);
        var checks = new Dictionary<string, (string Label, decimal Limit, decimal Qty, string Sql, object Args, int Row)>();

        foreach (var l in lines)
        {
            var row = $"Dòng {l.LineNo}";
            // Hoá đơn lập từ phiếu giao hàng (141): lô đã chọn ở phiếu giao.
            var lotNeeded = (consumeKind || def.Kind == TradeKind.Transfer) && l.Item.NeedsLot && l.DeliveryLineId is null;
            if (l.SourceLineId is not null && l.SourceOpeningId is not null) throw new ErpException($"{row}: chỉ chọn một lô xuất.");
            if (lotNeeded && l.SourceLineId is null && l.SourceOpeningId is null)
                throw new ErpException($"{row}: {l.Item.Code} {l.Item.LotReason} — hãy chọn lô {(def.Kind == TradeKind.Transfer ? "chuyển" : "xuất")} (dòng nhập hoặc tồn đầu kỳ).");

            if (l.SourceOpeningId is int oid)
            {
                if (!lotNeeded) throw new ErpException($"{row}: lô tồn đầu kỳ chỉ dùng khi xuất hàng tính giá đích danh / theo dõi lô.");
                var op = await conn.QuerySingleOrDefaultAsync<(int CompanyId, int ItemId, decimal Quantity)>(
                    "select company_id, item_id, quantity from item_openings where id = @oid", new { oid }, tx);
                if (op.CompanyId != companyId || op.ItemId != l.Item.Id) throw new ErpException($"{row}: lô tồn đầu kỳ không đúng mặt hàng.");
                if (def.Kind == TradeKind.Transfer) continue;   // chuyển kho: kiểm tồn lô theo kho sau khi lưu
                Add($"O{oid}", "tồn đầu kỳ", op.Quantity, l,
                    "t.source_opening_id = @key and v.voucher_type = any(@types)", new { key = oid, types = TradeTypes.ConsumeTypes });
                continue;
            }
            if (l.SourceLineId is not long sid) continue;
            var r = src.GetValueOrDefault(sid);
            if (r is null || r.CompanyId != companyId) throw new ErpException($"{row}: không tìm thấy dòng nguồn.");
            if (r.ItemId != l.Item.Id) throw new ErpException($"{row}: mặt hàng khác dòng nguồn ({r.VoucherNo}).");
            if (r.Status != "posted") throw new ErpException($"{row}: chứng từ nguồn {r.VoucherNo} chưa ghi sổ.");
            var isLot = lotNeeded && TradeTypes.LotTypes.Contains(r.VoucherType);
            var isRef = refTypes.Contains(r.VoucherType);
            if (!isLot && !isRef)
                throw new ErpException(refTypes.Length > 0
                    ? $"{row}: dòng nguồn phải là dòng của {string.Join(" / ", refTypes)}."
                    : $"{row}: {def.Name.ToLowerInvariant()} không chọn dòng nguồn (chỉ dùng cho hàng trả lại, chi phí mua, xuất đích danh).");
            if (isRef && def.Kind is TradeKind.SaleReturn or TradeKind.PurchaseReturn && r.PartnerId != partnerId)
                throw new ErpException($"{row}: {r.VoucherNo} là của đối tượng khác.");
            if (def.Kind == TradeKind.PurchaseCost)
            {
                if (postingDate < r.PostingDate)
                    throw new ErpException($"{row}: ngày hạch toán chi phí trước ngày nhập hàng của {r.VoucherNo} ({r.PostingDate:dd'/'MM'/'yyyy}).");
                continue;   // chi phí cộng nhiều lần vào cùng dòng nhập được
            }
            if (def.Kind == TradeKind.Transfer) continue;       // chuyển kho: kiểm tồn lô theo kho sau khi lưu
            // Lô đích danh: tổng xuất (bán, xuất kho, trả lại hàng mua) ≤ số nhập; trả lại: tổng trả ≤ số trên hoá đơn gốc.
            var types = isLot ? TradeTypes.ConsumeTypes : [def.Code];
            Add($"L{sid}", r.VoucherNo, r.Quantity, l, "t.source_line_id = @key and v.voucher_type = any(@types)", new { key = sid, types });
        }

        foreach (var c in checks.Values)
        {
            var used = await conn.ExecuteScalarAsync<decimal>($"""
                select coalesce(sum(t.quantity), 0) from trade_lines t join vouchers v on v.id = t.voucher_id
                where {c.Sql} and t.voucher_id <> @self
                """, MergeArgs(c.Args, voucherId ?? 0), tx);
            if (used + c.Qty > c.Limit)
                throw new ErpException($"Dòng {c.Row}: vượt số lượng còn lại của {c.Label} (còn {Fmt(Math.Max(0, c.Limit - used))}, " +
                                       $"chứng từ này {Fmt(c.Qty)}).");
        }

        void Add(string key, string label, decimal limit, TradeLine l, string sql, object args)
        {
            var q = checks.TryGetValue(key, out var e) ? e.Qty : 0;
            checks[key] = (label, limit, q + l.Quantity, sql, args, e.Row == 0 ? l.LineNo : e.Row);
        }
    }

    private static DynamicParameters MergeArgs(object args, long self)
    {
        var p = new DynamicParameters(args);
        p.Add("self", self);
        return p;
    }

    private static string Fmt(decimal v) => v.ToString("#,0.###", CultureInfo.GetCultureInfo("vi-VN"));

    /// <summary>
    /// Chi phí mua về sau (phần vào kho) đã ghi sổ của các dòng nhập, hạch toán trước chứng từ (ngày, số thứ tự) đang tính:
    /// dòng nhập → (số đã xuất ở đầu lô lúc có chi phí, giá trị, số đã trả lại nhà cung cấp ở cuối lô lúc có chi phí).
    /// Chứng từ trước chi phí không nhận phần chi phí (kể cả phiếu trả lại hàng mua ghi lùi ngày trước chứng từ chi phí).
    /// </summary>
    private static async Task<ILookup<long, (decimal SoldAt, decimal Value, decimal Returned)>> LateCosts(IDbConnection conn, IDbTransaction tx,
        long[] lineIds, DateTime date, long voucherId)
        => (await conn.QueryAsync<(long LineId, decimal SoldAt, decimal Value, decimal Returned)>("""
            select cl.source_line_id, cl.sold_qty - cl.returned_qty, se.value_in, cl.returned_qty
            from stock_entries se join trade_lines cl on cl.id = se.trade_line_id
            where se.voucher_type = 'CP' and cl.source_line_id = any(@lineIds) and se.value_in <> 0
              and (se.posting_date < @date::date or (se.posting_date = @date::date and se.voucher_id < @voucherId))
            """, new { lineIds, date, voucherId }, tx)).ToLookup(x => x.LineId, x => (x.SoldAt, x.Value, x.Returned));

    /// <summary>Các lớp giá của lô (dòng nhập + chi phí mua về sau, hoặc tồn đầu kỳ).</summary>
    private static async Task<List<CostLayer>> LotOf(IDbConnection conn, IDbTransaction tx, TradeLine l, DateTime date, long voucherId)
    {
        if (l.SourceLineId is long sid)
        {
            var b = await conn.QuerySingleAsync<CostLayer>(
                "select quantity as \"Quantity\", cost_amount as \"Value\" from trade_lines where id = @sid", new { sid }, tx);
            return TradeRules.LotLayers(b.Quantity, b.Value, (await LateCosts(conn, tx, [sid], date, voucherId))[sid]);
        }
        return [await conn.QuerySingleAsync<CostLayer>(
            "select quantity as \"Quantity\", value as \"Value\" from item_openings where id = @oid", new { oid = l.SourceOpeningId }, tx)];
    }

    /// <summary>Số đã xuất (bán, xuất kho, trả lại hàng mua đã ghi sổ) của lô trước chứng từ (ngày, số thứ tự).</summary>
    private static Task<decimal> LotConsumedBefore(IDbConnection conn, IDbTransaction tx, long? lineId, int? openingId, DateTime date, long voucherId)
        => conn.ExecuteScalarAsync<decimal>("""
            select coalesce(sum(t.quantity), 0) from trade_lines t join vouchers v on v.id = t.voucher_id
            where (t.source_line_id = @sid or t.source_opening_id = @oid) and v.voucher_type = any(@types) and v.status = 'posted'
              and v.id <> @voucherId and (v.posting_date < @date::date or (v.posting_date = @date::date and v.id < @voucherId))
            """, new { sid = lineId ?? 0, oid = openingId ?? 0, types = TradeTypes.ConsumeTypes, date, voucherId }, tx);

    /// <summary>Giá đích danh: phần tiếp theo của lô (các lần xuất trước của lô + dòng trước trong chứng từ này).</summary>
    private static async Task<decimal> SpecificCost(IDbConnection conn, IDbTransaction tx, long voucherId, DateTime date, TradeLine l, Dictionary<string, decimal> lotUsed)
    {
        var key = l.SourceLineId is long sid ? $"L{sid}" : $"O{l.SourceOpeningId}";
        var lot = await LotOf(conn, tx, l, date, voucherId);
        var before = await LotConsumedBefore(conn, tx, l.SourceLineId, l.SourceOpeningId, date, voucherId);
        var used = before + lotUsed.GetValueOrDefault(key);
        lotUsed[key] = lotUsed.GetValueOrDefault(key) + l.Quantity;
        var q = lot.Sum(x => x.Quantity);
        return TradeRules.FifoCost(lot, used, l.Quantity, q > 0 ? lot.Sum(x => x.Value) / q : l.Item.PurchasePrice);
    }

    private sealed record FifoLayer(long LineId, decimal Quantity, decimal Value);

    /// <summary>
    /// Lớp nhập trước xuất trước của mặt hàng đến ngày: tồn đầu kỳ rồi các dòng nhập (mua, nhập khác, hàng bán trả lại) theo ngày.
    /// Theo từng kho (<paramref name="wh"/>): chỉ kho đó, kể cả hàng chuyển kho đến (lớp mới theo giá trị chuyển).
    /// </summary>
    private static async Task<List<FifoLayer>> FifoBaseLayers(IDbConnection conn, IDbTransaction tx, int companyId, int itemId, DateTime date, int? wh)
        => (await conn.QueryAsync<FifoLayer>("""
            select lid as "LineId", q as "Quantity", v as "Value" from (
                select 0 as k, coalesce(lot_date, date '0001-01-01') as d, 0::bigint as vid, -id::bigint as lid, quantity as q, value as v
                from item_openings where company_id = @companyId and item_id = @itemId and (@wh::int is null or warehouse_id = @wh)
                  and quantity > 0
                union all
                select 1, s.posting_date, s.voucher_id, s.trade_line_id, s.qty_in, s.value_in
                from stock_entries s
                where s.company_id = @companyId and s.item_id = @itemId and s.qty_in > 0 and s.posting_date <= @date::date
                  and (s.voucher_type = any(@lotTypes) or (@wh::int is not null and s.voucher_type = 'CK'))
                  and (@wh::int is null or s.warehouse_id = @wh)
            ) x order by k, d, vid, abs(lid)
            """, new { companyId, itemId, date, wh, lotTypes = TradeTypes.LotTypes }, tx)).ToList();

    /// <summary>
    /// Số đã xuất theo hàng đợi nhập trước xuất trước trước chứng từ (ngày, số thứ tự): bán, xuất kho, trả lại hàng mua không chỉ
    /// dòng gốc; theo từng kho thì thêm chuyển kho đi. Trả lại hàng mua theo dòng gốc lấy thẳng phần cuối lô gốc, không tính ở đây.
    /// </summary>
    private static Task<decimal> FifoConsumedBefore(IDbConnection conn, IDbTransaction tx, int companyId, int itemId, DateTime date, long voucherId, int? wh)
        => conn.ExecuteScalarAsync<decimal>("""
            select coalesce(sum(s.qty_out), 0) from stock_entries s
            where s.company_id = @companyId and s.item_id = @itemId
              and (s.voucher_type = any(@types) or (@wh::int is not null and s.voucher_type = 'CK'))
              and (@wh::int is null or s.warehouse_id = @wh)
              and not (s.voucher_type = 'TM' and exists(select 1 from trade_lines t join items ti on ti.id = t.item_id
                                                        where t.id = s.trade_line_id and t.source_line_id is not null and not ti.track_lot))
              and (s.posting_date < @date::date or (s.posting_date = @date::date and s.voucher_id < @voucherId))
            """, new { companyId, itemId, types = TradeTypes.ConsumeTypes, date, voucherId, wh }, tx);

    /// <summary>Số đã trả lại nhà cung cấp theo từng dòng nhập gốc trước chứng từ (đã ghi sổ).</summary>
    private static async Task<Dictionary<long, decimal>> ReturnedBefore(IDbConnection conn, IDbTransaction tx, long[] lineIds, DateTime date, long voucherId)
        => (await conn.QueryAsync<(long Id, decimal Qty)>("""
            select t.source_line_id, sum(t.quantity) from trade_lines t join vouchers v on v.id = t.voucher_id join items ti on ti.id = t.item_id
            where v.voucher_type = 'TM' and v.status = 'posted' and t.source_line_id = any(@lineIds) and v.id <> @voucherId and not ti.track_lot
              and (v.posting_date < @date::date or (v.posting_date = @date::date and v.id < @voucherId))
            group by 1
            """, new { lineIds, date, voucherId }, tx)).ToDictionary(x => x.Id, x => x.Qty);

    /// <summary>
    /// Hàng đợi nhập trước xuất trước theo nhóm dòng nhập: mỗi dòng nhập là các lớp của lô (chi phí mua về sau rải cho phần còn lại),
    /// đã bỏ phần cuối trả lại nhà cung cấp theo dòng gốc (trước chứng từ + các dòng trước trong chứng từ — khoá "R{dòng}").
    /// </summary>
    private static async Task<List<(long LineId, List<CostLayer> Layers)>> FifoQueue(IDbConnection conn, IDbTransaction tx, int companyId,
        int itemId, DateTime date, long voucherId, int? wh, IReadOnlyDictionary<string, decimal> inVoucher)
    {
        var baseLayers = await FifoBaseLayers(conn, tx, companyId, itemId, date, wh);
        var ids = baseLayers.Select(b => b.LineId).Where(id => id > 0).ToArray();
        var late = await LateCosts(conn, tx, ids, date, voucherId);
        var returned = await ReturnedBefore(conn, tx, ids, date, voucherId);
        return baseLayers.Select(b =>
        {
            if (b.LineId <= 0) return (b.LineId, new List<CostLayer> { new(b.Quantity, b.Value) });
            var lot = TradeRules.LotLayers(b.Quantity, b.Value, late[b.LineId]);
            var ret = returned.GetValueOrDefault(b.LineId) + inVoucher.GetValueOrDefault($"R{b.LineId}");
            return (b.LineId, TradeRules.DropTail(lot, ret));
        }).ToList();
    }

    /// <summary>
    /// Nhập trước xuất trước (toàn đơn vị, hoặc từng kho khi <paramref name="wh"/> có giá trị): đã tiêu hao = số xuất trước chứng từ
    /// này + dòng trước trong chứng từ.
    /// </summary>
    private static async Task<decimal> FifoCost(IDbConnection conn, IDbTransaction tx, int companyId, long voucherId, DateTime date, TradeLine l,
        decimal usedInVoucher, int? wh, IReadOnlyDictionary<string, decimal> inVoucher)
    {
        var layers = (await FifoQueue(conn, tx, companyId, l.Item.Id, date, voucherId, wh, inVoucher)).SelectMany(g => g.Layers).ToList();
        var before = await FifoConsumedBefore(conn, tx, companyId, l.Item.Id, date, voucherId, wh);
        return TradeRules.FifoCost(layers, before + usedInVoucher, l.Quantity, l.Item.PurchasePrice);
    }

    /// <summary>
    /// Trả lại nhà cung cấp hàng nhập trước xuất trước theo dòng nhập gốc: lấy đúng phần cuối của lô gốc (giá nhập + chi phí mua
    /// phân bổ / về sau), không đụng hàng đợi. Lô gốc phải còn đủ: chưa bị hàng đợi xuất tới, chưa trả lại hết.
    /// </summary>
    private static async Task<decimal> FifoReturnCost(IDbConnection conn, IDbTransaction tx, int companyId, long voucherId, DateTime date,
        TradeLine l, int? wh, decimal usedInVoucher, Dictionary<string, decimal> inVoucher)
    {
        var sid = l.SourceLineId!.Value;
        var src = await conn.QuerySingleAsync<(decimal Quantity, decimal Value, int? Wh, string No)>("""
            select t.quantity, t.cost_amount, t.warehouse_id, v.voucher_no from trade_lines t join vouchers v on v.id = t.voucher_id where t.id = @sid
            """, new { sid }, tx);
        if (wh is not null && src.Wh != wh)
            throw new ErpException($"Hàng trả lại theo dòng nhập của {src.No} phải xuất từ kho đã nhập (tính giá theo từng kho).");
        var st = await FifoLotState(conn, tx, companyId, sid, l.Item.Id, src.Quantity, src.Value, date, voucherId, wh, usedInVoucher, inVoucher);
        if (l.Quantity > st.Available)
            throw new ErpException($"Dòng nhập của {src.No} chỉ còn {Fmt(Math.Max(st.Available, 0))} {l.Item.Code} chưa xuất / chưa trả lại — " +
                                   $"không trả lại được {Fmt(l.Quantity)}." + (st.FromLot > 0
                                       ? $" Hàng của lô này đã xuất {Fmt(st.FromLot)} theo nhập trước xuất trước: bỏ dòng gốc trên phiếu trả lại " +
                                         "để xuất trả theo hàng đợi (giá các lớp đang tồn)."
                                       : ""));
        var key = $"R{sid}";
        inVoucher[key] = inVoucher.GetValueOrDefault(key) + l.Quantity;
        return TradeRules.TailCost(st.Lot, st.RetBefore, l.Quantity);
    }

    /// <summary>
    /// Trạng thái lô nhập trước xuất trước của một dòng nhập trước chứng từ: các lớp của lô, số đã trả lại nhà cung cấp theo dòng gốc,
    /// số hàng đợi đã xuất tới lô (số đã tiêu hao vượt các lớp đứng trước lô) và số còn trả lại được.
    /// </summary>
    private static async Task<(List<CostLayer> Lot, decimal RetBefore, decimal FromLot, decimal Available)> FifoLotState(IDbConnection conn,
        IDbTransaction tx, int companyId, long sid, int itemId, decimal quantity, decimal value, DateTime date, long voucherId, int? wh,
        decimal usedInVoucher, IReadOnlyDictionary<string, decimal> inVoucher)
    {
        var retBefore = (await ReturnedBefore(conn, tx, [sid], date, voucherId)).GetValueOrDefault(sid) + inVoucher.GetValueOrDefault($"R{sid}");
        var queue = await FifoQueue(conn, tx, companyId, itemId, date, voucherId, wh, inVoucher);
        var consumed = await FifoConsumedBefore(conn, tx, companyId, itemId, date, voucherId, wh) + usedInVoucher;
        return LotState(sid, quantity, value, (await LateCosts(conn, tx, [sid], date, voucherId))[sid], retBefore, queue, consumed);
    }

    /// <summary>Phần tính của <see cref="FifoLotState"/> khi đã có hàng đợi + số đã tiêu hao (dùng chung cho nhiều dòng cùng mặt hàng / kho).</summary>
    private static (List<CostLayer> Lot, decimal RetBefore, decimal FromLot, decimal Available) LotState(long sid, decimal quantity, decimal value,
        IEnumerable<(decimal SoldAt, decimal Value, decimal Returned)> late, decimal retBefore, List<(long LineId, List<CostLayer> Layers)> queue, decimal consumed)
    {
        var lot = TradeRules.LotLayers(quantity, value, late);
        var total = lot.Sum(x => Math.Max(x.Quantity, 0));
        var idx = queue.FindIndex(g => g.LineId == sid);
        var fromLot = idx < 0 ? 0 : Math.Max(0, consumed - queue.Take(idx).Sum(g => g.Layers.Sum(x => x.Quantity)));
        return (lot, retBefore, fromLot, total - retBefore - fromLot);
    }

    /// <summary>
    /// Số còn trả lại nhà cung cấp được theo dòng nhập gốc tại ngày, trước chứng từ <paramref name="voucherId"/> (null: cuối ngày) — cùng quy tắc
    /// lúc lưu phiếu trả lại: nhập trước xuất trước — lô trừ phần đã trả lại và phần hàng đợi đã xuất tới; đích danh — lô trừ số đã xuất / trả lại.
    /// Hàng bình quân không có trong kết quả (chỉ giới hạn bởi số chưa trả lại).
    /// </summary>
    internal static async Task<Dictionary<long, decimal>> ReturnableAsync(IDbConnection conn, IDbTransaction tx, int companyId, long[] lineIds,
        DateTime date, long? voucherId)
    {
        var result = new Dictionary<long, decimal>();
        if (lineIds.Length == 0) return result;
        var perWh = await CostByWarehouse(conn, tx, companyId);
        var vid = voucherId ?? long.MaxValue;
        // Hàng theo dõi lô (159): còn trả được = lô trừ số đã xuất / trả lại (như đích danh), không theo hàng đợi giá.
        var rows = await conn.QueryAsync<(long Id, int ItemId, string Method, int? Wh, decimal Quantity, decimal Value)>("""
            select t.id, t.item_id, case when i.track_lot then 'specific' else i.cost_method end, t.warehouse_id, t.quantity, t.cost_amount
            from trade_lines t join items i on i.id = t.item_id
            where t.id = any(@lineIds) and (i.cost_method in ('fifo', 'specific') or i.track_lot)
            """, new { lineIds }, tx);
        foreach (var r in rows.Where(r => r.Method == "specific"))
            result[r.Id] = r.Quantity - await LotConsumedBefore(conn, tx, r.Id, null, date, vid);

        // Nhập trước xuất trước: hàng đợi + số đã tiêu hao tính một lần cho mỗi (mặt hàng, kho), chi phí về sau / số đã trả lại lấy một lượt.
        var fifo = rows.Where(r => r.Method == "fifo").ToList();
        if (fifo.Count == 0) return result;
        var ids = fifo.Select(r => r.Id).ToArray();
        var late = await LateCosts(conn, tx, ids, date, vid);
        var returned = await ReturnedBefore(conn, tx, ids, date, vid);
        var none = new Dictionary<string, decimal>();
        foreach (var g in fifo.GroupBy(r => (r.ItemId, Wh: perWh ? r.Wh : null)))
        {
            var queue = await FifoQueue(conn, tx, companyId, g.Key.ItemId, date, vid, g.Key.Wh, none);
            var consumed = await FifoConsumedBefore(conn, tx, companyId, g.Key.ItemId, date, vid, g.Key.Wh);
            foreach (var r in g)
                result[r.Id] = LotState(r.Id, r.Quantity, r.Value, late[r.Id], returned.GetValueOrDefault(r.Id), queue, consumed).Available;
        }
        return result;
    }

    /// <summary>
    /// Chứng từ chi phí mua về sau: số lượng của dòng nhập nguồn không còn trong kho trước chứng từ (Sold) và phần trong đó đã trả lại
    /// nhà cung cấp theo dòng gốc ở cuối lô (Returned — chỉ nhập trước xuất trước).
    /// Đích danh: số đã xuất / trả lại của lô; nhập trước xuất trước: phần hàng đợi đã xuất tới lô + phần cuối lô đã trả lại;
    /// bình quân: phần vượt tồn kho hiện có (của kho dòng nhập khi tính giá theo từng kho).
    /// </summary>
    private static async Task<(decimal Sold, decimal Returned)> SoldBefore(IDbConnection conn, IDbTransaction tx, int companyId, TradeLine l,
        DateTime date, long voucherId, int? wh)
    {
        if (l.SourceLineId is not long sid) return (0, 0);
        if (l.Item.IsSpecific) return (await LotConsumedBefore(conn, tx, sid, null, date, voucherId), 0);
        if (l.Item.IsFifo)
        {
            // Phần cuối lô đã trả lại nhà cung cấp: chi phí của phần đó vào giá vốn, phần vào kho chỉ rải cho hàng còn lại (LotLayers).
            var returned = (await ReturnedBefore(conn, tx, [sid], date, voucherId)).GetValueOrDefault(sid);
            var queue = await FifoQueue(conn, tx, companyId, l.Item.Id, date, voucherId, wh, new Dictionary<string, decimal>());
            var idx = queue.FindIndex(g => g.LineId == sid);
            if (idx < 0) return (returned, returned);
            var ahead = queue.Take(idx).Sum(g => g.Layers.Sum(x => x.Quantity));
            var left = queue[idx].Layers.Sum(x => x.Quantity);
            var sold = Math.Clamp(await FifoConsumedBefore(conn, tx, companyId, l.Item.Id, date, voucherId, wh) - ahead, 0, Math.Max(left, 0));
            return (sold + returned, returned);
        }
        var stock = await conn.ExecuteScalarAsync<decimal>("""
            select coalesce((select sum(quantity) from item_openings where company_id = @companyId and item_id = @itemId
                             and (@wh::int is null or warehouse_id = @wh)), 0)
                 + coalesce((select sum(qty_in - qty_out) from stock_entries where company_id = @companyId and item_id = @itemId
                             and (@wh::int is null or warehouse_id = @wh)
                             and (posting_date < @date::date or (posting_date = @date::date and voucher_id < @voucherId))), 0)
            """, new { companyId, itemId = l.Item.Id, wh, date, voucherId }, tx);
        return (l.Quantity - Math.Max(stock, 0), 0);
    }

    /// <summary>Lô (dòng nhập / tồn đầu kỳ) mà các dòng của chứng từ chỉ ra.</summary>
    private static async Task<(long[] Lines, int[] Openings)> LotKeys(IDbConnection conn, IDbTransaction tx, long voucherId)
    {
        var rows = (await conn.QueryAsync<(long? L, int? O)>(
            "select source_line_id, source_opening_id from trade_lines where voucher_id = @voucherId", new { voucherId }, tx)).ToList();
        return (rows.Select(r => r.L).OfType<long>().Distinct().ToArray(), rows.Select(r => r.O).OfType<int>().Distinct().ToArray());
    }

    private sealed record LotShortage(string Lot, string Item, string Wh, decimal Balance, decimal Hold);

    /// <summary>
    /// Hàng tính giá đích danh: tồn của từng lô ở từng kho (nhập lô, chuyển kho mang lô, xuất chỉ ra lô — xem view lot_moves)
    /// không được âm. Gọi sau khi lưu / xoá / ghi sổ / bỏ ghi sổ, với lô của dòng cũ lẫn dòng mới.
    /// </summary>
    /// <summary>Kiểm tồn lô theo kho cho các lô chứng từ dùng (lập qua SaveInTxAsync — không tự kiểm như SaveAsync).</summary>
    internal static async Task EnsureVoucherLotsAsync(IDbConnection conn, IDbTransaction tx, int companyId, long voucherId)
        => await EnsureLotBalances(conn, tx, companyId, await LotKeys(conn, tx, voucherId));

    internal static async Task EnsureLotBalances(IDbConnection conn, IDbTransaction tx, int companyId, params (long[] Lines, int[] Openings)[] keys)
    {
        var lids = keys.SelectMany(k => k.Lines).Distinct().ToArray();
        var oids = keys.SelectMany(k => k.Openings).Distinct().ToArray();
        if (lids.Length == 0 && oids.Length == 0) return;
        // Lô đang khoá kiểm tra chất lượng (158): phần chờ kiểm / không đạt chưa xử lý của dòng nhập (= lô) trừ khỏi tồn lô ở kho đang giữ.
        var bad = await conn.QueryFirstOrDefaultAsync<LotShortage>("""
            select coalesce(ll.lot_no || ' (' || lv.voucher_no || ')', lv.voucher_no, 'tồn đầu kỳ' || coalesce(' ' || lo.lot_no, '')) as "Lot", i.code as "Item", w.code as "Wh", sum(m.quantity) as "Balance", sum(m.hold) as "Hold"
            from (
                select company_id, item_id, warehouse_id, lot_line_id, lot_opening_id, quantity, 0::numeric as hold from lot_moves
                union all
                select h.company_id, h.item_id, h.warehouse_id, t.id, null::int, -h.qty, h.qty
                from qc_hold_moves h join qc_inspections q on q.id = h.inspection_id
                join trade_lines t on t.voucher_id = q.voucher_id and t.line_no = q.line_no
            ) m
            join items i on i.id = m.item_id and (i.cost_method = 'specific' or i.track_lot)
            join warehouses w on w.id = m.warehouse_id
            left join trade_lines ll on ll.id = m.lot_line_id
            left join vouchers lv on lv.id = ll.voucher_id
            left join item_openings lo on lo.id = m.lot_opening_id
            where m.company_id = @companyId and (m.lot_line_id = any(@lids) or m.lot_opening_id = any(@oids))
            group by m.lot_line_id, m.lot_opening_id, m.warehouse_id, lv.voucher_no, ll.lot_no, lo.lot_no, i.code, w.code
            having sum(m.quantity) < 0
            order by 1, 3
            limit 1
            """, new { companyId, lids, oids }, tx);
        if (bad is not null)
            throw new ErpException(bad.Hold == 0
                ? $"Lô {bad.Lot} của {bad.Item} ở kho {bad.Wh} không đủ (thiếu {Fmt(-bad.Balance)}): hàng theo lô xuất / " +
                  "chuyển từ kho nào thì lô phải đang ở kho đó (nhập vào kho đó hoặc đã chuyển kho mang theo lô)."
                : $"Lô {bad.Lot} của {bad.Item} ở kho {bad.Wh} không đủ hàng dùng được (thiếu {Fmt(-bad.Balance)}): lô " +
                  $"{QcStore.HoldText(bad.Hold)} — chưa xuất / chuyển được.");
    }

    private static Task InsertStock(IDbConnection conn, IDbTransaction tx, int companyId, TradeHeader h, long lineId, TradeLine l,
        int warehouseId, decimal qtyIn, decimal qtyOut, decimal valueIn, decimal valueOut, int? binId = null)
        => conn.ExecuteAsync("""
            insert into stock_entries(company_id, voucher_id, trade_line_id, item_id, warehouse_id, posting_date, voucher_type, voucher_no,
                qty_in, qty_out, value_in, value_out, bin_id)
            values (@companyId, @voucherId, @lineId, @itemId, @warehouseId, @d::date, @type, @no, @qtyIn, @qtyOut, @valueIn, @valueOut, @binId)
            """, new { companyId, binId, voucherId = h.Id, lineId, itemId = l.Item.Id, warehouseId, d = h.PostingDate, type = h.VoucherType,
                no = h.VoucherNo, qtyIn, qtyOut, valueIn, valueOut }, tx);

    private static async Task<List<(int ItemId, int WarehouseId)>> StockPairs(IDbConnection conn, IDbTransaction tx, long voucherId)
        => (await conn.QueryAsync<(int, int)>(
            "select distinct item_id, warehouse_id from stock_entries where voucher_id = @voucherId", new { voucherId }, tx)).ToList();

    /// <summary>
    /// Tồn theo từng kho không được âm tại bất kỳ ngày nào (cộng dồn theo ngày, trong ngày nhập trước xuất sau). Hàng đang khoá kiểm tra chất lượng (158:
    /// chờ kiểm, không đạt chưa xử lý) không xuất được: tồn − hàng khoá không âm.
    /// </summary>
    internal static async Task EnsureNoNegativeStock(IDbConnection conn, IDbTransaction tx, int companyId, IEnumerable<(int ItemId, int WarehouseId)> pairs)
    {
        var list = pairs.Distinct().ToList();
        foreach (var (itemId, warehouseId) in list)
        {
            var bad = await conn.QueryFirstOrDefaultAsync<NegativeStock>("""
                with d as (
                    select posting_date, sum(qty_in - qty_out) as q, 0::numeric as h from stock_entries
                    where company_id = @companyId and item_id = @itemId and warehouse_id = @warehouseId group by posting_date
                    union all
                    select d, 0, sum(qty) from qc_hold_moves
                    where company_id = @companyId and item_id = @itemId and warehouse_id = @warehouseId group by d
                ), e as (
                    select posting_date, sum(q) as q, sum(h) as h from d group by posting_date
                ), r as (
                    select posting_date, coalesce((select sum(quantity) from item_openings where company_id = @companyId
                               and item_id = @itemId and warehouse_id = @warehouseId), 0)
                           + sum(q) over (order by posting_date) as bal,
                           sum(h) over (order by posting_date) as hold
                    from e
                )
                select r.posting_date::timestamp as "Date", r.bal as "Balance", r.hold as "Hold", i.code as "Item", w.code as "Wh"
                from r, items i, warehouses w
                where r.bal - r.hold < 0 and i.id = @itemId and w.id = @warehouseId
                order by r.posting_date limit 1
                """, new { companyId, itemId, warehouseId }, tx);
            if (bad is NegativeStock b)
                throw new ErpException(b.Hold == 0
                    ? $"Kho {b.Wh} không đủ hàng {b.Item}: ngày {b.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)} tồn sẽ là {b.Balance.ToString("#,0.###", CultureInfo.GetCultureInfo("vi-VN"))}."
                    : $"Kho {b.Wh} không đủ hàng {b.Item} dùng được: ngày {b.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)} tồn sẽ là " +
                      $"{b.Balance.ToString("#,0.###", CultureInfo.GetCultureInfo("vi-VN"))}, {QcStore.HoldText(b.Hold)} (chưa xuất / chuyển được) — thiếu " +
                      $"{(b.Hold - b.Balance).ToString("#,0.###", CultureInfo.GetCultureInfo("vi-VN"))}.");
        }
        // Vị trí trong kho (148): từng vị trí cũng không âm (kho chưa khai báo vị trí: bỏ qua).
        await BinEndpoints.EnsureBinBalancesAsync(conn, tx, companyId, list);
    }

    /// <summary>Tham số đọc một lần cho cả phiên tính lại giá xuất.</summary>
    private sealed record RecalcCache(bool PerWarehouse, string FxRateMode, Dictionary<string, int> Decimals, Dictionary<int, ItemInfo> Items,
        Dictionary<int, string> WarehouseAccounts);

    /// <summary>TK kho riêng của các kho (113): kho hàng gửi bán đại lý 157…</summary>
    internal static async Task<Dictionary<int, string>> WarehouseAccountsAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
        => (await conn.QueryAsync<(int Id, string Acc)>(
                "select id, trim(inventory_account) from warehouses where company_id = @companyId and coalesce(trim(inventory_account), '') <> ''", new { companyId }, tx))
            .ToDictionary(x => x.Id, x => x.Acc);

    /// <summary>
    /// Hạn dùng theo lô (090) — mặt hàng theo dõi hạn dùng: dòng nhập (MH, NK) phải có hạn dùng (số lô tuỳ chọn); hàng bán trả lại (TL) không ghi thì lấy
    /// theo lô đã bán; hoá đơn bán không xuất lô đã hết hạn tại ngày ghi sổ (xuất huỷ, trả lại nhà cung cấp, chuyển kho vẫn được). Trả số lô / hạn từng dòng.
    /// Theo dõi lô (159): dòng nhập luôn có số lô — hàng trả lại lấy số lô đã bán (lập từ phiếu giao hàng: lô của phiếu giao), còn trống thì tự sinh theo mẫu.
    /// </summary>
    private static async Task<(string? LotNo, DateTime? Expiry)[]> LotExpiryAsync(IDbConnection conn, IDbTransaction tx, int companyId, TradeTypeDef def,
        DateTime postingDate, List<TradeLine> lines, IReadOnlyList<TradeLineInput> inputs, bool deliveryReturn = false)
    {
        var result = new (string? LotNo, DateTime? Expiry)[lines.Count];
        var receipt = def.Code is "MH" or "NK" or "TL";
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            if (!(l.Item.TrackExpiry || l.Item.TrackLot) || !l.Item.IsStock) continue;
            if (receipt)
            {
                var no = LotNumbers.Clean(inputs[i].LotNo, $"Dòng {l.LineNo}");
                var exp = inputs[i].ExpiryDate?.Date;
                if ((exp is null || (no is null && l.Item.TrackLot)) && (def.Code == "TL" || deliveryReturn) && l.SourceLineId is long sold)
                {
                    var src = await conn.QuerySingleOrDefaultAsync<(string? No, DateTime? Exp)>("""
                        select coalesce(lt.lot_no, lo.lot_no, dt.lot_no, dlo.lot_no), coalesce(lt.expiry_date, lo.expiry_date, dt.expiry_date, dlo.expiry_date)::timestamp
                        from trade_lines h left join trade_lines lt on lt.id = h.source_line_id left join item_openings lo on lo.id = h.source_opening_id
                        left join trade_lines d on d.id = h.delivery_line_id
                        left join trade_lines dt on dt.id = d.source_line_id left join item_openings dlo on dlo.id = d.source_opening_id
                        where h.id = @sold
                        """, new { sold }, tx);
                    (no, exp) = (no ?? src.No, exp ?? src.Exp);
                }
                if (l.Item.TrackExpiry && exp is null && def.Code != "TL" && !deliveryReturn)
                    throw new ErpException($"Dòng {l.LineNo}: {l.Item.Code} theo dõi hạn dùng — nhập hạn dùng của lô.");
                if (l.Item.TrackLot && no is null && def.Move == StockMove.In) no = await LotStore.NextLotNoAsync(conn, tx, companyId, postingDate);
                result[i] = (no, exp);
            }
            else if (def.Kind == TradeKind.Sale && (l.SourceLineId is not null || l.SourceOpeningId is not null))
            {
                var lot = await conn.QuerySingleOrDefaultAsync<(string? No, DateTime? Exp)>("""
                    select coalesce(t.lot_no, o.lot_no, v.voucher_no), coalesce(t.expiry_date, o.expiry_date)::timestamp
                    from (select 1) x left join trade_lines t on t.id = @line left join vouchers v on v.id = t.voucher_id
                    left join item_openings o on o.id = @opening
                    """, new { line = l.SourceLineId, opening = l.SourceOpeningId }, tx);
                if (lot.Exp is DateTime e && e.Date < postingDate.Date)
                    throw new ErpException($"Dòng {l.LineNo}: lô {lot.No} của {l.Item.Code} đã hết hạn dùng ngày {e:dd'/'MM'/'yyyy} — không bán được "
                                           + "(xuất huỷ bằng phiếu xuất kho hoặc trả lại nhà cung cấp).");
            }
        }
        return result;
    }

    /// <summary>
    /// Dòng nhập thành phẩm theo lần báo hoàn thành lệnh sản xuất (159): chỉ phiếu nhập kho, lần hoàn thành của đơn vị, đúng mặt hàng — để truy xuất lô
    /// thành phẩm về NVL đã xuất cho lệnh.
    /// </summary>
    private static async Task<int?[]> CompletionLinksAsync(IDbConnection conn, IDbTransaction tx, int companyId, TradeTypeDef def, List<TradeLine> lines,
        IReadOnlyList<TradeLineInput> inputs)
    {
        var result = new int?[lines.Count];
        var ids = inputs.Select(x => x.CompletionId).OfType<int>().Distinct().ToArray();
        if (ids.Length == 0) return result;
        if (def.Code != "NK") throw new ErpException("Chỉ phiếu nhập kho thành phẩm mới gắn lần báo hoàn thành lệnh sản xuất.");
        var done = (await conn.QueryAsync<(int Id, int ItemId)>("""
            select c.id, l.item_id from production_completions c join production_order_lines l on l.id = c.line_id join production_orders o on o.id = c.order_id
            where c.id = any(@ids) and o.company_id = @companyId
            """, new { ids, companyId }, tx)).ToDictionary(x => x.Id, x => x.ItemId);
        for (var i = 0; i < lines.Count; i++)
        {
            if (inputs[i].CompletionId is not int cid) continue;
            if (!done.TryGetValue(cid, out var item)) throw new ErpException($"Dòng {lines[i].LineNo}: không tìm thấy lần báo hoàn thành lệnh sản xuất.");
            if (item != lines[i].Item.Id) throw new ErpException($"Dòng {lines[i].LineNo}: mặt hàng khác thành phẩm của lần báo hoàn thành.");
            result[i] = cid;
        }
        return result;
    }

    private static async Task<Dictionary<int, ItemInfo>> LoadAllItems(IDbConnection conn, IDbTransaction? tx, int companyId)
        => (await conn.QueryAsync<ItemInfo>("""
            select id as "Id", code as "Code", name as "Name", unit as "Unit", item_type as "ItemType",
                   inventory_account as "InventoryAccount", revenue_account as "RevenueAccount", cogs_account as "CogsAccount",
                   expense_account as "ExpenseAccount", purchase_price as "PurchasePrice", is_active as "IsActive",
                   cost_method as "CostMethod", excise_rate as "ExciseRate", track_expiry as "TrackExpiry", track_lot as "TrackLot"
            from items where company_id = @companyId
            """, new { companyId }, tx)).ToDictionary(r => r.Id);

    internal static async Task<Dictionary<int, ItemInfo>> LoadItems(IDbConnection conn, IDbTransaction? tx, int companyId, IEnumerable<int> ids)
    {
        var arr = ids.Distinct().ToArray();
        var rows = await conn.QueryAsync<ItemInfo>("""
            select id as "Id", code as "Code", name as "Name", unit as "Unit", item_type as "ItemType",
                   inventory_account as "InventoryAccount", revenue_account as "RevenueAccount", cogs_account as "CogsAccount",
                   expense_account as "ExpenseAccount", purchase_price as "PurchasePrice", is_active as "IsActive",
                   cost_method as "CostMethod", excise_rate as "ExciseRate", track_expiry as "TrackExpiry", track_lot as "TrackLot"
            from items where company_id = @companyId and id = any(@arr)
            """, new { companyId, arr }, tx);
        var dict = rows.ToDictionary(r => r.Id);
        if (dict.Count != arr.Length) throw new ErpException("Có mặt hàng không thuộc đơn vị đang làm việc.");
        return dict;
    }

    private static async Task EnsureWarehouses(IDbConnection conn, IDbTransaction tx, int companyId, IEnumerable<TradeLineInput> lines, bool transfer)
    {
        var ids = lines.SelectMany(l => new[] { l.WarehouseId, l.ToWarehouseId }).OfType<int>().Distinct().ToArray();
        if (ids.Length == 0) return;
        var n = await conn.ExecuteScalarAsync<int>(
            "select count(*) from warehouses where company_id = @companyId and id = any(@ids)", new { companyId, ids }, tx);
        if (n != ids.Length) throw new ErpException("Có kho không thuộc đơn vị đang làm việc.");
        if (!transfer && await conn.ExecuteScalarAsync<string?>("select code from warehouses where id = any(@ids) and is_transit limit 1", new { ids }, tx) is { } road)
            throw new ErpException($"Kho {road} là hàng đang đi đường, chỉ lệnh điều chuyển giữa nhà máy dùng.");
    }

    private sealed record PartnerRef(string Name, string? Address);

    private sealed record NegativeStock(DateTime Date, decimal Balance, decimal Hold, string Item, string Wh);

    /// <summary>
    /// Hoá đơn bán lập từ phiếu giao hàng (141): dòng phiếu giao phải thuộc phiếu giao đã ghi sổ của cùng khách hàng, cùng mặt hàng, chưa lập hoá đơn hết;
    /// dòng hoá đơn lấy kho của dòng phiếu giao (không xuất kho lại).
    /// </summary>
    private static async Task<List<TradeLine>> DeliveryLinesAsync(IDbConnection conn, IDbTransaction tx, int companyId, long? voucherId, int? partnerId,
        List<TradeLine> lines)
    {
        var ids = lines.Select(l => l.DeliveryLineId).OfType<long>().Distinct().ToArray();
        // Khoá dòng phiếu giao: hai hoá đơn, xác nhận giao (318) không cùng dùng một số chưa lập hoá đơn.
        await conn.ExecuteAsync("select 1 from trade_lines where id = any(@ids) order by id for update", new { ids }, tx);
        // Số được lập hoá đơn: số đã giao trừ phần khách không nhận — theo xác nhận giao (318), hoặc theo phiếu nhập lại kho.
        var dls = (await conn.QueryAsync<(long Id, int ItemId, int? WarehouseId, decimal Qty, decimal Used, string No, string Status, bool IsDelivery, int? PartnerId, bool Waiting)>("""
            select t.id, t.item_id, t.warehouse_id, dms_delivery_accepted(t.id, t.quantity),
                   coalesce((select sum(o.quantity) from trade_lines o where o.delivery_line_id = t.id and o.voucher_id <> coalesce(@voucherId, 0)), 0),
                   v.voucher_no, v.status, v.is_delivery and v.voucher_type = 'XK', v.partner_id,
                   exists(select 1 from dms_deliveries dd where dd.voucher_id = v.id and dd.status = 'assigned')
            from trade_lines t join vouchers v on v.id = t.voucher_id where t.id = any(@ids) and v.company_id = @companyId
            """, new { ids, companyId, voucherId }, tx)).ToDictionary(x => x.Id);
        foreach (var g in lines.Where(l => l.DeliveryLineId is not null).GroupBy(l => l.DeliveryLineId!.Value))
        {
            var row = $"Dòng {g.First().LineNo}";
            if (!dls.TryGetValue(g.Key, out var d) || !d.IsDelivery) throw new ErpException($"{row}: không tìm thấy dòng phiếu giao hàng.");
            if (d.Status != "posted") throw new ErpException($"{row}: phiếu giao hàng {d.No} chưa ghi sổ.");
            if (d.PartnerId != partnerId) throw new ErpException($"{row}: phiếu giao hàng {d.No} giao cho khách hàng khác.");
            if (d.Waiting) throw new ErpException($"{row}: phiếu giao hàng {d.No} đang chờ người giao xác nhận số thực nhận — lập hoá đơn sau khi xác nhận (hoặc bỏ giao ở màn Giao hàng điểm bán).", 409);
            if (g.Any(l => l.Item.Id != d.ItemId)) throw new ErpException($"{row}: mặt hàng khác mặt hàng trên phiếu giao hàng {d.No}.");
            if (g.Any(l => l.SourceLineId is not null || l.SourceOpeningId is not null))
                throw new ErpException($"{row}: dòng lập từ phiếu giao hàng không chọn lô (lô đã chọn ở phiếu giao).");
            var qty = g.Sum(l => l.Quantity);
            if (qty > d.Qty - d.Used)
                throw new ErpException($"{row}: phiếu giao hàng {d.No} còn {d.Qty - d.Used:0.###} chưa lập hoá đơn — không lập quá số đã giao.");
        }
        return lines.Select(l => l.DeliveryLineId is long id ? l with { WarehouseId = dls[id].WarehouseId } : l).ToList();
    }

    /// <summary>
    /// Phiếu nhập lại hàng giao không nhận (318): mỗi dòng chỉ ra dòng của một phiếu giao hàng đã ghi sổ, cùng khách, cùng mặt hàng, cùng kho; không quá số chưa lập
    /// hoá đơn và chưa nhập lại; TK Có = TK của phiếu giao (157). Dòng nhận dòng đơn bán của phiếu giao → đơn còn phải giao phần này.
    /// </summary>
    private static async Task<List<TradeLine>> DeliveryReturnLinesAsync(IDbConnection conn, IDbTransaction tx, int companyId, long? voucherId, TradeInput input, List<TradeLine> lines)
    {
        var ids = lines.Select(l => l.SourceLineId).OfType<long>().Distinct().ToArray();
        await conn.ExecuteAsync("select 1 from trade_lines where id = any(@ids) order by id for update", new { ids }, tx);
        var src = (await conn.QueryAsync<(long Id, int ItemId, int? WarehouseId, decimal Qty, decimal Used, string No, string Status, int? PartnerId, string Acc, DateTime Date, long? OrderLineId)>("""
            select t.id, t.item_id, t.warehouse_id, t.quantity,
                   coalesce((select sum(o.quantity) from trade_lines o where o.delivery_line_id = t.id), 0)
                 + coalesce((select sum(o.quantity) from trade_lines o join vouchers ov on ov.id = o.voucher_id
                             where o.source_line_id = t.id and ov.voucher_type = 'NK' and ov.is_delivery and ov.id <> coalesce(@voucherId, 0)), 0),
                   v.voucher_no, v.status, v.partner_id, coalesce(v.header_account, '157'), v.posting_date::timestamp, t.order_line_id
            from trade_lines t join vouchers v on v.id = t.voucher_id
            where t.id = any(@ids) and v.company_id = @companyId and v.voucher_type = 'XK' and v.is_delivery
            """, new { ids, companyId, voucherId }, tx)).ToDictionary(x => x.Id);
        foreach (var g in lines.GroupBy(l => l.SourceLineId ?? 0))
        {
            var row = $"Dòng {g.First().LineNo}";
            if (!src.TryGetValue(g.Key, out var d)) throw new ErpException($"{row}: chọn dòng phiếu giao hàng nhập lại.");
            if (d.Status != "posted") throw new ErpException($"{row}: phiếu giao hàng {d.No} chưa ghi sổ.");
            if (d.PartnerId != input.PartnerId) throw new ErpException($"{row}: phiếu giao hàng {d.No} giao cho khách hàng khác.");
            if (g.Any(l => l.Item.Id != d.ItemId)) throw new ErpException($"{row}: mặt hàng khác mặt hàng trên phiếu giao hàng {d.No}.");
            if ((Clean(input.HeaderAccount) ?? "157") != d.Acc) throw new ErpException($"TK Có phải là {d.Acc} (TK của phiếu giao hàng {d.No}).");
            if ((input.PostingDate ?? input.VoucherDate).Date < d.Date) throw new ErpException($"{row}: ngày nhập lại trước ngày giao của {d.No} ({d.Date:dd'/'MM'/'yyyy}).");
            if (g.Sum(l => l.Quantity) > d.Qty - d.Used)
                throw new ErpException($"{row}: phiếu giao hàng {d.No} còn {d.Qty - d.Used:0.###} chưa lập hoá đơn, chưa nhập lại.");
        }
        return lines.Select(l => src[l.SourceLineId!.Value] is var d ? l with { WarehouseId = d.WarehouseId, OrderLineId = d.OrderLineId } : l).ToList();
    }

    /// <summary>
    /// Đơn vị quy đổi của dòng nhập (140): hệ số lấy theo danh mục đơn vị của mặt hàng (không tin hệ số gửi lên); đơn vị cơ bản → bỏ quy đổi;
    /// đơn vị lạ → lỗi. Dòng không chọn đơn vị giữ nguyên. Số lượng / đơn giá của dòng có đơn vị quy đổi là theo đơn vị đó.
    /// </summary>
    internal static async Task<List<TradeLineInput>> ResolveUnitsAsync(IDbConnection conn, IDbTransaction tx, int companyId, IReadOnlyList<TradeLineInput> lines,
        IReadOnlyDictionary<int, ItemInfo> items)
    {
        var withUom = lines.Where(l => !string.IsNullOrWhiteSpace(l.Uom)).Select(l => l.ItemId).Distinct().ToArray();
        if (withUom.Length == 0) return lines.ToList();
        var units = (await conn.QueryAsync<(int ItemId, string Unit, decimal Factor)>(
            "select item_id, unit, factor from item_units where company_id = @companyId and item_id = any(@withUom)", new { companyId, withUom }, tx))
            .ToDictionary(x => (x.ItemId, x.Unit.ToLowerInvariant()), x => x.Factor);
        return lines.Select((l, i) =>
        {
            if (string.IsNullOrWhiteSpace(l.Uom)) return l with { UomFactor = null, UomQuantity = null, UomPrice = null };
            var u = l.Uom.Trim();
            var it = items.TryGetValue(l.ItemId, out var x) ? x : null;
            if (it is not null && string.Equals(u, it.Unit, StringComparison.OrdinalIgnoreCase))
                return l with { Uom = null, UomFactor = null, Quantity = l.UomQuantity ?? l.Quantity, UnitPrice = l.UomPrice ?? l.UnitPrice, UomQuantity = null, UomPrice = null };
            if (!units.TryGetValue((l.ItemId, u.ToLowerInvariant()), out var f))
                throw new ErpException($"Dòng {i + 1}: mặt hàng {it?.Code} không có đơn vị tính \"{u}\" (khai ở danh mục mặt hàng › Đơn vị quy đổi).");
            // Quy ước: dòng có đơn vị quy đổi gửi số lượng / đơn giá theo đơn vị đó (ô quantity / unit_price) nếu không gửi riêng uom_quantity / uom_price.
            return l with { Uom = u, UomFactor = f, UomQuantity = l.UomQuantity ?? l.Quantity, UomPrice = l.UomPrice ?? l.UnitPrice };
        }).ToList();
    }

    private sealed record StoredLine(long Id, int LineNo, int ItemId, int? WarehouseId, int? ToWarehouseId, string? Description,
        decimal Quantity, decimal UnitPrice, decimal DiscountRate, decimal DiscountAmount, decimal? VatRate, string? Account,
        int? JobId, long? OrderLineId, long? SourceLineId, int? SourceOpeningId, decimal? CustomsValue, decimal? ImportRate, decimal ImportTax,
        decimal? ExciseRate, decimal ExciseTax, decimal EnvTax, decimal ImportVat, decimal? ExportRate, decimal ExportTax, int? StatCodeId,
        string? Uom, decimal? UomFactor, decimal? UomQty, decimal? UomPrice, long? DeliveryLineId, int? BinId, int? ToBinId, int? ExpenseItemId);

    private sealed record TradeHeader(long Id, string VoucherType, string VoucherNo, DateTime PostingDate, int? PartnerId, string? HeaderAccount,
        string Currency, decimal ExchangeRate, string? CostMethod, bool IsImport, bool PriceOnly = false, string? AllowanceAccount = null,
        int? RebateSettlementId = null, bool IsDelivery = false);

    private static async Task<TradeHeader> LoadHeader(IDbConnection conn, IDbTransaction tx, int companyId, long id, bool failFast = true)
    {
        // Chính phiên tính lại ghi lại chứng từ: không cần kiểm (RunningAsync bỏ khoá của chính phiên — chỉ tốn một lượt hỏi CSDL).
        if (failFast) await RecalcLock.FailFastWhileRecalcAsync(conn, tx, companyId);
        var h = await conn.QuerySingleOrDefaultAsync<TradeHeader>("""
            select id as "Id", voucher_type as "VoucherType", voucher_no as "VoucherNo", posting_date::timestamp as "PostingDate",
                   partner_id as "PartnerId", header_account as "HeaderAccount", currency as "Currency", exchange_rate as "ExchangeRate",
                   cost_method as "CostMethod", is_import as "IsImport", price_only as "PriceOnly", allowance_account as "AllowanceAccount",
                   rebate_settlement_id as "RebateSettlementId", is_delivery as "IsDelivery"
            from vouchers where id = @id and company_id = @companyId for update
            """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy chứng từ.", 404);
        if (!TradeTypes.IsTrade(h.VoucherType)) throw new ErpException("Đây không phải chứng từ mua, bán, kho.");
        return h;
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>
    /// Đơn giá vốn gần nhất của mặt hàng đến ngày (bút toán kho có số lượng và giá trị gần nhất, trừ chính chứng từ; không có thì tồn đầu kỳ) — dùng khi kho
    /// đã hết mà phải định giá hàng nhập lại; không có gì thì giá mua khai báo.
    /// </summary>
    private static async Task<decimal> LastUnitCostAsync(IDbConnection conn, IDbTransaction tx, int companyId, ItemInfo item, int? wh, DateTime date, long voucherId)
        => await conn.ExecuteScalarAsync<decimal?>("""
            select coalesce(
                (select round((value_in + value_out) / (qty_in + qty_out), 4) from stock_entries
                 where company_id = @companyId and item_id = @itemId and (@wh::int is null or warehouse_id = @wh) and posting_date <= @date::date
                   and voucher_id <> @voucherId and qty_in + qty_out > 0 and value_in + value_out > 0
                 order by posting_date desc, id desc limit 1),
                (select round(sum(value) / sum(quantity), 4) from item_openings
                 where company_id = @companyId and item_id = @itemId and (@wh::int is null or warehouse_id = @wh) having sum(quantity) > 0))
            """, new { companyId, itemId = item.Id, wh, date, voucherId }, tx) ?? item.PurchasePrice;
}
