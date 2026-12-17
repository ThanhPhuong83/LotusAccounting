using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record QcLevelDecisionInput(int PlanId, int ItemId, int? PartnerId, string? Kind, string? Reason);

/// <summary>
/// Kiểm theo lô lấy mẫu (281, TCVN 7790-1 / ISO 2859-1): mỗi dòng kiểm (kế hoạch, mặt hàng, nhà cung cấp) có mức độ kiểm tính lại từ các lô đã kết luận và quyết định
/// của người có thẩm quyền; khi lập phiếu kiểm áp phương án lấy mẫu theo cỡ lô và mức độ kiểm lúc đó.
/// </summary>
public static class QcSampling
{
    private sealed record PlanRow(decimal? Aql, string? Level, bool Switching);

    /// <summary>Mức độ kiểm của một dòng kiểm.</summary>
    public static async Task<AqlState> StateAsync(IDbConnection conn, IDbTransaction? tx, int planId, int itemId, int? partnerId)
    {
        var level = await conn.ExecuteScalarAsync<string?>("select inspection_level from qc_plans where id = @planId", new { planId }, tx) ?? "II";
        var lots = await conn.QueryAsync<(DateTime At, long Lot, decimal Aql, int Ac, int Defectives)>("""
            select decided_at, ceil(quantity)::bigint, aql, ac, defectives from qc_inspections
            where plan_id = @planId and item_id = @itemId and partner_id is not distinct from @partnerId and status = 'done' and aql is not null and ac is not null and defectives is not null and not full_inspection
            union all
            select decided_at, ceil(quantity)::bigint, aql, ac, defectives from qc_checks
            where plan_id = @planId and item_id = @itemId and @partnerId::int is null and recheck_of_id is null and status = 'done' and aql is not null and ac is not null and defectives is not null and not full_inspection
            """, new { planId, itemId, partnerId }, tx);
        var events = lots.Select(l =>
        {
            bool? tighter = Aql.Tighter(l.Aql) is decimal t ? Aql.Plan(l.Lot, level, t, "normal") is { Full: false } tp ? l.Defectives <= tp.Ac : null : null;
            return new AqlEvent(l.At, Accepted: l.Defectives <= l.Ac, AcceptedTighter: tighter, Ac: l.Ac);
        }).ToList();
        events.AddRange((await conn.QueryAsync<(DateTime At, string Kind)>(
            "select at, kind from qc_level_events where plan_id = @planId and item_id = @itemId and partner_id is not distinct from @partnerId", new { planId, itemId, partnerId }, tx))
            .Select(e => new AqlEvent(e.At, Decision: e.Kind)));
        return Aql.Replay(events);
    }

    /// <summary>Áp phương án lấy mẫu vào phiếu kiểm (qc_inspections hoặc qc_checks) theo kế hoạch đã gắn; kế hoạch không khai AQL thì xoá phương án.</summary>
    public static async Task ApplyAsync(IDbConnection conn, IDbTransaction tx, string table, int id)
    {
        if (table is not ("qc_inspections" or "qc_checks")) throw new ArgumentException("Bảng không hợp lệ.", nameof(table));
        var row = await conn.QuerySingleAsync<(int? Plan, int Item, int? Partner, decimal Qty, string Status)>(table == "qc_inspections"
            ? "select plan_id, item_id, partner_id, quantity, status from qc_inspections where id = @id"
            : "select plan_id, item_id, null::int, quantity, status from qc_checks where id = @id", new { id }, tx);
        if (row.Status != "pending") return;
        var p = row.Plan is int pid ? await conn.QuerySingleAsync<PlanRow>("select aql as \"Aql\", inspection_level as \"Level\", switching as \"Switching\" from qc_plans where id = @pid", new { pid }, tx) : null;
        if (p?.Aql is not decimal aql || p.Level is null)
        {
            await conn.ExecuteAsync($"update {table} set aql = null, sample_letter = null, severity = null, ac = null, re = null, full_inspection = false where id = @id", new { id }, tx);
            return;
        }
        var severity = p.Switching ? (await StateAsync(conn, tx, row.Plan!.Value, row.Item, row.Partner)).Severity : "normal";
        var lot = (long)Math.Ceiling(row.Qty);
        var plan = Aql.Plan(lot, p.Level, aql, severity);
        await conn.ExecuteAsync($"""
            update {table} set aql = @aql, sample_letter = @letter, severity = @severity, ac = @Ac, re = @Re, full_inspection = @Full,
                sample_qty = @n where id = @id
            """, new { aql, letter = plan.Letter.ToString(), severity, plan.Ac, plan.Re, plan.Full, n = (decimal)plan.SampleSize, id }, tx);
    }

    /// <summary>Kiểm trước khi kết luận: phương án lấy mẫu phải có số không phù hợp; dòng kiểm đang ngừng thì không chấp nhận hàng.</summary>
    public static async Task EnsureDecisionAsync(IDbConnection conn, IDbTransaction tx, string table, int id, decimal accepted)
    {
        var r = await conn.QuerySingleAsync<(int? Plan, int Item, int? Partner, int? Ac, int? Defectives, bool Full, decimal? Sample, bool Recheck)>(table == "qc_inspections"
            ? "select plan_id, item_id, partner_id, ac, defectives, full_inspection, sample_qty, false from qc_inspections where id = @id"
            : "select plan_id, item_id, null::int, ac, defectives, full_inspection, sample_qty, recheck_of_id is not null from qc_checks where id = @id", new { id }, tx);
        if (r.Ac is null || r.Full || r.Recheck) return;
        if (r.Defectives is null) throw new ErpException("Kiểm theo lô lấy mẫu: ghi số đơn vị không phù hợp trong mẫu trước khi kết luận.");
        if (accepted > 0 && r.Plan is int pid && (await StateAsync(conn, tx, pid, r.Item, r.Partner)).Discontinued)
            throw new ErpException("Dòng kiểm này đang ngừng kiểm theo lô (cộng dồn 5 lô không đạt khi kiểm ngặt): không chấp nhận hàng cho đến khi người có thẩm quyền cho kiểm lại.", 409);
    }

    public static void Map(RouteGroupBuilder g)
    {
        // Các dòng kiểm có kế hoạch theo AQL và mức độ kiểm hiện tại.
        g.MapGet("/levels", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var c = ctx.CompanyId();
            var streams = (await conn.QueryAsync<(int Plan, string PlanCode, decimal Aql, string Level, bool Switching, int Item, string ItemCode, string ItemName, int? Partner, string? PartnerCode, string? PartnerName, int Lots)>("""
                select s.plan_id, p.code, p.aql, p.inspection_level, p.switching, s.item_id, i.code, i.name, s.partner_id, pa.code, pa.name, count(*)::int
                from (select plan_id, item_id, partner_id from qc_inspections where company_id = @c and plan_id is not null and aql is not null
                      union all select plan_id, item_id, null::int from qc_checks where company_id = @c and plan_id is not null and aql is not null) s
                join qc_plans p on p.id = s.plan_id join items i on i.id = s.item_id left join partners pa on pa.id = s.partner_id
                group by s.plan_id, p.code, p.aql, p.inspection_level, p.switching, s.item_id, i.code, i.name, s.partner_id, pa.code, pa.name order by p.code, i.code, pa.code
                """, new { c })).ToList();
            var rows = new List<object>();
            foreach (var s in streams)
            {
                var st = s.Switching ? await StateAsync(conn, null, s.Plan, s.Item, s.Partner) : new AqlState("normal", 0, false, false, 0, 0, []);
                rows.Add(new
                {
                    plan_id = s.Plan, plan_code = s.PlanCode, aql = s.Aql, inspection_level = s.Level, switching = s.Switching, item_id = s.Item, item_code = s.ItemCode, item_name = s.ItemName,
                    partner_id = s.Partner, partner_code = s.PartnerCode, partner_name = s.PartnerName, lots = s.Lots, severity = st.Severity, switching_score = st.SwitchingScore,
                    eligible_reduced = st.EligibleReduced, discontinued = st.Discontinued, tightened_accepted = st.TightenedAccepted, tightened_rejected = st.TightenedRejected,
                    recent_normal = st.RecentNormal,
                });
            }
            return Results.Ok(rows);
        }).RequirePerm(Perm.VoucherView);

        // Quyết định của người có thẩm quyền: cho kiểm giảm (đủ điểm chuyển đổi), về kiểm thường, cho kiểm lại sau khi ngừng (bắt đầu bằng kiểm ngặt).
        g.MapPost("/levels/decision", async (HttpContext ctx, Db db, QcLevelDecisionInput i) =>
        {
            var c = ctx.CompanyId();
            if (i.Kind is not ("reduced" or "normal" or "resume")) throw new ErpException("Quyết định: reduced (cho kiểm giảm), normal (về kiểm thường) hoặc resume (cho kiểm lại).");
            var reason = (i.Reason ?? "").Trim();
            if (reason.Length < 3) throw new ErpException("Ghi căn cứ quyết định (sản xuất ổn định, nhà cung cấp đã khắc phục…).");
            await using var conn = await db.OpenAsync();
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from qc_plans where id = @PlanId and company_id = @c and aql is not null and switching)", new { i.PlanId, c }))
                throw new ErpException("Kế hoạch không kiểm theo lô lấy mẫu có chuyển đổi mức độ.", 404);
            var st = await StateAsync(conn, null, i.PlanId, i.ItemId, i.PartnerId);
            switch (i.Kind)
            {
                case "reduced" when !st.EligibleReduced: throw new ErpException($"Chưa đủ điều kiện kiểm giảm: đang kiểm {st.Severity}, điểm chuyển đổi {st.SwitchingScore} (cần đang kiểm thường và từ 30 điểm).");
                case "resume" when !st.Discontinued: throw new ErpException("Dòng kiểm không ở trạng thái ngừng kiểm.");
                case "normal" when st.Discontinued || st.Severity == "normal": throw new ErpException(st.Discontinued ? "Đang ngừng kiểm: cho kiểm lại trước." : "Đang kiểm thường.");
            }
            await conn.ExecuteAsync("insert into qc_level_events(company_id, plan_id, item_id, partner_id, kind, reason, user_id) values (@c, @PlanId, @ItemId, @PartnerId, @Kind, @reason, @u)",
                new { c, i.PlanId, i.ItemId, i.PartnerId, i.Kind, reason, u = ctx.UserId() });
            await Audit.WriteAsync(conn, null, c, ctx.UserId(), "decide", "qc_level", i.PlanId, $"Mức độ kiểm: {i.Kind} — {reason}");
            return Results.Ok();
        }).RequirePerm(Perm.QcApprove);
    }
}
