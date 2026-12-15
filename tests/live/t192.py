# Thử live (149): kiểm kê theo vị trí — biên bản đếm từng vị trí (tồn sổ sách theo vị trí, giá trị chia theo số lượng), thêm dòng vị trí / mặt hàng mới, xử lý
# chênh lệch: hàng để nhầm vị trí → phiếu điều chuyển vị trí, thừa / thiếu thật → phiếu nhập / xuất ghi đúng vị trí; bản in phiếu có vị trí.
# Chạy: python -I tests/live/t192.py run | ui | clean.
import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state192.json")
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
    cid = call("POST", "/companies", {"code": "T192", "name": "Don vi thu kiem ke vi tri", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    ncc = call("POST", "/partners", {"code": "NCC01", "name": "NCC mot", "is_supplier": True, "is_active": True})["id"]

    def item(code, price=0):
        return call("POST", "/items", {"code": code, "name": f"Hang {code}", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True,
                                       "cost_method": "average", "purchase_price": price})["id"]
    a, bb, cc = item("A"), item("B"), item("C", 50_000)
    k1 = {w["code"]: w for w in call("GET", "/warehouses")}["KHO1"]["id"]
    k2 = call("POST", "/warehouses", {"code": "KHO2", "name": "Kho hai", "is_active": True})["id"]
    sql(f"insert into item_openings(company_id, item_id, warehouse_id, quantity, value) values ({cid}, {a}, {k1}, 5, 500000)")
    bins = {c: call("POST", "/warehouse-bins", {"warehouse_id": k1, "code": c, "name": f"Ke {c}", "note": None, "is_active": True})["id"] for c in ("A1", "A2", "A3")}
    other = call("POST", "/warehouse-bins", {"warehouse_id": k2, "code": "Z1", "name": None, "note": None, "is_active": True})["id"]
    a1, a2, a3 = bins["A1"], bins["A2"], bins["A3"]
    trade("MH", "2026-12-01", [(a, k1, None, 10, 100_000, a1, None), (bb, k1, None, 6, 200_000, a2, None)], partner=ncc)
    move("2026-12-02", k1, [(a, None, a2, 3)])

    # 1) Lập biên bản theo vị trí (kho chưa có vị trí → không được).
    sql(f"delete from warehouse_bins where id = {other}")
    c, m = err("POST", "/stocktakes", {"date": "2026-12-10", "warehouse_id": k2, "by_bin": True})
    check(c == 400 and "chưa khai báo vị trí" in m, "kho chưa có vị trí không kiểm kê theo vị trí")
    r = call("POST", "/stocktakes", {"date": "2026-12-10", "warehouse_id": k1, "description": "Kiem ke theo vi tri", "members": None, "by_bin": True})
    sid = r["id"]
    st["sid"] = sid; save()
    check(r["lines"] == 4 and r["items"] == 2, f"biên bản: {r['lines']} dòng, {r['items']} mặt hàng")
    d = call("GET", f"/stocktakes/{sid}")
    got = [(l["item_code"], l["bin_code"] or "-", float(l["system_qty"]), float(l["system_value"])) for l in d["lines"]]
    check(got == [("A", "-", 2, 200000), ("A", "A1", 10, 1000000), ("A", "A2", 3, 300000), ("B", "A2", 6, 1200000)], f"tồn sổ sách theo vị trí {got}")
    check(d["header"]["by_bin"] is True, "biên bản đánh dấu theo vị trí")

    # 2) Nhập số thực tế; thêm dòng vị trí mới (A ở A3), mặt hàng mới (C ở A1); vị trí kho khác bị chặn.
    def lines(extra=()):
        return [{"item_id": a, "bin_id": None, "actual_qty": 0}, {"item_id": a, "bin_id": a1, "actual_qty": 8}, {"item_id": a, "bin_id": a2, "actual_qty": 3},
                {"item_id": bb, "bin_id": a2, "actual_qty": 5}, *extra]
    call("PUT", f"/stocktakes/{sid}", {"description": None, "members": None, "lines": lines()})
    c, m = err("PUT", f"/stocktakes/{sid}", {"lines": lines([{"item_id": a, "bin_id": 999999, "actual_qty": 1}])})
    check(c == 400 and "không thuộc kho" in m, "vị trí ngoài kho bị chặn")
    call("PUT", f"/stocktakes/{sid}", {"description": None, "members": None,
                                       "lines": lines([{"item_id": a, "bin_id": a3, "actual_qty": 4}, {"item_id": cc, "bin_id": a1, "actual_qty": None}])})
    c, m = err("POST", f"/stocktakes/{sid}/finish", {})
    check(c == 400 and "C (A1)" in m, "chưa đếm: báo mặt hàng kèm vị trí")
    call("PUT", f"/stocktakes/{sid}", {"lines": [{"item_id": cc, "bin_id": a1, "actual_qty": 2}]})
    d = call("GET", f"/stocktakes/{sid}")
    check(len(d["lines"]) == 6, "thêm 2 dòng")

    # 3) Xử lý: A để nhầm (chưa xếp −2, A1 −2, A3 +4) → điều chuyển; B thiếu 1 ở A2 → xuất; C thừa 2 ở A1 → nhập.
    r = call("POST", f"/stocktakes/{sid}/finish", {})
    check(r["move_lines"] == 2 and r["bin_move_no"] and r["surplus_lines"] == 1 and r["shortage_lines"] == 1, f"kết quả xử lý {r}")
    h = call("GET", f"/stocktakes/{sid}")["header"]
    check(h["bin_move_no"] == r["bin_move_no"] and h["status"] == "done", "biên bản giữ số phiếu điều chuyển")
    row = next(x for x in call("GET", "/stocktakes?from=2026-12-01&to=2026-12-31") if x["id"] == sid)
    check(float(row["surplus_value"]) == 100000 and float(row["shortage_value"]) == 200000,
          f"giá trị thừa / thiếu theo chênh lệch ròng ({row['surplus_value']} / {row['shortage_value']})")
    mv = call("GET", f"/bin-moves/{h['bin_move_id']}")
    got = sorted((l["item_code"], l["from_bin_code"] or "-", l["to_bin_code"], float(l["quantity"])) for l in mv["lines"])
    check(got == [("A", "-", "A3", 2.0), ("A", "A1", "A3", 2.0)], f"phiếu điều chuyển {got}")
    check(sql(f"select string_agg(v.voucher_type || ':' || b.code || ':' || (s.qty_in - s.qty_out)::int, ',' order by v.voucher_type) from stock_entries s "
              f"join vouchers v on v.id = s.voucher_id join warehouse_bins b on b.id = s.bin_id where v.id in ({h['surplus_voucher_id']}, {h['shortage_voucher_id']})")
          == "NK:A1:2,XK:A2:-1", "phiếu nhập thừa / xuất thiếu ghi đúng vị trí")
    check(sql(f"select unit_price::int from trade_lines where voucher_id = {h['surplus_voucher_id']}") == "50000", "hàng thừa chưa có tồn: giá mua")
    rows = call("GET", f"/reports/bin-stock?date=2026-12-31&warehouseId={k1}")
    got = sorted((r["item_code"], r["bin_code"] or "-", float(r["quantity"])) for r in rows)
    check(got == [("A", "A1", 8.0), ("A", "A2", 3.0), ("A", "A3", 4.0), ("B", "A2", 5.0), ("C", "A1", 2.0)], f"tồn theo vị trí sau kiểm kê {got}")
    # Phiếu điều chuyển do kiểm kê lập không xoá lẻ; Huỷ xử lý bỏ cả ba phiếu, xử lý lại ra đúng tồn cũ.
    c, m = err("DELETE", f"/bin-moves/{h['bin_move_id']}", None)
    check(c == 409 and "Huỷ xử lý" in m, "không xoá lẻ phiếu điều chuyển của kiểm kê")
    call("POST", f"/stocktakes/{sid}/undo", {})
    check(sql(f"select count(*) from bin_moves where id = {h['bin_move_id']}") == "0", "huỷ xử lý xoá phiếu điều chuyển")
    call("POST", f"/stocktakes/{sid}/finish", {})
    again = sorted((r["item_code"], r["bin_code"] or "-", float(r["quantity"])) for r in call("GET", f"/reports/bin-stock?date=2026-12-31&warehouseId={k1}"))
    check(again == got, "xử lý lại: tồn theo vị trí như cũ")
    h = call("GET", f"/stocktakes/{sid}")["header"]   # phiếu mới sau khi xử lý lại

    # 4) Biên bản không theo vị trí: không nhận dòng có vị trí; xử lý như cũ.
    s2 = call("POST", "/stocktakes", {"date": "2026-12-11", "warehouse_id": k1, "by_bin": False})
    st["sid2"] = s2["id"]; save()
    check(s2["lines"] == 3, "biên bản thường: mỗi mặt hàng một dòng")
    c, m = err("PUT", f"/stocktakes/{s2['id']}", {"lines": [{"item_id": a, "bin_id": a1, "actual_qty": 1}]})
    check(c == 400 and "không kiểm kê theo vị trí" in m, "biên bản thường không nhận vị trí")
    call("DELETE", f"/stocktakes/{s2['id']}")

    # 5) Bản in phiếu xuất có cột vị trí.
    pdf = urllib.request.urlopen(urllib.request.Request(B + f"/trade-vouchers/{h['shortage_voucher_id']}/pdf", headers=H)).read()
    check(pdf[:4] == b"%PDF" and len(pdf) > 1000, "in phiếu xuất có vị trí")
    if step == "ui":
        print("cid", cid)
        sys.exit(0)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from stocktakes where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from bin_moves where company_id = {cid}; "
                  f"delete from item_openings where company_id = {cid}; delete from warehouse_bins where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
