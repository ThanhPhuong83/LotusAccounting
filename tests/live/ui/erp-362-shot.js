// OPC UA đăng nhập bằng chứng thư người dùng (297): khung chứng thư của bộ thu có chứng thư người dùng tự tạo (dấu vân tay, hạn), lỗi máy chủ từ chối,
// hộp Gắn máy: ô Đăng nhập máy chủ, Chứng thư lấy từ (bộ thu tự tạo / tệp PFX), đường dẫn tệp, biến môi trường chứa mật khẩu; sửa máy giữ cấu hình.
// Chạy trong lúc `python tests/live/t352.py run ui` còn đợi Enter (đơn vị T352). Tham số: "<company_id>" <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 1000 } })).newPage();
    p.on('pageerror', (e) => errs.push(e.message)); p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    const shot = (n) => dir && p.screenshot({ path: `${dir}/362-${n}.png`, fullPage: true });
    const id = (x) => p.locator(`[data-testid="${x}"]`);
    const dlg = () => p.locator('.dlg').last();
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/costing/shopfloor'); await p.reload(); await p.waitForTimeout(2500);
    await id('sf-grp-conn').click(); await id('sf-tab-machines').click(); await p.waitForTimeout(2000);
    await p.locator('.dg-row, tbody tr', { hasText: 'Máy tính chuyền dập' }).first().click(); await p.waitForTimeout(800);
    const uc = flat(await id('sf-gw-usercert').innerText());
    say(/Chứng thư người dùng OPC UA \(bộ thu tự tạo\): .*ScarletSails Gateway User.*dấu vân tay [0-9A-F]{40}.*hạn \d\d\/\d\d\/20\d\d/.test(uc), 'bộ thu: chứng thư người dùng tự tạo, dấu vân tay, hạn');
    const b = flat(await p.locator('body').innerText());
    say(/không nhận đăng nhập ẩn danh/.test(b) && /Không thấy tệp chứng thư người dùng/.test(b), 'lỗi bộ thu báo: ẩn danh bị từ chối, thiếu tệp PFX'); await shot('bo-thu');
    await p.locator('.dg-row, tbody tr', { hasText: 'TB' }).filter({ hasText: 'OPC UA' }).first().dblclick(); await p.waitForTimeout(1000);
    say((await id('sf-ml-auth').inputValue()) === 'certificate' && (await id('sf-ml-certsrc').inputValue()) === 'file' && /opcua-user\.pfx$/.test(await id('sf-ml-certfile').inputValue()), 'sửa máy TB: chứng thư từ tệp PFX, đường dẫn');
    say(/Biến môi trường chứa mật khẩu tệp/.test(flat(await dlg().innerText())) && !/Mk-352/.test(await dlg().innerHTML()), 'ô tên biến môi trường; không có mật khẩu'); await shot('tep-pfx');
    await id('sf-ml-certsrc').selectOption('auto'); await p.waitForTimeout(300);
    say(await id('sf-ml-certfile').count() === 0, 'bộ thu tự tạo: ẩn ô đường dẫn tệp');
    await id('sf-ml-auth').selectOption('username'); await p.waitForTimeout(300);
    say(/Tên đăng nhập/.test(flat(await dlg().innerText())) && await id('sf-ml-certsrc').count() === 0, 'tên, mật khẩu: hiện ô tên đăng nhập, ẩn ô chứng thư'); await shot('ten-mat-khau');
    await dlg().getByRole('button', { name: 'Huỷ', exact: true }).last().click();
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
