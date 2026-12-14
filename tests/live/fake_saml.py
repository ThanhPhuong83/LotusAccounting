# IdP SAML 2.0 giả cho kiểm thử (217). Chạy: python -I fake_saml.py <cổng> <thư mục làm việc>
#   Tự tạo khoá + chứng chỉ ký (openssl) trong thư mục làm việc; in "fake SAML on <cổng>" khi sẵn sàng.
#   GET /sso?SAMLRequest=…&RelayState=… (HTTP-Redirect) → trang HTML tự gửi biểu mẫu SAMLResponse + RelayState tới ACS (HTTP-POST).
#   GET /metadata → metadata của IdP. Cách trả lời đọc từ <thư mục>/mode.json mỗi lần (người kiểm thử ghi):
#     nameid, nameid_format, email_attr {tên: giá trị}, sign ("assertion" | "response" | "none" | "other-key"), sha1 (bool), tamper (bool),
#     audience, recipient, in_response_to, issuer, status, expired (bool), wrap (bool — chèn assertion giả, XSW), encrypted (bool), drop (bool — chỉ ghi, không trả).
#   Ghi mỗi yêu cầu nhận được vào <thư mục>/requests.jsonl (ID, ACS, Issuer của SP).
# Tài liệu được viết sẵn ở dạng chuẩn hoá exc-c14n (khai báo namespace tại phần tử dùng, thuộc tính theo thứ tự, không thẻ rỗng) nên băm / ký trực tiếp.
import base64, datetime, hashlib, html, http.server, json, os, re, secrets, shutil, socketserver, subprocess, sys, urllib.parse, zlib

PORT, WORK = int(sys.argv[1]), sys.argv[2]
os.makedirs(WORK, exist_ok=True)
NS_P = "urn:oasis:names:tc:SAML:2.0:protocol"
NS_A = "urn:oasis:names:tc:SAML:2.0:assertion"
NS_DS = "http://www.w3.org/2000/09/xmldsig#"
ENTITY = f"http://127.0.0.1:{PORT}/idp"
OPENSSL = shutil.which("openssl")


def f(n):
    return os.path.join(WORK, n)


def make_key(name):
    cnf = f("min.cnf")
    open(cnf, "w").write("[req]\ndistinguished_name=dn\n[dn]\n")
    env = dict(os.environ, OPENSSL_CONF=cnf, MSYS_NO_PATHCONV="1")
    subprocess.run([OPENSSL, "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-keyout", f(name + ".key"), "-out", f(name + ".pem"), "-days", "2",
                    "-subj", f"/CN=Fake IdP {name}"], env=env, capture_output=True, check=True)


for k in ("idp", "other"):
    if not os.path.exists(f(k + ".pem")):
        make_key(k)
CERT_B64 = "".join(l for l in open(f("idp.pem")).read().splitlines() if not l.startswith("-----"))


def esc_t(s):
    return s.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;").replace("\r", "&#xD;")


def esc_a(s):
    return s.replace("&", "&amp;").replace("<", "&lt;").replace('"', "&quot;").replace("\t", "&#x9;").replace("\n", "&#xA;").replace("\r", "&#xD;")


def ts(d):
    return d.strftime("%Y-%m-%dT%H:%M:%SZ")


def sign_value(data, key, sha1=False):
    p = subprocess.run([OPENSSL, "dgst", "-sha1" if sha1 else "-sha256", "-sign", f(key + ".key")], input=data, capture_output=True, check=True)
    return base64.b64encode(p.stdout).decode()


def signature(ref_id, canonical, key="idp", sha1=False):
    dm = "http://www.w3.org/2000/09/xmldsig#sha1" if sha1 else "http://www.w3.org/2001/04/xmlenc#sha256"
    sm = "http://www.w3.org/2000/09/xmldsig#rsa-sha1" if sha1 else "http://www.w3.org/2001/04/xmldsig-more#rsa-sha256"
    digest = base64.b64encode((hashlib.sha1 if sha1 else hashlib.sha256)(canonical.encode()).digest()).decode()
    si = (f'<ds:SignedInfo xmlns:ds="{NS_DS}"><ds:CanonicalizationMethod Algorithm="http://www.w3.org/2001/10/xml-exc-c14n#"></ds:CanonicalizationMethod>'
          f'<ds:SignatureMethod Algorithm="{sm}"></ds:SignatureMethod><ds:Reference URI="#{ref_id}"><ds:Transforms>'
          f'<ds:Transform Algorithm="http://www.w3.org/2000/09/xmldsig#enveloped-signature"></ds:Transform>'
          f'<ds:Transform Algorithm="http://www.w3.org/2001/10/xml-exc-c14n#"></ds:Transform></ds:Transforms>'
          f'<ds:DigestMethod Algorithm="{dm}"></ds:DigestMethod><ds:DigestValue>{digest}</ds:DigestValue></ds:Reference></ds:SignedInfo>')
    sv = sign_value(si.encode(), key, sha1)
    return f'<ds:Signature xmlns:ds="{NS_DS}">{si}<ds:SignatureValue>{sv}</ds:SignatureValue></ds:Signature>'


def assertion(aid, m, req_id, acs, sp, now):
    exp = now + datetime.timedelta(minutes=-10 if m.get("expired") else 5)
    issuer = m.get("issuer", ENTITY)
    nameid = m.get("nameid", "user@lotus.test")
    fmt = m.get("nameid_format", "urn:oasis:names:tc:SAML:1.1:nameid-format:emailAddress")
    attrs = ""
    if m.get("email_attr"):
        attrs = "<saml:AttributeStatement>" + "".join(
            f'<saml:Attribute Name="{esc_a(k)}"><saml:AttributeValue>{esc_t(v)}</saml:AttributeValue></saml:Attribute>' for k, v in m["email_attr"].items()) + "</saml:AttributeStatement>"
    head = f'<saml:Assertion xmlns:saml="{NS_A}" ID="{aid}" IssueInstant="{ts(now)}" Version="2.0"><saml:Issuer>{esc_t(issuer)}</saml:Issuer>'
    body = (f'<saml:Subject><saml:NameID Format="{fmt}">{esc_t(nameid)}</saml:NameID><saml:SubjectConfirmation Method="urn:oasis:names:tc:SAML:2.0:cm:bearer">'
            f'<saml:SubjectConfirmationData InResponseTo="{esc_a(m.get("in_response_to", req_id))}" NotOnOrAfter="{ts(exp)}" Recipient="{esc_a(m.get("recipient", acs))}">'
            f'</saml:SubjectConfirmationData></saml:SubjectConfirmation></saml:Subject>'
            f'<saml:Conditions NotBefore="{ts(now - datetime.timedelta(minutes=1))}" NotOnOrAfter="{ts(exp)}"><saml:AudienceRestriction>'
            f'<saml:Audience>{esc_t(m.get("audience", sp))}</saml:Audience></saml:AudienceRestriction></saml:Conditions>'
            f'<saml:AuthnStatement AuthnInstant="{ts(now)}" SessionIndex="{aid}"><saml:AuthnContext><saml:AuthnContextClassRef>'
            f'urn:oasis:names:tc:SAML:2.0:ac:classes:PasswordProtectedTransport</saml:AuthnContextClassRef></saml:AuthnContext></saml:AuthnStatement>{attrs}</saml:Assertion>')
    return head, body


def response(req_id, acs, sp):
    m = json.load(open(f("mode.json"), encoding="utf-8")) if os.path.exists(f("mode.json")) else {}
    now = datetime.datetime.now(datetime.timezone.utc).replace(microsecond=0)
    rid, aid = "_r" + secrets.token_hex(16), "_a" + secrets.token_hex(16)
    head, body = assertion(aid, m, req_id, acs, sp, now)
    sign = m.get("sign", "assertion")
    if sign in ("assertion", "other-key"):
        sig = signature(aid, head + body, "other" if sign == "other-key" else "idp", m.get("sha1", False))
        a = head + sig + body
    else:
        a = head + body
    if m.get("tamper"):
        a = a.replace(esc_t(m.get("nameid", "user@lotus.test")), "admin@lotus.test")
    if m.get("wrap"):
        # XSW: assertion đã ký nằm trong Extensions, assertion giả (không ký) ở vị trí thường.
        fake_h, fake_b = assertion("_evil" + secrets.token_hex(4), dict(m, nameid="admin@lotus.test"), req_id, acs, sp, now)
        a = f'<samlp:Extensions>{a}</samlp:Extensions>'.replace("<samlp:Extensions>", f'<samlp:Extensions xmlns:samlp="{NS_P}">', 1) + fake_h + fake_b
    if m.get("encrypted"):
        a = f'<saml:EncryptedAssertion xmlns:saml="{NS_A}"><xenc:EncryptedData xmlns:xenc="http://www.w3.org/2001/04/xmlenc#"></xenc:EncryptedData></saml:EncryptedAssertion>'
    status = m.get("status", "urn:oasis:names:tc:SAML:2.0:status:Success")
    rhead = (f'<samlp:Response xmlns:samlp="{NS_P}" Destination="{esc_a(acs)}" ID="{rid}" InResponseTo="{esc_a(m.get("in_response_to", req_id))}" '
             f'IssueInstant="{ts(now)}" Version="2.0"><saml:Issuer xmlns:saml="{NS_A}">{esc_t(m.get("issuer", ENTITY))}</saml:Issuer>')
    rbody = f'<samlp:Status><samlp:StatusCode Value="{status}"></samlp:StatusCode></samlp:Status>{a if status.endswith("Success") else ""}</samlp:Response>'
    if sign == "response":
        return rhead + signature(rid, rhead + rbody) + rbody
    return rhead + rbody


def metadata():
    return (f'<md:EntityDescriptor xmlns:md="urn:oasis:names:tc:SAML:2.0:metadata" entityID="{ENTITY}"><md:IDPSSODescriptor protocolSupportEnumeration="{NS_P}">'
            f'<md:KeyDescriptor use="signing"><ds:KeyInfo xmlns:ds="{NS_DS}"><ds:X509Data><ds:X509Certificate>{CERT_B64}</ds:X509Certificate></ds:X509Data></ds:KeyInfo></md:KeyDescriptor>'
            f'<md:SingleSignOnService Binding="urn:oasis:names:tc:SAML:2.0:bindings:HTTP-Redirect" Location="http://127.0.0.1:{PORT}/sso"/>'
            f'</md:IDPSSODescriptor></md:EntityDescriptor>')


class H(http.server.BaseHTTPRequestHandler):
    def log_message(self, *a):
        pass

    def send(self, code, body, ctype="text/html; charset=utf-8"):
        b = body.encode()
        self.send_response(code)
        self.send_header("Content-Type", ctype)
        self.send_header("Content-Length", str(len(b)))
        self.end_headers()
        self.wfile.write(b)

    def do_GET(self):
        u = urllib.parse.urlparse(self.path)
        q = urllib.parse.parse_qs(u.query)
        if u.path == "/metadata":
            return self.send(200, metadata(), "application/samlmetadata+xml")
        if u.path != "/sso" or "SAMLRequest" not in q:
            return self.send(404, "not found")
        xml = zlib.decompress(base64.b64decode(q["SAMLRequest"][0]), -15).decode()
        req_id = re.search(r' ID="([^"]+)"', xml).group(1)
        acs = html.unescape(re.search(r'AssertionConsumerServiceURL="([^"]+)"', xml).group(1))
        sp = html.unescape(re.search(r"<saml:Issuer>([^<]+)</saml:Issuer>", xml).group(1))
        relay = q.get("RelayState", [""])[0]
        with open(f("requests.jsonl"), "a", encoding="utf-8") as fh:
            fh.write(json.dumps({"id": req_id, "acs": acs, "sp": sp, "relay": relay, "xml": xml}) + "\n")
        m = json.load(open(f("mode.json"), encoding="utf-8")) if os.path.exists(f("mode.json")) else {}
        if m.get("drop"):
            return self.send(200, "<html><body>IdP giả: không trả lời</body></html>")
        resp = base64.b64encode(response(req_id, acs, sp).encode()).decode()
        page = (f'<html><body onload="document.forms[0].submit()"><form method="post" action="{html.escape(acs)}">'
                f'<input type="hidden" name="SAMLResponse" value="{resp}"/><input type="hidden" name="RelayState" value="{html.escape(relay)}"/>'
                f'<noscript><button>Tiếp tục</button></noscript></form></body></html>')
        return self.send(200, page)


class S(socketserver.ThreadingTCPServer):
    allow_reuse_address = True
    daemon_threads = True


print(f"fake SAML on {PORT}", flush=True)
S(("127.0.0.1", PORT), H).serve_forever()
