// Quyết toán hải quan nhập - xuất - tồn (290): thẻ mẫu 25 (mã, ĐVT hải quan, gộp mã), mẫu 26 (ghi chú tờ khai tái nhập), theo mặt hàng (tồn đầu kỳ nhập tay, chi tiết chứng từ),
// hộp lập báo cáo chọn loại hình; ô Mã loại hình, Số / Ngày tờ khai trên hoá đơn bán xuất khẩu.
// Chạy trong lúc `python tests/live/t343.py run ui` còn đợi Enter (đơn vị T343). Tham số: "<company_id>|<id báo cáo>|<số hoá đơn xuất khẩu>" <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const [cidText, , hdNo] = process.argv[2].split('|'); const cid = Number(cidText); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    const shot = (n) => dir && p.screenshot({ path: `${dir}/353-${n}.png`, fullPage: true });
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    await p.goto(E + '/#/costing/customs-settlement'); await p.reload(); await p.waitForTimeout(2500);
    const head = flat(await id('cs-head').innerText());
    say(/Mã hải quan: 01PJ/.test(head) && /Loại hình: Sản xuất xuất khẩu/.test(head), 'phần đầu: mã hải quan 01PJ, loại hình sản xuất xuất khẩu');
    const f25 = flat(await id('cs-form25').innerText());
    say(/NPL01 Vải dệt thoi 100% cotton Yard/.test(f25) && /\(25\.11\.3\) Xuất sản xuất/.test(f25), 'mẫu 25: mã, tên, ĐVT khai hải quan; cột theo chỉ tiêu');
    say(/vừa nhập khẩu vừa mua trong nước/.test(flat((await p.locator('.check-strip').allInnerTexts()).join(' '))), 'dải nhắc vật tư cả hai nguồn');
    await shot('mau25');
    await id('cs-tab-p').click(); await p.waitForTimeout(800);
    const f26 = flat(await id('cs-form26').innerText());
    say(/AO Áo sơ mi Cái/.test(f26) && /Tờ khai tái nhập TKN-A31-1/.test(f26), 'mẫu 26: áo, ghi chú tờ khai tái nhập');
    await shot('mau26');
    await id('cs-tab-items').click(); await p.waitForTimeout(800);
    const it = flat(await id('cs-items').innerText());
    say(/nhập tay/.test(it) && /70%/.test(it), 'theo mặt hàng: tồn đầu kỳ nhập tay, nút phần nhập khẩu 70%');
    await shot('mat-hang');
    await id('cs-items').locator('tr', { hasText: 'VAI' }).first().dblclick(); await p.waitForTimeout(1500);
    const mv = flat(await id('cs-moves').innerText());
    say(/TKN-E31-1/.test(mv) && /E31/.test(mv) && /25\.11\.1 Tái xuất/.test(mv) && /B13/.test(mv), 'chi tiết dòng vải: tờ khai E31, tái xuất B13');
    await shot('chi-tiet');
    await p.keyboard.press('Escape'); await p.waitForTimeout(400);
    await id('cs-new').click(); await p.waitForTimeout(600);
    say((await id('cs-kind').locator('option').allInnerTexts()).join('|').includes('Gia công'), 'hộp lập báo cáo: chọn loại hình gia công / sản xuất xuất khẩu');
    await shot('lap');
    await p.keyboard.press('Escape'); await p.waitForTimeout(400);

    await p.goto(E + '/#/sales/invoices'); await p.waitForTimeout(2500);
    await p.locator('.dg-row, tbody tr', { hasText: hdNo }).first().dblclick(); await p.waitForTimeout(2500);
    say(await id('te-customs-type').inputValue() === 'E62' && await id('te-customs-no').inputValue() === 'TKX-E62-1', 'hoá đơn bán xuất khẩu: Mã loại hình E62, Số tờ khai');
    await shot('hoa-don');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
