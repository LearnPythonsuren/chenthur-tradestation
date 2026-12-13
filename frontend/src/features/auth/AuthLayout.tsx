import type { ReactNode } from 'react';
import { Logo } from '../../components/ui';

export function AuthLayout({ title, children, footer }: { title: string; children: ReactNode; footer?: ReactNode }) {
  return (
    <div className="auth-page">
      <main className="auth-card">
        <div className="auth-brand">
          <Logo size={28} />
          Chenthur TradeStation
        </div>
        <div className="card">
          <h1>{title}</h1>
          {children}
        </div>
        {footer && (
          <p className="muted" style={{ marginTop: '1rem', textAlign: 'center' }}>
            {footer}
          </p>
        )}
      </main>
    </div>
  );
}
