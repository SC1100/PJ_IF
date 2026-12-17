import { Loader2, X } from 'lucide-react';
import type { SseProgressEventDto } from '../../types/consultation';

interface ProgressBannerProps {
  progress: SseProgressEventDto | null;
  onCancel?: () => void;
}

export function ProgressBanner({ progress, onCancel }: ProgressBannerProps) {
  if (!progress) return null;

  return (
    <div
      role="status"
      aria-live="polite"
      className="flex items-center justify-between gap-3 rounded-full border border-[var(--if-border)] bg-[var(--if-surface)] px-4 py-2.5 text-xs text-[var(--if-text-secondary)] shadow-[var(--if-shadow-sm)]"
    >
      <div className="flex min-w-0 items-center gap-2.5">
        <Loader2 className="h-3.5 w-3.5 shrink-0 animate-spin text-[var(--if-text-muted)]" />
        <span className="truncate font-medium text-[var(--if-text)]">{progress.stage}</span>
        {progress.elapsedMs > 0 && (
          <span className="shrink-0 font-mono text-[11px] text-[var(--if-text-muted)]">
            {(progress.elapsedMs / 1000).toFixed(1)}s
          </span>
        )}
      </div>
      {onCancel && (
        <button
          type="button"
          onClick={onCancel}
          className="inline-flex items-center gap-1 rounded-full px-2 py-0.5 text-[11px] font-medium text-[var(--if-text-muted)] hover:bg-[var(--if-surface-soft)] hover:text-[var(--if-text)] transition-colors"
        >
          <X className="h-3 w-3" />
          <span>취소</span>
        </button>
      )}
    </div>
  );
}
