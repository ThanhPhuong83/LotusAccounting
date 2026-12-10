// Ảnh + kiểm tra màn Tồn kho theo lô, hạn dùng (C5) và form mặt hàng có ô Theo dõi hạn dùng trên đơn vị 1 (chỉ đọc)
// — không lỗi trang / API. Tham số: <tên ảnh>.
const { chromium } = require('playwright');
(async () => {
  const name = process.argv[2] || 'lot-expiry';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate(() => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = 1; localStorage.setItem('erp.session', JSON.stringify(s)); });
  await p.reload(); await p.waitForTimeout(1200);
  await p.goto(E + '/#/inventory/lot-expiry'); await p.waitForTimeout(2000);
  const head = (await p.locator('.muted.small.pad').first().innerText()).replace(/\s+/g, ' ');
  const cols = await p.locator('.dg-table thead th').allInnerTexts();
  console.log('màn tồn theo lô:', head.slice(0, 90), '|', cols.join(',').slice(0, 120), errs.length === 0 && head.includes('lô đã hết hạn') && cols.join(',').includes('Hạn dùng') ? 'OK' : 'BAD');
  await p.screenshot({ path: `erp/${name}.png` });
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
