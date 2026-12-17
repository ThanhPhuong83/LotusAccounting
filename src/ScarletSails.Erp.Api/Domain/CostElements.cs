namespace ScarletSails.Erp.Api.Domain;

/// <summary>Chi phí sản xuất của một nhóm giá thành theo khoản mục (thứ tự <see cref="CostElements.Keys"/>).</summary>
/// <param name="TransferIn">Giá thành bán thành phẩm bước trước nhận vào (giá thành phân bước) — đã gộp trong <paramref name="Cost"/> khoản mục 621.</param>
/// <param name="Recovered">Thu hồi phụ phẩm, phế liệu (266) — trừ vào khoản mục 621, không gộp trong <paramref name="Cost"/>.</param>
public sealed record ElementSplit(decimal[] Open, decimal[] Cost, decimal[] Close, decimal[] Product, decimal TransferIn = 0, decimal Recovered = 0);

/// <summary>
/// Tách giá thành theo khoản mục (thẻ tính giá thành S37-DN): 621 NVL trực tiếp, 622 nhân công trực tiếp, 623 máy thi công, 627 sản xuất chung.
/// Dở dang đầu kỳ = dở dang cuối kỳ theo khoản mục của lần tính trước (điều chỉnh theo tỷ lệ nếu số dư 154 khác; chưa có thì coi là NVL trực tiếp).
/// Dở dang cuối kỳ: đánh giá theo NVL trực tiếp — chia theo (dở dang đầu kỳ từng khoản mục + NVL trong kỳ), đúng các thành phần của công thức;
/// nhập tay — chia theo (dở dang đầu kỳ + phát sinh) từng khoản mục. Giá thành = đầu kỳ + phát sinh − thu hồi (621) − cuối kỳ từng khoản mục.
/// </summary>
public static class CostElements
{
    public static readonly string[] Keys = ["621", "622", "623", "627"];
    public static readonly string[] Names = ["Nguyên liệu, vật liệu trực tiếp", "Nhân công trực tiếp", "Máy thi công", "Sản xuất chung"];

    public static int IndexOf(string account)
    {
        for (var i = 0; i < Keys.Length; i++)
            if (account.StartsWith(Keys[i], StringComparison.Ordinal)) return i;
        return -1;
    }

    /// <summary>Dở dang đầu kỳ theo khoản mục: tỷ lệ của dở dang cuối kỳ lần trước áp vào số dư 154 hiện tại; không có → toàn bộ vào 621.</summary>
    public static decimal[] Opening(decimal[]? previousClose, decimal wipOpen)
    {
        var w = previousClose is { Length: 4 } p && p.Sum() > 0 ? p.Select(x => Math.Max(0, x)).ToArray() : [1m, 0, 0, 0];
        return Prorate(wipOpen, w);
    }

    public static ElementSplit Split(decimal[] open, decimal[] cost, decimal transferIn, decimal wipClose, string wipMethod, decimal recovered = 0)
    {
        var c = cost.ToArray();
        c[0] += transferIn;
        decimal Net(int i) => i == 0 ? c[0] - recovered : c[i];
        var weights = wipMethod == "material"
            ? open.Select((o, i) => Math.Max(0, o + (i == 0 ? Net(0) : 0))).ToArray()
            : open.Select((o, i) => Math.Max(0, o + Net(i))).ToArray();
        var close = Prorate(wipClose, weights);
        var product = open.Select((o, i) => o + Net(i) - close[i]).ToArray();
        return new(open.ToArray(), c, close, product, transferIn, recovered);
    }

    /// <summary>Chia số tiền theo trọng số (làm tròn đồng, phần lẻ vào khoản mục có trọng số lớn nhất); trọng số đều 0 → vào 621.</summary>
    public static decimal[] Prorate(decimal total, decimal[] weights)
    {
        var result = new decimal[weights.Length];
        var sum = weights.Sum();
        if (total == 0) return result;
        if (sum <= 0) { result[0] = total; return result; }
        for (var i = 0; i < weights.Length; i++) result[i] = decimal.Round(total * weights[i] / sum, 0, MidpointRounding.AwayFromZero);
        var big = Array.IndexOf(weights, weights.Max());
        result[big] += total - result.Sum();
        return result;
    }
}
