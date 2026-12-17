// InterFacer.Api/Contracts/ApiDtos.cs 와 1:1 매핑되는 TypeScript 계약 타입

export type ResponseKind =
  | 'ContextGathering'
  | 'Question'
  | 'Conflict'
  | 'OutOfCatalogRange'
  | 'FinalBriefing';

export type VersionResolutionState =
  | 'Unresolved'
  | 'Resolved'
  | 'Ambiguous'
  | 'OutOfCatalogRange';

export type RiderSubscriptionState =
  | 'Unasked'
  | 'Subscribed'
  | 'NotSubscribed'
  | 'Unknown';

export type SheetFieldStatus =
  | 'Pending'
  | 'Filled'
  | 'NotApplicable'
  | 'Conflict'
  | 'Unknown';

export interface ApiErrorDto {
  code: string;
  message: string;
}

export interface HealthResponseDto {
  status: string;
  llmConfigured: boolean;
  llmConfigIssues: string[];
  providerType: string;
  modelName: string;
  contractCount: number;
  totalVersionCount: number;
  storageProvider: string;
  serverTimeUtc: string;
}

export interface ContractVersionDto {
  versionId: string;
  generationLabel: string | null;
  effectiveFrom: string;
  effectiveTo: string | null;
  scopeIds: string[];
}

export interface ContractScopeDto {
  scopeId: string;
  scopeType: string;
  displayName: string;
  isMandatory: boolean;
}

export interface ContractSummaryDto {
  contractGroupId: string;
  domainId: string;
  displayName: string;
  aliases: string[];
  supportedRangeText: string;
  versions: ContractVersionDto[];
  scopes: ContractScopeDto[];
}

export interface RiderStatusDto {
  scopeId: string;
  displayName: string;
  state: RiderSubscriptionState | string;
}

export interface ContractContextDto {
  contractGroupId: string | null;
  displayName: string | null;
  activeBaseVersionId: string | null;
  generationLabel: string | null;
  effectiveRange: string | null;
  supportedRangeText: string | null;
  versionResolutionState: VersionResolutionState | string;
  confirmedSubscriptionDate: string | null;
  unregisteredSubscriptionDateText: string | null;
  riders: RiderStatusDto[];
}

export interface CollectedFactsDto {
  causeAndCondition: string | null;
  causeAxis: string | null;
  visitType: string | null;
  treatmentsAndCost: string | null;
  fastTrackExclusionRuleId: string | null;
  isComplete: boolean;
}

export interface SheetFieldDto {
  fieldId: string;
  title: string;
  status: SheetFieldStatus | string;
  recordedContent: string | null;
  conflictingContent: string | null;
  triggersExclusion: boolean;
  triggeredExclusionClauseIds: string[];
  isProvisoField: boolean;
  documentCheckHint: string | null;
}

export interface DetectedIssueDto {
  issueId: string;
  sourceClauseId: string;
  title: string;
  summary: string;
  documentCheckPoints: string[];
}

export interface SheetSnapshotDto {
  sessionId: string;
  state: string;
  userGoal: string;
  situationSummary: string;
  shortCircuitExcluded: boolean;
  shortCircuitBlockedByProviso: boolean;
  excludesEntireGoal: boolean;
  contractContext: ContractContextDto;
  collectedFacts: CollectedFactsDto;
  activatedTags: string[];
  activatedClauseCount: number;
  fields: SheetFieldDto[];
  detectedIssues: DetectedIssueDto[];
}

export interface CitedClauseDto {
  clauseId: string;
  scopeId: string;
  clauseRole: string;
  articleTitle: string;
  breadcrumb: string;
  parentLeadText: string | null;
  text: string;
  sourcePage: number;
  versionId: string;
}

export interface VersionComparisonItemDto {
  currentClauseId: string;
  currentArticleTitle: string;
  otherVersionId: string;
  otherGeneration: string | null;
  otherEffectiveRange: string;
  matchKind: string;
  otherArticleTitle: string;
  otherClauseId: string;
  otherText: string;
  otherSourcePage: number;
}

export interface VersionDiffCaveatDto {
  boundaryDates: string[];
  currentVersionId: string;
  currentGeneration: string | null;
  currentEffectiveRange: string;
  comparisons: VersionComparisonItemDto[];
}

export interface TurnMetricsDto {
  elapsedMs: number;
  promptTokens: number | null;
  completionTokens: number | null;
}

export interface CreateSessionResponseDto {
  sessionId: string;
  stateLabel: string;
  openingMessage: string;
  createdAt: string;
  sheetSnapshot: SheetSnapshotDto;
}

export interface SessionListItemDto {
  sessionId: string;
  state: string;
  userGoal: string;
  contractGroupId: string | null;
  contractDisplayName: string | null;
  updatedAt: string;
  messageCount: number;
}

export interface SessionMessageDto {
  turn: number;
  role: 'user' | 'assistant' | string;
  content: string;
  timestamp: string;
  responseKind: ResponseKind | string | null;
  citedClauses: CitedClauseDto[];
  versionDiffCaveat: VersionDiffCaveatDto | null;
  disclaimer: string | null;
}

export interface SessionDetailDto {
  sessionId: string;
  stateLabel: string;
  createdAt: string;
  updatedAt: string;
  openingMessage: string;
  messages: SessionMessageDto[];
  sheetSnapshot: SheetSnapshotDto;
}

export interface TurnResultDto {
  sessionId: string;
  turnNumber: number;
  stateLabel: string;
  responseKind: ResponseKind | string;
  bodyMarkdown: string;
  citedClauses: CitedClauseDto[];
  versionDiffCaveat: VersionDiffCaveatDto | null;
  disclaimer: string | null;
  sheetSnapshot: SheetSnapshotDto;
  metrics: TurnMetricsDto;
}

export interface SseProgressEventDto {
  stage: string;
  elapsedMs: number;
}

export interface ChatDisplayMessage {
  id: string;
  turn: number;
  role: 'user' | 'assistant';
  content: string;
  timestamp: string;
  responseKind?: ResponseKind | string | null;
  citedClauses?: CitedClauseDto[];
  versionDiffCaveat?: VersionDiffCaveatDto | null;
  disclaimer?: string | null;
  metrics?: TurnMetricsDto | null;
}
