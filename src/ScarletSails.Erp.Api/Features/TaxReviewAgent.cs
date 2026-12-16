using System.Text.Json;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Agent Thuế (255): nhắc lập, nộp tờ khai; soát số liệu thuế GTGT của kỳ trước khi nộp; so tờ khai đã nộp với sổ sách hiện tại để biết phải khai bổ sung hay khai vào kỳ phát hiện (<see cref="TaxReviewRules"/>);
/// nhắc tiền thuế sắp đến hạn, quá hạn, đã nộp chưa ghi kỳ; thuế TNDN tạm tính chưa ghi nhận. Chỉ dùng quy tắc, không gửi số liệu cho AI. Không nộp tờ khai, không ghi sổ; người dùng bấm thì lập tờ khai nháp.
/// </summary>
public sealed class TaxReviewAgent(Db db) : IAgent
{
    public string Code => AgentRules.TaxReview;
    private const string Vat = "01/GTGT", Pit = "05/KK-TNCN";

    private sealed record Filing(int Id, string Form, string Kind, int Year, int Period, int Version, string Values, string Status, DateTime ValuesAt);

    public void CheckConfig(AgentSetting s)
    {
        TaxReviewRules.Config c;
        try { c = s.ConfigAs<TaxReviewRules.Config>(); }
        catch (JsonException) { throw new ErpException("Cấu hình agent không hợp lệ."); }
        if (c.WarnDays is < 3 or > 30) throw new ErpException("Nhắc trước hạn từ 3 đến 30 ngày.");
        if (c.LookBackMonths is < 3 or > 60) throw new ErpException("So lại tờ khai đã nộp từ 3 đến 60 tháng.");
    }

    public async Task<AgentOutcome> RunAsync(AgentContext c)
    {
        var cfg = c.Setting.ConfigAs<TaxReviewRules.Config>();
        var today = TodoDigest.VnNow(DateTime.UtcNow).Date;
        await using var conn = await db.OpenAsync(c.Ct);
        var s = await SystemExtraEndpoints.SettingsAsync(conn, c.CompanyId);
        var off = s.Holidays.Select(d => d.Date).ToHashSet();
        var quarterly = s.VatPeriod == "Q";
        var first = await conn.ExecuteScalarAsync<DateTime?>("select min(posting_date)::timestamp from ledger_entries where company_id = @CompanyId", new { c.CompanyId });
        if (first is null) return new(0, 0, 0, 0, "Chưa có chứng từ ghi sổ nào để soát thuế.");
        var items = new List<(AgentItem Item, decimal Count)>();

        var filings = (await conn.QueryAsync<Filing>("""
            select distinct on (form, period_kind, year, period) id as "Id", form as "Form", period_kind as "Kind", year as "Year", period as "Period", version as "Version", values::text as "Values", status as "Status",
                   (values_at at time zone 'UTC')::timestamp as "ValuesAt"
            from tax_filings where company_id = @CompanyId order by form, period_kind, year, period, version desc
            """, new { c.CompanyId })).ToList();
        foreach (var form in new[] { Vat, Pit })
            await FormAsync(conn, c, cfg, form, quarterly, off, today, first.Value, filings.Where(f => f.Form == form).ToList(), items);
        await PaymentsAsync(conn, c, cfg, s, today, items);
        await CitAsync(conn, c, cfg, s, off, today, first.Value, items);
        foreach (var d in TaxExtraEndpoints.Calendar(today.Year, quarterly, s.Holidays, await TaxExtraEndpoints.MonthlyReturnsAsync(conn, c.CompanyId)).Concat(TaxExtraEndpoints.Calendar(today.Year + 1, quarterly, s.Holidays, []))
                     .Where(x => x.Kind is "annual" or "other" && x.Due >= today && x.Due <= today.AddDays(x.Kind == "annual" ? 30 : cfg.WarnDays)))
            items.Add((new("deadline", $"deadline:{d.Due:yyyyMMdd}:{d.Title}", TaxReviewRules.DueLevel(d.Due, today, cfg.WarnDays), d.Title, $"Hạn nộp: {TaxReviewRules.DueText(d.Due, today)}.", null, d.Kind == "annual" ? "tax/cit-annual" : "tax/calendar"), TaxReviewRules.Urgency(TaxReviewRules.DueLevel(d.Due, today, cfg.WarnDays))));

        await AgentItems.SyncAsync(conn, c.CompanyId, Code, c.RunId, "", items, "Đã xử lý xong.");
        var waiting = await conn.ExecuteScalarAsync<int>("select count(*)::int from agent_items where company_id = @CompanyId and agent = @Code and status = 'open'", new { c.CompanyId, Code });
        var high = items.Count(x => x.Item.Level == "high");
        return new(items.Count, 0, waiting, 0, items.Count == 0 ? "Không có việc nào về thuế cần xử lý." : $"{items.Count} việc về thuế{(high > 0 ? $", {high} việc gấp" : "")}.");
    }

    // ---------------- Tờ khai: chưa lập, chưa nộp, đã nộp mà số liệu đổi ----------------
    private async Task FormAsync(NpgsqlConnection conn, AgentContext c, TaxReviewRules.Config cfg, string form, bool quarterly, HashSet<DateTime> off, DateTime today, DateTime first, List<Filing> filings,
        List<(AgentItem Item, decimal Count)> items)
    {
        var name = form == Vat ? "Tờ khai thuế GTGT" : "Tờ khai thuế TNCN";
        // Năm đã khai theo loại kỳ khác (đơn vị đổi khai tháng ↔ quý): chỉ xét các tờ khai đã lập, không báo thiếu theo loại kỳ đang dùng.
        var own = quarterly ? "Q" : "M";
        var ended = TaxReviewRules.Ended(quarterly, today, first, cfg.LookBackMonths);
        var periods = ended.Where(p => !filings.Any(f => f.Year == p.Year && f.Kind != own)).Select(p => (Kind: own, p.Year, p.Period))
            .Concat(filings.Where(f => f.Kind != own && TaxFilingRules.Range(f.Kind, f.Year, f.Period).To is var end && end < today && end >= today.AddMonths(-cfg.LookBackMonths)).Select(f => (f.Kind, f.Year, f.Period))).ToList();
        foreach (var (kind, year, period) in periods)
        {
            c.Ct.ThrowIfCancellationRequested();
            var (from, to) = TaxFilingRules.Range(kind, year, period);
            var due = TaxPaymentEndpoints.PeriodOf(to, kind == "Q", false, off).Due;
            var label = $"{name} {TaxFilingRules.Label(kind, year, period).ToLowerInvariant()}";
            var tag = $"{(form == Vat ? "vat" : "pit")}:{year}{kind}{period:00}";
            var f = filings.FirstOrDefault(x => x.Kind == kind && x.Year == year && x.Period == period);
            // Kỳ cũ chưa có tờ khai: chỉ báo khi đơn vị có lưu tờ khai trên phần mềm (kỳ nào đó trước kỳ này); không thì chỉ nhắc kỳ gần nhất.
            if (f is null && (year, period) != ended[0] && !filings.Any(x => TaxFilingRules.Range(x.Kind, x.Year, x.Period).To < from)) continue;
            Dictionary<string, decimal> now;
            List<string> warnings;
            try { (now, warnings) = await TaxFilingEndpoints.Compute(conn, db, c.CompanyId, form, kind, year, period); }
            catch (ErpException e)
            {
                // TNCN chưa có bảng lương chi tiết: không có gì để khai. GTGT chưa ghi tỷ lệ phân bổ: phải xử lý trước khi lập.
                if (form == Vat && f is null) items.Add((new("taxcheck", $"{tag}:file", TaxReviewRules.DueLevel(due, today, cfg.WarnDays), $"{label}: chưa lập được", $"{e.Message} {Cap(TaxReviewRules.DueText(due, today))}.", null, "tax/vat-return"), TaxReviewRules.Urgency(TaxReviewRules.DueLevel(due, today, cfg.WarnDays))));
                continue;
            }
            if (form == Pit && f is null && now.Where(x => x.Key is "employees" or "pit").All(x => x.Value == 0)) continue;

            if (f is null || f.Status == "draft")
            {
                var stale = f is not null && TaxFilingRules.Diff(Values(f.Values), now).Count > 0;
                var money = form == Vat ? now.GetValueOrDefault("40") > 0 ? $"Phải nộp {DebtSettlementEndpoints.Vnd(now["40"])}." : $"Không phải nộp, còn được khấu trừ chuyển kỳ sau {DebtSettlementEndpoints.Vnd(now.GetValueOrDefault("43"))}."
                    : $"Thuế đã khấu trừ {DebtSettlementEndpoints.Vnd(now.GetValueOrDefault("pit"))}.";
                var amount = now.GetValueOrDefault(form == Vat ? "40" : "pit");
                // Tờ khai bổ sung: số cần biết là phần tăng, giảm so với lần khai trước.
                if (f is { Version: > 0 })
                {
                    var before = Values(await conn.ExecuteScalarAsync<string>("""
                        select values::text from tax_filings where company_id = @CompanyId and form = @form and period_kind = @kind and year = @year and period = @period and version = @version
                        """, new { c.CompanyId, form, kind, year, period, version = f.Version - 1 }) ?? "{}");
                    amount -= before.GetValueOrDefault(form == Vat ? "40" : "pit");
                    money = amount > 0 ? $"Nộp thêm {DebtSettlementEndpoints.Vnd(amount)} so với lần khai trước, và tiền chậm nộp." : amount < 0 ? $"Số phải nộp giảm {DebtSettlementEndpoints.Vnd(-amount)} so với lần khai trước."
                        : "Số phải nộp không đổi so với lần khai trước.";
                }
                var version = f is { Version: > 0 } ? $" {TaxFilingRules.VersionLabel(f.Version).ToLowerInvariant()}" : "";
                items.Add((new(f is null ? "taxfile" : stale ? "taxrefresh" : "taxdraft", $"{tag}:file", f is { Version: > 0 } ? "high" : TaxReviewRules.DueLevel(due, today, cfg.WarnDays),
                    f is null ? $"{label}: chưa lập" : stale ? $"{label}{version}: số liệu đã đổi sau khi lập" : $"{label}{version}: đã lập, chưa đánh dấu nộp",
                    $"{(f is { Version: > 0 } ? "" : Cap(TaxReviewRules.DueText(due, today)) + ". ")}{money}" + (f is null ? "" : stale ? " Cập nhật tờ khai trước khi nộp." : " Nộp xong thì đánh dấu đã nộp ở màn Khai thuế."),
                    amount, "tax/filings", new { form, kind, year, period, filing_id = f?.Id }), TaxReviewRules.Urgency(f is { Version: > 0 } ? "high" : TaxReviewRules.DueLevel(due, today, cfg.WarnDays))));
                if (form == Vat) await VatChecksAsync(conn, c, from, to, $"Thuế GTGT {TaxFilingRules.Label(kind, year, period).ToLowerInvariant()}", tag, due, today, cfg, warnings, items);
                continue;
            }

            var declared = Values(f.Values);
            var a = form == Vat ? TaxReviewRules.Vat(declared, now, due, today) : TaxReviewRules.Pit(declared, now, due, today);
            if (a.Kind == "none") continue;
            var docs = await ChangedAsync(conn, c.CompanyId, form, from, to, f.ValuesAt);
            var interest = a is { Kind: "amend", More: > 0 } ? TaxDebtRules.Interest(a.More, Math.Max(0, (today - due.Date).Days)) : 0;
            items.Add((new(a.Kind == "amend" ? "taxamend" : "taxcheck", $"{tag}:amend", a.Level, $"{label} đã nộp: sổ sách nay khác tờ khai",
                a.Text + (interest > 0 ? $" Tiền chậm nộp tạm tính đến hôm nay {DebtSettlementEndpoints.Vnd(interest)}." : "")
                    + (docs.Count == 0 ? " Không thấy chứng từ thêm hoặc sửa sau khi lập tờ khai: có thể do chứng từ đã bị xoá hoặc bỏ ghi sổ." : " Chứng từ thêm hoặc sửa sau khi lập tờ khai:"),
                a.More != 0 ? a.More : a.Carry, form == Vat ? "tax/vat-return" : "tax/filings", new { form, kind, year, period, filing_id = f.Id, docs }), Math.Abs(a.More) + Math.Abs(a.Carry)));
        }
    }

    private static Dictionary<string, decimal> Values(string json) => JsonSerializer.Deserialize<Dictionary<string, decimal>>(json) ?? [];
    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>Chứng từ của kỳ có thuế (GTGT: TK 133, 3331; TNCN: TK 3335) được thêm, sửa, ghi sổ sau lúc lấy số liệu lên tờ khai.</summary>
    private static async Task<List<AgentDoc>> ChangedAsync(NpgsqlConnection conn, int companyId, string form, DateTime from, DateTime to, DateTime since)
        => (await conn.QueryAsync<AgentDoc>("""
            select v.id as "VoucherId", v.voucher_type as "Type", v.voucher_no as "No", v.posting_date::timestamp as "Date", coalesce(v.partner_name || ': ', '') || coalesce(v.description, '') as "Text",
                   (select sum(l.debit + l.credit) from ledger_entries l where l.voucher_id = v.id and l.account ~ @accounts) as "Amount"
            from vouchers v where v.company_id = @companyId and v.status = 'posted' and v.posting_date between @from::date and @to::date and v.voucher_type not in ('KT', 'KC')
              and greatest(v.created_at, coalesce(v.updated_at, v.created_at), coalesce(v.posted_at, v.created_at)) > @since
              and exists(select 1 from ledger_entries l where l.voucher_id = v.id and l.account ~ @accounts)
            order by greatest(v.created_at, coalesce(v.updated_at, v.created_at)) desc limit 10
            """, new { companyId, from, to, since = DateTime.SpecifyKind(since, DateTimeKind.Utc), accounts = form == Vat ? "^(133|3331)" : "^3335" })).ToList();

    // ---------------- Soát thuế GTGT trước khi nộp tờ khai ----------------
    private static async Task VatChecksAsync(NpgsqlConnection conn, AgentContext c, DateTime from, DateTime to, string label, string tag, DateTime due, DateTime today, TaxReviewRules.Config cfg, List<string> warnings,
        List<(AgentItem Item, decimal Count)> items)
    {
        void Add(string key, string level, string title, string detail, string route, List<AgentDoc> docs, decimal? amount = null, int? count = null)
            => items.Add((new("taxcheck", $"{tag}:{key}", level, $"{label}: {title}", detail, amount, route, new { count = count ?? docs.Count, docs = docs.Take(10) }), count ?? docs.Count));

        var notes = warnings.Where(w => !w.StartsWith("Ghi chú:", StringComparison.Ordinal)).ToList();
        if (notes.Count > 0) Add("warnings", "warn", "tờ khai có điểm cần xem", string.Join(" ", notes), "tax/vat-return", [], null, notes.Count);

        var issues = (await TaxExtraEndpoints.VatReconcileAsync(conn, c.CompanyId, from, to)).Issues;
        if (issues.Count > 0)
            Add("ledger", "high", $"{issues.Count} chứng từ lệch giữa sổ cái và bảng kê", "Sửa chứng từ để tiền thuế trên sổ và trên bảng kê bằng nhau, nếu không tờ khai sẽ sai.", "tax/vat-reconcile",
                issues.Select(x => new AgentDoc(x.VoucherId, x.VoucherType, x.VoucherNo, x.VoucherDate, $"{(x.Side == "out" ? "Đầu ra" : "Đầu vào")}: {x.Reason}", x.GlVat - x.ListVat)).ToList());

        var inbox = (await InputInvoiceEndpoints.StatesAsync(conn, c.CompanyId, from, to)).Where(x => x.Status is "missing" or "pending").Select(x => x.Id).ToArray();
        if (inbox.Length > 0)
        {
            var rows = (await conn.QueryAsync<AgentDoc>("""
                select null::bigint as "VoucherId", null as "Type", invoice_series || '-' || invoice_no as "No", invoice_date::timestamp as "Date", seller_name as "Text", vat_amount as "Amount"
                from input_invoices where id = any(@inbox) order by vat_amount desc
                """, new { inbox })).ToList();
            Add("inbox", "warn", $"{rows.Count} hoá đơn đầu vào chưa hạch toán", "Thuế của các hoá đơn này chưa được khấu trừ. Hạch toán trước khi nộp tờ khai, hoặc khai vào kỳ sau.", "purchase/input-invoices", rows, rows.Sum(r => r.Amount ?? 0));
        }

        var drafts = (await conn.QueryAsync<AgentDoc>("""
            select id as "VoucherId", voucher_type as "Type", voucher_no as "No", coalesce(posting_date, voucher_date)::timestamp as "Date", coalesce(partner_name || ': ', '') || coalesce(description, '') as "Text", total_vat as "Amount"
            from vouchers where company_id = @CompanyId and status = 'draft' and voucher_type in ('HD', 'MH', 'TL', 'TM', 'CP') and coalesce(posting_date, voucher_date) between @from::date and @to::date order by total_vat desc nulls last
            """, new { c.CompanyId, from, to })).ToList();
        if (drafts.Count > 0) Add("drafts", "high", $"{drafts.Count} hoá đơn mua, bán còn nháp", "Chưa ghi sổ nên chưa có trên bảng kê và tờ khai.", "gl/post-batch", drafts);

        var noNumber = (await conn.QueryAsync<AgentDoc>("""
            select id as "VoucherId", voucher_type as "Type", voucher_no as "No", posting_date::timestamp as "Date", coalesce(partner_name || ': ', '') || coalesce(description, '') as "Text", total_amount_vnd as "Amount"
            from vouchers where company_id = @CompanyId and status = 'posted' and voucher_type = 'HD' and not coalesce(is_delivery, false) and coalesce(trim(invoice_no), '') = '' and posting_date between @from::date and @to::date
            order by total_amount_vnd desc
            """, new { c.CompanyId, from, to })).ToList();
        if (noNumber.Count > 0) Add("no-number", "warn", $"{noNumber.Count} hoá đơn bán chưa có số hoá đơn", "Lập hoá đơn điện tử, hoặc ghi ký hiệu và số hoá đơn đã xuất.", "sales/invoices", noNumber);

        // Hoá đơn kế toán đã đánh dấu không được khấu trừ: đã xử lý, không nhắc nữa.
        var inRows = await FinancialEndpoints.VatRows(conn, c.CompanyId, "in", from, to);
        var use = await VatAllocationEndpoints.UsesAsync(conn, c.CompanyId, "in", inRows);
        var settled = inRows.GroupBy(r => r.VoucherId).Where(g => g.All(r => use(r) is "ineligible" or "nontaxable")).Select(g => g.Key).ToHashSet();
        var settings = await SystemExtraEndpoints.SettingsAsync(conn, c.CompanyId);
        var cash = (await TaxExtraEndpoints.NoncashAsync(conn, c.CompanyId, from, to, settings.NoncashThreshold)).Where(r => r.VatAtRisk > 0 && !settled.Contains(r.VoucherId)).OrderByDescending(r => r.VatAtRisk).ToList();
        if (cash.Count > 0)
            Add("cash", "warn", $"{cash.Count} hoá đơn mua từ {DebtSettlementEndpoints.Vnd(settings.NoncashThreshold)} đã trả bằng tiền mặt", "Thuế đầu vào của phần trả tiền mặt không đủ điều kiện khấu trừ. Đánh dấu không được khấu trừ ở Phân bổ, điều chỉnh.", "tax/noncash",
                cash.Select(r => new AgentDoc(r.VoucherId, r.VoucherType, r.VoucherNo, r.VoucherDate, r.PartnerName, r.VatAtRisk)).ToList(), cash.Sum(r => r.VatAtRisk));

        var risky = await RiskyTaxpayerEndpoints.ActiveAsync(conn, c.CompanyId);
        if (risky.Count > 0)
        {
            var hit = inRows.Where(r => !settled.Contains(r.VoucherId)).Where(r => RiskyTaxpayers.Find(risky, r.TaxCode) is { } e && RiskyTaxpayers.AfterNotice(e, r.InvoiceDate ?? r.VoucherDate)).GroupBy(r => r.VoucherId)
                .Select(g => new AgentDoc(g.Key, g.First().VoucherType, g.First().VoucherNo, g.First().VoucherDate, g.First().PartnerName, g.Sum(r => r.Vat))).OrderByDescending(d => d.Amount).ToList();
            if (hit.Count > 0) Add("risky", "high", $"{hit.Count} hoá đơn mua của nhà cung cấp có rủi ro", "Kiểm tra hàng hoá, thanh toán, hồ sơ giao nhận trước khi khấu trừ thuế.", "tax/risky-purchases", hit, hit.Sum(d => d.Amount ?? 0));
        }

        var odd = (await AnomalyEndpoints.FindAsync(conn, c.CompanyId, from, to)).Where(a => a.Rule is "dup_purchase_invoice" or "dup_sales_invoice" or "purchase_missing_info")
            .Select(a => new AgentDoc(a.VoucherId, a.VoucherType, a.VoucherNo, a.VoucherDate, $"{a.RuleName}: {a.Detail}", a.Amount)).ToList();
        if (odd.Count > 0) Add("invoices", "high", $"{odd.Count} hoá đơn trùng hoặc thiếu thông tin", "Hoá đơn trùng bị khấu trừ hai lần; thiếu số hoá đơn, mã số thuế thì không đủ điều kiện khấu trừ.", "ai/anomalies", odd);
    }

    // ---------------- Tiền thuế ----------------
    private static async Task PaymentsAsync(NpgsqlConnection conn, AgentContext c, TaxReviewRules.Config cfg, CompanySettings s, DateTime today, List<(AgentItem Item, decimal Count)> items)
    {
        foreach (var k in await TaxPaymentEndpoints.StatusAsync(conn, c.CompanyId, today, s))
        {
            if (k.Result.Unassigned > 0)
                items.Add((new("taxpay", $"unassigned:{k.Kind.Code}", "warn", $"{k.Kind.Name}: {DebtSettlementEndpoints.Vnd(k.Result.Unassigned)} đã nộp chưa ghi kỳ", "Chưa trừ vào kỳ nào nên số còn nợ, tiền chậm nộp đang cao hơn thực tế. Ghi kỳ ở Chứng từ nộp thuế, có nút Gợi ý ghi kỳ.",
                    k.Result.Unassigned, "tax/payments"), k.Result.Unassigned));
            // GTGT chưa lập bút toán khấu trừ: số phải nộp trên sổ đang là toàn bộ thuế đầu ra.
            async Task<bool> GrossAsync(DateTime end) => k.Kind.Code == "vat" && await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from ledger_entries where company_id = @CompanyId and account like '133%' and debit > 0 and date_trunc('month', posting_date) = date_trunc('month', @end::date))
                   and not exists(select 1 from ledger_entries where company_id = @CompanyId and voucher_type = 'KT' and date_trunc('month', posting_date) = date_trunc('month', @end::date))
                """, new { c.CompanyId, end });
            const string grossNote = "chưa lập bút toán khấu trừ thuế cuối kỳ nên số này chưa trừ thuế đầu vào";
            var rows = k.Result.Rows.Where(r => r.Unpaid > 0 && r.PeriodEnd < today).ToList();
            // Các kỳ quá hạn của một loại thuế gom thành một việc.
            var late = rows.Where(r => r.OverdueDays > 0).OrderBy(r => r.Due).ToList();
            if (late.Count > 0)
            {
                var (total, interest, gross) = (late.Sum(r => r.Unpaid), late.Sum(r => r.AccruingInterest), false);
                var docs = new List<AgentDoc>();
                foreach (var r in late)
                {
                    var g = await GrossAsync(r.PeriodEnd);
                    gross |= g;
                    docs.Add(new(null, null, null, null, $"{r.Period}: {TaxReviewRules.DueText(r.Due, today)}{(r.AccruingInterest > 0 ? $", chậm nộp tạm tính {DebtSettlementEndpoints.Vnd(r.AccruingInterest)}" : "")}{(g ? $"; {grossNote}" : "")}", r.Unpaid));
                }
                items.Add((new("taxcheck", $"overdue:{k.Kind.Code}", "high", $"{k.Kind.Name}: quá hạn {DebtSettlementEndpoints.Vnd(total)}", (k.Result.Unassigned > 0 ? "Có tiền đã nộp chưa ghi kỳ: ghi kỳ trước rồi xem lại số này." : "Nộp ngay để dừng tiền chậm nộp; đã nộp rồi thì ghi chứng từ nộp thuế và kỳ.")
                    + (interest > 0 ? $" Tiền chậm nộp tạm tính đến hôm nay {DebtSettlementEndpoints.Vnd(interest)}." : ""), total, gross && k.Result.Unassigned == 0 ? "tax/period-end" : "tax/payments", new { count = docs.Count, docs }), total));
            }
            foreach (var r in rows.Where(r => r.OverdueDays <= 0 && r.Due >= today && r.Due <= today.AddDays(cfg.WarnDays) && !r.Period.StartsWith("Ngày ", StringComparison.Ordinal)))
            {
                var gross = await GrossAsync(r.PeriodEnd);
                var level = TaxReviewRules.DueLevel(r.Due, today, cfg.WarnDays);
                items.Add((new("taxpay", $"pay:{k.Kind.Code}:{r.Key}", level, $"{k.Kind.Name} {r.Period.ToLowerInvariant()}: còn phải nộp {DebtSettlementEndpoints.Vnd(r.Unpaid)}",
                    $"{Cap(TaxReviewRules.DueText(r.Due, today))}.{(gross ? $" {Cap(grossNote)}." : "")}", r.Unpaid, gross ? "tax/period-end" : "tax/payments"), TaxReviewRules.Urgency(level)));
            }
        }
    }

    /// <summary>Thuế TNDN tạm tính luỹ kế của quý vừa kết thúc chưa ghi nhận, hoặc ghi nhận thừa.</summary>
    private async Task CitAsync(NpgsqlConnection conn, AgentContext c, TaxReviewRules.Config cfg, CompanySettings s, HashSet<DateTime> off, DateTime today, DateTime first, List<(AgentItem Item, decimal Count)> items)
    {
        if (TaxReviewRules.Ended(true, today, first, 3) is not [var (year, quarter), ..]) return;
        var due = TaxPaymentEndpoints.PeriodOf(new DateTime(year, quarter * 3, 1), true, true, off).Due;
        // Đã khoá sổ tháng cuối quý: không ghi thêm được vào quý đó nữa.
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from fiscal_periods where company_id = @CompanyId and year = @year and month = @m and is_locked)", new { c.CompanyId, year, m = quarter * 3 })) return;
        var http = new DefaultHttpContext { User = c.User };
        http.Items["company_id"] = c.CompanyId;
        var plan = await TaxExtraEndpoints.CitAsync(http, db, year, quarter, null);
        if (Math.Abs(plan.ToRecord) < 1000) return;
        items.Add((new("taxpay", $"cit:{year}Q{quarter}", plan.ToRecord > 0 ? TaxReviewRules.DueLevel(due, today, cfg.WarnDays) is "info" ? "warn" : TaxReviewRules.DueLevel(due, today, cfg.WarnDays) : "info",
            plan.ToRecord > 0 ? $"Thuế TNDN tạm tính quý {quarter}/{year}: chưa ghi nhận {DebtSettlementEndpoints.Vnd(plan.ToRecord)}" : $"Thuế TNDN tạm tính quý {quarter}/{year}: đã ghi nhận thừa {DebtSettlementEndpoints.Vnd(-plan.ToRecord)}",
            $"Tạm nộp: {TaxReviewRules.DueText(due, today)}. Tính luỹ kế từ đầu năm theo lợi nhuận trên sổ; chạy xong các bút toán cuối kỳ rồi lập bút toán ở màn Thuế TNDN tạm tính quý.", Math.Abs(plan.ToRecord), "tax/cit"), Math.Abs(plan.ToRecord)));
    }

    // ---------------- Người dùng bấm: lập hoặc cập nhật tờ khai nháp ----------------
    public async Task<AgentDecision> ApproveAsync(AgentDecisionContext c)
    {
        if (c.Kind is not ("taxfile" or "taxamend" or "taxrefresh")) throw new ErpException("Việc này không có thao tác duyệt — bấm Mở màn để xử lý.");
        if (!c.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Bạn không có quyền lập tờ khai thuế.", 403);
        var p = c.Payload;
        var (form, kind, year, period) = (p.GetProperty("form").GetString()!, p.GetProperty("kind").GetString()!, p.GetProperty("year").GetInt32(), p.GetProperty("period").GetInt32());
        var label = $"{form} {TaxFilingRules.Label(kind, year, period).ToLowerInvariant()}";
        await using var conn = await db.OpenAsync(c.Ct);
        if (c.Kind == "taxrefresh")
        {
            await TaxFilingEndpoints.RefreshAsync(conn, db, c.CompanyId, p.GetProperty("filing_id").GetInt32());
            return new($"Đã cập nhật số liệu tờ khai {label}. Kiểm tra rồi nộp trên trang của cơ quan thuế.");
        }
        var (_, version) = await TaxFilingEndpoints.CreateAsync(conn, db, c.CompanyId, c.UserId, form, kind, year, period);
        return new($"Đã lập tờ khai {label}, {TaxFilingRules.VersionLabel(version).ToLowerInvariant()}, bản nháp. Kiểm tra rồi nộp trên trang của cơ quan thuế.");
    }
}
