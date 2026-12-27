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

Give your program's `Main` to the library, with the name of the service and the work it does:

```csharp
using Microsoft.Extensions.DependencyInjection;
using Ofzza.SelfManagedService;

return await ServiceProgram.RunAsync(args, new ServiceDefinition
{
  Name = "example",
  DisplayName = "Example service",
  Description = "Shows how a self-managed service works.",
  Account = ServiceAccount.Limited,
}, builder => builder.Services.AddHostedService<Worker>());
```

The program then runs by hand, or manages itself as a service:

```powershell
.\example.exe              # run by hand
.\example.exe --install    # install as a service, and start it
.\example.exe --status     # also: --start, --stop, --restart
.\example.exe --help       # shows everything the program offers
.\example.exe --uninstall
```

The author of a program always chooses [which account](./src/Ofzza.SelfManagedService/README.md#choosing-an-account) its service runs as: one with few rights, one with full rights, or one of their own.

A program can also [ask questions and do its own part](./src/Ofzza.SelfManagedService/README.md#before-and-after-installing) before and after it is installed or uninstalled.

The same program can also be installed several times, as [separate instances](./src/Ofzza.SelfManagedService/README.md#several-instances) with their own names.

Every installed service [starts in a protected directory](./src/Ofzza.SelfManagedService/README.md#where-to-keep-files) of its own, where it can keep its files.

Windows asks for approval before a service is changed. `--install` copies the program to `Program Files`, and also updates an installed version. See the [library's README](./src/Ofzza.SelfManagedService/README.md) for all the details, and [samples/Example](./samples/Example/README.md) for a complete program, or [samples/SeveralServices](./samples/SeveralServices/README.md) for one with [several services](./src/Ofzza.SelfManagedService/README.md#several-services).

Only Windows services are supported for now. On other systems, the program can only be run by hand.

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
- `dotnet test --solution DotNetSelfManagedService.slnx` - runs every test project. The test that installs a real service is skipped unless it is [switched on](./tests/Ofzza.SelfManagedService.Tests/README.md).
- `./scripts/pack.sh` - packs every packable project, in Release, into `artifacts/packages`. Extra arguments are passed on to `dotnet pack`, e.g. `./scripts/pack.sh -p:Version=0.2.0`.

GitHub Actions runs restore, build, test and pack on every pull request targeting, and every push to, `master` or `develop`, on both Ubuntu and Windows.

# Contributing

For reporting issues, contribution workflow and branching, see [CONTRIBUTE.md](./CONTRIBUTE.md).
For releasing a version, see [PUBLISH.md](./PUBLISH.md).

MIT - see [LICENSE.md](./LICENSE.md).
