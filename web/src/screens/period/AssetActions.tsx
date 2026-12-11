import { useEffect, useMemo, useState } from 'react';
import { ArrowDownToLine, ArrowRightLeft, ArrowUpFromLine, KeyRound, Merge, Printer, Scale, Undo2 } from 'lucide-react';
import { Combo, DateInput, MoneyInput, type ComboOption } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, openPdf, post } from '../../lib/api';
import { invalidate, useCatalog } from '../../lib/catalog';
import { fmtDate, fmtMoney, isoToday } from '../../lib/format';
import { can } from '../../lib/session';
import { printVoucher } from '../printVoucher';

type AssetRow = Record<string, unknown> & {
  id: number; code?: string; name?: string; kind?: string; original_cost?: number; start_date?: string | null;
  increase_voucher_id?: number | null; increase_voucher_no?: string | null;
  disposal_voucher_id?: number | null; disposal_voucher_no?: string | null; disposal_date?: string | null;
  increase_linked?: boolean; revalued_month?: string | null; transferred_month?: string | null;
  accumulated?: number; residual?: number; months?: number; months_run?: number;
  quantity?: number; unit?: string | null; split_from_id?: number | null; split_from_code?: string | null; split_count?: number;
  converted_month?: string | null; converted_date?: string | null; lease_account?: string | null; converted_voucher_no?: string | null;
  converted_voucher_id?: number | null; asset_account?: string; dep_account?: string | null;
};
type SourceVoucher = {
  voucher_id: number; voucher_type: string; voucher_no: string; voucher_date: string; description: string | null;
  partner_name: string | null; amount: number; remaining: number;
};
type History = {
  revaluations: { id: number; month: string; voucher_date: string; old_cost: number; book_accumulated: number; new_cost: number;
    new_accumulated: number; remaining_months: number; reason: string | null; voucher_no: string | null }[];
  transfers: { id: number; month: string; transfer_date: string; old_department: string | null; old_expense_account: string;
    old_job_code: string | null; new_department: string | null; new_expense_account: string; new_job_code: string | null; reason: string | null }[];
  splits?: { id: number; code: string; quantity: number; unit: string | null; split_date: string; department: string | null; original_cost: number;
    disposal_date: string | null }[];
};
const qtyText = (q: number | null | undefined, unit?: string | null) => `${fmtMoney(Number(q ?? 0), 3)}${unit ? ' ' + unit : ''}`;
const monthText = (iso?: string | null) => (iso ? `${iso.slice(5, 7)}/${iso.slice(0, 4)}` : '');
type GenLine = { debit: string; credit: string; amount: number; description: string };
type DisposalPreview = { lines: GenLine[]; accumulated: number; residual: number; last_month: number; notes: string[] };

async function openVoucher(id: number | null | undefined) {
  if (!id) return;
  try {
    printVoucher(id);
  } catch (e) {
    toast(errorText(e), 'error');
  }
}

function useAccountOptions(prefixes: string[]) {
  const accounts = useCatalog('accounts');
  return useMemo<ComboOption[]>(
    () => accounts.filter((a) => a.is_detail && a.is_active && prefixes.some((p) => a.code.startsWith(p))).map((a) => ({ value: a.code, label: a.name })),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [accounts, prefixes.join(',')],
  );
}

/** Nút Ghi tăng / Ghi giảm (và huỷ) trên thanh công cụ danh mục TSCĐ, CCDC. */
export function AssetActions({ sel, kind, reload }: { sel: AssetRow | null; kind: 'fixed' | 'tool'; reload: () => void }) {
  const [dialog, setDialog] = useState<'increase' | 'dispose' | 'revalue' | 'transfer' | 'adjust' | 'lease' | null>(null);
  const canPost = can('voucher.post');
  const done = () => {
    setDialog(null);
    invalidate();
    reload();
  };

  async function undo(what: 'increase' | 'disposal') {
    if (!sel) return;
    const no = what === 'increase' ? sel.increase_voucher_no : sel.disposal_voucher_no;
    const msg = what === 'increase'
      ? sel.increase_linked
        ? <>Gỡ liên kết ghi tăng <b>{sel.code}</b> với chứng từ {no}? Chứng từ {no} vẫn giữ nguyên.</>
        : <>Huỷ ghi tăng <b>{sel.code}</b>? Chứng từ {no} sẽ bị xoá.</>
      : <>Huỷ ghi giảm <b>{sel.code}</b>? {no ? <>Chứng từ {no} sẽ bị xoá, </> : null}tài sản tiếp tục được tính khấu hao/phân bổ.</>;
    if (!(await confirmDialog(msg, { danger: true, okText: 'Huỷ' }))) return;
    try {
      await del(`/assets/${sel.id}/${what}`);
      toast('Đã huỷ.');
      done();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  async function undoSplit() {
    if (!sel?.split_from_id) return;
    const msg = <>Gộp <b>{sel.code}</b> ({qtyText(sel.quantity, sel.unit)}) trở lại <b>{sel.split_from_code}</b>?{sel.disposal_voucher_no ? <> Chứng từ ghi giảm {sel.disposal_voucher_no} sẽ bị xoá.</> : null}</>;
    if (!(await confirmDialog(msg, { danger: true, okText: 'Huỷ tách' }))) return;
    try {
      await del(`/assets/${sel.id}/split`);
      toast('Đã gộp lại.');
      done();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const increased = !!sel?.increase_voucher_id;
  const disposed = !!sel?.disposal_date;
  return (
    <>
      {increased ? (
        <button className="btn" disabled={!canPost} onClick={() => undo('increase')} title={`Chứng từ ${sel?.increase_voucher_no}`}><Undo2 size={15} /> Huỷ ghi tăng</button>
      ) : (
        <button className="btn" disabled={!sel || !canPost} onClick={() => setDialog('increase')} title="Lập chứng từ ghi tăng (Nợ TK nguyên giá / Có TK đối ứng)">
          <ArrowDownToLine size={15} /> Ghi tăng
        </button>
      )}
      {disposed ? (
        <button className="btn" disabled={!canPost} onClick={() => undo('disposal')}><Undo2 size={15} /> Huỷ ghi giảm</button>
      ) : (
        <button className="btn" disabled={!sel || !canPost} onClick={() => setDialog('dispose')} title={kind === 'fixed' ? 'Thanh lý, nhượng bán, hỏng' : 'Hỏng, mất, thôi sử dụng'}>
          <ArrowUpFromLine size={15} /> Ghi giảm
        </button>
      )}
      {kind === 'fixed' && (
        <button className="btn" disabled={!sel || disposed || !canPost} onClick={() => setDialog('revalue')} title="Đánh giá lại nguyên giá, hao mòn (chênh lệch vào 412)">
          <Scale size={15} /> Đánh giá lại
        </button>
      )}
      {kind === 'tool' && (
        <button className="btn" disabled={!sel || disposed || !canPost} onClick={() => setDialog('adjust')} title="Đổi số kỳ phân bổ còn lại (giá trị chưa phân bổ chia lại cho số kỳ mới)">
          <Scale size={15} /> Điều chỉnh
        </button>
      )}
      <button className="btn" disabled={!sel || disposed || !canPost} onClick={() => setDialog('transfer')} title="Đổi bộ phận sử dụng / TK chi phí / vụ việc">
        <ArrowRightLeft size={15} /> Điều chuyển
      </button>
      {kind === 'fixed' && (sel?.asset_account?.startsWith('212') || sel?.converted_month) && (
        <button className="btn" disabled={!canPost} onClick={() => setDialog('lease')} title="Hết hạn thuê tài chính, được chuyển giao quyền sở hữu: 212 → 211, 2142 → 2141">
          <KeyRound size={15} /> {sel?.converted_month ? 'Đã chuyển sở hữu' : 'Chuyển sở hữu'}
        </button>
      )}
      {kind === 'tool' && sel?.split_from_id && (
        <button className="btn" disabled={!canPost} onClick={undoSplit} title={`Gộp trở lại CCDC ${sel.split_from_code}`}><Merge size={15} /> Huỷ tách</button>
      )}
      {kind === 'fixed' && (
        <button className="btn" disabled={!sel} title="Thẻ tài sản cố định (mẫu S23-DN): nguyên giá, hao mòn từng năm, ghi giảm"
          onClick={() => sel && openPdf(`/assets/${sel.id}/card-pdf`, `The_TSCD_${sel.code ?? sel.id}.pdf`)}>
          <Printer size={15} /> In thẻ TSCĐ
        </button>
      )}
      {dialog === 'increase' && sel && <IncreaseDialog asset={sel} kind={kind} onClose={() => setDialog(null)} onDone={done} />}
      {dialog === 'revalue' && sel && <RevalueDialog asset={sel} onClose={() => setDialog(null)} onDone={done} />}
      {dialog === 'adjust' && sel && <AdjustToolDialog asset={sel} onClose={() => setDialog(null)} onDone={done} />}
      {dialog === 'transfer' && sel && <TransferDialog asset={sel} onClose={() => setDialog(null)} onDone={done} />}
      {dialog === 'lease' && sel && <LeaseDialog asset={sel} onClose={() => setDialog(null)} onDone={done} />}
      {dialog === 'dispose' && sel && <DisposeDialog asset={sel} kind={kind} onClose={() => setDialog(null)} onDone={done} />}
    </>
  );
}

function IncreaseDialog({ asset, kind, onClose, onDone }: { asset: AssetRow; kind: 'fixed' | 'tool'; onClose: () => void; onDone: () => void }) {
  const [mode, setMode] = useState<'link' | 'new'>('link');
  const [sources, setSources] = useState<SourceVoucher[] | null>(null);
  const [picked, setPicked] = useState<number | null>(null);
  useEffect(() => {
    get<SourceVoucher[]>(`/assets/${asset.id}/increase-sources`).then((rows) => {
      setSources(rows);
      if (rows.length === 0) setMode('new');
    }, () => setSources([]));
  }, [asset.id]);
  const [date, setDate] = useState<string | null>(asset.start_date?.slice(0, 10) ?? isoToday());
  const [credit, setCredit] = useState<string | null>(kind === 'fixed' ? '331' : '153');
  const [partner, setPartner] = useState<string | null>(null);
  const [vat, setVat] = useState<number | null>(null);
  const [rate, setRate] = useState<number | null>(10);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const accounts = useCatalog('accounts');
  const creditOpts = useAccountOptions(['331', '111', '112', '241', '153', '411', '711', '338', '341', '136']);
  const partners = useCatalog('partners');
  const partnerOpts = useMemo<ComboOption[]>(() => partners.filter((p) => p.is_active).map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);
  // TK chọn là tổng hợp (VD 331) → lấy TK chi tiết đầu tiên.
  useEffect(() => {
    if (credit && accounts.length && !accounts.some((a) => a.code === credit && a.is_detail)) {
      const first = accounts.find((a) => a.is_detail && a.is_active && a.code.startsWith(credit));
      if (first) setCredit(first.code);
    }
  }, [accounts, credit]);
  const needsPartner = accounts.find((a) => a.code === credit)?.track_partner ?? false;

  async function link() {
    setErr('');
    if (!picked) return setErr('Chọn chứng từ đã hạch toán tài sản.');
    setBusy(true);
    try {
      await post(`/assets/${asset.id}/increase-link`, { voucher_id: picked });
      toast('Đã liên kết chứng từ ghi tăng.');
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  async function save() {
    if (mode === 'link') return link();
    setErr('');
    if (!date) return setErr('Chưa nhập ngày ghi tăng.');
    if (!credit) return setErr('Chưa chọn TK đối ứng.');
    if (needsPartner && !partner) return setErr(`TK ${credit} theo dõi theo đối tượng: chọn nhà cung cấp.`);
    setBusy(true);
    try {
      const r = await post<{ voucher_id: number }>(`/assets/${asset.id}/increase`, {
        date, credit_account: credit, partner_id: partner ? Number(partner) : null, vat_amount: vat || null, vat_rate: vat ? rate : null,
      });
      toast('Đã lập chứng từ ghi tăng.');
      onDone();
      openVoucher(r.voucher_id);
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Dialog title={`Ghi tăng ${kind === 'fixed' ? 'TSCĐ' : 'CCDC'} ${asset.code} – ${asset.name}`} onClose={onClose} width={620}
      footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy} onClick={save}>{mode === 'link' ? 'Liên kết' : 'Lập chứng từ'}</button>
      </>}>
      <div className="seg-row">
        <label><input type="radio" checked={mode === 'link'} onChange={() => setMode('link')} /> Lấy chứng từ đã hạch toán (hoá đơn mua, phiếu chi…)</label>
        <label><input type="radio" checked={mode === 'new'} onChange={() => setMode('new')} /> Lập chứng từ ghi tăng mới</label>
      </div>
      {mode === 'link' ? (
        <>
          <div className="muted small">
            Chứng từ đã ghi sổ có Nợ TK {String(asset.asset_account ?? '')}. Nguyên giá {fmtMoney(asset.original_cost ?? 0)} phải không vượt phần còn lại
            của chứng từ (một hoá đơn mua nhiều tài sản được). Không lập thêm bút toán.
          </div>
          <div className="picker-table">
            <table className="plain-table">
              <thead><tr><th>Ngày</th><th>Số chứng từ</th><th>Đối tượng</th><th>Diễn giải</th><th className="r">Nợ {String(asset.asset_account ?? '')}</th><th className="r">Còn lại</th></tr></thead>
              <tbody>
                {(sources ?? []).map((s) => (
                  <tr key={s.voucher_id} className={picked === s.voucher_id ? 'row-picked' : ''} onClick={() => setPicked(s.voucher_id)}>
                    <td>{fmtDate(s.voucher_date)}</td><td>{s.voucher_no}</td><td>{s.partner_name}</td><td>{s.description}</td>
                    <td className="r">{fmtMoney(s.amount)}</td><td className="r">{fmtMoney(s.remaining)}</td>
                  </tr>
                ))}
                {sources && sources.length === 0 && <tr><td colSpan={6} className="muted c">Chưa có chứng từ nào hạch toán Nợ TK {String(asset.asset_account ?? '')}.</td></tr>}
                {!sources && <tr><td colSpan={6} className="muted c">Đang tải…</td></tr>}
              </tbody>
            </table>
          </div>
        </>
      ) : (
      <>
      <div className="muted small">
        Nợ TK {String(asset.asset_account ?? '')} / Có TK đối ứng: {fmtMoney(asset.original_cost ?? 0)}. Chỉ dùng khi chưa hạch toán việc mua tài sản ở chứng từ khác
        (phiếu chi, hoá đơn mua) — nếu đã hạch toán thì chọn "Lấy chứng từ đã hạch toán".
      </div>
      <div className="form-grid">
        <label className="fld"><span>Ngày ghi tăng<i className="req">*</i></span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld span2">
          <span>TK đối ứng (Có)<i className="req">*</i></span>
          <Combo value={credit} options={creditOpts} onChange={setCredit} showValue />
          <small className="muted">331 mua chịu · 112/111 trả ngay · 241 XDCB hoàn thành · 153 xuất công cụ · 411 nhận góp vốn</small>
        </label>
        <label className="fld span3">
          <span>Nhà cung cấp, đối tượng{needsPartner && <i className="req">*</i>}</span>
          <Combo value={partner} options={partnerOpts} onChange={setPartner} allowClear />
        </label>
        <label className="fld"><span>Thuế GTGT đầu vào</span><MoneyInput value={vat} onChange={setVat} /></label>
        <label className="fld">
          <span>Thuế suất</span>
          <select className="inp" value={rate ?? ''} disabled={!vat} onChange={(e) => setRate(e.target.value === '' ? null : Number(e.target.value))}>
            {[0, 5, 8, 10].map((r) => <option key={r} value={r}>{r}%</option>)}
          </select>
        </label>
        <div className="fld muted small">Thuế ghi Nợ {kind === 'fixed' ? '1332' : '1331'}, lên bảng kê mua vào.</div>
      </div>
      </>
      )}
    </Dialog>
  );
}

function DisposeDialog({ asset, kind, onClose, onDone }: { asset: AssetRow; kind: 'fixed' | 'tool'; onClose: () => void; onDone: () => void }) {
  const [date, setDate] = useState<string | null>(isoToday());
  const [loss, setLoss] = useState<string | null>(kind === 'fixed' ? '811' : String(asset.expense_account ?? ''));
  const total = Number(asset.quantity ?? 1);
  const [qty, setQty] = useState<number | null>(total);
  const partial = kind === 'tool' && qty !== null && qty !== total;
  const [preview, setPreview] = useState<DisposalPreview | null>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const lossOpts = useAccountOptions(['811', '62', '63', '64', '154', '242', '1381']);

  useEffect(() => {
    setPreview(null);
    setErr('');
    if (!date || !loss || !qty) return;
    const t = setTimeout(() => {
      post<DisposalPreview>(`/assets/${asset.id}/disposal/preview`, { date, loss_account: loss, quantity: partial ? qty : null })
        .then(setPreview, (e) => setErr(errorText(e)));
    }, 250);
    return () => clearTimeout(t);
  }, [asset.id, date, loss, qty, partial]);

  async function save() {
    if (!date || !loss) return;
    setBusy(true);
    try {
      const r = await post<{ voucher_id: number | null }>(`/assets/${asset.id}/disposal`, { date, loss_account: loss, quantity: partial ? qty : null });
      toast(r.voucher_id ? 'Đã lập chứng từ ghi giảm.' : 'Đã ghi giảm.');
      onDone();
      openVoucher(r.voucher_id);
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Dialog title={`Ghi giảm ${kind === 'fixed' ? 'TSCĐ' : 'CCDC'} ${asset.code} – ${asset.name}`} onClose={onClose} width={680}
      footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Huỷ</button>
        <button className="btn btn-primary" disabled={busy || !preview} onClick={save}>Ghi giảm</button>
      </>}>
      <div className="form-grid">
        <label className="fld"><span>Ngày ghi giảm<i className="req">*</i></span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld span2">
          <span>TK nhận giá trị còn lại<i className="req">*</i></span>
          <Combo value={loss} options={lossOpts} onChange={setLoss} showValue />
          <small className="muted">{kind === 'fixed' ? 'Thanh lý, nhượng bán: 811. Thiếu chờ xử lý: 1381.' : 'Thường là TK chi phí của công cụ.'}</small>
        </label>
        {kind === 'tool' && (
          <label className="fld">
            <span>Số lượng ghi giảm (có {qtyText(total, asset.unit)})</span>
            <MoneyInput value={qty} onChange={setQty} decimals={0} />
          </label>
        )}
      </div>
      {partial && (
        <div className="muted small">
          Ghi giảm một phần: {qtyText(qty, asset.unit)} được tách thành CCDC mới (giá trị, số đã phân bổ chia theo tỷ lệ số lượng) rồi ghi giảm;
          {' '}{asset.code} còn {qtyText(total - (qty ?? 0), asset.unit)} tiếp tục phân bổ. Huỷ bằng nút Huỷ tách ở CCDC mới.
        </div>
      )}
      {preview && (
        <>
          <table className="plain-table">
            <tbody>
              <tr><td>{kind === 'fixed' ? 'Nguyên giá' : 'Giá trị'}{partial ? ` phần ghi giảm` : ''}</td>
                <td className="r">{fmtMoney(partial ? preview.accumulated + preview.residual : asset.original_cost ?? 0)}</td></tr>
              <tr><td>{kind === 'fixed' ? 'Hao mòn luỹ kế đến ngày ghi giảm' : 'Đã phân bổ'}</td><td className="r">{fmtMoney(preview.accumulated)}</td></tr>
              <tr className="b"><td>Giá trị còn lại</td><td className="r">{fmtMoney(preview.residual)}</td></tr>
            </tbody>
          </table>
          <table className="plain-table">
            <thead><tr><th>Diễn giải</th><th>TK Nợ</th><th>TK Có</th><th className="r">Số tiền</th></tr></thead>
            <tbody>
              {preview.lines.map((l, i) => <tr key={i}><td>{l.description}</td><td className="c">{l.debit}</td><td className="c">{l.credit}</td><td className="r">{fmtMoney(l.amount)}</td></tr>)}
              {preview.lines.length === 0 && <tr><td colSpan={4} className="muted c">Không có bút toán.</td></tr>}
            </tbody>
          </table>
          {preview.notes.map((n) => <div key={n} className="muted small">{n}</div>)}
        </>
      )}
      {asset.disposal_date && <div className="muted small">Đã ghi giảm ngày {fmtDate(asset.disposal_date)}.</div>}
    </Dialog>
  );
}

function useHistory(id: number, version: number) {
  const [h, setH] = useState<History | null>(null);
  useEffect(() => {
    get<History>(`/assets/${id}/history`).then(setH, () => setH({ revaluations: [], transfers: [] }));
  }, [id, version]);
  return h;
}

/** Đánh giá lại TSCĐ: nguyên giá, hao mòn mới, số tháng còn lại; chênh lệch vào 412. */
function RevalueDialog({ asset, onClose, onDone }: { asset: AssetRow; onClose: () => void; onDone: () => void }) {
  const [version, setVersion] = useState(0);
  const h = useHistory(asset.id, version);
  const [date, setDate] = useState<string | null>(isoToday());
  const [cost, setCost] = useState<number | null>(asset.original_cost ?? null);
  const [acc, setAcc] = useState<number | null>(asset.accumulated ?? 0);
  const left = Math.max(1, (asset.months ?? 1) - (asset.months_run ?? 0));
  const [months, setMonths] = useState<number | null>(left);
  const [reason, setReason] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const dc = (cost ?? 0) - (asset.original_cost ?? 0);
  const da = (acc ?? 0) - (asset.accumulated ?? 0);

  async function save() {
    setErr('');
    if (!date || !cost || months === null) return setErr('Nhập đủ ngày, nguyên giá mới, số tháng còn lại.');
    setBusy(true);
    try {
      const r = await post<{ voucher_id: number | null }>(`/assets/${asset.id}/revalue`, {
        date, new_cost: cost, new_accumulated: acc ?? 0, remaining_months: months, reason: reason || null,
      });
      toast('Đã đánh giá lại.');
      onDone();
      openVoucher(r.voucher_id);
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  async function undoLast() {
    const last = h?.revaluations.at(-1);
    if (!last || !(await confirmDialog(<>Huỷ lần đánh giá lại tháng {monthText(last.month)}{last.voucher_no ? <> (xoá chứng từ {last.voucher_no})</> : null}?</>, { danger: true, okText: 'Huỷ' }))) return;
    try {
      await del(`/assets/${asset.id}/revalue`);
      toast('Đã huỷ lần đánh giá lại.');
      setVersion((v) => v + 1);
      onDone();
    } catch (e) {
      setErr(errorText(e));
    }
  }

  return (
    <Dialog title={`Đánh giá lại TSCĐ ${asset.code} – ${asset.name}`} onClose={onClose} width={720}
      footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy} onClick={save}>Đánh giá lại</button>
      </>}>
      <div className="muted small">
        Áp dụng từ đầu tháng của ngày đánh giá; phải trích khấu hao đủ các tháng trước và chưa trích từ tháng này. Từ tháng đánh giá lại,
        khấu hao = (nguyên giá mới − hao mòn mới) / số tháng còn lại.
      </div>
      <table className="plain-table">
        <thead><tr><th /><th className="r">Hiện tại</th><th className="r">Sau đánh giá</th><th className="r">Chênh lệch</th></tr></thead>
        <tbody>
          <tr><td>Nguyên giá</td><td className="r">{fmtMoney(asset.original_cost ?? 0)}</td><td className="r">{fmtMoney(cost ?? 0)}</td><td className="r">{fmtMoney(dc)}</td></tr>
          <tr><td>Hao mòn luỹ kế</td><td className="r">{fmtMoney(asset.accumulated ?? 0)}</td><td className="r">{fmtMoney(acc ?? 0)}</td><td className="r">{fmtMoney(da)}</td></tr>
          <tr className="b"><td>Giá trị còn lại</td><td className="r">{fmtMoney(asset.residual ?? 0)}</td><td className="r">{fmtMoney((cost ?? 0) - (acc ?? 0))}</td><td className="r">{fmtMoney(dc - da)}</td></tr>
        </tbody>
      </table>
      <div className="form-grid">
        <label className="fld"><span>Ngày đánh giá<i className="req">*</i></span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld"><span>Nguyên giá mới<i className="req">*</i></span><MoneyInput value={cost} onChange={setCost} /></label>
        <label className="fld"><span>Hao mòn luỹ kế mới</span><MoneyInput value={acc} onChange={setAcc} /></label>
        <label className="fld"><span>Số tháng còn lại<i className="req">*</i></span><MoneyInput value={months} onChange={setMonths} /></label>
        <label className="fld span2"><span>Lý do (biên bản, quyết định)</span><input className="inp" value={reason} onChange={(e) => setReason(e.target.value)} /></label>
      </div>
      <div className="muted small">Chênh lệch nguyên giá: Nợ/Có TK {String(asset.asset_account ?? '')} – 412; chênh lệch hao mòn: Nợ/Có 412 – TK {String(asset.dep_account ?? '')}.</div>
      {!!h?.revaluations.length && (
        <>
          <div className="section-title">Các lần đánh giá lại</div>
          <table className="plain-table">
            <thead><tr><th>Tháng</th><th>Chứng từ</th><th className="r">Nguyên giá</th><th className="r">Hao mòn</th><th className="r">Tháng còn lại</th><th>Lý do</th></tr></thead>
            <tbody>
              {h.revaluations.map((r) => (
                <tr key={r.id}><td>{monthText(r.month)}</td><td>{r.voucher_no}</td><td className="r">{fmtMoney(r.old_cost)} → {fmtMoney(r.new_cost)}</td>
                  <td className="r">{fmtMoney(r.book_accumulated)} → {fmtMoney(r.new_accumulated)}</td><td className="r">{r.remaining_months}</td><td>{r.reason}</td></tr>
              ))}
            </tbody>
          </table>
          <button className="btn btn-sm" onClick={undoLast}><Undo2 size={14} /> Huỷ lần gần nhất</button>
        </>
      )}
    </Dialog>
  );
}

/** Điều chỉnh CCDC: số kỳ phân bổ còn lại từ một tháng — giá trị chưa phân bổ chia đều cho số kỳ mới; không lập chứng từ. */
function AdjustToolDialog({ asset, onClose, onDone }: { asset: AssetRow; onClose: () => void; onDone: () => void }) {
  const [version, setVersion] = useState(0);
  const h = useHistory(asset.id, version);
  const [date, setDate] = useState<string | null>(isoToday());
  const left = Math.max(1, (asset.months ?? 1) - (asset.months_run ?? 0));
  const [months, setMonths] = useState<number | null>(left);
  const [reason, setReason] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const residual = Number(asset.residual ?? 0);
  async function save() {
    setErr('');
    if (!date || !months) return setErr('Nhập ngày và số kỳ phân bổ còn lại.');
    setBusy(true);
    try {
      await post(`/assets/${asset.id}/adjust`, { date, remaining_months: months, reason: reason || null });
      toast('Đã điều chỉnh số kỳ phân bổ.');
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  async function undoLast() {
    const last = h?.revaluations.at(-1);
    if (!last || !(await confirmDialog(<>Huỷ lần điều chỉnh tháng {monthText(last.month)}?</>, { danger: true, okText: 'Huỷ' }))) return;
    try {
      await del(`/assets/${asset.id}/revalue`);
      toast('Đã huỷ lần điều chỉnh.');
      setVersion((v) => v + 1);
      onDone();
    } catch (e) {
      setErr(errorText(e));
    }
  }
  return (
    <Dialog title={`Điều chỉnh CCDC ${asset.code} – ${asset.name}`} onClose={onClose} width={640}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Đóng</button><button className="btn btn-primary" disabled={busy} onClick={save}>Điều chỉnh</button></>}>
      <div className="muted small">
        Áp dụng từ đầu tháng của ngày điều chỉnh; phải phân bổ đủ các tháng trước và chưa phân bổ từ tháng này. Từ tháng điều chỉnh, mỗi kỳ phân bổ =
        giá trị chưa phân bổ / số kỳ còn lại mới. Giá trị, số đã phân bổ không đổi nên không lập chứng từ.
      </div>
      <table className="plain-table">
        <tbody>
          <tr><td>Giá trị</td><td className="r">{fmtMoney(asset.original_cost ?? 0)}</td></tr>
          <tr><td>Đã phân bổ</td><td className="r">{fmtMoney(asset.accumulated ?? 0)}</td></tr>
          <tr className="b"><td>Chưa phân bổ</td><td className="r">{fmtMoney(residual)}</td></tr>
          <tr><td>Số kỳ còn lại hiện tại</td><td className="r">{left}</td></tr>
          <tr className="b"><td>Mỗi kỳ sau điều chỉnh (ước tính)</td><td className="r">{months ? fmtMoney(Math.round(residual / months)) : ''}</td></tr>
        </tbody>
      </table>
      <div className="form-grid">
        <label className="fld"><span>Ngày điều chỉnh<i className="req">*</i></span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld"><span>Số kỳ phân bổ còn lại<i className="req">*</i></span><MoneyInput value={months} onChange={setMonths} /></label>
        <label className="fld span2"><span>Lý do</span><input className="inp" value={reason} onChange={(e) => setReason(e.target.value)} /></label>
      </div>
      {!!h?.revaluations.length && (
        <>
          <div className="section-title">Các lần điều chỉnh</div>
          <table className="plain-table">
            <thead><tr><th>Tháng</th><th className="r">Đã phân bổ lúc đó</th><th className="r">Số kỳ còn lại</th><th>Lý do</th></tr></thead>
            <tbody>{h.revaluations.map((r) => (
              <tr key={r.id}><td>{monthText(r.month)}</td><td className="r">{fmtMoney(r.book_accumulated)}</td><td className="r">{r.remaining_months}</td><td>{r.reason}</td></tr>
            ))}</tbody>
          </table>
          <button className="btn btn-sm" onClick={undoLast}><Undo2 size={14} /> Huỷ lần gần nhất</button>
        </>
      )}
    </Dialog>
  );
}

/** Điều chuyển bộ phận sử dụng / TK chi phí / vụ việc từ một tháng. */
function TransferDialog({ asset, onClose, onDone }: { asset: AssetRow; onClose: () => void; onDone: () => void }) {
  const [version, setVersion] = useState(0);
  const h = useHistory(asset.id, version);
  const [date, setDate] = useState<string | null>(isoToday());
  const [dept, setDept] = useState(String(asset.department ?? ''));
  const [exp, setExp] = useState<string | null>(String(asset.expense_account ?? '') || null);
  const [job, setJob] = useState<string | null>(asset.job_id ? String(asset.job_id) : null);
  const [reason, setReason] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const tool = asset.kind === 'tool';
  const total = Number(asset.quantity ?? 1);
  const [qty, setQty] = useState<number | null>(total);
  const [newCode, setNewCode] = useState('');
  const partial = tool && qty !== null && qty !== total;
  const expOpts = useAccountOptions(['154', '241', '62', '63', '64', '811']);
  const jobs = useCatalog('jobs');
  const jobOpts = useMemo<ComboOption[]>(() => jobs.filter((j) => j.is_active).map((j) => ({ value: String(j.id), code: j.code, label: j.name })), [jobs]);

  async function save() {
    setErr('');
    if (!date || !exp) return setErr('Nhập ngày và TK chi phí.');
    setBusy(true);
    try {
      const r = await post<{ split_id: number | null }>(`/assets/${asset.id}/transfer`, {
        date, department: dept || null, expense_account: exp, job_id: job ? Number(job) : null, reason: reason || null,
        quantity: partial ? qty : null, new_code: partial && newCode.trim() ? newCode.trim() : null,
      });
      toast(r.split_id ? `Đã tách ${qtyText(qty, asset.unit)} sang CCDC mới.` : 'Đã điều chuyển.');
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  async function undoLast() {
    const last = h?.transfers.at(-1);
    if (!last || !(await confirmDialog(<>Huỷ lần điều chuyển tháng {monthText(last.month)}?</>, { danger: true, okText: 'Huỷ' }))) return;
    try {
      await del(`/assets/${asset.id}/transfer`);
      toast('Đã huỷ lần điều chuyển.');
      setVersion((v) => v + 1);
      onDone();
    } catch (e) {
      setErr(errorText(e));
    }
  }

  return (
    <Dialog title={`Điều chuyển ${asset.kind === 'tool' ? 'CCDC' : 'TSCĐ'} ${asset.code} – ${asset.name}`} onClose={onClose} width={680}
      footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy} onClick={save}>Điều chuyển</button>
      </>}>
      <div className="muted small">
        Áp dụng từ đầu tháng của ngày điều chuyển (chưa trích khấu hao từ tháng này). Các tháng trước vẫn tính vào bộ phận, TK chi phí cũ.
        Hiện tại: {String(asset.department ?? '—')} · TK {String(asset.expense_account ?? '')}.
      </div>
      <div className="form-grid">
        <label className="fld"><span>Ngày điều chuyển<i className="req">*</i></span><DateInput value={date} onChange={setDate} /></label>
        <label className="fld span2"><span>Bộ phận sử dụng mới</span><input className="inp" value={dept} onChange={(e) => setDept(e.target.value)} /></label>
        <label className="fld"><span>TK chi phí<i className="req">*</i></span><Combo value={exp} options={expOpts} onChange={setExp} showValue /></label>
        <label className="fld"><span>Vụ việc</span><Combo value={job} options={jobOpts} onChange={setJob} allowClear /></label>
        <label className="fld"><span>Lý do</span><input className="inp" value={reason} onChange={(e) => setReason(e.target.value)} /></label>
        {tool && (
          <label className="fld"><span>Số lượng điều chuyển (có {qtyText(total, asset.unit)})</span><MoneyInput value={qty} onChange={setQty} decimals={0} /></label>
        )}
        {partial && (
          <label className="fld"><span>Mã CCDC tách</span><input className="inp" value={newCode} placeholder={`${asset.code}-1, -2…`} onChange={(e) => setNewCode(e.target.value)} /></label>
        )}
      </div>
      {partial && (
        <div className="muted small">
          Điều chuyển một phần: {qtyText(qty, asset.unit)} được tách thành CCDC mới ở bộ phận mới, giá trị và số đã phân bổ chia theo tỷ lệ số lượng,
          hai bên phân bổ tiếp trong cùng số kỳ còn lại. Trong tháng bắt đầu phân bổ thì chia thẳng giá trị. Không lập chứng từ.
        </div>
      )}
      {!!h?.splits?.length && (
        <>
          <div className="section-title">Các lần tách theo số lượng</div>
          <table className="plain-table">
            <thead><tr><th>Ngày</th><th>CCDC tách</th><th className="r">Số lượng</th><th>Bộ phận</th><th className="r">Giá trị</th><th>Ghi giảm</th></tr></thead>
            <tbody>
              {h.splits.map((x) => (
                <tr key={x.id}><td>{fmtDate(x.split_date)}</td><td>{x.code}</td><td className="r">{qtyText(x.quantity, x.unit)}</td><td>{x.department ?? '—'}</td>
                  <td className="r">{fmtMoney(x.original_cost)}</td><td>{x.disposal_date ? fmtDate(x.disposal_date) : ''}</td></tr>
              ))}
            </tbody>
          </table>
          <div className="muted small">Huỷ tách: chọn CCDC tách trong danh mục, bấm Huỷ tách.</div>
        </>
      )}
      {!!h?.transfers.length && (
        <>
          <div className="section-title">Các lần điều chuyển</div>
          <table className="plain-table">
            <thead><tr><th>Từ tháng</th><th>Bộ phận</th><th>TK chi phí</th><th>Vụ việc</th><th>Lý do</th></tr></thead>
            <tbody>
              {h.transfers.map((x) => (
                <tr key={x.id}><td>{monthText(x.month)}</td><td>{x.old_department ?? '—'} → {x.new_department ?? '—'}</td>
                  <td>{x.old_expense_account} → {x.new_expense_account}</td><td>{x.old_job_code ?? '—'} → {x.new_job_code ?? '—'}</td><td>{x.reason}</td></tr>
              ))}
            </tbody>
          </table>
          <button className="btn btn-sm" onClick={undoLast}><Undo2 size={14} /> Huỷ lần gần nhất</button>
        </>
      )}
    </Dialog>
  );
}

/** Chuyển TSCĐ thuê tài chính thành TSCĐ sở hữu (hết hạn thuê, được chuyển giao quyền sở hữu); đã chuyển thì xem và huỷ. */
function LeaseDialog({ asset, onClose, onDone }: { asset: AssetRow; onClose: () => void; onDone: () => void }) {
  const converted = !!asset.converted_month;
  const [date, setDate] = useState<string | null>(isoToday());
  const [assetAcc, setAssetAcc] = useState<string | null>(null);
  const [depAcc, setDepAcc] = useState<string | null>(null);
  const [extra, setExtra] = useState<number | null>(null);
  const [credit, setCredit] = useState<string | null>('1121');
  const [partner, setPartner] = useState<string | null>(null);
  const [months, setMonths] = useState<number | null>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const assetOpts = useAccountOptions(['211']);
  const depOpts = useAccountOptions(['2141']);
  const creditOpts = useAccountOptions(['111', '112', '331', '341', '338']);
  const accounts = useCatalog('accounts');
  const partners = useCatalog('partners');
  const partnerOpts = useMemo<ComboOption[]>(() => partners.filter((p) => p.is_active).map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);
  const needsPartner = !!extra && (accounts.find((a) => a.code === credit)?.track_partner ?? false);
  useEffect(() => {
    if (!assetAcc && assetOpts.length) setAssetAcc(assetOpts.find((o) => o.value === '2112')?.value ?? assetOpts[0].value);
    if (!depAcc && depOpts.length) setDepAcc(depOpts.find((o) => o.value === '2141')?.value ?? depOpts[0].value);
  }, [assetOpts, depOpts, assetAcc, depAcc]);

  async function save() {
    setErr('');
    if (!date || !assetAcc || !depAcc) return setErr('Nhập ngày, TK nguyên giá và TK hao mòn mới.');
    if (extra && !credit) return setErr('Có giá mua lại: chọn TK đối ứng.');
    if (needsPartner && !partner) return setErr(`TK ${credit} theo dõi theo đối tượng: chọn bên cho thuê.`);
    setBusy(true);
    try {
      const r = await post<{ voucher_id: number }>(`/assets/${asset.id}/convert-lease`, {
        date, asset_account: assetAcc, dep_account: depAcc, extra_cost: extra || null, credit_account: extra ? credit : null,
        partner_id: partner ? Number(partner) : null, remaining_months: extra && months ? months : null, description: null,
      });
      toast('Đã chuyển TSCĐ thuê tài chính thành TSCĐ sở hữu.');
      onDone();
      openVoucher(r.voucher_id);
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  async function undo() {
    if (!(await confirmDialog(<>Huỷ chuyển sở hữu <b>{asset.code}</b>? Chứng từ {asset.converted_voucher_no} bị xoá, tài sản trở lại TK {asset.lease_account}.</>,
      { danger: true, okText: 'Huỷ chuyển' }))) return;
    try {
      await del(`/assets/${asset.id}/convert-lease`);
      toast('Đã huỷ chuyển sở hữu.');
      onDone();
    } catch (e) {
      setErr(errorText(e));
    }
  }

  return (
    <Dialog title={`Chuyển TSCĐ thuê tài chính thành sở hữu — ${asset.code} ${asset.name}`} onClose={onClose} width={700}
      footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Đóng</button>
        {converted
          ? <button className="btn" disabled={busy} onClick={undo}><Undo2 size={15} /> Huỷ chuyển sở hữu</button>
          : <button className="btn btn-primary" disabled={busy} onClick={save}>Chuyển sở hữu</button>}
      </>}>
      {converted ? (
        <div className="muted">
          Đã chuyển từ tháng {monthText(asset.converted_month)} (ngày {fmtDate(asset.converted_date)}), chứng từ{' '}
          <a className="link" onClick={() => openVoucher(asset.converted_voucher_id)}>{asset.converted_voucher_no}</a>: TK {asset.lease_account} → {asset.asset_account},
          hao mòn → {asset.dep_account}. Các tháng trước tháng chuyển vẫn khấu hao ghi Có TK hao mòn thuê tài chính.
        </div>
      ) : (
        <>
          <div className="muted small">
            Hết hạn thuê, được chuyển giao quyền sở hữu. Áp dụng từ đầu tháng của ngày chuyển: phải trích khấu hao đủ các tháng trước, chưa trích từ tháng này.
            Chứng từ: Nợ TK nguyên giá mới / Có {asset.asset_account} {fmtMoney(asset.original_cost ?? 0)}; Nợ {asset.dep_account} / Có TK hao mòn mới
            (hao mòn luỹ kế đến hết tháng trước); giá mua lại (nếu có) Nợ TK nguyên giá mới / Có TK đối ứng — tăng nguyên giá, khấu hao trong số tháng còn lại.
          </div>
          <div className="form-grid">
            <label className="fld"><span>Ngày chuyển<i className="req">*</i></span><DateInput value={date} onChange={setDate} /></label>
            <label className="fld"><span>TK nguyên giá mới<i className="req">*</i></span><Combo value={assetAcc} options={assetOpts} onChange={setAssetAcc} showValue /></label>
            <label className="fld"><span>TK hao mòn mới<i className="req">*</i></span><Combo value={depAcc} options={depOpts} onChange={setDepAcc} showValue /></label>
            <label className="fld"><span>Giá mua lại (nếu có)</span><MoneyInput value={extra} onChange={setExtra} /></label>
            <label className="fld"><span>TK đối ứng giá mua lại</span><Combo value={credit} options={creditOpts} onChange={setCredit} showValue disabled={!extra} /></label>
            <label className="fld"><span>Số tháng KH còn lại</span><MoneyInput value={months} onChange={setMonths} decimals={0} disabled={!extra} /></label>
            <label className="fld span3"><span>Bên cho thuê{needsPartner && <i className="req">*</i>}</span><Combo value={partner} options={partnerOpts} onChange={setPartner} allowClear /></label>
          </div>
          <div className="muted small">Số tháng khấu hao còn lại để trống = theo lịch khấu hao hiện tại.</div>
        </>
      )}
    </Dialog>
  );
}
