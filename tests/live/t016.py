import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state016.json")
PSQL = r"C:\Program Files\PostgreSQL\17\bin\psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, raw=False, files=None):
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
    txt = "" if raw and code < 400 else out.decode("utf-8", "replace")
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


def xlsx(headers, rows, text_cols=()):
    wb = openpyxl.Workbook()
    ws = wb.active
    ws.append(headers)
    for r in rows:
        ws.append(r)
    b = io.BytesIO()
    wb.save(b)
    return b.getvalue()


def imp(kind, content, apply, replace=False, expect=200):
    return call("POST", f"/import/{kind}?apply={'true' if apply else 'false'}&replace={'true' if replace else 'false'}", files=(f"{kind}.xlsx", content), expect=expect)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]

if step == "run":
    cid = call("POST", "/companies", {"code": "T016", "name": "Don vi thu nhap Excel", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    tpl = call("GET", "/import/items/template", raw=True)
    check(tpl[:2] == b"PK", "tải tệp mẫu mặt hàng")

    # ---- Đối tượng
    p_head = ["Mã đối tượng", "Tên đối tượng", "Mã số thuế", "Khách hàng", "Nhà cung cấp", "Nhân viên", "Điện thoại"]
    bad = xlsx(p_head, [["KH01", "Công ty A", "0101234567", "x", "", "", "0901"], ["NCC01", "Công ty B", "", "", "x", "", ""],
                        ["NV01", "Nguyễn Văn C", "", "", "", "x", ""], ["X9", "Thiếu vai trò", "", "", "", "", ""], ["KH01", "Trùng", "", "x", "", "", ""]])
    r = imp("partners", bad, False)
    check(r["errors"] == 2 and r["created"] == 3, f"kiểm tra đối tượng: {r['created']} mới, {r['errors']} lỗi")
    r = imp("partners", bad, True)
    check(not r["applied"] and sql(f"select count(*) from partners where company_id = {cid}") == "0", "có lỗi thì không ghi dòng nào")
    good = xlsx(p_head, [["KH01", "Công ty A", "0101234567", "x", "", "", "0901"], ["NCC01", "Công ty B", "", "", "x", "", ""],
                         ["NV01", "Nguyễn Văn C", "", "", "", "x", ""]])
    r = imp("partners", good, True)
    check(r["applied"] and r["created"] == 3, "nhập 3 đối tượng")
    upd = xlsx(["Mã đối tượng", "Điện thoại", "Tên đối tượng"], [["KH01", "0909999", ""]])
    r = imp("partners", upd, True)
    check(r["updated"] == 1, "cập nhật theo mã")
    check(sql(f"select name||'|'||phone||'|'||is_customer from partners where company_id = {cid} and code = 'KH01'") == "Công ty A|0909999|true",
          "ô trống / cột không có giữ nguyên giá trị cũ")

    # ---- Kho, mặt hàng, TK ngân hàng
    r = imp("warehouses", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho chính"], ["K2", "Kho vật tư"]]), True)
    check(r["created"] == 2, "nhập kho")
    items = xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Mã nhóm hàng", "Giá bán", "Tính giá xuất", "Thuế suất GTGT"],
                 [["H01", "Hàng A", "Cái", "Hàng hoá", "NHOM1", "1.500.000", "Nhập trước xuất trước", 10],
                  ["VT01", "Vật tư B", "Kg", "Nguyên vật liệu", "NHOM2", 25000.5, "", 8],
                  ["DV01", "Dịch vụ C", "Lần", "dịch vụ", "", "", "", 10],
                  ["X1", "Loại sai", "Cái", "xe máy", "", "", "", ""]])
    r = imp("items", items, False)
    check(r["errors"] == 1 and "Loại" in [x for x in r["rows"] if x["action"] == "error"][0]["message"], "loại hàng sai bị báo lỗi")
    items_ok = xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Mã nhóm hàng", "Giá bán", "Tính giá xuất", "Thuế suất GTGT"],
                    [["H01", "Hàng A", "Cái", "Hàng hoá", "NHOM1", "1.500.000", "Nhập trước xuất trước", 10],
                     ["VT01", "Vật tư B", "Kg", "Nguyên vật liệu", "NHOM2", 25000.5, "", 8],
                     ["DV01", "Dịch vụ C", "Lần", "dịch vụ", "", "", "", 10]])
    r = imp("items", items_ok, True)
    check(r["created"] == 3, "nhập 3 mặt hàng")
    check(sql(f"select item_type||'|'||cost_method||'|'||sale_price||'|'||coalesce(g.code,'-') from items i left join item_groups g on g.id = i.group_id where i.company_id = {cid} and i.code = 'H01'")
          == "goods|fifo|1500000.00|NHOM1", "loại / tính giá / giá chữ kiểu Việt / tự tạo nhóm")
    check(sql(f"select sale_price from items where company_id = {cid} and code = 'VT01'") == "25000.50", "ô số giữ nguyên số lẻ")
    r = imp("bank-accounts", xlsx(["Mã", "Số tài khoản", "Ngân hàng", "TK kế toán"], [["NH01", "0011001234567", "Vietcombank", "1121"], ["NH02", "123", "ACB", "111"]]), False)
    check(r["errors"] == 1, "TK ngân hàng phải là 112x")

    # ---- Số dư đầu kỳ
    ob_head = ["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"]
    ob = [["1111", "", 100_000_000, ""], ["1121", "", "200.000.000", ""], ["131", "KH01", 50_000_000, ""], ["331", "NCC01", "", 30_000_000],
          ["1561", "", 15_000_000, ""], ["152", "", 5_000_000, ""], ["4111", "", "", 340_000_000]]
    r = imp("opening-balances", xlsx(ob_head, ob + [["131", "", 1000, ""], ["11", "", 5, ""], ["9999", "", 1, ""]]), False)
    check(r["errors"] == 3 and r["created"] == 7, f"số dư: 7 đúng, 3 lỗi ({r['errors']})")
    for x in r["rows"]:
        if x["action"] == "error": print("   ", x["key"], "→", x["message"])
    r = imp("opening-balances", xlsx(ob_head, ob), True)
    check(r["applied"] and r["created"] == 7, "nhập số dư đầu kỳ")

    # ---- Tồn kho đầu kỳ
    io_head = ["Mã hàng", "Mã kho", "Số lượng", "Giá trị", "Đơn giá"]
    r = imp("item-openings", xlsx(io_head, [["H01", "K1", 10, 15_000_000, ""], ["VT01", "K2", 100, "", 50_000], ["DV01", "K1", 1, 1, ""]]), False)
    check(r["errors"] == 1, "dịch vụ không có tồn kho")
    r = imp("item-openings", xlsx(io_head, [["H01", "K1", 10, 15_000_000, ""], ["VT01", "K2", 100, "", 50_000]]), True)
    check(r["applied"] and r["created"] == 2, "nhập tồn kho đầu kỳ (giá trị = SL × đơn giá)")

    c = call("GET", "/import/opening-check")
    print({k: c[k] for k in ("debit", "credit", "balanced")}, c["stock"])
    check(c["balanced"] and c["debit"] == 370_000_000, "tổng dư Nợ = tổng dư Có")
    check(all(s["matched"] for s in c["stock"]) and len(c["stock"]) == 2, "tồn kho khớp số dư 1561, 152")

    # ---- Thay toàn bộ: nhập lại ít dòng hơn → dòng cũ bị bỏ
    r = imp("item-openings", xlsx(io_head, [["H01", "K1", 8, 12_000_000, ""]]), True, replace=True)
    check(r["applied"] and sql(f"select count(*)||'/'||sum(quantity) from item_openings where company_id = {cid}") == "1/8.000", "thay toàn bộ tồn kho đầu kỳ")
    c = call("GET", "/import/opening-check")
    check(not all(s["matched"] for s in c["stock"]), "đối chiếu báo lệch sau khi đổi tồn kho")
    tb = call("GET", "/reports/trial-balance?from=2026-01-01&to=2026-01-31", expect=(200, 404))
    if isinstance(tb, dict) and "rows" in tb:
        print("CĐPS dòng:", len(tb["rows"]))

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select count(*) from partners"), sql("select count(*) from opening_balances"))
    os.remove(SP)
