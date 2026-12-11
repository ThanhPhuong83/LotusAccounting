// Kiểm tra màn Khai thuế (sau `python tests/live/t173.py ui`, trước clean). Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-173';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);

  await p.goto(E + '/#/tax/filings'); await p.waitForTimeout(1200);
  await p.locator('.toolbar label.tb-field', { hasText: 'Năm' }).first().locator('select').selectOption('2026'); await p.waitForTimeout(1000);
  const g = await p.locator('.dg-table').first().innerText();
  say(/01\/GTGT[\s\S]*Quý 3 năm 2026[\s\S]*Lần đầu[\s\S]*Đã nộp[\s\S]*11320261020000123/.test(g), 'danh sách: Q3 lần đầu đã nộp, có mã giao dịch');
  await p.screenshot({ path: `erp/${name}-list.png` });
  await p.locator('.dg-table tbody tr', { hasText: 'Quý 3' }).first().dblclick(); await p.waitForTimeout(1200);
  let d = await p.locator('.dlg').innerText();
  say(d.includes('Số liệu sổ sách hiện khác tờ khai này') && d.includes('Lập tờ khai bổ sung') && d.includes('[43]'), 'tờ khai đã nộp: báo sổ khác, có nút bổ sung');
  await p.screenshot({ path: `erp/${name}-filed.png` });
  await p.locator('.dlg button', { hasText: 'Lập tờ khai bổ sung' }).click(); await p.waitForTimeout(1500);
  d = await p.locator('.dlg').innerText();
  say(d.includes('Bổ sung lần 1') && d.includes('Chênh lệch so với lần khai trước') && /\[43\][^\n]*\n?[\s\S]*1\.000\.000[\s\S]*500\.000/.test(d),
    `bổ sung lần 1: bảng chênh lệch (${d.replace(/\s+/g, ' ').slice(0, 260)})`);
  await p.screenshot({ path: `erp/${name}-supplement.png` });
  await p.locator('.dlg button', { hasText: 'Đánh dấu đã nộp' }).click(); await p.waitForTimeout(300);
  await p.locator('.dlg label.fld', { hasText: 'Mã giao dịch điện tử' }).locator('input').fill('11320261102000456');
  await p.locator('.dlg button', { hasText: 'Xác nhận đã nộp' }).click(); await p.waitForTimeout(1200);
  d = await p.locator('.dlg').innerText();
  say(d.includes('Đã nộp') && d.includes('11320261102000456'), 'bổ sung lần 1 đã nộp');
  await p.locator('.dlg button', { hasText: 'Đóng' }).last().click(); await p.waitForTimeout(500);
  await p.locator('.toolbar button', { hasText: 'Thông tin cơ quan thuế' }).click(); await p.waitForTimeout(800);
  const v = await p.locator('.dlg label.fld', { hasText: 'Mã cơ quan thuế' }).locator('input').inputValue();
  say(v === '10101', 'hộp thông tin cơ quan thuế');
  await p.screenshot({ path: `erp/${name}-settings.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
