$ErrorActionPreference = 'Stop'

$framework = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$wpf = Join-Path $framework 'WPF'
$output = Join-Path $PSScriptRoot 'build'
New-Item -ItemType Directory -Path $output -Force | Out-Null

$compilerOptions = @(
    '/nologo', '/target:winexe', '/platform:x64', '/main:LiveCaptionText'
    "/out:$(Join-Path $output 'LiveCaptionText.exe')", "/lib:$wpf"
    "/win32icon:$(Join-Path $PSScriptRoot 'LiveCaptionText.ico')"
    "/resource:$(Join-Path $PSScriptRoot 'CaptionDictionary.tsv.gz'),CaptionDictionary.tsv.gz"
    "/resource:$(Join-Path $PSScriptRoot 'ECDICT-LICENSE.txt'),ECDICT-LICENSE.txt"
    '/r:WindowsBase.dll', '/r:PresentationCore.dll', '/r:PresentationFramework.dll'
    '/r:UIAutomationClient.dll', '/r:UIAutomationTypes.dll', '/r:System.Xaml.dll'
    (Join-Path $PSScriptRoot 'LiveCaptionText.cs')
    (Join-Path $PSScriptRoot 'LiveCaptionOpacity.cs')
    (Join-Path $PSScriptRoot 'CaptionWordLookup.cs')
    (Join-Path $PSScriptRoot 'CaptionTranscript.cs')
)

& $compiler @compilerOptions
if ($LASTEXITCODE -ne 0) {
    throw "C# compilation failed with exit code $LASTEXITCODE."
}
