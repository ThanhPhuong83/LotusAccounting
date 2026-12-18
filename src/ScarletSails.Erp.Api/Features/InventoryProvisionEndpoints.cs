using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record InventoryProvisionLineInput(int ItemId, decimal NrvPrice, string? Basis);
public sealed record InventoryProvisionInput(DateTime Date, string? Account, string? ExpenseAccount, string? Note, List<InventoryProvisionLineInput>? Lines);

/// <summary>
/// Dự phòng giảm giá hàng tồn kho (TT 48/2019 Điều 4): bảng tổng hợp từng mặt hàng tồn tại ngày lập — số lượng, giá gốc trên sổ kho,
/// giá trị thuần có thể thực hiện được (người dùng nhập), mức dự phòng; so với số dư TK 2294 → phiếu trích thêm Nợ 632 / Có 2294 hoặc hoàn nhập.
/// </summary>
public static class InventoryProvisionEndpoints
{
    private sealed record StockRow(int ItemId, string Code, string Name, string Unit, string ItemType, string? InventoryAccount, decimal Quantity, decimal Cost);

    private static string Acc(string? a, string def) => string.IsNullOrWhiteSpace(a) ? def : a.Trim();

    /// <summary>Tồn kho từng mặt hàng (mọi kho) tại ngày: tồn đầu kỳ + nhập − xuất đến ngày; chỉ mặt hàng còn số lượng.</summary>
    private static async Task<List<StockRow>> StockAsync(IDbConnection conn, IDbTransaction? tx, int companyId, DateTime date)
        => (await conn.QueryAsync<StockRow>("""
            select i.id as "ItemId", i.code as "Code", i.name as "Name", i.unit as "Unit", i.item_type as "ItemType", i.inventory_account as "InventoryAccount",
                   sum(x.q) as "Quantity", sum(x.v) as "Cost"
            from (
                select item_id, quantity as q, value as v from item_openings where company_id = @companyId
                union all
                select item_id, qty_in - qty_out, value_in - value_out from stock_entries where company_id = @companyId and posting_date <= @date::date
            ) x join items i on i.id = x.item_id
            group by i.id, i.code, i.name, i.unit, i.item_type, i.inventory_account
            having sum(x.q) > 0
            order by i.code
            """, new { companyId, date = date.Date }, tx)).ToList();

    private static Task<decimal> CreditBalance(IDbConnection conn, IDbTransaction? tx, int companyId, string prefix, DateTime date)
        => conn.ExecuteScalarAsync<decimal>("""
            select coalesce((select sum(credit - debit) from opening_balances where company_id = @companyId and account like @p), 0)
                 + coalesce((select sum(credit - debit) from ledger_entries where company_id = @companyId and account like @p and posting_date <= @date::date), 0)
            """, new { companyId, p = prefix + "%", date = date.Date }, tx);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/inventory-provisions").RequireAuthorization().CompanyScope();

        // Bảng tính tại ngày: tồn kho, giá trị thuần lần lập gần nhất (gợi ý), giá bán gần nhất (tham khảo), số dư TK dự phòng.
        g.MapGet("/plan", async (HttpContext ctx, Db db, DateTime? date, string? account) =>
        {
            var companyId = ctx.CompanyId();
            var at = (date ?? DateTime.Today).Date;
            var acc = Acc(account, "2294");
            await using var conn = await db.OpenAsync();
            var stock = await StockAsync(conn, null, companyId, at);
            var ids = stock.Select(s => s.ItemId).ToArray();
            var saved = (await conn.QueryAsync<(int ItemId, decimal Nrv, string? Basis, DateTime Date)>("""
                select distinct on (l.item_id) l.item_id, l.nrv_price, l.basis, p.provision_date::timestamp
                from inventory_provision_lines l join inventory_provisions p on p.id = l.provision_id
                where p.company_id = @companyId and p.provision_date <= @at::date and l.item_id = any(@ids)
                order by l.item_id, p.provision_date desc, p.id desc
                """, new { companyId, at, ids })).ToDictionary(x => x.ItemId);
            // Giá bán gần nhất (đã trừ chiết khấu, quy VND, theo đơn vị cơ bản) — chỉ để tham khảo khi ước tính giá trị thuần.
            var sales = (await conn.QueryAsync<(int ItemId, decimal Price, DateTime Date)>("""
                select distinct on (tl.item_id) tl.item_id, round(tl.net_vnd / tl.quantity, 2), v.voucher_date::timestamp
                from trade_lines tl join vouchers v on v.id = tl.voucher_id
                where v.company_id = @companyId and v.voucher_type = 'HD' and v.status = 'posted' and v.voucher_date <= @at::date
                  and tl.quantity > 0 and tl.item_id = any(@ids)
                order by tl.item_id, v.voucher_date desc, v.id desc
                """, new { companyId, at, ids })).ToDictionary(x => x.ItemId);
            var dirty = await conn.ExecuteScalarAsync<DateTime?>("select dirty_from::timestamp from cost_recalc_state where company_id = @companyId", new { companyId });
            return Results.Ok(new
            {
                date = at, account = acc, existing = await CreditBalance(conn, null, companyId, acc, at),
                cost_dirty_from = dirty is DateTime d && d.Date <= at ? d : (DateTime?)null,
                lines = stock.Select(s =>
                {
                    var sv = saved.TryGetValue(s.ItemId, out var x) ? x : ((int, decimal, string?, DateTime)?)null;
                    var sale = sales.TryGetValue(s.ItemId, out var y) ? y : ((int, decimal, DateTime)?)null;
                    return new
                    {
                        item_id = s.ItemId, code = s.Code, name = s.Name, unit = s.Unit, item_type = s.ItemType, inventory_account = s.InventoryAccount,
                        quantity = s.Quantity, cost = s.Cost, unit_cost = Math.Round(s.Cost / s.Quantity, 2),
                        nrv_price = sv?.Item2, basis = sv?.Item3, nrv_date = sv?.Item4,
                        last_sale_price = sale?.Item2, last_sale_date = sale?.Item3,
                    };
                }),
            });
        }).RequirePerm(Perm.ReportView);

        g.MapPost("", async (HttpContext ctx, Db db, VoucherService vouchers, InventoryProvisionInput i) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            var acc = Acc(i.Account, "2294");
            var exp = Acc(i.ExpenseAccount, "632");
            if (!acc.StartsWith("229")) throw new ErpException("TK dự phòng phải là 229x (2294).");
            if (!exp.StartsWith("632")) throw new ErpException("Dự phòng giảm giá hàng tồn kho ghi vào giá vốn hàng bán: TK 632.");
            var input = i.Lines ?? [];
            if (input.GroupBy(l => l.ItemId).Any(x => x.Count() > 1)) throw new ErpException("Mỗi mặt hàng chỉ một dòng.");
            if (input.Any(l => l.NrvPrice < 0 || decimal.Round(l.NrvPrice, 2) != l.NrvPrice)) throw new ErpException("Giá trị thuần không âm, tối đa 2 số lẻ.");
            var date = i.Date.Date;
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('inv-provision:' || @companyId))", new { companyId }, tx);
            if (await conn.ExecuteScalarAsync<DateTime?>(
                    "select max(provision_date)::timestamp from inventory_provisions where company_id = @companyId", new { companyId }, tx) is DateTime last && last.Date > date)
                throw new ErpException($"Đã có lần lập dự phòng ngày {last:dd'/'MM'/'yyyy}, sau ngày này — huỷ lần đó trước nếu muốn lập lại.");
            var stock = (await StockAsync(conn, tx, companyId, date)).ToDictionary(s => s.ItemId);
            var lines = new List<(InventoryProvisionLineInput In, StockRow S, decimal Provision)>();
            foreach (var l in input)
            {
                if (!stock.TryGetValue(l.ItemId, out var s))
                    throw new ErpException($"Mặt hàng (id {l.ItemId}) không còn tồn kho ngày {date:dd'/'MM'/'yyyy}.");
                lines.Add((l, s, InventoryProvisionRules.Line(s.Quantity, s.Cost, l.NrvPrice)));
            }
            var required = lines.Sum(l => l.Provision);
            var existing = await CreditBalance(conn, tx, companyId, acc, date);
            var diff = required - existing;
            long? vid = null;
            string? no = null;
            if (diff != 0)
            {
                var up = diff > 0;
                var desc = up ? $"Trích lập dự phòng giảm giá hàng tồn kho đến {date:dd'/'MM'/'yyyy}" : $"Hoàn nhập dự phòng giảm giá hàng tồn kho đến {date:dd'/'MM'/'yyyy}";
                vid = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, new VoucherInput("PK", null, date, null, null, null, null, null,
                    desc, "VND", 1, null, null, 0, true, [new(up ? exp : acc, up ? acc : exp, Math.Abs(diff), desc, null, null)]));
                no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            }
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into inventory_provisions(company_id, provision_date, account, expense_account, required, existing, voucher_id, note, created_by)
                values (@companyId, @date::date, @acc, @exp, @required, @existing, @vid, @note, @userId) returning id
                """, new { companyId, date, acc, exp, required, existing, vid, note = string.IsNullOrWhiteSpace(i.Note) ? null : i.Note.Trim(), userId }, tx);
            foreach (var (l, s, p) in lines)
                await conn.ExecuteAsync("""
                    insert into inventory_provision_lines(provision_id, item_id, quantity, cost, nrv_price, provision, basis)
                    values (@id, @ItemId, @Quantity, @Cost, @NrvPrice, @p, @basis)
                    """, new { id, s.ItemId, s.Quantity, s.Cost, l.NrvPrice, p, basis = string.IsNullOrWhiteSpace(l.Basis) ? null : l.Basis.Trim() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "create", "inventory_provisions", id,
                $"{date:dd/MM/yyyy}: cần có {FinancialReports.Fmt(required)}, số dư {FinancialReports.Fmt(existing)}{(no is null ? "" : ", " + no)}");
            await tx.CommitAsync();
            return Results.Ok(new { id, voucher_id = vid, voucher_no = no, required, existing, difference = diff });
        }).RequirePerm(Perm.VoucherPost);

        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select p.id, p.provision_date, p.account, p.expense_account, p.required, p.existing, p.required - p.existing as difference,
                       p.voucher_id, v.voucher_no, p.note, p.created_at, (select count(*) from inventory_provision_lines l where l.provision_id = p.id) as items
                from inventory_provisions p left join vouchers v on v.id = p.voucher_id
                where p.company_id = @companyId order by p.provision_date desc, p.id desc
                """, new { companyId = ctx.CompanyId() }));
        }).RequirePerm(Perm.ReportView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from inventory_provisions where id = @id and company_id = @companyId)",
                    new { id, companyId = ctx.CompanyId() }))
                throw new ErpException("Không tìm thấy lần lập dự phòng.", 404);
            return Results.Ok(await conn.QueryAsync("""
                select l.item_id, i.code, i.name, i.unit, l.quantity, l.cost, round(l.cost / nullif(l.quantity, 0), 2) as unit_cost, l.nrv_price, l.provision, l.basis
                from inventory_provision_lines l join items i on i.id = l.item_id where l.provision_id = @id order by i.code
                """, new { id }));
        }).RequirePerm(Perm.ReportView);

        // Huỷ lần lập sau cùng: xoá phiếu trích / hoàn nhập và bảng tổng hợp.
        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('inv-provision:' || @companyId))", new { companyId }, tx);
            var lastId = await conn.ExecuteScalarAsync<int?>(
                "select id from inventory_provisions where company_id = @companyId order by provision_date desc, id desc limit 1", new { companyId }, tx);
            var vid = await conn.QuerySingleOrDefaultAsync<(int Id, long? VoucherId)?>(
                "select id, voucher_id from inventory_provisions where id = @id and company_id = @companyId", new { id, companyId }, tx)
                ?? throw new ErpException("Không tìm thấy lần lập dự phòng.", 404);
            if (lastId != id) throw new ErpException("Chỉ huỷ được lần lập dự phòng sau cùng (các lần sau tính chênh lệch trên số dư của lần này).");
            await conn.ExecuteAsync("delete from inventory_provisions where id = @id", new { id }, tx);
            if (vid.VoucherId is long v) await VoucherService.DeleteInTxAsync(conn, tx, companyId, ctx.UserId(), v);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "inventory_provisions", id);
            await tx.CommitAsync();
            return Results.NoContent();
        }).RequirePerm(Perm.VoucherPost);
    }
}
