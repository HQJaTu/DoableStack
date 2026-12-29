# Functions that merge a macOS app's Arm64 and Intel builds into one. Build-Mac.ps1 and the prototype's Build-Poc.ps1 load this
# file; both have the Invoke-Tool it uses.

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
