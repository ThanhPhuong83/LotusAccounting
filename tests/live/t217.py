# Thử live (170): kết nối nhiều nhà cung cấp hoá đơn điện tử + bộ nối Viettel (SInvoice) qua máy chủ giả lập tests/live/fake_sinvoice.py.
#   Kết nối (kiểm tra dữ liệu, thử đăng nhập, biến mật khẩu chưa đặt, xoá / ngừng dùng / mặc định), cấu hình → kết nối mặc định, ký hiệu gắn kết nối + mã mẫu,
#   phát hành qua Viettel (dữ liệu gửi, số / mã tra cứu, XML có chữ ký, mã CQT khi cập nhật), một ký hiệu một kết nối, đứt kết nối → tra theo mã giao dịch
#   không lập trùng, nhà cung cấp từ chối → gửi mới, lỗi máy chủ → tra rồi gửi lại, thay thế / điều chỉnh / huỷ có văn bản thoả thuận, giả lập song song.
# Cần: python -I tests/live/fake_sinvoice.py 9444 pw217 0101112217-509  và API chạy với biến môi trường EINV_T217_PW=pw217.
# Chạy: python -I tests/live/t217.py run | clean (run để lại dữ liệu cho ui/erp-217-shot.js).
import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
FAKE = "http://127.0.0.1:9444"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state217.json")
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


def hd(date, partner, qty, price):
    return call("POST", "/trade-vouchers", {
        "voucher_type": "HD", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
        "partner_address": None, "contact_person": None, "description": f"Ban dich vu {date}", "header_account": "131", "invoice_series": None,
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


if step == "run":
    if json.loads(http("GET", FAKE + "/_state")[1] or "{}").get("invoices") is None:
        print("BAD chưa chạy máy chủ giả lập fake_sinvoice.py"); sys.exit(1)
    fake(reset=True)
    cid = call("POST", "/companies", {"code": "T217", "name": "Don vi thu ket noi HDDT", "tax_code": "0101112217", "address": "17 Duong Thu, Ha Noi",
                                      "phone": "(024) 3456-789", "email": "kt@t217.local", "director": "Nguyen Van A", "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    kh = call("POST", "/partners", {"code": "KH01", "name": "Cong ty Mua Hang", "is_customer": True, "is_active": True, "tax_code": "0300000017",
                                    "address": "2 Duong Mua, TP HCM", "email": "mua@t217.local", "phone": "+84 90 111 2222"})["id"]
    st["dv"] = call("POST", "/items", {"code": "DV217", "name": "Dich vu bao tri", "unit": "Lan", "item_type": "service", "vat_rate": 10, "is_active": True,
                                       "cost_method": "average"})["id"]; save()

    # 1) Kết nối: kiểm tra dữ liệu; cấu hình chung → kết nối mặc định.
    check(call("GET", "/einvoice/connections") == [], "chưa có kết nối")
    provs = {p["code"]: p for p in call("GET", "/einvoice/providers")}
    check(provs["viettel"]["needs_provider_template"] and provs["viettel"]["needs_agreement"] and provs["viettel"]["api_url_hint"].startswith("https://"),
          "nhà cung cấp Viettel: cần mã mẫu + văn bản thoả thuận, có gợi ý địa chỉ API")
    check("địa chỉ API" in conn("Thieu URL", url=None, expect=400), "Viettel thiếu địa chỉ API → lỗi")
    check("https" in conn("Http chinh thuc", env="production", expect=400), "môi trường chính thức bắt buộc https")
    check("Mã số thuế" in conn("MST sai", tax="12345", expect=400), "MST phát hành sai dạng → lỗi")
    check("biến môi trường" in conn("Thieu bien", secret=None, expect=400), "thiếu tên biến mật khẩu → lỗi")
    check("giả lập" in conn("Gia lap chinh thuc", provider="sandbox", env="production", url=None, user=None, secret=None, expect=400), "giả lập chỉ ở môi trường thử")
    call("PUT", "/einvoice/settings", {"provider": "sandbox", "environment": "test", "template_code": "1", "serial": "C26TAA",
                                       "api_url": None, "username": None, "secret_env": None, "payment_method": "TM/CK"})
    cs = call("GET", "/einvoice/connections")
    check(len(cs) == 1 and cs[0]["name"] == "Mặc định" and cs[0]["provider"] == "sandbox" and cs[0]["is_default"], "lưu cấu hình → kết nối mặc định giả lập")
    sandbox_id = cs[0]["id"]
    vt = conn("Viettel thu")["id"]
    check("Đã có kết nối" in conn("Viettel thu", expect=409), "trùng tên kết nối")
    bad = conn("Viettel bien chua dat", secret="EINV_T217_KHONG_CO")["id"]
    cs = {c["id"]: c for c in call("GET", "/einvoice/connections")}
    check(cs[vt]["secret_set"] and not cs[bad]["secret_set"] and "secret" not in json.dumps(cs).lower().replace("secret_env", "").replace("secret_set", ""),
          "danh sách báo biến mật khẩu đã / chưa đặt, không trả mật khẩu")
    check("Đăng nhập Viettel được" in call("POST", f"/einvoice/connections/{vt}/test")["message"], "thử kết nối Viettel: đăng nhập được")
    check("EINV_T217_KHONG_CO" in call("POST", f"/einvoice/connections/{bad}/test", expect=400), "biến mật khẩu chưa đặt → báo tên biến")
    wrong = conn("Viettel sai tai khoan", user="khong-ton-tai", secret="EINV_T217_PW")["id"]
    http("POST", FAKE + "/_ctl", {"mode": None})
    check("Đăng nhập Viettel không được" in call("POST", f"/einvoice/connections/{wrong}/test", expect=400), "sai tài khoản → báo lỗi đăng nhập")
    call("DELETE", f"/einvoice/connections/{bad}")
    call("DELETE", f"/einvoice/connections/{wrong}")
    check("mặc định" in call("DELETE", f"/einvoice/connections/{sandbox_id}", expect=409), "không xoá kết nối mặc định")
    stg = call("GET", "/einvoice/settings")
    check(stg["provider"] == "sandbox" and stg["default_connection_id"] == sandbox_id and stg["connections"] == 2, "cấu hình đọc kết nối mặc định")

    # 2) Ký hiệu gắn kết nối Viettel; thiếu mã mẫu → chặn khi phát hành.
    s_vt = ser("C26TVT", connection=vt)["id"]
    s_def = {x["code"]: x for x in call("GET", "/einvoice/series")}["1C26TAA"]["id"]
    sl = {x["code"]: x for x in call("GET", "/einvoice/series")}
    check(sl["1C26TVT"]["connection_name"] == "Viettel thu" and sl["1C26TVT"]["provider"] == "viettel" and sl["1C26TAA"]["connection_name"] == "Mặc định",
          "danh mục ký hiệu: kết nối riêng / mặc định")
    check("không thuộc đơn vị" in ser("C26TXX", connection=999999, expect=400), "kết nối không thuộc đơn vị → lỗi")
    h1 = hd("2026-03-02", kh, 2, 1_500_000)
    e1, msg = issue(h1, "2026-03-02", s_vt, expect=400)
    check("mã mẫu" in msg, "ký hiệu Viettel chưa khai mã mẫu → chặn")
    ser("C26TVT", connection=vt, tpl="1/001", sid=s_vt)

    # 3) Phát hành qua Viettel.
    e1, r = issue(h1, "2026-03-02", s_vt, eid=e1)
    check(r["status"] == "issued" and r["invoice_no"] == 1 and r["provider_invoice_no"] == "C26TVT1" and r["lookup_code"], "Viettel cấp số 1, mã tra cứu")
    f = fstate()
    p = f["invoices"][0]["payload"]
    g = p["generalInvoiceInfo"]
    check(g["templateCode"] == "1/001" and g["invoiceSeries"] == "C26TVT" and g["adjustmentType"] == "1" and g["invoiceType"] == "1", "dữ liệu chung: mẫu, ký hiệu, loại")
    check(g["invoiceIssuedDate"] == 1772470799000, "thời điểm lập = 23:59:59 ngày 02/03/2026 giờ VN (ms)")
    check(p["sellerInfo"]["sellerTaxCode"] == "0101112217" and p["sellerInfo"]["sellerPhoneNumber"] == "0243456789", "người bán: MST, điện thoại chỉ số")
    check(p["buyerInfo"]["buyerTaxCode"] == "0300000017" and p["buyerInfo"]["buyerPhoneNumber"] == "0084901112222", "người mua: MST, điện thoại")
    it = p["itemInfo"][0]
    check(it["itemTotalAmountWithoutTax"] == 3000000 and it["taxPercentage"] == 10 and it["taxAmount"] == 300000 and it["selection"] == 1, "dòng hàng")
    check(p["taxBreakdowns"] == [{"taxPercentage": 10, "taxableAmount": 3000000, "taxAmount": 300000, "taxableAmountPos": True, "taxAmountPos": True}], "tổng hợp thuế")
    d1 = inv(e1)
    check(d1["provider_invoice_no"] == "C26TVT1" and d1["transaction_uuid"] and d1["connection_id"] == vt and d1["provider_xml"] and "GIA-LAP-VIETTEL" in d1["provider_xml"],
          "lưu số / mã giao dịch / kết nối / XML có chữ ký")
    code, xml = http("GET", B + f"/einvoices/{e1}/xml", None, H)
    check(code == 200 and "GIA-LAP-VIETTEL" in xml, "tải XML: trả bản có chữ ký của nhà cung cấp")
    code, _ = http("GET", B + f"/einvoices/{e1}/pdf", None, H)
    check(code == 200, "bản thể hiện PDF vẫn dựng được")
    check(sql(f"select invoice_series || '/' || invoice_no from vouchers where id = {h1}") == "1C26TVT/00000001", "chứng từ ghi số hoá đơn")
    rf = call("POST", f"/einvoices/{e1}/refresh")
    d1 = inv(e1)
    check(rf["status"] == "accepted" and d1["tax_auth_code"] and d1["tax_auth_code"] in d1["provider_xml"], "cập nhật: có mã CQT, lấy lại XML có mã")

    # 4) Ký hiệu đã cấp số qua Viettel: không chuyển kết nối / mã mẫu; giả lập dùng ký hiệu khác song song.
    check("không đổi kết nối" in ser("C26TVT", connection=sandbox_id, tpl="1/001", sid=s_vt, expect=409), "ký hiệu đã cấp số → không đổi kết nối")
    check("không đổi kết nối" in ser("C26TVT", connection=vt, tpl="1/002", sid=s_vt, expect=409), "→ không đổi mã mẫu")
    h2 = hd("2026-03-03", kh, 1, 800_000)
    e2, r2 = issue(h2, "2026-03-03", s_def)
    check(r2["status"] == "accepted" and r2["invoice_no"] == 1 and inv(e2)["provider"] == "sandbox" and inv(e2)["transaction_uuid"] is None,
          "ký hiệu mặc định phát hành qua giả lập (song song)")
    check("đã có hoá đơn" in call("PUT", f"/einvoice/connections/{vt}", {"name": "Viettel thu", "provider": "sandbox", "environment": "test", "api_url": None,
          "username": None, "secret_env": None, "supplier_tax_code": None, "timeout_seconds": 15, "is_default": False, "is_active": True, "note": None}, 409),
          "kết nối đã cấp số → không đổi nhà cung cấp")
    check("ký hiệu đang dùng" in conn("Viettel thu", active=False, cid=vt, expect=409), "kết nối còn ký hiệu dùng → không ngừng dùng")
    check("đã có hoá đơn" in call("DELETE", f"/einvoice/connections/{vt}", expect=409), "kết nối đã dùng → không xoá")

    # 5) Đứt kết nối sau khi Viettel đã lập: lỗi chưa rõ kết quả → giữ mã giao dịch; không lập lại / bỏ được; phát hành lại tra thấy → ghi nhận, không trùng.
    h3 = hd("2026-03-05", kh, 1, 2_000_000)
    fake("drop")
    e3, msg = issue(h3, "2026-03-05", s_vt, expect=502)
    check("Chưa rõ hoá đơn đã lập" in msg, "đứt kết nối → báo chưa rõ kết quả")
    d3 = inv(e3)
    row3 = {x["voucher_id"]: x for x in call("GET", "/einvoices?from=2026-01-01&to=2026-12-31")}[h3]
    check(d3["status"] == "error" and d3["transaction_uuid"] and row3["pending"], "hoá đơn lỗi, còn mã giao dịch (đang chờ xác nhận)")
    check("chưa rõ kết quả" in call("POST", "/einvoices/prepare", {"voucher_id": h3}, expect=409), "không lập lại XML khi chưa rõ kết quả")
    check("đã lập hoá đơn này" in call("POST", f"/einvoices/{e3}/cancel", {"reason": "Bo ban nhap"}, expect=409), "không bỏ được: Viettel đã lập")
    r3 = call("POST", f"/einvoices/{e3}/issue", {})
    f = fstate()
    check(r3["invoice_no"] == 2 and r3["provider_invoice_no"] == "C26TVT2" and len([x for x in f["invoices"] if x["uuid"] == d3["transaction_uuid"]]) == 1
          and len(f["invoices"]) == 2, "phát hành lại: tra theo mã giao dịch → số 2, không lập trùng")
    ev = [x["action"] for x in call("GET", f"/einvoices/{e3}")["events"]]
    check("find" in ev and "xml" in ev, "lịch sử: tra theo mã giao dịch, lấy XML")

    # 6) Viettel từ chối → bỏ mã giao dịch, lần sau gửi mới; lỗi máy chủ → chưa rõ, tra không thấy → gửi lại cùng mã.
    h4 = hd("2026-03-06", kh, 1, 700_000)
    fake("reject")
    e4, msg = issue(h4, "2026-03-06", s_vt, expect=400)
    check("Tu choi thu" in msg and inv(e4)["transaction_uuid"] is None, "từ chối → lỗi nghiệp vụ, không giữ mã giao dịch")
    e4, r4 = issue(h4, "2026-03-06", s_vt)
    check(r4["invoice_no"] == 3, "gửi lại sau khi sửa → số 3")
    h5 = hd("2026-03-07", kh, 1, 600_000)
    fake("500")
    e5, msg = issue(h5, "2026-03-07", s_vt, expect=502)
    u5 = inv(e5)["transaction_uuid"]
    r5 = call("POST", f"/einvoices/{e5}/issue", {})
    f = fstate()
    check(r5["invoice_no"] == 4 and [x["uuid"] for x in f["invoices"]].count(u5) == 1, "lỗi máy chủ → tra không thấy → gửi lại cùng mã → số 4")
    calls = [c["fn"] for c in f["calls"]]
    check(calls.count("searchInvoiceByTransactionUuid") >= 2, "đã tra theo mã giao dịch trước khi gửi lại")

    # 7) Thay thế / điều chỉnh: bắt buộc văn bản thoả thuận; tham chiếu hoá đơn gốc theo số Viettel.
    e1r = call("POST", f"/einvoices/{e1}/replace")["id"]
    _, msg = issue(h1, "2026-03-10", s_vt, expect=400, eid=e1r)
    check("văn bản thoả thuận" in msg, "thay thế thiếu văn bản thoả thuận → chặn")
    _, rr = issue(h1, "2026-03-10", s_vt, ag="Bien ban thay the 01/BB", agdate="2026-03-09", eid=e1r)
    f = fstate()
    rep = [x for x in f["invoices"] if x["invoiceNo"] == rr["provider_invoice_no"]][0]["payload"]["generalInvoiceInfo"]
    check(rep["adjustmentType"] == "3" and rep["originalInvoiceId"] == "C26TVT1" and rep["originalTemplateCode"] == "1/001"
          and rep["additionalReferenceDesc"] == "Bien ban thay the 01/BB", "thay thế: tham chiếu C26TVT1 + văn bản thoả thuận")
    check(inv(e1)["status"] == "replaced" and inv(e1r)["agreement_desc"] == "Bien ban thay the 01/BB", "hoá đơn cũ bị thay thế; lưu văn bản")
    h6 = hd("2026-03-12", kh, 1, 400_000)
    ea = call("POST", "/einvoices/adjust", {"voucher_id": h6, "related_id": e1r})["id"]
    _, ra = issue(h6, "2026-03-12", s_vt, ag="Bien ban dieu chinh 02/BB", agdate="2026-03-11", eid=ea)
    f = fstate()
    adj = [x for x in f["invoices"] if x["invoiceNo"] == ra["provider_invoice_no"]][0]["payload"]
    check(adj["generalInvoiceInfo"]["adjustmentType"] == "5" and adj["generalInvoiceInfo"]["adjustmentInvoiceType"] == "1"
          and adj["generalInvoiceInfo"]["originalInvoiceId"] == rr["provider_invoice_no"] and adj["itemInfo"][0]["isIncreaseItem"] is True,
          "điều chỉnh tăng: loại 5, điều chỉnh tiền, tham chiếu hoá đơn thay thế")
    # Ký hiệu giả lập không điều chỉnh hoá đơn Viettel.
    h7 = hd("2026-03-13", kh, 1, 100_000)
    eb = call("POST", "/einvoices/adjust", {"voucher_id": h7, "related_id": e3})["id"]
    _, msg = issue(h7, "2026-03-13", s_def, expect=409, eid=eb)
    check("kết nối khác" in msg, "điều chỉnh hoá đơn Viettel bằng ký hiệu giả lập → chặn")
    call("POST", f"/einvoices/{eb}/cancel", {"reason": "Bo ban nhap"})

    # 8) Huỷ: Viettel bắt buộc văn bản thoả thuận; giả lập không cần.
    check("văn bản thoả thuận" in call("POST", f"/einvoices/{e4}/cancel", {"reason": "Sai don gia ban"}, expect=400), "huỷ Viettel thiếu văn bản → chặn")
    call("POST", f"/einvoices/{e4}/cancel", {"reason": "Sai don gia ban", "agreement_desc": "Bien ban huy 03/BB", "agreement_date": "2026-03-08"})
    f = fstate()
    c4 = [x for x in f["invoices"] if x["invoiceNo"] == "C26TVT3"][0]
    check(c4["status"] == "cancelled" and c4["cancelReason"] == "Sai don gia ban" and inv(e4)["status"] == "cancelled", "huỷ gửi Viettel, phần mềm ghi đã huỷ")
    last = [c for c in f["calls"] if c["fn"] == "cancelTransactionInvoice"][-1]["query"]
    check(last["invoiceNo"] == "C26TVT3" and last["templateCode"] == "1/001" and last["strIssueDate"] == str(1772816399000), "tham số huỷ: số, mẫu, thời điểm lập")
    call("POST", f"/einvoices/{e2}/cancel", {"reason": "Huy thu gia lap"})
    check(inv(e2)["status"] == "cancelled", "giả lập huỷ không cần văn bản")

    # 9) Đổi mặc định sang Viettel; ký hiệu không gắn kết nối đi theo mặc định.
    conn("Viettel thu", default=True, cid=vt)
    cs = {c["id"]: c for c in call("GET", "/einvoice/connections")}
    check(cs[vt]["is_default"] and not cs[sandbox_id]["is_default"] and call("GET", "/einvoice/settings")["provider"] == "viettel", "đặt Viettel mặc định")
    check(call("GET", "/einvoice/settings")["default_connection_name"] == "Viettel thu", "cấu hình hiển thị kết nối mặc định mới")
    conn("Mặc định", provider="sandbox", url=None, user=None, secret=None, default=True, cid=sandbox_id)
    print("cid", cid)
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from einvoices where company_id = {cid}; delete from einvoice_series where company_id = {cid}; "
                  f"delete from einvoice_connections where company_id = {cid}; delete from einvoice_settings where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
