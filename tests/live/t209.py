# Thử live (162): công đoạn sản xuất, trung tâm công việc, năng lực máy — trung tâm (kiểm thông số, ngày làm việc, máy TSCĐ gắn một trung tâm, ngày
# ngoại lệ, ngày lễ của đơn vị, giờ dừng máy bảo trì trừ năng lực), quy trình công nghệ (kiểm số máy / thứ tự / loại hàng, thời gian sản xuất, giá thành
# định mức từ đơn giá giờ → lưu giá định mức), lệnh sản xuất chụp quy trình + lập lịch lùi từ ngày phải xong (không kịp → lập tiến, trễ), dời ngày tay,
# tải theo trung tâm × ngày / tuần (quá tải, công đoạn gây tải, quá hạn dồn ngày đầu, lệnh dự kiến MRP), báo cáo công đoạn (giờ chuẩn, SL không vượt
# công đoạn trước, công đoạn cuối lập báo hoàn thành + lô, chặn báo hoàn thành tay / xoá hoàn thành của báo cáo), sửa công đoạn lệnh, kết thúc công đoạn,
# giá thành phân bổ chi phí chung theo giờ công / giờ máy thực tế, khoá tháng đã tính giá thành, MRP lấy thời gian sản xuất từ quy trình, việc cần làm.
# Chạy: python -I tests/live/t209.py run | clean (run để lại dữ liệu cho ui/erp-209-shot.js).
import json, os, subprocess, sys, urllib.parse, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state209.json")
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


def q(path, **kw):
    return path + ("?" + urllib.parse.urlencode({k: v for k, v in kw.items() if v is not None}) if kw else "")


def trade(t, d, lines, partner=None, header=None, order=None, expect=200):
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": partner, "partner_name": None, "partner_address": None,
         "contact_person": None, "description": f"{t} {d}", "header_account": header, "invoice_series": None, "invoice_no": None, "invoice_date": None,
         "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "production_order_id": order,
         "lines": [{"item_id": it, "warehouse_id": st["wh"], "to_warehouse_id": None, "description": None, "vat_rate": 10, "discount_rate": None,
                    "discount_amount": None, "account": None, "job_id": job, "quantity": qty, "unit_price": p, "order_line_id": None} for it, qty, p, job in lines]}
    r = call("POST", "/trade-vouchers", b, expect=expect)
    return r["id"] if expect == 200 else r


def gv(d, debit, credit, amount):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": None, "partner_name": None,
                                      "partner_address": None, "contact_person": None, "description": f"Chi phi {debit}", "currency": None, "exchange_rate": None,
                                      "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
                                      "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": "Chi phi chung",
                                                 "partner_id": None, "job_id": None, "vat_rate": None, "vat_base": None}]})["id"]


def wc(code, name, expect=200, wid=None, **kw):
    b = dict({"code": code, "name": name, "units": 1, "hours_per_shift": 8, "shifts": 1, "efficiency": 100, "work_days": "1111100", "queue_days": 0,
              "labor_rate": 0, "machine_rate": 0, "overhead_rate": 0, "note": None, "is_active": True, "asset_ids": [], "exceptions": []}, **kw)
    return call("PUT" if wid else "POST", f"/work-centers/{wid}" if wid else "/work-centers", b, expect=expect)


def op(seq, name, center, setup, run, crew=1, machines=1, move=0):
    return {"seq": seq, "name": name, "work_center_id": center, "setup_hours": setup, "run_hours": run, "crew": crew, "machines": machines, "move_days": move,
            "note": None}


def po(lines, d, due, job, expect=200, oid=None):
    b = {"code": None, "order_date": d, "due_date": due, "job_id": job, "warehouse_id": st["wh"], "finished_warehouse_id": st["wh"], "description": "Lenh 209",
         "lines": [{"item_id": it, "quantity": qty, "note": None} for it, qty in lines]}
    return call("PUT" if oid else "POST", f"/production-orders/{oid}" if oid else "/production-orders", b, expect=expect)


def ops_of(oid):
    return {o["seq"]: o for o in call("GET", f"/production-orders/{oid}")["operations"]}


def dates(o):
    return (o["start_date"][:10], o["end_date"][:10])


def report(op_id, d, good, scrap=0, mh=None, lh=None, expect=200, **kw):
    return call("POST", f"/production-ops/{op_id}/reports", dict({"date": d, "good": good, "scrap": scrap, "machine_hours": mh, "labor_hours": lh,
                                                                   "worker": None, "note": None}, **kw), expect=expect)


def costing_body(basis, pools):
    return {"year": 2026, "month": 3, "wip_closing": 0, "products": [], "mode": "job", "alloc_method": "coefficient", "wip_method": "manual",
            "shared_basis": basis, "pools": pools}


if step == "run":
    cid = call("POST", "/companies", {"code": "T209", "name": "Don vi thu cong doan san xuat", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    st["wh"] = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    # Ngày lễ của đơn vị: 04/03/2026.
    sql(f"insert into company_settings(company_id, holidays) values ({cid}, '{{2026-03-04}}') on conflict (company_id) do update set holidays = excluded.holidays")
    base = {"unit": "Cai", "item_type": "material", "vat_rate": 10, "is_active": True, "cost_method": "average"}
    NVL = call("POST", "/items", dict(base, code="NVL", name="Phoi thep", unit="Kg"))["id"]
    SP1 = call("POST", "/items", dict(base, code="SP1", name="Banh rang", item_type="finished", track_lot=True))["id"]
    SP2 = call("POST", "/items", dict(base, code="SP2", name="Truc", item_type="finished"))["id"]
    NCC = call("POST", "/partners", {"code": "NCC", "name": "Cong ty thep", "is_customer": False, "is_supplier": True, "is_active": True,
                                     "tax_code": None, "address": None})["id"]
    J1 = call("POST", "/jobs", {"code": "J1", "name": "Banh rang thang 3", "is_active": True})["id"]
    J2 = call("POST", "/jobs", {"code": "J2", "name": "Truc thang 3", "is_active": True})["id"]
    st.update(ncc=NCC, nvl=NVL, sp1=SP1, sp2=SP2, j1=J1, j2=J2); save()
    call("PUT", f"/boms/{SP1}", {"lines": [{"material_id": NVL, "quantity": 1, "loss_rate": 0, "note": None}]})
    asset = lambda code, kind="fixed": {"kind": kind, "code": code, "name": f"May {code}", "category": "May moc", "asset_account": "2112", "dep_account": "2141",
                                        "expense_account": "6274", "department": "Xuong", "job_id": None, "original_cost": 120_000_000, "start_date": "2026-01-01",
                                        "months": 60, "accumulated_opening": 0, "disposal_date": None, "note": None, "prorate_by_day": False}
    TS1 = call("POST", "/assets", asset("TS1"))["id"]
    TS2 = call("POST", "/assets", asset("TS2"))["id"]

    # ---- trung tâm công việc
    wc("X", "Sai ngay", work_days="0000000", expect=400)
    wc("X", "Sai ca", hours_per_shift=10, shifts=3, expect=400)
    wc("X", "Sai hieu suat", efficiency=0, expect=400)
    wc("X", "Qua nhieu may", units=1, asset_ids=[TS1, TS2], expect=400)
    CAT = wc("CAT", "To cat", units=2, labor_rate=40_000, machine_rate=60_000, overhead_rate=20_000, asset_ids=[TS1],
             exceptions=[{"day": "2026-03-07", "hours": 16, "note": "Lam them thu bay"}])["id"]
    MAY = wc("MAY", "To may", queue_days=1, labor_rate=30_000, machine_rate=10_000, overhead_rate=5_000)["id"]
    wc("CAT", "Trung ma", expect=409)
    wc("GIA", "Gia cong", asset_ids=[TS1], expect=400)   # TS1 đã gắn CAT
    st.update(cat=CAT, may=MAY, ts1=TS1); save()
    # Lệnh bảo trì TS1 dừng máy 08:00–12:00 ngày 03/03 → CAT mất 4 giờ.
    mo = call("POST", "/maintenance/orders", {"asset_id": TS1, "plan_id": None, "kind": None, "order_date": "2026-03-03", "description": "Thay dao cat",
                                              "planned_date": None, "estimate": 0, "expense_account": "6277", "job_id": None, "performer": "To bao tri",
                                              "downtime_start": "2026-03-03T08:00:00", "downtime_end": None, "costs": []})["id"]
    sql(f"update maintenance_orders set downtime_end = '2026-03-03 12:00' where id = {mo}")
    cal = {d["day"][:10]: d for d in call("GET", q(f"/work-centers/{CAT}/calendar", **{"from": "2026-03-02", "to": "2026-03-08"}))["days"]}
    check((cal["2026-03-02"]["capacity"], cal["2026-03-03"]["capacity"], cal["2026-03-04"]["capacity"], cal["2026-03-07"]["capacity"], cal["2026-03-08"]["capacity"])
          == (16, 12, 0, 16, 0), f"lịch CAT: 16 / dừng máy 12 / lễ 0 / thứ bảy làm thêm 16 / chủ nhật 0 ({[cal[k]['capacity'] for k in sorted(cal)]})")
    check(cal["2026-03-03"]["downtime"] == 4 and cal["2026-03-07"]["exception"], "giờ dừng máy 4, ngày ngoại lệ")
    lst = {w["code"]: w for w in call("GET", "/work-centers")}
    check(lst["CAT"]["daily_hours"] == 16 and lst["CAT"]["assets"] == "TS1", "danh sách trung tâm: năng lực / ngày, máy gắn")

    # ---- quy trình công nghệ
    call("PUT", f"/routings/{NVL}", {"operations": [op(10, "Cat", CAT, 1, 0.1)]}, expect=400)              # NVL không có quy trình
    call("PUT", f"/routings/{SP1}", {"operations": [op(10, "Cat", CAT, 1, 0.1, machines=3)]}, expect=400)  # CAT chỉ 2 máy
    call("PUT", f"/routings/{SP1}", {"operations": [op(10, "Cat", CAT, 1, 0.1), op(10, "May", MAY, 1, 0.2)]}, expect=400)
    call("PUT", f"/routings/{SP1}", {"operations": [op(10, "Cat", CAT, 0, 0)]}, expect=400)
    call("PUT", f"/routings/{SP1}", {"operations": [op(10, "Cat phoi", CAT, 2, 0.1, crew=2), op(20, "Gia cong rang", MAY, 1, 0.2)]})
    call("PUT", f"/routings/{SP2}", {"operations": [op(10, "Tien truc", CAT, 1, 0.05, machines=2)]})
    rl = {r["item_code"]: r for r in call("GET", "/routings")}
    check(rl["SP1"]["operations"] == 2 and rl["SP1"]["centers"] == "CAT, MAY", "danh sách quy trình")
    lt = call("GET", q(f"/routings/{SP1}/lead-time", quantity=100, due="2026-03-13", start="2026-03-02"))
    check((lt["start"][:10], lt["end"][:10], lt["late"]) == ("2026-03-07", "2026-03-13", False),
          f"thời gian sản xuất 100 SP1: bắt đầu thứ bảy làm thêm 07/03, xong 13/03 ({lt['start'][:10]} – {lt['end'][:10]})")
    sc = call("GET", q(f"/routings/{SP1}/standard-cost", lotSize=100))
    check((sc["labor"], sc["machine"], sc["overhead"], sc["machine_hours"], sc["labor_hours"]) == (15_900, 9_300, 3_450, 0.33, 0.45),
          f"giá định mức từ quy trình: nhân công 15.900, máy 9.300, SXC 3.450 ({sc})")
    call("POST", "/standard-costs", {"item_id": SP1, "effective_from": "2026-03-01", "material": 10_000, "labor": sc["labor"], "machine": sc["machine"],
                                     "overhead": sc["overhead"], "note": "Tu quy trinh"})
    check(sql(f"select labor::bigint || '/' || machine::bigint from standard_costs where item_id = {SP1}") == "15900/9300", "lưu giá thành định mức")

    # ---- lệnh sản xuất: chụp quy trình, lập lịch
    P1 = po([(SP1, 100)], "2026-03-02", "2026-03-13", J1)["id"]
    o = ops_of(P1)
    check(dates(o[10]) == ("2026-03-07", "2026-03-09") and dates(o[20]) == ("2026-03-11", "2026-03-13") and not o[10]["late"],
          f"lịch lùi P1: cắt 07–09/03, may 11–13/03 (chờ 10/03) ({dates(o[10])}, {dates(o[20])})")
    check(o[10]["planned_hours"] == 12 and o[20]["planned_hours"] == 21 and o[20]["is_last"], "giờ kế hoạch 12 / 21, công đoạn cuối")
    P2 = po([(SP2, 200)], "2026-03-02", "2026-03-06", J2)["id"]
    check(dates(ops_of(P2)[10]) == ("2026-03-06", "2026-03-06"), "P2: 11 giờ trên 2 máy = 1 ngày")
    P3 = po([(SP1, 200)], "2026-03-09", "2026-03-10", None)["id"]
    o3 = ops_of(P3)
    check(o3[10]["late"] and dates(o3[10]) == ("2026-03-09", "2026-03-11") and dates(o3[20]) == ("2026-03-13", "2026-03-20"),
          f"P3 không kịp → lập tiến từ 09/03, đánh dấu trễ ({dates(o3[10])}, {dates(o3[20])})")
    st.update(p1=P1, p2=P2, p3=P3); save()
    # Đổi quy trình sau khi lập lệnh: lệnh giữ công đoạn đã chụp.
    call("PUT", f"/routings/{SP2}", {"operations": [op(10, "Tien truc", CAT, 1, 0.05, machines=2), op(20, "Mai", MAY, 0.5, 0.01)]})
    check(len(ops_of(P2)) == 1, "lệnh giữ công đoạn đã chụp")
    call("PUT", f"/routings/{SP2}", {"operations": [op(10, "Tien truc", CAT, 1, 0.05, machines=2)]})
    # Dời ngày tay: P3 cắt dồn vào 09/03 → CAT quá tải ngày 09/03.
    call("PUT", f"/production-ops/{o3[10]['id']}/dates", {"start_date": "2026-03-10", "end_date": "2026-03-09"}, expect=400)
    call("PUT", f"/production-ops/{o3[10]['id']}/dates", {"start_date": "2026-03-09", "end_date": "2026-03-09"})
    check(ops_of(P3)[10]["manual_dates"], "dời ngày tay")
    po([(SP1, 200)], "2026-03-09", "2026-03-10", None, oid=P3)      # sửa lệnh: lập lại lịch, giữ ngày dời tay
    check(dates(ops_of(P3)[10]) == ("2026-03-09", "2026-03-09"), "sửa lệnh giữ ngày dời tay")

    # ---- tải năng lực
    cap = call("GET", q("/production-ops/capacity", **{"from": "2026-03-02", "to": "2026-03-13", "bucket": "day"}))
    c = {x["code"]: x for x in cap["centers"]}
    days = [b["from"][:10] for b in cap["buckets"]]
    cell = lambda code, d: c[code]["cells"][days.index(d)]
    # Giờ còn lại rải theo tỷ lệ năng lực các ngày trong lịch công đoạn: P1 cắt 12 giờ trên 07/03 (làm thêm) và 09/03 → 6 + 6.
    check(cell("CAT", "2026-03-09")["load"] == 28 and cell("CAT", "2026-03-09")["over"], f"CAT 09/03: P1 6 + P3 22 = 28 > 16 ({cell('CAT', '2026-03-09')})")
    check(cell("CAT", "2026-03-06")["load"] == 11 and not cell("CAT", "2026-03-06")["over"], "CAT 06/03: P2 11 giờ")
    check(cell("CAT", "2026-03-07")["load"] == 6 and cell("CAT", "2026-03-03")["capacity"] == 12 and cell("CAT", "2026-03-04")["capacity"] == 0,
          "CAT 07/03 tải 6; 03/03 năng lực 12; 04/03 lễ")
    check(cell("MAY", "2026-03-11")["load"] == 7 and cell("MAY", "2026-03-13")["load"] == 13.83,
          f"MAY 11/03: P1 21 / 3 ngày = 7; 13/03: 7 + P3 41 × 8/48 = 13,83 ({cell('MAY', '2026-03-11')}, {cell('MAY', '2026-03-13')})")
    check(c["CAT"]["over_count"] == 1, "CAT quá tải 1 ngày")
    det = call("GET", q("/production-ops/capacity/detail", workCenterId=CAT, anchor="2026-03-02", **{"from": "2026-03-09", "to": "2026-03-09"}))
    check(sorted((d["order_code"], d["load"]) for d in det) == sorted([(ops_of(P1)[10]["order_code"], 6), (ops_of(P3)[10]["order_code"], 22)]), "công đoạn gây tải 09/03")
    wk = call("GET", q("/production-ops/capacity", **{"from": "2026-03-02", "to": "2026-03-13", "bucket": "week"}))
    wcat = next(x for x in wk["centers"] if x["code"] == "CAT")
    check(len(wk["buckets"]) == 2 and wcat["cells"][0]["load"] == 17 and wcat["cells"][0]["capacity"] == 76, f"gộp tuần: tuần 1 CAT tải 11 + 6 = 17 / năng lực 76 ({wcat['cells'][0]})")

    # ---- báo cáo công đoạn
    o = ops_of(P1)
    report(o[20]["id"], "2026-03-09", 10, expect=400)                         # công đoạn trước chưa đạt
    report(o[10]["id"], "2026-03-01", 10, expect=400)                         # trước ngày lệnh
    report(o[10]["id"], "2026-12-31", 10, expect=400)                         # sau hôm nay
    r1 = report(o[10]["id"], "2026-03-09", 60, 2)
    check((r1["machine_hours"], r1["labor_hours"]) == (8.2, 16.4), f"giờ chuẩn lần đầu: 2 + 62 × 0,1 = 8,2; × 2 người = 16,4 ({r1})")
    r2 = report(o[10]["id"], "2026-03-10", 40, 0, mh=4.5)
    check((r2["machine_hours"], r2["labor_hours"]) == (4.5, 9), "giờ máy nhập tay 4,5 → giờ công 9")
    call("POST", f"/production-orders/{P1}/completions", {"date": "2026-03-12", "lines": [{"line_id": o[20]["line_id"], "quantity": 1, "note": None}]}, expect=400)
    r3 = report(o[20]["id"], "2026-03-12", 50, 1)
    check(r3["completion_id"] and (r3["machine_hours"], r3["labor_hours"]) == (11.2, 11.2), "công đoạn cuối: lập báo hoàn thành, giờ 1 + 51 × 0,2")
    report(o[20]["id"], "2026-03-13", 60, expect=400)                         # vượt SL đạt công đoạn trước / kế hoạch
    r4 = report(o[20]["id"], "2026-03-13", 48, 2, worker="To may 1", lot_no="LOT-SP1-B")
    d = call("GET", f"/production-orders/{P1}")
    comps = sorted((x["quantity"], x["lot_no"]) for x in d["completions"])
    check(len(comps) == 2 and comps[0] == (48, "LOT-SP1-B") and comps[1][1], f"báo hoàn thành từ công đoạn cuối, lô tự sinh / ghi tay ({comps})")
    o = ops_of(P1)
    check(o[10]["state"] == "done" and o[20]["state"] == "done" and o[20]["good"] == 98 and d["percent"] == 98, "công đoạn xong, lệnh 98%")
    call("DELETE", f"/production-orders/completions/{r3['completion_id']}", expect=409)
    call("DELETE", f"/production-ops/reports/{r1['id']}", expect=400)        # cắt còn 40 < may đạt 98
    st.update(r4=r4["id"]); save()
    # P2 (một công đoạn): báo cáo là báo hoàn thành.
    o2 = ops_of(P2)
    rp2 = report(o2[10]["id"], "2026-03-06", 200)
    check(rp2["completion_id"] and rp2["machine_hours"] == 11, "P2 báo cáo công đoạn duy nhất = hoàn thành 200")
    # Kết thúc / mở lại công đoạn.
    call("POST", f"/production-ops/{ops_of(P3)[20]['id']}/close", {"closed": True})
    check(ops_of(P3)[20]["remaining_hours"] == 0 and ops_of(P3)[20]["state"] == "closed", "kết thúc công đoạn: hết tải")
    report(ops_of(P3)[20]["id"], "2026-03-13", 1, expect=400)
    call("POST", f"/production-ops/{ops_of(P3)[20]['id']}/close", {"closed": False})

    # ---- sửa công đoạn lệnh
    o = ops_of(P1)
    body = [{"id": x["id"], "line_id": x["line_id"], "seq": x["seq"], "name": x["name"], "work_center_id": x["work_center_id"], "setup_hours": x["setup_hours"],
             "run_hours": x["run_hours"], "crew": x["crew"], "machines": x["machines"], "move_days": x["move_days"], "note": None} for x in o.values()]
    call("PUT", f"/production-ops/orders/{P1}", {"operations": body + [dict(body[0], id=None, seq=30, name="Kiem tra")]}, expect=400)   # đã báo cáo
    call("PUT", f"/production-ops/orders/{P1}", {"operations": [dict(b, crew=3) if b["seq"] == 20 else b for b in body]})
    check(ops_of(P1)[20]["crew"] == 3, "sửa thông số công đoạn đã báo cáo")
    o3 = ops_of(P3)
    b3 = [{"id": x["id"], "line_id": x["line_id"], "seq": x["seq"], "name": x["name"], "work_center_id": x["work_center_id"], "setup_hours": x["setup_hours"],
           "run_hours": x["run_hours"], "crew": x["crew"], "machines": x["machines"], "move_days": x["move_days"], "note": None} for x in o3.values()]
    call("PUT", f"/production-ops/orders/{P3}", {"operations": b3 + [dict(b3[0], id=None, seq=30, name="Kiem tra", work_center_id=MAY, setup_hours=0, run_hours=0.01)]})
    check(sorted(ops_of(P3)) == [10, 20, 30], "thêm công đoạn cho lệnh chưa báo cáo")
    call("PUT", f"/production-ops/orders/{P3}", {"operations": [dict(b, machines=3) for b in b3]}, expect=400)
    call("PUT", f"/production-ops/orders/{P3}", {"operations": b3})
    call("POST", f"/production-ops/orders/{P3}/schedule")
    check(not ops_of(P3)[10]["manual_dates"] and dates(ops_of(P3)[10]) == ("2026-03-09", "2026-03-11"), "lập lại lịch: bỏ ngày dời tay")

    # ---- danh sách công việc
    jobs = call("GET", q("/production-ops", workCenterId=CAT, state="open"))
    check(sorted(x["order_code"] for x in jobs) == [ops_of(P3)[10]["order_code"]], "công việc chưa xong ở CAT: P3")
    late = call("GET", q("/production-ops", state="late"))
    check(len(late) == 2 and all(x["overdue"] for x in late), "công đoạn quá hạn (P3 cắt + may)")
    check(ops_of(P3)[20]["available"] == 0, "may P3: chưa có SL sẵn sàng")

    # ---- chặn
    po([(SP2, 100)], "2026-03-02", "2026-03-13", J1, oid=P1, expect=400)        # đổi thành phẩm khi đã báo cáo
    call("POST", f"/production-orders/{P1}/status", {"status": "cancelled"}, expect=400)
    call("DELETE", f"/production-orders/{P1}", expect=409)
    call("DELETE", f"/work-centers/{CAT}", expect=409)
    wc("CAT", "To cat", wid=CAT, units=1, asset_ids=[TS1], expect=400)          # công đoạn SP2 dùng 2 máy

    # ---- giá thành phân bổ theo giờ
    trade("MH", "2026-03-02", [(NVL, 300, 10_000, None)], partner=NCC)
    trade("XK", "2026-03-05", [(NVL, 100, None, J1)], header="621", order=P1)
    trade("XK", "2026-03-05", [(NVL, 50, None, J2)], header="621", order=P2)
    gv("2026-03-31", "622", "3341", 3_000_000)
    gv("2026-03-31", "6277", "1111", 1_200_000)
    comp = call("GET", "/production-orders/completions?year=2026&month=3")
    prods = lambda job: [{"item_id": x["item_id"], "warehouse_id": x["warehouse_id"], "quantity": x["quantity"], "coefficient": 1, "norm_cost": None,
                          "completion_id": x["completion_id"]} for x in comp if x["job_id"] == job]
    pools = [{"job_id": J1, "wip_closing": 0, "wip_quantity": 0, "products": prods(J1)}, {"job_id": J2, "wip_closing": 0, "wip_quantity": 0, "products": prods(J2)}]
    pv = call("POST", "/costing/preview", costing_body("hours", pools))
    p = {x["job_code"]: x for x in pv["pools"]}
    hrs = {x["job_id"]: x for x in pv["hours"]}
    check((hrs[J1]["machine_hours"], hrs[J1]["labor_hours"], hrs[J2]["machine_hours"], hrs[J2]["labor_hours"]) == (33.9, 46.6, 11, 11),
          f"giờ tháng 3: J1 máy 33,9 / công 46,6; J2 11 / 11 ({hrs})")
    check((p["J1"]["shared_cost"], p["J2"]["shared_cost"]) == (3_333_096, 866_904),
          f"622 theo giờ công + 627 theo giờ máy: J1 2.427.083 + 906.013, J2 572.917 + 293.987 ({p['J1']['shared_cost']}, {p['J2']['shared_cost']})")
    pm = {x["job_code"]: x for x in call("POST", "/costing/preview", costing_body("machine-hours", pools))["pools"]}
    check(pm["J1"]["shared_cost"] == 2_265_033 + 906_013, f"theo giờ máy từng TK: 622 3.000.000 × 33,9 / 44,9 + 627 906.013 ({pm['J1']['shared_cost']})")
    run = call("POST", "/costing/run", costing_body("hours", pools))
    check(run["total"] == 1_000_000 + 500_000 + 4_200_000, f"giá thành = NVL 1.500.000 + chi phí chung 4.200.000 ({run['total']})")
    report(ops_of(P3)[10]["id"], "2026-03-20", 10, expect=400)               # tháng đã tính giá thành
    call("DELETE", f"/production-ops/reports/{st['r4']}", expect=400)
    call("DELETE", "/costing?year=2026&month=3")
    check(sql(f"select count(*) from production_completions where order_id = {P1}") == "2", "huỷ tính giá thành: giữ báo hoàn thành")

    # ---- MRP lấy thời gian sản xuất từ quy trình
    call("POST", "/mrp-forecasts", {"item_id": SP1, "need_date": "2027-01-15", "quantity": 400, "note": "Du bao"})
    mr = call("POST", "/mrp/runs", {"date": "2026-12-14", "to": "2027-01-31", "bucket": "day", "use_safety_stock": False, "include_forecasts": True,
                                    "consume_forecasts": False, "include_requests": False, "warehouse_ids": None, "note": None})
    sp1 = [x for x in mr["orders"] if x["item_code"] == "SP1"]
    check(len(sp1) == 1 and sp1[0]["need_date"][:10] == "2027-01-15", f"MRP: một lệnh dự kiến SP1 ngày cần 15/01 ({sp1})")
    pq = float(sp1[0]["quantity"])
    exp = call("GET", q(f"/routings/{SP1}/lead-time", quantity=pq, due="2027-01-15"))
    check(sp1[0]["release_date"][:10] == exp["start"][:10] and exp["start"][:10] < "2027-01-15",
          f"MRP: ngày bắt đầu theo quy trình ({sp1[0]['release_date'][:10]} = {exp['start'][:10]}, SL {pq})")
    cp = call("GET", q("/production-ops/capacity", workCenterId=CAT, includePlanned="true", **{"from": "2026-12-28", "to": "2027-01-15"}))
    cc = cp["centers"][0]
    check((cc["overdue"], cc["load"]) == (22, round(22 + 2 + 0.1 * pq, 2)), f"tải có lệnh dự kiến: P3 quá hạn 22 dồn ngày đầu + MRP {2 + 0.1 * pq} ({cc['overdue']}, {cc['load']})")
    cn = call("GET", q("/production-ops/capacity", workCenterId=CAT, **{"from": "2026-12-28", "to": "2027-01-15"}))["centers"][0]
    check(cn["load"] == 22, "không tính lệnh dự kiến: chỉ phần quá hạn")

    # ---- việc cần làm, tuỳ chọn
    call("PUT", "/production-ops/settings", {"horizon_days": 0}, expect=400)
    call("PUT", "/production-ops/settings", {"horizon_days": 21})
    check(call("GET", "/production-ops/settings")["horizon_days"] == 21, "tuỳ chọn số ngày xét quá tải")
    todo = {t["key"]: t for t in call("GET", "/todo")["items"]}
    check("production-op-late" in todo and todo["production-op-late"]["count"] == 2, f"việc cần làm: công đoạn quá hạn ({todo.get('production-op-late')})")
    check("work-center-overload" in todo and "CAT" in todo["work-center-overload"]["detail"], f"việc cần làm: CAT quá tải ({todo.get('work-center-overload')})")
    check(int(sql(f"select count(*) from audit_log where company_id = {cid} and action = 'operation-report'")) == 5, "nhật ký báo cáo công đoạn")
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from mrp_runs where company_id = {cid}; delete from mrp_forecasts where company_id = {cid}; "
                  f"delete from stock_entries where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from production_orders where company_id = {cid}; delete from routing_operations where company_id = {cid}; "
                  f"delete from work_centers where company_id = {cid}; delete from standard_costs where company_id = {cid}; "
                  f"delete from maintenance_orders where company_id = {cid}; delete from fixed_assets where company_id = {cid}; "
                  f"delete from item_bom_history where company_id = {cid}; delete from item_boms where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from jobs where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from company_settings where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
