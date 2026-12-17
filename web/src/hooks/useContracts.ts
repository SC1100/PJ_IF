import { useCallback, useEffect, useState } from 'react';
import type { IConsultationApi } from '../api/consultationApi';
import type { ContractSummaryDto, HealthResponseDto } from '../types/consultation';

export function useContracts(api: IConsultationApi) {
  const [contracts, setContracts] = useState<ContractSummaryDto[]>([]);
  const [health, setHealth] = useState<HealthResponseDto | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const reload = useCallback(async (signal?: AbortSignal) => {
    setLoading(true);
    setError(null);
    try {
      const [healthRes, contractsRes] = await Promise.all([
        api.getHealth(signal),
        api.getContracts(signal),
      ]);
      setHealth(healthRes);
      setContracts(contractsRes);
    } catch (err) {
      if ((err as Error).name === 'AbortError') return;
      setError(err instanceof Error ? err.message : '지원 약관 정보를 불러오지 못했습니다.');
    } finally {
      setLoading(false);
    }
  }, [api]);

  useEffect(() => {
    const controller = new AbortController();
    void reload(controller.signal);
    return () => controller.abort();
  }, [reload]);

  return { contracts, health, loading, error, reload };
}
