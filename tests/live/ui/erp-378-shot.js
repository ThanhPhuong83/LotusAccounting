// Kiểm tra màn Thiết lập kho theo việc, Nhận hàng, việc kho và màn hình máy cầm tay /#/kho (307) — sau `python tests/live/t378.py run`, trước clean. Tham số: <company_id>.
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1500, height: 1000 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400 && !r.url().includes('/wms-device/')) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  const flat = (s) => s.replace(/\s+/g, ' ');
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);

  // ---------------- thiết lập
  await p.goto(E + '/#/inventory/wms-setup'); await p.waitForTimeout(1500);
  let g = flat(await p.locator('.dg-table').first().innerText());
  say(g.includes('K1') && g.includes('NHAN') && g.includes('Ô cố định của mặt hàng → Ô đang có cùng mặt hàng, còn chỗ → Ô trống'), 'thẻ Kho: K1 bật, vị trí nhận NHAN, thứ tự quy tắc');
  await p.screenshot({ path: 'erp/erp-wms-setup-wh.png' });
  await p.locator('[data-testid=wms-tab-zones]').click(); await p.waitForTimeout(1500);
  const body = flat(await p.locator('body').innerText());
  say(body.includes('Khu NH') && body.includes('Nhận hàng') && body.includes('A02') && body.includes('In nhãn tất cả'), 'thẻ Khu & vị trí: khu, vị trí, thứ tự đi');
  say(await p.locator('[data-testid=wms-bin-zone-A01]').inputValue() !== '', 'vị trí A01 đã gắn khu');
  await p.screenshot({ path: 'erp/erp-wms-setup-zones.png' });
  await p.locator('[data-testid=wms-tab-fixed]').click(); await p.waitForTimeout(1200);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('OC'), 'thẻ Ô cố định: OC → A02');
  await p.locator('[data-testid=wms-tab-devices]').click(); await p.waitForTimeout(1200);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('M1'), 'thẻ Máy cầm tay: M1');
  // cấp mã mới để gắn máy ở bước sau
  await p.locator('.dg-table tbody tr', { hasText: 'M1' }).first().click();
  p.once('dialog', (d) => d.accept());
  await p.locator('button', { hasText: 'Cấp lại mã' }).click(); await p.waitForTimeout(500);
  const conf = p.locator('.dlg').last(); if (await conf.locator('button', { hasText: /Đồng ý|OK|Xác nhận|Có/ }).count()) await conf.locator('button', { hasText: /Đồng ý|OK|Xác nhận|Có/ }).first().click();
  await p.waitForTimeout(800);
  const token = await p.locator('[data-testid=wms-token]').inputValue();
  say(token.length > 10, 'cấp lại mã máy, hiện một lần');
  await p.screenshot({ path: 'erp/erp-wms-setup-token.png' });
  await p.locator('.dlg').last().locator('button', { hasText: 'Đã ghi lại' }).click();
  await p.locator('[data-testid=wms-tab-workers]').click(); await p.waitForTimeout(1000);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('NV01'), 'thẻ Nhân viên kho: NV01');
  await p.locator('[data-testid=wms-tab-labels]').click(); await p.waitForTimeout(600);
  say(await p.locator('[data-testid=wms-label-print]').isDisabled(), 'thẻ In nhãn: chưa chọn mặt hàng thì chưa in');

  // ---------------- việc kho
  await p.goto(E + '/#/inventory/wms-work'); await p.waitForTimeout(1600);
  g = flat(await p.locator('.dg-table').first().innerText());
  say(g.includes('NH26') && g.includes('DM01') && g.includes('MH26') && g.includes('Đơn bằng USD'), 'phiếu nhận: chứng từ đã ghi sổ / nháp kèm lý do');
  await p.screenshot({ path: 'erp/erp-wms-work-receipts.png' });
  await p.locator('.dg-table tbody tr', { hasText: 'MH26120001' }).first().dblclick(); await p.waitForTimeout(1000);
  say(flat(await p.locator('.dlg').last().innerText()).includes('L01') && flat(await p.locator('.dlg').last().innerText()).includes('VT26'), 'chi tiết phiếu nhận: dòng quét, việc cất, phiếu điều chuyển');
  await p.screenshot({ path: 'erp/erp-wms-work-detail.png' });
  await p.locator('.dlg').last().locator('button', { hasText: 'Đóng' }).last().click();
  await p.locator('[data-testid=wmsw-tab-tasks]').click(); await p.waitForTimeout(1500);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('KIEM'), 'việc cất: KIEM chờ cất');
  await p.screenshot({ path: 'erp/erp-wms-work-tasks.png' });
  await p.locator('[data-testid=wmsw-tab-history]').click(); await p.waitForTimeout(1500);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('A02'), 'đã cất: lịch sử có A02');
  await p.screenshot({ path: 'erp/erp-wms-work-history.png' });

  // ---------------- máy cầm tay (điện thoại dọc)
  const m = await browser.newPage({ viewport: { width: 400, height: 820 } });
  m.on('pageerror', (e) => errs.push('kho pageerror: ' + e.message));
  await m.goto(E + '/#/kho?t=' + encodeURIComponent(token)); await m.waitForTimeout(1500);
  say(flat(await m.locator('body').innerText()).includes('Đăng nhập nhân viên kho'), 'máy: gắn mã, chờ nhân viên đăng nhập');
  await m.fill('[data-testid=kh-login-code]', 'NV01'); await m.fill('[data-testid=kh-login-pin]', '1234'); await m.locator('[data-testid=kh-login-ok]').click(); await m.waitForTimeout(1500);
  say(flat(await m.locator('body').innerText()).includes('Lê Thủ Kho'), 'máy: NV01 đã đăng nhập');
  await m.screenshot({ path: 'erp/erp-kho-home.png' });
  await m.locator('[data-testid=kh-go-receive]').click(); await m.waitForTimeout(1200);
  say(await m.locator('[data-testid=kh-order-DM01]').count() === 1, 'máy: danh sách đơn còn hàng phải nhận');
  await m.screenshot({ path: 'erp/erp-kho-orders.png' });
  await m.locator('[data-testid=kh-order-DM01]').click(); await m.waitForTimeout(1500);
  await m.fill('[data-testid=kh-scan]', 'OC'); await m.keyboard.press('Enter'); await m.waitForTimeout(2500);
  const rc = flat(await m.locator('[data-testid=kh-items]').innerText());
  say(rc.includes('phiếu này 1'), 'máy: quét mã hàng không theo lô cộng 1');
  await m.screenshot({ path: 'erp/erp-kho-receipt.png' });
  await m.locator('[data-testid=kh-back]').click(); await m.waitForTimeout(500); await m.locator('[data-testid=kh-back]').click(); await m.waitForTimeout(600);
  await m.locator('[data-testid=kh-go-putaway]').click(); await m.waitForTimeout(1500);
  say(await m.locator('[data-testid=kh-task-KIEM]').count() === 1, 'máy: việc cất KIEM');
  await m.screenshot({ path: 'erp/erp-kho-tasks.png' });
  await m.locator('[data-testid=kh-task-KIEM]').click(); await m.waitForTimeout(800);
  say((await m.locator('[data-testid=kh-suggest]').innerText()).trim().length > 0, 'máy: vị trí gợi ý chữ to');
  await m.screenshot({ path: 'erp/erp-kho-task.png' });

  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
