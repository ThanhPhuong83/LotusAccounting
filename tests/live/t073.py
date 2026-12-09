import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state073.json")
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



def nk(date, item, wh, qty, price):
    return call("POST", "/trade-vouchers", {"voucher_type": "NK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                            "partner_name": None, "partner_address": None, "contact_person": None, "description": "Nhap", "header_account": "3388",
                                            "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0,
                                            "post": True, "lines": [{"item_id": item, "warehouse_id": wh, "to_warehouse_id": None, "description": None, "quantity": qty,
                                                                     "unit_price": price, "discount_rate": None, "discount_amount": None, "vat_rate": None,
                                                                     "account": None, "job_id": None, "order_line_id": None}]})["id"]


def ln_(item, qty, wh, sl=None, so=None):
    return {"item_id": item, "quantity": qty, "warehouse_id": wh, "source_line_id": sl, "source_opening_id": so}


def lots_of(oid):
    return [(l["item_code"], float(l["quantity"]), l["lot"]) for l in call("GET", f"/assembly-orders/{oid}")["lines"]]


if step == "run":
    cid = call("POST", "/companies", {"code": "T073", "name": "Don vi thu lo lap rap", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("warehouses", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho thanh pham"], ["K2", "Kho linh kien"]]))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Giá mua", "Tính giá xuất"], [
        ["LK1", "Chip", "Cái", "Hàng hoá", 3_000_000, "đích danh"], ["LK2", "RAM", "Thanh", "Hàng hoá", 1_000_000, ""],
        ["MT01", "May tinh", "Bộ", "Hàng hoá", "", "đích danh"]]))
    imp("item-openings", xlsx(["Mã hàng", "Mã kho", "Số lượng", "Giá trị", "Số lô"], [["LK1", "K2", 2, 5_600_000, "L-DK"], ["LK2", "K2", 20, 20_000_000, ""]]))
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1561", 25_600_000, ""], ["4111", "", 25_600_000]]))
    I = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from items where company_id = {cid}").splitlines())}
    W = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from warehouses where company_id = {cid}").splitlines())}
    check(sql(f"select string_agg(code||':'||cost_method, ',' order by code) from items where company_id = {cid}") == "LK1:specific,LK2:average,MT01:specific", "LK1, MT01 đích danh")
    n1 = nk("2026-03-02", I["LK1"], W["K2"], 5, 3_000_000)
    n2 = nk("2026-03-05", I["LK1"], W["K2"], 5, 3_200_000)
    l1 = int(sql(f"select id from trade_lines where voucher_id = {n1}")); l2 = int(sql(f"select id from trade_lines where voucher_id = {n2}"))
    no1 = sql(f"select voucher_no from vouchers where id = {n1}"); no2 = sql(f"select voucher_no from vouchers where id = {n2}")
    dk = int(sql(f"select id from item_openings where company_id = {cid} and item_id = {I['LK1']}"))
    nlk2 = nk("2026-03-03", I["LK2"], W["K2"], 1, 1_000_000)
    lk2_line = int(sql(f"select id from trade_lines where voucher_id = {nlk2}"))

    # Kiểm lô khi lưu lệnh.
    call("POST", "/assembly-orders", order("assemble", "2026-03-10", I["MT01"], 1, W["K1"], [], [ln_(I["LK2"], 2, W["K2"], sl=lk2_line)]), expect=400)
    call("POST", "/assembly-orders", order("assemble", "2026-03-10", I["MT01"], 1, W["K1"], [], [ln_(I["LK1"], 1, W["K2"], sl=lk2_line)]), expect=400)
    call("POST", "/assembly-orders", order("assemble", "2026-03-10", I["MT01"], 1, W["K1"], [], [ln_(I["LK1"], 1, W["K2"], sl=l1, so=dk)]), expect=400)
    bad = order("assemble", "2026-03-10", I["MT01"], 1, W["K1"], [], [ln_(I["LK1"], 1, W["K2"])]); bad["source_line_id"] = l1
    call("POST", "/assembly-orders", bad, expect=400)
    call("POST", "/assembly-orders", order("disassemble", "2026-03-10", I["MT01"], 1, W["K1"], [], [ln_(I["LK1"], 1, W["K2"], sl=l1)]), expect=400)

    # 1. Lắp 6 máy, LK1 không chọn lô → tự chọn nhập trước: tồn đầu kỳ 2 + NK1 4; LK2 bình quân không chọn lô.
    a = call("POST", "/assembly-orders", order("assemble", "2026-03-10", I["MT01"], 6, W["K1"], [], [ln_(I["LK1"], 6, W["K2"]), ln_(I["LK2"], 12, W["K2"])]))["id"]
    x = call("POST", f"/assembly-orders/{a}/execute", {"date": None, "post": True})
    got = lots_of(a)
    check(got == [("LK1", 2.0, "Tồn đầu kỳ"), ("LK1", 4.0, no1), ("LK2", 12.0, None)], f"tự chọn lô nhập trước, tách dòng: {got}")
    out = sql(f"select string_agg(coalesce(source_line_id::text, 'O'||source_opening_id::text, '-')||':'||quantity::numeric(9,0)||':'||cost_amount::bigint, ';' order by line_no) from trade_lines where voucher_id = {x['out_voucher_id']}")
    check(out == f"O{dk}:2:5600000;{l1}:4:12000000;-:12:12000000", f"phiếu xuất theo lô: {out}")
    check(x["value"] == 29_600_000 and bal(cid, "154") == "0", "giá trị 29.600.000 (2×2,8tr + 4×3tr + 12×1tr), 154 = 0")

    # 2. Lắp 2 máy, chọn tay lô NK2 cho LK1.
    b = call("POST", "/assembly-orders", order("assemble", "2026-03-11", I["MT01"], 2, W["K1"], [], [ln_(I["LK1"], 2, W["K2"], sl=l2), ln_(I["LK2"], 4, W["K2"])]))["id"]
    y = call("POST", f"/assembly-orders/{b}/execute", {"date": None, "post": True})
    check(lots_of(b)[0] == ("LK1", 2.0, no2) and y["value"] == 2 * 3_200_000 + 4_000_000, "chọn tay lô NK2: 2 × 3,2tr + 4tr")

    # 3. Không đủ lô (còn NK1 1 + NK2 3 = 4, cần 5) → báo lỗi, lệnh giữ nguyên.
    c = call("POST", "/assembly-orders", order("assemble", "2026-03-12", I["MT01"], 1, W["K1"], [], [ln_(I["LK1"], 5, W["K2"]), ln_(I["LK2"], 2, W["K2"])]))["id"]
    call("POST", f"/assembly-orders/{c}/execute", {"date": None, "post": True}, expect=400)
    check(sql(f"select status from assembly_orders where id = {c}") == "draft" and lots_of(c)[0] == ("LK1", 5.0, None), "thiếu lô: lệnh vẫn nháp, dòng không bị tách")
    # Lô đang ở kho K2 mà xuất từ K1 → báo lô không có ở kho.
    d = call("POST", "/assembly-orders", order("assemble", "2026-03-12", I["MT01"], 1, W["K1"], [], [ln_(I["LK1"], 1, W["K1"], sl=l2), ln_(I["LK2"], 2, W["K2"])]))["id"]
    call("POST", f"/assembly-orders/{d}/execute", {"date": None, "post": True}, expect=400)

    # 4. Tháo dỡ máy (đích danh): không chọn lô → lấy lô máy nhập trước (lệnh 1).
    in_a = int(sql(f"select id from trade_lines where voucher_id = {x['in_voucher_id']}"))
    in_b = int(sql(f"select id from trade_lines where voucher_id = {y['in_voucher_id']}"))
    t1 = call("POST", "/assembly-orders", order("disassemble", "2026-03-15", I["MT01"], 1, W["K1"], [], [ln_(I["LK1"], 1, W["K2"]), ln_(I["LK2"], 2, W["K2"])]))["id"]
    z = call("POST", f"/assembly-orders/{t1}/execute", {"date": None, "post": True})
    check(sql(f"select source_line_id from assembly_orders where id = {t1}") == str(in_a)
          and sql(f"select source_line_id from trade_lines where voucher_id = {z['out_voucher_id']}") == str(in_a), "tháo dỡ: tự lấy lô máy của lệnh 1")
    check(call("GET", f"/assembly-orders/{t1}")["lot"] == sql(f"select voucher_no from vouchers where id = {x['in_voucher_id']}"), "chi tiết lệnh hiện lô hàng tháo")
    # Cần 7 máy: lô lệnh 1 còn 5 + lô lệnh 2 còn 2 → 2 lô → báo tách lệnh.
    t2 = call("POST", "/assembly-orders", order("disassemble", "2026-03-16", I["MT01"], 7, W["K1"], [], [ln_(I["LK1"], 7, W["K2"]), ln_(I["LK2"], 14, W["K2"])]))["id"]
    call("POST", f"/assembly-orders/{t2}/execute", {"date": None, "post": True}, expect=400)
    # Chọn tay lô máy của lệnh 2.
    t3 = order("disassemble", "2026-03-16", I["MT01"], 2, W["K1"], [], [ln_(I["LK1"], 2, W["K2"]), ln_(I["LK2"], 4, W["K2"])]); t3["source_line_id"] = in_b
    t3 = call("POST", "/assembly-orders", t3)["id"]
    w = call("POST", f"/assembly-orders/{t3}/execute", {"date": None, "post": True})
    check(sql(f"select source_line_id from trade_lines where voucher_id = {w['out_voucher_id']}") == str(in_b), "tháo dỡ chọn tay lô máy lệnh 2")
    check(bal(cid, "154") == "0", "154 = 0")

    # 5. Huỷ thực hiện: tháo dỡ rồi lắp ráp; dòng lệnh 1 giữ lô đã chọn.
    for o in (t3, t1, b, a):
        call("POST", f"/assembly-orders/{o}/undo", {})
    check(sql(f"select count(*) from vouchers where company_id = {cid} and voucher_type in ('XK') ") == "0", "huỷ hết: không còn phiếu xuất")
    check(lots_of(a)[:2] == [("LK1", 2.0, "Tồn đầu kỳ"), ("LK1", 4.0, no1)], "lệnh 1 giữ lô đã chọn sau khi huỷ")
    x2 = call("POST", f"/assembly-orders/{a}/execute", {"date": None, "post": True})
    check(x2["value"] == 29_600_000, "thực hiện lại lệnh 1 đúng lô cũ")
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from assembly_orders where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from item_openings where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from assembly_orders"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
