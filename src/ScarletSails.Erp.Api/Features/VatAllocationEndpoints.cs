using System.Data;
using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record VatUseRow(long VoucherId, string? InvoiceNo);
/// <param name="Use">nontaxable / shared / ineligible (mua vào), undeclared (bán ra); trống = bỏ đánh dấu.</param>
public sealed record VatUseInput(string Side, string? Use, List<VatUseRow>? Rows);
public sealed record VatAdjustmentInput(DateTime From, DateTime To, string Code, decimal Amount, string? Reason, string? DocumentNo, int? SourceFilingId = null);
public sealed record VatNondeductLine(string? DebitAccount, string? CreditAccount, decimal Amount);
/// <param name="Percent">0–100; null = bỏ tỷ lệ đã ghi.</param>
public sealed record VatSharedRatioInput(DateTime From, DateTime To, decimal? Percent, string? Basis);
public sealed record VatNondeductInput(DateTime From, DateTime To, List<VatNondeductLine>? Lines);

/// <summary>
/// Tờ khai 01/GTGT (244): mục đích sử dụng của hoá đơn (phân bổ thuế đầu vào), chỉ tiêu khai thêm [25] [32b] [34a] [37] [38] [39a] [40b] [42], gợi ý điều chỉnh từ tờ khai
/// bổ sung đã nộp, bút toán chuyển thuế không được khấu trừ khỏi TK 133.
/// </summary>
public static class VatAllocationEndpoints
{
    internal sealed record Adjustment(int Id, DateTime From, DateTime To, string Code, decimal Amount, string Reason, string? DocumentNo, int? SourceFilingId);
    private sealed record Use(long VoucherId, string InvoiceNo, string Kind);
    internal sealed record Filed(int Id, string Kind, int Year, int Period, int Version, DateTime To, decimal Carry, decimal CarryIn);

    /// <summary>Tờ khai bổ sung đã nộp làm đổi số còn được khấu trừ [43]: Delta = [43] lần này − lần trước.</summary>
    /// <param name="Adjacent">Kỳ liền trước kỳ đang xem — phần đổi đang nằm trong [22].</param>
    internal sealed record Suggestion(int FilingId, string Label, decimal Delta, bool Adjacent);

    // ---------------------------------------------------------------- đọc số liệu

    /// <summary>Mục đích sử dụng theo dòng bảng kê. Đổi số hoá đơn sau khi đánh dấu: chứng từ chỉ có một hoá đơn thì vẫn nhận; bút toán huỷ theo chứng từ gốc.</summary>
    internal static async Task<Func<FinancialEndpoints.VatRow, string?>> UsesAsync(IDbConnection conn, int companyId, string side, IReadOnlyCollection<FinancialEndpoints.VatRow> rows)
    {
        var ids = rows.Select(r => r.VoucherId).Distinct().ToArray();
        var origin = (await conn.QueryAsync<(long Id, long Of)>("select id, reversal_of from vouchers where id = any(@ids) and reversal_of is not null", new { ids }))
            .ToDictionary(x => x.Id, x => x.Of);
        var all = (await conn.QueryAsync<Use>("""
            select voucher_id as "VoucherId", invoice_no as "InvoiceNo", use as "Kind" from vat_uses
            where company_id = @companyId and side = @side and voucher_id = any(@ids)
            """, new { companyId, side, ids = ids.Concat(origin.Values).Distinct().ToArray() })).ToLookup(u => u.VoucherId);
        var invoices = rows.GroupBy(r => r.VoucherId).ToDictionary(g => g.Key, g => g.Select(r => r.InvoiceNo ?? "").Distinct().Count());
        string? Find(long id, FinancialEndpoints.VatRow r)
        {
            var list = all[id].ToList();
            return list.FirstOrDefault(u => u.InvoiceNo == (r.InvoiceNo ?? ""))?.Kind
                   ?? (list.Count == 1 && invoices[r.VoucherId] == 1 ? list[0].Kind : null);
        }
        return r => Find(r.VoucherId, r) ?? (origin.TryGetValue(r.VoucherId, out var of) ? Find(of, r) : null);
    }

    internal static async Task<List<Adjustment>> AdjustmentsAsync(IDbConnection conn, int companyId, DateTime? from = null, DateTime? to = null)
        => (await conn.QueryAsync<Adjustment>("""
            select id as "Id", period_from::timestamp as "From", period_to::timestamp as "To", code as "Code", amount as "Amount", reason as "Reason",
                   document_no as "DocumentNo", source_filing_id as "SourceFilingId"
            from vat_adjustments
            where company_id = @companyId and (@from::date is null or period_from >= @from::date) and (@to::date is null or period_to <= @to::date)
            order by code, id
            """, new { companyId, from, to })).ToList();

    /// <summary>Các lần khai 01/GTGT đã nộp kèm [43], [22].</summary>
    internal static async Task<List<Filed>> FiledAsync(IDbConnection conn, int companyId)
        => (await conn.QueryAsync<(int Id, string Kind, int Year, int Period, int Version, string Values)>("""
            select id, period_kind, year, period, version, values::text from tax_filings
            where company_id = @companyId and form = '01/GTGT' and status = 'filed' order by year, period, version
            """, new { companyId })).Select(r =>
        {
            var v = JsonSerializer.Deserialize<Dictionary<string, decimal>>(r.Values) ?? [];
            return new Filed(r.Id, r.Kind, r.Year, r.Period, r.Version, TaxFilingRules.Range(r.Kind, r.Year, r.Period).To, v.GetValueOrDefault("43"), v.GetValueOrDefault("22"));
        }).ToList();

    private static decimal Delta(Filed f, IEnumerable<Filed> all)
        => f.Version == 0 ? 0 : f.Carry - (all.FirstOrDefault(x => x.To == f.To && x.Version == f.Version - 1)?.Carry ?? f.Carry);

    /// <summary>
    /// [22] = [43] lần khai sau cùng đã nộp của kỳ liền trước, trừ phần đổi do các tờ khai bổ sung đã khai thành điều chỉnh [37] / [38] (không tính hai lần).
    /// </summary>
    internal static (decimal Carry, Filed Last, bool Excluded)? Prior(List<Filed> filed, DateTime from, IEnumerable<Adjustment> adjustments)
    {
        var group = filed.Where(f => f.To == from.Date.AddDays(-1)).OrderBy(f => f.Version).ToList();
        if (group.Count == 0) return null;
        var linked = adjustments.Select(a => a.SourceFilingId).OfType<int>().ToHashSet();
        var moved = group.Where(f => linked.Contains(f.Id)).Sum(f => Delta(f, group));
        return (group[^1].Carry - moved, group[^1], moved != 0);
    }

    /// <summary>Tờ khai bổ sung đã nộp của các kỳ trước, đổi [43] mà chưa khai điều chỉnh. Kỳ xa hơn kỳ liền trước: bỏ nếu kỳ kế tiếp đã nộp với [22] theo số mới.</summary>
    internal static List<Suggestion> Suggestions(List<Filed> filed, DateTime from, IEnumerable<Adjustment> adjustments)
    {
        var linked = adjustments.Select(a => a.SourceFilingId).OfType<int>().ToHashSet();
        var list = new List<Suggestion>();
        foreach (var f in filed.Where(f => f.Version > 0 && f.To < from.Date && !linked.Contains(f.Id)))
        {
            var d = Delta(f, filed);
            if (d == 0) continue;
            var adjacent = f.To == from.Date.AddDays(-1);
            if (!adjacent)
            {
                var next = filed.Where(x => x.To > f.To).OrderBy(x => x.To).ThenByDescending(x => x.Version).FirstOrDefault();
                if (next is null || next.CarryIn == filed.Where(x => x.To == f.To).Max(x => (x.Version, x.Carry)).Carry) continue;
            }
            list.Add(new Suggestion(f.Id, $"{TaxFilingRules.Label(f.Kind, f.Year, f.Period)} — {TaxFilingRules.VersionLabel(f.Version).ToLowerInvariant()}", d, adjacent));
        }
        return list;
    }

    /// <summary>Thuế không được khấu trừ của các kỳ trong khoảng đã chuyển khỏi TK 133 bằng phiếu kế toán.</summary>
    internal static async Task<decimal> BookedAsync(IDbConnection conn, int companyId, DateTime from, DateTime to)
        => await conn.ExecuteScalarAsync<decimal>("""
            select coalesce(sum(case when l.credit_account like '133%' then l.amount_vnd else 0 end - case when l.debit_account like '133%' then l.amount_vnd else 0 end), 0)
            from vat_nondeductible_vouchers n join vouchers v on v.id = n.voucher_id join voucher_lines l on l.voucher_id = v.id
            where n.company_id = @companyId and v.status = 'posted' and n.period_from >= @from::date and n.period_to <= @to::date
            """, new { companyId, from, to });

    internal const string PendingMessage = "Kỳ không có doanh thu nên không có tỷ lệ phân bổ thuế đầu vào dùng chung. Ghi tỷ lệ được khấu trừ và căn cứ ở Phân bổ, điều chỉnh trước khi chốt tờ khai.";

    internal sealed record ManualRatio(decimal Percent, string Basis);

    /// <summary>Tỷ lệ kế toán ghi cho đúng kỳ khai không có doanh thu.</summary>
    internal static Task<ManualRatio?> ManualRatioAsync(IDbConnection conn, int companyId, DateTime from, DateTime to)
        => conn.QuerySingleOrDefaultAsync<ManualRatio?>("""
            select percent as "Percent", basis as "Basis" from vat_shared_ratios where company_id = @companyId and period_from = @from::date and period_to = @to::date
            """, new { companyId, from = from.Date, to = to.Date });

    // ---------------------------------------------------------------- API

    private static readonly string[] SignedCodes = ["25"];
    private static readonly string[] NewFormCodes = ["32b", "34a"];

    public static void Map(RouteGroupBuilder api)
    {
        var t = api.MapGroup("/tax").RequireAuthorization().CompanyScope();

        // Đánh dấu mục đích sử dụng của một hay nhiều hoá đơn trên bảng kê.
        t.MapPut("/vat-uses", async (HttpContext ctx, Db db, VatUseInput i) =>
        {
            var use = string.IsNullOrWhiteSpace(i.Use) ? null : i.Use.Trim();
            if (i.Side is not ("in" or "out")) throw new ErpException("Bảng kê không hợp lệ.");
            if (use is not null && !(i.Side == "in" ? use is "nontaxable" or "shared" or "ineligible" : use == "undeclared")) throw new ErpException("Mục đích sử dụng không hợp lệ.");
            var rows = (i.Rows ?? []).DistinctBy(r => (r.VoucherId, r.InvoiceNo ?? "")).ToList();
            if (rows.Count == 0) throw new ErpException("Chọn hoá đơn cần đánh dấu.");
            if (rows.Count > 2000) throw new ErpException("Mỗi lần đánh dấu tối đa 2.000 hoá đơn.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var ids = rows.Select(r => r.VoucherId).Distinct().ToArray();
            if (await conn.ExecuteScalarAsync<int>("select count(*) from vouchers where company_id = @companyId and id = any(@ids)", new { companyId, ids }, tx) != ids.Length)
                throw new ErpException("Có chứng từ không thuộc đơn vị đang làm việc.", 404);
            foreach (var r in rows)
                await conn.ExecuteAsync(use is null ? "delete from vat_uses where voucher_id = @VoucherId and side = @Side and invoice_no = @no" : """
                    insert into vat_uses(company_id, voucher_id, side, invoice_no, use, updated_by) values (@companyId, @VoucherId, @Side, @no, @use, @u)
                    on conflict (voucher_id, side, invoice_no) do update set use = excluded.use, updated_by = excluded.updated_by, updated_at = now()
                    """, new { companyId, r.VoucherId, i.Side, no = r.InvoiceNo ?? "", use, u = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "vat-use", "voucher", rows.Count == 1 ? rows[0].VoucherId : null, $"{i.Side} {use ?? "bỏ đánh dấu"}: {rows.Count} hoá đơn");
            await tx.CommitAsync();
            return Results.Ok(new { count = rows.Count });
        }).RequirePerm(Perm.VoucherPost);

        // Tỷ lệ khấu trừ thuế dùng chung của kỳ không có doanh thu (249).
        t.MapPut("/vat-shared-ratio", async (HttpContext ctx, Db db, VatSharedRatioInput i) =>
        {
            var (from, to) = (i.From.Date, i.To.Date);
            VatReturnXml.PeriodOf(from, to);
            var companyId = ctx.CompanyId();
            var p = new { companyId, from, to, i.Percent, basis = i.Basis?.Trim(), u = ctx.UserId() };
            var label = $"kỳ {from:dd'/'MM'/'yyyy}–{to:dd'/'MM'/'yyyy}";
            await using var conn = await db.OpenAsync();
            if (i.Percent is not decimal pct)
            {
                await conn.ExecuteAsync("delete from vat_shared_ratios where company_id = @companyId and period_from = @from::date and period_to = @to::date", p);
                await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "vat_shared_ratios", null, $"Bỏ tỷ lệ khấu trừ thuế dùng chung {label}");
                return Results.Ok();
            }
            if (pct is < 0 or > 100 || decimal.Round(pct, 2) != pct) throw new ErpException("Tỷ lệ từ 0 đến 100%, tối đa 2 số lẻ.");
            if (string.IsNullOrEmpty(p.basis) || p.basis.Length > 500) throw new ErpException("Ghi căn cứ của tỷ lệ (tối đa 500 ký tự), ví dụ phương án sản xuất, kinh doanh hoặc văn bản của cơ quan thuế.");
            if ((await FinancialEndpoints.VatReturnFullAsync(conn, companyId, from, to)).Allocation.Ratio is not null)
                throw new ErpException("Kỳ này có doanh thu — tỷ lệ phân bổ tính theo doanh thu của kỳ, không ghi tay.");
            await conn.ExecuteAsync("""
                insert into vat_shared_ratios(company_id, period_from, period_to, percent, basis, updated_by) values (@companyId, @from::date, @to::date, @Percent, @basis, @u)
                on conflict (company_id, period_from, period_to) do update set percent = excluded.percent, basis = excluded.basis, updated_by = excluded.updated_by, updated_at = now()
                """, p);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "update", "vat_shared_ratios", null, $"Tỷ lệ khấu trừ thuế dùng chung {label}: {pct:0.##}% — {p.basis}");
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        t.MapPost("/vat-adjustments", async (HttpContext ctx, Db db, VatAdjustmentInput i) =>
        {
            var (from, to) = (i.From.Date, i.To.Date);
            VatReturnXml.PeriodOf(from, to);   // đúng một tháng hoặc một quý
            var companyId = ctx.CompanyId();
            var (code, amount, reason) = (i.Code?.Trim() ?? "", i.Amount, i.Reason?.Trim());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            if (i.SourceFilingId is int src)
            {
                var all = await AdjustmentsAsync(conn, companyId);
                var s = Suggestions(await FiledAsync(conn, companyId), from, all).FirstOrDefault(x => x.FilingId == src)
                    ?? throw new ErpException("Tờ khai bổ sung này không còn phần điều chỉnh chưa khai.");
                // Giảm số còn được khấu trừ → [37] (tăng số phải nộp); tăng → [38] — theo công thức [40a] = [36] − [22] + [37] − [38] − [39a].
                (code, amount) = (s.Delta < 0 ? "37" : "38", Math.Abs(s.Delta));
                reason = string.IsNullOrEmpty(reason) ? $"Theo tờ khai {s.Label}" : reason;
            }
            if (code is not ("25" or "32b" or "34a" or "37" or "38" or "39a" or "40b" or "42")) throw new ErpException("Chỉ tiêu không hợp lệ.");
            if (amount == 0 || decimal.Round(amount, 0) != amount) throw new ErpException("Số tiền khác 0, không có số lẻ.");
            if (amount < 0 && !SignedCodes.Contains(code)) throw new ErpException($"Chỉ tiêu [{code}] nhập số dương.");
            if (NewFormCodes.Contains(code) && from < VatAllocationRules.NewFormFrom) throw new ErpException($"Chỉ tiêu [{code}] chỉ có trên mẫu áp dụng từ kỳ tháng 7/2026.");
            if (string.IsNullOrEmpty(reason)) throw new ErpException("Ghi lý do / căn cứ điều chỉnh.");
            if (reason.Length > 500 || i.DocumentNo?.Trim().Length > 100) throw new ErpException("Lý do tối đa 500, số văn bản tối đa 100 ký tự.");
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into vat_adjustments(company_id, period_from, period_to, code, amount, reason, document_no, source_filing_id, created_by)
                values (@companyId, @from::date, @to::date, @code, @amount, @reason, @doc, @src, @u) returning id
                """, new { companyId, from, to, code, amount, reason, doc = string.IsNullOrWhiteSpace(i.DocumentNo) ? null : i.DocumentNo.Trim(), src = i.SourceFilingId, u = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "vat_adjustments", id, $"[{code}] {amount:0} kỳ {from:dd'/'MM'/'yyyy}–{to:dd'/'MM'/'yyyy}: {reason}");
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.VoucherPost);

        t.MapDelete("/vat-adjustments/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var d = await conn.ExecuteScalarAsync<string?>("delete from vat_adjustments where id = @id and company_id = @companyId returning '[' || code || '] ' || amount || ': ' || reason",
                new { id, companyId }) ?? throw new ErpException("Không tìm thấy dòng điều chỉnh.", 404);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "vat_adjustments", id, d);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);

        // Chuyển thuế không được khấu trừ của kỳ khỏi TK 133: Nợ TK chi phí / tài sản người dùng chọn, Có 1331 / 1332, ngày cuối kỳ.
        t.MapPost("/vat-nondeductible", async (HttpContext ctx, Db db, VoucherService vouchers, VatNondeductInput i) =>
        {
            var (from, to) = (i.From.Date, i.To.Date);
            VatReturnXml.PeriodOf(from, to);
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('vat-nondeductible:' || @companyId))", new { companyId }, tx);
            var r = await FinancialEndpoints.VatReturnFullAsync(conn, companyId, from, to);
            if (r.Allocation.Pending) throw new ErpException(PendingMessage, 409);
            var left = r.Allocation.NotDeductible - r.Booked;
            if (left <= 0) throw new ErpException("Kỳ này không còn thuế không được khấu trừ cần chuyển khỏi TK 133.");
            var lines = (i.Lines ?? []).Where(l => l.Amount != 0).ToList();
            if (lines.Count == 0) throw new ErpException("Nhập tài khoản ghi Nợ và số tiền.");
            foreach (var l in lines)
            {
                if (l.Amount <= 0 || decimal.Round(l.Amount, 0) != l.Amount) throw new ErpException("Số tiền từng dòng phải lớn hơn 0, không có số lẻ.");
                if (string.IsNullOrWhiteSpace(l.DebitAccount) || l.DebitAccount.Trim().StartsWith("133")) throw new ErpException("Chọn TK chi phí / hàng tồn kho / tài sản ghi Nợ.");
                if ((l.CreditAccount ?? "").Trim() is not ("1331" or "1332")) throw new ErpException("TK ghi Có phải là 1331 hoặc 1332.");
            }
            if (lines.Sum(l => l.Amount) != left)
                throw new ErpException($"Tổng các dòng {DebtSettlementEndpoints.Vnd(lines.Sum(l => l.Amount))} khác số cần chuyển {DebtSettlementEndpoints.Vnd(left)}.");
            var desc = $"Thuế GTGT đầu vào không được khấu trừ kỳ {from:dd'/'MM'/'yyyy} – {to:dd'/'MM'/'yyyy}";
            var vid = await vouchers.SaveInTxAsync(conn, tx, companyId, ctx.UserId(), new VoucherInput("PK", null, to, null, null, null, null, null, desc, "VND", 1, null, null, 0, true,
                lines.Select(l => new VoucherLineInput(l.DebitAccount!.Trim(), l.CreditAccount!.Trim(), l.Amount, desc, null, null)).ToList()));
            await conn.ExecuteAsync("insert into vat_nondeductible_vouchers(voucher_id, company_id, period_from, period_to) values (@vid, @companyId, @from::date, @to::date)",
                new { vid, companyId, from, to }, tx);
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { id = vid, voucher_no = no });
        }).RequirePerm(Perm.VoucherPost);
    }
}
