// Kiểm tra hoạch định nhu cầu vật tư (MRP) trên web (sau `python tests/live/t190.py ui`, trước clean): lần chạy mới nhất còn lệnh dự kiến MAT (sản xuất) + OC (mua),
// lần chạy đầu có lệnh đã lập; chọn lệnh dự kiến → lập đơn mua / lệnh sản xuất; chạy lại trên màn → hết lệnh dự kiến; diễn biến tồn; danh mục dự báo;
// thông số hoạch định trên mặt hàng. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-190';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1600, height: 1000 } });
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
  const rows = async () => (await p.locator('.split-top table.plain-table tbody tr').allInnerTexts()).map((t) => t.replace(/\s+/g, ' '));
  const confirm = async (text) => { await p.locator('.dlg button', { hasText: text }).last().click(); await p.waitForTimeout(1800); };

  // 1) Lần chạy mới nhất: còn MAT (sản xuất, có lệnh trễ) và OC (mua).
  await p.goto(E + '/#/costing/mrp'); await p.waitForTimeout(2000);
  let r = await rows();
  say(r.length === 6 && r.filter((t) => t.includes('MAT')).length === 3 && r.filter((t) => t.includes('OC')).length === 3, `chưa lập: ${r.length} lệnh dự kiến`);
  say(r.some((t) => t.includes('MAT') && t.includes('(trễ)')), 'MAT: lệnh trễ');
  say(await p.locator('.split-top table.plain-table tbody tr', { hasText: ' OC ' }).first().locator('input').evaluateAll((xs) => xs.some((x) => x.value.includes('NCC chan ban'))),
    'OC: NCC thường mua');
  await p.screenshot({ path: `erp/${name}-open.png` });

  // 2) Lần chạy đầu: lệnh đã lập (lệnh sản xuất, đề nghị mua).
  const sel = p.locator('.toolbar select[aria-label="Lần chạy"]');
  const opts = await sel.locator('option').evaluateAll((xs) => xs.map((x) => x.value));
  await sel.selectOption(opts[opts.length - 1]); await p.waitForTimeout(1500);
  await p.locator('.seg button', { hasText: 'Tất cả' }).click(); await p.waitForTimeout(400);
  r = await rows();
  say(r.some((t) => t.includes('BAN') && t.includes('LSX2701')) && r.some((t) => t.includes('VAN') && t.includes('(đề nghị)')), 'lần chạy đầu: hiện chứng từ đã lập');
  await p.screenshot({ path: `erp/${name}-first-run.png` });

  // 3) Lần chạy mới nhất: lập đơn mua cho OC, lệnh sản xuất cho MAT.
  await sel.selectOption(opts[0]); await p.waitForTimeout(1500);
  await p.locator('.seg button', { hasText: 'Chưa lập' }).click(); await p.waitForTimeout(400);
  for (const t of ['OC', 'MAT']) {
    const boxes = p.locator('.split-top table.plain-table tbody tr', { hasText: ` ${t} ` }).locator('input[type=checkbox]');
    for (let k = 0; k < await boxes.count(); k++) await boxes.nth(k).check();
  }
  await p.locator('.toolbar button', { hasText: 'Lập đơn mua' }).click(); await p.waitForTimeout(500);
  await p.screenshot({ path: `erp/${name}-confirm.png` });
  await confirm('Lập');
  await p.locator('.toolbar button', { hasText: 'Lập lệnh sản xuất' }).click(); await p.waitForTimeout(500);
  await confirm('Lập');
  r = await rows();
  say(r.length === 1 && r[0].includes('Không còn lệnh dự kiến'), `đã lập hết (${r[0]})`);
  await p.locator('.seg button', { hasText: 'Tất cả' }).click(); await p.waitForTimeout(400);
  r = await rows();
  say(r.filter((t) => /ĐMH|PO|DMH/.test(t) || /\d{4}-\d{3}/.test(t)).length >= 6, `cột "Đã lập" có số chứng từ (${r.map((t) => t.split(' ').slice(-1)[0]).join(', ')})`);
  await p.screenshot({ path: `erp/${name}-converted.png` });

  // 4) Chạy lại trên màn: chỉ còn CHAN (t190 đã xoá đơn mua CHAN lập từ MRP trước khi dừng).
  const d = p.locator('.toolbar .date-input input.inp');
  await d.nth(0).fill('14/12/2026'); await d.nth(0).press('Enter');
  await d.nth(1).fill('28/02/2027'); await d.nth(1).press('Enter');
  await p.locator('.toolbar button', { hasText: 'Chạy MRP' }).click(); await p.waitForTimeout(2500);
  r = await rows();
  say(r.length === 2 && r.every((t) => t.includes('CHAN')), `chạy lại: chỉ CHAN thiếu lại (${r.length} dòng)`);
  await p.locator('.panel-tabs .tab', { hasText: 'Tổng hợp theo mặt hàng' }).click(); await p.waitForTimeout(400);
  const items = (await p.locator('.split-bottom .dg-table tbody tr').allInnerTexts()).map((t) => t.replace(/\s+/g, ' '));
  say(items.length === 5 && items[0].includes('BAN'), `tổng hợp: ${items.length} mặt hàng`);
  await p.screenshot({ path: `erp/${name}-rerun.png` });
  await p.locator('.split-bottom .dg-table tbody tr', { hasText: 'VAN' }).first().dblclick(); await p.waitForTimeout(500);
  const tl = (await p.locator('.split-bottom .dg-table tbody tr').allInnerTexts()).map((t) => t.replace(/\s+/g, ' '));
  say(tl.some((t) => t.includes('Đề nghị mua')) && tl.some((t) => t.includes('Lệnh sản xuất')), `diễn biến VAN: ${tl.length} dòng`);
  await p.screenshot({ path: `erp/${name}-timeline.png` });

  // 5) Danh mục dự báo + thông số hoạch định của mặt hàng.
  await p.goto(E + '/#/costing/mrp-forecasts'); await p.waitForTimeout(1500);
  await p.locator('.toolbar button', { hasText: 'Thêm' }).first().click(); await p.waitForTimeout(800);
  say((await p.locator('.dlg').innerText()).includes('Ngày cần'), 'form dự báo');
  await p.screenshot({ path: `erp/${name}-forecast.png` });
  await p.keyboard.press('Escape');
  await p.goto(E + '/#/inventory/items'); await p.waitForTimeout(1500);
  await p.locator('.dg-table tbody tr', { hasText: 'VAN' }).first().dblclick(); await p.waitForTimeout(1000);
  const dlg = await p.locator('.dlg').innerText();
  say(dlg.includes('Thời gian mua / sản xuất') && dlg.includes('Bội số đặt') && dlg.includes('Cách cung ứng'), 'mặt hàng: thông số hoạch định');
  await p.locator('.dlg').screenshot({ path: `erp/${name}-item.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
