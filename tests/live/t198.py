# Thử live (serial): nhập serial từ Excel — tồn kho đầu kỳ (cột Danh sách serial: ghi mới / giữ / thay, lỗi theo dòng) và chứng từ hàng (cột Serial:
# nhập, bán, chuyển kho, trả lại; ghi sổ thiếu serial bị chặn như trên màn hình; hàng đích danh chia lô thì serial chia theo thứ tự).
# Chạy: python -I tests/live/t198.py run | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state198.json")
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


OH = ["Mã hàng", "Mã kho", "Số lượng", "Giá trị", "Danh sách serial"]
TH = ["Loại chứng từ", "Số chứng từ", "Ngày chứng từ", "Mã đối tượng", "Mã hàng", "Mã kho", "Mã kho nhận", "Số lượng", "Đơn giá", "Thuế suất GTGT",
      "Chứng từ gốc", "Serial"]


def timp(rows, post=True):
    return call("POST", f"/trade-import?apply=true&post={'true' if post else 'false'}", files=("ct.xlsx", xlsx(TH, rows), "application/octet-stream"))


def errs(r):
    return [x["message"] for x in r.get("items", r.get("rows", [])) if x["action"] == "error"]


def status(item):
    return {x["serial_no"]: (x["status"], x["warehouse_code"]) for x in call("GET", f"/serials?itemId={item}")}


if step == "run":
    cid = call("POST", "/companies", {"code": "T198", "name": "Don vi thu nhap serial Excel", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    call("POST", "/partners", {"code": "KH01", "name": "Khach mot", "is_customer": True, "is_active": True})
    call("POST", "/partners", {"code": "NCC01", "name": "NCC mot", "is_supplier": True, "is_active": True})
    k1 = sql(f"select code from warehouses where company_id = {cid} order by id limit 1")
    call("POST", "/warehouses", {"code": "KHO2", "name": "Kho phu", "address": None, "keeper": None, "inventory_account": None, "partner_id": None, "is_active": True})
    base = {"unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"}
    may = call("POST", "/items", dict(base, code="MAY", name="May tinh", track_serial=True, warranty_months=12))["id"]
    sp = call("POST", "/items", dict(base, code="SP", name="May dich danh", track_serial=True, cost_method="specific"))["id"]
    call("POST", "/items", dict(base, code="CAP", name="Cap sac"))

    # 1) Tồn đầu kỳ từ Excel có serial: lỗi (hàng không theo dõi serial, nhiều serial hơn số lượng, trùng) → không ghi gì.
    r = imp("item-openings", OH, [["MAY", k1, 2, 20_000_000, "S001, S002"], ["CAP", k1, 5, 500_000, "C1"], ["MAY", "KHO2", 1, 10_000_000, "S101;S102"],
                                  ["SP", k1, 2, 2_000_000, "P0\nP0"]])
    e = errs(r)
    check(not r["applied"] and len(e) == 3 and "không theo dõi serial" in e[0] and "nhiều hơn số lượng" in e[1] and "ghi trùng" in e[2], f"lỗi tồn đầu kỳ: {e}")
    check(sql(f"select count(*) from serials where company_id = {cid}") == "0", "lỗi → chưa ghi serial nào")
    r = imp("item-openings", OH, [["MAY", k1, 2, 20_000_000, "S001, S002"], ["MAY", "KHO2", 1, 10_000_000, "S101"], ["CAP", k1, 5, 500_000, None]])
    check(r["applied"] and not errs(r), "nhập tồn đầu kỳ có serial")
    check(status(may) == {"S001": ("in_stock", k1), "S002": ("in_stock", k1), "S101": ("in_stock", "KHO2")}, f"serial đầu kỳ: {status(may)}")
    # Nhập lại không ghi serial → giữ serial cũ; giảm số lượng dưới số serial → lỗi; ghi lại serial → thay.
    r = imp("item-openings", OH, [["MAY", k1, 2, 21_000_000, None]])
    check(r["applied"] and len(status(may)) == 3, "trống cột serial: giữ serial đã khai")
    r = imp("item-openings", OH, [["MAY", k1, 1, 10_000_000, None]])
    check(not r["applied"] and "Đã khai 2 serial" in errs(r)[0], f"giảm số lượng dưới số serial: {errs(r)}")
    r = imp("item-openings", OH, [["MAY", k1, 2, 20_000_000, "S001, S003"]])
    check(r["applied"] and set(status(may)) == {"S001", "S003", "S101"}, f"ghi lại serial: thay ({sorted(status(may))})")
    imp("item-openings", OH, [["MAY", k1, 2, 20_000_000, "S001, S002"]])

    # 2) Chứng từ hàng từ Excel: ghi sổ thiếu serial bị chặn (trước đây lọt), serial nhập mới / bán / chuyển kho / trả lại.
    r = timp([["MH", "MH01", "05/03/2026", "NCC01", "MAY", k1, None, 2, 9_000_000, 10, None, "S004"]])
    check(not r["applied"] and "Dòng 2" in errs(r)[0] and "cần ghi đủ 2 serial" in errs(r)[0], f"thiếu serial khi ghi sổ: {errs(r)}")
    r = timp([["MH", "MH01", "05/03/2026", "NCC01", "MAY", k1, None, 2, 9_000_000, 10, None, None]])
    check(not r["applied"] and "cần ghi đủ 2 serial" in errs(r)[0], "không ghi serial cũng bị chặn")
    r = timp([["MH", "MH01", "05/03/2026", "NCC01", "MAY", k1, None, 1, 9_000_000, 10, None, "S004, S005"]])
    check(not r["applied"] and "nhiều hơn số lượng" in errs(r)[0], "nhiều serial hơn số lượng")
    r = timp([["MH", "MH01", "05/03/2026", "NCC01", "MAY", k1, None, 2, 9_000_000, 10, None, "S001; S004"]])
    check(not r["applied"] and "S001" in errs(r)[0], f"nhập lại serial đang tồn: {errs(r)}")
    r = timp([["MH", "MH01", "05/03/2026", "NCC01", "MAY", k1, None, 3, 9_000_000, 10, None, "S004\nS005\nS006"],
              ["MH", "MH01", "05/03/2026", "NCC01", "CAP", k1, None, 10, 50_000, 10, None, None],
              ["HD", "HD01", "10/03/2026", "KH01", "MAY", k1, None, 2, 15_000_000, 10, None, "S001, S004"],
              ["CK", "CK01", "11/03/2026", None, "MAY", k1, "KHO2", 1, None, None, None, "S005"],
              ["TL", "TL01", "20/03/2026", None, "MAY", k1, None, 1, None, None, "HD01", "S004"]])
    check(r["applied"] and r["vouchers"] == 4, f"nhập 4 chứng từ có serial ({errs(r)})")
    s = status(may)
    check(s["S001"][0] == "sold" and s["S004"] == ("in_stock", k1) and s["S005"] == ("in_stock", "KHO2") and s["S006"] == ("in_stock", k1),
          f"tình trạng serial sau nhập: {s}")
    hd = int(sql(f"select id from vouchers where company_id = {cid} and voucher_no = 'HD01'"))
    hl = call("GET", f"/trade-vouchers/{hd}")["lines"]
    check(sorted(hl[0]["serials"]) == ["S001", "S004"], "hoá đơn HD01 mang serial (bảo hành)")
    r = timp([["HD", "HD02", "25/03/2026", "KH01", "MAY", k1, None, 1, 15_000_000, 10, None, "S001"]])
    check(not r["applied"] and "S001" in errs(r)[0], f"bán serial đã bán: {errs(r)}")
    # Chưa ghi sổ: thiếu serial vẫn lưu được (bổ sung trên màn hình rồi ghi sổ).
    r = timp([["XK", "XK01", "26/03/2026", None, "MAY", k1, None, 1, None, None, None, None]], post=False)
    check(r["applied"], "lưu chưa ghi sổ không cần serial")

    # 3) Hàng đích danh: một dòng Excel chia nhiều lô → serial chia theo thứ tự cho từng lô.
    r = timp([["MH", "MH11", "01/04/2026", "NCC01", "SP", k1, None, 2, 1_000_000, 10, None, "P1,P2"],
              ["MH", "MH12", "02/04/2026", "NCC01", "SP", k1, None, 2, 1_200_000, 10, None, "P3,P4"],
              ["HD", "HD11", "10/04/2026", "KH01", "SP", k1, None, 3, 2_000_000, 10, None, "P1,P2,P3"]])
    check(r["applied"], f"hàng đích danh có serial ({errs(r)})")
    h11 = int(sql(f"select id from vouchers where company_id = {cid} and voucher_no = 'HD11'"))
    ls = call("GET", f"/trade-vouchers/{h11}")["lines"]
    check(len(ls) == 2 and sorted(ls[0]["serials"]) == ["P1", "P2"] and ls[1]["serials"] == ["P3"] and float(ls[1]["quantity"]) == 1,
          f"chia 2 lô: {[(l['quantity'], l['serials']) for l in ls]}")
    check(status(sp)["P4"][0] == "in_stock" and status(sp)["P3"][0] == "sold", "P4 còn tồn")
    tpl = openpyxl.load_workbook(io.BytesIO(call("GET", "/trade-import/template", raw=True))).active
    check("Serial" in [c.value for c in tpl[1]], "tệp mẫu nhập chứng từ có cột Serial")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from item_openings where company_id = {cid}; delete from serials where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
