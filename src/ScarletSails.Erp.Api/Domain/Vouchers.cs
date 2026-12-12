using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Phía của TK tiền ở đầu phiếu: phiếu thu/báo có ghi Nợ TK tiền, phiếu chi/báo nợ ghi Có.</summary>
public enum HeaderSide { None, Debit, Credit }

/// <param name="System">Chứng từ do nghiệp vụ cuối kỳ tự lập — không lập/sửa/xoá tay qua /vouchers.</param>
public sealed record VoucherTypeDef(string Code, string Name, HeaderSide Side, string DefaultAccount, bool UsesBank, bool System = false);

public static class VoucherTypes
{
    public static readonly VoucherTypeDef[] All =
    [
        new("PT", "Phiếu thu tiền mặt", HeaderSide.Debit, "1111", false),
        new("PC", "Phiếu chi tiền mặt", HeaderSide.Credit, "1111", false),
        new("BC", "Giấy báo có", HeaderSide.Debit, "1121", true),
        new("BN", "Giấy báo nợ", HeaderSide.Credit, "1121", true),
        new("PK", "Phiếu kế toán", HeaderSide.None, "", false),
        new("KH", "Khấu hao TSCĐ", HeaderSide.None, "", false, true),
        new("PB", "Phân bổ công cụ dụng cụ, chi phí trả trước", HeaderSide.None, "", false, true),
        new("DT", "Phân bổ doanh thu chưa thực hiện", HeaderSide.None, "", false, true),
        new("GT", "Kết chuyển chi phí sản xuất", HeaderSide.None, "", false, true),
        new("TG", "Đánh giá chênh lệch tỷ giá", HeaderSide.None, "", false, true),
        new("KT", "Khấu trừ thuế GTGT", HeaderSide.None, "", false, true),
        new("LV", "Trích lãi vay", HeaderSide.None, "", false, true),
        new("KC", "Kết chuyển lãi lỗ cuối kỳ", HeaderSide.None, "", false, true),
        new("LG", "Hạch toán tiền lương", HeaderSide.None, "", false, true),
        new("NS", "Chi phí nhân sự từ HRM", HeaderSide.None, "", false, true),
        new("LN", "Kết chuyển lợi nhuận năm trước", HeaderSide.None, "", false, true),
        new("TS", "Ghi tăng tài sản", HeaderSide.None, "", false, true),
        new("GG", "Ghi giảm tài sản", HeaderSide.None, "", false, true),
        new("DL", "Đánh giá lại tài sản", HeaderSide.None, "", false, true),
        new("NT", "Thuế nhà thầu nước ngoài", HeaderSide.None, "", false, true),
        new("NH", "Nhận hoá đơn mua hàng", HeaderSide.None, "", false, true),
        new("CT", "Trích trước chiết khấu thương mại", HeaderSide.None, "", false, true),
        new("HT", "Hoàn nhập trích trước chiết khấu thương mại", HeaderSide.None, "", false, true),
    ];

    public static VoucherTypeDef Get(string? code)
        => All.FirstOrDefault(t => t.Code == code?.Trim().ToUpperInvariant())
           ?? throw new ErpException($"Loại chứng từ '{code}' không hợp lệ.");
}

public sealed record AccountInfo(string Code, string Name, bool IsDetail, bool TrackPartner, bool IsActive);

/// <param name="VatRate">Thuế suất (%) — chỉ ở dòng hạch toán thuế GTGT ghi tay (Nợ 133 / Có 3331).</param>
/// <param name="VatBase">Giá trị hàng hoá, dịch vụ chưa thuế của dòng thuế đó (nguyên tệ như Amount).</param>
/// <param name="AmountVnd">Chỉ dùng nội bộ (bút toán huỷ sao lại đúng VND của dòng gốc): VND cố định thay cho nguyên tệ × tỷ giá. API bỏ trường này.</param>
/// <param name="FxAdjust">Dòng chênh lệch tỷ giá ghi sổ (nguyên tệ 0, chỉ VND) — chỉ dùng nội bộ.</param>
/// <param name="FxContra">Dòng chênh lệch: TK Nợ của dòng gốc (xếp dòng lưu chuyển tiền tệ) — chỉ dùng nội bộ.</param>
/// <param name="InvoiceNo">Dòng thuế GTGT ghi tay: hoá đơn riêng của dòng (ký hiệu, số, ngày, tên + MST người bán / người mua) — lên bảng kê thay
/// thông tin đầu chứng từ. Trống: theo đầu chứng từ.</param>
public sealed record VoucherLineInput(
    string? DebitAccount, string? CreditAccount, decimal Amount, string? Description, int? PartnerId, int? JobId,
    decimal? VatRate = null, decimal? VatBase = null, bool CreditJobSplit = false, int? CreditJobId = null, int? LoanId = null,
    decimal? AmountVnd = null, bool FxAdjust = false, string? FxContra = null,
    string? InvoiceSeries = null, string? InvoiceNo = null, DateTime? InvoiceDate = null, string? InvoicePartnerName = null, string? InvoiceTaxCode = null,
    int? ExpenseItemId = null, int? StatCodeId = null);

/// <summary>Hoá đơn riêng của dòng thuế GTGT ghi tay (đã chuẩn hoá).</summary>
public sealed record LineInvoice(string? Series, string? No, DateTime? Date, string? PartnerName, string? TaxCode);

/// <param name="FxBaseVnd">Tỷ giá ghi sổ: VND theo tỷ giá chứng từ trước khi quy đổi (lưu để tính lại khi sửa chứng từ cũ); null = như AmountVnd.</param>
public sealed record NormalizedLine(
    int LineNo, string DebitAccount, string CreditAccount, decimal Amount, decimal AmountVnd,
    string? Description, int? PartnerId, int? JobId, decimal? VatRate = null, decimal? VatBaseVnd = null,
    bool CreditJobSplit = false, int? CreditJobId = null, int? LoanId = null, bool FxAdjust = false, string? FxContra = null,
    decimal? FxBaseVnd = null, LineInvoice? Invoice = null, int? ExpenseItemId = null, int? StatCodeId = null);

public static class VoucherRules
{
    /// <summary>
    /// Chuẩn hoá và kiểm dòng hạch toán. Với phiếu thu/chi/báo nợ/báo có, phía TK tiền
    /// luôn lấy theo đầu phiếu; người dùng chỉ nhập TK đối ứng.
    /// </summary>
    public static List<NormalizedLine> NormalizeLines(
        VoucherTypeDef type,
        string? headerAccount,
        int? headerPartnerId,
        string currency,
        decimal exchangeRate,
        IReadOnlyList<VoucherLineInput> lines,
        IReadOnlyDictionary<string, AccountInfo> accounts)
    {
        if (lines.Count == 0) throw new ErpException("Chứng từ phải có ít nhất một dòng hạch toán.");
        if (exchangeRate <= 0) throw new ErpException("Tỷ giá phải lớn hơn 0.");
        var isVnd = currency == "VND";
        var rate = isVnd ? 1m : exchangeRate;

        string? header = null;
        if (type.Side != HeaderSide.None)
        {
            header = string.IsNullOrWhiteSpace(headerAccount) ? type.DefaultAccount : headerAccount.Trim();
            RequireDetail(header, accounts, "TK tiền ở đầu phiếu");
        }

        var result = new List<NormalizedLine>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            var row = i + 1;
            var debit = (type.Side == HeaderSide.Debit ? header : l.DebitAccount?.Trim()) ?? "";
            var credit = (type.Side == HeaderSide.Credit ? header : l.CreditAccount?.Trim()) ?? "";

            if (debit.Length == 0) throw new ErpException($"Dòng {row}: chưa nhập TK Nợ.");
            if (credit.Length == 0) throw new ErpException($"Dòng {row}: chưa nhập TK Có.");
            // Trùng TK chỉ hợp lệ khi chuyển giữa hai vụ việc (vd 154 bước trước → 154 bước sau trong giá thành phân bước).
            if (debit == credit && !(l.CreditJobSplit && l.JobId != l.CreditJobId))
                throw new ErpException($"Dòng {row}: TK Nợ và TK Có không được trùng nhau.");
            if (l.FxAdjust ? l.Amount != 0 || l.AmountVnd is not > 0 : l.Amount <= 0) throw new ErpException($"Dòng {row}: số tiền phải lớn hơn 0.");
            if (decimal.Round(l.Amount, isVnd ? 0 : 2) != l.Amount)
                throw new ErpException($"Dòng {row}: số tiền {(isVnd ? "VND không có số lẻ" : "chỉ được 2 số lẻ")}.");

            var debitAcc = RequireDetail(debit, accounts, $"Dòng {row}: TK Nợ");
            var creditAcc = RequireDetail(credit, accounts, $"Dòng {row}: TK Có");

            var partner = l.PartnerId ?? headerPartnerId;
            if ((debitAcc.TrackPartner || creditAcc.TrackPartner) && partner is null)
            {
                var acc = debitAcc.TrackPartner ? debitAcc : creditAcc;
                throw new ErpException($"Dòng {row}: TK {acc.Code} theo dõi theo đối tượng, cần chọn khách hàng/nhà cung cấp.");
            }

            var vnd = l.AmountVnd is decimal fixedVnd ? decimal.Round(fixedVnd, 0, MidpointRounding.AwayFromZero) : decimal.Round(l.Amount * rate, 0, MidpointRounding.AwayFromZero);
            var (vatRate, vatBase) = VatInfo(row, debit, credit, l, rate);
            result.Add(new NormalizedLine(row, debit, credit, l.Amount, vnd,
                string.IsNullOrWhiteSpace(l.Description) ? null : l.Description.Trim(), partner, l.JobId, vatRate, vatBase,
                l.CreditJobSplit, l.CreditJobSplit ? l.CreditJobId : null, LoanOf(row, debit, credit, l.LoanId), l.FxAdjust, l.FxAdjust ? l.FxContra : null,
                Invoice: InvoiceOf(row, debit, credit, l), ExpenseItemId: l.ExpenseItemId, StatCodeId: l.StatCodeId));
        }
        return result;
    }

    /// <summary>Khế ước vay chỉ ghi ở dòng có TK vay (341), chi phí lãi vay (635) hoặc lãi vay phải trả (335).</summary>
    /// <summary>TK ghi được khế ước: vay (341, lãi 635, lãi phải trả 335); cho vay (121): gốc 128x / 228x, lãi 515, lãi dự thu 1388.</summary>
    public static bool IsLoanAccount(string account) => account.StartsWith("341") || account.StartsWith("635") || account.StartsWith("335")
        || account.StartsWith("128") || account.StartsWith("228") || account.StartsWith("515") || account.StartsWith("1388");

    private static int? LoanOf(int row, string debit, string credit, int? loanId)
    {
        if (loanId is null) return null;
        if (!IsLoanAccount(debit) && !IsLoanAccount(credit))
            throw new ErpException($"Dòng {row}: khế ước chỉ ghi ở dòng có TK 341 / 635 / 335 (khế ước vay) hoặc 128x / 228x / 515 / 1388 (khế ước cho vay).");
        return loanId;
    }

    /// <summary>Thuế suất hợp lệ của dòng thuế GTGT ghi tay.</summary>
    public static readonly decimal[] VatRates = [0m, 5m, 8m, 10m];

    /// <summary>
    /// Dòng thuế GTGT ghi tay: Nợ 133 (đầu vào — kể cả Nợ 1331 / Có 33312 thuế GTGT hàng nhập khẩu) hoặc Có 33311 (đầu ra); điều chỉnh giảm (hoá đơn điều chỉnh
    /// giảm, giảm giá hàng mua / bán): Có 133 hoặc Nợ 33311 — kê âm trên bảng kê. Không phải bút toán khấu trừ 33311 / 133.
    /// </summary>
    public static bool IsVatLine(string debit, string credit)
    {
        bool In(string a) => a.StartsWith("133", StringComparison.Ordinal);
        bool Out(string a) => a.StartsWith("33311", StringComparison.Ordinal);
        if ((Out(debit) && In(credit)) || (In(debit) && Out(credit))) return false;   // khấu trừ thuế
        return In(debit) || Out(credit) || In(credit) || Out(debit);
    }

    private static (decimal? Rate, decimal? BaseVnd) VatInfo(int row, string debit, string credit, VoucherLineInput l, decimal rate)
    {
        if (l.VatRate is null && l.VatBase is null) return (null, null);
        if (!IsVatLine(debit, credit))
            throw new ErpException($"Dòng {row}: thuế suất chỉ nhập ở dòng thuế GTGT (Nợ 133 hoặc Có 33311).");
        if (l.VatRate is decimal r && !VatRates.Contains(r))
            throw new ErpException($"Dòng {row}: thuế suất {r:0.##}% không hợp lệ (0, 5, 8, 10).");
        if (l.VatBase is decimal b && b < 0) throw new ErpException($"Dòng {row}: giá trị chưa thuế không được âm.");
        return (l.VatRate, l.VatBase is decimal vb ? decimal.Round(vb * rate, 0, MidpointRounding.AwayFromZero) : null);
    }

    /// <summary>
    /// Hoá đơn riêng của dòng thuế GTGT ghi tay: chỉ ở dòng thuế; có tên người bán / mua hoặc MST thì phải có số hoá đơn; MST 10 số, 10 số-3 số
    /// (chi nhánh) hoặc 12 số (số định danh cá nhân).
    /// </summary>
    public static LineInvoice? InvoiceOf(int row, string debit, string credit, VoucherLineInput l)
    {
        static string? T(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        var inv = new LineInvoice(T(l.InvoiceSeries)?.ToUpperInvariant(), T(l.InvoiceNo), l.InvoiceDate?.Date, T(l.InvoicePartnerName), T(l.InvoiceTaxCode));
        if (inv is { Series: null, No: null, Date: null, PartnerName: null, TaxCode: null }) return null;
        if (!IsVatLine(debit, credit))
            throw new ErpException($"Dòng {row}: số hoá đơn, người bán / người mua chỉ ghi ở dòng thuế GTGT (Nợ 133 hoặc Có 33311).");
        if (inv.No is null) throw new ErpException($"Dòng {row}: chưa nhập số hoá đơn của dòng thuế.");
        if (inv.No.Length > 30) throw new ErpException($"Dòng {row}: số hoá đơn tối đa 30 ký tự.");
        if (inv.Series is { Length: > 20 }) throw new ErpException($"Dòng {row}: ký hiệu hoá đơn tối đa 20 ký tự.");
        if (inv.PartnerName is { Length: > 250 }) throw new ErpException($"Dòng {row}: tên người bán / người mua tối đa 250 ký tự.");
        if (inv.TaxCode is { } tc && !IsTaxCode(tc))
            throw new ErpException($"Dòng {row}: mã số thuế {tc} không hợp lệ (10 số, 10 số-3 số của chi nhánh, hoặc 12 số định danh cá nhân).");
        if (inv.TaxCode is not null && inv.PartnerName is null) throw new ErpException($"Dòng {row}: có mã số thuế thì ghi tên người bán / người mua.");
        return inv;
    }

    /// <summary>Mã số thuế: 10 số, 10 số-3 số (đơn vị phụ thuộc) hoặc 12 số (số định danh cá nhân dùng làm MST).</summary>
    public static bool IsTaxCode(string s) => System.Text.RegularExpressions.Regex.IsMatch(s, @"^(\d{10}(-\d{3})?|\d{12})$");

    private static AccountInfo RequireDetail(string code, IReadOnlyDictionary<string, AccountInfo> accounts, string label)
    {
        if (!accounts.TryGetValue(code, out var acc)) throw new ErpException($"{label} {code} không có trong hệ thống tài khoản.");
        if (!acc.IsActive) throw new ErpException($"{label} {code} đã ngừng sử dụng.");
        if (!acc.IsDetail) throw new ErpException($"{label} {code} là tài khoản tổng hợp, hãy chọn tài khoản chi tiết.");
        return acc;
    }

    /// <summary>Số chứng từ tự sinh: tiền tố + yyMM + 4 chữ số, ví dụ PT26120001.</summary>
    public static string FormatNumber(string type, DateTime date, int seq)
        => $"{type}{date:yyMM}{seq:D4}";
}
