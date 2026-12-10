# Máy chủ S3 giả lập (path-style) cho kiểm thử lưu tệp đính kèm lên S3 (t132): PUT / GET / DELETE đối tượng, ListObjectsV2 (phân trang FAKE_S3_PAGE).
# Kiểm mỗi yêu cầu có Authorization AWS4-HMAC-SHA256 và x-amz-content-sha256 khớp nội dung gửi. Chạy: python tests/live/fake_s3.py <thư mục> <cổng>
import datetime, hashlib, http.server, os, socketserver, sys, urllib.parse
from xml.sax.saxutils import escape

ROOT = os.path.abspath(sys.argv[1]); PORT = int(sys.argv[2]) if len(sys.argv) > 2 else 9333
PAGE = int(os.environ.get("FAKE_S3_PAGE", "1000"))
os.makedirs(ROOT, exist_ok=True)


class H(http.server.BaseHTTPRequestHandler):
    def log_message(self, *a): pass

    def send(self, code, body=b"", ctype="application/xml"):
        self.send_response(code); self.send_header("Content-Type", ctype); self.send_header("Content-Length", str(len(body))); self.end_headers()
        if body: self.wfile.write(body)

    def auth_ok(self, body):
        a = self.headers.get("Authorization", "")
        h = self.headers.get("x-amz-content-sha256", "")
        if not a.startswith("AWS4-HMAC-SHA256 Credential=") or "SignedHeaders=" not in a or "Signature=" not in a:
            self.send(403, b"<Error><Code>AccessDenied</Code><Message>no sigv4</Message></Error>"); return False
        if h != hashlib.sha256(body).hexdigest():
            self.send(400, b"<Error><Code>XAmzContentSHA256Mismatch</Code></Error>"); return False
        return True

    def parts(self):
        u = urllib.parse.urlsplit(self.path)
        segs = urllib.parse.unquote(u.path).lstrip("/").split("/", 1)
        return segs[0], (segs[1] if len(segs) > 1 else ""), urllib.parse.parse_qs(u.query)

    def file(self, bucket, key):
        p = os.path.abspath(os.path.join(ROOT, bucket, key))
        assert p.startswith(ROOT)
        return p

    def do_PUT(self):
        body = self.rfile.read(int(self.headers.get("Content-Length", "0")))
        if not self.auth_ok(body): return
        b, k, _ = self.parts(); p = self.file(b, k)
        os.makedirs(os.path.dirname(p), exist_ok=True)
        open(p, "wb").write(body)
        self.send(200)

    def do_DELETE(self):
        if not self.auth_ok(b""): return
        b, k, _ = self.parts(); p = self.file(b, k)
        if os.path.exists(p): os.remove(p)
        self.send(204)

    def do_GET(self):
        if not self.auth_ok(b""): return
        b, k, q = self.parts()
        if k == "" and q.get("list-type") == ["2"]:
            prefix = q.get("prefix", [""])[0]; start = int(q.get("continuation-token", ["0"])[0])
            keys = []
            for dp, _, fs in os.walk(os.path.join(ROOT, b)):
                for f in fs:
                    key = os.path.relpath(os.path.join(dp, f), os.path.join(ROOT, b)).replace(os.sep, "/")
                    if key.startswith(prefix): keys.append(key)
            keys.sort(); page = keys[start:start + PAGE]; more = start + PAGE < len(keys)
            items = "".join(f"<Contents><Key>{escape(x)}</Key><LastModified>"
                            f"{datetime.datetime.fromtimestamp(os.path.getmtime(os.path.join(ROOT, b, x)), datetime.timezone.utc).strftime('%Y-%m-%dT%H:%M:%S.000Z')}"
                            f"</LastModified><Size>{os.path.getsize(os.path.join(ROOT, b, x))}</Size></Contents>" for x in page)
            xml = ('<?xml version="1.0" encoding="UTF-8"?><ListBucketResult xmlns="http://s3.amazonaws.com/doc/2006-03-01/">'
                   f"<Name>{b}</Name><Prefix>{escape(prefix)}</Prefix><KeyCount>{len(page)}</KeyCount><IsTruncated>{'true' if more else 'false'}</IsTruncated>"
                   + (f"<NextContinuationToken>{start + PAGE}</NextContinuationToken>" if more else "") + items + "</ListBucketResult>")
            return self.send(200, xml.encode())
        p = self.file(b, k)
        if not os.path.exists(p): return self.send(404, b"<Error><Code>NoSuchKey</Code></Error>")
        self.send(200, open(p, "rb").read(), "application/octet-stream")


class S(socketserver.ThreadingMixIn, http.server.HTTPServer):
    daemon_threads = True


print(f"fake s3 {ROOT} :{PORT}", flush=True)
S(("127.0.0.1", PORT), H).serve_forever()
