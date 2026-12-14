using System.Globalization;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Công thức cột tự tính của báo cáo tự thiết kế (203): số, mã chỉ tiêu của nguồn số liệu, + − * /, ngoặc, dấu âm. Không có hàm, không có SQL — tính trên
/// các chỉ tiêu đã cộng ở mỗi dòng (nhóm / chi tiết / tổng cộng) như tỷ lệ, giá bình quân. Chia cho 0 → trống.
/// </summary>
public static class ReportFormula
{
    public const int MaxLength = 300;

    private abstract record Node;
    private sealed record Num(decimal V) : Node;
    private sealed record Ref(string Code) : Node;
    private sealed record Neg(Node X) : Node;
    private sealed record Bin(char Op, Node L, Node R) : Node;

    /// <summary>Phân tích công thức; mã chỉ tiêu phải thuộc <paramref name="codes"/>. Trả về hàm tính (null = không tính được, vd chia 0).</summary>
    public static Func<IReadOnlyDictionary<string, decimal>, decimal?> Compile(string expr, IReadOnlySet<string> codes)
    {
        var node = Parse(expr, codes);
        return v => Eval(node, v);
    }

    /// <summary>Các mã chỉ tiêu công thức dùng (đã kiểm hợp lệ).</summary>
    public static IReadOnlyList<string> References(string expr, IReadOnlySet<string> codes)
    {
        var list = new List<string>();
        void Walk(Node n)
        {
            switch (n)
            {
                case Ref r: if (!list.Contains(r.Code)) list.Add(r.Code); break;
                case Neg g: Walk(g.X); break;
                case Bin b: Walk(b.L); Walk(b.R); break;
            }
        }
        Walk(Parse(expr, codes));
        return list;
    }

    private static Node Parse(string expr, IReadOnlySet<string> codes)
    {
        var s = (expr ?? "").Trim();
        if (s.Length == 0) throw new ErpException("Nhập công thức.");
        if (s.Length > MaxLength) throw new ErpException($"Công thức tối đa {MaxLength} ký tự.");
        var p = new Parser(s, codes);
        var n = p.Expr(0);
        p.SkipWs();
        if (!p.End) throw new ErpException($"Công thức sai ở vị trí {p.Pos + 1}: \"{s[p.Pos..]}\".");
        if (!HasRef(n)) throw new ErpException("Công thức phải dùng ít nhất một chỉ tiêu.");
        return n;
    }

    private static bool HasRef(Node n) => n switch { Ref => true, Neg g => HasRef(g.X), Bin b => HasRef(b.L) || HasRef(b.R), _ => false };

    private sealed class Parser(string s, IReadOnlySet<string> codes)
    {
        public int Pos;
        private int _depth;
        public bool End => Pos >= s.Length;

        public void SkipWs() { while (Pos < s.Length && char.IsWhiteSpace(s[Pos])) Pos++; }

        public Node Expr(int level)
        {
            if (++_depth > 50) throw new ErpException("Công thức lồng ngoặc quá sâu.");
            var left = Term();
            while (true)
            {
                SkipWs();
                if (End || (s[Pos] != '+' && s[Pos] != '-')) break;
                var op = s[Pos++];
                left = new Bin(op, left, Term());
            }
            _depth--;
            return left;
        }

        private Node Term()
        {
            var left = Unary();
            while (true)
            {
                SkipWs();
                if (End || (s[Pos] != '*' && s[Pos] != '/')) break;
                var op = s[Pos++];
                left = new Bin(op, left, Unary());
            }
            return left;
        }

        private Node Unary()
        {
            SkipWs();
            if (!End && s[Pos] == '-') { Pos++; return new Neg(Unary()); }
            if (!End && s[Pos] == '+') { Pos++; return Unary(); }
            return Atom();
        }

        private Node Atom()
        {
            SkipWs();
            if (End) throw new ErpException("Công thức chưa hết (thiếu số / chỉ tiêu ở cuối).");
            var c = s[Pos];
            if (c == '(')
            {
                Pos++;
                var n = Expr(0);
                SkipWs();
                if (End || s[Pos] != ')') throw new ErpException("Công thức thiếu dấu đóng ngoặc.");
                Pos++;
                return n;
            }
            if (char.IsDigit(c) || c == '.')
            {
                var st = Pos;
                while (Pos < s.Length && (char.IsDigit(s[Pos]) || s[Pos] == '.')) Pos++;
                var t = s[st..Pos];
                if (!decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v))
                    throw new ErpException($"Số không hợp lệ trong công thức: {t} (dùng dấu chấm thập phân).");
                return new Num(v);
            }
            if (char.IsAsciiLetter(c) || c == '_')
            {
                var st = Pos;
                while (Pos < s.Length && (char.IsAsciiLetterOrDigit(s[Pos]) || s[Pos] == '_')) Pos++;
                var code = s[st..Pos].ToLowerInvariant();
                if (!codes.Contains(code))
                    throw new ErpException($"Chỉ tiêu \"{code}\" không có trong nguồn số liệu (dùng được: {string.Join(", ", codes.Order())}).");
                return new Ref(code);
            }
            throw new ErpException($"Ký tự không dùng được trong công thức: '{c}' (chỉ số, mã chỉ tiêu, + - * / và ngoặc).");
        }
    }

    private static decimal? Eval(Node n, IReadOnlyDictionary<string, decimal> v)
    {
        try
        {
            return n switch
            {
                Num x => x.V,
                Ref r => v.GetValueOrDefault(r.Code),
                Neg g => -Eval(g.X, v),
                Bin b => (Eval(b.L, v), Eval(b.R, v)) switch
                {
                    (null, _) or (_, null) => null,
                    var (l, r) => b.Op switch
                    {
                        '+' => l + r, '-' => l - r, '*' => l * r,
                        _ => r == 0 ? null : l / r,
                    },
                },
                _ => null,
            };
        }
        catch (OverflowException) { return null; }
    }
}
