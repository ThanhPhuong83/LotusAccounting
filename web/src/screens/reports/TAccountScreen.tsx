import { useEffect, useMemo, useState } from 'react';
import { BookOpenText } from 'lucide-react';
import { Combo } from '../../components/inputs';
import { toast } from '../../components/ui';
import { errorText, get } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { drillTo, takeDrill } from '../../lib/drill';
import { fmtDate, fmtMoney } from '../../lib/format';
import { ReportFrame, presetRange, type Range } from './ReportFrame';

type Side = { contra: string; contra_name: string | null; amount: number; vouchers: number; inside: boolean };
type Data = { account: string; name: string; opening: number; debit_total: number; credit_total: number; closing: number; debit: Side[]; credit: Side[] };
type Params = Range & { account: string | null; contra_level: number };

const bal = (v: number) => (v >= 0 ? `Nợ ${fmtMoney(v)}` : `Có ${fmtMoney(-v)}`);

/** Sổ chữ T của một tài khoản: số dư đầu kỳ, bên Nợ / bên Có gộp theo TK đối ứng, số dư cuối kỳ; bấm TK đối ứng mở sổ chi tiết. */
export function TAccountScreen() {
  const accounts = useCatalog('accounts');
  const [params, setParams] = useState<Params>(() => ({ ...presetRange('year'), account: '111', contra_level: 0, ...(takeDrill<Partial<Params>>('gl/t-account') ?? {}) }));
  const [data, setData] = useState<Data | null>(null);
  const [loading, setLoading] = useState(false);
  const [ranAt, setRanAt] = useState<Date | null>(null);
  async function run() {
    if (!params.account) return;
    setLoading(true);
    try {
      setData(await get<Data>('/reports/t-account', { account: params.account, from: params.from, to: params.to, contraLevel: params.contra_level || undefined }));
      setRanAt(new Date());
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  }
  useEffect(() => { void run(); }, []); // eslint-disable-line react-hooks/exhaustive-deps
  const accountOpts = useMemo(() => accounts.map((a) => ({ value: a.code, label: a.name })), [accounts]);
  const ledger = () => drillTo('gl/account-ledger', { account: params.account, from: params.from, to: params.to });

  const side = (rows: Side[], total: number, title: string) => (
    <div style={{ flex: 1, minWidth: 0 }}>
      <table className="plain-table">
        <thead><tr><th colSpan={3} className="center">{title}</th></tr><tr><th style={{ width: 90 }}>TK đối ứng</th><th>Tên tài khoản</th><th className="num">Số tiền</th></tr></thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.contra} title={`${r.vouchers} chứng từ${r.inside ? ' — đối ứng nội bộ trong cùng tài khoản' : ''}`}>
              <td>{r.contra ? <span className="link" title="Xem chứng từ đối ứng với tài khoản này" onClick={() => drillTo('gl/register', { account: params.account, contra: r.contra, from: params.from, to: params.to })}>{r.contra}</span> : '—'}</td>
              <td className={r.inside ? 'muted' : undefined}>{r.contra_name}{r.inside ? ' (nội bộ)' : ''}</td>
              <td className="num">{fmtMoney(r.amount)}</td>
            </tr>
          ))}
          {rows.length === 0 && <tr><td colSpan={3} className="muted center">Không phát sinh</td></tr>}
        </tbody>
        <tfoot><tr><td colSpan={2}><b>Cộng phát sinh</b></td><td className="num"><b>{fmtMoney(total)}</b></td></tr></tfoot>
      </table>
    </div>
  );

  return (
    <ReportFrame
      screenKey="gl/t-account" params={params} setParams={setParams} onRun={run} loading={loading} ranAt={ranAt}
      extra={
        <>
          <label className="tb-field">Tài khoản <span style={{ width: 220 }}><Combo value={params.account} options={accountOpts} showValue dropdownWidth={380} onChange={(v) => setParams({ ...params, account: v })} /></span></label>
          <label className="tb-field">TK đối ứng
            <select className="inp tb-select" value={params.contra_level} onChange={(e) => setParams({ ...params, contra_level: Number(e.target.value) })}>
              <option value={0}>Chi tiết</option><option value={3}>Cấp 1 (3 số)</option><option value={4}>Cấp 2 (4 số)</option>
            </select>
          </label>
          <button className="btn btn-sm" onClick={ledger}><BookOpenText size={14} /> Sổ chi tiết</button>
        </>
      }
    >
      <div className="report-head">
        <h2>SỔ CHỮ T — TÀI KHOẢN {data?.account ?? params.account} {data ? `· ${data.name}` : ''}</h2>
        <div className="muted">Từ ngày {fmtDate(params.from)} đến ngày {fmtDate(params.to)}</div>
      </div>
      {data && (
        <div className="pad">
          <div style={{ marginBottom: 8 }}>Số dư đầu kỳ: <b>{bal(data.opening)}</b></div>
          <div style={{ display: 'flex', gap: 16, alignItems: 'flex-start' }}>
            {side(data.debit, data.debit_total, 'NỢ')}
            {side(data.credit, data.credit_total, 'CÓ')}
          </div>
          <div style={{ marginTop: 8 }}>Số dư cuối kỳ: <b>{bal(data.closing)}</b></div>
        </div>
      )}
    </ReportFrame>
  );
}
