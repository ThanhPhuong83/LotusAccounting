# Máy chủ AI giả cho kiểm thử quản trị AI (183): Claude Messages API (/v1/messages) và chuẩn OpenAI (/v1/chat/completions).
# Chạy: python -I tests/live/fake_ai.py <cổng> <khoá> <tệp ghi yêu cầu .jsonl>
# - Sai khoá → 401. Mô hình "loi-500" → 500.
# - Câu hỏi có chữ "tài khoản" và có công cụ → gọi find_accounts {query: "131"}; nhận kết quả công cụ → trả lời kèm số dòng tìm được.
# - (185) Câu hỏi có "công nợ" → gọi partner_balances {account: "131", partner_query: [ĐT:…] đầu tiên trong câu nếu có} khi công cụ được gửi,
#   hoặc kể cả khi không được gửi nếu câu có chữ "ép" (thử chặn phía máy chủ); nhận kết quả → trả lời "Lớn nhất: <[ĐT:…] đầu tiên> (<n> dòng)" / "Lỗi công cụ: …".
# - (186, chỉ Claude) Câu có "quy chế" / "định mức" và có công cụ knowledge_search → gọi knowledge_search {query: câu hỏi}; nhận kết quả →
#   "Theo [Nguồn: <tài liệu đầu>] đoạn <n>" / "Không thấy trong kho kiến thức.".
# - Còn lại → trả lời "OK". Token cố định: Claude 100 / 20, OpenAI 80 / 15.
# - (187) Yêu cầu "stream": true → trả SSE đúng khuôn từng chuẩn (Claude: message_start / content_block_* / message_delta / message_stop + ping;
#   OpenAI: chat.completion.chunk, tool_calls theo index, đoạn usage cuối khi stream_options.include_usage, [DONE]); chữ chia theo từ.
#   Câu có "chậm" → trả lời dài 40 đoạn, mỗi đoạn cách 0,25 giây (thử nút Dừng); có [ĐT:…] trong câu thì chèn vào và cắt đôi mã giữa hai đoạn.
#   Câu có "suy nghĩ" (chỉ Claude) → khối thinking chữ ký "sig-abc" + gọi find_accounts; lượt sau kiểm khối thinking gửi lại còn chữ ký
#   → "Chữ ký giữ nguyên." / "Mất chữ ký.". Người dùng ngắt giữa chừng → ghi {"aborted": true} vào tệp ghi.
# - (218, chỉ Claude) Câu có "LẬP:" + JSON → gọi propose_voucher với JSON đó khi công cụ được gửi (hoặc kể cả khi không, nếu câu có "ép");
#   nhận kết quả → "Đề xuất #<action_id> chờ duyệt." / "Lỗi đề xuất: <nội dung>".
# - (219, chỉ Claude) Câu có "GỌI <tên công cụ>: {json}" → gọi đúng công cụ đó (khi được gửi, hoặc khi câu có "ép"); kết quả không phải đề xuất (get_voucher)
#   → "Đọc: <nội dung>". (233) Cùng cách cho công cụ CRM crm_pipeline / crm_forecast / crm_targets / crm_customer_overview / crm_service_queue.
import json, re, sys, time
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


def slow_chunks(text):
    m = re.search(r"\[ĐT:[^\]]+\]", text)
    out = []
    for i in range(1, 41):
        out.append(f"Đoạn {i}. ")
        if i == 3 and m:
            code = m.group(0)
            out += ["Khách " + code[:5], code[5:] + " đáng chú ý. "]
    return out


def words(text):
    return re.findall(r"\S+\s*", text) or [text]


AGENT_TOOLS = {"propose_voucher", "propose_voucher_update", "propose_trade_invoice", "propose_trade_update", "propose_order", "propose_order_update", "propose_partner", "propose_item", "get_voucher",
               # (233) công cụ CRM chỉ đọc gọi bằng "GỌI …" → "Đọc: <kết quả>" / "Lỗi đề xuất: <lỗi>"
               "crm_pipeline", "crm_forecast", "crm_targets", "crm_customer_overview", "crm_service_queue",
               # (234) đề xuất CRM
               "propose_crm_activity", "propose_crm_case", "propose_crm_opportunity_stage", "propose_crm_case_update", "propose_crm_lead",
               # (238) chuyển khách tiềm năng
               "propose_crm_lead_convert"}


def agent_call(tools, text):
    """Trả (tên công cụ, tham số) hoặc None."""
    names = [t.get("name") for t in tools or []]
    m = re.search(r"GỌI (\w+):", text)
    name, i = (m.group(1), m.end()) if m else ("propose_voucher", text.find("LẬP:") + 4)
    if (not m and i < 4) or not (name in names or "ép" in text):
        return None
    return name, json.loads(text[i:].strip())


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

    def sse(self, events, delay=0.0):
        """events: list (tên sự kiện hoặc None, dict | chuỗi). Trả False nếu người dùng ngắt."""
        self.send_response(200)
        self.send_header("Content-Type", "text/event-stream")
        self.send_header("Cache-Control", "no-cache")
        self.end_headers()
        try:
            for name, data in events:
                payload = data if isinstance(data, str) else json.dumps(data, ensure_ascii=False)
                self.wfile.write(((f"event: {name}\n" if name else "") + f"data: {payload}\n\n").encode())
                self.wfile.flush()
                if delay and isinstance(data, dict) and data.get("type") == "content_block_delta" or delay and name is None and payload != "[DONE]":
                    time.sleep(delay)
            return True
        except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
            with open(LOG, "a", encoding="utf-8") as f:
                f.write(json.dumps({"aborted": True}) + "\n")
            return False

    def anthropic_stream(self, req, content, stop, chunks=None, delay=0.0):
        ev = [("message_start", {"type": "message_start", "message": {"id": "msg_fake", "type": "message", "role": "assistant", "model": req.get("model"),
              "content": [], "stop_reason": None, "stop_sequence": None, "usage": {"input_tokens": 100, "output_tokens": 1}}}), ("ping", {"type": "ping"})]
        for i, b in enumerate(content):
            t = b["type"]
            if t == "text":
                ev.append(("content_block_start", {"type": "content_block_start", "index": i, "content_block": {"type": "text", "text": ""}}))
                for w in (chunks or words(b["text"])):
                    ev.append(("content_block_delta", {"type": "content_block_delta", "index": i, "delta": {"type": "text_delta", "text": w}}))
            elif t == "thinking":
                ev.append(("content_block_start", {"type": "content_block_start", "index": i, "content_block": {"type": "thinking", "thinking": "", "signature": ""}}))
                ev.append(("content_block_delta", {"type": "content_block_delta", "index": i, "delta": {"type": "thinking_delta", "thinking": b["thinking"]}}))
                ev.append(("content_block_delta", {"type": "content_block_delta", "index": i, "delta": {"type": "signature_delta", "signature": b["signature"]}}))
            elif t == "tool_use":
                ev.append(("content_block_start", {"type": "content_block_start", "index": i, "content_block": {"type": "tool_use", "id": b["id"], "name": b["name"], "input": {}}}))
                js = json.dumps(b["input"], ensure_ascii=False)
                for part in (js[: len(js) // 2], js[len(js) // 2:]):
                    ev.append(("content_block_delta", {"type": "content_block_delta", "index": i, "delta": {"type": "input_json_delta", "partial_json": part}}))
            ev.append(("content_block_stop", {"type": "content_block_stop", "index": i}))
        ev.append(("message_delta", {"type": "message_delta", "delta": {"stop_reason": stop, "stop_sequence": None}, "usage": {"output_tokens": 20}}))
        ev.append(("message_stop", {"type": "message_stop"}))
        self.sse(ev, delay)

    def openai_stream(self, req, msg, finish, chunks=None, delay=0.0):
        base = {"id": "chatcmpl-fake", "object": "chat.completion.chunk", "model": req.get("model")}
        ev = [(None, {**base, "choices": [{"index": 0, "delta": {"role": "assistant", "content": ""}, "finish_reason": None}]})]
        if msg.get("content"):
            for w in (chunks or words(msg["content"])):
                ev.append((None, {**base, "choices": [{"index": 0, "delta": {"content": w}, "finish_reason": None}]}))
        for k, tc in enumerate(msg.get("tool_calls") or []):
            ev.append((None, {**base, "choices": [{"index": 0, "delta": {"tool_calls": [{"index": k, "id": tc["id"], "type": "function",
                       "function": {"name": tc["function"]["name"], "arguments": ""}}]}, "finish_reason": None}]}))
            a = tc["function"]["arguments"]
            for part in (a[: len(a) // 2], a[len(a) // 2:]):
                ev.append((None, {**base, "choices": [{"index": 0, "delta": {"tool_calls": [{"index": k, "function": {"arguments": part}}]}, "finish_reason": None}]}))
        ev.append((None, {**base, "choices": [{"index": 0, "delta": {}, "finish_reason": finish}]}))
        if (req.get("stream_options") or {}).get("include_usage"):
            ev.append((None, {**base, "choices": [], "usage": {"prompt_tokens": 80, "completion_tokens": 15, "total_tokens": 95}}))
        ev.append((None, "[DONE]"))
        self.sse(ev, delay)

    def do_POST(self):
        n = int(self.headers.get("Content-Length") or 0)
        req = json.loads(self.rfile.read(n) or b"{}")
        path = self.path.split("?")[0]
        with open(LOG, "a", encoding="utf-8") as f:
            f.write(json.dumps({"path": path, "auth": self.headers.get("x-api-key") or self.headers.get("Authorization"), "body": req}, ensure_ascii=False) + "\n")
        # (247) Tin nhắn có ảnh → trả nguyên nội dung tệp <tệp ghi>.scan (JSON phiếu do kịch bản thử soạn).
        last = (req.get("messages") or [{}])[-1].get("content")
        if isinstance(last, list) and any(isinstance(b, dict) and b.get("type") in ("image", "image_url") for b in last):
            with open(LOG + ".scan", encoding="utf-8") as f:
                txt = f.read()
            if path.endswith("/v1/messages"):
                return self.send(200, {"id": "msg_1", "type": "message", "role": "assistant", "model": req.get("model"), "content": [{"type": "text", "text": txt}],
                                       "stop_reason": "end_turn", "stop_sequence": None, "usage": {"input_tokens": 900, "output_tokens": 200}})
            return self.send(200, {"id": "c1", "object": "chat.completion", "choices": [{"index": 0, "message": {"role": "assistant", "content": txt}, "finish_reason": "stop"}],
                                   "usage": {"prompt_tokens": 900, "completion_tokens": 200}})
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
        q = texts(last.get("content"))
        chunks, delay = None, 0.0
        if results and prev_tool == "find_accounts" and any(isinstance(b, dict) and b.get("type") == "thinking" for b in prev.get("content") or []):
            ok = any(isinstance(b, dict) and b.get("type") == "thinking" and b.get("signature") == "sig-abc" for b in prev.get("content") or [])
            content, stop = [{"type": "text", "text": "Chữ ký giữ nguyên." if ok else "Mất chữ ký."}], "end_turn"
        elif results and prev_tool == "knowledge_search":
            d = json.loads(results[0].get("content") or "{}")
            r = d.get("results") or []
            txt = f"Theo [Nguồn: {r[0]['source']}] đoạn {r[0]['part']}" if r else "Không thấy trong kho kiến thức."
            content, stop = [{"type": "text", "text": txt}], "end_turn"
        elif results and prev_tool in AGENT_TOOLS:
            c = results[0].get("content")
            c = c if isinstance(c, str) else json.dumps(c)
            d = {} if results[0].get("is_error") else json.loads(c)
            txt = "Lỗi đề xuất: " + c if results[0].get("is_error") else f"Đề xuất #{d['action_id']} chờ duyệt." if "action_id" in d else "Đọc: " + c
            content, stop = [{"type": "text", "text": txt}], "end_turn"
        elif results and prev_tool == "partner_balances":
            c = results[0].get("content")
            content, stop = [{"type": "text", "text": debt_answer(c if isinstance(c, str) else json.dumps(c), results[0].get("is_error"))}], "end_turn"
        elif results:
            c = results[0].get("content")
            rows = len(json.loads(c)) if isinstance(c, str) and c.startswith("[") else -1
            content, stop = [{"type": "text", "text": f"Tìm được {rows} tài khoản 131."}], "end_turn"
        elif "chậm" in q:
            chunks, delay = slow_chunks(q), 0.25
            content, stop = [{"type": "text", "text": "".join(chunks)}], "end_turn"
        elif req.get("tools") and "suy nghĩ" in q.lower():
            content, stop = [{"type": "thinking", "thinking": "Cần tra tài khoản.", "signature": "sig-abc"},
                             {"type": "tool_use", "id": "toolu_fake4", "name": "find_accounts", "input": {"query": "131"}}], "tool_use"
        elif (call := agent_call(req.get("tools"), texts(last.get("content")))) is not None:
            content, stop = [{"type": "text", "text": "Mình lập đề xuất."}, {"type": "tool_use", "id": "toolu_fake5", "name": call[0], "input": call[1]}], "tool_use"
        elif (args := kb_call(req.get("tools"), texts(last.get("content")))) is not None:
            content, stop = [{"type": "tool_use", "id": "toolu_fake3", "name": "knowledge_search", "input": args}], "tool_use"
        elif (args := debt_call(req.get("tools"), texts(last.get("content")))) is not None:
            content, stop = [{"type": "tool_use", "id": "toolu_fake2", "name": "partner_balances", "input": args}], "tool_use"
        elif req.get("tools") and "tài khoản" in texts(last.get("content")):
            content, stop = [{"type": "text", "text": "Để tra."}, {"type": "tool_use", "id": "toolu_fake1", "name": "find_accounts", "input": {"query": "131"}}], "tool_use"
        else:
            content, stop = [{"type": "text", "text": "OK"}], "end_turn"
        if req.get("stream"):
            return self.anthropic_stream(req, content, stop, chunks, delay)
        self.send(200, {"id": "msg_fake", "type": "message", "role": "assistant", "model": req.get("model"), "content": content,
                        "stop_reason": stop, "stop_sequence": None,
                        "usage": {"input_tokens": 100, "output_tokens": 20, "cache_creation_input_tokens": 0, "cache_read_input_tokens": 0}})

    def openai(self, req):
        if self.headers.get("Authorization") != "Bearer " + KEY:
            return self.send(401, {"error": {"message": "Incorrect API key provided", "type": "invalid_request_error"}})
        msgs = req.get("messages", [])
        last = msgs[-1] if msgs else {}
        chunks, delay = None, 0.0
        if last.get("role") == "user" and "chậm" in (last.get("content") or ""):
            chunks, delay = slow_chunks(last.get("content")), 0.25
            msg, finish = {"role": "assistant", "content": "".join(chunks)}, "stop"
        elif last.get("role") == "tool" and last.get("tool_call_id") == "call_fake2":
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
        if req.get("stream"):
            return self.openai_stream(req, msg, finish, chunks, delay)
        self.send(200, {"id": "chatcmpl-fake", "object": "chat.completion", "model": req.get("model"),
                        "choices": [{"index": 0, "message": msg, "finish_reason": finish}],
                        "usage": {"prompt_tokens": 80, "completion_tokens": 15, "total_tokens": 95}})


print(f"fake AI on {PORT}", flush=True)
ThreadingHTTPServer(("127.0.0.1", PORT), H).serve_forever()
