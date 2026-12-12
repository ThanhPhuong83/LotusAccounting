import { saveWithBudgetOverride } from '../screens/trade/BudgetNotice';
import { useCallback, useEffect, useState } from 'react';
import { Check, CheckCircle2, Clock, Send, Undo2, X, XCircle } from 'lucide-react';
import { errorText, get, post } from '../lib/api';
import { fmtMoney } from '../lib/format';
import { confirmDialog, toast } from './ui';

export type ApprovalStep = { level: number; name: string; approver: string | null; decision?: string | null };
export type ApprovalDoc = {
  doc: { kind: string; id: number; type: string; no: string; amount: number; status: string };
  rule: { id: number; name: string; min_amount: number; steps: ApprovalStep[] } | null;
  request: {
    id: number; status: 'pending' | 'approved' | 'rejected' | 'recalled'; rule_name: string; levels: number; current_level: number; amount: number;
    steps: ApprovalStep[]; actions: { action: string; level: number | null; note: string | null; at: string; by: string | null }[];
  } | null;
  approved: boolean; can_submit: boolean; can_act: boolean; can_recall: boolean;
};

/** Kết quả lưu chứng từ (116): approval khác null khi chứng từ bị chặn ghi sổ vì cần duyệt và quy trình tự gửi duyệt. */
export type SavedWithApproval = { id: number; approval: { request_id: number; status: string; posted: boolean; message: string } | null };

type Decision = { action: 'approve' | 'reject' | 'auto'; by: string | null; at: string; note: string | null; on_behalf_of?: string | null };

/** Hỏi lý do / ý kiến (bắt buộc khi từ chối). null = bỏ. */
export function askNote(reject: boolean): string | null {
  const v = window.prompt(reject ? 'Lý do từ chối (bắt buộc):' : 'Ý kiến duyệt (không bắt buộc):', '');
  if (v === null) return null;
  if (reject && !v.trim()) {
    toast('Ghi lý do từ chối.', 'error');
    return null;
  }
  return v.trim();
}

/**
 * Thanh phê duyệt trên form chứng từ / đơn hàng: thuộc quy trình duyệt → trạng thái từng cấp, Gửi duyệt / Duyệt / Từ chối / Thu hồi.
 * Không thuộc quy trình nào và chưa từng gửi duyệt → không hiện gì.
 */
export function ApprovalPanel(props: { voucherId?: number | null; orderId?: number | null; onChanged?: () => void }) {
  const [d, setD] = useState<ApprovalDoc | null>(null);
  const [busy, setBusy] = useState(false);
  const { voucherId = null, orderId = null } = props;
  const load = useCallback(() => {
    if (voucherId === null && orderId === null) return setD(null);
    get<ApprovalDoc>('/approvals/doc', voucherId !== null ? { voucherId } : { orderId }).then(setD, () => setD(null));
  }, [voucherId, orderId]);
  useEffect(load, [load]);

  if (!d || (!d.rule && !d.request)) return null;
  const r = d.request;
  const steps = r ? r.steps : d.rule!.steps;

  async function run(path: string, body: object, msg: string) {
    setBusy(true);
    try {
      // Gửi duyệt đề nghị mua / đơn mua bị từ chối trước đó: cam kết ngân sách quay lại (165) — vượt mà bị chặn thì người có quyền ghi lý do.
      const res = await saveWithBudgetOverride((budget_override_reason) =>
        post<{ posted?: boolean; approved?: boolean; post_error?: string | null } | null>(path, budget_override_reason ? { ...body, budget_override_reason } : body));
      if (res?.post_error) toast(res.post_error, 'error');
      else toast((res?.approved ? 'Đã duyệt tự động (người gửi là người duyệt).' : msg) + (res?.posted ? ' Chứng từ đã ghi sổ.' : ''));
      load();
      props.onChanged?.();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  const isOrder = d.doc.kind === 'order';
  const submit = () => run('/approvals/submit', isOrder ? { order_id: d.doc.id, note: null } : { voucher_id: d.doc.id, note: null }, 'Đã gửi duyệt.');
  const decide = (approve: boolean) => {
    const note = askNote(!approve);
    if (note === null) return;
    run(`/approvals/${r!.id}/${approve ? 'approve' : 'reject'}`, { note: note || null }, approve ? 'Đã duyệt.' : 'Đã từ chối.');
  };
  const recall = async () => {
    if (await confirmDialog(<>Thu hồi lần gửi duyệt <b>{d.doc.no}</b>?</>, { okText: 'Thu hồi' })) run(`/approvals/${r!.id}/recall`, {}, 'Đã thu hồi.');
  };

  let head: React.ReactNode;
  let cls = 'apv-info';
  if (d.approved) {
    head = <><CheckCircle2 size={15} /> Đã duyệt đủ {r!.levels} cấp — {isOrder ? (d.doc.type === 'QT' ? 'lập đơn đặt hàng được' : d.doc.type === 'PR' ? 'lập đơn mua hàng được' : 'lập hoá đơn được') : 'ghi sổ được'}</>;
    cls = 'apv-ok';
  } else if (r?.status === 'pending') {
    head = <><Clock size={15} /> Đang chờ duyệt cấp {r.current_level}/{r.levels}</>;
    cls = 'apv-wait';
  } else if (r?.status === 'rejected') {
    const why = [...r.actions].reverse().find((a) => a.action === 'reject');
    head = <><XCircle size={15} /> Bị từ chối{why?.note ? `: ${why.note}` : ''} — sửa rồi gửi duyệt lại</>;
    cls = 'apv-bad';
  } else if (r?.status === 'approved') {
    head = <><Clock size={15} /> Đã duyệt {fmtMoney(r.amount)} nhưng {isOrder ? 'đơn' : 'chứng từ'} đã sửa tăng tiền — gửi duyệt lại</>;
    cls = 'apv-wait';
  } else {
    head = <><Clock size={15} /> Cần duyệt trước khi {isOrder ? (d.doc.type === 'QT' ? 'lập đơn đặt hàng' : d.doc.type === 'PR' ? 'lập đơn mua hàng' : 'lập hoá đơn') : 'ghi sổ'}</>;
  }

  return (
    <div className={'apv ' + cls}>
      <div className="apv-head">
        <b className="apv-title">{head}</b>
        <span className="muted small">Quy trình: {r?.rule_name ?? d.rule?.name}</span>
        <span className="grow" />
        {d.can_submit && <button className="btn btn-sm btn-primary" disabled={busy} onClick={submit}><Send size={14} /> Gửi duyệt</button>}
        {d.can_act && <button className="btn btn-sm btn-primary" disabled={busy} onClick={() => decide(true)}><Check size={14} /> Duyệt</button>}
        {d.can_act && <button className="btn btn-sm" disabled={busy} onClick={() => decide(false)}><X size={14} /> Từ chối</button>}
        {d.can_recall && <button className="btn btn-sm" disabled={busy} onClick={recall}><Undo2 size={14} /> Thu hồi</button>}
      </div>
      <ApprovalSteps steps={steps} current={r?.status === 'pending' ? r.current_level : null} levels={r?.levels ?? null} />
    </div>
  );
}

/** Dải các cấp duyệt: đã duyệt / từ chối (ai, khi nào) / đang chờ / chưa tới. */
export function ApprovalSteps({ steps, current, levels = null }: { steps: ApprovalStep[]; current: number | null; levels?: number | null }) {
  return (
    <ol className="apv-steps">
      {steps.map((s) => {
        const dec: Decision | null = s.decision ? JSON.parse(s.decision) : null;
        // Cấp sau số cấp cần duyệt của lần gửi (số tiền trong hạn mức cấp trước) → không cần duyệt.
        const skip = !dec && levels !== null && s.level > levels;
        const ok = dec?.action === 'approve' || dec?.action === 'auto';
        const st = ok ? 'done' : dec?.action === 'reject' ? 'bad' : skip ? 'skip' : s.level === current ? 'now' : 'todo';
        return (
          <li key={s.level} className={'apv-step apv-' + st} title={dec?.note ?? undefined}>
            <span className="apv-no">{ok ? <Check size={12} /> : dec?.action === 'reject' ? <X size={12} /> : s.level}</span>
            <span>
              <b>{s.name}</b> <span className="muted">· {s.approver}</span>
              {skip && <small className="muted"> — không cần (trong hạn mức cấp trước)</small>}
              {dec && <small className="muted"> — {dec.action === 'auto' ? 'tự duyệt' : ''}{dec.action === 'auto' && dec.by ? ' · ' : ''}{dec.by}{dec.on_behalf_of ? ` (thay cho ${dec.on_behalf_of})` : ''}, {new Date(dec.at).toLocaleString('vi-VN', { dateStyle: 'short', timeStyle: 'short' })}</small>}
            </span>
          </li>
        );
      })}
    </ol>
  );
}
