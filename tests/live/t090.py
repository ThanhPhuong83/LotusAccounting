import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
from decimal import Decimal, ROUND_HALF_UP
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live ERP-GAPS A1: tỷ giá ghi sổ "cần tính lại" (072) — đánh dấu khi xoá / ghi lùi ngày / cùng ngày / bỏ ghi sổ / huỷ / số dư đầu kỳ ngoại tệ,
# không đánh dấu khi nhập tuần tự hoặc đơn vị dùng tỷ giá giao dịch; kiểm tra trước khoá sổ + việc cần làm; tính lại xoá dấu (cả xem trước không đổi gì),
# tính một khoảng chuyển dấu sang sau khoảng; bút toán huỷ sao lại đúng phiếu gốc sau khi tính lại (triệt tiêu trên sổ cái), huỷ cùng ngày, bút toán huỷ bị sửa tay.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state090.json")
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


def state():
    return call("GET", "/fx-book/state")


def dirty():
    d = state()["dirty_from"]
    return d[:10] if d else None


def cc(y, m):
    return {i["key"]: i for i in call("GET", f"/periods/{y}/{m}/close-check")["items"]}


def todo_keys():
    return [i["key"] for i in call("GET", "/todo")["items"]]


def flipped(v):
    return " ".join(sorted(f"{a.split('/')[1]}/{a.split('/')[0]}:{rest}" for a, rest in (l.split(":", 1) for l in v.split())))


if step == "run":
    cid = call("POST", "/companies", {"code": "T090", "name": "Don vi thu ty gia ghi so can tinh lai", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp"], [["NCC01", "NCC USD", "x"]]))
    imp("bank-accounts", xlsx(["Mã", "Số tài khoản", "Ngân hàng", "TK kế toán", "Loại tiền"], [["VCB-USD", "0011000900", "Vietcombank", "1122", "USD"]]))
    bk = int(sql(f"select id from bank_accounts where company_id = {cid}"))
    ncc = int(sql(f"select id from partners where company_id = {cid} and code = 'NCC01'"))

    # 0) Tỷ giá giao dịch: ghi lùi ngày không đánh dấu. Chuyển sang tỷ giá ghi sổ rồi tính lại từ đầu.
    bc1 = vou("BC", "2026-03-01", [("1122", "4111", 10000, None)], 25000, bk, "1122")
    vou("PK", "2026-03-02", [("6427", "331", 2000, ncc)], 25000)
    bn = vou("BN", "2026-03-10", [("331", "1122", 500, ncc)], 25500, bk, "1122")
    bc5 = vou("BC", "2026-03-05", [("1122", "4111", 1000, None)], 26000, bk, "1122")
    check(state()["mode"] == "transaction" and dirty() is None and sql(f"select count(*) from fx_book_state where company_id = {cid}") == "0",
          "tỷ giá giao dịch: ghi lùi ngày không đánh dấu")
    check("fx-book" not in cc(2026, 3) and "fx-book" not in todo_keys(), "tỷ giá giao dịch: không có mục kiểm tra / việc cần làm")
    call("PUT", "/system/settings", {"fx_rate_mode": "book"})
    check(dirty() is None, "đổi sang tỷ giá ghi sổ: không tự đánh dấu")
    r = recalc("2026-03-01", True)
    check([c["voucher_id"] for c in r["changed"]] == [bn] and dirty() is None and state()["recalc_by_name"], f"tính lại từ đầu: phiếu trả NCC theo tỷ giá ghi sổ ({state()})")
    check(cc(2026, 3)["fx-book"]["severity"] == "ok", "kiểm tra trước khoá: tỷ giá ghi sổ đã khớp")

    # 1) Xoá chứng từ tiền ngoại tệ có ngày trước phiếu trả NCC → đánh dấu từ ngày đó; kiểm tra trước khoá + việc cần làm báo; tính lại xoá dấu.
    before = vlines(bn)
    call("DELETE", f"/vouchers/{bc5}")
    check(dirty() == "2026-03-05", f"xoá BC 05/03: cần tính lại từ 05/03 ({dirty()})")
    i = cc(2026, 3)["fx-book"]
    check(i["severity"] == "high" and i["count"] == 1 and "05/03/2026" in i["detail"] and i["route"] == "gl/period-end", f"kiểm tra trước khoá: {i}")
    check("fx-book" in todo_keys(), "việc cần làm: tỷ giá ghi sổ cần tính lại")
    check(cc(2026, 2).get("fx-book", {}).get("severity") in (None, "ok"), "tháng 2 không bị ảnh hưởng")
    p = recalc("2026-03-05", False)
    check([c["voucher_id"] for c in p["changed"]] == [bn] and p["dirty_from"].startswith("2026-03-05") and dirty() == "2026-03-05",
          "xem trước: phiếu trả NCC đổi, chưa xoá dấu")
    recalc("2026-03-05", True)
    check(dirty() is None and vlines(bn) != before and cc(2026, 3)["fx-book"]["severity"] == "ok" and "fx-book" not in todo_keys(),
          "tính lại: xoá dấu, kiểm tra trước khoá đạt")

    # 2) Nhập tuần tự không đánh dấu; thêm chứng từ thứ hai cùng ngày thì có (số dư cùng ngày tính cho nhau).
    bn2 = vou("BN", "2026-03-12", [("331", "1122", 300, ncc)], 25600, bk, "1122")
    check(dirty() is None, "nhập tuần tự (ngày sau cùng): không đánh dấu")
    vou("BC", "2026-03-12", [("1122", "4111", 500, None)], 25800, bk, "1122")
    check(dirty() == "2026-03-12", f"chứng từ thứ hai cùng ngày: đánh dấu ({dirty()})")
    p = recalc("2026-03-12", False)
    check([c["voucher_id"] for c in p["changed"]] == [bn2], "xem trước: phiếu trả cùng ngày đổi")
    recalc("2026-03-12", True)
    check(dirty() is None, "tính lại: xoá dấu")

    # 3) Ghi lùi ngày rồi bỏ ghi sổ; tính lại một khoảng → dấu chuyển sang sau khoảng.
    bc7 = vou("BC", "2026-03-07", [("1122", "4111", 2000, None)], 26500, bk, "1122")
    check(dirty() == "2026-03-07", "ghi lùi ngày 07/03: đánh dấu")
    recalc("2026-03-07", True)
    call("POST", f"/vouchers/{bc7}/unpost")
    check(dirty() == "2026-03-07", "bỏ ghi sổ BC 07/03: đánh dấu lại")
    r = recalc("2026-03-01", True, to="2026-03-11")
    check([c["voucher_id"] for c in r["changed"]] == [bn] and dirty() == "2026-03-12", f"tính lại 01–11/03: dấu chuyển sang 12/03 ({dirty()})")
    r = recalc("2026-03-12", True)
    check([c["voucher_id"] for c in r["changed"]] == [bn2] and dirty() is None, "tính lại từ 12/03: xong")

    # 4) Huỷ phiếu trả NCC (bút toán huỷ 14/03, đã có phiếu 16/03) → đánh dấu 14/03. Sửa tỷ giá khoản tiền đầu tháng → phiếu gốc đổi, bút toán huỷ sao lại theo.
    bn3 = vou("BN", "2026-03-16", [("331", "1122", 200, ncc)], 25700, bk, "1122")
    rv = call("POST", f"/vouchers/{bn}/reverse", {"date": "2026-03-14", "description": None})["id"]
    check(dirty() == "2026-03-14", f"bút toán huỷ 14/03: đánh dấu ({dirty()})")
    b1 = resave(bc1); b1["exchange_rate"] = 25200
    call("PUT", f"/vouchers/{bc1}", b1)
    check(dirty() == "2026-03-01", "sửa tỷ giá BC 01/03: đánh dấu từ 01/03")
    p = recalc("2026-03-01", False)
    ch = [c["voucher_id"] for c in p["changed"]]
    check(set(ch) == {bn, rv, bn2, bn3} and ch.index(rv) == ch.index(bn) + 1 and not p["skipped"] and p["checked"] >= len(ch),
          f"xem trước: phiếu gốc, bút toán huỷ ngay sau, các phiếu sau ({ch}, {p['checked']} chứng từ xét)")
    recalc("2026-03-01", True)
    check(" ".join(sorted(vlines(rv).split())) == flipped(vlines(bn)), f"bút toán huỷ = phiếu gốc đảo Nợ / Có ({vlines(rv)} | {vlines(bn)})")
    check(sql(f"select count(*) from (select account, sum(debit - credit) s, sum(debit_fc - credit_fc) f from ledger_entries where voucher_id in ({bn}, {rv}) "
              f"group by account) x where s <> 0 or f <> 0") == "0", "phiếu gốc + bút toán huỷ triệt tiêu trên sổ cái (VND + nguyên tệ)")
    check(sql(f"select total_amount_vnd = (select total_amount_vnd from vouchers where id = {bn}) from vouchers where id = {rv}") == "t", "tổng VND hai chứng từ bằng nhau")
    check(recalc("2026-03-01", False)["changed"] == [] and dirty() is None, "chạy lại: không còn gì đổi, đã xoá dấu")
    check(sql(f"select count(*) from audit_log where company_id = {cid} and action = 'fx-book-recalc' and entity_id = '{rv}' and detail like '%(b%'") == "1",
          "nhật ký: bút toán huỷ sao lại theo chứng từ gốc")

    # 5) Huỷ cùng ngày: số dư của phiếu gốc không tính bút toán huỷ của chính nó → không đổi.
    bn4 = vou("BN", "2026-03-20", [("331", "1122", 100, ncc)], 25900, bk, "1122")
    b4 = vlines(bn4)
    call("POST", f"/vouchers/{bn4}/reverse", {"date": "2026-03-20", "description": None})
    p = recalc("2026-03-20", False)
    check(p["changed"] == [] and vlines(bn4) == b4 and dirty() is None, f"huỷ cùng ngày: phiếu gốc giữ nguyên ({p['changed']})")

    # 6) Bút toán huỷ bị sửa tay (không còn khớp dòng) → báo, không ghi đè.
    sql(f"update voucher_lines set amount = amount + 1 where voucher_id = {rv} and line_no = 1")
    b1["exchange_rate"] = 25300
    call("PUT", f"/vouchers/{bc1}", b1)
    p = recalc("2026-03-01", False)
    sk = {s["voucher_id"]: s["reason"] for s in p["skipped"]}
    check(rv in sk and "không còn khớp" in sk[rv] and rv not in [c["voucher_id"] for c in p["changed"]], f"bút toán huỷ sửa tay: bỏ qua + báo ({sk})")
    sql(f"update voucher_lines set amount = amount - 1 where voucher_id = {rv} and line_no = 1")
    recalc("2026-03-01", True)
    check(dirty() is None and recalc("2026-03-01", False)["changed"] == [], "sửa lại khớp: tính lại xong")

    # 7) Số dư đầu kỳ ngoại tệ đổi → đánh dấu từ chứng từ ngoại tệ đầu tiên; xem trước không đổi gì thì tự xoá dấu.
    sql(f"insert into opening_balances(company_id, account, debit, credit, debit_fc, credit_fc, currency) values ({cid}, '1122', 2550000, 0, 100, 0, 'USD')")
    check(dirty() == "2026-03-01", f"thêm số dư đầu kỳ 1122 USD: đánh dấu từ 01/03 ({dirty()})")
    recalc("2026-03-01", True)
    sql(f"update opening_balances set debit = 2550000 where company_id = {cid} and account = '1122'")   # không đổi tiền, vẫn đánh dấu
    check(dirty() == "2026-03-01", "sửa dòng số dư đầu kỳ ngoại tệ: đánh dấu")
    p = recalc("2026-03-01", False)
    check(p["changed"] == [] and dirty() is None, "xem trước không có gì đổi: tự xoá dấu (khỏi phải bấm Tính lại)")
    vou("BN", "2026-03-25", [("6427", "1122", 10, None)], 25900, bk, "1122", post=False)
    check(dirty() is None, "lưu nháp: không đánh dấu (chưa vào sổ cái)")
    print("XONG", state())

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from fiscal_periods where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"),
          sql("select count(*) from fx_book_state"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
