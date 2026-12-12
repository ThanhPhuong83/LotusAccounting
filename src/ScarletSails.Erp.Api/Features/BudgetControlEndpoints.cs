using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record BudgetControlSettingsInput(string Mode, string Period, decimal? WarnPercent);

/// <param name="Quantity">Số lượng theo đơn vị cơ bản.</param>
/// <param name="Net">Thành tiền sau chiết khấu, chưa thuế GTGT, theo loại tiền của chứng từ.</param>
/// <param name="DoneQty">Số lượng đã xong (đề nghị: đã đặt mua; đơn mua: đã lập hoá đơn) — không còn là cam kết.</param>
public sealed record BudgetCheckLine(int ItemId, decimal Quantity, decimal Net, int? JobId = null, int? StatCodeId = null, int? ExpenseItemId = null,
    long? RequestLineId = null, decimal DoneQty = 0);

/// <summary>
/// Kiểm tra ngân sách cho chứng từ đang soạn (Lines cho đề nghị mua / đơn mua; Account + Amount cho đề nghị chi)
/// hoặc chứng từ đã lưu (chỉ Id — theo số liệu đã lưu, vd màn phê duyệt).
/// </summary>
public sealed record BudgetCheckInput(string Kind, int? Id, DateTime? Date, decimal? ExchangeRate = null, List<BudgetCheckLine>? Lines = null,
    string? Account = null, decimal? Amount = null, int? JobId = null, int? StatCodeId = null, int? ExpenseItemId = null);

/// <summary>Kiểm soát ngân sách khi phát sinh (165): tuỳ chọn, kiểm tra trước khi lưu, cam kết theo dòng ngân sách, nhật ký vượt.</summary>
public static class BudgetControlEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/budget-control").RequireAuthorization().CompanyScope();

        g.MapGet("/settings", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var s = await BudgetControlService.SettingsAsync(conn, ctx.CompanyId());
            return Results.Ok(new { mode = s.Mode, period = s.Period, warn_percent = s.WarnPercent, can_override = ctx.User.HasPerm(Perm.BudgetOverride) });
        }).ScopeAware();

        g.MapPut("/settings", async (HttpContext ctx, Db db, BudgetControlSettingsInput i) =>
        {
            var mode = (i.Mode ?? "").Trim().ToLowerInvariant();
            var period = (i.Period ?? "").Trim().ToLowerInvariant();
            if (!BudgetControlSettings.Modes.Contains(mode)) throw new ErpException("Mức kiểm soát phải là tắt (off), cảnh báo (warn) hoặc chặn (block).");
            if (!BudgetControlSettings.Periods.Contains(period))
                throw new ErpException("Kỳ kiểm tra phải là tháng (month), luỹ kế từ đầu năm (ytd) hoặc cả năm (year).");
            if (i.WarnPercent is decimal p && (p <= 0 || p >= 100 || decimal.Round(p, 2) != p))
                throw new ErpException("Ngưỡng cảnh báo sớm từ trên 0 đến dưới 100%, tối đa 2 số lẻ; để trống nếu không dùng.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var old = await BudgetControlService.SettingsAsync(conn, companyId);
            await conn.ExecuteAsync("""
                insert into budget_control_settings(company_id, mode, period, warn_percent, updated_by, updated_at)
                values (@companyId, @mode, @period, @WarnPercent, @userId, now())
                on conflict (company_id) do update set mode = excluded.mode, period = excluded.period, warn_percent = excluded.warn_percent,
                    updated_by = excluded.updated_by, updated_at = now()
                """, new { companyId, mode, period, i.WarnPercent, userId = ctx.UserId() });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "settings", "budget_control", companyId,
                $"{old.Mode}/{old.Period}/{old.WarnPercent} → {mode}/{period}/{i.WarnPercent}");
            return Results.Ok();
        }).RequirePerm(Perm.BudgetEdit);

        g.MapPost("/check", async (HttpContext ctx, Db db, BudgetCheckInput i) =>
        {
            var companyId = ctx.CompanyId();
            var kind = (i.Kind ?? "").Trim().ToUpperInvariant();
            if (kind is not ("PR" or "PO" or "CR")) throw new ErpException("Loại chứng từ phải là PR (đề nghị mua), PO (đơn mua) hoặc CR (đề nghị chi).");
            await using var conn = await db.OpenAsync();
            if (i.Id is int sid)
            {
                if (kind == "CR") await DataScopeGuard.CashRequestAsync(ctx, conn, sid);
                else await DataScopeGuard.OrderAsync(ctx, conn, sid);
            }
            var settings = await BudgetControlService.SettingsAsync(conn, companyId);
            var canOverride = ctx.User.HasPerm(Perm.BudgetOverride);
            if (settings.Mode == "off")
                return Results.Ok(new { mode = settings.Mode, period = settings.Period, warn_percent = settings.WarnPercent, can_override = canOverride,
                    rows = Array.Empty<object>(), messages = Array.Empty<string>() });
            var doc = new BudgetDocRef(kind, i.Id ?? 0);
            var before = await BudgetControlService.CommitmentsAsync(conn, null, companyId);
            List<BudgetSpend> after;
            DateTime date;
            if (i.Lines is null && i.Account is null)
            {
                // Chứng từ đã lưu: theo số liệu đã lưu.
                if (i.Id is null) throw new ErpException("Chưa có dòng nào để kiểm tra ngân sách.");
                date = (await BudgetControlService.DocInfoAsync(conn, null, companyId, doc))?.Date ?? throw new ErpException("Không tìm thấy chứng từ.", 404);
                after = before;
            }
            else
            {
                date = (i.Date ?? throw new ErpException("Chưa nhập ngày chứng từ.")).Date;
                var (candidate, pending) = await CandidateAsync(conn, companyId, kind, doc, date, i);
                after = await BudgetControlService.CommitmentsAsync(conn, null, companyId, doc, pending);
                after.AddRange(candidate);
            }
            var rows = await BudgetControlService.EvaluateAsync(conn, null, companyId, settings, before, after, doc, date.Year, date.Month);
            return Results.Ok(new
            {
                mode = settings.Mode, period = settings.Period, warn_percent = settings.WarnPercent, can_override = canOverride,
                rows = rows.Select(r => new
                {
                    budget_line_id = r.Line.Id, label = r.Line.Label, line = BudgetControl.Describe(r.Line), account = r.Line.Account, job_code = r.Line.JobCode,
                    expense_item_code = r.Line.ExpenseItemCode, stat_code = r.Line.StatCode, year = r.Line.Year, from_month = r.FromMonth, to_month = r.ToMonth,
                    budget = r.Budget, actual = r.Actual, committed = r.Committed, this_doc = r.ThisDoc, before = r.Before, after = r.After,
                    available = r.Available, over = r.Over, status = r.Status, blocks = r.Blocks,
                }),
                messages = rows.Where(r => r.Status != "ok").Select(BudgetControl.Message),
            });
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        // Cam kết còn mở thuộc một dòng ngân sách trong khoảng tháng (xem chi tiết từ so sánh ngân sách – thực hiện).
        g.MapGet("/commitments", async (HttpContext ctx, Db db, int budgetLineId, int? fromMonth, int? toMonth) =>
        {
            var companyId = ctx.CompanyId();
            var (m1, m2) = (fromMonth ?? 1, toMonth ?? 12);
            if (m1 is < 1 or > 12 || m2 is < 1 or > 12 || m2 < m1) throw new ErpException("Khoảng tháng không hợp lệ.");
            await using var conn = await db.OpenAsync();
            var budgetId = await conn.ExecuteScalarAsync<int?>("""
                select b.id from budget_lines l join budgets b on b.id = l.budget_id where l.id = @budgetLineId and b.company_id = @companyId
                """, new { budgetLineId, companyId }) ?? throw new ErpException("Không tìm thấy dòng ngân sách.", 404);
            var line = (await BudgetControlService.LinesAsync(conn, null, companyId, 0, budgetId)).FirstOrDefault(l => l.Id == budgetLineId);
            if (line is null) return Results.Ok(Array.Empty<object>());   // dòng doanh thu / thu nhập: không có cam kết chi
            var (items, stats) = await BudgetControlService.TreesAsync(conn, null, companyId);
            var list = (await BudgetControlService.CommitmentsAsync(conn, null, companyId))
                .Where(s => s.Month >= m1 && s.Month <= m2 && BudgetControl.Matches(line, s, items, stats)).ToList();
            var jobs = await CodesAsync(conn, "jobs", companyId);
            var eis = await CodesAsync(conn, "expense_items", companyId);
            var scs = await CodesAsync(conn, "stat_codes", companyId);
            return Results.Ok(list.GroupBy(s => (s.Doc!, s.DocNo, s.Account, s.JobId, s.ExpenseItemId, s.StatCodeId, s.Month))
                .OrderBy(x => x.Key.Month).ThenBy(x => x.Key.DocNo)
                .Select(x => new
                {
                    doc_kind = x.Key.Item1.Kind, doc_id = x.Key.Item1.Id, doc_no = x.Key.DocNo, month = x.Key.Month, account = x.Key.Account,
                    job_code = x.Key.JobId is int j ? jobs.GetValueOrDefault(j) : null,
                    expense_item_code = x.Key.ExpenseItemId is int e ? eis.GetValueOrDefault(e) : null,
                    stat_code = x.Key.StatCodeId is int c ? scs.GetValueOrDefault(c) : null,
                    amount = x.Sum(s => s.Amount),
                }));
        }).RequirePerm(Perm.ReportView);

        g.MapGet("/overrides", async (HttpContext ctx, Db db, DateTime? from, DateTime? to) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select o.id, o.doc_kind, o.order_id, o.cash_request_id, o.doc_no, o.reason, o.details, o.created_at, u.username, u.full_name
                from budget_overrides o left join users u on u.id = o.user_id
                where o.company_id = @companyId
                  and o.created_at >= coalesce(@from::date, date '1900-01-01') and o.created_at < coalesce(@to::date, date '2999-12-30') + 1
                order by o.created_at desc limit 2000
                """, new { companyId = ctx.CompanyId(), from = from?.Date, to = to?.Date }));
        }).RequirePerm(Perm.ReportView);
    }

    private static async Task<Dictionary<int, string>> CodesAsync(System.Data.IDbConnection conn, string table, int companyId)
        => (await conn.QueryAsync<(int Id, string Code)>($"select id, code from {table} where company_id = @companyId", new { companyId }))
            .ToDictionary(x => x.Id, x => x.Code);

    /// <summary>Cam kết của chứng từ đang soạn (đánh dấu Doc = doc) và số lượng đặt theo dòng đề nghị mua (đơn mua theo đề nghị).</summary>
    private static async Task<(List<BudgetSpend> Candidate, Dictionary<long, decimal> Pending)> CandidateAsync(System.Data.IDbConnection conn, int companyId,
        string kind, BudgetDocRef doc, DateTime date, BudgetCheckInput i)
    {
        var list = new List<BudgetSpend>();
        var pending = new Dictionary<long, decimal>();
        if (kind == "CR")
        {
            if (string.IsNullOrWhiteSpace(i.Account) || i.Amount is not decimal amt || amt <= 0) return (list, pending);
            list.Add(new BudgetSpend(i.Account.Trim(), i.JobId, i.ExpenseItemId, i.StatCodeId, date.Year, date.Month, decimal.Round(amt, 0), doc));
            return (list, pending);
        }
        var lines = i.Lines ?? [];
        if (lines.Count > 2000) throw new ErpException("Tối đa 2.000 dòng.");
        var rate = kind == "PR" ? 1m : i.ExchangeRate ?? 1m;
        if (rate <= 0) throw new ErpException("Chưa nhập tỷ giá.");
        var ids = lines.Select(l => l.ItemId).Distinct().ToArray();
        var items = (await conn.QueryAsync<(int Id, string Type, string? Inv, string? Exp)>(
            "select id, item_type, inventory_account, expense_account from items where company_id = @companyId and id = any(@ids)", new { companyId, ids }))
            .ToDictionary(x => x.Id);
        foreach (var l in lines)
        {
            if (!items.TryGetValue(l.ItemId, out var it) || l.Quantity <= 0) continue;
            if (kind == "PO" && l.RequestLineId is long rl) pending[rl] = pending.GetValueOrDefault(rl) + l.Quantity;
            var rest = l.Quantity - Math.Max(0, l.DoneQty);
            if (rest <= 0) continue;
            var amount = decimal.Round(l.Net * rate * Math.Min(rest, l.Quantity) / l.Quantity, 0, MidpointRounding.AwayFromZero);
            if (amount == 0) continue;
            list.Add(new BudgetSpend(BudgetControl.PurchaseAccount(it.Type, it.Inv, it.Exp), l.JobId, l.ExpenseItemId, l.StatCodeId, date.Year, date.Month,
                amount, doc));
        }
        return (list, pending);
    }
}
