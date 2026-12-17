import { useCallback, useEffect, useRef, useState } from 'react';
import { ConsultationApiError, type IConsultationApi } from '../api/consultationApi';
import type {
  ChatDisplayMessage,
  SessionDetailDto,
  SheetSnapshotDto,
  SseProgressEventDto,
  TurnMetricsDto,
} from '../types/consultation';

interface UseConsultationOptions {
  api: IConsultationApi;
  onSessionMutated?: () => void;
}

export function useConsultation({ api, onSessionMutated }: UseConsultationOptions) {
  const [sessionId, setSessionId] = useState<string | null>(null);
  const [openingMessage, setOpeningMessage] = useState<string>('');
  const [messages, setMessages] = useState<ChatDisplayMessage[]>([]);
  const [sheetSnapshot, setSheetSnapshot] = useState<SheetSnapshotDto | null>(null);
  const [lastMetrics, setLastMetrics] = useState<TurnMetricsDto | null>(null);

  const [isLoadingSession, setIsLoadingSession] = useState(false);
  const [isStreaming, setIsStreaming] = useState(false);
  const [progress, setProgress] = useState<SseProgressEventDto | null>(null);
  const [error, setError] = useState<string | null>(null);

  const activeAbortRef = useRef<AbortController | null>(null);
  const isSubmittingRef = useRef(false);

  const abortActiveStream = useCallback(() => {
    activeAbortRef.current?.abort();
    activeAbortRef.current = null;
    isSubmittingRef.current = false;
    setIsStreaming(false);
    setProgress(null);
  }, []);

  useEffect(() => {
    return () => {
      activeAbortRef.current?.abort();
    };
  }, []);

  // API 모드 전환 시 현재 상태 초기화
  useEffect(() => {
    abortActiveStream();
    setSessionId(null);
    setOpeningMessage('');
    setMessages([]);
    setSheetSnapshot(null);
    setLastMetrics(null);
    setError(null);
  }, [api, abortActiveStream]);

  const startNewSession = useCallback(async () => {
    abortActiveStream();
    setError(null);
    setIsLoadingSession(true);
    try {
      const created = await api.createSession();
      setSessionId(created.sessionId);
      setOpeningMessage(created.openingMessage);
      setMessages([]);
      setSheetSnapshot(created.sheetSnapshot);
      setLastMetrics(null);
      onSessionMutated?.();
      return created.sessionId;
    } catch (err) {
      setError(err instanceof Error ? err.message : '새 상담 세션을 생성하지 못했습니다.');
      return null;
    } finally {
      setIsLoadingSession(false);
    }
  }, [api, abortActiveStream, onSessionMutated]);

  const loadSession = useCallback(async (targetSessionId: string) => {
    abortActiveStream();
    setError(null);
    setIsLoadingSession(true);
    try {
      const detail: SessionDetailDto = await api.getSession(targetSessionId);
      setSessionId(detail.sessionId);
      setOpeningMessage(detail.openingMessage);
      setSheetSnapshot(detail.sheetSnapshot);
      setLastMetrics(null);
      setMessages(
        detail.messages.map((m, idx) => ({
          id: `${detail.sessionId}_${m.turn}_${m.role}_${idx}`,
          turn: m.turn,
          role: m.role === 'user' ? 'user' : 'assistant',
          content: m.content,
          timestamp: m.timestamp,
          responseKind: m.responseKind,
          citedClauses: m.citedClauses,
          versionDiffCaveat: m.versionDiffCaveat,
          disclaimer: m.disclaimer,
        }))
      );
    } catch (err) {
      setError(err instanceof Error ? err.message : '세션을 불러오지 못했습니다.');
    } finally {
      setIsLoadingSession(false);
    }
  }, [api, abortActiveStream]);

  const clearCurrentSession = useCallback(() => {
    abortActiveStream();
    setSessionId(null);
    setOpeningMessage('');
    setMessages([]);
    setSheetSnapshot(null);
    setLastMetrics(null);
    setError(null);
  }, [abortActiveStream]);

  const sendMessage = useCallback(
    async (rawText: string) => {
      const trimmed = rawText.trim();
      if (!trimmed || isSubmittingRef.current) {
        return;
      }

      isSubmittingRef.current = true;
      setError(null);
      setIsStreaming(true);
      setProgress({ stage: '상담 요청 준비 중', elapsedMs: 0 });

      const controller = new AbortController();
      activeAbortRef.current = controller;

      let activeSessionId = sessionId;
      try {
        if (!activeSessionId) {
          const created = await api.createSession(controller.signal);
          activeSessionId = created.sessionId;
          setSessionId(created.sessionId);
          setOpeningMessage(created.openingMessage);
          setSheetSnapshot(created.sheetSnapshot);
        }

        const optimisticUserMessage: ChatDisplayMessage = {
          id: `temp_user_${Date.now()}`,
          turn: messages.length > 0 ? messages[messages.length - 1].turn + 1 : 1,
          role: 'user',
          content: trimmed,
          timestamp: new Date().toISOString(),
        };

        setMessages((prev) => [...prev, optimisticUserMessage]);

        const result = await api.sendTurnStream(activeSessionId, trimmed, {
          signal: controller.signal,
          onProgress: (evt) => setProgress(evt),
        });

        const assistantMessage: ChatDisplayMessage = {
          id: `${result.sessionId}_${result.turnNumber}_assistant_${Date.now()}`,
          turn: result.turnNumber,
          role: 'assistant',
          content: result.bodyMarkdown,
          timestamp: new Date().toISOString(),
          responseKind: result.responseKind,
          citedClauses: result.citedClauses,
          versionDiffCaveat: result.versionDiffCaveat,
          disclaimer: result.disclaimer,
          metrics: result.metrics,
        };

        setMessages((prev) => [...prev, assistantMessage]);
        setSheetSnapshot(result.sheetSnapshot);
        setLastMetrics(result.metrics);
        onSessionMutated?.();
      } catch (err) {
        if ((err as Error).name === 'AbortError') {
          return;
        }
        const message =
          err instanceof ConsultationApiError
            ? err.message
            : err instanceof Error
              ? err.message
              : '상담 처리 중 오류가 발생했습니다.';
        setError(message);
      } finally {
        if (activeAbortRef.current === controller) {
          activeAbortRef.current = null;
        }
        isSubmittingRef.current = false;
        setIsStreaming(false);
        setProgress(null);
      }
    },
    [api, sessionId, messages, onSessionMutated]
  );

  return {
    sessionId,
    openingMessage,
    messages,
    sheetSnapshot,
    lastMetrics,
    isLoadingSession,
    isStreaming,
    progress,
    error,
    clearError: () => setError(null),
    startNewSession,
    loadSession,
    clearCurrentSession,
    sendMessage,
    cancelStream: abortActiveStream,
  };
}
