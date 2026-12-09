import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live ERP-CLOSE-CHECK: kiểm tra trước khi khoá sổ — chứng từ nháp, giá xuất kho cần tính lại (trigger 069: lưu / xoá / tồn đầu kỳ),
# tồn kho lệch sổ cái, chi tiết công nợ lệch sổ cái, nghiệp vụ cuối kỳ chưa làm / đã cũ, tháng trước chưa khoá, nhật ký khoá sổ.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state087.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, files=None):
    headers = dict(H)
    data = None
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
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    txt = out.decode("utf-8", "replace")
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    if txt and txt[0] in "[{":
        return json.loads(txt)
    return out if code < 400 else None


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
    return call("POST", f"/import/{kind}?apply=true&replace=false", files=(f"{kind}.xlsx", content))


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]
NO = [0]


def tv(t, date, header, partner, lines, post=True):
    NO[0] += 1
    return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_date": date, "posting_date": date, "partner_id": partner, "header_account": header,
                                            "currency": "VND", "exchange_rate": 1, "post": post, "description": "x",
                                            "invoice_series": "C26TCC", "invoice_no": str(NO[0]), "invoice_date": date,
                                            "lines": [{"item_id": i, "warehouse_id": None, "quantity": q, "unit_price": p, "vat_rate": 10} for i, q, p in lines]})["id"]


def pk(date, lines, post=True):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
                                      "partner_address": None, "contact_person": None, "description": "x", "currency": "VND", "exchange_rate": 1,
                                      "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": post,
                                      "lines": [{"debit_account": d, "credit_account": c, "amount": a, "description": "x", "partner_id": p, "job_id": None}
                                                for d, c, a, p in lines]})["id"]


def cc(m=3):
    r = call("GET", f"/periods/2026/{m}/close-check")
    return r, {i["key"]: i for i in r["items"]}


def dirty():
    return sql(f"select coalesce(dirty_from::text, '-') from cost_recalc_state where company_id = {st['cid']}")


def recalc(frm="2026-03-01", to="2026-03-31"):
    return call("POST", "/inventory/recalc-cost", {"from": frm, "to": to})


if step == "run":
    cid = call("POST", "/companies", {"code": "T087", "name": "Don vi thu kiem tra truoc khoa so", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp"], [["KH01", "Khach le", "x", ""], ["NCC01", "Nha cung cap", "", "x"]]))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], [["HANG", "Hang binh quan", "Cái", "Hàng hoá", 10]]))
    kh = int(sql(f"select id from partners where company_id = {cid} and code = 'KH01'"))
    ncc = int(sql(f"select id from partners where company_id = {cid} and code = 'NCC01'"))
    it = int(sql(f"select id from items where company_id = {cid}"))
    check(dirty() == "", "đơn vị mới chưa có nhập / xuất kho → chưa có trạng thái giá xuất")

    # 1) Mua 05/03, bán 10/03 → trigger đánh dấu cần tính lại từ 05/03.
    tv("MH", "2026-03-05", "331", ncc, [(it, 10, 100000)])
    tv("HD", "2026-03-10", "131", kh, [(it, 4, 150000)])
    check(dirty() == "2026-03-05", f"lưu chứng từ kho → cần tính lại từ 05/03 ({dirty()})")
    r, k = cc()
    check(k["cost-recalc"]["severity"] == "high" and "05/03/2026" in k["cost-recalc"]["detail"] and k["cost-recalc"]["route"] == "inventory/recalc-cost",
          f"giá xuất chưa tính: mức cao ({k['cost-recalc']['detail']})")
    check(k["drafts"]["severity"] == "ok" and k["negative-stock"]["severity"] == "ok", "không nháp, không tồn âm")
    check(k["stock-gl"]["severity"] == "ok" and "1 TK" in k["stock-gl"]["detail"], f"tồn kho khớp 1561 ({k['stock-gl']['detail']})")
    check(k["job-closing"]["severity"] == "warn" and k["job-vat-offset"]["severity"] == "warn", "kết chuyển, khấu trừ thuế chưa làm: cảnh báo")
    check(r["high"] == 1 and r["items"][0]["key"] == "cost-recalc", f"mục mức cao xếp đầu (high={r['high']})")

    # 2) Tính giá tháng 3 → tháng 3 xong, tháng sau vẫn phải tính (tồn đầu tháng 4 đã đổi).
    recalc()
    check(dirty() == "2026-04-01", f"sau khi tính tháng 3 → còn từ 01/04 ({dirty()})")
    check(cc()[1]["cost-recalc"]["severity"] == "ok", "tháng 3: giá xuất đã tính")
    r4, k4 = cc(4)
    check(k4["cost-recalc"]["severity"] == "ok" and "Không có xuất kho" in k4["cost-recalc"]["title"], "tháng 4 không xuất kho → không cần tính")
    check(k4["previous-open"]["severity"] == "info" and "03/2026" in k4["previous-open"]["title"], "tháng 4: nhắc tháng 3 chưa khoá")

    # 3) Mua lùi ngày 08/03 → cần tính lại từ 08/03; tính lại; xoá phiếu đó (xoá dây chuyền dòng kho) → lại cần tính.
    mh2 = tv("MH", "2026-03-08", "331", ncc, [(it, 5, 130000)])
    check(dirty() == "2026-03-08", f"mua lùi ngày → từ 08/03 ({dirty()})")
    recalc()
    check(dirty() == "2026-04-01", "tính lại xong")
    call("DELETE", f"/trade-vouchers/{mh2}")
    check(dirty() == "2026-03-08", f"xoá phiếu kho → cần tính lại ({dirty()})")
    recalc()
    # Tồn đầu kỳ đổi → mọi tháng từ ngày bắt đầu.
    wh = int(sql(f"select id from warehouses where company_id = {cid} limit 1"))
    call("POST", "/item-openings", {"item_id": it, "warehouse_id": wh, "quantity": 2, "value": 200000})
    check(dirty() == "2026-01-01", f"nhập tồn đầu kỳ → từ ngày bắt đầu ({dirty()})")
    k = cc()[1]
    check(k["cost-recalc"]["severity"] == "high" and "từ tháng 01/2026" in k["cost-recalc"]["detail"], "tồn đầu kỳ: báo từ tháng 01")
    check(k["stock-gl"]["severity"] == "high" and "TK 1561" in k["stock-gl"]["detail"], f"tồn đầu kỳ chưa có số dư 1561 → lệch sổ cái ({k['stock-gl']['detail'][:120]})")
    sql(f"insert into opening_balances(company_id, account, debit, credit) values ({cid}, '1561', 200000, 0), ({cid}, '4111', 0, 200000)")
    recalc("2026-01-01", "2026-03-31")
    check(dirty() == "2026-04-01", "tính lại từ tháng 1 đến tháng 3")

    # 4) Chứng từ nháp + hạch toán thẳng 1561 + số dư 131 không gắn khách hàng.
    draft = pk("2026-03-20", [("6428", "1111", 500000, None)], post=False)
    st["draft"] = draft; save()
    direct = pk("2026-03-21", [("1561", "3388", 1000000, None)])
    sql(f"insert into opening_balances(company_id, account, debit) values ({cid}, '131', 2000000)")
    r, k = cc()
    check(k["drafts"]["severity"] == "high" and k["drafts"]["count"] == 1 and k["drafts"]["route"] == "gl/post-batch", "chứng từ nháp: mức cao")
    check(k["stock-gl"]["severity"] == "high" and "lệch 1.000.000" in k["stock-gl"]["detail"].replace("-", ""), f"PK nợ 1561 → tồn kho lệch sổ cái ({k['stock-gl']['detail'][:140]})")
    check(k["partner-gl"]["severity"] == "high" and "TK 131: 2.000.000" in k["partner-gl"]["detail"], f"131 không gắn đối tượng ({k['partner-gl']['detail'][:120]})")

    # 5) Khoá khi còn vấn đề → nhật ký ghi lại các mục chưa đạt; mở khoá.
    call("PUT", "/periods/2026/3", {"locked": True})
    log = sql(f"select detail from audit_log where company_id = {cid} and action = 'lock' order by id desc limit 1")
    check(log.startswith("Khoá khi còn:") and "drafts(high)" in log and "stock-gl(high)" in log and "partner-gl(high)" in log, f"nhật ký khoá sổ ({log})")
    check(cc()[0]["locked"] is True, "kiểm tra vẫn chạy khi tháng đã khoá")
    call("PUT", "/periods/2026/3", {"locked": False})

    # 6) Sửa hết: xoá nháp + PK, xoá dư 131 lẻ; chạy khấu trừ thuế + kết chuyển → không còn mục mức cao / cảnh báo.
    call("DELETE", f"/vouchers/{draft}")
    call("DELETE", f"/vouchers/{direct}")
    sql(f"delete from opening_balances where company_id = {cid} and account = '131'")
    call("POST", "/period-end/run", {"job": "vat-offset", "year": 2026, "month": 3})
    call("POST", "/period-end/run", {"job": "closing", "year": 2026, "month": 3})
    r, k = cc()
    check(r["high"] == 0 and r["warn"] == 0, f"tháng 3 sạch (high={r['high']} warn={r['warn']}: {[i['key'] for i in r['items'] if i['severity'] != 'ok']})")
    check(k["period-jobs"]["severity"] == "ok" and "KC" in k["period-jobs"]["detail"], f"bút toán cuối kỳ đủ ({k['period-jobs']['detail']})")

    # 7) Bán thêm sau khi kết chuyển → kết chuyển đã cũ (mức cao) + giá xuất cần tính lại.
    tv("HD", "2026-03-25", "131", kh, [(it, 1, 160000)])
    r, k = cc()
    check(k["job-closing"]["severity"] == "high" and "KC" in k["job-closing"]["detail"], f"kết chuyển đã cũ ({k['job-closing']['detail']})")
    check(k["cost-recalc"]["severity"] == "high" and "25/03/2026" in k["cost-recalc"]["detail"], "bán thêm → giá xuất cần tính lại từ 25/03")
    recalc()
    call("POST", "/period-end/undo", {"job": "closing", "year": 2026, "month": 3})
    call("POST", "/period-end/run", {"job": "vat-offset", "year": 2026, "month": 3})
    call("POST", "/period-end/run", {"job": "closing", "year": 2026, "month": 3})
    r, k = cc()
    check(r["high"] == 0 and r["warn"] == 0, f"chạy lại → sạch ({[i['key'] for i in r['items'] if i['severity'] != 'ok']})")

    # 8) Khoá sổ khi đạt → nhật ký "đạt"; tháng 4 hết nhắc tháng 3.
    call("PUT", "/periods/2026/3", {"locked": True})
    log = sql(f"select detail from audit_log where company_id = {cid} and action = 'lock' order by id desc limit 1")
    check(log == "Kiểm tra trước khoá sổ: đạt", f"nhật ký khoá sổ khi đạt ({log})")
    check("previous-open" not in cc(4)[1], "tháng 4: không còn nhắc tháng 3")
    call("PUT", "/periods/2026/3", {"locked": False})
    call("GET", "/periods/2026/13/close-check", expect=400)
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from fiscal_periods where company_id = {cid}; delete from period_jobs where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"),
          sql("select count(*) from exchange_rates"), sql("select count(*) from cost_recalc_state where company_id not in (select id from companies)"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
