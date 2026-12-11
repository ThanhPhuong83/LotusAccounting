using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record ContractorTaxPreviewInput(string Method, decimal Amount, decimal VatRate, decimal CitRate, string? Currency = null, decimal? ExchangeRate = null);
public sealed record ContractorTaxInput(DateTime Date, int PartnerId, string? ContractNo, string? Description, string BusinessType, string Method,
    decimal Amount, decimal VatRate, decimal CitRate, string? ExpenseAccount, bool DeductVat = true, string? PayableAccount = null,
    string? VatAccount = null, string? CitAccount = null, string? InputVatAccount = null, int? JobId = null, string? Currency = null, decimal? ExchangeRate = null);

/// <summary>
/// Thuế nhà thầu nước ngoài (phương pháp trực tiếp): lập khoản thanh toán cho nhà thầu → chứng từ NT đã ghi sổ (xem <see cref="ContractorTax"/>);
/// danh sách theo kỳ, xoá (xoá chứng từ, kỳ chưa khoá), tờ khai 01/NTNN bản nháp. Thuế GTGT nộp thay không lên thuế đầu ra của tờ khai 01/GTGT.
/// </summary>
public static class ContractorTaxEndpoints
{
    private sealed record Row(int Id, DateTime DocDate, long? VoucherId, string? VoucherNo, int PartnerId, string PartnerCode, string PartnerName,
        string? TaxCode, string? ContractNo, string? Description, string BusinessType, string Method, decimal Amount, decimal VatRate, decimal CitRate,
        decimal VatRevenue, decimal Vat, decimal CitRevenue, decimal Cit, decimal NetPayable, string ExpenseAccount, string? InputVatAccount,
        string Currency, decimal ExchangeRate, decimal? AmountFc, decimal? NetPayableFc);

    private const string Select = """
        select c.id as "Id", c.doc_date::timestamp as "DocDate", c.voucher_id as "VoucherId", v.voucher_no as "VoucherNo", c.partner_id as "PartnerId",
               p.code as "PartnerCode", p.name as "PartnerName", p.tax_code as "TaxCode", c.contract_no as "ContractNo", c.description as "Description",
               c.business_type as "BusinessType", c.method as "Method", c.amount as "Amount", c.vat_rate as "VatRate", c.cit_rate as "CitRate",
               c.vat_revenue as "VatRevenue", c.vat as "Vat", c.cit_revenue as "CitRevenue", c.cit as "Cit", c.net_payable as "NetPayable",
               c.expense_account as "ExpenseAccount", c.input_vat_account as "InputVatAccount", c.currency as "Currency", c.exchange_rate as "ExchangeRate",
               c.amount_fc as "AmountFc", c.net_payable_fc as "NetPayableFc"
        from contractor_taxes c join partners p on p.id = c.partner_id left join vouchers v on v.id = c.voucher_id
        """;

    private static object Out(Row r) => new
    {
        id = r.Id, doc_date = r.DocDate, voucher_id = r.VoucherId, voucher_no = r.VoucherNo, partner_id = r.PartnerId, partner_code = r.PartnerCode,
        partner_name = r.PartnerName, tax_code = r.TaxCode, contract_no = r.ContractNo, description = r.Description, business_type = r.BusinessType,
        business_name = ContractorTax.Types.FirstOrDefault(t => t.Code == r.BusinessType)?.Name ?? r.BusinessType, method = r.Method, amount = r.Amount,
        vat_rate = r.VatRate, cit_rate = r.CitRate, vat_revenue = r.VatRevenue, vat = r.Vat, cit_revenue = r.CitRevenue, cit = r.Cit,
        net_payable = r.NetPayable, expense_account = r.ExpenseAccount, deduct_vat = r.InputVatAccount is not null,
        currency = r.Currency, exchange_rate = r.ExchangeRate, amount_fc = r.AmountFc, net_payable_fc = r.NetPayableFc,
    };

    /// <summary>Loại tiền / tỷ giá của khoản thanh toán: VND tỷ giá 1; ngoại tệ (không phải vàng) phải có tỷ giá dương, tối đa 4 số lẻ.</summary>
    private static (string Currency, decimal Rate) Fx(string? currency, decimal? rate)
    {
        var cur = string.IsNullOrWhiteSpace(currency) ? "VND" : currency.Trim().ToUpperInvariant();
        if (cur == "VND") return (cur, 1);
        if (rate is not > 0) throw new ErpException("Nhập tỷ giá quy đổi của hợp đồng ngoại tệ.");
        if (decimal.Round(rate.Value, 4) != rate.Value) throw new ErpException("Tỷ giá tối đa 4 số lẻ.");
        return (cur, rate.Value);
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/contractor-taxes").RequireAuthorization().CompanyScope();

        g.MapGet("/types", () => Results.Ok(ContractorTax.Types.Select(t => new { code = t.Code, name = t.Name, vat_rate = t.VatRate, cit_rate = t.CitRate, note = t.Note })))
            .RequirePerm(Perm.VoucherView);

        g.MapPost("/preview", (ContractorTaxPreviewInput i) =>
        {
            var (cur, rate) = Fx(i.Currency, i.ExchangeRate);
            var amountVnd = decimal.Round(i.Amount * rate, 0, MidpointRounding.AwayFromZero);
            var r = ContractorTax.Compute(i.Method, amountVnd, i.VatRate, i.CitRate);
            decimal? netFc = null;
            if (cur != "VND")
            {
                var fl = ContractorTax.ForeignLines(i.Method, decimal.Round(i.Amount, 2), rate, r, new ContractorTax.Accounts("6", "331", "33311", "3334", null));
                netFc = fl.Where(l => l.Credit == "331").Sum(l => l.AmountFc) - fl.Where(l => l.Debit == "331").Sum(l => l.AmountFc);
            }
            return Results.Ok(new { vat_revenue = r.VatRevenue, vat = r.Vat, cit_revenue = r.CitRevenue, cit = r.Cit, net_payable = r.NetPayable, total_tax = r.Vat + r.Cit,
                currency = cur, exchange_rate = rate, amount_vnd = amountVnd, net_payable_fc = netFc });
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync<Row>(Select + " where c.company_id = @companyId and c.doc_date between @from::date and @to::date order by c.doc_date, c.id",
                new { companyId = ctx.CompanyId(), from = from.Date, to = to.Date });
            return Results.Ok(rows.Select(Out));
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, VoucherService vouchers, ContractorTaxInput i) =>
        {
            var companyId = ctx.CompanyId();
            var type = ContractorTax.Types.FirstOrDefault(t => t.Code == i.BusinessType) ?? throw new ErpException("Chọn ngành nghề tính thuế.");
            var (cur, rate) = Fx(i.Currency, i.ExchangeRate);
            var amountFc = cur == "VND" ? (decimal?)null : decimal.Round(i.Amount, 2);
            var r = ContractorTax.Compute(i.Method, decimal.Round(i.Amount * rate, 0, MidpointRounding.AwayFromZero), i.VatRate, i.CitRate);
            static string Acc(string? v, string def) => string.IsNullOrWhiteSpace(v) ? def : v.Trim();
            var a = new ContractorTax.Accounts(Acc(i.ExpenseAccount, ""), Acc(i.PayableAccount, "331"), Acc(i.VatAccount, "33311"), Acc(i.CitAccount, "3334"),
                i.DeductVat ? Acc(i.InputVatAccount, "1331") : null);
            if (a.Expense == "") throw new ErpException("Chọn TK chi phí / tài sản của hợp đồng (vd. 6427, 2111, 241).");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var p = await conn.QuerySingleOrDefaultAsync<(string Name, string? TaxCode)>(
                "select name, tax_code from partners where id = @PartnerId and company_id = @companyId", new { i.PartnerId, companyId }, tx);
            if (p.Name is null) throw new ErpException("Chọn nhà thầu (nhà cung cấp trong danh mục).");
            var contract = string.IsNullOrWhiteSpace(i.ContractNo) ? null : i.ContractNo.Trim();
            var desc = string.IsNullOrWhiteSpace(i.Description) ? $"Thuế nhà thầu nước ngoài - {p.Name}" + (contract is null ? "" : $" - HĐ {contract}") : i.Description.Trim();
            // Ngoại tệ: chứng từ theo loại tiền của hợp đồng, VNĐ từng dòng cố định theo thuế tính trên VNĐ quy đổi (xem ContractorTax.ForeignLines).
            var fcLines = amountFc is decimal af
                ? ContractorTax.ForeignLines(i.Method, af, rate, r, a)
                : ContractorTax.Lines(r, a).Select(l => new ContractorTax.FcLine(l.Debit, l.Credit, l.Amount, l.Amount, l.Description, l.IsVat)).ToList();
            if (fcLines.Any(l => l.AmountFc <= 0)) throw new ErpException("Số tiền quá nhỏ so với tỷ giá — thuế quy ra nguyên tệ bằng 0.");
            var lines = fcLines.Select(l => new VoucherLineInput(l.Debit, l.Credit, l.AmountFc, l.Description, i.PartnerId,
                l.Debit == a.Expense ? i.JobId : null,
                // Dòng thuế được khấu trừ lên bảng kê mua vào: chứng từ = số hợp đồng (nếu có), không có thì theo đầu chứng từ (nhà thầu).
                VatBase: l.IsVat ? (r.VatRevenue - r.Vat) / rate : null, AmountVnd: amountFc is null ? null : l.AmountVnd,
                InvoiceNo: l.IsVat ? contract : null, InvoiceDate: l.IsVat && contract is not null ? i.Date.Date : null,
                InvoicePartnerName: l.IsVat && contract is not null ? p.Name : null, InvoiceTaxCode: l.IsVat && contract is not null ? p.TaxCode : null)).ToList();
            var netFc = amountFc is null ? (decimal?)null
                : fcLines.Where(l => l.Credit == a.Payable).Sum(l => l.AmountFc) - fcLines.Where(l => l.Debit == a.Payable).Sum(l => l.AmountFc);
            var voucherId = await vouchers.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), new VoucherInput(
                "NT", null, i.Date.Date, null, i.PartnerId, null, null, null, desc, cur, rate, null, null, 0, true, lines));
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into contractor_taxes(company_id, voucher_id, doc_date, partner_id, contract_no, description, business_type, method, amount, vat_rate, cit_rate,
                    vat_revenue, vat, cit_revenue, cit, net_payable, expense_account, payable_account, vat_account, cit_account, input_vat_account, created_by,
                    currency, exchange_rate, amount_fc, net_payable_fc)
                values (@companyId, @voucherId, @date::date, @PartnerId, @contract, @desc, @code, @Method, @amount, @VatRate, @CitRate,
                    @VatRevenue, @Vat, @CitRevenue, @Cit, @NetPayable, @Expense, @Payable, @VatAcc, @CitAcc, @InputVat, @userId,
                    @cur, @rate, @amountFc, @netFc)
                returning id
                """, new { companyId, voucherId, date = i.Date.Date, i.PartnerId, contract, desc, code = type.Code, i.Method, amount = decimal.Round(i.Amount * rate, 0, MidpointRounding.AwayFromZero),
                    i.VatRate, i.CitRate, r.VatRevenue, r.Vat, r.CitRevenue, r.Cit, r.NetPayable, a.Expense, a.Payable, VatAcc = a.Vat, CitAcc = a.Cit,
                    a.InputVat, userId = ctx.UserId(), cur, rate, amountFc, netFc }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "contractor_taxes", id,
                $"{p.Name}: GTGT {FinancialReports.Fmt(r.Vat)}, TNDN {FinancialReports.Fmt(r.Cit)}");
            await tx.CommitAsync();
            return Results.Ok(new { id, voucher_id = voucherId });
        }).RequirePerm(Perm.VoucherPost);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var row = await conn.QuerySingleOrDefaultAsync<(int Id, long? VoucherId)>(
                "select id, voucher_id from contractor_taxes where id = @id and company_id = @companyId for update", new { id, companyId }, tx);
            if (row.Id == 0) throw new ErpException("Không tìm thấy khoản thuế nhà thầu.", 404);
            if (row.VoucherId is long vid)
            {
                var date = await conn.ExecuteScalarAsync<DateTime>("select posting_date::timestamp from vouchers where id = @vid", new { vid }, tx);
                await VoucherService.EnsurePeriodOpen(conn, tx, companyId, date);
                await conn.ExecuteAsync("delete from vouchers where id = @vid and company_id = @companyId", new { vid, companyId }, tx);
            }
            await conn.ExecuteAsync("delete from contractor_taxes where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "contractor_taxes", id, null);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        // Tờ khai 01/NTNN (bản nháp): gộp theo nhà thầu × hợp đồng × ngành nghề × tỷ lệ trong kỳ.
        g.MapGet("/declaration-pdf", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync<Row>(Select + " where c.company_id = @companyId and c.doc_date between @from::date and @to::date order by p.name, c.doc_date",
                new { companyId, from = from.Date, to = to.Date })).ToList();
            var lines = rows.GroupBy(x => (x.PartnerName, x.TaxCode, x.ContractNo, x.BusinessType, x.VatRate, x.CitRate))
                .Select(gr => new ContractorDeclLine(gr.Key.PartnerName, gr.Key.TaxCode, gr.Key.ContractNo,
                    ContractorTax.Types.FirstOrDefault(t => t.Code == gr.Key.BusinessType)?.Name ?? gr.Key.BusinessType,
                    gr.Sum(x => x.VatRevenue), gr.Key.VatRate, gr.Sum(x => x.Vat), gr.Sum(x => x.CitRevenue), gr.Key.CitRate, gr.Sum(x => x.Cit))).ToList();
            var company = await conn.QuerySingleAsync<PrintCompany>("""
                select name as "Name", address as "Address", tax_code as "TaxCode", director as "Director", chief_accountant as "ChiefAccountant",
                       cashier as "Cashier" from companies where id = @companyId
                """, new { companyId });
            var pdf = VoucherPrint.ContractorDeclaration(company, from.Date, to.Date, lines);
            return Results.File(pdf, Pdf.ContentType, $"To_khai_01NTNN_{from:yyyyMMdd}_{to:yyyyMMdd}.pdf");
        }).RequirePerm(Perm.ReportView);
    }
}
