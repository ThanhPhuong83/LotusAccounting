// Kiểm tra CCDC theo số lượng (sau `python tests/live/t169.py ui`, trước clean). Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-169';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  // Xem trước ghi giảm với ngày mặc định (hôm nay, chưa phân bổ các tháng) báo lỗi trong hộp trước khi nhập ngày — bình thường.
  p.on('response', (r) => { if (r.status() >= 400 && !r.url().endsWith('/disposal/preview')) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);

  await p.goto(E + '/#/assets/tools'); await p.waitForTimeout(1500);
  const grid = await p.locator('.dg-table').first().innerText();
  say(grid.includes('Số lượng') && grid.includes('CC1-1') && /CC1-1[\s\S]*Xuong/.test(grid), `danh mục CCDC có số lượng, CC1-1 ở Xưởng (${grid.replace(/\s+/g, ' ').slice(0, 260)})`);
  await p.screenshot({ path: `erp/${name}-list.png` });

  await p.locator('.dg-table tbody tr', { hasText: 'CC1-1' }).first().click();
  say((await p.locator('.toolbar button', { hasText: 'Huỷ tách' }).count()) === 1, 'CC1-1 có nút Huỷ tách');
  await p.locator('.dg-table tbody tr', { hasText: 'Ban lam viec' }).first().click();
  await p.locator('.dg-table tbody tr').filter({ hasText: /^\s*CC1\s/ }).first().click().catch(() => {});
  const rows = p.locator('.dg-table tbody tr');
  for (let i = 0; i < await rows.count(); i++) {
    const t = await rows.nth(i).innerText();
    if (/(^|\s)CC1(\s|$)/.test(t) && !t.includes('CC1-1')) { await rows.nth(i).click(); break; }
  }
  say((await p.locator('.toolbar button', { hasText: 'Huỷ tách' }).count()) === 0, 'CC1 (gốc) không có nút Huỷ tách');

  await p.locator('.toolbar button', { hasText: 'Điều chuyển' }).click(); await p.waitForTimeout(900);
  let d = await p.locator('.dlg').innerText();
  say(d.includes('Số lượng điều chuyển (có 7 cai)') && d.includes('Các lần tách theo số lượng') && d.includes('CC1-1'), `hộp điều chuyển: có 7 cái, lịch sử tách (${d.replace(/\s+/g, ' ').slice(0, 240)})`);
  const q = p.locator('.dlg label.fld', { hasText: 'Số lượng điều chuyển' }).locator('input');
  await q.click(); await q.fill('2'); await q.press('Tab'); await p.waitForTimeout(300);
  d = await p.locator('.dlg').innerText();
  say(d.includes('Mã CCDC tách') && d.includes('Điều chuyển một phần: 2 cai'), 'nhập 2 cái: hiện mã CCDC tách và ghi chú tách');
  await p.screenshot({ path: `erp/${name}-transfer.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);

  await p.locator('.toolbar button', { hasText: 'Ghi giảm' }).click(); await p.waitForTimeout(900);
  const dq = p.locator('.dlg label.fld', { hasText: 'Số lượng ghi giảm' }).locator('input');
  const dd = p.locator('.dlg label.fld', { hasText: 'Ngày ghi giảm' }).locator('input:not(.date-native)');
  await dd.click(); await dd.fill('20/03/2026'); await dd.press('Tab');
  await dq.click(); await dq.fill('1'); await dq.press('Tab'); await p.waitForTimeout(1200);
  d = await p.locator('.dlg').innerText();
  say(d.includes('Giá trị phần ghi giảm') && d.includes('1.200.000') && d.includes('1.000.000'), `ghi giảm 1/7: giá trị 1,2tr, còn lại 1tr (${d.replace(/\s+/g, ' ').slice(0, 300)})`);
  await p.screenshot({ path: `erp/${name}-dispose.png` });
  await p.keyboard.press('Escape');
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
