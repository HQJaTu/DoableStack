<#
.SYNOPSIS
Builds, signs and starts the macOS prototype (spec/SPEC-macOS.md, P1): a sandboxed menu bar app with ds inside it.

.DESCRIPTION
Run it on a Mac; DEVELOPMENT.md, "Developing on macOS", has the setup. The result is ~/Library/Caches/DoableStackPoc/<runtime>/DoableStackPoc.app.
-Runtime chooses how the app is compiled. NativeAot is the one the app will ship with (spec/SPEC-macOS.md, §10). CoreClr,
the ordinary .NET runtime, was reported to abort in the sandbox; on macOS 27.3 it runs too (§8.1).

.EXAMPLE
./poc/macos/Build-Poc.ps1 -Run

.EXAMPLE
./poc/macos/Build-Poc.ps1 -Runtime CoreClr -Run
#>
[CmdletBinding()]
param(
	[ValidateSet('NativeAot', 'CoreClr')] [string] $Runtime = 'NativeAot',
	# Start of the signing certificate's name in the keychain.
	[string] $Identity = 'Apple Development',
	[switch] $Run
)

$ErrorActionPreference = 'Stop'
if( -not $IsMacOS ) { throw 'This runs only on macOS.' }

function Invoke-Tool([string] $What, [scriptblock] $Command)
{
	& $Command
	if( $LASTEXITCODE ) { throw "$What failed (exit code $LASTEXITCODE)." }
}

$root = (Resolve-Path "$PSScriptRoot/../..").Path
# On the Mac's own disk, also when the repository is on a network share: codesign refuses a bundle on SMB, which keeps
# Finder information beside every file ("resource fork, Finder information, or similar detritus not allowed").
$out = "$HOME/Library/Caches/DoableStackPoc/$Runtime"
$app = "$out/DoableStackPoc.app"
$rid = (uname -m) -eq 'arm64' ? 'osx-arm64' : 'osx-x64'

# The team id is the certificate's OU. The code in brackets after the certificate's name is something else.
$pem = security find-certificate -c $Identity -p
if( $LASTEXITCODE ) { throw "No '$Identity' certificate. Xcode -> Settings -> Accounts -> Manage Certificates -> + -> Apple Development." }
$subject = $pem | openssl x509 -noout -subject
if( "$subject" -notmatch 'OU\s*=\s*([A-Z0-9]{10})' ) { throw "No team id in the certificate: $subject" }
$group = "$($Matches[1]).dspoc" # short, because the socket's whole path must fit in 103 bytes

if( Test-Path $out ) { Remove-Item $out -Recurse -Force }
New-Item $out -ItemType Directory | Out-Null

$aot = $Runtime -eq 'NativeAot' ? 'true' : 'false'
# The compiled program must be built under the repository: with the output outside the project folder, the macOS 26.5 workload
# (Intel, Native AOT) joins the project folder and the output path into one garbled path, and strip cannot find the program.
# The copy below, and the signing, happen on the Mac's own disk as before.
$bin = "$root/artifacts/pocbin/$Runtime"
if( Test-Path $bin ) { Remove-Item $bin -Recurse -Force }
Invoke-Tool 'Building the app' { dotnet publish "$PSScriptRoot/App" -c Release -r $rid "-p:PublishAot=$aot" "-p:BaseOutputPath=$bin/" }
# The bundle is named after ApplicationTitle, with a space; the copy gets a name without one.
$built = Get-ChildItem $bin -Recurse -Directory -Filter '*.app' | Select-Object -First 1
if( -not $built ) { throw "No .app under $bin." }
Invoke-Tool 'Copying the app' { ditto $built.FullName $app }

# ds is an app bundle of its own: a sandboxed program needs an Info.plist with a bundle identifier.
$ds = "$app/Contents/Helpers/ds.app"
Invoke-Tool 'Building ds' { dotnet publish "$PSScriptRoot/Ds" -c Release -r $rid -o "$out/ds" }
New-Item "$ds/Contents/MacOS" -ItemType Directory -Force | Out-Null
Copy-Item "$out/ds/ds" "$ds/Contents/MacOS/ds"
Copy-Item "$PSScriptRoot/Ds/Info.plist" "$ds/Contents/Info.plist"

foreach( $bundle in $app, $ds )
{
	Invoke-Tool 'Info.plist to XML' { plutil -convert xml1 "$bundle/Contents/Info.plist" }
	Invoke-Tool 'Adding the app group' { /usr/libexec/PlistBuddy -c "Add :DoableStackGroup string $group" "$bundle/Contents/Info.plist" }
}

function New-Entitlements([string] $Path, [string[]] $Keys)
{
	$flags = $Keys | ForEach-Object { "`t<key>com.apple.security.$_</key>`n`t<true/>" }
	@"
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
$($flags -join "`n")
	<key>com.apple.security.application-groups</key>
	<array><string>$group</string></array>
</dict>
</plist>
"@ | Set-Content $Path
}

$appKeys = @('app-sandbox', 'files.user-selected.read-write', 'files.bookmarks.app-scope')
if( $Runtime -eq 'CoreClr' ) { $appKeys += 'cs.allow-jit' }
New-Entitlements "$out/app.entitlements" $appKeys
New-Entitlements "$out/ds.entitlements" @('app-sandbox', 'cs.allow-jit')

# From the inside out: a bundle's signature covers what is in it.
Get-ChildItem "$app/Contents" -Recurse -File -Filter '*.dylib' | ForEach-Object {
	$file = $_.FullName
	Invoke-Tool "Signing $file" { codesign --force --sign $Identity $file }
}
# The hardened runtime as well, though the App Store does not demand it: it is what restricts JIT code, so a test without
# it says nothing about CoreClr.
Invoke-Tool 'Signing ds' { codesign --force --sign $Identity --options runtime --entitlements "$out/ds.entitlements" $ds }
Invoke-Tool 'Signing the app' { codesign --force --sign $Identity --options runtime --entitlements "$out/app.entitlements" $app }
Invoke-Tool 'Checking the signature' { codesign --verify --strict --verbose=2 $app }

Write-Host "`nBuilt $app"
Write-Host "ds:   $ds/Contents/MacOS/ds"
if( -not $Run ) { return }

$log = "$out/run.log"
Invoke-Tool 'Starting the app' { open --stdout $log --stderr $log $app }
Start-Sleep 5
if( Test-Path $log ) { Get-Content $log }
if( pgrep -x DoableStackPoc ) { Write-Host "`nRunning. Look for DS in the menu bar." }
else
{
	Write-Warning 'The app is not running: it stopped at start. What macOS says about it:'
	log show --last 1m --style compact --predicate 'eventMessage CONTAINS "DoableStackPoc" AND (eventMessage CONTAINS "deny" OR eventMessage CONTAINS "abort")' | Select-Object -Last 20
}
