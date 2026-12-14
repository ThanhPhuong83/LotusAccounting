# Bên nhận webhook giả để thử (208): ghi mỗi yêu cầu (đường dẫn, tiêu đề X-Erp-*, thân JSON) thành một tệp .json trong thư mục OUT.
# /fail → 500; còn lại 200 {"ok": true}. Chạy: python -I fake_hook.py <thư mục> <cổng>
import json, os, sys, threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
OUT = sys.argv[1]
PORT = int(sys.argv[2]) if len(sys.argv) > 2 else 2570
lock = threading.Lock()
n = [0]

class H(BaseHTTPRequestHandler):
    def log_message(self, *a):
        pass

    def do_POST(self):
        raw = self.rfile.read(int(self.headers.get("Content-Length") or 0))
        with lock:
            n[0] += 1
            rec = {"path": self.path, "event": self.headers.get("X-Erp-Event"), "delivery": self.headers.get("X-Erp-Delivery"),
                   "timestamp": self.headers.get("X-Erp-Timestamp"), "signature": self.headers.get("X-Erp-Signature"), "raw": raw.decode("utf-8")}
            json.dump(rec, open(os.path.join(OUT, f"{n[0]:04d}.json"), "w", encoding="utf-8"), ensure_ascii=False)
        out, code = (b'{"error":"down"}', 500) if self.path.startswith("/fail") else (b'{"ok":true}', 200)
        self.send_response(code)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(out)))
        self.end_headers()
        self.wfile.write(out)

ThreadingHTTPServer(("127.0.0.1", PORT), H).serve_forever()
