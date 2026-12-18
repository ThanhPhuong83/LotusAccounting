using System.Globalization;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một chỉ tiêu báo cáo. Bold = dòng tổng, Level = thụt lề.</summary>
public sealed record FsLine(string Code, string Name, string? Formula, int Level = 0, bool Bold = false, string? Note = null);

/// <summary>Số dư một TK chi tiết theo đối tượng (đối tượng null với TK không theo dõi đối tượng).</summary>
public sealed record FsBalance(string Account, int? PartnerId, decimal NetDebit);

/// <summary>Phát sinh trong kỳ của TK (đã loại bút toán kết chuyển cuối kỳ), theo TK đối ứng.</summary>
public sealed record FsMovement(string Account, string Contra, decimal Debit, decimal Credit);

/// <summary>
/// Dữ liệu cho một cột báo cáo. Hàm trong công thức:
/// D(tk…) số dư Nợ ròng; C(tk…) số dư Có ròng; DP(tk…) tổng dư Nợ chi tiết theo đối tượng; CP(tk…) tổng dư Có chi tiết;
/// PD(tk…[@đối ứng…]) phát sinh Nợ ròng trong kỳ; PC(tk…) phát sinh Có ròng; [mã] tham chiếu chỉ tiêu;
/// BD(tk…) chênh lệch số dư Nợ ròng cuối kỳ − đầu kỳ (cần Opening); CASHOTHER() phát sinh TK tiền chưa dòng CF nào nhận;
/// CFA(đối ứng…) cả thu lẫn chi TK tiền (dòng 61: đối ứng giả "#FX" = bút toán đánh giá chênh lệch tỷ giá).
/// Mã TK là tiền tố: "211" gồm 2111, 2112…; "5" gồm mọi TK loại 5.
/// </summary>
public sealed class FsData(IReadOnlyList<FsBalance> balances, IReadOnlyList<FsMovement> movements, IReadOnlyList<FsBalance>? opening = null)
{
    public IReadOnlyList<FsBalance> Balances { get; } = balances;
    public IReadOnlyList<FsMovement> Movements { get; } = movements;
    /// <summary>Số dư đầu kỳ (cuối ngày trước Từ ngày) — cho BD() của lưu chuyển tiền tệ gián tiếp.</summary>
    public IReadOnlyList<FsBalance> Opening { get; } = opening ?? [];
}

public static class FinancialReports
{
    public const string Disclaimer =
        "Mẫu chỉ tiêu theo bố cục báo cáo tài chính doanh nghiệp phổ biến; kế toán trưởng cần rà soát công thức theo chế độ kế toán đang áp dụng (TT99/2025).";

    public static readonly FsLine[] BalanceSheet =
    [
        new("", "TÀI SẢN", null, 0, true),
        new("100", "A. TÀI SẢN NGẮN HẠN", "[110]+[120]+[130]+[140]+[150]", 0, true),
        new("110", "I. Tiền và các khoản tương đương tiền", "[111]+[112]", 1, true),
        new("111", "1. Tiền", "D(111,112,113)", 2),
        new("112", "2. Các khoản tương đương tiền", null, 2),
        new("120", "II. Đầu tư tài chính ngắn hạn", "[121]+[122]+[123]", 1, true),
        new("121", "1. Chứng khoán kinh doanh", "D(121)", 2),
        new("122", "2. Dự phòng giảm giá chứng khoán kinh doanh (*)", "D(2291)", 2),
        new("123", "3. Đầu tư nắm giữ đến ngày đáo hạn", "D(128)", 2),
        new("130", "III. Các khoản phải thu ngắn hạn", "[131]+[132]+[136]+[137]+[139]", 1, true),
        new("131", "1. Phải thu ngắn hạn của khách hàng", "DP(131)", 2),
        new("132", "2. Trả trước cho người bán ngắn hạn", "DP(331)", 2),
        new("136", "3. Phải thu ngắn hạn khác", "DP(136,1388,141,244,332,334,335,336,337,3381,3382,3383,3384,3386,3388,344)", 2,
            Note: "Gồm phải thu theo tiến độ kế hoạch hợp đồng xây dựng (dư Nợ TK 337)"),
        new("137", "4. Dự phòng phải thu ngắn hạn khó đòi (*)", "D(2293)", 2),
        new("139", "5. Tài sản thiếu chờ xử lý", "D(1381)", 2),
        new("140", "IV. Hàng tồn kho", "[141]+[149]", 1, true),
        new("141", "1. Hàng tồn kho", "D(151,152,153,154,155,156,157,158)", 2),
        new("149", "2. Dự phòng giảm giá hàng tồn kho (*)", "D(2294)", 2),
        new("150", "V. Tài sản ngắn hạn khác", "[151]+[152]+[153]", 1, true),
        new("151", "1. Chi phí trả trước ngắn hạn", "D(242)", 2),
        new("152", "2. Thuế GTGT được khấu trừ", "D(133)", 2),
        new("153", "3. Thuế và các khoản khác phải thu Nhà nước", "DP(333)", 2),
        new("200", "B. TÀI SẢN DÀI HẠN", "[220]+[230]+[240]+[250]+[260]", 0, true),
        new("220", "I. Tài sản cố định", "[221]+[224]+[227]", 1, true),
        new("221", "1. Tài sản cố định hữu hình", "[222]+[223]", 2, true),
        new("222", "- Nguyên giá", "D(211)", 3),
        new("223", "- Giá trị hao mòn luỹ kế (*)", "D(2141)", 3),
        new("224", "2. Tài sản cố định thuê tài chính", "[225]+[226]", 2, true),
        new("225", "- Nguyên giá", "D(212)", 3),
        new("226", "- Giá trị hao mòn luỹ kế (*)", "D(2142)", 3),
        new("227", "3. Tài sản cố định vô hình", "[228]+[229]", 2, true),
        new("228", "- Nguyên giá", "D(213)", 3),
        new("229", "- Giá trị hao mòn luỹ kế (*)", "D(2143)", 3),
        new("230", "II. Bất động sản đầu tư", "[231]+[232]", 1, true),
        new("231", "- Nguyên giá", "D(217)", 3),
        new("232", "- Giá trị hao mòn luỹ kế (*)", "D(2147)", 3),
        new("240", "III. Tài sản dở dang dài hạn", "[242]", 1, true),
        new("242", "1. Chi phí xây dựng cơ bản dở dang", "D(241)", 2),
        new("250", "IV. Đầu tư tài chính dài hạn", "[251]+[252]+[253]+[254]", 1, true),
        new("251", "1. Đầu tư vào công ty con", "D(221)", 2),
        new("252", "2. Đầu tư vào công ty liên doanh, liên kết", "D(222)", 2),
        new("253", "3. Đầu tư góp vốn vào đơn vị khác", "D(228)", 2),
        new("254", "4. Dự phòng đầu tư tài chính dài hạn (*)", "D(2292)", 2),
        new("260", "V. Tài sản dài hạn khác", "[261]+[262]", 1, true),
        new("261", "1. Chi phí trả trước dài hạn", "D(" + LongTermLoanPrefix + "242)", 2,
            Note: "Phần chi phí trả trước còn phân bổ sau 12 tháng kể từ ngày báo cáo, theo lịch phân bổ ở danh mục chi phí trả trước"),
        new("262", "2. Tài sản thuế thu nhập hoãn lại", "D(243)", 2),
        new("270", "TỔNG CỘNG TÀI SẢN", "[100]+[200]", 0, true),
        new("", "NGUỒN VỐN", null, 0, true),
        new("300", "C. NỢ PHẢI TRẢ", "[310]+[330]", 0, true),
        new("310", "I. Nợ ngắn hạn", "[311]+[312]+[313]+[314]+[315]+[318]+[319]+[320]+[321]+[322]", 1, true),
        new("311", "1. Phải trả người bán ngắn hạn", "CP(331)", 2),
        new("312", "2. Người mua trả tiền trước ngắn hạn", "CP(131)", 2),
        new("313", "3. Thuế và các khoản phải nộp Nhà nước", "CP(333)", 2),
        new("314", "4. Phải trả người lao động", "CP(334)", 2),
        new("315", "5. Chi phí phải trả ngắn hạn", "CP(335)", 2),
        new("318", "6. Doanh thu chưa thực hiện ngắn hạn", "C(3387)", 2),
        new("319", "7. Phải trả ngắn hạn khác", "CP(136,1388,141,244,332,336,337,3381,3382,3383,3384,3386,3388,344)", 2,
            Note: "Gồm cổ tức, lợi nhuận phải trả (dư Có TK 332), phải trả theo tiến độ kế hoạch hợp đồng xây dựng (dư Có TK 337)"),
        new("320", "8. Vay và nợ thuê tài chính ngắn hạn", "C(341)", 2),
        new("321", "9. Dự phòng phải trả ngắn hạn", "C(352)", 2),
        new("322", "10. Quỹ khen thưởng, phúc lợi", "C(353)", 2),
        new("330", "II. Nợ dài hạn", "[338]+[341]+[343]", 1, true),
        // Phần dài hạn của TK 341 theo khế ước vay (gốc đến hạn sau 12 tháng) — FinancialEndpoints tách sang TK tạm "L341…" khi lập B01.
        new("338", "1. Vay và nợ thuê tài chính dài hạn", "C(" + LongTermLoanPrefix + "341)", 2),
        new("341", "2. Thuế thu nhập hoãn lại phải trả", "C(347)", 2),
        new("343", "3. Quỹ phát triển khoa học và công nghệ", "C(356)", 2),
        new("400", "D. VỐN CHỦ SỞ HỮU", "[410]", 0, true),
        new("410", "I. Vốn chủ sở hữu", "[411]+[412]+[414]+[415]+[416]+[417]+[418]+[420]+[421]+[422]", 1, true),
        new("411", "1. Vốn góp của chủ sở hữu", "C(4111)", 2),
        new("412", "2. Thặng dư vốn cổ phần", "C(4112)", 2),
        new("414", "3. Vốn khác của chủ sở hữu", "C(4118)", 2),
        new("415", "4. Cổ phiếu quỹ (*)", "C(419)", 2),
        new("416", "5. Chênh lệch đánh giá lại tài sản", "C(412)", 2),
        new("417", "6. Chênh lệch tỷ giá hối đoái", "C(413)", 2),
        new("418", "7. Quỹ đầu tư phát triển", "C(414)", 2),
        new("420", "8. Quỹ khác thuộc vốn chủ sở hữu", "C(418)", 2),
        new("421", "9. Lợi nhuận sau thuế chưa phân phối", "[421a]+[421b]", 2, true),
        new("421a", "- LNST chưa phân phối luỹ kế đến cuối kỳ trước", "C(4211)", 3),
        new("421b", "- LNST chưa phân phối kỳ này", "C(4212)+C(5,6,7,8,9)", 3, false, "Gồm cả lãi/lỗ chưa kết chuyển"),
        new("422", "10. Nguồn vốn đầu tư XDCB", "C(441)", 2),
        new("440", "TỔNG CỘNG NGUỒN VỐN", "[300]+[400]", 0, true),
    ];

    public static readonly FsLine[] IncomeStatement =
    [
        new("01", "1. Doanh thu bán hàng và cung cấp dịch vụ", "PC(511)"),
        new("02", "2. Các khoản giảm trừ doanh thu", "PD(521)"),
        new("10", "3. Doanh thu thuần về bán hàng và cung cấp dịch vụ", "[01]-[02]", 0, true),
        new("11", "4. Giá vốn hàng bán", "PD(632)"),
        new("20", "5. Lợi nhuận gộp về bán hàng và cung cấp dịch vụ", "[10]-[11]", 0, true),
        new("21", "6. Doanh thu hoạt động tài chính", "PC(515)"),
        new("22", "7. Chi phí tài chính", "PD(635)"),
        new("23", "- Trong đó: Chi phí lãi vay", "PD(635@335,341)", 1),
        new("25", "8. Chi phí bán hàng", "PD(641)"),
        new("26", "9. Chi phí quản lý doanh nghiệp", "PD(642)"),
        new("30", "10. Lợi nhuận thuần từ hoạt động kinh doanh", "[20]+[21]-[22]-[25]-[26]", 0, true),
        new("31", "11. Thu nhập khác", "PC(711)"),
        new("32", "12. Chi phí khác", "PD(811)"),
        new("40", "13. Lợi nhuận khác", "[31]-[32]", 0, true),
        new("50", "14. Tổng lợi nhuận kế toán trước thuế", "[30]+[40]", 0, true),
        new("51", "15. Chi phí thuế TNDN hiện hành", "PD(8211)"),
        new("52", "16. Chi phí thuế TNDN hoãn lại", "PD(8212)"),
        new("60", "17. Lợi nhuận sau thuế thu nhập doanh nghiệp", "[50]-[51]-[52]", 0, true),
    ];

    /// <summary>
    /// Lưu chuyển tiền tệ trực tiếp: phân loại phát sinh của TK tiền (111/112/113) theo TK đối ứng.
    /// CF(đối ứng…) thu (Nợ TK tiền), CFO(đối ứng…) chi (Có TK tiền, ghi âm); dòng 06/07 nhận phần còn lại.
    /// </summary>
    public static readonly FsLine[] CashFlow =
    [
        new("", "I. Lưu chuyển tiền từ hoạt động kinh doanh", null, 0, true),
        new("01", "1. Tiền thu từ bán hàng, cung cấp dịch vụ và doanh thu khác", "CF(131,511,3387,3331)", 1),
        new("02", "2. Tiền chi trả cho người cung cấp hàng hoá và dịch vụ", "CFO(331,15,133,621,627,632,641,642,242,154)", 1),
        new("03", "3. Tiền chi trả cho người lao động", "CFO(334)", 1),
        new("04", "4. Tiền lãi vay đã trả", "CFO(635,335)", 1),
        new("05", "5. Thuế thu nhập doanh nghiệp đã nộp", "CFO(3334)", 1),
        new("06", "6. Tiền thu khác từ hoạt động kinh doanh", "CF(*)", 1),
        new("07", "7. Tiền chi khác cho hoạt động kinh doanh", "CFO(*)", 1),
        new("20", "Lưu chuyển tiền thuần từ hoạt động kinh doanh", "[01]+[02]+[03]+[04]+[05]+[06]+[07]", 0, true),
        new("", "II. Lưu chuyển tiền từ hoạt động đầu tư", null, 0, true),
        new("21", "1. Tiền chi để mua sắm, xây dựng TSCĐ và các tài sản dài hạn khác", "CFO(211,212,213,217,241)", 1),
        new("22", "2. Tiền thu từ thanh lý, nhượng bán TSCĐ và các tài sản dài hạn khác", "CF(211,212,213,217,241)", 1),
        new("23", "3. Tiền chi cho vay, mua các công cụ nợ của đơn vị khác", "CFO(128,121)", 1),
        new("24", "4. Tiền thu hồi cho vay, bán lại các công cụ nợ của đơn vị khác", "CF(128,121)", 1),
        new("25", "5. Tiền chi đầu tư góp vốn vào đơn vị khác", "CFO(221,222,228)", 1),
        new("26", "6. Tiền thu hồi đầu tư góp vốn vào đơn vị khác", "CF(221,222,228)", 1),
        new("27", "7. Tiền thu lãi cho vay, cổ tức và lợi nhuận được chia", "CF(515)", 1),
        new("30", "Lưu chuyển tiền thuần từ hoạt động đầu tư", "[21]+[22]+[23]+[24]+[25]+[26]+[27]", 0, true),
        new("", "III. Lưu chuyển tiền từ hoạt động tài chính", null, 0, true),
        new("31", "1. Tiền thu từ phát hành cổ phiếu, nhận vốn góp của chủ sở hữu", "CF(411)", 1),
        new("32", "2. Tiền trả lại vốn góp cho các chủ sở hữu, mua lại cổ phiếu", "CFO(411,419)", 1),
        new("33", "3. Tiền thu từ đi vay", "CF(341)", 1),
        new("34", "4. Tiền trả nợ gốc vay", "CFO(341)", 1),
        new("36", "5. Cổ tức, lợi nhuận đã trả cho chủ sở hữu", "CFO(421,332)", 1),
        new("40", "Lưu chuyển tiền thuần từ hoạt động tài chính", "[31]+[32]+[33]+[34]+[36]", 0, true),
        new("50", "Lưu chuyển tiền thuần trong kỳ", "[20]+[30]+[40]", 0, true),
        new("60", "Tiền và tương đương tiền đầu kỳ", "OPEN(111,112,113)", 0, true),
        new("61", "Ảnh hưởng của thay đổi tỷ giá hối đoái quy đổi ngoại tệ", "CFA(#FX)"),
        new("70", "Tiền và tương đương tiền cuối kỳ", "[50]+[60]+[61]", 0, true),
    ];

    /// <summary>
    /// Lưu chuyển tiền tệ gián tiếp: lợi nhuận trước thuế điều chỉnh khoản phi tiền tệ và biến động vốn lưu động.
    /// Hoạt động đầu tư, tài chính và tiền lãi vay / thuế TNDN đã trả lấy theo phát sinh TK tiền như phương pháp trực tiếp.
    /// Mua tài sản dài hạn chưa trả tiền (Nợ 211…241 / Có 331) là nghiệp vụ phi tiền tệ: loại khỏi biến động phải trả (dòng 11).
    /// Dòng 16 nhận phần dòng tiền kinh doanh chưa giải thích được bằng các dòng trên (chi quỹ khen thưởng, TK chưa phân loại…)
    /// để tiền cuối kỳ luôn khớp sổ; kế toán rà soát khi dòng này lớn.
    /// </summary>
    public static readonly FsLine[] CashFlowIndirect =
    [
        new("", "I. Lưu chuyển tiền từ hoạt động kinh doanh", null, 0, true),
        new("01", "1. Lợi nhuận trước thuế", "PC(511)-PD(521)-PD(632)+PC(515)-PD(635)-PD(641)-PD(642)+PC(711)-PD(811)", 1, true),
        new("", "2. Điều chỉnh cho các khoản", null, 1),
        new("02", "- Khấu hao TSCĐ và BĐSĐT", "PC(214@6)", 2),
        new("03", "- Các khoản dự phòng", "PC(229,352@6)", 2),
        new("04", "- Lãi, lỗ chênh lệch tỷ giá hối đoái do đánh giá lại các khoản mục tiền tệ có gốc ngoại tệ", "-[61]", 2, false, "Phần của tiền (dòng 61)"),
        new("05", "- Lãi, lỗ từ hoạt động đầu tư", "-PC(515)+PC(515@#FX)+PD(811@211,212,213,217)-PC(711@211,212,213,217)", 2),
        new("06", "- Chi phí lãi vay", "PD(635@335,341,111,112,113)", 2),
        new("07", "- Các khoản điều chỉnh khác", null, 2),
        new("08", "3. Lợi nhuận từ hoạt động kinh doanh trước thay đổi vốn lưu động", "[01]+[02]+[03]+[04]+[05]+[06]+[07]", 1, true),
        new("09", "- Tăng, giảm các khoản phải thu", "-BD(131,136,138,141,133,244)", 2),
        new("10", "- Tăng, giảm hàng tồn kho", "-BD(151,152,153,154,155,156,157,621,622,623,627)", 2, false, "Gồm chi phí SX chưa tính giá thành"),
        new("11", "- Tăng, giảm các khoản phải trả (không kể lãi vay phải trả, thuế TNDN phải nộp)",
            "-BD(331,3331,3332,3333,3335,3336,3337,3338,3339,334,336,338,344)-PC(331@211,212,213,217,241)", 2, false,
            "Không gồm nợ mua tài sản dài hạn chưa trả"),
        new("12", "- Tăng, giảm chi phí trả trước", "-BD(242)", 2),
        new("13", "- Tăng, giảm chứng khoán kinh doanh", null, 2, false, "Ở dòng 23, 24"),
        new("14", "- Tiền lãi vay đã trả", "CFO(635,335)", 2),
        new("15", "- Thuế thu nhập doanh nghiệp đã nộp", "CFO(3334)", 2),
        new("16", "- Tiền thu, chi khác từ hoạt động kinh doanh", "CASHOTHER()-[08]-[09]-[10]-[11]-[12]-[13]", 2, false, "Gồm chênh lệch chưa phân loại"),
        new("20", "Lưu chuyển tiền thuần từ hoạt động kinh doanh", "[08]+[09]+[10]+[11]+[12]+[13]+[14]+[15]+[16]", 0, true),
        .. CashFlow.SkipWhile(l => l.Code != "20").Skip(1),
    ];

    /// <summary>Tiền tố TK tạm nhận phần dài hạn của số dư TK vay / chi phí trả trước khi lập B01 (vd "L3411", "L242").</summary>
    public const string LongTermLoanPrefix = "L";

    /// <summary>
    /// Tách số dư Có TK vay thành ngắn hạn (giữ TK gốc) và dài hạn (TK tạm L + TK gốc) theo số dài hạn của từng TK; không tách quá số dư Có của TK.
    /// Trả số dư mới và phần đã tách theo TK.
    /// </summary>
    public static (List<FsBalance> Balances, Dictionary<string, decimal> Moved) SplitLongTermLoans(IReadOnlyList<FsBalance> balances,
        IReadOnlyDictionary<string, decimal> longTermByAccount)
    {
        var list = balances.ToList();
        var moved = new Dictionary<string, decimal>();
        foreach (var (acc, lt) in longTermByAccount)
        {
            var credit = -list.Where(b => b.Account == acc).Sum(b => b.NetDebit);
            var amount = Math.Min(lt, Math.Max(0, credit));
            if (amount <= 0) continue;
            list.Add(new FsBalance(acc, null, amount));
            list.Add(new FsBalance(LongTermLoanPrefix + acc, null, -amount));
            moved[acc] = amount;
        }
        return (list, moved);
    }

    /// <summary>
    /// Tách số dư Nợ TK 242 thành ngắn hạn (giữ TK gốc, B01 [151]) và dài hạn (TK tạm L + TK gốc, B01 [261]) theo phần còn phân bổ sau 12 tháng
    /// của từng TK; không tách quá số dư Nợ của TK. Trả số dư mới và phần đã tách theo TK.
    /// </summary>
    public static (List<FsBalance> Balances, Dictionary<string, decimal> Moved) SplitLongTermPrepaid(IReadOnlyList<FsBalance> balances,
        IReadOnlyDictionary<string, decimal> longTermByAccount)
    {
        var list = balances.ToList();
        var moved = new Dictionary<string, decimal>();
        foreach (var (acc, lt) in longTermByAccount)
        {
            var debit = list.Where(b => b.Account == acc).Sum(b => b.NetDebit);
            var amount = Math.Min(lt, Math.Max(0, debit));
            if (amount <= 0) continue;
            list.Add(new FsBalance(acc, null, -amount));
            list.Add(new FsBalance(LongTermLoanPrefix + acc, null, amount));
            moved[acc] = amount;
        }
        return (list, moved);
    }

    public static FsLine[] Template(string code) => code switch
    {
        "B01" => BalanceSheet,
        "B02" => IncomeStatement,
        "B03" => CashFlow,
        "B03I" => CashFlowIndirect,
        _ => throw new ErpException("Mẫu báo cáo không hợp lệ."),
    };

    static bool Match(string account, IEnumerable<string> prefixes) => prefixes.Any(p => account.StartsWith(p, StringComparison.Ordinal));

    /// <summary>Tính mọi chỉ tiêu. openingCash dùng cho OPEN() ở báo cáo lưu chuyển tiền tệ.</summary>
    public static Dictionary<string, decimal> Evaluate(FsLine[] lines, FsData data, decimal openingCash = 0)
    {
        var values = new Dictionary<string, decimal>();
        var byCode = lines.Where(l => l.Code.Length > 0).ToDictionary(l => l.Code);

        // Dòng tiền: chia phát sinh TK tiền theo dòng chỉ định; phần còn lại vào 06/07.
        var cashRules = lines.Where(l => l.Formula?.StartsWith("CF") == true && !l.Formula.Contains('*'))
            .Select(l => (l.Code, In: !l.Formula!.StartsWith("CFO("), Out: !l.Formula!.StartsWith("CF("), Prefixes: Args(l.Formula!)))
            .ToList();
        var cash = new Dictionary<string, decimal>();
        var hasCash = lines.Any(l => l.Formula?.StartsWith("CF") == true || l.Formula?.Contains("CASHOTHER") == true);
        // Phần không dòng nào nhận: vào dòng CF(*)/CFO(*) nếu mẫu có, nếu không vào CASHOTHER().
        const string Other = "\u0000other";
        var inOther = lines.FirstOrDefault(l => l.Formula == "CF(*)")?.Code ?? Other;
        var outOther = lines.FirstOrDefault(l => l.Formula == "CFO(*)")?.Code ?? Other;
        foreach (var m in data.Movements.Where(m => hasCash && Match(m.Account, ["111", "112", "113"]) && !Match(m.Contra, ["111", "112", "113"])))
        {
            if (m.Debit != 0)
            {
                var rule = cashRules.FirstOrDefault(r => r.In && Match(m.Contra, r.Prefixes));
                var code = rule.Code ?? inOther;
                cash[code] = cash.GetValueOrDefault(code) + m.Debit;
            }
            if (m.Credit != 0)
            {
                var rule = cashRules.FirstOrDefault(r => r.Out && Match(m.Contra, r.Prefixes));
                var code = rule.Code ?? outOther;
                cash[code] = cash.GetValueOrDefault(code) - m.Credit;
            }
        }

        decimal Eval(string code, HashSet<string> stack)
        {
            if (values.TryGetValue(code, out var v)) return v;
            if (!byCode.TryGetValue(code, out var line)) throw new ErpException($"Công thức tham chiếu chỉ tiêu không có: {code}.");
            if (!stack.Add(code)) throw new ErpException($"Công thức chỉ tiêu {code} tự tham chiếu vòng.");
            var result = line.Formula is null ? 0 : Formula(line.Formula, line.Code, stack);
            stack.Remove(code);
            values[code] = result;
            return result;
        }

        decimal Formula(string f, string lineCode, HashSet<string> stack)
        {
            decimal total = 0;
            foreach (var (sign, term) in Terms(f))
            {
                decimal t;
                if (term.StartsWith('[')) t = Eval(term.Trim('[', ']'), stack);
                else
                {
                    var fn = term[..term.IndexOf('(')];
                    var args = Args(term);
                    t = fn switch
                    {
                        "D" => data.Balances.Where(b => Match(b.Account, args)).Sum(b => b.NetDebit),
                        "C" => -data.Balances.Where(b => Match(b.Account, args)).Sum(b => b.NetDebit),
                        "DP" => PartnerSides(args).Where(x => x > 0).Sum(),
                        "CP" => -PartnerSides(args).Where(x => x < 0).Sum(),
                        "PD" => Period(term, debit: true),
                        "PC" => Period(term, debit: false),
                        "CF" or "CFO" or "CFA" => cash.GetValueOrDefault(lineCode),
                        "CASHOTHER" => cash.GetValueOrDefault(Other),
                        "BD" => data.Balances.Where(b => Match(b.Account, args)).Sum(b => b.NetDebit)
                                - data.Opening.Where(b => Match(b.Account, args)).Sum(b => b.NetDebit),
                        "OPEN" => openingCash,
                        _ => throw new ErpException($"Hàm công thức không hỗ trợ: {fn}."),
                    };
                }
                total += sign * t;
            }
            return total;
        }

        // Dư Nợ/Có chi tiết: gộp theo (TK, đối tượng) rồi tách dấu.
        IEnumerable<decimal> PartnerSides(string[] prefixes) =>
            data.Balances.Where(b => Match(b.Account, prefixes)).GroupBy(b => (b.Account, b.PartnerId)).Select(g => g.Sum(b => b.NetDebit));

        decimal Period(string term, bool debit)
        {
            var inner = term[(term.IndexOf('(') + 1)..^1];
            var parts = inner.Split('@');
            var accounts = parts[0].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var contras = parts.Length > 1 ? parts[1].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) : null;
            var rows = data.Movements.Where(m => Match(m.Account, accounts) && (contras is null || Match(m.Contra, contras)));
            var net = rows.Sum(m => m.Debit - m.Credit);
            return debit ? net : -net;
        }

        foreach (var l in lines.Where(l => l.Code.Length > 0)) Eval(l.Code, []);
        return values;
    }

    /// <summary>TK có số dư nhưng không chỉ tiêu nào của mẫu lấy tới (làm lệch tổng tài sản / nguồn vốn).</summary>
    public static List<string> UnmappedAccounts(FsLine[] lines, IEnumerable<FsBalance> balances)
    {
        var prefixes = lines.Where(l => l.Formula is not null)
            .SelectMany(l => Terms(l.Formula!).Select(t => t.Term))
            .Where(t => !t.StartsWith('[') && t.Contains('('))
            .SelectMany(Args)
            .Distinct().ToList();
        return balances.GroupBy(b => b.Account).Where(g => g.Sum(b => b.NetDebit) != 0 && !Match(g.Key, prefixes))
            .Select(g => g.Key).OrderBy(a => a).ToList();
    }

    private static string[] Args(string term)
    {
        var open = term.IndexOf('(');
        var inner = term[(open + 1)..term.LastIndexOf(')')];
        return inner.Split('@')[0].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    }

    private static IEnumerable<(int Sign, string Term)> Terms(string formula)
    {
        var sign = 1;
        var depth = 0;
        var start = 0;
        var f = formula.Replace(" ", "");
        for (var i = 0; i <= f.Length; i++)
        {
            if (i < f.Length && f[i] == '(') depth++;
            if (i < f.Length && f[i] == ')') depth--;
            if (i == f.Length || (depth == 0 && (f[i] == '+' || f[i] == '-') && i > 0))
            {
                var term = f[start..i];
                if (term.Length > 0) yield return (sign, term);
                if (i < f.Length) sign = f[i] == '-' ? -1 : 1;
                start = i + 1;
            }
            else if (i == 0 && (f[0] == '-' || f[0] == '+'))
            {
                sign = f[0] == '-' ? -1 : 1;
                start = 1;
            }
        }
    }

    public static string Fmt(decimal v) => v.ToString("#,0", CultureInfo.GetCultureInfo("vi-VN"));
}
