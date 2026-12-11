import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: sổ nhật ký mua hàng (S03a3-DN) / bán hàng (S03a4-DN) — chỉ mua chịu (Có 331) / bán chịu (Nợ 131), chia cột 156 / 152 / TK khác,
# 5111 / 5112 / 5113 / TK khác; bỏ mua / bán trả tiền ngay, thanh toán; tổng khớp sổ cái. Chạy: python -I tests/live/t144.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state144.json")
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


def trade(t, date, partner, lines, header=None):
    return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                            "partner_name": None, "partner_address": None, "contact_person": None, "description": f"{t} {date}",
                                            "header_account": header, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None,
                                            "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
                                            "lines": [{"item_id": it, "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10,
                                                       "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "quantity": q,
                                                       "unit_price": p, "order_line_id": None} for it, q, p in lines]})["id"]


def gl(t, date, debit, credit, amount, partner):
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": f"{t} {debit}/{credit}",
                                      "currency": "VND", "exchange_rate": 1, "bank_account_id": None, "header_account": None, "attachments_count": 0,
                                      "post": True, "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": None,
                                                               "partner_id": partner, "job_id": None}]})["id"]


def journal(kind, account=None, expect=200):
    q = f"/reports/trade-journal?kind={kind}&from=2026-02-01&to=2026-02-28" + (f"&account={account}" if account else "")
    return call("GET", q, expect=expect)


if step == "run":
    cid = call("POST", "/companies", {"code": "T144", "name": "Don vi thu nhat ky mua ban", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Khách hàng"],
                         [["NCC01", "Nha cung cap 1", "x", ""], ["NCC02", "Nha cung cap 2", "x", ""], ["KH01", "Khach 1", "", "x"], ["KH02", "Khach 2", "", "x"]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    item = lambda c, t: call("POST", "/items", {"code": c, "name": f"Hang {c}", "unit": "Cái", "item_type": t, "vat_rate": 10, "is_active": True,
                                                 "cost_method": "average"})["id"]
    g, m, s = item("G144", "goods"), item("M144", "material"), item("S144", "service")

    mh1 = trade("MH", "2026-02-02", pid["NCC01"], [(g, 10, 100_000)])
    mh2 = trade("MH", "2026-02-03", pid["NCC01"], [(m, 5, 200_000)])
    trade("MH", "2026-02-04", pid["NCC02"], [(g, 1, 50_000)], header="1111")
    pk = gl("PK", "2026-02-05", "6427", "331", 500_000, pid["NCC02"])
    gl("PC", "2026-02-06", "331", "1111", 1_000_000, pid["NCC01"])
    hd1 = trade("HD", "2026-02-10", pid["KH01"], [(g, 4, 300_000)])
    hd2 = trade("HD", "2026-02-11", pid["KH01"], [(s, 1, 2_000_000)])
    trade("HD", "2026-02-12", pid["KH02"], [(g, 1, 300_000)], header="1111")
    gl("PT", "2026-02-15", "1111", "131", 1_000_000, pid["KH01"])

    pj = journal("purchase")
    for r in pj["rows"]:
        print("  ", [r[k] for k in ("voucher_no", "contra_account", "goods", "material", "other_account", "other_amount", "amount", "partner_name")])
    check(sorted({r["voucher_id"] for r in pj["rows"]}) == sorted([mh1, mh2, pk]), "nhật ký mua: chỉ MH mua chịu + PK Có 331 (bỏ MH trả tiền mặt, phiếu chi)")
    by = {(r["voucher_id"], r["contra_account"][:3]): r for r in pj["rows"]}
    check(by[(mh1, "156")]["goods"] == 1_000_000 and by[(mh1, "156")]["material"] == 0, "MH1: cột Hàng hoá 1.000.000")
    check(by[(mh2, "152")]["material"] == 1_000_000, "MH2: cột Nguyên liệu, vật liệu 1.000.000")
    check(by[(mh1, "133")]["other_account"].startswith("133") and by[(mh1, "133")]["other_amount"] == 100_000, "thuế GTGT đầu vào vào cột TK khác")
    check(by[(pk, "642")]["other_amount"] == 500_000 and by[(pk, "642")]["partner_name"] == "Nha cung cap 2", "PK Nợ 6427 / Có 331: TK khác, người bán")
    check(pj["total"] == 2_700_000 and all(r["amount"] == r["goods"] + r["material"] + r["other_amount"] for r in pj["rows"]),
          "tổng phải trả 2.700.000 = cộng các cột từng dòng")
    gl331 = float(sql(f"select sum(credit) from ledger_entries where company_id = {cid} and account like '331%' and contra_account not like '11%' "
                      f"and posting_date between '2026-02-01' and '2026-02-28'"))
    check(gl331 == pj["total"], f"khớp sổ cái: Có 331 không đối ứng tiền = {gl331:,.0f}")

    sj = journal("sale")
    for r in sj["rows"]:
        print("  ", [r[k] for k in ("voucher_no", "contra_account", "goods", "finished", "service", "other_account", "other_amount", "amount")])
    check(sorted({r["voucher_id"] for r in sj["rows"]}) == sorted([hd1, hd2]), "nhật ký bán: chỉ HD bán chịu (bỏ bán thu tiền mặt, phiếu thu, giá vốn)")
    check({c["account"][:4]: c["amount"] for c in sj["by_contra"]} == {"3331": 320_000, "5111": 1_200_000, "5113": 2_000_000},
          "theo TK: 5111 1.200.000, 5113 2.000.000, 3331 320.000")
    check(sum(r["goods"] for r in sj["rows"]) == 1_200_000 and sum(r["service"] for r in sj["rows"]) == 2_000_000
          and sum(r["other_amount"] for r in sj["rows"]) == 320_000 and sj["total"] == 3_520_000, "cột hàng hoá / dịch vụ / TK khác, tổng phải thu 3.520.000")
    check(journal("sale", "131")["total"] == 3_520_000 and journal("purchase", "3319")["rows"] == [], "lọc theo TK (131; TK con không có phát sinh → rỗng)")
    journal("sale", "511", expect=400)
    journal("purchase", "131", expect=400)
    call("GET", "/reports/trade-journal?kind=x&from=2026-02-01&to=2026-02-28", expect=400)
    print("XONG t144")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
