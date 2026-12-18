// Định mức thực tế nộp hải quan: công tắc phân hệ, chọn sản phẩm, sửa dở dang, bảng theo mẫu, khai mã hải quan, xuất Excel, chốt.
// Chạy trong lúc `python tests/live/t321.py run ui` còn đợi Enter (đơn vị T321). Tham số: <company_id> <thư mục ảnh>.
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
    const shot = (n) => dir && p.screenshot({ path: `${dir}/331-${n}.png` });
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/sys/modules'); await p.reload(); await p.waitForTimeout(2500);
    say(await id('mod-customs').isChecked() && /hải quan/.test(flat(await p.locator('.mod-list').first().innerText())), 'Phân hệ sử dụng có công tắc hải quan'); await shot('cong-tac');
    await p.goto(E + '/#/costing/customs-norms'); await p.waitForTimeout(2000);
    let t = flat(await id('cn-products').innerText()); say(/AO — Áo sơ mi/.test(t) && /QUAN/.test(t), 'danh sách sản phẩm: ' + t);
    await id('cn-products').locator('tr', { hasText: 'QUAN' }).click(); await p.waitForTimeout(500);
    t = flat(await id('cn-materials').innerText()); say(/VAI/.test(t) && /ước tính 120/.test(t) && /2,5/.test(t), 'quần: dở dang đã nhập, có số ước tính');
    await id('cn-materials').locator('input').first().fill('110'); await p.keyboard.press('Tab'); await id('cn-wip-save').click(); await p.waitForTimeout(1500);
    t = flat(await id('cn-materials').innerText()); say(/2,25/.test(t), 'sửa dở dang 110: (200 − 110) / 40 = 2,25'); await shot('vat-tu');
    await id('cn-tab-form').click(); await p.waitForTimeout(400); t = flat(await id('cn-form').innerText()); say(/SP-AO/.test(t) && /NPL01/.test(t) && /KXDĐM/.test(t) && /1,6404/.test(t), 'bảng theo mẫu'); await shot('mau');
    await id('cn-tab-codes').click(); await p.waitForTimeout(1200); await p.locator('.dg-table tbody tr', { hasText: 'Chỉ may' }).dblclick(); await p.waitForTimeout(500);
    await id('cn-code').fill('NPL-CHI'); await id('cn-source').selectOption('import'); await shot('ma'); await id('cn-code-ok').click(); await p.waitForTimeout(1200);
    await id('cn-tab-form').click(); await p.waitForTimeout(400); say(/NPL-CHI/.test(flat(await id('cn-form').innerText())), 'đổi mã hải quan: bảng theo mẫu đổi theo');
    const [f] = await Promise.all([p.waitForEvent('download'), id('cn-xlsx').click()]); say(/Dinh-muc-thuc-te-\d{4}/.test(f.suggestedFilename()), 'tải Excel: ' + f.suggestedFilename());
    await id('cn-final').click(); await p.waitForTimeout(400); await p.locator('.dlg').last().getByRole('button', { name: 'Chốt' }).click(); await p.waitForTimeout(1500);
    say(await id('cn-reopen').isVisible() && /Chốt bởi/.test(flat(await p.locator('.toolbar').first().innerText())), 'đã chốt'); await shot('chot');
  } catch (e) { say(false, e.message); }
  await browser.close();
  say(errs.length === 0, 'không lỗi trang: ' + errs.slice(0, 6).join(' | '));
  process.exit(ok ? 0 : 1);
})();
