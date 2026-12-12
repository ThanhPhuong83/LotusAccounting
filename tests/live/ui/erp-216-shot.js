// Kiểm tra màn Kiểm kê luân phiên (sau `python tests/live/t216.py run`, trước clean):
//   * Quản trị: lịch đếm (tổng hợp nhóm, xem trước 60 ngày → 3 mặt hàng nhóm A hạn 11/01/2027), chọn P1 → lập biên bản → mở biên bản đếm mù (ẩn sổ sách);
//     thẻ Phân loại ABC (lần gần nhất, P4 gán tay), Độ chính xác (A 66,67%), Chính sách.
//   * KHO216 (không có quyền ghi sổ): không có nút Phân loại lại / Lưu chính sách.
// Tham số: <company_id> [tiền tố tên ảnh]. Ảnh lập biên bản thật — chụp lại thì clean + run.
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-216';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const E = 'http://localhost:5180';
  const flat = (s) => s.replace(/\s+/g, ' ');

  async function session(user, pw) {
    const ctx = await browser.newContext({ viewport: { width: 1600, height: 1000 } });
    const p = await ctx.newPage();
    const errs = [];
    p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.request().method() + ' ' + r.url().replace(E, '')); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', user); await p.fill('input[type=password]', pw); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; s.scope = null; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.reload(); await p.waitForTimeout(1500);
    return { p, errs, ctx };
  }
  const rows = (p) => p.locator('.dg-table').first().locator('tbody tr');
  const tab = async (p, t) => { await p.locator('[data-testid=cc-tabs] button', { hasText: t }).click(); await p.waitForTimeout(1500); };

  {
    const { p, errs, ctx } = await session('admin', 'Admin@123');
    await p.goto(E + '/#/inventory/cycle-count'); await p.waitForTimeout(2500);
    say(await p.locator('[data-testid=cc-unconfigured]').count() === 0, 'đã khai chính sách: không có dải cảnh báo');
    const cls = flat(await p.locator('[data-testid=cc-classes]').innerText());
    say(cls.includes('Nhóm A · 3 mặt hàng') && cls.includes('12 lần / năm (31 ngày)'), `tổng hợp nhóm: ${cls.slice(0, 140)}`);
    await p.locator('.toolbar select').nth(1).selectOption('60'); await p.waitForTimeout(1500);
    const txt = flat(await p.locator('.dg-table').first().innerText());
    say(await rows(p).count() === 3 && txt.includes('11/01/2027') && txt.includes('Sắp tới'), `xem trước 60 ngày: 3 mặt hàng nhóm A hạn 11/01/2027 (${await rows(p).count()})`);
    await p.screenshot({ path: `erp/${name}-schedule.png`, fullPage: true });
    await rows(p).filter({ hasText: 'P1' }).first().locator('input[type=checkbox]').check(); await p.waitForTimeout(300);
    await p.locator('[data-testid=cc-create-picked]').click(); await p.waitForTimeout(800);
    await p.locator('[data-testid=cc-create-ok]').click(); await p.waitForTimeout(2500);
    const dlg = flat(await p.locator('.dlg').last().innerText());
    say(dlg.includes('Kiểm kê luân phiên') && dlg.includes('đếm mù') && dlg.includes('ẩn') && dlg.includes('P1'), `biên bản luân phiên đếm mù: ${dlg.slice(0, 120)}`);
    await p.screenshot({ path: `erp/${name}-count.png` });
    await p.locator('.dlg button', { hasText: 'Đóng' }).last().click(); await p.waitForTimeout(1200);
    say(flat(await p.locator('.dg-table').first().innerText()).includes('KK'), 'lịch đếm hiện biên bản đang mở của P1');

    await tab(p, 'Phân loại ABC');
    const info = flat(await p.locator('[data-testid=cc-abc-run-info]').innerText());
    const g = flat(await p.locator('.dg-table').first().innerText());
    say(info.includes('A 2 / B 1 / C 2') && g.includes('Hang de mat cap') && g.includes('69,77%'), `phân loại ABC: ${info.slice(0, 120)}`);
    await p.screenshot({ path: `erp/${name}-abc.png`, fullPage: true });
    await tab(p, 'Độ chính xác');
    const acc = flat(await p.locator('[data-testid=cc-accuracy]').innerText());
    say(acc.includes('66,67%') && acc.includes('96,88%'), `độ chính xác: ${acc.slice(0, 200)}`);
    await p.screenshot({ path: `erp/${name}-accuracy.png`, fullPage: true });
    await tab(p, 'Chính sách');
    say(flat(await p.locator('[data-testid=cc-policy]').innerText()).includes('Nhóm A (31 ngày)') && await p.locator('[data-testid=cc-policy-save]').count() === 1, 'chính sách: chu kỳ, nút lưu');
    await p.screenshot({ path: `erp/${name}-policy.png` });
    say(errs.length === 0, `quản trị không lỗi: ${errs.join(' | ')}`);
    await ctx.close();
  }

  {
    const { p, errs, ctx } = await session('kho216', 'Thu@123456');
    await p.goto(E + '/#/inventory/cycle-count'); await p.waitForTimeout(2500);
    await tab(p, 'Phân loại ABC');
    say(await p.locator('[data-testid=cc-abc-run]').count() === 0, 'thủ kho: không có nút Phân loại lại');
    await tab(p, 'Chính sách');
    say(await p.locator('[data-testid=cc-policy-save]').count() === 0, 'thủ kho: không lưu được chính sách');
    await p.screenshot({ path: `erp/${name}-viewer.png` });
    say(errs.length === 0, `KHO216 không lỗi: ${errs.join(' | ')}`);
    await ctx.close();
  }
  await browser.close();
  console.log(ok ? 'UI OK' : 'UI CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();
