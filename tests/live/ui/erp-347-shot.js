// Biểu đồ kiểm soát (283): cỡ nhóm con trong kế hoạch kiểm, ghi n giá trị trên phiếu kiểm, màn Biểu đồ kiểm soát (X̄-R, p), phép kiểm, chốt giới hạn, mở phiếu từ điểm.
// Chạy trong lúc `python tests/live/t337.py run ui` còn đợi Enter (đơn vị T337). Tham số: "<company_id>|<mã kế hoạch>" <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const [cidText, planCode, sigNo] = process.argv[2].split('|'); const cid = Number(cidText); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    p.on('pageerror', (e) => errs.push(e.message)); p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    const shot = (n) => dir && p.screenshot({ path: `${dir}/347-${n}.png`, fullPage: true });
    const id = (x) => p.locator(`[data-testid="${x}"]`);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    // ---- Kế hoạch kiểm: cột Cỡ nhóm con
    await p.goto(E + '/#/inventory/quality'); await p.reload(); await p.waitForTimeout(2500);
    await id('qc-tabs').getByRole('button', { name: 'Kế hoạch kiểm' }).click(); await p.waitForTimeout(1200);
    await p.locator('.dg-row, tbody tr', { hasText: planCode }).first().dblclick(); await p.waitForTimeout(1500);
    say(await id('qc-crit-n-0').inputValue() === '5' && await id('qc-crit-n-1').inputValue() === '1' && await id('qc-crit-n-2').isDisabled(), 'kế hoạch: cỡ nhóm con 5 / 1, chỉ tiêu định tính không sửa được');
    await shot('ke-hoach');
    await p.keyboard.press('Escape'); await p.waitForTimeout(600);

    // ---- Phiếu kiểm: 5 ô giá trị đo, trung bình
    await id('qc-tabs').getByRole('button', { name: 'Phiếu kiểm tra' }).click(); await p.waitForTimeout(1500);
    await p.locator('.dg-row, tbody tr', { hasText: 'ONG' }).first().dblclick(); await p.waitForTimeout(1800);
    const sub = id('qc-sub-1');
    say(await sub.locator('input').count() === 5 && /Trung bình 50/.test(flat(await sub.innerText())), 'phiếu kiểm: 5 ô giá trị đường kính, hiện trung bình');
    await shot('phieu-kiem');
    await p.keyboard.press('Escape'); await p.waitForTimeout(600);

    // ---- Biểu đồ kiểm soát
    await p.goto(E + '/#/inventory/spc'); await p.waitForTimeout(2000);
    await p.locator('#spc-plan').click(); await p.keyboard.type(planCode); await p.waitForTimeout(500);
    await p.locator('.combo-opt', { hasText: planCode }).first().click(); await p.waitForTimeout(2500);
    const k = flat(await id('spc-kpis').innerText());
    say(/X̄-R/.test(k) && /n = 5/.test(k) && /25/.test(k) && /Cp · Cpk/.test(k), 'chỉ tiêu đường kính: X̄-R, n = 5, 25 nhóm con, có Cp, Cpk (' + k.slice(0, 160) + ')');
    say(await id('spc-chart-loc').count() === 1 && await id('spc-chart-disp').count() === 1, 'vẽ biểu đồ trung bình và biểu đồ độ rộng');
    const sig = flat(await id('spc-signals').innerText());
    say(/Phép 1/.test(sig) && (sig.match(/Phép 1/g) || []).length === 2, 'bảng điểm có dấu hiệu: 2 điểm vượt giới hạn');
    const lim = flat(await id('spc-limits').innerText());
    say(/21\/11\/2026/.test(lim) && /20 nhóm con/.test(lim), 'bộ giới hạn đã chốt từ 21/11, 20 nhóm con');
    await shot('xbar-r');
    await p.locator('[data-testid="spc-chart-loc"] rect').nth(22).hover(); await p.waitForTimeout(400);
    const tip = flat(await p.locator('.chart-tip').innerText());
    say(/Phép 1/.test(tip) && /Giá trị:/.test(tip), 'rê chuột lên điểm lô 22: tooltip ghi giá trị và phép kiểm vi phạm');
    await shot('tooltip');
    await id('spc-test-2').check(); await p.waitForTimeout(1500);
    say(await id('spc-test-2').isChecked(), 'chọn thêm phép kiểm 2');
    await p.locator('.card-title .icon-btn').first().click(); await p.waitForTimeout(800);
    say(await id('spc-table').locator('tbody tr').count() === 25, 'xem dạng bảng: 25 dòng');
    await p.locator('.card-title .icon-btn').first().click(); await p.waitForTimeout(500);

    // ---- Chốt giới hạn
    await id('spc-freeze').click(); await p.waitForTimeout(800);
    say(await id('spc-freeze-points').locator('tbody tr').count() === 25, 'hộp chốt: liệt kê 25 nhóm con để chọn loại');
    await p.locator('[data-testid^="spc-ex-"]').nth(22).check();
    await id('spc-freeze-note').fill('Loại lô 22 đã rõ nguyên nhân');
    await shot('chot');
    await id('spc-freeze-save').click(); await p.waitForTimeout(2000);
    say((flat(await id('spc-limits').innerText()).match(/nhóm con/g) || []).length === 2, 'đã chốt thêm một bộ giới hạn');

    // ---- Điểm bất thường (284): danh sách, ghi nguyên nhân, đóng
    const lst = flat(await id('spc-signal-list').innerText());
    say(lst.includes(sigNo) && /Chưa xử lý/.test(lst), 'bảng điểm bất thường: phiếu ' + sigNo + ' chưa xử lý');
    await id(`spc-sig-row-${sigNo}`).click(); await p.waitForTimeout(800);
    await id('spc-sig-close').click(); await p.waitForTimeout(600);
    say(/Đóng điểm bất thường phải ghi/.test(flat(await p.locator('.form-error').innerText())), 'đóng khi chưa ghi nguyên nhân: báo lỗi');
    await id('spc-sig-group').selectOption('measurement');
    await id('spc-sig-cause').fill('Thước cặp lệch 0,1 mm'); await id('spc-sig-action').fill('Hiệu chuẩn lại thước, đo lại lô');
    await shot('diem-bat-thuong');
    await id('spc-sig-close').click(); await p.waitForTimeout(1500);
    say(!flat(await id('spc-signal-list').innerText()).includes(sigNo), 'đã đóng: hết trong danh sách chưa xử lý');
    say(/Đã xử lý: Đo lường/.test(flat(await id('spc-signals').innerText())), 'bảng điểm có dấu hiệu: lô 24 đã xử lý, nhóm đo lường');
    await id('spc-signal-list').getByRole('button', { name: 'Đã xử lý' }).first().click(); await p.waitForTimeout(1000);
    say(/Đo lường 1/.test(flat(await id('spc-signal-list').innerText())) && /Máy móc, thiết bị 1/.test(flat(await id('spc-signal-list').innerText())), 'thống kê nhóm nguyên nhân: đo lường 1, máy móc 1');
    await shot('da-xu-ly');

    // ---- Biểu đồ p
    await id('spc-crit').selectOption({ label: 'Tỷ lệ đơn vị không phù hợp của lô (p)' }); await p.waitForTimeout(2000);
    say(/\(p\)/.test(flat(await id('spc-kpis').innerText())) && await id('spc-chart-disp').count() === 0, 'biểu đồ p: một biểu đồ, giới hạn theo cỡ mẫu');
    await shot('p');

    // ---- Bấm điểm: mở phiếu kiểm
    await id('spc-crit').selectOption('Đường kính'); await p.waitForTimeout(2000);
    await p.locator('[data-testid="spc-chart-loc"] rect').nth(3).click(); await p.waitForTimeout(2500);
    say(/inventory\/quality$/.test(p.url()) && await id('qc-results').count() === 1, 'bấm điểm: mở phiếu kiểm ở màn kiểm tra chất lượng');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
