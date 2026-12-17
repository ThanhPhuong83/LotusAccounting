using System.Data;
using ClosedXML.Excel;
using Dapper;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Tuỳ chọn đơn vị: kỳ kê khai GTGT, thuế suất TNDN, ngưỡng thanh toán không dùng tiền mặt / chi tiền mặt lớn, số ngày nháp tồn, ngày lễ.</summary>
/// <param name="PayrollPayDay">Ngày trả lương hằng tháng (lương tháng M trả ngày này của tháng M + 1).</param>
/// <param name="FxRateMode">transaction = tỷ giá giao dịch (chênh lệch ở đánh giá cuối kỳ); book = tỷ giá ghi sổ (chênh lệch ghi ngay 515 / 635).</param>
/// <param name="AdvanceDays">Số ngày hoàn ứng mặc định của khoản tạm ứng (TK 141) không ghi hạn trên chứng từ.</param>
/// <param name="PrepayDays">Số ngày nhà cung cấp phải giao hàng / xuất hoá đơn cho khoản trả trước (dư Nợ 331) không ghi hạn trên chứng từ trả tiền.</param>
/// <param name="AttachmentQuotaMb">Hạn mức tổng dung lượng tệp đính kèm của đơn vị (MB); null = không giới hạn.</param>
/// <param name="CitPrepayMinPercent">Tỷ lệ tối thiểu (%) số thuế TNDN tạm nộp 4 quý so với số phải nộp theo quyết toán năm — thiếu thì phần thiếu tính
/// tiền chậm nộp từ sau hạn tạm nộp quý 4 (mặc định 80%).</param>
/// <param name="CustomerPrepayDays">Số ngày phải giao hàng / xuất hoá đơn cho khoản khách hàng trả trước (dư Có 131) không ghi hạn trên chứng từ thu.</param>
/// <param name="RebateSaleAccount">TK ghi Nợ khoản chiết khấu thương mại theo doanh số cho khách hàng (157); trống = chưa quyết toán bên bán được.</param>
/// <param name="RebateAccrualDebit">Trích trước chiết khấu thương mại bên bán hằng tháng: TK Nợ / TK Có (157); trống cả hai = không trích trước.</param>
/// <param name="QcOnPurchase">Kiểm tra chất lượng khi nhập (158) — mặt hàng phải kiểm của: hoá đơn mua / nhập kho từ nhà cung cấp / thành phẩm nhập từ
/// sản xuất / hàng bán bị trả lại.</param>
/// <param name="QcPendingAvailable">Hàng chờ kiểm tính vào tồn dùng được khi kiểm khả năng đáp ứng đơn bán / hoạch định vật tư (vẫn không xuất được).</param>
/// <param name="LotNoPrefix">Mẫu số lô tự sinh (159) cho mặt hàng theo dõi lô khi phiếu nhập để trống số lô: tiền tố + phần ngày nhập (<paramref name="LotNoDate"/>:
/// none / yy / yyyy / yyMM / yyyyMM / yyMMdd) + số tự tăng <paramref name="LotNoDigits"/> chữ số.</param>
/// <param name="CompletionReceipt">Nhập kho thành phẩm ngay khi báo hoàn thành lệnh sản xuất theo giá tạm tính (242); tắt = nhập ngày cuối tháng khi tính giá thành.</param>
/// <param name="CompletionPrice">Nguồn giá tạm tính gợi ý: standard = giá thành định mức trước, last = giá thành thực tế gần nhất trước.</param>
/// <param name="ContractorTaxPeriod">Khai, nộp thuế nhà thầu nước ngoài (243): D = từng lần phát sinh (hạn ngày thứ 10), M = đã đăng ký khai theo tháng (hạn ngày 20 tháng sau).</param>
/// <param name="LaborExcessRate">% giờ công vượt giờ chuẩn còn coi là bình thường (273); như MaterialExcessRate.</param>
/// <param name="MaterialExcessRate">% vật tư dùng vượt định mức còn coi là bình thường (266); trống = không gợi ý khi tính giá thành. Khi lưu: trống = giữ, số âm = bỏ khai.</param>
public sealed record CompanySettings(string VatPeriod, decimal CitRate, decimal NoncashThreshold, decimal LargeCashThreshold, int DraftAgeDays, List<DateTime> Holidays,
    int PayrollPayDay = 10, string FxRateMode = "transaction", int AdvanceDays = 30, int PrepayDays = 30, int? AttachmentQuotaMb = null,
    decimal CitPrepayMinPercent = 80, int CustomerPrepayDays = 30, int ExpiryWarnDays = 30, bool InvoiceMatch = false, decimal MatchPricePercent = 0,
    decimal MatchQtyPercent = 0, bool AtpCheck = true, int AtpWarnDays = 7, string? RebateSaleAccount = null, string? RebateAccrualDebit = null,
    string? RebateAccrualCredit = null, bool QcOnPurchase = true, bool QcOnReceipt = true, bool QcOnProduction = true, bool QcOnReturn = true,
    bool QcPendingAvailable = false, string LotNoPrefix = "L", string LotNoDate = "yyMM", int LotNoDigits = 4,
    bool CompletionReceipt = false, string CompletionPrice = "standard", string ContractorTaxPeriod = "D", string ScanAi = "off", decimal? MaterialExcessRate = null, decimal? LaborExcessRate = null)
{
    /// <summary>Hạn mặc định cho số trả trước / nhận trước theo TK công nợ: phải thu (13x: 131, 136, 138) — đối tượng trả trước cho mình,
    /// theo số ngày khách trả trước; phải trả (331…) — trả trước NCC.</summary>
    public int PrepayDaysFor(string account) => account.StartsWith("13") ? CustomerPrepayDays : PrepayDays;

    public static readonly CompanySettings Default = new("M", 20, 5_000_000, 20_000_000, 30, []);
}

public sealed record CompanySettingsInput(string? VatPeriod, decimal? CitRate, decimal? NoncashThreshold, decimal? LargeCashThreshold, int? DraftAgeDays, List<DateTime>? Holidays,
    int? PayrollPayDay = null, string? FxRateMode = null, int? AdvanceDays = null, int? PrepayDays = null, int? AttachmentQuotaMb = null,
    decimal? CitPrepayMinPercent = null, int? CustomerPrepayDays = null, int? ExpiryWarnDays = null, bool? InvoiceMatch = null, decimal? MatchPricePercent = null,
    decimal? MatchQtyPercent = null, bool? AtpCheck = null, int? AtpWarnDays = null, string? RebateSaleAccount = null, string? RebateAccrualDebit = null,
    string? RebateAccrualCredit = null, bool? QcOnPurchase = null, bool? QcOnReceipt = null, bool? QcOnProduction = null, bool? QcOnReturn = null,
    bool? QcPendingAvailable = null, string? LotNoPrefix = null, string? LotNoDate = null, int? LotNoDigits = null,
    bool? CompletionReceipt = null, string? CompletionPrice = null, string? ContractorTaxPeriod = null, string? ScanAi = null, decimal? MaterialExcessRate = null, decimal? LaborExcessRate = null);

/// <summary>Hệ thống: tuỳ chọn đơn vị, nhật ký hệ thống (thao tác + đăng nhập), sao lưu dữ liệu đơn vị ra Excel.</summary>
public static class SystemExtraEndpoints
{
    private sealed record SettingsRow(string VatPeriod, decimal CitRate, decimal NoncashThreshold, decimal LargeCashThreshold, int DraftAgeDays, int PayrollPayDay,
        string FxRateMode, int AdvanceDays, int PrepayDays, int? AttachmentQuotaMb, decimal CitPrepayMinPercent, int CustomerPrepayDays, int ExpiryWarnDays,
        bool InvoiceMatch, decimal MatchPricePercent, decimal MatchQtyPercent, bool AtpCheck, int AtpWarnDays, string? RebateSaleAccount, string? RebateAccrualDebit,
        string? RebateAccrualCredit, bool QcOnPurchase, bool QcOnReceipt, bool QcOnProduction, bool QcOnReturn, bool QcPendingAvailable,
        string LotNoPrefix, string LotNoDate, int LotNoDigits, bool CompletionReceipt, string CompletionPrice, string ContractorTaxPeriod, string ScanAi, decimal? MaterialExcessRate, decimal? LaborExcessRate);

    internal static async Task<CompanySettings> SettingsAsync(IDbConnection conn, int companyId)
    {
        var r = await conn.QuerySingleOrDefaultAsync<SettingsRow>("""
            select vat_period as "VatPeriod", cit_rate as "CitRate", noncash_threshold as "NoncashThreshold", large_cash_threshold as "LargeCashThreshold",
                   draft_age_days as "DraftAgeDays", payroll_pay_day as "PayrollPayDay", fx_rate_mode as "FxRateMode", advance_days as "AdvanceDays",
                   prepay_days as "PrepayDays", attachment_quota_mb as "AttachmentQuotaMb", cit_prepay_min_percent as "CitPrepayMinPercent",
                   customer_prepay_days as "CustomerPrepayDays", expiry_warn_days as "ExpiryWarnDays", invoice_match as "InvoiceMatch",
                   match_price_percent as "MatchPricePercent", match_qty_percent as "MatchQtyPercent", atp_check as "AtpCheck",
                   atp_warn_days as "AtpWarnDays", rebate_sale_account as "RebateSaleAccount", rebate_accrual_debit as "RebateAccrualDebit",
                   rebate_accrual_credit as "RebateAccrualCredit", qc_on_purchase as "QcOnPurchase", qc_on_receipt as "QcOnReceipt",
                   qc_on_production as "QcOnProduction", qc_on_return as "QcOnReturn", qc_pending_available as "QcPendingAvailable",
                   lot_no_prefix as "LotNoPrefix", lot_no_date as "LotNoDate", lot_no_digits as "LotNoDigits",
                   completion_receipt as "CompletionReceipt", completion_price as "CompletionPrice",
                   contractor_tax_period::text as "ContractorTaxPeriod", scan_ai as "ScanAi", material_excess_rate as "MaterialExcessRate", labor_excess_rate as "LaborExcessRate"
            from company_settings where company_id = @companyId
            """, new { companyId });
        if (r is null) return CompanySettings.Default;
        var holidays = (await conn.QueryAsync<DateTime>(
            "select d::timestamp from company_settings, unnest(holidays) d where company_id = @companyId order by d", new { companyId })).ToList();
        return new CompanySettings(r.VatPeriod, r.CitRate, r.NoncashThreshold, r.LargeCashThreshold, r.DraftAgeDays, holidays, r.PayrollPayDay, r.FxRateMode,
            r.AdvanceDays, r.PrepayDays, r.AttachmentQuotaMb, r.CitPrepayMinPercent, r.CustomerPrepayDays, r.ExpiryWarnDays, r.InvoiceMatch, r.MatchPricePercent,
            r.MatchQtyPercent, r.AtpCheck, r.AtpWarnDays, r.RebateSaleAccount, r.RebateAccrualDebit, r.RebateAccrualCredit,
            r.QcOnPurchase, r.QcOnReceipt, r.QcOnProduction, r.QcOnReturn, r.QcPendingAvailable, r.LotNoPrefix, r.LotNoDate, r.LotNoDigits,
            r.CompletionReceipt, r.CompletionPrice, r.ContractorTaxPeriod, r.ScanAi, r.MaterialExcessRate, r.LaborExcessRate);
    }

    private static string QcText(bool purchase, bool receipt, bool production, bool ret)
    {
        var parts = new List<string>();
        if (purchase) parts.Add("hoá đơn mua");
        if (receipt) parts.Add("nhập kho từ NCC");
        if (production) parts.Add("thành phẩm sản xuất");
        if (ret) parts.Add("hàng bán trả lại");
        return parts.Count == 0 ? "không" : string.Join(", ", parts);
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/system").RequireAuthorization().CompanyScope();

        g.MapGet("/settings", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await SettingsAsync(conn, ctx.CompanyId()));
        }).ScopeAware();

        g.MapPut("/settings", async (HttpContext ctx, Db db, CompanySettingsInput i) =>
        {
            var cur = CompanySettings.Default;
            var vat = (i.VatPeriod ?? cur.VatPeriod).Trim().ToUpperInvariant();
            if (vat is not ("M" or "Q")) throw new ErpException("Kỳ kê khai GTGT phải là tháng (M) hoặc quý (Q).");
            var cit = i.CitRate ?? cur.CitRate;
            if (cit is <= 0 or > 50) throw new ErpException("Thuế suất TNDN từ trên 0 đến 50%.");
            var noncash = i.NoncashThreshold ?? cur.NoncashThreshold;
            var largeCash = i.LargeCashThreshold ?? cur.LargeCashThreshold;
            if (noncash <= 0 || largeCash <= 0) throw new ErpException("Ngưỡng tiền phải lớn hơn 0.");
            var draft = i.DraftAgeDays ?? cur.DraftAgeDays;
            if (draft is < 1 or > 365) throw new ErpException("Số ngày chứng từ nháp tồn từ 1 đến 365.");
            var holidays = (i.Holidays ?? []).Select(d => d.Date).Distinct().OrderBy(d => d).ToArray();
            if (holidays.Length > 100) throw new ErpException("Tối đa 100 ngày lễ.");
            var payDay = i.PayrollPayDay ?? cur.PayrollPayDay;
            if (payDay is < 1 or > 31) throw new ErpException("Ngày trả lương từ 1 đến 31.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            // Tỷ giá ghi sổ, số ngày hoàn ứng, số ngày giao hàng cho khoản trả trước: trống = giữ giá trị đang dùng.
            var saved = await SettingsAsync(conn, companyId);
            var fxMode = (i.FxRateMode ?? saved.FxRateMode).Trim().ToLowerInvariant();
            if (fxMode is not ("transaction" or "book")) throw new ErpException("Cách ghi tỷ giá phải là tỷ giá giao dịch (transaction) hoặc tỷ giá ghi sổ (book).");
            var advanceDays = i.AdvanceDays ?? saved.AdvanceDays;
            if (advanceDays is < 1 or > 365) throw new ErpException("Số ngày hoàn ứng tạm ứng từ 1 đến 365.");
            var prepayDays = i.PrepayDays ?? saved.PrepayDays;
            if (prepayDays is < 1 or > 365) throw new ErpException("Số ngày nhà cung cấp giao hàng / xuất hoá đơn cho khoản trả trước từ 1 đến 365.");
            // Hạn mức dung lượng tệp: trống = giữ, 0 = không giới hạn.
            var quotaMb = i.AttachmentQuotaMb is int q ? (q == 0 ? null : q) : saved.AttachmentQuotaMb;
            if (quotaMb is < 1 or > 1_048_576) throw new ErpException("Hạn mức dung lượng tệp đính kèm từ 1 MB đến 1.048.576 MB (1 TB); 0 = không giới hạn.");
            var citMin = i.CitPrepayMinPercent ?? saved.CitPrepayMinPercent;
            if (citMin is < 0 or > 100) throw new ErpException("Tỷ lệ tạm nộp TNDN tối thiểu từ 0 đến 100%.");
            var custPrepay = i.CustomerPrepayDays ?? saved.CustomerPrepayDays;
            if (custPrepay is < 1 or > 365) throw new ErpException("Số ngày giao hàng / xuất hoá đơn cho khoản khách trả trước từ 1 đến 365.");
            var expiryWarn = i.ExpiryWarnDays ?? saved.ExpiryWarnDays;
            if (expiryWarn is < 1 or > 365) throw new ErpException("Số ngày báo trước lô sắp hết hạn dùng từ 1 đến 365.");
            // Đối chiếu hoá đơn mua với đơn mua (154): trống = giữ. Áp dụng cho hoá đơn lưu / ghi sổ từ nay (hoá đơn cũ không tính lại).
            var match = i.InvoiceMatch ?? saved.InvoiceMatch;
            var matchPrice = i.MatchPricePercent ?? saved.MatchPricePercent;
            var matchQty = i.MatchQtyPercent ?? saved.MatchQtyPercent;
            Domain.InvoiceMatch.ValidateTolerance(matchPrice, matchQty);
            // Khả năng đáp ứng đơn bán (156): trống = giữ.
            var atp = i.AtpCheck ?? saved.AtpCheck;
            var atpDays = i.AtpWarnDays ?? saved.AtpWarnDays;
            if (atpDays is < 0 or > 90) throw new ErpException("Số ngày nhắc đơn bán không đủ hàng từ 0 đến 90.");
            // Chiết khấu thương mại theo doanh số (157): null = giữ, chuỗi rỗng = bỏ chọn. TK phải là TK chi tiết đang dùng của đơn vị.
            static string? Acc(string? input, string? keep) => input is null ? keep : string.IsNullOrWhiteSpace(input) ? null : input.Trim();
            var rebateSale = Acc(i.RebateSaleAccount, saved.RebateSaleAccount);
            var accrualDebit = Acc(i.RebateAccrualDebit, saved.RebateAccrualDebit);
            var accrualCredit = Acc(i.RebateAccrualCredit, saved.RebateAccrualCredit);
            if ((accrualDebit is null) != (accrualCredit is null))
                throw new ErpException("Trích trước chiết khấu thương mại: chọn đủ TK Nợ và TK Có (để trống cả hai = không trích trước).");
            if (accrualDebit is not null && accrualDebit == accrualCredit) throw new ErpException("Trích trước chiết khấu thương mại: TK Nợ và TK Có phải khác nhau.");
            var accounts = await VoucherService.LoadAccounts(conn, null!, companyId);
            foreach (var (a, label) in new[] { (rebateSale, "chiết khấu thương mại bên bán"), (accrualDebit, "Nợ trích trước chiết khấu"), (accrualCredit, "Có trích trước chiết khấu") })
                if (a is not null && (!accounts.TryGetValue(a, out var acc) || !acc.IsDetail || !acc.IsActive))
                    throw new ErpException($"TK {label} {a} không có trong hệ thống tài khoản hoặc không phải TK chi tiết đang dùng.");
            // Kiểm tra chất lượng khi nhập (158): trống = giữ. Áp dụng cho phiếu nhập ghi sổ / sửa từ nay (phiếu đã ghi sổ không tự lập phiếu kiểm).
            var qcPurchase = i.QcOnPurchase ?? saved.QcOnPurchase;
            var qcReceipt = i.QcOnReceipt ?? saved.QcOnReceipt;
            var qcProduction = i.QcOnProduction ?? saved.QcOnProduction;
            var qcReturn = i.QcOnReturn ?? saved.QcOnReturn;
            var qcPendingOk = i.QcPendingAvailable ?? saved.QcPendingAvailable;
            // Mẫu số lô tự sinh (159): trống = giữ. Số đã sinh không đổi khi đổi mẫu.
            var lotPrefix = (i.LotNoPrefix ?? saved.LotNoPrefix).Trim().ToUpperInvariant();
            var lotDate = i.LotNoDate ?? saved.LotNoDate;
            var lotDigits = i.LotNoDigits ?? saved.LotNoDigits;
            Domain.LotNumbers.Validate(lotPrefix, lotDate, lotDigits);
            // Nhập kho thành phẩm khi báo hoàn thành (242): trống = giữ. Áp dụng cho lần báo hoàn thành từ nay.
            var compReceipt = i.CompletionReceipt ?? saved.CompletionReceipt;
            var compPrice = i.CompletionPrice ?? saved.CompletionPrice;
            var contractorPeriod = i.ContractorTaxPeriod ?? saved.ContractorTaxPeriod;
            if (contractorPeriod is not ("D" or "M")) throw new ErpException("Thuế nhà thầu khai theo từng lần phát sinh (D) hoặc theo tháng (M).");
            // Đọc ảnh phiếu bằng AI (247): trống = giữ.
            var scanAi = i.ScanAi ?? saved.ScanAi;
            var excessRate = i.MaterialExcessRate is decimal er ? (er < 0 ? null : er) : saved.MaterialExcessRate;
            if (excessRate is > 1000 || excessRate is decimal e2 && decimal.Round(e2, 2) != e2) throw new ErpException("Mức vật tư vượt định mức còn coi là bình thường từ 0 đến 1.000%, tối đa 2 số lẻ.");
            var laborRate = i.LaborExcessRate is decimal lr ? (lr < 0 ? null : lr) : saved.LaborExcessRate;
            if (laborRate is > 1000 || laborRate is decimal l2 && decimal.Round(l2, 2) != l2) throw new ErpException("Mức giờ công vượt giờ chuẩn còn coi là bình thường từ 0 đến 1.000%, tối đa 2 số lẻ.");
            if (scanAi is not ("off" or "local" or "any")) throw new ErpException("Đọc phiếu bằng AI: không dùng (off), chỉ AI trên máy chủ (local) hoặc cho gửi ra ngoài (any).");
            if (compPrice is not ("standard" or "last")) throw new ErpException("Nguồn giá tạm tính phải là giá thành định mức (standard) hoặc giá thành gần nhất (last).");
            await conn.ExecuteAsync("""
                insert into company_settings(company_id, vat_period, cit_rate, noncash_threshold, large_cash_threshold, draft_age_days, holidays, payroll_pay_day,
                    fx_rate_mode, advance_days, prepay_days, attachment_quota_mb, cit_prepay_min_percent, customer_prepay_days, expiry_warn_days, invoice_match, match_price_percent, match_qty_percent, atp_check, atp_warn_days, rebate_sale_account, rebate_accrual_debit, rebate_accrual_credit, qc_on_purchase, qc_on_receipt, qc_on_production, qc_on_return, qc_pending_available, lot_no_prefix, lot_no_date, lot_no_digits, completion_receipt, completion_price, contractor_tax_period, scan_ai, material_excess_rate, updated_by, updated_at)
                values (@companyId, @vat, @cit, @noncash, @largeCash, @draft, @holidays::date[], @payDay, @fxMode, @advanceDays, @prepayDays, @quotaMb, @citMin, @custPrepay, @expiryWarn, @match, @matchPrice, @matchQty, @atp, @atpDays, @rebateSale, @accrualDebit, @accrualCredit, @qcPurchase, @qcReceipt, @qcProduction, @qcReturn, @qcPendingOk, @lotPrefix, @lotDate, @lotDigits, @compReceipt, @compPrice, @contractorPeriod, @scanAi, @excessRate, @u, now())
                on conflict (company_id) do update set vat_period = excluded.vat_period, cit_rate = excluded.cit_rate,
                    noncash_threshold = excluded.noncash_threshold, large_cash_threshold = excluded.large_cash_threshold,
                    draft_age_days = excluded.draft_age_days, holidays = excluded.holidays, payroll_pay_day = excluded.payroll_pay_day,
                    fx_rate_mode = excluded.fx_rate_mode, advance_days = excluded.advance_days, prepay_days = excluded.prepay_days,
                    attachment_quota_mb = excluded.attachment_quota_mb, cit_prepay_min_percent = excluded.cit_prepay_min_percent,
                    customer_prepay_days = excluded.customer_prepay_days, expiry_warn_days = excluded.expiry_warn_days,
                    invoice_match = excluded.invoice_match, match_price_percent = excluded.match_price_percent, match_qty_percent = excluded.match_qty_percent,
                    atp_check = excluded.atp_check, atp_warn_days = excluded.atp_warn_days, rebate_sale_account = excluded.rebate_sale_account,
                    rebate_accrual_debit = excluded.rebate_accrual_debit, rebate_accrual_credit = excluded.rebate_accrual_credit,
                    qc_on_purchase = excluded.qc_on_purchase, qc_on_receipt = excluded.qc_on_receipt, qc_on_production = excluded.qc_on_production,
                    qc_on_return = excluded.qc_on_return, qc_pending_available = excluded.qc_pending_available,
                    lot_no_prefix = excluded.lot_no_prefix, lot_no_date = excluded.lot_no_date, lot_no_digits = excluded.lot_no_digits,
                    completion_receipt = excluded.completion_receipt, completion_price = excluded.completion_price,
                    contractor_tax_period = excluded.contractor_tax_period, scan_ai = excluded.scan_ai, material_excess_rate = excluded.material_excess_rate,
                    updated_by = excluded.updated_by, updated_at = now()
                """, new { companyId, vat, cit, noncash, largeCash, draft, holidays, payDay, fxMode, advanceDays, prepayDays, quotaMb, citMin, custPrepay, expiryWarn, match, matchPrice, matchQty, atp, atpDays, rebateSale, accrualDebit, accrualCredit, qcPurchase, qcReceipt, qcProduction, qcReturn, qcPendingOk, lotPrefix, lotDate, lotDigits, compReceipt, compPrice, contractorPeriod, scanAi, excessRate, u = ctx.UserId() });
            await conn.ExecuteAsync("update company_settings set labor_excess_rate = @laborRate where company_id = @companyId", new { laborRate, companyId });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", "settings", companyId,
                $"GTGT {vat}, TNDN {cit}% (tạm nộp tối thiểu {citMin:0.##}%), ngưỡng {noncash:0} / {largeCash:0}, nháp {draft} ngày, {holidays.Length} ngày lễ, trả lương ngày {payDay}, tỷ giá {fxMode}, hoàn ứng {advanceDays} ngày, trả trước {prepayDays} ngày, khách trả trước {custPrepay} ngày, báo hạn dùng trước {expiryWarn} ngày, đối chiếu hoá đơn mua {(match ? $"bật (giá {matchPrice:0.##}%, SL {matchQty:0.##}%)" : "tắt")}, kiểm tra đáp ứng đơn bán {(atp ? $"bật (nhắc trước {atpDays} ngày)" : "tắt")}, TK chiết khấu thương mại {rebateSale ?? "(chưa chọn)"}, trích trước chiết khấu {(accrualDebit is null ? "không" : $"Nợ {accrualDebit} / Có {accrualCredit}")}, kiểm tra chất lượng khi nhập: {QcText(qcPurchase, qcReceipt, qcProduction, qcReturn)}{(qcPendingOk ? " (hàng chờ kiểm tính vào tồn dùng được khi hoạch định)" : "")}, mẫu số lô {Domain.LotNumbers.Sample(lotPrefix, lotDate, lotDigits)}, nhập kho thành phẩm khi báo hoàn thành {(compReceipt ? $"bật (giá tạm tính: {(compPrice == "last" ? "giá thành gần nhất" : "định mức")})" : "tắt")}, thuế nhà thầu khai {(contractorPeriod == "M" ? "theo tháng" : "từng lần phát sinh")}, hạn mức tệp {(quotaMb is int m ? $"{m} MB" : "không giới hạn")}");
            return Results.Ok(await SettingsAsync(conn, companyId));
        }).RequirePerm(Perm.SysAdmin);

        // ---- Nhật ký hệ thống: thao tác của đơn vị đang chọn + đăng nhập (không gắn đơn vị).
        g.MapGet("/audit", async (HttpContext ctx, Db db, DateTime? from, DateTime? to, int? userId, string? entity, string? action, string? q) =>
        {
            var toDate = (to ?? DateTime.Today).Date;
            var fromDate = (from ?? toDate.AddDays(-30)).Date;
            if (fromDate > toDate) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            await using var conn = await db.OpenAsync();
            var p = new
            {
                companyId = ctx.CompanyId(), fromDate, toEnd = toDate.AddDays(1), userId,
                entity = string.IsNullOrWhiteSpace(entity) ? null : entity.Trim(), action = string.IsNullOrWhiteSpace(action) ? null : action.Trim(),
                q = string.IsNullOrWhiteSpace(q) ? null : q.Trim(),
            };
            const string Where = """
                where (a.company_id = @companyId or (a.company_id is null and a.entity = 'auth')) and a.at >= @fromDate and a.at < @toEnd
                  and (@userId::int is null or a.user_id = @userId) and (@entity::text is null or a.entity = @entity) and (@action::text is null or a.action = @action)
                  and (@q::text is null or a.detail ilike '%' || @q || '%' or a.entity_id ilike '%' || @q || '%')
                """;
            var rows = await conn.QueryAsync($"""
                select a.id, a.at, a.user_id, u.username, u.full_name, a.action, a.entity, a.entity_id, a.detail
                from audit_log a left join users u on u.id = a.user_id
                {Where}
                order by a.at desc, a.id desc limit 2000
                """, p);
            var total = await conn.ExecuteScalarAsync<long>($"select count(*) from audit_log a {Where}", p);
            var byUser = await conn.QueryAsync($"""
                select coalesce(u.full_name, u.username, '(không xác định)') as name, count(*) as count,
                       count(*) filter (where a.action = 'login') as logins, count(*) filter (where a.action = 'login_failed') as failed
                from audit_log a left join users u on u.id = a.user_id {Where} group by 1 order by 2 desc
                """, p);
            return Results.Ok(new { total, rows, by_user = byUser });
        }).RequirePerm(Perm.SysAdmin);

        // ---- Sao lưu dữ liệu đơn vị ra Excel: danh mục, số dư đầu kỳ, chứng từ, bút toán, dòng hàng.
        g.MapGet("/backup", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var company = await conn.QuerySingleAsync<(string Code, string Name, string? TaxCode, DateTime StartDate)>(
                "select code, name, tax_code, start_date::timestamp from companies where id = @companyId", new { companyId });
            var sheets = new (string Name, string Sql)[]
            {
                ("He thong TK", "select code as \"Mã TK\", name as \"Tên TK\", parent_code as \"TK cấp trên\", is_active as \"Đang dùng\" from accounts where company_id = @companyId order by code"),
                ("Doi tuong", """
                    select p.code as "Mã", p.name as "Tên", p.tax_code as "MST", p.address as "Địa chỉ", p.phone as "Điện thoại", p.email as "Email",
                           p.is_customer as "Khách hàng", p.is_supplier as "Nhà cung cấp", p.is_employee as "Nhân viên", p.bank_account_no as "Số TK NH",
                           p.bank_name as "Ngân hàng", p.payment_terms_days as "Hạn nợ (ngày)", p.credit_limit as "Hạn mức nợ", p.is_active as "Đang dùng"
                    from partners p where p.company_id = @companyId order by p.code
                    """),
                ("Mat hang", """
                    select i.code as "Mã", i.name as "Tên", i.unit as "ĐVT", i.item_type as "Loại", g.code as "Nhóm", i.vat_rate as "Thuế suất",
                           i.sale_price as "Giá bán", i.purchase_price as "Giá mua", i.min_stock as "Tồn tối thiểu", i.max_stock as "Tồn tối đa",
                           i.cost_method as "Tính giá", i.is_active as "Đang dùng"
                    from items i left join item_groups g on g.id = i.group_id where i.company_id = @companyId order by i.code
                    """),
                ("Kho", "select code as \"Mã kho\", name as \"Tên kho\", is_active as \"Đang dùng\" from warehouses where company_id = @companyId order by code"),
                ("Vu viec", """
                    select code as "Mã", name as "Tên", status as "Trạng thái", contract_value as "Giá trị HĐ", start_date::timestamp as "Bắt đầu",
                           end_date::timestamp as "Kết thúc" from jobs where company_id = @companyId order by code
                    """),
                ("So du dau ky", """
                    select o.account as "TK", p.code as "Đối tượng", o.debit as "Dư Nợ", o.credit as "Dư Có", o.currency as "Loại tiền",
                           j.code as "Vụ việc", s.code as "Mã thống kê", e.code as "Khoản mục phí"
                    from opening_balances o left join partners p on p.id = o.partner_id left join jobs j on j.id = o.job_id
                    left join stat_codes s on s.id = o.stat_code_id left join expense_items e on e.id = o.expense_item_id where o.company_id = @companyId order by o.account, p.code
                    """),
                ("Ton dau ky", """
                    select i.code as "Mặt hàng", w.code as "Kho", o.quantity as "Số lượng", o.value as "Giá trị", o.lot_no as "Số lô"
                    from item_openings o join items i on i.id = o.item_id join warehouses w on w.id = o.warehouse_id where o.company_id = @companyId order by i.code, w.code
                    """),
                ("Chung tu", """
                    select v.voucher_type as "Loại", v.voucher_no as "Số", v.voucher_date::timestamp as "Ngày", v.posting_date::timestamp as "Ngày hạch toán",
                           p.code as "Đối tượng", coalesce(v.partner_name, p.name) as "Tên đối tượng", v.description as "Diễn giải", v.currency as "Tiền",
                           v.exchange_rate as "Tỷ giá", v.total_amount_vnd as "Tổng VND", v.invoice_series as "Ký hiệu HĐ", v.invoice_no as "Số HĐ", v.status as "Trạng thái"
                    from vouchers v left join partners p on p.id = v.partner_id where v.company_id = @companyId order by v.posting_date, v.voucher_no
                    """),
                ("But toan", """
                    select v.voucher_no as "Số CT", v.posting_date::timestamp as "Ngày", l.line_no as "Dòng", l.debit_account as "TK Nợ", l.credit_account as "TK Có",
                           l.amount as "Số tiền", l.amount_vnd as "Số tiền VND", p.code as "Đối tượng", j.code as "Vụ việc", l.description as "Diễn giải"
                    from voucher_lines l join vouchers v on v.id = l.voucher_id left join partners p on p.id = l.partner_id left join jobs j on j.id = l.job_id
                    where v.company_id = @companyId order by v.posting_date, v.voucher_no, l.line_no
                    """),
                ("Dong hang", """
                    select v.voucher_no as "Số CT", t.line_no as "Dòng", i.code as "Mặt hàng", w.code as "Kho", t.quantity as "Số lượng", t.unit_price as "Đơn giá",
                           t.amount as "Thành tiền", t.discount_amount as "Chiết khấu", t.vat_rate as "Thuế suất", t.vat_amount as "Tiền thuế", t.cost_amount as "Giá vốn"
                    from trade_lines t join vouchers v on v.id = t.voucher_id join items i on i.id = t.item_id left join warehouses w on w.id = t.warehouse_id
                    where v.company_id = @companyId order by v.posting_date, v.voucher_no, t.line_no
                    """),
            };
            using var wb = new XLWorkbook();
            var info = wb.Worksheets.Add("Thong tin");
            info.Cell(1, 1).Value = "Sao lưu dữ liệu đơn vị";
            info.Cell(1, 1).Style.Font.Bold = true;
            info.Cell(2, 1).Value = "Đơn vị"; info.Cell(2, 2).Value = $"{company.Code} — {company.Name}";
            info.Cell(3, 1).Value = "Mã số thuế"; info.Cell(3, 2).Value = company.TaxCode ?? "";
            info.Cell(4, 1).Value = "Ngày bắt đầu"; info.Cell(4, 2).Value = company.StartDate; info.Cell(4, 2).Style.DateFormat.Format = "dd/MM/yyyy";
            info.Cell(5, 1).Value = "Thời điểm sao lưu"; info.Cell(5, 2).Value = DateTime.Now; info.Cell(5, 2).Style.DateFormat.Format = "dd/MM/yyyy HH:mm";
            var row = 7;
            info.Cell(row++, 1).Value = "Trang tính";
            foreach (var (name, sql) in sheets)
            {
                using var reader = await conn.ExecuteReaderAsync(sql, new { companyId });
                var dt = new DataTable();
                dt.Load(reader);
                if (dt.Rows.Count > Excel.MaxRows) throw new ErpException($"Trang {name} có {dt.Rows.Count:N0} dòng, vượt giới hạn {Excel.MaxRows:N0}.");
                var ws = wb.Worksheets.Add(name);
                if (dt.Columns.Count > 0) ws.Cell(1, 1).InsertTable(dt, name.Replace(" ", ""), true);
                ws.SheetView.FreezeRows(1);
                ws.Columns().AdjustToContents(1, Math.Min(dt.Rows.Count + 1, 200), 8, 60);
                info.Cell(row, 1).Value = name; info.Cell(row++, 2).Value = dt.Rows.Count;
            }
            info.Columns().AdjustToContents();
            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "export", "backup", companyId, $"{ms.Length / 1024:N0} KB");
            return Results.File(ms.ToArray(), Excel.ContentType, $"Sao_luu_{company.Code}_{DateTime.Now:yyyyMMdd_HHmm}.xlsx");
        }).RequirePerm(Perm.SysAdmin).DataExport(ExportKind.Data);
    }
}
