# Thử live (161): gia công ngoài — kho tại bên gia công (đánh dấu, gắn bên gia công), tuỳ chọn TK (tập hợp, phải thu bồi thường), lệnh gia công
# (định mức NVL chụp từ định mức mặt hàng / nhập tay, kiểm bên gia công / kho / phí), giao NVL + nhận lại NVL (phiếu chuyển kho, lô tự chọn), lần nhận
# thành phẩm (tiêu hao theo định mức / sửa tay, phí gia công → hoá đơn mua chưa nhận hoá đơn, chi phí khác → phiếu kế toán, phiếu nhập = NVL + phí +
# chi phí, TK 154 tự cân), chặn nhận vượt / tiêu hao vượt, sửa lần nhận (phí thực tế khác), nhận hoá đơn phí (117) chặn xoá lần nhận, khoá chứng từ
# của lệnh, tính lại giá xuất kho đồng bộ giá trị nhập, quyết toán (tính vào giá thành → chứng từ chi phí mua, nhận lại kho, bắt bồi thường 1388),
# huỷ quyết toán, huỷ / mở lại / xoá lệnh, đối chiếu NVL tại bên gia công, truy xuất lô qua gia công, khả năng đáp ứng, việc cần làm.
# Chạy: python -I tests/live/t208.py run | clean (run để lại dữ liệu cho ui/erp-208-shot.js).
import json, os, subprocess, sys, urllib.parse, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state208.json")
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


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def tv(t, d, partner, lines, expect=200, header=None, wh=None):
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": partner, "partner_name": None, "partner_address": None,
         "contact_person": None, "description": f"{t} {d}", "header_account": header, "invoice_series": None, "invoice_no": None, "invoice_date": None,
         "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
         "lines": [{"item_id": l["item"], "warehouse_id": wh or st["wh"], "to_warehouse_id": None, "description": None,
                    "vat_rate": 10, "discount_rate": None, "discount_amount": None, "account": None, "job_id": None,
                    "quantity": l["qty"], "unit_price": l.get("price"), "order_line_id": None, "source_line_id": None,
                    "source_opening_id": None, "lot_no": l.get("lot"), "expiry_date": None, "serials": l.get("serials")} for l in lines]}
    r = call("POST", "/trade-vouchers", b, expect=expect)
    return (r or {}).get("id") if expect == 200 else r


def warehouse(code, name, partner=None, sub=False, acc=None, wid=None, expect=200):
    b = {"code": code, "name": name, "address": None, "keeper": None, "inventory_account": acc, "partner_id": partner, "is_active": True,
         "require_bin": False, "is_subcontract": sub}
    return call("PUT" if wid else "POST", f"/warehouses/{wid}" if wid else "/warehouses", b, expect=expect)


def order_body(d, lines, partner=None, wh=None, fwh=None, fee_item="x", due="2026-03-31"):
    return {"order_date": d, "due_date": due, "partner_id": partner or st["gc"], "warehouse_id": wh or st["kgc"], "finished_warehouse_id": fwh or st["wh"],
            "fee_item_id": st["svgc"] if fee_item == "x" else fee_item, "wip_account": None, "job_id": None, "description": "Gia cong ao quan",
            "lines": lines}


def ledger(vid):
    return sql(f"select string_agg(account || ':' || debit::bigint || ':' || credit::bigint, ',' order by account, debit) from ledger_entries where voucher_id = {vid}")


def bal(acc):
    return float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {st['cid']} and account like '{acc}%'"))


def vsum(vid, col="cost_amount"):
    return float(sql(f"select coalesce(sum({col}), 0) from trade_lines where voucher_id = {vid}"))


def nk_value(vid):
    return float(sql(f"select coalesce(sum(round(quantity * unit_price)), 0) from trade_lines where voucher_id = {vid}"))


def receipt_ok(r):
    """Phiếu nhập = NVL (giá xuất hiện tại) + phí (hoá đơn) + chi phí khác."""
    mat = vsum(r["out_voucher_id"]) if r.get("out_voucher_id") else 0
    fee = vsum(r["fee_voucher_id"], "net_vnd") if r.get("fee_voucher_id") else 0
    extra = float(sql(f"select coalesce(sum(amount), 0) from subcontract_receipt_costs where receipt_id = {r['id']}"))
    return mat, fee, extra, nk_value(r["in_voucher_id"])


def balances(oid):
    return {b["item_code"]: b for b in call("GET", f"/subcontract/orders/{oid}")["balances"]}


if step == "run":
    cid = call("POST", "/companies", {"code": "T208", "name": "Don vi thu gia cong ngoai", "tax_code": "0109999208", "address": "8 Duong May", "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True,
                                      "cost_by_warehouse": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    st["wh"] = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    NCC = call("POST", "/partners", {"code": "NCCV", "name": "Cong ty vai", "is_customer": False, "is_supplier": True, "is_active": True,
                                     "tax_code": None, "address": None})["id"]
    GC = call("POST", "/partners", {"code": "GC01", "name": "Xuong may A", "is_customer": False, "is_supplier": True, "is_active": True,
                                    "tax_code": "0109999801", "address": "9 Duong Kim"})["id"]
    KH = call("POST", "/partners", {"code": "KH01", "name": "Khach le", "is_customer": True, "is_supplier": False, "is_active": True,
                                    "tax_code": None, "address": None})["id"]
    base = {"unit": "Met", "item_type": "material", "vat_rate": 10, "is_active": True, "cost_method": "average"}
    VAI = call("POST", "/items", dict(base, code="VAI", name="Vai cotton", track_lot=True))["id"]
    CHI = call("POST", "/items", dict(base, code="CHI", name="Chi may", unit="Cuon"))["id"]
    AO = call("POST", "/items", dict(base, code="AO", name="Ao so mi", unit="Cai", item_type="finished", track_lot=True))["id"]
    QUAN = call("POST", "/items", dict(base, code="QUAN", name="Quan au", unit="Cai", item_type="finished"))["id"]
    SVGC = call("POST", "/items", dict(base, code="SVGC", name="Phi gia cong may", unit="Cai", item_type="service"))["id"]
    st.update(gc=GC, ncc=NCC, vai=VAI, chi=CHI, ao=AO, quan=QUAN, svgc=SVGC); save()
    call("PUT", f"/boms/{AO}", {"lines": [{"material_id": VAI, "quantity": 1.5, "loss_rate": 0, "note": None},
                                          {"material_id": CHI, "quantity": 2, "loss_rate": 10, "note": None}]})
    tv("MH", "2026-03-02", NCC, [{"item": VAI, "qty": 100, "price": 50_000, "lot": "V-0302"}, {"item": CHI, "qty": 500, "price": 2_000}])

    # ---- kho tại bên gia công
    warehouse("KGC0", "Kho thieu ben gia cong", sub=True, expect=400)
    warehouse("KGC0", "Kho ben la khach hang", partner=KH, sub=True, expect=400)
    KGC = warehouse("KGC", "Kho tai xuong may A", partner=GC, sub=True)["id"]
    KGC2 = warehouse("KGC2", "Kho tai xuong may A (TK 154)", partner=GC, sub=True, acc="154")["id"]
    st.update(kgc=KGC, kgc2=KGC2); save()

    # ---- tuỳ chọn
    s = call("GET", "/subcontract/settings")
    check((s["wip_account"], s["claim_account"]) == ("154", "1388"), "TK mặc định 154 / 1388")
    call("PUT", "/subcontract/settings", {"wip_account": "154", "claim_account": "154"}, expect=400)
    call("PUT", "/subcontract/settings", {"wip_account": "999", "claim_account": "1388"}, expect=400)
    call("PUT", "/subcontract/settings", {"wip_account": "154", "claim_account": "1388"})

    # ---- lệnh
    bom = call("GET", f"/subcontract/bom/{AO}")
    check([(b["item_code"], b["per_unit"]) for b in bom] == [("VAI", 1.5), ("CHI", 2.2)], f"định mức theo mặt hàng (kể cả hao hụt) {bom}")
    L_AO = {"id": None, "item_id": AO, "quantity": 40, "fee_price": 30_000, "note": None, "materials": None}
    L_QUAN = {"id": None, "item_id": QUAN, "quantity": 20, "fee_price": 25_000, "note": None, "materials": [{"material_id": VAI, "per_unit": 1.2}]}
    call("POST", "/subcontract/orders", order_body("2026-03-05", [L_AO], partner=KH), expect=400)
    call("POST", "/subcontract/orders", order_body("2026-03-05", [L_AO], wh=st["wh"]), expect=400)
    call("POST", "/subcontract/orders", order_body("2026-03-05", [L_AO], fwh=KGC), expect=400)
    call("POST", "/subcontract/orders", order_body("2026-03-05", [L_AO], fee_item=None), expect=400)
    call("POST", "/subcontract/orders", order_body("2026-03-05", [dict(L_AO, item_id=SVGC)]), expect=400)
    call("POST", "/subcontract/orders", order_body("2026-03-05", [dict(L_QUAN, materials=[{"material_id": QUAN, "per_unit": 1}])]), expect=400)
    o = call("POST", "/subcontract/orders", order_body("2026-03-05", [L_AO, L_QUAN]))
    O1 = o["id"]; st["o1"] = O1; save()
    check(o["order_no"] == "GC2603-0001", f"số lệnh {o['order_no']}")
    d = call("GET", f"/subcontract/orders/{O1}")
    check([[(m["item_code"], m["per_unit"]) for m in l["materials"]] for l in d["lines"]] == [[("VAI", 1.5), ("CHI", 2.2)], [("VAI", 1.2)]],
          "định mức chụp trên lệnh")
    b = balances(O1)
    check((b["VAI"]["to_send"], b["CHI"]["to_send"]) == (84, 88), f"NVL cần giao VAI 84 / CHI 88 ({b['VAI']['to_send']}, {b['CHI']['to_send']})")
    atp = call("GET", f"/atp/items/{AO}")
    check(any(p["kind"] == "SC" and p["in"] == 40 for p in atp["points"]), "khả năng đáp ứng: thành phẩm sắp về từ lệnh gia công")

    # ---- giao NVL
    def transfer(direction, dt, lines, wh=None, expect=200):
        return call("POST", f"/subcontract/orders/{O1}/transfers", {"direction": direction, "date": dt, "warehouse_id": wh or st["wh"], "note": None, "post": True,
                                                                     "lines": [{"item_id": i, "quantity": q} for i, q in lines]}, expect=expect)
    transfer("out", "2026-03-04", [(VAI, 1)], expect=400)
    transfer("out", "2026-03-06", [(VAI, 1)], wh=KGC, expect=400)
    t1 = transfer("out", "2026-03-06", [(VAI, 85), (CHI, 90)])
    st["t1"] = t1["voucher_id"]; save()
    check(sql(f"select count(*) from trade_lines where voucher_id = {t1['voucher_id']} and warehouse_id = {st['wh']} and to_warehouse_id = {KGC}") == "2",
          "phiếu chuyển kho sang kho tại bên gia công")
    check(sql(f"select count(*) from trade_lines where voucher_id = {t1['voucher_id']} and source_line_id is not null") == "1", "VAI theo lô tự chọn lô")
    b = balances(O1)
    check((b["VAI"]["remaining"], b["CHI"]["remaining"], b["VAI"]["to_send"]) == (85, 90, 0), "còn ở bên gia công 85 / 90")
    transfer("back", "2026-03-07", [(VAI, 86)], expect=400)
    call("DELETE", f"/trade-vouchers/{t1['voucher_id']}", expect=409)

    # ---- lần nhận 1
    def rline(ol, qty, fee=None, mats=None, lot=None):
        return {"order_line_id": ol, "quantity": qty, "fee_amount": fee, "lot_no": lot, "expiry_date": None, "serials": None, "bin_id": None,
                "materials": None if mats is None else [{"material_id": m, "quantity": q} for m, q in mats]}
    LA, LQ = d["lines"][0]["id"], d["lines"][1]["id"]
    st.update(la=LA, lq=LQ); save()
    costs = [{"description": "Van chuyen", "account": "331", "partner_id": GC, "amount": 100_000}]
    call("POST", f"/subcontract/orders/{O1}/receipts", {"date": "2026-03-10", "warehouse_id": None, "note": None, "post": True,
                                                        "lines": [rline(LA, 45)]}, expect=400)
    call("POST", f"/subcontract/orders/{O1}/receipts", {"date": "2026-03-10", "warehouse_id": None, "note": None, "post": True,
                                                        "lines": [rline(LQ, 10, mats=[(VAI, 100)])]}, expect=400)
    call("POST", f"/subcontract/orders/{O1}/receipts", {"date": "2026-03-10", "warehouse_id": KGC, "note": None, "post": True,
                                                        "lines": [rline(LA, 1)]}, expect=400)
    r1 = call("POST", f"/subcontract/orders/{O1}/receipts", {"date": "2026-03-10", "warehouse_id": None, "note": "Lan 1", "post": True,
                                                             "lines": [rline(LA, 20), rline(LQ, 10, fee=260_000, mats=[(VAI, 12.5)])], "costs": costs})
    st["r1"] = r1["id"]; save()
    check((r1["material_value"], r1["fee"], r1["extra"], r1["total"]) == (2_213_000, 860_000, 100_000, 3_173_000),
          f"lần nhận 1: NVL / phí / chi phí / tổng {r1['material_value']}/{r1['fee']}/{r1['extra']}/{r1['total']}")
    check(r1["warning"] is None, "đơn giá nhập khớp đúng tổng")
    nk = sql(f"select string_agg(quantity::int || '@' || unit_price::numeric(18,2) || ':' || coalesce(lot_no, '-'), ',' order by line_no) from trade_lines where voucher_id = {r1['in_voucher_id']}")
    check(nk.startswith("20@112960.05:") and nk.split(",")[1] == "10@91379.90:-" and nk.split(",")[0].split(":")[1] != "-",
          f"phiếu nhập AO 20 × 112.960,05 (lô tự sinh), QUAN 10 × 91.379,90 — chi phí 100.000 chia theo NVL + phí 71.201 / 28.799 ({nk})")
    check(ledger(r1["fee_voucher_id"]) == "154:860000:0,331:0:860000", f"hoá đơn phí Nợ 154 / Có 331 chưa thuế {ledger(r1['fee_voucher_id'])}")
    check(sql(f"select invoice_later from vouchers where id = {r1['fee_voucher_id']}") == "t", "hoá đơn phí đánh dấu chưa nhận hoá đơn")
    check(ledger(r1["out_voucher_id"]) == "152:0:2213000,154:2213000:0", f"phiếu xuất NVL tiêu hao Nợ 154 {ledger(r1['out_voucher_id'])}")
    check(ledger(r1["cost_voucher_id"]) == "154:100000:0,331:0:100000", "phiếu kế toán chi phí khác Nợ 154 / Có 331")
    check(bal("154") == 0, "TK 154 tự cân sau lần nhận")
    rd = call("GET", f"/subcontract/receipts/{r1['id']}")
    check([(c["account"], c["amount"]) for c in rd["costs"]] == [("331", 100_000)] and len(rd["materials"]) == 3 and rd["lines"][1]["fee_amount"] == 260_000,
          "chi tiết lần nhận: chi phí khác, NVL tiêu hao, phí")
    b = balances(O1)
    check((b["VAI"]["consumed"], b["VAI"]["remaining"], b["CHI"]["consumed"], b["CHI"]["remaining"]) == (42.5, 42.5, 44, 46), "tiêu hao / còn lại sau lần nhận 1")
    call("DELETE", f"/trade-vouchers/{r1['in_voucher_id']}", expect=409)
    call("DELETE", f"/trade-vouchers/{r1['fee_voucher_id']}", expect=409)
    call("DELETE", f"/vouchers/{r1['cost_voucher_id']}", expect=409)
    call("POST", f"/trade-vouchers/{r1['out_voucher_id']}/unpost", expect=(400, 404, 405, 409))

    # ---- nhận hoá đơn phí gia công (117) → chặn xoá lần nhận
    pend = [p for p in call("GET", f"/invoice-receipts/pending?partnerId={GC}") if p["id"] == r1["fee_voucher_id"]]
    check(len(pend) == 1 and pend[0]["net"] == 860_000, "hoá đơn phí chờ hoá đơn")
    ir = call("POST", "/invoice-receipts", {"partner_id": GC, "date": "2026-03-15", "invoice_series": "1C26TGC", "invoice_no": "0000081", "invoice_date": "2026-03-14",
                                            "description": None, "items": [{"purchase_id": r1["fee_voucher_id"], "rate": 10, "base": 860_000, "vat": 86_000}]})
    call("DELETE", f"/subcontract/receipts/{r1['id']}", expect=409)
    call("DELETE", f"/invoice-receipts/{ir['id']}")
    ir = call("POST", "/invoice-receipts", {"partner_id": GC, "date": "2026-03-15", "invoice_series": "1C26TGC", "invoice_no": "0000081", "invoice_date": "2026-03-14",
                                            "description": None, "items": [{"purchase_id": r1["fee_voucher_id"], "rate": 10, "base": 860_000, "vat": 86_000}]})
    st["ir"] = ir["id"]; save()

    # ---- lần nhận 2 + sửa (phí thực tế khác, lô ghi tay)
    r2 = call("POST", f"/subcontract/orders/{O1}/receipts", {"date": "2026-03-20", "warehouse_id": None, "note": "Lan 2", "post": True,
                                                             "lines": [rline(LA, 20, lot="AO-L2"), rline(LQ, 10)]})
    check(r2["receipt_no"] == 2 and r2["fee"] == 850_000, f"lần nhận 2 phí theo đơn giá 600.000 + 250.000 ({r2['fee']})")
    r2b = call("PUT", f"/subcontract/receipts/{r2['id']}", {"date": "2026-03-20", "warehouse_id": None, "note": "Lan 2 (sua phi)", "post": True,
                                                            "lines": [rline(LA, 20, lot="AO-L2"), rline(LQ, 10, fee=240_000)]})
    check(r2b["id"] == r2["id"] and r2b["receipt_no"] == 2 and r2b["fee"] == 840_000, "sửa lần nhận: giữ số lần nhận, phí 840.000")
    check(sql(f"select count(*) from vouchers where id in ({r2['in_voucher_id']}, {r2['fee_voucher_id']}, {r2['out_voucher_id']})") == "0", "chứng từ cũ của lần nhận đã xoá")
    check(vsum(r2b["fee_voucher_id"], "net_vnd") == 840_000, "hoá đơn phí theo phí sửa")
    st["r2"] = r2b["id"]; save()
    check(sql(f"select lot_no from trade_lines where voucher_id = {r2b['in_voucher_id']} and line_no = 1") == "AO-L2", "lô thành phẩm ghi tay")
    b = balances(O1)
    check((b["VAI"]["remaining"], b["CHI"]["remaining"]) == (0.5, 2), f"còn ở bên gia công VAI 0,5 / CHI 2 ({b['VAI']['remaining']}, {b['CHI']['remaining']})")
    todo = {t["key"]: t for t in call("GET", "/todo")["items"]}
    check("subcontract-settle" in todo, "việc cần làm: lệnh đã nhận đủ chưa quyết toán")

    # ---- tính lại giá xuất kho: giá bình quân VAI đổi → phiếu nhập thành phẩm đồng bộ
    tv("MH", "2026-03-03", NCC, [{"item": VAI, "qty": 20, "price": 60_000, "lot": "V-0303"}])
    rc = call("POST", "/inventory/recalc-cost", {"from": "2026-03-01", "to": "2026-03-31"})
    for rid in (r1["id"], st["r2"]):
        r = {"id": rid, **{k: int(v) if v else None for k, v in zip(["out_voucher_id", "in_voucher_id", "fee_voucher_id"],
             sql(f"select coalesce(out_voucher_id::text, ''), in_voucher_id, coalesce(fee_voucher_id::text, '') from subcontract_receipts where id = {rid}").split("|"))}}
        mat, fee, extra, val = receipt_ok(r)
        check(abs(mat + fee + extra - val) <= 1, f"lần nhận {rid}: phiếu nhập {val:,.0f} = NVL {mat:,.0f} + phí {fee:,.0f} + chi phí {extra:,.0f} sau tính lại giá")
    check(abs(bal("154")) <= 2, f"TK 154 cân sau tính lại giá ({bal('154')})")

    # ---- nhận lại NVL, quyết toán
    transfer("back", "2026-03-22", [(CHI, 1)])
    def settle(lines, expect=200, wh="x", dt="2026-03-25"):
        return call("POST", f"/subcontract/orders/{O1}/settle", {"date": dt, "note": "Quyet toan", "return_warehouse_id": st["wh"] if wh == "x" else wh, "post": True,
                                                                  "lines": [{"material_id": m, "treatment": t, "quantity": q} for m, t, q in lines]}, expect=expect)
    settle([(VAI, "cost", 0.5)], expect=400)
    settle([(VAI, "cost", 0.5), (CHI, "claim", 2)], expect=400)
    settle([(VAI, "lost", 0.5), (CHI, "claim", 1)], expect=400)
    settle([(VAI, "cost", 0.3), (VAI, "return", 0.2), (CHI, "claim", 1)], wh=None, expect=400)
    settle([(VAI, "cost", 0.5), (CHI, "claim", 1)], dt="2026-03-21", expect=400)
    before = nk_value(r1["in_voucher_id"]) + nk_value(sql(f"select in_voucher_id from subcontract_receipts where id = {st['r2']}"))
    s1 = settle([(VAI, "cost", 0.3), (VAI, "return", 0.2), (CHI, "claim", 1)])
    check(all(s1[k] for k in ("return_voucher_id", "claim_voucher_id", "out_voucher_id", "cost_voucher_id")), "quyết toán lập CK + XK bồi thường + XK hao hụt + CP")
    check(ledger(s1["claim_voucher_id"]) == "1388:2000:0,152:0:2000", f"bắt bồi thường Nợ 1388 / Có 152 {ledger(s1['claim_voucher_id'])}")
    xc = vsum(s1["out_voucher_id"])
    cp = float(sql(f"select coalesce(sum(amount), 0) from trade_costs where voucher_id = {s1['cost_voucher_id']}"))
    check(cp == round(xc) and cp > 0, f"chứng từ chi phí mua = giá trị NVL hao hụt ({cp:,.0f} / {xc:,.0f})")
    check(abs(bal("154")) <= 2, f"TK 154 cân sau quyết toán ({bal('154')})")
    check(sql(f"select status from subcontract_orders where id = {O1}") == "closed", "lệnh đóng")
    check(all(v["remaining"] == 0 for v in balances(O1).values()), "không còn NVL ở bên gia công của lệnh")
    call("POST", f"/subcontract/orders/{O1}/receipts", {"date": "2026-03-26", "warehouse_id": None, "note": None, "post": True, "lines": [rline(LA, 1)]}, expect=400)
    call("DELETE", f"/subcontract/receipts/{st['r2']}", expect=400)
    call("DELETE", f"/trade-vouchers/{s1['cost_voucher_id']}", expect=409)
    call("DELETE", f"/subcontract/orders/{O1}/settle")
    check(sql(f"select status from subcontract_orders where id = {O1}") == "open", "huỷ quyết toán → mở lại lệnh")
    check(sql(f"select count(*) from vouchers where id in ({s1['return_voucher_id']}, {s1['claim_voucher_id']}, {s1['out_voucher_id']}, {s1['cost_voucher_id']})") == "0",
          "chứng từ quyết toán đã xoá")
    s1 = settle([(VAI, "cost", 0.3), (VAI, "return", 0.2), (CHI, "claim", 1)])
    st["s1"] = s1; save()
    rc = call("POST", "/inventory/recalc-cost", {"from": "2026-03-01", "to": "2026-03-31"})
    cp = float(sql(f"select coalesce(sum(amount), 0) from trade_costs where voucher_id = {s1['cost_voucher_id']}"))
    check(cp == round(vsum(s1["out_voucher_id"])), "chứng từ chi phí mua đồng bộ sau tính lại giá")

    # ---- đối chiếu NVL tại bên gia công
    bl = call("GET", "/subcontract/balances?date=2026-03-31")
    check(bl["orders"] == [] and all(abs(w["difference"]) < 1e-9 for w in bl["warehouses"]), "đối chiếu: không còn NVL tại bên gia công, khớp sổ kho")
    bl = call("GET", "/subcontract/balances?date=2026-03-08")
    check({(x["item_code"], x["remaining"]) for x in bl["orders"]} == {("VAI", 85), ("CHI", 90)}, "đối chiếu tới 08/03: 85 VAI / 90 CHI")
    check({(x["item_code"], x["book_quantity"], x["difference"]) for x in bl["warehouses"]} == {("VAI", 85, 0), ("CHI", 90, 0)}, "tồn sổ kho tại bên gia công khớp lệnh")

    # ---- truy xuất lô
    ao_lot = sql(f"select lot_no from trade_lines where voucher_id = {r1['in_voucher_id']} and line_no = 1")
    tb = call("GET", f"/lots/trace?itemId={AO}&lot={urllib.parse.quote(ao_lot)}&direction=backward")
    check(any(l["kind"] == "subcontract" for l in tb["links"]), "truy ngược thành phẩm: liên kết gia công ngoài")
    check(any(n.get("lot") == "V-0302" or n.get("lot_no") == "V-0302" for n in tb["nodes"]), "truy ngược ra lô vải V-0302")
    tf = call("GET", f"/lots/trace?itemId={VAI}&lot=V-0302&direction=forward")
    check(any(u["kind"] == "subcontract" for u in tf["uses"]), "truy xuôi lô vải: xuất gia công ngoài")
    check(any(n.get("item_code") == "AO" for n in tf["nodes"]), "truy xuôi lô vải ra thành phẩm áo")

    # ---- lệnh 2: kho TK 154, huỷ / mở lại / xoá, quá hạn
    o2 = call("POST", "/subcontract/orders", order_body("2026-03-25", [dict(L_QUAN, quantity=5)], wh=KGC2, due="2026-03-28"))
    O2 = o2["id"]; st["o2"] = O2; save()
    check(o2["order_no"] == "GC2603-0002", "số lệnh 2")
    call("POST", f"/subcontract/orders/{O2}/transfers", {"direction": "out", "date": "2026-03-26", "warehouse_id": st["wh"], "note": None, "post": True,
                                                          "lines": [{"item_id": VAI, "quantity": 6}]})
    w154 = bal("154")
    check(w154 > 0, f"kho tại bên gia công TK 154: NVL giao ghi Nợ 154 ({w154:,.0f})")
    call("POST", f"/subcontract/orders/{O2}/cancel", {"reason": "Doi xuong"}, expect=400)
    call("DELETE", f"/subcontract/orders/{O2}", expect=400)
    warehouse("KGC2", "Kho tai xuong may A (TK 154)", partner=GC, sub=False, acc="154", wid=KGC2, expect=400)
    tr = call("GET", f"/subcontract/orders/{O2}")["transfers"][0]
    call("DELETE", f"/subcontract/transfers/{tr['id']}")
    call("POST", f"/subcontract/orders/{O2}/cancel", {"reason": None}, expect=400)
    call("POST", f"/subcontract/orders/{O2}/cancel", {"reason": "Doi xuong"})
    call("PUT", f"/subcontract/orders/{O2}", order_body("2026-03-25", [dict(L_QUAN, quantity=6)], wh=KGC2), expect=400)
    call("POST", f"/subcontract/orders/{O2}/reopen", {})
    d2 = call("GET", f"/subcontract/orders/{O2}")
    call("PUT", f"/subcontract/orders/{O2}", order_body("2026-03-25", [dict(L_QUAN, id=d2["lines"][0]["id"], quantity=6)], wh=KGC2, due="2026-03-28"))
    check(call("GET", f"/subcontract/orders/{O2}")["lines"][0]["quantity"] == 6, "sửa lệnh")
    todo = {t["key"]: t for t in call("GET", "/todo")["items"]}
    check("subcontract-late" in todo, "việc cần làm: lệnh quá ngày phải trả")
    lst = call("GET", "/subcontract/orders?status=open")
    check([x["order_no"] for x in lst] == ["GC2603-0002"] and lst[0]["overdue"], "danh sách lệnh đang mở, quá hạn")
    o3 = call("POST", "/subcontract/orders", order_body("2026-03-27", [L_QUAN]))
    call("DELETE", f"/subcontract/orders/{o3['id']}")
    check(sql(f"select count(*) from audit_log where company_id = {cid} and entity = 'subcontract-order'") >= "10", "nhật ký")

    # ---- serial, hạn dùng, vị trí (giao, nhận lại, nhận thành phẩm, quyết toán)
    CHIP = call("POST", "/items", dict(base, code="CHIP", name="Bo mach", unit="Cai", track_serial=True))["id"]
    KIT = call("POST", "/items", dict(base, code="KIT", name="Bo kit", unit="Cai", item_type="finished", track_expiry=True))["id"]
    S = [f"S{k}" for k in range(1, 9)]
    tv("MH", "2026-03-02", NCC, [{"item": CHIP, "qty": 8, "price": 100_000, "serials": S}])
    A1 = call("POST", "/warehouse-bins", {"warehouse_id": st["wh"], "code": "A1", "name": "Ke A1", "note": None, "is_active": True})["id"]
    L_KIT = {"id": None, "item_id": KIT, "quantity": 4, "fee_price": 10_000, "note": None, "materials": [{"material_id": CHIP, "per_unit": 1}]}
    O4 = call("POST", "/subcontract/orders", order_body("2026-03-05", [L_KIT]))["id"]
    st["o4"] = O4; save()
    LK = call("GET", f"/subcontract/orders/{O4}")["lines"][0]["id"]

    def tr4(direction, dt, serials, expect=200, **kw):
        return call("POST", f"/subcontract/orders/{O4}/transfers", {"direction": direction, "date": dt, "warehouse_id": st["wh"], "note": None, "post": True,
                    "lines": [dict({"item_id": CHIP, "quantity": kw.pop("qty", len(serials)), "serials": serials}, **kw)]}, expect=expect)

    def at(wh):
        return sql(f"select string_agg(serial_no, ',' order by serial_no) from (select distinct on (s.id) s.serial_no, case when v.voucher_type = 'CK' then t.to_warehouse_id "
                   f"when v.voucher_type = 'XK' then 0 else t.warehouse_id end as wh from serials s join trade_line_serials m on m.serial_id = s.id join trade_lines t on t.id = m.trade_line_id "
                   f"join vouchers v on v.id = t.voucher_id where s.item_id = {CHIP} order by s.id, v.posting_date desc, v.id desc) x where wh = {wh}")

    tr4("out", "2026-03-06", [], qty=6, expect=400)
    tr4("out", "2026-03-06", S[:6])
    check(at(KGC) == "S1,S2,S3,S4,S5,S6", f"giao 6 serial sang kho tại bên gia công ({at(KGC)})")
    tr4("back", "2026-03-07", ["S6"], to_bin_id=999999999, expect=400)
    back = tr4("back", "2026-03-07", ["S6"], to_bin_id=A1)
    check(sql(f"select to_bin_id from trade_lines where voucher_id = {back['voucher_id']}") == str(A1) and at(KGC) == "S1,S2,S3,S4,S5", "nhận lại S6 để vào vị trí A1")

    def kit(serials, expiry="2027-03-01", expect=200, rid=None):
        b = {"date": "2026-03-10", "warehouse_id": None, "note": None, "post": True,
             "lines": [{"order_line_id": LK, "quantity": 2, "fee_amount": None, "lot_no": None, "expiry_date": expiry, "serials": None, "bin_id": A1,
                        "materials": [{"material_id": CHIP, "quantity": 2, "serials": serials}]}]}
        return call("PUT" if rid else "POST", f"/subcontract/receipts/{rid}" if rid else f"/subcontract/orders/{O4}/receipts", b, expect=expect)
    kit([], expect=400)
    kit(["S1", "S8"], expect=400)
    rk = kit(["S1", "S2"])
    g = call("GET", f"/subcontract/receipts/{rk['id']}")
    check((g["lines"][0]["expiry_date"][:10], g["lines"][0]["bin_id"], [m["serials"] for m in g["materials"]]) == ("2027-03-01", A1, [["S1", "S2"]]), "lần nhận giữ hạn dùng, vị trí, serial NVL")
    kit(["S1", "S3"], rid=rk["id"])
    check(at(KGC) == "S2,S4,S5", f"sửa lần nhận đổi serial tiêu hao ({at(KGC)})")

    def settle4(lines, expect=200):
        return call("POST", f"/subcontract/orders/{O4}/settle", {"date": "2026-03-20", "note": None, "return_warehouse_id": st["wh"], "post": True,
                    "lines": [dict({"material_id": CHIP, "treatment": t, "quantity": len(s)}, serials=s if send else None, to_bin_id=b) for t, s, b, send in lines]}, expect=expect)
    settle4([("return", ["S2", "S4", "S5"], None, False)], expect=400)
    settle4([("return", ["S2", "S4"], None, True), ("claim", ["S5"], A1, True)], expect=400)
    s4 = settle4([("return", ["S2"], A1, True), ("claim", ["S4"], None, True), ("cost", ["S5"], None, True)])
    check(sql(f"select to_bin_id from trade_lines where voucher_id = {s4['return_voucher_id']}") == str(A1) and at(KGC) == "" and at(st["wh"]) == "S2,S6,S7,S8",
          f"quyết toán theo serial: S2 về kho vị trí A1, S4 bồi thường, S5 vào giá thành ({at(st['wh'])})")
    call("DELETE", f"/subcontract/orders/{O4}/settle")
    check(at(KGC) == "S2,S4,S5", "huỷ quyết toán: serial trở lại bên gia công")
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from invoice_receipts where company_id = {cid}; update vouchers set subcontract_order_id = null where company_id = {cid}; "
                  f"delete from subcontract_settlements where order_id in (select id from subcontract_orders where company_id = {cid}); "
                  f"delete from subcontract_receipts where order_id in (select id from subcontract_orders where company_id = {cid}); "
                  f"delete from subcontract_transfers where order_id in (select id from subcontract_orders where company_id = {cid}); "
                  f"delete from qc_inspections where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from subcontract_orders where company_id = {cid}; "
                  f"delete from item_boms where company_id = {cid}; delete from warehouse_bins where company_id = {cid}; delete from items where company_id = {cid}; delete from warehouses where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
