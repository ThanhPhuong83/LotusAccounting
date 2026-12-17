// Phân xưởng tập hợp chi phí chung (287): ô Vụ việc chi phí chung ở trung tâm công việc, cột ở danh sách, hộp công suất phân xưởng lấy trung tâm đã gắn.
// Chạy trong lúc `python tests/live/t340.py run ui` còn đợi Enter (đơn vị T340). Tham số: "<company_id>" <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    const shot = (n) => dir && p.screenshot({ path: `${dir}/350-${n}.png`, fullPage: true });
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    await p.goto(E + '/#/costing/operations'); await p.reload(); await p.waitForTimeout(2500);
    await p.getByRole('button', { name: 'Trung tâm công việc' }).first().click(); await p.waitForTimeout(1500);
    const rows = p.locator('.dg-row, tbody tr');
    const han = flat(await rows.filter({ hasText: 'HAN' }).first().innerText());
    say(/PXH/.test(han), 'danh sách trung tâm: cột phân xưởng HAN = PXH');
    await rows.filter({ hasText: 'HAN' }).first().dblclick(); await p.waitForTimeout(1500);
    say(/PXH/.test(await p.locator('#wc-cost-job').inputValue().catch(() => '')) || /PXH/.test(flat(await p.locator('.dlg').last().innerText())), 'hộp trung tâm HAN: ô Vụ việc chi phí chung = PXH');
    await shot('trung-tam');
    await p.keyboard.press('Escape'); await p.waitForTimeout(500);

    await p.goto(E + '/#/costing/run'); await p.reload(); await p.waitForTimeout(2500);
    const tb = p.locator('.toolbar').first(); const d = new Date();
    for (let i = 0; i < await tb.locator('select').count(); i++) { const o = await tb.locator('select').nth(i).locator('option').allInnerTexts(); if (o.length === 12) await tb.locator('select').nth(i).selectOption({ index: d.getMonth() }); }
    await p.waitForTimeout(2000);
    await id('ab-settings').click(); await p.waitForTimeout(1500);
    say(/Theo trung tâm gắn vụ việc: HAN, SON|Theo trung tâm gắn vụ việc: SON, HAN/.test(flat(await id('cap-derived-0').innerText())), 'hộp công suất: phân xưởng PXH lấy trung tâm HAN, SON đã gắn');
    await shot('cong-suat');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
