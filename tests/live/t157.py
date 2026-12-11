import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: tạo quy trình phê duyệt mẫu (màn Quy trình phê duyệt › Tạo quy trình mẫu). run: tạo đơn vị thử; chạy ui/erp-157-shot.js <cid> (bấm tạo trên web);
# check: kiểm 5 quy trình (chưa dùng, vai trò KTT / Giám đốc mới, hạn mức, tuỳ chọn tự động), chưa dùng thì không chặn ghi sổ; clean: xoá (cả vai trò Giám đốc nếu do thử tạo).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state157.json")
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



if step == "run":
    cid = call("POST", "/companies", {"code": "T157", "name": "Don vi thu quy trinh mau", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid
    st["had_gd"] = sql("select count(*) from roles where code = 'GIAMDOC'") != "0"
    save()
    print("CID", cid)
elif step == "check":
    # Sau ui/erp-157-shot.js: 5 quy trình mẫu, chưa dùng, cấp theo vai trò KTT / Giám đốc (vai trò mới tạo), hạn mức đúng.
    cid = st["cid"]
    H["X-Company-Id"] = str(cid)
    R = {r["name"]: r for r in call("GET", "/approval-rules")}
    check(len(R) == 5 and not any(r["is_active"] for r in R.values()), f"5 quy trình mẫu, chưa dùng ({len(R)})")
    gd = int(sql("select id from roles where code = 'GIAMDOC'"))
    ktt = int(sql("select id from roles where code = 'KTT'"))
    check(sorted(sql(f"select permissions::text from roles where id = {gd}").strip("{}").split(",")) == ["cat.view", "report.view", "voucher.view"],
          "vai trò Giám đốc: chỉ xem (duyệt được)")
    p = R["Chi tiền (phiếu chi, giấy báo nợ)"]
    check(p["doc_types"] == ["PC", "BN"] and [(s["role_id"], s["max_amount"]) for s in p["steps"]] == [(ktt, 20_000_000), (gd, None)]
          and p["auto_post"] and p["auto_submit"] and p["skip_submitter"] and p["auto_recurring"], "chi tiền: KTT ≤ 20tr → GĐ, đủ tuỳ chọn tự động")
    q = R["Đề nghị chi, tạm ứng"]
    check(q["doc_kind"] == "cash_request" and [(s["role_id"], s["max_amount"]) for s in q["steps"]] == [(ktt, 10_000_000), (gd, None)]
          and q["auto_submit"] and not q["auto_post"] and not q["auto_recurring"], "đề nghị chi: KTT ≤ 10tr → GĐ, tự gửi")
    o = R["Đơn mua hàng"]
    check(o["doc_kind"] == "order" and o["doc_types"] == ["PO"] and [(s["role_id"], s["max_amount"]) for s in o["steps"]] == [(ktt, 50_000_000), (gd, None)],
          "đơn mua: KTT ≤ 50tr → GĐ")
    s_ = R["Báo giá, đơn bán giá trị lớn"]
    check(s_["min_amount"] == 100_000_000 and sorted(s_["doc_types"]) == ["QT", "SO"] and [x["role_id"] for x in s_["steps"]] == [gd], "báo giá / đơn bán từ 100tr: GĐ")
    k = R["Phiếu kế toán (bút toán điều chỉnh)"]
    check(k["doc_types"] == ["PK"] and [x["role_id"] for x in k["steps"]] == [ktt] and k["note"], "phiếu kế toán: KTT, có ghi chú mô tả")
    # Chưa dùng → ghi sổ phiếu chi không bị chặn.
    call("POST", "/vouchers", {"voucher_type": "PT", "voucher_date": "2026-01-02", "description": "Rut tien", "currency": "VND", "exchange_rate": 1, "post": True,
                               "header_account": "1111", "lines": [{"credit_account": "3388", "amount": 50_000_000}]})
    r = call("POST", "/vouchers", {"voucher_type": "PC", "voucher_date": "2026-01-05", "description": "Chi", "currency": "VND", "exchange_rate": 1, "post": True,
                                   "header_account": "1111", "lines": [{"debit_account": "6422", "amount": 30_000_000}]})
    check(r["approval"] is None, "quy trình chưa dùng: phiếu chi ghi sổ bình thường")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from approval_requests where company_id = {cid}; delete from approval_rules where company_id = {cid}; delete from fiscal_periods where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    if not st.get("had_gd", True):
        gd = sql("select id from roles where code = 'GIAMDOC'")
        if gd:
            print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{gd}'; delete from roles where id = {gd}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from roles"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
