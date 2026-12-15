import email, io, json, os, shutil, subprocess, sys, tempfile, time, urllib.request, urllib.error, uuid
from email import policy
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: nhập hoá đơn bán / phiếu kho từ Excel (/trade-import) — tự chọn lô bỏ lô hết hạn, đang thu hồi, phần chờ kiểm tra chất lượng;
# chứng từ cần duyệt báo ngay ở bước Kiểm tra: quy trình tự gửi duyệt → lưu nháp + gửi, không tự gửi → dòng lỗi, người nhập là người duyệt → ghi sổ luôn.
# Chạy: python -I tests/live/t284.py run | clean. ui/erp-293-shot.js <cid> chạy sau run, trước clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state284.json")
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


def xlsx(headers, rows):
    wb = openpyxl.Workbook()
    ws = wb.active
    ws.append(headers)
    for r in rows:
        ws.append(r)
    b = io.BytesIO()
    wb.save(b)
    return b.getvalue()


def imp(kind, content):
    return call("POST", f"/import/{kind}?apply=true&replace=false", files=(f"{kind}.xlsx", content, "application/octet-stream"))


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]



COLS = ["Loại chứng từ", "Số chứng từ", "Ngày chứng từ", "Mã đối tượng", "Ký hiệu hoá đơn", "Số hoá đơn", "TK công nợ / thanh toán", "Mã hàng", "Mã kho", "Mã kho nhận",
        "Lô xuất", "Số lượng", "Đơn giá", "Thuế suất GTGT", "Hạn dùng", "Serial"]


def row(t, item, qty, price=None, no=None, date="15/02/2026", partner=None, header=None, lot=None, to=None, expiry=None, serials=None, vat=None, inv=None):
    return [t, no, date, partner, "C26TX" if inv else None, inv, header, item, "K1", to, lot, qty, price, vat, expiry, serials]


def ti(rows, apply=True, post=True, expect=200):
    return call("POST", f"/trade-import?apply={str(apply).lower()}&post={str(post).lower()}", files=("hd.xlsx", xlsx(COLS, rows), "application/octet-stream"), expect=expect)


def nv():
    return int(sql(f"select count(*) from vouchers where company_id = {st['cid']}"))


def parts(vid):
    return sql(f"select string_agg(coalesce(s.lot_no, '-')||' '||t.quantity::float, ', ' order by t.line_no) "
               f"from trade_lines t left join trade_lines s on s.id = t.source_line_id where t.voucher_id = {vid}")


def status(vid):
    return sql(f"select v.status||' '||coalesce((select a.status from approval_requests a where a.voucher_id = v.id order by id desc limit 1), '-') from vouchers v where v.id = {vid}")


def msg(r, i=0):
    return r["items"][i]["message"] or ""


def rule(kind, auto, skip, minimum=0):
    rid = sql(f"select id from approval_rules where company_id = {st['cid']} and name = 'R{kind}'")
    admin = int(sql("select id from users where username = 'admin'"))
    call("POST", "/approval-rules", {"id": int(rid) if rid else None, "name": f"R{kind}", "doc_kind": "voucher", "doc_types": [kind], "min_amount": minimum, "is_active": True,
                                     "note": None, "auto_post": True, "auto_submit": auto, "skip_submitter": skip, "auto_recurring": False,
                                     "steps": [{"name": "Ke toan truong", "user_ids": [admin]}]})


if step == "run":
    cid = call("POST", "/companies", {"code": "T284", "name": "Don vi thu nhap Excel", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    sql(f"update warehouses set code = 'K1' where id = (select min(id) from warehouses where company_id = {cid})")
    call("POST", "/warehouses", {"code": "K2", "name": "Kho cach ly", "is_active": True})
    base = {"unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"}
    lo = call("POST", "/items", {**base, "code": "LO", "name": "Hang LO", "track_lot": True, "track_expiry": True})["id"]
    call("POST", "/items", {**base, "code": "SE", "name": "Hang SE", "track_serial": True})
    call("POST", "/partners", {"code": "KH", "name": "Khach", "is_customer": True, "is_supplier": True, "is_active": True})
    # Nhập: A hết hạn 10/02; B còn hạn 4; C còn hạn 6 (sẽ thu hồi); D còn hạn 20 (chờ kiểm 15).
    r = ti([row("NK", "LO", q, 1000, date="01/02/2026", lot=l, expiry=e) for l, q, e in (("A", 5, "10/02/2026"), ("B", 4, "30/06/2026"), ("C", 6, "31/07/2026"), ("D", 20, "31/12/2026"))]
           + [row("NK", "SE", 3, 1000, date="01/02/2026", serials="S1,S2,S3")])
    check(r["applied"] and r["pending"] == 0, "nhập kho 4 lô + 3 serial")
    lotid = {x.split("|")[0]: int(x.split("|")[1]) for x in sql(f"select lot_no||'|'||t.id from trade_lines t where t.item_id = {lo} and lot_no is not null").splitlines()}

    # ---- 1. Lô
    r = ti([row("HD", "LO", 5, 2000, partner="KH", vat=10)], apply=False)
    check(r["errors"] == 0 and nv() == 5, "kiểm tra: bán 5 ngày 15/02 hợp lệ dù lô A (sớm nhất) đã hết hạn; không ghi gì")
    r = ti([row("HD", "LO", 5, 2000, partner="KH", vat=10)])
    check(parts(r["items"][0]["voucher_id"]) == "B 4, C 1", "bán: bỏ lô hết hạn, tách B 4 + C 1")
    r = ti([row("HD", "LO", 1, 2000, partner="KH", lot="A")], apply=False)
    check(r["errors"] == 1 and "hết hạn" in msg(r), "ghi rõ lô hết hạn: báo đúng lý do — " + msg(r))
    r = ti([row("HD", "LO", 2, 2000, partner="KH", date="05/02/2026")], apply=False)
    check(r["errors"] == 0, "bán lùi ngày 05/02 khi lô A còn hạn: được")
    call("POST", "/lots/recalls", {"item_id": lo, "lot": "C", "recall_date": "2026-02-16", "reason": "thu", "block_lots": True})
    r = ti([row("HD", "LO", 3, 2000, partner="KH", date="16/02/2026")])
    check(parts(r["items"][0]["voucher_id"]) == "D 3", "bán: bỏ lô C đang thu hồi")
    r = ti([row("HD", "LO", 1, 2000, partner="KH", date="16/02/2026", lot="C")], apply=False)
    check(r["errors"] == 1 and "thu hồi" in msg(r), "ghi rõ lô thu hồi: báo đúng lý do — " + msg(r))
    sql(f"insert into qc_inspections(company_id, insp_no, voucher_id, line_no, item_id, warehouse_id, receipt_date, quantity, source) "
        f"select {cid}, 'KT284', voucher_id, line_no, item_id, warehouse_id, '2026-02-01', 15, 'NK' from trade_lines where id = {lotid['D']}")
    r = ti([row("HD", "LO", 3, 2000, partner="KH", date="17/02/2026")], apply=False)
    check(r["errors"] == 1 and "thiếu 1" in msg(r) and "chờ kiểm tra" in msg(r), "trừ phần chờ kiểm (17 − 15 = 2): " + msg(r))
    r = ti([row("XK", "LO", 6, date="17/02/2026", header="154"), row("XK", "LO", 6, date="17/02/2026", header="811"), row("CK", "LO", 6, date="17/02/2026", to="K2")], apply=False)
    print("   ", [(i["type"], i["action"], i["message"]) for i in r["items"]])
    sql(f"delete from qc_inspections where company_id = {cid}")
    r = ti([row("XK", "LO", 6, date="17/02/2026")])
    check(parts(r["items"][0]["voucher_id"]) == "A 5, D 1", "xuất sản xuất (TK trống = 621): bỏ lô thu hồi, vẫn lấy lô hết hạn như lập tay")
    r = ti([row("XK", "LO", 2, date="17/02/2026", header="811")])
    check(parts(r["items"][0]["voucher_id"]) == "C 2", "xuất huỷ 811: lấy cả lô thu hồi")
    r = ti([row("CK", "LO", 3, date="17/02/2026", to="K2")])
    check(parts(r["items"][0]["voucher_id"]) == "C 3", "chuyển kho cách ly: lấy cả lô thu hồi")

    # ---- 2. Duyệt
    three = [row("HD", "LO", 1, 5000, no="X1", partner="KH", date="18/02/2026"), row("HD", "LO", 2, 5000, no="X2", partner="KH", date="18/02/2026"),
             row("HD", "SE", 1, 9000, no="X3", partner="KH", date="18/02/2026", serials="S1")]
    rule("HD", False, False, 8000)   # X2 = 10.000, X3 = 9.000 cần duyệt; X1 = 5.000 không
    n = nv()
    r = ti(three, apply=False)
    check(r["errors"] == 2 and [i["action"] for i in r["items"]] == ["create", "error", "error"] and "RHD" in msg(r, 1) and "Ghi sổ luôn" in msg(r, 1),
          "không tự gửi duyệt + ghi sổ: bước Kiểm tra báo lỗi đúng dòng — " + msg(r, 1))
    r = ti(three)
    check(not r["applied"] and nv() == n, "nhập: không ghi gì")
    r = ti(three, apply=False, post=False)
    check(r["errors"] == 0 and not msg(r, 0) and "Gửi duyệt" in msg(r, 1), "nhập nháp: chỉ lưu ý — " + msg(r, 1))
    rule("HD", True, False, 8000)
    r = ti(three, apply=False)
    check(r["errors"] == 0 and r["pending"] == 2 and "khi nhập sẽ lưu nháp" in msg(r, 1) and nv() == n
          and sql(f"select count(*) from approval_requests where company_id = {cid}") == "0", "tự gửi duyệt: Kiểm tra báo trước 2 chứng từ, không ghi gì")
    r = ti(three)
    ids = [i["voucher_id"] for i in r["items"]]
    check(r["applied"] and r["pending"] == 2 and [status(v) for v in ids] == ["posted -", "draft pending", "draft pending"], "nhập: X1 ghi sổ, X2 X3 nháp chờ duyệt")
    check([i["voucher_no"] for i in r["items"]] == ["X1", "X2", "X3"] and parts(ids[1]) == "D 2"
          and sql(f"select count(*) from trade_line_serials s join trade_lines t on t.id = s.trade_line_id where t.voucher_id = {ids[2]}") == "1", "nháp giữ số chứng từ, lô, serial")
    check(sql(f"select count(*) from ledger_entries where voucher_id in ({ids[1]}, {ids[2]})") == "0" and sql(f"select count(*) from stock_entries where voucher_id in ({ids[1]}, {ids[2]})") == "0",
          "nháp chờ duyệt không có bút toán, không trừ kho")
    h = call("GET", "/import-history?source=trade-import")
    top = (h["rows"] if isinstance(h, dict) else h)[0]
    check("1 đã ghi sổ, 2 chờ duyệt" in json.dumps(top, ensure_ascii=False), "lịch sử nhập ghi số chờ duyệt")
    rule("HD", True, True, 8000)
    r = ti([row("HD", "LO", 2, 5000, no="X4", partner="KH", date="18/02/2026")])
    check(r["applied"] and r["pending"] == 0 and status(r["items"][0]["voucher_id"]) == "posted approved" and "Duyệt tự động" in msg(r), "người nhập là người duyệt: duyệt xong ghi sổ luôn")
    # Lỗi nghiệp vụ vẫn báo trước chuyện duyệt; một chứng từ lỗi thì không gửi duyệt gì.
    rule("HD", True, False, 8000)
    n, a = nv(), sql(f"select count(*) from approval_requests where company_id = {cid}")
    r = ti([row("HD", "LO", 2, 5000, no="X5", partner="KH", date="18/02/2026"), row("HD", "SE", 1, 9000, no="X6", partner="KH", date="18/02/2026")])
    check(r["errors"] == 1 and "serial" in msg(r, 1) and nv() == n and sql(f"select count(*) from approval_requests where company_id = {cid}") == a, "có chứng từ lỗi: không lập, không gửi duyệt — " + msg(r, 1))
    # Hạn mức nợ + duyệt: có quyền duyệt vượt → nháp chờ duyệt, không ghi nhật ký duyệt vượt.
    call("PUT", "/credit/settings", {"mode": "block", "block_overdue": False, "grace_days": 0, "include_orders": False})
    sql(f"update partners set credit_limit = 1 where company_id = {cid} and code = 'KH'")
    r = ti([row("HD", "LO", 2, 5000, no="X7", partner="KH", date="18/02/2026"), row("HD", "LO", 1, 1000, no="X8", partner="KH", date="18/02/2026")])
    v7, v8 = [i["voucher_id"] for i in r["items"]]
    check(status(v7) == "draft pending" and "Vượt hạn mức nợ" in msg(r, 0) and status(v8) == "posted -" and msg(r, 1).startswith("Duyệt vượt"), "vượt hạn mức: X7 nháp chờ duyệt, X8 duyệt vượt")
    check(sql(f"select string_agg(detail, ' ') from audit_log where company_id = {cid} and action = 'credit-override'").count("hoá đơn") == 1, "nhật ký duyệt vượt chỉ có hoá đơn đã ghi sổ")
    call("PUT", "/credit/settings", {"mode": "warn", "block_overdue": False, "grace_days": 0, "include_orders": False})
    # Thư báo: nhiều chứng từ gửi duyệt trong một lần nhập → mỗi người duyệt một thư.
    uid = call("POST", "/users", {"must_change_password": False, "username": "t284d", "full_name": "Nguoi duyet 284", "email": "t284d@test.local", "password": "T284@pass1",
                                  "role_id": next(r["id"] for r in call("GET", "/roles") if "sys.admin" not in r["permissions"]), "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    st["uid"] = uid; save()
    rr = int(sql(f"select id from approval_rules where company_id = {cid} and name = 'RHD'"))
    sql(f"update approval_steps set user_id = null, role_id = null, user_ids = array[{uid}] where rule_id = {rr}")
    call("PUT", "/mail/settings", {"enabled": True, "host": "localhost", "port": 2584, "use_tls": False, "username": None, "password_env": None, "from_address": "erp@test.local",
                                   "from_name": "ERP", "reply_to": None, "bcc": None, "signature": None})
    out = tempfile.mkdtemp(prefix="t284mail")
    sink = subprocess.Popen([sys.executable, os.path.join(os.path.dirname(os.path.abspath(__file__)), "smtp_sink.py"), out, "2584"])
    try:
        time.sleep(1)
        two = [row("HD", "LO", 1, 9000, no="X9", partner="KH", date="18/02/2026"), row("HD", "LO", 1, 8500, no="X10", partner="KH", date="18/02/2026")]
        ti(two, apply=False)
        check(not [f for f in os.listdir(out) if f.endswith(".eml")], "kiểm tra: không gửi thư")
        check(ti(two)["pending"] == 2, "nhập 2 hoá đơn chờ duyệt")
        mails = [email.message_from_bytes(open(os.path.join(out, f), "rb").read(), policy=policy.default) for f in os.listdir(out) if f.endswith(".eml")]
        text = " ".join(m.get_body(("html", "plain")).get_content() for m in mails)
        check(len(mails) == 1 and "2 chứng từ chờ bạn duyệt" in mails[0]["subject"] and "X9" in text and "X10" in text and "17.500" in text, "người duyệt nhận một thư liệt kê 2 chứng từ")
    finally:
        sink.kill()
        shutil.rmtree(out, ignore_errors=True)
    call("PUT", "/mail/settings", {"enabled": False, "host": "localhost", "port": 2584, "use_tls": False, "username": None, "password_env": None, "from_address": "erp@test.local",
                                   "from_name": "ERP", "reply_to": None, "bcc": None, "signature": None})
    # Tệp cho ui/erp-293-shot.js.
    open(os.path.join(OUT, "t284.xlsx"), "wb").write(xlsx(COLS, [row("HD", "LO", 1, 5000, no="U1", partner="KH", date="18/02/2026"), row("HD", "LO", 1, 9500, no="U2", partner="KH", date="18/02/2026")]))
    print("CID", cid)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from approval_requests where company_id = {cid}; delete from approval_rules where company_id = {cid}; delete from lot_recalls where company_id = {cid}; "
                  f"delete from stock_entries where company_id = {cid}; delete from trade_lines where source_line_id is not null and voucher_id in (select id from vouchers where company_id = {cid}); "
                  f"delete from vouchers where company_id = {cid}; delete from serials where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    if st.get("uid"):
        sql(f"delete from audit_log where user_id = {st['uid']}; delete from user_companies where user_id = {st['uid']}; delete from users where id = {st['uid']}")
    print(sql("select count(*) from users"), sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
