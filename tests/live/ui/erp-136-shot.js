// Ảnh + kiểm tra đánh lại số chứng từ (sau `python tests/live/t136.py run` rồi `t136.py ui`, trước clean): tháng 01/2026 phiếu thu — xem trước 7 phiếu, 6 đổi số,
// 1 số gõ tay giữ nguyên; bấm Đánh lại số → xác nhận → đã đổi; xem trước lại không còn gì đổi; mục có trong sơ đồ quy trình Tổng hợp.
// Không lỗi trang / API. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-136';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1440, height: 900 } });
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

  await p.goto(E + '/#/gl/renumber'); await p.waitForTimeout(1500);
  const pickMonth = async (loc, v) => { const [y, m] = v.split('-'); await loc.locator('select').nth(1).selectOption(String(+y)); await loc.locator('select').nth(0).selectOption(String(+m)); };
  await pickMonth(p.locator('[data-testid="rn-from"]'), '2026-01');
  await pickMonth(p.locator('[data-testid="rn-to"]'), '2026-01');
  await p.locator('.toolbar label.tb-field select').selectOption('PT');
  await p.locator('button', { hasText: 'Xem trước' }).click(); await p.waitForTimeout(1200);
  const rows = await p.locator('.dg-table tbody tr').count();
  const info = await p.locator('.toolbar .muted.small').innerText();
  say(rows === 7 && info.includes('6 sẽ đổi số') && info.includes('1 số gõ tay'), `xem trước: 7 phiếu, 6 đổi, 1 gõ tay (${rows}; ${info})`);
  const tbl = await p.locator('.dg-table tbody').innerText();
  say(tbl.includes('PT-TAY-01') && tbl.includes('Số gõ tay — giữ nguyên'), 'số gõ tay hiện "giữ nguyên"');
  await p.screenshot({ path: `erp/${name}-preview.png` });
  await p.locator('.toolbar button', { hasText: 'Đánh lại số 6 chứng từ' }).click(); await p.waitForTimeout(500);
  await p.locator('.dlg button', { hasText: 'Đánh lại số' }).click(); await p.waitForTimeout(1500);
  const done = await p.locator('.toolbar .muted.small').innerText();
  say(done.includes('6 đã đổi số'), `đã đánh lại: ${done}`);
  await p.screenshot({ path: `erp/${name}-done.png` });
  await p.locator('button', { hasText: 'Xem trước' }).click(); await p.waitForTimeout(1200);
  const again = await p.locator('.toolbar .muted.small').innerText();
  say(again.includes('0 sẽ đổi số'), `xem trước lại: ${again}`);

  await p.goto(E + '/#/gl/flow'); await p.waitForTimeout(1500);
  const flow = await p.locator('.pf-node', { hasText: 'Đánh lại số chứng từ' }).count();
  say(flow === 1, 'sơ đồ quy trình Tổng hợp có Đánh lại số chứng từ');
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
