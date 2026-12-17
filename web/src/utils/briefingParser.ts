import type { CitedClauseDto, SheetSnapshotDto } from '../types/consultation';

export type BriefingStatusTone = 'covered' | 'conditional' | 'excluded';

export interface ParsedSummaryItem {
  id: string;
  label: string;
  detail?: string;
  badgeLabel: string;
  tone: BriefingStatusTone;
  clause: CitedClauseDto | null;
  quoteLine?: string;
}

export interface ParsedBranchItem {
  id: string;
  badgeLabel: string;
  tone: BriefingStatusTone;
  description: string;
  clause: CitedClauseDto | null;
  quoteLine?: string;
}

export interface ParsedCheckPointItem {
  id: string;
  documentLabel: string;
  detail?: string;
  clause: CitedClauseDto | null;
  quoteLine?: string;
}

export interface StructuredBriefingView {
  headline: string;
  summaryItems: ParsedSummaryItem[];
  branchItems: ParsedBranchItem[];
  checkPoints: ParsedCheckPointItem[];
  hasExtraMarkdownDetail: boolean;
}

function stripMarkdown(text: string): string {
  return text
    .replace(/\*\*(.*?)\*\*/g, '$1')
    .replace(/`([^`]+)`/g, '$1')
    .replace(/\[([^\]]+)\]\([^)]+\)/g, '$1')
    .replace(/^[-*•]\s+/, '')
    .replace(/^\d+\.\s+/, '')
    .trim();
}

export function extractClauseQuoteLine(clause: CitedClauseDto | null): string {
  if (!clause) return '';
  const cleaned = clause.text.replace(/\s+/g, ' ').trim();
  if (cleaned.length <= 92) return cleaned;
  const firstSentenceEnd = cleaned.search(/[.다요]\s/);
  if (firstSentenceEnd >= 20 && firstSentenceEnd <= 105) {
    return cleaned.slice(0, firstSentenceEnd + 1);
  }
  return `${cleaned.slice(0, 88).trimEnd()}…`;
}

export function formatShortArticleTitle(clause: CitedClauseDto): string {
  const title = clause.articleTitle.trim();
  if (title.length <= 36) return title;
  return `${title.slice(0, 34).trimEnd()}…`;
}

function inferToneFromText(text: string): { tone: BriefingStatusTone; badgeLabel: string } {
  const normalized = text.replace(/\s+/g, '');
  if (
    /(보상제외|제외사유|면책|보상하지않|청구불가|지급제외)/.test(normalized) &&
    !/(다만|예외|조건|확인필요|달라)/.test(normalized)
  ) {
    return { tone: 'excluded', badgeLabel: '보상 제외 명시' };
  }
  if (/(확인필요|조건|달라|미확인|특약가입시|가입시기|경우에따라|분기|소견서|단서)/.test(normalized)) {
    return { tone: 'conditional', badgeLabel: '조건 확인 필요' };
  }
  if (/(보상대상|청구대상|보장대상|보상됩니다|보상명시|대상으로명시)/.test(normalized)) {
    return { tone: 'covered', badgeLabel: '보상 대상 명시' };
  }
  return { tone: 'conditional', badgeLabel: '조건 확인 필요' };
}

function matchBestClause(
  queryText: string,
  clauses: CitedClauseDto[],
  preferredClauseId?: string | null,
  preferredRole?: string
): CitedClauseDto | null {
  if (clauses.length === 0) return null;

  if (preferredClauseId) {
    const exact = clauses.find((c) => c.clauseId === preferredClauseId);
    if (exact) return exact;
  }

  const tokens = queryText
    .replace(/[^\p{L}\p{N}\s]/gu, ' ')
    .split(/\s+/)
    .filter((t) => t.length >= 2);

  let best: CitedClauseDto | null = null;
  let bestScore = -1;

  for (const clause of clauses) {
    const haystack = `${clause.articleTitle} ${clause.breadcrumb} ${clause.text}`;
    let score = 0;

    if (preferredRole && clause.clauseRole.toLowerCase() === preferredRole.toLowerCase()) {
      score += 4;
    }

    for (const token of tokens) {
      if (haystack.includes(token)) {
        score += token.length >= 3 ? 3 : 1;
      }
    }

    if (score > bestScore) {
      bestScore = score;
      best = clause;
    }
  }

  return best ?? clauses[0];
}

interface MarkdownSection {
  heading: string;
  lines: string[];
}

function splitMarkdownSections(markdown: string): MarkdownSection[] {
  const lines = markdown.replace(/\r\n/g, '\n').split('\n');
  const sections: MarkdownSection[] = [];
  let current: MarkdownSection = { heading: '', lines: [] };

  for (const rawLine of lines) {
    const headingMatch = rawLine.match(/^#{1,4}\s+(.+)$/);
    if (headingMatch) {
      if (current.heading || current.lines.length > 0) {
        sections.push(current);
      }
      current = { heading: stripMarkdown(headingMatch[1]), lines: [] };
    } else if (rawLine.trim()) {
      current.lines.push(rawLine.trim());
    }
  }

  if (current.heading || current.lines.length > 0) {
    sections.push(current);
  }

  return sections;
}

function extractBullets(lines: string[]): string[] {
  return lines
    .filter((l) => /^[-*•]\s+/.test(l) || /^\d+\.\s+/.test(l))
    .map(stripMarkdown)
    .filter(Boolean);
}

function extractTableRows(lines: string[]): string[][] {
  const tableLines = lines.filter((l) => l.startsWith('|') && l.endsWith('|'));
  if (tableLines.length < 3) return [];
  return tableLines
    .slice(2)
    .map((line) =>
      line
        .slice(1, -1)
        .split('|')
        .map((cell) => stripMarkdown(cell))
    )
    .filter((cells) => cells.some(Boolean));
}

function splitLabelAndDetail(bullet: string): { label: string; detail?: string } {
  const sepMatch = bullet.match(/^([^:—\-]{2,42})\s*(?:—|:| - )\s*(.+)$/);
  if (sepMatch) {
    return { label: sepMatch[1].trim(), detail: sepMatch[2].trim() };
  }
  // 구분자가 없는 자연어 문장은 잘라내거나 중복 출력하지 않고 그대로 온전히 표시
  return { label: bullet };
}

/**
 * 코어 엔진(InterFacer.Core)을 수정하지 않고,
 * 기존 bodyMarkdown + citedClauses + sheetSnapshot을 design_draft_v2 3축 카드로 구조화하는 어댑터.
 */
export function parseFinalBriefingView(
  bodyMarkdown: string,
  citedClauses: CitedClauseDto[],
  sheetSnapshot: SheetSnapshotDto | null
): StructuredBriefingView {
  const sections = splitMarkdownSections(bodyMarkdown);

  // 1) 섹션 분류 (축 1 / 축 2 / 축 3)
  let axis1Section: MarkdownSection | undefined;
  let axis2Section: MarkdownSection | undefined;
  let axis3Section: MarkdownSection | undefined;

  for (const sec of sections) {
    const h = sec.heading.replace(/\s+/g, '');
    if (!axis2Section && /(분기|달라지는|미확인|추가확인|가입시기|조건별)/.test(h)) {
      axis2Section = sec;
    } else if (!axis3Section && /(서류|점검|쟁점|가이던스|확인해보세요|체크)/.test(h)) {
      axis3Section = sec;
    } else if (!axis1Section) {
      axis1Section = sec;
    }
  }

  if (!axis1Section && sections.length > 0) {
    axis1Section = sections[0];
  }

  const axis1Bullets = axis1Section ? extractBullets(axis1Section.lines) : [];
  // 불릿/표가 아닌 순수 도입 문장만 헤드라인 후보로 사용하여 축 1 첫 행과의 중복 방지
  const axis1IntroLines = axis1Section
    ? axis1Section.lines
        .filter((l) => !l.startsWith('|') && !/^[-*•]\s+/.test(l) && !/^\d+\.\s+/.test(l))
        .map(stripMarkdown)
        .filter(Boolean)
    : [];

  // 헤드라인 결정
  let headline = '약관 원문 기준으로 청구 가능 여부를 정리했어요';
  if (axis1IntroLines.length > 0) {
    headline = axis1IntroLines[0];
  } else if (sheetSnapshot?.userGoal) {
    headline = `${sheetSnapshot.userGoal} 안내`;
  } else if (axis1Section?.heading) {
    headline = axis1Section.heading.replace(/^\d+\.\s*/, '').trim() || headline;
  }

  // 2) 축 1 요약 항목 조립
  const summaryItems: ParsedSummaryItem[] = [];

  if (axis1Bullets.length > 0) {
    axis1Bullets.slice(0, 5).forEach((bullet, idx) => {
      const { label, detail } = splitLabelAndDetail(bullet);
      const { tone, badgeLabel } = inferToneFromText(bullet);
      const preferredRole = tone === 'excluded' ? 'Exclusion' : tone === 'covered' ? 'Coverage' : undefined;
      const clause = matchBestClause(bullet, citedClauses, null, preferredRole);
      summaryItems.push({
        id: `axis1_${idx}`,
        label,
        detail,
        badgeLabel,
        tone,
        clause,
        quoteLine: extractClauseQuoteLine(clause),
      });
    });
  } else if (sheetSnapshot && sheetSnapshot.fields.length > 0) {
    const relevantFields = sheetSnapshot.fields.filter(
      (f) => f.status === 'Filled' || f.status === 'Unknown' || f.triggersExclusion
    );
    relevantFields.slice(0, 4).forEach((field, idx) => {
      const tone: BriefingStatusTone = field.triggersExclusion
        ? 'excluded'
        : field.status === 'Unknown'
          ? 'conditional'
          : 'covered';
      const badgeLabel =
        tone === 'excluded'
          ? '보상 제외 명시'
          : tone === 'conditional'
            ? '조건 확인 필요'
            : '보상 대상 명시';
      const preferredId = field.triggeredExclusionClauseIds[0] ?? null;
      const clause = matchBestClause(
        `${field.title} ${field.recordedContent ?? ''}`,
        citedClauses,
        preferredId,
        tone === 'excluded' ? 'Exclusion' : 'Coverage'
      );
      summaryItems.push({
        id: `field_${idx}_${field.fieldId}`,
        label: field.title,
        detail: field.recordedContent ?? undefined,
        badgeLabel,
        tone,
        clause,
        quoteLine: extractClauseQuoteLine(clause),
      });
    });
  }

  // 3) 축 2 분기 카드 조립 (표 또는 불릿 또는 Unknown 항목)
  const branchItems: ParsedBranchItem[] = [];

  if (axis2Section) {
    const tableRows = extractTableRows(axis2Section.lines);
    if (tableRows.length >= 2) {
      tableRows.slice(0, 4).forEach((row, idx) => {
        const joined = row.join(' · ');
        const { tone } = inferToneFromText(joined);
        const badgeLabel =
          tone === 'covered'
            ? '보상 대상 해당'
            : tone === 'excluded'
              ? '보상 제외 해당'
              : row[0] || '조건 확인';
        const description = row.length >= 2 ? `${row[0]} — ${row.slice(1).join(' / ')}` : joined;
        const clause = matchBestClause(
          joined,
          citedClauses,
          null,
          tone === 'excluded' ? 'Exclusion' : 'Coverage'
        );
        branchItems.push({
          id: `branch_tbl_${idx}`,
          badgeLabel,
          tone,
          description,
          clause,
          quoteLine: extractClauseQuoteLine(clause),
        });
      });
    } else {
      const bullets = extractBullets(axis2Section.lines);
      const sourceLines = bullets.length > 0 ? bullets : axis2Section.lines.map(stripMarkdown);
      sourceLines.slice(0, 4).forEach((line, idx) => {
        const { tone } = inferToneFromText(line);
        const badgeLabel =
          tone === 'covered'
            ? '보상 대상 해당'
            : tone === 'excluded'
              ? '보상 제외 해당'
              : '조건별 분기';
        const clause = matchBestClause(
          line,
          citedClauses,
          null,
          tone === 'excluded' ? 'Exclusion' : 'Coverage'
        );
        branchItems.push({
          id: `branch_line_${idx}`,
          badgeLabel,
          tone,
          description: line,
          clause,
          quoteLine: extractClauseQuoteLine(clause),
        });
      });
    }
  } else if (sheetSnapshot) {
    const unknownFields = sheetSnapshot.fields.filter((f) => f.status === 'Unknown');
    if (unknownFields.length > 0 && !sheetSnapshot.shortCircuitExcluded) {
      const target = unknownFields[0];
      const covClause = matchBestClause(target.title, citedClauses, null, 'Coverage');
      const excClause = matchBestClause(target.title, citedClauses, null, 'Exclusion');
      branchItems.push(
        {
          id: 'branch_unknown_covered',
          badgeLabel: '보상 대상 해당',
          tone: 'covered',
          description: `'${target.title}' 요건과 약관상 보장 조건을 충족하는 경우 보상 대상에 해당합니다.`,
          clause: covClause,
          quoteLine: extractClauseQuoteLine(covClause),
        },
        {
          id: 'branch_unknown_excluded',
          badgeLabel: '보상 제외 해당',
          tone: 'excluded',
          description: `'${target.title}' 확인 결과 면책 사유 또는 특약 미가입에 해당하는 경우 보상에서 제외됩니다.`,
          clause: excClause,
          quoteLine: extractClauseQuoteLine(excClause),
        }
      );
    }
  }

  // 4) 축 3 서류 체크포인트 조립
  const checkPoints: ParsedCheckPointItem[] = [];
  const seenCheckKey = new Set<string>();

  if (sheetSnapshot && sheetSnapshot.detectedIssues.length > 0) {
    for (const issue of sheetSnapshot.detectedIssues) {
      const clause = matchBestClause(
        `${issue.title} ${issue.summary}`,
        citedClauses,
        issue.sourceClauseId
      );
      if (issue.documentCheckPoints.length > 0) {
        issue.documentCheckPoints.forEach((doc, idx) => {
          const key = doc.trim();
          if (seenCheckKey.has(key)) return;
          seenCheckKey.add(key);
          checkPoints.push({
            id: `issue_${issue.issueId}_${idx}`,
            documentLabel: doc,
            detail: idx === 0 ? issue.title : undefined,
            clause,
            quoteLine: extractClauseQuoteLine(clause),
          });
        });
      } else {
        const key = issue.title.trim();
        if (!seenCheckKey.has(key)) {
          seenCheckKey.add(key);
          checkPoints.push({
            id: `issue_${issue.issueId}`,
            documentLabel: issue.title,
            detail: issue.summary,
            clause,
            quoteLine: extractClauseQuoteLine(clause),
          });
        }
      }
    }
  }

  if (axis3Section) {
    const axis3Bullets = extractBullets(axis3Section.lines);
    axis3Bullets.slice(0, 4).forEach((bullet, idx) => {
      const { label, detail } = splitLabelAndDetail(bullet);
      if (seenCheckKey.has(label)) return;
      seenCheckKey.add(label);
      const clause = matchBestClause(bullet, citedClauses);
      checkPoints.push({
        id: `axis3_${idx}`,
        documentLabel: label,
        detail,
        clause,
        quoteLine: extractClauseQuoteLine(clause),
      });
    });
  }

  const hasExtraMarkdownDetail =
    bodyMarkdown.trim().length > 0 &&
    (summaryItems.length === 0 ||
      sections.length > 3 ||
      bodyMarkdown.includes('|') ||
      bodyMarkdown.length > 420);

  return {
    headline,
    summaryItems,
    branchItems,
    checkPoints: checkPoints.slice(0, 5),
    hasExtraMarkdownDetail,
  };
}
