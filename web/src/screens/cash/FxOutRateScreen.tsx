import { useEffect, useState } from 'react';
import { Calculator, RefreshCw } from 'lucide-react';
import { toast } from '../../components/ui';
import { errorText } from '../../lib/api';
import { fmtDate, fmtDateTime, isoYearStart } from '../../lib/format';
import { can } from '../../lib/session';
import { FxBookRecalcDialog, fetchFxBookState, type FxBookState } from '../system/FxBookRecalcDialog';

/**
 * Tính tỷ giá xuất quỹ (tỷ giá ghi sổ bình quân của quỹ / tài khoản ngoại tệ khi chi ra): trạng thái — cách ghi tỷ giá của đơn vị, từ ngày nào cần tính lại theo
 * loại tiền, lần tính gần nhất — và mở hộp tính lại (xem trước rồi ghi sổ chênh lệch 515 / 635).
 */
export function FxOutRateScreen() {
  const [st, setSt] = useState<FxBookState | null>(null);
  const [open, setOpen] = useState<{ from: string; currency: string | null } | null>(null);
  const load = () => fetchFxBookState().then(setSt, (e) => toast(errorText(e), 'error'));
  useEffect(() => { void load(); }, []);
  const book = st?.mode === 'book';
  return (
    <div className="page-pad">
      <div className="toolbar" style={{ padding: 0, marginBottom: 10 }}>
        <button className="btn btn-primary" disabled={!book || !can('voucher.post')} onClick={() => setOpen({ from: st?.dirty_from ?? isoYearStart(), currency: null })}>
          <Calculator size={14} /> Tính tỷ giá xuất quỹ</button>
        <button className="btn" onClick={() => void load()} title="Tải lại"><RefreshCw size={14} /></button>
      </div>
      {st && !book && (
        <div className="card">
          <b>Đơn vị đang ghi theo tỷ giá giao dịch.</b>
          <p className="muted">Chi ngoại tệ ghi theo tỷ giá ngày chứng từ; chênh lệch tỷ giá được đánh giá lại cuối kỳ ở <a href="#/gl/period-end">Thực hiện cuối kỳ</a>.
            Muốn tính tỷ giá xuất quỹ (tỷ giá ghi sổ bình quân, chênh lệch ghi ngay khi chi) thì đổi cách ghi tỷ giá ở <a href="#/sys/settings">Tuỳ chọn đơn vị</a>.</p>
        </div>
      )}
      {st && book && (
        <div className="card">
          <b>Đơn vị ghi theo tỷ giá ghi sổ (bình quân).</b>
          <p className="muted">Chi tiền ngoại tệ, trả nợ ngoại tệ ghi theo tỷ giá ghi sổ bình quân của quỹ / tài khoản; chênh lệch với tỷ giá thực tế ghi ngay 515 / 635.
            Khi sửa / xoá chứng từ ngoại tệ cũ, cần tính lại từ ngày đó.</p>
          {st.dirty_from
            ? <p><b style={{ color: "var(--err)" }}>Cần tính lại từ ngày {fmtDate(st.dirty_from)}</b>{(st.currencies ?? []).length > 0 && <> — {(st.currencies ?? []).map((c) => (
                <button key={c.currency} className="link-btn" style={{ marginLeft: 6 }} onClick={() => setOpen({ from: c.dirty_from, currency: c.currency })}>{c.currency} từ {fmtDate(c.dirty_from)}</button>))}</>}</p>
            : <p>Tỷ giá ghi sổ đã tính đủ.</p>}
          {st.recalc_at && <p className="muted small">Lần tính gần nhất: {fmtDateTime(st.recalc_at)}{st.recalc_by_name ? ` — ${st.recalc_by_name}` : ''}</p>}
        </div>
      )}
      {open && <FxBookRecalcDialog from={open.from} currency={open.currency} autoPreview onClose={() => { setOpen(null); void load(); }} onDone={() => void load()} />}
    </div>
  );
}
