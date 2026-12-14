using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record SupplierEvalSaveInput(DateTime From, DateTime To, int? WPrice, int? WTime, int? WQty, int? WQuality, int? GraceDays, int? WQc = null);
public sealed record SupplierEvalNoteInput(string? Note);

/// <summary>
/// Đánh giá nhà cung cấp (155): giá (so bình quân các nhà cung cấp cùng mặt hàng), giao đúng hạn / đủ số lượng (theo dòng đơn mua có hạn giao trong kỳ),
/// chất lượng (trả lại + giảm giá hàng mua so với giá trị mua), kiểm tra khi nhập (tỷ lệ đạt theo giá trị của phiếu kiểm tra chất lượng — 158). Tính lại mỗi lần từ chứng từ đã ghi sổ; lưu kết quả kỳ để xem lịch sử / xếp hạng gần nhất.
/// </summary>
public static class SupplierEvaluationEndpoints
{
    internal sealed record EvalRow(int PartnerId, string PartnerCode, string PartnerName, decimal Purchase, decimal? PriceDiffPercent, int PoLines, int LateLines,
        decimal PoValue, decimal OnTimeValue, decimal ReceivedValue, decimal Returns, decimal Allowances, int MatchIssues, SupplierScores Scores,
        string? LastGrade, decimal? LastTotal, DateTime? LastPeriodTo, int QcInspections = 0, decimal QcInspectedValue = 0, decimal QcRejectedValue = 0);

    private sealed record PoLine(int PartnerId, long Id, string OrderNo, string ItemCode, string ItemName, decimal Quantity, decimal Value, DateTime DeliveryDate,
        decimal OnTime, decimal Received, DateTime? FirstReceipt);

    private static (DateTime From, DateTime To) Range(DateTime? from, DateTime? to)
    {
        var t = (to ?? DateTime.Today).Date;
        var f = (from ?? new DateTime(t.Year, 1, 1)).Date;
        if (f > t) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
        if (t > f.AddYears(5)) throw new ErpException("Kỳ đánh giá tối đa 5 năm.");
        return (f, t);
    }

    private static int Grace(int? days) => days is int g ? (g is < 0 or > 60 ? throw new ErpException("Số ngày giao trễ cho phép từ 0 đến 60.") : g) : 0;

    private static SupplierWeights Weights(int? p, int? t, int? q, int? k, int? qc = null)
    {
        var d = SupplierWeights.Default;
        var w = new SupplierWeights(p ?? d.Price, t ?? d.Time, q ?? d.Quantity, k ?? d.Quality, qc ?? d.Inspection);
        w.Validate();
        return w;
    }

    /// <summary>Dòng đơn mua (VND sau chiết khấu) có hạn giao trong kỳ, số nhận đến hạn (+ ngày cho phép) và đến cuối kỳ.</summary>
    private static Task<IEnumerable<PoLine>> PoLinesAsync(IDbConnection conn, int companyId, DateTime from, DateTime to, int grace, int? partnerId)
        => conn.QueryAsync<PoLine>("""
            select o.partner_id as "PartnerId", ol.id as "Id", o.order_no as "OrderNo", i.code as "ItemCode", i.name as "ItemName", ol.quantity as "Quantity",
                   round((ol.amount - ol.discount_amount) * o.exchange_rate, 0) as "Value", o.delivery_date::timestamp as "DeliveryDate",
                   coalesce(sum(r.quantity) filter (where r.voucher_date <= o.delivery_date + @grace), 0) as "OnTime",
                   coalesce(sum(r.quantity) filter (where r.voucher_date <= greatest(@to::date, o.delivery_date + @grace)), 0) as "Received",
                   min(r.voucher_date)::timestamp as "FirstReceipt"
            from orders o
            join order_lines ol on ol.order_id = o.id
            join items i on i.id = ol.item_id
            left join lateral (
                select t.quantity, v.voucher_date from trade_lines t join vouchers v on v.id = t.voucher_id
                where t.order_line_id = ol.id and v.status = 'posted' and v.voucher_type in ('MH', 'NK')
            ) r on true
            where o.company_id = @companyId and o.kind = 'PO' and o.status in ('open', 'done') and ol.quantity > 0
              and o.delivery_date between @from::date and @to::date and (@partnerId::int is null or o.partner_id = @partnerId)
            group by o.partner_id, ol.id, o.order_no, i.code, i.name, ol.quantity, ol.amount, ol.discount_amount, o.exchange_rate, o.delivery_date
            order by o.delivery_date, o.order_no, ol.line_no
            """, new { companyId, from, to, grace, partnerId });

    /// <summary>Dòng hoá đơn mua đã ghi sổ trong kỳ (giá trị VND sau chiết khấu) — giá bình quân của mặt hàng mua từ ít nhất 2 nhà cung cấp.</summary>
    private const string PurchaseLinesSql = """
        with l as (
            select v.partner_id, v.id as voucher_id, v.voucher_no, v.voucher_date, t.item_id, t.quantity, t.net_vnd
            from vouchers v join trade_lines t on t.voucher_id = v.id
            where v.company_id = @companyId and v.voucher_type = 'MH' and v.status = 'posted' and v.partner_id is not null
              and v.voucher_date between @from::date and @to::date and t.quantity > 0
        ), avgp as (
            select item_id, sum(net_vnd) / sum(quantity) as avg_price from l group by item_id having count(distinct partner_id) >= 2
        )
        """;

    internal static async Task<List<EvalRow>> EvaluateAsync(IDbConnection conn, int companyId, DateTime from, DateTime to, SupplierWeights w, int grace,
        int? partnerId = null)
    {
        var prm = new { companyId, from, to, partnerId };
        var purchase = (await conn.QueryAsync<(int Pid, decimal Net, decimal? Priced, decimal? Ref)>($"""
            {PurchaseLinesSql}
            select l.partner_id, sum(l.net_vnd), sum(l.net_vnd) filter (where a.item_id is not null), sum(l.quantity * a.avg_price)
            from l left join avgp a on a.item_id = l.item_id
            where @partnerId::int is null or l.partner_id = @partnerId
            group by l.partner_id
            """, prm)).ToDictionary(x => x.Pid);
        var po = (await PoLinesAsync(conn, companyId, from, to, grace, partnerId)).ToList();
        // Hàng trả lại (TM) và giảm giá hàng mua (CP chỉ giảm giá — số giảm lưu ở trade_costs, dương) đã ghi sổ trong kỳ.
        var defects = (await conn.QueryAsync<(int Pid, decimal Returns, decimal Allowances)>("""
            select v.partner_id,
                   coalesce(sum((select sum(t.net_vnd) from trade_lines t where t.voucher_id = v.id)) filter (where v.voucher_type = 'TM'), 0),
                   coalesce(sum((select sum(c.amount) from trade_costs c where c.voucher_id = v.id)) filter (where v.voucher_type = 'CP' and v.price_only), 0)
            from vouchers v
            where v.company_id = @companyId and v.status = 'posted' and v.partner_id is not null and v.voucher_date between @from::date and @to::date
              and (v.voucher_type = 'TM' or (v.voucher_type = 'CP' and v.price_only)) and (@partnerId::int is null or v.partner_id = @partnerId)
            group by v.partner_id
            """, prm)).ToDictionary(x => x.Pid);
        var matches = (await conn.QueryAsync<(int Pid, int N)>("""
            select partner_id, count(*)::int from vouchers
            where company_id = @companyId and voucher_type = 'MH' and status = 'posted' and match_issues is not null and partner_id is not null
              and voucher_date between @from::date and @to::date and (@partnerId::int is null or partner_id = @partnerId)
            group by partner_id
            """, prm)).ToDictionary(x => x.Pid, x => x.N);
        // Kiểm tra chất lượng khi nhập (158): phiếu kiểm hàng mua kết luận trong kỳ.
        var qc = (await QcEndpoints.SupplierRatesAsync(conn, companyId, from, to, partnerId)).ToDictionary(x => x.PartnerId);
        var ids = purchase.Keys.Concat(po.Select(p => p.PartnerId)).Concat(defects.Keys).Concat(qc.Keys).Distinct().ToArray();
        if (ids.Length == 0) return [];
        var names = (await conn.QueryAsync<(int Id, string Code, string Name)>(
            "select id, code, name from partners where company_id = @companyId and id = any(@ids)", new { companyId, ids })).ToDictionary(x => x.Id);
        var last = await LatestAsync(conn, companyId, ids);
        var rows = new List<EvalRow>();
        foreach (var id in ids.Where(names.ContainsKey))
        {
            var p = purchase.GetValueOrDefault(id);
            decimal? diff = p.Ref is decimal r && r > 0 && p.Priced is decimal pr ? Math.Round((pr - r) / r * 100, 2) : null;
            var lines = po.Where(x => x.PartnerId == id).ToList();
            decimal Part(PoLine l, decimal q) => l.Value * Math.Min(1, q / l.Quantity);
            var poValue = lines.Sum(l => l.Value);
            var onTime = Math.Round(lines.Sum(l => Part(l, l.OnTime)), 0);
            var received = Math.Round(lines.Sum(l => Part(l, l.Received)), 0);
            var d = defects.GetValueOrDefault(id);
            var k = qc.GetValueOrDefault(id);
            var scores = SupplierScore.Combine(SupplierScore.Price(diff), SupplierScore.Ratio(onTime, poValue), SupplierScore.Ratio(received, poValue),
                SupplierScore.Quality(p.Net, d.Returns + d.Allowances), w,
                k is null ? null : SupplierScore.Ratio(k.InspectedValue - k.RejectedValue, k.InspectedValue));
            var l0 = last.GetValueOrDefault(id);
            rows.Add(new(id, names[id].Code, names[id].Name, p.Net, diff, lines.Count, lines.Count(l => l.OnTime < l.Quantity), poValue, onTime, received,
                d.Returns, d.Allowances, matches.GetValueOrDefault(id), scores, l0?.Grade, l0?.Total, l0?.PeriodTo, k?.Inspections ?? 0, k?.InspectedValue ?? 0,
                k?.RejectedValue ?? 0));
        }
        return rows.OrderByDescending(r => r.Scores.Total ?? -1).ThenBy(r => r.PartnerCode, StringComparer.Ordinal).ToList();
    }

    internal sealed record Latest(string Grade, decimal Total, DateTime PeriodFrom, DateTime PeriodTo);

    /// <summary>Kết quả đã lưu gần nhất (theo cuối kỳ) của từng nhà cung cấp.</summary>
    internal static async Task<Dictionary<int, Latest>> LatestAsync(IDbConnection conn, int companyId, IEnumerable<int> partnerIds)
    {
        var ids = partnerIds.Distinct().ToArray();
        if (ids.Length == 0) return [];
        return (await conn.QueryAsync<(int Pid, string Grade, decimal Total, DateTime From, DateTime To)>("""
            select distinct on (partner_id) partner_id, grade, total_score, period_from::timestamp, period_to::timestamp
            from supplier_evaluations where company_id = @companyId and partner_id = any(@ids)
            order by partner_id, period_to desc, id desc
            """, new { companyId, ids })).ToDictionary(x => x.Pid, x => new Latest(x.Grade, x.Total, x.From, x.To));
    }

    private static object Json(EvalRow r) => new
    {
        partner_id = r.PartnerId, partner_code = r.PartnerCode, partner_name = r.PartnerName, purchase = r.Purchase, price_diff_percent = r.PriceDiffPercent,
        po_lines = r.PoLines, late_lines = r.LateLines, po_value = r.PoValue, on_time_value = r.OnTimeValue, received_value = r.ReceivedValue,
        returns = r.Returns, allowances = r.Allowances, match_issues = r.MatchIssues,
        price_score = r.Scores.Price, time_score = r.Scores.Time, qty_score = r.Scores.Quantity, quality_score = r.Scores.Quality,
        qc_inspections = r.QcInspections, qc_inspected_value = r.QcInspectedValue, qc_rejected_value = r.QcRejectedValue,
        qc_reject_percent = r.QcInspectedValue > 0 ? Math.Round(100 * r.QcRejectedValue / r.QcInspectedValue, 2) : (decimal?)null, qc_score = r.Scores.Inspection,
        total_score = r.Scores.Total, grade = r.Scores.Grade, last_grade = r.LastGrade, last_total = r.LastTotal, last_period_to = r.LastPeriodTo,
    };

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/ap").RequireAuthorization().CompanyScope();

        g.MapGet("/supplier-evaluation", async (HttpContext ctx, Db db, DateTime? from, DateTime? to, int? wPrice, int? wTime, int? wQty, int? wQuality, int? graceDays, int? wQc) =>
        {
            var (f, t) = Range(from, to);
            var w = Weights(wPrice, wTime, wQty, wQuality, wQc);
            await using var conn = await db.OpenAsync();
            var rows = await EvaluateAsync(conn, ctx.CompanyId(), f, t, w, Grace(graceDays));
            return Results.Ok(new { from = f, to = t, weights = new { price = w.Price, time = w.Time, qty = w.Quantity, quality = w.Quality, qc = w.Inspection }, rows = rows.Select(Json) });
        }).RequirePerm(Perm.ReportView);

        // Chi tiết một nhà cung cấp: dòng đơn mua (đúng hạn / đủ), dòng mua so giá bình quân, chứng từ trả lại / giảm giá.
        g.MapGet("/supplier-evaluation/detail", async (HttpContext ctx, Db db, int partnerId, DateTime? from, DateTime? to, int? graceDays) =>
        {
            var (f, t) = Range(from, to);
            var grace = Grace(graceDays);
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var po = (await PoLinesAsync(conn, companyId, f, t, grace, partnerId)).Select(l => new
            {
                order_no = l.OrderNo, item_code = l.ItemCode, item_name = l.ItemName, quantity = l.Quantity, value = l.Value, delivery_date = l.DeliveryDate,
                on_time = l.OnTime, received = l.Received, first_receipt = l.FirstReceipt, late = l.OnTime < l.Quantity,
            });
            var prices = await conn.QueryAsync($"""
                {PurchaseLinesSql}
                select l.voucher_id, l.voucher_no, l.voucher_date, i.code as item_code, i.name as item_name, l.quantity,
                       round(l.net_vnd / l.quantity, 2) as unit_price, round(a.avg_price, 2) as avg_price,
                       round((l.net_vnd / l.quantity - a.avg_price) / nullif(a.avg_price, 0) * 100, 2) as diff_percent
                from l join avgp a on a.item_id = l.item_id join items i on i.id = l.item_id
                where l.partner_id = @partnerId order by l.voucher_date, l.voucher_no
                """, new { companyId, from = f, to = t, partnerId });
            var defects = await conn.QueryAsync("""
                select v.id as voucher_id, v.voucher_no, v.voucher_type, v.voucher_date, v.description,
                       case when v.voucher_type = 'TM' then (select sum(t.net_vnd) from trade_lines t where t.voucher_id = v.id)
                            else (select sum(c.amount) from trade_costs c where c.voucher_id = v.id) end as amount
                from vouchers v
                where v.company_id = @companyId and v.partner_id = @partnerId and v.status = 'posted' and v.voucher_date between @from::date and @to::date
                  and (v.voucher_type = 'TM' or (v.voucher_type = 'CP' and v.price_only))
                order by v.voucher_date, v.voucher_no
                """, new { companyId, partnerId, from = f, to = t });
            var history = await conn.QueryAsync("""
                select e.id, e.period_from, e.period_to, e.price_score, e.time_score, e.qty_score, e.quality_score, e.qc_score, e.total_score, e.grade, e.note,
                       e.created_at, u.full_name as created_by_name
                from supplier_evaluations e left join users u on u.id = e.created_by
                where e.company_id = @companyId and e.partner_id = @partnerId order by e.period_to desc, e.id desc
                """, new { companyId, partnerId });
            // Phiếu kiểm tra chất lượng hàng mua của nhà cung cấp kết luận trong kỳ (158).
            var inspections = await conn.QueryAsync("""
                select q.id, q.insp_no, q.decided_date::timestamp as decided_date, v.voucher_type, v.voucher_no, i.code as item_code, i.name as item_name,
                       q.quantity, q.accepted_qty, q.rejected_qty, q.reject_reason
                from qc_inspections q join items i on i.id = q.item_id join vouchers v on v.id = q.voucher_id
                where q.company_id = @companyId and q.partner_id = @partnerId and q.status = 'done' and q.source in ('MH', 'NK')
                  and q.decided_date between @from::date and @to::date
                order by q.decided_date, q.insp_no
                """, new { companyId, partnerId, from = f, to = t });
            return Results.Ok(new { po_lines = po, prices, defects, history, inspections });
        }).RequirePerm(Perm.ReportView);

        // Lưu kết quả kỳ: chụp điểm mọi nhà cung cấp có số liệu; lưu lại cùng kỳ thì thay (giữ ghi chú đã có).
        g.MapPost("/supplier-evaluations", async (HttpContext ctx, Db db, SupplierEvalSaveInput i) =>
        {
            var (f, t) = Range(i.From, i.To);
            var w = Weights(i.WPrice, i.WTime, i.WQty, i.WQuality, i.WQc);
            var grace = Grace(i.GraceDays);
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var rows = (await EvaluateAsync(conn, companyId, f, t, w, grace)).Where(r => r.Scores.Total is not null).ToList();
            foreach (var r in rows)
                await conn.ExecuteAsync("""
                    insert into supplier_evaluations(company_id, partner_id, period_from, period_to, price_score, time_score, qty_score, quality_score, qc_score, total_score, grade,
                        w_price, w_time, w_qty, w_quality, w_qc, grace_days, created_by)
                    values (@companyId, @pid, @f, @t, @price, @time, @qty, @quality, @qcs, @total, @grade, @wp, @wt, @wq, @wk, @wqc, @grace, @u)
                    on conflict (company_id, partner_id, period_from, period_to) do update set price_score = excluded.price_score, time_score = excluded.time_score,
                        qty_score = excluded.qty_score, quality_score = excluded.quality_score, qc_score = excluded.qc_score, total_score = excluded.total_score, grade = excluded.grade,
                        w_price = excluded.w_price, w_time = excluded.w_time, w_qty = excluded.w_qty, w_quality = excluded.w_quality, w_qc = excluded.w_qc,
                        grace_days = excluded.grace_days, created_by = excluded.created_by, created_at = now()
                    """, new { companyId, pid = r.PartnerId, f, t, price = r.Scores.Price, time = r.Scores.Time, qty = r.Scores.Quantity, quality = r.Scores.Quality,
                        qcs = r.Scores.Inspection, total = r.Scores.Total, grade = r.Scores.Grade, wp = w.Price, wt = w.Time, wq = w.Quantity, wk = w.Quality,
                        wqc = w.Inspection, grace, u = ctx.UserId() }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "save", "supplier-evaluation", null,
                $"{f:dd'/'MM'/'yyyy}–{t:dd'/'MM'/'yyyy}: {rows.Count} nhà cung cấp");
            await tx.CommitAsync();
            return Results.Ok(new { saved = rows.Count });
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPut("/supplier-evaluations/{id:long}", async (HttpContext ctx, Db db, long id, SupplierEvalNoteInput i) =>
        {
            var note = string.IsNullOrWhiteSpace(i.Note) ? null : i.Note.Trim();
            if (note?.Length > 500) throw new ErpException("Ghi chú tối đa 500 ký tự.");
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("update supplier_evaluations set note = @note where id = @id and company_id = @companyId",
                new { note, id, companyId = ctx.CompanyId() });
            return n == 0 ? throw new ErpException("Không tìm thấy kết quả đánh giá.", 404) : Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);

        g.MapDelete("/supplier-evaluations/{id:long}", async (HttpContext ctx, Db db, long id) =>
        {
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("delete from supplier_evaluations where id = @id and company_id = @companyId", new { id, companyId = ctx.CompanyId() });
            return n == 0 ? throw new ErpException("Không tìm thấy kết quả đánh giá.", 404) : Results.Ok();
        }).RequirePerm(Perm.VoucherEdit);
    }
}
