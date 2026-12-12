// Kiểm tra phí hợp đồng dịch vụ phân bổ qua 3387 (sau `python tests/live/t197.py run`, trước clean): danh sách hợp đồng có TK phân bổ / chứng từ thu phí
// ("Chưa gắn" ở HD02); form sửa HD01 có ô phân bổ, TK doanh thu, chứng từ thu phí và dòng "Phân bổ … trong 12 tháng"; danh mục doanh thu chưa thực hiện
// có cột Hợp đồng dịch vụ, khoản DV-HD01 không sửa / xoá được.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-197';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const ctx = await browser.newContext({ viewport: { width: 1600, height: 1000 } });
  const p = await ctx.newPage();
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

  // 1) Hợp đồng dịch vụ.
  await p.goto(E + '/#/sales/service-contracts'); await p.waitForTimeout(1800);
  const rows = await p.locator('.split-top .dg-table tbody tr').allInnerTexts();
  const hd01 = rows.find((r) => r.includes('HD01')) ?? '';
  const hd02 = rows.find((r) => r.includes('HD02')) ?? '';
  say(hd01.includes('5113') && /HD\d+/.test(hd01.replace('HD01', '')), `HD01: phân bổ vào 5113, có chứng từ thu phí (${hd01.replace(/\s+/g, ' ').slice(0, 160)})`);
  say(hd02.includes('Chưa gắn'), 'HD02: chứng từ thu phí "Chưa gắn"');
  await p.screenshot({ path: `erp/${name}-list.png` });
  await p.locator('.split-top .dg-table tbody tr', { hasText: 'HD01' }).first().dblclick(); await p.waitForTimeout(1200);
  const plan = (await p.locator('[data-testid=fee-plan]').innerText()).replace(/\s+/g, ' ');
  say(plan.includes('trong 12 tháng') && plan.includes('1.000.000') && plan.includes('Có 5113'), `form: ${plan}`);
  const vals = (await p.locator('[data-testid=contract-form] input').evaluateAll((els) => els.map((e) => e.value))).join(' | ');
  say(/HD\d{8} · 05\/01\/2026 · 12\.000\.000/.test(vals), `form có chứng từ thu phí đã chọn (${vals.slice(0, 200)})`);
  await p.screenshot({ path: `erp/${name}-form.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(500);

  // 2) Danh mục doanh thu chưa thực hiện.
  await p.goto(E + '/#/gl/deferred-revenues'); await p.waitForTimeout(1800);
  const dr = p.locator('.split-top .dg-table tbody tr', { hasText: 'DV-HD01' }).first();
  say((await dr.innerText()).includes('HD01'), 'khoản DV-HD01 ghi hợp đồng dịch vụ HD01');
  await dr.click(); await p.waitForTimeout(800);
  say(await p.locator('.toolbar button', { hasText: 'Sửa' }).isDisabled() && await p.locator('.toolbar button', { hasText: 'Xoá' }).isDisabled(),
    'khoản theo hợp đồng: nút Sửa / Xoá khoá');
  await p.screenshot({ path: `erp/${name}-deferred.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
