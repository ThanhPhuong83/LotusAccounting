using System.Data;
using System.Globalization;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="CreditAccount">TK đối ứng: 331 (mua chịu), 112/111 (trả ngay), 2411 (XDCB hoàn thành), 153 (xuất CCDC)…</param>
/// <param name="VatAmount">Thuế GTGT đầu vào (nếu có) — ghi Nợ 1332 (TSCĐ) / 1331 (CCDC), cùng TK đối ứng.</param>
public sealed record AssetIncreaseInput(DateTime Date, string? CreditAccount, int? PartnerId, decimal? VatAmount, decimal? VatRate,
    string? Description);

/// <param name="LossAccount">TK nhận giá trị còn lại: TSCĐ mặc định 811, CCDC mặc định TK chi phí của công cụ.</param>
/// <param name="Quantity">CCDC: số lượng ghi giảm — nhỏ hơn số lượng hiện có thì tách phần đó thành CCDC mới rồi ghi giảm CCDC mới.</param>
public sealed record AssetDisposalInput(DateTime Date, string? LossAccount, string? Description, decimal? Quantity = null);

/// <summary>Ghi tăng bằng chứng từ đã có (đã hạch toán Nợ TK nguyên giá).</summary>
public sealed record AssetLinkInput(long VoucherId);

/// <summary>Đánh giá lại TSCĐ từ tháng của Date: nguyên giá, hao mòn luỹ kế mới, số tháng khấu hao còn lại.</summary>
/// <summary>Điều chỉnh CCDC: số kỳ phân bổ còn lại từ tháng của Date.</summary>
public sealed record AssetAdjustInput(DateTime Date, int RemainingMonths, string? Reason);

public sealed record AssetRevalueInput(DateTime Date, decimal NewCost, decimal NewAccumulated, int RemainingMonths, string? Reason,
    string? SurplusAccount = null);

/// <summary>Chuyển TSCĐ thuê tài chính thành sở hữu từ tháng của Date: TK nguyên giá 211x, TK hao mòn 2141x mới; giá mua lại (nếu có) ghi Nợ 211x / Có CreditAccount.</summary>
/// <param name="RemainingMonths">Có giá mua lại: số tháng khấu hao còn lại (trống = theo lịch hiện tại).</param>
public sealed record AssetLeaseConversionInput(DateTime Date, string AssetAccount, string DepAccount, decimal? ExtraCost, string? CreditAccount,
    int? PartnerId, int? RemainingMonths, string? Description);

/// <summary>Điều chuyển bộ phận sử dụng / TK chi phí / vụ việc từ tháng của Date.</summary>
/// <param name="Quantity">CCDC: số lượng điều chuyển — nhỏ hơn số lượng hiện có thì tách phần đó thành CCDC mới ở bộ phận mới.</param>
/// <param name="NewCode">Mã CCDC tách (bỏ trống: mã gốc + "-n").</param>
public sealed record AssetTransferInput(DateTime Date, string? Department, string? ExpenseAccount, int? JobId, string? Reason,
    decimal? Quantity = null, string? NewCode = null);

/// <summary>
/// Chứng từ ghi tăng (TS) / ghi giảm (GG) tài sản. Cả hai là chứng từ hệ thống: chỉ lập / huỷ ở đây, /vouchers không sửa được.
/// Ghi giảm dựa trên khấu hao đã trích: phải trích đủ các tháng trước tháng ghi giảm, và chưa trích tháng ghi giảm trở đi
/// (khấu hao tháng ghi giảm — nếu tính theo ngày — được tính trước vào chứng từ ghi giảm và chạy khấu hao tháng đó sau sẽ ra đúng số đó).
/// </summary>
public sealed class AssetService(Db db, VoucherService vouchers)
{
    private sealed record AssetRow(int Id, string Kind, string Code, string Name, string AssetAccount, string? DepAccount, string ExpenseAccount,
        decimal Cost, int Months, decimal AccumulatedOpening, DateTime StartDate, DateTime? DisposalDate, bool ByDay, int? JobId,
        long? IncreaseVoucherId, long? DisposalVoucherId, bool IncreaseLinked, string? Department, decimal Quantity, string? Unit, int? SplitFromId,
        DateTime? SplitDate);

    private static async Task<AssetRow> LoadForUpdate(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int id)
        => await conn.QuerySingleOrDefaultAsync<AssetRow>("""
               select id as "Id", kind as "Kind", code as "Code", name as "Name", asset_account as "AssetAccount", dep_account as "DepAccount",
                      expense_account as "ExpenseAccount", original_cost as "Cost", months as "Months", accumulated_opening as "AccumulatedOpening",
                      start_date::timestamp as "StartDate", disposal_date::timestamp as "DisposalDate", prorate_by_day as "ByDay", job_id as "JobId",
                      increase_voucher_id as "IncreaseVoucherId", disposal_voucher_id as "DisposalVoucherId",
                      increase_linked as "IncreaseLinked", department as "Department", quantity as "Quantity", unit as "Unit",
                      split_from_id as "SplitFromId", split_date::timestamp as "SplitDate"
               from fixed_assets where id = @id and company_id = @companyId for update
               """, new { id, companyId }, tx)
           ?? throw new ErpException("Không tìm thấy tài sản.", 404);

    private static string Label(AssetRow a) => a.Kind == "fixed" ? "TSCĐ" : "CCDC";

    // ------------------------------------------------------------------ ghi tăng

    public async Task<long> IncreaseAsync(int companyId, int userId, int id, AssetIncreaseInput input)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var a = await LoadForUpdate(conn, tx, companyId, id);
        if (a.IncreaseVoucherId is not null) throw new ErpException($"{Label(a)} {a.Code} đã có chứng từ ghi tăng.", 409);
        var credit = input.CreditAccount?.Trim();
        if (string.IsNullOrEmpty(credit)) throw new ErpException("Chưa chọn TK đối ứng (Có).");
        var vat = input.VatAmount ?? 0;
        if (vat < 0 || decimal.Round(vat, 0) != vat) throw new ErpException("Thuế GTGT phải là số dương, không có số lẻ.");
        if (vat > 0 && input.VatRate is null) throw new ErpException("Có thuế GTGT thì phải chọn thuế suất.");

        var desc = string.IsNullOrWhiteSpace(input.Description) ? $"Ghi tăng {Label(a)} {a.Code} - {a.Name}" : input.Description.Trim();
        var lines = new List<VoucherLineInput> { new(a.AssetAccount, credit, a.Cost, desc, null, a.JobId) };
        if (vat > 0)
            lines.Add(new VoucherLineInput(a.Kind == "fixed" ? "1332" : "1331", credit, vat, $"Thuế GTGT {a.Code}", null, null, input.VatRate, a.Cost));

        var voucherId = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, new VoucherInput(
            "TS", null, input.Date.Date, null, input.PartnerId, null, null, null, desc, "VND", 1, null, null, 0, true, lines));
        await conn.ExecuteAsync("update fixed_assets set increase_voucher_id = @voucherId where id = @id", new { voucherId, id }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "increase", "fixed_assets", id, a.Code);
        await tx.CommitAsync();
        return voucherId;
    }

    public async Task UndoIncreaseAsync(int companyId, int userId, int id)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var a = await LoadForUpdate(conn, tx, companyId, id);
        if (a.IncreaseVoucherId is not long vid) throw new ErpException("Tài sản chưa có chứng từ ghi tăng.", 404);
        if (await conn.ExecuteScalarAsync<string?>("select o.order_no from fixed_assets f join maintenance_orders o on o.id = f.maintenance_order_id where f.id = @id", new { id }, tx) is { } mno)
            throw new ErpException($"Chi phí trả trước này do lệnh sửa chữa lớn {mno} lập: dùng Huỷ hoàn thành ở màn Bảo trì thiết bị.", 409);
        if (a.SplitFromId is int pid && await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from fixed_assets where id = @pid and increase_voucher_id = @vid)", new { pid, vid }, tx))
            throw new ErpException($"CCDC {a.Code} tách từ CCDC khác, ghi tăng theo chứng từ của CCDC gốc: không huỷ riêng được.", 409);
        var child = await conn.ExecuteScalarAsync<string?>(
            "select code from fixed_assets where split_from_id = @id and increase_voucher_id = @vid order by id limit 1", new { id, vid }, tx);
        if (child is not null) throw new ErpException($"Đã tách CCDC {child} từ {a.Code}: huỷ tách trước khi huỷ ghi tăng.", 409);
        // Chứng từ mua liên kết: chỉ gỡ liên kết, chứng từ vẫn giữ nguyên.
        if (!a.IncreaseLinked) await DeleteVoucher(conn, tx, companyId, vid);
        await conn.ExecuteAsync("update fixed_assets set increase_voucher_id = null, increase_linked = false where id = @id", new { id }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "undo-increase", "fixed_assets", id, a.Code);
        await tx.CommitAsync();
    }

    /// <summary>
    /// Chứng từ đã ghi sổ có hạch toán Nợ TK nguyên giá của tài sản (hoá đơn mua, phiếu chi, phiếu kế toán…),
    /// kèm phần giá trị chưa liên kết với tài sản nào (một hoá đơn mua nhiều tài sản được).
    /// </summary>
    public async Task<IEnumerable<dynamic>> IncreaseSourcesAsync(int companyId, int id)
    {
        await using var conn = await db.OpenAsync();
        var account = await conn.ExecuteScalarAsync<string?>(
            "select asset_account from fixed_assets where id = @id and company_id = @companyId", new { id, companyId })
            ?? throw new ErpException("Không tìm thấy tài sản.", 404);
        return await conn.QueryAsync("""
            select v.id as voucher_id, v.voucher_type, v.voucher_no, v.voucher_date::timestamp as voucher_date, v.description,
                   coalesce(v.partner_name, p.name) as partner_name, x.amount,
                   x.amount - coalesce((select sum(f.original_cost) from fixed_assets f
                                        where f.increase_voucher_id = v.id and f.increase_linked and f.asset_account = @account
                                          and f.id <> @id), 0) as remaining
            from (select voucher_id, sum(debit) as amount from ledger_entries
                  where company_id = @companyId and account = @account and debit > 0 group by voucher_id) x
            join vouchers v on v.id = x.voucher_id
            left join partners p on p.id = v.partner_id
            where v.status = 'posted' and v.voucher_type not in ('TS', 'DL', 'GG')
            order by v.voucher_date desc, v.voucher_no desc
            limit 200
            """, new { companyId, account, id });
    }

    public async Task LinkIncreaseAsync(int companyId, int userId, int id, AssetLinkInput input)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var a = await LoadForUpdate(conn, tx, companyId, id);
        if (a.IncreaseVoucherId is not null) throw new ErpException($"{Label(a)} {a.Code} đã có chứng từ ghi tăng.", 409);
        var v = await conn.QuerySingleOrDefaultAsync<(string Type, string No, string Status)>(
            "select voucher_type, voucher_no, status from vouchers where id = @vid and company_id = @companyId",
            new { vid = input.VoucherId, companyId }, tx);
        if (v.No is null) throw new ErpException("Không tìm thấy chứng từ.", 404);
        if (v.Status != "posted") throw new ErpException($"Chứng từ {v.No} chưa ghi sổ.");
        if (v.Type is "TS" or "DL" or "GG") throw new ErpException("Chỉ liên kết chứng từ mua / chi / phiếu kế toán, không liên kết chứng từ tài sản.");
        var debit = await conn.ExecuteScalarAsync<decimal>(
            "select coalesce(sum(debit), 0) from ledger_entries where voucher_id = @vid and account = @acc",
            new { vid = input.VoucherId, acc = a.AssetAccount }, tx);
        var used = await conn.ExecuteScalarAsync<decimal>("""
            select coalesce(sum(original_cost), 0) from fixed_assets
            where increase_voucher_id = @vid and increase_linked and asset_account = @acc and id <> @id
            """, new { vid = input.VoucherId, acc = a.AssetAccount, id }, tx);
        var cost = await conn.ExecuteScalarAsync<decimal>("select original_cost from fixed_assets where id = @id", new { id }, tx);
        if (debit <= 0) throw new ErpException($"Chứng từ {v.No} không hạch toán Nợ TK {a.AssetAccount}.");
        if (used + cost > debit)
            throw new ErpException($"Chứng từ {v.No} ghi Nợ {a.AssetAccount} {FinancialReports.Fmt(debit)}, đã liên kết {FinancialReports.Fmt(used)} — " +
                                   $"không đủ cho nguyên giá {FinancialReports.Fmt(cost)}.");
        await conn.ExecuteAsync("update fixed_assets set increase_voucher_id = @vid, increase_linked = true where id = @id",
            new { vid = input.VoucherId, id }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "link-increase", "fixed_assets", id, $"{a.Code} ← {v.No}");
        await tx.CommitAsync();
    }

    // ------------------------------------------------------------------ đánh giá lại

    internal static async Task<ILookup<int, AssetRevaluation>> Revaluations(IDbConnection conn, IDbTransaction? tx, int[] assetIds)
        => (await conn.QueryAsync<(int AssetId, DateTime Month, decimal OldCost, int OldMonths, decimal AccumulatedAt, decimal BookAccumulated,
                decimal NewCost, decimal NewAccumulated, int RemainingMonths)>("""
            select asset_id, month::timestamp, old_cost, old_months, accumulated_at, book_accumulated, new_cost, new_accumulated, remaining_months
            from asset_revaluations where asset_id = any(@assetIds) order by asset_id, month, id
            """, new { assetIds }, tx))
            .ToLookup(r => r.AssetId, r => new AssetRevaluation(r.Month, r.OldCost, r.OldMonths, r.AccumulatedAt, r.BookAccumulated,
                r.NewCost, r.NewAccumulated, r.RemainingMonths));

    internal static async Task<ILookup<int, AssetTransfer>> Transfers(IDbConnection conn, IDbTransaction? tx, int[] assetIds)
        => (await conn.QueryAsync<(int AssetId, DateTime Month, string? OldDept, string OldExp, int? OldJob, string? NewDept, string NewExp, int? NewJob)>("""
            select asset_id, month::timestamp, old_department, old_expense_account, old_job_id, new_department, new_expense_account, new_job_id
            from asset_transfers where asset_id = any(@assetIds) order by asset_id, month
            """, new { assetIds }, tx))
            .ToLookup(r => r.AssetId, r => new AssetTransfer(r.Month, new(r.OldDept, r.OldExp, r.OldJob), new(r.NewDept, r.NewExp, r.NewJob)));

    public async Task<long?> RevalueAsync(int companyId, int userId, int id, AssetRevalueInput input)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var a = await LoadForUpdate(conn, tx, companyId, id);
        if (a.Kind != "fixed") throw new ErpException("Chỉ đánh giá lại tài sản cố định.");
        if (a.DisposalDate is not null) throw new ErpException($"TSCĐ {a.Code} đã ghi giảm.", 409);
        if (input.NewCost <= 0 || decimal.Round(input.NewCost, 0) != input.NewCost) throw new ErpException("Nguyên giá mới phải lớn hơn 0, không có số lẻ.");
        if (input.NewAccumulated < 0 || decimal.Round(input.NewAccumulated, 0) != input.NewAccumulated || input.NewAccumulated >= input.NewCost)
            throw new ErpException("Hao mòn luỹ kế mới phải từ 0 đến dưới nguyên giá mới, không có số lẻ.");
        if (input.RemainingMonths is <= 0 or > 1200) throw new ErpException("Số tháng khấu hao còn lại phải từ 1 đến 1200.");

        var month = new DateTime(input.Date.Year, input.Date.Month, 1);
        if (month <= new DateTime(a.StartDate.Year, a.StartDate.Month, 1)) throw new ErpException("Đánh giá lại phải sau tháng bắt đầu khấu hao.");
        var revs = (await Revaluations(conn, tx, [a.Id]))[a.Id].ToList();
        if (revs.Count > 0 && revs.Max(r => r.Month) >= month) throw new ErpException("Đã có lần đánh giá lại từ tháng này trở đi.");
        await EnsureNoDepreciationFrom(conn, tx, a, month, "đánh giá lại");
        var companyStart = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId }, tx);
        if (month < companyStart.Date) throw new ErpException($"Ngày đánh giá lại trước ngày bắt đầu dùng phần mềm ({Fmt(companyStart)}).");
        var acc = await AccumulatedThrough(conn, tx, companyStart, a, month, revs, "đánh giá lại");
        var book = acc + PeriodEndRules.RevaluationAdjustment(revs);

        var surplus = string.IsNullOrWhiteSpace(input.SurplusAccount) ? "412" : input.SurplusAccount.Trim();
        var lines = PeriodEndRules.RevaluationLines(a.AssetAccount, a.DepAccount!, a.Cost, book, input.NewCost, input.NewAccumulated, surplus);
        long? voucherId = null;
        if (lines.Count > 0)
        {
            var desc = string.IsNullOrWhiteSpace(input.Reason) ? $"Đánh giá lại TSCĐ {a.Code} - {a.Name}" : input.Reason.Trim();
            voucherId = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, new VoucherInput(
                "DL", null, input.Date.Date, null, null, null, null, null, desc, "VND", 1, null, null, 0, true,
                lines.Select(l => new VoucherLineInput(l.Debit, l.Credit, l.Amount, l.Description, null, a.JobId)).ToList()));
        }
        await conn.ExecuteAsync("""
            insert into asset_revaluations(asset_id, month, voucher_date, old_cost, old_months, accumulated_at, book_accumulated,
                new_cost, new_accumulated, remaining_months, reason, voucher_id, created_by)
            values (@id, @month::date, @date::date, @oldCost, @oldMonths, @acc, @book, @NewCost, @NewAccumulated, @RemainingMonths,
                @reason, @voucherId, @userId)
            """, new { id, month, date = input.Date.Date, oldCost = a.Cost,
                oldMonths = revs.Count > 0 ? revs[^1].RemainingMonths : a.Months, acc, book,
                input.NewCost, input.NewAccumulated, input.RemainingMonths, reason = input.Reason?.Trim(), voucherId, userId }, tx);
        await conn.ExecuteAsync("update fixed_assets set original_cost = @NewCost where id = @id", new { input.NewCost, id }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "revalue", "fixed_assets", id,
            $"{a.Code} {Month(month)}: {FinancialReports.Fmt(a.Cost)}/{FinancialReports.Fmt(book)} → {FinancialReports.Fmt(input.NewCost)}/{FinancialReports.Fmt(input.NewAccumulated)}");
        await tx.CommitAsync();
        return voucherId;
    }

    /// <summary>
    /// Điều chỉnh CCDC / chi phí trả trước: đổi số kỳ phân bổ còn lại từ đầu tháng của ngày điều chỉnh — giá trị chưa phân bổ chia đều cho số kỳ mới. Không lập
    /// chứng từ (giá trị, số đã phân bổ không đổi); lưu như một lần đánh giá lại (nguyên giá, luỹ kế giữ nguyên) để huỷ được bằng "huỷ lần gần nhất".
    /// </summary>
    public async Task AdjustToolAsync(int companyId, int userId, int id, AssetAdjustInput input)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var a = await LoadForUpdate(conn, tx, companyId, id);
        if (a.Kind != "tool") throw new ErpException("Chỉ điều chỉnh công cụ dụng cụ, chi phí trả trước (TSCĐ dùng Đánh giá lại).");
        if (a.DisposalDate is not null) throw new ErpException($"CCDC {a.Code} đã ghi giảm.", 409);
        if (input.RemainingMonths is <= 0 or > 1200) throw new ErpException("Số kỳ phân bổ còn lại phải từ 1 đến 1200.");
        var month = new DateTime(input.Date.Year, input.Date.Month, 1);
        if (month <= new DateTime(a.StartDate.Year, a.StartDate.Month, 1)) throw new ErpException("Điều chỉnh phải sau tháng bắt đầu phân bổ.");
        var revs = (await Revaluations(conn, tx, [a.Id]))[a.Id].ToList();
        if (revs.Count > 0 && revs.Max(r => r.Month) >= month) throw new ErpException("Đã có lần điều chỉnh từ tháng này trở đi.");
        await EnsureNoDepreciationFrom(conn, tx, a, month, "điều chỉnh");
        var companyStart = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId }, tx);
        if (month < companyStart.Date) throw new ErpException($"Ngày điều chỉnh trước ngày bắt đầu dùng phần mềm ({Fmt(companyStart)}).");
        var acc = await AccumulatedThrough(conn, tx, companyStart, a, month, revs, "điều chỉnh");
        var book = acc + PeriodEndRules.RevaluationAdjustment(revs);
        if (book >= a.Cost) throw new ErpException($"CCDC {a.Code} đã phân bổ hết — không còn giá trị để điều chỉnh số kỳ.");
        var oldMonths = revs.Count > 0 ? revs[^1].RemainingMonths : a.Months;
        await conn.ExecuteAsync("""
            insert into asset_revaluations(asset_id, month, voucher_date, old_cost, old_months, accumulated_at, book_accumulated,
                new_cost, new_accumulated, remaining_months, reason, voucher_id, created_by)
            values (@id, @month::date, @date::date, @cost, @oldMonths, @acc, @book, @cost, @book, @RemainingMonths, @reason, null, @userId)
            """, new { id, month, date = input.Date.Date, cost = a.Cost, oldMonths, acc, book, input.RemainingMonths,
                reason = string.IsNullOrWhiteSpace(input.Reason) ? "Điều chỉnh số kỳ phân bổ còn lại" : input.Reason.Trim(), userId }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "adjust", "fixed_assets", id,
            $"{a.Code} {Month(month)}: còn {FinancialReports.Fmt(a.Cost - book)} chia {input.RemainingMonths} kỳ");
        await tx.CommitAsync();
    }

    /// <summary>Huỷ lần đánh giá lại gần nhất (chưa trích khấu hao từ tháng đó).</summary>
    public async Task UndoRevalueAsync(int companyId, int userId, int id)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var a = await LoadForUpdate(conn, tx, companyId, id);
        var last = await conn.QuerySingleOrDefaultAsync<(long Id, DateTime Month, decimal OldCost, long? VoucherId, int? SplitAssetId, long? ConversionId, string? MaintenanceNo)>(
            """
            select r.id, r.month::timestamp, r.old_cost, r.voucher_id, r.split_asset_id, r.conversion_id, mo.order_no
            from asset_revaluations r left join maintenance_orders mo on mo.id = r.maintenance_order_id
            where r.asset_id = @id order by r.month desc, r.id desc limit 1
            """, new { id }, tx);
        if (last.Id == 0) throw new ErpException("Tài sản chưa đánh giá lại.", 404);
        if (last.MaintenanceNo is { } mno) throw new ErpException($"Lần gần nhất là tăng nguyên giá do lệnh nâng cấp {mno}: dùng Huỷ hoàn thành ở màn Bảo trì thiết bị.", 409);
        if (last.ConversionId is not null) throw new ErpException("Lần gần nhất là giá mua lại khi chuyển sở hữu TSCĐ thuê tài chính: dùng Huỷ chuyển sở hữu.", 409);
        if (last.SplitAssetId is int sid)
        {
            var code = await conn.ExecuteScalarAsync<string>("select code from fixed_assets where id = @sid", new { sid }, tx);
            throw new ErpException(sid == id
                ? $"CCDC {a.Code} được tách từ CCDC khác: dùng Huỷ tách để gộp lại."
                : $"Lần gần nhất là tách CCDC {code} từ {a.Code}: dùng Huỷ tách ở CCDC {code}.", 409);
        }
        if (a.DisposalDate is not null) throw new ErpException("Tài sản đã ghi giảm: huỷ ghi giảm trước.", 409);
        await EnsureNoDepreciationFrom(conn, tx, a, last.Month, "huỷ đánh giá lại");
        if (last.VoucherId is long vid) await DeleteVoucher(conn, tx, companyId, vid);
        await conn.ExecuteAsync("delete from asset_revaluations where id = @rid", new { rid = last.Id }, tx);
        await conn.ExecuteAsync("update fixed_assets set original_cost = @OldCost where id = @id", new { last.OldCost, id }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "undo-revalue", "fixed_assets", id, $"{a.Code} {Month(last.Month)}");
        await tx.CommitAsync();
    }

    // ------------------------------------------------------------------ bảo trì (160)

    /// <summary>
    /// Nâng cấp TSCĐ do lệnh bảo trì hoàn thành: tăng nguyên giá thêm <paramref name="amount"/> từ tháng hoàn thành (như một lần đánh giá lại: hao mòn giữ nguyên,
    /// khấu hao từ tháng đó = giá trị còn lại mới / số tháng còn lại). Chứng từ là phiếu hoàn thành của lệnh; chỉ huỷ bằng huỷ hoàn thành lệnh.
    /// </summary>
    internal static async Task UpgradeInTxAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int assetId, DateTime date,
        decimal amount, int remainingMonths, long voucherId, int orderId, string reason)
    {
        var a = await LoadForUpdate(conn, tx, companyId, assetId);
        if (a.Kind != "fixed") throw new ErpException("Chỉ nâng cấp tài sản cố định.");
        if (a.DisposalDate is not null) throw new ErpException($"TSCĐ {a.Code} đã ghi giảm.", 409);
        if (remainingMonths is <= 0 or > 1200) throw new ErpException("Số tháng khấu hao còn lại sau nâng cấp từ 1 đến 1200.");
        var month = new DateTime(date.Year, date.Month, 1);
        if (month <= new DateTime(a.StartDate.Year, a.StartDate.Month, 1))
            throw new ErpException($"Nâng cấp phải hoàn thành sau tháng bắt đầu khấu hao của TSCĐ {a.Code} ({Month(a.StartDate)}).");
        var revs = (await Revaluations(conn, tx, [a.Id]))[a.Id].ToList();
        if (revs.Count > 0 && revs.Max(r => r.Month) >= month)
            throw new ErpException($"TSCĐ {a.Code} đã có lần đánh giá lại / thay đổi nguyên giá từ tháng {Month(month)} trở đi.");
        await EnsureNoDepreciationFrom(conn, tx, a, month, "ghi nhận nâng cấp");
        var companyStart = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId }, tx);
        if (month < companyStart.Date) throw new ErpException($"Ngày hoàn thành trước ngày bắt đầu dùng phần mềm ({Fmt(companyStart)}).");
        var acc = await AccumulatedThrough(conn, tx, companyStart, a, month, revs, "ghi nhận nâng cấp");
        var book = acc + PeriodEndRules.RevaluationAdjustment(revs);
        var newCost = a.Cost + amount;
        await conn.ExecuteAsync("""
            insert into asset_revaluations(asset_id, month, voucher_date, old_cost, old_months, accumulated_at, book_accumulated,
                new_cost, new_accumulated, remaining_months, reason, voucher_id, created_by, maintenance_order_id)
            values (@assetId, @month::date, @date::date, @oldCost, @oldMonths, @acc, @book, @newCost, @book, @remainingMonths, @reason, @voucherId, @userId, @orderId)
            """, new { assetId, month, date = date.Date, oldCost = a.Cost, oldMonths = revs.Count > 0 ? revs[^1].RemainingMonths : a.Months, acc, book,
                newCost, remainingMonths, reason, voucherId, userId, orderId }, tx);
        await conn.ExecuteAsync("update fixed_assets set original_cost = @newCost where id = @assetId", new { newCost, assetId }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "upgrade", "fixed_assets", assetId,
            $"{a.Code} {Month(month)}: nguyên giá {FinancialReports.Fmt(a.Cost)} → {FinancialReports.Fmt(newCost)}, còn {remainingMonths} tháng");
    }

    /// <summary>Huỷ phần tăng nguyên giá do lệnh nâng cấp (phải là lần thay đổi gần nhất, chưa trích khấu hao từ tháng đó). Không xoá chứng từ.</summary>
    internal static async Task UndoUpgradeInTxAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int assetId, int orderId)
    {
        var a = await LoadForUpdate(conn, tx, companyId, assetId);
        var mine = await conn.QuerySingleOrDefaultAsync<(long Id, DateTime Month, decimal OldCost)>(
            "select id, month::timestamp, old_cost from asset_revaluations where asset_id = @assetId and maintenance_order_id = @orderId", new { assetId, orderId }, tx);
        if (mine.Id == 0) return;
        var last = await conn.ExecuteScalarAsync<long>(
            "select id from asset_revaluations where asset_id = @assetId order by month desc, id desc limit 1", new { assetId }, tx);
        if (last != mine.Id)
            throw new ErpException($"TSCĐ {a.Code} đã có lần đánh giá lại / điều chỉnh sau lần nâng cấp này: huỷ các lần đó trước.", 409);
        if (a.DisposalDate is not null) throw new ErpException($"TSCĐ {a.Code} đã ghi giảm: huỷ ghi giảm trước.", 409);
        await EnsureNoDepreciationFrom(conn, tx, a, mine.Month, "huỷ hoàn thành lệnh nâng cấp");
        await conn.ExecuteAsync("delete from asset_revaluations where id = @id", new { id = mine.Id }, tx);
        await conn.ExecuteAsync("update fixed_assets set original_cost = @OldCost where id = @assetId", new { mine.OldCost, assetId }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "undo-upgrade", "fixed_assets", assetId, $"{a.Code} {Month(mine.Month)}");
    }

    /// <summary>
    /// Chi phí sửa chữa lớn phân bổ nhiều kỳ: lập dòng chi phí trả trước trên danh mục CCDC / chi phí trả trước (ghi tăng bằng phiếu hoàn thành của lệnh),
    /// phân bổ vào TK chi phí của lệnh từ tháng hoàn thành.
    /// </summary>
    internal static async Task<int> CreatePrepaidInTxAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int sourceAssetId,
        string code, string name, string prepaidAccount, string expenseAccount, int? jobId, decimal amount, DateTime date, int months, long voucherId, int orderId)
    {
        var src = await LoadForUpdate(conn, tx, companyId, sourceAssetId);
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from fixed_assets where company_id = @companyId and kind = 'tool' and code = @code)",
                new { companyId, code }, tx))
            throw new ErpException($"Mã CCDC / chi phí trả trước {code} đã có — nhập mã khác.", 409);
        var id = await conn.ExecuteScalarAsync<int>("""
            insert into fixed_assets(company_id, kind, code, name, category, asset_account, expense_account, department, job_id, original_cost, start_date,
                months, accumulated_opening, increase_voucher_id, increase_linked, quantity, maintenance_order_id, note)
            values (@companyId, 'tool', @code, @name, 'Chi phí sửa chữa lớn', @prepaidAccount, @expenseAccount, @dept, @jobId, @amount, @date::date,
                @months, 0, @voucherId, true, 1, @orderId, @note)
            returning id
            """, new { companyId, code, name, prepaidAccount, expenseAccount, dept = src.Department, jobId, amount, date = date.Date, months, voucherId, orderId,
                note = $"Sửa chữa lớn TSCĐ {src.Code} - {src.Name}" }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "create", "fixed_assets", id, $"{code} (sửa chữa lớn {src.Code}, {months} kỳ)");
        return id;
    }

    /// <summary>Xoá dòng chi phí trả trước do lệnh lập: chưa phân bổ kỳ nào, chưa điều chỉnh / điều chuyển / tách / ghi giảm.</summary>
    internal static async Task DeletePrepaidInTxAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int toolId)
    {
        var a = await LoadForUpdate(conn, tx, companyId, toolId);
        if (await conn.ExecuteScalarAsync<string?>(
                "select lpad(month::text, 2, '0') || '/' || year from depreciation_lines where asset_id = @toolId order by year, month limit 1", new { toolId }, tx) is { } m)
            throw new ErpException($"Chi phí trả trước {a.Code} đã phân bổ tháng {m}: hãy huỷ các tháng đã phân bổ ở màn Thực hiện cuối kỳ trước.", 409);
        if (a.DisposalDate is not null) throw new ErpException($"Chi phí trả trước {a.Code} đã ghi giảm: huỷ ghi giảm trước.", 409);
        if (await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from asset_revaluations where asset_id = @toolId) or exists(select 1 from asset_transfers where asset_id = @toolId)
                    or exists(select 1 from fixed_assets where split_from_id = @toolId)
                """, new { toolId }, tx))
            throw new ErpException($"Chi phí trả trước {a.Code} đã điều chỉnh / điều chuyển / tách: huỷ các thao tác đó trước.", 409);
        await conn.ExecuteAsync("delete from fixed_assets where id = @toolId", new { toolId }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "delete", "fixed_assets", toolId, $"{a.Code} (huỷ hoàn thành lệnh sửa chữa lớn)");
    }

    // ------------------------------------------------------------------ điều chuyển

    /// <returns>Id CCDC tách (điều chuyển một phần số lượng), null nếu điều chuyển cả tài sản.</returns>
    public async Task<int?> TransferAsync(int companyId, int userId, int id, AssetTransferInput input)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var a = await LoadForUpdate(conn, tx, companyId, id);
        if (a.DisposalDate is not null) throw new ErpException($"{Label(a)} {a.Code} đã ghi giảm.", 409);
        if (input.Quantity is decimal q && q != a.Quantity)
        {
            var splitId = await SplitTransferAsync(conn, tx, companyId, userId, a, input, q);
            await tx.CommitAsync();
            return splitId;
        }
        var month = new DateTime(input.Date.Year, input.Date.Month, 1);
        var dept = string.IsNullOrWhiteSpace(input.Department) ? null : input.Department.Trim();
        var exp = string.IsNullOrWhiteSpace(input.ExpenseAccount) ? a.ExpenseAccount : input.ExpenseAccount.Trim();
        if (dept is { Length: > 150 }) throw new ErpException("Bộ phận tối đa 150 ký tự.");
        if (dept == a.Department && exp == a.ExpenseAccount && input.JobId == a.JobId) throw new ErpException("Bộ phận, TK chi phí, vụ việc không đổi.");
        if (!await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from accounts x where x.company_id = @companyId and x.code = @exp and x.is_active
                              and not exists(select 1 from accounts c where c.company_id = x.company_id and c.parent_code = x.code))
                """, new { companyId, exp }, tx))
            throw new ErpException($"TK chi phí {exp} không có hoặc không phải TK chi tiết.");
        if (input.JobId is int jid && !await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from jobs where id = @jid and company_id = @companyId)", new { jid, companyId }, tx))
            throw new ErpException("Vụ việc không thuộc đơn vị đang làm việc.");
        var lastMonth = await conn.ExecuteScalarAsync<DateTime?>("select max(month)::timestamp from asset_transfers where asset_id = @id", new { id }, tx);
        if (lastMonth >= month) throw new ErpException("Đã có lần điều chuyển từ tháng này trở đi.");
        await EnsureNoDepreciationFrom(conn, tx, a, month, "điều chuyển");
        await VoucherService.EnsurePeriodOpen(conn, tx, companyId, input.Date.Date);
        await conn.ExecuteAsync("""
            insert into asset_transfers(asset_id, month, transfer_date, old_department, old_expense_account, old_job_id,
                new_department, new_expense_account, new_job_id, reason, created_by)
            values (@id, @month::date, @date::date, @oldDept, @oldExp, @oldJob, @dept, @exp, @job, @reason, @userId)
            """, new { id, month, date = input.Date.Date, oldDept = a.Department, oldExp = a.ExpenseAccount, oldJob = a.JobId,
                dept, exp, job = input.JobId, reason = input.Reason?.Trim(), userId }, tx);
        await conn.ExecuteAsync("update fixed_assets set department = @dept, expense_account = @exp, job_id = @job where id = @id",
            new { dept, exp, job = input.JobId, id }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "transfer", "fixed_assets", id, $"{a.Code} {Month(month)}: {a.Department} → {dept}");
        await tx.CommitAsync();
        return null;
    }

    public async Task UndoTransferAsync(int companyId, int userId, int id)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var a = await LoadForUpdate(conn, tx, companyId, id);
        var last = await conn.QuerySingleOrDefaultAsync<(long Id, DateTime Month, string? OldDept, string OldExp, int? OldJob)>("""
            select id, month::timestamp, old_department, old_expense_account, old_job_id from asset_transfers
            where asset_id = @id order by month desc limit 1
            """, new { id }, tx);
        if (last.Id == 0) throw new ErpException("Tài sản chưa điều chuyển.", 404);
        await EnsureNoDepreciationFrom(conn, tx, a, last.Month, "huỷ điều chuyển");
        await conn.ExecuteAsync("delete from asset_transfers where id = @tid", new { tid = last.Id }, tx);
        await conn.ExecuteAsync("update fixed_assets set department = @OldDept, expense_account = @OldExp, job_id = @OldJob where id = @id",
            new { last.OldDept, last.OldExp, last.OldJob, id }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "undo-transfer", "fixed_assets", id, $"{a.Code} {Month(last.Month)}");
        await tx.CommitAsync();
    }

    /// <summary>
    /// Luỹ kế đã trích đến hết tháng trước <paramref name="month"/> (không gồm điều chỉnh đánh giá lại);
    /// tháng nào lẽ ra phải trích mà chưa trích thì báo lỗi.
    /// </summary>
    private static async Task<decimal> AccumulatedThrough(NpgsqlConnection conn, NpgsqlTransaction tx, DateTime companyStart, AssetRow a,
        DateTime month, IReadOnlyList<AssetRevaluation> revs, string action)
    {
        var actual = (await conn.QueryAsync<(int Year, int Month, decimal Amount)>(
            "select year, month, amount from depreciation_lines where asset_id = @id", new { id = a.Id }, tx))
            .ToDictionary(x => (x.Year, x.Month), x => x.Amount);
        var acc = a.AccumulatedOpening;
        var firstMonth = new DateTime(Math.Max(a.StartDate.Ticks, companyStart.Ticks)).Date;
        var missing = new List<string>();
        for (var cursor = new DateTime(firstMonth.Year, firstMonth.Month, 1); cursor < month; cursor = cursor.AddMonths(1))
        {
            if (actual.TryGetValue((cursor.Year, cursor.Month), out var amt)) { acc += amt; continue; }
            var planned = PeriodEndRules.AssetDepreciation(a.Cost, a.Months, acc, a.StartDate, null, cursor.Year, cursor.Month, a.ByDay, revs);
            if (planned > 0) missing.Add(cursor.ToString("MM/yyyy", CultureInfo.InvariantCulture));
        }
        if (missing.Count > 0)
            throw new ErpException($"Chưa {(a.Kind == "fixed" ? "trích khấu hao" : "phân bổ")} tháng {string.Join(", ", missing.Take(6))}{(missing.Count > 6 ? "…" : "")}: hãy chạy ở màn Thực hiện cuối kỳ trước khi {action}.");
        return acc;
    }

    // ------------------------------------------------------------------ ghi giảm

    public sealed record DisposalPlan(List<GenLine> Lines, decimal Accumulated, decimal Residual, decimal LastMonth, List<string> Notes);

    public async Task<DisposalPlan> PreviewDisposalAsync(int companyId, int id, AssetDisposalInput input)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var a = await LoadForUpdate(conn, tx, companyId, id);
        // Ghi giảm một phần số lượng: tách thử trong giao dịch (rồi huỷ) để tính đúng phần giá trị ghi giảm.
        if (await PartialDisposalTarget(conn, tx, companyId, 0, a, input) is { } b) a = b;
        var plan = await Plan(conn, tx, companyId, a, input);
        await tx.RollbackAsync();
        return plan;
    }

    public async Task<long?> DisposeAsync(int companyId, int userId, int id, AssetDisposalInput input)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var a = await LoadForUpdate(conn, tx, companyId, id);
        if (await PartialDisposalTarget(conn, tx, companyId, userId, a, input) is { } b) a = b;
        var plan = await Plan(conn, tx, companyId, a, input);
        long? voucherId = null;
        if (plan.Lines.Count > 0)
        {
            var qtyText = a.SplitFromId is not null ? $" ({Qty(a.Quantity)}{(a.Unit is null ? "" : " " + a.Unit)})" : "";
            var desc = string.IsNullOrWhiteSpace(input.Description) ? $"Ghi giảm {Label(a)} {a.Code}{qtyText} - {a.Name}" : input.Description.Trim();
            voucherId = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, new VoucherInput(
                "GG", null, input.Date.Date, null, null, null, null, null, desc, "VND", 1, null, null, 0, true,
                plan.Lines.Select(l => new VoucherLineInput(l.Debit, l.Credit, l.Amount, l.Description, null, a.JobId)).ToList()));
        }
        await conn.ExecuteAsync("update fixed_assets set disposal_date = @date::date, disposal_voucher_id = @voucherId where id = @id",
            new { date = input.Date.Date, voucherId, id = a.Id }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "dispose", "fixed_assets", a.Id, $"{a.Code} {input.Date:yyyy-MM-dd}");
        await tx.CommitAsync();
        return voucherId;
    }

    public async Task UndoDisposalAsync(int companyId, int userId, int id)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var a = await LoadForUpdate(conn, tx, companyId, id);
        if (a.DisposalDate is not DateTime dd) throw new ErpException("Tài sản chưa ghi giảm.", 404);
        await EnsureNoDepreciationFrom(conn, tx, a, dd, "huỷ ghi giảm");
        if (a.DisposalVoucherId is long vid) await DeleteVoucher(conn, tx, companyId, vid);
        else await VoucherService.EnsurePeriodOpen(conn, tx, companyId, dd);
        await conn.ExecuteAsync("update fixed_assets set disposal_date = null, disposal_voucher_id = null where id = @id", new { id }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "undo-dispose", "fixed_assets", id, a.Code);
        await tx.CommitAsync();
    }

    private async Task<DisposalPlan> Plan(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, AssetRow a, AssetDisposalInput input)
    {
        if (a.DisposalDate is not null) throw new ErpException($"{Label(a)} {a.Code} đã ghi giảm ngày {Fmt(a.DisposalDate.Value)}.", 409);
        var date = input.Date.Date;
        if (date < a.StartDate) throw new ErpException($"Ngày ghi giảm phải từ ngày bắt đầu tính ({Fmt(a.StartDate)}).");
        var companyStart = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId }, tx);
        if (date < companyStart) throw new ErpException($"Ngày ghi giảm trước ngày bắt đầu dùng phần mềm ({Fmt(companyStart)}).");
        await EnsureNoDepreciationFrom(conn, tx, a, date, "ghi giảm");

        var loss = input.LossAccount?.Trim();
        if (string.IsNullOrEmpty(loss)) loss = a.Kind == "fixed" ? "811" : a.ExpenseAccount;

        // Luỹ kế đến hết tháng trước tháng ghi giảm: tháng nào lẽ ra phải trích mà chưa trích thì dừng lại.
        var revs = (await Revaluations(conn, tx, [a.Id]))[a.Id].ToList();
        if (revs.Count > 0 && revs.Max(r => r.Month) > date) throw new ErpException("Ngày ghi giảm trước lần đánh giá lại gần nhất.");
        var acc = await AccumulatedThrough(conn, tx, companyStart, a, new DateTime(date.Year, date.Month, 1), revs, "ghi giảm");

        // Tháng ghi giảm: chỉ tài sản tính theo ngày mới có khấu hao (những ngày trước ngày ghi giảm).
        var last = PeriodEndRules.AssetDepreciation(a.Cost, a.Months, acc, a.StartDate, date, date.Year, date.Month, a.ByDay, revs);
        // Hao mòn trên sổ = đã trích + điều chỉnh của các lần đánh giá lại.
        acc += last + PeriodEndRules.RevaluationAdjustment(revs);
        var residual = a.Cost - acc;
        var notes = new List<string>();
        if (last > 0)
            notes.Add($"Khấu hao những ngày sử dụng của tháng {Month(date)}: {FinancialReports.Fmt(last)} — chạy khấu hao tháng này sau khi ghi giảm.");

        var lines = new List<GenLine>();
        if (a.Kind == "fixed")
        {
            if (acc > 0) lines.Add(new GenLine(a.DepAccount!, a.AssetAccount, acc, "Ghi giảm hao mòn luỹ kế"));
            if (residual > 0) lines.Add(new GenLine(loss, a.AssetAccount, residual, "Giá trị còn lại của TSCĐ ghi giảm"));
        }
        else if (residual > 0)
        {
            lines.Add(new GenLine(loss, a.AssetAccount, residual, "Giá trị còn lại chưa phân bổ của CCDC ghi giảm"));
        }
        if (lines.Count == 0) notes.Add("Đã phân bổ hết: chỉ ghi ngày ghi giảm, không lập chứng từ.");
        if (a.Kind == "fixed") notes.Add("Tiền thu thanh lý, nhượng bán (Nợ 111/112/131 / Có 711, 33311) và chi phí thanh lý lập bằng phiếu thu / hoá đơn như thường.");
        return new DisposalPlan(lines, acc, residual, last, notes);
    }

    // ------------------------------------------------------------------ chuyển TSCĐ thuê tài chính thành sở hữu

    /// <summary>Tháng chuyển sở hữu của tài sản (để khấu hao các tháng trước vẫn ghi Có TK hao mòn thuê tài chính).</summary>
    internal static async Task<ILookup<int, (DateTime Month, string OldDep)>> Conversions(IDbConnection conn, IDbTransaction? tx, int[] assetIds)
        => (await conn.QueryAsync<(int AssetId, DateTime Month, string OldDep)>(
                "select asset_id, month::timestamp, old_dep_account from asset_conversions where asset_id = any(@assetIds) order by month",
                new { assetIds }, tx))
            .ToLookup(r => r.AssetId, r => (r.Month, r.OldDep));

    /// <summary>
    /// Hết hạn thuê, được chuyển giao quyền sở hữu: chứng từ TS Nợ 211x / Có 212x (nguyên giá), Nợ 2142x / Có 2141x (hao mòn luỹ kế trên sổ đến hết
    /// tháng trước), giá mua lại Nợ 211x / Có 111 / 112 / 331 (tăng nguyên giá, khấu hao trong số tháng còn lại). Phải khấu hao đủ các tháng trước,
    /// chưa khấu hao từ tháng chuyển; từ tháng chuyển khấu hao ghi Có TK hao mòn mới.
    /// </summary>
    public async Task<long> ConvertLeaseAsync(int companyId, int userId, int id, AssetLeaseConversionInput input)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var a = await LoadForUpdate(conn, tx, companyId, id);
        if (a.Kind != "fixed" || !a.AssetAccount.StartsWith("212")) throw new ErpException($"Chỉ chuyển TSCĐ thuê tài chính (TK nguyên giá 212x); {a.Code} ghi TK {a.AssetAccount}.");
        if (a.DisposalDate is not null) throw new ErpException($"TSCĐ {a.Code} đã ghi giảm.", 409);
        var newAsset = input.AssetAccount?.Trim() ?? "";
        var newDep = input.DepAccount?.Trim() ?? "";
        if (!newAsset.StartsWith("211")) throw new ErpException("TK nguyên giá mới phải là TK 211x (TSCĐ hữu hình).");
        if (!newDep.StartsWith("2141")) throw new ErpException("TK hao mòn mới phải là TK 2141x.");
        foreach (var acc in new[] { newAsset, newDep })
            if (!await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from accounts x where x.company_id = @companyId and x.code = @acc and x.is_active
                                  and not exists(select 1 from accounts c where c.company_id = x.company_id and c.parent_code = x.code))
                    """, new { companyId, acc }, tx))
                throw new ErpException($"TK {acc} không có hoặc không phải TK chi tiết.");
        var extra = input.ExtraCost ?? 0;
        if (extra < 0 || decimal.Round(extra, 0) != extra) throw new ErpException("Giá mua lại không âm, không có số lẻ.");
        var credit = input.CreditAccount?.Trim();
        if (extra > 0 && string.IsNullOrEmpty(credit)) throw new ErpException("Có giá mua lại: chọn TK đối ứng (111, 112, 331…).");

        var month = new DateTime(input.Date.Year, input.Date.Month, 1);
        var companyStart = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId }, tx);
        if (input.Date.Date < companyStart) throw new ErpException($"Ngày chuyển trước ngày bắt đầu dùng phần mềm ({Fmt(companyStart)}).");
        if (input.Date.Date < a.StartDate) throw new ErpException($"Ngày chuyển phải từ ngày bắt đầu khấu hao ({Fmt(a.StartDate)}).");
        if (extra > 0 && month <= new DateTime(a.StartDate.Year, a.StartDate.Month, 1))
            throw new ErpException("Có giá mua lại thì ngày chuyển phải sau tháng bắt đầu khấu hao.");
        var revs = (await Revaluations(conn, tx, [a.Id]))[a.Id].ToList();
        if (revs.Count > 0 && revs.Max(r => r.Month) >= month) throw new ErpException("Đã có đánh giá lại từ tháng này trở đi.");
        await EnsureNoDepreciationFrom(conn, tx, a, month, "chuyển sở hữu");
        var acc0 = await AccumulatedThrough(conn, tx, companyStart, a, month, revs, "chuyển sở hữu");
        var book = acc0 + PeriodEndRules.RevaluationAdjustment(revs);

        var rem = input.RemainingMonths ?? 0;
        if (extra > 0 && rem == 0)
        {
            var sim = acc0;
            for (var cursor = month; rem < 1200; cursor = cursor.AddMonths(1))
            {
                var amt = PeriodEndRules.AssetDepreciation(a.Cost, a.Months, sim, a.StartDate, null, cursor.Year, cursor.Month, a.ByDay, revs);
                if (amt <= 0) break;
                sim += amt;
                rem++;
            }
            if (rem == 0) throw new ErpException("TSCĐ đã khấu hao hết: nhập số tháng khấu hao còn lại cho phần giá mua lại.");
        }
        if (extra > 0 && rem is <= 0 or > 1200) throw new ErpException("Số tháng khấu hao còn lại phải từ 1 đến 1200.");

        var desc = string.IsNullOrWhiteSpace(input.Description) ? $"Chuyển TSCĐ thuê tài chính {a.Code} - {a.Name} thành TSCĐ sở hữu" : input.Description.Trim();
        var lines = new List<VoucherLineInput> { new(newAsset, a.AssetAccount, a.Cost, "Chuyển nguyên giá TSCĐ thuê tài chính sang TSCĐ sở hữu", null, a.JobId) };
        if (book > 0) lines.Add(new VoucherLineInput(a.DepAccount!, newDep, book, "Chuyển hao mòn luỹ kế TSCĐ thuê tài chính", null, a.JobId));
        if (extra > 0) lines.Add(new VoucherLineInput(newAsset, credit, extra, "Giá mua lại TSCĐ thuê tài chính", input.PartnerId, a.JobId));
        var voucherId = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, new VoucherInput(
            "TS", null, input.Date.Date, null, input.PartnerId, null, null, null, desc, "VND", 1, null, null, 0, true, lines));
        var convId = await conn.ExecuteScalarAsync<long>("""
            insert into asset_conversions(asset_id, month, conversion_date, old_asset_account, old_dep_account, new_asset_account, new_dep_account,
                cost, accumulated, extra_cost, extra_account, partner_id, voucher_id, reason, created_by)
            values (@id, @month::date, @date::date, @oldA, @oldD, @newAsset, @newDep, @cost, @book, @extra, @credit, @PartnerId, @voucherId, @desc, @userId)
            returning id
            """, new { id, month, date = input.Date.Date, oldA = a.AssetAccount, oldD = a.DepAccount, newAsset, newDep, cost = a.Cost, book, extra,
                credit = extra > 0 ? credit : null, input.PartnerId, voucherId, desc, userId }, tx);
        if (extra > 0)
        {
            await conn.ExecuteAsync("""
                insert into asset_revaluations(asset_id, month, voucher_date, old_cost, old_months, accumulated_at, book_accumulated,
                    new_cost, new_accumulated, remaining_months, reason, voucher_id, created_by, conversion_id)
                values (@id, @month::date, @date::date, @cost, @oldMonths, @acc0, @book, @newCost, @book, @rem, 'Giá mua lại khi chuyển sở hữu', null, @userId, @convId)
                """, new { id, month, date = input.Date.Date, cost = a.Cost, oldMonths = revs.Count > 0 ? revs[^1].RemainingMonths : a.Months, acc0, book,
                    newCost = a.Cost + extra, rem, userId, convId }, tx);
        }
        await conn.ExecuteAsync("update fixed_assets set asset_account = @newAsset, dep_account = @newDep, original_cost = original_cost + @extra where id = @id",
            new { newAsset, newDep, extra, id }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "convert-lease", "fixed_assets", id,
            $"{a.Code} {Month(month)}: {a.AssetAccount}/{a.DepAccount} → {newAsset}/{newDep}{(extra > 0 ? $", mua lại {FinancialReports.Fmt(extra)}" : "")}");
        await tx.CommitAsync();
        return voucherId;
    }

    /// <summary>Huỷ chuyển sở hữu: xoá chứng từ, trả TK nguyên giá / hao mòn thuê tài chính (chưa khấu hao từ tháng chuyển, chưa có thay đổi sau đó).</summary>
    public async Task UndoConvertLeaseAsync(int companyId, int userId, int id)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var a = await LoadForUpdate(conn, tx, companyId, id);
        var c = await conn.QuerySingleOrDefaultAsync<(long Id, DateTime Month, string OldA, string OldD, decimal Extra, long? VoucherId)>("""
            select id, month::timestamp, old_asset_account, old_dep_account, extra_cost, voucher_id from asset_conversions
            where asset_id = @id order by month desc, id desc limit 1
            """, new { id }, tx);
        if (c.Id == 0) throw new ErpException("Tài sản chưa chuyển sở hữu.", 404);
        if (a.DisposalDate is not null) throw new ErpException("Tài sản đã ghi giảm: huỷ ghi giảm trước.", 409);
        var lastRev = await conn.QuerySingleOrDefaultAsync<(long Id, long? ConversionId, DateTime Month)>(
            "select id, conversion_id, month::timestamp from asset_revaluations where asset_id = @id order by month desc, id desc limit 1", new { id }, tx);
        if (lastRev.Id != 0 && lastRev.ConversionId != c.Id && lastRev.Month >= c.Month)
            throw new ErpException("Đã đánh giá lại sau khi chuyển sở hữu: huỷ đánh giá lại trước.", 409);
        await EnsureNoDepreciationFrom(conn, tx, a, c.Month, "huỷ chuyển sở hữu");
        if (c.VoucherId is long vid) await DeleteVoucher(conn, tx, companyId, vid);
        await conn.ExecuteAsync("delete from asset_conversions where id = @cid", new { cid = c.Id }, tx);
        await conn.ExecuteAsync("update fixed_assets set asset_account = @OldA, dep_account = @OldD, original_cost = original_cost - @Extra where id = @id",
            new { c.OldA, c.OldD, c.Extra, id }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "undo-convert-lease", "fixed_assets", id, $"{a.Code} {Month(c.Month)}");
        await tx.CommitAsync();
    }

    // ------------------------------------------------------------------ tách CCDC theo số lượng

    private async Task<int> SplitTransferAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, AssetRow a,
        AssetTransferInput input, decimal qty)
    {
        var dept = string.IsNullOrWhiteSpace(input.Department) ? null : input.Department.Trim();
        var exp = string.IsNullOrWhiteSpace(input.ExpenseAccount) ? a.ExpenseAccount : input.ExpenseAccount.Trim();
        if (dept is { Length: > 150 }) throw new ErpException("Bộ phận tối đa 150 ký tự.");
        if (dept == a.Department && exp == a.ExpenseAccount && input.JobId == a.JobId) throw new ErpException("Bộ phận, TK chi phí, vụ việc không đổi.");
        if (!await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from accounts x where x.company_id = @companyId and x.code = @exp and x.is_active
                              and not exists(select 1 from accounts c where c.company_id = x.company_id and c.parent_code = x.code))
                """, new { companyId, exp }, tx))
            throw new ErpException($"TK chi phí {exp} không có hoặc không phải TK chi tiết.");
        if (input.JobId is int jid && !await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from jobs where id = @jid and company_id = @companyId)", new { jid, companyId }, tx))
            throw new ErpException("Vụ việc không thuộc đơn vị đang làm việc.");
        var reason = string.IsNullOrWhiteSpace(input.Reason) ? $"Điều chuyển {Qty(qty)}{(a.Unit is null ? "" : " " + a.Unit)} sang {dept ?? "(không ghi bộ phận)"}" : input.Reason.Trim();
        return await SplitAsync(conn, tx, companyId, userId, a, input.Date.Date, qty, input.NewCode, dept, exp, input.JobId, reason, "điều chuyển");
    }

    /// <summary>Ghi giảm CCDC một phần số lượng: tách phần đó thành CCDC mới (cùng bộ phận, TK chi phí) và trả về CCDC mới để ghi giảm; null nếu ghi giảm cả.</summary>
    private async Task<AssetRow?> PartialDisposalTarget(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, AssetRow a,
        AssetDisposalInput input)
    {
        if (input.Quantity is not decimal q || q == a.Quantity) return null;
        if (a.DisposalDate is not null) throw new ErpException($"{Label(a)} {a.Code} đã ghi giảm ngày {Fmt(a.DisposalDate.Value)}.", 409);
        var reason = $"Ghi giảm {Qty(q)}{(a.Unit is null ? "" : " " + a.Unit)}";
        var id = await SplitAsync(conn, tx, companyId, userId, a, input.Date.Date, q, null, a.Department, a.ExpenseAccount, a.JobId, reason, "ghi giảm");
        return await LoadForUpdate(conn, tx, companyId, id);
    }

    /// <summary>
    /// Tách <paramref name="qty"/> đơn vị của CCDC thành CCDC mới từ ngày <paramref name="date"/>: giá trị, số đã phân bổ chia theo tỷ lệ số lượng.
    /// Tháng bắt đầu phân bổ (chưa phân bổ tháng nào): CCDC mới cùng ngày bắt đầu, số tháng, giá trị / đã phân bổ trước chia thẳng.
    /// Sau đó: phải phân bổ đủ các tháng trước và chưa phân bổ từ tháng tách; từ tháng tách hai bên phân bổ phần chưa phân bổ của mình trong cùng số kỳ
    /// còn lại (ghi như một lần điều chỉnh, huỷ bằng Huỷ tách). Cùng TK chờ phân bổ nên không lập chứng từ.
    /// </summary>
    private static async Task<int> SplitAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, AssetRow a, DateTime date,
        decimal qty, string? newCode, string? dept, string expense, int? jobId, string reason, string action)
    {
        if (a.Kind != "tool") throw new ErpException("Chỉ công cụ dụng cụ mới tách theo số lượng (TSCĐ điều chuyển, ghi giảm cả tài sản).");
        if (a.DisposalDate is not null) throw new ErpException($"CCDC {a.Code} đã ghi giảm.", 409);
        if (qty <= 0 || qty >= a.Quantity || decimal.Round(qty, 3) != qty)
            throw new ErpException($"Số lượng {action} phải lớn hơn 0 và nhỏ hơn số lượng hiện có ({Qty(a.Quantity)}); {action} cả thì để trống số lượng.");
        if (date < a.StartDate) throw new ErpException($"Ngày {action} phải từ ngày bắt đầu phân bổ ({Fmt(a.StartDate)}).");
        var companyStart = await conn.ExecuteScalarAsync<DateTime>("select start_date::timestamp from companies where id = @companyId", new { companyId }, tx);
        if (date < companyStart) throw new ErpException($"Ngày {action} trước ngày bắt đầu dùng phần mềm ({Fmt(companyStart)}).");
        await VoucherService.EnsurePeriodOpen(conn, tx, companyId, date);
        var month = new DateTime(date.Year, date.Month, 1);
        await EnsureNoDepreciationFrom(conn, tx, a, month, action);
        var revs = (await Revaluations(conn, tx, [a.Id]))[a.Id].ToList();
        if (revs.Count > 0 && revs.Max(r => r.Month) > month) throw new ErpException($"CCDC {a.Code} đã có điều chỉnh sau tháng {action}.");

        var code = string.IsNullOrWhiteSpace(newCode) ? null : newCode.Trim();
        if (code is { Length: > 40 }) throw new ErpException("Mã CCDC tối đa 40 ký tự.");
        if (code is null)
        {
            for (var n = 1; code is null; n++)
            {
                var c = $"{a.Code}-{n}";
                if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from fixed_assets where company_id = @companyId and kind = 'tool' and code = @c)",
                        new { companyId, c }, tx)) code = c;
            }
        }
        else if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from fixed_assets where company_id = @companyId and kind = 'tool' and code = @code)",
                     new { companyId, code }, tx))
            throw new ErpException($"Mã tài sản {code} đã có.", 409);

        var initial = month <= new DateTime(a.StartDate.Year, a.StartDate.Month, 1);
        decimal acc, book, costB, bookB;
        int rem = 0;
        if (initial)
        {
            // Chưa phân bổ tháng nào: chia thẳng giá trị và số đã phân bổ trước khi dùng phần mềm.
            acc = book = a.AccumulatedOpening;
            costB = decimal.Round(a.Cost * qty / a.Quantity, 0, MidpointRounding.AwayFromZero);
            bookB = decimal.Round(book * qty / a.Quantity, 0, MidpointRounding.AwayFromZero);
        }
        else
        {
            acc = await AccumulatedThrough(conn, tx, companyStart, a, month, revs, action);
            book = acc + PeriodEndRules.RevaluationAdjustment(revs);
            // Số kỳ còn lại theo lịch phân bổ hiện tại (từ tháng tách đến khi hết giá trị).
            var sim = acc;
            for (var cursor = month; rem < 1200; cursor = cursor.AddMonths(1))
            {
                var amt = PeriodEndRules.AssetDepreciation(a.Cost, a.Months, sim, a.StartDate, null, cursor.Year, cursor.Month, a.ByDay, revs);
                if (amt <= 0) break;
                sim += amt;
                rem++;
            }
            if (rem == 0) rem = 1;
            costB = decimal.Round(a.Cost * qty / a.Quantity, 0, MidpointRounding.AwayFromZero);
            bookB = decimal.Round(book * qty / a.Quantity, 0, MidpointRounding.AwayFromZero);
        }
        if (costB <= 0 || costB >= a.Cost) throw new ErpException($"Giá trị phần {action} ({FinancialReports.Fmt(costB)}) không hợp lệ: kiểm tra số lượng.");
        if (bookB > costB) bookB = costB;

        var bId = await conn.ExecuteScalarAsync<int>("""
            insert into fixed_assets(company_id, kind, code, name, category, asset_account, dep_account, expense_account, department, job_id,
                original_cost, start_date, months, accumulated_opening, prorate_by_day, note, quantity, unit, split_from_id, split_date,
                increase_voucher_id, increase_linked)
            select company_id, kind, @code, name, category, asset_account, dep_account, @expense, @dept, @jobId,
                   @costB, @start::date, @months, @bookB, prorate_by_day, note, @qty, unit, id, @date::date,
                   increase_voucher_id, increase_voucher_id is not null
            from fixed_assets where id = @id
            returning id
            """, new { code, expense, dept, jobId, costB, start = initial ? a.StartDate : month, months = initial ? a.Months : rem, bookB, qty, date, id = a.Id }, tx);
        if (initial)
        {
            await conn.ExecuteAsync("""
                update fixed_assets set original_cost = original_cost - @costB, accumulated_opening = accumulated_opening - @bookB, quantity = quantity - @qty
                where id = @id
                """, new { costB, bookB, qty, id = a.Id }, tx);
        }
        else
        {
            const string ins = """
                insert into asset_revaluations(asset_id, month, voucher_date, old_cost, old_months, accumulated_at, book_accumulated,
                    new_cost, new_accumulated, remaining_months, reason, voucher_id, created_by, split_asset_id)
                values (@assetId, @month::date, @date::date, @oldCost, @oldMonths, @accAt, @book, @newCost, @newAcc, @rem, @reason, null, @userId, @bId)
                """;
            var oldMonths = revs.Count > 0 ? revs[^1].RemainingMonths : a.Months;
            await conn.ExecuteAsync(ins, new { assetId = a.Id, month, date, oldCost = a.Cost, oldMonths, accAt = acc, book,
                newCost = a.Cost - costB, newAcc = book - bookB, rem, reason, userId, bId }, tx);
            await conn.ExecuteAsync(ins, new { assetId = bId, month, date, oldCost = costB, oldMonths = rem, accAt = bookB, book = bookB,
                newCost = costB, newAcc = bookB, rem, reason, userId, bId }, tx);
            await conn.ExecuteAsync("update fixed_assets set original_cost = original_cost - @costB, quantity = quantity - @qty where id = @id",
                new { costB, qty, id = a.Id }, tx);
        }
        await Audit.WriteAsync(conn, tx, companyId, userId, "split", "fixed_assets", a.Id,
            $"{a.Code} {Fmt(date)}: tách {Qty(qty)} → {code} ({FinancialReports.Fmt(costB)}, đã phân bổ {FinancialReports.Fmt(bookB)}) — {reason}");
        return bId;
    }

    /// <summary>
    /// Huỷ tách: gộp CCDC tách trở lại CCDC gốc (huỷ luôn ghi giảm của CCDC tách nếu có — xoá chứng từ ghi giảm).
    /// Điều kiện: CCDC tách chưa phân bổ, chưa điều chuyển / điều chỉnh / tách tiếp, chưa kiểm kê, không có tệp đính kèm;
    /// CCDC gốc chưa ghi giảm, chưa phân bổ từ tháng tách và lần tách này là thay đổi gần nhất.
    /// </summary>
    public async Task UndoSplitAsync(int companyId, int userId, int id)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var b = await LoadForUpdate(conn, tx, companyId, id);
        if (b.SplitFromId is not int pid) throw new ErpException($"{Label(b)} {b.Code} không phải CCDC tách từ CCDC khác.", 404);
        var a = await LoadForUpdate(conn, tx, companyId, pid);
        if (a.DisposalDate is not null) throw new ErpException($"CCDC gốc {a.Code} đã ghi giảm: huỷ ghi giảm của {a.Code} trước.", 409);
        var blocker = await conn.QuerySingleAsync<(string? Child, bool Moved, int OtherRevs, bool Lines, bool Counted, bool Files)>("""
            select (select code from fixed_assets where split_from_id = @id order by id limit 1),
                   exists(select 1 from asset_transfers where asset_id = @id),
                   (select count(*)::int from asset_revaluations where asset_id = @id and split_asset_id is distinct from @id),
                   exists(select 1 from depreciation_lines where asset_id = @id),
                   exists(select 1 from asset_count_lines where asset_id = @id),
                   exists(select 1 from attachments where asset_id = @id)
            """, new { id }, tx);
        if (blocker.Child is not null) throw new ErpException($"Đã tách tiếp CCDC {blocker.Child} từ {b.Code}: huỷ tách đó trước.", 409);
        if (blocker.Moved) throw new ErpException($"CCDC {b.Code} đã điều chuyển: huỷ điều chuyển trước.", 409);
        if (blocker.OtherRevs > 0) throw new ErpException($"CCDC {b.Code} đã điều chỉnh: huỷ điều chỉnh trước.", 409);
        if (blocker.Lines) throw new ErpException($"Đã phân bổ CCDC {b.Code}: hãy huỷ các tháng đó ở màn Thực hiện cuối kỳ trước.", 409);
        if (blocker.Counted) throw new ErpException($"CCDC {b.Code} đã có trong biên bản kiểm kê: xoá biên bản (nháp) đó trước.", 409);
        if (blocker.Files) throw new ErpException($"CCDC {b.Code} có tệp đính kèm: xoá tệp trước.", 409);

        var splitMonth = new DateTime(b.SplitDate!.Value.Year, b.SplitDate.Value.Month, 1);
        var rev = await conn.QuerySingleOrDefaultAsync<(long Id, decimal OldCost)>(
            "select id, old_cost from asset_revaluations where asset_id = @pid and split_asset_id = @id", new { pid, id }, tx);
        if (rev.Id != 0)
        {
            var lastId = await conn.ExecuteScalarAsync<long>(
                "select id from asset_revaluations where asset_id = @pid order by month desc, id desc limit 1", new { pid }, tx);
            if (lastId != rev.Id) throw new ErpException($"CCDC gốc {a.Code} đã có điều chỉnh / tách sau lần tách {b.Code}: huỷ các lần đó trước.", 409);
        }
        else if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from asset_revaluations where asset_id = @pid)", new { pid }, tx))
            throw new ErpException($"CCDC gốc {a.Code} đã có điều chỉnh: huỷ điều chỉnh trước.", 409);
        await EnsureNoDepreciationFrom(conn, tx, a, rev.Id != 0 ? splitMonth : new DateTime(a.StartDate.Year, a.StartDate.Month, 1), "huỷ tách");

        if (b.DisposalVoucherId is long dvid) await DeleteVoucher(conn, tx, companyId, dvid);
        else if (b.DisposalDate is DateTime dd) await VoucherService.EnsurePeriodOpen(conn, tx, companyId, dd);
        await VoucherService.EnsurePeriodOpen(conn, tx, companyId, b.SplitDate.Value);

        if (rev.Id != 0)
        {
            await conn.ExecuteAsync("delete from asset_revaluations where split_asset_id = @id", new { id }, tx);
            await conn.ExecuteAsync("update fixed_assets set original_cost = @OldCost, quantity = quantity + @q where id = @pid",
                new { rev.OldCost, q = b.Quantity, pid }, tx);
        }
        else
        {
            await conn.ExecuteAsync("""
                update fixed_assets set original_cost = original_cost + @c, accumulated_opening = accumulated_opening + @o, quantity = quantity + @q
                where id = @pid
                """, new { c = b.Cost, o = b.AccumulatedOpening, q = b.Quantity, pid }, tx);
        }
        await conn.ExecuteAsync("delete from fixed_assets where id = @id", new { id }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "undo-split", "fixed_assets", pid, $"{a.Code} ← {b.Code} ({Qty(b.Quantity)})");
        await tx.CommitAsync();
    }

    private static string Qty(decimal q) => q.ToString("#,##0.###", CultureInfo.GetCultureInfo("vi-VN"));

    private static async Task EnsureNoDepreciationFrom(NpgsqlConnection conn, NpgsqlTransaction tx, AssetRow a, DateTime date, string action)
    {
        var later = await conn.QuerySingleOrDefaultAsync<string?>("""
            select lpad(month::text, 2, '0') || '/' || year from depreciation_lines
            where asset_id = @id and (year > @y or (year = @y and month >= @m))
            order by year, month limit 1
            """, new { id = a.Id, y = date.Year, m = date.Month }, tx);
        if (later is not null)
            throw new ErpException($"Đã {(a.Kind == "fixed" ? "trích khấu hao" : "phân bổ")} tháng {later} cho tài sản này: hãy huỷ các tháng từ {Month(date)} trở đi ở màn Thực hiện cuối kỳ, {action} rồi chạy lại.");
    }

    private static async Task DeleteVoucher(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, long voucherId)
    {
        var date = await conn.ExecuteScalarAsync<DateTime?>(
            "select posting_date::timestamp from vouchers where id = @voucherId and company_id = @companyId", new { voucherId, companyId }, tx);
        if (date is null) return;
        await VoucherService.EnsurePeriodOpen(conn, tx, companyId, date.Value);
        await conn.ExecuteAsync("delete from vouchers where id = @voucherId and company_id = @companyId", new { voucherId, companyId }, tx);
    }

    private static string Month(DateTime d) => d.ToString("MM/yyyy", CultureInfo.InvariantCulture);

    private static string Fmt(DateTime d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
}
