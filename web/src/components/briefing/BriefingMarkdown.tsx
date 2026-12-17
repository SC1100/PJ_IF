import { useMemo } from 'react';
import ReactMarkdown from 'react-markdown';
import remarkGfm from 'remark-gfm';

interface BriefingMarkdownProps {
  content: string;
}

/**
 * CommonMark 규격상 `**통원(외래)**이었나요`, `**‘치료 목적’**으로`처럼
 * 괄호·따옴표 등 문장부호와 한글 조사가 `**`에 맞닿으면 굵게(strong)가 풀리지 않는 현상을 보정한다.
 */
function normalizeKoreanMarkdownBold(markdown: string): string {
  // 코드 스팬(`...`)은 건드리지 않고 일반 텍스트 구간만 보정
  return markdown
    .split(/(`[^`\n]*`)/g)
    .map((segment, idx) => {
      if (idx % 2 === 1) return segment;
      return segment.replace(
        /\*\*([^\n*]+?)\*\*/g,
        (_match, inner: string) => `\u200B**${inner}**\u200B`
      );
    })
    .join('');
}

export function BriefingMarkdown({ content }: BriefingMarkdownProps) {
  const normalized = useMemo(() => normalizeKoreanMarkdownBold(content), [content]);

  return (
    <div className="if-markdown text-sm text-[var(--if-text)]">
      <ReactMarkdown remarkPlugins={[remarkGfm]}>{normalized}</ReactMarkdown>
    </div>
  );
}
