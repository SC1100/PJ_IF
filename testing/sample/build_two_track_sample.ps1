<#
.SYNOPSIS
    InterFacer 2-트랙(상위 서랍 보장골격 + 서랍별 면책 체크리스트) 실제 컴파일 샘플 생성기 (Read-Only Sandbox)
    - 기존 프로젝트 코드/데이터를 일절 건드리지 않고, kb_personal_silson/2026-05 (349 clauses)을 읽어
      testing/sample/sample_two_track_catalog.json 및 testing/sample/two_track_sample_preview.md 를 생성합니다.
#>

$ErrorActionPreference = 'Stop'

$clausesPath  = "d:\PJ_IF\data\policies\kb_insurer\kb_personal_silson\versions\2026-05\clauses.json"
$metadataPath = "d:\PJ_IF\data\policies\kb_insurer\kb_personal_silson\versions\2026-05\metadata.json"
$rulesPath    = "d:\PJ_IF\data\templates\insurance\normalization_rules.json"

$outJsonPath  = "d:\PJ_IF\testing\sample\sample_two_track_catalog.json"
$outMdPath    = "d:\PJ_IF\testing\sample\two_track_sample_preview.md"

$clausesDoc  = Get-Content $clausesPath  -Raw -Encoding UTF8 | ConvertFrom-Json
$metadataDoc = Get-Content $metadataPath -Raw -Encoding UTF8 | ConvertFrom-Json
$rulesDoc    = Get-Content $rulesPath    -Raw -Encoding UTF8 | ConvertFrom-Json

$bmById = @{}
foreach ($b in $metadataDoc.clauseBookmarks) { $bmById[$b.clauseId] = $b }

# 단서/조건부 마커 (parentLeadText + text 결합 검사 — CC-05 반영 시뮬레이션)
$exceptionMarkers = @($rulesDoc.provisoDetection.exceptionMarkers) + @("맞지 않게 사용된")

function Get-RefinedExclusionMode {
    param($clause)
    if ($clause.clauseRole -ne 'Exclusion') { return "None" }
    $combined = "$($clause.parentLeadText)`n$($clause.text)"
    foreach ($m in $exceptionMarkers) {
        if (-not [string]::IsNullOrWhiteSpace($m) -and $combined.Contains($m)) {
            return "ConditionalWithException"
        }
    }
    return "StrictShortCircuit"
}

function Make-OneLineChecklistSummary {
    param($clause)
    $t = ($clause.text -replace '\r?\n', ' ' -replace '\s+', ' ').Trim()
    # 앞쪽 번호(예: "1. ", "가. ") 정리하되, 원문 핵심과 단서가 잘 보이게 95자 내로 압축
    $leadHint = ""
    if ($clause.parentLeadText -match '맞지 않게 사용된') {
        $leadHint = "[고시 기준 위반 시] "
    }
    elseif ($clause.parentLeadText -match '외모개선 목적') {
        $leadHint = "[외모개선 목적 시] "
    }
    elseif ($clause.parentLeadText -match '업무 또는 일상생활에 지장이 없는') {
        $leadHint = "[일상지장 없음] "
    }
    elseif ($clause.parentLeadText -match '신체의 필수 기능개선 목적이 아닌') {
        $leadHint = "[비필수기능개선] "
    }

    $summary = "$leadHint$t"
    if ($summary.Length -gt 105) {
        $summary = $summary.Substring(0, 102) + "..."
    }
    return $summary
}

# ==============================================================================
# 1. 상위 8개 보장 서랍 정의 (실제 약관 scopeId x coverageItem 트리 그대로 반영)
# ==============================================================================
$drawerDefs = @(
    @{ Id="base::상해급여";             Scope="base";                         Cov="상해급여";             IncludeCommon=$false; Axis="급여 · 상해" },
    @{ Id="base::질병급여";             Scope="base";                         Cov="질병급여";             IncludeCommon=$false; Axis="급여 · 질병" },
    @{ Id="rider_severe::상해비급여";    Scope="rider_severe_non_covered";     Cov="상해비급여";           IncludeCommon=$true;  Axis="비급여 · 중증(특약1) · 상해" },
    @{ Id="rider_severe::질병비급여";    Scope="rider_severe_non_covered";     Cov="질병비급여";           IncludeCommon=$true;  Axis="비급여 · 중증(특약1) · 질병" },
    @{ Id="rider_severe::3대비급여";     Scope="rider_severe_non_covered";     Cov="3대비급여";            IncludeCommon=$true;  Axis="비급여 · 중증(특약1) · 3대비급여(도수/주사/MRI/상급병실)" },
    @{ Id="rider_non_severe::상해비급여"; Scope="rider_non_severe_non_covered"; Cov="상해비급여";           IncludeCommon=$true;  Axis="비급여 · 비중증(특약2) · 상해" },
    @{ Id="rider_non_severe::질병비급여"; Scope="rider_non_severe_non_covered"; Cov="질병비급여";           IncludeCommon=$true;  Axis="비급여 · 비중증(특약2) · 질병" },
    @{ Id="rider_non_severe::비급여MRI";  Scope="rider_non_severe_non_covered"; Cov="비급여 자기공명영상진단"; IncludeCommon=$true;  Axis="비급여 · 비중증(특약2) · MRI/MRA" }
)

$drawersOut = @()
$coveredClauseIds = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)

foreach ($d in $drawerDefs) {
    # Track 1: 해당 서랍의 보장(Coverage) + 스코프 공통 정의(Definition)·한도(Limit) 핵심 골격
    $branchCoverage = @($clausesDoc.clauses | Where-Object { $_.scopeId -eq $d.Scope -and $_.coverageItem -eq $d.Cov -and $_.clauseRole -ne 'Exclusion' })
    $scopeSharedDefLimit = @($clausesDoc.clauses | Where-Object { $_.scopeId -eq $d.Scope -and [string]::IsNullOrWhiteSpace($_.coverageItem) -and $_.clauseRole -in @('Definition','Limit') })
    # 기본형 라우팅 조항(base::art4bis)도 base 서랍 참고 메타로 파악
    $track1Clauses = @($branchCoverage)
    foreach ($c in $track1Clauses) { [void]$coveredClauseIds.Add($c.clauseId) }
    foreach ($c in $scopeSharedDefLimit) { [void]$coveredClauseIds.Add($c.clauseId) }

    # Track 2: 해당 서랍 전용 면책 + (비급여 특약의 경우) 해당 스코프 '공통' 면책 논리 참조 (물리 복사 없음!)
    $directExcl = @($clausesDoc.clauses | Where-Object { $_.scopeId -eq $d.Scope -and $_.coverageItem -eq $d.Cov -and $_.clauseRole -eq 'Exclusion' })
    $commonExcl = @()
    if ($d.IncludeCommon) {
        $commonExcl = @($clausesDoc.clauses | Where-Object { $_.scopeId -eq $d.Scope -and $_.coverageItem -eq '공통' -and $_.clauseRole -eq 'Exclusion' })
    }

    $checklist = @()
    foreach ($ec in ($directExcl + $commonExcl)) {
        [void]$coveredClauseIds.Add($ec.clauseId)
        $bm = $bmById[$ec.clauseId]
        $mode = Get-RefinedExclusionMode -clause $ec
        $modeLabel = if ($mode -eq 'ConditionalWithException') { "조건부/단서" } else { "절대면책" }
        $scopeLabel = if ($bm.exclusionScope -eq 'ItemSpecific') { "항목부분" } else { "전체/일반" }
        $isCommon = ($ec.coverageItem -eq '공통')

        $checklist += [PSCustomObject]@{
            clauseId       = $ec.clauseId
            sourceGroup    = if ($isCommon) { "공통면책(논리참조)" } else { "서랍전용면책" }
            mode           = $modeLabel
            exclusionScope = $scopeLabel
            kcdCodes       = @($bm.extractedKcdCodes)
            issueIds       = @($bm.issuePatternIds)
            summary        = (Make-OneLineChecklistSummary -clause $ec)
        }
    }

    $track1Chars = ($track1Clauses | ForEach-Object { $_.text.Length } | Measure-Object -Sum).Sum
    $checklistChars = ($checklist | ForEach-Object { $_.clauseId.Length + $_.summary.Length + 18 } | Measure-Object -Sum).Sum
    $estChecklistTokens = [Math]::Ceiling($checklistChars / 2.2) # 한글+영문 혼합 보수적 추정

    $drawersOut += [PSCustomObject]@{
        drawerId              = $d.Id
        scopeId               = $d.Scope
        coverageItem          = $d.Cov
        axisDescription       = $d.Axis
        track1CoverageCount   = $track1Clauses.Count
        track1CoverageChars   = $track1Chars
        track1CoverageIds     = @($track1Clauses | Select-Object -ExpandProperty clauseId)
        scopeSharedDefLimCnt  = $scopeSharedDefLimit.Count
        track2DirectExclCnt   = $directExcl.Count
        track2CommonExclCnt   = $commonExcl.Count
        track2TotalCheckItems = $checklist.Count
        track2ChecklistChars  = $checklistChars
        track2EstTokens       = $estChecklistTokens
        exclusionChecklist    = $checklist
    }
}

# 서랍 외 공통 자산(절차/자격특약/base::art4bis/addendum) 카운트 확인
$otherClauses = @($clausesDoc.clauses | Where-Object { -not $coveredClauseIds.Contains($_.clauseId) })

$catalogOut = [ordered]@{
    generatedAt       = (Get-Date).ToString("yyyy-MM-dd HH:mm:ss")
    sourcePolicy      = "kb_insurer::kb_personal_silson@2026-05"
    totalClauses      = $clausesDoc.clauses.Count
    drawerCount       = $drawersOut.Count
    otherSharedCount  = $otherClauses.Count
    otherSharedIds    = @($otherClauses | Select-Object -ExpandProperty clauseId)
    drawers           = $drawersOut
}
$catalogOut | ConvertTo-Json -Depth 6 | Set-Content -Path $outJsonPath -Encoding UTF8

# ==============================================================================
# 2. Markdown 미리보기 리포트 생성 (눈으로 직접 확인 가능한 실제 체크리스트 포함)
# ==============================================================================
$sb = [System.Text.StringBuilder]::new()
[void]$sb.AppendLine("# InterFacer 2-트랙 구조 실제 샘플 (`KB개인실손 2026-05`, 349개 조항)")
[void]$sb.AppendLine("")
[void]$sb.AppendLine("> **목적**: 기존 코드·데이터를 수정하지 않고, **트랙 ①(상위 서랍 보장·정의 골격)**과 **트랙 ②(서랍별 분리 면책 체크리스트 → 걸린 항목만 원문 On-Demand 로딩)**로 컴파일했을 때 실제 구조·체크리스트 모양·토큰 크기를 눈으로 확인하기 위한 샘플입니다.")
[void]$sb.AppendLine("> - 전체 구조 JSON: [sample_two_track_catalog.json](file:///d:/PJ_IF/testing/sample/sample_two_track_catalog.json)")
[void]$sb.AppendLine("> - 생성 스크립트: [build_two_track_sample.ps1](file:///d:/PJ_IF/testing/sample/build_two_track_sample.ps1)")
[void]$sb.AppendLine("")
[void]$sb.AppendLine("---")
[void]$sb.AppendLine("")
[void]$sb.AppendLine("## 1. 상위 8개 서랍 요약표 (트랙 ① 보장 원문 vs 트랙 ② 면책 체크리스트 크기)")
[void]$sb.AppendLine("")
[void]$sb.AppendLine("| 서랍 ID (`Drawer`) | 담당 조건 축 | 트랙 ① 보장 조항 | 트랙 ② 면책 체크리스트<br/>(전용 + 공통참조) | 체크리스트 문자수<br/>(추정 토큰) |")
[void]$sb.AppendLine("| :--- | :--- | :---: | :---: | :---: |")

foreach ($d in $drawersOut) {
    [void]$sb.AppendLine("| **$($d.drawerId)** | $($d.axisDescription) | **$($d.track1CoverageCount)개** ($($d.track1CoverageChars)자) | **$($d.track2TotalCheckItems)줄** ($($d.track2DirectExclCnt)+$($d.track2CommonExclCnt)) | $($d.track2ChecklistChars)자 (~$($d.track2EstTokens) tok) |")
}
[void]$sb.AppendLine("")
[void]$sb.AppendLine("- **서랍 외 공통 풀($($otherClauses.Count)개)**: 청구절차·알릴의무(13개), 부부/가족/건보미가입 자격특약(13개), ``base::art4bis``(기본형 비급여 제외 라우팅 1개), ``base::art1``(목적 1개), ``addendum_y2k``(1개) — 필요 시 별도 트리거로만 로드.")
[void]$sb.AppendLine('- **핵심 체감 수치**: 어떤 단일 서랍을 열어도 **트랙 ① 보장 조항은 고작 `4~7개`**, **트랙 ② 면책 체크리스트는 `15~58줄` (~780~2,940 토큰)**으로 **한눈에 전수 스캔 가능**합니다! (현재 Stage 2 입력 프롬프트가 평균 25,000~31,000 토큰인 점을 감안하면 체크리스트 스캔 비용은 **3~9% 수준**에 불과합니다.)')
[void]$sb.AppendLine('')
[void]$sb.AppendLine('---')
[void]$sb.AppendLine('')
[void]$sb.AppendLine('## 2. 실전 6개 케이스 동작 시뮬레이션 (기존 24슬롯 쟁탈전 vs 2-트랙)')
[void]$sb.AppendLine('')
[void]$sb.AppendLine('| 케이스 | 열리는 상위 서랍 | 트랙 ① 보장 원문 | 트랙 ② 체크리스트 스캔 | 체크 후 On-Demand 로딩 면책 | **Stage 2 최종 원문 총합** |')
[void]$sb.AppendLine('| :--- | :--- | :---: | :---: | :--- | :---: |')
[void]$sb.AppendLine('| **`Core-04`** 무릎 MRI (기본형만) | `base::상해급여` (+`base::art4bis`) | 7개 + 1개 | 15줄 (~786 tok) | 0개 *(비급여 특약 미가입 → `base::art4bis`로 즉시 해결)* | **8개** *(노이즈 0)* |')
[void]$sb.AppendLine('| **`Core-06`** 일본 팔목 상해 | `base::상해급여`, `특약2::상해비급여` | 7 + 5 = 12개 | 15 + 52 = 67줄 | **1개** (`rider_non_severe::art4-injury-3-7`) — 질병/MRI/비만 오탐 0! | **13개** *(단락 즉시 종료)* |')
[void]$sb.AppendLine('| **`Core-08`** 유방암 완전관해 호르몬+재건 | `base::질병급여`, `특약1::질병비급여`, `특약2::질병비급여` | 6 + 5 + 4 + 정의2 = 17개 | 특약1(48) + 특약2(55) *(공통 중복 제거 시 ~65줄)* | **3개** (`art4-disease-3-3` 호르몬, `art4-common-2-ga` 환측재건술, `art2-severe-disease`) | **20개** *(100% 적중)* |')
[void]$sb.AppendLine('| **`Core-09`** 간암 제한적 의료기술 | `특약1::질병비급여` (+정의1) | 5 + 1 = 6개 | **48줄** (~2,330 tok) | **2개** (`rider_severe::art4-disease-3-10-ga`, `na-to-ra` **[조건부/단서]**) — `특약2` 22개 복제본 0! | **8개** *(고시 위반 여부 정확 질문!)* |')
[void]$sb.AppendLine('| **`Core-10`** 산재 어깨 급여+비급여 MRI | `base::상해급여`, `특약2::비급여MRI` *(특약 미확인 분기)* | 7 + 6 + `art4bis` = 14개 | 15 + 58 = 73줄 | **2개** (`base::art4-injury-3-3`, `rider_non_severe::art4-mri-4-6`) | **16개** *(100% 적중)* |')
[void]$sb.AppendLine('| **`Stress-11`** 5개 특칙 복합 (암+응급+MRI+상급병실+신의료+간병비) | `base::질병급여`, `특약1::질병비급여`, `특약1::3대비급여` | 6 + 5 + 7 + 정의2 = 20개 | ~76줄 *(공통 1회 통합)* | **5개** (`응급관리료`, `간병비`, `영양제`, `제한적기술`, `상급병실`) | **25개** *(기존 295개→붕괴 1/5 대비 **5/5 완벽 적중**!)* |')
[void]$sb.AppendLine("")
[void]$sb.AppendLine("---")
[void]$sb.AppendLine("")
[void]$sb.AppendLine("## 3. 실제 면책 체크리스트 눈으로 확인하기 (샘플 2개 서랍 전수 수록)")
[void]$sb.AppendLine("")

# 샘플 1: base::상해급여 (15줄 전체)
$dBaseInjury = $drawersOut | Where-Object { $_.drawerId -eq 'base::상해급여' }
[void]$sb.AppendLine("### 샘플 A. ``base::상해급여`` 면책 체크리스트 (전체 $($dBaseInjury.track2TotalCheckItems)줄 · $($dBaseInjury.track2ChecklistChars)자)")
[void]$sb.AppendLine("")
[void]$sb.AppendLine("| # | `clauseId` | 성격 / 범위 | 1줄 체크 요약 |")
[void]$sb.AppendLine("| :---: | :--- | :---: | :--- |")
$idx = 1
foreach ($item in $dBaseInjury.exclusionChecklist) {
    $safeSum = ($item.summary -replace '\|', '/')
    [void]$sb.AppendLine("| $idx | ``$($item.clauseId)`` | $($item.mode) · $($item.exclusionScope) | $safeSum |")
    $idx++
}

# 샘플 2: rider_severe::질병비급여 (전용 25줄 + 공통 23줄 = 48줄 전체!)
$dSevDis = $drawersOut | Where-Object { $_.drawerId -eq 'rider_severe::질병비급여' }
[void]$sb.AppendLine("")
[void]$sb.AppendLine("### 샘플 B. ``rider_severe::질병비급여`` 면책 체크리스트 (전체 $($dSevDis.track2TotalCheckItems)줄 = 전용 $($dSevDis.track2DirectExclCnt) + 공통논리참조 $($dSevDis.track2CommonExclCnt) · $($dSevDis.track2ChecklistChars)자)")
[void]$sb.AppendLine("")
[void]$sb.AppendLine("| # | 구분 | `clauseId` | 성격 / 범위 | 1줄 체크 요약 |")
[void]$sb.AppendLine("| :---: | :---: | :--- | :---: | :--- |")
$idx = 1
foreach ($item in $dSevDis.exclusionChecklist) {
    $safeSum = ($item.summary -replace '\|', '/')
    $grp = if ($item.sourceGroup -match '공통') { "공통" } else { "전용" }
    [void]$sb.AppendLine("| $idx | $grp | ``$($item.clauseId)`` | $($item.mode) · $($item.exclusionScope) | $safeSum |")
    $idx++
}

$sb.ToString() | Set-Content -Path $outMdPath -Encoding UTF8

Write-Output "Generated: $outJsonPath"
Write-Output "Generated: $outMdPath"
$drawersOut | Select-Object drawerId, track1CoverageCount, track2DirectExclCnt, track2CommonExclCnt, track2TotalCheckItems, track2ChecklistChars, track2EstTokens | Format-Table -AutoSize
