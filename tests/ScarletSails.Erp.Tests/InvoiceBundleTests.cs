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

    // ------------------------------------------------------------------ RAR / 7z

    /// <summary>
    /// 7z (tạo bằng bsdtar --format 7zip, LZMA2): "NCC A/1C26TAA_88.xml" (&lt;HDon/&gt;), "NCC A/1C26TAA_88.pdf" (%PDF-1.4 x), "__MACOSX/._1C26TAA_88.pdf",
    /// "ghi chu.txt", "con.zip" (ZIP chứa b.xml = &lt;HDon2/&gt;).
    /// </summary>
    private static readonly byte[] SevenZ = Convert.FromBase64String("N3q8ryccAAMHMpZrbAEAAAAAAAAjAAAAAAAAAH4ReDEAEpQEhHCtpMcnhYzQjcaPtb+HSGyATgfIAfrsxrwGNzOx/TV9ZH5YPbcvsbnQpTLSyTlnAxfCefEQPcxs+YtDxrRxs+dm1NqL2hU1UM0Bf8gFMFa9sICjIsihxyJgQ5IfDoLVu19cGawSrcCB2pNe693raZhIfD9laBynwZCnE+N96DUjBnEADs9P//sH2AAAAIEzB64P1TACNRZsKR9IK0EyaMbATNNHFj3JzRu9yyuYUhMmYb7SPE5+Fv0V1XcB6Yc8Pty6tOq2DrBZthyII6YeTvhrqkJ5Lj1gJheLrh7Mwrtg4xsE120QWUvZp3B9ZXnpn6g1YOhNB2FpezvCDXYJwZ1s3VLkvbKb+ibiG6c4r6cTezdsd+TB5FrnGVdjNrVDLzrrCIBzULqC34dTkHQWFJD8jssO0tnZjbaYENUgXOev+0O9pxf8kt/mqNMb4szjoL36TG/ldIzNWYH0yeO/924YHf/+nnwAFwaAkAEJgNwABwsBAAEjAwEBBV0AAIAADIHpCgGZi8FhAAA=");

    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var x in data)
        {
            crc ^= x;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        return ~crc;
    }

    /// <summary>RAR 4 không nén (method store) — dựng tay theo định dạng (khối đánh dấu, đầu lưu trữ, mỗi tệp một khối, khối kết thúc).</summary>
    private static byte[] Rar(params (string Name, byte[] Content)[] entries)
    {
        using var ms = new MemoryStream();
        void Block(byte[] body)   // body = từ HEAD_TYPE đến hết đầu khối; HEAD_CRC = 16 bit thấp CRC32 của body
        {
            ms.Write(BitConverter.GetBytes((ushort)(Crc32(body) & 0xFFFF)));
            ms.Write(body);
        }
        ms.Write([0x52, 0x61, 0x72, 0x21, 0x1A, 0x07, 0x00]);
        Block([0x73, 0x00, 0x00, 13, 0, 0, 0, 0, 0, 0, 0]);
        foreach (var (name, content) in entries)
        {
            var n = Encoding.ASCII.GetBytes(name.Replace('/', '\\'));
            var h = new List<byte> { 0x74 };
            h.AddRange(BitConverter.GetBytes((ushort)0x8000));
            h.AddRange(BitConverter.GetBytes((ushort)(32 + n.Length)));
            h.AddRange(BitConverter.GetBytes((uint)content.Length));     // PACK_SIZE
            h.AddRange(BitConverter.GetBytes((uint)content.Length));     // UNP_SIZE
            h.Add(2);                                                    // HOST_OS = Windows
            h.AddRange(BitConverter.GetBytes(Crc32(content)));
            h.AddRange(BitConverter.GetBytes(0x5C8A0000u));              // FTIME (DOS)
            h.Add(20);                                                   // UNP_VER 2.0
            h.Add(0x30);                                                 // METHOD store
            h.AddRange(BitConverter.GetBytes((ushort)n.Length));
            h.AddRange(BitConverter.GetBytes(0x20u));                    // ATTR
            h.AddRange(n);
            Block([.. h]);
            ms.Write(content);
        }
        ms.Write([0xC4, 0x3D, 0x7B, 0x00, 0x40, 0x07, 0x00]);
        return ms.ToArray();
    }

    [Fact]
    public void Expands_7z_with_folders_nested_zip_and_drops_os_junk()
    {
        var (files, skipped) = InvoiceBundle.Expand("thang 12.7z", SevenZ);
        Assert.Equal(["thang 12.7z/NCC A/1C26TAA_88.pdf", "thang 12.7z/NCC A/1C26TAA_88.xml", "thang 12.7z/con.zip/b.xml"], files.Select(f => f.Path));
        Assert.Equal("<HDon/>", Encoding.UTF8.GetString(files[1].Content));
        Assert.Equal("<HDon2/>", Encoding.UTF8.GetString(files[2].Content));
        Assert.Equal("thang 12.7z/ghi chu.txt", Assert.Single(skipped).Path);
    }

    [Fact]
    public void Expands_rar_and_rar_inside_zip()
    {
        var rar = Rar(("NCC B/hd99.xml", T("<HDon/>")), ("NCC B/hd99.pdf", T("%PDF-1.7")), ("bang ke.xlsx", T("PK")));
        var (files, skipped) = InvoiceBundle.Expand("ncc.rar", rar);
        Assert.Equal(["ncc.rar/NCC B/hd99.xml", "ncc.rar/NCC B/hd99.pdf"], files.Select(f => f.Path));
        Assert.Equal("%PDF-1.7", Encoding.UTF8.GetString(files[1].Content));
        Assert.Equal("ncc.rar/bang ke.xlsx", Assert.Single(skipped).Path);

        var (inZip, _) = InvoiceBundle.Expand("goi.zip", Zip(("ncc.rar", rar), ("ncc.7z", SevenZ)));
        Assert.Contains("goi.zip/ncc.rar/NCC B/hd99.xml", inZip.Select(f => f.Path));
        Assert.Contains("goi.zip/ncc.7z/con.zip/b.xml", inZip.Select(f => f.Path));
    }

    [Fact]
    public void Broken_rar_or_7z_is_skipped_with_reason()
    {
        var (files, skipped) = InvoiceBundle.Expand([("hong.rar", T("Rar!\u001a\u0007\u0000 hong")), ("hong.7z", SevenZ[..40]), ("khong-phai.7z", T("<xml/>"))]);
        Assert.Empty(files);
        Assert.Equal(["hong.rar", "hong.7z", "khong-phai.7z"], skipped.Select(x => x.Path));
        Assert.Contains("RAR", skipped[0].Reason);
        Assert.Contains("7z", skipped[2].Reason);
    }

    [Fact]
    public void Archive_entries_respect_per_file_cap_and_entry_limit()
    {
        var big = new byte[InvoiceBundle.MaxXmlBytes + 1];
        var (files, skipped) = InvoiceBundle.Expand("lon.rar", Rar(("lon.xml", big), ("nho.xml", T("<a/>"))));
        Assert.Equal(["lon.rar/nho.xml"], files.Select(f => f.Path));
        Assert.Contains("lớn hơn", Assert.Single(skipped).Reason);
        var many = Rar([.. Enumerable.Range(0, InvoiceBundle.MaxEntries + 1).Select(i => ($"{i}.xml", T("<a/>")))]);
        Assert.Throws<ErpException>(() => InvoiceBundle.Expand("nhieu.rar", many));
        Assert.Equal(25 * 1024 * 1024, InvoiceBundle.CapOf("rar"));
        Assert.Equal(25 * 1024 * 1024, InvoiceBundle.CapOf("7z"));
    }

    [Fact]
    public void Large_bundle_parts_are_checked_before_and_after_upload()
    {
        const int P = InvoiceBundle.PartBytes;
        Assert.Equal(13, InvoiceBundle.MaxParts);   // 100 MB / 8 MB
        Assert.Null(InvoiceBundle.PartProblem("goi.zip", 0, 5, P));
        Assert.Null(InvoiceBundle.PartProblem("goi.7z", 4, 5, 123));          // phần cuối được nhỏ hơn
        Assert.Contains("tệp nén", InvoiceBundle.PartProblem("hd.xml", 0, 2, P));
        Assert.Contains("100 MB", InvoiceBundle.PartProblem("goi.zip", 0, 14, P));
        Assert.Contains("số thứ tự", InvoiceBundle.PartProblem("goi.zip", 5, 5, P));
        Assert.Contains("8 MB", InvoiceBundle.PartProblem("goi.rar", 4, 5, P + 1));
        Assert.Contains("đủ cỡ", InvoiceBundle.PartProblem("goi.zip", 1, 5, P - 1));

        Assert.Null(InvoiceBundle.AssembleProblem([(0, 3, "a.zip", P), (1, 3, "a.zip", P), (2, 3, "a.zip", 10)]));
        Assert.Contains("không tìm thấy", InvoiceBundle.AssembleProblem([]));
        Assert.Contains("đã nhận 2/3", InvoiceBundle.AssembleProblem([(0, 3, "a.zip", P), (2, 3, "a.zip", 10)]));
        Assert.Contains("không cùng", InvoiceBundle.AssembleProblem([(0, 2, "a.zip", P), (1, 2, "b.zip", 10)]));
        Assert.Contains("không cùng", InvoiceBundle.AssembleProblem([(0, 2, "a.zip", P), (1, 3, "a.zip", 10)]));
        Assert.Contains("100 MB", InvoiceBundle.AssembleProblem(
            Enumerable.Range(0, 13).Select(k => (k, 13, "a.zip", (long)P)).ToList()));   // 13 × 8 = 104 MB
    }
}
