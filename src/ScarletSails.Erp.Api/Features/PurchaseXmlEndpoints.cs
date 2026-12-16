using System.Data;
using System.Text;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="LotNo">Số lô của hàng theo dõi lô / hạn dùng (trống: hàng theo dõi lô tự sinh số lô).</param>
/// <param name="ExpiryDate">Hạn dùng của lô — bắt buộc với mặt hàng theo dõi hạn dùng.</param>
/// <param name="Serials">Serial nhập của dòng (mặt hàng theo dõi serial) — ghi sổ cần đủ bằng số lượng.</param>
/// <param name="UnitFactor">1 đơn vị trên hoá đơn bằng bao nhiêu đơn vị kho của mặt hàng, người dùng khai khi danh mục chưa có — lưu vào đơn vị quy đổi.</param>
public sealed record PurchaseXmlLineMap(int Stt, int? ItemId, string? NewType, string? ExpenseAccount, string? LotNo = null, DateTime? ExpiryDate = null,
    List<string>? Serials = null, int? BinId = null, long? OrderLineId = null, decimal? UnitFactor = null);
/// <param name="AttachmentTokens">Tệp giữ tạm từ /purchase-xml/parse-batch (XML gốc, PDF) — đính kèm vào hoá đơn mua trong cùng giao dịch.</param>
/// <param name="ParkedId">Lập từ hoá đơn chờ mã hàng: đọc lại XML đã lưu, lập xong thì bỏ khỏi danh sách chờ.</param>
public sealed record PurchaseXmlCreateInput(string Xml, int? WarehouseId, string? HeaderAccount, bool Post, string? Description, List<PurchaseXmlLineMap>? Lines,
    List<Guid>? AttachmentTokens = null, long? ParkedId = null);

/// <summary>
/// Nhập hoá đơn mua vào từ tệp XML hoá đơn điện tử: đọc thử (nhà cung cấp theo MST, ghép mặt hàng — theo lần ghép trước, mã hàng, tên hàng — báo trùng),
/// lập hoá đơn mua (MH) — tạo nhà cung cấp mới khi cần, ghi nhớ cách ghép cho lần sau. Dòng chưa có mã hàng thì không lập (trừ khi người dùng chọn tạo mặt hàng
/// theo hoá đơn): hoá đơn lưu ở danh sách chờ — PurchaseXmlParkedEndpoints.
/// Gói hoá đơn (ZIP, nhiều XML + PDF): giải nén, ghép PDF với XML, giữ tạm các tệp; lập hoá đơn thì XML gốc + PDF thành tệp đính kèm chứng từ.
/// </summary>
public static class PurchaseXmlEndpoints
{
    /// <summary>Tổng dung lượng giữ tạm tối đa của một đơn vị (chặn tải gói liên tục không lập chứng từ).</summary>
    public const long StagingMaxBytes = 1024L * 1024 * 1024;
    /// <summary>Đọc chữ tối đa bấy nhiêu PDF mỗi lần tải gói, trong tổng thời gian bấy nhiêu (còn lại để người dùng tự chọn hoá đơn).</summary>
    public const int PdfTextMax = 200;
    public static readonly TimeSpan PdfTextBudget = TimeSpan.FromSeconds(20);
    /// <summary>PDF ảnh quét (không có lớp chữ): nhận dạng chữ (OCR) tối đa bấy nhiêu tệp mỗi lần tải gói, trong tổng thời gian bấy nhiêu.</summary>
    public const int OcrMax = 20;
    public static readonly TimeSpan OcrBudget = TimeSpan.FromSeconds(90);

    private sealed record StagedRow(Guid Token, string FileName, string ContentType, int SizeBytes, string Sha256);

    private static async Task<string> ReadXml(IFormFile file)
    {
        if (file.Length > InvoiceBundle.MaxXmlBytes) throw new ErpException("Tệp XML quá lớn (tối đa 5 MB).");
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        return DecodeXml(ms.ToArray());
    }

    // XML hoá đơn luôn UTF-8; bỏ BOM nếu có.
    private static string DecodeXml(byte[] bytes) => new UTF8Encoding(false).GetString(bytes).TrimStart('﻿');

    /// <summary>Kết quả đọc thử một hoá đơn (nhà cung cấp, trùng, ghép mặt hàng). Danh mục hàng / MST đơn vị đọc một lần cho cả gói.</summary>
    internal sealed class ParseLookup(IDbConnection conn, int companyId, IDbTransaction? tx = null)
    {
        private bool loaded;
        private string? companyTax;
        private InvoiceItemMatch match = new([]);
        private readonly Dictionary<string, Dictionary<string, int>> mapsBySeller = [];

        private async Task LoadAsync()
        {
            if (loaded) return;
            companyTax = await conn.ExecuteScalarAsync<string?>("select nullif(trim(tax_code), '') from companies where id = @companyId", new { companyId }, tx);
            match = new((await conn.QueryAsync<(int Id, string Code, string Name, string Type)>(
                "select id, code, name, item_type from items where company_id = @companyId and is_active order by id", new { companyId }, tx))
                .Select(x => new InvoiceItemMatch.Item(x.Id, x.Code, x.Name, x.Type)));
            loaded = true;
        }

        /// <summary>Mã hàng của một dòng hoá đơn: mã chọn riêng → bảng ghép mã của người bán → mã hàng → tên hàng.</summary>
        public async Task<InvoiceItemMatch.Hit> ResolveAsync(string? sellerTax, int? chosen, string? code, string? name)
        {
            await LoadAsync();
            var seller = sellerTax?.Trim() ?? "";
            if (!mapsBySeller.TryGetValue(seller, out var maps))
                mapsBySeller[seller] = maps = seller == "" ? [] : (await conn.QueryAsync<(string Key, int ItemId)>(
                    "select line_key, item_id from purchase_xml_maps where company_id = @companyId and seller_tax_code = @seller", new { companyId, seller }, tx))
                    .ToDictionary(x => x.Key, x => x.ItemId);
            return match.Resolve(chosen, code, name, maps);
        }

        /// <summary>Mặt hàng gần giống để gợi ý (đọc từ ảnh có thể sai vài ký tự).</summary>
        public async Task<List<InvoiceItemMatch.Item>> SuggestAsync(string? code, string? name)
        {
            await LoadAsync();
            return match.Suggest(code, name);
        }

        /// <param name="chosen">Ghép dòng đã lưu của hoá đơn chờ mã hàng.</param>
        public async Task<object> ShapeAsync(string xml, EInvoiceReader.Invoice inv, IReadOnlyDictionary<int, PurchaseXmlLineMap>? chosen = null, bool checkParked = true)
        {
            await LoadAsync();
            var partner = inv.SellerTaxCode is null ? null : await conn.QuerySingleOrDefaultAsync<(int Id, string Code, string Name)?>(
                "select id, code, name from partners where company_id = @companyId and nullif(trim(tax_code), '') = @mst order by is_supplier desc, id limit 1",
                new { companyId, mst = inv.SellerTaxCode }, tx);
            var dup = await DuplicateAsync(conn, companyId, inv, tx);
            var parked = checkParked ? await PurchaseXmlParkedEndpoints.FindAsync(conn, companyId, inv, tx) : null;
            var hits = new Dictionary<int, InvoiceItemMatch.Hit>();
            foreach (var l in inv.Lines) hits[l.Stt] = await ResolveAsync(inv.SellerTaxCode, chosen?.GetValueOrDefault(l.Stt)?.ItemId, l.Code, l.Name);
            var warnings = new List<string>(inv.Warnings);
            if (companyTax is not null && inv.BuyerTaxCode is not null && inv.BuyerTaxCode != companyTax)
                warnings.Insert(0, $"Mã số thuế người mua trên hoá đơn ({inv.BuyerTaxCode}) khác mã số thuế đơn vị ({companyTax}) — hoá đơn không phải của đơn vị?");
            if (dup is { } dd) warnings.Insert(0, $"Hoá đơn này đã nhập: chứng từ {dd.No}.");
            else if (parked is not null) warnings.Insert(0, "Hoá đơn này đang ở danh sách Chờ mã hàng.");
            return new
            {
                xml,
                invoice = new
                {
                    template_code = inv.TemplateCode, series = inv.Series, number = inv.Number, date = inv.Date, currency = inv.Currency, exchange_rate = inv.ExchangeRate,
                    payment_method = inv.PaymentMethod, seller_name = inv.SellerName, seller_tax_code = inv.SellerTaxCode, seller_address = inv.SellerAddress,
                    buyer_name = inv.BuyerName, buyer_tax_code = inv.BuyerTaxCode, total_net = inv.TotalNet, total_vat = inv.TotalVat, total_payment = inv.TotalPayment,
                    authority_code = inv.AuthorityCode,
                },
                partner = partner is { } p ? new { id = p.Id, code = p.Code, name = p.Name } : null,
                duplicate = dup is { } d2 ? new { voucher_id = d2.Id, voucher_no = d2.No } : null,
                parked_id = parked,
                lines = inv.Lines.Select(l =>
                {
                    var (hit, by) = hits[l.Stt];
                    return new
                    {
                        stt = l.Stt, code = l.Code, name = l.Name, unit = l.Unit, quantity = l.Quantity, unit_price = l.UnitPrice, discount = l.Discount, amount = l.Amount,
                        vat_rate = l.VatRate, rate_label = l.RateLabel, item_id = hit?.Id, item_code = hit?.Code, item_name = hit?.Name,
                        matched_by = by, cleared = chosen?.GetValueOrDefault(l.Stt)?.ItemId == 0,
                        suggest_type = hit?.ItemType == "service" || (hit is null && EInvoiceReader.LooksLikeService(l)) ? "service" : "goods",
                    };
                }).ToList(),
                warnings,
            };
        }
    }

    internal static async Task<(long Id, string No)?> DuplicateAsync(IDbConnection conn, int companyId, EInvoiceReader.Invoice inv, IDbTransaction? tx = null)
    {
        if (string.IsNullOrEmpty(inv.Number)) return null;
        var r = await conn.QuerySingleOrDefaultAsync<(long Id, string No)>("""
            select v.id, v.voucher_no from vouchers v left join partners p on p.id = v.partner_id
            where v.company_id = @companyId and v.voucher_type = 'MH' and ltrim(coalesce(v.invoice_no, ''), '0') = ltrim(@no, '0')
              and upper(trim(coalesce(v.invoice_series, ''))) = upper(trim(coalesce(@series, ''))) and nullif(trim(p.tax_code), '') = @mst
            limit 1
            """, new { companyId, no = inv.Number, series = inv.Series ?? "", mst = inv.SellerTaxCode }, tx);
        return r.Id == 0 ? null : r;
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/purchase-xml").RequireAuthorization().CompanyScope();
        PurchaseXmlParkedEndpoints.Map(g);

        g.MapPost("/parse", async (HttpContext ctx, Db db, IFormFile file) =>
        {
            var companyId = ctx.CompanyId();
            var xml = await ReadXml(file);
            var inv = EInvoiceReader.Parse(xml);
            await using var conn = await db.OpenAsync();
            return Results.Ok(await new ParseLookup(conn, companyId).ShapeAsync(xml, inv));
        }).RequirePerm(Perm.VoucherEdit).DisableAntiforgery().RecordImport("purchase-xml", ImportShape.XmlSingle, fixedApply: false, alwaysStorePreview: true);

        // Gói lớn hơn một lần gửi (084): web chia tệp nén thành phần ≤ 8 MB, gửi lần lượt cùng mã lần tải; parse-batch nhận mã đó (trường "upload").
        g.MapPost("/upload-part", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            var form = await ctx.Request.ReadFormAsync();
            var file = form.Files.Count == 1 ? form.Files[0] : throw new ErpException("Gửi đúng một phần tệp mỗi lần.");
            if (!Guid.TryParse(form["upload"], out var upload) || !int.TryParse(form["part"], out var part) || !int.TryParse(form["total"], out var total))
                throw new ErpException("Thiếu mã lần tải / số thứ tự phần.");
            var name = AttachmentRules.SafeName(form["name"].ToString() is { Length: > 0 } n ? n : file.FileName);
            if (InvoiceBundle.PartProblem(name, part, total, file.Length) is string why) throw new ErpException($"{name}: {why}.");
            using var ms = new MemoryStream((int)file.Length);
            await file.CopyToAsync(ms);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("delete from upload_parts where created_at < now() - interval '1 day'", transaction: tx);
            // Cùng mã lần tải chỉ của đúng người dùng / đơn vị / tệp này.
            var other = await conn.ExecuteScalarAsync<bool>("""
                select exists(select 1 from upload_parts where upload_id = @upload
                              and (company_id <> @companyId or user_id <> @userId or total <> @total or file_name <> @name))
                """, new { upload, companyId, userId, total, name }, tx);
            if (other) throw new ErpException("Mã lần tải không khớp — chọn lại tệp.");
            var pending = await conn.ExecuteScalarAsync<long>(
                "select coalesce(sum(length(data)), 0) from upload_parts where company_id = @companyId and upload_id <> @upload", new { companyId, upload }, tx);
            if (pending + file.Length > InvoiceBundle.MaxPendingPartBytes)
                throw new ErpException("Đang có nhiều gói lớn gửi dở của đơn vị — đợi đọc xong (hoặc sau 1 ngày phần bỏ dở tự xoá) rồi thử lại.");
            await conn.ExecuteAsync("""
                insert into upload_parts(upload_id, part, company_id, user_id, total, file_name, data) values (@upload, @part, @companyId, @userId, @total, @name, @data)
                on conflict (upload_id, part) do update set data = excluded.data, created_at = now()
                """, new { upload, part, companyId, userId, total, name, data = ms.ToArray() }, tx);
            var received = await conn.ExecuteScalarAsync<int>("select count(*)::int from upload_parts where upload_id = @upload", new { upload }, tx);
            await tx.CommitAsync();
            return Results.Ok(new { upload, received, total });
        }).RequirePerm(Perm.VoucherEdit).DisableAntiforgery();

        // Gói hoá đơn: ZIP (kể cả ZIP lồng, thư mục) / nhiều XML + PDF. Trả về từng hoá đơn đọc được kèm các tệp đã ghép (XML gốc đứng đầu),
        // PDF chưa ghép được, XML không đọc được, tệp bỏ qua. Tệp XML / PDF giữ tạm (token) chờ lập hoá đơn.
        // Gói lớn đã gửi từng phần: trường "upload" (mã lần tải) — ghép đủ phần, đọc như tệp gửi thẳng, xoá các phần.
        g.MapPost("/parse-batch", async (HttpContext ctx, Db db, OcrService ocr) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            var form = await ctx.Request.ReadFormAsync();
            var files = form.Files;
            var uploads = form["upload"].Select(x => Guid.TryParse(x, out var u) ? u : throw new ErpException("Mã lần tải không hợp lệ.")).Distinct().ToList();
            if (files.Count == 0 && uploads.Count == 0) throw new ErpException("Chưa chọn tệp.");
            var skipped = new List<BundleSkip>();
            var inputs = new List<(string Name, byte[] Content)>();
            if (uploads.Count > 0)
            {
                await using var pc = await db.OpenAsync();
                foreach (var upload in uploads)
                {
                    var parts = (await pc.QueryAsync<(int Part, int Total, string Name, byte[] Data)>("""
                        select part, total, file_name, data from upload_parts
                        where upload_id = @upload and company_id = @companyId and user_id = @userId order by part
                        """, new { upload, companyId, userId })).ToList();
                    var name = parts.Count > 0 ? parts[0].Name : "gói gửi từng phần";
                    if (InvoiceBundle.AssembleProblem(parts.Select(p => (p.Part, p.Total, p.Name, (long)p.Data.Length)).ToList()) is string why)
                        skipped.Add(new(name, why));
                    else
                    {
                        var whole = new byte[parts.Sum(p => p.Data.Length)];
                        var at = 0;
                        foreach (var p in parts) { p.Data.CopyTo(whole, at); at += p.Data.Length; }
                        inputs.Add((name, whole));
                    }
                    await pc.ExecuteAsync("delete from upload_parts where upload_id = @upload and company_id = @companyId and user_id = @userId",
                        new { upload, companyId, userId });
                }
            }
            foreach (var f in files)
            {
                var name = AttachmentRules.SafeName(f.FileName);
                var ext = InvoiceBundle.ExtOf(name);
                if (InvoiceBundle.CapOf(ext) == 0) { skipped.Add(new(name, "chỉ nhận tệp ZIP, RAR, 7z, XML, PDF")); continue; }
                if (f.Length > InvoiceBundle.CapOf(ext)) { skipped.Add(new(name, InvoiceBundle.TooLarge(ext))); continue; }
                using var ms = new MemoryStream((int)f.Length);
                await f.CopyToAsync(ms);
                inputs.Add((name, ms.ToArray()));
            }
            ImportCapture.SetFiles(ctx, inputs);   // 194: kể cả gói gửi từng phần đã ghép
            var (bundle, skipped2) = InvoiceBundle.Expand(inputs);
            skipped.AddRange(skipped2);

            var xmls = new List<(BundleFile File, string Xml, EInvoiceReader.Invoice Inv, AttachmentKind? Kind, string Sha)>();
            var pdfs = new List<(BundleFile File, AttachmentKind Kind, string Sha)>();
            var failed = new List<object>();
            var seen = new Dictionary<string, string>();
            foreach (var f in bundle)
            {
                var sha = AttachmentRules.Sha256(f.Content);
                if (seen.TryGetValue(sha, out var first)) { skipped.Add(new(f.Path, $"trùng nội dung với {first}")); continue; }
                seen[sha] = f.Path;
                if (f.Extension == "xml")
                {
                    string xml;
                    EInvoiceReader.Invoice inv;
                    try
                    {
                        xml = DecodeXml(f.Content);
                        inv = EInvoiceReader.Parse(xml);
                    }
                    catch (ErpException ex)
                    {
                        failed.Add(new { file = f.Path, message = ex.Message });
                        continue;
                    }
                    AttachmentKind? kind;
                    try { kind = AttachmentRules.Detect(f.Name, f.Content); }
                    catch (ErpException) { kind = null; }   // đọc được hoá đơn nhưng không giữ làm tệp đính kèm
                    xmls.Add((f, xml, inv, kind, sha));
                }
                else
                {
                    try { pdfs.Add((f, AttachmentRules.Detect(f.Name, f.Content), sha)); }
                    catch (ErpException ex) { skipped.Add(new(f.Path, ex.Message)); }
                }
            }
            // Ghép theo chữ trong PDF chỉ khi tên / thư mục không đủ: đọc tối đa PdfTextMax tệp, dừng khi quá PdfTextBudget (gói lớn không treo yêu cầu).
            var pdfContent = pdfs.Where(p => p.Kind.ContentType == "application/pdf").ToDictionary(p => p.File.Path, p => p.File.Content);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var read = 0;
            var ocrRead = 0;
            var ocrWatch = new System.Diagnostics.Stopwatch();
            var byOcr = new HashSet<string>();
            string? TextOf(string path)
            {
                if (!pdfContent.TryGetValue(path, out var bytes) || read >= PdfTextMax || watch.Elapsed > PdfTextBudget + OcrBudget) return null;
                read++;
                if (PdfText.Read(bytes) is string text) return text;
                // Không có lớp chữ (ảnh quét): nhận dạng chữ bằng Tesseract nếu máy chủ có.
                if (!ocr.Available || ocrRead >= OcrMax || ocrWatch.Elapsed > OcrBudget) return null;
                ocrRead++;
                ocrWatch.Start();
                var o = ocr.ReadPdf(bytes);
                ocrWatch.Stop();
                if (o is not null) byOcr.Add(path);
                return o;
            }
            var pairing = InvoiceBundle.Pair(
                xmls.Select(x => new BundleXml(x.File.Path, x.Inv.Series, x.Inv.Number, x.Inv.SellerTaxCode)).ToList(), pdfs.Select(p => p.File.Path).ToList(), TextOf);
            var (byXml, unmatched) = pairing;

            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("delete from attachment_staging where created_at < now() - interval '1 day' and parked_id is null", transaction: tx);
            var adding = xmls.Where(x => x.Kind is not null).Sum(x => (long)x.File.Content.Length) + pdfs.Sum(p => (long)p.File.Content.Length);
            var held = await conn.ExecuteScalarAsync<long>("select coalesce(sum(size_bytes), 0) from attachment_staging where company_id = @companyId and parked_id is null", new { companyId }, tx);
            if (held + adding > StagingMaxBytes)
                throw new ErpException($"Đang giữ tạm {held / 1024 / 1024} MB tệp hoá đơn chưa lập chứng từ (tối đa {StagingMaxBytes / 1024 / 1024} MB) — lập các hoá đơn đang chờ hoặc đợi sau 1 ngày tệp cũ tự xoá.");

            // Hạn mức dung lượng tệp của đơn vị: tệp giữ tạm giữ chỗ trong hạn mức; tệp không còn chỗ thì không giữ (hoá đơn vẫn đọc / lập được, không đính kèm).
            var quota = await AttachmentEndpoints.QuotaAsync(conn, tx, companyId);
            var room = AttachmentRules.Room(quota.Used, quota.QuotaMb);

            async Task<object?> Stage(BundleFile f, AttachmentKind kind, string sha)
            {
                if (room is long left)
                {
                    if (f.Content.Length > left)
                    {
                        skipped.Add(new(f.Path, $"vượt hạn mức dung lượng tệp của đơn vị ({quota.QuotaMb:N0} MB, kể cả tệp đang giữ tạm) — không giữ để đính kèm, hoá đơn vẫn lập được"));
                        return null;
                    }
                    room = left - f.Content.Length;
                }
                var token = Guid.NewGuid();
                await conn.ExecuteAsync("""
                    insert into attachment_staging(token, company_id, user_id, file_name, content_type, size_bytes, sha256, content)
                    values (@token, @companyId, @userId, @name, @type, @size, @sha, @content)
                    """, new { token, companyId, userId, name = f.Name, type = kind.ContentType, size = f.Content.Length, sha, content = f.Content }, tx);
                return new { token, name = f.Name, path = f.Path, size = f.Content.Length, content_type = kind.ContentType, preview = kind.Preview,
                    by_content = pairing.ByContent.Contains(f.Path), by_ocr = pairing.ByContent.Contains(f.Path) && byOcr.Contains(f.Path) };
            }

            var pdfByPath = pdfs.ToDictionary(p => p.File.Path);
            var lookup = new ParseLookup(conn, companyId, tx);
            var invoices = new List<object>();
            foreach (var x in xmls)
            {
                var attachments = new List<object>();
                if (x.Kind is { } k && await Stage(x.File, k, x.Sha) is { } sx) attachments.Add(sx);
                foreach (var path in byXml[x.File.Path])
                {
                    var p = pdfByPath[path];
                    if (await Stage(p.File, p.Kind, p.Sha) is { } sp) attachments.Add(sp);
                }
                invoices.Add(new { file = x.File.Path, attachments, data = await lookup.ShapeAsync(x.Xml, x.Inv) });
            }
            var loose = new List<object>();
            foreach (var path in unmatched)
            {
                var p = pdfByPath[path];
                if (await Stage(p.File, p.Kind, p.Sha) is { } sl) loose.Add(sl);
            }
            await tx.CommitAsync();
            return Results.Ok(new { invoices, unmatched = loose, failed, skipped = skipped.Select(s => new { path = s.Path, reason = s.Reason }) });
        }).RequirePerm(Perm.VoucherEdit).DisableAntiforgery().RecordImport("purchase-xml", ImportShape.XmlBatch, fixedApply: false, alwaysStorePreview: true);

        // Xem tệp đang giữ tạm (trước khi lập chứng từ) — chỉ người tải lên; tệp của hoá đơn chờ mã hàng thì mọi người lập được chứng từ.
        g.MapGet("/staged/{token:guid}", async (HttpContext ctx, Db db, Guid token) =>
        {
            await using var conn = await db.OpenAsync();
            var f = await conn.QuerySingleOrDefaultAsync<(string Name, string Type, byte[] Content)?>("""
                select file_name, content_type, content from attachment_staging where token = @token and company_id = @companyId and (user_id = @userId or parked_id is not null)
                """, new { token, companyId = ctx.CompanyId(), userId = ctx.UserId() })
                ?? throw new ErpException("Tệp giữ tạm đã hết hạn (quá 1 ngày) hoặc đã đính kèm vào chứng từ.", 404);
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.File(f.Content, f.Type, f.Name);
        }).RequirePerm(Perm.VoucherEdit);

        g.MapPost("/create", async (HttpContext ctx, Db db, TradeService trade, AttachmentStore store, ILoggerFactory logs, PurchaseXmlCreateInput i) =>
        {
            var companyId = ctx.CompanyId();
            var userId = ctx.UserId();
            if (i.Post && !ctx.User.HasPerm(Perm.VoucherPost)) throw new ErpException("Bạn không có quyền ghi sổ chứng từ.", 403);
            var (r, saved) = await CreateAsync(db, trade, store, logs.CreateLogger("Approval"), companyId, userId, i);
            return Results.Ok(new
            {
                voucher_id = r.VoucherId, voucher_no = r.VoucherNo, partner_id = r.PartnerId, partner_created = r.PartnerCreated, items_created = r.ItemsCreated,
                attachments_added = r.Attached, warnings = r.Warnings,
                approval = saved.RequestId is null ? null : new { request_id = saved.RequestId, status = saved.Status, posted = saved.Posted, message = saved.Message },
            });
        }).RequirePerm(Perm.VoucherEdit).RecordImport("purchase-xml", ImportShape.XmlCreate);
    }

    internal sealed record CreateResult(Created Voucher, ApprovalEndpoints.AutoSubmitResult Saved);

    /// <summary>Lập hoá đơn mua từ XML (màn nhập XML và agent hạch toán dùng chung). Người gọi đã kiểm quyền ghi sổ.</summary>
    internal static async Task<CreateResult> CreateAsync(Db db, TradeService trade, AttachmentStore store, ILogger log, int companyId, int userId, PurchaseXmlCreateInput i)
    {
        if (i.ParkedId is long parkedId)
        {
            await using var pc = await db.OpenAsync();
            i = i with { Xml = (await PurchaseXmlParkedEndpoints.LoadAsync(pc, companyId, parkedId)).Xml };
        }
        var inv = EInvoiceReader.Parse(i.Xml ?? "");
        var header = (i.HeaderAccount ?? "331").Trim();
        if (header is not ("331" or "1111")) throw new ErpException("Thanh toán: công nợ (331) hoặc tiền mặt (1111).");
        var maps = (i.Lines ?? []).ToDictionary(x => x.Stt);
        // Dòng chưa có mã hàng thì không lập chứng từ — không tự tạo mặt hàng khi người dùng chưa chọn.
        var missing = inv.Lines.Where(l => maps.GetValueOrDefault(l.Stt) is not { } m || (m.ItemId is null or <= 0 && m.NewType is not ("goods" or "service"))).ToList();
        if (missing.Count > 0)
            throw new ErpException($"Hoá đơn còn {missing.Count} dòng chưa có mã hàng: " + string.Join("; ", missing.Take(5).Select(l => $"dòng {l.Stt} ({l.Name})"))
                + (missing.Count > 5 ? "…" : "") + ". Thêm mã vào danh mục hoặc chọn mã có sẵn rồi lập lại.");
        Created? done = null;
        // Ghi sổ ngay mà hoá đơn cần duyệt: quy trình bật tự gửi duyệt thì lưu nháp + gửi duyệt như màn hoá đơn mua; không bật thì báo lỗi, không lập gì.
        var saved = await ApprovalEndpoints.SaveWithAutoSubmitAsync(db, companyId, userId, i.Post, async post => (done = await SaveAsync(post)).VoucherId,
            id => trade.SetPostedAsync(companyId, userId, id, true), log);
        var r = done!;
        if (saved.RequestId is not null) r.Warnings.Insert(0, saved.Message!);
        return new(r, saved);

        async Task<Created> SaveAsync(bool post)
        {
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select pg_advisory_xact_lock(hashtext('purchase-xml:' || @companyId))", new { companyId }, tx);
            if (await DuplicateAsync(conn, companyId, inv, tx) is { } dup) throw new ErpException($"Hoá đơn này đã nhập: chứng từ {dup.No}.", 409);
            if (i.ParkedId is long pid) await PurchaseXmlParkedEndpoints.LoadAsync(conn, companyId, pid, tx);   // người khác vừa lập / xoá
            else if (await PurchaseXmlParkedEndpoints.FindAsync(conn, companyId, inv, tx) is not null)
                throw new ErpException("Hoá đơn này đang ở danh sách Chờ mã hàng — lập từ danh sách đó.", 409);
            if (i.WarehouseId is int wid && !await conn.ExecuteScalarAsync<bool>("select exists(select 1 from warehouses where id = @wid and company_id = @companyId)",
                    new { wid, companyId }, tx))
                throw new ErpException("Kho không thuộc đơn vị.");

            // Nhà cung cấp: theo MST; chưa có thì tạo mới (mã = MST).
            var partnerCreated = false;
            int? partnerId = inv.SellerTaxCode is null ? null : await conn.ExecuteScalarAsync<int?>(
                "select id from partners where company_id = @companyId and nullif(trim(tax_code), '') = @mst order by is_supplier desc, id limit 1",
                new { companyId, mst = inv.SellerTaxCode }, tx);
            if (partnerId is null)
            {
                var code = inv.SellerTaxCode ?? $"NCC{DateTime.Now:yyMMddHHmmss}";
                if (await conn.ExecuteScalarAsync<bool>("select exists(select 1 from partners where company_id = @companyId and code = @code)", new { companyId, code }, tx))
                    code = $"{code}-{DateTime.Now:HHmmss}";
                partnerId = await conn.ExecuteScalarAsync<int>("""
                    insert into partners(company_id, code, name, tax_code, address, is_supplier) values (@companyId, @code, @name, @mst, @addr, true) returning id
                    """, new { companyId, code = code.Length > 30 ? code[..30] : code, name = inv.SellerName.Length > 250 ? inv.SellerName[..250] : inv.SellerName,
                        mst = inv.SellerTaxCode, addr = inv.SellerAddress }, tx);
                partnerCreated = true;
            }
            else
                await conn.ExecuteAsync("update partners set is_supplier = true where id = @partnerId and not is_supplier", new { partnerId }, tx);

            var lines = new List<TradeLineInput>();
            var itemsCreated = 0;
            var unitNotes = new List<string>();
            var created = new Dictionary<string, int>();   // hai dòng cùng mã + tên hàng trên hoá đơn: tạo một mặt hàng
            foreach (var l in inv.Lines)
            {
                maps.TryGetValue(l.Stt, out var m);
                int itemId;
                string? lineAccount = null;
                bool service;
                if (m?.ItemId is int id and > 0)
                {
                    var t = await conn.QuerySingleOrDefaultAsync<string?>("select item_type from items where id = @id and company_id = @companyId", new { id, companyId }, tx)
                        ?? throw new ErpException($"Dòng {l.Stt}: mặt hàng không thuộc đơn vị.");
                    itemId = id;
                    service = t == "service";
                    if (service && !string.IsNullOrWhiteSpace(m.ExpenseAccount)) lineAccount = m.ExpenseAccount.Trim();
                }
                else
                {
                    service = m!.NewType == "service";
                    var expense = service ? (string.IsNullOrWhiteSpace(m.ExpenseAccount) ? "6427" : m.ExpenseAccount.Trim()) : null;
                    var code = string.IsNullOrWhiteSpace(l.Code) ? null : l.Code.Trim();
                    var same = $"{code}|{InvoiceItemMatch.Key(l.Name)}|{service}|{expense}";
                    if (!created.TryGetValue(same, out itemId))
                    {
                        if (code is null || code.Length > 40 || await conn.ExecuteScalarAsync<bool>("select exists(select 1 from items where company_id = @companyId and code = @code)",
                                new { companyId, code }, tx))
                            code = await TradeEndpoints.NextItemCodeAsync(conn, tx, companyId, "X");
                        created[same] = itemId = await conn.ExecuteScalarAsync<int>("""
                            insert into items(company_id, code, name, unit, item_type, expense_account, vat_rate, purchase_price)
                            values (@companyId, @code, @name, @unit, @type, @expense, @vat, @price) returning id
                            """, new { companyId, code, name = l.Name.Length > 300 ? l.Name[..300] : l.Name, unit = string.IsNullOrWhiteSpace(l.Unit) ? "Cái" : l.Unit,
                                type = service ? "service" : "goods", expense, vat = l.VatRate,
                                price = decimal.Round(l.UnitPrice * (inv.Currency == "VND" ? 1 : inv.ExchangeRate), 2) }, tx);
                        itemsCreated++;
                    }
                }
                var uom = service || m?.ItemId is null or <= 0 ? null : await UnitAsync(conn, tx, companyId, userId, l.Stt, l.Unit, l.Quantity, itemId, m.UnitFactor, post, unitNotes);
                // Dòng khớp đơn mua có ghi kho nhận: nhập về kho đó.
                var whLine = service ? null : (m?.OrderLineId is long olId ? await conn.ExecuteScalarAsync<int?>("select ol.warehouse_id from order_lines ol join orders o on o.id = ol.order_id where ol.id = @olId and o.company_id = @companyId", new { olId, companyId }, tx) : null) ?? i.WarehouseId;
                if (!service && whLine is null) throw new ErpException($"Dòng {l.Stt} ({l.Name}) là hàng hoá — chọn kho nhập.");
                if (!service) await BinEndpoints.EnsureFileLineBinAsync(conn, tx, companyId, $"Dòng {l.Stt} ({l.Name})", whLine!.Value, m?.BinId);
                lines.Add(new TradeLineInput(itemId, whLine, null, l.Name, l.Quantity, InvoicePostRules.BookPrice(l), null, l.Discount == 0 ? null : l.Discount,
                    l.VatRate, lineAccount, null, m?.OrderLineId, LotNo: service ? null : m?.LotNo, ExpiryDate: service ? null : m?.ExpiryDate, Serials: service ? null : m?.Serials,
                    BinId: service ? null : m?.BinId, Uom: uom));
                if (inv.SellerTaxCode is not null)
                    await PurchaseXmlParkedEndpoints.RememberAsync(conn, tx, companyId, inv.SellerTaxCode.Trim(), l.Name, itemId);
            }
            var date = inv.Date ?? DateTime.Today;
            var desc = string.IsNullOrWhiteSpace(i.Description) ? $"Mua hàng theo hoá đơn {inv.Series}-{inv.Number} của {inv.SellerName}" : i.Description.Trim();
            if (desc.Length > 500) desc = desc[..500];
            var vid = await trade.SaveCheckedInTxAsync(conn, tx, companyId, userId, null, new TradeInput("MH", null, date, date, partnerId, null, null, null, desc, header,
                inv.Series, inv.Number, inv.Date, null, null, 0, post, lines, inv.Currency, inv.ExchangeRate), enforceBins: true);
            var v = await conn.QuerySingleAsync<(string No, decimal Net, decimal Vat)>("""
                select v.voucher_no, coalesce(sum(t.amount - t.discount_amount), 0), coalesce(sum(t.vat_amount), 0)
                from vouchers v left join trade_lines t on t.voucher_id = v.id where v.id = @vid group by v.voucher_no
                """, new { vid }, tx);
            var warnings = new List<string>(inv.Warnings.Concat(unitNotes));
            if (Math.Abs(v.Net - inv.TotalNet) > lines.Count) warnings.Add($"Tiền hàng trên chứng từ {DebtSettlementEndpoints.Vnd(v.Net)} lệch hoá đơn {DebtSettlementEndpoints.Vnd(inv.TotalNet)} — kiểm tra đơn giá.");
            if (Math.Abs(v.Vat - inv.TotalVat) > lines.Count) warnings.Add($"Thuế GTGT trên chứng từ {DebtSettlementEndpoints.Vnd(v.Vat)} lệch hoá đơn {DebtSettlementEndpoints.Vnd(inv.TotalVat)} (làm tròn của người bán) — sửa dòng thuế nếu cần.");
            await Audit.WriteAsync(conn, tx, companyId, userId, "create", "purchase-xml", vid, $"HĐ {inv.Series}-{inv.Number} MST {inv.SellerTaxCode}");
            // Hộp hoá đơn đầu vào (119): lưu hoá đơn đã nhập để đối chiếu (đã có thì thôi).
            if (!string.IsNullOrWhiteSpace(inv.SellerTaxCode) && !string.IsNullOrWhiteSpace(inv.Number))
                await InputInvoiceEndpoints.InsertAsync(conn, tx, companyId, userId, inv, i.Xml!, null, "xml-import");
            // Hoá đơn chờ: không gửi danh sách tệp thì đính kèm mọi tệp đã lưu cùng hoá đơn.
            var tokens = i.AttachmentTokens ?? (i.ParkedId is null ? null : (await conn.QueryAsync<Guid>(
                "select token from attachment_staging where parked_id = @ParkedId and company_id = @companyId order by (content_type like '%xml%') desc, file_name",
                new { i.ParkedId, companyId }, tx)).ToList());
            var attached = await AttachStagedAsync(conn, tx, store, companyId, userId, vid, v.No, tokens, warnings, i.ParkedId);
            if (i.ParkedId is long from) await conn.ExecuteAsync("delete from purchase_xml_parked where id = @from and company_id = @companyId", new { from, companyId }, tx);
            await tx.CommitAsync();
            return new Created(vid, v.No, partnerId, partnerCreated, itemsCreated, attached, warnings);
        }
    }

    /// <summary>Đơn vị quy đổi để ghi lên dòng chứng từ; null = đơn vị kho. Chưa khai hệ số: nhận số người dùng khai (lưu vào danh mục); không có thì nháp kèm cảnh báo, ghi sổ thì báo lỗi.</summary>
    internal static async Task<string?> UnitAsync(IDbConnection conn, IDbTransaction tx, int companyId, int userId, int stt, string? lineUnit, decimal quantity, int itemId, decimal? given, bool post, List<string> notes)
    {
        var baseUnit = await conn.ExecuteScalarAsync<string?>("select unit from items where id = @itemId", new { itemId }, tx);
        var units = (await conn.QueryAsync<(string Unit, decimal Factor)>("select unit, factor from item_units where item_id = @itemId", new { itemId }, tx)).ToDictionary(x => x.Unit, x => x.Factor);
        var (unit, factor) = InvoicePostRules.UnitOf(lineUnit, baseUnit, units);
        if (unit is null || factor is not null) return unit;
        if (given is decimal f)
        {
            if (f <= 0 || decimal.Round(f, 6) != f || unit.Length > 30) throw new ErpException($"Dòng {stt}: hệ số quy đổi {unit} phải lớn hơn 0, tối đa 6 số lẻ.");
            await conn.ExecuteAsync("insert into item_units(company_id, item_id, unit, factor) values (@companyId, @itemId, @unit, @f) on conflict (item_id, unit) do nothing", new { companyId, itemId, unit, f }, tx);
            await Audit.WriteAsync(conn, tx, companyId, userId, "update", "item_units", itemId, $"{unit}={f} (theo hoá đơn)");
            return unit;
        }
        var text = InvoicePostRules.UnitText(stt, unit, baseUnit);
        if (post) throw new ErpException($"{text} Khai hệ số ở dòng đó hoặc ở danh mục mặt hàng, mục Đơn vị quy đổi (cùng một đơn vị thì khai 1), rồi ghi sổ.");
        notes.Add($"{text} Chứng từ đang ghi {quantity:0.###} {baseUnit}: sửa số lượng hoặc khai hệ số trước khi ghi sổ.");
        return null;
    }

    internal sealed record Created(long VoucherId, string VoucherNo, int? PartnerId, bool PartnerCreated, int ItemsCreated, int Attached, List<string> Warnings);

    /// <summary>
    /// Chuyển tệp giữ tạm (của chính người dùng, cùng đơn vị) thành tệp đính kèm chứng từ, theo thứ tự token; bỏ tệp trùng nội dung, tối đa số tệp mỗi chứng từ.
    /// Token hết hạn / đã dùng, vượt hạn mức dung lượng tệp của đơn vị: cảnh báo, không chặn việc lập hoá đơn.
    /// </summary>
    private static async Task<int> AttachStagedAsync(IDbConnection conn, IDbTransaction tx, AttachmentStore store, int companyId, int userId, long voucherId, string voucherNo,
        List<Guid>? tokens, List<string> warnings, long? parkedId = null)
    {
        if (tokens is not { Count: > 0 }) return 0;
        var ids = tokens.Distinct().ToArray();
        var rows = (await conn.QueryAsync<StagedRow>("""
            select token as "Token", file_name as "FileName", content_type as "ContentType", size_bytes as "SizeBytes", sha256 as "Sha256"
            from attachment_staging where token = any(@ids) and company_id = @companyId and (user_id = @userId or parked_id = @parkedId) for update
            """, new { ids, companyId, userId, parkedId }, tx)).ToDictionary(r => r.Token);
        var shas = new HashSet<string>();
        var names = new List<string>();
        int missing = 0, over = 0, overQuota = 0;
        var quota = await AttachmentEndpoints.QuotaAsync(conn, tx, companyId);
        // Tệp đang chuyển nằm trong phần giữ tạm đã tính vào hạn mức — chuyển sang tệp đính kèm thì không tính hai lần.
        var used = quota.Used - rows.Values.Sum(r => (long)r.SizeBytes);
        foreach (var t in ids)
        {
            if (!rows.TryGetValue(t, out var r)) { missing++; continue; }
            if (!shas.Add(r.Sha256)) continue;
            if (names.Count >= AttachmentRules.MaxPerVoucher) { over++; continue; }
            if (AttachmentRules.QuotaError(used, r.SizeBytes, quota.QuotaMb) is not null) { overQuota++; continue; }
            used += r.SizeBytes;
            var aid = await conn.ExecuteScalarAsync<long>("""
                insert into attachments(company_id, voucher_id, file_name, content_type, size_bytes, sha256, uploaded_by)
                values (@companyId, @voucherId, @name, @type, @size, @sha, @userId) returning id
                """, new { companyId, voucherId, name = r.FileName, type = r.ContentType, size = r.SizeBytes, sha = r.Sha256, userId }, tx);
            if (store.External)
                await store.SaveAsync(conn, tx, companyId, aid, r.Sha256,
                    await conn.QuerySingleAsync<byte[]>("select content from attachment_staging where token = @t", new { t }, tx));
            else
                await conn.ExecuteAsync("insert into attachment_data(attachment_id, content) select @aid, content from attachment_staging where token = @t",
                    new { aid, t }, tx);
            names.Add(r.FileName);
        }
        await conn.ExecuteAsync("delete from attachment_staging where token = any(@ids) and company_id = @companyId and (user_id = @userId or parked_id = @parkedId)",
            new { ids, companyId, userId, parkedId }, tx);
        if (missing > 0)
            warnings.Add($"{missing} tệp đính kèm không còn trong vùng giữ tạm (quá 1 ngày hoặc đã dùng) — mở chứng từ để đính kèm lại.");
        if (over > 0)
            warnings.Add($"Mỗi chứng từ đính kèm tối đa {AttachmentRules.MaxPerVoucher} tệp — {over} tệp còn lại chưa đính kèm.");
        if (overQuota > 0)
            warnings.Add($"{overQuota} tệp chưa đính kèm vì vượt hạn mức dung lượng tệp của đơn vị ({quota.QuotaMb:N0} MB) — xoá bớt tệp cũ hoặc nhờ quản trị tăng hạn mức.");
        if (names.Count > 0)
            await Audit.WriteAsync(conn, tx, companyId, userId, "attach", "voucher", voucherId,
                $"MH {voucherNo}: {names.Count} tệp từ gói hoá đơn — {string.Join(", ", names)}");
        return names.Count;
    }
}
