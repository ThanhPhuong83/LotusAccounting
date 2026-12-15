using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record CommissionPostInput(DateTime From, DateTime To, DateTime? AsOf, string? Mode, DateTime Date, string? ExpenseAccount, string? PayableAccount);

/// <summary>
/// Hoa hồng nhân viên bán hàng (145): chính sách, bảng tính theo hoá đơn bán (trừ hàng bán trả lại), ghi nhận khi xuất hoá đơn hoặc theo tiền đã thu,
/// hạch toán phần chưa hạch toán (Nợ chi phí bán hàng / Có phải trả người lao động theo từng NV).
/// </summary>
public static class CommissionEndpoints
{
    internal static readonly CrudSpec RuleSpec = new("/commission-rules", "commission_rules", "chính sách hoa hồng",
        [
            new("name", "Tên chính sách", Required: true, MaxLength: 200),
            new("salesperson_id", "Nhân viên bán hàng", FieldType.Int),
            new("item_group_id", "Nhóm hàng", FieldType.Int),
            new("item_id", "Mặt hàng", FieldType.Int),
            new("basis", "Căn cứ", Required: true, MaxLength: 10),
            new("rate", "Tỷ lệ (%)", FieldType.Decimal, Required: true),
            new("from_date", "Hiệu lực từ", FieldType.Date),
            new("to_date", "Hiệu lực đến", FieldType.Date),
            new("is_active", "Đang áp dụng", FieldType.Bool),
            new("note", "Ghi chú", MaxLength: 1000),
        ],
        """
        select r.id, r.name, r.salesperson_id, sp.code as salesperson_code, sp.name as salesperson_name, r.item_group_id, g.code as item_group_code,
               g.name as item_group_name, r.item_id, i.code as item_code, i.name as item_name, r.basis, r.rate, r.from_date, r.to_date, r.is_active, r.note
        from commission_rules r left join partners sp on sp.id = r.salesperson_id left join item_groups g on g.id = r.item_group_id
        left join items i on i.id = r.item_id
        where r.company_id = @company_id order by r.is_active desc, r.name
        """, ValidateRule);

    private static async Task ValidateRule(IDbConnection conn, int companyId, Dictionary<string, object?> v)
    {
        if (v["basis"] is not ("revenue" or "gross")) throw new ErpException("Căn cứ tính hoa hồng là doanh thu thuần hoặc lãi gộp.");
        if (v["rate"] is decimal r && (r < 0 || r > 100 || decimal.Round(r, 3) != r)) throw new ErpException("Tỷ lệ hoa hồng từ 0 đến 100%, tối đa 3 số lẻ.");
        if (v["from_date"] is DateTime f && v["to_date"] is DateTime t && t < f) throw new ErpException("Hiệu lực đến phải sau hiệu lực từ.");
        if (v["item_id"] is not null && v["item_group_id"] is not null) throw new ErpException("Chọn mặt hàng hoặc nhóm hàng, không chọn cả hai.");
        if (v["salesperson_id"] is int sp && !await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from partners where id = @sp and company_id = @companyId and is_employee)", new { sp, companyId }))
            throw new ErpException("Nhân viên bán hàng phải là đối tượng được đánh dấu nhân viên.");
        if (v["item_group_id"] is int g && !await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from item_groups where id = @g and company_id = @companyId)", new { g, companyId }))
            throw new ErpException("Nhóm hàng không thuộc đơn vị đang làm việc.");
        if (v["item_id"] is int it && !await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from items where id = @it and company_id = @companyId)", new { it, companyId }))
            throw new ErpException("Mặt hàng không thuộc đơn vị đang làm việc.");
    }

    private sealed record LineRow(long VoucherId, string VoucherType, string VoucherNo, DateTime PostingDate, int? PartnerId, string? PartnerName,
        int? SalespersonId, int ItemId, int? GroupId, decimal NetVnd, decimal CostAmount);

    /// <summary>Một hoá đơn (hoặc chứng từ trả lại) × NV: doanh thu, lãi gộp, hoa hồng, phần được hưởng, đã hạch toán, cần hạch toán.</summary>
    internal sealed record CommissionDoc(long VoucherId, string VoucherType, string VoucherNo, DateTime Date, int? PartnerId, string? PartnerName,
        int SalespersonId, decimal Revenue, decimal Gross, decimal Commission, decimal CollectedRatio, decimal Earned, decimal Posted, string Rules)
    {
        public decimal Due => Earned - Posted;
    }

    /// <summary>
    /// Bảng tính hoa hồng hoá đơn bán / hàng bán trả lại đã ghi sổ trong kỳ có NV bán hàng (trả lại lấy NV của hoá đơn gốc nếu có).
    /// collected: phần được hưởng = hoa hồng × tỷ lệ đã thu tiền của hoá đơn tới ngày <paramref name="asOf"/> (hoá đơn thu ngay / không qua 131 = đã thu đủ).
    /// </summary>
    internal static async Task<List<CommissionDoc>> ComputeAsync(IDbConnection conn, IDbTransaction? tx, int companyId, DateTime from, DateTime to, DateTime asOf,
        string mode, int? salespersonId)
    {
        var rows = (await conn.QueryAsync<LineRow>("""
            select v.id as voucher_id, v.voucher_type, v.voucher_no, v.posting_date::timestamp as posting_date, v.partner_id, p.name as partner_name,
                   coalesce(case when v.voucher_type = 'TL' then (select sv.salesperson_id from trade_lines s join vouchers sv on sv.id = s.voucher_id
                                                                  where s.id = t.source_line_id) end, v.salesperson_id) as salesperson_id,
                   t.item_id, i.group_id, t.net_vnd, coalesce(t.cost_amount, 0) as cost_amount
            from trade_lines t join vouchers v on v.id = t.voucher_id join items i on i.id = t.item_id left join partners p on p.id = v.partner_id
            where v.company_id = @companyId and v.status = 'posted' and v.voucher_type in ('HD', 'TL')
              and v.posting_date between @from::date and @to::date
            """, new { companyId, from = from.Date, to = to.Date }, tx))
            .Where(r => r.SalespersonId is not null && (salespersonId is null || r.SalespersonId == salespersonId)).ToList();
        var rules = (await conn.QueryAsync<CommissionRule>("""
            select id, name, salesperson_id, item_group_id, item_id, basis, rate, from_date::timestamp as from_date, to_date::timestamp as to_date
            from commission_rules where company_id = @companyId and is_active
            """, new { companyId }, tx)).ToList();
        // Tỷ lệ đã thu của hoá đơn ghi Nợ 131 tới ngày xét (đối trừ đích danh, còn lại trừ dần hoá đơn cũ trước).
        var ratio = new Dictionary<long, decimal>();
        if (mode == "collected" && rows.Count > 0)
        {
            var aging = await DebtEndpoints.AgingAsync(conn, companyId, "131", asOf.Date, null);
            foreach (var d in aging.Partners.SelectMany(p => p.AllDocs))
                if (d.VoucherId is long id && d.Amount > 0) ratio[id] = (d.Amount - d.Remaining) / d.Amount;
        }
        var posted = (await conn.QueryAsync<(long Invoice, int Sp, decimal Amount)>("""
            select l.invoice_id, l.salesperson_id, sum(l.amount) from commission_posted_lines l join commission_postings p on p.id = l.posting_id
            where p.company_id = @companyId group by 1, 2
            """, new { companyId }, tx)).ToDictionary(x => (x.Invoice, x.Sp), x => x.Amount);

        var docs = new List<CommissionDoc>();
        foreach (var g in rows.GroupBy(r => (r.VoucherId, Sp: r.SalespersonId!.Value)))
        {
            var f = g.First();
            var sign = f.VoucherType == "TL" ? -1 : 1;
            decimal commission = 0;
            var used = new HashSet<string>();
            foreach (var r in g)
            {
                var line = new CommissionLine(r.VoucherId, r.PostingDate, g.Key.Sp, r.ItemId, r.GroupId, r.NetVnd, r.CostAmount, sign);
                if (CommissionRules.Pick(rules, line) is not CommissionRule rule) continue;
                commission += CommissionRules.Amount(rule, line);
                used.Add(rule.Name);
            }
            var revenue = sign * g.Sum(r => r.NetVnd);
            var gross = sign * g.Sum(r => r.NetVnd - r.CostAmount);
            var cr = mode == "collected" && sign > 0 ? ratio.GetValueOrDefault(f.VoucherId, 1m) : 1m;
            docs.Add(new CommissionDoc(f.VoucherId, f.VoucherType, f.VoucherNo, f.PostingDate, f.PartnerId, f.PartnerName, g.Key.Sp, revenue, gross,
                commission, decimal.Round(cr, 4), CommissionRules.Earned(commission, cr), posted.GetValueOrDefault((f.VoucherId, g.Key.Sp)),
                string.Join(", ", used.Order())));
        }
        // Hoá đơn đã hạch toán nay bị xoá / bỏ ghi sổ / đổi NV: còn số đã hạch toán → ghi giảm.
        var seen = docs.Select(d => (d.VoucherId, d.SalespersonId)).ToHashSet();
        var gone = posted.Where(p => p.Value != 0 && !seen.Contains(p.Key) && (salespersonId is null || p.Key.Sp == salespersonId)).Select(p => p.Key).ToList();
        if (gone.Count > 0)
        {
            var info = (await conn.QueryAsync<(long Id, string Type, string No, DateTime Date, int? PartnerId, string? PartnerName, string Status)>("""
                select v.id, v.voucher_type, v.voucher_no, v.posting_date::timestamp, v.partner_id, p.name, v.status
                from vouchers v left join partners p on p.id = v.partner_id where v.id = any(@ids)
                """, new { ids = gone.Select(g => g.Invoice).ToArray() }, tx)).ToDictionary(x => x.Id);
            foreach (var (inv, sp) in gone)
            {
                // Hoá đơn còn ghi sổ nhưng ngoài kỳ đang xem: không phải "mất" — bỏ qua.
                if (info.TryGetValue(inv, out var v) && v.Status == "posted" && (v.Date < from.Date || v.Date > to.Date)) continue;
                docs.Add(new CommissionDoc(inv, v.Type ?? "HD", v.No ?? $"(đã xoá #{inv})", v.Date == default ? to.Date : v.Date, v.PartnerId, v.PartnerName, sp,
                    0, 0, 0, 0, 0, posted[(inv, sp)], "Hoá đơn đã xoá / bỏ ghi sổ / đổi NV"));
            }
        }
        return docs.OrderBy(d => d.Date).ThenBy(d => d.VoucherNo).ToList();
    }

    private static string D(DateTime d) => d.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("").RequireAuthorization().CompanyScope();
        SimpleCrud.Map(g, RuleSpec, Perm.CatView, Perm.CatEdit);

        g.MapGet("/commissions", async (HttpContext ctx, Db db, DateTime from, DateTime to, DateTime? asOf, string? mode, int? salespersonId) =>
        {
            if (to < from) throw new ErpException("Đến ngày phải sau từ ngày.");
            var m = mode == "collected" ? "collected" : "invoiced";
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var docs = await ComputeAsync(conn, null, companyId, from, to, (asOf ?? to).Date, m, salespersonId);
            var names = (await conn.QueryAsync<(int Id, string Code, string Name)>(
                "select id, code, name from partners where company_id = @companyId and is_employee", new { companyId })).ToDictionary(x => x.Id);
            var noSalesperson = await conn.ExecuteScalarAsync<int>("""
                select count(*)::int from vouchers where company_id = @companyId and status = 'posted' and voucher_type = 'HD' and salesperson_id is null
                  and posting_date between @from::date and @to::date
                """, new { companyId, from = from.Date, to = to.Date });
            return Results.Ok(new
            {
                summary = docs.GroupBy(d => d.SalespersonId).Select(x => new
                {
                    salesperson_id = x.Key, salesperson_code = names.GetValueOrDefault(x.Key).Code, salesperson_name = names.GetValueOrDefault(x.Key).Name,
                    invoices = x.Count(d => d.VoucherType == "HD"), revenue = x.Sum(d => d.Revenue), gross = x.Sum(d => d.Gross),
                    commission = x.Sum(d => d.Commission), earned = x.Sum(d => d.Earned), posted = x.Sum(d => d.Posted), due = x.Sum(d => d.Due),
                }).OrderBy(x => x.salesperson_code),
                docs = docs.Select(d => new
                {
                    voucher_id = d.VoucherId, voucher_type = d.VoucherType, voucher_no = d.VoucherNo, date = d.Date, partner_name = d.PartnerName,
                    salesperson_id = d.SalespersonId, salesperson_name = names.GetValueOrDefault(d.SalespersonId).Name, revenue = d.Revenue, gross = d.Gross,
                    commission = d.Commission, collected_ratio = d.CollectedRatio, earned = d.Earned, posted = d.Posted, due = d.Due, rules = d.Rules,
                }),
                no_salesperson = noSalesperson, mode = m,
            });
        }).RequirePerm(Perm.ReportView);

        // Hạch toán phần hoa hồng chưa hạch toán: một phiếu kế toán, mỗi NV một dòng (dương Nợ chi phí / Có phải trả; âm ghi ngược).
        g.MapPost("/commissions/post", async (HttpContext ctx, Db db, VoucherService vs, CommissionPostInput input) =>
        {
            if (input.To < input.From) throw new ErpException("Đến ngày phải sau từ ngày.");
            var companyId = ctx.CompanyId();
            var m = input.Mode == "collected" ? "collected" : "invoiced";
            var asOf = (input.AsOf ?? input.To).Date;
            var expense = string.IsNullOrWhiteSpace(input.ExpenseAccount) ? "6411" : input.ExpenseAccount.Trim();
            var payable = string.IsNullOrWhiteSpace(input.PayableAccount) ? "3341" : input.PayableAccount.Trim();
            if (!expense.StartsWith('6') && !expense.StartsWith("154")) throw new ErpException("TK chi phí hoa hồng phải là TK chi phí loại 6 hoặc TK 154.");
            if (!payable.StartsWith("334") && !payable.StartsWith("338") && !payable.StartsWith("331"))
                throw new ErpException("TK phải trả hoa hồng phải là 334 (nhân viên), 338 hoặc 331.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('commission:' || @companyId))", new { companyId }, tx);
            var docs = (await ComputeAsync(conn, tx, companyId, input.From, input.To, asOf, m, null)).Where(d => d.Due != 0).ToList();
            if (docs.Count == 0) throw new ErpException("Không có hoa hồng nào cần hạch toán trong kỳ.");
            var names = (await conn.QueryAsync<(int Id, string Name)>("select id, name from partners where company_id = @companyId", new { companyId }, tx))
                .ToDictionary(x => x.Id, x => x.Name);
            var period = $"{D(input.From)} – {D(input.To)}";
            var lines = docs.GroupBy(d => d.SalespersonId).Select(x => (Sp: x.Key, Amount: x.Sum(d => d.Due))).Where(x => x.Amount != 0)
                .Select(x => x.Amount > 0
                    ? new GenLine(expense, payable, x.Amount, $"Hoa hồng {names.GetValueOrDefault(x.Sp)} {period}", null, x.Sp)
                    : new GenLine(payable, expense, -x.Amount, $"Giảm hoa hồng {names.GetValueOrDefault(x.Sp)} {period}", null, x.Sp))
                .ToList();
            var voucherId = await vs.SaveInTxAsync(conn, tx, companyId, ctx.UserId(),
                PeriodEndService.SystemVoucher("PK", $"Hạch toán hoa hồng bán hàng {period}{(m == "collected" ? $" (theo tiền đã thu tới {D(asOf)})" : "")}",
                    input.Date.Date, lines));
            var total = docs.Sum(d => d.Due);
            var postingId = await conn.ExecuteScalarAsync<int>("""
                insert into commission_postings(company_id, voucher_id, from_date, to_date, as_of, mode, total, created_by)
                values (@companyId, @voucherId, @from::date, @to::date, @asOf::date, @m, @total, @u) returning id
                """, new { companyId, voucherId, from = input.From.Date, to = input.To.Date, asOf, m, total, u = ctx.UserId() }, tx);
            foreach (var d in docs)
                await conn.ExecuteAsync("insert into commission_posted_lines(posting_id, invoice_id, salesperson_id, amount) values (@postingId, @VoucherId, @SalespersonId, @Due)",
                    new { postingId, d.VoucherId, d.SalespersonId, d.Due }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "post", "commission", postingId, $"{period} {total:0}");
            await tx.CommitAsync();
            return Results.Ok(new { posting_id = postingId, voucher_id = voucherId, total, lines = lines.Count });
        }).RequirePerm(Perm.VoucherPost);

        g.MapGet("/commission-postings", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select c.id, c.voucher_id, v.voucher_no, v.posting_date, c.from_date, c.to_date, c.as_of, c.mode, c.total, c.created_at, u.full_name as created_by_name
                from commission_postings c join vouchers v on v.id = c.voucher_id left join users u on u.id = c.created_by
                where c.company_id = @companyId order by c.id desc
                """, new { companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.ReportView);

        // Huỷ một lần hạch toán (chỉ lần gần nhất — các lần sau tính phần chênh dựa trên nó): xoá phiếu kế toán, số đã hạch toán xoá theo.
        g.MapDelete("/commission-postings/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var p = await conn.QuerySingleOrDefaultAsync<(long VoucherId, DateTime Date)>("""
                select c.voucher_id, v.posting_date::timestamp from commission_postings c join vouchers v on v.id = c.voucher_id
                where c.id = @id and c.company_id = @companyId
                """, new { id, companyId }, tx);
            if (p.VoucherId == 0) throw new ErpException("Không tìm thấy lần hạch toán hoa hồng.", 404);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from commission_postings where company_id = @companyId and id > @id)", new { companyId, id }, tx))
                throw new ErpException("Đã có lần hạch toán hoa hồng sau lần này — hãy huỷ lần sau trước.");
            await VoucherService.EnsurePeriodOpen(conn, tx, companyId, p.Date);
            await conn.ExecuteAsync("delete from vouchers where id = @v and company_id = @companyId", new { v = p.VoucherId, companyId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "unpost", "commission", id);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherPost);
    }
}
