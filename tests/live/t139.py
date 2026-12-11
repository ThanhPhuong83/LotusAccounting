import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: B03 hợp nhất kỳ có thoái vốn MẤT QUYỀN KIỂM SOÁT. M (tiền 2.000 tr) mua 80% S (tiền 1.000 tr) 01/2026 trả 800 tr cho người bán ngoài nhóm;
# 01/03 M trả S 50 tr (nội bộ, S ghi thu); S thu ngoài 100 tr (05); 30/06 M bán 50% S thu 700 tr (500 giá phí + 200 lãi), còn 30% → liên kết;
# 01/09 M trả S 30 tr (sau thoái vốn — không còn nội bộ), S thu ngoài thêm 100 tr (10). Kỳ vọng năm: tiền đầu kỳ 3.000 tr; tiền S tại 30/06 = 1.150 tr
# trừ vào chỉ tiêu 26; khoản 30 tr sau ngày thoái vốn không bị loại trừ; tiền cuối kỳ hợp nhất = tiền của M = 1.820 tr (B03 và B03I).

# Thử live (100): thoái vốn MẤT QUYỀN KIỂM SOÁT — M mua 80% S (01/2026, giá 800 tr = 80% VCSH 1.000 tr); S lãi 100 tr (03), 30/06 M bán 50% thu 700 tr
# (sổ riêng: lãi 200 tr, còn giá phí 300 tr chuyển 222), còn 30% → công ty liên kết; S lãi thêm 100 tr (09). Kỳ vọng: B01 31/12 không cộng S, 252 = 30% ×
# 1.100 + 30% × 100 = 360 tr, LNST = 80 + 150 (lãi thoái vốn hợp nhất 700 − 50% × 1.100) + 30 = 260 tr, cân; B02 năm: lãi tài chính 200 → 150, phần lãi
# liên kết 30 tr, CĐKKS 20 tr, công ty mẹ 260 tr; B02 6 tháng cuối chỉ 30 tr; kiểm các ràng buộc khi ghi.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state139.json")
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
    ok = code == expect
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


def company(code, name, tax):
    return call("POST", "/companies", {"code": code, "name": name, "tax_code": tax, "address": None, "phone": None, "email": None, "director": None,
                                       "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]


def pk(date, debit, credit, amount, desc, partner=None):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": desc, "currency": "VND",
                                      "exchange_rate": 1, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
                                      "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": desc, "partner_id": partner, "job_id": None}]})["id"]


M = 1_000_000

M = 1_000_000

if step == "run":
    m = company("T139M", "Cong ty me M", "0101000061"); st["cids"] = [m]; save()
    s = company("T139S", "Cong ty con S", "0101000062"); st["cids"] = [m, s]; save()
    H["X-Company-Id"] = str(m)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Mã số thuế"], [["CTS", "Cong ty con S", "x", "0101000062"], ["NBX", "Nguoi ban X", "x", ""]]))
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1111", 2_000 * M, ""], ["4111", "", 2_000 * M]]))
    ps = int(sql(f"select id from partners where company_id = {m} and code = 'CTS'"))
    px = int(sql(f"select id from partners where company_id = {m} and code = 'NBX'"))
    pk("2026-01-02", "221", "1111", 800 * M, "Mua 80% S", px)
    pk("2026-03-01", "6427", "1111", 50 * M, "Tra S phi dich vu", ps)
    pk("2026-06-30", "1111", "221", 500 * M, "Ban 50% S - gia phi", px)
    pk("2026-06-30", "1111", "515", 200 * M, "Ban 50% S - lai", px)
    pk("2026-06-30", "222", "221", 300 * M, "Con 30% S thanh lien ket")
    pk("2026-09-01", "6427", "1111", 30 * M, "Tra S phi dich vu sau thoai von", ps)
    H["X-Company-Id"] = str(s)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Mã số thuế"], [["CTM", "Cong ty me M", "x", "0101000061"]]))
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1111", 1_000 * M, ""], ["4111", "", 1_000 * M]]))
    pm = int(sql(f"select id from partners where company_id = {s} and code = 'CTM'"))
    pk("2026-03-01", "1111", "5113", 50 * M, "M tra phi dich vu", pm)
    pk("2026-05-01", "1111", "711", 100 * M, "Thu ngoai truoc thoai von")
    pk("2026-09-01", "1111", "5113", 30 * M, "M tra phi sau thoai von", pm)
    pk("2026-10-01", "1111", "711", 100 * M, "Thu ngoai sau thoai von")
    H.pop("X-Company-Id", None)
    call("POST", "/consolidation-links", {"parent_company_id": m, "subsidiary_company_id": s, "ownership_percent": 80, "acquisition_date": "2026-01-01",
                                          "investment_cost": 800 * M, "equity_at_acquisition": 1_000 * M, "goodwill_years": 10, "method": "full"})
    link = next(x["id"] for x in call("GET", "/consolidation-links") if x["parent_company_id"] == m and x["subsidiary_company_id"] == s)
    ids = f"{m},{s}"

    def rep(code, frm="2026-01-01", to="2026-12-31"):
        r = call("GET", f"/reports/financial-combined?code={code}&from={frm}&to={to}&companies={ids}&eliminate=true")
        return {x["code"]: x for x in r["lines"] if x["code"]}, r

    # Chưa thoái vốn: dòng tiền nội bộ cả năm bị loại (50 + 30), tiền cuối kỳ = tiền M + S.
    v, r = rep("B03")
    check(v["70"]["consolidated"] == (1_820 + 1_280) * M, f"trước khi ghi thoái vốn: tiền cuối kỳ hợp nhất = M + S {v['70']['consolidated']:,.0f}")

    call("POST", f"/consolidation-links/{link}/changes", {"change_date": "2026-06-30", "ownership_percent": 30, "consideration": 700 * M, "loses_control": True,
                                                         "note": "Ban 50%"})
    for code in ("B03", "B03I"):
        v, r = rep(code)
        print(f"   {code}:", {k: v[k]["consolidated"] for k in ("26", "30", "50", "60", "70")}, r["elimination_notes"][-1:] if r["elimination_notes"] else "")
        check(v["60"]["consolidated"] == 3_000 * M, f"{code}: tiền đầu kỳ cộng cả S (3.000 tr)")
        check(v["26"]["elimination"] == -1_150 * M and v["26"]["consolidated"] == (500 - 1_150) * M,
              f"{code}: tiền của S tại 30/06 (1.150 tr) trừ vào chỉ tiêu 26")
        check(v["70"]["consolidated"] == 1_820 * M, f"{code}: tiền cuối kỳ hợp nhất = tiền của M 1.820 tr (khoản 30 tr sau thoái vốn không loại trừ)")
        check(any(e["kind"] == "disposed-cash" and e["company"] == "T139S" for e in r["eliminations"])
              and any("trừ vào chỉ tiêu 26" in n for n in r["elimination_notes"]), f"{code}: dòng loại trừ + ghi chú tiền của công ty con thoái vốn")
    v, r = rep("B03", frm="2026-07-01")
    check([c["code"] for c in r["companies"]] == ["T139M"] and v["70"]["total"] == 1_820 * M and v["60"]["total"] == 1_850 * M,
          "B03 6 tháng cuối: không cộng S, tiền đầu kỳ 1.850 tr → cuối kỳ 1.820 tr")
    print("XONG")

elif step == "clean":
    for cid in st.get("cids", []):
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from consolidation_links"))
    if os.path.exists(SP):
        os.remove(SP)
