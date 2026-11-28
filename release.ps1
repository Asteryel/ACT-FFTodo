# FF Todo 릴리스 스크립트
#   1) FFTodo.csproj 의 <Version> 을 올린다
#   2) .\release.ps1 -Notes "변경 내용"   (또는 -NotesFile 파일)
# 빌드 → SHA-256 해시 파일 생성 → git 태그/푸시 → GitHub Release 업로드
param(
    [string]$Notes = "",
    [string]$NotesFile = ""
)
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

[xml]$proj = Get-Content "FFTodo.csproj"
$ver = ($proj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if (-not $ver) { throw "FFTodo.csproj 에서 <Version> 을 찾을 수 없습니다." }
$tag = "v$ver"

if (git tag --list $tag) { throw "태그 $tag 가 이미 있습니다. csproj 의 Version 을 올려 주세요." }
if (git status --porcelain) { throw "커밋하지 않은 변경이 있습니다. 먼저 커밋하세요." }

dotnet build -c Release | Out-Host
if ($LASTEXITCODE -ne 0) { throw "빌드 실패" }

$dll = "bin\Release\FFTodo.dll"
$hash = (Get-FileHash $dll -Algorithm SHA256).Hash.ToLower()
$shaFile = "bin\Release\FFTodo.dll.sha256"
[IO.File]::WriteAllText((Join-Path $PSScriptRoot $shaFile), "$hash  FFTodo.dll`n")
Write-Host "SHA-256: $hash"

git tag $tag
git push origin HEAD
git push origin $tag

$args = @($tag, $dll, $shaFile, "--title", "FF Todo $tag")
if ($NotesFile) { $args += @("--notes-file", $NotesFile) } else { $args += @("--notes", $(if ($Notes) { $Notes } else { "FF Todo $tag" })) }
gh release create @args
Write-Host "릴리스 $tag 완료"
