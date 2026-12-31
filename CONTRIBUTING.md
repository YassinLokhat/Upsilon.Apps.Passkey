# Contributing

Contributions are welcome. Please open a pull request against `master` with a
focused change and enough context for review.

**Contributions made with an AI agent** (Claude Code, Copilot, Codex, Cursor…)
must target the `master-ai` branch instead of `master`. The maintainer then
merges `master-ai` into `master`.

## Before you start

- **Security issues** must not be filed as public GitHub issues. Follow
  [SECURITY.md](SECURITY.md) instead.
- Keep Core, Utils, Interfaces, Presentation, and the WPF GUI free of third-party NuGet packages.
  The MAUI host may only reference the `Microsoft.Maui.*` packages it lists (see
  [The MAUI host exception](#the-maui-host-exception)).
- Prefer a small PR over a mixed refactor + feature + docs dump.

## Repository layout

| Path | Role |
| ---- | ---- |
| `Interfaces/` | Public contracts (`IDatabase`, crypto, serialization, clipboard, `IProtectedSecret`, `ISecretMemoryProtector`). |
| `Utils/` | Default implementations: `CryptographyCenter`, `JsonSerializationCenter`, `PasswordFactory`, `SecretMemoryProtector` / `ProtectedSecret`, `LeakFilter/` (`.pkbf` Bloom). Same zero-NuGet policy as Core. |
| `Core/` | Vault implementation (Interfaces only — no ProjectReference to Utils): onion encryption, `.pku` I/O, alerts, import/export. `Database` is a partial class; internal hosts (`IActivityHost`, `IAutoSaveHost`, `IUserHost`) keep ActivityCenter / AutoSave / User from digging into Database members. |
| `GUI/Presentation/` | Shared ViewModels/ports (`net10.0`, zero NuGet), host-agnostic. |
| `GUI/WPF/` | Windows desktop client (WPF, .NET 10 Windows TFM). |
| `GUI/MAUI/` | .NET MAUI client for Windows and Android, in progress and not released (one trial page for now: themes, languages, shared controls, dialogs). |
| `UnitTests/Multiplateform/` | Core/Utils tests (`net10.0`; Linux + Windows CI). |
| `UnitTests/Presentation/` | Shared Presentation ports, services and ViewModels (`net10.0`; Linux + Windows CI). |
| `UnitTests/Windows/` | WPF host tests: theme, `{loc:Loc}` extension, language delivery to open windows (`net10.0-windows`). |

Three solution files exist on purpose:

- `Upsilon.Apps.Passkey.Windows.slnx` — Interfaces, Utils, Core, Presentation, WPF GUI, and Windows/Presentation/Multiplateform tests.
- `Upsilon.Apps.Passkey.Linux.slnx` — Interfaces, Utils, Core, Presentation, Multiplateform + Presentation tests (no WPF host).
- `Upsilon.Apps.Passkey.MAUI.slnx` — Interfaces, Utils, Core, Presentation, MAUI host. It is the only one
  that needs the MAUI workloads (see [Building the MAUI host](#building-the-maui-host)).

## Build and test

```bash
dotnet build Upsilon.Apps.Passkey.Windows.slnx
dotnet test Upsilon.Apps.Passkey.Windows.slnx --settings coverage.runsettings
dotnet test Upsilon.Apps.Passkey.Linux.slnx
```

Windows and Linux CI enforce **90% line coverage** of `Upsilon.Apps.Passkey.Core`
**and** of `Upsilon.Apps.Passkey.GUI.Presentation`: `scripts/Test-Coverage.ps1`
gates each assembly on its own, so one cannot hide the other.
Coverage is scoped in `coverage.runsettings` to both assemblies; Utils and the
WPF assembly are excluded. Do not lower that gate without an explicit discussion
in the PR. Coverage reports from `run_code_coverage.bat` / Windows CI land in
`_testResult/` (gitignored).

Shared ViewModel tests run on their own with:

```bash
dotnet test UnitTests/Presentation/UnitTests.Presentation.csproj
```

There is no UI automation (FlaUI / WinAppDriver). Login `PasswordBox`, keyboard
shortcuts, and themed confirmation dialogs (`ThemedMessageBoxView`) stay in the [manual smoke list](README.md#manual-smoke-gui).

## Building the MAUI host

`GUI/MAUI` needs more than the .NET SDK, so it has its own solution and its own
workflow (`.github/workflows/csharp-dotnet-maui.yml`). Prerequisites, at the
versions CI pins:

- .NET SDK **10.0.405** and the MAUI workloads of workload set **10.0.405.1**:
  `dotnet workload install maui-android --version 10.0.405.1`, plus `maui-windows`
  on Windows.
- For Android, a JDK (CI uses Temurin 21) and the Android SDK. The build can
  install the SDK components it needs:

```bash
dotnet build GUI/MAUI/Upsilon.Apps.Passkey.GUI.MAUI.csproj -t:InstallAndroidDependencies -f net10.0-android -p:AndroidSdkDirectory=<android-sdk-folder> -p:AcceptAndroidSDKLicenses=True
```

Build the project with `-f`, not the solution: with `-f`, a solution build would
also force the platform framework on the `net10.0` libraries. The Windows target
only exists when building on Windows; elsewhere the project targets Android only.

```bash
dotnet build GUI/MAUI/Upsilon.Apps.Passkey.GUI.MAUI.csproj -f net10.0-android
dotnet build GUI/MAUI/Upsilon.Apps.Passkey.GUI.MAUI.csproj -f net10.0-windows10.0.19041.0
```

### MAUI lock files

The MAUI host restores in locked mode. A lock file must list exactly the
project's target frameworks, so there are two:

- `GUI/MAUI/packages.lock.json`, written on Windows (Android + Windows);
- `GUI/MAUI/packages.android.lock.json`, written elsewhere (Android only).

After changing a package version, the SDK pin or the workload set, refresh both
with `dotnet restore Upsilon.Apps.Passkey.MAUI.slnx --force-evaluate` (once on
Windows, once on Linux or WSL), review the diffs and commit them. You can also
push without them: each job of the MAUI workflow fails on a missing or stale lock
file and uploads the regenerated one as an artifact (`packages-lock-windows`,
`packages-lock-android`) to review and commit.

Restore with the pinned SDK: the `Microsoft.NET.ILLink.Tasks` version in the lock
files follows the SDK, so another SDK rewrites them. Do not commit such a change.

### Views of the MAUI host

- **Colours**: `Strata.Dark.xaml` and `Strata.Light.xaml` (`GUI/MAUI/Resources/Styles/`)
  hold the keys and values of the WPF dictionaries (`GUI/WPF/Themes/`), except the few
  that only WPF uses. Change both hosts together: a test compares them. A view refers
  to a colour with `{DynamicResource}` only, or it keeps the old one when the theme or
  the accent changes.
- **Texts**: `{loc:Loc Key}`, as in WPF. The language of the app is
  `LocalizationService.Culture`; a view reads no thread's culture.
- **Dialogs**: a new one is a `DialogContent` (its card has the `DialogCard` style) and one
  entry in `App._createViews`, which creates its ViewModel and its view for the request
  (`IViewRequest<TResult>`). Nothing else: `DialogRunner` closes it when it is over, with
  its vault for one, tells its ViewModel when the language changes, and releases it. Never
  push a modal page: the open dialogs are layers of a single one, `DialogHost`'s.
- **Protected windows**: on Android, `WindowGuard` protects the window of the activity and
  those of the dialogs (screenshots, autofill, tapjacking). A `Picker` or
  `DisplayAlertAsync` opens a window that it does not reach: never show a secret in one.
  After an update of MAUI, check on a phone that a screenshot is still refused with a
  dialog open, and read the permissions of the package (`aapt2 dump permissions`): no
  build and no test sees either.
- **Errors**: `UnexpectedErrors` logs the error of a command, and tells the user that what
  they asked for may not be done. `MauiUiDispatcher` logs that of an action posted from
  another thread, `MauiUiTimerFactory` that of a timer, and `LastResort` the others. What
  `Send` runs, or `Post` on the UI thread itself, gives its error to the caller: another
  thread has to catch it, or the app ends. `MauiProgram` removes the default `Trace`
  listener, and nothing writes to `Console`: on Android, both reach the system's log.
- **Trial page**: `TrialPage` shows the shared styles, controls and dialogs, until there are
  real screens. In a Debug build it also has two dialogs of the login, which a late return
  closes, and a button for each way an error can go.

## Zero-dependency policy (Core, Utils, Interfaces, Presentation, and WPF)

`Core`, `Utils`, `Interfaces`, `GUI/Presentation`, and the WPF GUI must not take
a third-party `PackageReference`. Projects opt in with
`<EnforceZeroExternalDependencies>true</EnforceZeroExternalDependencies>`;
`Directory.Build.targets` fails the build if a disallowed package appears.
That keeps the vault's supply-chain surface limited to the .NET BCL.

Allowed:

- In-solution `ProjectReference`s.
- Packages in the test projects (MSTest, FluentAssertions 7.x).
- GitHub Actions / CodeQL on the CI runners (not referenced by the libraries).
- SDK toolchain packages injected by the .NET SDK during publish (today:
  `Microsoft.NET.ILLink.Tasks` for `PublishSingleFile` / trim / AOT). These are
  not app dependencies and are allowlisted in `Directory.Build.targets`.
- In `GUI/MAUI` only: the packages described below.

### The MAUI host exception

`GUI/MAUI` opts in to the same gate, and lists the packages it may reference, by
exact name, in `<ZeroDependencyAllowedPackages>` (semicolon-separated). Today the
list is `Microsoft.Maui.Controls`; it brings the other `Microsoft.Maui.*`
packages, the AndroidX bindings (Android) and the Windows App SDK (Windows) as
transitive dependencies. The gate fails if another project sets that property, or
if the list names a package outside `Microsoft.Maui.*`: no toolkit, no
third-party plugin. The version is explicit in the project file, not
`$(MauiVersion)`, which follows the installed workload.

### NuGet sources and signatures

`nuget.config` applies to every restore in the repository: nuget.org is the only
source (`packageSourceMapping` maps every package ID to it), and
`signatureValidationMode=require` accepts only packages signed by a trusted
signer, here nuget.org's repository signature. When nuget.org rotates its signing
certificate, restore fails with `NU3034` until the list is refreshed:

```bash
dotnet nuget trust sync nuget.org --configfile nuget.config
```

Review the certificate change in the diff before committing it.

### CI pins and audits

Workflow `uses:` entries are **pinned to full commit SHAs** (with a `# vX.Y.Z`
comment). Dependabot refreshes those pins (`github-actions` ecosystem,
`.github/dependabot.yml`). No NuGet package gets version updates (the
`GUI/MAUI` entry sets `open-pull-requests-limit: 0`). Security fix pull requests
are for the MAUI host only: they come from a repository-level Dependabot rule
("Open a pull request") filtered on the `GUI/MAUI` manifests. Keep the
repository-wide **Dependabot security updates** setting off: the rule only takes
effect while it is off, and the setting would open pull requests for every NuGet
manifest, test projects included. Such a PR must also refresh both
[MAUI lock files](#maui-lock-files).

Windows, Linux and MAUI CI run `dotnet list <sln> package --vulnerable --include-transitive`
after restore and fail if vulnerable packages are reported (test projects and the
MAUI host are the usual surface).

## Adding a UI language

1. Copy `GUI/Presentation/Localization/Strings.resx` → `Strings.xx.resx` and translate
   values (do not rename keys). The resources live in the shared Presentation project.
2. Register `new("xx", "Native name")` in `LocalizationService.Shipped`
   (keep `System` as the follow-OS preference at the top of `Supported`).
3. Run `dotnet test … --filter "FullyQualifiedName~LocalizationTests"` (or the full
   GUI filter). Tests verify satellite key parity and localized enum/activity strings.
4. Prefer `{loc:Loc Key}` in XAML and `Strings.Key` / `Strings.Format` in C#.
5. Every new WPF dialog `Window` must implement `ILanguageAware` and forward to its
   DataContext in `OnLanguageChanged` (see **Live-refresh contract** in
   `Wiki/WPF-Client.md`). Titles and combo snapshots will not update otherwise.
6. Add the culture to `SatelliteResourceLanguages` in
   `GUI/MAUI/Upsilon.Apps.Passkey.GUI.MAUI.csproj`: the MAUI client keeps the
   .NET MAUI packages' own translations for the listed languages only.

Key prefixes, and why each `ActivityEventType` has both
`EnumValue_ActivityEventType_*` (short filter label) and `Activity_*` (full
Message sentence), are documented under **Localization** in
`Wiki/WPF-Client.md`.

## Code style

Shared rules live in [`.editorconfig`](.editorconfig) and
[`Directory.Build.props`](Directory.Build.props):

- Nullable enabled, implicit usings, latest analyzers, **warnings as errors**.
- Indent: 3 spaces, CRLF, UTF-8 with BOM for C#.
- Private fields and private methods: `_camelCase`.
- Private `const` fields: `SCREAMING_SNAKE`.
- Interfaces: `I…` prefix.
- ViewModels live in `GUI/Presentation`: inherit its `ObservableObject`; use `RelayCommand` / `AsyncRelayCommand`; ask the user via the async `IDialogService`; open views via `INavigationService`. A ViewModel shown for a view request implements `IDialogViewModel<TResult>`: it raises `CloseRequested` when done, exposes `Result`, and releases what it holds in `OnClosed` (a singleton view's ViewModel also applies each new request: `ISingletonDialogViewModel<TRequest>`). Hosts keep only view glue (WPF windows through `IWindowDialogService`, MAUI dialogs through `ViewRegistry`, the login and vault windows through `IShellNavigator`, the way out of the app through `IAppExitHost`, the system clipboard through `IClipboardPlatform`).
- Helpers: `ItemExtensions` (Interfaces), `SerializationHelpers` (Core) — do not reintroduce a `StaticMethods` type name.

Match the surrounding file. Do not reformat unrelated code.

## What a PR should include

- Tests for Core/Utils behaviour you change (crypto, vault lifecycle, import/export,
  alerts, persistence).
- ViewModel tests in `UnitTests/Presentation` when you change shared GUI logic
  (it sits behind `AppServices`: dialogs, session, clipboard, navigation);
  `UnitTests/Windows` is only for WPF host code.
- User-visible features: the logic in `GUI/Presentation`, the view in the host.
- README / SECURITY.md updates when you change a public contract, a threat-model
  assumption, or a user-visible security behaviour.
- No secrets: vault files, exported JSON/CSV, logs, or credentials.

## Cutting a release

Package versions and dependency ranges live in [`versions.json`](versions.json).
Edit that file, then sync the tree and (optionally) publish locally:

```powershell
# After editing versions.json
.\scripts\Sync-Versions.ps1 -SyncOnly

# Sync + publish every shippable package into .\_artifacts (replaces publish.bat)
.\scripts\Sync-Versions.ps1

```

Commit the synced `.csproj` / docs, merge to `master`, wait for CI, then push a
**per-component** tag for each package you intend to ship:

```bash
git checkout master
git pull
git tag core-v2.1.0
git tag wpf-v2.1.0
git push origin core-v2.1.0 wpf-v2.1.0
```

Do **not** bump or tag a package whose public surface did not change (for example
leave `utils` at its current version if Utils is unchanged).

Each tag triggers [`release.yml`](.github/workflows/release.yml). It checks that
the tag matches `versions.json`, builds and tests `Upsilon.Apps.Passkey.Windows.slnx`,
publishes the package with `Sync-Versions.ps1 -PublishOnly` and creates the GitHub
Release with the `.nupkg` or `.zip` assets, their `.sha256` files and the
dependency notes.

Use a prerelease suffix (`wpf-v1.1.0-rc.1`) to mark a GitHub Release as a
prerelease. Tags are `interfaces-v*`, `utils-v*`, `core-v*` and `wpf-v*`. Do not retag an existing version.
The MAUI client (`maui` in `versions.json`) is `ship: false`: no tag and no release yet.

CI runs `.\scripts\Sync-Versions.ps1 -Check` so `versions.json`, `.csproj`, and
docs stay aligned.

## Commit messages

Write a short subject that states **why** the change exists (fix, add, update),
not a file list. Follow the recent history on `master`.
