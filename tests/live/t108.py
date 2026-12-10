import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live ERP-TRADE-IMPORT-COST: nhập hoá đơn mua từ Excel có dòng chi phí mua (TK Có riêng) phân bổ vào giá kho.
# (Phần trợ giúp chép từ t062.)
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state108.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-v", "ON_ERROR_STOP=1", "-Atc", q],
                       capture_output=True, text=True, encoding="utf-8")
    if r.returncode != 0:
        print("BAD sql:", q, r.stderr.strip()); save(); sys.exit(1)
    return r.stdout.strip()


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

HX = HD + ["Loại tiền", "Tỷ giá", "Chi phí mua (VND)", "TK Có chi phí", "Đối tượng chi phí", "Phân bổ chi phí"]


def goods(no, date, partner, inv, header, item, qty, price, vat, desc, cur="", rate="", method=""):
    return ["MH", no, date, partner, "C26TVV" if inv else "", inv, date if inv else "", header, item, "", qty, price, "", vat, desc, cur, rate, "", "", "", method]


def cost(no, date, amount, account, partner="", desc="Chi phi", method="", t="MH", item="", qty=""):
    return [t, no, date, "", "", "", "", "", item, "", qty, "", "", "", desc, "", "", amount, account, partner, method]


if step == "run":
    cid = call("POST", "/companies", {"code": "T108", "name": "Don vi thu nhap hoa don mua co chi phi", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp"], [["KH01", "Cong ty A", "x", ""], ["NCC01", "Nha cung cap B", "", "x"],
                                                                                         ["VC01", "Van tai C", "", "x"]]))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], [["H01", "Hang 1", "Cái", "Hàng hoá", 10], ["H02", "Hang 2", "Cái", "Hàng hoá", 10]]))
    vc = int(sql(f"select id from partners where company_id = {cid} and code = 'VC01'"))

    # Tệp mẫu: 4 cột chi phí, có dòng ví dụ chi phí mua.
    code, data = raw_get("/trade-import/template")
    wb = openpyxl.load_workbook(io.BytesIO(data))
    hdr = [c.value for c in wb.worksheets[0][1]]
    check(all(h in hdr for h in HX[-4:]) and wb.worksheets[0].max_row == 11, f"tệp mẫu: cột chi phí mua + dòng ví dụ ({wb.worksheets[0].max_row} dòng)")

    # 1) Hoá đơn VND: dòng chi phí đứng trước dòng hàng, hai chi phí (tiền mặt, nợ đơn vị vận chuyển), phân bổ theo giá trị (để trống).
    #    Hoá đơn USD: chi phí VND, phân bổ theo số lượng.
    good = xlsx(HX, [
        cost("M1", "05/03/2026", 300_000, "1111", desc="Boc xep"),
        goods("M1", "05/03/2026", "NCC01", "101", "331", "H01", 10, 100_000, 10, "Mua hang co chi phi"),
        goods("M1", "05/03/2026", "NCC01", "101", "331", "H02", 30, 100_000, 10, ""),
        cost("M1", "05/03/2026", 600_000, "331", "VC01", desc="Van chuyen"),
        goods("M2", "06/03/2026", "NCC01", "102", "331", "H01", 4, 10, 0, "Nhap khau", cur="USD", rate=25_000, method="số lượng"),
        goods("M2", "06/03/2026", "NCC01", "102", "331", "H02", 6, 10, 0, "", cur="USD", rate=25_000),
        cost("M2", "06/03/2026", 200_000, "1111", desc="Phi kho bai"),
    ])
    r = ti(good, False)
    check(r["errors"] == 0 and r["vouchers"] == 2 and not r["applied"], f"kiểm tra: 2 hoá đơn, không lỗi ({[i['message'] for i in r['items'] if i['message']]})")
    m1 = next(i for i in r["items"] if i["voucher_no"] == "M1")
    check(m1["rows"] == "2–5" and m1["lines"] == 2 and m1["description"] == "Mua hang co chi phi" and m1["amount"] == 4_400_000,
          f"M1: dòng 2–5, 2 dòng hàng, diễn giải theo dòng hàng, tổng tiền hàng + thuế 4.400.000 ({m1})")
    r = ti(good, True)
    check(r["applied"] and r["posted"] and r["vouchers"] == 2, "nhập + ghi sổ")
    v1 = int(sql(f"select id from vouchers where company_id = {cid} and voucher_no = 'M1'"))
    v2 = int(sql(f"select id from vouchers where company_id = {cid} and voucher_no = 'M2'"))
    check(sql(f"select string_agg(line_no||':'||account||':'||coalesce(partner_id::text, '-')||':'||amount::bigint||':'||coalesce(description, ''), ' ' order by line_no) "
              f"from trade_costs where voucher_id = {v1}") == f"1:1111:-:300000:Boc xep 2:331:{vc}:600000:Van chuyen",
          "M1: 2 chi phí mua đúng thứ tự, TK Có, đối tượng, diễn giải")
    check(sql(f"select cost_method from vouchers where id = {v1}") == "value" and sql(f"select cost_method from vouchers where id = {v2}") == "quantity",
          "cách phân bổ: trống = giá trị; M2 theo số lượng")
    # Theo giá trị: 900.000 chia 1.000.000 / 3.000.000 → 225.000 / 675.000. Theo số lượng: 200.000 chia 4 / 6 → 80.000 / 120.000.
    check(sql(f"select string_agg(extra_cost::bigint||'/'||cost_amount::bigint, ' ' order by line_no) from trade_lines where voucher_id = {v1}") == "225000/1225000 675000/3675000",
          f"M1 phân bổ theo giá trị ({sql(f'select string_agg(extra_cost::bigint||chr(47)||cost_amount::bigint, chr(32) order by line_no) from trade_lines where voucher_id = {v1}')})")
    check(sql(f"select string_agg(extra_cost::bigint||'/'||cost_amount::bigint, ' ' order by line_no) from trade_lines where voucher_id = {v2}") == "80000/1080000 120000/1620000",
          "M2 (USD) phân bổ chi phí VND theo số lượng")
    check(sql(f"select sum(credit)::bigint from ledger_entries where company_id = {cid} and account = '1111'") == "500000"
          and sql(f"select sum(credit)::bigint from ledger_entries where voucher_id = {v1} and account = '331' and partner_id = {vc}") == "600000",
          "sổ cái: Có 1111 500.000, Có 331 đơn vị vận chuyển 600.000")
    check(sql(f"select sum(debit - credit)::bigint from ledger_entries where company_id = {cid} and account = '1561'") == "7600000",
          "giá kho 1561 = M1 4.000.000 + 900.000 chi phí, M2 2.500.000 (100 USD × 25.000) + 200.000 chi phí = 7.600.000")

    # 2) Lỗi: chi phí trên hoá đơn bán, thiếu TK Có, đối tượng chi phí không có, dòng chi phí có mã hàng, số lẻ, 331 không đối tượng.
    bad = xlsx(HX, [
        ["HD", "B1", "07/03/2026", "KH01", "", "", "", "", "H01", "", 1, 200_000, "", 10, "Ban", "", "", "", "", "", ""],
        cost("B1", "07/03/2026", 100_000, "1111", t="HD"),
        goods("B2", "07/03/2026", "NCC01", "", "331", "H01", 1, 100_000, 10, "x"),
        cost("B2", "07/03/2026", 100_000, ""),
        goods("B3", "07/03/2026", "NCC01", "", "331", "H01", 1, 100_000, 10, "x"),
        cost("B3", "07/03/2026", 100_000, "331", "VC99"),
        cost("B4", "07/03/2026", 100_000, "1111", item="H01", qty=1),
        goods("B5", "07/03/2026", "NCC01", "", "331", "H01", 1, 100_000, 10, "x"),
        cost("B5", "07/03/2026", 1500.5, "1111"),
        goods("B6", "07/03/2026", "NCC01", "", "331", "H01", 1, 100_000, 10, "x"),
        cost("B6", "07/03/2026", 100_000, "331"),

        goods("B7", "07/03/2026", "NCC01", "", "331", "H01", 1, 100_000, 10, "x"),
        goods("B7", "07/03/2026", "NCC01", "", "331", "H02", 1, 100_000, 10, "x"),
        cost("B7", "07/03/2026", 100_000, "9999"),
        goods("B8", "07/03/2026", "NCC01", "", "331", "H01", 1, 100_000, 10, "x"),
        cost("B8", "07/03/2026", 100_000, "111"),
    ])
    r = ti(bad, False)
    msg = {i["rows"]: i["message"] or "" for i in r["items"]}
    print(msg)
    check("chỉ ghi trên hoá đơn mua" in msg.get("2–3", ""), "chi phí trên hoá đơn bán: lỗi")
    check("cần TK Có chi phí" in msg.get("4–5", ""), "thiếu TK Có chi phí: lỗi")
    check("Dòng 7: không có đối tượng chi phí mã \"VC99\"" in msg.get("6–7", ""), "đối tượng chi phí không có: lỗi đúng dòng")
    check("bỏ trống Mã hàng" in msg.get("8", ""), "dòng chi phí có mã hàng: lỗi")
    check(any("không có số lẻ" in m for m in msg.values()), "chi phí có số lẻ: lỗi")
    check(msg.get("11–12") == "" and msg.get("9") == "", "331 không ghi đối tượng chi phí: hợp lệ (lấy nhà cung cấp của hoá đơn, như lập tay)")
    check(msg.get("13–15", "").startswith("Dòng 15: TK Có chi phí 9999 không có"), "TK Có chi phí không có: lỗi chỉ đúng dòng Excel (không theo dòng bút toán)")
    check("Dòng 17: TK Có chi phí 111 là tài khoản tổng hợp" in msg.get("16–17", ""), "TK Có chi phí tổng hợp: lỗi")
    check(r["errors"] == 7 and not r["applied"], f"7 chứng từ lỗi, không nhập ({r['errors']})")
    # 3) Nhập riêng hoá đơn có chi phí 331 trống đối tượng → công nợ chi phí ghi cho nhà cung cấp của hoá đơn.
    r = ti(xlsx(HX, [goods("B6", "07/03/2026", "NCC01", "103", "331", "H01", 1, 100_000, 10, "x"), cost("B6", "07/03/2026", 50_000, "331", desc="Cuoc giao hang")]), True)
    check(r["applied"] and r["errors"] == 0, "nhập hoá đơn có chi phí 331 không ghi đối tượng")
    ncc = int(sql(f"select id from partners where company_id = {cid} and code = 'NCC01'"))
    check(sql(f"select sum(credit)::bigint from ledger_entries where voucher_id = (select id from vouchers where company_id = {cid} and voucher_no = 'B6') "
              f"and account = '331' and partner_id = {ncc}") == "160000", "Có 331 nhà cung cấp hoá đơn = 110.000 hàng + thuế + 50.000 chi phí")
    print("XONG")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
