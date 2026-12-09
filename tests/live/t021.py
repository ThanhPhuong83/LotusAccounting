import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

ERP = "http://localhost:5190/api"
HRM = "http://localhost:5197/api"
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state021.json")
PSQL = r"C:\Program Files\PostgreSQL\17\bin\psql.exe"
COMPANY = "11111111-0000-0000-0000-000000000001"
PERIOD = "44444444-0000-0000-0000-000000000001"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def erp_sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-At", "-f", "-"], input=q, capture_output=True, text=True, encoding="utf-8").stdout.strip()


def hrm_sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55452", "-U", "postgres", "-d", "lotus_erplink_test", "-At", "-f", "-"], input=q, capture_output=True, text=True, encoding="utf-8").stdout.strip()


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


EH = {"X-Company-Id": "1"}
EH["Authorization"] = "Bearer " + call(ERP, EH, "POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]
E1 = "33333333-0000-0000-0000-000000000001"
EMPS = [f"33333333-0000-0000-0000-00000000000{i}" for i in range(1, 5)]
SESS = ["55555555-0000-0000-0000-000000000001", "55555555-0000-0000-0000-000000000002"]
VEND = ["66666666-0000-0000-0000-000000000001", "66666666-0000-0000-0000-000000000002"]
WORK = "66666666-0000-0000-0000-0000000000a1"
ROUTE = ["77777777-0000-0000-0000-000000000001", "77777777-0000-0000-0000-000000000002"]

if step == "run":
    HH = {"X-Company-Oid": COMPANY}
    HH["Authorization"] = "Bearer " + call(HRM, HH, "POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["data"]["accessToken"]
    h = lambda *a, **k: call(HRM, HH, *a, **k)
    # Tạo bảng của 3 phân hệ (EnsureSchema) rồi nạp dữ liệu tháng 11/2026
    h("GET", "/canteen/sessions"); h("GET", "/outsourcing/vendors"); h("GET", "/facilities/setup")
    seed = f"""
    insert into can_m_mealsession (oid, companyoid, code, name, price, supplier) values
      ('{SESS[0]}', '{COMPANY}', 'TRUA', 'Bữa trưa', 25000, 'Bếp ăn An Bình'),
      ('{SESS[1]}', '{COMPANY}', 'TOI', 'Bữa tối', 30000, 'Suất ăn Minh Châu');
    insert into can_t_mealorder (oid, companyoid, mealdate, sessionoid, employeeoid, source, status, createddate)
      select gen_random_uuid(), '{COMPANY}', d::date, '{SESS[0]}', e::uuid, 'Auto', 'Registered', now()
      from generate_series(date '2026-11-02', date '2026-11-04', interval '1 day') d, unnest(array{EMPS}) e;
    insert into can_t_mealorder (oid, companyoid, mealdate, sessionoid, employeeoid, source, status, createddate)
      values (gen_random_uuid(), '{COMPANY}', date '2026-11-02', '{SESS[1]}', '{E1}', 'Self', 'Registered', now());
    insert into can_t_meallock (oid, companyoid, mealdate, sessionoid, lockedcount, lockeddate) values (gen_random_uuid(), '{COMPANY}', date '2026-11-02', '{SESS[0]}', 4, now());
    insert into can_t_mealserve (oid, companyoid, mealdate, sessionoid, employeeoid, registered, serveddate)
      values (gen_random_uuid(), '{COMPANY}', date '2026-11-03', '{SESS[0]}', gen_random_uuid(), false, now());
    insert into can_t_supplierinvoice (oid, companyoid, month, supplier, invoicedqty, invoicedamount, createddate)
      values (gen_random_uuid(), '{COMPANY}', date '2026-11-01', 'Suất ăn Minh Châu', 50, 1500000, now());
    insert into osl_m_vendor (oid, companyoid, code, name, taxcode) values
      ('{VEND[0]}', '{COMPANY}', 'SV', 'Công ty CP Nhân lực Sao Việt', '0109998887'), ('{VEND[1]}', '{COMPANY}', 'HN', 'Cung ứng LĐ Hải Nam', null);
    insert into osl_t_monthlock (oid, companyoid, vendoroid, month, hours, othours, amount, lockeddate)
      values (gen_random_uuid(), '{COMPANY}', '{VEND[0]}', date '2026-11-01', 400, 20, 12000000, now());
    insert into osl_m_worker (oid, companyoid, vendoroid, code, fullname, idno) values ('{WORK}', '{COMPANY}', '{VEND[1]}', 'HN01', 'Người thử', '001099000001');
    insert into osl_t_attendance (oid, companyoid, workeroid, workdate, hours, othours, source, modifieddate)
      values (gen_random_uuid(), '{COMPANY}', '{WORK}', date '2026-11-05', 8, 0, 'Manual', now());
    insert into trp_m_route (oid, companyoid, code, name, capacity, operator, monthlycost) values
      ('{ROUTE[0]}', '{COMPANY}', 'T1', 'Tuyến Bắc', 30, 'Nhà xe Phương Nam', 18000000), ('{ROUTE[1]}', '{COMPANY}', 'T2', 'Tuyến Nam', 30, null, 9000000);
    insert into fac_t_request (oid, companyoid, kind, employeeoid, routeoid, fromdate, status, requesteddate)
      values (gen_random_uuid(), '{COMPANY}', 'Bus', '{E1}', '{ROUTE[0]}', date '2026-10-01', 'Approved', now());
    insert into fac_t_invoice (oid, companyoid, routeoid, month, amount, createddate) values (gen_random_uuid(), '{COMPANY}', '{ROUTE[1]}', date '2026-11-01', 5000000, now());
    """
    out = subprocess.run([PSQL, "-h", "localhost", "-p", "55452", "-U", "postgres", "-d", "lotus_erplink_test", "-v", "ON_ERROR_STOP=1", "-1", "-f", "-"],
                         input=seed, capture_output=True, text=True, encoding="utf-8")
    st["seeded"] = True; save()
    check(out.returncode == 0, "nạp dữ liệu HRM " + out.stderr[:300])

    # ---- ERP: đơn vị thử + khoá API + NCC + khai báo TK (chưa khai xe đưa đón)
    cid = call(ERP, EH, "POST", "/companies", {"code": "T021", "name": "Don vi thu chi phi HRM", "tax_code": None, "address": None, "phone": None, "email": None,
                                                "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    EH["X-Company-Id"] = str(cid)
    e = lambda *a, **k: call(ERP, EH, *a, **k)
    key = e("POST", "/system/api-keys", {"name": "HRM thu 021"})["key"]
    def partner(code, name, tax):
        return e("POST", "/partners", {"code": code, "name": name, "tax_code": tax, "is_customer": False, "is_supplier": True, "is_employee": False, "is_active": True})["id"]
    p_def = partner("NCC-DEF", "NCC khác (nhà ăn)", None)
    partner("NCC-SV", "Sao Việt (tên khác)", "0109 998 887")
    p_xe = partner("NCC-PN", "Nhà xe Phương Nam", None)
    e("POST", "/hr-costs/mappings", {"category": "canteen", "expense_account": "6278", "payable_account": "331", "partner_id": p_def})
    e("POST", "/hr-costs/mappings", {"category": "outsourcing", "expense_account": "6271", "payable_account": "331"})
    e("POST", "/hr-costs/mappings", {"category": "canteen", "expense_account": "6421", "payable_account": "331"}, expect=409)
    e("POST", "/hr-costs/mappings", {"category": "hotel", "expense_account": "6421", "payable_account": "331"}, expect=400)
    e("POST", "/hr-costs/mappings", {"category": "transport", "expense_account": "6278", "payable_account": "1111"}, expect=400)

    # ---- HRM: kết nối + xem trước
    h("PUT", "/payroll/accounting/erp/link", {"enabled": True, "baseUrl": "http://localhost:5190", "apiKey": key})
    pv = h("GET", "/payroll/accounting/erp/other-costs?month=2026-11")["data"]
    cats = {c["category"]: c for c in pv["categories"]}
    for c in pv["categories"]:
        print("  ", c["category"], c["total"], [(l["supplier"], l["quantity"], l["amount"]) for l in c["lines"]], "| chặn:", c["blocks"], "| nhắc:", c["warnings"])
    check(cats["canteen"]["total"] == 4*25000*3 + 25000 + 1500000 and cats["canteen"]["canSend"], "nhà ăn: 13 suất An Bình + hoá đơn Minh Châu")
    check(not cats["outsourcing"]["canSend"] and "Hải Nam" in " ".join(cats["outsourcing"]["blocks"]), "thuê ngoài: chặn đơn vị chưa chốt công")
    check(not cats["transport"]["canSend"] and "T2" in " ".join(cats["transport"]["blocks"]), "xe: chặn tuyến chưa ghi nhà xe")
    h("GET", "/payroll/accounting/erp/other-costs?month=2026-12", expect=200)
    h("GET", "/payroll/accounting/erp/other-costs?month=2026-13", expect=400)

    # ---- Gửi nhà ăn
    r = h("POST", "/payroll/accounting/erp/other-costs/send", {"month": "2026-11", "category": "canteen"})
    print("  ", r["message"])
    v = erp_sql(f"select v.voucher_no||'|'||v.voucher_date||'|'||v.status from vouchers v where company_id={cid} and voucher_type='NS'")
    print("   NS:", v)
    lines = erp_sql(f"select string_agg(debit_account||'/'||credit_account||' '||amount_vnd::bigint||' '||coalesce(p.code,'-'), ', ' order by l.line_no) from voucher_lines l join vouchers v on v.id=l.voucher_id left join partners p on p.id=l.partner_id where v.company_id={cid} and v.voucher_type='NS'")
    print("   bút toán:", lines)
    check(v.endswith("2026-11-30|posted") and "6278/331 325000 NCC-DEF" in lines and "6278/331 1500000 NCC-DEF" in lines, "chứng từ NS 30/11, NCC chưa khớp → NCC mặc định")
    # Gửi lại = thay
    h("POST", "/payroll/accounting/erp/other-costs/send", {"month": "2026-11", "category": "canteen"})
    check(erp_sql(f"select count(*) from vouchers where company_id={cid} and voucher_type='NS'") == "1", "gửi lại thay chứng từ cũ")

    # ---- Thuê ngoài: chốt nốt Hải Nam rồi gửi → NCC khớp theo MST
    hrm_sql(f"insert into osl_t_monthlock (oid, companyoid, vendoroid, month, hours, othours, amount, lockeddate) values (gen_random_uuid(), '{COMPANY}', '{VEND[1]}', date '2026-11-01', 8, 0, 240000, now())")
    r = h("POST", "/payroll/accounting/erp/other-costs/send", {"month": "2026-11", "category": "outsourcing"}, expect=400)
    print("  ", r and r.get("message"))
    log = hrm_sql("select ok||'|'||httpstatus||'|'||left(message,120) from pay_t_erpcostsend where category='outsourcing' order by sentat desc limit 1")
    print("   nhật ký:", log)
    check(log.startswith("false|400") and "Hải Nam" in log, "ERP từ chối NCC Hải Nam chưa có (331 theo dõi đối tượng), có ghi nhật ký")
    partner("NCC-HN", "Cung ứng LĐ Hải Nam", None)
    h("POST", "/payroll/accounting/erp/other-costs/send", {"month": "2026-11", "category": "outsourcing"})
    lines = erp_sql(f"select string_agg(debit_account||'/'||credit_account||' '||amount_vnd::bigint||' '||coalesce(p.code,'-'), ', ' order by l.line_no) from voucher_lines l join vouchers v on v.id=l.voucher_id left join partners p on p.id=l.partner_id where v.company_id={cid} and v.voucher_type='NS' and v.description like 'Lao động%'")
    print("   bút toán:", lines)
    check("6271/331 12000000 NCC-SV" in lines and "6271/331 240000 NCC-HN" in lines, "khớp NCC theo mã số thuế và tên")

    # ---- Xe: ghi nhà xe tuyến T2 → ERP chưa khai TK → lỗi rõ; khai rồi gửi
    hrm_sql(f"update trp_m_route set operator = 'Nhà xe Phương Nam' where oid = '{ROUTE[1]}'")
    h("POST", "/payroll/accounting/erp/other-costs/send", {"month": "2026-11", "category": "transport"}, expect=400)
    check("Chưa khai báo TK" in hrm_sql("select message from pay_t_erpcostsend where category='transport' order by sentat desc limit 1"), "ERP báo chưa khai TK xe")
    e("POST", "/hr-costs/mappings", {"category": "transport", "expense_account": "6278", "payable_account": "331"})
    h("POST", "/payroll/accounting/erp/other-costs/send", {"month": "2026-11", "category": "transport"})
    b = e("GET", "/hr-costs/batches?year=2026")
    print("   ERP bảng:", [(x["category"], x["voucher_no"], x["total"], x["lines"]) for x in b])
    check(len(b) == 3 and sum(x["total"] for x in b) == 1825000 + 12240000 + 23000000, "3 bảng chi phí, tổng đúng")
    tl = e("GET", f"/hr-costs/batches/{[x for x in b if x['category'] == 'transport'][0]['id']}")
    check(len(tl) == 2 and sum(x["amount"] for x in tl) == 23000000 and all(x["partner_code"] == "NCC-PN" for x in tl), "xe: 2 tuyến cùng nhà xe → 2 dòng NCC-PN")
    # Sửa / xoá chứng từ NS ở màn chứng từ bị chặn; xoá qua màn chi phí
    vid = b[0]["voucher_id"]
    e("DELETE", f"/vouchers/{vid}", expect=400)
    e("DELETE", f"/hr-costs/batches/{b[0]['id']}")
    check(erp_sql(f"select count(*) from vouchers where company_id={cid} and voucher_type='NS'") == "2", "xoá bảng xoá luôn chứng từ")
    pv = h("GET", "/payroll/accounting/erp/other-costs?month=2026-11")["data"]
    check(len(pv["history"]) >= 5, "lịch sử gửi tháng")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(erp_sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    if st.get("seeded"):
        print(hrm_sql(f"""delete from can_t_mealorder where sessionoid in ('{SESS[0]}','{SESS[1]}'); delete from can_t_meallock where sessionoid in ('{SESS[0]}','{SESS[1]}');
            delete from can_t_mealserve where sessionoid in ('{SESS[0]}','{SESS[1]}'); delete from can_t_supplierinvoice where companyoid='{COMPANY}' and month = date '2026-11-01';
            delete from can_m_mealsession where oid in ('{SESS[0]}','{SESS[1]}');
            delete from osl_t_monthlock where vendoroid in ('{VEND[0]}','{VEND[1]}'); delete from osl_t_attendance where workeroid = '{WORK}'; delete from osl_m_worker where oid = '{WORK}';
            delete from osl_m_vendor where oid in ('{VEND[0]}','{VEND[1]}'); delete from fac_t_request where routeoid in ('{ROUTE[0]}','{ROUTE[1]}');
            delete from fac_t_invoice where routeoid in ('{ROUTE[0]}','{ROUTE[1]}'); delete from trp_m_route where oid in ('{ROUTE[0]}','{ROUTE[1]}');
            delete from pay_t_erpcostsend;"""))
    print(erp_sql("select count(*) from companies"), erp_sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          erp_sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          erp_sql("select count(*) from api_keys"), erp_sql("select count(*) from partners"), erp_sql("select count(*) from hr_cost_batches"))
    st.clear(); save()
