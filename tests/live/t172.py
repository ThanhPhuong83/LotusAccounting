# Thử live: lương chi tiết theo nhân viên — nhập Excel theo nhân viên (cộng theo bộ phận để hạch toán), API kèm employees, kiểm khớp bảng bộ phận,
# bảng thanh toán tiền lương, tổng hợp lương nhân viên, khấu trừ thuế TNCN (số liệu tờ khai theo kỳ), chứng từ khấu trừ PDF. Chạy: python -I tests/live/t172.py run | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state172.json")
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


def imp(kind, content, apply, replace=False):
    return call("POST", f"/import/{kind}?apply={'true' if apply else 'false'}&replace={'true' if replace else 'false'}", files=(f"{kind}.xlsx", content))



def raw_get(path):
    req = urllib.request.Request(B + path, headers=H)
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.read()
    except urllib.error.HTTPError as e:
        return e.code, e.read()



H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]

HDR = ["Mã nhân viên", "Họ và tên", "Mã số thuế", "Số CCCD", "Bộ phận", "Loại hợp đồng", "Ngày công", "Tổng thu nhập", "Thu nhập chịu thuế",
       "BHXH NLĐ", "BHYT NLĐ", "BHTN NLĐ", "Giảm trừ gia cảnh", "Thu nhập tính thuế", "Thuế TNCN", "Thực lĩnh", "BHXH DN"]
NV1 = ["NV001", "Nguyen Van An", "8001234567", "001090012345", "Xuong", "Có HĐLĐ từ 3 tháng", 26, 12_000_000, 11_000_000, 720_000, 135_000, 90_000, 21_700_000, "", 0, 11_055_000, 1_575_000]
NV2 = ["NV002", "Tran Thi Binh", "8007654321", "001190054321", "Van phong", "Có HĐLĐ từ 3 tháng", 26, 25_000_000, 24_000_000, 1_440_000, 270_000, 180_000, 15_500_000, 6_610_000, 411_000, 22_699_000, 3_150_000]
CTV = ["CTV01", "Le Van Cuong", "", "001095011111", "Van phong", "Thời vụ", "", 5_000_000, "", 0, 0, 0, 0, "", 500_000, 4_500_000, 0]


def emp(code, name, dep, residency, gross, taxable, si, pit, family=0, assessable=None):
    return {"employee_code": code, "employee_name": name, "tax_code": None, "id_card_no": None, "department": dep, "residency": residency, "work_days": None,
            "base_salary": 0, "gross": gross, "taxable": taxable, "emp_si": si, "emp_hi": 0, "emp_ui": 0, "emp_union": 0, "dependents": 0,
            "family_deduction": family, "assessable": assessable, "pit": pit, "other_deduct": 0, "net": None, "co_si": 0, "co_hi": 0, "co_ui": 0, "co_union": 0}


if step == "run":
    cid = call("POST", "/companies", {"code": "T172", "name": "Don vi thu luong nhan vien", "tax_code": "0101112223", "address": "1 Duong Thu", "phone": None,
                                      "email": None, "director": "Giam Doc", "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    for dep, acc in (("Xuong", "622"), ("Van phong", "6421")):
        call("POST", "/payroll/mappings", {"department": dep, "expense_account": acc, "job_id": None, "deduct_account": None, "deduct_partner_id": None})
    # 1) Tệp Excel theo nhân viên → bảng theo bộ phận + chi tiết.
    p = call("POST", "/payroll/parse", files=("luong.xlsx", xlsx(HDR, [NV1, NV2, CTV, ["Tổng cộng", "", "", "", "", "", "", 42_000_000]])))
    dl = {l["department"]: l for l in p["lines"]}
    check(len(p["employees"]) == 3 and dl["Xuong"]["headcount"] == 1 and dl["Van phong"]["headcount"] == 2 and float(dl["Van phong"]["gross"]) == 30_000_000
          and float(dl["Van phong"]["pit"]) == 911_000, f"đọc tệp nhân viên: 2 bộ phận, 3 nhân viên ({dl})")
    e = {x["employee_code"]: x for x in p["employees"]}
    check(e["CTV01"]["residency"] == "casual" and float(e["CTV01"]["taxable"]) == 5_000_000 and float(e["NV001"]["assessable"]) == 0, "thời vụ; TNCT trống = tổng thu nhập; TNTT tính")
    bad = [dict(l) for l in p["lines"]]
    bad[0]["pit"] = float(bad[0]["pit"]) + 1
    r = call("POST", "/payroll/batches", {"year": 2026, "month": 3, "lines": bad, "employees": p["employees"]}, expect=400)
    r = call("POST", "/payroll/batches", {"year": 2026, "month": 3, "lines": p["lines"], "employees": p["employees"]})
    check(r["employees"] == 3, "hạch toán T3 kèm 3 nhân viên")
    gl = int(float(sql(f"select coalesce(sum(debit), 0) from ledger_entries where company_id = {cid} and account in ('622', '6421')")))
    check(gl == 42_000_000 + 1_575_000 + 3_150_000, f"chi phí lương T3 ({gl})")
    # 2) API chỉ gửi chi tiết (không gửi bảng bộ phận): T4 có NV003 không cư trú, không còn CTV01.
    call("POST", "/payroll/batches", {"year": 2026, "month": 4, "lines": None, "employees": [
        emp("NV001", "Nguyen Van An", "Xuong", None, 12_000_000, 11_000_000, 720_000, 0, 21_700_000),
        emp("NV002", "Tran Thi Binh", "Van phong", "contract", 25_000_000, 24_000_000, 1_440_000, 411_000, 15_500_000),
        emp("NV003", "John Smith", "Van phong", "nonresident", 30_000_000, 30_000_000, 0, 6_000_000)]})
    call("POST", "/payroll/batches", {"year": 2026, "month": 4, "lines": None, "employees": [emp("X", "Y", "Kho", None, 1, 1, 0, 0)]}, expect=400)  # bộ phận chưa khai TK
    # 3) T5 chỉ có bảng theo bộ phận (kiểu cũ).
    call("POST", "/payroll/batches", {"year": 2026, "month": 5, "lines": [{"department": "Xuong", "headcount": 1, "gross": 12_000_000, "emp_si": 0, "emp_hi": 0,
          "emp_ui": 0, "pit": 0, "other_deduct": 0, "co_si": 0, "co_hi": 0, "co_ui": 0, "co_union": 0, "net": None}]})
    b = {x["month"]: x for x in call("GET", "/payroll/batches?year=2026")}
    check((b[3]["employees"], b[4]["employees"], b[5]["employees"]) == (3, 3, 0), "danh sách bảng lương: số nhân viên chi tiết")
    t3 = call("GET", "/payroll/employees?year=2026&month=3")
    r3 = {x["employee_code"]: x for x in t3["rows"]}
    check(len(r3) == 3 and float(r3["NV002"]["assessable"]) == 6_610_000 and float(r3["NV002"]["net"]) == 22_699_000 and r3["NV002"]["tax_code"] == "8007654321",
          "bảng thanh toán tiền lương T3")
    check(call("GET", "/payroll/employees?year=2026&month=5")["without_detail"], "T5: không có chi tiết")
    sm = call("GET", "/payroll/employee-summary?year=2026")
    s2 = {x["employee_code"]: x for x in sm["rows"]}["NV002"]
    check(sm["months_without_detail"] == [5] and s2["months_paid"] == 2 and float(s2["gross"]) == 50_000_000 and float(s2["pit"]) == 822_000
          and float(s2["m"][2]) == 25_000_000 and float(s2["insurance"]) == 3_330_000 and s2["tax_code"] == "8007654321", f"tổng hợp lương NV002 ({s2})")
    q1 = call("GET", "/payroll/pit?year=2026&from=1&to=3")["declaration"]
    check((q1["employees"], q1["contract_employees"], q1["withheld"], q1["withheld_resident"]) == (3, 2, 2, 2)
          and (float(q1["taxable"]), float(q1["taxable_contract"]), float(q1["taxable_casual"]), float(q1["taxable_withheld"]), float(q1["pit"]))
          == (40_000_000, 35_000_000, 5_000_000, 29_000_000, 911_000), f"tờ khai quý 1 ({q1})")
    q2 = call("GET", "/payroll/pit?year=2026&from=4&to=6")
    d2 = q2["declaration"]
    check(q2["months_without_detail"] == [5] and (d2["employees"], d2["withheld_nonresident"]) == (3, 1)
          and (float(d2["pit_resident"]), float(d2["pit_nonresident"])) == (411_000, 6_000_000), f"tờ khai quý 2 ({d2})")
    yr = {x["employee_code"]: x for x in call("GET", "/payroll/pit?year=2026&from=1&to=12")["rows"]}
    check(float(yr["NV002"]["pit"]) == 822_000 and yr["NV002"]["from_month"] == 3 and yr["NV002"]["to_month"] == 4
          and yr["NV003"]["residency_label"] == "Không cư trú", "danh sách khấu trừ cả năm")
    code, pdf = raw_get("/payroll/pit-certificate?year=2026&from=1&to=12&code=NV002")
    check(code == 200 and pdf[:4] == b"%PDF" and len(pdf) > 5000, f"chứng từ khấu trừ PDF ({code}, {len(pdf)})")
    check(raw_get("/payroll/pit-certificate?year=2026&from=1&to=12&code=KHONGCO")[0] == 404, "nhân viên không có lương: 404")
    code, tpl = raw_get("/payroll/template-employees")
    check(code == 200 and tpl[:2] == b"PK", "tệp mẫu theo nhân viên")
    # Tệp mẫu theo bộ phận đọc lại đúng cột: đoàn phí 0, thực lĩnh = tổng thu nhập − khấu trừ (trước đây thực lĩnh rơi vào cột Đoàn phí).
    code, tpl = raw_get("/payroll/template")
    tl = call("POST", "/payroll/parse", files=("mau.xlsx", tpl))
    check(len(tl) == 3 and all(float(x["emp_union"]) == 0 and float(x["net"]) == float(x["gross"]) - sum(float(x[k]) for k in ("emp_si", "emp_hi", "emp_ui", "pit", "other_deduct"))
          for x in tl), f"tệp mẫu theo bộ phận đọc lại đúng ({[(x['department'], x['emp_union'], x['net']) for x in tl]})")
    # 4) Hạch toán lại T3 chỉ theo bộ phận → bỏ chi tiết cũ; xoá T4 → bỏ chi tiết.
    call("POST", "/payroll/batches", {"year": 2026, "month": 3, "lines": p["lines"]})
    call("DELETE", "/payroll/batches/2026/4")
    check(sql(f"select count(*) from payroll_employee_lines e join payroll_batches b on b.id = e.batch_id where b.company_id = {cid}") == "0", "chi tiết theo bảng lương hiện hành")
    print("XONG")
elif step == "ui":
    # Dữ liệu cho tests/live/ui/erp-172-shot.js: T3 từ tệp nhân viên, T4 qua API; tệp C:/temp/uicheck/luong172.xlsx để thử nhập.
    cid = call("POST", "/companies", {"code": "T172", "name": "Don vi thu luong nhan vien", "tax_code": "0101112223", "address": "1 Duong Thu", "phone": None,
                                      "email": None, "director": "Giam Doc", "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    for dep, acc in (("Xuong", "622"), ("Van phong", "6421")):
        call("POST", "/payroll/mappings", {"department": dep, "expense_account": acc, "job_id": None, "deduct_account": None, "deduct_partner_id": None})
    content = xlsx(HDR, [NV1, NV2, CTV])
    open("C:/temp/uicheck/luong172.xlsx", "wb").write(content)
    p = call("POST", "/payroll/parse", files=("luong.xlsx", content))
    call("POST", "/payroll/batches", {"year": 2026, "month": 3, "lines": p["lines"], "employees": p["employees"]})
    call("POST", "/payroll/batches", {"year": 2026, "month": 4, "lines": None, "employees": [
        emp("NV001", "Nguyen Van An", "Xuong", None, 12_000_000, 11_000_000, 720_000, 0, 21_700_000),
        emp("NV002", "Tran Thi Binh", "Van phong", "contract", 25_000_000, 24_000_000, 1_440_000, 411_000, 15_500_000),
        emp("NV003", "John Smith", "Van phong", "nonresident", 30_000_000, 30_000_000, 0, 6_000_000)]})
    print("cid", cid)
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from payroll_batches where company_id = {cid}; delete from payroll_mappings where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
