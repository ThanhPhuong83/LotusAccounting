// Nhắc điều chỉnh, truy nhu cầu, số ngày giữ nguyên (268): tuỳ chọn, thẻ Nhắc điều chỉnh, áp dụng cho lệnh sản xuất, hộp Phục vụ ai ở màn hoạch định, đơn mua, đơn bán, lệnh sản xuất.
// Chạy trong lúc `python tests/live/t325.py run ui` còn đợi Enter (đơn vị T325). Tham số: <company_id> <thư mục ảnh>.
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
    const shot = (n) => dir && p.screenshot({ path: `${dir}/335-${n}.png` });
    const dlg = () => p.locator('.dlg').last();
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    const go = async (r) => { await p.goto(E + '/#/' + r); await p.reload(); await p.waitForTimeout(2500); };
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    await go('costing/mrp');
    await id('mrp-tab-advice').click(); say(/Bật ở nút Tuỳ chọn/.test(await id('adv-empty').innerText()), 'lần chạy chưa bật nhắc: chỉ chỗ bật');
    await id('mrp-settings-btn').click(); await p.waitForTimeout(700); say(await id('mrp-set-advice').isChecked(), 'hộp tuỳ chọn hiện đúng cài đặt đang lưu'); await shot('tuy-chon');
    await id('mrp-set-save').click(); await p.waitForTimeout(700);
    await p.getByRole('button', { name: 'Chạy MRP' }).click(); await p.waitForTimeout(3000);
    say(/\(8\)/.test(await id('mrp-tab-advice').innerText()), 'thẻ báo 8 dòng nhắc'); await shot('nhac');
    say(/Kéo sớm/.test(await id('adv-in-TU').innerText()) && /DB01/.test(await id('adv-in-TU').innerText()) && await id('adv-in-THEP').locator('input').count() === 0, 'lệnh tủ có ô chọn và lý do; đơn mua thép không có ô chọn');
    await id('adv-in-THEP').getByRole('button', { name: 'Phục vụ ai' }).click(); await p.waitForTimeout(900);
    say(/2 khách có thể nhận hàng muộn/.test(flat(await dlg().innerText())) && /Công ty An.*muộn 9 ngày/.test(flat(await id('peg-sales').innerText())), 'đơn mua thép: hai khách bị ảnh hưởng, số ngày muộn'); await shot('phuc-vu-ai');
    await dlg().getByRole('button', { name: 'Đóng', exact: true }).last().click(); await p.waitForTimeout(300);
    await id('adv-in-TU').locator('input').check(); await id('adv-cancel-GHE').locator('input').check(); await id('adv-apply').click(); await p.waitForTimeout(400);
    say(/huỷ/.test(await dlg().innerText()), 'hỏi trước khi áp dụng, nêu rõ có lệnh bị huỷ'); await shot('hoi-ap-dung'); await dlg().getByRole('button', { name: 'Áp dụng', exact: true }).click(); await p.waitForTimeout(2000);
    say(/Đã áp dụng/.test(await id('adv-in-TU').innerText()) && /\(6\)/.test(await id('mrp-tab-advice').innerText()), 'hai dòng ghi Đã áp dụng, còn 6'); await shot('da-ap-dung');
    await id('adv-in-TU').locator('.link-btn').click(); await p.waitForTimeout(2500);
    say(/production-orders/.test(p.url()) && await id('po-peg').isEnabled(), 'bấm số lệnh mở đúng lệnh'); await id('po-peg').click(); await p.waitForTimeout(1500);
    say(await id('peg-sales').locator('tbody tr').count() === 2 && await id('peg-sources').locator('tbody tr').count() === 2, 'từ lệnh sản xuất: hai đơn bán, hai nguồn thép'); await shot('tu-lenh');

    await go('sales/orders'); await p.locator('.split-top').getByText('DB02', { exact: true }).click(); await p.waitForTimeout(600); await id('order-peg').click(); await p.waitForTimeout(1500);
    say(/Lệnh sản xuất.*THEP.*Tồn kho|Lệnh sản xuất.*Tồn kho.*Đơn mua DM01/.test(flat(await id('peg-sources').innerText())), 'từ đơn bán: lệnh sản xuất, thép trong kho và đơn mua'); await shot('tu-don-ban');
    await go('purchase/orders'); await p.locator('.split-top').getByText('DM04', { exact: true }).click(); await p.waitForTimeout(600); await id('order-peg').click(); await p.waitForTimeout(1500);
    say(/Không phục vụ đơn bán nào/.test(await dlg().innerText()), 'đơn mua không ai cần: nói rõ'); await shot('tu-don-mua');
    await go('inventory/items'); await p.getByText('THEP', { exact: true }).first().dblclick(); await p.waitForTimeout(1200); say(/Số ngày giữ nguyên kế hoạch/.test(await dlg().innerText()), 'mặt hàng có ô số ngày giữ nguyên'); await dlg().getByText('Số ngày giữ nguyên kế hoạch').scrollIntoViewIfNeeded(); await shot('mat-hang');
    await p.setViewportSize({ width: 1100, height: 800 }); await go('costing/mrp'); await id('mrp-tab-advice').click(); await p.waitForTimeout(300); await shot('hep');
    say(await p.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 2), 'màn hẹp không tràn ngang');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
