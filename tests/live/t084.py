import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
from decimal import Decimal, ROUND_HALF_UP
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live ERP-FX-BOOK-NEXT: tỷ giá ghi sổ cho chứng từ mua / bán ngoại tệ (trả ngay bằng 1122, trả lại hàng trừ công nợ) + tính lại tỷ giá ghi sổ.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state084.json")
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
    return json.loads(txt) if txt and txt[0] in "[{" else (txt if code >= 400 else None)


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


def R(x):
    return int(Decimal(x).quantize(Decimal(1), rounding=ROUND_HALF_UP))


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def vou(t, date, lines, rate, bank=None, header=None, post=True):
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
                                      "partner_address": None, "contact_person": None, "description": "x", "currency": "USD", "exchange_rate": rate,
                                      "bank_account_id": bank, "header_account": header, "attachments_count": 0, "post": post,
                                      "lines": [{"debit_account": d, "credit_account": c, "amount": a, "description": "x", "partner_id": p, "job_id": None}
                                                for d, c, a, p in lines]})["id"]


NO = [0]


def tv(t, date, header, rate, partner, lines, post=True):
    NO[0] += 1
    return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_date": date, "posting_date": date, "partner_id": partner, "header_account": header,
                                            "currency": "USD", "exchange_rate": rate, "post": post, "description": "x",
                                            "invoice_series": "C26TYY", "invoice_no": str(NO[0]), "invoice_date": date,
                                            "lines": [{"item_id": i, "warehouse_id": None, "quantity": q, "unit_price": p, "vat_rate": 10} for i, q, p in lines]})["id"]


def vlines(vid, adj_only=False):
    w = " and fx_adjust" if adj_only else ""
    return sql(f"select string_agg(debit_account||'/'||credit_account||':'||amount::numeric(18,2)||':'||amount_vnd::bigint||(case when fx_adjust then ':adj' else '' end), ' ' "
               f"order by line_no) from voucher_lines where voucher_id = {vid}{w}")


def bal(acc, pid=None):
    w = f" and partner_id = {pid}" if pid else ""
    return sql(f"select (sum(debit_fc-credit_fc))::numeric(18,2)||'|'||sum(debit-credit)::bigint from ledger_entries where company_id = {st['cid']} and account = '{acc}' "
               f"and trim(currency) = 'USD'{w}")


def gl(vid):
    return sql(f"select string_agg(account||':'||(sum)::bigint, ' ' order by account) from (select account, sum(debit-credit) from ledger_entries where voucher_id = {vid} "
               f"group by account) x")


def recalc(frm, apply, to=None, expect=200):
    return call("POST", "/fx-book/recalc", {"from": frm, "to": to, "apply": apply}, expect=expect)


def resave(vid):
    d = call("GET", f"/vouchers/{vid}")
    body = {k: d["header"].get(k) for k in ("voucher_type", "voucher_no", "voucher_date", "posting_date", "partner_id", "partner_name", "partner_address",
                                             "contact_person", "description", "currency", "exchange_rate", "bank_account_id", "header_account", "attachments_count")}
    body["post"] = True
    body["lines"] = [{"debit_account": l["debit_account"], "credit_account": l["credit_account"], "amount": l["amount"], "description": l["description"],
                      "partner_id": l["partner_id"], "job_id": None} for l in d["lines"] if not l.get("fx_adjust")]
    return body


if step == "run":
    cid = call("POST", "/companies", {"code": "T084", "name": "Don vi thu ty gia ghi so mua ban", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp"], [["KH01", "Khach USD", "x", ""], ["NCC01", "NCC USD", "", "x"]]))
    imp("bank-accounts", xlsx(["Mã", "Số tài khoản", "Ngân hàng", "TK kế toán", "Loại tiền"], [["VCB-USD", "0011000884", "Vietcombank", "1122", "USD"]]))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], [["HANG", "Hang USD", "Cái", "Hàng hoá", 10]]))
    bk = int(sql(f"select id from bank_accounts where company_id = {cid}"))
    kh = int(sql(f"select id from partners where company_id = {cid} and code = 'KH01'"))
    ncc = int(sql(f"select id from partners where company_id = {cid} and code = 'NCC01'"))
    it = int(sql(f"select id from items where company_id = {cid}"))

    # Tỷ giá giao dịch: chứng từ mua trả ngay không có dòng chênh lệch, tính lại bị từ chối.
    recalc("2026-01-01", False, expect=400)
    call("PUT", "/system/settings", {"fx_rate_mode": "book"})

    # 1) Tiền 1122: 10.000 USD @25.000 + 1.000 @26.000; mua chịu NCC 2.200 USD @25.000.
    vou("BC", "2026-03-01", [("1122", "4111", 10000, None)], 25000, bk, "1122")
    mh1 = tv("MH", "2026-03-02", "331", 25000, ncc, [(it, 100, 20)])
    check(":adj" not in vlines(mh1) and bal("331", ncc) == "-2200.00|-55000000", f"mua chịu: không dòng chênh lệch, 331 = 2.200 USD / 55 tr ({bal('331', ncc)})")
    vou("BC", "2026-03-03", [("1122", "4111", 1000, None)], 26000, bk, "1122")
    check(bal("1122") == "11000.00|276000000", "1122: 11.000 USD / 276 tr (bình quân 25.090,909)")

    # 2) Mua hàng trả ngay bằng 1122 @25.500: hàng + thuế theo tỷ giá chứng từ, tiền theo bình quân → lãi 515.
    mh2 = tv("MH", "2026-03-05", "1122", 25500, ncc, [(it, 50, 20)])
    avg = Decimal(276_000_000) / 11000
    g1, g2 = R(1000 * avg), R(100 * avg)
    exp = f"1561/1122:1000.00:25500000 1331/1122:100.00:2550000 1122/515:0.00:{25500000 - g1}:adj 1122/515:0.00:{2550000 - g2}:adj"
    check(vlines(mh2) == exp, f"mua trả ngay: lãi 515 {25500000 - g1} + {2550000 - g2} ({vlines(mh2)})")
    check(bal("1122") == "9900.00|248400000", f"1122 giảm đúng giá trị ghi sổ 27,6 tr ({bal('1122')})")
    check(sql(f"select sum(value_in)::bigint from stock_entries where voucher_id = {mh2}") == "25500000", "giá kho theo tỷ giá chứng từ 25,5 tr")
    check(sql(f"select total_amount_vnd::bigint from vouchers where id = {mh2}") == "28050000", "tổng VNĐ hoá đơn theo tỷ giá chứng từ")
    check(sql(f"select string_agg(coalesce(fx_base_vnd::bigint::text, '-')||'/'||coalesce(fx_contra, '-'), ' ' order by line_no) from voucher_lines where voucher_id = {mh2}")
          == "25500000/- 2550000/- -/1561 -/1331", "lưu VNĐ gốc từng dòng + TK Nợ gốc ở dòng chênh lệch")
    d = call("GET", f"/trade-vouchers/{mh2}")
    print("   trade detail keys:", sorted(k for k in d.keys()))

    # 3) Bán thu ngay vào 1122 / bán chịu: không chênh lệch (bên Nợ tiền, phải thu theo tỷ giá giao dịch).
    hd1 = tv("HD", "2026-03-10", "1122", 25600, kh, [(it, 30, 50)])
    hd2 = tv("HD", "2026-03-11", "131", 25300, kh, [(it, 20, 50)])
    check(":adj" not in vlines(hd1) + vlines(hd2), "bán thu ngay / bán chịu: không dòng chênh lệch")
    check(bal("131", kh) == "1100.00|27830000", "131 KH: 1.100 USD / 27,83 tr")

    # 4) Hàng bán bị trả lại trừ nợ khách @25.800: giảm 131 theo tỷ giá ghi sổ 25.300, 5213 / 3331 theo 25.800 → dòng Nợ 131 / Có 515.
    tl = tv("TL", "2026-03-15", "131", 25800, kh, [(it, 2, 50)])
    check(vlines(tl, True) == "131/515:0.00:50000:adj 131/515:0.00:5000:adj", f"trả lại hàng bán: 131 về đúng tỷ giá ghi sổ ({vlines(tl, True)})")
    check(bal("131", kh) == "990.00|25047000", f"131 KH: 990 USD / 25.047.000 (giữ 25.300) ({bal('131', kh)})")

    # 5) Trả lại hàng mua trừ nợ NCC @25.900: Nợ 331 theo 25.000, hàng / thuế giảm theo 25.900 → lỗ 635.
    tm = tv("TM", "2026-03-16", "331", 25900, ncc, [(it, 10, 20)])
    check(vlines(tm, True) == "635/1561:0.00:180000:adj 635/1331:0.00:18000:adj", f"trả lại hàng mua: lỗ 635 ({vlines(tm, True)})")
    check(bal("331", ncc) == "-1980.00|-49500000", f"331 NCC: 1.980 USD / 49,5 tr (giữ 25.000) ({bal('331', ncc)})")
    s1561 = sql(f"select (sum(debit-credit))::bigint from ledger_entries where company_id = {cid} and account = '1561'")
    sv = sql(f"select (sum(value_in-value_out))::bigint from stock_entries where company_id = {cid}")
    check(s1561 == sv, f"sổ cái 1561 khớp giá trị tồn kho ({s1561} / {sv})")

    # 6) Trả NCC 500 USD @25.700 từ 1122; chứng từ mua trả ngay để nháp.
    bn = vou("BN", "2026-03-20", [("331", "1122", 500, ncc)], 25700, bk, "1122")
    a1122 = Decimal(276_000_000 - g1 - g2 + 42_240_000) / Decimal(11000 - 1100 + 1650)
    check(vlines(bn) == f"331/1122:500.00:12500000 635/1122:0.00:{R(500 * a1122) - 12500000}:adj", f"trả NCC: lỗ 635 ({vlines(bn)})")
    mh3 = tv("MH", "2026-03-22", "1122", 25600, ncc, [(it, 5, 20)], post=False)
    check(":adj" in vlines(mh3) and sql(f"select count(*) from ledger_entries where voucher_id = {mh3}") == "0", "hoá đơn mua nháp: có dòng chênh lệch, chưa ghi sổ")
    st.update(mh2=mh2, bn=bn, tl=tl, tm=tm, mh3=mh3); save()

    # 7) Nhập lùi ngày 04/03 một khoản tiền 1.000 USD @27.200 → bình quân trước 05/03 đổi → hoá đơn mua 05/03, phiếu trả NCC 20/03, hoá đơn nháp lệch.
    v3 = vou("BC", "2026-03-04", [("1122", "4111", 1000, None)], 27200, bk, "1122")
    before = vlines(mh2)
    p = recalc("2026-03-04", False)
    ch = {c["voucher_id"]: c for c in p["changed"]}
    print("   preview:", p["checked"], [(c["voucher_no"], c["old_net"], c["new_net"], c["status"]) for c in p["changed"]])
    avg2 = Decimal(303_200_000) / 12000
    n1, n2 = R(1000 * avg2), R(100 * avg2)
    check(set(ch) == {mh2, bn, mh3} and p["checked"] == 5 and not p["skipped"], f"xem trước: 3 / 5 chứng từ thay đổi (trả lại hàng không đổi) ({p['checked']})")
    check(ch[mh2]["old_net"] == -(25500000 - g1 + 2550000 - g2) and ch[mh2]["new_net"] == -(25500000 - n1 + 2550000 - n2) and ch[mh3]["status"] == "draft",
          f"chênh lệch cũ / mới hoá đơn mua ({ch[mh2]['old_net']} → {ch[mh2]['new_net']})")
    check(vlines(mh2) == before, "xem trước không đổi dữ liệu")
    r = recalc("2026-03-04", True)
    check(len(r["changed"]) == 3, "tính lại: 3 chứng từ")
    check(vlines(mh2) == f"1561/1122:1000.00:25500000 1331/1122:100.00:2550000 1122/515:0.00:{25500000 - n1}:adj 1122/515:0.00:{2550000 - n2}:adj",
          f"hoá đơn mua 05/03 theo bình quân mới ({vlines(mh2)})")
    check(gl(mh2) == f"1122:{-(n1 + n2)} 1331:2550000 1561:25500000 515:{-(25500000 - n1 + 2550000 - n2)}", f"sổ cái ghi lại ({gl(mh2)})")
    a1122 = Decimal(303_200_000 - n1 - n2 + 42_240_000) / Decimal(12000 - 1100 + 1650)
    bn_adj = R(500 * a1122) - 12500000
    check(vlines(bn) == f"331/1122:500.00:12500000 635/1122:0.00:{bn_adj}:adj", f"phiếu trả NCC theo bình quân mới ({vlines(bn)})")
    check(sql(f"select count(*) from ledger_entries where voucher_id = {mh3}") == "0", "hoá đơn nháp vẫn chưa ghi sổ")
    check(recalc("2026-03-01", True)["changed"] == [], "chạy lại: không còn gì thay đổi")
    check(sql(f"select count(*) from audit_log where company_id = {cid} and action = 'fx-book-recalc'") == "4", "nhật ký: 3 chứng từ + 1 lượt")
    # Tính lại = lưu lại: lưu lại phiếu trả NCC / ghi sổ lại hoá đơn mua cho đúng số như vừa tính.
    call("PUT", f"/vouchers/{bn}", resave(bn))
    check(vlines(bn) == f"331/1122:500.00:12500000 635/1122:0.00:{bn_adj}:adj", "lưu lại phiếu trả NCC: giống kết quả tính lại")
    call("POST", f"/trade-vouchers/{mh2}/post")
    check(vlines(mh2).endswith(f"1122/515:0.00:{25500000 - n1}:adj 1122/515:0.00:{2550000 - n2}:adj"), "ghi sổ lại hoá đơn mua: giống kết quả tính lại")
    rc = call("POST", "/inventory/recalc-cost", {"from": "2026-03-01", "to": "2026-03-31"})
    check(vlines(tm, True) == "635/1561:0.00:180000:adj 635/1331:0.00:18000:adj" and recalc("2026-03-01", False)["changed"] == [],
          f"tính lại giá vốn tháng: dòng chênh lệch giữ đúng ({rc})")

    # 8) Khoá sổ tháng 3 rồi sửa số tiền gốc → không tính lại được trong kỳ khoá.
    b3 = resave(v3); b3["exchange_rate"] = 27500
    call("PUT", f"/vouchers/{v3}", b3)
    call("PUT", "/periods/2026/3", {"locked": True})
    e = recalc("2026-03-01", False, expect=400)
    check("đã khoá sổ" in e["message"], f"kỳ đã khoá: báo lỗi ({e['message']})")
    call("PUT", "/periods/2026/3", {"locked": False})
    recalc("2026-03-01", False, to="2026-02-28", expect=400)

    # 9) Đánh giá tỷ giá cuối tháng đã lập → nhắc chạy lại; phiếu đã huỷ tính lại như thường, bút toán huỷ sao lại đúng số mới (A1, 09/12/2026).
    call("POST", "/exchange-rates", {"currency": "USD", "rate_date": "2026-03-31", "rate": 25450})
    st["rate"] = True; save()
    call("POST", "/period-end/run", {"job": "fx", "year": 2026, "month": 3})
    rv = call("POST", f"/vouchers/{bn}/reverse", {"date": "2026-03-25", "description": None})["id"]
    p = recalc("2026-03-01", False)
    check(not p["skipped"], f"không bỏ qua chứng từ nào ({p['skipped']})")
    check({c["voucher_id"] for c in p["changed"]} == {mh2, bn, rv, mh3} and p["revaluations"] == ["03/2026"],
          f"đổi tỷ giá khoản tiền: hoá đơn mua, phiếu trả NCC + bút toán huỷ của nó, hoá đơn nháp; nhắc đánh giá lại tháng 3 ({p['revaluations']})")
    recalc("2026-03-01", True)
    check(recalc("2026-03-01", False)["changed"] == [], "đã tính lại hết")
    flip = " ".join(sorted(f"{a.split('/')[1]}/{a.split('/')[0]}:{rest}" for a, rest in (l.split(":", 1) for l in vlines(bn).split())))
    check(" ".join(sorted(vlines(rv).split())) == flip, f"bút toán huỷ = phiếu gốc đảo Nợ / Có ({vlines(rv)} / {vlines(bn)})")
    check(sql(f"select count(*) from (select account, sum(debit - credit) s from ledger_entries where voucher_id in ({bn}, {rv}) group by account) x where s <> 0") == "0",
          "phiếu gốc + bút toán huỷ triệt tiêu trên sổ cái")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from fiscal_periods where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from companies where id = {cid}"))
    if st.get("rate"):
        print(sql("delete from exchange_rates where currency = 'USD' and rate_date = '2026-03-31' and rate = 25450"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
