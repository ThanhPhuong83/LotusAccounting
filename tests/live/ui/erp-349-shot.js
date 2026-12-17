// Công suất bình thường theo phân xưởng và từng tháng (286): thẻ ở màn Tính giá thành, hộp công suất (phân xưởng: vụ việc + trung tâm), hộp từng tháng có gợi ý theo lịch.
// Chạy trong lúc `python tests/live/t339.py run ui` còn đợi Enter (đơn vị T339, tháng này chưa tính giá thành). Tham số: "<company_id>" <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    const shot = (n) => dir && p.screenshot({ path: `${dir}/349-${n}.png`, fullPage: true });
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    const text = async (t) => flat(await id(t).innerText());
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    const d = new Date();
    await p.goto(E + '/#/costing/run'); await p.reload(); await p.waitForTimeout(2500);
    const tb = p.locator('.toolbar').first();
    for (let i = 0; i < await tb.locator('select').count(); i++) { const o = await tb.locator('select').nth(i).locator('option').allInnerTexts(); if (o.length === 12) await tb.locator('select').nth(i).selectOption({ index: d.getMonth() }); }
    await p.waitForTimeout(2000);
    const card = await text('costing-abnormal');
    say(/phân xưởng PX1 10 \/ 40 giờ máy/.test(card) && /phân xưởng PX2 6 \/ 12 giờ máy/.test(card) && /cả đơn vị 27 \/ 30 giờ công/.test(card), 'thẻ: công suất từng phân xưởng của tháng và giờ thực tế');
    say(/Máy thi công cố định · TK 623/.test(card) || /nhật trình máy/.test(card) || (await id('ab-add').count()) === 1, 'có khoản TK 623 (máy thi công cố định)');
    await shot('the');

    await id('ab-settings').click(); await p.waitForTimeout(1500);
    say(await id('cap-accounts').locator('input:checked').count() === 2, 'hộp công suất: 6274 và 623 cố định');
    say(await id('cap-scope-0').inputValue() === 'shop' && /HAN/.test(await text('cap-centers-0')) && await id('cap-job-0').locator('option:checked').innerText().then((t) => t.startsWith('PX1')), 'dòng 1: phân xưởng, vụ việc PX1, trung tâm HAN');
    say(/1 tháng riêng/.test(await text('cap-months-0')), 'dòng 1 có 1 tháng riêng');
    await shot('cong-suat');
    await id('cap-months-1').click(); await p.waitForTimeout(800);
    await id('capm-suggest').click(); await p.waitForTimeout(1500);
    const rows = id('capm-table').locator('tbody tr');
    say(await rows.count() === 12 && /\d/.test(flat(await rows.first().innerText())), 'gợi ý theo lịch trung tâm SON: đủ 12 tháng, có ngày làm việc và giờ');
    await id('capm-apply').click(); await p.waitForTimeout(400);
    await shot('tung-thang');
    await id('capm-ok').click(); await p.waitForTimeout(500);
    say(/12 tháng riêng/.test(await text('cap-months-1')), 'lấy cả năm theo gợi ý: dòng 2 có 12 tháng riêng');
    await id('cap-center-add-0').selectOption({ label: 'SON Tổ SON' }); await id('cap-save').click(); await p.waitForTimeout(1000);
    say(/một phân xưởng/.test(await text('cap-err')), 'thêm SON vào phân xưởng 1 khi đã thuộc phân xưởng 2: báo lỗi');
    await id('cap-centers-0').locator('button').last().click(); await p.waitForTimeout(200);
    await id('cap-save').click(); await p.waitForTimeout(2000);
    say(await p.locator('.dlg').count() === 0, 'lưu công suất');
    say(/phân xưởng PX2 6 \/ \d/.test(await text('costing-abnormal')), 'thẻ cập nhật công suất tháng của PX2 theo lịch');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
