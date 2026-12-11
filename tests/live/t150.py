import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (111): lệnh sản xuất — số tự cấp, định mức NVL chụp lúc lập (gồm hao hụt), phiếu xuất NVL / nhập lại NVL thừa gắn lệnh, báo hoàn thành,
# tiến độ (thành phẩm %, NVL định mức / đã xuất / còn phải xuất / vượt định mức), SL hoàn thành theo tháng cho màn tính giá thành, tính giá thành theo vụ
# việc, chặn báo hoàn thành tháng đã tính giá thành, các trường hợp bị chặn (sửa thành phẩm sau khi hoàn thành, huỷ / xoá lệnh đã dùng, lệnh kết thúc).
# Chạy: python -I tests/live/t150.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state150.json")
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


def trade(t, date, lines, partner=None, header=None, order=None, expect=200):
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
         "partner_name": None, "partner_address": None, "contact_person": None, "description": f"{t} {date}",
         "header_account": header, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None,
         "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "production_order_id": order,
         "lines": [{"item_id": it, "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10,
                    "discount_rate": None, "discount_amount": None, "account": None, "job_id": job, "quantity": q,
                    "unit_price": p, "order_line_id": None} for it, q, p, job in lines]}
    r = call("POST", "/trade-vouchers", b, expect=expect)
    return r["id"] if expect == 200 else r


def po(lines, code=None, date="2026-03-01", due="2026-03-31", job=None, expect=200, oid=None, desc="Lenh thu"):
    b = {"code": code, "order_date": date, "due_date": due, "job_id": job, "warehouse_id": None, "finished_warehouse_id": st["wh"], "description": desc,
         "lines": [{"item_id": it, "quantity": q, "note": None} for it, q in lines]}
    return call("PUT" if oid else "POST", f"/production-orders/{oid}" if oid else "/production-orders", b, expect=expect)


def complete(oid, date, pairs, expect=200):
    return call("POST", f"/production-orders/{oid}/completions", {"date": date, "lines": [{"line_id": l, "quantity": q, "note": None} for l, q in pairs]},
                expect=expect)


if step == "run":
    cid = call("POST", "/companies", {"code": "T150", "name": "Don vi thu lenh san xuat", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    st["wh"] = int(sql(f"select min(id) from warehouses where company_id = {cid}")); save()
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp"], [["NCC01", "Nha cung cap", "x"]]))
    ncc = int(sql(f"select id from partners where company_id = {cid}"))
    item = lambda c, t: call("POST", "/items", {"code": c, "name": f"Hang {c}", "unit": "Cái", "item_type": t, "vat_rate": 10, "is_active": True,
                                                 "cost_method": "average"})["id"]
    n1, n2, tp1, tp2 = item("NVL1", "material"), item("NVL2", "material"), item("TP1", "finished"), item("TP2", "finished")
    call("PUT", f"/boms/{tp1}", {"lines": [{"material_id": n1, "quantity": 2, "loss_rate": 5, "note": None}, {"material_id": n2, "quantity": 1, "loss_rate": 0, "note": None}]})
    call("PUT", f"/boms/{tp2}", {"lines": [{"material_id": n1, "quantity": 1, "loss_rate": 0, "note": None}]})
    job = call("POST", "/jobs", {"code": "J150", "name": "Don hang thang 3", "is_active": True})["id"]
    trade("MH", "2026-02-20", [(n1, 1000, 10_000, None), (n2, 500, 20_000, None)], partner=ncc)

    # Lập lệnh: số tự cấp, định mức chụp lại; NVL không phải thành phẩm bị chặn; trùng số bị chặn.
    po([(n1, 5)], expect=400)
    o = po([(tp1, 100), (tp2, 50)], job=job)
    check(o["code"] == "LSX2603-001", f"số lệnh tự cấp {o['code']}")
    po([(tp1, 1)], code="LSX2603-001", expect=409)
    oid = o["id"]
    d = call("GET", f"/production-orders/{oid}")
    m = {x["item_code"]: x for x in d["materials"]}
    check((m["NVL1"]["norm_planned"], m["NVL2"]["norm_planned"], m["NVL1"]["to_issue"]) == (260, 100, 260), "định mức: NVL1 2,1 × 100 + 1 × 50 = 260, NVL2 100")
    # Đổi định mức sau khi lập lệnh: lệnh giữ định mức cũ.
    call("PUT", f"/boms/{tp2}", {"lines": [{"material_id": n1, "quantity": 3, "loss_rate": 0, "note": None}]})
    check({x["item_code"]: x["norm_planned"] for x in call("GET", f"/production-orders/{oid}")["materials"]}["NVL1"] == 260, "đổi định mức sau: lệnh giữ định mức đã chụp")

    # Xuất NVL theo lệnh (Nợ 621, vụ việc của lệnh), nhập lại 10 NVL1 thừa; phiếu mua hàng không gắn lệnh được.
    trade("XK", "2026-03-05", [(n1, 200, None, job), (n2, 100, None, job)], header="621", order=oid)
    trade("NK", "2026-03-20", [(n1, 10, 10_000, job)], header="621", order=oid)
    trade("MH", "2026-03-05", [(n1, 1, 10_000, None)], partner=ncc, order=oid, expect=400)
    m = {x["item_code"]: x for x in call("GET", f"/production-orders/{oid}")["materials"]}
    check((m["NVL1"]["issued"], m["NVL1"]["to_issue"], m["NVL2"]["issued"], m["NVL2"]["to_issue"]) == (190, 70, 100, 0), "đã xuất NVL1 190 (200 − 10), còn 70; NVL2 đủ")

    # Báo hoàn thành; sửa thành phẩm sau khi đã báo bị chặn, sửa diễn giải được.
    lines = {l["item_code"]: l["id"] for l in call("GET", f"/production-orders/{oid}")["lines"]}
    complete(oid, "2026-02-28", [(lines["TP1"], 1)], expect=400)
    complete(oid, "2026-03-10", [(lines["TP1"], 60), (lines["TP2"], 50)])
    d = call("GET", f"/production-orders/{oid}")
    m = {x["item_code"]: x for x in d["materials"]}
    check(d["percent"] == 73.3 and (m["NVL1"]["norm_completed"], m["NVL1"]["over_norm"], m["NVL2"]["over_norm"]) == (176, 14, 40),
          f"hoàn thành 73,3%; định mức theo SL hoàn thành NVL1 176 → vượt 14, NVL2 vượt 40 ({d['percent']})")
    po([(tp1, 100)], job=job, oid=oid, expect=400)                # bỏ thành phẩm đã báo hoàn thành
    po([(tp1, 50), (tp2, 50)], job=job, oid=oid, expect=400)      # giảm dưới SL đã hoàn thành
    po([(tp1, 120), (tp2, 50)], job=job, oid=oid, desc="Doi dien giai")   # tăng SL: được, giữ định mức đã chụp
    check({x["item_code"]: x["norm_planned"] for x in call("GET", f"/production-orders/{oid}")["materials"]}["NVL1"] == 302, "tăng TP1 lên 120: NVL1 2,1 × 120 + 50 = 302")
    complete(oid, "2026-03-25", [(lines["TP1"], 70)], expect=400)   # 60 + 70 > 120
    complete(oid, "2026-03-25", [(lines["TP1"], 60)])
    lst = call("GET", "/production-orders?status=open")
    check(lst[0]["percent"] == 100 and lst[0]["description"] == "Doi dien giai" and lst[0]["voucher_count"] == 2, "danh sách: 100%, 2 phiếu kho")

    # SL hoàn thành tháng 3 cho tính giá thành; tính giá thành theo vụ việc.
    comp = call("GET", "/production-orders/completions?year=2026&month=3")
    check(sorted((c["job_id"], c["item_id"], c["quantity"], c["warehouse_id"]) for c in comp) == sorted([(job, tp1, 120, st["wh"]), (job, tp2, 50, st["wh"])]),
          "SL hoàn thành tháng 3 theo vụ việc")
    prods = [{"item_id": c["item_id"], "warehouse_id": c["warehouse_id"], "quantity": c["quantity"], "coefficient": 1, "norm_cost": None} for c in comp]
    run = call("POST", "/costing/run", {"year": 2026, "month": 3, "wip_closing": 0, "products": [], "mode": "job", "alloc_method": "coefficient",
                                        "wip_method": "manual", "shared_basis": "direct", "pools": [{"job_id": job, "wip_closing": 0, "wip_quantity": 0, "products": prods}]})
    check(run["total"] == 3_900_000, f"giá thành = NVL1 (200 − 10) × 10.000 + NVL2 100 × 20.000 = {run['total']}")
    nk = sql(f"select string_agg(i.code || ':' || t.quantity::int, ',' order by i.code) from trade_lines t join items i on i.id = t.item_id where t.voucher_id = {run['nk_voucher_id']}")
    check(nk == "TP1:120,TP2:50", f"nhập kho thành phẩm theo SL hoàn thành: {nk}")
    # Tháng đã tính giá thành: không báo / xoá hoàn thành được.
    complete(oid, "2026-03-28", [(lines["TP2"], 1)], expect=400)
    cid1 = call("GET", f"/production-orders/{oid}")["completions"][0]["id"]
    call("DELETE", f"/production-orders/completions/{cid1}", expect=400)
    call("DELETE", "/costing?year=2026&month=3")
    call("DELETE", f"/production-orders/completions/{cid1}")
    complete(oid, "2026-03-10", [(lines["TP1"], 60)])

    # Huỷ / xoá lệnh đã dùng bị chặn; kết thúc lệnh → không gắn thêm phiếu; mở lại được.
    call("POST", f"/production-orders/{oid}/status", {"status": "cancelled"}, expect=400)
    call("DELETE", f"/production-orders/{oid}", expect=409)
    call("POST", f"/production-orders/{oid}/status", {"status": "done"})
    trade("XK", "2026-03-26", [(n1, 1, None, job)], header="621", order=oid, expect=400)
    call("POST", f"/production-orders/{oid}/completions", {"date": "2026-03-27", "lines": [{"line_id": lines["TP1"], "quantity": 1, "note": None}]}, expect=400)
    call("POST", f"/production-orders/{oid}/status", {"status": "open"})
    o2 = po([(tp2, 5)], date="2026-03-15")
    check(o2["code"] == "LSX2603-002", "lệnh thứ hai")
    call("DELETE", f"/production-orders/{o2['id']}")
    check(len(call("GET", "/production-orders/options")) == 1, "ô chọn lệnh")
    print("XONG t150")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from stock_entries where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from production_orders where company_id = {cid}; delete from item_bom_history where company_id = {cid}; "
                  f"delete from item_boms where company_id = {cid}; delete from items where company_id = {cid}; delete from jobs where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
