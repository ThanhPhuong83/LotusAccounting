# Nhà cung cấp OpenID Connect giả cho kiểm thử SSO (190) — chỉ thư viện chuẩn Python (RSA tự sinh khoá, ký RS256 PKCS#1 v1.5).
# Chạy: python -I tests/live/fake_oidc.py <cổng> <tệp điều khiển .json> <tệp ghi .jsonl>
# Tệp điều khiển (đọc lại mỗi yêu cầu): {"client_id", "client_secret", "claims": {...}, "mode": null | "deny" | "bad_sig" | "wrong_aud" | "wrong_iss"
#   | "expired" | "bad_nonce" | "token_error" | "no_id_token"}. /authorize tự đồng ý (không có trang đăng nhập) và trả về redirect_uri kèm code + state.
# /token kiểm client_id / client_secret / redirect_uri / PKCE S256 (code_verifier) — sai thì 400.
import base64, hashlib, json, os, secrets, sys, time, urllib.parse
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

PORT, CTRL, LOG = int(sys.argv[1]), sys.argv[2], sys.argv[3]
ISS = f"http://127.0.0.1:{PORT}"


def b64u(b):
    return base64.urlsafe_b64encode(b).rstrip(b"=").decode()


def int_bytes(n):
    return n.to_bytes((n.bit_length() + 7) // 8, "big")


def is_probable_prime(n, k=40):
    if n < 2:
        return False
    for p in (2, 3, 5, 7, 11, 13, 17, 19, 23, 29, 31, 37):
        if n % p == 0:
            return n == p
    d, r = n - 1, 0
    while d % 2 == 0:
        d //= 2
        r += 1
    for _ in range(k):
        a = secrets.randbelow(n - 3) + 2
        x = pow(a, d, n)
        if x in (1, n - 1):
            continue
        for _ in range(r - 1):
            x = pow(x, 2, n)
            if x == n - 1:
                break
        else:
            return False
    return True


def gen_prime(bits):
    while True:
        c = secrets.randbits(bits) | (1 << (bits - 1)) | (1 << (bits - 2)) | 1
        if is_probable_prime(c):
            return c


def gen_key(bits=2048):
    e = 65537
    while True:
        p, q = gen_prime(bits // 2), gen_prime(bits // 2)
        if p == q:
            continue
        phi = (p - 1) * (q - 1)
        if phi % e == 0:
            continue
        n = p * q
        if n.bit_length() == bits:
            return n, e, pow(e, -1, phi)


DIGEST_INFO = bytes.fromhex("3031300d060960864801650304020105000420")


def sign_rs256(key, msg):
    n, _, d = key
    k = (n.bit_length() + 7) // 8
    t = DIGEST_INFO + hashlib.sha256(msg).digest()
    em = b"\x00\x01" + b"\xff" * (k - len(t) - 3) + b"\x00" + t
    return pow(int.from_bytes(em, "big"), d, n).to_bytes(k, "big")


KEY = gen_key()
OTHER = gen_key()          # khoá lạ (bad_sig): chữ ký không khớp JWKS
KID = "k1"
CODES = {}


def jwt(key, kid, claims):
    h = b64u(json.dumps({"alg": "RS256", "typ": "JWT", "kid": kid}).encode())
    p = b64u(json.dumps(claims, ensure_ascii=False).encode())
    return f"{h}.{p}.{b64u(sign_rs256(key, f'{h}.{p}'.encode()))}"


def ctrl():
    with open(CTRL, encoding="utf-8") as f:
        return json.load(f)


def log(rec):
    with open(LOG, "a", encoding="utf-8") as f:
        f.write(json.dumps(rec, ensure_ascii=False) + "\n")


class H(BaseHTTPRequestHandler):
    def log_message(self, *a):
        pass

    def send(self, code, obj=None, headers=None):
        body = json.dumps(obj).encode() if obj is not None else b""
        self.send_response(code)
        for k, v in (headers or {}).items():
            self.send_header(k, v)
        if obj is not None:
            self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        u = urllib.parse.urlparse(self.path)
        q = dict(urllib.parse.parse_qsl(u.query))
        if u.path == "/.well-known/openid-configuration":
            return self.send(200, {"issuer": ISS, "authorization_endpoint": ISS + "/authorize", "token_endpoint": ISS + "/token",
                                   "jwks_uri": ISS + "/jwks", "end_session_endpoint": ISS + "/logout", "response_types_supported": ["code"], "subject_types_supported": ["public"],
                                   "id_token_signing_alg_values_supported": ["RS256"]})
        if u.path == "/jwks":
            n, e, _ = KEY
            return self.send(200, {"keys": [{"kty": "RSA", "use": "sig", "alg": "RS256", "kid": KID, "n": b64u(int_bytes(n)), "e": b64u(int_bytes(e))}]})
        if u.path == "/authorize":
            c = ctrl()
            log({"op": "authorize", "q": q})
            sep = "&" if "?" in q.get("redirect_uri", "") else "?"
            if c.get("mode") == "deny":
                loc = q["redirect_uri"] + sep + urllib.parse.urlencode({"error": "access_denied", "state": q.get("state", "")})
            else:
                code = secrets.token_urlsafe(24)
                CODES[code] = {"client_id": q.get("client_id"), "redirect_uri": q.get("redirect_uri"), "nonce": q.get("nonce"),
                               "challenge": q.get("code_challenge"), "method": q.get("code_challenge_method"), "claims": c.get("claims", {}), "mode": c.get("mode")}
                loc = q["redirect_uri"] + sep + urllib.parse.urlencode({"code": code, "state": q.get("state", "")})
            return self.send(302, None, {"Location": loc})
        if u.path == "/logout":
            # Đăng xuất phía nhà cung cấp (RP-Initiated Logout): ghi lại rồi quay về post_logout_redirect_uri.
            log({"op": "logout", "q": q})
            return self.send(302, None, {"Location": q.get("post_logout_redirect_uri") or ISS})
        self.send(404, {"error": "not_found"})

    def do_POST(self):
        u = urllib.parse.urlparse(self.path)
        n = int(self.headers.get("Content-Length") or 0)
        form = dict(urllib.parse.parse_qsl(self.rfile.read(n).decode()))
        if u.path != "/token":
            return self.send(404, {"error": "not_found"})
        c = ctrl()
        log({"op": "token", "form": {k: (v if k != "client_secret" else "***") for k, v in form.items()}})
        rec = CODES.pop(form.get("code", ""), None)
        if rec is None:
            return self.send(400, {"error": "invalid_grant"})
        if form.get("client_id") != c["client_id"] or form.get("client_secret") != c["client_secret"] or rec["mode"] == "token_error":
            return self.send(400, {"error": "invalid_client"})
        if form.get("redirect_uri") != rec["redirect_uri"]:
            return self.send(400, {"error": "invalid_grant", "error_description": "redirect_uri"})
        if rec["method"] != "S256" or b64u(hashlib.sha256(form.get("code_verifier", "").encode()).digest()) != rec["challenge"]:
            return self.send(400, {"error": "invalid_grant", "error_description": "pkce"})
        if rec["mode"] == "no_id_token":
            return self.send(200, {"access_token": "x", "token_type": "Bearer"})
        now = int(time.time())
        claims = {"iss": ISS, "aud": rec["client_id"], "iat": now, "nbf": now - 5, "exp": now + 300, "nonce": rec["nonce"]}
        claims.update(rec["claims"])
        mode = rec["mode"]
        if mode == "wrong_aud":
            claims["aud"] = "someone-else"
        if mode == "wrong_iss":
            claims["iss"] = "http://evil.example"
        if mode == "expired":
            claims["iat"], claims["nbf"], claims["exp"] = now - 1200, now - 1200, now - 600
        if mode == "bad_nonce":
            claims["nonce"] = "other-nonce"
        token = jwt(OTHER if mode == "bad_sig" else KEY, KID, claims)
        self.send(200, {"access_token": "x", "token_type": "Bearer", "expires_in": 300, "id_token": token})


print(f"fake OIDC on {PORT}", flush=True)
ThreadingHTTPServer(("127.0.0.1", PORT), H).serve_forever()
