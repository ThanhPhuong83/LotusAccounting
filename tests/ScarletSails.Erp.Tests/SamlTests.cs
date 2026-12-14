using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Xml;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

/// <summary>SAML 2.0 (217): kiểm phản hồi — chữ ký, chống bọc chữ ký (XSW), điều kiện, đối tượng nhận, email; metadata; AuthnRequest.</summary>
public class SamlTests
{
    private const string Idp = "https://idp.congty.vn/saml";
    private const string Sp = "https://erp.congty.vn/api/auth/sso/saml/1/metadata";
    private const string Acs = "https://erp.congty.vn/api/auth/sso/saml/acs";
    private const string Req = "_req123";
    private static readonly SamlConfig C = new(Idp, Sp, Acs, null);
    private static readonly DateTime Now = new(2026, 12, 14, 8, 0, 0, DateTimeKind.Utc);

    private static (RSA Key, X509Certificate2 Cert) NewCert(string cn = "IdP signing")
    {
        var key = RSA.Create(2048);
        var req = new CertificateRequest($"CN={cn}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return (key, req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1)));
    }

    private static readonly (RSA Key, X509Certificate2 Cert) Signer = NewCert();
    private static X509Certificate2Collection Certs => [Signer.Cert];

    private static string T(DateTime d) => d.ToString("yyyy-MM-ddTHH:mm:ssZ");

    private static string ResponseXml(string nameId = "an.nguyen@congty.vn", string nameFormat = "urn:oasis:names:tc:SAML:1.1:nameid-format:emailAddress",
        string audience = Sp, string recipient = Acs, string inResponseTo = Req, string status = "urn:oasis:names:tc:SAML:2.0:status:Success",
        string issuer = Idp, int expiresMin = 5, string attrs = "", string assertionId = "_a1", string destination = Acs, string extra = "")
        => $"""
           <samlp:Response xmlns:samlp="urn:oasis:names:tc:SAML:2.0:protocol" xmlns:saml="urn:oasis:names:tc:SAML:2.0:assertion" ID="_r1" Version="2.0" IssueInstant="{T(Now)}" Destination="{destination}" InResponseTo="{inResponseTo}"><saml:Issuer>{issuer}</saml:Issuer><samlp:Status><samlp:StatusCode Value="{status}"/></samlp:Status><saml:Assertion ID="{assertionId}" Version="2.0" IssueInstant="{T(Now)}"><saml:Issuer>{issuer}</saml:Issuer><saml:Subject><saml:NameID Format="{nameFormat}">{nameId}</saml:NameID><saml:SubjectConfirmation Method="urn:oasis:names:tc:SAML:2.0:cm:bearer"><saml:SubjectConfirmationData NotOnOrAfter="{T(Now.AddMinutes(expiresMin))}" Recipient="{recipient}" InResponseTo="{inResponseTo}"/></saml:SubjectConfirmation></saml:Subject><saml:Conditions NotBefore="{T(Now.AddMinutes(-1))}" NotOnOrAfter="{T(Now.AddMinutes(expiresMin))}"><saml:AudienceRestriction><saml:Audience>{audience}</saml:Audience></saml:AudienceRestriction></saml:Conditions><saml:AuthnStatement AuthnInstant="{T(Now)}"/>{attrs}</saml:Assertion>{extra}</samlp:Response>
           """;

    private static XmlDocument Doc(string xml)
    {
        var d = new XmlDocument { PreserveWhitespace = true };
        d.LoadXml(xml);
        return d;
    }

    private static XmlElement El(XmlDocument d, string localName)
        => d.GetElementsByTagName(localName, localName == "Response" ? SamlRules.NsProtocol : SamlRules.NsAssertion).OfType<XmlElement>().First();

    private static void Sign(XmlDocument d, XmlElement el, RSA? key = null, string sigMethod = SignedXml.XmlDsigRSASHA256Url, string digest = SignedXml.XmlDsigSHA256Url)
    {
        var sx = new SignedXml(el) { SigningKey = key ?? Signer.Key };
        sx.SignedInfo!.CanonicalizationMethod = SignedXml.XmlDsigExcC14NTransformUrl;
        sx.SignedInfo.SignatureMethod = sigMethod;
        var r = new Reference("#" + el.GetAttribute("ID")) { DigestMethod = digest };
        r.AddTransform(new XmlDsigEnvelopedSignatureTransform());
        r.AddTransform(new XmlDsigExcC14NTransform());
        sx.AddReference(r);
        sx.ComputeSignature();
        var issuer = el.ChildNodes.OfType<XmlElement>().First(e => e.LocalName == "Issuer");
        el.InsertAfter(d.ImportNode(sx.GetXml(), true), issuer);
    }

    private static string B64(XmlDocument d) => Convert.ToBase64String(Encoding.UTF8.GetBytes(d.OuterXml));

    private static (SamlAssertion? A, string? E) Run(XmlDocument d, SamlConfig? c = null, X509Certificate2Collection? certs = null, DateTime? now = null)
        => SamlRules.Validate(B64(d), c ?? C, certs ?? Certs, Req, now ?? Now);

    private static XmlDocument SignedAssertion(string xml)
    {
        var d = Doc(xml);
        Sign(d, El(d, "Assertion"));
        return d;
    }

    [Fact]
    public void Valid_assertion_signed_and_response_signed()
    {
        var (a, e) = Run(SignedAssertion(ResponseXml()));
        Assert.Null(e);
        Assert.Equal("an.nguyen@congty.vn", a!.Email);
        Assert.Equal("_a1", a.AssertionId);

        var d = Doc(ResponseXml());
        Sign(d, El(d, "Response"));
        (a, e) = Run(d);
        Assert.Null(e);
        Assert.Equal("an.nguyen@congty.vn", a!.NameId);
    }

    [Fact]
    public void Rejects_unsigned_wrong_cert_tampered_and_sha1()
    {
        Assert.Contains("không có chữ ký", Run(Doc(ResponseXml())).E);
        var other = NewCert("Attacker");
        var d = Doc(ResponseXml());
        Sign(d, El(d, "Assertion"), other.Key);
        Assert.Contains("không khớp chứng chỉ", Run(d).E);

        d = SignedAssertion(ResponseXml());
        El(d, "NameID").InnerText = "giam.doc@congty.vn";   // sửa sau khi ký
        Assert.Contains("không khớp chứng chỉ", Run(d).E);

        d = Doc(ResponseXml());
        Sign(d, El(d, "Assertion"), sigMethod: SignedXml.XmlDsigRSASHA1Url, digest: SignedXml.XmlDsigSHA1Url);
        Assert.Contains("SHA-1", Run(d).E);

        // Chứng chỉ mới của IdP (xoay vòng): khai cả hai → nhận.
        var rotated = NewCert("IdP 2027");
        d = Doc(ResponseXml());
        Sign(d, El(d, "Assertion"), rotated.Key);
        Assert.Null(Run(d, certs: [Signer.Cert, rotated.Cert]).E);
    }

    [Fact]
    public void Rejects_signature_wrapping()
    {
        // XSW 1: assertion đã ký bị chuyển vào phần mở rộng, assertion giả (không ký) đặt vào chỗ đọc.
        var signed = SignedAssertion(ResponseXml());
        var evil = Doc(ResponseXml(nameId: "giam.doc@congty.vn", assertionId: "_evil"));
        var moved = evil.ImportNode(El(signed, "Assertion"), true);
        var ext = evil.CreateElement("samlp", "Extensions", SamlRules.NsProtocol);
        ext.AppendChild(moved);
        El(evil, "Response").InsertAfter(ext, El(evil, "Response").FirstChild);
        Assert.Contains("đúng một Assertion", Run(evil).E);

        // XSW 2: hai assertion cùng ID — một bản đã ký, một bản sửa.
        var d = SignedAssertion(ResponseXml());
        var copy = (XmlElement)El(d, "Assertion").CloneNode(true);
        El(d, "Response").AppendChild(copy);
        Assert.NotNull(Run(d).E);

        // XSW 3: chữ ký của Response, nhưng tham chiếu tới assertion (không phải phần tử chứa chữ ký).
        d = Doc(ResponseXml());
        var sx = new SignedXml(El(d, "Response")) { SigningKey = Signer.Key };
        sx.SignedInfo!.CanonicalizationMethod = SignedXml.XmlDsigExcC14NTransformUrl;
        sx.SignedInfo.SignatureMethod = SignedXml.XmlDsigRSASHA256Url;
        var r = new Reference("#_a1") { DigestMethod = SignedXml.XmlDsigSHA256Url };
        r.AddTransform(new XmlDsigExcC14NTransform());
        sx.AddReference(r);
        sx.ComputeSignature();
        El(d, "Response").InsertAfter(d.ImportNode(sx.GetXml(), true), El(d, "Response").FirstChild);
        Assert.Contains("không tham chiếu đúng", Run(d).E);

        // Assertion mã hoá: chưa hỗ trợ.
        d = SignedAssertion(ResponseXml(extra: "<saml:EncryptedAssertion/>"));
        Assert.Contains("mã hoá", Run(d).E);
    }

    [Fact]
    public void Checks_audience_recipient_request_time_issuer_status()
    {
        Assert.Contains("Audience", Run(SignedAssertion(ResponseXml(audience: "https://app-khac.vn"))).E);
        Assert.Contains("bearer", Run(SignedAssertion(ResponseXml(recipient: "https://gia-mao.vn/acs"))).E);
        Assert.Contains("InResponseTo", Run(SignedAssertion(ResponseXml(inResponseTo: "_khac"))).E);
        Assert.Contains("Destination", Run(SignedAssertion(ResponseXml(destination: "https://gia-mao.vn/acs"))).E);
        Assert.Contains("IdP khác", Run(SignedAssertion(ResponseXml(issuer: "https://idp-khac.vn"))).E);
        Assert.Contains("hết hạn", Run(SignedAssertion(ResponseXml()), now: Now.AddMinutes(9)).E);
        Assert.Null(Run(SignedAssertion(ResponseXml()), now: Now.AddMinutes(7)).E);   // lệch đồng hồ cho phép 3 phút
        Assert.Contains("chưa đến", Run(SignedAssertion(ResponseXml()), now: Now.AddMinutes(-5)).E);
        Assert.Contains("RequestDenied", Run(Doc(ResponseXml(status: "urn:oasis:names:tc:SAML:2.0:status:Responder").Replace(
            "<samlp:StatusCode Value=\"urn:oasis:names:tc:SAML:2.0:status:Responder\"/>",
            "<samlp:StatusCode Value=\"urn:oasis:names:tc:SAML:2.0:status:Responder\"><samlp:StatusCode Value=\"urn:oasis:names:tc:SAML:2.0:status:RequestDenied\"/></samlp:StatusCode>"))).E);
        Assert.NotNull(SamlRules.Validate("không phải base64", C, Certs, Req, Now).Error);
        Assert.NotNull(SamlRules.Validate(Convert.ToBase64String(Encoding.UTF8.GetBytes("<!DOCTYPE x [<!ENTITY a 'b'>]><x>&a;</x>")), C, Certs, Req, Now).Error);
    }

    [Fact]
    public void Email_from_attributes_and_identity()
    {
        const string attrs = "<saml:AttributeStatement><saml:Attribute Name=\"http://schemas.xmlsoap.org/ws/2005/05/identity/claims/emailaddress\"><saml:AttributeValue>Binh.Tran@CongTy.vn</saml:AttributeValue></saml:Attribute>"
                             + "<saml:Attribute Name=\"mailcongty\"><saml:AttributeValue>binh@khac.vn</saml:AttributeValue></saml:Attribute></saml:AttributeStatement>";
        var (a, _) = Run(SignedAssertion(ResponseXml(nameId: "S-1-5-21-123", nameFormat: "urn:oasis:names:tc:SAML:2.0:nameid-format:persistent", attrs: attrs)));
        Assert.Equal("binh.tran@congty.vn", a!.Email);
        Assert.Equal("S-1-5-21-123", a.NameId);
        (a, _) = Run(SignedAssertion(ResponseXml(nameId: "S-1-5-21-123", nameFormat: "urn:oasis:names:tc:SAML:2.0:nameid-format:persistent", attrs: attrs)), C with { EmailAttr = "mailcongty" });
        Assert.Equal("binh@khac.vn", a!.Email);

        var p = new SsoProvider { Kind = "saml", AllowedDomains = "congty.vn" };
        var (id, err) = SsoRules.IdentityFrom(p, new SamlAssertion("S-1", null, "an@congty.vn", "_a"));
        Assert.Null(err);
        Assert.Equal("S-1", id!.Subject);
        (id, _) = SsoRules.IdentityFrom(p, new SamlAssertion("tmp-9", SamlRules.NameIdTransient, "an@congty.vn", "_a"));
        Assert.Equal("email:an@congty.vn", id!.Subject);
        Assert.Contains("@khac.vn", SsoRules.IdentityFrom(p, new SamlAssertion("S-1", null, "an@khac.vn", "_a")).Error);
        Assert.Contains("không gửi email", SsoRules.IdentityFrom(p, new SamlAssertion("S-1", null, null, "_a")).Error);
    }

    [Fact]
    public void Request_metadata_and_config()
    {
        var xml = SamlRules.AuthnRequestXml("_x1", Now, "https://idp.congty.vn/sso", Acs, Sp);
        var url = SamlRules.RedirectUrl("https://idp.congty.vn/sso?tenant=a", xml, "_x1");
        Assert.StartsWith("https://idp.congty.vn/sso?tenant=a&SAMLRequest=", url);
        var q = System.Web.HttpUtility.ParseQueryString(new Uri(url).Query);
        Assert.Equal(xml, SamlRules.Inflate(q["SAMLRequest"]!));
        Assert.Equal("_x1", q["RelayState"]);
        var req = Doc(xml).DocumentElement!;
        Assert.Equal("_x1", req.GetAttribute("ID"));
        Assert.Equal(Acs, req.GetAttribute("AssertionConsumerServiceURL"));

        var certB64 = Convert.ToBase64String(Signer.Cert.RawData);
        var md = $"""
            <md:EntityDescriptor xmlns:md="urn:oasis:names:tc:SAML:2.0:metadata" xmlns:ds="http://www.w3.org/2000/09/xmldsig#" entityID="{Idp}">
              <md:IDPSSODescriptor protocolSupportEnumeration="urn:oasis:names:tc:SAML:2.0:protocol">
                <md:KeyDescriptor use="encryption"><ds:KeyInfo><ds:X509Data><ds:X509Certificate>{Convert.ToBase64String(NewCert("enc").Cert.RawData)}</ds:X509Certificate></ds:X509Data></ds:KeyInfo></md:KeyDescriptor>
                <md:KeyDescriptor use="signing"><ds:KeyInfo><ds:X509Data><ds:X509Certificate>
                  {certB64}
                </ds:X509Certificate></ds:X509Data></ds:KeyInfo></md:KeyDescriptor>
                <md:SingleSignOnService Binding="urn:oasis:names:tc:SAML:2.0:bindings:HTTP-POST" Location="https://idp.congty.vn/post"/>
                <md:SingleSignOnService Binding="urn:oasis:names:tc:SAML:2.0:bindings:HTTP-Redirect" Location="https://idp.congty.vn/redirect"/>
              </md:IDPSSODescriptor>
            </md:EntityDescriptor>
            """;
        var (entity, sso, pem, err) = SamlRules.ParseIdpMetadata(md);
        Assert.Null(err);
        Assert.Equal(Idp, entity);
        Assert.Equal("https://idp.congty.vn/redirect", sso);
        var parsed = SamlRules.ParseCerts(pem, out _);
        Assert.Single(parsed!);
        Assert.Equal(Signer.Cert.Thumbprint, parsed![0].Thumbprint);
        Assert.NotNull(SamlRules.ParseIdpMetadata("<x/>").Error);

        Assert.NotNull(SamlRules.ParseCerts(certB64, out _));
        Assert.Null(SamlRules.ParseCerts("abc", out var ce));
        Assert.NotNull(ce);
        Assert.Null(SamlRules.ValidateConfig(Idp, "https://idp.congty.vn/redirect", certB64, null, null));
        Assert.NotNull(SamlRules.ValidateConfig(Idp, "http://idp.congty.vn/redirect", certB64, null, null));
        Assert.Null(SamlRules.ValidateConfig(Idp, "http://127.0.0.1:9000/sso", certB64, null, null));
        Assert.NotNull(SamlRules.ValidateConfig("", "https://idp.congty.vn/redirect", certB64, null, null));
        Assert.NotNull(SamlRules.ValidateConfig(Idp, "https://idp.congty.vn/redirect", certB64, null, "mail cong ty"));
        Assert.Contains("AssertionConsumerService", SamlRules.SpMetadata(Sp, Acs));
        Assert.Null(SsoRules.Validate(new SsoProviderInput("saml", "Công ty", null, null, null, null, null, null, "email", true, 0,
            SamlIdpEntityId: Idp, SamlSsoUrl: "https://idp.congty.vn/redirect", SamlCertPem: certB64), false));
    }
}
