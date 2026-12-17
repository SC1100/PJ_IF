using InterFacer.Api.Contracts;
using InterFacer.Api.Options;
using InterFacer.Core.Abstractions;
using InterFacer.Core.Engine;
using InterFacer.Core.Options;
using InterFacer.Infrastructure.Llm;

namespace InterFacer.Api.Services;

public sealed class ApiBusinessException : Exception
{
    public int StatusCode { get; }
    public string ErrorCode { get; }

    public ApiBusinessException(int statusCode, string errorCode, string message)
        : base(message)
    {
        StatusCode = statusCode;
        ErrorCode = errorCode;
    }
}

/// <summary>
/// Per-Turn TurnOrchestrator 수명주기를 관리하며
/// 세션 생성·조회·삭제 및 직렬화된 턴 실행을 담당하는 애플리케이션 서비스.
/// </summary>
public sealed class WebConsultationService
{
    private readonly ILlmClient _llmClient;
    private readonly IPolicyRepository _policyRepository;
    private readonly ISessionRepository _sessionRepository;
    private readonly IContractCatalogMatcher _catalogMatcher;
    private readonly PromptBlockComposer _promptComposer;
    private readonly ResponseGuardrail _guardrail;
    private readonly InterFacerSettings _settings;
    private readonly WebApiOptions _webApiOptions;
    private readonly IDiagnosticSink _diagnosticSink;
    private readonly SessionExecutionLock _sessionLock;
    private readonly TurnDtoMapper _mapper;

    public WebConsultationService(
        ILlmClient llmClient,
        IPolicyRepository policyRepository,
        ISessionRepository sessionRepository,
        IContractCatalogMatcher catalogMatcher,
        PromptBlockComposer promptComposer,
        ResponseGuardrail guardrail,
        InterFacerSettings settings,
        WebApiOptions webApiOptions,
        IDiagnosticSink diagnosticSink,
        SessionExecutionLock sessionLock,
        TurnDtoMapper mapper)
    {
        _llmClient = llmClient;
        _policyRepository = policyRepository;
        _sessionRepository = sessionRepository;
        _catalogMatcher = catalogMatcher;
        _promptComposer = promptComposer;
        _guardrail = guardrail;
        _settings = settings;
        _webApiOptions = webApiOptions;
        _diagnosticSink = diagnosticSink;
        _sessionLock = sessionLock;
        _mapper = mapper;
    }

    public HealthResponseDto GetHealth()
    {
        var validation = _settings.ValidateLlmConnectionConfig();
        var contracts = _policyRepository.GetAllContracts();
        var totalVersions = contracts.Sum(c => c.Manifest.Versions.Count);

        return new HealthResponseDto(
            Status: "ok",
            LlmConfigured: validation.IsValid,
            LlmConfigIssues: validation.Issues,
            ProviderType: _settings.Llm.Default.ProviderType,
            ModelName: _settings.Llm.Default.ModelName,
            ContractCount: contracts.Count,
            TotalVersionCount: totalVersions,
            StorageProvider: _settings.Storage.Provider,
            ServerTimeUtc: DateTimeOffset.UtcNow);
    }

    public IReadOnlyList<ContractSummaryDto> GetContracts()
    {
        return _policyRepository.GetAllContracts()
            .Select(_mapper.MapContractSummary)
            .ToList();
    }

    public async Task<CreateSessionResponseDto> CreateSessionAsync(CancellationToken ct = default)
    {
        var orchestrator = CreatePerTurnOrchestrator();
        await _sessionRepository.SaveAsync(orchestrator.CurrentSheet, ct);

        return new CreateSessionResponseDto(
            orchestrator.SessionId,
            orchestrator.StateLabel,
            orchestrator.GetOpeningMessage(),
            orchestrator.CurrentSheet.CreatedAt,
            _mapper.MapSheetSnapshot(orchestrator.CurrentSheet));
    }

    public async Task<IReadOnlyList<SessionListItemDto>> ListSessionsAsync(int? limit, CancellationToken ct = default)
    {
        var effectiveLimit = Math.Clamp(
            limit ?? _webApiOptions.DefaultSessionListLimit,
            1,
            Math.Max(1, _webApiOptions.MaxSessionListLimit));

        var summaries = await _sessionRepository.ListRecentAsync(effectiveLimit, ct);
        return summaries.Select(s =>
        {
            var displayName = !string.IsNullOrWhiteSpace(s.ContractGroupId)
                ? _policyRepository.GetContract(s.ContractGroupId)?.Manifest.DisplayName
                : null;

            return new SessionListItemDto(
                s.SessionId,
                s.State.ToString(),
                s.UserGoal,
                s.ContractGroupId,
                displayName,
                s.UpdatedAt,
                s.MessageCount);
        }).ToList();
    }

    public async Task<SessionDetailDto?> GetSessionAsync(string sessionId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return null;
        }

        var sheet = await _sessionRepository.LoadAsync(sessionId.Trim(), ct);
        if (sheet is null)
        {
            return null;
        }

        var orchestrator = CreatePerTurnOrchestrator();
        return _mapper.MapSessionDetail(sheet, orchestrator.GetOpeningMessage());
    }

    public async Task<bool> DeleteSessionAsync(string sessionId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return false;
        }

        using var _ = await _sessionLock.AcquireAsync(sessionId, ct);
        return await _sessionRepository.DeleteAsync(sessionId.Trim(), ct);
    }

    public async Task<TurnResultDto> ProcessTurnAsync(
        string sessionId,
        string? message,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            throw new ApiBusinessException(StatusCodes.Status400BadRequest, "INVALID_SESSION_ID", "세션 ID가 비어 있습니다.");
        }

        var trimmedMessage = message?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmedMessage))
        {
            throw new ApiBusinessException(StatusCodes.Status400BadRequest, "EMPTY_MESSAGE", "상담 메시지를 입력해 주세요.");
        }

        if (_webApiOptions.MaxMessageLength > 0 && trimmedMessage.Length > _webApiOptions.MaxMessageLength)
        {
            throw new ApiBusinessException(
                StatusCodes.Status400BadRequest,
                "MESSAGE_TOO_LONG",
                $"메시지는 최대 {_webApiOptions.MaxMessageLength}자까지 입력할 수 있습니다.");
        }

        // 실 HTTP LLM 클라이언트 사용 시 설정 누락을 즉시 명확히 안내
        if (_llmClient is ConfigurableLlmClient)
        {
            var validation = _settings.ValidateLlmConnectionConfig();
            if (!validation.IsValid)
            {
                throw new ApiBusinessException(
                    StatusCodes.Status503ServiceUnavailable,
                    "LLM_NOT_CONFIGURED",
                    $"LLM 연결 설정이 완료되지 않았습니다: {string.Join(" / ", validation.Issues)}");
            }
        }

        var timeoutSeconds = Math.Max(10, _webApiOptions.TurnTimeoutSeconds);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        using var _ = await _sessionLock.AcquireAsync(sessionId, timeoutCts.Token);

        var orchestrator = CreatePerTurnOrchestrator();
        var resumed = await orchestrator.ResumeSessionAsync(sessionId.Trim(), timeoutCts.Token);
        if (!resumed)
        {
            throw new ApiBusinessException(
                StatusCodes.Status404NotFound,
                "SESSION_NOT_FOUND",
                $"세션을 찾을 수 없습니다: '{sessionId}'");
        }

        var turnResponse = await orchestrator.ProcessTurnAsync(trimmedMessage, progress, timeoutCts.Token);
        return _mapper.MapTurnResult(orchestrator.CurrentSheet, turnResponse);
    }

    private TurnOrchestrator CreatePerTurnOrchestrator()
    {
        return new TurnOrchestrator(
            _llmClient,
            _policyRepository,
            _sessionRepository,
            _catalogMatcher,
            _promptComposer,
            _guardrail,
            _settings,
            _diagnosticSink);
    }
}
