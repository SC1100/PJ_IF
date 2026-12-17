import { useState, type FormEvent, type KeyboardEvent } from 'react';
import { ArrowUp, Square } from 'lucide-react';

interface ChatComposerProps {
  disabled?: boolean;
  isStreaming?: boolean;
  placeholder?: string;
  helperText?: string;
  onSend: (message: string) => void;
  onCancel?: () => void;
}

export function ChatComposer({
  disabled = false,
  isStreaming = false,
  placeholder = '편하게 일상 말로 답해 주세요...',
  helperText = '기억나지 않는 내용은 편하게 건너뛰셔도 괜찮아요',
  onSend,
  onCancel,
}: ChatComposerProps) {
  const [value, setValue] = useState('');

  const handleSubmit = (e?: FormEvent) => {
    e?.preventDefault();
    const trimmed = value.trim();
    if (!trimmed || disabled || isStreaming) return;
    onSend(trimmed);
    setValue('');
  };

  const handleKeyDown = (e: KeyboardEvent<HTMLTextAreaElement>) => {
    if (e.key === 'Enter' && !e.shiftKey && !e.nativeEvent.isComposing) {
      e.preventDefault();
      handleSubmit();
    }
  };

  return (
    <form
      onSubmit={handleSubmit}
      className="mx-auto w-full max-w-[var(--if-chat-max-width)] px-4 sm:px-6 pt-2 pb-4"
    >
      <div className="flex items-center gap-2 rounded-full border border-[var(--if-border)] bg-[var(--if-surface)] py-2 pl-5 pr-2 shadow-[var(--if-shadow-composer)] focus-within:border-[var(--if-border-active)] transition-colors">
        <textarea
          rows={1}
          value={value}
          onChange={(e) => setValue(e.target.value)}
          onKeyDown={handleKeyDown}
          disabled={disabled || isStreaming}
          placeholder={placeholder}
          className="max-h-32 min-h-[26px] flex-1 resize-none bg-transparent py-1 text-[14px] leading-relaxed text-[var(--if-text)] placeholder:text-[var(--if-text-muted)] focus:outline-none disabled:opacity-60"
        />

        {isStreaming && onCancel ? (
          <button
            type="button"
            onClick={onCancel}
            aria-label="응답 중지"
            className="inline-flex h-10 w-10 shrink-0 items-center justify-center rounded-full border border-[var(--if-border-strong)] bg-[var(--if-surface-soft)] text-[var(--if-text)] hover:bg-[var(--if-surface-muted)] transition-colors"
          >
            <Square className="h-3.5 w-3.5 fill-current" />
          </button>
        ) : (
          <button
            type="submit"
            disabled={disabled || isStreaming || !value.trim()}
            aria-label="메시지 전송"
            className="inline-flex h-10 w-10 shrink-0 items-center justify-center rounded-full bg-[var(--if-accent)] text-[var(--if-accent-foreground)] hover:bg-[var(--if-accent-hover)] disabled:opacity-35 transition-colors"
          >
            <ArrowUp className="h-4 w-4" strokeWidth={2.2} />
          </button>
        )}
      </div>

      {helperText && (
        <p className="mt-2.5 text-center text-[11.5px] text-[var(--if-text-muted)]">
          {helperText}
        </p>
      )}
    </form>
  );
}
