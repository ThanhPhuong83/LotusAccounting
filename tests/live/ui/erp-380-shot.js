// Kiểm tra bổ sung ô soạn, đếm trên máy cầm tay và màn Điều hành kho, năng suất (309) — sau `python tests/live/t380.py run`, trước clean. Tham số: <company_id>.
// Dữ liệu: t380 để lại 2 việc bổ sung đang mở; script lập thêm một biên bản kiểm kê theo vị trí để đếm trên máy.
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const st = JSON.parse(require('fs').readFileSync(__dirname + '/../state380.json', 'utf8'));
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
  const apiCall = (method, path, body) => p.evaluate(async ([m, u, b]) => {
    const s = JSON.parse(localStorage.getItem('erp.session'));
    const h = { Authorization: 'Bearer ' + s.token, 'X-Company-Id': String(s.companyId) };
    if (b) h['Content-Type'] = 'application/json';
    const r = await fetch('/api' + u, { method: m, headers: h, body: b ? JSON.stringify(b) : undefined });
    return r.json();
  }, [method, path, body ?? null]);
  const k1 = st.k1;

  // ---------------- văn phòng: thẻ Bổ sung ô soạn
  await p.goto(E + '/#/inventory/wms-work'); await p.waitForTimeout(1500);
  await p.locator('[data-testid=wmsw-tab-repl]').click(); await p.waitForTimeout(1500);
  let g = flat(await p.locator('.dg-table').first().innerText());
  say(g.includes('Dưới tối thiểu') || g.includes('Soạn báo thiếu'), 'thẻ Bổ sung ô soạn: có việc đang chờ');
  await p.screenshot({ path: 'erp/erp-wms-repl-tasks.png' });
  await p.locator('[data-testid=wmsw-repl-fixed]').click(); await p.waitForTimeout(1500);
  g = flat(await p.locator('.dg-table').first().innerText());
  say(g.includes('S01') && g.includes('OC'), 'tình trạng ô cố định: S01 / OC');
  await p.screenshot({ path: 'erp/erp-wms-repl-fixed.png' });

  // ---------------- máy cầm tay: bổ sung
  const open = await apiCall('GET', `/wms/replenishments?warehouseId=${k1}&status=open`);
  say(open.length >= 1, 'API: việc bổ sung đang mở ' + open.length);
  const devs = await apiCall('GET', '/wms/devices');
  const tok = await apiCall('POST', `/wms/devices/${devs.find((d) => d.code === 'M1').id}/token`);
  const m = await browser.newPage({ viewport: { width: 400, height: 820 } });
  m.on('pageerror', (e) => errs.push('kho pageerror: ' + e.message));
  m.on('dialog', (d) => d.accept());
  await m.goto(E + '/#/kho?t=' + encodeURIComponent(tok.token)); await m.waitForTimeout(1500);
  await m.fill('[data-testid=kh-login-code]', 'NV01'); await m.fill('[data-testid=kh-login-pin]', '1234'); await m.locator('[data-testid=kh-login-ok]').click(); await m.waitForTimeout(1500);
  say(flat(await m.locator('[data-testid=kh-go-repl]').innerText()).includes('việc'), 'máy: nút Bổ sung ô soạn có số việc');
  await m.screenshot({ path: 'erp/erp-kho-home-309.png' });
  await m.locator('[data-testid=kh-go-repl]').click(); await m.waitForTimeout(1500);
  const fromTxt = (await m.locator('[data-testid=kh-repl-from]').innerText()).trim();
  const t = open.find((x) => x.from_bin_code === fromTxt);
  say(!!t, 'máy: việc bổ sung hiện ô lấy chữ to: ' + fromTxt);
  await m.screenshot({ path: 'erp/erp-kho-repl-task.png' });
  await m.fill('[data-testid=kh-repl-scanfrom]', 'LOC:' + fromTxt); await m.keyboard.press('Enter'); await m.waitForTimeout(400);
  await m.fill('[data-testid=kh-repl-scanitem]', t.item_code); await m.keyboard.press('Enter'); await m.waitForTimeout(1200);
  say(await m.locator('[data-testid=kh-repl-qty]').inputValue() !== '', 'máy: quét đúng hàng → nhập số chuyển');
  if (await m.locator('[data-testid=kh-repl-lot]').count() && !(await m.locator('[data-testid=kh-repl-lot]').inputValue())) await m.fill('[data-testid=kh-repl-lot]', 'LO-UI');
  await m.screenshot({ path: 'erp/erp-kho-repl-qty.png' });
  await m.fill('[data-testid=kh-repl-scanto]', 'LOC:' + t.to_bin_code); await m.keyboard.press('Enter'); await m.waitForTimeout(2500);
  const after = await apiCall('GET', `/wms/replenishments?warehouseId=${k1}&status=done`);
  say(after.some((x) => x.id === t.id && x.move_no), 'máy: chuyển xong → việc Đã chuyển, có phiếu điều chuyển vị trí');
  await m.screenshot({ path: 'erp/erp-kho-repl-next.png' });
  await m.locator('[data-testid=kh-back]').first().click(); await m.waitForTimeout(800);

  // ---------------- biên bản kiểm kê theo vị trí → đếm trên máy
  const today = new Date(Date.now() + 7 * 3600e3).toISOString().slice(0, 10);
  const kk = await apiCall('POST', '/stocktakes', { date: today, warehouse_id: k1, description: 'Kiểm kê thử giao diện', members: 'Thủ kho', group_id: null, by_bin: true });
  const lst = await apiCall('GET', `/wms/counts?warehouseId=${k1}`);
  const row = lst.find((x) => x.id === kk.id);
  say(!!row, 'API: biên bản ' + (row ? row.stocktake_no : '?') + ' hiện ở danh sách đếm');
  await m.locator('[data-testid=kh-back]').first().click().catch(() => {}); await m.waitForTimeout(500);
  await m.locator('[data-testid=kh-go-count]').click(); await m.waitForTimeout(1500);
  await m.screenshot({ path: 'erp/erp-kho-counts.png' });
  await m.locator(`[data-testid=kh-count-${row.stocktake_no}]`).click(); await m.waitForTimeout(1500);
  say(await m.locator('[data-testid=kh-count-bin-A02]').count() === 1, 'máy: danh sách ô theo thứ tự đi có A02');
  await m.screenshot({ path: 'erp/erp-kho-count-bins.png' });
  await m.locator('[data-testid=kh-count-bin-A02]').click(); await m.waitForTimeout(1200);
  await m.fill('[data-testid=kh-count-scan]', 'OC'); await m.keyboard.press('Enter'); await m.waitForTimeout(1200);
  say(await m.locator('[data-testid=kh-count-draft]').count() === 1, 'máy: quét hàng → nhập số đếm (không hiện số sổ sách)');
  await m.fill('[data-testid=kh-count-qty]', '7');
  await m.screenshot({ path: 'erp/erp-kho-count-draft.png' });
  await m.locator('[data-testid=kh-count-ok]').click(); await m.waitForTimeout(1500);
  say(flat(await m.locator('[data-testid=kh-count-scans]').innerText()).includes('OC 7'), 'máy: lần quét OC 7 ở A02');
  await m.locator('[data-testid=kh-count-done]').click(); await m.waitForTimeout(1500);
  say(await m.locator('[data-testid=kh-count-bin-A02].kh-done').count() === 1, 'máy: Xong ô → A02 đánh dấu đã đếm');
  await m.screenshot({ path: 'erp/erp-kho-count-done.png' });

  // ---------------- văn phòng: thẻ Đếm trên máy
  await p.locator('[data-testid=wmsw-tab-counts]').click(); await p.waitForTimeout(1500);
  await p.locator('.dg-table tbody tr', { hasText: row.stocktake_no }).first().click();
  await p.screenshot({ path: 'erp/erp-wms-counts.png' });
  await p.locator('[data-testid=wmsw-count-detail]').click(); await p.waitForTimeout(1500);
  const dlg = flat(await p.locator('.dlg').last().innerText());
  say(dlg.includes('A02') && dlg.includes('NV01') || dlg.includes('Lê Thủ Kho'), 'chi tiết: vị trí A02 đã đếm, lần quét của NV01');
  say(await p.locator('[data-testid=wmsw-recount-A02]').count() === 1, 'chi tiết: nút Đếm lại ô A02');
  await p.screenshot({ path: 'erp/erp-wms-count-detail.png' });
  await p.locator('.dlg').last().locator('button', { hasText: 'Đóng' }).last().click();

  // ---------------- điều hành kho, năng suất
  await p.goto(E + '/#/inventory/wms-board'); await p.waitForTimeout(2500);
  say(await p.locator('[data-testid=wmsb-kpis]').count() === 1, 'bảng điều hành: ô số liệu');
  const kc = flat(await p.locator('[data-testid=wmsb-kpi-counts]').innerText());
  say(/1/.test(kc), 'bảng điều hành: biên bản đang đếm = 1 (' + kc + ')');
  await p.screenshot({ path: 'erp/erp-wms-board.png', fullPage: true });
  await p.locator('[data-testid=wmsb-tab-prod]').click(); await p.waitForTimeout(1500);
  g = flat(await p.locator('.dg-table').first().innerText());
  say(g.includes('Lê Thủ Kho') || g.includes('NV01'), 'năng suất: dòng của NV01');
  await p.screenshot({ path: 'erp/erp-wms-prod.png' });

  await apiCall('DELETE', `/stocktakes/${kk.id}`).catch(() => {});
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
