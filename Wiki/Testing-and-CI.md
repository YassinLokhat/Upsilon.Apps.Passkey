# Testing and CI

## Automated tests

Three test projects:

| Project | TFM | Scope |
| ------- | --- | ----- |
| `UnitTests/Multiplateform/` | `net10.0` | Core + Utils (vault lifecycle, import/export, crypto, models). Asserts structured activity fields via `ExpectedActivity` — not localized UI strings. |
| `UnitTests/Presentation/` | `net10.0` | Shared Presentation ports, services and ViewModels used by the GUI host, including localized activity messages (`ActivityViewModelMessageTests`). Runs in the Windows and Linux workflows. |
| `UnitTests/Windows/` | `net10.0-windows` | WPF host code only: theme service, `{loc:Loc}` extension, language delivery to open windows, keyboard focus and held keys. |

There is no UI automation (FlaUI / WinAppDriver). Login `PasswordBox`, keyboard shortcuts, and themed confirmation dialogs (`ThemedMessageBoxView`) stay on the [[WPF Client]] manual smoke list.

### Activity log assertions

Multiplateform tests compare `IActivity` fields with `UnitTestsHelper.LastActivitiesShouldMatch` and `ExpectedActivity` factories (`ImportFailed`, `DatabaseSaved`, `ItemUpdated`, …). The WPF localization tests that need the Activities-grid message path use `ActivityAssertHelper` (same templates as `ActivityViewModel`). Alert waits use `WaitForAlertKind` / `WaitForAlerts` (event-driven); avoid `Thread.Sleep` polling.

### Stopping the app at any instant

`FolderRecoveryTests` checks what becomes of a vault kept in a folder (see [[Vault Format]]) when the app is killed. The folder is a fake (`InMemoryVaultFolders`) that can stop the app before, during or after each of its calls. `StopExplorer` runs a session and stops it at each call in turn, lets the next start recover, stops that recovery at each of its calls too, and goes on until no new state appears. Each test then checks one promise in every state: only complete vaults in the folder, what each device saved there after the next start, the other files untouched, no stray file, the same end however many times it was stopped. Two more tests change the vault from elsewhere at every pair of instants, and undo the renames that were not synced, as a power cut does.

A change in the order of a write is covered as it is. A new kind of session is not: add it to `_sessions`, and to the tables of [[Vault Format]] when it leads to a new state.

The app recognizes the versions made from its own by their activity log. `VaultLogTests` checks that on vaults written by Core: when it fails after a change of the log's format, `VaultLog` has to follow, else each session ends with a conflict copy.

### Naming conventions

- Models/Utils tests: `*UnitTests` classes and `CaseNN_…` method names.
- GUI tests: `*Tests` classes, descriptive method names, `[TestInitialize]` / `[TestCleanup]` via `ViewModelTestServices` (Presentation) or `GuiTestServices` (WPF host).
- `TestDatabaseGenerator` is a `[TestMethod]` in Multiplateform (`GenerateNewDatabase`); it writes a sample vault under the test output and runs with `dotnet test` on Windows and Linux CI.

```bash
dotnet test Upsilon.Apps.Passkey.Windows.slnx --settings coverage.runsettings
dotnet test Upsilon.Apps.Passkey.Linux.slnx
dotnet test UnitTests/Presentation/UnitTests.Presentation.csproj
dotnet test Upsilon.Apps.Passkey.Windows.slnx --filter "FullyQualifiedName~UnitTests.Windows.Gui"
```

### Coverage

`coverage.runsettings` measures **Core** (the vault assembly) and **Presentation** (the host-agnostic ViewModels shared by the clients). Utils (crypto, password factory) is a separate assembly and is not in that gate. The WPF assembly is excluded. Windows and Linux CI fail the build if line coverage of `Upsilon.Apps.Passkey.Core` **or** of `Upsilon.Apps.Passkey.GUI.Presentation` drops below **90%**: the threshold applies to each assembly on its own, so one cannot hide the other. Each test project writes its own Cobertura report, so the gate (`scripts/Test-Coverage.ps1`) merges them: a line counts as covered when any test project covers it. Do not lower that gate without an explicit discussion in the pull request.

Locally, `run_code_coverage.bat` (and Windows CI) write TRX / Cobertura output under `_testResult/` (gitignored). The same path is set in `coverage.runsettings` (`<ResultsDirectory>`). All three test projects set `RunSettingsFilePath` to that file so Visual Studio Test Explorer and a plain `dotnet test` pick it up without a manual menu selection.

Linux CI builds Interfaces + Utils + Core + Presentation, runs the Multiplateform and Presentation tests on `Upsilon.Apps.Passkey.Linux.slnx`, and enforces the same **90%** Core and Presentation coverage gates.

## GitHub Actions

Windows, Linux and MAUI build workflows run on push to `master` and on pull requests. CodeQL runs on **every** push (any branch) and on pull requests, plus a weekly schedule. `release.yml` publishes a GitHub Release for each component tag (see [Cutting a GitHub Release](#cutting-a-github-release)).

| Workflow | What it does |
| -------- | ------------ |
| `.github/workflows/csharp-dotnet-windows.yml` | Restore, **versions.json sync check**, Debug + Release build, tests with Cobertura, **90% Core + Presentation line-coverage gates** |
| `.github/workflows/csharp-dotnet-linux.yml` | Restore, **versions.json sync check**, Debug + Release build of the Linux solution (Interfaces + Utils + Core + Multiplateform + Presentation tests); `dotnet test` with the **90% Core + Presentation line-coverage gates** |
| `.github/workflows/csharp-dotnet-maui.yml` | MAUI host (`Upsilon.Apps.Passkey.MAUI.slnx`), with a pinned SDK and workload set. Android job (Linux runner) and Windows job: **locked restore** (a missing or stale lock file fails the job and is uploaded regenerated as an artifact), NuGet vulnerability audit, Debug + Release build of the project for that platform |
| `.github/workflows/release.yml` | On `interfaces-v*`, `utils-v*`, `core-v*` and `wpf-v*` tags: checks the tag against `versions.json`, versions check, Release build + tests of `Upsilon.Apps.Passkey.Windows.slnx`, `Sync-Versions.ps1 -PublishOnly` for that component, then `gh release create` with the assets and their `.sha256` |
| `.github/workflows/codeql.yml` | CodeQL on a Release build of production projects (test projects removed from the solution for the trace); weekly scan; SARIF filtered for `bin`/`obj`/`*.g.cs`; the MAUI host is analyzed per platform (Android, Windows) under its own category, with the C# generated from XAML filtered too; another job scans the GitHub Actions workflow files themselves (no build) |
| `.github/workflows/publish-wiki.yml` | On `Wiki/**` changes to `master`: publish the `Wiki/` folder to the GitHub Wiki |

### Cutting a GitHub Release

1. Edit [`versions.json`](https://github.com/YassinLokhat/Upsilon.Apps.Passkey/blob/master/versions.json) (version and dependency ranges for the packages you ship).
2. Run `.\scripts\Sync-Versions.ps1 -SyncOnly` and commit the updated `.csproj` / docs.
3. Merge to `master` and wait for Windows / Linux / CodeQL to pass.
4. Tag **each** package you ship and push the tags; `release.yml` creates each GitHub Release:

```bash
# Examples — use the versions from versions.json
git tag interfaces-v2.1.0 && git push origin interfaces-v2.1.0
git tag core-v2.1.0 && git push origin core-v2.1.0
git tag wpf-v2.1.0 && git push origin wpf-v2.1.0
```

The tag should match `versions.json` for that component. A `-` suffix can mark a GitHub Release as a prerelease. Do not reuse a tag.

WPF assets are named `Upsilon.Apps.Passkey.GUI.WPF-{version}-win-x64.zip` (not a generic Passkey zip). Library releases attach a `.nupkg`. Each Release notes file lists dependency ranges from `versions.json`.

Local dry-run (all shippable packages into `_artifacts/`): `.\scripts\Sync-Versions.ps1`.

See [`CONTRIBUTING.md`](https://github.com/YassinLokhat/Upsilon.Apps.Passkey/blob/master/CONTRIBUTING.md#cutting-a-release).

Dependabot is configured for the **`github-actions`** ecosystem (pinned workflow SHAs). For NuGet, only the MAUI host gets security fix pull requests, through a Dependabot rule limited to `GUI/MAUI` (see [`CONTRIBUTING.md`](https://github.com/YassinLokhat/Upsilon.Apps.Passkey/blob/master/CONTRIBUTING.md#ci-pins-and-audits)). Test NuGet packages (MSTest, FluentAssertions) are not auto-bumped.

## What a change should add

* Tests for Core/Utils behaviour you change (crypto, vault lifecycle, import/export, alerts, persistence) — prefer Multiplateform when OS-independent
* ViewModel tests when you change GUI logic in `GUI/Presentation` (Presentation test project); the Windows test project is only for WPF host code
* README / SECURITY.md / `Wiki/` updates when you change a public contract, a threat-model assumption, or a user-visible security behaviour

See [[Contributing]].
