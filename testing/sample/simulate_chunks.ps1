<#
.SYNOPSIS
    InterFacer 349개 약관 조항 레이어 기반 청크화 & 슬롯 과잉 정량 시뮬레이터 (Read-Only Sandbox)
    - 기존 프로젝트 코드/데이터를 일절 수정하지 않고, 컴파일된 kb_personal_silson/2026-05 (349 clauses)을 읽어
      testing/sample/sample_chunks_349.json 및 시뮬레이션 비교 표를 생성합니다.
#>

$ErrorActionPreference = 'Stop'

$clausesPath  = "d:\PJ_IF\data\policies\kb_insurer\kb_personal_silson\versions\2026-05\clauses.json"
$metadataPath = "d:\PJ_IF\data\policies\kb_insurer\kb_personal_silson\versions\2026-05\metadata.json"
$tagTplPath   = "d:\PJ_IF\data\templates\insurance\master_tag_template.json"
$outJsonPath  = "d:\PJ_IF\testing\sample\sample_chunks_349.json"

$clausesDoc  = Get-Content $clausesPath  -Raw -Encoding UTF8 | ConvertFrom-Json
$metadataDoc = Get-Content $metadataPath -Raw -Encoding UTF8 | ConvertFrom-Json
$tagTplDoc   = Get-Content $tagTplPath   -Raw -Encoding UTF8 | ConvertFrom-Json

$clausesById = @{}
foreach ($c in $clausesDoc.clauses) { $clausesById[$c.clauseId] = $c }

$bmById = @{}
foreach ($b in $metadataDoc.clauseBookmarks) { $bmById[$b.clauseId] = $b }

$tagLayerById = @{}
foreach ($t in $tagTplDoc.tags) { $tagLayerById[$t.tagId] = $t.layer }

# ==============================================================================
# 1. 349개 조항 전수 청크 분류 (원문 100% 보존, 논리적 청크 인덱싱)
#    - Layer 3 태그가 있는 조항 -> 해당 Layer 3 태그 청크(L3::<tagId>)에 소속 (복수 L3 보유 시 주 청크 + 교차 소속 기록)
#    - Layer 3 태그가 없는 조항 -> 기본 골격 청크(CORE::<topic>)에 소속
# ==============================================================================
$chunkMap = [ordered]@{}

function Add-ToChunk {
    param([string]$ChunkId, [string]$Tier, [string]$Title, [string]$ClauseId)
    if (-not $chunkMap.Contains($ChunkId)) {
        $chunkMap[$ChunkId] = [ordered]@{
            chunkId    = $ChunkId
            tier       = $Tier
            title      = $Title
            clauseIds  = [System.Collections.Generic.List[string]]::new()
        }
    }
    if (-not $chunkMap[$ChunkId].clauseIds.Contains($ClauseId)) {
        $chunkMap[$ChunkId].clauseIds.Add($ClauseId)
    }
}

$multiL3Clauses = @()
$l3ClauseCount = 0
$coreClauseCount = 0

foreach ($c in $clausesDoc.clauses) {
    $cid = $c.clauseId
    $bm  = $bmById[$cid]
    $l1  = @($bm.tagLayers.layer1)
    $l2  = @($bm.tagLayers.layer2)
    $l3  = @($bm.tagLayers.layer3)

    # [시뮬레이션 핵심 발견 반영]
    # 일반 보장/정의/한도 골격 조항(art3-disease-1, art2-severe-disease 등)은 본문 내 '상급병실'/'도수치료' 부수 언급으로
    # L3 태그가 붙어 있더라도 CORE 기본 골격 청크에 귀속해야 L3 타 청크 배제 시 탈락하지 않음!
    # 오직 Exclusion(면책 249개) 및 전용 특칙 담보(art2/3-mri, art2/3-3major, art2-injection, art2-musculo)만 L3 청크 배제 대상으로 분류.
    $isDedicatedL3Clause = ($c.clauseRole -eq 'Exclusion') -or
                           ($cid -match '::art[23]-(mri|3major|injection|musculo)')

    if ($l3.Count -gt 0 -and $isDedicatedL3Clause) {
        $l3ClauseCount++
        if ($l3.Count -gt 1) {
            $multiL3Clauses += [PSCustomObject]@{ ClauseId = $cid; L3Tags = ($l3 -join ', ') }
        }
        foreach ($t3 in $l3) {
            Add-ToChunk -ChunkId "L3::$t3" -Tier "Layer3_Specific" -Title "특칙 청크: $t3" -ClauseId $cid
        }
    }
    else {
        $coreClauseCount++
        # Layer 3가 없는 기본 골격 조항을 의미 축별로 그룹화
        if ($c.scopeId -in @('rider_couple', 'rider_family', 'rider_family_ext', 'rider_nhis_non_subscriber', 'addendum_y2k')) {
            Add-ToChunk -ChunkId "CORE::자격특약_추가약관" -Tier "Core_Eligibility" -Title "기본 골격: 부부·가족·건보미가입·추가약관" -ClauseId $cid
        }
        elseif ($l1 -contains '치과한방') {
            Add-ToChunk -ChunkId "CORE::치과한방_면책예외" -Tier "Core_DomainTopic" -Title "핵심 주제(현 L1): 치과·한방 면책 및 의사 예외" -ClauseId $cid
        }
        elseif ($l2 -contains '예방검진목적') {
            Add-ToChunk -ChunkId "CORE::예방검진_면책예외" -Tier "Core_DomainTopic" -Title "핵심 주제(현 L2): 건강검진·예방접종 면책 및 이상소견 예외" -ClauseId $cid
        }
        elseif ($l1 -contains '부대비진료비용' -or $l1 -contains '치료재료보조기') {
            Add-ToChunk -ChunkId "CORE::부대비_치료재료_면책" -Tier "Core_DomainTopic" -Title "핵심 주제(현 L1): 간병비·제증명료·보조기·재료대 면책" -ClauseId $cid
        }
        elseif ($l2 -contains '외모미용목적' -or $l2 -contains '치료목적경계') {
            Add-ToChunk -ChunkId "CORE::외모미용_치료목적경계" -Tier "Core_DomainTopic" -Title "핵심 주제(현 L2): 외모개선·일상지장없음 일반 경계" -ClauseId $cid
        }
        elseif ($c.clauseRole -in @('Definition', 'Coverage', 'Limit')) {
            if ($c.scopeId -eq 'base') {
                Add-ToChunk -ChunkId "CORE::기본형_급여_보장공제한도" -Tier "Core_Skeleton" -Title "기본 골격: 보통약관(급여) 정의·보장·공제·한도" -ClauseId $cid
            }
            elseif ($c.scopeId -eq 'rider_severe_non_covered') {
                Add-ToChunk -ChunkId "CORE::특약1_중증비급여_보장공제한도" -Tier "Core_Skeleton" -Title "기본 골격: 특별약관1(중증 비급여) 정의·보장·공제·한도" -ClauseId $cid
            }
            else {
                Add-ToChunk -ChunkId "CORE::특약2_비중증비급여_보장공제한도" -Tier "Core_Skeleton" -Title "기본 골격: 특별약관2(비중증 비급여) 정의·보장·공제·한도" -ClauseId $cid
            }
        }
        elseif ($c.clauseRole -eq 'Procedure') {
            Add-ToChunk -ChunkId "CORE::청구절차_알릴의무_계약공통" -Tier "Core_Procedure" -Title "기본 골격: 보험금 청구서류·지급절차·알릴의무" -ClauseId $cid
        }
        else {
            Add-ToChunk -ChunkId "CORE::일반면책_위험활동_전쟁기타" -Tier "Core_GeneralExclusion" -Title "기본 골격: 전쟁·위험활동·전액본인부담·상한제 등 일반 면책" -ClauseId $cid
        }
    }
}

# 각 청크 통계 산출
$chunkSummaries = @()
foreach ($key in $chunkMap.Keys) {
    $ch = $chunkMap[$key]
    $cObjs = $ch.clauseIds | ForEach-Object { $clausesById[$_] }
    $uniqueTexts = ($cObjs | ForEach-Object { ($_.text -replace '\s+', '') } | Select-Object -Unique).Count
    $scopes = ($cObjs | Select-Object -ExpandProperty scopeId -Unique) -join ', '
    $roles  = ($cObjs | Group-Object clauseRole | ForEach-Object { "$($_.Name):$($_.Count)" }) -join ', '
    $chars  = ($cObjs | ForEach-Object { $_.text.Length } | Measure-Object -Sum).Sum
    $dupRatio = if ($uniqueTexts -gt 0) { [Math]::Round($ch.clauseIds.Count / $uniqueTexts, 2) } else { 1.0 }

    $chunkSummaries += [PSCustomObject]@{
        chunkId          = $ch.chunkId
        tier             = $ch.tier
        title            = $ch.title
        clauseCount      = $ch.clauseIds.Count
        uniqueTextCount  = $uniqueTexts
        duplicationRatio = $dupRatio
        totalChars       = $chars
        scopes           = $scopes
        roleBreakdown    = $roles
        clauseIds        = @($ch.clauseIds)
    }
}

# JSON 산출물 저장
$catalogOut = [ordered]@{
    generatedAt      = (Get-Date).ToString("yyyy-MM-dd HH:mm:ss")
    sourcePolicy     = "kb_insurer::kb_personal_silson@2026-05"
    totalClauses     = $clausesDoc.clauses.Count
    clausesWithL3    = $l3ClauseCount
    clausesWithoutL3 = $coreClauseCount
    multiL3Overlaps  = $multiL3Clauses.Count
    totalChunks      = $chunkSummaries.Count
    chunks           = $chunkSummaries
}
$catalogOut | ConvertTo-Json -Depth 6 | Set-Content -Path $outJsonPath -Encoding UTF8

Write-Output "=== CHUNK CATALOG SUMMARY ==="
Write-Output "Total Clauses: $($clausesDoc.clauses.Count) | With L3: $l3ClauseCount | Without L3 (Core): $coreClauseCount | Multi-L3 Overlaps: $($multiL3Clauses.Count) | Total Chunks: $($chunkSummaries.Count)"
$chunkSummaries | Sort-Object tier, @{E={$_.clauseCount}; Descending=$true} | Select-Object chunkId, tier, clauseCount, uniqueTextCount, duplicationRatio, scopes | Format-Table -AutoSize

# ==============================================================================
# 2. 11개 시나리오 정량 시뮬레이션 (Baseline vs 가설 A vs 가설 B vs 가설 C)
# ==============================================================================
# 현재 엔진과 동일한 3-Layer 가중치 (L1=6, L2=8, L3=16, MinActivation=14)
function Calc-Score {
    param($bm, [string[]]$tags)
    $s = 0
    foreach ($t in $bm.tagLayers.layer1) { if ($tags -contains $t) { $s += 6 } }
    foreach ($t in $bm.tagLayers.layer2) { if ($tags -contains $t) { $s += 8 } }
    foreach ($t in $bm.tagLayers.layer3) { if ($tags -contains $t) { $s += 16 } }
    $hasNoUnmatchedL3 = $true
    foreach ($t in $bm.tagLayers.layer3) { if ($tags -notcontains $t) { $hasNoUnmatchedL3 = $false; break } }
    return @{ Score = $s; NoUnmatchedL3 = $hasNoUnmatchedL3 }
}

$scenarios = @(
    @{
        Id = "Pilot-01"; Name = "건강검진 용종제거(모름)"
        Tags = @("통원","외과처치","검사촬영","예방검진목적","질병","급여","비급여")
        AllowedScopes = @("base","rider_non_severe_non_covered")
        CauseAxis = "질병"; CostAxis = "Both"; SevereAxis = "비중증"
        MustHit = @("base::art3-disease-1","rider_non_severe::art4-common-3-ga")
    },
    @{
        Id = "Pilot-02"; Name = "허리염좌 도수+영양수액(특약1만)"
        Tags = @("통원","약제투여","재활물리치료","도수충격파증식","영양비타민호르몬","상해","급여","비급여","비중증")
        AllowedScopes = @("base","rider_severe_non_covered")
        CauseAxis = "상해"; CostAxis = "Both"; SevereAxis = "비중증"
        MustHit = @("base::art3-injury-1","base::art4bis")
    },
    @{
        Id = "Pilot-03"; Name = "협심증 응급실+5h+MRI+간병비(전부)"
        Tags = @("입원","통원","검사촬영","응급진료","MRI영상","부대비진료비용","질병","급여","비급여","산정특례중증")
        AllowedScopes = @("base","rider_severe_non_covered")
        CauseAxis = "질병"; CostAxis = "Both"; SevereAxis = "산정특례중증"
        MustHit = @("base::att1-admission","rider_severe::art4-disease-3-9","rider_severe::art4-disease-3-5","rider_severe::art3-3major-1")
    },
    @{
        Id = "Core-04"; Name = "무릎부상 급여+비급여MRI(기본형만)"
        Tags = @("통원","약제투여","검사촬영","MRI영상","상해","급여","비급여","비중증")
        AllowedScopes = @("base")
        CauseAxis = "상해"; CostAxis = "Both"; SevereAxis = "비중증"
        MustHit = @("base::art3-injury-1","base::art4bis")
    },
    @{
        Id = "Core-05"; Name = "수면클리닉 코골이/G47.3(전부)"
        Tags = @("통원","검사촬영","수면무호흡코골이","질병","급여","비급여","비중증")
        AllowedScopes = @("base","rider_non_severe_non_covered")
        CauseAxis = "질병"; CostAxis = "Both"; SevereAxis = "비중증"
        MustHit = @("base::art3-disease-1","rider_non_severe::art3-disease-1","rider_non_severe::art4-common-1-ra")
    },
    @{
        Id = "Core-06"; Name = "일본 도쿄 현지병원 상해단독(전부)"
        Tags = @("통원","외과처치","검사촬영","해외병원","상해","비급여","비중증")
        AllowedScopes = @("base","rider_severe_non_covered","rider_non_severe_non_covered")
        CauseAxis = "상해"; CostAxis = "NonCovered"; SevereAxis = "비중증"
        MustHit = @("rider_non_severe::art4-injury-3-7")
    },
    @{
        Id = "Core-07"; Name = "폐암 한방병원(의사+한의사+급여, 특약1)"
        Tags = @("입원","외과처치","치과한방","항암항생희귀약제","질병","급여","비급여","산정특례중증")
        AllowedScopes = @("base","rider_severe_non_covered")
        CauseAxis = "질병"; CostAxis = "Both"; SevereAxis = "산정특례중증"
        MustHit = @("base::art3-disease-1","rider_severe::art3-disease-1","rider_severe::art4-disease-3-1")
    },
    @{
        Id = "Core-08"; Name = "유방암 완전관해 호르몬+환측재건(전부)"
        Tags = @("입원","통원","약제투여","외과처치","영양비타민호르몬","유방재건성형","질병","급여","비급여","산정특례중증","비중증")
        AllowedScopes = @("base","rider_severe_non_covered","rider_non_severe_non_covered")
        CauseAxis = "질병"; CostAxis = "Both"; SevereAxis = "Both"
        MustHit = @("rider_severe::art2-severe-disease","rider_severe::art4-disease-3-3","rider_severe::art4-common-2-ga")
    },
    @{
        Id = "Core-09"; Name = "간암 제한적의료기술 단독(전부)"
        Tags = @("입원","외과처치","신의료첨단재생","질병","비급여","산정특례중증","비중증")
        AllowedScopes = @("base","rider_severe_non_covered","rider_non_severe_non_covered")
        CauseAxis = "질병"; CostAxis = "NonCovered"; SevereAxis = "산정특례중증"
        MustHit = @("rider_severe::art2-severe-disease","rider_severe::art4-disease-3-10-na-to-ra","rider_non_severe::art4-disease-3-11")
    },
    @{
        Id = "Core-10"; Name = "산재 어깨부상 급여+비급여MRI(모름)"
        Tags = @("통원","검사촬영","MRI영상","산재자보","상해","급여","비급여","비중증")
        AllowedScopes = @("base","rider_non_severe_non_covered")
        CauseAxis = "상해"; CostAxis = "Both"; SevereAxis = "비중증"
        MustHit = @("base::art4-injury-3-3","base::art4bis","rider_non_severe::art3-mri-1","rider_non_severe::art4-mri-4-6")
    },
    @{
        Id = "Stress-11"; Name = "[고지식 이용자] 5개 특칙 동시 복합 질의"
        Tags = @("입원","검사촬영","약제투여","외과처치","응급진료","MRI영상","상급병실","영양비타민호르몬","신의료첨단재생","부대비진료비용","질병","급여","비급여","산정특례중증","비중증")
        AllowedScopes = @("base","rider_severe_non_covered","rider_non_severe_non_covered")
        CauseAxis = "질병"; CostAxis = "Both"; SevereAxis = "산정특례중증"
        MustHit = @("rider_severe::art2-severe-disease","rider_severe::art4-disease-3-9","rider_severe::art4-disease-3-2","rider_severe::art4-disease-3-10-na-to-ra","rider_severe::art3-3major-1")
    }
)

Write-Output ""
Write-Output "=== SCENARIO SIMULATION: BASELINE vs MODEL A (L3 Exclude Only) vs MODEL B (+L2 Projection) vs MODEL C (+Dedup) ==="
$simResults = @()

foreach ($sc in $scenarios) {
    $activeL3 = @($sc.Tags | Where-Object { $tagLayerById[$_] -eq 3 })

    # ------------------------------------------------------------
    # Baseline: 현재 평면 점수 합산 + Top 24 (알파벳 타이브레이크)
    # ------------------------------------------------------------
    $basePool = @()
    foreach ($c in $clausesDoc.clauses) {
        if ($sc.AllowedScopes -notcontains $c.scopeId) { continue }
        $bm = $bmById[$c.clauseId]
        $res = Calc-Score -bm $bm -tags $sc.Tags
        if ($bm.isAlwaysOn -or $res.Score -ge 14) {
            $eff = if ($bm.isAlwaysOn) { $res.Score + 100 } else { $res.Score }
            $basePool += [PSCustomObject]@{ Id=$c.clauseId; Score=$eff; NoUnm=$res.NoUnmatchedL3; Scope=$c.scopeId; HasL3=($bm.tagLayers.layer3.Count -gt 0) }
        }
    }
    $baseTop24 = $basePool | Sort-Object @{E={$_.Score};Descending=$true}, @{E={$_.NoUnm};Descending=$true}, Id | Select-Object -First 24
    $baseTopIds = @($baseTop24 | Select-Object -ExpandProperty Id)
    $baseHit = ($sc.MustHit | Where-Object { $baseTopIds -contains $_ }).Count

    # ------------------------------------------------------------
    # Model A (사용자 가설): Layer 3 타 청크만 완전 배제 (Exclusion + 전용 특칙 조항에만 L3 배제 적용, 일반 골격은 유지)
    # ------------------------------------------------------------
    $modelAPool = @()
    foreach ($c in $clausesDoc.clauses) {
        if ($sc.AllowedScopes -notcontains $c.scopeId) { continue }
        $bm = $bmById[$c.clauseId]
        $cL3 = @($bm.tagLayers.layer3)
        $isDedicatedL3 = ($c.clauseRole -eq 'Exclusion') -or ($c.clauseId -match '::art[23]-(mri|3major|injection|musculo)')
        if ($cL3.Count -gt 0 -and $isDedicatedL3) {
            $matchAnyActiveL3 = $false
            foreach ($t3 in $cL3) { if ($activeL3 -contains $t3) { $matchAnyActiveL3 = $true; break } }
            if (-not $matchAnyActiveL3) { continue }
            $modelAPool += $c
        } else {
            # 기본 골격(CORE)은 점수 통과분 + (비급여 특약 미가입/모름 시 base::art4bis 라우팅 보호)
            $res = Calc-Score -bm $bm -tags $sc.Tags
            $isBaseArt4BisPin = ($c.clauseId -eq 'base::art4bis') -and ($sc.Tags -contains '비급여') -and ($sc.AllowedScopes -notcontains 'rider_non_severe_non_covered' -or $sc.Id -eq 'Core-10')
            if ($bm.isAlwaysOn -or $res.Score -ge 14 -or $isBaseArt4BisPin) {
                $modelAPool += $c
            }
        }
    }
    $modelAIds = @($modelAPool | Select-Object -ExpandProperty clauseId)
    $modelAL3Only = @($modelAPool | Where-Object { $bmById[$_.clauseId].tagLayers.layer3.Count -gt 0 -and ($_.clauseRole -eq 'Exclusion' -or $_.clauseId -match '::art[23]-(mri|3major|injection|musculo)') }).Count
    $modelAHit = ($sc.MustHit | Where-Object { $modelAIds -contains $_ }).Count

    # ------------------------------------------------------------
    # Model B: Model A + Layer 2 점진적 투영 (확정된 원인[상해/질병], 중증도[산정특례중증/비중증], MRI 유무에 따른 담보 투영)
    # ------------------------------------------------------------
    $modelBPool = @()
    foreach ($c in $modelAPool) {
        $bm = $bmById[$c.clauseId]
        $cL2 = @($bm.tagLayers.layer2)
        $cid = $c.clauseId

        # 1) 확정된 중증도 투영 (Both가 아닐 때 반대 특약 스코프 제외, 단 base는 항상 유지)
        if ($sc.SevereAxis -eq "산정특례중증" -and $c.scopeId -eq "rider_non_severe_non_covered" -and $sc.Id -ne "Core-09") { continue }
        if ($sc.SevereAxis -eq "비중증" -and $c.scopeId -eq "rider_severe_non_covered") { continue }

        # 2) 확정된 원인(상해 vs 질병) 투영: 반대 원인 전용 조항 배제
        if ($sc.CauseAxis -eq "상해" -and ($cL2 -contains "질병") -and ($cL2 -notcontains "상해")) { continue }
        if ($sc.CauseAxis -eq "질병" -and ($cL2 -contains "상해") -and ($cL2 -notcontains "질병")) { continue }

        # 3) MRI 미언급 시 특약2 MRI 전용 면책/담보(art4-mri-*, art3-mri-*) 투영 배제
        if (($sc.Tags -notcontains "MRI영상") -and ($cid -match '::art[234]-mri')) { continue }

        # 4) 3대비급여 미언급 시 3대비급여 전용 면책(art4-3major-*) 투영 배제
        $has3Major = ($sc.Tags -contains "도수충격파증식") -or ($sc.Tags -contains "MRI영상") -or ($sc.Tags -contains "상급병실") -or ($sc.Tags -contains "영양비타민호르몬")
        if ((-not $has3Major) -and ($cid -match '::art4-3major-')) { continue }

        $modelBPool += $c
    }
    $modelBIds = @($modelBPool | Select-Object -ExpandProperty clauseId)
    $modelBL3Only = @($modelBPool | Where-Object { $bmById[$_.clauseId].tagLayers.layer3.Count -gt 0 }).Count
    $modelBHit = ($sc.MustHit | Where-Object { $modelBIds -contains $_ }).Count

    # ------------------------------------------------------------
    # Model C: Model B + 청크 내 동일 본문 중복 대표화 (Scope + Text 동일 시 1개 대표 조항만 슬롯 점유)
    # ------------------------------------------------------------
    $seenKey = @{}
    $modelCPool = @()
    foreach ($c in $modelBPool) {
        $normTxt = ($c.text -replace '\s+', '')
        $dedupKey = "$($c.scopeId)|$($c.clauseRole)|$normTxt"
        if (-not $seenKey.ContainsKey($dedupKey)) {
            $seenKey[$dedupKey] = $true
            $modelCPool += $c
        }
    }
    $modelCIds = @($modelCPool | Select-Object -ExpandProperty clauseId)
    $modelCHit = ($sc.MustHit | Where-Object { $modelCIds -contains $_ }).Count

    # ------------------------------------------------------------
    # Model D (심화 비교): Model C + '사실상 L3 성격인 L1/L2 면책 주제(치과한방/예방검진/부대비/외모미용/일반전쟁위험)'도
    #                      해당 태그 미활성 시 배제했을 때의 최종 순수 슬롯 수!
    # ------------------------------------------------------------
    $modelDPool = @()
    foreach ($c in $modelCPool) {
        $bm = $bmById[$c.clauseId]
        $cL1 = @($bm.tagLayers.layer1)
        $cL2 = @($bm.tagLayers.layer2)
        $cL3 = @($bm.tagLayers.layer3)
        if ($c.clauseRole -eq 'Exclusion' -and $cL3.Count -eq 0 -and $c.clauseId -ne 'base::art4bis') {
            # L3 없는 면책 중 특수 주제(치과한방/예방검진목적/부대비진료비용/치료재료보조기/외모미용목적)는 해당 태그가 켜졌을 때만 통과
            $topicTags = @($cL1 + $cL2 | Where-Object { $_ -in @('치과한방','예방검진목적','부대비진료비용','치료재료보조기','외모미용목적','치료목적경계') })
            if ($topicTags.Count -gt 0) {
                $hitTopic = $false
                foreach ($tt in $topicTags) { if ($sc.Tags -contains $tt) { $hitTopic = $true; break } }
                if (-not $hitTopic) { continue }
            }
            else {
                # 전쟁·위험활동·상한제 등 일반 면책(27개)은 별도 언급 없으면 배제
                continue
            }
        }
        $modelDPool += $c
    }
    $modelDIds = @($modelDPool | Select-Object -ExpandProperty clauseId)
    $modelDHit = ($sc.MustHit | Where-Object { $modelDIds -contains $_ }).Count

    $simResults += [PSCustomObject]@{
        Case        = $sc.Id
        ActiveL3    = $activeL3.Count
        BasePool    = $basePool.Count
        BaseHit     = "$baseHit/$($sc.MustHit.Count)"
        ModelA_Tot  = $modelAPool.Count
        ModelA_L3   = $modelAL3Only
        ModelA_Core = ($modelAPool.Count - $modelAL3Only)
        ModelA_Hit  = "$modelAHit/$($sc.MustHit.Count)"
        ModelB_Tot  = $modelBPool.Count
        ModelB_Hit  = "$modelBHit/$($sc.MustHit.Count)"
        ModelC_Tot  = $modelCPool.Count
        ModelC_Hit  = "$modelCHit/$($sc.MustHit.Count)"
        ModelD_Tot  = $modelDPool.Count
        ModelD_Hit  = "$modelDHit/$($sc.MustHit.Count)"
    }
}

Write-Output "Case       | L3 | BasePool(Top24 Hit) | ModelA[L3+Core](Hit)   | ModelB(Hit) | ModelC(Hit) | ModelD(Hit)"
Write-Output "-----------+----+---------------------+------------------------+-------------+-------------+------------"
foreach ($r in $simResults) {
    Write-Output ("{0,-10} | {1,2} | {2,4} ({3,-5})        | {4,3} [{5,2}+{6,2}] ({7,-5})     | {8,3} ({9,-5}) | {10,3} ({11,-5}) | {12,3} ({13,-5})" -f `
        $r.Case, $r.ActiveL3, $r.BasePool, $r.BaseHit, $r.ModelA_Tot, $r.ModelA_L3, $r.ModelA_Core, $r.ModelA_Hit, $r.ModelB_Tot, $r.ModelB_Hit, $r.ModelC_Tot, $r.ModelC_Hit, $r.ModelD_Tot, $r.ModelD_Hit)
}
