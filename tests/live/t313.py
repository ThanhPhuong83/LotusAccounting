import datetime, io, json, threading, time, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: agent Dòng tiền — ngày thiếu tiền, nợ quá hạn chỉ tính khi khách hẹn trả, khoản nhà cung cấp nên trả trước, nợ vay đến hạn; bỏ qua rồi thiếu nặng hơn thì hiện lại. Ngày tính theo hôm nay.
# Chạy: python tests/live/t313.py run | clean (run ui: đợi Enter — ui/erp-319-shot.js).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state313.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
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


A = "cash-watch"
M = 1_000_000


def put(expect=200, **cfg):
    return call("PUT", f"/agents/settings/{A}", {"enabled": True, "mode": "suggest", "run_as": st["me"], "interval_minutes": 1440, "config": cfg}, expect=expect)


def run():
    call("POST", f"/agents/settings/{A}/run", {})
    for _ in range(300):
        time.sleep(0.15)
        r = call("GET", f"/agents/runs?agent={A}")
        if r and r[0]["status"] != "running" and not next(x for x in call("GET", "/agents")["agents"] if x["code"] == A)["running"]:
            return r[0]
    check(False, "agent chạy quá lâu")


def items(status="open"):
    """Khoá mục (phần sau tháng) → việc, đọc qua CSDL để lấy khoá."""
    keys = dict(x.split("|") for x in sql(f"select id || '|' || item_key from agent_items where company_id = {st['cid']} and status = '{status}'").split("\n") if x)
    return {keys[str(i["id"])]: i for i in call("GET", f"/agents/items?agent={A}&status={status}") if str(i["id"]) in keys}


def day(n):
    return (datetime.date.today() + datetime.timedelta(days=n)).isoformat()


def vch(t, date, dr, cr, amount, desc="x"):
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None, "partner_address": None, "contact_person": None,
        "description": desc, "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
        "lines": [{"debit_account": dr, "credit_account": cr, "amount": amount, "description": desc, "partner_id": None, "job_id": None, "vat_rate": None, "vat_base": None}]})["id"]


def tv(t, partner, date, due, net, inv):
    sale = t == "HD"
    return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
             "partner_address": None, "contact_person": None, "description": t, "header_account": "131" if sale else "331", "invoice_series": "C26TAA", "invoice_no": inv, "invoice_date": date,
             "due_date": due, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
             "lines": [{"item_id": st["dv"], "quantity": 1, "unit_price": net, "vat_rate": None, "account": None if sale else "6427"}]})["id"]


def partner(code, name, sale):
    return call("POST", "/partners", {"code": code, "name": name, "tax_code": None, "is_customer": sale, "is_supplier": not sale, "is_active": True})["id"]


def find(prefix, status="open"):
    return next((v for k, v in items(status).items() if k.startswith(prefix)), None)


def group(i, title):
    return next(([(float(d["amount"]), d["text"]) for d in g["docs"]] for g in i["payload"]["groups"] if g["title"].startswith(title)), None)


if step == "run":
    cid = call("POST", "/companies", {"code": "T313", "name": "Don vi thu agent dong tien", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": day(-60), "is_active": True})["id"]
    st["cid"] = cid; st["me"] = int(sql("select id from users where username = 'admin'")); save()
    H["X-Company-Id"] = str(cid)
    put(days=3, expect=400); put(min_balance=-1, expect=400); put(days=10, pay_days=20, expect=400); put(min_balance=20 * M)
    k1, k2, n1, n2 = partner("K1", "Khach tra deu", True), partner("K2", "Khach qua han", True), partner("N1", "NCC mot", False), partner("N2", "NCC hai", False)
    st["dv"] = call("POST", "/items", {"code": "DV", "name": "Dich vu", "unit": "Lan", "item_type": "service", "vat_rate": None, "is_active": True})["id"]; save()
    vch("PT", day(-50), "1111", "4111", 100 * M, "Gop von"); vch("PK", day(-50), "6427", "4111", 300 * M, "Chi phi khong bang tien (de lo, khong co thue TNDN)")
    tv("HD", k2, day(-40), day(-10), 80 * M, "B1"); tv("HD", k1, day(-1), day(5), 60 * M, "B2")
    tv("MH", n1, day(-5), day(3), 50 * M, "M1"); tv("MH", n2, day(-5), day(6), 70 * M, "M2")
    d10 = datetime.date.today() + datetime.timedelta(days=10)
    call("POST", "/cash-recurring", {"name": "Thue van phong", "direction": "out", "amount": 30 * M, "frequency": "yearly", "day_of_month": d10.day, "start_date": d10.replace(day=1).isoformat(), "end_date": None, "account": "6427", "is_active": True, "note": None})

    # 100 → ngày 3: 50 → ngày 5: 110 → ngày 6: 40 → ngày 10: 10 (muốn giữ 20)
    r = run(); s = find("short:"); p = find("pay:")
    check("thấp hơn mức muốn giữ 10.000.000" in r["message"], r["message"])
    check(s["level"] == "warn" and float(s["amount"]) == 10 * M and "Chưa tính 80.000.000 nợ quá hạn" in s["detail"], f"{s['title']} — {s['detail']}")
    check([x[0] for x in group(s, "Khoản chi phải")] == [30 * M] and sorted(x[0] for x in group(s, "Trả nhà cung cấp")) == [50 * M, 70 * M] and group(s, "Nợ quá hạn")[0][0] == 80 * M, "nêu khoản chi, khoản xin giãn, nợ cần đòi")
    check(float(p["amount"]) == 120 * M and [x[0] for x in group(p, "Nên trả")] == [50 * M] and [x[0] for x in group(p, "Chưa đủ")] == [70 * M] and p["level"] == "warn", f"trả trước khoản đến hạn sớm: {p['detail']}")
    f = call("GET", "/reports/cash-forecast?unit=week&count=4"); check(float(f["lowest"]) > 10 * M and f["first_negative"] is None, "màn dự báo (tính cả nợ quá hạn) không thấy thiếu")

    # ---- Bỏ qua: không hiện lại khi như cũ, hiện lại khi nặng hơn
    call("POST", "/agents/items/dismiss", {"ids": [s["id"]]}); run(); check(find("short:") is None, "đã bỏ qua: không hiện lại")
    x = tv("MH", n1, day(-5), day(2), 90 * M, "M3"); run(); s = find("short:")
    check(s and s["level"] == "high" and float(s["amount"]) == 100 * M and "Dự kiến thiếu 80.000.000" in s["title"], f"thiếu nặng hơn, gần hơn: hiện lại ({s and s['title']})")
    call("DELETE", f"/trade-vouchers/{x}")

    # ---- Khách hẹn trả: tính vào dự báo, đủ tiền, việc tự đóng
    call("POST", "/debt-promises", {"partner_id": k2, "date": day(2), "amount": 80 * M, "note": None})
    r = run(); p = find("pay:")
    check(find("short:") is None and find("short:", "done") and "Đủ tiền trong 30 ngày tới, thấp nhất 90.000.000" in r["message"], f"khách hẹn trả 80 tr: {r['message']}")
    check([y[0] for y in group(p, "Nên trả")] == [50 * M, 70 * M] and not group(p, "Chưa đủ") and p["level"] == "info", "tiền về trước hạn trả: đủ tiền trả cả hai")

    # ---- Nợ vay
    call("POST", "/loans", {"code": "V1", "contract_no": "HD-V1", "lender_id": n1, "account": "3411", "currency": "VND", "amount": 10 * M, "interest_rate": 0, "start_date": day(-30), "end_date": day(4), "opening_balance": 0,
        "repayment_method": "none", "term_months": None, "payment_day": None, "accrue_interest": False, "note": None, "is_active": True})
    vch("PT", day(-30), "1111", "3411", 10 * M, "Vay")
    sql(f"update voucher_lines set loan_id = (select id from loan_contracts where company_id = {cid}) where credit_account = '3411' and voucher_id in (select id from vouchers where company_id = {cid})")
    sql(f"update ledger_entries e set loan_id = l.loan_id from voucher_lines l where l.id = e.line_id and l.loan_id is not null and e.company_id = {cid}") if sql("select 1 from information_schema.columns where table_name = 'ledger_entries' and column_name = 'loan_id'") else None
    run(); l = find("loan:"); check(l and float(l["amount"]) == 10 * M and "còn 4 ngày" in l["title"] and l["route"] == "cash/loan-schedule", f"nhắc nợ vay: {l and l['title']}")
    check(find("data") and "bảng lương" in find("data")["detail"], "nhắc dữ liệu còn thiếu (chưa có bảng lương)")
    n = int(sql(f"select count(*) from vouchers where company_id = {cid}")); run(); check(int(sql(f"select count(*) from vouchers where company_id = {cid}")) == n == 7, "agent không lập chứng từ")

    print("XONG", cid)
    if len(sys.argv) > 2:
        put(min_balance=150 * M); run()
        print("CID", cid, "— Enter để kết thúc", flush=True); sys.stdin.readline()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from agent_items where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from loan_contracts where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
