import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live C5: hạn dùng theo lô — mặt hàng theo dõi hạn dùng (bắt buộc đích danh), hoá đơn mua bắt buộc hạn dùng, lô gợi ý theo hạn sớm nhất (FEFO),
# hoá đơn bán chặn lô hết hạn (xuất huỷ được), hàng bán trả lại lấy hạn lô đã bán, tồn kho theo lô / hạn dùng, việc cần làm, tồn đầu kỳ, nhập Excel.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state125.json")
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
    ok = code == expect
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


COLS = ["Số chứng từ", "Ngày chứng từ", "Mã nhà cung cấp", "Ký hiệu hoá đơn", "Số hoá đơn", "Ngày hoá đơn", "TK công nợ / thanh toán", "Chứng từ nhập",
        "Mã hàng", "Nội dung chi phí", "Số tiền", "Thuế suất GTGT", "Phân bổ theo", "Loại tiền", "Tỷ giá"]



def tv(t, date, partner, lines, expect=200, header=None):
    return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                            "partner_name": None, "partner_address": None, "contact_person": None, "description": f"{t} thu 125",
                                            "header_account": header, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None,
                                            "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
                                            "lines": [{"item_id": st["item"], "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": None,
                                                       "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "order_line_id": None,
                                                       **x} for x in lines]}, expect=expect)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]

if step == "run":
    import datetime
    today = datetime.date.today()
    D = lambda n: (today + datetime.timedelta(days=n)).isoformat()
    cid = call("POST", "/companies", {"code": "T125", "name": "Don vi thu han dung theo lo", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Khách hàng"], [["NCC01", "Nha thuoc si", "x", ""], ["KH01", "Khach le", "", "x"]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    item = {"code": "THUOC", "name": "Thuoc A", "unit": "Hộp", "item_type": "goods", "vat_rate": 5, "is_active": True, "track_expiry": True}
    st["item"] = call("POST", "/items", {**item, "cost_method": "specific"})["id"]; save()
    # Mặt hàng bình quân cũng theo dõi hạn dùng được: lô còn tồn suy theo nhập trước xuất trước (mọi kho).
    avg = call("POST", "/items", {**item, "code": "THUOCBQ", "cost_method": "average"})["id"]
    st["avg"] = avg; save()

    # Hoá đơn mua: thiếu hạn dùng → chặn; 3 lô: A1 đã hết hạn (5 ngày trước), B1 còn xa, C1 sắp hết hạn (15 ngày nữa).
    tv("MH", "2026-11-01", pid["NCC01"], [{"quantity": 10, "unit_price": 100_000}], expect=400)
    a1 = tv("MH", "2026-11-01", pid["NCC01"], [{"quantity": 10, "unit_price": 100_000, "lot_no": "A1", "expiry_date": D(-5)}])["id"]
    b1 = tv("MH", "2026-11-05", pid["NCC01"], [{"quantity": 10, "unit_price": 110_000, "lot_no": "B1", "expiry_date": D(200)}])["id"]
    c1 = tv("MH", "2026-11-10", pid["NCC01"], [{"quantity": 5, "unit_price": 120_000, "lot_no": "C1", "expiry_date": D(15)}])["id"]
    lid = {k: int(sql(f"select id from trade_lines where voucher_id = {v}")) for k, v in (("A1", a1), ("B1", b1), ("C1", c1))}
    check(sql(f"select lot_no||'|'||expiry_date from trade_lines where id = {lid['C1']}") == f"C1|{D(15)}", "dòng nhập lưu số lô + hạn dùng")
    lots = call("GET", f"/inventory/lots?itemId={st['item']}&date={today.isoformat()}")
    check([l["lot_no"] for l in lots] == ["A1", "C1", "B1"], f"gợi ý lô theo hạn dùng sớm nhất (FEFO): {[l['lot_no'] for l in lots]}")

    # Hoá đơn bán lô A1 (hết hạn) → chặn; bán 2 hộp lô C1 được; xuất huỷ lô A1 được.
    e = tv("HD", today.isoformat(), pid["KH01"], [{"quantity": 2, "unit_price": 150_000, "source_line_id": lid["A1"]}], expect=400, header="131")
    check("hết hạn dùng" in json.dumps(e, ensure_ascii=False), "hoá đơn bán lô đã hết hạn: chặn")
    todo = next((t for t in call("GET", "/todo")["items"] if t["key"] == "lot-expiry"), None)
    check(todo is not None and todo["severity"] == "high" and todo["count"] == 2, f"việc cần làm: lô hết hạn + sắp hết hạn ({todo and todo['title']})")
    hd = tv("HD", today.isoformat(), pid["KH01"], [{"quantity": 2, "unit_price": 150_000, "source_line_id": lid["C1"]}], header="131")["id"]
    tv("XK", today.isoformat(), None, [{"quantity": 10, "unit_price": None, "source_line_id": lid["A1"]}], header="811")
    r = call("GET", "/inventory/lot-expiry")
    got = [(x["lot"], x["quantity"], x["status"]) for x in r["rows"]]
    check(got == [("C1", 3, "soon"), ("B1", 10, "ok")] and r["warn_days"] == 30, f"tồn theo lô / hạn dùng: C1 còn 3 sắp hết hạn, B1 còn hạn, A1 đã huỷ ({got})")
    todo = next((t for t in call("GET", "/todo")["items"] if t["key"] == "lot-expiry"), None)
    check(todo is not None and todo["severity"] == "warn" and todo["count"] == 1, "sau khi huỷ lô hết hạn: còn nhắc lô sắp hết hạn")
    s = call("GET", "/system/settings"); s["expiry_warn_days"] = 10; call("PUT", "/system/settings", s)
    check(all(t["key"] != "lot-expiry" for t in call("GET", "/todo")["items"]), "báo trước 10 ngày: C1 (15 ngày) chưa nhắc")

    # Bình quân: nhập P1 (hạn −3 ngày) 10, P2 (hạn +100) 10, bán 12 → còn 8 suy thuộc lô P2 mới nhất; P1 coi như đã xuất hết.
    tv2 = lambda t, d, lines, header=None, partner=None: call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": d, "posting_date": d,
        "partner_id": partner, "partner_name": None, "partner_address": None, "contact_person": None, "description": "bq", "header_account": header,
        "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": True,
        "currency": "VND", "exchange_rate": 1, "lines": [{"item_id": st["avg"], "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": None,
        "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "order_line_id": None, **x} for x in lines]})
    tv2("MH", "2026-11-02", [{"quantity": 10, "unit_price": 50_000, "lot_no": "P1", "expiry_date": D(-3)}], "331", pid["NCC01"])
    tv2("MH", "2026-11-06", [{"quantity": 10, "unit_price": 60_000, "lot_no": "P2", "expiry_date": D(100)}], "331", pid["NCC01"])
    tv2("HD", today.isoformat(), [{"quantity": 12, "unit_price": 90_000}], "131", pid["KH01"])
    bq = [(x["lot"], x["quantity"], x["warehouse_code"], x["status"]) for x in call("GET", "/inventory/lot-expiry")["rows"] if x["item_code"] == "THUOCBQ"]
    check(bq == [("P2", 8, "Mọi kho", "ok")], f"bình quân: còn 8 thuộc lô P2 (nhập trước xuất trước), P1 hết hạn đã xuất hết ({bq})")

    # Hàng bán trả lại không ghi hạn → lấy theo lô đã bán (C1).
    hd_line = int(sql(f"select id from trade_lines where voucher_id = {hd}"))
    tl = tv("TL", today.isoformat(), pid["KH01"], [{"quantity": 1, "unit_price": 150_000, "source_line_id": hd_line}], header="131")["id"]
    check(sql(f"select lot_no||'|'||expiry_date from trade_lines where voucher_id = {tl}") == f"C1|{D(15)}", "hàng bán trả lại: số lô + hạn dùng theo lô đã bán")

    # Tồn đầu kỳ: thiếu hạn dùng → chặn; có → lô DK trong gợi ý.
    wh = int(sql(f"select id from warehouses where company_id = {cid} order by id limit 1"))
    call("POST", "/item-openings", {"item_id": st["item"], "warehouse_id": wh, "quantity": 4, "value": 400_000, "lot_no": "DK1"}, expect=400)
    call("POST", "/item-openings", {"item_id": st["item"], "warehouse_id": wh, "quantity": 4, "value": 400_000, "lot_no": "DK1", "expiry_date": D(100)})
    lots = call("GET", f"/inventory/lots?itemId={st['item']}&date={today.isoformat()}")
    check([l["lot_no"] for l in lots] == ["C1", "C1", "DK1", "B1"], f"lô tồn đầu kỳ có hạn dùng xếp theo hạn (C1 thứ hai: lô của phiếu hàng bán trả lại) ({[l['lot_no'] for l in lots]})")

    # Nhập Excel hoá đơn mua có cột Lô + Hạn dùng; thiếu hạn dùng → lỗi dòng (có lỗi thì không lập chứng từ nào).
    COLS = ["Loại chứng từ", "Số chứng từ", "Ngày", "Mã đối tượng", "Mã hàng", "Số lượng", "Đơn giá", "Lô xuất", "Hạn dùng"]
    r = call("POST", "/trade-import?apply=true", files=("mh.xlsx", xlsx(COLS, [["MH", "MHX2", "20/11/2026", "NCC01", "THUOC", 6, 90_000, "X2", ""]]), "application/octet-stream"))
    err = json.dumps(r, ensure_ascii=False)
    check(r["errors"] == 1 and "hạn dùng" in err, "nhập Excel thiếu hạn dùng: báo lỗi dòng")
    r = call("POST", "/trade-import?apply=true", files=("mh.xlsx", xlsx(COLS, [["MH", "MHX1", "20/11/2026", "NCC01", "THUOC", 6, 90_000, "X1", "31/12/2027"]]), "application/octet-stream"))
    check(r["applied"] and sql(f"select string_agg(t.lot_no||'|'||t.expiry_date, ',') from trade_lines t join vouchers v on v.id = t.voucher_id where v.company_id = {cid} and v.voucher_no = 'MHX1'") == "X1|2027-12-31",
          "nhập Excel: lô X1 hạn 31/12/2027")
    print("XONG")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from item_openings where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
