import datetime, io, json, threading, time, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: agent Thuế (255) — nhắc lập tờ khai, soát trước khi nộp, lập / cập nhật nháp từ việc chờ; tờ khai đã nộp mà sổ sách đổi: khai bổ sung hay khai kỳ phát hiện; tiền thuế quá hạn, chưa ghi kỳ; TNDN tạm tính.
# Ngày tính theo tháng trước của hôm nay. Chạy: python tests/live/t312.py run | clean (run ui: đợi Enter — ui/erp-318-shot.js).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state312.json")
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


A = "tax-review"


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


def m(k, d=15):
    """Ngày d của tháng thứ k trước tháng này."""
    t = datetime.date.today().replace(day=1)
    for _ in range(k):
        t = (t - datetime.timedelta(days=1)).replace(day=1)
    return t.replace(day=d).isoformat()


def vch(t, date, dr, cr, amount, partner=None, desc="x", post=True):
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None, "partner_address": None, "contact_person": None,
        "description": desc, "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": post,
        "lines": [{"debit_account": dr, "credit_account": cr, "amount": amount, "description": desc, "partner_id": partner, "job_id": None, "vat_rate": None, "vat_base": None}]})["id"]


def tv(t, date, net, inv, post=True, desc=None, acc=None):
    sale = t == "HD"
    return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": st["kh" if sale else "ncc"], "partner_name": None,
             "partner_address": None, "contact_person": None, "description": desc or t, "header_account": acc or ("131" if sale else "331"), "invoice_series": "C26TAA" if inv else None, "invoice_no": inv, "invoice_date": date,
             "due_date": None, "order_id": None, "attachments_count": 0, "post": post, "currency": "VND", "exchange_rate": 1,
             "lines": [{"item_id": st["dv"], "quantity": 1, "unit_price": net, "vat_rate": 10, "account": None if sale else "6427"}]})["id"]


def ym(k):
    return int(m(k)[:4]), int(m(k)[5:7])


def key(k, what, form="vat"):
    y, p = ym(k)
    return f"{form}:{y}M{p:02d}:{what}"


def filed(k):
    y, p = ym(k)
    i = call("POST", "/tax-filings", {"form": "01/GTGT", "period_kind": "M", "year": y, "period": p})["id"]
    call("POST", f"/tax-filings/{i}/file", {"filed_at": m(k - 1, 2), "transaction_no": None, "note": None})
    return i


def approve(i, expect=200):
    return call("POST", f"/agents/items/{i['id']}/approve", {"input": None}, expect=expect)


if step == "run":
    cid = call("POST", "/companies", {"code": "T312", "name": "Don vi thu agent thue", "tax_code": "0101112312", "address": "1 Duong Thu", "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": m(5, 1), "is_active": True})["id"]
    st["cid"] = cid; st["me"] = int(sql("select id from users where username = 'admin'")); save()
    H["X-Company-Id"] = str(cid)
    call("PUT", "/system/settings", {"vat_period": "M"}, expect=(200, 204))
    put(warn_days=1, expect=400); put(look_back_months=70, expect=400); put()
    r = run(); check("Chưa có chứng từ" in r["message"], "chưa có sổ sách: không soát")
    st["kh"] = call("POST", "/partners", {"code": "K1", "name": "Khach", "tax_code": None, "is_customer": True, "is_supplier": False, "is_active": True})["id"]
    st["ncc"] = call("POST", "/partners", {"code": "N1", "name": "NCC", "tax_code": "0101000001", "is_customer": False, "is_supplier": True, "is_active": True})["id"]
    st["dv"] = call("POST", "/items", {"code": "DV", "name": "Dich vu", "unit": "Lan", "item_type": "service", "vat_rate": 10, "is_active": True})["id"]; save()
    vch("PT", m(3, 1), "1111", "4111", 500000000, desc="Gop von")
    tv("HD", m(3), 100000000, "B1"); tv("MH", m(3), 50000000, "M1")        # phải nộp 5 tr
    tv("HD", m(2), 100000000, "B2")                                         # phải nộp 10 tr
    tv("HD", m(1), 200000000, "B3")                                         # phải nộp 20 tr
    r = run(); xs = items()
    check(key(1, "file") in xs and key(2, "file") not in xs and key(3, "file") not in xs, "chưa lưu tờ khai nào: chỉ nhắc kỳ vừa kết thúc")

    # ---- Đã nộp hai kỳ đầu, kỳ vừa kết thúc chưa lập
    f3 = filed(3); f2 = filed(2)
    r = run(); xs = items(); f = xs[key(1, "file")]
    check(f["kind"] == "taxfile" and float(f["amount"]) == 20000000 and "20.000.000" in f["detail"] and "hạn" in f["detail"].lower(), f"nhắc lập tờ khai: {f['title']} — {f['detail']}")
    check(not any(k.endswith(":amend") for k in xs), "tờ khai đã nộp khớp sổ: không báo")

    # ---- Soát trước khi nộp
    dr = tv("HD", m(1), 30000000, "B4", post=False); nn = tv("HD", m(1), 10000000, None)
    odd = vch("PK", m(1), "1331", "331", 900000, st["ncc"], "Thue ghi tay khong hoa don")
    big = tv("MH", m(1), 20000000, "M9", acc="1111")
    run(); xs = items()
    check(xs[key(1, "drafts")]["payload"]["docs"][0]["voucher_id"] == dr and xs[key(1, "drafts")]["level"] == "high", "hoá đơn bán còn nháp")
    check([d["voucher_id"] for d in xs[key(1, "no-number")]["payload"]["docs"]] == [nn], "hoá đơn bán chưa có số")
    check(big in [d["voucher_id"] for d in xs[key(1, "cash")]["payload"]["docs"]], f"hoá đơn mua trả tiền mặt ({xs[key(1, 'cash')]['title']})")
    check(any(k in xs for k in (key(1, "ledger"), key(1, "warnings"))), f"thuế ghi tay: có báo ({[k for k in xs if k.startswith('vat')]})")
    call("PUT", "/tax/vat-uses", {"side": "in", "use": "ineligible", "rows": [{"voucher_id": big, "invoice_no": "M9"}]}); call("DELETE", f"/trade-vouchers/{dr}"); run()
    check(key(1, "cash") not in items(), "đã đánh dấu không được khấu trừ: hết nhắc")
    check(key(1, "drafts") not in items() and key(1, "drafts") in items("done"), "xử lý xong: việc tự đóng")

    # ---- Lập nháp, cập nhật nháp từ việc chờ
    n = int(sql(f"select count(*) from vouchers where company_id = {cid}"))
    msg = approve(items()[key(1, "file")])["result"]
    check("Đã lập tờ khai" in msg and sql(f"select status || version from tax_filings where company_id = {cid} order by id desc limit 1") == "draft0", msg)
    run(); check(items()[key(1, "file")]["kind"] == "taxdraft", "đã lập nháp: nhắc nộp")
    approve(items()[key(1, "file")], expect=400)
    tv("HD", m(1), 40000000, "B5"); run()
    x = items()[key(1, "file")]; check(x["kind"] == "taxrefresh" and "đã đổi" in x["title"], "số liệu đổi sau khi lập nháp")
    approve(x); run(); check(items()[key(1, "file")]["kind"] == "taxdraft", "cập nhật nháp từ việc chờ")

    # ---- Tờ khai đã nộp mà sổ sách đổi
    late = tv("HD", m(3), 80000000, "B6", desc="Hoa don bo sot"); tv("MH", m(2), 20000000, "M6", desc="Hoa don dau vao bo sot"); run(); xs = items()
    a3, a2 = xs[key(3, "amend")], xs[key(2, "amend")]
    check(a3["kind"] == "taxamend" and a3["level"] == "high" and float(a3["amount"]) == 8000000 and [d["voucher_id"] for d in a3["payload"]["docs"]] == [late] and "chậm nộp tạm tính" in a3["detail"],
          f"bỏ sót hoá đơn bán: khai bổ sung — {a3['detail']}")
    check(a2["kind"] == "taxcheck" and float(a2["amount"]) == -2000000 and "kỳ phát hiện" in a2["detail"], f"bỏ sót hoá đơn mua: khai kỳ phát hiện — {a2['detail']}")
    approve(a2, expect=400)
    call("POST", "/agents/items/dismiss", {"ids": [a3["id"]]}); run(); check(key(3, "amend") not in items(), "đã bỏ qua: không hiện lại")
    tv("HD", m(3), 10000000, "B7"); run(); a3 = items()[key(3, "amend")]; check(float(a3["amount"]) == 9000000, "lệch nhiều hơn: hiện lại")
    check("bổ sung lần 1" in approve(a3)["result"], "lập tờ khai bổ sung từ việc chờ")
    run(); xs = items(); check(key(3, "amend") not in xs and xs[key(3, "file")]["kind"] == "taxdraft" and xs[key(3, "file")]["level"] == "high" and "Nộp thêm 9.000.000" in xs[key(3, "file")]["detail"], "tờ khai bổ sung chưa nộp: nhắc nộp sớm")

    # ---- (LD09) Đang cập nhật nháp thì người khác đánh dấu nộp: không ghi đè số đã nộp
    y1, p1 = ym(1); d1 = int(sql(f"select id from tax_filings where company_id = {cid} and status = 'draft' and year = {y1} and period = {p1}"))
    tv("HD", m(1), 5000000, "B77"); run(); x = items()[key(1, "file")]; check(x["kind"] == "taxrefresh", "nháp lệch số")
    was = sql(f"select values::text || values_at from tax_filings where id = {d1}")
    for who in ("man", "agent"):
        other = subprocess.Popen([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc",
                                  f"begin; update tax_filings set status = 'filed', filed_at = current_date where id = {d1}; select pg_sleep(3); commit"])
        time.sleep(1)
        call("POST", f"/tax-filings/{d1}/refresh", {}, expect=409) if who == "man" else call("POST", f"/agents/items/{x['id']}/approve", {"input": None}, expect=409)
        other.wait(); check(sql(f"select values::text || values_at from tax_filings where id = {d1}") == was, f"số liệu tờ khai đã nộp giữ nguyên ({who})")
        sql(f"update tax_filings set status = 'draft', filed_at = null where id = {d1}")
    approve(x)

    # ---- Tiền thuế
    o = xs["overdue:vat"]; print("    ", o["title"], "|", o["detail"], "|", [d["text"] for d in o["payload"]["docs"]], [xs[k]["title"] for k in xs if k.startswith("pay:vat:")])
    # tháng thứ ba trước: 19 tr thuế đầu ra (chưa khấu trừ 5 tr đầu vào); tháng thứ hai trước: 10 tr
    check(o["level"] == "high" and "chậm nộp" in o["detail"] and len(o["payload"]["docs"]) >= (2 if datetime.date.today().day > 24 else 1) and any("chưa trừ thuế đầu vào" in d["text"] for d in o["payload"]["docs"]), "thuế GTGT quá hạn: gom một việc, nêu từng kỳ")
    vch("PC", datetime.date.today().isoformat(), "33311", "1111", 5000000, desc="Nop thue GTGT"); run(); xs = items()
    check(float(xs["unassigned:vat"]["amount"]) == 5000000 and xs["unassigned:vat"]["route"] == "tax/payments", "tiền thuế đã nộp chưa ghi kỳ")
    c = [k for k in xs if k.startswith("cit:")]
    check(len(c) == 1 and float(xs[c[0]]["amount"]) > 0, f"thuế TNDN tạm tính chưa ghi nhận ({xs[c[0]]['title'] if c else ''})")
    check(int(sql(f"select count(*) from vouchers where company_id = {cid}")) == n + 6, "agent không lập chứng từ nào")
    check(sql(f"select count(*) from tax_filings where company_id = {cid} and status = 'filed'") == "2", "agent không đánh dấu nộp")
    todo = json.dumps(call("GET", "/todo"), ensure_ascii=False); check("gent" in todo, "Việc cần làm có việc của agent")

    print("XONG", cid)
    if len(sys.argv) > 2:
        tv("HD", m(1), 15000000, "B8"); run()
        print("CID", cid, "— Enter để kết thúc", flush=True); sys.stdin.readline()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from tax_filings where company_id = {cid}; delete from agent_items where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
