// Ảnh nhập sao kê XML ISO 20022 camt.053 (C2): màn Đối chiếu ngân hàng — tài khoản VCB, nhập tệp camt.053 ngày 03/03 qua nút "Nhập sao kê"
// (thông báo "từ tệp XML camt.053"), sao kê 01/03 – 02/03 đã nhập (giao dịch chuyển lương đã tách theo người nhận), tài khoản chưa có sao kê; giao diện tối.
// Chạy t095.py run trước (đơn vị thử T095, để nguyên dữ liệu), xong chạy t095.py clean. Tham số: <tên ảnh> <id đơn vị>.
const fs = require('fs');
const path = require('path');
const { chromium } = require('playwright');
(async () => {
  const name = process.argv[2] || 'camt053';
  const cid = Number(process.argv[3]);
  const xml = '<?xml version="1.0" encoding="UTF-8"?><Document xmlns="urn:iso:std:iso:20022:tech:xsd:camt.053.001.08"><BkToCstmrStmt>'
    + '<GrpHdr><MsgId>UI098</MsgId></GrpHdr><Stmt><Id>S0303</Id><Acct><Id><Othr><Id>0011000999888</Id></Othr></Id><Ccy>VND</Ccy></Acct>'
    + '<Bal><Tp><CdOrPrtry><Cd>OPBD</Cd></CdOrPrtry></Tp><Amt Ccy="VND">104989000</Amt><CdtDbtInd>CRDT</CdtDbtInd><Dt><Dt>2026-03-03</Dt></Dt></Bal>'
    + '<Bal><Tp><CdOrPrtry><Cd>CLBD</Cd></CdOrPrtry></Tp><Amt Ccy="VND">107989000</Amt><CdtDbtInd>CRDT</CdtDbtInd><Dt><Dt>2026-03-03</Dt></Dt></Bal>'
    + '<Ntry><Amt Ccy="VND">3000000</Amt><CdtDbtInd>CRDT</CdtDbtInd><Sts><Cd>BOOK</Cd></Sts><BookgDt><Dt>2026-03-03</Dt></BookgDt><AcctSvcrRef>FT2606200</AcctSvcrRef>'
    + '<NtryDtls><TxDtls><RltdPties><Dbtr><Pty><Nm>CONG TY A</Nm></Pty></Dbtr></RltdPties><RmtInf><Ustrd>TRA TIEN HD 0000130</Ustrd></RmtInf></TxDtls></NtryDtls></Ntry>'
    + '</Stmt></BkToCstmrStmt></Document>';
  const file = path.join(__dirname, 'erp', `${name}-VCB_0303.xml`);
  fs.mkdirSync(path.dirname(file), { recursive: true });
  fs.writeFileSync(file, xml);

  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1600, height: 900 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);
  const pickBank = async (no) => {
    const inp = p.locator('.toolbar .tb-field input').first();
    await inp.click(); await inp.fill(no); await p.waitForTimeout(400); await p.keyboard.press('Enter'); await p.waitForTimeout(1800);
  };
  const shot = async (n) => p.screenshot({ path: `erp/${name}-${n}.png` });
  await p.goto(E + '/#/'); await p.waitForTimeout(300);
  await p.goto(E + '/#/cash/bank-reconcile'); await p.waitForTimeout(2000);

  // 1) VCB: nhập tệp camt.053 qua nút Nhập sao kê.
  await pickBank('0011000999888');
  await p.locator('input[type=file]').setInputFiles(file); await p.waitForTimeout(1500);
  console.log('toasts:', (await p.locator('.toast').allInnerTexts()).join(' | '));
  await shot('1-import');
  // 2) Sao kê 01/03 – 02/03.
  const sel = p.locator('select').filter({ hasText: '01/03/2026' }).first();
  const opt = await sel.locator('option', { hasText: '01/03/2026' }).first().getAttribute('value');
  await sel.selectOption(opt); await p.waitForTimeout(2000);
  await shot('2-statement');
  // 3) Tài khoản chưa có sao kê: hướng dẫn định dạng.
  await pickBank('0011000777');
  await shot('3-empty');
  // 4) Giao diện tối.
  await p.evaluate(() => localStorage.setItem('erp-theme', 'dark'));
  await p.reload(); await p.waitForTimeout(1500);
  await pickBank('0011000999888');
  const sel2 = p.locator('select').filter({ hasText: '01/03/2026' }).first();
  await sel2.selectOption(await sel2.locator('option', { hasText: '01/03/2026' }).first().getAttribute('value')); await p.waitForTimeout(2000);
  await shot('4-dark');
  await p.evaluate(() => localStorage.setItem('erp-theme', 'light'));
  fs.unlinkSync(file);
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
