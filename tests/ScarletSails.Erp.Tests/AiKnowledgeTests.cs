using System.IO.Compression;
using System.Text;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Features;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Cấu hình trợ lý + kho kiến thức (186): gộp chung / riêng, kiểm tra nhập, chia đoạn, tìm theo từ, tài liệu ghim, đọc tệp.</summary>
public class AiKnowledgeTests
{
    private static readonly HashSet<string> Known = AssistantTools.All.Select(t => t.Name).ToHashSet();

    [Fact]
    public void Merge_defaults_when_nothing_configured()
    {
        var e = AssistantConfig.Merge(null, null);
        Assert.Equal(AssistantConfig.DefaultName, e.Name);
        Assert.Equal(AssistantConfig.DefaultSuggestions, e.Suggestions);
        Assert.Null(e.SystemInstructions);
        Assert.Empty(e.DisabledTools);
        Assert.Equal(12000, e.PinnedMaxChars);
    }

    [Fact]
    public void Merge_company_overrides_texts_appends_instructions_unions_tools()
    {
        var sys = new AssistantConfigRow { AssistantName = "Lotus AI", Greeting = "Chào", Suggestions = ["A?"], Instructions = "Chung", DisabledTools = ["payroll_summary"], PinnedMaxChars = 5000 };
        var co = new AssistantConfigRow { CompanyId = 1, AssistantName = "  ", Suggestions = ["B?", "C?"], Instructions = "Riêng", DisabledTools = ["find_vouchers", "payroll_summary"], PinnedMaxChars = 99 };
        var e = AssistantConfig.Merge(sys, co);
        Assert.Equal("Lotus AI", e.Name);                 // đơn vị để trống → theo chung
        Assert.Equal("Chào", e.Greeting);
        Assert.Equal(["B?", "C?"], e.Suggestions);         // đơn vị đặt → thay chung
        Assert.Equal("Chung", e.SystemInstructions);
        Assert.Equal("Riêng", e.CompanyInstructions);
        Assert.Equal(["find_vouchers", "payroll_summary"], e.DisabledTools.Order());
        Assert.Equal(5000, e.PinnedMaxChars);              // chỉ lấy ở dòng chung
        Assert.Equal(["A?"], AssistantConfig.Merge(sys, new AssistantConfigRow { CompanyId = 1 }).Suggestions);
    }

    [Fact]
    public void Validate_limits_and_unknown_tools()
    {
        Assert.Empty(AssistantConfig.Validate("Tên", "Chào", ["a", " a ", "", "b"], "x", ["find_vouchers"], 12000, Known, out var s, out var d));
        Assert.Equal(["a", "b"], s);
        Assert.Equal(["find_vouchers"], d);
        var errs = AssistantConfig.Validate(new string('x', 61), new string('x', 501), Enumerable.Range(1, 7).Select(i => "q" + i), new string('x', 8001),
            ["khong_co"], 60000, Known, out _, out _);
        Assert.Equal(6, errs.Count);
        Assert.Contains(errs, e => e.Contains("khong_co"));
        Assert.Contains(errs, e => e.Contains("8.000"));
        Assert.Single(AssistantConfig.Validate(null, null, [new string('x', 151)], null, null, null, Known, out _, out _));
    }

    [Fact]
    public void Chunks_group_paragraphs_and_split_long_ones()
    {
        var content = string.Join("\n\n", Enumerable.Range(1, 30).Select(i => $"Đoạn {i}: " + new string('a', 60)));
        var chunks = KnowledgeBase.Chunks(content);
        Assert.True(chunks.Count >= 3);
        Assert.All(chunks, c => Assert.True(c.Length <= KnowledgeBase.ChunkChars));
        Assert.Equal(30, chunks.Sum(c => c.Split('\n').Length));   // không mất đoạn nào
        var longPara = string.Join(' ', Enumerable.Repeat("chữ", 1000));
        Assert.All(KnowledgeBase.Chunks(longPara), c => Assert.True(c.Length <= KnowledgeBase.ChunkChars));
    }

    private static readonly KnowledgeDoc[] Docs =
    [
        new() { Id = 1, Title = "Quy chế công tác phí", Content = "Công tác phí trong nước: phụ cấp lưu trú 200.000 đ/ngày.\n\nTiền phòng nghỉ tối đa 1.000.000 đ/đêm, phải có hoá đơn." },
        new() { Id = 2, Title = "Quy trình thanh toán", Content = "Đề nghị thanh toán trên 20 triệu đồng phải chuyển khoản.\n\nKế toán trưởng duyệt trước khi chi." },
        new() { Id = 3, Title = "Chính sách bán hàng", Content = "Chiết khấu thanh toán 2% nếu khách trả trong 10 ngày." },
    ];

    [Fact]
    public void Search_ignores_diacritics_and_ranks_relevant_chunk()
    {
        var hits = KnowledgeBase.Search(Docs, "tien phong nghi cong tac");
        Assert.NotEmpty(hits);
        Assert.Equal(1, hits[0].DocId);
        Assert.Contains("phòng nghỉ", hits[0].Text);
        Assert.Equal("Quy chế công tác phí", hits[0].Title);
    }

    [Fact]
    public void Search_requires_half_of_terms_and_skips_stopwords()
    {
        Assert.Empty(KnowledgeBase.Search(Docs, "lương tháng mười ba thưởng tết"));   // không đoạn nào khớp nửa số từ
        Assert.Empty(KnowledgeBase.Search(Docs, "là và của có"));                       // toàn từ phổ biến
        var hits = KnowledgeBase.Search(Docs, "chiết khấu thanh toán bao nhiêu phần trăm");
        Assert.Equal(3, hits[0].DocId);
        Assert.True(KnowledgeBase.Search(Docs, "thanh toán").Count <= KnowledgeBase.TopHits);
    }

    [Fact]
    public void Pinned_block_respects_budget()
    {
        var docs = new[]
        {
            new KnowledgeDoc { Id = 1, Title = "A", Content = new string('a', 500), Pinned = true },
            new KnowledgeDoc { Id = 2, Title = "B \"x\"", Content = new string('b', 5000), Pinned = true },
            new KnowledgeDoc { Id = 3, Title = "C", Content = "c", Pinned = true },
        };
        var (text, used) = KnowledgeBase.PinnedBlock(docs, 2000);
        Assert.True(text.Length <= 2000 + 20);
        Assert.Equal(2, used);                                 // B bị cắt, C không còn chỗ
        Assert.Contains("…(cắt bớt)", text);
        Assert.Contains("ten=\"B 'x'\"", text);
        Assert.Equal(("", 0), KnowledgeBase.PinnedBlock(docs, 0));
    }

    [Fact]
    public void Extract_text_files()
    {
        var bom = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("Quy chế\r\n\r\n\r\n\r\nĐiều 1   \nNội dung")).ToArray();
        var x = KnowledgeBase.Extract("quy-che.txt", bom);
        Assert.Equal("txt", x.Kind);
        Assert.Equal("Quy chế\n\nĐiều 1\nNội dung", x.Content);
        Assert.Equal("md", KnowledgeBase.Extract("a.md", Encoding.UTF8.GetBytes("# Tiêu đề")).Kind);
        Assert.Contains("UTF-8", Assert.Throws<ErpException>(() => KnowledgeBase.Extract("a.txt", [0x51, 0x75, 0xE1, 0x20, 0xFF])).Message);
        Assert.Contains(".docx", Assert.Throws<ErpException>(() => KnowledgeBase.Extract("a.doc", [1, 2, 3])).Message);
        Assert.Throws<ErpException>(() => KnowledgeBase.Extract("a.exe", [1]));
        Assert.Throws<ErpException>(() => KnowledgeBase.Extract("a.txt", []));
        var big = KnowledgeBase.Extract("big.txt", Encoding.UTF8.GetBytes(new string('x', KnowledgeBase.MaxContent + 10)));
        Assert.True(big.Truncated);
        Assert.Equal(KnowledgeBase.MaxContent, big.Content.Length);
    }

    private static byte[] Docx(string bodyXml)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            using var w = new StreamWriter(zip.CreateEntry("word/document.xml").Open(), new UTF8Encoding(false));
            w.Write(bodyXml);
        }
        return ms.ToArray();
    }

    private const string W = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";

    [Fact]
    public void Extract_docx_paragraphs_and_tables()
    {
        var xml = $"""
            <?xml version="1.0" encoding="UTF-8"?><w:document {W}><w:body>
            <w:p><w:r><w:t>Điều 1.</w:t></w:r><w:r><w:t xml:space="preserve"> Phạm vi</w:t></w:r></w:p>
            <w:p><w:r><w:t>Dòng</w:t><w:br/><w:t>mới</w:t></w:r></w:p>
            <w:tbl><w:tr><w:tc><w:p><w:r><w:t>Chức danh</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>Mức</w:t></w:r></w:p></w:tc></w:tr>
            <w:tr><w:tc><w:p><w:r><w:t>Giám đốc</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>500.000</w:t></w:r></w:p></w:tc></w:tr></w:tbl>
            </w:body></w:document>
            """;
        var x = KnowledgeBase.Extract("quy-che.docx", Docx(xml));
        Assert.Equal("docx", x.Kind);
        Assert.Contains("Điều 1. Phạm vi\n", x.Content);
        Assert.Contains("Dòng\nmới", x.Content);
        Assert.Contains("Chức danh | Mức\n", x.Content);
        Assert.Contains("Giám đốc | 500.000", x.Content);
    }

    [Fact]
    public void Extract_docx_rejects_dtd_and_garbage()
    {
        var xxe = $"""<?xml version="1.0"?><!DOCTYPE d [<!ENTITY x SYSTEM "file:///c:/windows/win.ini">]><w:document {W}><w:body><w:p><w:r><w:t>&x;</w:t></w:r></w:p></w:body></w:document>""";
        Assert.Throws<ErpException>(() => KnowledgeBase.Extract("x.docx", Docx(xxe)));
        Assert.Throws<ErpException>(() => KnowledgeBase.Extract("x.docx", Encoding.UTF8.GetBytes("không phải zip")));
        Assert.Contains("PDF", Assert.Throws<ErpException>(() => KnowledgeBase.Extract("x.pdf", Encoding.UTF8.GetBytes("%PDF-1.4 hỏng"))).Message);
    }

    [Fact]
    public void Knowledge_tool_is_available_to_every_assistant_user_unless_disabled()
    {
        Assert.Equal(Perm.AiUse, AssistantTools.PermOf(AssistantTools.KnowledgeToolName));
        var eff = AssistantConfig.Merge(new AssistantConfigRow { DisabledTools = ["find_vouchers"] }, null);
        var usable = AssistantService.UsableTools(p => p is "ai.use" or "voucher.view", eff, hasKnowledge: true);
        Assert.Equal([AssistantTools.KnowledgeToolName], usable);
        Assert.Empty(AssistantService.UsableTools(p => p is "ai.use", eff, hasKnowledge: false));
    }
}
