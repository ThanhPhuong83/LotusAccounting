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
