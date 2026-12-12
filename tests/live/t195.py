# Thử live (151): sức chứa vị trí — danh mục (sức chứa, chặn khi vượt, còn trống, % đầy), nhập / điều chuyển làm vượt sức chứa bị chặn (vị trí bật chặn),
# vị trí không bật chặn chỉ cảnh báo, lấy bớt hàng khỏi vị trí đang quá đầy vẫn được, kiểm kê theo vị trí không bị chặn, nhập Excel cột sức chứa.
# Chạy: python -I tests/live/t195.py run | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state195.json")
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


def err(method, path, body):
    """Gọi mong lỗi: trả (mã, thông báo)."""
    try:
        urllib.request.urlopen(urllib.request.Request(B + path, method=method, headers=dict(H, **{"Content-Type": "application/json"}),
                                                      data=json.dumps(body).encode() if body is not None else None))
    except urllib.error.HTTPError as ex:
        m = json.loads(ex.read().decode() or "{}").get("message", "")
        print(f"    -> {ex.code} {m}")
        return ex.code, m
    return 200, ""


def voucher(t, date, lines, partner=None, header=None):
    return {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
            "partner_name": None, "partner_address": None, "contact_person": None, "description": f"{t} {date}",
            "header_account": header, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None,
            "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
            "lines": [{"item_id": it, "warehouse_id": wh, "to_warehouse_id": tw, "description": None, "vat_rate": 10 if p else None,
                       "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "quantity": q,
                       "unit_price": p, "order_line_id": None, "bin_id": b, "to_bin_id": tb} for it, wh, tw, q, p, b, tb in lines]}


def trade(t, date, lines, partner=None, header=None, vid=None):
    b = voucher(t, date, lines, partner, header)
    r = call("PUT" if vid else "POST", f"/trade-vouchers/{vid}" if vid else "/trade-vouchers", b)
    return vid or r["id"]


def move(date, wh, lines, mid=None):
    b = {"move_no": None, "move_date": date, "warehouse_id": wh, "description": f"Dieu chuyen {date}",
         "lines": [{"item_id": it, "from_bin_id": f, "to_bin_id": t, "quantity": q, "note": None} for it, f, t, q in lines]}
    return call("PUT" if mid else "POST", f"/bin-moves/{mid}" if mid else "/bin-moves", b)




def bins():
    return {x["code"]: x for x in call("GET", "/warehouse-bins")}


def nk(date, it, q, b):
    return trade("NK", date, [(it, None, None, q, 100000, b, None)], header=None)


if step == "run":
    cid = call("POST", "/companies", {"code": "T195", "name": "Don vi thu suc chua vi tri", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    a = call("POST", "/items", {"code": "A", "name": "Hang A", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"})["id"]
    bb = call("POST", "/items", {"code": "B", "name": "Hang B", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"})["id"]
    k1 = int(sql(f"select id from warehouses where company_id = {cid} and code = 'KHO1'"))

    # 1) Danh mục: sức chứa, chặn khi vượt.
    def mk(code, cap=None, block=False, expect=200):
        return call("POST", "/warehouse-bins", {"warehouse_id": k1, "code": code, "name": f"Ke {code}", "note": None, "is_active": True,
                                                "capacity": cap, "capacity_block": block}, expect=expect)
    a1 = mk("A1", 10, True)["id"]
    a2 = mk("A2", 5, False)["id"]
    a3 = mk("A3")["id"]
    c, m = err("POST", "/warehouse-bins", {"warehouse_id": k1, "code": "X", "name": None, "note": None, "is_active": True, "capacity": -1, "capacity_block": False})
    check(c == 400 and "Sức chứa" in m, "sức chứa âm bị chặn")
    mk("A4", None, True)
    check(bins()["A4"]["capacity_block"] is False, "chặn khi vượt cần sức chứa (bỏ chặn)")

    # 2) Nhập vào A1 đến 9 / 10; thêm 2 → chặn.
    nk("2026-02-01", a, 6, a1)
    nk("2026-02-01", bb, 3, a1)
    x = bins()["A1"]
    check(float(x["free"]) == 1 and float(x["fill_pct"]) == 90, f"A1 còn trống {x['free']}, đầy {x['fill_pct']}%")
    c, m = err("POST", "/trade-vouchers", voucher("NK", "2026-02-02", [(bb, None, None, 2, 100000, a1, None)], header=None))
    check(c == 400 and "A1" in m and "vượt sức chứa" in m and "11" in m, "nhập vượt sức chứa A1 bị chặn")
    # Nhập vào ngày trước: ngày 02/01 chứa 2, nhưng các ngày sau cộng dồn 11 → vẫn chặn.
    c, m = err("POST", "/trade-vouchers", voucher("NK", "2026-01-15", [(bb, None, None, 2, 100000, a1, None)], header=None))
    check(c == 400 and "vượt sức chứa" in m, "nhập lùi ngày làm các ngày sau vượt sức chứa bị chặn")

    # 3) A2 không bật chặn: nhập 8 / 5 được, còn trống âm.
    nk("2026-02-03", a, 8, a2)
    check(float(bins()["A2"]["free"]) == -3, "A2 không chặn: còn trống -3")

    # 4) Điều chuyển: A2 → A1 3 cái (A1 12) bị chặn; A1 → A2 2 cái được.
    c, m = err("POST", "/bin-moves", {"move_no": None, "move_date": "2026-02-04", "warehouse_id": k1, "description": None,
                                      "lines": [{"item_id": a, "from_bin_id": a2, "to_bin_id": a1, "quantity": 3, "note": None}]})
    check(c == 400 and "vượt sức chứa" in m, "điều chuyển vào A1 vượt sức chứa bị chặn")
    move("2026-02-04", k1, [(a, a1, a2, 2)])

    # 5) Giảm sức chứa A1 xuống 5 (đang chứa 7): lấy bớt ra vẫn được, nhập thêm bị chặn.
    x = bins()["A1"]
    call("PUT", f"/warehouse-bins/{a1}", {"warehouse_id": k1, "code": "A1", "name": x["name"], "note": None, "is_active": True, "capacity": 5, "capacity_block": True})
    trade("XK", "2026-02-05", [(a, None, None, 1, None, a1, None)], header="621")
    c, m = err("POST", "/trade-vouchers", voucher("NK", "2026-02-06", [(a, None, None, 1, 100000, a1, None)], header=None))
    check(c == 400 and "vượt sức chứa" in m, "vị trí đang quá đầy: nhập thêm bị chặn")
    nk("2026-02-06", a, 1, a3)

    # 6) Kiểm kê theo vị trí: thực tế A1 thừa 3 → không chặn sức chứa.
    r = call("POST", "/stocktakes", {"date": "2026-02-10", "warehouse_id": k1, "description": "Kiem ke", "members": None, "by_bin": True})
    sid = r["id"]
    d = call("GET", f"/stocktakes/{sid}")
    lines = [{"item_id": l["item_id"], "bin_id": l["bin_id"], "actual_qty": float(l["system_qty"]) + (3 if l["bin_code"] == "A1" and l["item_code"] == "A" else 0)}
             for l in d["lines"]]
    call("PUT", f"/stocktakes/{sid}", {"description": None, "members": None, "lines": lines})
    r = call("POST", f"/stocktakes/{sid}/finish", {})
    check(r["surplus_lines"] == 1, f"kiểm kê thừa ở A1 được xử lý dù vượt sức chứa ({r})")
    x = bins()["A1"]
    check(float(x["quantity"]) == 9 and float(x["free"]) == -4, f"A1 chứa {x['quantity']}, còn trống {x['free']}")

    # 7) Nhập Excel danh mục: cột sức chứa / chặn khi vượt.
    BH = ["Mã kho", "Mã vị trí", "Sức chứa", "Chặn khi vượt sức chứa"]
    r = imp("warehouse-bins", BH, [["KHO1", "A3", 50, "x"], ["KHO1", "A5", None, "x"], ["KHO1", "A6", 0, None]])
    errs = [y["message"] for y in r["rows"] if y["action"] == "error"]
    check(not r["applied"] and len(errs) == 2 and "cần có Sức chứa" in errs[0] and "lớn hơn 0" in errs[1], f"lỗi nhập sức chứa {errs}")
    r = imp("warehouse-bins", BH, [["KHO1", "A3", 50, "x"], ["KHO1", "A5", 20, None]])
    x = bins()
    check(r["applied"] and float(x["A3"]["capacity"]) == 50 and x["A3"]["capacity_block"] and float(x["A5"]["capacity"]) == 20 and not x["A5"]["capacity_block"],
          "nhập Excel sức chứa")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from stocktakes where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from bin_moves where company_id = {cid}; "
                  f"delete from warehouse_bins where company_id = {cid}; delete from items where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
