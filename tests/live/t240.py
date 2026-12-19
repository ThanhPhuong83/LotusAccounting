# Thử live: động cơ báo cáo chung (196) — 10 báo cáo phân tích cộng nhóm 2 cấp + TỔNG CỘNG, đối chiếu với báo cáo có sẵn / sổ cái:
# doanh số (trả lại trừ đi, gồm chứng từ nháp khi chọn), mua hàng, nhập – xuất kho, chi phí (632 = giá vốn), doanh thu sổ cái, thu – chi tiền,
# phát sinh công nợ, vụ việc (= Kết quả kinh doanh theo vụ việc), đơn hàng (= Tình hình thực hiện đơn), TSCĐ (= Tình hình tăng giảm tài sản, đơn vị 1 — chỉ đọc);
# kiểm tham số (chiều lạ, cấp 2 không có cấp 1, nháp ở báo cáo sổ cái, lọc chèn SQL); phân quyền theo cấu hình báo cáo (tắt → chặn, chỉ xem → chặn xuất).
# Đơn vị thử riêng T240 (xoá khi clean). Chạy: python -I tests/live/t240.py run | clean.
import datetime, html, json, os, re, subprocess, sys, time, urllib.parse, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state240.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-v", "ON_ERROR_STOP=1", "-Atc", q],
                       capture_output=True, text=True, encoding="utf-8")
    if r.returncode != 0:
        print("SQL LỖI:", r.stderr.strip()[:300], "\n   ←", q[:200])
    return r.stdout.strip()


def call(method, path, body=None, expect=200, token=None, cid=None, headers=None):
    h = {"User-Agent": "t240-script", "X-Company-Id": str(cid or st.get("cid", 1))}
    h["Authorization"] = "Bearer " + (token or A)
    h.update(headers or {})
    data = None
    if body is not None:
        data = json.dumps(body).encode()
        h["Content-Type"] = "application/json"
    r = urllib.request.Request(B + urllib.parse.quote(path, safe="/?=&:%,*"), method=method, headers=h, data=data)
    try:
        with urllib.request.urlopen(r) as resp:
            code, out = resp.status, resp.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    ok = code in expect if isinstance(expect, tuple) else code == expect
    txt = out.decode("utf-8", "replace")
    print(f"{'OK ' if ok else 'BAD'} {method} {path[:150]} -> {code} {txt[:200] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def xlsx(code, body, expect=200, token=None, cid=None):
    """Xuất Excel phía máy chủ (POST /report-engine/<mã>/xlsx) → (mã trạng thái, bytes)."""
    h = {"User-Agent": "t240-script", "X-Company-Id": str(cid or st.get("cid", 1)), "Authorization": "Bearer " + (token or A),
         "Content-Type": "application/json"}
    r = urllib.request.Request(B + f"/report-engine/{code}/xlsx", method="POST", headers=h, data=json.dumps(body).encode())
    try:
        with urllib.request.urlopen(r) as resp:
            code_, out = resp.status, resp.read()
    except urllib.error.HTTPError as e:
        code_, out = e.code, e.read()
    print(f"{'OK ' if code_ == expect else 'BAD'} POST /report-engine/{code}/xlsx -> {code_} {out[:200].decode('utf-8', 'replace') if code_ >= 400 else len(out)}")
    if code_ != expect:
        save(); sys.exit(1)
    return out


def sheet(data):
    import io, openpyxl
    return [list(r) for r in openpyxl.load_workbook(io.BytesIO(data)).active.iter_rows(values_only=True)]


def getfile(path, expect=200, token=None, cid=None):
    """GET tệp (bytes) — tải tệp xuất nền."""
    h = {"User-Agent": "t240-script", "X-Company-Id": str(cid or st.get("cid", 1)), "Authorization": "Bearer " + (token or A)}
    try:
        with urllib.request.urlopen(urllib.request.Request(B + path, headers=h)) as resp:
            code_, out = resp.status, resp.read()
    except urllib.error.HTTPError as e:
        code_, out = e.code, e.read()
    print(f"{'OK ' if code_ == expect else 'BAD'} GET {path} -> {code_} {out[:200].decode('utf-8', 'replace') if code_ >= 400 else len(out)}")
    if code_ != expect:
        save(); sys.exit(1)
    return out


def wait_export(id_, token=None, secs=60):
    """Chờ việc xuất nền xong (done / error) → dòng trong danh sách."""
    import time
    for _ in range(secs * 4):
        it = next(i for i in call("GET", "/report-engine/exports", token=token)["items"] if i["id"] == id_)
        if it["status"] in ("done", "error", "cancelled"):
            return it
        time.sleep(0.25)
    check(False, f"việc xuất nền {id_} chưa xong sau {secs} giây")


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def login(u, p):
    r = urllib.request.Request(B + "/auth/login", method="POST", headers={"Content-Type": "application/json"},
                               data=json.dumps({"username": u, "password": p}).encode())
    with urllib.request.urlopen(r) as resp:
        return json.loads(resp.read())["token"]


def run(code, expect=200, token=None, cid=None, **q):
    q.setdefault("from", "2026-01-01"); q.setdefault("to", "2026-12-31")
    qs = urllib.parse.urlencode({k: (str(v).lower() if isinstance(v, bool) else v) for k, v in q.items() if v is not None})
    return call("GET", f"/report-engine/{code}/run?{qs}", expect=expect, token=token, cid=cid)


def total(res):
    t = [r for r in res["rows"] if r["kind"] == "total"]
    return t[0]["cells"] if t else None


def rows(res, kind="row"):
    return {r["label"]: r["cells"] for r in res["rows"] if r["kind"] == kind}


def num(v):
    return float(v or 0)


def trade(t, d, partner, lines, post=True, sp=None):
    """lines: (item, qty, price, job, order_line, source_line)."""
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": partner, "partner_name": None, "partner_address": None,
         "contact_person": None, "description": f"{t} {d}", "header_account": None, "invoice_series": None, "invoice_no": None, "invoice_date": None,
         "due_date": None, "order_id": None, "attachments_count": 0, "post": post, "currency": "VND", "exchange_rate": 1, "salesperson_id": sp,
         "lines": [{"item_id": it, "warehouse_id": st["wh"], "to_warehouse_id": None, "description": None, "vat_rate": 10, "discount_rate": None,
                    "discount_amount": None, "account": None, "job_id": job, "quantity": q, "unit_price": p, "order_line_id": ol, "source_line_id": src}
                   for it, q, p, job, ol, src in lines]}
    return call("POST", "/trade-vouchers", b)["id"]


def le(where):
    return float(sql(f"select coalesce(sum(debit), 0)::text || ' ' || coalesce(sum(credit), 0)::text from ledger_entries where company_id = {st['cid']} and {where}")
                 .split()[0]), float(sql(f"select coalesce(sum(credit), 0) from ledger_entries where company_id = {st['cid']} and {where}"))


step = sys.argv[1]
CODES = ["sales/sales-analysis", "purchase/purchase-analysis", "inventory/stock-analysis", "gl/expense-analysis", "gl/revenue-analysis", "cash/cash-analysis",
         "ar/debt-analysis", "project/job-analysis", "assets/asset-analysis", "sales/order-analysis"]

if step == "run":
    A = login("admin", "Admin@123")
    st.update({"audit_from": int(sql("select coalesce(max(id), 0) from audit_log")), "cl_from": int(sql("select coalesce(max(id), 0) from change_log"))})
    save()
    cid = call("POST", "/companies", {"code": "T240", "name": "Don vi thu dong co bao cao", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, cid=1)["id"]
    st["cid"] = cid; save()
    st["wh"] = call("POST", "/warehouses", {"code": "K1", "name": "Kho mot", "address": None, "keeper": None, "inventory_account": None, "partner_id": None,
                                            "is_active": True})["id"]
    P = {}
    for code, name, kind in (("KH01", "Khach mot", "c"), ("KH02", "Khach hai", "c"), ("NCC01", "Nha cung cap", "s"), ("NV01", "Nhan vien ban", "e")):
        P[code] = call("POST", "/partners", {"code": code, "name": name, "is_customer": kind == "c", "is_supplier": kind == "s", "is_employee": kind == "e",
                                             "is_active": True})["id"]
    base = {"unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"}
    H1 = call("POST", "/items", dict(base, code="H1", name="Hang mot"))["id"]
    H2 = call("POST", "/items", dict(base, code="H2", name="Hang hai"))["id"]
    J = call("POST", "/jobs", {"code": "VV01", "name": "Vu viec mot", "is_active": True})["id"]
    st["data"] = {"P": P, "H1": H1, "H2": H2, "J": J}; save()

    # Dữ liệu: mua 2 dòng (đã ghi) + 1 nháp; đơn bán 40 H1; bán 30 H1 theo đơn (vụ việc) + 10 H2 (đã ghi) + 1 nháp; trả lại 3 H1; thu tiền khách.
    trade("MH", "2026-02-01", P["NCC01"], [(H1, 100, 100_000, None, None, None), (H2, 50, 200_000, None, None, None)])
    trade("MH", "2026-02-05", P["NCC01"], [(H1, 10, 100_000, None, None, None)], post=False)
    so = call("POST", "/orders", {"kind": "SO", "order_no": None, "order_date": "2026-02-20", "delivery_date": "2026-03-31", "partner_id": P["KH01"],
                                  "description": "SO thu 240", "status": "open", "currency": "VND", "exchange_rate": 1, "salesperson_id": P["NV01"],
                                  "lines": [{"item_id": H1, "quantity": 40, "unit_price": 150_000, "description": None, "discount_rate": None,
                                             "discount_amount": None, "vat_rate": 10}]})["id"]
    ol = call("GET", f"/orders/{so}")["lines"][0]["id"]
    hd = trade("HD", "2026-03-01", P["KH01"], [(H1, 30, 150_000, J, ol, None), (H2, 10, 300_000, None, None, None)], sp=P["NV01"])
    trade("HD", "2026-03-05", P["KH02"], [(H2, 5, 300_000, None, None, None)], post=False)
    src = call("GET", f"/trade-vouchers/{hd}")["lines"][0]["id"]
    trade("TL", "2026-03-10", P["KH01"], [(H1, 3, 150_000, J, None, src)])
    call("POST", "/vouchers", {"voucher_type": "PT", "voucher_no": None, "voucher_date": "2026-03-15", "posting_date": "2026-03-15", "partner_id": P["KH01"],
                               "partner_name": None, "partner_address": None, "contact_person": None, "description": "Thu tien khach", "currency": None,
                               "exchange_rate": None, "bank_account_id": None, "header_account": "1111", "attachments_count": 0, "post": True,
                               "lines": [{"debit_account": "1111", "credit_account": "131", "amount": 2_000_000, "description": "Thu KH01",
                                          "partner_id": P["KH01"], "job_id": None, "vat_rate": None, "vat_base": None}]})

    # 0. Khai báo: đủ 10 báo cáo cho quản trị.
    defs = {d["def"]["code"]: d for d in call("GET", "/report-engine/defs")}
    check(sorted(defs) == sorted(CODES) and all(d["can_export"] for d in defs.values()), "defs: đủ 10 báo cáo, quản trị xuất được")
    check(defs["sales/sales-analysis"]["def"]["draft_option"] and not defs["gl/expense-analysis"]["def"]["draft_option"],
          "tuỳ chọn gồm chứng từ nháp chỉ ở báo cáo theo dòng hàng")

    # 1. Doanh số: 30×150k + 10×300k − 3×150k = 7.050.000; nháp thêm 5×300k.
    s = run("sales/sales-analysis", group1="item")
    t = total(s)
    check(num(t["revenue"]) == 7_050_000 and num(t["qty"]) == 37, f"doanh số đã ghi sổ (trả lại trừ đi): {t['revenue']} / SL {t['qty']}")
    by = rows(s)
    check(num(by["H1 - Hang mot"]["qty"]) == 27 and num(by["H2 - Hang hai"]["revenue"]) == 3_000_000, "cộng theo mặt hàng: H1 SL 27, H2 3.000.000")
    check(abs(num(t["margin"]) - round((num(t["revenue"]) - num(t["cost"])) / num(t["revenue"]) * 100, 2)) < 0.011, f"% lãi gộp tính lại từ tổng: {t['margin']}")
    d = total(run("sales/sales-analysis", group1="item", draft=True))
    check(num(d["revenue"]) == 8_550_000, f"gồm chứng từ chưa ghi sổ: {d['revenue']}")
    s2 = run("sales/sales-analysis", group1="salesperson", group2="item", detail=True)
    kinds = [r["kind"] for r in s2["rows"]]
    check(kinds[0] == "group" and s2["rows"][0]["level"] == 1 and "detail" in kinds and kinds[-1] == "total", "2 cấp + chi tiết: nhóm → nhóm 2 → chi tiết → tổng cộng")
    check(rows(s2, "group").get("NV01 - Nhan vien ban", {}).get("revenue") is not None, "cộng theo nhân viên bán hàng")
    f = total(run("sales/sales-analysis", group1="item", f_partner=P["KH02"], draft=True))
    check(num(f["revenue"]) == 1_500_000, "lọc khách hàng KH02 (chỉ chứng từ nháp)")

    # 2. Mua hàng: 10.000.000 + 10.000.000; nháp thêm 1.000.000; giá bình quân = tổng / SL.
    p = total(run("purchase/purchase-analysis", group1="partner"))
    check(num(p["goods"]) == 20_000_000 and num(p["qty"]) == 150, f"mua hàng đã ghi: {p['goods']}")
    check(abs(num(p["avg_price"]) - num(p["total"]) / 150) < 0.01, f"giá bình quân {p['avg_price']}")
    check(num(total(run("purchase/purchase-analysis", group1="partner", draft=True))["goods"]) == 21_000_000, "mua hàng gồm nháp")

    # 3. Kho: đối chiếu sổ kho.
    k = run("inventory/stock-analysis", group1="item")
    sk = sql(f"select sum(qty_in)::numeric(18,3)||' '||sum(qty_out)::numeric(18,3)||' '||sum(value_in)::numeric(18,0)||' '||sum(value_out)::numeric(18,0) "
             f"from stock_entries where company_id = {cid} and item_id = {H1}").split()
    h1 = rows(k)["H1 - Hang mot"]
    check([num(h1["qty_in"]), num(h1["qty_out"]), num(h1["value_in"]), num(h1["value_out"])] == [float(x) for x in sk],
          f"H1 nhập {h1['qty_in']} / xuất {h1['qty_out']} khớp sổ kho")
    check(num(h1["qty_in"]) == 103 and num(h1["qty_out"]) == 30, "H1: nhập 100 + trả lại 3, xuất 30 (phiếu nháp không vào kho)")
    # Gồm chứng từ chưa ghi sổ (1d): dòng hàng phiếu nháp — MH nháp nhập 10 H1, HD nháp xuất 5 H2; giá trị theo giá tạm lúc lưu (cost_amount của dòng).
    kd = rows(run("inventory/stock-analysis", group1="item", draft=True))
    dv = sql(f"select coalesce(sum(t.cost_amount), 0)::numeric(18,0) from trade_lines t join vouchers v on v.id = t.voucher_id "
             f"where v.company_id = {cid} and v.status = 'draft' and v.voucher_type = 'MH' and t.item_id = {H1}")
    check(num(kd["H1 - Hang mot"]["qty_in"]) == 113 and num(kd["H1 - Hang mot"]["value_in"]) == num(h1["value_in"]) + float(dv),
          f"gồm nháp: H1 nhập 103 + 10 (MH nháp), giá trị + {dv}")
    check(num(kd["H2 - Hang hai"]["qty_out"]) == num(rows(k)["H2 - Hang hai"]["qty_out"]) + 5, "gồm nháp: H2 xuất thêm 5 (HD nháp)")
    check(num(total(run("inventory/stock-analysis", group1="item", draft=True, f_item=H2))["qty_in"]) == num(rows(k)["H2 - Hang hai"]["qty_in"]),
          "gồm nháp + lọc H2: không có nhập nháp")

    # 4. Chi phí: 632 thuần = giá vốn của doanh số.
    e = run("gl/expense-analysis", group1="account1")
    check(abs(num(rows(e)["632 - " + sql(f"select name from accounts where company_id = {cid} and code = '632'")]["net"]) - num(t["cost"])) < 1,
          f"chi phí 632 thuần = giá vốn doanh số {t['cost']}")
    check(run("gl/expense-analysis", group1="account1", draft=True, expect=400)["message"].startswith("Báo cáo này chỉ lấy"), "sổ cái chỉ đã ghi sổ")

    # 5. Doanh thu sổ cái = doanh số thuần.
    rv = total(run("gl/revenue-analysis", group1="account1"))
    check(abs(num(rv["net"]) - 7_050_000) < 1, f"doanh thu thuần sổ cái {rv['net']} = doanh số")

    # 6. Thu – chi tiền: thu 2.000.000 đối ứng 131.
    c = run("cash/cash-analysis", group1="account", group2="contra")
    check(num(total(c)["debit"]) == 2_000_000 and any(l.startswith("131") for l in rows(c)), "thu tiền 2.000.000, cấp 2 theo TK đối ứng 131")

    # 7. Công nợ: đối chiếu sổ cái 131.
    dbt = rows(run("ar/debt-analysis", group1="account"))
    d131 = [v for k2, v in dbt.items() if k2.startswith("131")][0]
    dr, cr = le("account like '131%'")
    check(num(d131["debit"]) == dr and num(d131["credit"]) == cr, f"131: Nợ {d131['debit']} / Có {d131['credit']} khớp sổ cái")

    # 8. Vụ việc = Kết quả kinh doanh theo vụ việc.
    j = rows(run("project/job-analysis", group1="job"))["VV01 - Vu viec mot"]
    pl = [x for x in call("GET", "/reports/pl-by-job?from=2026-01-01&to=2026-12-31") if x["job_id"] == J][0]
    check(num(j["rev"]) == num(pl["net_revenue"]) and num(j["cogs"]) == num(pl["cogs"]) and num(j["rev"]) == 4_050_000,
          f"VV01: doanh thu thuần {j['rev']}, giá vốn {j['cogs']} khớp báo cáo theo vụ việc")

    # 9. Đơn hàng = Tình hình thực hiện đơn.
    o = rows(run("sales/order-analysis", group1="order"))
    oc = list(o.values())[0]
    prog = call("GET", "/reports/order-progress?kind=SO&from=2026-01-01&to=2026-12-31")[0]
    check(num(oc["qty"]) == 40 and num(oc["invoiced"]) == num(prog["invoiced_qty"]) == 30 and num(oc["remaining"]) == num(prog["remaining_qty"]) == 10,
          f"đơn bán: đặt 40, đã xuất HĐ {oc['invoiced']}, còn {oc['remaining']} khớp tình hình thực hiện đơn")
    check(num(oc["remaining_value"]) == num(prog["remaining_value"]), f"giá trị còn lại {oc['remaining_value']}")
    check(total(run("sales/order-analysis", group1="partner", f_kind="PO"))["qty"] in (0, 0.0), "đơn mua: không có")
    check(run("sales/order-analysis", group1="partner", f_kind="XX", expect=400) is not None, "loại đơn lạ → 400")

    # 10. TSCĐ (đơn vị 1, chỉ đọc) = Tình hình tăng giảm tài sản (cuối kỳ).
    a = total(run("assets/asset-analysis", cid=1, group1="category"))
    mv = call("GET", "/reports/asset-movement?kind=fixed&from=2026-01-01&to=2026-12-31", cid=1)
    mrows = mv["rows"] if isinstance(mv, dict) else mv
    ccost, cacc, cdep = (sum(num(r[k]) for r in mrows) for k in ("close_cost", "close_acc", "depreciation"))
    check(abs(num(a["cost"]) - ccost) < 1 and abs(num(a["acc"]) - cacc) < 1 and abs(num(a["dep"]) - cdep) < 1,
          f"TSCĐ: nguyên giá {a['cost']}, hao mòn {a['acc']}, khấu hao kỳ {a['dep']} khớp tình hình tăng giảm")

    # 11. Kiểm tham số.
    run("sales/sales-analysis", group1="zz", expect=400)
    run("sales/sales-analysis", group2="item", expect=400)
    run("sales/sales-analysis", group1="item", group2="item", expect=400)
    run("sales/sales-analysis", f_partner="1 or 1=1", expect=400)
    run("gl/expense-analysis", f_account="6'--", expect=400)
    run("sales/sales-analysis", **{"from": "2026-12-01", "to": "2026-01-01"}, expect=400)
    check(num(total(run("gl/expense-analysis", group1="account", f_account="632"))["debit"]) > 0, "lọc đầu số tài khoản 632")
    nog = run("sales/sales-analysis")
    check(nog["detail"] and all(r["kind"] in ("detail", "total") for r in nog["rows"]), "không cộng nhóm → liệt kê từng dòng + tổng cộng")
    check(all(r["kind"] != "total" for r in run("sales/sales-analysis", group1="item", total=False)["rows"]), "bỏ dòng TỔNG CỘNG")

    # 11b. Sắp theo chỉ tiêu + giới hạn N nhóm đầu (phần còn lại gộp một dòng, TỔNG CỘNG giữ nguyên).
    srt = run("sales/sales-analysis", group1="item", sort="revenue", desc=True)
    vals = [num(r["cells"]["revenue"]) for r in srt["rows"] if r["kind"] == "row"]
    check(len(vals) >= 2 and vals == sorted(vals, reverse=True) and srt["sort"] == "Doanh thu thuần" and srt["desc"], f"sắp doanh số giảm dần {vals}")
    vals = [num(r["cells"]["revenue"]) for r in run("sales/sales-analysis", group1="item", sort="revenue", desc=False)["rows"] if r["kind"] == "row"]
    check(vals == sorted(vals), f"sắp doanh số tăng dần {vals}")
    mg = [r["cells"]["margin"] for r in run("sales/sales-analysis", group1="item", sort="margin")["rows"] if r["kind"] == "row"]
    mgv = [num(x) for x in mg if x is not None]
    check(mgv == sorted(mgv, reverse=True) and (None not in mg or mg.index(None) >= len(mgv)), f"sắp theo % lãi gộp (tính lại), ô trống cuối {mg}")
    tp = run("sales/sales-analysis", group1="item", sort="revenue", top=1)
    main_ = [r for r in tp["rows"] if r["kind"] == "row"]
    oth = [r for r in tp["rows"] if r["kind"] == "other"]
    check(len(main_) == 1 and len(oth) == 1 and num(main_[0]["cells"]["revenue"]) == max(vals) and tp["top"] == 1,
          f"1 nhóm đầu: {main_[0]['label']} + {oth[0]['label'] if oth else '?'}")
    check(abs(num(main_[0]["cells"]["revenue"]) + num(oth[0]["cells"]["revenue"]) - num(total(tp)["revenue"])) < 1
          and num(total(tp)["revenue"]) == 7_050_000, "nhóm đầu + các nhóm còn lại = TỔNG CỘNG")
    tpd = run("sales/sales-analysis", group1="item", sort="revenue", top=1, detail=True)
    k = [r["kind"] for r in tpd["rows"]]
    check(k[0] == "group" and "detail" in k and k[-2:] == ["other", "total"], "Top N có dòng chi tiết: nhóm giữ lại có chi tiết, dòng gộp không")
    run("sales/sales-analysis", group1="item", top=1, expect=400)
    run("sales/sales-analysis", sort="revenue", top=1, expect=400)
    run("sales/sales-analysis", group1="item", sort="zz", expect=400)
    run("sales/sales-analysis", group1="item", sort="revenue", top=0, expect=400)
    a2 = run("assets/asset-analysis", cid=1, group1="category", sort="cost")
    av = [num(r["cells"]["cost"]) for r in a2["rows"] if r["kind"] == "row"]
    check(av == sorted(av, reverse=True), "nguồn C# (TSCĐ) cũng sắp theo chỉ tiêu")

    # 11c. So sánh kỳ: kho tháng 3 so với kỳ trước (tháng 2) — từng nhóm khớp lần chạy riêng tháng 2; nhóm chỉ có ở kỳ so sánh vẫn hiện.
    m3 = {"from": "2026-03-01", "to": "2026-03-31"}
    cp = run("inventory/stock-analysis", group1="item", compare="prev", cmp_measure="qty_in", **m3)
    feb = rows(run("inventory/stock-analysis", group1="item", **{"from": "2026-02-01", "to": "2026-02-28"}))
    check(cp["compare"]["from"].startswith("2026-02-01") and cp["compare"]["to"].startswith("2026-02-28") and cp["compare"]["label"] == "Kỳ trước"
          and [c["code"] for c in cp["compare"]["columns"]] == ["cmp", "cmp_diff", "cmp_pct"], f"kỳ trước của tháng 3 = tháng 2 {cp['compare']['from'][:10]}")
    cr = rows(cp)
    check(set(feb) <= set(cr) and all(num(cr[k]["cmp"]) == num(feb[k]["qty_in"]) for k in feb), "cột kỳ trước = báo cáo chạy riêng tháng 2 (từng mặt hàng)")
    h1c = cr["H1 - Hang mot"]
    check(num(h1c["qty_in"]) == 3 and num(h1c["cmp"]) == 100 and num(h1c["cmp_diff"]) == -97 and num(h1c["cmp_pct"]) == -97,
          f"H1: nhập 3 so với 100 → chênh lệch {h1c['cmp_diff']}, {h1c['cmp_pct']}%")
    check(num(total(cp)["cmp"]) == sum(num(v["qty_in"]) for v in feb.values()), "TỔNG CỘNG kỳ trước")
    srtc = [num(r["cells"]["cmp_diff"]) for r in run("inventory/stock-analysis", group1="item", compare="prev", cmp_measure="qty_in", sort="cmp_diff",
                                                     desc=False, **m3)["rows"] if r["kind"] == "row"]
    check(srtc == sorted(srtc), f"sắp theo chênh lệch tăng dần {srtc}")
    yr = run("sales/sales-analysis", group1="item", compare="year", cmp_measure="margin")
    check(yr["compare"]["from"].startswith("2025-01-01") and all(r["cells"]["cmp"] is None and r["cells"]["cmp_diff"] is None for r in yr["rows"])
          and [c["code"] for c in yr["compare"]["columns"]] == ["cmp", "cmp_diff"], "cùng kỳ năm trước không có số liệu: % lãi gộp kỳ so sánh trống, không cột %")
    # Kỳ tự chọn: tháng 3 so với quý 1 (khác độ dài, chồng lên kỳ này) — cột so sánh = báo cáo chạy riêng quý 1.
    q1 = rows(run("inventory/stock-analysis", group1="item", **{"from": "2026-01-01", "to": "2026-03-31"}))
    cu = run("inventory/stock-analysis", group1="item", compare="custom", cmp_measure="qty_in", cmp_from="2026-01-01", cmp_to="2026-03-31", **m3)
    cur_ = rows(cu)
    check(cu["compare"]["mode"] == "custom" and cu["compare"]["from"].startswith("2026-01-01") and cu["compare"]["to"].startswith("2026-03-31")
          and cu["compare"]["label"] == "Kỳ so sánh" and cu["compare"]["columns"][0]["label"].endswith("kỳ so sánh")
          and all(num(cur_[k]["cmp"]) == num(q1[k]["qty_in"]) for k in q1), "kỳ tự chọn: cột so sánh = báo cáo chạy riêng quý 1")
    run("inventory/stock-analysis", group1="item", compare="custom", cmp_measure="qty_in", cmp_from="2026-01-01", **m3, expect=400)
    run("inventory/stock-analysis", group1="item", compare="custom", cmp_measure="qty_in", cmp_from="2026-04-01", cmp_to="2026-03-31", **m3, expect=400)
    run("inventory/stock-analysis", group1="item", compare="prev", cmp_measure="qty_in", cmp_from="2026-01-01", cmp_to="2026-03-31", **m3, expect=400)
    run("inventory/stock-analysis", group1="item", compare="custom", cmp_measure="qty_in", cmp_from="31/12/2026", cmp_to="2026-03-31", **m3, expect=400)
    # Nhiều chỉ tiêu: SL nhập + giá trị xuất so với tháng 2 — chỉ tiêu đầu giữ mã cũ, chỉ tiêu sau có hậu tố; số khớp từng lần so sánh một chỉ tiêu.
    mm = run("inventory/stock-analysis", group1="item", compare="prev", cmp_measure="qty_in,value_out", sort="cmp_diff.value_out", **m3)
    one = rows(run("inventory/stock-analysis", group1="item", compare="prev", cmp_measure="value_out", **m3))
    mr = rows(mm)
    check(mm["compare"]["measures"] == ["qty_in", "value_out"]
          and [(c["code"], c["measure"]) for c in mm["compare"]["columns"]] == [("cmp", "qty_in"), ("cmp_diff", "qty_in"), ("cmp_pct", "qty_in"),
                                                                             ("cmp.value_out", "value_out"), ("cmp_diff.value_out", "value_out"), ("cmp_pct.value_out", "value_out")]
          and all(num(mr[k]["cmp"]) == num(cr[k]["cmp"]) and num(mr[k]["cmp.value_out"]) == num(one[k]["cmp"])
                  and num(mr[k]["cmp_diff.value_out"]) == num(one[k]["cmp_diff"]) for k in one),
          "2 chỉ tiêu so sánh: mã cột + số khớp so sánh từng chỉ tiêu")
    sv = [num(r["cells"]["cmp_diff.value_out"]) for r in mm["rows"] if r["kind"] == "row"]
    check(sv == sorted(sv, reverse=True), f"sắp theo chênh lệch giá trị xuất {sv}")
    run("inventory/stock-analysis", group1="item", compare="prev", cmp_measure="qty_in,qty_in", **m3, expect=400)
    run("inventory/stock-analysis", group1="item", compare="prev", cmp_measure="qty_in,zz", **m3, expect=400)
    run("inventory/stock-analysis", group1="item", compare="prev", cmp_measure="qty_in", sort="cmp_diff.value_out", **m3, expect=400)
    run("sales/sales-analysis", group1="item", detail=True, compare="year", cmp_measure="revenue", expect=400)
    run("sales/sales-analysis", group1="month", compare="custom", cmp_measure="revenue", cmp_from="2025-01-15", cmp_to="2025-12-31", expect=400)
    # Cộng nhóm theo tháng: kỳ so sánh dời đúng số tháng chênh — tháng 01–03/2026 so với 12/2025–02/2026 (lùi 1 tháng): tháng 3 ↔ tháng 2, tháng 2 ↔ tháng 1.
    q1m = {"from": "2026-01-01", "to": "2026-03-31"}
    mon = rows(run("inventory/stock-analysis", group1="month", **q1m))
    sm = rows(run("inventory/stock-analysis", group1="month", compare="custom", cmp_measure="qty_in", cmp_from="2025-12-01", cmp_to="2026-02-28", **q1m))
    qin = lambda d, k: num(d[k]["qty_in"]) if k in d else 0
    check(num(sm["Tháng 03/2026"]["cmp"]) == qin(mon, "Tháng 02/2026") and num(sm["Tháng 02/2026"]["cmp"] or 0) == qin(mon, "Tháng 01/2026")
          and "Tháng 12/2025" not in sm and all(k.endswith("/2026") or k == "TỔNG CỘNG" for k in sm),
          f"theo tháng: tháng 3 so tháng 2 ({sm['Tháng 03/2026']['cmp']}), nhãn theo kỳ này: {list(sm)}")
    ym = run("sales/sales-analysis", group1="month", compare="year", cmp_measure="revenue")
    check(ym["compare"]["from"].startswith("2025-01-01") and all(r["cells"]["cmp"] in (None, 0) for r in ym["rows"]), "theo tháng, cùng kỳ năm trước (2025 không có số) → được")
    run("sales/sales-analysis", group1="item", compare="year", expect=400)
    run("sales/sales-analysis", group1="item", compare="year", cmp_measure="margin", sort="cmp_pct", expect=400)
    a3 = run("assets/asset-analysis", cid=1, group1="category", compare="year", cmp_measure="cost")
    check(abs(num(total(a3)["cmp"]) - num(total(run("assets/asset-analysis", cid=1, group1="category", **{"from": "2025-01-01", "to": "2025-12-31"}))["cost"])) < 1,
          "nguồn C# (TSCĐ): nguyên giá cùng kỳ năm trước = chạy riêng năm 2025")

    # 11d. Xuất Excel phía máy chủ (dùng khi màn hình bị cắt 20.000 dòng): cùng số liệu với /run, cột theo lựa chọn web, kiểm tham số, ghi nhật ký xuất.
    n_exp = int(sql(f"select count(*) from report_usage where company_id = {cid} and action = 'export'"))
    qd = {"from": "2026-01-01", "to": "2026-12-31", "group1": "item", "detail": True, "f_partner": None}
    scr = run("sales/sales-analysis", group1="item", detail=True)
    check(scr["export_max_rows"] == 500000 and not scr["truncated"], "run trả export_max_rows 500.000")
    ws = sheet(xlsx("sales/sales-analysis", {"query": qd, "columns": ["label", "doc_date", "voucher_no", "qty", "revenue"], "title": "DOANH SO THU",
                                              "subtitle": "Tu ngay 01/01/2026", "label_title": "Mat hang", "file_name": "t240"}))
    hdr = next(i for i, r in enumerate(ws) if r and r[0] == "Mat hang")
    body = [r for r in ws[hdr + 1:] if any(v is not None for v in r)]
    check(ws[hdr][:5] == ["Mat hang", "Ngày", "Số chứng từ", "Số lượng", "Doanh thu thuần"] and len(ws[hdr]) == 5, f"cột theo lựa chọn: {ws[hdr]}")
    check(len(body) == len(scr["rows"]) and body[-1][0] == "TỔNG CỘNG" and abs(float(body[-1][4]) - 7_050_000) < 1,
          f"Excel máy chủ: {len(body)} dòng = màn hình, TỔNG CỘNG {body[-1][4]}")
    check(any(str(r[0]).startswith("      ") and r[2] for r in body), "dòng chi tiết thụt lề, có số chứng từ")
    ws = sheet(xlsx("inventory/stock-analysis", {"query": {"from": "2026-03-01", "to": "2026-03-31", "group1": "item", "compare": "prev", "cmp_measure": "qty_in"},
                                                 "columns": []}))
    hdr = next(i for i, r in enumerate(ws) if r and "Chênh lệch" in r)
    check(ws[hdr].index("Chênh lệch") == ws[hdr].index("SL nhập") + 2, f"so sánh kỳ: cột so sánh ngay sau SL nhập {ws[hdr]}")
    ws = sheet(xlsx("inventory/stock-analysis", {"query": {"from": "2026-03-01", "to": "2026-03-31", "group1": "item", "compare": "custom", "cmp_measure": "qty_in",
                                                           "cmp_from": "2026-01-01", "cmp_to": "2026-03-31"}, "columns": []}))
    hdr = next(i for i, r in enumerate(ws) if r and "Chênh lệch" in r)
    check("SL nhập kỳ so sánh" in ws[hdr], f"Excel kỳ tự chọn: cột {ws[hdr]}")
    ws = sheet(xlsx("inventory/stock-analysis", {"query": {"from": "2026-03-01", "to": "2026-03-31", "group1": "item", "compare": "prev", "cmp_measure": "qty_in,value_out"},
                                                 "columns": []}))
    hdr = next(i for i, r in enumerate(ws) if r and "Chênh lệch giá trị xuất" in r)
    h = ws[hdr]
    check(h.index("Giá trị xuất kỳ trước") == h.index("Giá trị xuất") + 1 and h.index("Chênh lệch SL nhập") == h.index("SL nhập") + 2,
          f"Excel 2 chỉ tiêu: cột so sánh sau từng chỉ tiêu {h}")
    xlsx("sales/sales-analysis", {"query": qd, "columns": ["label", "zz"]}, expect=400)
    xlsx("sales/sales-analysis", {"query": {"to": "2026-12-31"}}, expect=400)
    xlsx("sales/sales-analysis", {"query": dict(qd, group1="zz")}, expect=400)
    check(int(sql(f"select count(*) from report_usage where company_id = {cid} and action = 'export' and report_code = 'sales/sales-analysis'")) >= n_exp + 1,
          "lần xuất ghi nhật ký xuất của báo cáo")

    # 11e. Kiểm tra dữ liệu trước khi xuất: chứng từ nháp theo loại của báo cáo (cảnh báo / lưu ý khi đã gồm nháp), kỳ chưa khoá, khai theo báo cáo.
    def chk(code_, expect=200, token=None, cid=None, **q):
        q.setdefault("from", "2026-01-01"); q.setdefault("to", "2026-12-31")
        qs = urllib.parse.urlencode({k: (str(v).lower() if isinstance(v, bool) else v) for k, v in q.items() if v is not None})
        return call("GET", f"/report-engine/{code_}/check?{qs}", expect=expect, token=token, cid=cid)
    ck = {i["key"]: i for i in chk("sales/sales-analysis")["items"]}
    check(ck["drafts"]["severity"] == "warn" and ck["drafts"]["count"] == 1 and ck["drafts"]["route"] == "gl/post-batch",
          f"doanh số: 1 hoá đơn nháp (chỉ HD / TL) → cảnh báo: {ck['drafts']['title']} — {ck['drafts']['detail']}")
    check(ck["open-periods"]["severity"] == "info" and ck["open-periods"]["count"] == 12, "12 tháng 2026 chưa khoá → lưu ý")
    ck = {i["key"]: i for i in chk("sales/sales-analysis", draft=True)["items"]}
    check(ck["drafts"]["severity"] == "info", "đã gồm chứng từ chưa ghi sổ → chỉ lưu ý")
    check({i["key"]: i for i in chk("purchase/purchase-analysis")["items"]}["drafts"]["count"] == 1, "mua hàng: 1 hoá đơn mua nháp (MH / TM / CP)")
    sql(f"insert into cost_recalc_state (company_id, dirty_from) values ({cid}, '2026-03-01') on conflict (company_id) do update set dirty_from = '2026-03-01'")
    cr = {i["key"]: i for i in chk("sales/sales-analysis")["items"]}.get("cost-recalc")
    check(cr is not None and cr["severity"] == "warn" and cr["count"] == 2 and "01/03/2026" in cr["detail"] and cr["route"] == "inventory/recalc-cost",
          "giá xuất cần tính lại từ 01/03 → doanh số cảnh báo 2 dòng xuất kho trong kỳ")
    check("cost-recalc" not in {i["key"] for i in chk("purchase/purchase-analysis")["items"]}, "mua hàng không khai kiểm tra giá xuất")
    check("cost-recalc" not in {i["key"] for i in chk("sales/sales-analysis", **{"from": "2026-01-01", "to": "2026-02-28"})["items"]},
          "kỳ trước ngày cần tính lại → không cảnh báo")
    check({i["key"]: i for i in chk("inventory/stock-analysis")["items"]}["drafts"]["count"] == 2, "kho: 2 chứng từ hàng nháp (HD + MH)")
    check({i["key"]: i for i in chk("gl/expense-analysis")["items"]}["drafts"]["count"] == 2, "sổ cái: mọi loại chứng từ nháp")
    check("drafts" not in {i["key"] for i in chk("sales/sales-analysis", **{"from": "2026-04-01", "to": "2026-04-30"})["items"]}, "tháng 4 không có nháp")
    # Theo điều kiện lọc (1b): hoá đơn nháp là của KH02, chỉ có mặt hàng H2; dòng xuất chưa tính giá: H1 + H2 (mỗi mặt hàng 1).
    check("drafts" not in {i["key"] for i in chk("sales/sales-analysis", f_partner=P["KH01"])["items"]}, "lọc KH01 → không nháp")
    d2 = {i["key"]: i for i in chk("sales/sales-analysis", f_partner=P["KH02"])["items"]}["drafts"]
    check(d2["count"] == 1 and d2["title"].endswith("(theo điều kiện lọc)"), f"lọc KH02 → 1 nháp: {d2['title']}")
    check("drafts" not in {i["key"] for i in chk("sales/sales-analysis", f_item=H1)["items"]}, "lọc mặt hàng H1 → không nháp")
    ci = {i["key"]: i for i in chk("sales/sales-analysis", f_item=H2)["items"]}
    check(ci["drafts"]["count"] == 1 and ci["cost-recalc"]["count"] == 1, "lọc H2 → 1 nháp, 1 dòng xuất chưa tính giá")
    check(chk("sales/sales-analysis", f_item=H1)["items"] and {i["key"]: i for i in chk("sales/sales-analysis", f_item=H1)["items"]}["cost-recalc"]["count"] == 1,
          "lọc H1 → 1 dòng xuất chưa tính giá")
    chk("sales/sales-analysis", f_partner="abc", expect=400)
    # Có so sánh kỳ → kiểm cả kỳ so sánh: tháng 4 (không nháp) so với cả năm 2026 (1 hoá đơn nháp) → cảnh báo ghi kèm kỳ so sánh.
    apr = {"from": "2026-04-01", "to": "2026-04-30"}
    cc = {i["key"]: i for i in chk("sales/sales-analysis", compare="custom", cmp_from="2026-01-01", cmp_to="2026-12-31", **apr)["items"]}
    check("drafts" not in cc and cc["cmp-drafts"]["severity"] == "warn" and cc["cmp-drafts"]["count"] == 1
          and cc["cmp-drafts"]["title"].endswith("(kỳ so sánh 01/01/2026 – 31/12/2026)"), f"kỳ so sánh có nháp → cảnh báo: {cc['cmp-drafts']['title']}")
    oy = chk("sales/order-analysis", compare="year", **apr)["items"]
    check(len(oy) == 1 and oy[0]["severity"] == "ok" and "Đã xét cả kỳ so sánh 01/04/2025 – 30/04/2025" in oy[0]["detail"], "không vấn đề cả hai kỳ → ok, ghi đã xét kỳ so sánh")
    chk("sales/sales-analysis", compare="custom", cmp_from="2026-01-01", **apr, expect=400)
    chk("sales/sales-analysis", compare="year", cmp_from="2026-01-01", cmp_to="2026-01-31", **apr, expect=400)
    o = chk("sales/order-analysis")["items"]
    check(len(o) == 1 and o[0]["severity"] == "ok", "đơn hàng: không có kiểm tra sổ sách → ok")
    sql(f"insert into fiscal_periods (company_id, year, month, is_locked) values ({cid}, 2026, 1, true) on conflict (company_id, year, month) do update set is_locked = true")
    op = {i["key"]: i for i in chk("gl/revenue-analysis", **{"from": "2026-01-01", "to": "2026-03-31"})["items"]}["open-periods"]
    check(op["count"] == 2 and "02/2026, 03/2026" in op["detail"], f"khoá tháng 1 → còn 2 tháng mở: {op['detail']}")
    sql(f"delete from fiscal_periods where company_id = {cid}")
    chk("gl/expense-analysis", draft=True, expect=400)
    chk("sales/sales-analysis", **{"from": "2026-12-01", "to": "2026-01-01"}, expect=400)

    # Khấu hao / phân bổ chưa chạy: TSCĐ + CCDC dùng từ 01/01/2026. Chỉ tháng đã kết thúc (giờ Việt Nam). TSCĐ phân tích xét từ ngày bắt đầu dùng phần mềm,
    # chi phí phân tích chỉ các tháng trong kỳ và xét cả phân bổ CCDC.
    def fa(code_, kind):
        return call("POST", "/assets", {"kind": kind, "code": code_, "name": f"Tai san {code_}", "category": "May moc", "asset_account": "2112" if kind == "fixed" else "242",
                                        "dep_account": "2141" if kind == "fixed" else "242", "expense_account": "6422" if kind == "fixed" else "6423", "department": None,
                                        "job_id": None, "original_cost": 120_000_000 if kind == "fixed" else 2_400_000, "start_date": "2026-01-01",
                                        "months": 60 if kind == "fixed" else 12, "accumulated_opening": 0, "disposal_date": None, "note": None, "prorate_by_day": False})["id"]
    fa("TS240", "fixed"); fa("CC240", "tool")
    today = datetime.datetime.now(datetime.timezone(datetime.timedelta(hours=7))).date()
    ended = 12 if today.year > 2026 else today.month - 1           # số tháng năm 2026 đã kết thúc
    dk = {i["key"]: i for i in chk("assets/asset-analysis")["items"]}
    check(dk["depreciation"]["severity"] == "warn" and dk["depreciation"]["count"] == ended and "01/2026" in dk["depreciation"]["detail"]
          and dk["depreciation"]["route"] == "gl/period-end" and "allocation" not in dk, f"TSCĐ: {ended} tháng chưa trích khấu hao — {dk['depreciation']['detail']}")
    for mth in (1, 2, 3):
        call("POST", "/period-end/run", {"job": "depreciation", "year": 2026, "month": mth})
    dk = {i["key"]: i for i in chk("assets/asset-analysis", **{"from": "2026-06-01", "to": "2026-06-30"})["items"]}
    check(dk["depreciation"]["count"] == 3 and dk["depreciation"]["detail"].startswith("Tháng 04/2026, 05/2026, 06/2026"),
          f"đã trích tháng 1–3, xem tháng 6 → còn 04–06 (xét từ đầu vì có hao mòn luỹ kế): {dk['depreciation']['detail'][:40]}")
    ek = {i["key"]: i for i in chk("gl/expense-analysis", **{"from": "2026-01-01", "to": "2026-03-31"})["items"]}
    check("depreciation" not in ek and ek["allocation"]["count"] == 3 and ek["allocation"]["severity"] == "warn",
          "chi phí quý 1: khấu hao đủ, CCDC chưa phân bổ 3 tháng")
    ek = {i["key"]: i for i in chk("gl/expense-analysis", **{"from": "2026-04-01", "to": "2026-04-30"})["items"]}
    check(ek["depreciation"]["count"] == 1 and ek["allocation"]["count"] == 1, "chi phí tháng 4: chỉ xét tháng trong kỳ (1 tháng mỗi loại)")
    check("depreciation" not in {i["key"] for i in chk("sales/sales-analysis")["items"]}, "doanh số không khai kiểm tra khấu hao")
    ck = {i["key"]: i for i in chk("gl/expense-analysis", compare="year", **{"from": "2026-04-01", "to": "2026-04-30"})["items"]}
    check("cmp-depreciation" not in ck, "kỳ so sánh trước khi có tài sản → không cảnh báo khấu hao")
    # Thêm TSCĐ dùng từ 01/01 sau khi đã trích tháng 1–3 → 3 tháng đã trích chưa cập nhật; trích lại tháng 3 → còn tháng 1, 2.
    check("depreciation-stale" not in {i["key"] for i in chk("assets/asset-analysis")["items"]}, "chưa đổi tài sản → không báo khấu hao cũ")
    fa("TS240B", "fixed")
    sk = {i["key"]: i for i in chk("assets/asset-analysis", **{"from": "2026-06-01", "to": "2026-06-30"})["items"]}
    check(sk["depreciation-stale"]["count"] == 3 and sk["depreciation-stale"]["detail"].startswith("Tháng 01/2026, 02/2026, 03/2026")
          and sk["depreciation-stale"]["severity"] == "warn", f"thêm tài sản sau khi trích → TSCĐ (xét từ đầu) báo 3 tháng cũ: {sk['depreciation-stale']['title']}")
    check({i["key"]: i for i in chk("gl/expense-analysis", **{"from": "2026-02-01", "to": "2026-02-28"})["items"]}["depreciation-stale"]["count"] == 1,
          "chi phí tháng 2: chỉ tháng trong kỳ")
    call("POST", "/period-end/run", {"job": "depreciation", "year": 2026, "month": 3})
    sk = {i["key"]: i for i in chk("assets/asset-analysis")["items"]}
    check(sk["depreciation-stale"]["count"] == 2 and "03/2026" not in sk["depreciation-stale"]["detail"], "trích lại tháng 3 → còn tháng 1, 2")

    # Đối chiếu sổ cái (cùng truy vấn kiểm tra khoá sổ): ban đầu kho khớp sổ cái, công nợ đủ đối tượng; phiếu kế toán Nợ 1561 / Có 331 không đối tượng ngày 10/05
    # → kho lệch sổ cái TK 1561 (từ ngày 10/05), 1 dòng công nợ thiếu đối tượng (chỉ kỳ chứa ngày đó).
    check("stock-gl" not in {i["key"] for i in chk("inventory/stock-analysis")["items"]}, "kho khớp sổ cái → không báo")
    check("partner-gl" not in {i["key"] for i in chk("ar/debt-analysis")["items"]}, "công nợ đủ đối tượng → không báo")
    # (Phần mềm bắt chọn đối tượng cho TK 331 — dòng thiếu đối tượng chỉ có từ dữ liệu cũ / nhập ngoài: lập có đối tượng rồi bỏ đối tượng trên sổ cái bằng SQL.)
    pkv = call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": "2026-05-10", "posting_date": "2026-05-10", "partner_id": None,
                               "partner_name": None, "partner_address": None, "contact_person": None, "description": "Ghi thang kho", "currency": None,
                               "exchange_rate": None, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
                               "lines": [{"debit_account": "1561", "credit_account": "331", "amount": 700_000, "description": "Ghi thang kho",
                                          "partner_id": P["NCC01"], "job_id": None, "vat_rate": None, "vat_base": None}]})["id"]
    sql(f"update ledger_entries set partner_id = null where voucher_id = {pkv} and account = '331'")
    gk = {i["key"]: i for i in chk("inventory/stock-analysis")["items"]}
    check(gk["stock-gl"]["severity"] == "warn" and gk["stock-gl"]["count"] == 1 and "TK 1561" in gk["stock-gl"]["detail"] and "(lệch -700.000)" in gk["stock-gl"]["detail"]
          and gk["stock-gl"]["route"] == "inventory/stock-by-account", f"kho lệch sổ cái: {gk['stock-gl']['detail'][:80]}")
    check("stock-gl" not in {i["key"] for i in chk("inventory/stock-analysis", **{"from": "2026-01-01", "to": "2026-04-30"})["items"]}, "đến ngày trước 10/05 → khớp")
    pk = {i["key"]: i for i in chk("ar/debt-analysis")["items"]}
    check(pk["partner-gl"]["count"] == 1 and abs(pk["partner-gl"]["amount"] - 700_000) < 1 and "TK 331" in pk["partner-gl"]["detail"],
          f"công nợ thiếu đối tượng: {pk['partner-gl']['title']}")
    check("partner-gl" not in {i["key"] for i in chk("ar/debt-analysis", **{"from": "2026-06-01", "to": "2026-06-30"})["items"]}, "kỳ khác → không báo")
    check("stock-gl" not in {i["key"] for i in chk("sales/sales-analysis")["items"]}, "doanh số không khai đối chiếu sổ cái")

    # Đối chiếu sổ TSCĐ (1c): TS240 + TS240B (2112, mỗi cái 120tr) chưa hạch toán ghi tăng → 2112 lệch; 2141 khớp (khấu hao đã trích ghi sổ cái).
    ag = {i["key"]: i for i in chk("assets/asset-analysis")["items"]}.get("asset-gl")
    check(ag is not None and ag["severity"] == "warn" and ag["count"] == 1 and "TK 2112: sổ TSCĐ 240.000.000, sổ cái 0" in ag["detail"] and "2141" not in ag["detail"]
          and ag["route"] == "assets/register", f"TSCĐ chưa ghi tăng trên sổ cái: {ag and ag['detail'][:70]}")
    def pk_(d, debit, credit, amount, desc):
        return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": None,
                                          "partner_name": None, "partner_address": None, "contact_person": None, "description": desc, "currency": None,
                                          "exchange_rate": None, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
                                          "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": desc,
                                                     "partner_id": None, "job_id": None, "vat_rate": None, "vat_base": None}]})["id"]
    gt = pk_("2026-01-01", "2112", "4111", 240_000_000, "Ghi tang TSCD")
    check("asset-gl" not in {i["key"] for i in chk("assets/asset-analysis")["items"]}, "hạch toán ghi tăng 240tr → khớp")
    check("asset-gl" not in {i["key"] for i in chk("inventory/stock-analysis")["items"]}, "kho không khai đối chiếu TSCĐ")
    # Doanh thu: phiếu kế toán Có 5113 500.000 (ngoài hoá đơn) → lưu ý chênh thêm −500.000; có điều kiện lọc → bỏ qua.
    rv0 = {i["key"]: i for i in chk("sales/sales-analysis")["items"]}.get("revenue-gl")
    base = rv0["amount"] if rv0 else 0
    rvv = pk_("2026-05-10", "1111", "5113", 500_000, "Doanh thu ngoai hoa don")
    rv = {i["key"]: i for i in chk("sales/sales-analysis")["items"]}.get("revenue-gl")
    check(rv is not None and rv["severity"] == "info" and abs(rv["amount"] - (base - 500_000)) < 1 and rv["route"] == "gl/account-ledger",
          f"doanh thu ngoài hoá đơn → lưu ý chênh sổ cái 511 (trước {base}): {rv and rv['detail'][:90]}")
    check("revenue-gl" not in {i["key"] for i in chk("sales/sales-analysis", f_partner=P["KH01"])["items"]}, "có điều kiện lọc → không đối chiếu doanh thu")
    for vid in (gt, rvv):
        call("POST", f"/vouchers/{vid}/unpost", {}); call("DELETE", f"/vouchers/{vid}")
    check(({i["key"]: i for i in chk("sales/sales-analysis")["items"]}.get("revenue-gl") or {"amount": 0})["amount"] == base, "xoá phiếu → như cũ")

    # 12. Phân quyền theo cấu hình báo cáo.
    rid = call("POST", "/roles", {"code": "T240XEM", "name": "Xem 240", "permissions": ["report.view"]})["id"]
    st["roles"] = [rid]; save()
    uid = call("POST", "/users", {"must_change_password": False, "username": "t240a", "full_name": "T240A", "email": None, "password": "T240@pass1",
                                  "role_id": rid, "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    st["users"] = [uid]; save()
    U = login("t240a", "T240@pass1")
    check(len(call("GET", "/report-engine/defs", token=U)) == 10, "người có quyền xem báo cáo: thấy 10 báo cáo")
    run("sales/sales-analysis", group1="item", token=U)
    call("PUT", "/admin/report-center/settings", {"code": "sales/sales-analysis", "enabled": False, "can_export": True, "display_name": None, "role_ids": None})
    e = run("sales/sales-analysis", group1="item", token=U, expect=403)
    check(e["code"] == "report_denied", "tắt báo cáo → chạy bị chặn")
    check("sales/sales-analysis" not in [d["def"]["code"] for d in call("GET", "/report-engine/defs", token=U)], "tắt báo cáo → không có trong defs")
    call("PUT", "/admin/report-center/settings", {"code": "gl/expense-analysis", "enabled": True, "can_export": False, "display_name": None, "role_ids": None})
    dd = {d["def"]["code"]: d for d in call("GET", "/report-engine/defs", token=U)}
    check(not dd["gl/expense-analysis"]["can_export"], "chỉ xem → defs can_export false")
    run("gl/expense-analysis", group1="account", token=U)
    call("GET", "/report-engine/gl/expense-analysis/check?from=2026-01-01&to=2026-12-31", token=U)
    call("GET", "/report-engine/sales/sales-analysis/check?from=2026-01-01&to=2026-12-31", token=U, expect=403)
    xlsx("gl/expense-analysis", {"query": {"from": "2026-01-01", "to": "2026-12-31", "group1": "account"}}, token=U, expect=403)
    xlsx("cash/cash-analysis", {"query": {"from": "2026-01-01", "to": "2026-12-31", "group1": "account"}}, token=U)
    call("POST", "/export/xlsx", {"title": "THU", "subtitle": None, "columns": [{"title": "A"}], "rows": [["x"]], "totals": None, "file_name": "thu"},
         token=U, headers={"X-Screen": "gl/expense-analysis"}, expect=403)
    call("POST", "/export/xlsx", {"title": "THU", "subtitle": None, "columns": [{"title": "A"}], "rows": [["x"]], "totals": None, "file_name": "thu"},
         token=U, headers={"X-Screen": "cash/cash-analysis"})

    # 13. Lựa chọn cột theo tài khoản (196): lưu ở máy chủ, đổi máy vẫn giữ; mỗi người một bản; mã cột lạ bị bỏ; không cho ẩn hết chỉ tiêu.
    P = "/report-engine/prefs?code=cash/cash-analysis"
    check(call("GET", P, token=U) is None, "chưa lưu → null")
    p = call("PUT", "/report-engine/prefs", {"code": "cash/cash-analysis", "hidden": ["credit", "zz", "credit"], "order": ["net", "debit", "cmp_old"]}, token=U)
    check(p["hidden"] == ["credit"] and p["order"] == ["net", "debit"], f"bỏ mã lạ / trùng: {p}")
    g = call("GET", P, token=U)
    check(g["hidden"] == ["credit"] and g["order"] == ["net", "debit"], "đọc lại đúng lựa chọn đã lưu")
    check(call("GET", P) is None, "người khác không thấy lựa chọn của t240a")
    call("PUT", "/report-engine/prefs", {"code": "cash/cash-analysis", "hidden": ["debit", "credit", "net"], "order": []}, token=U, expect=400)
    call("PUT", "/report-engine/prefs", {"code": "khong/co", "hidden": [], "order": []}, token=U, expect=404)
    call("GET", "/report-engine/prefs?code=khong/co", token=U, expect=404)
    check(call("GET", P, token=U)["hidden"] == ["credit"], "lỗi không đè lựa chọn cũ")
    call("PUT", "/report-engine/prefs", {"code": "cash/cash-analysis", "hidden": ["zz"], "order": None}, token=U)
    check(call("GET", P, token=U) is None, "lưu rỗng → xoá")
    call("PUT", "/report-engine/prefs", {"code": "cash/cash-analysis", "hidden": ["net"], "order": []}, token=U)
    call("DELETE", P, token=U)
    check(call("GET", P, token=U) is None and sql(f"select count(*) from report_column_prefs where user_id = {uid}") == "0", "Mặc định → xoá")
    call("PUT", "/report-engine/prefs", {"code": "cash/cash-analysis", "hidden": ["net"], "order": []}, token=U)   # còn lại: xoá theo người dùng khi dọn

    # 14. Xuất nền (197): POST .../xlsx với background → hàng chờ, tác vụ nền chạy lại báo cáo; tệp giống xuất ngay; lỗi ghi vào việc; quyền xét lại khi tải;
    # giới hạn việc đang chờ; huỷ / xoá; tác vụ dọn: việc chạy quá thời gian → lỗi, tệp quá hạn → xoá.
    check(run("sales/sales-analysis", group1="item")["background_export"] is True, "run báo background_export")
    body14 = {"query": qd, "columns": ["label", "doc_date", "voucher_no", "qty", "revenue"], "title": "DOANH SO THU", "subtitle": "Tu ngay 01/01/2026",
              "label_title": "Mat hang", "file_name": "t240 nen"}
    now_ws = sheet(xlsx("sales/sales-analysis", body14))
    j = call("POST", "/report-engine/sales/sales-analysis/xlsx", dict(body14, background=True))
    check(j["status"] == "queued" and j["id"] > 0, f"đưa vào hàng chờ: việc {j['id']}")
    it = wait_export(j["id"])
    check(it["status"] == "done" and it["file_name"] == "t240 nen.xlsx" and it["rows"] == len(scr["rows"]) and it["size"] > 0
          and it["report_title"] == "Doanh số bán hàng phân tích" and it["expires_at"] > it["finished_at"], f"xuất nền xong: {it}")
    bg_ws = sheet(getfile(f"/report-engine/exports/{j['id']}/file"))
    check(bg_ws[1:] == now_ws[1:], f"tệp xuất nền = xuất ngay ({len(bg_ws)} dòng)")
    check(int(sql(f"select count(*) from report_usage where company_id = {cid} and action = 'export' and detail like '%/xlsx'")) >= 2, "xuất nền ghi nhật ký xuất")
    e = call("POST", "/report-engine/sales/sales-analysis/xlsx", {"query": qd, "columns": ["label", "zz"], "background": True})
    it = wait_export(e["id"])
    check(it["status"] == "error" and "zz" in it["error"], f"lỗi khi chạy ghi vào việc: {it['error']}")
    getfile(f"/report-engine/exports/{e['id']}/file", expect=409)
    call("POST", "/report-engine/sales/sales-analysis/xlsx", {"query": dict(qd, group1="zz"), "background": True}, expect=400)
    call("POST", "/report-engine/sales/sales-analysis/xlsx", {"query": {"to": "2026-12-31"}, "background": True}, expect=400)
    # Người dùng t240a: việc của mình; người khác không tải được; bỏ quyền xuất → không tải được tệp đã xuất.
    u = call("POST", "/report-engine/cash/cash-analysis/xlsx", {"query": {"from": "2026-01-01", "to": "2026-12-31", "group1": "account"}, "background": True}, token=U)
    check(wait_export(u["id"], token=U)["status"] == "done", "t240a xuất nền xong")
    getfile(f"/report-engine/exports/{u['id']}/file", token=U)
    getfile(f"/report-engine/exports/{u['id']}/file", expect=404)
    check(all(i["id"] != u["id"] for i in call("GET", "/report-engine/exports")["items"]), "danh sách chỉ có việc của mình")
    call("PUT", "/admin/report-center/settings", {"code": "cash/cash-analysis", "enabled": True, "can_export": False, "display_name": None, "role_ids": None})
    getfile(f"/report-engine/exports/{u['id']}/file", token=U, expect=403)
    call("POST", "/report-engine/cash/cash-analysis/xlsx", {"query": {"from": "2026-01-01", "to": "2026-12-31", "group1": "account"}, "background": True},
         token=U, expect=403)
    # Giới hạn 3 việc chờ / đang chạy của một người (mặc định ReportExport:MaxActivePerUser).
    sql(f"insert into report_exports (company_id, user_id, report_code, file_name, request, status, started_at) "
        f"select {cid}, {uid}, 'gl/expense-analysis', 'gia', '{{}}', 'running', now() from generate_series(1, 3)")
    call("PUT", "/admin/report-center/settings", {"code": "cash/cash-analysis", "enabled": True, "can_export": True, "display_name": None, "role_ids": None})
    call("POST", "/report-engine/cash/cash-analysis/xlsx", {"query": {"from": "2026-01-01", "to": "2026-12-31", "group1": "account"}, "background": True},
         token=U, expect=429)
    fake = [i["id"] for i in call("GET", "/report-engine/exports", token=U)["items"] if i["status"] == "running"]
    check(len(fake) == 3, "3 việc đang chạy")
    check(call("DELETE", f"/report-engine/exports/{fake[0]}", token=U)["status"] == "cancelled", "huỷ việc đang chạy")
    call("DELETE", f"/report-engine/exports/{fake[0]}", expect=404)
    check(call("DELETE", f"/report-engine/exports/{fake[0]}", token=U)["status"] == "deleted", "xoá việc đã huỷ")
    call("DELETE", f"/report-engine/exports/{fake[0]}", token=U, expect=404)
    # Tác vụ dọn: việc đang chạy quá thời gian → lỗi; tệp quá số giờ giữ → xoá.
    sql(f"update report_exports set started_at = now() - interval '2 hours' where id = {fake[1]}; "
        f"update report_exports set finished_at = now() - interval '25 hours' where id = {u['id']}")
    call("POST", "/admin/ops/jobs/report-export-purge/run", {}, expect=202)
    import time; time.sleep(2)
    check(sql(f"select status || '|' || error from report_exports where id = {fake[1]}").startswith("error|Máy chủ dừng"), "dọn: việc quá thời gian → lỗi")
    check(sql(f"select count(*) from report_exports where id = {u['id']}") == "0", "dọn: tệp quá hạn bị xoá")
    getfile(f"/report-engine/exports/{u['id']}/file", token=U, expect=404)
    sql(f"delete from report_exports where id = {fake[2]}")

    # 15. Xuất CSV (198, chỉ xuất nền): liệt kê từng dòng đọc luồng — đủ dòng như /run, TỔNG CỘNG, số / ngày dạng chuẩn; cộng nhóm → bảng như Excel + cột Loại dòng.
    import csv, io
    def csv_rows(data):
        check(data[:3] == b"\xef\xbb\xbf", "CSV có BOM UTF-8")
        return list(csv.reader(io.StringIO(data.decode("utf-8-sig"), newline="")))
    flat = run("sales/sales-analysis")
    c = call("POST", "/report-engine/sales/sales-analysis/xlsx", {"query": {"from": "2026-01-01", "to": "2026-12-31"}, "columns": [], "format": "csv",
                                                                  "background": True, "file_name": "t240 csv"})
    it = wait_export(c["id"])
    check(it["status"] == "done" and it["file_name"] == "t240 csv.csv" and it["format"] == "csv" and it["rows"] == len(flat["rows"]), f"CSV liệt kê từng dòng xong: {it}")
    rows_ = csv_rows(getfile(f"/report-engine/exports/{c['id']}/file"))
    hdr = rows_[0]
    check("Doanh thu thuần" in hdr and "Ngày" in hdr and "Loại dòng" not in hdr, f"CSV tiêu đề cột: {hdr}")
    data_ = rows_[1:]
    check(len(data_) == len(flat["rows"]) and data_[-1][0] == "TỔNG CỘNG" and float(data_[-1][hdr.index("Doanh thu thuần")]) == 7_050_000,
          f"CSV {len(data_)} dòng = màn hình, TỔNG CỘNG {data_[-1][hdr.index('Doanh thu thuần')]}")
    check(all(r[hdr.index("Ngày")][:4] == "2026" and len(r[hdr.index("Ngày")]) == 10 for r in data_[:-1]), "ngày dạng yyyy-MM-dd")
    check(abs(sum(float(r[hdr.index("Doanh thu thuần")] or 0) for r in data_[:-1]) - 7_050_000) < 1 and "," not in data_[-1][hdr.index("Doanh thu thuần")],
          "cộng dòng = TỔNG CỘNG, số không phân cách nghìn")
    c = call("POST", "/report-engine/sales/sales-analysis/xlsx", {"query": {"from": "2026-01-01", "to": "2026-12-31", "group1": "item", "detail": True},
                                                                  "columns": ["label", "voucher_no", "revenue"], "format": "csv", "background": True})
    it = wait_export(c["id"])
    rows_ = csv_rows(getfile(f"/report-engine/exports/{c['id']}/file"))
    kinds = {r[0] for r in rows_[1:]}
    check(rows_[0] == ["Loại dòng", "Mặt hàng", "Số chứng từ", "Doanh thu thuần"] and {"Nhóm cấp 1", "Chi tiết", "Tổng cộng"} <= kinds
          and not any(r[1].startswith(" ") for r in rows_[1:]), f"CSV cộng nhóm: {rows_[0]}, loại {sorted(kinds)}")
    c = call("POST", "/report-engine/sales/sales-analysis/xlsx", {"query": {"from": "2026-01-01", "to": "2026-12-31"}, "columns": ["doc_date", "revenue"],
                                                                  "format": "csv", "csv_style": "excel-vn", "background": True})
    check(wait_export(c["id"])["status"] == "done", "CSV kiểu Excel tiếng Việt xong")
    vn = getfile(f"/report-engine/exports/{c['id']}/file").decode("utf-8-sig").split("\r\n")
    check(vn[0] == "Ngày;Doanh thu thuần" and vn[1][2] == "/" and vn[-2].startswith(";") is False and vn[-2].split(";")[1] == "7050000",
          f"Excel tiếng Việt: ; + dd/MM/yyyy — {vn[:2]} … {vn[-2]}")
    call("POST", "/report-engine/sales/sales-analysis/xlsx", {"query": {"from": "2026-01-01", "to": "2026-12-31"}, "format": "csv", "csv_style": "tab",
                                                              "background": True}, expect=400)
    c = call("POST", "/report-engine/sales/sales-analysis/xlsx", {"query": {"from": "2026-01-01", "to": "2026-12-31"}, "columns": ["zz"], "format": "csv",
                                                                  "background": True})
    check("zz" in wait_export(c["id"])["error"], "CSV mã cột lạ → lỗi ghi vào việc")
    call("POST", "/report-engine/sales/sales-analysis/xlsx", {"query": {"from": "2026-01-01", "to": "2026-12-31"}, "format": "csv"}, expect=400)
    call("POST", "/report-engine/sales/sales-analysis/xlsx", {"query": {"from": "2026-01-01", "to": "2026-12-31"}, "format": "xls", "background": True}, expect=400)
    call("DELETE", f"/report-engine/exports/{c['id']}")

    # 16. PDF nhiều tệp (199, chỉ xuất nền): ít dòng → một tệp .pdf; nhiều phần (mỗi phần 10.000 dòng) → zip — kiểm ở tests/load/engine_pdf.py.
    c = call("POST", "/report-engine/sales/sales-analysis/xlsx", {"query": {"from": "2026-01-01", "to": "2026-12-31", "group1": "item", "detail": True},
                                                                  "columns": [], "format": "pdf", "background": True, "title": "DOANH SO PDF", "file_name": "t240 pdf"})
    it = wait_export(c["id"])
    check(it["status"] == "done" and it["file_name"] == "t240 pdf.pdf" and it["format"] == "pdf", f"PDF một phần xong: {it['file_name']} {it['rows']} dòng")
    pdf = getfile(f"/report-engine/exports/{c['id']}/file")
    check(pdf[:5] == b"%PDF-" and len(pdf) == it["size"], f"tệp PDF {len(pdf):,} byte")
    call("POST", "/report-engine/sales/sales-analysis/xlsx", {"query": {"from": "2026-01-01", "to": "2026-12-31"}, "format": "pdf"}, expect=400)
    call("POST", "/report-engine/sales/sales-analysis/xlsx", {"query": {"from": "2026-01-01", "to": "2026-12-31"}, "format": "doc", "background": True}, expect=400)
    call("DELETE", f"/report-engine/exports/{c['id']}")
    sql(f"delete from report_exports where company_id = {cid}")   # để kịch bản giao diện erp-243 bắt đầu với danh sách trống

    # 17. Báo cáo hẹn giờ gửi email (202): máy chủ SMTP giả cổng 2540; cấu hình thư của đơn vị T240; lập lịch (kiểm dữ liệu), gửi ngay → thư có tệp Excel
    # đúng kỳ "tháng trước"; tác vụ nền gửi lịch đến hạn rồi dời lần sau; người lập mất quyền xuất → tạm dừng lịch.
    import email, shutil
    from email import policy
    SMTP_DIR = "C:/temp/smtp240"
    shutil.rmtree(SMTP_DIR, ignore_errors=True); os.makedirs(SMTP_DIR)
    smtp = subprocess.Popen([sys.executable, "-I", os.path.join(HERE, "smtp_sink.py"), SMTP_DIR, "2540"])
    try:
        call("PUT", "/mail/settings", {"enabled": True, "host": "localhost", "port": 2540, "use_tls": False, "username": None, "password_env": None,
                                       "from_address": "erp.t240@congty.vn", "from_name": "ERP 240", "remind_overdue": False, "remind_debt": False,
                                       "notify_recurring": False, "todo_digest": False, "remind_advance": False, "remind_other": False, "remind_prepay": False})
        call("PUT", "/admin/report-center/settings", {"code": "sales/sales-analysis", "enabled": True, "can_export": True, "display_name": None, "role_ids": None})
        req = {"query": {"group1": "item", "detail": False, "total": True}, "columns": ["label", "qty", "revenue"], "title": "DOANH SO THEO MAT HANG",
               "label_title": "Mặt hàng", "subtitle_suffix": " · Cộng nhóm theo mặt hàng"}
        sch = {"report_code": "sales/sales-analysis", "name": "Doanh so thang", "request": req, "period": "prev_month", "format": "xlsx", "frequency": "monthly",
               "weekday": None, "month_day": 1, "hour": 7, "recipients": ["ketoan@t240.vn", "giamdoc@t240.vn"], "active": True}
        for bad, why in ((dict(recipients=["khong-email"]), "email sai"), (dict(month_day=31), "ngày 31"), (dict(period="hom-qua"), "kỳ lạ"),
                         (dict(format="csv"), "định dạng csv"), (dict(request={**req, "query": {**req["query"], "compare": "custom"}}), "so sánh kỳ tự chọn"),
                         (dict(request={**req, "query": {"group1": "khong-co"}}), "chiều lạ")):
            e = call("POST", "/report-schedules", {**sch, **bad}, expect=400)
            check(bool(e.get("message")), f"lịch sai ({why}) → 400: {e['message'][:60]}")
        sid = call("POST", "/report-schedules", sch)["id"]
        lst = call("GET", "/report-schedules?code=sales/sales-analysis")["items"]
        it = next(x for x in lst if x["id"] == sid)
        check(it["active"] and it["next_run_at"] and it["period_label"] == "Tháng trước" and it["mine"], f"lập lịch: lần gửi kế tiếp {it['next_run_at']}")
        today = datetime.datetime.now(datetime.timezone(datetime.timedelta(hours=7))).date()
        pm_to = today.replace(day=1) - datetime.timedelta(days=1)
        pm_from = pm_to.replace(day=1)
        r = call("POST", f"/report-schedules/{sid}/run", {})
        check(r["status"] == "sent" and r["sent_to"] == 2 and r["from"][:10] == str(pm_from) and r["to"][:10] == str(pm_to), f"gửi ngay: {r}")
        files = sorted(os.listdir(SMTP_DIR))
        check(len(files) == 2, f"SMTP giả nhận 2 thư: {files}")
        msg = email.message_from_bytes(open(os.path.join(SMTP_DIR, files[0]), "rb").read(), policy=policy.default)
        att = [p_ for p_ in msg.iter_attachments()]
        check(msg["subject"].startswith("Doanh so thang — ") and len(att) == 1 and att[0].get_filename() == f"Doanh so thang {pm_from}_{pm_to}.xlsx"
              and att[0].get_content()[:2] == b"PK", f"thư: {msg['subject']} — đính kèm {att and att[0].get_filename()}")
        runs = call("GET", f"/report-schedules/{sid}/runs")
        check(len(runs) == 1 and runs[0]["manual"] and runs[0]["status"] == "sent" and runs[0]["sent_to"] == 2, "lịch sử: 1 lần gửi ngay")
        check(call("GET", "/report-schedules?code=sales/sales-analysis")["items"][0]["next_run_at"] == it["next_run_at"], "gửi ngay không đổi lần gửi kế tiếp")
        # Đến hạn: tác vụ nền gửi rồi dời lần sau sang tương lai.
        sql(f"update report_schedules set next_run_at = now() - interval '1 minute' where id = {sid}")
        call("POST", "/admin/ops/jobs/report-schedules/run", {}, expect=202)
        for _ in range(40):
            if len(os.listdir(SMTP_DIR)) >= 4: break
            time.sleep(0.5)
        time.sleep(1)
        runs = call("GET", f"/report-schedules/{sid}/runs")
        nxt = sql(f"select next_run_at > now() from report_schedules where id = {sid}")
        check(len(os.listdir(SMTP_DIR)) == 4 and len(runs) == 2 and not runs[0]["manual"] and runs[0]["status"] == "sent" and nxt == "t",
              "tác vụ nền gửi lịch đến hạn, dời lần sau")
        # Người khác không sửa / gửi được lịch của người lập; người lập (t240a) mất quyền xuất → lịch tạm dừng, không gửi.
        call("POST", f"/report-schedules/{sid}/run", {}, token=U, expect=403)
        usch = call("POST", "/report-schedules", {**sch, "name": "Lich cua t240a", "recipients": ["t240a@t240.vn"]}, token=U)["id"]
        call("PUT", "/admin/report-center/settings", {"code": "sales/sales-analysis", "enabled": True, "can_export": False, "display_name": None, "role_ids": None})
        call("POST", "/report-schedules", {**sch, "name": "Khong duoc"}, token=U, expect=403)
        r = call("POST", f"/report-schedules/{usch}/run", {}, token=U)
        check(r["status"] == "paused" and "chỉ xem" in r["error"] and sql(f"select active from report_schedules where id = {usch}") == "f"
              and len(os.listdir(SMTP_DIR)) == 4, f"mất quyền xuất → tạm dừng: {r['error']}")
        call("PUT", "/admin/report-center/settings", {"code": "sales/sales-analysis", "enabled": True, "can_export": True, "display_name": None, "role_ids": None})
        # Tắt gửi thư của đơn vị → lần gửi lỗi, ghi lý do.
        sql(f"update mail_settings set enabled = false where company_id = {cid}")
        r = call("POST", f"/report-schedules/{sid}/run", {})
        check(r["status"] == "failed" and "Chưa bật gửi thư" in r["error"], f"chưa bật thư → lỗi: {r['error']}")
        call("DELETE", f"/report-schedules/{usch}", token=U)
        call("DELETE", f"/report-schedules/{sid}")
        check(sql(f"select count(*) from report_schedules where company_id = {cid}") == "0", "xoá lịch")
    finally:
        smtp.terminate()

    # 18. Báo cáo tự thiết kế (203): trên nguồn Doanh số — cột tự tính (lãi / SL, tỷ suất lãi), sắp xếp theo cột tự tính, cột hiện mặc định;
    # kiểm thiết kế sai; quyền theo báo cáo nguồn + vai trò riêng; chỉ xuất Excel trực tiếp, ghi nhật ký xuất dưới mã nguồn.
    call("PUT", "/admin/report-center/settings", {"code": "sales/sales-analysis", "enabled": True, "can_export": True, "display_name": None, "role_ids": None})
    srcs = call("GET", "/custom-reports/sources")
    sales_src = next(x for x in srcs["sources"] if x["def"]["code"] == "sales/sales-analysis")
    check("profit" in sales_src["formula_codes"] and "margin" not in sales_src["formula_codes"] and srcs["roles"], "nguồn thiết kế: chỉ tiêu cộng dùng trong công thức")
    design = {"group1": "item", "group2": None, "detail": False, "total": True, "draft": False, "sort": "x1", "desc": True, "top": None, "compare": None,
              "cmp_measure": None, "filters": {}, "columns": ["label", "qty", "revenue", "x1", "x2"],
              "formulas": [{"label": "Lãi / SL", "type": "price", "expr": "profit / qty"}, {"label": "Tỷ suất lãi", "type": "percent", "expr": "profit / revenue * 100"}]}
    cr = {"source_code": "sales/sales-analysis", "name": "Lai theo mat hang", "description": None, "definition": design, "role_ids": None, "active": True}
    for bad, why in ((dict(definition={**design, "formulas": [{"label": "A", "type": "money", "expr": "profit / margin"}]}), "chỉ tiêu tính trong công thức"),
                     (dict(definition={**design, "formulas": [{"label": "A", "type": "money", "expr": "profit; delete from users"}]}), "chèn lệnh"),
                     (dict(definition={**design, "compare": "custom"}), "so sánh kỳ tự chọn"),
                     (dict(definition={**design, "group1": "khong-co"}), "chiều lạ"),
                     (dict(definition={**design, "filters": {"account": "511"}}), "lọc lạ"),
                     (dict(definition={**design, "sort": "x9"}), "sắp xếp theo cột không có"),
                     (dict(source_code="khong/co"), "nguồn lạ"), (dict(name=" "), "thiếu tên")):
        e = call("POST", "/custom-reports", {**cr, **bad}, expect=400)
        check(bool(e.get("message")), f"thiết kế sai ({why}) → 400: {e['message'][:70]}")
    call("POST", "/custom-reports", cr, token=U, expect=403)
    crid = call("POST", "/custom-reports", cr)["id"]
    call("POST", "/custom-reports", cr, expect=400)
    one = call("GET", f"/custom-reports/{crid}")
    check(one["def"]["code"] == f"custom/{crid}" and [m["code"] for m in one["def"]["measures"]][-2:] == ["x1", "x2"] and one["args"]["sort"] == "x1",
          "mở báo cáo tự thiết kế: khai báo có cột x1, x2; tham số mặc định")
    base = rows(run("sales/sales-analysis", group1="item"))
    res = run(f"custom/{crid}", group1="item", sort="x1", desc=True)
    got = rows(res)
    check(set(got) == set(base) and all(abs(num(got[k]["revenue"]) - num(base[k]["revenue"])) < 0.01 for k in base), "số liệu như báo cáo nguồn")
    ok = all((abs(num(c["x1"]) - num(c["profit"]) / num(c["qty"])) < 0.01) if num(c["qty"]) else c["x1"] is None for c in got.values())
    ok2 = all(abs(num(c["x2"]) - num(c["profit"]) / num(c["revenue"]) * 100) < 0.01 for c in got.values() if num(c["revenue"]))
    t = total(res)
    check(ok and ok2 and abs(num(t["x1"]) - num(t["profit"]) / num(t["qty"])) < 0.01, f"cột tự tính đúng ở dòng nhóm và tổng cộng (tổng lãi / SL = {t['x1']})")
    x1s = [num(r["cells"]["x1"]) for r in res["rows"] if r["kind"] == "row" and r["cells"]["x1"] is not None]
    check(x1s == sorted(x1s, reverse=True), "sắp xếp giảm dần theo cột tự tính")
    call("GET", f"/report-engine/custom/{crid}/check?from=2026-01-01&to=2026-12-31&draft=true")
    pr = call("GET", f"/report-engine/prefs?code=custom/{crid}")
    check(pr["order"] == design["columns"] and "cost" in pr["hidden"], "cột hiện mặc định theo thiết kế")
    call("PUT", "/report-engine/prefs", {"code": f"custom/{crid}", "hidden": ["vat"], "order": []})
    check(call("GET", f"/report-engine/prefs?code=custom/{crid}")["hidden"] == ["vat"], "người dùng chọn cột riêng")
    xb = {"query": {"from": "2026-01-01", "to": "2026-12-31", "group1": "item", "total": True}, "columns": ["label", "qty", "x1"], "title": "LAI THEO MAT HANG",
          "label_title": "Mặt hàng", "file_name": "lai"}
    sh = sheet(xlsx(f"custom/{crid}", xb))
    check(any(r and "Lãi / SL" in [str(v) for v in r] for r in sh), "Excel có cột tự tính")
    call("POST", f"/report-engine/custom/{crid}/xlsx", {**xb, "background": True}, expect=400)
    check(sql(f"select count(*) from report_usage where company_id = {cid} and report_code = 'sales/sales-analysis' and detail like '/report-engine/custom/{crid}/xlsx%'") == "1",
          "xuất ghi nhật ký dưới mã báo cáo nguồn")
    # Quyền: t240a xem được (không giới hạn vai trò); giới hạn vai trò khác → không thấy / không chạy; nguồn chỉ xem → chặn xuất; tắt → người xem không thấy.
    check(any(x["id"] == crid for x in call("GET", "/custom-reports", token=U)["items"]), "t240a thấy báo cáo tự thiết kế")
    run(f"custom/{crid}", token=U, group1="item")
    call("PUT", "/admin/report-center/settings", {"code": "sales/sales-analysis", "enabled": True, "can_export": False, "display_name": None, "role_ids": None})
    xlsx(f"custom/{crid}", xb, token=U, expect=403)
    call("PUT", "/admin/report-center/settings", {"code": "sales/sales-analysis", "enabled": True, "can_export": True, "display_name": None, "role_ids": None})
    other = sql(f"select min(id) from roles where id <> {rid}")
    call("PUT", f"/custom-reports/{crid}", {**cr, "role_ids": [int(other)]})
    check(all(x["id"] != crid for x in call("GET", "/custom-reports", token=U)["items"]), "giới hạn vai trò khác → t240a không thấy")
    run(f"custom/{crid}", token=U, expect=403, group1="item")
    call("PUT", f"/custom-reports/{crid}", {**cr, "role_ids": [rid], "active": False})
    call("GET", f"/custom-reports/{crid}", token=U, expect=403)
    call("PUT", f"/custom-reports/{crid}", {**cr, "role_ids": [rid, 999999]}, expect=400)
    call("DELETE", f"/custom-reports/{crid}", token=U, expect=403)
    call("DELETE", f"/custom-reports/{crid}")
    check(sql(f"select count(*) from custom_reports where company_id = {cid}") == "0" and
          sql(f"select count(*) from report_column_prefs where report_code = 'custom/{crid}'") == "0", "xoá báo cáo tự thiết kế + lựa chọn cột")

    # 19. Dashboard BI (204): ô chỉ số (so sánh cùng kỳ năm trước) / cột theo khách hàng (top 1 + Khác) / đường theo tháng / bảng trên báo cáo tự thiết kế;
    # số liệu khớp báo cáo; mốc ngày as_of; kiểm ô sai; báo cáo nguồn tắt với t240a → ô đó "không có quyền", ô khác vẫn có; giới hạn vai trò; xoá.
    crid2 = call("POST", "/custom-reports", {**cr, "name": "Lai BI"})["id"]
    meta = call("GET", "/bi-dashboards/reports")
    check(any(x["code"] == f"custom/{crid2}" for x in meta["reports"]) and any(p_["code"] == "last_12_months" for p_ in meta["periods"]), "báo cáo cho ô gồm báo cáo tự thiết kế")
    def wd(kind, report="sales/sales-analysis", measure="revenue", group=None, period="this_year", compare=None, top=None, width=1, title=None):
        return {"title": title, "report": report, "kind": kind, "measure": measure, "group": group, "period": period, "compare": compare, "top": top,
                "filters": None, "draft": False, "width": width}
    ws = [wd("kpi", compare="year", title="Doanh thu năm"), wd("bar", group="partner", top=1, width=2), wd("line", measure="profit", group="month", period="last_12_months", width=3),
          wd("table", report=f"custom/{crid2}", measure="x1", group="item", width=2), wd("kpi", report="purchase/purchase-analysis", measure="goods")]
    dash = {"name": "Dieu hanh T240", "description": "Thu nghiem", "widgets": ws, "role_ids": None, "active": True}
    for bad, why in ((dict(widgets=[]), "không có ô"), (dict(widgets=[wd("pie")]), "dạng lạ"), (dict(widgets=[wd("line", group="partner")]), "đường không theo tháng"),
                     (dict(widgets=[wd("bar", group="partner", compare="prev")]), "so sánh ở ô cột"), (dict(widgets=[wd("kpi", measure="khong")]), "chỉ tiêu lạ"),
                     (dict(widgets=[wd("kpi", report="khong/co")]), "báo cáo lạ"), (dict(widgets=[wd("kpi", period="mai")]), "kỳ lạ"), (dict(name=""), "thiếu tên")):
        e = call("POST", "/bi-dashboards", {**dash, **bad}, expect=400)
        check(bool(e.get("message")), f"dashboard sai ({why}) → 400: {e['message'][:70]}")
    call("POST", "/bi-dashboards", dash, token=U, expect=403)
    did = call("POST", "/bi-dashboards", dash)["id"]
    d = call("GET", f"/bi-dashboards/{did}/data?as_of=2026-12-31")
    w0, w1, w2, w3, w4 = d["widgets"]
    full = total(run("sales/sales-analysis"))
    check(abs(num(w0["value"]) - num(full["revenue"])) < 0.01 and w0["compare"]["label"] == "Cùng kỳ năm trước" and w0["compare"]["from"][:10] == "2025-01-01",
          f"ô chỉ số = tổng doanh thu năm ({w0['value']}), so sánh cùng kỳ năm trước")
    byp = rows(run("sales/sales-analysis", group1="partner"))
    top1 = max(byp.items(), key=lambda kv: num(kv[1]["revenue"]))
    check(len(w1["points"]) == (2 if len(byp) > 1 else 1) and w1["points"][0]["label"] == top1[0] and abs(num(w1["points"][0]["value"]) - num(top1[1]["revenue"])) < 0.01
          and (len(byp) == 1 or w1["points"][1]["other"]), f"ô cột: khách hàng lớn nhất {top1[0]} + Khác")
    bym = rows(run("sales/sales-analysis", group1="month"))
    lp = {p_["label"]: num(p_["value"]) for p_ in w2["points"]}
    check(len(w2["points"]) == 12 and all(abs(lp[k] - num(v["profit"])) < 0.01 for k, v in bym.items()) and sum(lp.values()) - sum(num(v["profit"]) for v in bym.values()) < 0.01
          and w2["from"][:10] == "2026-01-01" and w2["points"][0]["label"] == "Tháng 01/2026", "ô đường: lãi gộp đủ 12 tháng (tháng không phát sinh = 0)")
    check(w3["measure"]["code"] == "x1" and len(w3["points"]) >= 1 and w4["measure"]["code"] == "goods", "ô bảng trên báo cáo tự thiết kế; ô mua hàng")
    d2 = call("GET", f"/bi-dashboards/{did}/data?as_of=2027-06-30")
    check(d2["widgets"][0]["from"][:10] == "2027-01-01" and num(d2["widgets"][0]["value"]) == 0,
          "mốc ngày khác → kỳ khác")
    # t240a: tắt báo cáo mua hàng → ô đó không có quyền, ô khác vẫn có số.
    call("PUT", "/admin/report-center/settings", {"code": "purchase/purchase-analysis", "enabled": False, "can_export": True, "display_name": None, "role_ids": None})
    du = call("GET", f"/bi-dashboards/{did}/data?as_of=2026-12-31", token=U)
    check(du["widgets"][4].get("denied") and "value" not in du["widgets"][4] and abs(num(du["widgets"][0]["value"]) - num(full["revenue"])) < 0.01,
          f"t240a: ô báo cáo bị tắt → không có quyền ({du['widgets'][4]['error'][:50]}), ô khác vẫn có")
    sql(f"delete from report_settings where company_id = {cid} and report_code = 'purchase/purchase-analysis'")
    call("PUT", f"/bi-dashboards/{did}", {**dash, "role_ids": [int(other)]})
    check(all(x["id"] != did for x in call("GET", "/bi-dashboards", token=U)["items"]), "giới hạn vai trò khác → t240a không thấy")
    call("GET", f"/bi-dashboards/{did}/data", token=U, expect=403)
    call("PUT", f"/bi-dashboards/{did}", {**dash, "role_ids": [rid]})
    check(any(x["id"] == did for x in call("GET", "/bi-dashboards", token=U)["items"]), "vai trò của t240a → thấy")
    call("DELETE", f"/bi-dashboards/{did}", token=U, expect=403)
    call("DELETE", f"/bi-dashboards/{did}")
    call("DELETE", f"/custom-reports/{crid2}")
    check(sql(f"select count(*) from bi_dashboards where company_id = {cid}") == "0", "xoá dashboard")

    # 20. Kênh SMS / Zalo ZNS (206): nhà cung cấp giả fake_sms.py cổng 2560 (ghi yêu cầu ở C:/temp/sms240). Cấu hình sai; gửi thử SMS (số chuẩn hoá 84…, lỗi nhà cung cấp);
    # nhắc nợ quá hạn qua tin nhắn trong lượt nhắc nợ (không nhắn lại trong N ngày); giới hạn tin / ngày; Zalo ZNS (access_token, template_data); quyền; nhật ký.
    import shutil
    SMS_DIR = "C:/temp/sms240"
    shutil.rmtree(SMS_DIR, ignore_errors=True); os.makedirs(SMS_DIR)
    fake = subprocess.Popen([sys.executable, "-I", os.path.join(HERE, "fake_sms.py"), SMS_DIR, "2560"])
    try:
        time.sleep(0.8)
        base = {"enabled": True, "provider": "http", "endpoint": "http://localhost:2560/sms", "token_env": None, "auth_header": "Authorization", "auth_scheme": "Bearer",
                "sender": "ERP240", "phone_format": "84", "body_template": None, "zns_debt_template": None, "send_from_hour": 0, "send_to_hour": 24, "daily_limit": 50,
                "remind_debt": True, "remind_debt_days": 7, "debt_text": "{{company}}: {{partner}} no qua han {{amount}} d ({{count}} HD)"}
        for bad, why in ((dict(endpoint=None), "thiếu địa chỉ"), (dict(body_template='{"to":"{{to}}"}'), "mẫu thiếu {{text}}"), (dict(body_template='{"to":{{to}},"t":"{{text}}"'), "mẫu không phải JSON"),
                         (dict(endpoint="ftp://x"), "địa chỉ ftp"), (dict(provider="zalo_zns"), "ZNS thiếu token"), (dict(send_from_hour=20, send_to_hour=8), "khung giờ ngược"),
                         (dict(token_env="BAD NAME"), "tên biến môi trường"), (dict(provider="viettel"), "nhà cung cấp lạ")):
            e = call("PUT", "/sms/settings", {**base, **bad}, expect=400)
            check(bool(e.get("message")), f"cấu hình tin nhắn sai ({why}) → 400: {e['message'][:60]}")
        call("PUT", "/sms/settings", {**base, "enabled": False, "endpoint": None})
        e = call("POST", "/sms/test", {"phone": "0912345678", "text": None}, expect=400)
        check("Chưa bật" in e["message"], "kênh tắt → không gửi thử")
        call("PUT", "/sms/settings", base)
        call("POST", "/sms/test", {"phone": "12345", "text": None}, expect=400)
        r = call("POST", "/sms/test", {"phone": "+84 912.345.678", "text": "Thu \"nhay\" kep"})
        rec = json.load(open(os.path.join(SMS_DIR, sorted(os.listdir(SMS_DIR))[-1]), encoding="utf-8"))
        check(r["status"] == "sent" and r["ref"].startswith("sms-") and rec["body"] == {"to": "84912345678", "from": "ERP240", "text": 'Thu "nhay" kep'}
              and rec["authorization"] is None, f"gửi thử SMS: số chuẩn hoá 84…, thân JSON đúng ({r['ref']})")
        r = call("POST", "/sms/test", {"phone": "0999999999", "text": "x"})
        check(r["status"] == "failed" and "500" in r["error"], f"nhà cung cấp lỗi → failed: {r['error'][:60]}")
        # Nhắc nợ: KH01 có hoá đơn quá hạn, số hợp lệ; KH02 số sai (bỏ qua).
        kh1 = sql(f"select id from partners where company_id = {cid} and code = 'KH01'")
        sql(f"update partners set phone = '0912 000 111' where id = {kh1}; update partners set phone = '12345' where company_id = {cid} and code = 'KH02'")
        def debt_run():
            q = "select coalesce(max(last_finished_at)::text, '') || '|' || coalesce(bool_or(running), false)::text from job_status where job = 'debt-reminders'"
            prev = sql(q).split("|")[0]
            call("POST", "/admin/ops/jobs/debt-reminders/run", {}, expect=202)
            for _ in range(80):
                time.sleep(0.5)
                fin, running = sql(q).split("|")
                if fin != prev and running == "false": break
        before = int(sql(f"select count(*) from sms_log where company_id = {cid} and kind = 'debt'"))
        debt_run()
        dl = sql(f"select to_phone || '|' || status || '|' || body from sms_log where company_id = {cid} and kind = 'debt' and partner_id = {kh1}").split("\n")
        check(len(dl) == 1 and dl[0].startswith("0912000111|sent|") and "Khach mot no qua han" in dl[0] and "Don vi thu dong co bao cao" in dl[0], f"nhắc nợ qua SMS: {dl[0][:120]}")
        debt_run()
        check(int(sql(f"select count(*) from sms_log where company_id = {cid} and kind = 'debt'")) == before + 1, "chạy lại trong 7 ngày → không nhắn lại")
        # Giới hạn ngày: đã gửi 2 tin (thử + nhắc nợ) → giới hạn 2 thì tin sau bị bỏ qua.
        call("PUT", "/sms/settings", {**base, "daily_limit": 2})
        r = call("POST", "/sms/test", {"phone": "0912345678", "text": "x"})
        check(r["status"] == "skipped" and "giới hạn" in r["error"], f"vượt giới hạn ngày → bỏ qua: {r['error']}")
        # Zalo ZNS: token từ biến môi trường COMPUTERNAME (có sẵn trên máy chủ Windows); mẫu tin bắt buộc khi nhắc nợ.
        zns = {**base, "provider": "zalo_zns", "endpoint": "http://localhost:2560/zns", "token_env": "COMPUTERNAME", "zns_debt_template": None}
        call("PUT", "/sms/settings", zns, expect=400)
        call("PUT", "/sms/settings", {**zns, "zns_debt_template": "240123"})
        r = call("POST", "/sms/test", {"phone": "0912345678", "text": None})
        rec = json.load(open(os.path.join(SMS_DIR, sorted(os.listdir(SMS_DIR))[-1]), encoding="utf-8"))
        check(r["status"] == "sent" and r["ref"].startswith("zns-") and rec["access_token"] and rec["body"]["phone"] == "84912345678" and rec["body"]["template_id"] == "240123"
              and set(rec["body"]["template_data"]) == {"customer_name", "company_name", "invoice_count", "debt_amount", "max_days"}, "gửi thử Zalo ZNS: access_token + template_data")
        r = call("POST", "/sms/test", {"phone": "0999999999", "text": None})
        check(r["status"] == "failed" and "-124" in r["error"], f"Zalo trả lỗi → failed: {r['error']}")
        st_ = call("GET", "/sms/settings")
        check(st_["token_found"] and st_["settings"]["provider"] == "zalo_zns" and st_["problems"] == [], "cấu hình: token có trên máy chủ")
        lg = call("GET", "/sms/log")
        check(len(lg) >= 6 and {x["status"] for x in lg} == {"sent", "failed", "skipped"}, f"nhật ký tin nhắn: {len(lg)} dòng")
        call("GET", "/sms/settings", token=U, expect=403)
        call("POST", "/sms/test", {"phone": "0912345678", "text": None}, token=U, expect=403)
        call("PUT", "/sms/settings", {**base, "enabled": False, "remind_debt": False})
    finally:
        fake.terminate()

    # 21. Nhắc duyệt quá hạn (207): SMTP giả cổng 2541 (C:/temp/smtp240b). Quy trình PC 2 cấp (t240d → t240e); kiểm cấu hình sai; chưa quá hạn → không nhắc;
    # lùi giờ → nhắc người duyệt cấp 1, nhắc lại sau số giờ, báo lên t240e sau 2 lần, hết số lần → dừng; duyệt cấp 1 → cấp 2 tính lại từ đầu;
    # tác vụ nền approval-reminders nhắc cấp 2; danh sách phê duyệt có số giờ chờ / quá hạn; quyền; chưa bật thư → chạy ngay báo lỗi.
    SMTP2 = "C:/temp/smtp240b"
    shutil.rmtree(SMTP2, ignore_errors=True); os.makedirs(SMTP2)
    smtp2 = subprocess.Popen([sys.executable, "-I", os.path.join(HERE, "smtp_sink.py"), SMTP2, "2541"])
    try:
        time.sleep(0.8)
        rapp = call("POST", "/roles", {"code": "T240DUYET", "name": "Duyet 240", "permissions": ["voucher.view"]})["id"]
        st["roles"].append(rapp); save()
        ud = call("POST", "/users", {"must_change_password": False, "username": "t240d", "full_name": "T240D", "email": "t240d@t240.vn", "password": "T240@pass1",
                                     "role_id": rapp, "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
        st["users"].append(ud); save()
        ue = call("POST", "/users", {"must_change_password": False, "username": "t240e", "full_name": "T240E", "email": "t240e@t240.vn", "password": "T240@pass1",
                                     "role_id": rapp, "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
        st["users"].append(ue); save()
        D = login("t240d", "T240@pass1")
        call("PUT", "/mail/settings", {"enabled": True, "host": "localhost", "port": 2541, "use_tls": False, "username": None, "password_env": None,
                                       "from_address": "erp.t240@congty.vn", "from_name": "ERP 240", "remind_overdue": False, "remind_debt": False,
                                       "notify_recurring": False, "todo_digest": False, "remind_advance": False, "remind_other": False, "remind_prepay": False})
        ar = {"enabled": True, "overdue_hours": 24, "repeat_hours": 12, "max_reminders": 2, "escalate": True, "escalate_after": 2, "escalate_user_ids": [ue],
              "send_from_hour": 0, "send_to_hour": 24, "weekdays_only": False}
        for bad, why in ((dict(overdue_hours=0), "quá hạn 0 giờ"), (dict(escalate_user_ids=[]), "báo lên không người nhận"), (dict(escalate_after=3), "báo lên sau > tối đa"),
                         (dict(send_from_hour=18, send_to_hour=8), "khung giờ ngược"), (dict(max_reminders=21), "tối đa 21 lần"), (dict(escalate_user_ids=[999999]), "người ngoài đơn vị")):
            e = call("PUT", "/approval-reminders/settings", {**ar, **bad}, expect=400)
            check(bool(e.get("message")), f"cấu hình nhắc duyệt sai ({why}) → 400: {e['message'][:60]}")
        call("PUT", "/approval-reminders/settings", ar)
        rule = call("POST", "/approval-rules", {"name": "Chi tien 240", "doc_kind": "voucher", "doc_types": ["PC"], "min_amount": 0, "is_active": True, "note": None,
                                                "steps": [{"name": "Ke toan truong", "user_id": ud}, {"name": "Giam doc", "user_id": ue}]})["id"]
        v = call("POST", "/vouchers", {"voucher_type": "PC", "voucher_date": "2026-05-20", "description": "Chi phi cho duyet", "currency": "VND", "exchange_rate": 1,
                                       "post": False, "header_account": "1111", "lines": [{"debit_account": "6422", "amount": 3_000_000, "description": "Chi phi"}]})["id"]
        a = call("POST", "/approvals/submit", {"voucher_id": v, "note": None})["id"]
        def ar_run(**exp):
            r = call("POST", "/approval-reminders/run", {})
            return all(r[k] == n for k, n in exp.items()), r
        def mails():
            from email import policy as pol
            out = []
            for f in sorted(os.listdir(SMTP2)):
                m = email.message_from_bytes(open(os.path.join(SMTP2, f), "rb").read(), policy=pol.default)
                if m["subject"].startswith(("[ERP] Nhắc duyệt", "[ERP] Duyệt quá hạn")): out.append((m["to"], m["subject"]))
            return out
        def back(h, tbl="approval_actions", col="at"):
            sql(f"update {tbl} set {col} = {col} - interval '{h} hours' where request_id = {a}")
        ok, r = ar_run(sent=0, escalated=0)
        check(ok and mails() == [], f"mới gửi duyệt → chưa nhắc: {r}")
        row = next(x for x in call("GET", "/approvals") if x["id"] == a)
        check(not row["overdue"] and float(row["waiting_hours"]) < 1, f"danh sách: chờ {row['waiting_hours']} giờ, chưa quá hạn")
        back(30); sql(f"update approval_requests set submitted_at = submitted_at - interval '30 hours' where id = {a}")
        row = next(x for x in call("GET", "/approvals") if x["id"] == a)
        check(row["overdue"] and float(row["waiting_hours"]) >= 30, f"lùi 30 giờ → quá hạn (chờ {row['waiting_hours']} giờ)")
        s_ = call("GET", "/approval-reminders/settings")
        check(s_["pending"] == 1 and s_["overdue"] == 1 and s_["mail_ready"], "cấu hình: 1 lần chờ, 1 quá hạn, đã bật thư")
        ok, r = ar_run(sent=1, escalated=0)
        m = mails()
        check(ok and len(m) == 1 and m[0][0] == "t240d@t240.vn" and m[0][1].startswith("[ERP] Nhắc duyệt: ") and "(cấp 1/2)" in m[0][1], f"nhắc người duyệt cấp 1: {m}")
        ok, r = ar_run(sent=0, escalated=0)
        check(ok and len(mails()) == 1, "chưa đủ 12 giờ → không nhắc lại")
        back(13, "approval_reminder_log")
        ok, r = ar_run(sent=1, escalated=1)
        m = mails()
        check(ok and len(m) == 3 and sorted(x[0] for x in m[1:]) == ["t240d@t240.vn", "t240e@t240.vn"]
              and any(x[1].startswith("[ERP] Duyệt quá hạn: ") for x in m), f"nhắc lần 2 + báo lên t240e: {[x[1][:40] for x in m]}")
        back(13, "approval_reminder_log")
        ok, r = ar_run(sent=0, escalated=0)
        check(ok and len(mails()) == 3, "đủ 2 lần + đã báo lên → dừng nhắc cấp 1")
        # Duyệt cấp 1 → cấp 2 tính lại từ lúc duyệt.
        call("POST", f"/approvals/{a}/approve", {"note": None}, token=D)
        row = next(x for x in call("GET", "/approvals") if x["id"] == a)
        ok, r = ar_run(sent=0, escalated=0)
        check(row["current_level"] == 2 and not row["overdue"] and ok, "duyệt cấp 1 → cấp 2 chưa quá hạn, không nhắc")
        # Tác vụ nền: lùi giờ cấp 2 → nhắc t240e.
        back(30)
        q = "select coalesce(max(last_finished_at)::text, '') || '|' || coalesce(bool_or(running), false)::text from job_status where job = 'approval-reminders'"
        prev = sql(q).split("|")[0]
        call("POST", "/admin/ops/jobs/approval-reminders/run", {}, expect=202)
        for _ in range(80):
            time.sleep(0.5)
            fin, running = sql(q).split("|")
            if fin != prev and running == "false": break
        m = mails()
        lg = call("GET", "/approval-reminders/log")
        check(len(m) == 4 and m[3][0] == "t240e@t240.vn" and "(cấp 2/2)" in m[3][1] and lg[0]["trigger"] == "auto" and lg[0]["level"] == 2,
              f"tác vụ nền nhắc cấp 2: {m[3][1] if len(m) > 3 else m}")
        check(len(lg) == 4 and [x["kind"] for x in lg].count("escalate") == 1 and all(x["status"] == "sent" for x in lg), f"nhật ký nhắc: {len(lg)} dòng")
        call("GET", "/approval-reminders/settings", token=U, expect=403)
        call("POST", "/approval-reminders/run", {}, token=D, expect=403)
        sql(f"update mail_settings set enabled = false where company_id = {cid}")
        e = call("POST", "/approval-reminders/run", {}, expect=400)
        check("Chưa bật gửi thư" in e["message"], "chưa bật thư → chạy ngay báo lỗi")
        call("PUT", "/approval-reminders/settings", {**ar, "enabled": False})
        call("POST", f"/approvals/{a}/recall", {})
        call("DELETE", f"/approval-rules/{rule}")
    finally:
        smtp2.terminate()

    # 22. Webhook + nhật ký tích hợp (208): bên nhận giả fake_hook.py cổng 2570 (C:/temp/hook240). Kiểm khai sai; gửi thử (ký HMAC bằng khoá trong biến môi trường
    # COMPUTERNAME); sự kiện từ nhật ký thay đổi: thêm chứng từ, ghi sổ, sửa đối tượng (sửa thẳng SQL — không có phiên, đơn vị suy từ bản ghi), xoá chứng từ;
    # bên nhận lỗi → chờ thử lại, gửi lại tay; nhật ký gọi API bằng khoá (khoá đúng / sai); quyền.
    import hmac, hashlib
    HOOK_DIR = "C:/temp/hook240"
    shutil.rmtree(HOOK_DIR, ignore_errors=True); os.makedirs(HOOK_DIR)
    hookp = subprocess.Popen([sys.executable, "-I", os.path.join(HERE, "fake_hook.py"), HOOK_DIR, "2570"])
    st["acl_from"] = int(sql("select coalesce(max(id), 0) from api_call_log")); save()
    try:
        time.sleep(0.8)
        wh = {"name": "He thong kho", "url": "http://localhost:2570/ok", "events": ["voucher.created", "voucher.posted", "voucher.deleted", "partner.updated"],
              "secret_env": "COMPUTERNAME", "is_active": True}
        for bad, why in ((dict(url="ftp://x"), "địa chỉ ftp"), (dict(events=[]), "không sự kiện"), (dict(events=["voucher.bay"]), "sự kiện lạ"),
                         (dict(name=""), "thiếu tên"), (dict(secret_env="SAI TEN"), "tên biến sai"), (dict(url="http://u:p@localhost/x"), "địa chỉ kèm mật khẩu")):
            e = call("POST", "/integrations/webhooks", {**wh, **bad}, expect=400)
            check(bool(e.get("message")), f"webhook sai ({why}) → 400: {e['message'][:60]}")
        ha = call("POST", "/integrations/webhooks", wh)["id"]
        hb = call("POST", "/integrations/webhooks", {**wh, "name": "Ben nhan loi", "url": "http://localhost:2570/fail", "events": ["partner.updated"], "secret_env": None})["id"]
        secret = os.environ["COMPUTERNAME"]
        def recs():
            return [json.load(open(os.path.join(HOOK_DIR, f), encoding="utf-8")) for f in sorted(os.listdir(HOOK_DIR))]
        def signed(r):
            want = hmac.new(secret.encode(), f"{r['timestamp']}.{r['raw']}".encode(), hashlib.sha256).hexdigest()
            return r["signature"] == "sha256=" + want
        r = call("POST", f"/integrations/webhooks/{ha}/ping", {})
        rec = recs()[-1]
        check(r["status"] == "sent" and r["status_code"] == 200 and rec["event"] == "ping" and signed(rec) and json.loads(rec["raw"])["company_id"] == cid,
              "gửi thử: ping tới bên nhận, chữ ký HMAC đúng")
        r = call("POST", f"/integrations/webhooks/{hb}/ping", {})
        check(r["status"] == "failed" and r["status_code"] == 500 and recs()[-1]["signature"] is None, f"gửi thử bên nhận lỗi → failed, không ký: {r['error']}")
        n0 = len(recs())
        # Sự kiện: chứng từ nháp → ghi sổ → sửa đối tượng (SQL) → bỏ ghi sổ + xoá.
        vv = call("POST", "/vouchers", {"voucher_type": "PC", "voucher_date": "2026-05-21", "description": "Chi webhook", "currency": "VND", "exchange_rate": 1,
                                        "post": False, "header_account": "1111", "lines": [{"debit_account": "6422", "amount": 1_250_000, "description": "Chi phi"}]})["id"]
        call("POST", f"/vouchers/{vv}/post", {})
        vno = sql(f"select voucher_no from vouchers where id = {vv}")
        kh2 = sql(f"select id from partners where company_id = {cid} and code = 'KH02'")
        sql(f"update partners set name = 'Khach hai (doi ten)' where id = {kh2}")
        call("POST", f"/vouchers/{vv}/unpost", {}); call("DELETE", f"/vouchers/{vv}")
        def hook_run():
            q = "select coalesce(max(last_finished_at)::text, '') || '|' || coalesce(bool_or(running), false)::text from job_status where job = 'webhooks'"
            # Lượt chạy theo lịch (30 giây) đang chạy thì chạy tay bị 409 — chờ lượt đó xong trước.
            for _ in range(80):
                if sql(q).split("|")[1] == "false": break
                time.sleep(0.25)
            prev = sql(q).split("|")[0]
            # Lượt theo lịch vẫn có thể bắt đầu ngay sau khi kiểm → 409 thì chờ rồi bấm lại.
            for k in range(20):
                r = call("POST", "/admin/ops/jobs/webhooks/run", {}, expect=(202, 409) if k < 19 else 202)
                if "đang chạy — đợi" not in str((r or {}).get("message", "")): break
                time.sleep(0.5)
            for _ in range(80):
                time.sleep(0.5)
                fin, running = sql(q).split("|")
                if fin != prev and running == "false": break
        for _ in range(5):
            hook_run()
            if len(recs()) >= n0 + 5: break
        got = recs()[n0:]
        evs = [(x["path"], x["event"]) for x in got]
        check(evs == [("/ok", "voucher.created"), ("/ok", "voucher.posted"), ("/ok", "partner.updated"), ("/fail", "partner.updated"), ("/ok", "voucher.deleted")],
              f"sự kiện theo thứ tự: {evs}")
        body = [json.loads(x["raw"]) for x in got]
        check(all(signed(x) for x in got if x["path"] == "/ok") and body[0]["data"]["voucher_no"] == vno and body[0]["data"]["status"] == "draft"
              and body[1]["changes"]["status"] == ["draft", "posted"] and body[1]["user"] == "admin", f"chứng từ {vno}: dữ liệu + thay đổi trạng thái, người sửa, có chữ ký")
        check(body[2]["object"] == {"type": "partner", "id": str(kh2)} and body[2]["company_id"] == cid and body[2]["user"] is None
              and body[2]["changes"]["name"] == ["Khach hai", "Khach hai (doi ten)"] and body[4]["data"] is None, "sửa đối tượng bằng SQL: đơn vị suy từ bản ghi; xoá → data null")
        dl = call("GET", f"/integrations/deliveries?webhookId={hb}")
        fail = next(x for x in dl if x["event"] == "partner.updated")
        check(fail["status"] == "pending" and fail["attempts"] == 1 and fail["last_status_code"] == 500 and fail["response"] == '{"error":"down"}',
              "bên nhận lỗi → chờ thử lại (lần 1, mã 500)")
        r = call("POST", f"/integrations/deliveries/{fail['id']}/retry", {})
        check(r["status"] == "failed", "gửi lại tay vẫn lỗi → failed")
        ok_id = next(x["id"] for x in call("GET", f"/integrations/deliveries?webhookId={ha}") if x["status"] == "sent")
        e = call("POST", f"/integrations/deliveries/{ok_id}/retry", {}, expect=400)
        check("đã thành công" in e["message"], "lần gửi thành công → không gửi lại")
        hl = {x["id"]: x for x in call("GET", "/integrations/webhooks")}
        check(hl[ha]["secret_found"] and hl[ha]["last_sent_at"] and hl[hb]["failed"] >= 2 and hl[hb]["pending"] == 0, "danh sách webhook: khoá ký có trên máy chủ, đếm lỗi")
        # Tắt webhook: lần chờ bị bỏ, không lập lần gửi mới.
        call("PUT", f"/integrations/webhooks/{hb}", {**wh, "name": "Ben nhan loi", "url": "http://localhost:2570/fail", "events": ["partner.updated"], "secret_env": None, "is_active": False})
        sql(f"update partners set name = 'Khach hai' where id = {kh2}")
        for _ in range(5):
            hook_run()
            if len(recs()) >= n0 + 7: break
        check(int(sql(f"select count(*) from webhook_deliveries where webhook_id = {hb} and status = 'pending'")) == 0
              and len(recs()) == n0 + 7 and recs()[-1]["path"] == "/ok" and recs()[-1]["event"] == "partner.updated",
              f"webhook tắt → không gửi; webhook bật vẫn nhận (gửi lại tay + sửa đối tượng): {[(x['path'], x['event']) for x in recs()[n0 + 5:]]}")
        # Nhật ký gọi API bằng khoá.
        key = call("POST", "/system/api-keys", {"name": "HRM 240"})["key"]
        def raw_call(k):
            req = urllib.request.Request(B + "/integrations/payroll", method="POST", headers={"Content-Type": "application/json", "X-Api-Key": k},
                                         data=json.dumps({"year": 2026, "month": 13, "lines": []}).encode())
            try:
                with urllib.request.urlopen(req) as resp: return resp.status
            except urllib.error.HTTPError as ex: return ex.code
        c1 = raw_call(key); c2 = raw_call("ssk_" + "0" * 48)
        # Nhật ký ghi sau khi đã trả lời yêu cầu → chờ tới khi đủ hai dòng (tối đa 5 giây).
        for _ in range(25):
            if sql(f"select count(*) from api_call_log where id > {st['acl_from']} and key_prefix is not distinct from '{key[:12]}'") != "0" \
               and sql(f"select count(*) from api_call_log where id > {st['acl_from']} and company_id is null and status_code = 401") != "0": break
            time.sleep(0.2)
        al = call("GET", "/integrations/api-log")
        check(c2 == 401 and len(al) == 1 and al[0]["key_name"] == "HRM 240" and al[0]["path"] == "/api/integrations/payroll" and al[0]["status_code"] == c1
              and al[0]["key_prefix"] == key[:12], f"nhật ký gọi API: khoá HRM 240 → {c1}; khoá sai ({c2}) không thuộc đơn vị")
        check(sql(f"select count(*) from api_call_log where id > {st['acl_from']} and company_id is null and status_code = 401") == "1", "khoá sai: ghi không đơn vị")
        call("GET", "/integrations/webhooks", token=U, expect=403)
        call("POST", f"/integrations/webhooks/{ha}/ping", {}, token=U, expect=403)
        call("DELETE", f"/integrations/webhooks/{ha}"); call("DELETE", f"/integrations/webhooks/{hb}")
        check(sql(f"select count(*) from webhook_deliveries where company_id = {cid}") == "0", "xoá webhook → xoá lần gửi")
    finally:
        hookp.terminate()

    # 23. Cấu hình cột theo đơn vị (209): quản trị đặt cho bảng "approvals" (ẩn / thứ tự / tên / độ rộng / khoá); kiểm sai; người dùng khác của đơn vị đọc được, không sửa được;
    # đơn vị khác không thấy; bỏ cấu hình.
    cols = ["doc_type", "doc_no", "doc_date", "partner_name", "amount", "status", "step_name", "waiting_hours", "rule_name", "submitted_by_name", "submitted_at"]
    gl = {"hidden": ["rule_name", "ghost"], "col_order": ["doc_no", "doc_type", "waiting_hours"], "titles": {"submitted_by_name": "Nguoi lap de nghi", "doc_no": " "},
          "widths": {"partner_name": 260}, "frozen": 2, "columns": cols}
    for bad, why in ((dict(hidden=cols), "ẩn hết"), (dict(widths={"amount": 20}), "độ rộng 20"), (dict(frozen=11), "khoá 11 cột"), (dict(columns=[]), "thiếu cột"),
                     (dict(titles={"amount": "x" * 101}), "tên quá dài")):
        e = call("PUT", "/grid-layouts/approvals", {**gl, **bad}, expect=400)
        check(bool(e.get("message")), f"cấu hình cột sai ({why}) → 400: {e['message'][:60]}")
    call("PUT", "/grid-layouts/a%20b", gl, expect=400)
    call("PUT", "/grid-layouts/inventory/t240-test", gl); call("DELETE", "/grid-layouts/inventory/t240-test")
    call("PUT", "/grid-layouts/approvals", gl)
    got = next(x for x in call("GET", "/grid-layouts") if x["grid_key"] == "approvals")
    check(got["hidden"] == ["rule_name"] and got["col_order"] == ["doc_no", "doc_type", "waiting_hours"] and got["titles"] == {"submitted_by_name": "Nguoi lap de nghi"}
          and got["widths"] == {"partner_name": 260} and got["frozen"] == 2 and got["updated_by"], "lưu cấu hình: bỏ cột lạ / tên trống")
    check(any(x["grid_key"] == "approvals" for x in call("GET", "/grid-layouts", token=U)), "người dùng khác của đơn vị đọc được")
    call("PUT", "/grid-layouts/approvals", gl, token=U, expect=403)
    call("DELETE", "/grid-layouts/approvals", token=U, expect=403)
    check(not any(x["grid_key"] == "approvals" for x in call("GET", "/grid-layouts", cid=1)), "đơn vị khác không thấy")
    check(sql(f"select count(*) from change_log where table_name = 'grid_layouts' and row_id like '{cid},%'") != "0", "nhật ký thay đổi ghi cấu hình cột")
    call("DELETE", "/grid-layouts/approvals")
    check(call("GET", "/grid-layouts") == [], "bỏ cấu hình → trả cột mặc định")

    # 24. Hướng dẫn theo màn hình + góp ý / báo lỗi (210): hướng dẫn dùng chung (mã thử "t240/guide" — xoá cuối bước), chỉ quản trị hệ thống soạn;
    # t240a gửi phiếu, chỉ thấy phiếu của mình; quản trị phân công / đổi trạng thái / trao đổi; người gửi không đổi mức ưu tiên, đóng / mở lại được; người khác không xem được.
    GK = "t240/guide"
    check(call("GET", f"/screen-guides/{GK}") is None, "chưa có hướng dẫn")
    call("PUT", f"/screen-guides/{GK}", {"body": " "}, expect=400)
    call("PUT", f"/screen-guides/{GK}", {"body": "x"}, token=U, expect=403)
    call("PUT", f"/screen-guides/{GK}", {"body": "# Muc dich\nXem phieu.\n- Buoc 1\n- Buoc 2"})
    gd = call("GET", f"/screen-guides/{GK}", token=U)
    check(gd["body"].startswith("# Muc dich") and gd["updated_by"] and "t240/guide" in call("GET", "/screen-guides", token=U), "người dùng đọc được hướng dẫn, có trong danh sách")
    call("DELETE", f"/screen-guides/{GK}", token=U, expect=403)
    call("DELETE", f"/screen-guides/{GK}")
    check(call("GET", f"/screen-guides/{GK}") is None, "xoá hướng dẫn")
    iss = {"kind": "bug", "title": "Khong luu duoc phieu", "body": "Bam Luu thi bao loi.", "screen_key": "cash/payments", "screen_title": "Phieu chi",
           "error_ref": "E-240", "client_info": "t240-script"}
    for bad, why in ((dict(kind="x"), "loại lạ"), (dict(title=""), "thiếu tiêu đề"), (dict(body=" "), "thiếu nội dung")):
        call("POST", "/issues", {**iss, **bad}, token=U, expect=400)
    iid = call("POST", "/issues", iss, token=U)["id"]
    check([x["id"] for x in call("GET", "/issues?scope=all", token=U)] == [iid] and call("GET", "/issues/meta", token=U)["manage"] is False,
          "t240a: chỉ thấy phiếu của mình (scope=all không mở rộng)")
    D2 = login("t240d", "T240@pass1")
    call("GET", f"/issues/{iid}", token=D2, expect=404)
    call("POST", f"/issues/{iid}/comments", {"body": "xem"}, token=D2, expect=404)
    check(any(x["id"] == iid and x["created_by_name"] == "T240A" for x in call("GET", "/issues?scope=all")), "quản trị thấy phiếu của cả đơn vị")
    det = call("GET", f"/issues/{iid}")
    check(det["can_manage"] and any(a["id"] == ud for a in det["assignees"]), "quản trị: được quản lý, có danh sách người xử lý")
    call("PUT", f"/issues/{iid}", {"status": "in_progress", "priority": "high", "assigned_to": 999999}, expect=400)
    call("PUT", f"/issues/{iid}", {"status": "in_progress", "priority": "high", "assigned_to": ud})
    call("POST", f"/issues/{iid}/comments", {"body": "Da nhan, dang kiem tra."})
    call("PUT", f"/issues/{iid}", {"status": "in_progress", "priority": "low", "assigned_to": ud}, token=U, expect=403)
    call("PUT", f"/issues/{iid}", {"status": "resolved", "priority": "high", "assigned_to": ud}, token=U, expect=403)
    call("POST", f"/issues/{iid}/comments", {"body": "Cam on."}, token=U)
    call("PUT", f"/issues/{iid}", {"status": "resolved", "priority": "high", "assigned_to": ud})
    call("PUT", f"/issues/{iid}", {"status": "open", "priority": "high", "assigned_to": ud}, token=U)
    call("PUT", f"/issues/{iid}", {"status": "closed", "priority": "high", "assigned_to": ud}, token=U)
    e = call("POST", f"/issues/{iid}/comments", {"body": "Them"}, token=U, expect=400)
    det = call("GET", f"/issues/{iid}", token=U)
    check(det["issue"]["status"] == "closed" and det["issue"]["assigned_to_name"] == "T240D" and det["issue"]["priority"] == "high" and det["issue"]["resolved_at"]
          and len(det["comments"]) == 2 and det["comments"][1]["user_name"] == "T240A"
          and not det["can_manage"] and "mở lại" in e["message"], f"phiếu: xử lý → mở lại → đóng; 2 trao đổi; phiếu đóng không trao đổi thêm")

    # 25. Bảo vệ dữ liệu cá nhân (211): cấu hình (số ngày trả lời đơn vị đặt); yêu cầu của chủ thể (đối tượng KH01 / người ngoài), hạn trả lời, quá hạn, đóng cần kết quả;
    # tra dữ liệu KH01 (bảng nào có), xuất JSON (ghi nhật ký kiểm toán), ẩn danh trường liên hệ (tên / MST giữ, chứng từ giữ, nhật ký thay đổi ghi), kiểm trường lạ; quyền.
    check(call("GET", "/pdp/settings")["settings"] is None, "chưa cấu hình bảo vệ DLCN")
    call("PUT", "/pdp/settings", {"controller_name": None, "dpo_name": "Ng. phu trach", "dpo_email": "khong-email", "dpo_phone": None, "response_days": 10, "notes": None}, expect=400)
    call("PUT", "/pdp/settings", {"controller_name": None, "dpo_name": "Ng. phu trach", "dpo_email": None, "dpo_phone": None, "response_days": 0, "notes": None}, expect=400)
    r0 = call("POST", "/pdp/requests", {"subject_type": "other", "partner_id": None, "subject_name": "Nguoi ngoai", "contact": None, "kind": "access", "detail": None,
                                        "received_on": "2026-12-01"})
    check(r0["due_on"] is None, "chưa đặt số ngày → yêu cầu không có hạn")
    call("PUT", "/pdp/settings", {"controller_name": None, "dpo_name": "Ng. phu trach", "dpo_email": "dpo@t240.vn", "dpo_phone": "0912000222", "response_days": 10, "notes": None})
    kh1 = int(sql(f"select id from partners where company_id = {cid} and code = 'KH01'"))
    sql(f"update partners set email = 'kh01@x.vn', address = '1 Duong A', id_card_no = '001200000001', bank_account_no = '0123456789', bank_name = 'NH A', tax_code = '0101234567' where id = {kh1}")
    call("POST", "/pdp/requests", {"subject_type": "partner", "partner_id": None, "subject_name": None, "contact": None, "kind": "delete", "detail": None, "received_on": "2026-12-01"}, expect=400)
    call("POST", "/pdp/requests", {"subject_type": "other", "partner_id": None, "subject_name": "A", "contact": None, "kind": "delete", "detail": None, "received_on": "2099-01-01"}, expect=400)
    call("POST", "/pdp/requests", {"subject_type": "partner", "partner_id": kh1, "subject_name": None, "contact": None, "kind": "ban", "detail": None, "received_on": "2026-12-01"}, expect=400)
    r1 = call("POST", "/pdp/requests", {"subject_type": "partner", "partner_id": kh1, "subject_name": "bo qua", "contact": "kh01@x.vn", "kind": "delete",
                                        "detail": "Xin xoa thong tin lien he", "received_on": "2026-12-01"})
    check(r1["due_on"][:10] == "2026-12-11", f"hạn trả lời = ngày nhận + 10 ngày: {r1['due_on']}")
    rq = {x["id"]: x for x in call("GET", "/pdp/requests")}
    check(rq[r1["id"]]["subject_name"] == "Khach mot" and rq[r1["id"]]["partner_code"] == "KH01" and rq[r1["id"]]["overdue"], "yêu cầu: tên theo danh mục, quá hạn (11/12)")
    call("PUT", f"/pdp/requests/{r1['id']}", {"status": "done", "result": " "}, expect=400)
    mp = call("GET", f"/pdp/subjects/partner/{kh1}/map")
    tabs = {t["table"]: t["rows"] for t in mp["tables"]}
    check(mp["partner"]["id_card_no"] == "001200000001" and tabs.get("vouchers", 0) > 0 and tabs.get("pdp_requests") == 1, f"tra dữ liệu KH01: {tabs}")
    raw = urllib.request.urlopen(urllib.request.Request(B + f"/pdp/subjects/partner/{kh1}/export", headers={"Authorization": "Bearer " + A, "X-Company-Id": str(cid)}))
    ex = json.loads(raw.read().decode("utf-8"))
    check(raw.headers.get("Content-Disposition", "").find("du-lieu-ca-nhan-KH01.json") >= 0 and ex["partner"]["code"] == "KH01" and len(ex["vouchers"]) == tabs["vouchers"]
          and sql(f"select count(*) from audit_log where company_id = {cid} and action = 'export' and entity = 'pdp_subject'") == "1", "xuất dữ liệu JSON + nhật ký kiểm toán")
    call("POST", f"/pdp/subjects/partner/{kh1}/anonymize", {"fields": ["name"], "request_id": None}, expect=400)
    call("POST", f"/pdp/subjects/partner/{kh1}/anonymize", {"fields": [], "request_id": None}, expect=400)
    call("POST", f"/pdp/subjects/partner/{kh1}/anonymize", {"fields": ["email"], "request_id": r0["id"]}, expect=400)
    nv = int(sql(f"select count(*) from vouchers where partner_id = {kh1}"))
    an = call("POST", f"/pdp/subjects/partner/{kh1}/anonymize", {"fields": ["email", "address", "id_card_no", "bank_account_no", "bank_name", "phone"], "request_id": r1["id"]})
    row = sql(f"select concat_ws('|', name, tax_code, coalesce(email, '-'), coalesce(address, '-'), coalesce(id_card_no, '-'), coalesce(phone, '-')) from partners where id = {kh1}")
    check(row == "Khach mot|0101234567|-|-|-|-" and int(sql(f"select count(*) from vouchers where partner_id = {kh1}")) == nv and "KH01" in an["note"],
          f"ẩn danh: tên / MST giữ, trường liên hệ trống, chứng từ giữ: {row}")
    check(sql(f"select count(*) from change_log where table_name = 'partners' and row_id = '{kh1}' and changes ? 'id_card_no' and source like '%anonymize%'") == "1",
          "nhật ký thay đổi ghi lần ẩn danh")
    call("PUT", f"/pdp/requests/{r1['id']}", {"status": "done", "result": "Da an danh thong tin lien he."})
    rq = {x["id"]: x for x in call("GET", "/pdp/requests")}
    check(rq[r1["id"]]["status"] == "done" and rq[r1["id"]]["result"] == "Da an danh thong tin lien he.", "đóng yêu cầu, kết quả ghi lại")
    check(not rq[r1["id"]]["overdue"] and rq[r1["id"]]["closed_at"], "đã xử lý → hết quá hạn")
    call("GET", "/pdp/requests", token=U, expect=403)
    call("GET", f"/pdp/subjects/partner/{kh1}/export", token=U, expect=403)
    call("GET", f"/pdp/subjects/partner/{kh1}/map", cid=1, expect=404)

    # 26. Báo đăng nhập từ thiết bị mới (212): SMTP giả cổng 2542 (C:/temp/smtp240c). Chính sách bật thiếu đơn vị gửi thư → 400; lần đầu đăng nhập chỉ ghi nhận;
    # cùng thiết bị không báo; thiết bị khác (X-Erp-Device) → thư tới email tài khoản; không có mã → theo trình duyệt; tắt chính sách → không báo.
    # Chính sách đăng nhập dùng chung được trả lại như cũ (nhật ký thay đổi chính sách giữ nguyên).
    SMTP3 = "C:/temp/smtp240c"
    shutil.rmtree(SMTP3, ignore_errors=True); os.makedirs(SMTP3)
    smtp3 = subprocess.Popen([sys.executable, "-I", os.path.join(HERE, "smtp_sink.py"), SMTP3, "2542"])
    orig_lp = call("GET", "/admin/login-security/policy")
    try:
        time.sleep(0.8)
        e = call("PUT", "/admin/login-security/policy", {**orig_lp, "new_device_alert": True, "device_alert_company_id": None}, expect=400)
        check("thiết bị mới" in e["message"], f"bật báo thiết bị mới thiếu đơn vị gửi thư → 400: {e['message'][:60]}")
        call("PUT", "/mail/settings", {"enabled": True, "host": "localhost", "port": 2542, "use_tls": False, "username": None, "password_env": None,
                                       "from_address": "erp.t240@congty.vn", "from_name": "ERP 240", "remind_overdue": False, "remind_debt": False,
                                       "notify_recurring": False, "todo_digest": False, "remind_advance": False, "remind_other": False, "remind_prepay": False})
        call("PUT", "/admin/login-security/policy", {**orig_lp, "new_device_alert": True, "device_alert_company_id": cid})
        lp = call("GET", "/admin/login-security/policy")
        check(lp["new_device_alert"] and lp["device_alert_company_id"] == cid, "chính sách: bật báo thiết bị mới, gửi bằng thư của đơn vị thử")
        uf = call("POST", "/users", {"must_change_password": False, "username": "t240f", "full_name": "T240F", "email": "t240f@t240.vn", "password": "T240@pass1",
                                     "role_id": rapp, "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
        st["users"].append(uf); save()
        CH = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36"
        def login_dev(dev, ua=CH):
            h = {"Content-Type": "application/json", "User-Agent": ua}
            if dev: h["X-Erp-Device"] = dev
            r = urllib.request.Request(B + "/auth/login", method="POST", headers=h, data=json.dumps({"username": "t240f", "password": "T240@pass1"}).encode())
            with urllib.request.urlopen(r) as resp:
                return json.loads(resp.read())["token"]
        def dmails(n, wait=8):
            from email import policy as pol
            out = []
            for _ in range(wait * 4):
                out = []
                for f in sorted(os.listdir(SMTP3)):
                    m = email.message_from_bytes(open(os.path.join(SMTP3, f), "rb").read(), policy=pol.default)
                    if "thiết bị mới" in m["subject"]: out.append((m["to"], m["subject"], html.unescape(m.get_body(("html",)).get_content())))
                if len(out) >= n: break
                time.sleep(0.25)
            return out
        DEV1, DEV2 = "a" * 32, "b" * 32
        login_dev(DEV1); login_dev(DEV1)
        check(dmails(1, 2) == [] and sql(f"select count(*) from login_devices where user_id = {uf}") == "1", "lần đầu / cùng thiết bị → chỉ ghi nhận, không báo")
        login_dev(DEV2)
        m = dmails(1)
        check(len(m) == 1 and m[0][0] == "t240f@t240.vn" and "Chrome trên Windows" in m[0][2] and "mật khẩu" in m[0][2]
              and re.search(r"\d\d:\d\d \d\d/\d\d/20\d\d", m[0][2]), f"thiết bị khác → thư báo: {[x[1] for x in m]}")
        login_dev(DEV2); login_dev(DEV1)
        check(len(dmails(2, 2)) == 1, "đăng nhập lại thiết bị đã biết → không báo thêm")
        login_dev(None, "t240-curl/1.0")
        m = dmails(2)
        check(len(m) == 2 and "trình duyệt khác" in m[1][2], "không có mã thiết bị → nhận biết theo trình duyệt, báo thiết bị mới")
        check(sql(f"select count(*) from login_devices where user_id = {uf}") == "3" and
              sql(f"select count(*) from mail_log where company_id = {cid} and kind = 'new-device' and status = 'sent'") == "2", "3 thiết bị đã ghi, 2 thư trong nhật ký thư")
        call("PUT", "/admin/login-security/policy", {**orig_lp, "new_device_alert": False, "device_alert_company_id": cid})
        login_dev("c" * 32)
        check(len(dmails(3, 2)) == 2, "tắt chính sách → thiết bị mới không báo")
        call("GET", "/admin/login-security/policy", token=U, expect=403)
    finally:
        call("PUT", "/admin/login-security/policy", orig_lp)
        smtp3.terminate()

    # 27. Điều khiển tác vụ nền trên màn hình (213): kiểm dữ liệu (tạm dừng thiếu lý do, chu kỳ < 5 giây, tác vụ theo dõi không tạm dừng, tác vụ không có,
    # tác vụ tắt trong cấu hình); chu kỳ riêng 5 giây cho "error-notify" → chạy dày ngay; tạm dừng → không chạy theo lịch (chạy tay vẫn được); bỏ tạm dừng → chạy ngay;
    # trở về theo cấu hình máy chủ → xoá điều khiển. Nhật ký kiểm toán / thay đổi của lần điều khiển giữ nguyên.
    def ops_job(k):
        return next(j for j in call("GET", "/admin/ops/status")["jobs"] if j["key"] == k)
    def runs(k):
        return int(sql(f"select coalesce((select runs_total from job_status where job = '{k}'), 0)"))
    JK = "error-notify"
    try:
        for body, why in (({"paused": True, "interval_seconds": None, "note": " "}, "tạm dừng thiếu lý do"), ({"paused": False, "interval_seconds": 4, "note": None}, "chu kỳ 4 giây")):
            e = call("PUT", f"/admin/ops/jobs/{JK}/control", body, expect=400)
            check(bool(e.get("message")), f"điều khiển sai ({why}) → 400: {e['message'][:50]}")
        e = call("PUT", "/admin/ops/jobs/ops-monitor/control", {"paused": True, "interval_seconds": None, "note": "thu"}, expect=400)
        check("theo dõi" in e["message"], "không tạm dừng tác vụ theo dõi vận hành")
        call("PUT", "/admin/ops/jobs/khong-co/control", {"paused": False, "interval_seconds": None, "note": None}, expect=404)
        off = [j for j in call("GET", "/admin/ops/status")["jobs"] if not j["enabled"]]
        if off:
            e = call("PUT", f"/admin/ops/jobs/{off[0]['key']}/control", {"paused": False, "interval_seconds": 60, "note": None}, expect=400)
            check("cấu hình máy chủ" in e["message"], f"tác vụ tắt trong cấu hình ({off[0]['key']}) → không điều khiển được")
        call("PUT", f"/admin/ops/jobs/{JK}/control", {"paused": False, "interval_seconds": 5, "note": "Thu chu ky ngan"}, token=U, expect=403)
        j0 = ops_job(JK)
        check(j0["default_interval_seconds"] == 60 and j0["custom_interval_seconds"] is None and not j0["paused"], "mặc định: chu kỳ máy chủ 1 phút, không điều khiển")
        call("PUT", f"/admin/ops/jobs/{JK}/control", {"paused": False, "interval_seconds": 5, "note": "Thu chu ky ngan"})
        j1 = ops_job(JK)
        check(j1["interval_seconds"] == 5 and j1["custom_interval_seconds"] == 5 and j1["interval_label"] == "5 giây" and j1["control_by"] == "admin",
              f"chu kỳ riêng 5 giây: {j1['interval_label']}, đặt bởi {j1['control_by']}")
        r0 = runs(JK); time.sleep(16); r1 = runs(JK)
        check(r1 - r0 >= 2, f"chu kỳ 5 giây áp dụng ngay: {r1 - r0} lần trong 16 giây")
        call("PUT", f"/admin/ops/jobs/{JK}/control", {"paused": True, "interval_seconds": 5, "note": "Bao tri may chu thu"})
        time.sleep(2); r2 = runs(JK); time.sleep(11); r3 = runs(JK)
        j2 = ops_job(JK)
        check(r3 == r2 and j2["paused"] and j2["control_note"] == "Bao tri may chu thu" and not j2["overdue"], f"tạm dừng → không chạy theo lịch ({r3 - r2} lần trong 11 giây)")
        chk = next(c for c in call("GET", "/admin/ops/status")["checks"] if c["key"] == "job:" + JK)
        check(chk["level"] == "ok" and "Tạm dừng" in chk["message"], f"mục kiểm tra vận hành: {chk['message'][:60]}")
        call("POST", f"/admin/ops/jobs/{JK}/run", expect=202)
        for _ in range(40):
            if runs(JK) > r3: break
            time.sleep(0.25)
        check(runs(JK) == r3 + 1, "tạm dừng vẫn chạy tay được")
        r4 = runs(JK)
        call("PUT", f"/admin/ops/jobs/{JK}/control", {"paused": False, "interval_seconds": 600, "note": None})
        for _ in range(40):
            if runs(JK) > r4: break
            time.sleep(0.25)
        check(runs(JK) == r4 + 1, "bỏ tạm dừng → chạy ngay một lần (chu kỳ 10 phút)")
        check(sql(f"select count(*) from change_log where table_name = 'job_overrides' and row_id = '{JK}' and id > {st['cl_from']}") == "3", "nhật ký thay đổi: 3 lần điều khiển")
    finally:
        call("PUT", f"/admin/ops/jobs/{JK}/control", {"paused": False, "interval_seconds": None, "note": None})
    j3 = ops_job(JK)
    check(j3["custom_interval_seconds"] is None and not j3["paused"] and j3["interval_seconds"] == 60 and sql("select count(*) from job_overrides") == "0",
          "trở về theo cấu hình máy chủ → xoá điều khiển")

    # 28. Khôi phục giá trị cũ từ nhật ký thay đổi: đối tượng KH28 sửa 2 lần; phương án (khôi phục được / đã bị sửa tiếp); khôi phục trường đã bị sửa tiếp → 409;
    # khôi phục tên → nhật ký thay đổi + kiểm toán ghi lần khôi phục; lần sau hiện "đã là giá trị cũ"; khôi phục lần sửa sau; bảng không cho phép / lần thêm / đơn vị khác;
    # quyền (không sửa danh mục → 403); mã trùng → 409; bản ghi đã xoá → 404.
    def pput(pid, **kw):
        body = {"code": "KH28", "name": "Khach 28", "phone": "0901", "address": "Dia chi A", "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True}
        body.update(kw)
        call("PUT", f"/partners/{pid}", body)
    def hist(pid):
        return call("GET", f"/change-log/record?table=partners&id={pid}")["groups"]
    def prev(pid, tx, **kw):
        return {f["field"]: f for f in call("GET", f"/change-log/restore?table=partners&id={pid}&tx={tx}", **kw)["fields"]}
    p28 = call("POST", "/partners", {"code": "KH28", "name": "Khach 28", "phone": "0901", "address": "Dia chi A", "is_customer": True, "is_active": True})["id"]
    pput(p28, name="Khach 28 moi", phone="0902")
    pput(p28, name="Khach 28 moi", phone="0903", address="Dia chi B")
    g = hist(p28)
    check([x["op"] for x in g] == ["U", "U", "I"] and g[0]["can_restore"] and g[1]["can_restore"] and not g[2]["can_restore"], f"lịch sử: sửa, sửa, thêm — {[x['op'] for x in g]}")
    tx1, tx2, tx0 = g[1]["tx_id"], g[0]["tx_id"], g[2]["tx_id"]
    pv = prev(p28, tx1)
    check(pv["name"]["status"] == "ok" and pv["name"]["old"] == "Khach 28" and pv["phone"]["status"] == "changed" and pv["phone"]["current"] == "0903",
          f"phương án lần sửa 1: tên khôi phục được, điện thoại đã bị sửa tiếp ({pv['phone']['status_label']})")
    e = call("POST", "/change-log/restore", {"table": "partners", "id": str(p28), "tx_id": tx1, "fields": ["phone"]}, expect=409)
    check("đã bị sửa tiếp" in e["message"], "khôi phục trường đã bị sửa tiếp → 409")
    call("GET", f"/change-log/restore?table=partners&id={p28}&tx={tx1}", token=U, expect=403)
    call("POST", "/change-log/restore", {"table": "partners", "id": str(p28), "tx_id": tx1, "fields": ["name"]}, token=U, expect=403)
    r = call("POST", "/change-log/restore", {"table": "partners", "id": str(p28), "tx_id": tx1, "fields": ["name"]})
    check(r["restored"] == 1 and sql(f"select name || '|' || phone from partners where id = {p28}") == "Khach 28|0903", "khôi phục tên → Khach 28 (điện thoại giữ 0903)")
    g = hist(p28)
    check(g[0]["source"] and g[0]["source"].endswith("/change-log/restore") and [f["field"] for i in g[0]["items"] for f in i["fields"]] == ["name"],
          f"nhật ký thay đổi ghi lần khôi phục: {g[0]['source']}")
    check(sql(f"select count(*) from audit_log where company_id = {cid} and action = 'restore' and entity = 'partners' and entity_id = '{p28}' and detail like '%Khach 28%'") == "1",
          "nhật ký kiểm toán ghi lần khôi phục")
    check(prev(p28, tx1)["name"]["status"] == "same", "khôi phục lại lần nữa → đã là giá trị cũ")
    pv2 = prev(p28, tx2)
    check(pv2["phone"]["status"] == "ok" and pv2["address"]["status"] == "ok" and "name" not in pv2, "lần sửa 2: điện thoại, địa chỉ khôi phục được")
    call("POST", "/change-log/restore", {"table": "partners", "id": str(p28), "tx_id": tx2, "fields": ["phone", "address"]})
    check(sql(f"select phone || '|' || address from partners where id = {p28}") == "0902|Dia chi A", "khôi phục lần sửa 2 → 0902, Dia chi A")
    e = call("GET", f"/change-log/restore?table=partners&id={p28}&tx={tx0}", expect=400)
    check("lần sửa" in e["message"], "lần thêm bản ghi → không khôi phục")
    vid = sql(f"select id from vouchers where company_id = {cid} order by id limit 1")
    e = call("GET", f"/change-log/restore?table=vouchers&id={vid}&tx=1", expect=400)
    check("màn nghiệp vụ" in e["message"], "chứng từ → không khôi phục từ nhật ký")
    call("GET", f"/change-log/restore?table=partners&id={p28}&tx={tx1}", cid=1, expect=404)
    call("POST", "/change-log/restore", {"table": "partners", "id": str(p28), "tx_id": tx1, "fields": []}, expect=409)
    p29 = call("POST", "/partners", {"code": "KH29", "name": "Khach 29", "is_customer": True, "is_active": True})["id"]
    pput(p28, code="KH28B", phone="0902")
    tx3 = hist(p28)[0]["tx_id"]
    call("PUT", f"/partners/{p29}", {"code": "KH28", "name": "Khach 29", "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True})
    e = call("POST", "/change-log/restore", {"table": "partners", "id": str(p28), "tx_id": tx3, "fields": ["code"]}, expect=409)
    check("bản ghi khác dùng" in e["message"] and sql(f"select code from partners where id = {p28}") == "KH28B", f"mã cũ đã có đối tượng khác dùng → 409: {e['message'][:70]}")
    tx29 = hist(p29)[0]["tx_id"]
    call("DELETE", f"/partners/{p29}")
    e = call("GET", f"/change-log/restore?table=partners&id={p29}&tx={tx29}", expect=404)
    check("đã bị xoá" in e["message"], "bản ghi đã xoá → không khôi phục")
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from saved_filters where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from jobs where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    for u in st.get("users", []):
        sql(f"delete from report_column_prefs where user_id = {u}; delete from login_sessions where user_id = {u};delete from login_failures where user_id = {u}; delete from user_companies where user_id = {u}; delete from users where id = {u}")
    for r in st.get("roles", []):
        sql(f"delete from roles where id = {r}")
    if "audit_from" in st:
        sql(f"delete from audit_log where id > {st['audit_from']} and (entity in ('role', 'user', 'company') or (entity = 'job' and (detail like '%report-export-purge%' or detail like '%report-schedules%' or detail like '%debt-reminders%' or detail like '%approval-reminders%' or detail like '%(webhooks)%')))")
    if "acl_from" in st:
        sql(f"delete from api_call_log where id > {st['acl_from']} and company_id is null and path = '/api/integrations/payroll'")
    if "cl_from" in st:
        sql(f"delete from change_log where id > {st['cl_from']} and (table_name in ('roles', 'users', 'user_companies', 'companies', 'report_settings') or company_id = {cid or 0})")
        # Hướng dẫn thử (dùng chung, không gắn đơn vị): bước 24 (t240/guide) và ui/erp-252 (sys/sms).
        sql(f"delete from change_log where id > {st['cl_from']} and table_name = 'screen_guides' and (row_id = 't240/guide' or (row_id = 'sys/sms' and source like '%/screen-guides/sys/sms'))")
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
    print(sql("select count(*) from companies"), sql("select sum(debit)::numeric(18,2) || '/' || count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from roles"), sql("select count(*) from report_settings"))
