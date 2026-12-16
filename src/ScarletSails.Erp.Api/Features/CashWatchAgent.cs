using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Agent Dòng tiền: báo trước ngày thiếu tiền kèm khoản chi lớn và nguồn bù; đề xuất khoản nhà cung cấp nên trả trước sau khi dành tiền cho lương, thuế, nợ vay; nhắc nợ vay đến hạn.
/// Số liệu từ <see cref="CashForecastEndpoints.LoadAsync"/>, cách tính thận trọng ở <see cref="CashWatchRules"/>. Chỉ dùng quy tắc; không chuyển tiền, không lập chứng từ.
/// </summary>
public sealed class CashWatchAgent(Db db) : IAgent
{
    public string Code => AgentRules.CashWatch;
    private sealed record Group(string Title, IEnumerable<AgentDoc> Docs);

    public void CheckConfig(AgentSetting s)
    {
        CashWatchRules.Config c;
        try { c = s.ConfigAs<CashWatchRules.Config>(); }
        catch (JsonException) { throw new ErpException("Cấu hình agent không hợp lệ."); }
        if (c.MinBalance < 0) throw new ErpException("Tồn quỹ tối thiểu không được âm.");
        if (c.Days is < 7 or > 120) throw new ErpException("Xem trước từ 7 đến 120 ngày.");
        if (c.PayDays is < 1 or > 30 || c.PayDays > c.Days) throw new ErpException("Kế hoạch trả nợ từ 1 đến 30 ngày, không dài hơn số ngày xem trước.");
    }

    public async Task<AgentOutcome> RunAsync(AgentContext c)
    {
        var cfg = c.Setting.ConfigAs<CashWatchRules.Config>();
        var today = TodoDigest.VnNow(DateTime.UtcNow).Date;
        var (end, payEnd) = (today.AddDays(cfg.Days - 1), today.AddDays(cfg.PayDays));
        await using var conn = await db.OpenAsync(c.Ct);
        var (opening, raw, warnings) = await CashForecastEndpoints.LoadAsync(conn, c.CompanyId, today, end);
        var promises = (await conn.QueryAsync<(int Partner, DateTime Date, decimal Amount)>($"select p.partner_id, p.promised_date::timestamp, greatest(p.amount - {DebtCollectAgent.PromiseReceived}, 0) from debt_promises p where p.company_id = @CompanyId and p.status = 'open'", new { c.CompanyId, today }))
            .ToDictionary(x => x.Partner, x => (x.Date, x.Amount));
        var (flows, stuck) = CashWatchRules.Expected(raw, today, await DebtCollectAgent.UsualLateAsync(conn, c.CompanyId, "131", today), promises);
        var items = new List<(AgentItem Item, decimal Count)>();

        var (shortDay, lowDate, low) = CashWatchRules.Scan(opening, flows, today, cfg.Days, cfg.MinBalance);
        // Quỹ âm là thiếu tiền thật; còn dương mà dưới mức muốn giữ thì nói đúng như vậy.
        var what = low < 0 ? $"Dự kiến thiếu {Vnd(-low)}" : $"Tồn quỹ dự kiến thấp hơn mức muốn giữ {Vnd(cfg.MinBalance - low)}";
        if (shortDay is { } day)
        {
            var need = cfg.MinBalance - low;
            var outs = flows.Where(i => !CashForecast.IsInflow(i.Kind) && i.Date <= lowDate).OrderByDescending(i => i.Amount).ToList();
            bool Supplier(CashItem i) => i.Kind is "ap" or "po";
            var deposit = await conn.ExecuteScalarAsync<decimal>("""
                select coalesce((select sum(debit - credit) from opening_balances where company_id = @CompanyId and account like '1281%'), 0)
                     + coalesce((select sum(debit - credit) from ledger_entries where company_id = @CompanyId and account like '1281%' and posting_date <= @today::date), 0)
                """, new { c.CompanyId, today });
            var level = low < 0 && day <= today.AddDays(7) ? "high" : "warn";
            items.Add((new("cash", $"short:{day:yyyy-MM}", level, $"{what}, từ ngày {D(day)}",
                $"Tồn quỹ hôm nay {Vnd(opening)}, thấp nhất {Vnd(low)} vào ngày {D(lowDate)}" + (cfg.MinBalance > 0 ? $", mức muốn giữ {Vnd(cfg.MinBalance)}" : "") + "."
                    + (stuck.Count > 0 ? $" Chưa tính {Vnd(stuck.Sum(i => i.Amount))} nợ quá hạn mà khách chưa hẹn trả." : "")
                    + (deposit > 0 ? $" Đang có {Vnd(deposit)} tiền gửi có kỳ hạn (TK 1281)." : ""),
                need, "cash/forecast", new
                {
                    groups = new[]
                    {
                        new Group("Khoản chi phải đúng hạn", outs.Where(i => !Supplier(i)).Take(8).Select(Doc)),
                        new Group("Trả nhà cung cấp: có thể xin giãn", outs.Where(Supplier).Take(8).Select(Doc)),
                        new Group("Nợ quá hạn cần đòi", stuck.GroupBy(i => i.PartnerName).OrderByDescending(g => g.Sum(i => i.Amount)).Take(8).Select(g => new AgentDoc(null, null, null, null, $"{g.Key}: {g.Count()} khoản quá hạn", g.Sum(i => i.Amount)))),
                    },
                }), Weight(level, need)));
        }

        // Dành tiền cho mọi khoản chi khác trong cả khoảng xem trước, rồi mới xét trả nhà cung cấp.
        var due = raw.Where(i => i.Kind == "ap" && i.Date <= payEnd).ToList();
        if (due.Count > 0)
        {
            var plan = CashWatchRules.PayPlan(opening, flows.Where(i => i.Kind is not ("ap" or "po")), due, today, cfg.Days, cfg.MinBalance);
            var (pay, wait) = (plan.Where(x => x.Pay).Select(x => x.Doc).ToList(), plan.Where(x => !x.Pay).Select(x => x.Doc).ToList());
            var late = due.Count(i => i.Date < today);
            items.Add((new("cash", $"pay:{today.AddDays(-((int)today.DayOfWeek + 6) % 7):yyyy-MM-dd}", wait.Count > 0 || late > 0 ? "warn" : "info",
                $"Trả nhà cung cấp trong {cfg.PayDays} ngày tới: {due.Count} khoản, {Vnd(due.Sum(i => i.Amount))}",
                (wait.Count == 0 ? $"Đủ tiền trả hết đúng hạn, sau khi đã dành tiền cho lương, thuế, nợ vay và khoản định kỳ trong {cfg.Days} ngày."
                    : $"Sau khi dành tiền cho lương, thuế, nợ vay và khoản định kỳ trong {cfg.Days} ngày, trả được {Vnd(pay.Sum(i => i.Amount))}; còn thiếu {Vnd(wait.Sum(i => i.Amount))}.") + (late > 0 ? $" Có {late} khoản đã quá hạn." : ""),
                due.Sum(i => i.Amount), "ap/payment-proposal", new { groups = new[] { new Group("Nên trả trước (hạn sớm trước)", pay.Take(30).Select(Doc)), new Group("Chưa đủ tiền, xin giãn hoặc chờ thu", wait.Take(30).Select(Doc)) } }), due.Sum(i => i.Amount)));
        }

        foreach (var l in raw.Where(i => i.Kind == "loan" && i.Date <= payEnd))
        {
            var level = TaxReviewRules.DueLevel(l.Date, today, cfg.PayDays);
            items.Add((new("cash", $"loan:{l.PartnerCode}:{l.Date:yyyyMMdd}", level, $"Nợ vay {l.PartnerCode}: {Vnd(l.Amount)}, {TaxReviewRules.DueText(l.Date, today)}", $"{l.Doc}{(l.PartnerName is { Length: > 0 } n ? $", bên cho vay {n}" : "")}.", l.Amount, "cash/loan-schedule"), TaxReviewRules.Urgency(level)));
        }
        if (warnings.Count > 0) items.Add((new("cash", "data", "info", "Dự báo dòng tiền có thể chưa đủ hoặc tính trùng", string.Join(" ", warnings), null, "cash/forecast"), warnings.Count));

        await AgentItems.SyncAsync(conn, c.CompanyId, Code, c.RunId, "", items, "Không còn.");
        var waiting = await conn.ExecuteScalarAsync<int>("select count(*)::int from agent_items where company_id = @CompanyId and agent = @Code and status = 'open'", new { c.CompanyId, Code });
        return new(items.Count, 0, waiting, 0, shortDay is { } x ? $"{what}, từ ngày {D(x)}." : $"Đủ tiền trong {cfg.Days} ngày tới, thấp nhất {Vnd(low)} vào ngày {D(lowDate)}.");

        AgentDoc Doc(CashItem i) => new(null, null, null, null, $"{D(i.Date)}: {(i.PartnerName is { Length: > 0 } n ? n + ", " : "")}{i.Doc}", i.Amount);
    }

    /// <summary>Đã bỏ qua thì chỉ hiện lại khi gấp hơn hoặc thiếu thêm khoảng một nửa, không hiện lại vì lệch vài đồng mỗi ngày.</summary>
    private static decimal Weight(string level, decimal need) => TaxReviewRules.Urgency(level) * 1000 + (int)Math.Log((double)Math.Max(1, need), 1.5);

    private static string Vnd(decimal v) => DebtSettlementEndpoints.Vnd(v);
    private static string D(DateTime d) => d.ToString("dd'/'MM'/'yyyy");

    public Task<AgentDecision> ApproveAsync(AgentDecisionContext c) => throw new ErpException("Việc này không có thao tác duyệt — bấm Mở màn để xử lý.");
}
