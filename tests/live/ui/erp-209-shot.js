// Kiểm tra công đoạn & năng lực (sau `python tests/live/t209.py run`, trước clean): công việc theo trung tâm (chưa xong / quá hạn, hộp báo cáo công đoạn),
// bảng tải theo ngày / tuần (quá hạn dồn ngày đầu, công đoạn gây tải, lệnh dự kiến MRP), trung tâm công việc (lịch năng lực, máy TSCĐ), quy trình công nghệ
// (thời gian sản xuất, giá định mức), lệnh sản xuất: tab công đoạn / báo cáo công đoạn, báo hoàn thành tay bị khoá khi mọi dòng có công đoạn.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-209';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const ctx = await browser.newContext({ viewport: { width: 1600, height: 1000 } });
  const p = await ctx.newPage();
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  const flat = (s) => s.replace(/\s+/g, ' ');
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);
  const rows = p.locator('.dg-table tbody tr');
  const closeDlg = async (d) => { await d.locator('.dlg-foot button', { hasText: /^(Đóng|Huỷ)$/ }).first().click(); await p.waitForTimeout(400); };
  const tab = async (t) => { await p.locator('[data-testid="op-tabs"] button', { hasText: t }).click(); await p.waitForTimeout(1200); };

  // 1) Công việc theo trung tâm.
  await p.goto(E + '/#/costing/operations'); await p.waitForTimeout(2000);
  let txt = (await rows.allInnerTexts()).map(flat);
  say(txt.length >= 2 && txt.every((t) => t.includes('LSX2603-003')), `chưa xong: công đoạn của LSX2603-003 (${txt.join(' | ')})`);
  await p.locator('[data-testid="op-state"] button', { hasText: 'Quá hạn' }).click(); await p.waitForTimeout(1200);
  txt = (await rows.allInnerTexts()).map(flat);
  say(txt.length === 2, `quá hạn: 2 công đoạn (${txt.join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-jobs.png` });
  await rows.first().click(); await p.waitForTimeout(300);
  await p.locator('[data-testid="op-report"]').click(); await p.waitForTimeout(1000);
  let d = p.locator('.dlg').last();
  say(await d.locator('[data-testid="op-rp-info"]').count() === 1 && await d.locator('[data-testid="op-rp-save"]').count() === 1, 'hộp báo cáo công đoạn: thông tin + lưu');
  await p.screenshot({ path: `erp/${name}-report.png` });
  await closeDlg(d);

  // 2) Tải năng lực.
  await tab('Tải năng lực');
  const cap = flat(await p.locator('[data-testid="cap-table"]').innerText());
  say(cap.includes('CAT') && cap.includes('MAY'), `bảng tải: CAT / MAY (${cap.slice(0, 200)})`);
  const c0 = flat(await p.locator('[data-testid="cap-CAT-0"]').innerText());
  say(c0.startsWith('22'), `CAT ngày đầu: quá hạn 22 giờ dồn vào (${c0})`);
  await p.locator('[data-testid="cap-CAT-0"]').click(); await p.waitForTimeout(1200);
  txt = (await p.locator('.dg-table').last().locator('tbody tr').allInnerTexts()).map(flat);
  say(txt.length === 1 && txt[0].includes('LSX2603-003') && txt[0].includes('Quá hạn'), `công đoạn gây tải ngày đầu (${txt.join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-capacity.png` });
  await p.locator('[data-testid="cap-bucket"] button', { hasText: 'Theo tuần' }).click(); await p.waitForTimeout(800);
  await p.locator('[data-testid="cap-planned"]').check(); await p.waitForTimeout(1500);
  const capw = flat(await p.locator('[data-testid="cap-table"]').innerText());
  say(capw.includes('–'), `theo tuần + lệnh dự kiến (${capw.slice(0, 200)})`);
  await p.screenshot({ path: `erp/${name}-capacity-week.png` });

  // 3) Trung tâm công việc.
  await tab('Trung tâm công việc');
  txt = (await rows.allInnerTexts()).map(flat);
  say(txt.length === 2 && txt.some((t) => t.includes('CAT')) && txt.some((t) => t.includes('MAY')), `trung tâm: CAT, MAY (${txt.join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-centers.png` });
  await rows.filter({ hasText: 'CAT' }).first().dblclick(); await p.waitForTimeout(1500);
  d = p.locator('.dlg').last();
  say(await d.locator('[data-testid="wc-days"]').count() === 1 && await d.locator('[data-testid="wc-cal"]').count() === 1, 'sửa trung tâm: ngày làm việc + lịch năng lực');
  say(flat(await d.locator('[data-testid="wc-assets"]').innerText()).length > 0, 'trung tâm CAT: có máy TSCĐ gắn');
  await p.screenshot({ path: `erp/${name}-center.png` });
  await closeDlg(d);

  // 4) Quy trình công nghệ.
  await tab('Quy trình công nghệ');
  txt = (await rows.allInnerTexts()).map(flat);
  say(txt.some((t) => t.includes('SP1')), `quy trình: SP1 (${txt.join(' | ')})`);
  await rows.filter({ hasText: 'SP1' }).first().dblclick(); await p.waitForTimeout(1500);
  d = p.locator('.dlg').last();
  say(await d.locator('[data-testid="rt-ops"] tbody tr').count() >= 2, 'quy trình SP1: ≥ 2 công đoạn');
  await d.locator('[data-testid="rt-lead"]').click(); await p.waitForTimeout(1200);
  say(await d.locator('[data-testid="rt-lead-result"]').count() === 1, 'thời gian sản xuất: có kết quả');
  await d.locator('[data-testid="rt-std"]').click(); await p.waitForTimeout(1200);
  say(await d.locator('[data-testid="rt-std-result"]').count() === 1, 'giá định mức từ quy trình: có kết quả');
  await p.screenshot({ path: `erp/${name}-routing.png` });
  await closeDlg(d);

  // 5) Lệnh sản xuất: tab công đoạn / báo cáo công đoạn.
  await p.goto(E + '/#/costing/production-orders'); await p.waitForTimeout(2000);
  await rows.filter({ hasText: 'LSX2603-003' }).first().click(); await p.waitForTimeout(1500);
  const ops = flat(await p.locator('[data-testid="po-tab-ops"]').innerText());
  say(ops.includes('(2)'), `LSX2603-003: tab công đoạn (${ops})`);
  await p.locator('[data-testid="po-tab-ops"]').click(); await p.waitForTimeout(800);
  txt = (await p.locator('.dg-table').last().locator('tbody tr').allInnerTexts()).map(flat);
  say(txt.length === 2, `công đoạn của lệnh: 2 dòng (${txt.join(' | ')})`);
  say(await p.locator('[data-testid="po-op-edit"]').count() === 1, 'lệnh đang thực hiện: sửa công đoạn');
  await p.screenshot({ path: `erp/${name}-po-ops.png` });
  await p.locator('[data-testid="po-op-edit"]').click(); await p.waitForTimeout(1200);
  d = p.locator('.dlg').last();
  say(await d.locator('[data-testid="op-ed-save"]').count() === 1, 'hộp sửa công đoạn lệnh');
  await p.screenshot({ path: `erp/${name}-po-ops-edit.png` });
  await closeDlg(d);
  await rows.filter({ hasText: 'LSX2603-001' }).first().click(); await p.waitForTimeout(1500);
  const rp = flat(await p.locator('[data-testid="po-tab-opreports"]').innerText());
  say(!rp.includes('(0)'), `LSX2603-001: có báo cáo công đoạn (${rp})`);
  await p.locator('[data-testid="po-tab-opreports"]').click(); await p.waitForTimeout(800);
  txt = (await p.locator('.dg-table').last().locator('tbody tr').allInnerTexts()).map(flat);
  say(txt.length >= 2, `báo cáo công đoạn: ${txt.length} dòng (${txt.join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-po-reports.png` });

  const bad = errs.filter((e) => !e.includes('favicon'));
  say(bad.length === 0, `không lỗi trang / API (${bad.join(' ; ')})`);
  console.log(ok ? 'UI OK' : 'UI FAIL');
  await browser.close();
  process.exit(ok ? 0 : 1);
})();
