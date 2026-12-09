import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state072.json")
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



def order(kind, date, product, qty, wh, costs, lines=None, desc=None):
    return {"kind": kind, "order_date": date, "product_id": product, "quantity": qty, "warehouse_id": wh, "description": desc, "lines": lines, "costs": costs}


def cost(desc, acc, amount, partner=None):
    return {"description": desc, "account": acc, "partner_id": partner, "amount": amount}


def led(vid):
    return sql(f"select string_agg(account||':'||coalesce(partner_id::text,'-')||':'||(debit-credit)::bigint, ';' order by account, partner_id) from ledger_entries where voucher_id = {vid}")


if step == "run":
    cid = call("POST", "/companies", {"code": "T072", "name": "Don vi thu chi phi lap rap", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("warehouses", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho thanh pham"], ["K2", "Kho linh kien"]]))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Giá mua"], [
        ["LK1", "CPU", "Cái", "Hàng hoá", 3_000_000], ["LK2", "RAM", "Thanh", "Hàng hoá", 1_000_000], ["LK3", "Vo case", "Cái", "Hàng hoá", 500_000],
        ["MT01", "May tinh de ban", "Bộ", "Hàng hoá", ""]]))
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp"], [["NCC01", "Xuong gia cong", "x"]]))
    imp("item-openings", xlsx(["Mã hàng", "Mã kho", "Số lượng", "Giá trị"], [["LK1", "K2", 10, 30_000_000], ["LK2", "K2", 20, 20_000_000], ["LK3", "K2", 10, 5_000_000]]))
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1561", 55_000_000, ""], ["4111", "", 55_000_000]]))
    I = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from items where company_id = {cid}").splitlines())}
    W = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from warehouses where company_id = {cid}").splitlines())}
    ncc = int(sql(f"select id from partners where company_id = {cid} and code = 'NCC01'"))
    call("PUT", f"/boms/{I['MT01']}", {"lines": [{"material_id": I["LK1"], "quantity": 1, "loss_rate": 0, "note": None},
                                                 {"material_id": I["LK2"], "quantity": 2, "loss_rate": 0, "note": None},
                                                 {"material_id": I["LK3"], "quantity": 1, "loss_rate": 0, "note": None}]})
    comp = [{"item_id": I[c], "quantity": q, "warehouse_id": W["K2"]} for c, q in (("LK1", 2), ("LK2", 4), ("LK3", 2))]

    # Kiểm chi phí thêm.
    call("POST", "/assembly-orders", order("assemble", "2026-03-10", I["MT01"], 2, W["K1"], [cost("Vat tu", "1561", 100_000)], comp), expect=400)
    call("POST", "/assembly-orders", order("assemble", "2026-03-10", I["MT01"], 2, W["K1"], [cost("Gia cong", "331", 100_000)], comp), expect=400)
    call("POST", "/assembly-orders", order("assemble", "2026-03-10", I["MT01"], 2, W["K1"], [cost("Cong", "3341", 100_000.5)], comp), expect=400)
    call("POST", "/assembly-orders", order("assemble", "2026-03-10", I["MT01"], 2, W["K1"], [cost("Cong", "111", 100_000)], comp), expect=400)
    call("POST", "/assembly-orders", order("assemble", "2026-03-10", I["MT01"], 2, W["K1"], [cost("Cong", "9999", 100_000)], comp), expect=400)

    # Lắp 2 máy: linh kiện 11.000.000 + công 400.000 (334) + thuê gia công vỏ 600.000 (331 – NCC01) = 12.000.000.
    r = call("POST", "/assembly-orders", order("assemble", "2026-03-10", I["MT01"], 2, W["K1"],
                                               [cost("Cong lap rap", "3341", 400_000), cost("Thue gia cong vo", "331", 600_000, ncc)], comp, "Lap 2 may"))
    lr = r["id"]
    d = call("GET", f"/assembly-orders/{lr}")
    check([(c["account"], c["partner_id"], c["amount"]) for c in d["costs"]] == [("3341", None, 400_000), ("331", ncc, 600_000)], "lệnh lưu 2 dòng chi phí thêm")
    check({x["id"]: x for x in call("GET", "/assembly-orders")}[lr]["extra_cost"] == 1_000_000, "danh sách: chi phí thêm 1.000.000")
    x = call("POST", f"/assembly-orders/{lr}/execute", {"date": None, "post": True})
    check((x["value"], x["extra_cost"], x["total"]) == (11_000_000, 1_000_000, 12_000_000) and x["cost_voucher_no"], f"thực hiện: 11tr + 1tr = 12tr, phiếu {x['cost_voucher_no']}")
    cv = x["cost_voucher_id"]
    check(sql(f"select string_agg(a||':'||n::bigint, ';' order by a) from (select account a, sum(debit-credit) n from ledger_entries where voucher_id = {cv} group by account) x")
          == "154:1000000;331:-600000;3341:-400000", "phiếu chi phí: Nợ 154 1.000.000 / Có 3341 400.000, 331 600.000")
    check(sql(f"select partner_id from ledger_entries where voucher_id = {cv} and account = '331'") == str(ncc), "Có 331 theo đối tượng NCC01")
    check(sql(f"select voucher_type||'|'||status||'|'||description from vouchers where id = {cv}").startswith("PK|posted|Chi phí lắp ráp MT01 theo lệnh"), "PK đã ghi sổ, diễn giải theo lệnh")
    check(sql(f"select sum(amount)::bigint||'|'||max(unit_price) from trade_lines where voucher_id = {x['in_voucher_id']}") == "12000000|6000000.00", "NK 2 máy = 12.000.000 (6.000.000 / bộ)")
    check(bal(cid, "154") == "0", "TK 154 về 0")
    check(stock(cid, "MT01") == "2/12000000", "tồn MT01: 2 bộ / 12.000.000")

    # Phiếu chi phí do lệnh lập: không sửa / xoá / bỏ ghi sổ riêng.
    e = call("DELETE", f"/vouchers/{cv}", expect=400)
    call("POST", f"/vouchers/{cv}/unpost", {}, expect=400)
    vd = call("GET", f"/vouchers/{cv}")
    call("PUT", f"/vouchers/{cv}", {**{k: vd["header"][k] for k in ("voucher_type", "voucher_no", "voucher_date", "posting_date", "partner_id", "partner_name",
                                                                   "partner_address", "contact_person", "description", "currency", "exchange_rate", "bank_account_id",
                                                                   "header_account", "attachments_count")}, "post": True,
                                    "lines": [{"debit_account": "154", "credit_account": "334", "amount": 1, "description": None, "partner_id": None, "job_id": None}]}, expect=400)
    check(sql(f"select count(*) from vouchers where id = {cv}") == "1", "phiếu chi phí vẫn còn")
    call("PUT", f"/assembly-orders/{lr}", order("assemble", "2026-03-10", I["MT01"], 2, W["K1"], [], comp), expect=400)

    # Tính giá xuất kho sau khi nhập thêm CPU giá cao: NK máy = linh kiện xuất (giá mới) + 1.000.000.
    call("POST", "/trade-vouchers", {"voucher_type": "NK", "voucher_no": None, "voucher_date": "2026-03-05", "posting_date": "2026-03-05", "partner_id": None,
                                     "partner_name": None, "partner_address": None, "contact_person": None, "description": "Nhap CPU", "header_account": "3388",
                                     "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": True,
                                     "lines": [{"item_id": I["LK1"], "warehouse_id": W["K2"], "to_warehouse_id": None, "description": None, "quantity": 10, "unit_price": 4_000_000,
                                                "discount_rate": None, "discount_amount": None, "vat_rate": None, "account": None, "job_id": None, "order_line_id": None}]})
    call("POST", "/inventory/recalc-cost", {"from": "2026-03-01", "to": "2026-03-31"})
    out_cost = int(sql(f"select sum(cost_amount)::bigint from trade_lines where voucher_id = {x['out_voucher_id']}"))
    in_amt = int(sql(f"select sum(amount)::bigint from trade_lines where voucher_id = {x['in_voucher_id']}"))
    check(out_cost > 11_000_000 and in_amt == out_cost + 1_000_000, f"sau tính giá: NK {in_amt:,} = XK {out_cost:,} + 1.000.000")
    check(bal(cid, "154") == "0", "154 vẫn về 0 sau tính giá")

    # Tháo 1 máy, chi phí tháo 200.000 (334): linh kiện nhập lại = giá trị máy + 200.000.
    r = call("POST", "/assembly-orders", order("disassemble", "2026-03-15", I["MT01"], 1, W["K1"], [cost("Cong thao", "3341", 200_000)],
                                               [{"item_id": I[c], "quantity": q, "warehouse_id": W["K2"]} for c, q in (("LK1", 1), ("LK2", 2), ("LK3", 1))]))
    td = r["id"]
    y = call("POST", f"/assembly-orders/{td}/execute", {"date": None, "post": True})
    td_in = int(sql(f"select sum(amount)::bigint from trade_lines where voucher_id = {y['in_voucher_id']}"))
    check(y["extra_cost"] == 200_000 and td_in == y["value"] + 200_000, f"tháo dỡ: linh kiện nhập {td_in:,} = máy {y['value']:,} + 200.000")
    check(bal(cid, "154") == "0", "154 = 0 sau tháo dỡ")

    # Huỷ thực hiện tháo dỡ: xoá cả phiếu chi phí; chi phí vẫn giữ trên lệnh.
    call("POST", f"/assembly-orders/{td}/undo", {})
    check(sql(f"select count(*) from vouchers where id in ({y['out_voucher_id']}, {y['in_voucher_id']}, {y['cost_voucher_id']})") == "0"
          and sql(f"select status||'|'||coalesce(cost_voucher_id::text,'-') from assembly_orders where id = {td}") == "draft|-", "huỷ thực hiện: xoá 3 phiếu, lệnh về nháp")
    check(sql(f"select count(*) from assembly_order_costs where order_id = {td}") == "1", "chi phí thêm còn trên lệnh")
    # Xoá lệnh lắp ráp đã thực hiện: xoá 3 phiếu.
    call("DELETE", f"/assembly-orders/{lr}")
    check(sql(f"select count(*) from vouchers where id in ({x['out_voucher_id']}, {x['in_voucher_id']}, {cv})") == "0", "xoá lệnh: xoá 3 phiếu")
    check(bal(cid, "154") == "0" and bal(cid, "3341") == "0" and bal(cid, "331") == "0", "154, 334, 331 về 0")
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from assembly_orders where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from item_boms where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from assembly_orders"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
