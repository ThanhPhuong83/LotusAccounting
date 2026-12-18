import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông quy trình TIỀN LƯƠNG (docs/CHAY_THONG_QUY_TRINH_20261218.md): tạm ứng nhân viên → bộ phận ↔ TK chi phí → nhận bảng lương theo nhân viên
# (HRM tính; có nhân viên thời vụ khấu trừ 10%, trừ tạm ứng qua lương) → hạch toán 622 / 6421 / 334 / 338x / 3335 / 141 → trả lương (ngân hàng + tiền mặt)
# → nộp BHXH, BHYT, BHTN, KPCĐ, thuế TNCN → tờ khai TNCN, chứng từ khấu trừ → tổng hợp chi phí lương = sổ cái. Các phép kiểm không dừng ở lỗi đầu.
# Chạy: python tests/live/t364.py run | clean. Đơn vị T364.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state364.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
bad = []


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q], capture_output=True, text=True, encoding="utf-8")
    return (r.stdout + r.stderr).strip()


def call(method, path, body=None, expect=200):
    data, headers = None, dict(H)
    if body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, txt = r.status, r.read().decode("utf-8", "replace")
    except urllib.error.HTTPError as e:
        code, txt = e.code, e.read().decode("utf-8")
    good = code in expect if isinstance(expect, tuple) else code == expect
    if not good or code >= 400:
        print(f"{'OK ' if good else 'BAD'} {method} {path} -> {code} {txt[:400]}")
    if not good:
        save(); print("DỪNG: bước trên không làm được"); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        bad.append(msg)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
F, T = "2026-11-01", "2026-11-30"

if step == "run":
    cid = call("POST", "/companies", {"code": "T364", "name": "Đơn vị thử chạy thông tiền lương", "tax_code": "0109876564", "address": "1 Đường Thử, Hà Nội", "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    bank = call("POST", "/bank-accounts", {"code": "VCB", "account_no": "0011002233", "bank_name": "VCB", "branch": None, "gl_account": "1121", "currency": "VND", "is_active": True})["id"]
    nv02 = call("POST", "/partners", {"code": "NV02", "name": "Trần Thị Quản Lý", "is_employee": True, "is_active": True})["id"]
    nv04 = call("POST", "/partners", {"code": "NV04", "name": "Phạm Văn Kế Toán", "is_employee": True, "is_active": True})["id"]

    def gl(acc, partner=None):
        p = f" and partner_id = {partner}" if partner else ""
        return round(float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account like '{acc}%'{p}") or 0))

    def postings(vid):
        return sql(f"select string_agg(debit_account || '/' || credit_account || ':' || amount::bigint, ' ' order by debit_account, credit_account, amount) "
                   f"from voucher_lines where voucher_id = {vid}")

    def gv(t, d, lines, desc, partner=None, bank_id=None, header=None):
        return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": partner, "partner_name": None,
                                          "partner_address": None, "contact_person": None, "description": desc, "currency": None, "exchange_rate": None,
                                          "bank_account_id": bank_id, "header_account": header, "attachments_count": 0, "post": True,
                                          "lines": [{"debit_account": a, "credit_account": b, "amount": amt, "description": desc, "partner_id": partner,
                                                     "job_id": None, "vat_rate": None, "vat_base": None} for a, b, amt in lines]})["id"]

    # ---- 0. Vốn, tạm ứng cho NV02 2.000.000 (trừ vào lương tháng 11)
    gv("PK", "2026-11-01", [("1121", "4111", 200000000)], "Góp vốn")
    gv("PK", "2026-11-02", [("1111", "1121", 10000000)], "Rút tiền về quỹ")
    gv("PC", "2026-11-05", [("141", "1111", 2000000)], "Tạm ứng công tác", partner=nv02)
    gv("PC", "2026-11-06", [("141", "1111", 1000000)], "Tạm ứng mua văn phòng phẩm", partner=nv04)
    check(gl("141", nv02) == 2000000 and gl("141", nv04) == 1000000, f"tạm ứng NV02 2.000.000, NV04 1.000.000 ({gl('141', nv02)}, {gl('141', nv04)})")

    # ---- 1. Bộ phận ↔ TK chi phí
    call("POST", "/payroll/mappings", {"department": "Sản xuất", "expense_account": "622", "job_id": None, "deduct_account": None, "deduct_partner_id": None})
    call("POST", "/payroll/mappings", {"department": "Quản lý", "expense_account": "6421", "job_id": None, "deduct_account": "141", "deduct_partner_id": None})

    # ---- 2. Bảng lương tháng 11 theo nhân viên (HRM tính, ERP hạch toán)
    E = lambda code, name, dep, gross, si, hi, ui, union, deps, fam, pit, other, csi, chi, cui, cun, res=None: {
        "employee_code": code, "employee_name": name, "tax_code": None, "id_card_no": None, "department": dep, "residency": res, "work_days": 24, "base_salary": gross,
        "gross": gross, "taxable": None, "emp_si": si, "emp_hi": hi, "emp_ui": ui, "emp_union": union, "dependents": deps, "family_deduction": fam, "assessable": None,
        "pit": pit, "other_deduct": other, "net": None, "co_si": csi, "co_hi": chi, "co_ui": cui, "co_union": cun}
    emps = [E("NV01", "Nguyễn Văn Thợ", "Sản xuất", 10000000, 800000, 150000, 100000, 0, 0, 15500000, 0, 0, 1750000, 300000, 100000, 200000),
            E("NV02", "Trần Thị Quản Lý", "Quản lý", 30000000, 2400000, 450000, 300000, 0, 1, 21700000, 257500, 2000000, 5250000, 900000, 300000, 600000),
            E("TV01", "Lê Văn Thời Vụ", "Sản xuất", 3000000, 0, 0, 0, 0, 0, 0, 300000, 0, 0, 0, 0, 0, res="casual"),
            E("NV04", "Phạm Văn Kế Toán", "Quản lý", 20000000, 1600000, 300000, 200000, 0, 0, 15500000, 120000, 1000000, 3500000, 600000, 200000, 400000)]
    # Khấu trừ khác của bộ phận vào 141 (theo dõi đối tượng), không chọn đối tượng chung: ghi theo từng nhân viên, đối tượng trùng mã nhân viên.
    call("POST", "/payroll/batches", {"year": 2026, "month": 11, "lines": None, "employees": emps + [E("NV05", "Chưa Có Đối Tượng", "Quản lý", 5000000, 0, 0, 0, 0, 0, 15500000, 0, 500000, 0, 0, 0, 0)]}, expect=400)
    call("POST", "/payroll/batches", {"year": 2026, "month": 11, "employees": None, "lines": [{"department": "Quản lý", "headcount": 1, "gross": 1000000, "emp_si": 0, "emp_hi": 0, "emp_ui": 0,
                                       "pit": 0, "other_deduct": 100000, "co_si": 0, "co_hi": 0, "co_ui": 0, "co_union": 0, "net": None, "emp_union": 0}]}, expect=400)
    b = call("POST", "/payroll/batches", {"year": 2026, "month": 11, "lines": None, "employees": emps})
    lg = b.get("voucher_id") or int(sql(f"select voucher_id from payroll_batches where company_id = {cid} and year = 2026 and month = 11"))
    print("    LG:", postings(lg))
    S = lambda k, dep=None: sum(e[k] for e in emps if dep is None or e["department"] == dep)
    gross, pit, other = S("gross"), S("pit"), S("other_deduct")
    ins_emp = S("emp_si") + S("emp_hi") + S("emp_ui")
    net = gross - ins_emp - pit - other
    co = lambda dep: S("co_si", dep) + S("co_hi", dep) + S("co_ui", dep) + S("co_union", dep)
    check(gl("622") == S("gross", "Sản xuất") + co("Sản xuất"), f"622 = lương SX + phần DN đóng ({gl('622')})")
    check(gl("6421") == S("gross", "Quản lý") + co("Quản lý"), f"6421 = lương QL + phần DN đóng ({gl('6421')})")
    check(gl("3341") == -net, f"3341 còn phải trả thực lĩnh {net:,} ({gl('3341')})")
    check((gl("3383"), gl("3384"), gl("3386"), gl("3382")) == (-(S("emp_si") + S("co_si")), -(S("emp_hi") + S("co_hi")), -(S("emp_ui") + S("co_ui")), -S("co_union")),
          f"3383 / 3384 / 3386 / 3382 ({gl('3383')}, {gl('3384')}, {gl('3386')}, {gl('3382')})")
    check(gl("3335") == -pit, f"3335 thuế TNCN khấu trừ {pit:,} ({gl('3335')})")
    check(gl("141", nv02) == 0 and gl("141", nv04) == 0 and gl("141") == 0, f"tạm ứng trừ qua lương đúng từng người: 141 NV02, NV04 về 0 ({gl('141', nv02)}, {gl('141', nv04)}, {gl('141')})")

    # ---- 3. Trả lương, nộp bảo hiểm, công đoàn, thuế TNCN
    stt = {i["kind"]: i for r in call("GET", "/payroll/payments/status?year=2026")["rows"] if r["month"] == 11 for i in r["items"]}
    check(round(float(stt["salary"]["left"])) == net and round(float(stt["pit"]["left"])) == pit, f"còn phải trả lương {net:,}, thuế {pit:,} ({stt['salary']['left']}, {stt['pit']['left']})")
    P = lambda d, items, cash="1121": call("POST", "/payroll/payments", {"year": 2026, "month": 11, "cash_account": cash, "bank_account_id": bank if cash.startswith("112") else None,
                                                                            "date": d, "description": None, "items": [{"kind": k, "amount": a} for k, a in items]})
    p1 = P("2026-12-05", [("salary", net - 2700000)])
    p2 = P("2026-12-05", [("salary", 2700000)], cash="1111")
    call("POST", "/payroll/payments", {"year": 2026, "month": 11, "cash_account": "1111", "bank_account_id": None, "date": "2026-12-05", "description": None,
                                       "items": [{"kind": "salary", "amount": 1}]}, expect=400)
    P("2026-12-10", [(k, round(float(stt[k]["left"]))) for k in ("si", "hi", "ui", "union")])
    P("2026-12-20", [("pit", pit)])
    for acc in ("334", "3383", "3384", "3386", "3382", "3335"):
        check(gl(acc) == 0, f"{acc} hết số dư sau khi trả / nộp ({gl(acc)})")
    stt = {i["kind"]: i for r in call("GET", "/payroll/payments/status?year=2026")["rows"] if r["month"] == 11 for i in r["items"]}
    check(all(round(float(i["left"])) == 0 for i in stt.values()), f"tình hình trả lương tháng 11: hết ({[(k, i['left']) for k, i in stt.items()]})")

    # ---- 4. Thuế TNCN: tờ khai tháng 11, chứng từ khấu trừ
    pt = call("GET", "/payroll/pit?year=2026&from=11&to=11")
    d = pt["declaration"]
    print("    TNCN:", d)
    check((d["employees"], round(float(d["pit"])), round(float(d["taxable"]))) == (4, pit, gross), f"tờ khai TNCN: 4 người, thu nhập chịu thuế {gross:,}, thuế {pit:,}")
    call("GET", "/payroll/pit-certificate?year=2026&from=11&to=11&code=NV02")

    # ---- 5. Tổng hợp chi phí lương = sổ cái
    sm = call("GET", "/reports/payroll-summary?year=2026")
    rows = sm["rows"] if isinstance(sm, dict) else sm
    tot = sum(round(float(r.get("total_cost") or r.get("cost") or 0)) for r in rows if int(r.get("month", 11)) == 11)
    print("    tổng hợp lương:", rows[:3])
    check(tot == gl("622") + gl("6421"), f"tổng hợp chi phí lương = 622 + 6421 ({tot}, {gl('622') + gl('6421')})")
    tb = call("GET", "/reports/trial-balance?from=2026-11-01&to=2026-12-31&level=99")["total"]
    check(round(float(tb["closing_debit"])) == round(float(tb["closing_credit"])), "bảng cân đối tài khoản cân")

    print(f"\nTỔNG KẾT: {len(bad)} phép kiểm không đạt")
    for b in bad: print("  - " + b)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from payroll_payments where company_id = {cid}; delete from payroll_batches where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("vouchers", "payroll_mappings", "partners", "bank_accounts", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T364'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
