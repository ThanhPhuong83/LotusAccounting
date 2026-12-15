# Thử live: chuông thông báo (242) — chờ mình duyệt, kết quả phê duyệt, góp ý, việc CRM, việc của đơn vị, đã đọc / chưa đọc theo người dùng,
# người bị giới hạn phạm vi không thấy việc của đơn vị, lượt tự hỏi định kỳ (X-Background) không gia hạn phiên.
# Chạy: python -I tests/live/t283.py run | clean  (đổi chính sách phiên trong lúc chạy, run và clean đều trả mặc định; ui/erp-292-shot.js <cid> chạy trước clean).
import json, os, subprocess, sys, datetime, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state283.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
PW = "Thu@123456"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None, "users": [], "roles": []}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-v", "ON_ERROR_STOP=1", "-Atc", q],
                       capture_output=True, text=True, encoding="utf-8")
    if r.returncode:
        print("BAD sql", r.stderr); save(); sys.exit(1)
    return r.stdout.strip()


def call(method, path, body=None, expect=200, h=None):
    headers = dict(h or H)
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
    ok = code == expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def login(user, pw):
    return "Bearer " + call("POST", "/auth/login", {"username": user, "password": pw})["token"]


H["Authorization"] = login("admin", "Admin@123")
step = sys.argv[1]


def role(code, perms):
    rid = call("POST", "/roles", {"code": code, "name": f"Vai tro {code}", "permissions": perms})["id"]
    st["roles"].append(rid); save()
    return rid


def user(code, rid, cid):
    uid = call("POST", "/users", {"must_change_password": False, "username": code.lower(), "full_name": f"Nguoi dung {code}", "email": None, "password": PW,
                                  "role_id": rid, "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    st["users"].append(uid); save()
    return uid, {"X-Company-Id": str(cid), "Authorization": login(code.lower(), PW)}


def bell(h, q="", **extra):
    return {i["key"]: i for i in call("GET", "/notifications" + q, h={**h, **extra})["items"]}


def read(h, items):
    call("POST", "/notifications/read", {"items": [{"key": i["key"], "count": i["count"]} for i in items]}, h=h)


def pc(amount, h):
    return call("POST", "/vouchers", {"voucher_type": "PC", "voucher_date": "2026-03-10", "description": f"Chi phi {amount}", "currency": "VND", "exchange_rate": 1, "post": False,
                                      "header_account": "1111", "lines": [{"debit_account": "6422", "amount": amount, "description": "Chi phi quan ly"}]}, h=h)["id"]


def submit(vid, h):
    call("POST", "/approvals/submit", {"voucher_id": vid, "note": None}, h=h)
    return int(sql(f"select max(id) from approval_requests where voucher_id = {vid}"))


if step == "run":
    policy = call("GET", "/admin/login-security/policy")
    policy = policy.get("policy", policy)
    st["policy"] = policy; save()
    cid = call("POST", "/companies", {"code": "T283", "name": "Don vi thu thong bao", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    kt, HKT = user("T283KT", role("T283KT", ["voucher.view", "voucher.edit", "voucher.post", "cat.view", "crm.view", "crm.edit"]), cid)
    tp, HTP = user("T283TP", role("T283TP", ["voucher.view", "cat.view"]), cid)
    xx, HXX = user("T283XX", role("T283XX", ["cat.view"]), cid)
    call("POST", "/approval-rules", {"id": None, "name": "Chi tien", "doc_kind": "voucher", "doc_types": ["PC"], "min_amount": 0, "is_active": True, "note": None, "auto_post": False,
                                     "auto_submit": False, "skip_submitter": False, "auto_recurring": False, "steps": [{"name": "Truong phong", "user_ids": [tp]}]})

    # 1) Chờ duyệt: chỉ người duyệt thấy; người gửi, người không có quyền xem chứng từ không thấy.
    v1, v2 = pc(1_500_000, HKT), pc(2_000_000, HKT)
    a1, a2 = submit(v1, HKT), submit(v2, HKT)
    n = bell(HTP)
    k1, k2 = f"appr:{a1}:1", f"appr:{a2}:1"
    check(k1 in n and k2 in n and n[k1]["unread"] and n[k1]["scope"] == "me" and "chờ bạn duyệt" in n[k1]["title"] and "1.500.000" in n[k1]["detail"],
          "người duyệt: 2 chứng từ chờ duyệt, chưa đọc — " + n[k1]["title"] + " / " + n[k1]["detail"])
    check(not any(k.startswith("appr:") for k in bell(HKT)), "người gửi không thấy mục chờ duyệt")
    check(bell(HXX) == {}, "người không có quyền xem chứng từ: không có thông báo")
    check("todo:approvals" not in n and any(k.startswith("todo:") and i["scope"] == "company" for k, i in n.items()), "việc của đơn vị có, không lặp mục phê duyệt")

    # 2) Đã đọc theo từng người; mục khác vẫn chưa đọc.
    read(HTP, [n[k1]])
    n = bell(HTP)
    check(not n[k1]["unread"] and n[k2]["unread"], "đánh dấu đã đọc một mục: mục kia vẫn chưa đọc")
    check(sql(f"select count(*) from notification_reads where user_id <> {tp} and company_id = {cid}") == "0", "đã đọc không ảnh hưởng người khác")

    # 3) Quyết định: người duyệt hết mục chờ (dấu đã đọc được dọn); người gửi nhận kết quả.
    call("POST", f"/approvals/{a1}/approve", {"note": None}, h=HTP)
    call("POST", f"/approvals/{a2}/reject", {"note": "Thiếu hoá đơn"}, h=HTP)
    n = bell(HTP)
    check(k1 not in n and k2 not in n and sql(f"select count(*) from notification_reads where user_id = {tp} and key = '{k1}'") == "0", "duyệt xong: mục chờ hết, dấu đã đọc được dọn")
    check(not any(k.startswith("res:") for k in n), "người duyệt không nhận kết quả do chính mình quyết định")
    n = bell(HKT)
    r1, r2 = n[f"res:{a1}"], n[f"res:{a2}"]
    check("đã được duyệt" in r1["title"] and "còn nháp" in r1["detail"] and r1["severity"] == "warn" and r1["doc"]["voucher_id"] == v1, "người gửi: đã duyệt, chứng từ còn nháp")
    check("bị từ chối" in r2["title"] and "Thiếu hoá đơn" in r2["detail"] and r2["severity"] == "high" and r2["unread"], "người gửi: bị từ chối kèm lý do")
    # Gửi lại chứng từ bị từ chối → người duyệt có mục mới.
    a3 = submit(v2, HKT)
    check(bell(HTP)[f"appr:{a3}:1"]["unread"], "gửi lại: người duyệt có thông báo mới")
    check(f"res:{a2}" not in bell(HKT), "gửi lại: kết quả bị từ chối lần trước hết hiện ở người gửi")
    call("POST", f"/approvals/{a3}/reject", {"note": "Thiếu hoá đơn"}, h=HTP)
    check(f"res:{a3}" in bell(HKT), "bị từ chối lần nữa: người gửi có thông báo mới")
    submit(pc(3_000_000, HKT), HKT)
    sql(f"update approval_requests set decided_at = now() - interval '15 days' where id = {a1}")
    check(f"res:{a1}" not in bell(HKT), "kết quả quá 14 ngày không báo nữa")

    # 4) Việc gộp theo số lượng (CRM): đã đọc rồi tăng số → chưa đọc lại; giảm rồi tăng lại → chưa đọc.
    today = datetime.date.today().isoformat()
    act = lambda s: call("POST", "/crm/activities", {"opportunity_id": None, "partner_id": None, "kind": "call", "subject": s, "due_at": today + "T00:00:00+07:00", "done": False,
                                                     "note": None, "user_id": kt}, h=HKT)
    act("Goi khach 1"); act("Goi khach 2")
    c = bell(HKT)["crm-act"]
    check(c["count"] == 2 and c["unread"], "2 việc CRM đến hạn: " + c["title"])
    read(HKT, [c])
    check(not bell(HKT)["crm-act"]["unread"], "đã đọc")
    act("Goi khach 3")
    c = bell(HKT)["crm-act"]
    check(c["count"] == 3 and c["unread"], "thêm việc → chưa đọc lại")
    read(HKT, [c])
    sql(f"update crm_activities set done = true where company_id = {cid} and subject <> 'Goi khach 1'")
    check(not bell(HKT)["crm-act"]["unread"], "làm xong 2 việc: còn 1, vẫn là đã đọc")
    act("Goi khach 4")
    check(bell(HKT)["crm-act"]["unread"], "giảm rồi tăng lại → chưa đọc")

    # 5) Góp ý: quản trị thấy phiếu mới; người gửi thấy trả lời + trạng thái; tự trả lời thì hết mục trả lời.
    iss = call("POST", "/issues", {"kind": "bug", "title": "Loi in phieu", "body": "In bi lech", "screen_key": None, "screen_title": None, "error_ref": None, "client_info": None}, h=HXX)["id"]
    check(any(k.startswith(f"issue-new:{iss}:") for k in bell(H)), "quản trị: phiếu mới chưa giao")
    check(not any(k.startswith("issue") for k in bell(HXX)), "người gửi: chưa có gì mới")
    call("POST", f"/issues/{iss}/comments", {"body": "Da tiep nhan"})
    call("PUT", f"/issues/{iss}", {"status": "in_progress", "priority": None, "assigned_to": None})
    n = bell(HXX)
    check(any("đã trả lời" in i["title"] for i in n.values()) and f"issue-st:{iss}:in_progress" in n, "người gửi: có trả lời + đổi trạng thái (không cần quyền xem chứng từ)")
    read(HXX, list(n.values()))
    call("POST", f"/issues/{iss}/comments", {"body": "Cam on"}, h=HXX)
    n = bell(HXX)
    check(not any(i["unread"] for i in n.values()) and not any(k.startswith("issue-cm") for k in n), "tự trả lời không sinh thông báo cho mình")
    check(not any(k.startswith("issue") for k in bell(HKT)), "người khác không thấy phiếu")

    # 6) Giới hạn phạm vi dữ liệu: không thấy việc của đơn vị; mục chờ duyệt ngoài phạm vi ẩn như danh sách phê duyệt.
    check(any(k.startswith("todo:") for k in bell(HTP)), "trước khi giới hạn: có việc của đơn vị")
    wh = call("POST", "/warehouses", {"code": "K1", "name": "Kho 1", "is_active": True})["id"]
    call("PUT", f"/data-scope/users/{tp}", {"warehouse_ids": [wh], "stat_code_ids": [], "job_ids": []})
    n = bell(HTP)
    mine = call("GET", "/approvals?scope=mine", h=HTP)
    mine = mine["rows"] if isinstance(mine, dict) else mine
    check(not any(k.startswith("todo:") for k in n), "bị giới hạn phạm vi: không có việc của đơn vị")
    check(sum(k.startswith("appr:") for k in n) == len(mine), f"mục chờ duyệt khớp danh sách phê duyệt ({len(mine)})")
    call("PUT", f"/data-scope/users/{tp}", {"warehouse_ids": [], "stat_code_ids": [], "job_ids": []})

    # 7) Khoá rác / rỗng.
    call("POST", "/notifications/read", {"items": []}, h=HTP)
    call("POST", "/notifications/read", {"items": None}, h=HTP)
    call("POST", "/notifications/read", {"items": [{"key": "x" * 151, "count": 1}, {"key": "khong-co", "count": -5}]}, h=HTP)
    bell(HTP, "?refresh=true")
    check(sql(f"select count(*) from notification_reads where user_id = {tp} and key like 'khong%'") == "0", "khoá không có trong danh sách được dọn")

    # 8) Lượt tự hỏi định kỳ không gia hạn phiên; thao tác thật thì có; quá giới hạn thì lượt tự hỏi nhận 401.
    sid = sql(f"select sid from login_sessions where user_id = {kt} order by id desc limit 1")
    seen = lambda: float(sql(f"select extract(epoch from now() - last_seen_at) from login_sessions where sid = '{sid}'"))
    call("PUT", "/admin/login-security/policy", dict(policy, idle_minutes=30))   # đổi chính sách: bỏ bản giữ phiên
    sql(f"update login_sessions set last_seen_at = now() - interval '20 minutes' where sid = '{sid}'")
    bell(HKT, **{"X-Background": "1"})
    check(seen() > 1100, "lượt tự hỏi: lần thao tác cuối giữ nguyên")
    bell(HKT)
    check(seen() < 60, "mở chuông (ngay sau lượt tự hỏi): tính là thao tác")
    sql(f"update login_sessions set last_seen_at = now() - interval '31 minutes' where sid = '{sid}'")
    call("PUT", "/admin/login-security/policy", dict(policy, idle_minutes=30))
    call("GET", "/notifications", h={**HKT, "X-Background": "1"}, expect=401)
    call("PUT", "/admin/login-security/policy", policy)
    print("CID", cid)
    print("TẤT CẢ OK")
elif step == "clean":
    if st.get("policy"):
        call("PUT", "/admin/login-security/policy", st["policy"])
    cid = st.get("cid")
    if cid:
        sql(f"delete from approval_requests where company_id = {cid}; delete from approval_rules where company_id = {cid}; delete from crm_activities where company_id = {cid}; "
            f"delete from issues where company_id = {cid}; delete from user_data_scopes where user_id in ({','.join(map(str, st['users']))}); delete from fiscal_periods where company_id = {cid}; "
            f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}")
    for uid in st["users"]:
        sql(f"delete from audit_log where user_id = {uid}; delete from user_companies where user_id = {uid}; delete from users where id = {uid}")
    for rid in st["roles"]:
        sql(f"delete from roles where id = {rid}")
    print(sql("select count(*) from companies"), sql("select count(*) from users"), sql("select count(*) from notification_reads where key like 'appr:%'"))
    if os.path.exists(SP):
        os.remove(SP)
