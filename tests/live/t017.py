import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

ERP = "http://localhost:5190/api"
HRM = "http://localhost:5197/api"
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state017.json")
PSQL = r"C:\Program Files\PostgreSQL\17\bin\psql.exe"
COMPANY = "11111111-0000-0000-0000-000000000001"
PERIOD = "44444444-0000-0000-0000-000000000001"
st = json.load(open(SP)) if os.path.exists(SP) else {"key_id": None, "maps": [], "batch": False}


def save():
    json.dump(st, open(SP, "w"))


def erp_sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q], capture_output=True, text=True, encoding="utf-8").stdout.strip()


def hrm_sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55452", "-U", "postgres", "-d", "lotus_erplink_test", "-Atc", q], capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(base, headers, method, path, body=None, expect=200):
    req = urllib.request.Request(base + path, method=method, headers={**headers, "Content-Type": "application/json"},
                                 data=json.dumps(body).encode() if body is not None else None)
    try:
        with urllib.request.urlopen(req) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    txt = out.decode("utf-8", "replace")
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:260] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


EH = {"X-Company-Id": "1"}
EH["Authorization"] = "Bearer " + call(ERP, EH, "POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]

if step == "run":
    HH = {"X-Company-Oid": COMPANY}
    HH["Authorization"] = "Bearer " + call(HRM, HH, "POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["data"]["accessToken"]
    h = lambda *a, **k: call(HRM, HH, *a, **k)
    e = lambda *a, **k: call(ERP, EH, *a, **k)

    # ---- ERP: khoá API + bộ phận ↔ TK chi phí cho từng mã trung tâm chi phí
    k = e("POST", "/system/api-keys", {"name": "HRM thu 017"})
    st["key_id"] = k["id"]; save()
    for dep, acc in (("XUONG", "622"), ("VP", "6421")):
        st["maps"].append(e("POST", "/payroll/mappings", {"department": dep, "expense_account": acc, "job_id": None})["id"]); save()

    # ---- HRM: cấu hình kết nối
    link = h("GET", "/payroll/accounting/erp/link")["data"]
    check(link["hasKey"] is False and link["canConfigure"], "chưa có cấu hình, admin cấu hình được")
    h("PUT", "/payroll/accounting/erp/link", {"enabled": True, "baseUrl": "ftp://x", "apiKey": k["key"]}, 400)
    h("PUT", "/payroll/accounting/erp/link", {"enabled": True, "baseUrl": "http://localhost:5190/api/", "apiKey": k["key"]})
    link = h("GET", "/payroll/accounting/erp/link")["data"]
    check(link["hasKey"] and link["baseUrl"] == "http://localhost:5190" and k["key"] not in json.dumps(link), "lưu địa chỉ (bỏ /api thừa), khoá không trả về")
    check(k["key"] not in hrm_sql("select coalesce(apikeyenc,'') from pay_m_erplink"), "khoá lưu dạng mã hoá trong CSDL")
    r = h("POST", "/payroll/accounting/erp/link/test")
    check("hợp lệ" in r["message"], "kiểm tra kết nối: " + r["message"])

    # ---- Xem trước: kỳ chưa khoá + phiếu chưa gán TTCP → chặn; lệch thực lĩnh VP → cảnh báo
    p = h("GET", f"/payroll/accounting/erp/preview?periodOid={PERIOD}")["data"]
    print("   chặn:", p["blocks"]); print("   cảnh báo:", p["warnings"])
    check(len(p["blocks"]) == 2 and p["unassignedSlips"] == 1 and not p["canSend"], "chặn: kỳ chưa khoá, 1 phiếu chưa gán trung tâm chi phí")
    check(len(p["warnings"]) == 1 and "VP" in p["warnings"][0] and "500.000" in p["warnings"][0].replace(",", "."), "cảnh báo thực lĩnh VP lệch 500.000")
    check((p["year"], p["month"]) == (2026, 11), "ghi tháng kế toán 11/2026")
    h("POST", "/payroll/accounting/erp/send", {"periodOid": PERIOD}, 400)

    # ---- Gắn phòng Kho vào VP + khoá kỳ → gửi được
    hrm_sql("update org_m_department set costcenter = 'VP' where departmentcode = 'KT'")
    hrm_sql("create table if not exists pay_t_payrollperiodcontrol (oid uuid primary key, companyoid uuid, periodoid uuid not null, isbook boolean not null default false, islocked boolean not null default false)")
    hrm_sql(f"insert into pay_t_payrollperiodcontrol (oid, companyoid, periodoid, isbook, islocked) values ('88888888-0000-0000-0000-000000000001', '{COMPANY}', '{PERIOD}', false, true)")
    p = h("GET", f"/payroll/accounting/erp/preview?periodOid={PERIOD}")["data"]
    check(p["canSend"] and not p["blocks"], "đủ điều kiện gửi")
    lines = {l["department"]: l for l in p["lines"]}
    check(lines["XUONG"]["gross"] == 18_000_000 and lines["XUONG"]["emp_union"] == 90_000 and lines["VP"]["headcount"] == 2, "dòng gửi theo trung tâm chi phí")
    r = h("POST", "/payroll/accounting/erp/send", {"periodOid": PERIOD})
    st["batch"] = True; save()
    print("  ", r["message"], r["data"])

    # ---- ERP nhận: chứng từ LG tháng 11/2026
    vid = erp_sql("select voucher_id from payroll_batches where company_id = 1 and year = 2026 and month = 11")
    check(vid != "", "ERP có bảng lương tháng 11/2026")
    rows = erp_sql(f"select string_agg(debit_account||'/'||credit_account||'='||amount::bigint, ' ' order by debit_account, credit_account, amount) from voucher_lines where voucher_id = {vid}")
    print("   LG:", rows)
    check("622/3341=18000000" in rows and "6421/3341=21000000" in rows and "3341/3388=90000" in rows and "3341/3335=700000" in rows, "bút toán lương đúng TK theo trung tâm chi phí")
    bal = erp_sql(f"select sum(case when credit_account='3341' then amount else 0 end) - sum(case when debit_account='3341' then amount else 0 end) from voucher_lines where voucher_id = {vid}")
    expected = 39_000_000 - (2_240_000 + 425_000 + 290_000) * 1 - 90_000 - 700_000 - 300_000
    # gross 39tr; BH NLĐ: SI 3.12tr, HI 585k, UI 390k; đoàn phí 90k; thuế 700k; khấu trừ khác 300k
    expected = 39_000_000 - 3_120_000 - 585_000 - 390_000 - 90_000 - 700_000 - 300_000
    check(abs(float(bal) - expected) < 1, f"dư Có 3341 = lương gộp − khấu trừ ({bal})")
    check(erp_sql("select sum(emp_union)::bigint from payroll_batch_lines l join payroll_batches b on b.id = l.batch_id where b.company_id = 1 and b.year = 2026 and b.month = 11") == "90000", "ERP lưu đoàn phí riêng")

    # ---- Gửi lại → ERP thay chứng từ cũ; sai khoá → báo rõ
    h("POST", "/payroll/accounting/erp/send", {"periodOid": PERIOD})
    check(erp_sql("select count(*) from payroll_batches where company_id = 1 and year = 2026 and month = 11") == "1" and
          erp_sql(f"select count(*) from vouchers where id = {vid}") == "0", "gửi lại: ERP thay chứng từ lương cũ")
    hist = h("GET", f"/payroll/accounting/erp/preview?periodOid={PERIOD}")["data"]["history"]
    check(len(hist) == 2 and all(x["ok"] for x in hist), "nhật ký 2 lần gửi")
    h("PUT", "/payroll/accounting/erp/link", {"enabled": True, "baseUrl": "http://localhost:5190", "apiKey": "ssk_" + "0" * 48})
    r = h("POST", "/payroll/accounting/erp/link/test", expect=400)
    check("từ chối khoá" in r["message"], "sai khoá: " + r["message"])
    r = h("POST", "/payroll/accounting/erp/send", {"periodOid": PERIOD}, 400)
    check("khoá API" in r["message"], "gửi với khoá sai báo rõ")
    h("PUT", "/payroll/accounting/erp/link", {"enabled": True, "baseUrl": "http://localhost:59999", "apiKey": None})
    r = h("POST", "/payroll/accounting/erp/link/test", expect=400)
    check("Không kết nối được" in r["message"], "ERP không chạy: " + r["message"][:80])

elif step == "clean":
    if st.get("batch"):
        call(ERP, EH, "DELETE", "/payroll/batches/2026/11", None, (200, 404))
    for m in st["maps"]:
        call(ERP, EH, "DELETE", f"/payroll/mappings/{m}", None, (200, 404))
    if st.get("key_id"):
        erp_sql(f"delete from api_keys where id = {st['key_id']}")
    print(erp_sql("select sum(debit)||'/'||count(*) from ledger_entries where company_id = 1"),
          erp_sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          erp_sql("select (select count(*) from api_keys)||' '||(select count(*) from payroll_mappings)||' '||(select count(*) from payroll_batches)"))
    os.remove(SP)
