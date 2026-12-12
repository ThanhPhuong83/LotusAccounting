// Kiểm tra truy xuất lô + thu hồi (sau `python tests/live/t206.py run`, trước clean): Tuỳ chọn đơn vị (mẫu số lô); mặt hàng (theo dõi lô);
// Truy xuất lô: truy xuôi (lô liên quan, khách hàng, các lần xuất, mối nối), truy ngược (nhà cung cấp, NVL không theo dõi lô); Thu hồi sản phẩm: danh sách,
// hồ sơ (tiến độ, khách hàng, lô trong phạm vi), cập nhật khách, đóng hồ sơ (form); lệnh sản xuất (lô theo lần hoàn thành); lắp ráp (lô hàng lắp ráp).
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-206';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const ctx = await browser.newContext({ viewport: { width: 1600, height: 1000 } });
  const p = await ctx.newPage();
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  const flat = (s) => s.replace(/\s+/g, ' ');
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);
  const rows = p.locator('.dg-table tbody tr');
  const token = await p.evaluate(() => JSON.parse(localStorage.getItem('erp.session')).token);
  const api = async (path) => (await p.request.get('http://localhost:5190/api' + path, { headers: { Authorization: 'Bearer ' + token, 'X-Company-Id': String(cid) } })).json();
  const items = await api('/items');
  const itemId = (code) => items.find((i) => i.code === code).id;

  // 1) Tuỳ chọn đơn vị: mẫu số lô.
  await p.goto(E + '/#/sys/settings'); await p.waitForTimeout(1500);
  const pre = p.locator('[data-testid="lot-prefix"]');
  await pre.scrollIntoViewIfNeeded();
  const sample = flat(await p.locator('[data-testid="lot-sample"]').innerText());
  say(await pre.inputValue() === 'LO' && /Mẫu: LO\d{4}001/.test(sample), `mẫu số lô LO + yyMM + 3 số (${sample.slice(0, 40)})`);
  await p.screenshot({ path: `erp/${name}-settings.png` });

  // 2) Mặt hàng: trường theo dõi lô.
  await p.goto(E + '/#/inventory/items'); await p.waitForTimeout(1800);
  await rows.filter({ hasText: 'Bot mi' }).first().dblclick(); await p.waitForTimeout(1200);
  let d = p.locator('.dlg').last();
  say(await d.getByText('Theo dõi lô (truy xuất, thu hồi)').count() >= 1, 'mặt hàng: có trường Theo dõi lô');
  await p.screenshot({ path: `erp/${name}-item.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);

  // 3) Truy xuôi lô NVL.
  await p.evaluate((x) => sessionStorage.setItem('erp.drill.inventory/lot-trace', JSON.stringify(x)), { itemId: itemId('M'), lot: 'LO2602001', direction: 'forward' });
  await p.goto(E + '/#/inventory/lot-trace'); await p.waitForTimeout(2000);
  const sum = flat(await p.locator('[data-testid="trace-summary"]').innerText());
  say(sum.includes('LO2602001') && sum.includes('3 lô liên quan') && sum.includes('2 lô thành phẩm'), `truy xuôi: tóm tắt (${sum})`);
  let txt = (await rows.allInnerTexts()).map(flat);
  say(txt.length === 3 && txt.some((t) => t.includes('TP-B') && t.includes('Thành phẩm dùng lô')), `lô liên quan: 3 dòng (${txt.join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-trace-forward.png` });
  await p.locator('[data-testid="trace-tabs"] button', { hasText: 'Khách hàng' }).click(); await p.waitForTimeout(500);
  txt = (await rows.allInnerTexts()).map(flat);
  say(txt.length >= 4 && txt.some((t) => t.includes('KH02')), `khách hàng đã nhận hàng (${txt.length})`);
  await p.screenshot({ path: `erp/${name}-trace-customers.png` });
  await p.locator('[data-testid="trace-tabs"] button', { hasText: 'Các lần xuất' }).click(); await p.waitForTimeout(500);
  txt = (await rows.allInnerTexts()).map(flat);
  say(txt.some((t) => t.includes('Xuất cho lệnh sản xuất')) && txt.some((t) => t.includes('Trả lại nhà cung cấp')), `các lần xuất (${txt.length})`);
  await p.locator('[data-testid="trace-tabs"] button', { hasText: 'Mối nối' }).click(); await p.waitForTimeout(500);
  txt = (await rows.allInnerTexts()).map(flat);
  say(txt.some((t) => t.includes('Lệnh sản xuất')), `mối nối qua lệnh sản xuất (${txt.join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-trace-links.png` });
  say(await p.locator('[data-testid="trace-recall"]').count() === 1, 'truy xuôi: có nút Lập hồ sơ thu hồi');

  // 4) Truy ngược lô thành phẩm.
  await p.evaluate((x) => sessionStorage.setItem('erp.drill.inventory/lot-trace', JSON.stringify(x)), { itemId: itemId('TP'), lot: 'LO2603001', direction: 'backward' });
  await p.goto(E + '/#/'); await p.waitForTimeout(500);
  await p.goto(E + '/#/inventory/lot-trace'); await p.waitForTimeout(2000);
  txt = (await rows.allInnerTexts()).map(flat);
  say(txt.length === 1 && txt[0].includes('NCC01') && txt[0].includes('LO2602001'), `truy ngược: nhà cung cấp NCC01 lô LO2602001 (${txt.join(' | ')})`);
  const ul = flat(await p.locator('[data-testid="trace-unlinked"]').innerText());
  say(ul.includes('Bao bi thuong'), 'truy ngược: NVL không theo dõi lô');
  await p.screenshot({ path: `erp/${name}-trace-backward.png` });

  // 5) Thu hồi sản phẩm.
  await p.goto(E + '/#/inventory/recalls'); await p.waitForTimeout(1800);
  txt = (await rows.allInnerTexts()).map(flat);
  say(txt.length === 1 && txt[0].includes('TH2605-0001') && txt[0].includes('Đang mở'), `hồ sơ đang mở: TH2605-0001 (${txt.join(' | ')})`);
  await p.locator('[data-testid="recall-status"] button', { hasText: 'Tất cả' }).click(); await p.waitForTimeout(1200);
  txt = (await rows.allInnerTexts()).map(flat);
  say(txt.length === 2 && txt.some((t) => t.includes('TH2604-0001') && t.includes('Đã đóng')), `tất cả: 2 hồ sơ (${txt.length})`);
  await p.screenshot({ path: `erp/${name}-recalls.png` });
  await rows.filter({ hasText: 'TH2604-0001' }).first().dblclick(); await p.waitForTimeout(1500);
  d = p.locator('.dlg').last();
  const prog = flat(await d.locator('[data-testid="recall-progress"]').innerText());
  say(prog.includes('4/4'), `hồ sơ đã đóng: tiến độ 4/4 (${prog})`);
  const ct = (await d.locator('.dg-table tbody tr').allInnerTexts()).map(flat);
  say(ct.length === 4 && ct.some((t) => t.includes('Không thu hồi được')) && ct.some((t) => t.includes('Đã thu hồi')), `khách hàng: 4 dòng (${ct.length})`);
  await p.screenshot({ path: `erp/${name}-recall-closed.png` });
  await d.locator('.seg button', { hasText: 'Lô trong hồ sơ' }).click(); await p.waitForTimeout(400);
  const lt = (await d.locator('.dg-table tbody tr').allInnerTexts()).map(flat);
  say(lt.length === 3, `lô trong hồ sơ: 3 (${lt.join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-recall-lots.png` });
  await d.locator('.dlg-foot button', { hasText: /^Đóng$/ }).click(); await p.waitForTimeout(400);
  await rows.filter({ hasText: 'TH2605-0001' }).first().dblclick(); await p.waitForTimeout(1500);
  d = p.locator('.dlg').last();
  say(await d.locator('[data-testid="recall-refresh"]').count() === 1 && await d.locator('[data-testid="recall-close"]').count() === 1, 'hồ sơ mở: nút cập nhật theo truy xuất, đóng hồ sơ');
  await d.locator('.dg-table tbody tr').first().dblclick(); await p.waitForTimeout(800);
  let f = p.locator('.dlg').last();
  say(await f.locator('[data-testid="customer-status"] option').count() === 4, 'cập nhật khách: 4 tình trạng');
  await p.screenshot({ path: `erp/${name}-recall-customer.png` });
  await f.locator('.dlg-foot button', { hasText: 'Huỷ' }).click(); await p.waitForTimeout(300);
  await d.locator('[data-testid="recall-close"]').click(); await p.waitForTimeout(600);
  f = p.locator('.dlg').last();
  say(await f.locator('[data-testid="close-release"]').count() === 1, 'đóng hồ sơ: lô còn tồn → lựa chọn giải phóng');
  await p.screenshot({ path: `erp/${name}-recall-close.png` });
  await f.locator('.dlg-foot button', { hasText: 'Huỷ' }).click(); await p.waitForTimeout(300);
  await d.locator('.dlg-foot button', { hasText: /^Đóng$/ }).click(); await p.waitForTimeout(300);

  // 6) Lệnh sản xuất: lô theo lần báo hoàn thành.
  await p.goto(E + '/#/inventory/production-orders'); await p.waitForTimeout(1800);
  await rows.first().click(); await p.waitForTimeout(1000);
  await p.locator('button.tab', { hasText: 'Báo hoàn thành' }).click(); await p.waitForTimeout(600);
  txt = (await p.locator('.dg-table tbody tr').allInnerTexts()).map(flat);
  say(txt.some((t) => t.includes('LO2603001')) && txt.some((t) => t.includes('TP-B')), `lần hoàn thành có số lô (${txt.filter((t) => t.includes('Banh')).join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-production.png` });

  // 7) Lắp ráp: lô hàng lắp ráp.
  await p.goto(E + '/#/inventory/assembly'); await p.waitForTimeout(1800);
  await rows.first().click(); await p.waitForTimeout(1000);
  const al = await p.locator('[data-testid="assembly-lot"]').innerText().catch(() => '');
  say(al.includes('BO-1'), `lắp ráp: lô nhập BO-1 (${al})`);
  await p.screenshot({ path: `erp/${name}-assembly.png` });

  const bad = errs.filter((e) => !e.includes('favicon'));
  if (bad.length) { console.log('ERRORS:\n' + bad.join('\n')); ok = false; }
  console.log(ok ? 'UI OK' : 'UI CÓ LỖI');
  await browser.close();
})();
