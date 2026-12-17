import { useState } from 'react';
import {
  AlertTriangle,
  CheckCircle2,
  ChevronDown,
  ChevronRight,
  CircleDashed,
  FileCheck2,
  HelpCircle,
  MinusCircle,
  ShieldAlert,
  Tag,
  X,
} from 'lucide-react';
import type { SheetSnapshotDto, TurnMetricsDto } from '../../types/consultation';

interface LiveSheetPanelProps {
  sheet: SheetSnapshotDto | null;
  lastMetrics: TurnMetricsDto | null;
  onClose?: () => void;
}

const RIDER_STYLE: Record<string, { label: string; cls: string }> = {
  Subscribed: {
    label: '가입',
    cls: 'bg-[var(--if-sage-bg)] text-[var(--if-sage-text)] border-[var(--if-sage-border)]',
  },
  NotSubscribed: {
    label: '미가입',
    cls: 'bg-[var(--if-stone-bg)] text-[var(--if-stone-text)] border-[var(--if-stone-border)]',
  },
  Unknown: {
    label: '미확인',
    cls: 'bg-[var(--if-honey-bg)] text-[var(--if-honey-text)] border-[var(--if-honey-border)]',
  },
  Unasked: {
    label: '미질문',
    cls: 'bg-[var(--if-surface)] text-[var(--if-text-muted)] border-[var(--if-border)]',
  },
};

const FIELD_STYLE: Record<string, { label: string; cls: string }> = {
  Filled: {
    label: '작성완료',
    cls: 'bg-[var(--if-sage-bg)] text-[var(--if-sage-text)]',
  },
  Pending: {
    label: '확인필요',
    cls: 'bg-[var(--if-honey-bg)] text-[var(--if-honey-text)]',
  },
  Unknown: {
    label: '미확인',
    cls: 'bg-[var(--if-honey-bg)] text-[var(--if-honey-text)]',
  },
  NotApplicable: {
    label: '해당없음',
    cls: 'bg-[var(--if-stone-bg)] text-[var(--if-stone-text)]',
  },
  Conflict: {
    label: '모순확인',
    cls: 'bg-[var(--if-danger-bg)] text-[var(--if-danger-text)]',
  },
};

function FieldStatusIcon({ status }: { status: string }) {
  switch (status) {
    case 'Filled':
      return <CheckCircle2 className="h-3.5 w-3.5 text-[var(--if-sage-text)]" />;
    case 'Conflict':
      return <AlertTriangle className="h-3.5 w-3.5 text-[var(--if-danger-text)]" />;
    case 'Unknown':
      return <HelpCircle className="h-3.5 w-3.5 text-[var(--if-honey-text)]" />;
    case 'NotApplicable':
      return <MinusCircle className="h-3.5 w-3.5 text-[var(--if-text-muted)]" />;
    default:
      return <CircleDashed className="h-3.5 w-3.5 text-[var(--if-text-secondary)]" />;
  }
}

export function LiveSheetPanel({ sheet, lastMetrics, onClose }: LiveSheetPanelProps) {
  const [metricsOpen, setMetricsOpen] = useState(false);

  return (
    <aside
      aria-label="실시간 상담 시트"
      className="flex h-full w-full flex-col border-l border-[var(--if-border)] bg-[var(--if-surface)]"
    >
      <div className="flex h-[56px] shrink-0 items-center justify-between border-b border-[var(--if-border)] px-4">
        <div>
          <h2 className="text-xs font-bold text-[var(--if-text)]">라이브 상담 시트</h2>
          <p className="text-[10px] text-[var(--if-text-muted)]">
            엔진 내부 스냅샷 (진단용)
          </p>
        </div>
        {onClose && (
          <button
            type="button"
            onClick={onClose}
            aria-label="상담 시트 닫기"
            className="rounded-full p-1.5 text-[var(--if-text-muted)] hover:bg-[var(--if-surface-soft)] hover:text-[var(--if-text)]"
          >
            <X className="h-4 w-4" />
          </button>
        )}
      </div>

      {!sheet ? (
        <div className="flex flex-1 items-center justify-center p-6 text-center text-xs text-[var(--if-text-muted)]">
          상담이 시작되면 파악된 계약 정보, 시트 항목, 심사 쟁점이 이곳에 실시간으로 표시됩니다.
        </div>
      ) : (
        <div className="flex-1 space-y-4 overflow-y-auto p-4 text-xs">
          <section className="space-y-2 rounded-[var(--if-radius-md)] border border-[var(--if-border)] bg-[var(--if-surface-soft)] p-3">
            <div className="flex items-center justify-between gap-2">
              <span className="font-semibold text-[var(--if-text)]">계약 및 약관 버전</span>
              <span className="rounded-full border border-[var(--if-border)] bg-[var(--if-surface)] px-2 py-0.5 font-mono text-[10px] text-[var(--if-text-secondary)]">
                {sheet.state}
              </span>
            </div>
            <div className="space-y-1 text-[11px] text-[var(--if-text-secondary)]">
              <p>
                <span className="text-[var(--if-text-muted)]">상품: </span>
                <strong className="text-[var(--if-text)]">
                  {sheet.contractContext.displayName ?? '(파악 중)'}
                </strong>
              </p>
              <p>
                <span className="text-[var(--if-text-muted)]">버전: </span>
                {sheet.contractContext.activeBaseVersionId
                  ? `${sheet.contractContext.generationLabel ?? ''} (${sheet.contractContext.activeBaseVersionId}) · ${sheet.contractContext.effectiveRange ?? ''}`
                  : '(미확정)'}
              </p>
              <p>
                <span className="text-[var(--if-text-muted)]">버전 상태: </span>
                <span className="font-mono font-medium">
                  {sheet.contractContext.versionResolutionState}
                </span>
                {sheet.contractContext.confirmedSubscriptionDate && (
                  <span> ({sheet.contractContext.confirmedSubscriptionDate})</span>
                )}
              </p>
              {sheet.userGoal && (
                <p className="border-t border-[var(--if-border)] pt-1.5">
                  <span className="text-[var(--if-text-muted)]">목적: </span>
                  {sheet.userGoal}
                </p>
              )}
            </div>
          </section>

          {sheet.contractContext.riders.length > 0 && (
            <section className="space-y-1.5">
              <h3 className="text-[11px] font-semibold text-[var(--if-text-muted)]">선택특약 상태</h3>
              <div className="space-y-1.5">
                {sheet.contractContext.riders.map((rider) => {
                  const style = RIDER_STYLE[rider.state] ?? RIDER_STYLE.Unasked;
                  return (
                    <div
                      key={rider.scopeId}
                      className="flex items-center justify-between gap-2 rounded-[var(--if-radius-sm)] border border-[var(--if-border)] px-2.5 py-1.5"
                    >
                      <span className="truncate text-[11px] text-[var(--if-text)]">
                        {rider.displayName}
                      </span>
                      <span
                        className={`shrink-0 rounded-full border px-2 py-0.5 text-[10px] font-semibold ${style.cls}`}
                      >
                        {style.label}
                      </span>
                    </div>
                  );
                })}
              </div>
            </section>
          )}

          {sheet.activatedTags.length > 0 && (
            <section className="space-y-1.5">
              <div className="flex items-center justify-between">
                <h3 className="flex items-center gap-1 text-[11px] font-semibold text-[var(--if-text-muted)]">
                  <Tag className="h-3 w-3" />
                  <span>활성 태그 ({sheet.activatedTags.length})</span>
                </h3>
                <span className="text-[10px] text-[var(--if-text-muted)]">
                  활성 조항 {sheet.activatedClauseCount}건
                </span>
              </div>
              <div className="flex flex-wrap gap-1">
                {sheet.activatedTags.map((tag) => (
                  <span
                    key={tag}
                    className="rounded-full border border-[var(--if-border)] bg-[var(--if-surface-soft)] px-2 py-0.5 text-[10px] font-medium text-[var(--if-text-secondary)]"
                  >
                    #{tag}
                  </span>
                ))}
              </div>
            </section>
          )}

          <section className="space-y-2">
            <div className="flex items-center justify-between">
              <h3 className="text-[11px] font-semibold text-[var(--if-text-muted)]">
                상담 시트 항목 ({sheet.fields.length})
              </h3>
              {sheet.shortCircuitExcluded && (
                <span className="rounded-full bg-[var(--if-danger-bg)] px-2 py-0.5 text-[10px] font-semibold text-[var(--if-danger-text)]">
                  결격 단락 확정
                </span>
              )}
            </div>

            {sheet.fields.length === 0 ? (
              <p className="rounded-[var(--if-radius-sm)] border border-dashed border-[var(--if-border)] p-3 text-[11px] text-[var(--if-text-muted)]">
                조항 활성화 후 필요한 확인 항목만 동적으로 조립됩니다.
              </p>
            ) : (
              <div className="space-y-2">
                {sheet.fields.map((field) => {
                  const st = FIELD_STYLE[field.status] ?? FIELD_STYLE.Pending;
                  return (
                    <div
                      key={field.fieldId}
                      className="space-y-1.5 rounded-[var(--if-radius-sm)] border border-[var(--if-border)] bg-[var(--if-surface)] p-2.5"
                    >
                      <div className="flex items-start justify-between gap-2">
                        <div className="flex min-w-0 items-start gap-1.5">
                          <FieldStatusIcon status={field.status} />
                          <span className="text-[11px] font-semibold leading-snug text-[var(--if-text)]">
                            {field.title}
                          </span>
                        </div>
                        <span
                          className={`shrink-0 rounded-full px-2 py-0.5 text-[10px] font-semibold ${st.cls}`}
                        >
                          {st.label}
                        </span>
                      </div>

                      <div className="flex flex-wrap gap-1">
                        {field.triggersExclusion && (
                          <span className="inline-flex items-center gap-0.5 rounded-full bg-[var(--if-danger-bg)] px-2 py-0.5 text-[10px] font-semibold text-[var(--if-danger-text)]">
                            <ShieldAlert className="h-3 w-3" />
                            면책감지
                          </span>
                        )}
                        {field.isProvisoField && (
                          <span className="rounded-full bg-[var(--if-sage-bg)] px-2 py-0.5 text-[10px] font-semibold text-[var(--if-sage-text)]">
                            예외단서 확인
                          </span>
                        )}
                      </div>

                      {field.recordedContent && (
                        <p className="text-[11px] leading-relaxed text-[var(--if-text-secondary)]">
                          {field.recordedContent}
                        </p>
                      )}
                      {field.conflictingContent && (
                        <p className="rounded-[var(--if-radius-sm)] bg-[var(--if-danger-bg)] px-2 py-1 text-[11px] text-[var(--if-danger-text)]">
                          상충 내용: {field.conflictingContent}
                        </p>
                      )}
                      {field.documentCheckHint && (
                        <p className="text-[10px] text-[var(--if-text-muted)]">
                          확인 서류: {field.documentCheckHint}
                        </p>
                      )}
                    </div>
                  );
                })}
              </div>
            )}
          </section>

          {sheet.detectedIssues.length > 0 && (
            <section className="space-y-2">
              <h3 className="flex items-center gap-1 text-[11px] font-semibold text-[var(--if-text-muted)]">
                <FileCheck2 className="h-3.5 w-3.5" />
                <span>포착된 실무 심사 쟁점 ({sheet.detectedIssues.length})</span>
              </h3>
              <div className="space-y-2">
                {sheet.detectedIssues.map((issue) => (
                  <div
                    key={issue.issueId}
                    className="space-y-1.5 rounded-[var(--if-radius-sm)] border border-[var(--if-honey-border)] bg-[var(--if-honey-bg)]/50 p-2.5"
                  >
                    <p className="text-[11px] font-semibold text-[var(--if-text)]">{issue.title}</p>
                    <p className="text-[11px] leading-relaxed text-[var(--if-text-secondary)]">
                      {issue.summary}
                    </p>
                    {issue.documentCheckPoints.length > 0 && (
                      <ul className="list-disc space-y-0.5 pl-4 text-[10px] text-[var(--if-text-secondary)]">
                        {issue.documentCheckPoints.map((doc) => (
                          <li key={doc}>{doc}</li>
                        ))}
                      </ul>
                    )}
                  </div>
                ))}
              </div>
            </section>
          )}

          {lastMetrics && (
            <section className="rounded-[var(--if-radius-sm)] border border-[var(--if-border)]">
              <button
                type="button"
                onClick={() => setMetricsOpen((v) => !v)}
                className="flex w-full items-center justify-between px-2.5 py-2 text-[11px] font-medium text-[var(--if-text-muted)] hover:bg-[var(--if-surface-soft)]"
              >
                <span>최근 턴 실행 메트릭</span>
                {metricsOpen ? (
                  <ChevronDown className="h-3.5 w-3.5" />
                ) : (
                  <ChevronRight className="h-3.5 w-3.5" />
                )}
              </button>
              {metricsOpen && (
                <div className="grid grid-cols-3 gap-2 border-t border-[var(--if-border)] p-2.5 font-mono text-[10px]">
                  <div>
                    <p className="text-[var(--if-text-muted)]">응답시간</p>
                    <p className="font-semibold text-[var(--if-text)]">{lastMetrics.elapsedMs}ms</p>
                  </div>
                  <div>
                    <p className="text-[var(--if-text-muted)]">Prompt</p>
                    <p className="font-semibold text-[var(--if-text)]">
                      {lastMetrics.promptTokens ?? '-'}
                    </p>
                  </div>
                  <div>
                    <p className="text-[var(--if-text-muted)]">Completion</p>
                    <p className="font-semibold text-[var(--if-text)]">
                      {lastMetrics.completionTokens ?? '-'}
                    </p>
                  </div>
                </div>
              )}
            </section>
          )}
        </div>
      )}
    </aside>
  );
}
