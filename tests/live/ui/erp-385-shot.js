// Kiểm tra nhà phân phối (314) — sau `python tests/live/t385.py run`, trước clean. Tham số: <company_id>.
// Văn phòng (admin): màn Nhà phân phối (NPP2 khu vực Quận 1), lập bảng đối chiếu tháng trước (thưởng trưng bày KH1 50.000) → quyết toán trừ trên hoá đơn B 5 của NPP2 → huỷ, xoá;
// cổng nhà phân phối chọn NPP2: đơn KH1 đã xác nhận → giao A 10 → huỷ giao. Người của nhà phân phối (t385npp2, chỉ quyền dms.npp): menu chỉ cổng, nhận hàng hoá đơn B 5,
// kiểm kê, gợi ý → đặt hàng đơn vị.
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const E = process.env.ERP_WEB ?? 'http://localhost:5180';
  const flat = (s) => s.replace(/\s+/g, ' ');
  const login = async (p, user, pass) => {
    await p.goto(E); await p.waitForTimeout(800);
    if (await p.locator('input[autocomplete=username]').count()) {
      await p.fill('input[autocomplete=username]', user); await p.fill('input[type=password]', pass); await p.keyboard.press('Enter');
      await p.waitForTimeout(1500);
    }
    await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.reload(); await p.waitForTimeout(1500);
  };
  const pick = async (p, sel, text) => { await p.locator(sel).click(); await p.keyboard.type(text); await p.waitForTimeout(500); await p.keyboard.press('Enter'); await p.waitForTimeout(400); };
  const watch = (p, tag) => {
    p.on('pageerror', (e) => errs.push(tag + 'pageerror: ' + e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(tag + r.status() + ' ' + r.url()); });
    p.on('dialog', (d) => d.accept());
  };
  const agree = async (p) => { await p.waitForTimeout(300); await p.locator('button:has-text("Đồng ý")').last().click(); await p.waitForTimeout(1500); };

  // ---------------- văn phòng: nhà phân phối
  const p = await browser.newPage({ viewport: { width: 1500, height: 950 } });
  watch(p, '');
  await login(p, 'admin', 'Admin@123');
  await p.goto(E + '/#/sales/dms-distributors'); await p.waitForTimeout(1800);
  const g1 = flat(await p.locator('.dg-table').first().innerText());
  say(g1.includes('Nhà phân phối Hà Nội') && g1.includes('Nhà phân phối Quận 1'), 'thẻ Nhà phân phối: NPP1, NPP2');
  await p.screenshot({ path: 'erp/erp-dms-distributors.png' });
  await p.locator('.dg-table').first().locator('text=Nhà phân phối Quận 1').first().dblclick(); await p.waitForTimeout(1200);
  const dlg = flat(await p.locator('.dlg').last().innerText());
  say(dlg.includes('Quận 1') && dlg.includes('t385npp2'), 'hộp nhà phân phối: khu vực Quận 1, người t385npp2');
  await p.screenshot({ path: 'erp/erp-dms-distributor-edit.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);

  // ---------------- quyết toán hỗ trợ
  await p.locator('[data-testid=npp-tab-settle]').click(); await p.waitForTimeout(1200);
  await p.locator('[data-testid=npp-st-new]').click(); await p.waitForTimeout(800);
  await pick(p, '#npp-st-new-dist', 'NPP2');
  await p.locator('[data-testid=npp-st-save]').click(); await p.waitForTimeout(1800);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('50.000'), 'lập bảng đối chiếu tháng trước: thưởng trưng bày 50.000');
  await p.locator('.dg-table').first().locator('text=Nhà phân phối Quận 1').first().dblclick(); await p.waitForTimeout(1800);
  say(flat(await p.locator('[data-testid=npp-sd-lines]').innerText()).includes('Thưởng trưng bày'), 'chi tiết: dòng thưởng trưng bày');
  const invOpts = await p.locator('[data-testid=npp-sd-inv] option').count();
  say(invOpts >= 2, `có hoá đơn của NPP2 để trừ (${invOpts - 1})`);
  await pick(p, '#npp-sd-account', '521');
  await p.screenshot({ path: 'erp/erp-dms-npp-settle.png' });
  await p.locator('[data-testid=npp-sd-settle]').click(); await p.waitForTimeout(2000);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('Đã quyết toán'), 'quyết toán: trừ trên hoá đơn');
  await p.locator('.dg-table').first().locator('text=Đã quyết toán').first().dblclick(); await p.waitForTimeout(1500);
  await p.screenshot({ path: 'erp/erp-dms-npp-settle-done.png' });
  await p.locator('[data-testid=npp-sd-undo]').click(); await agree(p);
  await p.locator('.dg-table').first().locator('text=Nháp').first().dblclick(); await p.waitForTimeout(1200);
  await p.locator('[data-testid=npp-sd-delete]').click(); await agree(p);
  say(!flat(await p.locator('.dg-table').first().innerText()).includes('Nhà phân phối Quận 1'), 'huỷ quyết toán, xoá bảng đối chiếu');

  // ---------------- cổng nhà phân phối (văn phòng)
  await p.goto(E + '/#/sales/dms-npp'); await p.waitForTimeout(1800);
  await pick(p, '#npp-portal-dist', 'NPP2'); await p.waitForTimeout(800);
  await p.selectOption('[data-testid=npp-o-status]', ''); await p.waitForTimeout(1200);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('Tạp hoá Hồng'), 'cổng NPP2: đơn KH1');
  await p.screenshot({ path: 'erp/erp-dms-npp-orders.png' });
  await p.locator('.dg-table').first().locator('text=Tạp hoá Hồng').first().dblclick(); await p.waitForTimeout(1500);
  say(await p.inputValue('[data-testid=npp-od-dq-A]') === '12', 'SL giao mặc định bằng số đặt (A 12)');
  await p.fill('[data-testid=npp-od-dq-A]', '10');
  await p.fill('[data-testid=npp-od-inv]', '0000456');
  await p.screenshot({ path: 'erp/erp-dms-npp-order.png' });
  await p.locator('[data-testid=npp-od-deliver]').click(); await p.waitForTimeout(1800);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('Đã giao'), 'giao đơn: Đã giao');
  await p.locator('.dg-table').first().locator('text=Đã giao').first().dblclick(); await p.waitForTimeout(1200);
  await p.locator('[data-testid=npp-od-undeliver]').click(); await agree(p);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('Đã xác nhận'), 'huỷ giao: về Đã xác nhận');

  // ---------------- màn Ghé thăm: đơn gửi nhà phân phối
  await p.goto(E + '/#/sales/dms-visits'); await p.waitForTimeout(1800);
  await p.locator('.dg-table').first().locator('text=Tạp hoá Hồng').last().click(); await p.waitForTimeout(300);
  await p.locator('[data-testid=dms-visit-open]').click(); await p.waitForTimeout(1500);
  say(flat(await p.locator('.dlg').last().innerText()).includes('gửi nhà phân phối Nhà phân phối Quận 1'), 'chi tiết lần ghé: đơn gửi nhà phân phối');
  await p.screenshot({ path: 'erp/erp-dms-visit-npp.png' });
  await p.locator('[data-testid=dms-visit-order]').click(); await p.waitForTimeout(2000);
  say(p.url().includes('sales/dms-npp') && (await p.inputValue('#npp-portal-dist')).includes('Quận 1'), 'bấm số đơn: mở cổng của NPP Quận 1');

  // ---------------- báo cáo bán vào / bán ra
  await p.goto(E + '/#/sales/dms-npp-report'); await p.waitForTimeout(1800);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('Nhà phân phối Quận 1'), 'báo cáo bán vào / bán ra: theo nhà phân phối');
  await p.screenshot({ path: 'erp/erp-dms-npp-report.png' });
  await p.locator('.dg-table').first().locator('text=Nhà phân phối Quận 1').first().dblclick(); await p.waitForTimeout(1500);
  say(await p.inputValue('[data-testid=npp-rp-by]') === 'item' && flat(await p.locator('.dg-table').first().innerText()).includes('Sữa hộp A'), 'nhấp đúp: theo mặt hàng của NPP Quận 1');
  await p.screenshot({ path: 'erp/erp-dms-npp-report-items.png' });

  // ---------------- người của nhà phân phối (chỉ dms.npp)
  const ctx = await browser.newContext({ viewport: { width: 1400, height: 900 } });
  const n = await ctx.newPage();
  watch(n, 'npp ');
  await login(n, 't385npp2', 'T385@pass1x');
  await n.goto(E + '/#/sales/dms-npp'); await n.waitForTimeout(2000);
  say(flat(await n.locator('[data-testid=npp-portal-name]').innerText()).includes('Nhà phân phối Quận 1'), 'người NPP2: cổng của chính nhà phân phối mình');
  const side = flat(await n.locator('aside.side').allInnerTexts().then((x) => x.join(' ')));
  say(side.includes('Cổng nhà phân phối'), 'menu có Cổng nhà phân phối');
  say(!side.includes('Xe bán hàng') && !side.includes('Điểm bán'), 'menu không có màn văn phòng DMS');
  await n.screenshot({ path: 'erp/erp-dms-npp-portal.png' });
  await n.locator('[data-testid=npp-p-receipts]').click(); await n.waitForTimeout(1500);
  const rc = flat(await n.locator('.dg-table').first().innerText());
  say(rc.includes('Hoá đơn mua của đơn vị'), 'nhận hàng: có hoá đơn của đơn vị');
  // hoá đơn chưa xác nhận xếp đầu
  await n.locator('.dg-table').first().locator('tbody tr').first().click(); await n.waitForTimeout(300);
  await n.locator('[data-testid=npp-r-receive]').click(); await n.waitForTimeout(1500);
  await n.screenshot({ path: 'erp/erp-dms-npp-receipts.png' });
  await n.locator('[data-testid=npp-p-stock]').click(); await n.waitForTimeout(1500);
  say(flat(await n.locator('.dg-table').first().innerText()).includes('Bánh B'), 'tồn: có B sau nhận hàng');
  await n.locator('[data-testid=npp-s-count]').click(); await n.waitForTimeout(1200);
  await n.fill('[data-testid=npp-c-qty-B]', '1');
  await n.screenshot({ path: 'erp/erp-dms-npp-count.png' });
  await n.locator('[data-testid=npp-c-save]').click(); await n.waitForTimeout(1500);
  say(flat(await n.locator('[data-testid=npp-counts]').innerText()).includes('B'), 'kiểm kê: ghi chênh lệch B');
  await n.locator('[data-testid=npp-count-del]').click(); await agree(n);
  await n.locator('[data-testid=npp-p-suggest]').click(); await n.waitForTimeout(1500);
  say(await n.locator('[data-testid=npp-suggest] tbody tr').count() >= 1, 'gợi ý đặt hàng: có dòng');
  await n.fill('[data-testid=npp-g-qty-A]', '7');
  await n.screenshot({ path: 'erp/erp-dms-npp-suggest.png' });
  await n.locator('[data-testid=npp-g-order]').click(); await n.waitForTimeout(1800);
  say(errs.filter((e) => e.startsWith('npp ')).length === 0, 'người NPP: không lỗi khi đặt hàng / xem');

  console.log(errs.length ? 'LỖI:\n' + errs.join('\n') : 'Không lỗi trang');
  console.log(ok && !errs.length ? '0 BAD' : 'CÓ BAD');
  await browser.close();
})();
