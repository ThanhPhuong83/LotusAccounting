// Kiểm tra màn Soạn hàng, giao hàng và luồng soạn / đóng thùng / giao trên máy cầm tay /#/kho (308) — sau `python tests/live/t379.py run`, trước clean. Tham số: <company_id>.
// Dữ liệu: t379 để lại đơn DB02 còn 2 OC giao thiếu → lập phiếu soạn ở văn phòng, máy cầm tay lấy, đóng thùng, giao.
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
  const apiCall = (method, path) => p.evaluate(async ([m, u]) => {
    const s = JSON.parse(localStorage.getItem('erp.session'));
    const r = await fetch('/api' + u, { method: m, headers: { Authorization: 'Bearer ' + s.token, 'X-Company-Id': String(s.companyId) } });
    return r.json();
  }, [method, path]);

  // ---------------- cần soạn → lập phiếu
  await p.goto(E + '/#/inventory/wms-pick'); await p.waitForTimeout(1600);
  let g = flat(await p.locator('.dg-table').first().innerText());
  say(g.includes('DB02') && !g.includes('DB01'), 'cần soạn: đơn DB02 còn phần giao thiếu, DB01 đã giao hết không hiện');
  await p.screenshot({ path: 'erp/erp-wms-pick-sources.png' });
  await p.locator('[data-testid=wmsp-src-production]').click(); await p.waitForTimeout(500);
  await p.locator('[data-testid=wmsp-src-sale]').click(); await p.waitForTimeout(500);
  await p.locator('.dg-table tbody tr', { hasText: 'DB02' }).first().click();
  await p.locator('[data-testid=wmsp-src-create]').click(); await p.waitForTimeout(1200);
  say(await p.locator('[data-testid=wmsp-q-OC]').inputValue() === '2', 'lập phiếu: mặc định số còn phải soạn (2)');
  await p.screenshot({ path: 'erp/erp-wms-pick-create.png' });
  await p.locator('[data-testid=wmsp-create-save]').click(); await p.waitForTimeout(1500);
  g = flat(await p.locator('.dg-table').first().innerText());
  say(g.includes('Đang soạn') || g.includes('Mở'), 'phiếu soạn mới hiện ở thẻ Phiếu soạn');
  await p.screenshot({ path: 'erp/erp-wms-pick-list.png' });
  const picks = await apiCall('GET', `/wms/picks?warehouseId=${JSON.parse(require('fs').readFileSync(__dirname + '/../state379.json', 'utf8')).k1}&status=open`);
  const pk = picks.find((x) => x.order_no === 'DB02') ?? picks[0];
  say(!!pk, 'API: phiếu soạn đang mở ' + (pk ? pk.pick_no : ''));

  // ---------------- máy cầm tay
  const devs = await apiCall('GET', '/wms/devices');
  const tok = await apiCall('POST', `/wms/devices/${devs.find((d) => d.code === 'M1').id}/token`);
  const m = await browser.newPage({ viewport: { width: 400, height: 820 } });
  m.on('pageerror', (e) => errs.push('kho pageerror: ' + e.message));
  m.on('dialog', (d) => d.accept());
  await m.goto(E + '/#/kho?t=' + encodeURIComponent(tok.token)); await m.waitForTimeout(1500);
  await m.fill('[data-testid=kh-login-code]', 'NV01'); await m.fill('[data-testid=kh-login-pin]', '1234'); await m.locator('[data-testid=kh-login-ok]').click(); await m.waitForTimeout(1500);
  await m.locator('[data-testid=kh-go-pick]').click(); await m.waitForTimeout(1500);
  say(await m.locator(`[data-testid=kh-pick-${pk.pick_no}]`).count() === 1, 'máy: danh sách phiếu soạn có ' + pk.pick_no);
  await m.screenshot({ path: 'erp/erp-kho-picks.png' });
  await m.locator(`[data-testid=kh-pick-${pk.pick_no}]`).click(); await m.waitForTimeout(1500);
  const binTxt = (await m.locator('[data-testid=kh-pick-bin]').innerText()).trim();
  say(binTxt.length > 0, 'máy: việc soạn hiện vị trí chữ to: ' + binTxt);
  await m.screenshot({ path: 'erp/erp-kho-pick-task.png' });
  if (binTxt === 'Chưa rõ vị trí') await m.locator('button', { hasText: 'Hàng chưa xếp vị trí' }).click();
  else { await m.fill('[data-testid=kh-pick-scanbin]', 'LOC:' + binTxt); await m.keyboard.press('Enter'); }
  await m.waitForTimeout(500);
  await m.fill('[data-testid=kh-pick-scanitem]', 'OC'); await m.keyboard.press('Enter'); await m.waitForTimeout(1500);
  say(await m.locator('[data-testid=kh-pick-qty]').inputValue() !== '', 'máy: quét đúng hàng → nhập số lấy');
  await m.screenshot({ path: 'erp/erp-kho-pick-take.png' });
  await m.locator('[data-testid=kh-pick-take]').click(); await m.waitForTimeout(2500);
  say(await m.locator('[data-testid=kh-route-done]').count() === 1, 'máy: lấy hết việc');
  await m.locator('[data-testid=kh-route-done] button', { hasText: 'Mở phiếu' }).click(); await m.waitForTimeout(1500);
  await m.locator('[data-testid=kh-box-new]').click(); await m.waitForTimeout(1500);
  await m.fill('[data-testid=kh-pack-scan]', 'OC'); await m.keyboard.press('Enter'); await m.waitForTimeout(1200);
  if (await m.locator('[data-testid=kh-pack-ok]').count()) { await m.locator('[data-testid=kh-pack-ok]').click(); await m.waitForTimeout(1500); }
  say(flat(await m.locator('[data-testid=kh-boxes]').innerText()).includes('OC'), 'máy: thùng 1 có OC');
  await m.screenshot({ path: 'erp/erp-kho-pick-pack.png' });

  // ---------------- văn phòng: chi tiết, đợt soạn, xác nhận giao
  await p.locator('.btn', { hasText: 'Xem' }).first().click(); await p.waitForTimeout(1200);
  await p.locator('.dg-table tbody tr', { hasText: pk.pick_no }).first().dblclick(); await p.waitForTimeout(1200);
  const dlg = flat(await p.locator('.dlg').last().innerText());
  say(dlg.includes('OC') && dlg.includes('GH1'), 'chi tiết phiếu: việc đã lấy về GH1, thùng');
  await p.screenshot({ path: 'erp/erp-wms-pick-detail.png' });
  await p.locator('.dlg').last().locator('button', { hasText: 'Đóng' }).last().click();
  await p.locator('.dg-table tbody tr', { hasText: pk.pick_no }).first().click();
  await p.locator('[data-testid=wmsp-ship]').click(); await p.waitForTimeout(500);
  const conf = p.locator('.dlg').last(); await conf.locator('button', { hasText: /Đồng ý|OK|Xác nhận|Có/ }).first().click();
  await p.waitForTimeout(2000);
  await p.locator('.btn', { hasText: 'Xem' }).first().click(); await p.waitForTimeout(1200);
  g = flat(await p.locator('.dg-table tbody tr', { hasText: pk.pick_no }).first().innerText());
  say(g.includes('Đã giao') && /XK|GH/.test(g), 'xác nhận giao ở văn phòng → phiếu giao hàng: ' + g);
  await p.screenshot({ path: 'erp/erp-wms-pick-shipped.png' });
  await p.locator('[data-testid=wmsp-tab-waves]').click(); await p.waitForTimeout(1500);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('Chuyến sáng'), 'thẻ Đợt soạn: đợt "Chuyến sáng" đã xong');
  await p.screenshot({ path: 'erp/erp-wms-pick-waves.png' });

  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
