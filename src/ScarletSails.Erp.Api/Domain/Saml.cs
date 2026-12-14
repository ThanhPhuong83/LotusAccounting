using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Xml;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Cấu hình một nhà cung cấp SAML (217) để kiểm phản hồi.</summary>
public sealed record SamlConfig(string IdpEntityId, string SpEntityId, string AcsUrl, string? EmailAttr);

/// <summary>Kết quả đọc assertion đã kiểm chữ ký.</summary>
public sealed record SamlAssertion(string NameId, string? NameIdFormat, string? Email, string AssertionId);

/// <summary>
/// SAML 2.0 Web Browser SSO phía SP: AuthnRequest qua HTTP-Redirect, Response qua HTTP-POST (OASIS SAML 2.0 Core / Bindings / Profiles).
/// Chỉ nhận phản hồi cho yêu cầu ERP đã gửi (InResponseTo) — không nhận đăng nhập do IdP tự khởi tạo. Chưa nhận assertion mã hoá.
/// Chữ ký: Response hoặc Assertion ký bằng chứng chỉ IdP đã khai (ghim), tham chiếu đúng phần tử chứa chữ ký, chỉ exc-c14n + enveloped,
/// RSA / ECDSA với SHA-256 trở lên (SHA-1 bị từ chối); chỉ một Assertion trong phản hồi; ID không trùng (chống bọc chữ ký — XSW).
/// </summary>
public static class SamlRules
{
    public const string NsProtocol = "urn:oasis:names:tc:SAML:2.0:protocol";
    public const string NsAssertion = "urn:oasis:names:tc:SAML:2.0:assertion";
    public const string NsMetadata = "urn:oasis:names:tc:SAML:2.0:metadata";
    public const string BindingRedirect = "urn:oasis:names:tc:SAML:2.0:bindings:HTTP-Redirect";
    public const string BindingPost = "urn:oasis:names:tc:SAML:2.0:bindings:HTTP-POST";
    public const string NameIdEmail = "urn:oasis:names:tc:SAML:1.1:nameid-format:emailAddress";
    public const string NameIdTransient = "urn:oasis:names:tc:SAML:2.0:nameid-format:transient";
    public const string StatusSuccess = "urn:oasis:names:tc:SAML:2.0:status:Success";
    public const string BearerMethod = "urn:oasis:names:tc:SAML:2.0:cm:bearer";
    public static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(3);
    public static readonly TimeSpan RequestLife = TimeSpan.FromMinutes(10);
    public const int MaxResponseChars = 600_000;
    public const int MaxCertPem = 20_000;

    private static readonly string[] AllowedSignatureMethods =
    [
        "http://www.w3.org/2001/04/xmldsig-more#rsa-sha256", "http://www.w3.org/2001/04/xmldsig-more#rsa-sha384", "http://www.w3.org/2001/04/xmldsig-more#rsa-sha512",
        "http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha256", "http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha384", "http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha512",
    ];
    private static readonly string[] AllowedDigestMethods =
        ["http://www.w3.org/2001/04/xmlenc#sha256", "http://www.w3.org/2001/04/xmldsig-more#sha384", "http://www.w3.org/2001/04/xmlenc#sha512"];

    /// <summary>Thuộc tính email hay gặp (Microsoft Entra / ADFS, LDAP mail, Google, Keycloak, Okta) khi NameID không phải email.</summary>
    public static readonly string[] EmailAttributes =
    [
        "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/emailaddress", "urn:oid:0.9.2342.19200300.100.1.3", "email", "mail", "Email", "emailAddress",
    ];

    public static string NewRequestId() => "_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(20)).ToLowerInvariant();

    private static string X(string s) => System.Security.SecurityElement.Escape(s) ?? "";

    public static string AuthnRequestXml(string id, DateTime nowUtc, string destination, string acsUrl, string spEntityId)
        => $"<samlp:AuthnRequest xmlns:samlp=\"{NsProtocol}\" xmlns:saml=\"{NsAssertion}\" ID=\"{id}\" Version=\"2.0\" " +
           $"IssueInstant=\"{nowUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture)}\" Destination=\"{X(destination)}\" AssertionConsumerServiceURL=\"{X(acsUrl)}\" " +
           $"ProtocolBinding=\"{BindingPost}\"><saml:Issuer>{X(spEntityId)}</saml:Issuer>" +
           "<samlp:NameIDPolicy AllowCreate=\"true\"/></samlp:AuthnRequest>";

    /// <summary>HTTP-Redirect binding: DEFLATE thô → base64 → mã hoá URL (không ký yêu cầu — IdP nhận yêu cầu chưa ký là phổ biến).</summary>
    public static string RedirectUrl(string ssoUrl, string requestXml, string relayState)
    {
        using var ms = new MemoryStream();
        using (var z = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(Encoding.UTF8.GetBytes(requestXml));
        var q = "SAMLRequest=" + Uri.EscapeDataString(Convert.ToBase64String(ms.ToArray())) + "&RelayState=" + Uri.EscapeDataString(relayState);
        return ssoUrl + (ssoUrl.Contains('?') ? "&" : "?") + q;
    }

    public static string Inflate(string base64)
    {
        using var z = new DeflateStream(new MemoryStream(Convert.FromBase64String(base64)), CompressionMode.Decompress);
        using var r = new StreamReader(z, Encoding.UTF8);
        return r.ReadToEnd();
    }

    /// <summary>Chứng chỉ ký của IdP: PEM (một hoặc nhiều — khi IdP xoay vòng khoá) hoặc base64 trần như trong metadata.</summary>
    public static X509Certificate2Collection? ParseCerts(string? pem, out string? error)
    {
        error = null;
        var s = pem?.Trim() ?? "";
        if (s.Length == 0) { error = "Nhập chứng chỉ ký của IdP (PEM hoặc base64 trong metadata)."; return null; }
        if (s.Length > MaxCertPem) { error = $"Chứng chỉ tối đa {MaxCertPem} ký tự."; return null; }
        var c = new X509Certificate2Collection();
        try
        {
            if (s.Contains("-----BEGIN")) c.ImportFromPem(s);
            else c.Add(X509CertificateLoader.LoadCertificate(Convert.FromBase64String(string.Concat(s.Where(ch => !char.IsWhiteSpace(ch))))));
        }
        catch (Exception e) when (e is CryptographicException or FormatException) { c.Clear(); }
        if (c.Count == 0) { error = "Chứng chỉ ký của IdP không đọc được (cần PEM -----BEGIN CERTIFICATE----- hoặc base64)."; return null; }
        return c;
    }

    public static string ToPem(X509Certificate2 c) => c.ExportCertificatePem();

    /// <summary>Kiểm cấu hình SAML khi lưu.</summary>
    public static string? ValidateConfig(string? idpEntityId, string? ssoUrl, string? certPem, string? spEntityId, string? emailAttr)
    {
        if (string.IsNullOrWhiteSpace(idpEntityId)) return "Nhập Entity ID (Issuer) của IdP.";
        if (idpEntityId.Trim().Length > 400) return "Entity ID của IdP tối đa 400 ký tự.";
        var u = ssoUrl?.Trim() ?? "";
        if (!Uri.TryCreate(u, UriKind.Absolute, out var uri) || !(uri.Scheme == Uri.UriSchemeHttps || SsoRules.IsLoopbackHttp(u)) || u.Length > 1000)
            return "Nhập SSO URL của IdP dạng https://… (địa chỉ nhận yêu cầu đăng nhập, HTTP-Redirect).";
        if (ParseCerts(certPem, out var err) is null) return err;
        if ((spEntityId?.Trim().Length ?? 0) > 400) return "Entity ID của phần mềm tối đa 400 ký tự.";
        if (!string.IsNullOrWhiteSpace(emailAttr) && (emailAttr.Trim().Length > 200 || emailAttr.Any(char.IsWhiteSpace)))
            return "Tên thuộc tính email không hợp lệ.";
        return null;
    }

    private static XmlDocument Load(string xml)
    {
        var doc = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        using var sr = new StringReader(xml);
        using var r = XmlReader.Create(sr, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxResponseChars * 2, IgnoreProcessingInstructions = true,
        });
        doc.Load(r);
        return doc;
    }

    private static IEnumerable<XmlElement> Children(XmlElement e, string ns, string name)
        => e.ChildNodes.OfType<XmlElement>().Where(c => c.LocalName == name && c.NamespaceURI == ns);

    private static XmlElement? Child(XmlElement? e, string ns, string name) => e is null ? null : Children(e, ns, name).FirstOrDefault();

    private static DateTime? Time(XmlElement? e, string attr)
        => e?.GetAttributeNode(attr) is { } a ? XmlConvert.ToDateTime(a.Value, XmlDateTimeSerializationMode.Utc) : null;

    /// <summary>Phần tử có chữ ký hợp lệ của IdP (chữ ký là con trực tiếp, tham chiếu đúng ID của chính phần tử). Không có chữ ký → false, error null.</summary>
    private static bool VerifySigned(XmlDocument doc, XmlElement el, X509Certificate2Collection certs, out string? error)
    {
        error = null;
        var sigs = Children(el, SignedXml.XmlDsigNamespaceUrl, "Signature").ToList();
        if (sigs.Count == 0) return false;
        if (sigs.Count > 1) { error = "Phản hồi SAML có nhiều chữ ký trên cùng một phần tử."; return false; }
        var id = el.GetAttribute("ID");
        try { XmlConvert.VerifyNCName(id); }
        catch (XmlException) { error = "Phần tử được ký không có ID hợp lệ."; return false; }
        // ID phải duy nhất trong cả tài liệu (chống gắn phần tử giả cùng ID).
        var same = 0;
        foreach (XmlElement any in doc.GetElementsByTagName("*"))
            foreach (var attr in new[] { "ID", "Id", "id" })
                if (any.GetAttribute(attr) == id) same++;
        if (same != 1) { error = "Phản hồi SAML có ID trùng — từ chối."; return false; }

        var sx = new SignedXml(el);
        try { sx.LoadXml(sigs[0]); }
        catch (CryptographicException) { error = "Chữ ký SAML không đọc được."; return false; }
        if (sx.SignedInfo is not { } si || si.References.Count != 1 || si.References[0] is not Reference r || r.Uri != "#" + id)
        { error = "Chữ ký SAML không tham chiếu đúng phần tử chứa nó."; return false; }
        if (si.CanonicalizationMethod != SignedXml.XmlDsigExcC14NTransformUrl) { error = "Chữ ký SAML dùng cách chuẩn hoá không hỗ trợ (cần exc-c14n)."; return false; }
        if (!AllowedSignatureMethods.Contains(si.SignatureMethod) || !AllowedDigestMethods.Contains(r.DigestMethod))
        { error = "Chữ ký SAML dùng thuật toán yếu hoặc không hỗ trợ (SHA-1) — đặt IdP ký bằng SHA-256."; return false; }
        for (var k = 0; k < r.TransformChain.Count; k++)
            if (r.TransformChain[k] is var t && t is not (XmlDsigEnvelopedSignatureTransform or XmlDsigExcC14NTransform) || t is XmlDsigExcC14NWithCommentsTransform)
            { error = "Chữ ký SAML dùng phép biến đổi không hỗ trợ."; return false; }
        foreach (var cert in certs)
        {
            try { if (sx.CheckSignature(cert, verifySignatureOnly: true)) return true; }
            catch (CryptographicException) { }
        }
        error = "Chữ ký SAML không khớp chứng chỉ của IdP đã khai báo (IdP đổi chứng chỉ? — cập nhật chứng chỉ trong cấu hình).";
        return false;
    }

    /// <summary>
    /// Kiểm SAMLResponse (base64 từ biểu mẫu POST) cho yêu cầu <paramref name="requestId"/>. Trả assertion hoặc câu lỗi (tiếng Việt, cho người dùng / nhật ký).
    /// </summary>
    public static (SamlAssertion? Assertion, string? Error) Validate(string? samlResponse, SamlConfig c, X509Certificate2Collection certs, string requestId, DateTime nowUtc)
    {
        if (string.IsNullOrWhiteSpace(samlResponse) || samlResponse.Length > MaxResponseChars) return (null, "Thiếu phản hồi SAML.");
        XmlDocument doc;
        try { doc = Load(Encoding.UTF8.GetString(Convert.FromBase64String(samlResponse.Trim()))); }
        catch (Exception e) when (e is FormatException or XmlException or InvalidOperationException) { return (null, "Phản hồi SAML không đọc được."); }
        try { return Check(doc, c, certs, requestId, nowUtc); }
        catch (FormatException) { return (null, "Phản hồi SAML có thời gian không hợp lệ."); }
    }

    private static (SamlAssertion?, string?) Check(XmlDocument doc, SamlConfig c, X509Certificate2Collection certs, string requestId, DateTime now)
    {
        var resp = doc.DocumentElement;
        if (resp is null || resp.LocalName != "Response" || resp.NamespaceURI != NsProtocol) return (null, "Không phải phản hồi SAML (Response).");
        if (resp.GetAttribute("Version") != "2.0") return (null, "Phản hồi SAML không phải phiên bản 2.0.");
        if (resp.HasAttribute("Destination") && resp.GetAttribute("Destination") != c.AcsUrl) return (null, "Phản hồi SAML gửi tới địa chỉ khác (Destination).");
        if (resp.GetAttribute("InResponseTo") != requestId) return (null, "Phản hồi SAML không phải cho yêu cầu đăng nhập này (InResponseTo).");
        if (Child(resp, NsAssertion, "Issuer") is { } ri && ri.InnerText.Trim() != c.IdpEntityId) return (null, "Phản hồi SAML từ IdP khác (Issuer).");

        var code = Child(Child(resp, NsProtocol, "Status"), NsProtocol, "StatusCode");
        if (code?.GetAttribute("Value") != StatusSuccess)
        {
            var sub = Child(code, NsProtocol, "StatusCode")?.GetAttribute("Value");
            var msg = Child(Child(resp, NsProtocol, "Status"), NsProtocol, "StatusMessage")?.InnerText.Trim();
            var tail = (sub ?? code?.GetAttribute("Value") ?? "?").Split(':').Last();
            return (null, $"IdP từ chối đăng nhập ({tail}{(string.IsNullOrEmpty(msg) ? "" : ": " + (msg.Length > 150 ? msg[..150] : msg))}).");
        }
        if (doc.GetElementsByTagName("EncryptedAssertion", NsAssertion).Count > 0)
            return (null, "IdP gửi assertion mã hoá — chưa hỗ trợ; tắt mã hoá assertion cho ứng dụng này ở IdP (chữ ký vẫn bắt buộc).");
        if (doc.GetElementsByTagName("Assertion", NsAssertion).Count != 1) return (null, "Phản hồi SAML phải có đúng một Assertion.");
        var a = Child(resp, NsAssertion, "Assertion");
        if (a is null) return (null, "Assertion không nằm trực tiếp trong phản hồi SAML.");

        var assertionSigned = VerifySigned(doc, a, certs, out var err);
        if (err is not null) return (null, err);
        if (!assertionSigned)
        {
            var responseSigned = VerifySigned(doc, resp, certs, out err);
            if (err is not null) return (null, err);
            if (!responseSigned) return (null, "Phản hồi SAML không có chữ ký của IdP — bật ký Response hoặc Assertion ở IdP.");
        }

        if (Child(a, NsAssertion, "Issuer")?.InnerText.Trim() != c.IdpEntityId) return (null, "Assertion từ IdP khác (Issuer không khớp Entity ID đã khai).");
        var subject = Child(a, NsAssertion, "Subject");
        var nameIdEl = Child(subject, NsAssertion, "NameID");
        var nameId = nameIdEl?.InnerText.Trim();
        if (string.IsNullOrEmpty(nameId)) return (null, "Assertion không có NameID.");
        var bearerOk = false;
        foreach (var sc in subject is null ? [] : Children(subject, NsAssertion, "SubjectConfirmation"))
        {
            if (sc.GetAttribute("Method") != BearerMethod) continue;
            var d = Child(sc, NsAssertion, "SubjectConfirmationData");
            if (d is null || d.HasAttribute("NotBefore")) continue;
            if (d.GetAttribute("Recipient") != c.AcsUrl || d.GetAttribute("InResponseTo") != requestId) continue;
            if (Time(d, "NotOnOrAfter") is not DateTime noa || now >= noa + ClockSkew) continue;
            bearerOk = true;
            break;
        }
        if (!bearerOk) return (null, "Assertion không có xác nhận bearer hợp lệ cho phần mềm (Recipient / InResponseTo / hết hạn).");
        var cond = Child(a, NsAssertion, "Conditions");
        if (cond is null) return (null, "Assertion thiếu điều kiện (Conditions).");
        if (Time(cond, "NotBefore") is DateTime nb && now + ClockSkew < nb) return (null, "Assertion chưa đến thời gian hiệu lực (đồng hồ máy chủ lệch?).");
        if (Time(cond, "NotOnOrAfter") is DateTime na && now >= na + ClockSkew) return (null, "Assertion đã hết hạn.");
        var audiences = Children(cond, NsAssertion, "AudienceRestriction").ToList();
        if (audiences.Count == 0) return (null, "Assertion thiếu AudienceRestriction.");
        // Mỗi AudienceRestriction phải chứa SP (Core §2.5.1.4).
        if (!audiences.All(ar => Children(ar, NsAssertion, "Audience").Any(x => x.InnerText.Trim() == c.SpEntityId)))
            return (null, "Assertion cấp cho ứng dụng khác (Audience không khớp Entity ID của phần mềm).");
        if (Child(a, NsAssertion, "AuthnStatement") is null) return (null, "Assertion thiếu AuthnStatement.");

        var format = nameIdEl!.GetAttribute("Format");
        string? email = null;
        var attrs = Child(a, NsAssertion, "AttributeStatement");
        string? Attr(string name) => attrs is null ? null : Children(attrs, NsAssertion, "Attribute")
            .Where(x => x.GetAttribute("Name") == name).SelectMany(x => Children(x, NsAssertion, "AttributeValue")).Select(v => v.InnerText.Trim())
            .FirstOrDefault(v => v.Length > 0);
        if (!string.IsNullOrWhiteSpace(c.EmailAttr)) email = Attr(c.EmailAttr.Trim());
        else if (format == NameIdEmail || nameId.Contains('@')) email = nameId;
        else email = EmailAttributes.Select(Attr).FirstOrDefault(v => v is not null);
        return (new SamlAssertion(nameId, string.IsNullOrEmpty(format) ? null : format, email?.Trim().ToLowerInvariant(), a.GetAttribute("ID")), null);
    }

    /// <summary>Đọc metadata của IdP: entityID, SSO URL (HTTP-Redirect), chứng chỉ ký.</summary>
    public static (string? EntityId, string? SsoUrl, string? CertPem, string? Error) ParseIdpMetadata(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml) || xml.Length > 500_000) return (null, null, null, "Dán nội dung tệp metadata XML của IdP.");
        XmlDocument doc;
        try { doc = Load(xml.Trim()); }
        catch (XmlException) { return (null, null, null, "Metadata không phải XML hợp lệ."); }
        var ed = doc.DocumentElement;
        if (ed is not null && ed.LocalName == "EntitiesDescriptor" && ed.NamespaceURI == NsMetadata) ed = Child(ed, NsMetadata, "EntityDescriptor");
        if (ed is null || ed.LocalName != "EntityDescriptor" || ed.NamespaceURI != NsMetadata) return (null, null, null, "Không thấy EntityDescriptor trong metadata.");
        var idp = Child(ed, NsMetadata, "IDPSSODescriptor");
        if (idp is null) return (null, null, null, "Metadata không phải của IdP (thiếu IDPSSODescriptor).");
        var sso = Children(idp, NsMetadata, "SingleSignOnService").FirstOrDefault(s => s.GetAttribute("Binding") == BindingRedirect)?.GetAttribute("Location");
        var certs = Children(idp, NsMetadata, "KeyDescriptor").Where(k => k.GetAttribute("use") is "" or "signing")
            .SelectMany(k => k.GetElementsByTagName("X509Certificate", SignedXml.XmlDsigNamespaceUrl).OfType<XmlElement>())
            .Select(x => ParseCerts(x.InnerText, out _)).Where(x => x is not null).SelectMany(x => x!.Cast<X509Certificate2>())
            .GroupBy(x => x.Thumbprint).Select(g => ToPem(g.First())).ToList();
        if (sso is null) return (ed.GetAttribute("entityID"), null, null, "IdP không có SingleSignOnService kiểu HTTP-Redirect.");
        if (certs.Count == 0) return (ed.GetAttribute("entityID"), sso, null, "Metadata không có chứng chỉ ký.");
        return (ed.GetAttribute("entityID"), sso, string.Join("\n", certs), null);
    }

    /// <summary>Metadata của phần mềm (SP) để khai báo ở IdP.</summary>
    public static string SpMetadata(string spEntityId, string acsUrl)
        => $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<md:EntityDescriptor xmlns:md=\"{NsMetadata}\" entityID=\"{X(spEntityId)}\">\n" +
           $"  <md:SPSSODescriptor AuthnRequestsSigned=\"false\" WantAssertionsSigned=\"true\" protocolSupportEnumeration=\"{NsProtocol}\">\n" +
           $"    <md:NameIDFormat>{NameIdEmail}</md:NameIDFormat>\n" +
           $"    <md:AssertionConsumerService Binding=\"{BindingPost}\" Location=\"{X(acsUrl)}\" index=\"0\" isDefault=\"true\"/>\n" +
           "  </md:SPSSODescriptor>\n</md:EntityDescriptor>\n";
}
