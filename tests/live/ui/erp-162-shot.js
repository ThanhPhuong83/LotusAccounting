// Ảnh + kiểm tra màn bán hàng mới (sau `python tests/live/t162.py run`, trước clean): Biểu đồ bán hàng (KPI, lãi gộp, tooltip), Lãi lỗ theo đơn đặt hàng,
// Giảm giá hàng bán (lập mới tích sẵn), Thu nợ khách hàng. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-162';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);

  await p.goto(E + '/#/sales/charts'); await p.waitForTimeout(1500);
  const di = p.locator('.toolbar input:not(.date-native)');
  await di.nth(0).fill('01/01/2026'); await di.nth(0).press('Tab');
  await di.nth(1).fill('31/03/2026'); await di.nth(1).press('Tab'); await p.waitForTimeout(1800);
  const kpi = await p.locator('.kpis').innerText();
  say(kpi.includes('2.600.000') && kpi.includes('800.000') && kpi.includes('30,8%') && kpi.includes('2.860.000'),
    `KPI bán: doanh thu 2.600.000, lãi gộp 800.000 (30,8%), phải thu 2.860.000 (${kpi.replace(/\s+/g, ' ').slice(0, 260)})`);
  await p.locator('svg.chart rect').nth(10).hover(); await p.waitForTimeout(300);
  say((await p.locator('.chart-tip').innerText()).includes('Lãi gộp: 700.000'), 'tooltip T2: lãi gộp 700.000');
  await p.screenshot({ path: `erp/${name}-charts.png` });
  await p.goto(E + '/#/sales/order-profit'); await p.waitForTimeout(1500);
  await p.getByRole('button', { name: /^Xem$/ }).first().click(); await p.waitForTimeout(1800);
  const t = await p.locator('.dg-table').first().innerText();
  say(t.includes('SO26020001') && t.includes('(Bán không theo đơn)') && t.includes('700.000'), 'lãi lỗ theo đơn đặt hàng: đơn SO + bán không theo đơn');
  await p.screenshot({ path: `erp/${name}-order.png` });
  await p.goto(E + '/#/sales/allowances'); await p.waitForTimeout(1500);
  say((await p.locator('.dg-table').first().locator('tbody tr').count()) === 1, 'Giảm giá hàng bán: 1 chứng từ');
  await p.getByRole('button', { name: /^Mới$/ }).first().click(); await p.waitForTimeout(1500);
  say(await p.locator('.dlg label:has-text("Chỉ giảm giá") input[type=checkbox]').isChecked(), 'Mới: đã tích sẵn Chỉ giảm giá');
  await p.keyboard.press('Escape');
  await p.goto(E + '/#/sales/collect'); await p.waitForTimeout(1500);
  say((await p.locator('body').innerText()).includes('Thu nợ khách hàng'), 'Thu nợ khách hàng mở màn thu tiền theo hoá đơn');
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
