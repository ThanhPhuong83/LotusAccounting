// Tính giá thành: báo chi phí đổi sau lần tính, tháng sau đã tính — sau `python tests/live/t176.py ui2`, trước clean.
// Tham số: <company_id>. API=http://localhost:5191 để chạy với API khác cổng của web.
const { chromium } = require('playwright');
const E = 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]);
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    const ctx = await browser.newContext({ viewport: { width: 1500, height: 950 } });
    const pg = await ctx.newPage();
    pg.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    if (process.env.API) await pg.route('**/api/**', async (r) => {
      try { await r.fulfill({ response: await r.fetch({ url: r.request().url().replace(E, process.env.API) }) }); } catch { await r.abort().catch(() => {}); }
    });
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await pg.goto(E + '/#/costing/period-end'); await pg.reload(); await pg.waitForTimeout(2000);
    const month = async () => {
      const sel = pg.locator('.toolbar select').first(); await sel.selectOption('1');
      await pg.locator('.toolbar select').nth(1).selectOption('2026'); await pg.waitForTimeout(1800);
    };
    await month();
    const step = pg.locator('.pe-step').filter({ hasText: 'Tính giá thành sản phẩm' });
    say((await step.getAttribute('class')).includes('pe-stale') && (await step.innerText()).includes('cần chạy lại'), 'thực hiện cuối kỳ: bước giá thành báo đỏ');
    await pg.screenshot({ path: 'erp/erp-288-period.png' });
    await step.getByRole('button', { name: 'Tính giá thành' }).click(); await pg.waitForTimeout(2500);
    say(await pg.locator('[data-testid="costing-stale"]').count() === 1, 'màn tính giá thành tháng 1: báo chi phí đã đổi');
    const later = pg.locator('[data-testid="costing-later"]');
    say((await later.innerText()).includes('02/2026 (cần tính lại)'), 'tháng sau đã tính, cần tính lại: ' + (await later.innerText()).slice(0, 90));
    await pg.screenshot({ path: 'erp/erp-288-costing.png' });
    await later.locator('button').first().click(); await pg.waitForTimeout(2000);
    say(await pg.locator('[data-testid="costing-stale"]').count() === 1 && await later.count() === 0, 'bấm tháng 2: mở tháng 2, cũng báo đổi');
    await pg.goto(E + '/#/costing/run'); await pg.waitForTimeout(800);
    await pg.locator('[title*="ướng dẫn"], [aria-label*="ướng dẫn"]').first().click(); await pg.waitForTimeout(1500);
    say((await pg.locator('body').innerText()).includes('Màn này dùng để làm gì'), 'nút "?" mở hướng dẫn màn Tính giá thành');
    await pg.screenshot({ path: 'erp/erp-288-guide.png' });
  } catch (e) { ok = false; console.log('BAD ' + e.message.slice(0, 400)); }
  if (errs.length) { ok = false; console.log('LỖI:', errs.slice(0, 5).join(' | ')); }
  console.log(ok ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close(); process.exit(ok ? 0 : 1);
})();
