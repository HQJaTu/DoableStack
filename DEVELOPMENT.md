# Developing DoableStack

The short version for people working on the code. The full picture is in [CLAUDE.md](CLAUDE.md) (code layout, coding rules), [spec/SPEC.md](spec/SPEC.md) (the specification and decision log) and [spec/TODO.md](spec/TODO.md) (current state).

## Build and test

You need Windows and the .NET 10 SDK. In PowerShell, from the repository root:

```powershell
dotnet test
dotnet run --project src/DoableStack.App -- --replace
```

`--replace` takes over from a running DoableStack, including an installed one. To build the MSI: `./build/Build-Msi.ps1 -Version 1.2.3`; for the Store package, see [Developing the MSIX package](#developing-the-msix-package). Package sources come from `NuGet.config` (nuget.org only).

## Developing the MSIX package

The Microsoft Store gets an MSIX package, which the Store signs. The MSI stays for downloads from GitHub. The manifest is `src/DoableStack.Package/AppxManifest.xml`, and `build/Build-Msix.ps1` builds the package. Instead of the MSI's Run entry and PATH entry, the package has a startup task and an execution alias for `ds.exe`.

There are two ways to try the package on a computer. **Register the package folder**: quick, and no Windows SDK or certificate needed. Or **install a signed .msix**: closest to the Store. Uninstall the MSI version first. Two installed copies fight over the hotkeys and over `ds`.

### 1. Turn on Developer Mode, once per computer

Either use Settings → System → For developers (Windows 10: Update & Security → For developers) → **Developer Mode** → On, or set the two registry values that switch sets. Run this in a PowerShell window started with **Run as administrator**:

```powershell
$u = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock'
$p = @{ Path = $u; PropertyType = 'DWord'; Value = 1; Force = $true }
New-ItemProperty @p -Name AllowDevelopmentWithoutDevLicense
New-ItemProperty @p -Name AllowAllTrustedApps
```

Both values are needed (tested 2026-12-21). Switching Developer Mode off in Settings sets `AllowDevelopmentWithoutDevLicense` to 0 and removes `AllowAllTrustedApps`. Without Developer Mode, registering fails with `0x80073CFF` ("you need either a Windows developer license or a sideloading-enabled system").

### 2. In every new PowerShell 7 window

The `Appx` module only loads in Windows PowerShell 5.1. In PowerShell 7 it fails with "Operation is not supported on this platform (0x80131539)". PowerShell 7 can load it through Windows PowerShell; the warning about a compatibility session is expected. The import lasts only for that window.

```powershell
Import-Module Appx -UseWindowsPowerShell
```

### 3a. Register the package folder

Build only the folder, copy it to a local disk, and register it. Windows may refuse to register a package from a network drive. The app runs from the folder you register, so leave the folder alone while the package is installed.

```powershell
./build/Build-Msix.ps1 -Version 0.2.0 -LayoutOnly
$dir = "$env:TEMP\DoableStack-msix"
Remove-Item $dir -Recurse -Force -EA SilentlyContinue
Copy-Item .\artifacts\msix $dir -Recurse
Add-AppxPackage -Register "$dir\AppxManifest.xml"
```

Registering prints nothing when it succeeds. Start DoableStack from the Start menu, and check `ds stack` and `claude mcp list`.

### 3b. Or install a signed .msix

This needs the Windows SDK, for `makeappx.exe` and `signtool.exe`: in the Visual Studio Installer, Modify → Individual components → **Windows 11 SDK**. It also needs a test certificate whose subject is the package's publisher, `CN=DoableStack`. Make the certificate once, in a normal window:

```powershell
$n = @{ Type = 'CodeSigningCert'; Subject = 'CN=DoableStack' }
$c = New-SelfSignedCertificate @n -CertStoreLocation Cert:\CurrentUser\My
Export-Certificate -Cert $c -FilePath "$env:TEMP\ds-test.cer"
```

Then trust it, in a PowerShell window started with **Run as administrator**:

```powershell
$tp = 'Cert:\LocalMachine\TrustedPeople'
Import-Certificate "$env:TEMP\ds-test.cer" -CertStoreLocation $tp
```

Build, sign and install, in a normal window:

```powershell
$c = (Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert)[0]
$v = @{ Version = '0.2.0'; SigningThumbprint = $c.Thumbprint }
$msix = ./build/Build-Msix.ps1 @v | Select-Object -Last 1
Add-AppxPackage $msix
```

### Removing a test install

The test package's identity is `DoableStackTest`, so a test install never collides with the Store's. Remove it before installing a new build:

```powershell
$pk = Get-AppxPackage DoableStackTest
Remove-AppxPackage $pk.PackageFullName
```

`Get-AppxPackage DoableStackTest | Remove-AppxPackage` does not work through the compatibility session. Pass the full name, as above.

**If nothing in the package starts**, with "The file cannot be accessed by the system" from `ds` and no tray icon from the Start menu, Windows may have kept broken state from a failed install of that identity. That happened after a registration that failed because Developer Mode was off. Build with another name, for example `-IdentityName DoableStackTest2`.

### 4. Build the .msix for the Store

The easy way is GitHub: Actions → **Store MSIX** → Run workflow, with the release tag (`v1.2.3`). It builds the package from that tag and keeps `DoableStack-1.2.3.msix` as the run's artifact (download it, unzip it, upload the `.msix`). It takes the identity from three repository variables, under Settings → Secrets and variables → Actions → **Variables**: `MSIX_IDENTITY_NAME`, `MSIX_PUBLISHER` and `MSIX_PUBLISHER_DISPLAY_NAME`. They are variables rather than secrets, because every installed package shows them.

The values come from Partner Center → DoableStack → Product identity, and the upload is refused unless they match exactly. To build the package on your own computer instead, leave out the signing and give the same values:

```powershell
$id = @{ IdentityName = '<Package/Identity/Name>'; Publisher = '<CN=...>' }
./build/Build-Msix.ps1 -Version 0.2.0 @id -PublisherDisplayName '<PublisherDisplayName>'
```

The result is `artifacts\DoableStack-0.2.0.msix`, not signed. Partner Center signs it when you upload it.

## Developing on macOS

[spec/SPEC-macOS.md](spec/SPEC-macOS.md) has the plan of the macOS port. The app is `src/DoableStack.Mac`: after the setup below, `./build/Build-Mac.ps1 -Run` builds and starts it. This development build opens only a folder with "poc" or "test" in its name, so it cannot reach your real stack. `poc/macos/` is the prototype before it. The script prints the path of `ds`, which is inside the app; [claude-code/README.md](claude-code/README.md#on-a-mac) says how to use it. The development build and the one from TestFlight each have their own `ds`, which reaches only its own app. The Windows app does not build on a Mac.

### 1. Set up the Mac, once

These first commands go in Terminal, because PowerShell is not there yet.

1. **Check the system:** `sw_vers -productVersion` and `uname -m`. You need macOS 26.6 or later and `arm64`, because Xcode 27 needs both. An Intel Mac can build and run the prototype too, with Xcode 26 and another workload (step 4).
2. **Xcode 27.3** from the App Store. Open it once and accept the licence, then:

   ```sh
   sudo xcode-select --switch /Applications/Xcode.app
   sudo xcodebuild -runFirstLaunch
   xcodebuild -version
   ```

3. **.NET 10 SDK**, the Arm64 installer from <https://dotnet.microsoft.com/download/dotnet/10.0>. Open a new Terminal window afterwards. Take 10.0.405 or a later 10.0.4xx. `global.json` keeps the repository on .NET 10, so a newer .NET beside it does no harm, but a `dotnet` command sees only the SDKs in its own folder. If Homebrew's comes first on the PATH, it does not find .NET 10, and installing .NET 10 again does not help. `dotnet --version` in the repository must say 10.0.4xx; if not, put Microsoft's first, in PowerShell:

   ```powershell
   $env:PATH = "/usr/local/share/dotnet:$env:PATH"
   $env:DOTNET_ROOT = "/usr/local/share/dotnet"
   ```

   That is for the open window only. `Build-Poc.ps1` does it by itself.
4. **The macOS workload**, the version that belongs to Xcode 27.3:

   ```sh
   sudo dotnet workload install macos --version 10.0.405.2
   ```

   On an Intel Mac, with the x64 SDK: `--version 10.0.301.1` for Xcode 26.5, `10.0.401` for Xcode 26.6.

   Xcode and the workload must match. If the build says it needs another Xcode, install that one, or the workload for yours ([list](https://github.com/dotnet/macios/releases)). Turn off automatic updates of Xcode in the App Store's settings.
5. **PowerShell 7**, as a .NET tool:

   ```sh
   dotnet tool install --global PowerShell --version 7.6.11
   ~/.dotnet/tools/pwsh
   ```

6. **A signing certificate:** Xcode → Settings → Accounts → add your Apple Account → *Manage Certificates* → **+** → *Apple Development*. A free account is enough here. Check it with `security find-identity -v -p codesigning`.
7. **OneDrive**, signed in, with an empty folder for tests called `DoableStack-poc`. **Never use the real `Apps/DoableStack` folder**; the prototype refuses a folder without "poc" in its name.

8. **The repository** can be a clone on the Mac's own disk or on an SMB share that other computers use too; `Build-Poc.ps1` signs the app on the local disk either way. On a share, two things to know:
   - SMB keeps no symbolic links, so Git shows `website/privacy` as changed (`T`, a type change). Never commit that change.
   - The Mac can see old file sizes there; once this made Git report a damaged repository that was not. If it happens, unmount and mount the share again before repairing anything.

### 2. Build and run the prototype

In PowerShell (`pwsh`), from the repository root:

```powershell
dotnet test tests/DoableStack.Core.Tests
dotnet publish poc/macos/AotCheck -r osx-arm64 -o artifacts/aotcheck
./artifacts/aotcheck/DoableStack.Poc.AotCheck
./poc/macos/Build-Poc.ps1 -Run
./poc/macos/Build-Poc.ps1 -Runtime CoreClr -Run
```

On a network share, give `dotnet test` and `dotnet publish` `--artifacts-path ~/Library/Caches/DoableStackBuild`: the `bin` and `obj` folders there are shared with the other computers' builds, and the test run aborted on them.

The last line builds the same app with the ordinary .NET runtime, which was reported to abort in the sandbox; on macOS 27.3 it runs (SPEC-macOS §8.1). The app ships with Native AOT. Quit the first app before it (right-click **DS** in the menu bar → Quit).

### 3. What to test

The app's window lists what it finds, `OK` or `FAIL`; **Copy report** copies it. Run the `NativeAot` build again and try:

| | Do this | Expected |
|---|---|---|
| 1 | Start it | `Sandboxed as com.doablestack.poc`, `AppKit started` |
| 2 | Left-click and right-click **DS** | The window toggles; the menu opens |
| 3 | Put the cursor in TextEdit, press `⌃⌥⌘N`, type, press Enter, go on typing | The task is added, and the typing goes on in TextEdit without a click. Also with a full-screen app |
| 4 | `⌘V` in the New task box | Pastes |
| 5 | *Choose test folder…*: a `DoableStack-poc` folder in iCloud Drive or OneDrive (not inside `Apps`) | `Shared storage opened`; an ops file appears in the folder on the web |
| 6 | Quit and start again | `Remembered folder opened without asking`, and the tasks are back |
| 7 | Add a small file to the test folder on another device or on the web | `Changed file`, **with** a file event. Note how long it took |
| 8 | `ds`, with the path the script printed: `& $ds add "From ds"`, then `& $ds stack` | The task is in the window. No permission prompt |
| 9 | Quit the app, `& $ds add "Spooled"`, start it | `1 task(s) taken from the spool` |
| 10 | `New-Item -ItemType SymbolicLink -Path ~/ds-poc -Target $ds`, then `~/ds-poc stack` | Works through a link too |
| 11 | `claude mcp add doablestack-poc -- $ds mcp`, then ask Claude Code what is on the stack | It reads the prototype's stack. Afterwards: `claude mcp remove doablestack-poc` |

For 8 to 11, first: `$ds = "$HOME/Library/Caches/DoableStackPoc/NativeAot/DoableStackPoc.app/Contents/Helpers/ds.app/Contents/MacOS/ds"`. The script builds the app there, on the Mac's own disk, because `codesign` refuses a bundle on a network share.

### 4. Uploading to TestFlight

The workflow *TestFlight* (Actions → TestFlight → *Run workflow*) builds the app from a tag, such as `v0.2.5`, signs it and uploads it with the tag's version. The tag must have `build/Build-Mac.ps1` with `-Store`; older ones fail. Before you tag a change to that script, try `./build/Build-Mac.ps1 -Universal -Run` on a Mac with Apple silicon: the same merged app, signed for development. The app from TestFlight takes the same shortcuts as the development build, so quit one before you start the other.

The workflow gets its secrets from the environment `app-store` (Settings → Environments), where every run waits for your approval:

| Secret | What it is |
|---|---|
| `MACOS_CERTIFICATES_P12` | The *Apple Distribution* and *Mac Installer Distribution* certificates with their private keys, in one `.p12` file, as base64 |
| `MACOS_CERTIFICATES_PASSWORD` | The password of that file |
| `MACOS_APP_PROFILE` | The *Mac App Store Connect* provisioning profile for `com.hqcodeshop.doablestack`, as base64 |
| `MACOS_DS_PROFILE` | The same for `com.hqcodeshop.doablestack.ds` |
| `ASC_KEY` | The App Store Connect API key, the text of the `.p8` file |
| `ASC_KEY_ID`, `ASC_ISSUER_ID` | The key's id, and the issuer id shown above the list of keys |

Make both profiles with the *Apple Distribution* certificate that is in the `.p12` file. The download must end in `.provisionprofile`: a `.mobileprovision` file is an iOS profile, made with *App Store Connect* instead of *Mac App Store Connect*. The certificates and profiles last one year; make new ones and replace the secrets before that. Never keep the files in the repository, on the network share or in a cloud folder.

## Making a change

1. Work on a branch. `main` is protected: nobody pushes to it directly, admins included.
2. Open a pull request to `main`. CI runs the tests, builds a test MSI (`0.0.<run number>`, kept as the run's artifact) and runs a [SonarQube Cloud](https://sonarcloud.io/project/overview?id=HQJaTu_DoableStack) analysis, which comments on the pull request. Its quality gate (*SonarCloud Code Analysis*) must pass before the merge, like the other checks: no new bugs or vulnerabilities, and tests covering at least 80% of the lines you change.
3. Add labels before merging:
   - **What kind of change**, for the release notes: `enhancement`, `bug` or `documentation`.
   - **Which version**, if not the next patch: see the table below.
4. Squash-merge when the checks pass. The only merge method is squash; the branch is deleted.

## Contributing

DoableStack is under the GNU GPL version 3 with an [App Store permission](LICENSE-APP-STORE.md). By contributing you agree that:

- **You may contribute it.** You wrote it, or it is under a licence that allows this, and nobody else, such as an employer, has rights that prevent it.
- **It gets the same licence:** the GNU GPL version 3 *with* the App Store permission. You keep your copyright.
- **You say so in each commit**, unless you are the project's owner, with a `Signed-off-by` line (`git commit -s`). It stands for the points above and the [Developer Certificate of Origin](https://developercertificate.org/).

A pull request from anyone but the project's owner is not merged without the sign-off: one contribution without the App Store permission would stop the app from being published there. A new library must have a licence that allows it too (MIT, BSD or Apache 2.0; not the GPL).

## Versions and tags

Every merge to `main` gets a version tag automatically. The pull request's labels pick it:

| Label | Tag after `v0.1.4` |
|---|---|
| `major-release` | `v1.0.0` |
| `minor-release` | `v0.2.0` |
| `no-tag` | none; the change ships with the next tagged merge |
| none of these | `v0.1.5` |

Use at most one of them; a pull request with two cannot be merged. Use `no-tag` for changes not worth a version of their own, like workflow or doc changes. Versions only go up: the installer replaces only a lower version.

## Releasing

A tag is not a release. To release, on GitHub:

1. **Draft a new release** and pick a tag, usually the newest. Releasing a later tag includes every merge since the previous release.
2. Title it `DoableStack X.Y.Z`. Generate the notes, then write a short summary above them: *Highlights* (the main change for users, with any setup command), *Also in this release*, and an *Upgrading* line. [DoableStack 0.1.3](https://github.com/HQJaTu/DoableStack/releases/tag/v0.1.3) is the example.
3. Tick **Set as the latest release** and **Publish**.

A few minutes later the Release workflow has built the MSI from the tag, after running the tests, and attached `DoableStack-X.Y.Z.msi`. If that fails, fix the cause and run the *Release* workflow by hand with the tag.
