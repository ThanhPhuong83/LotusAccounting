using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record CitAdjustmentInput(int Year, int Quarter, string Kind, string Description, decimal Amount, string? Account, string? Source);
public sealed record CitLossInput(int LossYear, decimal Amount, string? Note);
public sealed record CitLossesInput(List<CitLossInput> Losses);

/// <summary>
/// Thuế TNDN: điều chỉnh lợi nhuận kế toán → thu nhập chịu thuế (tăng: chi phí không được trừ, tăng doanh thu…; giảm: thu nhập không chịu thuế…)
/// → thu nhập tính thuế (trừ thu nhập miễn thuế, chuyển lỗ). Gợi ý điều chỉnh từ sổ sách: khoản phạt, hoá đơn mua trả tiền mặt từ ngưỡng, cổ tức nhận được.
/// </summary>
public static class TaxCitEndpoints
{
    public static readonly Dictionary<string, (string Name, string Group)> Kinds = new()
    {
        ["nondeductible"] = ("Chi phí không được trừ", "add"),
        ["add_revenue"] = ("Điều chỉnh tăng doanh thu, thu nhập", "add"),
        ["add_other"] = ("Điều chỉnh tăng khác", "add"),
        ["nontaxable"] = ("Thu nhập không chịu thuế, điều chỉnh giảm doanh thu", "less"),
        ["less_other"] = ("Điều chỉnh giảm khác", "less"),
        ["exempt"] = ("Thu nhập miễn thuế", "exempt"),
        ["loss"] = ("Chuyển lỗ các năm trước", "loss"),
        ["rpt_adjust"] = ("Điều chỉnh tăng do xác định giá giao dịch liên kết (B6)", "add"),
    };

    /// <summary>Dòng do kê khai giao dịch liên kết lập khi chốt (166) — chỉ bỏ chốt ở màn Giao dịch liên kết mới xoá được.</summary>
    internal static bool IsSystemSource(string? source) => source is not null && source.StartsWith("rpt:", StringComparison.Ordinal);

    private static async Task GuardSystemRowAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction? tx, int companyId, int id)
    {
        var source = await conn.ExecuteScalarAsync<string?>("select source from cit_adjustments where id = @id and company_id = @companyId", new { id, companyId }, tx);
        if (IsSystemSource(source))
            throw new ErpException("Dòng điều chỉnh do kê khai giao dịch liên kết lập khi chốt — bỏ chốt ở màn Giao dịch liên kết (NĐ 255/2026) để thay đổi.", 409);
    }

    internal sealed record Totals(decimal Add, decimal Less, decimal Exempt, decimal Loss);

    /// <summary>Tổng điều chỉnh từ quý 1 đến hết quý chỉ định của năm, theo nhóm.</summary>
    internal static async Task<Totals> TotalsAsync(System.Data.IDbConnection conn, int companyId, int year, int quarter, System.Data.IDbTransaction? tx = null)
    {
        var rows = (await conn.QueryAsync<(string Kind, decimal Amount)>(
            "select kind, sum(amount) from cit_adjustments where company_id = @companyId and year = @year and quarter <= @quarter group by kind",
            new { companyId, year, quarter }, tx)).ToList();
        decimal G(string g) => rows.Where(r => Kinds[r.Kind].Group == g).Sum(r => r.Amount);
        return new Totals(G("add"), G("less"), G("exempt"), G("loss"));
    }

    /// <summary>
    /// Lỗ các năm (cit_losses) và số lỗ thực chuyển từng năm. Khai chuyển (điều chỉnh loại "loss") nhiều hơn thu nhập của năm thì chỉ phần trừ được là đã chuyển, phần còn lại sang năm sau.
    /// Năm chưa dùng phần mềm trọn năm thì không đủ số liệu để tính thu nhập: lấy số đã khai.
    /// </summary>
    internal static async Task<(List<(int Year, decimal Amount)> Losses, List<(int Year, decimal Amount)> Usages)> LossDataAsync(
        Db db, System.Data.IDbConnection conn, int companyId, System.Data.IDbTransaction? tx = null)
    {
        var losses = (await conn.QueryAsync<(int, decimal)>("select loss_year, amount from cit_losses where company_id = @companyId", new { companyId }, tx)).ToList();
        var declared = (await conn.QueryAsync<(int Year, decimal Amount)>(
            "select year, sum(amount) from cit_adjustments where company_id = @companyId and kind = 'loss' group by year order by year", new { companyId }, tx)).ToList();
        var start = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId }, tx);
        var usages = new List<(int Year, decimal Amount)>();
        foreach (var (year, amount) in declared)
        {
            var used = amount;
            if (start <= new DateTime(year, 1, 1))
            {
                var fs = await FinancialEndpoints.BuildFinancial(db, companyId, "B02", new DateTime(year, 1, 1), new DateTime(year, 12, 31));
                var t = await TotalsAsync(conn, companyId, year, 4, tx);
                used = CitRules.Compute(fs.Current.GetValueOrDefault("50"), t.Add, t.Less, t.Exempt, amount, CitRules.LossAvailable(losses, usages, year), 20).LossUsed;
            }
            usages.Add((year, used));
        }
        return (losses, usages);
    }

    /// <summary>Lỗ còn được chuyển vào năm: theo dõi từng năm lỗ, lỗ cũ chuyển trước, trong 5 năm (CitRules.LossAvailable).</summary>
    internal static async Task<decimal> LossAvailableAsync(Db db, System.Data.IDbConnection conn, int companyId, int year, System.Data.IDbTransaction? tx = null)
    {
        var (losses, usages) = await LossDataAsync(db, conn, companyId, tx);
        return CitRules.LossAvailable(losses, usages, year);
    }

    private static void Validate(CitAdjustmentInput i)
    {
        if (i.Year is < 2000 or > 2100) throw new ErpException("Năm không hợp lệ.");
        if (i.Quarter is < 1 or > 4) throw new ErpException("Quý phải từ 1 đến 4.");
        if (!Kinds.ContainsKey(i.Kind ?? "")) throw new ErpException("Loại điều chỉnh không hợp lệ.");
        if (string.IsNullOrWhiteSpace(i.Description) || i.Description.Trim().Length > 500) throw new ErpException("Nội dung điều chỉnh 1–500 ký tự.");
        if (i.Amount <= 0 || decimal.Round(i.Amount, 0) != i.Amount) throw new ErpException("Số tiền phải lớn hơn 0, không có số lẻ.");
    }

    private static async Task CheckLossAsync(Db db, System.Data.IDbConnection conn, System.Data.IDbTransaction tx, int companyId, int year, int? exceptId)
    {
        var available = await LossAvailableAsync(db, conn, companyId, year, tx);
        var usedThisYear = await conn.ExecuteScalarAsync<decimal>(
            "select coalesce(sum(amount), 0) from cit_adjustments where company_id = @companyId and year = @year and kind = 'loss' and id <> coalesce(@exceptId, 0)",
            new { companyId, year, exceptId }, tx);
        if (usedThisYear > available)
            throw new ErpException($"Lỗ chuyển năm {year} vượt số lỗ còn được chuyển ({DebtSettlementEndpoints.Vnd(available)}) — khai lỗ các năm trước ở mục Lỗ được chuyển.");
    }

    public static void Map(RouteGroupBuilder api)
    {
        var t = api.MapGroup("/tax").RequireAuthorization().CompanyScope();

        t.MapGet("/cit-adjustments", async (HttpContext ctx, Db db, int year) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync("""
                select a.id, a.year, a.quarter, a.kind, a.description, a.amount, a.account, a.source, a.created_at, u.full_name as created_by_name
                from cit_adjustments a left join users u on u.id = a.created_by
                where a.company_id = @companyId and a.year = @year order by a.quarter, a.kind, a.id
                """, new { companyId = ctx.CompanyId(), year });
            return Results.Ok(new { rows, kinds = Kinds.Select(k => new { kind = k.Key, name = k.Value.Name, group = k.Value.Group }) });
        }).RequirePerm(Perm.ReportView);

        t.MapPost("/cit-adjustments", async (HttpContext ctx, Db db, CitAdjustmentInput i) =>
        {
            Validate(i);
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var source = string.IsNullOrWhiteSpace(i.Source) ? null : i.Source.Trim();
            if (IsSystemSource(source)) throw new ErpException("Nguồn 'rpt:' dành cho kê khai giao dịch liên kết.");
            if (source is not null && await conn.ExecuteScalarAsync<bool>("select exists(select 1 from cit_adjustments where company_id = @companyId and source = @source)",
                    new { companyId, source }, tx))
                throw new ErpException("Gợi ý này đã được thêm vào điều chỉnh.", 409);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into cit_adjustments(company_id, year, quarter, kind, description, amount, account, source, created_by)
                values (@companyId, @Year, @Quarter, @Kind, @desc, @Amount, @account, @source, @u) returning id
                """, new { companyId, i.Year, i.Quarter, i.Kind, desc = i.Description.Trim(), i.Amount, account = string.IsNullOrWhiteSpace(i.Account) ? null : i.Account.Trim(),
                    source, u = ctx.UserId() }, tx);
            if (i.Kind == "loss") await CheckLossAsync(db, conn, tx, companyId, i.Year, null);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "cit-adjustment", id, $"Q{i.Quarter}/{i.Year} {Kinds[i.Kind].Name}: {i.Amount:0}");
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.VoucherEdit);

        t.MapPut("/cit-adjustments/{id:int}", async (HttpContext ctx, Db db, int id, CitAdjustmentInput i) =>
        {
            Validate(i);
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await GuardSystemRowAsync(conn, tx, companyId, id);
            var n = await conn.ExecuteAsync("""
                update cit_adjustments set year = @Year, quarter = @Quarter, kind = @Kind, description = @desc, amount = @Amount, account = @account
                where id = @id and company_id = @companyId
                """, new { id, companyId, i.Year, i.Quarter, i.Kind, desc = i.Description.Trim(), i.Amount, account = string.IsNullOrWhiteSpace(i.Account) ? null : i.Account.Trim() }, tx);
            if (n == 0) throw new ErpException("Không tìm thấy dòng điều chỉnh.", 404);
            if (i.Kind == "loss") await CheckLossAsync(db, conn, tx, companyId, i.Year, null);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "cit-adjustment", id, $"Q{i.Quarter}/{i.Year} {Kinds[i.Kind].Name}: {i.Amount:0}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        t.MapDelete("/cit-adjustments/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await GuardSystemRowAsync(conn, null, companyId, id);
            var n = await conn.ExecuteAsync("delete from cit_adjustments where id = @id and company_id = @companyId", new { id, companyId });
            if (n == 0) throw new ErpException("Không tìm thấy dòng điều chỉnh.", 404);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "cit-adjustment", id);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // Gợi ý điều chỉnh trong quý (chưa nhận): khoản phạt, hoá đơn mua từ ngưỡng trả tiền mặt, cổ tức / lợi nhuận được chia.
        t.MapGet("/cit-adjustments/suggest", async (HttpContext ctx, Db db, int year, int quarter) =>
        {
            if (quarter is < 1 or > 4) throw new ErpException("Quý phải từ 1 đến 4.");
            var companyId = ctx.CompanyId();
            var from = new DateTime(year, quarter * 3 - 2, 1);
            var to = from.AddMonths(3).AddDays(-1);
            await using var conn = await db.OpenAsync();
            var taken = (await conn.QueryAsync<string>("select source from cit_adjustments where company_id = @companyId and source is not null", new { companyId })).ToHashSet();
            var list = new List<object>();
            const string Lines = """
                select v.id as "VoucherId", v.voucher_type as "VoucherType", v.voucher_no as "VoucherNo", v.posting_date::timestamp as "Date", l.{0} as "Account",
                       coalesce(nullif(l.description, ''), v.description) as "Description", sum(l.amount_vnd) as "Amount"
                from voucher_lines l join vouchers v on v.id = l.voucher_id
                where v.company_id = @companyId and v.status = 'posted' and v.voucher_type not in ('KC') and v.posting_date between @from and @to
                  and l.{0} ~ @acc and lower(coalesce(nullif(l.description, ''), v.description, '')) ~ @words
                group by v.id, v.voucher_type, l.{0}, coalesce(nullif(l.description, ''), v.description) order by v.posting_date, v.voucher_no
                """;
            foreach (var r in await conn.QueryAsync<Hit>(string.Format(Lines, "debit_account"),
                         new { companyId, from, to, acc = "^(635|641|642|811)", words = "(phạt|chậm nộp|vi phạm)" }))
            {
                var source = $"penalty:{r.VoucherId}:{r.Account}";
                if (taken.Contains(source)) continue;
                list.Add(new
                {
                    source, kind = "nondeductible", account = r.Account, amount = r.Amount, voucher_id = r.VoucherId, voucher_type = r.VoucherType, voucher_no = r.VoucherNo, voucher_date = r.Date,
                    description = $"Khoản phạt / chậm nộp: {r.Description}",
                    reason = "Tiền phạt vi phạm hành chính, phạt chậm nộp không được trừ khi tính thuế TNDN.",
                });
            }
            var settings = await SystemExtraEndpoints.SettingsAsync(conn, companyId);
            foreach (var r in (await TaxExtraEndpoints.NoncashAsync(conn, companyId, from, to, settings.NoncashThreshold)).Where(x => x.PaidCash > 0 && x.SameDayTotal == 0))
            {
                // Chi phí: xét từng hoá đơn từ ngưỡng (không cộng hoá đơn cùng ngày). Dòng thuế trên phiếu chi có thể nhiều hoá đơn — khoá theo số hoá đơn.
                var source = r.VoucherType == "MH" ? $"cash_purchase:{r.VoucherId}" : $"cash_purchase:{r.VoucherId}:{r.InvoiceNo}";
                if (taken.Contains(source)) continue;
                var cost = decimal.Round((r.Total - r.Vat) * Math.Min(r.PaidCash / r.Total, 1), 0);
                list.Add(new
                {
                    source, kind = "nondeductible", account = (string?)null, amount = cost, voucher_id = r.VoucherId, voucher_type = r.VoucherType, voucher_no = r.VoucherNo, voucher_date = r.VoucherDate,
                    description = $"Hoá đơn mua {r.InvoiceNo ?? r.VoucherNo} — {r.PartnerName}: phần trả tiền mặt",
                    reason = $"Hoá đơn từ {DebtSettlementEndpoints.Vnd(settings.NoncashThreshold)} đ trả tiền mặt: phần chi phí tương ứng không được trừ (chỉ nhận khi đã tính vào chi phí trong kỳ).",
                });
            }
            foreach (var r in await conn.QueryAsync<Hit>(string.Format(Lines, "credit_account"),
                         new { companyId, from, to, acc = "^515", words = "(cổ tức|lợi nhuận được chia)" }))
            {
                var source = $"dividend:{r.VoucherId}:{r.Account}";
                if (taken.Contains(source)) continue;
                list.Add(new
                {
                    source, kind = "exempt", account = r.Account, amount = r.Amount, voucher_id = r.VoucherId, voucher_type = r.VoucherType, voucher_no = r.VoucherNo, voucher_date = r.Date,
                    description = $"Cổ tức, lợi nhuận được chia: {r.Description}",
                    reason = "Thu nhập từ góp vốn, mua cổ phần của doanh nghiệp trong nước đã nộp thuế TNDN là thu nhập miễn thuế.",
                });
            }
            return Results.Ok(list);
        }).RequirePerm(Perm.ReportView);

        t.MapGet("/cit-losses", async (HttpContext ctx, Db db, int? year) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync("select id, loss_year, amount, note from cit_losses where company_id = @companyId order by loss_year", new { companyId });
            var y = year ?? DateTime.Today.Year;
            var (losses, usages) = await LossDataAsync(db, conn, companyId);
            return Results.Ok(new { rows, year = y, available = CitRules.LossAvailable(losses, usages, y), schedule = CitRules.LossSchedule(losses, usages, y) });
        }).RequirePerm(Perm.ReportView);

        t.MapPut("/cit-losses", async (HttpContext ctx, Db db, CitLossesInput i) =>
        {
            var losses = i.Losses ?? [];
            if (losses.Any(l => l.LossYear is < 2000 or > 2100)) throw new ErpException("Năm phát sinh lỗ không hợp lệ.");
            if (losses.Any(l => l.Amount <= 0 || decimal.Round(l.Amount, 0) != l.Amount)) throw new ErpException("Số lỗ phải lớn hơn 0, không có số lẻ.");
            if (losses.Select(l => l.LossYear).Distinct().Count() != losses.Count) throw new ErpException("Mỗi năm chỉ một dòng lỗ.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("delete from cit_losses where company_id = @companyId", new { companyId }, tx);
            foreach (var l in losses)
                await conn.ExecuteAsync("insert into cit_losses(company_id, loss_year, amount, note) values (@companyId, @LossYear, @Amount, @note)",
                    new { companyId, l.LossYear, l.Amount, note = l.Note?.Trim() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "cit-loss", null, $"{losses.Count} năm, {losses.Sum(l => l.Amount):0}");
            await tx.CommitAsync();
            return Results.Ok(new { count = losses.Count });
        }).RequirePerm(Perm.VoucherEdit);
    }

    private sealed record Hit(long VoucherId, string VoucherType, string VoucherNo, DateTime Date, string Account, string? Description, decimal Amount);
}
