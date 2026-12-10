using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Thuế khâu nhập khẩu của một dòng hàng trên hoá đơn mua hàng nhập khẩu (theo tờ khai hải quan):
/// <list type="bullet">
/// <item>Trị giá tính thuế (VND) = tiền hàng nguyên tệ × tỷ giá tính thuế (ghi tay khi trị giá hải quan khác hoá đơn: cộng phí vận chuyển, bảo hiểm…).</item>
/// <item>Thuế nhập khẩu = trị giá tính thuế × thuế suất nhập khẩu.</item>
/// <item>Thuế TTĐB = (trị giá tính thuế + thuế nhập khẩu) × thuế suất TTĐB.</item>
/// <item>Thuế bảo vệ môi trường: số tiền (theo đơn vị hàng hoá — ghi tay).</item>
/// <item>Thuế GTGT hàng nhập khẩu = (trị giá tính thuế + thuế NK + TTĐB + BVMT) × thuế suất GTGT.</item>
/// </list>
/// Mỗi số tiền ghi tay (theo đúng tờ khai) thay cho số tự tính. Ba thuế đầu cộng vào giá kho; thuế GTGT được khấu trừ (Nợ 1331 / Có 33312).
/// </summary>
public static class ImportTaxRules
{
    public sealed record Input(decimal? CustomsValue, decimal? ImportRate, decimal? ImportTax, decimal? ExciseRate, decimal? ExciseTax, decimal? EnvTax, decimal? Vat);

    public sealed record Taxes(decimal CustomsValue, decimal? ImportRate, decimal ImportTax, decimal? ExciseRate, decimal ExciseTax, decimal EnvTax, decimal VatBase, decimal Vat)
    {
        /// <summary>Phần thuế cộng vào giá kho.</summary>
        public decimal Cost => ImportTax + ExciseTax + EnvTax;
    }

    public static readonly Taxes None = new(0, null, 0, null, 0, 0, 0, 0);

    /// <summary>Thuế suất của lần nhập khẩu gần nhất một mặt hàng (dòng hoá đơn mua hàng nhập khẩu đã ghi sổ); BVMT tính theo đơn vị hàng.</summary>
    public sealed record LastImport(decimal? ImportRate, decimal? ExciseRate, decimal? VatRate, decimal EnvPerUnit);

    /// <summary>
    /// Ước tính thuế khâu nhập khẩu phải nộp khi hàng về (dự báo dòng tiền — đơn mua chưa nhận hàng): trị giá tính thuế = tiền hàng còn lại × tỷ giá đơn
    /// (chưa gồm phí vận chuyển / bảo hiểm ngoài hoá đơn), thuế suất NK / TTĐB / GTGT và BVMT / đơn vị theo lần nhập khẩu gần nhất của mặt hàng.
    /// </summary>
    public static Taxes Estimate(decimal customsVnd, decimal quantity, LastImport last)
        => Compute("Ước tính thuế nhập khẩu", 0, 0, last.VatRate,
            new Input(decimal.Round(customsVnd, 0, MidpointRounding.AwayFromZero), last.ImportRate, null, last.ExciseRate, null,
                decimal.Round(last.EnvPerUnit * quantity, 0, MidpointRounding.AwayFromZero), null));

    public static Taxes Compute(string row, decimal netFc, decimal customsRate, decimal? vatRate, Input i)
    {
        static decimal M(decimal v) => decimal.Round(v, 0, MidpointRounding.AwayFromZero);
        void Amount(decimal? v, string name)
        {
            if (v is not decimal x) return;
            if (x < 0) throw new ErpException($"{row}: {name} không được âm.");
            if (decimal.Round(x, 0) != x) throw new ErpException($"{row}: {name} là số tiền VND, không có số lẻ.");
        }
        void Rate(decimal? v, string name)
        {
            if (v is not decimal x) return;
            if (x < 0 || x > 999) throw new ErpException($"{row}: {name} phải từ 0 đến 999%.");
            if (decimal.Round(x, 2) != x) throw new ErpException($"{row}: {name} tối đa 2 số lẻ.");
        }
        Amount(i.CustomsValue, "trị giá tính thuế");
        Amount(i.ImportTax, "thuế nhập khẩu");
        Amount(i.ExciseTax, "thuế TTĐB");
        Amount(i.EnvTax, "thuế bảo vệ môi trường");
        Amount(i.Vat, "thuế GTGT hàng nhập khẩu");
        Rate(i.ImportRate, "thuế suất nhập khẩu");
        Rate(i.ExciseRate, "thuế suất TTĐB");

        var customs = i.CustomsValue ?? M(netFc * customsRate);
        var import = i.ImportTax ?? M(customs * (i.ImportRate ?? 0) / 100);
        var excise = i.ExciseTax ?? M((customs + import) * (i.ExciseRate ?? 0) / 100);
        var env = i.EnvTax ?? 0;
        var vatBase = customs + import + excise + env;
        var vat = i.Vat ?? M(vatBase * (vatRate ?? 0) / 100);
        if (vatRate is null && vat != 0) throw new ErpException($"{row}: hàng không chịu thuế GTGT (KCT) thì không có thuế GTGT hàng nhập khẩu.");
        return new Taxes(customs, i.ImportRate, import, i.ExciseRate, excise, env, vatBase, vat);
    }
}

/// <summary>
/// Thuế tiêu thụ đặc biệt đầu ra và thuế xuất khẩu của dòng hoá đơn bán / hàng bán bị trả lại (VND), ghi giảm doanh thu:
/// <list type="bullet">
/// <item>TTĐB: giá bán chưa GTGT đã gồm TTĐB → giá tính thuế = doanh số / (1 + TS), thuế = doanh số × TS / (100 + TS).
/// Thuế suất trống = theo mặt hàng; hàng xuất khẩu (thuế suất GTGT 0%) mặc định không chịu TTĐB.</item>
/// <item>Thuế xuất khẩu = doanh số × thuế suất xuất khẩu.</item>
/// </list>
/// Số tiền ghi tay (theo tờ khai) thay cho số tự tính.
/// </summary>
public static class SalesTaxRules
{
    public sealed record Taxes(decimal? ExciseRate, decimal Excise, decimal? ExportRate, decimal Export)
    {
        public decimal Total => Excise + Export;
    }

    public static Taxes Compute(string row, decimal netVnd, decimal? lineVatRate, decimal? itemExciseRate,
        decimal? exciseRate, decimal? exciseTax, decimal? exportRate, decimal? exportTax)
    {
        static decimal M(decimal v) => decimal.Round(v, 0, MidpointRounding.AwayFromZero);
        foreach (var (v, name) in new[] { (exciseTax, "thuế TTĐB"), (exportTax, "thuế xuất khẩu") })
        {
            if (v is not decimal x) continue;
            if (x < 0) throw new ErpException($"{row}: {name} không được âm.");
            if (decimal.Round(x, 0) != x) throw new ErpException($"{row}: {name} là số tiền VND, không có số lẻ.");
        }
        foreach (var (v, name) in new[] { (exciseRate, "thuế suất TTĐB"), (exportRate, "thuế suất xuất khẩu") })
        {
            if (v is not decimal x) continue;
            if (x < 0 || x > 999) throw new ErpException($"{row}: {name} phải từ 0 đến 999%.");
            if (decimal.Round(x, 2) != x) throw new ErpException($"{row}: {name} tối đa 2 số lẻ.");
        }
        // Thuế suất ghi 0 = không chịu thuế (giữ nguyên 0 — trống mới là "theo mặt hàng").
        var er = exciseRate ?? (lineVatRate == 0 ? null : itemExciseRate);
        var xr = exportRate;
        var excise = exciseTax ?? (er is decimal r && r > 0 ? M(netVnd * r / (100 + r)) : 0);
        var export = exportTax ?? (xr is decimal x2 && x2 > 0 ? M(netVnd * x2 / 100) : 0);
        if (excise + export > Math.Max(0, netVnd))
            throw new ErpException($"{row}: thuế TTĐB + thuế xuất khẩu ({excise + export:#,0}) lớn hơn doanh số của dòng.");
        return new Taxes(er, excise, xr, export);
    }

    /// <summary>
    /// Hoá đơn mua trong nước: TTĐB đã trả của nguyên liệu mua trực tiếp của cơ sở sản xuất — đã gồm trong giá mua (không hạch toán riêng), chỉ để
    /// khấu trừ trên 01/TTĐB. Thuế = giá mua chưa GTGT × TS / (100 + TS); ghi tay thay số tự tính. Không ghi gì → null (không khấu trừ).
    /// </summary>
    public static (decimal? Rate, decimal Excise)? Material(string row, decimal netVnd, decimal? exciseRate, decimal? exciseTax)
    {
        if (exciseRate is null && exciseTax is null) return null;
        if (exciseTax is decimal t && (t < 0 || decimal.Round(t, 0) != t))
            throw new ErpException($"{row}: thuế TTĐB của nguyên liệu là số tiền VND không âm, không có số lẻ.");
        if (exciseRate is decimal r0 && (r0 < 0 || r0 > 999 || decimal.Round(r0, 2) != r0))
            throw new ErpException($"{row}: thuế suất TTĐB phải từ 0 đến 999%, tối đa 2 số lẻ.");
        var excise = exciseTax ?? (exciseRate is decimal r && r > 0 ? decimal.Round(netVnd * r / (100 + r), 0, MidpointRounding.AwayFromZero) : 0);
        if (excise > Math.Max(0, netVnd))
            throw new ErpException($"{row}: thuế TTĐB của nguyên liệu ({excise:#,0}) lớn hơn giá mua của dòng.");
        return excise == 0 && (exciseRate ?? 0) == 0 ? null : (exciseRate, excise);
    }
}
