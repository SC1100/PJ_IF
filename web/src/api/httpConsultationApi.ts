import type {
  ApiErrorDto,
  ContractSummaryDto,
  CreateSessionResponseDto,
  HealthResponseDto,
  SessionDetailDto,
  SessionListItemDto,
  SseProgressEventDto,
  TurnResultDto,
} from '../types/consultation';
import { ConsultationApiError, type IConsultationApi, type StreamTurnHandlers } from './consultationApi';

export class HttpConsultationApi implements IConsultationApi {
  private readonly baseUrl: string;

  constructor(baseUrl: string) {
    this.baseUrl = baseUrl.replace(/\/+$/, '');
  }

  private url(path: string): string {
    return `${this.baseUrl}${path}`;
  }

  private async requestJson<T>(path: string, init?: RequestInit): Promise<T> {
    const response = await fetch(this.url(path), {
      ...init,
      headers: {
        Accept: 'application/json',
        ...(init?.body ? { 'Content-Type': 'application/json' } : {}),
        ...(init?.headers ?? {}),
      },
    });

    if (!response.ok) {
      let errorPayload: ApiErrorDto | null = null;
      try {
        errorPayload = (await response.json()) as ApiErrorDto;
      } catch {
        // non-JSON error body
      }
      throw new ConsultationApiError(
        errorPayload?.code ?? `HTTP_${response.status}`,
        errorPayload?.message ?? `요청 처리 중 오류가 발생했습니다 (HTTP ${response.status}).`,
        response.status
      );
    }

    if (response.status === 204) {
      return undefined as T;
    }

    return (await response.json()) as T;
  }

  getHealth(signal?: AbortSignal): Promise<HealthResponseDto> {
    return this.requestJson<HealthResponseDto>('/api/health', { signal });
  }

  getContracts(signal?: AbortSignal): Promise<ContractSummaryDto[]> {
    return this.requestJson<ContractSummaryDto[]>('/api/contracts', { signal });
  }

  createSession(signal?: AbortSignal): Promise<CreateSessionResponseDto> {
    return this.requestJson<CreateSessionResponseDto>('/api/sessions', {
      method: 'POST',
      signal,
    });
  }

  listSessions(limit = 20, signal?: AbortSignal): Promise<SessionListItemDto[]> {
    return this.requestJson<SessionListItemDto[]>(`/api/sessions?limit=${limit}`, { signal });
  }

  getSession(sessionId: string, signal?: AbortSignal): Promise<SessionDetailDto> {
    return this.requestJson<SessionDetailDto>(`/api/sessions/${encodeURIComponent(sessionId)}`, {
      signal,
    });
  }

  deleteSession(sessionId: string, signal?: AbortSignal): Promise<void> {
    return this.requestJson<void>(`/api/sessions/${encodeURIComponent(sessionId)}`, {
      method: 'DELETE',
      signal,
    });
  }

  async sendTurnStream(
    sessionId: string,
    message: string,
    handlers?: StreamTurnHandlers
  ): Promise<TurnResultDto> {
    const response = await fetch(
      this.url(`/api/sessions/${encodeURIComponent(sessionId)}/turns/stream`),
      {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          Accept: 'text/event-stream',
        },
        body: JSON.stringify({ message }),
        signal: handlers?.signal,
      }
    );

    if (!response.ok || !response.body) {
      throw new ConsultationApiError(
        `HTTP_${response.status}`,
        `상담 스트림 연결에 실패했습니다 (HTTP ${response.status}).`,
        response.status
      );
    }

    const reader = response.body.getReader();
    const decoder = new TextDecoder('utf-8');
    let buffer = '';
    let finalResult: TurnResultDto | null = null;
    let streamError: ApiErrorDto | null = null;

    const processBlock = (rawBlock: string) => {
      const normalized = rawBlock.replace(/\r\n/g, '\n').trim();
      if (!normalized) return;

      let eventName = 'message';
      const dataLines: string[] = [];

      for (const line of normalized.split('\n')) {
        if (line.startsWith('event:')) {
          eventName = line.slice('event:'.length).trim();
        } else if (line.startsWith('data:')) {
          dataLines.push(line.slice('data:'.length).trimStart());
        }
      }

      const dataStr = dataLines.join('\n');
      if (!dataStr) return;

      if (eventName === 'progress') {
        const payload = JSON.parse(dataStr) as SseProgressEventDto;
        handlers?.onProgress?.(payload);
      } else if (eventName === 'result') {
        finalResult = JSON.parse(dataStr) as TurnResultDto;
      } else if (eventName === 'error') {
        streamError = JSON.parse(dataStr) as ApiErrorDto;
      }
    };

    try {
      while (true) {
        const { done, value } = await reader.read();
        if (done) break;

        buffer += decoder.decode(value, { stream: true });
        let boundaryIndex = buffer.indexOf('\n\n');
        while (boundaryIndex !== -1) {
          const block = buffer.slice(0, boundaryIndex);
          buffer = buffer.slice(boundaryIndex + 2);
          processBlock(block);
          boundaryIndex = buffer.indexOf('\n\n');
        }
      }

      buffer += decoder.decode();
      if (buffer.trim()) {
        processBlock(buffer);
      }
    } finally {
      reader.releaseLock();
    }

    if (streamError !== null) {
      const err = streamError as ApiErrorDto;
      throw new ConsultationApiError(err.code, err.message);
    }

    if (!finalResult) {
      throw new ConsultationApiError(
        'EMPTY_STREAM_RESULT',
        '서버로부터 최종 응답을 수신하지 못했습니다. 다시 시도해 주세요.'
      );
    }

    return finalResult;
  }
}
