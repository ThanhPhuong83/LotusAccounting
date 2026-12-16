using System.Globalization;
using System.Text.RegularExpressions;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Agent Thu hồi công nợ (254): xếp mức cần nhắc, bước nên làm, lời nhắn trong thư. Lời nhắn chỉ nêu số liệu có trên sổ, không đe doạ.</summary>
public static class DebtCollectRules
{
    public sealed class Config
    {
        /// <summary>Quá hạn từ bao nhiêu ngày thì nhắc.</summary>
        public int MinDays { get; set; } = 1;
        public decimal MinAmount { get; set; } = 100_000;
        /// <summary>Sau khi nhắc, bao nhiêu ngày mới đề xuất nhắc lại.</summary>
        public int RemindDays { get; set; } = 7;
        public bool UseAi { get; set; }
    }

    public sealed record Promise(DateTime Date, decimal Amount, decimal Received, DateTime MadeOn);

    /// <param name="UsualLate">Số ngày trả chậm bình quân trong 12 tháng (theo đối trừ); null = chưa đủ dữ liệu.</param>
    /// <param name="Reminders">Số thư nhắc đã gửi trong 90 ngày.</param>
    /// <param name="Broken">Lời hẹn gần nhất đã quá ngày mà chưa trả đủ.</param>
    /// <param name="Cases">Phiếu khiếu nại, yêu cầu đang mở của khách.</param>
    public sealed record Facts(string Name, decimal Overdue, int Docs, int MaxDays, decimal Balance, decimal? Limit, int? UsualLate, int Reminders, DateTime? LastReminder, Promise? Broken, int Cases, bool HasEmail, bool HasPhone);

    public static string Level(Facts f)
        => f.Broken is not null || f.MaxDays > 90 || (f.Limit is > 0 && f.Balance > f.Limit) ? "high" : f.MaxDays > 30 || f.Reminders >= 2 ? "warn" : "info";

    /// <summary>resolve: xử lý khiếu nại trước; call: gọi điện; email: gửi thư.</summary>
    public static string Next(Facts f) => f.Cases > 0 ? "resolve" : !f.HasEmail || f.Broken is not null || f.Reminders >= 3 ? "call" : "email";

    /// <summary>Giải thích cho kế toán: vì sao xếp mức này và nên làm gì.</summary>
    public static string Explain(Facts f)
    {
        var p = new List<string> { $"{f.Docs} khoản quá hạn, lâu nhất {f.MaxDays} ngày." };
        if (f.Broken is { } b) p.Add($"Hẹn trả {V(b.Amount)} ngày {D(b.Date)}, đến hạn mới nhận {V(b.Received)}.");
        if (f.Limit is > 0 && f.Balance > f.Limit) p.Add($"Vượt hạn mức nợ {V(f.Limit.Value)} (đang nợ {V(f.Balance)}).");
        if (f.UsualLate is { } u) p.Add(u <= 0 ? "Thường trả đúng hạn." : $"Thường trả chậm {u} ngày.");
        if (f.Reminders > 0) p.Add($"Đã gửi {f.Reminders} thư nhắc trong 90 ngày, gần nhất {D(f.LastReminder!.Value)}.");
        p.Add(Next(f) switch
        {
            "resolve" => $"Đang có {f.Cases} phiếu khiếu nại, yêu cầu chưa xong: giải quyết trước khi nhắc nợ.",
            "call" => !f.HasEmail ? (f.HasPhone ? "Khách chưa có email: nên gọi điện." : "Khách chưa có email và điện thoại: bổ sung ở danh mục khách hàng.") : "Nên gọi điện trực tiếp.",
            _ => "Nên gửi thư nhắc.",
        });
        return string.Join(" ", p);
    }

    /// <summary>Lời nhắn đặt sau câu chào của mẫu thư nhắc nợ; người dùng sửa được trước khi gửi.</summary>
    public static string Note(Facts f)
        => f.Broken is { } b ? $"Ngày {D(b.MadeOn)} Quý khách đã hẹn thanh toán {V(b.Amount)} đồng vào ngày {D(b.Date)}, đến ngày hẹn chúng tôi {(b.Received > 0 ? $"mới nhận được {V(b.Received)} đồng" : "chưa nhận được tiền")}. Kính mong Quý khách cho biết ngày thanh toán cụ thể."
            : f.Reminders >= 2 ? $"Gần đây chúng tôi đã gửi {f.Reminders} thư nhưng chưa nhận được phản hồi. Nếu có vướng mắc về hàng hoá, hoá đơn, xin Quý khách báo lại để hai bên cùng giải quyết; nếu không, kính mong Quý khách cho biết ngày thanh toán cụ thể."
            : f.UsualLate is <= 3 && f.MaxDays <= 15 ? "Quý khách luôn thanh toán đúng hạn nên có thể các khoản dưới đây bị sót khi xử lý. Kính nhờ Quý khách kiểm tra giúp."
            : "";

    /// <summary>
    /// Lời nhắn AI viết dùng được không: mọi số tiền, số ngày, phần trăm, ngày tháng đều có trong dữ kiện (ngày so với ngày, số so với số — "5%" không lọt nhờ ngày 05/03),
    /// và không có lời doạ phạt, kiện tụng.
    /// </summary>
    public static bool NoteAllowed(string note, string facts)
    {
        var norm = $" {BankRecon.Norm(note)} ";
        if (new[] { "phat", "kien", "toa an", "phap luat", "cuong che", "cong an", "khoi to", "giam tru", "chiet khau" }.Any(w => norm.Contains($" {w} ", StringComparison.Ordinal))) return false;
        return NumbersKnown(note, facts);
    }

    /// <summary>Mọi số và ngày trong lời AI viết đều có trong dữ kiện.</summary>
    public static bool NumbersKnown(string note, string facts)
    {
        static (List<string> Dates, HashSet<string> Numbers) Read(string s)
        {
            var dates = Regex.Matches(s, @"\b\d{1,2}/\d{1,2}(/\d{4})?\b").Select(m => string.Join('/', m.Value.Split('/').Select(x => x.TrimStart('0')))).ToList();
            var rest = Regex.Replace(Regex.Replace(s, @"\b\d{1,2}/\d{1,2}(/\d{4})?\b", " "), @"(?<=\d)[.,](?=\d{3})", "");
            return (dates, Regex.Matches(rest, @"\d+\s*%?").Select(m => m.Value.Replace(" ", "").TrimStart('0')).Where(x => x != "").ToHashSet());
        }
        var (nd, nn) = Read(note);
        var (fd, fn) = Read(facts);
        return nn.All(fn.Contains) && nd.All(d => fd.Any(f => f == d || f.StartsWith(d + "/", StringComparison.Ordinal)));
    }

    /// <summary>Chèn lời nhắn (chữ thường) sau đoạn đầu của thư.</summary>
    public static string Insert(string html, string? note)
    {
        if (string.IsNullOrWhiteSpace(note)) return html;
        var block = string.Concat(note.Trim().Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Select(x => $"<p>{MailTemplates.Esc(x.Trim()).Replace("\n", "<br/>")}</p>"));
        var i = html.IndexOf("</p>", StringComparison.OrdinalIgnoreCase);
        return i < 0 ? block + html : html[..(i + 4)] + block + html[(i + 4)..];
    }

    private static string V(decimal v) => v.ToString("#,0", CultureInfo.GetCultureInfo("vi-VN"));
    private static string D(DateTime d) => d.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture);
}
