using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <param name="Screens">Mã màn hình ở registry.tsx; kết thúc bằng "/" = cả nhóm mã. Mã ghi đích danh thắng nhóm.</param>
/// <param name="Writes">Đường dẫn API (sau /api): tắt phân hệ thì chặn mọi thao tác ghi. Đọc vẫn cho vì đã tắt thì không có số liệu, màn lõi dùng chung không bị lỗi.</param>
/// <param name="DataSql">Đã có số liệu chưa (tham số @companyId) — có thì không cho tắt; null = tắt lúc nào cũng được.</param>
/// <param name="Data">Tên số liệu nêu khi không cho tắt.</param>
public sealed record AppModule(string Code, string Name, string Hint, string[] Screens, string[] Writes, string[] Requires, string? DataSql, string Data);

/// <summary>
/// Phân hệ bật / tắt theo đơn vị (262). Phần lõi (kế toán, tiền, công nợ, thuế, hoá đơn, sổ kho, hoá đơn mua / bán) không nằm ở đây: luôn bật.
/// Phân hệ mới làm thêm phải khai vào <see cref="All"/>: đơn vị đã chọn danh sách thì phân hệ mới mặc định tắt.
/// </summary>
public static class AppModules
{
    public const string Orders = "orders", Payroll = "payroll", Ai = "ai";

    private static string Any(params string[] tables) => string.Join(" or ", tables.Select(t => t.Contains(' ') ? $"exists(select 1 from {t})" : $"exists(select 1 from {t} where company_id = @companyId)"));

    public static readonly AppModule[] All =
    [
        new(Orders, "Đơn hàng, báo giá", "Báo giá, đơn đặt hàng, phiếu giao hàng, đề nghị mua, hỏi giá, đơn mua, khả năng đáp ứng",
            ["sales/quotes", "sales/orders", "sales/deliveries", "sales/availability", "sales/order-progress", "sales/order-profit", "sales/order-analysis", "purchase/requests", "purchase/supplier-quotes", "purchase/orders",
             "purchase/order-progress", "purchase/reorder", "purchase/supplier-evaluation"],
            ["/orders", "/purchase-requests", "/purchase/reorder"], [], Any("orders", "vouchers where company_id = @companyId and is_delivery"), "đơn hàng, báo giá, đề nghị mua hoặc phiếu giao hàng"),
        new("pricing", "Bảng giá, khuyến mại, chiết khấu, hoa hồng", "Bảng giá mua bán, chương trình khuyến mại, chiết khấu theo doanh số, hoa hồng nhân viên bán hàng",
            ["sales/price-lists", "sales/pricing", "sales/promotions", "sales/promotion-sales", "sales/commission-rules", "sales/commissions", "sales/rebates", "purchase/price-lists", "purchase/rebates"],
            ["/price-lists", "/sale-pricing", "/rebates", "/promotions", "/commission-rules", "/commissions", "/commission-postings"], [],
            Any("price_lists", "promotions", "commission_rules", "rebate_agreements"), "bảng giá, khuyến mại, chính sách hoa hồng hoặc thoả thuận chiết khấu"),
        new("contracts", "Hợp đồng mua bán", "Theo dõi giá trị, tiến độ thanh toán hợp đồng bán, hợp đồng mua", ["sales/contracts", "purchase/contracts"], ["/contracts"], [], Any("contracts"), "hợp đồng"),
        new("service", "Dịch vụ sau bán", "Phiếu dịch vụ, bảo hành, hợp đồng dịch vụ, lịch bảo trì cho khách", ["sales/warranty", "sales/service-contracts", "sales/maintenance-schedule"],
            ["/warranty-claims", "/service-contracts"], [], Any("warranty_claims", "service_contracts"), "phiếu dịch vụ hoặc hợp đồng dịch vụ"),
        new("dms", "Bán hàng hiện trường (DMS)", "Điểm bán, khu vực, tuyến và lịch ghé; nhân viên bán hàng dùng điện thoại /ban: ghé điểm (vào / ra điểm theo vị trí), chụp ảnh, hàng trên kệ, đặt hàng theo bảng giá và khuyến mại, thu tiền (phiếu thu nháp chờ thủ quỹ), đề xuất điểm bán mới, khảo sát, chụp trưng bày, đề nghị trả hàng; giám sát duyệt điểm bán, xem lần ghé, bản đồ trong ngày, ghé cùng chấm điểm, chỉ số và chỉ tiêu, chương trình trưng bày (thưởng trừ vào hoá đơn kế tiếp hoặc tặng hàng); xe bán hàng; bán qua nhà phân phối (cổng nhà phân phối, quyết toán hỗ trợ)",
            ["sales/dms-setup", "sales/dms-outlets", "sales/dms-visits", "sales/dms-deliveries", "sales/dms-monitor", "sales/dms-kpi", "sales/dms-surveys", "sales/dms-display", "sales/dms-vans", "sales/dms-distributors", "sales/dms-npp", "sales/dms-npp-report"], ["/dms"], [Orders],
            Any("dms_routes", "dms_outlets", "dms_visits"), "tuyến, điểm bán hoặc lần ghé điểm bán"),
        new("stock-plus", "Kho nâng cao", "Vị trí trong kho, lô, hạn dùng, serial, kiểm kê luân phiên, thu hồi sản phẩm, lắp ráp",
            ["inventory/bins", "inventory/bin-import", "inventory/bin-moves", "inventory/bin-stock", "inventory/lot-trace", "inventory/lot-expiry", "inventory/recalls", "inventory/serials", "sales/serials", "inventory/cycle-count", "inventory/assembly"],
            ["/warehouse-bins", "/bin-moves", "/cycle-count", "/assembly-orders", "/boms", "/lots", "/import/warehouse-bins", "/import/bin-placements"], [],
            Any("warehouse_bins", "assembly_orders", "lot_recalls", "abc_runs", "items where company_id = @companyId and (track_lot or track_expiry or track_serial)"), "vị trí kho, mặt hàng theo dõi lô / hạn dùng / serial, lệnh lắp ráp, hồ sơ thu hồi hoặc phân loại ABC"),
        new("wms", "Quản lý kho theo việc (WMS)", "Máy cầm tay quét mã: nhận hàng theo đơn mua, cất hàng có gợi ý vị trí; soạn hàng theo đơn bán / điều chuyển / lệnh sản xuất (đợt soạn, lô hạn dùng sớm trước), đóng gói, xác nhận giao; bổ sung ô soạn theo tối thiểu / tối đa, đếm kiểm kê tại vị trí, điều hành và năng suất kho; khu trong kho, ô cố định, nhãn mã vạch. Bật cho từng kho",
            ["inventory/wms-setup", "inventory/wms-work", "inventory/wms-pick", "inventory/wms-board"], ["/wms"], ["stock-plus"],
            Any("wms_devices", "wms_receipts", "wms_picks", "wms_zones", "warehouses where company_id = @companyId and wms"), "máy cầm tay, phiếu nhận hàng, phiếu soạn, khu trong kho hoặc kho đang quản lý theo việc"),
        new("assets", "Tài sản, công cụ dụng cụ", "Thẻ tài sản, khấu hao, phân bổ, kiểm kê, sổ tài sản", ["assets/"], ["/assets", "/asset-counts", "/import/assets"], [], Any("fixed_assets", "asset_counts"), "thẻ tài sản, công cụ dụng cụ"),
        new("maintenance", "Bảo trì thiết bị", "Kế hoạch, lệnh bảo trì máy móc của đơn vị", ["assets/maintenance"], ["/maintenance"], ["assets"], Any("maintenance_plans", "maintenance_orders", "asset_meter_readings"), "kế hoạch, lệnh bảo trì hoặc chỉ số máy"),
        new("production", "Sản xuất, giá thành", "Định mức, lệnh sản xuất, gia công ngoài, tính giá thành", ["costing/", "inventory/production-orders", "inventory/subcontract"],
            ["/production-orders", "/costing", "/boms", "/subcontract", "/toll-orders", "/wip-openings", "/standard-costs"], [],
            Any("production_orders", "subcontract_orders", "toll_orders", "boms", "wip_openings", "standard_costs", "period_jobs where company_id = @companyId and job = 'costing'"), "định mức, lệnh sản xuất, lệnh gia công, giá thành định mức hoặc kỳ đã tính giá thành"),
        new("planning", "Hoạch định vật tư, công đoạn", "Kế hoạch sản xuất, MRP, dự báo nhu cầu, trung tâm công việc, quy trình công nghệ, tải năng lực", ["costing/production-plan", "costing/mrp", "costing/mrp-forecasts", "costing/operations", "costing/defects", "costing/shopfloor", "costing/oee", "costing/worker-output", "purchase/mrp"],
            ["/production-plans", "/mrp", "/mrp-forecasts", "/work-centers", "/routings", "/production-ops", "/shopfloor"], ["production"], Any("production_plans", "mrp_runs", "mrp_forecasts", "work_centers", "routing_operations"), "kế hoạch sản xuất, lần chạy hoạch định, dự báo, trung tâm công việc hoặc quy trình công nghệ"),
        new("customs", "Hàng xuất khẩu, hải quan", "Định mức thực tế, báo cáo quyết toán nhập - xuất - tồn nộp hải quan cho hàng gia công, sản xuất xuất khẩu dùng vật tư nhập khẩu",
            ["costing/customs-norms", "costing/customs-settlement"], ["/customs-norms", "/customs-settlements"], ["production"],
            Any("customs_norm_reports", "customs_items", "customs_settlements", "toll_orders where company_id = @companyId and customs_type is not null"),
            "bảng định mức hải quan, báo cáo quyết toán, bảng quy đổi mã hải quan hoặc đơn nhận gia công có mã loại hình"),
        new("quality", "Kiểm tra chất lượng", "Kế hoạch kiểm, kiểm hàng nhập, kiểm tại công đoạn, kiểm trước khi giao, phiếu không phù hợp", ["inventory/quality", "inventory/quality-checks", "inventory/ncr", "inventory/spc"], ["/qc"], [],
            Any("qc_plans", "qc_inspections", "qc_checks", "ncrs", "items where company_id = @companyId and (qc_required or qc_delivery)", "partners where company_id = @companyId and qc_delivery", "routing_operations where company_id = @companyId and qc_required"),
            "kế hoạch kiểm, phiếu kiểm, phiếu không phù hợp hoặc mặt hàng, khách hàng, công đoạn bắt buộc kiểm"),
        new(Payroll, "Tiền lương", "Hạch toán bảng lương, trả lương, chi phí nhân sự nhận từ HRM", ["payroll/"], ["/payroll", "/hr-costs"], [], Any("payroll_batches", "hr_cost_batches", "payroll_payments"), "bảng lương hoặc chi phí nhân sự"),
        new("projects", "Dự án, xây dựng", "Tiến độ, lãi lỗ dự án, hợp đồng xây dựng. Vụ việc để tập hợp chi phí thuộc phần lõi", ["project/"], ["/projects", "/construction"], [], Any("construction_contracts"), "hợp đồng xây dựng"),
        new("budget", "Kế hoạch, ngân sách", "Lập ngân sách, so sánh thực hiện", ["gl/budgets", "gl/budget-compare", "project/budgets", "project/budget-compare", "project/estimates"], ["/budgets", "/projects"], [], Any("budgets", "job_estimates"), "ngân sách hoặc dự toán dự án"),
        new("group", "Nhiều đơn vị, hợp nhất, giao dịch liên kết", "Báo cáo hợp nhất, giao dịch nội bộ, phụ lục giao dịch liên kết", ["gl/consolidation-links", "gl/fs-combined", "gl/intra", "tax/related-party"],
            ["/consolidation-links", "/intra", "/rpt"], [], Any("consolidation_links where parent_company_id = @companyId or subsidiary_company_id = @companyId", "intra_relations where company_a_id = @companyId or company_b_id = @companyId", "rpt_parties"),
            "quan hệ công ty mẹ con, quan hệ nội bộ hoặc bên liên kết"),
        new("special-tax", "Thuế đặc thù", "Thuế tiêu thụ đặc biệt, xuất khẩu, tài nguyên, nhà thầu nước ngoài", ["tax/excise", "tax/resource", "tax/contractor"], ["/resource-tax", "/contractor-taxes"], [],
            Any("resource_tax_returns", "contractor_taxes", "items where company_id = @companyId and excise_rate is not null",
                "trade_lines t join vouchers v on v.id = t.voucher_id where v.company_id = @companyId and v.voucher_type in ('HD', 'TL') and (t.excise_tax <> 0 or t.export_tax <> 0)"), "tờ khai tài nguyên, thuế nhà thầu hoặc hàng chịu thuế tiêu thụ đặc biệt, xuất khẩu"),
        new("crm", "Chăm sóc khách hàng (CRM)", "Khách tiềm năng, cơ hội, chăm sóc, khiếu nại, chiến dịch", ["crm/"], ["/crm"], [], Any("crm_leads", "crm_opportunities", "crm_activities", "crm_cases", "crm_campaigns", "crm_contacts"), "khách tiềm năng, cơ hội, hoạt động chăm sóc, khiếu nại hoặc người liên hệ"),
        new(Ai, "Trợ lý AI, agent", "Hỏi đáp số liệu, nhận xét tài chính, agent tự động. Tắt thì agent và lịch hỏi đang bật cũng dừng", ["ai/"], ["/assistant", "/agents", "/ai-cli"], [], null, ""),
    ];

    /// <summary>Màn cần thêm phân hệ khác mới có số liệu.</summary>
    private static readonly Dictionary<string, string> AlsoNeeds = new() { ["costing/order-costing"] = Orders, ["project/construction"] = "contracts" };

    /// <summary>Màn dùng chung: phân hệ chứa nó tắt nhưng phân hệ ghi ở đây bật thì vẫn dùng. Định mức: lệnh lắp ráp (Kho nâng cao) lấy linh kiện từ đó.</summary>
    private static readonly Dictionary<string, string> AlsoIn = new() { ["costing/boms"] = "stock-plus" };

    public static readonly (string Code, string Name, string[] Modules)[] Packages =
    [
        ("basic", "Kế toán + Kho", ["assets"]),
        ("trade", "Thương mại", [Orders, "pricing", "contracts", "service", "stock-plus", "assets", "crm", "dms"]),
        ("factory", "Nhà máy", [Orders, "pricing", "contracts", "dms", "stock-plus", "assets", "maintenance", "production", "planning", "quality"]),
    ];

    public static AppModule Get(string code) => All.FirstOrDefault(m => m.Code == code) ?? throw new ErpException($"Không có phân hệ \"{code}\".");

    public static bool IsOn(string[]? enabled, string code) => enabled is null || enabled.Contains(code);

    /// <summary>Phân hệ có công tắc chứa màn này; null = phần lõi.</summary>
    public static string? OfScreen(string screen)
        => All.FirstOrDefault(m => m.Screens.Contains(screen))?.Code ?? All.FirstOrDefault(m => m.Screens.Any(s => s.EndsWith('/') && screen.StartsWith(s, StringComparison.Ordinal)))?.Code;

    /// <summary>Phân hệ đang tắt làm ẩn màn này; null = được dùng.</summary>
    public static AppModule? Hides(string[]? enabled, string screen)
        => enabled is null || AlsoIn.TryGetValue(screen, out var shared) && enabled.Contains(shared) ? null
            : OfScreen(screen) is { } m && !enabled.Contains(m) ? Get(m) : AlsoNeeds.TryGetValue(screen, out var n) && !enabled.Contains(n) ? Get(n) : null;

    /// <summary>
    /// Danh sách gửi web để ẩn màn: Hidden = mã màn hoặc nhóm mã bị ẩn; Shown = mã ghi đích danh của phân hệ đang bật nằm trong nhóm bị ẩn
    /// (Dự án tắt nhưng Ngân sách bật thì project/budgets vẫn dùng).
    /// </summary>
    public static (string[] Hidden, string[] Shown) ScreenLists(string[]? enabled)
    {
        if (enabled is null) return ([], []);
        var hidden = All.Where(m => !enabled.Contains(m.Code)).SelectMany(m => m.Screens).Concat(AlsoNeeds.Where(x => !enabled.Contains(x.Value)).Select(x => x.Key)).Distinct().ToArray();
        var shown = All.Where(m => enabled.Contains(m.Code)).SelectMany(m => m.Screens).Concat(AlsoIn.Where(x => enabled.Contains(x.Value)).Select(x => x.Key)).Where(s => !s.EndsWith('/') && !hidden.Contains(s) && hidden.Any(h => h.EndsWith('/') && s.StartsWith(h, StringComparison.Ordinal))).ToArray();
        return (hidden, shown);
    }

    /// <summary>Phân hệ đang tắt mà yêu cầu này định ghi vào; null = cho qua. Đường dẫn hai phân hệ cùng dùng thì bật một là qua.</summary>
    public static AppModule? Blocks(string[]? enabled, string method, string path)
    {
        if (enabled is null || method is "GET" or "HEAD" or "OPTIONS") return null;
        var p = path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase) ? path[4..] : path;
        // Tính khuyến mại cho hoá đơn bán (phần lõi gọi): chỉ tính, không ghi.
        if (p.Equals("/promotions/apply", StringComparison.OrdinalIgnoreCase)) return null;
        var owners = All.Where(m => m.Writes.Any(w => p.StartsWith(w, StringComparison.OrdinalIgnoreCase) && (p.Length == w.Length || p[w.Length] == '/'))).ToList();
        return owners.Count == 0 || owners.Any(m => enabled.Contains(m.Code)) ? null : owners[0];
    }

    public static string OffMessage(AppModule m) => $"Phân hệ {m.Name} đang tắt ở đơn vị này. Quản trị bật lại ở Hệ thống › Phân hệ sử dụng.";

    /// <summary>Chuẩn hoá danh sách chọn: bỏ trùng, theo thứ tự khai; chọn hết = null (dùng tất cả). Thiếu phân hệ phụ thuộc thì báo lỗi.</summary>
    public static string[]? Normalize(IEnumerable<string>? codes)
    {
        if (codes is null) return null;
        var set = codes.Select(c => Get(c).Code).ToHashSet();
        foreach (var m in All.Where(m => set.Contains(m.Code)))
            if (m.Requires.FirstOrDefault(r => !set.Contains(r)) is { } miss) throw new ErpException($"{m.Name} cần bật cả {Get(miss).Name}.");
        return set.Count == All.Length ? null : All.Select(m => m.Code).Where(set.Contains).ToArray();
    }

    /// <summary>Danh sách theo gói chọn nhanh; trống hoặc "all" = dùng tất cả.</summary>
    public static string[]? OfPackage(string? code)
        => string.IsNullOrWhiteSpace(code) || code == "all" ? null : Packages.FirstOrDefault(p => p.Code == code) is { Code: not null } x ? Normalize(x.Modules) : throw new ErpException("Không có gói phân hệ này.");
}
