using System.Globalization;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Chỉ tiêu kiểm tra: định tính (check — người kiểm chọn đạt / không đạt) hoặc định lượng (measure — đạt khi giá trị đo trong giới hạn).</summary>
/// <param name="SubgroupSize">Chỉ tiêu định lượng: cỡ nhóm con n — số đơn vị đo mỗi lần kiểm (1–25), dùng cho biểu đồ kiểm soát (283).</param>
public sealed record QcCriterion(string Name, string Kind, string? Unit, decimal? Min, decimal? Max, string? Method, int SubgroupSize = 1);

/// <summary>Một lần xử lý hàng không đạt (theo thứ tự lập) — tính chỗ còn hàng không đạt và serial ở đâu.</summary>
public sealed record QcMove(string Kind, decimal Quantity, int FromWarehouseId, int? FromBinId, int? ToWarehouseId, int? ToBinId,
    IReadOnlyCollection<long> Serials);

/// <summary>Chỗ (kho, vị trí) đang giữ hàng không đạt chưa xử lý xong.</summary>
public sealed record QcLocation(int WarehouseId, int? BinId, decimal Quantity);

/// <summary>
/// Kiểm tra chất lượng khi nhập (158). Hàng nhập của mặt hàng phải kiểm bị khoá từ ngày nhập đến khi kết luận; phần không đạt khoá tiếp đến khi
/// xử lý: trả nhà cung cấp, nhận có điều kiện (kèm giảm giá hàng mua nếu có), xuất huỷ, chuyển kho hàng lỗi (vẫn khoá ở kho mới).
/// </summary>
public static class QcRules
{
    public static readonly string[] Sources = ["MH", "NK", "SX", "TL"];
    public static readonly string[] Kinds = ["return", "concession", "rework", "scrap", "transfer", "downgrade"];

    public static string SourceName(string source) => source switch
    {
        "MH" => "Hoá đơn mua hàng",
        "NK" => "Nhập kho từ nhà cung cấp",
        "SX" => "Thành phẩm nhập từ sản xuất",
        "TL" => "Hàng bán bị trả lại",
        _ => source,
    };

    public static string KindName(string kind) => kind switch
    {
        "return" => "Trả lại nhà cung cấp",
        "concession" => "Nhận có điều kiện",
        "rework" => "Đưa vào lệnh làm lại",
        "scrap" => "Xuất huỷ",
        "transfer" => "Chuyển kho hàng lỗi",
        "downgrade" => "Hạ cấp sang mã khác",
        _ => kind,
    };

    /// <summary>Trả nhà cung cấp, giảm giá hàng mua: chỉ hàng mua của nhà cung cấp (hoá đơn mua, nhập kho từ nhà cung cấp).</summary>
    public static bool FromSupplier(string source) => source is "MH" or "NK";

    public static bool Allows(string source, string kind) => kind switch
    {
        "return" => FromSupplier(source),
        "concession" or "rework" or "scrap" or "transfer" or "downgrade" => true,
        _ => false,
    };

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static bool Dec3(decimal v) => decimal.Round(v, 3) == v;

    private static string Fmt(decimal v) => v.ToString("#,0.###", CultureInfo.GetCultureInfo("vi-VN"));

    /// <summary>Kiểm và chuẩn hoá kế hoạch kiểm: mã, tên, đúng một trong mặt hàng / nhóm hàng (kiểm tại công đoạn thì để trống được), ít nhất một chỉ tiêu.</summary>
    public static List<QcCriterion> ValidatePlan(string? code, string? name, int? itemId, int? groupId, IReadOnlyList<QcCriterion>? criteria, bool anyItem = false)
    {
        if (Clean(code) is null) throw new ErpException("Nhập mã kế hoạch kiểm.");
        if (code!.Trim().Length > 30) throw new ErpException("Mã kế hoạch kiểm tối đa 30 ký tự.");
        if (Clean(name) is null) throw new ErpException("Nhập tên kế hoạch kiểm.");
        if (name!.Trim().Length > 200) throw new ErpException("Tên kế hoạch kiểm tối đa 200 ký tự.");
        if (anyItem ? itemId is not null && groupId is not null : (itemId is null) == (groupId is null)) throw new ErpException("Kế hoạch kiểm áp cho một mặt hàng hoặc một nhóm hàng (chọn một).");
        var list = criteria ?? [];
        if (list.Count == 0) throw new ErpException("Kế hoạch kiểm cần ít nhất một chỉ tiêu.");
        if (list.Count > 100) throw new ErpException("Kế hoạch kiểm tối đa 100 chỉ tiêu.");
        var result = new List<QcCriterion>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < list.Count; i++)
        {
            var c = list[i];
            var row = $"Chỉ tiêu {i + 1}";
            var n = Clean(c.Name) ?? throw new ErpException($"{row}: nhập tên chỉ tiêu.");
            if (n.Length > 200) throw new ErpException($"{row}: tên tối đa 200 ký tự.");
            if (!names.Add(n)) throw new ErpException($"{row}: trùng tên chỉ tiêu \"{n}\".");
            if (c.Kind is not ("check" or "measure")) throw new ErpException($"{row}: loại chỉ tiêu phải là định tính hoặc định lượng.");
            if (c.Kind == "check")
            {
                result.Add(new QcCriterion(n, "check", null, null, null, Clean(c.Method)));
                continue;
            }
            if (c.Min is null && c.Max is null) throw new ErpException($"{row}: chỉ tiêu định lượng cần giới hạn dưới hoặc giới hạn trên.");
            if (c.Min is decimal lo && c.Max is decimal hi && lo > hi) throw new ErpException($"{row}: giới hạn dưới lớn hơn giới hạn trên.");
            foreach (var v in new[] { c.Min, c.Max }.OfType<decimal>())
                if (decimal.Round(v, 6) != v || Math.Abs(v) >= 1_000_000_000_000m) throw new ErpException($"{row}: giới hạn tối đa 6 số lẻ.");
            var unit = Clean(c.Unit);
            if (unit is { Length: > 30 }) throw new ErpException($"{row}: đơn vị đo tối đa 30 ký tự.");
            if (c.SubgroupSize is < 1 or > 25) throw new ErpException($"{row}: cỡ nhóm con từ 1 đến 25 đơn vị đo mỗi lần kiểm.");
            result.Add(new QcCriterion(n, "measure", unit, c.Min, c.Max, Clean(c.Method), c.SubgroupSize));
        }
        return result;
    }

    /// <summary>Kết quả một chỉ tiêu: định lượng — đạt khi giá trị đo trong giới hạn (null = chưa đo); định tính — người kiểm chọn.</summary>
    public static bool? Passed(string kind, decimal? min, decimal? max, decimal? measured, bool? passed)
        => kind == "measure"
            ? measured is decimal v ? (min is null || v >= min) && (max is null || v <= max) : null
            : passed;

    /// <summary>
    /// Chỉ tiêu định lượng có cỡ nhóm con n &gt; 1 (283): ghi đủ n giá trị hoặc bỏ trống cả nhóm; giá trị đo của chỉ tiêu = trung bình (làm tròn 6 số lẻ),
    /// đạt khi mọi giá trị trong giới hạn yêu cầu. n = 1: giữ cách cũ, một giá trị đo. Trả (giá trị đo, đạt, các giá trị đã kiểm).
    /// </summary>
    public static (decimal? Measured, bool? Passed, List<decimal> Values) Measure(string name, int subgroupSize, decimal? min, decimal? max, decimal? measured,
        IReadOnlyList<decimal>? values)
    {
        foreach (var v in (values ?? []).Append(measured ?? 0))
            if (decimal.Round(v, 6) != v || Math.Abs(v) >= 1_000_000_000_000m) throw new ErpException($"{name}: giá trị đo tối đa 6 số lẻ.");
        if (subgroupSize <= 1)
        {
            if (values is { Count: > 0 }) throw new ErpException($"{name}: chỉ tiêu đo một đơn vị mỗi lần kiểm — ghi một giá trị đo.");
            return (measured, Passed("measure", min, max, measured, null), []);
        }
        var list = (values ?? []).ToList();
        if (list.Count == 0)
        {
            if (measured is not null) throw new ErpException($"{name}: cỡ nhóm con {subgroupSize} — ghi đủ {subgroupSize} giá trị đo, phần mềm tự tính trung bình.");
            return (null, null, []);
        }
        if (list.Count != subgroupSize) throw new ErpException($"{name}: cỡ nhóm con {subgroupSize} — đang ghi {list.Count} giá trị.");
        var mean = decimal.Round(list.Average(), 6);
        return (mean, list.All(v => (min is null || v >= min) && (max is null || v <= max)), list);
    }

    /// <summary>
    /// Kết luận: đạt + không đạt = số nhập; ngày kết luận không trước ngày nhập; đã ghi đủ kết quả các chỉ tiêu; có hàng không đạt thì ghi lý do;
    /// mặt hàng theo dõi serial: số không đạt nguyên và chọn đủ serial không đạt.
    /// </summary>
    public static void ValidateDecision(decimal quantity, decimal accepted, decimal rejected, DateTime receiptDate, DateTime decidedDate,
        string? reason, IReadOnlyCollection<bool?> results, bool trackSerial, int rejectedSerials)
    {
        if (accepted < 0 || rejected < 0) throw new ErpException("Số lượng đạt / không đạt không âm.");
        if (!Dec3(accepted) || !Dec3(rejected)) throw new ErpException("Số lượng đạt / không đạt tối đa 3 số lẻ.");
        if (accepted + rejected != quantity)
            throw new ErpException($"Số đạt ({Fmt(accepted)}) + không đạt ({Fmt(rejected)}) phải bằng số lượng nhập ({Fmt(quantity)}).");
        if (decidedDate.Date < receiptDate.Date)
            throw new ErpException($"Ngày kết luận trước ngày nhập kho ({receiptDate:dd'/'MM'/'yyyy}).");
        var missing = results.Count(r => r is null);
        if (missing > 0) throw new ErpException($"Còn {missing} chỉ tiêu chưa ghi kết quả — ghi đủ kết quả trước khi kết luận.");
        if (rejected > 0 && Clean(reason) is null) throw new ErpException("Có hàng không đạt — ghi lý do không đạt.");
        if (trackSerial)
        {
            if (decimal.Round(rejected, 0) != rejected) throw new ErpException("Mặt hàng theo dõi serial — số không đạt phải là số nguyên.");
            if (rejectedSerials != rejected) throw new ErpException($"Chọn đủ {Fmt(rejected)} serial không đạt (đang chọn {rejectedSerials}).");
        }
        else if (rejectedSerials > 0) throw new ErpException("Mặt hàng không theo dõi serial — không chọn serial.");
    }

    /// <summary>Chỗ còn hàng không đạt sau các lần xử lý (theo thứ tự): xử lý trừ ở chỗ đi, chuyển kho hàng lỗi cộng ở chỗ đến.</summary>
    public static List<QcLocation> Locations(int warehouseId, int? binId, decimal rejected, IEnumerable<QcMove> moves)
    {
        var map = new Dictionary<(int, int?), decimal>();
        var order = new List<(int, int?)>();
        void Add((int, int?) k, decimal q)
        {
            if (!map.ContainsKey(k)) { map[k] = 0; order.Add(k); }
            map[k] += q;
        }
        if (rejected > 0) Add((warehouseId, binId), rejected);
        foreach (var m in moves)
        {
            Add((m.FromWarehouseId, m.FromBinId), -m.Quantity);
            if (m.Kind == "transfer" && m.ToWarehouseId is int tw) Add((tw, m.ToBinId), m.Quantity);
        }
        return order.Where(k => map[k] != 0).Select(k => new QcLocation(k.Item1, k.Item2, map[k])).ToList();
    }

    /// <summary>Serial không đạt chưa xử lý xong → chỗ đang giữ (chuyển kho hàng lỗi đổi chỗ; xử lý khác bỏ khỏi danh sách).</summary>
    public static Dictionary<long, (int WarehouseId, int? BinId)> SerialLocations(int warehouseId, int? binId, IEnumerable<long> rejected,
        IEnumerable<QcMove> moves)
    {
        var map = rejected.Distinct().ToDictionary(s => s, _ => (warehouseId, binId));
        foreach (var m in moves)
            foreach (var s in m.Serials)
            {
                if (m.Kind == "transfer" && m.ToWarehouseId is int tw) map[s] = (tw, m.ToBinId);
                else map.Remove(s);
            }
        return map;
    }

    /// <summary>
    /// Kiểm một lần xử lý hàng không đạt: loại xử lý hợp với nguồn nhập; số lượng không vượt phần còn ở chỗ đi; ngày không trước ngày kết luận;
    /// xuất huỷ có TK; chuyển kho hàng lỗi đến chỗ khác; giảm giá chỉ với hàng mua của nhà cung cấp; serial đúng số lượng và đang ở chỗ đi.
    /// </summary>
    public static void ValidateMove(string source, DateTime decidedDate, DateTime date, QcMove move, IReadOnlyList<QcLocation> locations,
        IReadOnlyDictionary<long, (int WarehouseId, int? BinId)> serialsAt, bool trackSerial, string? account, decimal amount)
    {
        if (!Kinds.Contains(move.Kind)) throw new ErpException("Cách xử lý phải là trả nhà cung cấp, nhận có điều kiện, đưa vào lệnh làm lại, xuất huỷ, chuyển kho hàng lỗi hoặc hạ cấp sang mã khác.");
        if (!Allows(source, move.Kind))
            throw new ErpException($"{KindName(move.Kind)} chỉ áp cho hàng mua của nhà cung cấp — phiếu này nhập từ {SourceName(source).ToLowerInvariant()}.");
        if (date.Date < decidedDate.Date) throw new ErpException($"Ngày xử lý trước ngày kết luận ({decidedDate:dd'/'MM'/'yyyy}).");
        if (move.Quantity <= 0) throw new ErpException("Số lượng xử lý phải lớn hơn 0.");
        if (!Dec3(move.Quantity)) throw new ErpException("Số lượng xử lý tối đa 3 số lẻ.");
        var at = locations.FirstOrDefault(l => l.WarehouseId == move.FromWarehouseId && l.BinId == move.FromBinId)
                 ?? throw new ErpException("Chỗ (kho / vị trí) chọn không còn hàng không đạt của phiếu này.");
        if (move.Quantity > at.Quantity)
            throw new ErpException($"Số lượng xử lý ({Fmt(move.Quantity)}) vượt phần không đạt còn ở chỗ này ({Fmt(at.Quantity)}).");
        if (move.Kind is "scrap" or "rework" && Clean(account) is null) throw new ErpException(move.Kind == "scrap" ? "Xuất huỷ: chọn TK ghi Nợ (chi phí / thiệt hại)." : "Làm lại: chọn TK chi phí ghi Nợ, thường là 621.");
        if (move.Kind is not ("scrap" or "rework") && Clean(account) is not null) throw new ErpException("Chỉ xuất huỷ, đưa vào lệnh làm lại mới chọn TK ghi Nợ.");
        if (move.Kind == "transfer")
        {
            if (move.ToWarehouseId is null) throw new ErpException("Chuyển kho hàng lỗi: chọn kho đến.");
            if (move.ToWarehouseId == move.FromWarehouseId && move.ToBinId == move.FromBinId) throw new ErpException("Kho / vị trí đến trùng chỗ đang giữ hàng.");
        }
        else if (move.ToWarehouseId is not null || move.ToBinId is not null) throw new ErpException("Chỉ chuyển kho hàng lỗi mới chọn kho đến.");
        if (amount < 0) throw new ErpException("Số tiền giảm giá không âm.");
        if (amount > 0 && (move.Kind != "concession" || !FromSupplier(source)))
            throw new ErpException("Giảm giá hàng mua chỉ đi kèm nhận có điều kiện hàng mua của nhà cung cấp.");
        if (trackSerial)
        {
            if (decimal.Round(move.Quantity, 0) != move.Quantity) throw new ErpException("Mặt hàng theo dõi serial — số lượng xử lý phải là số nguyên.");
            if (move.Serials.Count != move.Quantity) throw new ErpException($"Chọn đủ {Fmt(move.Quantity)} serial (đang chọn {move.Serials.Count}).");
            if (move.Serials.Distinct().Count() != move.Serials.Count) throw new ErpException("Serial bị chọn trùng.");
            foreach (var s in move.Serials)
                if (!serialsAt.TryGetValue(s, out var loc) || loc.WarehouseId != move.FromWarehouseId || loc.BinId != move.FromBinId)
                    throw new ErpException("Có serial không phải serial không đạt đang ở chỗ chọn.");
        }
        else if (move.Serials.Count > 0) throw new ErpException("Mặt hàng không theo dõi serial — không chọn serial.");
    }

    /// <summary>Số phiếu kiểm tra: KT + năm tháng ngày nhập + số thứ tự trong tháng (4 chữ số).</summary>
    public static string Number(DateTime receiptDate, int seq) => $"KT{receiptDate:yyMM}-{seq:0000}";
}
