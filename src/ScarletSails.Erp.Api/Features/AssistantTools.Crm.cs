using System.Text.Json;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Công cụ CRM cho trợ lý AI (233): phễu cơ hội, dự báo, chỉ tiêu, hồ sơ khách 360°, hàng đợi chăm sóc (phiếu yêu cầu + việc đến hạn). Chỉ đọc;
/// áp phạm vi xem CRM của người hỏi (227) và quyền xem chứng từ / báo cáo như màn hình tương ứng; không trả email / số điện thoại.
/// </summary>
public static partial class AssistantTools
{
    /// <summary>Phạm vi xem CRM của người hỏi; không có người hỏi (chạy nội bộ) → không giới hạn.</summary>
    private static async Task<(int[]? Vis, int Me)> CrmVisAsync(NpgsqlConnection c, int co)
        => Caller is { } u ? (await CrmScope.VisibleAsync(c, co, u.UserId, u.Can(Perm.CrmAll)), u.UserId) : (null, 0);

    private static bool CallerCan(string perm) => Caller?.Can(perm) ?? true;

    private static IEnumerable<AiTool> CrmTools() =>
    [
        new("crm_pipeline",
            "Phễu cơ hội bán hàng đang mở (trong phạm vi xem CRM của người hỏi): theo quy trình / giai đoạn — số cơ hội, giá trị, giá trị có trọng số (× xác suất), "
            + "số quá ngày chốt dự kiến, số đứng yên quá hạn giai đoạn; các cơ hội lớn nhất; kết quả thắng / thua 90 ngày qua.",
            new() { ["top"] = I("Số cơ hội lớn nhất liệt kê 1–30 (mặc định 10).") }, [],
            async (c, co, a) =>
            {
                var top = a.Int("top", 10, 1, 30);
                var (vis, me) = await CrmVisAsync(c, co);
                var p = new { co, companyId = co, vis, me, top, today = CrmCareService.Today() };
                var stages = await c.QueryAsync($"""
                    select coalesce(pl.name, '(Không quy trình)') as pipeline, coalesce(s.name, o.stage) as stage, count(*)::int as count,
                           coalesce(sum(o.expected_value), 0) as value, coalesce(sum(round(o.expected_value * o.probability / 100, 0)), 0) as weighted,
                           count(*) filter (where o.expected_close < @today::date)::int as overdue_close,
                           count(*) filter (where s.stale_days is not null and coalesce(o.stage_changed_at, o.created_at) < now() - make_interval(days => s.stale_days))::int as stale
                    from crm_opportunities o left join crm_pipelines pl on pl.id = o.pipeline_id left join crm_stages s on s.pipeline_id = o.pipeline_id and s.code = o.stage
                    where o.company_id = @co and o.stage not in ('won', 'lost') and {CrmScope.Opp}
                    group by pl.name, s.name, o.stage, s.sort order by pl.name, s.sort nulls last
                    """, p);
                var biggest = await c.QueryAsync($"""
                    select o.code, o.name, coalesce(pt.name, o.company_name) as customer, coalesce(s.name, o.stage) as stage, o.expected_value as value, o.probability,
                           o.expected_close, coalesce(u.full_name, '(Chưa giao)') as owner, (current_date - coalesce(o.stage_changed_at, o.created_at)::date) as days_in_stage
                    from crm_opportunities o left join crm_stages s on s.pipeline_id = o.pipeline_id and s.code = o.stage left join partners pt on pt.id = o.partner_id
                    left join users u on u.id = o.owner_id
                    where o.company_id = @co and o.stage not in ('won', 'lost') and {CrmScope.Opp}
                    order by round(o.expected_value * o.probability / 100, 0) desc, o.expected_value desc limit @top
                    """, p);
                var closed = await c.QuerySingleAsync($"""
                    select count(*) filter (where o.stage = 'won')::int as won, count(*) filter (where o.stage = 'lost')::int as lost,
                           coalesce(sum(o.expected_value) filter (where o.stage = 'won'), 0) as won_value
                    from crm_opportunities o where o.company_id = @co and o.stage in ('won', 'lost') and o.closed_at >= now() - interval '90 days' and {CrmScope.Opp}
                    """, p);
                int won = closed.won, lost = closed.lost;
                return new
                {
                    scope = vis is null ? "toàn đơn vị" : "cơ hội của người hỏi và người họ quản lý", by_stage = stages, biggest_open = biggest,
                    last_90_days = new { won, lost, closed.won_value, win_rate_percent = won + lost == 0 ? (decimal?)null : Math.Round(won * 100m / (won + lost), 1) },
                };
            }),

        new("crm_forecast",
            "Dự báo doanh số từ cơ hội đang mở theo tháng chốt dự kiến (giá trị và giá trị có trọng số), giá trị đã thắng từng tháng, cơ hội quá hạn chốt / chưa có ngày chốt, "
            + "theo người phụ trách — trong phạm vi xem CRM của người hỏi.",
            new() { ["months"] = I("Số tháng tới, kể cả tháng này 1–24 (mặc định 6).") }, [],
            async (c, co, a) =>
            {
                var (vis, me) = await CrmVisAsync(c, co);
                return await CrmTargetEndpoints.ForecastAsync(c, co, vis, me, a.Int("months", 6, 1, 24), null, CrmCareService.Today());
            }),

        new("crm_targets",
            "Chỉ tiêu doanh số đã giao trong năm và tiến độ: thực hiện, % đạt, % thời gian đã qua, kế hoạch đến nay, dự báo theo tốc độ, thực hiện + pipeline, còn thiếu. "
            + "Thước đo revenue = doanh thu thuần (HD − TL đã ghi sổ, chưa thuế); won_value = giá trị cơ hội thắng.",
            new()
            {
                ["year"] = I("Năm (mặc định năm nay)."), ["period_kind"] = E("Loại kỳ (bỏ trống = mọi kỳ).", "month", "quarter", "year"),
                ["period_no"] = I("Số kỳ: tháng 1–12, quý 1–4 (bỏ trống = mọi kỳ)."),
            }, [],
            async (c, co, a) =>
            {
                var today = CrmCareService.Today();
                var year = a.Int("year", today.Year, 2000, 2100);
                var kind = a.Str("period_kind", 10);
                if (kind is not null and not ("month" or "quarter" or "year")) throw new ToolInputException("\"period_kind\" chỉ nhận month, quarter, year.");
                int? no = a.Str("period_no", 5) is null ? null : a.Int("period_no", 1, 1, 12);
                var (vis, me) = await CrmVisAsync(c, co);
                var rows = await CrmTargetEndpoints.ListAsync(c, co, vis, me, year, kind, no, today);
                return new { year, today, targets = rows, note = rows.Count == 0 ? "Chưa giao chỉ tiêu cho kỳ này (hoặc ngoài phạm vi xem của người hỏi)." : null };
            }),

        new("crm_customer_overview",
            "Hồ sơ 360° một khách hàng: hạng khách, doanh số 12 tháng, công nợ, lần mua cuối, cơ hội / phiếu yêu cầu đang mở, chăm sóc gần nhất / sắp tới, "
            + "số người liên hệ và các sự kiện gần nhất (chứng từ, đơn hàng, cơ hội, chăm sóc, phiếu yêu cầu…). Nhập mã khách (chính xác) hoặc một phần tên.",
            new() { ["customer"] = S("Mã khách hàng hoặc một phần tên."), ["months"] = I("Số tháng xem lại 1–60 (mặc định 12)."), ["events"] = I("Số sự kiện gần nhất 1–50 (mặc định 20).") },
            ["customer"],
            async (c, co, a) =>
            {
                var q = a.Str("customer", 100) ?? throw new ToolInputException("Thiếu \"customer\" (mã hoặc tên khách hàng).");
                var found = (await c.QueryAsync<(int Id, string Code, string Name)>("""
                    select id, code, name from partners where company_id = @co and (lower(code) = lower(@q) or name ilike '%' || @q || '%')
                    order by (lower(code) = lower(@q)) desc, is_customer desc, code limit 11
                    """, new { co, q })).ToList();
                if (found.Count == 0) throw new ToolInputException($"Không tìm thấy khách hàng \"{q}\" — thử mã khách hoặc tên khác.");
                var exact = found.FirstOrDefault(f => string.Equals(f.Code, q, StringComparison.OrdinalIgnoreCase));
                if (exact.Id == 0 && found.Count > 1)
                    return new { ambiguous = true, message = "Có nhiều khách khớp — hỏi lại người dùng chọn mã.", candidates = found.Take(10).Select(f => new { code = f.Code, name = f.Name }) };
                var pid = exact.Id != 0 ? exact.Id : found[0].Id;
                var (vis, me) = await CrmVisAsync(c, co);
                var data = await Crm360Endpoints.BuildAsync(c, co, pid, a.Int("months", 12, 1, 60), vis, me, CallerCan(Perm.VoucherView), CallerCan(Perm.ReportView));
                var j = JsonSerializer.SerializeToElement(data, Json);
                var n = a.Int("events", 20, 1, 50);
                var pt = j.GetProperty("partner");
                return new
                {
                    customer = new { code = pt.GetProperty("code").GetString(), name = pt.GetProperty("name").GetString(), group = pt.GetProperty("group_name").ToString(),
                        is_active = pt.GetProperty("is_active").GetBoolean() },
                    kpi = j.GetProperty("kpi"),
                    contacts = j.GetProperty("contacts").GetArrayLength(),
                    recent_events = j.GetProperty("timeline").EnumerateArray().Take(n).Select(e => new
                    {
                        at = e.GetProperty("at").GetString(), kind = e.GetProperty("kind").GetString(), title = e.GetProperty("title").GetString(),
                        detail = e.GetProperty("detail").ToString(), amount = e.GetProperty("amount").ValueKind == JsonValueKind.Number ? e.GetProperty("amount").GetDecimal() : (decimal?)null,
                        status = e.GetProperty("status").ToString(),
                    }),
                    not_shown = j.GetProperty("hidden"),
                    months = j.GetProperty("months").GetInt32(),
                };
            }),

        new("crm_service_queue",
            "Hàng đợi chăm sóc khách: phiếu yêu cầu / khiếu nại đang mở theo mức ưu tiên và hạn xử lý (SLA: quá hạn phản hồi / giải quyết), các phiếu gấp nhất; "
            + "việc chăm sóc quá hạn và đến hạn trong N ngày tới — trong phạm vi xem CRM của người hỏi.",
            new() { ["days"] = I("Số ngày tới xét việc đến hạn 1–30 (mặc định 7)."), ["top"] = I("Số dòng liệt kê mỗi loại 1–30 (mặc định 10).") }, [],
            async (c, co, a) =>
            {
                var days = a.Int("days", 7, 1, 30);
                var top = a.Int("top", 10, 1, 30);
                var (vis, me) = await CrmVisAsync(c, co);
                var p = new { co, companyId = co, vis, me, days, top };
                var byPriority = await c.QueryAsync($"""
                    select c.priority, count(*)::int as open,
                           count(*) filter (where c.first_responded_at is null and now() > c.first_response_due)::int as response_breached,
                           count(*) filter (where now() > c.resolve_due)::int as resolve_breached
                    from crm_cases c where c.company_id = @co and c.status in ('new', 'in_progress', 'waiting_customer') and {CrmScope.Case}
                    group by c.priority order by array_position(array['urgent', 'high', 'normal', 'low'], c.priority::text)
                    """, p);
                var urgent = await c.QueryAsync($"""
                    select c.code, c.subject, coalesce(pt.name, c.requester_name) as customer, c.priority, c.status, c.resolve_due,
                           (now() > c.resolve_due) as resolve_breached, coalesce(u.full_name, '(Chưa giao)') as owner
                    from crm_cases c left join partners pt on pt.id = c.partner_id left join users u on u.id = c.owner_id
                    where c.company_id = @co and c.status in ('new', 'in_progress', 'waiting_customer') and {CrmScope.Case}
                    order by c.resolve_due limit @top
                    """, p);
                var acts = await c.QuerySingleAsync($"""
                    select count(*) filter (where a.due_at < now())::int as overdue, count(*) filter (where a.due_at >= now() and a.due_at < now() + make_interval(days => @days))::int as upcoming
                    from crm_activities a where a.company_id = @co and not a.done and a.due_at is not null and {CrmScope.Activity}
                    """, p);
                var list = await c.QueryAsync($"""
                    select a.due_at, a.kind, a.subject, coalesce(pt.name, o.company_name, l.company_name) as customer, coalesce(u.full_name, '') as assignee, (a.due_at < now()) as overdue
                    from crm_activities a left join crm_opportunities o on o.id = a.opportunity_id left join crm_leads l on l.id = a.lead_id
                    left join partners pt on pt.id = coalesce(a.partner_id, o.partner_id) left join users u on u.id = a.user_id
                    where a.company_id = @co and not a.done and a.due_at is not null and a.due_at < now() + make_interval(days => @days) and {CrmScope.Activity}
                    order by a.due_at limit @top
                    """, p);
                return new { cases_by_priority = byPriority, most_urgent_cases = urgent, activities = new { acts.overdue, acts.upcoming, within_days = days, next = list } };
            }),
    ];
}
