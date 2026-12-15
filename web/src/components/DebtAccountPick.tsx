import { useMemo, useState } from 'react';
import { useCatalog } from '../lib/catalog';

/**
 * TK công nợ chi tiết theo đầu TK (131 / 331): đơn vị chia tài khoản con thì lập chứng từ phải chọn đúng TK con.
 * Trả TK đang dùng (mặc định TK chi tiết đầu tiên) và danh sách để chọn — chỉ hiện ô chọn khi có từ 2 TK.
 */
export function useDebtAccount(prefix: string) {
  const accounts = useCatalog('accounts');
  const [picked, setPicked] = useState<string | null>(null);
  const options = useMemo(() => accounts.filter((a) => a.code.startsWith(prefix) && a.is_detail && a.is_active && a.track_partner), [accounts, prefix]);
  return { account: picked ?? options[0]?.code ?? prefix, setAccount: setPicked, options };
}

export function DebtAccountPick({ label, of }: { label: string; of: ReturnType<typeof useDebtAccount> }) {
  if (of.options.length < 2) return null;
  return (
    <label className="tb-field">{label}
      <select className="inp tb-select" value={of.account} onChange={(e) => of.setAccount(e.target.value)} aria-label={label}>
        {of.options.map((a) => <option key={a.code} value={a.code}>{a.code} — {a.name}</option>)}
      </select>
    </label>
  );
}
