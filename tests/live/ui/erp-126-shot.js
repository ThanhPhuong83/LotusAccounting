// Ảnh + kiểm tra danh mục Chương trình khuyến mại (C6: cột, form thêm mới) và nút Áp khuyến mại trên hoá đơn bán / đơn đặt hàng mới, đơn vị 1 (không lưu gì)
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
  await p.goto(E + '/#/sales/promotions'); await p.waitForTimeout(2000);
  const cols = (await p.locator('.dg-table thead th').allInnerTexts()).join(',');
  await p.locator('.toolbar button', { hasText: 'Thêm' }).first().click(); await p.waitForTimeout(800);
  const dlg = (await p.locator('.dialog, [role=dialog]').first().innerText()).replace(/\s+/g, ' ');
  await p.screenshot({ path: `erp/${name}-1-dm.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);
  await p.goto(E + '/#/sales/invoices'); await p.waitForTimeout(2000);
  await p.locator('button.btn-primary', { hasText: 'Mới' }).first().click(); await p.waitForTimeout(1500);
  const btn = await p.getByRole('button', { name: /Áp khuyến mại/ }).count();
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);
  await p.goto(E + '/#/sales/orders'); await p.waitForTimeout(2000);
  await p.locator('button.btn-primary', { hasText: 'Mới' }).first().click(); await p.waitForTimeout(1500);
  const btnSo = await p.getByRole('button', { name: /Áp khuyến mại/ }).count();
  console.log('danh mục KM:', cols.slice(0, 80), '| form:', dlg.includes('Loại ưu đãi') && dlg.includes('Hàng tặng') ? 'có ô ưu đãi' : 'THIẾU', '| HĐ bán nút Áp khuyến mại:', btn, '| đơn đặt hàng:', btnSo,
    errs.length === 0 && cols.includes('Ưu đãi') && btn === 1 && btnSo === 1 ? 'OK' : 'BAD');
  await p.screenshot({ path: `erp/${name}.png` });
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
