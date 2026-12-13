import { Component, type ErrorInfo, type ReactNode } from 'react';
import { reportClientError } from '../lib/errorReport';

type Props = { children: ReactNode; resetKey?: string };
type State = { error: Error | null; ref: string | null };

/**
 * Chặn lỗi khi dựng giao diện (192): thay vì trắng trang, hiện thông báo + mã lỗi và báo về Nhật ký lỗi hệ thống.
 * Đổi resetKey (vd chuyển màn hình) thì thử dựng lại.
 */
export class ErrorBoundary extends Component<Props, State> {
  state: State = { error: null, ref: null };

  static getDerivedStateFromError(error: Error): Partial<State> {
    return { error };
  }

  componentDidCatch(error: Error, info: ErrorInfo) {
    void reportClientError({ message: error.message || String(error), kind: error.name || 'Error', stack: error.stack, component: info.componentStack ?? undefined })
      .then((ref) => this.setState({ ref }));
  }

  componentDidUpdate(prev: Props) {
    if (prev.resetKey !== this.props.resetKey && this.state.error) this.setState({ error: null, ref: null });
  }

  render() {
    if (!this.state.error) return this.props.children;
    return (
      <div className="page-pad" data-testid="error-boundary">
        <div className="card" style={{ maxWidth: 640 }}>
          <h3 style={{ marginTop: 0 }}>Màn hình gặp lỗi</h3>
          <p>Phần mềm đã ghi lại lỗi này cho quản trị. Hãy tải lại trang rồi thử lại; nếu vẫn lỗi, báo quản trị kèm mã lỗi.</p>
          {this.state.ref && <p>Mã lỗi: <b data-testid="error-boundary-ref">{this.state.ref}</b></p>}
          <p className="muted small" style={{ wordBreak: 'break-word' }}>{this.state.error.message}</p>
          <div style={{ display: 'flex', gap: 8 }}>
            <button className="btn btn-primary" onClick={() => window.location.reload()}>Tải lại trang</button>
            <button className="btn" onClick={() => this.setState({ error: null, ref: null })}>Thử lại</button>
          </div>
        </div>
      </div>
    );
  }
}
