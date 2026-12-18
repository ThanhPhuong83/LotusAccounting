// Biểu đồ kiểm soát số khuyết tật c / u (294): kế hoạch kiểm Ghi số khuyết tật, khối Số khuyết tật trong mẫu trên phiếu kiểm nhập kho và phiếu kiểm trước khi giao,
// màn Biểu đồ kiểm soát (c, u, cảnh báo số đơn vị kiểm khác nhau, tooltip theo loại, dạng bảng, chốt giới hạn u, điểm bất thường theo biểu đồ).
// Chạy trong lúc `python tests/live/t349.py run ui` còn đợi Enter (đơn vị T349). Tham số: "<company_id>|<mã kế hoạch>|<số phiếu lô 20>" <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const [cidText, planCode, no20] = process.argv[2].split('|'); const cid = Number(cidText); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    p.on('pageerror', (e) => errs.push(e.message)); p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    const shot = (n) => dir && p.screenshot({ path: `${dir}/359-${n}.png`, fullPage: true });
    const id = (x) => p.locator(`[data-testid="${x}"]`);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    // ---- Kế hoạch kiểm: Ghi số khuyết tật, đơn vị kiểm
    await p.goto(E + '/#/inventory/quality'); await p.reload(); await p.waitForTimeout(2500);
    await id('qc-tabs').getByRole('button', { name: 'Kế hoạch kiểm' }).click(); await p.waitForTimeout(1200);
    await p.locator('.dg-row, tbody tr', { hasText: planCode }).first().dblclick(); await p.waitForTimeout(1500);
    say(await id('qc-plan-count').isChecked() && await id('qc-plan-unit').inputValue() === 'tấm', 'kế hoạch: đánh dấu Ghi số khuyết tật, đơn vị kiểm tấm');
    await shot('ke-hoach');
    await id('qc-plan-count').uncheck(); await p.waitForTimeout(200);
    say(await id('qc-plan-unit').count() === 0, 'bỏ đánh dấu: ẩn ô đơn vị kiểm');
    await id('qc-plan-count').check();
    await p.keyboard.press('Escape'); await p.waitForTimeout(600);

    // ---- Phiếu kiểm lô 20: số khuyết tật theo loại
    await id('qc-tabs').getByRole('button', { name: 'Phiếu kiểm tra' }).click(); await p.waitForTimeout(1500);
    await p.locator('.dg-row, tbody tr', { hasText: no20 }).first().dblclick(); await p.waitForTimeout(1800);
    const nc = id('qc-nc');
    say(await nc.count() === 1 && await id('qc-nc-total').inputValue() === '40' && await id('qc-nc-total').isDisabled(), 'phiếu lô 20: khối số khuyết tật, tổng 40 cộng từ các dòng (không sửa tay)');
    say(await id('qc-nc-rows').locator('tbody tr').count() === 3 && /0,8/.test(await id('qc-nc-rate').innerText()), '3 loại khuyết tật; 0,8 khuyết tật / tấm (40 / 50)');
    await shot('phieu-kiem');
    await id('qc-nc-rows').locator('tbody tr').nth(0).locator('input.num').fill('11'); await p.waitForTimeout(200);
    say(await id('qc-nc-total').inputValue() === '41', 'sửa một dòng: tổng tự cộng 41');
    await id('qc-nc-add').click(); await p.waitForTimeout(200);
    await id('qc-nc-rows').locator('tbody tr').nth(3).locator('input.num').fill('2');
    await id('qc-save').click(); await p.waitForTimeout(1500);
    say(/Chọn loại khuyết tật/.test(flat(await p.locator('.form-error').first().innerText())), 'dòng chưa chọn loại: báo lỗi, không lưu');
    await id('qc-nc-rows').locator('tbody tr').nth(3).locator('button[aria-label="Bỏ dòng"]').click(); await p.waitForTimeout(200);
    await id('qc-save').click(); await p.waitForTimeout(2000);
    const toasts = flat(await p.locator('.toast').allInnerTexts().then((x) => x.join(' ')));
    say(/Số khuyết tật của lô/.test(toasts), 'lưu: cảnh báo điểm bất thường số khuyết tật của lô (' + toasts.slice(0, 160) + ')');
    say(await id('qc-nc-total').inputValue() === '41', 'đã lưu tổng 41');
    await p.keyboard.press('Escape'); await p.waitForTimeout(600);

    // ---- Biểu đồ c
    await p.goto(E + '/#/inventory/spc'); await p.waitForTimeout(2000);
    await p.locator('#spc-plan').click(); await p.keyboard.type(planCode); await p.waitForTimeout(500);
    await p.locator('.combo-opt', { hasText: planCode }).first().click(); await p.waitForTimeout(2500);
    const opts = await id('spc-crit').locator('option').allInnerTexts();
    say(opts.some((o) => /\(p\)/.test(o)) && opts.some((o) => /\(c\)/.test(o)) && opts.some((o) => /trên một tấm \(u\)/.test(o)), 'chọn biểu đồ: p, c, u (đơn vị tấm)');
    await id('spc-crit').selectOption('__c__'); await p.waitForTimeout(2000);
    let k = flat(await id('spc-kpis').innerText());
    say(/Số khuyết tật \(c\)/.test(k) && /c̄ ± 3√c̄/.test(k) && /21/.test(k), 'biểu đồ c: 21 lô, giới hạn c̄ ± 3√c̄ (' + k.slice(0, 140) + ')');
    say(await id('spc-varying').count() === 1, 'số tấm kiểm khác nhau: nhắc dùng biểu đồ u');
    say(/Phép 1/.test(flat(await id('spc-signals').innerText())) && /Chưa xử lý/.test(flat(await id('spc-signals').innerText())), 'điểm lô 20 có dấu hiệu, chưa xử lý');
    await p.locator('[data-testid="spc-chart-loc"] rect').nth(13).hover(); await p.waitForTimeout(400);
    const tip = flat(await p.locator('.chart-tip').innerText());
    say(/Theo loại: .*XUOC/.test(tip) && /khuyết tật \/ 60 tấm kiểm/.test(tip), 'rê chuột lô 13: số khuyết tật theo loại, 60 tấm kiểm (' + tip.slice(0, 160) + ')');
    await shot('c');
    await p.locator('.card-title .icon-btn').first().click(); await p.waitForTimeout(800);
    const tb = id('spc-table');
    say(await tb.locator('tbody tr').count() === 21 && /XUOC/.test(flat(await tb.innerText())), 'dạng bảng: 21 dòng, cột theo loại');
    await shot('c-bang');
    await p.locator('.card-title .icon-btn').first().click(); await p.waitForTimeout(500);

    // ---- Biểu đồ u: chốt giới hạn
    await id('spc-crit').selectOption('__u__'); await p.waitForTimeout(2000);
    k = flat(await id('spc-kpis').innerText());
    say(/\(u\)/.test(k) && await id('spc-varying').count() === 0 && /Chưa chốt/.test(flat(await id('spc-limits').innerText())), 'biểu đồ u: không nhắc, chưa chốt (bộ u đã xoá)');
    await id('spc-freeze').click(); await p.waitForTimeout(800);
    await id('spc-freeze-note').fill('Quá trình ổn định, 20 lô');
    await shot('chot-u');
    await id('spc-freeze-save').click(); await p.waitForTimeout(2000);
    say(/nhóm con/.test(flat(await id('spc-limits').innerText())), 'đã chốt đường tâm u');
    await shot('u');
    const lst = flat(await id('spc-signal-list').innerText());
    say(lst.includes(no20) && /Số khuyết tật \(c\)/.test(lst) && /Tỷ lệ không phù hợp \(p\)/.test(lst), 'bảng điểm bất thường: lô 20 có điểm c và p, ghi tên biểu đồ');

    // ---- Phiếu kiểm trước khi giao
    await p.goto(E + '/#/inventory/quality-checks'); await p.waitForTimeout(2000);
    await p.locator('.dg-row, tbody tr', { hasText: 'KINH' }).first().dblclick(); await p.waitForTimeout(1800);
    say(await id('qc-nc-total').inputValue() === '3' && await id('qc-nc-rows').locator('tbody tr').count() === 2 && /0,6/.test(await id('qc-nc-rate').innerText()),
      'phiếu kiểm giao hàng: 3 khuyết tật, 2 loại, 0,6 / đơn vị');
    await shot('kiem-giao');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
