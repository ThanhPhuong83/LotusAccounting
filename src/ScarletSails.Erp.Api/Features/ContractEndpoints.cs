using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record ContractInput(string Kind, string? Code, string Name, int PartnerId, DateTime SignDate, DateTime? StartDate, DateTime? EndDate,
    decimal Value, decimal PriorInvoiced = 0, decimal PriorPaid = 0, string? Status = null, int? JobId = null, string? PaymentTerms = null, string? Note = null);

/// <summary>
/// Hợp đồng mua / bán (109): danh mục hợp đồng theo đối tượng, đơn hàng và chứng từ mua bán gắn hợp đồng; tình hình thực hiện
/// (đã đặt hàng, đã xuất / nhận hoá đơn, đã thu / chi, còn lại) và cảnh báo hết hạn — xem <see cref="Contracts"/>.
/// </summary>
public static class ContractEndpoints
{
    private sealed record Row(int Id, string Kind, string Code, string Name, int PartnerId, string PartnerCode, string PartnerName, DateTime SignDate,
        DateTime? StartDate, DateTime? EndDate, decimal Value, decimal PriorInvoiced, decimal PriorPaid, string Status, int? JobId, string? JobCode,
        string? PaymentTerms, string? Note);

    private sealed record DocRow(long Id, int ContractId, string VoucherType, string VoucherNo, DateTime VoucherDate, string? InvoiceNo,
        string? HeaderAccount, int? PartnerId, string Status, string? Description, decimal Amount, bool IsPayment, string Kind)
    {
        /// <summary>TK công nợ dùng tính tuổi nợ: hoá đơn — TK đầu chứng từ (không tính nếu thu / chi tiền ngay); phiếu thu / chi — 131 / 331.</summary>
        public string? DebtAccount => IsPayment ? (Kind == "sale" ? "131" : "331")
            : !string.IsNullOrEmpty(HeaderAccount) && !HeaderAccount.StartsWith("11") ? HeaderAccount : null;
    }

    private sealed record OrderRow(int Id, int ContractId, string Kind, string OrderNo, DateTime OrderDate, string Status, string? Description, decimal Amount);

    private const string Select = """
        select c.id as "Id", c.kind as "Kind", c.code as "Code", c.name as "Name", c.partner_id as "PartnerId", p.code as "PartnerCode",
               p.name as "PartnerName", c.sign_date::timestamp as "SignDate", c.start_date::timestamp as "StartDate", c.end_date::timestamp as "EndDate",
               c.value as "Value", c.prior_invoiced as "PriorInvoiced", c.prior_paid as "PriorPaid", c.status as "Status", c.job_id as "JobId",
               j.code as "JobCode", c.payment_terms as "PaymentTerms", c.note as "Note"
        from contracts c join partners p on p.id = c.partner_id left join jobs j on j.id = c.job_id
        """;

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/contracts").RequireAuthorization().CompanyScope();

        // Danh sách kèm tình hình thực hiện.
        g.MapGet("", async (HttpContext ctx, Db db, string? kind, string? status, int? partnerId, DateTime? asOf) =>
        {
            var companyId = ctx.CompanyId();
            var date = (asOf ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync<Row>(Select + """
                 where c.company_id = @companyId and (@kind::text is null or c.kind = @kind) and (@status::text is null or c.status = @status)
                   and (@partnerId::int is null or c.partner_id = @partnerId)
                 order by c.sign_date desc, c.code desc
                """, new { companyId, kind = Kind(kind, true), status = Status(status, true), partnerId })).ToList();
            var ids = rows.Select(r => r.Id).ToArray();
            var (docs, orders, open) = await LinkedAsync(conn, companyId, ids, date);
            var profit = await ProfitAsync(conn, ids, date);
            return Results.Ok(rows.Select(r => Out(r, date, docs, orders, open, profit)));
        }).RequirePerm(Perm.VoucherView);

        // Hợp đồng cho ô chọn trên chứng từ / đơn hàng (nhẹ, không tính tình hình thực hiện).
        g.MapGet("/options", async (HttpContext ctx, Db db, string? kind) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select id, kind, code, name, partner_id, status, value, end_date from contracts
                where company_id = @companyId and (@kind::text is null or kind = @kind)
                order by sign_date desc, code desc
                """, new { companyId = ctx.CompanyId(), kind = Kind(kind, true) }));
        }).RequirePerm(Perm.VoucherView).ScopeEmpty();

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id, DateTime? asOf) =>
        {
            var companyId = ctx.CompanyId();
            var date = (asOf ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            var r = await conn.QuerySingleOrDefaultAsync<Row>(Select + " where c.id = @id and c.company_id = @companyId", new { id, companyId })
                ?? throw new ErpException("Không tìm thấy hợp đồng.", 404);
            var (docs, orders, open) = await LinkedAsync(conn, companyId, [id], date);
            var profit = await ProfitAsync(conn, [id], date);
            return Results.Ok(new
            {
                contract = Out(r, date, docs, orders, open, profit),
                orders = orders.Where(o => o.ContractId == id).Select(o => new
                {
                    id = o.Id, kind = o.Kind, order_no = o.OrderNo, order_date = o.OrderDate, status = o.Status, description = o.Description, amount = o.Amount,
                }),
                vouchers = docs.Where(d => d.ContractId == id).Select(d => new
                {
                    id = d.Id, voucher_type = d.VoucherType, voucher_no = d.VoucherNo, voucher_date = d.VoucherDate, invoice_no = d.InvoiceNo,
                    status = d.Status, description = d.Description, amount = d.Amount, is_payment = d.IsPayment,
                    remaining = d.IsPayment ? (decimal?)null : d.Amount > 0 ? open.GetValueOrDefault(d.Id) : 0m,
                    paid = d.IsPayment ? (decimal?)null : d.Amount - (d.Amount > 0 ? open.GetValueOrDefault(d.Id) : 0m),
                    advance_left = d.IsPayment && d.Amount > 0 ? open.GetValueOrDefault(d.Id) : (decimal?)null,
                }),
            });
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, ContractInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var v = await ValidateAsync(conn, tx, companyId, null, i);
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into contracts(company_id, kind, code, name, partner_id, sign_date, start_date, end_date, value, prior_invoiced, prior_paid, status,
                    job_id, payment_terms, note, created_by)
                values (@companyId, @Kind, @Code, @Name, @PartnerId, @SignDate::date, @StartDate::date, @EndDate::date, @Value, @PriorInvoiced, @PriorPaid,
                    @Status, @JobId, @PaymentTerms, @Note, @userId)
                returning id
                """, new { companyId, v.Kind, v.Code, v.Name, v.PartnerId, v.SignDate, v.StartDate, v.EndDate, v.Value, v.PriorInvoiced, v.PriorPaid,
                    v.Status, v.JobId, v.PaymentTerms, v.Note, userId = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "contracts", id, $"{v.Code} - {v.Name}");
            await tx.CommitAsync();
            return Results.Ok(new { id, code = v.Code });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, ContractInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var v = await ValidateAsync(conn, tx, companyId, id, i);
            await conn.ExecuteAsync("""
                update contracts set kind = @Kind, code = @Code, name = @Name, partner_id = @PartnerId, sign_date = @SignDate::date, start_date = @StartDate::date,
                    end_date = @EndDate::date, value = @Value, prior_invoiced = @PriorInvoiced, prior_paid = @PriorPaid, status = @Status, job_id = @JobId,
                    payment_terms = @PaymentTerms, note = @Note, updated_by = @userId, updated_at = now()
                where id = @id
                """, new { id, v.Kind, v.Code, v.Name, v.PartnerId, v.SignDate, v.StartDate, v.EndDate, v.Value, v.PriorInvoiced, v.PriorPaid,
                    v.Status, v.JobId, v.PaymentTerms, v.Note, userId = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "contracts", id, $"{v.Code} - {v.Status}");
            await tx.CommitAsync();
            return Results.Ok(new { id, code = v.Code });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var code = await conn.ExecuteScalarAsync<string?>("select code from contracts where id = @id and company_id = @companyId for update", new { id, companyId }, tx)
                ?? throw new ErpException("Không tìm thấy hợp đồng.", 404);
            var linked = await conn.ExecuteScalarAsync<int>(
                "select (select count(*) from vouchers where contract_id = @id) + (select count(*) from orders where contract_id = @id)", new { id }, tx);
            if (linked > 0)
                throw new ErpException($"Hợp đồng {code} đã có {linked} chứng từ / đơn hàng gắn — không xoá được. Hãy chuyển trạng thái sang Huỷ hoặc Đã thanh lý.", 409);
            await conn.ExecuteAsync("delete from contracts where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "contracts", id, code);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);
    }

    /// <summary>
    /// Kiểm hợp đồng gắn vào chứng từ / đơn hàng: cùng đơn vị, đúng loại (bán / mua), cùng đối tượng; hợp đồng đã thanh lý / huỷ chỉ giữ liên kết cũ.
    /// </summary>
    internal static async Task EnsureLinkAsync(IDbConnection conn, IDbTransaction tx, int companyId, int? contractId, string? kind, int? partnerId,
        int? previousContractId, bool anyKind = false)
    {
        if (contractId is not int cid) return;
        if (kind is null && !anyKind) throw new ErpException("Loại chứng từ này không gắn hợp đồng.");
        var c = await conn.QuerySingleOrDefaultAsync<(string Kind, int PartnerId, string Status, string Code)>(
            "select kind, partner_id, status, code from contracts where id = @cid and company_id = @companyId", new { cid, companyId }, tx);
        if (c.Code is null) throw new ErpException("Hợp đồng không thuộc đơn vị đang làm việc.");
        if (!anyKind && c.Kind != kind) throw new ErpException(kind == "sale" ? $"Hợp đồng {c.Code} là hợp đồng mua — chứng từ bán chỉ gắn hợp đồng bán."
            : $"Hợp đồng {c.Code} là hợp đồng bán — chứng từ mua chỉ gắn hợp đồng mua.");
        if (partnerId != c.PartnerId) throw new ErpException($"Hợp đồng {c.Code} ký với đối tượng khác — chọn đúng đối tượng của hợp đồng.");
        if (c.Status != "active" && previousContractId != cid)
            throw new ErpException($"Hợp đồng {c.Code} đã {(c.Status == "done" ? "thanh lý" : "huỷ")}, không gắn thêm chứng từ.");
    }

    private static string? Kind(string? kind, bool allowNull)
    {
        var k = kind?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(k)) return allowNull ? null : throw new ErpException("Chọn loại hợp đồng (bán / mua).");
        return k is "sale" or "purchase" ? k : throw new ErpException("Loại hợp đồng phải là sale hoặc purchase.");
    }

    private static string? Status(string? status, bool allowNull)
    {
        var s = status?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(s)) return allowNull ? null : "active";
        return s is "active" or "done" or "cancelled" ? s : throw new ErpException("Trạng thái hợp đồng không hợp lệ.");
    }

    private sealed record Valid(string Kind, string Code, string Name, int PartnerId, DateTime SignDate, DateTime? StartDate, DateTime? EndDate,
        decimal Value, decimal PriorInvoiced, decimal PriorPaid, string Status, int? JobId, string? PaymentTerms, string? Note);

    private static async Task<Valid> ValidateAsync(IDbConnection conn, IDbTransaction tx, int companyId, int? id, ContractInput i)
    {
        var kind = Kind(i.Kind, false)!;
        var status = Status(i.Status, false)!;
        var name = i.Name?.Trim();
        if (string.IsNullOrEmpty(name)) throw new ErpException("Nhập tên / nội dung hợp đồng.");
        if (name.Length > 300) throw new ErpException("Tên hợp đồng tối đa 300 ký tự.");
        if (i.Value < 0 || i.PriorInvoiced < 0 || i.PriorPaid < 0) throw new ErpException("Giá trị hợp đồng và số đã thực hiện không được âm.");
        // Đã thu / chi vượt số hoá đơn là khoản ứng trước — theo dõi ở công nợ (trả trước), không nhập ở đây.
        if (i.PriorPaid > i.PriorInvoiced) throw new ErpException("Số đã thanh toán trước khi dùng phần mềm không được lớn hơn số đã xuất / nhận hoá đơn.");
        if (i.EndDate is DateTime e && (i.StartDate ?? i.SignDate).Date > e.Date) throw new ErpException("Ngày hết hạn phải sau ngày hiệu lực / ngày ký.");
        var partner = await conn.QuerySingleOrDefaultAsync<(bool IsCustomer, bool IsSupplier, string Name)>(
            "select is_customer, is_supplier, name from partners where id = @PartnerId and company_id = @companyId", new { i.PartnerId, companyId }, tx);
        if (partner.Name is null) throw new ErpException(kind == "sale" ? "Chọn khách hàng của hợp đồng." : "Chọn nhà cung cấp của hợp đồng.");
        if (kind == "sale" && !partner.IsCustomer) throw new ErpException($"{partner.Name} chưa được đánh dấu là khách hàng.");
        if (kind == "purchase" && !partner.IsSupplier) throw new ErpException($"{partner.Name} chưa được đánh dấu là nhà cung cấp.");
        if (i.JobId is int jid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from jobs where id = @jid and company_id = @companyId)", new { jid, companyId }, tx))
            throw new ErpException("Dự án / vụ việc không thuộc đơn vị đang làm việc.");

        if (id is int cid)
        {
            var old = await conn.QuerySingleOrDefaultAsync<(string Kind, int PartnerId)>(
                "select kind, partner_id from contracts where id = @cid and company_id = @companyId for update", new { cid, companyId }, tx);
            if (old.Kind is null) throw new ErpException("Không tìm thấy hợp đồng.", 404);
            if ((old.Kind != kind || old.PartnerId != i.PartnerId) && await conn.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from vouchers where contract_id = @cid) or exists(select 1 from orders where contract_id = @cid)", new { cid }, tx))
                throw new ErpException("Hợp đồng đã có chứng từ / đơn hàng gắn — không đổi loại hợp đồng hay đối tượng được.");
        }

        var code = i.Code?.Trim();
        if (string.IsNullOrEmpty(code))
        {
            var existing = await conn.QueryAsync<string>("select code from contracts where company_id = @companyId", new { companyId }, tx);
            code = Contracts.NextCode(kind, i.SignDate, existing);
        }
        if (code.Length > 50) throw new ErpException("Số hợp đồng tối đa 50 ký tự.");
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from contracts where company_id = @companyId and code = @code and id <> coalesce(@id, 0))",
                new { companyId, code, id }, tx))
            throw new ErpException($"Số hợp đồng {code} đã có.", 409);
        static string? Clean(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Trim()[..Math.Min(s.Trim().Length, max)];
        return new(kind, code, name, i.PartnerId, i.SignDate.Date, i.StartDate?.Date, i.EndDate?.Date, decimal.Round(i.Value, 0),
            decimal.Round(i.PriorInvoiced, 0), decimal.Round(i.PriorPaid, 0), status, i.JobId, Clean(i.PaymentTerms, 500), Clean(i.Note, 1000));
    }

    /// <summary>
    /// Đơn hàng và chứng từ gắn các hợp đồng; số của chứng từ = phát sinh trên TK đầu chứng từ (công nợ / tiền) đến ngày, chỉ chứng từ đã ghi sổ;
    /// số còn nợ của hoá đơn ghi công nợ lấy từ tuổi nợ của đối tượng trên TK đó (chứng từ thu / chi tiền ngay: còn nợ 0).
    /// </summary>
    private static async Task<(List<DocRow> Docs, List<OrderRow> Orders, Dictionary<long, decimal> Open)> LinkedAsync(
        IDbConnection conn, int companyId, int[] ids, DateTime asOf)
    {
        if (ids.Length == 0) return ([], [], []);
        var docs = (await conn.QueryAsync<DocRow>("""
            select v.id as "Id", v.contract_id as "ContractId", v.voucher_type as "VoucherType", v.voucher_no as "VoucherNo",
                   v.voucher_date::timestamp as "VoucherDate", nullif(v.invoice_no, '') as "InvoiceNo", v.header_account as "HeaderAccount",
                   v.partner_id as "PartnerId", v.status as "Status", v.description as "Description",
                   case when v.voucher_type = any(@payTypes) then
                       coalesce((select sum(case when c.kind = 'sale' then l.credit - l.debit else l.debit - l.credit end)
                                 from ledger_entries l
                                 where l.voucher_id = v.id and l.partner_id = v.partner_id and l.posting_date <= @asOf::date
                                   and l.account like case when c.kind = 'sale' then '131%' else '331%' end), 0)
                   else
                       coalesce((select sum(case when v.voucher_type in ('HD', 'TL') then l.debit - l.credit else l.credit - l.debit end)
                                 from ledger_entries l
                                 where l.voucher_id = v.id and l.account = v.header_account and l.posting_date <= @asOf::date), 0)
                   end as "Amount",
                   v.voucher_type = any(@payTypes) as "IsPayment", c.kind as "Kind"
            from vouchers v join contracts c on c.id = v.contract_id
            where v.company_id = @companyId and v.contract_id = any(@ids)
            order by v.voucher_date, v.voucher_no
            """, new { companyId, ids, asOf, payTypes = Contracts.PaymentTypes })).ToList();
        var orders = (await conn.QueryAsync<OrderRow>("""
            select o.id as "Id", o.contract_id as "ContractId", o.kind as "Kind", o.order_no as "OrderNo", o.order_date::timestamp as "OrderDate",
                   o.status as "Status", o.description as "Description", round(o.total_amount * o.exchange_rate, 0) as "Amount"
            from orders o where o.company_id = @companyId and o.contract_id = any(@ids)
            order by o.order_date, o.order_no
            """, new { companyId, ids })).ToList();
        var open = new Dictionary<long, decimal>();
        // Hoá đơn: phần còn nợ; phiếu thu / chi: phần chưa trừ vào hoá đơn (ứng trước) — cùng một lần tính tuổi nợ của đối tượng trên TK.
        foreach (var grp in docs.Where(d => d.Amount > 0 && d.PartnerId is not null && d.DebtAccount is not null).GroupBy(d => (d.DebtAccount!, d.PartnerId!.Value)))
        {
            var aging = await DebtEndpoints.AgingAsync(conn, companyId, grp.Key.Item1, asOf, grp.Key.Item2);
            var remaining = aging.Partners.SelectMany(p => p.AllDocs).Where(d => d.VoucherId is not null)
                .GroupBy(d => d.VoucherId!.Value).ToDictionary(x => x.Key, x => x.Sum(d => d.Remaining));
            var prepaid = aging.Partners.SelectMany(p => p.Prepaid ?? []).Where(d => d.VoucherId is not null)
                .GroupBy(d => d.VoucherId!.Value).ToDictionary(x => x.Key, x => x.Sum(d => d.Amount));
            foreach (var d in grp) open[d.Id] = Math.Min(d.Amount, (d.IsPayment ? prepaid : remaining).GetValueOrDefault(d.Id));
        }
        return (docs, orders, open);
    }

    /// <summary>
    /// Lãi lỗ hợp đồng bán đến ngày: doanh thu (511 trừ 521) và giá vốn (632) của chứng từ gắn hợp đồng; chi phí khác = 632 / 635 / 641 / 642 / 811 ghi vụ việc
    /// của hợp đồng trên chứng từ không gắn hợp đồng (vụ việc dùng chung nhiều hợp đồng thì mỗi hợp đồng đều thấy toàn bộ chi phí đó).
    /// </summary>
    private static async Task<Dictionary<int, (decimal Revenue, decimal Cogs, decimal Other)>> ProfitAsync(IDbConnection conn, int[] ids, DateTime asOf)
    {
        if (ids.Length == 0) return [];
        var own = (await conn.QueryAsync<(int Id, decimal Revenue, decimal Cogs)>("""
            select v.contract_id,
                   coalesce(sum(case when l.account like '511%' or l.account like '521%' then l.credit - l.debit end), 0),
                   coalesce(sum(case when l.account like '632%' then l.debit - l.credit end), 0)
            from ledger_entries l join vouchers v on v.id = l.voucher_id
            where v.contract_id = any(@ids) and l.posting_date <= @asOf::date
            group by v.contract_id
            """, new { ids, asOf })).ToDictionary(x => x.Id, x => (x.Revenue, x.Cogs));
        var other = (await conn.QueryAsync<(int Id, decimal Amount)>("""
            select c.id, coalesce(sum(l.debit - l.credit), 0)
            from contracts c join ledger_entries l on l.company_id = c.company_id and l.job_id = c.job_id
            where c.id = any(@ids) and c.kind = 'sale' and l.posting_date <= @asOf::date and l.account ~ '^(632|635|641|642|811)'
              and not exists (select 1 from vouchers v where v.id = l.voucher_id and v.contract_id = c.id)
            group by c.id
            """, new { ids, asOf })).ToDictionary(x => x.Id, x => x.Amount);
        return ids.ToDictionary(id => id, id =>
        {
            var o = own.GetValueOrDefault(id);
            return (o.Revenue, o.Cogs, other.GetValueOrDefault(id));
        });
    }

    private static object Out(Row r, DateTime asOf, List<DocRow> docs, List<OrderRow> orders, Dictionary<long, decimal> open,
        Dictionary<int, (decimal Revenue, decimal Cogs, decimal Other)> profit)
    {
        var pr = r.Kind == "sale" ? profit.GetValueOrDefault(r.Id) : default;
        var mine = docs.Where(d => d.ContractId == r.Id).ToList();
        var ordered = orders.Where(o => o.ContractId == r.Id && o.Status != "cancelled").Sum(o => o.Amount);
        var p = Contracts.Progress(r.Value, r.PriorInvoiced, r.PriorPaid, r.Status, r.EndDate, asOf, ordered,
            mine.Select(d => new ContractDoc(d.Id, d.Amount, d.Amount > 0 ? open.GetValueOrDefault(d.Id) : 0, d.IsPayment)));
        return new
        {
            id = r.Id, kind = r.Kind, code = r.Code, name = r.Name, partner_id = r.PartnerId, partner_code = r.PartnerCode, partner_name = r.PartnerName,
            sign_date = r.SignDate, start_date = r.StartDate, end_date = r.EndDate, value = r.Value, prior_invoiced = r.PriorInvoiced, prior_paid = r.PriorPaid,
            status = r.Status, job_id = r.JobId, job_code = r.JobCode, payment_terms = r.PaymentTerms, note = r.Note,
            ordered = p.Ordered, invoiced = p.Invoiced, paid = p.Paid, outstanding = p.Outstanding, remaining_value = p.RemainingValue,
            percent = p.Percent, days_left = p.DaysLeft, alert = p.Alert, advance = p.Advance,
            revenue = r.Kind == "sale" ? pr.Revenue : (decimal?)null, cogs = r.Kind == "sale" ? pr.Cogs : (decimal?)null,
            gross_profit = r.Kind == "sale" ? pr.Revenue - pr.Cogs : (decimal?)null, other_costs = r.Kind == "sale" ? pr.Other : (decimal?)null,
            profit = r.Kind == "sale" ? pr.Revenue - pr.Cogs - pr.Other : (decimal?)null,
            voucher_count = mine.Count, order_count = orders.Count(o => o.ContractId == r.Id),
        };
    }
}
