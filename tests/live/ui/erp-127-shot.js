// Ảnh + kiểm tra màn Công ty mẹ – công ty con (hợp nhất, C7): cột, form thêm mới (không lưu)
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
  await p.goto(E + '/#/gl/consolidation-links'); await p.waitForTimeout(2000);
  const cols = (await p.locator('.dg-table thead th').allInnerTexts()).join(',');
  await p.locator('.toolbar button', { hasText: 'Thêm' }).first().click(); await p.waitForTimeout(800);
  const dlg = (await p.locator('.dlg').first().innerText()).replace(/\s+/g, ' ');
  const btnOwn = await p.locator('button', { hasText: 'Thay đổi tỷ lệ sở hữu' }).count();
  console.log('quan hệ mẹ – con:', cols.slice(0, 100), '| nút thay đổi tỷ lệ:', btnOwn, '|', dlg.includes('Tỷ lệ sở hữu') && dlg.includes('lợi thế thương mại') && dlg.includes('Cách hợp nhất') ? 'form đủ ô' : 'THIẾU',
    errs.length === 0 && cols.includes('Sở hữu') && btnOwn === 1 ? 'OK' : 'BAD');
  await p.screenshot({ path: `erp/${name}.png` });
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
