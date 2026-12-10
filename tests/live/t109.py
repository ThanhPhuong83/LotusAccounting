import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state109.json")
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




def stmt(sid, acct, day, opening, closing, entries, ccy="VND"):
    return (f"<Stmt><Id>{sid}</Id><Acct><Id><Othr><Id>{acct}</Id></Othr></Id><Ccy>{ccy}</Ccy></Acct>"
            f"<Bal><Tp><CdOrPrtry><Cd>OPBD</Cd></CdOrPrtry></Tp><Amt Ccy=\"{ccy}\">{opening}</Amt><CdtDbtInd>CRDT</CdtDbtInd><Dt><Dt>{day}</Dt></Dt></Bal>"
            f"<Bal><Tp><CdOrPrtry><Cd>CLBD</Cd></CdOrPrtry></Tp><Amt Ccy=\"{ccy}\">{closing}</Amt><CdtDbtInd>CRDT</CdtDbtInd><Dt><Dt>{day}</Dt></Dt></Bal>"
            + "".join(entries) + "</Stmt>")


def ntry(amount, ind, day, ref=None, tx="", info=None, sts="BOOK", ccy="VND"):
    return (f"<Ntry><Amt Ccy=\"{ccy}\">{amount}</Amt><CdtDbtInd>{ind}</CdtDbtInd><Sts><Cd>{sts}</Cd></Sts><BookgDt><Dt>{day}</Dt></BookgDt>"
            + (f"<AcctSvcrRef>{ref}</AcctSvcrRef>" if ref else "") + (f"<AddtlNtryInf>{info}</AddtlNtryInf>" if info else "")
            + (f"<NtryDtls>{tx}</NtryDtls>" if tx else "") + "</Ntry>")


def txd(text, party=None, side="Dbtr", e2e=None, amount=None, ind=None):
    return ("<TxDtls>" + (f"<Refs><EndToEndId>{e2e}</EndToEndId></Refs>" if e2e else "")
            + (f"<Amt Ccy=\"VND\">{amount}</Amt><CdtDbtInd>{ind}</CdtDbtInd>" if amount else "")
            + (f"<RltdPties><{side}><Pty><Nm>{party}</Nm></Pty></{side}></RltdPties>" if party else "")
            + f"<RmtInf><Ustrd>{text}</Ustrd></RmtInf></TxDtls>")


def doc(*stmts, kind="camt.053.001.08", root="BkToCstmrStmt"):
    return (f"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<Document xmlns=\"urn:iso:std:iso:20022:tech:xsd:{kind}\"><{root}>"
            f"<GrpHdr><MsgId>T095</MsgId><CreDtTm>2026-03-03T06:00:00</CreDtTm></GrpHdr>" + "".join(stmts) + f"</{root}></Document>")



# Thử live ERP-CAMT-FX: sao kê camt tài khoản USD có giao dịch ghi bằng EUR / JPY — lấy số quy đổi USD ở AmtDtls, ghi kèm số gốc; không có số quy đổi → bỏ qua.
ACC = "0071000123456"
ENTRIES = [
    # EUR kèm TxAmt USD ở AmtDtls của Ntry.
    ("<Ntry><Amt Ccy=\"EUR\">1000.00</Amt><CdtDbtInd>CRDT</CdtDbtInd><Sts><Cd>BOOK</Cd></Sts><BookgDt><Dt>2026-03-05</Dt></BookgDt>"
     "<AcctSvcrRef>FX01</AcctSvcrRef><AmtDtls><InstdAmt><Amt Ccy=\"EUR\">1000.00</Amt></InstdAmt><TxAmt><Amt Ccy=\"USD\">1085.00</Amt></TxAmt></AmtDtls>"
     "<NtryDtls><TxDtls><RltdPties><Dbtr><Pty><Nm>EURO BUYER GMBH</Nm></Pty></Dbtr></RltdPties><RmtInf><Ustrd>INV 77</Ustrd></RmtInf></TxDtls></NtryDtls></Ntry>"),
    # Ntry USD gộp hai TxDtls EUR, mỗi cái có CntrValAmt USD → tách hai dòng.
    ("<Ntry><Amt Ccy=\"USD\">217.50</Amt><CdtDbtInd>DBIT</CdtDbtInd><Sts><Cd>BOOK</Cd></Sts><BookgDt><Dt>2026-03-05</Dt></BookgDt><AcctSvcrRef>FX02</AcctSvcrRef>"
     "<NtryDtls>"
     "<TxDtls><Amt Ccy=\"EUR\">100.00</Amt><AmtDtls><CntrValAmt><Amt Ccy=\"USD\">108.75</Amt></CntrValAmt></AmtDtls>"
     "<RltdPties><Cdtr><Pty><Nm>SUPPLIER ONE</Nm></Pty></Cdtr></RltdPties><RmtInf><Ustrd>PO 1</Ustrd></RmtInf></TxDtls>"
     "<TxDtls><Amt Ccy=\"EUR\">100.00</Amt><AmtDtls><CntrValAmt><Amt Ccy=\"USD\">108.75</Amt></CntrValAmt></AmtDtls>"
     "<RltdPties><Cdtr><Pty><Nm>SUPPLIER TWO</Nm></Pty></Cdtr></RltdPties><RmtInf><Ustrd>PO 2</Ustrd></RmtInf></TxDtls>"
     "</NtryDtls></Ntry>"),
    # JPY không có số quy đổi → bỏ qua.
    "<Ntry><Amt Ccy=\"JPY\">5000</Amt><CdtDbtInd>DBIT</CdtDbtInd><Sts><Cd>BOOK</Cd></Sts><BookgDt><Dt>2026-03-05</Dt></BookgDt></Ntry>",
]
CAMT = doc(stmt("FX0305", ACC, "2026-03-05", "5000.00", "5867.50", ENTRIES, ccy="USD"))


def up(bank, content, name, expect=200):
    return call("POST", f"/bank-statements/import?bankAccountId={bank}", files=(name, content.encode("utf-8")), expect=expect)


if step == "run":
    cid = call("POST", "/companies", {"code": "T109", "name": "Don vi thu sao ke camt ngoai te khac", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("bank-accounts", xlsx(["Mã", "Số tài khoản", "Ngân hàng", "TK kế toán", "Loại tiền"], [["VCB-USD", ACC, "Vietcombank", "1122", "USD"]]))
    bk = int(sql(f"select id from bank_accounts where company_id = {cid}"))
    r = up(bk, CAMT, "VCB_USD_0305.xml")
    check(r["format"] == "camt.053" and r["lines"] == 3 and r["opening"] == 5000 and r["closing"] == 5867.5,
          f"3 giao dịch theo USD (EUR quy đổi, tách 2 dòng), số dư đầu / cuối USD ({r})")
    check(len(r["warnings"]) == 1 and "JPY" in r["warnings"][0] and "không ghi số quy đổi theo USD" in r["warnings"][0],
          f"JPY không có số quy đổi: bỏ qua + cảnh báo, không báo lệch số dư ({r['warnings']})")
    ln = sql(f"select string_agg(amount::numeric(18,2)||'|'||coalesce(counterparty,'-')||'|'||coalesce(description,'-'), ' # ' order by line_no) "
             f"from bank_statement_lines where statement_id = {r['id']}")
    check(ln == "1085.00|EURO BUYER GMBH|INV 77 (1.000 EUR) # -108.75|SUPPLIER ONE|PO 1 (100 EUR) # -108.75|SUPPLIER TWO|PO 2 (100 EUR)",
          f"dòng sao kê: số USD, diễn giải ghi kèm số gốc ({ln})")
    print("ALL OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
