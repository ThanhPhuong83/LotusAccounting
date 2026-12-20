// Phân hệ lớn (319): thanh chọn Kế toán / DMS / WMS / MES lọc menu, giữ màn đang mở, ô tìm vẫn đủ; màn Phân hệ sử dụng: nhãn, lọc, bảng đánh dấu, lưu, về mặc định; người dùng thường; tắt nhóm thì phân hệ biến mất.
// — sau `python tests/live/t389.py run`, trước clean. Tham số: <company_id>. Ảnh: erp/erp-389-*.png.
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const E = process.env.ERP_WEB ?? 'http://localhost:5180';
  const flat = (s) => s.replace(/\s+/g, ' ');
  const login = async (user, pw, width = 1600) => {
    const p = await (await browser.newContext({ viewport: { width, height: 950 } })).newPage();
    p.setDefaultTimeout(8000);
    p.on('pageerror', (e) => errs.push(user + ' ' + e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(user + ' ' + r.status() + ' ' + r.url()); });
    await p.goto(E); await p.fill('input[autocomplete=username]', user); await p.fill('input[type=password]', pw); await p.keyboard.press('Enter'); await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    return p;
  };
  const T = (p, id) => p.locator(`[data-testid="${id}"]`);
  const rail = async (p) => (await p.locator('.rail-btn').allInnerTexts()).map(flat);
  const side = async (p) => flat((await p.locator('.side-group').allInnerTexts()).join(' '));   // bỏ phần Truy cập gần đây
  try {
    const p = await login('admin', 'Admin@123');
    const go = async (k) => { await p.goto(E + '/#/' + k); await p.waitForTimeout(1200); };
    await go('sales/invoices'); await p.reload(); await p.waitForTimeout(2500);
    const all = await rail(p);
    say(flat(await p.locator('.top-suites').innerText()) === 'Tất cả Kế toán DMS WMS MES', 'thanh chọn phân hệ');
    await T(p, 'suite-wms').click(); await p.waitForTimeout(400);
    let r = await rail(p); let s = await side(p);
    say(r.join() === 'Hay dùng,Tổng quan,Báo cáo,Bán hàng,Mua hàng,Tồn kho,Trợ lý AI,Hệ thống', 'WMS: ' + r.join(', '));
    say(/Hoá đơn bán hàng/.test(await p.locator('.crumb').innerText()), 'đổi phân hệ: màn đang mở giữ nguyên');
    say(/Soạn hàng, giao hàng/.test(s) && /Phiếu nhập kho/.test(s) && !/Tính giá xuất kho|Dự phòng|Lệnh sản xuất/.test(s), 'menu Tồn kho của WMS');
    await go('inventory/wms-work'); await p.screenshot({ path: 'erp/erp-389-wms.png' });
    await T(p, 'suite-mes').click(); await p.waitForTimeout(400); r = await rail(p); s = await side(p);
    say(r.includes('Giá thành') && !r.includes('Thuế') && /Kế hoạch sản xuất/.test(s) && /Định mức nguyên vật liệu/.test(s) && !/Thẻ tính giá thành|Tính giá thành/.test(s), 'MES: ' + r.join(', '));
    await T(p, 'suite-dms').click(); await p.waitForTimeout(400); s = await side(p);
    say(/Ghé thăm, đơn hiện trường/.test(s) && /Đơn đặt hàng/.test(s) && !/Hoá đơn bán hàng|Báo giá/.test(s), 'DMS: có ghé thăm, đơn bán; không có hoá đơn, báo giá'); await p.screenshot({ path: 'erp/erp-389-dms.png' });
    await T(p, 'suite-acc').click(); await p.waitForTimeout(400); r = await rail(p);
    say(r.length === all.length, 'Kế toán: đủ mục menu');
    await T(p, 'suite-wms').click(); await go('tax/vat-return'); r = await rail(p);
    say(!r.includes('Thuế') && /Tờ khai thuế GTGT/.test(await p.locator('.crumb').innerText()) && /Soạn hàng/.test(await side(p)), 'mở chức năng ngoài phân hệ: vẫn mở, menu WMS giữ nguyên');
    await p.reload(); await p.waitForTimeout(2500);
    say(await T(p, 'suite-wms').getAttribute('aria-pressed') === 'true' && /Soạn hàng/.test(await side(p)), 'tải lại trang: nhớ phân hệ, menu không trống');
    await p.keyboard.press('Control+k'); await p.waitForTimeout(400); await p.locator('.palette input').fill('quyet toan thue tndn'); await p.waitForTimeout(300);
    say(/Quyết toán thuế TNDN/.test(await p.locator('.palette-list').innerText()), 'ô tìm thấy chức năng ngoài phân hệ'); await p.keyboard.press('Escape');

    await go('sys/modules'); await p.waitForTimeout(800);
    say(/DMS/.test(flat(await p.locator('label', { has: T(p, 'mod-dms') }).innerText())), 'nhãn phân hệ dưới tên nhóm');
    await p.screenshot({ path: 'erp/erp-389-bat-tat.png' });
    await T(p, 'mod-suite-mes').click(); await p.waitForTimeout(300);
    say(await T(p, 'mod-planning').count() === 1 && await T(p, 'mod-payroll').count() === 0 && await T(p, 'mod-shopfloor').isVisible(), 'lọc MES: chỉ còn nhóm của MES');
    await T(p, 'mod-suite-all').click(); await T(p, 'mod-list-wms').click(); await p.waitForTimeout(300);
    say(/^4 chức năng/.test(await T(p, 'mk-count').innerText()), 'Xem chức năng của nhóm WMS: ' + await T(p, 'mk-count').innerText());
    await T(p, 'mk-owner').selectOption(''); await T(p, 'mk-q').fill('bao gia'); await p.waitForTimeout(300);
    await T(p, 'mk-sales/quotes-wms').check();
    say(await T(p, 'mk-row-sales/quotes').getAttribute('class') === 'mk-custom' && /1 đã sửa/.test(await T(p, 'mk-count').innerText()), 'đánh dấu: dòng báo đã sửa');
    await T(p, 'mk-q').fill(''); await T(p, 'mod-suite-wms').click(); await p.waitForTimeout(300);
    await T(p, 'mk-inventory/serials-wms').uncheck();
    say(await T(p, 'mk-row-inventory/serials').count() === 1, 'bỏ dấu: dòng chưa biến mất trước khi lưu');
    await p.screenshot({ path: 'erp/erp-389-danh-dau.png' });
    await T(p, 'mod-save').click(); await p.waitForTimeout(2200);
    say(await T(p, 'mk-row-inventory/serials').count() === 0 && await T(p, 'mod-save').isDisabled(), 'lưu xong: giữ thẻ, bộ lọc; dòng bỏ dấu ra khỏi WMS');
    await p.locator('.rail-btn', { hasText: 'Bán hàng' }).click(); await p.waitForTimeout(300); s = await side(p);
    say(/Báo giá/.test(s), 'menu WMS có ngay Báo giá');
    await p.locator('.rail-btn', { hasText: 'Tồn kho' }).click(); await p.waitForTimeout(300);
    say(!/Tra cứu serial/.test(await side(p)), 'menu WMS không còn Tra cứu serial');
    // Đánh dấu cả mục, về mặc định.
    await T(p, 'mod-suite-all').click(); await p.waitForTimeout(300); await T(p, 'mk-all-tax-dms').click(); await p.waitForTimeout(300);
    say(await T(p, 'mk-tax/vat-return-dms').isChecked() && await T(p, 'mk-all-tax-dms').isChecked(), 'đánh dấu cả mục Thuế');
    await T(p, 'mk-reset').click(); await T(p, 'mod-save').click(); await p.waitForTimeout(2200);
    say(await T(p, 'mk-reset').isDisabled() && await T(p, 'mk-inventory/serials-wms').isChecked() && !(await T(p, 'mk-sales/quotes-wms').isChecked()), 'về mặc định tất cả');
    await p.setViewportSize({ width: 1100, height: 800 }); await p.waitForTimeout(400); await p.screenshot({ path: 'erp/erp-389-hep.png' });
    say(await p.evaluate(() => document.querySelector('.topbar').scrollWidth <= innerWidth), 'màn 1100 px: thanh trên không tràn');
    await p.evaluate(() => localStorage.setItem('erp-theme', 'dark')); await p.reload(); await p.waitForTimeout(2500); await T(p, 'mod-tab-marks').click(); await T(p, 'mod-suite-mes').click(); await p.waitForTimeout(400); await p.screenshot({ path: 'erp/erp-389-toi.png' });
    await T(p, 'mod-suite-all').click();

    // Tắt hết nhóm của DMS, WMS, MES: chỉ còn Kế toán → không cần thanh chọn.
    await p.setViewportSize({ width: 1600, height: 950 });
    await T(p, 'mod-tab-use').click(); await T(p, 'mod-pack-trade').click(); await T(p, 'mod-save').click(); await p.waitForTimeout(600);
    await p.locator('.dlg').last().getByRole('button', { name: 'Tắt và lưu' }).click(); await p.waitForTimeout(2200);
    say(await T(p, 'suite-mes').count() === 0 && await T(p, 'suite-wms').count() === 1, 'gói Thương mại: không còn MES');
    await T(p, 'mod-pack-basic').click(); await T(p, 'mod-save').click(); await p.waitForTimeout(600);
    await p.locator('.dlg').last().getByRole('button', { name: 'Tắt và lưu' }).click(); await p.waitForTimeout(2200);
    say(await p.locator('.top-suites').count() === 0 && (await rail(p)).includes('Thuế'), 'gói Kế toán + Kho: không còn thanh chọn, menu hiện đủ dù trước đó chọn WMS');
    await T(p, 'mod-all').click(); await T(p, 'mod-save').click(); await p.waitForTimeout(2200);

    const k = await login('t389kho', 'T389@pass1x');
    await k.goto(E + '/#/inventory/receipts'); await k.reload(); await k.waitForTimeout(2500); await T(k, 'suite-wms').click(); await k.waitForTimeout(400);
    say((await rail(k)).join().includes('Tồn kho') && !(await rail(k)).includes('Thuế'), 'người dùng thường: ' + (await rail(k)).join(', '));
    say(errs.length === 0, 'không lỗi trang: ' + errs.slice(0, 6).join(' | '));
  } catch (e) { say(false, String(e).slice(0, 700)); await browser.contexts()[0]?.pages()[0]?.screenshot({ path: 'erp/erp-389-fail.png' }); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
