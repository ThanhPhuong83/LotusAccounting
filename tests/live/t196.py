# Thử live (dịch vụ sau bán, phần thêm): việc cần làm — phiếu dịch vụ quá hạn xử lý / khẩn đang mở, kỳ bảo trì quá hạn / sắp đến chưa lập phiếu, hợp đồng dịch vụ
# sắp hết hạn; lọc phiếu đang mở / quá hạn (mọi ngày nhận); in phiếu dịch vụ PDF (khách hàng, thiết bị, diện chi trả, linh kiện đã xuất, hoá đơn thu phí).
# Chạy: python -I tests/live/t196.py run | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state196.json")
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




def tv(t, date, lines, partner, expect=200, ticket=None, header=None):
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
         "partner_address": None, "contact_person": None, "description": f"{t} thu 196", "header_account": header, "invoice_series": None,
         "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND",
         "exchange_rate": 1, "cost_method": "value", "costs": None, "service_ticket_id": ticket,
         "lines": [dict({"warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10 if t in ("HD", "MH") else None,
                         "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "order_line_id": None}, **l) for l in lines]}
    r = call("POST", "/trade-vouchers", b, expect)
    return r.get("id") if isinstance(r, dict) else None


def contract(body, expect=200, oid=None):
    b = dict({"code": "HDDV01", "name": "Bao tri may tinh", "partner_id": st["pid"]["KH01"], "start_date": "2026-04-01", "end_date": "2027-03-31",
              "interval_months": 3, "fee": 4_000_000, "note": None, "is_active": True, "serials": ["S1"]}, **body)
    r = call("PUT" if oid else "POST", f"/service-contracts/{oid}" if oid else "/service-contracts", b, expect)
    return r.get("id") if isinstance(r, dict) else None


def ticket(body, expect=200, oid=None):
    b = dict({"claim_no": None, "received_date": "2026-05-01", "serial_id": None, "partner_id": None, "contact": None, "issue": "Loi", "status": None,
              "resolution": None, "returned_date": None, "cost": 0, "note": None, "kind": "repair", "item_id": None, "technician_id": None,
              "priority": None, "due_date": None, "contract_id": None, "planned_date": None, "labor_amount": 0}, **body)
    r = call("PUT" if oid else "POST", f"/warranty-claims/{oid}" if oid else "/warranty-claims", b, expect)
    return r.get("id") if isinstance(r, dict) else None


def claims(**q):
    return {c["id"]: c for c in call("GET", "/warranty-claims?" + "&".join(f"{k}={v}" for k, v in q.items()))}



import datetime
from pypdf import PdfReader


def todo():
    return {i["key"]: i for i in call("GET", "/todo")["items"]}


def pdf_text(path):
    data = call("GET", path, raw=True)
    check(data[:4] == b"%PDF", f"PDF {path}")
    return " ".join(p.extract_text() for p in PdfReader(io.BytesIO(data)).pages)


if step == "run":
    today = datetime.date.today()
    d = lambda n: (today + datetime.timedelta(days=n)).isoformat()
    cid = call("POST", "/companies", {"code": "T196", "name": "Don vi thu viec can lam dich vu", "tax_code": None, "address": None,
                                      "phone": None, "email": None, "director": None, "chief_accountant": None, "cashier": None,
                                      "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    call("POST", "/partners", {"code": "KH01", "name": "Khach mot", "is_customer": True, "is_active": True, "address": "12 Le Loi", "phone": "0901234567"})
    for code, name, kind in (("KTV01", "Ky thuat vien", "e"), ("NCC01", "Nha cung cap", "s")):
        call("POST", "/partners", {"code": code, "name": name, "is_customer": kind == "c", "is_supplier": kind == "s", "is_employee": kind == "e", "is_active": True})
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["pid"] = pid
    may = call("POST", "/items", {"code": "MAY", "name": "May tinh", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True,
                                  "cost_method": "average", "track_serial": True, "warranty_months": 12})["id"]
    lk = call("POST", "/items", {"code": "LK", "name": "Linh kien", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"})["id"]
    tv("MH", "2026-03-01", [{"item_id": may, "quantity": 1, "unit_price": 10_000_000, "serials": ["S1"]}, {"item_id": lk, "quantity": 10, "unit_price": 100_000}], pid["NCC01"])
    tv("HD", "2026-03-10", [{"item_id": may, "quantity": 1, "unit_price": 15_000_000, "serials": ["S1"]}], pid["KH01"])
    s1 = {x["serial_no"]: x["id"] for x in call("GET", f"/serials?itemId={may}")}["S1"]
    t0 = todo()
    check(not any(k.startswith("service-") for k in t0), "chưa có việc dịch vụ")

    # 1) Phiếu quá hạn xử lý (nhận ngoài khoảng ngày lọc vẫn tính), phiếu khẩn, phiếu xong (không tính).
    late = ticket({"received_date": "2026-04-05", "serial_id": s1, "kind": "warranty", "issue": "Khong len nguon", "due_date": "2026-04-10",
                   "technician_id": pid["KTV01"], "contact": "Anh Nam", "labor_amount": 200_000})
    ticket({"received_date": d(-1), "item_id": may, "partner_id": pid["KH01"], "issue": "Can gap", "priority": "urgent", "due_date": d(3)})
    ticket({"received_date": "2026-02-01", "item_id": may, "partner_id": pid["KH01"], "issue": "Xong roi", "status": "done", "due_date": "2026-02-02"})
    t = todo()
    check(t["service-tickets"]["severity"] == "high" and t["service-tickets"]["count"] == 1 and "1 phiếu dịch vụ quá hạn" in t["service-tickets"]["title"]
          and "1 phiếu khẩn" in t["service-tickets"]["title"] and t["service-tickets"]["route"] == "sales/warranty", f"việc: {t['service-tickets']['title']}")
    o = call("GET", "/warranty-claims?status=overdue&from=2026-06-01&to=2026-06-30")
    check([x["id"] for x in o] == [late], "lọc quá hạn bỏ qua khoảng ngày nhận")
    check(len(call("GET", "/warranty-claims?status=open&from=2026-06-01&to=2026-06-30")) == 2, "lọc đang mở: 2 phiếu")

    # 2) Kỳ bảo trì: hợp đồng chu kỳ 1 tháng, bắt đầu 3 tháng trước → các kỳ đã qua quá hạn; hết hạn sau 20 ngày.
    start = (today.replace(day=1) - datetime.timedelta(days=62)).replace(day=1)
    call("POST", "/service-contracts", {"code": "HD01", "name": "Bao tri", "partner_id": pid["KH01"], "start_date": start.isoformat(), "end_date": d(20),
                                        "interval_months": 1, "fee": 3_000_000, "note": None, "is_active": True, "serials": ["S1"]})
    sched = call("GET", f"/service-contracts/schedule?from={(today - datetime.timedelta(days=365)).isoformat()}&to={d(7)}")
    want_late = sum(1 for v in sched if v["state"] == "overdue")
    want_soon = sum(1 for v in sched if v["state"] == "soon")
    t = todo()
    v = t.get("service-visits")
    check(v is not None and v["count"] == want_late + want_soon and want_late > 0 and v["route"] == "sales/maintenance-schedule", f"việc kỳ bảo trì: {v and v['title']}")
    c = t.get("service-contracts")
    check(c is not None and c["count"] == 1 and float(c["amount"]) == 3_000_000, f"hợp đồng sắp hết hạn: {c and c['title']}")

    # 3) In phiếu: linh kiện xuất + hoá đơn thu phí gắn phiếu.
    tv("XK", "2026-04-08", [{"item_id": lk, "quantity": 2, "unit_price": None}], None, ticket=late, header="6415")
    tv("HD", "2026-04-12", [{"item_id": lk, "quantity": 1, "unit_price": 300_000}], pid["KH01"], ticket=late)
    txt = pdf_text(f"/warranty-claims/{late}/pdf")
    for frag in ("PHIẾU BẢO HÀNH", "Khach mot", "12 Le Loi", "0901234567", "Anh Nam", "S1", "Còn bảo hành", "Khong len nguon", "Ky thuat vien",
                 "Linh kien", "Hoá đơn thu phí", "200.000", "KHÁCH HÀNG", "KỸ THUẬT VIÊN"):
        check(frag in txt, f"PDF có '{frag}'")
    call("GET", "/warranty-claims/999999/pdf", expect=404)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from warranty_claims where company_id = {cid}; "
                  f"delete from service_contracts where company_id = {cid}; delete from serials where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; "
                  f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
