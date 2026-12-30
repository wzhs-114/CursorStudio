param([string]$Work = (Join-Path ([IO.Path]::GetTempPath()) ('CursorStudio-Guard-' + [Guid]::NewGuid().ToString('N'))), [switch]$CoreOnly)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
if (Get-Process CursorStudio -ErrorAction SilentlyContinue) { throw 'Quit Cursor Studio before running this system-cursor test.' }
$Work = [IO.Path]::GetFullPath($Work)
New-Item -ItemType Directory -Path $Work -Force | Out-Null
& "$project\Source\Build.ps1"
$sources = @(Get-ChildItem -LiteralPath "$project\Source" -Filter '*.cs' | ForEach-Object FullName) + @("$PSScriptRoot\CursorGuardQA.cs")
$runner = Join-Path $Work 'CursorGuardQA.exe'
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /main:CursorGuardQA /optimize+ /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll /reference:System.Core.dll /reference:Microsoft.CSharp.dll "/out:$runner" $sources
if ($LASTEXITCODE -ne 0) { throw 'Cursor Guard QA build failed' }
$candidate = Join-Path $project 'dist\CursorStudio\CursorStudio.exe'
$report = Join-Path $Work 'result.json'
$arguments = '"' + $candidate + '" "' + $Work + '"'
if ($CoreOnly) { $arguments += ' --core-only' }
$process = Start-Process -FilePath $runner -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru
if (Test-Path -LiteralPath $report) { Get-Content -LiteralPath $report }
if ($process.ExitCode -ne 0) { throw "Cursor Guard QA failed: $report" }
