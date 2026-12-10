// Ảnh + kiểm tra màn Sổ chữ T của một tài khoản (TK 111, đơn vị 1, chỉ đọc): hai bên Nợ / Có, số dư đầu / cuối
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
  await p.goto(E + '/#/gl/t-account'); await p.waitForTimeout(2500);
  const head = await p.locator('.report-head h2').innerText();
  const tables = await p.locator('table.plain-table').count();
  const txt = (await p.locator('.pad').first().innerText()).replace(/\s+/g, ' ');
  console.log('sổ chữ T:', head, '| bảng:', tables, '|', txt.slice(0, 120), errs.length === 0 && tables === 2 && txt.includes('Số dư cuối kỳ') ? 'OK' : 'BAD');
  await p.screenshot({ path: `erp/${name}.png` });
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
