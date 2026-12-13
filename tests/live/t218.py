# Thử live (171): đồng bộ hoá đơn điện tử với nhà cung cấp qua máy chủ giả lập tests/live/fake_sinvoice.py.
#   Bản thể hiện PDF của nhà cung cấp (tải / email; hoá đơn bị thay thế → bản phần mềm dựng), trạng thái thanh toán gửi khi phát hành (bán chịu / thu tiền ngay),
#   cập nhật theo sổ (thu đủ → đã thanh toán, bỏ ghi phiếu thu → chưa, thu một phần → không đổi), đồng bộ cả đơn vị (tra mã CQT, lấy lại XML / PDF, thanh toán),
#   tham số đồng bộ, chứng thư số trên tờ khai 01/ĐKTĐ sắp hết hạn → việc cần làm.
# Cần: python -I tests/live/fake_sinvoice.py 9444 pw217 0101112217-509  và API chạy với biến môi trường EINV_T217_PW=pw217.
# Chạy: python -I tests/live/t218.py run | clean (run để lại dữ liệu cho ui/erp-218-shot.js).
import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
FAKE = "http://127.0.0.1:9444"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state218.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def http(method, url, body=None, headers=None):
    data = json.dumps(body).encode() if body is not None else None
    h = dict(headers or {})
    if data is not None:
        h["Content-Type"] = "application/json"
    req = urllib.request.Request(url, method=method, headers=h, data=data)
    try:
        with urllib.request.urlopen(req, timeout=120) as r:
            return r.status, r.read().decode("utf-8", "replace")
    except urllib.error.HTTPError as e:
        return e.code, e.read().decode("utf-8", "replace")


def call(method, path, body=None, expect=200):
    code, txt = http(method, B + path, body, H)
    ok = code == expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:400] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    if code >= 400:
        return json.loads(txt).get("message", txt) if txt.startswith("{") else txt
    return json.loads(txt) if txt and txt[0] in "[{" else txt


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def fake(mode=None, reset=False):
    http("POST", FAKE + "/_ctl", {"mode": mode, "reset": reset})


def fstate():
    return json.loads(http("GET", FAKE + "/_state")[1])


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def hd(date, partner, qty, price, header="131"):
    return call("POST", "/trade-vouchers", {
        "voucher_type": "HD", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
        "partner_address": None, "contact_person": None, "description": f"Ban dich vu {date}", "header_account": header, "invoice_series": None,
        "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND",
        "exchange_rate": 1, "cost_method": "value", "costs": None,
        "lines": [{"item_id": st["dv"], "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10, "discount_rate": None,
                   "discount_amount": None, "account": None, "job_id": None, "quantity": qty, "unit_price": price, "order_line_id": None}]})["id"]


def conn(name, provider="viettel", env="test", url=FAKE + "/services/einvoiceapplication/api/", user="0101112217-509", secret="EINV_T217_PW",
         tax=None, default=False, active=True, expect=200, cid=None):
    body = {"name": name, "provider": provider, "environment": env, "api_url": url, "username": user, "secret_env": secret,
            "supplier_tax_code": tax, "timeout_seconds": 15, "is_default": default, "is_active": active, "note": None}
    return call("PUT" if cid else "POST", f"/einvoice/connections/{cid}" if cid else "/einvoice/connections", body, expect)


def ser(s, connection=None, tpl=None, default=False, expect=200, sid=None):
    body = {"template_code": "1", "serial": s, "name": None, "is_default": default, "is_active": True, "note": None,
            "connection_id": connection, "provider_template": tpl, "provider_invoice_type": None}
    return call("PUT" if sid else "POST", f"/einvoice/series/{sid}" if sid else "/einvoice/series", body, expect)


def inv(eid):
    return call("GET", f"/einvoices/{eid}")["einvoice"]


def issue(voucher, date, series_id, expect=200, ag=None, agdate=None, eid=None):
    if eid is None:
        eid = call("POST", "/einvoices/prepare", {"voucher_id": voucher, "series_id": series_id})["id"]
    r = call("POST", f"/einvoices/{eid}/issue", {"issue_date": date, "series_id": series_id, "agreement_desc": ag, "agreement_date": agdate}, expect)
    return eid, r


import datetime


def pt(date, partner, amount):
    return call("POST", "/vouchers", {"voucher_type": "PT", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": "Thu tien hoa don",
                                      "currency": "VND", "exchange_rate": 1, "bank_account_id": None, "header_account": "1111", "attachments_count": 0,
                                      "post": True, "lines": [{"debit_account": "1111", "credit_account": "131", "amount": amount, "description": "x",
                                                               "partner_id": partner, "job_id": None}]})["id"]


def finv(no):
    return next(x for x in fstate()["invoices"] if x["invoiceNo"] == no)


def pdf(eid):
    req = urllib.request.Request(B + f"/einvoices/{eid}/pdf", headers=H)
    with urllib.request.urlopen(req, timeout=60) as r:
        return r.read()


def events(eid, action):
    return [e for e in call("GET", f"/einvoices/{eid}")["events"] if e["action"] == action]


if step == "run":
    if json.loads(http("GET", FAKE + "/_state")[1] or "{}").get("invoices") is None:
        print("BAD chưa chạy máy chủ giả lập fake_sinvoice.py"); sys.exit(1)
    fake(reset=True)
    today = datetime.date.today()
    cid = call("POST", "/companies", {"code": "T218", "name": "Don vi thu dong bo HDDT", "tax_code": "0101112217", "address": "18 Duong Thu, Ha Noi",
                                      "phone": "(024) 3456-789", "email": "kt@t218.local", "director": "Nguyen Van A", "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    kh = call("POST", "/partners", {"code": "KH01", "name": "Cong ty Mua Hang", "is_customer": True, "is_active": True, "tax_code": "0300000017",
                                    "address": "2 Duong Mua, TP HCM", "email": "mua@t218.local", "phone": "+84 90 111 2222"})["id"]
    st["dv"] = call("POST", "/items", {"code": "DV218", "name": "Dich vu bao tri", "unit": "Lan", "item_type": "service", "vat_rate": 10, "is_active": True,
                                       "cost_method": "average"})["id"]; save()

    # 1) Tham số đồng bộ: chưa lưu cấu hình → báo; mặc định; kiểm tra khoảng.
    d = call("GET", "/einvoice/sync-settings")
    check(d == {"auto_refresh": False, "refresh_days": 30, "payment_sync": False, "payment_sync_days": 365, "cert_warn_days": 30}, f"tham số mặc định {d}")
    check("Lưu cấu hình" in call("PUT", "/einvoice/sync-settings", {"auto_refresh": True, "refresh_days": 30, "payment_sync": True, "payment_sync_days": 365,
                                                                     "cert_warn_days": 30}, 409), "chưa có cấu hình HĐĐT → không lưu tham số đồng bộ")
    call("PUT", "/einvoice/settings", {"provider": "sandbox", "environment": "test", "template_code": "1", "serial": "C26TAA",
                                       "api_url": None, "username": None, "secret_env": None, "payment_method": "TM/CK"})
    for bad, field in ((0, "refresh_days"), (2000, "payment_sync_days"), (-1, "cert_warn_days")):
        body = {"auto_refresh": True, "refresh_days": 30, "payment_sync": True, "payment_sync_days": 365, "cert_warn_days": 30}
        body[field] = bad
        call("PUT", "/einvoice/sync-settings", body, 400)
    check(True, "số ngày ngoài khoảng → lỗi")
    call("PUT", "/einvoice/sync-settings", {"auto_refresh": False, "refresh_days": 365, "payment_sync": False, "payment_sync_days": 400, "cert_warn_days": 30})
    check(call("GET", "/einvoice/sync-settings")["payment_sync_days"] == 400, "lưu tham số đồng bộ")
    # Lưu lại cấu hình chung (màn cũ) không ghi đè tham số đồng bộ.
    call("PUT", "/einvoice/settings", {"provider": "sandbox", "environment": "test", "template_code": "1", "serial": "C26TAA",
                                       "api_url": None, "username": None, "secret_env": None, "payment_method": "TM/CK"})
    check(call("GET", "/einvoice/sync-settings")["payment_sync_days"] == 400, "lưu cấu hình chung giữ tham số đồng bộ")

    vt = conn("Viettel thu")["id"]
    s_vt = ser("C26TSB", connection=vt, tpl="1/001")["id"]

    # 2) Phát hành: bán chịu → chưa thanh toán; thu tiền ngay → đã thanh toán; lấy PDF của nhà cung cấp.
    h1 = hd("2026-11-02", kh, 2, 1_000_000)
    e1, r1 = issue(h1, "2026-11-02", s_vt)
    h2 = hd("2026-11-03", kh, 1, 500_000, header="1111")
    e2, r2 = issue(h2, "2026-11-03", s_vt)
    check(finv(r1["provider_invoice_no"])["paid"] is False and finv(r2["provider_invoice_no"])["paid"] is True,
          "gửi kèm trạng thái thanh toán: bán chịu = chưa, thu tiền ngay = đã")
    lst = {x["id"]: x for x in call("GET", "/einvoices?from=2026-11-01&to=2026-11-30")}
    check(lst[e1]["provider_paid"] is False and lst[e2]["provider_paid"] is True and lst[e1]["has_provider_pdf"] and lst[e2]["has_provider_pdf"],
          "danh sách: trạng thái thanh toán đã gửi, có PDF nhà cung cấp")
    d1 = inv(e1)
    check("provider_pdf" not in d1 and d1["has_provider_pdf"] and d1["provider_paid"] is False, "chi tiết không trả nội dung PDF")
    b = pdf(e1)
    check(b.startswith(b"%PDF") and b"GIA LAP VIETTEL C26TSB1" in b, "tải PDF = bản thể hiện của nhà cung cấp")
    check(any("bản thể hiện PDF" in e["message"] for e in events(e1, "pdf")), "lịch sử: đã lấy PDF")

    # 3) Cập nhật thanh toán theo sổ.
    p1 = pt("2026-11-05", kh, 2_200_000)
    r = call("POST", f"/einvoices/{e1}/payment")
    check(r["result"] == "paid" and r["paid"] is True and finv("C26TSB1")["paid"] is True, "thu đủ → báo nhà cung cấp đã thanh toán")
    check(call("POST", f"/einvoices/{e1}/payment")["result"] == "same", "không đổi → không gửi lại")
    calls = [c for c in fstate()["calls"] if c["fn"] in ("updatePaymentStatus", "cancelPaymentStatus")]
    check(len(calls) == 1 and calls[0]["query"]["invoiceNo"] == "C26TSB1" and calls[0]["query"]["templateCode"] == "1/001", "gọi updatePaymentStatus một lần")
    call("POST", f"/vouchers/{p1}/unpost")
    check(call("POST", f"/einvoices/{e1}/payment")["result"] == "unpaid" and finv("C26TSB1")["paid"] is False, "bỏ ghi phiếu thu → báo chưa thanh toán")
    call("DELETE", f"/vouchers/{p1}")
    pt("2026-11-06", kh, 1_000_000)
    check(call("POST", f"/einvoices/{e1}/payment")["result"] == "same" and finv("C26TSB1")["paid"] is False, "thu một phần → vẫn chưa thanh toán")
    check(len(events(e1, "payment")) == 2, "lịch sử truyền nhận: 2 lần cập nhật thanh toán")

    # 4) Nhà cung cấp lỗi khi cập nhật thanh toán → báo lỗi, giữ trạng thái cũ.
    sql(f"update einvoices set provider_template = '9/999' where id = {e2}")
    sql(f"update einvoices set provider_paid = false where id = {e2}")
    msg = call("POST", f"/einvoices/{e2}/payment", expect=400)
    check("Không tìm thấy" in msg or "Khong tim thay" in msg, f"nhà cung cấp báo lỗi → báo người dùng ({msg[:60]})")
    check(inv(e2)["provider_paid"] is False and events(e2, "payment")[-1]["status"] == "error", "giữ trạng thái đã gửi trước, ghi lỗi")
    sql(f"update einvoices set provider_template = '1/001' where id = {e2}")

    # 5) Đồng bộ cả đơn vị: tra mã CQT (ký hiệu có mã), lấy lại XML / PDF mang mã, gửi thanh toán còn lệch.
    check(inv(e1)["status"] == "issued" and inv(e1)["tax_auth_code"] is None, "chưa có mã CQT sau khi phát hành")
    pt("2026-11-07", kh, 1_200_000)
    sm = call("POST", "/einvoices/sync")
    check(sm["refreshed"] == 2 and sm["accepted"] == 2 and sm["paid"] == 2 and sm["errors"] == 0, f"đồng bộ: tra 2, có mã 2, thanh toán 2 ({sm})")
    d1 = inv(e1)
    code = finv("C26TSB1")["codeOfTax"]
    check(d1["status"] == "accepted" and d1["tax_auth_code"] == code and code in d1["provider_xml"], "có mã CQT; XML lấy lại mang mã")
    check(code.encode() in pdf(e1), "PDF lấy lại mang mã CQT")
    check(finv("C26TSB1")["paid"] is True and finv("C26TSB2")["paid"] is True, "nhà cung cấp: cả 2 hoá đơn đã thanh toán")
    sm = call("POST", "/einvoices/sync")
    check(sm["refreshed"] == 0 and sm["paid"] == 0 and sm["unpaid"] == 0 and sm["files"] == 0, "đồng bộ lần 2: không còn gì")
    # Tệp còn thiếu → lấy lại khi đồng bộ.
    sql(f"update einvoices set provider_pdf = null where id = {e2}")
    check(call("POST", "/einvoices/sync")["files"] == 1 and inv(e2)["has_provider_pdf"], "thiếu PDF → đồng bộ lấy lại")
    sql(f"update einvoices set provider_pdf = null where id = {e2}")
    fr = call("POST", f"/einvoices/{e2}/files")
    check(fr["has_xml"] and fr["has_pdf"], "lấy lại tệp từ nhà cung cấp (nút)")
    st["e1"], st["e2"] = e1, e2; save()

    # 6) Hoá đơn bị thay thế: PDF là bản phần mềm dựng (chữ chìm), không dùng bản nhà cung cấp cũ.
    e1r = call("POST", f"/einvoices/{e1}/replace")["id"]
    _, rr = issue(h1, "2026-11-10", s_vt, ag="Bien ban thay the 01/BB", agdate="2026-11-09", eid=e1r)
    check(inv(e1)["status"] == "replaced" and b"GIA LAP VIETTEL" not in pdf(e1), "hoá đơn bị thay thế → PDF phần mềm dựng")
    check(finv(rr["provider_invoice_no"])["paid"] is True, "hoá đơn thay thế gửi đã thanh toán (đã thu đủ)")
    check("Chỉ cập nhật thanh toán" in call("POST", f"/einvoices/{e1}/payment", expect=409), "hoá đơn đã bị thay thế → không cập nhật thanh toán")

    # 7) Chứng thư số trên tờ khai 01/ĐKTĐ được chấp nhận sắp hết hạn → việc cần làm.
    call("PUT", "/tax-filings/settings", {"tax_office_code": "10113", "tax_office_name": "Chi cuc Thue quan Ba Dinh", "tax_agent_tax_code": None,
                                          "tax_agent_name": None, "tax_agent_contract": None, "tax_signer": None})
    df = call("GET", "/einvoice/registrations/defaults")
    exp = (today + datetime.timedelta(days=10)).isoformat()
    full = dict(df, reg_date="2026-11-01", note=None, contact_email="ketoan@example.com", contact_phone="0241234567", place="Ha Noi",
                rep_phone="0912345678", rep_id_no="001090012345", rep_birth_date="1980-05-20",
                certificates=[{"issuer": "CA thu", "serial": "5404FFFE", "from": "2026-01-01", "to": exp, "action": "add"},
                              {"issuer": "CA thu", "serial": "OLD0001", "from": "2025-01-01", "to": exp, "action": "stop"}])
    rid = call("POST", "/einvoice/registrations", full)["id"]
    todo = lambda: next((t for t in call("GET", "/todo")["items"] if t["key"] == "einvoice-cert"), None)
    check(todo() is None, "tờ khai chưa được chấp nhận → chưa cảnh báo")
    call("POST", f"/einvoice/registrations/{rid}/submit", {"date": "2026-11-02", "reference": "GD-218"})
    call("POST", f"/einvoice/registrations/{rid}/accept", {"date": "2026-11-03", "reference": "TB-218"})
    t = todo()
    check(t is not None and t["count"] == 1 and "5404FFFE" in t["detail"] and "OLD0001" not in t["detail"] and t["route"] == "sales/einvoice-registration",
          f"chứng thư sắp hết hạn → việc cần làm ({t and t['title']})")
    call("PUT", "/einvoice/sync-settings", {"auto_refresh": False, "refresh_days": 365, "payment_sync": False, "payment_sync_days": 400, "cert_warn_days": 5})
    check(todo() is None, "báo trước 5 ngày → chưa đến lúc cảnh báo")
    call("PUT", "/einvoice/sync-settings", {"auto_refresh": True, "refresh_days": 30, "payment_sync": True, "payment_sync_days": 365, "cert_warn_days": 30})
    print("cid", cid)
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from einvoice_registrations where company_id = {cid}; delete from einvoices where company_id = {cid}; delete from einvoice_series where company_id = {cid}; "
                  f"delete from einvoice_connections where company_id = {cid}; delete from einvoice_settings where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
