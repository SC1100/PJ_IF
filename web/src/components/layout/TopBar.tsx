import { Menu, Plus } from 'lucide-react';
import type { ContractContextDto } from '../../types/consultation';

interface TopBarProps {
  contractContext?: ContractContextDto | null;
  onToggleSidebar: () => void;
  onNewSession: () => void;
}

function InterFacerBridgeLogo() {
  return (
    <svg
      width="22"
      height="22"
      viewBox="0 0 24 24"
      fill="none"
      aria-hidden="true"
      className="shrink-0 text-[var(--if-text)]"
    >
      <path
        d="M3.5 16.5C5.6 12.2 8.5 10.2 12 10.2C15.5 10.2 18.4 12.2 20.5 16.5"
        stroke="currentColor"
        strokeWidth="1.9"
        strokeLinecap="round"
      />
      <path
        d="M6.5 8.2C8.1 9.6 10 10.2 12 10.2C14 10.2 15.9 9.6 17.5 8.2"
        stroke="currentColor"
        strokeWidth="1.5"
        strokeLinecap="round"
        opacity="0.55"
      />
      <circle cx="3.5" cy="16.5" r="1.4" fill="currentColor" />
      <circle cx="20.5" cy="16.5" r="1.4" fill="currentColor" />
    </svg>
  );
}

export function TopBar({
  contractContext,
  onToggleSidebar,
  onNewSession,
}: TopBarProps) {
  const contractName = contractContext?.displayName;
  const generationLabel = contractContext?.generationLabel;

  return (
    <header className="flex h-[var(--if-topbar-height)] shrink-0 items-center justify-between gap-3 border-b border-[var(--if-border)] bg-[var(--if-surface)] px-4 sm:px-6">
      <div className="flex min-w-0 items-center gap-3">
        <button
          type="button"
          onClick={onToggleSidebar}
          aria-label="메뉴 열기"
          className="inline-flex h-9 w-9 items-center justify-center rounded-full text-[var(--if-text-secondary)] hover:bg-[var(--if-surface-soft)] hover:text-[var(--if-text)] transition-colors"
        >
          <Menu className="h-[18px] w-[18px]" strokeWidth={1.8} />
        </button>

        <div className="flex min-w-0 items-center gap-2">
          <InterFacerBridgeLogo />
          <span className="text-[16px] font-bold tracking-tight text-[var(--if-text)]">
            InterFacer
          </span>
        </div>
      </div>

      <div className="flex shrink-0 items-center gap-2.5">
        {contractName && (
          <div
            title={
              contractContext?.effectiveRange
                ? `${contractName} · ${generationLabel ?? ''} (${contractContext.effectiveRange})`
                : contractName
            }
            className="hidden sm:inline-flex items-center gap-2 rounded-full border border-[var(--if-border)] bg-[var(--if-surface)] px-3.5 py-1.5 text-xs font-medium text-[var(--if-text-secondary)] shadow-[var(--if-shadow-sm)]"
          >
            <span
              className="h-2 w-2 rounded-full bg-[var(--if-sage-dot)]"
              aria-hidden="true"
            />
            <span className="max-w-[200px] truncate text-[var(--if-text)]">
              {contractName}
            </span>
            {generationLabel && (
              <span className="text-[11px] text-[var(--if-text-muted)]">
                {generationLabel}
              </span>
            )}
          </div>
        )}

        <button
          type="button"
          onClick={onNewSession}
          className="inline-flex items-center gap-1.5 rounded-full border border-[var(--if-border)] bg-[var(--if-surface)] px-3.5 py-1.5 text-xs font-medium text-[var(--if-text)] shadow-[var(--if-shadow-sm)] hover:border-[var(--if-border-strong)] hover:bg-[var(--if-surface-soft)] transition-colors"
        >
          <Plus className="h-3.5 w-3.5 text-[var(--if-text-secondary)]" />
          <span>새 상담</span>
        </button>
      </div>
    </header>
  );
}
