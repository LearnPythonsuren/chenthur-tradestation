import { useId, type ReactNode } from 'react';
import { Icon } from './Icon';

export interface FrameProps {
  size: number;
  maximized: boolean;
  onToggleMaximize(): void;
  onClose?: () => void;
}

interface PanelProps extends FrameProps {
  title: string;
  /** Shown after the title, e.g. the linked instrument. */
  subtitle?: ReactNode;
  demo?: boolean;
  tools?: ReactNode;
  children: ReactNode;
  className?: string;
}

export function Panel({
  title,
  subtitle,
  demo,
  tools,
  children,
  size,
  maximized,
  onToggleMaximize,
  onClose,
  className,
}: PanelProps) {
  const titleId = useId();
  const label = typeof subtitle === 'string' ? `${title} ${subtitle}` : title;
  return (
    <section className={`wpanel ${className ?? ''}`} aria-labelledby={titleId} style={{ flexGrow: size }}>
      <div className="wpanel-head">
        <h2 id={titleId}>
          {title}
          {subtitle && <span className="wpanel-sub"> {subtitle}</span>}
        </h2>
        {demo && (
          <span className="chip-demo" title="Simulated in your browser for demonstration. Not market data.">
            DEMO
          </span>
        )}
        <div className="wpanel-tools">
          {tools}
          <button
            type="button"
            className="icon-btn"
            onClick={onToggleMaximize}
            aria-label={maximized ? `Restore ${label}` : `Maximise ${label}`}
            title={maximized ? 'Restore' : 'Maximise'}
          >
            <Icon name={maximized ? 'restore' : 'maximize'} size={14} />
          </button>
          {onClose && (
            <button type="button" className="icon-btn" onClick={onClose} aria-label={`Close ${label}`} title="Close">
              <Icon name="close" size={14} />
            </button>
          )}
        </div>
      </div>
      <div className="wpanel-body">{children}</div>
    </section>
  );
}

/** Explains why a panel is empty instead of inventing data. */
export function Unavailable({ title, children }: { title: string; children: ReactNode }) {
  return (
    <div className="wempty" role="note">
      <strong>{title}</strong>
      <div>{children}</div>
    </div>
  );
}
