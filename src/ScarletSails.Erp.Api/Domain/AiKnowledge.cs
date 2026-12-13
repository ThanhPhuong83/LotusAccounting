using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một dòng ai_assistant_settings (186): company_id null = chung hệ thống.</summary>
public sealed class AssistantConfigRow
{
    public int? CompanyId { get; set; }
    public string? AssistantName { get; set; }
    public string? Greeting { get; set; }
    public string[] Suggestions { get; set; } = [];
    public string? Instructions { get; set; }
    public string[] DisabledTools { get; set; } = [];
    public int PinnedMaxChars { get; set; } = AssistantConfig.DefaultPinnedMaxChars;
    public DateTime UpdatedAt { get; set; }
    public string? UpdatedByName { get; set; }

    public const string SelectColumns = """
        s.company_id as CompanyId, s.assistant_name as AssistantName, s.greeting as Greeting, s.suggestions as Suggestions, s.instructions as Instructions,
        s.disabled_tools as DisabledTools, s.pinned_max_chars as PinnedMaxChars, s.updated_at as UpdatedAt, u.full_name as UpdatedByName
        """;
}

/// <summary>Cấu hình trợ lý đang áp dụng cho một đơn vị (đã gộp chung + riêng).</summary>
public sealed record AssistantEffective(string Name, string Greeting, string[] Suggestions, string? SystemInstructions, string? CompanyInstructions,
    HashSet<string> DisabledTools, int PinnedMaxChars);

public static class AssistantConfig
{
    public const int MaxName = 60, MaxGreeting = 500, MaxSuggestions = 6, MaxSuggestion = 150, MaxInstructions = 8000;
    public const int DefaultPinnedMaxChars = 12000, MaxPinnedMaxChars = 50000;

    public const string DefaultName = "Trợ lý AI";
    public const string DefaultGreeting = "Trợ lý tự tra sổ sách của đơn vị đang chọn (chỉ đọc, không sửa dữ liệu) rồi trả lời kèm con số và kỳ số liệu.";
    public static readonly string[] DefaultSuggestions =
    [
        "Doanh thu và lợi nhuận từ đầu năm đến nay?",
        "Năm khách hàng nợ nhiều nhất hiện nay?",
        "Tiền mặt và tiền gửi ngân hàng tháng này biến động thế nào?",
        "Mặt hàng nào bán chạy nhất quý này?",
        "Dự án nào đang lỗ?",
    ];

    /// <summary>
    /// Gộp: tên / lời chào / gợi ý — riêng đơn vị (nếu đặt) thay chung, chung thay mặc định; hướng dẫn — giữ cả hai (chung trước, đơn vị sau);
    /// công cụ tắt — hợp; giới hạn ký tự tài liệu ghim — chỉ lấy ở dòng chung.
    /// </summary>
    public static AssistantEffective Merge(AssistantConfigRow? sys, AssistantConfigRow? co)
    {
        static string? Val(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        static string[]? Arr(string[]? a) => a is { Length: > 0 } ? a : null;
        var disabled = new HashSet<string>(sys?.DisabledTools ?? [], StringComparer.Ordinal);
        disabled.UnionWith(co?.DisabledTools ?? []);
        return new AssistantEffective(
            Val(co?.AssistantName) ?? Val(sys?.AssistantName) ?? DefaultName,
            Val(co?.Greeting) ?? Val(sys?.Greeting) ?? DefaultGreeting,
            Arr(co?.Suggestions) ?? Arr(sys?.Suggestions) ?? DefaultSuggestions,
            Val(sys?.Instructions), Val(co?.Instructions), disabled,
            sys?.PinnedMaxChars ?? DefaultPinnedMaxChars);
    }

    /// <summary>Kiểm tra cấu hình nhập; trả lỗi tiếng Việt. Gợi ý trống bị bỏ, trùng bị bỏ.</summary>
    public static List<string> Validate(string? name, string? greeting, IEnumerable<string>? suggestions, string? instructions, IEnumerable<string>? disabledTools,
        int? pinnedMaxChars, ISet<string> knownTools, out string[] cleanSuggestions, out string[] cleanDisabled)
    {
        var errs = new List<string>();
        if ((name?.Trim().Length ?? 0) > MaxName) errs.Add($"Tên trợ lý tối đa {MaxName} ký tự.");
        if ((greeting?.Trim().Length ?? 0) > MaxGreeting) errs.Add($"Lời chào tối đa {MaxGreeting} ký tự.");
        cleanSuggestions = (suggestions ?? []).Select(s => (s ?? "").Trim()).Where(s => s.Length > 0).Distinct().ToArray();
        if (cleanSuggestions.Length > MaxSuggestions) errs.Add($"Tối đa {MaxSuggestions} câu gợi ý.");
        if (cleanSuggestions.Any(s => s.Length > MaxSuggestion)) errs.Add($"Mỗi câu gợi ý tối đa {MaxSuggestion} ký tự.");
        if ((instructions?.Trim().Length ?? 0) > MaxInstructions) errs.Add($"Hướng dẫn tối đa {MaxInstructions:N0} ký tự.".Replace(',', '.'));
        cleanDisabled = (disabledTools ?? []).Select(t => (t ?? "").Trim()).Where(t => t.Length > 0).Distinct().ToArray();
        var unknown = cleanDisabled.Where(t => !knownTools.Contains(t)).ToList();
        if (unknown.Count > 0) errs.Add($"Không có công cụ: {string.Join(", ", unknown)}.");
        if (pinnedMaxChars is < 0 or > MaxPinnedMaxChars) errs.Add($"Giới hạn ký tự tài liệu ghim từ 0 đến {MaxPinnedMaxChars:N0}.".Replace(',', '.'));
        return errs;
    }
}

/// <summary>Tài liệu kho kiến thức dùng khi trả lời (đã lọc đang dùng + phạm vi đơn vị).</summary>
public sealed class KnowledgeDoc
{
    public int Id { get; set; }
    public int? CompanyId { get; set; }
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public bool Pinned { get; set; }
}

public sealed record KnowledgeHit(int DocId, string Title, int Chunk, string Text, double Score);

/// <summary>
/// Kho kiến thức (186): chia đoạn, tìm theo từ (bỏ dấu, trọng số IDF, phải khớp ít nhất nửa số từ của câu tìm), ghép tài liệu ghim vào chỉ dẫn hệ thống.
/// Không dùng vector — tài liệu nội bộ của đơn vị thường ít, tìm theo từ đủ dùng và giải thích được.
/// </summary>
public static partial class KnowledgeBase
{
    public const int MaxTitle = 300, MaxContent = 200_000;
    public const int ChunkChars = 900, TopHits = 4;
    public const double MinCoverage = 0.5;

    // Từ phổ biến (dạng đã bỏ dấu) không dùng để chấm điểm.
    private static readonly HashSet<string> Stop =
    [
        "la", "va", "cua", "co", "cho", "cac", "nhung", "duoc", "trong", "voi", "khong", "nay", "do", "thi", "mot", "khi", "nao", "gi", "the", "de",
        "theo", "ve", "toi", "ban", "nhu", "bao", "nhieu", "o", "tai", "ra", "vao", "hay", "hoac", "neu", "can", "phai", "se", "da", "dang", "lam",
        "nhe", "a", "ah", "oi", "giup", "xin", "hoi",
    ];

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex WordRe();

    public static List<string> Terms(string text)
        => WordRe().Matches(AiMasker.Normalize(text)).Select(m => m.Value).Where(w => w.Length >= 2 && !Stop.Contains(w)).ToList();

    /// <summary>Chia nội dung thành đoạn ~900 ký tự theo đoạn văn / dòng; đoạn văn quá dài cắt ở khoảng trắng.</summary>
    public static List<string> Chunks(string content)
    {
        var parts = new List<string>();
        foreach (var raw in Regex.Split(content.Replace("\r\n", "\n"), @"\n\s*\n|\n"))
        {
            var p = raw.Trim();
            if (p.Length == 0) continue;
            while (p.Length > ChunkChars * 4 / 3)
            {
                var cut = p.LastIndexOf(' ', ChunkChars);
                if (cut < ChunkChars / 2) cut = ChunkChars;
                parts.Add(p[..cut].Trim());
                p = p[cut..].Trim();
            }
            if (p.Length > 0) parts.Add(p);
        }
        var chunks = new List<string>();
        var sb = new StringBuilder();
        foreach (var p in parts)
        {
            if (sb.Length > 0 && sb.Length + p.Length + 1 > ChunkChars)
            {
                chunks.Add(sb.ToString());
                sb.Clear();
            }
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(p);
        }
        if (sb.Length > 0) chunks.Add(sb.ToString());
        return chunks;
    }

    /// <summary>Tìm đoạn liên quan: điểm = Σ IDF × (1 + log tần suất) của từ khớp, cộng khi từ có trong tiêu đề, cộng khi khớp cụm hai từ liền.</summary>
    public static List<KnowledgeHit> Search(IEnumerable<KnowledgeDoc> docs, string query, int top = TopHits)
    {
        var q = Terms(query).Distinct().ToList();
        if (q.Count == 0) return [];
        var units = docs.SelectMany(d => Chunks(d.Content).Select((c, i) => (Doc: d, Index: i, Text: c, Terms: Terms(c), TitleTerms: Terms(d.Title).ToHashSet())))
            .ToList();
        if (units.Count == 0) return [];
        var df = q.ToDictionary(t => t, t => units.Count(u => u.Terms.Contains(t) || u.TitleTerms.Contains(t)));
        var qNorm = string.Join(' ', Terms(query));
        var pairs = Enumerable.Range(0, Math.Max(0, q.Count - 1)).Select(i => q[i] + " " + q[i + 1]).Where(p => qNorm.Contains(p)).ToList();
        var hits = new List<KnowledgeHit>();
        foreach (var u in units)
        {
            var tf = u.Terms.GroupBy(t => t).ToDictionary(g => g.Key, g => g.Count());
            double score = 0;
            var matched = 0;
            foreach (var t in q)
            {
                var inBody = tf.TryGetValue(t, out var n);
                var inTitle = u.TitleTerms.Contains(t);
                if (!inBody && !inTitle) continue;
                matched++;
                var idf = Math.Log(1 + (double)units.Count / Math.Max(1, df[t]));
                score += idf * ((inBody ? 1 + Math.Log(n) : 0) + (inTitle ? 0.5 : 0));
            }
            if ((double)matched / q.Count < MinCoverage) continue;
            var body = " " + string.Join(' ', u.Terms) + " ";
            score += pairs.Count(p => body.Contains(" " + p + " ")) * 0.5;
            hits.Add(new KnowledgeHit(u.Doc.Id, u.Doc.Title, u.Index + 1, u.Text, Math.Round(score, 3)));
        }
        return hits.OrderByDescending(h => h.Score).ThenBy(h => h.DocId).ThenBy(h => h.Chunk).Take(top).ToList();
    }

    /// <summary>Tài liệu ghim đưa vào chỉ dẫn hệ thống, tối đa maxChars ký tự (tài liệu cuối có thể bị cắt, ghi rõ). Trả (đoạn chỉ dẫn, số tài liệu đưa vào).</summary>
    public static (string Text, int Used) PinnedBlock(IEnumerable<KnowledgeDoc> pinned, int maxChars)
    {
        if (maxChars <= 0) return ("", 0);
        var sb = new StringBuilder();
        var used = 0;
        foreach (var d in pinned)
        {
            var left = maxChars - sb.Length;
            if (left < 200) break;
            var body = d.Content.Trim();
            var head = $"\n<tai_lieu ten=\"{d.Title.Replace("\"", "'")}\">\n";
            const string tail = "\n</tai_lieu>";
            var room = left - head.Length - tail.Length;
            if (room < 100) break;
            if (body.Length > room) body = body[..room] + "…(cắt bớt)";
            sb.Append(head).Append(body).Append(tail);
            used++;
        }
        return (sb.ToString(), used);
    }

    // ---------------- Đọc chữ từ tệp tải lên ----------------

    public const int MaxFileBytes = 10 * 1024 * 1024;
    private const long MaxDocxXmlBytes = 50L * 1024 * 1024;

    public sealed record Extracted(string Kind, string Content, bool Truncated);

    /// <summary>Đọc chữ: .txt / .md (UTF-8), .docx (Word), .pdf (có lớp chữ). Định dạng khác / không đọc được → ErpException.</summary>
    public static Extracted Extract(string fileName, byte[] bytes)
    {
        if (bytes.Length == 0) throw new ErpException("Tệp rỗng.");
        if (bytes.Length > MaxFileBytes) throw new ErpException($"Tệp lớn hơn {MaxFileBytes / 1024 / 1024} MB.");
        var ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        var (kind, text) = ext switch
        {
            ".txt" => ("txt", Utf8(bytes)),
            ".md" or ".markdown" => ("md", Utf8(bytes)),
            ".docx" => ("docx", Docx(bytes)),
            ".pdf" => ("pdf", Pdf(bytes)),
            ".doc" => throw new ErpException("Tệp Word cũ (.doc) chưa đọc được — mở bằng Word, lưu thành .docx rồi tải lại."),
            _ => throw new ErpException("Chỉ nhận tệp .txt, .md, .docx, .pdf."),
        };
        text = Tidy(text);
        if (text.Length == 0) throw new ErpException("Không đọc được chữ nào trong tệp.");
        var truncated = text.Length > MaxContent;
        return new Extracted(kind, truncated ? text[..MaxContent] : text, truncated);
    }

    /// <summary>Gọn khoảng trắng: bỏ khoảng trắng cuối dòng, tối đa một dòng trống liền.</summary>
    public static string Tidy(string s)
    {
        s = s.Replace("\r\n", "\n").Replace('\r', '\n').Replace(' ', ' ');
        s = Regex.Replace(s, @"[ \t]+\n", "\n");
        s = Regex.Replace(s, @"\n{3,}", "\n\n");
        return s.Trim();
    }

    private static string Utf8(byte[] b)
    {
        try
        {
            var start = b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF ? 3 : 0;
            return new UTF8Encoding(false, true).GetString(b, start, b.Length - start);
        }
        catch (DecoderFallbackException)
        {
            throw new ErpException("Tệp chữ phải mã hoá UTF-8 (trong Notepad: Lưu thành… › Mã hoá UTF-8).");
        }
    }

    /// <summary>Word .docx: đọc word/document.xml — đoạn văn xuống dòng, ô bảng ngăn bằng " | ", hàng bảng xuống dòng. Không xử lý DTD (chặn XXE).</summary>
    private static string Docx(byte[] b)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(b), ZipArchiveMode.Read);
            var entry = zip.GetEntry("word/document.xml") ?? throw new ErpException("Không phải tệp Word (.docx) hợp lệ.");
            if (entry.Length > MaxDocxXmlBytes) throw new ErpException("Nội dung tệp Word quá lớn.");
            using var xr = XmlReader.Create(entry.Open(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true });
            const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var sb = new StringBuilder();
            var cellDepth = 0;
            // ReadElementContentAsString đã đưa con trỏ tới nút kế tiếp — vòng sau xử lý luôn nút đó, không Read() thêm (kẻo bỏ sót thẻ w:br liền sau).
            var advanced = false;
            while (advanced || xr.Read())
            {
                advanced = false;
                if (xr.NamespaceURI != W) continue;
                if (xr.NodeType == XmlNodeType.Element)
                {
                    switch (xr.LocalName)
                    {
                        case "t": sb.Append(xr.ReadElementContentAsString()); advanced = !xr.EOF; break;
                        case "tab": sb.Append('\t'); break;
                        case "br" or "cr": sb.Append('\n'); break;
                        case "tc" when !xr.IsEmptyElement: cellDepth++; break;
                    }
                }
                else if (xr.NodeType == XmlNodeType.EndElement)
                {
                    switch (xr.LocalName)
                    {
                        case "p": sb.Append(cellDepth > 0 ? " " : "\n"); break;
                        case "tc":
                            cellDepth = Math.Max(0, cellDepth - 1);
                            while (sb.Length > 0 && sb[^1] == ' ') sb.Length--;
                            sb.Append(" | ");
                            break;
                        case "tr":
                            if (sb.Length >= 3 && sb[^1] == ' ' && sb[^2] == '|' && sb[^3] == ' ') sb.Length -= 3;
                            sb.Append('\n');
                            break;
                    }
                }
            }
            return sb.ToString();
        }
        catch (ErpException) { throw; }
        catch (Exception e) when (e is InvalidDataException or XmlException or IOException)
        {
            throw new ErpException("Không đọc được tệp Word — tệp hỏng hoặc không phải .docx.");
        }
    }

    private static string Pdf(byte[] b)
    {
        var lines = PdfText.Lines(b, maxPages: 500);
        if (lines.Count == 0)
            throw new ErpException("PDF không có lớp chữ (bản quét / ảnh) hoặc có mật khẩu — hãy dùng tệp có chữ, hoặc dán nội dung vào ô chữ.");
        return string.Join('\n', lines);
    }
}
