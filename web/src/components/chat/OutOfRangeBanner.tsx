import { AlertTriangle } from 'lucide-react';

interface OutOfRangeBannerProps {
  supportedRangeText?: string | null;
  unregisteredDateText?: string | null;
}

export function OutOfRangeBanner({
  supportedRangeText,
  unregisteredDateText,
}: OutOfRangeBannerProps) {
  return (
    <div className="mb-3.5 flex items-start gap-2.5 rounded-[var(--if-radius-md)] border border-[var(--if-honey-border)] bg-[var(--if-honey-bg)]/80 px-3.5 py-3 text-xs text-[var(--if-honey-text)]">
      <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" />
      <div className="space-y-0.5">
        <p className="font-semibold">공시 판매기간 범위 밖 가입시기 — 상담 대기 중</p>
        <p className="text-[11.5px] opacity-90">
          {unregisteredDateText ? `입력된 시기: "${unregisteredDateText}" · ` : ''}
          {supportedRangeText
            ? `현재 지원 판매기간: ${supportedRangeText}`
            : '보험증권의 정확한 가입 연월을 다시 알려주시면 즉시 이어서 확인해 드립니다.'}
        </p>
      </div>
    </div>
  );
}
