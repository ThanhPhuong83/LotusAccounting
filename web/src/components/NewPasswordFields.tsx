import { Check, X } from 'lucide-react';
import { passwordChecks, type PasswordPolicy } from '../lib/password';

/** Mật khẩu mới + nhập lại, hiện quy tắc chính sách và từng điều kiện đạt / chưa (184). */
export function NewPasswordFields({ policy, rules, value, again, onChange, onAgain, onEnter, autoFocus }: {
  policy: PasswordPolicy | null; rules: string | null; value: string; again: string;
  onChange: (v: string) => void; onAgain: (v: string) => void; onEnter?: () => void; autoFocus?: boolean;
}) {
  const checks = policy ? passwordChecks(value, policy) : [];
  return (
    <>
      <label className="fld"><span>Mật khẩu mới</span>
        <input className="inp" type="password" autoComplete="new-password" autoFocus={autoFocus} maxLength={policy?.max_length ?? 128}
          value={value} onChange={(e) => onChange(e.target.value)} data-testid="pw-new" /></label>
      <label className="fld"><span>Nhập lại mật khẩu mới</span>
        <input className="inp" type="password" autoComplete="new-password" maxLength={policy?.max_length ?? 128}
          value={again} onChange={(e) => onAgain(e.target.value)} onKeyDown={(e) => e.key === 'Enter' && onEnter?.()} data-testid="pw-again" /></label>
      {rules && <p className="muted small" data-testid="pw-rules">{rules}</p>}
      {value && (
        <ul className="pw-checks" data-testid="pw-checks">
          {checks.map((c) => <li key={c.label} className={c.ok ? 'ok' : ''}>{c.ok ? <Check size={13} /> : <X size={13} />} {c.label}</li>)}
          <li className={again && again === value ? 'ok' : ''}>{again && again === value ? <Check size={13} /> : <X size={13} />} Nhập lại khớp</li>
        </ul>
      )}
    </>
  );
}
