// Kiểm tra đơn hàng là đối tượng tập hợp chi phí, lập lệnh sản xuất từ đơn, báo cáo giá thành theo đơn, gợi ý phương pháp tính giá thành
// (sau `python tests/live/t176.py ui`, trước clean). Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-176';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  // Xem trước tính giá thành khi chưa nhập SL thành phẩm trả 400 — bỏ qua.
  p.on('response', (r) => { if (r.status() >= 400 && !r.url().includes('/costing/preview')) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);

  // 1) Đơn đặt hàng: tạo vụ việc từ đơn.
  await p.goto(E + '/#/sales/orders'); await p.waitForTimeout(1500);
  await p.locator('.dg-table tbody tr', { hasText: 'Khach A' }).first().click(); await p.waitForTimeout(500);
  await p.locator('.toolbar button', { hasText: 'Đối tượng THCP' }).click(); await p.waitForTimeout(600);
  let d = await p.locator('.dlg').innerText();
  say(d.includes('chưa là đối tượng tập hợp chi phí') && d.includes('Tạo vụ việc từ đơn'), 'hộp đối tượng THCP: đơn chưa gắn');
  await p.locator('.dlg button', { hasText: 'Tạo vụ việc từ đơn' }).click(); await p.waitForTimeout(1200);
  d = await p.locator('.dlg').innerText();
  say(/Vụ việc\s+SO\d+/.test(d) && d.includes('Chi phí sản xuất đã tập hợp') && d.includes('5.000.000') && d.includes('Lãi gộp'), 'đã tạo vụ việc: tóm tắt chi phí, giá trị đơn');
  await p.screenshot({ path: `erp/${name}-job.png` });
  await p.locator('.dlg button', { hasText: 'Đóng' }).last().click(); await p.waitForTimeout(500);
  const grid = await p.locator('.dg-table').first().innerText();
  say(grid.includes('Đối tượng THCP') && /SO26\d+\s[\s\S]*SO26\d+/.test(grid), 'danh sách đơn: cột đối tượng THCP');

  // 2) Lập lệnh sản xuất từ đơn: vụ việc, thành phẩm điền sẵn.
  await p.locator('.toolbar button', { hasText: 'Lập lệnh sản xuất' }).click(); await p.waitForTimeout(1800);
  say(p.url().includes('costing/production-orders'), 'chuyển sang lệnh sản xuất');
  const desc = await p.locator('.dlg input[maxlength="500"]').inputValue();
  const vals = await p.locator('.dlg input').evaluateAll((xs) => xs.map((x) => x.value).join(' | '));
  say(desc.startsWith('Sản xuất theo đơn SO') && vals.includes('Đơn hàng SO') && vals.includes('Tu go') && vals.includes('10'), `lệnh điền sẵn từ đơn (${vals.slice(0, 220)})`);
  await p.screenshot({ path: `erp/${name}-production.png` });
  await p.locator('.dlg button', { hasText: 'Huỷ' }).click(); await p.waitForTimeout(400);

  // 3) Báo cáo giá thành, lãi gộp theo đơn hàng.
  await p.goto(E + '/#/costing/order-costing'); await p.waitForTimeout(1500);
  const rep = await p.locator('.dg-table').first().innerText();
  say(rep.includes('Khach A') && rep.includes('5.000.000') && rep.includes('Chi phí đã tập hợp'), 'báo cáo theo đơn hàng');
  await p.screenshot({ path: `erp/${name}-report.png` });

  // 4) Tính giá thành tháng 1/2026: gợi ý phương pháp, áp dụng.
  await p.evaluate(() => sessionStorage.setItem('erp.drill.costing/run', JSON.stringify({ year: 2026, month: 1 })));
  await p.goto(E + '/#/costing/run'); await p.waitForTimeout(2000);
  const sg = p.locator('[data-testid=costing-suggest]');
  let t = await sg.innerText();
  say(t.includes('Gợi ý: Giản đơn') && t.includes('dở dang theo NVL trực tiếp'), `dải gợi ý (${t.replace(/\s+/g, ' ').slice(0, 160)})`);
  await sg.locator('button', { hasText: 'Vì sao?' }).click(); await p.waitForTimeout(300);
  t = await sg.innerText();
  say(t.includes('không ghi theo vụ việc') && t.includes('NVL trực tiếp chiếm 71%'), 'lý do gợi ý');
  await sg.locator('button', { hasText: 'Áp dụng gợi ý' }).click(); await p.waitForTimeout(800);
  const wip = await p.locator('.toolbar label', { hasText: 'Dở dang cuối kỳ' }).locator('select').inputValue();
  t = await sg.innerText();
  say(wip === 'material' && t.includes('(đang dùng)') && !t.includes('Áp dụng gợi ý'), 'áp dụng gợi ý: dở dang theo NVL');
  await p.screenshot({ path: `erp/${name}-suggest.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
