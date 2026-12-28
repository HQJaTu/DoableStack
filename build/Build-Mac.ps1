<#
.SYNOPSIS
Builds, signs and starts the macOS app (src/DoableStack.Mac) for development, on a Mac.

.DESCRIPTION
DEVELOPMENT.md, "Developing on macOS", has the setup. The result is ~/Library/Caches/DoableStackDev/DoableStack.app, sandboxed and
compiled to native code for this Mac's processor. It is an app of its own beside the one from TestFlight or the App Store.
-Unsigned leaves out the certificate, for GitHub: it shows that the app builds, but the result is not for use.

.EXAMPLE
./build/Build-Mac.ps1 -Run
#>
[CmdletBinding()]
param(
	# Start of the signing certificate's name in the keychain.
	[string] $Identity = 'Apple Development',
	[switch] $Unsigned,
	[switch] $Run
)

$ErrorActionPreference = 'Stop'
if( -not $IsMacOS ) { throw 'This runs only on macOS.' }
if( $Unsigned -and $Run ) { throw '-Unsigned builds an app without a sandbox: leave out -Run.' }

function Invoke-Tool([string] $What, [scriptblock] $Command)
{
	& $Command
	if( $LASTEXITCODE ) { throw "$What failed (exit code $LASTEXITCODE)." }
}

$root = (Resolve-Path "$PSScriptRoot/..").Path
# Homebrew's newer .NET, first on the PATH, does not see the .NET 10 that global.json asks for (see DEVELOPMENT.md).
$microsoft = '/usr/local/share/dotnet'
if( "$(dotnet --version 2>$null)" -notmatch '^10\.' -and (Test-Path "$microsoft/dotnet") ) { $env:PATH = "${microsoft}:$env:PATH"; $env:DOTNET_ROOT = $microsoft }
$sdk = dotnet --version
if( $LASTEXITCODE -or "$sdk" -notmatch '^10\.' ) { throw "This needs the .NET 10 SDK, but $((Get-Command dotnet).Source) gives '$sdk'. See DEVELOPMENT.md, 'Developing on macOS'." }

$rid = (uname -m) -eq 'arm64' ? 'osx-arm64' : 'osx-x64'
# Compiled under the repository, because the Intel workload fails on an output folder elsewhere, but apart from the bin and obj
# folders that other computers use when the repository is on a network share.
$parts = "$root/artifacts/mac-$rid"
Invoke-Tool 'Building the app' { dotnet publish "$root/src/DoableStack.Mac" -c Release -r $rid --artifacts-path $parts }
$built = Get-ChildItem "$parts/bin" -Recurse -Directory -Filter 'DoableStack.app' | Sort-Object LastWriteTime | Select-Object -Last 1
if( -not $built ) { throw "No DoableStack.app under $parts/bin." }

# Signed on the Mac's own disk: codesign refuses a bundle on a network share.
$out = "$HOME/Library/Caches/DoableStackDev"
$app = "$out/DoableStack.app"
if( Test-Path $app ) { Remove-Item $app -Recurse -Force }
New-Item $out -ItemType Directory -Force | Out-Null
Invoke-Tool 'Copying the app' { ditto $built.FullName $app }

if( -not $Unsigned )
{
	# From the inside out: a bundle's signature covers what is in it.
	foreach( $file in Get-ChildItem "$app/Contents" -Recurse -File -Filter '*.dylib' ) { Invoke-Tool "Signing $($file.Name)" { codesign --force --sign $Identity $file.FullName } }
	Invoke-Tool 'Signing the app' { codesign --force --sign $Identity --options runtime --entitlements "$root/src/DoableStack.Mac/DoableStack.entitlements" $app }
	Invoke-Tool 'Checking the signature' { codesign --verify --strict $app }
}
Write-Host "`nBuilt $app ($rid)"
if( -not $Run ) { return }

$log = "$out/run.log"
if( Test-Path $log ) { Remove-Item $log }
Invoke-Tool 'Starting the app' { open --stdout $log --stderr $log $app }
Start-Sleep 3
if( pgrep -f "$app/Contents/MacOS/DoableStack" ) { Write-Host 'Running. Look for the stack icon in the menu bar.' }
else
{
	Write-Warning 'The app is not running: it stopped at start.'
	if( Test-Path $log ) { Get-Content $log }
}
