# Thử live (160): bảo trì thiết bị nội bộ — tuỳ chọn TK (tập hợp sửa chữa lớn, chi phí trả trước), kế hoạch theo thời gian + chỉ số sử dụng (đến hạn /
# sắp đến hạn / đã lập lệnh, mốc kế tiếp từ lần hoàn thành), số đọc chỉ số (không giảm, không trùng ngày), lệnh từ kế hoạch (một lệnh mở / kế hoạch),
# chứng từ gắn lệnh (phiếu xuất vật tư ghi Nợ TK tập hợp, hoá đơn mua dịch vụ, phiếu chi), dòng chi phí khác, dừng máy, hoàn thành theo loại:
# thường xuyên (chi phí), sửa chữa lớn (kết chuyển chi phí / chi phí trả trước phân bổ nhiều kỳ), nâng cấp (tăng nguyên giá, khấu hao lại);
# khoá chứng từ gắn lệnh đã hoàn thành và phiếu hoàn thành, huỷ hoàn thành (chặn khi đã khấu hao / phân bổ), huỷ / mở lại / xoá lệnh,
# việc cần làm, tổng hợp theo tài sản, chặn xoá tài sản đã có bảo trì.
# Chạy: python -I tests/live/t207.py run | clean (run để lại dữ liệu cho ui/erp-207-shot.js).
import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state207.json")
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
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:260] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def tv(t, d, partner, lines, expect=200, header=None, mo=None, post=True):
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": partner, "partner_name": None, "partner_address": None,
         "contact_person": None, "description": f"{t} {d}", "header_account": header, "invoice_series": None, "invoice_no": None, "invoice_date": None,
         "due_date": None, "order_id": None, "attachments_count": 0, "post": post, "currency": "VND", "exchange_rate": 1, "maintenance_order_id": mo,
         "lines": [{"item_id": l["item"], "warehouse_id": st["wh"], "to_warehouse_id": None, "description": None,
                    "vat_rate": l.get("vat", 10), "discount_rate": None, "discount_amount": None, "account": l.get("account"), "job_id": None,
                    "quantity": l["qty"], "unit_price": l.get("price"), "order_line_id": None, "source_line_id": None,
                    "source_opening_id": None, "lot_no": None, "expiry_date": None} for l in lines]}
    r = call("POST", "/trade-vouchers", b, expect=expect)
    return (r or {}).get("id") if expect == 200 else r


def gv(t, d, debit, credit, amount, expect=200, mo=None, post=True, partner=None):
    r = call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": partner,
                                   "partner_name": None, "partner_address": None, "contact_person": None, "description": f"{t} bao tri",
                                   "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": "1111" if t == "PC" else None,
                                   "attachments_count": 0, "post": post, "maintenance_order_id": mo,
                                   "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": "Chi phi bao tri",
                                              "partner_id": partner, "job_id": None, "vat_rate": None, "vat_base": None}]}, expect=expect)
    return (r or {}).get("id") if expect == 200 else r


def asset(code, name, cost, start, months, kind="fixed"):
    return {"kind": kind, "code": code, "name": name, "category": "May moc", "asset_account": "2112" if kind == "fixed" else "242",
            "dep_account": "2141" if kind == "fixed" else "242", "expense_account": "6274" if kind == "fixed" else "6273", "department": "Xuong",
            "job_id": None, "original_cost": cost, "start_date": start, "months": months, "accumulated_opening": 0, "disposal_date": None, "note": None,
            "prorate_by_day": False}


def order(asset_id, d, kind=None, plan=None, desc="Bao duong dinh ky", expense="6277", costs=None, est=0, down=None, planned=None, expect=200):
    return call("POST", "/maintenance/orders", {"asset_id": asset_id, "plan_id": plan, "kind": kind, "order_date": d, "description": desc, "planned_date": planned,
                                                "estimate": est, "expense_account": expense, "job_id": None, "performer": "To bao tri",
                                                "downtime_start": down, "downtime_end": None, "costs": costs or []}, expect=expect)


def complete(oid, d, expect=200, **kw):
    b = {"completed_date": d, "completed_meter": None, "result_note": "Hoan thanh", "downtime_end": None, "treatment": None, "prepaid_months": None,
         "prepaid_code": None, "remaining_months": None}
    b.update(kw)
    return call("POST", f"/maintenance/orders/{oid}/complete", b, expect=expect)


def plan(asset_id, code, expect=200, **kw):
    b = {"code": code, "name": f"Ke hoach {code}", "asset_id": asset_id, "kind": "routine", "interval_days": None, "interval_months": None, "meter_unit": None,
         "meter_interval": None, "warn_days": 0, "warn_meter": 0, "start_date": "2026-01-01", "start_meter": None, "task": "Thay dau, ve sinh", "estimate": 0,
         "is_active": True}
    b.update(kw)
    r = call("POST", "/maintenance/plans", b, expect=expect)
    return (r or {}).get("id") if expect == 200 else r


def find_plan(pid, d):
    return next(p for p in call("GET", f"/maintenance/plans?date={d}") if p["id"] == pid)


def ledger(vid):
    return sql(f"select string_agg(account || ':' || debit::bigint || ':' || credit::bigint, ',' order by account, debit) from ledger_entries where voucher_id = {vid}")


def bal(acc):
    return float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {st['cid']} and account like '{acc}%'"))


def dep(m, undo=False, job="depreciation"):
    call("POST", "/period-end/undo" if undo else "/period-end/run", {"job": job, "year": 2026, "month": m})


if step == "run":
    cid = call("POST", "/companies", {"code": "T207", "name": "Don vi thu bao tri", "tax_code": "0109999207", "address": "1 Duong May", "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    st["wh"] = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    NCC = call("POST", "/partners", {"code": "NCC01", "name": "Xuong sua chua", "is_customer": False, "is_supplier": True, "is_active": True,
                                     "tax_code": None, "address": "2 Duong Sua"})["id"]
    base = {"unit": "Cái", "item_type": "material", "vat_rate": 10, "is_active": True, "cost_method": "average"}
    VT = call("POST", "/items", dict(base, code="VT", name="Dau may"))["id"]
    SV = call("POST", "/items", dict(base, code="SV", name="Dich vu sua chua", item_type="service"))["id"]
    tv("MH", "2026-01-05", NCC, [{"item": VT, "qty": 10, "price": 100_000}])
    TS = call("POST", "/assets", asset("TS1", "May ep", 120_000_000, "2026-01-01", 60))["id"]
    CC = call("POST", "/assets", asset("CC1", "May khoan cam tay", 2_400_000, "2026-01-01", 12, kind="tool"))["id"]
    st.update(ts=TS, cc=CC); save()

    # ---- tuỳ chọn
    s = call("GET", "/maintenance/settings")
    check((s["wip_account"], s["prepaid_account"]) == ("2413", "242"), "TK mặc định 2413 / 242")
    call("PUT", "/maintenance/settings", {"wip_account": "241", "prepaid_account": "242"}, expect=400)
    call("PUT", "/maintenance/settings", {"wip_account": "242", "prepaid_account": "242"}, expect=400)
    call("PUT", "/maintenance/settings", {"wip_account": "2413", "prepaid_account": "242"})

    # ---- kế hoạch
    plan(TS, "X1", expect=400, interval_days=30, interval_months=1)
    plan(TS, "X2", expect=400, meter_interval=500)
    plan(TS, "X3", expect=400, meter_unit="gio may", meter_interval=500)
    plan(TS, "X4", expect=400)
    plan(CC, "X5", expect=400, kind="major", interval_months=12)
    P1 = plan(TS, "KH01", interval_months=3, meter_unit="giờ máy", meter_interval=500, warn_days=15, warn_meter=50, start_meter=0, estimate=1_500_000)
    plan(TS, "KH01", expect=409, interval_months=3)
    p = find_plan(P1, "2026-02-01")
    check((p["state"], p["next_date"][:10], p["next_meter"]) == ("unknown", "2026-04-01", 500) or p["state"] == "ok", f"kế hoạch chưa có chỉ số: {p['state']}")
    check(p["next_date"][:10] == "2026-04-01" and p["next_meter"] == 500, "mốc kế tiếp từ ngày / chỉ số bắt đầu")

    # ---- chỉ số sử dụng
    def meter(d, v, expect=200):
        return call("POST", "/maintenance/meters", {"asset_id": TS, "unit": "giờ máy", "reading_date": d, "value": v, "note": None}, expect=expect)
    meter("2026-02-01", 200)
    m2 = meter("2026-03-01", 460)["id"]
    meter("2026-02-15", 100, expect=400)
    meter("2026-02-15", 500, expect=400)
    meter("2026-03-01", 470, expect=409)
    p = find_plan(P1, "2026-03-02")
    check((p["state"], p["current_meter"], p["meter_left"]) == ("due", 460, 40), f"còn 40 giờ ≤ báo trước 50 → sắp đến hạn ({p['state']}, {p['meter_left']})")
    meter("2026-03-10", 520)
    check(find_plan(P1, "2026-03-10")["state"] == "overdue", "vượt chỉ số 500 → quá hạn")
    check(find_plan(P1, "2026-03-31")["state"] == "overdue", "vẫn quá hạn theo chỉ số dù chưa đến ngày")
    rows = call("GET", f"/maintenance/meters?assetId={TS}")
    check([r["used"] for r in rows] == [60, 260, None], f"số dùng giữa hai lần đọc {[r['used'] for r in rows]}")
    P2 = plan(CC, "KH02", interval_days=30, start_date="2025-12-01")
    check(find_plan(P2, "2026-03-10")["state"] == "overdue", "kế hoạch CCDC theo ngày quá hạn")

    # ---- lệnh thường xuyên từ kế hoạch
    order(CC, "2026-03-10", kind="upgrade", expect=400)
    order(TS, "2026-03-10", plan=P2, expect=400)
    o1 = order(TS, "2026-03-10", plan=P1, est=1_500_000, down="2026-03-11T08:00:00",
               costs=[{"description": "Nhan cong noi bo", "credit_account": "3341", "partner_id": None, "amount": 400_000}])
    O1 = o1["id"]
    check(o1["order_no"] == "BT2603-0001", f"số lệnh {o1['order_no']}")
    order(TS, "2026-03-10", plan=P1, expect=409)
    order(TS, "2026-03-10", costs=[{"description": "x", "credit_account": "6277", "partner_id": None, "amount": 1}], expect=400)
    order(TS, "2026-03-10", costs=[{"description": "x", "credit_account": "3341", "partner_id": None, "amount": 0}], expect=400)
    check(find_plan(P1, "2026-03-10")["state"] == "ordered", "kế hoạch đã lập lệnh")
    tv("XK", "2026-03-11", None, [{"item": VT, "qty": 2}], header="6274", mo=O1, expect=400)
    tv("HD", "2026-03-11", None, [{"item": VT, "qty": 1, "price": 1}], mo=O1, expect=400)
    xk1 = tv("XK", "2026-03-11", None, [{"item": VT, "qty": 2}], header="6277", mo=O1)
    pc1 = gv("PC", "2026-03-11", "6277", "1111", 300_000, mo=O1)
    gv("PC", "2026-03-11", "6278", "1111", 300_000, mo=O1, expect=400)
    draft = gv("PK", "2026-03-11", "6277", "3341", 50_000, mo=O1, post=False)
    d = call("GET", f"/maintenance/orders/{O1}")
    check((d["order"]["linked_cost"], d["order"]["other_cost"], d["order"]["total_cost"], d["order"]["voucher_count"], d["order"]["draft_count"]) ==
          (500_000, 400_000, 900_000, 3, 1), f"chi phí lệnh {d['order']['linked_cost']}/{d['order']['total_cost']}")
    check([m["quantity"] for m in d["materials"]] == [2], "vật tư đã xuất theo lệnh")
    complete(O1, "2026-03-12", expect=400, completed_meter=530, downtime_end="2026-03-12T17:00:00")
    call("DELETE", f"/vouchers/{draft}")
    complete(O1, "2026-03-12", expect=400, downtime_end="2026-03-12T17:00:00")
    complete(O1, "2026-03-12", expect=400, completed_meter=510, downtime_end="2026-03-12T17:00:00")
    complete(O1, "2026-03-12", expect=400, completed_meter=530)
    complete(O1, "2026-03-09", expect=400, completed_meter=530, downtime_end="2026-03-12T17:00:00")
    r = complete(O1, "2026-03-12", completed_meter=530, downtime_end="2026-03-12T17:00:00")
    check(r["actual_cost"] == 900_000 and ledger(r["voucher_id"]) == "3341:0:400000,6277:400000:0", f"phiếu hoàn thành thường xuyên {ledger(r['voucher_id'])}")
    d = call("GET", f"/maintenance/orders/{O1}")["order"]
    check((d["status"], d["downtime_hours"], d["completed_meter"]) == ("done", 33, 530), f"đã hoàn thành, dừng máy {d['downtime_hours']} giờ")
    p = find_plan(P1, "2026-03-12")
    check((p["state"], p["next_date"][:10], p["next_meter"], p["last_order_no"]) == ("ok", "2026-06-12", 1030, "BT2603-0001"),
          f"mốc kế tiếp từ lần hoàn thành {p['next_date']} / {p['next_meter']}")
    call("POST", f"/trade-vouchers/{xk1}/unpost", expect=409)
    call("DELETE", f"/vouchers/{pc1}", expect=409)
    call("DELETE", f"/vouchers/{r['voucher_id']}", expect=409)
    call("POST", f"/vouchers/{r['voucher_id']}/unpost", expect=409)
    gv("PC", "2026-03-13", "6277", "1111", 1, mo=O1, expect=400)
    call("PUT", f"/maintenance/orders/{O1}", {"asset_id": TS, "plan_id": P1, "kind": None, "order_date": "2026-03-10", "description": "x", "planned_date": None,
                                              "estimate": 0, "expense_account": "6277", "job_id": None, "performer": None, "downtime_start": None,
                                              "downtime_end": None, "costs": []}, expect=409)
    call("DELETE", f"/maintenance/orders/{O1}", expect=409)
    call("POST", f"/maintenance/orders/{O1}/undo-complete")
    check(sql(f"select count(*) from vouchers where id = {r['voucher_id']}") == "0", "huỷ hoàn thành xoá phiếu hoàn thành")
    check(find_plan(P1, "2026-03-12")["state"] == "ordered", "kế hoạch trở lại có lệnh đang mở")
    call("POST", f"/trade-vouchers/{xk1}/unpost")
    call("POST", f"/trade-vouchers/{xk1}/post")
    complete(O1, "2026-03-12", completed_meter=530, downtime_end="2026-03-12T17:00:00")

    # ---- sửa chữa lớn
    order(CC, "2026-03-15", kind="major", expect=400)
    O2 = order(TS, "2026-03-15", kind="major", desc="Dai tu he thong thuy luc", est=6_000_000,
               costs=[{"description": "Nhan cong", "credit_account": "3341", "partner_id": None, "amount": 1_000_000}])["id"]
    tv("XK", "2026-03-16", None, [{"item": VT, "qty": 2}], header="6277", mo=O2, expect=400)
    tv("XK", "2026-03-16", None, [{"item": VT, "qty": 2}], header="2413", mo=O2)
    mh = tv("MH", "2026-03-18", NCC, [{"item": SV, "qty": 1, "price": 5_000_000, "account": "2413"}], mo=O2)
    tv("MH", "2026-03-18", NCC, [{"item": SV, "qty": 1, "price": 5_000_000, "account": "6277"}], mo=O2, expect=400)
    complete(O2, "2026-03-20", expect=400)
    complete(O2, "2026-03-20", expect=400, treatment="prepaid")
    r = complete(O2, "2026-03-20", treatment="prepaid", prepaid_months=12)
    check(r["actual_cost"] == 6_200_000 and ledger(r["voucher_id"]) == "2413:0:6200000,2413:1000000:0,242:6200000:0,3341:0:1000000",
          f"phiếu hoàn thành sửa chữa lớn trả trước {ledger(r['voucher_id'])}")
    check(bal("2413") == 0, "TK 2413 kết chuyển hết")
    tool = r["prepaid_asset_id"]
    check(sql(f"select code || ':' || kind || ':' || asset_account || ':' || expense_account || ':' || original_cost::bigint || ':' || months || ':' || start_date "
              f"from fixed_assets where id = {tool}") == "SCL-BT2603-0002:tool:242:6277:6200000:12:2026-03-20", "CCDC chi phí sửa chữa lớn chờ phân bổ")
    a = next(x for x in call("GET", "/assets?kind=tool") if x["id"] == tool)
    body = {k: a[k] for k in ("kind", "code", "name", "category", "asset_account", "dep_account", "expense_account", "department", "job_id", "original_cost",
                              "start_date", "months", "accumulated_opening", "disposal_date", "note", "prorate_by_day")}
    call("PUT", f"/assets/{tool}", dict(body, original_cost=7_000_000), expect=(400, 409))
    call("PUT", f"/assets/{tool}", dict(body, months=24), expect=409)
    call("PUT", f"/assets/{tool}", dict(body, name="Chi phi SCL may ep"))
    call("DELETE", f"/assets/{tool}/increase", expect=409)
    call("DELETE", f"/assets/{tool}", expect=409)
    call("DELETE", f"/vouchers/{r['voucher_id']}", expect=409)
    call("DELETE", f"/trade-vouchers/{mh}", expect=409)
    dep(1); dep(2); dep(3)
    for m in (1, 2, 3):
        dep(m, job="allocation")
    check(sql(f"select amount::bigint from depreciation_lines where asset_id = {tool} and year = 2026 and month = 3") == "516667", "phân bổ chi phí sửa chữa lớn từ tháng hoàn thành")
    call("POST", f"/maintenance/orders/{O2}/undo-complete", expect=409)
    dep(3, undo=True, job="allocation")
    call("POST", f"/maintenance/orders/{O2}/undo-complete")
    check(sql(f"select count(*) from fixed_assets where id = {tool}") == "0", "huỷ hoàn thành xoá chi phí trả trước")
    check(bal("2413") == 6_200_000 - 1_000_000, "chi phí còn trên 2413 (chứng từ gắn lệnh)")
    r = complete(O2, "2026-03-20", treatment="expense")
    check(ledger(r["voucher_id"]) == "2413:0:6200000,2413:1000000:0,3341:0:1000000,6277:6200000:0", f"kết chuyển chi phí sửa chữa lớn {ledger(r['voucher_id'])}")
    dep(3)

    # ---- nâng cấp
    O3 = order(TS, "2026-04-01", kind="upgrade", desc="Lap them bo dieu khien CNC", est=12_000_000)["id"]
    gv("PC", "2026-04-10", "2413", "1111", 12_000_000, mo=O3)
    complete(O3, "2026-04-20", expect=400)
    dep(3, undo=True)
    complete(O3, "2026-04-20", expect=400, remaining_months=48)
    dep(3)
    r = complete(O3, "2026-04-20", remaining_months=48)
    check(ledger(r["voucher_id"]) == "2112:12000000:0,2413:0:12000000", f"tăng nguyên giá {ledger(r['voucher_id'])}")
    check(sql(f"select original_cost::bigint from fixed_assets where id = {TS}") == "132000000", "nguyên giá sau nâng cấp")
    call("DELETE", f"/assets/{TS}/revalue", expect=409)
    dep(4)
    check(sql(f"select amount::bigint from depreciation_lines where asset_id = {TS} and year = 2026 and month = 4") == "2625000",
          "khấu hao lại = (132tr − 6tr) / 48 tháng")
    call("POST", f"/maintenance/orders/{O3}/undo-complete", expect=(400, 409))
    dep(4, undo=True)
    call("POST", f"/maintenance/orders/{O3}/undo-complete")
    check(sql(f"select original_cost::bigint || ':' || (select count(*) from asset_revaluations where asset_id = {TS}) from fixed_assets where id = {TS}") == "120000000:0",
          "huỷ nâng cấp trả lại nguyên giá")
    complete(O3, "2026-04-20", remaining_months=48)
    check(bal("2413") == 0, "TK 2413 về 0")

    # ---- huỷ / mở lại / xoá
    O4 = order(CC, "2026-04-02", desc="Thay choi than", planned="2026-04-05")["id"]
    call("POST", f"/maintenance/orders/{O4}/cancel", {"reason": None}, expect=400)
    call("POST", f"/maintenance/orders/{O4}/cancel", {"reason": "Thiet bi tam ngung su dung"})
    call("POST", f"/maintenance/orders/{O4}/complete", {"completed_date": "2026-04-03"}, expect=409)
    call("POST", f"/maintenance/orders/{O4}/reopen")
    O5 = order(CC, "2026-04-03", desc="Kiem tra an toan dien")["id"]
    call("DELETE", f"/maintenance/orders/{O5}")
    check(sql(f"select order_no from maintenance_orders where id = {O4}") == "BT2604-0002", "số lệnh theo tháng")

    # ---- việc cần làm, tổng hợp
    todo = {t["key"]: t for t in call("GET", "/todo")["items"]}
    check("maintenance-plans" in todo and "maintenance-orders" in todo, f"việc cần làm bảo trì {[k for k in todo if k.startswith('maint')]}")
    check("maintenance-drift" not in todo, "không có lệnh lệch chi phí")
    sm = call("GET", "/maintenance/summary?from=2026-01-01&to=2026-12-31")
    t1 = next(x for x in sm if x["asset_id"] == TS)
    check((t1["done_count"], t1["routine_cost"], t1["major_cost"], t1["upgrade_cost"], float(t1["downtime_hours"])) == (3, 900_000, 6_200_000, 12_000_000, 33.0),
          f"tổng hợp theo tài sản {t1}")
    call("DELETE", f"/assets/{CC}", expect=409)
    call("DELETE", f"/maintenance/meters/{m2}")
    st.update(o1=O1, o2=O2, o3=O3, o4=O4, p1=P1); save()
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from depreciation_lines where company_id = {cid}; "
                  f"update maintenance_orders set completion_voucher_id = null, prepaid_asset_id = null where company_id = {cid}; "
                  f"update fixed_assets set increase_voucher_id = null, disposal_voucher_id = null, maintenance_order_id = null where company_id = {cid}; "
                  f"delete from asset_revaluations where asset_id in (select id from fixed_assets where company_id = {cid}); "
                  f"delete from vouchers where company_id = {cid}; delete from maintenance_orders where company_id = {cid}; "
                  f"delete from maintenance_plans where company_id = {cid}; delete from asset_meter_readings where company_id = {cid}; "
                  f"delete from fixed_assets where company_id = {cid}; delete from items where company_id = {cid}; delete from warehouses where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
