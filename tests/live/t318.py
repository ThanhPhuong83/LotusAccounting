import datetime, email, email.policy, glob, io, json, shutil, threading, time, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (259): in đơn mua hàng, đơn đặt hàng, báo giá, đề nghị mua ra PDF; gửi thư kèm PDF (máy chủ SMTP giả cổng 2618), mẫu thư riêng, chặn đơn nháp / huỷ / chưa duyệt, phạm vi dữ liệu.
# Chạy: python tests/live/t318.py run | clean (run ui: đợi Enter — ui/erp-326-shot.js). Đơn vị T318. Cần gói pypdf.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state318.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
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


import pypdf
BOX = "C:/temp/smtp318"


def day(n):
    return (datetime.date.today() + datetime.timedelta(days=n)).isoformat()


def vn(n):
    return (datetime.date.today() + datetime.timedelta(days=n)).strftime("%d/%m/%Y")


def mails():
    return [email.message_from_bytes(open(f, "rb").read(), policy=email.policy.default) for f in sorted(glob.glob(BOX + "/*.eml"), key=os.path.getmtime)]


def text(pdf):
    return " ".join(" ".join(p.extract_text() for p in pypdf.PdfReader(io.BytesIO(pdf)).pages).split())


def order(kind, partner, lines, **k):
    body = {"kind": kind, "order_no": None, "order_date": day(0), "delivery_date": day(7), "partner_id": partner, "description": None, "status": "open", "valid_until": None,
            "lines": [{"description": None, "discount_rate": None, "vat_rate": 10, **l} for l in lines], **k}
    return call("POST", "/orders", body)["id"]


if step == "run":
    shutil.rmtree(BOX, ignore_errors=True); os.makedirs(BOX)
    sink = subprocess.Popen([sys.executable, "-I", os.path.join(os.path.dirname(os.path.abspath(__file__)), "smtp_sink.py"), BOX, "2618"])
    try:
        cid = call("POST", "/companies", {"code": "T318", "name": "Đơn vị thử gửi đơn", "tax_code": "0101243150", "address": "1 Lê Lợi", "phone": "0281234567", "email": "ke.toan@t318.vn",
                                          "director": "Nguyễn Giám Đốc", "chief_accountant": None, "cashier": None, "start_date": day(-60), "is_active": True})["id"]
        st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
        W = lambda c, n, a: call("POST", "/warehouses", {"code": c, "name": n, "address": a, "is_active": True})["id"]
        w1, w2 = W("CH1", "Cửa hàng 1", "12 Trần Phú"), W("CH2", "Cửa hàng 2", None)
        P = lambda c, n, **k: call("POST", "/partners", {"code": c, "name": n, "tax_code": None, "is_customer": False, "is_supplier": False, "is_employee": False, "is_active": True, **k})["id"]
        ncc, kh, kh2, nv = P("N1", "Nhà cung cấp Một", is_supplier=True, email="ban.hang@ncc.vn", contact_person="Chị Lan", address="5 Hai Bà Trưng"), P("K1", "Khách <Hai>", is_customer=True, email="kh@khach.vn"), P("K2", "Khách Ba", is_customer=True), P("NV", "Nhân viên Tư", is_employee=True)
        I = lambda c, n, **k: call("POST", "/items", {"code": c, "name": n, "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average", **k})["id"]
        a, b = I("A", "Nước ngọt"), I("B", "Bánh quy")
        call("PUT", f"/items/{a}/units", {"units": [{"unit": "Thùng", "factor": 24, "is_sale_default": False, "is_purchase_default": False, "barcode": None}]})

        # ---- In
        po = order("PO", ncc, [{"item_id": a, "quantity": 10, "unit_price": 240000, "uom": "Thùng", "discount_rate": 5, "warehouse_id": w1}, {"item_id": b, "quantity": 3, "unit_price": 5000, "warehouse_id": w2}], description="Hàng tháng 12")
        pno = call("GET", f"/orders/{po}")["header"]["order_no"]; pdf = lambda i: text(call("GET", f"/orders/{i}/pdf", raw=True)); t = pdf(po)
        check(all(x in t for x in ("ĐƠN MUA HÀNG", pno, "Nhà cung cấp Một", "Chị Lan", "5 Hai Bà Trưng", "Thùng", "240.000", "2.400.000", "Cửa hàng 1, 12 Trần Phú", "Cửa hàng 2", vn(7), "Nguyễn Giám Đốc")), f"đơn mua: nhà cung cấp, đơn vị tính quy đổi, nơi giao, ngày giao ({t[:700]})")
        check("120.000" in t and "2.524.500" in t and "đồng chẵn" in t, "chiết khấu 120.000, tổng (2.400.000 − 120.000 + 15.000) × 1,1 = 2.524.500, có bằng chữ")
        so = order("SO", kh, [{"item_id": b, "quantity": 2, "unit_price": 12.5, "vat_rate": 0, "warehouse_id": w1}], currency="USD", exchange_rate=25000); t = pdf(so)
        check("ĐƠN ĐẶT HÀNG" in t and "12,5" in t and "Tổng cộng (USD) 25" in t and "đô la Mỹ" in t and "Cửa hàng 1" not in t and "Giao hàng tại" not in t, f"đơn bán ngoại tệ: theo USD, không in kho xuất nội bộ ({t[:500]})")
        qt = order("QT", kh, [{"item_id": b, "quantity": 2, "unit_price": 7000, "vat_rate": None}], valid_until=day(15), delivery_date=None); t = pdf(qt)
        check("BÁO GIÁ" in t and "hiệu lực đến: " + vn(15) in t and "KCT" in t and "Chiết khấu" not in t, "báo giá: hiệu lực đến, không chiết khấu thì không có cột")
        pr = order("PR", nv, [{"item_id": a, "quantity": 1, "unit_price": 10000}]); check("ĐỀ NGHỊ MUA HÀNG" in pdf(pr) and "Nhân viên Tư" in pdf(pr), "đề nghị mua")
        call("GET", "/orders/999999999/pdf", expect=404)

        # ---- Gửi thư
        E = lambda i, expect=200, **k: call("POST", f"/orders/{i}/email", {"to": None, "message": None, **k}, expect=expect)
        check("gửi thư" in E(po, expect=400)["message"].lower() and not mails(), "chưa bật gửi thư: báo rõ, không gửi")
        call("PUT", "/mail/settings", {"enabled": True, "host": "localhost", "port": 2618, "use_tls": False, "username": None, "password_env": None, "from_address": "mua.hang@t318.vn", "from_name": "Phong mua", "remind_overdue": False})
        d = call("GET", f"/orders/{po}/email"); check(d["to"] == "ban.hang@ncc.vn" and pno in d["subject"] and "xác nhận đơn hàng" in d["html"] and d["emailed_at"] is None, "xem trước thư đơn mua")
        E(po, message="Giao buổi sáng <nhé>"); m = mails()[-1]; att = list(m.iter_attachments()); html = m.get_body(("html",)).get_content()
        check("ban.hang@ncc.vn" in m["to"] and "Giao buổi sáng &lt;nhé&gt;" in html and [x.get_filename() for x in att] == [pno + ".pdf"] and "ĐƠN MUA HÀNG" in text(att[0].get_content()), f"thư tới nhà cung cấp, có lời nhắn, đính kèm PDF ({m['to']})")
        r = next(x for x in call("GET", f"/orders?kind=PO&from={day(-1)}&to={day(1)}") if x["id"] == po); check(r["emailed_at"] and r["emailed_to"] == "ban.hang@ncc.vn", "danh sách đơn: ghi lần gửi")
        check(sql(f"select count(*) from audit_log where company_id = {cid} and action = 'email'") == "1" and sql(f"select count(*) from mail_log where company_id = {cid} and kind = 'order' and status = 'sent'") == "1", "nhật ký gửi thư")
        E(qt, to="khac@khach.vn"); m = mails()[-1]; html = m.get_body(("html",)).get_content(); check("khac@khach.vn" in m["to"] and "Báo giá có hiệu lực đến ngày" in html and "Khách &lt;Hai&gt;" in html, "báo giá gửi địa chỉ khác, tên khách thoát ký tự HTML")
        q2 = order("QT", kh2, [{"item_id": b, "quantity": 1, "unit_price": 1}], valid_until=day(1)); E(q2, expect=400); E(q2, expect=400, to="sai-dia-chi"); E(pr, expect=400, to="x@y.vn")
        n = len(mails()); dr = order("PO", ncc, [{"item_id": b, "quantity": 1, "unit_price": 1}], status="draft"); E(dr, expect=409); call("PUT", f"/orders/{so}/status", {"status": "cancelled"}, expect=(200, 204)); E(so, expect=409)
        call("POST", "/approval-rules", {"id": None, "name": "Duyet don mua", "doc_kind": "order", "doc_types": ["PO"], "min_amount": 0, "is_active": True, "note": None, "auto_post": False, "auto_submit": False, "skip_submitter": False, "auto_recurring": False,
                                         "steps": [{"name": "GD", "user_ids": [int(sql("select id from users where username = 'admin'"))]}]})
        check("duyệt" in E(po, expect=409)["message"] and len(mails()) == n, "nháp, đã huỷ, chưa duyệt: không gửi"); sql(f"update approval_rules set is_active = false where company_id = {cid}")

        # ---- Mẫu thư của đơn vị
        call("PUT", "/mail-templates/order", {"templates": [{"min_days": 5, "subject": "x", "body": "y"}]}, expect=400); call("PUT", "/mail-templates/order", {"templates": [{"min_days": 0, "subject": "{{sai}}", "body": "y"}]}, expect=400)
        pv = call("POST", "/mail-templates/order/preview", {"partner_id": ncc, "subject": "Đơn {{so}}", "body": "Gửi {{nguoi_lien_he}}: {{tong_tien}} {{loai_tien}}"}); check(pv["subject"] == "Đơn " + sql(f"select order_no from orders where id = {po}") and "Chị Lan: 2.524.500 đồng" in pv["html"], f"xem thử mẫu ({pv['subject']})")
        call("PUT", "/mail-templates/order", {"templates": [{"min_days": 0, "subject": "Đơn {{so}}", "body": "Chào {{nguoi_lien_he}}"}]}); E(po); check(mails()[-1]["subject"] == "Đơn " + pno, "gửi theo mẫu đã lưu")

        # ---- Phạm vi dữ liệu, quyền
        role = call("POST", "/roles", {"code": "T318R", "name": "Vai tro T318", "permissions": ["voucher.view"]})["id"]; st["role"] = role; save()
        st["uid"] = call("POST", "/users", {"must_change_password": False, "username": "t318u", "full_name": "Nguoi dung T318", "email": None, "password": "Thu@123456", "role_id": role, "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]; save()
        adm = H["Authorization"]; H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "t318u", "password": "Thu@123456"})["token"]
        call("GET", f"/orders/{po}/pdf", raw=True); E(po, expect=403); u = H["Authorization"]; H["Authorization"] = adm
        job = call("POST", "/jobs", {"code": "V1", "name": "Vu viec", "is_active": True})["id"]; call("PUT", f"/data-scope/users/{st['uid']}", {"warehouse_ids": [], "stat_code_ids": [], "job_ids": [job]}, expect=(200, 204))
        H["Authorization"] = u; call("GET", f"/orders/{po}/pdf", expect=403); H["Authorization"] = adm; check(True, "chỉ xem: in được, không gửi được; đơn ngoài phạm vi: không in được")
        print("XONG", cid)
        if len(sys.argv) > 2:
            print("CID", cid, "— Enter để kết thúc", flush=True); sys.stdin.readline()
    finally:
        sink.kill()

elif step == "clean":
    if st.get("uid"): print(sql(f"delete from users where id = {st['uid']}"))
    if st.get("role"): print(sql(f"delete from roles where id = {st['role']}"))
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from approval_rules where company_id = {cid}; delete from orders where company_id = {cid}; delete from items where company_id = {cid}; delete from partners where company_id = {cid}; delete from warehouses where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
