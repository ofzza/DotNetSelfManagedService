# SelfManagedService

[![NuGet](https://img.shields.io/nuget/vpre/Ofzza.SelfManagedService)](https://www.nuget.org/packages/Ofzza.SelfManagedService/)

Lets one .NET program run as a Windows service or from the command line, and install, start, stop and remove itself as a service.

---

Jump to section:

- [Get SelfManagedService](#get-selfmanagedservice)
- [Usage](#usage)
- [Development](#development)
- [Contributing](#contributing)

# Get SelfManagedService

SelfManagedService is not published yet. It will be available as a NuGet package:

```sh
$ dotnet add package Ofzza.SelfManagedService
```

Requires `net10.0` or later.

# Usage

There is nothing to use yet. The library is being written.

# Development

Requires the .NET 10 SDK.

| Path              |                                                          |
| ----------------- | -------------------------------------------------------- |
| `src/`            | Library and application projects                         |
| `tests/`          | Test projects                                            |
| `samples/`        | Sample projects demonstrating usage                      |
| `scripts/pack.sh` | Packs every packable project into `artifacts/packages`   |
| `PUBLISH.md`      | Release checklists and the steps to publish to nuget.org |
| `icon.png`        | The package icon                                         |
| `global.json`     | Selects the test runner that xUnit v3 needs              |

- `dotnet build DotNetSelfManagedService.slnx` - builds every project.
- `dotnet test --solution DotNetSelfManagedService.slnx` - runs every test project.
- `./scripts/pack.sh` - packs every packable project, in Release, into `artifacts/packages`. Extra arguments are passed on to `dotnet pack`, e.g. `./scripts/pack.sh -p:Version=0.2.0`.

GitHub Actions runs restore, build, test and pack on every pull request targeting, and every push to, `master` or `develop`, on both Ubuntu and Windows.

# Contributing

For reporting issues, contribution workflow and branching, see [CONTRIBUTE.md](./CONTRIBUTE.md).
For releasing a version, see [PUBLISH.md](./PUBLISH.md).

MIT - see [LICENSE.md](./LICENSE.md).
