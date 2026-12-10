// Ảnh ghép PDF theo nội dung trong gói hoá đơn mua: tải gói ZIP (t105.py zip <tệp>) ở Nhập hoá đơn mua từ tệp XML → thẻ hoá đơn 601 / 602 có PDF tên máy quét
// gắn nhãn "theo nội dung", 4 PDF chưa gắn; tối. Chạy t105.py run trước (đơn vị thử T105), xong t105.py clean. Tham số: <tên ảnh> <id đơn vị> <tệp ZIP>.
const { chromium } = require('playwright');
(async () => {
  const name = process.argv[2] || 'pdf-content-pairing';
  const cid = Number(process.argv[3]);
  const zip = process.argv[4];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);
  const go = async (key) => { await p.goto(E + '/#/'); await p.waitForTimeout(300); await p.goto(E + '/#/' + key); await p.waitForTimeout(1800); };
  const shot = async (n) => p.screenshot({ path: `erp/${name}-${n}.png` });

  await go('purchase/xml-import');
  await p.locator('input[type=file]').first().setInputFiles(zip);
  await p.waitForTimeout(3500);
  const badges = await p.locator('.att-chip .badge:has-text("theo nội dung")').count();
  console.log('content badges:', badges, badges === 2 ? 'OK' : 'BAD');
  const loose = await p.locator('.pinv-loose-head').innerText().catch(() => '');
  console.log('loose:', JSON.stringify(loose), loose.includes('4 tệp chưa gắn') ? 'OK' : 'BAD');
  const toastText = await p.locator('.toast').first().innerText().catch(() => '');
  console.log('toast:', JSON.stringify(toastText), toastText.includes('theo nội dung PDF') ? 'OK' : 'BAD');
  await shot('1-bundle');
  await p.locator('.att-chip', { hasText: 'scan_0001.pdf' }).scrollIntoViewIfNeeded();
  await shot('2-card');

  await p.evaluate(() => localStorage.setItem('erp-theme', 'dark'));
  await p.reload(); await p.waitForTimeout(1200);
  await go('purchase/xml-import');
  await p.locator('input[type=file]').first().setInputFiles(zip);
  await p.waitForTimeout(3500);
  await p.locator('.att-chip', { hasText: 'scan_0001.pdf' }).scrollIntoViewIfNeeded();
  await shot('3-dark');
  await p.evaluate(() => localStorage.setItem('erp-theme', 'light'));
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
