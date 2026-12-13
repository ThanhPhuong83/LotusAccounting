using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Bộ nối hoá đơn điện tử Viettel (170): dữ liệu gửi, đọc kết quả, đăng nhập / đăng nhập lại, mất kết nối, huỷ, tải XML.</summary>
public class EInvoiceViettelTests
{
    private static readonly DateTimeOffset At = new(2026, 3, 15, 9, 30, 15, TimeSpan.FromHours(7));

    private static EInvoiceDoc Doc(string serial = "C26TAA", EInvoiceRelation? rel = null, params EInvoiceLine[] lines) => new(
        "1", serial, null, new DateTime(2026, 3, 15), "VND", 1, "TM/CK",
        new EInvoiceParty("Công ty A", "0100109106", "Hà Nội", "(024) 123-456", "a@a.vn", null),
        new EInvoiceParty("Công ty B", "0312345678", "TP HCM", "+84 90 1234", "b@b.vn", "Anh C"),
        lines.Length > 0 ? lines :
        [
            new(1, "BAN01", "Bàn làm việc", "Cái", 2, 3_000_000, 6_000_000, 10, 600_000, 10, 540_000),
            new(2, "SACH", "Sách", "Cuốn", 1, 100_000, 100_000, 0, 0, null, 0),
            new(3, "CK", "Chiết khấu thương mại", null, 1, 200_000, 200_000, 0, 0, 10, 20_000, 3),
        ], "Theo chứng từ HD001", rel);

    private static EInvoiceConnection Conn(string? secret = "pw", int timeout = 90) =>
        new("test", "https://api.test.local/services/einvoiceapplication/api/", "0100109106-509", secret, null, timeout, "VT_PW");

    private static EInvoiceIssueRequest Req(EInvoiceDoc? d = null, EInvoiceRef? related = null, string? ag = null, DateTime? agDate = null) =>
        new(d ?? Doc(), "<x/>", 1, Conn(), "11111111-2222-3333-4444-555555555555", "1/001", null, At, related, ag, agDate);

    [Fact]
    public void Payload_maps_general_buyer_seller_items_and_tax_breakdown()
    {
        var p = ViettelSInvoiceProvider.BuildPayload(Req());
        var g = p["generalInvoiceInfo"]!;
        Assert.Equal("11111111-2222-3333-4444-555555555555", (string?)g["transactionUuid"]);
        Assert.Equal("1", (string?)g["invoiceType"]);
        Assert.Equal("1/001", (string?)g["templateCode"]);
        Assert.Equal("C26TAA", (string?)g["invoiceSeries"]);
        Assert.Equal(At.ToUnixTimeSeconds() * 1000, (long)g["invoiceIssuedDate"]!);
        Assert.Equal("1", (string?)g["adjustmentType"]);
        Assert.Null(g["exchangeRate"]);
        Assert.Equal("Theo chứng từ HD001", (string?)g["invoiceNote"]);
        Assert.Equal("Công ty B", (string?)p["buyerInfo"]!["buyerLegalName"]);
        Assert.Equal("Anh C", (string?)p["buyerInfo"]!["buyerName"]);
        Assert.Equal("0084901234", (string?)p["buyerInfo"]!["buyerPhoneNumber"]);
        Assert.Equal("024123456", (string?)p["sellerInfo"]!["sellerPhoneNumber"]);
        Assert.Equal("0100109106", (string?)p["sellerInfo"]!["sellerTaxCode"]);
        Assert.Equal("TM/CK", (string?)p["payments"]![0]!["paymentMethodName"]);

        var items = p["itemInfo"]!.AsArray();
        Assert.Equal(3, items.Count);
        Assert.Equal(1, (int)items[0]!["selection"]!);
        Assert.Equal(6_000_000m, (decimal)items[0]!["itemTotalAmountWithoutTax"]!);
        Assert.Equal(5_400_000m, (decimal)items[0]!["itemTotalAmountAfterDiscount"]!);
        Assert.Equal(5_940_000m, (decimal)items[0]!["itemTotalAmountWithTax"]!);
        Assert.Equal(10m, (decimal)items[0]!["discount"]!);
        Assert.Equal(-2m, (decimal)items[1]!["taxPercentage"]!);           // không chịu thuế
        Assert.Equal(3, (int)items[2]!["selection"]!);                     // chiết khấu thương mại
        Assert.False((bool)items[2]!["isIncreaseItem"]!);

        var taxes = p["taxBreakdowns"]!.AsArray();
        Assert.Equal(2, taxes.Count);
        var t10 = taxes.Single(t => (decimal)t!["taxPercentage"]! == 10)!;
        Assert.Equal(5_200_000m, (decimal)t10["taxableAmount"]!);         // 5.400.000 - 200.000 chiết khấu
        Assert.Equal(520_000m, (decimal)t10["taxAmount"]!);
        Assert.True((bool)t10["taxableAmountPos"]!);
    }

    [Fact]
    public void Payload_requires_provider_template_and_foreign_currency_sends_rate()
    {
        var e = Assert.Throws<ErpException>(() => ViettelSInvoiceProvider.BuildPayload(Req() with { ProviderTemplate = null }));
        Assert.Contains("mã mẫu", e.Message);
        var p = ViettelSInvoiceProvider.BuildPayload(Req(Doc() with { Currency = "USD", ExchangeRate = 25_412.456m }));
        Assert.Equal(25_412.46m, (decimal)p["generalInvoiceInfo"]!["exchangeRate"]!);
        Assert.Equal("USD", (string?)p["generalInvoiceInfo"]!["currencyCode"]);
    }

    [Fact]
    public void Replacement_and_decrease_adjustment_reference_original_by_provider_number()
    {
        var orig = new EInvoiceRef("tx1", "u1", "1", "C26TAA", 5, "C26TAA5", "1/001", new DateTimeOffset(2026, 3, 1, 8, 0, 0, TimeSpan.FromHours(7)));
        var rel = new EInvoiceRelation("replace", "1", "C26TAA", 5, new DateTime(2026, 3, 1));
        // Thiếu văn bản thoả thuận → báo lỗi.
        Assert.Throws<ErpException>(() => ViettelSInvoiceProvider.BuildPayload(Req(Doc(rel: rel), orig)));
        // Hoá đơn gốc không phát hành qua nhà cung cấp → báo lỗi.
        Assert.Throws<ErpException>(() => ViettelSInvoiceProvider.BuildPayload(Req(Doc(rel: rel), orig with { ProviderInvoiceNo = null }, "BB 01", new DateTime(2026, 3, 14))));

        var p = ViettelSInvoiceProvider.BuildPayload(Req(Doc(rel: rel), orig, "Biên bản thoả thuận 01/BB", new DateTime(2026, 3, 14)));
        var g = p["generalInvoiceInfo"]!;
        Assert.Equal("3", (string?)g["adjustmentType"]);
        Assert.Null(g["adjustmentInvoiceType"]);
        Assert.Equal("C26TAA5", (string?)g["originalInvoiceId"]);
        Assert.Equal("1/001", (string?)g["originalTemplateCode"]);
        Assert.Equal(orig.IssuedAt!.Value.ToUnixTimeSeconds() * 1000, (long)g["originalInvoiceIssueDate"]!);
        Assert.Equal("Biên bản thoả thuận 01/BB", (string?)g["additionalReferenceDesc"]);
        Assert.Equal(new DateTimeOffset(2026, 3, 14, 0, 0, 0, TimeSpan.FromHours(7)).ToUnixTimeSeconds() * 1000, (long)g["additionalReferenceDate"]!);

        var adj = new EInvoiceRelation("adjust", "1", "C26TAA", 5, new DateTime(2026, 3, 1));
        var down = Doc(rel: adj, lines: [new EInvoiceLine(1, "BAN01", "Bàn làm việc", "Cái", -1, 3_000_000, -3_000_000, 0, 0, 10, -300_000)]);
        var q = ViettelSInvoiceProvider.BuildPayload(Req(down, orig, "BB 02", new DateTime(2026, 3, 14)));
        Assert.Equal("5", (string?)q["generalInvoiceInfo"]!["adjustmentType"]);
        Assert.Equal("1", (string?)q["generalInvoiceInfo"]!["adjustmentInvoiceType"]);
        var it = q["itemInfo"]![0]!;
        Assert.False((bool)it["isIncreaseItem"]!);
        Assert.Equal(-3_000_000m, (decimal)it["unitPrice"]!);
        Assert.Equal(1m, (decimal)it["quantity"]!);
        Assert.Equal(300_000m, (decimal)it["adjustmentTaxAmount"]!);
        Assert.False((bool)q["taxBreakdowns"]![0]!["taxAmountPos"]!);
    }

    [Theory]
    [InlineData("C26TAA123", "C26TAA", 123)]
    [InlineData("c26taa00000045", "C26TAA", 45)]
    [InlineData("K26TBB7", "K26TBB", 7)]
    [InlineData("", "C26TAA", null)]
    public void Provider_number_parsed(string s, string serial, int? n) => Assert.Equal(n, ViettelSInvoiceProvider.ParseNo(s, serial));

    [Fact]
    public void Error_detection_reads_error_code_or_login_error()
    {
        Assert.Null(ViettelSInvoiceProvider.ErrorOf(JsonNode.Parse("""{"errorCode":null,"description":null,"result":{}}""")));
        Assert.Null(ViettelSInvoiceProvider.ErrorOf(JsonNode.Parse("""{"errorCode":200}""")));
        Assert.Contains("Ký hiệu không tồn tại", ViettelSInvoiceProvider.ErrorOf(JsonNode.Parse("""{"errorCode":"INVOICE_SERIES_NOT_FOUND","description":"Ký hiệu không tồn tại"}"""))!);
        Assert.Equal("Sai mật khẩu", ViettelSInvoiceProvider.ErrorOf(JsonNode.Parse("""{"code":401,"data":"Sai mật khẩu"}""")));
    }

    /// <summary>Máy chủ giả: ghi lại các lần gọi, trả lời theo hàm xử lý.</summary>
    private sealed class Fake(Func<HttpRequestMessage, string, HttpResponseMessage> reply) : HttpMessageHandler
    {
        public List<(string Method, string Url, string? Cookie, string Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Calls.Add((request.Method.Method, request.RequestUri!.AbsoluteUri, request.Headers.TryGetValues("Cookie", out var c) ? c.First() : null, body));
            return reply(request, body);
        }
    }

    private static HttpResponseMessage Json(string s, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = new StringContent(s, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task Issue_logs_in_sends_cookie_and_reads_result()
    {
        var logins = 0;
        var fake = new Fake((r, b) => r.RequestUri!.AbsolutePath switch
        {
            "/auth/login" => Json($$"""{"access_token":"tok{{++logins}}","expires_in":300}"""),
            _ => Json("""{"errorCode":null,"description":null,"result":{"supplierTaxCode":"0100109106","invoiceNo":"C26TAA12","transactionID":"T9","reservationCode":"RS1","codeOfTax":"M1-26-ABCDE"}}"""),
        });
        // Tài khoản riêng của kiểm thử (bộ nhớ đệm token dùng chung theo máy chủ + tài khoản).
        var conn = Conn() with { Username = "issue-" + Guid.NewGuid() };
        var p = new ViettelSInvoiceProvider(fake);
        var r = await p.IssueAsync(Req() with { Connection = conn }, default);
        Assert.Equal("accepted", r.Status);
        Assert.Equal(12, r.InvoiceNo);
        Assert.Equal("C26TAA12", r.ProviderInvoiceNo);
        Assert.Equal("RS1", r.LookupCode);
        Assert.Equal("M1-26-ABCDE", r.TaxAuthCode);
        Assert.Equal(new DateTime(2026, 3, 15), r.IssueDate);
        Assert.Equal(2, fake.Calls.Count);
        Assert.Equal("https://api.test.local/auth/login", fake.Calls[0].Url);
        Assert.Contains("\"password\":\"pw\"", fake.Calls[0].Body);
        Assert.Equal("https://api.test.local/services/einvoiceapplication/api/InvoiceAPI/InvoiceWS/createInvoice/0100109106", fake.Calls[1].Url);
        Assert.Equal("access_token=tok1", fake.Calls[1].Cookie);
        // Lần sau dùng lại token còn hạn.
        await p.IssueAsync(Req() with { Connection = conn }, default);
        Assert.Equal(1, logins);
    }

    [Fact]
    public async Task Unauthorized_relogs_once_and_rejection_is_business_error()
    {
        var creates = 0;
        var fake = new Fake((r, b) => r.RequestUri!.AbsolutePath switch
        {
            "/auth/login" => Json("""{"access_token":"t","expires_in":300}"""),
            _ when ++creates == 1 => Json("{}", HttpStatusCode.Unauthorized),
            _ => Json("""{"errorCode":"TEMPLATE_NOT_FOUND","description":"Mẫu hoá đơn không tồn tại","result":null}"""),
        });
        var conn = Conn() with { Username = "rel-" + Guid.NewGuid() };
        var e = await Assert.ThrowsAsync<ErpException>(() => new ViettelSInvoiceProvider(fake).IssueAsync(Req() with { Connection = conn }, default));
        Assert.IsNotType<EInvoiceUncertainException>(e);
        Assert.Contains("Mẫu hoá đơn không tồn tại", e.Message);
        Assert.Equal(2, fake.Calls.Count(c => c.Url.EndsWith("/auth/login")));
    }

    [Fact]
    public async Task Timeout_or_server_error_on_issue_is_uncertain()
    {
        var conn = Conn(timeout: 10) with { Username = "to-" + Guid.NewGuid() };
        var slow = new Fake((r, b) => r.RequestUri!.AbsolutePath == "/auth/login" ? Json("""{"access_token":"t","expires_in":300}""")
            : throw new HttpRequestException("Connection reset"));
        await Assert.ThrowsAsync<EInvoiceUncertainException>(() => new ViettelSInvoiceProvider(slow).IssueAsync(Req() with { Connection = conn }, default));
        var e500 = new Fake((r, b) => r.RequestUri!.AbsolutePath == "/auth/login" ? Json("""{"access_token":"t","expires_in":300}""")
            : Json("""{"error":"Internal Server Error"}""", HttpStatusCode.InternalServerError));
        await Assert.ThrowsAsync<EInvoiceUncertainException>(() => new ViettelSInvoiceProvider(e500).IssueAsync(Req() with { Connection = conn with { Username = "x-" + Guid.NewGuid() } }, default));
    }

    [Fact]
    public async Task Missing_password_and_bad_login_are_explained()
    {
        var fake = new Fake((r, b) => Json("""{"code":401,"data":"Tài khoản hoặc mật khẩu không đúng"}""", HttpStatusCode.Unauthorized));
        var e = await Assert.ThrowsAsync<ErpException>(() => new ViettelSInvoiceProvider(fake).TestAsync(Conn(secret: null), default));
        Assert.Contains("VT_PW", e.Message);
        e = await Assert.ThrowsAsync<ErpException>(() => new ViettelSInvoiceProvider(fake).TestAsync(Conn() with { Username = "bad-" + Guid.NewGuid() }, default));
        Assert.Contains("Tài khoản hoặc mật khẩu không đúng", e.Message);
    }

    [Fact]
    public async Task Find_cancel_and_signed_xml()
    {
        byte[] zip;
        using (var ms = new MemoryStream())
        {
            using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
            {
                using var w = new StreamWriter(z.CreateEntry("C26TAA12.xml").Open(), new UTF8Encoding(false));
                w.Write("<HDon><MCCQT>M1</MCCQT></HDon>");
            }
            zip = ms.ToArray();
        }
        var fake = new Fake((r, b) => r.RequestUri!.AbsolutePath switch
        {
            "/auth/login" => Json("""{"access_token":"t","expires_in":300}"""),
            var x when x.EndsWith("searchInvoiceByTransactionUuid") => Json("""{"errorCode":null,"result":[{"invoiceNo":"C26TAA12","reservationCode":"RS1","codeOfTax":null}]}"""),
            var x when x.EndsWith("cancelTransactionInvoice") => Json("""{"errorCode":null,"description":null}"""),
            _ => Json($$"""{"fileName":"C26TAA12.zip","fileToBytes":"{{Convert.ToBase64String(zip)}}"}"""),
        });
        var conn = Conn() with { Username = "f-" + Guid.NewGuid() };
        var p = new ViettelSInvoiceProvider(fake);
        var inv = new EInvoiceRef(null, "uuid-1", "1", "C26TAA", null, "C26TAA12", "1/001", At, "0100109106");
        var found = await p.FindAsync(inv, conn, default);
        Assert.Equal(12, found!.InvoiceNo);
        Assert.Equal("issued", found.Status);
        Assert.Contains("transactionUuid=uuid-1", fake.Calls.Last().Url);

        await Assert.ThrowsAsync<ErpException>(() => p.CancelAsync(new(inv, "Sai giá", null, null), conn, default));
        await p.CancelAsync(new(inv, "Sai giá bán", "Biên bản huỷ 03", new DateTime(2026, 3, 16)), conn, default);
        var cancel = fake.Calls.Last().Url;
        Assert.Contains("cancelTransactionInvoice?", cancel);
        Assert.Contains("invoiceNo=C26TAA12", cancel);
        Assert.Contains($"strIssueDate={At.ToUnixTimeSeconds() * 1000}", cancel);
        Assert.Contains("reasonDelete=Sai%20gi%C3%A1%20b%C3%A1n", cancel);

        Assert.Equal("<HDon><MCCQT>M1</MCCQT></HDon>", await p.GetSignedXmlAsync(inv, conn, default));
        Assert.Contains("\"fileType\":\"ZIP\"", fake.Calls.Last().Body);
    }

    [Fact]
    public async Task Pdf_and_payment_status()
    {
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.4 test");
        var fake = new Fake((r, b) => r.RequestUri!.AbsolutePath switch
        {
            "/auth/login" => Json("""{"access_token":"t","expires_in":300}"""),
            var x when x.EndsWith("getInvoiceRepresentationFile") && b.Contains("\"PDF\"") => Json($$"""{"fileName":"C26TAA12.pdf","fileToBytes":"{{Convert.ToBase64String(pdf)}}"}"""),
            var x when x.EndsWith("getInvoiceRepresentationFile") => Json($$"""{"fileToBytes":"{{Convert.ToBase64String(Encoding.UTF8.GetBytes("<html>lỗi</html>"))}}"}"""),
            var x when x.EndsWith("updatePaymentStatus") || x.EndsWith("cancelPaymentStatus") => Json("""{"errorCode":null,"description":null,"result":true}"""),
            _ => Json("{}", HttpStatusCode.NotFound),
        });
        var conn = Conn() with { Username = "p-" + Guid.NewGuid() };
        var p = new ViettelSInvoiceProvider(fake);
        var inv = new EInvoiceRef(null, "uuid-1", "1", "C26TAA", 12, "C26TAA12", "1/001", At, "0100109106");
        Assert.Equal(pdf, await p.GetPdfAsync(inv, conn, default));
        Assert.Contains("\"fileType\":\"PDF\"", fake.Calls.Last().Body);
        Assert.Contains("\"templateCode\":\"1/001\"", fake.Calls.Last().Body);
        // Trả nội dung không phải PDF → không nhận.
        var notPdf = new Fake((r, b) => r.RequestUri!.AbsolutePath == "/auth/login" ? Json("""{"access_token":"t","expires_in":300}""")
            : Json($$"""{"fileToBytes":"{{Convert.ToBase64String(Encoding.UTF8.GetBytes("<html>lỗi</html>"))}}"}"""));
        Assert.Null(await new ViettelSInvoiceProvider(notPdf).GetPdfAsync(inv, conn with { Username = "np-" + Guid.NewGuid() }, default));

        Assert.True(((IEInvoiceProvider)p).SupportsPaymentStatus);
        await p.SetPaymentStatusAsync(inv, true, conn, default);
        var paid = fake.Calls.Last().Url;
        Assert.Contains("InvoiceWS/updatePaymentStatus?", paid);
        Assert.Contains("supplierTaxCode=0100109106", paid);
        Assert.Contains("invoiceNo=C26TAA12", paid);
        Assert.Contains($"strIssueDate={At.ToUnixTimeSeconds() * 1000}", paid);
        Assert.Contains("templateCode=1%2F001", paid);
        await p.SetPaymentStatusAsync(inv, false, conn, default);
        var unpaid = fake.Calls.Last().Url;
        Assert.Contains("InvoiceWS/cancelPaymentStatus?", unpaid);
        Assert.DoesNotContain("templateCode", unpaid);
        // Lỗi nghiệp vụ của nhà cung cấp → báo lỗi, không im lặng.
        var reject = new Fake((r, b) => r.RequestUri!.AbsolutePath == "/auth/login" ? Json("""{"access_token":"t","expires_in":300}""")
            : Json("""{"errorCode":"INVOICE_NOT_FOUND","description":"Không tìm thấy hoá đơn"}"""));
        var e = await Assert.ThrowsAsync<ErpException>(() => new ViettelSInvoiceProvider(reject).SetPaymentStatusAsync(inv, true, conn with { Username = "rj-" + Guid.NewGuid() }, default));
        Assert.Contains("Không tìm thấy hoá đơn", e.Message);
    }
}
