namespace ScarletSails.Erp.Api.Domain;

/// <summary>Cột của mẫu 25 / 26. Vật tư: In 25.10, Out1 25.11.1 tái xuất, Out2 25.11.2 chuyển mục đích / tiêu thụ nội địa / tiêu huỷ, Out3 25.11.3 xuất để sản xuất, Out4 25.11.4 xuất khác.
/// Sản phẩm: In 26.10 từ sản xuất, gia công lại; InReturn 26.10a tái nhập; Out1 26.11.1 chuyển mục đích / tiêu thụ nội địa / tiêu huỷ; Out2 26.11.2 xuất khẩu; Out3 26.11.3 xuất khác.</summary>
public enum CustomsCol { In, InReturn, Out1, Out2, Out3, Out4 }

/// <summary>Một biến động kho của chứng từ (đơn vị tính kho), để xếp vào cột mẫu 25 / 26 loại hình sản xuất xuất khẩu.</summary>
/// <param name="SourceCustomsType">Mã loại hình của chứng từ gốc: trả lại hàng mua → hoá đơn mua; hàng bán bị trả lại → hoá đơn bán.</param>
/// <param name="ForProduction">Phiếu xuất / nhập lại gắn lệnh sản xuất hoặc TK đối ứng 621, 154 (xuất NVL cho sản xuất, gia công ngoài).</param>
public sealed record CustomsStockMove(string VoucherType, string? HeaderAccount, string? CustomsType, string? SourceCustomsType, bool ForProduction, decimal QtyIn, decimal QtyOut);

/// <summary>Một dòng nhập - xuất - tồn của mẫu 25 (vật tư) hoặc 26 (sản phẩm), theo ĐVT kho.</summary>
public sealed record CustomsBalance(int ItemId, decimal Opening, decimal In, decimal InReturn, decimal Out1, decimal Out2, decimal Out3, decimal Out4)
{
    public decimal OutTotal => Out1 + Out2 + Out3 + Out4;
    public decimal Closing => Opening + In + InReturn - OutTotal;
}

/// <summary>
/// Báo cáo quyết toán nhập - xuất - tồn (290): mẫu số 25 (nguyên liệu, vật tư nhập khẩu) và 26 (sản phẩm xuất khẩu) Phụ lục II, Điều 60 Thông tư 38/2015/TT-BTC sửa bởi
/// Thông tư 121/2025/TT-BTC. Báo cáo theo từng loại hình (gia công, sản xuất xuất khẩu), lượng theo mã đã khai trên tờ khai.
/// Mã loại hình theo bảng mã loại hình của cơ quan hải quan (Quyết định 1357/QĐ-TCHQ).
/// </summary>
public static class CustomsSettlement
{
    public const string Gc = "gc", Sxxk = "sxxk";

    /// <summary>Nhập nguyên liệu theo loại hình: E21 nhập NL để gia công cho thương nhân nước ngoài, E23 nhập NL gia công từ hợp đồng khác chuyển sang; E31 nhập NL sản xuất xuất khẩu.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> ImportCodes = new Dictionary<string, string[]> { [Gc] = ["E21", "E23"], [Sxxk] = ["E31"] };

    /// <summary>Xuất sản phẩm theo loại hình: E52 xuất SP gia công cho thương nhân nước ngoài, E56 xuất SP gia công giao hàng tại nội địa; E62 xuất SP sản xuất xuất khẩu.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> ExportCodes = new Dictionary<string, string[]> { [Gc] = ["E52", "E56"], [Sxxk] = ["E62"] };

    /// <summary>Tái xuất nguyên liệu: B13 xuất khẩu hàng đã nhập khẩu, E54 xuất NL gia công từ hợp đồng này sang hợp đồng khác.</summary>
    public static readonly string[] ReexportCodes = ["B13", "E54"];

    /// <summary>A31 nhập khẩu hàng xuất khẩu bị trả lại.</summary>
    public const string ReimportCode = "A31";

    /// <summary>Gợi ý mã loại hình theo loại chứng từ (ô nhập vẫn cho mã khác đúng dạng chữ + 2 số).</summary>
    public static readonly IReadOnlyDictionary<string, (string Code, string Name)[]> Suggestions = new Dictionary<string, (string, string)[]>
    {
        ["MH"] = [("E31", "Nhập nguyên liệu sản xuất xuất khẩu"), ("E21", "Nhập nguyên liệu để gia công cho thương nhân nước ngoài"), ("E23", "Nhập nguyên liệu gia công từ hợp đồng khác chuyển sang"),
            ("A11", "Nhập kinh doanh tiêu dùng"), ("A12", "Nhập kinh doanh sản xuất"), ("A41", "Nhập kinh doanh của doanh nghiệp đầu tư nước ngoài"), ("E33", "Nhập nguyên liệu vào kho bảo thuế"), ("G11", "Tạm nhập hàng kinh doanh tạm nhập tái xuất")],
        ["HD"] = [("E62", "Xuất sản phẩm sản xuất xuất khẩu"), ("E52", "Xuất sản phẩm gia công cho thương nhân nước ngoài"), ("E56", "Xuất sản phẩm gia công giao hàng tại nội địa"),
            ("B11", "Xuất kinh doanh"), ("B13", "Xuất khẩu hàng đã nhập khẩu")],
        ["TL"] = [("A31", "Nhập khẩu hàng xuất khẩu bị trả lại")],
        ["TM"] = [("B13", "Xuất khẩu hàng đã nhập khẩu")],
        ["XK"] = [("B13", "Xuất khẩu hàng đã nhập khẩu"), ("E54", "Xuất nguyên liệu gia công từ hợp đồng này sang hợp đồng khác")],
    };

    /// <summary>Loại chứng từ được ghi mã loại hình, số / ngày tờ khai ngoài hoá đơn mua nhập khẩu.</summary>
    public static readonly string[] CustomsVoucherTypes = ["HD", "TL", "TM", "XK"];

    public static string KindName(string kind) => kind == Gc ? "Gia công" : "Sản xuất xuất khẩu";

    public static bool IsCode(string? s) => s is { Length: 3 } && char.IsAsciiLetterUpper(s[0]) && char.IsAsciiDigit(s[1]) && char.IsAsciiDigit(s[2]);

    /// <summary>Hạn nộp: ngày thứ 90 kể từ ngày kết thúc năm tài chính (khoản 3 Điều 60).</summary>
    public static DateTime Deadline(DateTime periodEnd) => periodEnd.Date.AddDays(90);

    /// <summary>
    /// Cột mẫu 25 của một biến động vật tư (sản xuất xuất khẩu). Scaled = nhân phần nhập khẩu của vật tư (vật tư cả hai nguồn); không thì lấy đủ số lượng.
    /// Null: không thuộc báo cáo (mua trong nước, nhập theo loại hình khác, chuyển kho, trả lại hàng mua trong nước).
    /// </summary>
    public static (CustomsCol Col, bool Scaled)? Material(CustomsStockMove m, string kind)
    {
        if (m.VoucherType == "CK") return null;
        if (m.QtyIn > 0)
        {
            if (m.VoucherType is "MH" or "NK" && ImportCodes[kind].Contains(m.CustomsType)) return (CustomsCol.In, false);
            if (m.VoucherType == "NK" && m.ForProduction && m.HeaderAccount?.StartsWith("621") == true) return (CustomsCol.In, true);   // nhập lại vật tư thừa từ xưởng
            return null;
        }
        if (m.QtyOut <= 0) return null;
        if (m.VoucherType == "TM")
            return ImportCodes[kind].Contains(m.SourceCustomsType) || ReexportCodes.Contains(m.CustomsType) ? (CustomsCol.Out1, false) : null;
        if (ReexportCodes.Contains(m.CustomsType)) return (CustomsCol.Out1, false);
        if (m.VoucherType == "HD") return (CustomsCol.Out2, true);
        if (m.VoucherType == "XK" && m.ForProduction) return (CustomsCol.Out3, true);
        return (CustomsCol.Out4, true);
    }

    /// <summary>Cột mẫu 26 của một biến động sản phẩm (sản xuất xuất khẩu). Null: nhập không từ sản xuất, không phải tái nhập (mua về…) — không thuộc mẫu.</summary>
    public static CustomsCol? Product(CustomsStockMove m, string kind)
    {
        if (m.VoucherType == "CK") return null;
        if (m.QtyIn > 0)
        {
            if (m.VoucherType == "NK" && m.ForProduction && m.HeaderAccount?.StartsWith("621") != true) return CustomsCol.In;
            if (m.VoucherType == "TL" && (m.CustomsType == ReimportCode || ExportCodes[kind].Contains(m.SourceCustomsType))) return CustomsCol.InReturn;
            return null;
        }
        if (m.QtyOut <= 0) return null;
        if (m.VoucherType == "HD") return ExportCodes[kind].Contains(m.CustomsType) ? CustomsCol.Out2 : m.CustomsType is null ? CustomsCol.Out1 : CustomsCol.Out3;
        return CustomsCol.Out3;
    }

    /// <summary>Cột mẫu 25 / 26 của một dòng sổ hàng của khách (271) — loại hình gia công. Phế liệu trả khách đã nằm trong phần đưa vào sản xuất.</summary>
    public static CustomsCol? Toll(string docKind) => docKind switch
    {
        "receive" or "carry_in" or "restore" => CustomsCol.In,
        "return" or "carry_out" => CustomsCol.Out1,
        "keep" => CustomsCol.Out2,
        "use" or "loss" => CustomsCol.Out3,
        "deliver" => CustomsCol.Out2,
        _ => null,
    };

    /// <summary>
    /// Cộng nhập - xuất - tồn từng mặt hàng. Tồn đầu kỳ: tồn cuối kỳ của bản đã chốt liền trước (prior), không có thì số nhập tay (opening), không có nữa thì cộng các biến động trước kỳ.
    /// </summary>
    /// <param name="moves">(mặt hàng, ngày, cột, số lượng) đã nhân phần nhập khẩu.</param>
    public static List<CustomsBalance> Ledger(IEnumerable<(int ItemId, DateTime Date, CustomsCol Col, decimal Qty)> moves, DateTime from, DateTime to,
        IReadOnlyDictionary<int, decimal> prior, IReadOnlyDictionary<int, decimal> opening, IEnumerable<int> scope)
    {
        var acc = new Dictionary<int, decimal[]>();
        var before = new Dictionary<int, decimal>();
        foreach (var (item, date, col, qty) in moves)
        {
            if (date.Date > to.Date) continue;
            if (date.Date < from.Date)
            {
                before[item] = before.GetValueOrDefault(item) + (col is CustomsCol.In or CustomsCol.InReturn ? qty : -qty);
                continue;
            }
            if (!acc.TryGetValue(item, out var a)) acc[item] = a = new decimal[6];
            a[(int)col] += qty;
        }
        static decimal R(decimal v) => decimal.Round(v, 6, MidpointRounding.AwayFromZero);
        return [.. acc.Keys.Concat(prior.Keys).Concat(opening.Keys).Concat(scope).Distinct().Select(item =>
        {
            var a = acc.GetValueOrDefault(item) ?? new decimal[6];
            var open = prior.TryGetValue(item, out var p) ? p : opening.TryGetValue(item, out var o) ? o : before.GetValueOrDefault(item);
            return new CustomsBalance(item, R(open), R(a[0]), R(a[1]), R(a[2]), R(a[3]), R(a[4]), R(a[5]));
        }).Where(b => b.Opening != 0 || b.In != 0 || b.InReturn != 0 || b.OutTotal != 0)];
    }
}
