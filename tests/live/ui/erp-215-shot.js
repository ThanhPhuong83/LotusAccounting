// Kiểm tra màn Hợp đồng xây dựng (sau `python tests/live/t215.py run`, trước clean):
//   * Quản trị: danh sách 2 hợp đồng (luỹ kế, phải thu theo tiến độ, lưu ý khoản chờ chấp thuận), chi tiết HDXD01 (3 kỳ ghi nhận, dự toán, khoản thay đổi),
//     hộp ghi nhận kỳ tháng 4 → xem trước (tỷ lệ, phiếu sẽ lập Nợ 337 / Có 5112, Nợ 632 / Có 154), hộp thiết lập.
//   * XEM215 (không có quyền ghi sổ): không có nút Ghi nhận kỳ.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-215';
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

  {
    const { p, errs, ctx } = await session('admin', 'Admin@123');
    await p.goto(E + '/#/project/construction'); await p.waitForTimeout(2500);
    const n = await rows(p).count();
    const txt = flat(await p.locator('.dg-table').first().innerText());
    say(n >= 2 && txt.includes('HDXD01') && txt.includes('HDXD02'), `danh sách 2 hợp đồng xây dựng (${n} dòng)`);
    say(txt.includes('Tiến độ kế hoạch') && txt.includes('590.000.000') && txt.includes('50%'), 'cột cách thanh toán, chi phí đã phát sinh 590 tr, hoàn thành 50%');
    await rows(p).filter({ hasText: 'HDXD01' }).first().click(); await p.waitForTimeout(1500);
    const det = flat(await p.locator('[data-testid=cc-detail]').innerText());
    say(det.includes('Kỳ ghi nhận (3)') && det.includes('31/03/2026') && det.includes('550.000.000'), 'chi tiết HDXD01: 3 kỳ, luỹ kế doanh thu 550 tr');
    await p.screenshot({ path: `erp/${name}-list.png`, fullPage: true });
    await p.locator('[data-testid=cc-detail] .seg button', { hasText: 'Khoản thay đổi' }).click(); await p.waitForTimeout(600);
    const vt = flat(await p.locator('[data-testid=cc-detail]').innerText());
    say(vt.includes('Đã chấp thuận') && vt.includes('Chờ chấp thuận') && vt.includes('Tiền thưởng'), 'khoản thay đổi: thưởng đã chấp thuận + khoản chờ');
    await p.locator('[data-testid=cc-detail] .seg button', { hasText: 'Dự toán' }).click(); await p.waitForTimeout(600);
    say(flat(await p.locator('[data-testid=cc-detail]').innerText()).includes('Truot gia vat lieu thep quy 1'), 'dự toán: lần điều chỉnh quý 1');
    await p.locator('[data-testid=cc-detail] .seg button', { hasText: 'Kỳ ghi nhận' }).click(); await p.waitForTimeout(600);

    await p.locator('[data-testid=cc-period]').click(); await p.waitForTimeout(800);
    await p.locator('[data-testid=cc-preview]').click(); await p.waitForTimeout(1500);
    const pv = flat(await p.locator('[data-testid=cc-preview-box]').innerText().catch(() => ''));
    say(pv.includes('30/04/2026') && pv.includes('337') && pv.includes('5112') && pv.includes('632') && pv.includes('154'), `xem trước kỳ tháng 4: ${pv.slice(0, 160)}`);
    await p.screenshot({ path: `erp/${name}-period.png` });
    await p.locator('.dlg button', { hasText: 'Huỷ' }).last().click(); await p.waitForTimeout(300);

    await p.locator('[data-testid=cc-new]').click(); await p.waitForTimeout(1200);
    const sd = flat(await p.locator('.dlg').last().innerText());
    say(sd.includes('Cách thanh toán theo hợp đồng') && sd.includes('đoạn 30') && sd.includes('Nợ 131 / Có 337'), 'hộp thiết lập hợp đồng xây dựng');
    await p.screenshot({ path: `erp/${name}-setup.png` });
    await p.locator('.dlg button', { hasText: 'Huỷ' }).last().click(); await p.waitForTimeout(300);
    say(errs.length === 0, `quản trị không lỗi: ${errs.join(' | ')}`);
    await ctx.close();
  }

  {
    const { p, errs, ctx } = await session('xem215', 'Thu@123456');
    await p.goto(E + '/#/project/construction'); await p.waitForTimeout(2500);
    await rows(p).filter({ hasText: 'HDXD01' }).first().click(); await p.waitForTimeout(1500);
    say(await p.locator('[data-testid=cc-detail]').count() === 1 && await p.locator('[data-testid=cc-period]').count() === 0, 'người không có quyền ghi sổ: xem chi tiết, không có nút Ghi nhận kỳ');
    await p.screenshot({ path: `erp/${name}-viewer.png` });
    say(errs.length === 0, `XEM215 không lỗi: ${errs.join(' | ')}`);
    await ctx.close();
  }
  await browser.close();
  console.log(ok ? 'UI OK' : 'UI CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();
