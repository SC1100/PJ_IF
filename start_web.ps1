param(
    [string]$ApiUrl = "http://localhost:5080",
    [string]$WebUrl = "http://localhost:5173",
    [int]$HealthTimeoutSeconds = 30
)

$ErrorActionPreference = "Stop"

$RootDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$ApiProject = Join-Path $RootDir "runtime\src\InterFacer.Api\InterFacer.Api.csproj"
$WebDir = Join-Path $RootDir "web"
$HealthEndpoint = "$($ApiUrl.TrimEnd('/'))/api/health"

if (-not (Test-Path $ApiProject)) {
    Write-Error "InterFacer.Api 프로젝트를 찾을 수 없습니다: $ApiProject"
    exit 1
}

if (-not (Test-Path (Join-Path $WebDir "package.json"))) {
    Write-Error "web 프론트엔드 폴더를 찾을 수 없습니다: $WebDir"
    exit 1
}

Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "  InterFacer Web Local Launcher" -ForegroundColor Cyan
Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "  Backend API : $ApiUrl"
Write-Host "  Frontend UI : $WebUrl"
Write-Host ""

# 1. 백엔드 API 새 창 실행 (이미 실행 중이면 건너뜀)
$apiAlreadyRunning = $false
try {
    $null = Invoke-RestMethod -Uri $HealthEndpoint -TimeoutSec 2 -ErrorAction Stop
    $apiAlreadyRunning = $true
    Write-Host "[1/2] 백엔드 API가 이미 실행 중입니다 ($ApiUrl)." -ForegroundColor Green
}
catch {
    Write-Host "[1/2] 백엔드 API 서버를 새 창에서 시작합니다..." -ForegroundColor Yellow
    $apiCommand = "Set-Location '$RootDir'; `$Host.UI.RawUI.WindowTitle = 'InterFacer API ($ApiUrl)'; dotnet run --project '$ApiProject' --urls '$ApiUrl'"
    Start-Process -FilePath "powershell.exe" -ArgumentList @("-NoExit", "-ExecutionPolicy", "Bypass", "-Command", $apiCommand) | Out-Null

    $deadline = (Get-Date).AddSeconds($HealthTimeoutSeconds)
    $ready = $false
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 600
        try {
            $health = Invoke-RestMethod -Uri $HealthEndpoint -TimeoutSec 2 -ErrorAction Stop
            $ready = $true
            $llmLabel = if ($health.llmConfigured) { "LLM 설정됨 ($($health.modelName))" } else { "LLM 미설정 (appsettings.Local.json 확인 필요)" }
            Write-Host "      백엔드 준비 완료 — 계약 $($health.contractCount)건 / 버전 $($health.totalVersionCount)건 / $llmLabel" -ForegroundColor Green
            break
        }
        catch {
            Write-Host -NoNewline "."
        }
    }

    if (-not $ready) {
        Write-Host ""
        Write-Warning "백엔드 응답 대기가 ${HealthTimeoutSeconds}초를 초과했습니다. 열린 API 창의 로그를 확인해 주세요."
    }
}

# 2. 프론트엔드(Vite) 새 창 실행
Write-Host "[2/2] 프론트엔드 개발 서버를 새 창에서 시작합니다..." -ForegroundColor Yellow
$webCommand = "`$env:Path = [System.Environment]::GetEnvironmentVariable('Path','Machine') + ';' + [System.Environment]::GetEnvironmentVariable('Path','User'); Set-Location '$WebDir'; `$Host.UI.RawUI.WindowTitle = 'InterFacer Web ($WebUrl)'; npm run dev"
Start-Process -FilePath "powershell.exe" -ArgumentList @("-NoExit", "-ExecutionPolicy", "Bypass", "-Command", $webCommand) | Out-Null

Write-Host ""
Write-Host "실행 요청을 완료했습니다. 브라우저에서 아래 주소로 접속해 주세요:" -ForegroundColor Green
Write-Host "  -> $WebUrl" -ForegroundColor White
Write-Host "============================================================" -ForegroundColor Cyan
