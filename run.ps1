param([switch]$Restore,[switch]$BuildOnly,[switch]$Tests,[switch]$UiTests,[switch]$SamBridgeTest,
      [switch]$Integration,[switch]$Demo,[switch]$V12Tests,[switch]$V13Tests,[switch]$SamPilotTests,[string]$MainRoot='',
      [string]$Manifest='datasets/staging/annotator-m21b-20261017/desktop-manifest-final.json')
$ErrorActionPreference='Stop'
$codeRoot=$PSScriptRoot
if ($MainRoot) { $workspace=[IO.Path]::GetFullPath((Join-Path $codeRoot $MainRoot)) }
elseif (Test-Path -LiteralPath (Join-Path $codeRoot '../../scripts/annotator_sam_job.py')) { $workspace=[IO.Path]::GetFullPath((Join-Path $codeRoot '../..')) }
else { $workspace=$codeRoot }
if (($Integration -or $SamBridgeTest) -and !(Test-Path -LiteralPath (Join-Path $workspace 'scripts/annotator_sam_job.py'))) { throw 'Explicit main workspace with Python integration required' }
$runtime=Join-Path $codeRoot '.runtime'
$env:LUKKOTUMBO_ANNOTATOR_SOURCE=$codeRoot
$env:DOTNET_CLI_HOME=Join-Path $runtime 'dotnet-home'
$env:NUGET_PACKAGES=Join-Path $runtime 'nuget/packages'
$env:NUGET_HTTP_CACHE_PATH=Join-Path $runtime 'nuget/http-cache'
$env:NUGET_SCRATCH=Join-Path $runtime 'nuget/scratch'
$env:NUGET_CERT_REVOCATION_MODE='offline'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE='true'
$env:TEMP=Join-Path $runtime 'temp';$env:TMP=$env:TEMP
[IO.Directory]::CreateDirectory($env:TEMP) | Out-Null
$name=if($Tests){'Core.Tests'}elseif($SamBridgeTest){'Bridge.Tests'}else{'Annotator'}
$project=Join-Path $codeRoot ($name+'/'+$name+'.csproj')
if ($name -eq 'Core.Tests') { $project=Join-Path $codeRoot 'Core.Tests/Core.Tests.csproj' }
$output=Join-Path $runtime 'bin'
if ($Restore -or !(Test-Path -LiteralPath (Join-Path $codeRoot ($name+'/obj/project.assets.json')))) {
 & dotnet restore $project --configfile (Join-Path $codeRoot 'NuGet.Config') --packages $env:NUGET_PACKAGES -p:NuGetAudit=false
 if($LASTEXITCODE -ne 0){throw 'Restore failed'}
}
& dotnet build $project --no-restore -c Debug "-p:OutputPath=$output"
if($LASTEXITCODE -ne 0){throw 'Build failed'}
if($BuildOnly){exit 0}
$runArgs=@((Join-Path $output ($name+'.dll')))
$executionRoot=$workspace
if($Tests){if(!$Integration){$executionRoot=$codeRoot}else{$runArgs+='--require-data'}}
elseif(!$SamBridgeTest){
 $runArgs+=@('--workspace',$workspace,'--manifest',$Manifest)
 if($UiTests){if($Integration){$runArgs+='--v11-ui-tests'}else{$runArgs+='--synthetic-ui-tests';$executionRoot=$codeRoot;$runArgs=@((Join-Path $output 'Annotator.dll'),'--workspace',$codeRoot,'--synthetic-ui-tests')}}
 elseif($V12Tests){if($Integration){$runArgs+='--v12-ui-tests'}else{$executionRoot=$codeRoot;$runArgs=@((Join-Path $output 'Annotator.dll'),'--workspace',$codeRoot,'--synthetic-v12-ui-tests')}}
 elseif($V13Tests){$runArgs=@((Join-Path $output 'Annotator.dll'),'--workspace',$workspace,'--synthetic-v13-ui-tests')}
 elseif($SamPilotTests){$runArgs+='--sam-v2-ui-tests'}
 elseif($Demo){$runArgs+='--demo'}
}
Push-Location -LiteralPath $executionRoot
try { & dotnet @runArgs; $result=$LASTEXITCODE } finally {Pop-Location}
exit $result
