import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: mã thống kê trên chứng từ mua / bán / kho (103) — dòng hàng mang mã xuống mọi bút toán (doanh thu, giá vốn, thuế, kho, công nợ),
# tính lại giá xuất kho giữ mã, chi tiết chứng từ trả mã, sổ cái theo mã, nhập Excel chứng từ hàng có cột Mã thống kê, mã đơn vị khác → chặn;
# báo cáo Tổng hợp phát sinh theo mã thống kê dạng cây (mã cha cộng mã con, dòng hạch toán thẳng vào mã cha, nhiều cấp).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state137.json")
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


def imp(kind, content):
    return call("POST", f"/import/{kind}?apply=true&replace=false", files=(f"{kind}.xlsx", content, "application/octet-stream"))


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def tv(t, date, partner, lines, expect=200):
    return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                            "partner_name": None, "partner_address": None, "contact_person": None, "description": f"{t} thu 137",
                                            "header_account": None, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None,
                                            "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
                                            "lines": [{"item_id": st["item"], "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10,
                                                       "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "order_line_id": None,
                                                       **x} for x in lines]}, expect=expect)


def tree(account, to="2026-03-31"):
    return call("GET", f"/reports/account-summary?account={account}&groupBy=stat&from=2026-01-01&to={to}&tree=true")


def led(cid, where):
    return sql(f"select coalesce(sum(debit), 0)||'/'||coalesce(sum(credit), 0) from ledger_entries l left join stat_codes s on s.id = l.stat_code_id "
               f"where l.company_id = {cid} and {where}")


if step == "run":
    cid = call("POST", "/companies", {"code": "T137", "name": "Don vi thu ma thong ke hang", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    code = lambda c, name, parent=None: call("POST", "/stat-codes", {"code": c, "name": name, "parent_id": parent, "is_active": True})["id"]
    kenh = code("KENH", "Kenh ban"); on = code("KENH-ON", "Online", kenh); fb = code("KENH-ON-FB", "Facebook", on); ch = code("KENH-CH", "Cua hang", kenh)
    kv = code("KV", "Khu vuc")
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Khách hàng"], [["NCC01", "Nha cung cap", "x", ""], ["KH01", "Khach le", "", "x"]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["item"] = call("POST", "/items", {"code": "H137", "name": "Hang thu", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True,
                                         "cost_method": "average"})["id"]; save()

    # 1) Mua 10 × 100.000 mã cửa hàng; bán 2 × 200.000 mã Facebook + 3 × 200.000 mã cửa hàng.
    mh = tv("MH", "2026-01-05", pid["NCC01"], [{"quantity": 10, "unit_price": 100_000, "stat_code_id": ch}])["id"]
    check(led(cid, f"l.voucher_id = {mh} and s.code = 'KENH-CH'") == "1100000.00/1100000.00", "hoá đơn mua: hàng + thuế + công nợ đều mang mã cửa hàng (1,1 tr hai bên)")
    hd = tv("HD", "2026-01-10", pid["KH01"], [{"quantity": 2, "unit_price": 200_000, "stat_code_id": fb},
                                             {"quantity": 3, "unit_price": 200_000, "stat_code_id": ch}])["id"]
    check(led(cid, f"l.voucher_id = {hd} and l.account = '5111' and s.code = 'KENH-ON-FB'") == "0.00/400000.00"
          and led(cid, f"l.voucher_id = {hd} and l.account = '5111' and s.code = 'KENH-CH'") == "0.00/600000.00", "doanh thu tách theo mã từng dòng")
    check(led(cid, f"l.voucher_id = {hd} and l.account = '632' and s.code = 'KENH-ON-FB'") == "200000.00/0.00"
          and led(cid, f"l.voucher_id = {hd} and l.account = '632' and s.code = 'KENH-CH'") == "300000.00/0.00", "giá vốn tách theo mã từng dòng")
    check(led(cid, f"l.voucher_id = {hd} and l.stat_code_id is null") == "0/0", "hoá đơn bán: mọi dòng sổ đều có mã")
    d = call("GET", f"/trade-vouchers/{hd}")
    check([l["stat_code_code"] for l in d["lines"]] == ["KENH-ON-FB", "KENH-CH"], "chi tiết hoá đơn trả mã thống kê từng dòng")

    # 2) Sửa giá mua → tính lại giá xuất: giá vốn đổi, vẫn giữ mã.
    m = call("GET", f"/trade-vouchers/{mh}")
    call("PUT", f"/trade-vouchers/{mh}", {**m["header"], "post": True, "lines": [{**l, "unit_price": 120_000} for l in m["lines"]]})
    call("POST", "/inventory/recalc-cost", {"from": "2026-01-01", "to": "2026-03-31"})
    check(led(cid, f"l.voucher_id = {hd} and l.account = '632' and s.code = 'KENH-ON-FB'") == "240000.00/0.00"
          and led(cid, f"l.voucher_id = {hd} and l.account = '632' and s.code = 'KENH-CH'") == "360000.00/0.00", "tính lại giá xuất: giá vốn 240 / 360 nghìn vẫn theo mã")
    check(sql(f"select count(*) from trade_lines t join vouchers v on v.id = t.voucher_id where v.company_id = {cid} and t.stat_code_id is not null") == "3",
          "dòng hàng giữ mã sau khi sửa")

    # 3) Hạch toán thẳng vào mã cha Online (phiếu kế toán 131 / 5111 100.000).
    call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": "2026-01-20", "posting_date": "2026-01-20", "partner_id": None,
                               "description": "x", "currency": "VND", "exchange_rate": 1, "post": True,
                               "lines": [{"debit_account": "131", "credit_account": "5111", "amount": 100_000, "partner_id": pid["KH01"], "stat_code_id": on}]})
    t = tree("5111")
    print("   ", [(r["code"], r["level"], r["is_group"], r["credit"]) for r in t])
    check([(r["code"], r["level"], r["is_group"], r["credit"]) for r in t] ==
          [("KENH", 0, True, 1_100_000), ("KENH-CH", 1, False, 600_000), ("KENH-ON", 1, True, 500_000), ("KENH-ON", 2, False, 100_000),
           ("KENH-ON-FB", 2, False, 400_000)], "cây 5111: KENH 1,1 tr ⊃ cửa hàng 0,6 tr + Online 0,5 tr (thẳng 0,1 tr + Facebook 0,4 tr)")
    check(sum(r["credit"] for r in t if not r["is_group"]) == 1_100_000, "dòng không nhóm cộng đúng tổng 5111")
    flat = {x["code"]: x["credit"] for x in call("GET", "/reports/account-summary?account=5111&groupBy=stat&from=2026-01-01&to=2026-03-31")}
    check(flat == {"KENH-CH": 600_000, "KENH-ON": 100_000, "KENH-ON-FB": 400_000}, "không chọn dạng cây: như cũ (từng mã)")
    t1 = tree("1331")
    check([(r["code"], r["is_group"], r["debit"]) for r in t1] == [("KENH", True, 120_000), ("KENH-CH", False, 120_000)], "1331: chỉ nhánh có phát sinh")

    # 4) Nhập Excel hoá đơn bán có cột Mã thống kê; mã không có → lỗi dòng; mã của đơn vị khác → chặn.
    head = ["Loại chứng từ", "Ngày chứng từ", "Mã đối tượng", "Mã hàng", "Số lượng", "Đơn giá", "Thuế suất GTGT", "Mã thống kê"]
    call("POST", "/trade-import?apply=true&post=true", files=("hd.xlsx", xlsx(head, [["HD", "25/01/2026", "KH01", "H137", 1, 300_000, 10, "KV"]]), "application/octet-stream"))
    check(led(cid, "l.account = '5111' and s.code = 'KV'") == "0.00/300000.00", "nhập Excel: doanh thu 300 nghìn mang mã KV")
    r = call("POST", "/trade-import?apply=false", files=("hd.xlsx", xlsx(head, [["HD", "25/01/2026", "KH01", "H137", 1, 300_000, 10, "KHONG"]]), "application/octet-stream"))
    check("không có mã thống kê" in json.dumps(r, ensure_ascii=False), "nhập Excel mã không có → báo lỗi dòng")
    H["X-Company-Id"] = "1"
    other = call("POST", "/stat-codes", {"code": "T137X", "name": "x", "parent_id": None, "is_active": True})["id"]
    st["other"] = other; save()
    H["X-Company-Id"] = str(cid)
    tv("HD", "2026-01-26", pid["KH01"], [{"quantity": 1, "unit_price": 1_000, "stat_code_id": other}], expect=400)
    used = {x["code"]: x["used"] for x in call("GET", "/stat-codes")}
    check(used["KENH-CH"] == 2 and used["KV"] == 1 and used["KENH-ON"] == 1, f"danh mục đếm số chứng từ dùng mã, cả chứng từ hàng ({used})")
    call("DELETE", f"/stat-codes/{kv}", expect=409)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; delete from audit_log where company_id = {cid}; "
                  f"update stat_codes set parent_id = null where company_id = {cid}; delete from stat_codes where company_id = {cid}; "
                  f"delete from companies where id = {cid}"))
    if st.get("other"):
        print(sql(f"delete from stat_codes where id = {st['other']}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from stat_codes"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
