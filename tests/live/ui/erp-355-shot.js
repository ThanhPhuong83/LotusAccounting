// Xếp lại giờ, ca theo tiến độ xưởng (291): thanh việc đang chạy ở trạm, dòng nhắc thay đổi chưa xếp (chế độ chỉ nhắc), hộp Tuỳ chọn có cách xếp lại giờ, ca.
// Chạy trong lúc `python tests/live/t345.py run ui` còn đợi Enter (đơn vị T345). Tham số: "<company_id>|<hôm nay>|<số lệnh gấp>" <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const [cidText, day, mo] = process.argv[2].split('|'); const cid = Number(cidText); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    const shot = (n) => dir && p.screenshot({ path: `${dir}/355-${n}.png`, fullPage: true });
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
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
    say(await p.locator('.shb-bar.shb-run', { hasText: mo }).count() >= 1 && await p.locator('.shb-run-dot').count() >= 1, 'thanh việc đang chạy ở trạm có viền, chấm xanh');
    say(/1 thay đổi từ xưởng .* chưa xếp lại — bấm Xếp giờ, ca/.test(flat(await id('sf-pending').innerText())), 'chế độ chỉ nhắc: dòng nhắc 1 thay đổi chưa xếp');
    say(!/khi xưởng báo tiến độ/.test(await id('sf-plan-at').innerText()), 'chế độ chỉ nhắc: không ghi tự xếp lại khi xưởng báo');
    await shot('bang');
    await id('sf-rebuild').click(); await p.waitForTimeout(2000);
    say(await id('sf-pending').count() === 0, 'bấm Xếp giờ, ca: hết nhắc');
    await id('op-settings').click(); await p.waitForTimeout(800);
    say(/Bảng giờ, ca nhắc/.test(await id('ops-replan').locator('input').inputValue()), 'Tuỳ chọn: cách xếp lại giờ, ca đang là chỉ nhắc');
    await id('ops-replan').locator('input').click(); await p.waitForTimeout(400);
    await shot('tuy-chon');
    await p.locator('.combo-opt', { hasText: 'Tự xếp lại giờ, ca' }).first().click(); await p.waitForTimeout(300);
    await p.locator('.dlg').last().getByRole('button', { name: 'Lưu' }).click(); await p.waitForTimeout(1500);
    await p.locator('[data-testid="shift-board"] .toolbar .icon-btn[title="Làm tươi"]').click(); await p.waitForTimeout(1500);
    say(/khi xưởng báo tiến độ/.test(await id('sf-plan-at').innerText()), 'đổi sang tự xếp lại: bảng ghi tự xếp lại khi xưởng báo');
    await shot('tu-dong');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
