import { useEffect, useRef, useState } from 'react';
import { ChevronDown, ChevronRight, FileText } from 'lucide-react';
import type { CitedClauseDto } from '../../types/consultation';
import { formatShortArticleTitle } from '../../utils/briefingParser';

interface CitedClausesAccordionProps {
  clauses: CitedClauseDto[];
  focusRequest?: { clauseId: string; token: number } | null;
}

const ROLE_LABELS: Record<string, string> = {
  Coverage: '보장',
  Exclusion: '면책',
  Limit: '한도',
  Definition: '정의',
  Procedure: '절차',
};

export function CitedClausesAccordion({
  clauses,
  focusRequest,
}: CitedClausesAccordionProps) {
  const [openAll, setOpenAll] = useState(false);
  const [expandedIds, setExpandedIds] = useState<Record<string, boolean>>({});
  const [highlightedId, setHighlightedId] = useState<string | null>(null);
  const clauseRefs = useRef<Record<string, HTMLDivElement | null>>({});

  useEffect(() => {
    if (!focusRequest?.clauseId) return;
    const targetId = focusRequest.clauseId;
    setOpenAll(true);
    setExpandedIds((prev) => ({ ...prev, [targetId]: true }));
    setHighlightedId(targetId);

    const scrollTimer = window.setTimeout(() => {
      clauseRefs.current[targetId]?.scrollIntoView({
        behavior: 'smooth',
        block: 'center',
      });
    }, 80);

    const clearTimer = window.setTimeout(() => {
      setHighlightedId((prev) => (prev === targetId ? null : prev));
    }, 1900);

    return () => {
      window.clearTimeout(scrollTimer);
      window.clearTimeout(clearTimer);
    };
  }, [focusRequest]);

  if (clauses.length === 0) return null;

  const summaryTitles = clauses
    .slice(0, 2)
    .map((c) => formatShortArticleTitle(c).split('(')[0].trim())
    .join(' · ');

  const toggleClause = (id: string) => {
    setExpandedIds((prev) => ({ ...prev, [id]: !(prev[id] ?? true) }));
  };

  return (
    <section
      aria-label="근거 약관 원문"
      className="overflow-hidden rounded-[var(--if-radius-md)] border border-[var(--if-border)] bg-[var(--if-surface)] shadow-[var(--if-shadow-sm)]"
    >
      <button
        type="button"
        onClick={() => setOpenAll((v) => !v)}
        className="flex w-full items-center justify-between gap-3 px-4 py-3.5 text-left hover:bg-[var(--if-surface-soft)] transition-colors"
      >
        <span className="flex min-w-0 items-center gap-2.5 text-[13px] font-semibold text-[var(--if-text)]">
          <FileText className="h-4 w-4 shrink-0 text-[var(--if-text-muted)]" />
          <span className="truncate">
            근거 약관 원문 {clauses.length}건 보기
            {summaryTitles && (
              <span className="ml-1 font-normal text-[var(--if-text-muted)]">
                ({summaryTitles}
                {clauses.length > 2 ? ` 외 ${clauses.length - 2}건` : ''})
              </span>
            )}
          </span>
        </span>
        {openAll ? (
          <ChevronDown className="h-4 w-4 shrink-0 text-[var(--if-text-muted)]" />
        ) : (
          <ChevronRight className="h-4 w-4 shrink-0 text-[var(--if-text-muted)]" />
        )}
      </button>

      {openAll && (
        <div className="divide-y divide-[var(--if-border)] border-t border-[var(--if-border)]">
          {clauses.map((clause) => {
            const isOpen = expandedIds[clause.clauseId] ?? true;
            const isHighlighted = highlightedId === clause.clauseId;
            const roleLabel = ROLE_LABELS[clause.clauseRole] ?? clause.clauseRole;

            return (
              <div
                key={clause.clauseId}
                ref={(el) => {
                  clauseRefs.current[clause.clauseId] = el;
                }}
                className={`px-4 py-3.5 transition-colors ${
                  isHighlighted ? 'if-clause-highlight' : 'bg-[var(--if-surface)]'
                }`}
              >
                <button
                  type="button"
                  onClick={() => toggleClause(clause.clauseId)}
                  className="flex w-full items-start justify-between gap-2 text-left"
                >
                  <div className="min-w-0 flex-1">
                    <div className="flex flex-wrap items-center gap-1.5">
                      <span className="inline-flex items-center rounded-full bg-[var(--if-surface-muted)] px-2 py-0.5 text-[10px] font-semibold text-[var(--if-text-secondary)]">
                        {roleLabel}
                      </span>
                      <span className="text-[12.5px] font-semibold text-[var(--if-text)]">
                        {clause.articleTitle}
                      </span>
                      <span className="text-[11px] text-[var(--if-text-muted)]">
                        p.{clause.sourcePage} · {clause.versionId}
                      </span>
                    </div>
                    {clause.breadcrumb && (
                      <p className="mt-1 truncate text-[11px] text-[var(--if-text-muted)]">
                        {clause.breadcrumb}
                      </p>
                    )}
                  </div>
                  {isOpen ? (
                    <ChevronDown className="mt-0.5 h-3.5 w-3.5 shrink-0 text-[var(--if-text-muted)]" />
                  ) : (
                    <ChevronRight className="mt-0.5 h-3.5 w-3.5 shrink-0 text-[var(--if-text-muted)]" />
                  )}
                </button>

                {isOpen && (
                  <div className="mt-2.5 space-y-2 text-[12.5px] leading-relaxed text-[var(--if-text-secondary)]">
                    {clause.parentLeadText && (
                      <p className="rounded-[var(--if-radius-sm)] bg-[var(--if-surface-soft)] px-3 py-2 text-[11.5px] text-[var(--if-text-muted)]">
                        {clause.parentLeadText}
                      </p>
                    )}
                    <pre className="whitespace-pre-wrap break-words font-[inherit] text-[12.5px] leading-relaxed text-[var(--if-text)]">
                      {clause.text}
                    </pre>
                    <p className="font-mono text-[10px] text-[var(--if-text-muted)]">
                      DB 원문 ID: {clause.clauseId}
                    </p>
                  </div>
                )}
              </div>
            );
          })}
        </div>
      )}
    </section>
  );
}
