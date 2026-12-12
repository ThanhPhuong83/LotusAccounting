# Thử live (156): khả năng đáp ứng đơn bán — kiểm số lượng cần giao vào ngày (không lấy hàng đã cam kết cho đơn sau, ngày sớm nhất đủ hàng, quy đổi đơn vị,
# bỏ nhu cầu của chính đơn đang sửa, bỏ dịch vụ), diễn biến tồn / số hứa giao được của mặt hàng (đơn mua, lệnh sản xuất, nhập kho ngày sau), phân bổ cho
# các dòng đơn bán đang mở (đã giao một phần, đơn huỷ không tính, đơn quá hạn), việc cần làm, tuỳ chọn đơn vị.
# Chạy: python -I tests/live/t203.py run | clean (run để lại dữ liệu cho ui/erp-203-shot.js).
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state203.json")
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



H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def imp(kind, headers, rows, apply=True):
    return call("POST", f"/import/{kind}?apply={'true' if apply else 'false'}&replace=false",
                files=(f"{kind}.xlsx", xlsx(headers, rows), "application/octet-stream"))








from datetime import date, timedelta
T = date.today()
def D(n):
    return (T + timedelta(days=n)).isoformat()


def order(kind, partner, lines, odate, delivery, status="open"):
    b = {"kind": kind, "order_no": None, "order_date": odate, "delivery_date": delivery, "partner_id": partner, "description": f"{kind} thu 203", "status": status,
         "currency": "VND", "exchange_rate": 1,
         "lines": [{"item_id": it, "quantity": q, "unit_price": 100_000, "description": None, "discount_rate": None, "discount_amount": None, "vat_rate": 10}
                   for it, q in lines]}
    return call("POST", "/orders", b)["id"]


def trade(t, d, partner, lines):
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": partner,
         "partner_name": None, "partner_address": None, "contact_person": None, "description": f"{t} {d}",
         "header_account": None, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None,
         "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
         "lines": [{"item_id": it, "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10,
                    "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "quantity": q,
                    "unit_price": 100_000, "order_line_id": ol} for it, q, ol in lines]}
    return call("POST", "/trade-vouchers", b)["id"]


def chk(lines, d, order_id=None):
    return call("POST", "/atp/check", {"date": d, "order_id": order_id, "lines": [dict({"uom": None}, **l) for l in lines]})


def settings(**kw):
    s = call("GET", "/system/settings")
    s.update(kw)
    return call("PUT", "/system/settings", s)


if step == "run":
    cid = call("POST", "/companies", {"code": "T203", "name": "Don vi thu kha nang dap ung", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    P = {}
    for code, name, cus in (("KH01", "Khach hang 1", True), ("KH02", "Khach hang 2", True), ("NCC01", "Nha cung cap", False)):
        P[code] = call("POST", "/partners", {"code": code, "name": name, "is_customer": cus, "is_supplier": not cus, "is_active": True})["id"]
    base = {"unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"}
    A = call("POST", "/items", dict(base, code="A", name="Hang A"))["id"]
    HB = call("POST", "/items", dict(base, code="HB", name="Hang HB"))["id"]
    DV = call("POST", "/items", dict(base, code="DV", name="Dich vu", item_type="service"))["id"]
    call("PUT", f"/items/{A}/units", {"units": [{"unit": "Hộp", "factor": 2, "is_sale_default": False, "is_purchase_default": False, "barcode": None}]})
    st["items"] = {"A": A, "HB": HB}; save()

    # Tồn A 10; SO1 (A 6, giao T+3) đã giao 2; SO2 (A 8, giao T+5); SO3 (HB 5 + dịch vụ, quá hạn T−2); SO4 huỷ; đơn nháp không tính.
    trade("MH", D(-5), P["NCC01"], [(A, 10, None)])
    so1 = order("SO", P["KH01"], [(A, 6)], D(-1), D(3))
    so2 = order("SO", P["KH02"], [(A, 8)], D(0), D(5))
    so3 = order("SO", P["KH01"], [(HB, 5), (DV, 1)], D(-3), D(-2))
    so4 = order("SO", P["KH02"], [(A, 100)], D(0), D(1))
    call("PUT", f"/orders/{so4}/status", {"status": "cancelled"})
    order("SO", P["KH02"], [(A, 50)], D(0), D(1), status="draft")
    trade("HD", D(-1), P["KH01"], [(A, 2, call("GET", f"/orders/{so1}")["lines"][0]["id"])])
    # Nguồn: đơn mua A 10 giao T+10, lệnh sản xuất A 2 hoàn thành T+8, hoá đơn mua HB 3 ghi sổ ngày T+7.
    order("PO", P["NCC01"], [(A, 10)], D(0), D(10))
    call("POST", "/production-orders", {"code": None, "order_date": D(0), "due_date": D(8), "job_id": None, "warehouse_id": None,
                                        "finished_warehouse_id": None, "description": "Lenh 203", "lines": [{"item_id": A, "quantity": 2, "note": None}]})
    trade("MH", D(7), P["NCC01"], [(HB, 3, None)])
    st["orders"] = {"SO1": so1, "SO2": so2, "SO3": so3}; save()

    # 1) Phân bổ cho đơn bán.
    r = call("GET", "/atp/sales-orders")["rows"]
    by = {(x["order_id"], x["item_code"]): x for x in r}
    check(len(r) == 3 and (so4, "A") not in by and all(x["item_code"] != "DV" for x in r), f"3 dòng đơn bán đang mở (huỷ / nháp / dịch vụ không tính): {len(r)}")
    a1, a2, b3 = by[(so1, "A")], by[(so2, "A")], by[(so3, "HB")]
    check(float(a1["remaining"]) == 4 and float(a1["on_time"]) == 4 and a1["state"] == "ok", f"SO1 còn 4 (đã giao 2), đủ đúng hạn {a1}")
    check(float(a2["on_time"]) == 4 and float(a2["short"]) == 4 and a2["full_date"][:10] == D(10) and a2["state"] == "late" and a2["days_late"] == 5,
          f"SO2: giao đúng hạn 4, thiếu 4, đủ ngày T+10 (trễ 5 ngày) {a2}")
    check(float(b3["on_time"]) == 0 and b3["state"] == "none" and b3["full_date"] is None and b3["overdue"], f"SO3: quá hạn, nhập về 3 < 5 → chưa có nguồn đủ {b3}")
    check(len(call("GET", "/atp/sales-orders?onlyShort=true")["rows"]) == 2, "chỉ dòng không đủ: 2")
    check({x["order_id"] for x in call("GET", f"/atp/sales-orders?partnerId={P['KH01']}")["rows"]} == {so1, so3}, "lọc khách hàng")
    check({x["order_id"] for x in call("GET", f"/atp/sales-orders?to={D(4)}")["rows"]} == {so1, so3}, "lọc hạn giao đến T+4")
    check(len(call("GET", f"/atp/sales-orders?itemId={HB}")["rows"]) == 1, "lọc mặt hàng")

    # 2) Diễn biến mặt hàng A.
    it = call("GET", f"/atp/items/{A}")
    pts = [(p["date"][:10], p["kind"], float(p["in"]), float(p["out"]), float(p["balance"]), float(p["available"])) for p in it["points"]]
    check(float(it["on_hand"]) == 8 and float(it["available_now"]) == 0 and float(it["ending"]) == 8, f"A: tồn 8, hứa giao thêm ngay 0, cuối 8 ({it['on_hand']}, {it['available_now']})")
    check(pts == [(D(3), "SO", 0, 4, 4, 0), (D(5), "SO", 0, 8, -4, 0), (D(8), "MO", 2, 0, -2, 0), (D(10), "PO", 10, 0, 8, 8)], f"diễn biến A {pts}")
    sp = [p for p in it["points"] if p["kind"] == "SO" and p["order_id"] == so2][0]
    check(float(sp["short"]) == 4 and sp["full_date"][:10] == D(10), "dòng đơn SO2 trong diễn biến: thiếu 4, đủ T+10")
    call("GET", f"/atp/items/{DV}", expect=404)

    # 3) Kiểm khi lập đơn.
    c = chk([{"item_id": A, "quantity": 3}], D(4))
    x = c["items"][0]
    check(c["enabled"] and not x["ok"] and float(x["available"]) == 0 and x["earliest_date"][:10] == D(10) and float(x["short"]) == 3,
          f"A 3 ngày T+4: không đủ (hàng đã cam kết cho SO2), đủ từ T+10 {x}")
    x = chk([{"item_id": A, "quantity": 1, "uom": "Hộp"}, {"item_id": A, "quantity": 1}], D(4))["items"][0]
    check(float(x["quantity"]) == 3 and x["earliest_date"][:10] == D(10), f"quy đổi 1 hộp = 2 cái, cộng theo mặt hàng {x['quantity']}")
    x = chk([{"item_id": A, "quantity": 9}], D(4))["items"][0]
    check(x["earliest_date"] is None, "A 9: các nguồn đã có không đủ")
    x = chk([{"item_id": A, "quantity": 8}], D(5), so2)["items"][0]
    check(float(x["available"]) == 4 and x["earliest_date"][:10] == D(10), f"sửa SO2 (xét ở chỗ của chính nó): ngày giao có 4, đủ T+10 {x}")
    x = chk([{"item_id": A, "quantity": 6}], D(3), so1)["items"][0]
    check(x["ok"] and float(x["quantity"]) == 4, f"mở lại SO1 (đã giao 2): kiểm phần còn 4, vẫn đủ — không bị SO2 hạn sau chiếm {x}")
    x = chk([{"item_id": A, "quantity": 6}], D(6), so1)["items"][0]
    check(not x["ok"] and float(x["available"]) == 0 and x["earliest_date"][:10] == D(10), f"dời SO1 sang T+6 (sau SO2): SO2 giao trước, SO1 đủ T+10 {x}")
    x = chk([{"item_id": A, "quantity": 8}], D(12))["items"][0]
    check(x["ok"] and x["earliest_date"][:10] == D(12), "A 8 ngày T+12: đủ")
    c = chk([{"item_id": DV, "quantity": 1}, {"item_id": HB, "quantity": 0}], D(-3))
    check(c["items"] == [] and c["date"][:10] == D(0), "dịch vụ / số lượng 0 bỏ qua; ngày đã qua tính là hôm nay")

    # 4) Việc cần làm (nhắc trước 7 ngày: SO2 hạn T+5, SO3 quá hạn), tuỳ chọn.
    todo = [t for t in call("GET", "/todo")["items"] if t["key"] == "sales-shortage"]
    check(todo and todo[0]["count"] == 2 and todo[0]["severity"] == "high", f"việc cần làm: 2 dòng không đủ hàng, có dòng chưa có nguồn {todo}")
    settings(atp_warn_days=3)
    todo = [t for t in call("GET", "/todo")["items"] if t["key"] == "sales-shortage"]
    check(todo and todo[0]["count"] == 1, "nhắc trước 3 ngày: chỉ SO3")
    call("PUT", "/system/settings", dict(call("GET", "/system/settings"), atp_warn_days=91), expect=400)
    settings(atp_check=False)
    check(not chk([{"item_id": A, "quantity": 1}], D(0))["enabled"] and not [t for t in call("GET", "/todo")["items"] if t["key"] == "sales-shortage"],
          "tắt kiểm tra: dải không hiện, không nhắc")
    settings(atp_check=True, atp_warn_days=7)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from production_orders where company_id = {cid}; delete from orders where company_id = {cid}; "
                  f"delete from item_units where company_id = {cid}; delete from items where company_id = {cid}; delete from warehouses where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
