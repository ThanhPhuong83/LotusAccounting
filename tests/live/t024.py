import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state024.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, files=None):
    headers = dict(H)
    data = None
    if files is not None:
        boundary = uuid.uuid4().hex
        name, content = files
        data = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\n"
                "Content-Type: application/vnd.openxmlformats-officedocument.spreadsheetml.sheet\r\n\r\n").encode() + content + f"\r\n--{boundary}--\r\n".encode()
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
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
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


def imp(kind, content, apply, replace=False):
    return call("POST", f"/import/{kind}?apply={'true' if apply else 'false'}&replace={'true' if replace else 'false'}", files=(f"{kind}.xlsx", content))



def ln(item, qty, price, vat=None):
    return {"item_id": item, "warehouse_id": None, "to_warehouse_id": None, "description": None, "quantity": qty, "unit_price": price,
            "discount_rate": None, "discount_amount": None, "vat_rate": vat, "account": None, "job_id": None, "order_line_id": None,
            "source_line_id": None, "source_opening_id": None}


def hd(date, partner, lines, post=True, override=False):
    return {"voucher_type": "HD", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": "Thu 024 HD", "header_account": "131",
            "invoice_series": None, "invoice_no": None, "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0,
            "post": post, "lines": lines, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None, "credit_override": override}


def so(partner, amount, item, status="open", override=False):
    return {"kind": "SO", "order_no": None, "order_date": "2026-12-01", "delivery_date": None, "partner_id": partner, "description": "Thu 024",
            "status": status, "currency": "VND", "exchange_rate": 1, "credit_override": override,
            "lines": [{"item_id": item, "description": None, "quantity": 1, "unit_price": amount, "discount_rate": None, "discount_amount": None, "vat_rate": None}]}


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
ADMIN = dict(H)
step = sys.argv[1]

if step == "run":
    cid = call("POST", "/companies", {"code": "T024", "name": "Don vi thu han muc", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Hạn thanh toán (ngày)", "Hạn mức nợ"],
                         [["KH01", "Khách hạn mức", "x", 30, 100_000_000], ["KH02", "Khách không hạn mức", "x", 30, ""]]), True)
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại"], [["DV1", "Dịch vụ thử", "Lần", "dịch vụ"]]), True)
    pid = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    dv = int(sql(f"select id from items where company_id = {cid} and code = 'DV1'"))
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"], [["131", "KH01", 80_000_000, ""], ["4111", "", "", 80_000_000]]), True)
    imp("opening-invoices", xlsx(["Tài khoản", "Mã đối tượng", "Số hoá đơn", "Ngày hoá đơn", "Hạn thanh toán", "Số còn nợ"],
                                 [["131", "KH01", "OI-1", "01/10/2025", "31/10/2025", 80_000_000]]), True)

    s = call("GET", "/credit/settings")
    check(s["mode"] == "warn" and s["block_overdue"], "mặc định: chỉ cảnh báo")
    c = call("GET", f"/credit/check?partnerId={pid['KH01']}&amount=30000000")
    print("   check:", {k: c[k] for k in ("limit", "balance", "after", "over_limit", "is_overdue", "blocked")}, c["messages"])
    check(c["over_limit"] and c["is_overdue"] and not c["blocked"] and c["after"] == 110_000_000, "kiểm tra: vượt 10tr + nợ quá hạn, không chặn ở chế độ cảnh báo")
    call("POST", "/trade-vouchers", hd("2026-12-01", pid["KH01"], [ln(dv, 1, 30_000_000)]))
    check(True, "chế độ cảnh báo: vẫn ghi sổ được")

    call("PUT", "/credit/settings", {"mode": "block", "block_overdue": True, "grace_days": 0})
    call("PUT", "/credit/settings", {"mode": "xx", "block_overdue": True, "grace_days": 0}, expect=400)
    r = call("POST", "/trade-vouchers", hd("2026-12-02", pid["KH01"], [ln(dv, 1, 5_000_000)]), expect=409)
    draft = call("POST", "/trade-vouchers", hd("2026-12-02", pid["KH01"], [ln(dv, 1, 5_000_000)], post=False))["id"]
    check(True, "nháp không bị chặn")
    # Ghi sổ từ lưới (POST /{id}/post) cũng phải kiểm hạn mức — trước đây lọt qua.
    call("POST", f"/trade-vouchers/{draft}/post", None, expect=409)
    check(sql(f"select status from vouchers where id = {draft}") == "draft", "ghi sổ hoá đơn nháp từ lưới khi vượt hạn mức: bị chặn (409), vẫn là nháp")
    n0 = sql(f"select count(*) from vouchers where company_id = {cid} and voucher_type = 'HD' and status = 'posted'")
    call("POST", "/trade-vouchers", hd("2026-12-02", pid["KH01"], [ln(dv, 1, 5_000_000)], override=True))
    check(sql(f"select count(*) from audit_log where company_id = {cid} and action = 'credit-override'") == "1"
          and int(sql(f"select count(*) from vouchers where company_id = {cid} and voucher_type = 'HD' and status = 'posted'")) == int(n0) + 1,
          "admin duyệt vượt: lưu được + ghi nhật ký")
    call("POST", "/trade-vouchers", hd("2026-12-03", pid["KH02"], [ln(dv, 1, 500_000_000)]))
    check(True, "khách không hạn mức, không nợ quá hạn: không chặn")
    # Hoá đơn ghi lùi ngày (hạn đã qua): chính nó không được tính là nợ quá hạn của khách — trước đây tự chặn mình.
    call("POST", "/trade-vouchers", hd("2026-01-05", pid["KH02"], [ln(dv, 1, 1_000_000)]))
    check(True, "hoá đơn lùi ngày đã quá hạn: không tự chặn chính nó")
    call("POST", "/trade-vouchers", hd("2026-12-03", pid["KH02"], [ln(dv, 1, 1_000_000)]), expect=409)
    check(True, "hoá đơn tiếp theo: bị chặn vì khách đã có nợ quá hạn")

    # Người dùng không có quyền duyệt vượt
    role = call("POST", "/roles", {"code": "T024KT", "name": "Ke toan thu 024", "permissions": ["voucher.view", "voucher.edit", "voucher.post", "cat.view", "report.view"]})["id"]
    st["role"] = role; save()
    user = call("POST", "/users", {"must_change_password": False, "username": "t024kt", "full_name": "Ke toan thu", "email": None, "password": "Thu024abc", "role_id": role,
                                    "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    st["user"] = user; save()
    tok = call("POST", "/auth/login", {"username": "t024kt", "password": "Thu024abc"})["token"]
    H["Authorization"] = "Bearer " + tok
    c = call("GET", f"/credit/check?partnerId={pid['KH01']}&amount=1000000")
    check(c["blocked"] and not c["can_override"], "người thường: báo bị chặn, không duyệt vượt được")
    r = call("POST", "/trade-vouchers", hd("2026-12-04", pid["KH01"], [ln(dv, 1, 1_000_000)], override=True), expect=409)
    H["Authorization"] = ADMIN["Authorization"]

    # Đơn bán hàng
    o = call("POST", "/orders", so(pid["KH01"], 50_000_000, dv, status="draft"))["id"]
    check(True, "đơn nháp không chặn")
    body = so(pid["KH01"], 50_000_000, dv); 
    call("PUT", f"/orders/{o}", body, expect=409)
    call("PUT", f"/orders/{o}", so(pid["KH01"], 50_000_000, dv, override=True))
    call("PUT", f"/orders/{o}", so(pid["KH01"], 50_000_000, dv))
    check(True, "sửa đơn đang mở không tăng tiền: không chặn lại")
    call("PUT", f"/orders/{o}", so(pid["KH01"], 60_000_000, dv), expect=409)
    c = call("GET", f"/credit/check?partnerId={pid['KH01']}&amount=60000000&orderId={o}")
    # Hạn mức tính cả đơn bán đang mở (5daf4f3): đơn đang sửa bỏ khỏi "đơn đang mở", tính đủ số mới — không tính hai lần.
    check(c["adding"] == 60_000_000 and c["open_orders"] == 0 and c["after"] == c["balance"] + 60_000_000,
          "kiểm tra đơn đang sửa: không tính trùng đơn cũ (bỏ khỏi đơn đang mở, tính số mới 60 tr)")

    # Không chặn nợ quá hạn + nâng hạn mức
    call("PUT", "/credit/settings", {"mode": "block", "block_overdue": False, "grace_days": 0})
    call("PUT", f"/partners/{pid['KH01']}", {"code": "KH01", "name": "Khách hạn mức", "is_customer": True, "is_supplier": False, "is_employee": False,
                                             "payment_terms_days": 30, "credit_limit": 1_000_000_000, "is_active": True}, expect=(200, 204))
    call("POST", "/trade-vouchers", hd("2026-12-05", pid["KH01"], [ln(dv, 1, 1_000_000)]))
    check(True, "tắt chặn nợ quá hạn + đủ hạn mức: ghi sổ được")

    ov = call("GET", "/credit/overview")
    print("   tổng hợp:", [(r["partner_code"], r["status"], r["credit_limit"], r["balance"], r["open_orders"], r["overdue"]) for r in ov["rows"]])
    k1 = [r for r in ov["rows"] if r["partner_code"] == "KH01"][0]
    check(k1["status"] == "overdue" and k1["balance"] == 116_000_000 and k1["open_orders"] == 50_000_000, "tổng hợp: KH01 nợ quá hạn, dư nợ 116tr, đơn mở 50tr")

elif step == "clean":
    cid = st.get("cid")
    if st.get("user"):
        print(sql(f"delete from audit_log where user_id = {st['user']}; delete from user_companies where user_id = {st['user']}; delete from users where id = {st['user']}"))
    if st.get("role"):
        print(sql(f"delete from roles where id = {st['role']}"))
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from users"), sql("select count(*) from roles"), sql("select count(*) from credit_settings"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
