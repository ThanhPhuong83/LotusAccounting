using System.Text.Json;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Agent Soát sổ, khoá kỳ: soát tháng trước (đến khi khoá sổ) và tháng này từ gần cuối tháng. Mỗi mục kiểm tra trước khoá sổ chưa đạt thành một việc kèm chứng từ gây ra và cách sửa; thêm so sánh
/// doanh thu, chi phí từng tài khoản với ba tháng trước và hoá đơn dịch vụ đều đặn mà tháng này chưa thấy. Chỉ báo cáo: không sửa số liệu, không khoá sổ. Mục nào đạt thì việc tự đóng.
/// </summary>
public sealed class CloseReviewAgent(Db db, PeriodEndService periodEnd, AgentAi ai) : IAgent
{
    public string Code => AgentRules.CloseReview;

    private sealed record Doc(long? VoucherId, string? Type, string? No, DateTime? Date, string? Text, decimal? Amount);

    public void CheckConfig(AgentSetting s)
    {
        CloseReviewRules.Config c;
        try { c = s.ConfigAs<CloseReviewRules.Config>(); }
        catch (JsonException) { throw new ErpException("Cấu hình agent không hợp lệ."); }
        if (c.CurrentFromDay is < 0 or > 31) throw new ErpException("Ngày bắt đầu soát tháng này từ 1 đến 31, 0 là không soát.");
        if (c.MinChange is < 100_000 or > 1_000_000_000_000m) throw new ErpException("Mức biến động từ 100.000 trở lên.");
        if (c.MinPercent is < 5 or > 1000) throw new ErpException("Tỷ lệ biến động từ 5% đến 1000%.");
    }

    public async Task<AgentOutcome> RunAsync(AgentContext c)
    {
        var cfg = c.Setting.ConfigAs<CloseReviewRules.Config>();
        var today = TodoDigest.VnNow(DateTime.UtcNow).Date;
        var months = new List<DateTime> { new DateTime(today.Year, today.Month, 1).AddMonths(-1) };
        if (cfg.CurrentFromDay > 0 && today.Day >= cfg.CurrentFromDay) months.Add(new DateTime(today.Year, today.Month, 1));
        string? aiNote = null;
        await using (var conn = await db.OpenAsync(c.Ct))
        {
            // Việc của các tháng không còn soát (đã sang tháng khác): đóng.
            var keep = months.Select(m => $"{m:yyyy-MM}").ToArray();
            await conn.ExecuteAsync("""
                update agent_items set status = 'done', result = 'Đã qua kỳ soát.', decided_at = now(), updated_at = now()
                where company_id = @CompanyId and agent = @Code and status = 'open' and not (split_part(item_key, ':', 1) = any(@keep))
                """, new { c.CompanyId, Code, keep });
            if (cfg.UseAi && await ai.WhyOffAsync(conn, c.CompanyId) is { } off) (cfg.UseAi, aiNote) = (false, off);
        }
        var found = 0;
        var parts = new List<string>();
        foreach (var m in months)
        {
            c.Ct.ThrowIfCancellationRequested();
            var (n, text, note) = await MonthAsync(c, cfg, m);
            found += n;
            if (text is not null) parts.Add(text);
            aiNote ??= note;
        }
        await using var end = await db.OpenAsync(c.Ct);
        var waiting = await end.ExecuteScalarAsync<int>("select count(*)::int from agent_items where company_id = @CompanyId and agent = @Code and status = 'open'", new { c.CompanyId, Code });
        return new(found, 0, waiting, 0, (parts.Count == 0 ? "Không có kỳ nào cần soát." : string.Join(" ", parts)) + (aiNote is null ? "" : $" Không dùng được AI: {aiNote}"));
    }

    private async Task<(int Found, string? Text, string? AiNote)> MonthAsync(AgentContext c, CloseReviewRules.Config cfg, DateTime from)
    {
        var to = from.AddMonths(1).AddDays(-1);
        var (tag, label) = ($"{from:yyyy-MM}", $"Tháng {from:MM'/'yyyy}");
        await using var conn = await db.OpenAsync(c.Ct);
        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from vouchers where company_id = @CompanyId and coalesce(posting_date, voucher_date) between @from::date and @to::date)", new { c.CompanyId, from, to })) return (0, null, null);
        var r = await PeriodCloseCheckEndpoints.RunAsync(db, periodEnd, c.CompanyId, from.Year, from.Month);
        if (r.Locked)
        {
            await conn.ExecuteAsync("update agent_items set status = 'done', result = 'Kỳ đã khoá sổ.', decided_at = now(), updated_at = now() where company_id = @CompanyId and agent = @Code and status = 'open' and item_key like @tag || ':%'",
                new { c.CompanyId, Code, tag });
            return (0, $"{label}: đã khoá sổ.", null);
        }
        var items = new List<(AgentItem Item, int Count)>();
        foreach (var i in r.Items.Where(i => i.Severity is "high" or "warn" || (i.Key == "anomalies" && i.Severity == "info")))
        {
            var docs = await DocsAsync(conn, c.CompanyId, i.Key, from, to);
            items.Add((new("check", $"{tag}:{i.Key}", i.Severity, $"{label}: {i.Title}", i.Detail + (CloseReviewRules.HowTo(i.Key) is { } how ? " " + how : ""), i.Amount, i.Route,
                new { count = i.Count, docs }), i.Count));
        }
        var (changes, note) = await ChangesAsync(conn, c, cfg, from, to, tag);
        if (changes.Count > 0)
            items.Add((new("change", $"{tag}:change", changes.Any(x => x.Change.Kind == "missing") ? "warn" : "info", $"{label}: {changes.Count} tài khoản biến động nhiều so với ba tháng trước",
                "So phát sinh trong tháng với bình quân ba tháng trước. Khoản thường xuyên mà tháng này chưa có thì kiểm tra đã đủ hoá đơn chưa, có phải trích trước không.", null, null,
                new { count = changes.Count, facts = changes[0].Facts, rows = changes.Select(x => new { account = x.Change.Account, name = x.Change.Name, kind = x.Change.Kind, current = x.Change.Current, average = x.Change.Average, percent = x.Change.Percent, docs = x.Docs, reason = x.Reason }) }), changes.Count));
        var bills = (await conn.QueryAsync<(string Partner, decimal Average, string Account)>("""
            with m as (
                select l.partner_id, date_trunc('month', l.posting_date) as mo, sum(l.credit) as v, min(l.contra_account) as ac
                from ledger_entries l where l.company_id = @CompanyId and l.account like '331%' and l.credit > 0 and l.contra_account ~ '^(627|641|642)' and l.partner_id is not null
                  and l.posting_date between @start::date and @to::date group by 1, 2)
            select p.name, round(avg(m.v) filter (where m.mo < @from::date), 0), min(m.ac) from m join partners p on p.id = m.partner_id
            group by p.id, p.name having count(*) filter (where m.mo < @from::date) = 3 and count(*) filter (where m.mo >= @from::date) = 0 and avg(m.v) >= @min order by 2 desc limit 30
            """, new { c.CompanyId, from, to, start = from.AddMonths(-3), min = cfg.MinChange / 50 })).ToList();
        if (bills.Count > 0)
            items.Add((new("bills", $"{tag}:bills", "warn", $"{label}: {bills.Count} nhà cung cấp dịch vụ tháng nào cũng có hoá đơn, tháng này chưa thấy",
                "Xin hoá đơn, hoặc trích trước chi phí nếu dịch vụ đã dùng trong tháng.", bills.Sum(b => b.Average), "purchase/input-invoices",
                new { count = bills.Count, docs = bills.Select(b => new Doc(null, null, null, null, $"{b.Partner} (TK {b.Account}), bình quân mỗi tháng", b.Average)) }), bills.Count));

        // Mục người dùng đã bỏ qua mà số lượng tăng lên, hoặc đã đạt rồi lại hỏng: mở lại.
        foreach (var (i, n) in items)
            await conn.ExecuteAsync("""
                update agent_items set status = 'open', decided_at = null, decided_by = null, result = null where company_id = @CompanyId and agent = @Code and item_key = @Key
                  and (status = 'done' or (status = 'dismissed' and coalesce((payload->>'count')::int, 0) < @n))
                """, new { c.CompanyId, Code, i.Key, n });
        foreach (var (i, _) in items) await AgentItems.PutAsync(conn, null, c.CompanyId, Code, c.RunId, i);
        var live = items.Select(x => x.Item.Key).ToHashSet();
        var gone = (await conn.QueryAsync<string>("select item_key from agent_items where company_id = @CompanyId and agent = @Code and status = 'open' and item_key like @tag || ':%'", new { c.CompanyId, Code, tag })).Where(k => !live.Contains(k)).ToArray();
        if (gone.Length > 0) await AgentItems.CloseAsync(conn, null, c.CompanyId, Code, gone, "Đã đạt.");
        var high = items.Count(x => x.Item.Level == "high");
        return (items.Count, $"{label}: " + (items.Count == 0 ? "đạt mọi mục, khoá sổ được." : high > 0 ? $"{high} việc phải xong trước khi khoá, {items.Count - high} việc nên xem." : $"không còn việc bắt buộc, {items.Count} việc nên xem."), note);
    }

    /// <summary>Chứng từ gây ra mục kiểm tra, nhiều nhất 10.</summary>
    private static async Task<List<Doc>> DocsAsync(NpgsqlConnection conn, int companyId, string key, DateTime from, DateTime to)
    {
        switch (key)
        {
            case "drafts":
                return (await conn.QueryAsync<Doc>("""
                    select id as "VoucherId", voucher_type as "Type", voucher_no as "No", coalesce(posting_date, voucher_date)::timestamp as "Date", description as "Text", total_amount_vnd as "Amount"
                    from vouchers where company_id = @companyId and status = 'draft' and coalesce(posting_date, voucher_date) between @from::date and @to::date order by total_amount_vnd desc nulls last, id limit 10
                    """, new { companyId, from, to })).ToList();
            case "partner-gl":
                return (await conn.QueryAsync<Doc>("""
                    select l.voucher_id as "VoucherId", l.voucher_type as "Type", l.voucher_no as "No", l.posting_date::timestamp as "Date", 'TK ' || l.account || ': ' || coalesce(l.description, '') as "Text", l.debit + l.credit as "Amount"
                    from ledger_entries l where l.company_id = @companyId and l.partner_id is null and l.posting_date <= @to::date
                      and exists (select 1 from accounts a where a.company_id = @companyId and a.track_partner and l.account like a.code || '%')
                    order by (l.posting_date >= @from::date) desc, l.debit + l.credit desc limit 10
                    """, new { companyId, from, to })).ToList();
            case "stock-gl":
                var accounts = (await PeriodCloseCheckEndpoints.StockGapsAsync(conn, companyId, to)).Where(g => Math.Abs(g.Diff) >= 1).Select(g => g.Account).ToArray();
                return (await conn.QueryAsync<Doc>("""
                    select l.voucher_id as "VoucherId", l.voucher_type as "Type", l.voucher_no as "No", l.posting_date::timestamp as "Date", 'TK ' || l.account || ': ' || coalesce(l.description, '') as "Text", l.debit - l.credit as "Amount"
                    from ledger_entries l where l.company_id = @companyId and l.account = any(@accounts) and l.posting_date <= @to::date
                      and not exists (select 1 from stock_entries s where s.voucher_id = l.voucher_id)
                    order by (l.posting_date >= @from::date) desc, abs(l.debit - l.credit) desc limit 10
                    """, new { companyId, from, to, accounts })).ToList();
            case "anomalies":
                return (await AnomalyEndpoints.FindAsync(conn, companyId, from, to)).OrderBy(a => a.Severity switch { "high" => 0, "medium" => 1, _ => 2 }).ThenByDescending(a => a.Amount).Take(10)
                    .Select(a => new Doc(a.VoucherId, a.VoucherType, a.VoucherNo, a.VoucherDate, $"{a.RuleName}: {a.Detail}", a.Amount)).ToList();
            default: return [];
        }
    }

    private sealed record Row(CloseReviewRules.Change Change, List<Doc> Docs, string? Reason, string Facts);

    private const string Prompt = """
        Bạn giúp kế toán trưởng Việt Nam giải thích biến động doanh thu, chi phí trong tháng so với bình quân ba tháng trước, dựa vào các chứng từ lớn nhất của tài khoản.
        Với mỗi tài khoản: nêu nguyên nhân thấy được từ diễn giải chứng từ, tối đa 25 từ. Chứng từ không cho thấy nguyên nhân thì trả null. Không đoán, không tính số mới.
        Khuôn trả lời: {"items": [{"account": mã tài khoản, "reason": nguyên nhân hoặc null}]}
        """;

    private async Task<(List<Row> Rows, string? AiNote)> ChangesAsync(NpgsqlConnection conn, AgentContext c, CloseReviewRules.Config cfg, DateTime from, DateTime to, string tag)
    {
        // Tháng đầu có phát sinh: chưa đủ ba tháng trước thì không so.
        var first = await conn.ExecuteScalarAsync<DateTime?>("select min(posting_date)::timestamp from ledger_entries where company_id = @CompanyId", new { c.CompanyId });
        if (first is null || new DateTime(first.Value.Year, first.Value.Month, 1) > from.AddMonths(-3)) return ([], null);
        var data = (await conn.QueryAsync<(string Account, string Name, DateTime Month, decimal Value)>("""
            select l.account, coalesce(a.name, ''), date_trunc('month', l.posting_date)::timestamp, sum(case when l.account ~ '^(511|515|711)' then l.credit - l.debit else l.debit - l.credit end)
            from ledger_entries l left join accounts a on a.company_id = l.company_id and a.code = l.account
            where l.company_id = @CompanyId and l.account ~ '^(511|515|521|621|622|627|632|635|641|642|711|811)' and l.voucher_type not in ('KC', 'GT') and l.posting_date between @start::date and @to::date
            group by 1, 2, 3
            """, new { c.CompanyId, start = from.AddMonths(-3), to })).GroupBy(x => (x.Account, x.Name));
        var changes = CloseReviewRules.Changes(data.Select(g => new CloseReviewRules.Series(g.Key.Account, g.Key.Name, Enumerable.Range(1, 3).Select(k => g.Where(x => x.Month == from.AddMonths(k - 4)).Sum(x => x.Value)).ToArray(),
            g.Where(x => x.Month == from).Sum(x => x.Value))), cfg.MinChange, cfg.MinPercent).Take(15).ToList();
        var rows = new List<Row>();
        foreach (var x in changes)
        {
            // Tăng, giảm: chứng từ lớn nhất tháng này. Thiếu: chứng từ tháng trước để biết đang thiếu khoản gì.
            var (a, b) = x.Kind == "missing" ? (from.AddMonths(-1), from.AddDays(-1)) : (from, to);
            rows.Add(new(x, (await conn.QueryAsync<Doc>("""
                select l.voucher_id as "VoucherId", l.voucher_type as "Type", l.voucher_no as "No", l.posting_date::timestamp as "Date", max(coalesce(l.description, v.description)) as "Text", sum(abs(l.debit - l.credit)) as "Amount"
                from ledger_entries l join vouchers v on v.id = l.voucher_id where l.company_id = @CompanyId and l.account = @Account and l.voucher_type not in ('KC', 'GT') and l.posting_date between @a::date and @b::date
                group by 1, 2, 3, 4 order by 6 desc limit 3
                """, new { c.CompanyId, x.Account, a, b })).ToList(), null, ""));
        }
        var facts = JsonSerializer.Serialize(rows.Select(r => new { r.Change, d = r.Docs.Select(d => new { d.No, d.Text, d.Amount }) }));
        rows = rows.Select(r => r with { Facts = facts }).ToList();
        if (!cfg.UseAi || rows.Count == 0) return (rows, null);

        // Số liệu không đổi so với lượt trước: giữ lời giải thích cũ.
        var old = await conn.ExecuteScalarAsync<string?>("select payload::text from agent_items where company_id = @CompanyId and agent = @Code and item_key = @key", new { c.CompanyId, Code, key = $"{tag}:change" });
        if (old is not null)
        {
            using var d = JsonDocument.Parse(old);
            if (d.RootElement.TryGetProperty("facts", out var f) && f.GetString() == facts && d.RootElement.TryGetProperty("rows", out var rs) && rs.EnumerateArray().Any(x => x.GetProperty("reason").ValueKind == JsonValueKind.String))
            {
                var by = rs.EnumerateArray().ToDictionary(x => x.GetProperty("account").GetString()!, x => x.GetProperty("reason").GetString());
                return (rows.Select(r => r with { Reason = by.GetValueOrDefault(r.Change.Account) }).ToList(), null);
            }
        }
        try
        {
            var a = await ai.AskAsync(conn, c.CompanyId, c.RunAs, Prompt, new
            {
                month = tag, accounts = rows.Select(r => new { account = r.Change.Account, name = r.Change.Name, change = r.Change.Kind, current = r.Change.Current, average = r.Change.Average, vouchers = r.Docs.Select(d => new { no = d.No, text = d.Text, amount = d.Amount }) }),
            }, c.Ct);
            if (a is not { } ans || !ans.Json.TryGetProperty("items", out var list) || list.ValueKind != JsonValueKind.Array) return (rows, null);
            var got = list.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object && x.TryGetProperty("account", out var k) && k.ValueKind == JsonValueKind.String && x.TryGetProperty("reason", out var t) && t.ValueKind == JsonValueKind.String)
                .GroupBy(x => x.GetProperty("account").GetString()!).ToDictionary(g => g.Key, g => ans.Masker.Unmask(g.First().GetProperty("reason").GetString()));
            return (rows.Select(r => got.TryGetValue(r.Change.Account, out var why) && DebtCollectRules.NumbersKnown(why, FactText(r)) ? r with { Reason = AgentRules.Cut(why, 250) } : r).ToList(), null);
        }
        catch (ErpException e) { return (rows, e.Message); }
    }

    private static string FactText(Row r) => $"{r.Change.Account} {r.Change.Name} {r.Change.Current:0} {r.Change.Average:0} {Math.Abs(r.Change.Diff):0} {r.Change.Percent}% " + string.Join(" ", r.Docs.Select(d => $"{d.No} {d.Text} {d.Amount:0}"));
}
