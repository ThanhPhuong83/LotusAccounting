import { useEffect, useMemo, useRef, useState } from 'react';
import { AlertTriangle, Download, FilePlus2, Link2, Link2Off, RefreshCw, Trash2, Upload, Wand2 } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Combo, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, download, errorText, get, post, upload } from '../../lib/api';
import { fmtDate, fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';
import { printVoucher } from '../printVoucher';
import { ImportHistoryButton } from '../../components/ImportHistory';

// ================================================================ Đối chiếu ngân hàng theo sao kê (VNĐ, ngoại tệ, vàng — so theo nguyên tệ / khối lượng)

type Bank = { id: number; code: string; account_no: string; bank_name: string; gl_account: string; currency: string; is_active: boolean };
type Stmt = {
  id: number; bank_account_id: number; bank_code: string; currency: string; unit: string | null; from_date: string; to_date: string; lines: number; matched: number;
  unmatched_amount: number; file_name: string | null;
};
type DetailBank = {
  id: number; code: string; account_no: string; bank_name: string; gl_account: string; currency: string; kind: 'vnd' | 'currency' | 'gold'; unit: string | null; decimals: number;
};
type Line = {
  id: number; line_no: number; txn_date: string; description: string | null; reference: string | null; counterparty: string | null; amount: number; balance: number | null;
  voucher_id: number | null; voucher_no: string | null; voucher_type: string | null; match_kind: 'auto' | 'manual' | 'created' | null;
  suggest_account: string | null; suggest_partner_id: number | null; suggest_rate: number | null;
};
type Book = { voucher_id: number; date: string; amount: number; voucher_no: string; description: string | null; partner_name: string | null };
type Detail = {
  id: number; bank: DetailBank; from: string; to: string;
  opening_balance: number | null; closing_balance: number | null; lines: Line[]; book_unmatched: Book[];
  summary: {
    book_balance: number; book_balance_vnd: number; statement_unmatched: number; book_unmatched: number; statement_closing: number | null; difference: number | null;
    matched: number; lines: number;
  };
};

const MATCH: Record<string, string> = { auto: 'Tự khớp', manual: 'Khớp tay', created: 'Đã lập chứng từ' };

export function BankReconScreen() {
  const [banks, setBanks] = useState<Bank[]>([]);
  const [bankId, setBankId] = useState<number | null>(null);
  const [stmts, setStmts] = useState<Stmt[]>([]);
  const [sid, setSid] = useState<number | null>(null);
  const [d, setD] = useState<Detail | null>(null);
  const [loading, setLoading] = useState(false);
  const [selLine, setSelLine] = useState<Line | null>(null);
  const [selBook, setSelBook] = useState<Book | null>(null);
  const [create, setCreate] = useState<Line[] | null>(null);
  const fileRef = useRef<HTMLInputElement>(null);
  const canEdit = can('voucher.edit');

  useEffect(() => {
    get<Bank[]>('/bank-accounts').then((b) => {
      const act = b.filter((x) => x.is_active);
      setBanks(act);
      setBankId((cur) => cur ?? act[0]?.id ?? null);
    }, (e) => toast(errorText(e), 'error'));
  }, []);
  async function loadStmts(keep?: number) {
    if (!bankId) return;
    try {
      const l = await get<Stmt[]>('/bank-statements', { bankAccountId: bankId });
      setStmts(l);
      setSid(keep ?? l[0]?.id ?? null);
      if (!l.length) setD(null);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  useEffect(() => {
    loadStmts();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [bankId]);
  async function load(id = sid) {
    if (!id) return;
    setLoading(true);
    try {
      setD(await get<Detail>(`/bank-statements/${id}`));
      setSelLine(null);
      setSelBook(null);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  useEffect(() => {
    load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [sid]);

  async function onFile(f: File | undefined) {
    if (!f || !bankId) return;
    try {
      const r = await upload<{ id: number; lines: number; matched: number; format: string; warnings: string[] }>(`/bank-statements/import?bankAccountId=${bankId}`, f);
      toast(`Đã nhập ${r.lines} giao dịch${r.format === 'mt940' ? ' từ tệp MT940' : r.format === 'pdf' ? ' từ tệp PDF' : r.format.startsWith('camt') ? ` từ tệp XML ${r.format}` : ''}, tự khớp ${r.matched}.`);
      for (const w of r.warnings ?? []) toast(w, 'info');
      await loadStmts(r.id);
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      if (fileRef.current) fileRef.current.value = '';
    }
  }
  async function act(fn: () => Promise<unknown>, ok: string) {
    try {
      await fn();
      toast(ok);
      await load();
      await loadStmts(sid ?? undefined);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function removeStmt() {
    if (!sid || !(await confirmDialog(<>Xoá sao kê này? Các chứng từ đã lập từ sao kê vẫn giữ nguyên.</>, { danger: true, okText: 'Xoá sao kê' }))) return;
    await act(() => del(`/bank-statements/${sid}`), 'Đã xoá sao kê.');
    setSid(null);
    await loadStmts();
  }

  // Đơn vị số liệu của tài khoản: VNĐ; ngoại tệ theo mã (USD); vàng theo đơn vị khối lượng (chỉ).
  const db = d?.bank;
  const foreign = !!db && db.currency !== 'VND';
  const gold = db?.kind === 'gold';
  const unit = gold ? db?.unit ?? '' : foreign ? db?.currency ?? '' : '';
  const dec = db?.decimals ?? 0;
  const lineCols = useMemo<Column<Line>[]>(() => [
    { key: 'txn_date', title: 'Ngày', type: 'date', width: 90 },
    { key: 'reference', title: 'Số tham chiếu', width: 90 },
    { key: 'description', title: 'Diễn giải trên sao kê', width: 200 },
    { key: 'counterparty', title: 'Đối tác (sao kê)', width: 130 },
    { key: 'in', title: gold ? `Gửi vào (${unit})` : `Tiền vào${unit ? ` (${unit})` : ''}`, type: 'money', decimals: dec, width: 110, total: true, value: (r) => (r.amount > 0 ? r.amount : 0) },
    { key: 'out', title: gold ? `Rút ra (${unit})` : `Tiền ra${unit ? ` (${unit})` : ''}`, type: 'money', decimals: dec, width: 110, total: true, value: (r) => (r.amount < 0 ? -r.amount : 0) },
    { key: 'voucher_no', title: 'Chứng từ trên sổ', width: 120, render: (r) => (r.voucher_no ? <span className="link">{r.voucher_no}</span> : '') },
    { key: 'match_kind', title: 'Tình trạng', width: 120, value: (r) => (r.match_kind ? MATCH[r.match_kind] : 'Chưa khớp'), cellClass: (r) => (r.voucher_id ? undefined : 'text-err') },
  ], [gold, unit, dec]);
  const bookCols = useMemo<Column<Book>[]>(() => [
    { key: 'date', title: 'Ngày', type: 'date', width: 90 },
    { key: 'voucher_no', title: 'Số CT', width: 110, render: (r) => <span className="link">{r.voucher_no}</span> },
    { key: 'partner_name', title: 'Đối tượng', width: 160 },
    { key: 'description', title: 'Diễn giải', width: 200 },
    { key: 'amount', title: `${gold ? 'Khối lượng' : 'Số tiền'}${unit ? ` (${unit})` : ''} (+ vào / − ra)`, type: 'money', decimals: dec, width: 150, total: true },
  ], [gold, unit, dec]);
  const unmatched = d?.lines.filter((l) => !l.voucher_id) ?? [];
  const s = d?.summary;
  const amt = (v: number) => `${fmtMoney(v, dec)}${unit ? ` ${unit}` : ''}`;
  const kpi = (label: string, v: number | null, hint?: string, err?: boolean) => (
    <div className="kpi" style={{ cursor: 'default' }}>
      <div className="kpi-label muted small">{label}</div>
      <b className={err ? 'text-err' : undefined} style={{ fontSize: 17 }}>{v === null ? '—' : amt(v)}</b>
      {hint && <div className="muted small">{hint}</div>}
    </div>
  );
  const bankOpts: ComboOption[] = banks.map((b) => ({ value: String(b.id), code: b.code, label: `${b.account_no} — ${b.bank_name}${b.currency !== 'VND' ? ` (${b.currency})` : ''}` }));

  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field">Tài khoản <span style={{ width: 260 }}><Combo value={bankId ? String(bankId) : null} options={bankOpts} showValue dropdownWidth={380}
          onChange={(v) => setBankId(v ? Number(v) : null)} placeholder="Chọn tài khoản ngân hàng" /></span></label>
        <label className="tb-field">Sao kê <select className="inp tb-select" value={sid ?? ''} onChange={(e) => setSid(e.target.value ? Number(e.target.value) : null)}>
          {!stmts.length && <option value="">(chưa có)</option>}
          {stmts.map((x) => <option key={x.id} value={x.id}>{fmtDate(x.from_date)} – {fmtDate(x.to_date)} · {x.matched}/{x.lines} đã khớp</option>)}
        </select></label>
        <input ref={fileRef} type="file" accept=".xlsx,.pdf,.xml,.zip,.sta,.mt940,.940,.txt" style={{ display: 'none' }} onChange={(e) => onFile(e.target.files?.[0])} />
        <button className="btn btn-primary" disabled={!bankId || !canEdit} onClick={() => fileRef.current?.click()}><Upload size={14} /> Nhập sao kê (Excel, PDF, MT940, camt.053)</button>
        <button className="btn" onClick={() => download('/bank-statements/template', 'Mau sao ke ngan hang.xlsx').catch((e) => toast(errorText(e), 'error'))}>
          <Download size={14} /> Tệp mẫu</button>
        <ImportHistoryButton source="bank-statement" title="Lịch sử nhập sao kê của tôi" />
        <span className="toolbar-sep" />
        <button className="btn" disabled={!d || !canEdit} onClick={() => act(() => post(`/bank-statements/${sid}/auto-match`, {}), 'Đã khớp lại.')}><Wand2 size={14} /> Tự khớp</button>
        <button className="btn" disabled={!selLine || !selBook || !!selLine?.voucher_id || !canEdit}
          onClick={() => act(() => post(`/bank-statements/${sid}/match`, { line_id: selLine!.id, voucher_id: selBook!.voucher_id }), 'Đã khớp.')}>
          <Link2 size={14} /> Khớp 2 dòng đã chọn</button>
        <button className="btn" disabled={!unmatched.length || !can('voucher.post')} onClick={() => setCreate(selLine && !selLine.voucher_id ? [selLine] : unmatched)}>
          <FilePlus2 size={14} /> Lập chứng từ cho dòng chưa có</button>
        <button className="btn" title="Xoá sao kê này" aria-label="Xoá sao kê này" disabled={!d || !canEdit} onClick={removeStmt}><Trash2 size={14} /></button>
        <button title="Tải lại" aria-label="Tải lại" className="btn" disabled={!d} onClick={() => load()}><RefreshCw size={14} /></button>
      </div>
      <div className="split-fill page-pad" style={{ display: 'flex', flexDirection: 'column', gap: 8, overflow: 'auto' }}>
        {!banks.length && <div className="muted pad">Chưa có tài khoản ngân hàng — khai ở Tiền › Tài khoản ngân hàng.</div>}
        {bankId && !stmts.length && <div className="muted pad">Chưa có sao kê. Tải sao kê từ ngân hàng điện tử (Excel, PDF — kể cả bản quét nếu máy chủ có nhận dạng chữ, tệp MT940 .sta / .mt940 / .txt, XML ISO 20022 camt.053 / camt.052 / camt.054 hoặc tệp ZIP gồm nhiều sao kê camt từng ngày), bấm "Nhập sao kê" — Excel: phần mềm
          tự nhận cột Ngày, Diễn giải, Ghi nợ / Ghi có (hoặc Số tiền), Số dư; MT940, camt.053: đọc số dư đầu / cuối, giao dịch đã ghi sổ, diễn giải, đối tác; rồi tự khớp với chứng từ trên sổ.</div>}
        {d && s && (
          <>
            <div className="report-head" style={{ flexShrink: 0 }}>
              <h2>ĐỐI CHIẾU TÀI KHOẢN {d.bank.account_no} — {d.bank.bank_name.toUpperCase()}</h2>
              <div className="muted">Sao kê {fmtDate(d.from)} – {fmtDate(d.to)} · TK {d.bank.gl_account}
                {foreign && <> · {gold ? `vàng ${d.bank.currency}, so theo khối lượng (${unit})` : `${d.bank.currency}, so theo nguyên tệ`}</>} · {s.matched}/{s.lines} giao dịch đã khớp</div>
            </div>
            <div className="kpis" style={{ flexShrink: 0 }}>
              {kpi('Số dư trên sổ', s.book_balance, `đến ${fmtDate(d.to)}${foreign ? ` · ${fmtMoney(s.book_balance_vnd)} đ` : ''}`)}
              {kpi('+ Trên sao kê, chưa ghi sổ', s.statement_unmatched, `${unmatched.length} dòng`, s.statement_unmatched !== 0)}
              {kpi('− Trên sổ, chưa có trên sao kê', s.book_unmatched, `${d.book_unmatched.length} chứng từ`, s.book_unmatched !== 0)}
              {kpi('Số dư cuối sao kê', s.statement_closing, s.difference === null ? 'sao kê không có cột số dư' : s.difference === 0 ? 'khớp sau đối chiếu' : `lệch ${amt(s.difference)}`,
                s.difference !== null && s.difference !== 0)}
            </div>
            {s.difference !== null && s.difference !== 0 && (
              <div className="check-strip err" style={{ flexShrink: 0 }}><AlertTriangle size={14} /> Số dư sổ + khoản chưa ghi sổ − khoản chưa qua ngân hàng vẫn lệch số dư sao kê
                {' '}{amt(s.difference)} — kiểm tra số dư đầu kỳ hoặc giao dịch ngoài kỳ sao kê.</div>
            )}
            <div style={{ display: 'grid', gridTemplateColumns: 'minmax(0, 3fr) minmax(0, 2fr)', gap: 10, flex: 1, minHeight: 360 }}>
              <div style={{ display: 'flex', flexDirection: 'column', minHeight: 0 }}>
                <div className="panel-title">Sao kê ngân hàng</div>
                <DataGrid rows={d.lines} columns={lineCols} rowKey={(r) => r.id} totalsOnTop loading={loading} selectedKey={selLine?.id ?? null} onSelect={setSelLine}
                  rowClass={(r) => (r.voucher_id ? undefined : 'row-overdue')}
                  onOpen={(r) => r.voucher_id && printVoucher(r.voucher_id)}
                  rowMenu={(r) => [
                    { label: 'Bỏ khớp', icon: <Link2Off size={14} />, disabled: !r.voucher_id || !canEdit,
                      onClick: () => act(() => del(`/bank-statements/${sid}/lines/${r.id}/match`), 'Đã bỏ khớp.') },
                    { label: 'Lập chứng từ cho dòng này', icon: <FilePlus2 size={14} />, disabled: !!r.voucher_id || !can('voucher.post'), onClick: () => setCreate([r]) },
                  ]}
                  storageKey="bank-recon-lines" exportName="Doi chieu sao ke" emptyText="Sao kê trống" />
              </div>
              <div style={{ display: 'flex', flexDirection: 'column', minHeight: 0 }}>
                <div className="panel-title">Trên sổ, chưa có trên sao kê</div>
                <DataGrid rows={d.book_unmatched} columns={bookCols} rowKey={(r) => r.voucher_id} totalsOnTop loading={loading} selectedKey={selBook?.voucher_id ?? null}
                  onSelect={setSelBook} onOpen={(r) => printVoucher(r.voucher_id)}
                  storageKey="bank-recon-book" exportName="Chung tu chua qua ngan hang" emptyText="Mọi chứng từ trong kỳ đã khớp sao kê" />
              </div>
            </div>
            <div className="muted small" style={{ flexShrink: 0 }}>
              Tự khớp: cùng số tiền, cùng chiều, ngày lệch tối đa 5 ngày (ưu tiên cùng ngày, diễn giải có số chứng từ / tên đối tượng). Chọn một dòng sao kê và một chứng từ bên
              phải rồi bấm "Khớp 2 dòng đã chọn" để khớp tay. Dòng sao kê chưa có chứng từ (phí ngân hàng, lãi tiền gửi, khách chuyển khoản…) — "Lập chứng từ" để lập giấy báo
              có / báo nợ ghi sổ.{foreign && <> Tài khoản {gold ? 'gửi vàng' : 'ngoại tệ'}: sao kê ghi {gold ? 'khối lượng' : 'nguyên tệ'}, đối chiếu theo {gold ? 'khối lượng' : 'nguyên tệ'} của
                bút toán {d.bank.currency}; chứng từ lập từ sao kê ghi bằng {d.bank.currency} (tiền vào theo {gold ? 'giá vàng' : 'tỷ giá'} danh mục ngày giao dịch,
                tiền ra theo ghi sổ bình quân).</>}
            </div>
          </>
        )}
      </div>
      {create && d && <CreateDialog statementId={d.id} bank={d.bank} lines={create} onClose={() => setCreate(null)} onDone={() => { setCreate(null); load(); loadStmts(sid ?? undefined); }} />}
    </div>
  );
}

function CreateDialog({ statementId, bank, lines, onClose, onDone }: { statementId: number; bank: DetailBank; lines: Line[]; onClose: () => void; onDone: () => void }) {
  const foreign = bank.currency !== 'VND';
  const gold = bank.kind === 'gold';
  const unit = gold ? bank.unit ?? '' : bank.currency;
  const [partners, setPartners] = useState<ComboOption[]>([]);
  const [rows, setRows] = useState(() => lines.map((l) => ({
    line: l, on: true, account: l.suggest_account ?? '', partner: l.suggest_partner_id, desc: l.description ?? '', rate: l.suggest_rate as number | null,
  })));
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    get<{ id: number; code: string; name: string; is_active: boolean }[]>('/partners')
      .then((l) => setPartners(l.filter((p) => p.is_active).map((p) => ({ value: String(p.id), code: p.code, label: p.name }))), () => undefined);
  }, []);
  const set = (i: number, patch: Partial<(typeof rows)[number]>) => setRows(rows.map((r, k) => (k === i ? { ...r, ...patch } : r)));
  const chosen = rows.filter((r) => r.on);
  async function go() {
    setErr('');
    if (!chosen.length) return setErr('Chưa chọn dòng nào.');
    setBusy(true);
    try {
      const r = await post<{ created: { voucher_no: string }[] }>(`/bank-statements/${statementId}/create-vouchers`, {
        lines: chosen.map((x) => ({ line_id: x.line.id, account: x.account.trim(), partner_id: x.partner, description: x.desc.trim() || null, rate: foreign ? x.rate : null })),
      });
      toast(`Đã lập ${r.created.length} chứng từ: ${r.created.map((c) => c.voucher_no).join(', ')}.`);
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title="Lập giấy báo có / báo nợ từ sao kê" onClose={onClose} width="min(1100px, calc(96vw / var(--z, 1)))"
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">{chosen.length} chứng từ · tiền vào → giấy báo có, tiền ra → giấy báo nợ, ghi sổ ngay</span>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} onClick={go}>Lập và ghi sổ</button></>}>
      <div style={{ maxHeight: 'calc(60vh / var(--z, 1))', overflow: 'auto' }}>
        <table className="plain-table">
          <thead><tr><th style={{ width: 30 }} /><th style={{ width: 90 }}>Ngày</th><th className="num" style={{ width: 120 }}>{gold ? 'Khối lượng' : 'Số tiền'}{foreign ? ` (${unit})` : ''}</th>
            {foreign && <th className="num" style={{ width: 130 }}>{gold ? `Giá vàng (đ/${unit})` : 'Tỷ giá'}</th>}
            <th style={{ width: 90 }}>TK đối ứng</th><th style={{ width: 240 }}>Đối tượng</th><th>Diễn giải</th></tr></thead>
          <tbody>
            {rows.map((r, i) => (
              <tr key={r.line.id}>
                <td><input type="checkbox" checked={r.on} onChange={(e) => set(i, { on: e.target.checked })} /></td>
                <td>{fmtDate(r.line.txn_date)}</td>
                <td className={'num' + (r.line.amount < 0 ? ' text-err' : '')}>{fmtMoney(r.line.amount, bank.decimals)}</td>
                {foreign && <td><MoneyInput value={r.rate} decimals={4} onChange={(v) => set(i, { rate: v })} /></td>}
                <td><input className="inp" value={r.account} onChange={(e) => set(i, { account: e.target.value })} /></td>
                <td><Combo value={r.partner ? String(r.partner) : null} options={partners} showValue allowClear dropdownWidth={360} onChange={(v) => set(i, { partner: v ? Number(v) : null })} /></td>
                <td><input className="inp" value={r.desc} onChange={(e) => set(i, { desc: e.target.value })} /></td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <p className="muted small">TK gợi ý theo diễn giải: phí ngân hàng 6427, lãi tiền gửi 515, lãi vay 635, còn lại thu khách hàng 131 / trả nhà cung cấp 331 (cần chọn đối tượng). Sửa nếu khác.
        {foreign && <> Chứng từ ghi bằng {bank.currency}: tiền vào theo {gold ? 'giá vàng' : 'tỷ giá'} danh mục ngày giao dịch, tiền ra theo ghi sổ bình quân của tài khoản.</>}</p>
    </Dialog>
  );
}
