param()
$ErrorActionPreference='Stop'
$codeRoot=$PSScriptRoot
$runtime=Join-Path $codeRoot '.runtime'
$env:DOTNET_CLI_HOME=Join-Path $runtime 'dotnet-home'
$env:NUGET_PACKAGES=Join-Path $runtime 'nuget/packages'
$env:NUGET_HTTP_CACHE_PATH=Join-Path $runtime 'nuget/http-cache'
$env:NUGET_SCRATCH=Join-Path $runtime 'nuget/scratch'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE='true'
$env:TEMP=Join-Path $runtime 'temp';$env:TMP=$env:TEMP
[IO.Directory]::CreateDirectory($env:TEMP)|Out-Null
$release=Join-Path $runtime ('releases/v1.5.1-win-x64-'+[guid]::NewGuid().ToString('N'))
if(Test-Path -LiteralPath $release){throw 'New exclusive output required'}
$output=Join-Path $release 'app'
& dotnet publish (Join-Path $codeRoot 'Annotator/Annotator.csproj') --configfile (Join-Path $codeRoot 'NuGet.Config') -c Release -r win-x64 --self-contained true -p:ReleasePackage=true -p:PublishProfile=PortableWinX64 -p:NuGetAudit=false -o $output
if($LASTEXITCODE -ne 0){throw 'Publish failed; existing releases preserved'}
if(!(Test-Path -LiteralPath (Join-Path $output 'LukkoTumboAnnotator.exe'))){throw 'Publish produced no apphost'}
$sdk=(& dotnet --version).Trim()
if($LASTEXITCODE -ne 0){throw 'Cannot determine SDK version'}
$sourceCommit=$null
$sourceDirty=$null
if(Get-Command git -ErrorAction SilentlyContinue){
 $repoRoot=& git -C $codeRoot rev-parse --show-toplevel 2>$null
 if($LASTEXITCODE -eq 0 -and [IO.Path]::GetFullPath($repoRoot) -eq $codeRoot){
  $sourceCommit=& git -C $codeRoot rev-parse HEAD
  if($LASTEXITCODE -ne 0){throw 'Cannot determine source revision'}
  $status=& git -C $codeRoot status --porcelain --untracked-files=normal
  if($LASTEXITCODE -ne 0){throw 'Cannot determine source status'}
  $sourceDirty=[bool]$status
 }
}
$readme=@'
LukkoTumbo Annotator 1.5.1 — Windows x64 portable folder

Double-click app/LukkoTumboAnnotator.exe. Keep the entire app folder together.
No .NET installation or PowerShell is needed for ordinary startup.
Manual image/YOLO/ZIP import, polygon editing, drafts and working export use .NET.
The managed standalone importer supports plain Roboflow names lists/maps, not
arbitrary YAML programs/tags. Images-only import is the default; optional mapping uses friendly target selectors.

Inside a Detector checkout the prepared workspace is detected from ancestors.
Else a Data folder is created beside the EXE. Dataset > Workspace / MobileSAM
setup selects another workspace for the next launch. Retain Data/your selected
workspace and .runtime/workspace-settings when updating the application.
Diagnostics are under app/.runtime/diagnostics. Do not run from inside a ZIP.

MobileSAM is optional and NOT bundled. Select a prepared Detector workspace with
its local Python/PyTorch/CUDA, scripts and licensed model weights. This package
never downloads those dependencies. No training/publishing is implemented.
No datasets, models or user sessions belong in this release package.

This build is unsigned. No code-signing identity or existing project icon was
available. Private distribution only; retain THIRD_PARTY_NOTICES with the app.
'@
[IO.File]::WriteAllText((Join-Path $release 'READ_ME_FIRST.txt'),$readme,[Text.UTF8Encoding]::new($false))
Copy-Item -LiteralPath (Join-Path $codeRoot 'NOTICE.md') -Destination (Join-Path $release 'ANNOTATOR_NOTICE.md')
Copy-Item -LiteralPath (Join-Path $codeRoot 'docs/ANNOTATOR_V1_5_1_AUTOSAVE.md') -Destination (Join-Path $release 'RELEASE_GUIDE.md')
$notices=Join-Path $release 'THIRD_PARTY_NOTICES.txt'
$noticeText=New-Object Text.StringBuilder
[void]$noticeText.AppendLine('Package license declarations and bundled copyright/license texts. Python and model weights are not included.')
$assets=Get-Content -LiteralPath (Join-Path $codeRoot 'Annotator/obj/project.assets.json') -Raw|ConvertFrom-Json
$dependencies=@($assets.libraries.PSObject.Properties | Where-Object {$_.Value.type -eq 'package'} | ForEach-Object {$_.Name.ToLowerInvariant()})
$dependencies+=@($assets.project.frameworks.PSObject.Properties.Value.downloadDependencies | ForEach-Object {
 $version=$_.version.TrimStart('[').Split(',')[0].Trim()
 $_.name.ToLowerInvariant()+'/'+$version
})
$resolvedPackages=foreach($id in $dependencies | Sort-Object -Unique){
 $pkg=Join-Path $env:NUGET_PACKAGES $id
 $packageHash=Get-ChildItem -LiteralPath $pkg -Filter '*.nupkg.sha512' -File | Select-Object -First 1
 if(!$packageHash){throw "Missing NuGet checksum for $id"}
 [PSCustomObject]@{package=$id;sha512=(Get-Content -Raw -LiteralPath $packageHash.FullName).Trim()}
 $spec=Get-ChildItem -LiteralPath $pkg -Filter '*.nuspec' -File|Select-Object -First 1
 if($spec){[xml]$meta=Get-Content -LiteralPath $spec.FullName -Raw;[void]$noticeText.AppendLine(($meta.package.metadata.id+' '+$meta.package.metadata.version+' | license: '+$meta.package.metadata.license.InnerText+' | '+$meta.package.metadata.licenseUrl))}
 foreach($licenseFile in Get-ChildItem -LiteralPath $pkg -File -Recurse|Where-Object {$_.Name -match '^(LICENSE|LICENCE|COPYING|NOTICE|THIRD.?PARTY.?NOTICES)([._-].*)?$' -and $_.Length -lt 8MB}){
  [void]$noticeText.AppendLine(('--- '+$licenseFile.FullName.Substring($env:NUGET_PACKAGES.Length+1)))
  [void]$noticeText.AppendLine([IO.File]::ReadAllText($licenseFile.FullName))
 }
}
[IO.File]::WriteAllText($notices,$noticeText.ToString(),[Text.UTF8Encoding]::new($false))
$buildMetadata=[ordered]@{
 version='1.5.1'
 source_commit=$sourceCommit
 source_dirty=$sourceDirty
 dotnet_sdk=$sdk
 configuration='Release'
 target='net10.0'
 runtime='win-x64'
 self_contained=$true
 publish_profile='PortableWinX64'
 packages=@($resolvedPackages)
}
$metadataPath=Join-Path $release 'build-metadata.json'
[IO.File]::WriteAllText($metadataPath,(ConvertTo-Json -InputObject $buildMetadata -Depth 5),[Text.UTF8Encoding]::new($false))
# Windows PowerShell 5 compatible relative file names.
$entries=Get-ChildItem -LiteralPath $output -File -Recurse|ForEach-Object {[PSCustomObject]@{file=$_.FullName.Substring($release.Length+1).Replace('\','/');sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant();bytes=$_.Length}}
[IO.File]::WriteAllText((Join-Path $release 'release-files.json'),(ConvertTo-Json -InputObject @($entries) -Depth 4),[Text.UTF8Encoding]::new($false))
$zip=$release+'.zip'
Compress-Archive -LiteralPath $output,(Join-Path $release 'READ_ME_FIRST.txt'),(Join-Path $release 'ANNOTATOR_NOTICE.md'),(Join-Path $release 'RELEASE_GUIDE.md'),(Join-Path $release 'release-files.json'),$notices,$metadataPath -DestinationPath $zip -CompressionLevel Optimal
$zipHash=(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText($zip+'.sha256',($zipHash+'  '+[IO.Path]::GetFileName($zip)+[Environment]::NewLine),[Text.Encoding]::ASCII)
Write-Output ('SHA256: '+$zipHash)
Write-Output ('EXE: '+(Join-Path $output 'LukkoTumboAnnotator.exe'))
Write-Output ('PACKAGE: '+$zip)
