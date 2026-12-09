import { useEffect, useState } from 'react';
import { createRoot } from 'react-dom/client';
import { Calculator, Eye } from 'lucide-react';
import { DateInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { errorText, post } from '../../lib/api';
import { fmtDate, fmtMoney } from '../../lib/format';
import { openVoucher } from '../cash/CashScreens';

// ================================================================ Tính lại tỷ giá ghi sổ (đơn vị dùng tỷ giá ghi sổ)

type Change = {
  voucher_id: number; voucher_type: string; voucher_no: string; posting_date: string; currency: string; status: string;
  old_net: number; new_net: number; old_vnd: number; new_vnd: number;
};
type Skip = { voucher_id: number; voucher_type: string; voucher_no: string; posting_date: string; reason: string };
type Result = { from: string; to: string | null; apply: boolean; checked: number; changed: Change[]; skipped: Skip[]; revaluations: string[] };

/** Lỗ (+) / lãi (−) ròng của dòng chênh lệch. */
const netText = (v: number) => (v === 0 ? '—' : v > 0 ? `lỗ ${fmtMoney(v)}` : `lãi ${fmtMoney(-v)}`);

/**
 * Sửa / xoá / thêm chứng từ ngoại tệ cũ làm đổi số dư → tỷ giá ghi sổ của các chứng từ sau không còn đúng: tính lại lần lượt từ ngày chọn.
 * Xem trước (không lưu) rồi mới tính lại thật.
 */
export function FxBookRecalcDialog({ from: initFrom, autoPreview, onClose, onDone }: { from: string; autoPreview?: boolean; onClose: () => void; onDone?: () => void }) {
  const [from, setFrom] = useState<string | null>(initFrom);
  const [to, setTo] = useState<string | null>(null);
  const [res, setRes] = useState<Result | null>(null);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');

  async function run(apply: boolean) {
    if (!from) return;
    if (apply && !(await confirmDialog(<>Tính lại tỷ giá ghi sổ và ghi lại sổ cái <b>{res?.changed.length ?? 0}</b> chứng từ từ ngày <b>{fmtDate(from)}</b>?</>,
      { okText: 'Tính lại' }))) return;
    setBusy(true);
    setErr('');
    try {
      const r = await post<Result>('/fx-book/recalc', { from, to, apply });
      setRes(r);
      if (apply) {
        toast(r.changed.length ? `Đã tính lại ${r.changed.length} chứng từ.` : 'Không chứng từ nào thay đổi.');
        onDone?.();
      }
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  useEffect(() => {
    if (autoPreview) run(false);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const done = res?.apply === true;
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
      </div>
      <p className="muted small">
        Chạy lần lượt các chứng từ ngoại tệ (tiền, tổng hợp, mua, bán) từ ngày chọn theo thứ tự ngày hạch toán: quy đổi lại vế chi tiền ngoại tệ, thu hồi phải thu,
        trả nợ phải trả theo tỷ giá ghi sổ tại thời điểm đó, lập lại dòng chênh lệch 515 / 635 và ghi lại sổ cái. Dùng sau khi sửa, xoá hoặc thêm chứng từ ngoại tệ
        có ngày cũ. Kỳ đã khoá sổ không tính lại.
      </p>
      {res && (
        <>
          <div style={{ margin: '8px 0' }}>
            {done ? 'Đã tính lại' : 'Sẽ tính lại'} <b>{res.changed.length}</b> / {res.checked} chứng từ có vế theo tỷ giá ghi sổ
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
export function openFxBookRecalc(from: string) {
  const host = document.createElement('div');
  document.body.appendChild(host);
  const root = createRoot(host);
  const close = () => {
    root.unmount();
    host.remove();
  };
  root.render(<FxBookRecalcDialog from={from} autoPreview onClose={close} />);
}

/** Ngày bắt đầu tính lại sau khi lưu chứng từ: ngày hạch toán sớm hơn giữa bản cũ và bản mới. */
export const recalcFrom = (saved: string, original: string | null) => (original && original < saved ? original : saved).slice(0, 10);
