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
