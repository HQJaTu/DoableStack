<#
.SYNOPSIS
Builds, signs and starts the macOS prototype (spec/SPEC-macOS.md, P1): a sandboxed menu bar app with ds inside it.

.DESCRIPTION
Run it on a Mac; DEVELOPMENT.md, "Developing on macOS", has the setup. The result is ~/Library/Caches/DoableStackPoc/<runtime>/DoableStackPoc.app.
-Runtime chooses how the app is compiled. NativeAot is the one the app will ship with (spec/SPEC-macOS.md, §10). CoreClr,
the ordinary .NET runtime, was reported to abort in the sandbox; on macOS 27.3 it runs too (§8.1).
-Universal builds for Arm64 and Intel and merges the two into one app, in ~/Library/Caches/DoableStackPoc/NativeAot-universal,
with a zip of it in artifacts/ for the other Mac. It needs a Mac with Apple silicon.
-Unsigned leaves out the certificate and the signature, for GitHub. It shows that the app builds; without a signature there is no
sandbox and no app group, so the result is not for use.
-Store builds the universal app under the real identifiers (spec/SPEC-macOS.md, §10.15), signs it for the App Store and packs
it as artifacts/DoableStack-<version>-<build number>.pkg, for TestFlight. Such an app does not start on a Mac before Apple has
signed it again. TestFlight gets the app itself now (build/Build-Mac.ps1); this stays as the model for adding ds to it. It needs the two distribution certificates and a provisioning profile for each identifier.

.EXAMPLE
./poc/macos/Build-Poc.ps1 -Run

.EXAMPLE
./poc/macos/Build-Poc.ps1 -Runtime CoreClr -Run

.EXAMPLE
./poc/macos/Build-Poc.ps1 -Universal -Run
#>
[CmdletBinding()]
param(
	[ValidateSet('NativeAot', 'CoreClr')] [string] $Runtime = 'NativeAot',
	# Start of the signing certificate's name in the keychain.
	[string] $Identity = 'Apple Development',
	# One app for Arm64 and Intel.
	[switch] $Universal,
	[switch] $Unsigned,
	[switch] $Store,
	# For -Store. App Store Connect takes each build number of a version once.
	[string] $Version = '0.0.1',
	[string] $BuildNumber = '1',
	[string] $AppProfile,
	[string] $DsProfile,
	[switch] $Run
)

$ErrorActionPreference = 'Stop'
if( -not $IsMacOS ) { throw 'This runs only on macOS.' }
if( $Universal -and $Runtime -ne 'NativeAot' ) { throw '-Universal is for NativeAot only: that is what the app ships with.' }
if( $Store )
{
	if( $Unsigned -or $Run ) { throw '-Store builds a signed package for upload: leave out -Unsigned and -Run.' }
	if( $Version -notmatch '^\d+\.\d+\.\d+$' -or $BuildNumber -notmatch '^\d+$' ) { throw "Not a version and a build number: '$Version', '$BuildNumber'." }
	foreach( $file in $AppProfile, $DsProfile ) { if( -not $file -or -not (Test-Path $file) ) { throw "-Store needs -AppProfile and -DsProfile. Not found: '$file'." } }
	$Universal = $true
	if( -not $PSBoundParameters.ContainsKey('Identity') ) { $Identity = 'Apple Distribution' }
}
if( $Unsigned -and $Run ) { throw '-Unsigned builds an app that cannot be tested: leave out -Run.' }
if( $Universal -and (uname -m) -ne 'arm64' ) { throw '-Universal needs a Mac with Apple silicon, and a PowerShell that does not run under Rosetta.' }

function Invoke-Tool([string] $What, [scriptblock] $Command)
{
	& $Command
	if( $LASTEXITCODE ) { throw "$What failed (exit code $LASTEXITCODE)." }
}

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
}

$root = (Resolve-Path "$PSScriptRoot/../..").Path
# A dotnet command sees only the SDKs in its own folder, so Homebrew's .NET 11, when it comes first on the PATH, does not
# find the .NET 10 that global.json asks for. Microsoft's installer uses this folder. It stays first in this PowerShell window.
# A dotnet that does find .NET 10 is left alone: on GitHub it is elsewhere, with the macOS workload.
$microsoft = '/usr/local/share/dotnet'
if( "$(dotnet --version 2>$null)" -notmatch '^10\.' -and (Test-Path "$microsoft/dotnet") ) { $env:PATH = "${microsoft}:$env:PATH"; $env:DOTNET_ROOT = $microsoft }
$sdk = dotnet --version # looks for global.json from the current folder up, as the builds below do
if( $LASTEXITCODE -or "$sdk" -notmatch '^10\.' )
{
	throw "This needs the .NET 10 SDK, but $((Get-Command dotnet).Source) gives '$sdk'. Run the script from the repository, and see DEVELOPMENT.md, 'Developing on macOS'."
}
# On the Mac's own disk, also when the repository is on a network share: codesign refuses a bundle on SMB, which keeps
# Finder information beside every file ("resource fork, Finder information, or similar detritus not allowed").
$name = $Store ? 'Store' : $Universal ? "$Runtime-universal" : $Runtime
$out = "$HOME/Library/Caches/DoableStackPoc/$name"
$app = "$out/DoableStackPoc.app"
$rids = @($Universal ? @('osx-arm64', 'osx-x64') : ((uname -m) -eq 'arm64' ? 'osx-arm64' : 'osx-x64'))

# The team id is the certificate's OU. The code in brackets after the certificate's name is something else.
$team = 'UNSIGNED00'
if( -not $Unsigned )
{
	$pem = security find-certificate -c $Identity -p
	if( $LASTEXITCODE ) { throw "No '$Identity' certificate. $($Store ? 'DEVELOPMENT.md, "Uploading to TestFlight".' : 'Xcode -> Settings -> Accounts -> Manage Certificates -> + -> Apple Development.')" }
	$subject = $pem | openssl x509 -noout -subject
	if( "$subject" -notmatch 'OU\s*=\s*([A-Z0-9]{10})' ) { throw "No team id in the certificate: $subject" }
	$team = $Matches[1]
}
$group = "$team.dspoc" # short, because the socket's whole path must fit in 103 bytes

if( Test-Path $out ) { Remove-Item $out -Recurse -Force }
New-Item $out -ItemType Directory | Out-Null

$aot = $Runtime -eq 'NativeAot' ? 'true' : 'false'
# The compiled program must be built under the repository: with the output outside the project folder, the macOS 26.5 workload
# (Intel, Native AOT) joins the project folder and the output path into one garbled path, and strip cannot find the program.
# The copy below, and the signing, happen on the Mac's own disk as before.
$bin = "$root/artifacts/pocbin/$name"
if( Test-Path $bin ) { Remove-Item $bin -Recurse -Force }
$id = $Store ? 'com.hqcodeshop.doablestack' : 'com.doablestack.poc'
$identityArgs = $Store ? @("-p:ApplicationId=$id", '-p:ApplicationTitle=DoableStack', "-p:ApplicationDisplayVersion=$Version", "-p:ApplicationVersion=$BuildNumber") : @()
foreach( $rid in $rids )
{
	Invoke-Tool "Building the app for $rid" { dotnet publish "$PSScriptRoot/App" -c Release -r $rid "-p:PublishAot=$aot" "-p:BaseOutputPath=$bin/$rid/" @identityArgs }
	# The bundle is named after ApplicationTitle, with a space; the copy gets a name without one.
	$built = Get-ChildItem "$bin/$rid" -Recurse -Directory -Filter '*.app' | Select-Object -First 1
	if( -not $built ) { throw "No .app under $bin/$rid." }
	Invoke-Tool 'Copying the app' { ditto $built.FullName "$out/$rid/DoableStackPoc.app" }
	Invoke-Tool "Building ds for $rid" { dotnet publish "$PSScriptRoot/Ds" -c Release -r $rid -o "$out/$rid/ds" }
}
if( $Universal ) { Merge-Intel "$out/osx-arm64/DoableStackPoc.app" "$out/osx-x64/DoableStackPoc.app" }
Invoke-Tool 'Copying the app' { ditto "$out/$($rids[0])/DoableStackPoc.app" $app }

# ds is an app bundle of its own: a sandboxed program needs an Info.plist with a bundle identifier.
$ds = "$app/Contents/Helpers/ds.app"
New-Item "$ds/Contents/MacOS" -ItemType Directory -Force | Out-Null
$parts = $rids | ForEach-Object { "$out/$_/ds/ds" }
if( $Universal ) { Invoke-Tool 'Merging ds' { lipo -create $parts -output "$ds/Contents/MacOS/ds" } }
else { Copy-Item $parts "$ds/Contents/MacOS/ds" }
Invoke-Tool 'Making ds executable' { chmod 755 "$ds/Contents/MacOS/ds" }
Copy-Item "$PSScriptRoot/Ds/Info.plist" "$ds/Contents/Info.plist"

foreach( $bundle in $app, $ds )
{
	Invoke-Tool 'Info.plist to XML' { plutil -convert xml1 "$bundle/Contents/Info.plist" }
	Invoke-Tool 'Adding the app group' { /usr/libexec/PlistBuddy -c "Add :DoableStackGroup string $group" "$bundle/Contents/Info.plist" }
}

if( $Store )
{
	$plist = { param($bundle, $entry) Invoke-Tool "Info.plist: $entry" { /usr/libexec/PlistBuddy -c $entry "$bundle/Contents/Info.plist" } }
	& $plist $ds "Set :CFBundleIdentifier $id.ds"
	& $plist $ds "Set :CFBundleShortVersionString $Version"
	& $plist $ds "Set :CFBundleVersion $BuildNumber"
	& $plist $ds 'Add :CFBundleSupportedPlatforms array'
	& $plist $ds 'Add :CFBundleSupportedPlatforms:0 string MacOSX'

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
	& $plist $app 'Add :CFBundleIconFile string AppIcon'

	# TestFlight, unlike the App Store itself, always wants a profile (Apple TN3125). A downloaded file carries a quarantine
	# mark, which the App Store refuses.
	Copy-Item $AppProfile "$app/Contents/embedded.provisionprofile"
	Copy-Item $DsProfile "$ds/Contents/embedded.provisionprofile"
	Invoke-Tool 'Removing quarantine marks' { xattr -cr $app }
}

function New-Entitlements([string] $Path, [string[]] $Keys, [string] $BundleId)
{
	# These two tie the signature to the provisioning profile; without a profile macOS would not start the app.
	$profileKeys = $Store ? "`n`t<key>com.apple.application-identifier</key>`n`t<string>$team.$BundleId</string>`n`t<key>com.apple.developer.team-identifier</key>`n`t<string>$team</string>" : ''
	$flags = $Keys | ForEach-Object { "`t<key>com.apple.security.$_</key>`n`t<true/>" }
	@"
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
$($flags -join "`n")$profileKeys
	<key>com.apple.security.application-groups</key>
	<array><string>$group</string></array>
</dict>
</plist>
"@ | Set-Content $Path
}

$appKeys = @('app-sandbox', 'files.user-selected.read-write', 'files.bookmarks.app-scope')
if( $Runtime -eq 'CoreClr' ) { $appKeys += 'cs.allow-jit' }
New-Entitlements "$out/app.entitlements" $appKeys $id
New-Entitlements "$out/ds.entitlements" @('app-sandbox') "$id.ds" # always Native AOT, so no JIT

if( -not $Unsigned )
{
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
}

if( $Universal )
{
	# One file for one processor only would start on this Mac and fail on the other.
	foreach( $file in Get-ChildItem "$app/Contents" -Recurse -File )
	{
		$archs = @(Get-Archs $file.FullName)
		if( $archs -and ($archs -notcontains 'arm64' -or $archs -notcontains 'x86_64') ) { throw "$($file.FullName) is only for $archs." }
	}
}

if( $Store )
{
	# Apple calls the certificate "Mac Installer Distribution" and names it "3rd Party Mac Developer Installer" in the keychain.
	$pkg = "$root/artifacts/DoableStack-$Version-$BuildNumber.pkg"
	Invoke-Tool 'Packing for the App Store' { productbuild --component $app /Applications --sign '3rd Party Mac Developer Installer' $pkg }
	Invoke-Tool 'Checking the package' { pkgutil --check-signature $pkg }
	Write-Host "`nPacked: $pkg"
}
elseif( $Universal )
{
	# A zip, because a bundle copied over a network share can lose its signature.
	$zip = "$root/artifacts/DoableStackPoc-universal$($Unsigned ? '-unsigned' : '').zip"
	Invoke-Tool 'Packing the app' { ditto -c -k --keepParent $app $zip }
	Write-Host "`nPacked: $zip"
}

Write-Host "`nBuilt $app ($($rids -join ', '))"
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
