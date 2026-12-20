using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record PushDeviceInput(string? Token, string? Platform, string? AppVersion, string? DeviceName);
public sealed record PushDeviceRemoveInput(string? Token);

/// <summary>
/// App điện thoại ERP (320): đăng ký máy nhận thông báo đẩy, tra cứu nhanh đối tượng (công nợ tới hôm nay) và mặt hàng (tồn theo kho, giá bán).
/// Còn lại app dùng chung API của web (phê duyệt, đề nghị thu chi, tệp đính kèm, việc cần làm, tổng quan).
/// </summary>
public static class MobileEndpoints
{
    private const int MaxRows = 30;

    public static void Map(RouteGroupBuilder api)
    {
        // Máy nhận thông báo thuộc người dùng, không theo đơn vị (thông báo mang mã đơn vị, chỉ gửi cho người còn được vào đơn vị đó).
        var p = api.MapGroup("/push").RequireAuthorization();

        p.MapPost("/devices", async (HttpContext ctx, Db db, PushDeviceInput i) =>
        {
            var token = i.Token?.Trim();
            if (token is not { Length: >= 20 and <= 4096 }) throw new ErpException("Mã thiết bị nhận thông báo không hợp lệ.");
            var platform = i.Platform?.Trim().ToLowerInvariant();
            if (platform is not ("android" or "ios")) throw new ErpException("Nền tảng phải là android hoặc ios.");
            var userId = ctx.UserId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            // Cùng máy đăng nhập người khác → mã chuyển sang người mới (người cũ không nhận thông báo trên máy này nữa).
            await conn.ExecuteAsync("""
                insert into push_devices(user_id, token, platform, app_version, device_name) values (@userId, @token, @platform, @ver, @name)
                on conflict (token) do update set user_id = excluded.user_id, platform = excluded.platform, app_version = excluded.app_version,
                    device_name = excluded.device_name, last_seen = now()
                """, new { userId, token, platform, ver = PushRules.Cut(i.AppVersion?.Trim() ?? "", 40), name = PushRules.Cut(i.DeviceName?.Trim() ?? "", 100) }, tx);
            // Giữ tối đa 10 máy mỗi người, bỏ máy lâu không mở app nhất.
            await conn.ExecuteAsync("""
                delete from push_devices where user_id = @userId and id not in
                    (select id from push_devices where user_id = @userId order by last_seen desc, id desc limit @max)
                """, new { userId, max = PushRules.MaxDevicesPerUser }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { enabled = Push.Enabled });
        });

        p.MapPost("/devices/remove", async (HttpContext ctx, Db db, PushDeviceRemoveInput i) =>
        {
            if (string.IsNullOrWhiteSpace(i.Token)) return Results.Ok(new { removed = 0 });
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("delete from push_devices where token = @t and user_id = @u", new { t = i.Token.Trim(), u = ctx.UserId() });
            return Results.Ok(new { removed = n });
        });

        var g = api.MapGroup("/mobile").RequireAuthorization().CompanyScope();

        // Tra cứu đối tượng: số dư phải thu (TK 131, dư Nợ) / phải trả (TK 331, dư Có) tới hôm nay, như ô công nợ ở màn Tổng quan.
        // Người chỉ có quyền xem danh mục (chọn đối tượng khi lập đề nghị) không thấy số dư.
        g.MapGet("/partners", async (HttpContext ctx, Db db, string? q, bool? employee) =>
        {
            var term = Like(q);
            if (term is null) return Results.Ok(Array.Empty<object>());
            var balances = ctx.User.HasPerm(Perm.ReportView);
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync("""
                with p as (
                    select id, code, name, tax_code, phone, address, is_customer, is_supplier, is_employee, credit_limit from partners
                    where company_id = @companyId and is_active and (code ilike @term or name ilike @term or tax_code ilike @term or phone ilike @term)
                      and (not @employee or is_employee)
                    order by code limit @max
                ), x as (
                    select partner_id, account, debit - credit as net from opening_balances
                    where company_id = @companyId and partner_id in (select id from p) and (account like '131%' or account like '331%')
                    union all
                    select partner_id, account, debit - credit from ledger_entries
                    where company_id = @companyId and partner_id in (select id from p) and (account like '131%' or account like '331%') and posting_date <= current_date
                )
                select p.id, p.code, p.name, p.tax_code, p.phone, p.address, p.is_customer, p.is_supplier, p.is_employee, p.credit_limit,
                       coalesce(sum(x.net) filter (where x.account like '131%'), 0) as receivable,
                       coalesce(-sum(x.net) filter (where x.account like '331%'), 0) as payable
                from p left join x on x.partner_id = p.id
                group by p.id, p.code, p.name, p.tax_code, p.phone, p.address, p.is_customer, p.is_supplier, p.is_employee, p.credit_limit
                order by p.code
                """, new { companyId = ctx.CompanyId(), term, max = MaxRows, employee = employee == true });
            return Results.Ok(rows.Select(r => new
            {
                r.id, r.code, r.name, r.tax_code, r.phone, r.address, r.is_customer, r.is_supplier, r.is_employee,
                credit_limit = balances ? r.credit_limit : null, receivable = balances ? r.receivable : null, payable = balances ? r.payable : null,
            }));
        }).RequireAnyPerm(Perm.CatView, Perm.ReportView);

        // Tra cứu mặt hàng: tồn tới hôm nay theo từng kho (như báo cáo Tồn kho theo kho) và giá bán mặc định của danh mục.
        // Giá theo bảng giá (khách, số lượng) app hỏi thêm qua /prices/lookup.
        g.MapGet("/items", async (HttpContext ctx, Db db, string? q) =>
        {
            var term = Like(q);
            if (term is null) return Results.Ok(Array.Empty<object>());
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync("""
                with i as (
                    select id, code, name, unit, sale_price, min_stock, barcode from items
                    where company_id = @companyId and is_active and (code ilike @term or name ilike @term or barcode = @exact)
                    order by code limit @max
                ), s as (
                    select item_id, warehouse_id, sum(q) as q from (
                        select item_id, warehouse_id, quantity as q from item_openings where company_id = @companyId and item_id in (select id from i)
                        union all
                        select item_id, warehouse_id, qty_in - qty_out from stock_entries
                        where company_id = @companyId and item_id in (select id from i) and posting_date <= current_date
                    ) z group by item_id, warehouse_id having sum(q) <> 0
                )
                select i.id, i.code, i.name, i.unit, i.sale_price, i.min_stock, i.barcode, coalesce(sum(s.q), 0) as quantity,
                       coalesce(json_agg(json_build_object('warehouse_code', w.code, 'warehouse_name', w.name, 'quantity', s.q) order by w.code)
                                filter (where s.item_id is not null), '[]')::text as warehouses
                from i left join s on s.item_id = i.id left join warehouses w on w.id = s.warehouse_id
                group by i.id, i.code, i.name, i.unit, i.sale_price, i.min_stock, i.barcode
                order by i.code
                """, new { companyId = ctx.CompanyId(), term, exact = q!.Trim(), max = MaxRows });
            return Results.Ok(rows.Select(r => new
            {
                r.id, r.code, r.name, r.unit, r.sale_price, r.min_stock, r.barcode, r.quantity,
                warehouses = System.Text.Json.JsonDocument.Parse((string)r.warehouses).RootElement,
            }));
        }).RequirePerm(Perm.ReportView);

        // Chọn mặt hàng khi lập báo giá / đơn bán / đề nghị mua trên điện thoại: giá bán, thuế suất GTGT danh mục và tồn tới hôm nay (tổng các kho).
        // Giá theo bảng giá của khách app hỏi thêm qua /prices/lookup.
        g.MapGet("/pick-items", async (HttpContext ctx, Db db, string? q) =>
        {
            var term = Like(q);
            if (term is null) return Results.Ok(Array.Empty<object>());
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                with i as (
                    select id, code, name, unit, item_type, sale_price, purchase_price, vat_rate, barcode from items
                    where company_id = @companyId and is_active and (code ilike @term or name ilike @term or barcode = @exact)
                    order by code limit @max
                )
                select i.id, i.code, i.name, i.unit, i.item_type, i.sale_price, i.purchase_price, i.vat_rate, i.barcode,
                       coalesce((select sum(o.quantity) from item_openings o where o.company_id = @companyId and o.item_id = i.id), 0)
                     + coalesce((select sum(s.qty_in - s.qty_out) from stock_entries s where s.company_id = @companyId and s.item_id = i.id and s.posting_date <= current_date), 0) as quantity
                from i order by i.code
                """, new { companyId = ctx.CompanyId(), term, exact = q!.Trim(), max = MaxRows }));
        }).RequireAnyPerm(Perm.VoucherEdit, Perm.CatView);

        // Hồ sơ khách hàng / nhà cung cấp: liên hệ (gọi, chỉ đường, email); người có quyền xem báo cáo thấy thêm công nợ tới hôm nay, nợ quá hạn
        // (tuổi nợ như báo cáo Tuổi nợ), doanh thu thuần 12 tháng gần nhất (như biểu đồ bán hàng) và lần mua gần nhất.
        g.MapGet("/partners/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var p = await conn.QuerySingleOrDefaultAsync("""
                select p.id, p.code, p.name, p.tax_code, p.phone, p.email, p.address, p.contact_person, p.is_customer, p.is_supplier,
                       p.payment_terms_days, p.credit_limit, g.name as group_name
                from partners p left join partner_groups g on g.id = p.group_id
                where p.id = @id and p.company_id = @companyId
                """, new { id, companyId }) ?? throw new ErpException("Không tìm thấy đối tượng.", 404);
            if (!ctx.User.HasPerm(Perm.ReportView))
                return Results.Ok(new { partner = p, balances = (object?)null });
            var today = DateTime.Today;
            var ar = await DebtEndpoints.AgingAsync(conn, companyId, "131", today, id);
            var ap = await DebtEndpoints.AgingAsync(conn, companyId, "331", today, id);
            var sales = await conn.QuerySingleAsync<(decimal Net, int Invoices, DateTime? Last)>("""
                select coalesce(sum((t.net_vnd - t.excise_tax - t.export_tax) * case when v.voucher_type = 'TL' then -1 else 1 end), 0),
                       count(distinct v.id) filter (where v.voucher_type = 'HD')::int,
                       max(v.posting_date) filter (where v.voucher_type = 'HD')::timestamp
                from vouchers v join trade_lines t on t.voucher_id = v.id
                where v.company_id = @companyId and v.partner_id = @id and v.status = 'posted' and v.voucher_type in ('HD', 'TL')
                  and v.posting_date > @from::date and v.posting_date <= @today::date
                """, new { companyId, id, from = today.AddYears(-1), today });
            decimal Sum(DebtEndpoints.AgingReport r, Func<DebtEndpoints.AgingPartner, decimal> f) => r.Partners.Sum(f);
            return Results.Ok(new
            {
                partner = p,
                balances = new
                {
                    receivable = Sum(ar, x => x.Balance), receivable_overdue = Sum(ar, x => x.ByBucket.Skip(1).Sum()),
                    receivable_max_days = ar.Partners.Select(x => x.MaxDaysOverdue).DefaultIfEmpty(0).Max(),
                    payable = Sum(ap, x => x.Balance), payable_overdue = Sum(ap, x => x.ByBucket.Skip(1).Sum()),
                    sales_12m = sales.Net, invoices_12m = sales.Invoices, last_invoice = sales.Last,
                },
            });
        }).RequireAnyPerm(Perm.CatView, Perm.ReportView, Perm.VoucherView);

        // Tạm ứng của tôi: ERP chưa gắn tài khoản đăng nhập với nhân viên, nên "của tôi" là các nhân viên được nêu trong đề nghị tạm ứng
        // (đề nghị chi, TK 141…) do chính người dùng lập. Mỗi người: số còn phải hoàn ứng, quá hạn và từng khoản tạm ứng còn dư (tính như Theo dõi
        // tạm ứng / tuổi nợ TK 141, hạn hoàn ứng theo tuỳ chọn đơn vị); kèm 50 đề nghị tạm ứng gần nhất của tôi và tình trạng.
        g.MapGet("/my-advances", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var requests = (await conn.QueryAsync("""
                select r.id, r.request_no, r.request_date, r.due_date, r.amount, r.reason, r.status, r.account, r.partner_id,
                       p.code as partner_code, p.name as partner_name, r.requester, r.voucher_id, v.voucher_no
                from cash_requests r left join partners p on p.id = r.partner_id left join vouchers v on v.id = r.voucher_id
                where r.company_id = @companyId and r.created_by = @userId and r.kind = 'payment' and r.account like '141%'
                order by r.request_date desc, r.id desc limit 50
                """, new { companyId, userId = ctx.UserId() })).ToList();
            var people = new List<object>();
            foreach (var pid in requests.Select(r => (int?)r.partner_id).OfType<int>().Distinct())
            {
                var rep = await DebtEndpoints.AgingAsync(conn, companyId, "141", DateTime.Today, pid);
                foreach (var p in rep.Partners)
                    people.Add(new
                    {
                        partner_id = p.PartnerId, partner_code = p.PartnerCode, partner_name = p.PartnerName, balance = p.Balance,
                        overdue = p.ByBucket.Skip(1).Sum(), max_days_overdue = p.MaxDaysOverdue,
                        docs = p.Docs.Select(d => new
                        {
                            voucher_id = d.VoucherId, voucher_type = d.VoucherType, doc_no = d.DocNo, doc_date = d.DocDate, due_date = d.DueDate,
                            amount = d.Amount, remaining = d.Remaining, days_overdue = d.DaysOverdue,
                        }),
                    });
            }
            return Results.Ok(new { people, requests });
        }).RequirePerm(Perm.VoucherView);
    }

    /// <summary>Chuỗi tìm (ít nhất 2 ký tự) → mẫu ILIKE, thoát ký tự đại diện.</summary>
    internal static string? Like(string? q)
    {
        var t = q?.Trim();
        if (t is null || t.Length < 2) return null;
        if (t.Length > 100) t = t[..100];
        return "%" + t.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
    }
}
