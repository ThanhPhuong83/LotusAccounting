# Thử live (144): serial và bảo hành — mặt hàng theo dõi serial (bảo hành 12 tháng), serial tồn đầu kỳ, nhập mua / bán / chuyển kho / trả lại theo serial
# (đủ serial khi ghi sổ, chặn bán trùng / chưa nhập / sai kho / bán trước ngày nhập, chặn bỏ ghi sổ phiếu nhập khi serial đã bán), phiếu giao hàng ghi serial,
# tra cứu serial (tình trạng, khách, hạn bảo hành), serial chọn được khi xuất / trả lại, phiếu bảo hành (còn / hết hạn).
# Chạy: python -I tests/live/t187.py run | ui | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state187.json")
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



def tv(t, date, lines, partner, expect=200, post=True, oid=None, delivery=False):
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
         "partner_address": None, "contact_person": None, "description": f"{t} thu 187", "header_account": None, "invoice_series": None,
         "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": post, "currency": "VND",
         "exchange_rate": 1, "cost_method": "value", "costs": None, "delivery": delivery,
         "lines": [dict({"item_id": st["item"], "warehouse_id": st["k1"], "to_warehouse_id": None, "description": None,
                         "vat_rate": 10 if t in ("HD", "MH", "TL") else None, "discount_rate": None, "discount_amount": None, "account": None,
                         "job_id": None, "order_line_id": None, "unit_price": 10_000_000 if t in ("MH",) else 15_000_000 if t in ("HD", "TL") else None},
                        **l) for l in lines]}
    r = call("PUT" if oid else "POST", f"/trade-vouchers/{oid}" if oid else "/trade-vouchers", b, expect)
    return r.get("id") if isinstance(r, dict) else None


def info(no):
    return next(x for x in call("GET", f"/serials?q={no}") if x["serial_no"] == no)


def avail(wh=None, mode="out", partner=None, date="2026-12-31", voucher=None):
    q = f"/serials/available?itemId={st['item']}&date={date}&mode={mode}"
    q += f"&warehouseId={wh}" if wh else ""
    q += f"&partnerId={partner}" if partner else ""
    q += f"&voucherId={voucher}" if voucher else ""
    return call("GET", q)


if step in ("run", "ui"):
    cid = call("POST", "/companies", {"code": "T187", "name": "Don vi thu serial bao hanh", "tax_code": None, "address": None,
                                      "phone": None, "email": None, "director": None, "chief_accountant": None, "cashier": None,
                                      "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    for code, name, cust in (("KH01", "Khach mot", True), ("KH02", "Khach hai", True), ("NCC01", "Nha cung cap", False)):
        call("POST", "/partners", {"code": code, "name": name, "is_customer": cust, "is_supplier": not cust, "is_active": True})
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["k1"] = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    st["k2"] = call("POST", "/warehouses", {"code": "KHO2", "name": "Kho phu", "address": None, "keeper": None, "inventory_account": None,
                                            "partner_id": None, "is_active": True})["id"]
    item = {"code": "MAY", "name": "May tinh xach tay", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average",
            "track_serial": True, "warranty_months": 12}
    call("POST", "/items", dict(item, code="X1", warranty_months=300), expect=400)
    st["item"] = call("POST", "/items", item)["id"]
    st["plain"] = call("POST", "/items", {"code": "CAP", "name": "Cap sac", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True,
                                          "cost_method": "average"})["id"]
    save()
    # 1) Tồn đầu kỳ 2 máy + serial.
    op = call("POST", "/item-openings", {"item_id": st["item"], "warehouse_id": st["k1"], "quantity": 2, "value": 20_000_000, "lot_no": None,
                                         "lot_date": None, "expiry_date": None})["id"]
    call("PUT", f"/item-openings/{op}/serials", {"serials": ["S001", "S002", "S009"]}, expect=400)
    call("PUT", f"/item-openings/{op}/serials", {"serials": ["S001", "S002"]})
    # 2) Mua 3 máy: ghi sổ thiếu serial → 400; nhập lại serial đang tồn → 400; serial cho hàng không theo dõi → 400.
    tv("MH", "2026-03-05", [{"quantity": 3}], pid["NCC01"], expect=400)
    tv("MH", "2026-03-05", [{"quantity": 3, "serials": ["S001", "S003", "S004"]}], pid["NCC01"], expect=400)
    tv("MH", "2026-03-05", [{"quantity": 1, "item_id": st["plain"], "serials": ["C1"]}], pid["NCC01"], expect=400)
    mh = tv("MH", "2026-03-05", [{"quantity": 3, "serials": ["S003", "S004", "S005"]}], pid["NCC01"])
    st["mh"] = mh; save()
    check(sorted(avail(st["k1"])) == ["S001", "S002", "S003", "S004", "S005"], "tồn kho 1: 5 serial")
    # Nháp được lưu thiếu serial; ghi sổ phải đủ.
    d = tv("HD", "2026-03-10", [{"quantity": 2, "serials": ["S001"]}], pid["KH01"], post=False)
    call("POST", f"/trade-vouchers/{d}/post", {}, expect=400)
    # 3) Bán S001 + S003 cho KH01 ngày 10/03.
    hd = tv("HD", "2026-03-10", [{"quantity": 2, "serials": ["S001", "S003"]}], pid["KH01"], oid=d)
    tv("HD", "2026-03-11", [{"quantity": 1, "serials": ["S001"]}], pid["KH02"], expect=400)        # bán lại serial đã bán
    tv("HD", "2026-03-11", [{"quantity": 1, "serials": ["XYZ"]}], pid["KH02"], expect=400)         # chưa nhập kho
    tv("HD", "2026-03-01", [{"quantity": 1, "serials": ["S005"]}], pid["KH02"], expect=400)        # bán trước ngày nhập
    i1 = info("S001")
    check(i1["status"] == "sold" and i1["customer_name"] == "Khach mot" and i1["warranty_until"].startswith("2027-03-09") and i1["in_warranty"],
          f"S001: đã bán cho KH01, bảo hành đến 09/03/2027 ({i1['status']}, {i1['warranty_until']})")
    # 4) Chuyển S004 sang kho 2; bán S004 từ kho 1 → 400, từ kho 2 được.
    tv("CK", "2026-03-12", [{"quantity": 1, "to_warehouse_id": st["k2"], "serials": ["S004"]}], None)
    tv("HD", "2026-03-13", [{"quantity": 1, "serials": ["S004"]}], pid["KH02"], expect=400)
    check(avail(st["k2"]) == ["S004"] and sorted(avail(st["k1"])) == ["S002", "S005"], "sau chuyển kho: kho 2 có S004")
    tv("HD", "2026-03-13", [{"quantity": 1, "warehouse_id": st["k2"], "serials": ["S004"]}], pid["KH02"])
    # 5) Khách KH01 trả lại S003 → về kho, hết bảo hành lần bán đó.
    check(sorted(avail(mode="return", partner=pid["KH01"])) == ["S001", "S003"], "trả lại: chọn được serial đã bán cho KH01")
    tv("TL", "2026-03-15", [{"quantity": 1, "serials": ["S003"]}], pid["KH01"])
    i3 = info("S003")
    check(i3["status"] == "in_stock" and i3["warranty_until"] is None and "S003" in avail(st["k1"]), "S003 trả lại: về kho 1")
    # 6) Không bỏ ghi sổ / xoá phiếu nhập khi serial đã bán; không xoá tồn đầu kỳ có serial đã bán.
    call("POST", f"/trade-vouchers/{mh}/unpost", {}, expect=400)
    call("DELETE", f"/trade-vouchers/{mh}", expect=400)
    call("DELETE", f"/item-openings/{op}", expect=400)
    call("POST", "/item-openings", {"item_id": st["item"], "warehouse_id": st["k1"], "quantity": 1, "value": 10_000_000, "lot_no": None,
                                    "lot_date": None, "expiry_date": None}, expect=400)
    # 7) Phiếu giao hàng ghi serial → hoá đơn lập từ phiếu giao không cần serial; bảo hành tính từ ngày giao.
    gh = tv("XK", "2026-03-20", [{"quantity": 1, "serials": ["S005"]}], pid["KH02"], delivery=True)
    dl = call("GET", f"/deliveries/pending?partnerId={pid['KH02']}")[0]["delivery_line_id"]
    tv("HD", "2026-03-25", [{"quantity": 1, "delivery_line_id": dl}], pid["KH02"])
    i5 = info("S005")
    check(i5["status"] == "sold" and i5["sale_date"].startswith("2026-03-20") and i5["customer_name"] == "Khach hai", "S005 giao hàng: đã bán từ ngày giao")
    lst = {x["serial_no"]: x["status"] for x in call("GET", f"/serials?itemId={st['item']}")}
    check(lst == {"S001": "sold", "S002": "in_stock", "S003": "in_stock", "S004": "sold", "S005": "sold"}, f"tra cứu serial ({lst})")
    det = call("GET", f"/serials/{i1['id']}")
    check(len(det["history"]) == 2 and det["history"][0]["voucher_type"] == "DK", "lịch sử S001: tồn đầu kỳ, bán")
    lines = call("GET", f"/trade-vouchers/{hd}")["lines"]
    check(lines[0]["serials"] == ["S001", "S003"] and lines[0]["track_serial"] is True, "chứng từ trả về serial của dòng")
    # 8) Phiếu bảo hành: S001 còn hạn (khách mặc định KH01); S002 chưa bán → hết / không bảo hành.
    claim = lambda sid, **k: call("POST", "/warranty-claims", dict({"claim_no": None, "received_date": "2026-06-01", "serial_id": sid, "partner_id": None,
                                                                   "contact": None, "issue": "Khong len nguon", "status": None, "resolution": None,
                                                                   "returned_date": None, "cost": 0, "note": None}, **k))
    c1 = claim(i1["id"])["id"]
    c2 = claim(info("S002")["id"])["id"]
    call("POST", "/warranty-claims", {"claim_no": None, "received_date": "2026-06-01", "serial_id": i1["id"], "partner_id": None, "contact": None,
                                      "issue": " ", "status": None, "resolution": None, "returned_date": None, "cost": 0, "note": None}, expect=400)
    cl = {c["id"]: c for c in call("GET", "/warranty-claims")}
    check(cl[c1]["in_warranty"] is True and cl[c1]["partner_name"] == "Khach mot" and cl[c1]["claim_no"].startswith("BH")
          and cl[c2]["in_warranty"] is False, "phiếu bảo hành: S001 còn hạn, S002 không")
    call("PUT", f"/warranty-claims/{c1}", {"claim_no": cl[c1]["claim_no"], "received_date": "2027-04-01", "serial_id": i1["id"], "partner_id": None,
                                           "contact": None, "issue": "Khong len nguon", "status": "done", "resolution": "Thay main", "returned_date": "2027-04-05",
                                           "cost": 500_000, "note": None})
    c = {c["id"]: c for c in call("GET", "/warranty-claims?status=done")}[c1]
    check(c["in_warranty"] is False and c["resolution"] == "Thay main", "nhận ngày 01/04/2027: hết bảo hành")
    if step == "ui":
        print("cid", cid)
        sys.exit(0)
    call("DELETE", f"/warranty-claims/{c2}")
    check(len(call("GET", f"/serials/{i1['id']}")["claims"]) == 1, "lịch sử serial có phiếu bảo hành")
    # 9) Mặt hàng đã có phát sinh kho không bật theo dõi serial được.
    it = next(x for x in call("GET", "/items") if x["id"] == st["plain"])
    tv("MH", "2026-03-05", [{"quantity": 1, "item_id": st["plain"]}], pid["NCC01"])
    call("PUT", f"/items/{st['plain']}", dict({k: it[k] for k in ("code", "name", "unit", "item_type", "vat_rate", "is_active", "cost_method")},
                                              track_serial=True), expect=400)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from warranty_claims where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from item_openings where company_id = {cid}; delete from serials where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from warehouses where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
