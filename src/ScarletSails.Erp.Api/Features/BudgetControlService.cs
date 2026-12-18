using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Người lưu có quyền vượt ngân sách (budget.override) và lý do đã ghi (null = chưa ghi).</summary>
public sealed record BudgetOverride(bool CanOverride, string? Reason)
{
    public static BudgetOverride Of(HttpContext ctx, string? reason) => new(ctx.User.HasPerm(Perm.BudgetOverride), reason);
}

/// <summary>Kiểm soát ngân sách khi phát sinh (165): đọc tuỳ chọn, dòng ngân sách, thực hiện, cam kết còn mở; chặn / cảnh báo khi lưu chứng từ.</summary>
public static class BudgetControlService
{
    public static async Task<BudgetControlSettings> SettingsAsync(IDbConnection conn, int companyId, IDbTransaction? tx = null)
        => await conn.QuerySingleOrDefaultAsync<BudgetControlSettings>("""
               select mode as "Mode", period as "Period", warn_percent as "WarnPercent" from budget_control_settings where company_id = @companyId
               """, new { companyId }, tx) ?? BudgetControlSettings.Default;

    /// <summary>Dòng ngân sách chi phí (TK không phải doanh thu / thu nhập) của bản đang dùng năm <paramref name="year"/>.</summary>
    public static async Task<List<BudgetLineDef>> LinesAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int year, int? budgetId = null)
        => (await conn.QueryAsync<LineRow>("""
            select l.id as "Id", b.year as "Year", l.line_no as "LineNo", l.account as "Account", l.job_id as "JobId", l.expense_item_id as "ExpenseItemId",
                   l.stat_code_id as "StatCodeId", l.label as "Label", j.code as "JobCode", ei.code as "ExpenseItemCode", sc.code as "StatCode",
                   l.m1 as "M1", l.m2 as "M2", l.m3 as "M3", l.m4 as "M4", l.m5 as "M5", l.m6 as "M6",
                   l.m7 as "M7", l.m8 as "M8", l.m9 as "M9", l.m10 as "M10", l.m11 as "M11", l.m12 as "M12"
            from budget_lines l join budgets b on b.id = l.budget_id
            left join jobs j on j.id = l.job_id left join expense_items ei on ei.id = l.expense_item_id left join stat_codes sc on sc.id = l.stat_code_id
            where b.company_id = @companyId and (case when @budgetId::int is null then b.is_active and b.year = @year else b.id = @budgetId end)
            order by l.line_no
            """, new { companyId, year, budgetId }, tx))
            .Where(r => !BudgetRules.IsIncome(r.Account))
            .Select(r => new BudgetLineDef(r.Id, r.Year, r.LineNo, r.Account, r.JobId, r.ExpenseItemId, r.StatCodeId, r.Months, r.Label, r.JobCode,
                r.ExpenseItemCode, r.StatCode))
            .ToList();

    /// <summary>Thực hiện (sổ cái, Nợ − Có, bỏ kết chuyển KC / GT như so sánh ngân sách) của năm theo TK × vụ việc × khoản mục × bộ phận × tháng.</summary>
    public static async Task<List<BudgetSpend>> ActualAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int year, IEnumerable<string> prefixes)
    {
        var patterns = prefixes.Distinct().Select(p => p + "%").ToArray();
        if (patterns.Length == 0) return [];
        return (await conn.QueryAsync<(string Account, int? JobId, int? ItemId, int? StatId, int Month, decimal Amount)>("""
            select account, job_id, expense_item_id, stat_code_id, extract(month from posting_date)::int, sum(debit - credit)
            from ledger_entries
            where company_id = @companyId and posting_date between make_date(@year, 1, 1) and make_date(@year, 12, 31)
              and voucher_type not in ('KC', 'GT') and account like any(@patterns)
            group by 1, 2, 3, 4, 5
            """, new { companyId, year, patterns }, tx))
            .Select(r => new BudgetSpend(r.Account, r.JobId, r.ItemId, r.StatId, year, r.Month, r.Amount)).ToList();
    }

    /// <summary>
    /// Cam kết còn mở (VND, chưa thuế GTGT; đề nghị chi theo số tiền đề nghị). <paramref name="exclude"/>: bỏ chứng từ đang sửa.
    /// <paramref name="pendingRequestQty"/>: số lượng (đơn vị cơ bản) theo dòng đề nghị mua mà đơn mua đang lập sẽ đặt — trừ vào phần còn lại của đề nghị.
    /// </summary>
    public static async Task<List<BudgetSpend>> CommitmentsAsync(IDbConnection conn, IDbTransaction? tx, int companyId, BudgetDocRef? exclude = null,
        IReadOnlyDictionary<long, decimal>? pendingRequestQty = null)
    {
        var excludeOrder = exclude is { Kind: "PR" or "PO" } ? exclude.Id : 0;
        var excludeCr = exclude is { Kind: "CR" } ? exclude.Id : 0;
        var orders = await conn.QueryAsync<OrderCommitRow>("""
            select o.kind as "Kind", o.id as "OrderId", o.order_no as "No", o.order_date::timestamp as "Date", o.exchange_rate as "Rate",
                   l.id as "LineId", l.quantity as "Quantity", l.amount - l.discount_amount as "Net",
                   coalesce(l.job_id, o.job_id) as "JobId", l.stat_code_id as "StatCodeId", l.expense_item_id as "ExpenseItemId",
                   i.item_type as "ItemType", i.inventory_account as "InventoryAccount", i.expense_account as "ExpenseAccount",
                   case when o.kind = 'PR' then
                       (select coalesce(sum(x.quantity), 0) from order_lines x join orders xo on xo.id = x.order_id
                        where x.request_line_id = l.id and xo.kind = 'PO' and xo.status in ('open', 'done') and xo.id <> @excludeOrder)
                   else
                       (select coalesce(sum(trade_order_qty(v.voucher_type, t.quantity)), 0) from trade_lines t join vouchers v on v.id = t.voucher_id
                        where t.order_line_id = l.id and v.status = 'posted' and not v.is_delivery)
                   end as "Done"
            from orders o join order_lines l on l.order_id = o.id join items i on i.id = l.item_id
            where o.company_id = @companyId and o.kind in ('PR', 'PO') and o.status = 'open' and o.id <> @excludeOrder
              and coalesce((select a.status from approval_requests a where a.order_id = o.id order by a.id desc limit 1), '') <> 'rejected'
            """, new { companyId, excludeOrder }, tx);
        var list = new List<BudgetSpend>();
        foreach (var r in orders)
        {
            if (r.Quantity <= 0) continue;
            var rest = r.Quantity - r.Done - (r.Kind == "PR" ? pendingRequestQty?.GetValueOrDefault(r.LineId) ?? 0 : 0);
            if (rest <= 0) continue;
            var amount = decimal.Round(r.Net * r.Rate * Math.Min(rest, r.Quantity) / r.Quantity, 0, MidpointRounding.AwayFromZero);
            if (amount == 0) continue;
            list.Add(new BudgetSpend(BudgetControl.PurchaseAccount(r.ItemType, r.InventoryAccount, r.ExpenseAccount), r.JobId, r.ExpenseItemId, r.StatCodeId,
                r.Date.Year, r.Date.Month, amount, new BudgetDocRef(r.Kind, r.OrderId), r.No));
        }
        var requests = await conn.QueryAsync<(int Id, string No, DateTime Date, string Account, int? JobId, int? StatId, int? ItemId, decimal Amount)>("""
            select r.id, r.request_no, r.request_date::timestamp, r.account, r.job_id, r.stat_code_id, r.expense_item_id, r.amount
            from cash_requests r left join vouchers v on v.id = r.voucher_id
            where r.company_id = @companyId and r.kind = 'payment' and r.id <> @excludeCr
              and (r.status in ('submitted', 'approved') or (r.status = 'done' and (v.id is null or v.status <> 'posted')))
            """, new { companyId, excludeCr }, tx);
        list.AddRange(requests.Select(r => new BudgetSpend(r.Account, r.JobId, r.ItemId, r.StatId, r.Date.Year, r.Date.Month, r.Amount,
            new BudgetDocRef("CR", r.Id), r.No)));
        return list;
    }

    public static async Task<(CodeTree Items, CodeTree Stats)> TreesAsync(IDbConnection conn, IDbTransaction? tx, int companyId)
    {
        var items = (await conn.QueryAsync<(int Id, int? Parent)>("select id, parent_id from expense_items where company_id = @companyId", new { companyId }, tx))
            .ToDictionary(x => x.Id, x => x.Parent);
        var stats = (await conn.QueryAsync<(int Id, int? Parent)>("select id, parent_id from stat_codes where company_id = @companyId", new { companyId }, tx))
            .ToDictionary(x => x.Id, x => x.Parent);
        return (new CodeTree(items), new CodeTree(stats));
    }

    /// <summary>Ngày, số chứng từ cam kết (null = không tìm thấy).</summary>
    public static async Task<(DateTime Date, string No)?> DocInfoAsync(IDbConnection conn, IDbTransaction? tx, int companyId, BudgetDocRef doc)
        => doc.Kind == "CR"
            ? await conn.QuerySingleOrDefaultAsync<(DateTime, string)?>(
                "select request_date::timestamp, request_no from cash_requests where id = @Id and company_id = @companyId", new { doc.Id, companyId }, tx)
            : await conn.QuerySingleOrDefaultAsync<(DateTime, string)?>(
                "select order_date::timestamp, order_no from orders where id = @Id and company_id = @companyId", new { doc.Id, companyId }, tx);

    /// <summary>Đánh giá đầy đủ cho chứng từ ở tháng (year, month): đọc dòng ngân sách, thực hiện, cây danh mục.</summary>
    public static async Task<List<BudgetCheckRow>> EvaluateAsync(IDbConnection conn, IDbTransaction? tx, int companyId, BudgetControlSettings settings,
        List<BudgetSpend> before, List<BudgetSpend> after, BudgetDocRef doc, int year, int month)
    {
        var lines = await LinesAsync(conn, tx, companyId, year);
        if (lines.Count == 0) return [];
        var actual = await ActualAsync(conn, tx, companyId, year, lines.Select(l => l.Account));
        var (items, stats) = await TreesAsync(conn, tx, companyId);
        return BudgetControl.Evaluate(settings, lines, actual, before, after, doc, year, month, items, stats);
    }

    /// <summary>Bắt đầu lưu chứng từ cam kết: chụp cam kết trước khi lưu (gọi trước mọi thay đổi trong giao dịch).</summary>
    public static async Task<BudgetGate> BeginAsync(IDbConnection conn, IDbTransaction tx, int companyId)
    {
        var settings = await SettingsAsync(conn, companyId, tx);
        return new BudgetGate(settings, settings.Mode == "off" ? [] : await CommitmentsAsync(conn, tx, companyId));
    }

    internal sealed record LineRow(int Id, int Year, int LineNo, string Account, int? JobId, int? ExpenseItemId, int? StatCodeId, string? Label,
        string? JobCode, string? ExpenseItemCode, string? StatCode, decimal M1, decimal M2, decimal M3, decimal M4, decimal M5, decimal M6,
        decimal M7, decimal M8, decimal M9, decimal M10, decimal M11, decimal M12)
    {
        public decimal[] Months => [M1, M2, M3, M4, M5, M6, M7, M8, M9, M10, M11, M12];
    }

    private sealed record OrderCommitRow(string Kind, int OrderId, string No, DateTime Date, decimal Rate, long LineId, decimal Quantity, decimal Net,
        int? JobId, int? StatCodeId, int? ExpenseItemId, string ItemType, string? InventoryAccount, string? ExpenseAccount, decimal Done);
}

/// <summary>
/// Kiểm soát một lần lưu chứng từ cam kết: <see cref="BudgetControlService.BeginAsync"/> trước khi sửa, <see cref="EnforceAsync"/> sau khi ghi (cùng giao dịch).
/// Chặn khi đơn vị chọn "chặn", dòng ngân sách vượt và lần lưu làm tăng số đã dùng của dòng; người có quyền vượt ghi lý do thì lưu được (nhật ký).
/// </summary>
public sealed class BudgetGate(BudgetControlSettings settings, List<BudgetSpend> before)
{
    public BudgetControlSettings Settings => settings;

    public async Task<List<BudgetCheckRow>> EnforceAsync(IDbConnection conn, IDbTransaction tx, int companyId, int userId, BudgetDocRef doc,
        BudgetOverride? ov)
    {
        if (settings.Mode == "off") return [];
        if (await BudgetControlService.DocInfoAsync(conn, tx, companyId, doc) is not (DateTime date, string no)) return [];
        var after = await BudgetControlService.CommitmentsAsync(conn, tx, companyId);
        var rows = await BudgetControlService.EvaluateAsync(conn, tx, companyId, settings, before, after, doc, date.Year, date.Month);
        var blocking = rows.Where(r => r.Blocks).ToList();
        var label = $"{KindName(doc.Kind)} {no}";
        if (blocking.Count > 0)
        {
            var text = string.Join(" ", blocking.Select(BudgetControl.Message));
            if (ov is { CanOverride: true } && !string.IsNullOrWhiteSpace(ov.Reason))
            {
                if (BudgetControl.ValidateReason(ov.Reason) is string bad) throw new ErpException(bad);
                await conn.ExecuteAsync("""
                    insert into budget_overrides(company_id, doc_kind, order_id, cash_request_id, doc_no, user_id, reason, details)
                    values (@companyId, @Kind, @orderId, @crId, @no, @userId, @reason, @text)
                    """, new { companyId, doc.Kind, orderId = doc.Kind == "CR" ? (int?)null : doc.Id, crId = doc.Kind == "CR" ? doc.Id : (int?)null, no, userId,
                        reason = ov.Reason!.Trim(), text }, tx);
                await Audit.WriteAsync(conn, tx, companyId, userId, "budget-override", doc.Kind == "CR" ? "cash_requests" : "order", doc.Id,
                    $"{label}: {ov.Reason!.Trim()} — {text}");
                return rows;
            }
            throw new ErpException($"{label}: {text}" + (ov is { CanOverride: true }
                ? " Ghi lý do vượt ngân sách để vẫn lưu."
                : " Cần người có quyền vượt ngân sách, hoặc điều chỉnh ngân sách / giảm số tiền."), 409);
        }
        var over = rows.Where(r => r.Status == "over" && r.After > r.Before).ToList();
        if (over.Count > 0)
            await Audit.WriteAsync(conn, tx, companyId, userId, "budget-warning", doc.Kind == "CR" ? "cash_requests" : "order", doc.Id,
                $"{label}: {string.Join(" ", over.Select(BudgetControl.Message))}");
        return rows;
    }

    public static string KindName(string kind) => kind switch { "PR" => "Đề nghị mua hàng", "PO" => "Đơn mua hàng", _ => "Đề nghị chi" };
}
