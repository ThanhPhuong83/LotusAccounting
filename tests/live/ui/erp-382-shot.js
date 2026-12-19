// Kiểm tra màn giám sát bán hàng hiện trường (311) — sau `python tests/live/t382.py run`, trước clean. Tham số: <company_id>.
// Văn phòng: Thiết lập (tiêu chí ghé cùng, hàng trọng điểm), Giám sát (bản đồ, ghé cùng), Chỉ số (theo nhân viên / khu vực, chỉ tiêu, hàng trọng điểm),
// Khảo sát (mẫu, kết quả), Ghé thăm (đề nghị trả hàng). Điện thoại (t382nv2): vào KH3, trả lời khảo sát S2, đề nghị trả hàng, lịch sử.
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
    await p.goto(E + (user === 'admin' ? '' : '/#/ban'));
    await p.waitForTimeout(800);
    if (await p.locator('input[autocomplete=username]').count()) {
      await p.fill('input[autocomplete=username]', user); await p.fill('input[type=password]', pass); await p.keyboard.press('Enter');
      await p.waitForTimeout(1500);
    }
    await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.reload(); await p.waitForTimeout(1500);
  };

  // ---------------- văn phòng
  const p = await browser.newPage({ viewport: { width: 1500, height: 950 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
  p.on('dialog', (d) => d.accept());
  await login(p, 'admin', 'Admin@123');
  await p.goto(E + '/#/sales/dms-setup'); await p.waitForTimeout(1500);
  await p.locator('[data-testid=dms-tab-coach]').click(); await p.waitForTimeout(1200);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('Chào hỏi'), 'thiết lập: tiêu chí ghé cùng');
  await p.screenshot({ path: 'erp/erp-dms-criteria.png' });
  await p.locator('[data-testid=dms-tab-focus]').click(); await p.waitForTimeout(1200);
  say(flat(await p.locator('[data-testid=dms-focus-list]').innerText()).includes('A'), 'thiết lập: hàng trọng điểm A');
  await p.screenshot({ path: 'erp/erp-dms-focus.png' });

  await p.goto(E + '/#/sales/dms-monitor'); await p.waitForTimeout(2000);
  const mon = flat(await p.locator('.screen, main').first().innerText());
  say(mon.includes('Nhân viên Bắc') && mon.includes('Nhân viên Nam'), 'giám sát: 2 nhân viên trong ngày');
  say(await p.locator('[data-testid^=dms-pin-]').count() === 3, 'bản đồ: chấm 3 điểm bán');
  await p.locator('[data-testid=dms-pin-KH3]').click(); await p.waitForTimeout(500);
  say(flat(await p.locator('[data-testid=dms-m-point]').innerText()).includes('Cửa hàng Mai'), 'bấm chấm KH3: thẻ điểm bán');
  await p.screenshot({ path: 'erp/erp-dms-monitor.png' });
  await p.locator('[data-testid=dms-tab-coach]').click(); await p.waitForTimeout(1200);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('Nhân viên Bắc'), 'ghé cùng: phiếu của Nhân viên Bắc');
  await p.screenshot({ path: 'erp/erp-dms-coachings.png' });
  await p.locator('.dg-table').first().locator('text=Nhân viên Bắc').first().dblclick(); await p.waitForTimeout(1500);
  say(await p.locator('[data-testid=dms-coach-scores]').count() === 1, 'phiếu ghé cùng: bảng điểm theo tiêu chí');
  await p.screenshot({ path: 'erp/erp-dms-coaching.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);

  await p.goto(E + '/#/sales/dms-kpi'); await p.waitForTimeout(2000);
  say(flat(await p.locator('[data-testid=dms-k-total]').innerText()).length > 0, 'chỉ số: dòng cộng');
  await p.screenshot({ path: 'erp/erp-dms-kpi.png' });
  await p.locator('[data-testid=dms-k-by-area]').click(); await p.waitForTimeout(1500);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('Hà Nội'), 'chỉ số theo khu vực: Hà Nội');
  await p.locator('[data-testid=dms-tab-targets]').click(); await p.waitForTimeout(1500);
  const tg = flat(await p.locator('[data-testid=dms-targets]').innerText());
  say(tg.includes('Nhân viên Bắc') && tg.includes('1.000.000'), 'chỉ tiêu tháng: Nhân viên Bắc, chỉ tiêu doanh số 1.000.000');
  await p.screenshot({ path: 'erp/erp-dms-targets.png' });
  await p.locator('[data-testid=dms-tab-focus]').click(); await p.waitForTimeout(1500);
  say(flat(await p.locator('[data-testid=dms-f-total]').innerText()).includes('3'), 'độ phủ hàng trọng điểm: trên 3 điểm');
  await p.screenshot({ path: 'erp/erp-dms-focus-cov.png' });

  await p.goto(E + '/#/sales/dms-surveys'); await p.waitForTimeout(1500);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('S1'), 'mẫu khảo sát: S1, S2');
  await p.screenshot({ path: 'erp/erp-dms-surveys.png' });
  await p.locator('.dg-table').first().locator('text=S1').first().dblclick(); await p.waitForTimeout(1500);
  say(await p.locator('[data-testid=dms-q-kind-0]').isDisabled(), 'soạn khảo sát: câu đã có trả lời không đổi loại');
  await p.screenshot({ path: 'erp/erp-dms-survey.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);
  await p.locator('[data-testid=dms-tab-results]').click(); await p.waitForTimeout(1500);
  await p.locator('#dms-r-survey').click(); await p.waitForTimeout(300);
  await p.keyboard.type('S1'); await p.waitForTimeout(300); await p.keyboard.press('Enter'); await p.waitForTimeout(1500);
  say(flat(await p.locator('[data-testid=dms-r-summary]').innerText()).includes('12.000'), 'kết quả khảo sát: giá trung bình 12.000');
  await p.screenshot({ path: 'erp/erp-dms-survey-results.png', fullPage: true });

  await p.goto(E + '/#/sales/dms-visits'); await p.waitForTimeout(1500);
  await p.locator('.dg-table').first().locator('text=Tạp hoá Hồng').first().dblclick(); await p.waitForTimeout(1500);
  say(await p.locator('[data-testid=dms-visit-returns]').count() === 1, 'chi tiết lần ghé: khảo sát và đề nghị trả');
  await p.screenshot({ path: 'erp/erp-dms-visit-detail2.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);
  await p.locator('[data-testid=dms-tab-returns]').click(); await p.waitForTimeout(1000);
  await p.selectOption('[data-testid=dms-ret-status]', ''); await p.waitForTimeout(1200);
  const rt = flat(await p.locator('.dg-table').first().innerText());
  say(rt.includes('Phiếu đã bị xoá') && rt.includes('Từ chối'), 'đề nghị trả: phiếu đã bị xoá (gắn lại được), từ chối');
  await p.screenshot({ path: 'erp/erp-dms-returns.png' });
  await p.locator('.dg-table').first().locator('text=Phiếu đã bị xoá').first().dblclick(); await p.waitForTimeout(1500);
  say(flat(await p.locator('[data-testid=dms-ret-lines]').innerText()).includes('L01'), 'hộp đề nghị: dòng hàng có lô L01');
  say(await p.locator('[data-testid=dms-ret-link]').count() === 1, 'phiếu đã bị xoá: gắn lại được');
  await p.screenshot({ path: 'erp/erp-dms-return.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);

  // ---------------- điện thoại
  const ctx = await browser.newContext({ viewport: { width: 400, height: 840 }, geolocation: { latitude: 10.7769, longitude: 106.7009 }, permissions: ['geolocation'] });
  const m = await ctx.newPage();
  m.on('pageerror', (e) => errs.push('ban pageerror: ' + e.message));
  m.on('response', (r) => { if (r.status() >= 400) errs.push('ban ' + r.status() + ' ' + r.url()); });
  m.on('dialog', (d) => d.accept());
  await login(m, 't382nv2', 'T382@pass1x');
  await m.waitForSelector('[data-testid=bn-today-stats]', { timeout: 8000 });
  await m.locator('[data-testid=bn-nav-outlets]').click(); await m.waitForTimeout(1200);
  await m.locator('[data-testid=bn-outlet-KH3]').click(); await m.waitForTimeout(1500);
  await m.locator('[data-testid=bn-checkin]').click(); await m.waitForTimeout(2500);
  say(await m.locator('[data-testid=bn-visit]').count() === 1, 'vào điểm KH3');
  say((await m.locator('[data-testid=bn-p-survey]').innerText()).includes('(1)'), 'nút khảo sát: 1 khảo sát áp cho điểm');
  await m.locator('[data-testid=bn-p-survey]').click(); await m.waitForTimeout(600);
  await m.locator('[data-testid=bn-survey-send]').click(); await m.waitForTimeout(800);
  say(flat(await m.locator('body').innerText()).includes('Chưa trả lời'), 'khảo sát: chưa trả lời câu bắt buộc thì không gửi');
  await m.fill('[data-testid=bn-q-num-0]', '6');
  await m.screenshot({ path: 'erp/erp-ban-survey.png', fullPage: true });
  await m.locator('[data-testid=bn-survey-send]').click(); await m.waitForTimeout(1500);
  say(flat(await m.locator('body').innerText()).includes('Đã gửi khảo sát'), 'gửi khảo sát');
  await m.locator('[data-testid=bn-p-return]').click(); await m.waitForTimeout(600);
  await m.fill('[data-testid=bn-ret-pick]', 'A'); await m.waitForTimeout(300);
  await m.locator('[data-testid=bn-ret-pick-A]').click(); await m.waitForTimeout(300);
  await m.fill('[data-testid=bn-ret-qty-A]', '2');
  await m.fill('[data-testid=bn-ret-lot-A]', 'L09');
  await m.fill('[data-testid=bn-ret-reason-A]', 'Móp hộp');
  await m.screenshot({ path: 'erp/erp-ban-return.png', fullPage: true });
  await m.locator('[data-testid=bn-ret-send]').click(); await m.waitForTimeout(1500);
  say((await m.locator('[data-testid=bn-p-return]').innerText()).includes('(1)'), 'đề nghị trả hàng đã gửi');
  await m.selectOption('[data-testid=bn-reason]', { label: 'Đóng cửa' });
  await m.locator('[data-testid=bn-checkout]').click(); await m.waitForTimeout(2000);
  say(await m.locator('[data-testid=bn-visit]').count() === 0, 'ra điểm (không đặt hàng: chọn lý do)');
  await m.locator('[data-testid=bn-nav-history]').click(); await m.waitForTimeout(1500);
  say(flat(await m.locator('[data-testid=bn-history]').innerText()).includes('Chờ xử lý'), 'lịch sử: đề nghị trả chờ xử lý');
  await m.screenshot({ path: 'erp/erp-ban-history2.png', fullPage: true });

  const real = errs.filter((e) => !e.includes('/auth/') && !/ 40[09] .*\/(survey)$/.test(e));
  say(real.length === 0, 'không lỗi trang / API: ' + real.join(' | '));
  await browser.close();
  console.log(ok ? '\nKẾT QUẢ: 0 BAD' : '\nKẾT QUẢ: CÓ BAD');
})();
