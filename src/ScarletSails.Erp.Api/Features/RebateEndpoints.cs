using System.Data;
using System.Globalization;
using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record RebateTierInput(decimal Threshold, decimal Value);
public sealed record RebateScopeInput(int? ItemId, int? ItemGroupId);
public sealed record RebateAgreementInput(string? Code, string? Name, string? Side, int PartnerId, int? ContractId, DateTime ValidFrom, DateTime ValidTo,
    string? SettlePeriod, string? Basis, bool DeductReturns, string? TierMethod, string? ValueType, string? Note, List<RebateTierInput>? Tiers,
    List<RebateScopeInput>? Scope);
public sealed record RebateCopyInput(List<int>? PartnerIds);
/// <param name="Method">adjust = hoá đơn điều chỉnh kèm bảng kê; next_invoice = trừ trên hoá đơn bán của lần mua cuối / kỳ sau (bên bán) hoặc hoá đơn
/// kỳ sau của nhà cung cấp (bên mua); none = chốt kỳ không có chiết khấu (chưa đạt bậc).</param>
/// <param name="InvoiceVoucherId">Bên bán, cách next_invoice: hoá đơn bán được trừ chiết khấu.</param>
/// <param name="InvoiceSeries">Bên mua: ký hiệu / số / ngày hoá đơn của nhà cung cấp thể hiện khoản chiết khấu.</param>
public sealed record RebateSettleInput(DateTime PeriodFrom, string? Method, DateTime? SettleDate, long? InvoiceVoucherId, string? InvoiceSeries,
    string? InvoiceNo, DateTime? InvoiceDate, string? Note);

/// <summary>
/// Chiết khấu thương mại theo doanh số (157): thoả thuận bậc thang với khách hàng (bên bán) / nhà cung cấp (bên mua), kỳ quyết toán, căn cứ doanh số hoặc
/// số lượng (đã trừ hàng trả lại / giảm giá trong kỳ nếu thoả thuận quy định), duyệt, quyết toán thành chứng từ giảm giá kèm bảng kê từng dòng hoá đơn,
/// huỷ quyết toán, tiến độ đạt bậc, trích trước hằng tháng (bước cuối kỳ "rebate-accrual").
/// Căn cứ pháp lý: Điều 19 NĐ 123/2020/NĐ-CP sửa đổi bởi NĐ 70/2025/NĐ-CP — chiết khấu theo số lượng, doanh số điều chỉnh trên hoá đơn của lần mua cuối
/// cùng / kỳ tiếp sau (không vượt giá trị hàng hoá, dịch vụ ghi trên hoá đơn đó) hoặc lập hoá đơn điều chỉnh kèm bảng kê các số hoá đơn, số tiền, tiền
/// thuế điều chỉnh.
/// </summary>
public static class RebateEndpoints
{
    internal sealed record AgreementRow(int Id, string Code, string Name, string Side, int PartnerId, string PartnerCode, string PartnerName, int? ContractId,
        string? ContractCode, DateTime ValidFrom, DateTime ValidTo, string SettlePeriod, string Basis, bool DeductReturns, string TierMethod, string ValueType,
        string Status, string? Note, string? CreatedBy, DateTime CreatedAt, string? ApprovedBy, DateTime? ApprovedAt);

    internal sealed record Agreement(AgreementRow Row, List<RebateTier> Tiers, List<ScopeRow> Scope)
    {
        public RebateTerms Terms => new(Row.Basis, Row.TierMethod, Row.ValueType, Tiers);
        public bool Sale => Row.Side == "sale";
    }

    internal sealed record ScopeRow(int? ItemId, int? ItemGroupId, string Code, string Name, string? ItemType);

    /// <param name="RetQtyIn">Số lượng / giá trị trả lại, giảm giá liên kết dòng này phát sinh trong kỳ (trừ khỏi trọng số chia chiết khấu).</param>
    /// <param name="RetAmtAll">Giá trị trả lại, giảm giá liên kết dòng này mọi lúc — tính giá trị còn lại (trần chiết khấu).</param>
    /// <param name="PriorRebate">Chiết khấu đã quyết toán trên dòng này ở thoả thuận / kỳ khác.</param>
    internal sealed record BasisLine(long LineId, long VoucherId, string VoucherNo, DateTime VoucherDate, string? InvoiceSeries, string? InvoiceNo,
        DateTime? InvoiceDate, string Currency, int ItemId, string ItemCode, string ItemName, decimal? VatRate, int? JobId, decimal Quantity, decimal Net,
        decimal RetQtyIn, decimal RetAmtIn, decimal RetQtyAll, decimal RetAmtAll, decimal PriorRebate)
    {
        public decimal Remaining => Math.Max(0, Net - RetAmtAll - PriorRebate);
    }

    /// <param name="Gross">Doanh số / số lượng của hoá đơn trong kỳ; Deduct = trả lại, giảm giá phát sinh trong kỳ (0 khi thoả thuận không trừ).</param>
    internal sealed record Basis(decimal Gross, decimal GrossQty, decimal Deduct, decimal DeductQty, List<BasisLine> Lines)
    {
        public decimal Amount => Gross - Deduct;
        public decimal Qty => GrossQty - DeductQty;
    }

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static string D(DateTime d) => d.ToString("dd'/'MM'/'yyyy", Inv);
    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    // ------------------------------------------------------------------ đọc

    private const string AgreementSql = """
        select a.id as "Id", a.code as "Code", a.name as "Name", a.side as "Side", a.partner_id as "PartnerId", p.code as "PartnerCode", p.name as "PartnerName",
               a.contract_id as "ContractId", c.code as "ContractCode", a.valid_from::timestamp as "ValidFrom", a.valid_to::timestamp as "ValidTo",
               a.settle_period as "SettlePeriod", a.basis as "Basis", a.deduct_returns as "DeductReturns", a.tier_method as "TierMethod",
               a.value_type as "ValueType", a.status as "Status", a.note as "Note", cu.full_name as "CreatedBy", a.created_at as "CreatedAt",
               au.full_name as "ApprovedBy", a.approved_at as "ApprovedAt"
        from rebate_agreements a join partners p on p.id = a.partner_id left join contracts c on c.id = a.contract_id
        left join users cu on cu.id = a.created_by left join users au on au.id = a.approved_by
        """;

    internal static async Task<Agreement> LoadAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int id, bool forUpdate = false)
    {
        if (forUpdate)
            await conn.ExecuteAsync("select 1 from rebate_agreements where id = @id and company_id = @companyId for update", new { id, companyId }, tx);
        var row = await conn.QuerySingleOrDefaultAsync<AgreementRow>(AgreementSql + " where a.id = @id and a.company_id = @companyId", new { id, companyId }, tx)
            ?? throw new ErpException("Không tìm thấy thoả thuận chiết khấu.", 404);
        var tiers = (await conn.QueryAsync<RebateTier>(
            "select threshold as \"Threshold\", value as \"Value\" from rebate_tiers where agreement_id = @id order by threshold", new { id }, tx)).ToList();
        var scope = (await conn.QueryAsync<ScopeRow>("""
            select s.item_id as "ItemId", s.item_group_id as "ItemGroupId", coalesce(i.code, g.code) as "Code", coalesce(i.name, g.name) as "Name", i.item_type as "ItemType"
            from rebate_agreement_items s left join items i on i.id = s.item_id left join item_groups g on g.id = s.item_group_id
            where s.agreement_id = @id order by s.id
            """, new { id }, tx)).ToList();
        return new Agreement(row, tiers, scope);
    }

    /// <summary>
    /// Căn cứ của kỳ [from, to]: dòng hoá đơn bán (HD) / mua (MH, chỉ hàng tồn kho) đã ghi sổ của đối tượng, trong phạm vi hàng, không gồm chứng từ do quyết
    /// toán chiết khấu lập. Ngày xét: bên bán ngày chứng từ (ngày hoá đơn); bên mua ngày hoá đơn của nhà cung cấp (trống = ngày chứng từ).
    /// Trừ trong kỳ (khi thoả thuận quy định): bên bán hàng bán bị trả lại + giảm giá hàng bán; bên mua hàng mua trả lại + giảm giá hàng mua.
    /// </summary>
    internal static async Task<Basis> BasisAsync(IDbConnection conn, IDbTransaction? tx, int companyId, Agreement a, DateTime from, DateTime to,
        int? exceptSettlement = null)
    {
        var sale = a.Sale;
        var dateExpr = sale ? "v.voucher_date" : "coalesce(v.invoice_date, v.voucher_date)";
        var stockOnly = sale ? "" : "and i.item_type <> 'service'";
        const string Scope = """
            and (not exists(select 1 from rebate_agreement_items s where s.agreement_id = @aid)
                 or exists(select 1 from rebate_agreement_items s where s.agreement_id = @aid and (s.item_id = t.item_id or s.item_group_id = i.group_id)))
            """;
        var prm = new { companyId, aid = a.Row.Id, pid = a.Row.PartnerId, from, to, inv = sale ? "HD" : "MH", ret = sale ? "TL" : "TM", ex = exceptSettlement ?? 0 };
        var lines = (await conn.QueryAsync<BasisLine>($"""
            select t.id as "LineId", v.id as "VoucherId", v.voucher_no as "VoucherNo", v.voucher_date::timestamp as "VoucherDate",
                   v.invoice_series as "InvoiceSeries", v.invoice_no as "InvoiceNo", v.invoice_date::timestamp as "InvoiceDate", v.currency as "Currency",
                   t.item_id as "ItemId", i.code as "ItemCode", i.name as "ItemName", t.vat_rate as "VatRate", t.job_id as "JobId", t.quantity as "Quantity",
                   t.net_vnd as "Net", r.qin as "RetQtyIn", r.ain as "RetAmtIn", r.qall as "RetQtyAll", r.aall as "RetAmtAll",
                   coalesce((select sum(l.rebate_amount) from rebate_settlement_lines l where l.trade_line_id = t.id and l.settlement_id <> @ex), 0) as "PriorRebate"
            from vouchers v join trade_lines t on t.voucher_id = v.id join items i on i.id = t.item_id
            left join lateral (
                select coalesce(sum(x.quantity) filter (where xv.voucher_type = @ret and xv.voucher_date between @from::date and @to::date), 0) as qin,
                       coalesce(sum(case when xv.voucher_type = @ret then x.net_vnd else -x.extra_cost end)
                                filter (where xv.voucher_date between @from::date and @to::date), 0) as ain,
                       coalesce(sum(x.quantity) filter (where xv.voucher_type = @ret), 0) as qall,
                       coalesce(sum(case when xv.voucher_type = @ret then x.net_vnd else -x.extra_cost end), 0) as aall
                from trade_lines x join vouchers xv on xv.id = x.voucher_id
                where x.source_line_id = t.id and xv.status = 'posted' and xv.rebate_settlement_id is null
                  and (xv.voucher_type = @ret or (xv.voucher_type = 'CP' and xv.price_only))
            ) r on true
            where v.company_id = @companyId and v.voucher_type = @inv and v.status = 'posted' and v.partner_id = @pid and v.rebate_settlement_id is null
              and {dateExpr} between @from::date and @to::date and t.quantity > 0 {stockOnly}
              {Scope}
            order by {dateExpr}, v.voucher_no, t.line_no
            """, prm, tx)).ToList();
        decimal ded = 0, dedQty = 0;
        if (a.Row.DeductReturns)
        {
            // Mọi trả lại / giảm giá của đối tượng phát sinh trong kỳ (cả của hoá đơn kỳ trước, cả chứng từ không liên kết dòng hoá đơn).
            var r = await conn.QuerySingleAsync<(decimal Amt, decimal Qty)>($"""
                select coalesce(sum(case when v.voucher_type = 'CP' then -t.extra_cost else t.net_vnd end), 0),
                       coalesce(sum(t.quantity) filter (where v.voucher_type = @ret and not v.price_only), 0)
                from vouchers v join trade_lines t on t.voucher_id = v.id join items i on i.id = t.item_id
                where v.company_id = @companyId and v.status = 'posted' and v.partner_id = @pid and v.rebate_settlement_id is null
                  and (v.voucher_type = @ret {(sale ? "" : "or (v.voucher_type = 'CP' and v.price_only)")})
                  and {dateExpr} between @from::date and @to::date {stockOnly}
                  {Scope}
                """, prm, tx);
            (ded, dedQty) = r;
        }
        return new Basis(lines.Sum(l => l.Net), lines.Sum(l => l.Quantity), ded, dedQty, lines);
    }

    /// <summary>Dòng chia chiết khấu: trọng số theo số lượng (mức tiền / đơn vị) hoặc doanh số còn lại sau trả lại trong kỳ.</summary>
    private static List<RebateLine> Weighted(Agreement a, Basis b)
        => b.Lines.Select(l => new RebateLine(l.LineId, l.ItemId, l.VatRate, l.Remaining,
            Math.Max(0, a.Row.ValueType == "per_unit"
                ? l.Quantity - (a.Row.DeductReturns ? l.RetQtyIn : 0)
                : l.Net - (a.Row.DeductReturns ? l.RetAmtIn : 0)), l.JobId)).ToList();

    private static (DateTime From, DateTime To) FindPeriod(Agreement a, DateTime periodFrom)
    {
        var periods = Rebate.Periods(a.Row.ValidFrom, a.Row.ValidTo, a.Row.SettlePeriod);
        var p = periods.FirstOrDefault(x => x.From == periodFrom.Date);
        if (p.From == default) throw new ErpException("Kỳ quyết toán không thuộc thời hạn thoả thuận.");
        return p;
    }

    // ------------------------------------------------------------------ trích trước (bước cuối kỳ)

    internal sealed record AccrualRow(int AgreementId, string Code, string Name, int PartnerId, DateTime PeriodFrom, DateTime PeriodTo, decimal Estimate,
        decimal Prior, decimal Delta);

    /// <summary>
    /// Trích trước tháng y/m (bên bán): mỗi thoả thuận đang hiệu lực / đã đóng × kỳ quyết toán đã bắt đầu, chưa quyết toán — ước tính = chiết khấu theo căn
    /// cứ từ đầu kỳ đến cuối tháng (hoặc cuối kỳ) với bậc đang đạt; số trích tháng này = ước tính − đã trích các tháng trước (âm = ghi giảm).
    /// </summary>
    internal static async Task<List<AccrualRow>> AccrualAsync(IDbConnection conn, IDbTransaction tx, int companyId, int y, int m, long[] exclude)
    {
        var monthEnd = new DateTime(y, m, 1).AddMonths(1).AddDays(-1);
        var ids = (await conn.QueryAsync<int>("""
            select id from rebate_agreements where company_id = @companyId and side = 'sale' and status in ('active', 'closed') and valid_from <= @monthEnd::date
            order by code
            """, new { companyId, monthEnd }, tx)).ToList();
        var res = new List<AccrualRow>();
        foreach (var id in ids)
        {
            var a = await LoadAsync(conn, tx, companyId, id);
            var settled = (await conn.QueryAsync<DateTime>("select period_from::timestamp from rebate_settlements where agreement_id = @id", new { id }, tx)).ToHashSet();
            var prior = (await conn.QueryAsync<(DateTime From, decimal Amount)>("""
                select period_from::timestamp, sum(amount) from rebate_accrual_lines
                where agreement_id = @id and year * 12 + month < @ym and voucher_id <> all(@exclude) group by period_from
                """, new { id, ym = y * 12 + m, exclude }, tx)).ToDictionary(x => x.From, x => x.Amount);
            foreach (var (from, to) in Rebate.Periods(a.Row.ValidFrom, a.Row.ValidTo, a.Row.SettlePeriod))
            {
                if (from > monthEnd || settled.Contains(from)) continue;
                var b = await BasisAsync(conn, tx, companyId, a, from, to < monthEnd ? to : monthEnd);
                var est = Rebate.Compute(a.Terms, b.Amount, b.Qty).Rebate;
                var before = prior.GetValueOrDefault(from);
                if (est != 0 || before != 0) res.Add(new AccrualRow(id, a.Row.Code, a.Row.Name, a.Row.PartnerId, from, to, est, before, est - before));
            }
        }
        return res;
    }

    /// <summary>Lần chạy trích trước có dòng của kỳ đã quyết toán (đã hoàn nhập) — không chạy lại / huỷ được.</summary>
    internal static async Task EnsureAccrualRemovable(IDbConnection conn, IDbTransaction tx, long voucherId)
    {
        var s = await conn.QueryFirstOrDefaultAsync<string?>("""
            select a.code || ' kỳ ' || to_char(l.period_from, 'DD/MM/YYYY') from rebate_accrual_lines l join rebate_agreements a on a.id = l.agreement_id
            where l.voucher_id = @voucherId and exists(select 1 from rebate_settlements s where s.agreement_id = l.agreement_id and s.period_from = l.period_from)
            limit 1
            """, new { voucherId }, tx);
        if (s is not null)
            throw new ErpException($"Lần trích trước này có khoản của {s} đã quyết toán (đã hoàn nhập) — huỷ quyết toán đó trước rồi mới chạy lại / huỷ trích trước.", 409);
    }

    // ------------------------------------------------------------------ lưu thoả thuận

    private static async Task<int> SaveAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int? id, RebateAgreementInput i)
    {
        var code = Clean(i.Code) ?? throw new ErpException("Chưa nhập số thoả thuận.");
        if (code.Length > 30) throw new ErpException("Số thoả thuận tối đa 30 ký tự.");
        var name = Clean(i.Name) ?? throw new ErpException("Chưa nhập tên thoả thuận.");
        if (name.Length > 200) throw new ErpException("Tên thoả thuận tối đa 200 ký tự.");
        var note = Clean(i.Note);
        if (note?.Length > 1000) throw new ErpException("Ghi chú tối đa 1000 ký tự.");
        var side = Clean(i.Side) ?? "";
        if (side is not ("sale" or "purchase")) throw new ErpException("Thoả thuận phải là bên bán (khách hàng) hoặc bên mua (nhà cung cấp).");
        var from = i.ValidFrom.Date;
        var to = i.ValidTo.Date;
        if (to < from) throw new ErpException("Ngày hết hiệu lực phải sau ngày bắt đầu.");
        if (to > from.AddYears(10)) throw new ErpException("Thời hạn thoả thuận tối đa 10 năm.");
        var settle = Clean(i.SettlePeriod) ?? "";
        Rebate.Periods(from, to, settle);
        var tiers = Rebate.Validate(new RebateTerms(Clean(i.Basis) ?? "", Clean(i.TierMethod) ?? "", Clean(i.ValueType) ?? "",
            (i.Tiers ?? []).Select(t => new RebateTier(t.Threshold, t.Value)).ToList()));
        foreach (var t in tiers)
            if (decimal.Round(t.Value, 4) != t.Value) throw new ErpException("Mức chiết khấu tối đa 4 số lẻ.");
        var partner = await conn.QuerySingleOrDefaultAsync<(string Code, bool Customer, bool Supplier)?>(
            "select code, is_customer, is_supplier from partners where id = @pid and company_id = @companyId", new { pid = i.PartnerId, companyId }, tx)
            ?? throw new ErpException("Đối tượng không thuộc đơn vị đang làm việc.");
        if (side == "sale" && !partner.Customer) throw new ErpException($"{partner.Code} chưa được đánh dấu là khách hàng.");
        if (side == "purchase" && !partner.Supplier) throw new ErpException($"{partner.Code} chưa được đánh dấu là nhà cung cấp.");
        if (i.ContractId is int cid)
        {
            var c = await conn.QuerySingleOrDefaultAsync<(string Kind, int PartnerId)?>(
                "select kind, partner_id from contracts where id = @cid and company_id = @companyId", new { cid, companyId }, tx)
                ?? throw new ErpException("Hợp đồng không thuộc đơn vị đang làm việc.");
            if (c.Kind != side || c.PartnerId != i.PartnerId) throw new ErpException("Hợp đồng phải là hợp đồng " + (side == "sale" ? "bán" : "mua") + " của chính đối tượng.");
        }
        var scope = (i.Scope ?? []).ToList();
        if (scope.Count > 500) throw new ErpException("Phạm vi hàng tối đa 500 dòng.");
        if (scope.Any(s => (s.ItemId is null) == (s.ItemGroupId is null))) throw new ErpException("Mỗi dòng phạm vi chọn một mặt hàng hoặc một nhóm hàng.");
        var itemIds = scope.Select(s => s.ItemId).OfType<int>().ToArray();
        var groupIds = scope.Select(s => s.ItemGroupId).OfType<int>().ToArray();
        if (itemIds.Distinct().Count() != itemIds.Length || groupIds.Distinct().Count() != groupIds.Length) throw new ErpException("Phạm vi hàng có dòng trùng.");
        var items = (await conn.QueryAsync<(int Id, string Code, string Type)>(
            "select id, code, item_type from items where company_id = @companyId and id = any(@itemIds)", new { companyId, itemIds }, tx)).ToList();
        if (items.Count != itemIds.Length) throw new ErpException("Có mặt hàng trong phạm vi không thuộc đơn vị đang làm việc.");
        if (side == "purchase" && items.FirstOrDefault(x => x.Type == "service") is { Code: not null } svc)
            throw new ErpException($"{svc.Code} là dịch vụ — chiết khấu bên mua quyết toán thành giảm giá hàng mua (giảm giá trị kho), chỉ tính hàng tồn kho.");
        if (await conn.ExecuteScalarAsync<int>("select count(*) from item_groups where company_id = @companyId and id = any(@groupIds)", new { companyId, groupIds }, tx)
            != groupIds.Length)
            throw new ErpException("Có nhóm hàng trong phạm vi không thuộc đơn vị đang làm việc.");
        if (await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from rebate_agreements where company_id = @companyId and code = @code and id <> coalesce(@id, 0))", new { companyId, code, id }, tx))
            throw new ErpException($"Số thoả thuận {code} đã có.");

        var prm = new
        {
            companyId, code, name, side, pid = i.PartnerId, cid = i.ContractId, from, to, settle, basis = i.Basis!.Trim(), ded = i.DeductReturns,
            tm = i.TierMethod!.Trim(), vt = i.ValueType!.Trim(), note, u = userId, id,
        };
        int aid;
        if (id is int existing)
        {
            var status = await conn.ExecuteScalarAsync<string?>(
                "select status from rebate_agreements where id = @existing and company_id = @companyId for update", new { existing, companyId }, tx)
                ?? throw new ErpException("Không tìm thấy thoả thuận chiết khấu.", 404);
            if (status != "draft") throw new ErpException("Chỉ sửa thoả thuận đang nháp — thoả thuận đã duyệt hãy bỏ duyệt (khi chưa quyết toán, chưa trích trước) rồi sửa.", 409);
            await conn.ExecuteAsync("""
                update rebate_agreements set code = @code, name = @name, side = @side, partner_id = @pid, contract_id = @cid, valid_from = @from, valid_to = @to,
                    settle_period = @settle, basis = @basis, deduct_returns = @ded, tier_method = @tm, value_type = @vt, note = @note,
                    updated_by = @u, updated_at = now()
                where id = @id
                """, prm, tx);
            aid = existing;
            await conn.ExecuteAsync("delete from rebate_tiers where agreement_id = @aid; delete from rebate_agreement_items where agreement_id = @aid", new { aid }, tx);
        }
        else
            aid = await conn.ExecuteScalarAsync<int>("""
                insert into rebate_agreements(company_id, code, name, side, partner_id, contract_id, valid_from, valid_to, settle_period, basis, deduct_returns,
                    tier_method, value_type, note, created_by)
                values (@companyId, @code, @name, @side, @pid, @cid, @from, @to, @settle, @basis, @ded, @tm, @vt, @note, @u) returning id
                """, prm, tx);
        foreach (var t in tiers)
            await conn.ExecuteAsync("insert into rebate_tiers(agreement_id, threshold, value) values (@aid, @Threshold, @Value)", new { aid, t.Threshold, t.Value }, tx);
        foreach (var s in scope)
            await conn.ExecuteAsync("insert into rebate_agreement_items(agreement_id, item_id, item_group_id) values (@aid, @ItemId, @ItemGroupId)",
                new { aid, s.ItemId, s.ItemGroupId }, tx);
        return aid;
    }

    // ------------------------------------------------------------------ quyết toán

    private static async Task<object> SettleAsync(NpgsqlConnection conn, NpgsqlTransaction tx, TradeService trade, VoucherService vouchers, int companyId,
        int userId, int id, RebateSettleInput i)
    {
        var a = await LoadAsync(conn, tx, companyId, id, forUpdate: true);
        if (a.Row.Status is not ("active" or "closed")) throw new ErpException("Thoả thuận chưa được duyệt.", 409);
        var (from, to) = FindPeriod(a, i.PeriodFrom);
        if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from rebate_settlements where agreement_id = @id and period_from = @from::date)", new { id, from }, tx))
            throw new ErpException($"Kỳ {D(from)} – {D(to)} đã quyết toán.", 409);
        var method = Clean(i.Method) ?? "";
        if (method is not ("adjust" or "next_invoice" or "none")) throw new ErpException("Cách quyết toán phải là hoá đơn điều chỉnh kèm bảng kê, trừ trên hoá đơn kỳ sau hoặc chốt kỳ không có chiết khấu.");
        var note = Clean(i.Note);
        if (note?.Length > 500) throw new ErpException("Ghi chú tối đa 500 ký tự.");
        var b = await BasisAsync(conn, tx, companyId, a, from, to);
        var r = Rebate.Compute(a.Terms, b.Amount, b.Qty);
        if (method == "none" && r.Rebate != 0)
            throw new ErpException($"Kỳ này đạt chiết khấu {FinancialReports.Fmt(r.Rebate)} đồng — chọn cách quyết toán (hoá đơn điều chỉnh hoặc trừ trên hoá đơn kỳ sau).");
        if (method != "none" && r.Rebate == 0) throw new ErpException("Kỳ này chưa đạt bậc chiết khấu nào — dùng \"chốt kỳ không có chiết khấu\".");
        var lastInvoice = b.Lines.Count == 0 ? (DateTime?)null : b.Lines.Max(l => l.VoucherDate);

        // Ngày quyết toán: cách trừ trên hoá đơn bán = ngày hoá đơn đó; còn lại do người dùng nhập — không trước hoá đơn cuối cùng của bảng kê.
        DateTime settleDate;
        long? invoiceId = null;
        string? hdNo = null;
        if (method == "next_invoice" && a.Sale)
        {
            invoiceId = i.InvoiceVoucherId ?? throw new ErpException("Chọn hoá đơn bán được trừ chiết khấu.");
            var hd = await conn.QuerySingleOrDefaultAsync<(string No, string Type, string Status, int? PartnerId, DateTime Date, string Currency)?>("""
                select voucher_no, voucher_type, status, partner_id, voucher_date::timestamp, currency from vouchers where id = @invoiceId and company_id = @companyId for update
                """, new { invoiceId, companyId }, tx) ?? throw new ErpException("Không tìm thấy hoá đơn bán.", 404);
            if (hd.Type != "HD" || hd.Status != "posted" || hd.PartnerId != a.Row.PartnerId)
                throw new ErpException("Hoá đơn được trừ chiết khấu phải là hoá đơn bán đã ghi sổ của chính khách hàng.");
            if (hd.Currency != "VND") throw new ErpException("Hoá đơn được trừ chiết khấu phải lập bằng VND.");
            if (lastInvoice is DateTime li && hd.Date < li)
                throw new ErpException($"Hoá đơn {hd.No} ngày {D(hd.Date)} trước hoá đơn cuối cùng của bảng kê ({D(li)}) — chọn hoá đơn của lần mua cuối cùng hoặc kỳ sau.");
            if (await conn.ExecuteScalarAsync<string?>("""
                    select status from einvoices where (voucher_id = @invoiceId or id in (select einvoice_id from einvoice_vouchers where voucher_id = @invoiceId))
                      and status not in ('cancelled', 'replaced') limit 1
                    """, new { invoiceId }, tx) is { } st)
                throw new ErpException($"Hoá đơn {hd.No} đã có hoá đơn điện tử ({(st == "draft" || st == "error" ? "bản nháp — xoá bản nháp trước" : "đã phát hành")}) — dòng chiết khấu phải nằm trên hoá đơn điện tử lập sau.", 409);
            settleDate = hd.Date;
            hdNo = hd.No;
        }
        else
            settleDate = (i.SettleDate ?? throw new ErpException("Chưa nhập ngày quyết toán.")).Date;
        if (settleDate < from) throw new ErpException("Ngày quyết toán không được trước ngày bắt đầu kỳ.");
        if (lastInvoice is DateTime last && settleDate < last)
            throw new ErpException($"Ngày quyết toán trước hoá đơn cuối cùng của bảng kê ({D(last)}).");
        // Trích trước của kỳ được hoàn nhập vào ngày quyết toán — không trước tháng trích cuối cùng.
        var lastAccrual = await conn.ExecuteScalarAsync<DateTime?>("""
            select max(make_date(year, month, 1) + interval '1 month' - interval '1 day')::timestamp from rebate_accrual_lines
            where agreement_id = @id and period_from = @from::date
            """, new { id, from }, tx);
        if (lastAccrual is DateTime la && settleDate < la)
            throw new ErpException($"Kỳ này đã trích trước đến hết ngày {D(la)} — ngày quyết toán (hoàn nhập trích trước) không được trước ngày đó.");

        string? saleAccount = null;
        string? invSeries = null, invNo = null;
        DateTime? invDate = null;
        List<RebateShare> shares = [];
        if (method != "none")
        {
            var fx = b.Lines.Where(l => l.Currency != "VND").Select(l => l.VoucherNo).Distinct().ToList();
            if (fx.Count > 0)
                throw new ErpException($"Kỳ có hoá đơn ngoại tệ ({string.Join(", ", fx.Take(5))}) — quyết toán tự động chỉ lập bằng VND cho hoá đơn VND; " +
                                       "hãy quyết toán khoản này bằng chứng từ giảm giá lập tay.");
            if (a.Sale)
            {
                saleAccount = (await SystemExtraEndpoints.SettingsAsync(conn, companyId)).RebateSaleAccount
                    ?? throw new ErpException("Chưa chọn TK chiết khấu thương mại bên bán ở Tuỳ chọn đơn vị.");
            }
            else
            {
                invSeries = Clean(i.InvoiceSeries);
                invNo = Clean(i.InvoiceNo) ?? throw new ErpException("Nhập số hoá đơn của nhà cung cấp thể hiện khoản chiết khấu.");
                invDate = (i.InvoiceDate ?? throw new ErpException("Nhập ngày hoá đơn của nhà cung cấp thể hiện khoản chiết khấu.")).Date;
                if (invSeries?.Length > 20 || invNo.Length > 30) throw new ErpException("Ký hiệu hoá đơn tối đa 20, số hoá đơn tối đa 30 ký tự.");
            }
            shares = Rebate.Distribute(r.Rebate, Weighted(a, b), byItem: a.Sale);
            if (invoiceId is long hid)
            {
                // Không vượt giá trị hàng hoá, dịch vụ cùng thuế suất trên hoá đơn được trừ (trừ phần chiết khấu khác đã trừ trên hoá đơn đó).
                var room = (await conn.QueryAsync<(decimal? Rate, decimal Net)>("""
                    select t.vat_rate, sum(case when v.id = @hid then t.net_vnd else -t.net_vnd end)
                    from vouchers v join trade_lines t on t.voucher_id = v.id
                    where (v.id = @hid or (v.rebate_invoice_id = @hid and v.status = 'posted')) group by t.vat_rate
                    """, new { hid }, tx)).ToDictionary(x => x.Rate ?? -1, x => x.Net);
                foreach (var g in shares.GroupBy(s => s.VatRate))
                    if (g.Sum(s => s.Rebate) > room.GetValueOrDefault(g.Key ?? -1))
                        throw new ErpException($"Chiết khấu thuế suất {(g.Key is decimal k ? k.ToString("0.##", Inv) + "%" : "không chịu thuế")} ({FinancialReports.Fmt(g.Sum(s => s.Rebate))}) vượt giá trị " +
                                               $"hàng hoá, dịch vụ cùng thuế suất còn lại trên hoá đơn {hdNo} ({FinancialReports.Fmt(room.GetValueOrDefault(g.Key ?? -1))}).");
            }
        }

        var sid = await conn.ExecuteScalarAsync<int>("""
            insert into rebate_settlements(company_id, agreement_id, period_from, period_to, method, settle_date, basis_amount, basis_qty, tier_threshold,
                rebate_amount, vat_amount, invoice_voucher_id, note, created_by)
            values (@companyId, @id, @from, @to, @method, @settleDate, @amt, @qty, @tier, @rebate, @vat, @invoiceId, @note, @userId) returning id
            """, new { companyId, id, from, to, method, settleDate, amt = b.Amount, qty = b.Qty, tier = r.TierThreshold, rebate = r.Rebate,
                vat = shares.Sum(s => s.Vat), invoiceId, note, userId }, tx);
        var byLine = b.Lines.ToDictionary(l => l.LineId);
        foreach (var s in shares)
        {
            var l = byLine[s.LineId];
            await conn.ExecuteAsync("""
                insert into rebate_settlement_lines(settlement_id, voucher_id, trade_line_id, item_id, basis_amount, basis_qty, rebate_amount, vat_rate, vat_amount)
                values (@sid, @vid, @lid, @item, @amt, @qty, @rebate, @rate, @vat)
                """, new { sid, vid = l.VoucherId, lid = l.LineId, item = l.ItemId, amt = l.Net - (a.Row.DeductReturns ? l.RetAmtIn : 0),
                    qty = l.Quantity - (a.Row.DeductReturns ? l.RetQtyIn : 0), rebate = s.Rebate, rate = s.VatRate, vat = s.Vat }, tx);
        }

        var period = $"{D(from)} – {D(to)}";
        var desc = $"Chiết khấu thương mại theo doanh số {a.Row.Code} kỳ {period}";
        var created = new List<long>();
        if (shares.Count > 0 && a.Sale)
        {
            // Giảm giá hàng bán: mỗi mặt hàng × thuế suất × vụ việc một dòng (SL 1, đơn giá = số chiết khấu), ghi Nợ TK chiết khấu thương mại đã chọn.
            var names = b.Lines.GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.First().ItemName);
            var groups = shares.GroupBy(s => (s.ItemId, s.VatRate, s.JobId)).Select(g => (g.Key, Amount: g.Sum(s => s.Rebate))).ToList();
            foreach (var chunk in groups.Chunk(500))
            {
                var lines = chunk.Select(g => new TradeLineInput(g.Key.ItemId, null, null, $"Chiết khấu thương mại {names[g.Key.ItemId]} kỳ {period}", 1, g.Amount,
                    null, null, g.Key.VatRate, null, g.Key.JobId, null)).ToList();
                var vid = await trade.SaveInTxAsync(conn, tx, companyId, userId, new TradeInput("TL", null, settleDate, null, a.Row.PartnerId, null, null, null,
                    desc + (hdNo is null ? "" : $" — trừ trên hoá đơn {hdNo}"), null, null, null, null, null, null, null, false, lines,
                    ContractId: a.Row.ContractId, PriceOnly: true));
                created.Add(vid);
                await conn.ExecuteAsync("update vouchers set rebate_settlement_id = @sid, allowance_account = @saleAccount, rebate_invoice_id = @invoiceId where id = @vid",
                    new { sid, saleAccount, invoiceId, vid }, tx);
                await TradeService.RebuildInTxAsync(conn, tx, companyId, userId, vid, true);
            }
        }
        else if (shares.Count > 0)
        {
            // Giảm giá hàng mua: mỗi thuế suất một chứng từ, dòng = dòng hoá đơn mua của bảng kê (giảm giá trị kho phần còn tồn, giá vốn phần đã bán).
            foreach (var g in shares.GroupBy(s => s.VatRate))
                foreach (var chunk in g.Chunk(500))
                {
                    var lines = chunk.Select(s => new TradeLineInput(s.ItemId, null, null, null, 0, null, null, null, null, null, null, null, SourceLineId: s.LineId)).ToList();
                    var vid = await trade.SaveInTxAsync(conn, tx, companyId, userId, new TradeInput("CP", null, settleDate, null, a.Row.PartnerId, null, null, null,
                        desc, null, invSeries, invNo, invDate, null, null, null, false, lines, CostMethod: "value",
                        Costs: [new TradeCostInput(desc, null, null, chunk.Sum(s => s.Rebate), g.Key)], ContractId: a.Row.ContractId, PriceOnly: true));
                    created.Add(vid);
                    await conn.ExecuteAsync("update vouchers set rebate_settlement_id = @sid where id = @vid", new { sid, vid }, tx);
                    await TradeService.RebuildInTxAsync(conn, tx, companyId, userId, vid, true);
                }
        }

        // Hoàn nhập trích trước của kỳ (theo cặp TK đã trích).
        var accrued = (await conn.QueryAsync<(string Debit, string Credit, decimal Amount)>("""
            select debit_account, credit_account, sum(amount) from rebate_accrual_lines where agreement_id = @id and period_from = @from::date
            group by debit_account, credit_account having sum(amount) <> 0
            """, new { id, from }, tx)).ToList();
        long? reversalId = null;
        if (accrued.Count > 0)
        {
            var gen = accrued.Select(x => x.Amount > 0
                ? new GenLine(x.Credit, x.Debit, x.Amount, $"Hoàn nhập trích trước chiết khấu {a.Row.Code} kỳ {period}", PartnerId: a.Row.PartnerId)
                : new GenLine(x.Debit, x.Credit, -x.Amount, $"Hoàn nhập trích trước chiết khấu {a.Row.Code} kỳ {period}", PartnerId: a.Row.PartnerId)).ToList();
            reversalId = await vouchers.SaveInTxAsync(conn, tx, companyId, userId,
                PeriodEndService.SystemVoucher("HT", $"Hoàn nhập trích trước chiết khấu thương mại {a.Row.Code} kỳ {period}", settleDate, gen));
            await conn.ExecuteAsync("update rebate_settlements set accrual_reversed = @total, reversal_voucher_id = @reversalId where id = @sid",
                new { total = accrued.Sum(x => x.Amount), reversalId, sid }, tx);
        }
        await Audit.WriteAsync(conn, tx, companyId, userId, "settle", "rebate", id,
            $"{a.Row.Code} kỳ {period}: căn cứ {b.Amount:0} / {b.Qty:0.###}, chiết khấu {r.Rebate:0} ({method}), {created.Count} chứng từ" +
            (reversalId is null ? "" : $", hoàn nhập trích trước {accrued.Sum(x => x.Amount):0}"));
        return new { settlement_id = sid, rebate = r.Rebate, vat = shares.Sum(s => s.Vat), vouchers = created, reversal_voucher_id = reversalId };
    }

    private static async Task UnsettleAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int userId, int sid)
    {
        var s = await conn.QuerySingleOrDefaultAsync<(int AgreementId, string Code, DateTime From, DateTime To, long? InvoiceId, long? ReversalId)?>("""
            select s.agreement_id, a.code, s.period_from::timestamp, s.period_to::timestamp, s.invoice_voucher_id, s.reversal_voucher_id
            from rebate_settlements s join rebate_agreements a on a.id = s.agreement_id where s.id = @sid and s.company_id = @companyId for update of s
            """, new { sid, companyId }, tx) ?? throw new ErpException("Không tìm thấy lần quyết toán.", 404);
        if (s.InvoiceId is long hid && await conn.ExecuteScalarAsync<string?>("""
                select v.voucher_no from einvoices e join vouchers v on v.id = @hid
                where (e.voucher_id = @hid or e.id in (select einvoice_id from einvoice_vouchers where voucher_id = @hid)) and e.status not in ('cancelled', 'replaced')
                limit 1
                """, new { hid }, tx) is { } no)
            throw new ErpException($"Hoá đơn bán {no} đã lập hoá đơn điện tử có dòng chiết khấu — huỷ / xoá hoá đơn điện tử đó trước khi huỷ quyết toán.", 409);
        var docs = (await conn.QueryAsync<(long Id, DateTime PostingDate)>(
            "select id, posting_date::timestamp from vouchers where rebate_settlement_id = @sid", new { sid }, tx)).ToList();
        foreach (var (vid, date) in docs)
        {
            await VoucherService.EnsurePeriodOpen(conn, tx, companyId, date);
            await EInvoiceService.EnsureVoucherEditable(conn, tx, vid, forDelete: true);
            await TradeService.DeleteInTxAsync(conn, tx, companyId, vid);
        }
        if (s.ReversalId is long rid)
        {
            var date = await conn.ExecuteScalarAsync<DateTime>("select posting_date::timestamp from vouchers where id = @rid", new { rid }, tx);
            await VoucherService.EnsurePeriodOpen(conn, tx, companyId, date);
            await conn.ExecuteAsync("delete from vouchers where id = @rid and company_id = @companyId", new { rid, companyId }, tx);
        }
        await conn.ExecuteAsync("delete from rebate_settlements where id = @sid", new { sid }, tx);
        await Audit.WriteAsync(conn, tx, companyId, userId, "unsettle", "rebate", s.AgreementId, $"{s.Code} kỳ {D(s.From)} – {D(s.To)}: huỷ quyết toán, xoá {docs.Count} chứng từ");
    }

    // ------------------------------------------------------------------ xem trước / tiến độ

    private static object LineJson(BasisLine l, RebateShare? s, bool deduct) => new
    {
        line_id = l.LineId, voucher_id = l.VoucherId, voucher_no = l.VoucherNo, voucher_date = l.VoucherDate, invoice_series = l.InvoiceSeries,
        invoice_no = l.InvoiceNo, invoice_date = l.InvoiceDate, currency = l.Currency, item_code = l.ItemCode, item_name = l.ItemName, vat_rate = l.VatRate,
        quantity = l.Quantity, net = l.Net, returned_qty = deduct ? l.RetQtyIn : 0, returned_amount = deduct ? l.RetAmtIn : 0, remaining = l.Remaining,
        rebate = s?.Rebate ?? 0, vat = s?.Vat ?? 0,
    };

    private static async Task<object> PreviewAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, int id, DateTime periodFrom)
    {
        var a = await LoadAsync(conn, tx, companyId, id);
        var (from, to) = FindPeriod(a, periodFrom);
        var b = await BasisAsync(conn, tx, companyId, a, from, to);
        var r = Rebate.Compute(a.Terms, b.Amount, b.Qty);
        var warnings = new List<string>();
        if (to >= DateTime.Today) warnings.Add($"Kỳ chưa kết thúc (đến {D(to)}) — hoá đơn phát sinh sau khi quyết toán sẽ không được tính vào kỳ này.");
        var fx = b.Lines.Where(l => l.Currency != "VND").Select(l => l.VoucherNo).Distinct().ToList();
        if (fx.Count > 0) warnings.Add($"Có hoá đơn ngoại tệ ({string.Join(", ", fx.Take(5))}) — quyết toán tự động chỉ áp dụng hoá đơn VND.");
        List<RebateShare> shares = [];
        string? error = null;
        if (r.Rebate > 0)
            try { shares = Rebate.Distribute(r.Rebate, Weighted(a, b), byItem: a.Sale); }
            catch (ErpException e) { error = e.Message; }
        var byLine = shares.ToDictionary(s => s.LineId);
        var accrued = await conn.ExecuteScalarAsync<decimal>(
            "select coalesce(sum(amount), 0) from rebate_accrual_lines where agreement_id = @id and period_from = @from::date", new { id, from }, tx);
        var last = b.Lines.Count == 0 ? (DateTime?)null : b.Lines.Max(l => l.VoucherDate);
        // Hoá đơn bán có thể trừ chiết khấu: của khách, VND, đã ghi sổ, từ ngày hoá đơn cuối của bảng kê, chưa lập hoá đơn điện tử.
        var candidates = !a.Sale || r.Rebate <= 0 ? [] : (await conn.QueryAsync("""
            select v.id, v.voucher_no, v.voucher_date::timestamp as voucher_date, sum(t.net_vnd) as net
            from vouchers v join trade_lines t on t.voucher_id = v.id
            where v.company_id = @companyId and v.voucher_type = 'HD' and v.status = 'posted' and v.partner_id = @pid and v.currency = 'VND'
              and v.voucher_date >= coalesce(@last::date, @from::date)
              and not exists(select 1 from einvoices e where (e.voucher_id = v.id or e.id in (select einvoice_id from einvoice_vouchers where voucher_id = v.id))
                             and e.status not in ('cancelled', 'replaced'))
            group by v.id order by v.voucher_date, v.voucher_no limit 50
            """, new { companyId, pid = a.Row.PartnerId, last, from }, tx)).ToList();
        return new
        {
            period_from = from, period_to = to, gross = b.Gross, gross_qty = b.GrossQty, deduct = b.Deduct, deduct_qty = b.DeductQty,
            basis_amount = b.Amount, basis_qty = b.Qty, tier_threshold = r.TierThreshold, next_threshold = r.NextThreshold,
            to_next = r.NextThreshold is decimal n ? n - (a.Row.Basis == "amount" ? b.Amount : b.Qty) : (decimal?)null,
            rebate = r.Rebate, vat = shares.Sum(s => s.Vat), accrued, last_invoice_date = last, warnings, error,
            lines = b.Lines.Select(l => LineJson(l, byLine.GetValueOrDefault(l.LineId), a.Row.DeductReturns)), candidates,
        };
    }

    // ------------------------------------------------------------------ API

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/rebates").RequireAuthorization().CompanyScope();
        RebateListExport.Map(g);

        g.MapGet("", async (HttpContext ctx, Db db, string? side, string? status, string? q) =>
        {
            await using var conn = await db.OpenAsync();
            var rows = await conn.QueryAsync($"""
                select a.id, a.code, a.name, a.side, a.partner_id, p.code as partner_code, p.name as partner_name, a.valid_from::timestamp as valid_from,
                       a.valid_to::timestamp as valid_to, a.settle_period, a.basis, a.tier_method, a.value_type, a.status,
                       (select count(*) from rebate_tiers t where t.agreement_id = a.id)::int as tiers,
                       (select count(*) from rebate_settlements s where s.agreement_id = a.id)::int as settled,
                       (select coalesce(sum(s.rebate_amount), 0) from rebate_settlements s where s.agreement_id = a.id) as settled_amount
                from rebate_agreements a join partners p on p.id = a.partner_id
                where a.company_id = @companyId and (@side::text is null or a.side = @side) and (@status::text is null or a.status = @status)
                  and (@q::text is null or a.code ilike '%' || @q || '%' or a.name ilike '%' || @q || '%' or p.code ilike '%' || @q || '%' or p.name ilike '%' || @q || '%')
                order by a.valid_from desc, a.code
                """, new { companyId = ctx.CompanyId(), side = Clean(side), status = Clean(status), q = Clean(q) });
            return Results.Ok(rows);
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var a = await LoadAsync(conn, null, companyId, id);
            var settlements = (await conn.QueryAsync<(int Id, DateTime From, string Method, DateTime SettleDate, decimal Rebate, decimal Vat, decimal Reversed, string? Vouchers, string? Invoice)>("""
                select s.id, s.period_from::timestamp, s.method, s.settle_date::timestamp, s.rebate_amount, s.vat_amount, s.accrual_reversed,
                       (select string_agg(v.voucher_no, ', ' order by v.voucher_no) from vouchers v where v.rebate_settlement_id = s.id),
                       (select v.voucher_no from vouchers v where v.id = s.invoice_voucher_id)
                from rebate_settlements s where s.agreement_id = @id
                """, new { id })).ToDictionary(x => x.From);
            var accrued = (await conn.QueryAsync<(DateTime From, decimal Amount)>(
                "select period_from::timestamp, sum(amount) from rebate_accrual_lines where agreement_id = @id group by period_from", new { id }))
                .ToDictionary(x => x.From, x => x.Amount);
            var today = DateTime.Today;
            var periods = Rebate.Periods(a.Row.ValidFrom, a.Row.ValidTo, a.Row.SettlePeriod).Select(p =>
            {
                var s = settlements.TryGetValue(p.From, out var x) ? x : ((int Id, DateTime From, string Method, DateTime SettleDate, decimal Rebate, decimal Vat, decimal Reversed, string? Vouchers, string? Invoice)?)null;
                return new
                {
                    from = p.From, to = p.To,
                    state = s is not null ? "settled" : p.To < today ? "due" : p.From <= today ? "current" : "future",
                    accrued = accrued.GetValueOrDefault(p.From),
                    settlement = s is { } v ? new { id = v.Id, method = v.Method, settle_date = v.SettleDate, rebate = v.Rebate, vat = v.Vat, accrual_reversed = v.Reversed, vouchers = v.Vouchers, invoice_no = v.Invoice } : null,
                };
            }).ToList();
            return Results.Ok(new
            {
                agreement = a.Row, tiers = a.Tiers, scope = a.Scope.Select(s => new { item_id = s.ItemId, item_group_id = s.ItemGroupId, code = s.Code, name = s.Name }),
                periods,
            });
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("", async (HttpContext ctx, Db db, RebateAgreementInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var id = await SaveAsync(conn, tx, companyId, ctx.UserId(), null, i);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "create", "rebate", id, $"{i.Code} — {i.Name}");
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.RebateEdit);

        g.MapPut("/{id:int}", async (HttpContext ctx, Db db, int id, RebateAgreementInput i) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await SaveAsync(conn, tx, companyId, ctx.UserId(), id, i);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "rebate", id, $"{i.Code} — {i.Name}");
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }).RequirePerm(Perm.RebateEdit);

        g.MapDelete("/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var a = await LoadAsync(conn, tx, companyId, id, forUpdate: true);
            if (a.Row.Status != "draft") throw new ErpException("Chỉ xoá thoả thuận đang nháp.", 409);
            await conn.ExecuteAsync("delete from rebate_agreements where id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "rebate", id, a.Row.Code);
            await tx.CommitAsync();
            return Results.NoContent();
        }).RequirePerm(Perm.RebateEdit);

        // Duyệt / bỏ duyệt / đóng / mở lại: người có quyền duyệt chiết khấu.
        g.MapPost("/{id:int}/{action:regex(^(approve|unapprove|close|reopen)$)}", async (HttpContext ctx, Db db, int id, string action) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var a = await LoadAsync(conn, tx, companyId, id, forUpdate: true);
            var (need, next) = action switch
            {
                "approve" => ("draft", "active"),
                "unapprove" => ("active", "draft"),
                "close" => ("active", "closed"),
                _ => ("closed", "active"),
            };
            if (a.Row.Status != need)
                throw new ErpException(action switch
                {
                    "approve" => "Chỉ duyệt thoả thuận đang nháp.",
                    "unapprove" => "Chỉ bỏ duyệt thoả thuận đang hiệu lực.",
                    "close" => "Chỉ đóng thoả thuận đang hiệu lực.",
                    _ => "Chỉ mở lại thoả thuận đã đóng.",
                }, 409);
            if (action == "approve") Rebate.Validate(a.Terms);
            if (action == "unapprove" && await conn.ExecuteScalarAsync<bool>("""
                    select exists(select 1 from rebate_settlements where agreement_id = @id) or exists(select 1 from rebate_accrual_lines where agreement_id = @id)
                    """, new { id }, tx))
                throw new ErpException("Thoả thuận đã quyết toán hoặc đã trích trước — không bỏ duyệt được (đóng thoả thuận và lập thoả thuận mới nếu điều khoản thay đổi).", 409);
            await conn.ExecuteAsync($"""
                update rebate_agreements set status = @next, updated_by = @u, updated_at = now()
                    {(action == "approve" ? ", approved_by = @u, approved_at = now()" : action == "unapprove" ? ", approved_by = null, approved_at = null" : "")}
                where id = @id
                """, new { next, u = ctx.UserId(), id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), action, "rebate", id, a.Row.Code);
            await tx.CommitAsync();
            return Results.Ok(new { status = next });
        }).RequirePerm(Perm.RebateApprove);

        // Nhân bản cho đối tượng khác (cùng điều khoản, bậc, phạm vi) — bản nháp, số = số gốc + mã đối tượng.
        g.MapPost("/{id:int}/copy", async (HttpContext ctx, Db db, int id, RebateCopyInput i) =>
        {
            var companyId = ctx.CompanyId();
            var pids = (i.PartnerIds ?? []).Distinct().ToList();
            if (pids.Count == 0) throw new ErpException("Chọn ít nhất một đối tượng.");
            if (pids.Count > 200) throw new ErpException("Mỗi lần nhân bản tối đa 200 đối tượng.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var a = await LoadAsync(conn, tx, companyId, id);
            var codes = (await conn.QueryAsync<(int Id, string Code)>("select id, code from partners where company_id = @companyId and id = any(@pids)",
                new { companyId, pids = pids.ToArray() }, tx)).ToDictionary(x => x.Id, x => x.Code);
            var ids = new List<int>();
            foreach (var pid in pids)
            {
                var code = codes.TryGetValue(pid, out var pc) ? $"{a.Row.Code}-{pc}" : throw new ErpException("Đối tượng không thuộc đơn vị đang làm việc.");
                if (code.Length > 30) code = code[..30];
                ids.Add(await SaveAsync(conn, tx, companyId, ctx.UserId(), null, new RebateAgreementInput(code, a.Row.Name, a.Row.Side, pid, null, a.Row.ValidFrom,
                    a.Row.ValidTo, a.Row.SettlePeriod, a.Row.Basis, a.Row.DeductReturns, a.Row.TierMethod, a.Row.ValueType, a.Row.Note,
                    a.Tiers.Select(t => new RebateTierInput(t.Threshold, t.Value)).ToList(), a.Scope.Select(s => new RebateScopeInput(s.ItemId, s.ItemGroupId)).ToList())));
            }
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "copy", "rebate", id, $"{a.Row.Code} → {ids.Count} đối tượng");
            await tx.CommitAsync();
            return Results.Ok(new { ids });
        }).RequirePerm(Perm.RebateEdit);

        g.MapGet("/{id:int}/preview", async (HttpContext ctx, Db db, int id, DateTime periodFrom) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var res = await PreviewAsync(conn, tx, ctx.CompanyId(), id, periodFrom);
            await tx.RollbackAsync();
            return Results.Ok(res);
        }).RequirePerm(Perm.VoucherView);

        g.MapPost("/{id:int}/settle", async (HttpContext ctx, Db db, TradeService trade, VoucherService vouchers, int id, RebateSettleInput i) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var res = await SettleAsync(conn, tx, trade, vouchers, ctx.CompanyId(), ctx.UserId(), id, i);
            await tx.CommitAsync();
            return Results.Ok(res);
        }).RequirePerm(Perm.RebateApprove);

        g.MapDelete("/settlements/{sid:int}", async (HttpContext ctx, Db db, int sid) =>
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await UnsettleAsync(conn, tx, ctx.CompanyId(), ctx.UserId(), sid);
            await tx.CommitAsync();
            return Results.NoContent();
        }).RequirePerm(Perm.RebateApprove);

        // Bảng kê của lần quyết toán (các số hoá đơn được điều chỉnh, số tiền, tiền thuế điều chỉnh) + chênh lệch căn cứ tính lại hiện nay.
        g.MapGet("/settlements/{sid:int}", async (HttpContext ctx, Db db, int sid) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var head = await conn.QuerySingleOrDefaultAsync("""
                select s.id, s.agreement_id, a.code, a.name, a.side, p.code as partner_code, p.name as partner_name, p.tax_code as partner_tax_code,
                       s.period_from::timestamp as period_from, s.period_to::timestamp as period_to, s.method, s.settle_date::timestamp as settle_date,
                       s.basis_amount, s.basis_qty, s.tier_threshold, s.rebate_amount, s.vat_amount, s.accrual_reversed, s.note,
                       hv.voucher_no as invoice_voucher_no, rv.voucher_no as reversal_voucher_no, u.full_name as created_by, s.created_at
                from rebate_settlements s join rebate_agreements a on a.id = s.agreement_id join partners p on p.id = a.partner_id
                left join vouchers hv on hv.id = s.invoice_voucher_id left join vouchers rv on rv.id = s.reversal_voucher_id
                left join users u on u.id = s.created_by
                where s.id = @sid and s.company_id = @companyId
                """, new { sid, companyId }, tx) ?? throw new ErpException("Không tìm thấy lần quyết toán.", 404);
            var lines = await conn.QueryAsync("""
                select v.voucher_no, v.voucher_date::timestamp as voucher_date, v.invoice_series, v.invoice_no, v.invoice_date::timestamp as invoice_date,
                       i.code as item_code, i.name as item_name, l.basis_amount, l.basis_qty, l.rebate_amount, l.vat_rate, l.vat_amount
                from rebate_settlement_lines l join vouchers v on v.id = l.voucher_id join items i on i.id = l.item_id
                where l.settlement_id = @sid order by v.voucher_date, v.voucher_no, l.id
                """, new { sid }, tx);
            var docs = await conn.QueryAsync("""
                select id, voucher_type, voucher_no, voucher_date::timestamp as voucher_date, invoice_series, invoice_no, invoice_date::timestamp as invoice_date
                from vouchers where rebate_settlement_id = @sid order by voucher_no
                """, new { sid }, tx);
            var a = await LoadAsync(conn, tx, companyId, (int)head.agreement_id);
            var now = await BasisAsync(conn, tx, companyId, a, (DateTime)head.period_from, (DateTime)head.period_to, sid);
            await tx.RollbackAsync();
            return Results.Ok(new { head, lines, vouchers = docs, current_basis_amount = now.Amount, current_basis_qty = now.Qty });
        }).RequirePerm(Perm.VoucherView);

        g.MapGet("/settlements", async (HttpContext ctx, Db db, string? side, DateTime? from, DateTime? to) =>
        {
            var t = (to ?? DateTime.Today).Date;
            var f = (from ?? new DateTime(t.Year, 1, 1)).Date;
            if (f > t) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select s.id, s.agreement_id, a.code, a.name, a.side, p.code as partner_code, p.name as partner_name, s.period_from::timestamp as period_from,
                       s.period_to::timestamp as period_to, s.method, s.settle_date::timestamp as settle_date, s.basis_amount, s.basis_qty, s.rebate_amount,
                       s.vat_amount, s.accrual_reversed,
                       (select string_agg(v.voucher_no, ', ' order by v.voucher_no) from vouchers v where v.rebate_settlement_id = s.id) as vouchers
                from rebate_settlements s join rebate_agreements a on a.id = s.agreement_id join partners p on p.id = a.partner_id
                where s.company_id = @companyId and s.settle_date between @f::date and @t::date and (@side::text is null or a.side = @side)
                order by s.settle_date desc, a.code
                """, new { companyId = ctx.CompanyId(), f, t, side = Clean(side) }));
        }).RequirePerm(Perm.VoucherView);

        // Tiến độ: kỳ đang chạy (chứa ngày xem) của từng thoả thuận đang hiệu lực — căn cứ đến ngày xem, bậc đạt, chiết khấu ước tính, còn thiếu đến bậc sau.
        g.MapGet("/progress", async (HttpContext ctx, Db db, string? side, DateTime? asOf) =>
        {
            var companyId = ctx.CompanyId();
            var day = (asOf ?? DateTime.Today).Date;
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var ids = (await conn.QueryAsync<int>("""
                select id from rebate_agreements where company_id = @companyId and status = 'active' and valid_from <= @day::date and valid_to >= @day::date
                  and (@side::text is null or side = @side) order by code
                """, new { companyId, day, side = Clean(side) }, tx)).ToList();
            if (ids.Count > 500) throw new ErpException("Quá 500 thoả thuận đang hiệu lực — lọc theo bên bán / bên mua.");
            var rows = new List<object>();
            foreach (var id in ids)
            {
                var a = await LoadAsync(conn, tx, companyId, id);
                var p = Rebate.Periods(a.Row.ValidFrom, a.Row.ValidTo, a.Row.SettlePeriod).First(x => x.From <= day && x.To >= day);
                var b = await BasisAsync(conn, tx, companyId, a, p.From, day);
                var r = Rebate.Compute(a.Terms, b.Amount, b.Qty);
                var cur = a.Row.Basis == "amount" ? b.Amount : b.Qty;
                var accrued = await conn.ExecuteScalarAsync<decimal>(
                    "select coalesce(sum(amount), 0) from rebate_accrual_lines where agreement_id = @id and period_from = @f::date", new { id, f = p.From }, tx);
                rows.Add(new
                {
                    id, code = a.Row.Code, name = a.Row.Name, side = a.Row.Side, partner_code = a.Row.PartnerCode, partner_name = a.Row.PartnerName,
                    basis = a.Row.Basis, period_from = p.From, period_to = p.To, basis_amount = b.Amount, basis_qty = b.Qty, tier_threshold = r.TierThreshold,
                    next_threshold = r.NextThreshold, to_next = r.NextThreshold is decimal n ? n - cur : (decimal?)null, rebate = r.Rebate, accrued,
                    elapsed = (day - p.From).Days + 1, days = (p.To - p.From).Days + 1,
                });
            }
            await tx.RollbackAsync();
            return Results.Ok(rows);
        }).RequirePerm(Perm.ReportView);
    }

    /// <summary>Kỳ đã kết thúc của thoả thuận đang hiệu lực / đã đóng mà chưa quyết toán (việc cần làm).</summary>
    internal static async Task<List<(string Code, string Side, DateTime From, DateTime To)>> DueAsync(IDbConnection conn, int companyId, DateTime today)
    {
        var rows = (await conn.QueryAsync<(int Id, string Code, string Side, DateTime From, DateTime To, string Settle)>("""
            select id, code, side, valid_from::timestamp, valid_to::timestamp, settle_period from rebate_agreements
            where company_id = @companyId and status in ('active', 'closed') and valid_from < @today::date
            """, new { companyId, today })).ToList();
        var settled = (await conn.QueryAsync<(int Id, DateTime From)>("""
            select s.agreement_id, s.period_from::timestamp from rebate_settlements s where s.company_id = @companyId
            """, new { companyId })).ToHashSet();
        return rows.SelectMany(a => Rebate.Periods(a.From, a.To, a.Settle).Where(p => p.To < today && !settled.Contains((a.Id, p.From)))
            .Select(p => (a.Code, a.Side, p.From, p.To))).ToList();
    }
}
