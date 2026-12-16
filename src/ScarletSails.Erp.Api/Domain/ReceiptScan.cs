using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một chữ trên trang kèm vị trí (gốc toạ độ góc trên trái) và độ tin cậy 0–100.</summary>
public sealed record ScanWord(string Text, double X, double Y, double W, double H, double Conf = 100, int Page = 0)
{
    public double Right => X + W;
    public double Cx => X + W / 2;
    public double Cy => Y + H / 2;
}

/// <summary>Dòng hàng trên phiếu. ItemId: null = dò theo danh mục, 0 = người dùng bỏ mã tự ghép. Unsure: tên các ô nên soát lại.</summary>
public sealed class ScanLine
{
    public int Stt { get; set; }
    public string? Code { get; set; }
    public string? Name { get; set; }
    public string? Unit { get; set; }
    /// <summary>Số lượng theo chứng từ (cột 1 mẫu 01-VT); Quantity là số thực nhập.</summary>
    public decimal? QtyDoc { get; set; }
    public decimal? Quantity { get; set; }
    public decimal? Price { get; set; }
    public decimal? Amount { get; set; }
    public int? ItemId { get; set; }
    public string? LotNo { get; set; }
    public DateTime? ExpiryDate { get; set; }
    public int? BinId { get; set; }
    public List<string> Unsure { get; set; } = [];
}

/// <summary>Nội dung đọc được của một phiếu, cùng lựa chọn của người dùng khi soát.</summary>
public sealed class ScanDoc
{
    public string? DocNo { get; set; }
    public DateTime? DocDate { get; set; }
    public string? PartnerName { get; set; }
    public string? PartnerTax { get; set; }
    public string? Deliverer { get; set; }
    public string? Reference { get; set; }
    public string? WarehouseText { get; set; }
    public string? CreditAccount { get; set; }
    public decimal? Total { get; set; }
    public List<ScanLine> Lines { get; set; } = [];
    public List<string> Unsure { get; set; } = [];

    /// <summary>NK phiếu nhập kho; MH hoá đơn mua — hàng về trước, hoá đơn về sau.</summary>
    public string? Target { get; set; }
    public int? PartnerId { get; set; }
    public int? WarehouseId { get; set; }
    public string? HeaderAccount { get; set; }
    public string? Description { get; set; }
}

/// <summary>
/// Dựng lại phiếu nhập kho / phiếu giao hàng từ các chữ có vị trí (PDF có lớp chữ hoặc nhận dạng ảnh): tìm hàng tiêu đề bảng theo tên cột, chia cột theo khoảng trống
/// giữa các dòng số liệu, ghép tên hàng nhiều dòng, đối chiếu số lượng × đơn giá = thành tiền để chọn cách đọc số và đánh dấu ô cần soát.
/// </summary>
public static partial class ReceiptScanParser
{
    /// <summary>Dưới mức này thì ô bị đánh dấu nên soát.</summary>
    public const double MinConf = 75;

    private sealed class Row(List<ScanWord> words)
    {
        public List<ScanWord> Words { get; } = words;
        public double Cy => Words.Average(w => w.Cy);
        public double H => Words.Max(w => w.H);
        public string Norm => string.Join(' ', Words.Select(w => BankRecon.Norm(w.Text)).Where(t => t != ""));
    }

    private sealed class Col(string key, double left, double right)
    {
        public string Key { get; } = key;
        public double Left { get; set; } = left;
        public double Right { get; set; } = right;
        public double From { get; set; } = double.MinValue;
        public double To { get; set; } = double.MaxValue;
    }

    public static ScanDoc Parse(IEnumerable<ScanWord> input)
    {
        var doc = new ScanDoc();
        List<Col>? cols = null;
        foreach (var page in input.GroupBy(w => w.Page).OrderBy(g => g.Key))
        {
            var rows = Rows(page);
            var (start, end, found) = Header(rows);
            var firstPage = doc.Lines.Count == 0 && cols is null;
            if (firstPage) ReadFields(doc, start < 0 ? rows : rows.Take(start).ToList());
            if (found is not null) cols = found;
            if (cols is null) continue;
            ReadTable(doc, rows.Skip(start < 0 ? 0 : end).ToList(), cols);
        }
        for (var i = 0; i < doc.Lines.Count; i++) doc.Lines[i].Stt = i + 1;
        Check(doc);
        return doc;
    }

    /// <summary>Đối chiếu tổng các dòng với dòng Cộng trên phiếu; phiếu có thành tiền mà không đọc được dòng Cộng thì không có gì để đối chiếu đủ dòng → đánh dấu.</summary>
    public static void Check(ScanDoc doc)
    {
        if (doc.Total is null && doc.Lines.Count > 0 && !doc.Unsure.Contains("lines")) doc.Unsure.Add("lines");
        if (doc.Total is not decimal t || doc.Lines.Count == 0 || doc.Lines.Any(l => l.Amount is null)) return;
        if (Math.Abs(doc.Lines.Sum(l => l.Amount!.Value) - t) > Math.Max(1, doc.Lines.Count) && !doc.Unsure.Contains("total")) doc.Unsure.Add("total");
    }

    // ---------------- Hàng chữ ----------------

    private static IEnumerable<ScanWord> Clean(IEnumerable<ScanWord> words)
    {
        foreach (var w in words)
        {
            var t = w.Text.Trim().Trim('|', '[', ']', '{', '}', '_', '…', '¦').Trim();
            t = Dots().Replace(t, "");
            if (t == "" || (t != ":" && !t.Any(char.IsLetterOrDigit))) continue;
            var k = t.IndexOf(':');
            if (k > 0 && k < t.Length - 1 && !t.Contains("//"))   // "Số:PN01" dính liền → hai chữ
            {
                var cut = w.W * (k + 1) / t.Length;
                yield return w with { Text = t[..(k + 1)], W = cut };
                yield return w with { Text = t[(k + 1)..], X = w.X + cut, W = w.W - cut };
            }
            else yield return w with { Text = t };
        }
    }

    private static List<Row> Rows(IEnumerable<ScanWord> words)
    {
        var list = Clean(words).OrderBy(w => w.Cy).ToList();
        if (list.Count == 0) return [];
        var h = list.Select(w => w.H).Order().ElementAt(list.Count / 2);
        var rows = new List<List<ScanWord>>();
        foreach (var w in list)
        {
            var row = rows.Count == 0 ? null : rows[^1];
            if (row is not null && w.Cy - row.Average(x => x.Cy) <= h * 0.55) row.Add(w);
            else rows.Add([w]);
        }
        return rows.Select(r => new Row(r.OrderBy(w => w.X).ToList())).ToList();
    }

    // ---------------- Phần đầu phiếu ----------------

    /// <summary>Nhãn (bỏ dấu) → trường. Nhãn dài đứng trước nhãn ngắn. Colon: chỉ nhận khi có dấu hai chấm.</summary>
    private static readonly (string Label, string Field, bool Colon)[] Labels =
    [
        ("ho va ten nguoi giao hang", "deliverer", false), ("ho va ten nguoi giao", "deliverer", false), ("ho ten nguoi giao", "deliverer", false),
        ("nguoi giao hang", "deliverer", false), ("nguoi giao", "deliverer", false), ("nguoi van chuyen", "deliverer", false),
        ("don vi ban", "partner", false), ("don vi giao hang", "partner", false), ("nha cung cap", "partner", false), ("ben ban", "partner", false), ("ben giao", "partner", false),
        ("nguoi ban", "partner", false), ("ma so thue", "tax", false), ("mst", "tax", false),
        ("nhap tai kho", "warehouse", false), ("kho nhap", "warehouse", false), ("tai kho", "warehouse", false),
        ("so phieu", "no", false), ("so chung tu", "no", true), ("so", "no", true), ("co", "credit", true), ("no", "debit", true),
        ("dia diem", "skip", false), ("dia chi", "skip", false), ("dien thoai", "skip", false), ("mau so", "skip", false), ("ngay", "skip", false),
        ("don vi", "skip", true), ("bo phan", "skip", true), ("ly do", "skip", true), ("kinh gui", "skip", false),
    ];

    private static void ReadFields(ScanDoc doc, List<Row> rows)
    {
        var got = new Dictionary<string, string>();
        foreach (var row in rows)
        {
            var norm = row.Norm;
            var words = row.Words;
            if (norm.StartsWith("theo "))
            {
                doc.Reference ??= string.Join(' ', words.Select(w => w.Text));
                continue;
            }
            if (doc.DocDate is null && FindDate(norm) is DateTime d) doc.DocDate = d;
            for (var i = 0; i < words.Count;)
            {
                var (field, next) = LabelAt(words, i);
                if (field is null) { i++; continue; }
                var end = next;
                while (end < words.Count && LabelAt(words, end).Field is null && (end == next || words[end].X - words[end - 1].Right < row.H * 5)) end++;
                var value = words.GetRange(next, end - next);
                var text = string.Join(' ', value.Select(w => w.Text)).Trim(' ', ':', '.', ',');
                if (text != "" && field is not ("skip" or "debit") && got.TryAdd(field, text) && value.Min(w => w.Conf) < MinConf) doc.Unsure.Add(Json(field));
                i = Math.Max(end, i + 1);
            }
        }
        doc.DocNo = got.GetValueOrDefault("no");
        doc.Deliverer = got.GetValueOrDefault("deliverer");
        doc.PartnerName = got.GetValueOrDefault("partner");
        doc.WarehouseText = got.GetValueOrDefault("warehouse");
        if (got.TryGetValue("tax", out var tax) && Digits().Match(tax.Replace(" ", "")) is { Success: true } m) doc.PartnerTax = m.Value;
        if (got.TryGetValue("credit", out var credit) && Regex.Match(credit, @"^\d{3,6}") is { Success: true } c) doc.CreditAccount = c.Value;
        // Phiếu giao hàng của người bán: tên công ty ở đầu phiếu (không có nhãn) là người giao.
        if (doc.PartnerName is null && rows.Any(r => r.Norm.Contains("giao hang") || r.Norm.Contains("xuat kho"))
            && rows.FirstOrDefault(r => Regex.IsMatch(r.Norm, "^(cong ty|doanh nghiep|cua hang|ho kinh doanh|dntn|hop tac xa)\\b")) is { } top)
        {
            doc.PartnerName = string.Join(' ', top.Words.Select(w => w.Text));
            doc.Unsure.Add("partner_name");
        }
    }

    private static string Json(string field) => field switch
    {
        "no" => "doc_no", "partner" => "partner_name", "tax" => "partner_tax", "warehouse" => "warehouse_text", "credit" => "credit_account", _ => field,
    };

    private static (string? Field, int Next) LabelAt(List<ScanWord> words, int at)
    {
        foreach (var (label, field, colon) in Labels)
        {
            var parts = label.Split(' ');
            if (at + parts.Length > words.Count) continue;
            var ok = true;
            for (var k = 0; k < parts.Length && ok; k++) ok = BankRecon.Norm(words[at + k].Text) == parts[k];
            if (!ok) continue;
            var next = at + parts.Length;
            var has = words[next - 1].Text.EndsWith(':') || (next < words.Count && words[next].Text.StartsWith(':'));
            if (colon && !has) continue;
            if (next < words.Count && words[next].Text == ":") next++;
            return (field, next);
        }
        return (null, at);
    }

    private static DateTime? FindDate(string norm)
    {
        var m = Regex.Match(norm, @"ngay (\d{1,2}) (?:thang )?(\d{1,2}) (?:nam )?(\d{4})\b");
        if (!m.Success) m = Regex.Match(norm, @"\b(\d{1,2}) (\d{1,2}) (20\d{2})\b");
        if (!m.Success) return null;
        return DateTime.TryParseExact($"{m.Groups[1].Value}/{m.Groups[2].Value}/{m.Groups[3].Value}", "d/M/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    }

    // ---------------- Bảng hàng ----------------

    private static string? Anchor(List<ScanWord> words, int i)
    {
        var prev = i > 0 ? BankRecon.Norm(words[i - 1].Text) : "";
        return BankRecon.Norm(words[i].Text) switch
        {
            "stt" or "tt" => "stt",
            "ten" or "mathang" => "name",
            "ma" or "mvt" or "mahang" => "code",
            "dvt" or "dv" or "dvi" or "tinh" => "unit",
            "vi" when prev == "don" => "unit",
            "chung" => "doc",
            "thuc" => "qty",
            "sl" or "luong" => "any",
            "gia" => "price",
            "tien" => "amount",
            _ => null,
        };
    }

    private static (int Start, int End, List<Col>? Cols) Header(List<Row> rows)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            if (Anchors(rows[i]).Select(a => a.Key).Distinct().Count() < 2 || HasLabel(rows[i])) continue;
            var found = new Dictionary<string, Col>();
            var j = i;
            // Tiêu đề có thể bắt đầu ở hàng trên (cột gộp "Số lượng") và xuống tới 5 hàng.
            for (var s = i; s < Math.Min(rows.Count, i + 5) && !IsData(rows[s]) && !IsIndex(rows[s]); s++, j = s)
            {
                if (s > i && (rows[s].Cy - rows[s - 1].Cy > rows[s].H * 4 || HasLabel(rows[s]))) break;
                foreach (var (key, w) in Anchors(rows[s]))
                    if (found.TryGetValue(key, out var c)) { c.Left = Math.Min(c.Left, w.X); c.Right = Math.Max(c.Right, w.Right); }
                    else found[key] = new Col(key, w.X, w.Right);
            }
            if (i > 0 && !HasLabel(rows[i - 1]))
                foreach (var (key, w) in Anchors(rows[i - 1])) found.TryAdd(key, new Col(key, w.X, w.Right));
            if (found.TryGetValue("any", out var any))
            {
                found.Remove("any");
                // Đọc được "Theo chứng từ" mà mất "Thực nhập" (hoặc ngược lại): cột còn lại đối xứng qua "Số lượng".
                var mid = (any.Left + any.Right) / 2;
                if (!found.ContainsKey("qty") && !found.ContainsKey("doc")) found["qty"] = new Col("qty", any.Left, any.Right);
                else if (!found.ContainsKey("qty")) { var d = found["doc"]; found["qty"] = new Col("qty", 2 * mid - d.Right, 2 * mid - d.Left); }
                else if (!found.ContainsKey("doc") && Math.Abs(mid - (found["qty"].Left + found["qty"].Right) / 2) > (any.Right - any.Left) / 2)
                { var q = found["qty"]; found["doc"] = new Col("doc", 2 * mid - q.Right, 2 * mid - q.Left); }
            }
            if (found.Count < 3 || !(found.ContainsKey("name") || found.ContainsKey("code")) || !found.ContainsKey("qty")) continue;
            return (i, j, found.Values.OrderBy(c => c.Left + c.Right).ToList());
        }
        // Tiêu đề không đọc được (chữ nhỏ, mờ) nhưng còn hàng ký hiệu cột A B C D 1 2 3 4 của mẫu 01-VT.
        for (var i = 0; i < rows.Count; i++)
            if (IndexCols(rows[i]) is { } cols) return (i, i + 1, cols);
        return (-1, 0, null);
    }

    private static List<Col>? IndexCols(Row r)
    {
        if (!IsIndex(r)) return null;
        string[] keys = ["stt", "name", "code", "unit", "doc", "qty", "price", "amount"];
        const string marks = "ABCD1234";
        var cols = new List<Col>();
        var at = 0;
        foreach (var w in r.Words)
        {
            var k = marks.IndexOf(char.ToUpperInvariant(w.Text[0] is 'l' or 'I' ? '1' : w.Text[0]), at);
            if (k < 0) continue;
            cols.Add(new Col(keys[k], w.X, w.Right));
            at = k + 1;
        }
        return cols.Count >= 6 && cols.Any(c => c.Key == "name") && cols.Any(c => c.Key == "qty") ? cols : null;
    }

    private static IEnumerable<(string Key, ScanWord Word)> Anchors(Row r)
    {
        for (var i = 0; i < r.Words.Count; i++)
            if (Anchor(r.Words, i) is string k) yield return (k, r.Words[i]);
    }

    /// <summary>Hàng có nhãn "Chữ:" (phần đầu / cuối phiếu). Dấu hai chấm đứng một mình là vết bẩn trên ảnh, không tính.</summary>
    private static bool HasLabel(Row r) => r.Words.Any(w => w.Text.EndsWith(':') && w.Text.Count(char.IsLetter) >= 2);

    /// <summary>Hàng ký hiệu cột "A B C D 1 2 3 4".</summary>
    private static bool IsIndex(Row r) => r.Words.Count >= 3 && r.Words.Count(w => w.Text.Length <= 2) >= r.Words.Count - 1 && r.Words.Count(w => w.Text.Any(char.IsLetter)) >= 2;

    private static bool IsData(Row r)
        => r.Words.Count >= 3 && Numbers(r.Words[^1].Text).Count > 0 && r.Words.Count(w => Numbers(w.Text).Count > 0) >= 2 && !IsIndex(r);

    private static bool IsTotal(Row r) => Regex.IsMatch(r.Norm, "^(?:[a-z] )?(cong|tong cong|tong so|tong tien|tong)\\b");

    private static void ReadTable(ScanDoc doc, List<Row> rows, List<Col> cols)
    {
        var body = new List<Row>();
        Row? total = null;
        foreach (var r in rows)
        {
            if (IsIndex(r)) continue;
            if (IsTotal(r)) { total = r; break; }
            if (Regex.IsMatch(r.Norm, "^(nguoi lap|thu kho|ke toan|bang chu|so chung tu goc|ngay \\d)") || HasLabel(r)) break;
            body.Add(r);
        }
        if (body.Count == 0) return;
        Split(cols, body);
        var cells = body.Select(r => cols.ToDictionary(c => c.Key, c => r.Words.Where(w => w.Cx >= c.From && w.Cx < c.To).ToList())).ToList();
        string Text(int i, string key) => cells[i].TryGetValue(key, out var ws) ? string.Join(' ', ws.Select(w => w.Text)) : "";
        bool HasNumber(int i) => new[] { "doc", "qty", "price", "amount" }.Any(k => Numbers(Text(i, k)).Count > 0);

        // Dòng có số thứ tự mà mất hết số liệu vẫn là một dòng hàng (để trống cho người dùng điền), không được lặng lẽ bỏ.
        static int? Seq(string t) => int.TryParse(t.Trim('.', ':', ')', ' '), NumberStyles.None, CultureInfo.InvariantCulture, out var v) && v is > 0 and < 1000 ? v : null;
        var anchors = Enumerable.Range(0, body.Count).Where(i => HasNumber(i) || Seq(Text(i, "stt")) is not null).ToList();
        if (anchors.Count == 0) return;
        // Dòng chỉ có chữ là phần xuống dòng của tên hàng gần nhất.
        var extra = anchors.ToDictionary(a => a, a => new List<int> { a });
        foreach (var i in Enumerable.Range(0, body.Count).Except(anchors))
        {
            var a = anchors.MinBy(x => Math.Abs(body[x].Cy - body[i].Cy));
            if (Math.Abs(body[a].Cy - body[i].Cy) <= Math.Max(body[a].H, body[i].H) * 2.6) extra[a].Add(i);
        }
        foreach (var a in anchors)
        {
            var parts = extra[a].Order().ToList();
            string? Join(string key) => string.Join(' ', parts.Select(p => Text(p, key)).Where(t => t != "")) is { Length: > 0 } t ? t : null;
            double Conf(string key) => parts.SelectMany(p => cells[p].GetValueOrDefault(key) ?? []).Select(w => w.Conf).DefaultIfEmpty(100).Min();
            var l = new ScanLine { Name = Join("name"), Code = Join("code")?.Replace(" ", ""), Unit = Join("unit") };
            l.QtyDoc = Numbers(Text(a, "doc")).FirstOrDefault();
            if (Numbers(Text(a, "doc")).Count == 0) l.QtyDoc = null;
            Reconcile(l, Numbers(Text(a, "qty")), Numbers(Text(a, "price")), Numbers(Text(a, "amount")), Math.Min(Conf("qty"), Math.Min(Conf("price"), Conf("amount"))));
            // Ô đơn giá có chữ mà không đọc ra số: để trống, không suy từ thành tiền (chữ dính nhau thì thành tiền cũng sai).
            if (Text(a, "price") != "" && Numbers(Text(a, "price")).Count == 0) l.Price = null;
            foreach (var (key, name) in new[] { ("name", "name"), ("code", "code"), ("unit", "unit") })
                if (Conf(key) < MinConf) l.Unsure.Add(name);
            if (l.Price is null && cols.Any(c => c.Key == "price") && !l.Unsure.Contains("price")) l.Unsure.Add("price");
            doc.Lines.Add(l);
        }
        // Số thứ tự lớn nhất đọc được nhiều hơn số dòng → đọc sót dòng.
        if (anchors.Select(a => Seq(Text(a, "stt"))).Max() is int last && last > doc.Lines.Count && last < doc.Lines.Count + 50 && !doc.Unsure.Contains("lines")) doc.Unsure.Add("lines");
        if (total is not null)
        {
            var c = cols.FirstOrDefault(x => x.Key == "amount");
            var t = c is null ? null : string.Join("", total.Words.Where(w => w.Cx >= c.From).Select(w => w.Text));
            if (t is not null && Numbers(t) is { Count: > 0 } n) doc.Total = n[0];
        }
    }

    /// <summary>Ranh giới hai cột liền nhau: khoảng trống (không chữ nào của số liệu đè lên) giữa hai tiêu đề.</summary>
    private static void Split(List<Col> cols, List<Row> body)
    {
        for (var i = 0; i + 1 < cols.Count; i++)
        {
            var (a, b) = (cols[i], cols[i + 1]);
            double from = Math.Min(a.Right, b.Left), to = Math.Max(a.Right, b.Left);
            // Số căn phải / tên căn trái có thể lấn sang phần trống của tiêu đề bên cạnh: tìm rộng thêm tới giữa mỗi tiêu đề.
            if (a.Key != "name") from = Math.Min(from, (a.Left + a.Right) / 2);
            if (b.Key != "name") to = Math.Max(to, (b.Left + b.Right) / 2);
            const int steps = 120;
            var step = Math.Max((to - from) / steps, 0.01);
            var cover = Enumerable.Range(0, steps + 1).Select(k => from + k * step)
                .Select(x => body.Count(r => r.Words.Any(w => w.X < x && w.Right > x))).ToArray();
            var min = cover.Min();
            var runs = new List<(int From, int To)>();
            for (var k = 0; k <= steps; k++)
                if (cover[k] == min) { if (k > 0 && cover[k - 1] == min) runs[^1] = (runs[^1].From, k); else runs.Add((k, k)); }
            // Phiếu ít dòng có nhiều khoảng trống: số căn phải nằm lệch khỏi tiêu đề. Hai số riêng trên một dòng không thể cùng một cột — khoảng nào gây dồn số thì loại trước.
            var limit = i + 2 < cols.Count ? ((b.Left + b.Right) / 2 + (cols[i + 2].Left + cols[i + 2].Right) / 2) / 2 : double.MaxValue;
            int Crowded((int From, int To) r)
            {
                var x = from + (r.From + r.To) / 2.0 * step;
                return body.Sum(row => Math.Max(0, Count(row, a.From, x) - 1) + Math.Max(0, Count(row, x, limit) - 1));
            }
            static int Count(Row row, double lo, double hi) => row.Words.Count(w => w.Cx >= lo && w.Cx < hi && Numbers(w.Text).Count > 0);
            var best = a.Key == "stt" ? runs[0] : a.Key == "name"
                ? runs.OrderByDescending(r => body.Count(row => row.Words.Any(w => w.Cx >= from + (r.From + r.To) / 2.0 * step && w.Cx < limit))).ThenByDescending(r => r.From).First() : runs.OrderBy(Crowded).ThenByDescending(r => r.To - r.From).First();
            a.To = b.From = from + (best.From + best.To) / 2.0 * step;
        }
    }

    // ---------------- Số ----------------

    /// <summary>
    /// Các cách đọc một số viết trên phiếu, cách hay gặp trước: dấu chấm ngăn nghìn, dấu phẩy thập phân; viết ngược lại cũng nhận. Một dấu theo sau là đúng 3 chữ số thì có hai cách
    /// đọc (1.250 = 1250 hoặc 1,25).
    /// </summary>
    public static List<decimal> Numbers(string? text)
    {
        var s = (text ?? "").Replace(" ", "").Trim('|', '.', ',', ':', ';', '-', '\'', '`');
        if (s == "") return [];
        if (s.Count(char.IsDigit) * 2 >= s.Count(char.IsLetterOrDigit))
            s = s.Replace('O', '0').Replace('o', '0').Replace('l', '1').Replace('I', '1').Replace('|', '1');
        if (!Regex.IsMatch(s, @"^\d[\d.,]*$") || s.Length > 20) return [];
        static decimal? P(string t) => decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) ? v : null;
        var list = new List<decimal?>();
        int dot = s.LastIndexOf('.'), comma = s.LastIndexOf(',');
        if (dot < 0 && comma < 0) list.Add(P(s));
        else if (dot >= 0 && comma >= 0)
        {
            var (dec, sep) = dot > comma ? ('.', ',') : (',', '.');
            list.Add(P(s.Replace(sep.ToString(), "").Replace(dec, '.')));
        }
        else
        {
            var sep = dot >= 0 ? '.' : ',';
            var groups = s.Split(sep);
            var thousands = groups.Skip(1).All(g => g.Length == 3) && groups[0].Length <= 3 && groups[0] != "0";
            if (thousands) list.Add(P(string.Concat(groups)));
            if (groups.Length == 2) list.Add(P(groups[0] + "." + groups[1]));
        }
        return list.Where(v => v is not null).Select(v => v!.Value).Distinct().ToList();
    }

    /// <summary>Chọn cách đọc khớp số lượng × đơn giá = thành tiền; không khớp thì lấy cách đầu và đánh dấu soát.</summary>
    public static void Reconcile(ScanLine l, List<decimal> qty, List<decimal> price, List<decimal> amount, double conf = 100)
    {
        var fits = (from q in qty.Index() from p in price.Index() from a in amount.Index()
                    where a.Item > 0 && Math.Abs(q.Item * p.Item - a.Item) <= Math.Max(0.5m, a.Item * 0.0005m)
                    orderby 2 * p.Index + 2 * a.Index + q.Index   // đơn giá, thành tiền thường viết chấm ngăn nghìn; số lượng mới hay có phần lẻ
                    select (Q: q.Item, P: p.Item, A: a.Item)).ToList();
        if (fits.Count > 0)
        {
            (l.Quantity, l.Price, l.Amount) = fits[0];   // ba số khớp nhau: tin được dù từng chữ nhận dạng kém
            if (fits.Count > 1) l.Unsure.AddRange(["quantity", "price"]);   // 1,250 × 20.000 = 25.000: hai cách đọc đều khớp
            return;
        }
        l.Quantity = qty.Count > 0 ? qty[0] : null;
        l.Price = price.Count > 0 ? price[0] : null;
        l.Amount = amount.Count > 0 ? amount[0] : null;
        if (l.Quantity is null) l.Unsure.Add("quantity");
        if (l.Quantity is > 0 && l.Price is not null && l.Amount is not null) l.Unsure.AddRange(["quantity", "price", "amount"]);
        else if (l.Quantity is decimal q0 and > 0 && l.Price is null && l.Amount is decimal a0) { l.Price = decimal.Round(a0 / q0, 2); l.Unsure.Add("price"); }
        else if (conf < MinConf || qty.Count > 1 || price.Count > 1)
        {
            if (!l.Unsure.Contains("quantity")) l.Unsure.Add("quantity");
            if (l.Price is not null) l.Unsure.Add("price");
        }
    }

    // ---------------- Trả lời của AI ----------------

    /// <summary>Đọc JSON mô hình AI trả về (có thể bọc trong ```); số liệu qua cùng phép đối chiếu như đọc tại chỗ. Không phải JSON đúng khuôn → null.</summary>
    public static ScanDoc? FromAi(string? text)
    {
        var s = text ?? "";
        int a = s.IndexOf('{'), b = s.LastIndexOf('}');
        if (a < 0 || b <= a) return null;
        try
        {
            using var j = JsonDocument.Parse(s[a..(b + 1)]);
            var r = j.RootElement;
            static string? S(JsonElement e, string k, int max = 300)
                => e.TryGetProperty(k, out var v) && v.ValueKind is JsonValueKind.String or JsonValueKind.Number && v.ToString().Trim() is { Length: > 0 } t ? t[..Math.Min(t.Length, max)] : null;
            static decimal? N(JsonElement e, string k) => e.TryGetProperty(k, out var v)
                ? v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var d) ? d : v.ValueKind == JsonValueKind.String ? Numbers(v.GetString()).Cast<decimal?>().FirstOrDefault() : null : null;
            static List<string> U(JsonElement e, string[] allowed) => e.TryGetProperty("unsure", out var v) && v.ValueKind == JsonValueKind.Array
                ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).Where(allowed.Contains).Distinct().ToList() : [];
            var doc = new ScanDoc
            {
                DocNo = S(r, "doc_no", 50), PartnerName = S(r, "partner_name"), PartnerTax = S(r, "partner_tax", 20), Deliverer = S(r, "deliverer", 150), Reference = S(r, "reference"),
                WarehouseText = S(r, "warehouse", 200), CreditAccount = S(r, "credit_account", 20), Total = N(r, "total"),
                DocDate = DateTime.TryParseExact(S(r, "doc_date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null,
                Unsure = U(r, ["doc_no", "doc_date", "partner_name", "partner_tax", "deliverer", "credit_account", "total"]),
            };
            if (!r.TryGetProperty("lines", out var lines) || lines.ValueKind != JsonValueKind.Array) return null;
            foreach (var e in lines.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).Take(300))
            {
                var l = new ScanLine { Stt = doc.Lines.Count + 1, Code = S(e, "code", 40), Name = S(e, "name"), Unit = S(e, "unit", 30), QtyDoc = N(e, "qty_doc"),
                    Unsure = U(e, ["code", "name", "unit", "quantity", "price", "amount"]) };
                static List<decimal> L(decimal? v) => v is decimal x ? [x] : [];
                Reconcile(l, L(N(e, "quantity")), L(N(e, "price")), L(N(e, "amount")));
                l.Unsure = l.Unsure.Distinct().ToList();
                if (l.Name is not null || l.Code is not null || l.Quantity is not null) doc.Lines.Add(l);
            }
            Check(doc);
            return doc;
        }
        catch (JsonException) { return null; }
    }

    [GeneratedRegex(@"\.{3,}|…+|_{2,}")]
    private static partial Regex Dots();
    [GeneratedRegex(@"\d{10}(?:-?\d{3})?")]
    private static partial Regex Digits();
}
