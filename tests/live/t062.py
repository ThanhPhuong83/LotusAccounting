import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state062.json")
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


def raw_get(path):
    req = urllib.request.Request(B + path, headers=H)
    with urllib.request.urlopen(req) as r:
        return r.status, r.read()


HD = ["Loại chứng từ", "Số chứng từ", "Ngày chứng từ", "Mã đối tượng", "Ký hiệu hoá đơn", "Số hoá đơn", "Ngày hoá đơn", "TK công nợ / thanh toán",
      "Mã hàng", "Mã kho", "Số lượng", "Đơn giá", "Tỷ lệ chiết khấu (%)", "Thuế suất GTGT", "Diễn giải"]


def ti(content, apply, post=True, expect=200):
    return call("POST", f"/trade-import?apply={'true' if apply else 'false'}&post={'true' if post else 'false'}", files=("hd.xlsx", content), expect=expect)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]

if step == "run":
    cid = call("POST", "/companies", {"code": "T062", "name": "Don vi thu nhap hoa don Excel", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp"], [["KH01", "Cong ty A", "x", ""], ["NCC01", "Nha cung cap B", "", "x"]]))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], [["H01", "Hang 1", "Cái", "Hàng hoá", 10], ["H02", "Hang 2", "Cái", "Hàng hoá", 10],
                                                                                    ["VT01", "Vat tu", "Kg", "Nguyên vật liệu", 8], ["TP01", "Thanh pham", "Cái", "Thành phẩm", 10],
                                                                                    ["DV01", "Van chuyen", "Lần", "Dịch vụ", 10]]))
    nwh = int(sql(f"select count(*) from warehouses where company_id = {cid}"))
    code, data = raw_get("/trade-import/template")
    check(code == 200 and data[:2] == b"PK", f"tải tệp mẫu (đơn vị có {nwh} kho)")

    good = xlsx(HD, [
        ["MH", "", "02/03/2026", "NCC01", "C26TBB", "1234", "01/03/2026", "", "H01", "", 50, 100_000, "", 10, "Mua hang dot 1"],
        ["MH", "", "02/03/2026", "NCC01", "C26TBB", "1235", "01/03/2026", "1111", "VT01", "", 200, 25_000, "", 8, "Mua vat tu tra tien mat"],
        ["NK", "", "03/03/2026", "", "", "", "", "", "TP01", "", 20, 300_000, "", "", "Nhap kho thanh pham"],
        ["HD", "BAN-01", "05/03/2026", "KH01", "C26TAA", "15", "", "", "H01", "", 10, 150_000, "", 10, "Ban theo don 7"],
        ["HD", "BAN-01", "05/03/2026", "KH01", "C26TAA", "15", "", "", "TP01", "", 5, 400_000, 5, 10, ""],
        ["HD", "BAN-01", "05/03/2026", "KH01", "C26TAA", "15", "", "", "DV01", "", 1, 200_000, "", 10, "Phi van chuyen"],
        ["XK", "", "06/03/2026", "", "", "", "", "621", "VT01", "", 40, "", "", "", "Xuat vat tu san xuat"],
        ["Bán hàng", "", "07/03/2026", "", "", "", "", "1111", "H01", "", 2, 160_000, "", 10, "Ban le thu tien ngay"],
    ])
    r = ti(good, False)
    check((r["errors"], r["vouchers"], r["rows"]) == (0, 6, 8), "kiểm tra: 8 dòng → 6 chứng từ, không lỗi")
    check(sql(f"select count(*) from vouchers where company_id = {cid}") == "0", "kiểm tra không ghi gì")
    I = {i["rows"]: i for i in r["items"]}
    check(I["5–7"]["lines"] == 3 and I["5–7"]["amount"] == 1_500_000 + 1_900_000 + 200_000 + 360_000, f"HĐ BAN-01: 3 dòng, tổng có thuế {I['5–7']['amount']:,}")
    r = ti(good, True)
    check(r["applied"] and r["posted"], "nhập + ghi sổ 6 chứng từ")
    check(sql(f"select string_agg(voucher_type||':'||status, ',' order by voucher_type) from vouchers where company_id = {cid}") == "HD:posted,HD:posted,MH:posted,MH:posted,NK:posted,XK:posted",
          "đủ 2 HD, 2 MH, 1 NK, 1 XK đã ghi sổ")
    check(sql(f"select invoice_series||'-'||invoice_no||' '||invoice_date||' '||total_vat::bigint from vouchers where company_id = {cid} and voucher_no = 'BAN-01'") == "C26TAA-15 2026-03-05 360000",
          "HĐ BAN-01: ký hiệu, số, ngày HĐ = ngày chứng từ, thuế 360.000")
    check(sql(f"select sum(qty_in - qty_out)::int from stock_entries s join items i on i.id = s.item_id where s.company_id = {cid} and i.code = 'VT01'") == "160", "vật tư: nhập 200, xuất 40 → còn 160")
    check(sql(f"select sum(debit - credit)::bigint from ledger_entries where company_id = {cid} and account = '1111'") == str(352_000 - 5_400_000), "1111: thu bán lẻ 352.000 − trả mua 5,4 tr")
    check(sql(f"select l.cost_amount::bigint from trade_lines l join vouchers v on v.id = l.voucher_id where v.company_id = {cid} and v.voucher_type = 'XK'") == "1000000",
          "phiếu xuất vật tư tự tính giá vốn 40 × 25.000")

    bad = xlsx(HD, [
        ["MH", "", "10/03/2026", "NCC01", "C26TBB", "1234", "", "", "H02", "", 1, 1000, "", 10, "Trung hoa don"],
        ["HD", "", "10/03/2026", "", "", "", "", "", "H01", "", 1, 1000, "", 10, "Thieu khach"],
        ["HD", "", "10/03/2026", "KH01", "", "", "", "", "KHONGCO", "", 1, 1000, "", 10, "Hang la"],
        ["MH", "", "10/03/2026", "NCC01", "", "", "", "", "H02", "", 1, "", "", 10, "Thieu gia"],
        ["XK", "", "10/03/2026", "", "", "", "", "621", "H02", "", 5, "", "", "", "Xuat qua ton"],
        ["HD", "BAN-01", "10/03/2026", "KH01", "", "", "", "", "H01", "", 1, 1000, "", 10, "Trung so"],
        ["HD", "", "10/03/2026", "KH01", "", "", "", "", "H01", "", 0, 1000, "", 10, "SL 0"],
        ["NK", "", "10/03/2026", "", "", "", "", "", "H02", "K9", 1, 1000, "", "", "Kho la"],
        ["HD", "", "11/03/2026", "KH01", "", "", "", "", "H01", "", 1, 200_000, "", 10, "Dong dung"],
    ])
    r = ti(bad, True)
    check(not r["applied"] and r["errors"] == 8 and r["vouchers"] == 1, f"tệp lỗi: 8 lỗi, 1 hợp lệ, không ghi gì ({r['errors']} lỗi)")
    M = {i["rows"]: i["message"] or "" for i in r["items"]}
    for row, frag in [("2", "đã nhập ở chứng từ"), ("3", "cần mã đối tượng"), ("4", "không có mặt hàng mã"), ("5", "cần đơn giá"), ("6", "không đủ"),
                      ("7", "đã có trong phần mềm"), ("8", "lớn hơn 0"), ("9", "không có kho mã")]:
        check(frag in M[row], f"dòng {row}: {M[row][:100]}")
    check(sql(f"select count(*) from vouchers where company_id = {cid}") == "6", "không thêm chứng từ")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"), sql("select count(*) from items"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
