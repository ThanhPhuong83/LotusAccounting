// Xếp giờ, ca (289): Bảng lịch chế độ Theo giờ, ca (khung ca, giờ nghỉ, thanh công đoạn, cảnh báo không vừa ca, nút Xếp giờ, ca) và giờ dự kiến trên trạm.
// Chạy trong lúc `python tests/live/t342.py run ui` còn đợi Enter (đơn vị T342). Tham số: "<company_id>|<ngày +1>|<mã trạm>" <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const [cidText, day, tok] = process.argv[2].split('|'); const cid = Number(cidText); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  const watch = (p) => { p.on('pageerror', (e) => errs.push(e.message)); p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); }); };
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage(); watch(p);
    const shot = (n) => dir && p.screenshot({ path: `${dir}/352-${n}.png`, fullPage: true });
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/costing/operations'); await p.reload(); await p.waitForTimeout(2500);
    await p.getByRole('button', { name: 'Bảng lịch' }).first().click(); await p.waitForTimeout(1500);
    await id('sb-view').getByRole('button', { name: 'Theo giờ, ca' }).click(); await p.waitForTimeout(1500);
    const [y, m, d] = day.split('-');
    const di = p.locator('[data-testid="shift-board"] .toolbar input').first();
    await di.fill(`${d}/${m}/${y}`); await di.press('Enter'); await p.waitForTimeout(1800);
    say(await id('shb-CAT').count() === 1 && await id('shb-MAY').count() === 1 && await p.locator('[data-testid="shb-DG"]').count() === 0, 'bảng giờ, ca: hàng CAT, MAY (có ca), không có DG');
    say(await p.locator('.shb-break').count() >= 2 && await p.locator('.shb-win').count() >= 2, 'khung ca và giờ nghỉ');
    const bars = await p.locator('.shb-bar').count();
    say(bars >= 5, `các thanh công đoạn (${bars})`);
    const mayH = await id('shb-MAY').locator('.shb-track').evaluate((e) => e.getBoundingClientRect().height);
    say(mayH >= 60, 'MAY hai máy: hai làn');
    say(/không gán ca|chưa gán ca/.test(flat(await p.locator('[data-testid="shift-board"]').innerText())), 'nhắc trung tâm có lịch chưa gán ca');
    await shot('gio-ca');
    await id('sf-rebuild').click(); await p.waitForTimeout(2000);
    say(/Đã xếp giờ, ca/.test(flat(await p.locator('body').innerText())), 'bấm Xếp giờ, ca');
    const dd = p.locator('[data-testid="shift-board"] .seg button', { hasText: '3 ngày' }); await dd.click(); await p.waitForTimeout(1800);
    say(await id('sf-spill').count() === 1 && await p.locator('.shb-spill').count() >= 1, '3 ngày: cảnh báo và thanh màu cam của công đoạn không vừa ca');
    await shot('ba-ngay');

    const t = await (await browser.newContext({ viewport: { width: 1280, height: 800 } })).newPage(); watch(t);
    await t.goto(E + '/#/xuong?t=' + encodeURIComponent(tok)); await t.reload(); await t.waitForTimeout(2500);
    const job = flat(await t.locator('[data-testid="xg-jobs"]').innerText());
    say(/Dự kiến \d{2}\/\d{2} 06:00–09:00/.test(job), 'trạm: việc đầu tiên ghi dự kiến 06:00–09:00');
    dir && await t.screenshot({ path: `${dir}/352-tram.png` });
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
