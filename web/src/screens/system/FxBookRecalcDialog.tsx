import { useEffect, useState } from 'react';
import { createRoot } from 'react-dom/client';
import { Calculator, Eye } from 'lucide-react';
import { DateInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { errorText, get, post } from '../../lib/api';
import { fmtDate, fmtDateTime, fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';
import { openVoucher } from '../cash/CashScreens';

// ================================================================ Tính lại tỷ giá ghi sổ (đơn vị dùng tỷ giá ghi sổ)

type Change = {
  voucher_id: number; voucher_type: string; voucher_no: string; posting_date: string; currency: string; status: string;
  old_net: number; new_net: number; old_vnd: number; new_vnd: number;
};
type Skip = { voucher_id: number; voucher_type: string; voucher_no: string; posting_date: string; reason: string };
type Result = {
  from: string; to: string | null; apply: boolean; checked: number; changed: Change[]; skipped: Skip[]; revaluations: string[]; dirty_from: string | null;
  /** Có chứng từ ngoại tệ đổi trong lúc đang tính (từ ngày này) — dấu "cần tính lại" giữ lại. */
  changed_from?: string | null;
  /** null = mọi loại tiền. */
  currency?: string | null;
};
/** Dấu "cần tính lại từ ngày" của từng loại tiền (các loại tiền độc lập — tính lại riêng được). */
export type FxDirty = { currency: string; dirty_from: string };
/** Dấu "cần tính lại từ ngày" (CSDL tự đặt khi bút toán ngoại tệ đổi trước chứng từ ngoại tệ sau) + lần tính lại gần nhất. */
export type FxBookState = { mode: string; dirty_from: string | null; recalc_at: string | null; recalc_by_name: string | null; currencies?: FxDirty[] };

export const fetchFxBookState = () => get<FxBookState>('/fx-book/state');

/** Lỗ (+) / lãi (−) ròng của dòng chênh lệch. */
const netText = (v: number) => (v === 0 ? '—' : v > 0 ? `lỗ ${fmtMoney(v)}` : `lãi ${fmtMoney(-v)}`);

/**
 * Sửa / xoá / thêm chứng từ ngoại tệ cũ làm đổi số dư → tỷ giá ghi sổ của các chứng từ sau không còn đúng: tính lại lần lượt từ ngày chọn.
 * Xem trước (không lưu) rồi mới tính lại thật.
 */
export function FxBookRecalcDialog({ from: initFrom, currency: initCur, autoPreview, onClose, onDone }:
  { from: string; currency?: string | null; autoPreview?: boolean; onClose: () => void; onDone?: () => void }) {
  const [from, setFrom] = useState<string | null>(initFrom);
  /** '' = mọi loại tiền. */
  const [cur, setCur] = useState(initCur ?? '');
  const [to, setTo] = useState<string | null>(null);
  const [res, setRes] = useState<Result | null>(null);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const [state, setState] = useState<FxBookState | null>(null);

  async function run(apply: boolean) {
    if (!from) return;
    if (apply && !(await confirmDialog(<>Tính lại tỷ giá ghi sổ và ghi lại sổ cái <b>{res?.changed.length ?? 0}</b> chứng từ{cur ? <> {cur}</> : ''} từ ngày <b>{fmtDate(from)}</b>?</>,
      { okText: 'Tính lại' }))) return;
    setBusy(true);
    setErr('');
    try {
      const r = await post<Result>('/fx-book/recalc', { from, to, apply, currency: cur || null });
      setRes(r);
      fetchFxBookState().then(setState, () => {});
      if (apply) {
        toast(r.changed.length ? `Đã tính lại ${r.changed.length} chứng từ.` : 'Không chứng từ nào thay đổi.');
        onDone?.();
      }
      if (r.changed_from) toast(`Có chứng từ ngoại tệ thay đổi trong lúc đang tính (từ ${fmtDate(r.changed_from)}) — cần tính lại.`, 'error');
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  useEffect(() => {
    if (autoPreview) run(false);
    else fetchFxBookState().then(setState, () => {});
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const done = res?.apply === true;
  const dirty = state?.currencies ?? [];
  const curOptions = [...new Set([...dirty.map((d) => d.currency), ...(initCur ? [initCur] : []), ...(cur ? [cur] : [])])].sort();
  const pick = (c: string, d: string | null) => { setCur(c); if (d) setFrom(d.slice(0, 10)); setTo(null); setRes(null); };
  return (
    <Dialog title="Tính lại tỷ giá ghi sổ" onClose={onClose} width={860}
      footer={<>{err ? <div className="form-error grow">{err}</div> : <span className="grow muted small">{done ? 'Đã tính lại — kết quả bên trên.' : 'Xem trước không thay đổi dữ liệu.'}</span>}
        <button className="btn" disabled={busy || !from} onClick={() => run(false)}><Eye size={14} /> Xem trước</button>
        <button className="btn btn-primary" disabled={busy || !res || res.apply || res.changed.length === 0} onClick={() => run(true)}>
          <Calculator size={14} /> Tính lại{res && !res.apply && res.changed.length > 0 ? ` (${res.changed.length})` : ''}
        </button></>}>
      <div className="form-grid">
        <label className="fld"><span>Từ ngày hạch toán</span><DateInput value={from} onChange={(v) => { setFrom(v); setRes(null); }} /></label>
        <label className="fld"><span>Đến ngày (trống = đến chứng từ cuối)</span><DateInput value={to} onChange={(v) => { setTo(v); setRes(null); }} /></label>
        <label className="fld"><span>Loại tiền</span>
          <select value={cur} onChange={(e) => { setCur(e.target.value); setRes(null); }}>
            <option value="">Mọi loại tiền</option>
            {curOptions.map((c) => <option key={c} value={c}>{c}</option>)}
          </select>
        </label>
      </div>
      {state?.dirty_from ? (
        <div className="check-strip warn">
          <span>Số dư ngoại tệ đã đổi (sửa, xoá, huỷ hoặc ghi lùi ngày chứng từ ngoại tệ) — cần tính lại{' '}
            {dirty.length > 0
              ? dirty.map((d, k) => (
                <span key={d.currency}>{k > 0 ? '; ' : ''}<b>{d.currency}</b> từ <b>{fmtDate(d.dirty_from)}</b>
                  {(cur !== d.currency || from !== d.dirty_from.slice(0, 10)) && <> (<button className="link-btn" onClick={() => pick(d.currency, d.dirty_from)}>chỉ tính {d.currency}</button>)</>}
                </span>))
              : <>từ ngày <b>{fmtDate(state.dirty_from)}</b></>}
          </span>
          {(cur !== '' || from !== state.dirty_from.slice(0, 10)) && <> · <button className="link-btn" onClick={() => pick('', state.dirty_from)}>Mọi loại tiền từ {fmtDate(state.dirty_from)}</button></>}
        </div>
      ) : state?.mode === 'book' && (
        <div className="check-strip ok">Tỷ giá ghi sổ đã khớp{state.recalc_at ? ` — tính lại lần cuối ${fmtDateTime(state.recalc_at)}${state.recalc_by_name ? `, ${state.recalc_by_name}` : ''}` : ''}.</div>
      )}
      <p className="muted small">
        Chạy lần lượt các chứng từ ngoại tệ (tiền, tổng hợp, mua, bán) từ ngày chọn theo thứ tự ngày hạch toán: quy đổi lại vế chi tiền ngoại tệ, thu hồi phải thu,
        trả nợ phải trả theo tỷ giá ghi sổ tại thời điểm đó, lập lại dòng chênh lệch 515 / 635 và ghi lại sổ cái. Dùng sau khi sửa, xoá hoặc thêm chứng từ ngoại tệ
        có ngày cũ. Gặp chứng từ cần sửa thuộc kỳ đã khoá sổ thì phần mềm dừng, không ghi gì: mở khoá kỳ đó hoặc chọn từ ngày sau kỳ khoá sổ.
      </p>
      {res?.changed_from && (
        <div className="check-strip warn">
          Trong lúc đang tính có chứng từ ngoại tệ được lưu / sửa / xoá từ ngày <b>{fmtDate(res.changed_from)}</b> — kết quả có thể chưa gồm chúng,
          vẫn cần tính lại từ ngày đó.
        </div>
      )}
      {res && (
        <>
          <div style={{ margin: '8px 0' }}>
            {done ? 'Đã tính lại' : 'Sẽ tính lại'} <b>{res.changed.length}</b> / {res.checked} chứng từ{res.currency ? ` ${res.currency}` : ''} có vế theo tỷ giá ghi sổ
            {res.to ? <> từ {fmtDate(res.from)} đến {fmtDate(res.to)}</> : <> từ {fmtDate(res.from)}</>}.
          </div>
          {res.changed.length > 0 && (
            <div style={{ maxHeight: 320, overflow: 'auto' }}>
              <table className="plain-table">
                <thead><tr><th>Ngày</th><th>Chứng từ</th><th>Loại tiền</th><th className="num">VNĐ các dòng (cũ)</th><th className="num">VNĐ các dòng (mới)</th>
                  <th className="num">Chênh lệch cũ</th><th className="num">Chênh lệch mới</th><th /></tr></thead>
                <tbody>
                  {res.changed.map((c) => (
                    <tr key={c.voucher_id}>
                      <td>{fmtDate(c.posting_date)}</td>
                      <td><span className="link" onClick={() => openVoucher(c.voucher_type, c.voucher_id)}>{c.voucher_no}</span></td>
                      <td>{c.currency}</td>
                      <td className="num">{fmtMoney(c.old_vnd)}</td>
                      <td className="num">{fmtMoney(c.new_vnd)}</td>
                      <td className="num">{netText(c.old_net)}</td>
                      <td className="num"><b>{netText(c.new_net)}</b></td>
                      <td className="muted small">{c.status === 'posted' ? '' : 'nháp'}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
          {res.skipped.length > 0 && (
            <div className="muted small" style={{ marginTop: 8 }}>
              Không tính lại: {res.skipped.map((s) => `${s.voucher_no} (${fmtDate(s.posting_date)}) — ${s.reason}`).join('; ')}.
            </div>
          )}
          {res.revaluations.length > 0 && (
            <div className="form-error" style={{ marginTop: 8 }}>
              Đã có chứng từ đánh giá tỷ giá cuối kỳ tháng {res.revaluations.join(', ')} lập trên số dư cũ — {done ? 'chạy lại' : 'sau khi tính lại, chạy lại'} bước
              Đánh giá tỷ giá ở Thực hiện cuối kỳ các tháng đó.
            </div>
          )}
        </>
      )}
    </Dialog>
  );
}

/** Mở hộp tính lại ngoài cây giao diện hiện tại (dùng sau khi lưu chứng từ — màn sửa chứng từ đã đóng). Tự xem trước. */
export function openFxBookRecalc(from: string, onClose?: () => void, currency?: string | null) {
  const host = document.createElement('div');
  document.body.appendChild(host);
  const root = createRoot(host);
  const close = () => {
    root.unmount();
    host.remove();
    onClose?.();
  };
  root.render(<FxBookRecalcDialog from={from} currency={currency} autoPreview onClose={close} />);
}

/**
 * Sau khi xoá / ghi sổ / bỏ ghi sổ / huỷ chứng từ ngoại tệ: nếu đơn vị dùng tỷ giá ghi sổ và CSDL đã đánh dấu cần tính lại
 * (có chứng từ ngoại tệ sau ngày đó) thì hỏi mở hộp tính lại. Chứng từ VND bỏ qua, không gọi máy chủ.
 */
export async function promptFxBookRecalc(currency?: string | null) {
  if (currency !== undefined && (!currency || currency === 'VND')) return;
  if (!can('voucher.post')) return;
  let st: FxBookState;
  try {
    st = await fetchFxBookState();
  } catch {
    return;
  }
  if (st.mode !== 'book' || !st.dirty_from) return;
  // Biết loại tiền của chứng từ vừa đổi: chỉ hỏi khi chính loại tiền đó cần tính lại, tính lại riêng loại tiền đó.
  const own = currency ? st.currencies?.find((d) => d.currency === currency.trim()) : undefined;
  if (currency && st.currencies && !own) return;
  const from = (own?.dirty_from ?? st.dirty_from).slice(0, 10);
  if (await confirmDialog(<>Số dư ngoại tệ đã đổi: tỷ giá ghi sổ của các chứng từ {own ? own.currency : 'ngoại tệ'} từ ngày <b>{fmtDate(from)}</b> cần tính lại. Xem trước và tính lại ngay?</>,
    { title: 'Tỷ giá ghi sổ', okText: 'Xem trước', cancelText: 'Để sau' })) openFxBookRecalc(from, undefined, own?.currency);
}

/** Ngày bắt đầu tính lại sau khi lưu chứng từ: ngày hạch toán sớm hơn giữa bản cũ và bản mới. */
export const recalcFrom = (saved: string, original: string | null) => (original && original < saved ? original : saved).slice(0, 10);
