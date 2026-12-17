import { useState } from 'react';
import { ArrowDown, Check } from 'lucide-react';
import type { CitedClauseDto } from '../../types/consultation';
import {
  extractClauseQuoteLine,
  formatShortArticleTitle,
  type BriefingStatusTone,
} from '../../utils/briefingParser';

const BADGE_CLASS: Record<BriefingStatusTone, string> = {
  covered:
    'bg-[var(--if-sage-bg)] text-[var(--if-sage-text)] border-[var(--if-sage-border)]',
  conditional:
    'bg-[var(--if-honey-bg)] text-[var(--if-honey-text)] border-[var(--if-honey-border)]',
  excluded:
    'bg-[var(--if-stone-bg)] text-[var(--if-stone-text)] border-[var(--if-stone-border)]',
};

interface InfoIconButtonProps {
  expanded: boolean;
  onClick: () => void;
  ariaLabel: string;
}

/**
 * design_draft_v2.md 3상태 ⓘ 아이콘:
 * 1) 기본: 연한 웜 토프(#B5ADA3) 윤곽선
 * 2) 호버: 진한 웜 차콜 톤으로 선명해짐
 * 3) 펼침: 진한 웜 차콜 솔리드 원형 + 흰색 i
 */
export function InfoIconButton({ expanded, onClick, ariaLabel }: InfoIconButtonProps) {
  return (
    <button
      type="button"
      onClick={(e) => {
        e.stopPropagation();
        onClick();
      }}
      aria-expanded={expanded}
      aria-label={ariaLabel}
      className={`inline-flex h-[22px] w-[22px] shrink-0 items-center justify-center rounded-full border text-[11px] font-semibold transition-all duration-150 ${
        expanded
          ? 'border-[var(--if-info-icon-active)] bg-[var(--if-info-icon-active)] text-white'
          : 'border-[var(--if-info-icon-idle)] bg-transparent text-[var(--if-info-icon-idle)] group-hover:border-[var(--if-info-icon-hover)] group-hover:text-[var(--if-info-icon-hover)] hover:border-[var(--if-info-icon-active)] hover:text-[var(--if-info-icon-active)]'
      }`}
    >
      i
    </button>
  );
}

interface InlineQuoteBoxProps {
  clause: CitedClauseDto;
  quoteLine?: string;
  onViewFullClause?: (clauseId: string) => void;
}

function InlineQuoteBox({ clause, quoteLine, onViewFullClause }: InlineQuoteBoxProps) {
  const quote = quoteLine || extractClauseQuoteLine(clause);

  return (
    <div className="mt-3 border-t border-[var(--if-border)] pt-3">
      <div className="flex flex-col gap-2 sm:flex-row sm:items-end sm:justify-between">
        <div className="min-w-0 flex-1 border-l-2 border-[var(--if-quote-bar)] pl-3">
          <p className="text-[11px] font-medium text-[var(--if-text-muted)]">
            {formatShortArticleTitle(clause)}
          </p>
          <p className="mt-0.5 text-[12.5px] leading-relaxed text-[var(--if-text-secondary)]">
            “{quote}”
          </p>
        </div>

        {onViewFullClause && (
          <button
            type="button"
            onClick={(e) => {
              e.stopPropagation();
              onViewFullClause(clause.clauseId);
            }}
            className="inline-flex shrink-0 items-center gap-1 self-end text-[11.5px] font-medium text-[var(--if-text-muted)] hover:text-[var(--if-text)] transition-colors"
          >
            <span>원문 전체 보기</span>
            <ArrowDown className="h-3 w-3" />
          </button>
        )}
      </div>
    </div>
  );
}

interface SummaryClauseRowProps {
  label: string;
  detail?: string;
  badgeLabel: string;
  tone: BriefingStatusTone;
  clause: CitedClauseDto | null;
  quoteLine?: string;
  defaultExpanded?: boolean;
  onViewFullClause?: (clauseId: string) => void;
}

export function SummaryClauseRow({
  label,
  detail,
  badgeLabel,
  tone,
  clause,
  quoteLine,
  defaultExpanded = false,
  onViewFullClause,
}: SummaryClauseRowProps) {
  const [expanded, setExpanded] = useState(defaultExpanded && Boolean(clause));
  const canExpand = Boolean(clause);

  const toggle = () => {
    if (!canExpand) return;
    setExpanded((v) => !v);
  };

  return (
    <div
      role={canExpand ? 'button' : undefined}
      tabIndex={canExpand ? 0 : undefined}
      onClick={toggle}
      onKeyDown={(e) => {
        if (canExpand && (e.key === 'Enter' || e.key === ' ')) {
          e.preventDefault();
          toggle();
        }
      }}
      className={`group rounded-[var(--if-radius-md)] border px-4 py-3.5 transition-all duration-150 ${
        expanded
          ? 'border-[var(--if-border-active)] bg-[var(--if-surface)] shadow-[var(--if-shadow-sm)]'
          : canExpand
            ? 'cursor-pointer border-[var(--if-border)] bg-[var(--if-surface-soft)]/55 hover:border-[var(--if-row-hover-border)] hover:bg-[var(--if-row-hover-bg)]'
            : 'border-[var(--if-border)] bg-[var(--if-surface-soft)]/55'
      }`}
    >
      <div className="flex items-center justify-between gap-3">
        <div className="min-w-0 flex-1">
          <p className="text-[14px] font-semibold leading-snug text-[var(--if-text)]">{label}</p>
          {detail && detail !== label && (
            <p className="mt-0.5 text-[12px] leading-relaxed text-[var(--if-text-secondary)]">
              {detail}
            </p>
          )}
        </div>

        <div className="flex shrink-0 items-center gap-2.5">
          <span
            className={`inline-flex items-center rounded-full border px-2.5 py-0.5 text-[11px] font-semibold ${BADGE_CLASS[tone]}`}
          >
            {badgeLabel}
          </span>
          {canExpand && (
            <InfoIconButton
              expanded={expanded}
              onClick={toggle}
              ariaLabel={`${label} 근거 약관 원문 보기`}
            />
          )}
        </div>
      </div>

      {expanded && clause && (
        <InlineQuoteBox
          clause={clause}
          quoteLine={quoteLine}
          onViewFullClause={onViewFullClause}
        />
      )}
    </div>
  );
}

interface BranchClauseCardProps {
  badgeLabel: string;
  tone: BriefingStatusTone;
  description: string;
  clause: CitedClauseDto | null;
  quoteLine?: string;
  onViewFullClause?: (clauseId: string) => void;
}

export function BranchClauseCard({
  badgeLabel,
  tone,
  description,
  clause,
  quoteLine,
  onViewFullClause,
}: BranchClauseCardProps) {
  const [expanded, setExpanded] = useState(false);
  const canExpand = Boolean(clause);

  const toggle = () => {
    if (!canExpand) return;
    setExpanded((v) => !v);
  };

  return (
    <div
      role={canExpand ? 'button' : undefined}
      tabIndex={canExpand ? 0 : undefined}
      onClick={toggle}
      onKeyDown={(e) => {
        if (canExpand && (e.key === 'Enter' || e.key === ' ')) {
          e.preventDefault();
          toggle();
        }
      }}
      className={`group flex flex-col justify-between rounded-[var(--if-radius-md)] border p-4 transition-all duration-150 ${
        expanded
          ? 'border-[var(--if-border-active)] bg-[var(--if-surface)] shadow-[var(--if-shadow-sm)]'
          : canExpand
            ? 'cursor-pointer border-transparent bg-[var(--if-surface-soft)] hover:border-[var(--if-row-hover-border)] hover:bg-[var(--if-row-hover-bg)]'
            : 'border-transparent bg-[var(--if-surface-soft)]'
      }`}
    >
      <div>
        <div className="flex items-center justify-between gap-2">
          <span
            className={`inline-flex items-center rounded-full border px-2.5 py-0.5 text-[11px] font-semibold ${BADGE_CLASS[tone]}`}
          >
            {badgeLabel}
          </span>
          {canExpand && (
            <InfoIconButton
              expanded={expanded}
              onClick={toggle}
              ariaLabel={`${badgeLabel} 근거 약관 원문 보기`}
            />
          )}
        </div>
        <p className="mt-2.5 text-[13px] leading-relaxed text-[var(--if-text)]">{description}</p>
      </div>

      {expanded && clause && (
        <InlineQuoteBox
          clause={clause}
          quoteLine={quoteLine}
          onViewFullClause={onViewFullClause}
        />
      )}
    </div>
  );
}

interface CheckPointClauseRowProps {
  documentLabel: string;
  detail?: string;
  clause: CitedClauseDto | null;
  quoteLine?: string;
  onViewFullClause?: (clauseId: string) => void;
}

export function CheckPointClauseRow({
  documentLabel,
  detail,
  clause,
  quoteLine,
  onViewFullClause,
}: CheckPointClauseRowProps) {
  const [expanded, setExpanded] = useState(false);
  const canExpand = Boolean(clause);

  const toggle = () => {
    if (!canExpand) return;
    setExpanded((v) => !v);
  };

  return (
    <div
      role={canExpand ? 'button' : undefined}
      tabIndex={canExpand ? 0 : undefined}
      onClick={toggle}
      onKeyDown={(e) => {
        if (canExpand && (e.key === 'Enter' || e.key === ' ')) {
          e.preventDefault();
          toggle();
        }
      }}
      className={`group rounded-[var(--if-radius-sm)] border px-3 py-2.5 transition-all duration-150 ${
        expanded
          ? 'border-[var(--if-border-active)] bg-[var(--if-surface)]'
          : canExpand
            ? 'cursor-pointer border-transparent hover:border-[var(--if-row-hover-border)] hover:bg-[var(--if-row-hover-bg)]'
            : 'border-transparent'
      }`}
    >
      <div className="flex items-start justify-between gap-3">
        <div className="flex min-w-0 items-start gap-2.5">
          <span className="mt-0.5 inline-flex h-[18px] w-[18px] shrink-0 items-center justify-center rounded-full bg-[var(--if-surface-muted)] text-[var(--if-text-secondary)]">
            <Check className="h-3 w-3" strokeWidth={2.4} />
          </span>
          <p className="text-[13px] leading-relaxed text-[var(--if-text)]">
            <span className="font-medium">{documentLabel}</span>
            {detail && (
              <span className="text-[var(--if-text-secondary)]"> — {detail}</span>
            )}
          </p>
        </div>

        {canExpand && (
          <InfoIconButton
            expanded={expanded}
            onClick={toggle}
            ariaLabel={`${documentLabel} 근거 약관 원문 보기`}
          />
        )}
      </div>

      {expanded && clause && (
        <InlineQuoteBox
          clause={clause}
          quoteLine={quoteLine}
          onViewFullClause={onViewFullClause}
        />
      )}
    </div>
  );
}
