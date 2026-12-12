using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Vị trí dòng hàng chạm tới: kho + vị trí (null = chưa ghi vị trí).</summary>
public sealed record BinSlot(int WarehouseId, int? BinId);

/// <summary>Dòng phiếu điều chuyển vị trí: từ vị trí (null = chưa xếp vị trí) sang vị trí (null = trả về chưa xếp).</summary>
public sealed record BinMoveLine(int ItemId, int? FromBinId, int? ToBinId, decimal Quantity);

/// <summary>
/// Vị trí trong kho (148): dòng xuất / nhập ghi vị trí ở kho của dòng; chuyển kho ghi vị trí kho đi (bin) và vị trí kho đến (to_bin). Bút toán kho mang vị trí
/// tương ứng (nhập của chuyển kho → vị trí kho đến). Tồn theo vị trí chỉ là số lượng — giá trị kho vẫn theo kho.
/// </summary>
public static class BinRules
{
    /// <summary>Các ô (kho, vị trí) dòng hàng chạm tới theo kiểu chuyển động kho của chứng từ.</summary>
    public static List<BinSlot> Slots(StockMove move, int? warehouseId, int? toWarehouseId, int? binId, int? toBinId)
    {
        var list = new List<BinSlot>();
        if ((move is StockMove.In or StockMove.Out or StockMove.Transfer) && warehouseId is int w) list.Add(new BinSlot(w, binId));
        if (move == StockMove.Transfer && toWarehouseId is int tw) list.Add(new BinSlot(tw, toBinId));
        return list;
    }

    /// <summary>Vị trí của bút toán kho: phần nhập của chuyển kho lấy vị trí kho đến, còn lại lấy vị trí của dòng.</summary>
    public static int? EntryBin(bool transferIn, int? binId, int? toBinId) => transferIn ? toBinId : binId;

    public static void ValidateMove(IReadOnlyList<BinMoveLine> lines)
    {
        if (lines.Count == 0) throw new ErpException("Phiếu điều chuyển vị trí phải có ít nhất một dòng.");
        if (lines.Count > 500) throw new ErpException("Một phiếu tối đa 500 dòng.");
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            if (l.Quantity <= 0 || decimal.Round(l.Quantity, 3) != l.Quantity) throw new ErpException($"Dòng {i + 1}: số lượng phải lớn hơn 0, tối đa 3 số lẻ.");
            if (l.FromBinId is null && l.ToBinId is null) throw new ErpException($"Dòng {i + 1}: chọn vị trí đi hoặc vị trí đến.");
            if (l.FromBinId == l.ToBinId) throw new ErpException($"Dòng {i + 1}: vị trí đi trùng vị trí đến.");
        }
    }
}

/// <summary>Chênh lệch kiểm kê một mặt hàng tại một vị trí (null = chưa xếp vị trí): thực tế − sổ sách.</summary>
public sealed record BinCountDiff(int? BinId, decimal Diff);

/// <summary>Kết quả xử lý chênh lệch kiểm kê theo vị trí: điều chuyển giữa các vị trí, phần thừa nhập kho, phần thiếu xuất kho (theo vị trí).</summary>
public sealed record BinCountResult(List<(int? From, int? To, decimal Quantity)> Moves, List<(int? Bin, decimal Quantity)> Surplus, List<(int? Bin, decimal Quantity)> Shortage);

public static class BinCount
{
    /// <summary>
    /// Một mặt hàng: thừa ở vị trí này, thiếu ở vị trí kia là hàng để nhầm chỗ — điều chuyển vị trí (ghép lần lượt theo thứ tự dòng); phần còn lại mới là thừa / thiếu thật
    /// (nhập / xuất kho ở đúng vị trí). Tổng thừa − tổng thiếu = chênh lệch của cả kho.
    /// </summary>
    public static BinCountResult Reconcile(IEnumerable<BinCountDiff> diffs)
    {
        var list = diffs.Where(d => d.Diff != 0).ToList();
        var pos = list.Where(d => d.Diff > 0).Select(d => (d.BinId, Rem: d.Diff)).ToList();
        var neg = list.Where(d => d.Diff < 0).Select(d => (d.BinId, Rem: -d.Diff)).ToList();
        var moves = new List<(int? From, int? To, decimal Quantity)>();
        int i = 0, j = 0;
        while (i < pos.Count && j < neg.Count)
        {
            var q = Math.Min(pos[i].Rem, neg[j].Rem);
            moves.Add((neg[j].BinId, pos[i].BinId, q));
            pos[i] = (pos[i].BinId, pos[i].Rem - q);
            neg[j] = (neg[j].BinId, neg[j].Rem - q);
            if (pos[i].Rem == 0) i++;
            if (neg[j].Rem == 0) j++;
        }
        return new BinCountResult(moves,
            pos.Where(p => p.Rem > 0).Select(p => (p.BinId, p.Rem)).ToList(),
            neg.Where(n => n.Rem > 0).Select(n => (n.BinId, n.Rem)).ToList());
    }
}
