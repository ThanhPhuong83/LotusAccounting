import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state031.json")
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


def imp(kind, content, apply, replace=False):
    return call("POST", f"/import/{kind}?apply={'true' if apply else 'false'}&replace={'true' if replace else 'false'}", files=(f"{kind}.xlsx", content))



def raw_get(path):
    req = urllib.request.Request(B + path, headers=H)
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.read()
    except urllib.error.HTTPError as e:
        return e.code, e.read()


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]

def ln(item, qty, wh, price=None, ol=None):
    return {"item_id": item, "warehouse_id": wh, "to_warehouse_id": None, "description": None, "quantity": qty, "unit_price": price,
            "discount_rate": None, "discount_amount": None, "vat_rate": 10, "account": None, "job_id": None, "order_line_id": ol,
            "source_line_id": None, "source_opening_id": None}


def hd(date, partner, lines, sp=None, order=None, t="HD"):
    return {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": "Chung tu", "header_account": "131" if t == "HD" else "331",
            "invoice_series": None, "invoice_no": None, "invoice_date": date, "due_date": None, "order_id": order, "attachments_count": 0,
            "post": True, "lines": lines, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None, "salesperson_id": sp}


def order(kind, date, partner, lines, sp=None, valid=None, src=None, delivery=None):
    return {"kind": kind, "order_no": None, "order_date": date, "delivery_date": delivery, "partner_id": partner, "description": None, "status": "open",
            "lines": [{"item_id": i, "description": None, "quantity": q, "unit_price": p, "discount_rate": None, "discount_amount": None, "vat_rate": 10} for i, q, p in lines],
            "currency": "VND", "exchange_rate": 1, "valid_until": valid, "salesperson_id": sp, "source_order_id": src}


def stockdoc(t, date, lines, header):
    return {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": "Xuat", "header_account": header,
            "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0,
            "post": True, "lines": lines, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None}


if step == "run":
    cid = call("POST", "/companies", {"code": "T031", "name": "Don vi thu Kho", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("warehouses", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho chính"], ["K2", "Kho phụ"]]), True)
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Tính giá xuất", "Giá mua"],
                      [["A1", "Hang A", "Cái", "Hàng hoá", "", ""], ["B1", "Hang B", "Cái", "Hàng hoá", "", ""], ["F1", "Hang F", "Cái", "Hàng hoá", "Nhập trước xuất trước", 50_000],
                       ["D1", "Hang D", "Cái", "Hàng hoá", "Đích danh", ""], ["S1", "Dich vu", "Lần", "Dịch vụ", "", ""]]), True)
    it = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from items where company_id = {cid}").splitlines())}
    wh = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from warehouses where company_id = {cid}").splitlines())}
    imp("item-openings", xlsx(["Mã hàng", "Mã kho", "Số lượng", "Giá trị", "Số lô", "Ngày nhập lô"],
                              [["A1", "K1", 10, 1_000_000, "", ""], ["B1", "K1", 20, 400_000, "", ""], ["A1", "K2", 5, 500_000, "", ""], ["D1", "K1", 2, 600_000, "L1", "01/12/2025"]]), True)
    call("POST", "/trade-vouchers", stockdoc("XK", "2026-06-01", [ln(it["A1"], 3, wh["K1"])], "621"))
    call("POST", "/trade-vouchers", stockdoc("XK", "2026-12-01", [ln(it["B1"], 1, wh["K1"])], "621"))

    sbw = {(r["item_code"], r["warehouse_code"]): r["quantity"] for r in call("GET", "/reports/stock-by-warehouse?date=2026-12-08")}
    print("   tồn theo kho:", sbw)
    check(sbw == {("A1", "K1"): 7, ("A1", "K2"): 5, ("B1", "K1"): 19, ("D1", "K1"): 2}, "tồn theo kho đúng")
    sm = {r["item_code"]: (r["idle_days"], r["quantity"]) for r in call("GET", "/reports/slow-moving?date=2026-12-08&days=90")}
    print("   chậm luân chuyển:", sm)
    check(set(sm) == {"A1", "D1"} and sm["A1"] == (190, 12) and sm["D1"][0] == 341, "chậm luân chuyển: A1 190 ngày, D1 từ ngày bắt đầu; B1 mới xuất không vào")

    # ---- Kiểm kê
    k = call("POST", "/stocktakes", {"date": "2026-12-08", "warehouse_id": wh["K1"], "description": "Kiem ke cuoi nam", "members": "Thu kho, Ke toan"})
    check(k["stocktake_no"].startswith("KK") and k["lines"] == 3, "biên bản KK: 3 mặt hàng tồn ở K1 (không dịch vụ, không K2)")
    kid = k["id"]
    d = call("GET", f"/stocktakes/{kid}")
    sysq = {l["item_code"]: (l["system_qty"], l["unit_cost"]) for l in d["lines"]}
    check(sysq == {"A1": (7, 100_000), "B1": (19, 20_000), "D1": (2, 300_000)}, "tồn sổ sách + đơn giá vốn tại ngày kiểm kê")
    call("POST", f"/stocktakes/{kid}/finish", {}, expect=400)
    call("PUT", f"/stocktakes/{kid}", {"description": "Kiem ke cuoi nam", "members": "Thu kho", "lines": [{"item_id": it["S1"], "actual_qty": 1}]}, expect=400)
    call("PUT", f"/stocktakes/{kid}", {"description": "Kiem ke cuoi nam", "members": "Thu kho", "lines": [{"item_id": it["A1"], "actual_qty": -1}]}, expect=400)
    call("PUT", f"/stocktakes/{kid}", {"description": "Kiem ke cuoi nam", "members": "Thu kho, Ke toan", "lines": [
        {"item_id": it["A1"], "actual_qty": 8}, {"item_id": it["B1"], "actual_qty": 17, "note": "Vo 2"}, {"item_id": it["D1"], "actual_qty": 2},
        {"item_id": it["F1"], "actual_qty": 3, "note": "Chua nhap so"}]})
    lst = [x for x in call("GET", "/stocktakes?from=2026-01-01&to=2026-12-31") if x["id"] == kid][0]
    print("   danh sách:", lst["lines"], lst["counted"], lst["diff_lines"], lst["surplus_value"], lst["shortage_value"])
    check((lst["lines"], lst["counted"], lst["diff_lines"], lst["shortage_value"]) == (4, 4, 3, 40_000) and lst["surplus_value"] == 250_000,
          "danh sách: 4 dòng, 3 chênh lệch, thừa 250 nghìn (F1 theo giá mua), thiếu 40 nghìn")
    r = call("POST", f"/stocktakes/{kid}/finish", {})
    print("   xử lý:", r)
    check(r["surplus_lines"] == 2 and r["shortage_lines"] == 1 and r["surplus_voucher_no"].startswith("NK") and r["shortage_voucher_no"].startswith("XK"), "lập NK thừa 2 dòng + XK thiếu 1 dòng")
    nk = int(sql(f"select surplus_voucher_id from stocktakes where id = {kid}"))
    xk = int(sql(f"select shortage_voucher_id from stocktakes where id = {kid}"))
    check(sql(f"select status from vouchers where id in ({nk},{xk}) group by status") == "posted", "hai phiếu đã ghi sổ")
    nkl = sql(f"select string_agg(debit_account||'/'||credit_account||' '||amount_vnd::bigint, ',' order by amount_vnd) from voucher_lines where voucher_id = {nk}")
    xkl = sql(f"select string_agg(debit_account||'/'||credit_account||' '||amount_vnd::bigint, ',') from voucher_lines where voucher_id = {xk}")
    print("   bút toán:", nkl, "|", xkl)
    check(nkl == "1561/3381 250000" and xkl == "1381/1561 40000", "NK Nợ 1561 / Có 3381 250k (A1 100k + F1 3×50k), XK Nợ 1381 / Có 1561 40k")
    sbw = {(r["item_code"], r["warehouse_code"]): r["quantity"] for r in call("GET", "/reports/stock-by-warehouse?date=2026-12-08") if r["warehouse_code"] == "K1"}
    check(sbw == {("A1", "K1"): 8, ("B1", "K1"): 17, ("D1", "K1"): 2, ("F1", "K1"): 3}, "tồn sau kiểm kê = thực tế")
    call("POST", f"/stocktakes/{kid}/finish", {}, expect=400)
    call("PUT", f"/stocktakes/{kid}", {"description": None, "members": None, "lines": []}, expect=400)
    call("DELETE", f"/stocktakes/{kid}", expect=400)

    # ---- Phiếu do biên bản lập không xoá / bỏ ghi sổ lẻ; Huỷ xử lý trả lại trạng thái trước, xử lý lại được.
    for v in (nk, xk):
        call("DELETE", f"/trade-vouchers/{v}", expect=409)
        call("POST", f"/trade-vouchers/{v}/unpost", None, expect=409)
    call("PUT", "/periods/2026/12", {"locked": True})
    call("POST", f"/stocktakes/{kid}/undo", {}, expect=(400, 409))
    call("PUT", "/periods/2026/12", {"locked": False})
    check(sql(f"select count(*) from vouchers where id in ({nk},{xk})") == "2", "kỳ khoá: không huỷ xử lý, phiếu còn nguyên")
    call("POST", f"/stocktakes/{kid}/undo", {})
    check(sql(f"select count(*) from vouchers where id in ({nk},{xk})") == "0" and sql(f"select status from stocktakes where id = {kid}") == "draft", "huỷ xử lý: xoá cả hai phiếu, biên bản về đang kiểm")
    sbw = {(r["item_code"], r["warehouse_code"]): r["quantity"] for r in call("GET", "/reports/stock-by-warehouse?date=2026-12-08") if r["warehouse_code"] == "K1"}
    check(sbw == {("A1", "K1"): 7, ("B1", "K1"): 19, ("D1", "K1"): 2}, "huỷ xử lý: tồn về như trước kiểm kê")
    call("POST", f"/stocktakes/{kid}/undo", {}, expect=400)
    r = call("POST", f"/stocktakes/{kid}/finish", {})
    sbw = {(r["item_code"], r["warehouse_code"]): r["quantity"] for r in call("GET", "/reports/stock-by-warehouse?date=2026-12-08") if r["warehouse_code"] == "K1"}
    check(r["surplus_lines"] == 2 and r["shortage_lines"] == 1 and sbw == {("A1", "K1"): 8, ("B1", "K1"): 17, ("D1", "K1"): 2, ("F1", "K1"): 3}, "xử lý lại được, tồn = thực tế")

    # ---- Hàng theo serial / hạn dùng thừa: biên bản không ghi được serial, hạn dùng → báo lập phiếu tay.
    for code, flag in (("SE1", "track_serial"), ("HD1", "track_expiry")):
        sql(f"insert into items(company_id, code, name, unit, item_type, {flag}) values ({cid}, '{code}', 'Hang {code}', 'Cai', 'goods', true)")
        iid = int(sql(f"select id from items where company_id = {cid} and code = '{code}'"))
        kx = call("POST", "/stocktakes", {"date": "2026-12-08", "warehouse_id": wh["K1"]})["id"]
        rows = [{"item_id": l["item_id"], "actual_qty": l["system_qty"]} for l in call("GET", f"/stocktakes/{kx}")["lines"]]
        call("PUT", f"/stocktakes/{kx}", {"description": None, "members": None, "lines": rows + [{"item_id": iid, "actual_qty": 2}]})
        e = call("POST", f"/stocktakes/{kx}/finish", {}, expect=400)
        check(code in e["message"] and "bằng tay" in e["message"], f"{code}: {e['message']}")
        call("DELETE", f"/stocktakes/{kx}")

    k2 = call("POST", "/stocktakes", {"date": "2026-12-08", "warehouse_id": wh["K1"]})["id"]
    call("PUT", f"/stocktakes/{k2}", {"description": None, "members": None, "lines": [
        {"item_id": it["A1"], "actual_qty": 8}, {"item_id": it["B1"], "actual_qty": 17}, {"item_id": it["D1"], "actual_qty": 1}, {"item_id": it["F1"], "actual_qty": 3}]})
    call("POST", f"/stocktakes/{k2}/finish", {}, expect=400)
    check(sql(f"select status from stocktakes where id = {k2}") == "draft", "hàng đích danh thiếu: chặn, biên bản vẫn nháp")
    call("DELETE", f"/stocktakes/{k2}")
    st["kid"] = kid; save()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from stocktakes where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from orders"), sql("select count(*) from items"), sql("select count(*) from stocktakes"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
