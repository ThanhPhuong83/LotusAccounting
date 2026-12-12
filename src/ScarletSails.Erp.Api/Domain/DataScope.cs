using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Phạm vi dữ liệu của người dùng trong một đơn vị (164): kho, mã thống kê (đã gồm mã con), vụ việc. null = không giới hạn chiều đó.
/// Quy tắc trùng với hàm SQL voucher_in_user_scope / order_in_user_scope / cash_request_in_user_scope — sửa một nơi phải sửa nơi kia.
/// </summary>
public sealed record DataScope(int[]? Warehouses, int[]? StatCodes, int[]? Jobs)
{
    public static readonly DataScope None = new(null, null, null);

    public bool Restricted => Warehouses is not null || StatCodes is not null || Jobs is not null;

    public bool WarehouseOk(int? id) => id is null || Warehouses is null || Warehouses.Contains(id.Value);
    public bool JobOk(int? id) => Jobs is null || id is int j && Jobs.Contains(j);
    public bool StatOk(int? id) => StatCodes is null || id is int s && StatCodes.Contains(s);
}

/// <summary>Chiều của một dòng chứng từ. CreditJob: vụ việc bên Có khi tách vụ việc hai bên.</summary>
public sealed record ScopeLine(int? Warehouse, int? ToWarehouse, int? Job, int? StatCode, int? CreditJob = null);

public static class DataScopeRules
{
    public const string Denied = "Bạn bị giới hạn phạm vi dữ liệu (kho / bộ phận / dự án) — chức năng này chỉ dành cho người dùng không giới hạn.";
    public const string OutOfScope = "Chứng từ ngoài phạm vi dữ liệu của bạn.";

    /// <summary>
    /// Kiểm chứng từ (kế toán / hàng hoá) khi lưu. trade = chứng từ hàng hoá (dòng hàng có kho); null = hợp lệ.
    /// </summary>
    public static string? CheckVoucher(DataScope s, IReadOnlyList<ScopeLine> lines, bool trade)
    {
        if (!s.Restricted) return null;
        var applied = 0;
        if (s.Warehouses is not null && trade && lines.Any(l => l.Warehouse is not null || l.ToWarehouse is not null))
        {
            for (var i = 0; i < lines.Count; i++)
                if (!s.WarehouseOk(lines[i].Warehouse) || !s.WarehouseOk(lines[i].ToWarehouse))
                    return $"Dòng {i + 1}: kho ngoài phạm vi dữ liệu của bạn.";
            applied++;
        }
        if (s.Jobs is not null)
        {
            if (lines.Count == 0) return "Chứng từ phải có dòng gắn vụ việc (dự án) thuộc phạm vi của bạn.";
            for (var i = 0; i < lines.Count; i++)
            {
                if (lines[i].Job is null) return $"Dòng {i + 1}: chọn vụ việc (dự án) thuộc phạm vi của bạn.";
                if (!s.JobOk(lines[i].Job) || (lines[i].CreditJob is int cj && !s.JobOk(cj)))
                    return $"Dòng {i + 1}: vụ việc (dự án) ngoài phạm vi dữ liệu của bạn.";
            }
            applied++;
        }
        if (s.StatCodes is not null)
        {
            if (lines.Count == 0) return "Chứng từ phải có dòng gắn mã thống kê (bộ phận) thuộc phạm vi của bạn.";
            for (var i = 0; i < lines.Count; i++)
            {
                if (lines[i].StatCode is null) return $"Dòng {i + 1}: chọn mã thống kê (bộ phận) thuộc phạm vi của bạn.";
                if (!s.StatOk(lines[i].StatCode)) return $"Dòng {i + 1}: mã thống kê (bộ phận) ngoài phạm vi dữ liệu của bạn.";
            }
            applied++;
        }
        return applied > 0 ? null : "Chứng từ không mang chiều nào trong phạm vi dữ liệu của bạn (kho / bộ phận / dự án) — bạn không lập được chứng từ này.";
    }

    /// <summary>
    /// Đơn hàng: mã thống kê từng dòng; vụ việc của dòng (đề nghị mua / đơn mua, 165) hoặc của đơn (gán khi tính giá theo đơn).
    /// Chiều vụ việc áp dụng khi đơn hoặc một dòng có vụ việc — khi đó mọi dòng phải có vụ việc (dòng, không có thì của đơn) thuộc phạm vi.
    /// </summary>
    public static string? CheckOrder(DataScope s, int? jobId, IReadOnlyList<int?> lineStatCodes, IReadOnlyList<int?>? lineJobs = null)
    {
        if (!s.Restricted) return null;
        var applied = 0;
        lineJobs ??= [];
        if (s.Jobs is not null && (jobId is not null || lineJobs.Any(j => j is not null)))
        {
            if (lineStatCodes.Count == 0 && !s.JobOk(jobId)) return "Vụ việc của đơn hàng ngoài phạm vi dữ liệu của bạn.";
            for (var i = 0; i < lineStatCodes.Count; i++)
            {
                var job = (i < lineJobs.Count ? lineJobs[i] : null) ?? jobId;
                if (job is null) return $"Dòng {i + 1}: chọn vụ việc (dự án) thuộc phạm vi của bạn.";
                if (!s.JobOk(job)) return lineJobs.Count > i && lineJobs[i] is not null
                    ? $"Dòng {i + 1}: vụ việc (dự án) ngoài phạm vi dữ liệu của bạn." : "Vụ việc của đơn hàng ngoài phạm vi dữ liệu của bạn.";
            }
            applied++;
        }
        if (s.StatCodes is not null)
        {
            if (lineStatCodes.Count == 0) return "Đơn hàng phải có dòng gắn mã thống kê (bộ phận) thuộc phạm vi của bạn.";
            for (var i = 0; i < lineStatCodes.Count; i++)
            {
                if (lineStatCodes[i] is null) return $"Dòng {i + 1}: chọn mã thống kê (bộ phận) thuộc phạm vi của bạn.";
                if (!s.StatOk(lineStatCodes[i])) return $"Dòng {i + 1}: mã thống kê (bộ phận) ngoài phạm vi dữ liệu của bạn.";
            }
            applied++;
        }
        return applied > 0 ? null : "Đơn hàng phân phạm vi theo mã thống kê (bộ phận) hoặc vụ việc (dự án) trên dòng — đơn chưa mang chiều nào trong phạm vi của bạn nên không lập được đơn hàng.";
    }

    /// <summary>Đề nghị thu / chi: mã thống kê, vụ việc của đề nghị.</summary>
    public static string? CheckCashRequest(DataScope s, int? jobId, int? statCodeId)
    {
        if (!s.Restricted) return null;
        var applied = 0;
        if (s.Jobs is not null)
        {
            if (jobId is null) return "Chọn vụ việc (dự án) thuộc phạm vi của bạn.";
            if (!s.JobOk(jobId)) return "Vụ việc (dự án) ngoài phạm vi dữ liệu của bạn.";
            applied++;
        }
        if (s.StatCodes is not null)
        {
            if (statCodeId is null) return "Chọn mã thống kê (bộ phận) thuộc phạm vi của bạn.";
            if (!s.StatOk(statCodeId)) return "Mã thống kê (bộ phận) ngoài phạm vi dữ liệu của bạn.";
            applied++;
        }
        return applied > 0 ? null : "Đề nghị thu / chi phân phạm vi theo bộ phận / dự án — phạm vi của bạn chỉ có kho nên không lập được đề nghị.";
    }
}

/// <summary>Quy tắc xung đột quyền (phân tách nhiệm vụ): một người có cả hai quyền của cặp là vi phạm.</summary>
public sealed record SodRule(string Code, string Name, string PermA, string PermB, string Risk);

public sealed record SodConflict(string Code, string Name, string PermA, string PermB, string? Risk);

public static class SodRules
{
    public static readonly SodRule[] Defaults =
    [
        new("SOD-01", "Lập chứng từ + ghi sổ chứng từ", "voucher.edit", "voucher.post",
            "Một người tự lập và tự ghi sổ: sai sót, gian lận không có người thứ hai phát hiện."),
        new("SOD-02", "Lập đề nghị thu / chi + duyệt đề nghị", "voucher.edit", "cash.approve",
            "Tự lập đề nghị chi rồi tự duyệt: chi tiền không qua kiểm soát."),
        new("SOD-03", "Sửa danh mục (nhà cung cấp, tài khoản ngân hàng) + lập chứng từ chi tiền", "cat.edit", "voucher.edit",
            "Lập nhà cung cấp / đổi tài khoản nhận tiền rồi tự lập chứng từ chi cho đối tượng đó."),
        new("SOD-04", "Sửa danh mục + gỡ chặn thanh toán hoá đơn lệch", "cat.edit", "payment.release",
            "Sửa đối tượng, giá rồi tự gỡ chặn thanh toán hoá đơn mua lệch đơn mua."),
        new("SOD-05", "Khoá / mở khoá sổ + lập chứng từ", "period.lock", "voucher.edit",
            "Mở kỳ đã khoá để sửa số liệu đã báo cáo rồi khoá lại."),
        new("SOD-06", "Quản trị hệ thống + lập chứng từ", "sys.admin", "voucher.edit",
            "Tự cấp quyền / tạo người dùng rồi lập chứng từ dưới tên khác."),
        new("SOD-07", "Duyệt bán vượt hạn mức nợ + lập chứng từ bán", "credit.override", "voucher.edit",
            "Tự cho bán chịu vượt hạn mức cho khách mình phụ trách."),
        new("SOD-08", "Lập ngân sách + duyệt chi", "budget.edit", "cash.approve",
            "Tự nâng ngân sách để hợp thức khoản chi mình duyệt."),
        new("SOD-09", "Lập + duyệt / quyết toán chiết khấu thương mại", "rebate.edit", "rebate.approve",
            "Tự lập và tự quyết toán chiết khấu cho khách."),
        new("SOD-10", "Ghi kết quả + kết luận kiểm tra chất lượng", "qc.edit", "qc.approve",
            "Tự ghi kết quả và tự giải phóng hàng không đạt."),
        new("SOD-11", "Lập + đóng hồ sơ thu hồi sản phẩm", "recall.edit", "recall.approve",
            "Tự thu hẹp phạm vi rồi tự đóng hồ sơ thu hồi (giải phóng lô)."),
        new("SOD-12", "Lập lệnh + hoàn thành lệnh bảo trì", "maintenance.edit", "maintenance.approve",
            "Tự đưa chi phí vào lệnh rồi tự kết chuyển / tăng nguyên giá."),
        new("SOD-13", "Nhận hàng gia công + quyết toán lệnh gia công", "subcontract.edit", "subcontract.approve",
            "Tự ghi nhận tiêu hao rồi tự quyết toán NVL còn lại."),
    ];

    /// <summary>Quy tắc người dùng vi phạm. Quản trị (is_admin) có mọi quyền nên vi phạm mọi quy tắc đang bật.</summary>
    public static List<SodConflict> Evaluate(bool isAdmin, IEnumerable<string> perms, IEnumerable<(string Code, string Name, string PermA, string PermB, string? Risk)> rules)
    {
        var set = new HashSet<string>(perms, StringComparer.Ordinal);
        return rules.Where(r => isAdmin || (set.Contains(r.PermA) && set.Contains(r.PermB)))
            .Select(r => new SodConflict(r.Code, r.Name, r.PermA, r.PermB, r.Risk)).ToList();
    }

    public static string? Validate(string? code, string? name, string? permA, string? permB, IReadOnlyCollection<string> knownPerms)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Trim().Length > 20) throw new ErpException("Mã quy tắc 1–20 ký tự.");
        if (string.IsNullOrWhiteSpace(name)) throw new ErpException("Nhập tên quy tắc.");
        if (permA is null || !knownPerms.Contains(permA) || permB is null || !knownPerms.Contains(permB)) throw new ErpException("Chọn hai quyền trong danh sách quyền.");
        if (permA == permB) throw new ErpException("Hai quyền của quy tắc phải khác nhau.");
        return null;
    }
}
