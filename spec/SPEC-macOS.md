# DoableStack for macOS: port specification

**Status: draft, 2026-12-29.** The prototype passes its tests on an Apple silicon and an Intel Mac (§8.1); the app itself (`src/DoableStack.Mac`) has its first version: menu bar icon, panel, New task and the shared folder, and since then every feature the Windows app has. It passes its tests on both, also as TestFlight delivers it (§8.2). The UI is AppKit from C# (option B, §4.2). TestFlight accepted it, and that build passes too, so the prototype stage (P1) is done. The shared code (P0) is done too. Next is daily use (P2), for which the app opens any folder since 2026-12-31 (§10.23).

`SPEC.md` stays the source of truth for what DoableStack *does*: the stack, the limit of 3, Undo, the op log, `ds`. This document covers only what is *different on macOS*, and section numbers with "SPEC" in front point there. Decisions about the port are logged in §10 here, with the same rules as SPEC §10.

Facts are marked where they matter: **[measured]** was run in this repository, **[verify]** is expected but must be tried on a Mac before anything depends on it.

## 1. Goal and scope

A Mac is one more device on the same stack: the same OneDrive folder, the same op-log format, live updates in both directions, and the same `ds` and `/ds-*` commands for Claude Code. **It is published in the Mac App Store** (decided 2026-12-23), so it must work inside Apple's App Sandbox from the first prototype.

**First version (parity with Windows M1):** menu bar icon, New task popup, stack panel, global shortcuts, Settings, light and dark, shared storage and compaction, `ds` and `ds mcp`, start at login.

**Not in scope:** iPhone and iPad, features Windows does not have, replacing the WPF app, any change to the file format.

**Rules that hold here too:** rules live in `DoableStack.Core`; a device writes only its own op files; only https links open; every action has a key; focus is never stolen.

## 2. What the existing code gives us

Measured 2026-12-23 on Linux, on a scratch copy retargeted from `net10.0` / `net10.0-windows` to `net8.0` (the only SDK on that computer). Linux is not macOS, but .NET treats both as Unix, so this finds most portability faults.

| Project | Lines | Result | On macOS |
|---|---|---|---|
| `DoableStack.Core` | ~800 | 139 of 139 tests pass **[measured]** | As it is |
| `DoableStack.Infrastructure` | ~1,700 | Compiles; 164 of 166 tests pass **[measured]** | Small changes (§2.1) |
| `DoableStack.Cli` (`ds`, `ds mcp`) | ~220 | Compiles **[measured]** | Retarget to `net10.0`; test over the socket |
| `DoableStack.App` (WPF) | ~1,500 | Windows only | A new shell (§4) |
| Installer, Package | | Windows only | New packaging (§6) |

So the port is mostly **one new UI shell of about the size of the WPF one**, plus packaging. Rewriting Core and Infrastructure in another language would mean re-implementing the merge rules, where a small difference corrupts a shared stack.

### 2.1 Changes needed in shared code

These can be made and tested on Windows first, before anyone has a Mac. **Items 1 to 3 were done on 2026-12-28**; 4 to 6 wait for the code that needs them.

1. **Retarget `Infrastructure`, `Cli` and the Infrastructure tests to `net10.0`.** The Windows-only calls stay in the same project behind `OperatingSystem.IsWindows()` and `[SupportedOSPlatform("windows")]`; the compiler (CA1416) then reports any that leak. They are `WindowsOneDriveSource`, `Themes.SystemAppsAreLight` and `WaitForPipeDrain`.
2. **`SafeName` depended on the operating system** (failing test 1). It used `Path.GetInvalidFileNameChars()`, which on Unix allows `:`, `\`, `?` and others. A Mac could then create a device folder that Windows and OneDrive refuse. Use the fixed Windows set everywhere; existing Windows folder names do not change. **Done:** `DeviceFolder.SafeName` has the set.
3. **`WindowsOneDriveSource` crashes off Windows** (failing test 2): `Registry.CurrentUser` is null there. On the Mac no detection takes its place: the user picks the folder (§5.1). **Done:** the class is marked as Windows only, and its test is skipped elsewhere.
4. **The pipe name.** .NET implements named pipes as Unix sockets, by default in the temporary folder that `TMPDIR` names. A `ds` started with another `TMPDIR` (a sandboxed Claude Code shell, for example) would look in the wrong place and spool instead. Use an absolute socket path, which .NET accepts as a pipe name on Unix. Under the sandbox it must be in the **app group container**, the one place the app and `ds` share (§5.5). macOS limits the path to about 104 bytes, and `~/Library/Group Containers/<group>/` uses much of that, so keep the group and file names short.
5. **Single instance and `--replace`.** A named `EventWaitHandle` does not exist outside Windows. The Mac shell uses `NSRunningApplication` to find and quit the running copy.
6. **Words.** "This PC", "tray", `Win+Alt+Q` and similar in shared messages must come from the shell.

`FileSystemWatcher` and `Environment.SpecialFolder.LocalApplicationData` (`~/Library/Application Support`) work on macOS. The 60 s poll already covers missed file events. The tests' pipe names had to become shorter: a Mac's temporary folder and the old names together were longer than a socket path may be.

### 2.2 Native AOT

Measured 2026-12-23 on Linux with `poc/macos/AotCheck`, a real Native AOT build of the shared code: the op log, merge, snapshot, compaction, spool and socket **fail as they are and pass with generated JSON code** **[measured]**. Reflection-based JSON cannot build its converters there. The prototype added the generated code from outside. **Since 2026-12-28 it is in Infrastructure** (`JsonTypes.cs`), for Windows too, with `SettingsStore`. The files did not change: `FileFormatTests` has their exact text and was written against the old code first. The prototype builds with reflection-based JSON turned off, so a type that is missing from the generated code fails at once. A new type that is written to a file must be added there.

**On a real Mac** (Intel, macOS 26.7.5, .NET SDK 10.0.405, 2026-12-23): 139 of 139 Core tests pass, and every `AotCheck` test passes in a Native AOT build for `osx-x64` **[measured]**.

**On Apple Silicon** (M1, macOS 27.3.1, Xcode 27.3, .NET SDK 10.0.405 arm64, workload `macos` 27.3.10074, 2026-12-23): the same, in a Native AOT build for `osx-arm64` **[measured]**. The sandboxed app is in §8.1.

## 3. Prerequisites for a macOS build

### 3.1 What each option needs

Options are described in §4.

| | A: Avalonia | B: .NET + AppKit | C: Swift/Obj-C + C# library | D: Swift/Obj-C + C# helper | E: full rewrite |
|---|---|---|---|---|---|
| macOS to build on (a GitHub runner will do, §3.6) | No | **Yes** | **Yes** | **Yes** | **Yes** |
| A real Mac to try the app on | **Yes** | **Yes** | **Yes** | **Yes** | **Yes** |
| .NET 10 SDK | Yes | Yes | Yes | Yes | No |
| .NET `macos` workload | No | **Yes** | No | No | No |
| Command Line Tools | Yes, to sign | (in Xcode) | (in Xcode) | (in Xcode) | (in Xcode) |
| Full Xcode | No | **Yes, exact version** | **Yes** | **Yes** | **Yes** |
| Native AOT for the App Store build | Yes | Yes | Yes | No | No |
| Swift or Objective-C code | A little, or P/Invoke | None | The whole UI | The whole UI | Everything |

### 3.2 Hardware and operating system

- [ ] **A Mac with Apple silicon.** Xcode 27 no longer runs on Intel Macs (third-party sources). 16 GB memory and 50 GB of free disk are comfortable (a recommendation, not a stated minimum). It builds the release for both processors.
- [ ] **An Intel Mac with macOS 26**, to test every release on (§10, item 5). It can also build the prototype, with Xcode 26 (`DEVELOPMENT.md`).
- [ ] **macOS 26.6 (Tahoe) or later**, which Xcode 27 to 27.3 require ([Apple](https://developer.apple.com/support/xcode/)).
- [ ] Administrator rights on that Mac, for Xcode and its licence.
- [ ] A **second Mac or a clean user account** for testing installs: Gatekeeper and permission prompts behave differently where the app was built.
- [ ] **OneDrive for Mac**, signed in to the same account as the Windows computer. Ideally one test with a work account and one with a personal account.

A virtual or rented Mac can build and sign, but is poor for testing shortcuts, focus and the menu bar.

### 3.3 Development tools

- [ ] **.NET 10 SDK, Arm64 installer** ([Microsoft](https://learn.microsoft.com/en-us/dotnet/core/install/macos)). .NET 11 exists, but it is a short-term release and the repository targets .NET 10 (LTS).
- [ ] **Git 2.29 or later**: this repository uses SHA-256 object ids. Whether Xcode's own source control panel and other Git clients can open it is **[verify]**; command-line Git is the fallback.
- [ ] **Xcode** (options B to E). Open it once, or run `sudo xcodebuild -runFirstLaunch`, to accept the licence and install components. Option A needs only `xcode-select --install`.
- [ ] **Option B only:** `sudo dotnet workload install macos`. **The workload demands a matching Xcode**: the newest one (27.3.10074, 18 Dec 2026) requires Xcode 27.3 ([release notes](https://github.com/dotnet/macios/releases/tag/dotnet-10.0.1xx-xcode27.3-10074)). Pin both, and turn off Xcode's automatic updates.
- [ ] **An editor:** VS Code with C# Dev Kit, or JetBrains Rider. Visual Studio for Mac is discontinued.
- [ ] **PowerShell 7**, if the build scripts stay in PowerShell as on Windows (recommended: one script language).
- [ ] **Claude Code** on the Mac, to test `ds mcp` and `/ds-*`.

Check the computer (these lines work in PowerShell and zsh):

```
sw_vers -productVersion
uname -m
xcodebuild -version
dotnet --info
dotnet workload list
git --version
```

### 3.4 Apple accounts, certificates and signing

| Purpose | Needs | Cost |
|---|---|---|
| Run on your own Mac while developing | A free Apple Account and an *Apple Development* certificate | Free |
| **Mac App Store (the goal)** | Apple Developer Program, distribution and installer certificates, a provisioning profile, App Sandbox, review | [99 USD a year](https://developer.apple.com/programs/whats-included/) |
| Also give it out outside the App Store (optional) | *Developer ID Application* certificate, notarization | Included |

- [x] The **bundle identifier** is `com.hqcodeshop.doablestack`, and `com.hqcodeshop.doablestack.ds` for `ds` (§10.15). They must not change later: macOS ties permissions and settings to them, and App Store Connect keeps the app's after the first upload. The prototype keeps its own, `com.doablestack.poc`.
- [ ] **Sign development builds with a real certificate, not ad hoc.** macOS remembers permissions by signature, so an ad hoc build can lose them on every rebuild.
- [ ] Enrol as an individual or as an organisation. Individual enrolment shows your legal name as the developer; an organisation needs a D-U-N-S number.
- [ ] **For the App Store:** an app record in App Store Connect with the name *DoableStack* (reserve it early), the bundle identifier, the SKU `doablestack-macos` (§10.15), the privacy policy's address, App Privacy answers, screenshots, and the EU trader declaration. A trader's contact details are shown publicly in the EU. The **app group** needs no registration on macOS when its name starts with the team id ([Apple](https://developer.apple.com/documentation/xcode/configuring-app-groups)), as the prototype's does.
- [ ] **Entitlements:** `com.apple.security.app-sandbox`, `com.apple.security.files.user-selected.read-write`, `com.apple.security.files.bookmarks.app-scope`, `com.apple.security.application-groups`, and `com.apple.security.cs.allow-jit` unless the build is [Native AOT](https://learn.microsoft.com/en-us/dotnet/core/deploying/macos).
- [ ] *Only outside the App Store*, for notarization: the **hardened runtime**, a secure timestamp, every nested executable signed (including `ds` and .NET's libraries), then `notarytool` and `stapler`. A .NET app that compiles at run time also needs the `com.apple.security.cs.allow-jit` entitlement.
- [ ] Back up the signing keys. They never go in the repository or OneDrive.

### 3.5 Assets

- [ ] **App icon**: `.icns` made from `img/Logo ver3/DoableStack Logo.png` (1024 px).
- [x] **Menu bar icon**: a single-colour template image with transparency (18 pt, at 1x and 2x) in `src/DoableStack.Mac/Resources`; the large original is in `img/Mac`. The colour logo does not suit a menu bar, and macOS recolours a template image for light and dark by itself.
- [ ] Screenshots for the README and website.

### 3.6 GitHub

**GitHub Actions can do the whole macOS build**, for every option: compile, run the unit tests, sign, package and upload to App Store Connect. The runners are real macOS with Xcode and .NET installed. So no Mac is needed to *produce* the app.

What it cannot replace is a Mac to *use* the app on: shortcuts, focus, the menu bar, permission prompts and a signed-in OneDrive must be tried by a person. Developing the UI through CI alone would also mean a push and a wait for every small change.

- [x] A **macOS job in CI**: *Build macOS app* in `ci.yml`, unsigned, on `xcode-27` with Xcode 27.3 and workload 10.0.405.2. It works, but GitHub often has no Mac free: the job is then cancelled after 15 minutes without a step run, and has to be started again, sometimes several times. The shortage concerns all Arm64 Macs, not only those with Xcode 27, and GitHub plans more for January and February 2027 ([discussion](https://github.com/orgs/community/discussions/211885)). In a pinch: §10.21. The shared code therefore has a job of its own, *Test on macOS*, on `macos-15`, the oldest version the app supports: the Core and Infrastructure tests, and `AotCheck` as native code. Standard macOS runners are [free for public repositories](https://docs.github.com/en/actions/reference/runners/github-hosted-runners). Pin the label: `macos-26` had Xcode 26.6 as its default when checked, and there is a separate `xcode-27` label. For option B, runner, Xcode and workload version must be pinned together.
- [ ] Release secrets: the certificates as a password-protected `.p12`, its password, the provisioning profile, and an App Store Connect API key for the upload. Only the release workflow gets them.
- [ ] Decide when *Test on macOS* becomes a **required check** on `main`. Not before it has been stable for a while. *Build macOS app* cannot be one while its Macs are this scarce.
- [ ] SonarQube Cloud: exclude the Mac shell from coverage, as `DoableStack.App` is. Done for the prototype (`poc/**`).

### 3.7 What can be done without a Mac

Everything in §2.1 with its tests. A GitHub macOS runner (§3.6) can then prove the shared code on real macOS, and build the app itself, before any hardware is bought. The present Linux computer has only .NET SDK 8, so it needs the .NET 10 SDK to build the repository as it is.

## 4. Options for the app

Most Mac programming does happen in Xcode. New Mac code is mostly **Swift** today; Objective-C is still fully supported and calls the same AppKit classes. Wherever an option says Swift, Objective-C works too. For calling a C library it is even slightly more direct, but Swift has the better documentation, examples and future.

What the shell needs from macOS is the same in every option: `NSStatusItem` (menu bar), `NSPanel` that takes keys without activating the app, `RegisterEventHotKey` (global shortcuts), `NSRunningApplication`, `SMAppService` (start at login). These are AppKit-level APIs, so the question is how directly each option reaches them.

### A. Avalonia (C#)

A cross-platform .NET UI toolkit with its own drawing, in the same style as the WPF code.

- **For:** all C#; closest to the existing window code; could replace WPF later and give one shell for both systems. No Xcode or workload needed, and it can be [cross-compiled](https://docs.avaloniaui.net/docs/supported-platforms).
- **Against:** controls are drawn, not native. The difficult parts (status item click, non-activating panel, shortcuts, focus) still need AppKit through interop. A third-party report says its tray icon's click event never fires on macOS **[verify]**, and left-click to open the panel is our main gesture.

### B. .NET for macOS: AppKit from C# (chosen)

Microsoft's `net10.0-macos` binds the Apple frameworks to C#. It is a real AppKit app, with windows built in code, written in C#.

- **For:** native controls and behaviour; every API above is available directly (the shortcut call through P/Invoke); calls Core in the same process with no bridge; one language and one debugger; matches the "windows in code, no XAML" rule.
- **Against:** Xcode and workload versions move in lockstep, so an Xcode update can stop the build. The ordinary .NET runtime was [reported to abort in the sandbox](https://github.com/AvaloniaUI/Avalonia/issues/6529) as soon as AppKit starts. **P1 did not reproduce that**: the CoreCLR build runs sandboxed, with and without the hardened runtime, given `com.apple.security.cs.allow-jit` **[measured]** (§8.1). The app ships with **Native AOT** all the same (§10, item 10). The binding has at least one wrongly typed parameter: `NSControl.SendActionOn` takes an `NSEventType` where AppKit wants an event mask, and the wrong value compiles **[measured]**. Microsoft's App Store guide covers Mac Catalyst rather than this kind of app **[verify]**. Smaller community, so examples must be translated from Swift. Builds only on macOS (a Mac or a GitHub runner). The code is Mac-only.

### C. Swift or Objective-C app with the C# code as a native library

An Xcode app. Core and Infrastructure are compiled with Native AOT to a `.dylib` with a C interface.

- **For:** the most Mac-like result and tools (Interface Builder, SwiftUI, Instruments); one process; the merge rules stay in C#. Native AOT supports macOS on [x64 and Arm64](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/).
- **Best fit for the App Store tools:** archive, validate and upload are standard Xcode steps, and Native AOT needs no JIT entitlement.
- **Against:** a hand-made bridge. [Only simple C types cross it](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/interop), and only exports in the published project count, so state would travel as JSON with callbacks for changes. The JSON code uses reflection today and must move to source generation. Two languages, two build systems, and debugging across the boundary.

### D. Swift or Objective-C app with a C# helper process

The UI talks JSON to a background .NET process over a local socket. `ds` already works that way.

- **For:** a clean boundary, each side testable alone; no Native AOT; the protocol has a tested start in `Infrastructure/Agent`.
- **Against:** today's protocol covers `ds` verbs, not everything the panel does (Undo, drag and drop, change events), so it must grow. Two processes to start, watch, update, sandbox and sign (the App Store lets none keep running after the user quits without consent), and new failure states ("the helper is not running"). It also changes "the app is the single writer" to "the helper is".

### E. Full native rewrite

Swift for everything, including the stack rules, op log, merge and compaction.

- **For:** no .NET in the app, the smallest download, plain Xcode.
- **Against:** two implementations of the merge must agree exactly, for ever, on the same files. A disagreement damages the user's data on *all* devices. Every new rule is written twice. **Not recommended.**

**Ruled out:** .NET MAUI. On the Mac it runs through Mac Catalyst (iPad-style apps), a poor fit for a menu bar app.

### 4.1 Comparison

| | A | B | C | D | E |
|---|---|---|---|---|---|
| Reuses Core and storage | Yes | Yes | Yes, over a bridge | Yes, over a socket | **No** |
| Feels native | Fair | Good | Best | Best | Best |
| New code | Medium | Medium | Large | Large | Largest |
| Languages | C# | C# | C# + Swift/Obj-C | C# + Swift/Obj-C | Swift/Obj-C |
| Risk to shared data | Low | Low | Low | Low | **High** |
| Main risk | Interop for the core gestures | Xcode and workload lockstep | The bridge | Two processes | Diverging merge rules |

### 4.2 Decision

**B** (§10.2), on one condition: the prototype (P1 in §8) must run **sandboxed and be accepted by TestFlight** before the panel is built. Nearly everything hard in this app is AppKit behaviour, and B reaches it from C# with no bridge. If the sandbox or the upload fails, **C is the fallback**: Core and Infrastructure carry over, and only the prototype is lost.

**The condition was met on 2026-12-28** (§8.1): TestFlight accepted the build, and it passes the tests on both Macs. The fallback is no longer needed.

The alternatives, as they were weighed:

- Choose **A** instead if one shell for Windows and Mac matters more than a native feel.
- Choose **C** if you *want* to work in Xcode with Swift or Objective-C. It is the best of the native-language options, because the data rules stay shared.

## 5. macOS behaviour

### 5.1 Storage

The sandbox shuts the app out of every folder the user has not picked, so SPEC §6.2's automatic detection is not possible here.

- **First start asks for the folder**, in **iCloud Drive or OneDrive** (§10, item 11). An open dialog; macOS keeps OneDrive in `~/Library/CloudStorage/OneDrive-Personal` (`OneDrive-<organisation>` for a work account) **[measured]** and iCloud Drive in `~/Library/Mobile Documents/com~apple~CloudDocs`, and the dialog's sidebar shows both. The user picks the existing `Apps/DoableStack` folder, or any folder on a first device. When the picked folder has no stack, but `DoableStack` or `Apps/DoableStack` in it has, the app names that folder and starts no second stack. The app stores a *security-scoped bookmark*, so it asks only once: it reopened both clouds' folders after a restart without asking **[measured]**.
- **iCloud Drive** works as well as OneDrive on the Mac (§8.1) and is what Mac users expect. A stack shared with a Windows PC needs the same cloud on both: OneDrive, or iCloud for Windows, which the Windows app has not been tried with.
- **"Only on this Mac"** is the other choice, and stores the stack in the app's container.
- **macOS asks once for access to iCloud Drive**, right after the user has picked a folder there, although the pick was permission enough before. Only the app from TestFlight did this, on both Macs, not the one signed for development **[measured]**. The first access to the folder waits for the answer, so open the storage **off the UI thread**. After *Cancel*, say what is missing and offer to try again; what macOS returns then is **[verify]**, and so is whether OneDrive causes the same prompt.
- If the bookmark stops working, say so and ask again. **Never fall back silently to a local stack.**
- **Keep on this device:** the Windows file attributes do nothing here, and OneDrive's [command-line pin](https://learn.microsoft.com/en-us/sharepoint/files-on-demand-mac) is not for a sandboxed app. Ask the user to choose *Always Keep on This Device* in Finder.
- **Online-only files:** reading one may block while it downloads. Read off the UI thread.
- **File events** in a picked cloud folder arrive, for OneDrive and iCloud Drive, also for files written on another device **[measured]**. The 60 s poll stays as the fallback.
- **Settings and window positions** live in the app's container; the spool and socket in the app group container.
- **The device's name** (its folder under `devices`) is made once and kept in the app's container: the Mac's `LocalHostName` and six random characters. Never `Environment.MachineName`, as on Windows: without a fixed host name, macOS takes that from the network (`dhcp15` **[measured]**), so it can change, or later belong to another Mac, and two Macs would then write one op file. The name is kept with the Mac's *Hardware UUID*. When that differs at start, the Mac was set up from another one's backup, and it makes a name of its own; when macOS does not give it, the name stays. The UUID never leaves the Mac (§10, item 13). The sandbox lets the app read it **[measured]**.

### 5.2 Menu bar, panel and popup

- No Dock icon (`LSUIElement`). Left-click toggles the panel, right-click opens the menu.
- **Starting the app opens the panel** (SPEC §10.34), and so does opening it again from Finder or Launchpad. At login it starts quietly, unless there is no folder yet: the event that launches the app says that it is a login item. **[verify]** at a real login: only a simulated one was tried (§8.2).
- The menu bar can hide icons behind the notch or when it is full, so the shortcuts and `/exit` must be enough without it (the same rule as for the Windows tray).
- ~~New task is a **non-activating panel**: the previous app stays active, so there is no focus to give back.~~ *Superseded 2026-12-23 (§10, item 12)*: a non-activating panel took the keys, but when it closed Terminal's window did not get them back, not even after an explicit cooperative activation; BBEdit did **[measured]**.
- New task **activates the app while it is open and hides the app when it closes**; macOS then activates the previous app and gives its window the keys. It works in a normal and a full-screen window of Terminal and BBEdit, with no flicker or change of Space **[measured]**. The panel joins all Spaces and is a full-screen auxiliary, so it opens over a full-screen app.
- **Coming to the front after a click on the menu bar icon** needs `ActivateIgnoringOtherApps`, obsolete since macOS 14. macOS refuses the newer `Activate()` there: the panel was in view, but the keys still went to Terminal **[measured]**.
- **Until a stack is open the panel stays in view**, also after a click elsewhere: it is all a new user has to go by. It also stays when macOS closes its question about access to the folder. A refused folder is explained above the button.
- **The panel's highlight stays close** when its task goes away: the next listed task below, or else above. A jump to the top would let a second key in a hurry hit a task in Now.
- **A text box never opens with its text selected** (§10.19), keeps a long text on one line, and scrolls to the cursor.
- **After a question or the folder dialog the window that had the keys gets them back.** macOS gave them to the floating panel instead, also when the question came from Settings **[measured]**.
- `⌘` takes the place of `Ctrl`: `⌘Z` Undo, `⌘,` Settings, `⌘Q` Quit.
- **Pin** (SPEC §5.4): a button in the title bar, and an entry in the right-click menu. It has no key, as on Windows (`P` is reserved for *Place…*). A pinned panel does not hide with the app (`CanHide`), because the app hides itself to give the keys back; macOS then still activates the previous app **[measured]**. It also stays on top of a full-screen app, which the user wants. New task gives them to the panel only when it was opened from there.
- **Menu bar icon:** the logo's four bars and tick in one colour (§10.20). A warning triangle takes its place while there is a problem to read.
- **Drag and drop, and links in the list,** work as on Windows (SPEC §5.4): where a drop goes (`PanelDrop`) and which part of a title is the link (`PanelRow.Links`) are decided in Core, for both apps. The app draws the mark itself, because AppKit's own cannot frame a level of several rows. A task cannot be dragged out of the panel.
- **A problem shown at the bottom of the panel** goes away when the user closes the panel or another folder opens, but not when another app comes to the front: the message can be about something to do there.

### 5.3 Global shortcuts

The Windows defaults do not translate: `⇧⌘Q` logs out, `⌃⌘Q` locks the screen, and `⌥` with a letter types characters. `⌃⌥` is VoiceOver's own modifier. macOS 15 was also [reported to refuse](https://developer.apple.com/forums/thread/763878) shortcuts that use only Option and Shift.

The defaults (§10.6): **`⌃⌥⌘N`** for New task and **`⌃⌥⌘S`** for the stack. Both register in the sandbox with no permission prompt and arrive while another app is in front, also a full-screen one **[measured]**. A failed registration is reported visibly, as on Windows.

**The user will be able to change them in Settings** (§10.16), later. Settings then records a pressed combination, refuses one without `⌃` or `⌘`, warns about those above, tries to register it before saving and keeps the old one if that fails. Shortcuts are machine-local, as on Windows (SPEC §6.2). A key is stored as its place on the keyboard and shown as the letter it types there.

### 5.4 Window context

The app records only the **name of the app in front**, which a developer with a similar App Store app [reports](https://dev.to/eduardo_revillavaquero_0/i-shipped-a-clipboard-manager-inside-the-macos-app-store-sandbox-heres-what-works-and-what-5a30) needs no permission. The same report says the Accessibility route to other apps' windows is closed in the sandbox, so window titles are not planned. The same source has global shortcuts working in the sandbox with no permission prompt.

### 5.5 `ds` and Claude Code

This is the largest unknown after the sandbox itself.

- `ds` ships inside the app bundle and must be **sandboxed too**, with its own bundle identifier and the same app group. It then reaches the app's socket and the spool in the group container. The whole combination works: `ds stack`, `ds add`, the spool while the app is closed, `ds` through a symbolic link, and `ds mcp` from Claude Code, with no permission prompt **[measured]** (§8.1). Programs outside the group cannot read its folder: a `ls` from Terminal was refused, and macOS showed *Data Access Blocked* for Terminal. So the spool cannot be inspected by hand; the app's own report has to say what it found.
- **The app may not install anything in shared locations** (guideline 2.4.5), so there is no *Install command-line tool* button. Claude Code gets the full path instead, which Settings shows with a Copy button:

  ```
  claude mcp add --scope user doablestack -- /Applications/DoableStack.app/Contents/Helpers/ds.app/Contents/MacOS/ds mcp
  ```

- The `/ds-*` commands call `ds` by name, so the user adds a link by hand (`claude-code/README.md`, "On a Mac").
- **The app answers `ds` only while a stack is open** (§10.22). It empties the spool each time a stack opens.
- The app must be useful without Claude Code (guideline 4.2.3). It is.

### 5.6 Settings

`⌘,`, or *Settings…* in the menu of the menu bar icon. Every choice counts at once; there is no *Save*, as usual on a Mac.

The window is there only when the user asks for it. It stays open while the user clicks into another app, such as System Settings, but closes when New task or the stack is opened from another app: macOS would otherwise bring it forward too **[measured]**. It lies above a pinned panel while it has the keys.

- **Appearance:** follow macOS, light or dark.
- **Folder:** the one in use, and a button to choose another. As on Windows (SPEC §6.2, §10.29), the stack is copied to the new folder, and then the app asks whether the old one keeps a copy. A folder that has a stack already is opened as it is, after a question. *Choose folder…* in the menu does the same. The app does not restart: it closes the stack, copies, and opens it in the new place. If copying fails, the stack opens in the old folder again.
- **Start at login:** off until the user turns it on (§6). macOS keeps the choice (`SMAppService`), so the window asks macOS for it each time, and says so when macOS wants an approval under *Login Items*.
- **Claude Code:** the command with the full path of `ds`, and a button that copies it (§5.5).
- **Compaction:** *Compact Now* (SPEC §6.5).

- **Your data:** *Delete All My Data* (SPEC §10.29) deletes the stack in the open folder, the tasks that wait in the spool, start at login and the app's settings, and quits. When the folder cannot be opened, it says that the stack stays there. Return does not press a button that deletes: it has to be clicked.

Shortcuts come later (§10.16).

## 6. Packaging and distribution

**The Mac App Store is the goal** (decided 2026-12-23). The [App Review Guidelines](https://developer.apple.com/app-store/review/guidelines/), 2.4.5 and 2.5, set these limits:

| Rule | Effect on DoableStack |
|---|---|
| Must be sandboxed | The user picks the data folder (§5.1); `ds` changes (§5.5) |
| One self-contained bundle, nothing in shared locations | No `ds` on PATH |
| No start at login without consent | Off by default; a switch in Settings. The Windows app starts by itself |
| Nothing keeps running after Quit without consent | Rules out a permanent helper (option D) |
| Updates only through the App Store | No update check of our own |
| Public APIs only | `RegisterEventHotKey` is old but public |

- **TestFlight** gives test builds to others before release.
- **A notarized `.dmg` on GitHub** can be added later from the same code. It is not part of the first release.
- **Minimum macOS: 15.** The .NET 10 [support list](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md) covers 15, 26 and 27. Tested so far: 26 (Intel) and 27 (Apple silicon), §8.1.
- **Processor: Arm64 and Intel, from the first release** (§10, item 5). Intel support means a second build, merged into one app, and an Intel Mac to test each release on. One app for both works, with `ds` compiled with Native AOT too **[measured]** (§8.1).
- **Version:** the same tag as Windows. The upload to App Store Connect is a workflow run by hand with the tag, like *Store MSIX*.

### 6.1 Licence: GPLv3 and the App Store

DoableStack is under **GPLv3**. Apple does not forbid open source, and its [developer agreement](https://developer.apple.com/support/terms/apple-developer-program-license-agreement/) names the GPL and only requires that open-source licences are followed. The conflict comes from the other side: the GPL forbids adding restrictions, and the App Store terms add some (on copying, modifying and where the app may be used). [GNU Go](https://www.fsf.org/news/2010-05-app-store-compliance) (2010) and VLC (2011) left the App Store after copyright holders complained.

**The copyright holder is not bound by their own GPL grant** and can give Apple the app on other terms. Who holds the copyright is therefore what matters:

- Every commit in the repository is by Jari Turkia, who holds the copyright, so there is no outside contributor to ask.
- **An outside contribution under plain GPLv3 would end this freedom**, unless its author agrees to App Store distribution.
- Someone else could not publish a fork in the App Store without permission.
- Every library in the app must allow it. MIT, Apache 2.0 and BSD do; a GPL library by others does not. List them before the first upload.

| Choice | Effect |
|---|---|
| **Keep GPLv3 and add an App Store permission** (chosen, §10.9) | A short additional permission under GPLv3 section 7, plus a contribution rule in `DEVELOPMENT.md`. The code stays copyleft, and the position is clear to everyone. Nextcloud publishes a [similar statement](https://github.com/nextcloud/ios/blob/master/COPYING.iOS) |
| Keep GPLv3 and change nothing | Works while there is one copyright holder, but the first outside contribution breaks it |
| Change to MPL 2.0 | What VLC for iOS did. Changed files stay open; the rest may be combined with closed code |
| Change to MIT or Apache 2.0 | Simplest, but anyone may publish a closed version |

This is an engineer's reading, not legal advice.

## 7. Repository layout

One repository, one version, shared Core:

```
src/DoableStack.Core             net10.0         shared
src/DoableStack.Infrastructure   net10.0         shared (was net10.0-windows)
src/DoableStack.Cli              net10.0         shared (was net10.0-windows)
src/DoableStack.App              net10.0-windows WPF shell
src/DoableStack.Mac              net10.0-macos   the new shell (option B)
build/Build-MacStore.ps1                         bundle, sign, package
DoableStack.slnx                                 Windows and shared
DoableStack.Mac.slnx                             Mac and shared
```

Two solutions, because neither system builds the other's shell by default. With option C or D, `src/DoableStack.Mac` holds the Xcode project instead.

Use a short-lived branch per milestone and merge often. Shared-code changes (P0) go to `main` first; a long-lived port branch would drift from the Windows work.

## 8. Milestones

| | Content | Done when |
|---|---|---|
| **P0** Shared code | §2.1; a macOS job in CI | All tests pass on Windows **and** a macOS runner; the Windows app is unchanged for the user |
| **P1** Prototype | **Sandboxed**: status item, both shortcuts, non-activating popup, a picked OneDrive test folder, `ds` over the app group; one app for Arm64 and Intel; upload to TestFlight | Every **[verify]** is answered, TestFlight accepts the build, and the option is confirmed or changed |
| **P2** Daily use | Panel, New task, Undo, Settings, shared storage, `ds` | A Mac and a PC share one stack for two weeks without a lost or duplicated task |
| **P3** Release | Icon, start at login, store listing, documents, privacy policy (`PRIVACY.md` §3 names only Windows folders) | Approved and installed from the Mac App Store on a clean Mac, Apple silicon and Intel |

During P1, use a **test folder**, never the real stack.

### 8.1 P1 results (2026-12-23)

iMac M1 (iMac21,1), macOS 27.3.1, Xcode 27.3 (27C47), .NET SDK 10.0.405 arm64, workload `macos` 27.3.10074, an Apple Development certificate of a free account (no provisioning profile), built with `poc/macos/Build-Poc.ps1`. Signed with the App Sandbox and, after the first round, the hardened runtime.

| | Test | Native AOT | CoreCLR |
|---|---|---|---|
| 1 | Starts sandboxed, AppKit starts | Pass | Pass, also with the hardened runtime (`cs.allow-jit`) |
| 2 | Status item: left-click toggles the window, right-click opens the menu | Pass after a fix (§4 B, `SendActionOn`) | |
| 3 | New task over another app, keys back afterwards | Pass after a redesign (§5.2) | |
| 4 | `⌘V` in New task | Pass | |
| 5 | Pick a test folder in iCloud Drive and in OneDrive; storage opens | Pass, both | Pass (OneDrive) |
| 6 | Restart: the folder reopens without asking, tasks are back | Pass, both | Pass |
| 7 | A file added on the web or another computer: changed, with a file event | Pass, both | |
| 8 | `ds add`, `ds stack`; no permission prompt | Pass | Pass (`ds stack`) |
| 9 | App closed: `ds add` spools; the next start takes it | Pass | |
| 10 | `ds` through a symbolic link | Pass | |
| 11 | `claude mcp add … ds mcp`: Claude Code reads the stack | Pass | |

Also measured: the Native AOT bundle is 85 MB and its AppKit starts in about 50 ms; the CoreCLR bundle is 200 MB, with 175 managed libraries, and its AppKit starts in about 500 ms. The socket path is 61 of 103 bytes. The user joined the paid Apple Developer Program on 2026-12-26. Its team id is the one the prototype was signed with, so the development certificates and the app group's name stay. Both bundle identifiers (§10.15) were registered on 2026-12-27.

**On an Intel Mac** (MacBookPro16,1, macOS 26.7.5, Xcode 26.5, .NET SDK 10.0.405 x64, workload `macos` 26.5.10284, the same certificate, 2026-12-23): tests 1 to 10 pass with Native AOT, in iCloud Drive. OneDrive was not tried there.

- Test 11 passed at protocol level only: `ds mcp` listed its 11 tools and returned the stack, but was not added to Claude Code.
- CoreCLR also starts in the sandbox; only the start was tried.
- The Native AOT bundle is 81 MB. AppKit starts in about 70 ms, with CoreCLR in about 740 ms.
- A file created on the M1 was on the Intel Mac's disk after about 4 s (one sample). The prototype logged it 4.7 s later because it reports changes from a 5 s timer (`TestFolder.Compare`), so this says nothing about how fast file events arrive.
- The build needed one change: with its output outside the repository, the Native AOT step wrote the program to a garbled path. `Build-Poc.ps1` now compiles under `artifacts/pocbin` and still signs on the Mac's own disk. Whether Intel, workload 26.5 or the network share causes it is not known. The changed script works on the M1 too.

**Two Macs on one folder** (the same two Macs, iCloud Drive, 2026-12-26): pass. A task added on each Mac was listed on both, once each, and still there after a restart of the app on the M1. Both had claimed number 8; after the merge both Macs showed the same T8 and T9. One sample each way: about 4 s from the M1 to the Intel Mac, 20 to 23 s back.

**The device's name:** `Environment.MachineName` returned `dhcp15` on the Intel Mac, a name from the network. The prototype now makes its own name (§5.1); it stayed the same after a restart on both Macs, and after a rebuild on the Intel Mac.

**One app for Arm64 and Intel** (2026-12-26): pass. `Build-Poc.ps1 -Universal` built, merged and signed it on the M1, and the same app ran there and on the Intel Mac.

- On both Macs: start in the sandbox, folder reopened, status item, New task with the keys back, `ds`, the spool, and `ds mcp` over stdio (11 tools). macOS showed no warning or prompt. It was signed with a development certificate, not for distribution.
- Tasks added on both Macs were listed on both, once each: about 4 s from Intel to the M1, 20 to 31 s the other way (one sample each).
- The app is 43 to 44 MB for both processors, with `ds` in it. AppKit starts in 64 to 69 ms on the M1 and 92 to 97 ms on the Intel Mac.
- Task numbers clashed again when both Macs added a task before syncing: a task shown as T18 became T19 seconds later. That is the rule of SPEC §10.21, but with iCloud Drive's delay it will be seen more often.

**From TestFlight** (version 0.0.1, build 11, 2026-12-28): pass, on the M1 (macOS 27.3.1) and the Intel Mac (macOS 26.7.5). GitHub built, signed and uploaded the combined app; Apple's checks found no errors, and the user installed it from TestFlight.

- On both Macs: start in the sandbox, status item, New task with the keys back, the folder reopened after a restart, `ds add` and `ds stack` without a prompt, the spool, `ds mcp` over stdio (11 tools), and tasks added on both listed on both, once each. The test folder was in iCloud Drive; OneDrive was not tried with this build.
- Apple signs the app and `ds` again (*TestFlight Beta Distribution*). `ds` keeps its app group and its sandbox. The provisioning profiles do not list the group, which was no problem for the upload or on the Macs.
- One prompt, for access to iCloud Drive, after the folder was picked (§5.1).
- AppKit starts in 71 to 102 ms on the M1 and 69 to 87 ms on the Intel Mac.
- App Store Connect asked about encryption before the build could be tested. The answer was *None of the algorithms mentioned above*; from now on `ITSAppUsesNonExemptEncryption` in `Info.plist` gives it. Review it if the app ever gets encryption of its own.
- The invitation to the tester arrived only after *Resend Invite*.

Not tested in P1: macOS 15 (§10.5).

### 8.2 The app's first version (2026-12-28)

On the M1 (macOS 27.3.1), a development build signed by `build/Build-Mac.ps1`: all 17 tests pass, after seven fixes made along the way (§5.2 has what they taught). They cover choosing and reopening the folder in iCloud Drive, New task from a window and a full-screen app with the keys going back, every key of the panel, Undo, both menus, light and dark, and a task from the Intel Mac arriving 7 seconds after it was written. Both Macs had given out T29 at the same time, and the later task became T33, as SPEC §10.21 says.

The four-bar icon and the pin came next and pass 11 more tests on the same Mac. macOS ignored `ContentTintColor` on the button in the title bar, so the pin's colour is part of its image.

**Merged for Arm64 and Intel** (2026-12-29, `Build-Mac.ps1 -Universal`): the app built on the M1 also runs on the Intel Mac (macOS 26.7.5). On both: the folder and its tasks, New task with the keys going back, drop, quit, and the icon in Finder. It is 14 MB, against 7.7 MB for Arm64 alone. The Intel Mac can build its own version too, with Xcode 26.5.

**From TestFlight** (version 0.2.5, build 23, 2026-12-29): pass, on both Macs. It came as an update of the prototype and kept the folder and the device name; macOS asked nothing.

- A task reached the other Mac in about 4 s, but once in **13 minutes**: iCloud Drive on the Intel Mac had not synced for hours. The app showed the task as soon as the file was there. Until then the list is old and the app cannot tell. This also fits the clashing task numbers seen before (SPEC §10.21); no task was lost.
- On the Intel Mac the updated app kept the prototype's file name, `DoableStackPoc.app`. Deleting it and installing again gave the right one. Only Macs that had the prototype can have this.
- **Deleting the app does not clear its settings:** the folder and the pin were still there after installing it again.

**`ds` in the app** (2026-12-29, development build on the M1): pass, on its first run on a Mac. `ds stack` and a symbolic link to it, adding, noting, placing, renaming, a refused `--expect`, the spool while the app was closed, and `ds mcp` in a Claude Code session, with no question from macOS. `ds stack` takes 17 to 18 ms, and 275 ms the first time. `ds` is 24 of the app's 39 MB, for both processors.

**`ds` from TestFlight** (version 0.2.6, build 31, 2026-12-29): pass, on both Macs, with no question from macOS. `ds stack` takes 17 ms on the M1 and 31 to 32 ms on the Intel Mac, after a first call of 0.3 to 0.6 s. The `ds` of the development build and of the store app do not mix, for reading or for waiting tasks. A task added with `ds` on the M1 was on the Intel Mac in 4 to 5 s. While two Macs add tasks at the same time, task numbers can still change (SPEC §10.21), so a `ds` command that changes a task should always give `--expect`.

**Settings** (2026-12-29, development build on the M1): 15 of 15 tests pass, after four small fixes. Start at login works from a development build, and macOS shows a notification when it is turned on. Not seen: macOS asking for an approval, and a real logout and login.

**Device name, moving the stack and *Delete All My Data*** (2026-12-30, development build on the M1): 15 of 15 tests pass. A changed hardware id gave a new device name, and no task was lost. The sandbox also lets the app delete the picked folder itself, once it is empty. Not seen: a real restore from another Mac's backup, a copy that fails halfway (unit-tested only), and deleting a task that waits in the spool.

**Drag and drop, and links in the list** (2026-12-30, development build on the M1): 22 of 22 tests pass. Dragging in a pinned panel works at once while another app is in front. On the way, two faults in the text boxes and in who gets the keys after a question were fixed (§5.2).

**Version 0.2.9 from TestFlight** (2026-12-31, both Macs): every test passes, on Intel too: Settings, moving and deleting (cancelled), drag and drop, links, and start at login after a real logout. iCloud once took more than 4 minutes to bring the M1's new tasks to the Intel Mac, which gave its own new tasks the same numbers meanwhile; the merge renumbered them and no task was lost (SPEC §10.21).

**The panel at start** (2026-12-31, development build on the M1): starting the app from Finder opens the panel with the keys in it, and so does opening it again. With a simulated login event the app started quietly. A real login was not seen: start at login was probably never turned on before the logout. *Reopen windows* did not bring the app back.

Not tested: macOS 15, *Don't Allow* in the question about iCloud Drive, and its use beside a Windows PC.

## 9. Risks

| Risk | Answer |
|---|---|
| A fault in the Mac app damages the shared stack | The merge code is shared and tested; test folder until P2; OneDrive keeps file versions |
| OneDrive on the Mac delivers changes late or without file events | The 60 s poll; measure it in P1 |
| An Xcode update breaks the build (option B) | Pin Xcode, workload and runner; update them together, on purpose |
| OneDrive's folder layout changes | A folder chosen in Settings always works |
| The .NET runtime or `ds` fails in the sandbox | Test it first (P1); fall back to option C, or release without `ds` |
| App Review rejects the app | TestFlight early; explain the folder choice and `ds` in the review notes |
| An outside contribution blocks App Store distribution | Accept none without the sign-off, which includes the App Store permission (§6.1, `DEVELOPMENT.md`) |

## 10. Decision log

1. **The port has its own spec in the same repository** *(Resolved 2026-12-23)*: `SPEC.md` stays the source of truth for shared behaviour.
2. **UI technology** *(Resolved 2026-12-27)*: **B, .NET for macOS with AppKit from C#** (§4). The prototype proved it on both Macs (§8.1). TestFlight accepted the build on 2026-12-28, so it is final (§4.2).
3. **Who it is for** *(Resolved 2026-12-23)*: the public, so the Apple Developer Program membership is needed.
4. **Distribution** *(Resolved 2026-12-23)*: the Mac App Store (§6). The app is sandboxed from the first prototype. A notarized `.dmg` may come later.
5. **Minimum macOS** *(Resolved 2026-12-23)*: **macOS 15**, because many Macs in use still run it. No Mac here has it, so a test on 15 is needed before the first release (a tester through TestFlight, or a virtual machine). **Processor** *(Resolved 2026-12-26)*: **Arm64 and Intel from the first release**, in one app, because the P1 tests pass on an Intel Mac with macOS 26 (§8.1), the last version for Intel. The condition, that one app works on both with `ds` included, was met the same day (§8.1). Every release is tested on an Intel Mac too.
6. **Default shortcuts** *(Resolved 2026-12-28)*: **`⌃⌥⌘N`** for New task and **`⌃⌥⌘S`** for the stack (§5.3).
7. **No OneDrive detection on macOS** *(Resolved 2026-12-23, follows from 4)*: the sandbox does not allow it; the user picks the folder once (§5.1).
8. **Build scripts** *(Open)*: recommended: PowerShell 7 on the Mac too.
9. **Licence** *(Resolved 2026-12-27)*: **GPLv3 with an App Store permission** (§6.1), in `LICENSE-APP-STORE.md`. The contribution rule in `DEVELOPMENT.md` asks everyone but the project's owner for a sign-off in each commit, so that every contribution carries the permission too.
10. **Runtime** *(Resolved 2026-12-23)*: **Native AOT**. P1 found that CoreCLR runs in the sandbox too (§8.1), but Native AOT gives the smaller download, the ten times faster start and no JIT entitlement to explain in App Review. It needs the generated JSON code of §2.2.
11. **Cloud folder** *(Resolved 2026-12-23)*: the Mac app offers both **iCloud Drive and OneDrive** (§5.1); both pass P1 (§8.1).
12. **New task activates the app** *(Resolved 2026-12-23)*: supersedes the non-activating panel of §5.2, which left Terminal without the keys. The app activates while New task is open and hides when it closes.
13. **Device name after a restore** *(Resolved 2026-12-29)*: a Mac set up from another one's backup may start with the same device name (§5.1), and two Macs would then write one op file. **The name is kept with the Mac's Hardware UUID, and another Mac makes a new name.** Nothing is asked, and no task is lost: the old name's op files stay in the shared folder as another device's. A name from before this rule is kept.
14. **Where the app is built** *(Resolved 2026-12-26)*: **GitHub builds, signs and uploads to TestFlight**, in a workflow started by hand with the tag, like *Store MSIX*. The certificates, profiles and upload key become secrets in a protected environment, so each use needs an approval. First step: an unsigned build of the combined app on every pull request, which needs no secrets. Testing on both Macs and submitting for App Review stay manual. *(2026-12-28: the workflow is `testflight.yml`, and its first run succeeded. Its first build was the prototype under the real identifiers, from a branch.)* *(2026-12-29: it uploads the app itself, from a tag, still without `ds` and for test folders only. An update from the prototype keeps the chosen folder and the device name, because both store them under the same keys.)*
15. **Identifiers** *(Resolved 2026-12-27)*: the app is `com.hqcodeshop.doablestack`, which replaces the earlier suggestion `com.doablestack.app`; `ds` is `com.hqcodeshop.doablestack.ds`. The SKU in App Store Connect is `doablestack-macos`: an internal reference that customers do not see and that cannot change.
16. **Shortcuts that the user can change** *(Deferred 2026-12-28)*: wanted, after the first version of the app (§5.3). The Windows app has the same gap (SPEC §5.1), so the rules for a valid combination are to be shared where they can.
17. **Test folders only until P2 is done** *(Resolved 2026-12-28)*: the app opens only a folder with "poc" or "test" in its name, so an unfinished version cannot reach the stack in daily use. The check goes before the two weeks of shared use in P2. *Superseded by item 23 on 2026-12-31.*
18. **The development build is an app of its own** *(Resolved 2026-12-28)*: `com.hqcodeshop.doablestack.dev`. With the App Store's identifier the two would share a container and a device name, and write one op file.
19. **Text boxes open with the cursor at the end** *(Resolved 2026-12-28)*: in *Edit* and in a New task draft. With the text selected, as AppKit does it, one accidental key replaces a task's title, while a stray letter at the end is easy to fix. The Windows app does the same, and keeps the highlight close as the Mac does (SPEC §10.33).
20. **Menu bar icon** *(Resolved 2026-12-28)*: the logo with all **four bars** and the tick, in one colour. A version with three bars is clearer at this size, but looks too much like the system symbol of the first version, which was mistaken for another app's.
21. **The user's M1 as a GitHub runner** *(Deferred 2026-12-29)*: the way out when GitHub has no Mac for an urgent TestFlight upload. The secrets stay in GitHub and each run still needs its approval. The repository is public, so a pull request from a fork could run its own code on that Mac. Therefore: every outside contributor's workflows need approval first; the runner is *ephemeral* (one job, then gone) and started only when needed; it has a label of its own, used only in `testflight.yml`; and it runs under a macOS account without admin rights. The workflow must then skip its `sudo` steps, restore the list of keychains, and delete only the key file it made instead of all of `~/.appstoreconnect/private_keys`.
22. **`ds` in the app** *(Resolved 2026-12-29)*: the real `src/DoableStack.Cli`, as Native AOT, in `Contents/Helpers/ds.app`. While no stack is open the app does not listen: an added task would go to a stack that is not saved anywhere, so `ds add` leaves it in the spool instead, as when the app is not running. The app group is `SXG4383SKS.ds`, and `SXG4383SKS.dsdev` for the development build (§10.18), so that each `ds` reaches its own app and spool. The prototype used `SXG4383SKS.dspoc`.
23. **The real stack from now on, but not for development builds** *(Resolved 2026-12-31; supersedes item 17)*: 0.2.9 passed on both Macs with a test folder, so the app from TestFlight and the App Store opens any folder. The development build still opens only a folder with "poc" or "test" in its name: it runs code that nobody has tried yet.
