import { Dialog } from '../../components/ui';
import { fmtDateTime, fmtMoney } from '../../lib/format';
import { openDoc } from './agentLinks';

/** Chứng từ agent lập trong 90 ngày: giữ nguyên, phải sửa, bị xoá (261) — căn cứ chọn mức tự động. */
export type AgentQuality = {
  agent: string; total: number; kept: number; edited: number; deleted: number; pending: number; kept_pct: number | null;
  fields: { name: string; count: number }[];
  docs: { voucher_id: number | null; voucher_type: string; voucher_no: string; created_at: string; state: 'edited' | 'deleted'; fields: string[] }[];
};

export const qualityText = (q: AgentQuality) => `90 ngày qua lập ${q.total} chứng từ: ${q.kept_pct === null ? `${q.pending} chưa xử lý` : `giữ nguyên ${q.kept}/${q.kept + q.edited + q.deleted} (${fmtMoney(q.kept_pct, 1)}%)`}`;

export function AgentQualityDialog({ name, q, onClose }: { name: string; q: AgentQuality; onClose: () => void }) {
  return (
    <Dialog title={`${name}: chứng từ đã lập trong 90 ngày`} onClose={onClose} width={860} footer={<><span className="grow muted small">Sửa diễn giải không tính là phải sửa. Tối đa 100 chứng từ gần nhất.</span><button className="btn" onClick={onClose}>Đóng</button></>}>
      <p data-testid="quality-sum">Lập <b>{q.total}</b>: giữ nguyên <b>{q.kept}</b>, phải sửa <b>{q.edited}</b>, đã xoá hoặc huỷ <b>{q.deleted}</b>, chưa xử lý <b>{q.pending}</b>.{q.kept_pct !== null && <> Tỷ lệ giữ nguyên <b>{fmtMoney(q.kept_pct, 1)}%</b>.</>}</p>
      {q.fields.length > 0 && <p>Hay phải sửa: {q.fields.slice(0, 6).map((f) => `${f.name} (${f.count})`).join(', ')}.</p>}
      {q.docs.length > 0 && (
        <table className="plain-table" data-testid="quality-docs">
          <thead><tr><th>Chứng từ</th><th>Agent lập lúc</th><th>Tình trạng</th><th>Đã sửa</th></tr></thead>
          <tbody>
            {q.docs.map((d) => (
              <tr key={`${d.voucher_no}:${d.created_at}`}>
                <td>{d.voucher_id ? <button type="button" className="link-btn" onClick={() => openDoc(d.voucher_type, d.voucher_id)}>{d.voucher_no}</button> : d.voucher_no}</td>
                <td>{fmtDateTime(d.created_at)}</td>
                <td><span className={'badge ' + (d.state === 'deleted' ? 'badge-err' : 'badge-warn')}>{d.state === 'deleted' ? 'Đã xoá / huỷ' : 'Phải sửa'}</span></td>
                <td>{d.fields.join(', ')}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </Dialog>
  );
}
