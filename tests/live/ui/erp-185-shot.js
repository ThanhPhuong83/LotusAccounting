// Kiểm tra doanh thu chưa thực hiện trên web (sau `python tests/live/t185.py ui`, trước clean): danh sách khoản + lịch phân bổ (số đã phân bổ trước khi dùng
// phần mềm, tháng 01 trên sổ), form khoản mới, hộp lập từ chứng từ ghi Có 3387, bước "Phân bổ doanh thu chưa thực hiện" ở Thực hiện cuối kỳ tháng 01 và 02.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-185';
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

  // 1) Danh sách: DT01 đã phân bổ 3.333.333, còn 6.666.667; DT02 lịch 12 tháng, 2 tháng đầu trước phần mềm.
  await p.goto(E + '/#/gl/deferred-revenues'); await p.waitForTimeout(1500);
  const rows = p.locator('.split-top .dg-table tbody tr');
  const txt = await rows.allInnerTexts();
  const r1 = txt.find((t) => t.includes('DT01')) ?? '';
  say(txt.length === 2 && r1.includes('3.333.333') && r1.includes('6.666.667') && r1.includes('Đang phân bổ') && r1.includes('01/2026'),
    `danh sách (${r1.replace(/\s+/g, ' ').slice(0, 200)})`);
  await rows.filter({ hasText: 'DT02' }).first().click(); await p.waitForTimeout(800);
  const sched = await p.locator('.split-bottom .dg-table tbody tr').allInnerTexts();
  say(sched.length === 12 && sched[0].includes('11/2025') && sched[0].includes('100.000') && /DT\d+/.test(sched[2]),
    `lịch DT02: ${sched.length} tháng (${sched.slice(0, 3).map((t) => t.replace(/\s+/g, ' ')).join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-list.png` });

  // 2) Form mới: TK 3387 / 5113 mặc định, gợi ý số / tháng.
  await p.locator('.toolbar button', { hasText: 'Mới' }).click(); await p.waitForTimeout(800);
  const amt = p.locator('[data-testid=deferred-form] .fld', { hasText: 'Số tiền' }).locator('input').first();
  await amt.fill('24000000'); await amt.press('Tab'); await p.waitForTimeout(300);
  const foot = await p.locator('.dlg').last().innerText();
  const vals = await p.locator('.dlg').last().locator('input').evaluateAll((xs) => xs.map((x) => x.value).join(' '));
  say(foot.includes('2.000.000 / tháng') && vals.includes('3387') && vals.includes('5113') && /01\/\d{2}\/\d{4}/.test(vals),
    `form mới: TK mặc định, tháng bắt đầu, ≈ 2.000.000 / tháng (${vals.replace(/\s+/g, ' ').slice(0, 120)})`);
  await p.screenshot({ path: `erp/${name}-form.png` });
  await p.locator('.dlg button', { hasText: 'Đóng' }).last().click(); await p.waitForTimeout(300);
  await p.locator('.toolbar button', { hasText: 'Lấy từ chứng từ ghi Có 3387' }).click(); await p.waitForTimeout(800);
  say((await p.locator('.dlg').last().innerText()).includes('Không còn chứng từ ghi Có 3387'), 'chứng từ 3387 đã lập khoản → hộp lập từ chứng từ trống');
  await p.locator('.dlg button', { hasText: 'Đóng' }).last().click(); await p.waitForTimeout(300);

  // 3) Thực hiện cuối kỳ: tháng 01 đã phân bổ 3.433.333; tháng 02 chưa chạy, dự kiến 3.433.334.
  await p.goto(E + '/#/gl/period-end'); await p.waitForTimeout(1200);
  const sels = p.locator('.toolbar select.tb-select');
  await sels.nth(1).selectOption('2026'); await p.waitForTimeout(300);
  await sels.nth(0).selectOption('1'); await p.waitForTimeout(1500);
  const step = p.locator('.pe-step', { hasText: 'Phân bổ doanh thu chưa thực hiện' });
  const s1 = await step.innerText().catch(() => '');
  say(s1.includes('3.433.333') && /DT\d+/.test(s1), `tháng 01: ${s1.replace(/\s+/g, ' ').slice(0, 200)}`);
  await p.screenshot({ path: `erp/${name}-period-01.png` });
  await sels.nth(0).selectOption('2'); await p.waitForTimeout(1500);
  const s2 = await step.innerText().catch(() => '');
  say(s2.includes('3.433.334'), `tháng 02 chưa chạy: ${s2.replace(/\s+/g, ' ').slice(0, 200)}`);
  await p.screenshot({ path: `erp/${name}-period-02.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
