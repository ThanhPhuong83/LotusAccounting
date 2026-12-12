using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Danh sách nhà cung cấp có rủi ro về thuế (nhập tay / Excel theo thông báo của cơ quan thuế): kiểm tra khi lập chứng từ mua, báo cáo hoá đơn mua vào
/// của các NCC này (thuế GTGT đầu vào có thể bị loại khi khấu trừ), gắn cờ trong hộp hoá đơn đầu vào, việc cần làm.
/// </summary>
public static class RiskyTaxpayerEndpoints
{
    internal static readonly CrudSpec Spec = new("/risky-taxpayers", "risky_taxpayers", "NCC có rủi ro",
    [
        new("tax_code", "Mã số thuế", Required: true, MaxLength: 20),
        new("name", "Tên doanh nghiệp", MaxLength: 300),
        new("risk_kind", "Loại rủi ro", MaxLength: 20),
        new("effective_date", "Ngày thông báo", FieldType.Date),
        new("source", "Nguồn / số văn bản", MaxLength: 200),
        new("note", "Ghi chú", MaxLength: 2000),
        new("is_active", "Còn trong danh sách", FieldType.Bool),
        new("removed_date", "Ngày gỡ khỏi danh sách", FieldType.Date),
    ],
    """
    select r.id, r.tax_code, r.name, r.risk_kind, r.effective_date::timestamp as effective_date, r.source, r.note, r.is_active,
           r.removed_date::timestamp as removed_date, r.created_at,
           (select string_agg(p.code, ', ' order by p.code) from partners p where p.company_id = r.company_id and erp_tax_match(r.tax_code, p.tax_code)) as partner_codes,
           (select count(*)::int from vouchers v join partners p on p.id = v.partner_id
            where v.company_id = r.company_id and v.voucher_type = 'MH' and v.status = 'posted' and erp_tax_match(r.tax_code, p.tax_code)
              and v.voucher_date >= coalesce(r.effective_date, '1900-01-01')) as purchases_after
    from risky_taxpayers r where r.company_id = @company_id order by r.is_active desc, r.effective_date desc nulls last, r.tax_code
    """, Validate);

    internal static async Task Validate(IDbConnection conn, int companyId, Dictionary<string, object?> v)
    {
        v["tax_code"] = RiskyTaxpayers.Normalize(v["tax_code"] as string);
        v["risk_kind"] = RiskyTaxpayers.Kind(v["risk_kind"] as string);
        if (v["is_active"] is true) v["removed_date"] = null;
        if (v["removed_date"] is DateTime rd && v["effective_date"] is DateTime ed && rd < ed) throw new ErpException("Ngày gỡ phải sau ngày thông báo.");
        var id = v.TryGetValue("id", out var x) ? x as int? : null;
        if (await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from risky_taxpayers where company_id = @companyId and tax_code = @tc and id <> coalesce(@id, 0))",
                new { companyId, tc = v["tax_code"], id }))
            throw new ErpException($"MST {v["tax_code"]} đã có trong danh sách.", 409);
    }

    /// <summary>Các NCC còn trong danh sách rủi ro.</summary>
    internal static async Task<List<RiskyEntry>> ActiveAsync(IDbConnection conn, int companyId)
        => (await conn.QueryAsync<RiskyEntry>("""
            select id as "Id", tax_code as "TaxCode", name as "Name", risk_kind as "RiskKind", effective_date::timestamp as "EffectiveDate", source as "Source"
            from risky_taxpayers where company_id = @companyId and is_active
            """, new { companyId })).ToList();

    private static object Out(RiskyEntry e) => new
    {
        id = e.Id, tax_code = e.TaxCode, name = e.Name, risk_kind = e.RiskKind, label = e.Label, effective_date = e.EffectiveDate, source = e.Source,
    };

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("").RequireAuthorization().CompanyScope();
        SimpleCrud.Map(g, Spec, Perm.CatView, Perm.CatEdit);

        // Kiểm tra một NCC (theo đối tượng hoặc MST) khi lập chứng từ mua.
        g.MapGet("/risky-taxpayers/check", async (HttpContext ctx, Db db, int? partnerId, string? taxCode) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var code = taxCode;
            if (partnerId is int pid)
                code = await conn.ExecuteScalarAsync<string?>("select tax_code from partners where id = @pid and company_id = @companyId", new { pid, companyId });
            var hit = RiskyTaxpayers.Find(await ActiveAsync(conn, companyId), code);
            return Results.Ok(new { risky = hit is not null, entry = hit is null ? null : Out(hit) });
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        // Hoá đơn mua vào (bảng kê thuế GTGT đầu vào) của NCC có rủi ro trong kỳ.
        g.MapGet("/reports/risky-purchases", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            if (from > to) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var list = await ActiveAsync(conn, companyId);
            var rows = (await FinancialEndpoints.VatRows(conn, companyId, "in", from.Date, to.Date))
                .Select(r => (Row: r, Hit: RiskyTaxpayers.Find(list, r.TaxCode)))
                .Where(x => x.Hit is not null)
                .Select(x => new
                {
                    voucher_id = x.Row.VoucherId, voucher_type = x.Row.VoucherType, voucher_no = x.Row.VoucherNo, voucher_date = x.Row.VoucherDate,
                    invoice_series = x.Row.InvoiceSeries, invoice_no = x.Row.InvoiceNo, invoice_date = x.Row.InvoiceDate, partner_name = x.Row.PartnerName,
                    tax_code = x.Row.TaxCode, net = x.Row.Net, vat = x.Row.Vat, risk_kind = x.Hit!.RiskKind, risk_label = x.Hit.Label,
                    effective_date = x.Hit.EffectiveDate, source = x.Hit.Source,
                    after_notice = RiskyTaxpayers.AfterNotice(x.Hit, x.Row.InvoiceDate ?? x.Row.VoucherDate),
                })
                .OrderBy(x => x.invoice_date ?? x.voucher_date).ThenBy(x => x.voucher_no).ToList();
            return Results.Ok(new
            {
                rows, risky_count = list.Count,
                vat_after_notice = rows.Where(r => r.after_notice).Sum(r => r.vat), net_after_notice = rows.Where(r => r.after_notice).Sum(r => r.net),
            });
        }).RequirePerm(Perm.ReportView);
    }
}
