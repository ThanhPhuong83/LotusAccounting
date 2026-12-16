using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record TaxAllocationInput(string Kind, string? PeriodType, DateTime? PeriodEnd, decimal Amount);
public sealed record TaxAllocationsInput(List<TaxAllocationInput>? Items);
public sealed record TaxVoucherAllocations(long Id, List<TaxAllocationInput>? Items);
public sealed record TaxBulkAllocationsInput(List<TaxVoucherAllocations>? Vouchers);

/// <summary>
/// Loại thuế, kỳ tính thuế của tiền nộp thuế (243): mỗi chứng từ Nợ 333x / Có 11x chia cho một hay nhiều loại × kỳ. Tách thuế nộp thay nhà thầu nước ngoài khỏi
/// thuế của đơn vị trên cùng TK 33311 / 3334 và tiền nộp quyết toán / tạm nộp TNDN của từng năm. Không đổi sổ cái.
/// </summary>
public static class TaxAllocations
{
    internal sealed record Allocation(long VoucherId, DateTime Date, string Kind, string? PeriodType, DateTime? PeriodEnd, decimal Amount)
    {
        public string? Key => PeriodType is null || PeriodEnd is null ? null : TaxDebtRules.PeriodKey(PeriodType[0], PeriodEnd.Value);
    }

    /// <summary>Chứng từ nộp đã bị huỷ bằng bút toán huỷ: tiền nộp không còn, không tính phần đã ghi loại / kỳ.</summary>
    internal const string NotReversed = "v.reversal_of is null and not exists(select 1 from vouchers r where r.reversal_of = v.id and r.status = 'posted')";

    internal static async Task<List<Allocation>> LoadAsync(IDbConnection conn, IDbTransaction? tx, int companyId, DateTime asOf)
        => (await conn.QueryAsync<Allocation>($"""
            select a.voucher_id as "VoucherId", v.posting_date::timestamp as "Date", a.kind as "Kind", a.period_type::text as "PeriodType",
                   a.period_end::timestamp as "PeriodEnd", a.amount as "Amount"
            from tax_payment_allocations a join vouchers v on v.id = a.voucher_id
            where a.company_id = @companyId and v.status = 'posted' and v.posting_date <= @asOf::date and {NotReversed}
            order by v.posting_date, a.id
            """, new { companyId, asOf }, tx)).ToList();

    /// <summary>Thuế GTGT nộp thay nhà thầu còn trên TK 33311 đến hết ngày: số ghi ở chứng từ NT − tiền nộp đã ghi loại thuế GTGT nhà thầu (không âm).</summary>
    internal static async Task<decimal> ContractorVatOutstandingAsync(IDbConnection conn, IDbTransaction? tx, int companyId, DateTime asOf)
    {
        var due = await conn.ExecuteScalarAsync<decimal>("""
            select coalesce(sum(credit - debit), 0) from ledger_entries
            where company_id = @companyId and account = '33311' and voucher_type = 'NT' and posting_date <= @asOf::date
            """, new { companyId, asOf }, tx);
        if (due <= 0) return 0;
        var paid = (await LoadAsync(conn, tx, companyId, asOf)).Where(a => a.Kind == TaxPaymentEndpoints.ContractorVat).Sum(a => a.Amount);
        return Math.Max(0, due - paid);
    }

    /// <summary>Số tiền nộp thuế của chứng từ theo TK 333x (dòng Nợ 333x / Có 11x).</summary>
    private static async Task<List<(string Account, decimal Amount)>> PaidAsync(IDbConnection conn, IDbTransaction? tx, long voucherId)
        => (await conn.QueryAsync<(string, decimal)>("""
            select debit_account, sum(amount_vnd) from voucher_lines where voucher_id = @voucherId and debit_account like '333%' and credit_account like '11%' group by 1
            """, new { voucherId }, tx)).ToList();

    private static string? Problem(IEnumerable<(string Kind, decimal Amount)> items, List<(string Account, decimal Amount)> paid)
    {
        foreach (var g in items.GroupBy(i => TaxPaymentEndpoints.KindOf(i.Kind).Prefix))
        {
            var have = paid.Where(p => p.Account.StartsWith(g.Key, StringComparison.Ordinal)).Sum(p => p.Amount);
            if (g.Sum(i => i.Amount) > have)
                return $"TK {g.Key}: số đã ghi theo loại thuế / kỳ {DebtSettlementEndpoints.Vnd(g.Sum(i => i.Amount))} nhiều hơn số nộp trên chứng từ {DebtSettlementEndpoints.Vnd(have)}";
        }
        return null;
    }

    /// <summary>Sửa chứng từ nộp thuế: số tiền mới không được nhỏ hơn phần đã ghi loại / kỳ.</summary>
    internal static async Task EnsureFitsAsync(IDbConnection conn, IDbTransaction tx, long voucherId)
    {
        var items = (await conn.QueryAsync<(string Kind, decimal Amount)>("select kind, amount from tax_payment_allocations where voucher_id = @voucherId", new { voucherId }, tx)).ToList();
        if (items.Count == 0) return;
        if (Problem(items, await PaidAsync(conn, tx, voucherId)) is string p)
            throw new ErpException($"{p} — sửa loại thuế, kỳ của chứng từ ở màn Nộp thuế (Chứng từ nộp thuế) trước.");
    }

    /// <summary>Ghi lại toàn bộ loại thuế / kỳ của một chứng từ (danh sách rỗng = bỏ ghi).</summary>
    internal static async Task SaveAsync(IDbConnection conn, IDbTransaction tx, int companyId, int userId, long voucherId, IReadOnlyList<TaxAllocationInput> items)
    {
        foreach (var i in items)
        {
            var k = TaxPaymentEndpoints.KindOf(i.Kind);
            if (i.Amount <= 0 || decimal.Round(i.Amount, 0) != i.Amount) throw new ErpException($"{k.Name}: số tiền phải lớn hơn 0, không có số lẻ.");
            if ((i.PeriodType is null) != (i.PeriodEnd is null)) throw new ErpException($"{k.Name}: chọn đủ kỳ tính thuế.");
            if (i.PeriodType is string t && !ValidPeriod(k, t, i.PeriodEnd!.Value.Date)) throw new ErpException($"{k.Name}: kỳ tính thuế không hợp lệ.");
        }
        if (items.GroupBy(i => (i.Kind, i.PeriodType, i.PeriodEnd)).Any(g => g.Count() > 1)) throw new ErpException("Một loại thuế, một kỳ chỉ ghi một dòng.");
        if (Problem(items.Select(i => (i.Kind, i.Amount)), await PaidAsync(conn, tx, voucherId)) is string p) throw new ErpException(p + ".");
        await conn.ExecuteAsync("delete from tax_payment_allocations where voucher_id = @voucherId", new { voucherId }, tx);
        foreach (var i in items)
            await conn.ExecuteAsync("""
                insert into tax_payment_allocations(company_id, voucher_id, kind, period_type, period_end, amount, created_by)
                values (@companyId, @voucherId, @Kind, @PeriodType, @PeriodEnd::date, @Amount, @userId)
                """, new { companyId, voucherId, i.Kind, i.PeriodType, i.PeriodEnd, i.Amount, userId }, tx);
    }

    /// <summary>Kỳ phải đúng ngày cuối kỳ và đúng kiểu kỳ của loại thuế (quyết toán năm chỉ TNDN; từng lần phát sinh chỉ thuế nhà thầu, khoản nộp ngay).</summary>
    private static bool ValidPeriod(TaxPaymentEndpoints.TaxKind k, string type, DateTime end)
    {
        var monthEnd = end.AddDays(1).Day == 1;
        return type switch
        {
            "O" => !k.Contractor,
            "D" => k.Contractor || k.Immediate || k.ImmediateTypes is not null,
            "M" => monthEnd && k.Code != "cit" && !k.Immediate,
            "Q" => monthEnd && end.Month % 3 == 0 && !k.Monthly && !k.Immediate && !k.Contractor,
            "Y" => k.Code == "cit" && end is { Month: 12, Day: 31 },
            _ => false,
        };
    }

    private static async Task AssignAsync(IDbConnection conn, IDbTransaction tx, int companyId, int userId, long id, List<TaxAllocationInput> items)
    {
        var no = await conn.ExecuteScalarAsync<string?>("select voucher_no from vouchers where id = @id and company_id = @companyId and status = 'posted' for update",
            new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy chứng từ nộp thuế đã ghi sổ.", 404);
        await SaveAsync(conn, tx, companyId, userId, id, items);
        await Audit.WriteAsync(conn, tx, companyId, userId, "tax-period", "voucher", id, items.Count == 0 ? $"{no}: bỏ ghi loại thuế, kỳ"
            : $"{no}: " + string.Join("; ", items.Select(x => $"{TaxPaymentEndpoints.KindOf(x.Kind).Name} "
                + $"{(x.PeriodType is string pt ? TaxDebtRules.PeriodLabel(pt[0], x.PeriodEnd!.Value) : "chưa ghi kỳ")} {x.Amount:0}")));
    }

    /// <summary>
    /// Chứng từ nộp từ <see cref="TaxDebtRules.NoAutoFrom"/> còn phần chưa ghi kỳ, kèm kỳ gợi ý (hạn sớm nhất trước) và toàn bộ phần ghi của chứng từ nếu nhận gợi ý.
    /// </summary>
    private static async Task<IEnumerable<object>> SuggestAsync(IDbConnection conn, int companyId, DateTime asOf)
    {
        var s = await SystemExtraEndpoints.SettingsAsync(conn, companyId);
        var status = (await TaxPaymentEndpoints.StatusAsync(conn, companyId, asOf, s)).Where(k => k.Result.Unassigned > 0 || k.Kind.Contractor).ToList();
        if (status.All(k => k.Result.Unassigned <= 0)) return [];
        var paid = (await conn.QueryAsync<(long Id, string Type, string No, DateTime Date, string? Description, string Account, decimal Amount)>($"""
            select v.id, v.voucher_type, v.voucher_no, v.posting_date::timestamp, v.description, l.debit_account, sum(l.amount_vnd)
            from vouchers v join voucher_lines l on l.voucher_id = v.id
            where v.company_id = @companyId and v.status = 'posted' and v.posting_date between @from::date and @asOf::date and {NotReversed}
              and v.voucher_type <> 'TL' and l.debit_account like '333%' and l.credit_account like '11%'
            group by 1, 2, 3, 4, 5, 6
            """, new { companyId, from = TaxDebtRules.NoAutoFrom, asOf })).ToList();
        var saved = (await LoadAsync(conn, null, companyId, asOf)).ToLookup(a => a.VoucherId);
        var lines = new List<(long Id, TaxPaymentEndpoints.TaxKind Kind, TaxDebtRules.PeriodSuggestion S)>();
        foreach (var k in status.Where(k => k.Result.Unassigned > 0))
        {
            var held = paid.GroupBy(p => p.Id).Select(g =>
            {
                var tags = saved[g.Key].ToList();
                // Đã ghi loại thuế nhưng chưa ghi kỳ; chưa ghi loại thuế thì là thuế của đơn vị.
                var open = tags.Where(a => a.Kind == k.Kind.Code && a.PeriodType is null).Sum(a => a.Amount);
                if (!k.Kind.Contractor)
                    open += g.Where(p => p.Account.StartsWith(k.Kind.Prefix, StringComparison.Ordinal)).Sum(p => p.Amount)
                        - tags.Where(a => TaxPaymentEndpoints.KindOf(a.Kind).Prefix == k.Kind.Prefix).Sum(a => a.Amount);
                return new TaxDebtRules.HeldPayment(g.Key, g.First().Date, open);
            }).Where(h => h.Amount > 0);
            lines.AddRange(TaxDebtRules.SuggestPeriods(k.Result.Rows, held, k.Result.Unassigned).Select(x => (x.VoucherId, k.Kind, x)));
        }
        return lines.GroupBy(x => x.Id).OrderBy(g => paid.First(p => p.Id == g.Key).Date).ThenBy(g => g.Key).Select(g =>
        {
            var f = paid.First(p => p.Id == g.Key);
            var items = saved[g.Key].Select(a => new TaxAllocationInput(a.Kind, a.PeriodType, a.PeriodEnd, a.Amount)).ToList();
            foreach (var (_, kind, x) in g)
            {
                // Phần đã ghi loại thuế, chưa ghi kỳ chuyển sang kỳ gợi ý; cùng kỳ đã ghi thì cộng thêm.
                var left = x.Amount;
                var none = items.FindIndex(i => i.Kind == kind.Code && i.PeriodType is null);
                if (none >= 0)
                {
                    var take = Math.Min(left, items[none].Amount);
                    if (take == items[none].Amount) items.RemoveAt(none);
                    else items[none] = items[none] with { Amount = items[none].Amount - take };
                }
                var end = DateTime.ParseExact(x.Key[2..], "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                var same = items.FindIndex(i => i.Kind == kind.Code && i.PeriodType == x.Key[..1] && i.PeriodEnd == end);
                if (same >= 0) items[same] = items[same] with { Amount = items[same].Amount + x.Amount };
                else items.Add(new(kind.Code, x.Key[..1], end, x.Amount));
            }
            // Cùng TK còn thuế nộp thay nhà thầu chưa nộp mà chứng từ chưa ghi loại thuế: phải soát, không chọn sẵn.
            var contractor = g.Any(x => !x.Kind.Contractor && !saved[g.Key].Any(a => a.Kind == x.Kind.Code)
                && status.Any(c => c.Kind.Contractor && c.Kind.Prefix == x.Kind.Prefix && c.Result.Rows.Any(r => r.Unpaid > 0)));
            return (object)new
            {
                id = f.Id, voucher_type = f.Type, voucher_no = f.No, date = f.Date, description = f.Description, amount = paid.Where(p => p.Id == g.Key).Sum(p => p.Amount),
                contractor, items,
                lines = g.Select(x => new { kind = x.Kind.Code, kind_name = x.Kind.Name, period = TaxDebtRules.PeriodLabel(x.S.Key[0],
                    DateTime.ParseExact(x.S.Key[2..], "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)), due = x.S.Due, amount = x.S.Amount }),
            };
        }).ToList();
    }

    public static void Map(RouteGroupBuilder t)
    {
        // Chứng từ nộp thuế trong khoảng ngày kèm loại thuế / kỳ đã ghi.
        t.MapGet("/payment-vouchers", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync<(long Id, string Type, string No, DateTime Date, string? Description, string Account, decimal Amount)>($"""
                select v.id, v.voucher_type, v.voucher_no, v.posting_date::timestamp, v.description, l.debit_account, sum(l.amount_vnd)
                from vouchers v join voucher_lines l on l.voucher_id = v.id
                where v.company_id = @companyId and v.status = 'posted' and v.posting_date between @from::date and @to::date and {NotReversed}
                  and v.voucher_type <> 'TL' and l.debit_account like '333%' and l.credit_account like '11%'
                group by 1, 2, 3, 4, 5, 6 order by v.posting_date desc, v.id desc
                """, new { companyId, from = from.Date, to = to.Date })).ToList();
            var alloc = (await LoadAsync(conn, null, companyId, to.Date)).ToLookup(a => a.VoucherId);
            return Results.Ok(rows.GroupBy(r => r.Id).Select(g =>
            {
                var f = g.First();
                var items = alloc[g.Key].ToList();
                return new
                {
                    id = f.Id, voucher_type = f.Type, voucher_no = f.No, date = f.Date, description = f.Description,
                    accounts = g.Select(x => new { account = x.Account, amount = x.Amount }), amount = g.Sum(x => x.Amount),
                    allocated = items.Sum(a => a.Amount), unallocated = g.Sum(x => x.Amount) - items.Where(a => a.Key is not null).Sum(a => a.Amount),
                    items = items.Select(a => new
                    {
                        kind = a.Kind, kind_name = TaxPaymentEndpoints.KindOf(a.Kind).Name, period_type = a.PeriodType, period_end = a.PeriodEnd, amount = a.Amount,
                        period = a.Key is null ? null : TaxDebtRules.PeriodLabel(a.PeriodType![0], a.PeriodEnd!.Value),
                    }),
                };
            }));
        }).RequirePerm(Perm.ReportView);

        t.MapPut("/payment-vouchers/{id:long}/allocations", async (HttpContext ctx, Db db, long id, TaxAllocationsInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await AssignAsync(conn, tx, companyId, ctx.UserId(), id, i.Items ?? []);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        // Ghi kỳ cho nhiều chứng từ một lần (theo bảng gợi ý đã soát).
        t.MapPost("/payment-vouchers/allocations", async (HttpContext ctx, Db db, TaxBulkAllocationsInput i) =>
        {
            var list = i.Vouchers ?? [];
            if (list.Count == 0) throw new ErpException("Chưa chọn chứng từ nào.");
            if (list.GroupBy(x => x.Id).Any(g => g.Count() > 1)) throw new ErpException("Một chứng từ chỉ ghi một lần.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            foreach (var x in list.OrderBy(x => x.Id)) await AssignAsync(conn, tx, companyId, ctx.UserId(), x.Id, x.Items ?? []);
            await tx.CommitAsync();
            return Results.Ok(new { count = list.Count });
        }).RequirePerm(Perm.VoucherPost);

        // Gợi ý ghi kỳ cho tiền nộp chưa ghi kỳ: kỳ còn nợ có hạn sớm nhất trước. Không ghi gì — người dùng soát rồi gửi "items" của từng chứng từ.
        t.MapGet("/payment-suggestions", async (HttpContext ctx, Db db, DateTime? asOf) =>
        {
            var companyId = ctx.CompanyId();
            var date = (asOf ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            return Results.Ok(await SuggestAsync(conn, companyId, date));
        }).RequirePerm(Perm.ReportView);

        // Kỳ chọn được của một loại thuế: kỳ có số phải nộp và các kỳ gần đây (nộp trước khi ghi nhận số thuế).
        t.MapGet("/payment-periods", async (HttpContext ctx, Db db, string kind) =>
        {
            var companyId = ctx.CompanyId();
            var k = TaxPaymentEndpoints.KindOf(kind);
            var today = DateTime.Today;
            await using var conn = await db.OpenAsync();
            var s = await SystemExtraEndpoints.SettingsAsync(conn, companyId);
            var off = s.Holidays.Select(d => d.Date).ToHashSet();
            var rows = (await TaxPaymentEndpoints.StatusAsync(conn, companyId, today, s)).First(x => x.Kind.Code == kind).Result.Rows;
            var list = rows.Where(r => r.Key is not null).GroupBy(r => r.Key!)
                .ToDictionary(g => g.Key, g => (End: g.First().PeriodEnd, Amount: g.Sum(r => r.Amount), Unpaid: g.Sum(r => r.Unpaid), Due: (DateTime?)g.Min(r => r.Due)));
            if (!k.Immediate && !(k.Contractor && s.ContractorTaxPeriod == "D"))
                for (var n = 0; n < 12; n++)
                {
                    var p = TaxPaymentEndpoints.PeriodFor(k, today.AddMonths(-n), s, off);
                    list.TryAdd(p.Key, (p.End, 0, 0, p.Due));
                }
            if (k.Code == "cit")
                foreach (var y in new[] { today.Year, today.Year - 1, today.Year - 2 })
                    list.TryAdd(TaxDebtRules.PeriodKey('Y', new DateTime(y, 12, 31)), (new DateTime(y, 12, 31), 0, 0, null));
            return Results.Ok(list.OrderByDescending(x => x.Value.End).ThenBy(x => x.Key, StringComparer.Ordinal).Select(x => new
            {
                key = x.Key, period_type = x.Key[..1], period_end = x.Value.End, label = TaxDebtRules.PeriodLabel(x.Key[0], x.Value.End), amount = x.Value.Amount, unpaid = x.Value.Unpaid,
                due = x.Value.Due,
            }));
        }).RequirePerm(Perm.ReportView);
    }
}
