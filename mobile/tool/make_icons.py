"""Sinh biểu tượng app Android / iOS / Web từ một ảnh vuông.

    python tool/make_icons.py [ảnh_nguồn]      (mặc định assets/images/logo.png)

Nên dùng ảnh logo 1024 x 1024 px trước khi đưa lên App Store / CH Play (logo hiện có 128 px nên biểu tượng lớn hơi mờ).
Cần Python 3 + Pillow.
"""
import json
import os
import sys

from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
src = Image.open(sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, 'assets', 'images', 'logo.png')).convert('RGBA')


def icon(size, pad=0.06, bg=(255, 255, 255, 255)):
    """Nền trắng, logo giữa, chừa lề `pad` mỗi bên (iOS không cho nền trong suốt)."""
    canvas = Image.new('RGBA', (size, size), bg)
    inner = max(1, round(size * (1 - 2 * pad)))
    logo = src.resize((inner, inner), Image.LANCZOS)
    canvas.alpha_composite(logo, ((size - inner) // 2, (size - inner) // 2))
    return canvas


def save(img, *path, rgb=False):
    p = os.path.join(ROOT, *path)
    os.makedirs(os.path.dirname(p), exist_ok=True)
    (img.convert('RGB') if rgb else img).save(p)


# Android
for folder, px in {'mdpi': 48, 'hdpi': 72, 'xhdpi': 96, 'xxhdpi': 144, 'xxxhdpi': 192}.items():
    save(icon(px), 'android', 'app', 'src', 'main', 'res', f'mipmap-{folder}', 'ic_launcher.png')

# iOS: theo Contents.json của AppIcon (kích thước điểm x tỉ lệ)
iset = os.path.join(ROOT, 'ios', 'Runner', 'Assets.xcassets', 'AppIcon.appiconset')
for im in json.load(open(os.path.join(iset, 'Contents.json'), encoding='utf-8'))['images']:
    if 'filename' not in im:
        continue
    pt = float(im['size'].split('x')[0])
    scale = int(im['scale'].rstrip('x'))
    save(icon(round(pt * scale)), 'ios', 'Runner', 'Assets.xcassets', 'AppIcon.appiconset', im['filename'], rgb=True)

# Web ESS
save(icon(32, pad=0.02), 'web', 'favicon.png')
for px in (192, 512):
    save(icon(px), 'web', 'icons', f'Icon-{px}.png')
    save(icon(px, pad=0.14), 'web', 'icons', f'Icon-maskable-{px}.png')
print('Đã sinh biểu tượng Android / iOS / Web.')
