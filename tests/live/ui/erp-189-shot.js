// Kiểm tra dịch vụ sau bán trên web (sau `python tests/live/t189.py ui`, trước clean): hợp đồng dịch vụ + các kỳ bảo trì, lịch bảo trì → lập phiếu bảo trì cho kỳ
// quá hạn, phiếu dịch vụ (loại, diện chi trả, KTV, hạn xử lý, linh kiện / doanh thu), xuất linh kiện theo phiếu. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-189';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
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
  const setRange = async (a, b) => {
    const d = p.locator('.toolbar .date-input input.inp');
    await d.nth(0).fill(a); await d.nth(0).press('Enter');
    await d.nth(1).fill(b); await d.nth(1).press('Enter'); await p.waitForTimeout(1500);
  };

  // 1) Hợp đồng dịch vụ: các kỳ bảo trì.
  await p.goto(E + '/#/sales/service-contracts'); await p.waitForTimeout(1500);
  const c = (await p.locator('.split-top .dg-table tbody tr').first().innerText()).replace(/\s+/g, ' ');
  say(c.includes('HDDV01') && c.includes('3 tháng') && c.includes('Đang hiệu lực'), `hợp đồng: ${c.slice(0, 160)}`);
  const visits = (await p.locator('.split-bottom .dg-table tbody tr').allInnerTexts()).map((t) => t.replace(/\s+/g, ' '));
  say(visits.length === 3 && visits[0].includes('Đã làm') && visits[1].includes('Quá hạn') && visits[2].includes('Kế hoạch'), `kỳ bảo trì: ${visits.join(' | ')}`);
  say((await p.locator('.split-bottom .panel-title').innerText()).includes('S1 (MAY)'), 'thiết bị theo hợp đồng');
  await p.screenshot({ path: `erp/${name}-contract.png` });

  // 2) Lịch bảo trì: kỳ 01/10/2026 quá hạn → lập phiếu bảo trì.
  await p.goto(E + '/#/sales/maintenance-schedule'); await p.waitForTimeout(1000);
  await setRange('01/01/2026', '31/12/2027');
  const sch = await p.locator('.dg-table tbody tr').allInnerTexts();
  say(sch.length === 3, `lịch bảo trì: ${sch.length} kỳ`);
  await p.screenshot({ path: `erp/${name}-schedule.png` });
  await p.locator('.dg-table tbody tr', { hasText: '01/10/2026' }).first().dblclick(); await p.waitForTimeout(1800);
  const vals = await p.locator('[data-testid=claim-form] input, [data-testid=claim-form] select').evaluateAll((xs) => xs.map((x) => x.value).join(' | '));
  say(p.url().includes('sales/warranty') && vals.includes('maintenance') && vals.includes('01/10/2026') && vals.includes('HDDV01'), `phiếu bảo trì điền sẵn (${vals.slice(0, 200)})`);
  await p.screenshot({ path: `erp/${name}-visit-ticket.png` });
  await p.locator('.dlg button', { hasText: 'Lưu' }).last().click(); await p.waitForTimeout(1500);
  say((await p.locator('.dlg').count()) === 0, 'lưu phiếu bảo trì');

  // 3) Danh sách phiếu dịch vụ: diện chi trả, linh kiện, doanh thu.
  await setRange('01/01/2026', '31/12/2027');
  const rows = (await p.locator('.dg-table tbody tr').allInnerTexts()).map((t) => t.replace(/\s+/g, ' '));
  say(rows.length === 6 && rows.some((t) => t.includes('Theo hợp đồng')) && rows.some((t) => t.includes('Tính phí')) && rows.some((t) => t.includes('200.000'))
    && rows.some((t) => t.includes('250.000')), `phiếu dịch vụ: ${rows.length}`);
  await p.screenshot({ path: `erp/${name}-tickets.png` });
  // 4) Xuất linh kiện theo phiếu bảo hành.
  await p.locator('.dg-table tbody tr', { hasText: 'Bảo hành' }).filter({ hasText: 'S1' }).first().click(); await p.waitForTimeout(300);
  await p.locator('.toolbar button', { hasText: 'Xuất linh kiện' }).click(); await p.waitForTimeout(1800);
  const dlg = await p.locator('.dlg').first().innerText().catch(() => '');
  const hv = await p.locator('.dlg').first().locator('input').evaluateAll((xs) => xs.map((x) => x.value).join(' | '));
  say(p.url().includes('inventory/issues') && /theo phiếu dịch vụ BH/.test(dlg) && hv.includes('6415'), `phiếu xuất linh kiện (${dlg.split('\n')[0]})`);
  await p.screenshot({ path: `erp/${name}-issue.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
