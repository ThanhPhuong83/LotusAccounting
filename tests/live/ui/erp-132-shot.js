// Ảnh + kiểm tra sơ đồ quy trình nghiệp vụ ở đầu các phân hệ (đơn vị 1, chỉ đọc) — mỗi phân hệ có nhóm "Quy trình" đứng đầu menu,
// sơ đồ có các bước, bấm ô mở đúng màn; không lỗi trang / API. Tham số: <tiền tố tên ảnh>.
const { chromium } = require('playwright');
(async () => {
  const name = process.argv[2] || 'flow';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('console', (m) => { if (m.type() === 'warning' && m.text().includes('Sơ đồ quy trình')) errs.push(m.text()); });
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate(() => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = 1; localStorage.setItem('erp.session', JSON.stringify(s)); });
  await p.reload(); await p.waitForTimeout(1200);
  let ok = true;
  const mods = ['gl', 'cash', 'ar', 'ap', 'sales', 'purchase', 'inventory', 'costing', 'assets', 'tax', 'payroll', 'project'];
  for (const m of mods) {
    await p.goto(E + `/#/${m}/flow`); await p.waitForTimeout(700);
    const steps = await p.locator('.pf-stage').count();
    const nodes = await p.locator('.pf-node').count();
    const firstGroup = (await p.locator('.side-group > .side-group-title').first().innerText()).split('\n')[0];
    const good = steps >= 3 && nodes >= 5 && firstGroup.toLowerCase().includes('quy trình');
    if (!good) ok = false;
    console.log(m, 'bước', steps, 'ô', nodes, 'nhóm đầu', JSON.stringify(firstGroup), good ? 'OK' : 'BAD');
  }
  // Bấm ô "Phiếu thu tiền mặt" ở sơ đồ Tiền → mở đúng màn.
  await p.goto(E + '/#/cash/flow'); await p.waitForTimeout(700);
  await p.screenshot({ path: `erp/${name}-cash.png` });
  await p.locator('.pf-node', { hasText: 'Phiếu thu tiền mặt' }).first().click(); await p.waitForTimeout(800);
  const h = await p.evaluate(() => window.location.hash);
  console.log('bấm ô → ', h, h === '#/cash/receipts' ? 'OK' : 'BAD'); if (h !== '#/cash/receipts') ok = false;
  // Sơ đồ tổng thể: ô "Quy trình nghiệp vụ" dẫn sang sơ đồ phân hệ.
  await p.goto(E + '/#/overview/flow'); await p.waitForTimeout(800);
  await p.screenshot({ path: `erp/${name}-overview.png` });
  await p.locator('.pf-node').first().click(); await p.waitForTimeout(800);
  const h2 = await p.evaluate(() => window.location.hash);
  console.log('tổng thể → ', h2, h2 === '#/purchase/flow' ? 'OK' : 'BAD'); if (h2 !== '#/purchase/flow') ok = false;
  // Màn hẹp: sơ đồ xếp dọc.
  await p.setViewportSize({ width: 800, height: 1000 });
  await p.goto(E + '/#/sales/flow'); await p.waitForTimeout(800);
  await p.screenshot({ path: `erp/${name}-sales-narrow.png`, fullPage: true });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
