using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

public enum SerialMoveKind { In, Out, Transfer }

/// <summary>Một lần serial vào / ra / chuyển kho (chứng từ đã ghi sổ hoặc tồn đầu kỳ).</summary>
/// <param name="Wh">Kho nhập (In), kho xuất (Out), kho đi (Transfer).</param>
/// <param name="ToWh">Kho đến (Transfer).</param>
/// <param name="VoucherId">0 = tồn đầu kỳ.</param>
public sealed record SerialMove(DateTime Date, long VoucherId, string Doc, SerialMoveKind Kind, int? Wh, int? ToWh, string VoucherType = "",
    int? PartnerId = null, int? WarrantyMonths = null);

/// <summary>Tình trạng serial sau chuỗi biến động: còn ở kho nào, hay đã ra khỏi kho (bán / xuất / trả NCC).</summary>
public sealed record SerialState(bool InStock, int? Warehouse, SerialMove? Last, SerialMove? LastSale);

/// <summary>Serial và bảo hành (144).</summary>
public static class SerialRules
{
    /// <summary>Thứ tự trong ngày: nhập trước, chuyển, rồi xuất; cùng loại theo chứng từ lập trước.</summary>
    public static IEnumerable<SerialMove> Ordered(IEnumerable<SerialMove> moves)
        => moves.OrderBy(m => m.Date).ThenBy(m => m.Kind switch { SerialMoveKind.In => 0, SerialMoveKind.Transfer => 1, _ => 2 }).ThenBy(m => m.VoucherId);

    /// <summary>
    /// Kiểm chuỗi biến động của một serial: phải nhập trước khi xuất / chuyển, không nhập lại khi đang ở kho, xuất / chuyển đúng kho đang giữ.
    /// Trả về lỗi (null = hợp lệ) và tình trạng cuối.
    /// </summary>
    /// <remarks>Hàng giao đi rồi mang về / bán rồi khách trả lại trong cùng ngày: thứ tự nhập trước xuất không đúng thực tế — tìm thứ tự hợp lệ trong ngày đó.</remarks>
    public static (string? Error, SerialState State) Walk(string serial, IEnumerable<SerialMove> moves)
    {
        var list = moves.ToList();
        var first = WalkOrdered(serial, Ordered(list));
        if (first.Error is null || !list.Any(IsReturn)) return first;
        var order = new List<SerialMove>();
        (bool In, int? Wh) at = (false, null);
        foreach (var day in Ordered(list).GroupBy(m => m.Date))
        {
            var group = day.ToList();
            var seq = group.Count <= 10 && group.Any(IsReturn) ? Feasible(group, at) : group;
            if (seq is null) return first;
            foreach (var m in seq) at = After(m);
            order.AddRange(seq);
        }
        var again = WalkOrdered(serial, order);
        return again.Error is null ? again : first;
    }

    private static (bool In, int? Wh) After(SerialMove m)
        => m.Kind switch { SerialMoveKind.In => (true, m.Wh), SerialMoveKind.Transfer => (true, m.ToWh), _ => (false, null) };

    /// <summary>Thứ tự hợp lệ của các biến động trong một ngày từ tình trạng đầu ngày (thử theo thứ tự mặc định trước); không có thì null.</summary>
    private static List<SerialMove>? Feasible(List<SerialMove> left, (bool In, int? Wh) at)
    {
        if (left.Count == 0) return [];
        foreach (var m in left)
        {
            if (m.Kind == SerialMoveKind.In ? at.In : !at.In || m.Wh != at.Wh) continue;
            if (Feasible([.. left.Where(x => !ReferenceEquals(x, m))], After(m)) is { } rest) return [m, .. rest];
        }
        return null;
    }

    private static bool IsReturn(SerialMove m) => m.Kind == SerialMoveKind.In && m.VoucherType is "TL" or "NKGH";

    private static (string? Error, SerialState State) WalkOrdered(string serial, IEnumerable<SerialMove> moves)
    {
        bool inStock = false;
        int? wh = null;
        SerialMove? last = null, lastSale = null;
        foreach (var m in moves)
        {
            switch (m.Kind)
            {
                case SerialMoveKind.In:
                    if (inStock) return ($"Serial {serial} đang ở kho — {m.Doc} không nhập lại được (đã nhập ở {last!.Doc}).", new(inStock, wh, last, lastSale));
                    inStock = true; wh = m.Wh;
                    if (m.VoucherType is "TL" or "NKGH") lastSale = null;   // khách trả lại: hết theo dõi lần bán trước
                    break;
                case SerialMoveKind.Out:
                case SerialMoveKind.Transfer:
                    if (!inStock)
                        return (last is null
                            ? $"Serial {serial} chưa nhập kho — {m.Doc} không xuất được."
                            : $"Serial {serial} đã ra khỏi kho ở {last.Doc} — {m.Doc} không xuất được.", new(inStock, wh, last, lastSale));
                    if (m.Wh != wh) return ($"Serial {serial} không ở kho xuất của {m.Doc}.", new(inStock, wh, last, lastSale));
                    if (m.Kind == SerialMoveKind.Transfer) wh = m.ToWh;
                    else { inStock = false; wh = null; if (m.VoucherType is "HD" or "XKGH") lastSale = m; }
                    break;
            }
            last = m;
        }
        return (null, new(inStock, wh, last, lastSale));
    }

    /// <summary>Hạn bảo hành: ngày bán + số tháng (0 / null = không bảo hành).</summary>
    public static DateTime? WarrantyUntil(SerialMove? sale)
        => sale?.WarrantyMonths is int mo && mo > 0 ? sale.Date.AddMonths(mo).AddDays(-1) : null;

    /// <summary>Serial ghi trong một ô (Excel): cách nhau bởi dấu phẩy, chấm phẩy, xuống dòng hoặc tab.</summary>
    public static List<string> Split(string? text)
        => string.IsNullOrWhiteSpace(text) ? [] : text.Split([',', ';', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    /// <summary>
    /// Chia serial của một dòng Excel cho các dòng hàng tách ra từ nó (theo lô / dòng hoá đơn gốc) theo thứ tự, mỗi dòng nhận đúng số lượng của dòng;
    /// thiếu serial thì các dòng sau nhận ít hơn (kiểm đủ serial khi ghi sổ).
    /// </summary>
    public static List<List<string>> Distribute(IReadOnlyList<string> serials, IEnumerable<decimal> quantities)
    {
        var parts = new List<List<string>>();
        var at = 0;
        foreach (var q in quantities)
        {
            var n = (int)Math.Max(0, Math.Min(decimal.Ceiling(q), serials.Count - at));
            parts.Add(serials.Skip(at).Take(n).ToList());
            at += n;
        }
        return parts;
    }

    /// <summary>Chuẩn hoá danh sách serial nhập: bỏ khoảng trắng, bỏ dòng trống; trùng / quá dài → lỗi.</summary>
    public static List<string> Normalize(string where, IEnumerable<string?>? serials)
    {
        var list = (serials ?? []).Select(s => s?.Trim() ?? "").Where(s => s.Length > 0).ToList();
        if (list.FirstOrDefault(s => s.Length > 60) is string longOne) throw new ErpException($"{where}: serial {longOne[..20]}… dài quá 60 ký tự.");
        var dup = list.GroupBy(s => s, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null) throw new ErpException($"{where}: serial {dup.Key} ghi trùng.");
        return list;
    }
}
