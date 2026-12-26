# Ofzza.SelfManagedService

Lets one .NET program run as a Windows service or from the command line, and install, start, stop and remove itself as a service.

## Use

```csharp
using Microsoft.Extensions.DependencyInjection;
using Ofzza.SelfManagedService;

return await ServiceProgram.RunAsync(args, new()
{
  Name = "example",
  DisplayName = "Example service",
  Description = "Shows how a self-managed service works.",
}, builder => builder.Services.AddHostedService<Worker>());
```

`Worker` is a normal [`BackgroundService`](https://learn.microsoft.com/dotnet/core/extensions/workers), and `builder` a normal `HostApplicationBuilder`, so logging, settings and dependency injection work as in any other .NET program.

| Command line                   | What it does                                                                        |
| ------------------------------ | ----------------------------------------------------------------------------------- |
| `example.exe`                  | Runs the work by hand. Ctrl+C ends it                                               |
| `example.exe --install [args]` | Installs the program as a service that starts with Windows, and starts it           |
| `example.exe --uninstall`      | Stops the service and removes it                                                    |
| `example.exe --start`          | Starts the installed service                                                        |
| `example.exe --stop`           | Stops it, until it is started again or Windows restarts                             |
| `example.exe --restart`        | Stops it and starts it again                                                        |
| `example.exe --status`         | Says whether it is installed and running. The only flag that needs no administrator |

- **Arguments given with `--install` are kept**, and passed to the service each time it starts: `example.exe --install --data D:\Data`. To change them, uninstall and install again. Never put a password or other secret there, as every user of the PC can read them.
- **The service runs the file it was installed from.** Do not move or delete that file while the service is installed, and keep it in a folder that only administrators can change. Otherwise others could replace it, and have their own code run with the service's rights.
- **The service runs as `LocalSystem`**, the account with the most rights on the PC.
- **The exit code** is 0 when it worked, 1 when it failed (also when the work ended with an error), and 2 when the flags make no sense together. Asking for something that is already so, such as stopping a stopped service, counts as worked.
- **On other systems**, running by hand works, and the management flags say that the system is not supported yet.

## Layout

| File                       | Holds                                                                          |
| -------------------------- | ------------------------------------------------------------------------------ |
| `ServiceProgram.cs`        | The public entry point, and running the work                                   |
| `ServiceDefinition.cs`     | The public description of a service                                            |
| `ManagementCommandLine.cs` | Splits the command line into a management flag and the program's own arguments |
| `ServiceCommands.cs`       | Decides what each management flag does, whatever the system                    |
| `ProgramEnvironment.cs`    | What the library needs from outside, so that tests can replace it              |
| `IServiceManager.cs`       | The services of one system. Everything specific to a system is behind it       |
| `WindowsServiceManager.cs` | The implementation for Windows, which calls Windows directly                   |
| `WindowsCommandLine.cs`    | Quotes the command line that Windows stores for a service                      |
| `ExitCodes.cs`             | The exit codes                                                                 |
