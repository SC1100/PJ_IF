import { useMemo, useState } from 'react';
import { ChevronDown, ChevronRight } from 'lucide-react';
import type {
  CitedClauseDto,
  SheetSnapshotDto,
  VersionDiffCaveatDto,
} from '../../types/consultation';
import { parseFinalBriefingView } from '../../utils/briefingParser';
import { BriefingMarkdown } from './BriefingMarkdown';
import { CitedClausesAccordion } from './CitedClausesAccordion';
import { DisclaimerFooter } from './DisclaimerFooter';
import {
  BranchClauseCard,
  CheckPointClauseRow,
  SummaryClauseRow,
} from './InlineClauseInfoItem';
import { VersionDiffCompareCard } from './VersionDiffCompareCard';

interface FinalBriefingReportProps {
  bodyMarkdown: string;
  citedClauses: CitedClauseDto[];
  versionDiffCaveat?: VersionDiffCaveatDto | null;
  disclaimer?: string | null;
  sheetSnapshot: SheetSnapshotDto | null;
}

/**
 * design_draft_v2.md 기반 3축 리포트형 최종 브리핑 컨테이너.
 * - 축 1: 원문 기준 요약 카드 (항목별 ⓘ 인라인 근거 원문 펼침)
 * - 축 2: 확인 결과에 따라 달라지는 점 (2단 소프트 분기 카드 + ⓘ)
 * - 축 3: 청구 전 서류 체크포인트 카드 (+ ⓘ)
 * - 하단 접이식 근거 약관 원문 바 (ⓘ의 '원문 전체 보기 ↓' 클릭 시 자동 열림·이동)
 */
export function FinalBriefingReport({
  bodyMarkdown,
  citedClauses,
  versionDiffCaveat,
  disclaimer,
  sheetSnapshot,
}: FinalBriefingReportProps) {
  const [focusedClauseRequest, setFocusedClauseRequest] = useState<{
    clauseId: string;
    token: number;
  } | null>(null);
  const [showFullMarkdown, setShowFullMarkdown] = useState(false);

  const parsed = useMemo(
    () => parseFinalBriefingView(bodyMarkdown, citedClauses, sheetSnapshot),
    [bodyMarkdown, citedClauses, sheetSnapshot]
  );

  const handleViewFullClause = (clauseId: string) => {
    setFocusedClauseRequest({ clauseId, token: Date.now() });
  };

  return (
    <div className="space-y-3.5">
      {/* 축 1: 원문 기준 요약 카드 */}
      <section
        aria-label="약관 원문 기준 안내"
        className="rounded-[var(--if-radius-lg)] border border-[var(--if-border)] bg-[var(--if-surface)] p-5 sm:p-6 shadow-[var(--if-shadow-card)]"
      >
        <div className="inline-flex items-center rounded-full border border-[var(--if-sage-border)] bg-[var(--if-sage-bg)] px-3 py-1 text-[11px] font-semibold text-[var(--if-sage-text)]">
          약관 원문 기준 안내
        </div>

        <h2 className="mt-3 text-[18px] sm:text-[20px] font-bold leading-snug tracking-tight text-[var(--if-text)]">
          {parsed.headline}
        </h2>

        {parsed.summaryItems.length > 0 ? (
          <div className="mt-4 space-y-2.5">
            {parsed.summaryItems.map((item, idx) => (
              <SummaryClauseRow
                key={item.id}
                label={item.label}
                detail={item.detail}
                badgeLabel={item.badgeLabel}
                tone={item.tone}
                clause={item.clause}
                quoteLine={item.quoteLine}
                defaultExpanded={idx === 0 && Boolean(item.clause)}
                onViewFullClause={handleViewFullClause}
              />
            ))}
          </div>
        ) : (
          <div className="mt-4">
            <BriefingMarkdown content={bodyMarkdown} />
          </div>
        )}

        {/* 원문 LLM 브리핑의 상세 수치·표가 누락되지 않도록 접이식 상세 본문 제공 */}
        {parsed.summaryItems.length > 0 && parsed.hasExtraMarkdownDetail && (
          <div className="mt-4 border-t border-[var(--if-border)] pt-3">
            <button
              type="button"
              onClick={() => setShowFullMarkdown((v) => !v)}
              className="inline-flex items-center gap-1.5 text-[12px] font-medium text-[var(--if-text-muted)] hover:text-[var(--if-text)] transition-colors"
            >
              {showFullMarkdown ? (
                <ChevronDown className="h-3.5 w-3.5" />
              ) : (
                <ChevronRight className="h-3.5 w-3.5" />
              )}
              <span>{showFullMarkdown ? '상세 안내 접기' : '상세 안내 전체 보기'}</span>
            </button>

            {showFullMarkdown && (
              <div className="mt-3 rounded-[var(--if-radius-md)] bg-[var(--if-surface-soft)]/70 p-4">
                <BriefingMarkdown content={bodyMarkdown} />
              </div>
            )}
          </div>
        )}
      </section>

      {/* 축 2: 확인 결과에 따라 달라지는 점 (조건별 분기 카드) */}
      {parsed.branchItems.length > 0 && (
        <section
          aria-label="확인 결과에 따라 달라지는 점"
          className="rounded-[var(--if-radius-lg)] border border-[var(--if-border)] bg-[var(--if-surface)] p-5 sm:p-6 shadow-[var(--if-shadow-card)]"
        >
          <div className="flex items-center gap-2">
            <span
              className="h-2.5 w-2.5 rounded-full bg-[var(--if-honey-dot)]"
              aria-hidden="true"
            />
            <h3 className="text-[14.5px] font-bold text-[var(--if-text)]">
              확인 결과에 따라 달라지는 점
            </h3>
          </div>

          <div className="mt-3.5 grid grid-cols-1 gap-3 sm:grid-cols-2">
            {parsed.branchItems.map((branch) => (
              <BranchClauseCard
                key={branch.id}
                badgeLabel={branch.badgeLabel}
                tone={branch.tone}
                description={branch.description}
                clause={branch.clause}
                quoteLine={branch.quoteLine}
                onViewFullClause={handleViewFullClause}
              />
            ))}
          </div>
        </section>
      )}

      {/* 축 3: 청구 전 서류 체크포인트 카드 */}
      {parsed.checkPoints.length > 0 && (
        <section
          aria-label="청구 전 서류 확인 포인트"
          className="rounded-[var(--if-radius-lg)] border border-[var(--if-border)] bg-[var(--if-surface)] p-5 sm:p-6 shadow-[var(--if-shadow-card)]"
        >
          <h3 className="text-[14.5px] font-bold text-[var(--if-text)]">
            청구 전 서류에서 이 부분을 확인해 보세요
          </h3>

          <div className="mt-3 space-y-1">
            {parsed.checkPoints.map((cp) => (
              <CheckPointClauseRow
                key={cp.id}
                documentLabel={cp.documentLabel}
                detail={cp.detail}
                clause={cp.clause}
                quoteLine={cp.quoteLine}
                onViewFullClause={handleViewFullClause}
              />
            ))}
          </div>
        </section>
      )}

      {/* 세대/판매기간별 약관 원문 차이 비교 카드 (Ambiguous 전용) */}
      {versionDiffCaveat && <VersionDiffCompareCard caveat={versionDiffCaveat} />}

      {/* 하단 접이식 근거 약관 원문 바 */}
      {citedClauses.length > 0 && (
        <CitedClausesAccordion
          clauses={citedClauses}
          focusRequest={focusedClauseRequest}
        />
      )}

      {/* 차분한 면책 고지 */}
      <DisclaimerFooter disclaimer={disclaimer} />
    </div>
  );
}
