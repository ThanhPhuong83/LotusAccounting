import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state058.json")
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



def imp(kind, content, apply=True):
    return call("POST", f"/import/{kind}?apply={'true' if apply else 'false'}&replace=false", files=(f"{kind}.xlsx", content))


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def bal(cid, acc):
    return sql(f"select coalesce(sum(debit - credit), 0)::bigint from ledger_entries where company_id = {cid} and account = '{acc}'")


def stock(cid, code):
    return sql(f"select coalesce(sum(s.qty_in - s.qty_out), 0)::numeric(18,0)||'/'||coalesce(sum(s.value_in - s.value_out), 0)::bigint from stock_entries s join items i on i.id = s.item_id where s.company_id = {cid} and i.code = '{code}'")


if step == "run":
    cid = call("POST", "/companies", {"code": "T058", "name": "Don vi thu lap rap", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("warehouses", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho thanh pham"], ["K2", "Kho linh kien"]]))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Giá mua"], [
        ["LK1", "CPU", "Cái", "Hàng hoá", 3_000_000], ["LK2", "RAM", "Thanh", "Hàng hoá", 1_000_000], ["LK3", "Vo case", "Cái", "Hàng hoá", 500_000],
        ["MT01", "May tinh de ban", "Bộ", "Hàng hoá", ""], ["DV1", "Cong lap rap", "Lần", "Dịch vụ", ""]]))
    imp("item-openings", xlsx(["Mã hàng", "Mã kho", "Số lượng", "Giá trị"], [["LK1", "K2", 10, 30_000_000], ["LK2", "K2", 20, 20_000_000], ["LK3", "K2", 10, 5_000_000]]))
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1561", 55_000_000, ""], ["4111", "", 55_000_000]]))
    I = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from items where company_id = {cid}").splitlines())}
    W = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from warehouses where company_id = {cid}").splitlines())}
    call("PUT", f"/boms/{I['MT01']}", {"lines": [{"material_id": I["LK1"], "quantity": 1, "loss_rate": 0, "note": None},
                                                 {"material_id": I["LK2"], "quantity": 2, "loss_rate": 0, "note": None},
                                                 {"material_id": I["LK3"], "quantity": 1, "loss_rate": 0, "note": None}]})
    b = call("GET", f"/assembly-orders/bom/{I['MT01']}?quantity=2")
    check([(x["item_id"], x["quantity"]) for x in b] == [(I["LK1"], 2), (I["LK2"], 4), (I["LK3"], 2)], "định mức × 2: CPU 2, RAM 4, vỏ 2")

    call("POST", "/assembly-orders", {"kind": "assemble", "order_date": "2026-03-10", "product_id": I["DV1"], "quantity": 1, "warehouse_id": W["K1"], "description": None, "lines": None}, expect=400)
    call("POST", "/assembly-orders", {"kind": "assemble", "order_date": "2026-03-10", "product_id": I["LK1"], "quantity": 1, "warehouse_id": W["K1"], "description": None, "lines": None}, expect=400)
    call("POST", "/assembly-orders", {"kind": "assemble", "order_date": "2026-03-10", "product_id": I["MT01"], "quantity": 1, "warehouse_id": W["K1"], "description": None,
                                      "lines": [{"item_id": I["MT01"], "quantity": 1, "warehouse_id": None}]}, expect=400)
    r = call("POST", "/assembly-orders", {"kind": "assemble", "order_date": "2026-03-10", "product_id": I["MT01"], "quantity": 2, "warehouse_id": W["K1"],
                                          "description": "Lap 2 may", "lines": None})
    lr = r["id"]; st["lr"] = lr; save()
    check(r["order_no"] == "LR26030001", "số lệnh LR26030001")
    d = call("GET", f"/assembly-orders/{lr}")
    check(len(d["lines"]) == 3 and all(l["warehouse_id"] == W["K1"] for l in d["lines"]), "lệnh lấy 3 linh kiện theo định mức, kho mặc định K1")
    call("POST", f"/assembly-orders/{lr}/execute", {"date": None, "post": True}, expect=400)  # K1 không có linh kiện → tồn âm
    call("PUT", f"/assembly-orders/{lr}", {"kind": "assemble", "order_date": "2026-03-10", "product_id": I["MT01"], "quantity": 2, "warehouse_id": W["K1"], "description": "Lap 2 may",
                                           "lines": [{"item_id": I["LK1"], "quantity": 2, "warehouse_id": W["K2"]}, {"item_id": I["LK2"], "quantity": 4, "warehouse_id": W["K2"]},
                                                     {"item_id": I["LK3"], "quantity": 2, "warehouse_id": W["K2"]}]})
    x = call("POST", f"/assembly-orders/{lr}/execute", {"date": None, "post": True})
    check(x["value"] == 11_000_000 and x["warning"] is None, "lắp ráp: giá trị linh kiện 6 + 4 + 1 = 11 tr")
    check((bal(cid, "154"), bal(cid, "1561"), stock(cid, "MT01"), stock(cid, "LK2")) == ("0", "0", "2/11000000", "-4/-4000000"),
          "phát sinh: 154 về 0, 1561 không đổi, MT01 nhập 2 bộ 11 tr, RAM xuất 4")
    check(sql(f"select string_agg(l.debit_account||'/'||l.credit_account, ',' order by l.id) from voucher_lines l where l.voucher_id = {x['out_voucher_id']}") == "154/1561",
          "phiếu xuất: Nợ 154 / Có 1561")
    call("PUT", f"/assembly-orders/{lr}", {"kind": "assemble", "order_date": "2026-03-10", "product_id": I["MT01"], "quantity": 3, "warehouse_id": W["K1"], "description": None, "lines": None}, expect=400)
    call("DELETE", f"/trade-vouchers/{x['in_voucher_id']}", expect=400)
    call("POST", f"/trade-vouchers/{x['out_voucher_id']}/unpost", expect=400)
    L = call("GET", "/assembly-orders")
    check(L[0]["status"] == "done" and L[0]["value"] == 11_000_000 and L[0]["out_voucher_no"].startswith("XK") and L[0]["in_voucher_no"].startswith("NK"), "danh sách: đã thực hiện, XK + NK")

    r = call("POST", "/assembly-orders", {"kind": "disassemble", "order_date": "2026-03-15", "product_id": I["MT01"], "quantity": 1, "warehouse_id": W["K1"],
                                          "description": None, "lines": [{"item_id": I["LK1"], "quantity": 1, "warehouse_id": W["K2"]},
                                                                         {"item_id": I["LK2"], "quantity": 2, "warehouse_id": W["K2"]},
                                                                         {"item_id": I["LK3"], "quantity": 1, "warehouse_id": W["K2"]}]})
    td = r["id"]; st["td"] = td; save()
    check(r["order_no"] == "TD26030001", "số lệnh TD26030001")
    y = call("POST", f"/assembly-orders/{td}/execute", {"date": None, "post": True})
    check(y["value"] == 5_500_000, "tháo dỡ 1 máy: giá trị 5,5 tr")
    check(sql(f"select string_agg(amount::bigint::text, ',' order by line_no) from trade_lines where voucher_id = {y['in_voucher_id']}") == "3000000,2000000,500000",
          "linh kiện nhập lại theo giá mua: 3 tr / 2 tr / 0,5 tr")
    check((bal(cid, "154"), stock(cid, "MT01")) == ("0", "1/5500000"), "154 về 0, còn 1 máy")
    call("POST", f"/assembly-orders/{lr}/undo", {}, expect=400)  # MT01 đã tháo 1 → bỏ phiếu nhập 2 máy làm tồn âm

    # Nhập thêm CPU giá cao trong tháng → tính giá xuất kho bình quân tháng: giá linh kiện đổi → phiếu nhập máy tự cập nhật, 154 vẫn 0.
    call("POST", "/trade-vouchers", {"voucher_type": "NK", "voucher_no": None, "voucher_date": "2026-03-20", "posting_date": "2026-03-20", "partner_id": None,
                                     "partner_name": None, "partner_address": None, "contact_person": None, "description": "Nhap CPU", "header_account": "3388",
                                     "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": True,
                                     "lines": [{"item_id": I["LK1"], "warehouse_id": W["K2"], "to_warehouse_id": None, "description": None, "quantity": 10, "unit_price": 4_000_000,
                                                "discount_rate": None, "discount_amount": None, "vat_rate": None, "account": None, "job_id": None, "order_line_id": None}]})
    call("POST", "/inventory/recalc-cost", {"from": "2026-03-01", "to": "2026-03-31"})
    lr_in = sql(f"select in_voucher_id from assembly_orders where id = {lr}")
    # CPU bình quân tháng: (30 + 40 + 3 nhập lại tháo dỡ) / (10 + 10 + 1) ... phụ thuộc vòng; kiểm bất biến: 154 = 0 và NK máy = XK linh kiện
    out_cost = sql(f"select sum(cost_amount)::bigint from trade_lines where voucher_id = {x['out_voucher_id']}")
    in_amt = sql(f"select sum(amount)::bigint from trade_lines where voucher_id = {lr_in}")
    check(out_cost == in_amt and int(out_cost) > 11_000_000, f"sau tính giá: giá trị máy nhập = linh kiện xuất ({int(out_cost):,})")
    td_out = sql(f"select sum(cost_amount)::bigint from trade_lines where voucher_id = {y['out_voucher_id']}")
    td_in = sql(f"select sum(amount)::bigint from trade_lines where voucher_id = {y['in_voucher_id']}")
    check(td_out == td_in, f"tháo dỡ: linh kiện nhập = máy xuất ({int(td_out):,})")
    check(bal(cid, "154") == "0", "154 vẫn về 0 sau tính giá")

    call("POST", f"/assembly-orders/{td}/undo", {})
    check(sql(f"select status||' '||coalesce(out_voucher_id::text, '-') from assembly_orders where id = {td}") == "draft -" and
          sql(f"select count(*) from vouchers where id in ({y['out_voucher_id']}, {y['in_voucher_id']})") == "0", "huỷ thực hiện tháo dỡ: xoá 2 phiếu, lệnh về chưa thực hiện")
    call("DELETE", f"/assembly-orders/{lr}")
    check(sql(f"select count(*) from vouchers where company_id = {cid} and voucher_type in ('XK', 'NK')") == "1" and stock(cid, "MT01") == "0/0",
          "xoá lệnh lắp ráp đã thực hiện: xoá luôn 2 phiếu (còn phiếu nhập CPU)")
    check(bal(cid, "154") == "0", "154 = 0")

elif step == "shot":
    cid = st["cid"]; H["X-Company-Id"] = str(cid)
    I = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from items where company_id = {cid}").splitlines())}
    W = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from warehouses where company_id = {cid}").splitlines())}
    r = call("POST", "/assembly-orders", {"kind": "assemble", "order_date": "2026-03-22", "product_id": I["MT01"], "quantity": 3, "warehouse_id": W["K1"],
                                          "description": "Lap 3 may cho don hang so 15", "lines": [{"item_id": I["LK1"], "quantity": 3, "warehouse_id": W["K2"]},
                                          {"item_id": I["LK2"], "quantity": 6, "warehouse_id": W["K2"]}, {"item_id": I["LK3"], "quantity": 3, "warehouse_id": W["K2"]}]})
    call("POST", f"/assembly-orders/{r['id']}/execute", {"date": None, "post": True})

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from assembly_orders where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from item_boms where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from items"), sql("select count(*) from assembly_orders"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
