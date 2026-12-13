# Thử live: trợ lý trả lời dạng luồng (187) — POST /assistant/chat/stream (SSE): chữ hiện dần, chữ mở đầu bị xoá khi tra cứu (reset), báo công cụ đang chạy / xong,
# Claude (sự kiện thô, khối thinking giữ chữ ký, tham số công cụ ghép từ input_json_delta) và chuẩn OpenAI (tool_calls theo index, usage đoạn cuối);
# đổi [ĐT:mã] về tên thật trên chữ đang chảy (mã bị cắt giữa hai đoạn); nút Dừng (ngắt kết nối) → lưu phần đã viết + "(Đã dừng.)", nhật ký 'cancelled';
# lỗi trước khi mở luồng trả JSON thường, sau khi mở → sự kiện error. Tự chạy máy chủ AI giả (tests/live/fake_ai.py) cổng 9559.
# Chạy: python -I tests/live/t231.py run | clean.
import http.client, json, os, subprocess, sys, time, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state231.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
PORT, KEY = 9559, "sk-test-231-abcdWXYZ"
LOG = os.path.join(HERE, "fake_ai_231.jsonl")
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=1, raw=False):
    headers = {"User-Agent": "t231-script", "X-Company-Id": str(company)}
    if token:
        headers["Authorization"] = "Bearer " + token
    data = None
    if body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    txt = out.decode("utf-8", "replace")
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:200] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    if raw:
        return txt
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def login(u, p):
    return call("POST", "/auth/login", {"username": u, "password": p})["token"]


def fake_log():
    if not os.path.exists(LOG):
        return []
    return [json.loads(l) for l in open(LOG, encoding="utf-8") if l.strip()]





def stream(msg, token, conv=None, company=1, stop_after=None):
    """POST /assistant/chat/stream; trả (mã, content-type, [(sự kiện, dữ liệu)]). stop_after=n: ngắt kết nối sau n đoạn chữ (nút Dừng)."""
    c = http.client.HTTPConnection("localhost", 5190, timeout=60)
    c.request("POST", "/api/assistant/chat/stream", json.dumps({"conversation_id": conv, "message": msg}).encode(),
              {"Authorization": "Bearer " + token, "X-Company-Id": str(company), "Content-Type": "application/json", "User-Agent": "t231-script"})
    r = c.getresponse()
    ctype = r.getheader("Content-Type") or ""
    if not ctype.startswith("text/event-stream"):
        out = r.read().decode("utf-8")
        c.close()
        return r.status, ctype, json.loads(out) if out else None
    evs, name, deltas = [], None, 0
    while True:
        line = r.readline()
        if not line:
            break
        line = line.decode("utf-8").rstrip("\r\n")
        if line.startswith("event: "):
            name = line[7:]
        elif line.startswith("data: "):
            evs.append((name, json.loads(line[6:])))
            if name == "delta":
                deltas += 1
                if stop_after and deltas >= stop_after:
                    c.sock.close()   # ngắt như trình duyệt huỷ fetch
                    break
    c.close()
    return r.status, ctype, evs


def answer_of(evs):
    """Ghép chữ sau sự kiện reset cuối (chữ mở đầu trước khi tra cứu bị xoá)."""
    txt = ""
    for n, d in evs:
        if n == "reset":
            txt = ""
        elif n == "delta":
            txt += d["text"]
    return txt


def ev(evs, name):
    return [d for n, d in evs if n == name]


def wait_usage(status, n=20):
    for _ in range(n):
        r = sql(f"select input_tokens||'/'||output_tokens||'/'||coalesce(conversation_id, 0) from ai_usage where id > {st['usage_from']} and status = '{status}' order by id desc limit 1")
        if r:
            return r
        time.sleep(0.5)
    return ""


def prov(kind, model, endpoint):
    return {"kind": kind, "model": model, "endpoint": endpoint, "api_key": KEY, "clear_key": False, "effort": None, "max_output_tokens": 4000, "is_active": True, "note": "t231"}


def restore(A):
    call("PUT", "/admin/ai/settings", {"enabled": True, "default_monthly_tokens": 0}, token=A)
    sql("delete from ai_providers where note = 't231'")


PARTNER = "Công ty TNHH Thương mại An Phát"

step = sys.argv[1]
if step == "run":
    if os.path.exists(LOG):
        os.remove(LOG)
    srv = subprocess.Popen([sys.executable, "-I", os.path.join(HERE, "fake_ai.py"), str(PORT), KEY, LOG], stdout=subprocess.PIPE, text=True)
    srv.stdout.readline()
    try:
        A = login("admin", "Admin@123")
        st["usage_from"] = int(sql("select coalesce(max(id), 0) from ai_usage"))
        st["audit_from"] = int(sql("select coalesce(max(id), 0) from audit_log")); save()
        restore(A)
        call("PUT", "/admin/ai/providers/0", prov("anthropic", "claude-opus-5-5", f"http://localhost:{PORT}"), token=A)
        r = call("POST", "/roles", {"code": "T231R", "name": "Thu tro ly 231", "permissions": ["voucher.view", "report.view", "cat.view", "crm.view", "ai.use"]}, token=A)
        st["role"] = r["id"]; save()
        uid = call("POST", "/users", {"must_change_password": False, "username": "t231u", "full_name": "t231u", "email": None, "password": "T231@pass1",
                                      "role_id": st["role"], "is_admin": False, "is_active": True, "company_ids": [1]}, token=A)["id"]
        st["users"] = [uid]; save()
        U = login("t231u", "T231@pass1")

        # 1. Lỗi trước khi mở luồng: JSON lỗi thường.
        code, ctype, body = stream("   ", U)
        check(code == 400 and "json" in ctype and body["message"] == "Chưa nhập câu hỏi.", f"câu rỗng: {code} {body}")
        code, ctype, body = stream("Cho tôi số cccd của giám đốc", U)
        check(code == 400 and "json" in ctype and "chặn" in body["message"], f"câu bị chặn: {code} {body}")
        code, ctype, body = stream("chào", U, conv=999999999)
        check(code == 404 and "json" in ctype, "hội thoại không có: 404 JSON")

        # 2. Claude, luồng: chữ mở đầu → reset → công cụ → trả lời; khớp done; yêu cầu gửi stream=true.
        n0 = len(fake_log())
        code, ctype, evs = stream("Có những tài khoản nào?", U)
        names = [n for n, _ in evs]
        done = ev(evs, "done")[0]
        check(code == 200 and names[0] == "start" and names[-1] == "done" and "reset" in names and names.index("reset") < names.index("tool") < names.index("tool_done"),
              f"thứ tự sự kiện: {names}")
        check("".join(d["text"] for d in ev(evs, "delta")[:1]).startswith("Để") and ev(evs, "tool")[0]["name"] == "find_accounts"
              and ev(evs, "tool")[0]["input"] == {"query": "131"}, "chữ mở đầu + công cụ (tham số ghép từ các đoạn JSON)")
        check(answer_of(evs) == done["answer"] and done["answer"].startswith("Tìm được ") and done["stopped"] is False
              and done["usage"] == {"input_tokens": 200, "output_tokens": 40}, f"trả lời: {done['answer']} {done['usage']}")
        reqs = fake_log()[n0:]
        check(len(reqs) == 2 and all(q["body"].get("stream") is True for q in reqs), "gửi Claude dạng luồng")
        check(reqs[1]["body"]["messages"][1]["content"][1]["input"] == {"query": "131"}, "gửi lại tool_use đủ tham số")
        conv1 = ev(evs, "start")[0]["conversation_id"]
        hist = call("GET", f"/assistant/conversations/{conv1}", token=U)
        check(hist[-1]["text"] == done["answer"] and json.loads(hist[-1]["tools"])[0]["name"] == "find_accounts", "lưu hội thoại như gọi thường")
        check(wait_usage("ok").startswith("200/40/"), "nhật ký: thành công, 200/40 token")

        # 3. Khối thinking: chữ ký giữ nguyên khi gửi lại.
        code, ctype, evs = stream("Suy nghĩ rồi tra tài khoản giúp tôi", U)
        check(ev(evs, "done")[0]["answer"] == "Chữ ký giữ nguyên.", f"thinking + chữ ký: {ev(evs, 'done')[0]['answer']}")
        cid = ev(evs, "start")[0]["conversation_id"]
        check(sql(f"select count(*) from ai_messages where conversation_id = {cid} and content::text like '%sig-abc%'") == "1", "lưu khối thinking kèm chữ ký")

        # 4. Trả lời chậm có tên đối tượng (mã bị cắt giữa hai đoạn): chữ hiện ra là tên thật, không lộ [ĐT:…].
        code, ctype, evs = stream(f"Trả lời chậm về {PARTNER}", U)
        deltas = [d["text"] for d in ev(evs, "delta")]
        full = "".join(deltas)
        check(len(deltas) >= 40 and f"Khách {PARTNER} đáng chú ý." in full and "[ĐT" not in full and "ĐT:" not in full, f"đổi mã trên chữ đang chảy ({len(deltas)} đoạn)")
        check(full == ev(evs, "done")[0]["answer"], "chữ đã chảy = câu trả lời cuối")

        # 5. Dừng giữa chừng (Claude): lưu phần đã viết + "(Đã dừng.)", nhật ký 'cancelled' tính token đọc đã biết; hội thoại hỏi tiếp được.
        code, ctype, evs = stream(f"Trả lời chậm về {PARTNER}", U, stop_after=5)
        conv5 = ev(evs, "start")[0]["conversation_id"]
        u = wait_usage("cancelled")
        check(u == f"100/0/{conv5}", f"nhật ký: người dùng dừng, 100 token đọc ({u})")
        hist = call("GET", f"/assistant/conversations/{conv5}", token=U)
        last = hist[-1]["text"]
        check(hist[-1]["role"] == "assistant" and last.startswith("Đoạn 1.") and last.endswith("(Đã dừng.)") and "Đoạn 40." not in last, f"lưu phần đã viết: {last[:80]!r}")
        t0 = time.time()
        while not any(l.get("aborted") for l in fake_log()) and time.time() - t0 < 12:
            time.sleep(0.3)
        check(any(l.get("aborted") for l in fake_log()), f"máy AI giả thấy kết nối bị ngắt (sau {time.time() - t0:.1f} giây — không chờ hết 10 giây trả lời)")
        n0 = len(fake_log())
        for _ in range(10):
            code, ctype, evs = stream("chào", U, conv=conv5)
            if code != 429:
                break
            time.sleep(0.5)
        check(code == 200 and ev(evs, "done")[0]["answer"] == "OK", "hỏi tiếp sau khi dừng")
        roles = [m["role"] for m in fake_log()[n0]["body"]["messages"]]
        check(roles == ["user", "assistant", "user"] and "(Đã dừng.)" in json.dumps(fake_log()[n0]["body"]["messages"][1], ensure_ascii=False)
              and PARTNER not in json.dumps(fake_log()[n0]["body"]["messages"], ensure_ascii=False), "lịch sử gửi lại hợp lệ, phần đã viết vẫn che tên")

        # 6. Lỗi sau khi mở luồng → sự kiện error.
        call("PUT", "/admin/ai/providers/0", prov("anthropic", "loi-500", f"http://localhost:{PORT}"), token=A)
        code, ctype, evs = stream("chào", U)
        check(code == 200 and [n for n, _ in evs] == ["start", "error"] and "Claude API" in ev(evs, "error")[0]["message"], f"lỗi giữa luồng: {evs}")

        # 7. Chuẩn OpenAI, luồng: công cụ theo index, usage đoạn cuối; dừng giữa chừng.
        call("PUT", "/admin/ai/providers/0", prov("openai", "gpt-x", f"http://localhost:{PORT}/v1/chat/completions"), token=A)
        n0 = len(fake_log())
        code, ctype, evs = stream("Có những tài khoản nào?", U)
        done = ev(evs, "done")[0]
        check(ev(evs, "tool")[0] == {"name": "find_accounts", "input": {"query": "131"}} and done["answer"].startswith("Tìm được ") and answer_of(evs) == done["answer"]
              and done["usage"] == {"input_tokens": 160, "output_tokens": 30}, f"OpenAI: {done['answer']} {done['usage']}")
        b = fake_log()[n0]["body"]
        check(b.get("stream") is True and b.get("stream_options") == {"include_usage": True}, "gửi stream=true + include_usage")
        code, ctype, evs = stream(f"Trả lời chậm về {PARTNER}", U)
        check(f"Khách {PARTNER} đáng chú ý." in answer_of(evs), "OpenAI: đổi mã trên chữ đang chảy")
        st["usage_mid"] = int(sql("select max(id) from ai_usage")); save()
        code, ctype, evs = stream("Trả lời chậm nhé", U, stop_after=4)
        for _ in range(20):
            u = sql(f"select status||'/'||input_tokens from ai_usage where id > {st['usage_mid']} order by id desc limit 1")
            if u:
                break
            time.sleep(0.5)
        check(u == "cancelled/0", f"OpenAI dừng: token đọc chưa biết (chuẩn này báo ở đoạn cuối) → 0 ({u})")
        hist = call("GET", f"/assistant/conversations/{ev(evs, 'start')[0]['conversation_id']}", token=U)
        check(hist[-1]["text"].endswith("(Đã dừng.)"), "OpenAI dừng: lưu phần đã viết")

        # 8. Gọi thường (/assistant/chat) vẫn như cũ.
        r = call("POST", "/assistant/chat", {"conversation_id": None, "message": "chào"}, token=U)
        check(r["answer"] == "OK" and r["stopped"] is False and fake_log()[-1]["body"].get("stream") is None, "gọi thường không dùng luồng")
        restore(A)
        print("TẤT CẢ OK")
    finally:
        srv.terminate()
elif step == "clean":
    A = login("admin", "Admin@123")
    restore(A)
    for uid in st.get("users", []):
        print(sql(f"delete from ai_conversations where user_id = {uid}; delete from login_failures where user_id = {uid}; "
                  f"delete from audit_log where user_id = {uid} or (entity in ('user', 'auth') and entity_id = '{uid}'); delete from users where id = {uid}"))
    if st.get("role"):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{st['role']}'; delete from roles where id = {st['role']}"))
    if "usage_from" in st:
        print(sql(f"delete from ai_usage where id > {st['usage_from']}"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and entity in ('ai_provider', 'ai_settings', 'role')"))
    if os.path.exists(LOG):
        os.remove(LOG)
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from ai_providers"), sql("select count(*) from roles"))
    if os.path.exists(SP):
        os.remove(SP)
