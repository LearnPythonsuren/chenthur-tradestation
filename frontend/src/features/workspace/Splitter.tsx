import { useRef, type KeyboardEvent, type PointerEvent } from 'react';

interface SplitterProps {
  /** 'vertical' sits between columns and drags left/right; 'horizontal' sits between rows and drags up/down. */
  orientation: 'vertical' | 'horizontal';
  label: string;
  /** Share of the item before the splitter, 0–100, for assistive technology. */
  value: number;
  /** Moves this fraction of the parent's size to the item before the splitter. */
  onResize(fraction: number): void;
}

const KEY_STEP = 0.02;

export function Splitter({ orientation, label, value, onResize }: SplitterProps) {
  const drag = useRef<{ last: number; size: number } | null>(null);
  const vertical = orientation === 'vertical';

  const onPointerDown = (e: PointerEvent<HTMLDivElement>) => {
    const parent = e.currentTarget.parentElement;
    if (!parent) return;
    const rect = parent.getBoundingClientRect();
    drag.current = { last: vertical ? e.clientX : e.clientY, size: vertical ? rect.width : rect.height };
    e.currentTarget.setPointerCapture(e.pointerId);
    e.preventDefault();
  };
  const onPointerMove = (e: PointerEvent<HTMLDivElement>) => {
    const state = drag.current;
    if (!state || state.size <= 0) return;
    const position = vertical ? e.clientX : e.clientY;
    const delta = position - state.last;
    if (delta === 0) return;
    state.last = position;
    onResize(delta / state.size);
  };
  const onPointerUp = (e: PointerEvent<HTMLDivElement>) => {
    drag.current = null;
    if (e.currentTarget.hasPointerCapture(e.pointerId)) e.currentTarget.releasePointerCapture(e.pointerId);
  };
  const onKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    const back = vertical ? 'ArrowLeft' : 'ArrowUp';
    const forward = vertical ? 'ArrowRight' : 'ArrowDown';
    if (e.key === back || e.key === forward) {
      e.preventDefault();
      onResize(e.key === forward ? KEY_STEP : -KEY_STEP);
    }
  };

  return (
    <div
      className={`splitter splitter-${orientation}`}
      role="separator"
      aria-orientation={orientation}
      aria-label={label}
      aria-valuenow={Math.round(value)}
      aria-valuemin={0}
      aria-valuemax={100}
      tabIndex={0}
      onPointerDown={onPointerDown}
      onPointerMove={onPointerMove}
      onPointerUp={onPointerUp}
      onPointerCancel={onPointerUp}
      onKeyDown={onKeyDown}
    />
  );
}
