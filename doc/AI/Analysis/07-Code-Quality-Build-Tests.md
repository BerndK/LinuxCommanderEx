# 07 – Code Quality, Build and Tests

## 1. Coding guidelines

| Guideline | Open point |
|-----------|------------|
| Private fields without `_` ([.editorconfig](../../../.editorconfig)) | Nearly all classes use `_field`; `CommandExecutorProvider` and `MainWindow` mix styles. Adapt the rule to the code |
| Block-scoped namespaces (`.editorconfig`) | Nearly all files use file-scoped namespaces. Adapt the rule |
| 2 spaces | [RemoteSystemConfigService.cs](../../../src/LinuxCommanderEx.Core/Configuration/RemoteSystemConfigService.cs) uses 4 |
| English comments | `// Layout-Konfiguration` in [RemoteSystemEditDialog.cs](../../../src/LinuxCommanderEx.Tui/Views/RemoteSystemEditDialog.cs) |
| FluentAssertions for unit tests | 21 test files still use NUnit's `Assert` for at least some checks |

## 2. Dead code and leftovers

- **Commented-out code:** old `ExecuteAndParse*` methods in the Local, SSH and TestData executors, the old lock in `SshCommandExecutor`, and large blocks in `MainWindow`.
- **Unused code:** `WelcomeView`, `TuiHelper.CalcContentSize` (with one of the two compiler warnings), the icon themes, `ShortcutsConfig`, `RemoveUserFromGroupAsync`, the `Raw` parser variants, and `LocalCommandExecutor._logger`.
- **Unrelated usings** in [TuiHelper.cs](../../../src/LinuxCommanderEx.Tui/Infrastructure/TuiHelper.cs), e.g. `System.Runtime.InteropServices.JavaScript`.
- **Wrong namespace:** `IconThemes.cs` uses `LinuxCommanderEx.UI.Theme` of the deleted project.
- **`src/old_projects.7z`** (28 MB) is tracked in Git. The old projects are in the history anyway. Deleting the file helps new checkouts, but the repository only gets smaller by rewriting the history.
- **`doc/RemoteVsLocal.md`** is empty.
- **`TestApp`** is a playground. Move it to `samples/` or remove it from the solution.

## 3. Documentation drift

| Document | Problem |
|----------|---------|
| [BUILD.md](../../../BUILD.md) | Completely outdated: .NET 9, the deleted project `LinuxCommanderEx.UI`, publish profiles that do not exist, and the options `--UseTestData`, `--remote`, `--function` and `--Theme`, which do not exist |

## 4. Build

- The banner of the target `DisplayOSVariables` appears in each build.

## 5. Tests

504 tests pass, and all feature services have tests. Open gaps:

| Gap | Recommendation |
|-----|----------------|
| Linux-only tests are not part of a normal run on Windows | Run them in CI on Linux. The `[Explicit]` ones need an SSH server, e.g. in a container |
| Samples are written in the test code, usually for one version of a tool | Record real output of Debian, Fedora, openSUSE, Arch and Alpine as files, and run the parsers with all of them |
| `LocalCommandExecutor` has no direct tests | Input, exit codes, cancellation and special characters, on Linux |
| No UI tests | At least start each view with test data. The `tui-test` skill already does this manually |
