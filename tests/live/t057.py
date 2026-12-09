import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state057.json")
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



def imp(kind, content, apply):
    return call("POST", f"/import/{kind}?apply={'true' if apply else 'false'}&replace=false", files=(f"{kind}.xlsx", content))


def raw_get(path):
    req = urllib.request.Request(B + path, headers=H)
    with urllib.request.urlopen(req) as r:
        return r.status, r.read()


HD = ["Loại chứng từ", "Số chứng từ", "Ngày chứng từ", "Mã đối tượng", "Người nộp / nhận", "Diễn giải", "TK Nợ", "TK Có", "Số tiền",
      "Tài khoản ngân hàng", "Thuế suất GTGT", "Giá trị chưa thuế"]


def vi(content, apply, post=True, expect=200):
    return call("POST", f"/voucher-import?apply={'true' if apply else 'false'}&post={'true' if post else 'false'}", files=("ct.xlsx", content), expect=expect)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]

if step == "run":
    cid = call("POST", "/companies", {"code": "T057", "name": "Don vi thu nhap chung tu Excel", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp"], [["KH01", "Cong ty A", "x", ""], ["NCC01", "Nha cung cap B", "", "x"]]), True)
    bank = call("POST", "/bank-accounts", {"code": "VCB", "account_no": "0011 0022 33", "bank_name": "Ngan hang VCB", "branch": None, "gl_account": "1121",
                                           "currency": "VND", "is_active": True})["id"]
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"],
                                 [["1111", "", 100_000_000, ""], ["1121", "", 200_000_000, ""], ["4111", "", "", 300_000_000]]), True)

    code, data = raw_get("/voucher-import/template")
    check(code == 200 and data[:2] == b"PK", "tải tệp mẫu")
    r = vi(data, False)
    check((r["errors"], r["vouchers"], r["rows"]) == (0, 6, 7), "tệp mẫu để nguyên: kiểm tra 7 dòng → 6 chứng từ, không lỗi")
    check(sql(f"select count(*) from vouchers where company_id = {cid}") == "0", "kiểm tra không ghi gì")

    good = xlsx(HD, [
        ["PT", "", "05/03/2026", "KH01", "Nguyen Van A", "Thu tien hang", "1111", "131", 11_000_000, "", "", ""],
        ["Phiếu chi", "", "06/03/2026", "", "Tran B", "Chi tien dien", "6427", "", 2_000_000, "", "", ""],
        ["PC", "PC-T3-9", "07/03/2026", "", "Tran B", "Chi tien nuoc", "6427", "1111", 1_000_000, "", "", ""],
        ["PC", "PC-T3-9", "07/03/2026", "", "", "Thue GTGT tien nuoc", "1331", "1111", 100_000, "", "10%", 1_000_000],
        ["BN", "UNC001", "10/03/2026", "NCC01", "", "Tra tien NCC", "331", "1121", 30_000_000, "", "", ""],
        ["Giấy báo có", "", "12/03/2026", "", "", "Lai tien gui", "", "515", 85_000, "", "", ""],
        ["BN", "UNC001", "10/03/2026", "", "", "Phi chuyen tien", "6427", "", 11_000, "", "", ""],
        ["PK", "PK-T3-01", "31/03/2026", "", "", "Trich truoc kiem toan", "6428", "335", 15_000_000, "", "", ""],
    ])
    r = vi(good, False)
    check((r["errors"], r["vouchers"], r["amount"]) == (0, 6, 59_196_000), "kiểm tra: 8 dòng → 6 chứng từ, tổng 59.196.000")
    I = {i["rows"]: i for i in r["items"]}
    check(set(I) == {"2", "3", "4–5", "6–8", "7", "9"}, "gộp PC-T3-9 (dòng 4–5) và UNC001 (dòng 6, 8 không liền nhau)")
    check(I["6–8"]["lines"] == 2 and I["6–8"]["amount"] == 30_011_000 and I["6–8"]["partner"].startswith("NCC01"), "UNC001: 2 dòng 30.011.000, đối tượng NCC01")
    r = vi(good, True)
    check(r["applied"] and r["posted"] and all(i["voucher_id"] for i in r["items"]), "nhập + ghi sổ 6 chứng từ")
    check(sql(f"select string_agg(voucher_type||':'||voucher_no||':'||status, ',' order by voucher_type, voucher_no) from vouchers where company_id = {cid} and voucher_no in ('PC-T3-9','UNC001','PK-T3-01')")
          == "BN:UNC001:posted,PC:PC-T3-9:posted,PK:PK-T3-01:posted", "giữ số chứng từ ghi trong tệp, đã ghi sổ")
    check(sql(f"select (sum(debit) - sum(credit))::bigint from ledger_entries where company_id = {cid} and account = '1111'") == "7900000",
          "phát sinh 1111: +11tr − 2tr − 1,1tr = 7,9tr")
    check(sql(f"select bank_account_id||' '||header_account from vouchers where company_id = {cid} and voucher_no = 'UNC001'") == f"{bank} 1121", "BN gắn TK ngân hàng duy nhất")
    check(sql(f"select l.vat_rate::int||' '||l.vat_base::bigint from voucher_lines l join vouchers v on v.id = l.voucher_id where v.company_id = {cid} and l.debit_account = '1331'")
          == "10 1000000", "dòng thuế 1331 lưu thuế suất 10% + giá trị chưa thuế")
    check(sql(f"select contact_person||' / '||description from vouchers where company_id = {cid} and voucher_type = 'PT'") == "Nguyen Van A / Thu tien hang", "người nộp + lý do thu")

    bad = xlsx(HD, [
        ["PT", "", "05/03/2026", "KH01", "", "Ghi nguoc", "131", "1111", 5_000_000, "", "", ""],
        ["PC", "", "06/03/2026", "", "", "Thieu so tien", "6427", "1111", "", "", "", ""],
        ["PT", "", "06/03/2026", "KHX", "", "Doi tuong la", "1111", "131", 1_000_000, "", "", ""],
        ["PK", "", "07/03/2026", "", "", "Thieu TK Co", "6428", "", 1_000_000, "", "", ""],
        ["Hoá đơn", "", "07/03/2026", "", "", "Loai sai", "6428", "335", 1_000_000, "", "", ""],
        ["PK", "PK-T3-01", "31/03/2026", "", "", "Trung so", "6428", "335", 1_000_000, "", "", ""],
        ["PT", "", "08/03/2026", "", "", "131 khong doi tuong", "1111", "131", 1_000_000, "", "", ""],
        ["PK", "", "08/03/2026", "", "", "TK tong hop", "642", "335", 1_000_000, "", "", ""],
        ["PT", "", "09/03/2026", "KH01", "", "Dong dung", "1111", "131", 1_000_000, "", "", ""],
    ])
    r = vi(bad, True)
    check(not r["applied"] and r["errors"] == 8 and r["vouchers"] == 1, "tệp lỗi: 8 chứng từ lỗi, 1 hợp lệ, không ghi gì")
    M = {i["rows"]: i["message"] or "" for i in r["items"]}
    for row, frag in [("2", "TK tiền mặt 111x"), ("3", "chưa ghi số tiền"), ("4", "không có đối tượng mã \"KHX\""), ("5", "cần cả TK Nợ và TK Có"),
                      ("6", "không hợp lệ"), ("7", "đã có trong phần mềm"), ("8", "Dòng 8: TK 131 theo dõi theo đối tượng"), ("9", "Dòng 9: TK Nợ 642 là tài khoản tổng hợp")]:
        check(frag in M[row], f"dòng {row}: {M[row][:90]}")
    check(sql(f"select count(*) from vouchers where company_id = {cid}") == "6", "không thêm chứng từ nào")

    bidv = call("POST", "/bank-accounts", {"code": "BIDV", "account_no": "1234567", "bank_name": "BIDV", "branch": None, "gl_account": "1121",
                                           "currency": "VND", "is_active": True})["id"]
    r = vi(xlsx(HD, [["BC", "", "15/03/2026", "", "", "Lai", "", "515", 10_000, "", "", ""]]), False)
    r2 = vi(xlsx(HD, [["BC", "", "15/03/2026", "", "", "Lai", "1121", "515", 10_000, "", "", ""]]), False)
    check(r2["errors"] == 1 and "dùng cho nhiều tài khoản ngân hàng" in r2["items"][0]["message"], "ghi TK Nợ 1121 mà 2 tài khoản dùng chung → báo ghi cột Tài khoản ngân hàng")
    check(r["errors"] == 1 and "nhiều tài khoản ngân hàng" in r["items"][0]["message"], "2 tài khoản cùng 1121, không ghi tài khoản → báo chọn")
    r = vi(xlsx(HD, [["BC", "", "15/03/2026", "", "", "Lai BIDV", "", "515", 10_000, "BIDV", "", ""],
                     ["BC", "", "15/03/2026", "", "", "Lai VCB", "", "515", 20_000, "001100 2233", "", ""],
                     ["PT", "", "05/03/2026", "KH01", "", "Thu tien hang", "1111", "131", 11_000_000, "", "", ""]]), True, post=False)
    check(r["applied"] and not r["posted"], "nhập không ghi sổ")
    check(sql(f"select string_agg(bank_account_id::text, ',' order by total_amount) from vouchers where company_id = {cid} and voucher_type = 'BC' and voucher_date = '2026-03-15'")
          == f"{bidv},{bank}", "BC theo mã BIDV và theo số tài khoản (bỏ khoảng trắng)")
    w = [i for i in r["items"] if i["type"] == "PT"][0]
    check("Có thể trùng" in (w["message"] or "") and w["action"] == "create", "PT trùng ngày + số tiền + đối tượng → lưu ý có thể trùng (vẫn nhập)")
    check(sql(f"select count(*) from vouchers where company_id = {cid} and status = 'draft'") == "3", "3 chứng từ chưa ghi sổ")
    call("POST", "/voucher-import?apply=false", files=("x.xlsx", xlsx(["Ngày chứng từ", "Số tiền"], [["01/03/2026", 1]])), expect=400)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from bank_accounts"), sql("select count(*) from partners"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
