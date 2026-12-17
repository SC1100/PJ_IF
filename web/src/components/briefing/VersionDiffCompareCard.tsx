import { useState } from 'react';
import { ChevronDown, ChevronRight, GitCompareArrows } from 'lucide-react';
import type { VersionDiffCaveatDto } from '../../types/consultation';

interface VersionDiffCompareCardProps {
  caveat: VersionDiffCaveatDto;
}

export function VersionDiffCompareCard({ caveat }: VersionDiffCompareCardProps) {
  const [expanded, setExpanded] = useState(true);
  const [selectedIndex, setSelectedIndex] = useState(0);

  if (caveat.comparisons.length === 0) return null;

  const active = caveat.comparisons[Math.min(selectedIndex, caveat.comparisons.length - 1)];

  return (
    <section
      aria-label="가입시기별 약관 원문 차이 주의"
      className="overflow-hidden rounded-[var(--if-radius-lg)] border border-[var(--if-honey-border)] bg-[var(--if-surface)] shadow-[var(--if-shadow-card)]"
    >
      <button
        type="button"
        onClick={() => setExpanded((v) => !v)}
        className="flex w-full items-center justify-between gap-2 bg-[var(--if-honey-bg)]/70 px-5 py-3.5 text-left"
      >
        <div className="flex flex-wrap items-center gap-2">
          <GitCompareArrows className="h-4 w-4 text-[var(--if-honey-text)]" />
          <span className="text-[13px] font-bold text-[var(--if-honey-text)]">
            가입시기(판매기간)별 약관 원문 차이 주의
          </span>
          {caveat.boundaryDates.length > 0 && (
            <span className="rounded-full bg-white/80 px-2.5 py-0.5 text-[10.5px] font-medium text-[var(--if-honey-text)]">
              경계일: {caveat.boundaryDates.join(', ')}
            </span>
          )}
        </div>
        {expanded ? (
          <ChevronDown className="h-4 w-4 shrink-0 text-[var(--if-honey-text)]" />
        ) : (
          <ChevronRight className="h-4 w-4 shrink-0 text-[var(--if-honey-text)]" />
        )}
      </button>

      {expanded && (
        <div className="border-t border-[var(--if-honey-border)] p-5 text-xs">
          <p className="text-[12px] leading-relaxed text-[var(--if-text-secondary)]">
            가입시기가 미확인 상태여서 최신 약관(
            <strong className="text-[var(--if-text)]">
              {caveat.currentGeneration ?? caveat.currentVersionId} · {caveat.currentEffectiveRange}
            </strong>
            ) 기준으로 우선 안내했습니다. 아래 이전 판매기간 약관과 기준이 다르므로 보험증권의 가입일을 꼭 대조해 주세요.
          </p>

          {caveat.comparisons.length > 1 && (
            <div className="mt-3 flex flex-wrap gap-1.5">
              {caveat.comparisons.map((cmp, idx) => (
                <button
                  key={`${cmp.otherVersionId}_${cmp.otherClauseId}`}
                  type="button"
                  onClick={() => setSelectedIndex(idx)}
                  className={`rounded-full border px-3 py-1 text-[11px] font-medium transition-colors ${
                    idx === selectedIndex
                      ? 'border-[var(--if-accent)] bg-[var(--if-accent)] text-[var(--if-accent-foreground)]'
                      : 'border-[var(--if-border)] bg-[var(--if-surface-soft)] text-[var(--if-text-secondary)] hover:bg-[var(--if-surface-muted)]'
                  }`}
                >
                  {cmp.otherGeneration ?? cmp.otherVersionId} ({cmp.otherVersionId})
                </button>
              ))}
            </div>
          )}

          <div className="mt-3 rounded-[var(--if-radius-md)] border border-[var(--if-border)] bg-[var(--if-surface-soft)] p-4">
            <div className="flex flex-wrap items-center justify-between gap-1">
              <span className="text-[12.5px] font-semibold text-[var(--if-text)]">
                [이전 버전 {active.otherGeneration ? `${active.otherGeneration}(${active.otherVersionId})` : active.otherVersionId}] {active.otherArticleTitle}
              </span>
              <span className="text-[11px] text-[var(--if-text-muted)]">
                판매기간 {active.otherEffectiveRange} · p.{active.otherSourcePage}
              </span>
            </div>
            <pre className="mt-2.5 whitespace-pre-wrap break-words border-l-2 border-[var(--if-quote-bar)] pl-3 font-[inherit] text-[12.5px] leading-relaxed text-[var(--if-text)]">
              {active.otherText}
            </pre>
            <p className="mt-2 font-mono text-[10px] text-[var(--if-text-muted)]">
              대응 기준: {active.currentClauseId} ↔ {active.otherClauseId} ({active.matchKind})
            </p>
          </div>
        </div>
      )}
    </section>
  );
}
