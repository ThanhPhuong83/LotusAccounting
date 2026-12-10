import json, sys, urllib.parse, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: phân trang phía máy chủ sổ chi tiết tài khoản (/reports/account-ledger?page=…) — chỉ ĐỌC dữ liệu mẫu đơn vị 1, không cần dọn.
#  So với gọi kiểu cũ (lấy đủ dòng): trang đầu có dòng số dư đầu kỳ, ghép các trang = đủ sổ đúng thứ tự, tổng / số dòng, lọc không dấu và toán tử số,
#  sắp xếp, trang vượt quá, cỡ trang lớn (kết xuất), điều kiện lọc hỏng → 400.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}


def call(path, q=None, expect=200):
    url = B + path + ("?" + urllib.parse.urlencode({k: v for k, v in (q or {}).items() if v is not None}) if q else "")
    req = urllib.request.Request(url, headers=H, method="GET" if path != "/auth/login" else "POST")
    try:
        with urllib.request.urlopen(req) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    ok = code == expect
    print(f"{'OK ' if ok else 'BAD'} GET {path} {q if q else ''} -> {code} {'' if ok else out[:200]}"[:240])
    if not ok:
        sys.exit(1)
    return json.loads(out)


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        sys.exit(1)


req = urllib.request.Request(B + "/auth/login", data=json.dumps({"username": "admin", "password": "Admin@123"}).encode(),
                             headers={"Content-Type": "application/json"}, method="POST")
H["Authorization"] = "Bearer " + json.loads(urllib.request.urlopen(req).read())["token"]

base = {"account": "1", "from": "2026-01-01", "to": "2026-12-31"}
full = call("/reports/account-ledger", base)
n = len(full["rows"])
print("   sổ TK 1*: ", n, "dòng")
check(n >= 5, "dữ liệu mẫu có đủ dòng để thử")

# Ghép các trang cỡ 3 = dòng đầu kỳ + toàn bộ sổ đúng thứ tự.
got, page = [], 0
while True:
    p = call("/reports/account-ledger", {**base, "page": page, "size": 3})
    got += p["rows"]
    if len(got) >= p["total"]:
        break
    page += 1
check(p["total"] == n + 1 and got[0]["opening"] and got[0]["description"] == "Số dư đầu kỳ" and got[0]["balance"] == full["opening"],
      f"tổng {p['total']} dòng = sổ + dòng số dư đầu kỳ đứng đầu")
check([(r["voucher_no"], r["debit"], r["credit"], r["balance"]) for r in got[1:]] == [(r["voucher_no"], r["debit"], r["credit"], r["balance"]) for r in full["rows"]],
      "ghép các trang = sổ lấy đủ, đúng thứ tự và số dư luỹ kế")
check(p["totals"]["debit"] == full["total_debit"] and p["totals"]["credit"] == full["total_credit"] and p["closing"] == full["closing"],
      "tổng PS Nợ / Có của trang = tổng cả sổ")

# Lọc: không dấu trên diễn giải; toán tử số; tổng theo dòng đã lọc.
word = next(w for r in full["rows"] for w in (r["description"] or "").split() if len(w) >= 4)
import unicodedata
plain = lambda s: unicodedata.normalize("NFD", s or "").encode("ascii", "ignore").decode().replace("đ", "d").replace("Đ", "D").lower()
want = [r for r in full["rows"] if plain(word) in plain(r["description"])]
p = call("/reports/account-ledger", {**base, "page": 0, "size": 1000, "f": json.dumps({"description": plain(word).upper()})})
check(p["total"] == len(want) and p["totals"]["debit"] == sum(r["debit"] for r in want), f"lọc diễn giải '{plain(word).upper()}' (không dấu): {len(want)} dòng")
big = sorted(r["debit"] for r in full["rows"])[-1]
p = call("/reports/account-ledger", {**base, "page": 0, "size": 1000, "f": json.dumps({"debit": f">= {int(big)}"})})
check(p["total"] == sum(1 for r in full["rows"] if r["debit"] >= big) and all(r["debit"] >= big for r in p["rows"]), f"lọc PS Nợ >= {int(big):,}")

# Sắp xếp PS Nợ giảm dần.
p = call("/reports/account-ledger", {**base, "page": 0, "size": 1000, "sort": "debit", "dir": -1})
check([r["debit"] for r in p["rows"]] == sorted([r["debit"] for r in p["rows"]], reverse=True) and p["total"] == n + 1, "sắp xếp PS Nợ giảm dần")

# Trang vượt quá: rỗng nhưng vẫn báo tổng; điều kiện lọc hỏng → 400; gọi kiểu cũ không đổi.
p = call("/reports/account-ledger", {**base, "page": 999, "size": 50})
check(p["rows"] == [] and p["total"] == n + 1, "trang vượt quá: không có dòng, vẫn báo tổng")
call("/reports/account-ledger", {**base, "page": 0, "f": "{hong"}, expect=400)
check("total" not in full and not any(r.get("opening") for r in full["rows"]), "gọi kiểu cũ (không page): đủ dòng, không có dòng đầu kỳ")

# Bảng kê chứng từ / sổ nhật ký chung: ghép trang = gọi kiểu cũ; tổng; lọc loại chứng từ; sắp xếp số tiền.
for path, money in (("/reports/voucher-register", ("debit", "credit")), ("/reports/general-journal", ("amount",))):
    rng = {"from": "2026-01-01", "to": "2026-12-31"}
    old = call(path, rng)
    got, page = [], 0
    while True:
        p = call(path, {**rng, "page": page, "size": 7})
        got += p["rows"]
        if len(got) >= p["total"]:
            break
        page += 1
    keyf = lambda r: (r["voucher_no"], r["description"], *[r[m] for m in money])
    check(p["total"] == len(old) and [keyf(r) for r in got] == [keyf(r) for r in old], f"{path}: ghép trang = kiểu cũ ({len(old)} dòng)")
    check(all(p["totals"][m] == sum(r[m] for r in old) for m in money), f"{path}: tổng = tổng kiểu cũ")
    vt = old[0]["voucher_type"]
    p = call(path, {**rng, "page": 0, "size": 1000, "f": json.dumps({"voucher_no": vt.lower()})})
    check(p["total"] == sum(1 for r in old if vt.lower() in r["voucher_no"].lower()), f"{path}: lọc số chứng từ '{vt.lower()}'")
    p = call(path, {**rng, "page": 0, "size": 1000, "sort": money[0], "dir": -1})
    check([r[money[0]] for r in p["rows"]] == sorted((r[money[0]] for r in old), reverse=True), f"{path}: sắp xếp {money[0]} giảm dần")

# Theo dõi thanh toán hoá đơn 131 + soát xét chứng từ bất thường: ghép trang = kiểu cũ; tổng; lọc tình trạng (nhãn tiếng Việt); dấu hiệu (rule).
rng = {"from": "2026-01-01", "to": "2026-12-31"}
old = call("/reports/invoice-payments", {**rng, "account": "131"})
got, page = [], 0
while True:
    p = call("/reports/invoice-payments", {**rng, "account": "131", "page": page, "size": 2})
    got += p["rows"]
    if len(got) >= p["total"]:
        break
    page += 1
check(len(old) > 0 and [(r["doc_no"], r["remaining"]) for r in got] == [(r["doc_no"], r["remaining"]) for r in old]
      and p["totals"]["remaining"] == sum(r["remaining"] for r in old), f"theo dõi thanh toán: ghép trang = kiểu cũ ({len(old)} hoá đơn), tổng còn nợ")
lbl = {"paid": "Đã trả hết", "partial": "Trả một phần", "open": "Chưa đến hạn", "overdue": "Quá hạn"}
st0 = old[0]["status"]
p = call("/reports/invoice-payments", {**rng, "account": "131", "page": 0, "size": 100, "f": json.dumps({"status": lbl[st0][:6]})})
check(p["total"] == sum(1 for r in old if lbl[r["status"]].startswith(lbl[st0][:6])), f"lọc tình trạng theo nhãn '{lbl[st0][:6]}'")
old = call("/reports/voucher-anomalies", rng)
p = call("/reports/voucher-anomalies", {**rng, "page": 0, "size": 1000})
check(p["total"] == len(old["rows"]) == p["all"] and [s["count"] for s in p["summary"]] == [s["count"] for s in old["summary"]], f"bất thường: {p['total']} dòng, đếm theo dấu hiệu như cũ")
r1 = next((s for s in old["summary"] if s["count"] > 0), None)
if r1:
    p = call("/reports/voucher-anomalies", {**rng, "rule": r1["rule"], "page": 0, "size": 1000})
    check(p["total"] == r1["count"] and p["all"] == len(old["rows"]) and all(x["rule"] == r1["rule"] for x in p["rows"]), f"chọn dấu hiệu {r1['rule']}: {r1['count']} dòng")

# Danh sách chứng từ (tiền / tổng hợp và mua bán): ghép trang = kiểu cũ; tổng; lọc trạng thái theo nhãn; focus → trang có chứng từ đó.
for path, typ, money in (("/vouchers", "PT,PC,BC,BN,PK", "total_amount_vnd"), ("/trade-vouchers", "HD,MH,TL,XK", "total_amount_vnd")):
    rng = {"from": "2026-01-01", "to": "2026-12-31", "type": typ}
    old = call(path, rng)
    got, page = [], 0
    while True:
        p = call(path, {**rng, "page": page, "size": 3})
        got += p["rows"]
        if len(got) >= p["total"]:
            break
        page += 1
    check(len(old) > 3 and [r["id"] for r in got] == [r["id"] for r in old] and p["totals"][money] == sum(r[money] for r in old),
          f"{path}: ghép trang = kiểu cũ ({len(old)} chứng từ), tổng {money}")
    p = call(path, {**rng, "page": 0, "size": 100, "f": json.dumps({"status": "Đã ghi"})})
    check(p["total"] == sum(1 for r in old if r["status"] == "posted"), f"{path}: lọc trạng thái theo nhãn 'Đã ghi'")
    last = old[-1]["id"]
    p = call(path, {**rng, "page": 0, "size": 2, "focus": last})
    check(p["page"] == (len(old) - 1) // 2 and any(r["id"] == last for r in p["rows"]), f"{path}: focus chứng từ cuối → trang {p['page']}")
print("XONG")
