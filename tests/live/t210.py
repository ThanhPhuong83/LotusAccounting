# Thử live (163): danh mục việc khoá sổ cuối kỳ — tuỳ chọn (ngày làm việc, báo trước, bắt buộc có danh mục), nạp việc gợi ý, kiểm mẫu việc (trùng tên,
# người duyệt = người phụ trách, người ngoài đơn vị, mục gắn kèm sai, phụ thuộc vòng, xoá việc là việc trước), phân công, sinh danh mục tháng 03/2026
# (hạn theo ngày làm việc / ngày lịch trừ ngày lễ, việc cuối quý có, việc cuối năm không), việc gắn nghiệp vụ / mục kiểm tra tự hoàn thành, chặn hoàn
# thành khi mục gắn kèm mức cao, phụ thuộc chặn bắt đầu, quyền (người phụ trách / người duyệt / quản lý), duyệt 2 bước (không tự duyệt, trả lại), nghiệp vụ
# đổi số liệu → hệ thống mở lại + mở lại việc sau, không áp dụng, việc riêng của kỳ, tệp đính kèm, chặn khoá sổ (quản trị khoá vượt có lý do), kỳ khoá
# chỉ xem, bắt buộc có danh mục, việc cần làm, tổng quan năm, nhật ký.
# Chạy: python -I tests/live/t210.py run | clean (run để lại dữ liệu cho ui/erp-210-shot.js).
import json, os, subprocess, sys, urllib.parse, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state210.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, h=None, files=None):
    data, headers = None, dict(h or H)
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
    txt = out.decode("utf-8", "replace")
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:400] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    if code >= 400:
        return json.loads(txt).get("message", txt) if txt.startswith("{") else txt
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def login(user, pw):
    return "Bearer " + call("POST", "/auth/login", {"username": user, "password": pw})["token"]


H["Authorization"] = login("admin", "Admin@123")
step = sys.argv[1]


def user(code, perms, cid, companies=None):
    rid = call("POST", "/roles", {"code": code, "name": f"Vai tro {code}", "permissions": perms})["id"]
    st.setdefault("roles", []).append(rid); save()
    uid = call("POST", "/users", {"must_change_password": False, "username": code.lower(), "full_name": f"Nguoi dung {code}", "email": None, "password": "Thu@123456", "role_id": rid,
                                  "is_admin": False, "is_active": True, "company_ids": [cid] if companies is None else companies})["id"]
    st.setdefault("users", []).append(uid); save()
    return uid


def hdr(code):
    return {"X-Company-Id": str(st["cid"]), "Authorization": login(code.lower(), "Thu@123456")}


def pk(d, debit, credit, amount, post=True):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": None, "partner_name": None,
                                      "partner_address": None, "contact_person": None, "description": f"PK {debit}/{credit}", "currency": None, "exchange_rate": None,
                                      "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": post,
                                      "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": "Thu 210",
                                                 "partner_id": None, "job_id": None, "vat_rate": None, "vat_base": None}]})["id"]


def tpl_body(t, **kw):
    b = {k: t[k] for k in ("sort_order", "group_name", "title", "description", "owner_user_id", "approver_user_id", "frequency", "due_mode", "due_offset",
                           "due_day", "due_months", "required", "link_type", "link_key", "route", "is_active", "depends_on")}
    b.update(kw)
    return b


def period(y=2026, m=3, h=None):
    return call("GET", f"/close/{y}/{m}", h=h)


def task(title, y=2026, m=3):
    return next(t for t in period(y, m)["tasks"] if t["title"] == title)


def act(title, action, note=None, h=None, expect=200):
    return call("POST", f"/close/tasks/{task(title)['id']}/action", {"action": action, "note": note}, h=h, expect=expect)


Q = "Đối chiếu sổ quỹ tiền mặt với biên bản kiểm kê quỹ"
NH = "Đối chiếu tiền gửi ngân hàng với sao kê"
GS = "Ghi sổ đủ chứng từ trong tháng"
GX = "Tính giá xuất kho"
KH = "Trích khấu hao TSCĐ"
GT = "Tính giá thành sản phẩm"
TK = "Lập và nộp tờ khai thuế GTGT"
KC = "Kết chuyển lãi lỗ"
BT = "Soát xét chứng từ bất thường"
BC = "Lập báo cáo quản trị tháng"
DG = "Đánh giá lại số dư ngoại tệ"
CNQ = "Đối chiếu công nợ cuối quý với khách hàng lớn"

if step == "run":
    cid = call("POST", "/companies", {"code": "T210", "name": "Don vi thu danh muc khoa so", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    # Ngày lễ của đơn vị: 02/04/2026 (giả định để thử lịch).
    sql(f"insert into company_settings(company_id, holidays) values ({cid}, '{{2026-04-02}}') on conflict (company_id) do update set holidays = excluded.holidays")
    KT = user("KT210", ["voucher.view", "voucher.edit"], cid)
    KTT = user("KTT210", ["voucher.view", "close.manage", "period.lock"], cid)
    NV = user("NV210", ["voucher.view"], cid)
    NGOAI = user("NGOAI210", ["voucher.view"], cid, companies=[])
    st.update(kt=KT, ktt=KTT, nv=NV); save()
    hKT, hKTT, hNV = hdr("KT210"), hdr("KTT210"), hdr("NV210")

    # ---- tuỳ chọn
    s = call("GET", "/close/settings")
    check((s["work_days"], s["remind_days"], s["require_checklist"]) == ("1111100", 2, False), f"tuỳ chọn mặc định ({s})")
    call("PUT", "/close/settings", {"work_days": "1111100", "remind_days": 2, "require_checklist": False}, h=hNV, expect=403)
    call("PUT", "/close/settings", {"work_days": "0000000", "remind_days": 2, "require_checklist": False}, h=hKTT, expect=400)
    call("PUT", "/close/settings", {"work_days": "1111100", "remind_days": 31, "require_checklist": False}, h=hKTT, expect=400)

    # ---- mẫu việc
    call("POST", "/close/templates/suggested", h=hKT, expect=403)
    r = call("POST", "/close/templates/suggested", h=hKTT)
    check(r["added"] == 19, f"nạp 19 việc gợi ý ({r})")
    check(call("POST", "/close/templates/suggested", h=hKTT)["added"] == 0, "nạp lại: không thêm trùng")
    tpls = {t["title"]: t for t in call("GET", "/close/templates")}
    check(tpls[TK]["due_text"] == "Ngày 20 tháng sau" and tpls[Q]["due_text"] == "1 ngày làm việc sau cuối tháng", "mô tả hạn")
    check(tpls[DG]["frequency"] == "yearly" and tpls[KC]["link_title"] == "Nghiệp vụ: Kết chuyển lãi lỗ", "việc cuối năm, nhãn gắn kèm")
    check(sorted(tpls[GT]["depends_on"]) == sorted([tpls[GX]["id"], tpls[KH]["id"], tpls["Phân bổ công cụ dụng cụ, chi phí trả trước"]["id"]]),
          "giá thành làm sau giá xuất, khấu hao, phân bổ")
    base = tpl_body(tpls[Q])
    call("POST", "/close/templates", dict(base, title=Q.upper()), h=hKTT, expect=409)
    call("POST", "/close/templates", dict(base, title="Viec moi", owner_user_id=KT, approver_user_id=KT), h=hKTT, expect=400)
    call("POST", "/close/templates", dict(base, title="Viec moi", owner_user_id=NGOAI), h=hKTT, expect=400)
    call("POST", "/close/templates", dict(base, title="Viec moi", link_type="check", link_key="khong-co"), h=hKTT, expect=400)
    call("POST", "/close/templates", dict(base, title="Viec moi", link_type="job", link_key=None), h=hKTT, expect=400)
    call("POST", "/close/templates", dict(base, title="Viec moi", due_mode="calendar", due_day=None), h=hKTT, expect=400)
    call("POST", "/close/templates", dict(base, title="Viec moi", route="<script>"), h=hKTT, expect=400)
    err = call("PUT", f"/close/templates/{tpls[GS]['id']}", tpl_body(tpls[GS], depends_on=[tpls[BC]["id"]]), h=hKTT, expect=400)
    check("vòng" in err, f"phụ thuộc vòng bị chặn ({err[:200]})")
    err = call("DELETE", f"/close/templates/{tpls[GS]['id']}", h=hKTT, expect=409)
    check("việc trước" in err, "không xoá mẫu là việc trước của mẫu khác")
    cnq = call("POST", "/close/templates", dict(base, title=CNQ, group_name="Mua bán, công nợ", frequency="quarterly", due_offset=5, owner_user_id=KT,
                                                approver_user_id=None, route=None, description="Gửi biên bản đối chiếu công nợ", depends_on=[tpls[GS]["id"]]),
               h=hKTT)["id"]
    tmp = call("POST", "/close/templates", dict(base, title="Viec tam", depends_on=[]), h=hKTT)["id"]
    call("DELETE", f"/close/templates/{tmp}", h=hKTT)
    # Phân công: mọi việc cho KT, trừ quỹ (duyệt KTT), báo cáo quản trị (KTT làm, KT duyệt), soát xét bất thường để trống.
    for t in call("GET", "/close/templates"):
        if t["id"] == cnq or t["title"] == BT:
            continue
        own, appr = (KTT, KT) if t["title"] == BC else (KT, KTT if t["title"] == Q else None)
        call("PUT", f"/close/templates/{t['id']}", tpl_body(t, owner_user_id=own, approver_user_id=appr), h=hKTT)

    # ---- số liệu tháng 03/2026: doanh thu, chi phí, một chứng từ nháp
    pk("2026-03-10", "1111", "5113", 10_000_000)
    pk("2026-03-15", "6427", "1111", 2_000_000)
    draft = pk("2026-03-20", "6427", "1111", 500_000, post=False)
    st["draft"] = draft; save()

    # ---- sinh danh mục
    call("POST", "/close/2026/3/generate", h=hKT, expect=403)
    g = call("POST", "/close/2026/3/generate", h=hKTT)
    check(g["added"] == 19, f"sinh 19 việc: 18 hằng tháng + 1 cuối quý, không có việc cuối năm ({g})")
    check(call("POST", "/close/2026/3/generate", h=hKTT)["added"] == 0, "sinh lại: không thêm trùng")
    p = period()
    tk = {t["title"]: t for t in p["tasks"]}
    check(DG not in tk and CNQ in tk, "việc cuối năm không có, việc cuối quý có ở tháng 3")
    due = {k: tk[k]["due_date"][:10] for k in (Q, NH, TK, KC, CNQ)}
    check(due == {Q: "2026-04-01", NH: "2026-04-03", TK: "2026-04-20", KC: "2026-04-08", CNQ: "2026-04-08"},
          f"hạn: 1 / 2 ngày làm việc (bỏ lễ 02/04), ngày 20 tháng sau, 5 ngày làm việc ({due})")
    check(tk[GT]["depends_on_titles"] == [GX, KH, "Phân bổ công cụ dụng cụ, chi phí trả trước"], f"phụ thuộc chép từ mẫu ({tk[GT]['depends_on_titles']})")
    auto = sorted(t["title"] for t in p["tasks"] if t["status"] == "done")
    check(auto == sorted([KH, "Phân bổ công cụ dụng cụ, chi phí trả trước", "Phân bổ doanh thu chưa thực hiện", "Trích lãi vay"]),
          f"nghiệp vụ không phát sinh: tự hoàn thành ({auto})")
    check(tk[KH]["auto"] and tk[KH]["completed_by_name"] == "Hệ thống", "tự hoàn thành ghi Hệ thống")
    check(tk[GS]["status"] == "todo" and tk[GS]["link_severity"] == "high", "còn chứng từ nháp: ghi sổ đủ chưa đạt (mức cao)")
    check(tk[GX]["status"] == "todo" and tk[GX]["blocked"], "giá xuất kho chờ việc ghi sổ (phụ thuộc)")
    check(tk[KC]["link_severity"] == "warn" and tk[KC]["status"] == "todo", "kết chuyển chưa thực hiện")
    check(p["summary"]["unassigned"] == 1 and p["summary"]["total"] == 19, f"tổng hợp ({p['summary']})")

    # ---- việc cần làm
    todo = {i["key"]: i for i in call("GET", "/todo")["items"]}
    check(todo.get("close-task-overdue", {}).get("count", 0) == 15, f"việc khoá sổ quá hạn ({todo.get('close-task-overdue')})")
    check(todo.get("close-task-unassigned", {}).get("count") == 1, "việc chưa phân công")
    check("11/2026" in todo.get("close-checklist-missing", {}).get("title", ""), f"chưa sinh danh mục tháng 11/2026 ({todo.get('close-checklist-missing')})")

    # ---- quyền, phụ thuộc, mục gắn kèm
    act(Q, "start", h=hNV, expect=403)
    act(GX, "start", h=hKT, expect=400)
    err = act(GS, "complete", h=hKT, expect=400)
    check("mức cao" in err, "không hoàn thành tay khi mục gắn kèm mức cao")
    act(Q, "start", h=hKT)
    # Người quản lý (KTT) hoàn thành hộ rồi không tự duyệt.
    act(Q, "complete", h=hKTT)
    check(task(Q)["status"] == "review", "có người duyệt: chờ duyệt")
    act(Q, "approve", h=hKTT, expect=403)
    act(Q, "approve", h=hKT, expect=403)
    act(Q, "reject", h=hKTT, expect=400)
    act(Q, "reject", "Thiếu biên bản kiểm kê quỹ", h=hKTT)
    check(task(Q)["status"] == "in_progress", "trả lại: đang làm")
    qid = task(Q)["id"]
    call("POST", f"/close/tasks/{qid}/attachments", files=("bien-ban-kiem-ke-quy.pdf", b"%PDF-1.4\n%test\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF", "application/pdf"),
         h=hKT)
    act(Q, "complete", "Đã đính kèm biên bản", h=hKT)
    act(Q, "approve", h=hKTT)
    tq = task(Q)
    check(tq["status"] == "done" and tq["files"] == 1 and tq["approved_by_name"] == "Nguoi dung KTT210", "duyệt xong, có tệp")
    ev = call("GET", f"/close/tasks/{qid}/events")
    check([e["action"] for e in ev] == ["create", "start", "complete", "reject", "complete", "approve"], f"nhật ký việc ({[e['action'] for e in ev]})")
    act(NH, "na", "Không có", h=hKT, expect=403)
    act(NH, "na", None, h=hKTT, expect=400)
    act(NH, "na", "Đơn vị không có tài khoản ngân hàng", h=hKTT)
    act(NH, "restore", h=hKTT)
    act(NH, "na", "Đơn vị không có tài khoản ngân hàng", h=hKTT)

    # ---- ghi sổ chứng từ nháp → hệ thống hoàn thành chuỗi việc
    call("POST", f"/vouchers/{draft}/post")
    p = period(h=hKT)
    tk = {t["title"]: t for t in p["tasks"]}
    done = {k: tk[k]["status"] for k in (GS, GX, "Tồn kho khớp sổ cái", GT, BT, "Khấu trừ thuế GTGT", KC)}
    check(done == {GS: "done", GX: "done", "Tồn kho khớp sổ cái": "done", GT: "done", BT: "done", "Khấu trừ thuế GTGT": "done", KC: "todo"},
          f"sau khi ghi sổ: chuỗi việc tự hoàn thành, kết chuyển còn chờ ({done})")

    # ---- kết chuyển → tự hoàn thành; báo cáo (KTT làm, KT duyệt); chi phí mới → hệ thống mở lại kết chuyển + báo cáo
    act(BC, "start", h=hKT, expect=403)
    act(BC, "start", h=hKTT, expect=400)            # còn chờ kết chuyển
    call("POST", "/period-end/run", {"job": "closing", "year": 2026, "month": 3})
    check(task(KC)["status"] == "done" and task(KC)["auto"], "kết chuyển đã chạy: tự hoàn thành")
    act(BC, "complete", "Đã trình giám đốc", h=hKTT)
    act(BC, "approve", h=hKT)
    check(task(BC)["status"] == "done", "báo cáo quản trị đã duyệt")
    pk("2026-03-25", "6427", "1111", 300_000)
    p = period()
    tk = {t["title"]: t for t in p["tasks"]}
    check(tk[KC]["status"] == "in_progress" and tk[KC]["link_severity"] == "high", f"chứng từ mới: kết chuyển mở lại ({tk[KC]['status']}, {tk[KC]['link_severity']})")
    check(tk[BC]["status"] == "in_progress", "báo cáo làm sau kết chuyển cũng mở lại")
    ev = call("GET", f"/close/tasks/{tk[BC]['id']}/events")
    check(ev[-1]["user_name"] == "Hệ thống" and "Mở lại do việc trước" in (ev[-1]["note"] or ""), f"nhật ký mở lại theo ({ev[-1]})")
    call("POST", "/period-end/run", {"job": "closing", "year": 2026, "month": 3})
    check(task(KC)["status"] == "done", "kết chuyển lại: tự hoàn thành lại")

    # ---- việc riêng của kỳ
    gx = task(GX)["id"]
    body = {"sort_order": 500, "group_name": "Kho", "title": "Kiểm kê kho cuối quý", "description": None, "owner_user_id": KT, "approver_user_id": None,
            "due_date": "2026-04-03", "required": True, "link_type": None, "link_key": None, "route": "inventory/stocktake", "depends_on": [gx], "note": None}
    call("POST", "/close/2026/3/tasks", body, h=hKT, expect=403)
    kk = call("POST", "/close/2026/3/tasks", body, h=hKTT)["id"]
    err = call("PUT", f"/close/tasks/{gx}", dict(body, title=GX, group_name="Kho", depends_on=[kk], sort_order=50, route="inventory/recalc-cost",
                                                link_type="check", link_key="cost-recalc"), h=hKTT, expect=400)
    check("vòng" in err or "hoàn thành" in err, f"sửa việc: chặn ({err[:160]})")
    err = call("DELETE", f"/close/tasks/{gx}", h=hKTT, expect=409)
    check("việc trước" in err, "không xoá việc là việc trước")
    call("DELETE", f"/close/tasks/{kk}", h=hKTT)

    # ---- khoá sổ
    err = call("PUT", "/periods/2026/3", {"locked": True}, h=hKTT, expect=409)
    check("còn" in err and TK in err and CNQ in err and BC in err, f"khoá sổ bị chặn: liệt kê việc bắt buộc chưa xong ({err[:300]})")
    call("PUT", "/periods/2026/3", {"locked": True, "reason": "ngắn"}, expect=409)
    call("PUT", "/periods/2026/3", {"locked": True, "reason": "Khoá theo chỉ đạo của kế toán trưởng để nộp báo cáo"})
    ov_detail = sql(f"select detail from audit_log where company_id = {cid} and action = 'lock-override'")
    check("Lý do: Khoá theo chỉ đạo" in ov_detail and TK in ov_detail, f"nhật ký khoá vượt có lý do + việc chưa xong ({ov_detail[-120:]})")
    p = period()
    check(p["locked"] and not p["can_manage"], "kỳ khoá: chỉ xem")
    act(TK, "start", h=hKT, expect=400)
    call("POST", f"/close/tasks/{qid}/attachments", files=("them.pdf", b"%PDF-1.4\n%%EOF", "application/pdf"), h=hKT, expect=400)
    call("POST", "/close/2026/3/generate", h=hKTT, expect=400)
    call("PUT", "/periods/2026/3", {"locked": False})
    act(TK, "complete", h=hKT)
    act(BC, "complete", "Cập nhật số sau kết chuyển lại", h=hKTT)
    act(BC, "approve", h=hKT)
    cn = task(CNQ)
    call("PUT", f"/close/tasks/{cn['id']}", {k: cn[k] for k in ("sort_order", "group_name", "title", "description", "owner_user_id", "approver_user_id",
                                                                 "due_date", "link_type", "link_key", "route", "depends_on", "note")} | {"required": False},
         h=hKTT)
    p = period()
    check(p["summary"]["required_open"] == 0, f"không còn việc bắt buộc mở ({p['summary']})")
    call("PUT", "/periods/2026/3", {"locked": True}, h=hKTT)
    check(sql(f"select count(*) from audit_log where company_id = {cid} and action = 'lock-override'") == "1", "khoá đủ điều kiện: không ghi khoá vượt")
    call("PUT", "/periods/2026/3", {"locked": False})

    # ---- bắt buộc có danh mục
    call("PUT", "/close/settings", {"work_days": "1111100", "remind_days": 3, "require_checklist": True}, h=hKTT)
    err = call("PUT", "/periods/2026/4", {"locked": True}, h=hKTT, expect=409)
    check("Chưa sinh danh mục" in err, f"tháng 4 chưa có danh mục: chặn khoá ({err[:200]})")
    g4 = call("POST", "/close/2026/4/generate", h=hKTT)
    check(g4["added"] == 18, f"tháng 4: 18 việc hằng tháng ({g4})")
    call("DELETE", "/close/2026/4", h=hKT, expect=403)
    call("DELETE", "/close/2026/4", h=hKTT)
    call("PUT", "/close/settings", {"work_days": "1111100", "remind_days": 2, "require_checklist": False}, h=hKTT)
    call("PUT", "/periods/2026/4", {"locked": True}, h=hKTT)
    call("PUT", "/periods/2026/4", {"locked": False})

    # ---- tổng quan năm, mẫu bị xoá, nhật ký
    act(CNQ, "complete", "Đã gửi biên bản đối chiếu", h=hKT)
    ov = {m["month"]: m for m in call("GET", "/close/overview?year=2026")}
    check(ov[3]["has_checklist"] and ov[3]["total"] == 19 and ov[3]["finished"] == 19 and not ov[4]["has_checklist"], f"tổng quan năm ({ov[3]}, {ov[4]})")
    call("DELETE", f"/close/templates/{cnq}", h=hKTT)
    check(task(CNQ)["template_id"] is None, "xoá mẫu: việc đã sinh giữ lại")
    todo = {i["key"] for i in call("GET", "/todo")["items"]}
    check(not ({"close-task-overdue", "close-task-unassigned", "close-task-review"} & todo), f"việc cần làm hết việc khoá sổ tháng 3 ({todo})")
    n = sql(f"select count(*) from audit_log where company_id = {cid} and (action like 'close-%' or action like 'delete-close-%' or action = 'lock-override')")
    check(int(n) >= 40, f"nhật ký hệ thống ({n})")
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from close_checklists where company_id = {cid}; delete from close_task_templates where company_id = {cid}; "
                  f"delete from fiscal_periods where company_id = {cid}; delete from period_jobs where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; "
                  f"delete from company_settings where company_id = {cid}; delete from companies where id = {cid}"))
    for uid in st.get("users", []):
        print(sql(f"delete from audit_log where user_id = {uid}; delete from user_companies where user_id = {uid}; delete from users where id = {uid}"))
    for rid in st.get("roles", []):
        print(sql(f"delete from roles where id = {rid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
