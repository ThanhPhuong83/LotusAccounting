using Dapper;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Báo cáo chạy bằng động cơ chung (196) — khai báo trong code. Câu nguồn (Sql) trả cột thô của từng dòng; động cơ bọc lại: lọc, cộng nhóm 2 cấp (GROUP BY
/// theo chiều đã chọn), dòng chi tiết, tổng cộng. Tham số chung: @companyId, @from, @to, @draft; lọc: @f_&lt;mã&gt;. Biểu thức chiều / chỉ tiêu dùng cột của
/// câu nguồn qua bí danh b. Mọi giá trị người dùng chọn chỉ là mã trong danh sách khai báo — không ghép chuỗi từ người dùng vào SQL.
/// Cách tính khớp báo cáo có sẵn: bán hàng / mua hàng như Sổ chi tiết bán hàng / Bảng kê mua vào (trade_lines, trả lại trừ đi), kho theo stock_entries (như Thẻ kho),
/// chỉ tiêu lãi lỗ bỏ bút toán kết chuyển cuối kỳ (KC) như Lãi lỗ theo vụ việc, đơn hàng như danh sách đơn (đã giao / đã xuất hoá đơn).
/// </summary>
public static class ReportEngineSources
{
    private static string Esc(string s) => s.Replace("'", "''");

    /// <summary>Tên loại chứng từ (chứng từ tổng hợp + chứng từ hàng).</summary>
    private static readonly string VoucherTypeName = "case b.voucher_type "
        + string.Join(" ", VoucherTypes.All.Select(t => (t.Code, t.Name)).Concat(TradeTypes.All.Select(t => (t.Code, t.Name))).DistinctBy(t => t.Code)
            .Select(t => $"when '{Esc(t.Code)}' then '{Esc(t.Code)} - {Esc(t.Name)}'"))
        + " else b.voucher_type end";

    private static EngineDim Month(string col = "b.month_key")
        => new("month", "Tháng", col, $"'Tháng ' || substr({col}, 6, 2) || '/' || substr({col}, 1, 4)", "(Không ngày)", Time: true);

    private static EngineDim Coded(string code, string label, string prefix, string empty)
        => new(code, label, $"b.{prefix}_code", $"b.{prefix}_code || ' - ' || b.{prefix}_name", empty);

    private static readonly EngineDim Partner = Coded("partner", "Đối tượng", "partner", "(Không đối tượng)");
    private static readonly EngineDim PartnerGroup = Coded("partner_group", "Nhóm đối tượng", "pgroup", "(Chưa phân nhóm)");
    private static readonly EngineDim Item = Coded("item", "Mặt hàng", "item", "(Không mặt hàng)");
    private static readonly EngineDim ItemGroup = Coded("item_group", "Nhóm hàng", "igroup", "(Chưa phân nhóm)");
    private static readonly EngineDim Warehouse = Coded("warehouse", "Kho", "wh", "(Không kho)");
    private static readonly EngineDim Job = Coded("job", "Vụ việc / dự án", "job", "(Không vụ việc)");
    private static readonly EngineDim ExpenseItem = Coded("expense_item", "Khoản mục phí", "ei", "(Không khoản mục)");
    private static readonly EngineDim StatCode = Coded("stat_code", "Mã thống kê", "sc", "(Không mã thống kê)");
    private static readonly EngineDim VoucherType = new("voucher_type", "Loại chứng từ", "b.voucher_type", VoucherTypeName, "(Không loại)");
    private static readonly EngineDim Account = new("account", "Tài khoản", "b.account", "b.account || coalesce(' - ' || b.account_name, '')", "(Không tài khoản)");
    private static readonly EngineDim Account1 = new("account1", "Tài khoản cấp 1", "b.acc1", "b.acc1 || coalesce(' - ' || b.acc1_name, '')", "(Không tài khoản)");
    private static readonly EngineDim Contra = new("contra", "TK đối ứng", "b.contra_account", "b.contra_account || coalesce(' - ' || b.contra_name, '')", "(Không TK đối ứng)");

    private static EngineFilter F(string code, string label, string kind, string column) => new(code, label, kind, column);

    private const string Draft = "(v.status = 'posted' or @draft)";

    // ------------------------------------------------------------------ dòng hàng mua / bán

    private const string TradeJoins = """
        join vouchers v on v.id = t.voucher_id
        join items i on i.id = t.item_id
        left join item_groups ig on ig.id = i.group_id
        left join partners p on p.id = v.partner_id
        left join partner_groups pg on pg.id = p.group_id
        left join warehouses w on w.id = t.warehouse_id
        left join jobs j on j.id = t.job_id
        """;

    private const string TradeCols = """
        v.voucher_date as doc_date, v.voucher_no, v.voucher_type, v.invoice_no, v.status,
        v.partner_id, p.code as partner_code, coalesce(p.name, v.partner_name) as partner_name, pg.code as pgroup_code, pg.name as pgroup_name,
        t.item_id, i.code as item_code, i.name as item_name, i.unit, ig.code as igroup_code, ig.name as igroup_name,
        t.warehouse_id, w.code as wh_code, w.name as wh_name, t.job_id, j.code as job_code, j.name as job_name,
        to_char(v.voucher_date, 'YYYY-MM') as month_key, coalesce(t.description, v.description) as description, t.unit_price
        """;

    private static readonly EngineColumn[] TradeDetail =
    [
        new("doc_date", "Ngày", EngineType.Date, "b.doc_date"), new("voucher_no", "Số chứng từ", EngineType.Text, "b.voucher_no"),
        new("invoice_no", "Số hoá đơn", EngineType.Text, "b.invoice_no"), new("partner", "Đối tượng", EngineType.Text, "b.partner_name"),
        new("item", "Mặt hàng", EngineType.Text, "b.item_code || ' - ' || b.item_name"), new("unit", "ĐVT", EngineType.Text, "b.unit"),
        new("unit_price", "Đơn giá", EngineType.Price, "b.unit_price"),
    ];

    /// <summary>Loại chứng từ hàng có nhập / xuất kho (khai trước các báo cáo — trường tĩnh khởi tạo theo thứ tự; kiểm tra chứng từ nháp của báo cáo kho).</summary>
    private static readonly string[] StockTypes = TradeTypes.All.Where(t => t.Move != StockMove.None).Select(t => t.Code).ToArray();
    private static string TypeList(params StockMove[] moves) => string.Join(", ", TradeTypes.All.Where(t => moves.Contains(t.Move)).Select(t => $"'{t.Code}'"));
    // Phiếu kho nháp (nhập – xuất kho phân tích gồm nháp): kho xuất / kho nhập theo loại chứng từ như lúc ghi sổ (TradeService: Out, Transfer xuất kho đi; In, Transfer nhập kho đến).
    private static readonly string DraftOut = TypeList(StockMove.Out, StockMove.Transfer), DraftIn = TypeList(StockMove.In), DraftTransfer = TypeList(StockMove.Transfer);

    private static readonly EngineReport Sales = new(
        "sales/sales-analysis", "Doanh số bán hàng phân tích",
        "Hoá đơn bán hàng trừ hàng bán bị trả lại: số lượng, doanh thu thuần, giá vốn, lãi gộp.",
        $"""
        select {TradeCols}, sp.code as sp_code, sp.name as sp_name,
               s.sign * case when v.price_only then 0 else t.quantity end as qty,
               s.sign * t.net_vnd as revenue, s.sign * t.vat_vnd as vat,
               s.sign * case when v.price_only then 0 else t.cost_amount end as cost,
               s.sign * (t.net_vnd - coalesce(t.excise_tax, 0) - coalesce(t.export_tax, 0) - case when v.price_only then 0 else t.cost_amount end) as profit
        from trade_lines t
        {TradeJoins}
        left join partners sp on sp.id = v.salesperson_id
        cross join lateral (select case when v.voucher_type = 'TL' then -1 else 1 end as sign) s
        where v.company_id = @companyId and v.voucher_type in ('HD', 'TL') and v.voucher_date between @from and @to and {Draft}
        """,
        [Partner, PartnerGroup, Item, ItemGroup, Coded("salesperson", "Nhân viên bán hàng", "sp", "(Không nhân viên)"), Warehouse, Job, Month(), VoucherType],
        [
            new("qty", "Số lượng", EngineType.Qty, "b.qty"), new("revenue", "Doanh thu thuần", EngineType.Money, "b.revenue"),
            new("vat", "Thuế GTGT", EngineType.Money, "b.vat"), new("cost", "Giá vốn", EngineType.Money, "b.cost"),
            new("profit", "Lãi gộp", EngineType.Money, "b.profit"),
            new("margin", "% lãi gộp", EngineType.Percent, null, v => ReportEngineRules.Ratio(v["profit"], v["revenue"])),
        ],
        TradeDetail, "b.doc_date, b.voucher_no", "partner", null, true,
        [F("partner", "Khách hàng", "partner", "partner_id"), F("item", "Mặt hàng", "item", "item_id"), F("warehouse", "Kho", "warehouse", "warehouse_id"),
         F("job", "Vụ việc", "job", "job_id")],
        "Hàng bán bị trả lại trừ vào số lượng / doanh thu / giá vốn. Chứng từ chỉ giảm giá không có số lượng, giá vốn. Lãi gộp đã trừ thuế TTĐB, thuế xuất khẩu " +
        "(như Sổ chi tiết bán hàng). Doanh thu theo ngày chứng từ.", Checks: EngineCheck.Drafts | EngineCheck.Cost | EngineCheck.RevenueGl | EngineCheck.Periods, DraftTypes: ["HD", "TL"]);

    private static readonly EngineReport Purchase = new(
        "purchase/purchase-analysis", "Mua hàng phân tích",
        "Hoá đơn mua hàng trừ trả lại hàng mua: số lượng, giá trị hàng, chi phí mua phân bổ, thuế khâu nhập khẩu, giá bình quân.",
        $"""
        select {TradeCols},
               s.sign * case when v.price_only or v.voucher_type = 'CP' then 0 else t.quantity end as qty,
               s.sign * case when v.voucher_type = 'CP' then 0 else t.net_vnd end as goods, s.sign * coalesce(t.extra_cost, 0) as extra,
               s.sign * (coalesce(t.import_tax, 0) + coalesce(t.excise_tax, 0) + coalesce(t.env_tax, 0)) as taxes,
               s.sign * (case when v.voucher_type = 'CP' then 0 when v.is_import then coalesce(t.import_vat, 0) else t.vat_vnd end + coalesce(cv.vat, 0) + coalesce(nv.vat, 0)) as vat
        from trade_lines t
        {TradeJoins}
        -- Thuế GTGT trên hoá đơn chi phí mua (trade_costs của CP, MH): chia vào dòng hàng theo chi phí đã phân bổ, luỹ kế làm tròn nên tổng đúng bằng thuế
        -- của chứng từ. Giảm giá hàng mua (price_only): chi phí trên dòng là số âm, thuế cũng ghi giảm.
        left join (
            select x.id, round(x.vat * x.running / x.total) - round(x.vat * (x.running - x.extra) / x.total) as vat
            from (select tl.id, c.vat * case when cvh.price_only then -1 else 1 end as vat, tl.extra_cost as extra,
                         sum(tl.extra_cost) over (partition by tl.voucher_id order by tl.line_no, tl.id) as running,
                         sum(tl.extra_cost) over (partition by tl.voucher_id) as total
                  from vouchers cvh
                  join (select voucher_id, sum(vat_amount) as vat from trade_costs group by voucher_id having sum(vat_amount) <> 0) c on c.voucher_id = cvh.id
                  join trade_lines tl on tl.voucher_id = cvh.id
                  where cvh.company_id = @companyId and cvh.voucher_type in ('MH', 'CP') and cvh.voucher_date between @from and @to) x
            where x.total <> 0
        ) cv on cv.id = t.id
        -- Hàng về trước hoá đơn (118): thuế nằm ở chứng từ nhận hoá đơn (NH), dòng Nợ 133 trỏ về hoá đơn mua gốc — chia vào dòng hàng của hoá đơn gốc theo tiền hàng.
        left join (
            select x.id, round(x.vat * x.running / x.total) - round(x.vat * (x.running - x.net) / x.total) as vat
            from (select tl.id, n.vat, tl.net_vnd as net, sum(tl.net_vnd) over (partition by tl.voucher_id order by tl.line_no, tl.id) as running, sum(tl.net_vnd) over (partition by tl.voucher_id) as total
                  from (select nl.debt_voucher_id as mh, sum(nl.amount_vnd) as vat from vouchers nh join voucher_lines nl on nl.voucher_id = nh.id
                        where nh.company_id = @companyId and nh.voucher_type = 'NH' and nh.status = 'posted' and nh.reversal_of is null and nl.debit_account like '133%' and nl.debt_voucher_id is not null
                          and not exists (select 1 from vouchers r where r.reversal_of = nh.id and r.status = 'posted') group by 1) n
                  join vouchers mv on mv.id = n.mh and mv.voucher_type = 'MH' and mv.voucher_date between @from and @to
                  join trade_lines tl on tl.voucher_id = mv.id) x
            where x.total <> 0
        ) nv on nv.id = t.id
        cross join lateral (select case when v.voucher_type = 'TM' then -1 else 1 end as sign) s
        -- Chi phí mua hàng về sau / giảm giá hàng mua (CP): phần đã chia vào dòng nhập (giảm giá là số âm) cộng vào Chi phí mua, không số lượng, giá trị hàng.
        where v.company_id = @companyId and v.voucher_type in ('MH', 'TM', 'CP') and v.voucher_date between @from and @to and {Draft}
        """,
        [Partner, PartnerGroup, Item, ItemGroup, Warehouse, Job, Month(), VoucherType],
        [
            new("qty", "Số lượng", EngineType.Qty, "b.qty"), new("goods", "Giá trị hàng", EngineType.Money, "b.goods"),
            new("extra", "Chi phí mua", EngineType.Money, "b.extra"), new("taxes", "Thuế NK, TTĐB, BVMT", EngineType.Money, "b.taxes"),
            new("total", "Tổng giá nhập", EngineType.Money, null, v => v["goods"] + v["extra"] + v["taxes"]),
            new("avg_price", "Giá nhập bình quân", EngineType.Price, null, v => ReportEngineRules.Div(v["goods"] + v["extra"] + v["taxes"], v["qty"])),
            new("vat", "Thuế GTGT", EngineType.Money, "b.vat"),
        ],
        TradeDetail, "b.doc_date, b.voucher_no", "partner", null, true,
        [F("partner", "Nhà cung cấp", "partner", "partner_id"), F("item", "Mặt hàng", "item", "item_id"), F("warehouse", "Kho", "warehouse", "warehouse_id"),
         F("job", "Vụ việc", "job", "job_id")],
        "Trả lại hàng mua trừ đi. Chi phí mua = chi phí mua hàng đã phân bổ vào dòng hàng (kể cả chứng từ chi phí mua về sau; giảm giá hàng mua trừ đi). Tổng giá nhập = giá trị hàng + chi phí mua + thuế nhập khẩu / TTĐB / BVMT. " +
        "Thuế GTGT hàng nhập khẩu lấy theo GTGT khâu nhập khẩu; thuế GTGT trên hoá đơn chi phí mua chia theo chi phí đã phân bổ; hàng về trước hoá đơn lấy thuế ở chứng từ nhận hoá đơn, tính vào kỳ của hoá đơn mua gốc.", Checks: EngineCheck.Drafts | EngineCheck.Periods, DraftTypes: ["MH", "TM", "CP"]);

    private static readonly EngineReport Stock = new(
        "inventory/stock-analysis", "Nhập – xuất kho phân tích",
        "Mọi lần nhập / xuất kho đã ghi sổ (mua, bán, trả lại, nhập / xuất kho, chuyển kho): số lượng, giá trị. Tuỳ chọn gồm phiếu chưa ghi sổ.",
        $"""
        select s.posting_date as doc_date, s.voucher_no, s.voucher_type, v.status,
               v.partner_id, p.code as partner_code, coalesce(p.name, v.partner_name) as partner_name,
               s.item_id, i.code as item_code, i.name as item_name, i.unit, ig.code as igroup_code, ig.name as igroup_name,
               s.warehouse_id, w.code as wh_code, w.name as wh_name, t.job_id, j.code as job_code, j.name as job_name,
               ei.code as ei_code, ei.name as ei_name, t.account as contra_account, ca.name as contra_name,
               to_char(s.posting_date, 'YYYY-MM') as month_key, coalesce(t.description, v.description) as description,
               s.qty_in, s.value_in, s.qty_out, s.value_out
        from stock_entries s
        join vouchers v on v.id = s.voucher_id
        left join trade_lines t on t.id = s.trade_line_id
        join items i on i.id = s.item_id
        left join item_groups ig on ig.id = i.group_id
        join warehouses w on w.id = s.warehouse_id
        left join partners p on p.id = v.partner_id
        left join jobs j on j.id = t.job_id
        left join expense_items ei on ei.id = t.expense_item_id
        left join accounts ca on ca.company_id = s.company_id and ca.code = t.account
        where s.company_id = @companyId and s.posting_date between @from and @to
        union all
        select coalesce(v.posting_date, v.voucher_date), v.voucher_no, v.voucher_type, v.status,
               v.partner_id, p.code, coalesce(p.name, v.partner_name),
               t.item_id, i.code, i.name, i.unit, ig.code, ig.name,
               x.warehouse_id, w.code, w.name, t.job_id, j.code, j.name,
               ei.code, ei.name, t.account, ca.name,
               to_char(coalesce(v.posting_date, v.voucher_date), 'YYYY-MM'), coalesce(t.description, v.description),
               x.qty_in, x.value_in, x.qty_out, x.value_out
        from trade_lines t
        join vouchers v on v.id = t.voucher_id
        join items i on i.id = t.item_id and i.item_type <> 'service'
        cross join lateral (values
            (case when v.voucher_type in ({DraftOut}) then t.warehouse_id end, 0::numeric, 0::numeric, t.quantity, t.cost_amount),
            (case when v.voucher_type in ({DraftIn}) then t.warehouse_id when v.voucher_type in ({DraftTransfer}) then t.to_warehouse_id end,
             t.quantity, t.cost_amount, 0::numeric, 0::numeric)) x(warehouse_id, qty_in, value_in, qty_out, value_out)
        left join item_groups ig on ig.id = i.group_id
        join warehouses w on w.id = x.warehouse_id
        left join partners p on p.id = v.partner_id
        left join jobs j on j.id = t.job_id
        left join expense_items ei on ei.id = t.expense_item_id
        left join accounts ca on ca.company_id = v.company_id and ca.code = t.account
        where @draft and v.company_id = @companyId and v.status = 'draft' and not v.price_only and t.delivery_line_id is null
          and v.voucher_type in ({DraftOut}, {DraftIn}) and coalesce(v.posting_date, v.voucher_date) between @from and @to
        """,
        [Warehouse, Item, ItemGroup, VoucherType, Contra, Job, ExpenseItem, Partner, Month()],
        [
            new("qty_in", "SL nhập", EngineType.Qty, "b.qty_in"), new("value_in", "Giá trị nhập", EngineType.Money, "b.value_in"),
            new("qty_out", "SL xuất", EngineType.Qty, "b.qty_out"), new("value_out", "Giá trị xuất", EngineType.Money, "b.value_out"),
            new("qty_net", "SL chênh lệch", EngineType.Qty, null, v => v["qty_in"] - v["qty_out"]),
            new("value_net", "Giá trị chênh lệch", EngineType.Money, null, v => v["value_in"] - v["value_out"]),
        ],
        [
            new("doc_date", "Ngày", EngineType.Date, "b.doc_date"), new("voucher_no", "Số chứng từ", EngineType.Text, "b.voucher_no"),
            new("item", "Mặt hàng", EngineType.Text, "b.item_code || ' - ' || b.item_name"), new("unit", "ĐVT", EngineType.Text, "b.unit"),
            new("warehouse", "Kho", EngineType.Text, "b.wh_code"), new("description", "Diễn giải", EngineType.Text, "b.description"),
        ],
        "b.doc_date, b.voucher_no", "warehouse", "item", true,
        [F("warehouse", "Kho", "warehouse", "warehouse_id"), F("item", "Mặt hàng", "item", "item_id"), F("job", "Vụ việc", "job", "job_id"),
         F("account", "TK đối ứng (đầu số)", "account", "contra_account")],
        "Lấy theo sổ kho (như Thẻ kho). Gồm chứng từ chưa ghi sổ: lấy dòng hàng của phiếu nháp (ngày hạch toán), giá trị xuất là giá tạm lúc lưu — chưa qua tính giá; " +
        "hoá đơn lập từ phiếu giao, giảm giá hàng bán, chi phí mua hàng không thay đổi số lượng nên không có. Giá trị xuất theo giá vốn đã tính; chưa tính giá xuất kho thì " +
        "giá trị xuất có thể chưa đúng. Chuyển kho hiện cả dòng xuất kho đi và nhập kho đến. TK đối ứng = tài khoản trên dòng hàng.", Checks: EngineCheck.Drafts | EngineCheck.Cost | EngineCheck.NegativeStock | EngineCheck.StockGl | EngineCheck.Periods, DraftTypes: StockTypes);

    // ------------------------------------------------------------------ sổ cái

    private static string Ledger(string accountRegex, string extraCols, string extraWhere) => $"""
        select le.posting_date as doc_date, le.voucher_no, le.voucher_type, le.account, ac.name as account_name, left(le.account, 3) as acc1, ac1.name as acc1_name,
               le.contra_account, ca.name as contra_name, le.partner_id, p.code as partner_code, p.name as partner_name, pg.code as pgroup_code, pg.name as pgroup_name,
               le.job_id, j.code as job_code, j.name as job_name, ei.code as ei_code, ei.name as ei_name, sc.code as sc_code, sc.name as sc_name,
               to_char(le.posting_date, 'YYYY-MM') as month_key, le.description, le.debit, le.credit{extraCols}
        from ledger_entries le
        left join accounts ac on ac.company_id = le.company_id and ac.code = le.account
        left join accounts ac1 on ac1.company_id = le.company_id and ac1.code = left(le.account, 3)
        left join accounts ca on ca.company_id = le.company_id and ca.code = le.contra_account
        left join partners p on p.id = le.partner_id
        left join partner_groups pg on pg.id = p.group_id
        left join jobs j on j.id = le.job_id
        left join expense_items ei on ei.id = le.expense_item_id
        left join stat_codes sc on sc.id = le.stat_code_id
        where le.company_id = @companyId and le.posting_date between @from and @to and le.account ~ '{accountRegex}'{extraWhere}
        """;

    private const string NoClosing = " and le.voucher_type <> 'KC'";

    private static readonly EngineColumn[] LedgerDetail =
    [
        new("doc_date", "Ngày ghi sổ", EngineType.Date, "b.doc_date"), new("voucher_no", "Số chứng từ", EngineType.Text, "b.voucher_no"),
        new("account", "TK", EngineType.Text, "b.account"), new("contra", "TK đối ứng", EngineType.Text, "b.contra_account"),
        new("partner", "Đối tượng", EngineType.Text, "b.partner_name"), new("description", "Diễn giải", EngineType.Text, "b.description"),
    ];

    private static readonly EngineFilter[] LedgerFilters =
    [
        F("account", "Tài khoản (đầu số)", "account", "account"), F("partner", "Đối tượng", "partner", "partner_id"), F("job", "Vụ việc", "job", "job_id"),
    ];

    private static readonly EngineReport Expense = new(
        "gl/expense-analysis", "Chi phí phân tích",
        "Phát sinh tài khoản chi phí (loại 6, 8) theo tài khoản, khoản mục phí, mã thống kê, vụ việc, đối tượng.",
        Ledger("^(6|8)", "", NoClosing),
        [Account1, Account, ExpenseItem, StatCode, Job, Partner, Contra, Month(), VoucherType],
        [
            new("debit", "Phát sinh Nợ", EngineType.Money, "b.debit"), new("credit", "Phát sinh Có", EngineType.Money, "b.credit"),
            new("net", "Chi phí thuần (Nợ − Có)", EngineType.Money, null, v => v["debit"] - v["credit"]),
        ],
        LedgerDetail, "b.doc_date, b.voucher_no", "account", null, false, LedgerFilters,
        "Chỉ chứng từ đã ghi sổ; không gồm bút toán kết chuyển lãi lỗ cuối kỳ (KC). Bút toán kết chuyển chi phí sản xuất 621 / 622 / 627 sang 154 nằm ở phát sinh Có (chi phí thuần = Nợ − Có).", Checks: EngineCheck.Drafts | EngineCheck.Cost | EngineCheck.FxBook | EngineCheck.Depreciation | EngineCheck.Allocation | EngineCheck.Periods);

    private static readonly EngineReport Revenue = new(
        "gl/revenue-analysis", "Doanh thu phân tích theo sổ cái",
        "Doanh thu bán hàng (511), tài chính (515), thu nhập khác (711) trừ giảm trừ doanh thu (521).",
        Ledger("^(511|515|521|711)",
            ", case when le.account like '521%' then 0 else le.credit - le.debit end as rev, case when le.account like '521%' then le.debit - le.credit else 0 end as ded",
            NoClosing),
        [Account1, Account, Partner, PartnerGroup, Job, StatCode, Contra, Month(), VoucherType],
        [
            new("rev", "Doanh thu (Có − Nợ)", EngineType.Money, "b.rev"), new("ded", "Giảm trừ doanh thu (521)", EngineType.Money, "b.ded"),
            new("net", "Doanh thu thuần", EngineType.Money, null, v => v["rev"] - v["ded"]),
        ],
        LedgerDetail, "b.doc_date, b.voucher_no", "account", null, false, LedgerFilters,
        "Chỉ chứng từ đã ghi sổ; không gồm bút toán kết chuyển cuối kỳ (KC).", Checks: EngineCheck.Drafts | EngineCheck.FxBook | EngineCheck.Periods);

    private static readonly EngineReport Cash = new(
        "cash/cash-analysis", "Thu – chi tiền phân tích",
        "Tiền mặt, tiền gửi, tiền đang chuyển (111, 112, 113): thu, chi theo tài khoản tiền, TK đối ứng, đối tượng, khoản mục phí.",
        Ledger("^11[123]", "", ""),
        [Account, Contra, Partner, PartnerGroup, ExpenseItem, Job, Month(), VoucherType],
        [
            new("debit", "Thu (Nợ)", EngineType.Money, "b.debit"), new("credit", "Chi (Có)", EngineType.Money, "b.credit"),
            new("net", "Chênh lệch thu − chi", EngineType.Money, null, v => v["debit"] - v["credit"]),
        ],
        LedgerDetail, "b.doc_date, b.voucher_no", "account", "contra", false, LedgerFilters,
        "Chỉ chứng từ đã ghi sổ. Chuyển tiền giữa quỹ và ngân hàng hiện ở cả hai tài khoản tiền (cộng nhóm theo TK đối ứng để tách). Gồm chênh lệch tỷ giá đánh giá lại.", Checks: EngineCheck.Drafts | EngineCheck.FxBook | EngineCheck.Periods);

    private static readonly EngineReport Debt = new(
        "ar/debt-analysis", "Phát sinh công nợ phân tích",
        "Phát sinh Nợ / Có các tài khoản công nợ (131, 331, 141, 136, 138, 336, 338) theo tài khoản, đối tượng, nhóm đối tượng.",
        Ledger("^(131|331|141|136|138|336|338)", "", ""),
        [Account, Partner, PartnerGroup, Contra, Job, Month(), VoucherType],
        [
            new("debit", "Phát sinh Nợ", EngineType.Money, "b.debit"), new("credit", "Phát sinh Có", EngineType.Money, "b.credit"),
            new("net", "Chênh lệch Nợ − Có", EngineType.Money, null, v => v["debit"] - v["credit"]),
        ],
        LedgerDetail, "b.doc_date, b.voucher_no", "account", "partner", false, LedgerFilters,
        "Chỉ chứng từ đã ghi sổ; chỉ phát sinh trong kỳ (số dư đầu / cuối kỳ xem ở Tổng hợp công nợ). Bù trừ công nợ hiện ở cả phát sinh Nợ và Có.", Checks: EngineCheck.Drafts | EngineCheck.FxBook | EngineCheck.PartnerGl | EngineCheck.Periods);

    private static readonly EngineReport JobPl = new(
        "project/job-analysis", "Doanh thu – chi phí theo vụ việc",
        "Bút toán có vụ việc / dự án: doanh thu, giá vốn, chi phí, thu nhập khác, lãi lỗ (cách tính như Kết quả kinh doanh theo vụ việc).",
        Ledger("^(511|521|632|515|635|641|642|711|811)",
            """
            , case when le.account ~ '^(511|521)' then le.credit - le.debit else 0 end as rev,
              case when le.account like '632%' then le.debit - le.credit else 0 end as cogs,
              case when le.account ~ '^(635|641|642|811)' then le.debit - le.credit else 0 end as expense,
              case when le.account ~ '^(515|711)' then le.credit - le.debit else 0 end as other_income
            """,
            NoClosing + " and le.job_id is not null"),
        [Job, Account1, Account, Partner, Month(), VoucherType],
        [
            new("rev", "Doanh thu thuần", EngineType.Money, "b.rev"), new("cogs", "Giá vốn", EngineType.Money, "b.cogs"),
            new("gross", "Lãi gộp", EngineType.Money, null, v => v["rev"] - v["cogs"]),
            new("other_income", "Doanh thu TC, thu nhập khác", EngineType.Money, "b.other_income"),
            new("expense", "Chi phí TC, bán hàng, QLDN, khác", EngineType.Money, "b.expense"),
            new("profit", "Lãi (lỗ)", EngineType.Money, null, v => v["rev"] - v["cogs"] + v["other_income"] - v["expense"]),
            new("margin", "% lãi / doanh thu", EngineType.Percent, null, v => ReportEngineRules.Ratio(v["rev"] - v["cogs"] + v["other_income"] - v["expense"], v["rev"])),
        ],
        LedgerDetail, "b.doc_date, b.voucher_no", "job", null, false, LedgerFilters,
        "Chỉ bút toán đã ghi sổ có gắn vụ việc; không gồm kết chuyển cuối kỳ (KC). Doanh thu thuần = 511 − 521. Chi phí chưa phân bổ cho vụ việc không có trong báo cáo.", Checks: EngineCheck.Drafts | EngineCheck.Cost | EngineCheck.FxBook | EngineCheck.Depreciation | EngineCheck.Allocation | EngineCheck.Periods);

    // ------------------------------------------------------------------ đơn hàng

    private static readonly EngineReport Orders = new(
        "sales/order-analysis", "Đơn hàng bán / mua phân tích",
        "Dòng đơn đặt hàng bán hoặc đơn mua hàng: số lượng đặt, đã giao, đã xuất hoá đơn, còn lại, giá trị.",
        """
        select o.order_date as doc_date, o.order_no as voucher_no, o.kind, o.status, o.order_date,
               o.partner_id, p.code as partner_code, p.name as partner_name, pg.code as pgroup_code, pg.name as pgroup_name,
               ol.item_id, i.code as item_code, i.name as item_name, i.unit, ig.code as igroup_code, ig.name as igroup_name,
               sp.code as sp_code, sp.name as sp_name, o.job_id, j.code as job_code, j.name as job_name,
               to_char(o.order_date, 'YYYY-MM') as month_key, o.delivery_date,
               case o.status when 'draft' then 'Nháp' when 'open' then 'Đang thực hiện' when 'done' then 'Hoàn thành' when 'cancelled' then 'Đã huỷ' else o.status end as status_name,
               ol.quantity as qty, d.delivered, d.invoiced, case when o.status = 'cancelled' then 0 else greatest(ol.quantity - d.invoiced, 0) end as remaining,
               round((ol.amount - ol.discount_amount) * o.exchange_rate, 0) as ordered_value, d.invoiced_value,
               case when o.status = 'cancelled' then 0 else coalesce(round((ol.amount - ol.discount_amount) * o.exchange_rate * greatest(ol.quantity - d.invoiced, 0) / nullif(ol.quantity, 0), 0), 0) end as remaining_value
        from orders o
        join order_lines ol on ol.order_id = o.id
        join items i on i.id = ol.item_id
        left join item_groups ig on ig.id = i.group_id
        join partners p on p.id = o.partner_id
        left join partner_groups pg on pg.id = p.group_id
        left join partners sp on sp.id = o.salesperson_id
        left join jobs j on j.id = o.job_id
        cross join lateral (
            -- Đã xuất / nhận hoá đơn, đã giao: chỉ chứng từ đã ghi sổ (chứng từ nháp chưa tính).
            select coalesce((select sum(trade_order_qty(v.voucher_type, t.quantity)) from trade_lines t join vouchers v on v.id = t.voucher_id where t.order_line_id = ol.id and not v.is_delivery and v.status = 'posted'), 0) as invoiced,
                   coalesce((select sum(trade_order_qty(v.voucher_type, t.net_vnd)) from trade_lines t join vouchers v on v.id = t.voucher_id where t.order_line_id = ol.id and not v.is_delivery and v.status = 'posted'), 0) as invoiced_value,
                   coalesce((select sum(trade_order_qty(v.voucher_type, t.quantity)) from trade_lines t join vouchers v on v.id = t.voucher_id where t.order_line_id = ol.id and t.delivery_line_id is null and v.status = 'posted'), 0) as delivered
        ) d
        where o.company_id = @companyId and o.kind = @f_kind and o.order_date between @from and @to
        """,
        [Partner, PartnerGroup, Item, ItemGroup, Coded("salesperson", "Nhân viên", "sp", "(Không nhân viên)"),
         new("status", "Trạng thái", "b.status", "b.status_name", "(Không trạng thái)"), new("order", "Đơn hàng", "b.voucher_no", "b.voucher_no || ' (' || to_char(b.order_date, 'DD/MM/YYYY') || ')'", ""),
         Job, Month()],
        [
            new("qty", "SL đặt", EngineType.Qty, "b.qty"), new("delivered", "SL đã giao", EngineType.Qty, "b.delivered"),
            new("invoiced", "SL đã xuất hoá đơn", EngineType.Qty, "b.invoiced"), new("remaining", "SL còn lại", EngineType.Qty, "b.remaining"),
            new("ordered_value", "Giá trị đặt", EngineType.Money, "b.ordered_value"), new("invoiced_value", "Giá trị đã xuất hoá đơn", EngineType.Money, "b.invoiced_value"),
            new("remaining_value", "Giá trị còn lại", EngineType.Money, "b.remaining_value"),
        ],
        [
            new("doc_date", "Ngày đơn", EngineType.Date, "b.doc_date"), new("voucher_no", "Số đơn", EngineType.Text, "b.voucher_no"),
            new("partner", "Đối tượng", EngineType.Text, "b.partner_name"), new("item", "Mặt hàng", EngineType.Text, "b.item_code || ' - ' || b.item_name"),
            new("delivery_date", "Ngày giao", EngineType.Date, "b.delivery_date"), new("status", "Trạng thái", EngineType.Text, "b.status_name"),
        ],
        "b.doc_date, b.voucher_no", "partner", null, false,
        [new("kind", "Loại đơn", "select", "kind", [("SO", "Đơn đặt hàng bán"), ("PO", "Đơn mua hàng")], "SO", true),
         new("status", "Trạng thái", "select", "status", [("draft", "Nháp"), ("open", "Đang thực hiện"), ("done", "Hoàn thành"), ("cancelled", "Đã huỷ")]),
         F("partner", "Đối tượng", "partner", "partner_id"), F("item", "Mặt hàng", "item", "item_id")],
        "Theo ngày đơn. Đã xuất hoá đơn = dòng hoá đơn bán / mua lập theo dòng đơn (không tính phiếu giao hàng); đã giao = hàng đã giao / nhận theo dòng đơn " +
        "(như danh sách đơn hàng). Còn lại = đặt − đã xuất hoá đơn (không âm; đơn đã huỷ = 0). Giá trị quy VND theo tỷ giá trên đơn.", Checks: EngineCheck.None);

    // ------------------------------------------------------------------ TSCĐ (tính bằng C# — giá trị tại ngày theo đánh giá lại, khấu hao)

    private sealed class AssetRow
    {
        public int Id { get; set; }
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public string? Category { get; set; }
        public string AssetAccount { get; set; } = "";
        public string? AccountName { get; set; }
        public string? Department { get; set; }
        public string? JobCode { get; set; }
        public string? JobName { get; set; }
        public decimal OriginalCost { get; set; }
        public DateTime StartDate { get; set; }
        public int Months { get; set; }
        public decimal AccumulatedOpening { get; set; }
        public DateTime? DisposalDate { get; set; }
    }

    private static async Task<List<Dictionary<string, object?>>> LoadAssets(EngineLoadContext c)
    {
        var rows = (await c.Conn.QueryAsync<AssetRow>("""
            select f.id as "Id", f.code as "Code", f.name as "Name", nullif(trim(f.category), '') as "Category", f.asset_account as "AssetAccount",
                   ac.name as "AccountName", nullif(trim(f.department), '') as "Department", j.code as "JobCode", j.name as "JobName",
                   f.original_cost as "OriginalCost", f.start_date::timestamp as "StartDate", f.months as "Months", f.accumulated_opening as "AccumulatedOpening",
                   f.disposal_date::timestamp as "DisposalDate"
            from fixed_assets f
            left join accounts ac on ac.company_id = f.company_id and ac.code = f.asset_account
            left join jobs j on j.id = f.job_id
            where f.company_id = @CompanyId and f.kind = 'fixed' and f.start_date <= @To and (f.disposal_date is null or f.disposal_date >= @From)
              and (@account::text is null or f.asset_account like @account || '%')
            order by f.code
            """, new { c.CompanyId, c.From, c.To, account = c.Filters.GetValueOrDefault("account") as string })).ToList();
        var ids = rows.Select(r => r.Id).ToArray();
        var revals = (await c.Conn.QueryAsync<AssetExtraEndpoints.Reval>("""
            select asset_id as "AssetId", month::timestamp as "Month", old_cost as "OldCost", new_cost as "NewCost",
                   book_accumulated as "BookAccumulated", new_accumulated as "NewAccumulated", split_asset_id as "SplitAssetId"
            from asset_revaluations where asset_id = any(@ids) order by month, id
            """, new { ids })).ToLookup(x => x.AssetId);
        var deps = (await c.Conn.QueryAsync<AssetExtraEndpoints.Dep>("""
            select asset_id as "AssetId", make_date(year, month, 1)::timestamp as "Period", amount as "Amount" from depreciation_lines where asset_id = any(@ids)
            """, new { ids })).ToLookup(x => x.AssetId);
        var fromMonth = new DateTime(c.From.Year, c.From.Month, 1);
        return rows.Select(a =>
        {
            var disposed = a.DisposalDate is DateTime dd && dd <= c.To;
            var v = AssetExtraEndpoints.ValueAt(a.Id, a.StartDate, a.OriginalCost, a.AccumulatedOpening, a.DisposalDate, revals, deps, c.To);
            var status = disposed ? ("3", "Đã ghi giảm") : v.Cost > 0 && v.Acc >= v.Cost ? ("2", "Đã khấu hao hết") : ("1", "Đang sử dụng");
            var dep = deps[a.Id].Where(x => x.Period >= fromMonth && x.Period <= c.To).Sum(x => x.Amount);
            return new Dictionary<string, object?>
            {
                ["category_key"] = a.Category, ["category"] = a.Category, ["account_key"] = a.AssetAccount,
                ["account"] = a.AssetAccount + (a.AccountName is null ? "" : " - " + a.AccountName),
                ["department_key"] = a.Department, ["department"] = a.Department, ["job_key"] = a.JobCode,
                ["job"] = a.JobCode is null ? null : a.JobCode + " - " + a.JobName, ["status_key"] = status.Item1, ["status"] = status.Item2,
                ["year_key"] = a.StartDate.Year.ToString(), ["year"] = "Năm " + a.StartDate.Year,
                ["asset_key"] = a.Code, ["asset"] = a.Code + " - " + a.Name,
                ["code"] = a.Code, ["name"] = a.Name, ["start_date"] = a.StartDate, ["months"] = a.Months, ["disposal_date"] = a.DisposalDate,
                ["cost"] = v.Cost, ["acc"] = v.Acc, ["dep"] = dep, ["count"] = disposed ? 0m : 1m,
            };
        }).ToList();
    }

    private static readonly EngineReport Assets = new(
        "assets/asset-analysis", "TSCĐ phân tích",
        "Tài sản cố định tại ngày cuối kỳ: nguyên giá, hao mòn luỹ kế, giá trị còn lại; khấu hao trong kỳ — theo loại, tài khoản, bộ phận, tình trạng.",
        "",
        [
            new("category", "Loại tài sản", "category_key", "category", "(Chưa phân loại)"), new("account", "Tài khoản", "account_key", "account", "(Không tài khoản)"),
            new("department", "Bộ phận sử dụng", "department_key", "department", "(Chưa gán bộ phận)"), new("status", "Tình trạng", "status_key", "status", ""),
            new("job", "Vụ việc / dự án", "job_key", "job", "(Không vụ việc)"), new("year", "Năm bắt đầu dùng", "year_key", "year", ""),
            new("asset", "Tài sản", "asset_key", "asset", ""),
        ],
        [
            new("count", "Số TS đang theo dõi", EngineType.Qty, "count"), new("cost", "Nguyên giá", EngineType.Money, "cost"),
            new("acc", "Hao mòn luỹ kế", EngineType.Money, "acc"), new("residual", "Giá trị còn lại", EngineType.Money, null, v => v["cost"] - v["acc"]),
            new("dep", "Khấu hao trong kỳ", EngineType.Money, "dep"),
        ],
        [
            new("code", "Mã TS", EngineType.Text, "code"), new("name", "Tên tài sản", EngineType.Text, "name"),
            new("start_date", "Ngày bắt đầu dùng", EngineType.Date, "start_date"), new("months", "Số tháng KH", EngineType.Qty, "months"),
            new("disposal_date", "Ngày ghi giảm", EngineType.Date, "disposal_date"),
        ],
        "", "category", null, false,
        [F("account", "Tài khoản (đầu số)", "account", "asset_account")],
        "Giá trị tại cuối ngày \"Đến ngày\" theo nguyên giá sau đánh giá lại và khấu hao đã trích đến tháng đó (như Sổ TSCĐ). Tài sản ghi giảm trong kỳ: nguyên giá / " +
        "hao mòn = 0, vẫn có khấu hao trong kỳ. Khấu hao trong kỳ = các tháng từ tháng của \"Từ ngày\" đến \"Đến ngày\". Chỉ TSCĐ (không gồm CCDC).",
        LoadAssets, Checks: EngineCheck.Depreciation | EngineCheck.FromStart | EngineCheck.AssetGl | EngineCheck.Periods);

    public static readonly EngineReport[] All = [Sales, Purchase, Stock, Expense, Revenue, Cash, Debt, JobPl, Assets, Orders];

    public static EngineReport? Find(string code) => All.FirstOrDefault(r => r.Code == code);
}
