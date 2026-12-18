[CmdletBinding()]
param([switch]$SourceOnly)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$names = @(Get-Content -LiteralPath (Join-Path $PSScriptRoot 'source-manifest.txt') |
    Where-Object { $_.Trim() -and !$_.StartsWith('#') })
$expected = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$forbidden = '(?i)(^|/)(\.git|\.hcom|\.beads|\.dolt|\.codex|\.claude|\.env[^/]*|Data|obj|bin|docs/project|research|logs?|tmp|private|backups?)(/|$)|\.(pdb|pfx|ppk|pem|key|sqlite3?|db|dmp|bak|log|tmp|gdc|gst|gsh|arz|dbr|arc|zip|7z)$'
$personal = '(?i)[\w.%+-]+@[\w.-]+\.[a-z]{2,}|[a-z]:[\\/]+users[\\/]+[\w-]|/(users|home)/[\w.-]+/|\b7656119[0-9]{10}\b|S-1-5-21-\d{6,}-\d+-\d+'
function Test-PublicEntry([string]$name) {
    if ($name -match $forbidden -or $name -match '(^/|\\|:|(^|/)\.\.?(/|$))' -or $name -match $personal) {
        throw 'Unexpected private or unsafe path. Review locally.'
    }
}
function Test-ReleaseText([string]$name, [byte[]]$bytes) {
    foreach ($encoding in @([Text.Encoding]::UTF8, [Text.Encoding]::Unicode)) {
        if ($encoding.GetString($bytes) -match $personal) { throw "Review identifying data in $name" }
    }
}
foreach ($name in $names) {
    Test-PublicEntry $name
    if (!$expected.Add($name)) { throw "Duplicate source path $name" }
    $path = Join-Path $root $name
    $item = Get-Item -LiteralPath $path -Force
    if ($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Invalid file $name" }
    Test-ReleaseText $name ([IO.File]::ReadAllBytes($path))
}
if (Test-Path -LiteralPath (Join-Path $root '.git')) {
    $tracked = @(git -C $root ls-files)
    if ($LASTEXITCODE -ne 0 -or !$expected.SetEquals([string[]]$tracked)) { throw 'Tracked files differ from the release manifest.' }
}
Write-Host "Reviewed $($expected.Count) source files."
if ($SourceOnly) { return }
$build = Join-Path $root 'build'
$zips = @(Get-ChildItem -LiteralPath $build -File -Filter 'MyGDAssistant-v*.zip')
if ($zips.Count -ne 2) { throw 'Use a clean build with one Windows archive and one source archive.' }
$source = @($zips | Where-Object Name -Like '*-source.zip')
$package = @($zips | Where-Object Name -Like '*-win-x64.zip')
if ($source.Count -ne 1 -or $package.Count -ne 1 -or $source[0].Name.Replace('-source.zip','-win-x64.zip') -cne $package[0].Name) {
    throw 'Mismatched package versions.'
}
$allowed = [string[]]@(
    'MyGDAssistant.exe','MyGDAssistant.dll','MyGDAssistant.deps.json','MyGDAssistant.runtimeconfig.json',
    'GrimDawnCompanion.Core.dll','GrimDawnBridge.dll','Assets/Fonts/OFL.txt','LICENSE','COPYRIGHT.md',
    'THIRD-PARTY-NOTICES.md','MINHOOK-LICENSE.txt','IMGUI-LICENSE.txt','README.md','SECURITY.md',
    'docs/developer-guide.md','docs/user-guide.md','media/compass.png','media/radar.png','media/nearby.png'
)
foreach ($zip in $zips) {
    $isSource = $zip.Name.EndsWith('-source.zip')
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $archive = [IO.Compression.ZipFile]::OpenRead($zip.FullName)
    try {
        foreach ($entry in $archive.Entries) {
            $name = $entry.FullName.Replace('\','/')
            Test-PublicEntry $name
            if ($name.EndsWith('/')) { continue }
            if (!$seen.Add($name)) { throw "Duplicate ZIP path $name" }
            $inputStream = $entry.Open()
            $buf = [IO.MemoryStream]::new()
            try {
                $inputStream.CopyTo($buf)
                $bytes = $buf.ToArray()
                Test-ReleaseText $name $bytes
                if ($isSource) {
                    if (!$expected.Contains($name)) { throw 'Unexpected source file in archive.' }
                    $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
                    if ($hash -ne (Get-FileHash -LiteralPath (Join-Path $root $name)).Hash) { throw "Source mismatch for $name" }
                }
            } finally { $inputStream.Dispose(); $buf.Dispose() }
        }
    } finally { $archive.Dispose() }
    if (($isSource -and !$seen.SetEquals($expected)) -or (!$isSource -and !$seen.SetEquals($allowed))) {
        throw "The archive differs from the expected file list. Review $($zip.Name)."
    }
    Write-Host "Verified $($seen.Count) files in $($zip.Name)."
}
