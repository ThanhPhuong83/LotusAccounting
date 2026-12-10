import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state123.json")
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

H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]

# Thử live C2: nhập sao kê ngân hàng XML ISO 20022 camt.053 (kèm camt.054), cùng màn đối chiếu ngân hàng như MT940.
# Dọn: xoá dữ liệu công ty thử, KHÔNG xoá audit_log.



def raw_post(path, body):
    req = urllib.request.Request(B + path, method="POST", headers={**H, "Content-Type": "application/json"}, data=json.dumps(body).encode())
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.read(), dict(r.headers)
    except urllib.error.HTTPError as e:
        return e.code, e.read(), {}


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]

# Thử live: lệnh chi pain.001.001.03 từ giấy báo nợ → nhập sao kê camt.053 có EndToEndId → tự khớp đúng chứng từ (kể cả ngân hàng chi muộn hơn
# 5 ngày, hai chứng từ cùng số tiền); chứng từ người nhận chưa có số tài khoản bị chặn; xuất lại báo đã xuất; tải lại tệp.
ACC = "0011000123456"


def bn(date, amount, partner, desc):
    return call("POST", "/vouchers", {"voucher_type": "BN", "voucher_date": date, "description": desc, "currency": "VND", "exchange_rate": 1, "partner_id": partner,
                                      "bank_account_id": st["bank"], "header_account": "1121", "post": True,
                                      "lines": [{"debit_account": "331", "credit_account": "1121", "amount": amount, "description": desc, "partner_id": partner}]})


if step == "run":
    cid = call("POST", "/companies", {"code": "T123", "name": "Công ty Thử Lệnh Chi", "tax_code": "0109123123", "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Số tài khoản", "Ngân hàng"],
                         [["NCC1", "Công ty Cổ phần Hoà Bình", "x", "1903 4567 8901", "Techcombank"], ["NCC2", "Nhà cung cấp chưa có TK", "x", "", ""]]))
    imp("bank-accounts", xlsx(["Mã", "Số tài khoản", "Ngân hàng", "TK kế toán", "Loại tiền"], [["VCB", ACC, "Vietcombank", "1121", "VND"]]))
    st["bank"] = int(sql(f"select id from bank_accounts where company_id = {cid}")); save()
    P = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1121", 500_000_000, ""], ["4111", "", 500_000_000]]))
    b1 = bn("2026-12-01", 15_000_000, P["NCC1"], "Trả tiền hàng HĐ 123")
    b2 = bn("2026-12-08", 15_000_000, P["NCC1"], "Trả tiền hàng HĐ 124")
    b3 = bn("2026-12-08", 7_000_000, P["NCC2"], "Trả NCC2")
    no = {v["id"]: v["voucher_no"] for v in (call("GET", f"/vouchers/{x['id']}")["header"] for x in (b1, b2, b3))}

    c = call("GET", f"/payment-orders/candidates?bankAccountId={st['bank']}&from=2026-12-01&to=2026-12-31")
    rows = {r["voucher_id"]: r for r in c["rows"]}
    check(len(rows) == 3 and rows[b1["id"]]["problem"] is None and "số tài khoản" in (rows[b3["id"]]["problem"] or ""),
          "danh sách chứng từ chi: 3 giấy báo nợ, NCC2 chưa có số tài khoản bị báo lỗi")
    code, body, _ = raw_post("/payment-orders/export", {"bank_account_id": st["bank"], "execution_date": "2026-12-10", "voucher_ids": [b1["id"], b3["id"]]})
    check(code == 400 and "chưa có số tài khoản" in body.decode("utf-8"), f"xuất kèm chứng từ lỗi: chặn ({code})")
    code, body, hdr = raw_post("/payment-orders/export", {"bank_account_id": st["bank"], "execution_date": "2026-12-10", "voucher_ids": [b1["id"], b2["id"]]})
    check(code == 200, f"xuất lệnh chi 2 chứng từ ({code} {body[:200]})")
    xml = body.decode("utf-8")
    import xml.etree.ElementTree as ET
    ns = {"p": "urn:iso:std:iso:20022:tech:xsd:pain.001.001.03"}
    root = ET.fromstring(body)
    e2e = [e.text for e in root.findall(".//p:EndToEndId", ns)]
    check(root.find(".//p:GrpHdr/p:NbOfTxs", ns).text == "2" and root.find(".//p:GrpHdr/p:CtrlSum", ns).text == "30000000"
          and e2e == [no[b1["id"]], no[b2["id"]]] and root.find(".//p:DbtrAcct//p:Id/p:Othr/p:Id", ns).text == ACC
          and root.find(".//p:ReqdExctnDt", ns).text == "2026-12-10",
          f"tệp pain.001: 2 giao dịch, tổng 30 tr, EndToEndId = số chứng từ {e2e}, tài khoản chi, ngày chi")
    check("Cong ty Co phan Hoa Binh" in xml and "190345678901" in xml and "Hoà" not in xml, "tên người nhận bỏ dấu, số tài khoản chỉ chữ số")
    c = call("GET", f"/payment-orders/candidates?bankAccountId={st['bank']}&from=2026-12-01&to=2026-12-31")
    check(all(r["last_msg_id"] for r in c["rows"] if r["voucher_id"] in (b1["id"], b2["id"])), "chứng từ đã xuất hiện mã lệnh")
    orders = call("GET", f"/payment-orders?bankAccountId={st['bank']}")
    check(len(orders) == 1 and orders[0]["tx_count"] == 2 and orders[0]["total"] == 30_000_000, "lịch sử lệnh chi")
    status, again = raw_get(f"/payment-orders/{orders[0]['id']}/xml")
    check(status == 200 and again == body, "tải lại đúng tệp đã xuất")

    # Sao kê camt.053: ngân hàng chi cả hai ngày 10/12 (cùng 15 tr) — dòng đầu mang EndToEndId của chứng từ 08/12, dòng sau của chứng từ 01/12 (lệch 9 ngày).
    def ntry(amount, ref, e2e):
        return (f"<Ntry><Amt Ccy=\"VND\">{amount}</Amt><CdtDbtInd>DBIT</CdtDbtInd><Sts><Cd>BOOK</Cd></Sts><BookgDt><Dt>2026-12-10</Dt></BookgDt>"
                f"<AcctSvcrRef>{ref}</AcctSvcrRef><NtryDtls><TxDtls><Refs><AcctSvcrRef>{ref}</AcctSvcrRef><EndToEndId>{e2e}</EndToEndId></Refs>"
                f"<RmtInf><Ustrd>CK {e2e}</Ustrd></RmtInf></TxDtls></NtryDtls></Ntry>")
    camt = ("<?xml version=\"1.0\" encoding=\"UTF-8\"?><Document xmlns=\"urn:iso:std:iso:20022:tech:xsd:camt.053.001.02\"><BkToCstmrStmt>"
            "<GrpHdr><MsgId>S1</MsgId><CreDtTm>2026-12-10T20:00:00</CreDtTm></GrpHdr><Stmt><Id>S1210</Id>"
            f"<Acct><Id><Othr><Id>{ACC}</Id></Othr></Id><Ccy>VND</Ccy></Acct>"
            + ntry(15000000, "FT001", no[b2["id"]]) + ntry(15000000, "FT002", no[b1["id"]]) + "</Stmt></BkToCstmrStmt></Document>")
    r = call("POST", f"/bank-statements/import?bankAccountId={st['bank']}", files=("vcb.xml", camt.encode("utf-8")))
    got = sql(f"select string_agg(reference||'>'||client_reference||'>'||coalesce(voucher_id::text,'-'), ' ' order by line_no) from bank_statement_lines where statement_id = {r['id']}")
    print("   dòng sao kê:", got)
    check(r["matched"] == 2 and got == f"FT001>{no[b2['id']]}>{b2['id']} FT002>{no[b1['id']]}>{b1['id']}",
          "tự khớp theo EndToEndId: đúng chứng từ (không theo ngày gần nhất), chứng từ 01/12 lệch 9 ngày vẫn khớp")
    orders = call("GET", f"/payment-orders?bankAccountId={st['bank']}")
    check(orders[0]["matched"] == 2, "lịch sử lệnh chi: 2 giao dịch đã khớp sao kê")
    code, body, _ = raw_post("/payment-orders/export", {"bank_account_id": st["bank"], "execution_date": "2026-12-11", "voucher_ids": [b2["id"]]})
    check(code == 200 and len(call("GET", f"/payment-orders?bankAccountId={st['bank']}")) == 2, "xuất lại chứng từ đã xuất được (màn hỏi xác nhận)")
    print("XONG")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from payment_orders where company_id = {cid}; delete from bank_statements where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
