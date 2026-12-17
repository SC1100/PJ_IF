import { useCallback, useEffect, useState } from 'react';
import type { IConsultationApi } from '../api/consultationApi';
import type { SessionListItemDto } from '../types/consultation';

export function useSessions(api: IConsultationApi) {
  const [sessions, setSessions] = useState<SessionListItemDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const refresh = useCallback(async (signal?: AbortSignal) => {
    setLoading(true);
    setError(null);
    try {
      const list = await api.listSessions(20, signal);
      setSessions(list);
    } catch (err) {
      if ((err as Error).name === 'AbortError') return;
      setError(err instanceof Error ? err.message : '세션 목록을 불러오지 못했습니다.');
    } finally {
      setLoading(false);
    }
  }, [api]);

  const removeSession = useCallback(async (sessionId: string) => {
    await api.deleteSession(sessionId);
    setSessions((prev) => prev.filter((s) => s.sessionId !== sessionId));
  }, [api]);

  useEffect(() => {
    const controller = new AbortController();
    void refresh(controller.signal);
    return () => controller.abort();
  }, [refresh]);

  return { sessions, loading, error, refresh, removeSession };
}
