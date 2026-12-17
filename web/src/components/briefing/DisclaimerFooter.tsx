interface DisclaimerFooterProps {
  disclaimer?: string | null;
}

export function DisclaimerFooter({ disclaimer }: DisclaimerFooterProps) {
  const text =
    disclaimer?.trim() ||
    '본 안내는 약관 원문에 기반한 인지 보조 정보이며, 최종 지급 여부는 보험사 심사 기준에 따릅니다.';

  return (
    <footer className="px-2 pt-1 text-center text-[11px] leading-relaxed text-[var(--if-text-muted)]">
      {text}
    </footer>
  );
}
