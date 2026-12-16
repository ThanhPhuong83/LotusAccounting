using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Tham số công cụ (JSON từ mô hình) — đọc có kiểm tra, sai thì ném ToolInputException để báo lại cho mô hình.</summary>
public sealed class ToolArgs(IReadOnlyDictionary<string, JsonElement> raw)
{
    private static readonly Regex AccountRe = new(@"^\d{1,20}$", RegexOptions.Compiled);

    private JsonElement? Get(string k) => raw.TryGetValue(k, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) ? v : null;

    public string? Str(string k, int max = 200)
    {
        var v = Get(k);
        if (v is null) return null;
        var s = v.Value.ValueKind == JsonValueKind.String ? v.Value.GetString() : v.Value.ToString();
        s = s?.Trim();
        if (string.IsNullOrEmpty(s)) return null;
        return s.Length > max ? s[..max] : s;
    }

    public string Account(string k)
    {
        var s = Str(k, 20) ?? throw new ToolInputException($"Thiếu \"{k}\" (mã tài khoản, VD 131, 1111, 642).");
        return AccountRe.IsMatch(s) ? s : throw new ToolInputException($"\"{k}\" phải là mã tài khoản chỉ gồm chữ số, nhận được \"{s}\".");
    }

    public DateTime Date(string k, DateTime? fallback = null)
    {
        var s = Str(k, 20);
        if (s is null) return fallback ?? throw new ToolInputException($"Thiếu \"{k}\" (ngày dạng yyyy-MM-dd).");
        if (!DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) || d.Year < 2000 || d.Year > 2100)
            throw new ToolInputException($"\"{k}\" phải là ngày dạng yyyy-MM-dd, nhận được \"{s}\".");
        return d;
    }

    public (DateTime From, DateTime To) Range()
    {
        var from = Date("from");
        var to = Date("to");
        if (to < from) throw new ToolInputException("\"to\" phải sau hoặc bằng \"from\".");
        if ((to - from).TotalDays > 3700) throw new ToolInputException("Khoảng ngày tối đa 10 năm.");
        return (from, to);
    }

    public int Int(string k, int def, int min, int max)
    {
        var v = Get(k);
        if (v is null) return def;
        if (v.Value.ValueKind != JsonValueKind.Number || !v.Value.TryGetInt32(out var n)) throw new ToolInputException($"\"{k}\" phải là số nguyên.");
        return Math.Clamp(n, min, max);
    }

    public bool? Bool(string k) => Get(k) is { } v ? v.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw new ToolInputException($"\"{k}\" phải là true/false."),
    } : null;

    public string Choice(string k, string def, params string[] allowed)
    {
        var s = Str(k, 40) ?? def;
        return allowed.Contains(s) ? s : throw new ToolInputException($"\"{k}\" chỉ nhận: {string.Join(", ", allowed)}.");
    }
}

public sealed class ToolInputException(string message) : Exception(message);

/// <summary>Người hỏi trợ lý: id + hàm kiểm quyền (phạm vi CRM, quyền xem chứng từ / báo cáo trong công cụ tổng hợp).</summary>
public sealed record ToolCaller(int UserId, Func<string, bool> Can);

public sealed record AiTool(string Name, string Description, Dictionary<string, object> Properties, string[] Required,
    Func<NpgsqlConnection, int, ToolArgs, Task<object>> Run);

/// <summary>
/// Công cụ tra cứu số liệu cho trợ lý AI. Tất cả CHỈ ĐỌC, luôn lọc theo đơn vị đang chọn, tham số truyền qua Dapper.
/// Kết quả trả mô hình dạng JSON; số tiền VND.
/// </summary>
public static partial class AssistantTools
{
    private static object S(string description) => new { type = "string", description };
    private static object I(string description) => new { type = "integer", description };
    private static object B(string description) => new { type = "boolean", description };
    private static object E(string description, params string[] values) => new { type = "string", description, @enum = values };
    private static readonly object From = S("Từ ngày, dạng yyyy-MM-dd.");
    private static readonly object To = S("Đến ngày, dạng yyyy-MM-dd (tính cả ngày này).");
    private static readonly object Account = S("Mã tài khoản hoặc tiền tố (VD 131, 1121, 642). Tiền tố gom mọi TK con.");

    /// <summary>TK loại 5–9 mặc định bỏ bút toán kết chuyển cuối kỳ (KC), nếu không số phát sinh bị triệt tiêu.</summary>
    private static bool ExcludeClosing(ToolArgs a, string account) => a.Bool("exclude_closing") ?? account[0] is >= '5' and <= '9';

    private static readonly IReadOnlyList<AiTool> Core =
    [
        new("find_accounts",
            "Tìm tài khoản trong hệ thống tài khoản của đơn vị theo mã (tiền tố) hoặc tên. Dùng khi chưa chắc mã TK.",
            new() { ["query"] = S("Mã TK (tiền tố) hoặc một phần tên, VD \"112\" hoặc \"ngân hàng\".") }, ["query"],
            async (c, co, a) =>
            {
                var q = a.Str("query", 100) ?? throw new ToolInputException("Thiếu query.");
                return await c.QueryAsync("""
                    select code, name, level, track_partner, not exists(select 1 from accounts x where x.company_id = a.company_id and x.parent_code = a.code) as is_detail
                    from accounts a where company_id = @co and is_active and (code like @q || '%' or name ilike '%' || @q || '%') order by code limit 40
                    """, new { co, q });
            }),

        new("account_summary",
            "Số dư đầu kỳ, phát sinh Nợ/Có trong kỳ và số dư cuối kỳ của một tài khoản (gồm TK con), kèm chi tiết từng TK con. " +
            "Số dư = Nợ − Có (dương là dư Nợ, âm là dư Có).",
            new() { ["account"] = Account, ["from"] = From, ["to"] = To,
                    ["exclude_closing"] = B("Bỏ bút toán kết chuyển cuối kỳ (KC). Mặc định true với TK loại 5–9, false với loại khác.") },
            ["account", "from", "to"],
            async (c, co, a) =>
            {
                var acc = a.Account("account");
                var (from, to) = a.Range();
                var noKc = ExcludeClosing(a, acc);
                var rows = (await c.QueryAsync<(string Account, decimal Opening, decimal Debit, decimal Credit)>("""
                    with ob as (select account, sum(debit - credit) v from opening_balances where company_id = @co and account like @acc || '%' group by account),
                    pre as (select account, sum(debit - credit) v from ledger_entries where company_id = @co and account like @acc || '%'
                            and posting_date < @from and (not @noKc or voucher_type <> 'KC') group by account),
                    mv as (select account, sum(debit) d, sum(credit) cr from ledger_entries where company_id = @co and account like @acc || '%'
                            and posting_date between @from and @to and (not @noKc or voucher_type <> 'KC') group by account),
                    k as (select account from ob union select account from pre union select account from mv)
                    select k.account, coalesce(ob.v, 0) + coalesce(pre.v, 0), coalesce(mv.d, 0), coalesce(mv.cr, 0)
                    from k left join ob using (account) left join pre using (account) left join mv using (account) order by k.account
                    """, new { co, acc, from, to, noKc })).ToList();
                var names = (await c.QueryAsync<(string Code, string Name)>("select code, name from accounts where company_id = @co and code like @acc || '%'", new { co, acc }))
                    .ToDictionary(x => x.Code, x => x.Name);
                decimal o = rows.Sum(r => r.Opening), d = rows.Sum(r => r.Debit), cr = rows.Sum(r => r.Credit);
                return new
                {
                    account = acc, account_name = names.GetValueOrDefault(acc), from, to, excluded_closing_entries = noKc,
                    opening_balance = o, period_debit = d, period_credit = cr, closing_balance = o + d - cr,
                    by_detail_account = rows.Take(40).Select(r => new { r.Account, name = names.GetValueOrDefault(r.Account), opening = r.Opening, debit = r.Debit, credit = r.Credit, closing = r.Opening + r.Debit - r.Credit }),
                    note = rows.Count > 40 ? $"Chỉ liệt kê 40/{rows.Count} TK con." : null,
                };
            }),

        new("monthly_movement",
            "Phát sinh Nợ, Có và chênh lệch từng tháng trong một năm của một tài khoản (gồm TK con). Dùng cho câu hỏi xu hướng theo tháng.",
            new() { ["account"] = Account, ["year"] = I("Năm, VD 2026."), ["exclude_closing"] = B("Bỏ bút toán KC (mặc định true với TK loại 5–9).") },
            ["account", "year"],
            async (c, co, a) =>
            {
                var acc = a.Account("account");
                var year = a.Int("year", DateTime.Today.Year, 2000, 2100);
                var noKc = ExcludeClosing(a, acc);
                var rows = await c.QueryAsync("""
                    select m as month, coalesce(sum(e.debit), 0) as debit, coalesce(sum(e.credit), 0) as credit, coalesce(sum(e.debit - e.credit), 0) as net
                    from generate_series(1, 12) m
                    left join ledger_entries e on e.company_id = @co and e.account like @acc || '%' and extract(year from e.posting_date) = @year
                         and extract(month from e.posting_date) = m and (not @noKc or e.voucher_type <> 'KC')
                    group by m order by m
                    """, new { co, acc, year, noKc });
                return new { account = acc, year, excluded_closing_entries = noKc, months = rows };
            }),

        new("income_statement",
            "Kết quả kinh doanh rút gọn trong khoảng ngày: doanh thu, giảm trừ, giá vốn, lãi gộp, doanh thu/chi phí tài chính, chi phí bán hàng, " +
            "quản lý, thu nhập/chi phí khác, lợi nhuận trước và sau thuế TNDN. Tính từ sổ cái, không gồm bút toán kết chuyển.",
            new() { ["from"] = From, ["to"] = To }, ["from", "to"],
            async (c, co, a) =>
            {
                var (from, to) = a.Range();
                var r = await c.QuerySingleAsync<(decimal Rev, decimal Ded, decimal Cogs, decimal FinInc, decimal FinExp, decimal Sell, decimal Adm, decimal OthInc, decimal OthExp, decimal Cit)>("""
                    select coalesce(sum(credit - debit) filter (where account like '511%'), 0),
                           coalesce(sum(debit - credit) filter (where account like '521%'), 0),
                           coalesce(sum(debit - credit) filter (where account like '632%'), 0),
                           coalesce(sum(credit - debit) filter (where account like '515%'), 0),
                           coalesce(sum(debit - credit) filter (where account like '635%'), 0),
                           coalesce(sum(debit - credit) filter (where account like '641%'), 0),
                           coalesce(sum(debit - credit) filter (where account like '642%'), 0),
                           coalesce(sum(credit - debit) filter (where account like '711%'), 0),
                           coalesce(sum(debit - credit) filter (where account like '811%'), 0),
                           coalesce(sum(debit - credit) filter (where account like '821%'), 0)
                    from ledger_entries where company_id = @co and voucher_type <> 'KC' and posting_date between @from and @to
                    """, new { co, from, to });
                var net = r.Rev - r.Ded;
                var gross = net - r.Cogs;
                var op = gross + r.FinInc - r.FinExp - r.Sell - r.Adm;
                var pbt = op + r.OthInc - r.OthExp;
                return new
                {
                    from, to, revenue_511 = r.Rev, deductions_521 = r.Ded, net_revenue = net, cogs_632 = r.Cogs, gross_profit = gross,
                    financial_income_515 = r.FinInc, financial_expense_635 = r.FinExp, selling_expense_641 = r.Sell, admin_expense_642 = r.Adm,
                    operating_profit = op, other_income_711 = r.OthInc, other_expense_811 = r.OthExp, profit_before_tax = pbt,
                    cit_expense_821 = r.Cit, profit_after_tax = pbt - r.Cit,
                };
            }),

        new("partner_balances",
            "Công nợ theo từng đối tượng (khách hàng, nhà cung cấp, nhân viên) của một tài khoản tại một ngày, sắp theo giá trị lớn nhất. " +
            "Số dư = Nợ − Có: TK 131 dương là khách còn nợ; TK 331 âm là còn phải trả nhà cung cấp.",
            new() { ["account"] = Account, ["as_of"] = S("Tại ngày, yyyy-MM-dd (mặc định hôm nay)."), ["partner_query"] = S("Lọc theo mã/tên đối tượng (tuỳ chọn)."),
                    ["top"] = I("Số dòng tối đa, 1–50 (mặc định 15).") },
            ["account"],
            async (c, co, a) =>
            {
                var acc = a.Account("account");
                var asOf = a.Date("as_of", DateTime.Today);
                var q = a.Str("partner_query", 100);
                var top = a.Int("top", 15, 1, 50);
                var rows = (await c.QueryAsync<(string? Code, string? Name, decimal Balance)>("""
                    with b as (
                        select partner_id, debit - credit v from opening_balances where company_id = @co and account like @acc || '%'
                        union all
                        select partner_id, debit - credit from ledger_entries where company_id = @co and account like @acc || '%' and posting_date <= @asOf
                    )
                    select p.code, coalesce(p.name, '(không có đối tượng)'), sum(b.v) bal
                    from b left join partners p on p.id = b.partner_id
                    where @q::text is null or p.code ilike '%' || @q || '%' or p.name ilike '%' || @q || '%'
                    group by p.code, p.name having abs(sum(b.v)) >= 1 order by abs(sum(b.v)) desc
                    """, new { co, acc, asOf, q })).ToList();
                return new
                {
                    account = acc, as_of = asOf, partners_with_balance = rows.Count, total_balance = rows.Sum(r => r.Balance),
                    total_debit_side = rows.Where(r => r.Balance > 0).Sum(r => r.Balance), total_credit_side = rows.Where(r => r.Balance < 0).Sum(r => r.Balance),
                    top = rows.Take(top).Select(r => new { code = r.Code, name = r.Name, balance = r.Balance }),
                };
            }),

        new("sales_breakdown",
            "Doanh số bán hàng (hoá đơn bán đã ghi sổ trừ hàng bán bị trả lại): doanh thu thuần sau chiết khấu (đã trừ thuế TTĐB, thuế xuất khẩu), thuế GTGT, giá vốn, lãi gộp — " +
            "gom theo khách hàng, mặt hàng hoặc tháng.",
            new() { ["from"] = From, ["to"] = To, ["group_by"] = E("Cách gom.", "customer", "item", "month"), ["top"] = I("Số dòng tối đa 1–50 (mặc định 15).") },
            ["from", "to", "group_by"],
            async (c, co, a) =>
            {
                var (from, to) = a.Range();
                var by = a.Choice("group_by", "customer", "customer", "item", "month");
                var top = a.Int("top", 15, 1, 50);
                var key = by switch
                {
                    "item" => "i.code as key, i.name as label",
                    "month" => "to_char(v.posting_date, 'YYYY-MM') as key, to_char(v.posting_date, 'MM/YYYY') as label",
                    _ => "coalesce(p.code, '') as key, coalesce(v.partner_name, p.name, '(khách lẻ)') as label",
                };
                var order = by == "month" ? "key" : "revenue desc";
                var rows = (await c.QueryAsync<SalesRow>($"""
                    select {key},
                           sum((tl.net_vnd - tl.excise_tax - tl.export_tax) * s.sign) as revenue, sum(tl.vat_vnd * s.sign) as vat,
                           sum(case when v.price_only then 0 else tl.cost_amount end * s.sign) as cost, sum(case when v.price_only then 0 else tl.quantity end * s.sign) as quantity,
                           count(distinct v.id) filter (where v.voucher_type = 'HD') as invoices
                    from vouchers v
                    join lateral (select case when v.voucher_type = 'TL' then -1 else 1 end as sign) s on true
                    join trade_lines tl on tl.voucher_id = v.id join items i on i.id = tl.item_id
                    left join partners p on p.id = v.partner_id
                    where v.company_id = @co and v.voucher_type in ('HD','TL') and v.status = 'posted' and v.posting_date between @from and @to
                    group by 1, 2 order by {order}
                    """, new { co, from, to })).ToList();
                return new
                {
                    from, to, group_by = by, groups = rows.Count,
                    total = new { revenue = rows.Sum(r => r.Revenue), vat = rows.Sum(r => r.Vat), cost = rows.Sum(r => r.Cost), gross_profit = rows.Sum(r => r.Revenue - r.Cost) },
                    rows = (by == "month" ? rows : rows.Take(top)).Select(r => new
                    {
                        key = r.Key, label = r.Label, revenue = r.Revenue, vat = r.Vat, cost = r.Cost, gross_profit = r.Revenue - r.Cost,
                        margin_pct = r.Revenue == 0 ? (decimal?)null : decimal.Round((r.Revenue - r.Cost) * 100 / r.Revenue, 1),
                        quantity = by == "item" ? r.Quantity : (decimal?)null, invoices = r.Invoices,
                    }),
                };
            }),

        new("stock_on_hand",
            "Tồn kho (số lượng, giá trị) theo mặt hàng tại một ngày, gộp mọi kho; sắp theo giá trị. Kèm cờ dưới mức tồn tối thiểu.",
            new() { ["as_of"] = S("Tại ngày, yyyy-MM-dd (mặc định hôm nay)."), ["item_query"] = S("Lọc theo mã/tên hàng (tuỳ chọn)."),
                    ["top"] = I("Số dòng tối đa 1–50 (mặc định 20).") },
            [],
            async (c, co, a) =>
            {
                var asOf = a.Date("as_of", DateTime.Today);
                var q = a.Str("item_query", 100);
                var top = a.Int("top", 20, 1, 50);
                var rows = (await c.QueryAsync<StockRow>("""
                    with m as (
                        select item_id, quantity q, value v from item_openings where company_id = @co
                        union all
                        select item_id, qty_in - qty_out, value_in - value_out from stock_entries where company_id = @co and posting_date <= @asOf
                    )
                    select i.code as "Code", i.name as "Name", i.unit as "Unit", sum(m.q) as "Quantity", sum(m.v) as "Value", item_min_stock(i.id, null) as "MinStock"
                    from m join items i on i.id = m.item_id
                    where @q::text is null or i.code ilike '%' || @q || '%' or i.name ilike '%' || @q || '%'
                    group by i.id having sum(m.q) <> 0 or sum(m.v) <> 0 order by sum(m.v) desc
                    """, new { co, asOf, q })).ToList();
                return new
                {
                    as_of = asOf, items_in_stock = rows.Count, total_value = rows.Sum(r => r.Value),
                    below_min_stock = rows.Count(r => r.MinStock > 0 && r.Quantity < r.MinStock),
                    rows = rows.Take(top).Select(r => new { r.Code, r.Name, r.Unit, quantity = r.Quantity, value = r.Value, below_min = r.MinStock > 0 && r.Quantity < r.MinStock }),
                };
            }),

        new("find_vouchers",
            "Tìm chứng từ (phiếu thu/chi, báo có/nợ, hoá đơn, phiếu kho, phiếu kế toán…) theo khoảng ngày, loại, từ khoá, tài khoản. Tối đa 50 dòng.",
            new() { ["from"] = From, ["to"] = To, ["voucher_type"] = S("Loại: PT, PC, BC, BN, PK, HD, TL, MH, TM, NK, XK, CK, KH, PB, GT, KT, KC, LG (tuỳ chọn)."),
                    ["query"] = S("Từ khoá trong số chứng từ, diễn giải, tên đối tượng (tuỳ chọn)."), ["account"] = S("Chỉ lấy chứng từ có hạch toán vào TK này (tiền tố, tuỳ chọn)."),
                    ["limit"] = I("Tối đa 1–50 (mặc định 20).") },
            ["from", "to"],
            async (c, co, a) =>
            {
                var (from, to) = a.Range();
                var type = a.Str("voucher_type", 4)?.ToUpperInvariant();
                if (type is not null && !Regex.IsMatch(type, "^[A-Z]{2,4}$")) throw new ToolInputException("voucher_type không hợp lệ.");
                var q = a.Str("query", 100);
                var acc = a.Str("account", 20) is null ? null : a.Account("account");
                var limit = a.Int("limit", 20, 1, 50);
                var rows = (await c.QueryAsync("""
                    select v.voucher_type, v.voucher_no, v.posting_date::timestamp as posting_date, coalesce(v.partner_name, p.name) as partner,
                           v.description, v.total_amount_vnd, v.status
                    from vouchers v left join partners p on p.id = v.partner_id
                    where v.company_id = @co and v.posting_date between @from and @to and (@type::text is null or v.voucher_type = @type)
                      and (@q::text is null or v.voucher_no ilike '%' || @q || '%' or v.description ilike '%' || @q || '%'
                           or coalesce(v.partner_name, p.name, '') ilike '%' || @q || '%')
                      and (@acc::text is null or exists(select 1 from ledger_entries e where e.voucher_id = v.id and e.account like @acc || '%'))
                    order by v.posting_date desc, v.voucher_no desc limit @lim
                    """, new { co, from, to, type, q, acc, lim = limit + 1 })).ToList();
                return new { count_shown = Math.Min(rows.Count, limit), more = rows.Count > limit, vouchers = rows.Take(limit) };
            }),

        new("project_profit",
            "Doanh thu (511, 515, 711), chi phí (62x, 63x, 64x, 811) và lãi lỗ theo từng dự án / vụ việc trong khoảng ngày (bút toán có gắn dự án).",
            new() { ["from"] = From, ["to"] = To }, ["from", "to"],
            async (c, co, a) =>
            {
                var (from, to) = a.Range();
                var rows = (await c.QueryAsync("""
                    with m as (select job_id, account, sum(debit) d, sum(credit) cr from ledger_entries
                               where company_id = @co and job_id is not null and voucher_type <> 'KC' and posting_date between @from and @to group by job_id, account)
                    select j.code, j.name, j.status, j.contract_value,
                           coalesce(sum(m.cr - m.d) filter (where m.account ~ '^(511|515|711)'), 0) as revenue,
                           coalesce(sum(m.d - m.cr) filter (where m.account ~ '^(62|63|64|811)'), 0) as cost
                    from jobs j left join m on m.job_id = j.id where j.company_id = @co group by j.id order by j.code limit 100
                    """, new { co, from, to })).ToList();
                return new { from, to, projects = rows };
            }),
    ];

    private sealed record SalesRow(string Key, string Label, decimal Revenue, decimal Vat, decimal Cost, decimal Quantity, long Invoices);
    private sealed record StockRow(string Code, string Name, string Unit, decimal Quantity, decimal Value, decimal MinStock);

    public static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, DictionaryKeyPolicy = JsonNamingPolicy.SnakeCaseLower,
        // Giữ nguyên chữ Việt (không \uXXXX) — đỡ tốn token khi gửi kết quả công cụ cho mô hình; chuỗi này không nhúng vào HTML.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Chạy công cụ, trả (nội dung JSON, có lỗi không). Lỗi tham số trả lại cho mô hình để tự sửa; lỗi khác ghi log, báo chung.</summary>
    /// <param name="allowed">Công cụ người dùng được dùng (quyền + cấu hình); null = không lọc (quản trị chạy thử).</param>
    /// <param name="caller">Người hỏi (233): công cụ CRM áp phạm vi xem theo người này; null = không giới hạn (chạy nội bộ).</param>
    public static async Task<(string Content, bool IsError)> RunAsync(Db db, int companyId, string name, IReadOnlyDictionary<string, JsonElement> input, ILogger log,
        ISet<string>? allowed = null, ToolCaller? caller = null)
    {
        var tool = All.FirstOrDefault(t => t.Name == name);
        if (tool is null) return ($"Không có công cụ \"{name}\".", true);
        if (allowed is not null && !allowed.Contains(name))
            return ($"Người dùng không có quyền xem số liệu của công cụ \"{name}\" — trả lời rằng bạn không tra được phần này với quyền hiện tại.", true);
        try
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
            await conn.ExecuteAsync("set transaction read only", transaction: tx);
            await conn.ExecuteAsync("set local statement_timeout = '15s'", transaction: tx);
            CallerSlot.Value = caller;
            var result = await tool.Run(conn, companyId, new ToolArgs(input));
            var text = JsonSerializer.Serialize(result, Json);
            return (text.Length > 40_000 ? text[..40_000] + "…(cắt bớt, hãy thu hẹp điều kiện)" : text, false);
        }
        catch (ToolInputException e) { return (e.Message, true); }
        catch (ErpException e) { return (e.Message, true); }
        catch (Exception e)
        {
            log.LogWarning(e, "Công cụ trợ lý {Tool} lỗi", name);
            return ("Lỗi khi tra cứu số liệu — thử lại với điều kiện khác.", true);
        }
    }
}
