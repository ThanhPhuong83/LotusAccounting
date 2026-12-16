namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Đo chất lượng chứng từ agent lập (261): người dùng có phải sửa nội dung kế toán không. Chỉ tính các trường quyết định bút toán, thuế, kho, công nợ;
/// diễn giải, trạng thái, giá vốn và các số phần mềm tự tính lại không tính là sửa.
/// </summary>
public static class AgentQuality
{
    public const string Added = "Thêm, bớt dòng", Picked = "Đổi gợi ý trước khi lập";

    private static readonly HashSet<string> Header = ["voucher_date", "posting_date", "partner_id", "header_account", "bank_account_id", "currency", "exchange_rate", "invoice_series", "invoice_no", "invoice_date",
        "due_date"];
    private static readonly HashSet<string> Trade = ["item_id", "warehouse_id", "to_warehouse_id", "quantity", "unit_price", "discount_rate", "discount_amount", "vat_rate", "account", "job_id", "stat_code_id",
        "expense_item_id", "order_line_id"];
    private static readonly HashSet<string> Line = ["debit_account", "credit_account", "amount", "partner_id", "job_id", "vat_rate", "vat_base", "stat_code_id", "expense_item_id", "loan_id", "invoice_no"];

    /// <summary>Tên các trường người dùng đã sửa, từ nhật ký thay đổi của một chứng từ sau khi agent lập xong (nhiều lần lưu). Rỗng = giữ nguyên.</summary>
    /// <param name="trade">Chứng từ hàng hoá: bút toán (voucher_lines) do phần mềm dựng lại từ dòng hàng nên không xét.</param>
    public static List<string> Edits(IEnumerable<ChangeEntry> entries, bool trade)
    {
        var r = new HashSet<string>();
        foreach (var item in entries.GroupBy(e => e.TxId).SelectMany(ChangeLogRules.Collapse))
        {
            var fields = item.Table switch { "vouchers" => Header, "trade_lines" => Trade, "voucher_lines" when !trade => Line, _ => null };
            if (fields is null) continue;
            if (item.Table != "vouchers" && item.Op != "U") r.Add(Added);
            else if (item.Op == "U") foreach (var f in item.Fields.Where(f => fields.Contains(f.Field))) r.Add(ChangeLogRules.FieldLabel(f.Field));
        }
        return [.. r.Order(StringComparer.Ordinal)];
    }

    /// <summary>deleted: đã xoá hoặc huỷ; edited: đã sửa; kept: đã ghi sổ, không sửa; pending: còn nháp chưa ai sửa (chưa tính vào tỷ lệ).</summary>
    public static string State(bool gone, bool edited, bool posted) => gone ? "deleted" : edited ? "edited" : posted ? "kept" : "pending";

    /// <summary>Tỷ lệ giữ nguyên trên số đã xử lý, %; null = chưa có chứng từ nào xử lý xong.</summary>
    public static decimal? KeptPct(int kept, int edited, int deleted) => kept + edited + deleted == 0 ? null : decimal.Round(kept * 100m / (kept + edited + deleted), 1);
}
