import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (129): đơn đặt hàng bán là đối tượng tập hợp chi phí — tạo / gắn / bỏ gắn vụ việc cho đơn, hoá đơn lập theo đơn nhận vụ việc của đơn,
# tính giá thành theo đối tượng, báo cáo chi phí – giá thành – lãi gộp theo đơn hàng; gợi ý phương pháp tính giá thành theo số liệu tháng.
# Chạy: python -I tests/live/t176.py run | ui | ui2 | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state176.json")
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


def xlsx(headers, rows):
    wb = openpyxl.Workbook()
    ws = wb.active
    ws.append(headers)
    for r in rows:
        ws.append(r)
    b = io.BytesIO()
    wb.save(b)
    return b.getvalue()


def imp(kind, content):
    return call("POST", f"/import/{kind}?apply=true&replace=false", files=(f"{kind}.xlsx", content, "application/octet-stream"))


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def line(dr, cr, amt, job=None):
    return {"debit_account": dr, "credit_account": cr, "amount": amt, "description": f"CP {dr}", "partner_id": None, "job_id": job,
            "vat_rate": None, "vat_base": None}


def pk(date, lines):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": "Chi phi san xuat",
                                      "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None,
                                      "attachments_count": 0, "post": True, "lines": lines})["id"]


def line(dr, cr, amt, job=None):
    return {"debit_account": dr, "credit_account": cr, "amount": amt, "description": f"CP {dr}", "partner_id": None, "job_id": job,
            "vat_rate": None, "vat_base": None}


def pk(date, lines):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": "Chi phi san xuat",
                                      "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None,
                                      "attachments_count": 0, "post": True, "lines": lines})["id"]


def trade(t, date, lines, partner=None, order=None):
    return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                            "partner_name": None, "partner_address": None, "contact_person": None, "description": f"{t} thu 176", "header_account": None,
                                            "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None,
                                            "order_id": order, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
                                            "lines": [{"item_id": i, "warehouse_id": None, "to_warehouse_id": None, "description": None, "quantity": q, "unit_price": p,
                                                       "discount_rate": None, "discount_amount": None, "vat_rate": 10 if t in ("MH", "HD") else None, "account": None,
                                                       "job_id": None, "order_line_id": ol} for i, q, p, ol in lines]})["id"]


if step in ("run", "ui", "ui2"):
    cid = call("POST", "/companies", {"code": "T176", "name": "Don vi thu gia thanh theo don hang", "tax_code": None, "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01",
                                      "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    wh = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    tp1 = call("POST", "/items", {"code": "TP1", "name": "Tu go", "unit": "Cái", "item_type": "finished", "vat_rate": 10, "is_active": True,
                                  "cost_method": "average"})["id"]
    ka = call("POST", "/partners", {"code": "KA", "name": "Khach A", "is_customer": True, "is_supplier": False})["id"]
    kb = call("POST", "/partners", {"code": "KB", "name": "Khach B", "is_customer": True, "is_supplier": False})["id"]
    ncc = call("POST", "/partners", {"code": "NCC", "name": "Nha cung cap", "is_customer": False, "is_supplier": True})["id"]
    order = lambda kind, p, desc, expect=200: call("POST", "/orders", {"kind": kind, "order_no": None, "order_date": "2026-01-05", "delivery_date": "2026-02-10",
        "partner_id": p, "description": desc, "status": "open", "lines": [{"item_id": tp1, "description": None, "quantity": 10, "unit_price": 500_000,
        "discount_rate": None, "discount_amount": None, "vat_rate": 10}]}, expect=expect)["id"]
    so = order("SO", ka, "Tu go phong khach")
    so2 = order("SO", kb, "Tu go KB")
    po = order("PO", ncc, "Mua")
    if step == "ui":
        pk("2026-01-20", [line("621", "3341", 1_000_000), line("622", "3341", 400_000)])
        print("cid", cid, "so", so)
        sys.exit(0)
    if step == "ui2":    # cho ui/erp-288: tháng 1, 2 đã tính giá thành, sau đó thêm chi phí tháng 1
        one = lambda m: {"year": 2026, "month": m, "wip_closing": 0, "mode": "simple", "products": [{"item_id": tp1, "warehouse_id": wh, "quantity": 10, "coefficient": 1}]}
        for m in (1, 2):
            pk(f"2026-0{m}-20", [line("621", "3341", 1_000_000), line("622", "3341", 400_000)])
            call("POST", "/costing/run", one(m))
        pk("2026-01-25", [line("622", "3341", 50_000)])
        print("cid", cid)
        sys.exit(0)
    # 1) Tạo vụ việc từ đơn: mã = số đơn, khách, giá trị trước thuế, ngày giao.
    no = call("GET", f"/orders/{so}")["header"]["order_no"]
    j = call("POST", f"/orders/{so}/job", {"job_id": None})
    check(j["code"] == no and j["name"] == f"Đơn hàng {no} – Khach A (Tu go phong khach)", f"vụ việc từ đơn: {j['code']} / {j['name']}")
    jr = sql(f"select partner_id, contract_value::int, start_date, end_date, status from jobs where id = {j['id']}")
    check(jr == f"{ka}|5000000|2026-01-05|2026-02-10|active", f"vụ việc: khách, giá trị, ngày ({jr})")
    call("POST", f"/orders/{so}/job", {"job_id": None}, expect=409)
    call("POST", f"/orders/{po}/job", {"job_id": None}, expect=400)
    call("POST", f"/orders/{so2}/job", {"job_id": j["id"]}, expect=400)          # vụ việc của khách khác
    jx = call("POST", "/jobs", {"code": "CHUNG", "name": "Vu viec chung", "is_active": True})["id"]
    call("POST", f"/orders/{so2}/job", {"job_id": jx})
    call("POST", f"/orders/{so}/job", {"job_id": jx}, expect=409)               # đã là đối tượng của đơn khác
    call("DELETE", f"/orders/{so2}/job")
    call("DELETE", f"/orders/{so2}/job", expect=404)
    lst = {x["id"]: x for x in call("GET", "/orders?kind=SO&from=2026-01-01&to=2026-12-31")}
    check(lst[so]["job_code"] == no and lst[so2]["job_code"] is None, "danh sách đơn: cột đối tượng THCP")
    # 2) Chi phí tháng 1: trực tiếp theo đơn + chi phí chung; gợi ý phương pháp.
    pk("2026-01-20", [line("621", "3341", 1_000_000, j["id"]), line("622", "3341", 400_000, j["id"]), line("6271", "3341", 300_000)])
    sg = call("GET", "/costing/suggest?year=2026&month=1")
    check(sg["mode"] == "job" and sg["wip_method"] == "manual" and sg["shared_basis"] == "621" and any("1 đơn đặt hàng" in r for r in sg["reasons"]),
          f"gợi ý tháng 1: theo đối tượng, phân bổ chung theo 621 ({sg['mode']}, {sg['shared_basis']}, {sg['reasons']})")
    check(sg["signals"]["order_jobs"] == 1 and float(sg["signals"]["shared_cost"]) == 300_000, "gợi ý: số liệu")
    jan = {"year": 2026, "month": 1, "wip_closing": 0, "products": [], "mode": "job", "alloc_method": "coefficient", "wip_method": "manual",
           "shared_basis": "621", "pools": [{"job_id": j["id"], "wip_closing": 0, "wip_quantity": 0,
                                            "products": [{"item_id": tp1, "warehouse_id": wh, "quantity": 10, "coefficient": 1, "norm_cost": None}]}]}
    call("POST", "/costing/run", jan)
    oc = call("GET", f"/reports/order-costing?asOf=2026-01-31&orderId={so}")[0]
    check(float(oc["incurred"]) == 1_700_000 and float(oc["wip"]) == 0 and float(oc["output"]) == 1_700_000 and float(oc["revenue"]) == 0,
          f"theo đơn sau tính giá thành: tập hợp 1,7tr gồm chung 0,3tr ({oc['incurred']}, {oc['wip']}, {oc['output']})")
    # 2b) Chứng từ đổi sau lần tính: báo cần tính lại (màn tính giá thành, thực hiện cuối kỳ, kiểm tra khoá sổ); gỡ chứng từ thì hết báo.
    stale = lambda m=1: call("GET", f"/costing?year=2026&month={m}")["run"]["stale"]
    peJob = lambda: [x for x in call("GET", "/period-end/status?year=2026&month=1")["jobs"] if x["job"] == "costing"][0]["stale"]
    chk = lambda: [x for x in call("GET", "/periods/2026/1/close-check")["items"] if x["key"] == "job-costing"]
    check(not stale() and not peJob() and not chk(), "vừa tính xong: không báo đổi")
    late = pk("2026-01-25", [line("622", "3341", 50_000, j["id"])])
    check(stale() and peJob() and chk()[0]["severity"] == "high", "thêm chi phí sau lần tính: báo cần tính lại")
    call("DELETE", f"/vouchers/{late}")
    check(not stale() and not peJob(), "xoá chứng từ thêm: hết báo")
    sql(f"update period_jobs set detail = detail - 'cost_sig' where company_id = {cid} and job = 'costing'")
    check(not stale(), "lần tính cũ chưa lưu chữ ký: so tổng, không báo nhầm")
    late = pk("2026-01-25", [line("622", "3341", 50_000, j["id"])])
    check(stale(), "lần tính cũ chưa lưu chữ ký: tổng đổi thì báo")
    call("DELETE", f"/vouchers/{late}")
    call("POST", "/costing/run", jan)
    # 3) Hoá đơn bán theo đơn: dòng không ghi vụ việc nhận vụ việc của đơn.
    d = call("GET", f"/orders/{so}")
    hd = trade("HD", "2026-02-05", [(tp1, 10, 500_000, d["lines"][0]["id"])], partner=ka, order=so)
    check(sql(f"select string_agg(distinct coalesce(job_id, 0)::text, ',') from trade_lines where voucher_id = {hd}") == str(j["id"]), "hoá đơn theo đơn: dòng nhận vụ việc của đơn")
    gl = sql(f"select string_agg(account || ':' || coalesce(job_id, 0), ',' order by account) from ledger_entries where voucher_id = {hd} and account ~ '^(511|632)'")
    check(gl.startswith("511") and gl.endswith(f":{j['id']},632:{j['id']}"), f"sổ cái 511, 632 theo vụ việc ({gl})")
    oc = call("GET", f"/reports/order-costing?asOf=2026-02-28")
    oc = [x for x in oc if x["id"] == so][0]
    check(float(oc["revenue"]) == 5_000_000 and float(oc["cogs"]) == 1_700_000 and float(oc["gross"]) == 3_300_000 and float(oc["margin"]) == 66
          and float(oc["delivered_rate"]) == 100 and float(oc["expected"]) == 3_300_000 and float(oc["value"]) == 5_000_000,
          f"lãi gộp theo đơn: 5tr − 1,7tr ({oc['revenue']}, {oc['cogs']}, {oc['margin']}%)")
    check(len(call("GET", "/reports/order-costing?status=cancelled")) == 0, "lọc trạng thái")
    # 3b) Tháng sau đã tính: màn tháng 1 liệt kê; đổi chi phí tháng 1 lan dở dang sang tháng 2.
    pk("2026-02-10", [line("622", "3341", 100_000, j["id"])])
    call("POST", "/costing/run", {**jan, "month": 2, "pools": [{**jan["pools"][0], "wip_closing": 100_000, "products": []}]})
    late = pk("2026-01-25", [line("622", "3341", 50_000, j["id"])])
    lt = call("GET", "/costing?year=2026&month=1")["later"]
    check([(x["month"], x["stale"]) for x in lt] == [(2, True)], f"tháng sau đã tính và cần tính lại ({lt})")
    call("DELETE", f"/vouchers/{late}")
    check(not call("GET", "/costing?year=2026&month=1")["later"][0]["stale"], "gỡ chi phí: tháng 2 hết báo")
    call("DELETE", "/costing?year=2026&month=2")
    sql(f"delete from vouchers where company_id = {cid} and voucher_type = 'PK' and voucher_date = '2026-02-10'")
    # 4) Tháng 2 không có số liệu sản xuất: giữ phương pháp kỳ trước; tháng 3 chỉ có chi phí chung: gợi ý giản đơn, cảnh báo đổi phương pháp.
    sg2 = call("GET", "/costing/suggest?year=2026&month=2")
    check(sg2["mode"] == "job" and sg2["shared_basis"] == "direct" and not sg2["warnings"], f"gợi ý tháng 2: giữ kỳ trước ({sg2['mode']}, {sg2['warnings']})")
    pk("2026-03-10", [line("6271", "3341", 200_000)])
    sg3 = call("GET", "/costing/suggest?year=2026&month=3")
    check(sg3["mode"] == "simple" and any("nhất quán" in w for w in sg3["warnings"]), f"gợi ý tháng 3 ({sg3['mode']}, {sg3['warnings']})")
    call("GET", "/costing/suggest?year=2026&month=13", expect=400)
    # 5) Bỏ gắn: chứng từ giữ vụ việc.
    call("DELETE", f"/orders/{so}/job")
    check(len(call("GET", "/reports/order-costing")) == 0 and sql(f"select count(*) from trade_lines where voucher_id = {hd} and job_id = {j['id']}") == "1",
          "bỏ gắn: báo cáo không còn đơn, chứng từ giữ vụ việc")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from costing_elements where company_id = {cid}; delete from period_jobs where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from jobs where company_id = {cid}; delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; "
                  f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
