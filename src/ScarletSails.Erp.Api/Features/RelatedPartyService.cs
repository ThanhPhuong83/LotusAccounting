using System.Data;
using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using static ScarletSails.Erp.Api.Domain.RelatedParty;

namespace ScarletSails.Erp.Api.Features;

/// <summary>Tham số kê khai giao dịch liên kết của đơn vị (166).</summary>
public sealed class RptSettings
{
    public bool IsCreditOrInsurance { get; set; }
    public string[] InterestExpenseAccounts { get; set; } = [];
    public string[] InterestExpenseContra { get; set; } = [];
    public string[] InterestIncomeAccounts { get; set; } = [];
    public string[] PurchaseContra { get; set; } = [];
    public string[] SaleContra { get; set; } = [];
    public decimal CapPercent { get; set; }
    public int CarryYears { get; set; }
    public decimal Ex2aRevenue { get; set; }
    public decimal Ex2aRpt { get; set; }
    public decimal Ex2cRevenue { get; set; }
    public decimal MarginDistribution { get; set; }
    public decimal MarginProduction { get; set; }
    public decimal MarginProcessing { get; set; }
}

public sealed class RptDeclarationRow
{
    public int Id { get; set; }
    public int Year { get; set; }
    public string? Sector { get; set; }
    public bool HasIntangible { get; set; }
    public bool CompanyIncentive { get; set; }
    public bool Apa { get; set; }
    public bool Ex1 { get; set; }
    public bool Ex2a { get; set; }
    public bool Ex2b { get; set; }
    public bool Ex2c { get; set; }
    public bool IncludeB4 { get; set; } = true;
    public bool IncludeB6 { get; set; } = true;
    public bool IncludeB11 { get; set; } = true;
    public string ProfitInputs { get; set; } = "{}";
    public string Rates { get; set; } = "[]";
    public string Status { get; set; } = "draft";
    public DateTime? ConfirmedAt { get; set; }
    public string? ConfirmedByName { get; set; }
    public string? Snapshot { get; set; }
    public decimal Disallowed { get; set; }
}

public sealed class RptPartyRow
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Country { get; set; } = "";
    public string? TaxCode { get; set; }
    public string? NoTaxCodeReason { get; set; }
    public bool IsIndividual { get; set; }
    public string[] Forms { get; set; } = [];
    public DateTime? ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }
    public decimal? CitRate { get; set; }
    public bool HasIncentive { get; set; }
    public string? Note { get; set; }
    public bool IsActive { get; set; }
}

/// <summary>Một dòng sổ cái thuộc giao dịch với bên liên kết, đã phân chiều (bán ra / mua vào) và dòng Mục III.</summary>
public sealed record RptTx(long LineId, long VoucherId, string VoucherType, string VoucherNo, DateTime Date, string Account, string Contra, int PartyId,
    int PartnerId, string Side, string? Category, string? MapCategory, bool Overridden, string? Reason, decimal Amount, string? Description);

/// <summary>Dòng Mục III theo bên liên kết × dòng mẫu: (3)/(7) ghi sổ, (4)/(8) theo hồ sơ, (5)=(4)−(3), (9)=(8)−(7), (11)=(5)+(9).</summary>
public sealed record RptCell(int PartyId, string PartyName, string Category, decimal Sale, decimal? SaleArm, decimal? SaleDiff, string? SaleMethod,
    decimal Purchase, decimal? PurchaseArm, decimal? PurchaseDiff, string? PurchaseMethod, decimal? Profit, decimal? Collection, bool Apa);

public sealed record RptInterest(decimal Interest, decimal InterestExempt, decimal InterestIncome, decimal Depreciation, decimal UnlistedInterestIncome);

public sealed record RptBuild(int Year, RptSettings Settings, RptDeclarationRow Declaration, bool Exists, List<RptPartyRow> Parties,
    HashSet<int> PartiesWithTx, List<RptCell> Cells, decimal BookSale, decimal BookPurchase, decimal TotalRevenue, decimal TotalCost,
    RptInterest Interest, bool CapApplies, string? CapNote, CapResult Cap, List<CarryLine> CarryIn, List<ExemptCheck> Exemptions,
    List<ProfitRow> Profit, decimal? Margin, decimal ArmAdjust, decimal B4, decimal B6, decimal B11, decimal CompanyRate,
    List<string> Warnings, List<string> Drift);

public static class RelatedPartyService
{
    internal static string[] Like(IEnumerable<string> prefixes) => prefixes.Select(p => p + "%").ToArray();

    internal static async Task<RptSettings> SettingsAsync(IDbConnection conn, int companyId, IDbTransaction? tx = null)
    {
        await conn.ExecuteAsync("insert into rpt_settings(company_id) values (@companyId) on conflict do nothing", new { companyId }, tx);
        var seeded = await conn.ExecuteScalarAsync<bool>("select map_seeded from rpt_settings where company_id = @companyId", new { companyId }, tx);
        if (!seeded)
        {
            foreach (var m in DefaultMap)
                await conn.ExecuteAsync("""
                    insert into rpt_account_map(company_id, side, prefix, category) values (@companyId, @Side, @Prefix, @Category)
                    on conflict (company_id, side, prefix) do nothing
                    """, new { companyId, m.Side, m.Prefix, m.Category }, tx);
            await conn.ExecuteAsync("update rpt_settings set map_seeded = true where company_id = @companyId", new { companyId }, tx);
        }
        return await conn.QuerySingleAsync<RptSettings>("select * from rpt_settings where company_id = @companyId", new { companyId }, tx);
    }

    internal static async Task<List<MapRow>> MapAsync(IDbConnection conn, int companyId, IDbTransaction? tx = null) =>
        (await conn.QueryAsync<(string Side, string Prefix, string? Category)>(
            "select side, prefix, category from rpt_account_map where company_id = @companyId order by side, prefix", new { companyId }, tx))
        .Select(r => new MapRow(r.Side, r.Prefix, r.Category)).ToList();

    internal static async Task<List<RptPartyRow>> PartiesAsync(IDbConnection conn, int companyId, IDbTransaction? tx = null) =>
        (await conn.QueryAsync<RptPartyRow>("select * from rpt_parties where company_id = @companyId order by code", new { companyId }, tx)).ToList();

    internal static async Task<RptDeclarationRow?> DeclarationAsync(IDbConnection conn, int companyId, int year, IDbTransaction? tx = null) =>
        await conn.QuerySingleOrDefaultAsync<RptDeclarationRow>("""
            select d.id, d.year, d.sector, d.has_intangible, d.company_incentive, d.apa, d.ex1, d.ex2a, d.ex2b, d.ex2c, d.include_b4, d.include_b6, d.include_b11,
                   d.profit_inputs::text as profit_inputs, d.rates::text as rates, d.status, d.confirmed_at, u.full_name as confirmed_by_name,
                   d.snapshot::text as snapshot, d.disallowed
            from rpt_declarations d left join users u on u.id = d.confirmed_by
            where d.company_id = @companyId and d.year = @year
            """, new { companyId, year }, tx);

    /// <summary>Giao dịch với bên liên kết trong năm: dòng sổ cái (trừ kết chuyển) của đối tượng gắn bên liên kết, trong hiệu lực của bên liên kết.</summary>
    internal static async Task<List<RptTx>> TransactionsAsync(IDbConnection conn, int companyId, int year, RptSettings s, List<MapRow> map,
        IDbTransaction? tx = null, int? partyId = null)
    {
        var rows = await conn.QueryAsync<(long LineId, long VoucherId, string VoucherType, string VoucherNo, DateTime Date, string Account, string Contra,
            decimal Debit, decimal Credit, int PartnerId, int PartyId, string? Description, bool Has, string? OvCategory, string? Reason)>("""
            select e.line_id, e.voucher_id, e.voucher_type, e.voucher_no, e.posting_date::timestamp, e.account, e.contra_account, e.debit, e.credit,
                   e.partner_id, pp.party_id, e.description, o.line_id is not null, o.category, o.reason
            from ledger_entries e
            join rpt_party_partners pp on pp.company_id = e.company_id and pp.partner_id = e.partner_id
            join rpt_parties p on p.id = pp.party_id
            left join rpt_line_overrides o on o.company_id = e.company_id and o.line_id = e.line_id
            where e.company_id = @companyId and e.posting_date between @from and @to and e.voucher_type <> 'KC'
              and (p.valid_from is null or e.posting_date >= p.valid_from) and (p.valid_to is null or e.posting_date <= p.valid_to)
              and (@partyId::int is null or pp.party_id = @partyId)
            order by e.posting_date, e.voucher_no, e.line_id
            """, new { companyId, from = new DateTime(year, 1, 1), to = new DateTime(year, 12, 31), partyId }, tx);
        var list = new List<RptTx>();
        foreach (var r in rows)
        {
            string side;
            MapRow? m;
            decimal amount;
            if ((m = Resolve(map, "sale", r.Account)) is not null && AnyPrefix(s.SaleContra, r.Contra)) { side = "sale"; amount = r.Credit - r.Debit; }
            else if ((m = Resolve(map, "purchase", r.Account)) is not null && AnyPrefix(s.PurchaseContra, r.Contra)) { side = "purchase"; amount = r.Debit - r.Credit; }
            else continue;
            if (amount == 0) continue;
            var category = r.Has ? r.OvCategory : m.Category;
            list.Add(new RptTx(r.LineId, r.VoucherId, r.VoucherType, r.VoucherNo, r.Date, r.Account, r.Contra, r.PartyId, r.PartnerId, side, category,
                m.Category, r.Has, r.Reason, amount, r.Description));
        }
        return list;
    }

    /// <summary>Lãi vay (9.1), phần thuộc khoản vay điểm c, lãi tiền gửi / cho vay (8.1), khấu hao vào chi phí (10) của năm.</summary>
    internal static async Task<RptInterest> InterestAsync(IDbConnection conn, int companyId, int year, RptSettings s, IDbTransaction? tx = null)
    {
        var p = new
        {
            companyId, from = new DateTime(year, 1, 1), to = new DateTime(year, 12, 31),
            expAcc = Like(s.InterestExpenseAccounts), expContra = Like(s.InterestExpenseContra), incAcc = Like(s.InterestIncomeAccounts),
        };
        var x = await conn.QuerySingleAsync<(decimal Interest, decimal Exempt)>("""
            select coalesce(sum(e.debit - e.credit), 0), coalesce(sum(e.debit - e.credit) filter (where lc.cap_exempt is not null), 0)
            from ledger_entries e left join loan_contracts lc on lc.id = e.loan_id
            where e.company_id = @companyId and e.posting_date between @from and @to and e.voucher_type <> 'KC' and e.account like '635%'
              and ((e.loan_id is not null and lc.direction = 'borrow') or e.contra_account like any(@expContra) or e.account like any(@expAcc))
            """, p, tx);
        var income = await conn.ExecuteScalarAsync<decimal>("""
            select coalesce(sum(e.credit - e.debit), 0)
            from ledger_entries e left join loan_contracts lc on lc.id = e.loan_id
            where e.company_id = @companyId and e.posting_date between @from and @to and e.voucher_type <> 'KC' and e.account like '515%'
              and ((e.loan_id is not null and lc.direction = 'lend') or e.account like any(@incAcc))
            """, p, tx);
        // Gợi ý: Có 515 đối ứng TK tiền có diễn giải "lãi" chưa thuộc TK lãi tiền gửi đã khai — có thể là lãi tiền gửi chưa khai TK chi tiết.
        var unlisted = await conn.ExecuteScalarAsync<decimal>("""
            select coalesce(sum(e.credit - e.debit), 0)
            from ledger_entries e left join loan_contracts lc on lc.id = e.loan_id
            where e.company_id = @companyId and e.posting_date between @from and @to and e.voucher_type <> 'KC' and e.account like '515%'
              and e.contra_account like '11%' and lower(coalesce(e.description, '')) like '%lãi%' and lower(coalesce(e.description, '')) not like '%tỷ giá%'
              and not ((e.loan_id is not null and lc.direction = 'lend') or e.account like any(@incAcc))
            """, p, tx);
        var depreciation = await conn.ExecuteScalarAsync<decimal>("""
            select coalesce(sum(e.credit - e.debit), 0) from ledger_entries e
            where e.company_id = @companyId and e.posting_date between @from and @to and e.voucher_type <> 'KC' and e.account like '214%'
              and (e.contra_account like '154%' or e.contra_account like '62%' or e.contra_account like '632%' or e.contra_account like '641%' or e.contra_account like '642%')
            """, p, tx);
        return new RptInterest(x.Interest, x.Exempt, income, depreciation, unlisted);
    }

    /// <summary>Năm phát sinh lãi vay không được trừ (khai đầu kỳ + kê khai đã chốt) và số đã trừ thêm ở các năm.</summary>
    internal static async Task<(List<(int Origin, decimal Amount)> Origins, List<(int Year, int Origin, decimal Amount)> Usages)> CarryDataAsync(
        IDbConnection conn, int companyId, IDbTransaction? tx = null)
    {
        var origins = (await conn.QueryAsync<(int, decimal)>("""
            select origin_year, amount from rpt_interest_opening where company_id = @companyId
            union all
            select year, disallowed from rpt_declarations where company_id = @companyId and status = 'confirmed' and disallowed > 0
            """, new { companyId }, tx)).ToList();
        var usages = (await conn.QueryAsync<(int, int, decimal)>(
            "select year, origin_year, amount from rpt_interest_usage where company_id = @companyId", new { companyId }, tx)).ToList();
        return (origins, usages);
    }

    internal static Dictionary<string, decimal?[]> ParseInputs(string json)
    {
        var d = new Dictionary<string, decimal?[]>();
        if (string.IsNullOrWhiteSpace(json)) return d;
        using var doc = JsonDocument.Parse(json);
        foreach (var p in doc.RootElement.EnumerateObject())
            if (p.Value.ValueKind == JsonValueKind.Array)
                d[p.Name] = p.Value.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : (decimal?)null).ToArray();
        return d;
    }

    internal static List<RateRow> ParseRates(string json)
    {
        var list = new List<RateRow>();
        if (string.IsNullOrWhiteSpace(json)) return list;
        using var doc = JsonDocument.Parse(json);
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            decimal? N(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : null;
            list.Add(new RateRow(r.TryGetProperty("label", out var l) ? l.GetString() ?? "" : "", N("hs"), N("apa"), N("actual")));
        }
        return list;
    }

    private sealed record Snap(decimal Disallowed, decimal Arm, decimal CarryUsed, decimal Rpt, int[] Parties);

    internal static string SnapshotJson(RptBuild b) => JsonSerializer.Serialize(new Snap(b.Cap.Disallowed, b.ArmAdjust, b.Cap.UsedTotal,
        b.BookSale + b.BookPurchase, b.PartiesWithTx.OrderBy(x => x).ToArray()));

    internal static int[] SnapshotParties(string? json) =>
        string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<Snap>(json)?.Parties ?? [];

    /// <summary>Dựng toàn bộ kê khai Phụ lục I của năm (chưa ghi gì).</summary>
    internal static async Task<RptBuild> BuildAsync(HttpContext ctx, Db db, int year)
    {
        if (year < FirstYear || year > 2100)
            throw new ErpException($"Kê khai giao dịch liên kết theo {Decree} áp dụng từ kỳ tính thuế {FirstYear}; các năm trước theo Nghị định 132/2020/NĐ-CP.");
        var companyId = ctx.CompanyId();
        var appendix = await TaxCitAnnualEndpoints.Appendix1AAsync(ctx, db, year);
        decimal A(string c) => appendix.First(l => l.Code == c).Value ?? 0;
        await using var conn = await db.OpenAsync();
        var s = await SettingsAsync(conn, companyId);
        var map = await MapAsync(conn, companyId);
        var parties = await PartiesAsync(conn, companyId);
        var decl = await DeclarationAsync(conn, companyId, year);
        var exists = decl is not null;
        decl ??= new RptDeclarationRow { Year = year };
        var companyRate = (await SystemExtraEndpoints.SettingsAsync(conn, companyId)).CitRate;
        var txs = await TransactionsAsync(conn, companyId, year, s, map);
        var dossier = (await conn.QueryAsync<(int PartyId, string Category, decimal? SaleArm, string? SaleMethod, decimal? PurchaseArm, string? PurchaseMethod,
            decimal? Collection, bool Apa)>("""
            select party_id, category, sale_arm, sale_method, purchase_arm, purchase_method, collection, apa
            from rpt_dossier_values where company_id = @companyId and year = @year
            """, new { companyId, year })).ToDictionary(d => (d.PartyId, d.Category));
        var interest = await InterestAsync(conn, companyId, year, s);
        var (origins, usages) = await CarryDataAsync(conn, companyId);
        var carryIn = Carry(origins, usages, year, s.CarryYears);

        var warnings = new List<string>();
        var counted = txs.Where(t => t.Category is not null).ToList();
        var withTx = counted.Select(t => t.PartyId).ToHashSet();
        var limited = decl.Ex2a || decl.Ex2c; // điểm a / c khoản 2 Điều 20: Mục III chỉ cột (3), (7), (12)
        var cells = new List<RptCell>();
        var keys = counted.Select(t => (t.PartyId, Category: t.Category!)).Concat(dossier.Keys).Distinct().ToList();
        foreach (var key in keys)
        {
            var g = counted.Where(t => t.PartyId == key.PartyId && t.Category == key.Category).ToList();
            var party = parties.FirstOrDefault(p => p.Id == key.PartyId);
            if (party is null) continue;
            var sale = g.Where(t => t.Side == "sale").Sum(t => t.Amount);
            var purchase = g.Where(t => t.Side == "purchase").Sum(t => t.Amount);
            dossier.TryGetValue(key, out var dv);
            decimal? saleArm = limited ? null : dv.SaleArm, purchaseArm = limited ? null : dv.PurchaseArm;
            decimal? saleDiff = saleArm is decimal sa ? sa - sale : null;
            decimal? purchaseDiff = purchaseArm is decimal pa ? pa - purchase : null;
            decimal? gain = saleDiff is null && purchaseDiff is null ? null : (saleDiff ?? 0) + (purchaseDiff ?? 0);
            if (sale == 0 && purchase == 0 && saleArm is null && purchaseArm is null && dv.Collection is null) continue;
            cells.Add(new RptCell(party.Id, party.Name, key.Category, sale, saleArm, saleDiff, limited ? null : dv.SaleMethod, purchase, purchaseArm, purchaseDiff,
                limited ? null : dv.PurchaseMethod, gain, dv.Collection, !limited && dv.Apa));
            if (!limited && !decl.Ex1)
            {
                if (sale != 0 && saleArm is null) warnings.Add($"{party.Name} — {CategoryName(key.Category)}: chưa nhập giá trị bán ra xác định theo hồ sơ (cột 4).");
                if (purchase != 0 && purchaseArm is null) warnings.Add($"{party.Name} — {CategoryName(key.Category)}: chưa nhập giá trị mua vào xác định theo hồ sơ (cột 8).");
            }
            if (gain < 0)
                warnings.Add($"{party.Name} — {CategoryName(key.Category)}: cột (11) âm ({gain:#,##0}) — xác định lại giá theo giá giao dịch độc lập không làm giảm thu nhập chịu thuế (Điều 8); kiểm tra giá trị theo hồ sơ.");
        }
        cells = cells.OrderBy(c => Array.FindIndex(Categories, x => x.Code == c.Category)).ThenBy(c => c.PartyName).ToList();
        var bookSale = cells.Sum(c => c.Sale);
        var bookPurchase = cells.Sum(c => c.Purchase);
        var armAdjust = Math.Max(0, cells.Sum(c => c.Profit ?? 0));
        var hasRpt = bookSale != 0 || bookPurchase != 0;

        // Mục IV phần 1 — số liệu báo cáo tài chính (theo phụ lục 03-1A).
        decimal revenue = A("01"), deductions = A("03"), cogs = A("10"), selling = A("11"), admin = A("12"), finIncome = A("08"), finExpense = A("13");
        var net = revenue - deductions;
        var l11 = net - cogs - selling - admin + finIncome - finExpense;
        var l12 = l11 - finIncome + finExpense;
        string? capNote = null;
        var capApplies = true;
        if (s.IsCreditOrInsurance) { capApplies = false; capNote = "Đơn vị là tổ chức tín dụng / doanh nghiệp kinh doanh bảo hiểm — không áp dụng khống chế (điểm c khoản 3 Điều 16)."; }
        else if (!hasRpt) { capApplies = false; capNote = "Năm không phát sinh giao dịch liên kết — không thuộc đối tượng khống chế chi phí lãi vay (khoản 3 Điều 16)."; }
        var cap = Cap(new CapInput(year, capApplies, interest.Interest, interest.InterestExempt, interest.InterestIncome, interest.Depreciation, l11, s.CapPercent,
            carryIn.Select(c => (c.Origin, c.Remaining)).ToList()));
        if (capApplies && cap.Ebitda <= 0 && cap.NetSubject > 0)
            warnings.Add($"Dòng (13) = {cap.Ebitda:#,##0} ≤ 0: mức trần {s.CapPercent:0.##}% × (13) không dương — toàn bộ lãi vay thuần thuộc diện khống chế không được trừ trong kỳ (Nghị định không có quy định riêng cho trường hợp này; xem lại với tư vấn thuế).");
        if (interest.UnlistedInterestIncome > 0)
            warnings.Add($"Có {interest.UnlistedInterestIncome:#,##0} đ ghi Có 515 đối ứng TK tiền, diễn giải có \"lãi\" nhưng chưa tính vào lãi tiền gửi và lãi cho vay (8.1) — khai TK chi tiết lãi tiền gửi ở Thiết lập nếu đúng.");
        foreach (var c in carryIn.Where(c => c.LastYear == year))
            warnings.Add($"Lãi vay không được trừ năm {c.Origin} còn {c.Remaining:#,##0} — năm {year} là năm cuối được chuyển.");

        var margin = Margin(l12, net);
        var partyFacts = parties.Where(p => withTx.Contains(p.Id)).Select(p => new PartyFacts(p.Name, p.Country, p.CitRate, p.HasIncentive)).ToList();
        var totalRevenue = revenue + finIncome + A("16");
        var totalCost = A("09") + finExpense + A("17");
        var exemptions = Exemptions(new ExemptInput(partyFacts, companyRate, decl.CompanyIncentive, totalRevenue, bookSale + bookPurchase, net, l12,
            decl.HasIntangible, decl.Sector, decl.Apa, s.Ex2aRevenue, s.Ex2aRpt, s.Ex2cRevenue, s.MarginDistribution, s.MarginProduction, s.MarginProcessing));

        var rates = ParseRates(decl.Rates);
        if (decl.Ex2a) rates = [];
        else if (decl.Ex2c && rates.Count == 0 && decl.Sector is not null)
            rates = [new RateRow($"lợi nhuận thuần không gồm chênh lệch hoạt động tài chính trên doanh thu thuần — {Sectors[decl.Sector]}", null, null, margin)];
        var profit = Profit(new ProfitFacts(revenue, A("02"), deductions, cogs, selling, admin, finIncome, interest.InterestIncome, finExpense, interest.Interest,
                cap.Disallowed, interest.Depreciation, carryIn.Select(c => (c.Origin, c.Remaining)).ToList(), year, cap.Ratio14, cap.Ratio16),
            !(limited || decl.Ex1), ParseInputs(decl.ProfitInputs), rates);

        foreach (var e in exemptions)
        {
            var ticked = e.Key switch { "ex1" => decl.Ex1, "ex2a" => decl.Ex2a, "ex2b" => decl.Ex2b, _ => decl.Ex2c };
            if (ticked && !e.Met && e.Key != "ex2b") warnings.Add($"Đã đánh dấu miễn trừ {ExemptLabel(e.Key)} nhưng chưa đủ điều kiện: {e.Reason}");
        }
        if (txs.Any(t => t.Category is null && !t.Overridden))
            warnings.Add("Có dòng giao dịch với bên liên kết khớp TK nhưng ánh xạ \"không tính\" — xem chi tiết giao dịch để kiểm tra.");

        var b4 = decl.IncludeB4 ? cap.Disallowed : 0;
        var b6 = decl.IncludeB6 ? armAdjust : 0;
        var b11 = decl.IncludeB11 ? cap.UsedTotal : 0;
        var drift = new List<string>();
        if (decl.Status == "confirmed" && decl.Snapshot is { } snapJson)
        {
            var snap = JsonSerializer.Deserialize<Snap>(snapJson)!;
            void D(string what, decimal then, decimal now) { if (then != now) drift.Add($"{what}: lúc chốt {then:#,##0}, nay {now:#,##0}"); }
            D("Lãi vay không được trừ (9.1.b)", snap.Disallowed, cap.Disallowed);
            D("Điều chỉnh tăng theo giá giao dịch độc lập (B6)", snap.Arm, armAdjust);
            D("Lãi vay năm trước được trừ thêm", snap.CarryUsed, cap.UsedTotal);
            D("Tổng giá trị giao dịch liên kết", snap.Rpt, bookSale + bookPurchase);
        }
        return new RptBuild(year, s, decl, exists, parties, withTx, cells, bookSale, bookPurchase, totalRevenue, totalCost, interest, capApplies, capNote, cap, carryIn,
            exemptions, profit, margin, armAdjust, b4, b6, b11, companyRate, warnings, drift);
    }

    internal static bool Overlaps(RptPartyRow p, int year) =>
        (p.ValidFrom is null || p.ValidFrom.Value.Year <= year) && (p.ValidTo is null || p.ValidTo.Value.Year >= year);

    internal static string ExemptLabel(string key) => key switch
    {
        "ex1" => "khoản 1 Điều 20",
        "ex2a" => "điểm a khoản 2 Điều 20",
        "ex2b" => "điểm b khoản 2 Điều 20",
        _ => "điểm c khoản 2 Điều 20",
    };
}
