using System.Globalization;
using System.Text.RegularExpressions;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Công thức báo cáo quản trị tự thiết kế: biểu thức + − × ÷, ngoặc, số, tham chiếu dòng [MÃ] và hàm lấy số liệu.
/// <list type="bullet">
/// <item>Sổ cái (đã loại bút toán kết chuyển cuối kỳ): PS(tk) phát sinh Nợ − Có; PSN(tk) phát sinh Nợ; PSC(tk) phát sinh Có; DK(tk) / CK(tk) số dư Nợ ròng
/// đầu / cuối kỳ; DKN / DKC / CKN / CKC dư Nợ / dư Có chi tiết theo đối tượng. TK là tiền tố ("642" gồm 6421…); "@" lọc TK đối ứng: PSC(111,112@131).</item>
/// <item>Hoá đơn bán (HD trừ hàng bán bị trả lại TL, đã ghi sổ): DSB() doanh số chưa thuế (VND), GVB() giá vốn, SLB() số lượng.</item>
/// <item>Bộ lọc sau dấu chấm phẩy: vv=mã vụ việc, dt=mã đối tượng, nhom=mã nhóm đối tượng, hang=mã hàng, nhomhang=mã nhóm hàng (nhiều mã cách dấu phẩy):
/// PS(642; vv=CT01), DSB(nhomhang=BIA; nhom=DAILY).</item>
/// </list>
/// </summary>
public static class MgmtFormula
{
    public static readonly string[] LedgerFns = ["PS", "PSN", "PSC", "DK", "CK", "DKN", "DKC", "CKN", "CKC"];
    public static readonly string[] TradeFns = ["DSB", "GVB", "SLB"];
    public static readonly string[] LedgerFilters = ["vv", "dt", "nhom"];
    public static readonly string[] TradeFilters = ["vv", "dt", "nhom", "hang", "nhomhang"];

    public sealed record Call(string Fn, string[] Accounts, string[] Contras, IReadOnlyDictionary<string, string[]> Filters)
    {
        public bool IsTrade => TradeFns.Contains(Fn);
        public bool UsesBalance => Fn.StartsWith("DK") || Fn.StartsWith("CK");
        public string[] Filter(string key) => Filters.TryGetValue(key, out var v) ? v : [];
    }

    public abstract record Node;
    private sealed record Num(decimal Value) : Node;
    private sealed record Ref(string Code) : Node;
    private sealed record Fn(Call Call) : Node;
    private sealed record Neg(Node X) : Node;
    private sealed record Bin(char Op, Node Left, Node Right) : Node;

    private static readonly Regex AccountRe = new(@"^\d{1,10}$", RegexOptions.Compiled);

    public static Node Parse(string text)
    {
        var p = new Parser(text);
        var node = p.Expr();
        p.SkipSpace();
        if (!p.End) throw new ErpException($"thừa ký tự \"{p.Rest}\".");
        return node;
    }

    /// <summary>Giá trị biểu thức; chia cho 0 = 0.</summary>
    public static decimal Eval(Node n, Func<string, decimal> refs, Func<Call, decimal> fn) => n switch
    {
        Num x => x.Value,
        Ref r => refs(r.Code),
        Fn f => fn(f.Call),
        Neg x => -Eval(x.X, refs, fn),
        Bin b => b.Op switch
        {
            '+' => Eval(b.Left, refs, fn) + Eval(b.Right, refs, fn),
            '-' => Eval(b.Left, refs, fn) - Eval(b.Right, refs, fn),
            '*' => Eval(b.Left, refs, fn) * Eval(b.Right, refs, fn),
            _ => Eval(b.Right, refs, fn) is var d && d == 0 ? 0 : Eval(b.Left, refs, fn) / d,
        },
        _ => 0,
    };

    public static IEnumerable<string> Refs(Node n) => n switch
    {
        Ref r => [r.Code],
        Neg x => Refs(x.X),
        Bin b => Refs(b.Left).Concat(Refs(b.Right)),
        _ => [],
    };

    public static IEnumerable<Call> Calls(Node n) => n switch
    {
        Fn f => [f.Call],
        Neg x => Calls(x.X),
        Bin b => Calls(b.Left).Concat(Calls(b.Right)),
        _ => [],
    };

    /// <summary>Đọc lời gọi hàm: "642,641@111; vv=CT01" → TK, TK đối ứng, bộ lọc.</summary>
    public static Call ParseCall(string fn, string raw)
    {
        var name = fn.ToUpperInvariant();
        var isTrade = TradeFns.Contains(name);
        if (!isTrade && !LedgerFns.Contains(name))
            throw new ErpException($"hàm {fn} không có (dùng {string.Join(", ", LedgerFns.Concat(TradeFns))}).");
        var parts = raw.Split(';', StringSplitOptions.TrimEntries);
        string[] accounts = [], contras = [];
        var filters = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            if (part.Length == 0) continue;
            if (!part.Contains('='))
            {
                if (i > 0) throw new ErpException($"{name}: phần \"{part}\" phải dạng khoá=giá trị (vv=, dt=, nhom=…).");
                if (isTrade) throw new ErpException($"{name} không nhận tài khoản — lọc bằng hang=, nhomhang=, dt=, nhom=, vv=.");
                var ac = part.Split('@');
                if (ac.Length > 2) throw new ErpException($"{name}: chỉ một dấu @ trước TK đối ứng.");
                accounts = Accounts(name, ac[0]);
                if (ac.Length == 2) contras = Accounts(name, ac[1]);
                if (contras.Length > 0 && name is "DK" or "CK" or "DKN" or "DKC" or "CKN" or "CKC")
                    throw new ErpException($"{name} là số dư, không lọc TK đối ứng.");
                continue;
            }
            var kv = part.Split('=', 2, StringSplitOptions.TrimEntries);
            var key = kv[0].ToLowerInvariant();
            var allowed = isTrade ? TradeFilters : LedgerFilters;
            if (!allowed.Contains(key)) throw new ErpException($"{name}: bộ lọc \"{kv[0]}\" không có (dùng {string.Join(", ", allowed)}).");
            var values = kv[1].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (values.Length == 0) throw new ErpException($"{name}: {key}= chưa có mã.");
            filters[key] = values;
        }
        if (!isTrade && accounts.Length == 0) throw new ErpException($"{name}( ) chưa có tài khoản, vd {name}(642).");
        return new Call(name, accounts, contras, filters);
    }

    private static string[] Accounts(string fn, string text)
    {
        var list = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        foreach (var a in list)
            if (!AccountRe.IsMatch(a)) throw new ErpException($"{fn}: \"{a}\" không phải số hiệu tài khoản.");
        return list;
    }

    private sealed class Parser(string s)
    {
        private int _i;
        public bool End => _i >= s.Length;
        public string Rest => s[_i..];

        public void SkipSpace() { while (_i < s.Length && char.IsWhiteSpace(s[_i])) _i++; }

        private char Peek() { SkipSpace(); return _i < s.Length ? s[_i] : '\0'; }

        public Node Expr()
        {
            var left = Term();
            while (Peek() is '+' or '-')
            {
                var op = s[_i++];
                left = new Bin(op, left, Term());
            }
            return left;
        }

        private Node Term()
        {
            var left = Factor();
            while (Peek() is '*' or '/' or '×' or '÷')
            {
                var op = s[_i++] switch { '×' => '*', '÷' => '/', var c => c };
                left = new Bin(op, left, Factor());
            }
            return left;
        }

        private Node Factor()
        {
            var c = Peek();
            if (c == '\0') throw new ErpException("công thức chưa đủ (thiếu số hạng ở cuối).");
            if (c is '-' or '+') { _i++; var f = Factor(); return c == '-' ? new Neg(f) : f; }
            if (c == '(')
            {
                _i++;
                var e = Expr();
                if (Peek() != ')') throw new ErpException("thiếu dấu đóng ngoặc \")\".");
                _i++;
                return e;
            }
            if (c == '[')
            {
                var end = s.IndexOf(']', _i);
                if (end < 0) throw new ErpException("thiếu \"]\" sau mã dòng.");
                var code = s[(_i + 1)..end].Trim();
                if (code.Length == 0) throw new ErpException("[ ] chưa có mã dòng.");
                _i = end + 1;
                return new Ref(code);
            }
            if (char.IsDigit(c))
            {
                var start = _i;
                while (_i < s.Length && (char.IsDigit(s[_i]) || s[_i] is '.' or ',')) _i++;
                var t = s[start.._i].Replace(',', '.');
                if (!decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)) throw new ErpException($"số \"{s[start.._i]}\" không hợp lệ.");
                return new Num(v);
            }
            if (char.IsLetter(c))
            {
                var start = _i;
                while (_i < s.Length && char.IsLetterOrDigit(s[_i])) _i++;
                var name = s[start.._i];
                if (Peek() != '(') throw new ErpException($"\"{name}\" phải viết dạng hàm {name}(…) hoặc tham chiếu dòng [{name}].");
                var close = s.IndexOf(')', _i);
                if (close < 0) throw new ErpException($"{name}( thiếu dấu đóng ngoặc.");
                var raw = s[(_i + 1)..close];
                _i = close + 1;
                return new Fn(ParseCall(name, raw));
            }
            throw new ErpException($"ký tự \"{c}\" không dùng được trong công thức.");
        }
    }
}

/// <summary>Mẫu báo cáo quản trị: kiểm mẫu, tính các dòng, chia cột theo kỳ, mẫu có sẵn.</summary>
public static class MgmtReportRules
{
    public static readonly string[] Formats = ["money", "percent", "number"];
    public static readonly string[] Modes = ["single", "compare", "months", "quarters", "jobs"];
    private static readonly Regex CodeRe = new(@"^[A-Za-z0-9_.\-]{1,30}$", RegexOptions.Compiled);

    public sealed record Row(string? Code, string Name, string? Formula, int Level = 0, bool Bold = false, string Format = "money");

    /// <summary>Lỗi của mẫu (mỗi lỗi một câu có số dòng); rỗng = hợp lệ.</summary>
    public static List<string> Validate(IReadOnlyList<Row> rows)
    {
        var errors = new List<string>();
        if (rows.Count is < 1 or > 500) { errors.Add("Mẫu có từ 1 đến 500 dòng."); return errors; }
        var codes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var parsed = new Dictionary<int, MgmtFormula.Node>();
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var no = $"Dòng {i + 1}";
            if (string.IsNullOrWhiteSpace(r.Name)) errors.Add($"{no}: chưa có tên chỉ tiêu.");
            else if (r.Name.Length > 300) errors.Add($"{no}: tên chỉ tiêu tối đa 300 ký tự.");
            if (!string.IsNullOrWhiteSpace(r.Code))
            {
                if (!CodeRe.IsMatch(r.Code.Trim())) errors.Add($"{no}: mã \"{r.Code}\" chỉ gồm chữ không dấu, số, _ . - (tối đa 30 ký tự).");
                else if (codes.TryGetValue(r.Code.Trim(), out var first)) errors.Add($"{no}: mã {r.Code} trùng dòng {first + 1}.");
                else codes[r.Code.Trim()] = i;
            }
            if (r.Level is < 0 or > 4) errors.Add($"{no}: cấp thụt lề từ 0 đến 4.");
            if (!Formats.Contains(r.Format)) errors.Add($"{no}: kiểu số phải là tiền, phần trăm hoặc số.");
            if (string.IsNullOrWhiteSpace(r.Formula)) continue;
            try { parsed[i] = MgmtFormula.Parse(r.Formula); }
            catch (ErpException e) { errors.Add($"{no} ({r.Code ?? r.Name}): {e.Message}"); }
        }
        foreach (var (i, node) in parsed)
            foreach (var code in MgmtFormula.Refs(node).Distinct(StringComparer.OrdinalIgnoreCase))
                if (!codes.ContainsKey(code)) errors.Add($"Dòng {i + 1}: [{code}] không có dòng nào mang mã này.");
        if (errors.Count > 0) return errors;
        // Vòng tham chiếu.
        var state = new Dictionary<int, int>();
        bool Cycle(int i)
        {
            if (state.GetValueOrDefault(i) == 1) return true;
            if (state.GetValueOrDefault(i) == 2 || !parsed.TryGetValue(i, out var node)) return false;
            state[i] = 1;
            foreach (var code in MgmtFormula.Refs(node))
                if (Cycle(codes[code])) return true;
            state[i] = 2;
            return false;
        }
        foreach (var i in parsed.Keys)
            if (Cycle(i)) { errors.Add($"Dòng {i + 1} ({rows[i].Code}): công thức tham chiếu vòng (dòng này tự dẫn về chính nó)."); break; }
        return errors;
    }

    /// <summary>Giá trị từng dòng (null = dòng tiêu đề không công thức) với một nguồn số liệu (một cột).</summary>
    public static decimal?[] Evaluate(IReadOnlyList<Row> rows, Func<MgmtFormula.Call, decimal> fn)
    {
        var nodes = rows.Select(r => string.IsNullOrWhiteSpace(r.Formula) ? null : MgmtFormula.Parse(r.Formula)).ToArray();
        var byCode = rows.Select((r, i) => (r, i)).Where(x => !string.IsNullOrWhiteSpace(x.r.Code))
            .ToDictionary(x => x.r.Code!.Trim(), x => x.i, StringComparer.OrdinalIgnoreCase);
        var memo = new decimal?[rows.Count];
        var done = new bool[rows.Count];
        decimal? Value(int i)
        {
            if (done[i]) return memo[i];
            memo[i] = nodes[i] is { } n ? MgmtFormula.Eval(n, code => Value(byCode[code]) ?? 0, fn) : null;
            done[i] = true;
            return memo[i];
        }
        return rows.Select((_, i) => Value(i)).ToArray();
    }

    public sealed record Period(string Key, string Label, DateTime From, DateTime To);

    /// <summary>Kỳ trước cùng độ dài: trọn tháng thì lùi đúng số tháng, còn lại lùi số ngày.</summary>
    public static (DateTime From, DateTime To) Previous(DateTime from, DateTime to)
    {
        if (from.Day == 1 && to.AddDays(1).Day == 1)
        {
            var months = (to.Year - from.Year) * 12 + to.Month - from.Month + 1;
            var f = from.AddMonths(-months);
            return (f, f.AddMonths(months).AddDays(-1));
        }
        var days = (to - from).Days + 1;
        return (from.AddDays(-days), from.AddDays(-1));
    }

    static string D(DateTime d) => d.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture);

    /// <summary>Các cột kỳ của báo cáo; tháng / quý: thêm cột "Cả kỳ" tính trên toàn khoảng (số dư, tỷ lệ tính lại, không cộng dồn).</summary>
    public static List<Period> Periods(string mode, DateTime from, DateTime to)
    {
        if (to < from) throw new ErpException("Từ ngày phải nhỏ hơn hoặc bằng đến ngày.");
        var whole = new Period("all", $"{D(from)} – {D(to)}", from, to);
        switch (mode)
        {
            case "single" or "jobs":
                return [whole with { Label = "Kỳ này" }];
            case "compare":
            {
                var (pf, pt) = Previous(from, to);
                return [whole with { Label = $"Kỳ này ({D(from)} – {D(to)})" }, new Period("prev", $"Kỳ trước ({D(pf)} – {D(pt)})", pf, pt)];
            }
            case "months" or "quarters":
            {
                var step = mode == "months" ? 1 : 3;
                var start = new DateTime(from.Year, mode == "months" ? from.Month : (from.Month - 1) / 3 * 3 + 1, 1);
                var list = new List<Period>();
                for (var s = start; s <= to; s = s.AddMonths(step))
                {
                    var e = s.AddMonths(step).AddDays(-1);
                    var pf = s < from ? from : s;
                    var pt = e > to ? to : e;
                    var label = mode == "months" ? $"T{s.Month:00}/{s.Year}" : $"Q{(s.Month - 1) / 3 + 1}/{s.Year}";
                    list.Add(new Period($"p{list.Count}", label, pf, pt));
                    if (list.Count > (mode == "months" ? 24 : 12))
                        throw new ErpException(mode == "months" ? "Xem theo tháng tối đa 24 tháng." : "Xem theo quý tối đa 12 quý.");
                }
                list.Add(whole with { Label = "Cả kỳ" });
                return list;
            }
            default:
                throw new ErpException("Cách xem không hợp lệ (một kỳ, so sánh kỳ trước, từng tháng, từng quý, theo vụ việc).");
        }
    }

    /// <summary>Thay đổi so với kỳ trước (%): (này − trước) / |trước| × 100; kỳ trước 0 → null.</summary>
    public static decimal? ChangePct(decimal? current, decimal? previous)
        => current is decimal c && previous is decimal p && p != 0 ? decimal.Round((c - p) / Math.Abs(p) * 100, 2, MidpointRounding.AwayFromZero) : null;

    public sealed record Sample(string Key, string Code, string Name, string Description, Row[] Rows);

    public static readonly Sample[] Samples =
    [
        new("kqkd", "KQKD-QT", "Kết quả kinh doanh quản trị",
            "Doanh thu thuần → lãi gộp, tỷ suất lãi gộp, chi phí bán hàng / quản lý theo khoản mục, lợi nhuận trước và sau thuế, tỷ suất lợi nhuận.",
        [
            new("DT", "Doanh thu thuần bán hàng và cung cấp dịch vụ", "-PS(511) - PS(521)", 0, true),
            new("GV", "Giá vốn hàng bán", "PS(632)"),
            new("LG", "Lợi nhuận gộp", "[DT] - [GV]", 0, true),
            new("TSLG", "Tỷ suất lợi nhuận gộp (%)", "[LG] / [DT] * 100", 1, false, "percent"),
            new("CPBH", "Chi phí bán hàng", "PS(641)"),
            new("CPQL", "Chi phí quản lý doanh nghiệp", "PS(642)"),
            new("QL1", "Chi phí nhân viên quản lý", "PS(6421)", 1),
            new("QL2", "Chi phí vật liệu, đồ dùng văn phòng", "PS(6422,6423)", 1),
            new("QL3", "Chi phí khấu hao tài sản", "PS(6424)", 1),
            new("QL4", "Thuế, phí, lệ phí và dự phòng", "PS(6425,6426)", 1),
            new("QL5", "Chi phí dịch vụ mua ngoài", "PS(6427)", 1),
            new("QL6", "Chi phí bằng tiền khác", "PS(6428)", 1),
            new("LKD", "Lợi nhuận từ hoạt động kinh doanh chính", "[LG] - [CPBH] - [CPQL]", 0, true),
            new("DTTC", "Doanh thu hoạt động tài chính", "-PS(515)"),
            new("CPTC", "Chi phí tài chính (lãi vay, chênh lệch tỷ giá…)", "PS(635)"),
            new("TNK", "Thu nhập khác", "-PS(711)"),
            new("CPK", "Chi phí khác", "PS(811)"),
            new("LNTT", "Lợi nhuận trước thuế", "[LKD] + [DTTC] - [CPTC] + [TNK] - [CPK]", 0, true),
            new("TNDN", "Chi phí thuế thu nhập doanh nghiệp", "PS(821)"),
            new("LNST", "Lợi nhuận sau thuế", "[LNTT] - [TNDN]", 0, true),
            new("TSLN", "Tỷ suất lợi nhuận sau thuế trên doanh thu (%)", "[LNST] / [DT] * 100", 1, false, "percent"),
        ]),
        new("tien-cong-no", "TIEN-CN", "Tiền và công nợ",
            "Tiền đầu / cuối kỳ, các dòng thu chi chính theo TK đối ứng, phải thu khách hàng và phải trả nhà cung cấp cuối kỳ.",
        [
            new("TDK", "Tiền và tương đương tiền đầu kỳ", "DK(111,112,113)", 0, true),
            new(null, "Thu, chi trong kỳ", null, 0, true),
            new("THUKH", "Thu tiền từ khách hàng", "PSN(111,112@131)", 1),
            new("THUVAY", "Tiền vay nhận được", "PSN(111,112@341)", 1),
            new("CHINCC", "Chi trả nhà cung cấp", "PSC(111,112@331)", 1),
            new("CHILUONG", "Chi trả người lao động", "PSC(111,112@334)", 1),
            new("CHITHUE", "Nộp thuế và các khoản cho Nhà nước", "PSC(111,112@333)", 1),
            new("TRAVAY", "Trả nợ gốc vay", "PSC(111,112@341)", 1),
            new("TCK", "Tiền và tương đương tiền cuối kỳ", "CK(111,112,113)", 0, true),
            new(null, "Công nợ cuối kỳ", null, 0, true),
            new("PTKH", "Phải thu khách hàng", "CKN(131)", 1),
            new("KHTT", "Khách hàng trả trước", "CKC(131)", 1),
            new("PTNCC", "Phải trả nhà cung cấp", "CKC(331)", 1),
            new("TTNCC", "Trả trước cho nhà cung cấp", "CKN(331)", 1),
            new("VAY", "Dư nợ vay", "-CK(341)", 1),
        ]),
        new("vu-viec", "KQ-VV", "Kết quả theo vụ việc / công trình",
            "Doanh thu, giá vốn, chi phí và lãi lỗ từng vụ việc — xem bằng cách \"Theo vụ việc\" để mỗi vụ việc một cột.",
        [
            new("DT", "Doanh thu", "-PS(511) - PS(521)", 0, true),
            new("GV", "Giá vốn", "PS(632)"),
            new("LG", "Lãi gộp", "[DT] - [GV]", 0, true),
            new("CPBH", "Chi phí bán hàng", "PS(641)"),
            new("CPQL", "Chi phí quản lý", "PS(642)"),
            new("KQ", "Lãi (lỗ)", "[LG] - [CPBH] - [CPQL]", 0, true),
            new("TS", "Tỷ suất lãi trên doanh thu (%)", "[KQ] / [DT] * 100", 1, false, "percent"),
        ]),
        new("nhom-hang", "DT-NH", "Doanh số, lãi gộp theo hàng hoá",
            "Từ hoá đơn bán (trừ hàng bán bị trả lại): doanh số, giá vốn, lãi gộp — thêm dòng DSB(nhomhang=MÃ) cho từng nhóm hàng cần xem.",
        [
            new("SL", "Số lượng bán", "SLB()", 0, false, "number"),
            new("DS", "Doanh số bán (chưa thuế)", "DSB()", 0, true),
            new("GV", "Giá vốn hàng bán", "GVB()"),
            new("LG", "Lãi gộp", "[DS] - [GV]", 0, true),
            new("TS", "Tỷ suất lãi gộp (%)", "[LG] / [DS] * 100", 1, false, "percent"),
        ]),
    ];
}
