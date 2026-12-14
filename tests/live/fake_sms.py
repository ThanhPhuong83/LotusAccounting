# Nhà cung cấp SMS / Zalo ZNS giả để thử (206): ghi mỗi yêu cầu (đường dẫn, tiêu đề xác thực, thân JSON) thành một tệp .json trong thư mục OUT.
# /sms: số kết thúc 999 → 500, còn lại 200 {"id": "sms-N"}. /zns: số kết thúc 999 → {"error": -124}, còn lại {"error": 0, "data": {"msg_id": "zns-N"}}.
# Chạy: python -I fake_sms.py <thư mục> <cổng>
import json, os, sys, threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
OUT = sys.argv[1]
PORT = int(sys.argv[2]) if len(sys.argv) > 2 else 2560
lock = threading.Lock()
n = [0]

class H(BaseHTTPRequestHandler):
    def log_message(self, *a):
        pass

    def do_POST(self):
        body = self.rfile.read(int(self.headers.get("Content-Length") or 0))
        try:
            data = json.loads(body)
        except Exception:
            data = None
        with lock:
            n[0] += 1
            k = n[0]
            rec = {"path": self.path, "authorization": self.headers.get("Authorization"), "access_token": self.headers.get("access_token"),
                   "x_api_key": self.headers.get("X-Api-Key"), "body": data}
            json.dump(rec, open(os.path.join(OUT, f"{k:04d}.json"), "w", encoding="utf-8"), ensure_ascii=False)
        phone = str((data or {}).get("to") or (data or {}).get("phone") or "")
        if self.path.startswith("/zns"):
            out = {"error": -124, "message": "Invalid phone"} if phone.endswith("999") else {"error": 0, "message": "Success", "data": {"msg_id": f"zns-{k}"}}
            code = 200
        else:
            out, code = ({"error": "rejected"}, 500) if phone.endswith("999") else ({"id": f"sms-{k}"}, 200)
        raw = json.dumps(out).encode()
        self.send_response(code)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(raw)))
        self.end_headers()
        self.wfile.write(raw)

ThreadingHTTPServer(("127.0.0.1", PORT), H).serve_forever()
