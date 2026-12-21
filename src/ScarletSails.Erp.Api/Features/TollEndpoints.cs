using System.Text.Json;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record TollSettingsInput(bool Enabled);
/// <param name="Supplied">true: khách giao; false: vật tư của đơn vị.</param>
public sealed record TollMaterialInput(int ItemId, decimal PerUnit, decimal LossRate, bool Supplied = true);
public sealed record TollLineInput(int ItemId, decimal Quantity, decimal Price, decimal? VatRate, string? Note, List<TollMaterialInput>? Materials);
/// <param name="MaterialDate">Ngày khách hẹn giao đủ vật tư.</param>
/// <param name="WarehouseId">Nơi để vật tư của khách, cũng là kho xuất vật tư phụ của lệnh sản xuất.</param>
public sealed record TollOrderInput(string? OrderNo, DateTime OrderDate, DateTime? DueDate, DateTime? MaterialDate, int PartnerId, string? ContractNo, string? Currency, int? WarehouseId, int FeeItemId, string? ScrapRule,
    string? Description, List<TollLineInput>? Lines, string? CustomsType = null);
public sealed record TollDocLineInput(int ItemId, decimal Quantity, string? LotNo = null, string? Spec = null, decimal? UnitValue = null);
public sealed record TollDocInput(string? Kind, DateTime Date, List<TollDocLineInput>? Lines, int? ProductionOrderId = null, int? OtherOrderId = null, string? PartnerDoc = null, string? Person = null,
    string? Reason = null, string? Note = null, int? WarehouseId = null, string? Account = null);
public sealed record TollProductionInput(DateTime OrderDate, DateTime? DueDate, int? WarehouseId, List<TollDocLineInput>? Lines);
public sealed record TollInvoiceInput(DateTime Date, decimal? ExchangeRate, List<TollDocLineInput>? Lines);
/// <param name="Amount">Tiền bồi thường khách; 0 = khách chấp nhận, không phải bồi thường.</param>
public sealed record TollOverInput(int ItemId, decimal Amount, string? Reason);
public sealed record TollSettleInput(DateTime Date, List<TollOverInput>? Over, string? DebitAccount, string? CreditAccount, string? Note);

/// <summary>
/// Nhận gia công cho khách (271): đơn, sổ vật tư và thành phẩm của khách, lệnh sản xuất, hoá đơn tiền công, quyết toán vật tư. Hàng của khách chỉ ghi số lượng, không bút toán.
/// </summary>
public static class TollEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private static readonly Dictionary<string, string> Kinds = new()
    {
        ["receive"] = "Khách giao vật tư", ["use"] = "Đưa vào sản xuất", ["restore"] = "Nhập lại từ xưởng", ["return"] = "Trả vật tư cho khách", ["loss"] = "Vật tư hỏng, mất",
        ["carry_out"] = "Chuyển sang đơn khác", ["carry_in"] = "Nhận từ đơn khác", ["keep"] = "Phần được giữ", ["scrap"] = "Trả phế liệu", ["deliver"] = "Giao thành phẩm",
    };

    private sealed record Head(int Id, string No, DateTime OrderDate, DateTime? DueDate, DateTime? MaterialDate, int PartnerId, string PartnerCode, string PartnerName, string? ContractNo, string Currency, int? WarehouseId,
        int FeeItemId, int JobId, string ScrapRule, string? Description, string Status, string? CustomsType);

    private static string? Clean(string? s, int max, string label)
    {
        s = string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        return s?.Length > max ? throw new ErpException($"{label} tối đa {max} ký tự.") : s;
    }

    private static async Task<Head> LoadAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, int id, bool lockRow = false)
        => await conn.QuerySingleOrDefaultAsync<Head>($"""
            select t.id as "Id", t.order_no as "No", t.order_date::timestamp as "OrderDate", t.due_date::timestamp as "DueDate", t.material_date::timestamp as "MaterialDate", t.partner_id as "PartnerId", p.code as "PartnerCode",
                   p.name as "PartnerName", t.contract_no as "ContractNo", trim(t.currency) as "Currency", t.warehouse_id as "WarehouseId", t.fee_item_id as "FeeItemId", t.job_id as "JobId", t.scrap_rule as "ScrapRule",
                   t.description as "Description", t.status as "Status", t.customs_type as "CustomsType"
            from toll_orders t join partners p on p.id = t.partner_id where t.id = @id and t.company_id = @companyId{(lockRow ? " for update of t" : "")}
            """, new { id, companyId }, tx) ?? throw new ErpException("Không tìm thấy đơn nhận gia công.", 404);

    private static void EnsureOpen(Head h)
    {
        if (h.Status != "open") throw new ErpException($"Đơn {h.No} đã {(h.Status == "done" ? "quyết toán" : "huỷ")}.", 409);
    }

    private static async Task<string> NextNoAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string table, string column, string prefix, int companyId)
    {
        await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('toll:' || @companyId))", new { companyId }, tx);
        var last = await conn.ExecuteScalarAsync<int?>($"select max(substring({column} from length(@prefix) + 1)::int) from {table} where company_id = @companyId and {column} ~ ('^' || @prefix || '[0-9]{{1,6}}$')", new { companyId, prefix }, tx) ?? 0;
        return $"{prefix}{last + 1:000}";
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/toll-orders").RequireAuthorization().CompanyScope();

        g.MapGet("/settings", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(new { enabled = await TollStore.OnAsync(conn, null, ctx.CompanyId()) });
        });

        g.MapPut("/settings", async (HttpContext ctx, Db db, TollSettingsInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            if (!i.Enabled && await conn.ExecuteScalarAsync<bool>("select exists(select 1 from toll_orders where company_id = @companyId and status = 'open')", new { companyId }))
                throw new ErpException("Còn đơn nhận gia công chưa quyết toán nên chưa tắt được.", 409);
            await conn.ExecuteAsync("""
                insert into company_settings(company_id, toll_processing, updated_by, updated_at) values (@companyId, @Enabled, @userId, now())
                on conflict (company_id) do update set toll_processing = excluded.toll_processing, updated_by = excluded.updated_by, updated_at = now()
                """, new { companyId, i.Enabled, userId });
            await Audit.WriteAsync(conn, null, companyId, userId, "update", "company_settings", companyId, $"Nhận gia công cho khách: {(i.Enabled ? "bật" : "tắt")}");
            return Results.Ok();
        }).RequirePerm(Perm.SysAdmin);

        g.MapGet("", async (HttpContext ctx, Db db, string? status) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var rows = (await conn.QueryAsync("""
                select t.id, t.order_no, t.order_date, t.due_date, t.material_date, t.partner_id, p.code as partner_code, p.name as partner_name, t.contract_no, trim(t.currency) as currency, t.description, t.status, (t.due_date < current_date) as past_due
                from toll_orders t join partners p on p.id = t.partner_id where t.company_id = @companyId and (@status::text is null or t.status = @status) order by t.order_date desc, t.id desc limit 1000
                """, new { companyId, status = status is "open" or "done" or "cancelled" ? status : null })).ToList();
            var lines = (await TollStore.LinesAsync(conn, null, rows.Select(r => (int)r.id).ToArray())).ToLookup(l => l.OrderId);
            foreach (var r in rows)
            {
                var ls = lines[(int)r.id].ToList();
                var q = ls.Sum(l => l.Quantity);
                r.items = string.Join(", ", ls.Select(l => $"{l.Code} × {l.Quantity:0.###}"));
                r.completed_rate = (object)(q > 0 ? decimal.Round(ls.Sum(l => Math.Min(l.Completed, l.Quantity)) * 100 / q, 1) : 0);
                r.to_deliver = (object)ls.Sum(l => l.Waiting);
                r.to_invoice = (object)ls.Sum(l => l.ToInvoice);
                r.amount = (object)ls.Sum(l => decimal.Round(l.Quantity * l.Price, r.currency == "VND" ? 0 : 2));
                r.overdue = (object)(r.status == "open" && r.past_due == true && ls.Any(l => l.Delivered < l.Quantity));
            }
            return Results.Ok(rows);
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await DetailAsync(conn, ctx.CompanyId(), id));
        }).RequirePerm(Perm.VoucherView);

        // Vật tư theo định mức sản xuất để điền nhanh: mặc định khách giao hết.
        g.MapGet("/bom/{itemId:int}", async (HttpContext ctx, Db db, int itemId) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok((await BomStore.DefaultAsync(conn, null, ctx.CompanyId(), DateTime.Today, [itemId])).Select(n => new { item_id = n.MaterialId, per_unit = n.Quantity, loss_rate = n.LossRate, supplied = true }));
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, TollOrderInput i) => Results.Ok(new { id = await SaveAsync(ctx, db, null, i) })).RequirePerm(Perm.VoucherEdit);
        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, TollOrderInput i) => Results.Ok(new { id = await SaveAsync(ctx, db, id, i) })).RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await LoadAsync(conn, tx, companyId, id, true);
            await EnsureUntouchedAsync(conn, tx, h, "xoá");
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from production_orders where toll_order_id = @id)", new { id }, tx)) throw new ErpException($"Đơn {h.No} còn lệnh sản xuất đã huỷ. Huỷ đơn thay vì xoá.", 409);
            await conn.ExecuteAsync("delete from toll_orders where id = @id", new { id }, tx);
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from voucher_lines where job_id = @j or credit_job_id = @j) or exists(select 1 from trade_lines where job_id = @j)", new { j = h.JobId }, tx))
                await conn.ExecuteAsync("delete from jobs where id = @j", new { j = h.JobId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "toll_orders", id, h.No);
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPost("/{id:int}/cancel", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await LoadAsync(conn, tx, companyId, id, true);
            EnsureOpen(h);
            await EnsureUntouchedAsync(conn, tx, h, "huỷ");
            await conn.ExecuteAsync("update toll_orders set status = 'cancelled' where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "status", "toll_orders", id, $"{h.No}: huỷ");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // ---------------- sổ hàng của khách
        g.MapPost("/{id:int}/docs", async (HttpContext ctx, Db db, TradeService trade, int id, TollDocInput i) => Results.Ok(await AddDocAsync(ctx, db, trade, id, i))).RequirePerm(Perm.VoucherEdit);

        // Số dư vật tư của khách khi bắt đầu dùng phần mềm, nhập từ Excel: mỗi đơn một phiếu nhận ghi "Số dư đầu kỳ" (kiểm hết các dòng trước, có dòng lỗi thì không ghi gì).
        g.MapPost("/opening/import", async (HttpContext ctx, Db db, TradeService trade, IFormFile file, DateTime? date) =>
        {
            var companyId = ctx.CompanyId();
            using var stream = file.OpenReadStream();
            var rows = Excel.ReadTable(stream, new Dictionary<string, string[]>
            {
                ["order"] = ["Số đơn", "Đơn gia công", "Mã đơn"], ["item"] = ["Mã vật tư", "Mã hàng"], ["qty"] = ["Số lượng", "SL"], ["lot"] = ["Số lô", "Lô"], ["spec"] = ["Quy cách", "Phẩm chất"],
            });
            await using var conn = await db.OpenAsync();
            var orders = (await conn.QueryAsync<(int Id, string No, string Status, DateTime Date)>("select id, order_no, status, order_date::timestamp from toll_orders where company_id = @companyId", new { companyId }))
                .ToDictionary(x => x.No.ToLowerInvariant());
            var items = (await conn.QueryAsync<(int Id, string Code)>("select id, code from items where company_id = @companyId and item_type <> 'service'", new { companyId })).ToDictionary(x => x.Code.ToLowerInvariant(), x => x.Id);
            var result = new List<object>();
            var good = new List<(int Order, string No, TollDocLineInput Line)>();
            var n = 1;
            foreach (var r in rows)
            {
                n++;
                var no = r.GetValueOrDefault("order")?.Trim() ?? "";
                var code = r.GetValueOrDefault("item")?.Trim() ?? "";
                var qtyText = (r.GetValueOrDefault("qty") ?? "").Trim().Replace(",", ".");
                string? err = !orders.TryGetValue(no.ToLowerInvariant(), out var o) ? $"Không có đơn gia công {no}." : o.Status != "open" ? $"Đơn {no} không còn mở."
                    : !items.TryGetValue(code.ToLowerInvariant(), out var itemId) ? $"Không có mặt hàng {code}."
                    : !decimal.TryParse(qtyText, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var q) || q <= 0 ? "Số lượng phải lớn hơn 0." : null;
                if (err is not null) { result.Add(new { row = n, key = $"{no} {code}", action = "error", message = err }); continue; }
                good.Add((o.Id, o.No, new TollDocLineInput(items[code.ToLowerInvariant()], decimal.Parse(qtyText, System.Globalization.CultureInfo.InvariantCulture), r.GetValueOrDefault("lot")?.Trim() is { Length: > 0 } lt ? lt : null,
                    r.GetValueOrDefault("spec")?.Trim() is { Length: > 0 } sp ? sp : null)));
                result.Add(new { row = n, key = $"{no} {code}", action = "created", message = (string?)null });
            }
            var errors = result.Count(x => ((dynamic)x).action == "error");
            if (errors > 0 || good.Count == 0)
                return Results.Ok(new { applied = false, total = rows.Count, created = 0, updated = 0, errors, rows = result });
            // Trả kết nối trước khi lập phiếu (AddDocAsync tự mở kết nối) — không giữ hai kết nối cùng lúc.
            await conn.DisposeAsync();
            var docs = new List<object>();
            foreach (var g2 in good.GroupBy(x => (x.Order, x.No)))
            {
                var d = (date ?? orders[g2.Key.No.ToLowerInvariant()].Date).Date;
                docs.Add(await AddDocAsync(ctx, db, trade, g2.Key.Order, new TollDocInput("receive", d, [.. g2.Select(x => x.Line)], PartnerDoc: "Số dư đầu kỳ", Reason: "Số dư vật tư của khách khi bắt đầu dùng phần mềm")));
            }
            return Results.Ok(new { applied = true, total = rows.Count, created = good.Count, updated = 0, errors = 0, rows = result, docs });
        }).RequirePerm(Perm.VoucherEdit).DisableAntiforgery().RecordImport("toll-opening", ImportShape.Catalog);

        g.MapDelete("/docs/{docId:int}", async (HttpContext ctx, Db db, int docId) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var d = await conn.QuerySingleOrDefaultAsync<(string? No, string Kind, DateTime Date, int OrderId, int? Other, long? Voucher)>("select doc_no, kind, doc_date::timestamp, order_id, other_order_id, voucher_id from toll_docs where id = @docId and company_id = @companyId", new { docId, companyId }, tx);
            if (d.No is null) throw new ErpException("Không tìm thấy phiếu.", 404);
            if (d.Kind == "carry_in") throw new ErpException("Phiếu này do đơn chuyển sang lập. Xoá phiếu Chuyển sang đơn khác ở đơn kia.", 409);
            var h = await LoadAsync(conn, tx, companyId, d.OrderId, true);
            EnsureOpen(h);
            if (d.Kind == "deliver") await ProductionOrderEndpoints.EnsureMonthOpenAsync(conn, tx, companyId, d.Date);
            if (d.Other is int o2) EnsureOpen(await LoadAsync(conn, tx, companyId, o2, true));
            await conn.ExecuteAsync("delete from toll_docs where id = @docId", new { docId }, tx);
            if (d.Voucher is long v) await TradeService.DeleteInTxAsync(conn, tx, companyId, v);
            await TollStore.EnsureBalancedAsync(conn, tx, d.OrderId);
            if (d.Other is int o3) await TollStore.EnsureBalancedAsync(conn, tx, o3);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "toll_docs", docId, $"{h.No}: {d.No}");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // ---------------- lệnh sản xuất
        g.MapPost("/{id:int}/production-orders", async (HttpContext ctx, Db db, int id, TollProductionInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await LoadAsync(conn, tx, companyId, id, true);
            EnsureOpen(h);
            var lines = (i.Lines ?? []).Where(l => l.Quantity > 0).Select(l => new ProductionLineInput(l.ItemId, l.Quantity, null)).ToList();
            var (poId, code) = await ProductionOrderEndpoints.CreateInTxAsync(conn, tx, companyId, userId, new ProductionOrderInput(null, i.OrderDate, i.DueDate ?? h.DueDate, null, i.WarehouseId ?? h.WarehouseId, null,
                $"Gia công cho {h.PartnerName} theo đơn {h.No}", lines) { TollOrderId = id });
            await tx.CommitAsync();
            return Results.Ok(new { id = poId, code });
        }).RequirePerm(Perm.VoucherEdit);

        // ---------------- hoá đơn tiền công: lưu nháp, kế toán kiểm rồi ghi sổ, phát hành ở màn Hoá đơn bán hàng
        g.MapPost("/{id:int}/invoices", async (HttpContext ctx, Db db, TradeService trade, int id, TollInvoiceInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await LoadAsync(conn, tx, companyId, id, true);
            if (h.Status == "cancelled") throw new ErpException($"Đơn {h.No} đã huỷ.", 409);
            var src = (i.Lines ?? []).Where(l => l.Quantity != 0).ToList();
            if (src.Count == 0) throw new ErpException("Nhập số lượng lập hoá đơn.");
            if (src.GroupBy(l => l.ItemId).Any(x => x.Count() > 1)) throw new ErpException("Một sản phẩm chỉ nhập một dòng.");
            var lines = (await TollStore.LinesAsync(conn, tx, [id])).ToDictionary(l => l.ItemId);
            foreach (var l in src)
            {
                if (!lines.TryGetValue(l.ItemId, out var t)) throw new ErpException("Có sản phẩm không thuộc đơn.");
                if (l.Quantity < 0 || decimal.Round(l.Quantity, 3) != l.Quantity) throw new ErpException($"{t.Code}: số lượng phải lớn hơn 0, tối đa 3 số lẻ.");
                if (l.Quantity > t.ToInvoice) throw new ErpException($"{t.Code}: đã giao chưa lập hoá đơn {t.ToInvoice:0.###}, không lập nhiều hơn được.");
                if (t.Price <= 0) throw new ErpException($"{t.Code}: chưa có đơn giá công trên đơn {h.No}.");
            }
            if (h.Currency != "VND" && i.ExchangeRate is not > 0) throw new ErpException($"Nhập tỷ giá {h.Currency}.");
            var vid = await trade.SaveCheckedInTxAsync(conn, tx, companyId, userId, null, new TradeInput("HD", null, i.Date.Date, i.Date.Date, h.PartnerId, null, null, null, $"Tiền công gia công theo đơn {h.No}{(h.ContractNo is null ? "" : $", hợp đồng {h.ContractNo}")}",
                null, null, null, null, null, null, 0, false, src.Select(l => new TradeLineInput(h.FeeItemId, null, null, $"Gia công {lines[l.ItemId].Name}", l.Quantity, lines[l.ItemId].Price, null, null, lines[l.ItemId].VatRate, null, h.JobId, null)).ToList(),
                h.Currency, h.Currency == "VND" ? 1 : i.ExchangeRate));
            await conn.ExecuteAsync("insert into toll_invoices(order_id, voucher_id, line_id, quantity) values (@id, @vid, @line, @Quantity)", src.Select(l => new { id, vid, line = lines[l.ItemId].Id, l.Quantity }).ToList(), tx);
            var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "invoice", "toll_orders", id, $"{h.No}: {no}");
            await tx.CommitAsync();
            return Results.Ok(new { voucher_id = vid, voucher_no = no });
        }).RequirePerm(Perm.VoucherEdit);

        // ---------------- quyết toán vật tư
        g.MapPost("/{id:int}/settle", async (HttpContext ctx, Db db, VoucherService vouchers, int id, TollSettleInput i) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await LoadAsync(conn, tx, companyId, id, true);
            EnsureOpen(h);
            var date = i.Date.Date;
            if (await conn.ExecuteScalarAsync<string?>("select string_agg(code, ', ') from production_orders where toll_order_id = @id and status = 'open'", new { id }, tx) is { } open) throw new ErpException($"Lệnh sản xuất {open} chưa xong. Chuyển lệnh sang Hoàn thành trước khi quyết toán.");
            if (await conn.ExecuteScalarAsync<DateTime?>("select max(doc_date)::timestamp from toll_docs where order_id = @id", new { id }, tx) is DateTime last && date < last) throw new ErpException($"Ngày quyết toán không được trước phiếu cuối cùng ngày {last:dd'/'MM'/'yyyy}.");
            var lines = await TollStore.LinesAsync(conn, tx, [id]);
            if (lines.FirstOrDefault(l => l.Waiting > 0) is { } wait) throw new ErpException($"{wait.Code}: còn {wait.Waiting:0.###} đã làm xong chưa giao khách.");
            var bal = TollRules.Settle(await TollStore.NormsAsync(conn, tx, id), lines.ToDictionary(l => l.Id, l => l.Completed), await TollStore.UsesAsync(conn, tx, id));
            var items = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit)>("select id, code, name, unit from items where id = any(@ids)", new { ids = bal.Select(b => b.ItemId).ToArray() }, tx)).ToDictionary(x => x.Id);
            if (bal.FirstOrDefault(b => b.Use.Remaining != 0) is { } left) throw new ErpException($"{items[left.ItemId].Code}: còn {left.Use.Remaining:0.###} {items[left.ItemId].Unit} của khách. Trả khách, chuyển sang đơn khác hoặc ghi Phần được giữ trước khi quyết toán.");
            var over = (i.Over ?? []).ToDictionary(o => o.ItemId);
            foreach (var b in bal.Where(b => b.Over > 0))
            {
                if (!over.TryGetValue(b.ItemId, out var o) || string.IsNullOrWhiteSpace(o.Reason)) throw new ErpException($"{items[b.ItemId].Code}: dùng quá mức {b.Over:0.###} {items[b.ItemId].Unit}. Ghi cách xử lý đã thống nhất với khách.");
                if (o.Amount < 0 || decimal.Round(o.Amount, 0) != o.Amount) throw new ErpException($"{items[b.ItemId].Code}: tiền bồi thường là số nguyên, không âm.");
            }
            var pay = bal.Where(b => b.Over > 0 && over[b.ItemId].Amount > 0).Select(b => (b, over[b.ItemId])).ToList();
            long? vid = null;
            if (pay.Count > 0)
            {
                if (!ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Bạn không có quyền ghi sổ phiếu bồi thường.", 403);
                var (debit, credit) = (Clean(i.DebitAccount, 20, "Tài khoản") ?? throw new ErpException("Chọn tài khoản ghi Nợ tiền bồi thường."), Clean(i.CreditAccount, 20, "Tài khoản") ?? throw new ErpException("Chọn tài khoản ghi Có tiền bồi thường."));
                vid = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, new VoucherInput("PK", null, date, date, h.PartnerId, null, null, null, $"Bồi thường vật tư gia công dùng quá mức, đơn {h.No}", "VND", 1, null, null, 0, true,
                    pay.Select(p => new VoucherLineInput(debit, credit, p.Item2.Amount, $"{items[p.b.ItemId].Code} vượt {p.b.Over:0.###} {items[p.b.ItemId].Unit}: {p.Item2.Reason!.Trim()}", h.PartnerId, h.JobId)).ToList()));
            }
            var detail = JsonSerializer.Serialize(bal.Select(b => new
            {
                b.ItemId, items[b.ItemId].Code, items[b.ItemId].Name, items[b.ItemId].Unit, b.Use.Received, b.Use.Used, b.Use.Lost, b.Use.Returned, b.Use.Carried, b.Use.Kept, b.Norm, b.Allowed, b.Over, b.Saved,
                Amount = over.GetValueOrDefault(b.ItemId)?.Amount ?? 0, Reason = b.Over > 0 ? over[b.ItemId].Reason!.Trim() : null,
            }), Json);
            await conn.ExecuteAsync("""
                insert into toll_settlements(order_id, settle_date, voucher_id, note, detail, created_by) values (@id, @date::date, @vid, @note, @detail::jsonb, @userId);
                update toll_orders set status = 'done', updated_by = @userId, updated_at = now() where id = @id
                """, new { id, date, vid, note = Clean(i.Note, 500, "Ghi chú"), detail, userId }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "settle", "toll_orders", id, $"{h.No}: quyết toán vật tư{(pay.Count > 0 ? $", bồi thường {pay.Sum(p => p.Item2.Amount):0}" : "")}");
            await tx.CommitAsync();
            return Results.Ok(new { voucher_id = vid });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/{id:int}/settle", async (HttpContext ctx, Db db, int id) =>
        {
            var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var h = await LoadAsync(conn, tx, companyId, id, true);
            if (h.Status == "cancelled")
            {
                await conn.ExecuteAsync("update toll_orders set status = 'open' where id = @id", new { id }, tx);
            }
            else
            {
                var s = await conn.QuerySingleOrDefaultAsync<(int Id, long? Voucher)>("select id, voucher_id from toll_settlements where order_id = @id", new { id }, tx);
                if (s.Id == 0) throw new ErpException($"Đơn {h.No} chưa quyết toán.");
                await conn.ExecuteAsync("delete from toll_settlements where id = @Id", new { s.Id }, tx);
                if (s.Voucher is long v)
                {
                    if (!ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Phiếu bồi thường đã ghi sổ, cần quyền ghi sổ để huỷ.", 403);
                    await VoucherService.DeleteInTxAsync(conn, tx, companyId, userId, v);
                }
                await conn.ExecuteAsync("update toll_orders set status = 'open' where id = @id", new { id }, tx);
            }
            await Audit.WriteAsync(conn, tx, companyId, userId, "reopen", "toll_orders", id, $"{h.No}: mở lại");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        // ---------------- hàng của khách đang để ở đơn vị: đối chiếu với khách, số liệu thuyết minh báo cáo tài chính
        g.MapGet("/stock", async (HttpContext ctx, Db db, DateTime? date, int? partnerId) =>
        {
            var companyId = ctx.CompanyId();
            var at = (date ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            var orders = (await conn.QueryAsync<(int Id, string No, string Code, string Name, string? Wh)>("""
                select t.id, t.order_no, p.code, p.name, w.code from toll_orders t join partners p on p.id = t.partner_id left join warehouses w on w.id = t.warehouse_id
                where t.company_id = @companyId and (@partnerId::int is null or t.partner_id = @partnerId) and t.order_date <= @at::date
                """, new { companyId, partnerId, at })).ToDictionary(o => o.Id);
            var ids = orders.Keys.ToArray();
            var mats = await TollStore.StockAsync(conn, null, companyId, ids, at);
            var goods = (await TollStore.LinesAsync(conn, null, ids, at)).Where(l => l.Waiting != 0).ToList();
            var items = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit)>("select id, code, name, unit from items where id = any(@ids)", new { ids = mats.Select(m => m.ItemId).Concat(goods.Select(x => x.ItemId)).Distinct().ToArray() })).ToDictionary(x => x.Id);
            object Row(int orderId, int itemId, string kind, string? lot, string? spec, decimal q) => new
            {
                key = $"{orderId}-{itemId}-{kind}-{lot}", order_id = orderId, order_no = orders[orderId].No, partner_code = orders[orderId].Code, partner_name = orders[orderId].Name, warehouse_code = orders[orderId].Wh,
                kind, item_code = items[itemId].Code, item_name = items[itemId].Name, unit = items[itemId].Unit, lot_no = lot, spec, quantity = q,
            };
            return Results.Ok(mats.Select(m => Row(m.OrderId, m.ItemId, "material", m.LotNo, m.Spec, m.Quantity)).Concat(goods.Select(x => Row(x.OrderId, x.ItemId, "product", null, null, x.Waiting))));
        }).RequirePerm(Perm.VoucherView);

        // ---------------- bản in
        g.MapGet("/{id:int}/statement.pdf", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var h = await LoadAsync(conn, null, companyId, id);
            var lines = await TollStore.LinesAsync(conn, null, [id]);
            var bal = TollRules.Settle(await TollStore.NormsAsync(conn, null, id), lines.ToDictionary(l => l.Id, l => l.Completed), await TollStore.UsesAsync(conn, null, id));
            var items = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit)>("select id, code, name, unit from items where id = any(@ids)", new { ids = bal.Select(b => b.ItemId).ToArray() })).ToDictionary(x => x.Id);
            var s = await conn.QuerySingleOrDefaultAsync<(DateTime? Date, string? Detail, string? Note)>("select settle_date::timestamp, detail::text, note from toll_settlements where order_id = @id", new { id });
            var agreed = s.Detail is null ? [] : JsonSerializer.Deserialize<List<JsonElement>>(s.Detail)!.Where(d => d.GetProperty("over").GetDecimal() > 0)
                .ToDictionary(d => d.GetProperty("item_id").GetInt32(), d => $"{d.GetProperty("reason").GetString()}{(d.GetProperty("amount").GetDecimal() is > 0 and var a ? $", bồi thường {Pdf.Money(a)} đ" : "")}");
            var scrap = (await conn.QueryAsync<(string Code, string Name, string Unit, decimal Qty)>("""
                select i.code, i.name, i.unit, sum(x.quantity) from toll_doc_lines x join toll_docs d on d.id = x.doc_id join items i on i.id = x.item_id where d.order_id = @id and d.kind = 'scrap' group by 1, 2, 3 order by 1
                """, new { id })).ToList();
            var pdf = VoucherPrint.TollStatement(new TollStatementDoc(await CompanyAsync(conn, companyId), h.No, s.Date ?? DateTime.Today, s.Date is not null, h.PartnerName, h.ContractNo,
                [.. lines.Select(l => new TollStatementProduct(l.Code, l.Name, l.Unit, l.Quantity, l.Completed, l.Delivered))],
                [.. bal.Select(b => new TollStatementMaterial(items[b.ItemId].Code, items[b.ItemId].Name, items[b.ItemId].Unit, b, agreed.GetValueOrDefault(b.ItemId)))], scrap, s.Note));
            return Results.File(pdf, Pdf.ContentType, $"QuyetToanGiaCong-{h.No}.pdf");
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/docs/{docId:int}/print.pdf", async (HttpContext ctx, Db db, int docId) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var d = await conn.QuerySingleOrDefaultAsync<(string? No, string Kind, DateTime Date, string OrderNo, string Partner, string? PartnerDoc, string? Person, string? Reason, string? Note, string? Maker)>("""
                select d.doc_no, d.kind, d.doc_date::timestamp, t.order_no, p.name, d.partner_doc, d.person, d.reason, d.note, u.full_name from toll_docs d join toll_orders t on t.id = d.order_id join partners p on p.id = t.partner_id
                left join users u on u.id = d.created_by where d.id = @docId and d.company_id = @companyId
                """, new { docId, companyId });
            if (d.No is null) throw new ErpException("Không tìm thấy phiếu.", 404);
            var lines = (await conn.QueryAsync<(string Code, string Name, string Unit, string Lot, string? Spec, decimal Qty)>("""
                select i.code, i.name, i.unit, x.lot_no, x.spec, x.quantity from toll_doc_lines x join items i on i.id = x.item_id where x.doc_id = @docId order by x.id
                """, new { docId })).ToList();
            var pdf = VoucherPrint.TollSlip(new TollSlipDoc(await CompanyAsync(conn, companyId), d.No, Kinds[d.Kind], d.Date, d.OrderNo, d.Partner, d.PartnerDoc, d.Person, d.Reason ?? d.Note, lines, d.Maker));
            return Results.File(pdf, Pdf.ContentType, $"{d.No}.pdf");
        }).RequirePerm(Perm.VoucherView);
    }

    private static Task<PrintCompany> CompanyAsync(NpgsqlConnection conn, int companyId) => conn.QuerySingleAsync<PrintCompany>("""
        select name as "Name", address as "Address", tax_code as "TaxCode", director as "Director", chief_accountant as "ChiefAccountant", cashier as "Cashier" from companies where id = @companyId
        """, new { companyId });

    private static async Task EnsureUntouchedAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Head h, string action)
    {
        if (await conn.ExecuteScalarAsync<string?>("""
                select case when exists(select 1 from toll_docs where order_id = @Id) then 'phiếu nhận, xuất vật tư' when exists(select 1 from production_orders where toll_order_id = @Id and status <> 'cancelled') then 'lệnh sản xuất'
                            when exists(select 1 from toll_invoices where order_id = @Id) then 'hoá đơn' end
                """, new { h.Id }, tx) is { } used)
            throw new ErpException($"Đơn {h.No} đã có {used} nên không {action} được.", 409);
    }

    private static async Task<int> SaveAsync(HttpContext ctx, Db db, int? id, TollOrderInput i)
    {
        var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        if (!await TollStore.OnAsync(conn, tx, companyId)) throw new ErpException("Đơn vị chưa bật nhận gia công cho khách.");
        var old = id is int k ? await LoadAsync(conn, tx, companyId, k, true) : null;
        if (old is not null) EnsureOpen(old);
        var lines = i.Lines ?? [];
        if (lines.Count == 0) throw new ErpException("Nhập ít nhất một sản phẩm gia công.");
        if (lines.GroupBy(l => l.ItemId).Any(x => x.Count() > 1)) throw new ErpException("Một sản phẩm chỉ nhập một dòng.");
        if (i.DueDate is DateTime due && due.Date < i.OrderDate.Date) throw new ErpException("Ngày giao không được trước ngày đơn.");
        var partner = await conn.QuerySingleOrDefaultAsync<(string? Name, bool Customer)>("select name, is_customer from partners where id = @PartnerId and company_id = @companyId", new { i.PartnerId, companyId }, tx);
        if (partner.Name is null || !partner.Customer) throw new ErpException("Chọn khách hàng (đối tượng được đánh dấu khách hàng).");
        if (old is not null && old.PartnerId != i.PartnerId && await conn.ExecuteScalarAsync<bool>("select exists(select 1 from toll_docs where order_id = @id)", new { id }, tx)) throw new ErpException("Đơn đã có phiếu vật tư của khách nên không đổi khách hàng.");
        if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from items where id = @FeeItemId and company_id = @companyId and item_type = 'service')", new { i.FeeItemId, companyId }, tx)) throw new ErpException("Chọn mặt hàng dịch vụ ghi trên hoá đơn tiền công (loại Dịch vụ).");
        if (i.WarehouseId is int wh && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouses where id = @wh and company_id = @companyId and not is_transit)", new { wh, companyId }, tx)) throw new ErpException("Kho không thuộc đơn vị đang làm việc.");
        var currency = Clean(i.Currency, 3, "Loại tiền")?.ToUpperInvariant() ?? "VND";
        if (currency != "VND" && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from currencies where trim(code) = @currency and kind = 'currency')", new { currency }, tx)) throw new ErpException($"Loại tiền {currency} chưa có trong danh mục.");
        var scrap = i.ScrapRule is "keep" ? "keep" : "return";
        var itemIds = lines.Select(l => l.ItemId).Concat(lines.SelectMany(l => l.Materials ?? []).Select(m => m.ItemId)).Distinct().ToArray();
        var items = (await conn.QueryAsync<(int Id, string Code, string Type)>("select id, code, item_type from items where company_id = @companyId and id = any(@itemIds)", new { companyId, itemIds }, tx)).ToDictionary(x => x.Id);
        if (items.Count != itemIds.Length) throw new ErpException("Có mặt hàng không thuộc đơn vị đang làm việc.");
        foreach (var l in lines)
        {
            var it = items[l.ItemId];
            if (it.Type is not ("finished" or "goods")) throw new ErpException($"{it.Code}: sản phẩm gia công phải là mặt hàng loại thành phẩm hoặc hàng hoá.");
            if (l.Quantity <= 0 || decimal.Round(l.Quantity, 3) != l.Quantity) throw new ErpException($"{it.Code}: số lượng phải lớn hơn 0, tối đa 3 số lẻ.");
            if (l.Price < 0 || decimal.Round(l.Price, 4) != l.Price) throw new ErpException($"{it.Code}: đơn giá công không âm, tối đa 4 số lẻ.");
            if (l.VatRate is decimal v && !VoucherRules.VatRates.Contains(v)) throw new ErpException($"{it.Code}: thuế suất phải là 0, 5, 8 hoặc 10%, để trống nếu không chịu thuế.");
            foreach (var m in l.Materials ?? [])
            {
                if (items[m.ItemId].Type == "service" || m.ItemId == l.ItemId) throw new ErpException($"{it.Code}: {items[m.ItemId].Code} không làm vật tư được.");
                if (m.PerUnit <= 0 || decimal.Round(m.PerUnit, 8) != m.PerUnit) throw new ErpException($"{it.Code}, {items[m.ItemId].Code}: định mức phải lớn hơn 0.");
                if (m.LossRate is < 0 or >= 100) throw new ErpException($"{it.Code}, {items[m.ItemId].Code}: hao hụt cho phép từ 0 đến dưới 100%.");
            }
            if ((l.Materials ?? []).GroupBy(m => (m.ItemId, m.Supplied)).Any(x => x.Count() > 1)) throw new ErpException($"{it.Code}: một vật tư chỉ nhập một dòng.");
        }

        int oid;
        // Mã loại hình của hợp đồng gia công với thương nhân nước ngoài (E21, 290): sổ hàng của đơn vào báo cáo quyết toán hải quan loại hình gia công.
        var customsType = Clean(i.CustomsType, 3, "Mã loại hình")?.ToUpperInvariant();
        if (customsType is not null && !CustomsSettlement.ImportCodes[CustomsSettlement.Gc].Contains(customsType))
            throw new ErpException($"Đơn nhận gia công ghi mã loại hình nhập nguyên liệu gia công: {string.Join(", ", CustomsSettlement.ImportCodes[CustomsSettlement.Gc])}.");
        var row = new { id, companyId, od = i.OrderDate.Date, dd = i.DueDate?.Date, md = i.MaterialDate?.Date, i.PartnerId, contract = Clean(i.ContractNo, 60, "Số hợp đồng"), currency, i.WarehouseId, i.FeeItemId, scrap, desc = Clean(i.Description, 500, "Diễn giải"), userId, customsType };
        if (old is null)
        {
            var no = Clean(i.OrderNo, 30, "Số đơn") ?? await NextNoAsync(conn, tx, "toll_orders", "order_no", $"NGC{i.OrderDate:yyMM}-", companyId);
            if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from toll_orders where company_id = @companyId and order_no = @no)", new { companyId, no }, tx)) throw new ErpException($"Số đơn {no} đã có.", 409);
            var code = no;
            for (var n = 2; await conn.ExecuteScalarAsync<bool>("select exists(select 1 from jobs where company_id = @companyId and code = @code)", new { companyId, code }, tx); n++) code = $"{no}-{n}";
            var job = await conn.ExecuteScalarAsync<int>("insert into jobs(company_id, code, name) values (@companyId, @code, left(@name, 250)) returning id", new { companyId, code, name = $"Gia công cho {partner.Name}, đơn {no}" }, tx);
            oid = await conn.ExecuteScalarAsync<int>("""
                insert into toll_orders(company_id, order_no, order_date, due_date, material_date, partner_id, contract_no, currency, warehouse_id, fee_item_id, job_id, scrap_rule, description, customs_type, created_by)
                values (@companyId, @no, @od::date, @dd::date, @md::date, @PartnerId, @contract, @currency, @WarehouseId, @FeeItemId, @job, @scrap, @desc, @customsType, @userId) returning id
                """, new { row.companyId, no, row.od, row.dd, row.md, row.PartnerId, row.contract, row.currency, row.WarehouseId, row.FeeItemId, job, row.scrap, row.desc, row.customsType, row.userId }, tx);
        }
        else
        {
            oid = old.Id;
            await conn.ExecuteAsync("""
                update toll_orders set order_date = @od::date, due_date = @dd::date, material_date = @md::date, partner_id = @PartnerId, contract_no = @contract, currency = @currency, warehouse_id = @WarehouseId, fee_item_id = @FeeItemId,
                    scrap_rule = @scrap, description = @desc, customs_type = @customsType, updated_by = @userId, updated_at = now() where id = @id
                """, row, tx);
        }
        // Giữ dòng cũ theo sản phẩm: lệnh sản xuất, hoá đơn đang gắn vào đó.
        var have = (await TollStore.LinesAsync(conn, tx, [oid])).ToDictionary(l => l.ItemId);
        foreach (var gone in have.Values.Where(h => lines.All(l => l.ItemId != h.ItemId)))
        {
            if (gone.InProduction > 0 || gone.Invoiced > 0) throw new ErpException($"{gone.Code}: đã có lệnh sản xuất hoặc hoá đơn nên không bỏ được.");
            await conn.ExecuteAsync("delete from toll_order_lines where id = @Id", new { gone.Id }, tx);
        }
        await conn.ExecuteAsync("update toll_order_lines set line_no = line_no + 100000 where order_id = @oid", new { oid }, tx);
        foreach (var (l, n) in lines.Select((l, n) => (l, n + 1)))
        {
            int lid;
            if (have.TryGetValue(l.ItemId, out var h))
            {
                if (l.Quantity < h.InProduction) throw new ErpException($"{h.Code}: đã lập lệnh sản xuất {h.InProduction:0.###}, số lượng không được ít hơn.");
                lid = h.Id;
                await conn.ExecuteAsync("update toll_order_lines set line_no = @n, quantity = @Quantity, price = @Price, vat_rate = @VatRate, note = @note where id = @lid", new { lid, n, l.Quantity, l.Price, l.VatRate, note = Clean(l.Note, 300, "Ghi chú dòng") }, tx);
            }
            else
                lid = await conn.ExecuteScalarAsync<int>("insert into toll_order_lines(order_id, line_no, item_id, quantity, price, vat_rate, note) values (@oid, @n, @ItemId, @Quantity, @Price, @VatRate, @note) returning id",
                    new { oid, n, l.ItemId, l.Quantity, l.Price, l.VatRate, note = Clean(l.Note, 300, "Ghi chú dòng") }, tx);
            await conn.ExecuteAsync("delete from toll_order_materials where line_id = @lid", new { lid }, tx);
            await conn.ExecuteAsync("insert into toll_order_materials(line_id, item_id, per_unit, loss_rate, supplied) values (@lid, @ItemId, @PerUnit, @LossRate, @Supplied)", (l.Materials ?? []).Select(m => new { lid, m.ItemId, m.PerUnit, m.LossRate, m.Supplied }).ToList(), tx);
        }
        if (await conn.ExecuteScalarAsync<string?>("""
                select string_agg(distinct i.code, ', ') from toll_doc_lines x join toll_docs d on d.id = x.doc_id join items i on i.id = x.item_id where d.order_id = @oid and d.kind not in ('scrap', 'deliver')
                  and not exists(select 1 from toll_order_materials m join toll_order_lines l on l.id = m.line_id where l.order_id = @oid and m.supplied and m.item_id = x.item_id)
                """, new { oid }, tx) is { } used)
            throw new ErpException($"Khách đã giao {used}, không bỏ khỏi định mức vật tư khách giao.");
        await Audit.WriteAsync(conn, tx, companyId, userId, old is null ? "create" : "update", "toll_orders", oid, old?.No ?? await conn.ExecuteScalarAsync<string>("select order_no from toll_orders where id = @oid", new { oid }, tx));
        await tx.CommitAsync();
        return oid;
    }

    private static async Task<object> AddDocAsync(HttpContext ctx, Db db, TradeService trade, int id, TollDocInput i)
    {
        var (companyId, userId) = (ctx.CompanyId(), ctx.UserId());
        var kind = i.Kind ?? "";
        if (!Kinds.TryGetValue(kind, out var label) || kind == "carry_in") throw new ErpException("Chọn loại phiếu.");
        var date = i.Date.Date;
        if (date > DateTime.Today) throw new ErpException("Ngày phiếu không được sau hôm nay.");
        await using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var h = await LoadAsync(conn, tx, companyId, id, true);
        EnsureOpen(h);
        if (date < h.OrderDate) throw new ErpException($"Ngày phiếu trước ngày đơn ({h.OrderDate:dd'/'MM'/'yyyy}).");
        // Số giao trong tháng là căn cứ ghi giá vốn: tháng đã tính giá thành thì không thêm, xoá.
        if (kind == "deliver") await ProductionOrderEndpoints.EnsureMonthOpenAsync(conn, tx, companyId, date);
        var lines = (i.Lines ?? []).Where(l => l.Quantity != 0).ToList();
        if (lines.Count == 0) throw new ErpException("Nhập số lượng của ít nhất một mặt hàng.");
        if (lines.GroupBy(l => (l.ItemId, (l.LotNo ?? "").Trim())).Any(x => x.Count() > 1)) throw new ErpException("Một mặt hàng, một lô chỉ nhập một dòng.");
        var names = (await conn.QueryAsync<(int Id, string Code)>("select id, code from items where company_id = @companyId and id = any(@ids) and item_type <> 'service'", new { companyId, ids = lines.Select(l => l.ItemId).ToArray() }, tx)).ToDictionary(x => x.Id, x => x.Code);
        var supplied = (await TollStore.NormsAsync(conn, tx, id)).Select(n => n.ItemId).ToHashSet();
        var products = (await TollStore.LinesAsync(conn, tx, [id])).Select(l => l.ItemId).ToHashSet();
        foreach (var l in lines)
        {
            if (!names.TryGetValue(l.ItemId, out var code)) throw new ErpException("Có mặt hàng không thuộc đơn vị hoặc là dịch vụ.");
            if (l.Quantity < 0 || decimal.Round(l.Quantity, 3) != l.Quantity) throw new ErpException($"{code}: số lượng phải lớn hơn 0, tối đa 3 số lẻ.");
            if (l.UnitValue is decimal v && (v < 0 || decimal.Round(v, 2) != v)) throw new ErpException($"{code}: đơn giá không âm, tối đa 2 số lẻ.");
            if (kind == "deliver" && !products.Contains(l.ItemId)) throw new ErpException($"{code} không phải sản phẩm của đơn {h.No}.");
            if (kind is not ("deliver" or "scrap") && !supplied.Contains(l.ItemId)) throw new ErpException($"{code} chưa có trong định mức vật tư khách giao của đơn {h.No}. Sửa đơn để thêm vào.");
        }
        var reason = Clean(i.Reason, 500, "Lý do");
        if (kind == "loss" && reason is null) throw new ErpException("Nhập lý do hỏng, mất.");
        int? po = null;
        if (kind is "use" or "restore")
        {
            var o = await conn.QuerySingleOrDefaultAsync<(string? Code, string Status)>("select code, status from production_orders where id = @p and toll_order_id = @id", new { p = i.ProductionOrderId, id }, tx);
            if (o.Code is null) throw new ErpException($"Chọn lệnh sản xuất của đơn {h.No}.");
            if (o.Status != "open") throw new ErpException($"Lệnh {o.Code} không còn đang thực hiện.");
            po = i.ProductionOrderId;
            if (kind == "restore")
                foreach (var l in lines)
                    if (l.Quantity > (await conn.ExecuteScalarAsync<decimal?>("select sum(case d.kind when 'use' then x.quantity else -x.quantity end) from toll_doc_lines x join toll_docs d on d.id = x.doc_id where d.production_order_id = @po and d.kind in ('use', 'restore') and x.item_id = @ItemId and x.lot_no = @lot",
                            new { po, l.ItemId, lot = (l.LotNo ?? "").Trim() }, tx) ?? 0))
                        throw new ErpException($"{names[l.ItemId]}: nhập lại nhiều hơn số đã đưa vào lệnh {o.Code}.");
        }
        Head? other = null;
        if (kind == "carry_out")
        {
            if (i.OtherOrderId is not int oid || oid == id) throw new ErpException("Chọn đơn nhận gia công sẽ dùng số vật tư này.");
            other = await LoadAsync(conn, tx, companyId, oid, true);
            EnsureOpen(other);
            if (other.PartnerId != h.PartnerId) throw new ErpException("Chỉ chuyển sang đơn của cùng khách hàng.");
            if (date < other.OrderDate) throw new ErpException($"Ngày phiếu trước ngày đơn {other.No}.");
            var there = (await TollStore.NormsAsync(conn, tx, oid)).Select(n => n.ItemId).ToHashSet();
            if (lines.FirstOrDefault(l => !there.Contains(l.ItemId)) is { } no) throw new ErpException($"{names[no.ItemId]} chưa có trong định mức vật tư khách giao của đơn {other.No}.");
        }
        long? vid = null;
        if (kind == "keep")
        {
            if (!ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Bạn không có quyền ghi sổ phiếu nhập kho.", 403);
            if (lines.FirstOrDefault(l => l.UnitValue is not > 0) is { } bare) throw new ErpException($"{names[bare.ItemId]}: nhập đơn giá để nhập kho phần được giữ.");
            var account = Clean(i.Account, 20, "Tài khoản") ?? throw new ErpException("Chọn tài khoản ghi Có phần được giữ.");
            vid = await trade.SaveInTxAsync(conn, tx, companyId, userId, new TradeInput("NK", null, date, date, h.PartnerId, null, null, null, $"Vật tư gia công được giữ, đơn {h.No}", account, null, null, null, null, null, 0, true,
                lines.Select(l => new TradeLineInput(l.ItemId, i.WarehouseId ?? h.WarehouseId, null, null, l.Quantity, l.UnitValue, null, null, null, null, null, null, LotNo: string.IsNullOrWhiteSpace(l.LotNo) ? null : l.LotNo.Trim())).ToList(), "VND", 1));
        }
        async Task<(int Id, string No)> Insert(int orderId, string k, int? otherId, int? pair)
        {
            var no = await NextNoAsync(conn, tx, "toll_docs", "doc_no", $"HGC{date:yyMM}-", companyId);
            var did = await conn.ExecuteScalarAsync<int>("""
                insert into toll_docs(company_id, order_id, doc_no, kind, doc_date, production_order_id, other_order_id, pair_id, voucher_id, partner_doc, person, reason, note, created_by)
                values (@companyId, @orderId, @no, @k, @date::date, @po, @otherId, @pair, @vid, @pd, @person, @reason, @note, @userId) returning id
                """, new { companyId, orderId, no, k, date, po, otherId, pair, vid, pd = Clean(i.PartnerDoc, 100, "Số phiếu của khách"), person = Clean(i.Person, 150, "Người giao nhận"), reason, note = Clean(i.Note, 500, "Ghi chú"), userId }, tx);
            await conn.ExecuteAsync("insert into toll_doc_lines(doc_id, item_id, quantity, lot_no, spec, unit_value) values (@did, @ItemId, @Quantity, @lot, @spec, @UnitValue)",
                lines.Select(l => new { did, l.ItemId, l.Quantity, lot = Clean(l.LotNo, 60, "Số lô") ?? "", spec = Clean(l.Spec, 200, "Quy cách, phẩm chất"), l.UnitValue }).ToList(), tx);
            return (did, no);
        }
        var made = await Insert(id, kind, other?.Id, null);
        if (other is not null)
        {
            await Insert(other.Id, "carry_in", id, made.Id);
            await TollStore.EnsureBalancedAsync(conn, tx, other.Id);
        }
        await TollStore.EnsureBalancedAsync(conn, tx, id);
        await Audit.WriteAsync(conn, tx, companyId, userId, kind, "toll_orders", id, $"{h.No}: {label.ToLowerInvariant()} {made.No}");
        await tx.CommitAsync();
        return new { id = made.Id, doc_no = made.No, voucher_id = vid };
    }

    private static async Task<object> DetailAsync(NpgsqlConnection conn, int companyId, int id)
    {
        var h = await LoadAsync(conn, null, companyId, id);
        var lines = await TollStore.LinesAsync(conn, null, [id]);
        var norms = await conn.QueryAsync("""
            select m.line_id, m.item_id, i.code as item_code, i.name as item_name, i.unit, m.per_unit, m.loss_rate, m.supplied from toll_order_materials m join toll_order_lines l on l.id = m.line_id join items i on i.id = m.item_id
            where l.order_id = @id order by l.line_no, m.supplied desc, i.code
            """, new { id });
        var bal = TollRules.Settle(await TollStore.NormsAsync(conn, null, id), lines.ToDictionary(l => l.Id, l => l.Completed), await TollStore.UsesAsync(conn, null, id));
        // Cần cho cả đơn: định mức gồm hao hụt × số lượng đơn.
        var need = TollRules.Settle(await TollStore.NormsAsync(conn, null, id), lines.ToDictionary(l => l.Id, l => l.Quantity), []).ToDictionary(b => b.ItemId, b => b.Allowed);
        var items = (await conn.QueryAsync<(int Id, string Code, string Name, string Unit)>("select id, code, name, unit from items where id = any(@ids)", new { ids = bal.Select(b => b.ItemId).ToArray() })).ToDictionary(x => x.Id);
        var docs = (await conn.QueryAsync("""
            select d.id, d.doc_no, d.kind, d.doc_date, d.production_order_id, o.code as production_order_code, d.other_order_id, x.order_no as other_order_no, d.voucher_id, v.voucher_no, d.partner_doc, d.person, d.reason, d.note, u.full_name as created_by_name,
                   (select string_agg(i.code || ' × ' || trim_scale(l.quantity) || case when l.lot_no <> '' then ' (lô ' || l.lot_no || ')' else '' end, ', ' order by l.id) from toll_doc_lines l join items i on i.id = l.item_id where l.doc_id = d.id) as items
            from toll_docs d left join production_orders o on o.id = d.production_order_id left join toll_orders x on x.id = d.other_order_id left join vouchers v on v.id = d.voucher_id left join users u on u.id = d.created_by
            where d.order_id = @id order by d.doc_date, d.id
            """, new { id })).ToList();
        var orders = await conn.QueryAsync("""
            select o.id, o.code, o.order_date, o.due_date, o.status, (select string_agg(i.code || ' × ' || trim_scale(l.quantity), ', ' order by l.line_no) from production_order_lines l join items i on i.id = l.item_id where l.order_id = o.id) as products,
                   (select sum(c.quantity) from production_completions c where c.order_id = o.id) as completed
            from production_orders o where o.toll_order_id = @id order by o.order_date, o.id
            """, new { id });
        // Vật tư khách còn phải đưa vào từng lệnh, để điền phiếu.
        var toUse = await conn.QueryAsync("""
            select o.id as production_order_id, m.item_id, round(sum(pl.quantity * m.per_unit * (1 + m.loss_rate / 100)), 3) as need,
                   coalesce((select sum(case d.kind when 'use' then x.quantity else -x.quantity end) from toll_doc_lines x join toll_docs d on d.id = x.doc_id where d.production_order_id = o.id and d.kind in ('use', 'restore') and x.item_id = m.item_id), 0) as used
            from production_orders o join production_order_lines pl on pl.order_id = o.id join toll_order_lines l on l.order_id = o.toll_order_id and l.item_id = pl.item_id join toll_order_materials m on m.line_id = l.id and m.supplied
            where o.toll_order_id = @id and o.status = 'open' group by o.id, m.item_id
            """, new { id });
        var invoices = await conn.QueryAsync("""
            select v.id, v.voucher_no, v.voucher_date, v.status, v.invoice_no, v.total_amount, trim(v.currency) as currency, sum(x.quantity) as quantity, (select coalesce(sum(t.quantity), 0) from trade_lines t where t.voucher_id = v.id) as voucher_quantity
            from toll_invoices x join vouchers v on v.id = x.voucher_id where x.order_id = @id group by v.id order by v.voucher_date, v.id
            """, new { id });
        var s = await conn.QuerySingleOrDefaultAsync<(int Id, DateTime Date, long? Voucher, string? VoucherNo, string? Note, string Detail)>("""
            select s.id, s.settle_date::timestamp, s.voucher_id, v.voucher_no, s.note, s.detail::text from toll_settlements s left join vouchers v on v.id = s.voucher_id where s.order_id = @id
            """, new { id });
        var stock = await TollStore.StockAsync(conn, null, companyId, [id], DateTime.Today);
        return new
        {
            id = h.Id, order_no = h.No, order_date = h.OrderDate, due_date = h.DueDate, material_date = h.MaterialDate, partner_id = h.PartnerId, partner_code = h.PartnerCode, partner_name = h.PartnerName, contract_no = h.ContractNo,
            currency = h.Currency, warehouse_id = h.WarehouseId, fee_item_id = h.FeeItemId, job_id = h.JobId, scrap_rule = h.ScrapRule, description = h.Description, status = h.Status, customs_type = h.CustomsType,
            job_code = await conn.ExecuteScalarAsync<string>("select code from jobs where id = @j", new { j = h.JobId }),
            lines = lines.Select(l => new
            {
                id = l.Id, item_id = l.ItemId, item_code = l.Code, item_name = l.Name, unit = l.Unit, quantity = l.Quantity, price = l.Price, vat_rate = l.VatRate, note = l.Note, in_production = l.InProduction, completed = l.Completed, delivered = l.Delivered,
                waiting = l.Waiting, invoiced = l.Invoiced, to_invoice = l.ToInvoice, materials = norms.Where(n => n.line_id == l.Id),
            }),
            materials = bal.Select(b => new
            {
                item_id = b.ItemId, item_code = items[b.ItemId].Code, item_name = items[b.ItemId].Name, unit = items[b.ItemId].Unit, need = need.GetValueOrDefault(b.ItemId), received = b.Use.Received, used = b.Use.Used, lost = b.Use.Lost,
                returned = b.Use.Returned, carried = b.Use.Carried, kept = b.Use.Kept, remaining = b.Use.Remaining, norm = b.Norm, allowed = b.Allowed, over = b.Over, saved = b.Saved,
            }),
            stock = stock.Select(x => new { item_id = x.ItemId, lot_no = x.LotNo, quantity = x.Quantity, spec = x.Spec }), docs, production_orders = orders, to_use = toUse, invoices,
            settlement = s.Id == 0 ? null : new { date = s.Date, voucher_id = s.Voucher, voucher_no = s.VoucherNo, note = s.Note, detail = JsonSerializer.Deserialize<JsonElement>(s.Detail) },
        };
    }
}
