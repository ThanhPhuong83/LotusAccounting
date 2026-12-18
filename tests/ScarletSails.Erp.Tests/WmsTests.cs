using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

public class WmsTests
{
    private static WmsBin Bin(int id, string code, string? zone, int? seq, decimal? cap, params (int Item, decimal Qty)[] items)
        => new(id, code, zone, seq, cap, items.Sum(x => x.Qty), items.ToDictionary(x => x.Item, x => x.Qty));

    private static readonly string[] AllRules = ["fixed", "same", "empty"];

    [Fact]
    public void Suggest_follows_rule_order_and_capacity()
    {
        var bins = new List<WmsBin>
        {
            Bin(1, "NHAN", "receiving", 1, null),
            Bin(2, "A-01", "storage", 2, 100, (7, 90)),        // cùng mặt hàng nhưng còn 10
            Bin(3, "A-02", "storage", 3, 100, (7, 20)),        // cùng mặt hàng, còn 80
            Bin(4, "A-03", "storage", 4, 100),                  // trống
            Bin(5, "S-01", "picking", 1, 100),                  // trống, khu soạn lẻ
            Bin(6, "F-01", "picking", 5, 50, (7, 10)),          // ô cố định còn 40
            Bin(7, "H-01", "damaged", 6, null),
        };
        Assert.Equal(6, WmsRules.Suggest(AllRules, 7, 30, 6, 1, bins)!.Id);           // ô cố định đủ chỗ
        Assert.Equal(3, WmsRules.Suggest(AllRules, 7, 60, 6, 1, bins)!.Id);           // ô cố định không đủ → ô cùng hàng đủ chỗ
        Assert.Equal(4, WmsRules.Suggest(AllRules, 7, 95, 6, 1, bins)!.Id);           // ô trống: khu cất trữ trước khu soạn lẻ
        Assert.Equal(4, WmsRules.Suggest(["empty"], 7, 30, 6, 1, bins)!.Id);           // chỉ quy tắc ô trống
        Assert.Null(WmsRules.Suggest(AllRules, 7, 500, 6, 1, bins));                   // không ô nào đủ
        Assert.Equal(3, WmsRules.Suggest(["same", "fixed"], 7, 30, 6, 1, bins)!.Id);   // đơn vị đổi thứ tự: ô cùng hàng nhiều nhất trước
        // Ô không giới hạn sức chứa nhận được mọi số; vị trí nhận hàng và khu hàng hỏng không được gợi ý.
        Assert.Equal(8, WmsRules.Suggest(AllRules, 9, 10_000, null, 1, [.. bins, Bin(8, "Z-99", null, null, null)])!.Id);
    }

    [Fact]
    public void Suggest_accounts_for_earlier_suggestions()
    {
        var bins = new List<WmsBin> { Bin(1, "A-01", "storage", 1, 100), Bin(2, "A-02", "storage", 2, 100) };
        var first = WmsRules.Suggest(["empty"], 5, 80, null, null, bins)!;
        Assert.Equal(1, first.Id);
        bins[0] = WmsRules.Add(first, 5, 80);
        Assert.Equal(2, WmsRules.Suggest(["empty"], 5, 80, null, null, bins)!.Id);
        Assert.Equal(1, WmsRules.Suggest(["same"], 5, 20, null, null, bins)!.Id);
    }

    [Fact]
    public void Rules_are_normalized_and_validated()
    {
        Assert.Equal("same,empty", WmsRules.NormalizeRules(" Same , empty "));
        Assert.Throws<ErpException>(() => WmsRules.NormalizeRules(""));
        Assert.Throws<ErpException>(() => WmsRules.NormalizeRules("fixed,fixed"));
        Assert.Throws<ErpException>(() => WmsRules.NormalizeRules("nearest"));
    }

    [Fact]
    public void Allocate_fills_open_lines_in_order_and_puts_overage_on_last()
    {
        var lines = new List<WmsOrderLine> { new(10, 7, 100, 60), new(11, 8, 50, 0), new(12, 7, 30, 0) };
        Assert.Equal([(10L, 40m), (12L, 20m)], WmsRules.Allocate(lines, 7, 60));
        Assert.Equal([(10L, 40m), (12L, 35m)], WmsRules.Allocate(lines, 7, 75));      // vượt 5 vào dòng cuối
        Assert.Equal([(11L, 50m)], WmsRules.Allocate(lines, 8, 50));
        Assert.Throws<ErpException>(() => WmsRules.Allocate(lines, 9, 1));
        Assert.Equal(70m, WmsRules.MaxReceivable(lines, 7, 0));
        Assert.Equal(83m, WmsRules.MaxReceivable(lines, 7, 10));                        // 130 × 1,1 − 60
    }

    [Fact]
    public void Gs1_parses_bracketed_and_scanner_forms()
    {
        var a = Gs1.Parse("(01)09501101530003(17)140704(10)AB-123")!;
        Assert.Equal("09501101530003", a.Gtin);
        Assert.Equal(new DateTime(2014, 7, 4), a.Expiry);
        Assert.Equal("AB-123", a.Lot);
        // Máy quét: tiền tố ]C1, trường độ dài thay đổi ngăn bằng GS; ngày 00 = cuối tháng.
        var b = Gs1.Parse("]C1" + "0109501101530003" + "10LOT7\u001d" + "17260200" + "3712")!;
        Assert.Equal("LOT7", b.Lot);
        Assert.Equal(new DateTime(2026, 2, 28), b.Expiry);
        Assert.Equal(12m, b.Count);
        Assert.True(Gs1.LooksLike("]C10109501101530003"));
        Assert.False(Gs1.LooksLike("SP001"));
        Assert.Null(Gs1.Parse("(01)09501101530004")!.Gtin);   // sai số kiểm tra
    }

    [Fact]
    public void Gtin_check_digit()
    {
        Assert.True(Gtin.Valid("9501101530003"));
        Assert.False(Gtin.Valid("9501101530004"));
        Assert.Equal("09501101530003", Gtin.To14("9501101530003"));
        Assert.True(Gtin.Valid("96385074"));      // GTIN-8
    }

    [Fact]
    public void Code128_table_is_well_formed()
    {
        Assert.Equal(107, Code128.Patterns.Length);
        Assert.Equal(107, Code128.Patterns.Distinct().Count());
        for (var v = 0; v < 107; v++)
        {
            var w = Code128.Patterns[v].Select(c => c - '0').ToArray();
            Assert.Equal(v == 106 ? 13 : 11, w.Sum());
            // Tổng mô-đun vạch (vị trí lẻ) luôn chẵn — kiểm chẵn lẻ của Code 128.
            Assert.Equal(0, w.Where((_, i) => i % 2 == 0).Sum() % 2);
        }
    }

    [Fact]
    public void Code128_encodes_gs1_with_fnc1_and_switches_sets()
    {
        var (values, text) = Code128.Gs1([("01", "09501101530003"), ("17", "140704"), ("10", "AB-123")]);
        Assert.Equal("(01)09501101530003(17)140704(10)AB-123", text);
        // Start C, FNC1, cặp số, chuyển B cho "AB-123" (dãy 3 chữ số cuối không đủ 4 để quay lại C).
        int[] body = [105, 102, 1, 9, 50, 11, 1, 53, 0, 3, 17, 14, 7, 4, 10, 100, 'A' - 32, 'B' - 32, '-' - 32, '1' - 32, '2' - 32, '3' - 32];
        Assert.Equal(body, values.Take(body.Length));
        var check = body[0] + body.Skip(1).Select((v, i) => v * (i + 1)).Sum();
        Assert.Equal(check % 103, values[^2]);
        Assert.Equal(106, values[^1]);
        // Trường lô ở giữa: thêm FNC1 ngăn trường.
        var (mid, _) = Code128.Gs1([("01", "09501101530003"), ("10", "L1"), ("17", "261231")]);
        Assert.Contains(102, mid.Skip(2));
        // Chuỗi thường: chữ ở bộ B, dãy 4 chữ số chuyển C.
        Assert.Equal([104, 'K' - 32, 'H' - 32, 99, 12, 34], Code128.Values([("KH1234", false)], false).Take(6));
        var widths = Code128.Widths(values);
        Assert.Equal((values.Count - 1) * 11 + 13, widths.Sum());
    }

    [Fact]
    public void Png_writer_produces_valid_header()
    {
        var png = Code128.Png(Code128.Widths(Code128.Values([("A1", false)], false)), 2, 20);
        Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, png.Take(8));
        Assert.Equal("IHDR", System.Text.Encoding.ASCII.GetString(png, 12, 4));
    }

    [Fact]
    public void Internal_codes_round_trip()
    {
        Assert.Equal(("bin", "A-01", (string?)null, (DateTime?)null), WmsCodes.Parse(WmsCodes.Bin("A-01")));
        Assert.Equal(("item", "SP01", (string?)null, (DateTime?)null), WmsCodes.Parse("item:SP01"));
        Assert.Equal(("lot", "SP01", "L-9", new DateTime(2027, 3, 1)), WmsCodes.Parse(WmsCodes.Lot("SP01", "L-9", new DateTime(2027, 3, 1))));
        Assert.Null(WmsCodes.Parse("SP01"));
        Assert.Null(WmsCodes.Parse("LOT:SP01"));
    }

    [Fact]
    public void Pick_bins_prefer_picking_zone_then_single_stop_then_walk_order()
    {
        var bins = new List<WmsBin>
        {
            Bin(1, "NHAN", "receiving", 0, null, (7, 500)),     // khu nhận: không lấy
            Bin(2, "A-01", "storage", 1, null, (7, 40)),
            Bin(3, "A-02", "storage", 2, null, (7, 100)),
            Bin(4, "S-01", "picking", 9, null, (7, 15)),
            Bin(5, "G-01", "shipping", 3, null, (7, 300)),       // khu giao: không lấy
        };
        var none = new Dictionary<int, decimal>();
        var r = WmsPicking.Bins(7, 10, bins, none);
        Assert.Equal([(4, 10m)], r.Select(x => (x.Bin.Id, x.Qty)));                    // khu soạn lẻ đủ
        r = WmsPicking.Bins(7, 60, bins, none);
        Assert.Equal([(4, 15m), (3, 45m)], r.Select(x => (x.Bin.Id, x.Qty)));          // soạn lẻ hết rồi ô đủ một mình
        r = WmsPicking.Bins(7, 60, bins, new Dictionary<int, decimal> { [4] = 15, [3] = 70 });
        Assert.Equal([(2, 40m), (3, 20m)], r.Select(x => (x.Bin.Id, x.Qty)));          // trừ phần đã giữ; không ô nào đủ → theo thứ tự đi
        Assert.Equal(140m, WmsPicking.Bins(7, 999, bins, none, new HashSet<int> { 4 }).Sum(x => x.Qty));   // bỏ ô báo thiếu, trả phần có
    }

    [Fact]
    public void Pick_lots_first_expiry_first_in_and_block_expired()
    {
        var lots = new[]
        {
            new WmsLot("L3", null, new DateTime(2026, 1, 1), 100),
            new WmsLot("L2", new DateTime(2027, 6, 30), new DateTime(2026, 5, 1), 10),
            new WmsLot("L1", new DateTime(2027, 6, 30), new DateTime(2026, 3, 1), 5),
            new WmsLot("L0", new DateTime(2026, 12, 1), new DateTime(2026, 2, 1), 50),   // đã hết hạn ngày 18/12/2026
        };
        var asOf = new DateTime(2026, 12, 18);
        Assert.Equal([("L1", 5m), ("L2", 10m), ("L3", 5m)], WmsPicking.Lots(lots, 20, asOf, true).Select(x => (x.Lot.LotNo, x.Qty)));
        Assert.Equal("L0", WmsPicking.Lots(lots, 20, asOf, false)[0].Lot.LotNo);
    }

    [Fact]
    public void Replenish_need_below_min_or_on_short_up_to_max()
    {
        Assert.Equal(0m, WmsReplenish.Need(10, 50, 12, 0, 0, 0, false));               // trên tối thiểu
        Assert.Equal(42m, WmsReplenish.Need(10, 50, 12, 4, 0, 0, false));              // 12 − 4 chờ soạn = 8 < 10 → tới 50
        Assert.Equal(0m, WmsReplenish.Need(10, 50, 8, 0, 40, 0, false));               // đã có việc bổ sung 40 đang mở
        Assert.Equal(38m, WmsReplenish.Need(10, 50, 20, 0, 0, 8, true));               // báo thiếu 8 ở ô: bổ sung ngay dù 12 ≥ tối thiểu
        Assert.Equal(0m, WmsReplenish.Need(10, 50, 60, 0, 0, 5, true));                // vẫn đủ tối đa
        Assert.Equal(55m, WmsReplenish.Need(10, 50, 0, 5, 0, 0, false));               // chờ soạn vượt tồn: bù cả phần chờ
    }

    [Fact]
    public void Replenish_sources_only_storage_and_not_target()
    {
        var bins = new List<WmsBin>
        {
            Bin(1, "S-01", "picking", 1, null, (7, 5)),       // ô cố định đích
            Bin(2, "S-02", "picking", 2, null, (7, 80)),      // ô soạn lẻ khác: không lấy để bổ sung
            Bin(3, "A-01", "storage", 3, null, (7, 30)),
            Bin(4, "A-02", "storage", 4, null, (7, 100)),
            Bin(5, "Q-01", "qc", 5, null, (7, 100)),          // chờ kiểm: không lấy
            Bin(6, "X-01", null, 6, null, (7, 10)),           // chưa gắn khu: lấy được
        };
        var none = new Dictionary<int, decimal>();
        Assert.Equal([(4, 45m)], WmsReplenish.Sources(7, 45, bins, none, 1, null).Select(x => (x.Bin.Id, x.Qty)));
        Assert.Equal([(3, 30m), (6, 10m)], WmsReplenish.Sources(7, 45, bins, new Dictionary<int, decimal> { [4] = 100 }, 1, null).Select(x => (x.Bin.Id, x.Qty)));
        Assert.Equal(40m, WmsReplenish.Sources(7, 500, bins, none, 1, new HashSet<int> { 4 }).Sum(x => x.Qty));
    }
}
