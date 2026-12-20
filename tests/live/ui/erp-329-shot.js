// Phân hệ sử dụng: menu, sơ đồ, ô nhập theo phân hệ bật; màn chọn gói, khoá phân hệ có số liệu, bật thêm thì menu đổi ngay; ô chọn gói khi thêm đơn vị.
// Chạy trong lúc `python tests/live/t319.py run ui` còn đợi Enter (đơn vị T319: bật Đơn hàng + Tài sản, có 1 đơn). Tham số: <company_id> <thư mục ảnh>.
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
    const shot = (n) => dir && p.screenshot({ path: `${dir}/329-${n}.png` });
    const open = async (k) => { await p.goto(E + '/#/' + k); await p.waitForTimeout(1800); };
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/sys/modules'); await p.reload(); await p.waitForTimeout(3000);
    const rail = async () => flat(await p.locator('.rail').innerText());
    let r = await rail();
    say(!/CRM|Trợ lý|Lương|Giá thành|Dự án/i.test(r) && /Tồn kho/.test(r) && /Bán hàng/.test(r) && /Tài sản/.test(r), 'thanh phân hệ: ' + r);
    const orders = p.locator('[data-testid="mod-orders"]');
    say(await orders.isChecked() && await orders.isDisabled() && /Không tắt được: đã có đơn hàng/.test(flat(await p.locator('.mod-list').first().innerText())), 'Đơn hàng có số liệu: khoá, nêu lý do');
    await p.locator('[data-testid="mod-planning"]').click();
    say(await p.locator('[data-testid="mod-production"]').isChecked(), 'bật Hoạch định kéo theo Sản xuất');
    await p.locator('[data-testid="mod-production"]').click();
    say(!(await p.locator('[data-testid="mod-planning"]').isChecked()), 'tắt Sản xuất tắt theo Hoạch định');
    await p.locator('[data-testid="mod-pack-basic"]').click();
    say(await orders.isChecked() && !(await p.locator('[data-testid="mod-crm"]').isChecked()), 'chọn gói vẫn giữ phân hệ có số liệu'); await shot('man');
    await p.locator('[data-testid="mod-crm"]').click(); await p.locator('[data-testid="mod-save"]').click(); await p.waitForTimeout(2500);
    r = await rail(); say(/CRM|Khách hàng/i.test(r), 'bật CRM: menu đổi ngay, không tải lại trang: ' + r);
    await p.locator('[data-testid="mod-crm"]').click(); await p.locator('[data-testid="mod-save"]').click(); await p.waitForTimeout(600);
    say(/Tắt Chăm sóc khách hàng/.test(flat(await p.locator('.dlg').last().innerText())), 'hỏi lại khi tắt');
    await p.locator('.dlg').last().getByRole('button', { name: 'Tắt và lưu' }).click(); await p.waitForTimeout(2500);

    await open('sales/flow'); const flow = flat(await p.locator('.pf').innerText()); say(/Đơn đặt hàng/.test(flow) && !/khuyến mại|Bảo hành|Bảng giá/i.test(flow), 'sơ đồ Bán hàng chỉ còn chức năng đang bật'); await shot('so-do');
    await open('crm/leads'); say(/phân hệ đang tắt/.test(flat(await p.locator('body').innerText())), 'mở đường dẫn màn đã ẩn: báo rõ');
    await open('sales/invoices'); await p.getByRole('button', { name: 'Mới' }).first().click(); await p.waitForTimeout(1800);
    let t = flat(await p.locator('.dlg').last().innerText()); say(!/Áp khuyến mại|Hợp đồng/.test(t) && /Lấy từ phiếu giao/.test(t), 'hoá đơn bán: không có ô Hợp đồng, nút Áp khuyến mại'); await shot('hoa-don'); await p.keyboard.press('Escape'); await p.waitForTimeout(500);
    await open('inventory/items'); await p.reload(); await p.waitForTimeout(2500); await p.locator('.toolbar .btn-primary').first().click(); await p.waitForTimeout(900);
    t = flat(await p.locator('.dlg').last().innerText()); say(!/Theo dõi lô|serial|TTĐB|Kiểm tra chất lượng|cung ứng/i.test(t) && /SL đặt tối thiểu/.test(t) && /Tồn tối thiểu/.test(t), 'mặt hàng: ẩn ô của phân hệ tắt'); await shot('mat-hang'); await p.keyboard.press('Escape');
    await open('gl/period-end'); t = (await p.locator('.pe-title').allInnerTexts()).join(' · '); say(!/giá thành|chiết khấu/i.test(t) && /Khấu hao/i.test(t), 'cuối kỳ: không có bước giá thành'); await shot('cuoi-ky');
    await open('sys/companies'); await p.locator('.toolbar .btn-primary').first().click(); await p.waitForTimeout(900);
    const dlg = p.locator('.dlg').last(); say(/Phân hệ sử dụng/.test(flat(await dlg.innerText())), 'thêm đơn vị: có ô chọn gói'); await shot('don-vi');
  } catch (e) { say(false, e.message); }
  await browser.close();
  say(errs.length === 0, 'không lỗi trang: ' + errs.slice(0, 6).join(' | '));
  process.exit(ok ? 0 : 1);
})();
