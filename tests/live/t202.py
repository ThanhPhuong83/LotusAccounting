# Thử live (155): đánh giá nhà cung cấp — giá so bình quân các NCC cùng mặt hàng, giao đúng hạn / đủ số lượng theo dòng đơn mua có hạn giao trong kỳ
# (ngày trễ cho phép, đơn huỷ không tính), chất lượng (trả lại + giảm giá hàng mua), trọng số / bỏ tiêu chí không có số liệu, xếp hạng, chi tiết, lưu kết quả kỳ
# (lưu lại thay, ghi chú, xoá), xếp hạng gần nhất ở so sánh báo giá nhà cung cấp.
# Chạy: python -I tests/live/t202.py run | clean (run để lại dữ liệu cho ui/erp-202-shot.js).
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state202.json")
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







def order(kind, partner, lines, delivery=None, date="2026-03-02", **kw):
    b = {"kind": kind, "order_no": None, "order_date": date, "delivery_date": delivery, "partner_id": partner, "description": f"{kind} thu 202", "status": "open",
         "currency": "VND", "exchange_rate": 1,
         "lines": [dict({"description": None, "discount_rate": None, "discount_amount": None, "vat_rate": 10}, **l) for l in lines], **kw}
    return call("POST", "/orders", b)["id"]


def trade(t, date, partner, lines, price_only=False, costs=None):
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
         "partner_name": None, "partner_address": None, "contact_person": None, "description": f"{t} {date}",
         "header_account": None, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None,
         "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "price_only": price_only, "cost_method": "value",
         "costs": costs, "lines": [{"item_id": it, "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10,
                                    "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "quantity": q,
                                    "unit_price": p, "order_line_id": ol, "source_line_id": src} for it, q, p, ol, src in lines]}
    return call("POST", "/trade-vouchers", b)["id"]


def ev(**kw):
    q = "&".join(f"{k}={v}" for k, v in dict({"from": "2026-03-01", "to": "2026-03-31"}, **kw).items())
    return {r["partner_code"]: r for r in call("GET", f"/ap/supplier-evaluation?{q}")["rows"]}


def line_of(vid):
    return call("GET", f"/trade-vouchers/{vid}")["lines"][0]["id"]


if step == "run":
    cid = call("POST", "/companies", {"code": "T202", "name": "Don vi thu danh gia nha cung cap", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    P = {}
    for code, name, emp in (("NCC01", "Nha cung cap A", False), ("NCC02", "Nha cung cap B", False), ("NCC03", "Nha cung cap C", False), ("NV01", "Nhan vien", True)):
        P[code] = call("POST", "/partners", {"code": code, "name": name, "is_supplier": not emp, "is_employee": emp, "is_active": True})["id"]
    base = {"unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"}
    X = call("POST", "/items", dict(base, code="X", name="Hang X"))["id"]
    Y = call("POST", "/items", dict(base, code="Y", name="Hang Y"))["id"]

    # A: giao đúng hạn, đủ, giá X rẻ hơn bình quân; mua thêm Y (chỉ A bán → không tính giá); giảm giá hàng mua 50.000.
    poa = order("PO", P["NCC01"], [{"item_id": X, "quantity": 10, "unit_price": 100_000}], delivery="2026-03-10")
    mha = trade("MH", "2026-03-08", P["NCC01"], [(X, 10, 100_000, call("GET", f"/orders/{poa}")["lines"][0]["id"], None), (Y, 2, 50_000, None, None)])
    trade("CP", "2026-03-12", P["NCC01"], [(X, 10, None, None, line_of(mha))], price_only=True,
          costs=[{"description": "Giam gia", "account": None, "partner_id": None, "amount": 50_000, "vat_rate": 10}])
    # B: giao trễ (15/03, hạn 10/03), thiếu (6/10), đắt hơn 20%, trả lại 1 cái.
    pob = order("PO", P["NCC02"], [{"item_id": X, "quantity": 10, "unit_price": 100_000}], delivery="2026-03-10")
    mhb = trade("MH", "2026-03-15", P["NCC02"], [(X, 6, 120_000, call("GET", f"/orders/{pob}")["lines"][0]["id"], None)])
    trade("TM", "2026-03-20", P["NCC02"], [(X, 1, 120_000, None, line_of(mhb))])
    # C: đơn mua đến hạn chưa giao; đơn huỷ và đơn hạn ngoài kỳ không tính.
    order("PO", P["NCC03"], [{"item_id": Y, "quantity": 5, "unit_price": 50_000}], delivery="2026-03-20")
    poc2 = order("PO", P["NCC03"], [{"item_id": Y, "quantity": 7, "unit_price": 50_000}], delivery="2026-03-22")
    call("PUT", f"/orders/{poc2}/status", {"status": "cancelled"})
    order("PO", P["NCC03"], [{"item_id": Y, "quantity": 9, "unit_price": 50_000}], delivery="2026-04-05")

    r = ev()
    a, b, c = r["NCC01"], r["NCC02"], r["NCC03"]
    check(float(a["price_diff_percent"]) < 0 and float(a["price_score"]) == 100, f"A rẻ hơn bình quân: {a['price_diff_percent']}% → 100")
    check(abs(float(b["price_diff_percent"]) - 11.63) < 0.01 and float(b["price_score"]) == 76.7, f"B đắt hơn 11,63%: điểm {b['price_score']}")
    check(float(a["time_score"]) == 100 and float(a["qty_score"]) == 100, "A đúng hạn, đủ")
    check(float(b["time_score"]) == 0 and float(b["qty_score"]) == 60 and b["late_lines"] == 1, f"B trễ: đúng hạn {b['time_score']}, đủ {b['qty_score']}")
    check(float(a["quality_score"]) == 77.3 and float(a["allowances"]) == 50_000, f"A chất lượng (giảm giá 50.000 / 1.100.000): {a['quality_score']}")
    check(float(b["quality_score"]) == 16.7 and float(b["returns"]) == 120_000, f"B chất lượng (trả 120.000 / 720.000): {b['quality_score']}")
    check(float(a["total_score"]) == 95.5 and a["grade"] == "A", f"A tổng {a['total_score']} hạng {a['grade']}")
    check(b["grade"] == "D" and abs(float(b["total_score"]) - 38.35) <= 0.05, f"B tổng {b['total_score']} hạng {b['grade']}")
    check(c["po_lines"] == 1 and float(c["time_score"]) == 0 and c["price_score"] is None and c["quality_score"] is None and c["grade"] == "D",
          f"C: 1 dòng đơn đến hạn (huỷ / ngoài kỳ không tính), chưa giao → D {c}")
    # Trễ cho phép 7 ngày: B nhận 15/03 ≤ 17/03 → 60.
    b7 = ev(graceDays=7)["NCC02"]
    check(float(b7["time_score"]) == 60 and b7["grade"] == "C", f"trễ cho phép 7 ngày: đúng hạn {b7['time_score']}, hạng {b7['grade']}")
    # Chỉ tiêu chí giá: C không có số liệu → không xếp hạng.
    g = ev(wPrice=100, wTime=0, wQty=0, wQuality=0)
    check(float(g["NCC02"]["total_score"]) == 76.7 and g["NCC03"]["grade"] is None, "chỉ tính giá: C không xếp hạng")
    call("GET", "/ap/supplier-evaluation?wPrice=0&wTime=0&wQty=0&wQuality=0", expect=400)
    call("GET", "/ap/supplier-evaluation?graceDays=61", expect=400)
    call("GET", "/ap/supplier-evaluation?from=2026-04-01&to=2026-03-01", expect=400)

    d = call("GET", f"/ap/supplier-evaluation/detail?partnerId={P['NCC02']}&from=2026-03-01&to=2026-03-31")
    check(len(d["po_lines"]) == 1 and d["po_lines"][0]["late"] and float(d["po_lines"][0]["received"]) == 6, "chi tiết: dòng đơn trễ, nhận 6")
    check(len(d["prices"]) == 1 and abs(float(d["prices"][0]["diff_percent"]) - 11.63) < 0.01, "chi tiết: giá so bình quân")
    check(len(d["defects"]) == 1 and d["defects"][0]["voucher_type"] == "TM", "chi tiết: hàng trả lại")

    # Lưu kết quả kỳ: 3 NCC; lưu lại thay (giữ ghi chú); xếp hạng gần nhất ở danh sách và so sánh báo giá.
    s = call("POST", "/ap/supplier-evaluations", {"from": "2026-03-01", "to": "2026-03-31", "w_price": 30, "w_time": 30, "w_qty": 20, "w_quality": 20, "grace_days": 0})
    check(s["saved"] == 3, f"lưu 3 nhà cung cấp ({s})")
    eid = int(sql(f"select id from supplier_evaluations where partner_id = {P['NCC02']}"))
    call("PUT", f"/ap/supplier-evaluations/{eid}", {"note": "Nhac nho giao dung han"})
    call("POST", "/ap/supplier-evaluations", {"from": "2026-03-01", "to": "2026-03-31", "w_price": 30, "w_time": 30, "w_qty": 20, "w_quality": 20, "grace_days": 7})
    check(sql(f"select count(*) || grade || coalesce(note, '') from supplier_evaluations where company_id = {cid} and partner_id = {P['NCC02']} group by grade, note")
          == "1CNhac nho giao dung han", "lưu lại cùng kỳ: thay điểm, giữ ghi chú")
    r = ev()
    check(r["NCC02"]["last_grade"] == "C" and r["NCC01"]["last_grade"] == "A", "cột đã lưu gần nhất")
    hist = call("GET", f"/ap/supplier-evaluation/detail?partnerId={P['NCC02']}")["history"]
    check(len(hist) == 1 and hist[0]["note"] == "Nhac nho giao dung han", "lịch sử kết quả đã lưu")
    pr = order("PR", P["NV01"], [{"item_id": X, "quantity": 5, "unit_price": 100_000, "vat_rate": None}], delivery="2026-04-20", date="2026-04-01")
    rl = call("GET", f"/orders/{pr}")["lines"][0]["id"]
    for code, price in (("NCC01", 101_000), ("NCC02", 95_000)):
        order("RQ", P[code], [{"item_id": X, "quantity": 5, "unit_price": price, "request_line_id": rl}], request_id=pr, date="2026-04-02", valid_until="2026-04-30")
    cmp = {q["partner_code"]: q for q in call("GET", f"/purchase-requests/{pr}/comparison?asOf=2026-04-03")["quotes"]}
    check(cmp["NCC01"]["supplier_grade"] == "A" and cmp["NCC02"]["supplier_grade"] == "C", f"so sánh báo giá có xếp hạng NCC {[(k, v['supplier_grade']) for k, v in cmp.items()]}")
    tmp = call("POST", "/ap/supplier-evaluations", {"from": "2026-02-01", "to": "2026-02-28", "w_price": 30, "w_time": 30, "w_qty": 20, "w_quality": 20, "grace_days": 0})
    check(tmp["saved"] == 0, "kỳ không có số liệu: không lưu gì")
    call("DELETE", f"/ap/supplier-evaluations/{int(sql(f'select id from supplier_evaluations where partner_id = {P["NCC03"]}'))}")
    check(sql(f"select count(*) from supplier_evaluations where company_id = {cid}") == "2", "xoá một kết quả")
    call("DELETE", "/ap/supplier-evaluations/999999999", expect=404)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from supplier_evaluations where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
