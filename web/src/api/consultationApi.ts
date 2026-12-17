import type {
  ContractSummaryDto,
  CreateSessionResponseDto,
  HealthResponseDto,
  SessionDetailDto,
  SessionListItemDto,
  SseProgressEventDto,
  TurnResultDto,
} from '../types/consultation';

export interface StreamTurnHandlers {
  onProgress?: (event: SseProgressEventDto) => void;
  signal?: AbortSignal;
}

export interface IConsultationApi {
  getHealth(signal?: AbortSignal): Promise<HealthResponseDto>;
  getContracts(signal?: AbortSignal): Promise<ContractSummaryDto[]>;
  createSession(signal?: AbortSignal): Promise<CreateSessionResponseDto>;
  listSessions(limit?: number, signal?: AbortSignal): Promise<SessionListItemDto[]>;
  getSession(sessionId: string, signal?: AbortSignal): Promise<SessionDetailDto>;
  deleteSession(sessionId: string, signal?: AbortSignal): Promise<void>;
  sendTurnStream(
    sessionId: string,
    message: string,
    handlers?: StreamTurnHandlers
  ): Promise<TurnResultDto>;
}

export class ConsultationApiError extends Error {
  readonly code: string;
  readonly status?: number;

  constructor(code: string, message: string, status?: number) {
    super(message);
    this.name = 'ConsultationApiError';
    this.code = code;
    this.status = status;
  }
}
