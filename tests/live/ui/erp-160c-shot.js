// Ảnh + kiểm tra Biểu đồ mua hàng (sau `python tests/live/t160.py run`, trước clean): KPI, cột theo tháng (tooltip), thanh ngang nhà cung cấp / mặt hàng / tuổi nợ,
// dạng bảng; ảnh sáng và tối. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-160';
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

  await p.goto(E + '/#/purchase/charts'); await p.waitForTimeout(1500);
  const di = p.locator('.toolbar input:not(.date-native)');
  await di.nth(0).fill('01/01/2026'); await di.nth(0).press('Tab');
  await di.nth(1).fill('31/03/2026'); await di.nth(1).press('Tab'); await p.waitForTimeout(1800);
  const kpi = await p.locator('.kpis').innerText();
  say(kpi.includes('2.500.000') && kpi.includes('2.700.000') && kpi.includes('500.000'), `KPI: mua 2.500.000, phải trả 2.700.000, chờ hoá đơn 500.000 (${kpi.replace(/\s+/g, ' ').slice(0, 220)})`);
  say((await p.locator('svg.chart path:not([d=""])').count()) === 2, 'biểu đồ tháng: 2 cột có giá trị');
  const bars = await p.locator('.hbar-row').count();
  say(bars === 2 + 2 + 6, `thanh ngang: 2 nhà cung cấp, 2 mặt hàng, 6 nhóm tuổi nợ (${bars})`);
  await p.locator('svg.chart rect').nth(10).hover(); await p.waitForTimeout(300);
  say((await p.locator('.chart-tip').innerText()).includes('1.500.000'), 'tooltip tháng 2: 1.500.000');
  await p.screenshot({ path: `erp/${name}-light.png` });
  await p.locator('.card-title', { hasText: 'Nhà cung cấp mua nhiều nhất' }).locator('button').click(); await p.waitForTimeout(300);
  say((await p.locator('.mini-table').innerText()).includes('60%'), 'dạng bảng: tỷ trọng NCC1 60%');
  await p.evaluate(() => document.documentElement.setAttribute('data-theme', 'dark')); await p.waitForTimeout(400);
  await p.screenshot({ path: `erp/${name}-dark.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
