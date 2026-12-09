import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state060.json")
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



def imp(kind, content, apply=True):
    return call("POST", f"/import/{kind}?apply={'true' if apply else 'false'}&replace=false", files=(f"{kind}.xlsx", content))


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def tpl(name, vtype, lines, freq="monthly", day=0, start="2026-09-01", end=None, auto_post=True, partner=None, header=None, desc="{ky}", active=True):
    return {"name": name, "voucher_type": vtype, "partner_id": partner, "contact_person": None, "description": desc, "header_account": header, "bank_account_id": None,
            "frequency": freq, "day_of_month": day, "start_date": start, "end_date": end, "auto_post": auto_post, "is_active": active, "lines": lines}


def ln(d, c, a, desc=None, partner=None):
    return {"debit_account": d, "credit_account": c, "amount": a, "description": desc, "partner_id": partner, "job_id": None}


if step == "run":
    cid = call("POST", "/companies", {"code": "T060", "name": "Don vi thu chung tu dinh ky", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp"], [["NCC01", "Cong ty cho thue VP", "x"]]))
    ncc = int(sql(f"select id from partners where company_id = {cid} and code = 'NCC01'"))

    call("POST", "/voucher-templates", tpl("Sai TK", "PK", [ln("642", "331", 1000, partner=ncc)]), expect=400)
    call("POST", "/voucher-templates", tpl("Thieu doi tuong", "PK", [ln("6427", "331", 1000)]), expect=400)
    call("POST", "/voucher-templates", tpl("Sai lap", "PK", [ln("6427", "3388", 1000)], freq="weekly"), expect=400)
    call("POST", "/voucher-templates", tpl("", "PK", [ln("6427", "3388", 1000)]), expect=400)
    a = call("POST", "/voucher-templates", tpl("Thue van phong", "PK", [ln("6427", "331", 10_000_000, "Thuê văn phòng {ky}")], partner=ncc, desc="Tiền thuê văn phòng {ky}"))["id"]
    b = call("POST", "/voucher-templates", tpl("Phi quan ly toa nha", "PC", [ln("6427", None, 5_000_000)], freq="quarterly", day=15, start="2026-01-01",
                                                auto_post=False, header="1111", desc="Phí quản lý {ky}"))["id"]
    due = call("GET", "/voucher-templates/due?until=2026-12-08")
    check([(d["template_id"], d["period"], d["date"][:10]) for d in due] ==
          [(b, "2026-Q1", "2026-01-15"), (b, "2026-Q2", "2026-04-15"), (b, "2026-Q3", "2026-07-15"), (a, "2026-09", "2026-09-30"),
           (b, "2026-Q4", "2026-10-15"), (a, "2026-10", "2026-10-31"), (a, "2026-11", "2026-11-30")], "7 kỳ đến hạn đến 08/12 (theo ngày)")
    call("POST", "/voucher-templates/skip", {"template_id": b, "period": "2026-Q1"})
    call("POST", "/voucher-templates/skip", {"template_id": b, "period": "2026-Q1"}, expect=400)
    r = call("POST", "/voucher-templates/generate", {"items": [{"template_id": a, "period": "2026-09"}, {"template_id": a, "period": "2026-10"},
                                                                 {"template_id": b, "period": "2026-Q2"}]})
    check(r["created"] == 3 and all(x["ok"] for x in r["results"]), "lập 3 chứng từ")
    v = sql(f"select string_agg(voucher_type||'|'||voucher_date||'|'||status||'|'||description, ';' order by voucher_date) from vouchers where company_id = {cid}")
    check(v == "PC|2026-04-15|draft|Phí quản lý quý 2/2026;PK|2026-09-30|posted|Tiền thuê văn phòng tháng 09/2026;PK|2026-10-31|posted|Tiền thuê văn phòng tháng 10/2026",
          "đúng ngày, diễn giải theo kỳ, PK ghi sổ / PC để nháp")
    check(sql(f"select string_agg(l.description||' '||l.partner_id, ';') from voucher_lines l join vouchers v on v.id = l.voucher_id where v.company_id = {cid} and v.voucher_type = 'PK' and v.voucher_date = '2026-10-31'")
          == f"Thuê văn phòng tháng 10/2026 {ncc}", "dòng: diễn giải theo kỳ + đối tượng")
    r2 = call("POST", "/voucher-templates/generate", {"items": [{"template_id": a, "period": "2026-09"}]})
    check(r2["created"] == 0 and "không còn chờ lập" in r2["results"][0]["message"], "lập lại kỳ đã lập → báo, không trùng")

    oct_id = sql(f"select id from vouchers where company_id = {cid} and voucher_date = '2026-10-31'")
    call("DELETE", f"/vouchers/{oct_id}")
    due = call("GET", "/voucher-templates/due?until=2026-12-08")
    check([(d["template_id"], d["period"]) for d in due] == [(b, "2026-Q3"), (b, "2026-Q4"), (a, "2026-10"), (a, "2026-11")], "xoá chứng từ tháng 10 → kỳ 10 đến hạn lại")

    sql(f"insert into fiscal_periods(company_id, year, month, is_locked) values ({cid}, 2026, 10, true)")
    r3 = call("POST", "/voucher-templates/generate", {"items": [{"template_id": a, "period": "2026-10"}, {"template_id": a, "period": "2026-11"}]})
    R3 = {x["period"]: x for x in r3["results"]}
    check(r3["created"] == 1 and not R3["2026-10"]["ok"] and "khoá sổ" in R3["2026-10"]["message"] and R3["2026-11"]["ok"], "kỳ 10 đã khoá → lỗi riêng kỳ đó, kỳ 11 vẫn lập")
    sql(f"delete from fiscal_periods where company_id = {cid}")

    L = {t["id"]: t for t in call("GET", "/voucher-templates")}
    check((L[a]["due"], L[a]["last_period"], L[a]["amount"], L[a]["next_date"][:10]) == (1, "2026-11", 10_000_000, "2026-12-31"), "danh sách: thuê VP còn 1 kỳ, gần nhất 2026-11, lần tới 31/12")
    check((L[b]["due"], L[b]["last_period"]) == (2, "2026-Q2"), "phí quản lý: còn 2 kỳ")

    sep_no = sql(f"select voucher_no from vouchers where company_id = {cid} and voucher_date = '2026-09-30'")
    c = call("POST", "/voucher-templates/from-voucher", {"voucher_no": sep_no.lower(), "name": None})["id"]
    d = call("GET", f"/voucher-templates/{c}")
    check((d["voucher_type"], d["day_of_month"], d["start_date"][:10], d["partner_id"], len(d["lines"]), d["lines"][0]["debit_account"], d["lines"][0]["amount"])
          == ("PK", 0, "2026-10-01", ncc, 1, "6427", 10_000_000), "tạo mẫu từ chứng từ: PK cuối tháng từ 01/10, chép dòng + đối tượng")
    call("POST", "/voucher-templates/from-voucher", {"voucher_no": "KHONG-CO", "name": None}, expect=400)
    call("PUT", f"/voucher-templates/{c}", {**tpl("Mau tu chung tu", "PK", [ln("6427", "331", 10_000_000, partner=ncc)], start="2026-10-01"), "is_active": False})
    check(all(x["template_id"] != c for x in call("GET", "/voucher-templates/due?until=2026-12-08")), "mẫu ngừng dùng → không đến hạn")
    call("DELETE", f"/voucher-templates/{c}")
    call("DELETE", f"/voucher-templates/{a}")
    check(sql(f"select count(*) from vouchers where company_id = {cid}") == "3", "xoá mẫu giữ chứng từ đã lập")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from voucher_templates where company_id = {cid}; delete from fiscal_periods where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from voucher_templates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
