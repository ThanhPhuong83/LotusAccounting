using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Báo cáo tài chính tổng hợp nhiều đơn vị (B01 / B02 / B03 / B03I): cộng từng chỉ tiêu của các đơn vị được chọn, kèm cột từng đơn vị.
/// Chưa loại trừ giao dịch nội bộ — liệt kê công nợ / mua bán giữa các đơn vị trong nhóm (đối tượng có mã số thuế trùng mã số thuế một đơn vị được chọn)
/// để kế toán điều chỉnh khi lập báo cáo hợp nhất.
/// </summary>
public static class FinancialCombinedEndpoints
{
    public static readonly string[] Codes = ["B01", "B02", "B03", "B03I"];
    public const int MaxCompanies = 20;

    private sealed record Co(int Id, string Code, string Name, string? TaxCode);
    private sealed record BalanceRow(string CompanyCode, string PartnerCode, string PartnerName, string? PartnerTaxCode, string Account, decimal Balance);
    private sealed record TradeRow(string CompanyCode, string Kind, string PartnerCode, string PartnerName, string? PartnerTaxCode, decimal Amount);
    private sealed record MixRow(string CompanyCode, string? PartnerTaxCode, string Account, decimal Amount);

    public static void Map(RouteGroupBuilder api)
    {
        // Không qua CompanyScope (một đơn vị): tự kiểm người dùng được vào từng đơn vị chọn.
        var g = api.MapGroup("/reports").RequireAuthorization();

        g.MapGet("/financial-combined", async (HttpContext ctx, Db db, string code, DateTime from, DateTime to, string companies, bool? eliminate) =>
        {
            if (!Codes.Contains(code)) throw new ErpException("Mẫu báo cáo phải là B01, B02, B03 hoặc B03I.");
            var ids = (companies ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => int.TryParse(x, out var v) ? v : throw new ErpException("Danh sách đơn vị không hợp lệ.")).Distinct().ToArray();
            if (ids.Length is < 1 or > MaxCompanies) throw new ErpException($"Chọn từ 1 đến {MaxCompanies} đơn vị.");
            await using var conn = await db.OpenAsync();
            var cos = (await conn.QueryAsync<Co>("""
                select c.id as "Id", c.code as "Code", c.name as "Name", nullif(trim(c.tax_code), '') as "TaxCode" from companies c
                where c.id = any(@ids) and c.is_active
                  and (@admin or exists(select 1 from user_companies uc where uc.company_id = c.id and uc.user_id = @userId))
                order by c.code
                """, new { ids, admin = ctx.User.IsAdmin(), userId = ctx.UserId() })).ToList();
            if (cos.Count != ids.Length) throw new ErpException("Có đơn vị không tồn tại, đã ngừng dùng hoặc bạn không được phép xem.", 403);

            var results = new List<FinancialEndpoints.FsResult>();
            foreach (var c in cos) results.Add(await FinancialEndpoints.BuildFinancial(db, c.Id, code, from, to));
            var first = results[0];
            var warnings = cos.Zip(results).SelectMany(x => x.Second.Warnings.Select(w => $"{x.First.Code}: {w}")).ToList();

            // Giao dịch nội bộ: đối tượng có mã số thuế của một đơn vị khác trong nhóm.
            var taxCodes = cos.Select(c => c.TaxCode).OfType<string>().Distinct().ToArray();
            object intercompany;
            Consolidation.Result? elim = null;
            string? Counter(string? tax) => cos.FirstOrDefault(c => c.TaxCode == tax)?.Code;
            if (taxCodes.Length < 2)
            {
                intercompany = new { kind = "none", rows = Array.Empty<object>() };
                if (cos.Count > 1) warnings.Add("Chưa nhận ra giao dịch nội bộ: cần khai mã số thuế cho các đơn vị (Hệ thống › Đơn vị) và cho đối tượng tương ứng.");
            }
            else if (code == "B01")
            {
                var rows = await conn.QueryAsync<BalanceRow>("""
                    select c.code as "CompanyCode", p.code as "PartnerCode", p.name as "PartnerName", nullif(trim(p.tax_code), '') as "PartnerTaxCode",
                           left(x.account, 3) as "Account", sum(x.d) as "Balance"
                    from (
                        select company_id, account, partner_id, debit - credit as d from opening_balances where company_id = any(@ids)
                        union all
                        select company_id, account, partner_id, debit - credit from ledger_entries where company_id = any(@ids) and posting_date <= @to::date
                    ) x
                    join partners p on p.id = x.partner_id join companies c on c.id = x.company_id
                    where x.account ~ '^(131|331|136|336|1388|3388)' and nullif(trim(p.tax_code), '') = any(@taxCodes)
                      and nullif(trim(p.tax_code), '') is distinct from nullif(trim(c.tax_code), '')
                    group by 1, 2, 3, 4, 5 having sum(x.d) <> 0 order by 1, 2, 5
                    """, new { ids, to = to.Date, taxCodes });
                if (eliminate == true)
                    elim = Consolidation.EliminateBalances(rows.Where(r => Counter(r.PartnerTaxCode) is not null)
                        .Select(r => new Consolidation.Balance(r.CompanyCode, Counter(r.PartnerTaxCode)!, r.Account, Math.Max(r.Balance, 0), Math.Max(-r.Balance, 0))));
                intercompany = new
                {
                    kind = "balances",
                    rows = rows.Select(r => new
                    {
                        company_code = r.CompanyCode, partner_code = r.PartnerCode, partner_name = r.PartnerName, partner_tax_code = r.PartnerTaxCode,
                        counterpart = cos.FirstOrDefault(c => c.TaxCode == r.PartnerTaxCode)?.Code, account = r.Account,
                        debit = Math.Max(r.Balance, 0), credit = Math.Max(-r.Balance, 0),
                    }),
                };
            }
            else
            {
                var rows = await conn.QueryAsync<TradeRow>("""
                    select c.code as "CompanyCode", case when v.voucher_type in ('HD', 'TL') then 'sale' else 'purchase' end as "Kind",
                           p.code as "PartnerCode", p.name as "PartnerName", nullif(trim(p.tax_code), '') as "PartnerTaxCode",
                           sum(l.net_vnd * case when v.voucher_type in ('TL', 'TM') then -1 else 1 end) as "Amount"
                    from vouchers v join trade_lines l on l.voucher_id = v.id join partners p on p.id = v.partner_id join companies c on c.id = v.company_id
                    where v.company_id = any(@ids) and v.status = 'posted' and v.voucher_type in ('HD', 'TL', 'MH', 'TM')
                      and v.posting_date between @from::date and @to::date
                      and nullif(trim(p.tax_code), '') = any(@taxCodes) and nullif(trim(p.tax_code), '') is distinct from nullif(trim(c.tax_code), '')
                    group by 1, 2, 3, 4, 5 having sum(l.net_vnd * case when v.voucher_type in ('TL', 'TM') then -1 else 1 end) <> 0 order by 1, 2, 3
                    """, new { ids, from = from.Date, to = to.Date, taxCodes });
                if (eliminate == true && code == "B02")
                {
                    // Bên mua: TK ghi Nợ của hoá đơn mua nội bộ (bỏ thuế GTGT 133), hàng mua trả lại (TM) ghi âm.
                    var mix = await conn.QueryAsync<MixRow>("""
                        select c.code as "CompanyCode", nullif(trim(p.tax_code), '') as "PartnerTaxCode",
                               left(case when v.voucher_type = 'TM' then l.credit_account else l.debit_account end, 3) as "Account",
                               sum(l.amount_vnd * case when v.voucher_type = 'TM' then -1 else 1 end) as "Amount"
                        from vouchers v join voucher_lines l on l.voucher_id = v.id join partners p on p.id = v.partner_id join companies c on c.id = v.company_id
                        where v.company_id = any(@ids) and v.status = 'posted' and v.voucher_type in ('MH', 'TM')
                          and v.posting_date between @from::date and @to::date
                          and nullif(trim(p.tax_code), '') = any(@taxCodes) and nullif(trim(p.tax_code), '') is distinct from nullif(trim(c.tax_code), '')
                          and (case when v.voucher_type = 'TM' then l.credit_account else l.debit_account end) not like '133%'
                          and (case when v.voucher_type = 'TM' then l.debit_account else l.credit_account end) not like '133%'
                        group by 1, 2, 3
                        """, new { ids, from = from.Date, to = to.Date, taxCodes });
                    elim = Consolidation.EliminateTrades(
                        rows.Where(r => r.Kind == "sale" && Counter(r.PartnerTaxCode) is not null).Select(r => new Consolidation.Trade(r.CompanyCode, Counter(r.PartnerTaxCode)!, r.Amount)),
                        rows.Where(r => r.Kind == "purchase" && Counter(r.PartnerTaxCode) is not null).Select(r => new Consolidation.Trade(Counter(r.PartnerTaxCode)!, r.CompanyCode, r.Amount)),
                        mix.Where(x => Counter(x.PartnerTaxCode) is not null).Select(x => new Consolidation.PurchaseMix(x.CompanyCode, Counter(x.PartnerTaxCode)!, x.Account, x.Amount)));
                }
                intercompany = new
                {
                    kind = "trades",
                    rows = rows.Select(r => new
                    {
                        company_code = r.CompanyCode, kind = r.Kind, partner_code = r.PartnerCode, partner_name = r.PartnerName, partner_tax_code = r.PartnerTaxCode,
                        counterpart = cos.FirstOrDefault(c => c.TaxCode == r.PartnerTaxCode)?.Code, amount = r.Amount,
                    }),
                };
            }

            var totals = first.Lines.Where(l => l.Code.Length > 0).Select(l => l.Code).Distinct()
                .ToDictionary(c => c, c => results.Sum(r => r.Current.GetValueOrDefault(c)));
            var consolidated = elim is null ? null : Consolidation.Apply(first.Lines, totals, elim.Deltas);
            if (eliminate == true && code is "B03" or "B03I") warnings.Add("Lưu chuyển tiền tệ: chưa loại trừ dòng tiền nội bộ (chỉ cộng giản đơn).");
            return Results.Ok(new
            {
                code = first.Code, title = first.Title, current_label = first.CurrentLabel, previous_label = first.PreviousLabel,
                eliminated = consolidated is not null,
                eliminations = elim?.Rows.Select(e => new { kind = e.Kind, company = e.From, counterpart = e.To, line = e.Line, amount = e.Amount }),
                elimination_notes = elim?.Notes ?? [],
                companies = cos.Select(c => new { id = c.Id, code = c.Code, name = c.Name, tax_code = c.TaxCode }),
                lines = first.Lines.Select(l => new
                {
                    code = l.Code, name = l.Name, level = l.Level, bold = l.Bold, note = l.Note,
                    values = l.Code.Length > 0 ? results.Select(r => r.Current.GetValueOrDefault(l.Code)).ToArray() : null,
                    total = l.Code.Length > 0 ? results.Sum(r => r.Current.GetValueOrDefault(l.Code)) : (decimal?)null,
                    previous = l.Code.Length > 0 ? results.Sum(r => r.Previous.GetValueOrDefault(l.Code)) : (decimal?)null,
                    elimination = consolidated is not null && l.Code.Length > 0 ? consolidated[l.Code] - totals[l.Code] : (decimal?)null,
                    consolidated = consolidated is not null && l.Code.Length > 0 ? consolidated[l.Code] : (decimal?)null,
                }),
                warnings, intercompany,
                note = consolidated is not null
                    ? "Cột Hợp nhất = tổng cộng − loại trừ giao dịch nội bộ (công nợ đối ứng / doanh thu – chi phí mua bán nội bộ, bản giản lược: chưa loại trừ lãi nội bộ trong "
                      + "hàng tồn kho, tài sản; chưa loại trừ khoản đầu tư – vốn góp). Kế toán rà soát trước khi lập báo cáo hợp nhất chính thức."
                    : "Số tổng hợp là cộng giản đơn các đơn vị, chưa loại trừ giao dịch nội bộ (xem bảng giao dịch nội bộ) — không thay báo cáo tài chính hợp nhất.",
            });
        }).RequirePerm(Perm.ReportView);
    }
}
