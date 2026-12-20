using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record DeferredRevenueInput(string Code, string Name, int? PartnerId, long? SourceVoucherId, DateTime StartMonth, int Months, decimal Amount,
    decimal AllocatedBefore, string? DeferredAccount, string RevenueAccount, int? JobId, string? Description, bool IsActive = true);

/// <summary>Doanh thu chưa thực hiện (TK 3387) phân bổ nhiều kỳ (143): danh mục khoản nhận trước, lịch phân bổ; phân bổ hằng tháng ở Thực hiện cuối kỳ.</summary>
public static class DeferredRevenueEndpoints
{
    /// <summary>Số đã phân bổ trên sổ của các khoản đến hết tháng trước (y, m) — <paramref name="before"/> = true; hoặc mọi tháng.</summary>
    private const string BooksSql = """
        select deferred_id, sum(amount) from deferred_revenue_lines
        where company_id = @companyId and (not @before or year * 12 + month < @y * 12 + @m)
        group by deferred_id
        """;

    internal sealed record Row(int Id, string Code, string Name, int? PartnerId, int? JobId, DateTime StartMonth, int Months, decimal Amount,
        decimal AllocatedBefore, string DeferredAccount, string RevenueAccount, bool IsActive);

    /// <summary>Bút toán phân bổ tháng (y, m) của mọi khoản đang theo dõi: Nợ TK 3387 / Có TK doanh thu, theo khách hàng / vụ việc của khoản.</summary>
    internal static async Task<List<(Row Row, decimal Amount)>> DueAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction? tx, int companyId, int y, int m)
    {
        var rows = await conn.QueryAsync<Row>("""
            select id, code, name, partner_id, job_id, start_month::timestamp as start_month, months, amount, allocated_before, deferred_account,
                   revenue_account, is_active
            from deferred_revenues where company_id = @companyId and is_active and start_month <= make_date(@y, @m, 1)
            order by code
            """, new { companyId, y, m }, tx);
        var books = (await conn.QueryAsync<(int Id, decimal Amount)>(BooksSql, new { companyId, before = true, y, m }, tx)).ToDictionary(x => x.Id, x => x.Amount);
        return rows.Select(r => (r, DeferredRevenueRules.Due(r.Amount, r.Months, r.StartMonth, r.AllocatedBefore, books.GetValueOrDefault(r.Id), y, m)))
            .Where(x => x.Item2 > 0).ToList();
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/deferred-revenues").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var list = (await conn.QueryAsync("""
                select d.id, d.code, d.name, d.partner_id, p.code as partner_code, p.name as partner_name, d.source_voucher_id, v.voucher_no as source_voucher_no,
                       v.voucher_type as source_voucher_type, d.start_month, d.months, d.amount, d.allocated_before, d.deferred_account, d.revenue_account,
                       d.job_id, j.code as job_code, d.description, d.is_active,
                       d.allocated_before + coalesce(l.amount, 0) as allocated, d.amount - d.allocated_before - coalesce(l.amount, 0) as remaining,
                       l.last_period, coalesce(l.cnt, 0)::int as line_count,
                       (d.start_month + make_interval(months => d.months - 1))::date as end_month,
                       d.service_contract_id, sc.code as service_contract_code
                from deferred_revenues d
                left join service_contracts sc on sc.id = d.service_contract_id
                left join partners p on p.id = d.partner_id
                left join jobs j on j.id = d.job_id
                left join vouchers v on v.id = d.source_voucher_id
                left join lateral (select sum(x.amount) as amount, count(*) as cnt, max(make_date(x.year, x.month, 1)) as last_period
                                   from deferred_revenue_lines x where x.deferred_id = d.id) l on true
                where d.company_id = @companyId
                order by d.start_month desc, d.code
                """, new { companyId })).ToList();
            return Results.Ok(list);
        }).RequirePerm(Perm.CatView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var r = await conn.QuerySingleOrDefaultAsync<Row>("""
                select id, code, name, partner_id, job_id, start_month::timestamp as start_month, months, amount, allocated_before, deferred_account,
                       revenue_account, is_active
                from deferred_revenues where id = @id and company_id = @companyId
                """, new { id, companyId }) ?? throw new ErpException("Không tìm thấy khoản doanh thu chưa thực hiện.", 404);
            var lines = (await conn.QueryAsync<(int Year, int Month, decimal Amount, long VoucherId, string VoucherNo)>("""
                select x.year, x.month, x.amount, x.voucher_id, v.voucher_no from deferred_revenue_lines x join vouchers v on v.id = x.voucher_id
                where x.deferred_id = @id order by x.year, x.month
                """, new { id })).ToDictionary(x => (x.Year, x.Month));
            // Lịch theo kế hoạch + số thực tế đã phân bổ trên sổ; số đã phân bổ trước khi dùng phần mềm tính vào các tháng đầu.
            var before = r.AllocatedBefore;
            var schedule = DeferredRevenueRules.Schedule(r.Amount, r.Months, r.StartMonth).Select(p =>
            {
                var pre = Math.Min(before, p.Amount);
                before -= pre;
                lines.TryGetValue((p.Year, p.Month), out var act);
                return new
                {
                    year = p.Year, month = p.Month, planned = p.Amount, cumulative = p.Cumulative, before = pre,
                    allocated = act.VoucherNo is null ? (decimal?)null : act.Amount, voucher_id = act.VoucherNo is null ? (long?)null : act.VoucherId,
                    voucher_no = act.VoucherNo,
                };
            }).ToList();
            // Tháng phân bổ bù ngoài lịch (sau tháng cuối, vd tháng cuối bị bỏ sót).
            var extra = lines.Values.Where(x => !schedule.Any(s => s.year == x.Year && s.month == x.Month))
                .Select(x => new { year = x.Year, month = x.Month, planned = 0m, cumulative = r.Amount, before = 0m, allocated = (decimal?)x.Amount,
                    voucher_id = (long?)x.VoucherId, voucher_no = x.VoucherNo });
            return Results.Ok(new { schedule = schedule.Concat(extra) });
        }).RequirePerm(Perm.CatView);

        // Chứng từ đã ghi sổ có ghi Có TK 3387 chưa gắn khoản nào — lập khoản từ chứng từ.
        g.MapGet("/sources", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select e.voucher_id, v.voucher_type, v.voucher_no, e.posting_date, e.account, e.partner_id, p.code as partner_code, p.name as partner_name,
                       sum(e.credit - e.debit) as amount, min(coalesce(e.description, v.description)) as description
                from ledger_entries e join vouchers v on v.id = e.voucher_id left join partners p on p.id = e.partner_id
                where e.company_id = @companyId and e.account like '3387%' and v.voucher_type <> 'DT'
                  and not exists(select 1 from deferred_revenues d where d.source_voucher_id = e.voucher_id)
                group by e.voucher_id, v.voucher_type, v.voucher_no, e.posting_date, e.account, e.partner_id, p.code, p.name
                having sum(e.credit - e.debit) > 0
                order by e.posting_date desc, v.voucher_no
                limit 300
                """, new { companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.CatView);

        g.MapPost("", async (HttpContext ctx, Db db, DeferredRevenueInput input) =>
            Results.Ok(new { id = await SaveAsync(db, ctx.CompanyId(), ctx.UserId(), null, input) })).RequirePerm(Perm.CatEdit);
        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, DeferredRevenueInput input) =>
            Results.Ok(new { id = await SaveAsync(db, ctx.CompanyId(), ctx.UserId(), id, input) })).RequirePerm(Perm.CatEdit);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await OwnRecord.EnsureAsync(conn, null, "deferred_revenues", id, companyId, "Không tìm thấy khoản doanh thu chưa thực hiện.");
            await EnsureNotContractAsync(conn, null, id);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from deferred_revenue_lines where deferred_id = @id)", new { id }))
                throw new ErpException("Khoản đã phân bổ ở cuối kỳ, không xoá được — huỷ các tháng đã phân bổ trước, hoặc bỏ chọn Đang theo dõi để ngừng.", 409);
            var n = await conn.ExecuteAsync("delete from deferred_revenues where id = @id and company_id = @companyId", new { id, companyId });
            if (n == 0) throw new ErpException("Không tìm thấy khoản doanh thu chưa thực hiện.", 404);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "deferred-revenue", id);
            return Results.Ok();
        }).RequirePerm(Perm.CatEdit);
    }

    private static async Task<int> SaveAsync(Db db, int companyId, int userId, int? id, DeferredRevenueInput i)
    {
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        if (id is int eid)
        {
            await OwnRecord.EnsureAsync(conn, tx, "deferred_revenues", eid, companyId, "Không tìm thấy khoản doanh thu chưa thực hiện.");
            await EnsureNotContractAsync(conn, tx, eid);
        }
        var rid = await SaveInTxAsync(conn, tx, companyId, userId, id, i, null);
        await tx.CommitAsync();
        return rid;
    }

    /// <summary>Khoản do hợp đồng dịch vụ tự lập (152) chỉ sửa / xoá qua hợp đồng.</summary>
    private static async Task EnsureNotContractAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction? tx, int id)
    {
        var code = await conn.ExecuteScalarAsync<string?>("""
            select c.code from deferred_revenues d join service_contracts c on c.id = d.service_contract_id where d.id = @id
            """, new { id }, tx);
        if (code is not null)
            throw new ErpException($"Khoản này lập tự động theo hợp đồng dịch vụ {code} — sửa phí, thời hạn, TK doanh thu trên hợp đồng dịch vụ.", 409);
    }

    /// <summary>Lưu khoản trong giao dịch có sẵn; <paramref name="serviceContractId"/> = hợp đồng dịch vụ tự lập khoản (152).</summary>
    internal static async Task<int> SaveInTxAsync(System.Data.Common.DbConnection conn, System.Data.Common.DbTransaction tx, int companyId, int userId, int? id,
        DeferredRevenueInput i, int? serviceContractId)
    {
        var deferred = string.IsNullOrWhiteSpace(i.DeferredAccount) ? "3387" : i.DeferredAccount.Trim();
        var revenue = i.RevenueAccount?.Trim() ?? "";
        DeferredRevenueRules.Validate(i.Code, i.Name, i.Amount, i.Months, i.AllocatedBefore, deferred, revenue);
        var start = new DateTime(i.StartMonth.Year, i.StartMonth.Month, 1);
        var accounts = await VoucherService.LoadAccounts(conn, tx, companyId);
        foreach (var a in new[] { deferred, revenue })
            if (!accounts.TryGetValue(a, out var acc) || !acc.IsDetail || !acc.IsActive)
                throw new ErpException($"TK {a} không có trong hệ thống tài khoản hoặc không phải TK chi tiết đang dùng.");
        if (i.PartnerId is int pid && !await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from partners where id = @pid and company_id = @companyId)", new { pid, companyId }, tx))
            throw new ErpException("Đối tượng không thuộc đơn vị đang làm việc.");
        if (i.JobId is int jid && !await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from jobs where id = @jid and company_id = @companyId)", new { jid, companyId }, tx))
            throw new ErpException("Vụ việc không thuộc đơn vị đang làm việc.");
        if (i.SourceVoucherId is long sv && !await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from vouchers where id = @sv and company_id = @companyId)", new { sv, companyId }, tx))
            throw new ErpException("Chứng từ gốc không thuộc đơn vị đang làm việc.");
        if (await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from deferred_revenues where company_id = @companyId and code = @code and id <> coalesce(@id, 0))",
                new { companyId, code = i.Code.Trim(), id }, tx))
            throw new ErpException($"Mã {i.Code.Trim()} đã có.");
        var p = new
        {
            companyId, userId, id, code = i.Code.Trim(), name = i.Name.Trim(), i.PartnerId, i.SourceVoucherId, start, i.Months, i.Amount, i.AllocatedBefore,
            deferred, revenue, i.JobId, description = string.IsNullOrWhiteSpace(i.Description) ? null : i.Description.Trim(), i.IsActive, serviceContractId,
        };
        int rid;
        if (id is int eid)
        {
            var old = await conn.QuerySingleOrDefaultAsync<(string Deferred, string Revenue, decimal Before, DateTime Start)>(
                "select deferred_account, revenue_account, allocated_before, start_month::timestamp from deferred_revenues where id = @eid and company_id = @companyId for update",
                new { eid, companyId }, tx);
            if (old.Deferred is null) throw new ErpException("Không tìm thấy khoản doanh thu chưa thực hiện.", 404);
            var books = await conn.ExecuteScalarAsync<decimal>("select coalesce(sum(amount), 0) from deferred_revenue_lines where deferred_id = @eid", new { eid }, tx);
            if (books > 0)
            {
                // Đã phân bổ trên sổ: TK, tháng bắt đầu, số phân bổ trước giữ nguyên (các tháng đã ghi dựa trên đó); tổng tiền / số tháng đổi được — tháng sau tính lại.
                if (old.Deferred != deferred || old.Revenue != revenue || old.Before != i.AllocatedBefore || old.Start != start)
                    throw new ErpException(serviceContractId is null
                        ? "Khoản đã phân bổ ở cuối kỳ: không đổi TK, tháng bắt đầu, số đã phân bổ trước được (chỉ đổi số tiền, số tháng, nội dung)."
                        : "Phí hợp đồng đã phân bổ ở cuối kỳ: không đổi TK doanh thu, ngày bắt đầu (sang tháng khác) được — chỉ đổi phí, ngày hết hạn, nội dung.");
                if (i.Amount < i.AllocatedBefore + books)
                    throw new ErpException($"{(serviceContractId is null ? "Số tiền" : "Phí hợp đồng")} không được nhỏ hơn số đã phân bổ ({(i.AllocatedBefore + books).ToString("#,0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"))}).");
            }
            await conn.ExecuteAsync("""
                update deferred_revenues set code = @code, name = @name, partner_id = @PartnerId, source_voucher_id = @SourceVoucherId, start_month = @start::date,
                    months = @Months, amount = @Amount, allocated_before = @AllocatedBefore, deferred_account = @deferred, revenue_account = @revenue,
                    job_id = @JobId, description = @description, is_active = @IsActive, service_contract_id = @serviceContractId, updated_by = @userId, updated_at = now()
                where id = @id
                """, p, tx);
            rid = eid;
        }
        else
            rid = await conn.ExecuteScalarAsync<int>("""
                insert into deferred_revenues(company_id, code, name, partner_id, source_voucher_id, start_month, months, amount, allocated_before,
                    deferred_account, revenue_account, job_id, description, is_active, created_by, service_contract_id)
                values (@companyId, @code, @name, @PartnerId, @SourceVoucherId, @start::date, @Months, @Amount, @AllocatedBefore, @deferred, @revenue,
                    @JobId, @description, @IsActive, @userId, @serviceContractId)
                returning id
                """, p, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, id is null ? "create" : "update", "deferred-revenue", rid, $"{p.code} {p.Amount:0}/{p.Months}");
        return rid;
    }
}
