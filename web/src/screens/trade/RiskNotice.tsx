import { useEffect, useState } from 'react';
import { ShieldAlert } from 'lucide-react';
import { get } from '../../lib/api';
import { fmtDate } from '../../lib/format';

type Check = { risky: boolean; entry: { tax_code: string; name: string | null; label: string; effective_date: string | null; source: string | null } | null };

/** Dải cảnh báo trên chứng từ mua / đơn mua khi nhà cung cấp nằm trong danh sách NCC có rủi ro về thuế. */
export function RiskNotice({ partnerId }: { partnerId: number | null }) {
  const [c, setC] = useState<Check | null>(null);
  useEffect(() => {
    if (!partnerId) return setC(null);
    get<Check>('/risky-taxpayers/check', { partnerId }).then(setC, () => setC(null));
  }, [partnerId]);
  if (!c?.risky || !c.entry) return null;
  const e = c.entry;
  return (
    <div className="check-strip warn">
      <ShieldAlert size={15} />
      <span>Nhà cung cấp MST <b>{e.tax_code}</b> nằm trong danh sách <b>NCC có rủi ro về thuế</b>: {e.label}
        {e.effective_date ? ` từ ${fmtDate(e.effective_date)}` : ''}{e.source ? ` (${e.source})` : ''} — kiểm tra hồ sơ, hoá đơn trước khi khấu trừ thuế GTGT đầu vào.</span>
    </div>
  );
}
