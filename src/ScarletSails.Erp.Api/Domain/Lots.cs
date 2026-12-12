using System.Globalization;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Mẫu số lô tự sinh (159): tiền tố + phần ngày nhập + số tự tăng (đếm riêng theo tiền tố + phần ngày).</summary>
public static class LotNumbers
{
    public static readonly string[] DateParts = ["none", "yy", "yyyy", "yyMM", "yyyyMM", "yyMMdd"];

    public static void Validate(string prefix, string datePart, int digits)
    {
        if (prefix.Length > 10) throw new ErpException("Tiền tố số lô tối đa 10 ký tự.");
        if (prefix.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '/' or '.')))
            throw new ErpException("Tiền tố số lô chỉ gồm chữ không dấu, chữ số và - _ / .");
        if (!DateParts.Contains(datePart)) throw new ErpException("Phần ngày của số lô phải là: không có, yy, yyyy, yyMM, yyyyMM hoặc yyMMdd.");
        if (digits is < 2 or > 8) throw new ErpException("Số chữ số của phần tự tăng trong số lô từ 2 đến 8.");
    }

    /// <summary>Khoá bộ đếm: tiền tố + phần ngày theo ngày nhập.</summary>
    public static string Period(string prefix, string datePart, DateTime date)
        => prefix + (datePart == "none" ? "" : date.ToString(datePart, CultureInfo.InvariantCulture));

    public static string Format(string period, int seq, int digits) => period + seq.ToString(new string('0', digits), CultureInfo.InvariantCulture);

    public static string Sample(string prefix, string datePart, int digits) => Format(Period(prefix, datePart, DateTime.Today), 1, digits);

    /// <summary>Số lô ghi tay: bỏ khoảng trắng hai đầu, tối đa 60 ký tự; trống = null.</summary>
    public static string? Clean(string? lotNo, string row)
    {
        var s = string.IsNullOrWhiteSpace(lotNo) ? null : lotNo.Trim();
        if (s is { Length: > 60 }) throw new ErpException($"{row}: số lô tối đa 60 ký tự.");
        return s;
    }
}

/// <summary>Lô: dòng nhập (mua, nhập khác, hàng bán trả lại — kể cả thành phẩm, hàng lắp ráp) hoặc dòng tồn đầu kỳ.</summary>
public sealed record LotNode(long? LineId, int? OpeningId)
{
    public string Key => LineId is long l ? $"L{l}" : $"O{OpeningId}";
    public static LotNode Line(long id) => new(id, null);
    public static LotNode Opening(int id) => new(null, id);
}

/// <summary>Một lần xuất lô (đã ghi sổ): bán, giao hàng, xuất cho lệnh sản xuất / lắp ráp, xuất vào chi phí sản xuất (vụ việc), trả nhà cung cấp, chuyển kho, xuất khác.</summary>
public sealed record LotUse(long LineId, LotNode From, string Kind, long VoucherId, string VoucherType, string VoucherNo, int LineNo, DateTime Date,
    decimal Quantity, int? PartnerId, string? Ref);

/// <summary>Nối lô vào → lô ra: <paramref name="Kind"/> production (lệnh sản xuất), assembly (lệnh lắp ráp / tháo dỡ), job (chi phí sản xuất
/// tháng theo vụ việc — thành phẩm nhập không theo lần hoàn thành), return (hàng khách trả lại — cùng lô).</summary>
public sealed record LotLink(LotNode Parent, LotNode Child, string Kind, string? Via, long? UseLineId);

/// <summary>Hàng khách trả lại của một lần bán / giao: dòng hàng bán bị trả lại là một lô mới (cùng số lô).</summary>
public sealed record LotReturn(long SaleLineId, LotNode Returned, decimal Quantity);

/// <summary>Dữ liệu chứng từ cho truy xuất (cài bằng truy vấn CSDL; kiểm thử dùng đồ thị giả).</summary>
public interface ILotGraph
{
    /// <summary>Các lô cùng mặt hàng + số lô với các lô đã cho (gồm chính chúng).</summary>
    Task<IReadOnlyList<LotNode>> SameLotAsync(IReadOnlyCollection<LotNode> nodes);
    /// <summary>Các lần xuất (đã ghi sổ) chỉ ra các lô.</summary>
    Task<IReadOnlyList<LotUse>> UsesAsync(IReadOnlyCollection<LotNode> nodes);
    /// <summary>Lô ra từ các lần xuất cho sản xuất / lắp ráp / chi phí sản xuất.</summary>
    Task<IReadOnlyList<LotLink>> ProductsAsync(IReadOnlyCollection<LotUse> uses);
    /// <summary>Hàng khách trả lại theo các lần bán / giao hàng.</summary>
    Task<IReadOnlyList<LotReturn>> ReturnsAsync(IReadOnlyCollection<LotUse> sales);
    /// <summary>Lô vào của các lô (truy ngược): NVL của lệnh sản xuất, linh kiện lắp ráp, lô đã bán của hàng trả lại.</summary>
    Task<IReadOnlyList<LotLink>> ParentsAsync(IReadOnlyCollection<LotNode> nodes);
}

/// <summary>Kết quả truy xuất: lô (khoá → quan hệ, bậc), các lần xuất, các mối nối, hàng khách trả lại.</summary>
public sealed record LotTraceResult(Dictionary<string, (LotNode Node, string Relation, int Depth)> Nodes, List<LotUse> Uses, List<LotLink> Links,
    List<LotReturn> Returns, bool Truncated);

/// <summary>
/// Truy xuất lô (159). Xuôi: lô gốc (mọi dòng cùng số lô) → các lần xuất; xuất cho sản xuất / lắp ráp / chi phí sản xuất → lô thành phẩm (lặp tiếp);
/// bán / giao hàng → khách; khách trả lại → lô trả lại (lặp tiếp). Ngược: lô → lô NVL / linh kiện / lô đã bán (với hàng trả lại) → … → nhà cung cấp.
/// Giới hạn bậc và số lô để không chạy mãi khi dữ liệu vòng.
/// </summary>
public static class LotTrace
{
    public const int MaxDepth = 30;
    public const int MaxNodes = 5000;
    public static readonly string[] SaleKinds = ["sale", "delivery"];
    public static readonly string[] MakeKinds = ["production", "assembly", "subcontract", "job"];

    public static async Task<LotTraceResult> ForwardAsync(ILotGraph g, IReadOnlyCollection<LotNode> roots)
    {
        var nodes = new Dictionary<string, (LotNode Node, string Relation, int Depth)>();
        var uses = new List<LotUse>();
        var links = new List<LotLink>();
        var returns = new List<LotReturn>();
        var seenUse = new HashSet<long>();
        var truncated = false;
        var frontier = Add(await g.SameLotAsync(roots), "root", 0);
        for (var depth = 1; frontier.Count > 0; depth++)
        {
            if (depth > MaxDepth || nodes.Count >= MaxNodes) { truncated = true; break; }
            var u = (await g.UsesAsync(frontier)).Where(x => seenUse.Add(x.LineId)).ToList();
            uses.AddRange(u);
            var made = await g.ProductsAsync(u.Where(x => MakeKinds.Contains(x.Kind)).ToList());
            links.AddRange(made);
            var back = await g.ReturnsAsync(u.Where(x => SaleKinds.Contains(x.Kind)).ToList());
            returns.AddRange(back);
            var sold = u.ToDictionary(x => x.LineId);
            foreach (var r in back)
                if (sold.TryGetValue(r.SaleLineId, out var s)) links.Add(new LotLink(s.From, r.Returned, "return", s.VoucherNo, s.LineId));
            var derived = Add(await g.SameLotAsync(made.Select(l => l.Child).Where(n => !nodes.ContainsKey(n.Key)).DistinctBy(n => n.Key).ToList()), "derived", depth);
            var returned = Add(await g.SameLotAsync(back.Select(r => r.Returned).Where(n => !nodes.ContainsKey(n.Key)).DistinctBy(n => n.Key).ToList()), "returned", depth);
            frontier = [.. derived, .. returned];
        }
        return new LotTraceResult(nodes, uses, links.DistinctBy(l => (l.Parent.Key, l.Child.Key, l.Kind)).ToList(), returns, truncated);

        List<LotNode> Add(IEnumerable<LotNode> list, string relation, int depth)
        {
            var added = new List<LotNode>();
            foreach (var n in list)
                if (nodes.TryAdd(n.Key, (n, relation, depth))) added.Add(n);
            return added;
        }
    }

    public static async Task<LotTraceResult> BackwardAsync(ILotGraph g, IReadOnlyCollection<LotNode> roots)
    {
        var nodes = new Dictionary<string, (LotNode Node, string Relation, int Depth)>();
        var links = new List<LotLink>();
        var truncated = false;
        var frontier = new List<LotNode>();
        foreach (var n in await g.SameLotAsync(roots))
            if (nodes.TryAdd(n.Key, (n, "root", 0))) frontier.Add(n);
        for (var depth = 1; frontier.Count > 0; depth++)
        {
            if (depth > MaxDepth || nodes.Count >= MaxNodes) { truncated = true; break; }
            var parents = await g.ParentsAsync(frontier);
            links.AddRange(parents);
            var next = new List<LotNode>();
            foreach (var n in await g.SameLotAsync(parents.Select(p => p.Parent).Where(n => !nodes.ContainsKey(n.Key)).DistinctBy(n => n.Key).ToList()))
                if (nodes.TryAdd(n.Key, (n, "source", depth))) next.Add(n);
            frontier = next;
        }
        return new LotTraceResult(nodes, [], links.DistinctBy(l => (l.Parent.Key, l.Child.Key, l.Kind)).ToList(), [], truncated);
    }

    /// <summary>Khách đã nhận hàng của lô (bán / giao hàng) trừ số khách đã trả lại — theo từng lần bán.</summary>
    public static List<(LotUse Sale, decimal Returned)> Customers(LotTraceResult r)
    {
        var back = r.Returns.GroupBy(x => x.SaleLineId).ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));
        return r.Uses.Where(u => SaleKinds.Contains(u.Kind)).OrderBy(u => u.Date).ThenBy(u => u.VoucherNo)
            .Select(u => (u, back.GetValueOrDefault(u.LineId))).ToList();
    }
}

/// <summary>Hồ sơ thu hồi sản phẩm (159): trạng thái từng khách cần thu hồi, điều kiện đóng hồ sơ.</summary>
public static class RecallRules
{
    public static readonly string[] CustomerStatuses = ["pending", "notified", "returned", "closed"];

    public static string StatusName(string s) => s switch
    {
        "pending" => "Chưa liên hệ",
        "notified" => "Đã thông báo",
        "returned" => "Đã thu hồi",
        "closed" => "Không thu hồi được",
        _ => s,
    };

    /// <summary>Đã thông báo phải có ngày thông báo (không trước ngày lập hồ sơ); không thu hồi được phải ghi lý do.</summary>
    public static void ValidateCustomer(string status, DateTime? notifiedDate, string? note, DateTime recallDate)
    {
        if (!CustomerStatuses.Contains(status)) throw new ErpException("Trạng thái khách hàng phải là chưa liên hệ, đã thông báo, đã thu hồi hoặc không thu hồi được.");
        if (status is "notified" or "returned" && notifiedDate is null) throw new ErpException("Ghi ngày thông báo cho khách hàng.");
        if (notifiedDate is DateTime d && d.Date < recallDate.Date) throw new ErpException("Ngày thông báo không trước ngày lập hồ sơ thu hồi.");
        if (status == "closed" && string.IsNullOrWhiteSpace(note))
            throw new ErpException("Không thu hồi được: ghi lý do (khách đã dùng hết, không liên hệ được…).");
    }

    /// <summary>
    /// Đóng hồ sơ: mọi khách đã thu hồi / không thu hồi được; lô thu hồi còn tồn kho thì phải xử lý (trả nhà cung cấp, xuất huỷ) hoặc chọn giải phóng
    /// lô (đánh giá lại là dùng được) kèm ghi chú.
    /// </summary>
    public static void ValidateClose(int openCustomers, decimal stockLeft, bool release, string? note)
    {
        if (openCustomers > 0)
            throw new ErpException($"Còn {openCustomers} khách hàng chưa thu hồi xong — cập nhật đã thu hồi hoặc không thu hồi được (kèm lý do) trước khi đóng hồ sơ.");
        if (string.IsNullOrWhiteSpace(note)) throw new ErpException("Ghi kết quả thu hồi khi đóng hồ sơ.");
        if (stockLeft > 0 && !release)
            throw new ErpException($"Lô thu hồi còn tồn kho {stockLeft.ToString("#,0.###", CultureInfo.GetCultureInfo("vi-VN"))} — trả nhà cung cấp / xuất huỷ trước, " +
                                   "hoặc chọn giải phóng lô (đánh giá lại là dùng được).");
    }

    /// <summary>Số hồ sơ thu hồi: TH + yyMM + số thứ tự trong tháng.</summary>
    public static string Number(DateTime date, int seq) => $"TH{date:yyMM}-{seq:0000}";
}
