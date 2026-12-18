import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông THUẾ GTGT NHIỀU KỲ (docs/CHAY_THONG_QUY_TRINH_20261218.md), khai theo tháng: tháng 9 mua nhiều hơn bán → [43] chuyển kỳ sau → khấu trừ cuối kỳ
# → nộp tờ khai → tháng 10 [22] lấy [43] tháng 9, phải nộp → khấu trừ → nộp thuế → phát hiện sót hoá đơn bán tháng 9 → tờ khai bổ sung tháng 9 ([43] giảm)
# → tháng 11 khai điều chỉnh giảm [37] theo tờ khai bổ sung → nộp thuế; theo dõi nộp thuế, tiền chậm nộp. Các phép kiểm không dừng ở lỗi đầu.
# Chạy: python tests/live/t376.py run | clean. Đơn vị T376.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state376.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
bad = []


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q], capture_output=True, text=True, encoding="utf-8")
    return (r.stdout + r.stderr).strip()


def call(method, path, body=None, expect=200, files=None):
    data, headers = None, dict(H)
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
            code, txt = r.status, r.read().decode("utf-8", "replace")
    except urllib.error.HTTPError as e:
        code, txt = e.code, e.read().decode("utf-8")
    good = code in expect if isinstance(expect, tuple) else code == expect
    if not good or code >= 400:
        print(f"{'OK ' if good else 'BAD'} {method} {path} -> {code} {txt[:400]}")
    if not good:
        save(); print("DỪNG: bước trên không làm được"); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        bad.append(msg)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
if step == "run":
    cid = call("POST", "/companies", {"code": "T376", "name": "Đơn vị thử thuế GTGT nhiều kỳ", "tax_code": "0109876576", "address": "1 Đường Thử, Hà Nội", "phone": None,
                                      "email": None, "director": "Nguyễn Văn A", "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    call("PUT", "/system/settings", {"vat_period": "M"}, expect=(200, 204))
    wh = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    bank = call("POST", "/bank-accounts", {"code": "VCB", "account_no": "0011002276", "bank_name": "VCB", "branch": None, "gl_account": "1121", "currency": "VND", "is_active": True})["id"]
    P = lambda code, name, **k: call("POST", "/partners", {"code": code, "name": name, "is_active": True, **k})["id"]
    ncc, kh = P("NCC1", "Nhà cung cấp", is_supplier=True, tax_code="0101234567"), P("KH1", "Khách hàng", is_customer=True, tax_code="0107654321")
    hh = call("POST", "/items", {"code": "HH1", "name": "Hàng hoá", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"})["id"]

    def gl(acc, to=None, frm=None):
        d = (f" and posting_date <= '{to}'" if to else "") + (f" and posting_date >= '{frm}'" if frm else "")
        return round(float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account like '{acc}%'{d}") or 0))

    def gv(t, d, lines, desc, partner=None, bank_id=None, header=None):
        return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": partner, "partner_name": None,
                                          "partner_address": None, "contact_person": None, "description": desc, "currency": None, "exchange_rate": None,
                                          "bank_account_id": bank_id, "header_account": header, "attachments_count": 0, "post": True,
                                          "lines": [{"debit_account": x[0], "credit_account": x[1], "amount": x[2], "description": desc, "partner_id": partner, "job_id": None,
                                                     "vat_rate": None, "vat_base": None} for x in lines]})["id"]

    seq = [0]
    def tv(t, date, qty, price, partner, header):
        seq[0] += 1
        b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None, "partner_address": None,
             "contact_person": None, "description": f"{t} {date}", "header_account": header, "invoice_series": "C26TAA" if t == "HD" else "C26TBB",
             "invoice_no": None if t == "HD" else f"{seq[0]:07d}", "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0, "post": True,
             "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None,
             "lines": [{"item_id": hh, "quantity": qty, "unit_price": price, "warehouse_id": wh, "to_warehouse_id": None, "description": None, "discount_rate": None,
                        "discount_amount": None, "account": None, "job_id": None, "order_line_id": None, "vat_rate": 10}]}
        return call("POST", "/trade-vouchers", b)["id"]

    def ret(m):
        last = {9: 30, 10: 31, 11: 30}[m]
        return call("GET", f"/tax/vat-return?from=2026-{m:02d}-01&to=2026-{m:02d}-{last}")

    V = lambda r, *ks: [round(float(r["values"].get(k) or 0)) for k in ks]
    filing = lambda m: call("POST", "/tax-filings", {"form": "01/GTGT", "period_kind": "M", "year": 2026, "period": m})
    file_ = lambda fid, d, no: call("POST", f"/tax-filings/{fid}/file", {"filed_at": d, "transaction_no": no, "note": None}, expect=(200, 204))
    kt = lambda m: call("POST", "/period-end/run", {"job": "vat-offset", "year": 2026, "month": m})

    gv("BC", "2026-09-01", [("1121", "4111", 1000000000)], "Góp vốn", bank_id=bank, header="1121")

    # ---- Tháng 9: mua 200 × 1tr (GTGT 20tr), bán 50 × 2tr (GTGT 10tr) → được khấu trừ chuyển kỳ sau 10tr
    tv("MH", "2026-09-10", 200, 1000000, ncc, "331")
    tv("HD", "2026-09-20", 50, 2000000, kh, "131")
    r9 = ret(9)
    check(V(r9, "22", "25", "28", "40", "41", "43") == [0, 20000000, 10000000, 0, 10000000, 10000000],
          f"01/GTGT tháng 9: [25] 20tr, [28] 10tr → [41] = [43] 10tr chuyển kỳ sau ({V(r9, '22', '25', '28', '40', '41', '43')})")
    kt(9)
    check(gl("1331") == 10000000 and gl("33311") == 0, f"khấu trừ tháng 9: Nợ 33311 / Có 1331 10tr, 1331 còn 10tr ({gl('1331')}, {gl('33311')})")
    f9 = filing(9)
    file_(f9["id"], "2026-10-15", "T9-0001")

    # ---- Tháng 10: mua 50 × 1tr (5tr), bán 100 × 3tr (30tr) → [22] 10tr, phải nộp 15tr
    tv("MH", "2026-10-05", 50, 1000000, ncc, "331")
    tv("HD", "2026-10-10", 100, 3000000, kh, "131")
    r10 = ret(10)
    print("    nguồn [22] tháng 10:", r10.get("carry_source"))
    check(V(r10, "22", "25", "28", "36", "40", "43") == [10000000, 5000000, 30000000, 25000000, 15000000, 0],
          f"01/GTGT tháng 10: [22] 10tr (từ [43] tháng 9 đã nộp), [36] 25tr, phải nộp [40] 15tr ({V(r10, '22', '25', '28', '36', '40', '43')})")
    kt(10)
    check(gl("1331") == 0 and gl("33311") == -15000000, f"khấu trừ tháng 10: 1331 về 0, 33311 còn phải nộp 15tr ({gl('1331')}, {gl('33311')})")
    f10 = filing(10)
    file_(f10["id"], "2026-11-18", "T10-0001")
    ps = call("GET", "/tax/payment-status?asOf=2026-11-19")
    vrow = {r["period_end"][:10]: r for r in ps["rows"] if r["kind"] == "vat"}
    check(round(float(vrow["2026-10-31"]["unpaid"])) == 15000000 and vrow["2026-10-31"]["due"][:10] == "2026-11-20",
          f"theo dõi nộp thuế: GTGT tháng 10 còn nợ 15tr, hạn 20/11 ({vrow.get('2026-10-31', {}).get('unpaid')}, {vrow.get('2026-10-31', {}).get('due')})")
    pay = call("POST", "/tax/payments", {"kind": "vat", "amount": 15000000, "date": "2026-11-19", "cash_account": "1121", "bank_account_id": bank, "description": None,
                                         "period_type": "M", "period_end": "2026-10-31"})
    check(gl("33311") == 0, f"nộp thuế GTGT tháng 10: Nợ 33311 / Có 1121 15tr, 33311 về 0 ({gl('33311')})")

    # ---- Phát hiện sót hoá đơn bán tháng 9 (25/09, 10 × 2tr, GTGT 2tr) → tờ khai tháng 9 lệch sổ → khai bổ sung
    tv("HD", "2026-09-25", 10, 2000000, kh, "131")
    d9 = call("GET", f"/tax-filings/{f9['id']}")
    live = {x["key"]: round(float(x["difference"])) for x in (d9.get("live_diff") or [])}
    check(live.get("28") == 2000000 and live.get("43") == -2000000, f"tờ khai tháng 9 đã nộp lệch sổ: [28] +2tr, [43] −2tr ({live})")
    call("POST", f"/tax-filings/{f9['id']}/refresh", expect=409)
    s9 = filing(9)
    d9b = call("GET", f"/tax-filings/{s9['id']}")
    diff = {x["key"]: round(float(x["difference"])) for x in (d9b.get("diff") or [])}
    check(s9["version"] == 1 and diff.get("28") == 2000000 and diff.get("43") == -2000000 and round(float(d9b["values"]["43"])) == 8000000,
          f"tờ khai bổ sung lần 1 tháng 9: [28] +2tr, [43] 10tr → 8tr ({s9['version']}, {diff})")
    xml = urllib.request.urlopen(urllib.request.Request(B + f"/tax-filings/{s9['id']}/xml", headers=H)).read().decode("utf-8", "replace")
    check("<ct28>12000000</ct28>" in xml.replace(" ", "") or "12000000" in xml, f"XML tờ khai bổ sung có [28] 12tr ({len(xml)} ký tự)")
    file_(s9["id"], "2026-12-10", "T9-BS1")
    d10 = call("GET", f"/tax-filings/{f10['id']}")
    live10 = {x["key"]: round(float(x["difference"])) for x in (d10.get("live_diff") or [])}
    print("    tờ khai tháng 10 so sổ sau khi bổ sung tháng 9:", live10)

    # ---- Tháng 11: bán 25 × 4tr (10tr); tờ khai gợi ý điều chỉnh giảm [37] 2tr từ tờ khai bổ sung tháng 9
    tv("HD", "2026-11-10", 25, 4000000, kh, "131")
    r11 = ret(11)
    sug = [(s_["filing_id"], round(float(s_["delta"])), s_["adjacent"]) for s_ in r11["suggestions"]]
    print("    gợi ý tháng 11:", sug, "nguồn [22]:", r11.get("carry_source"))
    check(any(f == s9["id"] and dl == -2000000 for f, dl, _ in sug), f"tháng 11 gợi ý khai [37] 2tr từ tờ khai bổ sung tháng 9 ({sug})")
    call("POST", "/tax/vat-adjustments", {"from": "2026-11-01", "to": "2026-11-30", "code": "37", "amount": 2000000, "reason": "Tờ khai bổ sung tháng 9/2026 giảm số được khấu trừ",
                                          "document_no": "T9-BS1", "source_filing_id": s9["id"]})
    r11 = ret(11)
    check(V(r11, "22", "28", "37", "40", "43") == [0, 10000000, 2000000, 12000000, 0] and not r11["suggestions"],
          f"01/GTGT tháng 11: [22] 0, [28] 10tr, [37] 2tr → phải nộp [40] 12tr, hết gợi ý ({V(r11, '22', '28', '37', '40', '43')}, {r11['suggestions']})")
    kt(11)
    check(gl("33311") == -12000000, f"sau khấu trừ tháng 11: 33311 phải nộp 12tr = 2tr (bổ sung tháng 9) + 10tr ({gl('33311')})")
    ps = call("GET", "/tax/payment-status?asOf=2026-12-15")
    vrow = {r["period_end"][:10]: r for r in ps["rows"] if r["kind"] == "vat"}
    r9p = vrow.get("2026-09-30", {})
    print("    GTGT theo kỳ 15/12:", {k: (round(float(v["amount"])), round(float(v["unpaid"])), v["status"], round(float(v["interest"]))) for k, v in vrow.items()})
    # Tiền chậm nộp ước tính khi chưa nộp: từ ngày sau hạn (21/10) đến hết ngày xem (15/12) = 56 ngày; nộp ngày 15/12 thì tính đến 14/12 = 55 ngày.
    check(round(float(r9p.get("unpaid", 0))) == 2000000 and r9p.get("status") == "overdue" and round(float(r9p.get("accruing", 0))) == round(2000000 * 0.0003 * 56),
          f"GTGT tháng 9 (bổ sung) còn nợ 2tr quá hạn từ 21/10, tiền chậm nộp ước tính 2tr × 0,03% × 56 ngày ({r9p.get('unpaid')}, {r9p.get('status')}, {r9p.get('accruing')})")
    call("POST", "/tax/payments", {"kind": "vat", "amount": 2000000, "date": "2026-12-15", "cash_account": "1121", "bank_account_id": bank, "description": None,
                                   "period_type": "M", "period_end": "2026-09-30"})
    li = call("POST", "/tax/late-interest", {"kind": "vat", "amount": 33000, "date": "2026-12-15", "description": "Tiền chậm nộp GTGT tháng 9/2026 (bổ sung)"})
    check(sql(f"select string_agg(debit_account || '/' || credit_account || ':' || amount::bigint, ' ') from voucher_lines where voucher_id = {li['id']}") == "811/3339:33000",
          "ghi nhận tiền chậm nộp: Nợ 811 / Có 3339")
    f11 = filing(11)
    file_(f11["id"], "2026-12-15", "T11-0001")
    call("POST", "/tax/payments", {"kind": "vat", "amount": 10000000, "date": "2026-12-15", "cash_account": "1121", "bank_account_id": bank, "description": None,
                                   "period_type": "M", "period_end": "2026-11-30"})
    ps = call("GET", "/tax/payment-status?asOf=2026-12-18")
    vrow = {r["period_end"][:10]: r for r in ps["rows"] if r["kind"] == "vat"}
    check(vrow["2026-09-30"]["status"] == "late_paid" and round(float(vrow["2026-09-30"]["interest"])) == 33000,
          f"kỳ tháng 9: đã nộp, có chậm, tiền chậm nộp 33.000 ({vrow['2026-09-30']['status']}, {vrow['2026-09-30']['interest']})")
    check(gl("33311") == 0 and all(round(float(v["unpaid"])) == 0 for v in vrow.values()),
          f"nộp đủ: 33311 về 0, mọi kỳ GTGT hết nợ ({gl('33311')}, {[(k, v['unpaid']) for k, v in vrow.items()]})")
    tb = call("GET", "/reports/trial-balance?from=2026-09-01&to=2026-12-31&level=99")["total"]
    check(round(float(tb["closing_debit"])) == round(float(tb["closing_credit"])), "bảng cân đối tài khoản cân")
    lst = call("GET", "/tax-filings?year=2026")
    print("    tờ khai:", [(x["filing"]["period_label"], x["filing"]["version_label"], x["filing"]["status"], round(float(x["payable"] or 0)), round(float(x["carry"] or 0))) for x in lst])

    print(f"\nTỔNG KẾT: {len(bad)} phép kiểm không đạt")
    for b in bad: print("  - " + b)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vat_adjustments where company_id = {cid}; delete from tax_filings where company_id = {cid}; delete from stock_entries where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("vat_adjustments", "period_jobs", "vouchers", "items", "warehouses", "partners", "bank_accounts", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T376'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
