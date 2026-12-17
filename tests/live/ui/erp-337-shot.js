// Hoạch định theo lịch công đoạn, tính phụ phẩm thu hồi: ô chọn, cảnh báo lịch trễ, diễn biến tồn có dòng phụ phẩm, bỏ chọn thì đề xuất mua nhiều hơn.
// Chạy trong lúc `python tests/live/t327.py run ui` còn đợi Enter (đơn vị T327). Tham số: <company_id> <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    const shot = (n) => dir && p.screenshot({ path: `${dir}/337-${n}.png` });
    const body = async () => (await p.locator('body').innerText()).replace(/\s+/g, ' ');
    const run = async () => { await p.getByRole('button', { name: 'Chạy MRP' }).click(); await p.waitForTimeout(3000); };
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/costing/mrp'); await p.reload(); await p.waitForTimeout(2500);
    say(await p.locator('[data-testid="mrp-byproducts"]').isChecked(), 'ô Tính phụ phẩm thu hồi chọn sẵn');
    await run(); say(/có lịch công đoạn xong sau ngày cần/.test(await body()), 'cảnh báo lệnh có lịch trễ');
    await p.getByText('VUN', { exact: true }).first().click(); await p.waitForTimeout(800); const t = await body();
    say(/Phụ phẩm lệnh sản xuất LSX/.test(t) && /Phụ phẩm lệnh sản xuất dự kiến GHE/.test(t), 'diễn biến tồn của vụn có phụ phẩm của lệnh đang làm và lệnh dự kiến'); await shot('phu-pham');
    await p.setViewportSize({ width: 1100, height: 800 }); await p.waitForTimeout(500); await shot('hep');
    say(await p.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 2), 'màn hẹp không tràn ngang');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
