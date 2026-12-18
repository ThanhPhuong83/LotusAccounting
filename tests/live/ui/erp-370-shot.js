// Lịch ngày, tải năng lực dùng giờ chuẩn bị theo bảng giờ, ca (303): bảng lịch ghi giờ còn lại và "chuẩn bị … giờ theo bảng giờ, ca (quy trình … giờ)" ở chú thích, hộp công đoạn;
// tải năng lực ô tổ sơn 4,5 giờ, chi tiết ô có cột Chuẩn bị; công đoạn của lệnh: giờ còn lại có dấu * kèm chú thích.
// Chạy trong lúc `python tests/live/t359.py run ui` còn đợi Enter (đơn vị T359). Tham số: "<cid>|<ngày lịch>|<lệnh ghế trắng>|<lệnh ghế đen>|<lệnh bàn trắng>" <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const [cidText, due, ca, cb, cc] = process.argv[2].split('|'); const cid = Number(cidText); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  const offset = Math.round((new Date(due + 'T00:00:00') - new Date(new Date().toDateString())) / 86400000);
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    const shot = (n) => dir && p.screenshot({ path: `${dir}/370-${n}.png`, fullPage: true });
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    // ---- Bảng lịch (theo ngày)
    await p.goto(E + '/#/costing/operations'); await p.reload(); await p.waitForTimeout(2500);
    await id('op-tab-board').click(); await p.waitForTimeout(2000);
    const tc = await id(`sb-op-${cc}-10`).first().getAttribute('title');
    say(/1 giờ, chuẩn bị 0 giờ theo bảng giờ, ca \(quy trình 1 giờ\)/.test(tc), 'bảng lịch: bàn trắng 1 giờ, chuẩn bị 0 theo bảng giờ, ca — ' + tc.split('\n')[1]);
    const tb = await id(`sb-op-${cb}-10`).first().getAttribute('title');
    say(/1,5 giờ, chuẩn bị 0,5 giờ theo bảng giờ, ca/.test(tb), 'bảng lịch: ghế đen 1,5 giờ (chuẩn bị 0,5)');
    await shot('bang-lich');
    await id(`sb-op-${cc}-10`).first().click(); await p.waitForTimeout(800);
    say(/chuẩn bị 0 giờ theo bảng giờ, ca \(quy trình 1 giờ\)/.test(flat(await id('sb-setup').innerText())), 'hộp công đoạn: còn 1 giờ (chuẩn bị 0 giờ theo bảng giờ, ca)');
    await p.keyboard.press('Escape'); await p.waitForTimeout(400);

    // ---- Tải năng lực
    await id('op-tab-capacity').click(); await p.waitForTimeout(2000);
    const cell = id(`cap-SON-${offset}`);
    say(/^4,5\/7$/.test(flat(await cell.innerText()).trim()), 'tải năng lực ô tổ sơn ngày lịch: 4,5 / 7 giờ (' + flat(await cell.innerText()) + ')');
    await cell.click(); await p.waitForTimeout(1500);
    const row = flat(await p.locator('.dg-row, tbody tr', { hasText: cc }).last().innerText());
    say(/0 giờ \(quy trình 1\)/.test(row), 'chi tiết ô: bàn trắng chuẩn bị 0 giờ (quy trình 1) — ' + row);
    await shot('tai-nang-luc');

    // ---- Công đoạn của lệnh
    await p.goto(E + '/#/costing/production-orders'); await p.waitForTimeout(2000);
    await p.locator('.dg-row, tbody tr', { hasText: cc }).first().click(); await p.waitForTimeout(1200);
    await p.locator('button.tab', { hasText: 'Công đoạn' }).first().click(); await p.waitForTimeout(800);
    const rem = id('op-rem-setup-10').first();
    say(flat(await rem.innerText()) === '1*' && /Gồm 0 giờ chuẩn bị theo bảng giờ, ca \(quy trình 1 giờ\)/.test(await rem.getAttribute('title')), 'công đoạn của lệnh: giờ còn lại 1* kèm chú thích');
    await shot('lenh');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
