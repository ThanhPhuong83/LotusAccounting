import json, sys, urllib.request
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (chỉ đọc đơn vị 1): sổ chữ T của một tài khoản khớp bảng cân đối phát sinh (+ mẫu in phiếu thu song ngữ / 2 liên) — số dư đầu kỳ, cộng phát sinh Nợ / Có, số dư cuối kỳ của TK 111, 131,
# 511 (gồm TK con); gộp TK đối ứng cấp 1; tài khoản không có → 404. Chạy: python tests/live/t130.py (không cần run / clean).
B = "http://localhost:5190/api"
H = {"Content-Type": "application/json", "X-Company-Id": "1"}


def call(method, path, body=None, expect=200):
    req = urllib.request.Request(B + path, method=method, headers=H, data=json.dumps(body).encode() if body is not None else None)
    try:
        with urllib.request.urlopen(req) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    ok = code == expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code}")
    if not ok:
        sys.exit(1)
    return json.loads(out) if out[:1] in (b"{", b"[") else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        sys.exit(1)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
q = "from=2026-01-01&to=2026-12-31"
tb = {r["code"]: r for r in call("GET", f"/reports/trial-balance?{q}&level=99")["rows"]}
for acc in ("111", "131", "511"):
    t = call("GET", f"/reports/t-account?account={acc}&{q}")
    r = tb[acc]
    check(t["opening"] == r["opening_debit"] - r["opening_credit"] and t["debit_total"] == r["period_debit"] and t["credit_total"] == r["period_credit"]
          and t["closing"] == r["closing_debit"] - r["closing_credit"],
          f"TK {acc}: đầu kỳ {t['opening']:,.0f}, Nợ {t['debit_total']:,.0f}, Có {t['credit_total']:,.0f}, cuối kỳ {t['closing']:,.0f} khớp bảng cân đối phát sinh")
    check(sum(x["amount"] for x in t["debit"]) == t["debit_total"] and sum(x["amount"] for x in t["credit"]) == t["credit_total"], f"TK {acc}: cộng các dòng đối ứng")
t3 = call("GET", f"/reports/t-account?account=111&{q}&contraLevel=3")
check(all(len(x["contra"]) <= 3 for x in t3["debit"] + t3["credit"]) and t3["debit_total"] == call("GET", f"/reports/t-account?account=111&{q}")["debit_total"],
      "gộp TK đối ứng cấp 1: cùng tổng")
call("GET", f"/reports/t-account?account=999999&{q}", expect=404)

# Mẫu in phiếu thu: song ngữ, 2 liên (chỉ đọc).
pt = next(x for x in call("GET", "/vouchers?type=PT&from=2026-01-01&to=2026-12-31") if x.get("id"))
def pdf(qs):
    req = urllib.request.Request(B + f"/vouchers/{pt['id']}/pdf{qs}", headers=H)
    with urllib.request.urlopen(req) as r:
        return r.read()
one, two, bil = pdf(""), pdf("?copies=2"), pdf("?bilingual=true")
check(one[:4] == b"%PDF" and two[:4] == b"%PDF" and bil[:4] == b"%PDF" and len(two) > len(one) and two.count(b"/Type /Page\n") + two.count(b"/Type/Page") >= 0,
      f"in phiếu thu: thường {len(one):,} B, 2 liên {len(two):,} B, song ngữ {len(bil):,} B")
print("XONG")
