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
testflight.yml runs it; it needs the two distribution certificates and the app's provisioning profile.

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
	[switch] $Run
)

$ErrorActionPreference = 'Stop'
if( -not $IsMacOS ) { throw 'This runs only on macOS.' }
if( $Unsigned -and $Run ) { throw '-Unsigned builds an app without a sandbox: leave out -Run.' }
if( $Store )
{
	if( $Unsigned -or $Run ) { throw '-Store builds a signed package for upload: leave out -Unsigned and -Run.' }
	if( $Version -notmatch '^\d+\.\d+\.\d+$' -or $BuildNumber -notmatch '^\d+$' ) { throw "Not a version and a build number: '$Version', '$BuildNumber'." }
	if( -not $AppProfile -or -not (Test-Path $AppProfile) ) { throw "-Store needs -AppProfile. Not found: '$AppProfile'." }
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

# The processors a program or library is built for; nothing if the file is neither.
function Get-Archs([string] $File)
{
	if( (file -b $File) -notmatch 'Mach-O' ) { return }
	(Invoke-Tool "Reading $File" { lipo -archs $File }).Trim() -split '\s+'
}

# Adds the Intel code of every program and library under $Intel to the same file under $Arm.
function Merge-Intel([string] $Arm, [string] $Intel)
{
	$names = { param($folder) Get-ChildItem $folder -Recurse -File | ForEach-Object { [IO.Path]::GetRelativePath($folder, $_.FullName) } | Sort-Object }
	$different = Compare-Object @(& $names $Arm) @(& $names $Intel)
	if( $different ) { throw "The Arm64 and Intel builds do not have the same files:`n$($different | Out-String)" }
	foreach( $name in & $names $Arm )
	{
		$archs = @(Get-Archs "$Arm/$name")
		if( -not $archs -or $archs -contains 'x86_64' ) { continue } # not code, or built for both already
		Invoke-Tool "Merging $name" { lipo -create "$Arm/$name" "$Intel/$name" -output "$Arm/$name.both" }
		Move-Item "$Arm/$name.both" "$Arm/$name" -Force
		Invoke-Tool "Making $name executable" { chmod 755 "$Arm/$name" }
	}
	# One file for one processor only would start on this Mac and fail on the other.
	foreach( $name in & $names $Arm )
	{
		$archs = @(Get-Archs "$Arm/$name")
		if( $archs -and ($archs -notcontains 'arm64' -or $archs -notcontains 'x86_64') ) { throw "$name is only for $archs." }
	}
}

$root = (Resolve-Path "$PSScriptRoot/..").Path
# Homebrew's newer .NET, first on the PATH, does not see the .NET 10 that global.json asks for (see DEVELOPMENT.md).
$microsoft = '/usr/local/share/dotnet'
if( "$(dotnet --version 2>$null)" -notmatch '^10\.' -and (Test-Path "$microsoft/dotnet") ) { $env:PATH = "${microsoft}:$env:PATH"; $env:DOTNET_ROOT = $microsoft }
$sdk = dotnet --version
if( $LASTEXITCODE -or "$sdk" -notmatch '^10\.' ) { throw "This needs the .NET 10 SDK, but $((Get-Command dotnet).Source) gives '$sdk'. See DEVELOPMENT.md, 'Developing on macOS'." }

# Signed on the Mac's own disk: codesign refuses a bundle on a network share.
$out = "$HOME/Library/Caches/$($Store ? 'DoableStackStore' : 'DoableStackDev')"
$app = "$out/DoableStack.app"
$intel = "$out/intel/DoableStack.app"
foreach( $old in $app, "$out/intel" ) { if( Test-Path $old ) { Remove-Item $old -Recurse -Force } }
New-Item $out -ItemType Directory -Force | Out-Null

$id = 'com.hqcodeshop.doablestack'
# Without these, the project's own values: the development app, com.hqcodeshop.doablestack.dev.
$identityArgs = $Store ? @("-p:ApplicationId=$id", "-p:ApplicationDisplayVersion=$Version", "-p:ApplicationVersion=$BuildNumber") : @()
$rids = @($Universal ? @('osx-arm64', 'osx-x64') : ((uname -m) -eq 'arm64' ? 'osx-arm64' : 'osx-x64'))
foreach( $rid in $rids )
{
	# Compiled under the repository, because the Intel workload fails on an output folder elsewhere, but apart from the bin and
	# obj folders that other computers use when the repository is on a network share.
	$parts = "$root/artifacts/mac-$rid$($Store ? '-store' : '')"
	Invoke-Tool "Building the app for $rid" { dotnet publish "$root/src/DoableStack.Mac" -c Release -r $rid --artifacts-path $parts @identityArgs }
	$built = Get-ChildItem "$parts/bin" -Recurse -Directory -Filter 'DoableStack.app' | Sort-Object LastWriteTime | Select-Object -Last 1
	if( -not $built ) { throw "No DoableStack.app under $parts/bin." }
	Invoke-Tool 'Copying the app' { ditto $built.FullName ($rid -eq $rids[0] ? $app : $intel) }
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

$entitlements = "$root/src/DoableStack.Mac/DoableStack.entitlements"
if( $Store )
{
	# The team id is the certificate's OU. The code in brackets after the certificate's name is something else.
	$pem = security find-certificate -c $Identity -p
	if( $LASTEXITCODE ) { throw "No '$Identity' certificate. See DEVELOPMENT.md, 'Uploading to TestFlight'." }
	$subject = $pem | openssl x509 -noout -subject
	if( "$subject" -notmatch 'OU\s*=\s*([A-Z0-9]{10})' ) { throw "No team id in the certificate: $subject" }
	$team = $Matches[1]

	# These two tie the signature to the provisioning profile.
	Copy-Item $entitlements "$out/store.entitlements"
	$entitlements = "$out/store.entitlements"
	Edit-Plist $entitlements "Add :com.apple.application-identifier string $team.$id"
	Edit-Plist $entitlements "Add :com.apple.developer.team-identifier string $team"

	# TestFlight, unlike the App Store itself, always wants a profile (Apple TN3125). A downloaded file carries a quarantine
	# mark, which the App Store refuses.
	Copy-Item $AppProfile "$app/Contents/embedded.provisionprofile"
	Invoke-Tool 'Removing quarantine marks' { xattr -cr $app }
}

if( -not $Unsigned )
{
	# From the inside out: a bundle's signature covers what is in it.
	foreach( $file in Get-ChildItem "$app/Contents" -Recurse -File -Filter '*.dylib' ) { Invoke-Tool "Signing $($file.Name)" { codesign --force --sign $Identity $file.FullName } }
	Invoke-Tool 'Signing the app' { codesign --force --sign $Identity --options runtime --entitlements $entitlements $app }
	Invoke-Tool 'Checking the signature' { codesign --verify --strict $app }
}
Write-Host "`nBuilt $app ($($rids -join ', '))"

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
