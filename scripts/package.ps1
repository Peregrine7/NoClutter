# Builds the release zip from the tagged commit, so the version info inside the DLL names the source it came from.
# Commit, tag with v<Version>, then run this. The zip goes to bin/.
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot)

$version = ([xml](Get-Content HudDeclutter.csproj -Raw)).SelectSingleNode('//Version').InnerText
$commit = git rev-parse HEAD
if (git status --porcelain) { throw 'There are uncommitted changes. Commit them first.' }
if (@(git tag --points-at HEAD) -notcontains "v$version") { throw "This commit is not tagged v$version." }

dotnet build HudDeclutter.csproj -c Release --no-incremental
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
$dll = (Resolve-Path 'bin/Release/net472/HudDeclutter.dll').Path
$stamp = [Diagnostics.FileVersionInfo]::GetVersionInfo($dll).ProductVersion
if ($stamp -ne "$version+$commit") { throw "The DLL is stamped $stamp, expected $version+$commit." }

Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$zip = Join-Path (Get-Location) "bin/HudDeclutter-v$version.zip"
if (Test-Path $zip) { throw "$zip already exists. Move it away first." }
$archive = [IO.Compression.ZipFile]::Open($zip, 'Create')
try {
    # Entry names are given in full: Windows PowerShell's Compress-Archive writes backslashes.
    foreach ($file in @(@($dll, 'HudDeclutter.dll'), @((Resolve-Path 'LICENSE').Path, 'LICENSE.txt'))) {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file[0], "BepInEx/plugins/HudDeclutter/$($file[1])")
    }
}
finally { $archive.Dispose() }
"Stamp:   $stamp"
"Zip:     $zip"
"SHA-256: $((Get-FileHash $zip -Algorithm SHA256).Hash.ToLower())"
