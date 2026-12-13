using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Kết nối hoá đơn điện tử Viettel (SInvoice) — chữ ký số trên máy chủ của nhà cung cấp (HSM): một lần gọi lập + ký + cấp số.
/// Theo "Tài liệu mô tả webservice hóa đơn điện tử" V2.0 (Viettel, 11/2024): RESTful, xác thực Basic hoặc token (POST /auth/login,
/// gửi lại access_token trong Cookie), thời gian dạng mili giây kể từ 1970 (chỉ đến giây), số dạng [0-9.]+, chống lập trùng bằng
/// transactionUuid (chờ tối thiểu 90 giây hoặc tra theo transactionUuid trước khi gửi lại), mã CQT trả ở codeOfTax.
/// Tên trường hoá đơn (generalInvoiceInfo / buyerInfo / sellerInfo / payments / itemInfo / taxBreakdowns) và các hàm createInvoice,
/// searchInvoiceByTransactionUuid, cancelTransactionInvoice, getInvoiceRepresentationFile đối chiếu với mã nguồn mở đang chạy thật.
/// CHƯA kiểm với tài khoản thật — khi có tài khoản thử phải chạy lại kịch bản kiểm tra (xem docs/LAM_TIEP.md).
/// </summary>
public sealed class ViettelSInvoiceProvider(HttpMessageHandler? handler = null) : IEInvoiceProvider
{
    public string Code => "viettel";
    public string Name => "Viettel — SInvoice (ký số HSM của nhà cung cấp)";
    public bool TestOnly => false;
    public bool NeedsProviderTemplate => true;
    public bool NeedsAgreement => true;
    public string? ApiUrlHint => "https://api-vinvoice.viettel.vn/services/einvoiceapplication/api/";

    private static readonly HttpClient Shared = new(new SocketsHttpHandler { UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
        { Timeout = Timeout.InfiniteTimeSpan };
    private readonly HttpClient http = handler is null ? Shared : new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly ConcurrentDictionary<string, (string Token, DateTimeOffset Expiry)> Tokens = new();

    /// <summary>Giờ Việt Nam (UTC+7, không đổi giờ mùa hè) — máy chủ chạy múi giờ nào cũng gửi đúng.</summary>
    public static readonly TimeSpan VnOffset = TimeSpan.FromHours(7);

    // ------------------------------------------------------------ Dữ liệu gửi đi

    /// <summary>Mili giây kể từ 1970, làm tròn xuống giây (hệ thống nhà cung cấp chỉ ghi nhận đến giây).</summary>
    public static long Epoch(DateTimeOffset t) => t.ToUnixTimeSeconds() * 1000;

    /// <summary>Ngày (không giờ) → 00:00:00 giờ Việt Nam.</summary>
    public static long EpochDate(DateTime d) => Epoch(new DateTimeOffset(d.Date, VnOffset));

    private static string Digits(string? phone) => Regex.Replace((phone ?? "").Replace("+", "00"), "[^0-9]+", "");

    /// <summary>Thuế suất gửi nhà cung cấp: % thuế; dòng không thuế GTGT (KCT, hoá đơn bán hàng) = -2.</summary>
    public static decimal TaxPercentage(EInvoiceDoc d, EInvoiceLine l) => d.TemplateCode == "1" && l.VatRate is decimal r ? r : -2;

    public static JsonObject BuildPayload(EInvoiceIssueRequest r)
    {
        var d = r.Doc;
        var md = d.Currency == "VND" ? 0 : 2;
        decimal M(decimal v) => decimal.Round(v, md, MidpointRounding.AwayFromZero);
        var decrease = d.IsAdjustment && d.TotalPayment < 0;
        if (string.IsNullOrWhiteSpace(r.TransactionUuid)) throw new ErpException("Thiếu mã giao dịch.");
        if (string.IsNullOrWhiteSpace(r.ProviderTemplate))
            throw new ErpException($"Ký hiệu {d.TemplateCode}{d.Serial} chưa khai mã mẫu trên hệ thống Viettel (Bán hàng › Mẫu số, ký hiệu hoá đơn).");
        var at = r.IssuedAt ?? throw new ErpException("Thiếu thời điểm lập hoá đơn.");

        var gen = new JsonObject
        {
            ["transactionUuid"] = r.TransactionUuid,
            ["invoiceType"] = string.IsNullOrWhiteSpace(r.ProviderInvoiceType) ? d.TemplateCode : r.ProviderInvoiceType.Trim(),
            ["templateCode"] = r.ProviderTemplate.Trim(),
            ["invoiceSeries"] = d.Serial,
            ["invoiceIssuedDate"] = Epoch(at),
            ["currencyCode"] = d.Currency,
            ["adjustmentType"] = d.Related is null ? "1" : d.Related.Kind == "replace" ? "3" : "5",
            ["paymentStatus"] = r.Paid,
            ["cusGetInvoiceRight"] = true,
            ["validation"] = 1,
        };
        // Ngoại tệ: bắt buộc tỷ giá (tối đa 2 số lẻ), không truyền thì nhà cung cấp lấy 1.
        if (d.Currency != "VND") gen["exchangeRate"] = decimal.Round(d.ExchangeRate, 2, MidpointRounding.AwayFromZero);
        if (!string.IsNullOrWhiteSpace(d.Note)) gen["invoiceNote"] = d.Note.Length > 500 ? d.Note[..500] : d.Note;
        if (d.Related is { } rel)
        {
            var o = r.Related;
            if (o?.ProviderInvoiceNo is null || o.IssuedAt is null || string.IsNullOrWhiteSpace(o.ProviderTemplate))
                throw new ErpException($"Hoá đơn bị {(rel.Kind == "replace" ? "thay thế" : "điều chỉnh")} ({rel.Label}) không phát hành qua kết nối Viettel này — "
                    + "lập hoá đơn thay thế / điều chỉnh trên hệ thống nơi đã phát hành hoá đơn đó.");
            if (string.IsNullOrWhiteSpace(r.AgreementDesc) || r.AgreementDate is null)
                throw new ErpException("Nhập văn bản thoả thuận (tên, ngày) giữa người bán và người mua về việc thay thế / điều chỉnh.");
            if (rel.Kind == "adjust") gen["adjustmentInvoiceType"] = "1";   // 1 = điều chỉnh tiền (2 = điều chỉnh thông tin)
            gen["originalInvoiceId"] = o.ProviderInvoiceNo;
            gen["originalInvoiceIssueDate"] = Epoch(o.IssuedAt.Value);
            gen["originalTemplateCode"] = o.ProviderTemplate;
            gen["additionalReferenceDesc"] = r.AgreementDesc.Trim().Length > 225 ? r.AgreementDesc.Trim()[..225] : r.AgreementDesc.Trim();
            gen["additionalReferenceDate"] = EpochDate(r.AgreementDate.Value);
        }

        var buyer = new JsonObject
        {
            ["buyerName"] = (d.Buyer.Contact ?? d.Buyer.Name).Trim(),
            ["buyerLegalName"] = d.Buyer.Name.Trim(),
            ["buyerTaxCode"] = d.Buyer.TaxCode?.Trim() ?? "",
            ["buyerAddressLine"] = d.Buyer.Address?.Trim() ?? "",
            ["buyerPhoneNumber"] = Digits(d.Buyer.Phone),
            ["buyerEmail"] = d.Buyer.Email?.Trim() ?? "",
            ["buyerNotGetInvoice"] = 0,
        };
        var seller = new JsonObject
        {
            ["sellerLegalName"] = d.Seller.Name.Trim(),
            ["sellerTaxCode"] = (r.Connection.SupplierTaxCode ?? d.Seller.TaxCode)?.Trim(),
            ["sellerAddressLine"] = d.Seller.Address?.Trim() ?? "",
            ["sellerPhoneNumber"] = Digits(d.Seller.Phone),
            ["sellerEmail"] = d.Seller.Email?.Trim() ?? "",
        };

        var items = new JsonArray();
        foreach (var l in d.Lines)
        {
            var name = l.Name.Replace('\n', ' ').Trim();
            var vat = TaxPercentage(d, l);
            var it = new JsonObject
            {
                ["itemCode"] = l.Code ?? "",
                ["itemName"] = name.Length > 500 ? name[..497] + "..." : name,
                ["unitName"] = l.Unit ?? "",
                ["unitPrice"] = decimal.Round(Math.Abs(l.UnitPrice), 6) * (decrease ? -1 : 1),
                ["quantity"] = Math.Abs(l.Quantity),
                ["itemTotalAmountWithoutTax"] = M(Math.Abs(l.Amount)),
                ["taxPercentage"] = vat,
                ["taxAmount"] = M(Math.Abs(l.VatAmount)),
                ["discount"] = l.DiscountRate,
                ["itemTotalAmountAfterDiscount"] = M(Math.Abs(l.Net)),
                ["itemTotalAmountWithTax"] = M(Math.Abs(l.Net + l.VatAmount)),
                ["selection"] = l.Nature == 3 ? 3 : 1,   // 1 = hàng hoá, dịch vụ; 3 = chiết khấu thương mại
            };
            if (l.Nature == 3)
            {
                it["isIncreaseItem"] = false;
                it["unitPrice"] = decimal.Round(Math.Abs(l.UnitPrice), 6);
            }
            if (d.IsAdjustment)
            {
                it["isIncreaseItem"] = !decrease;
                it["adjustmentTaxAmount"] = M(Math.Abs(l.VatAmount));
            }
            items.Add(it);
        }

        var taxes = new JsonArray();
        foreach (var g in d.Lines.GroupBy(l => TaxPercentage(d, l)).OrderBy(g => g.Key))
            taxes.Add(new JsonObject
            {
                ["taxPercentage"] = g.Key,
                ["taxableAmount"] = M(Math.Abs(g.Sum(l => l.SignedNet))),
                ["taxAmount"] = M(Math.Abs(g.Sum(l => l.SignedVat))),
                ["taxableAmountPos"] = !decrease,
                ["taxAmountPos"] = !decrease,
            });

        return new JsonObject
        {
            ["generalInvoiceInfo"] = gen,
            ["buyerInfo"] = buyer,
            ["sellerInfo"] = seller,
            ["payments"] = new JsonArray(new JsonObject { ["paymentMethodName"] = d.PaymentMethod }),
            ["itemInfo"] = items,
            ["taxBreakdowns"] = taxes,
        };
    }

    // ------------------------------------------------------------ Đọc kết quả

    /// <summary>Số hoá đơn nhà cung cấp trả (ký hiệu + số, VD C26TAA123) → số thứ tự.</summary>
    public static int? ParseNo(string? providerNo, string serial)
    {
        if (string.IsNullOrWhiteSpace(providerNo)) return null;
        var s = providerNo.Trim();
        if (s.StartsWith(serial, StringComparison.OrdinalIgnoreCase)) s = s[serial.Length..];
        var m = Regex.Match(s, @"(\d+)$");
        return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<JsonElement>(out var e)
        ? e.ValueKind switch { JsonValueKind.String => e.GetString(), JsonValueKind.Null or JsonValueKind.Undefined => null, _ => e.GetRawText() }
        : n?.ToString();

    public static EInvoiceIssueResult ParseInvoice(JsonNode result, string serial, DateTimeOffset? issuedAt, string? uuid, string message)
    {
        var providerNo = Str(result["invoiceNo"]);
        var no = ParseNo(providerNo, serial) ?? throw new ErpException($"Nhà cung cấp không trả số hoá đơn đọc được (\"{providerNo}\").");
        var cqt = Str(result["codeOfTax"]);
        return new EInvoiceIssueResult(string.IsNullOrWhiteSpace(cqt) ? "issued" : "accepted", no, issuedAt?.ToOffset(VnOffset).Date,
            Str(result["reservationCode"]), string.IsNullOrWhiteSpace(cqt) ? null : cqt, Str(result["transactionID"]) ?? uuid, null, message,
            providerNo, issuedAt);
    }

    /// <summary>Lỗi trong nội dung trả về: errorCode khác rỗng / 200, hoặc code / error (lỗi đăng nhập). null = không lỗi.</summary>
    public static string? ErrorOf(JsonNode? body)
    {
        if (body is not JsonObject o) return null;
        var code = Str(o["errorCode"]);
        if (!string.IsNullOrWhiteSpace(code) && code != "200")
            return $"{Str(o["description"]) ?? "lỗi không mô tả"} (mã {code})";
        var c2 = Str(o["code"]);
        var err = Str(o["error"]);
        if ((!string.IsNullOrWhiteSpace(c2) && c2 is not ("0" or "200" or "false")) || !string.IsNullOrWhiteSpace(err))
            return Str(o["data"]) ?? Str(o["message"]) ?? Str(o["error_description"]) ?? err ?? $"mã {c2}";
        return null;
    }

    // ------------------------------------------------------------ Gọi API

    private static Uri Base(EInvoiceConnection c)
    {
        if (string.IsNullOrWhiteSpace(c.ApiUrl) || !Uri.TryCreate(c.ApiUrl.Trim(), UriKind.Absolute, out var u))
            throw new ErpException("Kết nối Viettel chưa có địa chỉ API.");
        return new Uri(u.AbsoluteUri.EndsWith('/') ? u.AbsoluteUri : u.AbsoluteUri + "/");
    }

    private static string TokenKey(EInvoiceConnection c) => Base(c).GetLeftPart(UriPartial.Authority) + "|" + c.Username;

    private async Task<(HttpStatusCode Status, JsonNode? Body, string Raw)> RawAsync(Func<HttpRequestMessage> make, EInvoiceConnection c,
        CancellationToken ct, bool uncertain)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(c.TimeoutSeconds, 10, 600)));
        try
        {
            using var req = make();
            using var resp = await http.SendAsync(req, cts.Token);
            var raw = await resp.Content.ReadAsStringAsync(cts.Token);
            JsonNode? body = null;
            try { body = string.IsNullOrWhiteSpace(raw) ? null : JsonNode.Parse(raw); } catch (JsonException) { }
            return (resp.StatusCode, body, raw);
        }
        catch (Exception e) when (e is HttpRequestException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            var msg = e is OperationCanceledException ? $"hết {c.TimeoutSeconds} giây chờ" : e.Message;
            if (uncertain)
                throw new EInvoiceUncertainException($"Không nhận được kết quả từ Viettel ({msg}). Chưa rõ hoá đơn đã lập hay chưa — "
                    + "bấm Phát hành lại: phần mềm tra theo mã giao dịch trước, không lập trùng.");
            throw new ErpException($"Không kết nối được Viettel ({msg}).", 502);
        }
    }

    private async Task<string> TokenAsync(EInvoiceConnection c, CancellationToken ct, bool fresh = false)
    {
        var key = TokenKey(c);
        if (!fresh && Tokens.TryGetValue(key, out var t) && t.Expiry > DateTimeOffset.UtcNow.AddSeconds(15)) return t.Token;
        if (string.IsNullOrWhiteSpace(c.Username)) throw new ErpException("Kết nối Viettel chưa có tài khoản.");
        if (string.IsNullOrEmpty(c.Secret))
            throw new ErpException(string.IsNullOrWhiteSpace(c.SecretEnv) ? "Kết nối Viettel chưa khai tên biến môi trường chứa mật khẩu."
                : $"Máy chủ chưa đặt biến môi trường {c.SecretEnv} (mật khẩu tài khoản Viettel).");
        var login = new Uri(new Uri(Base(c).GetLeftPart(UriPartial.Authority)), "auth/login");
        var (status, body, raw) = await RawAsync(() => new HttpRequestMessage(HttpMethod.Post, login)
        {
            Content = new StringContent(new JsonObject { ["username"] = c.Username, ["password"] = c.Secret }.ToJsonString(), Encoding.UTF8, "application/json"),
        }, c, ct, false);
        var token = Str(body?["access_token"]);
        if ((int)status >= 400 || ErrorOf(body) is not null || string.IsNullOrWhiteSpace(token))
            throw new ErpException($"Đăng nhập Viettel không được (HTTP {(int)status}): {ErrorOf(body) ?? Clip(raw)}");
        var ttl = int.TryParse(Str(body!["expires_in"]), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) && s > 0 ? s : 300;
        Tokens[key] = (token, DateTimeOffset.UtcNow.AddSeconds(ttl));
        return token;
    }

    private static string Clip(string s) => s.Length > 300 ? s[..300] + "…" : s;

    /// <summary>Gọi API có đăng nhập; HTTP 401 / 403 → đăng nhập lại một lần (an toàn vì lập hoá đơn chống trùng theo transactionUuid).</summary>
    private async Task<JsonNode?> CallAsync(Func<Uri, HttpRequestMessage> make, string path, EInvoiceConnection c, CancellationToken ct, bool uncertain)
    {
        var url = new Uri(Base(c), path);
        for (var attempt = 0; ; attempt++)
        {
            var token = await TokenAsync(c, ct, attempt > 0);
            var (status, body, raw) = await RawAsync(() =>
            {
                var m = make(url);
                m.Headers.TryAddWithoutValidation("Cookie", "access_token=" + token);
                return m;
            }, c, ct, uncertain);
            if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                Tokens.TryRemove(TokenKey(c), out _);
                if (attempt == 0) continue;
                throw new ErpException($"Viettel từ chối quyền truy cập (HTTP {(int)status}) — kiểm tra tài khoản, IP được phép gọi API.");
            }
            // Lỗi máy chủ khi lập hoá đơn: chưa rõ đã lập hay chưa (dù thân trả lời có ghi lỗi) — lần sau tra theo mã giao dịch trước.
            if ((int)status >= 500 && uncertain)
                throw new EInvoiceUncertainException($"Viettel lỗi máy chủ (HTTP {(int)status}). Chưa rõ hoá đơn đã lập hay chưa — bấm Phát hành lại: phần mềm tra theo mã giao dịch trước.");
            if (ErrorOf(body) is string err) throw new ErpException("Viettel báo lỗi: " + err);
            if ((int)status >= 400 || body is null) throw new ErpException($"Viettel trả HTTP {(int)status}: {Clip(raw)}");
            return body;
        }
    }

    private static HttpRequestMessage Json(Uri url, JsonNode payload)
        => new(HttpMethod.Post, url) { Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json") };

    /// <summary>Tham số trên địa chỉ (query), thân rỗng kiểu form — như các hàm tra cứu / huỷ của nhà cung cấp.</summary>
    private static HttpRequestMessage Form(Uri url, IEnumerable<KeyValuePair<string, string?>> q)
    {
        var qs = string.Join('&', q.Where(p => p.Value is not null).Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value!)));
        return new(HttpMethod.Post, new Uri(url + "?" + qs)) { Content = new StringContent("", Encoding.UTF8, "application/x-www-form-urlencoded") };
    }

    private static string Supplier(EInvoiceConnection c, string? fallback)
        => (c.SupplierTaxCode ?? fallback)?.Trim() is { Length: > 0 } s ? s : throw new ErpException("Thiếu mã số thuế đơn vị phát hành.");

    public async Task<EInvoiceIssueResult> IssueAsync(EInvoiceIssueRequest req, CancellationToken ct)
    {
        var payload = BuildPayload(req);
        var supplier = Supplier(req.Connection, req.Doc.Seller.TaxCode);
        var body = await CallAsync(u => Json(u, payload), "InvoiceAPI/InvoiceWS/createInvoice/" + Uri.EscapeDataString(supplier), req.Connection, ct, true);
        var result = body?["result"] ?? throw new EInvoiceUncertainException("Viettel không trả thông tin hoá đơn. Chưa rõ hoá đơn đã lập hay chưa — bấm Phát hành lại để tra theo mã giao dịch.");
        return ParseInvoice(result, req.Doc.Serial, req.IssuedAt, req.TransactionUuid, "Viettel đã lập, ký hoá đơn.");
    }

    public async Task<EInvoiceIssueResult?> FindAsync(EInvoiceRef inv, EInvoiceConnection conn, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(inv.TransactionUuid)) return null;
        JsonNode? body;
        try
        {
            body = await CallAsync(u => Form(u, [new("supplierTaxCode", Supplier(conn, inv.SupplierTaxCode)), new("transactionUuid", inv.TransactionUuid)]),
                "InvoiceAPI/InvoiceWS/searchInvoiceByTransactionUuid", conn, ct, false);
        }
        catch (ErpException e) when (e.Status != 502)
        {
            // Không tìm thấy có thể trả dạng lỗi: gửi lại cùng transactionUuid vẫn an toàn (nhà cung cấp không lập trùng).
            return null;
        }
        var r = body?["result"];
        var first = r is JsonArray a ? a.FirstOrDefault() : r;
        if (first is null || Str(first["invoiceNo"]) is null) return null;
        return ParseInvoice(first, inv.Serial, inv.IssuedAt, inv.TransactionUuid, "Tra theo mã giao dịch: hoá đơn đã được lập.");
    }

    public async Task<EInvoiceIssueResult> GetStatusAsync(EInvoiceRef inv, EInvoiceConnection conn, CancellationToken ct)
    {
        var body = await CallAsync(u => Form(u, [new("supplierTaxCode", Supplier(conn, inv.SupplierTaxCode)), new("transactionUuid", inv.TransactionUuid)]),
            "InvoiceAPI/InvoiceWS/searchInvoiceByTransactionUuid", conn, ct, false);
        var r = body?["result"];
        var first = r is JsonArray a ? a.FirstOrDefault() : r;
        if (first is null || Str(first["invoiceNo"]) is null)
            return new EInvoiceIssueResult("unchanged", null, null, null, null, inv.ProviderRef, null, "Viettel chưa có thông tin hoá đơn theo mã giao dịch.");
        var x = ParseInvoice(first, inv.Serial, inv.IssuedAt, inv.TransactionUuid, "");
        return x with { Message = x.TaxAuthCode is null ? "Viettel: hoá đơn đã ký, chưa có mã cơ quan thuế." : "Viettel: đã có mã cơ quan thuế." };
    }

    public async Task CancelAsync(EInvoiceCancelRequest req, EInvoiceConnection conn, CancellationToken ct)
    {
        var i = req.Invoice;
        if (i.ProviderInvoiceNo is null || i.IssuedAt is null || string.IsNullOrWhiteSpace(i.ProviderTemplate))
            throw new ErpException("Hoá đơn không có số / mẫu theo hệ thống Viettel — huỷ trên trang của nhà cung cấp.");
        if (string.IsNullOrWhiteSpace(req.AgreementDesc) || req.AgreementDate is null)
            throw new ErpException("Nhập văn bản thoả thuận huỷ hoá đơn (tên, ngày).");
        await CallAsync(u => Form(u,
        [
            new("supplierTaxCode", Supplier(conn, i.SupplierTaxCode)), new("templateCode", i.ProviderTemplate), new("invoiceNo", i.ProviderInvoiceNo),
            new("strIssueDate", Epoch(i.IssuedAt.Value).ToString(CultureInfo.InvariantCulture)), new("additionalReferenceDesc", req.AgreementDesc.Trim()),
            new("additionalReferenceDate", EpochDate(req.AgreementDate.Value).ToString(CultureInfo.InvariantCulture)), new("reasonDelete", req.Reason),
        ]), "InvoiceAPI/InvoiceWS/cancelTransactionInvoice", conn, ct, false);
    }

    /// <summary>Tệp hoá đơn (ZIP chứa XML đã ký) → nội dung XML.</summary>
    public async Task<string?> GetSignedXmlAsync(EInvoiceRef inv, EInvoiceConnection conn, CancellationToken ct)
    {
        if (inv.ProviderInvoiceNo is null || string.IsNullOrWhiteSpace(inv.ProviderTemplate)) return null;
        var body = await CallAsync(u => Json(u, new JsonObject
        {
            ["supplierTaxCode"] = Supplier(conn, inv.SupplierTaxCode), ["templateCode"] = inv.ProviderTemplate,
            ["invoiceNo"] = inv.ProviderInvoiceNo, ["fileType"] = "ZIP",
        }), "InvoiceAPI/InvoiceUtilsWS/getInvoiceRepresentationFile", conn, ct, false);
        var b64 = Str(body?["fileToBytes"]);
        if (string.IsNullOrWhiteSpace(b64)) return null;
        return XmlFromZip(Convert.FromBase64String(b64));
    }

    /// <summary>Tìm tệp .xml trong ZIP (kể cả ZIP lồng nhau).</summary>
    public static string? XmlFromZip(byte[] bytes, int depth = 0)
    {
        if (depth > 3) return null;
        try
        {
            using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
            foreach (var e in zip.Entries.Where(e => e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
            {
                using var s = e.Open();
                using var r = new StreamReader(s, Encoding.UTF8);
                return r.ReadToEnd();
            }
            foreach (var e in zip.Entries.Where(e => e.FullName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
            {
                using var s = e.Open();
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                if (XmlFromZip(ms.ToArray(), depth + 1) is string x) return x;
            }
        }
        catch (InvalidDataException) { }
        return null;
    }

    /// <summary>Bản thể hiện PDF theo mẫu đã đăng ký trên hệ thống nhà cung cấp (fileType PDF → fileToBytes).</summary>
    public async Task<byte[]?> GetPdfAsync(EInvoiceRef inv, EInvoiceConnection conn, CancellationToken ct)
    {
        if (inv.ProviderInvoiceNo is null || string.IsNullOrWhiteSpace(inv.ProviderTemplate)) return null;
        var body = await CallAsync(u => Json(u, new JsonObject
        {
            ["supplierTaxCode"] = Supplier(conn, inv.SupplierTaxCode), ["templateCode"] = inv.ProviderTemplate,
            ["invoiceNo"] = inv.ProviderInvoiceNo, ["fileType"] = "PDF",
        }), "InvoiceAPI/InvoiceUtilsWS/getInvoiceRepresentationFile", conn, ct, false);
        var b64 = Str(body?["fileToBytes"]);
        if (string.IsNullOrWhiteSpace(b64)) return null;
        var bytes = Convert.FromBase64String(b64);
        // Chỉ nhận tệp PDF thật (bắt đầu %PDF) — tránh lưu trang lỗi.
        return bytes.Length > 4 && bytes[0] == '%' && bytes[1] == 'P' && bytes[2] == 'D' && bytes[3] == 'F' ? bytes : null;
    }

    public bool SupportsPaymentStatus => true;

    /// <summary>
    /// Đánh dấu hoá đơn đã / chưa thanh toán trên hệ thống nhà cung cấp: updatePaymentStatus (supplierTaxCode, invoiceNo, strIssueDate, templateCode)
    /// / cancelPaymentStatus (supplierTaxCode, invoiceNo, strIssueDate).
    /// </summary>
    public async Task SetPaymentStatusAsync(EInvoiceRef inv, bool paid, EInvoiceConnection conn, CancellationToken ct)
    {
        if (inv.ProviderInvoiceNo is null || inv.IssuedAt is null || string.IsNullOrWhiteSpace(inv.ProviderTemplate))
            throw new ErpException("Hoá đơn không có số / mẫu theo hệ thống Viettel.");
        var q = new List<KeyValuePair<string, string?>>
        {
            new("supplierTaxCode", Supplier(conn, inv.SupplierTaxCode)), new("invoiceNo", inv.ProviderInvoiceNo),
            new("strIssueDate", Epoch(inv.IssuedAt.Value).ToString(CultureInfo.InvariantCulture)),
        };
        if (paid) q.Add(new("templateCode", inv.ProviderTemplate));
        await CallAsync(u => Form(u, q), paid ? "InvoiceAPI/InvoiceWS/updatePaymentStatus" : "InvoiceAPI/InvoiceWS/cancelPaymentStatus", conn, ct, false);
    }

    public async Task<string> TestAsync(EInvoiceConnection conn, CancellationToken ct)
    {
        await TokenAsync(conn, ct, fresh: true);
        return "Đăng nhập Viettel được.";
    }
}
