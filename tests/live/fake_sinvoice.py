# Máy chủ giả lập API hoá đơn điện tử Viettel (SInvoice) để kiểm thử bộ nối 170 — KHÔNG phải Viettel thật.
# Mô phỏng: POST /auth/login (JSON username / password → access_token, expires_in), các API dưới /services/einvoiceapplication/api/ yêu cầu
# Cookie access_token; createInvoice/{mst} (kiểm trường bắt buộc, mã mẫu, ký hiệu, thứ tự thời điểm lập, chống trùng transactionUuid, thay thế /
# điều chỉnh tham chiếu hoá đơn gốc + văn bản thoả thuận), searchInvoiceByTransactionUuid, cancelTransactionInvoice (tham số trên địa chỉ),
# getInvoiceRepresentationFile (ZIP chứa XML / PDF), updatePaymentStatus / cancelPaymentStatus (171). Ký hiệu C… : mã CQT trả ở lần tra cứu sau (giả lập cơ quan thuế cấp mã chậm).
# Điều khiển kiểm thử: POST /_ctl {"mode": "drop" | "reject" | "500" | null} (áp dụng cho lần createInvoice kế tiếp), GET /_state.
# Chạy: python -I tests/live/fake_sinvoice.py <cổng> <mật khẩu> [tài khoản]
import base64, io, json, sys, threading, uuid, zipfile
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import parse_qs, urlparse

PORT = int(sys.argv[1]) if len(sys.argv) > 1 else 9444
PASSWORD = sys.argv[2] if len(sys.argv) > 2 else "secret"
USERNAME = sys.argv[3] if len(sys.argv) > 3 else None
TEMPLATES = {"1/001", "1/002", "2/001"}
API = "/services/einvoiceapplication/api/"
lock = threading.Lock()
S = {"tokens": set(), "invoices": {}, "by_uuid": {}, "seq": {}, "last_at": {}, "mode": None, "calls": [], "logins": 0}


def zip_xml(inv):
    xml = (f'<?xml version="1.0" encoding="UTF-8"?><HDon><DLHDon Id="data"><TTChung><PBan>2.1.0</PBan><KHMSHDon>{inv["invoiceType"]}</KHMSHDon>'
           f'<KHHDon>{inv["series"]}</KHHDon><SHDon>{inv["no"]}</SHDon></TTChung></DLHDon><MCCQT>{inv.get("codeOfTax") or ""}</MCCQT>'
           f'<DSCKS><NBan><Signature>GIA-LAP-VIETTEL</Signature></NBan></DSCKS></HDon>')
    b = io.BytesIO()
    with zipfile.ZipFile(b, "w") as z:
        z.writestr(inv["invoiceNo"] + ".xml", xml)
    return base64.b64encode(b.getvalue()).decode()


def pdf_b64(inv):
    # PDF một trang tối thiểu (bản thể hiện giả lập của nhà cung cấp).
    text = f'GIA LAP VIETTEL {inv["invoiceNo"]} MCCQT {inv.get("codeOfTax") or "-"}'
    stream = f"BT /F1 14 Tf 50 750 Td ({text}) Tj ET".encode()
    objs = [b"<< /Type /Catalog /Pages 2 0 R >>", b"<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            b"<< /Length " + str(len(stream)).encode() + b" >>\nstream\n" + stream + b"\nendstream",
            b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"]
    out, offs = io.BytesIO(), []
    out.write(b"%PDF-1.4\n")
    for i, o in enumerate(objs, 1):
        offs.append(out.tell())
        out.write(f"{i} 0 obj\n".encode() + o + b"\nendobj\n")
    x = out.tell()
    out.write(f"xref\n0 {len(objs) + 1}\n0000000000 65535 f \n".encode())
    for o in offs:
        out.write(f"{o:010d} 00000 n \n".encode())
    out.write(f"trailer\n<< /Size {len(objs) + 1} /Root 1 0 R >>\nstartxref\n{x}\n%%EOF".encode())
    return base64.b64encode(out.getvalue()).decode()


class H(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def log_message(self, *a):
        pass

    def reply(self, code, obj):
        body = json.dumps(obj, ensure_ascii=False).encode()
        self.send_response(code)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def body(self):
        n = int(self.headers.get("Content-Length") or 0)
        raw = self.rfile.read(n) if n else b""
        try:
            return json.loads(raw) if raw else {}
        except ValueError:
            return None

    def do_GET(self):
        if self.path == "/_state":
            with lock:
                return self.reply(200, {"invoices": list(S["invoices"].values()), "calls": S["calls"][-50:], "logins": S["logins"], "mode": S["mode"]})
        self.reply(404, {"error": "not found"})

    def do_POST(self):
        u = urlparse(self.path)
        q = {k: v[0] for k, v in parse_qs(u.query).items()}
        data = self.body()
        if u.path == "/_ctl":
            with lock:
                S["mode"] = (data or {}).get("mode")
                if (data or {}).get("reset"):
                    S.update({"tokens": set(), "invoices": {}, "by_uuid": {}, "seq": {}, "last_at": {}, "calls": [], "logins": 0})
            return self.reply(200, {"ok": True})
        if u.path == "/auth/login":
            with lock:
                S["logins"] += 1
            if not data or data.get("password") != PASSWORD or not data.get("username") or (USERNAME and data.get("username") != USERNAME):
                return self.reply(401, {"code": 401, "data": "Tai khoan hoac mat khau khong dung"})
            tok = uuid.uuid4().hex
            with lock:
                S["tokens"].add(tok)
            return self.reply(200, {"access_token": tok, "token_type": "bearer", "expires_in": 300})
        if not u.path.startswith(API):
            return self.reply(404, {"error": "not found"})
        cookie = self.headers.get("Cookie") or ""
        tok = cookie.split("access_token=", 1)[1].split(";")[0] if "access_token=" in cookie else None
        if tok not in S["tokens"]:
            return self.reply(401, {"code": 401, "data": "Unauthorized"})
        fn = u.path[len(API):]
        with lock:
            S["calls"].append({"fn": fn.split("/")[2] if fn.count("/") >= 2 else fn, "query": q, "body": data})
        if fn.startswith("InvoiceAPI/InvoiceWS/createInvoice/"):
            return self.create(fn.rsplit("/", 1)[1], data or {})
        if fn == "InvoiceAPI/InvoiceWS/searchInvoiceByTransactionUuid":
            with lock:
                inv = S["by_uuid"].get(q.get("transactionUuid"))
                if inv and inv["series"].startswith("C") and not inv.get("codeOfTax"):
                    inv["codeOfTax"] = "GL" + uuid.uuid4().hex[:20].upper()   # cơ quan thuế cấp mã
            if not inv or inv["supplier"] != q.get("supplierTaxCode"):
                return self.reply(200, {"errorCode": None, "description": None, "result": []})
            return self.reply(200, {"errorCode": None, "description": None, "result": [self.out(inv)]})
        if fn == "InvoiceAPI/InvoiceWS/cancelTransactionInvoice":
            need = ["supplierTaxCode", "templateCode", "invoiceNo", "strIssueDate", "additionalReferenceDesc", "additionalReferenceDate", "reasonDelete"]
            miss = [k for k in need if not q.get(k)]
            if miss:
                return self.reply(200, {"errorCode": "MISSING_PARAM", "description": "Thieu " + ",".join(miss)})
            with lock:
                inv = S["invoices"].get(q["invoiceNo"])
                if not inv or inv["templateCode"] != q["templateCode"] or str(inv["issuedAt"]) != q["strIssueDate"]:
                    return self.reply(200, {"errorCode": "INVOICE_NOT_FOUND", "description": "Khong tim thay hoa don"})
                if inv["status"] == "cancelled":
                    return self.reply(200, {"errorCode": "INVOICE_CANCELLED", "description": "Hoa don da huy"})
                inv["status"] = "cancelled"; inv["cancelReason"] = q["reasonDelete"]
            return self.reply(200, {"errorCode": None, "description": None})
        if fn == "InvoiceAPI/InvoiceUtilsWS/getInvoiceRepresentationFile":
            inv = S["invoices"].get((data or {}).get("invoiceNo"))
            ft = (data or {}).get("fileType")
            if not inv or ft not in ("ZIP", "PDF") or inv["templateCode"] != (data or {}).get("templateCode"):
                return self.reply(200, {"errorCode": "FILE_NOT_FOUND", "description": "Khong co tep"})
            if ft == "PDF":
                return self.reply(200, {"errorCode": None, "fileName": inv["invoiceNo"] + ".pdf", "fileToBytes": pdf_b64(inv)})
            return self.reply(200, {"errorCode": None, "fileName": inv["invoiceNo"] + ".zip", "fileToBytes": zip_xml(inv)})
        if fn in ("InvoiceAPI/InvoiceWS/updatePaymentStatus", "InvoiceAPI/InvoiceWS/cancelPaymentStatus"):
            pay = fn.endswith("updatePaymentStatus")
            need = ["supplierTaxCode", "invoiceNo", "strIssueDate"] + (["templateCode"] if pay else [])
            miss = [k for k in need if not q.get(k)]
            if miss:
                return self.reply(200, {"errorCode": "MISSING_PARAM", "description": "Thieu " + ",".join(miss)})
            with lock:
                inv = S["invoices"].get(q["invoiceNo"])
                if not inv or str(inv["issuedAt"]) != q["strIssueDate"] or inv["supplier"] != q["supplierTaxCode"] or (pay and inv["templateCode"] != q["templateCode"]):
                    return self.reply(200, {"errorCode": "INVOICE_NOT_FOUND", "description": "Khong tim thay hoa don"})
                if inv["status"] == "cancelled":
                    return self.reply(200, {"errorCode": "INVOICE_CANCELLED", "description": "Hoa don da huy"})
                inv["paid"] = pay
            return self.reply(200, {"errorCode": None, "description": None, "result": True})
        self.reply(404, {"errorCode": "NOT_FOUND", "description": fn})

    def out(self, inv):
        return {"supplierTaxCode": inv["supplier"], "invoiceNo": inv["invoiceNo"], "transactionID": inv["transactionID"],
                "reservationCode": inv["reservationCode"], "codeOfTax": inv.get("codeOfTax")}

    def create(self, supplier, d):
        g, items = d.get("generalInvoiceInfo") or {}, d.get("itemInfo") or []
        err = None
        for k in ("transactionUuid", "invoiceType", "templateCode", "invoiceSeries", "invoiceIssuedDate", "currencyCode", "adjustmentType", "paymentStatus"):
            if g.get(k) is None:
                err = ("MISSING_" + k.upper(), "Thieu " + k)
        if not err and g["templateCode"] not in TEMPLATES:
            err = ("TEMPLATE_NOT_FOUND", "Mau hoa don khong ton tai")
        if not err and not items:
            err = ("ITEM_EMPTY", "Khong co hang hoa")
        if not err and (d.get("sellerInfo") or {}).get("sellerTaxCode") != supplier:
            err = ("SELLER_TAX_CODE", "MST nguoi ban khac MST tren duong dan")
        if not err and g.get("currencyCode") != "VND" and not g.get("exchangeRate"):
            err = ("EXCHANGE_RATE", "Thieu ty gia")
        with lock:
            mode, S["mode"] = S["mode"], None
            if err or mode == "reject":
                e = err or ("INVOICE_REJECTED", "Tu choi thu")
                return self.reply(200, {"errorCode": e[0], "description": e[1], "result": None})
            if mode == "500":
                return self.reply(500, {"error": "Internal Server Error"})
            dup = S["by_uuid"].get(g["transactionUuid"])
            if dup:
                return self.reply(200, {"errorCode": None, "description": None, "result": self.out(dup)})
            if g["adjustmentType"] in ("3", "5"):
                orig = S["invoices"].get(g.get("originalInvoiceId") or "")
                if not orig or orig["issuedAt"] != g.get("originalInvoiceIssueDate") or orig["templateCode"] != g.get("originalTemplateCode"):
                    return self.reply(200, {"errorCode": "ORIGINAL_NOT_FOUND", "description": "Khong tim thay hoa don goc"})
                if not g.get("additionalReferenceDesc") or not g.get("additionalReferenceDate"):
                    return self.reply(200, {"errorCode": "REFERENCE_REQUIRED", "description": "Thieu van ban thoa thuan"})
            key = (supplier, g["templateCode"], g["invoiceSeries"])
            if g["invoiceIssuedDate"] < S["last_at"].get(key, 0):
                return self.reply(200, {"errorCode": "INVOICE_ISSUED_DATE_INVALID", "description": "Ngay lap truoc hoa don truoc"})
            S["seq"][key] = S["seq"].get(key, 0) + 1
            S["last_at"][key] = g["invoiceIssuedDate"]
            no = S["seq"][key]
            inv = {"supplier": supplier, "templateCode": g["templateCode"], "invoiceType": g["invoiceType"], "series": g["invoiceSeries"], "no": no,
                   "invoiceNo": f'{g["invoiceSeries"]}{no}', "issuedAt": g["invoiceIssuedDate"], "uuid": g["transactionUuid"],
                   "transactionID": uuid.uuid4().hex[:18], "reservationCode": uuid.uuid4().hex[:15].upper(), "codeOfTax": None, "status": "issued",
                   "adjustmentType": g["adjustmentType"], "original": g.get("originalInvoiceId"), "payload": d,
                   "paid": bool(g.get("paymentStatus"))}
            S["invoices"][inv["invoiceNo"]] = inv
            S["by_uuid"][inv["uuid"]] = inv
        if mode == "drop":
            # Đã lập hoá đơn nhưng không trả lời (đứt kết nối): phần mềm phải tra theo transactionUuid, không lập trùng.
            self.close_connection = True
            self.connection.shutdown(2)
            return
        self.reply(200, {"errorCode": None, "description": None, "result": self.out(inv)})


if __name__ == "__main__":
    print(f"fake sinvoice on {PORT}", flush=True)
    ThreadingHTTPServer(("127.0.0.1", PORT), H).serve_forever()
