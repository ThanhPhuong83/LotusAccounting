import concurrent.futures as cf, datetime, json, os, subprocess, sys, time, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Rà soát toàn hệ thống 20/12/2026 (docs/RA_SOAT_20261220.md): mã bản ghi của đơn vị khác chỉ nhận "không tìm thấy" (không lộ số chứng từ); quan hệ hợp nhất
# chỉ hiện với người vào được cả hai bên; nhiều lượt gọi cùng lúc không làm cạn kết nối; dữ liệu gửi thiếu báo 400 / 415 thay vì lỗi hệ thống; header bảo vệ;
# tên đăng nhập không có trả lời chậm như tên có thật. Chạy: python tests/live/t390.py run | clean. Đơn vị T390, T390B.
B = os.environ.get("ERP_API", "http://localhost:5190") + "/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state390.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
bad = []
TODAY = datetime.date.today()
USERS = ("t390b",)
PW = "T390@pass1x"


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-At", "-q"], input=q, capture_output=True, text=True, encoding="utf-8",
                       env={**os.environ, "PGCLIENTENCODING": "UTF8"})
    return (r.stdout + r.stderr).strip()


def call(method, path, body=None, expect=200, tok=None):
    data, hd = None, dict(H)
    if tok:
        hd["Authorization"] = "Bearer " + tok
    if body is not None:
        data = json.dumps(body).encode()
        hd["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=hd, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, b = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, b = e.code, e.read()
    txt = b.decode("utf-8", "replace")
    good = code in expect if isinstance(expect, tuple) else code == expect or (expect == 200 and code == 204)
    if not good or code >= 400:
        print(f"{'OK ' if good else 'BAD'} {method} {path} -> {code} {txt[:300]}")
    if not good:
        save(); print("DỪNG: bước trên không làm được"); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        bad.append(msg)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
TO = TODAY.isoformat()
step = sys.argv[1] if len(sys.argv) > 1 else "run"
if step == "run":
    co = lambda c, n: call("POST", "/companies", {"code": c, "name": n, "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                                  "cashier": None, "start_date": TODAY.replace(month=1, day=1).isoformat(), "is_active": True})["id"]
    a, b = co("T390", "Đơn vị có dữ liệu"), co("T390B", "Đơn vị của người ngoài")
    st.update(cid=a, cidb=b); save()
    H["X-Company-Id"] = str(a)
    wh = call("POST", "/warehouses", {"code": "K1", "name": "Kho", "address": None, "is_active": True})["id"]
    it = call("POST", "/items", {"code": "H1", "name": "Hàng", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"})["id"]
    ncc = call("POST", "/partners", {"code": "NCC", "name": "Nhà cung cấp", "tax_code": None, "is_customer": False, "is_supplier": True, "is_employee": False, "is_active": True})["id"]
    po = call("POST", "/orders", {"kind": "PO", "order_no": "BI-MAT-01", "order_date": TO, "delivery_date": TO, "partner_id": ncc, "description": None, "status": "open", "valid_until": None,
                                  "lines": [{"item_id": it, "quantity": 5, "unit_price": 1000, "description": None, "discount_rate": None, "vat_rate": 10, "warehouse_id": wh}]})["id"]
    call("POST", "/trade-vouchers", {"voucher_type": "MH", "voucher_no": None, "voucher_date": TO, "posting_date": TO, "partner_id": ncc, "partner_name": None, "partner_address": None,
                                     "contact_person": None, "description": "MH", "header_account": None, "invoice_series": None, "invoice_no": None, "invoice_date": TO, "due_date": None,
                                     "order_id": po, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "cost_method": None, "costs": None,
                                     "lines": [{"item_id": it, "quantity": 5, "unit_price": 1000, "warehouse_id": wh, "to_warehouse_id": None, "description": None, "discount_rate": None,
                                                "discount_amount": None, "account": None, "job_id": None, "order_line_id": None, "vat_rate": 10}]})
    link = call("POST", "/consolidation-links", {"parent_company_id": a, "subsidiary_company_id": b, "ownership_percent": 80, "acquisition_date": TODAY.replace(month=1, day=1).isoformat(),
                                                 "investment_cost": 777000000, "equity_at_acquisition": 900000000, "goodwill_years": 10, "note": None, "method": "full"})["id"]
    call("POST", f"/consolidation-links/{link}/changes", {"change_date": TO, "ownership_percent": 70, "consideration": 55000000, "note": None, "loses_control": False})

    # ---------------- người có đủ quyền nhưng chỉ ở đơn vị B
    perms = [p["code"] if isinstance(p, dict) else p for p in call("GET", "/permissions")]
    rid = call("POST", "/roles", {"code": "T390B", "name": "Mọi quyền nghiệp vụ", "permissions": [p for p in perms if p not in ("sys.admin", "ai.admin")]})["id"]
    uid = call("POST", "/users", {"must_change_password": False, "username": "t390b", "full_name": "Người đơn vị B", "email": None, "password": PW, "role_id": rid, "is_admin": False,
                                  "is_active": True, "company_ids": [b]})["id"]
    tb = call("POST", "/auth/login", {"username": "t390b", "password": PW})["token"]
    call("DELETE", f"/orders/{po}", expect=409)   # đúng đơn vị: được biết lý do
    H["X-Company-Id"] = str(b)
    real, none = call("DELETE", f"/orders/{po}", expect=404, tok=tb), call("DELETE", "/orders/999999999", expect=404, tok=tb)
    check(real == none, "xoá đơn của đơn vị khác: trả lời y hệt mã không có")
    rows = call("GET", "/consolidation-links", tok=tb)
    check(not [r for r in rows if r["id"] == link], "quan hệ hợp nhất: người chỉ vào được công ty con không thấy giá mua")
    call("GET", f"/consolidation-links/{link}/changes", expect=404, tok=tb)
    call("GET", "/orders?kind=PO", expect=200, tok=tb)
    H["X-Company-Id"] = str(a)
    call("GET", "/orders?kind=PO", expect=403, tok=tb)
    r = call("GET", f"/users")
    call("PUT", f"/users/{uid}", {"must_change_password": False, "username": "t390b", "full_name": "Người đơn vị B", "email": None, "password": None, "role_id": rid, "is_admin": False,
                                  "is_active": True, "company_ids": [a, b]})
    tb = call("POST", "/auth/login", {"username": "t390b", "password": PW})["token"]
    check([r for r in call("GET", "/consolidation-links", tok=tb) if r["id"] == link], "vào được cả hai bên: thấy quan hệ hợp nhất")
    check(len(call("GET", f"/consolidation-links/{link}/changes", tok=tb)) == 1, "… và các lần thay đổi tỷ lệ")

    # ---------------- dữ liệu gửi thiếu: báo rõ, không phải lỗi hệ thống
    for m, p, b_, code in (("POST", "/trade-vouchers", {}, 400), ("PUT", "/cycle-count/policy", {}, 400), ("DELETE", "/payroll/batches/2026/83", None, 400),
                           ("POST", "/purchase-xml/parse-batch", {}, 415), ("POST", "/input-invoices/upload", {}, 415)):
        call(m, p, b_, expect=code)

    # Thiếu ngày hoặc gõ dở năm (0026): trước đây lưu thành 01/01/0001 rồi hiện ở Việc cần làm.
    for p, b_ in (("/customs-norms", {}), ("/customs-settlements", {"kind": "SXXK"}), ("/cash-counts", {"account": "1111"}), ("/inventory-provisions", {"account": "2294"}),
                  ("/orders", {"kind": "PO", "order_date": "0026-12-20", "partner_id": 1, "lines": []}), ("/production-orders/rework", {"quantity": 1})):
        r = call("POST", p, b_, expect=400)
        check("ngày" in r["message"].lower(), f"{p} thiếu / sai ngày: {r['message']}")
    call("PUT", "/periods/2/1", {"locked": False}, expect=400)

    # ---------------- nhiều người cùng lúc: trước đây mỗi lượt giữ 2 kết nối, quá giới hạn vùng kết nối là treo 15 giây rồi lỗi
    PATHS = ("/orders?kind=PO", "/warehouses", "/notifications", "/reports/trial-balance?from=2026-01-01&to=2026-12-31", "/todo")
    def one(i):
        t = time.time()
        rq = urllib.request.Request(B + PATHS[i % len(PATHS)], headers=dict(H))
        try:
            with urllib.request.urlopen(rq, timeout=40) as x:
                x.read(); return x.status, time.time() - t
        except urllib.error.HTTPError as e:
            return e.code, time.time() - t
    with cf.ThreadPoolExecutor(150) as ex:
        out = list(ex.map(one, range(600)))
    bad_codes = sorted({c for c, _ in out} - {200, 429})
    check(not bad_codes and max(d for _, d in out) < 14, f"600 lượt, 150 cùng lúc: mã {sorted({c for c, _ in out})}, lâu nhất {max(d for _, d in out):.1f} s")

    # ---------------- header bảo vệ, thời gian trả lời đăng nhập sai
    for p in ("/ping", "/orders?kind=PO", "/khong-co"):
        rq = urllib.request.Request(B + p, headers=dict(H))
        try:
            h = urllib.request.urlopen(rq).headers
        except urllib.error.HTTPError as e:
            h = e.headers
        check(h["X-Content-Type-Options"] == "nosniff" and h["X-Frame-Options"] == "DENY" and "frame-ancestors 'none'" in (h["Content-Security-Policy"] or ""), f"header bảo vệ {p}")
    def wrong(u):
        t = time.time()
        try:
            urllib.request.urlopen(urllib.request.Request(B + "/auth/login", method="POST", data=json.dumps({"username": u, "password": "sai"}).encode(), headers={"Content-Type": "application/json"}))
        except urllib.error.HTTPError as e:
            e.read()
        return time.time() - t
    known, unknown = min(wrong("t390b") for _ in range(2)), min(wrong(f"t390-khong-co-{i}") for i in range(3))
    check(unknown > known * 0.5, f"tên không có trả lời chậm như tên có thật ({unknown * 1000:.0f} / {known * 1000:.0f} ms)")
elif step == "clean":
    for code in ("T390B", "T390"):
        cid = sql(f"select id from companies where code = '{code}'")
        if cid:
            print(sql(f"delete from consolidation_links where parent_company_id = {cid} or subsidiary_company_id = {cid}; "
                      + "".join(f"delete from {t} where company_id = {cid}; " for t in ("vouchers", "orders", "items", "partners", "warehouses", "audit_log"))
                      + f"delete from companies where id = {cid}"))
    for u in USERS:
        uid = sql(f"select id from users where username = '{u}'")
        if uid:
            print(sql(f"delete from audit_log where user_id = {uid}; delete from user_companies where user_id = {uid}; delete from users where id = {uid}"))
        rid = sql(f"select id from roles where code = '{u.upper()}'")
        if rid:
            print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{rid}'; delete from roles where id = {rid}"))
    if sql("select count(*) from companies where code in ('T390', 'T390B')") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
print(f"{len(bad)} không đạt"); sys.exit(1 if bad else 0)
