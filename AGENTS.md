# AGENTS.md

Guidance for AI coding agents when working in this repository.

## Keeping documentation and tests current

[WORKFLOW.md](./WORKFLOW.md) › "Documentation and tests" says when these are updated, and `PUBLISH.md` whenever the release process changes. In this project:

- **`README.md`** is the user-facing documentation: what the project is, how to get it, how to use it (`# Usage`), and how to develop it (`# Development`).
- **A project's own `README.md`** (`src/<Project>/README.md`, `tests/<Project>/README.md`, ...) holds the detailed documentation of that project: its file-level layout, public surface and design. A packable project's README is also the one shipped inside its package.
- **`CONTRIBUTE.md`** is the contributor-facing documentation: reporting issues, the contribution workflow and branching, and the architecture and glossary.
- **`AGENTS.md`** (this file, included by `CLAUDE.md`) is the agent-facing documentation: layout, commands, testing, conventions and gotchas. It summarises the rules and points at the READMEs. Do not copy README content in here, because copies drift. When a fact belongs in a README, put it there and link to it.

New or changed behaviour gets tests in the matching test project under `tests/`.

Concrete triggers:

| A change that ...                                                                  | ... requires updating                                                                                                                |
| ---------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------ |
| changes behaviour or code                                                          | the tests covering it                                                                                                                |
| adds, removes or changes public API                                                | `README.md` `# Usage` section, that project's README, and any example that demonstrates it                                           |
| adds, removes or renames a file, directory or project                              | that project's README layout, [Layout](#layout) below, the `README.md` path table, and `DotNetSelfManagedService.slnx` for a project |
| changes a build, test or pack command, the CI workflow, the TFM or the SDK         | [Commands](#commands) / [Continuous integration](#continuous-integration) below, and `# Development` in `README.md`                  |
| bumps a package version                                                            | `<Version>` in the project's `.csproj` **and** every `Version="<old>"` snippet in the READMEs and comments                           |
| changes packaging, the package contents, the release process or the publish target | `PUBLISH.md`                                                                                                                         |
| introduces, renames or retires a concept or term                                   | the glossary in `CONTRIBUTE.md`, and every identifier, comment and document using the term                                           |
| changes the branching model or contribution workflow                               | [WORKFLOW.custom.md](./WORKFLOW.custom.md), and `CONTRIBUTE.md`                                                                      |
| establishes a new convention, or hits a new gotcha                                 | [Code style](#code-style) / [Gotchas and known issues](#gotchas-and-known-issues)                                                    |
| resolves one of the known issues listed below                                      | remove it from [Gotchas and known issues](#gotchas-and-known-issues)                                                                 |

Any C# sample added to a README must compile against the current API. Check it in a scratch project (or a throwaway test) before committing.

## Project

Lets one .NET program run as a Windows service or from the command line, and install, start, stop and remove itself as a service. See [README.md](./README.md). It is MIT licensed, targets `net10.0`, is built with the .NET 10 SDK, and is not published yet.

Template: dotnet from ofzza/.templates @ v0.1.0-alpha.3

## Branching and commits

See [WORKFLOW.custom.md](./WORKFLOW.custom.md).

## Layout

```
DotNetSelfManagedService.slnx       Solution (slnx format): /src/, /tests/, /samples/ solution folders
src/                       Library and application projects, one directory per project
tests/                     Test projects, one per tested project (<Project>.Tests), and programs they install
samples/                   Sample projects demonstrating usage
scripts/pack.sh            Packs every packable project into artifacts/packages
global.json                Selects the test runner that xUnit v3 needs
icon.png                   The default package icon (packed from the repo root)
artifacts/                 Pack output, gitignored
.github/workflows/ci.yml   GitHub Actions CI
.github/dependabot.yml     Weekly dependency updates
.vscode/extensions.json    Recommended VSCode extensions: C# Dev Kit, TODO Highlight
.gitattributes             Pins text files to LF on every platform
README.md                  User documentation
WORKFLOW.md                How work is done here, generated by the ig-repo skill
WORKFLOW.custom.md         This project's own workflow rules: branching and commits
CONTRIBUTE.md              Contributor guide: reporting issues, workflow, branching, architecture and glossary
PUBLISH.md                 Pre-publish checklist and release steps
```

Each new project gets its own directory under `src/`, `tests/` or `samples/`, named after the project (`src/<Project>/<Project>.csproj`), is registered in the matching solution folder of `DotNetSelfManagedService.slnx`, and gets its own `README.md`. Keep the file-level layout in that README rather than in this tree.

## Commands

- `dotnet build DotNetSelfManagedService.slnx`: builds everything.
- `dotnet test --solution DotNetSelfManagedService.slnx`: runs every test project. A single project: `dotnet test --project tests/<Project>.Tests`.
- `./scripts/pack.sh [extra dotnet pack args, e.g. -p:Version=0.2.0]`: packs every project with `IsPackable=true`, in Release, into `artifacts/packages`.
- **Releasing:** follow `PUBLISH.md`: checklists before every publish, then version bump, tag, fast-forward `master`, pack and `dotnet nuget push`.

## Testing

xUnit v3 (`xunit.v3`, `xunit.runner.visualstudio` and `Microsoft.NET.Test.Sdk`), with `using Xunit` as a global `<Using>` in each test project.

- `RealServiceTests`, `RealAccountTests` and `RealSeveralServicesTests` install real Windows services, and the second also creates a local user. Never set `SELF_MANAGED_SERVICE_TESTS` on a developer's PC: only in a virtual machine or in CI.
- Each tested project gets its own test project, `tests/<Project>.Tests`, referencing it with a `ProjectReference`.
- Test methods are named as a sentence split by underscores: `Subject_Behaviour` / `Subject_Behaviour_AndMore`, e.g. `AnEmptyInput_ProducesNothing`.
- Tests carry comments explaining _why_ they exist when the name does not: a regression, an edge case, or a test guarding a gotcha (link it: `See AGENTS.md › <gotcha title>`).
- Tests must be deterministic across machines and runtimes: use `CultureInfo.InvariantCulture`, never an unseeded `System.Random`, and never depend on the current time, the time zone or `Environment.NewLine`.

## Code style

There is no `.editorconfig` in this repository. Follow the surrounding code.

- 2-space indentation in C# and MSBuild/XML. File-scoped namespaces matching the folder. `ImplicitUsings` and `Nullable` enabled in every project.
- Classes are `sealed` unless designed for inheritance. Use `record`s for data, and `static` for stateless helpers. Prefer collection expressions (`[]`, `[a, b]`), `with` expressions, and expression-bodied members where short.
- Always pass `StringComparer.Ordinal` / `StringComparison.Ordinal` (or another explicit comparison) to string comparisons.
- XML doc comments (`<summary>`, `<remarks>`, `<see cref>`, `<inheritdoc />`) on public members, and on non-obvious private ones. Comments are full sentences explaining _why_, not _what_.
- MSBuild files: every non-obvious choice gets an explanatory `<!-- -->` comment saying what it does, and why the obvious alternative is wrong.
- Prose in READMEs and comments uses British spelling (serialise, initialiser, behaviour).

## Gotchas and known issues

- **Line endings are pinned to LF by `.gitattributes`.** Without it, a Windows checkout (`core.autocrlf=true`, the default on GitHub's Windows runners) converts text files to CRLF, and anything comparing against file contents or multi-line literals behaves differently per platform.
- **A project not listed in `DotNetSelfManagedService.slnx` is invisible to CI.** `dotnet build`/`test`/`pack` all run against the solution, so add every new project to it (`dotnet sln DotNetSelfManagedService.slnx add <path> --solution-folder <src|tests|samples>`).
- **xUnit v3 needs the Microsoft.Testing.Platform runner**, which `global.json` selects. Without it, `dotnet test` fails on the .NET 10 SDK. With it, the solution is passed as `--solution <path>`, not as a bare argument.
- **`Ofzza.SelfManagedService` is a namespace, so no type may have that name.** Code in another `Ofzza.*` namespace would find the namespace instead of the type. The entry point is therefore called `ServiceProgram`.
- **`$` separates a service from its instance** (`example$test`). Instances are found by the start of their name, so nothing else may use `$` in a service name.
- **The host hides a failed worker.** It logs the error and stops as if nothing was wrong, so `ServiceProgram` looks for failed workers itself to set the exit code. It also gives that code to Windows, which otherwise does not start the service again.
- **Never make the service wait for something that any user can create**, such as a named lock or a file. Any user could then keep it from starting. That is why a program run by hand looks for the service, and not the other way round.
- **Windows keeps the profile of a service's account in use until it is restarted**, also when the service is gone. Never delete a user before that: its folder then stays behind, in use, and Windows no longer knows about it.
- **All services of a program run from the same folder.** Whatever replaces or removes those files affects every installed service, also those that were not chosen with `--service`.
- **Only the first copy of a program can ask questions**, before Windows asks for approval. What was answered reaches the approved copy as arguments, and `ProgramEnvironment.CanAskForApproval` tells the two apart.
- **.NET reports a request that timed out as cancelled**, like work that was stopped. `ServiceProgram.Outcome` therefore looks at whether anybody had asked the program to stop by the time its work ended. As a service, `WindowsLifetime` knows that from Windows. The cancellation token of `RunAsync` says it as well, also for several services by hand. Only with Ctrl+C on a single service can work that ends itself on `ApplicationStopping` still win the race, which then only changes the exit code.
- **Every user can create directories in `C:\ProgramData`.** Only the owner says who made one, as names and markers can be copied, and only when a link is opened itself instead of followed. `WindowsDirectories.IsTrusted` checks both on one handle. Never use a directory there without it.
- **Of the callbacks of a cancellation token, the last one to register runs first.** So never wait for `ApplicationStopping` to read what another of its callbacks sets, see `Outcome.IsDecided`.
- **An `~old` folder in `Program Files` is always the good version.** It is renamed to `~done` once the new one has proven itself, and only then deleted. Never delete `~old` before that.
- **.NET puts pipes into the temporary folder on Linux, and limits the length of their path.** The tests of `ApprovedCopy` fail when `TMPDIR` points to a long path.
- **Windows hides the first ordinary window of a program that was started hidden**, as the approved copy is, whatever the program asks for. `WindowsHiddenStart` uses that up with a window nobody sees. A borderless window or one with an owner does not count, so it would not help.
- **The approved copy has no terminal.** Its `Console` leads nowhere, so everything goes through `ProgramEnvironment.Output` and `Error`, also from the callbacks of a program.
- **Never put a password into a text, an exception or a record.** `AccountCredentials` is a class for that reason, as a record prints all its values.
- **After `InstalledFiles.Remove`, the running program may have lost its own files**, so it can load no new assembly. Keep it the last step, and only write text after it.
- **Packing:**
  - Use `None Update`, not `None Include`, to pack a file the SDK's default glob already matches. Including it a second time fails with `NETSDK1022`.
  - A `PackagePath` for a single file should be the full destination path, not a directory. A path ending in a separator appends the file's project-relative path, which nests it (e.g. `build/build/...`).
  - `LICENSE.md` and `icon.png` live at the repository root, outside every project. Pack them with `<None Include="..\..\LICENSE.md" Pack="true" PackagePath="LICENSE.md" Visible="false" />` (and the same for `icon.png`).
- **The global NuGet cache keeps the first copy of a version it sees.** Re-packing the same version and restoring it again silently uses the stale copy, so consumer smoke tests use a private `NUGET_PACKAGES` folder (see `PUBLISH.md`).
- `.gitignore` ignores `.vscode/` but re-includes `settings.json`, `tasks.json`, `launch.json` and `extensions.json`. Any other `.vscode/` file must be re-included there before it can be committed.
- **`*.gitignore.*` files and `*.gitignore/` directories are local-only** (e.g. `TODO.gitignore.md`), a convention for keeping scratch files next to the code. `.gitignore` ignores them, so never commit them. They are for your own local notes: an agent's working files still go under `./.workflow/.temp/<topic>/` (see [WORKFLOW.md](./WORKFLOW.md) › "Working files").

## Continuous integration

`.github/workflows/ci.yml` runs on every pull request targeting `master` or `develop`, and on every push to either. It runs on an `[ubuntu-latest, windows-latest]` matrix with `fail-fast: false`. Steps: `dotnet restore DotNetSelfManagedService.slnx` → `dotnet build -c Release --no-restore` → `dotnet test --solution DotNetSelfManagedService.slnx -c Release --no-build` → `./scripts/pack.sh`. On Windows, the tests also install and remove a real service. The `.nupkg` and `.snupkg` files are uploaded as the `packages` artifact from the ubuntu leg, and a run that packs nothing is not an error. In-progress runs are cancelled only for pull requests, never for `master`.

`.github/dependabot.yml` opens weekly NuGet and github-actions updates against `develop`. All NuGet updates are grouped into one pull request. New major versions of packages are left out, as a person decides on those: for now, everything stays on .NET 10 (LTS).

**A workflow alone does not block merges.** To make it mandatory, set up branch protection on `master` / `develop` in the GitHub repo settings, with `CI / ubuntu-latest` and `CI / windows-latest` as required status checks. That is a repo setting, not a file in this repository.

---

## Workflow

Follow the workflow defined in [WORKFLOW.md](./WORKFLOW.md).

@WORKFLOW.md
