"""Máy chủ IMAP giả để thử agent Lấy hoá đơn (252): một tài khoản, vài thư mục, thư nằm trong bộ nhớ. Đủ lệnh MailKit dùng, không phải máy chủ IMAP đầy đủ.

Dùng trong kịch bản: srv = FakeImap(port, user, password); srv.start(); srv.add(bytes_thu, folder="INBOX"); srv.boxes["INBOX"] → danh sách thư {uid, raw, flags}.
"""
import datetime
import email
import email.policy
import re
import socketserver
import threading


def q(s):
    if s is None:
        return b"NIL"
    b = str(s).encode("utf-8")
    return b"{%d}\r\n%s" % (len(b), b)


def addr(h):
    if not h:
        return b"NIL"
    from email.utils import getaddresses
    out = b""
    for name, a in getaddresses([str(h)]):
        local, _, host = a.partition("@")
        out += b"(" + q(name or None) + b" NIL " + q(local) + b" " + q(host) + b")"
    return b"(" + out + b")" if out else b"NIL"


class FakeImap:
    def __init__(self, port, user, password):
        self.port, self.user, self.password = port, user, password
        self.validity = 1000
        self.next = 1
        self.boxes = {"INBOX": [], "DaDoc": []}
        self.logins = 0
        self.lock = threading.Lock()

    def add(self, raw, folder="INBOX"):
        with self.lock:
            self.boxes[folder].append({"uid": self.next, "raw": raw, "flags": set(), "at": datetime.datetime.now(datetime.timezone.utc)})
            self.next += 1
            return self.next - 1

    def start(self):
        outer = self

        class H(socketserver.StreamRequestHandler):
            def out(self, b):
                self.wfile.write(b + b"\r\n")

            def handle(self):
                try:
                    self.run()
                except (ConnectionError, ValueError, OSError):
                    pass

            def run(self):
                self.box = None
                self.out(b"* OK fake ready")
                while True:
                    line = self.rfile.readline()
                    if not line:
                        return
                    line = line.rstrip(b"\r\n")
                    # Chuỗi dạng literal {n}
                    while (m := re.search(rb"\{(\d+)(\+?)\}$", line)):
                        if not m.group(2):
                            self.out(b"+ go")
                        lit = self.rfile.read(int(m.group(1)))
                        line = line[:m.start()] + b'"' + lit + b'"' + self.rfile.readline().rstrip(b"\r\n")
                    tag, _, rest = line.decode("utf-8", "replace").partition(" ")
                    if self.cmd(tag.encode(), rest):
                        return

            def ok(self, tag, text=b"OK done"):
                self.out(tag + b" " + text)

            def cmd(self, tag, rest):
                up = rest.upper()
                if up.startswith("CAPABILITY"):
                    self.out(b"* CAPABILITY IMAP4rev1 MOVE UIDPLUS")
                elif up.startswith("LOGIN"):
                    a = re.findall(r'"((?:[^"\\]|\\.)*)"|(\S+)', rest[6:])
                    a = [x[0] or x[1] for x in a]
                    if a != [outer.user, outer.password]:
                        self.ok(tag, b"NO [AUTHENTICATIONFAILED] sai mat khau")
                        return
                    outer.logins += 1
                elif up.startswith("LIST") or up.startswith("LSUB"):
                    pat = re.findall(r'"([^"]*)"|(\S+)', rest[5:])
                    pat = (pat[-1][0] or pat[-1][1]) if pat else "*"
                    if pat == "":
                        self.out(b'* LIST (\\Noselect) "/" ""')
                    for n in outer.boxes:
                        if pat in ("*", "%") or pat.lower() == n.lower():
                            self.out(b'* LIST () "/" "%s"' % n.encode())
                elif up.startswith("SELECT") or up.startswith("EXAMINE"):
                    n = re.findall(r'"([^"]*)"|(\S+)', rest.split(" ", 1)[1])[0]
                    n = next((k for k in outer.boxes if k.lower() == (n[0] or n[1]).lower()), None)
                    if n is None:
                        self.ok(tag, b"NO khong co")
                        return
                    self.box = n
                    self.out(b"* FLAGS (\\Seen \\Deleted)")
                    self.out(b"* %d EXISTS" % len(outer.boxes[n]))
                    self.out(b"* 0 RECENT")
                    self.out(b"* OK [UIDVALIDITY %d] ok" % outer.validity)
                    self.out(b"* OK [UIDNEXT %d] ok" % outer.next)
                    self.ok(tag, b"OK [READ-ONLY] done" if up.startswith("EXAMINE") else b"OK [READ-WRITE] done")
                    return
                elif up.startswith("UID SEARCH"):
                    uids = [m["uid"] for m in outer.boxes[self.box]]
                    m = re.search(r"UID (\d+):(\*|\d+)", up[10:])
                    h = re.search(r'HEADER "?Message-ID"? (?:"([^"]*)"|(\S+))', rest, re.I)
                    if h:
                        uids = [x["uid"] for x in outer.boxes[self.box] if (h.group(1) or h.group(2)) in str(email.message_from_bytes(x["raw"])["Message-ID"])]
                    if m:
                        uids = [u for u in uids if u >= int(m.group(1))] or uids[-1:]
                    self.out(b"* SEARCH " + " ".join(map(str, uids)).encode())
                elif up.startswith("UID FETCH"):
                    self.fetch(rest)
                elif up.startswith("UID STORE"):
                    u = int(rest.split()[2])
                    for x in outer.boxes[self.box]:
                        if x["uid"] == u and "\\SEEN" in up:
                            x["flags"].add("\\Seen")
                elif up.startswith("UID MOVE"):
                    p = rest.split()
                    to = p[3].strip('"')
                    u = int(p[2])
                    for k, x in enumerate(list(outer.boxes[self.box])):
                        if x["uid"] == u:
                            outer.boxes[self.box].remove(x)
                            outer.boxes[to].append(x)
                            self.out(b"* %d EXPUNGE" % (k + 1))
                elif up.startswith("LOGOUT"):
                    self.out(b"* BYE")
                    self.ok(tag)
                    return True
                self.ok(tag)

            def fetch(self, rest):
                p = rest.split(" ", 3)
                lo, _, hi = p[2].partition(":")
                for k, x in enumerate(outer.boxes[self.box]):
                    if not int(lo) <= x["uid"] <= int(hi or lo):
                        continue
                    head = b"* %d FETCH (UID %d" % (k + 1, x["uid"])
                    if "BODY" in p[3].upper():
                        self.out(head + b" BODY[] {%d}\r\n" % len(x["raw"]) + x["raw"] + b")")
                        continue
                    m = email.message_from_bytes(x["raw"], policy=email.policy.default)
                    env = b"(" + b" ".join([q(m["Date"]), q(m["Subject"])] + [addr(m["From"])] * 3 + [addr(m["To"]), b"NIL", b"NIL", b"NIL", q(m["Message-ID"])]) + b")"
                    self.out(head + b" RFC822.SIZE %d INTERNALDATE \"%s\" ENVELOPE " % (x.get("size", len(x["raw"])), x["at"].strftime("%d-%b-%Y %H:%M:%S +0000").encode()) + env + b")")

        class S(socketserver.ThreadingTCPServer):
            allow_reuse_address = True
            daemon_threads = True

        self.srv = S(("127.0.0.1", self.port), H)
        threading.Thread(target=self.srv.serve_forever, daemon=True).start()

    def stop(self):
        self.srv.shutdown()
        self.srv.server_close()
