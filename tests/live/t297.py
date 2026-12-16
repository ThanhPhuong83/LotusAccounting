import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (242): nhập kho thành phẩm ngay khi báo hoàn thành lệnh sản xuất theo giá tạm tính — nguồn giá, bán trong tháng, tính giá thành thay giá thực tế + tính lại
# giá vốn, huỷ / tính lại, TK 154 cân, chặn xoá, lô / serial, theo vụ việc, báo cáo công đoạn cuối, kiểm tra khoá sổ, MRP, tắt tuỳ chọn.
# Chạy: python -I tests/live/t297.py run | clean (run để lại dữ liệu cho ui/erp-304-shot.js).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state297.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
OUT = "C:/temp/uicheck/erp"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, files=None, raw=False):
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
    txt = out.decode("utf-8", "replace") if not raw or code >= 400 else ""
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    if raw:
        return out
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def vch(t, date, lines):
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": t + " " + date,
                                      "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
                                      "lines": [{"description": None, "partner_id": None, "job_id": None, "vat_rate": None, "vat_base": None, **l} for l in lines]})["id"]


def tv(t, date, lines, partner=None, acc=None, order=None, expect=200):
    r = call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
             "partner_address": None, "contact_person": None, "description": t, "header_account": acc, "invoice_series": None, "invoice_no": None, "invoice_date": None,
             "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "production_order_id": order,
             "lines": [{"warehouse_id": st["wh"], "vat_rate": 10, "account": None, "unit_price": None, **l} for l in lines]}, expect=expect)
    return r["id"] if expect == 200 else None


def po(lines, date, job=None):
    o = call("POST", "/production-orders", {"code": None, "order_date": date, "due_date": None, "job_id": job, "warehouse_id": st["wh"], "finished_warehouse_id": st["wh"],
                                            "description": "Lenh", "lines": [{"item_id": i, "quantity": q, "note": None} for i, q in lines]})["id"]
    return o, {l["item_id"]: l["id"] for l in call("GET", f"/production-orders/{o}")["lines"]}


def complete(o, date, lines, expect=200):
    return call("POST", f"/production-orders/{o}/completions", {"date": date, "lines": [{"line_id": l, "quantity": q, "note": None, **k} for l, q, k in lines]}, expect=expect)


def bal(acc, to="2099-12-31"):
    return float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {st['cid']} and account like '{acc}%' and posting_date <= '{to}'"))


def price(no):
    return float(sql(f"select t.unit_price from trade_lines t join vouchers v on v.id = t.voucher_id where v.company_id = {st['cid']} and v.voucher_no = '{no}'"))


def near(ps, unit):
    """Đơn giá từng phiếu = thành tiền đã làm tròn đồng / SL — lệch nhau dưới 1 đồng."""
    return all(abs(x - unit) < 1 for x in ps)


def cogs(vid):
    return float(sql(f"select coalesce(sum(debit), 0) from ledger_entries where voucher_id = {vid} and account like '632%'"))


def prods(y, m):
    return [{"item_id": c["item_id"], "warehouse_id": c["warehouse_id"], "quantity": c["quantity"], "coefficient": 1, "norm_cost": None, "completion_id": c["completion_id"],
             "lot_no": c["lot_no"], "expiry_date": c["expiry_date"], "job_id": c["job_id"], "receipt_no": c["receipt_no"]} for c in call("GET", f"/production-orders/completions?year={y}&month={m}")]


def costing(y, m, products, expect=200, mode="simple", pools=None, preview=False):
    return call("POST", "/costing/" + ("preview" if preview else "run"), {"year": y, "month": m, "wip_closing": 0, "products": products, "mode": mode, "alloc_method": "coefficient",
                "wip_method": "manual", "shared_basis": "direct", "pools": pools}, expect=expect)


def settings(**k):
    s = call("GET", "/system/settings")
    return call("PUT", "/system/settings", {**s, "attachment_quota_mb": s["attachment_quota_mb"] or 0, **k})


if step == "run":
    cid = call("POST", "/companies", {"code": "T297", "name": "Don vi thu nhap kho khi bao hoan thanh", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    st["wh"] = int(sql(f"select min(id) from warehouses where company_id = {cid}")); save()
    sup = call("POST", "/partners", {"code": "N1", "name": "NCC", "tax_code": None, "is_customer": False, "is_supplier": True, "is_active": True})["id"]
    kh = call("POST", "/partners", {"code": "K1", "name": "Khach", "tax_code": None, "is_customer": True, "is_supplier": False, "is_active": True})["id"]
    item = lambda c, t, **k: call("POST", "/items", {"code": c, "name": "Hang " + c, "unit": "Cái", "item_type": t, "vat_rate": 10, "is_active": True, "cost_method": "average", **k})["id"]
    nvl, tp, tl, ts = item("NVL", "material"), item("TP", "finished"), item("TPL", "finished", track_lot=True), item("TPS", "finished", track_serial=True)
    tv("MH", "2026-01-05", [{"item_id": nvl, "quantity": 10000, "unit_price": 1000}], sup, "331")
    vch("PT", "2026-01-05", [{"debit_account": "1111", "credit_account": "4111", "amount": 100000000}])

    # ---- Mặc định tắt: báo hoàn thành không nhập kho
    check(call("GET", "/system/settings")["completion_receipt"] is False, "mặc định tắt")
    o0, l0 = po([(tp, 100)], "2026-01-06")
    tv("XK", "2026-01-07", [{"item_id": nvl, "quantity": 1000}], None, "621", o0)
    r = complete(o0, "2026-01-10", [(l0[tp], 100, {})])
    check(r["receipts"] == [] and sql(f"select count(*) from vouchers where company_id = {cid} and voucher_type = 'NK'") == "0", "tắt: không lập phiếu nhập")
    check(call("GET", f"/production-orders/{o0}/provisional-costs?date=2026-01-10") == {"enabled": False, "lines": []}, "tắt: không gợi ý giá")
    run = costing(2026, 1, prods(2026, 1))
    check(run["total"] == 1000000 and run["nk_voucher_id"] and run["repriced"] == 0, "tháng 1: nhập kho cuối tháng như trước, giá thành 10.000")

    call("POST", "/inventory/recalc-cost", {"from": "2026-01-01", "to": "2026-01-31"})

    # ---- Bật: nguồn giá
    settings(completion_receipt=True)
    put_bad = {**call("GET", "/system/settings"), "completion_price": "x", "attachment_quota_mb": 0}
    call("PUT", "/system/settings", put_bad, expect=400)
    o1, l1 = po([(tp, 200), (tl, 50), (ts, 2)], "2026-02-01")
    pc = {x["line_id"]: x for x in call("GET", f"/production-orders/{o1}/provisional-costs?date=2026-02-10")["lines"]}
    check(float(pc[l1[tp]]["unit_cost"]) == 10000 and "01/2026" in pc[l1[tp]]["source"] and pc[l1[tl]]["unit_cost"] is None, f"gợi ý: TP theo giá thành tháng 1, TPL chưa có ({pc})")
    call("POST", "/standard-costs", {"item_id": tp, "effective_from": "2026-02-01", "material": 9000, "labor": 0, "machine": 0, "overhead": 500})
    pc = {x["line_id"]: x for x in call("GET", f"/production-orders/{o1}/provisional-costs?date=2026-02-10")["lines"]}
    check(float(pc[l1[tp]]["unit_cost"]) == 9500, "có định mức: ưu tiên định mức 9.500")
    settings(completion_price="last")
    pc = {x["line_id"]: x for x in call("GET", f"/production-orders/{o1}/provisional-costs?date=2026-02-10")["lines"]}
    check(float(pc[l1[tp]]["unit_cost"]) == 10000, "tuỳ chọn giá thành gần nhất: 10.000")
    settings(completion_price="standard")

    # ---- Báo hoàn thành → nhập kho ngay
    tv("XK", "2026-02-02", [{"item_id": nvl, "quantity": 2000}], None, "621", o1)
    complete(o1, "2026-02-10", [(l1[tl], 10, {})], expect=400)                        # không có giá
    complete(o1, "2026-02-10", [(l1[tl], 10, {"unit_cost": 1.234})], expect=400)      # quá 2 số lẻ
    complete(o1, "2026-02-10", [(l1[ts], 2, {"unit_cost": 5000, "serials": ["S1"]})], expect=400)   # thiếu serial
    check(sql(f"select count(*) from production_completions where order_id = {o1}") == "0", "lỗi thì không ghi lần báo")
    r1 = complete(o1, "2026-02-10", [(l1[tp], 60, {}), (l1[tl], 50, {"unit_cost": 4000, "lot_no": "LO-A"}), (l1[ts], 2, {"unit_cost": 5000, "serials": ["S1", "S2"]})])["receipts"]
    check(len(r1) == 3 and [price(x) for x in r1] == [9500, 4000, 5000], f"ba phiếu nhập theo giá tạm tính {r1}")
    check(sql(f"select string_agg(account || ':' || debit::bigint || ':' || credit::bigint, ',' order by account) from ledger_entries e join vouchers v on v.id = e.voucher_id where v.voucher_no = '{r1[0]}' and v.company_id = {cid}") == "154:0:570000,155:570000:0",
          "Nợ 155 / Có 154 570.000")
    r2 = complete(o1, "2026-02-12", [(l1[tp], 40, {"unit_cost": 11000})])["receipts"]
    nk1 = int(sql(f"select id from vouchers where company_id = {cid} and voucher_no = '{r1[0]}'"))
    call("DELETE", f"/trade-vouchers/{nk1}", expect=409)
    call("POST", f"/trade-vouchers/{nk1}/unpost", expect=(400, 404, 405, 409))
    # Bán ngay trong tháng
    hd = tv("HD", "2026-02-15", [{"item_id": tp, "quantity": 180, "unit_price": 20000}], kh, "131")
    hl = tv("HD", "2026-02-16", [{"item_id": tl, "quantity": 5, "unit_price": 9000, "source_line_id": int(sql(f"select t.id from trade_lines t join vouchers v on v.id = t.voucher_id where v.voucher_no = '{r1[1]}' and v.company_id = {cid}"))}], kh, "131")
    check(cogs(hd) > 0, f"bán TP ngày 15/02 được, giá vốn tạm tính {cogs(hd):,.0f}")
    comps = call("GET", f"/production-orders/{o1}")["completions"]
    call("DELETE", f"/production-orders/completions/{comps[0]['id']}", expect=(400, 409))   # đã bán → âm kho
    r3 = complete(o1, "2026-02-20", [(l1[tp], 10, {})])["receipts"][0]
    c3 = [c for c in call("GET", f"/production-orders/{o1}")["completions"] if c["receipt_no"] == r3][0]
    check(float(c3["provisional_cost"]) == 9500 and not c3["costed"], "chi tiết lệnh: giá tạm tính, chưa tính giá thành")
    call("DELETE", f"/production-orders/completions/{c3['id']}")
    check(sql(f"select count(*) from vouchers where company_id = {cid} and voucher_no = '{r3}'") == "0", "xoá lần báo chưa xuất: xoá phiếu nhập")
    mrp = [x for x in call("GET", f"/atp/items/{tp}")["points"] if x["kind"] == "WIP"]
    check(not mrp, "khả năng đáp ứng: không tính trùng hàng đã nhập kho là hàng chờ nhập")
    cc = {i["key"]: i for i in call("GET", "/periods/2026/2/close-check")["items"]}
    check(cc["job-costing"]["severity"] == "high" and cc["job-costing"]["count"] == 4, "kiểm tra khoá sổ: 4 phiếu còn giá tạm tính (mức cao)")

    # ---- Tính giá thành tháng 2: tổng 2.000.000 / 152 sp (hệ số 1)
    info = call("GET", "/costing?year=2026&month=2")
    check(float(info["wip_before"]) == 0 and info["provisional"] == {"count": 4, "amount": 570000 + 200000 + 10000 + 440000}, f"dở dang không lẫn Có 154 tạm tính ({info['wip_before']}, {info['provisional']})")
    P = prods(2026, 2)
    check(len(P) == 4 and all(p["receipt_no"] for p in P), "SL hoàn thành: 4 dòng kèm phiếu nhập")
    costing(2026, 2, P[:3], expect=400)                                                # thiếu một phiếu
    costing(2026, 2, P + [P[0]], expect=400)                                           # trùng
    costing(2026, 2, [{**P[0], "quantity": 1}] + P[1:], expect=400)                    # sai số lượng
    pv = costing(2026, 2, P, preview=True)
    check(float(pv["total"]) == 2000000, "xem trước: giá thành 2.000.000")
    n0 = sql(f"select count(*) from vouchers where company_id = {cid} and voucher_type = 'NK'")
    run = costing(2026, 2, P)
    unit = 13157.89
    check(run["nk_voucher_id"] is None and run["repriced"] == 4 and run["warning"] is None, f"không lập phiếu nhập mới, 4 phiếu lấy giá thực tế ({run})")
    check(sql(f"select count(*) from vouchers where company_id = {cid} and voucher_type = 'NK'") == n0, "số phiếu nhập không đổi")
    check(near([price(x) for x in r1 + r2], unit), f"đơn giá thực tế ~{unit} trên mọi phiếu ({[price(x) for x in r1 + r2]})")
    check(abs(bal("154", "2026-02-28")) <= 2, f"TK 154 cân sau tính giá thành ({bal('154')})")
    # Tồn đầu tháng 2: 100 × 10.000; nhập 100 × 13.157,89 → bình quân tháng 11.578,945
    check(abs(cogs(hd) - 180 * 11578.945) <= 60, f"giá vốn hàng bán trong tháng tính lại theo giá thực tế {cogs(hd):,.0f}")
    check(sql(f"select coalesce(dirty_from::text, '') from cost_recalc_state where company_id = {cid}") in ("", "2026-03-01"), "không còn dấu cần tính lại giá xuất kho tháng 2")
    info = call("GET", "/costing?year=2026&month=2")
    check(info["run"]["stale"] is False and all(p["receipt_no"] for p in info["run"]["detail"]["products"]), "kết quả lưu kèm phiếu nhập, không báo cũ")
    gaps = [i for i in call("GET", "/periods/2026/2/close-check")["items"] if i["key"].startswith("stock-gl") and i["severity"] in ("high", "warn")]
    check(not gaps, f"tồn kho khớp sổ cái ({gaps})")
    complete(o1, "2026-02-25", [(l1[tp], 1, {})], expect=400)

    # ---- Huỷ → về giá tạm tính; tính lại
    call("DELETE", "/costing?year=2026&month=2")
    check([price(x) for x in r1 + r2] == [9500, 4000, 5000, 11000], "huỷ: phiếu nhập trở về giá tạm tính")
    check(sql(f"select dirty_from from cost_recalc_state where company_id = {cid}") == "2026-02-10", "huỷ: đánh dấu cần tính lại giá xuất kho")
    run = costing(2026, 2, P)
    check(near([price(x) for x in r1 + r2], unit) and abs(cogs(hd) - 180 * 11578.945) <= 60, "tính lại: giá thực tế")
    # Chạy lại không huỷ trước (chi phí tăng)
    tv("XK", "2026-02-26", [{"item_id": nvl, "quantity": 152}], None, "621", o1)
    check(call("GET", "/costing?year=2026&month=2")["run"]["stale"] is True, "thêm chi phí: báo cần tính lại")
    run = costing(2026, 2, P)
    check(near([price(x) for x in r1 + r2], 14157.89) and abs(bal("154", "2026-02-28")) <= 2, "chạy lại: đơn giá 14.157,89, TK 154 cân")
    call("DELETE", "/costing?year=2026&month=2"); costing(2026, 2, P)
    check(abs(bal("154", "2026-02-28")) <= 2, "huỷ / tính lại lần nữa vẫn cân")

    # ---- Tháng 3: theo vụ việc, lẫn lần báo không nhập kho (tắt giữa tháng), công đoạn cuối
    j1, j2 = (call("POST", "/jobs", {"code": c, "name": "VV " + c, "is_active": True})["id"] for c in ("J1", "J2"))
    a, la = po([(tp, 100)], "2026-03-01", j1)
    b, lb = po([(tp, 100)], "2026-03-01", j2)
    tv("XK", "2026-03-02", [{"item_id": nvl, "quantity": 500, "job_id": j1}], None, "621", a)
    tv("XK", "2026-03-02", [{"item_id": nvl, "quantity": 900, "job_id": j2}], None, "621", b)
    ra = complete(a, "2026-03-05", [(la[tp], 40, {})])["receipts"][0]
    rb = complete(b, "2026-03-05", [(lb[tp], 30, {})])["receipts"][0]
    settings(completion_receipt=False)
    check(complete(a, "2026-03-20", [(la[tp], 10, {})])["receipts"] == [], "tắt giữa tháng: lần báo sau không nhập kho")
    settings(completion_receipt=True)
    P = prods(2026, 3)
    pools = lambda m: [{"job_id": j, "wip_closing": 0, "wip_quantity": 0, "products": [p for p in P if p["job_id"] == k]} for j, k in m]
    costing(2026, 3, [], mode="job", pools=pools([(j1, j2), (j2, j1)]), expect=400)
    costing(2026, 3, [], mode="job", pools=pools([(j1, j1)]), expect=400)
    run = costing(2026, 3, [], mode="job", pools=pools([(j1, j1), (j2, j2)]))
    check(run["repriced"] == 2 and run["nk_voucher_id"] and price(ra) == 10000 and price(rb) == 30000, f"theo vụ việc: J1 500.000 / 50 = 10.000, J2 900.000 / 30 = 30.000 ({price(ra)}, {price(rb)})")
    check(sql(f"select sum(quantity)::int || ':' || max(unit_price)::int from trade_lines where voucher_id = {run['nk_voucher_id']}") == "10:10000", "phần không nhập kho trước: phiếu nhập cuối tháng 10 sp")
    w = sql(f"select string_agg(s, ',') from (select coalesce(job_id::text, '-') || ':' || sum(debit - credit)::bigint s from ledger_entries where company_id = {cid} and account like '154%' and posting_date >= '2026-03-01' group by job_id having abs(sum(debit - credit)) > 2) x")
    check(w == "", f"TK 154 cân theo từng vụ việc ({w})")
    call("DELETE", "/costing?year=2026&month=3")
    check(price(ra) == 9500 and sql(f"select distinct job_id from trade_lines where voucher_id = (select receipt_voucher_id from production_completions where order_id = {a} and receipt_voucher_id is not null)") == str(j1), "huỷ: giá tạm tính, vụ việc của lệnh")

    # Công đoạn cuối: báo cáo → báo hoàn thành → nhập kho; xoá báo cáo → xoá phiếu nhập
    wc = call("POST", "/work-centers", {"code": "TT1", "name": "To may", "asset_ids": [], "units": 1, "hours_per_shift": 8, "shifts": 1, "efficiency": 100, "work_days": "1111110",
                                       "queue_days": 0, "labor_rate": 0, "machine_rate": 0, "overhead_rate": 0, "note": None, "is_active": True})["id"]
    call("PUT", f"/routings/{tl}", {"operations": [{"seq": 10, "name": "May", "work_center_id": wc, "setup_hours": 1, "run_hours": 0.1, "crew": 1, "machines": 1, "move_days": 0, "note": None}]})
    c, lc = po([(tl, 20)], "2026-03-01")
    op = call("GET", f"/production-orders/{c}")["operations"][0]["id"]
    rp = lambda **k: {"date": "2026-03-10", "good": 8, "scrap": 0, "machine_hours": None, "labor_hours": None, "worker": None, "note": None, **k}
    r = call("POST", f"/production-ops/{op}/reports", rp(unit_cost=7000))
    check(r["receipt_no"] and price(r["receipt_no"]) == 7000, f"báo cáo công đoạn cuối: nhập kho {r['receipt_no']} giá tạm tính 7.000")
    r2 = call("POST", f"/production-ops/{op}/reports", rp(good=2))
    check(price(r2["receipt_no"]) == 13157.89 or price(r2["receipt_no"]) > 13000, f"không ghi giá: lấy giá thành tháng 2 ({price(r2['receipt_no'])})")
    call("DELETE", f"/production-ops/reports/{r['id']}")
    check(sql(f"select count(*) from vouchers where company_id = {cid} and voucher_no = '{r['receipt_no']}'") == "0", "xoá báo cáo công đoạn: xoá phiếu nhập")
    call("DELETE", f"/production-ops/reports/{r2['id']}")
    # Kiểm tra chất lượng + nhập trước xuất trước (tháng 4): hàng chờ kiểm bị khoá; lấy giá thực tế giữ phiếu kiểm đã kết luận; giá vốn FIFO theo giá thực tế
    tq = item("TPQ", "finished", qc_required=True, cost_method="fifo")
    q, lq = po([(tq, 30)], "2026-04-01")
    tv("XK", "2026-04-02", [{"item_id": nvl, "quantity": 300}], None, "621", q)
    rq = complete(q, "2026-04-05", [(lq[tq], 30, {"unit_cost": 8000})])["receipts"][0]
    qi = lambda: sql(f"select string_agg(x.id || ':' || x.source || ':' || x.status, ',') from qc_inspections x join vouchers v on v.id = x.voucher_id where v.company_id = {cid} and v.voucher_no = '{rq}'")
    first = qi()
    check(first.endswith(":SX:pending"), f"thành phẩm phải kiểm: có phiếu kiểm nguồn sản xuất ({first})")
    tv("HD", "2026-04-06", [{"item_id": tq, "quantity": 10, "unit_price": 20000}], kh, "131", expect=(400, 409))
    call("POST", f"/qc/inspections/{first.split(':')[0]}/decide", {"accepted_qty": 30, "rejected_qty": 0, "decided_date": "2026-04-06", "reject_reason": None, "note": None})
    hq = tv("HD", "2026-04-07", [{"item_id": tq, "quantity": 10, "unit_price": 20000}], kh, "131")
    check(cogs(hq) == 80000, "FIFO: giá vốn tạm tính 80.000")
    call("DELETE", f"/production-orders/completions/{call('GET', f'/production-orders/{q}')['completions'][0]['id']}", expect=(400, 409))
    run = costing(2026, 3, [], mode="job", pools=pools([(j1, j1), (j2, j2)]))
    run = costing(2026, 4, prods(2026, 4))
    check(price(rq) == 10000 and cogs(hq) == 100000, f"FIFO: giá thực tế 10.000, giá vốn 100.000 ({price(rq)}, {cogs(hq)})")
    check(qi() == first.replace("pending", "done"), f"phiếu kiểm đã kết luận giữ nguyên ({qi()})")
    call("DELETE", "/costing?year=2026&month=4"); call("DELETE", "/costing?year=2026&month=3")
    # Truy xuất lô: thành phẩm nhập kho khi báo hoàn thành → lô NVL đã xuất cho lệnh
    nl, tb = item("NVLL", "material", track_lot=True), item("TPB", "finished", track_lot=True)
    ml = tv("MH", "2026-05-02", [{"item_id": nl, "quantity": 50, "unit_price": 1000, "lot_no": "NL-1"}], sup, "331")
    g, lg = po([(tb, 5)], "2026-05-03")
    tv("XK", "2026-05-04", [{"item_id": nl, "quantity": 20, "source_line_id": int(sql(f"select id from trade_lines where voucher_id = {ml}"))}], None, "621", g)
    complete(g, "2026-05-05", [(lg[tb], 5, {"unit_cost": 4000, "lot_no": "TB-1"})])
    tr = call("GET", f"/lots/trace?itemId={tb}&lot=TB-1&direction=backward")
    check(any(l["kind"] == "production" for l in tr["links"]) and any("NL-1" in (n.get("lot") or n.get("lot_no") or "") for n in tr["nodes"]), "truy xuất lô thành phẩm về lô NVL của lệnh")
    print("TẤT CẢ OK — cid", cid)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        for q in (f"delete from qc_inspections where company_id = {cid}; delete from period_jobs where company_id = {cid}; delete from stock_entries where company_id = {cid}; delete from vouchers where company_id = {cid}",
                  f"delete from production_orders where company_id = {cid}; delete from standard_costs where company_id = {cid}; delete from routing_operations where company_id = {cid}; delete from work_centers where company_id = {cid}",
                  f"delete from qc_inspections where company_id = {cid}; delete from serials where company_id = {cid}",
                  f"delete from items where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from jobs where company_id = {cid}",
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"):
            print(sql(q))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
