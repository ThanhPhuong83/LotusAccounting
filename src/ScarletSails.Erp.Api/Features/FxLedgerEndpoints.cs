using Dapper;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Sổ theo dõi theo nguyên tệ (S32-DN sổ chi tiết thanh toán với người mua / người bán bằng ngoại tệ, S33-DN sổ theo dõi thanh toán bằng ngoại tệ,
/// sổ tiền gửi / tiền mặt ngoại tệ): bút toán của TK (gồm TK con) ghi một loại tiền — tỷ giá, phát sinh Nợ / Có nguyên tệ và quy đổi VNĐ, số dư luỹ kế.
/// Dòng chỉ có VNĐ (chênh lệch tỷ giá ghi sổ, đánh giá lại cuối kỳ) mang loại tiền của số dư nên nằm trong sổ, tỷ giá để trống. Tổng hợp theo đối tượng.
/// </summary>
public static class FxLedgerEndpoints
{
    private sealed record Line(long Id, DateTime PostingDate, string VoucherNo, DateTime VoucherDate, long VoucherId, string VoucherType, string? Description,
        string Account, string? ContraAccount, int? PartnerId, decimal Debit, decimal Credit, decimal DebitFc, decimal CreditFc);
    private sealed record Bal(int? PartnerId, decimal Fc, decimal Vnd);

    public static void Map(RouteGroupBuilder api)
    {
        var r = api.MapGroup("/reports").RequireAuthorization().CompanyScope();

        r.MapGet("/fx-ledger", async (HttpContext ctx, Db db, string account, string currency, DateTime from, DateTime to, int? partnerId) =>
        {
            var companyId = ctx.CompanyId();
            var acc = (account ?? "").Trim();
            var cur = (currency ?? "").Trim().ToUpperInvariant();
            if (acc.Length == 0) throw new ErpException("Chọn tài khoản.");
            if (cur.Length == 0 || cur == "VND") throw new ErpException("Chọn loại ngoại tệ.");
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            if ((to - from).TotalDays > 3700) throw new ErpException("Khoảng thời gian tối đa 10 năm.");
            await using var conn = await db.OpenAsync();
            var accName = await conn.ExecuteScalarAsync<string?>("select name from accounts where company_id = @companyId and code = @acc", new { companyId, acc })
                ?? throw new ErpException($"Tài khoản {acc} không có trong hệ thống tài khoản.");
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from currencies where trim(code) = @cur)", new { cur }))
                throw new ErpException($"Loại tiền {cur} không có trong danh mục.");
            var p = new { companyId, prefix = acc + "%", cur, from = from.Date, to = to.Date };

            var opening = (await conn.QueryAsync<Bal>("""
                select partner_id as "PartnerId", sum(fc) as "Fc", sum(vnd) as "Vnd" from (
                    select partner_id, debit_fc - credit_fc as fc, debit - credit as vnd from opening_balances
                    where company_id = @companyId and account like @prefix and trim(currency) = @cur
                    union all
                    select partner_id, debit_fc - credit_fc, debit - credit from ledger_entries
                    where company_id = @companyId and account like @prefix and trim(currency) = @cur and posting_date < @from::date
                ) x group by partner_id
                """, p)).ToList();
            var lines = (await conn.QueryAsync<Line>("""
                select id as "Id", posting_date::timestamp as "PostingDate", voucher_no as "VoucherNo", voucher_date::timestamp as "VoucherDate",
                       voucher_id as "VoucherId", voucher_type as "VoucherType", description as "Description", account as "Account",
                       contra_account as "ContraAccount", partner_id as "PartnerId", debit as "Debit", credit as "Credit", debit_fc as "DebitFc", credit_fc as "CreditFc"
                from ledger_entries
                where company_id = @companyId and account like @prefix and trim(currency) = @cur and posting_date between @from::date and @to::date
                  and (debit <> 0 or credit <> 0 or debit_fc <> 0 or credit_fc <> 0)
                order by posting_date, voucher_date, voucher_no, id
                """, p)).ToList();
            var ids = opening.Select(o => o.PartnerId).Concat(lines.Select(l => l.PartnerId)).OfType<int>().Distinct().ToArray();
            var partners = (await conn.QueryAsync<(int Id, string Code, string Name)>("select id, code, name from partners where id = any(@ids)", new { ids }))
                .ToDictionary(x => x.Id);

            var summary = opening.Select(o => o.PartnerId).Concat(lines.Select(l => l.PartnerId)).Distinct().Select(pid =>
            {
                var op = opening.Where(o => o.PartnerId == pid).ToList();
                var ls = lines.Where(l => l.PartnerId == pid).ToList();
                var (ofc, ovnd) = (op.Sum(o => o.Fc), op.Sum(o => o.Vnd));
                var (dfc, d, cfc, c) = (ls.Sum(l => l.DebitFc), ls.Sum(l => l.Debit), ls.Sum(l => l.CreditFc), ls.Sum(l => l.Credit));
                var pa = pid is int id && partners.TryGetValue(id, out var x) ? x : default;
                return new
                {
                    partner_id = pid, partner_code = pa.Code, partner_name = pa.Name ?? "(Không có đối tượng)",
                    open_fc = ofc, open_vnd = ovnd, debit_fc = dfc, debit = d, credit_fc = cfc, credit = c, close_fc = ofc + dfc - cfc, close_vnd = ovnd + d - c,
                };
            }).Where(s => s.open_fc != 0 || s.open_vnd != 0 || s.debit_fc != 0 || s.debit != 0 || s.credit_fc != 0 || s.credit != 0)
              .OrderBy(s => s.partner_id is null ? 1 : 0).ThenBy(s => s.partner_code, StringComparer.Ordinal).ToList();

            // Chi tiết: lọc đối tượng (nếu có), số dư luỹ kế từ đầu kỳ của phần được lọc.
            var mine = partnerId is int f ? lines.Where(l => l.PartnerId == f).ToList() : lines;
            var openFc = (partnerId is int f2 ? opening.Where(o => o.PartnerId == f2) : opening).Sum(o => o.Fc);
            var openVnd = (partnerId is int f3 ? opening.Where(o => o.PartnerId == f3) : opening).Sum(o => o.Vnd);
            decimal runFc = openFc, runVnd = openVnd;
            var rows = mine.Select(l =>
            {
                runFc += l.DebitFc - l.CreditFc;
                runVnd += l.Debit - l.Credit;
                var fc = l.DebitFc + l.CreditFc;
                var pa = l.PartnerId is int id && partners.TryGetValue(id, out var x) ? x : default;
                return new
                {
                    id = l.Id, posting_date = l.PostingDate, voucher_no = l.VoucherNo, voucher_date = l.VoucherDate, voucher_id = l.VoucherId, voucher_type = l.VoucherType,
                    description = l.Description, account = l.Account, contra_account = l.ContraAccount, partner_code = pa.Code, partner_name = pa.Name,
                    rate = fc != 0 ? decimal.Round((l.Debit + l.Credit) / fc, 2) : (decimal?)null,
                    debit_fc = l.DebitFc, debit = l.Debit, credit_fc = l.CreditFc, credit = l.Credit, balance_fc = runFc, balance_vnd = runVnd,
                };
            }).ToList();
            return Results.Ok(new
            {
                account = acc, account_name = accName, currency = cur,
                opening = new { fc = openFc, vnd = openVnd },
                totals = new { debit_fc = mine.Sum(l => l.DebitFc), debit = mine.Sum(l => l.Debit), credit_fc = mine.Sum(l => l.CreditFc), credit = mine.Sum(l => l.Credit) },
                closing = new { fc = runFc, vnd = runVnd },
                partners = summary, rows,
            });
        }).RequirePerm(Perm.ReportView);

        // Các loại ngoại tệ có phát sinh / số dư trên TK (để chọn nhanh).
        r.MapGet("/fx-ledger/currencies", async (HttpContext ctx, Db db, string account) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync<string>("""
                select distinct trim(currency) from (
                    select currency from opening_balances where company_id = @companyId and account like @prefix and (debit_fc <> 0 or credit_fc <> 0)
                    union all
                    select currency from ledger_entries where company_id = @companyId and account like @prefix
                ) x where trim(currency) <> 'VND' order by 1
                """, new { companyId = ctx.CompanyId(), prefix = (account ?? "").Trim() + "%" }));
        }).RequirePerm(Perm.ReportView);
    }
}
