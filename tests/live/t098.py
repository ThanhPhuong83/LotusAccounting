import datetime, gzip, http.client, io, json, os, subprocess, sys, urllib.parse
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: báo cáo / kết xuất bảng lớn — nén phản hồi JSON (gzip), thân yêu cầu kết xuất nén gzip (lọt giới hạn 25 MB của nginx),
# Excel ghi theo luồng (bố cục, định dạng, tổng, cố định đầu cột, lặp đầu cột khi in), giới hạn số dòng / dung lượng sau giải nén, bom nén.
# Dọn: xoá dữ liệu công ty thử, KHÔNG xoá audit_log.

HOST, PORT = "localhost", 5190
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state098.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
conn = http.client.HTTPConnection(HOST, PORT, timeout=600)


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def send(method, path, data=None, headers=None):
    """Trả (mã, header, thân thô). Máy chủ có thể đóng kết nối khi thân quá lớn → mở lại."""
    global conn
    h = dict(H)
    h.update(headers or {})
    try:
        conn.request(method, "/api" + path, body=data, headers=h)
        r = conn.getresponse()
        return r.status, {k.lower(): v for k, v in r.getheaders()}, r.read()
    except (ConnectionError, http.client.HTTPException) as e:
        conn = http.client.HTTPConnection(HOST, PORT, timeout=600)
        return "ERR " + type(e).__name__, {}, b""


def call(method, path, body=None, expect=200):
    code, hd, out = send(method, path, json.dumps(body).encode() if body is not None else None,
                         {"Content-Type": "application/json"} if body is not None else None)
    txt = out.decode("utf-8", "replace")
    ok = code == expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path[:90]} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def export(kind, body, gz=True):
    raw = json.dumps(body, ensure_ascii=False).encode()
    data = gzip.compress(raw) if gz else raw
    code, hd, out = send("POST", "/export/" + kind, data, {"Content-Type": "application/json", **({"Content-Encoding": "gzip"} if gz else {})})
    return code, out, len(raw), len(data)


def msg(out):
    try:
        return json.loads(out)["message"]
    except Exception:  # noqa: BLE001
        return out[:200]


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]

COLS = [{"title": "Ngày ghi sổ", "type": "date", "width": 90}, {"title": "Số CT", "type": "text", "width": 90},
        {"title": "Diễn giải", "type": "text", "width": 260}, {"title": "TK đối ứng", "type": "text", "width": 70},
        {"title": "Phát sinh Nợ", "type": "money", "width": 120}, {"title": "Phát sinh Có", "type": "money", "width": 120},
        {"title": "Số dư", "type": "money", "width": 130}, {"title": "Đối tượng", "type": "text", "width": 160}]


def ledger_rows(rows):
    return [[r["posting_date"][:10], r["voucher_no"], r["description"], r["contra_account"], r["debit"], r["credit"], r["balance"], r["partner_name"]] for r in rows]


if step == "run":
    cid = call("POST", "/companies", {"code": "T098", "name": "Don vi thu ket xuat lon", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    # 300 phiếu kế toán x 4 dòng Nợ 1111 → sổ chi tiết 1111 có 1.200 dòng.
    for i in range(300):
        d = f"2026-{1 + i % 12:02d}-{1 + i % 28:02d}"
        lines = [{"debit_account": "1111", "credit_account": c, "amount": 1000 * (i + 1) + k, "description": f"Thu tiền lần {i} dòng {k} — ghi chú dài để có dữ liệu",
                  "partner_id": None, "job_id": None} for k, c in enumerate(("5111", "711", "3388", "5113"))]
        code, hd, out = send("POST", "/vouchers", json.dumps({
            "voucher_type": "PK", "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": None, "partner_name": None, "partner_address": None,
            "contact_person": None, "description": f"PK {i}", "currency": "VND", "exchange_rate": 1, "bank_account_id": None, "header_account": None,
            "attachments_count": 0, "post": True, "lines": lines}).encode(), {"Content-Type": "application/json"})
        if code != 200:
            print("BAD lưu PK", code, out[:300]); save(); sys.exit(1)
    print("OK  300 phiếu kế toán")

    # 1) Nén phản hồi JSON theo Accept-Encoding; đăng nhập không nén.
    path = "/reports/account-ledger?" + urllib.parse.urlencode({"account": "1111", "from": "2026-01-01", "to": "2026-12-31"})
    c1, h1, plain = send("GET", path)
    c2, h2, packed = send("GET", path, headers={"Accept-Encoding": "gzip"})
    check(c1 == 200 and "content-encoding" not in h1, f"không xin nén → JSON thường ({len(plain):,} byte)")
    check(c2 == 200 and h2.get("content-encoding") == "gzip" and "accept-encoding" in h2.get("vary", "").lower(),
          f"Accept-Encoding: gzip → Content-Encoding gzip, Vary ({len(packed):,} byte)")
    check(gzip.decompress(packed) == plain, "giải nén ra đúng JSON như bản không nén")
    check(len(packed) * 5 < len(plain), f"nén còn {len(packed) * 100 // len(plain)}% (< 20%)")
    data = json.loads(plain)
    check(len(data["rows"]) == 1200 and data["total_debit"] == sum(1000 * (i + 1) + k for i in range(300) for k in range(4)), "sổ chi tiết 1111: 1.200 dòng, tổng Nợ đúng")
    c3, h3, out3 = send("POST", "/auth/login", json.dumps({"username": "admin", "password": "Admin@123"}).encode(),
                        {"Content-Type": "application/json", "Accept-Encoding": "gzip"})
    check(c3 == 200 and "content-encoding" not in h3 and b"token" in out3, "phản hồi đăng nhập (có khoá phiên) không nén")
    # Mỗi tài khoản một phiên (181): lần đăng nhập trên kết thúc phiên cũ — dùng token mới.
    H["Authorization"] = "Bearer " + json.loads(out3)["token"]

    # 2) Kết xuất Excel gửi nén gzip: bố cục + định dạng.
    rows = ledger_rows(data["rows"])
    rows[0][2] = "=HYPERLINK(\"http://x\")"            # chặn Excel injection
    body = {"title": "Sổ chi tiết tài khoản 1111", "subtitle": "Từ 01/01/2026 đến 31/12/2026", "columns": COLS, "rows": rows,
            "totals": [None, None, None, None, data["total_debit"], data["total_credit"], None, None], "file_name": "So chi tiet 1111"}
    code, out, raw_n, sent_n = export("xlsx", body)
    check(code == 200 and out[:2] == b"PK", f"Excel 1.200 dòng gửi nén {sent_n:,} / {raw_n:,} byte → {len(out):,} byte")
    wb = openpyxl.load_workbook(io.BytesIO(out))
    ws = wb.active
    check(ws.title == "Sổ chi tiết tài khoản 1111" and ws["A1"].value == "Don vi thu ket xuat lon" and ws["A1"].font.b, "tên trang tính, tên đơn vị in đậm")
    check(ws["A2"].value == "SỔ CHI TIẾT TÀI KHOẢN 1111" and "A2:H2" in [str(m) for m in ws.merged_cells.ranges] and ws["A2"].font.sz == 14,
          "tiêu đề in hoa, gộp A2:H2, cỡ 14")
    check(ws["A3"].value == "Từ 01/01/2026 đến 31/12/2026" and ws["A3"].font.i, "phụ đề nghiêng")
    check([ws.cell(5, c).value for c in range(1, 9)] == [c["title"] for c in COLS] and ws["E5"].font.b and ws["E5"].fill.fgColor.rgb == "FFE8EFE4",
          "đầu cột dòng 5, in đậm, tô nền")
    check(ws.freeze_panes == "A6" and ws.print_title_rows == "$5:$5", "cố định đến dòng đầu cột, lặp đầu cột khi in")
    check(ws.page_setup.orientation == "landscape" and ws.sheet_properties.pageSetUpPr.fitToPage and ws.page_setup.fitToWidth == 1,
          "8 cột → khổ ngang, vừa một trang chiều ngang")
    first = data["rows"][0]
    check(ws["A6"].value == datetime.datetime.fromisoformat(first["posting_date"][:10]) and ws["A6"].number_format == "dd/mm/yyyy", "ngày là ngày Excel dd/mm/yyyy")
    check(ws["E6"].value == first["debit"] and ws["E6"].number_format == '#,##0;(#,##0);""', "số tiền là số, định dạng #,##0")
    check(ws["C6"].value == "=HYPERLINK(\"http://x\")" and ws["C6"].data_type == "s" and ws["C6"].quotePrefix, "chuỗi mở đầu '=' là chữ, có quote prefix")
    last = 5 + 1200
    check(ws.cell(last, 2).value == data["rows"][-1]["voucher_no"] and ws.cell(last, 7).value == data["closing"], "dòng cuối đúng số chứng từ, số dư cuối")
    check(ws.cell(last + 1, 1).value == "Tổng cộng" and ws.cell(last + 1, 5).value == data["total_debit"] and ws.cell(last + 1, 5).font.b
          and ws.cell(last + 1, 5).border.top.style == "thin", "dòng tổng in đậm, viền trên")
    check(ws.cell(7, 2).border.left.style == "hair" and ws.cell(7, 1).border.left.style == "thin" and ws.cell(7, 8).border.right.style == "thin",
          "viền trong nét chấm, viền ngoài mảnh")
    code2, out2, _, _ = export("xlsx", body, gz=False)
    ws2 = openpyxl.load_workbook(io.BytesIO(out2)).active
    check(code2 == 200 and [[c.value for c in r] for r in ws2.iter_rows()] == [[c.value for c in r] for r in ws.iter_rows()], "gửi không nén → cùng nội dung")

    # 3) PDF: gửi nén, giới hạn 10.000 dòng báo ngay.
    code, out, _, _ = export("pdf", body)
    check(code == 200 and out[:4] == b"%PDF", f"PDF 1.200 dòng gửi nén ({len(out):,} byte)")
    big_pdf = dict(body, rows=rows * 9)
    code, out, raw_n, _ = export("pdf", big_pdf)
    check(code == 400 and msg(out) == "PDF tối đa 10.000 dòng mỗi lần — hãy lọc bớt hoặc dùng Excel.", f"PDF 10.800 dòng → 400 \"{msg(out)}\"")

    # 4) Bảng lớn hơn giới hạn tải lên 25 MB của nginx: gửi nén vẫn lọt; Excel ghi theo luồng.
    big = [[f"2026-{1 + i % 12:02d}-{1 + i % 28:02d}", f"HD{i:07d}", f"Bán hàng cho khách hàng số {i % 1000} theo hợp đồng {i}", "5111",
            1000 * (i % 997), 0, 1000 * i, f"Khách hàng {i % 1000}"] for i in range(200_000)]
    body_big = {"title": "Sổ lớn", "subtitle": None, "columns": COLS, "rows": big, "totals": None, "file_name": "lon"}
    code, out, raw_n, sent_n = export("xlsx", body_big)
    check(code == 200 and raw_n > 25 * 1024 * 1024 and sent_n < 25 * 1024 * 1024,
          f"200.000 dòng: thân {raw_n / 1048576:.1f} MB (> 25 MB nginx) gửi nén {sent_n / 1048576:.1f} MB → Excel {len(out) / 1048576:.1f} MB")
    wsb = openpyxl.load_workbook(io.BytesIO(out), read_only=True).active
    tail = list(wsb.iter_rows(min_row=4 + 200_000, max_row=4 + 200_000, values_only=True))[0]
    check(tail[1] == "HD0199999" and tail[6] == 199_999_000, "dòng thứ 200.000 đúng")
    code, out, raw_n, sent_n = export("xlsx", dict(body_big, rows=big + big + big[:100_001]))
    check(code == 400 and msg(out) == "Tối đa 500.000 dòng mỗi lần kết xuất Excel — hãy lọc bớt.", f"500.001 dòng → 400 \"{msg(out)}\"")

    # 5) Bom nén / thân hỏng.
    bomb = gzip.compress(b"[" + b" " * 200_000_000 + b"]")
    code, hd, out = send("POST", "/export/xlsx", bomb, {"Content-Type": "application/json", "Content-Encoding": "gzip"})
    check(code == 413 and msg(out) == "Dữ liệu gửi lên quá lớn — hãy lọc bớt hoặc chia nhỏ rồi thử lại.",
          f"bom nén {len(bomb) // 1024} KB → 200 MB: 413 (giới hạn kết xuất 128 MB sau giải nén)")
    bomb2 = gzip.compress(b"{\"a\":\"" + b"y" * 40_000_000 + b"\"}")
    code, hd, out = send("POST", "/vouchers", bomb2, {"Content-Type": "application/json", "Content-Encoding": "gzip"})
    check(code == 413, f"bom nén 40 MB vào /vouchers → {code} (giới hạn mặc định 30 MB áp cả sau giải nén)")
    code, hd, out = send("POST", "/export/xlsx", b"\x1f\x8b\x08\x00hong", {"Content-Type": "application/json", "Content-Encoding": "gzip"})
    check(code == 400, f"gzip hỏng → 400 \"{msg(out)}\"")
    code, hd, out = send("POST", "/export/xlsx", b"[1, 2]", {"Content-Type": "application/json"})
    check(code == 400 and msg(out) == "Dữ liệu kết xuất không hợp lệ.", "thân không phải đối tượng → 400")
    check(call("GET", "/companies") is not None, "máy chủ vẫn chạy bình thường")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        # Không xoá audit_log (giữ dấu vết).
        print(sql(f"delete from vouchers where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
