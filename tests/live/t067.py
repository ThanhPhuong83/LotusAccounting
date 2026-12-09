import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state067.json")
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



def bvou(vtype, date, bank, contra, amount, desc, currency="VND", rate=1, post=True):
    line = {"debit_account": None if vtype == "BC" else contra, "credit_account": contra if vtype == "BC" else None, "amount": amount,
            "description": desc, "partner_id": None, "job_id": None}
    return {"voucher_type": vtype, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": desc, "currency": currency, "exchange_rate": rate,
            "bank_account_id": bank, "header_account": None, "attachments_count": 0, "post": post, "lines": [line]}


def pk(date, debit, credit, amount, desc, currency="VND", rate=1):
    return {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": desc, "currency": currency, "exchange_rate": rate, "bank_account_id": None,
            "header_account": None, "attachments_count": 0, "post": True,
            "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": desc, "partner_id": None, "job_id": None}]}


def bank(code, gl, cur, expect=200):
    return call("POST", "/bank-accounts", {"code": code, "account_no": "00" + code, "bank_name": "Ngan hang " + code, "branch": None, "gl_account": gl,
                                            "currency": cur, "is_active": True}, expect=expect)


def confirm(bank_id, confirmed, rate=None, date="2026-12-09", ref="Thu xac nhan 125/NH", expect=200):
    return call("POST", "/bank-confirmations", {"confirm_date": date, "bank_account_id": bank_id, "confirmed": confirmed, "rate": rate, "reference": ref,
                                                 "reason": None, "conclusion": None}, expect=expect)



import openpyxl


def xlsx(headers, rows):
    wb = openpyxl.Workbook()
    ws = wb.active
    ws.append(headers)
    for r in rows:
        ws.append(r)
    b = io.BytesIO()
    wb.save(b)
    return b.getvalue()


def stmt(bank_id, headers, rows, name):
    return call("POST", f"/bank-statements/import?bankAccountId={bank_id}", files=(name, xlsx(headers, rows)))


if step == "run":
    check(sql("select count(*) from exchange_rates where currency = 'XAU'") == "0", "chưa có giá vàng XAU (sẽ dọn sau test)")
    cid = call("POST", "/companies", {"code": "T067", "name": "Don vi thu sao ke ngoai te vang", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    call("POST", "/exchange-rates", {"currency": "XAU", "rate_date": "2026-12-01", "rate": 15_250_000})
    vnd = bank("VCB", "1121", "VND")["id"]
    usd = bank("VCBU", "1122", "USD")["id"]
    gold = bank("VCBV", "1123", "XAU")["id"]
    call("POST", "/opening-balances", {"account": "1121", "partner_id": None, "debit": 2_000_000_000, "credit": 0, "debit_fc": 0, "credit_fc": 0, "currency": "VND"})
    call("POST", "/opening-balances", {"account": "1122", "partner_id": None, "debit": 254_000_000, "credit": 0, "debit_fc": 10_000, "credit_fc": 0, "currency": "USD"})
    call("POST", "/opening-balances", {"account": "1123", "partner_id": None, "debit": 150_000_000, "credit": 0, "debit_fc": 10, "credit_fc": 0, "currency": "XAU"})
    call("POST", "/opening-balances", {"account": "4111", "partner_id": None, "debit": 0, "credit": 2_404_000_000, "debit_fc": 0, "credit_fc": 0, "currency": "VND"})

    v1 = call("POST", "/vouchers", bvou("BC", "2026-12-03", usd, "711", 1_250.50, "Cong ty A thanh toan", "USD", 25_380))["id"]
    v2 = call("POST", "/vouchers", bvou("BN", "2026-12-05", usd, "6427", 300, "Phi dich vu USD", "USD", 25_400))["id"]
    # Mua USD / vàng từ tài khoản VNĐ: chứng từ ghi tài khoản VNĐ, bút toán Nợ 1122 / 1123 vẫn thuộc tài khoản USD / vàng khi đối chiếu.
    v3 = call("POST", "/vouchers", bvou("BN", "2026-12-06", vnd, "1122", 1_000, "Mua USD", "USD", 25_390))["id"]
    v4 = call("POST", "/vouchers", bvou("BN", "2026-12-07", vnd, "1123", 20, "Mua vang gui ngan hang", "XAU", 15_300_000))["id"]
    v5 = call("POST", "/vouchers", bvou("BN", "2026-12-08", gold, "1113", 0.5, "Rut vang ve quy", "XAU", 15_200_000))["id"]

    # Sao kê USD: số tiền theo USD, có số lẻ.
    H1 = ["Ngày giao dịch", "Số tham chiếu", "Diễn giải", "Ghi nợ", "Ghi có", "Số dư"]
    r = stmt(usd, H1, [["03/12/2026", "FT1", "CONG TY A THANH TOAN", None, 1250.50, 11250.50], ["05/12/2026", "FT2", "PHI DICH VU", 300, None, 10950.50],
                       ["06/12/2026", "FT3", "NHAN USD TU TK VND", None, 1000, 11950.50], ["08/12/2026", "FT4", "LAI TIEN GUI THANG 12", None, 2.35, 11952.85],
                       ["09/12/2026", "FT5", "PHI SMS", 1.10, None, 11951.75]], "sao_ke_usd.xlsx")
    check((r["lines"], r["matched"]) == (5, 3), "sao kê USD: 5 dòng, tự khớp 3 (kể cả 1.000 USD mua từ tài khoản VNĐ)")
    su = r["id"]
    d = call("GET", f"/bank-statements/{su}")
    s = d["summary"]
    check((d["bank"]["currency"], d["bank"]["kind"], d["bank"]["decimals"]) == ("USD", "currency", 2), "tài khoản USD: so theo nguyên tệ, 2 số lẻ")
    check((s["book_balance"], s["statement_unmatched"], s["book_unmatched"], s["statement_closing"], s["difference"]) == (11_950.5, 1.25, 0, 11_951.75, 0),
          "đối chiếu USD: sổ 11.950,50 + 1,25 chưa ghi sổ = sao kê 11.951,75")
    check(s["book_balance_vnd"] == 254_000_000 + 31_737_690 - 7_620_000 + 25_390_000, "kèm số dư VNĐ của TK 1122")
    um = {l["reference"]: l for l in d["lines"] if l["voucher_id"] is None}
    check(um["FT4"]["suggest_account"] == "515" and um["FT4"]["suggest_rate"] == 25_400 and um["FT5"]["suggest_account"] == "6427",
          "gợi ý: lãi 515 tỷ giá danh mục 25.400 (tiền vào); phí 6427")
    book_rate_before = um["FT5"]["suggest_rate"]
    print("   suggest rate FT5 (ghi sổ bình quân):", book_rate_before)
    # Khớp tay sai số tiền → báo theo USD.
    call("DELETE", f"/bank-statements/{su}/lines/{[l for l in d['lines'] if l['reference'] == 'FT2'][0]['id']}/match")
    e = call("POST", f"/bank-statements/{su}/match", {"line_id": [l for l in d["lines"] if l["reference"] == "FT2"][0]["id"], "voucher_id": v1}, expect=400)
    call("POST", f"/bank-statements/{su}/match", {"line_id": [l for l in d["lines"] if l["reference"] == "FT2"][0]["id"], "voucher_id": v2})
    r = call("POST", f"/bank-statements/{su}/create-vouchers", {"lines": [
        {"line_id": um["FT4"]["id"], "account": "515", "partner_id": None, "description": None},
        {"line_id": um["FT5"]["id"], "account": "6427", "partner_id": None, "description": None, "rate": 25_123}]})
    c = {x["line_id"]: x for x in r["created"]}
    check(sql(f"select voucher_type||'|'||trim(currency)||'|'||exchange_rate||'|'||total_amount||'|'||total_amount_vnd||'|'||bank_account_id from vouchers where id = {c[um['FT4']['id']]['voucher_id']}")
          == f"BC|USD|25400.0000|2.35|59690.00|{usd}", "lãi 2,35 USD → giấy báo có USD × 25.400 = 59.690")
    check(sql(f"select voucher_type||'|'||trim(currency)||'|'||exchange_rate||'|'||total_amount_vnd from vouchers where id = {c[um['FT5']['id']]['voucher_id']}")
          == "BN|USD|25123.0000|27635.00", "phí 1,10 USD theo tỷ giá gõ tay 25.123 = 27.635")
    s = call("GET", f"/bank-statements/{su}")["summary"]
    check((s["matched"], s["book_balance"], s["difference"]) == (5, 11_951.75, 0), "USD: khớp 5/5, sổ = sao kê 11.951,75")

    # Sao kê vàng: cột "Số lượng" theo chỉ.
    r = stmt(gold, ["Ngày", "Diễn giải", "Số lượng", "Số dư"], [["07/12/2026", "NHAN VANG", 20, 30], ["08/12/2026", "RUT VANG", -0.5, 29.5],
                                                               ["09/12/2026", "PHI LUU KY VANG", -0.05, 29.45]], "sao_ke_vang.xlsx")
    check((r["lines"], r["matched"]) == (3, 2), "sao kê vàng (cột Số lượng): 3 dòng, tự khớp 2 (20 chỉ mua từ TK VNĐ, rút 0,5 chỉ)")
    sg = r["id"]
    d = call("GET", f"/bank-statements/{sg}")
    s = d["summary"]
    check((d["bank"]["kind"], d["bank"]["unit"], s["book_balance"], s["statement_unmatched"], s["statement_closing"], s["difference"]) == ("gold", "chỉ", 29.5, -0.05, 29.45, 0),
          "đối chiếu vàng: sổ 29,5 chỉ − 0,05 chưa ghi sổ = sao kê 29,45")
    fee = [l for l in d["lines"] if l["voucher_id"] is None][0]
    check(fee["suggest_rate"] == 15_200_000, "phí lưu ký (vàng ra): giá ghi sổ bình quân 15.200.000")
    line20 = [l for l in d["lines"] if l["amount"] == 20][0]
    call("DELETE", f"/bank-statements/{sg}/lines/{line20['id']}/match")
    e = call("POST", f"/bank-statements/{sg}/match", {"line_id": line20["id"], "voucher_id": v5}, expect=400)
    call("POST", f"/bank-statements/{sg}/match", {"line_id": line20["id"], "voucher_id": v4})
    r = call("POST", f"/bank-statements/{sg}/create-vouchers", {"lines": [{"line_id": fee["id"], "account": "6427", "partner_id": None, "description": None}]})
    vid = r["created"][0]["voucher_id"]
    check(ledger(vid) == "1123:XAU:0.00/0.05:0.00/760000.00;6427:XAU:0.05/0.00:760000.00/0.00", "phí lưu ký: BN 0,05 chỉ × 15.200.000 = 760.000, Có 1123")
    s = call("GET", f"/bank-statements/{sg}")["summary"]
    check((s["matched"], s["book_balance"], s["difference"]) == (3, 29.45, 0), "vàng: khớp 3/3, sổ = sao kê 29,45 chỉ")
    lst = call("GET", f"/bank-statements?bankAccountId={gold}")
    check(lst[0]["currency"] == "XAU" and lst[0]["unit"] == "chỉ", "danh sách sao kê có loại tiền / đơn vị")

    # VNĐ như cũ: 2 phiếu mua USD / vàng (ghi tài khoản VNĐ) khớp theo VNĐ.
    r = stmt(vnd, H1, [["06/12/2026", "FT9", "MUA USD", 25_390_000, None, 1_974_610_000], ["07/12/2026", "FT10", "MUA VANG", 306_000_000, None, 1_668_610_000]], "sao_ke_vnd.xlsx")
    check((r["lines"], r["matched"]) == (2, 2), "sao kê VNĐ: khớp 2/2")
    s = call("GET", f"/bank-statements/{r['id']}")["summary"]
    check((s["book_balance"], s["difference"]) == (1_668_610_000, 0), "VNĐ: sổ = sao kê 1.668.610.000 (bên Có mua ngoại tệ / vàng tính theo VNĐ)")
    st["stmts"] = [su, sg, r["id"]]; save()
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from bank_statements where company_id = {cid}; delete from fiscal_periods where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("delete from exchange_rates where currency = 'XAU'"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from bank_statements"),
          sql("select count(*) from exchange_rates"), sql("select count(*) from bank_accounts"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
