import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live ERP-GAPS A2: chi phí mua về sau (CP) cho dòng nhập tính giá nhập trước xuất trước đã trả lại nhà cung cấp một phần.
#  A) bán 3, trả lại 2 theo dòng gốc, rồi CP → phần đã xuất + đã trả vào giá vốn, phần vào kho rải cho 5 cái còn lại; bán / trả tiếp đúng giá; tồn về 0.
#  B) CP trước, phiếu trả lại ghi lùi ngày trước CP → phiếu trả không nhận chi phí; đánh dấu cần tính giá; tính giá xuất kho → CP tách lại, tồn khớp.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state091.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, files=None):
    headers = dict(H)
    data = None
    if files is not None:
        boundary = uuid.uuid4().hex
        name, content = files
        data = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\n"
                "Content-Type: application/vnd.openxmlformats-officedocument.spreadsheetml.sheet\r\n\r\n").encode() + content + f"\r\n--{boundary}--\r\n".encode()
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
    txt = out.decode("utf-8", "replace")
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else (txt if code >= 400 else None)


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
WH = [None]


def ln(item, qty, price=None, src=None):
    return {"item_id": item, "warehouse_id": WH[0], "to_warehouse_id": None, "description": None, "quantity": qty, "unit_price": price,
            "discount_rate": None, "discount_amount": None, "vat_rate": 10 if price else None, "account": None, "job_id": None, "order_line_id": None,
            "source_line_id": src, "source_opening_id": None}


NO = [0]


def tv(t, date, partner, lines, header, costs=None, expect=200):
    NO[0] += 1
    body = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": f"Thu 091 {t}", "header_account": header,
            "invoice_series": "C26TAA", "invoice_no": str(NO[0]), "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0,
            "post": True, "lines": lines, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": costs}
    r = call("POST", "/trade-vouchers", body, expect)
    if expect != 200:
        return r
    return call("GET", f"/trade-vouchers/{r['id']}") | {"id": r["id"]}


def item(code):
    return call("POST", "/items", {"code": code, "name": f"Hang FIFO {code}", "unit": "Cai", "item_type": "goods", "group_id": None, "inventory_account": None,
                                   "revenue_account": None, "cogs_account": None, "expense_account": None, "vat_rate": 10, "sale_price": 0, "purchase_price": 0,
                                   "min_stock": 0, "cost_method": "fifo", "barcode": None, "note": None, "is_active": True})["id"]


def cost(v, i=0):
    return float(v["lines"][i]["cost_amount"])


def gl(vid):
    return sql(f"select string_agg(account||':'||(s)::bigint, ' ' order by account) from (select account, sum(debit-credit) s from ledger_entries "
               f"where voucher_id = {vid} group by account) x")


def stock(it):
    return sql(f"select sum(qty_in - qty_out)::numeric(18,3)||'|'||sum(value_in - value_out)::bigint from stock_entries where item_id = {it}")


if step == "run":
    cid = call("POST", "/companies", {"code": "T091", "name": "Don vi thu chi phi mua ve sau FIFO da tra lai", "tax_code": None, "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    call("POST", f"/import/partners?apply=true&replace=false", files=("partners.xlsx", xlsx(
        ["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp"],
        [["KH01", "Khach le", "x", ""], ["NCC01", "NCC hang", "", "x"], ["VC01", "Van chuyen", "", "x"]])))
    pid = lambda c: int(sql(f"select id from partners where company_id = {cid} and code = '{c}'"))
    kh, ncc, vc = pid("KH01"), pid("NCC01"), pid("VC01")
    WH[0] = int(sql(f"select id from warehouses where company_id = {cid}"))
    hf, hg = item("HF"), item("HG")

    # A) Bán 3, trả lại 2 theo dòng gốc, rồi chi phí về sau 700.000.
    mh = tv("MH", "2026-03-01", ncc, [ln(hf, 10, 100000)], "331")
    src = mh["lines"][0]["id"]
    hd = tv("HD", "2026-03-02", kh, [ln(hf, 3, 150000)], "131")
    check(cost(hd) == 300000, f"bán 3 trước chi phí: 300.000 ({cost(hd)})")
    tm = tv("TM", "2026-03-03", ncc, [ln(hf, 2, 100000, src=src)], "331")
    check(cost(tm) == 200000, f"trả lại 2 theo dòng gốc (cuối lô): 200.000 ({cost(tm)})")
    cp = tv("CP", "2026-03-05", vc, [ln(hf, 0, src=src)], "331", costs=[{"description": "Cuoc van chuyen", "amount": 700000, "vat_rate": 10}])
    l = cp["lines"][0]
    check(float(l["sold_qty"]) == 5 and float(l["returned_qty"]) == 2 and float(l["expensed_cost"]) == 350000 and cost(cp) == 350000,
          f"chi phí sau khi đã trả lại một phần: không còn chặn; 5 / 10 không còn trong kho (trả 2) → 350.000 vào giá vốn, 350.000 vào kho ({l})")
    check(gl(cp["id"]) == "1331:70000 1561:350000 331:-770000 632:350000", f"bút toán CP: {gl(cp['id'])}")
    hd2 = tv("HD", "2026-03-06", kh, [ln(hf, 4, 150000)], "131")
    check(cost(hd2) == 680000, f"bán 4 sau chi phí: 4 × 170.000 ({cost(hd2)})")
    tm2 = tv("TM", "2026-03-07", ncc, [ln(hf, 1, 100000, src=src)], "331")
    check(cost(tm2) == 170000, f"trả lại thêm 1 theo dòng gốc: cái cuối còn lại 170.000 ({cost(tm2)})")
    check(stock(hf) == "0.000|0", f"tồn HF về 0, giá trị 0 ({stock(hf)})")
    tv("TM", "2026-03-08", ncc, [ln(hf, 1, 100000, src=src)], "331", expect=400)

    # B) Chi phí trước, phiếu trả lại ghi lùi ngày trước chi phí.
    mh_b = tv("MH", "2026-03-01", ncc, [ln(hg, 10, 100000)], "331")
    src_b = mh_b["lines"][0]["id"]
    cp_b = tv("CP", "2026-03-05", vc, [ln(hg, 0, src=src_b)], "331", costs=[{"description": "Cuoc", "amount": 1000000, "vat_rate": 10}])
    check(float(cp_b["lines"][0]["sold_qty"]) == 0 and cost(cp_b) == 1000000, "CP khi chưa xuất / trả: cả 1.000.000 vào kho")
    sql(f"update cost_recalc_state set dirty_from = null where company_id = {cid}")
    tm_b = tv("TM", "2026-03-04", ncc, [ln(hg, 2, 100000, src=src_b)], "331")
    check(cost(tm_b) == 200000, f"trả lại ghi lùi ngày trước CP: không nhận chi phí của CP sau đó ({cost(tm_b)})")
    check(sql(f"select dirty_from from cost_recalc_state where company_id = {cid}") == "2026-03-04", "đánh dấu giá xuất cần tính lại từ 04/03")
    r = call("POST", "/inventory/recalc-cost", {"from": "2026-03-01", "to": "2026-03-31"})
    print("   tính giá:", r)
    l = call("GET", f"/trade-vouchers/{cp_b['id']}")["lines"][0]
    check(float(l["sold_qty"]) == 2 and float(l["returned_qty"]) == 2 and float(l["expensed_cost"]) == 200000 and float(l["cost_amount"]) == 800000,
          f"tính giá xuất kho: CP tách lại 2 / 10 vào giá vốn (hàng đã trả) ({l})")
    check(gl(cp_b["id"]) == "1331:100000 1561:800000 331:-1100000 632:200000", f"bút toán CP sau tính lại: {gl(cp_b['id'])}")
    check(float(call("GET", f"/trade-vouchers/{tm_b['id']}")["lines"][0]["cost_amount"]) == 200000, "phiếu trả lại giữ 200.000")
    hd_b = tv("HD", "2026-03-10", kh, [ln(hg, 8, 250000)], "131")
    check(cost(hd_b) == 1600000 and stock(hg) == "0.000|0", f"bán 8 còn lại: 8 × 200.000, tồn về 0 ({cost(hd_b)}, {stock(hg)})")

    # Tính lại lần nữa: không đổi gì (A và B).
    call("POST", "/inventory/recalc-cost", {"from": "2026-03-01", "to": "2026-03-31"})
    again = [cost(call("GET", f"/trade-vouchers/{v['id']}")) for v in (hd, tm, cp, hd2, tm2, cp_b, tm_b, hd_b)]
    check(again == [300000, 200000, 350000, 680000, 170000, 800000, 200000, 1600000], f"tính giá lại: giữ nguyên ({again})")
    check(stock(hf) == "0.000|0" and stock(hg) == "0.000|0", "tồn hai mặt hàng vẫn 0")
    check(sql(f"select sum(debit - credit)::bigint from ledger_entries where company_id = {cid} and account like '156%'") == "0", "sổ cái 156 = 0 (khớp kho)")
    print("XONG")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from fiscal_periods where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"),
          sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
