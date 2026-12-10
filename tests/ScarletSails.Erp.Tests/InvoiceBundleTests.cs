using System.IO.Compression;
using System.Text;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class InvoiceBundleTests
{
    private static byte[] T(string s) => Encoding.UTF8.GetBytes(s);

    private static byte[] Zip(params (string Name, byte[] Content)[] entries)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, content) in entries)
            {
                var e = zip.CreateEntry(name, CompressionLevel.Optimal);
                using var s = e.Open();
                s.Write(content);
            }
        return ms.ToArray();
    }

    [Fact]
    public void Loose_files_pass_through_and_others_are_skipped()
    {
        var (files, skipped) = InvoiceBundle.Expand([("HD 88.xml", T("<HDon/>")), ("HD 88.pdf", T("%PDF-1.7")), ("ghi chu.docx", T("PK.."))]);
        Assert.Equal(["HD 88.xml", "HD 88.pdf"], files.Select(f => f.Path));
        Assert.Equal("ghi chu.docx", Assert.Single(skipped).Path);
    }

    [Fact]
    public void Expands_folders_and_nested_zips_and_drops_os_junk()
    {
        var inner = Zip(("1C26TAA_88.xml", T("<HDon/>")), ("1C26TAA_88.pdf", T("%PDF-1.7")));
        var outer = Zip(("NCC A/HD1.xml", T("<HDon/>")), ("NCC A/HD1.pdf", T("%PDF-1.7")), ("NCC B/hd88.zip", inner),
            ("__MACOSX/NCC A/._HD1.pdf", T("junk")), ("NCC A/.DS_Store", T("junk")), ("NCC A/Thumbs.db", T("junk")), ("NCC A/bang-ke.xlsx", T("PK")));
        var (files, skipped) = InvoiceBundle.Expand("thang 12.zip", outer);
        Assert.Equal(["thang 12.zip/NCC A/HD1.xml", "thang 12.zip/NCC A/HD1.pdf", "thang 12.zip/NCC B/hd88.zip/1C26TAA_88.xml", "thang 12.zip/NCC B/hd88.zip/1C26TAA_88.pdf"],
            files.Select(f => f.Path));
        Assert.Equal("thang 12.zip/NCC A/bang-ke.xlsx", Assert.Single(skipped).Path);
        Assert.Equal("1C26TAA_88.pdf", files[3].Name);
        Assert.Equal("%PDF-1.7", Encoding.UTF8.GetString(files[3].Content));
    }

    [Fact]
    public void Path_traversal_names_are_neutralised_and_duplicates_renamed()
    {
        var zip = Zip(("../../etc/hd.xml", T("<a/>")), ("a/./hd.xml", T("<b/>")), ("a/hd.xml", T("<c/>")));
        var (files, _) = InvoiceBundle.Expand("g.zip", zip);
        Assert.Equal(["g.zip/etc/hd.xml", "g.zip/a/hd.xml", "g.zip/a/hd (2).xml"], files.Select(f => f.Path));
        Assert.DoesNotContain(files, f => f.Path.Contains(".."));
    }

    [Fact]
    public void Too_deep_nesting_is_skipped()
    {
        var z = Zip(("hd.xml", T("<a/>")));
        for (var i = 0; i < 3; i++) z = Zip(($"lop{i}.zip", z));
        var (files, skipped) = InvoiceBundle.Expand("ngoai.zip", z);   // ngoai.zip > lop2 > lop1 > lop0 > hd.xml
        Assert.Empty(files);
        Assert.Contains(skipped, s => s.Reason.Contains("lồng"));
    }

    [Fact]
    public void Zip_bomb_is_stopped_by_total_decompressed_size()
    {
        // 6 PDF "rỗng" 9 MB mỗi tệp nén còn vài KB; cho thêm nhiều ZIP lồng nhân bản → vượt tổng 200 MB thì dừng.
        var big = new byte[9 * 1024 * 1024];
        var layer = Zip(Enumerable.Range(0, 6).Select(i => ($"p{i}.pdf", big)).ToArray());
        var bomb = Zip(Enumerable.Range(0, 5).Select(i => ($"l{i}.zip", layer)).ToArray());
        var ex = Assert.Throws<ErpException>(() => InvoiceBundle.Expand("bom.zip", bomb));
        Assert.Contains("200 MB", ex.Message);
    }

    [Fact]
    public void Oversized_entry_is_skipped_and_entry_count_is_limited()
    {
        var (files, skipped) = InvoiceBundle.Expand("a.zip", Zip(("to.pdf", new byte[11 * 1024 * 1024]), ("nho.pdf", T("%PDF"))));
        Assert.Equal("a.zip/nho.pdf", Assert.Single(files).Path);
        Assert.Contains("10 MB", Assert.Single(skipped).Reason);

        var many = Zip(Enumerable.Range(0, InvoiceBundle.MaxEntries + 1).Select(i => ($"{i}.txt", T("x"))).ToArray());
        Assert.Throws<ErpException>(() => InvoiceBundle.Expand("nhieu.zip", many));
    }

    [Fact]
    public void Broken_zip_is_reported_not_thrown()
    {
        var (files, skipped) = InvoiceBundle.Expand("hong.zip", T("PK\u0003\u0004 khong phai zip"));
        Assert.Empty(files);
        Assert.Contains("ZIP", Assert.Single(skipped).Reason);
    }

    // ------------------------------------------------------------------ ghép

    private static BundleXml X(string path, string number, string series = "C26TAA", string mst = "0101234567") => new(path, series, number, mst);

    [Fact]
    public void Pairs_by_same_name_first_even_across_folders()
    {
        var xmls = new[] { X("g.zip/xml/HD_00000088.xml", "88"), X("g.zip/xml/HD_00000089.xml", "89") };
        var (by, un) = InvoiceBundle.Pair(xmls, ["g.zip/pdf/HD_00000088.pdf", "g.zip/pdf/hd_00000089.PDF"]);
        Assert.Equal(["g.zip/pdf/HD_00000088.pdf"], by["g.zip/xml/HD_00000088.xml"]);
        Assert.Equal(["g.zip/pdf/hd_00000089.PDF"], by["g.zip/xml/HD_00000089.xml"]);
        Assert.Empty(un);
    }

    [Fact]
    public void Pairs_by_invoice_number_in_pdf_name_and_disambiguates_by_series_or_tax_code()
    {
        var xmls = new[]
        {
            X("a.xml", "88", "C26TAA", "0101234567"),
            X("b.xml", "88", "C26TBB", "0309999999"),
            X("c.xml", "120", "C26TCC", "0300000001"),
        };
        var (by, un) = InvoiceBundle.Pair(xmls, ["Invoice_0000120.pdf", "1C26TBB-88.pdf", "0101234567_88.pdf", "Ban the hien 88.pdf"]);
        Assert.Equal(["Invoice_0000120.pdf"], by["c.xml"]);
        Assert.Equal(["1C26TBB-88.pdf"], by["b.xml"]);
        Assert.Equal(["0101234567_88.pdf"], by["a.xml"]);
        Assert.Equal(["Ban the hien 88.pdf"], un);   // hai hoá đơn số 88, tên không đủ phân biệt → người dùng chọn
    }

    [Fact]
    public void Single_invoice_folder_takes_its_other_pdfs()
    {
        var xmls = new[] { X("g.zip/NCC A/hd.xml", "5"), X("g.zip/NCC B/hd.xml", "2"), X("g.zip/NCC B/hd2.xml", "3") };
        var (by, un) = InvoiceBundle.Pair(xmls, ["g.zip/NCC A/Bien ban giao hang.pdf", "g.zip/NCC A/bang ke 2.pdf", "g.zip/NCC B/phieu.pdf", "g.zip/khac.pdf"]);
        // "bang ke 2" nằm trong thư mục chỉ có một hoá đơn → thuộc hoá đơn ấy, không nhảy sang hoá đơn số 2 ở thư mục khác.
        Assert.Equal(["g.zip/NCC A/Bien ban giao hang.pdf", "g.zip/NCC A/bang ke 2.pdf"], by["g.zip/NCC A/hd.xml"]);
        Assert.Equal(["g.zip/NCC B/phieu.pdf", "g.zip/khac.pdf"], un);
    }

    [Fact]
    public void Loose_upload_of_one_xml_takes_all_pdfs()
    {
        var (by, un) = InvoiceBundle.Pair([X("hd.xml", "7")], ["ban in.pdf", "phieu nhap.pdf"]);
        Assert.Equal(2, by["hd.xml"].Count);
        Assert.Empty(un);
    }

    // ------------------------------------------------------------------ ghép theo chữ trong PDF

    private const string Shown = """
        HÓA ĐƠN GIÁ TRỊ GIA TĂNG (VAT INVOICE)
        Ký hiệu (Serial): 1C26TAA Số (No.): 00000088
        Ngày 05 tháng 03 năm 2026
        Đơn vị bán hàng: CÔNG TY A  Mã số thuế: 0101234567
        Đơn vị mua hàng: CÔNG TY B  Mã số thuế: 0109999999
        1 Hàng hoá 5 cái 120.000 600.000
        """;

    [Fact]
    public void ByContent_needs_tax_code_series_and_number()
    {
        var a = X("a.xml", "88", "C26TAA", "0101234567");
        Assert.Equal([a], InvoiceBundle.ByContent(Shown, [a]));
        Assert.Empty(InvoiceBundle.ByContent(Shown, [X("b.xml", "88", "C26TBB", "0101234567")]));   // ký hiệu khác
        Assert.Empty(InvoiceBundle.ByContent(Shown, [X("c.xml", "88", "C26TAA", "0300000001")]));   // người bán khác
        Assert.Empty(InvoiceBundle.ByContent(Shown, [X("d.xml", "89", "C26TAA", "0101234567")]));   // số khác
        // Số ngắn chỉ ở dạng số lượng / đơn giá ("5 cái") không tính là số hoá đơn.
        Assert.Empty(InvoiceBundle.ByContent(Shown, [X("e.xml", "5", "C26TAA", "0101234567")]));
        Assert.Empty(InvoiceBundle.ByContent(Shown, [new BundleXml("f.xml", null, "88", "0101234567")]));   // XML thiếu ký hiệu
        Assert.Empty(InvoiceBundle.ByContent(null, [a]));
    }

    [Fact]
    public void ByContent_reads_short_numbers_after_the_label_and_boxed_tax_codes()
    {
        const string text = "Ký hiệu: C26TAB  Số: 7  Ngày 01/03/2026  MST người bán: 0 3 0 0 0 0 0 0 0 1 - 0 0 1  Số lượng 12";
        var x = X("x.xml", "7", "C26TAB", "0300000001-001");
        Assert.Equal([x], InvoiceBundle.ByContent(text, [x]));
        Assert.Empty(InvoiceBundle.ByContent(text, [X("y.xml", "12", "C26TAB", "0300000001-001")]));
        Assert.Single(InvoiceBundle.ByContent("Invoice No.: 7 Serial C26TAB Tax code 0300000001 001", [x]));
    }

    [Fact]
    public void Pair_reads_pdf_text_only_for_files_names_cannot_place()
    {
        var xmls = new[] { X("g.zip/hd/a.xml", "88", "C26TAA", "0101234567"), X("g.zip/hd/b.xml", "120", "C26TCC", "0300000001") };
        var read = new List<string>();
        string? TextOf(string path)
        {
            read.Add(path);
            return path.EndsWith("scan1.pdf") ? Shown : path.EndsWith("scan2.pdf") ? "ảnh quét không có chữ" : null;
        }
        var p = InvoiceBundle.Pair(xmls, ["g.zip/pdf/scan1.pdf", "g.zip/pdf/scan2.pdf", "g.zip/pdf/HD_120.pdf"], TextOf);
        Assert.Equal(["g.zip/pdf/scan1.pdf"], p.ByXml["g.zip/hd/a.xml"]);
        Assert.Equal(["g.zip/pdf/HD_120.pdf"], p.ByXml["g.zip/hd/b.xml"]);
        Assert.Equal(["g.zip/pdf/scan2.pdf"], p.Unmatched);
        Assert.Equal(["g.zip/pdf/scan1.pdf"], p.ByContent);
        Assert.DoesNotContain("g.zip/pdf/HD_120.pdf", read);   // ghép được theo tên thì không đọc PDF
    }

    [Fact]
    public void PdfText_reads_rendered_vietnamese_text_and_ignores_garbage()
    {
        var doc = Pdf.NewDocument("hd");
        var sec = Pdf.AddPage(doc, false);
        sec.AddParagraph("HÓA ĐƠN GIÁ TRỊ GIA TĂNG");
        sec.AddParagraph("Ký hiệu (Serial): 1C26TAA Số (No.): 00000088");
        sec.AddParagraph("Mã số thuế: 0101234567");
        var text = PdfText.Read(Pdf.Render(doc));
        Assert.NotNull(text);
        Assert.Contains("1C26TAA", text);
        Assert.Contains("00000088", text);
        Assert.Equal([X("a.xml", "88", "C26TAA", "0101234567")], InvoiceBundle.ByContent(text, [X("a.xml", "88", "C26TAA", "0101234567")]));
        Assert.Null(PdfText.Read("%PDF-1.4 hỏng"u8.ToArray()));
        Assert.Null(PdfText.Read([]));
    }
}
