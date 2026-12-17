// Kế hoạch sản xuất (267): bảng kế hoạch, sửa số tính lại ngay, ô quá tải, thêm mặt hàng, chốt, ra lệnh, sửa thành bản mới, hoạch định vật tư lấy số đã chốt.
// Chạy trong lúc `python tests/live/t324.py run ui` còn đợi Enter (đơn vị T324). Tham số: <company_id> <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 }, acceptDownloads: true })).newPage();
    const shot = (n) => dir && p.screenshot({ path: `${dir}/334-${n}.png` });
    const dlg = () => p.locator('.dlg').last();
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    const go = async (r) => { await p.goto(E + '/#/' + r); await p.reload(); await p.waitForTimeout(2500); };
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    await go('costing/production-plan');
    const plan = () => id('pp-item-BAN').locator('.pp-plan'); const end = () => id('pp-item-BAN').locator('.pp-end');
    const inputs = () => plan().locator('input').evaluateAll((a) => a.map((x) => x.value));
    say((await inputs()).join() === '40,50,50,30' && /40.*20.*20.*20/.test(flat(await end().innerText())), 'bảng hiện số đã lưu, tồn cuối 40 / 20 / 20 / 20'); await shot('bang');
    await plan().locator('input').nth(0).fill('0'); await p.keyboard.press('Tab'); await p.waitForTimeout(1800);
    say(/-20/.test(flat(await end().innerText())) && await end().locator('.pp-neg').count() >= 1 && await end().locator('.pp-low').count() >= 1, 'sửa tuần 1 thành 0: tồn cuối âm đỏ, dưới tối thiểu vàng'); await shot('thieu-hang');
    await id('pp-suggest-BAN').click(); await p.waitForTimeout(1500); say((await inputs()).join() === '20,70,50,30', 'bấm Đề xuất ở mặt hàng: trở về 20 / 70 / 50 / 30');
    say(await id('pp-load-LR-1').evaluate((e) => e.classList.contains('pp-neg')), 'tuần 2 quá tải hiện đỏ'); await id('pp-load-LR-1').click(); await p.waitForTimeout(300);
    say(/Kế hoạch này.*BAN.*70/.test(flat(await id('pp-load-detail').innerText())), 'bấm ô quá tải thấy bàn dùng 70 giờ'); await shot('qua-tai');
    await plan().locator('td.num').nth(1).click(); await id('pp-tab-detail').click(); await p.waitForTimeout(400); say(/Đơn bán/.test(await p.locator('.split-bottom').innerText()), 'thẻ nhu cầu nêu đơn bán của ô'); await shot('nhu-cau');

    await id('pp-items').click(); await p.waitForTimeout(1500); await dlg().locator('tr', { hasText: 'MATBAN' }).locator('input').check(); await shot('chon-hang'); await id('pp-cand-ok').click(); await p.waitForTimeout(1800);
    say(/Kế hoạch sản xuất/.test(await id('pp-item-MATBAN').innerText()) && (await id('pp-item-MATBAN').locator('.pp-plan input').evaluateAll((a) => a.map((x) => x.value))).join() === '90,0,50,30', 'thêm mặt bàn: 70 giờ lắp tuần 2 phải bắt đầu từ tuần 1 nên mặt bàn cần 90 ngay tuần 1');
    await plan().locator('input').nth(0).fill('40'); await p.keyboard.press('Tab'); await plan().locator('input').nth(1).fill('50'); await p.keyboard.press('Tab'); await id('pp-item-MATBAN').locator('.pp-plan input').nth(0).fill('0'); await p.keyboard.press('Tab'); await p.waitForTimeout(1500);
    await id('pp-finalize').click(); await p.waitForTimeout(500); say(/thiếu hàng.*MATBAN/.test(flat(await dlg().innerText())), 'hỏi chốt: nêu mặt bàn còn thiếu'); await shot('hoi-chot'); await p.keyboard.press('Escape'); await p.waitForTimeout(300);
    await id('pp-suggest-MATBAN').click(); await p.waitForTimeout(1500);
    await id('pp-finalize').click(); await p.waitForTimeout(400); await dlg().getByRole('button', { name: 'Chốt', exact: true }).click(); await p.waitForTimeout(2500);
    say(/Đang dùng/.test(await id('pp-status').innerText()) && await plan().locator('input[type=checkbox]').count() === 4, 'chốt xong: đang dùng, có ô chọn để ra lệnh'); await shot('da-chot');

    await id('pp-pick-0').check(); await p.waitForTimeout(200); say(/\(2\)/.test(await id('pp-orders').innerText()), 'tích đầu cột chọn cả hai mặt hàng của tuần 1');
    await id('pp-orders').click(); await p.waitForTimeout(400); await shot('ra-lenh'); await id('pp-orders-ok').click(); await p.waitForTimeout(2500);
    say(/40/.test(flat(await id('pp-item-BAN').locator('tr').nth(4).innerText())) && await id('pp-pick-0').count() === 0, 'đã ra lệnh 40, tuần 1 không còn ô để chọn');
    await id('pp-tab-progress').click(); await p.waitForTimeout(500); say(await id('pp-order-list').locator('.link').count() >= 1, 'thẻ theo dõi liệt kê lệnh'); await shot('theo-doi');
    const dl = p.waitForEvent('download'); await id('pp-excel').click(); say(/\.xlsx$/.test((await dl).suggestedFilename()), 'xuất Excel');

    await id('pp-revise').click(); await p.waitForTimeout(400); await dlg().locator('input, textarea').first().fill('Khách thêm hàng'); await dlg().getByRole('button', { name: 'Sửa kế hoạch' }).click(); await p.waitForTimeout(2500);
    await plan().locator('input').nth(2).fill('60'); await p.keyboard.press('Tab'); await p.waitForTimeout(1500); await id('pp-save').click(); await p.waitForTimeout(2000);
    say(/Bản 2/.test(flat(await id('pp-version').innerText())) && await id('pp-item-BAN').locator('.pp-changed').count() === 1, 'bản 2 đang soạn, đánh dấu ô khác bản trước'); await id('pp-tab-versions').click(); await p.waitForTimeout(300); await shot('ban-moi');
    say(/Khách thêm hàng/.test(await id('pp-versions').innerText()), 'thẻ các bản có lý do');

    await go('costing/mrp'); await p.getByRole('button', { name: 'Chạy MRP' }).click(); await p.waitForTimeout(3000);
    say(/theo kế hoạch sản xuất Tháng tới/.test(flat(await p.locator('.split-top').innerText())), 'hoạch định vật tư ghi dòng lấy theo kế hoạch'); await shot('mrp');
    await p.setViewportSize({ width: 1100, height: 800 }); await go('costing/production-plan'); await shot('hep');
    say(await p.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 2), 'màn hẹp không tràn ngang');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
