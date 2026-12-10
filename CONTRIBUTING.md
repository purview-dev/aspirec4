# Contributing to AspireC4.Hosting

Thank you for contributing! This guide covers the tools, conventions, and processes used in this repository.

---

## Table of contents

- [Prerequisites](#prerequisites)
- [Getting started](#getting-started)
- [Branding](#branding)
- [Just — task runner](#just--task-runner)
- [Code style — CSharpier](#code-style--csharpier)
- [Git hooks — Lefthook](#git-hooks--lefthook)
- [Commit messages](#commit-messages)
- [Tests](#tests)
- [Release guide](#release-guide)

---

## Prerequisites

| Tool | Purpose |
|---|---|
| [.NET SDK](https://dotnet.microsoft.com/download) (version from `global.json`) | Build and test |
| [Bun](https://bun.sh/) (version from `package.json` → `packageManager`) | Repository scripts and commit hooks |
| [just](https://just.systems/man/en/packages.html) | Task runner |
| [Lefthook](https://github.com/evilmartians/lefthook) | Git hooks |
| [Docker](https://www.docker.com/) | Integration tests, local diagram viewer |

After cloning, install all dependencies:

```sh
just init         # JS dependencies (Bun), NuGet packages, local tools, and Git hooks
```

See [Git hooks — Lefthook](#git-hooks--lefthook) for hook configuration.

---

## Getting started

```sh
just build        # Build the solution (Debug by default; `just build_configuration=Release build` for Release)
just test         # Run all tests (unit + integration)
just lint-check   # Check formatting
```

---

## Branding

Two distinct brands exist in this repository. Use them consistently:

| Brand | What it is | Examples |
|---|---|---|
| **AspireC4** | This library / plugin | `AspireC4.Hosting` NuGet package, `AspireC4DiagramOptions`, `IAspireC4Builder`, `AddAspireC4()` |
| **LikeC4** | The third-party visualisation tool this library integrates | `ghcr.io/likec4/likec4` container, `LikeC4Model`, `LikeC4DslGenerator`, `.c4` file format |

**Rules:**

- Public extension methods and user-facing types use the `AspireC4` prefix.
- Types that directly represent LikeC4 DSL concepts keep the `LikeC4` prefix.
- Never use `LikeC4` to refer to this library, and never use `AspireC4` to refer to the third-party tool.

---

## Just — task runner

`just` is the single entry point for all development tasks. Run `just` with no arguments to list all recipes.

### .NET

| Recipe | Description |
|---|---|
| `just restore` | Restore NuGet packages (`just ensure-tools` restores the local .NET tools) |
| `just build` | Build the solution with `build_configuration` (default: `Debug`; override with `just build_configuration=Release build`) |
| `just clean` | Clean build outputs |
| `just test` | **Run all tests** (unit + integration) |
| `just test-unit` | Run unit tests only |
| `just test-integration` | Run integration tests only: the C# AppHosts, then the polyglot AppHosts |
| `just test-apphosts` | Run the TypeScript, Go and Python sample AppHosts against the shared sample contract (needs the Aspire CLI, Docker, npm, Bun, Go and uv; missing tools skip) |
| `just lint-check` | Check formatting with CSharpier |
| `just lint-fix` | Auto-fix formatting with CSharpier |
| `just pack` | Pack NuGet artifacts into `artifacts/nuget/` |

### TypeScript

| Recipe | Description |
|---|---|
| `just ts-test` | Run the TypeScript test suite with Bun |
| `just samples-validate` | Check the TypeScript, Go and Python samples' Aspire version against `AspireAppHostVersion` |
| `just samples-validate-fix` | Rewrite the samples to the Aspire version in `AspireAppHostVersion` |
| `just go-restore` / `go-run` / `go-lint` | Generate, run, or format-check and vet the Go AppHost sample |
| `just py-restore` / `py-run` / `py-lint` | Generate, run, or lint (ruff) the Python AppHost sample |

### Container runtime tests (local only)

The sample AppHost uses `Purview.Containers.Aspire` to verify bind mounts before containers
start. Direct exporters and Mermaid tests use the same standalone resolver. Native Docker/Desktop
paths are tried first; on Windows, running WSL distributions provide verified `wslpath` candidates.
Docker connection/context/TLS settings are inherited unchanged. No WSL distribution is started.

For custom sharing layouts, set `CONTAINER_ENVIRONMENT_PATH_MAPPINGS` to a JSON object mapping client
roots to daemon roots. `CONTAINER_ENVIRONMENT_WSL_DISTRIBUTION` restricts WSL discovery to a running
distribution; `CONTAINER_ENVIRONMENT_PROBE_IMAGE` selects a preloaded/internal probe image.
These packages are owned by [Purview.Containers](https://github.com/purview-dev/containers), not AspireC4.
For local development before publication, pack that repository with `just pack`, then restore
AspireC4 using its `artifacts` directory as an additional NuGet source alongside nuget.org.
No sibling checkout or machine-specific feed is required after the pinned packages are published.
The [environment package README](https://github.com/purview-dev/containers/blob/main/src/src/Environment/Sdk/README.md) documents the reusable API, permissions
and limits. Remote hosts need real shared files; no stale snapshot fallback is applied. Docker credential
helpers configured on your machine must be installed and on `PATH`, including when the daemon is in WSL.

| Recipe | Description |
|---|---|
| `just test-e2e-docker` | Integration tests against the host Docker daemon |
| `just test-e2e` | Docker + all local CLI runtimes (npm, pnpm, yarn, bun, deno) |
| `just test-e2e-cli` | All local CLI runtimes only (npm, pnpm, yarn, bun, deno) |
| `just test-e2e-npm` | Single CLI runtime (also `-pnpm`, `-yarn`, `-bun`, `-deno`) |

### Diagrams

| Recipe | Description |
|---|---|
| `just diagrams` | Open the live LikeC4 diagram viewer for this repository |

### Filtering a single test

Tests run on Microsoft.Testing.Platform, so the filter is a tree-node path
(`/<assembly>/<namespace>/<class>/<test>`, `*` is a wildcard). `--filter` is the VSTest option and
matches nothing here.

```sh
dotnet test src/tests/AspireC4.UnitTests/AspireC4.UnitTests.csproj \
  --treenode-filter "/*/*/MyClassTests/*"

dotnet test src/tests/AspireC4.IntegrationTests/AspireC4.IntegrationTests.csproj \
  --treenode-filter "/*/*/MyClassTests/*"
```

---

## Code style — CSharpier

All C# code is formatted with [CSharpier](https://csharpier.com/), pinned to the version in `.config/dotnet-tools.json`. It is installed as a local .NET tool via `just restore`.

```sh
just lint-check   # Report formatting violations
just lint-fix     # Auto-fix formatting violations
```

CSharpier runs automatically on every `git commit` via Lefthook. Commits with formatting violations are rejected. Always run `just lint-fix` before committing if you have unsaved format changes, or configure your editor to format on save using the CSharpier extension.

**Do not pin a specific CSharpier version in `.csproj` files.** The version lives exclusively in `.config/dotnet-tools.json`.

---

## Git hooks — Lefthook

[Lefthook](https://github.com/evilmartians/lefthook) manages two hooks, configured in `.config/lefthook.yml`:

| Hook | What it does |
|---|---|
| `pre-commit` | Runs `just samples-validate` (`AspireAppHostVersion` against the TypeScript, Go and Python samples) `just lint-check` (CSharpier over the repo root) and `just ts-lint` (oxfmt over `apphost.mts`). Rejects the commit on any failure. |
| `commit-msg` | Runs `commitlint` to enforce [conventional commit](#commit-messages) format. |

Lefthook installs when you run `just init`. To verify it is active:

```sh
bunx lefthook install
```

If you need to bypass a hook temporarily (e.g., a work-in-progress commit you will amend):

```sh
git commit --no-verify -m "wip: ..."
```

Do not bypass hooks on commits intended for `main`.

---

## Commit messages

Commit messages must follow [Conventional Commits](https://www.conventionalcommits.org/) and are enforced by `commitlint` (via Lefthook). Rules are in `commitlint.config.mts`.

**Format:**

```
<type>(<optional scope>): <subject>

<optional body>

<optional footer>
```

**Allowed types:**

| Type | When to use |
|---|---|
| `feat` | New user-facing feature |
| `fix` | Bug fix |
| `refactor` | Code restructuring with no behaviour change |
| `perf` | Performance improvement |
| `test` | Adding or fixing tests |
| `docs` | Documentation only |
| `ci` | CI/CD workflow changes |
| `build` | Build system changes |
| `chore` | Maintenance, tooling, dependency updates |
| `style` | Formatting, whitespace (code not logic) |
| `revert` | Reverting a previous commit |
| `qol` | Quality-of-life improvement to the developer experience |

**Rules:**

- Subject must be lower-case, no trailing period, max 100 characters.
- Body lines max 100 characters.
- Breaking changes: append `!` after the type/scope, or add `BREAKING CHANGE:` in the footer.

```sh
# Good
feat(core): add image alias resolution for azure resources
fix: correct hmr port fallback on windows
chore(deps): bump aspire.hosting to 9.2.0

# Bad — upper-case subject, trailing period
Fix: Correct HMR port fallback on Windows.
```

---

## Tests

All tests in this repository **must use [TUnit](https://github.com/thomhurst/TUnit)**. Do not use xUnit, NUnit, or MSTest. Test projects declare just `<Project Sdk="Microsoft.NET.Sdk" />`; the SDK (Purview.BuildSdk) wires TUnit, TUnit.Mocks, and Bogus into them automatically.

### Key patterns

```csharp
// Test method
[Test]
public async Task Something_Should_DoX()
{
    var result = ComputeSomething();

    await Assert.That(result).IsEqualTo(expected);
}

// Setup / teardown
[Before(Test)]
public async Task SetUpAsync() { ... }

[After(Test)]
public async Task TearDownAsync() { ... }

// Shared class-level setup (used by integration tests)
[Before(Class)]
public static async Task ClassSetUpAsync(CancellationToken cancellationToken) { ... }

[After(Class)]
public static async Task ClassTearDownAsync(CancellationToken cancellationToken) { ... }
```

### Mocking

Use [TUnit.Mocks](https://github.com/thomhurst/TUnit) for mocking. Also wired in automatically by the SDK. Mock an
interface or type via its `.Mock()` extension and configure members with `.Returns(...)`:

```csharp
var config = IConfiguration.Mock();
config.Item("AppHost:BrowserToken").Returns("value");
```

### Project structure

| Project | What to test here |
|---|---|
| `AspireC4.UnitTests` | `LikeC4ModelBuilder`, `LikeC4DslGenerator`, annotations, options — no Docker required |
| `AspireC4.IntegrationTests` | Full Aspire lifecycle: container startup, file generation, endpoint availability |
| `EntityFrameworkCore.UnitTests` | d2 model builder, d2 DSL generator and descriptor loader — no Docker required |
| `EntityFrameworkCore.Analyzers.UnitTests` | EF model generator, plus the generator→assembly→AppHost round-trip |
| `SourceGenerators.UnitTests` | The registry/DSL strict-validation generator |
| `Repository.UnitTests` | Repository-level rules, including the authored skills in `skills/`. Also runs the TypeScript suite via `bun test`, because Purview.Build has no JavaScript test module. |

The libraries and test projects multi-target `net10.0;net11.0` — Purview.BuildSdk's `Current` set of the
releases still in support. The two Roslyn components (`SourceGenerators` and
`EntityFrameworkCore.Analyzers`) get `netstandard2.0` from the SDK. The AppHost, the sample services and
the ModelDump tool are single-target and declare `net10.0` in their own project file, because Aspire
starts them with `dotnet run` and the tool ships once under `tools/`.

The C# 15 language version and the `Aspire.Hosting.AspireC4` namespace prefix live in
`src/Directory.Build.props`; the SDK is pinned in `global.json`. Never set
`TargetFramework`/`TargetFrameworks` in the directory-level props file — the SDK reads a project's TFM
from the project file text and a directory-level value shadows its list, which breaks `pack`. .NET 8
and .NET 9 are not supported, and package versions stay in the `10.0.x` servicing band to match the
lowest target framework. See [Toolchain and support matrix](docs/wiki/contributing/Toolchain.md) before changing any
of it.

Two versions in `Directory.Packages.props` are floors every consumer inherits: `AspireAppHostVersion` is the
Aspire minimum, and `RoslynCompilerVersion` is why consumers must build with the .NET 11 SDK. Raising
either is a breaking change, and [Requirements](docs/wiki/Requirements.md) is updated in the same commit.

Integration tests require Docker to be running. They pull `ghcr.io/likec4/likec4` on first run.

### CI behaviour

- Pull requests run the `PR` workflow (`.github/workflows/pr.yml`), which delegates to the `purview-dev/build`
  reusable `purview-build.yml` to build, lint and pack the solution, then runs one test job per test project
  (a matrix) so the suite does not share a single job timeout.
- The `PR checks` job in that workflow depends on every other PR job and fails unless all of them
  succeeded. Branch protection requires that one check only; a new PR job joins it through `needs`.
- A push to `main` triggers the release workflow — see [Release guide](#release-guide).

---

## Release guide

The version in `package.json` is maintained manually and is the sole version source used by the release pipeline. Versions must use valid SemVer, including an optional prerelease suffix when required.

### Preparing a release

1. Choose an unused version and update `package.json`.
2. Use conventional commit subjects for noteworthy changes:
   - `feat:` for features
   - `fix:` for bug fixes
   - `perf:`, `refactor:`, or `revert:` for other noteworthy changes
3. Commit the version update and merge or push it to `main`.

Commits beginning with `chore:`, `build:`, `ci:`, `test:`, `docs:`, or `style:` are intentionally omitted from release notes. When no noteworthy commits exist, the release notes contain "Improvements ongoing."

### Running the release pipeline

The pipeline is driven by the `Purview.Build` tool through `just`:

```sh
just pipeline-release        # restore, build, lint, tests, pack, publish, GitHub release
just pipeline-local-release  # Same but to a local NuGet feed (use forward slashes in paths)
```

### CI release workflow

A push to `main` triggers `.github/workflows/release.yml`, which calls the `purview-dev/build/actions/purview-release` composite action with `release-mode: NuGet` — the action rather than a reusable workflow, because nuget.org Trusted Publishing matches the caller's own workflow file. It:

1. Evaluates release eligibility and reads the version from `package.json`. An already-released `v<version>` finishes green; a policy violation fails the job.
2. Builds the solution and runs the tests selected by `Build:TestFilter` in `.config/purview-build.json`.
3. Packs the NuGet packages using the exact manual version.
4. Publishes the packages to nuget.org with `--skip-duplicate`, so a re-run after a partial failure is safe.
5. Creates the `v<version>` tag and a GitHub Release with notes generated by GitHub. Packages are not attached to the release; download them from nuget.org.

[Release Flow](docs/wiki/contributing/Release-Flow.md) owns the pipeline detail.
