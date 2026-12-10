using System.IO.Compression;
using System.Text.RegularExpressions;
using ScarletSails.Erp.Api.Infrastructure;
using SharpCompress.Archives;
using SharpCompress.Readers;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một tệp lấy ra từ gói hoá đơn. Path: đường dẫn kể cả tên các tệp ZIP chứa nó ("thang12.zip/NCC A/1C26TAA_88.pdf").</summary>
public sealed record BundleFile(string Path, byte[] Content)
{
    public string Name => Path[(Path.LastIndexOf('/') + 1)..];
    public string Extension => InvoiceBundle.ExtOf(Path);
}

/// <summary>Tệp bỏ qua và lý do (hiện cho người dùng).</summary>
public sealed record BundleSkip(string Path, string Reason);

/// <summary>XML hoá đơn đã đọc: dùng để ghép với tệp PDF.</summary>
public sealed record BundleXml(string Path, string? Series, string? Number, string? SellerTaxCode);

/// <summary>Kết quả ghép: tệp theo từng XML, tệp chưa ghép; ByContent = các tệp ghép nhờ đọc chữ trong PDF (để người dùng soát lại).</summary>
public sealed record BundlePairing(Dictionary<string, List<string>> ByXml, List<string> Unmatched)
{
    public HashSet<string> ByContent { get; init; } = [];
}

/// <summary>
/// Gói hoá đơn mua vào: giải nén ZIP, RAR, 7z (cả tệp nén lồng nhau — nhà cung cấp gửi mỗi hoá đơn một ZIP, kế toán gom lại), chặn ZIP bom
/// (giới hạn số tệp, tổng dung lượng thực giải nén, độ sâu, không tin kích thước khai trong ZIP), bỏ tệp rác hệ điều hành;
/// ghép tệp PDF (bản thể hiện, biên bản…) với XML hoá đơn.
/// </summary>
public static class InvoiceBundle
{
    public const int MaxEntries = 1000;
    public const long MaxTotalBytes = 200L * 1024 * 1024;
    public const int MaxDepth = 3;
    public const int MaxXmlBytes = 5 * 1024 * 1024;
    public const int MaxZipBytes = 25 * 1024 * 1024;

    /// <summary>Loại tệp nén nhận được (RAR / 7z đọc bằng SharpCompress, chỉ đọc — không ghi ra đĩa).</summary>
    public static bool IsArchive(string ext) => ext is "zip" or "rar" or "7z";

    public static string ExtOf(string path) => System.IO.Path.GetExtension(path).TrimStart('.').ToLowerInvariant();

    /// <summary>Dung lượng tối đa theo loại tệp; 0 = loại không nhận.</summary>
    public static int CapOf(string ext) => ext switch
    {
        "xml" => MaxXmlBytes,
        "pdf" => AttachmentRules.MaxBytes,
        "zip" or "rar" or "7z" => MaxZipBytes,
        _ => 0,
    };

    public static string TooLarge(string ext) => $"lớn hơn {CapOf(ext) / 1024 / 1024} MB";

    /// <summary>Gói lớn hơn một lần gửi: chia phần ≤ <see cref="PartBytes"/>, cả gói ≤ <see cref="MaxLargeBytes"/> (084).</summary>
    public const int PartBytes = 8 * 1024 * 1024;
    public const int MaxLargeBytes = 100 * 1024 * 1024;
    public const int MaxParts = (MaxLargeBytes + PartBytes - 1) / PartBytes;
    /// <summary>Tổng các phần đang gửi dở của một đơn vị.</summary>
    public const long MaxPendingPartBytes = 300L * 1024 * 1024;

    /// <summary>Kiểm một phần gửi lên (null = hợp lệ): chỉ tệp nén, số phần trong giới hạn, phần không quá cỡ, phần chưa cuối đúng bằng cỡ phần.</summary>
    public static string? PartProblem(string name, int part, int total, long bytes)
    {
        if (!IsArchive(ExtOf(name))) return "chỉ chia phần tệp nén ZIP, RAR, 7z";
        if (total < 1 || total > MaxParts) return $"gói tối đa {MaxLargeBytes / 1024 / 1024} MB";
        if (part < 0 || part >= total) return "số thứ tự phần không hợp lệ";
        if (bytes < 1 || bytes > PartBytes) return $"mỗi phần tối đa {PartBytes / 1024 / 1024} MB";
        if (part < total - 1 && bytes != PartBytes) return "phần giữa gói phải đủ cỡ phần";
        return null;
    }

    /// <summary>Đủ phần để ghép (null = đủ): đúng các phần 0..total−1, cùng tổng số phần, cùng tên tệp, cả gói không quá cỡ.</summary>
    public static string? AssembleProblem(IReadOnlyList<(int Part, int Total, string Name, long Bytes)> parts)
    {
        if (parts.Count == 0) return "không tìm thấy các phần đã gửi (quá 1 ngày hoặc đã đọc)";
        var total = parts[0].Total;
        if (parts.Any(p => p.Total != total || p.Name != parts[0].Name)) return "các phần không cùng một tệp";
        if (parts.Count != total || parts.Select(p => p.Part).Order().Where((p, k) => p != k).Any()) return $"thiếu phần (đã nhận {parts.Count}/{total}) — gửi lại tệp";
        if (parts.Sum(p => p.Bytes) > MaxLargeBytes) return $"lớn hơn {MaxLargeBytes / 1024 / 1024} MB";
        return null;
    }

    /// <summary>Giải nén các tệp tải lên (ZIP / XML / PDF) thành danh sách tệp XML / PDF; tệp khác ghi vào danh sách bỏ qua. Hạn mức tính chung cho cả lần tải.</summary>
    public static (List<BundleFile> Files, List<BundleSkip> Skipped) Expand(IEnumerable<(string Name, byte[] Content)> inputs)
    {
        var state = new State();
        foreach (var (name, content) in inputs) Add(AttachmentRules.SafeName(name), content, 0, state);
        return (state.Files, state.Skipped);
    }

    public static (List<BundleFile> Files, List<BundleSkip> Skipped) Expand(string name, byte[] content) => Expand([(name, content)]);

    private sealed class State
    {
        public readonly List<BundleFile> Files = [];
        public readonly List<BundleSkip> Skipped = [];
        public readonly HashSet<string> Paths = new(StringComparer.OrdinalIgnoreCase);
        public long Bytes;
        public int Entries;

        /// <summary>Hai tệp trùng đường dẫn (ZIP có tên lặp, hai tệp cùng tên khác thư mục máy) → thêm " (2)".</summary>
        public string Unique(string path)
        {
            if (Paths.Add(path)) return path;
            var dot = path.LastIndexOf('.');
            var slash = path.LastIndexOf('/');
            var (stem, ext) = dot > slash + 1 ? (path[..dot], path[dot..]) : (path, "");
            for (var n = 2; ; n++)
                if (Paths.Add($"{stem} ({n}){ext}")) return $"{stem} ({n}){ext}";
        }
    }

    private static bool IsJunk(string path)
    {
        var name = path[(path.LastIndexOf('/') + 1)..];
        return path.StartsWith("__MACOSX/", StringComparison.OrdinalIgnoreCase) || path.Contains("/__MACOSX/", StringComparison.OrdinalIgnoreCase)
               || name.StartsWith("._", StringComparison.Ordinal)
               || name.Equals(".DS_Store", StringComparison.OrdinalIgnoreCase) || name.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase)
               || name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase);
    }

    private static void Add(string path, byte[] content, int depth, State s)
    {
        var ext = ExtOf(path);
        if (IsArchive(ext))
        {
            if (depth >= MaxDepth) { s.Skipped.Add(new(path, "tệp nén lồng quá nhiều lớp")); return; }
            if (ext == "zip") ExpandZip(path, content, depth + 1, s);
            else ExpandOther(path, ext, content, depth + 1, s);
            return;
        }
        if (ext is "xml" or "pdf") s.Files.Add(new BundleFile(s.Unique(path), content));
        else s.Skipped.Add(new(path, "không phải tệp XML / PDF hoá đơn"));
    }

    private static void ExpandZip(string path, byte[] content, int depth, State s)
    {
        ZipArchive zip;
        try
        {
            zip = new ZipArchive(new MemoryStream(content, writable: false), ZipArchiveMode.Read);
        }
        catch (InvalidDataException)
        {
            s.Skipped.Add(new(path, "không phải ZIP hợp lệ (hỏng hoặc tải về chưa xong)"));
            return;
        }
        using (zip)
        {
            foreach (var e in zip.Entries)
            {
                var raw = e.FullName.Replace('\\', '/');
                if (raw.EndsWith('/') || IsJunk(raw)) continue;   // thư mục, tệp rác hệ điều hành (xét tên gốc: SafeName bỏ dấu chấm đầu)
                var inner = Inner(path, raw, s);
                var ext = ExtOf(inner);
                var cap = CapOf(ext);
                if (cap == 0) { s.Skipped.Add(new(inner, "không phải tệp XML / PDF hoá đơn")); continue; }
                if (e.Length > cap) { s.Skipped.Add(new(inner, TooLarge(ext))); continue; }
                byte[] data;
                try
                {
                    using var src = e.Open();
                    data = ReadCapped(src, cap, s);
                }
                catch (Exception ex) when (ex is InvalidDataException or NotSupportedException)
                {
                    s.Skipped.Add(new(inner, "không đọc được (ZIP có mật khẩu, hỏng hoặc nén kiểu lạ)"));
                    continue;
                }
                if (data.Length > cap) { s.Skipped.Add(new(inner, TooLarge(ext))); continue; }
                Add(inner, data, depth, s);
            }
        }
    }

    /// <summary>Đường dẫn tệp trong gói: chỉ để hiện / ghép tên — không ghi ra đĩa; vẫn bỏ "." / ".." và ký tự lạ. Đếm số tệp (chặn gói quá nhiều tệp).</summary>
    private static string Inner(string path, string raw, State s)
    {
        if (++s.Entries > MaxEntries)
            throw new ErpException($"Gói có quá nhiều tệp (tối đa {MaxEntries}) — chia nhỏ rồi nhập từng phần.");
        return path + "/" + string.Join('/', raw.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => p is not ("." or "..")).Select(AttachmentRules.SafeName));
    }

    /// <summary>
    /// RAR (RAR4 / RAR5) và 7z: đọc lần lượt từng tệp (7z nén liền khối cũng chỉ giải nén một lượt), cùng giới hạn như ZIP — số tệp, dung lượng thực
    /// giải nén từng tệp và cả gói, độ sâu lồng nhau. Có mật khẩu, chia nhiều phần, hỏng → bỏ qua kèm lý do.
    /// </summary>
    private static void ExpandOther(string path, string ext, byte[] content, int depth, State s)
    {
        var kind = ext == "rar" ? "RAR" : "7z";
        IArchive archive;
        try
        {
            archive = ArchiveFactory.OpenArchive(new MemoryStream(content, writable: false), new ReaderOptions());
        }
        catch (Exception ex) when (ex is not ErpException)
        {
            s.Skipped.Add(new(path, $"không phải tệp {kind} hợp lệ (hỏng hoặc tải về chưa xong)"));
            return;
        }
        using (archive)
        {
            try
            {
                if (!archive.IsComplete) { s.Skipped.Add(new(path, $"tệp {kind} chia nhiều phần — nén lại thành một tệp")); return; }
                if (archive.IsEncrypted) { s.Skipped.Add(new(path, $"tệp {kind} có mật khẩu — giải nén rồi tải lên")); return; }
                void One(SharpCompress.Common.IEntry e, Func<Stream> open)
                {
                    var raw = (e.Key ?? "").Replace('\\', '/');
                    if (e.IsDirectory || raw.Length == 0 || raw.EndsWith('/') || IsJunk(raw)) return;
                    var inner = Inner(path, raw, s);
                    var innerExt = ExtOf(inner);
                    var cap = CapOf(innerExt);
                    if (cap == 0) { s.Skipped.Add(new(inner, "không phải tệp XML / PDF hoá đơn")); return; }
                    if (e.IsEncrypted) { s.Skipped.Add(new(inner, "có mật khẩu")); return; }
                    if (e.Size > cap) { s.Skipped.Add(new(inner, TooLarge(innerExt))); return; }
                    byte[] data;
                    using (var src = open()) data = ReadCapped(src, cap, s);
                    if (data.Length > cap) { s.Skipped.Add(new(inner, TooLarge(innerExt))); return; }
                    Add(inner, data, depth, s);
                }
                // 7z / nén liền khối: đọc tuần tự một lượt (giải nén từng mục riêng lẻ sẽ giải lại khối từ đầu); RAR thường: từng mục.
                if (archive.IsSolid || archive.Type == SharpCompress.Common.ArchiveType.SevenZip)
                {
                    using var reader = archive.ExtractAllEntries();
                    while (reader.MoveToNextEntry()) One(reader.Entry, reader.OpenEntryStream);
                }
                else
                    foreach (var e in archive.Entries) One(e, e.OpenEntryStream);
            }
            catch (Exception ex) when (ex is not ErpException)
            {
                s.Skipped.Add(new(path, $"không đọc hết được tệp {kind} (có mật khẩu, hỏng hoặc nén kiểu lạ) — các tệp đã đọc trước đó vẫn giữ"));
            }
        }
    }

    /// <summary>Đọc tối đa cap + 1 byte (không tin kích thước khai trong tệp nén); cộng vào tổng đã giải nén để chặn ZIP bom.</summary>
    private static byte[] ReadCapped(Stream src, int cap, State s)
    {
        using var ms = new MemoryStream();
        var buf = new byte[81920];
        int n;
        while ((n = src.Read(buf, 0, buf.Length)) > 0)
        {
            ms.Write(buf, 0, n);
            s.Bytes += n;
            if (s.Bytes > MaxTotalBytes)
                throw new ErpException($"Gói giải nén ra hơn {MaxTotalBytes / 1024 / 1024} MB — chia nhỏ rồi nhập từng phần.");
            if (ms.Length > cap) break;
        }
        return ms.ToArray();
    }

    // ------------------------------------------------------------------ ghép PDF với XML

    private static string Dir(string path) => path.Contains('/') ? path[..path.LastIndexOf('/')] : "";

    private static string Base(string path)
    {
        var name = path[(path.LastIndexOf('/') + 1)..];
        var dot = name.LastIndexOf('.');
        return (dot > 0 ? name[..dot] : name).ToUpperInvariant();
    }

    private static string TrimZeros(string s) => s.TrimStart('0') is { Length: > 0 } t ? t : "0";

    /// <summary>Các XML có số hoá đơn nằm trong tên PDF (bỏ số 0 đầu); nhiều hoá đơn cùng số thì cần thêm ký hiệu hoặc MST người bán trong tên.</summary>
    private static List<BundleXml> ByNumber(string pdf, IEnumerable<BundleXml> xmls)
    {
        var b = Base(pdf);
        var digits = Regex.Matches(b, "[0-9]+").Select(m => TrimZeros(m.Value)).ToHashSet();
        var hits = xmls.Where(x => x.Number is { Length: > 0 } no && digits.Contains(TrimZeros(no))).ToList();
        if (hits.Count <= 1) return hits;
        var tokens = Regex.Split(b, "[^0-9A-Z]+").Where(t => t.Length > 0).ToList();
        return hits.Where(x =>
            x.Series is { Length: > 0 } sr && tokens.Any(t => t.EndsWith(sr.ToUpperInvariant(), StringComparison.Ordinal))
            || x.SellerTaxCode is { Length: > 0 } mst && tokens.Contains(mst.Replace("-", "").ToUpperInvariant())).ToList();
    }

    /// <summary>
    /// Ghép theo chữ đọc được trong PDF (bản thể hiện hoá đơn điện tử luôn in ký hiệu, số hoá đơn, MST người bán): XML khớp khi chữ có đủ
    /// (a) MST người bán (mọi phần của MST chi nhánh "0100000001-001"), (b) ký hiệu (cho phép số đầu "1C26TAA" ↔ "C26TAA"), (c) số hoá đơn — dạng đệm 0 /
    /// từ 4 chữ số trở lên đứng riêng, hoặc số ngắn đứng ngay sau nhãn "Số" / "No". XML thiếu MST hoặc ký hiệu thì không ghép theo nội dung.
    /// </summary>
    public static List<BundleXml> ByContent(string? text, IEnumerable<BundleXml> xmls)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var up = text.ToUpperInvariant();
        var tokens = Regex.Split(up, "[^0-9A-Z]+").Where(t => t.Length > 0).ToHashSet();
        var digitTokens = tokens.Where(t => t.All(char.IsAsciiDigit)).ToList();
        bool NumberIn(string no)
        {
            var n = TrimZeros(no);
            if (digitTokens.Any(t => TrimZeros(t) == n && t.Length >= 4)) return true;
            // Số ngắn không đệm (vd "Số: 5"): chỉ nhận khi đứng ngay sau nhãn số hoá đơn — tránh nhầm với số lượng / ngày.
            return Regex.IsMatch(up, @"(?<![\p{L}\p{N}])(SỐ|NO)(\s+HO[ÁÀ]\s*Đ[ƠO]N|\s+H[ÓO]A\s*Đ[ƠO]N|\s+HĐ)?\.?(\s*\(NO\.?\))?\s*[:.]?\s*0*"
                + Regex.Escape(n) + "(?![0-9])");
        }
        // MST in từng ô ("0 1 0 0 …"): so thêm trên chữ đã bỏ khoảng trắng / gạch.
        var compact = Regex.Replace(up, @"[\s\-]+", "");
        bool TaxIn(string mst)
        {
            var m = mst.ToUpperInvariant();
            return m.Split('-', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).All(tokens.Contains)
                || Regex.Replace(m, @"[\s\-]+", "") is { Length: >= 10 } c && compact.Contains(c, StringComparison.Ordinal);
        }
        return xmls.Where(x =>
            x.Number is { Length: > 0 } no && x.Series is { Length: > 0 } sr && x.SellerTaxCode is { Length: > 0 } mst
            && TaxIn(mst)
            && tokens.Any(t => t.EndsWith(sr.ToUpperInvariant(), StringComparison.Ordinal))
            && NumberIn(no)).ToList();
    }

    /// <summary>
    /// Ghép từng PDF với một XML hoá đơn, theo thứ tự: (1) cùng thư mục, cùng tên; (2) cùng tên ở thư mục khác (gói tách thư mục xml/ và pdf/);
    /// (3) số hoá đơn trong tên PDF, xét các XML cùng thư mục; (4) thư mục / ZIP chỉ có một XML → PDF trong đó thuộc hoá đơn ấy;
    /// (5) số hoá đơn trong tên PDF, xét cả gói; (6) chữ trong PDF (textOf — chỉ đọc khi 1–5 không ghép được) có MST người bán + ký hiệu + số hoá đơn.
    /// Chỉ ghép khi đúng một hoá đơn khớp; còn lại để người dùng tự chọn.
    /// </summary>
    public static BundlePairing Pair(IReadOnlyList<BundleXml> xmls, IReadOnlyList<string> pdfs, Func<string, string?>? textOf = null)
    {
        var byXml = xmls.ToDictionary(x => x.Path, _ => new List<string>());
        var unmatched = new List<string>();
        var byContent = new HashSet<string>();
        foreach (var pdf in pdfs)
        {
            var dir = Dir(pdf);
            var sameDir = xmls.Where(x => Dir(x.Path) == dir).ToList();
            var sameName = xmls.Where(x => Base(x.Path) == Base(pdf)).ToList();
            BundleXml? hit = null;
            if (sameName.Where(x => Dir(x.Path) == dir).ToList() is [var a]) hit = a;
            else if (sameName is [var b]) hit = b;
            else if (ByNumber(pdf, sameDir) is [var c]) hit = c;
            else if (sameDir is [var d]) hit = d;
            else if (ByNumber(pdf, xmls) is [var e]) hit = e;
            else if (textOf is not null && xmls.Count > 0 && ByContent(textOf(pdf), xmls) is [var f])
            {
                hit = f;
                byContent.Add(pdf);
            }
            if (hit is null) unmatched.Add(pdf);
            else byXml[hit.Path].Add(pdf);
        }
        return new BundlePairing(byXml, unmatched) { ByContent = byContent };
    }
}
