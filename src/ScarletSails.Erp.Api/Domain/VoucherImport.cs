namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Nhập chứng từ thu / chi / báo có / báo nợ / phiếu kế toán từ Excel: mỗi dòng Excel là một dòng hạch toán; các dòng cùng loại + cùng số chứng từ
/// gộp thành một chứng từ nhiều dòng, dòng để trống số là một chứng từ riêng (số tự cấp).
/// </summary>
public static class VoucherImport
{
    public static readonly string[] Types = ["PT", "PC", "BC", "BN", "PK"];

    public sealed record Row(
        int RowNo, string Type, string? No, DateTime Date, DateTime? PostingDate, string? PartnerCode, string? Contact, string? Description,
        string? Debit, string? Credit, decimal Amount, string? Bank, string? JobCode, string? Currency, decimal? Rate, decimal? VatRate, decimal? VatBase, string? ExpenseItemCode = null, string? StatCode = null);

    public sealed record Group(string Type, string? No, List<Row> Rows)
    {
        public Row First => Rows[0];
        public string RowsLabel => Rows.Count == 1 ? $"{First.RowNo}" : $"{First.RowNo}–{Rows[^1].RowNo}";
    }

    /// <summary>Loại chứng từ từ mã (PT…) hoặc tên tiếng Việt có / không dấu.</summary>
    public static string? TypeOf(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var t = ImportRules.Plain(raw).Replace("giay ", "").Replace("phieu ", "").Trim();
        if (Types.Contains(t.ToUpperInvariant())) return t.ToUpperInvariant();
        return t switch
        {
            "thu" or "thu tien" or "thu tien mat" => "PT",
            "chi" or "chi tien" or "chi tien mat" => "PC",
            "bao co" or "bao co ngan hang" or "thu ngan hang" or "thu tien gui" => "BC",
            "bao no" or "bao no ngan hang" or "uy nhiem chi" or "chi ngan hang" or "chi tien gui" => "BN",
            "ke toan" or "but toan" or "chung tu khac" or "khac" => "PK",
            _ => null,
        };
    }

    /// <summary>Gộp dòng: cùng loại + cùng số (không phân biệt hoa thường) = một chứng từ, theo thứ tự xuất hiện; số trống = chứng từ riêng.</summary>
    public static List<Group> GroupRows(IEnumerable<Row> rows)
    {
        var result = new List<Group>();
        var byKey = new Dictionary<string, Group>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows)
        {
            var no = string.IsNullOrWhiteSpace(r.No) ? null : r.No.Trim();
            if (no is null)
            {
                result.Add(new Group(r.Type, null, [r]));
                continue;
            }
            var key = r.Type + "|" + no;
            if (byKey.TryGetValue(key, out var g)) g.Rows.Add(r);
            else
            {
                g = new Group(r.Type, no, [r]);
                byKey[key] = g;
                result.Add(g);
            }
        }
        return result;
    }

    /// <summary>Phía TK tiền của chứng từ: thu ghi Nợ, chi ghi Có; phiếu kế toán không có.</summary>
    public static bool CashOnDebit(string type) => type is "PT" or "BC";

    /// <summary>TK tiền ghi trên các dòng (cột TK Nợ của phiếu thu / báo có, TK Có của phiếu chi / báo nợ) — null nếu để trống hết.</summary>
    public static string? CashAccount(Group g)
        => g.Type == "PK" ? null : g.Rows.Select(r => CashOnDebit(g.Type) ? r.Debit : r.Credit).FirstOrDefault(a => !string.IsNullOrWhiteSpace(a))?.Trim();

    /// <summary>Kiểm các dòng cùng một chứng từ có thống nhất phần đầu phiếu; trả câu lỗi hoặc null.</summary>
    public static string? HeaderProblem(Group g)
    {
        var f = g.First;
        foreach (var r in g.Rows.Skip(1))
        {
            if (r.Date != f.Date) return $"Các dòng cùng số chứng từ {g.No} phải cùng ngày chứng từ (dòng {r.RowNo} khác dòng {f.RowNo}).";
            if (r.PostingDate is not null && f.PostingDate is not null && r.PostingDate != f.PostingDate)
                return $"Các dòng cùng số chứng từ {g.No} phải cùng ngày hạch toán.";
            if (!SameOrBlank(r.Bank, f.Bank)) return $"Các dòng cùng số chứng từ {g.No} phải cùng tài khoản ngân hàng.";
            if (!string.Equals(Cur(r.Currency), Cur(f.Currency), StringComparison.OrdinalIgnoreCase)) return $"Các dòng cùng số chứng từ {g.No} phải cùng loại tiền.";
            if (r.Rate is not null && f.Rate is not null && r.Rate != f.Rate) return $"Các dòng cùng số chứng từ {g.No} phải cùng tỷ giá.";
        }
        if (g.Type != "PK")
        {
            var cash = g.Rows.Select(r => CashOnDebit(g.Type) ? r.Debit : r.Credit).Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a!.Trim()).Distinct().ToList();
            var side = CashOnDebit(g.Type) ? "TK Nợ" : "TK Có";
            var name = TypeName(g.Type);
            if (cash.Count > 1) return $"{name} {g.No}: các dòng ghi {side} khác nhau ({string.Join(", ", cash)}) — một phiếu chỉ một TK tiền.";
            var prefix = g.Type is "PT" or "PC" ? "111" : "112";
            if (cash.Count == 1 && !cash[0].StartsWith(prefix, StringComparison.Ordinal))
                return $"{name}: {side} phải là TK {(prefix == "111" ? "tiền mặt" : "tiền gửi ngân hàng")} {prefix}x (đang ghi {cash[0]}) — " +
                       (CashOnDebit(g.Type) ? "thu tiền ghi Nợ TK tiền, Có TK đối ứng." : "chi tiền ghi Có TK tiền, Nợ TK đối ứng.");
            foreach (var r in g.Rows)
            {
                var contra = CashOnDebit(g.Type) ? r.Credit : r.Debit;
                if (string.IsNullOrWhiteSpace(contra))
                    return $"Dòng {r.RowNo}: {name} cần {(CashOnDebit(g.Type) ? "TK Có" : "TK Nợ")} (TK đối ứng với tiền).";
            }
        }
        else
        {
            foreach (var r in g.Rows)
                if (string.IsNullOrWhiteSpace(r.Debit) || string.IsNullOrWhiteSpace(r.Credit))
                    return $"Dòng {r.RowNo}: phiếu kế toán cần cả TK Nợ và TK Có.";
        }
        return null;
    }

    public static string TypeName(string type) => type switch
    {
        "PT" => "Phiếu thu", "PC" => "Phiếu chi", "BC" => "Giấy báo có", "BN" => "Giấy báo nợ", _ => "Phiếu kế toán",
    };

    private static string Cur(string? c) => string.IsNullOrWhiteSpace(c) ? "VND" : c.Trim();

    private static bool SameOrBlank(string? a, string? b)
        => string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b) || string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
