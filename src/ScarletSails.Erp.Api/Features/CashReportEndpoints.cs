using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record CashFromInvoiceItem(long? InvoiceVoucherId, int? OpeningInvoiceId, decimal Amount);

/// <param name="Kind">receipt = thu tiền khách (TK 131), payment = trả tiền nhà cung cấp (TK 331).</param>
/// <param name="CashAccount">TK tiền: 111x lập phiếu thu / chi, 112x lập giấy báo có / nợ (kèm TK ngân hàng).</param>
public sealed record CashFromInvoicesInput(string Kind, int PartnerId, string? DebtAccount, string CashAccount, int? BankAccountId, DateTime Date,
    string? Description, List<CashFromInvoiceItem> Items);

/// <summary>
/// Phân hệ Tiền: số dư tại quỹ và ngân hàng, bảng cân đối phát sinh theo ngày của một tài khoản, sổ nhật ký thu tiền / chi tiền,
/// lập phiếu thu / chi (giấy báo có / nợ) từ hoá đơn còn nợ — tự đối trừ đích danh vào hoá đơn.
/// </summary>
public static class CashReportEndpoints
{
    private sealed record TradeJournalRow(DateTime PostingDate, DateTime VoucherDate, long VoucherId, string VoucherType, string VoucherNo, string? InvoiceNo,
        string? Description, string? PartnerCode, string? PartnerName, string ContraAccount, decimal Amount);

    private sealed record BalRow(string Account, int? BankId, string Currency, decimal Op, decimal Dr, decimal Cr, decimal OpFc, decimal DrFc, decimal CrFc);
    private sealed record DayRow(DateTime Date, decimal Debit, decimal Credit, int Vouchers);

    public static void Map(RouteGroupBuilder api)
    {
        var r = api.MapGroup("/reports").RequireAuthorization().CompanyScope().RequirePerm(Perm.ReportView);

        // Số dư tại quỹ và ngân hàng: từng TK tiền chi tiết (111x, 113x) và từng TK ngân hàng (112x tách theo TK ngân hàng của chứng từ).
        // Bảng kê số dư tiền theo ngày: số dư cuối từng ngày (VND) của mỗi quỹ / TK ngân hàng (111x, 112x theo TK ngân hàng của chứng từ, 113x), tổng, thu / chi trong ngày.
        r.MapGet("/cash-daily", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            if ((to.Date - from.Date).TotalDays > 366) throw new ErpException("Xem tối đa 1 năm mỗi lần.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var raw = (await conn.QueryAsync<(string Account, int? BankId, DateTime? Date, decimal Dr, decimal Cr)>("""
                select account, null::int, null::timestamp, debit, credit from opening_balances where company_id = @companyId and account ~ '^11[123]'
                union all
                select l.account, case when ba.gl_account = l.account then v.bank_account_id end, l.posting_date::timestamp, l.debit, l.credit
                from ledger_entries l join vouchers v on v.id = l.voucher_id left join bank_accounts ba on ba.id = v.bank_account_id
                where l.company_id = @companyId and l.account ~ '^11[123]' and l.posting_date <= @to::date
                """, new { companyId, to = to.Date })).ToList();
            var banks = (await conn.QueryAsync<(int Id, string Code, string AccountNo, string BankName, string GlAccount)>(
                "select id, code, account_no, bank_name, gl_account from bank_accounts where company_id = @companyId", new { companyId })).ToList();
            var names = (await conn.QueryAsync<(string Code, string Name)>(
                "select code, name from accounts where company_id = @companyId and code ~ '^11[123]'", new { companyId })).ToDictionary(a => a.Code, a => a.Name);
            int? OnlyBank(string acc) { var b = banks.Where(x => x.GlAccount == acc).ToList(); return b.Count == 1 ? b[0].Id : null; }
            string Key(string acc, int? bank) => bank is int b ? $"{acc}#{b}" : acc;
            var lines = raw.Select(x => (Key: Key(x.Account, x.BankId ?? (x.Account.StartsWith("112") ? OnlyBank(x.Account) : null)), x.Account, x.Date, Net: x.Dr - x.Cr, x.Dr, x.Cr)).ToList();
            var cols = lines.GroupBy(x => x.Key).Select(g =>
            {
                var acc = g.First().Account;
                var bank = g.Key.Contains('#') ? banks.First(b => b.Id == int.Parse(g.Key.Split('#')[1])) : default;
                return new { key = g.Key, account = acc, label = bank.Id != 0 ? $"{bank.Code} — {bank.BankName} {bank.AccountNo}" : names.GetValueOrDefault(acc, acc) };
            }).OrderBy(c => c.account).ThenBy(c => c.label).ToList();
            var bal = cols.ToDictionary(c => c.key, c => lines.Where(x => x.Key == c.key && (x.Date is null || x.Date < from.Date)).Sum(x => x.Net));
            var opening = cols.ToDictionary(c => c.key, c => bal[c.key]);
            var byDay = lines.Where(x => x.Date >= from.Date).ToLookup(x => x.Date!.Value.Date);
            var rows = new List<object>();
            for (var d = from.Date; d <= to.Date; d = d.AddDays(1))
            {
                var day = byDay[d].ToList();
                foreach (var x in day) bal[x.Key] += x.Net;
                rows.Add(new { date = d, receipts = day.Sum(x => x.Dr), payments = day.Sum(x => x.Cr), moved = day.Count > 0,
                    balances = cols.ToDictionary(c => c.key, c => bal[c.key]), total = bal.Values.Sum() });
            }
            return Results.Ok(new { columns = cols, opening, opening_total = opening.Values.Sum(), rows });
        }).RequirePerm(Perm.ReportView);

        r.MapGet("/cash-balances", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var raw = (await conn.QueryAsync<BalRow>("""
                with x as (
                    select account, null::int as bank_id, trim(currency) as currency, debit - credit as op, 0::numeric as dr, 0::numeric as cr,
                           debit_fc - credit_fc as op_fc, 0::numeric as dr_fc, 0::numeric as cr_fc
                    from opening_balances where company_id = @companyId and account ~ '^11[123]'
                    union all
                    -- Chỉ gán tài khoản ngân hàng của chứng từ cho bút toán trên đúng TK của tài khoản đó (phiếu mua vàng chi từ TK VNĐ: dòng 1123 không thuộc TK VNĐ).
                    select l.account, case when ba.gl_account = l.account then v.bank_account_id end, trim(l.currency),
                           case when l.posting_date < @from::date then l.debit - l.credit else 0 end,
                           case when l.posting_date >= @from::date then l.debit else 0 end,
                           case when l.posting_date >= @from::date then l.credit else 0 end,
                           case when l.posting_date < @from::date then l.debit_fc - l.credit_fc else 0 end,
                           case when l.posting_date >= @from::date then l.debit_fc else 0 end,
                           case when l.posting_date >= @from::date then l.credit_fc else 0 end
                    from ledger_entries l join vouchers v on v.id = l.voucher_id left join bank_accounts ba on ba.id = v.bank_account_id
                    where l.company_id = @companyId and l.account ~ '^11[123]' and l.posting_date <= @to::date
                )
                select account as "Account", bank_id as "BankId", currency as "Currency", sum(op) as "Op", sum(dr) as "Dr", sum(cr) as "Cr",
                       sum(op_fc) as "OpFc", sum(dr_fc) as "DrFc", sum(cr_fc) as "CrFc"
                from x group by 1, 2, 3
                """, new { companyId, from = from.Date, to = to.Date })).ToList();
            var banks = (await conn.QueryAsync<(int Id, string Code, string AccountNo, string BankName, string GlAccount, string Currency)>(
                "select id, code, account_no, bank_name, gl_account, currency from bank_accounts where company_id = @companyId", new { companyId })).ToList();
            var units = (await conn.QueryAsync<(string Code, string Unit)>("select trim(code), unit from currencies where kind = 'gold'"))
                .ToDictionary(c => c.Code, c => c.Unit);
            var names = (await conn.QueryAsync<(string Code, string Name)>(
                "select code, name from accounts where company_id = @companyId and code ~ '^11[123]'", new { companyId })).ToDictionary(a => a.Code, a => a.Name);
            // Số dư ban đầu / chứng từ không ghi TK ngân hàng: nếu TK 112x chỉ có đúng một TK ngân hàng thì gán cho TK đó.
            int? OnlyBank(string acc) { var b = banks.Where(x => x.GlAccount == acc).ToList(); return b.Count == 1 ? b[0].Id : null; }
            // Tách theo loại tiền: TK ngân hàng theo loại tiền của tài khoản ngân hàng; quỹ / TK ngoại tệ, vàng (1112, 1113, 1122, 1123) chưa gắn
            // tài khoản ngân hàng theo loại tiền của bút toán (USD, XAU…); TK tiền Việt gộp một dòng VND.
            static bool FcAccount(string a) => a.StartsWith("1112") || a.StartsWith("1113") || a.StartsWith("1122") || a.StartsWith("1123");
            var rows = raw.Select(x => x with { BankId = x.BankId ?? (x.Account.StartsWith("112") ? OnlyBank(x.Account) : null) })
                .GroupBy(x =>
                {
                    var bank = banks.FirstOrDefault(b => b.Id == x.BankId);
                    var cur = bank.Id != 0 ? bank.Currency.Trim() : FcAccount(x.Account) && x.Currency != "VND" ? x.Currency : "VND";
                    return (x.Account, x.BankId, Cur: cur);
                })
                .Select(g =>
                {
                    var b = banks.FirstOrDefault(x => x.Id == g.Key.BankId);
                    var op = g.Sum(x => x.Op); var dr = g.Sum(x => x.Dr); var cr = g.Sum(x => x.Cr);
                    var fc = g.Key.Cur != "VND";
                    return new
                    {
                        account = g.Key.Account, account_name = names.GetValueOrDefault(g.Key.Account), bank_account_id = g.Key.BankId,
                        bank = b.Id == 0 ? (g.Key.Account.StartsWith("112") ? "(chưa ghi TK ngân hàng)" : null) : $"{b.Code} · {b.AccountNo} · {b.BankName}",
                        kind = g.Key.Account.StartsWith("111") ? "cash" : g.Key.Account.StartsWith("112") ? "bank" : "transit",
                        currency = g.Key.Cur, unit = units.GetValueOrDefault(g.Key.Cur),
                        opening = op, debit = dr, credit = cr, closing = op + dr - cr,
                        // Chỉ cộng nguyên tệ đúng loại tiền của dòng (bên Có 1121 của phiếu mua vàng mang XAU nhưng là dòng VND).
                        closing_fc = fc ? g.Where(x => x.Currency == g.Key.Cur).Sum(x => x.OpFc + x.DrFc - x.CrFc) : (decimal?)null,
                    };
                })
                .Where(x => x.opening != 0 || x.debit != 0 || x.credit != 0)
                .OrderBy(x => x.account, StringComparer.Ordinal).ThenBy(x => x.bank)
                .ToList();
            return Results.Ok(rows);
        });

        // Bảng cân đối phát sinh theo ngày của một tài khoản: số dư đầu, phát sinh nợ / có từng ngày, số dư cuối ngày.
        r.MapGet("/account-daily", async (HttpContext ctx, Db db, string account, DateTime from, DateTime to, int? partnerId) =>
        {
            if (string.IsNullOrWhiteSpace(account)) throw new ErpException("Chưa chọn tài khoản.");
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            if ((to - from).TotalDays > 3700) throw new ErpException("Khoảng thời gian tối đa 10 năm.");
            var companyId = ctx.CompanyId();
            var prefix = account.Trim() + "%";
            await using var conn = await db.OpenAsync();
            var opening = await conn.ExecuteScalarAsync<decimal>("""
                select coalesce((select sum(debit - credit) from opening_balances where company_id = @companyId and account like @prefix
                                 and (@partnerId::int is null or partner_id = @partnerId)), 0)
                     + coalesce((select sum(debit - credit) from ledger_entries where company_id = @companyId and account like @prefix
                                 and (@partnerId::int is null or partner_id = @partnerId) and posting_date < @from::date), 0)
                """, new { companyId, prefix, partnerId, from = from.Date });
            var days = await conn.QueryAsync<DayRow>("""
                select posting_date::timestamp as "Date", sum(debit) as "Debit", sum(credit) as "Credit", count(distinct voucher_id)::int as "Vouchers"
                from ledger_entries where company_id = @companyId and account like @prefix and (@partnerId::int is null or partner_id = @partnerId)
                  and posting_date between @from::date and @to::date
                group by 1 order by 1
                """, new { companyId, prefix, partnerId, from = from.Date, to = to.Date });
            var bal = opening;
            var rows = days.Select(d =>
            {
                var open = bal;
                bal += d.Debit - d.Credit;
                return new { date = d.Date, opening = open, debit = d.Debit, credit = d.Credit, closing = bal, vouchers = d.Vouchers };
            }).ToList();
            return Results.Ok(new { opening, closing = bal, rows });
        });

        // Sổ nhật ký thu tiền (Nợ TK tiền) / chi tiền (Có TK tiền): từng dòng + tổng theo TK đối ứng.
        r.MapGet("/cash-journal", async (HttpContext ctx, Db db, string kind, string? account, DateTime from, DateTime to) =>
        {
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            var receipt = kind != "payment";
            var acc = string.IsNullOrWhiteSpace(account) ? "111" : account.Trim();
            if (!acc.StartsWith("11")) throw new ErpException("Sổ nhật ký thu / chi tiền chỉ dùng cho TK tiền (111, 112, 113).");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync("""
                select l.posting_date, l.voucher_date, l.voucher_id, l.voucher_type, l.voucher_no, coalesce(l.description, v.description) as description,
                       l.account, l.contra_account, a.name as contra_name, case when @receipt then l.debit else l.credit end as amount,
                       p.code as partner_code, coalesce(v.partner_name, p.name) as partner_name
                from ledger_entries l join vouchers v on v.id = l.voucher_id left join partners p on p.id = l.partner_id
                left join accounts a on a.company_id = l.company_id and a.code = l.contra_account
                where l.company_id = @companyId and l.account like @prefix and l.posting_date between @from::date and @to::date
                  and (case when @receipt then l.debit else l.credit end) > 0
                order by l.posting_date, l.voucher_no, l.id
                """, new { companyId, prefix = acc + "%", receipt, from = from.Date, to = to.Date })).ToList();
            var byContra = rows.GroupBy(x => ((string)x.contra_account, (string?)x.contra_name))
                .Select(g => new { account = g.Key.Item1, name = g.Key.Item2, amount = g.Sum(x => (decimal)x.amount), lines = g.Count() })
                .OrderByDescending(x => x.amount).ToList();
            return Results.Ok(new { rows, by_contra = byContra, total = rows.Sum(x => (decimal)x.amount) });
        });

        // Sổ nhật ký mua hàng (S03a3-DN): mua chịu — Có TK phải trả người bán (331), cột Nợ hàng hoá 156 / nguyên liệu, vật liệu 152 / TK khác.
        // Sổ nhật ký bán hàng (S03a4-DN): bán chịu — Nợ TK phải thu người mua (131), cột Có doanh thu hàng hoá 5111 / thành phẩm 5112 / dịch vụ 5113 / TK khác.
        // Không ghi: thanh toán (đối ứng TK tiền 11x), bù trừ trong chính TK công nợ, chênh lệch tỷ giá (413, 515, 635). Một dòng = một chứng từ × một TK đối ứng.
        r.MapGet("/trade-journal", async (HttpContext ctx, Db db, string kind, string? account, DateTime from, DateTime to) =>
        {
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            var sale = kind == "sale";
            if (!sale && kind != "purchase") throw new ErpException("Loại sổ phải là sale hoặc purchase.");
            var acc = string.IsNullOrWhiteSpace(account) ? (sale ? "131" : "331") : account.Trim();
            if (!acc.StartsWith(sale ? "131" : "331"))
                throw new ErpException(sale ? "Sổ nhật ký bán hàng dùng TK phải thu người mua (131…)." : "Sổ nhật ký mua hàng dùng TK phải trả người bán (331…).");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync<TradeJournalRow>("""
                select min(l.posting_date)::timestamp as "PostingDate", min(l.voucher_date)::timestamp as "VoucherDate", l.voucher_id as "VoucherId",
                       min(l.voucher_type) as "VoucherType", min(l.voucher_no) as "VoucherNo", min(v.invoice_no) as "InvoiceNo",
                       coalesce(min(v.description), min(l.description)) as "Description", min(p.code) as "PartnerCode",
                       coalesce(min(nullif(trim(v.partner_name), '')), min(p.name)) as "PartnerName", l.contra_account as "ContraAccount",
                       sum(case when @sale then l.debit else l.credit end) as "Amount"
                from ledger_entries l join vouchers v on v.id = l.voucher_id left join partners p on p.id = l.partner_id
                where l.company_id = @companyId and l.account like @prefix and l.posting_date between @from::date and @to::date
                  and (case when @sale then l.debit else l.credit end) <> 0
                  and l.contra_account not like '11%' and l.contra_account not like @self and l.contra_account not like '413%'
                  and l.contra_account not like '515%' and l.contra_account not like '635%'
                group by l.voucher_id, l.contra_account
                order by 1, 5, 10
                """, new { companyId, prefix = acc + "%", self = (sale ? "131" : "331") + "%", sale, from = from.Date, to = to.Date })).ToList();
            string Col(string c) => sale
                ? c.StartsWith("5111") ? "goods" : c.StartsWith("5112") ? "finished" : c.StartsWith("5113") ? "service" : "other"
                : c.StartsWith("156") ? "goods" : c.StartsWith("152") ? "material" : "other";
            var list = rows.OrderBy(x => x.PostingDate).ThenBy(x => x.VoucherNo).ThenBy(x => Col(x.ContraAccount) == "other" ? 1 : 0).ThenBy(x => x.ContraAccount)
                .Select(x =>
            {
                var col = Col(x.ContraAccount);
                return new
                {
                    posting_date = x.PostingDate, voucher_date = x.VoucherDate, voucher_id = x.VoucherId, voucher_type = x.VoucherType, voucher_no = x.VoucherNo,
                    invoice_no = x.InvoiceNo, description = x.Description, partner_code = x.PartnerCode, partner_name = x.PartnerName,
                    contra_account = x.ContraAccount, amount = x.Amount,
                    goods = col == "goods" ? x.Amount : 0, material = col == "material" ? x.Amount : 0, finished = col == "finished" ? x.Amount : 0,
                    service = col == "service" ? x.Amount : 0, other_account = col == "other" ? x.ContraAccount : null, other_amount = col == "other" ? x.Amount : 0,
                };
            }).ToList();
            var byContra = rows.GroupBy(x => x.ContraAccount).Select(g => new { account = g.Key, amount = g.Sum(x => x.Amount) })
                .OrderBy(x => x.account).ToList();
            return Results.Ok(new { account = acc, rows = list, by_contra = byContra, total = rows.Sum(x => x.Amount) });
        });

        // ---- Lập phiếu thu / chi từ hoá đơn ----
        var c = api.MapGroup("/cash").RequireAuthorization().CompanyScope();

        // Hoá đơn còn nợ của đối tượng (theo tuổi nợ: đã trừ tiền đã thu / trả, kể cả tự trừ theo hạn).
        c.MapGet("/open-invoices", async (HttpContext ctx, Db db, string kind, int partnerId, string? account) =>
        {
            var debt = string.IsNullOrWhiteSpace(account) ? (kind == "payment" ? "331" : "131") : account.Trim();
            await using var conn = await db.OpenAsync();
            var p = (await DebtEndpoints.AgingAsync(conn, ctx.CompanyId(), debt, DateTime.Today, partnerId)).Partners.FirstOrDefault();
            var blocked = await InvoiceMatchStore.BlockedAsync(conn, null, ctx.CompanyId(),
                (p?.Docs ?? []).Where(d => d.VoucherType == "MH" && d.VoucherId is not null).Select(d => d.VoucherId!.Value));
            return Results.Ok(new
            {
                account = debt, advance = p?.Advance ?? 0,
                rows = (p?.Docs ?? []).Where(d => d.Kind != "opening-rest").Select(d => new
                {
                    d.Kind, d.VoucherId, d.OpeningId, d.VoucherType, d.DocNo, d.InvoiceNo, d.DocDate, d.DueDate, d.Amount, d.Paid, d.Remaining, d.DaysOverdue,
                    blocked_reason = d.VoucherId is long bv ? blocked.GetValueOrDefault(bv) : null,
                }),
                undetailed = (p?.Docs ?? []).Where(d => d.Kind == "opening-rest").Sum(d => d.Remaining),
            });
        }).RequirePerm(Perm.VoucherView);

        c.MapPost("/from-invoices", async (HttpContext ctx, Db db, VoucherService vouchers, CashFromInvoicesInput input) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var r = await CreateFromInvoicesAsync(conn, tx, vouchers, ctx.CompanyId(), ctx.UserId(), input);
            await tx.CommitAsync();
            return Results.Ok(new { id = r.Id, voucher_no = r.No, voucher_type = r.Type, total = r.Total });
        }).RequirePerm(Perm.VoucherPost);
    }

    internal sealed record FromInvoicesResult(long Id, string No, string Type, decimal Total);

    /// <summary>Lập một chứng từ thu / chi tiền (đã ghi sổ) cho các hoá đơn còn nợ của một đối tượng và đối trừ đích danh — trong giao dịch của bên gọi.</summary>
    internal static async Task<FromInvoicesResult> CreateFromInvoicesAsync(Npgsql.NpgsqlConnection conn, Npgsql.NpgsqlTransaction tx,
        VoucherService vouchers, int companyId, int userId, CashFromInvoicesInput input)
    {
        var receipt = input.Kind != "payment";
        if (input.Items is not { Count: > 0 } || input.Items.All(i => i.Amount <= 0)) throw new ErpException("Chưa chọn hoá đơn nào.");
        var items = input.Items.Where(i => i.Amount > 0).ToList();
        if (items.Any(i => decimal.Round(i.Amount, 0) != i.Amount)) throw new ErpException("Số tiền VND không có số lẻ.");
        var cash = (input.CashAccount ?? "").Trim();
        if (!cash.StartsWith("111") && !cash.StartsWith("112")) throw new ErpException("TK tiền phải là 111x (tiền mặt) hoặc 112x (ngân hàng).");
        var bank = cash.StartsWith("112");
        if (bank && input.BankAccountId is null) throw new ErpException("Chọn tài khoản ngân hàng.");
        var type = receipt ? (bank ? "BC" : "PT") : (bank ? "BN" : "PC");
        var debt = await DebtSettlementEndpoints.CheckAccount(conn, tx, companyId, string.IsNullOrWhiteSpace(input.DebtAccount) ? (receipt ? "131" : "331") : input.DebtAccount);
        var docs = (await DebtSettlementEndpoints.WorkspaceAsync(conn, tx, companyId, debt, input.PartnerId)).Invoices;
        var lines = new List<VoucherLineInput>();
        foreach (var it in items)
        {
            var d = docs.FirstOrDefault(x => (it.InvoiceVoucherId is long v && x.VoucherId == v) || (it.OpeningInvoiceId is int o && x.OpeningInvoiceId == o))
                ?? throw new ErpException("Có hoá đơn không thuộc đối tượng / tài khoản đã chọn.");
            var label = d.InvoiceNo is { Length: > 0 } inv && inv != d.DocNo ? $"{d.DocNo} (HĐ {inv})" : d.DocNo;
            lines.Add(new(receipt ? null : debt, receipt ? debt : null, it.Amount,
                $"{(receipt ? "Thu" : "Trả")} tiền hoá đơn {label}", input.PartnerId, null));
        }
        var desc = string.IsNullOrWhiteSpace(input.Description)
            ? $"{(receipt ? "Thu tiền" : "Trả tiền")} {items.Count} hoá đơn" : input.Description.Trim();
        var id = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, new VoucherInput(
            type, null, input.Date.Date, null, input.PartnerId, null, null, null, desc, "VND", 1, bank ? input.BankAccountId : null, cash, 0, true, lines));
        await DebtSettlementEndpoints.SaveItemsAsync(conn, tx, companyId, userId, debt, input.PartnerId,
            items.Select(i => new SettlementItem(id, i.InvoiceVoucherId, i.OpeningInvoiceId, i.Amount)).ToList());
        var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @id", new { id }, tx);
        return new(id, no ?? "", type, items.Sum(i => i.Amount));
    }
}
