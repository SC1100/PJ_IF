import { useEffect, useRef } from 'react';
import { AlertCircle, Sparkles } from 'lucide-react';
import type { ChatDisplayMessage, SheetSnapshotDto } from '../../types/consultation';
import { BriefingMarkdown } from '../briefing/BriefingMarkdown';
import { CitedClausesAccordion } from '../briefing/CitedClausesAccordion';
import { FinalBriefingReport } from '../briefing/FinalBriefingReport';
import { OutOfRangeBanner } from './OutOfRangeBanner';

interface MessageListProps {
  messages: ChatDisplayMessage[];
  sheetSnapshot: SheetSnapshotDto | null;
  isStreaming: boolean;
  onQuickSkip?: () => void;
}

export function MessageList({
  messages,
  sheetSnapshot,
  isStreaming,
  onQuickSkip,
}: MessageListProps) {
  const bottomRef = useRef<HTMLDivElement | null>(null);

  useEffect(() => {
    bottomRef.current?.scrollIntoView({ behavior: 'smooth', block: 'end' });
  }, [messages.length]);

  const lastMessageIndex = messages.length - 1;

  return (
    <div className="mx-auto flex w-full max-w-[var(--if-chat-max-width)] flex-col gap-5 px-4 sm:px-6 pt-7 pb-6">
      {messages.map((msg, index) => {
        if (msg.role === 'user') {
          return (
            <div key={msg.id} className="flex justify-end">
              <div className="max-w-[82%] sm:max-w-[74%] rounded-[22px] bg-[var(--if-user-bubble)] px-5 py-3.5 text-[14px] leading-relaxed text-[var(--if-text)] whitespace-pre-wrap">
                {msg.content}
              </div>
            </div>
          );
        }

        const kind = msg.responseKind ?? 'Question';
        const isFinalBriefing = kind === 'FinalBriefing';
        const isOutOfRange = kind === 'OutOfCatalogRange';
        const isConflict = kind === 'Conflict';
        const isLatestMessage = index === lastMessageIndex;
        const showSkipChip =
          isLatestMessage &&
          !isStreaming &&
          Boolean(onQuickSkip) &&
          (kind === 'Question' || kind === 'ContextGathering');

        // 최종 브리핑: 채팅 말풍선과 분리된 3축 리포트 카드 (design_draft_v2)
        if (isFinalBriefing) {
          return (
            <article key={msg.id} className="w-full">
              <FinalBriefingReport
                bodyMarkdown={msg.content}
                citedClauses={msg.citedClauses ?? []}
                versionDiffCaveat={msg.versionDiffCaveat}
                disclaimer={msg.disclaimer}
                sheetSnapshot={sheetSnapshot}
              />
            </article>
          );
        }

        // 활성 상담 질문 / 충돌 확인 / 범위 밖 대기 카드 (design_draft_v1)
        return (
          <article key={msg.id} className="w-full space-y-3">
            <div className="rounded-[var(--if-radius-lg)] border border-[var(--if-border)] bg-[var(--if-surface)] p-5 sm:p-6 shadow-[var(--if-shadow-card)]">
              <header className="mb-3 flex items-center gap-2.5">
                <span className="inline-flex h-7 w-7 items-center justify-center rounded-full bg-[var(--if-surface-muted)] text-[var(--if-text-secondary)]">
                  <Sparkles className="h-3.5 w-3.5" />
                </span>
                <span className="text-[13px] font-bold text-[var(--if-text)]">InterFacer AI</span>
                {isConflict && (
                  <span className="rounded-full border border-[var(--if-danger-border)] bg-[var(--if-danger-bg)] px-2.5 py-0.5 text-[10.5px] font-semibold text-[var(--if-danger-text)]">
                    사실관계 확인
                  </span>
                )}
              </header>

              {isOutOfRange && (
                <OutOfRangeBanner
                  supportedRangeText={sheetSnapshot?.contractContext.supportedRangeText}
                  unregisteredDateText={sheetSnapshot?.contractContext.unregisteredSubscriptionDateText}
                />
              )}

              {isConflict && (
                <div className="mb-3 flex items-center gap-2 rounded-[var(--if-radius-sm)] border border-[var(--if-danger-border)] bg-[var(--if-danger-bg)] px-3 py-2 text-xs text-[var(--if-danger-text)]">
                  <AlertCircle className="h-4 w-4 shrink-0" />
                  <span>앞선 내용과 다른 부분이 있어 정확한 사실관계를 확인하고 있어요.</span>
                </div>
              )}

              <BriefingMarkdown content={msg.content} />

              {msg.citedClauses && msg.citedClauses.length > 0 && (
                <div className="mt-4">
                  <CitedClausesAccordion clauses={msg.citedClauses} />
                </div>
              )}
            </div>

            {showSkipChip && (
              <div className="flex flex-wrap items-center gap-2 pl-1">
                <button
                  type="button"
                  onClick={onQuickSkip}
                  className="inline-flex items-center rounded-full border border-dashed border-[var(--if-border-strong)] bg-[var(--if-surface-soft)] px-4 py-2 text-[12.5px] font-medium text-[var(--if-text-secondary)] hover:border-[var(--if-border-active)] hover:bg-[var(--if-surface-muted)] hover:text-[var(--if-text)] transition-colors"
                >
                  잘 모르겠어요 (건너뛰기)
                </button>
              </div>
            )}
          </article>
        );
      })}
      <div ref={bottomRef} />
    </div>
  );
}
