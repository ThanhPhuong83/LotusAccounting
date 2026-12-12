# Thử live (serial): in giấy bảo hành — từ hoá đơn bán / phiếu giao hàng (serial + thời hạn chụp lúc bán, hàng không serial có thời hạn bảo hành,
# hoá đơn lập từ phiếu giao lấy ngày giao) và từ tra cứu serial (chỉ serial đã bán, chưa trả lại).
# Chạy: python -I tests/live/t199.py run | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state199.json")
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



H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]
from pypdf import PdfReader


def tv(t, date, lines, partner, expect=200, delivery=False):
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
         "partner_address": None, "contact_person": None, "description": f"{t} thu 199", "header_account": None, "invoice_series": None,
         "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND",
         "exchange_rate": 1, "cost_method": "value", "costs": None, "delivery": delivery,
         "lines": [dict({"warehouse_id": st["k1"], "to_warehouse_id": None, "description": None, "vat_rate": 10 if t in ("HD", "MH", "TL") else None,
                         "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "order_line_id": None,
                         "unit_price": 1_000_000 if t in ("MH", "HD", "TL") else None}, **l) for l in lines]}
    r = call("POST", "/trade-vouchers", b, expect)
    return r.get("id") if isinstance(r, dict) else None


def pdf_text(path, expect=200):
    data = call("GET", path, raw=True, expect=expect)
    if expect != 200:
        return None
    check(data[:4] == b"%PDF", f"PDF {path}")
    return " ".join(p.extract_text() for p in PdfReader(io.BytesIO(data)).pages)


def has(txt, frags, label):
    miss = [f for f in frags if f not in txt]
    check(not miss, f"{label}{' — thiếu ' + str(miss) if miss else ''}")


if step == "run":
    cid = call("POST", "/companies", {"code": "T199", "name": "Don vi thu giay bao hanh", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    st["k1"] = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    call("POST", "/partners", {"code": "KH01", "name": "Khach mot", "is_customer": True, "is_active": True, "address": "12 Le Loi", "phone": "0901234567"})
    call("POST", "/partners", {"code": "NCC01", "name": "NCC mot", "is_supplier": True, "is_active": True})
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    base = {"unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"}
    may = call("POST", "/items", dict(base, code="MAY", name="May tinh", track_serial=True, warranty_months=12))["id"]
    m24 = call("POST", "/items", dict(base, code="MAY24", name="May chu", track_serial=True, warranty_months=24))["id"]
    pk = call("POST", "/items", dict(base, code="PK", name="Ban phim", warranty_months=6))["id"]
    cap = call("POST", "/items", dict(base, code="CAP", name="Cap sac"))["id"]
    tv("MH", "2026-03-01", [{"item_id": may, "quantity": 4, "serials": ["S1", "S2", "S3", "S4"]}, {"item_id": m24, "quantity": 1, "serials": ["A1"]},
                            {"item_id": pk, "quantity": 5}, {"item_id": cap, "quantity": 5}], pid["NCC01"])
    hd = tv("HD", "2026-03-10", [{"item_id": may, "quantity": 2, "serials": ["S1", "S2"]}, {"item_id": m24, "quantity": 1, "serials": ["A1"]},
                                 {"item_id": pk, "quantity": 2}, {"item_id": cap, "quantity": 1}], pid["KH01"])
    hdno = sql(f"select voucher_no from vouchers where id = {hd}")

    # 1) Giấy bảo hành của hoá đơn: từng serial + hàng không serial có thời hạn; hàng không bảo hành không in.
    txt = pdf_text(f"/trade-vouchers/{hd}/warranty-pdf")
    has(txt, ["GIẤY BẢO HÀNH", "Khach mot", "12 Le Loi", "0901234567", f"Hoá đơn bán hàng số {hdno}", "S1", "S2", "A1", "May chu", "Ban phim",
              "12 tháng", "24 tháng", "6 tháng", "09/03/2027", "09/03/2028", "09/09/2026", "ĐIỀU KIỆN BẢO HÀNH", "KHÁCH HÀNG", "NGƯỜI BÁN HÀNG"],
        "giấy bảo hành hoá đơn")
    check("Cap sac" not in txt and "S3" not in txt, "hàng không bảo hành / serial chưa bán không in")

    # 2) Phiếu giao hàng → hoá đơn lập từ phiếu giao: ngày bán = ngày giao.
    gh = tv("XK", "2026-04-01", [{"item_id": may, "quantity": 1, "serials": ["S3"]}], pid["KH01"], delivery=True)
    dl = call("GET", f"/deliveries/pending?partnerId={pid['KH01']}")[0]["delivery_line_id"]
    hd2 = tv("HD", "2026-04-05", [{"item_id": may, "quantity": 1, "delivery_line_id": dl}], pid["KH01"])
    has(pdf_text(f"/trade-vouchers/{gh}/warranty-pdf"), ["Phiếu giao hàng số", "S3", "01/04/2026", "31/03/2027"], "giấy bảo hành phiếu giao")
    has(pdf_text(f"/trade-vouchers/{hd2}/warranty-pdf"), ["S3", "01/04/2026", "31/03/2027"], "hoá đơn lập từ phiếu giao: serial + ngày giao")

    # 3) Đổi thời hạn mặt hàng sau khi bán → giấy bảo hành giữ thời hạn lúc bán.
    sql(f"update items set warranty_months = 3 where id = {may}")
    has(pdf_text(f"/trade-vouchers/{hd}/warranty-pdf"), ["09/03/2027"], "đổi thời hạn mặt hàng sau khi bán: giữ 12 tháng")

    # 4) Giấy bảo hành một serial (tra cứu serial).
    sid = {x["serial_no"]: x["id"] for x in call("GET", f"/serials?itemId={may}")}
    t1 = pdf_text(f"/serials/{sid['S1']}/warranty-pdf")
    has(t1, ["S1", f"Hoá đơn bán hàng số {hdno}", "09/03/2027", "Khach mot"], "giấy bảo hành serial S1")
    check("S2" not in t1 and "Ban phim" not in t1, "chỉ in serial đang chọn")
    pdf_text(f"/serials/{sid['S4']}/warranty-pdf", expect=400)            # còn trong kho
    tv("TL", "2026-04-20", [{"item_id": may, "quantity": 1, "serials": ["S2"]}], pid["KH01"])
    pdf_text(f"/serials/{sid['S2']}/warranty-pdf", expect=400)            # khách trả lại
    pdf_text("/serials/99999999/warranty-pdf", expect=404)

    # 5) Chứng từ không in được giấy bảo hành.
    mh = int(sql(f"select id from vouchers where company_id = {cid} and voucher_type = 'MH'"))
    pdf_text(f"/trade-vouchers/{mh}/warranty-pdf", expect=400)
    hd3 = tv("HD", "2026-04-10", [{"item_id": cap, "quantity": 1}], pid["KH01"])
    pdf_text(f"/trade-vouchers/{hd3}/warranty-pdf", expect=400)
    pdf_text("/trade-vouchers/99999999/warranty-pdf", expect=404)
    st["hd"] = hd; save()
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from serials where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
