import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state063.json")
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


def tpl(name, vtype, lines, freq="monthly", day=0, start="2026-09-01", end=None, auto_post=True, partner=None, header=None, desc="{ky}", active=True, auto=True):
    return {"name": name, "voucher_type": vtype, "partner_id": partner, "contact_person": None, "description": desc, "header_account": header, "bank_account_id": None,
            "frequency": freq, "day_of_month": day, "start_date": start, "end_date": end, "auto_post": auto_post, "is_active": active, "lines": lines,
            "auto_generate": auto}


def ln(d, c, a, desc=None, partner=None):
    return {"debit_account": d, "credit_account": c, "amount": a, "description": desc, "partner_id": partner, "job_id": None}


def vlist(cid, tid):
    return sql(f"""select string_agg(v.voucher_date||'|'||v.status||'|'||r.auto, ';' order by v.voucher_date) from voucher_template_runs r
                  join vouchers v on v.id = r.voucher_id where r.template_id = {tid}""")


def tget(tid):
    return {t["id"]: t for t in call("GET", "/voucher-templates")}[tid]


ADMIN = H["Authorization"]
import datetime as _dt
D = _dt.date.today().day   # mẫu B lập ngày D hằng tháng = hôm nay (kịch bản viết ngày 09/12; chạy trong tháng 12/2026, ngày 2–28)
TODAY, YDAY = f"2026-12-{D:02d}", f"2026-12-{D - 1:02d}"
NOV_D, NOV_DM1 = f"2026-11-{D:02d}", f"2026-11-{D - 1:02d}"

if step == "run":
    cid = call("POST", "/companies", {"code": "T063", "name": "Don vi thu tu lap dinh ky", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp"], [["NCC01", "Cong ty cho thue VP", "x"]]))
    ncc = int(sql(f"select id from partners where company_id = {cid} and code = 'NCC01'"))
    rid = call("POST", "/roles", {"code": "T063R", "name": "Ke toan vien thu (khong ghi so)", "permissions": ["voucher.view", "voucher.edit", "cat.view"]})["id"]
    st["rid"] = rid; save()
    uid = call("POST", "/users", {"must_change_password": False, "username": "t063acc", "full_name": "Ke toan T063", "email": None, "password": "T063@pass1", "role_id": rid,
                                  "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    st["uid"] = uid; save()
    admin_id = int(sql("select id from users where username = 'admin'"))

    # 1. Bật tự lập khi tạo mẫu: kỳ trước hôm nay vẫn lập tay; mốc = hôm qua.
    r = call("POST", "/voucher-templates", tpl("Thue van phong", "PK", [ln("6427", "331", 10_000_000, "Thuê VP {ky}")], partner=ncc, desc="Tiền thuê văn phòng {ky}"))
    a = r["id"]
    check(r["auto"] == [], "mẫu A (cuối tháng): chưa đến ngày 31/12 → không tự lập gì")
    check(sql(f"select auto_generate||'|'||auto_after||'|'||updated_by from voucher_templates where id = {a}") == f"true|{YDAY}|{admin_id}", "mốc tự lập = hôm qua, người lưu = admin")
    due = call("GET", "/voucher-templates/due")
    check([d["period"] for d in due if d["template_id"] == a] == ["2026-09", "2026-10", "2026-11"], "kỳ 9–11 (trước khi bật) vẫn ở danh sách lập tay")

    r = call("POST", "/voucher-templates", tpl("Phi dich vu", "PK", [ln("6427", "3388", 2_000_000)], day=D, start="2026-10-01", desc="Phí dịch vụ {ky}"))
    b = r["id"]
    check(len(r["auto"]) == 1 and r["auto"][0]["ok"] and r["auto"][0]["period"] == "2026-12" and r["auto"][0]["period_label"] == "tháng 12/2026"
          and r["auto"][0]["message"] == "Đã lập và ghi sổ.", f"mẫu B (ngày {D}): lưu xong tự lập luôn kỳ hôm nay {D:02d}/12, ghi sổ")
    check(vlist(cid, b) == f"{TODAY}|posted|true", f"kỳ 12 của B: chứng từ {D:02d}/12, đã ghi sổ, đánh dấu tự lập")
    check(sql(f"select auto_after from voucher_templates where id = {b}") == TODAY, f"mốc B dời tới {D:02d}/12")
    check(sql(f"select description from vouchers where id = (select voucher_id from voucher_template_runs where template_id = {b})") == "Phí dịch vụ tháng 12/2026", "diễn giải theo kỳ")

    # 2. Giả lập thời gian trôi: mốc A lùi về 31/08 → lượt chạy lập bù 9, 10, 11 theo thứ tự ngày.
    sql(f"update voucher_templates set auto_after = '2026-08-31' where id = {a}")
    r = call("POST", "/voucher-templates/auto-run")
    check(r["created"] == 3 and [x["period"] for x in r["results"]] == ["2026-09", "2026-10", "2026-11"], "lượt chạy: lập 3 kỳ của A theo thứ tự")
    check(vlist(cid, a) == "2026-09-30|posted|true;2026-10-31|posted|true;2026-11-30|posted|true", "A: 3 chứng từ cuối tháng, ghi sổ, tự lập")
    check(sql(f"select auto_after from voucher_templates where id = {a}") == "2026-11-30", "mốc A = 30/11")
    check(sql(f"select count(*) from audit_log where company_id = {cid} and action = 'auto-generate' and user_id is null") == "4", "nhật ký: 4 lần tự lập (người dùng trống = chương trình)")
    check(call("POST", "/voucher-templates/auto-run")["created"] == 0, "chạy lại: không lập trùng")
    check(sql(f"select sum(debit) from ledger_entries where company_id = {cid}") == "32000000.00", "sổ cái: 3 × 10tr + 2tr")

    # 3. Xoá chứng từ đã tự lập: kỳ đến hạn lại để lập tay, nhưng chương trình không lập lại.
    oct_a = sql(f"select voucher_id from voucher_template_runs where template_id = {a} and period = '2026-10'")
    call("DELETE", f"/vouchers/{oct_a}")
    check([d["period"] for d in call("GET", "/voucher-templates/due") if d["template_id"] == a] == ["2026-10"], "xoá chứng từ kỳ 10 → kỳ 10 đến hạn lại (lập tay)")
    check(call("POST", "/voucher-templates/auto-run")["created"] == 0, "chương trình không tự lập lại kỳ đã xoá")

    # 4. Kỳ đã khoá sổ: ghi lỗi lên mẫu, dừng các kỳ sau của mẫu đó, giữ mốc; lỗi không ghi lại mỗi lượt.
    sql(f"update voucher_templates set auto_after = '2026-09-30' where id = {b}")
    sql(f"insert into fiscal_periods(company_id, year, month, is_locked) values ({cid}, 2026, 10, true)")
    r = call("POST", "/voucher-templates/auto-run")
    check(r["created"] == 0 and len(r["results"]) == 1 and not r["results"][0]["ok"] and r["results"][0]["period"] == "2026-10", "B kỳ 10 khoá sổ → lỗi, kỳ 11 không thử")
    tb = tget(b)
    check(tb["auto_error"] is not None and tb["auto_error"].startswith("Kỳ tháng 10/2026:") and "khoá sổ" in tb["auto_error"], f"lỗi ghi lên mẫu: {tb['auto_error']}")
    check(sql(f"select auto_after from voucher_templates where id = {b}") == "2026-09-30", "mốc B giữ nguyên")
    todo = {x["key"]: x for x in call("GET", "/todo")["items"]}
    check("recurring-auto" in todo and todo["recurring-auto"]["severity"] == "high" and "Phi dich vu" in todo["recurring-auto"]["detail"], "Việc cần làm: báo mẫu không tự lập được (mức cao)")
    at1 = sql(f"select auto_error_at from voucher_templates where id = {b}")
    call("POST", "/voucher-templates/auto-run")
    check(sql(f"select auto_error_at from voucher_templates where id = {b}") == at1, "lỗi giống lần trước: không ghi lại")
    call("POST", "/voucher-templates/skip", {"template_id": b, "period": "2026-10"})
    r = call("POST", "/voucher-templates/auto-run")
    check(r["created"] == 1 and r["results"][0]["period"] == "2026-11", "bỏ qua kỳ 10 → lượt sau lập kỳ 11")
    check(tget(b)["auto_error"] is None and "recurring-auto" not in {x["key"] for x in call("GET", "/todo")["items"]}, "hết lỗi: xoá báo lỗi trên mẫu và Việc cần làm")
    check(sql(f"select auto_after from voucher_templates where id = {b}") == TODAY, f"mốc B đuổi kịp kỳ 12 đã lập từ trước ({D:02d}/12)")
    sql(f"delete from fiscal_periods where company_id = {cid}")

    # 5. Người lưu mẫu không có quyền ghi sổ → chứng từ tự lập để nháp, đứng tên người đó.
    H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "t063acc", "password": "T063@pass1"})["token"]
    d = call("GET", f"/voucher-templates/{a}")
    check(d["auto_generate"] is True and d["auto_after"][:10] == "2026-11-30", "chi tiết mẫu: có cờ tự lập + mốc")
    r = call("PUT", f"/voucher-templates/{a}", {**tpl("Thue van phong", "PK", [ln("6427", "331", 10_000_000, "Thuê VP {ky}", partner=ncc)], partner=ncc, desc="Tiền thuê văn phòng {ky}")})
    check(r["auto"] == [] and sql(f"select auto_after||'|'||updated_by from voucher_templates where id = {a}") == f"2026-11-30|{uid}", "lưu lại khi đang bật: giữ mốc, người lưu = kế toán")
    sql(f"update voucher_templates set auto_after = '2026-09-30' where id = {a}")
    r = call("POST", "/voucher-templates/auto-run")
    check(r["created"] == 1 and "không có quyền ghi sổ" in r["results"][0]["message"], "kế toán không có quyền ghi sổ: tự lập để nháp")
    check(sql(f"select status||'|'||created_by from vouchers where id = (select voucher_id from voucher_template_runs where template_id = {a} and period = '2026-10')") == f"draft|{uid}",
          "chứng từ nháp đứng tên người lưu mẫu")
    H["Authorization"] = ADMIN

    # 6. Người lưu mẫu bị khoá tài khoản → báo lỗi, không lập; admin lưu lại mẫu → tự lập ngay.
    call("DELETE", f"/vouchers/{sql(f'select voucher_id from voucher_template_runs where template_id = {a} and period = chr(50)||chr(48)||chr(50)||chr(54)||chr(45)||chr(49)||chr(48)')}")
    sql(f"update users set is_active = false where id = {uid}")
    sql(f"update voucher_templates set auto_after = '2026-09-30' where id = {a}")
    r = call("POST", "/voucher-templates/auto-run")
    ta = tget(a)
    check(r["created"] == 0 and ta["auto_error"] is not None and "đã bị khoá" in ta["auto_error"], f"người lưu bị khoá → lỗi: {ta['auto_error']}")
    r = call("PUT", f"/voucher-templates/{a}", {**tpl("Thue van phong", "PK", [ln("6427", "331", 10_000_000, "Thuê VP {ky}", partner=ncc)], partner=ncc, desc="Tiền thuê văn phòng {ky}")})
    check(len(r["auto"]) == 1 and r["auto"][0]["ok"] and r["auto"][0]["period"] == "2026-10", "admin lưu lại mẫu → tự lập ngay kỳ 10")
    check(tget(a)["auto_error"] is None and sql(f"select updated_by||'|'||auto_after from voucher_templates where id = {a}") == f"{admin_id}|2026-11-30", "hết lỗi, người lưu = admin, mốc đuổi kịp 30/11")

    # 6b. Bấm lập tay một kỳ đã qua mốc trước lượt chạy, rồi xoá chứng từ đó → không bị tự lập lại.
    sql(f"update voucher_templates set auto_after = '{NOV_DM1}' where id = {b}")
    nov_b = sql(f"select voucher_id from voucher_template_runs where template_id = {b} and period = '2026-11'")
    call("DELETE", f"/vouchers/{nov_b}")
    r = call("POST", "/voucher-templates/generate", {"items": [{"template_id": b, "period": "2026-11"}]})
    check(r["created"] == 1, "lập tay kỳ 11 của B (sau mốc 08/11)")
    call("POST", "/voucher-templates/auto-run")
    check(sql(f"select auto_after from voucher_templates where id = {b}") == TODAY, "lượt chạy: mốc đuổi kịp kỳ đã lập gần nhất")
    call("DELETE", f"/vouchers/{sql(f'select voucher_id from voucher_template_runs where template_id = {b} and run_date = date {chr(39)}{NOV_D}{chr(39)}')}")
    check(call("POST", "/voucher-templates/auto-run")["created"] == 0, "xoá chứng từ kỳ 11 lập tay → không bị tự lập lại")

    # 7. Tắt tự lập / ngừng dùng → không xử lý; bật lại → mốc = hôm qua (không lập bù).
    call("PUT", f"/voucher-templates/{a}", {**tpl("Thue van phong", "PK", [ln("6427", "331", 10_000_000, partner=ncc)], partner=ncc, auto=False)})
    check(sql(f"select auto_generate||'|'||coalesce(auto_after::text, '-') from voucher_templates where id = {a}") == "false|-", "tắt tự lập: bỏ mốc")
    check(tget(a)["auto_generate"] is False, "danh sách: cờ tự lập tắt")
    call("PUT", f"/voucher-templates/{a}", {**tpl("Thue van phong", "PK", [ln("6427", "331", 10_000_000, partner=ncc)], partner=ncc)})
    check(sql(f"select auto_after from voucher_templates where id = {a}") == YDAY, "bật lại: mốc = hôm qua")
    call("PUT", f"/voucher-templates/{b}", {**tpl("Phi dich vu", "PK", [ln("6427", "3388", 2_000_000)], day=D, start="2026-10-01", active=False)})
    sql(f"update voucher_templates set auto_after = '2026-01-01' where id = {b}")
    check(call("POST", "/voucher-templates/auto-run")["created"] == 0, "mẫu ngừng dùng: không tự lập")
    sql(f"update users set is_active = true where id = {uid}")
    H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "t063acc", "password": "T063@pass1"})["token"]
    call("POST", "/voucher-templates/auto-run")
    H["Authorization"] = ADMIN
    print("vouchers:", sql(f"select string_agg(voucher_date||' '||status, ', ' order by voucher_date) from vouchers where company_id = {cid}"))

elif step == "prep-worker":
    cid = st["cid"]
    a = int(sql(f"select id from voucher_templates where company_id = {cid} and name = 'Thue van phong'"))
    print(sql(f"delete from vouchers where id in (select voucher_id from voucher_template_runs where template_id = {a} and period in ('2026-09', '2026-11'))"))
    print(sql(f"update voucher_templates set auto_after = '2026-08-31' where id = {a}"))
    print(sql(f"select string_agg(period, ',' order by period) from voucher_template_runs where template_id = {a}"))

elif step == "check-worker":
    cid = st["cid"]
    a = int(sql(f"select id from voucher_templates where company_id = {cid} and name = 'Thue van phong'"))
    check(vlist(cid, a) == "2026-09-30|posted|true;2026-10-31|posted|true;2026-11-30|posted|true", "chương trình nền tự lập lại kỳ 9, 11")
    check(sql(f"select auto_after from voucher_templates where id = {a}") == "2026-11-30", "mốc A = 30/11")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from voucher_templates where company_id = {cid}; delete from fiscal_periods where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    if st.get("uid"):
        print(sql(f"delete from user_companies where user_id = {st['uid']}; delete from audit_log where user_id = {st['uid']}; delete from users where id = {st['uid']}"))
    if st.get("rid"):
        print(sql(f"delete from roles where id = {st['rid']}"))
    print(sql("delete from audit_log where entity in ('user', 'role') and detail in ('t063acc', 'T063R')"))
    print(sql("select count(*) from companies"), sql("select count(*) from users"), sql("select count(*) from roles"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select count(*) from voucher_templates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
