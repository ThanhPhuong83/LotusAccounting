// Ảnh + kiểm tra phân trang phía máy chủ ở Theo dõi thanh toán hoá đơn bán (cỡ trang 2, sang trang 2, tổng còn nợ giữ nguyên) và Soát xét chứng từ
// bất thường (chọn dấu hiệu tải lại theo dấu hiệu) trên đơn vị 1 (chỉ đọc). Tham số: <tên ảnh>.
const { chromium } = require('playwright');
(async () => {
  const name = process.argv[2] || 'server-paging-2';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  const reqs = [];
  const p = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
  p.on('request', (r) => { if (r.url().includes('/api/reports/')) reqs.push(decodeURIComponent(r.url().replace(/^.*\/api/, ''))); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate(() => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = 1; localStorage.setItem('erp.session', JSON.stringify(s));
    localStorage.setItem('erp.grid.invoice-payments.ar/invoice-payments', JSON.stringify({ widths: {}, frozen: 0, pageSize: 2 })); });
  await p.reload(); await p.waitForTimeout(1200);
  const pager = async () => (await p.locator('.dg-pager span').first().innerText()).replace(/\s+/g, ' ');
  await p.goto(E + '/#/ar/invoice-payments'); await p.waitForTimeout(2000);
  const p1 = await pager();
  const t1 = await p.locator('.dg-total').innerText();
  await p.screenshot({ path: `erp/${name}-1-invoices.png` });
  await p.locator('[aria-label="Trang sau"]').click(); await p.waitForTimeout(1200);
  const p2 = await pager();
  console.log('invoice pages:', p1, '|', p2, p1.includes('1–2') && p2.includes('3–') ? 'OK' : 'BAD');
  console.log('totals kept:', (await p.locator('.dg-total').innerText()) === t1 ? 'OK' : 'BAD');
  await p.goto(E + '/#/ai/anomalies'); await p.waitForTimeout(2000);
  const all = await pager();
  const btn = p.locator('.toolbar .btn-sm:not([disabled])').nth(1);
  const label = (await btn.innerText()).replace(/\s+/g, ' ');
  await btn.click(); await p.waitForTimeout(1500);
  const one = await pager();
  console.log('anomalies:', all, '| rule', label, '→', one);
  await p.screenshot({ path: `erp/${name}-2-anomalies.png` });
  console.log('requests:', reqs.filter((r) => r.includes('anomalies') || r.includes('invoice-payments')).slice(0, 8).join(' | '));
  console.log('errors:', errs.length ? errs.join(' | ') : 'none');
  await browser.close();
})();
