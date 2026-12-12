# Thử live (158): kiểm tra chất lượng khi nhập — kế hoạch kiểm (mặt hàng / nhóm hàng), phiếu kiểm lập khi ghi sổ hoá đơn mua / nhập kho từ NCC /
# hàng bán trả lại / thành phẩm lắp ráp (tuỳ chọn đơn vị), hàng chờ kiểm không bán / xuất được (kiểm tồn, lô đích danh, serial), sửa / bỏ ghi sổ phiếu
# nhập khi chờ kiểm, ghi kết quả chỉ tiêu (định lượng tự xét), kết luận đạt / không đạt, chặn sửa phiếu nhập đã kết luận, xử lý hàng không đạt (trả NCC,
# nhận có điều kiện + giảm giá hàng mua, xuất huỷ, chuyển kho hàng lỗi rồi xử lý tiếp), chặn sửa chứng từ do xử lý lập, huỷ xử lý / huỷ kết luận,
# tồn chờ kiểm, khả năng đáp ứng, việc cần làm, đánh giá nhà cung cấp, tệp đính kèm.
# Chạy: python -I tests/live/t205.py run | clean (run để lại dữ liệu cho ui/erp-205-shot.js).
import json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state205.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, files=None):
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
    txt = out.decode("utf-8", "replace")
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:260] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def err(r):
    return json.dumps(r, ensure_ascii=False) if r is not None else ""


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def tv(t, d, partner, lines, expect=200, vid=None, header=None, post=True):
    """lines: dict(item, qty, price, vat, src, wh, serials)."""
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": partner, "partner_name": None, "partner_address": None,
         "contact_person": None, "description": f"{t} {d}", "header_account": header, "invoice_series": None, "invoice_no": None, "invoice_date": None,
         "due_date": None, "order_id": None, "attachments_count": 0, "post": post, "currency": "VND", "exchange_rate": 1,
         "lines": [{"item_id": l["item"], "warehouse_id": l.get("wh", st["wh"]), "to_warehouse_id": None, "description": None,
                    "vat_rate": l.get("vat"), "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "quantity": l["qty"],
                    "unit_price": l.get("price"), "order_line_id": None, "source_line_id": l.get("src"), "serials": l.get("serials")} for l in lines]}
    r = call("PUT" if vid else "POST", f"/trade-vouchers/{vid}" if vid else "/trade-vouchers", b, expect=expect)
    return (r or {}).get("id", vid) if expect == 200 else r


def lines_of(vid):
    return call("GET", f"/trade-vouchers/{vid}")["lines"]


def insp(vid, line_no=1):
    v = sql(f"select id from qc_inspections where voucher_id = {vid} and line_no = {line_no}")
    return int(v) if v else None


def detail(i):
    return call("GET", f"/qc/inspections/{i}")


def results(i, rs, expect=200, **kw):
    b = dict({"sample_qty": None, "inspector": "Nguyen Van Kiem", "inspected_date": None, "result_note": None,
              "results": [{"seq": s, "measured": m, "passed": p, "note": None} for s, m, p in rs]}, **kw)
    return call("PUT", f"/qc/inspections/{i}/results", b, expect)


def decide(i, acc, rej, d, reason=None, serials=None, expect=200):
    return call("POST", f"/qc/inspections/{i}/decide", {"accepted_qty": acc, "rejected_qty": rej, "decided_date": d, "reject_reason": reason,
                                                        "rejected_serials": serials}, expect)


def dispose(i, kind, d, qty, wh=None, expect=200, **kw):
    b = dict({"kind": kind, "date": d, "quantity": qty, "from_warehouse_id": wh or st["wh"], "from_bin_id": None, "to_warehouse_id": None, "to_bin_id": None,
              "account": None, "amount": None, "vat_rate": None, "invoice_series": None, "invoice_no": None, "invoice_date": None, "reason": None,
              "serials": None}, **kw)
    return call("POST", f"/qc/inspections/{i}/dispositions", b, expect)


def gl(vid):
    return sql(f"select coalesce(string_agg(debit_account||'/'||credit_account||':'||amount::bigint, ' ' order by debit_account, credit_account), '') from voucher_lines where voucher_id = {vid}")


def settings(**kw):
    s = call("GET", "/system/settings")
    s.update(kw)
    return call("PUT", "/system/settings", s)


def stock(item, wh=None):
    w = wh or st["wh"]
    return float(sql(f"select coalesce(sum(qty_in - qty_out), 0) from stock_entries where item_id = {item} and warehouse_id = {w}"))


def hold(item, stage=None, wh=None):
    w = wh or st["wh"]
    s = f" and stage = '{stage}'" if stage else ""
    return float(sql(f"select coalesce(sum(qty), 0) from qc_hold_moves where item_id = {item} and warehouse_id = {w}{s}"))


if step == "run":
    cid = call("POST", "/companies", {"code": "T205", "name": "Don vi thu kiem tra chat luong", "tax_code": "0109999205", "address": "1 Duong Thu", "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    st["wh"] = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    w2 = call("POST", "/warehouses", {"code": "KLOI", "name": "Kho hang loi", "address": None, "keeper": None, "inventory_account": None, "partner_id": None,
                                      "is_active": True})["id"]
    P = {}
    for code, name, cus in (("KH01", "Khach hang 1", True), ("NCC01", "Nha cung cap 1", False)):
        P[code] = call("POST", "/partners", {"code": code, "name": name, "is_customer": cus, "is_supplier": not cus, "is_active": True, "tax_code": None,
                                             "address": "2 Duong Mua"})["id"]
    G1 = call("POST", "/item-groups", {"code": "G1", "name": "Nhom nong san", "is_active": True})["id"]
    base = {"unit": "Kg", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average", "qc_required": True}
    A = call("POST", "/items", dict(base, code="A", name="Hat dieu", group_id=G1))["id"]
    BI = call("POST", "/items", dict(base, code="B", name="Phoi thep", unit="Cái", cost_method="specific"))["id"]
    S = call("POST", "/items", dict(base, code="S", name="May bom", unit="Cái", track_serial=True))["id"]
    N = call("POST", "/items", dict(base, code="N", name="Bao bi", qc_required=False))["id"]
    PR = call("POST", "/items", dict(base, code="P", name="Bo lap rap", unit="Bộ", group_id=G1))["id"]
    LK = call("POST", "/items", dict(base, code="LK", name="Linh kien", qc_required=False))["id"]
    check(sql(f"select string_agg(code || ':' || qc_required, ',' order by code) from items where company_id = {cid}") ==
          "A:true,B:true,LK:false,N:false,P:true,S:true", "cờ kiểm tra chất lượng khi nhập trên mặt hàng")
    st.update(P=P, A=A, B=BI, S=S, N=N, PR=PR, LK=LK, w2=w2, G1=G1); save()

    # ---- kế hoạch kiểm
    def plan(code, item=None, group=None, crit=None, expect=200, pid=None, active=True):
        b = {"code": code, "name": f"Ke hoach {code}", "item_id": item, "group_id": group, "sampling": "Lay 5 mau / lo", "note": None, "is_active": active,
             "criteria": crit if crit is not None else []}
        r = call("PUT" if pid else "POST", f"/qc/plans/{pid}" if pid else "/qc/plans", b, expect)
        return r["id"] if expect == 200 else r
    ck = {"name": "Ngoai quan", "kind": "check", "unit": None, "min_value": None, "max_value": None, "method": "Quan sat"}
    am = {"name": "Do am", "kind": "measure", "unit": "%", "min_value": None, "max_value": 12, "method": "May do am"}
    plan("KG1", group=G1, crit=[], expect=400)                                   # cần ít nhất một chỉ tiêu
    plan("KG1", group=G1, crit=[dict(am, max_value=None)], expect=400)            # định lượng thiếu giới hạn
    plan("KG1", item=A, group=G1, crit=[ck], expect=400)                          # chọn một
    plan("KG1", group=G1, crit=[ck, dict(ck)], expect=400)                        # trùng tên
    kg1 = plan("KG1", group=G1, crit=[ck, am])
    plan("KG2", group=G1, crit=[ck], expect=400)                                  # nhóm đã có kế hoạch đang dùng
    r = plan("KG1", item=N, crit=[ck], active=False, expect=400)                 # trùng mã
    check("đã có" in err(r) and "Mã" in err(r), "trùng mã kế hoạch")
    kb = plan("KB", item=BI, crit=[{"name": "Kich thuoc", "kind": "measure", "unit": "mm", "min_value": 9.5, "max_value": 10.5, "method": None}])
    tmp = plan("KTMP", item=N, crit=[ck], active=False)
    call("DELETE", f"/qc/plans/{tmp}", expect=204)
    pl = call("GET", "/qc/plans")
    check([(p["code"], p["criteria_count"]) for p in pl] == [("KB", 1), ("KG1", 2)], "danh sách kế hoạch kiểm")

    # ---- hoá đơn mua: phiếu kiểm cho mặt hàng phải kiểm, hàng chờ kiểm không bán được
    mh1 = tv("MH", "2026-03-02", P["NCC01"], [dict(item=A, qty=100, price=10000, vat=10), dict(item=BI, qty=20, price=50000, vat=10),
                                               dict(item=N, qty=10, price=5000, vat=10)])
    st["mh1"] = mh1; save()
    ia, ib = insp(mh1, 1), insp(mh1, 2)
    check(ia and ib and insp(mh1, 3) is None, "hoá đơn mua: phiếu kiểm cho A, B (N không phải kiểm)")
    da = detail(ia)
    check(da["inspection"]["insp_no"] == "KT2603-0001" and da["inspection"]["source"] == "MH" and da["inspection"]["plan_code"] == "KG1"
          and [r["name"] for r in da["results"]] == ["Ngoai quan", "Do am"], f"phiếu KT2603-0001 nguồn hoá đơn mua, kế hoạch theo nhóm ({da['inspection']['insp_no']})")
    check(detail(ib)["inspection"]["plan_code"] == "KB", "B lấy kế hoạch theo mặt hàng")
    r = tv("HD", "2026-03-05", P["KH01"], [dict(item=A, qty=1, price=20000, vat=10)], expect=400)
    check("đang khoá 100 chờ kiểm" in err(r) and "thiếu 1" in err(r), f"bán A khi chờ kiểm → chặn ({err(r)[:170]})")
    tv("HD", "2026-03-05", P["KH01"], [dict(item=N, qty=1, price=8000, vat=10)])
    # sửa hoá đơn khi chờ kiểm: phiếu kiểm giữ số, theo số lượng mới
    tv("MH", "2026-03-02", P["NCC01"], [dict(item=A, qty=90, price=10000, vat=10), dict(item=BI, qty=20, price=50000, vat=10),
                                         dict(item=N, qty=10, price=5000, vat=10)], vid=mh1)
    check(insp(mh1, 1) == ia and sql(f"select quantity::int from qc_inspections where id = {ia}") == "90", "sửa hoá đơn: phiếu kiểm A giữ nguyên, số lượng 90")
    check(hold(A) == 90 and stock(A) == 90, "khoá 90 / tồn 90")

    # ---- kết quả + kết luận
    decide(ia, 80, 10, "2026-03-06", "Do am vuot", expect=400)                   # chưa ghi đủ kết quả
    results(ia, [(1, None, True), (2, 13, None)])
    rs = detail(ia)["results"]
    check(rs[0]["passed"] is True and rs[1]["passed"] is False, "định lượng 13% > 12% → không đạt (tự xét)")
    results(ia, [(2, None, True)], expect=400)                                   # định lượng không chọn đạt tay
    results(ia, [(1, None, True), (2, 13, None)], sample_qty=200, expect=400)    # cỡ mẫu > số nhập
    decide(ia, 80, 10, "2026-03-06", None, expect=400)                           # thiếu lý do không đạt
    decide(ia, 80, 5, "2026-03-06", "Do am vuot", expect=400)                    # tổng sai
    decide(ia, 80, 10, "2026-03-01", "Do am vuot", expect=400)                   # trước ngày nhập
    decide(ia, 80, 10, "2026-03-06", "Do am vuot")
    results(ia, [(1, None, False)], expect=409)                                  # đã kết luận
    check(hold(A, "pending") == 0 and hold(A, "rejected") == 10, "kết luận: hết chờ kiểm, khoá 10 không đạt")
    tv("HD", "2026-03-05", P["KH01"], [dict(item=A, qty=1, price=20000, vat=10)], expect=400)   # trước ngày kết luận vẫn khoá
    r = tv("HD", "2026-03-07", P["KH01"], [dict(item=A, qty=81, price=20000, vat=10)], expect=400)
    check("dùng được" in err(r) and "đang khoá 10" in err(r) and "thiếu 1" in err(r), f"bán 81 > 80 đạt → chặn ({err(r)[:160]})")
    hd80 = tv("HD", "2026-03-07", P["KH01"], [dict(item=A, qty=80, price=20000, vat=10)])
    st["hd80"] = hd80; save()
    tv("MH", "2026-03-02", P["NCC01"], [dict(item=A, qty=90, price=10000, vat=10)], vid=mh1, expect=409)
    call("POST", f"/trade-vouchers/{mh1}/unpost", expect=409)
    call("DELETE", f"/trade-vouchers/{mh1}", expect=409)

    # ---- xử lý hàng không đạt A (10 ở kho chính)
    dispose(ia, "return", "2026-03-05", 4, expect=400)                           # trước ngày kết luận
    dispose(ia, "return", "2026-03-08", 11, expect=400)                          # vượt 10
    dispose(ia, "scrap", "2026-03-08", 2, expect=400)                            # xuất huỷ thiếu TK
    dispose(ia, "concession", "2026-03-08", 2, amount=5000, expect=400)          # giảm giá thiếu thuế suất
    dispose(ia, "transfer", "2026-03-08", 2, expect=400)                         # chuyển kho thiếu kho đến
    rt = dispose(ia, "return", "2026-03-08", 4, reason="Tra NCC")
    check(rt["voucher"].startswith("TM") and gl(rt["voucher_id"]) == "331/1331:4000 331/1561:40000",
          f"trả NCC: TM Nợ 331 / Có 1561 40.000 + thuế 4.000 ({gl(rt['voucher_id'])})")
    check(sql(f"select source_line_id from trade_lines where voucher_id = {rt['voucher_id']}") == str(lines_of(mh1)[0]["id"]), "TM theo dòng hoá đơn mua")
    cn = dispose(ia, "concession", "2026-03-08", 2, amount=5000, vat_rate=10, reason="Nhan dung lam hang loai 2")
    check(cn["voucher"].startswith("CP") and sql(f"select price_only::text || '/' || total_amount::bigint from vouchers where id = {cn['voucher_id']}") == "true/-5500"
          and gl(cn["voucher_id"]) == "331/1331:500 331/1561:5000",
          f"nhận có điều kiện: giảm giá hàng mua CP 5.000 + thuế 500, giảm hết giá trị kho (hàng còn khoá tới ngày xử lý) ({gl(cn['voucher_id'])})")
    sc = dispose(ia, "scrap", "2026-03-08", 2, account="811")
    check(sc["voucher"].startswith("XK") and gl(sc["voucher_id"]).startswith("811/1561:"), f"xuất huỷ: XK Nợ 811 ({gl(sc['voucher_id'])})")
    dispose(ia, "transfer", "2026-03-08", 2, to_warehouse_id=st["wh"], expect=400)   # trùng chỗ
    tr = dispose(ia, "transfer", "2026-03-08", 2, to_warehouse_id=w2)
    check(tr["voucher"].startswith("CK"), "chuyển kho hàng lỗi: CK")
    check(hold(A, "rejected") == 0 and hold(A, "rejected", w2) == 2 and stock(A, w2) == 2, "hàng lỗi sang KLOI vẫn khoá 2")
    tv("HD", "2026-03-09", P["KH01"], [dict(item=A, qty=1, price=20000, vat=10, wh=w2)], expect=400)   # bán từ kho lỗi → chặn
    dispose(ia, "return", "2026-03-09", 3, wh=w2, expect=400)                    # vượt 2 ở KLOI
    sc2 = dispose(ia, "scrap", "2026-03-09", 1, wh=w2, account="811")
    d = detail(ia)
    check([(l["warehouse_code"], l["quantity"]) for l in d["locations"]] == [("KLOI", 1)] and len(d["dispositions"]) == 5,
          f"còn 1 không đạt ở KLOI, 5 lần xử lý ({d['locations']})")
    call("DELETE", f"/trade-vouchers/{rt['voucher_id']}", expect=400)            # chứng từ do xử lý lập
    call("POST", f"/trade-vouchers/{sc['voucher_id']}/unpost", expect=400)
    call("POST", f"/qc/inspections/{ia}/undecide", expect=409)                   # đã xử lý
    call("DELETE", f"/qc/dispositions/{d['dispositions'][3]['id']}", expect=409)  # chuyển kho đã xử lý tiếp
    call("DELETE", f"/qc/dispositions/{d['dispositions'][4]['id']}", expect=204)
    call("DELETE", f"/qc/dispositions/{d['dispositions'][3]['id']}", expect=204)
    check(stock(A, w2) == 0 and hold(A, "rejected") == 2 and sql(f"select count(*) from vouchers where id in ({tr['voucher_id']}, {sc2['voucher_id']})") == "0",
          "huỷ xử lý: xoá CK / XK, hàng về khoá ở kho chính")
    # phần nhận có điều kiện đã giải phóng — bán hết rồi huỷ nhận có điều kiện thì tồn dùng được âm → chặn
    hd2 = tv("HD", "2026-03-10", P["KH01"], [dict(item=A, qty=2, price=20000, vat=10)])
    call("DELETE", f"/qc/dispositions/{d['dispositions'][1]['id']}", expect=400)
    st["a_left"] = True; save()

    # ---- hàng đích danh B: lô đang khoá
    results(ib, [(1, 10.2, None)])
    decide(ib, 15, 5, "2026-03-06", "Sai kich thuoc")
    lb = lines_of(mh1)[1]["id"]
    r = tv("HD", "2026-03-07", P["KH01"], [dict(item=BI, qty=16, price=90000, vat=10, src=lb)], expect=400)
    check("đang khoá" in err(r), f"bán lô B 16 > 15 đạt → chặn ({err(r)[:160]})")
    # kho còn lô B khác (đạt hết) → tồn kho đủ nhưng lô 1 đang khoá 5 → chặn theo lô
    mhb2 = tv("MH", "2026-03-03", P["NCC01"], [dict(item=BI, qty=20, price=52000, vat=10)])
    ib2 = insp(mhb2)
    results(ib2, [(1, 10, None)])
    decide(ib2, 20, 0, "2026-03-06")
    r = tv("HD", "2026-03-07", P["KH01"], [dict(item=BI, qty=16, price=90000, vat=10, src=lb)], expect=400)
    check(err(r).count("Lô") >= 1 and "đang khoá 5" in err(r), f"lô đích danh: lô 1 còn 15 dùng được → chặn 16 ({err(r)[:170]})")
    tv("HD", "2026-03-07", P["KH01"], [dict(item=BI, qty=15, price=90000, vat=10, src=lb)])
    rb = dispose(ib, "return", "2026-03-08", 5)
    check(sql(f"select source_line_id from trade_lines where voucher_id = {rb['voucher_id']}") == str(lb), "trả lô B theo dòng hoá đơn")

    # ---- serial S
    mh2 = tv("MH", "2026-03-10", P["NCC01"], [dict(item=S, qty=3, price=1000000, vat=10, serials=["SA1", "SA2", "SA3"])])
    isr = insp(mh2)
    check(detail(isr)["results"] == [] and len(detail(isr)["line_serials"]) == 3, "S không có kế hoạch: phiếu không chỉ tiêu, 3 serial")
    r = tv("HD", "2026-03-11", P["KH01"], [dict(item=S, qty=1, price=2000000, vat=10, serials=["SA1"])], expect=400)
    check("chờ kiểm" in err(r), "bán serial chờ kiểm → chặn")
    sid = {x["serial_no"]: x["id"] for x in detail(isr)["line_serials"]}
    decide(isr, 2, 1, "2026-03-11", "Ro ri", serials=[], expect=400)
    decide(isr, 2, 1, "2026-03-11", "Ro ri", serials=[sid["SA3"]])
    r = tv("HD", "2026-03-12", P["KH01"], [dict(item=S, qty=1, price=2000000, vat=10, serials=["SA3"])], expect=400)
    check("không đạt" in err(r), f"bán serial không đạt → chặn ({err(r)[:140]})")
    tv("HD", "2026-03-12", P["KH01"], [dict(item=S, qty=1, price=2000000, vat=10, serials=["SA1"])])
    dispose(isr, "scrap", "2026-03-12", 1, account="811", serials=[sid["SA1"]], expect=400)   # serial không phải không đạt
    xs = dispose(isr, "scrap", "2026-03-12", 1, account="811", serials=[sid["SA3"]])
    check(sql(f"select s.serial_no from trade_line_serials m join trade_lines t on t.id = m.trade_line_id join serials s on s.id = m.serial_id where t.voucher_id = {xs['voucher_id']}") == "SA3",
          "xuất huỷ serial SA3")

    # ---- nhập kho từ NCC / không có đối tượng; trả NCC theo đơn giá nhập, TK đối ứng phiếu nhập
    nk1 = tv("NK", "2026-03-12", P["NCC01"], [dict(item=A, qty=5, price=9000)], header="331")
    nk0 = tv("NK", "2026-03-12", None, [dict(item=A, qty=5, price=9000)], header="3381")
    ink = insp(nk1)
    check(ink and insp(nk0) is None and detail(ink)["inspection"]["source"] == "NK", "nhập kho từ NCC có phiếu kiểm; nhập kho không đối tượng thì không")
    results(ink, [(1, None, False), (2, 15, None)])
    decide(ink, 0, 5, "2026-03-13", "Moc")
    rn = dispose(ink, "return", "2026-03-13", 5)
    check(gl(rn["voucher_id"]) == "331/1561:45000", f"trả NCC hàng nhập kho: Nợ 331 / Có 1561 theo đơn giá nhập, không thuế ({gl(rn['voucher_id'])})")

    # ---- hàng bán bị trả lại: có phiếu kiểm, không trả NCC được; tắt tuỳ chọn thì không lập
    l80 = lines_of(hd80)[0]["id"]
    tl1 = tv("TL", "2026-03-14", P["KH01"], [dict(item=A, qty=1, price=20000, vat=10, src=l80)])
    itl = insp(tl1)
    dt = detail(itl)
    check(dt["inspection"]["source"] == "TL" and "return" not in [k["kind"] for k in dt["kinds"]], "hàng trả lại: phiếu kiểm, không có cách trả NCC")
    results(itl, [(1, None, False), (2, 11, None)])
    decide(itl, 0, 1, "2026-03-14", "Khach lam hong")
    dispose(itl, "return", "2026-03-14", 1, expect=400)
    settings(qc_on_return=False)
    tl2 = tv("TL", "2026-03-14", P["KH01"], [dict(item=A, qty=1, price=20000, vat=10, src=l80)])
    check(insp(tl2) is None, "tắt kiểm hàng trả lại → không lập phiếu kiểm")
    settings(qc_on_return=True)

    # ---- bỏ ghi sổ phiếu nhập đang chờ kiểm: bỏ phiếu kiểm; ghi sổ lại lập phiếu mới
    mh3 = tv("MH", "2026-03-15", P["NCC01"], [dict(item=A, qty=3, price=10000, vat=10)])
    check(insp(mh3) is not None, "MH3 chờ kiểm")
    call("POST", f"/trade-vouchers/{mh3}/unpost")
    check(insp(mh3) is None, "bỏ ghi sổ → bỏ phiếu kiểm chờ")
    call("POST", f"/trade-vouchers/{mh3}/post")
    check(insp(mh3) is not None, "ghi sổ lại → lập phiếu kiểm")
    st["mh3"] = mh3; save()

    # ---- thành phẩm lắp ráp
    tv("MH", "2026-03-15", P["NCC01"], [dict(item=LK, qty=4, price=1000, vat=10)])
    lr = call("POST", "/assembly-orders", {"kind": "assemble", "order_date": "2026-03-16", "product_id": PR, "quantity": 2, "warehouse_id": st["wh"],
                                           "description": None, "lines": [{"item_id": LK, "quantity": 4, "warehouse_id": st["wh"]}]})["id"]
    x = call("POST", f"/assembly-orders/{lr}/execute", {"date": None, "post": True})
    ip = insp(x["in_voucher_id"])
    check(ip and detail(ip)["inspection"]["source"] == "SX", "lắp ráp: phiếu kiểm thành phẩm nguồn sản xuất")
    results(ip, [(1, None, True), (2, 10, None)])
    decide(ip, 2, 0, "2026-03-16")
    call("POST", f"/assembly-orders/{lr}/undo", {}, expect=409)                  # đã kết luận
    call("POST", f"/qc/inspections/{ip}/undecide")
    call("POST", f"/assembly-orders/{lr}/undo", {})
    check(insp(x["in_voucher_id"]) is None, "huỷ thực hiện lắp ráp: bỏ phiếu kiểm chờ")

    # ---- báo cáo, đáp ứng, việc cần làm, đánh giá NCC, tệp
    s = call("GET", "/qc/stock?date=2026-12-31")["rows"]
    a = next(r for r in s if r["item_code"] == "A")
    check((a["pending_qty"], a["rejected_qty"]) == (3, 3), f"tồn khoá A: chờ kiểm 3 (MH3), không đạt 3 (2 kho chính + 1 trả lại) ({a})")
    atp = call("GET", f"/atp/items/{A}")
    check(atp["on_hand"] == stock(A) - 6, f"khả năng đáp ứng: tồn dùng được = tồn − 6 khoá ({atp['on_hand']})")
    settings(qc_pending_available=True)
    check(call("GET", f"/atp/items/{A}")["on_hand"] == stock(A) - 3, "tuỳ chọn tính hàng chờ kiểm vào tồn dùng được")
    settings(qc_pending_available=False)
    todo = call("GET", "/todo")
    keys = {t["key"]: t for t in (todo["items"] if isinstance(todo, dict) else todo)}
    check("qc-pending" in keys and "qc-rejected" in keys, "việc cần làm: chờ kiểm, không đạt chưa xử lý")
    ev = call("GET", "/ap/supplier-evaluation?from=2026-01-01&to=2026-12-31&wQc=20")
    n1 = next(r for r in ev["rows"] if r["partner_code"] == "NCC01")
    # Kiểm: A 90 × 10.000 (không đạt 10), B 20 × 50.000 (5), B lô 2 20 × 52.000 (0), S 3 × 1.000.000 (1), NK A 5 × 9.000 (5) — LK không phải kiểm.
    exp_ins, exp_rej = 900000 + 1000000 + 1040000 + 3000000 + 45000, 100000 + 250000 + 1000000 + 45000
    check(n1["qc_inspections"] == 5 and n1["qc_inspected_value"] == exp_ins and n1["qc_rejected_value"] == exp_rej and n1["qc_score"] is not None
          and ev["weights"]["qc"] == 20, f"đánh giá NCC: 5 phiếu, giá trị kiểm / không đạt, điểm kiểm tra khi nhập ({n1['qc_inspected_value']}/{n1['qc_rejected_value']}/{n1['qc_score']})")
    pdf = b"%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n"
    call("POST", f"/qc/inspections/{ia}/attachments", files=("bien-ban.pdf", pdf, "application/pdf"))
    check(detail(ia)["attachments"] == 1, "đính kèm biên bản kiểm tra")
    L = call("GET", "/qc/inspections?status=open")
    check(sorted(x["insp_no"] for x in L) == sorted(sql(f"select insp_no from qc_inspections where id in ({ia}, {itl})").split("\n")), "lọc còn hàng không đạt")
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from attachments where company_id = {cid}; delete from qc_dispositions where company_id = {cid}; "
                  f"delete from qc_inspections where company_id = {cid}; delete from qc_plans where company_id = {cid}; "
                  f"delete from assembly_orders where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from serials where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from item_groups where company_id = {cid}; delete from warehouses where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
