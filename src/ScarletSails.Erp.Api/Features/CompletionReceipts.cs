using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Nhập kho thành phẩm ngay khi báo hoàn thành lệnh sản xuất (242): phiếu nhập Nợ TK thành phẩm / Có 154 ngày hoàn thành theo giá tạm tính để bán / giao được
/// ngay trong tháng. Tính giá thành tháng sửa đơn giá của chính phiếu đó thành giá thực tế (không lập phiếu điều chỉnh); huỷ tính giá thành thì trả về giá
/// tạm tính. Bút toán Có 154 tạm tính không tính vào dở dang của tháng khi tính giá thành.
/// </summary>
public static class CompletionReceipts
{
    /// <param name="LineId">Dòng hàng của phiếu nhập.</param>
    /// <param name="JobId">Vụ việc của lệnh sản xuất.</param>
    internal sealed record Receipt(int CompletionId, long VoucherId, string VoucherNo, long LineId, int OrderId, string OrderCode, int? JobId, int ItemId,
        string ItemCode, DateTime Date, decimal Quantity, decimal UnitCost, decimal? Provisional);

    /// <summary>Đơn giá thực tế cho phiếu nhập của một lần hoàn thành.</summary>
    internal sealed record Price(int CompletionId, decimal UnitCost, int? JobId);

    private sealed record Completion(int OrderId, string Code, int? JobId, int? WarehouseId, int ItemId, string ItemCode, DateTime Date, decimal Quantity,
        string? LotNo, DateTime? ExpiryDate, bool TrackSerial);

    /// <summary>Giá tạm tính gợi ý: giá thành định mức còn hiệu lực tại ngày, giá thành thực tế bình quân của lần tính giá thành gần nhất trước tháng đó.</summary>
    internal static async Task<(decimal? Cost, string? Source)> SuggestAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, int itemId, int? jobId,
        DateTime date, string mode)
    {
        var standard = await conn.ExecuteScalarAsync<decimal?>("""
            select material + labor + machine + overhead from standard_costs
            where company_id = @companyId and item_id = @itemId and effective_from <= @date::date order by effective_from desc limit 1
            """, new { companyId, itemId, date }, tx);
        // Cùng tháng có nhiều dòng (kho, vụ việc, lô): ưu tiên đúng vụ việc của lệnh, rồi bình quân theo số lượng.
        var last = await conn.QuerySingleOrDefaultAsync<(decimal? Cost, int Year, int Month)>("""
            select sum(x.amount) / nullif(sum(x.quantity), 0), x.year, x.month
            from (select j.year, j.month, (p->>'amount')::numeric as amount, (p->>'quantity')::numeric as quantity,
                         (p->>'job_id')::int is not distinct from @jobId::int as same_job
                  from period_jobs j
                  cross join lateral jsonb_array_elements(case when jsonb_typeof(j.detail->'products') = 'array' then j.detail->'products' else '[]'::jsonb end) p
                  where j.company_id = @companyId and j.job = 'costing' and make_date(j.year, j.month, 1) < date_trunc('month', @date::date)
                    and (p->>'item_id')::int = @itemId) x
            group by x.year, x.month, x.same_job
            order by x.year desc, x.month desc, x.same_job desc limit 1
            """, new { companyId, itemId, jobId, date }, tx);
        return ProductionOrders.ProvisionalCost(mode, standard, last.Cost, $"giá thành tháng {last.Month:00}/{last.Year}");
    }

    /// <param name="Note">Lưu ý khi phiếu chưa ghi sổ (cần duyệt).</param>
    /// <param name="PendingRequestId">Lần gửi duyệt đang chờ — báo người duyệt sau khi giao dịch xong.</param>
    internal sealed record Created(string VoucherNo, string? Note, long? PendingRequestId);

    /// <summary>
    /// Lập phiếu nhập kho thành phẩm của một lần báo hoàn thành (đã ghi dòng production_completions). Không bật tuỳ chọn thì bỏ qua (null).
    /// Đơn vị có quy trình duyệt áp cho phiếu nhập kho: phiếu lưu nháp, gửi duyệt (quy trình bật tự gửi) — báo hoàn thành vẫn được ghi nhận, hàng chưa vào kho.
    /// </summary>
    internal static async Task<Created?> CreateAsync(NpgsqlConnection conn, NpgsqlTransaction tx, TradeService trade, int companyId, int userId, int completionId,
        CompletionLineInput input)
    {
        var s = await SystemExtraEndpoints.SettingsAsync(conn, companyId);
        if (!s.CompletionReceipt) return null;
        // Sản phẩm nhận gia công (271) là hàng của khách: không nhập kho đơn vị.
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from production_completions c join production_orders o on o.id = c.order_id where c.id = @completionId and o.toll_order_id is not null)", new { completionId }, tx)) return null;
        var c = await conn.QuerySingleAsync<Completion>("""
            select o.id as "OrderId", o.code as "Code", o.job_id as "JobId", o.finished_warehouse_id as "WarehouseId", l.item_id as "ItemId", i.code as "ItemCode",
                   c.completion_date::timestamp as "Date", c.quantity as "Quantity", c.lot_no as "LotNo", c.expiry_date::timestamp as "ExpiryDate", i.track_serial as "TrackSerial"
            from production_completions c join production_order_lines l on l.id = c.line_id join production_orders o on o.id = c.order_id join items i on i.id = l.item_id
            where c.id = @completionId and o.company_id = @companyId
            """, new { completionId, companyId }, tx);
        var price = input.UnitCost;
        if (price is decimal given && (given < 0 || decimal.Round(given, 2) != given)) throw new ErpException($"{c.ItemCode}: giá tạm tính không âm, tối đa 2 số lẻ.");
        if (price is null or 0) price = (await SuggestAsync(conn, tx, companyId, c.ItemId, c.JobId, c.Date, s.CompletionPrice)).Cost;
        if (price is not > 0)
            throw new ErpException($"{c.ItemCode}: chưa có giá tạm tính để nhập kho — ghi giá tạm tính khi báo hoàn thành, hoặc khai giá thành định mức của thành phẩm.");
        var serials = SerialRules.Normalize(c.ItemCode, input.Serials);
        if (serials.Count > 0 && !c.TrackSerial) throw new ErpException($"{c.ItemCode} không theo dõi serial.");
        var vid = await trade.SaveInTxAsync(conn, tx, companyId, userId, new TradeInput("NK", null, c.Date, c.Date, null, null, null, null,
            $"Nhập kho thành phẩm hoàn thành lệnh {c.Code}", "154", null, null, null, null, null, 0, true,
            [new TradeLineInput(c.ItemId, c.WarehouseId, null, null, c.Quantity, price, null, null, null, null, c.JobId, null, BinId: input.BinId,
                Serials: serials.Count > 0 ? serials : null, CompletionId: completionId, LotNo: c.LotNo, ExpiryDate: c.ExpiryDate)],
            ProductionOrderId: c.OrderId));
        await SerialStore.EnsureAsync(conn, tx, companyId, vid, []);
        await conn.ExecuteAsync("update production_completions set receipt_voucher_id = @vid, provisional_cost = @price where id = @completionId",
            new { vid, price, completionId }, tx);
        var no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx) ?? "";
        var doc = await ApprovalEndpoints.LoadDocAsync(conn, tx, companyId, vid, null);
        if (await ApprovalEndpoints.RuleForAsync(conn, tx, companyId, doc) is not int ruleId) return new(no, null, null);
        var rule = await conn.QuerySingleAsync<(string Name, bool AutoSubmit)>("select name, auto_submit from approval_rules where id = @ruleId", new { ruleId }, tx);
        await TradeService.RebuildInTxAsync(conn, tx, companyId, userId, vid, false);
        if (!rule.AutoSubmit)
            return new(no, $"{no} cần duyệt theo quy trình \"{rule.Name}\" — đã lưu nháp, mở phiếu bấm Gửi duyệt; hàng chưa vào kho.", null);
        var request = await ApprovalEndpoints.SubmitAsync(conn, tx, companyId, userId, await ApprovalEndpoints.LoadDocAsync(conn, tx, companyId, vid, null), $"Báo hoàn thành lệnh {c.Code}");
        if (await conn.ExecuteScalarAsync<string>("select status from approval_requests where id = @request", new { request }, tx) != "approved")
            return new(no, $"{no} cần duyệt theo quy trình \"{rule.Name}\" — đã lưu nháp và gửi duyệt; duyệt xong ghi sổ thì hàng mới vào kho.", request);
        await TradeService.RebuildInTxAsync(conn, tx, companyId, userId, vid, true);
        await SerialStore.EnsureAsync(conn, tx, companyId, vid, []);
        return new(no, null, null);
    }

    /// <summary>Tính giá thành cần mọi phiếu nhập theo lần hoàn thành của tháng đã ghi sổ: phiếu còn nháp thì giá vốn, dở dang của tháng sai.</summary>
    internal static async Task EnsurePostedAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int y, int m)
    {
        var drafts = (await conn.QueryAsync<string>("""
            select v.voucher_no || case when exists(select 1 from approval_requests a where a.voucher_id = v.id and a.status = 'pending') then ' (đang chờ duyệt)' else '' end
            from production_completions c join production_orders o on o.id = c.order_id join vouchers v on v.id = c.receipt_voucher_id
            where o.company_id = @companyId and c.completion_date between @from::date and @to::date and v.status <> 'posted' order by v.voucher_no
            """, new { companyId, from = new DateTime(y, m, 1), to = new DateTime(y, m, 1).AddMonths(1).AddDays(-1) }, tx)).ToList();
        if (drafts.Count > 0)
            throw new ErpException($"Còn {drafts.Count} phiếu nhập thành phẩm trong tháng chưa ghi sổ: {string.Join(", ", drafts.Take(5))}{(drafts.Count > 5 ? "…" : "")} — duyệt, ghi sổ hoặc xoá lần báo hoàn thành trước khi tính giá thành.", 409);
    }

    /// <summary>Xoá một lần báo hoàn thành (bên gọi đã kiểm tháng còn mở): xoá luôn phiếu nhập của lần đó — hàng đã xuất thì bị chặn vì âm kho.</summary>
    internal static async Task DeleteCompletionAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int completionId)
    {
        var order = await conn.ExecuteScalarAsync<int>("select order_id from production_completions where id = @completionId", new { completionId }, tx);
        var own = await conn.ExecuteScalarAsync<long?>("select receipt_voucher_id from production_completions where id = @completionId", new { completionId }, tx);
        if (own is long v) await TradeService.DeleteInTxAsync(conn, tx, companyId, v);
        // Lô thành phẩm (159): lần hoàn thành đã nhập kho thành một lô ở phiếu tính giá thành — xoá thì mất liên kết truy xuất lô về NVL của lệnh.
        var receipt = await conn.ExecuteScalarAsync<string?>("""
            select string_agg(distinct v.voucher_no, ', ') from trade_lines t join vouchers v on v.id = t.voucher_id where t.completion_id = @completionId
            """, new { completionId }, tx);
        if (receipt is not null)
            throw new ErpException($"Lần báo hoàn thành đã nhập kho thành phẩm ({receipt}) — huỷ tính giá thành tháng / sửa phiếu nhập trước khi xoá.", 409);
        await conn.ExecuteAsync("delete from production_completions where id = @completionId", new { completionId }, tx);
        await TollStore.EnsureCompletionsAsync(conn, tx, order);
    }

    /// <summary>Phiếu nhập do báo hoàn thành lập chỉ xoá bằng xoá lần báo hoàn thành.</summary>
    internal static async Task EnsureVoucherFreeAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long voucherId)
    {
        if (await conn.ExecuteScalarAsync<string?>("""
                select o.code || ' ngày ' || to_char(c.completion_date, 'DD/MM/YYYY') from production_completions c join production_orders o on o.id = c.order_id
                where c.receipt_voucher_id = @voucherId
                """, new { voucherId }, tx) is { } no)
            throw new ErpException($"Phiếu này do báo hoàn thành lệnh sản xuất {no} lập — xoá lần báo hoàn thành ở màn Lệnh sản xuất; giá thực tế cập nhật khi tính giá thành.", 409);
    }

    /// <summary>Phiếu nhập theo lần hoàn thành trong tháng.</summary>
    internal static async Task<List<Receipt>> MonthAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction? tx, int companyId, int y, int m)
        => (await conn.QueryAsync<Receipt>("""
            select c.id as "CompletionId", v.id as "VoucherId", v.voucher_no as "VoucherNo", t.id as "LineId", o.id as "OrderId", o.code as "OrderCode",
                   o.job_id as "JobId", t.item_id as "ItemId", i.code as "ItemCode", c.completion_date::timestamp as "Date", t.quantity as "Quantity",
                   t.unit_price as "UnitCost", c.provisional_cost as "Provisional"
            from production_completions c join production_orders o on o.id = c.order_id join vouchers v on v.id = c.receipt_voucher_id
            join trade_lines t on t.voucher_id = v.id join items i on i.id = t.item_id
            where o.company_id = @companyId and c.completion_date between @from::date and @to::date
            order by c.completion_date, c.id
            """, new { companyId, from = new DateTime(y, m, 1), to = new DateTime(y, m, 1).AddMonths(1).AddDays(-1) }, tx)).ToList();

    /// <summary>Ghi đơn giá (và vụ việc theo cách tính giá thành) lên các phiếu nhập, dựng lại bút toán. Trả số phiếu đổi giá.</summary>
    internal static async Task<int> ApplyAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, List<Receipt> receipts, IEnumerable<Price> prices)
    {
        var by = receipts.ToDictionary(r => r.CompletionId);
        var changed = 0;
        // Phiếu đã ghi sổ từ trước (EnsurePostedAsync): thay giá không phải duyệt lại — trigger duyệt đọc biến này lúc commit.
        await conn.ExecuteAsync("select set_config('erp.receipt_reprice', 'on', true)", transaction: tx);
        foreach (var p in prices)
        {
            var r = by[p.CompletionId];
            var touched = await conn.ExecuteAsync("""
                update trade_lines set unit_price = @UnitCost, job_id = @JobId
                where id = @LineId and (unit_price is distinct from @UnitCost or job_id is distinct from @JobId::int)
                """, new { p.UnitCost, p.JobId, r.LineId }, tx);
            if (touched == 0) continue;
            await TradeService.RebuildInTxAsync(conn, tx, companyId, userId, r.VoucherId, true);
            if (p.UnitCost != r.UnitCost) changed++;
        }
        return changed;
    }

    /// <summary>Huỷ tính giá thành: trả các phiếu nhập trong tháng về giá tạm tính, vụ việc của lệnh.</summary>
    internal static async Task RestoreAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int y, int m)
    {
        var rows = await MonthAsync(conn, tx, companyId, y, m);
        await ApplyAsync(conn, tx, companyId, userId, rows,
            rows.Where(r => r.Provisional is not null).Select(r => new Price(r.CompletionId, r.Provisional!.Value, r.JobId)));
    }
}
