import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state065.json")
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


import pypdf

H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def vou(vtype, date, header, contra, amount, desc, currency="VND", rate=1, post=True):
    line = {"debit_account": None if vtype == "PT" else contra, "credit_account": contra if vtype == "PT" else None, "amount": amount,
            "description": desc, "partner_id": None, "job_id": None}
    return call("POST", "/vouchers", {"voucher_type": vtype, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
                                      "partner_address": None, "contact_person": "Nguoi nop", "description": desc, "currency": currency, "exchange_rate": rate,
                                      "bank_account_id": None, "header_account": header, "attachments_count": 0, "post": post, "lines": [line]})


def body(account, denoms, currency=None, rate=None, date="2026-12-08"):
    return {"count_date": date, "count_time": "16:30", "account": account, "currency": currency, "rate": rate,
            "members": [{"name": "Tran Ke Toan", "position": "Kế toán", "represent": "Kế toán"}, {"name": "Le Thu Quy", "position": "Thủ quỹ", "represent": "Thủ quỹ"}],
            "denominations": [{"value": v, "count": c} for v, c in denoms], "reason": None, "conclusion": None}


def ledger(vid):
    return sql(f"select string_agg(account||':'||trim(currency)||':'||debit_fc||'/'||credit_fc||':'||debit||'/'||credit, ';' order by account) from ledger_entries where voucher_id = {vid}")


def book(cid, acc, cur):
    return sql(f"select sum(debit_fc-credit_fc)||'|'||sum(debit-credit) from ledger_entries where company_id = {cid} and account = '{acc}' and currency = '{cur}'")



def pdftext(path):
    pdf = urllib.request.urlopen(urllib.request.Request(B + path, headers=H)).read()
    return pdf, "\n".join(p.extract_text() for p in pypdf.PdfReader(io.BytesIO(pdf)).pages)


if step == "run":
    cur = {c["code"]: c for c in call("GET", "/currencies")}
    check(cur["XAU"]["kind"] == "gold" and cur["XAU"]["unit"] == "chỉ" and cur["XAU"]["decimals"] == 2 and cur["USD"]["kind"] == "currency",
          "danh mục có sẵn XAU — vàng tiền tệ, đơn vị chỉ, 2 số lẻ")
    check(sql("select count(*) from exchange_rates where currency in ('XAU','VNH')") == "0", "chưa có giá vàng (sẽ dọn sau test)")
    cid = call("POST", "/companies", {"code": "T065", "name": "Don vi thu kiem ke quy vang", "tax_code": "0202020202", "address": "Ha Noi", "phone": None, "email": None,
                                      "director": "Giam Doc", "chief_accountant": "Ke Toan Truong", "cashier": "Thu Quy B", "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)

    # Danh mục: thêm loại vàng nhẫn.
    call("POST", "/currencies", {"code": "1AB", "name": "x", "decimals": 2, "kind": "gold", "unit": "chỉ"}, expect=400)
    call("POST", "/currencies", {"code": "VNH", "name": "Vàng nhẫn", "decimals": 2, "kind": "gold", "unit": None}, expect=400)
    call("POST", "/currencies", {"code": "VNH", "name": "Vàng nhẫn", "decimals": 3, "kind": "gold", "unit": "chỉ"}, expect=400)
    call("POST", "/currencies", {"code": "vnh", "name": "Vàng nhẫn", "decimals": 2, "kind": "gold", "unit": "chỉ"})
    st["vnh"] = True; save()
    call("POST", "/currencies", {"code": "VNH", "name": "Trùng", "decimals": 2, "kind": "gold", "unit": "chỉ"}, expect=409)
    call("PUT", "/currencies/VNH", {"code": "VNH", "name": "Vàng nhẫn 99,99", "decimals": 2, "kind": "gold", "unit": "chỉ"})
    call("PUT", "/currencies/VND", {"code": "VND", "name": "x", "decimals": 0, "kind": "currency", "unit": None}, expect=400)
    check(sql("select name||'|'||kind||'|'||unit from currencies where code = 'VNH'") == "Vàng nhẫn 99,99|gold|chỉ", "thêm + sửa loại vàng VNH")
    call("POST", "/exchange-rates", {"currency": "XAU", "rate_date": "2026-12-01", "rate": 15_000_000})
    call("POST", "/exchange-rates", {"currency": "VNH", "rate_date": "2026-12-01", "rate": 14_800_000})

    # Mua vàng trả tiền mặt VNĐ: phiếu chi TK 1111, loại tiền XAU, giá vàng 15.000.000 đ/chỉ × 20 chỉ; lần 2 5 chỉ × 15.400.000.
    p1 = vou("PC", "2026-12-02", "1111", "1113", 20, "Mua vang mieng", "XAU", 15_000_000)["id"]
    vou("PC", "2026-12-04", "1111", "1113", 5, "Mua vang mieng 2", "XAU", 15_400_000)
    vou("PC", "2026-12-04", "1111", "1113", 3, "Mua vang nhan", "VNH", 14_800_000)
    check(book(cid, "1113", "XAU") == "25.00|377000000.00", "sổ 1113 XAU: 25 chỉ / 377.000.000")
    check(sql(f"select sum(debit-credit) from ledger_entries where company_id = {cid} and account = '1111'") == "-421400000.00", "1111 giảm đúng 421.400.000 đ")
    call("PUT", "/currencies/XAU", {"code": "XAU", "name": "Vàng miếng 99,99", "decimals": 3, "kind": "gold", "unit": "chỉ"}, expect=400)

    _, t = pdftext(f"/vouchers/{p1}/pdf")
    for s in ["300.000.000 VND", "vàng XAU: 20 chỉ × 15.000.000 đ/chỉ", "Ba trăm triệu đồng"]:
        check(s in t, f"phiếu chi mua vàng in theo VNĐ: {s}")

    b = call("GET", "/cash-counts/book-balance?account=1113&date=2026-12-09")
    check((b["currency"], b["kind"], b["unit"], b["currency_name"]) == ("XAU", "gold", "chỉ", "Vàng miếng 99,99"), "TK 1113 tự chọn XAU (giá trị lớn nhất)")
    check((b["balance_fc"], b["balance"], b["book_rate"], b["day_rate"]) == (25, 377_000_000, 15_080_000, 15_000_000), "XAU: 25 chỉ / 377.000.000, giá ghi sổ 15.080.000, giá danh mục 15.000.000")
    check([c["currency"] for c in b["currencies"]] == ["VNH", "XAU"] and b["standard"] == [10, 5, 2, 1, 0.5], "chỉ liệt kê loại vàng; loại miếng / nhẫn sẵn theo chỉ")
    u = call("GET", "/cash-counts/book-balance?account=1112&date=2026-12-09")
    check(u["currency"] == "USD" and u["currencies"] == [], "TK 1112 không lẫn vàng")
    call("GET", "/cash-counts/book-balance?account=1112&currency=XAU&date=2026-12-09", expect=400)
    call("POST", "/cash-counts", body("1113", [(10, 1)], "USD"), expect=400)
    call("POST", "/cash-counts", body("1112", [(10, 1)], "XAU"), expect=400)
    call("POST", "/cash-counts", body("1113", [(0.125, 1)], "XAU"), expect=400)

    # Đếm: 2 miếng 1 lượng (10 chỉ) + 4 nhẫn 1 chỉ = 24 chỉ → thiếu 1 chỉ × 15.080.000.
    r = call("POST", "/cash-counts", body("1113", [(10, 2), (1, 4)], "XAU", date="2026-12-09"))
    g = r["id"]; st["g"] = g; save()
    d = call("GET", f"/cash-counts/{g}")
    check((d["kind"], d["unit"], d["counted_fc"], d["difference_fc"], d["difference"], d["counted_amount"], d["rate"]) == ("gold", "chỉ", 24, 1, 15_080_000, 361_920_000, 15_080_000),
          "thiếu 1 chỉ = 15.080.000, thực tế quy VNĐ 361.920.000")
    check([x["value"] for x in d["denominations"]] == [10, 5, 2, 1, 0.5], "bảng loại vàng đủ 5 loại")
    lst = {x["id"]: x for x in call("GET", "/cash-counts")}
    check((lst[g]["currency"], lst[g]["unit"], lst[g]["counted_fc"]) == ("XAU", "chỉ", 24), "danh sách có đơn vị chỉ")
    pdf, t = pdftext(f"/cash-counts/{g}/pdf")
    open(os.path.join(os.path.dirname(SP), "w66-08b-gold.pdf"), "wb").write(pdf)
    for s in ["08b - TT", "kiểm kê quỹ vàng tiền tệ Vàng miếng 99,99 (XAU, TK 1113)", "Khối lượng (chỉ)", "(đ/chỉ)", "Vàng miếng 99,99 loại 10 chỉ",
              "25,00", "24,00", "15.080.000", "377.000.000", "361.920.000", "1,00 chỉ (15.080.000 đ)", "theo đơn giá 15.080.000 đ/chỉ"]:
        check(s in t, f"PDF 08b vàng có: {s}")

    r = call("POST", f"/cash-counts/{g}/settle", {"post": True})
    check((r["voucher_type"], r["amount"], r["amount_vnd"], r["currency"]) == ("PC", 1, 15_080_000, "XAU"), "phiếu chi 1 chỉ XAU = 15.080.000")
    check(ledger(r["voucher_id"]) == "1113:XAU:0.00/1.00:0.00/15080000.00;1381:XAU:1.00/0.00:15080000.00/0.00", "sổ cái: Nợ 1381 / Có 1113 1 chỉ")
    check(sql(f"select description from vouchers where id = {r['voucher_id']}").startswith("Vàng tiền tệ XAU thiếu khi kiểm kê quỹ"), "diễn giải: Vàng tiền tệ XAU thiếu…")
    check(book(cid, "1113", "XAU") == "24.00|361920000.00", "quỹ vàng sau xử lý = 24 chỉ / 361.920.000 (đúng dòng II)")
    d = call("GET", f"/cash-counts/{g}")
    check(not d["stale"] and d["drafts"] == 0, "đã lập phiếu: không báo sổ đổi")
    _, t = pdftext(f"/vouchers/{r['voucher_id']}/pdf")
    check("15.080.000 VND" in t and "vàng XAU: 1 chỉ × 15.080.000 đ/chỉ" in t, "phiếu chi xử lý in theo VNĐ + khối lượng")

    # Vàng nhẫn đếm khớp 3 chỉ.
    r = call("POST", "/cash-counts", body("1113", [(1, 3)], "VNH", date="2026-12-09"))
    d = call("GET", f"/cash-counts/{r['id']}")
    check((d["difference_fc"], d["difference"], d["book_rate"]) == (0, 0, 14_800_000), "VNH khớp 3 chỉ")
    call("POST", f"/cash-counts/{r['id']}/settle", {"post": True}, expect=400)

    # Đánh giá cuối tháng 12: chỉ 1113 XAU (24 × 15.000.000 − 361.920.000 = lỗ 1.920.000); 1111 (bên Có mua vàng) và 1381 không bị đánh giá.
    p = call("GET", "/period-end/preview?job=fx&year=2026&month=12")
    print("   fx lines:", [(l["debit"], l["credit"], l["amount"], l.get("description")) for l in p["lines"]])
    check([(l["debit"], l["credit"], l["amount"]) for l in p["lines"]] == [("635", "1113", 1_920_000)], "đánh giá: chỉ lỗ 1.920.000 trên 1113 XAU")
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from cash_counts where company_id = {cid}; delete from fiscal_periods where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("delete from exchange_rates where currency in ('XAU', 'VNH')"))
    if st.get("vnh"):
        print(sql("delete from currencies where code = 'VNH'"))
    print(sql("select count(*) from companies"), sql("select count(*) from users"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from cash_counts"),
          sql("select count(*) from exchange_rates"), sql("select string_agg(code, ',' order by code) from currencies"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
