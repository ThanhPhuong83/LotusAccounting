// Ảnh + kiểm tra phê duyệt tự động (sau `python tests/live/t156.py run` rồi `t156.py ui`, trước clean): danh sách quy trình (hạn mức, cột Tự động),
// form quy trình (3 tuỳ chọn tự động, hạn mức cấp 1, cấp cuối không hạn mức); trưởng phòng: chứng từ 11 tr chờ cấp 1/1, cấp 2 "không cần";
// giám đốc: chứng từ 66 tr trưởng phòng lập — cấp 1 "tự duyệt", chờ cấp 2. Không lỗi trang / API. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-156';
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

  // Quản trị: form quy trình có hạn mức cấp 1 + 3 tuỳ chọn tự động.
  const a = await session('admin', 'Admin@123');
  await a.goto(E + '/#/sys/approval-rules'); await a.waitForTimeout(1500);
  const list = await a.locator('.dg-table tbody').innerText();
  say(list.includes('≤ 50.000.000') && list.includes('gửi duyệt khi lưu') && list.includes('qua cấp người lập') && list.includes('duyệt định kỳ'),
    `danh sách quy trình: hạn mức + cột Tự động (${list.replace(/\s+/g, ' ').slice(0, 200)})`);
  await a.locator('.dg-table tbody tr', { hasText: 'Chi tien' }).first().dblclick(); await a.waitForTimeout(1000);
  const chk = async (t) => a.locator('.dlg label', { hasText: t }).locator('input').isChecked();
  say(await chk('Tự gửi duyệt khi lưu') && await chk('Cấp mà người lập là người duyệt thì tự qua') && await chk('Tự duyệt chứng từ định kỳ'), 'form: 3 tuỳ chọn tự động đã bật');
  const lim = await a.locator('.dlg .plain-table tbody tr').first().locator('input').last().inputValue();
  const last = await a.locator('.dlg .plain-table tbody tr').last().innerText();
  say(lim.replace(/\D/g, '') === '50000000' && last.includes('cấp cuối'), `form: hạn mức cấp 1 = ${lim}, cấp cuối không có hạn mức`);
  await a.screenshot({ path: `erp/${name}-rule.png` });
  await a.keyboard.press('Escape');
  await a.close();

  // Trưởng phòng: chứng từ 11 tr chờ cấp 1, cấp 2 "không cần".
  const t = await session('t156tp', 'Thu@123456');
  await t.goto(E + '/#/overview/approvals'); await t.waitForTimeout(1500);
  const row = t.locator('.dg-table tbody tr', { hasText: '11.000.000' }).first();
  const first = await row.innerText().catch(() => '');
  say(first.includes('1/1'), `Chờ tôi duyệt: PC 11 tr cấp 1/1 (${first.replace(/\s+/g, ' ').slice(0, 120)})`);
  await row.click();
  await t.locator('button', { hasText: 'Mở chứng từ' }).click(); await t.waitForTimeout(2000);
  const bar = await t.locator('.apv').innerText().catch(() => '');
  say(bar.includes('Đang chờ duyệt cấp 1/1') && (await t.locator('.apv-step.apv-skip').count()) === 1 && bar.includes('không cần'),
    `thanh duyệt: chờ cấp 1/1, cấp 2 không cần (${bar.replace(/\s+/g, ' ').slice(0, 160)})`);
  await t.screenshot({ path: `erp/${name}-limit.png` });
  await t.close();

  // Giám đốc: chứng từ 66 tr do trưởng phòng lập — cấp 1 tự duyệt, chờ cấp 2.
  const g = await session('t156gd', 'Thu@123456');
  await g.goto(E + '/#/overview/approvals'); await g.waitForTimeout(1500);
  const gr = await g.locator('.dg-table tbody').innerText();
  say(gr.includes('66.000.000') && gr.includes('2/2'), `Chờ tôi duyệt (giám đốc): PC 66 tr cấp 2/2`);
  await g.locator('.dg-table tbody tr', { hasText: '66.000.000' }).first().click();
  await g.locator('button', { hasText: 'Mở chứng từ' }).click(); await g.waitForTimeout(2000);
  const gb = await g.locator('.apv').innerText().catch(() => '');
  say(gb.includes('Đang chờ duyệt cấp 2/2') && (await g.locator('.apv-step.apv-done').count()) === 1 && gb.includes('tự duyệt'),
    `thanh duyệt: cấp 1 tự duyệt, chờ cấp 2 (${gb.replace(/\s+/g, ' ').slice(0, 160)})`);
  await g.screenshot({ path: `erp/${name}-auto.png` });
  await g.close();

  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
