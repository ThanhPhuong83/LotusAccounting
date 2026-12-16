"""Vẽ ảnh phiếu nhập kho thử (mẫu 01-VT, phiếu giao hàng của người bán) cho t302 và giao diện. Dùng: make(thư mục) → tên tệp."""
import os
from PIL import Image, ImageDraw, ImageFilter, ImageFont

FD = "C:/Windows/Fonts/" if os.name == "nt" else "/usr/share/fonts/truetype/dejavu/"
REG, BOLD = ("times.ttf", "timesbd.ttf") if os.name == "nt" else ("DejaVuSerif.ttf", "DejaVuSerif-Bold.ttf")


def font(size, bold=False):
    return ImageFont.truetype(FD + (BOLD if bold else REG), size)


def vn(v):
    return f"{v:,.0f}".replace(",", ".") if float(v).is_integer() else f"{v:,.2f}".replace(",", "#").replace(".", ",").replace("#", ".")


def slip(rows, no="PNK015", day=(5, 3, 2026), giver="Nguyễn Văn Bình", unit="Công ty TNHH Thiết bị Minh Long", tax="0109999999", credit="331", total=None):
    """Mẫu 01-VT: rows = (tên, mã, đvt, sl chứng từ, sl thực nhập, đơn giá)."""
    im = Image.new("RGB", (1754, 1240), "white")
    d = ImageDraw.Draw(im)
    f, b = font(30), font(30, True)
    d.text((90, 60), "Đơn vị: Công ty CP Thử nghiệm", font=f, fill=0)
    d.text((90, 100), "Bộ phận: Kho", font=f, fill=0)
    d.text((1300, 60), "Mẫu số 01 - VT", font=b, fill=0)
    d.text((650, 150), "PHIẾU NHẬP KHO", font=font(48, True), fill=0)
    d.text((690, 215), f"Ngày {day[0]:02d} tháng {day[1]:02d} năm {day[2]}", font=f, fill=0)
    d.text((740, 255), f"Số: {no}", font=f, fill=0)
    d.text((1350, 215), "Nợ: 156", font=f, fill=0)
    d.text((1350, 255), f"Có: {credit}", font=f, fill=0)
    d.text((90, 310), f"Họ và tên người giao: {giver}", font=f, fill=0)
    d.text((90, 350), f"Đơn vị bán: {unit}", font=f, fill=0)
    d.text((1150, 350), f"Mã số thuế: {tax}", font=f, fill=0)
    d.text((90, 390), "Nhập tại kho: Kho chính", font=f, fill=0)
    xs = [90, 170, 760, 930, 1060, 1200, 1340, 1500, 1680]
    y0, y1, y2, y3 = 450, 495, 560, 600
    for x in xs:
        d.line((x, y0 if x not in (1200,) else y1, x, y3 + 52 * (len(rows) + 1)), fill=0, width=2)
    for y in (y0, y2, y3):
        d.line((xs[0], y, xs[-1], y), fill=0, width=2)
    d.line((1060, y1, 1340, y1), fill=0, width=2)

    def mid(x0, x1, y, t, ft):
        d.text(((x0 + x1) / 2 - d.textlength(t, font=ft) / 2, y), t, font=ft, fill=0)

    s = font(25, True)
    mid(90, 170, 485, "STT", s)
    mid(170, 760, 465, "Tên, nhãn hiệu, quy cách, phẩm chất vật tư,", s)
    mid(170, 760, 505, "dụng cụ, sản phẩm, hàng hoá", s)
    mid(760, 930, 485, "Mã số", s)
    mid(930, 1060, 465, "Đơn vị", s)
    mid(930, 1060, 505, "tính", s)
    mid(1060, 1340, 458, "Số lượng", s)
    mid(1060, 1200, 498, "Theo", s)
    mid(1060, 1200, 526, "chứng từ", s)
    mid(1200, 1340, 498, "Thực", s)
    mid(1200, 1340, 526, "nhập", s)
    mid(1340, 1500, 485, "Đơn giá", s)
    mid(1500, 1680, 485, "Thành tiền", s)
    for k, t in enumerate("A B C D 1 2 3 4".split()):
        mid(xs[k], xs[k + 1], 566, t, font(24))
    y, tot = y3, 0
    for i, (name, code, u, q0, q, p) in enumerate(rows, 1):
        tot += q * p
        mid(90, 170, y + 10, str(i), f)
        d.text((180, y + 10), name, font=f, fill=0)
        mid(760, 930, y + 10, code, f)
        mid(930, 1060, y + 10, u, f)
        for x1, v in ((1190, q0), (1330, q), (1490, p), (1670, q * p)):
            t = vn(v)
            d.text((x1 - d.textlength(t, font=f), y + 10), t, font=f, fill=0)
        y += 52
        d.line((xs[0], y, xs[-1], y), fill=0, width=1)
    mid(170, 760, y + 10, "Cộng", b)
    t = vn(total if total is not None else tot)
    d.text((1670 - d.textlength(t, font=b), y + 10), t, font=b, fill=0)
    y += 52
    d.line((xs[0], y, xs[-1], y), fill=0, width=2)
    d.text((90, y + 30), "Số chứng từ gốc kèm theo: 01", font=f, fill=0)
    for x, t in ((120, "Người lập phiếu"), (520, "Người giao hàng"), (960, "Thủ kho"), (1300, "Kế toán trưởng")):
        d.text((x, y + 90), t, font=b, fill=0)
    return im


def note(rows, no="GH-0215", date="07/03/2026"):
    """Phiếu giao hàng của người bán: rows = (tên, đvt, số lượng, đơn giá)."""
    im = Image.new("RGB", (1654, 1170), "white")
    d = ImageDraw.Draw(im)
    f, b = font(30), font(30, True)
    d.text((90, 60), "CÔNG TY TNHH THIẾT BỊ MINH LONG", font=b, fill=0)
    d.text((90, 100), "MST: 0109999999", font=f, fill=0)
    d.text((620, 170), "PHIẾU GIAO HÀNG", font=font(46, True), fill=0)
    d.text((600, 235), f"Số: {no}    Ngày: {date}", font=f, fill=0)
    d.text((90, 290), "Người giao hàng: Trần Thị Hoa", font=f, fill=0)
    cols = [("TT", 100), ("Tên hàng hoá", 240), ("ĐVT", 820), ("SL", 980), ("Đơn giá", 1120), ("Thành tiền", 1360)]
    for t, x in cols:
        d.text((x, 360), t, font=b, fill=0)
    y, tot = 415, 0
    for i, (name, u, q, p) in enumerate(rows, 1):
        tot += q * p
        d.text((110, y), str(i), font=f, fill=0)
        d.text((200, y), name, font=f, fill=0)
        d.text((820, y), u, font=f, fill=0)
        for x1, v in ((1015, q), (1230, p), (1510, q * p)):
            d.text((x1 - d.textlength(vn(v), font=f), y), vn(v), font=f, fill=0)
        y += 50
    d.text((240, y + 10), "Tổng cộng", font=b, fill=0)
    d.text((1510 - d.textlength(vn(tot), font=b), y + 10), vn(tot), font=b, fill=0)
    return im


def photo(im):
    """Giống ảnh chụp điện thoại: nghiêng nhẹ, nền xám, mờ, nén JPEG."""
    im = im.convert("L").rotate(-0.8, expand=True, fillcolor=205, resample=Image.BICUBIC).filter(ImageFilter.GaussianBlur(0.8))
    return im.point(lambda v: int(v * 0.82 + 25))


ROWS = [("Bàn gỗ làm việc 1m2", "BAN01", "Cái", 10, 8, 1_250_000), ("Ghế xoay văn phòng", "GHE02", "Cái", 20, 20, 480_000), ("Dây điện Cadivi 2x2.5", "DAY03", "Mét", 150, 150, 12_500)]
NOTE = [("Giấy in A4 Double A", "Ram", 50, 72_000), ("Mực in HP 12A", "Hộp", 4, 350_000)]


def make(out):
    Image.init()
    os.makedirs(out, exist_ok=True)
    a, b = slip(ROWS), note(NOTE)
    a.save(f"{out}/phieu-in.png")
    a.save(f"{out}/phieu-quet.pdf", resolution=150)
    photo(a).save(f"{out}/phieu-chup.jpg", quality=72)
    b.save(f"{out}/giao-hang.png")
    slip(ROWS[:1], no="PNK016", total=12_000_000).save(f"{out}/phieu-lech.png")


if __name__ == "__main__":
    import sys
    make(sys.argv[1])
