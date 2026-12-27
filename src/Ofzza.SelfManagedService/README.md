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
  Account = ServiceAccount.Limited,
}, builder => builder.Services.AddHostedService<Worker>());
```

`Worker` is a normal [`BackgroundService`](https://learn.microsoft.com/dotnet/core/extensions/workers), and `builder` a normal `HostApplicationBuilder`, so logging, settings and dependency injection work as in any other .NET program.

| Command line                   | What it does                                                                             |
| ------------------------------ | ---------------------------------------------------------------------------------------- |
| `example.exe`                  | Runs the work by hand. Ctrl+C ends it                                                    |
| `example.exe --install [args]` | Installs the program as a service that starts with Windows, and starts it, or updates it |
| `example.exe --uninstall`      | Stops the service and removes it                                                         |
| `example.exe --start`          | Starts the installed service                                                             |
| `example.exe --stop`           | Stops it, until it is started again or Windows restarts                                  |
| `example.exe --restart`        | Stops it and starts it again                                                             |
| `example.exe --status`         | Says whether it is installed and running                                                 |
| `example.exe --help`           | Shows what the program offers                                                            |

- **Flags can be written in the Linux and the Windows style**, in any capitals: `--install`, `-Install` and `/INSTALL` mean the same. `-h`, `-?` and `/?` also show the help. The slash only works on Windows, as `/install` is a normal path elsewhere. The library takes these names in every style, so a program cannot use them for something else.
- **Windows asks for approval** when a flag needs administrator rights and the terminal does not have them. The result appears in the same terminal. `--help`, `--status`, and flags that find nothing left to do, never ask.
- **`--install` copies the program** to `Program Files\<service name>`, where only administrators can change it, and the service runs from there. The original can be deleted afterwards. The whole folder of the program is copied, so keep it in a folder of its own. For a program built as a single file, only that file is copied.
- **`--install` over an installed version updates it.** Everything in the installed folder is replaced, so keep settings and data elsewhere, such as in `ProgramData`. If the new version does not start, or stops again within 5 seconds, the old one is put back.
- **Arguments given with `--install` are kept**, and passed to the service each time it starts: `example.exe --install --data D:\Data`. An update keeps them too, unless it is given new ones, which replace all of them. Never put a password or other secret there, as every user of the PC can read them.
- **`--uninstall` removes the service and its copy** of the program, but no data. When it is started from the installed folder, a few files are still in use, and Windows removes them at the next restart.
- **Windows starts the service again after a crash**, or when its work ends with an error: after 5 seconds, then 30 seconds, then every 5 minutes. A day without a crash starts the count over.
- **The service wins over running by hand.** While it runs, running the program by hand is refused, and a program that already runs by hand ends within a few seconds after the service starts. Set `AllowRunningNextToService` for a program that can do both at once. Instances do not get in each other's way.
- **`--help` wins over everything else** on the command line, so `--install --help` installs nothing. It shows the names, description and account from the definition. Describe the program's own arguments in `ArgumentsHelp`, as the library does not know them. That text is shown as it is.
- **The account of the service** is up to the program, see [Choosing an account](#choosing-an-account).
- **The exit code** is 0 when it worked, 1 when it failed (also when the work ended with an error), and 2 when the flags make no sense together. Asking for something that is already so, such as stopping a stopped service, counts as worked.
- **On other systems**, running by hand works, and the management flags say that the system is not supported yet.

## Choosing an account

Every program has to say which account its service runs as. There is no default, so that full rights are always a visible choice. By hand, the program runs as whoever starts it.

| `Account`                    | What it is                                                                       | Use it for                                           |
| ---------------------------- | -------------------------------------------------------------------------------- | ---------------------------------------------------- |
| `ServiceAccount.Limited`     | An account that Windows manages for this service. No password, and no extra user | Most services                                        |
| `ServiceAccount.FullRights`  | `LocalSystem`, which can do everything on the PC                                 | Services that manage the PC itself                   |
| `ServiceAccount.Custom(...)` | An existing account that the program provides                                    | Services that need a real user, or a network account |

**A limited service** can read most files, but only change those it was given access to. In Windows' security settings, its account is called `NT SERVICE\example`, or `NT SERVICE\example$test` for an instance. If a service works by hand but not when installed, missing access is the first thing to check. Windows creates a folder for the account in `C:\Windows\ServiceProfiles`, and keeps it when the service is removed. As the program may have stored something there, `--uninstall` only names it. Installing the service again uses the same folder.

**A custom account** comes from the program itself, as the library never creates, changes or deletes users:

```csharp
Account = ServiceAccount.Custom(
  getAccount: install =>
  {
    install.Output.WriteLine("Choosing the account...");
    return new AccountCredentials("someone", AskForPassword());
  },
  afterUninstall: uninstall => uninstall.Output.WriteLine($"{uninstall.AccountName} is no longer used.")),
```

- **`getAccount`** is only called when the service is installed for the first time, not when it is updated. It gets the arguments given with `--install`, and returns an account that exists by then, or `null` to cancel. If installing fails afterwards, for example because the password is wrong, everything is undone and `afterUninstall` is called.
- **`afterUninstall`** gets the arguments the service was started with, the ones given with `--uninstall`, and the name of the account. Delete an account here only if your program has created it, or you may delete somebody's own account.
- **Both have administrator rights, but no terminal.** Write to their `Output`, and ask for a password in a window. Never take a password as an argument, as arguments are kept and can be read by every user of the PC.
- **The account may log on as a service** from then on, as Windows demands. The library does not take that right away again, as another service may need it.
- **When the password of the account changes**, the service no longer starts. Uninstall it and install it again.

**An update** applies a change between `Limited` and `FullRights`. To change to or from a custom account, uninstall the old version first.

## Several instances

One program can be installed several times, for example a web server on port 80, and a test copy of it on port 5080. Allow it with `AllowInstances`, and take the name of the instance as a second parameter, to keep what the instances use apart:

```csharp
using Microsoft.Extensions.DependencyInjection;
using Ofzza.SelfManagedService;

return await ServiceProgram.RunAsync(args, new()
{
  Name = "example",
  DisplayName = "Example service",
  Account = ServiceAccount.Limited,
  AllowInstances = true,
}, (builder, instance) =>
{
  // null for the main service, or the name in lower case
  builder.Configuration["data"] ??= Path.Combine(@"D:\Example", instance ?? "main");
  builder.Services.AddHostedService<Worker>();
});
```

```powershell
.\example.exe --install --port 80                    # the main service
.\example.exe --install --instance test --port 5080  # an instance next to it
.\example.exe --status                               # lists both
.\example.exe --stop --instance test                 # only stops the instance
.\example.exe --instance debug --port 5081           # runs by hand as another instance
```

- **Every flag takes `--instance <name>`**, or `--instance=<name>`. Without it, a flag only affects the main service, except that `--status` lists the instances too. The main service does not have to be installed. Each instance has its own copy of the program, so updating or removing one leaves the others alone.
- **A name** has 1 to 32 letters, digits, `-` or `_`, and starts with a letter or digit. Capitals make no difference.
- **Windows knows the instance** as `example$test`, and shows it as "Example service (test)". The name of a service therefore cannot contain `$`.
- **Without `AllowInstances`**, `--instance` belongs to the program, like any other argument.

## Several services

One program can have several services, for example because they need different accounts. Describe them in a `ProgramDefinition`:

```csharp
using Microsoft.Extensions.DependencyInjection;
using Ofzza.SelfManagedService;

return await ServiceProgram.RunAsync(args, new ProgramDefinition
{
  Name = "example",
  DisplayName = "Example",
  Description = "Serves a web page, and does jobs.",
  AllowSeparateInstall = true,
  Services =
  [
    new()
    {
      Name = "web",
      Description = "Serves the web page.",
      Account = ServiceAccount.Limited,
      Configure = (builder, instance) => builder.Services.AddHostedService<Worker>(),
    },
    new()
    {
      Name = "jobs",
      Description = "Does the jobs.",
      Account = ServiceAccount.FullRights,
      Configure = (builder, instance) => builder.Services.AddHostedService<Worker>(),
    },
  ],
});
```

```powershell
.\example.exe                                # runs all services by hand, in one window
.\example.exe --service web                  # runs one of them by hand
.\example.exe --install                      # installs all services, or updates them and adds missing ones
.\example.exe --install --service web --port 81
.\example.exe --stop --service jobs
.\example.exe --uninstall                    # removes all services
```

- **Every flag affects all services**, or only one with `--service <name>`. If you only want some of them, name one each time you install.
- **Installing and removing them separately** has to be allowed with `AllowSeparateInstall`. Leave it off when the services are useless without each other.
- **Arguments go to the services that the flag affects.** `--install --port 81` replaces the arguments of all services, and `--install --service web --port 81` only those of `web`. Without arguments, each keeps its own.
- **All services share one copy of the program.** So `--install --service web` also updates the other installed services, which keep their arguments, and stay stopped if they were. If anything goes wrong, all go back to the old version, and services that were just added are removed. The copy is removed with the last service.
- **In a first installation**, a service that does not start is left installed, so that you can find out why. When one of the services has a custom account, everything is undone instead.
- **They start in the order in which you list them**, and stop in reverse. Nothing waits until one of them is ready, so each has to cope with the others not being there yet.
- **By hand**, each service has its own settings and dependency injection, as when Windows runs them, but all have the rights of whoever starts them. When one fails, all stop, and the exit code shows it.
- **Do not rename or drop a service lightly.** An update is refused while a service is installed that the new version does not have, and shows the command that removes it with the installed version. The same happens when a program goes from one service to several.
- **Windows knows the services** as `example.web` and `example.jobs`, and in an instance as `example.web$test`.
- **In a program with one service**, `--service` belongs to the program, like any other argument.

## Before and after installing

A program can ask questions before it is installed or uninstalled, and do its own part afterwards. All four are optional, and are set in the `ServiceDefinition` or the `ProgramDefinition`:

| Callback          | Runs                                                                            | Can do                                         |
| ----------------- | ------------------------------------------------------------------------------- | ---------------------------------------------- |
| `BeforeInstall`   | Before Windows asks for approval, in the terminal that the flag was given in    | Ask questions, change the arguments, or cancel |
| `AfterInstall`    | With administrator rights, when it was installed or updated and everything runs | Set up what the program needs besides services |
| `BeforeUninstall` | Like `BeforeInstall`, also when nothing is installed                            | Ask questions, change the arguments, or cancel |
| `AfterUninstall`  | With administrator rights, once the last service is gone                        | Clean up what the program has created itself   |

```csharp
BeforeUninstall = setup =>
{
  if (setup.InstalledNow.Count == 0 && !Directory.Exists(@"C:\ProgramData\Example"))
  {
    return null;
  }
  Console.Write("Delete the data too? [y/n] ");
  return Console.ReadLine() == "y" ? [.. setup.Arguments, "--remove-data"] : setup.Arguments;
},
AfterUninstall = setup =>
{
  if (setup.Arguments.Contains("--remove-data"))
  {
    Directory.Delete(@"C:\ProgramData\Example", recursive: true);
    setup.Output.WriteLine("Deleted the data.");
  }
},
```

- **The two before** return the arguments to go on with, or `null` to cancel, which gives the exit code 1. Answers have to become arguments, as the rest runs in a copy with administrator rights that has no terminal. They should change nothing yet, as something can still go wrong. With `--install`, the arguments are also kept for the service.
- **Never return a password**, as every user of the PC can read the arguments of a program. A custom account gets its password from [`getAccount`](#choosing-an-account).
- **Scripts cannot answer questions.** Accept an argument for each answer, and check `Console.IsInputRedirected` before you ask.
- **The two after** write to `setup.Output`, as `Console` may lead nowhere. When one of them fails, that is reported and the exit code is 1, but nothing is undone.
- **`InstalledBefore` and `InstalledNow`** name the installed services. An empty `InstalledBefore` means a first installation, otherwise it is an update.
- **`--uninstall` can be repeated.** Some things can only be deleted after a restart. When nothing is installed any more, `BeforeUninstall` decides: with `null`, nothing happens and nobody is asked for approval. Otherwise `AfterUninstall` runs again, to finish.

## Layout

| File                       | Holds                                                                          |
| -------------------------- | ------------------------------------------------------------------------------ |
| `ServiceProgram.cs`        | The public entry point, and running the work                                   |
| `ServiceDefinition.cs`     | The public description of a service                                            |
| `ProgramDefinition.cs`     | The public description of a program with several services                      |
| `ManagedProgram.cs`        | What the library works with, for one service and for several                   |
| `SetupContext.cs`          | What the callbacks before and after installing are told                        |
| `ManagementCommandLine.cs` | Splits the command line into a management flag and the program's own arguments |
| `ServiceCommands.cs`       | Decides what each management flag does, whatever the system                    |
| `ProgramEnvironment.cs`    | What the library needs from outside, so that tests can replace it              |
| `ServiceAccount.cs`        | The public choice of an account                                                |
| `WindowsAccounts.cs`       | How Windows names the accounts, and the right they need                        |
| `HelpText.cs`              | What `--help` shows                                                            |
| `InstalledFiles.cs`        | The copy in `Program Files`: installing, updating, going back and removing     |
| `ApprovedCopy.cs`          | Passes on what the copy with administrator rights says                         |
| `IServiceManager.cs`       | The services of one system. Everything specific to a system is behind it       |
| `WindowsServiceManager.cs` | The implementation for Windows, which calls Windows directly                   |
| `WindowsCommandLine.cs`    | Quotes the command line that Windows stores for a service                      |
| `ExitCodes.cs`             | The exit codes                                                                 |
