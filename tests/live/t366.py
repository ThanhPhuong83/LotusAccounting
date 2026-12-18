import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông quy trình KHO (docs/CHAY_THONG_QUY_TRINH_20261218.md): mua nhập kho (VT bình quân, HH nhập trước xuất trước hai lớp giá) → chuyển kho
# → xuất dùng nội bộ → chặn xuất âm → mua thêm giá khác → kiểm kê kho (thiếu, thừa) → xử lý chênh lệch (1381 / 3381), huỷ xử lý, xử lý lại → tồn theo kho,
# tính giá xuất bình quân gia quyền cả tháng → tổng hợp nhập xuất tồn = sổ cái 152 / 156. Các phép kiểm không dừng ở lỗi đầu.
# Chạy: python tests/live/t366.py run | clean. Đơn vị T366.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state366.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
bad = []


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q], capture_output=True, text=True, encoding="utf-8")
    return (r.stdout + r.stderr).strip()


def call(method, path, body=None, expect=200, files=None):
    data, headers = None, dict(H)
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
            code, txt = r.status, r.read().decode("utf-8", "replace")
    except urllib.error.HTTPError as e:
        code, txt = e.code, e.read().decode("utf-8")
    good = code in expect if isinstance(expect, tuple) else code == expect
    if not good or code >= 400:
        print(f"{'OK ' if good else 'BAD'} {method} {path} -> {code} {txt[:400]}")
    if not good:
        save(); print("DỪNG: bước trên không làm được"); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        bad.append(msg)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
F, T = "2026-11-01", "2026-11-30"

if step == "run":
    cid = call("POST", "/companies", {"code": "T366", "name": "Đơn vị thử chạy thông kho", "tax_code": "0109876566", "address": "1 Đường Thử, Hà Nội", "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    k2 = call("POST", "/warehouses", {"code": "KHO2", "name": "Kho phân xưởng", "address": None, "keeper": None, "inventory_account": None, "partner_id": None,
                                      "require_bin": False, "is_subcontract": False, "is_active": True})["id"]
    ncc = call("POST", "/partners", {"code": "NCC1", "name": "Nhà cung cấp một", "is_supplier": True, "is_active": True})["id"]
    vt = call("POST", "/items", {"code": "VT1", "name": "Vật tư bình quân", "unit": "Kg", "item_type": "material", "vat_rate": 10, "is_active": True, "cost_method": "average"})["id"]
    hh = call("POST", "/items", {"code": "HH1", "name": "Hàng nhập trước xuất trước", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "fifo"})["id"]

    def gl(acc, partner=None):
        p = f" and partner_id = {partner}" if partner else ""
        return round(float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account like '{acc}%'{p}") or 0))

    def postings(vid):
        return sql(f"select string_agg(debit_account || '/' || credit_account || ':' || amount::bigint, ' ' order by debit_account, credit_account, amount) "
                   f"from voucher_lines where voucher_id = {vid}")

    def onhand(item, wh):
        q = sql(f"select coalesce(sum(qty_in - qty_out), 0)::numeric(18,3) || '|' || coalesce(sum(value_in - value_out), 0)::bigint from stock_entries "
                f"where company_id = {cid} and item_id = {item} and warehouse_id = {wh}")
        a, b = q.split("|"); return (float(a), int(b))

    def tv(t, date, lines, partner=None, header=None, expect=200):
        b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None, "partner_address": None,
             "contact_person": None, "description": f"{t} {date}", "header_account": header, "invoice_series": "C26TAA" if t == "MH" else None, "invoice_no": None,
             "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "cost_method": "value",
             "costs": None, "lines": [dict({"warehouse_id": k1, "to_warehouse_id": None, "description": None, "discount_rate": None, "discount_amount": None, "account": None,
                                            "job_id": None, "order_line_id": None, "vat_rate": 10, "unit_price": None}, **l) for l in lines]}
        r = call("POST", "/trade-vouchers", b, expect=expect)
        return r["id"] if r and "id" in r else r

    # ---- 1. Mua nhập kho chính: VT1 100 kg × 10.000; HH1 50 × 20.000 rồi 50 × 22.000
    tv("MH", "2026-11-02", [{"item_id": vt, "quantity": 100, "unit_price": 10000}, {"item_id": hh, "quantity": 50, "unit_price": 20000}], partner=ncc)
    tv("MH", "2026-11-05", [{"item_id": hh, "quantity": 50, "unit_price": 22000}], partner=ncc)
    check(gl("152") == 1000000 and gl("1561") == 2100000, f"152 = 1tr, 1561 = 2,1tr ({gl('152')}, {gl('1561')})")

    # ---- 2. Chuyển kho chính → kho phân xưởng: VT1 40, HH1 60 (nhập trước xuất trước: 50 × 20.000 + 10 × 22.000)
    ck = tv("CK", "2026-11-08", [{"item_id": vt, "quantity": 40, "to_warehouse_id": k2}, {"item_id": hh, "quantity": 60, "to_warehouse_id": k2}])
    check(postings(ck) in ("", None) and gl("152") == 1000000 and gl("1561") == 2100000, f"chuyển kho cùng TK: không hạch toán, 152 / 1561 giữ nguyên ({postings(ck)!r})")
    check(onhand(vt, k1) == (60, 600000) and onhand(vt, k2) == (40, 400000), f"VT1: kho chính 60 / 600k, phân xưởng 40 / 400k ({onhand(vt, k1)}, {onhand(vt, k2)})")
    check(onhand(hh, k1) == (40, 880000) and onhand(hh, k2) == (60, 1220000),
          f"HH1 nhập trước xuất trước: chuyển 50 × 20k + 10 × 22k = 1.220.000; kho chính còn 40 × 22k ({onhand(hh, k1)}, {onhand(hh, k2)})")
    tv("CK", "2026-11-08", [{"item_id": vt, "quantity": 10, "to_warehouse_id": k1}], expect=400)   # kho nhận trùng kho xuất

    # ---- 3. Xuất dùng nội bộ ở phân xưởng: VT1 30 kg cho quản lý phân xưởng (6272); xuất quá tồn bị chặn
    xk = tv("XK", "2026-11-10", [{"item_id": vt, "quantity": 30, "warehouse_id": k2}], header="6272")
    check(postings(xk) == "6272/152:300000", f"xuất dùng: Nợ 6272 / Có 152 300k ({postings(xk)})")
    r = tv("XK", "2026-11-11", [{"item_id": vt, "quantity": 11, "warehouse_id": k2}], header="6272", expect=400)
    check(onhand(vt, k2) == (10, 100000), f"xuất 11 khi kho phân xưởng còn 10 bị chặn; còn 10 / 100k ({onhand(vt, k2)})")

    # ---- 3b. Mua thêm VT1 50 kg × 13.000 sau lần xuất (giá xuất tạm tính 10.000; cuối tháng bình quân cả tháng = 1.650.000 / 150 = 11.000)
    tv("MH", "2026-11-20", [{"item_id": vt, "quantity": 50, "unit_price": 13000}], partner=ncc)

    # ---- 4. Kiểm kê kho chính 30/11: VT1 sổ 60 / thực tế 58 (thiếu 2), HH1 sổ 40 / thực tế 41 (thừa 1)
    kk = call("POST", "/stocktakes", {"date": T, "warehouse_id": k1, "description": "Kiểm kê cuối tháng", "members": "Thủ kho, Kế toán", "group_id": None, "by_bin": False})
    kid = kk["id"]
    d = call("GET", f"/stocktakes/{kid}")
    sysq = {l["item_id"]: (float(l["system_qty"]), round(float(l["system_value"]))) for l in d["lines"]}
    check(sysq == {vt: (110, 1250000), hh: (40, 880000)}, f"biên bản lấy số sổ sách kho chính ({sysq})")
    call("POST", f"/stocktakes/{kid}/finish", {"surplus_account": None, "shortage_account": None, "post": True}, expect=400)   # chưa nhập số thực tế
    call("PUT", f"/stocktakes/{kid}", {"description": "Kiểm kê cuối tháng", "members": "Thủ kho, Kế toán",
                                       "lines": [{"item_id": vt, "actual_qty": 108, "note": "Hao hụt"}, {"item_id": hh, "actual_qty": 41, "note": None}]})
    fin = call("POST", f"/stocktakes/{kid}/finish", {"surplus_account": None, "shortage_account": None, "post": True})
    print("    xử lý chênh lệch:", fin)
    hd = call("GET", f"/stocktakes/{kid}")["header"]
    sv, xv = hd["surplus_voucher_id"], hd["shortage_voucher_id"]
    check(postings(xv).startswith("1381/152:") and postings(sv) == "1561/3381:22000",
          f"thiếu 2 kg (giá tạm tính): Nợ 1381 / Có 152; thừa 1 cái × 22.000: Nợ 1561 / Có 3381 ({postings(xv)}; {postings(sv)})")
    check(onhand(vt, k1)[0] == 108 and onhand(hh, k1) == (41, 902000), f"tồn kho chính sau kiểm kê = thực tế ({onhand(vt, k1)}, {onhand(hh, k1)})")
    call("POST", f"/stocktakes/{kid}/finish", {"surplus_account": None, "shortage_account": None, "post": True}, expect=400)   # xử lý lần hai

    # ---- 5. Huỷ xử lý → phiếu bị xoá, tồn trở lại; xử lý lại với TK thiếu là 632 (hao hụt trong định mức)
    call("POST", f"/stocktakes/{kid}/undo")
    left = sql(f"select count(*) from vouchers where id in ({sv}, {xv})")
    check(left == "0" and onhand(vt, k1) == (110, 1250000) and gl("1381") == 0 and gl("3381") == 0, f"huỷ xử lý: xoá 2 phiếu, tồn và 1381 / 3381 trở lại ({left}, {onhand(vt, k1)})")
    fin = call("POST", f"/stocktakes/{kid}/finish", {"surplus_account": "711", "shortage_account": "632", "post": True})
    hd = call("GET", f"/stocktakes/{kid}")["header"]
    xv = hd["shortage_voucher_id"]
    check(postings(xv).startswith("632/152:") and postings(hd["surplus_voucher_id"]) == "1561/711:22000",
          f"xử lý lại: thiếu Nợ 632, thừa Có 711 ({postings(hd['shortage_voucher_id'])}; {postings(hd['surplus_voucher_id'])})")

    # ---- 6. Kiểm kê kho phân xưởng khớp: không có chênh lệch
    k2k = call("POST", "/stocktakes", {"date": T, "warehouse_id": k2, "description": "Kiểm kê phân xưởng", "members": "Thủ kho", "group_id": None, "by_bin": False})["id"]
    call("PUT", f"/stocktakes/{k2k}", {"description": "Kiểm kê phân xưởng", "members": "Thủ kho",
                                       "lines": [{"item_id": vt, "actual_qty": 10, "note": None}, {"item_id": hh, "actual_qty": 60, "note": None}]})
    f2 = call("POST", f"/stocktakes/{k2k}/finish", {"surplus_account": None, "shortage_account": None, "post": True})
    check(f2["surplus_lines"] == 0 and f2["shortage_lines"] == 0, f"phân xưởng khớp: không lập phiếu ({f2})")

    # ---- 7. Tính giá xuất kho tháng 11 (bình quân gia quyền cả tháng, chung toàn đơn vị) → báo cáo kho = sổ cái
    rc = call("POST", "/inventory/recalc-cost", {"from": F, "to": T})
    print("    tính giá:", rc)
    check(postings(xk) == "6272/152:330000" and postings(xv) == "632/152:22000",
          f"sau tính giá: xuất dùng 30 × 11.000 = 330k, thiếu kiểm kê 2 × 11.000 = 22k ({postings(xk)}; {postings(xv)})")
    check(postings(ck) in ("", None) and onhand(vt, k1) == (108, 1188000) and onhand(vt, k2) == (10, 110000),
          f"chuyển kho theo giá mới, tồn theo kho: chính 108 × 11.000, phân xưởng 10 × 11.000 ({onhand(vt, k1)}, {onhand(vt, k2)})")
    sbw = call("GET", f"/reports/stock-by-warehouse?date={T}")
    print("    tồn theo kho (mẫu):", sbw[:1])
    ss = call("GET", f"/inventory/stock-summary?from={F}&to={T}")
    ssm = {r["item_id"]: r for r in (ss["rows"] if isinstance(ss, dict) else ss)}
    check(round(float(ssm[vt]["close_value"])) == gl("152") == 1298000 and round(float(ssm[hh]["close_value"])) == gl("1561") == 2122000,
          f"tổng hợp nhập xuất tồn = sổ cái: 152 1.298k, 1561 2.122k ({ssm[vt]['close_value']}, {gl('152')}; {ssm[hh]['close_value']}, {gl('1561')})")
    s1 = call("GET", f"/inventory/stock-summary?from={F}&to={T}&warehouseId={k2}")
    s1m = {r["item_id"]: r for r in (s1["rows"] if isinstance(s1, dict) else s1)}
    check((float(s1m[vt]["close_qty"]), round(float(s1m[vt]["close_value"]))) == (10, 110000) and (float(s1m[hh]["close_qty"]), round(float(s1m[hh]["close_value"]))) == (60, 1220000),
          f"nhập xuất tồn kho phân xưởng: VT1 10 / 110k, HH1 60 / 1.220k")
    check(round(float(s1m[vt]["in_value"])) == 440000 and round(float(s1m[vt]["out_value"])) == 330000,
          f"kho phân xưởng: nhập 440k (chuyển đến), xuất 330k ({s1m[vt].get('in_value')}, {s1m[vt].get('out_value')})")
    by = {(x["item_id"], x["warehouse_id"]): (float(x["quantity"]), round(float(x["value"]))) for x in sbw}
    check(by == {(vt, k1): (108, 1188000), (vt, k2): (10, 110000), (hh, k1): (41, 902000), (hh, k2): (60, 1220000)}, f"tồn theo kho ({by})")
    tb = call("GET", f"/reports/trial-balance?from={F}&to={T}&level=99")["total"]
    check(round(float(tb["closing_debit"])) == round(float(tb["closing_credit"])), "bảng cân đối tài khoản cân")

    print(f"\nTỔNG KẾT: {len(bad)} phép kiểm không đạt")
    for b in bad: print("  - " + b)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from stocktakes where company_id = {cid}; delete from stock_entries where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("vouchers", "items", "warehouses", "partners", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T366'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
