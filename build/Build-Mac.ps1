<#
.SYNOPSIS
Builds and signs the macOS app (src/DoableStack.Mac), on a Mac: for development, or packed for the App Store.

.DESCRIPTION
DEVELOPMENT.md, "Developing on macOS", has the setup. The result is ~/Library/Caches/DoableStackDev/DoableStack.app, sandboxed and
compiled to native code for this Mac's processor. It is an app of its own beside the one from TestFlight or the App Store.
-Universal builds for Arm64 and Intel and merges the two into one app, as the App Store gets it. It needs a Mac with Apple silicon.
-Unsigned leaves out the certificate, for GitHub: it shows that the app builds, but the result is not for use.
-Store builds the universal app under its App Store identifier, signs it for the store and packs it as
artifacts/DoableStack-<version>-<build number>.pkg. Such an app does not start on a Mac before Apple has signed it again.
testflight.yml runs it; it needs the two distribution certificates and the provisioning profiles of the app and of ds.

.EXAMPLE
./build/Build-Mac.ps1 -Run

.EXAMPLE
./build/Build-Mac.ps1 -Universal -Run
#>
[CmdletBinding()]
param(
	# Start of the signing certificate's name in the keychain.
	[string] $Identity = 'Apple Development',
	# One app for Arm64 and Intel.
	[switch] $Universal,
	[switch] $Unsigned,
	[switch] $Store,
	# For -Store. App Store Connect takes each build number of a version once.
	[string] $Version,
	[string] $BuildNumber,
	[string] $AppProfile,
	[string] $DsProfile,
	[switch] $Run
)

$ErrorActionPreference = 'Stop'
if( -not $IsMacOS ) { throw 'This runs only on macOS.' }
if( $Unsigned -and $Run ) { throw '-Unsigned builds an app without a sandbox: leave out -Run.' }
if( $Store )
{
	if( $Unsigned -or $Run ) { throw '-Store builds a signed package for upload: leave out -Unsigned and -Run.' }
	if( $Version -notmatch '^\d+\.\d+\.\d+$' -or $BuildNumber -notmatch '^\d+$' ) { throw "Not a version and a build number: '$Version', '$BuildNumber'." }
	foreach( $file in $AppProfile, $DsProfile ) { if( -not $file -or -not (Test-Path $file) ) { throw "-Store needs -AppProfile and -DsProfile. Not found: '$file'." } }
	$Universal = $true
	if( -not $PSBoundParameters.ContainsKey('Identity') ) { $Identity = 'Apple Distribution' }
}
if( $Universal -and (uname -m) -ne 'arm64' ) { throw '-Universal needs a Mac with Apple silicon, and a PowerShell that does not run under Rosetta.' }

function Invoke-Tool([string] $What, [scriptblock] $Command)
{
	& $Command
	if( $LASTEXITCODE ) { throw "$What failed (exit code $LASTEXITCODE)." }
}

function Edit-Plist([string] $File, [string] $Entry) { Invoke-Tool "$(Split-Path $File -Leaf): $Entry" { /usr/libexec/PlistBuddy -c $Entry $File } }

. "$PSScriptRoot/Merge-MacApp.ps1" # Merge-Intel

$root = (Resolve-Path "$PSScriptRoot/..").Path
# Homebrew's newer .NET, first on the PATH, does not see the .NET 10 that global.json asks for (see DEVELOPMENT.md).
$microsoft = '/usr/local/share/dotnet'
if( "$(dotnet --version 2>$null)" -notmatch '^10\.' -and (Test-Path "$microsoft/dotnet") ) { $env:PATH = "${microsoft}:$env:PATH"; $env:DOTNET_ROOT = $microsoft }
$sdk = dotnet --version
if( $LASTEXITCODE -or "$sdk" -notmatch '^10\.' ) { throw "This needs the .NET 10 SDK, but $((Get-Command dotnet).Source) gives '$sdk'. See DEVELOPMENT.md, 'Developing on macOS'." }

# The team id is the certificate's OU. The code in brackets after the certificate's name is something else.
$team = 'UNSIGNED00'
if( -not $Unsigned )
{
	$pem = security find-certificate -c $Identity -p
	if( $LASTEXITCODE ) { throw "No '$Identity' certificate. See DEVELOPMENT.md, '$($Store ? 'Uploading to TestFlight' : 'Developing on macOS')'." }
	$subject = $pem | openssl x509 -noout -subject
	if( "$subject" -notmatch 'OU\s*=\s*([A-Z0-9]{10})' ) { throw "No team id in the certificate: $subject" }
	$team = $Matches[1]
}

# Signed on the Mac's own disk: codesign refuses a bundle on a network share.
$out = "$HOME/Library/Caches/$($Store ? 'DoableStackStore' : 'DoableStackDev')"
$app = "$out/DoableStack.app"
$intel = "$out/intel/DoableStack.app"
foreach( $old in $app, "$out/intel" ) { if( Test-Path $old ) { Remove-Item $old -Recurse -Force } }
New-Item $out -ItemType Directory -Force | Out-Null

# The app group that the app and ds share. Not the same for both apps, or ds of one would talk to the other. Short, because the
# path of the socket in its folder must fit in 103 bytes; with the team id in front it needs no registration at Apple.
$id = $Store ? 'com.hqcodeshop.doablestack' : 'com.hqcodeshop.doablestack.dev'
$group = $Store ? "$team.ds" : "$team.dsdev"
$identityArgs = $Store ? @("-p:ApplicationId=$id", "-p:ApplicationDisplayVersion=$Version", "-p:ApplicationVersion=$BuildNumber") : @()
$versionArgs = $Store ? @("-p:Version=$Version") : @()
$rids = @($Universal ? @('osx-arm64', 'osx-x64') : ((uname -m) -eq 'arm64' ? 'osx-arm64' : 'osx-x64'))
foreach( $rid in $rids )
{
	# Compiled under the repository, because the Intel workload fails on an output folder elsewhere, but apart from the bin and
	# obj folders that other computers use when the repository is on a network share.
	$parts = "$root/artifacts/mac-$rid$($Store ? '-store' : '')"
	Invoke-Tool "Building the app for $rid" { dotnet publish "$root/src/DoableStack.Mac" -c Release -r $rid --artifacts-path $parts @identityArgs }
	$built = Get-ChildItem "$parts/bin" -Recurse -Directory -Filter 'DoableStack.app' | Sort-Object LastWriteTime | Select-Object -Last 1
	if( -not $built ) { throw "No DoableStack.app under $parts/bin." }
	$bundle = $rid -eq $rids[0] ? $app : $intel
	Invoke-Tool 'Copying the app' { ditto $built.FullName $bundle }

	# ds is an app bundle of its own: a sandboxed program needs an Info.plist with a bundle identifier.
	Invoke-Tool "Building ds for $rid" { dotnet publish "$root/src/DoableStack.Cli" -c Release -r $rid --artifacts-path $parts -o "$parts/ds" @versionArgs }
	New-Item "$bundle/Contents/Helpers/ds.app/Contents/MacOS" -ItemType Directory -Force | Out-Null
	Copy-Item "$parts/ds/ds" "$bundle/Contents/Helpers/ds.app/Contents/MacOS/ds"
	Copy-Item "$root/src/DoableStack.Cli/macOS/Info.plist" "$bundle/Contents/Helpers/ds.app/Contents/Info.plist"
	Invoke-Tool 'Making ds executable' { chmod 755 "$bundle/Contents/Helpers/ds.app/Contents/MacOS/ds" }
}
if( $Universal )
{
	Merge-Intel $app $intel
	Remove-Item "$out/intel" -Recurse -Force
}

# The App Store refuses an app without an icon of every size.
$icons = "$out/AppIcon.iconset"
New-Item $icons, "$app/Contents/Resources" -ItemType Directory -Force | Out-Null
foreach( $size in 16, 32, 128, 256, 512 )
{
	foreach( $scale in 1, 2 )
	{
		$pixels = $size * $scale
		$file = "$icons/icon_${size}x$size$($scale -eq 2 ? '@2x' : '').png"
		Invoke-Tool "Icon of $pixels pixels" { sips -z $pixels $pixels "$root/img/Logo ver3/DoableStack Logo.png" --out $file | Out-Null }
	}
}
Invoke-Tool 'Making the icon' { iconutil -c icns $icons -o "$app/Contents/Resources/AppIcon.icns" }
Remove-Item $icons -Recurse -Force
Invoke-Tool 'Info.plist to XML' { plutil -convert xml1 "$app/Contents/Info.plist" }
Edit-Plist "$app/Contents/Info.plist" 'Add :CFBundleIconFile string AppIcon'

$ds = "$app/Contents/Helpers/ds.app"
Edit-Plist "$ds/Contents/Info.plist" "Set :CFBundleIdentifier $id.ds"
Copy-Item "$root/src/DoableStack.Mac/DoableStack.entitlements" "$out/app.entitlements"
Copy-Item "$root/src/DoableStack.Cli/macOS/ds.entitlements" "$out/ds.entitlements"
foreach( $plist in "$app/Contents/Info.plist", "$ds/Contents/Info.plist" ) { Edit-Plist $plist "Add :DoableStackGroup string $group" }
foreach( $file in "$out/app.entitlements", "$out/ds.entitlements" )
{
	Edit-Plist $file 'Add :com.apple.security.application-groups array'
	Edit-Plist $file "Add :com.apple.security.application-groups:0 string $group"
}
if( $Store )
{
	Edit-Plist "$ds/Contents/Info.plist" "Set :CFBundleShortVersionString $Version"
	Edit-Plist "$ds/Contents/Info.plist" "Set :CFBundleVersion $BuildNumber"
	Edit-Plist "$ds/Contents/Info.plist" 'Add :CFBundleSupportedPlatforms array'
	Edit-Plist "$ds/Contents/Info.plist" 'Add :CFBundleSupportedPlatforms:0 string MacOSX'

	# These two tie the signature to the provisioning profile.
	Edit-Plist "$out/app.entitlements" "Add :com.apple.application-identifier string $team.$id"
	Edit-Plist "$out/ds.entitlements" "Add :com.apple.application-identifier string $team.$id.ds"
	foreach( $file in "$out/app.entitlements", "$out/ds.entitlements" ) { Edit-Plist $file "Add :com.apple.developer.team-identifier string $team" }

	# TestFlight, unlike the App Store itself, always wants a profile (Apple TN3125). A downloaded file carries a quarantine
	# mark, which the App Store refuses.
	Copy-Item $AppProfile "$app/Contents/embedded.provisionprofile"
	Copy-Item $DsProfile "$ds/Contents/embedded.provisionprofile"
	Invoke-Tool 'Removing quarantine marks' { xattr -cr $app }
}

if( -not $Unsigned )
{
	# From the inside out: a bundle's signature covers what is in it.
	foreach( $file in Get-ChildItem "$app/Contents" -Recurse -File -Filter '*.dylib' ) { Invoke-Tool "Signing $($file.Name)" { codesign --force --sign $Identity $file.FullName } }
	Invoke-Tool 'Signing ds' { codesign --force --sign $Identity --options runtime --entitlements "$out/ds.entitlements" $ds }
	Invoke-Tool 'Signing the app' { codesign --force --sign $Identity --options runtime --entitlements "$out/app.entitlements" $app }
	Invoke-Tool 'Checking the signature' { codesign --verify --strict $app }
}
Write-Host "`nBuilt $app ($($rids -join ', '))"
Write-Host "ds: $ds/Contents/MacOS/ds"

if( $Store )
{
	# Apple calls the certificate "Mac Installer Distribution" and names it "3rd Party Mac Developer Installer" in the keychain.
	$pkg = "$root/artifacts/DoableStack-$Version-$BuildNumber.pkg"
	Invoke-Tool 'Packing for the App Store' { productbuild --component $app /Applications --sign '3rd Party Mac Developer Installer' $pkg }
	Invoke-Tool 'Checking the package' { pkgutil --check-signature $pkg }
	Write-Host "Packed: $pkg"
}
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
