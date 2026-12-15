using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using static ScarletSails.Erp.Api.Domain.VatReductionRules;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Phụ lục giảm thuế GTGT (bản nháp, gửi kèm tờ khai 01/GTGT): hàng hoá, dịch vụ bán ra thuế suất 8% thay 10% trong kỳ — giá trị chưa thuế,
/// thuế được giảm theo mặt hàng, danh sách hoá đơn; soát mặt hàng vừa bán 8% vừa bán 10%, thuế 8% ghi lệch, hoá đơn 8% sau ngày hết chính sách.
/// </summary>
public static class TaxVatReductionEndpoints
{
    internal static async Task<List<Sale>> SalesAsync(IDbConnection conn, int companyId, DateTime from, DateTime to)
    {
        // Hoá đơn bán (HD) / hàng bán trả lại (TL) theo mặt hàng; dòng thuế 3331 ghi tay trên chứng từ khác theo nội dung dòng —
        // như bảng kê bán ra: dòng ghi giảm có thuế suất (Nợ 33311) kê âm, bút toán huỷ trừ lại dòng của chứng từ gốc ở kỳ huỷ.
        var trade = await conn.QueryAsync<Sale>("""
            select 'i:' || l.item_id as "Key", i.code as "Code", i.name as "Name", i.unit as "Unit", l.vat_rate as "Rate",
                   sum(l.net_vnd) * case when v.voucher_type = 'TL' then -1 else 1 end as "Net",
                   sum(l.vat_vnd) * case when v.voucher_type = 'TL' then -1 else 1 end as "Vat",
                   v.id::bigint as "VoucherId", v.posting_date::timestamp as "Date"
            from vouchers v join trade_lines l on l.voucher_id = v.id join items i on i.id = l.item_id
            where v.company_id = @companyId and v.status = 'posted' and v.voucher_type in ('HD', 'TL')
              and v.posting_date between @from::date and @to::date
            group by v.id, l.item_id, i.code, i.name, i.unit, l.vat_rate
            """, new { companyId, from, to });
        var manual = await conn.QueryAsync<Sale>("""
            select 'm:' || coalesce(l.description, v.description, '') as "Key", null::text as "Code",
                   coalesce(nullif(l.description, ''), nullif(v.description, ''), 'Dòng thuế ghi tay') as "Name", null::text as "Unit", l.vat_rate as "Rate",
                   coalesce(sum(l.vat_base * s.dir), 0) * s.sign as "Net", sum(l.amount_vnd * s.dir) * s.sign as "Vat",
                   d.id::bigint as "VoucherId", d.posting_date::timestamp as "Date"
            from vouchers d
            join vouchers v on v.id = coalesce(d.reversal_of, d.id)
            join voucher_lines l on l.voucher_id = v.id
            cross join lateral (select case when l.credit_account like '33311%' then 1 else -1 end as dir,
                                       case when d.reversal_of is null then 1 else -1 end as sign) s
            where d.company_id = @companyId and d.status = 'posted' and v.voucher_type not in ('HD', 'TL', 'MH', 'TM', 'KT', 'KC', 'NT')
              and ((l.credit_account like '33311%' and l.debit_account not like '33311%')
                   or (l.vat_rate is not null and l.debit_account like '33311%' and l.credit_account not like '33311%'))
              and d.posting_date between @from::date and @to::date
            group by d.id, l.description, v.description, l.vat_rate, s.sign
            """, new { companyId, from, to });
        return trade.Concat(manual).ToList();
    }

    public static void Map(RouteGroupBuilder api)
    {
        var t = api.MapGroup("/tax").RequireAuthorization().CompanyScope();

        t.MapGet("/vat-reduction", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            if ((to - from).TotalDays > 370) throw new ErpException("Kỳ lập phụ lục tối đa một năm.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var sales = await SalesAsync(conn, companyId, from.Date, to.Date);
            var lines = Appendix(sales);
            var mixed = MixedRates(sales);
            var invoices = (await FinancialEndpoints.VatRows(conn, companyId, "out", from.Date, to.Date))
                .Where(r => r.VatRate == ReducedRate)
                .GroupBy(r => r.VoucherId)
                .Select(g =>
                {
                    var f = g.First();
                    var net = g.Sum(x => x.Net);
                    return new
                    {
                        voucher_id = f.VoucherId, voucher_type = f.VoucherType, voucher_no = f.VoucherNo, voucher_date = f.VoucherDate,
                        invoice_no = f.InvoiceNo, invoice_date = f.InvoiceDate, partner_name = f.PartnerName, tax_code = f.TaxCode,
                        net, vat = g.Sum(x => x.Vat), reduced = Reduction(net), manual = f.Manual,
                    };
                })
                .OrderBy(x => x.voucher_date).ThenBy(x => x.voucher_no).ToList();

            var warnings = new List<string>();
            foreach (var m in mixed)
                warnings.Add($"{m.Code} – {m.Name}: bán cả thuế suất 8% ({DebtSettlementEndpoints.Vnd(m.NetReduced)}) và 10% ({DebtSettlementEndpoints.Vnd(m.NetStandard)}) trong kỳ — "
                    + "kiểm tra mặt hàng có thuộc diện được giảm thuế không.");
            foreach (var l in lines.Where(VatMismatch))
                warnings.Add($"{l.Name}: thuế GTGT đã ghi {DebtSettlementEndpoints.Vnd(l.Vat)} khác giá trị × 8% ({DebtSettlementEndpoints.Vnd(decimal.Round(l.Net * ReducedRate / 100, 0))}).");
            var late = invoices.Count(x => x.voucher_date > PolicyEnd);
            if (late > 0)
                warnings.Add($"{late} chứng từ thuế suất 8% sau ngày {PolicyEnd:dd'/'MM'/'yyyy} (hết thời hạn giảm thuế đang áp dụng) — kiểm tra văn bản gia hạn trước khi kê khai.");
            var noBase = invoices.Where(x => x.manual && x.net == 0).Select(x => x.voucher_no).Distinct().ToList();
            if (noBase.Count > 0)
                warnings.Add($"Dòng thuế 8% ghi tay chưa nhập giá trị chưa thuế ({string.Join(", ", noBase.Take(5))}{(noBase.Count > 5 ? "…" : "")}) — chưa tính được số thuế được giảm.");

            return Results.Ok(new
            {
                rows = lines.Select((l, i) => new
                {
                    stt = i + 1, key = l.Key, code = l.Code, name = l.Name, unit = l.Unit, net = l.Net, rate_standard = StandardRate, rate_reduced = ReducedRate,
                    vat = l.Vat, reduced = l.Reduced, invoices = l.Invoices,
                }),
                invoices,
                mixed = mixed.Select(m => new { code = m.Code, name = m.Name, net_reduced = m.NetReduced, net_standard = m.NetStandard }),
                total_net = lines.Sum(l => l.Net),
                total_vat = lines.Sum(l => l.Vat),
                total_reduced = lines.Sum(l => l.Reduced),
                warnings,
                note = "Bản nháp phụ lục giảm thuế GTGT để đối chiếu, gửi kèm tờ khai 01/GTGT cùng kỳ; kê khai chính thức qua phần mềm hỗ trợ kê khai của cơ quan thuế.",
            });
        }).RequirePerm(Perm.ReportView);
    }
}
