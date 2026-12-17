import type { ContractSummaryDto } from '../../types/consultation';

interface OpeningEmptyStateProps {
  openingMessage: string;
  contracts: ContractSummaryDto[];
}

export function OpeningEmptyState({
  openingMessage,
  contracts,
}: OpeningEmptyStateProps) {
  return (
    <div className="mx-auto flex min-h-[60vh] w-full max-w-[var(--if-chat-max-width)] flex-col items-center justify-center px-5 py-12">
      <div className="w-full space-y-6 text-center">
        <div className="space-y-3">
          <div className="inline-flex items-center gap-2 rounded-full border border-[var(--if-border)] bg-[var(--if-surface)] px-3.5 py-1 text-[11.5px] font-medium text-[var(--if-text-secondary)] shadow-[var(--if-shadow-sm)]">
            <span className="h-1.5 w-1.5 rounded-full bg-[var(--if-sage-dot)]" />
            <span>계약 원문 기반 인지 보조 상담</span>
          </div>

          <h1 className="text-[22px] sm:text-[26px] font-bold tracking-tight text-[var(--if-text)]">
            어떤 점이 궁금하신가요?
          </h1>

          <p className="mx-auto max-w-md text-[14px] leading-relaxed text-[var(--if-text-secondary)]">
            {openingMessage ||
              '어려운 약관 용어를 몰라도 괜찮아요. 겪으신 상황을 편하게 말씀해 주시면 필요한 사실만 먼저 여쭤보고 원문 기준으로 정리해 드릴게요.'}
          </p>
        </div>

        {contracts.length > 0 && (
          <div className="mx-auto inline-flex flex-wrap items-center justify-center gap-2">
            {contracts.map((c) => (
              <div
                key={c.contractGroupId}
                className="inline-flex items-center gap-2 rounded-full border border-[var(--if-border)] bg-[var(--if-surface)] px-3.5 py-1.5 text-xs shadow-[var(--if-shadow-sm)]"
              >
                <span className="h-2 w-2 rounded-full bg-[var(--if-sage-dot)]" />
                <span className="font-semibold text-[var(--if-text)]">{c.displayName}</span>
                <span className="text-[11px] text-[var(--if-text-muted)]">
                  {c.supportedRangeText}
                </span>
              </div>
            ))}
          </div>
        )}
      </div>
    </div>
  );
}
