// Kiểm tra hoa hồng trên web (sau `python tests/live/t188.py ui`, trước clean): danh mục chính sách, bảng tính theo NV (khi xuất hoá đơn / theo tiền đã thu),
// chi tiết theo hoá đơn, hạch toán, danh sách các lần hạch toán. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-188';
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

  await p.goto(E + '/#/sales/commission-rules'); await p.waitForTimeout(1500);
  const rules = await p.locator('.dg-table tbody tr').allInnerTexts();
  say(rules.length === 4 && rules.some((t) => t.includes('Lãi gộp') && t.includes('Nhom A')), `chính sách: ${rules.length}`);
  await p.screenshot({ path: `erp/${name}-rules.png` });

  await p.goto(E + '/#/sales/commissions'); await p.waitForTimeout(1200);
  const dates = p.locator('.toolbar .date-input input.inp');
  await dates.nth(0).fill('01/03/2026'); await dates.nth(0).press('Enter');
  await dates.nth(1).fill('31/03/2026'); await dates.nth(1).press('Enter'); await p.waitForTimeout(1500);
  const sum = async () => (await p.locator('.split-top .dg-table tbody tr').allInnerTexts()).map((t) => t.replace(/\s+/g, ' '));
  let s = await sum();
  say(s.length === 2 && s[0].includes('NV01') && s[0].includes('80.000') && s[1].includes('37.500'), `khi xuất hoá đơn: ${s.join(' | ')}`);
  say((await p.locator('.check-strip').innerText()).includes('1 hoá đơn bán'), 'cảnh báo hoá đơn chưa có NV');
  say((await p.locator('.split-bottom .dg-table tbody tr').count()) === 3, 'chi tiết: 3 hoá đơn');
  await p.screenshot({ path: `erp/${name}-invoiced.png` });

  await p.locator('.toolbar select.tb-select').selectOption('collected'); await p.waitForTimeout(400);
  const asOf = p.locator('.toolbar .date-input input.inp').nth(2);
  await asOf.fill('31/03/2026'); await asOf.press('Enter'); await p.waitForTimeout(1500);
  s = await sum();
  say(s[0].includes('40.000') && (await p.locator('.toolbar button', { hasText: 'Hạch toán' }).first().innerText()).includes('40.000'), `theo tiền đã thu: ${s[0]}`);
  await p.locator('.split-top .dg-table tbody tr').first().click(); await p.waitForTimeout(400);
  const d1 = (await p.locator('.split-bottom .dg-table tbody tr').allInnerTexts()).map((t) => t.replace(/\s+/g, ' '));
  say(d1.length === 1 && d1[0].includes('50%'), `chi tiết NV01: ${d1.join(' | ')}`);
  await p.screenshot({ path: `erp/${name}-collected.png` });

  await p.locator('.toolbar button', { hasText: 'Hạch toán' }).first().click(); await p.waitForTimeout(800);
  const vals = await p.locator('[data-testid=commission-post] input').evaluateAll((xs) => xs.map((x) => x.value).join(' '));
  say(vals.includes('31/03/2026') && vals.includes('6411') && vals.includes('3341'), `hộp hạch toán: ${vals}`);
  await p.locator('.dlg button', { hasText: 'Hạch toán' }).last().click(); await p.waitForTimeout(1500);
  s = await sum();
  say(s[0].includes('40.000') && /40\.000 0$/.test(s[0].trim()), `sau hạch toán: ${s[0]}`);
  await p.locator('.toolbar button', { hasText: 'Các lần hạch toán' }).click(); await p.waitForTimeout(800);
  const hist = await p.locator('[data-testid=commission-postings] tbody tr').allInnerTexts();
  say(hist.length === 1 && hist[0].includes('40.000') && hist[0].includes('Đã thu tới 31/03/2026'), `các lần hạch toán: ${hist.join(' | ').replace(/\s+/g, ' ')}`);
  await p.screenshot({ path: `erp/${name}-history.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
