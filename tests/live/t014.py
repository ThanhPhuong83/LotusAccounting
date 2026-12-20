import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")
# Cần: máy nhận thư `python tests/live/smtp_sink.py tests/live/smtp 2525` (tạo thư mục trước) và API chạy với biến ERP_TEST_SMTP_PW=<bất kỳ>.

B = "http://localhost:5190/api"
H = {"Content-Type": "application/json", "X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state014.json")
OUT = os.path.dirname(os.path.abspath(__file__))
PSQL = r"C:\Program Files\PostgreSQL\17\bin\psql.exe"


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


st = json.load(open(SP)) if os.path.exists(SP) else {"vouchers": [], "jobs": [], "opps": [], "maps": [], "payroll": None, "mail": False, "email": "unset", "costing": False, "trade": [], "smtp": 0}


def save():
    json.dump(st, open(SP, "w"))


def call(method, path, body=None, expect=200, raw=False):
    req = urllib.request.Request(B + path, method=method, headers=H,
                                 data=json.dumps(body).encode() if body is not None else None)
    try:
        with urllib.request.urlopen(req) as r:
            code, data = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, data = e.code, e.read()
    txt = data.decode("utf-8", "replace") if not raw or code >= 400 else ""
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save()
        sys.exit(1)
    if raw:
        return data
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save()
        sys.exit(1)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def line(dr, cr, amt, job=None, partner=None):
    return {"debit_account": dr, "credit_account": cr, "amount": amt, "description": "Thu 014", "partner_id": partner, "job_id": job,
            "vat_rate": None, "vat_base": None}


def pk(date, lines):
    r = call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                   "partner_name": None, "partner_address": None, "contact_person": None, "description": "Thu 014",
                                   "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None,
                                   "attachments_count": 0, "post": True, "lines": lines})
    st["vouchers"].append(r["id"]); save()
    return r["id"]


def job_bal(acc_like, month_end):
    return sql(f"select coalesce(job_id,0)||':'||sum(debit-credit) from ledger_entries where company_id=1 and account like '{acc_like}' "
               f"and posting_date <= '{month_end}' group by job_id having sum(debit-credit)<>0 order by 1")



SMTP = os.path.join(OUT, "smtp")


def mails():
    return sorted(os.listdir(SMTP))


if step == "run":
    # ---- Thư điện tử
    st["email"] = sql("select coalesce(email, '<null>') from users where id = 1"); save()
    sql("update users set email = 'admin@test.local' where id = 1")
    call("PUT", "/mail/settings", {"enabled": True, "host": None, "port": 2525, "use_tls": False, "username": None, "password_env": None,
                                   "from_address": "erp@test.local", "from_name": "Thu ERP", "remind_overdue": True}, 400)
    call("PUT", "/mail/settings", {"enabled": True, "host": "127.0.0.1", "port": 2525, "use_tls": False, "username": None, "password_env": None,
                                   "from_address": "erp@test.local", "from_name": "Thu ERP", "remind_overdue": True})
    st["mail"] = True; save()
    n0 = len(mails())
    call("POST", "/mail/test", {"to": "nguoi.nhan@test.local"})
    check(len(mails()) == n0 + 1, "thư thử tới máy SMTP giả lập")
    body = open(os.path.join(SMTP, mails()[-1]), "rb").read().decode("utf-8", "replace")
    check("nguoi.nhan@test.local" in body, "đúng người nhận")
    call("PUT", "/mail/settings", {"enabled": True, "host": "127.0.0.1", "port": 2525, "use_tls": False, "username": "erp", "password_env": "ERP_TEST_SMTP_PW",
                                   "from_address": "erp@test.local", "from_name": "Thu ERP", "remind_overdue": True})
    check(call("GET", "/mail/settings")["password_found"] is True, "máy chủ thấy biến mật khẩu")
    call("PUT", "/mail/settings", {"enabled": True, "host": "127.0.0.1", "port": 2525, "use_tls": False, "username": "erp", "password_env": "KHONG_CO_BIEN",
                                   "from_address": "erp@test.local", "from_name": "Thu ERP", "remind_overdue": True})
    call("POST", "/mail/test", {"to": "a@test.local"}, 400)
    call("PUT", "/mail/settings", {"enabled": True, "host": "127.0.0.1", "port": 2525, "use_tls": False, "username": None, "password_env": None,
                                   "from_address": "erp@test.local", "from_name": "Thu ERP", "remind_overdue": True})
    log = call("GET", "/mail/log")
    check(log and log[0]["status"] == "sent", "nhật ký gửi thư")

    # ---- CRM: người phụ trách, nhắc việc
    owners = call("GET", "/crm/owners")
    check(any(o["id"] == 1 for o in owners), "danh sách người phụ trách")
    opp = {"code": None, "name": "Co hoi thu 014", "partner_id": 1, "contact_name": None, "company_name": None, "phone": None, "email": None,
           "source": None, "stage": "new", "expected_value": 1000000, "probability": None, "expected_close": None, "owner_id": 99999, "note": None}
    call("POST", "/crm/opportunities", opp, 400)
    oid = call("POST", "/crm/opportunities", {**opp, "owner_id": 1})["id"]
    st["opps"].append(oid); save()
    lst = call("GET", "/crm/opportunities?ownerId=1")
    check(any(o["id"] == oid for o in lst), "lọc theo người phụ trách")
    aid = call("POST", "/crm/activities", {"opportunity_id": oid, "partner_id": 1, "kind": "call", "subject": "Goi lai bao gia", "due_at": "2026-01-02T03:00:00Z",
                                           "done": False, "note": None})["id"]
    check(sql(f"select user_id from crm_activities where id = {aid}") == "1", "việc giao cho người phụ trách cơ hội")
    n0 = len(mails())
    r = call("POST", "/crm/reminders/run")
    check(r["sent"] >= 1 and len(mails()) >= n0 + 1, f"gửi thư nhắc việc ({r['sent']})")
    mail = open(os.path.join(SMTP, mails()[-1]), "rb").read().decode("utf-8", "replace")
    check("admin@test.local" in mail, "thư tới email người thực hiện")
    check(call("POST", "/crm/reminders/run")["sent"] == 0, "không nhắc lại việc đã nhắc")
    call("PUT", f"/crm/activities/{aid}", {"opportunity_id": oid, "partner_id": 1, "kind": "call", "subject": "Goi lai bao gia", "due_at": "2026-01-03T03:00:00Z",
                                            "done": False, "note": None})
    check(call("POST", "/crm/reminders/run")["sent"] == 1, "đổi hạn thì nhắc lại")
    check(sql(f"select user_id from crm_activities where id = {aid}") == "1", "sửa việc giữ người thực hiện")

    # ---- Lương: TK khấu trừ khác theo bộ phận
    call("POST", "/payroll/mappings", {"department": "T014 Xuong", "expense_account": "622", "job_id": None, "deduct_account": "5111", "deduct_partner_id": None}, 400)
    mid = call("POST", "/payroll/mappings", {"department": "T014 Xuong", "expense_account": "622", "job_id": None, "deduct_account": "141", "deduct_partner_id": 1})["id"]
    st["maps"].append(mid); save()
    mid2 = call("POST", "/payroll/mappings", {"department": "T014 VP", "expense_account": "6421", "job_id": None, "deduct_account": "", "deduct_partner_id": 1})["id"]
    st["maps"].append(mid2); save()
    check(sql(f"select coalesce(deduct_account,'-')||'/'||coalesce(deduct_partner_id::text,'-') from payroll_mappings where id = {mid2}") == "-/-", "TK trống → mặc định, bỏ đối tượng")
    line = lambda dep, g, o: {"department": dep, "headcount": 2, "gross": g, "emp_si": 0, "emp_hi": 0, "emp_ui": 0, "pit": 0, "other_deduct": o,
                              "co_si": 0, "co_hi": 0, "co_ui": 0, "co_union": 0, "net": None}
    r = call("POST", "/payroll/batches", {"year": 2026, "month": 6, "lines": [line("T014 Xuong", 10_000_000, 500_000), line("T014 VP", 5_000_000, 200_000)]})
    st["payroll"] = [2026, 6]; save()
    vid = sql("select voucher_id from payroll_batches where company_id = 1 and year = 2026 and month = 6")
    rows = sql(f"select string_agg(debit_account||'/'||credit_account||'='||amount::int||coalesce(':'||partner_id,''), ' ' order by line_no) from voucher_lines where voucher_id = {vid}")
    print("LG:", rows)
    check("3341/141=500000:1" in rows and "3341/3388=200000" in rows, "khấu trừ khác vào 141 (đối tượng) và 3388")

    # ---- Dự án: lãi lỗ không cộng hai lần chi phí sản xuất
    j = call("POST", "/jobs", {"code": "T014DA", "name": "Du an thu 014", "is_active": True})["id"]
    st["jobs"].append(j); save()
    pk("2026-07-10", [line_pk := {"debit_account": "621", "credit_account": "3341", "amount": 600000, "description": "NVL", "partner_id": None, "job_id": j, "vat_rate": None, "vat_base": None}])
    body_c = {"year": 2026, "month": 7, "wip_closing": 0, "products": [], "mode": "job", "alloc_method": "coefficient", "wip_method": "manual", "shared_basis": "direct",
              "pools": [{"job_id": j, "wip_closing": 0, "wip_quantity": 0, "products": [{"item_id": 3, "warehouse_id": 1, "quantity": 2, "coefficient": 1, "norm_cost": None}]}]}
    # tháng 7 có thể có chi phí chung khác — dùng xem trước để biết giá thành của dự án
    pv = call("POST", "/costing/preview", body_c)
    z = pv["pools"][0]["total"]
    call("POST", "/costing/run", body_c)
    st["costing"] = [2026, 7]; save()
    hd = call("POST", "/trade-vouchers", {"voucher_type": "HD", "voucher_no": None, "voucher_date": "2026-07-20", "posting_date": "2026-07-20", "partner_id": 1,
        "partner_name": None, "partner_address": None, "contact_person": None, "description": "Thu 014", "header_account": "131", "invoice_series": None,
        "invoice_no": None, "invoice_date": "2026-07-20", "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND",
        "exchange_rate": 1, "cost_method": "value", "costs": None,
        "lines": [{"item_id": 3, "warehouse_id": 1, "to_warehouse_id": None, "description": None, "quantity": 2, "unit_price": 2_000_000, "discount_rate": None,
                   "discount_amount": None, "vat_rate": 10, "account": None, "job_id": j, "order_line_id": None, "source_line_id": None, "source_opening_id": None}]})
    st["trade"].append(hd["id"]); save()
    s = next(x for x in call("GET", "/projects/summary?from=2026-07-01&to=2026-07-31") if x["id"] == j)
    print({k: s[k] for k in ("revenue", "cost", "production", "profit", "wip")})
    cogs = float(sql(f"select sum(debit) from ledger_entries where voucher_id = {hd['id']} and account like '632%'"))
    check(s["revenue"] == 4_000_000 and abs(s["cost"] - cogs) < 1 and s["production"] == 600_000, "doanh thu, giá vốn, chi phí sản xuất tách riêng")
    check(abs(s["profit"] - (4_000_000 - cogs)) < 1, f"lãi lỗ = doanh thu − giá vốn (không cộng 62x): {s['profit']}")

elif step == "clean":
    for v in reversed(st["trade"]):
        call("POST", f"/trade-vouchers/{v}/unpost", {}, (200, 404))
        call("DELETE", f"/trade-vouchers/{v}", None, (200, 404))
    st["trade"] = []; save()
    if st.get("costing"):
        call("DELETE", f"/costing?year={st['costing'][0]}&month={st['costing'][1]}", None, (200, 404)); st["costing"] = False; save()
    if st.get("payroll"):
        call("DELETE", f"/payroll/batches/{st['payroll'][0]}/{st['payroll'][1]}", None, (200, 404)); st["payroll"] = None; save()
    for m in st["maps"]:
        call("DELETE", f"/payroll/mappings/{m}", None, (200, 404))
    st["maps"] = []; save()
    for o in st["opps"]:
        call("DELETE", f"/crm/opportunities/{o}", None, (200, 404))
    st["opps"] = []; save()
    for v in reversed(st["vouchers"]):
        call("POST", f"/vouchers/{v}/unpost", None, (200, 400, 404))
        call("DELETE", f"/vouchers/{v}", None, (200, 404))
    st["vouchers"] = []; save()
    for j in st["jobs"]:
        call("DELETE", f"/jobs/{j}", None, (200, 204, 404))
    st["jobs"] = []; save()
    if st.get("mail"):
        sql("delete from mail_log where company_id = 1; delete from mail_settings where company_id = 1")
    if st.get("email") != "unset":
        sql("update users set email = " + ("null" if st["email"] == "<null>" else "'" + st["email"].replace("'", "''") + "'") + " where id = 1")
    print(sql("select sum(debit)||'/'||sum(credit)||' '||count(*) from ledger_entries where company_id=1"))
    print(sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"))
    print(sql("select (select count(*) from jobs)||' '||(select count(*) from crm_opportunities)||' '||(select count(*) from payroll_mappings)||' '||(select count(*) from payroll_batches)||' '||(select count(*) from mail_settings)||' '||coalesce((select email from users where id=1),'null')"))
    os.remove(SP)
