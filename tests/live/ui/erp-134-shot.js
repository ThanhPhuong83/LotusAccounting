// Ảnh + kiểm tra phê duyệt nhiều cấp (sau `python tests/live/t134.py run` rồi `t134.py ui`): đăng nhập người duyệt cấp 2 (t134gd) —
// Phê duyệt chứng từ › Chờ tôi duyệt có PC 45 tr; mở chứng từ → thanh phê duyệt cấp 1 đã duyệt, cấp 2 đang chờ, có nút Duyệt; Quy trình phê duyệt (admin);
// Đề nghị thu chi có cột Đang chờ duyệt. Không lỗi trang / API. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-134';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  const E = 'http://localhost:5180';
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };

  async function session(user, pw) {
    const p = await browser.newPage({ viewport: { width: 1440, height: 900 } });
    p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    p.on('response', (r) => { if (r.status() >= 400 && !r.url().includes('/auth/')) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', user); await p.fill('input[type=password]', pw); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.reload(); await p.waitForTimeout(1200);
    return p;
  }

  // Người duyệt cấp 2.
  const g = await session('t134gd', 'Thu@123456');
  await g.goto(E + '/#/overview/approvals'); await g.waitForTimeout(1500);
  const rows = await g.locator('.dg-table tbody tr').count();
  const first = rows ? await g.locator('.dg-table tbody tr').first().innerText() : '';
  say(rows === 1 && first.includes('45.000.000') && first.includes('2/2'), `Chờ tôi duyệt: 1 dòng PC 45 tr cấp 2/2 (${rows}: ${first.replace(/\s+/g, ' ').slice(0, 120)})`);
  await g.screenshot({ path: `erp/${name}-mine.png` });
  await g.locator('button', { hasText: 'Mở chứng từ' }).click(); await g.waitForTimeout(2000);
  const bar = await g.locator('.apv').innerText().catch(() => '');
  say(bar.includes('Đang chờ duyệt cấp 2/2') && (await g.locator('.apv-step.apv-done').count()) === 1 && (await g.locator('.apv button', { hasText: 'Duyệt' }).count()) === 1,
    `thanh phê duyệt: cấp 1 đã duyệt, chờ cấp 2, có nút Duyệt (${bar.replace(/\s+/g, ' ').slice(0, 140)})`);
  await g.screenshot({ path: `erp/${name}-voucher.png` });
  await g.close();

  // Quản trị: quy trình phê duyệt + đề nghị thu chi.
  const a = await session('admin', 'Admin@123');
  await a.goto(E + '/#/sys/approval-rules'); await a.waitForTimeout(1500);
  const rules = await a.locator('.dg-table tbody tr').count();
  say(rules === 2, `Quy trình phê duyệt: 2 quy trình (${rules})`);
  await a.locator('.dg-table tbody tr').first().dblclick(); await a.waitForTimeout(800);
  say((await a.locator('.dlg .plain-table tbody tr').count()) >= 1, 'mở form sửa quy trình có bảng các cấp');
  await a.screenshot({ path: `erp/${name}-rules.png` });
  await a.keyboard.press('Escape');
  await a.goto(E + '/#/cash/requests'); await a.waitForTimeout(1500);
  say((await a.locator('.dg-table thead th', { hasText: 'Đang chờ duyệt' }).count()) === 1, 'Đề nghị thu chi có cột Đang chờ duyệt');
  await a.goto(E + '/#/overview/approvals'); await a.waitForTimeout(1000);
  await a.locator('.seg button', { hasText: 'Tất cả' }).click(); await a.waitForTimeout(1200);
  const all = await a.locator('.dg-table tbody tr').count();
  say(all === 7, `Tất cả: 7 lần gửi duyệt (${all})`);
  await a.screenshot({ path: `erp/${name}-all.png` });

  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
