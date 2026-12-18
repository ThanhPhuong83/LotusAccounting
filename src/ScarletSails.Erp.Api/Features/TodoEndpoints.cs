using System.Globalization;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Việc cần làm của kế toán hôm nay: gom các việc đang chờ từ mọi phân hệ (chứng từ nháp, chứng từ định kỳ đến hạn, nợ quá hạn, hạn trả nhà cung cấp,
/// sao kê chưa khớp, hạn nộp thuế, hoá đơn điện tử lỗi, đề nghị chờ duyệt…). Mỗi việc có đường dẫn tới màn xử lý; việc nào lỗi khi tính thì bỏ qua,
/// không làm hỏng cả trang.
/// </summary>
public static class TodoEndpoints
{
    public sealed record TodoItem(string Key, string Severity, string Title, string Detail, int Count, decimal? Amount, string Route, Dictionary<string, string>? Params = null);

    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private static string Day(DateTime d) => d.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture);
    private static string Money(decimal v) => v.ToString("#,0", Vi);

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGroup("/todo").RequireAuthorization().CompanyScope().MapGet("", async (HttpContext ctx, Db db, ILoggerFactory logs) =>
        {
            var today = DateTime.Today;
            await using var conn = await db.OpenAsync();
            var sorted = await BuildAsync(conn, ctx.CompanyId(), today, logs.CreateLogger("Todo"));
            return Results.Ok(new
            {
                date = today,
                items = sorted.Select(i => new { key = i.Key, severity = i.Severity, title = i.Title, detail = i.Detail, count = i.Count, amount = i.Amount, route = i.Route }),
            });
        }).RequirePerm(Perm.VoucherView);
    }

    /// <summary>Danh sách việc cần làm của đơn vị tại ngày (không phụ thuộc người xem), xếp cần xử lý ngay → cần chú ý → để biết. Dùng cả cho email mỗi sáng.</summary>
    internal static async Task<List<TodoItem>> BuildAsync(Npgsql.NpgsqlConnection conn, int companyId, DateTime today, ILogger log)
    {
        var items = new List<TodoItem>();

        async Task Try(string key, Func<Task> f)
        {
            try { await f(); }
            catch (Exception e) { log.LogWarning(e, "Việc cần làm {Key} lỗi", key); }
        }

        await Try("drafts", async () =>
        {
            var d = await conn.QuerySingleAsync<(int Count, DateTime? Oldest)>(
                "select count(*)::int, min(posting_date)::timestamp from vouchers where company_id = @companyId and status = 'draft'", new { companyId });
            if (d.Count > 0)
                items.Add(new("drafts", "warn", $"{d.Count} chứng từ chưa ghi sổ", $"Chưa vào sổ sách, báo cáo — cũ nhất ngày {Day(d.Oldest!.Value)}.",
                    d.Count, null, "gl/post-batch"));
        });

        // Hoá đơn mua đọc từ tệp đang chờ mã hàng (246): chưa có chứng từ nên không nằm trong số chứng từ nháp.
        await Try("purchase-parked", async () =>
        {
            var d = await conn.QuerySingleAsync<(int Count, DateTime? Oldest)>(
                "select count(*)::int, min(invoice_date)::timestamp from purchase_xml_parked where company_id = @companyId", new { companyId });
            if (d.Count > 0)
                items.Add(new("purchase-parked", "warn", $"{d.Count} hoá đơn mua chờ mã hàng", "Chưa lập chứng từ, chưa vào sổ"
                    + (d.Oldest is { } o ? $" — cũ nhất ngày {Day(o)}" : "") + ". Thêm mã còn thiếu rồi lập hoá đơn mua.", d.Count, null, "purchase/xml-import"));
        });

        // Hoá đơn mua, phiếu nhập kho nhập từ Excel đang chờ mã hàng (251).
        await Try("trade-parked", async () =>
        {
            var d = await conn.QuerySingleAsync<(int Count, DateTime? Oldest)>(
                "select count(*)::int, min(doc_date)::timestamp from trade_import_parked where company_id = @companyId", new { companyId });
            if (d.Count > 0)
                items.Add(new("trade-parked", "warn", $"{d.Count} chứng từ nhập từ Excel chờ mã hàng", $"Chưa lập chứng từ, chưa vào sổ — cũ nhất ngày {Day(d.Oldest!.Value)}. "
                    + "Thêm mã còn thiếu rồi lập chứng từ.", d.Count, null, "purchase/excel-import"));
        });

        // Việc agent tự động để lại cho người (252): chỉ việc của agent mà người xem có quyền nghiệp vụ.
        await Try("agents", async () =>
        {
            var d = (await conn.QueryAsync<(string Agent, int Count, int High)>("""
                select agent, count(*)::int, (count(*) filter (where level = 'high'))::int from agent_items where company_id = @companyId and status = 'open' group by 1
                """, new { companyId })).ToList();
            if (d.Count > 0)
                items.Add(new("agents", d.Any(x => x.High > 0) ? "high" : "warn", $"{d.Sum(x => x.Count)} việc agent tự động chờ xử lý",
                    string.Join("; ", d.Select(x => $"{AgentRules.Get(x.Agent).Name}: {x.Count}")) + ".", d.Sum(x => x.Count), null, "ai/agents"));
        });

        // Phê duyệt nhiều cấp (101): lần gửi duyệt đang chờ (cũ nhất trước 3 ngày → cần xử lý ngay).
        await Try("approvals", async () =>
        {
            var a = await conn.QuerySingleAsync<(int Count, decimal Amount, DateTime? Oldest)>("""
                select count(*)::int, coalesce(sum(amount), 0), min(submitted_at)::timestamp from approval_requests where company_id = @companyId and status = 'pending'
                """, new { companyId });
            if (a.Count > 0)
                items.Add(new("approvals", a.Oldest < today.AddDays(-3) ? "high" : "warn", $"{a.Count} chứng từ / đề nghị đang chờ duyệt",
                    $"Gửi duyệt sớm nhất ngày {Day(a.Oldest!.Value)} — người duyệt xem ở Phê duyệt chứng từ.", a.Count, a.Amount, "overview/approvals"));
        });

        await Try("recurring", async () =>
        {
            var due = await VoucherTemplateEndpoints.DueAsync(conn, companyId, today);
            if (due.Count > 0)
                items.Add(new("recurring", due.Any(x => x.Date < today.AddDays(-5)) ? "warn" : "info", $"{due.Count} chứng từ định kỳ đến hạn lập",
                    string.Join(", ", due.Select(x => x.Name).Distinct().Take(3)) + (due.Select(x => x.Name).Distinct().Count() > 3 ? "…" : ""),
                    // Chỉ cộng mẫu VND (mẫu ngoại tệ là số nguyên tệ, tỷ giá lấy lúc lập).
                    due.Count, due.Any(x => x.Currency == "VND") ? due.Where(x => x.Currency == "VND").Sum(x => x.Amount) : null, "gl/recurring-vouchers"));
        });

        await Try("recurring-auto", async () =>
        {
            var bad = (await conn.QueryAsync<(string Name, string Error)>("""
                select name, auto_error from voucher_templates
                where company_id = @companyId and auto_generate and is_active and auto_error is not null order by auto_error_at
                """, new { companyId })).ToList();
            if (bad.Count > 0)
                items.Add(new("recurring-auto", "high", $"{bad.Count} mẫu chứng từ định kỳ không tự lập được",
                    $"{bad[0].Name} — {bad[0].Error}", bad.Count, null, "gl/recurring-vouchers"));
        });

        await Try("ar-overdue", async () =>
        {
            var aging = await DebtEndpoints.AgingAsync(conn, companyId, "131", today, null);
            var overdue = aging.Partners.Where(p => p.ByBucket.Skip(1).Sum() > 0).ToList();
            if (overdue.Count > 0)
            {
                var amount = overdue.Sum(p => p.ByBucket.Skip(1).Sum());
                var top = overdue.OrderByDescending(p => p.ByBucket.Skip(1).Sum()).First();
                items.Add(new("ar-overdue", "high", $"{overdue.Count} khách hàng nợ quá hạn", $"Tổng {Money(amount)} đ — nhiều nhất {top.PartnerName} "
                    + $"({Money(top.ByBucket.Skip(1).Sum())} đ, quá {top.MaxDaysOverdue} ngày). Gửi thư nhắc nợ ở Tuổi nợ phải thu.", overdue.Count, amount, "ar/aging"));
            }
        });

        await Try("other-overdue", async () =>
        {
            // Phải thu nội bộ (136) / phải thu khác (138) theo đối tượng đã quá hạn.
            var overdue = new List<(string Account, DebtEndpoints.AgingPartner P, decimal Amount)>();
            foreach (var acc in DebtReminderService.OtherAccounts)
                foreach (var p in (await DebtEndpoints.AgingAsync(conn, companyId, acc, today, null)).Partners)
                    if (p.ByBucket.Skip(1).Sum() is var a and > 0) overdue.Add((acc, p, a));
            if (overdue.Count > 0)
            {
                var top = overdue.MaxBy(x => x.Amount);
                items.Add(new("other-overdue", "warn", $"{overdue.Count} khoản phải thu khác / nội bộ quá hạn",
                    $"Tổng {Money(overdue.Sum(x => x.Amount))} đ — nhiều nhất {top.P.PartnerName} (TK {top.Account}, {Money(top.Amount)} đ, quá {top.P.MaxDaysOverdue} ngày). "
                    + "Gửi thư nhắc ở Tuổi nợ phải thu khác.", overdue.Count, overdue.Sum(x => x.Amount), "ar/aging-other"));
            }
        });

        await Try("prepay-overdue", async () =>
        {
            // Đã trả trước nhà cung cấp quá hạn mà chưa nhận hàng / hoá đơn.
            var late = (await DebtEndpoints.AgingAsync(conn, companyId, DebtReminderService.PrepayAccount, today, null)).Partners
                .Select(p => (P: p, Docs: p.PrepaidOverdue)).Where(x => x.Docs.Count > 0).ToList();
            if (late.Count > 0)
            {
                var amount = late.Sum(x => x.Docs.Sum(d => d.Amount));
                var top = late.MaxBy(x => x.Docs.Sum(d => d.Amount));
                items.Add(new("prepay-overdue", "warn", $"{late.Count} nhà cung cấp chưa giao hàng / hoá đơn cho khoản đã trả trước quá hạn",
                    $"Tổng {Money(amount)} đ — nhiều nhất {top.P.PartnerName} ({Money(top.Docs.Sum(d => d.Amount))} đ, quá {top.Docs.Max(d => d.DaysOverdue)} ngày). "
                    + "Gửi thư nhắc ở Tuổi nợ phải trả.", late.Count, amount, "ap/aging"));
            }
        });

        await Try("customer-prepay-overdue", async () =>
        {
            // Khách đã trả trước (dư Có 131) quá hạn mà mình chưa giao hàng / xuất hoá đơn — nhắc nội bộ (không gửi thư cho khách).
            var late = (await DebtEndpoints.AgingAsync(conn, companyId, "131", today, null)).Partners
                .Select(p => (P: p, Docs: p.PrepaidOverdue)).Where(x => x.Docs.Count > 0).ToList();
            if (late.Count > 0)
            {
                var amount = late.Sum(x => x.Docs.Sum(d => d.Amount));
                var top = late.MaxBy(x => x.Docs.Sum(d => d.Amount));
                items.Add(new("customer-prepay-overdue", "warn", $"{late.Count} khách hàng đã trả trước nhưng chưa được giao hàng / xuất hoá đơn quá hạn",
                    $"Tổng {Money(amount)} đ — nhiều nhất {top.P.PartnerName} ({Money(top.Docs.Sum(d => d.Amount))} đ, quá {top.Docs.Max(d => d.DaysOverdue)} ngày). "
                    + "Dịch vụ thu tiền trước phải lập hoá đơn ngay khi thu tiền. Đặt hạn riêng ở chi tiết Tuổi nợ phải thu.", late.Count, amount, "ar/aging"));
            }
        });

        await Try("lot-expiry", async () =>
        {
            // Lô hàng theo dõi hạn dùng còn tồn đã hết hạn / sắp hết hạn (số ngày báo trước: tuỳ chọn đơn vị).
            var warn = (await SystemExtraEndpoints.SettingsAsync(conn, companyId)).ExpiryWarnDays;
            var lots = (await TradeEndpoints.ExpiryLotsAsync(conn, companyId)).Where(l => l.Status(today, warn) is "expired" or "soon").ToList();
            if (lots.Count > 0)
            {
                var expired = lots.Where(l => l.Status(today, warn) == "expired").ToList();
                var first = lots.OrderBy(l => l.ExpiryDate).First();
                items.Add(new("lot-expiry", expired.Count > 0 ? "high" : "warn",
                    expired.Count > 0 ? $"{expired.Count} lô hàng đã hết hạn dùng còn tồn" + (lots.Count > expired.Count ? $", {lots.Count - expired.Count} lô sắp hết hạn" : "")
                                      : $"{lots.Count} lô hàng sắp hết hạn dùng trong {warn} ngày",
                    $"Sớm nhất: {first.ItemCode} lô {first.Lot} ở kho {first.WarehouseCode} — hạn {first.ExpiryDate:dd'/'MM'/'yyyy}, còn {first.Quantity:#,0.###} {first.Unit}. "
                    + "Ưu tiên xuất bán lô sắp hết hạn; lô hết hạn xử lý bằng phiếu xuất kho (huỷ) hoặc trả lại nhà cung cấp.",
                    lots.Count, lots.Sum(l => l.Value), "inventory/lot-expiry"));
            }
        });

        await Try("invoice-pending", async () =>
        {
            // Hàng về chưa có hoá đơn chờ quá 30 ngày (117): đòi hoá đơn người bán để kịp kê khai thuế đầu vào.
            var r = await conn.QuerySingleAsync<(int N, int Partners, decimal Net, DateTime? Oldest)>("""
                select count(*)::int, count(distinct v.partner_id)::int,
                       coalesce(sum((select coalesce(sum(t.net_vnd), 0) from trade_lines t where t.voucher_id = v.id)
                                    + (select coalesce(sum(c.amount), 0) from trade_costs c where c.voucher_id = v.id and (c.partner_id is null or c.partner_id = v.partner_id))), 0),
                       min(v.voucher_date)::timestamp
                from vouchers v where v.company_id = @companyId and v.voucher_type = 'MH' and v.invoice_later and v.invoice_receipt_id is null
                  and v.status = 'posted' and v.voucher_date < @limit::date
                """, new { companyId, limit = today.AddDays(-InvoiceReceiptEndpoints.RemindDays) });
            if (r.N > 0)
                items.Add(new("invoice-pending", r.Oldest < today.AddDays(-60) ? "high" : "warn",
                    $"{r.N} lần nhận hàng chưa có hoá đơn quá {InvoiceReceiptEndpoints.RemindDays} ngày",
                    $"{r.Partners} nhà cung cấp, tiền hàng {Money(r.Net)} đ — lâu nhất từ {Day(r.Oldest!.Value)}. Gửi thư đề nghị xuất hoá đơn ở Nhận hoá đơn.",
                    r.N, r.Net, "purchase/invoice-receipts"));
        });

        // Hoá đơn mua lệch đơn mua bị chặn thanh toán (154): cần người có quyền xem xét gỡ chặn hoặc sửa hoá đơn.
        await Try("payment-blocked", async () =>
        {
            var r = await conn.QuerySingleAsync<(int N, int Partners, decimal Amount)>($"""
                select count(*)::int, count(distinct v.partner_id)::int, coalesce(sum(v.total_amount_vnd), 0)
                from vouchers v where v.company_id = @companyId and v.voucher_type = 'MH' and {InvoiceMatchStore.BlockedSql}
                """, new { companyId });
            if (r.N > 0)
                items.Add(new("payment-blocked", "warn", $"{r.N} hoá đơn mua bị chặn thanh toán vì lệch đơn mua",
                    $"{r.Partners} nhà cung cấp, tổng {Money(r.Amount)} đ — xem các dòng lệch rồi sửa hoá đơn hoặc gỡ chặn ở Hoá đơn mua hàng.",
                    r.N, r.Amount, "purchase/invoices"));
        });

        await Try("ap-due", async () =>
        {
            var aging = await DebtEndpoints.AgingAsync(conn, companyId, "331", today, null);
            var docs = aging.Partners.SelectMany(p => p.Docs).Where(d => d.Remaining > 0 && d.DueDate <= today.AddDays(7)).ToList();
            if (docs.Count > 0)
            {
                var late = docs.Where(d => d.DueDate < today).ToList();
                items.Add(new("ap-due", late.Count > 0 ? "high" : "warn", $"{docs.Count} hoá đơn mua đến hạn trả trong 7 ngày",
                    (late.Count > 0 ? $"{late.Count} hoá đơn đã quá hạn ({Money(late.Sum(d => d.Remaining))} đ). " : "") + $"Tổng cần trả {Money(docs.Sum(d => d.Remaining))} đ.",
                    docs.Count, docs.Sum(d => d.Remaining), "ap/payment-proposal"));
            }
        });

        await Try("advance-overdue", async () =>
        {
            var aging = await DebtEndpoints.AgingAsync(conn, companyId, AdvanceEndpoints.DefaultAccount, today, null);
            var overdue = aging.Partners.Where(p => p.ByBucket.Skip(1).Sum() > 0).ToList();
            if (overdue.Count > 0)
            {
                var amount = overdue.Sum(p => p.ByBucket.Skip(1).Sum());
                var top = overdue.OrderByDescending(p => p.MaxDaysOverdue).ThenByDescending(p => p.ByBucket.Skip(1).Sum()).First();
                items.Add(new("advance-overdue", overdue.Any(p => p.MaxDaysOverdue > 30) ? "high" : "warn", $"{overdue.Count} nhân viên quá hạn hoàn ứng tạm ứng",
                    $"Tổng {Money(amount)} đ — lâu nhất {top.PartnerName} ({Money(top.ByBucket.Skip(1).Sum())} đ, quá {top.MaxDaysOverdue} ngày). "
                    + "Lập giấy thanh toán, thu hồi, trừ lương hoặc gửi thư nhắc ở Theo dõi tạm ứng.", overdue.Count, amount, "cash/advances"));
            }
        });

        await Try("tax", async () =>
        {
            var s = await SystemExtraEndpoints.SettingsAsync(conn, companyId);
            var quarterly = s.VatPeriod == "Q";
            var monthly = await TaxExtraEndpoints.MonthlyReturnsAsync(conn, companyId);
            var cal = TaxExtraEndpoints.Calendar(today.Year, quarterly, s.Holidays, monthly).Concat(TaxExtraEndpoints.Calendar(today.Year + 1, quarterly, s.Holidays, monthly))
                .Where(x => x.Due >= today && x.Due <= today.AddDays(10)).OrderBy(x => x.Due).ToList();
            if (cal.Count > 0)
                items.Add(new("tax", cal[0].Due <= today.AddDays(3) ? "high" : "warn", $"{cal.Count} hạn nộp thuế trong 10 ngày tới",
                    string.Join("; ", cal.Take(3).Select(x => $"{x.Title} — hạn {Day(x.Due)}")), cal.Count, null, "tax/calendar"));
        });

        await Try("bank-recon", async () =>
        {
            var r = await conn.QuerySingleAsync<(int Lines, int Statements)>("""
                select count(*)::int, count(distinct l.statement_id)::int from bank_statement_lines l join bank_statements s on s.id = l.statement_id
                where s.company_id = @companyId and l.voucher_id is null
                """, new { companyId });
            if (r.Lines > 0)
                items.Add(new("bank-recon", "warn", $"{r.Lines} giao dịch sao kê chưa khớp chứng từ", $"Ở {r.Statements} sao kê — khớp hoặc lập giấy báo có / nợ.",
                    r.Lines, null, "cash/bank-reconcile"));
        });

        await Try("cash-requests", async () =>
        {
            var r = await conn.QuerySingleAsync<(int Count, decimal Amount)>(
                "select count(*)::int, coalesce(sum(amount), 0) from cash_requests where company_id = @companyId and status in ('submitted', 'approved') and voucher_id is null",
                new { companyId });
            if (r.Count > 0)
                items.Add(new("cash-requests", "info", $"{r.Count} đề nghị thu / chi chờ duyệt hoặc chờ lập phiếu", $"Tổng {Money(r.Amount)} đ.", r.Count, r.Amount, "cash/requests"));
        });

        await Try("risky-purchases", async () =>
        {
            // Hoá đơn mua (MH) 6 tháng gần đây của NCC nằm trong danh sách rủi ro, lập từ ngày thông báo.
            var r = await conn.QuerySingleAsync<(int Count, decimal Vat)>("""
                select count(distinct v.id)::int, coalesce(sum(v.total_vat), 0) from vouchers v join partners p on p.id = v.partner_id
                where v.company_id = @companyId and v.voucher_type = 'MH' and v.status = 'posted' and v.voucher_date >= @today::date - 183
                  and exists(select 1 from risky_taxpayers k where k.company_id = v.company_id and k.is_active and erp_tax_match(k.tax_code, p.tax_code)
                             and coalesce(v.invoice_date, v.voucher_date) >= coalesce(k.effective_date, '1900-01-01'))
                """, new { companyId, today });
            if (r.Count > 0)
                items.Add(new("risky-purchases", "warn", $"{r.Count} hoá đơn mua của NCC có rủi ro về thuế",
                    $"6 tháng gần đây, thuế GTGT đầu vào {Money(r.Vat)} đ — kiểm tra hồ sơ trước khi kê khai khấu trừ.", r.Count, r.Vat, "tax/risky-purchases"));
        });

        static string Lower(string t) => t.Length == 0 ? t : char.ToLowerInvariant(t[0]) + t[1..];
        await Try("einvoice", async () =>
        {
            // Hoá đơn điện tử không hợp lệ / cần xử lý (lỗi, chờ kết quả lâu, chưa có mã, huỷ chưa thông báo 04/SS, nháp để lâu).
            var p = await EInvoiceMonitorEndpoints.ProblemsAsync(conn, companyId, DateTime.Now);
            if (p.Count > 0)
            {
                var errors = p.Count(x => x.Problem.Severity == "high");
                items.Add(new("einvoice", errors > 0 ? "high" : "info", $"{p.Count} hoá đơn điện tử cần xử lý",
                    string.Join("; ", p.GroupBy(x => x.Problem.Code).Select(g => $"{g.Count()} {Lower(g.First().Problem.Label.Split(" — ")[0])}")) + ".",
                    p.Count, null, "sales/einvoice-problems"));
            }
        });

        await Try("orders", async () =>
        {
            var r = await conn.QuerySingleAsync<int>("""
                select count(*)::int from orders where company_id = @companyId and kind = 'SO' and status = 'open' and delivery_date < @today::date
                """, new { companyId, today });
            if (r > 0)
                items.Add(new("orders", "warn", $"{r} đơn bán hàng quá ngày giao chưa hoàn thành", "Kiểm tra giao hàng, xuất hoá đơn ở Tình hình thực hiện đơn đặt hàng.",
                    r, null, "sales/order-progress"));
        });

        // Yêu cầu báo giá (260): tới hạn trả lời mà còn nhà cung cấp chưa báo giá, đề nghị vẫn chờ đặt mua.
        await Try("quote-requests", async () =>
        {
            var rows = (await conn.QueryAsync<(string No, string Partner)>($"""
                select o.order_no, p.name from quote_requests r join orders o on o.id = r.request_id join partners p on p.id = r.partner_id
                where r.company_id = @companyId and o.status = 'open' and r.reply_by <= @today::date and {QuoteRequestEndpoints.WaitingSql} order by r.reply_by, o.order_no, p.name
                """, new { companyId, today })).ToList();
            if (rows.Count == 0) return;
            items.Add(new("quote-requests", "warn", $"{rows.Count} yêu cầu báo giá đến hạn chưa có trả lời",
                $"{string.Join("; ", rows.Take(5).Select(r => $"{r.No}: {r.Partner}"))}{(rows.Count > 5 ? "…" : "")}. Hỏi lại hoặc ghi từ chối ở Đề nghị mua hàng › Hỏi giá NCC.", rows.Count, null, "purchase/requests"));
        });

        // Khả năng đáp ứng (156): dòng đơn bán có hạn giao trong N ngày tới (cả đã quá hạn) mà hàng hiện có + sắp về không đủ giao đúng hạn.
        await Try("sales-shortage", async () =>
        {
            var s = await SystemExtraEndpoints.SettingsAsync(conn, companyId);
            if (!s.AtpCheck) return;
            var rows = (await AvailabilityEndpoints.SalesOrderRowsAsync(conn, companyId, today))
                .Where(r => r.State != "ok" && r.Line.DueDate <= today.AddDays(s.AtpWarnDays)).ToList();
            if (rows.Count == 0) return;
            var none = rows.Count(r => r.State == "none");
            var move = rows.Count(r => r.State == "transfer");
            items.Add(new("sales-shortage", none > 0 ? "high" : "warn", $"{rows.Count} dòng đơn bán không đủ hàng giao đúng hạn",
                $"{rows.Select(r => r.Line.OrderId).Distinct().Count()} đơn, {rows.Select(r => r.Line.ItemId).Distinct().Count()} mặt hàng, hạn giao đến "
                + $"{today.AddDays(s.AtpWarnDays):dd'/'MM'/'yyyy}" + (none > 0 ? $"; {none} dòng chưa có nguồn hàng (cần đặt mua / sản xuất)." : rows.Count > move ? " — hàng về sau ngày giao." : ".")
                + (move > 0 ? $" {move} dòng cả đơn vị đủ nhưng kho xuất thiếu: cần chuyển kho." : "")
                + " Xem ở Khả năng đáp ứng đơn bán.", rows.Count, null, "sales/availability"));
        });

        // Sổ thông báo của cơ quan thuế (179): thông báo phải xử lý (01/TB-RSĐT hạn 02 ngày, 01/TB-BSTT-NNT theo hạn ghi trên thông báo, 01/TB-KTT) và kết quả
        // không tiếp nhận / không chấp nhận chưa xử lý.
        await Try("einvoice-tax-notice", async () =>
        {
            var o = await EInvoiceTaxNoticeEndpoints.OpenAsync(conn, companyId, today);
            if (o.Open == 0) return;
            items.Add(new("einvoice-tax-notice", o.Overdue > 0 ? "high" : "warn", $"{o.Open} thông báo của cơ quan thuế về hoá đơn chưa xử lý",
                (o.Overdue > 0 ? $"{o.Overdue} thông báo quá hạn; " : "") + (o.NextDue is DateTime nd ? $"hạn gần nhất {Day(nd)}; " : "") + $"mẫu: {o.Forms}."
                + " Xem ở Hoá đơn › Sổ thông báo của cơ quan thuế.", o.Open, null, "invoice/tax-notices"));
        });

        // Chiết khấu thương mại theo doanh số (157): kỳ đã kết thúc chưa quyết toán (kể cả kỳ không đạt bậc — chốt kỳ không có chiết khấu).
        await Try("rebate-settle", async () =>
        {
            var due = await RebateEndpoints.DueAsync(conn, companyId, today);
            if (due.Count == 0) return;
            var oldest = due.Min(d => d.To);
            var sale = due.Count(d => d.Side == "sale");
            items.Add(new("rebate-settle", oldest < today.AddDays(-30) ? "high" : "warn", $"{due.Count} kỳ chiết khấu thương mại theo doanh số chưa quyết toán",
                $"{sale} kỳ bên bán, {due.Count - sale} kỳ bên mua; kỳ cũ nhất kết thúc ngày {Day(oldest)} ({string.Join(", ", due.Select(d => d.Code).Distinct().Take(5))})."
                + " Quyết toán (hoặc chốt kỳ không đạt) ở Chiết khấu thương mại theo doanh số.", due.Count, null, sale > 0 ? "sales/rebates" : "purchase/rebates"));
        });

        // Kiểm tra chất lượng khi nhập (158): hàng chờ kiểm (đang khoá, chưa xuất được), hàng không đạt chưa xử lý.
        await Try("qc-pending", async () =>
        {
            var r = await conn.QuerySingleAsync<(int Pending, DateTime? Oldest, int Open)>("""
                select (select count(*) from qc_inspections where company_id = @companyId and status = 'pending' and voucher_id is not null)::int,
                       (select min(receipt_date) from qc_inspections where company_id = @companyId and status = 'pending' and voucher_id is not null)::timestamp,
                       (select count(*) from (select inspection_id from qc_hold_moves where company_id = @companyId and stage = 'rejected'
                                              group by inspection_id having sum(qty) > 0) x)::int
                """, new { companyId });
            if (r.Pending > 0)
                items.Add(new("qc-pending", "warn", $"{r.Pending} phiếu nhập đang chờ kiểm tra chất lượng",
                    $"Hàng chờ kiểm đang khoá, chưa xuất / bán được; phiếu cũ nhất nhập ngày {Day(r.Oldest!.Value)}. Ghi kết quả, kết luận ở Kiểm tra chất lượng khi nhập.",
                    r.Pending, null, "inventory/quality"));
            if (r.Open > 0)
                items.Add(new("qc-rejected", "warn", $"{r.Open} phiếu kiểm còn hàng không đạt chưa xử lý",
                    "Hàng không đạt đang khoá — xử lý (trả nhà cung cấp, nhận có điều kiện, xuất huỷ hoặc chuyển kho hàng lỗi) ở Kiểm tra chất lượng khi nhập.",
                    r.Open, null, "inventory/quality"));
        });

        // Điều hành xưởng (274): gọi hỗ trợ chờ lâu, dừng máy chưa ghi lý do.
        await Try("shopfloor", async () =>
        {
            if (!await ShopfloorStore.OnAsync(conn, null, companyId)) return;
            var r = await conn.QuerySingleAsync<(int Andon, int NoReason)>("""
                select (select count(*) from shopfloor_andon where company_id = @companyId and done_at is null and accepted_at is null and called_at < now() - interval '10 minutes')::int,
                       (select count(*) from shopfloor_downtimes where company_id = @companyId and reason_id is null and started_at > now() - interval '30 days')::int
                """, new { companyId });
            if (r.Andon > 0) items.Add(new("andon-wait", "high", $"{r.Andon} lời gọi hỗ trợ ở xưởng chờ quá 10 phút", "Chưa ai nhận. Mở Điều hành xưởng, thẻ Gọi hỗ trợ.", r.Andon, null, "costing/shopfloor"));
            // Đợt 2 (275): khuôn gần hết tuổi thọ, sản lượng chưa xác nhận quá 3 ngày, gửi HRM lỗi.
            var m = await conn.QuerySingleAsync<(int Mold, int Draft, int HrmErr)>("""
                select (select count(*) from fixed_assets f where f.company_id = @companyId and f.mold_life is not null and f.disposal_date is null
                          and coalesce((select sum(x.shots) from production_report_tools x where x.asset_id = f.id), 0) >= f.mold_life * f.mold_warn_pct / 100.0)::int,
                       (select count(*) from production_report_workers w join production_operation_reports p on p.id = w.report_id join production_orders o on o.id = p.order_id
                          where o.company_id = @companyId and w.status = 'draft' and w.work_date < current_date - 3)::int,
                       (select count(*) from production_report_workers w join production_operation_reports p on p.id = w.report_id join production_orders o on o.id = p.order_id
                          where o.company_id = @companyId and w.send_error is not null)::int
                """, new { companyId });
            // Kết nối máy (277): máy mất tín hiệu, bộ thu có dòng bị cách ly hoặc bị bỏ vì hàng đợi đầy, chứng thư OPC UA chờ tin cậy.
            var mc = await conn.QuerySingleAsync<(int Offline, int Gw)>("""
                select (select count(*) from machine_links l where l.company_id = @companyId and l.is_active and coalesce(l.last_data_at < now() - make_interval(secs => l.offline_seconds), true))::int,
                       (select count(*) from machine_gateways g where g.company_id = @companyId and g.is_active and (coalesce(g.quarantined, 0) > 0 or coalesce(g.dropped, 0) > 0 or jsonb_array_length(coalesce(g.rejected_certs, '[]')) > 0))::int
                """, new { companyId });
            if (mc.Offline > 0) items.Add(new("machine-offline", "warn", $"{mc.Offline} máy mất tín hiệu", "Bộ thu không gửi số liệu của máy: kiểm tra máy, mạng, bộ thu ở Điều hành xưởng, thẻ Kết nối máy.", mc.Offline, null, "costing/shopfloor"));
            if (mc.Gw > 0) items.Add(new("gateway-attention", "warn", $"{mc.Gw} bộ thu cần xem", "Có số liệu bị cách ly, bị bỏ vì hàng đợi đầy, hoặc chứng thư máy chủ OPC UA chờ tin cậy.", mc.Gw, null, "costing/shopfloor"));
            if (m.Mold > 0) items.Add(new("mold-life", "warn", $"{m.Mold} khuôn sắp hết hoặc đã quá tuổi thọ", "Chuẩn bị khuôn thay. Xem ở Điều hành xưởng, thẻ Khuôn, chỉ số máy.", m.Mold, null, "costing/shopfloor"));
            if (m.Draft > 0) items.Add(new("output-draft", "info", $"{m.Draft} dòng sản lượng công nhân chưa xác nhận quá 3 ngày", "Tổ trưởng xác nhận ở Sản lượng công nhân để còn chốt tháng.", m.Draft, null, "costing/worker-output"));
            if (m.HrmErr > 0) items.Add(new("output-hrm-error", "warn", $"{m.HrmErr} dòng sản lượng gửi HRM bị lỗi", "Xem lỗi ở Sản lượng công nhân, sửa rồi gửi lại.", m.HrmErr, null, "costing/worker-output"));
            if (r.NoReason > 0) items.Add(new("downtime-noreason", "warn", $"{r.NoReason} lần dừng máy chưa ghi lý do", "Không có lý do thì không biết tổn thất lớn nhất ở đâu. Ghi ở Điều hành xưởng, thẻ Dừng máy.", r.NoReason, null, "costing/shopfloor"));
        });

        // Kiểm công đoạn, trước khi giao, phiếu không phù hợp (272).
        await Try("quality-checks", async () =>
        {
            var r = await conn.QuerySingleAsync<(int Op, int Delivery, int Late)>("""
                select (select count(*) from qc_checks where company_id = @companyId and status = 'pending' and kind = 'op')::int, (select count(*) from qc_checks where company_id = @companyId and status = 'pending' and kind = 'delivery')::int,
                       (select count(distinct n.id) from ncrs n join ncr_actions a on a.ncr_id = n.id where n.company_id = @companyId and n.status = 'open' and a.done_date is null and a.due_date < @today::date)::int
                """, new { companyId, today });
            if (r.Op > 0) items.Add(new("qc-op", "warn", $"{r.Op} lần báo cáo công đoạn chờ kiểm", "Chưa kiểm đạt thì công đoạn sau chưa báo cáo được.", r.Op, null, "inventory/quality-checks"));
            if (r.Delivery > 0) items.Add(new("qc-delivery", "warn", $"{r.Delivery} phiếu giao chờ kiểm", "Chưa kiểm đạt thì chưa ghi sổ phiếu giao được.", r.Delivery, null, "inventory/quality-checks"));
            if (r.Late > 0) items.Add(new("ncr-late", "warn", $"{r.Late} phiếu không phù hợp có việc quá hạn", "Nhắc người làm hoặc ghi việc đã xong.", r.Late, null, "inventory/ncr"));
        });

        // Điểm bất thường trên biểu đồ kiểm soát chưa ghi nguyên nhân, hành động khắc phục (284).
        await Try("spc-signals", async () =>
        {
            var n = await conn.ExecuteScalarAsync<int>("select count(*)::int from qc_spc_signals where company_id = @companyId and status = 'open'", new { companyId });
            if (n > 0) items.Add(new("spc-open", "warn", $"{n} điểm bất thường trên biểu đồ kiểm soát chưa xử lý", "Tìm nguyên nhân, ghi hành động khắc phục rồi đóng.", n, null, "inventory/spc"));
        });

        // Thu hồi sản phẩm (159): hồ sơ đang mở còn khách chưa liên hệ / chưa thu hồi xong.
        await Try("lot-recalls", async () =>
        {
            var r = await conn.QuerySingleAsync<(int Recalls, int Pending, int Notified, DateTime? Oldest)>("""
                select count(distinct r.id)::int, count(c.id) filter (where c.status = 'pending')::int, count(c.id) filter (where c.status = 'notified')::int,
                       min(r.recall_date)::timestamp
                from lot_recalls r join lot_recall_customers c on c.recall_id = r.id and c.status in ('pending', 'notified')
                where r.company_id = @companyId and r.status = 'open'
                """, new { companyId });
            if (r.Recalls > 0)
                items.Add(new("lot-recalls", "high", $"{r.Recalls} hồ sơ thu hồi sản phẩm còn khách chưa thu hồi xong",
                    $"{r.Pending} lần bán chưa liên hệ khách, {r.Notified} đã thông báo chưa thu hồi; hồ sơ cũ nhất lập ngày {Day(r.Oldest!.Value)}. "
                    + "Cập nhật tiến độ ở Thu hồi sản phẩm.", r.Pending + r.Notified, null, "inventory/recalls"));
        });

        // Bảo trì thiết bị (160): kế hoạch quá hạn / sắp đến hạn (theo ngày hoặc chỉ số) chưa lập lệnh, lệnh quá ngày dự kiến chưa hoàn thành,
        // lệnh đã hoàn thành mà chi phí chứng từ gắn lệnh thay đổi sau đó (vd tính lại giá xuất kho) — chênh lệch còn nằm trên TK tập hợp.
        await Try("maintenance-plans", async () =>
        {
            var plans = await MaintenanceEndpoints.PlansAsync(conn, companyId, today);
            var (late, soon) = (plans.Count(p => p.State == "overdue"), plans.Count(p => p.State == "due"));
            if (late + soon > 0)
                items.Add(new("maintenance-plans", late > 0 ? "high" : "warn",
                    late > 0 ? $"{late} kế hoạch bảo trì quá hạn" + (soon > 0 ? $", {soon} sắp đến hạn" : "") : $"{soon} kế hoạch bảo trì sắp đến hạn",
                    "Chưa lập lệnh: " + string.Join(", ", plans.Where(p => p.State is "overdue" or "due").Take(5).Select(p => $"{p.Code} ({p.AssetCode})"))
                    + " — lập lệnh từ kế hoạch ở Bảo trì thiết bị.", late + soon, null, "assets/maintenance"));
        });

        await Try("maintenance-orders", async () =>
        {
            var r = await conn.QuerySingleAsync<(int Late, DateTime? Oldest)>("""
                select count(*)::int, min(coalesce(planned_date, order_date))::timestamp from maintenance_orders
                where company_id = @companyId and status = 'open' and coalesce(planned_date, order_date) < @today::date
                """, new { companyId, today });
            if (r.Late > 0)
                items.Add(new("maintenance-orders", "warn", $"{r.Late} lệnh bảo trì quá ngày dự kiến chưa hoàn thành",
                    $"Ngày dự kiến sớm nhất {Day(r.Oldest!.Value)} — ghi chi phí, hoàn thành hoặc huỷ lệnh ở Bảo trì thiết bị.", r.Late, null, "assets/maintenance"));
            var drift = await conn.QueryAsync<(string No, decimal Diff)>("""
                select o.order_no, coalesce((select sum(l.debit - l.credit) from vouchers v join ledger_entries l on l.voucher_id = v.id
                                    where v.maintenance_order_id = o.id and v.status = 'posted'
                                      and l.account like (case when o.kind = 'routine' then o.expense_account else o.wip_account end) || '%'), 0)
                       + coalesce((select sum(c.amount) from maintenance_order_costs c where c.order_id = o.id), 0) - o.actual_cost
                from maintenance_orders o
                where o.company_id = @companyId and o.status = 'done' and o.kind <> 'routine'
                """, new { companyId });
            var changed = drift.Where(d => d.Diff != 0).ToList();
            if (changed.Count > 0)
                items.Add(new("maintenance-drift", "high", $"{changed.Count} lệnh sửa chữa lớn / nâng cấp có chi phí thay đổi sau khi hoàn thành",
                    "Chứng từ gắn lệnh đổi giá trị (vd tính lại giá xuất kho): " + string.Join(", ", changed.Take(5).Select(d => $"{d.No} ({d.Diff:#,##0})"))
                    + " — huỷ hoàn thành rồi hoàn thành lại để kết chuyển đúng.", changed.Count, changed.Sum(d => d.Diff), "assets/maintenance"));
        });

        // Gia công ngoài (161): lệnh quá ngày phải trả còn thành phẩm chưa nhận; lệnh đã nhận đủ thành phẩm chưa quyết toán NVL còn ở bên gia công.
        // Hoá đơn phí gia công chưa nhận hoá đơn nằm trong mục hoá đơn mua chưa nhận hoá đơn (117).
        await Try("subcontract-orders", async () =>
        {
            var r = await conn.QuerySingleAsync<(int Late, DateTime? Oldest, int Done)>("""
                with o as (
                    select o.id, o.due_date,
                           bool_and(l.quantity <= coalesce((select sum(rl.quantity) from subcontract_receipt_lines rl where rl.order_line_id = l.id), 0)) as is_full
                    from subcontract_orders o join subcontract_order_lines l on l.order_id = o.id
                    where o.company_id = @companyId and o.status = 'open' group by o.id, o.due_date
                )
                select count(*) filter (where not is_full and due_date < @today::date)::int, min(due_date) filter (where not is_full and due_date < @today::date)::timestamp,
                       count(*) filter (where is_full)::int
                from o
                """, new { companyId, today });
            if (r.Late > 0)
                items.Add(new("subcontract-late", "warn", $"{r.Late} lệnh gia công quá ngày phải trả còn thành phẩm chưa nhận",
                    $"Ngày phải trả sớm nhất {Day(r.Oldest!.Value)} — đôn đốc bên gia công, ghi lần nhận thành phẩm ở Gia công ngoài.", r.Late, null, "inventory/subcontract"));
            if (r.Done > 0)
                items.Add(new("subcontract-settle", "info", $"{r.Done} lệnh gia công đã nhận đủ thành phẩm chưa quyết toán",
                    "Quyết toán NVL còn ở bên gia công (nhận lại kho / bắt bồi thường / tính vào giá thành) để đóng lệnh ở Gia công ngoài.", r.Done, null, "inventory/subcontract"));
        });

        // Công đoạn sản xuất (162): công đoạn quá ngày kết thúc theo lịch chưa xong; trung tâm quá tải trong số ngày xét (tuỳ chọn năng lực).
        // Bảng định mức hải quan còn nháp gần hết hạn nộp (264): ngày thứ 90 kể từ ngày kết thúc năm tài chính.
        await Try("customs-norms", async () =>
        {
            foreach (var (from, to) in await conn.QueryAsync<(DateTime, DateTime)>(
                "select from_date::timestamp, to_date::timestamp from customs_norm_reports where company_id = @companyId and status = 'draft' and to_date + 60 <= @today::date order by to_date", new { companyId, today }))
            {
                var due = CustomsNorms.Deadline(to);
                items.Add(new("customs-norm-due", due < today ? "high" : "warn", $"Định mức hải quan kỳ {Day(from)} – {Day(to)} chưa chốt", $"Hạn nộp báo cáo quyết toán cho hải quan: {Day(due)}.", 1, null, "costing/customs-norms"));
            }
        });

        // Báo cáo quyết toán nhập - xuất - tồn còn nháp gần hết hạn nộp (290).
        await Try("customs-settlements", async () =>
        {
            foreach (var (kind, from, to) in await conn.QueryAsync<(string, DateTime, DateTime)>(
                "select kind, from_date::timestamp, to_date::timestamp from customs_settlements where company_id = @companyId and status = 'draft' and to_date + 60 <= @today::date order by to_date, kind", new { companyId, today }))
            {
                var due = CustomsSettlement.Deadline(to);
                items.Add(new("customs-settlement-due", due < today ? "high" : "warn", $"Quyết toán hải quan ({CustomsSettlement.KindName(kind).ToLowerInvariant()}) kỳ {Day(from)} – {Day(to)} chưa chốt",
                    $"Hạn nộp báo cáo quyết toán cho hải quan: {Day(due)}.", 1, null, "costing/customs-settlement"));
            }
        });

        // Định mức chờ duyệt, bị trả lại (263).
        await Try("bom-approval", async () =>
        {
            var (wait, back) = await conn.QuerySingleAsync<(int, int)>("""
                select (count(*) filter (where v.reject_note is null))::int, (count(*) filter (where v.reject_note is not null))::int
                from bom_versions v where v.company_id = @companyId and v.status = 'draft'
                """, new { companyId });
            if (wait > 0)
                items.Add(new("bom-approve", "warn", $"{wait} định mức chờ duyệt", "Xem thay đổi so với bản đang dùng rồi duyệt hoặc trả lại.", wait, null, "costing/boms"));
            if (back > 0)
                items.Add(new("bom-rejected", "warn", $"{back} định mức bị trả lại", "Xem lý do, sửa và lưu lại để gửi duyệt.", back, null, "costing/boms"));
        });

        // Kế hoạch sản xuất (267): chờ duyệt, bị trả lại; kỳ đã bắt đầu mà chưa ra lệnh đủ.
        await Try("production-plan", async () =>
        {
            var (wait, back) = await conn.QuerySingleAsync<(int, int)>("""
                select (count(*) filter (where status = 'pending'))::int, (count(*) filter (where status = 'draft' and reject_note is not null))::int
                from production_plan_versions where company_id = @companyId
                """, new { companyId });
            if (wait > 0) items.Add(new("plan-approve", "warn", $"{wait} kế hoạch sản xuất chờ duyệt", "Xem số sản xuất, tồn cuối kỳ, tải máy rồi duyệt hoặc trả lại.", wait, null, "costing/production-plan"));
            if (back > 0) items.Add(new("plan-rejected", "warn", $"{back} kế hoạch sản xuất bị trả lại", "Xem lý do, sửa rồi chốt lại.", back, null, "costing/production-plan"));
            var plans = await ProductionPlanStore.ActiveAsync(conn, null, companyId, today, today, null);
            if (plans.Cells.Count > 0)
                items.Add(new("plan-order", "info", $"{plans.Cells.Count} mặt hàng trong kỳ kế hoạch này chưa ra lệnh đủ", "Kỳ đã bắt đầu: ra lệnh sản xuất từ ô kế hoạch, hoặc sửa kế hoạch.", plans.Cells.Count, null, "costing/production-plan"));
        });

        // Nhận gia công (271): khách hẹn giao vật tư mà chưa đủ; quá ngày giao; giao rồi chưa lập hoá đơn.
        await Try("toll", async () =>
        {
            if (!await TollStore.OnAsync(conn, null, companyId)) return;
            var open = (await conn.QueryAsync<(int Id, DateTime? Due, DateTime? Material)>("select id, due_date::timestamp, material_date::timestamp from toll_orders where company_id = @companyId and status = 'open'", new { companyId })).ToList();
            if (open.Count == 0) return;
            var lines = (await TollStore.LinesAsync(conn, null, open.Select(o => o.Id).ToArray())).ToLookup(l => l.OrderId);
            var late = open.Count(o => o.Due < today && lines[o.Id].Any(l => l.Delivered < l.Quantity));
            if (late > 0) items.Add(new("toll-late", "warn", $"{late} đơn nhận gia công quá ngày giao", "Giao sản phẩm hoặc thống nhất lại ngày giao với khách.", late, null, "costing/toll-orders"));
            var bill = open.Count(o => lines[o.Id].Any(l => l.ToInvoice > 0));
            if (bill > 0) items.Add(new("toll-invoice", "info", $"{bill} đơn nhận gia công đã giao chưa lập hoá đơn", "Mở đơn, bấm Lập hoá đơn tiền công.", bill, null, "costing/toll-orders"));
            var starts = (await conn.QueryAsync<(int Id, DateTime Date)>("select id, order_date::timestamp from production_orders where company_id = @companyId and status = 'open' and toll_order_id is not null", new { companyId })).ToDictionary(o => o.Id, o => o.Date);
            var miss = (await TollStore.ShortagesAsync(conn, null, companyId, starts)).Where(s => s.Expected is null || s.Expected < today).Select(s => s.TollOrderId).Distinct().Count();
            if (miss > 0) items.Add(new("toll-material", "warn", $"{miss} đơn nhận gia công thiếu vật tư khách giao", "Lệnh sản xuất đã lập mà khách chưa giao đủ, đã quá ngày hẹn hoặc chưa hẹn ngày.", miss, null, "costing/toll-orders"));
        });

        // Lệnh sản xuất đã làm xong mà chưa kết thúc (người dùng chọn 18/12/2026: kết thúc tay, có nhắc). Xong = mọi dòng thành phẩm: công đoạn cuối
        // đã kết thúc hoặc đạt + hỏng đủ số kế hoạch; dòng không có công đoạn: báo hoàn thành đủ. Kết thúc rồi thì không nhận thêm phiếu xuất, hoàn thành.
        await Try("production-done", async () =>
        {
            var done = (await conn.QueryAsync<string>("""
                select o.code from production_orders o
                where o.company_id = @companyId and o.status = 'open'
                  and exists(select 1 from production_order_lines l where l.order_id = o.id)
                  and not exists(
                      select 1 from production_order_lines l
                      left join lateral (select p.id, p.closed from production_order_operations p where p.line_id = l.id order by p.seq desc limit 1) lo on true
                      where l.order_id = o.id and not (
                          case when lo.id is not null
                               then lo.closed or l.quantity <= coalesce((select sum(r.good_qty + r.scrap_qty) from production_operation_reports r where r.operation_id = lo.id), 0)
                               else l.quantity <= coalesce((select sum(c.quantity) from production_completions c where c.line_id = l.id), 0) end))
                order by o.order_date, o.code
                """, new { companyId })).ToList();
            if (done.Count > 0)
                items.Add(new("production-order-finished", "info", $"{done.Count} lệnh sản xuất đã làm xong chưa kết thúc",
                    string.Join(", ", done.Take(5)) + (done.Count > 5 ? $", … (+{done.Count - 5})" : "")
                    + " — xuất thêm / nhập lại NVL thừa, thu hồi phế liệu nếu còn, rồi Kết thúc lệnh ở Lệnh sản xuất.", done.Count, null, "costing/production-orders"));
        });

        await Try("production-ops", async () =>
        {
            var late = await conn.QuerySingleAsync<(int Count, DateTime? Oldest)>("""
                select count(*)::int, min(p.end_date)::timestamp
                from production_order_operations p join production_orders o on o.id = p.order_id join production_order_lines l on l.id = p.line_id
                where o.company_id = @companyId and o.status = 'open' and not p.closed and p.end_date < @today::date
                  and l.quantity > coalesce((select sum(r.good_qty + r.scrap_qty) from production_operation_reports r where r.operation_id = p.id), 0)
                """, new { companyId, today });
            if (late.Count > 0)
                items.Add(new("production-op-late", "warn", $"{late.Count} công đoạn sản xuất quá ngày kết thúc theo lịch chưa xong",
                    $"Ngày kết thúc sớm nhất {Day(late.Oldest!.Value)} — báo cáo công đoạn, dời lịch hoặc kết thúc công đoạn ở Công đoạn & năng lực.", late.Count, null,
                    "costing/operations"));
            var horizon = await RoutingEndpoints.HorizonAsync(conn, null, companyId);
            var (rows, cals) = await RoutingStore.LoadAsync(conn, null, companyId, today, today.AddDays(horizon - 1), null, false);
            var over = rows.GroupBy(r => r.WorkCenterId).Select(g => (Wc: g.Key, Days: g.SelectMany(r => r.Days).GroupBy(kv => kv.Key)
                    .Count(d => d.Sum(kv => kv.Value) > cals[g.Key].Capacity(d.Key))))
                .Where(x => x.Days > 0).ToList();
            if (over.Count > 0)
                items.Add(new("work-center-overload", "warn", $"{over.Count} trung tâm công việc quá tải trong {horizon} ngày tới",
                    string.Join(", ", over.Select(x => $"{cals[x.Wc].Spec.Code} ({x.Days} ngày)")) + " — dời lịch công đoạn, thêm ca / ngày làm việc ở Công đoạn & năng lực.",
                    over.Count, null, "costing/operations"));
            // Làm thêm giờ (298): lần làm thêm từ hôm nay tới 31 ngày tới vượt giới hạn luật (ngày, ngày nghỉ, tháng, năm — cộng dồn từ đầu năm).
            var otCenters = (await conn.QueryAsync<int>(
                "select distinct work_center_id from work_center_overtime where company_id = @companyId and day between @today::date and @to::date",
                new { companyId, today, to = today.AddDays(31) })).ToArray();
            if (otCenters.Length > 0)
            {
                var (_, warns) = await OvertimeEndpoints.WarningsAsync(conn, null, companyId, otCenters, today, today.AddDays(31));
                if (warns.Count > 0)
                    items.Add(new("overtime-limit", "warn", $"{warns.Count} cảnh báo làm thêm giờ vượt giới hạn trong 31 ngày tới",
                        string.Join("; ", warns.Take(3).Select(x => x.TrimEnd('.'))) + (warns.Count > 3 ? $"; … (+{warns.Count - 3})" : "") + " — xem ở Công đoạn & năng lực, thẻ Làm thêm giờ.",
                        warns.Count, null, "costing/operations"));
            }
        });

        // Danh mục khoá sổ (163): tháng chưa sinh danh mục mà việc sớm nhất sắp / đã đến hạn; việc quá hạn, sắp đến hạn, chờ duyệt, chưa phân công
        // (chỉ tháng chưa khoá sổ). Trạng thái việc gắn nghiệp vụ / mục kiểm tra cập nhật khi mở danh mục hoặc khi khoá sổ.
        await Try("close-checklist", async () =>
        {
            var settings = await CloseChecklistEndpoints.SettingsAsync(conn, null, companyId);
            var soon = today.AddDays(settings.RemindDays);
            var tpls = (await conn.QueryAsync<(string Frequency, string DueMode, int DueOffset, int? DueDay, int DueMonths)>(
                "select frequency, due_mode, due_offset, due_day, due_months from close_task_templates where company_id = @companyId and is_active",
                new { companyId })).ToList();
            if (tpls.Count > 0)
            {
                var cal = await CloseChecklistEndpoints.CalendarAsync(conn, null, companyId);
                var missing = new List<(DateTime Month, DateTime Due)>();
                foreach (var m in new[] { new DateTime(today.Year, today.Month, 1).AddMonths(-1), new DateTime(today.Year, today.Month, 1) })
                {
                    var applies = tpls.Where(t => CloseChecklist.Applies(t.Frequency, m.Month)).ToList();
                    if (applies.Count == 0) continue;
                    var exists = await conn.ExecuteScalarAsync<bool>("""
                        select exists(select 1 from close_checklists where company_id = @companyId and year = @y and month = @m)
                            or exists(select 1 from fiscal_periods where company_id = @companyId and year = @y and month = @m and is_locked)
                        """, new { companyId, y = m.Year, m = m.Month });
                    if (exists) continue;
                    var due = applies.Min(t => CloseChecklist.DueDate(new CloseDueRule(t.DueMode, t.DueOffset, t.DueDay, t.DueMonths), m.Year, m.Month, cal));
                    if (due <= soon) missing.Add((m, due));
                }
                if (missing.Count > 0)
                    items.Add(new("close-checklist-missing", missing.Any(x => x.Due < today) ? "warn" : "info",
                        "Chưa sinh danh mục khoá sổ " + string.Join(", ", missing.Select(x => $"tháng {x.Month:MM'/'yyyy}")),
                        $"Việc sớm nhất đến hạn ngày {Day(missing.Min(x => x.Due))} — sinh danh mục từ mẫu ở Danh mục khoá sổ.", missing.Count, null,
                        "gl/close-checklist"));
            }
            var r = await conn.QuerySingleAsync<(int Overdue, DateTime? Oldest, int Soon, int Review, int Unassigned)>("""
                select count(*) filter (where t.status not in ('done', 'na') and t.due_date < @today::date)::int,
                       min(t.due_date) filter (where t.status not in ('done', 'na') and t.due_date < @today::date)::timestamp,
                       count(*) filter (where t.status in ('todo', 'in_progress') and t.due_date between @today::date and @soon::date)::int,
                       count(*) filter (where t.status = 'review')::int,
                       count(*) filter (where t.status not in ('done', 'na') and t.owner_user_id is null)::int
                from close_tasks t
                where t.company_id = @companyId
                  and not exists(select 1 from fiscal_periods f where f.company_id = t.company_id and f.year = t.year and f.month = t.month and f.is_locked)
                """, new { companyId, today, soon });
            if (r.Overdue > 0)
                items.Add(new("close-task-overdue", "warn", $"{r.Overdue} việc khoá sổ quá hạn", $"Hạn sớm nhất ngày {Day(r.Oldest!.Value)} — xem Danh mục khoá sổ.",
                    r.Overdue, null, "gl/close-checklist"));
            if (r.Soon > 0)
                items.Add(new("close-task-due-soon", "info", $"{r.Soon} việc khoá sổ đến hạn trong {settings.RemindDays} ngày tới",
                    "Người phụ trách bắt đầu / hoàn thành việc ở Danh mục khoá sổ.", r.Soon, null, "gl/close-checklist"));
            if (r.Review > 0)
                items.Add(new("close-task-review", "info", $"{r.Review} việc khoá sổ chờ duyệt", "Người duyệt xem bằng chứng, duyệt hoặc trả lại ở Danh mục khoá sổ.",
                    r.Review, null, "gl/close-checklist"));
            if (r.Unassigned > 0)
                items.Add(new("close-task-unassigned", "warn", $"{r.Unassigned} việc khoá sổ chưa phân công", "Chọn người phụ trách ở Danh mục khoá sổ (hoặc ở mẫu việc).",
                    r.Unassigned, null, "gl/close-checklist"));
        });

        // Hợp đồng xây dựng (168): có chi phí phát sinh sau kỳ ghi nhận cuối mà chưa ghi nhận doanh thu / giá vốn đến cuối tháng trước.
        await Try("construction", async () =>
        {
            var prevEnd = new DateTime(today.Year, today.Month, 1).AddDays(-1);
            var due = await ConstructionEndpoints.DueAsync(conn, companyId, prevEnd);
            if (due.Count > 0)
                items.Add(new("construction-period", "warn", $"{due.Count} hợp đồng xây dựng chưa ghi nhận doanh thu, chi phí đến {Day(prevEnd)}",
                    string.Join(", ", due.Take(5).Select(d => d.Code + (d.Last is { } l ? $" (đến {Day(l)})" : " (chưa ghi nhận)"))) + (due.Count > 5 ? "…" : "")
                    + " — ghi nhận theo phần công việc hoàn thành (VAS 15).", due.Count, null, "project/construction"));
        });

        // Chứng thư số (171): chứng thư trên tờ khai 01/ĐKTĐ-HĐĐT được chấp nhận gần nhất sắp / đã hết hạn — số ngày báo trước là tham số đơn vị.
        await Try("einvoice-cert", async () =>
        {
            var certs = await EInvoiceService.ExpiringCertsAsync(conn, companyId, today);
            if (certs.Count > 0)
            {
                var expired = certs.Count(c => c.To.Date < today);
                items.Add(new("einvoice-cert", expired > 0 ? "high" : "warn",
                    expired > 0 ? $"{expired} chứng thư số đã hết hạn" + (certs.Count > expired ? $", {certs.Count - expired} sắp hết hạn" : "") : $"{certs.Count} chứng thư số sắp hết hạn",
                    string.Join(", ", certs.Take(5).Select(c => $"{c.Serial} ({c.Issuer}) đến {Day(c.To)}")) + (certs.Count > 5 ? "…" : "")
                    + " — gia hạn / đổi chứng thư rồi lập tờ khai thay đổi thông tin sử dụng hoá đơn điện tử (01/ĐKTĐ-HĐĐT).",
                    certs.Count, null, "sales/einvoice-registration"));
            }
        });

        // Kiểm kê luân phiên (169): mặt hàng × kho quá hạn đếm theo lịch ABC, chưa nằm trong biên bản đang mở (chỉ khi đã khai chính sách).
        await Try("cycle-count", async () =>
        {
            var (n, a) = await CycleCountEndpoints.OverdueAsync(conn, companyId, today);
            if (n > 0)
                items.Add(new("cycle-overdue", a > 0 ? "warn" : "info", $"{n} mặt hàng quá hạn kiểm kê luân phiên",
                    (a > 0 ? $"{a} mặt hàng nhóm A. " : "") + "Lập biên bản đếm các mặt hàng đến hạn ở màn Kiểm kê luân phiên.", n, null, "inventory/cycle-count"));
        });

        // Giao dịch nội bộ (167): phiếu đối ứng nháp chờ đơn vị này ghi sổ, chứng từ nội bộ chưa lập được đối ứng, gốc đổi / huỷ sau khi bên kia đã ghi sổ.
        await Try("intra", async () =>
        {
            var r = await IntraService.IssuesAsync(conn, companyId, null, null);
            if (r.Drafts > 0)
                items.Add(new("intra-drafts", "warn", $"{r.Drafts} phiếu đối ứng giao dịch nội bộ chưa ghi sổ",
                    "Đơn vị bên kia đã ghi sổ — kiểm tra TK, ghi sổ phiếu đối ứng ở Giao dịch nội bộ.", r.Drafts, null, "gl/intra"));
            if (r.Errors + r.Changed > 0)
                items.Add(new("intra-issues", r.Changed > 0 ? "high" : "warn", $"{r.Errors + r.Changed} giao dịch nội bộ lệch / chưa lập được đối ứng",
                    (r.Errors > 0 ? $"{r.Errors} chưa lập được (TK chưa ánh xạ, kỳ đã khoá…)" : "")
                    + (r.Errors > 0 && r.Changed > 0 ? "; " : "")
                    + (r.Changed > 0 ? $"{r.Changed} chứng từ gốc đổi / huỷ sau khi đã ghi sổ đối ứng hoặc phiếu đối ứng bị xoá" : "")
                    + (r.Oldest is { } o ? $" — cũ nhất ngày {Day(o)}." : "."), r.Errors + r.Changed, null, "gl/intra"));
        });

        // Dịch vụ sau bán (146): phiếu dịch vụ quá hạn xử lý (có phiếu khẩn đang mở → cần xử lý ngay), kỳ bảo trì quá hạn / sắp đến (7 ngày) chưa lập phiếu,
        // hợp đồng dịch vụ sắp hết hạn (30 ngày) để gia hạn.
        await Try("service-tickets", async () =>
        {
            var r = await conn.QuerySingleAsync<(int Overdue, int Urgent, DateTime? Oldest)>("""
                select count(*) filter (where due_date < @today::date)::int, count(*) filter (where priority = 'urgent')::int,
                       min(due_date) filter (where due_date < @today::date)::timestamp
                from warranty_claims where company_id = @companyId and status not in ('done', 'returned', 'rejected')
                """, new { companyId, today });
            if (r.Overdue > 0 || r.Urgent > 0)
                items.Add(new("service-tickets", r.Urgent > 0 ? "high" : "warn",
                    r.Overdue > 0 ? $"{r.Overdue} phiếu dịch vụ quá hạn xử lý" + (r.Urgent > 0 ? $", {r.Urgent} phiếu khẩn đang mở" : "") : $"{r.Urgent} phiếu dịch vụ khẩn đang mở",
                    r.Oldest is DateTime o ? $"Hạn sớm nhất ngày {Day(o)} — xem Phiếu dịch vụ, lọc Quá hạn xử lý." : "Ưu tiên khẩn — phân công kỹ thuật viên ngay.",
                    Math.Max(r.Overdue, r.Urgent), null, "sales/warranty"));
        });

        await Try("service-visits", async () =>
        {
            var visits = (await ServiceContractEndpoints.ScheduleAsync(conn, companyId, today.AddYears(-1), today.AddDays(7), null))
                .Select(v => (string)((dynamic)v).state).ToList();
            var (late, soon) = (visits.Count(s => s == "overdue"), visits.Count(s => s == "soon"));
            if (late + soon > 0)
                items.Add(new("service-visits", late > 0 ? "warn" : "info",
                    late > 0 ? $"{late} kỳ bảo trì quá hạn chưa lập phiếu" + (soon > 0 ? $", {soon} kỳ trong 7 ngày tới" : "") : $"{soon} kỳ bảo trì trong 7 ngày tới",
                    "Lập phiếu bảo trì, phân công kỹ thuật viên ở Lịch bảo trì.", late + soon, null, "sales/maintenance-schedule"));
        });

        await Try("service-contracts", async () =>
        {
            var r = await conn.QuerySingleAsync<(int Count, decimal Fee, DateTime? First)>("""
                select count(*)::int, coalesce(sum(fee), 0), min(end_date)::timestamp from service_contracts
                where company_id = @companyId and is_active and end_date between @today::date and @today::date + 30
                """, new { companyId, today });
            if (r.Count > 0)
                items.Add(new("service-contracts", "info", $"{r.Count} hợp đồng dịch vụ hết hạn trong 30 ngày tới",
                    $"Sớm nhất ngày {Day(r.First!.Value)} — liên hệ khách gia hạn.", r.Count, r.Fee > 0 ? r.Fee : null, "sales/service-contracts"));
        });

        // Phí phân bổ qua 3387 (152) mà chưa gắn chứng từ thu phí: cuối kỳ vẫn ghi Nợ 3387 — 3387 của khách bị âm nếu phí chưa được ghi nhận.
        await Try("service-contract-fees", async () =>
        {
            var r = await conn.QuerySingleAsync<(int Count, decimal Fee)>("""
                select count(*)::int, coalesce(sum(fee), 0) from service_contracts
                where company_id = @companyId and is_active and revenue_account is not null and fee > 0 and invoice_voucher_id is null
                  and start_date <= @today::date
                """, new { companyId, today });
            if (r.Count > 0)
                items.Add(new("service-contract-fees", "warn", $"{r.Count} hợp đồng dịch vụ phân bổ phí chưa gắn chứng từ thu phí",
                    "Lập hoá đơn phí hợp đồng ghi Có TK 3387 rồi chọn làm chứng từ thu phí trên hợp đồng.", r.Count, r.Fee, "sales/service-contracts"));
        });

        await Try("reorder", async () =>
        {
            var r = await conn.QuerySingleAsync<int>("""
                select count(*)::int from items i
                where i.company_id = @companyId and i.is_active and i.item_type <> 'service' and item_min_stock(i.id, null) > 0
                  and coalesce((select sum(o.quantity) from item_openings o where o.item_id = i.id and o.company_id = @companyId), 0)
                    + coalesce((select sum(s.qty_in - s.qty_out) from stock_entries s where s.item_id = i.id and s.company_id = @companyId), 0) < item_min_stock(i.id, null)
                """, new { companyId });
            if (r > 0)
                items.Add(new("reorder", "info", $"{r} mặt hàng dưới tồn tối thiểu", "Lập đơn mua theo gợi ý đặt hàng.", r, null, "purchase/reorder"));
        });

        await Try("warehouse-min", async () =>
        {
            var r = (await StockLevelEndpoints.LoadAsync(conn, companyId, today)).Where(x => x.Short).ToList();
            if (r.Count > 0)
                items.Add(new("warehouse-min", "info", $"{r.Count} mặt hàng cần bổ sung cho kho", $"Dưới tồn tối thiểu của kho hoặc không đủ giao đơn bán, ở {string.Join(", ", r.Select(x => x.WarehouseCode).Distinct().Take(5))}. Chuyển từ kho còn thừa, hoặc đặt mua.", r.Count, null, "inventory/by-warehouse"));
        });

        await Try("assembly", async () =>
        {
            var r = await conn.QuerySingleAsync<int>("select count(*)::int from assembly_orders where company_id = @companyId and status = 'draft'", new { companyId });
            if (r > 0)
                items.Add(new("assembly", "info", $"{r} lệnh lắp ráp / tháo dỡ chưa thực hiện", "Thực hiện để lập phiếu xuất, nhập kho.", r, null, "inventory/assembly"));
        });

        await Try("fx-book", async () =>
        {
            if ((await SystemExtraEndpoints.SettingsAsync(conn, companyId)).FxRateMode != "book") return;
            var d = await conn.ExecuteScalarAsync<DateTime?>("select dirty_from::timestamp from fx_book_state where company_id = @companyId", new { companyId });
            var cur = await FxBookEndpoints.DirtyAsync(conn, null, companyId);
            if (d is { } from)
                items.Add(new("fx-book", "warn", $"Tỷ giá ghi sổ cần tính lại từ ngày {Day(from)}"
                                                 + (cur.Count > 0 ? $" ({string.Join(", ", cur.Select(c => $"{c.Currency} từ {Day(c.DirtyFrom!.Value)}"))})" : ""),
                    "Đã sửa / xoá / thêm lùi ngày, bỏ ghi sổ hoặc huỷ chứng từ ngoại tệ trước các chứng từ ngoại tệ khác — tính lại để VND và chênh lệch 515 / 635 đúng.",
                    1, null, "gl/period-end"));
        });

        await Try("period-lock", async () =>
        {
            var prev = new DateTime(today.Year, today.Month, 1).AddMonths(-1);
            if (today.Day < 10) prev = prev.AddMonths(-1);   // đầu tháng còn đang hoàn thiện số liệu tháng trước — nhắc từ ngày 10
            var r = await conn.QuerySingleAsync<(bool HasVouchers, bool Locked, bool Started)>("""
                select exists(select 1 from vouchers where company_id = @companyId and posting_date between @from::date and @to::date),
                       exists(select 1 from fiscal_periods where company_id = @companyId and year = @y and month = @m and is_locked),
                       (select start_date from companies where id = @companyId) <= @to::date
                """, new { companyId, from = prev, to = prev.AddMonths(1).AddDays(-1), y = prev.Year, m = prev.Month });
            if (r.HasVouchers && !r.Locked && r.Started)
                items.Add(new("period-lock", "info", $"Tháng {prev:MM'/'yyyy} chưa khoá sổ", "Thực hiện cuối kỳ (khấu hao, phân bổ, kết chuyển) rồi khoá sổ để số liệu không bị sửa.",
                    1, null, "gl/period-end"));
        });

        await Try("cash-count", async () =>
        {
            var r = await conn.QuerySingleAsync<(DateTime? Last, decimal Cash)>("""
                select (select max(count_date)::timestamp from cash_counts where company_id = @companyId),
                       coalesce((select sum(debit - credit) from opening_balances where company_id = @companyId and account like '111%'), 0)
                     + coalesce((select sum(debit - credit) from ledger_entries where company_id = @companyId and account like '111%'), 0)
                """, new { companyId });
            if (r.Cash > 0 && (r.Last is null || r.Last.Value < today.AddDays(-31)))
                items.Add(new("cash-count", "info", "Đã lâu chưa kiểm kê quỹ tiền mặt",
                    (r.Last is null ? "Chưa có bảng kiểm kê quỹ nào" : $"Lần gần nhất ngày {Day(r.Last.Value)}") + $" — quỹ đang {Money(r.Cash)} đ.",
                    1, r.Cash, "cash/cash-count"));
        });

        // Việc của phân hệ đã tắt (262) không nhắc.
        var modules = await ModuleEndpoints.OfAsync(conn, companyId);
        items.RemoveAll(i => AppModules.Hides(modules, i.Route) is not null);
        var order = new Dictionary<string, int> { ["high"] = 0, ["warn"] = 1, ["info"] = 2 };
        return items.OrderBy(i => order[i.Severity]).ToList();
    }
}
