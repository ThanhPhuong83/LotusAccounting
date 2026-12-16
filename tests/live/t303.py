import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Thử live 248: AI bằng tài khoản AI trên máy người dùng qua CLI — chạy chương trình scarlet-ai-runner.ps1 thật với lệnh claude giả (fake_cli.py): chính sách đơn vị, ghép máy,
# hỏi có tra cứu, gọi công cụ lặp, lỗi đăng nhập, đọc ảnh phiếu, người khác không nhận được việc, thu hồi, máy tắt, dữ liệu việc không lưu lại.
# Chạy: python -I tests/live/t303.py run | clean. Giao diện: ui/erp-310-shot.js sau run (chương trình trên máy còn chạy tới khi clean).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state303.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
OUT = "C:/temp/uicheck/erp"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, files=None, raw=False):
    data, headers = None, dict(H)
    if files is not None:
        boundary = uuid.uuid4().hex
        name, content, ctype = files
        data = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\nContent-Type: {ctype}\r\n\r\n".encode()
                + content + f"\r\n--{boundary}--\r\n".encode())
        headers["Content-Type"] = f"multipart/form-data; boundary={boundary}"
    elif body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    txt = out.decode("utf-8", "replace") if not raw or code >= 400 else ""
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    if raw:
        return out
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


HERE = os.path.dirname(os.path.abspath(__file__))
WORK = "C:/temp/uicheck/cli303"
LOG = WORK + "/log.jsonl"


def logs():
    return [json.loads(l) for l in open(LOG, encoding="utf-8")] if os.path.exists(LOG) else []


def ps(args, wait=False):
    """Chạy chương trình trên máy như người dùng làm."""
    cmd = ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", WORK + "/scarlet-ai-runner.ps1", "-ClaudePath", HERE.replace("\\", "/") + "/fake_cli.cmd",
           "-CodexPath", "khong-co-codex", "-ConfigDir", WORK + "/cfg", *args]
    p = subprocess.Popen(cmd, env={**os.environ, "FAKE_CLI_LOG": LOG}, stdout=open(WORK + "/runner.txt", "ab"), stderr=subprocess.STDOUT)
    return p.wait(60) if wait else p


def runner(path, body, token, expect=200):
    """Gọi thẳng đầu gọi về của máy (không đăng nhập)."""
    req = urllib.request.Request(B + "/ai-runner/" + path, method="POST", data=json.dumps(body).encode(), headers={"Content-Type": "application/json", "User-Agent": "ScarletErpAiRunner/1.0", "X-Runner-Token": token})
    try:
        with urllib.request.urlopen(req, timeout=40) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    check(code == expect, f"máy gọi {path.split('/')[0]} -> {code}")
    return json.loads(out) if out else None


def online(want=True):
    import time
    for _ in range(60):
        s = call("GET", "/ai-cli")
        if any(r["online"] for r in s["runners"]) == want:
            return s
        time.sleep(1)
    check(False, "chờ máy " + ("chạy" if want else "tắt"))


def chat(text, conv=None, expect=200):
    return call("POST", "/assistant/chat", {"conversation_id": conv, "message": text}, expect=expect)


def jobs():
    return int(sql(f"select count(*) from ai_cli_jobs where company_id = {st['cid']}"))


if step == "run":
    os.makedirs(WORK, exist_ok=True)
    for f in (LOG, WORK + "/runner.txt"):
        if os.path.exists(f): os.remove(f)
    cid = call("POST", "/companies", {"code": "T303", "name": "Don vi thu AI tren may", "tax_code": "0101112223", "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    # Tài khoản riêng: không đụng máy mà người dùng thật đã ghép cho admin.
    st["u1"] = call("POST", "/users", {"must_change_password": False, "username": "t303a", "full_name": "T303 chinh", "email": None, "password": "T303@pass1x", "role_id": None, "is_admin": True, "is_active": True, "company_ids": [cid]})["id"]; save()
    H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "t303a", "password": "T303@pass1x"})["token"]
    H["X-Company-Id"] = str(cid)

    # ---- Chính sách, ghép máy
    s = call("GET", "/ai-cli")
    check(not s["allowed"] and not s["enabled"] and not s["active"], "mặc định: đơn vị chưa cho phép, chưa bật")
    check("chưa cho phép" in call("POST", "/ai-cli/pair", {"label": "May thu"}, expect=403)["message"], "đơn vị chưa cho phép → không ghép máy được")
    call("PUT", f"/admin/ai/cli-policies/{cid}", {"allowed": True})
    call("PUT", "/ai-cli", {"enabled": True, "engine": "claude", "model": "opus & calc"}, expect=400)
    call("PUT", "/ai-cli", {"enabled": True, "engine": "la", "model": ""}, expect=400)
    call("PUT", "/ai-cli", {"enabled": True, "engine": "claude", "model": "haiku"})
    tok = call("POST", "/ai-cli/pair", {"label": "May thu"})
    check(tok["token"].startswith("sserp_") and tok["token"] not in sql("select string_agg(token_hash, ',') from ai_cli_runners"), "mã kết nối trả một lần, CSDL chỉ có bản băm")
    runner("poll", {"machine": "x", "version": "1.0", "engines": "claude 1"}, "sserp_sai", expect=401)
    runner("poll", {"machine": "x", "version": "1.0", "engines": "claude 1"}, "", expect=401)
    check("chưa chạy" in call("POST", "/ai-cli/test", {}, expect=409)["message"], "chưa chạy chương trình → báo mở máy")

    # ---- Chạy chương trình thật (lệnh claude giả)
    open(WORK + "/scarlet-ai-runner.ps1", "wb").write(call("GET", "/ai-cli/runner-script", raw=True))
    p = ps(["-Server", "http://localhost:5190", "-Token", tok["token"]]); st["pid"] = p.pid; save()
    s = online()
    m = s["runners"][0]
    check(s["active"] and m["engines"] == [{"engine": "claude", "version": "9.9.9"}] and not m["outdated"], f"máy đang chạy, báo đúng CLI ({m['machine']})")
    r = call("POST", "/ai-cli/test", {})
    check(r["ok"] and r["text"] == "OK" and r["model"] == "claude-cli:haiku", f"kiểm tra kết nối qua máy: {r['ms']} ms")
    g = logs()[-1]
    check(g["args"][:3] == ["-p", "--tools", ""] and "--strict-mcp-config" in g["args"] and "--safe-mode" in g["args"] and g["args"][g["args"].index("--model") + 1] == "haiku", "lệnh: tắt công cụ, MCP, tuỳ biến trên máy; đúng mô hình")
    check(g["cwd"] == ["system.txt"], "chạy trong thư mục tạm riêng")
    x = call("GET", "/assistant/status")
    check(x["configured"] and x["provider"] == "cli" and x["model"] == "claude-cli:haiku", "trợ lý báo đang dùng tài khoản trên máy")

    # ---- Hỏi đáp có tra cứu: công cụ chạy trên máy chủ
    r = chat("Tra danh mục tài khoản giúp tôi, có dấu: ăâđêôơư")
    check(r["answer"].startswith("Đã tra xong") and [t["name"] for t in r["tools"]] == ["find_accounts"], f"hỏi có tra cứu: {r['answer']}")
    two = logs()[-2:]
    check("ăâđêôơư" in two[0]["text"] and "find_accounts(" in two[0]["system"] and two[0]["system"] == two[1]["system"] and "Phải thu" in two[1]["text"], "tiếng Việt nguyên vẹn; chỉ dẫn hai vòng giống hệt; kết quả do máy chủ tra")
    check(sql(f"select provider_kind||' '||provider_source||' '||model||' '||input_tokens||' '||status from ai_usage where company_id = {cid} and feature = 'chat' order by id desc limit 1")
          == "cli user claude-cli:haiku 300 ok", "nhật ký: nguồn user, token đọc đệm tính 1/10 (2 × 150)")
    r = chat("Câu tiếp theo", r["conversation_id"])
    check(r["answer"] == "OK" and "Trợ lý: " in logs()[-1]["text"] and "[Bạn đã gọi công cụ find_accounts" in logs()[-1]["text"], "hội thoại tiếp: gửi lại lịch sử")
    n = len(logs())
    r = chat("Thử lặp công cụ")
    check(r["answer"] == "Buộc phải trả lời." and len(r["tools"]) == 1 and len(logs()) - n == 3, "mô hình đòi gọi lại đúng công cụ → buộc trả lời, không chạy vòng vô ích")
    e = chat("Thử lỗi đăng nhập", expect=502)
    check("đăng nhập lại" in e["message"], f"CLI chưa đăng nhập → báo rõ ({e['message'][:80]})")
    check(jobs() == 0, "không còn việc nào lưu trong CSDL")

    # ---- Người dùng bấm Dừng (trình duyệt cắt kết nối): lệnh trên máy dừng hẳn, câu sau không phải đợi câu cũ
    import time
    if os.path.exists(LOG + ".slow"): os.remove(LOG + ".slow")
    n = len(logs()); t0 = time.time()
    try: urllib.request.urlopen(urllib.request.Request(B + "/assistant/chat", method="POST", headers={**H, "Content-Type": "application/json"}, data=json.dumps({"conversation_id": None, "message": "Câu này chạy chậm"}).encode()), timeout=6); check(False, "phải còn đang chạy")
    except (TimeoutError, urllib.error.URLError): pass
    check(len(logs()) == n + 1, "lệnh đã bắt đầu chạy trên máy rồi mới dừng")
    r = chat("Câu hỏi ngay sau khi dừng"); dt = time.time() - t0
    check(r["answer"] == "OK" and dt < 20, f"câu sau được trả lời ngay, không đợi lệnh cũ 25 giây ({dt:.0f} giây)")
    time.sleep(max(0, 30 - (time.time() - t0))); check(not os.path.exists(LOG + ".slow") and "đã dừng theo yêu cầu" in open(WORK + "/runner.txt", "rb").read().decode("utf-8", "replace"), "lệnh cũ bị dừng hẳn, không chạy ngầm tới cùng")

    # ---- Đọc ảnh phiếu
    img = "C:/temp/uicheck/scan/phieu-chup.jpg"
    if os.path.exists(img):
        json.dump({"doc_no": "VT-9", "doc_date": "2026-03-09", "total": 200000, "credit_account": "154", "unsure": [], "lines": [{"name": "Gạch men", "unit": "Hộp", "quantity": 2, "price": 100000, "amount": 200000, "unsure": []}]},
                  open(LOG + ".scan", "w", encoding="utf-8"), ensure_ascii=False)
        up = lambda expect=200: call("POST", "/receipt-scans/upload?mode=ai", files=("p.jpg", open(img, "rb").read(), "image/jpeg"), expect=expect)
        s0 = call("GET", "/system/settings")
        call("PUT", "/system/settings", {**s0, "scan_ai": "local"})
        check("ra dịch vụ bên ngoài" in up(403)["message"], "chỉ cho AI trên máy chủ → tài khoản cá nhân cũng bị chặn (ảnh vẫn ra ngoài)")
        call("PUT", "/system/settings", {**s0, "scan_ai": "any"})
        r = up()
        d = next(v for v in call("GET", "/receipt-scans") if v["id"] == r["id"])
        check(r["read_by"] == "ai" and d["data"]["lines"][0]["name"] == "Gạch men" and d["data"]["doc_no"] == "VT-9", "đọc ảnh phiếu qua máy người dùng")
        g = logs()[-1]
        check(g["image"] > 50_000 and "--input-format" in g["args"] and "anh-0.jpg" in g["cwd"], "ảnh tới được lệnh claude")
        check(jobs() == 0, "ảnh không lưu lại trong hàng đợi")

    # ---- Người khác: máy của mình không nhận được việc của admin
    u2 = call("POST", "/users", {"must_change_password": False, "username": "t303u", "full_name": "T303", "email": None, "password": "T303@pass1x", "role_id": None, "is_admin": True, "is_active": True, "company_ids": [cid]})["id"]
    st["u2"] = u2; save()
    admin = H["Authorization"]
    H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "t303u", "password": "T303@pass1x"})["token"]
    s = call("GET", "/ai-cli")
    check(s["allowed"] and not s["enabled"] and s["runners"] == [], "người khác: không thấy máy của admin, chưa bật")
    tok2 = call("POST", "/ai-cli/pair", {"label": "May 2"})["token"]
    call("DELETE", f"/ai-cli/runners/{tok['id']}", expect=404)
    H["Authorization"] = admin
    jid = str(uuid.uuid4())
    sql(f"insert into ai_cli_jobs(id, user_id, company_id, engine, prompt) select '{jid}', {u2}, {cid}, 'codex', 'bi mat' ")
    j = runner("poll", {"machine": "m2", "version": "1.0", "engines": "codex 1.0.0"}, tok2)["job"]
    check(j and j["id"] == jid and j["prompt"] == "bi mat", "máy 2 nhận việc của chính người ghép")
    runner(f"jobs/{jid}/result", {"exit_code": 0, "stdout": "x", "stderr": ""}, tok["token"], expect=404)
    runner(f"jobs/{jid}/result", {"exit_code": 0, "stdout": "x", "stderr": ""}, tok2)
    sql(f"delete from ai_cli_jobs where company_id = {cid}; insert into ai_cli_jobs(id, user_id, company_id, engine, prompt) select '{jid}', {st['u1']}, {cid}, 'codex', 'cua admin'")
    check(runner("poll", {"machine": "m2", "version": "1.0", "engines": "codex 1.0.0"}, tok2)["job"] is None, "máy 2 không thấy việc của admin")
    sql(f"delete from ai_cli_jobs where company_id = {cid}")
    call("PUT", f"/users/{u2}", {"must_change_password": False, "username": "t303u", "full_name": "T303", "email": None, "password": None, "role_id": None, "is_admin": True, "is_active": False, "company_ids": [cid]})
    runner("poll", {"machine": "m2", "version": "1.0", "engines": "codex 1.0.0"}, tok2, expect=401)

    # ---- Đơn vị tắt, thu hồi máy
    call("PUT", f"/admin/ai/cli-policies/{cid}", {"allowed": False})
    check(not call("GET", "/ai-cli")["active"] and call("GET", "/assistant/status")["provider"] != "cli", "đơn vị tắt → thôi dùng máy cá nhân")
    call("PUT", f"/admin/ai/cli-policies/{cid}", {"allowed": True})
    call("DELETE", f"/ai-cli/runners/{tok['id']}")
    check(p.wait(60) == 2, "thu hồi → chương trình trên máy tự dừng")
    check(sql("select count(*) from audit_log where entity in ('ai_cli', 'ai_cli_runner', 'ai_cli_policy') and company_id = %d" % cid) >= "4", "có ghi nhật ký")

    # ---- Chạy lại cho kịch bản giao diện (mã đã lưu trên máy)
    tok = call("POST", "/ai-cli/pair", {"label": "Máy kế toán"})
    p = ps(["-Server", "http://localhost:5190", "-Token", tok["token"]]); st["pid"] = p.pid; save()
    online()
    print("XONG", cid)
elif step == "clean":
    cid = st.get("cid")
    if st.get("pid"):
        subprocess.run(["taskkill", "/PID", str(st["pid"]), "/T", "/F"], capture_output=True)
    if cid:
        admin_id = st.get("u1") or 0
        print(sql(f"delete from ai_cli_jobs where company_id = {cid}; delete from ai_cli_runners where user_id = {admin_id}; delete from ai_cli_users where user_id = {admin_id}; "
                  f"delete from receipt_scans where company_id = {cid}; delete from ai_conversations where company_id = {cid}; delete from ai_usage where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
        for u in filter(None, (st.get("u1"), st.get("u2"))):
            print(sql(f"delete from audit_log where user_id = {u}"), sql(f"delete from users where id = {u}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"), sql("select count(*) from ai_cli_runners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
