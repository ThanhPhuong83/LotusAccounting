using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một dòng change_log (191).</summary>
public sealed class ChangeEntry
{
    public long Id { get; set; }
    public DateTime At { get; set; }
    public long TxId { get; set; }
    public int? CompanyId { get; set; }
    public int? UserId { get; set; }
    public string? Source { get; set; }
    public string TableName { get; set; } = "";
    public string RowId { get; set; } = "";
    public string? ParentTable { get; set; }
    public string? ParentId { get; set; }
    public string Op { get; set; } = "U";
    public string Changes { get; set; } = "{}";
}

/// <summary>Một trường đổi: giá trị gốc (JSON) cũ / mới.</summary>
public sealed record FieldChange(string Field, JsonNode? Old, JsonNode? New);

/// <summary>
/// Một thay đổi hiển thị: bản ghi chính hoặc một dòng con (dòng chứng từ…). Op: I thêm, U sửa, D xoá.
/// <paramref name="Line"/>: số dòng (line_no) với dòng con.
/// </summary>
public sealed record ChangeItem(string Table, string RowId, string Op, int? Line, List<FieldChange> Fields);

public static class ChangeLogRules
{
    /// <summary>Cột của dòng con không so khi ghép dòng (khoá, trỏ cha).</summary>
    private static readonly HashSet<string> LineIdentity = ["id", "voucher_id", "order_id", "price_list_id", "budget_id"];

    public static Dictionary<string, JsonNode?[]> Parse(string json)
    {
        var o = JsonNode.Parse(json) as JsonObject ?? [];
        return o.ToDictionary(kv => kv.Key, kv => kv.Value is JsonArray a && a.Count == 2 ? new[] { a[0]?.DeepClone(), a[1]?.DeepClone() } : new JsonNode?[] { null, null });
    }

    private static List<FieldChange> Fields(ChangeEntry e)
        => Parse(e.Changes).Select(kv => new FieldChange(kv.Key, kv.Value[0], kv.Value[1])).OrderBy(f => FieldOrder(f.Field)).ThenBy(f => f.Field).ToList();

    private static int FieldOrder(string f) => f switch { "code" or "voucher_no" or "username" => 0, "name" or "full_name" or "voucher_date" => 1, "line_no" => 2, _ => 9 };

    private static int? LineNo(Dictionary<string, JsonNode?[]> c, int side)
        => c.TryGetValue("line_no", out var v) && v[side] is JsonValue jv && jv.TryGetValue<int>(out var n) ? n : null;

    /// <summary>Nội dung dòng (bỏ khoá / trỏ cha) để nhận ra dòng bị xoá rồi ghi lại y nguyên.</summary>
    private static string Content(Dictionary<string, JsonNode?[]> c, int side)
        => string.Join("|", c.Where(kv => !LineIdentity.Contains(kv.Key)).OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => kv.Key + "=" + (kv.Value[side]?.ToJsonString() ?? "null")));

    /// <summary>
    /// Gộp các dòng nhật ký của một lần lưu (cùng tx_id) thành thay đổi hiển thị. Bản ghi chính giữ nguyên; dòng con (có bảng cha) bị xoá rồi ghi lại
    /// trong cùng lần lưu thì: y nguyên → bỏ; còn lại ghép theo số dòng (rồi theo thứ tự) thành "sửa dòng"; thừa ra là thêm / xoá dòng.
    /// Một dòng con được ghép bị xoá rồi ghi lại sinh khoá mới — giữ khoá mới.
    /// </summary>
    public static List<ChangeItem> Collapse(IEnumerable<ChangeEntry> entries)
    {
        var list = entries.OrderBy(e => e.Id).ToList();
        var result = new List<ChangeItem>();
        foreach (var e in list.Where(e => e.ParentTable is null))
            result.Add(new ChangeItem(e.TableName, e.RowId, e.Op, null, Fields(e)));

        foreach (var g in list.Where(e => e.ParentTable is not null).GroupBy(e => (e.TableName, e.ParentId)))
        {
            var dels = g.Where(e => e.Op == "D").Select(e => (e, c: Parse(e.Changes))).ToList();
            var ins = g.Where(e => e.Op == "I").Select(e => (e, c: Parse(e.Changes))).ToList();
            var items = new List<ChangeItem>();
            // Sửa trực tiếp (UPDATE) dòng con.
            foreach (var e in g.Where(e => e.Op == "U"))
                items.Add(new ChangeItem(e.TableName, e.RowId, "U", null, Fields(e)));
            // Bỏ cặp xoá / thêm y nguyên.
            foreach (var d in dels.ToList())
            {
                var key = Content(d.c, 0);
                var same = ins.FindIndex(i => Content(i.c, 1) == key);
                if (same < 0) continue;
                ins.RemoveAt(same);
                dels.Remove(d);
            }
            // Ghép theo số dòng, rồi theo thứ tự.
            var pairs = new List<((ChangeEntry e, Dictionary<string, JsonNode?[]> c) d, (ChangeEntry e, Dictionary<string, JsonNode?[]> c) i)>();
            foreach (var d in dels.ToList())
            {
                var no = LineNo(d.c, 0);
                var idx = no is null ? -1 : ins.FindIndex(i => LineNo(i.c, 1) == no);
                if (idx < 0) continue;
                pairs.Add((d, ins[idx]));
                ins.RemoveAt(idx);
                dels.Remove(d);
            }
            while (dels.Count > 0 && ins.Count > 0)
            {
                pairs.Add((dels[0], ins[0]));
                dels.RemoveAt(0);
                ins.RemoveAt(0);
            }
            foreach (var (d, i) in pairs)
            {
                var keys = d.c.Keys.Union(i.c.Keys).Where(k => !LineIdentity.Contains(k));
                var fields = keys.Select(k => new FieldChange(k, d.c.TryGetValue(k, out var a) ? a[0] : null, i.c.TryGetValue(k, out var b) ? b[1] : null))
                    .Where(f => !JsonNode.DeepEquals(f.Old, f.New)).OrderBy(f => FieldOrder(f.Field)).ThenBy(f => f.Field).ToList();
                items.Add(new ChangeItem(i.e.TableName, i.e.RowId, "U", LineNo(i.c, 1) ?? LineNo(d.c, 0), fields));
            }
            items.AddRange(dels.Select(d => new ChangeItem(d.e.TableName, d.e.RowId, "D", LineNo(d.c, 0), Fields(d.e))));
            items.AddRange(ins.Select(i => new ChangeItem(i.e.TableName, i.e.RowId, "I", LineNo(i.c, 1), Fields(i.e))));
            result.AddRange(items.OrderBy(x => x.Line ?? int.MaxValue).ThenBy(x => x.Op));
        }
        return result;
    }

    /// <summary>Giá trị hiển thị: trống, Có / Không, số không mũ, chuỗi, JSON gọn.</summary>
    public static string? Display(JsonNode? v)
    {
        if (v is null) return null;
        return v.GetValueKind() switch
        {
            JsonValueKind.True => "Có",
            JsonValueKind.False => "Không",
            JsonValueKind.Number => decimal.TryParse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                ? d.ToString("0.############", CultureInfo.InvariantCulture) : v.ToJsonString(),
            JsonValueKind.String => v.GetValue<string>(),
            JsonValueKind.Null => null,
            _ => v.ToJsonString(),
        };
    }

    /// <summary>
    /// Trường hiển thị: bỏ khoá / trỏ cha (đã biết qua bản ghi); khi thêm / xoá bỏ thêm cờ "Không" (giá trị mặc định) cho gọn.
    /// </summary>
    public static IEnumerable<FieldChange> Visible(ChangeItem i)
        => i.Fields.Where(f => !LineIdentity.Contains(f.Field)
                               && !(i.Op != "U" && (i.Op == "I" ? f.New : f.Old) is JsonNode v && v.GetValueKind() == JsonValueKind.False));

    public static readonly Dictionary<string, string> OpLabels = new() { ["I"] = "Thêm", ["U"] = "Sửa", ["D"] = "Xoá" };

    /// <summary>Tên bảng hiển thị.</summary>
    public static readonly Dictionary<string, string> TableLabels = new()
    {
        ["accounts"] = "Tài khoản", ["partners"] = "Đối tượng", ["partner_groups"] = "Nhóm đối tượng", ["bank_accounts"] = "Tài khoản ngân hàng",
        ["jobs"] = "Công trình / vụ việc", ["contracts"] = "Hợp đồng", ["payroll_mappings"] = "Ánh xạ lương", ["loan_contracts"] = "Khế ước vay / cho vay",
        ["hr_cost_mappings"] = "Ánh xạ chi phí nhân sự", ["items"] = "Vật tư hàng hoá", ["item_groups"] = "Nhóm vật tư", ["item_units"] = "Đơn vị tính quy đổi",
        ["warehouses"] = "Kho", ["warehouse_bins"] = "Vị trí kho", ["fixed_assets"] = "Tài sản cố định", ["cash_recurring"] = "Chứng từ định kỳ",
        ["promotions"] = "Khuyến mại", ["consolidation_links"] = "Liên kết hợp nhất", ["expense_items"] = "Khoản mục chi phí", ["stat_codes"] = "Mã thống kê",
        ["risky_taxpayers"] = "Doanh nghiệp rủi ro thuế", ["standard_costs"] = "Giá thành định mức", ["wip_openings"] = "Dở dang đầu kỳ",
        ["commission_rules"] = "Quy tắc hoa hồng", ["mrp_forecasts"] = "Dự báo nhu cầu", ["price_lists"] = "Bảng giá", ["price_list_items"] = "Dòng bảng giá",
        ["costing_elements"] = "Yếu tố giá thành", ["approval_rules"] = "Quy trình phê duyệt", ["sod_rules"] = "Quy tắc xung đột quyền",
        ["voucher_templates"] = "Mẫu chứng từ", ["exchange_rates"] = "Tỷ giá", ["currencies"] = "Loại tiền", ["opening_balances"] = "Số dư đầu kỳ",
        ["item_openings"] = "Tồn kho đầu kỳ", ["work_centers"] = "Trung tâm sản xuất", ["routing_operations"] = "Công đoạn", ["customs_items"] = "Mã hải quan", ["customs_norm_reports"] = "Định mức nộp hải quan", ["customs_settlements"] = "Quyết toán hải quan", ["boms"] = "Bộ định mức", ["bom_versions"] = "Bản định mức", ["bom_defaults"] = "Bộ định mức mặc định", ["production_plans"] = "Kế hoạch sản xuất", ["defect_reasons"] = "Lý do hỏng", ["ncrs"] = "Phiếu không phù hợp", ["normal_capacities"] = "Công suất bình thường", ["shopfloor_workers"] = "Công nhân ở xưởng", ["shopfloor_stations"] = "Trạm ở xưởng", ["hrm_connections"] = "Kết nối HRM", ["asset_auto_meters"] = "Chỉ số máy tự lấy từ xưởng", ["qc_checks"] = "Phiếu kiểm công đoạn, giao hàng", ["toll_orders"] = "Đơn nhận gia công", ["toll_docs"] = "Phiếu hàng của khách", ["plants"] = "Nhà máy", ["item_plants"] = "Nơi làm của mặt hàng", ["plant_transfers"] = "Lệnh điều chuyển", ["production_plan_versions"] = "Bản kế hoạch sản xuất",
        ["budgets"] = "Ngân sách", ["budget_lines"] = "Dòng ngân sách", ["close_task_templates"] = "Mẫu việc khoá sổ",
        ["companies"] = "Đơn vị", ["company_settings"] = "Tuỳ chọn đơn vị", ["users"] = "Người dùng", ["roles"] = "Vai trò",
        ["user_companies"] = "Đơn vị của người dùng", ["user_data_scopes"] = "Phạm vi dữ liệu", ["fiscal_periods"] = "Kỳ kế toán",
        ["login_policy"] = "Chính sách đăng nhập", ["ldap_settings"] = "Cấu hình LDAP", ["sso_providers"] = "Nhà cung cấp SSO",
        ["mail_settings"] = "Cấu hình thư điện tử", ["mail_templates"] = "Mẫu thư", ["einvoice_settings"] = "Cấu hình hoá đơn điện tử",
        ["einvoice_connections"] = "Kết nối hoá đơn điện tử", ["einvoice_series"] = "Ký hiệu hoá đơn", ["budget_control_settings"] = "Kiểm soát ngân sách",
        ["credit_settings"] = "Kiểm soát công nợ", ["rpt_settings"] = "Cấu hình báo cáo", ["ai_settings"] = "Cấu hình AI", ["ai_providers"] = "Nhà cung cấp AI",
        ["ai_privacy"] = "Bảo vệ dữ liệu AI", ["ai_assistant_settings"] = "Cấu hình trợ lý", ["support_settings"] = "Thông tin hỗ trợ",
        ["api_keys"] = "Khoá API tích hợp", ["cycle_count_policies"] = "Chính sách kiểm kê", ["purchase_xml_maps"] = "Ánh xạ hoá đơn đầu vào",
        ["rpt_account_map"] = "Ánh xạ tài khoản báo cáo", ["change_log_settings"] = "Lưu nhật ký thay đổi", ["error_log_settings"] = "Cấu hình nhật ký lỗi", ["ops_settings"] = "Cấu hình vận hành", ["import_settings"] = "Cấu hình lịch sử nhập",
        ["report_settings"] = "Phân quyền báo cáo", ["report_center_options"] = "Giữ nhật ký xem / xuất báo cáo", ["custom_reports"] = "Báo cáo tự thiết kế", ["bi_dashboards"] = "Dashboard BI", ["legal_documents"] = "Văn bản pháp luật", ["legal_param_reviews"] = "Soát tham số theo quy định", ["sms_settings"] = "Cấu hình tin nhắn SMS / Zalo", ["approval_reminder_settings"] = "Nhắc duyệt quá hạn", ["webhooks"] = "Webhook", ["grid_layouts"] = "Cấu hình cột bảng", ["screen_guides"] = "Hướng dẫn theo màn hình", ["issues"] = "Góp ý / báo lỗi", ["pdp_settings"] = "Bảo vệ dữ liệu cá nhân", ["pdp_requests"] = "Yêu cầu của chủ thể dữ liệu", ["job_overrides"] = "Điều khiển tác vụ nền", ["ldap_group_roles"] = "Nhóm thư mục → vai trò", ["passkey_settings"] = "Cấu hình passkey", ["ai_agent_settings"] = "Trợ lý AI lập chứng từ", ["crm_contacts"] = "Người liên hệ", ["crm_leads"] = "Khách tiềm năng", ["crm_pipelines"] = "Quy trình bán hàng", ["crm_stages"] = "Giai đoạn bán hàng", ["crm_teams"] = "Nhóm bán hàng", ["crm_team_members"] = "Thành viên nhóm bán hàng", ["crm_cases"] = "Phiếu yêu cầu / khiếu nại", ["crm_sla_policies"] = "Chính sách SLA", ["crm_care_rules"] = "Quy tắc chăm sóc tự động", ["crm_targets"] = "Chỉ tiêu doanh số", ["crm_marketing_settings"] = "Cấu hình quảng cáo", ["crm_consents"] = "Đồng ý nhận quảng cáo", ["crm_campaigns"] = "Chiến dịch email / SMS",
        ["vouchers"] = "Chứng từ", ["voucher_lines"] = "Dòng hạch toán", ["trade_lines"] = "Dòng hàng", ["orders"] = "Đơn hàng", ["order_lines"] = "Dòng đơn hàng",
    };

    /// <summary>Tên trường hay gặp (bảng nào cũng dùng); thiếu thì hiện tên cột.</summary>
    public static readonly Dictionary<string, string> FieldLabels = new()
    {
        ["id"] = "Mã số", ["code"] = "Mã", ["name"] = "Tên", ["full_name"] = "Họ tên", ["username"] = "Tên đăng nhập", ["email"] = "Email", ["phone"] = "Điện thoại",
        ["address"] = "Địa chỉ", ["tax_code"] = "Mã số thuế", ["id_card_no"] = "Số CCCD", ["contact_person"] = "Người liên hệ", ["note"] = "Ghi chú",
        ["description"] = "Diễn giải", ["is_active"] = "Đang dùng", ["is_admin"] = "Quản trị", ["role_id"] = "Vai trò", ["company_id"] = "Đơn vị",
        ["must_change_password"] = "Bắt đổi mật khẩu", ["permissions"] = "Quyền", ["is_customer"] = "Là khách hàng", ["is_supplier"] = "Là nhà cung cấp",
        ["is_employee"] = "Là nhân viên", ["group_id"] = "Nhóm", ["bank_account_no"] = "Số tài khoản ngân hàng", ["bank_name"] = "Ngân hàng",
        ["payment_terms_days"] = "Hạn thanh toán (ngày)", ["credit_limit"] = "Hạn mức nợ", ["account_no"] = "Số tài khoản", ["currency"] = "Loại tiền",
        ["account"] = "Tài khoản", ["parent_code"] = "Tài khoản cha", ["nature"] = "Tính chất", ["unit"] = "Đơn vị tính", ["item_type"] = "Loại",
        ["sale_price"] = "Giá bán", ["purchase_price"] = "Giá mua", ["vat_rate"] = "Thuế suất GTGT", ["supplier_id"] = "Nhà cung cấp",
        ["voucher_type"] = "Loại chứng từ", ["voucher_no"] = "Số chứng từ", ["voucher_date"] = "Ngày chứng từ", ["posting_date"] = "Ngày hạch toán",
        ["partner_id"] = "Đối tượng", ["partner_name"] = "Tên đối tượng", ["partner_address"] = "Địa chỉ đối tượng", ["exchange_rate"] = "Tỷ giá",
        ["bank_account_id"] = "Tài khoản ngân hàng", ["header_account"] = "Tài khoản đầu phiếu", ["total_amount"] = "Tổng tiền",
        ["total_amount_vnd"] = "Tổng tiền quy đổi", ["attachments_count"] = "Số chứng từ gốc kèm theo", ["status"] = "Trạng thái",
        ["invoice_series"] = "Ký hiệu hoá đơn", ["invoice_no"] = "Số hoá đơn", ["invoice_date"] = "Ngày hoá đơn", ["due_date"] = "Hạn thanh toán",
        ["contra_account"] = "Tài khoản đối ứng", ["order_id"] = "Đơn hàng", ["total_goods"] = "Tiền hàng", ["total_discount"] = "Chiết khấu",
        ["total_vat"] = "Thuế GTGT", ["total_cost"] = "Giá vốn", ["salesperson_id"] = "Nhân viên bán hàng", ["contract_id"] = "Hợp đồng",
        ["line_no"] = "Số dòng", ["debit_account"] = "TK Nợ", ["credit_account"] = "TK Có", ["amount"] = "Số tiền", ["amount_vnd"] = "Số tiền quy đổi",
        ["job_id"] = "Công trình / vụ việc", ["vat_base"] = "Giá chưa thuế", ["expense_item_id"] = "Khoản mục chi phí", ["stat_code_id"] = "Mã thống kê",
        ["invoice_partner_name"] = "Tên người bán trên hoá đơn", ["invoice_tax_code"] = "MST trên hoá đơn", ["loan_id"] = "Khế ước",
        ["item_id"] = "Vật tư hàng hoá", ["warehouse_id"] = "Kho", ["to_warehouse_id"] = "Kho nhận", ["quantity"] = "Số lượng", ["unit_price"] = "Đơn giá",
        ["discount_rate"] = "Tỷ lệ chiết khấu", ["discount_amount"] = "Tiền chiết khấu", ["vat_amount"] = "Tiền thuế GTGT", ["unit_cost"] = "Đơn giá vốn",
        ["cost_amount"] = "Tiền vốn", ["lot_no"] = "Số lô", ["expiry_date"] = "Hạn dùng", ["uom"] = "Đơn vị tính giao dịch", ["uom_qty"] = "Số lượng theo ĐVT",
        ["order_no"] = "Số đơn", ["order_date"] = "Ngày đơn", ["start_date"] = "Ngày bắt đầu", ["end_date"] = "Ngày kết thúc", ["rate"] = "Tỷ giá / tỷ lệ",
        ["year"] = "Năm", ["month"] = "Tháng", ["locked"] = "Đã khoá", ["is_locked"] = "Đã khoá", ["enabled"] = "Bật", ["kind"] = "Loại",
        ["sort_order"] = "Thứ tự", ["user_id"] = "Người dùng", ["retention_years"] = "Số năm giữ", ["retention_days"] = "Số ngày giữ", ["notify_enabled"] = "Gửi email báo lỗi", ["notify_emails"] = "Email nhận báo lỗi", ["notify_company_id"] = "Đơn vị gửi thư", ["notify_interval_minutes"] = "Giãn cách gửi (phút)",
        ["backup_max_age_hours"] = "Tuổi tối đa bản sao lưu (giờ)", ["drill_max_age_days"] = "Khôi phục thử tối đa sau (ngày)", ["offsite_required"] = "Cảnh báo chưa chép ra ngoài",
        ["error_spike_24h"] = "Ngưỡng lỗi 24 giờ", ["disk_min_free_pct"] = "Ngưỡng ổ đĩa trống (%)", ["job_error_streak"] = "Số lần lỗi liên tiếp", ["job_runs_keep_days"] = "Giữ lịch sử tác vụ (ngày)",
        ["renotify_hours"] = "Nhắc lại sau (giờ)", ["original_cost"] = "Nguyên giá",
        ["useful_months"] = "Số tháng khấu hao", ["fx_adjust"] = "Dòng chênh lệch tỷ giá", ["fx_contra"] = "Đối ứng chênh lệch tỷ giá",
        ["fx_base_vnd"] = "Gốc tính chênh lệch tỷ giá", ["credit_job_split"] = "Chia công trình bên Có", ["credit_job_id"] = "Công trình bên Có",
        ["debt_voucher_id"] = "Chứng từ công nợ", ["voucher_id"] = "Chứng từ", ["order_line_id"] = "Dòng đơn hàng", ["net_vnd"] = "Tiền hàng quy đổi",
        ["vat_vnd"] = "Thuế GTGT quy đổi", ["bin_id"] = "Vị trí kho", ["to_bin_id"] = "Vị trí kho nhận", ["promotion_id"] = "Khuyến mại",
        ["recovery"] = "Thu hồi phụ phẩm, phế liệu", ["material_excess_rate"] = "Mức vật tư vượt chấp nhận (%)", ["labor_excess_rate"] = "Mức giờ công vượt chấp nhận (%)", ["cost_method"] = "Cách tính giá vốn", ["reversal_of"] = "Đảo của chứng từ", ["customs_no"] = "Số tờ khai hải quan", ["customs_type"] = "Mã loại hình hải quan", ["openings"] = "Tồn đầu kỳ nhập tay", ["is_import"] = "Nhập khẩu", ["debit"] = "Dư Nợ", ["credit"] = "Dư Có", ["opening_debit"] = "Dư Nợ đầu kỳ", ["opening_credit"] = "Dư Có đầu kỳ",
    };

    public static string FieldLabel(string field) => FieldLabels.TryGetValue(field, out var l) ? l : field;
    public static string TableLabel(string table) => TableLabels.TryGetValue(table, out var l) ? l : table;

    /// <summary>Quyền xem lịch sử một bản ghi theo bảng (bảng con theo bảng cha). Không có trong danh sách = không xem theo bản ghi.</summary>
    public static string? ViewPermission(string table) => table switch
    {
        "vouchers" or "orders" => Infrastructure.Perm.VoucherView,
        "ai_settings" or "ai_providers" or "ai_privacy" or "ai_assistant_settings" or "ai_agent_settings" => Infrastructure.Perm.AiAdmin,
        "companies" or "company_settings" or "users" or "roles" or "user_data_scopes" or "fiscal_periods" or "login_policy" or "ldap_settings"
            or "sso_providers" or "mail_settings" or "mail_templates" or "einvoice_settings" or "einvoice_connections" or "einvoice_series"
            or "budget_control_settings" or "credit_settings" or "rpt_settings" or "support_settings" or "api_keys" or "cycle_count_policies"
            or "purchase_xml_maps" or "rpt_account_map" or "change_log_settings" or "error_log_settings" or "ops_settings" or "import_settings" or "approval_rules" or "sod_rules"
            or "report_settings" or "report_center_options" or "legal_documents" or "legal_param_reviews" or "sms_settings" or "approval_reminder_settings" or "webhooks" or "grid_layouts" or "screen_guides" or "issues" or "pdp_settings" or "pdp_requests" or "job_overrides" or "ldap_group_roles" or "passkey_settings" => Infrastructure.Perm.SysAdmin,
        "custom_reports" or "bi_dashboards" => Infrastructure.Perm.ReportDesign,
        "crm_contacts" or "crm_leads" or "crm_pipelines" or "crm_stages" or "crm_teams" or "crm_team_members" or "crm_cases" or "crm_sla_policies" or "crm_care_rules" or "crm_targets" or "crm_marketing_settings" or "crm_consents" or "crm_campaigns" => Infrastructure.Perm.CrmView,
        _ when TableLabels.ContainsKey(table) => Infrastructure.Perm.CatView,
        _ => null,
    };
}
