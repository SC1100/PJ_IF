import { useCallback, useMemo, useState } from 'react';
import { AlertCircle, X } from 'lucide-react';
import { HttpConsultationApi } from '../api/httpConsultationApi';
import { ChatComposer } from '../components/chat/ChatComposer';
import { MessageList } from '../components/chat/MessageList';
import { OpeningEmptyState } from '../components/chat/OpeningEmptyState';
import { ProgressBanner } from '../components/chat/ProgressBanner';
import { AppShell } from '../components/layout/AppShell';
import { Sidebar } from '../components/layout/Sidebar';
import { TopBar } from '../components/layout/TopBar';
import { LiveSheetPanel } from '../components/sheet/LiveSheetPanel';
import { appEnv } from '../config/env';
import { useConsultation } from '../hooks/useConsultation';
import { useContracts } from '../hooks/useContracts';
import { useSessions } from '../hooks/useSessions';

export function ConsultationPage() {
  const [isSheetOpen, setIsSheetOpen] = useState<boolean>(appEnv.defaultSheetOpen);
  const [isSidebarOpen, setIsSidebarOpen] = useState(false);

  const api = useMemo(() => new HttpConsultationApi(appEnv.apiBaseUrl), []);

  const { contracts, health, error: contractsError } = useContracts(api);
  const {
    sessions,
    loading: loadingSessions,
    refresh: refreshSessions,
    removeSession,
  } = useSessions(api);

  const handleSessionMutated = useCallback(() => {
    void refreshSessions();
  }, [refreshSessions]);

  const consultation = useConsultation({
    api,
    onSessionMutated: handleSessionMutated,
  });

  const handleDeleteSession = useCallback(
    async (targetId: string) => {
      await removeSession(targetId);
      if (consultation.sessionId === targetId) {
        consultation.clearCurrentSession();
      }
    },
    [removeSession, consultation]
  );

  const isEmpty = consultation.messages.length === 0;
  const isFinalBriefing = consultation.sheetSnapshot?.state === 'FinalBriefing';
  const activeError = consultation.error || contractsError;

  return (
    <AppShell
      isSidebarOpen={isSidebarOpen}
      isSheetOpen={isSheetOpen}
      onCloseSidebar={() => setIsSidebarOpen(false)}
      onCloseSheet={() => setIsSheetOpen(false)}
      topBar={
        <TopBar
          contractContext={consultation.sheetSnapshot?.contractContext}
          onToggleSidebar={() => setIsSidebarOpen((v) => !v)}
          onNewSession={() => void consultation.startNewSession()}
        />
      }
      sidebar={
        <Sidebar
          contracts={contracts}
          health={health}
          sessions={sessions}
          activeSessionId={consultation.sessionId}
          loadingSessions={loadingSessions}
          isSheetOpen={isSheetOpen}
          onNewSession={() => void consultation.startNewSession()}
          onSelectSession={(id) => void consultation.loadSession(id)}
          onDeleteSession={(id) => void handleDeleteSession(id)}
          onToggleSheet={() => setIsSheetOpen((v) => !v)}
          onClose={() => setIsSidebarOpen(false)}
        />
      }
      rightPanel={
        <LiveSheetPanel
          sheet={consultation.sheetSnapshot}
          lastMetrics={consultation.lastMetrics}
          onClose={() => setIsSheetOpen(false)}
        />
      }
      main={
        <>
          <div className="flex-1 overflow-y-auto">
            {isEmpty ? (
              <OpeningEmptyState
                openingMessage={consultation.openingMessage}
                contracts={contracts}
              />
            ) : (
              <MessageList
                messages={consultation.messages}
                sheetSnapshot={consultation.sheetSnapshot}
                isStreaming={consultation.isStreaming}
                onQuickSkip={() => void consultation.sendMessage('잘 모르겠어요')}
              />
            )}

            {consultation.progress && (
              <div className="mx-auto w-full max-w-[var(--if-chat-max-width)] px-4 sm:px-6 pb-4">
                <ProgressBanner
                  progress={consultation.progress}
                  onCancel={consultation.cancelStream}
                />
              </div>
            )}

            {activeError && (
              <div className="mx-auto w-full max-w-[var(--if-chat-max-width)] px-4 sm:px-6 pb-4">
                <div
                  role="alert"
                  className="flex items-start justify-between gap-2 rounded-[var(--if-radius-md)] border border-[var(--if-danger-border)] bg-[var(--if-danger-bg)] px-4 py-3 text-xs text-[var(--if-danger-text)]"
                >
                  <div className="flex items-start gap-2">
                    <AlertCircle className="mt-0.5 h-4 w-4 shrink-0" />
                    <div className="space-y-0.5">
                      <p className="font-semibold">백엔드 연결 또는 상담 처리 중 오류가 발생했습니다</p>
                      <p className="opacity-90">{activeError}</p>
                      <p className="pt-0.5 text-[11px] opacity-80">
                        백엔드 서버(`InterFacer.Api`, 포트 5080)가 실행 중인지 확인해 주세요.
                      </p>
                    </div>
                  </div>
                  {consultation.error && (
                    <button
                      type="button"
                      onClick={consultation.clearError}
                      aria-label="오류 닫기"
                      className="rounded-full p-1 hover:bg-black/5"
                    >
                      <X className="h-3.5 w-3.5" />
                    </button>
                  )}
                </div>
              </div>
            )}
          </div>

          <div className="shrink-0 bg-gradient-to-t from-[var(--if-bg)] via-[var(--if-bg)] to-transparent">
            <ChatComposer
              disabled={consultation.isLoadingSession}
              isStreaming={consultation.isStreaming}
              placeholder={
                isFinalBriefing
                  ? '영수증이나 특약을 확인하셨다면 이어서 알려주세요...'
                  : '편하게 일상 말로 답해 주세요...'
              }
              helperText={
                isFinalBriefing
                  ? ''
                  : '기억나지 않는 내용은 편하게 건너뛰셔도 괜찮아요'
              }
              onSend={(text) => void consultation.sendMessage(text)}
              onCancel={consultation.cancelStream}
            />
          </div>
        </>
      }
    />
  );
}
