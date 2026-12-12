using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record ServiceContractInput(string Code, string Name, int PartnerId, DateTime StartDate, DateTime EndDate, int IntervalMonths, decimal Fee,
    string? Note, bool IsActive, List<string>? Serials);

/// <summary>Hợp đồng dịch vụ / bảo trì (146): thiết bị (serial) được phục vụ, chu kỳ bảo trì; lịch bảo trì các kỳ đến hạn và phiếu bảo trì đã lập.</summary>
public static class ServiceContractEndpoints
{
    private sealed record ContractRow(int Id, string Code, string Name, int PartnerId, string PartnerName, DateTime StartDate, DateTime EndDate, int IntervalMonths, bool IsActive);

    /// <summary>Các kỳ bảo trì trong khoảng ngày của các hợp đồng (đang hiệu lực), kèm phiếu bảo trì đã lập cho kỳ đó.</summary>
    internal static async Task<List<object>> ScheduleAsync(System.Data.IDbConnection conn, int companyId, DateTime? from, DateTime? to, int? contractId)
    {
        var contracts = (await conn.QueryAsync<ContractRow>("""
            select c.id, c.code, c.name, c.partner_id, p.name as partner_name, c.start_date::timestamp as start_date, c.end_date::timestamp as end_date,
                   c.interval_months, c.is_active
            from service_contracts c join partners p on p.id = c.partner_id
            where c.company_id = @companyId and (@contractId::int is null or c.id = @contractId) and (c.is_active or @contractId::int is not null)
            """, new { companyId, contractId })).ToList();
        var tickets = (await conn.QueryAsync<(int ContractId, DateTime Planned, int Id, string No, string Status, DateTime Received)>("""
            select contract_id, planned_date::timestamp, id, claim_no, status, received_date::timestamp from warranty_claims
            where company_id = @companyId and planned_date is not null
            """, new { companyId })).ToDictionary(t => (t.ContractId, t.Planned));
        var today = DateTime.Today;
        return contracts.SelectMany(c => ServiceContractRules.Visits(c.StartDate, c.EndDate, c.IntervalMonths)
                .Where(d => (from is null || d >= from.Value.Date) && (to is null || d <= to.Value.Date))
                .Select(d =>
                {
                    var has = tickets.TryGetValue((c.Id, d), out var t);
                    return (object)new
                    {
                        contract_id = c.Id, contract_code = c.Code, contract_name = c.Name, partner_id = c.PartnerId, partner_name = c.PartnerName, planned_date = d,
                        ticket_id = has ? t.Id : (int?)null, ticket_no = has ? t.No : null, ticket_status = has ? t.Status : null,
                        state = has ? (t.Status is "done" or "returned" ? "done" : "open") : d < today ? "overdue" : (d - today).TotalDays <= 7 ? "soon" : "planned",
                    };
                }))
            .OrderBy(x => ((dynamic)x).planned_date).ToList();
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/service-contracts").RequireAuthorization().CompanyScope();

        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select c.id, c.code, c.name, c.partner_id, p.code as partner_code, p.name as partner_name, c.start_date, c.end_date, c.interval_months, c.fee,
                       c.note, c.is_active, (select count(*) from service_contract_serials x where x.contract_id = c.id)::int as serial_count,
                       (select count(*) from warranty_claims w where w.contract_id = c.id)::int as ticket_count,
                       c.is_active and current_date between c.start_date and c.end_date as in_force
                from service_contracts c join partners p on p.id = c.partner_id
                where c.company_id = @companyId order by c.is_active desc, c.end_date desc, c.code
                """, new { companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from service_contracts where id = @id and company_id = @companyId)", new { id, companyId }))
                throw new ErpException("Không tìm thấy hợp đồng dịch vụ.", 404);
            var serials = await conn.QueryAsync("""
                select s.id, s.serial_no, i.code as item_code, i.name as item_name from service_contract_serials x join serials s on s.id = x.serial_id
                join items i on i.id = s.item_id where x.contract_id = @id order by i.code, s.serial_no
                """, new { id });
            var tickets = await conn.QueryAsync("""
                select id, claim_no, received_date, kind, status, planned_date, issue from warranty_claims where contract_id = @id order by received_date desc
                """, new { id });
            return Results.Ok(new { serials, tickets, visits = await ScheduleAsync(conn, companyId, null, null, id) });
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/schedule", async (HttpContext ctx, Db db, DateTime? from, DateTime? to) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await ScheduleAsync(conn, ctx.CompanyId(), from, to, null));
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, ServiceContractInput input) =>
            Results.Ok(new { id = await SaveAsync(db, ctx.CompanyId(), ctx.UserId(), null, input) })).RequirePerm(Perm.VoucherEdit);
        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, ServiceContractInput input) =>
            Results.Ok(new { id = await SaveAsync(db, ctx.CompanyId(), ctx.UserId(), id, input) })).RequirePerm(Perm.VoucherEdit);
        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warranty_claims where contract_id = @id)", new { id }))
                throw new ErpException("Hợp đồng đã có phiếu dịch vụ — không xoá được, hãy bỏ chọn Đang hiệu lực.", 409);
            var n = await conn.ExecuteAsync("delete from service_contracts where id = @id and company_id = @companyId", new { id, companyId });
            if (n == 0) throw new ErpException("Không tìm thấy hợp đồng dịch vụ.", 404);
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "delete", "service-contract", id);
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);
    }

    /// <summary>Lưu hợp đồng: khách hàng của đơn vị; serial ghi theo số serial (phải có trong hệ thống, không trùng mã ở nhiều mặt hàng — khi trùng ghi MÃHÀNG/SERIAL).</summary>
    private static async Task<int> SaveAsync(Db db, int companyId, int userId, int? id, ServiceContractInput i)
    {
        if (string.IsNullOrWhiteSpace(i.Code)) throw new ErpException("Chưa nhập số hợp đồng.");
        if (string.IsNullOrWhiteSpace(i.Name)) throw new ErpException("Chưa nhập nội dung hợp đồng.");
        if (i.EndDate.Date < i.StartDate.Date) throw new ErpException("Ngày hết hạn phải sau ngày bắt đầu.");
        if (i.IntervalMonths is < 0 or > 60) throw new ErpException("Chu kỳ bảo trì từ 0 đến 60 tháng.");
        if (i.Fee < 0) throw new ErpException("Phí hợp đồng không được âm.");
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where id = @p and company_id = @companyId and is_customer)",
                new { p = i.PartnerId, companyId }, tx))
            throw new ErpException("Hãy chọn khách hàng.");
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from service_contracts where company_id = @companyId and code = @code and id <> coalesce(@id, 0))",
                new { companyId, code = i.Code.Trim(), id }, tx))
            throw new ErpException($"Số hợp đồng {i.Code.Trim()} đã có.");
        var serialIds = new List<long>();
        foreach (var raw in SerialRules.Normalize("Thiết bị", i.Serials))
        {
            var parts = raw.Split('/', 2);
            var (itemCode, no) = parts.Length == 2 ? (parts[0].Trim(), parts[1].Trim()) : ((string?)null, raw);
            var found = (await conn.QueryAsync<long>("""
                select s.id from serials s join items it on it.id = s.item_id
                where s.company_id = @companyId and s.serial_no = @no and (@itemCode::text is null or it.code = @itemCode)
                """, new { companyId, no, itemCode }, tx)).ToList();
            if (found.Count == 0) throw new ErpException($"Serial {raw} chưa có trong hệ thống.");
            if (found.Count > 1) throw new ErpException($"Serial {raw} có ở nhiều mặt hàng — ghi MÃHÀNG/{no}.");
            serialIds.Add(found[0]);
        }
        var p = new { companyId, userId, id, code = i.Code.Trim(), name = i.Name.Trim(), i.PartnerId, start = i.StartDate.Date, end = i.EndDate.Date,
            i.IntervalMonths, i.Fee, note = string.IsNullOrWhiteSpace(i.Note) ? null : i.Note.Trim(), i.IsActive };
        int rid;
        if (id is int eid)
        {
            // Phiếu bảo trì đã lập theo kỳ: không đổi ngày bắt đầu / chu kỳ làm lệch kỳ đã lập.
            var old = await conn.QuerySingleOrDefaultAsync<(DateTime Start, int Interval)>(
                "select start_date::timestamp, interval_months from service_contracts where id = @eid and company_id = @companyId", new { eid, companyId }, tx);
            if (old.Start == default) throw new ErpException("Không tìm thấy hợp đồng dịch vụ.", 404);
            if ((old.Start != p.start || old.Interval != p.IntervalMonths) && await conn.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from warranty_claims where contract_id = @eid and planned_date is not null)", new { eid }, tx))
                throw new ErpException("Đã lập phiếu bảo trì theo kỳ — không đổi ngày bắt đầu, chu kỳ bảo trì được.");
            await conn.ExecuteAsync("""
                update service_contracts set code = @code, name = @name, partner_id = @PartnerId, start_date = @start, end_date = @end, interval_months = @IntervalMonths,
                    fee = @Fee, note = @note, is_active = @IsActive where id = @id
                """, p, tx);
            await conn.ExecuteAsync("delete from service_contract_serials where contract_id = @eid", new { eid }, tx);
            rid = eid;
        }
        else
            rid = await conn.ExecuteScalarAsync<int>("""
                insert into service_contracts(company_id, code, name, partner_id, start_date, end_date, interval_months, fee, note, is_active, created_by)
                values (@companyId, @code, @name, @PartnerId, @start, @end, @IntervalMonths, @Fee, @note, @IsActive, @userId) returning id
                """, p, tx);
        foreach (var sid in serialIds.Distinct())
            await conn.ExecuteAsync("insert into service_contract_serials(contract_id, serial_id) values (@rid, @sid)", new { rid, sid }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, id is null ? "create" : "update", "service-contract", rid, $"{p.code} {serialIds.Count} serial");
        await tx.CommitAsync();
        return rid;
    }
}
