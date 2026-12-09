import io, json, os, subprocess, sys, urllib.parse, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live ERP-ADVANCE-NEXT (b): khoản trừ lương hoàn ứng (Nợ 334 / Có 141) → bảng lương HRM: tổng hợp theo nhân viên × tháng,
# tệp Excel đúng mẫu "gán khấu trừ" của HRM, API lấy dữ liệu bằng khoá tích hợp (X-Api-Key).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state086.json")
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


def vou(t, date, lines, partner, header=None, expect=200):
    r = call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
                                   "partner_address": None, "contact_person": None, "description": "Thu 086", "currency": "VND", "exchange_rate": 1,
                                   "bank_account_id": None, "header_account": header, "attachments_count": 0, "post": True, "due_date": None,
                                   "lines": [{"debit_account": d, "credit_account": c, "amount": a, "description": "x", "partner_id": partner, "job_id": None}
                                             for d, c, a in lines]}, expect=expect)
    return r["id"] if isinstance(r, dict) and "id" in r else r


def settle(pid, date, lines, diff):
    return call("POST", "/advances/settle", {"partner_id": pid, "account": None, "date": date, "description": None, "advances": None,
                                             "lines": [{"account": a, "amount": m, "vat_rate": None, "vat": 0, "description": d, "job_id": None} for a, m, d in lines],
                                             "diff_action": diff, "cash_account": None, "bank_account_id": None, "payroll_account": None, "attachments": 0})


def raw(path, headers=None):
    req = urllib.request.Request(B + path, headers=headers if headers is not None else H)
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.read()
    except urllib.error.HTTPError as e:
        return e.code, e.read()


if step == "run":
    cid = call("POST", "/companies", {"code": "T086", "name": "Don vi thu tru luong HRM", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": "Giam Doc", "chief_accountant": "Ke Toan Truong", "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhân viên"], [["NV01", "Nguyen Van An", "x"], ["NV02", "Tran Thi Binh", "x"], ["NV03", "Le Van Cuong", "x"]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    nv1, nv2, nv3 = pid["NV01"], pid["NV02"], pid["NV03"]
    vou("PT", "2026-01-05", [("1111", "4111", 100_000_000)], None, "1111")

    # NV01: tạm ứng 5 tr, thanh toán 3 tr, trừ lương 2 tr (20/03); tạm ứng thêm 1 tr, phiếu kế toán trừ lương 500 nghìn (25/03).
    vou("PC", "2026-03-01", [("141", "1111", 5_000_000)], nv1, "1111")
    s1 = settle(nv1, "2026-03-20", [("6427", 3_000_000, "Cong tac phi")], "payroll")
    check(s1["diff_kind"] == "payroll" and s1["diff_amount"] == 2_000_000, "giấy thanh toán NV01 trừ lương 2.000.000")
    vou("PC", "2026-03-22", [("141", "1111", 1_000_000)], nv1, "1111")
    pk1 = vou("PK", "2026-03-25", [("3341", "141", 500_000)], nv1)
    # NV02: thu hồi bằng trừ lương toàn bộ 2 tr (28/03).
    vou("PC", "2026-03-05", [("141", "1111", 2_000_000)], nv2, "1111")
    s2 = settle(nv2, "2026-03-28", [], "payroll")
    check(s2["diff_amount"] == 2_000_000 and s2["voucher_id"] is None, "NV02 trừ lương toàn bộ")
    # NV03: trừ lương 200 nghìn rồi huỷ bằng bút toán huỷ (không chuyển); tháng 4 trừ 300 nghìn.
    vou("PC", "2026-03-10", [("141", "1111", 1_000_000)], nv3, "1111")
    pk3 = vou("PK", "2026-03-15", [("3341", "141", 200_000)], nv3)
    call("POST", f"/vouchers/{pk3}/reverse", {"date": "2026-03-16", "description": None})
    vou("PK", "2026-04-05", [("3341", "141", 300_000)], nv3)
    # Chứng từ nháp không tính.
    call("POST", "/vouchers", {"voucher_type": "PK", "voucher_date": "2026-03-26", "posting_date": "2026-03-26", "partner_id": nv2, "currency": "VND",
                               "exchange_rate": 1, "post": False, "lines": [{"debit_account": "3341", "credit_account": "141", "amount": 999_000, "partner_id": nv2}]})

    r = call("GET", "/advances/payroll-deductions?year=2026&month=3")
    got = [(x["partner_code"], x["amount"], [d["voucher_no"] for d in x["docs"]]) for x in r["rows"]]
    print("    tháng 3:", got)
    check([g[:2] for g in got] == [("NV01", 2_500_000), ("NV02", 2_000_000)] and r["total"] == 4_500_000 and len(got[0][2]) == 2,
          "tháng 3: NV01 2.500.000 (2 chứng từ), NV02 2.000.000; bỏ chứng từ đã huỷ, nháp")
    check(r["rows"][0]["remark"].startswith("Hoàn ứng tạm ứng 03/2026: PK") and r["from"][:10] == "2026-03-01" and r["to"][:10] == "2026-03-31",
          "ghi chú liệt kê chứng từ, kỳ đầu – cuối tháng")
    r4 = call("GET", "/advances/payroll-deductions?year=2026&month=4")
    check([(x["partner_code"], x["amount"]) for x in r4["rows"]] == [("NV03", 300_000)], "tháng 4: NV03 300.000")
    call("GET", "/advances/payroll-deductions?year=2026&month=13", expect=400)

    # Tệp gán khấu trừ cho HRM.
    call("GET", "/advances/payroll-deductions/xlsx?year=2026&month=3", expect=400)                       # thiếu mã khấu trừ
    call("GET", "/advances/payroll-deductions/xlsx?year=2026&month=5&deductionCode=HU", expect=400)      # tháng không có
    code, content = raw("/advances/payroll-deductions/xlsx?year=2026&month=3&deductionCode=HOANUNG&deductionName=" + urllib.parse.quote("Hoàn ứng tạm ứng"))
    check(code == 200 and content[:2] == b"PK", "tải tệp gán khấu trừ")
    ws = openpyxl.load_workbook(io.BytesIO(content)).active
    hdr = [ws.cell(3, c).value for c in range(1, 11)]
    check(hdr == ["Mã NV *", "Họ tên", "Phòng ban", "Chức vụ", "Mã khấu trừ *", "Tên khấu trừ", "Số tiền *", "Từ ngày *", "Đến ngày", "Ghi chú"],
          "đầu cột đúng mẫu nhập gán khấu trừ của HRM (dòng 3)")
    data = [[ws.cell(r_, c).value for c in (1, 2, 5, 6, 7, 8, 9)] for r_ in range(4, ws.max_row + 1) if ws.cell(r_, 1).value]
    print("    excel:", data)
    check([d[:5] for d in data] == [["NV01", "Nguyen Van An", "HOANUNG", "Hoàn ứng tạm ứng", 2_500_000], ["NV02", "Tran Thi Binh", "HOANUNG", "Hoàn ứng tạm ứng", 2_000_000]]
          and all(str(d[5])[:10] == "2026-03-01" and str(d[6])[:10] == "2026-03-31" for d in data), "dòng nhân viên: mã, số tiền, từ – đến ngày (ô ngày)")
    check(ws.max_row == 5, "không có dòng tổng dưới dữ liệu")
    check("export-hrm" in sql(f"select string_agg(action, ' ') from audit_log where company_id = {cid}"), "nhật ký ghi lần xuất")

    # API cho HRM lấy tự động (khoá tích hợp phạm vi payroll).
    key = call("POST", "/system/api-keys", {"name": "HRM lay khau tru"})["key"]
    code, _ = raw("/integrations/payroll-deductions?year=2026&month=3", {})
    check(code == 401, "API không khoá → 401")
    code, _ = raw("/integrations/payroll-deductions?year=2026&month=3", {"X-Api-Key": "ssk_" + "0" * 48})
    check(code == 401, "API khoá sai → 401")
    code, out = raw("/integrations/payroll-deductions?year=2026&month=3", {"X-Api-Key": key})
    j = json.loads(out)
    check(code == 200 and [(x["employee_code"], x["amount"]) for x in j["rows"]] == [("NV01", 2_500_000), ("NV02", 2_000_000)]
          and j["from_date"][:10] == "2026-03-01" and len(j["rows"][0]["vouchers"]) == 2, "API trả khoản trừ lương theo mã nhân viên")
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from api_keys where company_id = {cid}; delete from advance_settlements where company_id = {cid}; "
                  f"delete from debt_settlements where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
