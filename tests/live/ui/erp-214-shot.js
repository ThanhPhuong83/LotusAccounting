// Kiểm tra màn Giao dịch nội bộ (sau `python tests/live/t214.py run`, trước clean), đơn vị A (T214A):
//   * Quản trị: thẻ Chứng từ nội bộ (lọc tất cả, chiều đi / đến, phiếu đối ứng, ghép tay, menu xử lý); thẻ Đối chiếu (số dư hai bên khớp, biên bản hai bên
//     xác nhận + phiếu bù trừ); thẻ Quan hệ (2 quan hệ, bảng ánh xạ TK nội bộ 14 dòng / TK đối ứng 20 dòng có vế Nợ / Có, sửa quan hệ).
//   * XEM214 (chỉ xem): không có thẻ Quan hệ, không có nút Lập biên bản.
// Tham số: <company_id A> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-214';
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

  // ---------------- Quản trị ----------------
  {
    const { p, errs, ctx } = await session('admin', 'Admin@123');
    await p.goto(E + '/#/gl/intra'); await p.waitForTimeout(2500);
    say(await rows(p).count() === 0 || flat(await p.locator('.split').first().innerText()).includes('Không có chứng từ nội bộ'), 'mặc định lọc "Cần xử lý": không còn chứng từ cần xử lý');
    await p.locator('[data-testid=intra-state]').selectOption(''); await p.waitForTimeout(1500);
    const n = await rows(p).count();
    const txt = flat(await p.locator('.dg-table').first().innerText());
    say(n === 7, `tất cả chứng từ nội bộ: 6 chiều đi + 1 chiều đến (${n} dòng)`);
    say(txt.includes('Đi') && txt.includes('Đến') && txt.includes('ghép tay') && txt.includes('Đã khớp') && txt.includes('T214C'), 'có chiều đi / đến, ghép tay, đã khớp, công ty cùng tập đoàn');
    await p.screenshot({ path: `erp/${name}-links.png`, fullPage: true });
    await rows(p).filter({ hasText: 'T214C' }).first().click({ button: 'right' }); await p.waitForTimeout(400);
    const menu = flat(await p.locator('.ctx').first().innerText().catch(() => ''));
    say(menu.includes('Mở chứng từ gốc') && menu.includes('Lập lại phiếu đối ứng') && menu.includes('Xác nhận đã xử lý'), `menu xử lý chứng từ nội bộ: ${menu.slice(0, 120)}`);
    await p.screenshot({ path: `erp/${name}-menu.png` });
    await p.keyboard.press('Escape'); await p.waitForTimeout(300);

    await p.locator('[data-testid=intra-tabs] button', { hasText: 'Đối chiếu' }).click(); await p.waitForTimeout(2500);
    const st = flat(await p.locator('[data-testid=intra-recon-status]').innerText());
    say(st.includes('chênh lệch 0') && st.includes('0 chứng từ chưa đối ứng'), `đối chiếu khớp: ${st}`);
    const page = flat(await p.locator('.split').first().innerText());
    say(page.includes('1361') && page.includes('3361') && page.includes('500.000.000'), 'bảng số dư hai bên có vốn cấp 1361 / 3361 500 tr');
    const rec = flat(await p.locator('.card', { hasText: 'Biên bản đối chiếu' }).locator('.dg-table tbody tr').first().innerText());
    say(!rec.includes('Chưa') && rec.includes('T214A') && rec.includes('T214B'), `biên bản: hai bên đã xác nhận, phiếu bù trừ hai đơn vị (${rec.slice(0, 160)})`);
    say(await p.locator('[data-testid=intra-recon-create]').count() === 1, 'có nút Lập biên bản');
    await p.screenshot({ path: `erp/${name}-recon.png`, fullPage: true });

    await p.locator('[data-testid=intra-tabs] button', { hasText: 'Quan hệ' }).click(); await p.waitForTimeout(1500);
    const rel = rows(p).filter({ hasText: 'T214B' });
    say(await rows(p).filter({ hasText: 'T214A' }).count() === 2, 'quản trị thấy 2 quan hệ của T214A');
    await rel.first().click(); await p.waitForTimeout(300);
    await p.locator('[data-testid=intra-rel-maps]').click(); await p.waitForTimeout(1500);
    const na = await p.locator('[data-testid=intra-map-accounts] tbody tr').count();
    const nc = await p.locator('[data-testid=intra-map-contra] tbody tr').count();
    say(na === 14 && nc === 20, `ánh xạ: TK nội bộ ${na} dòng, TK đối ứng ${nc} dòng`);
    const dir = await p.locator('[data-testid=intra-map-contra] tbody tr').first().locator('select').nth(1).inputValue();
    say(dir === 'c' || dir === 'd', `TK đối ứng có vế Nợ / Có (${dir})`);
    await p.screenshot({ path: `erp/${name}-maps.png` });
    await p.locator('.dlg button', { hasText: 'Huỷ' }).last().click(); await p.waitForTimeout(300);
    await rel.first().dblclick(); await p.waitForTimeout(1500);
    const dlg = flat(await p.locator('.dlg').last().innerText());
    say(dlg.includes('trực thuộc hạch toán phụ thuộc') && dlg.includes('Thông tư 99/2025/TT-BTC'), 'sửa quan hệ cấp trên – trực thuộc');
    await p.screenshot({ path: `erp/${name}-relation.png` });
    await p.locator('.dlg button', { hasText: 'Huỷ' }).last().click(); await p.waitForTimeout(300);
    say(errs.length === 0, `quản trị không lỗi: ${errs.join(' | ')}`);
    await ctx.close();
  }

  // ---------------- XEM214: chỉ xem ----------------
  {
    const { p, errs, ctx } = await session('xem214', 'Thu@123456');
    await p.goto(E + '/#/gl/intra'); await p.waitForTimeout(2500);
    say(await p.locator('[data-testid=intra-tabs] button', { hasText: 'Quan hệ' }).count() === 0, 'người xem không có thẻ Quan hệ');
    await p.locator('[data-testid=intra-tabs] button', { hasText: 'Đối chiếu' }).click(); await p.waitForTimeout(2000);
    say(await p.locator('[data-testid=intra-recon-create]').count() === 0, 'không có nút Lập biên bản');
    await p.screenshot({ path: `erp/${name}-viewer.png` });
    say(errs.length === 0, `XEM214 không lỗi: ${errs.join(' | ')}`);
    await ctx.close();
  }
  await browser.close();
  console.log(ok ? 'UI OK' : 'UI CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();
