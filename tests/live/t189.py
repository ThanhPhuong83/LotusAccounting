# Thử live (146): dịch vụ sau bán — hợp đồng dịch vụ / bảo trì (thiết bị theo serial, chu kỳ), lịch bảo trì (kỳ đến hạn, quá hạn, đã lập phiếu), phiếu dịch vụ
# (bảo hành / sửa chữa / bảo trì / lắp đặt; diện chi trả bảo hành → hợp đồng → tính phí theo ngày nhận), kỹ thuật viên, hạn xử lý, phiếu xuất linh kiện + hoá đơn
# tính phí gắn phiếu (chi phí, doanh thu). Chạy: python -I tests/live/t189.py run | ui | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state189.json")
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
         "partner_address": None, "contact_person": None, "description": f"{t} thu 189", "header_account": header, "invoice_series": None,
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


if step in ("run", "ui"):
    cid = call("POST", "/companies", {"code": "T189", "name": "Don vi thu dich vu sau ban", "tax_code": None, "address": None,
                                      "phone": None, "email": None, "director": None, "chief_accountant": None, "cashier": None,
                                      "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    for code, name, kind in (("KH01", "Khach mot", "c"), ("KH02", "Khach hai", "c"), ("KTV01", "Ky thuat vien", "e"), ("NCC01", "Nha cung cap", "s")):
        call("POST", "/partners", {"code": code, "name": name, "is_customer": kind == "c", "is_supplier": kind == "s", "is_employee": kind == "e", "is_active": True})
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["pid"] = pid
    may = call("POST", "/items", {"code": "MAY", "name": "May tinh", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True,
                                  "cost_method": "average", "track_serial": True, "warranty_months": 12})["id"]
    lk = call("POST", "/items", {"code": "LK", "name": "Linh kien", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True,
                                 "cost_method": "average"})["id"]
    st["may"], st["lk"] = may, lk; save()
    tv("MH", "2026-03-01", [{"item_id": may, "quantity": 3, "unit_price": 10_000_000, "serials": ["S1", "S2", "S3"]},
                            {"item_id": lk, "quantity": 10, "unit_price": 100_000}], pid["NCC01"])
    tv("HD", "2026-03-10", [{"item_id": may, "quantity": 2, "unit_price": 15_000_000, "serials": ["S1", "S2"]}], pid["KH01"])
    sid = {x["serial_no"]: x["id"] for x in call("GET", f"/serials?itemId={may}")}
    # 1) Hợp đồng dịch vụ.
    contract({"partner_id": pid["KTV01"]}, 400)
    contract({"serials": ["XYZ"]}, 400)
    contract({"end_date": "2026-03-01"}, 400)
    c1 = contract({})
    st["c1"] = c1; save()
    lst = {c["id"]: c for c in call("GET", "/service-contracts")}
    check(lst[c1]["serial_count"] == 1 and lst[c1]["in_force"] is True, "hợp đồng: 1 thiết bị, đang hiệu lực")
    sch = call("GET", "/service-contracts/schedule?from=2026-01-01&to=2027-12-31")
    check([s["planned_date"][:10] for s in sch] == ["2026-07-01", "2026-10-01", "2027-01-01"] and sch[0]["state"] == "overdue"
          and sch[2]["state"] == "planned", f"lịch bảo trì 3 kỳ ({[s['planned_date'][:10] + ' ' + s['state'] for s in sch]})")
    # 2) Phiếu dịch vụ: diện chi trả theo ngày nhận.
    ticket({"kind": "warranty"}, 400)                                                   # bảo hành cần serial
    ticket({"serial_id": sid["S1"], "technician_id": pid["KH01"]}, 400)                 # KTV phải là nhân viên
    ticket({"serial_id": sid["S1"], "due_date": "2026-04-01"}, 400)                     # hạn trước ngày nhận
    t1 = ticket({"kind": "warranty", "serial_id": sid["S1"], "technician_id": pid["KTV01"], "priority": "high", "due_date": "2026-05-05"})
    t2 = ticket({"serial_id": sid["S1"], "received_date": "2027-03-20"})
    t3 = ticket({"serial_id": sid["S1"], "received_date": "2027-04-15", "labor_amount": 300_000})
    t4 = ticket({"kind": "install", "item_id": lk, "partner_id": pid["KH02"], "received_date": "2026-06-01"})
    cl = claims(**{"from": "2026-01-01", "to": "2027-12-31"})
    check(cl[t1]["coverage"] == "warranty" and cl[t1]["contract_id"] == c1 and cl[t1]["partner_id"] == pid["KH01"] and cl[t1]["technician_name"] == "Ky thuat vien",
          "S1 05/2026: còn bảo hành (gắn hợp đồng, khách đã mua, KTV)")
    check(cl[t2]["coverage"] == "contract", "S1 20/03/2027: hết bảo hành, theo hợp đồng")
    check(cl[t3]["coverage"] == "paid" and cl[t3]["contract_id"] is None, "S1 15/04/2027: hết hợp đồng → tính phí")
    check(cl[t4]["coverage"] == "paid" and cl[t4]["item_code"] == "LK" and cl[t4]["serial_no"] is None, "lắp đặt theo mặt hàng: tính phí")
    # 3) Phiếu bảo trì theo kỳ.
    t5 = ticket({"kind": "maintenance", "contract_id": c1, "planned_date": "2026-07-01", "received_date": "2026-07-01", "issue": "Bao tri dinh ky",
                 "status": "done"})
    ticket({"kind": "maintenance", "contract_id": c1, "planned_date": "2026-07-01", "received_date": "2026-07-02", "issue": "Lap lai"}, 400)
    ticket({"kind": "repair", "contract_id": c1, "planned_date": "2026-10-01", "issue": "x"}, 400)
    cl = claims(kind="maintenance", **{"from": "2026-01-01", "to": "2027-12-31"})
    check(list(cl) == [t5] and cl[t5]["coverage"] == "contract" and cl[t5]["partner_id"] == pid["KH01"], "phiếu bảo trì: theo hợp đồng, khách của hợp đồng")
    sch = call("GET", "/service-contracts/schedule?from=2026-01-01&to=2027-12-31")
    check(sch[0]["state"] == "done" and sch[0]["ticket_no"] and sch[1]["state"] == "overdue", "lịch: kỳ 01/07 đã làm, kỳ 01/10 quá hạn")
    contract({"interval_months": 6}, 400, oid=c1)                                       # đã có phiếu theo kỳ
    contract({"fee": 5_000_000, "serials": ["S1", "S2"]}, oid=c1)
    check(len(call("GET", f"/service-contracts/{c1}")["serials"]) == 2, "sửa hợp đồng: thêm thiết bị S2")
    # 4) Linh kiện xuất theo phiếu (chi phí bảo hành 6415) + hoá đơn tính phí.
    tv("MH", "2026-05-02", [{"item_id": lk, "quantity": 1, "unit_price": 100_000}], pid["NCC01"], ticket=t1, expect=400)
    x1 = tv("XK", "2026-05-03", [{"item_id": lk, "quantity": 2}], None, ticket=t1, header="6415")
    h3 = tv("HD", "2027-04-16", [{"item_id": lk, "quantity": 1, "unit_price": 250_000}], pid["KH01"], ticket=t3)
    cl = claims(**{"from": "2026-01-01", "to": "2027-12-31"})
    check(float(cl[t1]["parts_cost"]) == 200_000 and float(cl[t3]["revenue"]) == 250_000 and cl[t1]["vouchers"],
          f"phiếu: linh kiện 200.000, doanh thu 250.000 ({cl[t1]['parts_cost']}, {cl[t3]['revenue']})")
    check(call("GET", f"/trade-vouchers/{x1}")["header"]["service_ticket_no"] == cl[t1]["claim_no"], "chứng từ ghi số phiếu dịch vụ")
    check(cl[t1]["overdue"] is True and cl[t5]["overdue"] is False, "phiếu chưa xong quá hạn xử lý")
    if step == "ui":
        print("cid", cid)
        sys.exit(0)
    call("DELETE", f"/warranty-claims/{t1}", expect=409)
    call("DELETE", f"/service-contracts/{c1}", expect=409)
    call("DELETE", f"/warranty-claims/{t4}")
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
