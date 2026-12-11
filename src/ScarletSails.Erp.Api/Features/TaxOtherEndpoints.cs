using Dapper;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record ExciseDeductionInput(int Year, int Month, string? Account);

/// <summary>
/// Thuế khác: bảng kê + tờ khai thuế tiêu thụ đặc biệt (mẫu 01/TTĐB, bản nháp) từ hoá đơn bán / hàng bán bị trả lại đã ghi sổ; thuế xuất khẩu theo hoá đơn;
/// TTĐB được khấu trừ của nguyên liệu (ExciseDeductionRules) — tự trừ vào số phải nộp của từng mặt hàng; bút toán khấu trừ tháng (074) Nợ 3332 / Có giá vốn.
/// </summary>
public static class TaxOtherEndpoints
{
    private sealed record ExciseLine(long VoucherId, string VoucherType, string VoucherNo, DateTime PostingDate, string? InvoiceSeries, string? InvoiceNo,
        string? PartnerName, int ItemId, string ItemCode, string ItemName, string Unit, decimal? Rate, decimal? ExportRate, decimal Quantity, decimal Sales,
        decimal Excise, decimal Export);

    private sealed record MaterialRow(int Id, string Code, string Name, string Unit);

    internal sealed record ExciseItem(int ItemId, string ItemCode, string ItemName, string Unit, decimal? Rate, decimal Quantity, decimal Sales, decimal Taxable,
        decimal Excise, decimal Deductible, decimal Payable);

    /// <summary>Dòng bảng nguyên liệu được khấu trừ (màn TTĐB, phụ lục 01-1/TTĐB).</summary>
    internal sealed record ExciseMaterial(string ItemCode, string ItemName, string Unit, string Products, decimal PaidQty, decimal PaidExcise, decimal UsedQty,
        decimal TaxedQty, decimal CoveredQty, decimal Deductible, decimal UnitExcise, decimal RemainingQty, decimal RemainingExcise, decimal ShortfallQty);

    private sealed record ExciseData(List<ExciseLine> Lines, List<ExciseItem> Items, List<ExciseMaterial> Materials, decimal TotalExcise, decimal TotalDeductible,
        List<string> Warnings);

    private sealed record DeductionRow(int Id, DateTime PeriodStart, decimal Amount, string Account, long? VoucherId, string? VoucherNo);

    private const string DefaultAccount = "632";

    private static decimal Money(decimal v) => decimal.Round(v, 0, MidpointRounding.AwayFromZero);

    public static void Map(RouteGroupBuilder api)
    {
        var t = api.MapGroup("/tax").RequireAuthorization().CompanyScope().RequirePerm(Perm.ReportView);

        t.MapGet("/excise", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            if (from.Date > to.Date) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var d = await ExciseAsync(conn, null, companyId, from.Date, to.Date);
            var lines = d.Lines;

            // Sổ cái: TTĐB đầu ra (Có 3332 ở HD / TL) phải khớp bảng kê; TTĐB khâu nhập khẩu (MH) để tham khảo.
            var gl = await conn.QuerySingleAsync<(decimal Sales, decimal Import, decimal Export)>("""
                select coalesce(sum(credit - debit) filter (where account like '3332%' and voucher_type in ('HD', 'TL')), 0),
                       coalesce(sum(credit - debit) filter (where account like '3332%' and voucher_type = 'MH'), 0),
                       coalesce(sum(credit - debit) filter (where account like '3333%' and voucher_type in ('HD', 'TL')), 0)
                from ledger_entries where company_id = @companyId and posting_date between @from::date and @to::date
                """, new { companyId, from = from.Date, to = to.Date });
            var totalExport = lines.Sum(l => l.Export);
            var warnings = new List<string>(d.Warnings);
            if (gl.Sales != d.TotalExcise)
                warnings.Add($"TTĐB trên sổ cái (Có 3332 ở hoá đơn bán / hàng trả lại) {FinancialReports.Fmt(gl.Sales)} khác bảng kê {FinancialReports.Fmt(d.TotalExcise)}.");
            if (gl.Export != totalExport)
                warnings.Add($"Thuế xuất khẩu trên sổ cái {FinancialReports.Fmt(gl.Export)} khác bảng kê {FinancialReports.Fmt(totalExport)}.");

            // Cả một tháng: bút toán khấu trừ đã lập của tháng (nếu có).
            var month = IsMonth(from.Date, to.Date);
            var ded = month ? await DeductionOfAsync(conn, null, companyId, from.Date) : null;
            if (ded is not null && ded.Amount != d.TotalDeductible)
                warnings.Add($"Bút toán khấu trừ đã lập ({ded.VoucherNo}) {FinancialReports.Fmt(ded.Amount)} khác số khấu trừ tính lại {FinancialReports.Fmt(d.TotalDeductible)} — "
                             + "bấm Lập lại bút toán khấu trừ.");
            return Results.Ok(new
            {
                items = d.Items.Select(i => new
                {
                    item_code = i.ItemCode, item_name = i.ItemName, unit = i.Unit, rate = i.Rate, quantity = i.Quantity, sales = i.Sales, taxable = i.Taxable,
                    excise = i.Excise, deductible = i.Deductible, payable = i.Payable,
                }),
                invoices = lines.Select(l => new
                {
                    voucher_id = l.VoucherId, voucher_type = l.VoucherType, voucher_no = l.VoucherNo, posting_date = l.PostingDate, invoice_series = l.InvoiceSeries,
                    invoice_no = l.InvoiceNo, partner_name = l.PartnerName, item_code = l.ItemCode, item_name = l.ItemName, unit = l.Unit, rate = l.Rate,
                    quantity = l.Quantity, sales = l.Sales, taxable = l.Sales - l.Excise, excise = l.Excise, export_rate = l.ExportRate, export = l.Export,
                }),
                materials = d.Materials,
                total_sales = d.Items.Sum(i => i.Sales), total_taxable = d.Items.Sum(i => i.Taxable), total_excise = d.TotalExcise,
                total_deductible = d.TotalDeductible, total_payable = d.TotalExcise - d.TotalDeductible, total_export = totalExport,
                import_excise = gl.Import, warnings,
                month,
                deduction = ded is null ? null : new { voucher_id = ded.VoucherId, voucher_no = ded.VoucherNo, amount = ded.Amount, account = ded.Account },
                note = "Bản nháp tờ khai 01/TTĐB để đối chiếu: giá tính thuế = giá bán chưa GTGT / (1 + thuế suất). Thuế được khấu trừ = TTĐB đã nộp khâu nhập khẩu / "
                       + "đã trả khi mua trực tiếp của cơ sở sản xuất (ghi ở hoá đơn mua) của nguyên liệu tương ứng với hàng bán ra: số hàng bán × định mức nguyên liệu "
                       + "(gồm hao hụt), lấy theo nhập trước xuất trước; tồn đầu kỳ, nguyên liệu mua không có TTĐB không được khấu trừ. Thuế xuất khẩu khai trên tờ khai hải quan.",
            });
        });

        // Tệp XML tờ khai 01/TTĐB + phụ lục 01-1/TTĐB của một tháng (CHƯA đối chiếu XSD chính thức — xem TaxDeclarationXml).
        t.MapGet("/excise/xml", async (HttpContext ctx, Db db, DateTime from, DateTime to) =>
        {
            var period = TaxDeclarationXml.MonthOf(from.Date, to.Date);
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var d = await ExciseAsync(conn, null, companyId, from.Date, to.Date);
            if (d.Items.Count == 0) throw new ErpException($"Tháng {period} không có hàng hoá chịu thuế TTĐB bán ra.");
            var c = await conn.QuerySingleAsync<(string? Name, string? Address, string? TaxCode)>(
                "select name, address, tax_code from companies where id = @companyId", new { companyId });
            var xml = TaxDeclarationXml.Excise(new VatTaxpayer(c.TaxCode ?? "", c.Name ?? "", c.Address), from.Date, to.Date,
                d.Items.Select(i => new ExciseReturnRow(i.ItemName, i.Unit, i.Quantity, i.Sales, i.Taxable, i.Rate, i.Deductible, i.Payable)).ToList(),
                d.Materials.Where(m => m.Deductible != 0 || m.UsedQty != 0)
                    .Select(m => new ExciseMaterialRow(m.ItemName, m.Unit, m.Products, m.PaidQty, m.PaidExcise, m.UsedQty, m.Deductible)).ToList(),
                DateTime.Now);
            return Results.File(System.Text.Encoding.UTF8.GetBytes(xml), "application/xml", $"01TTDB-{c.TaxCode?.Trim()}-T{period.Replace('/', '-')}.xml");
        });

        // Bút toán khấu trừ của tháng: Nợ 3332 / Có TK giá vốn (mặc định 632), ngày cuối tháng — lập lại thay phiếu cũ; số khấu trừ 0 thì gỡ phiếu.
        t.MapPost("/excise/deduction", async (HttpContext ctx, Db db, VoucherService vouchers, ExciseDeductionInput i) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            var period = PeriodOf(i.Year, i.Month);
            var end = period.AddMonths(1).AddDays(-1);
            var account = string.IsNullOrWhiteSpace(i.Account) ? DefaultAccount : i.Account.Trim();
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var d = await ExciseAsync(conn, tx, companyId, period, end);
            var old = await DeductionOfAsync(conn, tx, companyId, period, forUpdate: true);
            if (old is not null) await DropVoucherAsync(conn, tx, companyId, old);
            long? vid = null;
            string? no = null;
            if (d.TotalDeductible <= 0)
            {
                if (old is null) throw new ErpException($"Tháng {period:MM'/'yyyy} không có thuế TTĐB nguyên liệu được khấu trừ.");
                await conn.ExecuteAsync("delete from excise_deductions where id = @id", new { id = old.Id }, tx);
            }
            else
            {
                var desc = $"Khấu trừ thuế TTĐB nguyên liệu tháng {period:MM'/'yyyy}";
                try
                {
                    vid = await vouchers.SaveInTxAsync(conn, tx, companyId, userId, new VoucherInput("PK", null, end, null, null, null, null, null,
                        desc, "VND", 1, null, null, 0, true, [new VoucherLineInput(TradeTypes.Excise, account, d.TotalDeductible, desc, null, null)]));
                }
                catch (ErpException e) { throw new ErpException($"Không lập được phiếu kế toán: {e.Message}"); }
                await conn.ExecuteAsync("""
                    insert into excise_deductions(company_id, period_start, amount, account, voucher_id, created_by)
                    values (@companyId, @period::date, @amount, @account, @vid, @userId)
                    on conflict (company_id, period_start) do update set amount = excluded.amount, account = excluded.account, voucher_id = excluded.voucher_id,
                        created_by = excluded.created_by, created_at = now()
                    """, new { companyId, period, amount = d.TotalDeductible, account, vid, userId }, tx);
                no = await conn.ExecuteScalarAsync<string>("select voucher_no from vouchers where id = @vid", new { vid }, tx);
            }
            await Audit.WriteAsync(conn, tx, companyId, userId, old is null ? "create" : "update", "excise-deduction", vid ?? 0,
                $"Khấu trừ TTĐB nguyên liệu {period:MM'/'yyyy}: {FinancialReports.Fmt(d.TotalDeductible)}" + (no is null ? "" : $" ({no})"));
            await tx.CommitAsync();
            return Results.Ok(new { voucher_id = vid, voucher_no = no, amount = d.TotalDeductible });
        }).RequirePerm(Perm.VoucherPost);

        t.MapDelete("/excise/deduction", async (HttpContext ctx, Db db, int year, int month) =>
        {
            var companyId = ctx.CompanyId();
            var period = PeriodOf(year, month);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var old = await DeductionOfAsync(conn, tx, companyId, period, forUpdate: true)
                      ?? throw new ErpException($"Tháng {period:MM'/'yyyy} chưa lập bút toán khấu trừ.", 404);
            await DropVoucherAsync(conn, tx, companyId, old);
            await conn.ExecuteAsync("delete from excise_deductions where id = @id", new { id = old.Id }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "delete", "excise-deduction", old.VoucherId ?? 0,
                $"Khấu trừ TTĐB nguyên liệu {period:MM'/'yyyy}" + (old.VoucherNo is null ? "" : $" ({old.VoucherNo})"));
            await tx.CommitAsync();
            return Results.Ok(new { ok = true });
        }).RequirePerm(Perm.VoucherPost);
    }

    private static DateTime PeriodOf(int year, int month)
    {
        if (year is < 2000 or > 2100 || month is < 1 or > 12) throw new ErpException("Tháng kê khai không hợp lệ.");
        return new DateTime(year, month, 1);
    }

    private static bool IsMonth(DateTime from, DateTime to) => from.Day == 1 && to == from.AddMonths(1).AddDays(-1);

    private static async Task<DeductionRow?> DeductionOfAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, DateTime period, bool forUpdate = false)
        => await conn.QuerySingleOrDefaultAsync<DeductionRow>($"""
            select d.id as "Id", d.period_start::timestamp as "PeriodStart", d.amount as "Amount", d.account as "Account", d.voucher_id as "VoucherId",
                   v.voucher_no as "VoucherNo"
            from excise_deductions d left join vouchers v on v.id = d.voucher_id
            where d.company_id = @companyId and d.period_start = @period::date {(forUpdate ? "for update of d" : "")}
            """, new { companyId, period }, tx);

    /// <summary>Gỡ phiếu khấu trừ cũ (kỳ chưa khoá sổ) trước khi lập lại / xoá.</summary>
    private static async Task DropVoucherAsync(NpgsqlConnection conn, NpgsqlTransaction tx, int companyId, DeductionRow row)
    {
        if (row.VoucherId is not long vid) return;
        var date = await conn.ExecuteScalarAsync<DateTime?>("select posting_date::timestamp from vouchers where id = @vid", new { vid }, tx);
        if (date is DateTime d) await VoucherService.EnsurePeriodOpen(conn, tx, companyId, d);
        await conn.ExecuteAsync("update excise_deductions set voucher_id = null where id = @id", new { id = row.Id }, tx);
        await conn.ExecuteAsync("delete from vouchers where id = @vid", new { vid }, tx);
    }

    /// <summary>Bảng kê, tờ khai theo mặt hàng × thuế suất (giá tính thuế = doanh số chưa GTGT − TTĐB) và thuế được khấu trừ của nguyên liệu.</summary>
    private static async Task<ExciseData> ExciseAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, DateTime from, DateTime to)
    {
        // Hàng bán bị trả lại ghi âm (giảm số phải nộp của kỳ).
        var lines = (await conn.QueryAsync<ExciseLine>("""
            select v.id as "VoucherId", v.voucher_type as "VoucherType", v.voucher_no as "VoucherNo", v.posting_date::timestamp as "PostingDate",
                   v.invoice_series as "InvoiceSeries", v.invoice_no as "InvoiceNo", coalesce(v.partner_name, p.name) as "PartnerName",
                   i.id as "ItemId", i.code as "ItemCode", i.name as "ItemName", i.unit as "Unit", l.excise_rate as "Rate", l.export_rate as "ExportRate",
                   l.quantity * s.sign as "Quantity", l.net_vnd * s.sign as "Sales", l.excise_tax * s.sign as "Excise", l.export_tax * s.sign as "Export"
            from trade_lines l
            join vouchers v on v.id = l.voucher_id
            join items i on i.id = l.item_id
            left join partners p on p.id = v.partner_id
            cross join lateral (select case when v.voucher_type = 'TL' then -1 else 1 end as sign) s
            where v.company_id = @companyId and v.status = 'posted' and v.voucher_type in ('HD', 'TL')
              and v.posting_date between @from::date and @to::date
              and (l.excise_tax <> 0 or l.export_tax <> 0 or coalesce(l.excise_rate, 0) > 0 or coalesce(l.export_rate, 0) > 0)
            order by v.posting_date, v.voucher_no, l.line_no
            """, new { companyId, from, to }, tx)).ToList();

        var groups = lines.Where(l => l.Excise != 0 || (l.Rate ?? 0) > 0)
            .GroupBy(l => (l.ItemId, l.ItemCode, l.ItemName, l.Unit, l.Rate))
            .OrderBy(g => g.Key.ItemCode).ThenBy(g => g.Key.Rate)
            .Select(g => new ExciseItem(g.Key.ItemId, g.Key.ItemCode, g.Key.ItemName, g.Key.Unit, g.Key.Rate, g.Sum(x => x.Quantity), g.Sum(x => x.Sales),
                g.Sum(x => x.Sales - x.Excise), g.Sum(x => x.Excise), 0, g.Sum(x => x.Excise)))
            .ToList();

        var (ded, mats, productsOf) = await DeductionAsync(conn, tx, companyId, from, to);
        var warnings = new List<string>();
        // Chia số khấu trừ của mặt hàng cho các dòng tờ khai của nó (theo số lượng); không vượt thuế TTĐB của dòng.
        var items = new List<ExciseItem>(groups);
        foreach (var (productId, amount) in ded.ByProduct.Where(x => x.Value != 0))
        {
            var idx = items.Select((r, k) => (r, k)).Where(x => x.r.ItemId == productId && x.r.Excise > 0).ToList();
            var code = await conn.ExecuteScalarAsync<string>("select code from items where id = @productId", new { productId }, tx);
            if (idx.Count == 0)
            {
                warnings.Add($"Thuế TTĐB nguyên liệu của {code} ({FinancialReports.Fmt(amount)}) không có dòng thuế TTĐB phải nộp trong kỳ để trừ.");
                continue;
            }
            var qty = idx.Sum(x => x.r.Quantity);
            decimal given = 0;
            for (var k = 0; k < idx.Count; k++)
            {
                var part = k == idx.Count - 1 ? amount - given : qty > 0 ? Money(amount * idx[k].r.Quantity / qty) : 0;
                given += part;
                var row = items[idx[k].k];
                var used = Math.Min(part, row.Excise);
                if (part > row.Excise)
                    warnings.Add($"Thuế TTĐB nguyên liệu được khấu trừ của {code} ({FinancialReports.Fmt(part)}) lớn hơn thuế TTĐB của hàng bán "
                                 + $"({FinancialReports.Fmt(row.Excise)}) — chỉ trừ tối đa bằng số phải nộp; kiểm tra định mức nguyên liệu.");
                items[idx[k].k] = row with { Deductible = row.Deductible + used, Payable = row.Excise - row.Deductible - used };
            }
        }
        var codes = mats.ToDictionary(m => m.Id);
        var materials = ded.Materials.Select(m => new ExciseMaterial(codes[m.MaterialId].Code, codes[m.MaterialId].Name, codes[m.MaterialId].Unit,
            string.Join(", ", productsOf.GetValueOrDefault(m.MaterialId) ?? []), m.PaidQty, m.PaidExcise, m.UsedQty, m.TaxedQty, m.CoveredQty, m.Deductible,
            m.TaxedQty > 0 && m.CoveredQty > 0 ? decimal.Round(m.Deductible / Math.Min(m.TaxedQty, m.CoveredQty), 2) : 0,
            m.RemainingQty, m.RemainingExcise, m.Shortfall)).ToList();
        foreach (var m in ded.Materials.Where(m => m.Shortfall > 0))
            warnings.Add($"Nguyên liệu {codes[m.MaterialId].Code}: dùng theo định mức {m.CoveredQty + m.Shortfall:#,0.###} nhưng chỉ có {m.CoveredQty:#,0.###} "
                         + "trong số đã nhập — phần thiếu không được khấu trừ (kiểm tra hoá đơn mua / tồn đầu kỳ / định mức).");
        return new ExciseData(lines, items, materials, lines.Sum(l => l.Excise), items.Sum(i => i.Deductible), warnings);
    }

    /// <summary>
    /// Dữ liệu khấu trừ: nguyên liệu nằm trong định mức của mặt hàng và có TTĐB đã nộp / đã trả ở hoá đơn mua (đã ghi sổ đến cuối kỳ); các lần nhập
    /// (tồn đầu kỳ, hoá đơn mua bớt phần trả lại người bán theo dòng gốc); nguyên liệu dùng = dòng bán / trả lại của mặt hàng × định mức có hiệu lực tại ngày bán (085) × (1 + hao hụt).
    /// </summary>
    private static async Task<(ExciseDeductionRules.Result Result, List<MaterialRow> Materials, Dictionary<int, List<string>> ProductsOf)> DeductionAsync(
        NpgsqlConnection conn, NpgsqlTransaction? tx, int companyId, DateTime from, DateTime to)
    {
        var mats = (await conn.QueryAsync<MaterialRow>("""
            select i.id as "Id", i.code as "Code", i.name as "Name", i.unit as "Unit" from items i
            where i.company_id = @companyId and (exists(select 1 from item_boms b where b.company_id = @companyId and b.material_id = i.id)
                                                 or exists(select 1 from item_bom_history h where h.company_id = @companyId and h.material_id = i.id))
              and exists(select 1 from trade_lines l join vouchers v on v.id = l.voucher_id
                         where l.item_id = i.id and v.company_id = @companyId and v.voucher_type = 'MH' and v.status = 'posted' and l.excise_tax > 0
                           and v.posting_date <= @to::date)
            order by i.code
            """, new { companyId, to }, tx)).ToList();
        if (mats.Count == 0) return (new ExciseDeductionRules.Result([], []), mats, []);
        var ids = mats.Select(m => m.Id).ToArray();
        var receipts = (await conn.QueryAsync<(int MaterialId, DateTime Date, decimal Quantity, decimal Excise)>("""
            select o.item_id, (c.start_date - 1)::timestamp, o.quantity, 0::numeric
            from item_openings o join companies c on c.id = o.company_id
            where o.company_id = @companyId and o.item_id = any(@ids) and o.quantity > 0
            union all
            select l.item_id, v.posting_date::timestamp, l.quantity - coalesce(r.q, 0),
                   case when coalesce(r.q, 0) = 0 then l.excise_tax else round(l.excise_tax * (l.quantity - r.q) / l.quantity, 0) end
            from trade_lines l join vouchers v on v.id = l.voucher_id
            left join lateral (select sum(t.quantity) as q from trade_lines t join vouchers tv on tv.id = t.voucher_id
                               where t.source_line_id = l.id and tv.voucher_type = 'TM' and tv.status = 'posted' and tv.posting_date <= @to::date) r on true
            where v.company_id = @companyId and v.voucher_type = 'MH' and v.status = 'posted' and l.item_id = any(@ids) and l.quantity > 0
              and v.posting_date <= @to::date
            """, new { companyId, ids, to }, tx)).Select(r => new ExciseDeductionRules.Receipt(r.MaterialId, r.Date, r.Quantity, r.Excise)).ToList();
        var uses = (await conn.QueryAsync<(int MaterialId, int ProductId, DateTime Date, decimal Quantity, bool Taxed)>("""
            select b.material_id, l.item_id, v.posting_date::timestamp,
                   round(l.quantity * (case when v.price_only then 0 when v.voucher_type = 'TL' then -1 else 1 end) * b.quantity * (1 + b.loss_rate / 100), 6),
                   l.excise_tax <> 0
            from trade_lines l join vouchers v on v.id = l.voucher_id
            -- Định mức có hiệu lực tại ngày bán (085: định mức đang dùng từ valid_from + các định mức cũ).
            join (select product_id, material_id, quantity, loss_rate, valid_from, null::date as valid_to from item_boms where company_id = @companyId
                  union all
                  select product_id, material_id, quantity, loss_rate, valid_from, valid_to from item_bom_history where company_id = @companyId) b
              on b.product_id = l.item_id and b.material_id = any(@ids)
             and (b.valid_from is null or b.valid_from <= v.posting_date) and (b.valid_to is null or b.valid_to >= v.posting_date)
            where v.company_id = @companyId and v.status = 'posted' and v.voucher_type in ('HD', 'TL') and v.posting_date <= @to::date
            """, new { companyId, ids, to }, tx)).Select(u => new ExciseDeductionRules.Use(u.MaterialId, u.ProductId, u.Date, u.Quantity, u.Taxed)).ToList();
        // Trả lại người bán không chọn dòng hoá đơn gốc: bớt theo bình quân các lần nhập (ExciseDeductionRules.Return).
        var returns = (await conn.QueryAsync<(int MaterialId, DateTime Date, decimal Quantity)>("""
            select l.item_id, v.posting_date::timestamp, l.quantity
            from trade_lines l join vouchers v on v.id = l.voucher_id
            where v.company_id = @companyId and v.voucher_type = 'TM' and v.status = 'posted' and l.source_line_id is null and l.item_id = any(@ids)
              and l.quantity > 0 and v.posting_date <= @to::date
            """, new { companyId, ids, to }, tx)).Select(r => new ExciseDeductionRules.Return(r.MaterialId, r.Date, r.Quantity)).ToList();
        var productsOf = (await conn.QueryAsync<(int MaterialId, string Code)>("""
            select distinct b.material_id, i.code
            from (select product_id, material_id from item_boms where company_id = @companyId
                  union select product_id, material_id from item_bom_history where company_id = @companyId) b
            join items i on i.id = b.product_id
            where b.material_id = any(@ids) order by i.code
            """, new { companyId, ids }, tx)).GroupBy(x => x.MaterialId).ToDictionary(g => g.Key, g => g.Select(x => x.Code).ToList());
        return (ExciseDeductionRules.Compute(receipts, uses, from, to, returns), mats, productsOf);
    }
}
