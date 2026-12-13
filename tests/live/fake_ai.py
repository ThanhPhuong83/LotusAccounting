# Máy chủ AI giả cho kiểm thử quản trị AI (183): Claude Messages API (/v1/messages) và chuẩn OpenAI (/v1/chat/completions).
# Chạy: python -I tests/live/fake_ai.py <cổng> <khoá> <tệp ghi yêu cầu .jsonl>
# - Sai khoá → 401. Mô hình "loi-500" → 500.
# - Câu hỏi có chữ "tài khoản" và có công cụ → gọi find_accounts {query: "131"}; nhận kết quả công cụ → trả lời kèm số dòng tìm được.
# - (185) Câu hỏi có "công nợ" → gọi partner_balances {account: "131", partner_query: [ĐT:…] đầu tiên trong câu nếu có} khi công cụ được gửi,
#   hoặc kể cả khi không được gửi nếu câu có chữ "ép" (thử chặn phía máy chủ); nhận kết quả → trả lời "Lớn nhất: <[ĐT:…] đầu tiên> (<n> dòng)" / "Lỗi công cụ: …".
# - (186, chỉ Claude) Câu có "quy chế" / "định mức" và có công cụ knowledge_search → gọi knowledge_search {query: câu hỏi}; nhận kết quả →
#   "Theo [Nguồn: <tài liệu đầu>] đoạn <n>" / "Không thấy trong kho kiến thức.".
# - Còn lại → trả lời "OK". Token cố định: Claude 100 / 20, OpenAI 80 / 15.
import json, re, sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

PORT, KEY, LOG = int(sys.argv[1]), sys.argv[2], sys.argv[3]


def texts(content):
    if isinstance(content, str):
        return content
    return " ".join(b.get("text", "") for b in content or [] if isinstance(b, dict) and b.get("type") == "text")


def debt_call(tools, text):
    names = [t.get("name") or (t.get("function") or {}).get("name") for t in tools or []]
    if "công nợ" not in text.lower() or not ("partner_balances" in names or "ép" in text):
        return None
    args = {"account": "131"}
    m = re.search(r"\[ĐT:[^\]]+\]", text)
    if m:
        args["partner_query"] = m.group(0)
    return args


def debt_answer(c, is_error):
    if is_error or not c.startswith("{"):
        return "Lỗi công cụ: " + c
    d = json.loads(c)
    m = re.search(r"\[ĐT:[^\]]+\]", c)
    return f"Lớn nhất: {m.group(0) if m else '?'} ({d.get('partners_with_balance')} dòng)"


def kb_call(tools, text):
    names = [t.get("name") for t in tools or []]
    t = text.lower()
    if "knowledge_search" in names and ("quy chế" in t or "định mức" in t):
        return {"query": text}
    return None


class H(BaseHTTPRequestHandler):
    def log_message(self, *a):
        pass

    def send(self, code, obj):
        body = json.dumps(obj, ensure_ascii=False).encode()
        self.send_response(code)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_POST(self):
        n = int(self.headers.get("Content-Length") or 0)
        req = json.loads(self.rfile.read(n) or b"{}")
        path = self.path.split("?")[0]
        with open(LOG, "a", encoding="utf-8") as f:
            f.write(json.dumps({"path": path, "auth": self.headers.get("x-api-key") or self.headers.get("Authorization"), "body": req}, ensure_ascii=False) + "\n")
        if path.endswith("/v1/messages"):
            self.anthropic(req)
        elif path.endswith("/chat/completions"):
            self.openai(req)
        else:
            self.send(404, {"error": {"message": "không có"}})

    def anthropic(self, req):
        # Thư viện Claude .NET 13 gửi khoá qua Authorization: Bearer; bản khác dùng x-api-key — nhận cả hai.
        if self.headers.get("x-api-key") != KEY and self.headers.get("Authorization") != "Bearer " + KEY:
            return self.send(401, {"type": "error", "error": {"type": "authentication_error", "message": "invalid x-api-key"}})
        if req.get("model") == "loi-500":
            return self.send(500, {"type": "error", "error": {"type": "api_error", "message": "boom"}})
        msgs = req.get("messages", [])
        last = msgs[-1] if msgs else {}
        results = [b for b in (last.get("content") or []) if isinstance(b, dict) and b.get("type") == "tool_result"]
        prev = msgs[-2] if len(msgs) >= 2 else {}
        prev_tool = next((b.get("name") for b in (prev.get("content") or []) if isinstance(b, dict) and b.get("type") == "tool_use"), None)
        if results and prev_tool == "knowledge_search":
            d = json.loads(results[0].get("content") or "{}")
            r = d.get("results") or []
            txt = f"Theo [Nguồn: {r[0]['source']}] đoạn {r[0]['part']}" if r else "Không thấy trong kho kiến thức."
            content, stop = [{"type": "text", "text": txt}], "end_turn"
        elif results and prev_tool == "partner_balances":
            c = results[0].get("content")
            content, stop = [{"type": "text", "text": debt_answer(c if isinstance(c, str) else json.dumps(c), results[0].get("is_error"))}], "end_turn"
        elif results:
            c = results[0].get("content")
            rows = len(json.loads(c)) if isinstance(c, str) and c.startswith("[") else -1
            content, stop = [{"type": "text", "text": f"Tìm được {rows} tài khoản 131."}], "end_turn"
        elif (args := kb_call(req.get("tools"), texts(last.get("content")))) is not None:
            content, stop = [{"type": "tool_use", "id": "toolu_fake3", "name": "knowledge_search", "input": args}], "tool_use"
        elif (args := debt_call(req.get("tools"), texts(last.get("content")))) is not None:
            content, stop = [{"type": "tool_use", "id": "toolu_fake2", "name": "partner_balances", "input": args}], "tool_use"
        elif req.get("tools") and "tài khoản" in texts(last.get("content")):
            content, stop = [{"type": "text", "text": "Để tra."}, {"type": "tool_use", "id": "toolu_fake1", "name": "find_accounts", "input": {"query": "131"}}], "tool_use"
        else:
            content, stop = [{"type": "text", "text": "OK"}], "end_turn"
        self.send(200, {"id": "msg_fake", "type": "message", "role": "assistant", "model": req.get("model"), "content": content,
                        "stop_reason": stop, "stop_sequence": None,
                        "usage": {"input_tokens": 100, "output_tokens": 20, "cache_creation_input_tokens": 0, "cache_read_input_tokens": 0}})

    def openai(self, req):
        if self.headers.get("Authorization") != "Bearer " + KEY:
            return self.send(401, {"error": {"message": "Incorrect API key provided", "type": "invalid_request_error"}})
        msgs = req.get("messages", [])
        last = msgs[-1] if msgs else {}
        if last.get("role") == "tool" and last.get("tool_call_id") == "call_fake2":
            msg, finish = {"role": "assistant", "content": debt_answer(last.get("content") or "", False)}, "stop"
        elif last.get("role") == "tool":
            c = last.get("content") or ""
            rows = len(json.loads(c)) if c.startswith("[") else -1
            msg, finish = {"role": "assistant", "content": f"Tìm được {rows} tài khoản 131."}, "stop"
        elif req.get("tools") and "tài khoản" in (last.get("content") or ""):
            msg = {"role": "assistant", "content": None,
                   "tool_calls": [{"id": "call_fake1", "type": "function", "function": {"name": "find_accounts", "arguments": json.dumps({"query": "131"})}}]}
            finish = "tool_calls"
        elif last.get("role") == "user" and (args := debt_call(req.get("tools"), last.get("content") or "")) is not None:
            msg = {"role": "assistant", "content": None,
                   "tool_calls": [{"id": "call_fake2", "type": "function", "function": {"name": "partner_balances", "arguments": json.dumps(args, ensure_ascii=False)}}]}
            finish = "tool_calls"
        else:
            msg, finish = {"role": "assistant", "content": "OK"}, "stop"
        self.send(200, {"id": "chatcmpl-fake", "object": "chat.completion", "model": req.get("model"),
                        "choices": [{"index": 0, "message": msg, "finish_reason": finish}],
                        "usage": {"prompt_tokens": 80, "completion_tokens": 15, "total_tokens": 95}})


print(f"fake AI on {PORT}", flush=True)
ThreadingHTTPServer(("127.0.0.1", PORT), H).serve_forever()
