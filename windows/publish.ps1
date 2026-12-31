# Builds the program into the Runtime folder, as one file that does not need .NET. Exit the
# overlay first if it runs from there.
param([string] $Version = '1.0')

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$options = @(
    '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true'
    '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true'
    '-p:EnableCompressionInSingleFile=true', '-p:DebugType=none', "-p:Version=$Version"
    '-o', "$root\Runtime"
)
dotnet publish "$root\windows" @options
if ($LASTEXITCODE) { throw 'The build failed.' }
