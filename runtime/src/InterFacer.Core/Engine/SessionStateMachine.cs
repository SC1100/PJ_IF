using InterFacer.Core.Models;

namespace InterFacer.Core.Engine;

/// <summary>
/// 세션 라이프사이클 상태 머신 (Session FSM).
/// Opening -> ContextGathering -> (FactCollection) -> ActiveExploration -> FinalBriefing -> (추가 입력 시 ActiveExploration 복귀)
/// </summary>
public sealed class SessionStateMachine
{
    public SessionPhase OnUserMessageReceived(ConsultationSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        switch (sheet.State)
        {
            case SessionPhase.Opening:
                sheet.State = string.IsNullOrWhiteSpace(sheet.ContractContext.ContractGroupId)
                    ? SessionPhase.ContextGathering
                    : SessionPhase.ActiveExploration;
                break;

            case SessionPhase.FinalBriefing:
                // 이어하기 / 추가 사실 입력 시 ActiveExploration으로 복귀해 증분 재계산
                sheet.State = SessionPhase.ActiveExploration;
                sheet.ShortCircuitExcluded = false;
                sheet.ShortCircuitBlockedByProviso = false;
                sheet.ExcludesEntireGoal = false;
                break;
        }

        return sheet.State;
    }

    public SessionPhase OnContractMatched(ConsultationSheet sheet, bool enterFactCollection = false)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        sheet.State = enterFactCollection
            ? SessionPhase.FactCollection
            : SessionPhase.ActiveExploration;
        return sheet.State;
    }

    public SessionPhase OnFactCollectionCompleted(ConsultationSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        sheet.State = SessionPhase.ActiveExploration;
        return sheet.State;
    }

    public SessionPhase OnFinalBriefingCompleted(ConsultationSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        sheet.State = SessionPhase.FinalBriefing;
        return sheet.State;
    }
}
