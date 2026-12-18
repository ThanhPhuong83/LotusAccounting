// Biểu đồ p tỷ lệ hỏng từ báo cáo công đoạn (295): màn Biểu đồ kiểm soát chế độ Tỷ lệ hỏng công đoạn (trung tâm, sản phẩm, rê chuột theo ngày, dạng bảng,
// hộp chốt giới hạn, điểm bất thường của trung tâm), báo cáo công đoạn vượt giới hạn → cảnh báo ở màn Công đoạn & năng lực.
// Chạy trong lúc `python tests/live/t350.py run ui` còn đợi Enter (đơn vị T350). Tham số: "<company_id>|<số lệnh khung xe>" <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const [cidText, order] = process.argv[2].split('|'); const cid = Number(cidText); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    p.on('pageerror', (e) => errs.push(e.message)); p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    const shot = (n) => dir && p.screenshot({ path: `${dir}/360-${n}.png`, fullPage: true });
    const id = (x) => p.locator(`[data-testid="${x}"]`);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    // ---- Biểu đồ tỷ lệ hỏng của tổ hàn
    await p.goto(E + '/#/inventory/spc'); await p.reload(); await p.waitForTimeout(2500);
    await id('spc-mode').getByRole('button', { name: 'Tỷ lệ hỏng công đoạn' }).click(); await p.waitForTimeout(600);
    say(/Chọn trung tâm công việc/.test(flat(await p.locator('.chart-empty').first().innerText())), 'chế độ tỷ lệ hỏng: nhắc chọn trung tâm');
    await p.locator('#spc-wc').click(); await p.keyboard.type('HAN'); await p.waitForTimeout(500);
    await p.locator('.combo-opt', { hasText: 'HAN' }).first().click(); await p.waitForTimeout(2500);
    let k = flat(await id('spc-kpis').innerText());
    say(/Tỷ lệ hỏng công đoạn \(p\)/.test(k) && /21/.test(k) && /theo số đã làm từng ngày/.test(k), 'biểu đồ p của tổ hàn: 21 ngày (' + k.slice(0, 160) + ')');
    const items = await id('spc-wc-item').locator('option').allInnerTexts();
    say(items.length === 3 && items.some((o) => /KHUNG/.test(o)) && items.some((o) => /GIA/.test(o)), 'chọn sản phẩm: mọi sản phẩm, giá kệ, khung xe');
    say(/1/.test(flat(await id('spc-limits').innerText())) && (await id('spc-limits').locator('tbody tr').count()) === 1, 'một bộ giới hạn đã chốt của trung tâm');
    const rects = p.locator('[data-testid="spc-chart-loc"] rect');
    await rects.nth((await rects.count()) - 1).hover(); await p.waitForTimeout(400);
    const tip = flat(await p.locator('.chart-tip').innerText());
    say(/HAN/.test(tip) && /lệnh/.test(tip) && /hỏng .* \+ làm lại .* \/ đã làm/.test(tip) && /đã chốt/.test(tip), 'rê chuột hôm nay: lệnh, hỏng + làm lại / đã làm, giới hạn đã chốt (' + tip.slice(0, 200) + ')');
    await p.locator('[data-testid="spc-chart-loc"] rect').nth(12).hover(); await p.waitForTimeout(400);
    say(/Theo lý do: NUT 9/.test(flat(await p.locator('.chart-tip').innerText())), 'ngày D-9: lý do hỏng NUT 9');
    await shot('p-ngay');
    await p.locator('.card-title .icon-btn').first().click(); await p.waitForTimeout(800);
    const tb = id('spc-table');
    const head = flat(await tb.locator('thead').innerText());
    say(await tb.locator('tbody tr').count() === 21 && /Lệnh sản xuất/.test(head) && /Cần làm lại/.test(head) && /Theo lý do/.test(head), 'dạng bảng: 21 ngày, cột lệnh, hỏng, cần làm lại, lý do');
    say(/đã loại khỏi tính giới hạn/.test(flat(await tb.innerText())), 'ngày đã loại khi chốt được ghi rõ');
    await shot('bang');
    await p.locator('.card-title .icon-btn').first().click(); await p.waitForTimeout(500);

    // ---- Theo sản phẩm khung xe: chưa có bộ riêng (đã xoá), hộp chốt
    await id('spc-wc-item').selectOption({ label: (items.find((o) => /KHUNG/.test(o))) }); await p.waitForTimeout(2000);
    say(/Chưa chốt/.test(flat(await id('spc-limits').innerText())), 'khung xe: chưa có bộ giới hạn riêng — dùng giới hạn thử');
    await id('spc-freeze').click(); await p.waitForTimeout(800);
    const dlg = p.locator('.dlg').last();
    const dt = flat(await dlg.innerText());
    say(/Lệnh sản xuất/.test(dt) && /sản phẩm đang chọn ở trung tâm này/.test(dt), 'hộp chốt: cột lệnh sản xuất, áp cho sản phẩm đang chọn');
    await id('spc-freeze-note').fill('Ổn định 20 ngày');
    await shot('chot');
    await dlg.locator('.dlg-foot button', { hasText: 'Huỷ' }).click(); await p.waitForTimeout(500);

    // ---- Điểm bất thường của trung tâm
    await id('spc-signal-list').locator('.seg button', { hasText: 'Tất cả' }).click(); await p.waitForTimeout(1200);
    const sl = flat(await id('spc-signal-list').innerText());
    say(/của trung tâm HAN/.test(sl) && /Tỷ lệ hỏng công đoạn/.test(sl) && /mọi sản phẩm/.test(sl) && /Đã xử lý/.test(sl), 'bảng điểm bất thường của trung tâm HAN: đã xử lý (' + sl.slice(0, 220) + ')');
    await id('spc-signal-list').locator('tbody tr').first().locator('button', { hasText: 'Đã xử lý' }).click(); await p.waitForTimeout(1200);
    const sd = p.locator('.dlg').last();
    const st = flat(await sd.innerText());
    say(/tỷ lệ hỏng ngày/.test(st) && /trung tâm HAN/.test(st) && /Lập phiếu không phù hợp/.test(st) && await id('spc-sig-ncr').locator('option').count() >= 2, 'hộp điểm bất thường: ngày, trung tâm, phiếu không phù hợp gắn được');
    await shot('diem');
    await sd.locator('.dlg-foot button', { hasText: 'Huỷ' }).click(); await p.waitForTimeout(500);
    await id('spc-mode').getByRole('button', { name: 'Theo kế hoạch kiểm' }).click(); await p.waitForTimeout(800);
    say(/Chọn kế hoạch kiểm/.test(flat(await p.locator('.chart-empty').first().innerText())), 'quay lại theo kế hoạch kiểm');

    // ---- Báo cáo công đoạn vượt giới hạn: cảnh báo ngay
    await p.goto(E + '/#/costing/operations'); await p.waitForTimeout(2500);
    await p.locator('.dg-table tbody tr', { hasText: order }).filter({ hasText: 'Hàn' }).first().click(); await p.waitForTimeout(300);
    await id('op-report').click(); await p.waitForTimeout(1200);
    const rd = p.locator('.dlg').last();
    await rd.locator('label.fld', { hasText: 'SL đạt' }).locator('input').fill('5');
    await rd.locator('label.fld', { hasText: 'SL hỏng' }).locator('input').fill('10');
    await shot('bao-cao');
    await id('op-rp-save').click(); await p.waitForTimeout(2500);
    const toasts = flat(await p.locator('.toast').allInnerTexts().then((x) => x.join(' ')));
    say(/Điểm bất thường trên biểu đồ kiểm soát/.test(toasts) && /HAN/.test(toasts), 'lưu báo cáo hỏng 10 / 15: cảnh báo tỷ lệ hỏng vượt giới hạn (' + toasts.slice(0, 220) + ')');
    await shot('canh-bao');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); process.exit(ok ? 0 : 1); }
})();
