# Builds the tunnel component sing-box.exe: official sing-box 1.14.4 + one change in sing-quic (see README.md).
# Needs git and Go 1.26.10 (go.dev/dl, the same toolchain as the official build). Output: .\out\sing-box.exe
$ErrorActionPreference = 'Stop'
$SingBox  = 'c005f35300ce76427dc285481ec5695f5b179cd2'   # sing-box v1.14.4
$SingQuic = '7e0a5869a5f4'                               # sing-quic, the version sing-box 1.14.4 uses
$here = $PSScriptRoot; $work = Join-Path $here 'work'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory $work | Out-Null
git clone -q https://github.com/SagerNet/sing-box.git "$work\sb";   git -C "$work\sb" checkout -q $SingBox
git clone -q https://github.com/SagerNet/sing-quic.git "$work\sq";  git -C "$work\sq" checkout -q $SingQuic
git -C "$work\sq" apply (Join-Path $here 'hysteria2-ordered-datagrams.patch')
Push-Location "$work\sb"
go mod edit -replace github.com/sagernet/sing-quic=../sq
$env:CGO_ENABLED = '0'; $env:GOOS = 'windows'; $env:GOARCH = 'amd64'; $env:GOTOOLCHAIN = 'local'
$tags = (Get-Content release\DEFAULT_BUILD_TAGS_WINDOWS -Raw).Trim()
$ld = (Get-Content release\LDFLAGS -Raw).Trim()
go build -trimpath -ldflags "-X 'github.com/sagernet/sing-box/constant.Version=1.14.4-sc1' $ld -s -w -buildid=" -tags $tags -o (Join-Path $here 'out\sing-box.exe') ./cmd/sing-box
if ($LASTEXITCODE -ne 0) { throw 'go build failed' }
Pop-Location
(Get-FileHash (Join-Path $here 'out\sing-box.exe') -Algorithm SHA256).Hash
