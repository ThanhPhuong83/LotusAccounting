import type { AgentItem } from './AgentScreen';

// Phần riêng của từng agent: ô cấu hình, nội dung và nút duyệt của từng loại việc.

/** Loại việc duyệt được bằng một nút, không cần nhập gì thêm: nhãn nút. */
export const APPROVE: Record<string, string> = {};

export function AgentConfigFields(_p: { code: string; mode: string; config: Record<string, unknown>; onChange: (c: Record<string, unknown>) => void }) {
  return null;
}

export function AgentItemBody({ item }: { item: AgentItem; busy: boolean; onApprove: (input: unknown) => void }) {
  if (item.kind === 'mail') {
    const links = (item.payload.links as string[] | undefined) ?? [];
    return links.length === 0 ? null : (
      <div className="small">Đường dẫn trong thư (kiểm tra người gửi trước khi mở): {links.map((u) => <div key={u} className="agent-link"><a href={u} target="_blank" rel="noopener noreferrer nofollow">{u}</a></div>)}</div>
    );
  }
  return null;
}
