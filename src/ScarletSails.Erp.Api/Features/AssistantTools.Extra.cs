using Dapper;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Công cụ tra cứu bổ sung cho trợ lý AI: tuổi nợ, tiền, lương, dự án, khách hàng, tồn kho, hạn thuế, chứng từ bất thường. Đều chỉ đọc.</summary>
public static partial class AssistantTools
{
    public static IReadOnlyList<AiTool> All => AllTools.Value;
    private static readonly Lazy<IReadOnlyList<AiTool>> AllTools = new(() => [.. Core, .. Extra(), .. CrmTools(), KnowledgeTool]);

    /// <summary>Người hỏi của lượt gọi công cụ hiện tại (đặt trong RunAsync).</summary>
    private static readonly AsyncLocal<ToolCaller?> CallerSlot = new();
    public static ToolCaller? Caller => CallerSlot.Value;

    /// <summary>
    /// Quyền cần để mô hình được dùng công cụ (185) — giống quyền của màn hình cùng số liệu: danh mục TK (cat.view), chứng từ (voucher.view),
    /// CRM (crm.view), còn lại là báo cáo (report.view). Người không có quyền: công cụ không gửi cho mô hình và bị chặn nếu vẫn gọi.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> ToolPerms = new Dictionary<string, string>
    {
        ["find_accounts"] = Perm.CatView,
        ["account_summary"] = Perm.ReportView,
        ["monthly_movement"] = Perm.ReportView,
        ["income_statement"] = Perm.ReportView,
        ["partner_balances"] = Perm.ReportView,
        ["sales_breakdown"] = Perm.ReportView,
        ["stock_on_hand"] = Perm.ReportView,
        ["find_vouchers"] = Perm.VoucherView,
        ["project_profit"] = Perm.ReportView,
        ["debt_aging"] = Perm.ReportView,
        ["cash_position"] = Perm.ReportView,
        ["payroll_summary"] = ReportGate.ReportPermPrefix + "payroll/summary",   // 195: lương là báo cáo bảo mật — theo quyền báo cáo "Tổng hợp tiền lương"
        ["project_status"] = Perm.ReportView,
        ["customer_segments"] = Perm.CrmView,
        ["inventory_alerts"] = Perm.ReportView,
        ["tax_deadlines"] = Perm.ReportView,
        ["voucher_anomalies"] = Perm.ReportView,
        ["crm_pipeline"] = Perm.CrmView,        // 233: công cụ CRM — theo phạm vi xem CRM của người hỏi (227)
        ["crm_forecast"] = Perm.CrmView,
        ["crm_targets"] = Perm.CrmView,
        ["crm_customer_overview"] = Perm.CrmView,
        ["crm_service_queue"] = Perm.CrmView,
        ["knowledge_search"] = Perm.AiUse,   // 186: tài liệu quản trị đưa vào kho kiến thức — ai dùng trợ lý cũng tra được
    };

    /// <summary>Quyền của công cụ; công cụ chưa khai báo quyền coi như cần quản trị hệ thống (không lộ do quên khai).</summary>
    public static string PermOf(string tool) => ToolPerms.TryGetValue(tool, out var p) ? p : Perm.SysAdmin;

    private static readonly string[] BucketNames = ["trong hạn", "quá hạn 1–30 ngày", "31–60 ngày", "61–90 ngày", "91–180 ngày", "trên 180 ngày"];

    private static IEnumerable<AiTool> Extra() =>
    [
        new("debt_aging",
            "Tuổi nợ phải thu khách hàng (131) hoặc phải trả nhà cung cấp (331) tại một ngày: tổng theo nhóm quá hạn và các đối tượng quá hạn nhiều nhất.",
            new() { ["account"] = E("TK công nợ.", "131", "331"), ["as_of"] = S("Tại ngày, yyyy-MM-dd (mặc định hôm nay)."), ["top"] = I("Số đối tượng tối đa 1–30 (mặc định 10).") },
            ["account"],
            async (c, co, a) =>
            {
                var acc = a.Choice("account", "131", "131", "331");
                var asOf = a.Date("as_of", DateTime.Today);
                var top = a.Int("top", 10, 1, 30);
                var r = await DebtEndpoints.AgingAsync(c, co, acc, asOf, null);
                var buckets = Enumerable.Range(0, BucketNames.Length).Select(i => new { bucket = BucketNames[i], amount = r.Partners.Sum(p => p.ByBucket[i]) });
                return new
                {
                    account = acc, as_of = asOf, total_balance = r.Partners.Sum(p => p.Balance), advances = r.Partners.Sum(p => p.Advance), buckets,
                    overdue_total = r.Partners.Sum(p => p.ByBucket.Skip(1).Sum()),
                    top_overdue = r.Partners.Where(p => p.ByBucket.Skip(1).Sum() > 0).OrderByDescending(p => p.ByBucket.Skip(1).Sum()).Take(top)
                        .Select(p => new { code = p.PartnerCode, name = p.PartnerName, balance = p.Balance, overdue = p.ByBucket.Skip(1).Sum(), max_days_overdue = p.MaxDaysOverdue }),
                };
            }),

        new("cash_position",
            "Số dư tiền mặt (111x), tiền gửi ngân hàng (112x), tiền đang chuyển (113x) tại một ngày, theo từng tài khoản.",
            new() { ["as_of"] = S("Tại ngày, yyyy-MM-dd (mặc định hôm nay).") }, [],
            async (c, co, a) =>
            {
                var asOf = a.Date("as_of", DateTime.Today);
                var rows = (await c.QueryAsync<(string Account, string? Name, decimal Balance)>("""
                    with b as (
                        select account, debit - credit v from opening_balances where company_id = @co and account ~ '^11[123]'
                        union all
                        select account, debit - credit from ledger_entries where company_id = @co and account ~ '^11[123]' and posting_date <= @asOf
                    )
                    select b.account, ac.name, sum(b.v) from b left join accounts ac on ac.company_id = @co and ac.code = b.account
                    group by b.account, ac.name having sum(b.v) <> 0 order by b.account
                    """, new { co, asOf })).ToList();
                return new
                {
                    as_of = asOf, cash = rows.Where(r => r.Account.StartsWith("111")).Sum(r => r.Balance),
                    bank = rows.Where(r => r.Account.StartsWith("112")).Sum(r => r.Balance), in_transit = rows.Where(r => r.Account.StartsWith("113")).Sum(r => r.Balance),
                    accounts = rows.Select(r => new { account = r.Account, name = r.Name, balance = r.Balance }),
                };
            }),

        new("payroll_summary",
            "Tiền lương đã hạch toán theo tháng trong năm: số người, tổng thu nhập, bảo hiểm doanh nghiệp đóng, tổng chi phí, thực lĩnh, thuế TNCN, lương còn phải trả.",
            new() { ["year"] = I("Năm (mặc định năm nay).") }, [],
            async (c, co, a) =>
            {
                var year = a.Int("year", DateTime.Today.Year, 2000, 2100);
                var rows = await c.QueryAsync("""
                    select b.month, sum(l.headcount) as headcount, sum(l.gross) as gross, sum(l.co_si + l.co_hi + l.co_ui + l.co_union) as employer_contributions,
                           sum(l.gross + l.co_si + l.co_hi + l.co_ui + l.co_union) as total_cost, sum(l.net) as net, sum(l.pit) as pit,
                           sum(l.net) - coalesce((select sum(p.amount) from payroll_payments p join vouchers v on v.id = p.voucher_id and v.status = 'posted'
                                                   where p.company_id = b.company_id and p.year = b.year and p.month = b.month and p.kind = 'salary'), 0) as salary_unpaid
                    from payroll_batches b join payroll_batch_lines l on l.batch_id = b.id
                    where b.company_id = @co and b.year = @year group by b.company_id, b.year, b.month order by b.month
                    """, new { co, year });
                return new { year, months = rows };
            }),

        new("project_status",
            "Tình hình dự án / vụ việc luỹ kế: giá trị hợp đồng, doanh thu, chi phí, dự toán chi phí, dở dang, ngày kết thúc.",
            new() { ["status"] = E("Lọc trạng thái (mặc định đang thực hiện).", "planned", "active", "done", "cancelled", "all"),
                    ["query"] = S("Lọc theo mã / tên dự án (tuỳ chọn).") }, [],
            async (c, co, a) =>
            {
                var status = a.Choice("status", "active", "planned", "active", "done", "cancelled", "all");
                var q = a.Str("query", 100);
                return await c.QueryAsync("""
                    select j.code, j.name, j.status, j.contract_value, j.end_date::timestamp as end_date,
                           coalesce((select sum(credit - debit) from ledger_entries e where e.job_id = j.id and e.account ~ '^(511|515|711)' and e.voucher_type <> 'KC'), 0) as revenue,
                           coalesce((select sum(debit - credit) from ledger_entries e where e.job_id = j.id and e.account ~ '^(63|64|811)' and e.voucher_type <> 'KC'), 0) as cost_in_pl,
                           coalesce((select sum(debit - credit) from ledger_entries e where e.job_id = j.id and e.account ~ '^(154|62)'), 0) as work_in_progress,
                           coalesce((select sum(amount) from job_estimates x where x.job_id = j.id), 0) as cost_estimate
                    from jobs j where j.company_id = @co and (@status = 'all' or j.status = @status)
                      and (@q::text is null or j.code ilike '%' || @q || '%' or j.name ilike '%' || @q || '%')
                    order by j.code limit 50
                    """, new { co, status, q });
            }),

        new("customer_segments",
            "Phân hạng khách hàng theo hành vi mua 12 tháng: vip, loyal (mua thường xuyên), new, regular, at_risk (91–180 ngày chưa mua), lost (trên 180 ngày), none (chưa mua). " +
            "Trả số khách mỗi hạng và danh sách khách của một hạng.",
            new() { ["segment"] = E("Hạng cần liệt kê (tuỳ chọn).", "vip", "loyal", "new", "regular", "at_risk", "lost", "none"), ["top"] = I("Số khách tối đa 1–50 (mặc định 15).") }, [],
            async (c, co, a) =>
            {
                var seg = a.Str("segment", 20);
                var top = a.Int("top", 15, 1, 50);
                var rows = await CrmExtraEndpoints.SegmentsAsync(c, co, DateTime.Today, 12);
                return new
                {
                    counts = rows.GroupBy(r => r.Segment).Select(g => new { segment = g.Key, customers = g.Count(), revenue_12m = g.Sum(r => r.Revenue) }),
                    customers = rows.Where(r => seg is null || r.Segment == seg).Take(top)
                        .Select(r => new { r.Code, r.Name, r.Segment, r.LastDate, r.RecencyDays, r.Orders, r.Revenue, r.Receivable }),
                };
            }),

        new("inventory_alerts",
            "Cảnh báo tồn kho: mặt hàng dưới tồn tối thiểu và hàng chậm luân chuyển (còn tồn mà không xuất từ N ngày), sắp theo giá trị.",
            new() { ["idle_days"] = I("Số ngày không xuất để coi là chậm luân chuyển (mặc định 90)."), ["top"] = I("Số dòng mỗi loại 1–30 (mặc định 10).") }, [],
            async (c, co, a) =>
            {
                var idle = a.Int("idle_days", 90, 1, 3650);
                var top = a.Int("top", 10, 1, 30);
                const string Stock = """
                    with s as (
                        select item_id, sum(q) as q, sum(v) as v from (
                            select item_id, quantity as q, value as v from item_openings where company_id = @co
                            union all select item_id, qty_in - qty_out, value_in - value_out from stock_entries where company_id = @co and posting_date <= current_date
                        ) x group by item_id
                    )
                    """;
                var below = await c.QueryAsync($"""
                    {Stock}
                    select i.code, i.name, i.unit, coalesce(s.q, 0) as on_hand, item_min_stock(i.id, null) as min_stock from items i left join s on s.item_id = i.id
                    where i.company_id = @co and i.is_active and i.item_type <> 'service' and item_min_stock(i.id, null) > 0 and coalesce(s.q, 0) < item_min_stock(i.id, null)
                    order by item_min_stock(i.id, null) - coalesce(s.q, 0) desc limit @top
                    """, new { co, top });
                var slow = await c.QueryAsync($"""
                    {Stock}, mv as (select item_id, max(posting_date) filter (where qty_out > 0) as last_out from stock_entries
                                    where company_id = @co and voucher_type <> 'CK' group by item_id)
                    select i.code, i.name, i.unit, s.q as quantity, s.v as value, mv.last_out::timestamp as last_out,
                           current_date - coalesce(mv.last_out, co.start_date) as idle_days
                    from s join items i on i.id = s.item_id join companies co on co.id = i.company_id left join mv on mv.item_id = s.item_id
                    where s.q > 0 and current_date - coalesce(mv.last_out, co.start_date) >= @idle order by s.v desc limit @top
                    """, new { co, top, idle });
                return new { below_min_stock = below, slow_moving = slow, idle_days = idle };
            }),

        new("tax_deadlines",
            "Các hạn nộp thuế sắp tới (tờ khai GTGT, TNCN, tạm nộp TNDN, quyết toán năm, lệ phí môn bài) tính từ hôm nay.",
            new() { ["period"] = E("Kỳ kê khai GTGT (mặc định theo Tuỳ chọn đơn vị).", "M", "Q"), ["count"] = I("Số hạn tối đa 1–12 (mặc định 5).") }, [],
            async (c, co, a) =>
            {
                var s = await SystemExtraEndpoints.SettingsAsync(c, co);
                var quarterly = a.Choice("period", s.VatPeriod, "M", "Q") == "Q";
                var n = a.Int("count", 5, 1, 12);
                var today = DateTime.Today;
                var monthly = await TaxExtraEndpoints.MonthlyReturnsAsync(c, co);
                var items = Enumerable.Range(today.Year - 1, 3).SelectMany(y => TaxExtraEndpoints.Calendar(y, quarterly, s.Holidays, monthly))
                    .Where(x => x.Due >= today).OrderBy(x => x.Due).Take(n)
                    .Select(x => new { due_date = x.Due, title = x.Title, days_left = (x.Due - today).Days });
                return new { today, vat_period = quarterly ? "quý" : "tháng", deadlines = items, note = "Hạn rơi thứ Bảy, Chủ nhật, ngày lễ của đơn vị lùi sang ngày làm việc kế tiếp." };
            }),

        new("voucher_anomalies",
            "Soát xét chứng từ bất thường trong kỳ: trùng số hoá đơn mua / bán, quỹ tiền mặt âm, bán dưới giá vốn, hoá đơn mua thiếu số hoá đơn / mã số thuế, " +
            "chứng từ nháp tồn lâu, chi tiền mặt lớn (ngưỡng theo Tuỳ chọn đơn vị).",
            new() { ["from"] = From, ["to"] = To, ["top"] = I("Số dòng chi tiết tối đa 1–50 (mặc định 20).") }, ["from", "to"],
            async (c, co, a) =>
            {
                var (from, to) = a.Range();
                var top = a.Int("top", 20, 1, 50);
                var rows = await AnomalyEndpoints.FindAsync(c, co, from, to);
                return new
                {
                    from, to,
                    summary = AnomalyEndpoints.Rules.Select(r => new { rule = r.Value.Name, severity = r.Value.Severity, count = rows.Count(x => x.Rule == r.Key) }).Where(x => x.count > 0),
                    items = rows.OrderBy(r => r.Severity switch { "high" => 0, "medium" => 1, _ => 2 }).Take(top)
                        .Select(r => new { r.RuleName, r.Severity, r.VoucherNo, r.VoucherDate, r.PartnerName, r.Amount, r.Detail }),
                };
            }),
    ];
}
