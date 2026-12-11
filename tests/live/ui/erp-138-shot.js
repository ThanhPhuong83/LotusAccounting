// Ảnh + kiểm tra mở rộng phê duyệt (sau `python tests/live/t138.py run` rồi `t138.py ui`, trước clean): form quy trình — cấp 1 hai người (thẻ tên),
// ô Tự ghi sổ; màn Uỷ quyền phê duyệt (D uỷ quyền cho admin); Phê duyệt chứng từ — "Chờ tôi duyệt" có 2 mục duyệt thay D, chọn tất cả → Duyệt 2 mục
// → hết mục chờ (tự ghi sổ). Không lỗi trang / API. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-138';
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

  p.on('dialog', (d) => d.accept(''));
  await p.goto(E + '/#/sys/approval-rules'); await p.waitForTimeout(1500);
  await p.locator('.dg-table tbody tr').first().dblclick(); await p.waitForTimeout(1000);
  const chips = await p.locator('.dlg .apv-chip').count();
  const auto = await p.locator('.dlg label', { hasText: 'Tự ghi sổ khi duyệt xong' }).locator('input').isChecked();
  say(chips === 2 && auto, `form quy trình: cấp 1 hai người (${chips} thẻ), tự ghi sổ ${auto}`);
  await p.screenshot({ path: `erp/${name}-rule.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);

  await p.goto(E + '/#/overview/approval-delegations'); await p.waitForTimeout(1500);
  const dl = await p.locator('.dg-table tbody').innerText();
  say(dl.includes('Nguoi dung T138D') && dl.includes('Đang hiệu lực'), 'màn uỷ quyền: D uỷ quyền cho admin, đang hiệu lực');
  await p.screenshot({ path: `erp/${name}-delegation.png` });

  await p.goto(E + '/#/overview/approvals'); await p.waitForTimeout(1800);
  const rows = await p.locator('.dg-table tbody tr').count();
  const txt = await p.locator('.dg-table tbody').innerText();
  say(rows === 2 && txt.includes('duyệt thay Nguoi dung T138D'), `chờ tôi duyệt: 2 mục duyệt thay D (${rows})`);
  await p.locator('.toolbar label', { hasText: 'Tất cả' }).locator('input').check(); await p.waitForTimeout(300);
  await p.screenshot({ path: `erp/${name}-batch.png` });
  await p.locator('.toolbar button', { hasText: 'Duyệt 2 mục' }).click(); await p.waitForTimeout(500);
  await p.locator('.dlg button', { hasText: 'Duyệt' }).last().click(); await p.waitForTimeout(2500);
  const left = await p.locator('.dg-table tbody tr').count();
  const empty = (await p.locator('.split-fill').innerText()).includes('Không có chứng từ nào chờ bạn duyệt');
  say(left === 0 || empty, `sau khi duyệt hàng loạt: hết mục chờ (${left})`);
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
