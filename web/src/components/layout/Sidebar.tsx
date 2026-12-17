import { useState } from 'react';
import {
  ChevronDown,
  ChevronRight,
  FileText,
  MessageSquare,
  PanelRight,
  Plus,
  Trash2,
  X,
} from 'lucide-react';
import type {
  ContractSummaryDto,
  HealthResponseDto,
  SessionListItemDto,
} from '../../types/consultation';

interface SidebarProps {
  contracts: ContractSummaryDto[];
  health?: HealthResponseDto | null;
  sessions: SessionListItemDto[];
  activeSessionId: string | null;
  loadingSessions: boolean;
  isSheetOpen: boolean;
  onNewSession: () => void;
  onSelectSession: (sessionId: string) => void;
  onDeleteSession: (sessionId: string) => void;
  onToggleSheet: () => void;
  onClose: () => void;
}

const STATE_LABELS: Record<string, string> = {
  Opening: '시작',
  ContextGathering: '상품확인',
  FactCollection: '사실수집',
  ActiveExploration: '약관탐색',
  FinalBriefing: '안내완료',
};

export function Sidebar({
  contracts,
  health,
  sessions,
  activeSessionId,
  loadingSessions,
  isSheetOpen,
  onNewSession,
  onSelectSession,
  onDeleteSession,
  onToggleSheet,
  onClose,
}: SidebarProps) {
  const [contractsExpanded, setContractsExpanded] = useState(false);

  return (
    <aside
      aria-label="상담 내역 및 메뉴"
      className="flex h-full w-full flex-col border-r border-[var(--if-border)] bg-[var(--if-surface)]"
    >
      <div className="flex h-[var(--if-topbar-height)] shrink-0 items-center justify-between border-b border-[var(--if-border)] px-4">
        <span className="text-sm font-bold text-[var(--if-text)]">상담 메뉴</span>
        <button
          type="button"
          onClick={onClose}
          aria-label="메뉴 닫기"
          className="inline-flex h-8 w-8 items-center justify-center rounded-full text-[var(--if-text-muted)] hover:bg-[var(--if-surface-soft)] hover:text-[var(--if-text)] transition-colors"
        >
          <X className="h-4 w-4" />
        </button>
      </div>

      <div className="p-3.5 pb-2">
        <button
          type="button"
          onClick={() => {
            onNewSession();
            onClose();
          }}
          className="inline-flex w-full items-center justify-center gap-1.5 rounded-full bg-[var(--if-accent)] px-4 py-2.5 text-xs font-semibold text-[var(--if-accent-foreground)] hover:bg-[var(--if-accent-hover)] transition-colors"
        >
          <Plus className="h-3.5 w-3.5" />
          <span>새 상담 시작</span>
        </button>
      </div>

      <div className="border-b border-[var(--if-border)] px-3.5 py-3">
        <button
          type="button"
          onClick={() => setContractsExpanded((v) => !v)}
          className="flex w-full items-center justify-between text-left text-[11px] font-semibold text-[var(--if-text-secondary)]"
        >
          <span className="flex items-center gap-1.5">
            <FileText className="h-3.5 w-3.5 text-[var(--if-text-muted)]" />
            <span>지원 약관 ({contracts.length}개 상품)</span>
          </span>
          {contractsExpanded ? (
            <ChevronDown className="h-3.5 w-3.5 text-[var(--if-text-muted)]" />
          ) : (
            <ChevronRight className="h-3.5 w-3.5 text-[var(--if-text-muted)]" />
          )}
        </button>

        {contracts.length === 0 ? (
          <p className="mt-2 text-[11px] text-[var(--if-text-muted)]">
            약관 메타데이터를 불러오는 중입니다.
          </p>
        ) : (
          <div className="mt-2 space-y-1.5">
            {contracts.map((contract) => (
              <div
                key={contract.contractGroupId}
                className="rounded-[var(--if-radius-sm)] border border-[var(--if-border)] bg-[var(--if-surface-soft)] p-2.5 text-[11px]"
              >
                <p className="font-semibold text-[var(--if-text)]">{contract.displayName}</p>
                <p className="mt-0.5 text-[10px] text-[var(--if-text-muted)]">
                  판매기간: {contract.supportedRangeText}
                </p>
                {contractsExpanded && (
                  <div className="mt-2 space-y-1 border-t border-[var(--if-border)] pt-1.5">
                    {contract.versions.map((v) => (
                      <div
                        key={v.versionId}
                        className="flex items-center justify-between text-[10px] text-[var(--if-text-secondary)]"
                      >
                        <span className="font-medium">
                          {v.generationLabel ? `${v.generationLabel} (${v.versionId})` : v.versionId}
                        </span>
                        <span className="text-[var(--if-text-muted)]">
                          {v.effectiveFrom}~{v.effectiveTo ?? '현재'}
                        </span>
                      </div>
                    ))}
                  </div>
                )}
              </div>
            ))}
          </div>
        )}
      </div>

      <div className="flex-1 overflow-y-auto px-3.5 py-3">
        <p className="mb-2 text-[11px] font-semibold text-[var(--if-text-muted)]">
          최근 상담 ({sessions.length})
        </p>

        {loadingSessions && sessions.length === 0 ? (
          <p className="text-xs text-[var(--if-text-muted)]">목록을 불러오는 중...</p>
        ) : sessions.length === 0 ? (
          <p className="rounded-[var(--if-radius-sm)] border border-dashed border-[var(--if-border)] p-3 text-center text-[11px] text-[var(--if-text-muted)]">
            저장된 상담 내역이 없습니다.
          </p>
        ) : (
          <ul className="space-y-1">
            {sessions.map((session) => {
              const isActive = session.sessionId === activeSessionId;
              const label = STATE_LABELS[session.state] ?? session.state;
              const title = session.userGoal?.trim() || '새 상담 (목적 파악 중)';

              return (
                <li key={session.sessionId} className="group relative">
                  <button
                    type="button"
                    onClick={() => {
                      onSelectSession(session.sessionId);
                      onClose();
                    }}
                    className={`flex w-full items-start gap-2 rounded-[var(--if-radius-sm)] px-2.5 py-2 pr-8 text-left transition-colors ${
                      isActive
                        ? 'bg-[var(--if-surface-muted)] text-[var(--if-text)]'
                        : 'hover:bg-[var(--if-surface-soft)] text-[var(--if-text-secondary)]'
                    }`}
                  >
                    <MessageSquare className="mt-0.5 h-3.5 w-3.5 shrink-0 text-[var(--if-text-muted)]" />
                    <div className="min-w-0 flex-1">
                      <p className="truncate text-xs font-medium text-[var(--if-text)]">{title}</p>
                      <div className="mt-0.5 flex items-center gap-1.5 text-[10px] text-[var(--if-text-muted)]">
                        <span>{label}</span>
                        <span>·</span>
                        <span>{new Date(session.updatedAt).toLocaleDateString('ko-KR')}</span>
                      </div>
                    </div>
                  </button>

                  <button
                    type="button"
                    aria-label="세션 삭제"
                    onClick={(e) => {
                      e.stopPropagation();
                      onDeleteSession(session.sessionId);
                    }}
                    className="absolute right-1.5 top-2 rounded-full p-1 text-[var(--if-text-muted)] opacity-0 hover:bg-[var(--if-danger-bg)] hover:text-[var(--if-danger-text)] group-hover:opacity-100 focus:opacity-100 transition-opacity"
                  >
                    <Trash2 className="h-3.5 w-3.5" />
                  </button>
                </li>
              );
            })}
          </ul>
        )}
      </div>

      <div className="shrink-0 space-y-2 border-t border-[var(--if-border)] bg-[var(--if-surface-soft)]/70 p-3.5">
        <p className="text-[10px] font-semibold uppercase tracking-wider text-[var(--if-text-muted)]">
          검증 · 진단 도구
        </p>

        <button
          type="button"
          onClick={() => {
            onToggleSheet();
            onClose();
          }}
          className={`flex w-full items-center justify-between rounded-[var(--if-radius-sm)] border px-3 py-2 text-xs font-medium transition-colors ${
            isSheetOpen
              ? 'border-[var(--if-accent)] bg-[var(--if-accent)] text-[var(--if-accent-foreground)]'
              : 'border-[var(--if-border)] bg-[var(--if-surface)] text-[var(--if-text)] hover:bg-[var(--if-surface-muted)]'
          }`}
        >
          <span className="flex items-center gap-2">
            <PanelRight className="h-3.5 w-3.5" />
            <span>라이브 상담 시트</span>
          </span>
          <span className="text-[10px] opacity-80">{isSheetOpen ? '열림' : '닫힘'}</span>
        </button>

        {health && !health.llmConfigured && (
          <p className="rounded-[var(--if-radius-sm)] border border-[var(--if-warning-border)] bg-[var(--if-warning-bg)] px-2.5 py-1.5 text-[10px] leading-snug text-[var(--if-warning-text)]">
            LLM 연결 설정(`appsettings.Local.json`)을 확인해 주세요.
          </p>
        )}
      </div>
    </aside>
  );
}
