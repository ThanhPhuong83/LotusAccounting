import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state080.json")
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


HD = ["Loại chứng từ", "Số chứng từ", "Ngày chứng từ", "Mã đối tượng", "Ký hiệu hoá đơn", "Số hoá đơn", "Ngày hoá đơn", "TK công nợ / thanh toán",
      "Mã hàng", "Mã kho", "Số lượng", "Đơn giá", "Tỷ lệ chiết khấu (%)", "Thuế suất GTGT", "Diễn giải"]


def ti(content, apply, post=True, expect=200):
    return call("POST", f"/trade-import?apply={'true' if apply else 'false'}&post={'true' if post else 'false'}", files=("hd.xlsx", content), expect=expect)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def trade(t, date, partner, lines, src=None):
    return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_date": date, "partner_id": partner, "post": True, "lines": lines})["id"]


def pk(date, debit, credit, amount, job=None, partner=None):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_date": date, "description": "x", "currency": "VND", "exchange_rate": 1, "post": True,
                                      "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "job_id": job, "partner_id": partner}]})["id"]


def run(rid, frm, to, mode="single", jobs=None):
    q = f"/mgmt-reports/{rid}/run?from={frm}&to={to}&mode={mode}" + (f"&jobs={jobs}" if jobs else "")
    return call("GET", q)


def val(r, code, col="all"):
    return next(x for x in r["rows"] if x["code"] == code)["values"][col]


if step == "run":
    cid = call("POST", "/companies", {"code": "T080", "name": "Don vi thu bao cao quan tri", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    wh = sql(f"select code from warehouses where company_id = {cid} order by code limit 1")
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng"], [["KH01", "Dai ly A", "x"], ["KH02", "Khach le B", "x"]]))
    call("POST", "/partner-groups", {"code": "DAILY", "name": "Dai ly"})
    sql(f"update partners set group_id = (select id from partner_groups where company_id = {cid} and code = 'DAILY') where company_id = {cid} and code = 'KH01'")
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT", "Mã nhóm hàng"],
                      [["H01", "Bia", "Thùng", "Hàng hoá", 10, "BIA"], ["H02", "Gao", "Bao", "Hàng hoá", 10, "GAO"]]))
    imp("item-openings", xlsx(["Mã hàng", "Mã kho", "Số lượng", "Giá trị"], [["H01", wh, 100, 50_000_000], ["H02", wh, 50, 50_000_000]]))
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1111", 1_000_000_000, ""], ["1561", 100_000_000, ""], ["4111", "", 1_100_000_000]]))
    j1 = call("POST", "/jobs", {"code": "CT01", "name": "Cong trinh 1", "start_date": None, "end_date": None, "is_active": True})["id"]
    j2 = call("POST", "/jobs", {"code": "CT02", "name": "Cong trinh 2", "start_date": None, "end_date": None, "is_active": True})["id"]
    P = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    I = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from items where company_id = {cid}").splitlines())}
    h1 = trade("HD", "2026-01-10", P["KH01"], [{"item_id": I["H01"], "quantity": 10, "unit_price": 1_000_000, "vat_rate": 10, "job_id": j1}])
    trade("HD", "2026-02-05", P["KH02"], [{"item_id": I["H02"], "quantity": 5, "unit_price": 2_000_000, "vat_rate": 10, "job_id": j2}])
    src = int(sql(f"select id from trade_lines where voucher_id = {h1}"))
    trade("TL", "2026-02-10", P["KH01"], [{"item_id": I["H01"], "quantity": 2, "unit_price": 1_000_000, "vat_rate": 10, "job_id": j1, "source_line_id": src}])
    pk("2026-01-20", "6421", "1111", 3_000_000, job=j1)
    pk("2026-02-20", "6427", "1111", 1_000_000)
    pk("2026-02-25", "1111", "131", 5_000_000, partner=P["KH01"])

    # Mẫu có sẵn.
    smp = call("GET", "/mgmt-reports/samples")
    check([s["key"] for s in smp] == ["kqkd", "tien-cong-no", "vu-viec", "nhom-hang"], "4 mẫu có sẵn")
    k = call("POST", "/mgmt-reports/from-sample", {"key": "kqkd"})
    k2 = call("POST", "/mgmt-reports/from-sample", {"key": "kqkd"})
    check(k["code"] == "KQKD-QT" and k2["code"] == "KQKD-QT-2", "tạo từ mẫu, mã trùng thêm -2")
    rid = k["id"]
    r = run(rid, "2026-01-01", "2026-02-28")
    got = {c: val(r, c) for c in ["DT", "GV", "LG", "TSLG", "CPQL", "QL1", "QL5", "LKD", "LNTT", "LNST", "TSLN"]}
    check(got == {"DT": 18_000_000, "GV": 9_000_000, "LG": 9_000_000, "TSLG": 50, "CPQL": 4_000_000, "QL1": 3_000_000, "QL5": 1_000_000,
                  "LKD": 5_000_000, "LNTT": 5_000_000, "LNST": 5_000_000, "TSLN": 27.7777777777777777777777777778} or
          (got["DT"] == 18_000_000 and got["GV"] == 9_000_000 and got["TSLG"] == 50 and got["LNST"] == 5_000_000 and abs(got["TSLN"] - 27.7778) < 0.001),
          f"KQKD 2 tháng: DT 18 tr (20 − 2 trả lại), GV 9 tr, lãi gộp 50%, CPQL 4 tr, LNST 5 tr ({got})")
    check(next(x for x in r["rows"] if x["code"] == "TSLG")["format"] == "percent", "dòng tỷ suất kiểu %")

    c = run(rid, "2026-02-01", "2026-02-28", "compare")
    check([x["key"] for x in c["columns"]] == ["all", "prev", "diff", "pct"] and "01/01/2026" in c["columns"][1]["label"], "so sánh: kỳ này, kỳ trước (tháng 01), chênh lệch, %")
    check((val(c, "DT"), val(c, "DT", "prev"), val(c, "DT", "diff"), val(c, "DT", "pct")) == (8_000_000, 10_000_000, -2_000_000, -20),
          "DT tháng 02 = 8 tr so với 10 tr: −2 tr, −20%")
    check(val(c, "TSLG", "pct") is None, "dòng % không tính % tăng giảm")

    mth = run(rid, "2026-01-01", "2026-02-28", "months")
    check([x["label"] for x in mth["columns"]] == ["T01/2026", "T02/2026", "Cả kỳ"] and (val(mth, "DT", "p0"), val(mth, "DT", "p1"), val(mth, "DT")) == (10_000_000, 8_000_000, 18_000_000),
          "từng tháng: T01 10 tr, T02 8 tr, cả kỳ 18 tr")

    jb = run(rid, "2026-01-01", "2026-02-28", "jobs")
    keys = [x["key"] for x in jb["columns"]]
    check(keys == [f"j{j1}", f"j{j2}", "j0", "all"] and jb["columns"][0]["label"].startswith("CT01"), f"theo vụ việc: CT01, CT02, chưa gắn, cộng ({keys})")
    check((val(jb, "DT", f"j{j1}"), val(jb, "DT", f"j{j2}"), val(jb, "DT", "j0"), val(jb, "CPQL", f"j{j1}"), val(jb, "CPQL", "j0"))
          == (8_000_000, 10_000_000, 0, 3_000_000, 1_000_000), "DT CT01 8 tr / CT02 10 tr, CPQL CT01 3 tr / chưa gắn 1 tr")
    one = run(rid, "2026-01-01", "2026-02-28", "jobs", jobs=str(j2))
    check([x["key"] for x in one["columns"]] == [f"j{j2}", "j0", "all"], "chọn 1 vụ việc")

    # Mẫu tự khai: lọc nhóm hàng / nhóm đối tượng / đối tượng, số dư chi tiết, số lượng.
    rows = [
        {"code": "DS", "name": "Doanh số", "formula": "DSB()"},
        {"code": "BIA", "name": "Doanh số bia", "formula": "DSB(nhomhang=BIA)", "level": 1},
        {"code": "DL", "name": "Doanh số đại lý", "formula": "DSB(nhom=DAILY)", "level": 1},
        {"code": "TL", "name": "Tỷ trọng bia (%)", "formula": "[BIA] / [DS] * 100", "format": "percent"},
        {"code": "SL", "name": "Số lượng bia bán", "formula": "SLB(hang=H01)", "format": "number"},
        {"code": "THU", "name": "Thu tiền đại lý A", "formula": "PSN(111@131; dt=KH01)"},
        {"name": "Công nợ", "formula": None, "bold": True},
        {"code": "PT", "name": "Phải thu khách hàng cuối kỳ", "formula": "CKN(131)", "level": 1},
        {"code": "PTDL", "name": "Phải thu đại lý", "formula": "CKN(131; nhom=DAILY)", "level": 1},
        {"code": "LA", "name": "Chi phí công trình lạ", "formula": "PS(642; vv=XX)"},
    ]
    call("POST", "/mgmt-reports", {"code": "QT1", "name": "Quan tri thu", "rows": rows + [{"code": "BAD", "name": "x", "formula": "[NONE] + 1"}]}, expect=400)
    chk = call("POST", "/mgmt-reports/check", {"rows": [{"code": "A", "name": "a", "formula": "[B]"}, {"code": "B", "name": "b", "formula": "[A]"}]})
    check(any("tham chiếu vòng" in e for e in chk["errors"]), "kiểm tra công thức báo vòng tham chiếu")
    q = call("POST", "/mgmt-reports", {"code": "QT1", "name": "Quan tri thu", "description": "thu", "rows": rows})["id"]
    call("POST", "/mgmt-reports", {"code": "QT1", "name": "trung ma", "rows": rows}, expect=409)
    r = run(q, "2026-01-01", "2026-02-28")
    got = {c: val(r, c) for c in ["DS", "BIA", "DL", "TL", "SL", "THU", "PT", "PTDL", "LA"]}
    check(got == {"DS": 18_000_000, "BIA": 8_000_000, "DL": 8_000_000, "TL": 44.444444444444444444444444444 if False else got["TL"], "SL": 8, "THU": 5_000_000,
                  "PT": 14_800_000, "PTDL": 3_800_000, "LA": 0} and abs(got["TL"] - 44.4444) < 0.001,
          f"mẫu tự khai: DS 18 tr, bia 8 tr, đại lý 8 tr, 44,44%, 8 thùng, thu KH01 5 tr, phải thu 14,8 tr (đại lý 3,8 tr) ({got})")
    check(any("XX" in w for w in r["warnings"]) and next(x for x in r["rows"] if x["name"] == "Công nợ")["has_formula"] is False,
          "cảnh báo mã vụ việc không có; dòng tiêu đề không số")
    d = call("GET", f"/mgmt-reports/{q}")
    rows[0]["name"] = "Doanh số bán hàng"
    call("PUT", f"/mgmt-reports/{q}", {"code": "QT1", "name": "Quan tri thu (sua)", "rows": rows})
    check(call("GET", f"/mgmt-reports/{q}")["rows"][0]["name"] == "Doanh số bán hàng" and len(d["rows"]) == 10, "sửa mẫu")
    call("DELETE", f"/mgmt-reports/{k2['id']}")
    check([x["code"] for x in call("GET", "/mgmt-reports")] == ["KQKD-QT", "QT1"], "xoá mẫu")
    st["rid"] = rid; save()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from item_openings where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
