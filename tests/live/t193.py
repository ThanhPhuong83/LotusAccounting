# Thử live (150): nhập Excel vị trí kho — danh mục vị trí (ghép kho + mã, lỗi kho / trùng), kho bắt buộc ghi vị trí qua Excel danh mục kho, xếp hàng chưa
# xếp vị trí lên vị trí (phiếu điều chuyển theo kho × ngày, thiếu hàng chưa xếp bị chặn), nhập chứng từ hàng từ Excel có cột Vị trí / Vị trí kho nhận.
# Chạy: python -I tests/live/t193.py run | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state193.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
OUT = "C:/temp/uicheck/erp"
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


def xlsx(headers, rows):
    wb = openpyxl.Workbook()
    ws = wb.active
    ws.append(headers)
    for r in rows:
        ws.append(r)
    b = io.BytesIO()
    wb.save(b)
    return b.getvalue()



H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def imp(kind, headers, rows, apply=True):
    return call("POST", f"/import/{kind}?apply={'true' if apply else 'false'}&replace=false",
                files=(f"{kind}.xlsx", xlsx(headers, rows), "application/octet-stream"))


TH = ["Loại chứng từ", "Số chứng từ", "Ngày chứng từ", "Mã đối tượng", "TK công nợ / thanh toán", "Mã hàng", "Mã kho", "Mã kho nhận", "Số lượng", "Đơn giá",
      "Thuế suất GTGT", "Vị trí", "Vị trí kho nhận"]


def timp(rows):
    return call("POST", "/trade-import?apply=true&post=true", files=("ct.xlsx", xlsx(TH, rows), "application/octet-stream"))


if step == "run":
    cid = call("POST", "/companies", {"code": "T193", "name": "Don vi thu nhap Excel vi tri", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    call("POST", "/partners", {"code": "NCC01", "name": "NCC mot", "is_supplier": True, "is_active": True})
    for code in ("A", "B"):
        call("POST", "/items", {"code": code, "name": f"Hang {code}", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"})
    a = int(sql(f"select id from items where company_id = {cid} and code = 'A'"))

    # 1) Danh mục kho qua Excel: thêm KHO2 bắt buộc ghi vị trí.
    r = imp("warehouses", ["Mã kho", "Tên kho", "Bắt buộc ghi vị trí"], [["KHO2", "Kho hai", "x"]])
    check(r["applied"] and r["created"] == 1, "nhập kho KHO2")
    k1 = int(sql(f"select id from warehouses where company_id = {cid} and code = 'KHO1'"))
    check(sql(f"select require_bin from warehouses where company_id = {cid} and code = 'KHO2'") == "t", "KHO2 bắt buộc ghi vị trí")
    sql(f"insert into item_openings(company_id, item_id, warehouse_id, quantity, value) values ({cid}, {a}, {k1}, 10, 1000000)")

    # 2) Danh mục vị trí qua Excel.
    BH = ["Mã kho", "Mã vị trí", "Tên / mô tả"]
    r = imp("warehouse-bins", BH, [["KHO1", "a1", "Ke A1"], ["KHO1", "A2", None], ["KHO2", "B1", "Ke B1"], ["KHO9", "X", None], ["KHO1", "A1", "trung"]])
    errs = [x for x in r["rows"] if x["action"] == "error"]
    check(not r["applied"] and len(errs) == 2 and "KHO9" in errs[0]["message"] and "Trùng với dòng 2" in errs[1]["message"], f"lỗi vị trí: {[e['message'] for e in errs]}")
    r = imp("warehouse-bins", BH, [["KHO1", "a1", "Ke A1"], ["KHO1", "A2", None], ["KHO2", "B1", "Ke B1"]])
    check(r["applied"] and r["created"] == 3, "nhập 3 vị trí (mã viết hoa)")
    r = imp("warehouse-bins", BH, [["KHO1", "A2", "Ke A2"]])
    check(r["updated"] == 1 and sql(f"select name from warehouse_bins where company_id = {cid} and code = 'A2'") == "Ke A2", "cập nhật tên vị trí")

    # 3) Xếp tồn đầu kỳ vào vị trí.
    PH = ["Mã kho", "Mã vị trí", "Mã hàng", "Số lượng", "Ngày"]
    r = imp("bin-placements", PH, [["KHO1", "A1", "A", 6, None], ["KHO1", "A2", "A", 3, None]])
    check(r["applied"] and r["created"] == 2 and r["rows"][0]["message"].startswith("phiếu VT"), f"xếp hàng: {r['rows'][0]['message']}")
    check(sql(f"select count(*) from bin_moves where company_id = {cid} and move_date = '2026-01-01'") == "1", "một phiếu điều chuyển cho kho × ngày")
    r = imp("bin-placements", PH, [["KHO1", "A1", "A", 5, "02/01/2026"]])
    check(not r["applied"] and "thiếu 4" in r["rows"][0]["message"], f"thiếu hàng chưa xếp: {r['rows'][0]['message']}")
    r = imp("bin-placements", PH, [["KHO1", "B1", "A", 1, None], ["KHO1", "A1", "DV", 1, None]])
    check(r["errors"] == 2 and "không có vị trí" in r["rows"][0]["message"], "vị trí kho khác / mặt hàng sai bị chặn")

    # 4) Nhập chứng từ hàng từ Excel có vị trí.
    r = timp([["MH", "MH-X1", "05/01/2026", "NCC01", "331", "B", "KHO2", None, 4, 100000, 10, None, None]])
    check(not r["applied"] and "bắt buộc ghi vị trí" in r["items"][0]["message"], f"kho bắt buộc: {r['items'][0]['message']}")
    r = timp([["MH", "MH-X1", "05/01/2026", "NCC01", "331", "B", "KHO2", None, 4, 100000, 10, "ZZ", None]])
    check(not r["applied"] and "không có vị trí \"ZZ\"" in r["items"][0]["message"], f"vị trí sai: {r['items'][0]['message']}")
    r = timp([["MH", "MH-X1", "05/01/2026", "NCC01", "331", "B", "KHO2", None, 4, 100000, 10, "b1", None],
              ["XK", "XK-X1", "06/01/2026", None, "621", "A", "KHO1", None, 2, None, None, "A1", None],
              ["CK", "CK-X1", "07/01/2026", None, None, "A", "KHO1", "KHO2", 1, None, None, "A2", "B1"]])
    check(r["applied"] and r["vouchers"] == 3, f"nhập 3 chứng từ có vị trí ({[x['message'] for x in r['items'] if x['message']]})")
    rows = call("GET", "/reports/bin-stock?date=2026-12-31")
    got = sorted((x["warehouse_code"], x["bin_code"] or "-", x["item_code"], float(x["quantity"])) for x in rows)
    want = sorted([("KHO1", "-", "A", 1.0), ("KHO1", "A1", "A", 4.0), ("KHO1", "A2", "A", 2.0), ("KHO2", "B1", "A", 1.0), ("KHO2", "B1", "B", 4.0)])
    check(got == want, f"tồn theo vị trí sau nhập Excel {got}")
    tpl = call("GET", "/trade-import/template", raw=True)
    wb = openpyxl.load_workbook(io.BytesIO(tpl))
    hdr = [c.value for c in wb.active[1]]
    check("Vị trí" in hdr and "Vị trí kho nhận" in hdr, "tệp mẫu có cột vị trí")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from bin_moves where company_id = {cid}; delete from item_openings where company_id = {cid}; "
                  f"delete from warehouse_bins where company_id = {cid}; delete from items where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
