import { useEffect, useMemo, useState } from 'react';
import { CalendarCheck, FileSignature, FileText, LifeBuoy, Mail, Plus, RefreshCw, ShoppingCart, Target, UserPlus, Wrench } from 'lucide-react';
import { Combo, type ComboOption } from '../../components/inputs';
import { toast } from '../../components/ui';
import { errorText, get } from '../../lib/api';
import { useCatalog } from '../../lib/catalog';
import { takeDrill } from '../../lib/drill';
import { fmtDate, fmtDateTime, fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';
import { openApprovalDoc } from '../system/ApprovalScreens';
import { CaseDialog, useCaseMeta } from './CrmCaseScreens';
import { SEG, type Segment } from './CrmExtraScreens';
import { KINDS, OpportunityDialog } from './CrmScreens';

/** Hồ sơ khách hàng 360° (229). */
type Item = {
  at: string; kind: string; ref_type: string | null; ref_id: number | null; title: string; detail: string | null; amount: number | null; status: string | null;
  user_name: string | null;
};
type Data = {
  partner: {
    id: number; code: string; name: string; tax_code: string | null; address: string | null; phone: string | null; email: string | null; contact_person: string | null;
    is_customer: boolean; is_supplier: boolean; is_active: boolean; group_name: string | null; credit_limit: number | null; payment_terms_days: number | null;
  };
  kpi: {
    revenue_12m: number | null; prev_revenue_12m: number | null; growth: number | null; orders_12m: number | null; avg_order: number | null; first_date: string | null;
    last_date: string | null; recency_days: number | null; receivable: number | null; segment: Segment | null; open_opps: number; weighted: number; open_cases: number;
    breached_cases: number; last_contact: string | null; next_activity: string | null; satisfaction: number | null;
  };
  contacts: { id: number; full_name: string; title: string | null; department: string | null; phone: string | null; mobile: string | null; email: string | null;
    birthday: string | null; decision_role: string | null; is_primary: boolean }[];
  timeline: Item[]; truncated: boolean; hidden: string[]; months: number;
};

const KIND: Record<string, { label: string; icon: typeof FileText }> = {
  voucher: { label: 'Chứng từ', icon: FileText },
  order: { label: 'Đơn hàng / báo giá', icon: ShoppingCart },
  contract: { label: 'Hợp đồng', icon: FileSignature },
  warranty: { label: 'Bảo hành', icon: Wrench },
  reminder: { label: 'Nhắc nợ', icon: Mail },
  opportunity: { label: 'Cơ hội', icon: Target },
  activity: { label: 'Chăm sóc', icon: CalendarCheck },
  case: { label: 'Phiếu yêu cầu', icon: LifeBuoy },
  lead: { label: 'Khách tiềm năng', icon: UserPlus },
};
const HIDDEN: Record<string, string> = { voucher: 'chứng từ, đơn hàng, hợp đồng, bảo hành (cần quyền xem chứng từ)', reminder: 'nhắc nợ (cần quyền xem báo cáo)' };
const STATUS: Record<string, string> = {
  posted: 'Đã ghi sổ', draft: 'Nháp', won: 'Thắng', lost: 'Thua', done: 'Đã xong', open: 'Chưa xong', new: 'Mới', in_progress: 'Đang xử lý',
  waiting_customer: 'Chờ khách', resolved: 'Đã giải quyết', closed: 'Đã đóng', cancelled: 'Đã huỷ', sent: 'Đã gửi', failed: 'Lỗi',
};

export function Customer360Screen() {
  const [pid, setPid] = useState<number | null>(() => takeDrill<{ partner_id: number }>('crm/customer360')?.partner_id ?? null);
  const [months, setMonths] = useState(12);
  const [d, setD] = useState<Data | null>(null);
  const [kind, setKind] = useState('');
  const [loading, setLoading] = useState(false);
  const [opp, setOpp] = useState<number | null>(null);
  const [cs, setCs] = useState<number | 'new' | null>(null);
  const [meta] = useCaseMeta();
  const partners = useCatalog('partners');
  const opts = useMemo<ComboOption[]>(() => partners.filter((p) => p.is_active && p.is_customer).map((p) => ({ value: String(p.id), code: p.code, label: p.name })), [partners]);
  const load = async () => {
    if (!pid) { setD(null); return; }
    setLoading(true);
    try {
      setD(await get<Data>(`/crm/customers/${pid}/360?months=${months}`));
    } catch (e) {
      toast(errorText(e), 'error');
      setD(null);
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => { load(); }, [pid, months]);   // eslint-disable-line react-hooks/exhaustive-deps
  const counts = useMemo(() => {
    const c: Record<string, number> = {};
    for (const x of d?.timeline ?? []) c[x.kind] = (c[x.kind] ?? 0) + 1;
    return c;
  }, [d]);
  const shown = (d?.timeline ?? []).filter((x) => !kind || x.kind === kind);
  const open = (x: Item) => {
    if (!x.ref_id) return;
    if (x.kind === 'voucher') openApprovalDoc({ doc_kind: 'voucher', doc_type: x.ref_type ?? '', voucher_id: x.ref_id });
    else if (x.kind === 'order') openApprovalDoc({ doc_kind: 'order', doc_type: x.ref_type ?? '', voucher_id: null, order_id: x.ref_id });
    else if (x.kind === 'opportunity' || x.kind === 'activity') setOpp(x.ref_id);
    else if (x.kind === 'case') setCs(x.ref_id);
  };
  const clickable = (x: Item) => !!x.ref_id && ['voucher', 'order', 'opportunity', 'activity', 'case'].includes(x.kind);
  const k = d?.kpi;
  return (
    <div className="split">
      <div className="toolbar">
        <label className="tb-field" data-testid="c360-partner">Khách hàng
          <span style={{ width: 320, display: 'inline-block' }}><Combo value={pid ? String(pid) : null} options={opts} onChange={(v) => setPid(v ? Number(v) : null)} placeholder="Chọn khách hàng…" /></span></label>
        <label className="tb-field">Xem lại <select className="inp tb-select" value={months} onChange={(e) => setMonths(Number(e.target.value))} data-testid="c360-months">
          {[3, 6, 12, 24, 60].map((m) => <option key={m} value={m}>{m} tháng</option>)}
        </select></label>
        <button className="btn" onClick={load} disabled={!pid}><RefreshCw size={14} /> Tải lại</button>
        <span className="toolbar-sep" />
        <button className="btn" disabled={!pid || !can('crm.edit') || !meta} onClick={() => setCs('new')} data-testid="c360-new-case"><Plus size={14} /> Phiếu yêu cầu</button>
      </div>
      {!d && <div className="muted" style={{ padding: 16 }}>{loading ? 'Đang tải…' : 'Chọn khách hàng để xem toàn bộ giao dịch, chăm sóc và yêu cầu.'}</div>}
      {d && k && (
        <div className="split-fill" style={{ overflow: 'auto', padding: '8px 12px' }}>
          <div className="card" style={{ padding: '10px 14px', marginBottom: 10 }} data-testid="c360-head">
            <div style={{ display: 'flex', gap: 10, alignItems: 'center', flexWrap: 'wrap' }}>
              <b style={{ fontSize: 17 }}>{d.partner.name}</b><span className="muted">{d.partner.code}</span>
              {k.segment && <span className={'badge ' + SEG[k.segment].cls} title={SEG[k.segment].hint} data-testid="c360-segment">{SEG[k.segment].label}</span>}
              {d.partner.group_name && <span className="badge">{d.partner.group_name}</span>}
              {!d.partner.is_active && <span className="badge badge-err">Ngừng theo dõi</span>}
            </div>
            <div className="small muted" style={{ marginTop: 4 }}>
              {[d.partner.tax_code && `MST ${d.partner.tax_code}`, d.partner.phone, d.partner.email, d.partner.address,
                d.partner.payment_terms_days ? `Hạn thanh toán ${d.partner.payment_terms_days} ngày` : null,
                d.partner.credit_limit ? `Hạn mức nợ ${fmtMoney(d.partner.credit_limit)}` : null].filter(Boolean).join(' · ')}
            </div>
          </div>
          <div className="crm-overview">
            <div className="kpi-row" data-testid="c360-kpi">
              <div className="kpi"><div className="muted small">Doanh số 12 tháng</div><b>{fmtMoney(k.revenue_12m ?? 0)}</b>
                <span className="muted small">{k.orders_12m ?? 0} lần mua{k.growth !== null ? ` · ${k.growth > 0 ? '+' : ''}${fmtMoney(k.growth, 1)}% so kỳ trước` : ''}</span></div>
              <div className="kpi"><div className="muted small">Đang nợ</div><b className={k.receivable && d.partner.credit_limit && k.receivable > d.partner.credit_limit ? 'text-err' : ''}>{fmtMoney(k.receivable ?? 0)}</b>
                <span className="muted small">Mua gần nhất: {k.last_date ? `${fmtDate(k.last_date)} (${k.recency_days} ngày)` : '—'}</span></div>
              <div className="kpi"><div className="muted small">Cơ hội đang mở</div><b>{k.open_opps}</b><span className="muted small">Giá trị theo xác suất {fmtMoney(k.weighted)}</span></div>
              <div className="kpi"><div className="muted small">Phiếu yêu cầu đang mở</div><b className={k.breached_cases ? 'text-err' : ''}>{k.open_cases}</b>
                <span className="muted small">{k.breached_cases ? `${k.breached_cases} quá hạn · ` : ''}Hài lòng TB {k.satisfaction ?? '—'}</span></div>
            </div>
          </div>
          <div className="small muted" style={{ margin: '6px 0 10px' }}>
            Chăm sóc gần nhất: {k.last_contact ? fmtDateTime(k.last_contact) : '—'} · Việc sắp tới: {k.next_activity ? fmtDateTime(k.next_activity) : '—'}
          </div>
          <div style={{ display: 'grid', gridTemplateColumns: 'minmax(0, 1fr) 300px', gap: 14, alignItems: 'start' }}>
            <div>
              <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap', marginBottom: 8 }} data-testid="c360-filter">
                <button className={'btn btn-sm' + (kind === '' ? ' btn-primary' : '')} onClick={() => setKind('')}>Tất cả {d.timeline.length}</button>
                {Object.keys(KIND).filter((x) => counts[x]).map((x) => (
                  <button key={x} className={'btn btn-sm' + (kind === x ? ' btn-primary' : '')} onClick={() => setKind(x)} data-testid={`c360-k-${x}`}>{KIND[x].label} {counts[x]}</button>
                ))}
              </div>
              {d.hidden.length > 0 && <div className="small muted" style={{ marginBottom: 6 }} data-testid="c360-hidden">Không hiện: {d.hidden.map((h) => HIDDEN[h] ?? h).join('; ')}.</div>}
              <div className="act-list" style={{ maxHeight: 'none' }} data-testid="c360-timeline">
                {shown.map((x, i) => {
                  const K = KIND[x.kind]?.icon ?? FileText;
                  return (
                    <div key={i} className={'act-item' + (clickable(x) ? ' clickable' : '')} onClick={() => open(x)} style={clickable(x) ? { cursor: 'pointer' } : undefined}>
                      <K size={16} className="muted" style={{ flex: 'none', marginTop: 2 }} />
                      <div className="grow">
                        <div className="small muted">{x.kind === 'voucher' || x.kind === 'order' || x.kind === 'contract' || x.kind === 'warranty' ? fmtDate(x.at) : fmtDateTime(x.at)}
                          {' · '}{KIND[x.kind]?.label}{x.kind === 'activity' && x.ref_type ? ` (${KINDS[x.ref_type] ?? x.ref_type})` : ''}{x.user_name ? ` · ${x.user_name}` : ''}</div>
                        <div><span className={clickable(x) ? 'link' : ''}>{x.title}</span>{x.status ? <span className="badge" style={{ marginLeft: 6 }}>{STATUS[x.status] ?? x.status}</span> : null}</div>
                        {x.detail && <div className="small muted">{x.detail}</div>}
                      </div>
                      {x.amount !== null && <div style={{ fontVariantNumeric: 'tabular-nums', whiteSpace: 'nowrap' }}>{fmtMoney(x.amount)}</div>}
                    </div>
                  );
                })}
                {shown.length === 0 && <div className="muted small">Không có sự kiện trong {d.months} tháng.</div>}
                {d.truncated && <div className="muted small">Chỉ hiện các sự kiện gần nhất — giảm số tháng xem lại để xem đủ.</div>}
              </div>
            </div>
            <div className="card" style={{ padding: '10px 12px' }} data-testid="c360-contacts">
              <b>Người liên hệ</b>
              {d.contacts.length === 0 && <div className="muted small">{d.partner.contact_person ? `${d.partner.contact_person} (trên danh mục khách)` : 'Chưa có.'}</div>}
              {d.contacts.map((c) => (
                <div key={c.id} style={{ borderTop: '1px solid var(--border)', padding: '6px 0' }}>
                  <div>{c.full_name} {c.is_primary && <span className="badge badge-info">Chính</span>}</div>
                  <div className="small muted">{[c.title, c.department, c.decision_role].filter(Boolean).join(' · ')}</div>
                  <div className="small">{[c.mobile, c.phone, c.email].filter(Boolean).join(' · ')}</div>
                  {c.birthday && <div className="small muted">Sinh nhật {fmtDate(c.birthday)}</div>}
                </div>
              ))}
            </div>
          </div>
        </div>
      )}
      {opp !== null && <OpportunityDialog id={opp} onClose={() => setOpp(null)} onChanged={load} />}
      {cs !== null && meta && <CaseDialog id={cs === 'new' ? null : cs} meta={meta} partnerId={pid ?? undefined} onClose={() => setCs(null)} onChanged={load} />}
    </div>
  );
}
