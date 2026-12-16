using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record CitInput(int Year, int Quarter, decimal? Rate);

/// <summary>
/// Thuế: đối chiếu thuế GTGT trên sổ cái với bảng kê, thuế TNDN tạm tính theo quý (lập bút toán Nợ 8211 / Có 3334), hoá đơn mua vào từ ngưỡng
/// phải thanh toán không dùng tiền mặt mới được khấu trừ, lịch hạn nộp tờ khai / tiền thuế.
/// </summary>
public static class TaxExtraEndpoints
{
    private sealed record GlVat(long VoucherId, string VoucherType, string VoucherNo, DateTime VoucherDate, string? Description, decimal Vat);
    private sealed record Purchase(long Id, string VoucherNo, DateTime VoucherDate, string? InvoiceNo, DateTime? InvoiceDate, string? PartnerName,
        string? TaxCode, string? HeaderAccount, decimal Total, decimal Vat, string VoucherType, DateTime PostingDate);
    /// <summary>Phần của một hoá đơn chi phí mua chịu: DebtId = chứng từ mang công nợ (hoá đơn mua gốc nếu là chứng từ nhận hoá đơn).</summary>
    private sealed record CreditPiece(long Id, string VoucherNo, DateTime VoucherDate, string? InvoiceNo, DateTime? InvoiceDate, string? PartnerName,
        string? TaxCode, decimal Total, decimal Vat, string VoucherType, DateTime PostingDate, string Account, int? PartnerId, long DebtId);
    private sealed record PartnerPaid(long InvoiceId, string Account, int PartnerId, string PayType, string? PayNo, decimal Amount);
    /// <param name="Advance">Trả qua tạm ứng của nhân viên (Có 141): phải xem chứng từ nhân viên trả người bán.</param>
    private sealed record Settled(decimal Bank, decimal Cash, decimal Other, decimal Unpaid, List<string> PayNos, decimal Advance = 0);

    /// <summary>
    /// Bảng kê 01/TNDN: (1) hoá đơn mua hàng (MH, không nhập khẩu) không có số hoá đơn — dòng hàng và chi phí mua của cùng người bán; (2) chứng từ chi phí
    /// mua (CP) không có số hoá đơn; (3) phiếu chi / giấy báo nợ / phiếu kế toán ghi Nợ hàng tồn kho, tài sản, chi phí (15x, 21x, 24x, 6xx, 811) cho đối
    /// tượng là cá nhân (danh mục có số CCCD), chứng từ không kê hoá đơn ở dòng nào. Chỉ chứng từ đã ghi sổ.
    /// </summary>
    private static async Task<List<NoInvoiceLine>> NoInvoiceAsync(System.Data.IDbConnection conn, int companyId, DateTime from, DateTime to)
        => (await conn.QueryAsync<NoInvoiceLine>("""
            select "VoucherId", "VoucherType", "VoucherNo", "VoucherDate", "Seller", "Address", "IdNo", "Item", "Quantity", "UnitPrice", "Amount", "Note" from (
                select v.id as "VoucherId", v.voucher_type as "VoucherType", v.voucher_no as "VoucherNo", v.voucher_date::timestamp as "VoucherDate",
                       coalesce(nullif(trim(v.partner_name), ''), p.name) as "Seller", coalesce(nullif(trim(v.partner_address), ''), p.address) as "Address",
                       coalesce(nullif(trim(p.id_card_no), ''), nullif(trim(p.tax_code), '')) as "IdNo",
                       coalesce(nullif(trim(t.description), ''), i.name) as "Item", t.quantity as "Quantity",
                       round(t.unit_price * v.exchange_rate, 2) as "UnitPrice",
                       coalesce(t.net_vnd, t.amount - coalesce(t.discount_amount, 0)) + coalesce(t.vat_vnd, 0) as "Amount", v.description as "Note",
                       t.line_no as ord
                from vouchers v
                join trade_lines t on t.voucher_id = v.id
                left join items i on i.id = t.item_id
                left join partners p on p.id = v.partner_id
                where v.company_id = @companyId and v.voucher_type = 'MH' and v.status = 'posted' and not coalesce(v.is_import, false)
                  and not v.invoice_later -- hàng về trước, hoá đơn về sau: có hoá đơn
                  and coalesce(trim(v.invoice_no), '') = '' and v.voucher_date between @from and @to
                union all
                -- Chi phí mua: trên hoá đơn MH không số hoá đơn (cùng người bán) và chứng từ CP không số hoá đơn.
                select v.id, v.voucher_type, v.voucher_no, v.voucher_date::timestamp,
                       coalesce(nullif(trim(v.partner_name), ''), p.name), coalesce(nullif(trim(v.partner_address), ''), p.address),
                       coalesce(nullif(trim(p.id_card_no), ''), nullif(trim(p.tax_code), '')),
                       coalesce(nullif(trim(c.description), ''), v.description), null::numeric, null::numeric,
                       c.amount + coalesce(c.vat_amount, 0), v.description, 1000 + c.line_no
                from vouchers v
                join trade_costs c on c.voucher_id = v.id
                left join partners p on p.id = v.partner_id
                where v.company_id = @companyId and v.status = 'posted' and coalesce(trim(v.invoice_no), '') = '' and v.voucher_date between @from and @to
                  and ((v.voucher_type = 'CP') or (v.voucher_type = 'MH' and not coalesce(v.is_import, false) and not v.invoice_later
                       and (c.partner_id is null or c.partner_id = v.partner_id)))
                union all
                -- Trả thẳng cho cá nhân (đối tượng có số CCCD) không có hoá đơn.
                select v.id, v.voucher_type, v.voucher_no, v.voucher_date::timestamp,
                       p.name, p.address, nullif(trim(p.id_card_no), ''),
                       coalesce(nullif(trim(l.description), ''), v.description), null::numeric, null::numeric, l.amount_vnd, v.description, l.line_no
                from vouchers v
                join voucher_lines l on l.voucher_id = v.id
                join partners p on p.id = coalesce(l.partner_id, v.partner_id)
                where v.company_id = @companyId and v.status = 'posted' and v.voucher_type in ('PC', 'BN', 'PK')
                  and v.voucher_date between @from and @to and coalesce(trim(p.id_card_no), '') <> ''
                  and l.debit_account ~ '^(15|21|24|6|811)' and l.vat_rate is null and not l.fx_adjust
                  -- Chứng từ có kê hoá đơn ở bất kỳ dòng nào (dòng thuế GTGT) là mua có hoá đơn.
                  and not exists (select 1 from voucher_lines h where h.voucher_id = v.id and coalesce(trim(h.invoice_no), '') <> '')
            ) x
            order by "VoucherDate", "VoucherNo", ord
            """, new { companyId, from, to })).ToList();

    internal sealed record VatMonth(string Side, int Year, int Month, decimal ListVat, decimal GlVat);
    internal sealed record VatIssue(string Side, long VoucherId, string VoucherType, string VoucherNo, DateTime VoucherDate, string? Description, decimal ListVat, decimal GlVat, string Reason);

    /// <summary>So tiền thuế GTGT trên sổ cái với bảng kê mua vào, bán ra: theo tháng và từng chứng từ lệch.</summary>
    internal static async Task<(List<VatMonth> Months, List<VatIssue> Issues, decimal Paid)> VatReconcileAsync(System.Data.IDbConnection conn, int companyId, DateTime from, DateTime to)
    {
        var months = new List<VatMonth>();
        var issues = new List<VatIssue>();
        // Chứng từ nộp thuế GTGT không phải thuế đầu ra: cộng lại vào số sổ cái, báo riêng tổng đã nộp.
        var paid = await FinancialEndpoints.VatPaidAsync(conn, companyId, from, to);
        foreach (var side in new[] { "out", "in" })
        {
            var list = await FinancialEndpoints.VatRows(conn, companyId, side, from, to);
            var (acc, sign) = side == "out" ? ("33311%", "l.credit_account like @acc then l.amount_vnd when l.debit_account like @acc then -l.amount_vnd")
                : ("133%", "l.debit_account like @acc then l.amount_vnd when l.credit_account like @acc then -l.amount_vnd");
            var gl = (await conn.QueryAsync<GlVat>($"""
                select v.id as "VoucherId", v.voucher_type as "VoucherType", v.voucher_no as "VoucherNo", v.posting_date::timestamp as "VoucherDate",
                       v.description as "Description", sum(case when {sign} else 0 end) as "Vat"
                from vouchers v join voucher_lines l on l.voucher_id = v.id
                where v.company_id = @companyId and v.status = 'posted' and v.voucher_type not in ('KT', 'KC'{(side == "out" ? ", 'NT'" : "")})
                  and v.posting_date between @from::date and @to::date and (l.debit_account like @acc or l.credit_account like @acc)
                  -- Phiếu chuyển thuế không được khấu trừ khỏi TK 133 (244): không phải hoá đơn mua vào.
                  and not exists(select 1 from vat_nondeductible_vouchers n where n.voucher_id = v.id)
                group by v.id having sum(case when {sign} else 0 end) <> 0
                """, new { companyId, acc, from = from.Date, to = to.Date }))
                .Select(x => side == "out" && paid.TryGetValue(x.VoucherId, out var p) ? x with { Vat = x.Vat + p } : x).Where(x => x.Vat != 0).ToList();
            // Cả hai bên xếp tháng theo ngày hạch toán (bảng kê mang ngày chứng từ, có thể khác tháng).
            var postedOn = (await conn.QueryAsync<(long Id, DateTime Date)>("select id, posting_date::timestamp from vouchers where id = any(@ids)",
                new { ids = list.Select(x => x.VoucherId).Distinct().ToArray() })).ToDictionary(x => x.Id, x => x.Date);
            var listMonths = list.Select(x => (postedOn[x.VoucherId].Year, postedOn[x.VoucherId].Month, x.Vat)).ToList();
            var listBy = list.GroupBy(x => x.VoucherId).ToDictionary(g => g.Key, g => (Row: g.First(), Vat: g.Sum(x => x.Vat)));
            var glBy = gl.ToDictionary(x => x.VoucherId);
            foreach (var id in listBy.Keys.Union(glBy.Keys))
            {
                var lv = listBy.TryGetValue(id, out var l) ? l.Vat : 0;
                var gv = glBy.TryGetValue(id, out var g) ? g.Vat : 0;
                if (lv == gv) continue;
                issues.Add(new(side, id, g?.VoucherType ?? l.Row.VoucherType, g?.VoucherNo ?? l.Row.VoucherNo, g?.VoucherDate ?? l.Row.VoucherDate, g?.Description ?? l.Row.Description, lv, gv,
                    lv == 0 ? "Có hạch toán thuế nhưng không lên bảng kê" : gv == 0 ? "Có trên bảng kê nhưng sổ cái không có thuế" : "Tiền thuế sổ cái khác bảng kê"));
            }
            foreach (var m in listMonths.Select(x => (x.Year, x.Month)).Union(gl.Select(x => (x.VoucherDate.Year, x.VoucherDate.Month))))
                months.Add(new(side, m.Year, m.Month, listMonths.Where(x => x.Year == m.Year && x.Month == m.Month).Sum(x => x.Vat),
                    gl.Where(x => x.VoucherDate.Year == m.Year && x.VoucherDate.Month == m.Month).Sum(x => x.Vat)));
        }
        return (months, issues, paid.Values.Sum());
    }

    public static void Map(RouteGroupBuilder api)
    {
        var t = api.MapGroup("/tax").RequireAuthorization().CompanyScope();

        // ---- Đối chiếu GTGT: sổ cái (Có 33311 / Nợ 133, trừ khấu trừ và kết chuyển) với bảng kê, theo tháng và từng chứng từ lệch.
        t.MapGet("/vat-reconcile", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var r = await VatReconcileAsync(conn, companyId, from, to);
            return Results.Ok(new
            {
                months = r.Months.Select(m => new { side = m.Side, year = m.Year, month = m.Month, list_vat = m.ListVat, gl_vat = m.GlVat }),
                issues = r.Issues.Select(x => new
                {
                    side = x.Side, voucher_id = x.VoucherId, voucher_type = x.VoucherType, voucher_no = x.VoucherNo, voucher_date = x.VoucherDate, description = x.Description, list_vat = x.ListVat, gl_vat = x.GlVat,
                    diff = x.GlVat - x.ListVat, reason = x.Reason,
                }),
                vat_paid = r.Paid,
            });
        }).RequirePerm(Perm.ReportView);

        // ---- Thuế TNDN tạm tính theo quý: luỹ kế từ đầu năm (lợi nhuận kế toán trước thuế B02 chỉ tiêu 50) × thuế suất − số đã ghi nhận.
        t.MapGet("/cit", async (HttpContext ctx, Db db, int year, int quarter, decimal? rate) =>
            Results.Ok(await CitAsync(ctx, db, year, quarter, rate))).RequirePerm(Perm.ReportView);

        t.MapPost("/cit", async (HttpContext ctx, Db db, VoucherService vouchers, CitInput i) =>
        {
            var plan = await CitAsync(ctx, db, i.Year, i.Quarter, i.Rate);
            if (plan.ToRecord == 0) throw new ErpException("Số thuế TNDN tạm tính luỹ kế bằng số đã ghi nhận — không phải lập thêm.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var up = plan.ToRecord > 0;
            var amt = Math.Abs(plan.ToRecord);
            var desc = up ? $"Thuế TNDN tạm tính quý {i.Quarter}/{i.Year}" : $"Điều chỉnh giảm thuế TNDN tạm tính quý {i.Quarter}/{i.Year}";
            var vid = await vouchers.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), new VoucherInput("PK", null, plan.QuarterEnd, null, null, null, null, null,
                desc, "VND", 1, null, null, 0, true, [new(up ? "8211" : "3334", up ? "3334" : "8211", amt, desc, null, null)]));
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { id = vid, voucher_no = no, amount = amt, direction = up ? "up" : "down" });
        }).RequirePerm(Perm.VoucherPost);

        // ---- Hoá đơn mua vào từ ngưỡng (mặc định 5 triệu, gồm thuế): thanh toán bằng tiền mặt thì không được khấu trừ thuế GTGT đầu vào.
        t.MapGet("/noncash-payments", async (HttpContext ctx, Db db, DateTime from, DateTime to, decimal? threshold) =>
        {
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var min = threshold ?? (await SystemExtraEndpoints.SettingsAsync(conn, companyId)).NoncashThreshold;
            var rows = await NoncashAsync(conn, companyId, from.Date, to.Date, min);
            return Results.Ok(new { threshold = min, rows });
        }).RequirePerm(Perm.ReportView);

        // ---- Bảng kê thu mua hàng hoá, dịch vụ mua vào không có hoá đơn (mẫu 01/TNDN): hoá đơn mua hàng (MH) đã ghi sổ, không có số hoá đơn,
        // không phải hàng nhập khẩu, chưa huỷ; người bán lấy theo chứng từ (tên, địa chỉ ghi trên chứng từ) hoặc danh mục (số CCCD, không có thì MST).
        t.MapGet("/no-invoice-purchases", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            await using var conn = await db.OpenAsync();
            return Results.Ok(await NoInvoiceAsync(conn, ctx.CompanyId(), from.Date, to.Date));
        }).RequirePerm(Perm.ReportView);

        t.MapGet("/no-invoice-purchases/pdf", async (HttpContext ctx, Db db, DateTime from, DateTime to, string? place, string? buyer) =>
        {
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var lines = await NoInvoiceAsync(conn, companyId, from.Date, to.Date);
            var company = await conn.QuerySingleAsync<PrintCompany>("""
                select name as "Name", address as "Address", tax_code as "TaxCode", director as "Director", chief_accountant as "ChiefAccountant",
                       cashier as "Cashier" from companies where id = @companyId
                """, new { companyId });
            var pdf = VoucherPrint.NoInvoicePurchaseSheet(new NoInvoiceDoc(company, from.Date, to.Date, place?.Trim(), buyer?.Trim(), lines));
            return Results.File(pdf, Pdf.ContentType, $"Bang_ke_01TNDN_{from:yyyyMMdd}_{to:yyyyMMdd}.pdf");
        }).RequirePerm(Perm.ReportView).DataExport(ExportKind.Form);

        // ---- Lịch hạn nộp (Luật Quản lý thuế): GTGT / TNCN theo tháng hoặc quý, tạm nộp TNDN quý, quyết toán năm, BCTC, lệ phí môn bài (đến 2025);
        // tờ khai TTĐB / tài nguyên theo tháng khi đơn vị có phát sinh.
        t.MapGet("/calendar", async (HttpContext ctx, Db db, int? year, string? period) =>
        {
            var today = DateTime.Today;
            await using var conn = await db.OpenAsync();
            var s = await SystemExtraEndpoints.SettingsAsync(conn, ctx.CompanyId());
            var monthly = await MonthlyReturnsAsync(conn, ctx.CompanyId());
            return Results.Ok(Calendar(year ?? today.Year, (period ?? s.VatPeriod) == "Q", s.Holidays, monthly).Select(x => new
            {
                due_date = x.Due, kind = x.Kind, title = x.Title, days_left = (x.Due - today).Days,
            }));
        }).RequirePerm(Perm.ReportView);
    }

    internal sealed record NoncashRow(long VoucherId, string VoucherNo, DateTime VoucherDate, string? InvoiceNo, DateTime? InvoiceDate, string? PartnerName,
        string? TaxCode, decimal Total, decimal Vat, decimal PaidBank, decimal PaidCash, decimal PaidOther, decimal Unpaid, string Status, string Payments, decimal VatAtRisk,
        string VoucherType, decimal SameDayTotal, decimal PaidAdvance = 0);

    /// <summary>
    /// Hoá đơn mua có thuế, tổng từ ngưỡng: phần đã trả chuyển khoản / tiền mặt / khác, còn nợ (theo đối trừ đích danh và TK đầu chứng từ).
    /// Gồm hoá đơn mua hàng (MH) và dòng thuế Nợ 133 ghi trên phiếu chi (tiền mặt) / báo nợ (chuyển khoản) — theo hoá đơn riêng của dòng nếu có.
    /// Gồm cả chi phí mua chịu: dòng thuế Nợ 133 / Có 331 (hoặc Có 111, 112) trên phiếu kế toán (PK), chứng từ chi phí mua (CP), chứng từ nhận hoá đơn (NH —
    /// thanh toán theo hoá đơn mua gốc). Chứng từ có nhiều hoá đơn / khoản phải trả cùng người bán: số đã trả chia theo tỷ lệ tổng thanh toán.
    /// Gồm cả dòng thuế Có 141 (trả qua tạm ứng — PaidAdvance, trạng thái advance).
    /// Hoá đơn dưới ngưỡng vẫn kê khi tổng các hoá đơn cùng ngày hoá đơn, cùng người bán (MST, không có thì tên) từ ngưỡng (SameDayTotal).
    /// </summary>
    internal static async Task<List<NoncashRow>> NoncashAsync(System.Data.IDbConnection conn, int companyId, DateTime from, DateTime to, decimal min)
    {
        var invoices = (await conn.QueryAsync<Purchase>("""
            select v.id as "Id", v.voucher_no as "VoucherNo", v.voucher_date::timestamp as "VoucherDate", v.invoice_no as "InvoiceNo",
                   v.invoice_date::timestamp as "InvoiceDate", coalesce(v.partner_name, p.name) as "PartnerName", p.tax_code as "TaxCode",
                   v.header_account as "HeaderAccount", v.total_amount_vnd as "Total",
                   (select coalesce(sum(t.vat_vnd), 0) from trade_lines t where t.voucher_id = v.id) as "Vat", 'MH' as "VoucherType",
                   v.posting_date::timestamp as "PostingDate"
            from vouchers v left join partners p on p.id = v.partner_id
            where v.company_id = @companyId and v.voucher_type = 'MH' and v.status = 'posted' and v.total_vat > 0
              and v.posting_date between @from::date and @to::date
            """, new { companyId, from, to })).ToList();
        var costs = await conn.QueryAsync<Purchase>("""
            select v.id as "Id", v.voucher_no as "VoucherNo", v.voucher_date::timestamp as "VoucherDate",
                   case when i.own then l.invoice_no else v.invoice_no end as "InvoiceNo",
                   (case when i.own then coalesce(l.invoice_date, v.invoice_date) else v.invoice_date end)::timestamp as "InvoiceDate",
                   case when i.own and l.invoice_partner_name is not null then l.invoice_partner_name else coalesce(v.partner_name, p.name) end as "PartnerName",
                   case when i.own and l.invoice_partner_name is not null then l.invoice_tax_code else p.tax_code end as "TaxCode",
                   case when v.voucher_type = 'PC' then '111' else '112' end as "HeaderAccount",
                   sum(coalesce(l.vat_base, 0) + l.amount_vnd) as "Total", sum(l.amount_vnd) as "Vat", v.voucher_type as "VoucherType",
                   v.posting_date::timestamp as "PostingDate"
            from vouchers v join voucher_lines l on l.voucher_id = v.id
            cross join lateral (select num_nonnulls(l.invoice_series, l.invoice_no, l.invoice_date, l.invoice_partner_name, l.invoice_tax_code) > 0 as own) i
            left join partners p on p.id = coalesce(l.partner_id, v.partner_id)
            where v.company_id = @companyId and v.voucher_type in ('PC', 'BN') and v.status = 'posted' and v.reversal_of is null
              and not exists (select 1 from vouchers r where r.reversal_of = v.id and r.status = 'posted')
              and l.debit_account like '133%' and l.credit_account not like '133%'
              and v.posting_date between @from::date and @to::date
            group by v.id, p.name, p.tax_code, i.own, l.invoice_no, l.invoice_date, l.invoice_partner_name, l.invoice_tax_code
            having sum(l.amount_vnd) > 0
            """, new { companyId, from, to });
        var (credit, creditPaid) = await CreditCostsAsync(conn, companyId, from, to);
        var all = invoices.Concat(costs).Concat(credit).ToList();
        string Seller(Purchase x) => !string.IsNullOrWhiteSpace(x.TaxCode) ? "t:" + x.TaxCode!.Trim() : "n:" + (x.PartnerName ?? "").Trim().ToLowerInvariant();
        var sameDay = all.GroupBy(x => (Seller(x), (x.InvoiceDate ?? x.VoucherDate).Date)).ToDictionary(g => g.Key, g => g.Sum(x => x.Total));
        decimal Day(Purchase x) => sameDay[(Seller(x), (x.InvoiceDate ?? x.VoucherDate).Date)];
        invoices = all.Where(x => x.Total >= min || Day(x) >= min).OrderBy(x => x.PostingDate).ThenBy(x => x.VoucherNo).ToList();
        var ids = invoices.Where(x => x.VoucherType == "MH").Select(x => x.Id).ToArray();
        // Chỉ lấy tiền trả người bán của hoá đơn; chi phí mua khai trên hoá đơn cùng người bán dùng chung khoản phải trả nên chia theo tỷ lệ.
        var paid = (await conn.QueryAsync<PartnerPaid>("""
            select s.invoice_voucher_id as "InvoiceId", s.account as "Account", s.partner_id as "PartnerId", pv.voucher_type as "PayType", pv.voucher_no as "PayNo",
                   round(sum(s.amount) * least(v.total_amount_vnd / greatest((select sum(e.credit - e.debit) from ledger_entries e
                       where e.voucher_id = v.id and e.account = s.account and e.partner_id = s.partner_id), v.total_amount_vnd, 1), 1), 0) as "Amount"
            from debt_settlements s join vouchers pv on pv.id = s.payment_voucher_id join vouchers v on v.id = s.invoice_voucher_id
            where s.invoice_voucher_id = any(@ids) and s.partner_id = v.partner_id
            group by s.invoice_voucher_id, s.account, s.partner_id, pv.voucher_type, pv.voucher_no, v.id
            """, new { ids })).ToLookup(x => x.InvoiceId);
        var rows = invoices.Select(v =>
        {
            if (creditPaid.TryGetValue(v, out var cp))
                return new NoncashRow(v.Id, v.VoucherNo, v.VoucherDate, v.InvoiceNo, v.InvoiceDate, v.PartnerName, v.TaxCode, v.Total, v.Vat,
                    cp.Bank, cp.Cash, cp.Other, cp.Unpaid, cp.Cash > 0 ? "cash" : cp.Unpaid > 0 ? "unpaid" : cp.Advance > 0 ? "advance" : "ok", string.Join(", ", cp.PayNos),
                    cp.Cash > 0 ? decimal.Round(v.Vat * Math.Min(cp.Cash / v.Total, 1), 0) : 0, v.VoucherType, v.Total >= min ? 0 : Day(v), cp.Advance);
            var direct = v.HeaderAccount ?? "";
            var cashDirect = direct.StartsWith("111") ? v.Total : 0;
            var bankDirect = direct.StartsWith("112") ? v.Total : 0;
            var pays = v.VoucherType == "MH" ? paid[v.Id].ToList() : [];
            var cash = cashDirect + pays.Where(p => p.PayType == "PC").Sum(p => p.Amount);
            var bank = bankDirect + pays.Where(p => p.PayType is "BN").Sum(p => p.Amount);
            var other = pays.Where(p => p.PayType is not ("PC" or "BN")).Sum(p => p.Amount);
            var advance = direct.StartsWith("141") ? v.Total : 0;
            var unpaid = direct.StartsWith("11") || advance > 0 ? 0 : Math.Max(v.Total - cash - bank - other, 0);
            var status = cash > 0 ? "cash" : unpaid > 0 ? "unpaid" : advance > 0 ? "advance" : "ok";
            return new NoncashRow(v.Id, v.VoucherNo, v.VoucherDate, v.InvoiceNo, v.InvoiceDate, v.PartnerName, v.TaxCode, v.Total, v.Vat,
                bank, cash, other, unpaid, status, string.Join(", ", pays.Select(p => p.PayNo)),
                cash > 0 ? decimal.Round(v.Vat * Math.Min(cash / v.Total, 1), 0) : 0, v.VoucherType, v.Total >= min ? 0 : Day(v), advance);
        }).ToList();
        return rows;
    }

    /// <summary>Hoá đơn chi phí mua chịu (PK, CP, NH) kèm số đã trả theo đối trừ đích danh.</summary>
    private static async Task<(List<Purchase> Invoices, Dictionary<Purchase, Settled> Paid)> CreditCostsAsync(System.Data.IDbConnection conn, int companyId,
        DateTime from, DateTime to)
    {
        var pieces = (await conn.QueryAsync<CreditPiece>("""
            select v.id as "Id", v.voucher_no as "VoucherNo", v.voucher_date::timestamp as "VoucherDate",
                   case when i.own then l.invoice_no when i.other then null else v.invoice_no end as "InvoiceNo",
                   (case when i.own then coalesce(l.invoice_date, v.invoice_date) when i.other then null else v.invoice_date end)::timestamp as "InvoiceDate",
                   case when i.own and l.invoice_partner_name is not null then l.invoice_partner_name when i.other then p.name
                        else coalesce(v.partner_name, p.name) end as "PartnerName",
                   case when i.own and l.invoice_partner_name is not null then l.invoice_tax_code else p.tax_code end as "TaxCode",
                   sum(coalesce(l.vat_base, 0) + l.amount_vnd) as "Total", sum(l.amount_vnd) as "Vat", v.voucher_type as "VoucherType",
                   v.posting_date::timestamp as "PostingDate", l.credit_account as "Account", p.id as "PartnerId", coalesce(l.debt_voucher_id, v.id) as "DebtId"
            from vouchers v join voucher_lines l on l.voucher_id = v.id
            cross join lateral (select num_nonnulls(l.invoice_series, l.invoice_no, l.invoice_date, l.invoice_partner_name, l.invoice_tax_code) > 0 as own,
                                       v.partner_id is not null and l.partner_id is not null and l.partner_id <> v.partner_id as other) i
            left join partners p on p.id = coalesce(l.partner_id, v.partner_id)
            where v.company_id = @companyId and v.voucher_type in ('PK', 'CP', 'NH') and v.status = 'posted' and v.reversal_of is null
              and not exists (select 1 from vouchers r where r.reversal_of = v.id and r.status = 'posted')
              and l.debit_account like '133%' and l.credit_account ~ '^(331|111|112|141)'
              and v.posting_date between @from::date and @to::date
            group by v.id, p.id, p.name, p.tax_code, i.own, i.other, l.invoice_no, l.invoice_date, l.invoice_partner_name, l.invoice_tax_code,
                     l.credit_account, coalesce(l.debt_voucher_id, v.id)
            having sum(l.amount_vnd) > 0
            """, new { companyId, from, to })).ToList();
        var ids = pieces.Where(x => x.Account.StartsWith("331")).Select(x => x.DebtId).Distinct().ToArray();
        // Công nợ của chứng từ theo TK × đối tượng (cả phần không thuế) — mẫu số chia số đã trả cho từng hoá đơn.
        var nets = (await conn.QueryAsync<(long DebtId, string Account, int PartnerId, decimal Net)>("""
            select coalesce(dl.debt_voucher_id, e.voucher_id), e.account, e.partner_id, sum(e.credit - e.debit)
            from ledger_entries e left join voucher_lines dl on dl.id = e.line_id
            where (e.voucher_id = any(@ids) or e.voucher_id in (select voucher_id from voucher_lines where debt_voucher_id = any(@ids)))
              and e.company_id = @companyId and e.account like '331%' and e.partner_id is not null
            group by 1, 2, 3
            """, new { ids, companyId })).ToDictionary(x => (x.DebtId, x.Account, x.PartnerId), x => x.Net);
        var paid = (await conn.QueryAsync<PartnerPaid>("""
            select s.invoice_voucher_id as "InvoiceId", s.account as "Account", s.partner_id as "PartnerId", pv.voucher_type as "PayType",
                   pv.voucher_no as "PayNo", sum(s.amount) as "Amount"
            from debt_settlements s join vouchers pv on pv.id = s.payment_voucher_id
            where s.invoice_voucher_id = any(@ids) group by 1, 2, 3, 4, 5
            """, new { ids })).ToLookup(x => (x.InvoiceId, x.Account, x.PartnerId));
        var result = new Dictionary<Purchase, Settled>(ReferenceEqualityComparer.Instance);
        foreach (var g in pieces.GroupBy(x => (x.Id, x.InvoiceNo, x.InvoiceDate, x.PartnerName, x.TaxCode)))
        {
            decimal bank = 0, cash = 0, other = 0, unpaid = 0, advance = 0;
            var nos = new List<string>();
            foreach (var x in g)
            {
                if (x.Account.StartsWith("111")) { cash += x.Total; continue; }
                if (x.Account.StartsWith("112")) { bank += x.Total; continue; }
                if (x.Account.StartsWith("141")) { advance += x.Total; continue; }
                var key = (x.DebtId, x.Account, x.PartnerId ?? 0);
                var net = nets.GetValueOrDefault(key);
                var share = net > 0 ? Math.Min(x.Total / net, 1) : 0;
                var pays = paid[key].ToList();
                decimal Part(Func<PartnerPaid, bool> f) => decimal.Round(pays.Where(f).Sum(p => p.Amount) * share, 0, MidpointRounding.AwayFromZero);
                var (c, b, o) = (Part(p => p.PayType == "PC"), Part(p => p.PayType == "BN"), Part(p => p.PayType is not ("PC" or "BN")));
                cash += c; bank += b; other += o;
                unpaid += Math.Max(x.Total - c - b - o, 0);
                nos.AddRange(pays.Select(p => p.PayNo).OfType<string>());
            }
            var f = g.First();
            result[new Purchase(f.Id, f.VoucherNo, f.VoucherDate, f.InvoiceNo, f.InvoiceDate, f.PartnerName, f.TaxCode, null, g.Sum(x => x.Total), g.Sum(x => x.Vat),
                f.VoucherType, f.PostingDate)] = new Settled(bank, cash, other, unpaid, nos.Distinct().ToList(), advance);
        }
        return (result.Keys.ToList(), result);
    }

    /// <param name="YtdProfit">Lợi nhuận kế toán trước thuế luỹ kế (A1).</param>
    /// <param name="Taxable">Thu nhập chịu thuế = A1 + điều chỉnh tăng − điều chỉnh giảm.</param>
    /// <param name="TaxableIncome">Thu nhập tính thuế = thu nhập chịu thuế − miễn thuế − lỗ được chuyển (không âm).</param>
    internal sealed record CitPlan(int Year, int Quarter, DateTime QuarterEnd, decimal Rate, decimal QuarterProfit, decimal YtdProfit,
        decimal AdjustAdd, decimal AdjustLess, decimal Taxable, decimal Exempt, decimal LossUsed, decimal LossAvailable, decimal TaxableIncome,
        decimal YtdTax, decimal Recorded, decimal ToRecord, List<object> Quarters);

    internal static async Task<CitPlan> CitAsync(HttpContext ctx, Db db, int year, int quarter, decimal? rate)
    {
        if (quarter is < 1 or > 4) throw new ErpException("Quý phải từ 1 đến 4.");
        decimal r;
        if (rate is decimal given) r = given;
        else
        {
            await using var c0 = await db.OpenAsync();
            r = (await SystemExtraEndpoints.SettingsAsync(c0, ctx.CompanyId())).CitRate;
        }
        if (r is <= 0 or > 50) throw new ErpException("Thuế suất TNDN không hợp lệ.");
        var qEnd = new DateTime(year, quarter * 3, 1).AddMonths(1).AddDays(-1);
        var quarters = new List<object>();
        decimal ytd = 0, qProfit = 0;
        for (var q = 1; q <= quarter; q++)
        {
            var from = new DateTime(year, q * 3 - 2, 1);
            var to = from.AddMonths(3).AddDays(-1);
            var fs = await FinancialEndpoints.BuildFinancial(ctx, db, "B02", from, to);
            var p = fs.Current.GetValueOrDefault("50");
            ytd += p;
            if (q == quarter) qProfit = p;
            quarters.Add(new { quarter = q, profit = p, revenue = fs.Current.GetValueOrDefault("10"), tax_expense = fs.Current.GetValueOrDefault("51") });
        }
        await using var conn = await db.OpenAsync();
        var companyId = ctx.CompanyId();
        var adj = await TaxCitEndpoints.TotalsAsync(conn, companyId, year, quarter);
        var lossAvailable = await TaxCitEndpoints.LossAvailableAsync(db, conn, companyId, year);
        var c = CitRules.Compute(ytd, adj.Add, adj.Less, adj.Exempt, adj.Loss, lossAvailable, r);
        var (taxable, exempt, lossUsed, taxableIncome, ytdTax) = (c.Taxable, c.Exempt, c.LossUsed, c.TaxableIncome, c.Tax);
        // Đã ghi nhận chi phí thuế TNDN hiện hành từ đầu năm đến hết quý (Nợ 8211 − Có 8211, không tính kết chuyển 911).
        var recorded = await conn.ExecuteScalarAsync<decimal>("""
            select coalesce(sum(case when l.debit_account like '8211%' then l.amount_vnd when l.credit_account like '8211%' then -l.amount_vnd else 0 end), 0)
            from vouchers v join voucher_lines l on l.voucher_id = v.id
            where v.company_id = @companyId and v.status = 'posted' and v.voucher_type <> 'KC'
              and v.posting_date between @from::date and @to::date
              and (l.debit_account like '8211%' or l.credit_account like '8211%') and not (l.debit_account like '911%' or l.credit_account like '911%')
            """, new { companyId, from = new DateTime(year, 1, 1), to = qEnd });
        return new CitPlan(year, quarter, qEnd, r, qProfit, ytd, adj.Add, adj.Less, taxable, exempt, lossUsed, lossAvailable, taxableIncome,
            ytdTax, recorded, ytdTax - recorded, quarters);
    }

    /// <summary>Tờ khai khác theo tháng của đơn vị: TTĐB (có Có 3332 ở hoá đơn bán trong 13 tháng gần đây), tài nguyên (có tờ khai / phát sinh 3336).</summary>
    internal static async Task<List<string>> MonthlyReturnsAsync(System.Data.IDbConnection conn, int companyId)
    {
        var r = await conn.QuerySingleAsync<(bool Excise, bool Resource)>("""
            select exists(select 1 from ledger_entries where company_id = @companyId and account like '3332%' and voucher_type in ('HD', 'TL')
                            and posting_date >= current_date - 400),
                   exists(select 1 from resource_tax_returns where company_id = @companyId and period_start >= current_date - 400)
                   or exists(select 1 from ledger_entries where company_id = @companyId and account like '3336%' and posting_date >= current_date - 400)
            """, new { companyId });
        var list = new List<string>();
        if (r.Excise) list.Add("thuế TTĐB");
        if (r.Resource) list.Add("thuế tài nguyên");
        return list;
    }

    /// <summary>Hạn nộp tờ khai / tiền thuế trong năm (hạn rơi thứ Bảy, Chủ nhật, ngày lễ của đơn vị lùi sang ngày làm việc kế tiếp).</summary>
    /// <param name="monthlyReturns">Tờ khai khác khai theo tháng (hạn ngày 20 tháng sau), vd "thuế TTĐB", "thuế tài nguyên".</param>
    /// <summary>
    /// Các hạn nộp rơi vào năm <paramref name="y"/> (theo ngày hạn, sau khi lùi ngày nghỉ): gồm cả hạn tháng 1 của kỳ tháng 12 / quý 4 năm trước,
    /// không gồm hạn của kỳ cuối năm <paramref name="y"/> (rơi vào năm sau).
    /// </summary>
    internal static List<(DateTime Due, string Kind, string Title)> Calendar(int y, bool quarterly, IReadOnlyCollection<DateTime>? holidays = null,
        IReadOnlyCollection<string>? monthlyReturns = null)
        => PeriodCalendar(y - 1, quarterly, holidays, monthlyReturns).Concat(PeriodCalendar(y, quarterly, holidays, monthlyReturns))
            .Where(x => x.Due.Year == y).OrderBy(x => x.Due).ToList();

    /// <summary>Hạn nộp của các kỳ thuộc năm <paramref name="y"/> (kỳ tháng 12 / quý 4 có hạn sang năm sau).</summary>
    private static List<(DateTime Due, string Kind, string Title)> PeriodCalendar(int y, bool quarterly, IReadOnlyCollection<DateTime>? holidays,
        IReadOnlyCollection<string>? monthlyReturns)
    {
        var items = new List<(DateTime Due, string Kind, string Title)>();
        var off = (holidays ?? []).Select(d => d.Date).ToHashSet();
        void Add(DateTime d, string kind, string title) => items.Add((NextWorkingDay(d, off), kind, title));
        // Lệ phí môn bài bãi bỏ từ ngày 01/01/2026.
        if (y <= 2025) Add(new DateTime(y, 1, 30), "fee", $"Nộp lệ phí môn bài năm {y}");
        foreach (var r in monthlyReturns ?? [])
            for (var m = 1; m <= 12; m++)
            {
                var (ny, nm) = m == 12 ? (y + 1, 1) : (y, m + 1);
                Add(new DateTime(ny, nm, 20), "other", $"Tờ khai, nộp {r} tháng {m:00}/{y}");
            }
        Add(new DateTime(y, 3, 31), "annual", $"Quyết toán thuế TNDN, TNCN năm {y - 1}; nộp báo cáo tài chính năm {y - 1}");
        if (quarterly)
            for (var q = 1; q <= 4; q++)
            {
                var (qy, qm) = q == 4 ? (y + 1, 1) : (y, q * 3 + 1);
                Add(new DateTime(qy, qm, DateTime.DaysInMonth(qy, qm)), "vat", $"Tờ khai thuế GTGT, TNCN quý {q}/{y}");
            }
        else
            for (var m = 1; m <= 12; m++)
            {
                var (ny, nm) = m == 12 ? (y + 1, 1) : (y, m + 1);
                Add(new DateTime(ny, nm, 20), "vat", $"Tờ khai thuế GTGT, TNCN tháng {m:00}/{y}");
            }
        for (var q = 1; q <= 4; q++)
        {
            var (qy, qm) = q == 4 ? (y + 1, 1) : (y, q * 3 + 1);
            Add(new DateTime(qy, qm, 30), "cit", $"Tạm nộp thuế TNDN quý {q}/{y}" + (q == 4 ? " (luỹ kế 4 quý không thấp hơn 80% số quyết toán)" : ""));
        }
        return items.OrderBy(x => x.Due).ToList();
    }

    internal static DateTime NextWorkingDay(DateTime d, HashSet<DateTime> holidays)
    {
        while (d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || holidays.Contains(d.Date)) d = d.AddDays(1);
        return d;
    }
}
