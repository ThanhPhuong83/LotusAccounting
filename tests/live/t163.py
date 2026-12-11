import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: tính giá bán hàng loạt — giá gốc bình quân / mua gần nhất / khai báo, % lãi trên giá vốn / trên giá bán / cộng tiền, làm tròn lên; ghi vào giá bán
# mặt hàng hoặc bảng giá bán. Chạy: python -I tests/live/t163.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state163.json")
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



def mh(date, lines, later=True, partner=None, inv=None, currency="VND", rate=1, is_import=False, costs=None, expect=200, vid=None, post=True):
    b = {"voucher_type": "MH", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner or st["ncc"],
         "partner_name": None, "partner_address": None, "contact_person": None, "description": f"Mua hang {date}",
         "header_account": "331", "invoice_series": "C26TAA" if inv else None, "invoice_no": inv, "invoice_date": date if inv else None, "due_date": None,
         "order_id": None, "attachments_count": 0, "post": post, "currency": currency, "exchange_rate": rate, "cost_method": "value", "invoice_later": later,
         "is_import": is_import, "costs": costs,
         "lines": [{"item_id": st[it], "warehouse_id": st["wh"], "to_warehouse_id": None, "description": None, "vat_rate": vr, "discount_rate": None,
                    "discount_amount": None, "account": None, "job_id": None, "quantity": q, "unit_price": p, "order_line_id": None} for it, q, p, vr in lines]}
    r = call("PUT" if vid else "POST", f"/trade-vouchers/{vid}" if vid else "/trade-vouchers", b, expect=expect)
    return (vid or r["id"]) if expect == 200 else r


def gl(vid):
    return sql(f"select coalesce(string_agg(debit_account||'/'||credit_account||':'||amount::bigint, ' ' order by debit_account, credit_account, amount), '') "
               f"from voucher_lines where voucher_id = {vid}")


def bal(acc):
    return int(float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {st['cid']} and account like '{acc}%'")))


def vat_in(f, t):
    return [(r["voucher_no"][:2], r["invoice_no"], r["net"], r["vat"]) for r in call("GET", f"/tax/vat-list?side=in&from={f}&to={t}")["rows"]]





def pv(**kw):
    b = {"base": "avg", "method": "markup", "value": 20, "round_to": 1000, "group_id": None, "search": None, "price_list_id": None}
    b.update(kw)
    return {r["code"]: r for r in call("POST", "/sale-pricing/preview", b)}


if step == "run":
    cid = call("POST", "/companies", {"code": "T163", "name": "Don vi thu tinh gia ban", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp"], [["NCC01", "Nha cung cap", "x"]]))
    st["ncc"] = int(sql(f"select id from partners where company_id = {cid} and code = 'NCC01'"))
    item = lambda code, typ="goods", buy=0: call("POST", "/items", {"code": code, "name": f"Hang {code}", "unit": "Cái", "item_type": typ, "vat_rate": 10,
                                                                   "is_active": True, "cost_method": "average", "purchase_price": buy, "sale_price": 0})["id"]
    st["A"], st["B"], st["C"], st["S"] = item("A163"), item("B163"), item("C163", buy=33_000), item("S163", "service", 50_000)
    st["wh"] = int(sql(f"select min(id) from warehouses where company_id = {cid}")); save()
    mh("2026-01-05", [("A", 10, 100_000, 10)], later=False, inv="0000001")
    mh("2026-02-05", [("A", 10, 120_000, 10), ("B", 5, 83_333, 10)], later=False, inv="0000002")   # A bình quân 110.000, gần nhất 120.000

    call("POST", "/sale-pricing/preview", {"base": "x", "method": "markup", "value": 1}, expect=400)
    call("POST", "/sale-pricing/preview", {"base": "avg", "method": "margin", "value": 100}, expect=400)
    p = pv()
    check((p["A163"]["cost"], p["A163"]["new_price"]) == (110_000, 132_000) and p["B163"]["new_price"] == 100_000 and p["C163"]["new_price"] is None
          and "S163" not in p, f"bình quân + 20%, làm tròn lên 1.000: A 132.000, B 83.333 → 100.000; C chưa có giá vốn; dịch vụ không theo kho ({p['A163']}, {p['B163']['new_price']})")
    p = pv(base="last", method="margin", value=20, round_to=0)
    check(p["A163"]["new_price"] == 150_000 and p["A163"]["margin"] == 20, "giá mua gần nhất 120.000, lãi 20% trên giá bán → 150.000")
    p = pv(base="catalog", method="add", value=7_000)
    check(p["C163"]["new_price"] == 40_000 and p["S163"]["new_price"] == 57_000 and p["A163"]["new_price"] is None, "giá mua khai báo + 7.000: C 40.000, dịch vụ 57.000")
    check(list(pv(search="b16")) == ["B163"], "tìm theo mã")

    # Ghi vào giá bán mặt hàng.
    call("POST", "/sale-pricing/apply", {"target": "items", "price_list_id": None, "rows": [{"item_id": st["A"], "price": 132_000}, {"item_id": st["B"], "price": 99_500}]})
    check(sql(f"select string_agg(code||'='||sale_price::bigint, ',' order by code) from items where company_id = {cid} and code in ('A163','B163')") == "A163=132000,B163=99500",
          "cập nhật giá bán mặt hàng (B sửa tay 99.500)")
    p = pv()
    check(p["A163"]["current_price"] == 132_000 and p["A163"]["change"] == 0, "xem lại: giá hiện tại = giá mới, chênh 0%")
    # Ghi vào bảng giá bán (thêm dòng / sửa giá dòng có sẵn).
    pl = call("POST", "/price-lists", {"code": "BL163", "name": "Bang gia le", "side": "sale", "partner_id": None, "currency": "VND", "valid_from": None,
                                       "valid_to": None, "note": None, "is_active": True, "items": [{"item_id": st["A"], "min_qty": 0, "price": 125_000, "discount_rate": 5}]})["id"]
    p = pv(price_list_id=pl)
    check(p["A163"]["current_price"] == 125_000 and p["B163"]["current_price"] is None, "theo bảng giá: giá hiện tại lấy từ bảng giá")
    call("POST", "/sale-pricing/apply", {"target": "price_list", "price_list_id": pl, "rows": [{"item_id": st["A"], "price": 132_000}, {"item_id": st["B"], "price": 100_000}]})
    check(sql(f"select string_agg(i.code||'='||pli.price::bigint||'/'||pli.discount_rate::int, ',' order by i.code) from price_list_items pli join items i on i.id = pli.item_id where pli.price_list_id = {pl}")
          == "A163=132000/5,B163=100000/0", "bảng giá: sửa giá A (giữ chiết khấu 5%), thêm B")
    call("POST", "/sale-pricing/apply", {"target": "price_list", "price_list_id": None, "rows": [{"item_id": st["A"], "price": 1}]}, expect=400)
    call("POST", "/sale-pricing/apply", {"target": "items", "rows": []}, expect=400)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from stock_entries where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from price_lists where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; "
                  f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
