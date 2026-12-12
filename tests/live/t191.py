# Thử live (148): vị trí trong kho — danh mục vị trí theo kho, vị trí trên phiếu nhập / xuất / chuyển kho (vị trí phải thuộc kho, kho bắt buộc ghi vị trí),
# tồn từng vị trí không âm, phiếu điều chuyển vị trí (xếp hàng tồn đầu kỳ, đổi kệ; sửa / xoá kiểm lại), tồn theo vị trí, sổ chi tiết vị trí.
# Chạy: python -I tests/live/t191.py run | ui | clean.
import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state191.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200):
    data, headers = None, dict(H)
    if body is not None:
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


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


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


if step in ("run", "ui"):
    cid = call("POST", "/companies", {"code": "T191", "name": "Don vi thu vi tri kho", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    ncc = call("POST", "/partners", {"code": "NCC01", "name": "NCC mot", "is_supplier": True, "is_active": True})["id"]
    kh = call("POST", "/partners", {"code": "KH01", "name": "Khach mot", "is_customer": True, "is_active": True})["id"]

    def item(code, typ="goods"):
        return call("POST", "/items", {"code": code, "name": f"Hang {code}", "unit": "Cái", "item_type": typ, "vat_rate": 10, "is_active": True,
                                       "cost_method": "average"})["id"]
    a, bb, dv = item("A"), item("B"), item("DV", "service")
    whs = {w["code"]: w for w in call("GET", "/warehouses")}
    k1 = whs["KHO1"]["id"]
    k2 = call("POST", "/warehouses", {"code": "KHO2", "name": "Kho hai", "is_active": True})["id"]
    st.update(items={"A": a, "B": bb}, k1=k1, k2=k2); save()
    sql(f"insert into item_openings(company_id, item_id, warehouse_id, quantity, value) values ({cid}, {a}, {k1}, 5, 500000)")

    # 1) Danh mục vị trí: mã viết hoa, trùng mã trong kho, kho đơn vị khác.
    def binp(wh, code, expect=200):
        return call("POST", "/warehouse-bins", {"warehouse_id": wh, "code": code, "name": f"Ke {code}", "note": None, "is_active": True}, expect=expect)
    a1 = binp(k1, "a1")["id"]
    a2 = binp(k1, "A2")["id"]
    b1 = binp(k2, "B1")["id"]
    binp(k1, "A1", expect=409)
    binp(k2, "A1")   # cùng mã ở kho khác được
    other = int(sql(f"select id from warehouses where company_id <> {cid} order by id limit 1"))
    binp(other, "Z1", expect=400)
    bins = {(x["warehouse_code"], x["code"]): x for x in call("GET", "/warehouse-bins")}
    check(("KHO1", "A1") in bins and ("KHO2", "A1") in bins, "mã vị trí viết hoa, trùng mã ở kho khác được")
    call("DELETE", f"/warehouse-bins/{bins[('KHO2', 'A1')]['id']}")
    st["bins"] = {"A1": a1, "A2": a2, "B1": b1}; save()

    # 2) Vị trí trên chứng từ: phải thuộc kho của dòng, dòng dịch vụ không ghi vị trí.
    c, m = err("POST", "/trade-vouchers", voucher("MH", "2026-12-01", [(a, k1, None, 1, 1, b1, None)], ncc))
    check(c == 400 and "B1 không thuộc kho KHO1" in m, "vị trí không thuộc kho của dòng bị chặn")
    b = voucher("MH", "2026-12-01", [(dv, k1, None, 1, 1, a1, None)], ncc)
    b["lines"][0]["account"] = "6422"
    c, m = err("POST", "/trade-vouchers", b)
    check(c == 400 and "không ghi vị trí" in m, "dòng dịch vụ không ghi vị trí")
    mh = trade("MH", "2026-12-01", [(a, k1, None, 10, 100_000, a1, None), (bb, k1, None, 4, 200_000, a2, None)], partner=ncc)
    st["mh"] = mh; save()
    d = call("GET", f"/trade-vouchers/{mh}")
    check([l["bin_code"] for l in d["lines"]] == ["A1", "A2"], "chi tiết chứng từ trả mã vị trí")
    check(sql(f"select string_agg(b.code, ',' order by s.id) from stock_entries s join warehouse_bins b on b.id = s.bin_id where s.voucher_id = {mh}") == "A1,A2",
          "bút toán kho mang vị trí")

    # 3) Kho bắt buộc ghi vị trí; tồn từng vị trí không âm dù tồn kho đủ.
    w = whs["KHO1"]
    call("PUT", f"/warehouses/{k1}", {"code": "KHO1", "name": w["name"], "address": None, "keeper": None, "inventory_account": None, "partner_id": None,
                                      "require_bin": True, "is_active": True})
    check(next(x for x in call("GET", "/warehouses") if x["id"] == k1)["require_bin"] is True, "kho lưu bắt buộc ghi vị trí")
    c, m = err("POST", "/trade-vouchers", voucher("XK", "2026-12-05", [(a, k1, None, 1, None, None, None)], header="632"))
    check(c == 400 and "bắt buộc ghi vị trí" in m, "kho bắt buộc: dòng không vị trí bị chặn")
    trade("XK", "2026-12-05", [(a, k1, None, 3, None, a1, None)], header="632")
    c, m = err("POST", "/trade-vouchers", voucher("HD", "2026-12-06", [(a, k1, None, 8, 150_000, a1, None)], kh))
    check(c == 400 and "Vị trí A1 (kho KHO1) không đủ hàng A" in m and "-1" in m, "xuất quá tồn vị trí bị chặn (kho còn đủ)")

    # 4) Phiếu điều chuyển vị trí: xếp tồn đầu kỳ (chưa xếp) vào A2, đổi kệ A1 → A2.
    mv1 = move("2026-12-07", k1, [(a, None, a2, 3), (a, a1, a2, 2)])
    st["moves"] = [mv1["id"]]; save()
    check(mv1["move_no"].startswith("VT"), f"số phiếu tự cấp {mv1['move_no']}")
    c, m = err("POST", "/bin-moves", {"move_date": "2026-12-07", "warehouse_id": k1, "lines": [{"item_id": a, "from_bin_id": None, "to_bin_id": a1, "quantity": 10}]})
    check(c == 400 and "chưa xếp vị trí" in m, "lấy quá hàng chưa xếp vị trí bị chặn")
    c, m = err("POST", "/bin-moves", {"move_date": "2026-12-07", "warehouse_id": k1, "lines": [{"item_id": a, "from_bin_id": a1, "to_bin_id": b1, "quantity": 1}]})
    check(c == 400 and "thuộc kho" in m, "vị trí kho khác bị chặn")
    c, m = err("POST", "/bin-moves", {"move_date": "2026-12-07", "warehouse_id": k1, "lines": [{"item_id": dv, "from_bin_id": a1, "to_bin_id": a2, "quantity": 1}]})
    check(c == 400 and "hàng tồn kho" in m, "mặt hàng dịch vụ bị chặn")
    c, m = err("POST", "/bin-moves", {"move_date": "2026-12-04", "warehouse_id": k1, "lines": [{"item_id": a, "from_bin_id": a1, "to_bin_id": a2, "quantity": 8}]})
    check(c == 400 and "A1" in m, "điều chuyển làm vị trí âm ở ngày sau bị chặn")

    # 5) Chuyển kho: vị trí kho đi + vị trí kho đến.
    c, m = err("POST", "/trade-vouchers", voucher("CK", "2026-12-08", [(a, k1, k2, 4, None, a2, a1)]))
    check(c == 400 and "A1 không thuộc kho KHO2" in m, "vị trí đến phải thuộc kho đến")
    ck = trade("CK", "2026-12-08", [(a, k1, k2, 4, None, a2, b1)])
    st["ck"] = ck; save()

    # 6) Tồn theo vị trí, ô chọn vị trí, sổ chi tiết.
    rows = call("GET", "/reports/bin-stock?date=2026-12-31")
    got = sorted((r["warehouse_code"], r["bin_code"] or "-", r["item_code"], float(r["quantity"])) for r in rows)
    want = sorted([("KHO1", "-", "A", 2.0), ("KHO1", "A1", "A", 5.0), ("KHO1", "A2", "A", 1.0), ("KHO1", "A2", "B", 4.0), ("KHO2", "B1", "A", 4.0)])
    check(got == want, f"tồn theo vị trí {got}")
    early = {(r["bin_code"] or "-"): float(r["quantity"]) for r in call("GET", f"/reports/bin-stock?date=2026-12-06&warehouseId={k1}&itemId={a}")}
    check(early == {"-": 5.0, "A1": 7.0}, f"tồn vị trí tại ngày 06/12 {early}")
    opts = {x["code"]: float(x["quantity"]) for x in call("GET", f"/warehouse-bins/stock?warehouseId={k1}&itemId={a}&date=2026-12-31")}
    check(opts == {"A1": 5.0, "A2": 1.0}, f"ô chọn vị trí kèm tồn {opts}")
    lg = call("GET", f"/reports/bin-ledger?itemId={a}&warehouseId={k1}&binId={a2}&from=2026-12-01&to=2026-12-31")
    check(float(lg["opening"]) == 0 and [float(x["qty_in"]) - float(x["qty_out"]) for x in lg["lines"]] == [3, 2, -4] and float(lg["closing"]) == 1,
          "sổ chi tiết vị trí A2")
    lg = call("GET", f"/reports/bin-ledger?itemId={a}&warehouseId={k1}&unassigned=true&from=2026-12-01&to=2026-12-31")
    check(float(lg["opening"]) == 5 and float(lg["closing"]) == 2, "sổ hàng chưa xếp vị trí: đầu 5, cuối 2")
    cat = {x["code"]: x for x in call("GET", "/warehouse-bins") if x["warehouse_code"] == "KHO1"}
    check(float(cat["A2"]["quantity"]) == 5 and cat["A2"]["items"] == 2, "danh mục vị trí: tồn và số mặt hàng")

    # 7) Sửa / xoá kiểm lại vị trí.
    c, m = err("DELETE", f"/bin-moves/{mv1['id']}", None)
    check(c == 400 and "A2" in m, "xoá phiếu điều chuyển làm vị trí âm bị chặn")
    c, m = err("PUT", f"/bin-moves/{mv1['id']}", {"move_date": "2026-12-09", "warehouse_id": k1,
                                                   "lines": [{"item_id": a, "from_bin_id": None, "to_bin_id": a2, "quantity": 3},
                                                             {"item_id": a, "from_bin_id": a1, "to_bin_id": a2, "quantity": 2}]})
    check(c == 400 and "A2" in m, "dời ngày điều chuyển sau chuyển kho bị chặn")
    move("2026-12-07", k1, [(a, None, a2, 3), (a, a1, a2, 2.5)], mid=mv1["id"])
    check(float(next(x for x in call("GET", f"/warehouse-bins/stock?warehouseId={k1}&itemId={a}") if x["code"] == "A1")["quantity"]) == 4.5,
          "sửa phiếu điều chuyển")
    c, m = err("DELETE", f"/trade-vouchers/{mh}", None)
    check(c == 400, "xoá phiếu nhập làm âm bị chặn")
    c, m = err("PUT", f"/warehouse-bins/{a1}", {"warehouse_id": k2, "code": "A1", "name": None, "note": None, "is_active": True})
    check(c == 400 and "không đổi sang kho khác" in m, "vị trí có chứng từ không đổi kho")
    c, m = err("DELETE", f"/warehouse-bins/{a1}", None)
    check(c in (400, 409), "vị trí có chứng từ không xoá được")
    # Sửa chứng từ chuyển kho sang vị trí khác: bút toán kho đổi theo.
    trade("CK", "2026-12-08", [(a, k1, k2, 4, None, a1, b1)], vid=ck)
    check(sql(f"select string_agg(coalesce(b.code, '-'), ',' order by s.qty_out desc) from stock_entries s left join warehouse_bins b on b.id = s.bin_id "
              f"where s.voucher_id = {ck}") == "A1,B1", "sửa chuyển kho: bút toán theo vị trí mới")
    trade("CK", "2026-12-08", [(a, k1, k2, 4, None, a2, b1)], vid=ck)
    if step == "ui":
        print("cid", cid)
        sys.exit(0)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from bin_moves where company_id = {cid}; delete from item_openings where company_id = {cid}; "
                  f"delete from warehouse_bins where company_id = {cid}; delete from items where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
