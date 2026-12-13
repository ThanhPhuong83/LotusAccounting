import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: phê duyệt tự động (116) — hạn mức từng cấp (khoản ≤ hạn mức duyệt xong ở cấp đó), tự gửi duyệt khi lưu (lưu & ghi sổ bị chặn → nháp + gửi),
# cấp mà người lập là người duyệt tự qua (đủ cấp → ghi sổ), gửi duyệt tay cũng tự qua, chứng từ định kỳ tự duyệt / cần duyệt thì lập nháp + gửi,
# đề nghị chi tự gửi / tự duyệt. Tạo người dùng + vai trò thử (clean xoá).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state156.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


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
    st.setdefault("roles", []).append(rid); save()
    return rid


def user(code, rid, cid, email=None):
    uid = call("POST", "/users", {"must_change_password": False, "username": code.lower(), "full_name": f"Nguoi dung {code}", "email": email, "password": "Thu@123456", "role_id": rid,
                                  "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    st.setdefault("users", []).append(uid); save()
    return uid, {"X-Company-Id": str(cid), "Authorization": login(code.lower(), "Thu@123456")}


def pc(amount, post, h, vid=None, expect=200, date="2026-03-10"):  # noqa
    body = {"voucher_type": "PC", "voucher_date": date, "description": f"Chi phi {amount}", "currency": "VND", "exchange_rate": 1, "post": post,
            "header_account": "1111", "lines": [{"debit_account": "6422", "amount": amount, "description": "Chi phi quan ly"}]}
    return call("PUT", f"/vouchers/{vid}", body, expect=expect, h=h) if vid else call("POST", "/vouchers", body, expect=expect, h=h)


def doc(vid, h=None):
    return call("GET", f"/approvals/doc?voucherId={vid}", h=h)



def status(vid):
    return sql(f"select status from vouchers where id = {vid}")


def tpl(name, amount, auto_post=True):
    return {"name": name, "voucher_type": "PC", "partner_id": None, "contact_person": None, "description": "{ky}", "header_account": "1111", "bank_account_id": None,
            "frequency": "monthly", "day_of_month": 0, "start_date": "2026-09-01", "end_date": None, "auto_post": auto_post, "is_active": True,
            "lines": [{"debit_account": "6422", "credit_account": None, "amount": amount, "description": "Thue nha", "partner_id": None, "job_id": None}]}


def rule_body(rid=None, **kw):
    b = {"id": rid, "name": "Chi tien", "doc_kind": "voucher", "doc_types": ["PC"], "min_amount": 0, "is_active": True, "note": None, "auto_post": True,
         "auto_submit": True, "skip_submitter": True, "auto_recurring": True,
         "steps": [{"name": "Truong phong", "user_ids": [kw.pop("tp")], "max_amount": 50_000_000}, {"name": "Giam doc", "user_ids": [kw.pop("gd")]}]}
    b.update(kw)
    return b


def req(vid):
    return sql(f"select status||'|'||levels||'|'||current_level from approval_requests where voucher_id = {vid} order by id desc limit 1")


def acts(vid):
    return sql(f"select string_agg(x.action||':'||coalesce(x.level::text,'-'), ',' order by x.id) from approval_actions x join approval_requests a on a.id = x.request_id "
               f"where a.voucher_id = {vid}")


if step == "run":
    cid = call("POST", "/companies", {"code": "T156", "name": "Don vi thu phe duyet tu dong", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    call("POST", "/vouchers", {"voucher_type": "PT", "voucher_date": "2026-01-02", "description": "Rut tien ve quy", "currency": "VND", "exchange_rate": 1,
                               "post": True, "header_account": "1111", "lines": [{"credit_account": "3388", "amount": 900_000_000}]})
    perms = ["voucher.view", "voucher.edit", "voucher.post", "cat.view", "report.view"]
    r_kt = role("T156KT", perms)
    r_gd = role("T156GD", ["voucher.view", "cat.view"])
    kt, HKT = user("T156KT", r_kt, cid)
    tp, HTP = user("T156TP", r_kt, cid)   # trưởng phòng cũng lập chứng từ được
    gd, HGD = user("T156GD", r_gd, cid)

    # 1) Kiểm dữ liệu hạn mức: cấp cuối không có hạn mức, hạn mức tăng dần, không âm.
    bad = rule_body(tp=tp, gd=gd)
    bad["steps"][1]["max_amount"] = 100_000_000
    call("POST", "/approval-rules", bad, expect=400)
    bad = rule_body(tp=tp, gd=gd)
    bad["steps"][0]["max_amount"] = -1
    call("POST", "/approval-rules", bad, expect=400)
    bad = rule_body(tp=tp, gd=gd)
    bad["steps"] = [{"name": "A", "user_ids": [tp], "max_amount": 50_000_000}, {"name": "B", "user_ids": [kt], "max_amount": 30_000_000}, {"name": "C", "user_ids": [gd]}]
    call("POST", "/approval-rules", bad, expect=400)
    rid = call("POST", "/approval-rules", rule_body(tp=tp, gd=gd))["id"]
    R = next(x for x in call("GET", "/approval-rules") if x["id"] == rid)
    check(R["auto_submit"] and R["skip_submitter"] and R["auto_recurring"] and R["steps"][0]["max_amount"] == 50_000_000 and R["steps"][1]["max_amount"] is None,
          "quy trình lưu hạn mức cấp 1 + 3 tuỳ chọn tự động")

    # 2) Tự gửi duyệt khi lưu + hạn mức: 10tr ≤ 50tr → chỉ cần cấp 1.
    r = pc(10_000_000, True, HKT)
    v1 = r["id"]
    check(r["approval"] and r["approval"]["status"] == "pending" and not r["approval"]["posted"] and "cấp 1/1" in r["approval"]["message"],
          "lưu & ghi sổ 10tr → tự lưu nháp + gửi duyệt, cần 1 cấp: " + r["approval"]["message"])
    check(status(v1) == "draft" and req(v1) == "pending|1|1", "chứng từ nháp, lần duyệt 1 cấp")
    dd = doc(v1)
    check(len(dd["request"]["steps"]) == 2 and dd["request"]["levels"] == 1, "lần duyệt vẫn chụp đủ 2 cấp, levels = 1 (cấp 2 hiện 'không cần')")
    d = call("POST", f"/approvals/{dd['request']['id']}/approve", {"note": None}, h=HTP)
    check(d["final"] and d["posted"] and status(v1) == "posted", "trưởng phòng duyệt → xong, tự ghi sổ")

    # 3) 80tr > 50tr → 2 cấp.
    r = pc(80_000_000, True, HKT)
    v2 = r["id"]
    check(req(v2) == "pending|2|1" and "cấp 1/2" in r["approval"]["message"], "80tr → cần 2 cấp")
    q2 = doc(v2)["request"]["id"]
    check(not call("POST", f"/approvals/{q2}/approve", {"note": None}, h=HTP)["final"], "trưởng phòng duyệt cấp 1")
    check(call("POST", f"/approvals/{q2}/approve", {"note": None}, h=HGD)["posted"] and status(v2) == "posted", "giám đốc duyệt cấp 2 → ghi sổ")

    # 4) Người lập là người duyệt cấp 1: 30tr → tự duyệt xong + ghi sổ ngay.
    r = pc(30_000_000, True, HTP)
    v3 = r["id"]
    check(r["approval"]["status"] == "approved" and r["approval"]["posted"] and status(v3) == "posted" and "tự động" in r["approval"]["message"],
          "trưởng phòng lập 30tr → tự qua cấp của mình, ghi sổ luôn")
    check(acts(v3) == "submit:-,auto:1", "nhật ký: gửi + tự duyệt cấp 1")
    dec = json.loads(doc(v3)["request"]["steps"][0]["decision"])
    check(dec["action"] == "auto", "thanh duyệt: cấp 1 hiện 'tự duyệt'")
    # 70tr: cấp 1 tự qua, chờ giám đốc.
    r = pc(70_000_000, True, HTP)
    v4 = r["id"]
    check(req(v4) == "pending|2|2" and "cấp 2/2" in r["approval"]["message"] and status(v4) == "draft", "trưởng phòng lập 70tr → tự qua cấp 1, chờ giám đốc")
    check(call("POST", f"/approvals/{doc(v4)['request']['id']}/approve", {"note": None}, h=HGD)["posted"], "giám đốc duyệt → ghi sổ")
    # Giám đốc lập (không có quyền lập) — bỏ qua; người khác không phải người duyệt cấp → không tự qua (v1 đã kiểm).

    # 5) Tắt tự gửi duyệt → lưu & ghi sổ bị chặn như cũ; lưu nháp bình thường.
    call("POST", "/approval-rules", rule_body(rid, tp=tp, gd=gd, auto_submit=False))
    pc(5_000_000, True, HKT, expect=400)
    r = pc(5_000_000, False, HKT)
    check(r["approval"] is None and status(r["id"]) == "draft" and req(r["id"]) == "", "tắt tự gửi: lưu nháp, chưa gửi duyệt")
    # Gửi duyệt tay khi người gửi là người duyệt cấp 1 (20tr ≤ hạn mức) → duyệt xong + tự ghi sổ.
    v5 = pc(20_000_000, False, HTP)["id"]
    s5 = call("POST", "/approvals/submit", {"voucher_id": v5, "note": None}, h=HTP)
    check(s5["approved"] and s5["posted"] and status(v5) == "posted", "gửi duyệt tay: tự qua cấp người gửi, đủ cấp → ghi sổ")
    # Tắt "tự qua cấp người lập" → trưởng phòng lập vẫn phải chờ (người gửi không tự duyệt).
    call("POST", "/approval-rules", rule_body(rid, tp=tp, gd=gd, auto_submit=True, skip_submitter=False))
    r = pc(15_000_000, True, HTP)
    check(r["approval"]["status"] == "pending" and req(r["id"]) == "pending|1|1", "tắt tự qua: trưởng phòng lập phải chờ duyệt")
    call("POST", f"/approvals/{doc(r['id'])['request']['id']}/approve", {"note": None}, h=HTP, expect=403)

    # 6) Chứng từ định kỳ: bật tự duyệt → lập kỳ 09 ghi sổ luôn.
    call("POST", "/approval-rules", rule_body(rid, tp=tp, gd=gd))
    t = call("POST", "/voucher-templates", tpl("Thue nha", 12_000_000))["id"]
    g = call("POST", "/voucher-templates/generate", {"items": [{"template_id": t, "period": "2026-09"}]})
    check(g["created"] == 1 and g["results"][0]["ok"], "lập kỳ 09: " + g["results"][0]["message"])
    v6 = int(sql(f"select voucher_id from voucher_template_runs where template_id = {t} and period = '2026-09'"))
    check(status(v6) == "posted" and req(v6) == "approved|2|2" and acts(v6) == "auto:1,auto:2", "định kỳ: tự duyệt mọi cấp, ghi sổ")
    # Tắt tự duyệt định kỳ (vẫn tự gửi) → kỳ 10 lập nháp + gửi duyệt (không làm hỏng cả lượt).
    call("POST", "/approval-rules", rule_body(rid, tp=tp, gd=gd, auto_recurring=False))
    g = call("POST", "/voucher-templates/generate", {"items": [{"template_id": t, "period": "2026-10"}]})
    v7 = int(sql(f"select voucher_id from voucher_template_runs where template_id = {t} and period = '2026-10'"))
    check(g["created"] == 1 and "đã gửi duyệt" in g["results"][0]["message"] and status(v7) == "draft" and req(v7) == "pending|1|1",
          "định kỳ cần duyệt → nháp + gửi duyệt: " + g["results"][0]["message"])
    # Tắt cả tự gửi → kỳ 11 lập nháp, chưa gửi.
    call("POST", "/approval-rules", rule_body(rid, tp=tp, gd=gd, auto_recurring=False, auto_submit=False))
    g = call("POST", "/voucher-templates/generate", {"items": [{"template_id": t, "period": "2026-11"}]})
    v8 = int(sql(f"select voucher_id from voucher_template_runs where template_id = {t} and period = '2026-11'"))
    check(g["created"] == 1 and "gửi duyệt rồi mới" in g["results"][0]["message"] and status(v8) == "draft" and req(v8) == "", "định kỳ: lập nháp, chưa gửi duyệt")

    # 7) Đề nghị chi: tự gửi duyệt khi lưu; trưởng phòng lập → tự duyệt.
    crid = call("POST", "/approval-rules", {"name": "De nghi chi", "doc_kind": "cash_request", "doc_types": ["payment"], "min_amount": 0, "is_active": True,
                                           "note": None, "auto_submit": True, "skip_submitter": True, "steps": [{"name": "Truong phong", "user_ids": [tp]}]})["id"]
    body = {"kind": "payment", "request_date": "2026-11-27", "due_date": None, "partner_id": None, "requester": "Phong HC", "account": "6422",
            "amount": 2_000_000, "reason": "Mua van phong pham"}
    c1 = call("POST", "/cash-requests", body, h=HKT)
    check(c1["submitted"] and not c1["approved"] and sql(f"select status from cash_requests where id = {c1['id']}") == "submitted", "kế toán lưu đề nghị → tự gửi duyệt")
    c2 = call("POST", "/cash-requests", body, h=HTP)
    check(c2["approved"] and sql(f"select status from cash_requests where id = {c2['id']}") == "approved", "trưởng phòng lưu đề nghị → tự duyệt")
    rules = {x["id"]: x for x in call("GET", "/approval-rules")}
    check(not rules[crid]["auto_recurring"], "đề nghị: không có tự duyệt định kỳ")
    print("XONG")
elif step == "ui":
    # Chuẩn bị cho ui/erp-156-shot.js: quy trình tự động đủ tuỳ chọn; một chứng từ 10tr chờ cấp 1 (cấp 2 'không cần'), một chứng từ trưởng phòng tự qua cấp 1.
    cid = st["cid"]
    H["X-Company-Id"] = str(cid)
    ids = {r.split("|")[0]: int(r.split("|")[1]) for r in sql("select username||'|'||id from users where username like 't156%'").splitlines()}
    rid = int(sql(f"select id from approval_rules where company_id = {cid} and doc_kind = 'voucher'"))
    call("POST", "/approval-rules", rule_body(rid, tp=ids["t156tp"], gd=ids["t156gd"]))
    HKT = {"X-Company-Id": str(cid), "Authorization": login("t156kt", "Thu@123456")}
    HTP = {"X-Company-Id": str(cid), "Authorization": login("t156tp", "Thu@123456")}
    a = pc(11_000_000, True, HKT)["id"]
    b = pc(66_000_000, True, HTP)["id"]
    print("UI", sql(f"select voucher_no from vouchers where id = {a}"), sql(f"select voucher_no from vouchers where id = {b}"))
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from approval_requests where company_id = {cid}; delete from approval_rules where company_id = {cid}; "
                  f"delete from approval_delegations where company_id = {cid}; delete from cash_requests where company_id = {cid}; delete from voucher_templates where company_id = {cid}; delete from fiscal_periods where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    for uid in st.get("users", []):
        print(sql(f"delete from audit_log where user_id = {uid}; delete from user_companies where user_id = {uid}; delete from users where id = {uid}"))
    for rid in st.get("roles", []):
        print(sql(f"delete from roles where id = {rid}"))
    ids = st.get("users", []) + st.get("roles", [])
    if ids:
        print(sql("delete from audit_log where entity in ('user', 'role') and entity_id in (" + ",".join(f"'{i}'" for i in ids) + ")"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from roles"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
