import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (117): hàng về trước, hoá đơn về sau — hoá đơn mua "Hàng về chưa có hoá đơn" (Nợ kho / Có 331 tiền hàng, không thuế, không lên bảng kê / 01/TNDN),
# danh sách chờ + thuế mặc định theo mặt hàng, kiểm dữ liệu khi nhận, chứng từ NH Nợ 1331 / Có 331 lên bảng kê kỳ nhận, 01/GTGT, đối chiếu; hoá đơn mua đã nhận
# bị khoá; xoá lần nhận; hàng không chịu thuế. Chạy: python -I tests/live/t158.py run | ui | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state158.json")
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



def mh(date, lines, later=True, partner=None, inv=None, currency="VND", rate=1, is_import=False, costs=None, expect=200, vid=None, post=True):
    b = {"voucher_type": "MH", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner or st["ncc"],
         "partner_name": None, "partner_address": None, "contact_person": None, "description": f"Mua hang {date}",
         "header_account": "331", "invoice_series": "C26TAA" if inv else None, "invoice_no": inv, "invoice_date": date if inv else None, "due_date": None,
         "order_id": None, "attachments_count": 0, "post": post, "currency": currency, "exchange_rate": rate, "cost_method": "value", "invoice_later": later,
         "is_import": is_import, "costs": costs,
         "lines": [{"item_id": st[it], "warehouse_id": st["wh"], "to_warehouse_id": None, "description": None, "vat_rate": vr, "discount_rate": None,
                    "discount_amount": None, "account": None, "job_id": None, "quantity": q, "unit_price": p, "order_line_id": None} for it, q, p, vr in lines]}
    r = call("PUT" if vid else "POST", f"/trade-vouchers/{vid}" if vid else "/trade-vouchers", b, expect=expect)
    return (vid or r["id"]) if expect == 200 else r


def gl(vid):
    return sql(f"select coalesce(string_agg(debit_account||'/'||credit_account||':'||amount::bigint, ' ' order by debit_account, credit_account, amount), '') "
               f"from voucher_lines where voucher_id = {vid}")


def bal(acc):
    return int(float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {st['cid']} and account like '{acc}%'")))


def vat_in(f, t):
    return [(r["voucher_no"][:2], r["invoice_no"], r["net"], r["vat"]) for r in call("GET", f"/tax/vat-list?side=in&from={f}&to={t}")["rows"]]


def receipt(items, date="2026-04-05", no="0000555", inv_date="2026-04-02", expect=200, partner=None):
    return call("POST", "/invoice-receipts", {"partner_id": partner or st["ncc"], "date": date, "invoice_series": "1C26TBB", "invoice_no": no,
                                              "invoice_date": inv_date, "description": None,
                                              "items": [{"purchase_id": p, "rate": r, "base": b, "vat": v} for p, r, b, v in items]}, expect=expect)


if step == "run":
    cid = call("POST", "/companies", {"code": "T158", "name": "Don vi thu nhan hoa don", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Mã số thuế"], [["NCC01", "Cong ty cung cap A", "x", "0101234567"],
                                                                                         ["NCC02", "Cong ty cung cap B", "x", "0107654321"]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["ncc"], st["ncc2"] = pid["NCC01"], pid["NCC02"]
    st["A"] = call("POST", "/items", {"code": "A158", "name": "Hang A", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"})["id"]
    st["B"] = call("POST", "/items", {"code": "B158", "name": "Hang B", "unit": "Cái", "item_type": "goods", "vat_rate": 5, "is_active": True, "cost_method": "average"})["id"]
    st["wh"] = int(sql(f"select min(id) from warehouses where company_id = {cid}")); save()

    # 1) Hàng về chưa có hoá đơn: chỉ hoá đơn mua VND, không nhập khẩu.
    mh("2026-03-02", [("A", 1, 100_000, 10)], currency="USD", rate=25_000, expect=400)
    mh("2026-03-02", [("A", 1, 100_000, 10)], is_import=True, expect=400)
    m1 = mh("2026-03-02", [("A", 10, 100_000, 10), ("B", 4, 50_000, 5)],
            costs=[{"description": "Van chuyen", "account": "331", "partner_id": None, "amount": 50_000, "vat_rate": 10}])
    check(gl(m1) == "1561/331:1250000", f"MH chưa có hoá đơn: chỉ Nợ kho / Có 331 tiền hàng + chi phí, không 1331 ({gl(m1)})")
    d = call("GET", f"/trade-vouchers/{m1}")
    check(d["header"]["invoice_later"] and d["header"]["invoice_no"] is None and all(l["vat_rate"] is None for l in d["lines"]), "đánh dấu, không số hoá đơn, không thuế suất")
    m2 = mh("2026-03-10", [("A", 5, 100_000, 10)])
    m3 = mh("2026-03-12", [("A", 1, 100_000, None)], later=False)   # mua không hoá đơn thật (01/TNDN)
    check(vat_in("2026-03-01", "2026-03-31") == [("MH", None, 100_000, 0)], f"bảng kê mua vào tháng 3: không có hàng chờ hoá đơn ({vat_in('2026-03-01', '2026-03-31')})")
    tndn = [r["voucher_id"] for r in call("GET", "/tax/no-invoice-purchases?from=2026-01-01&to=2026-03-31")]
    check(tndn == [m3], f"01/TNDN: chỉ hoá đơn mua không hoá đơn thật, không có hàng chờ hoá đơn ({tndn})")

    # 2) Danh sách chờ hoá đơn + nhóm thuế mặc định theo mặt hàng (chi phí của người bán vào nhóm lớn nhất).
    P = {p["id"]: p for p in call("GET", "/invoice-receipts/pending")}
    check(set(P) == {m1, m2}, "chờ hoá đơn: 2 hoá đơn mua")
    check([(g["rate"], g["base"], g["vat"]) for g in P[m1]["groups"]] == [(10, 1_050_000, 105_000), (5, 200_000, 10_000)] and P[m1]["net"] == 1_250_000,
          f"MH1: 10% 1.050.000 (gồm vận chuyển) / 5% 200.000 ({P[m1]['groups']})")
    # Sửa hoá đơn mua đang chờ: được.
    mh("2026-03-10", [("A", 6, 100_000, 10)], vid=m2)
    check(call("GET", "/invoice-receipts/pending?partnerId=" + str(st["ncc"]))[1]["net"] == 600_000, "sửa MH2 khi chờ hoá đơn: được (600.000)")

    # 3) Kiểm dữ liệu khi nhận.
    ok_items = [(m1, 10, 1_050_000, 105_000), (m1, 5, 200_000, 10_000), (m2, 10, 600_000, 60_000)]
    receipt(ok_items, inv_date="2026-04-06", expect=400)                                   # ngày HĐ sau ngày nhận
    receipt(ok_items, date="2026-03-05", inv_date="2026-03-05", expect=400)                # trước ngày hạch toán MH2
    receipt([(m1, 10, 1_000_000, 100_000), (m1, 5, 200_000, 10_000)], expect=400)          # tiền hàng không khớp
    receipt([(m1, 10, 1_050_000, 150_000), (m1, 5, 200_000, 10_000)], expect=400)          # thuế lệch nhiều
    receipt(ok_items, partner=st["ncc2"], expect=400)                                       # khác người bán
    receipt(ok_items, no="  ", expect=400)
    dupv = mh("2026-03-15", [("A", 1, 1, 10)], partner=st["ncc"], later=False, inv="0000555")
    sql(f"update vouchers set invoice_series = '1C26TBB' where id = {dupv}")
    receipt(ok_items, expect=400)                                                           # trùng ký hiệu + số HĐ đã ghi ở hoá đơn mua khác
    r = receipt([(m1, 10, 1_050_000, 105_001), (m1, 5, 200_000, 10_000), (m2, 10, 600_000, 60_000)], no="0000556")
    nh = r["voucher_id"]
    check(gl(nh) == "1331/331:10000 1331/331:60000 1331/331:105001", f"chứng từ NH: Nợ 1331 / Có 331 từng thuế suất ({gl(nh)})")
    check(sql(f"select voucher_type||'|'||status||'|'||posting_date from vouchers where id = {nh}") == "NH|posted|2026-04-05", "NH ghi sổ ngày nhận")
    check(sql(f"select string_agg(invoice_no||'/'||invoice_date, ',') from vouchers where id in ({m1},{m2})") == "0000556/2026-04-02,0000556/2026-04-02",
          "số / ngày hoá đơn chép về hoá đơn mua")
    v4 = sorted(vat_in("2026-04-01", "2026-04-30"))
    check(v4 == [("NH", "0000556", 200_000, 10_000), ("NH", "0000556", 600_000, 60_000), ("NH", "0000556", 1_050_000, 105_001)],
          f"bảng kê mua vào tháng 4: theo hoá đơn nhận ({v4})")
    check(vat_in("2026-03-01", "2026-03-31") == [("MH", None, 100_000, 0), ("MH", "0000555", 1, 0)], "tháng 3 không có hàng chờ / đã nhận")
    check(not call("GET", "/tax/vat-reconcile?from=2026-04-01&to=2026-04-30")["issues"], "đối chiếu GTGT tháng 4 không lệch")
    check(call("GET", "/tax/vat-return?from=2026-04-01&to=2026-04-30")["values"]["25"] == 175_001, "01/GTGT tháng 4: thuế đầu vào 175.001")
    check(bal("331") == -(1_250_000 + 600_000 + 100_000 + 1 + 175_001), f"331 = tiền hàng + thuế ({bal('331')})")
    check(call("GET", "/invoice-receipts/pending") == [], "hết hoá đơn chờ")
    # Tuổi nợ / đối trừ: thuế của lần nhận cộng vào hoá đơn mua gốc, không thành khoản phải trả riêng (118).
    ag = call("GET", f"/reports/debt-aging?account=331&date=2026-12-31&partnerId={st['ncc']}&detail=true")
    docs = {d["doc_no"]: d["amount"] for d in ag["docs"]}
    mh1, mh2 = (sql(f"select voucher_no from vouchers where id = {x}") for x in (m1, m2))
    check(not any(k.startswith("NH") for k in docs) and docs[mh1] == 1_250_000 + 115_001 and docs[mh2] == 600_000 + 60_000,
          f"tuổi nợ 331: MH1 1.365.001, MH2 660.000, không có dòng NH ({docs})")
    ws = call("GET", f"/debt-settlements/workspace?account=331&partnerId={st['ncc']}")
    check(not any(i["doc_no"].startswith("NH") for i in ws["invoices"]) and any(i["doc_no"] == mh1 and i["amount"] == 1_365_001 for i in ws["invoices"]),
          "đối trừ: hoá đơn MH1 gồm cả thuế nhận sau")
    L = call("GET", "/invoice-receipts?from=2026-01-01&to=2026-12-31")
    check(len(L) == 1 and L[0]["purchases"] and L[0]["vat_amount"] == 175_001 and L[0]["net_amount"] == 1_850_000, "danh sách đã nhận")

    # 4) Hoá đơn mua đã nhận: không sửa / bỏ ghi sổ / xoá.
    e = mh("2026-03-10", [("A", 7, 100_000, 10)], vid=m2, expect=400)
    check("đã nhận hoá đơn" in json.dumps(e, ensure_ascii=False) if e else True, "sửa MH đã nhận → chặn")
    call("POST", f"/trade-vouchers/{m2}/unpost", None, expect=(400, 404, 405))
    call("DELETE", f"/trade-vouchers/{m2}", expect=400)
    call("DELETE", f"/vouchers/{nh}", expect=(400, 403))                                   # NH chỉ xoá qua lần nhận

    # 5) Xoá lần nhận → chờ lại; nhận lại hàng không chịu thuế (không có chứng từ thuế).
    call("DELETE", f"/invoice-receipts/{r['id']}")
    check(sql(f"select count(*) from vouchers where id = {nh}") == "0" and len(call("GET", "/invoice-receipts/pending")) == 2, "xoá lần nhận: xoá NH, 2 hoá đơn chờ lại")
    check(sql(f"select coalesce(string_agg(invoice_no, ','), '-') from vouchers where id in ({m1},{m2})") == "-", "số hoá đơn đã gỡ khỏi hoá đơn mua")
    check(vat_in("2026-04-01", "2026-04-30") == [], "bảng kê tháng 4 trống")
    r2 = receipt([(m2, None, 600_000, 0)], no="0000777")
    check(r2["voucher_id"] is None and sql(f"select invoice_no from vouchers where id = {m2}") == "0000777", "không chịu thuế: không chứng từ thuế, ghi số hoá đơn")
    receipt([(m2, None, 600_000, 1)], no="0000778", expect=400)

    # 6) Việc cần làm + thư đề nghị nhà cung cấp gửi hoá đơn (MH1 chờ từ 02/03 — quá 30 ngày).
    todo = {t["key"]: t for t in call("GET", "/todo")["items"]}
    check("invoice-pending" in todo and todo["invoice-pending"]["count"] == 1 and todo["invoice-pending"]["amount"] == 1_250_000
          and todo["invoice-pending"]["route"] == "purchase/invoice-receipts", f"việc cần làm: 1 lần nhận hàng chưa có hoá đơn quá 30 ngày ({todo.get('invoice-pending')})")
    rq = call("GET", f"/invoice-receipts/request?partnerId={st['ncc']}")
    check(rq["count"] == 1 and rq["total"] == 1_250_000 and "MH26030001" in rq["html"] and "đề nghị xuất hoá đơn" in rq["subject"],
          f"thư đề nghị: 1 hoá đơn mua, 1.250.000 (gồm chi phí của người bán) ({rq['subject']})")
    call("POST", "/invoice-receipts/request", {"partner_id": st["ncc2"], "to": "b@test.local"}, expect=400)   # NCC2 không có hàng chờ
    call("POST", "/invoice-receipts/request", {"partner_id": st["ncc"], "to": "khong-hop-le"}, expect=400)
    pv = call("POST", "/mail-templates/invoice-request/preview", {"partner_id": st["ncc"], "subject": "HĐ {{ten_ncc}}", "body": "{{bang_hang}} {{cho_lau_nhat}}", "account": None})
    check(pv["subject"] == "HĐ Cong ty cung cap A" and pv["invoices"] == 1, "mẫu thư đề nghị hoá đơn: xem thử theo nhà cung cấp")
    if os.environ.get("SMTP_SINK"):
        call("PUT", "/mail/settings", {"enabled": True, "host": "127.0.0.1", "port": 2525, "use_tls": False, "username": None, "password_env": None,
                                       "from_address": "erp@test.local", "from_name": "Thu ERP", "remind_overdue": False})
        r = call("POST", "/invoice-receipts/request", {"partner_id": st["ncc"], "to": "ncc1@test.local"})
        check(r["to"] == "ncc1@test.local", "gửi thư đề nghị hoá đơn qua máy nhận thư thử")
    print("XONG")
elif step == "ui":
    # Cho ui/erp-158-shot.js: MH1 còn chờ (nhận trên web), MH2 đã nhận.
    print("UI", st["cid"])
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from stock_entries where company_id = {cid}; update vouchers set invoice_receipt_id = null where company_id = {cid}; "
                  f"delete from invoice_receipts where company_id = {cid}; delete from mail_settings where company_id = {cid}; delete from mail_log where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
