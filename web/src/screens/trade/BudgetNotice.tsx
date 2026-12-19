import { useEffect, useState } from 'react';
import { PiggyBank } from 'lucide-react';
import { promptText } from '../../components/ui';
import { ApiError, get, post } from '../../lib/api';
import { fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';

export type BudgetCheckRow = {
  budget_line_id: number; label: string | null; line: string; account: string; job_code: string | null; expense_item_code: string | null; stat_code: string | null;
  year: number; from_month: number; to_month: number; budget: number; actual: number; committed: number; this_doc: number; before: number; after: number;
  available: number; over: number; status: 'ok' | 'near' | 'over'; blocks: boolean;
};
export type BudgetCheck = { mode: 'off' | 'warn' | 'block'; period: string; warn_percent: number | null; can_override: boolean; rows: BudgetCheckRow[]; messages: string[] };

/** Dòng đề nghị mua / đơn mua gửi kiểm tra: số lượng theo đơn vị cơ bản, thành tiền sau chiết khấu chưa thuế (loại tiền của chứng từ). */
export type BudgetCheckLine = {
  item_id: number; quantity: number; net: number; job_id?: number | null; stat_code_id?: number | null; expense_item_id?: number | null;
  request_line_id?: number | null; done_qty?: number;
};

export type BudgetCheckBody = {
  kind: 'PR' | 'PO' | 'CR'; id?: number | null; date: string | null; exchange_rate?: number | null; lines?: BudgetCheckLine[];
  account?: string | null; amount?: number | null; job_id?: number | null; stat_code_id?: number | null; expense_item_id?: number | null;
};

export type ExpenseItem = { id: number; code: string; name: string; is_active: boolean; parent_id: number | null };

/** Danh mục khoản mục phí (cho cột / ô chọn trên chứng từ). */
export function useExpenseItems() {
  const [list, setList] = useState<ExpenseItem[]>([]);
  useEffect(() => {
    get<ExpenseItem[]>('/expense-items').then(setList, () => setList([]));
  }, []);
  return list;
}

const months = (r: BudgetCheckRow) => (r.from_month === r.to_month ? `T${r.from_month}` : r.from_month === 1 && r.to_month === 12 ? `năm` : `T${r.from_month}–${r.to_month}`) + `/${r.year}`;

/**
 * Dải ngân sách trên đề nghị mua / đơn mua / đề nghị chi (165): mỗi dòng ngân sách chứng từ chạm tới — ngân sách kỳ, đã thực hiện, cam kết khác,
 * chứng từ này, còn lại. Gọi lại khi số liệu đổi (trễ 400 ms). body = null: không kiểm tra.
 */
export function BudgetNotice({ body, note }: { body: BudgetCheckBody | null; note?: string }) {
  const [c, setC] = useState<BudgetCheck | null>(null);
  const key = JSON.stringify(body);
  useEffect(() => {
    if (!body) return setC(null);
    const t = setTimeout(() => {
      post<BudgetCheck>('/budget-control/check', body).then(setC, () => setC(null));
    }, 400);
    return () => clearTimeout(t);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key]);
  if (!c || c.mode === 'off' || c.rows.length === 0) return null;
  const worst = c.rows.some((r) => r.status === 'over') ? 'over' : c.rows.some((r) => r.status === 'near') ? 'near' : 'ok';
  const blocks = c.rows.some((r) => r.blocks);
  return (
    <div className={'check-strip budget-strip ' + (worst === 'over' ? (blocks ? 'err' : 'warn') : worst === 'near' ? 'warn' : 'ok')} data-testid="budget-strip">
      <PiggyBank size={15} />
      {c.rows.slice(0, 4).map((r) => (
        <span key={r.budget_line_id} title={`Ngân sách ${fmtMoney(r.budget)} · đã thực hiện ${fmtMoney(r.actual)} · cam kết khác ${fmtMoney(r.committed)} · chứng từ này ${fmtMoney(r.this_doc)}`}>
          NS {r.line} ({months(r)}): {fmtMoney(r.budget)} · đã dùng {fmtMoney(r.actual + r.committed)} · chứng từ này {fmtMoney(r.this_doc)} ·{' '}
          {r.over > 0 ? <b>vượt {fmtMoney(r.over)}</b> : <b>còn {fmtMoney(r.available)}</b>}
        </span>
      ))}
      {c.rows.length > 4 && <span>… và {c.rows.length - 4} dòng ngân sách khác</span>}
      {note && <span className="muted">{note}</span>}
      {blocks && <b>{c.can_override ? 'Khi lưu sẽ hỏi lý do vượt ngân sách.' : 'Không lưu được — cần người có quyền vượt ngân sách.'}</b>}
      {!blocks && worst === 'over' && c.mode === 'warn' && <b>Vượt ngân sách — vẫn lưu được (đơn vị chọn cảnh báo).</b>}
    </div>
  );
}

/** Lưu; nếu máy chủ chặn vì vượt ngân sách (409) và người dùng có quyền vượt thì hỏi lý do rồi gửi lại với budget_override_reason. */
export async function saveWithBudgetOverride<T>(send: (reason: string | null) => Promise<T>): Promise<T> {
  try {
    return await send(null);
  } catch (e) {
    if (e instanceof ApiError && e.status === 409 && e.message.includes('Vượt ngân sách') && !e.message.includes('Vượt ngân sách khuyến mại') && can('budget.override')) {
      const reason = await promptText(<>{e.message}<br /><br />Vẫn lưu vượt ngân sách? Lý do và người vượt được ghi nhật ký.</>,
        { title: 'Vượt ngân sách', okText: 'Vượt ngân sách và lưu', label: 'Lý do vượt ngân sách', minLength: 10, danger: true });
      if (reason) return await send(reason);
    }
    throw e;
  }
}
