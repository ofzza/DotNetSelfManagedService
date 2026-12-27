# Ofzza.SelfManagedService

Lets one .NET program run as a Windows service or from the command line, and install, start, stop and remove itself as a service. It is made for work in the background, such as watching a folder or cleaning up old files.

## Use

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

`Worker` is a normal [`BackgroundService`](https://learn.microsoft.com/dotnet/core/extensions/workers), and `builder` a normal `HostApplicationBuilder`, so logging, settings and dependency injection work as in any other .NET program. The program does not call `builder.Build()` or `Run()` itself. A web server needs another kind of builder, so it has to run as a host of its own inside a hosted service.

| Command line                      | What it does                                                                             |
| --------------------------------- | ---------------------------------------------------------------------------------------- |
| `example.exe`                     | Runs the work by hand. Ctrl+C ends it                                                    |
| `example.exe --install [args]`    | Installs the program as a service that starts with Windows, and starts it, or updates it |
| `example.exe --uninstall`         | Stops the service and removes it                                                         |
| `example.exe --uninstall --purge` | Also deletes the files that it keeps                                                     |
| `example.exe --start`             | Starts the installed service                                                             |
| `example.exe --stop`              | Stops it, until it is started again or Windows restarts                                  |
| `example.exe --restart`           | Stops it and starts it again                                                             |
| `example.exe --status`            | Says whether it is installed and running                                                 |
| `example.exe --help`              | Shows what the program offers                                                            |

- **Flags can be written in the Linux and the Windows style**, in any capitals: `--install`, `-Install` and `/INSTALL` mean the same. `-h`, `-?` and `/?` also show the help. The slash only works on Windows, as `/install` is a normal path elsewhere. The library takes these names in every style, so a program cannot use them for something else.
- **Windows asks for approval** when a flag needs administrator rights and the terminal does not have them. The result appears in the same terminal. `--help`, `--status`, and flags that find nothing left to do, never ask.
- **`--install` copies the program** to `Program Files\<service name>`, where only administrators can change it, and the service runs from there. The original can be deleted afterwards. The whole folder of the program is copied, so keep it in a folder of its own. For a program built as a single file, only that file is copied.
- **`--install` over an installed version updates it.** Everything in the installed folder is replaced, so keep settings and data [elsewhere](#where-to-keep-files). If the new version does not start, or stops again within 5 seconds, the old one is put back. An update that was cut off, for example by a power failure, is made good by the next `--install`.
- **Arguments given with `--install` are kept**, and passed to the service each time it starts: `example.exe --install --data D:\Data`. An update keeps them too, unless it is given new ones, which replace all of them. Never put a password or other secret there, as every user of the PC can read them.
- **`--uninstall` removes the service and its copy** of the program, but keeps [its files](#where-to-keep-files), unless `--purge` is added. When it is started from the installed folder, a few files are still in use, and Windows removes them at the next restart. When it was cut off, use it again to remove the rest.
- **Stopping** can take up to 90 seconds before it counts as failed. .NET gives the work 30 seconds to end, unless the program sets another `ShutdownTimeout`.
- **Windows starts the service again after a crash**, or when its work ends with an error: after 5 seconds, then 30 seconds, then every 5 minutes. A day without a crash starts the count over. In that time, Windows calls the service stopped, and `--stop` warns that it may come back.
- **An error is whatever ends the work before somebody asks it to stop.** That includes a request that timed out, which .NET reports as cancelled, and a program that sets `Environment.ExitCode` before it stops itself. How the work ends after it was asked to stop makes no difference.
- **The service wins over running by hand.** While it runs, running the program by hand is refused, and a program that already runs by hand ends within a few seconds after the service starts. Set `AllowRunningNextToService` for a program that can do both at once. Instances do not get in each other's way.
- **`--help` wins over everything else** on the command line, so `--install --help` installs nothing. It shows the names, description and account from the definition. Describe the program's own arguments in `ArgumentsHelp`, as the library does not know them. That text is shown as it is.
- **The account of the service** is up to the program, see [Choosing an account](#choosing-an-account).
- **The exit code** is 0 when it worked, 1 when it failed (also when the work ended with an error), and 2 when the flags make no sense together. Asking for something that is already so, such as stopping a stopped service, counts as worked. So does `--status`, whatever the state is.
- **On other systems**, running by hand works, and the management flags say that the system is not supported yet.

## What is different as a service

- **Relative paths** mean another place. By hand they start at the directory of the terminal, and as a service at its [working directory](#where-to-keep-files). Give full paths with `--install`.
- **`appsettings.json` is read from the folder of the program**, both ways. That is also the content root.
- **There is no window**, so nobody sees the console. Windows keeps warnings and errors in the Application log, which the Event Viewer shows.
- **The account is another one**, so a program that works by hand may lack access as a service, see [Choosing an account](#choosing-an-account).
- **`%NAME%` in an argument** is replaced by Windows when it starts the service, if a system variable has that name.
- **Install from a folder that others cannot change**, such as your own Downloads folder. Whoever can change the program there decides what is installed.

## Where to keep files

`--install` gives every program protected directories, and a service starts in one of them. So a program that writes `log.txt` finds it there, and not in a folder of Windows:

```
C:\ProgramData\example\
  shared\        all instances
  main\          the main service
  $test\         the instance "test"
```

| Path               | As a service                       | By hand                       |
| ------------------ | ---------------------------------- | ----------------------------- |
| Current directory  | The working directory              | The directory of the terminal |
| `WorkingDirectory` | `main`, or the one of the instance | The directory of the terminal |
| `SharedDirectory`  | `shared`                           | The directory of the terminal |
| `Installed`        | Both of them again                 | Both of the installed service |

`configure` gets them as its second parameter:

```csharp
(builder, service) =>
{
  builder.Configuration["log"] ??= Path.Combine(service.WorkingDirectory, "log.txt");
  builder.Configuration["settings"] ??= Path.Combine(service.SharedDirectory, "settings.json");
  builder.Services.AddHostedService<Worker>();
}
```

- **Only administrators, Windows and the services themselves** can open them. Other users see that they exist, but not what is in them. Even an administrator needs a terminal with administrator rights.
- **All services of an instance share its working directory**, and the services of all instances share `shared`. So a service with full rights should not run programs or trust paths that it finds there, as a limited one could have put them there. Settings that only matter to one instance belong in its working directory, where a test instance cannot change them.
- **When somebody else already has a directory with that name**, it is left alone, and the program gets `example-` with eight random characters. So never build the path yourself. The library only uses a directory that belongs to the administrators, and that it has marked as its own.
- **A service does not start without its directories.** `--install` brings them back, but not what was in them.
- **They outlive updates and `--uninstall`**, unless they are empty. `--uninstall --purge` also deletes the files of the instance, and those in `shared` with the last instance. It works later too. When an uninstalled instance has left files, `shared` stays until those are purged as well.
- **To set something up by hand for the service**, use `service.Installed`. It is `null` when the service is not installed.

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
    return Task.FromResult<AccountCredentials?>(new("someone", AskForPassword()));
  },
  afterUninstall: async removed => await removed.Output.WriteLineAsync($"{removed.AccountName} is no longer used.")),
```

- **`getAccount`** is only called when the service is installed for the first time, not when it is updated. It gets the arguments given with `--install`, and returns an account that exists by then, or `null` to cancel. If installing fails afterwards, for example because the password is wrong, everything is undone and `afterUninstall` is called.
- **`afterUninstall`** gets the arguments the service was started with, the ones given with `--uninstall`, and the name of the account. Delete an account here only if your program has created it, or you may delete somebody's own account. It belongs to one service, unlike [`AfterUninstall`](#before-and-after-installing), which runs once for the whole program.
- **Both have administrator rights, but no terminal.** Write to their `Output`, and ask for a password in a window. Never take a password as an argument, as arguments are kept and can be read by every user of the PC.
- **The account may log on as a service** from then on, as Windows demands. The library does not take that right away again, as another service may need it.
- **When the password of the account changes**, the service no longer starts. Uninstall it and install it again.

**An update** applies a change between `Limited` and `FullRights`. To change to or from a custom account, uninstall the old version first.

## Several instances

One program can be installed several times, for example to watch one folder, and a test copy of it to watch another. Allow it with `AllowInstances`. Each instance has a [working directory](#where-to-keep-files) of its own. If something else has to differ too, the second parameter knows the instance:

```csharp
using Microsoft.Extensions.DependencyInjection;
using Ofzza.SelfManagedService;

return await ServiceProgram.RunAsync(args, new()
{
  Name = "example",
  DisplayName = "Example service",
  Account = ServiceAccount.Limited,
  AllowInstances = true,
}, (builder, service) =>
{
  // null for the main service, or the name in lower case
  builder.Configuration["title"] ??= service.Instance ?? "main";
  builder.Services.AddHostedService<Worker>();
});
```

```powershell
.\example.exe --install --folder D:\Inbox                     # the main service
.\example.exe --install --instance test --folder D:\Test      # an instance next to it
.\example.exe --status                                        # lists both
.\example.exe --stop --instance test                          # only stops the instance
.\example.exe --instance debug --folder D:\Debug              # runs by hand as another instance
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
  Description = "Sorts new files, and removes old ones.",
  AllowSeparateInstall = true,
  Services =
  [
    new()
    {
      Name = "watcher",
      Description = "Sorts every new file into a folder.",
      Account = ServiceAccount.Limited,
      Configure = (builder, service) => builder.Services.AddHostedService<Worker>(),
    },
    new()
    {
      Name = "cleaner",
      Description = "Removes files that are too old.",
      Account = ServiceAccount.FullRights,
      Configure = (builder, service) => builder.Services.AddHostedService<Worker>(),
    },
  ],
});
```

```powershell
.\example.exe                                # runs all services by hand, in one window
.\example.exe --service watcher              # runs one of them by hand
.\example.exe --install                      # installs all services, or updates them and adds missing ones
.\example.exe --install --service watcher --folder D:\Inbox
.\example.exe --stop --service cleaner
.\example.exe --uninstall                    # removes all services
```

- **Every flag affects all services**, or only one with `--service <name>`. If you only want some of them, name one each time you install.
- **Installing and removing them separately** has to be allowed with `AllowSeparateInstall`. Leave it off when the services are useless without each other.
- **Arguments go to the services that the flag affects.** `--install --folder D:\Inbox` replaces the arguments of all services, and `--install --service watcher --folder D:\Inbox` only those of `watcher`. Without arguments, each keeps its own.
- **All services share one copy of the program.** So `--install --service watcher` also updates the other installed services, which keep their arguments, and stay stopped if they were. If anything goes wrong, all go back to the old version, and services that were just added are removed. The copy is removed with the last service.
- **In a first installation**, a service that does not start is left installed, so that you can find out why. When one of the services has a custom account, everything is undone instead.
- **They start in the order in which you list them**, and stop in reverse. Nothing waits until one of them is ready, so each has to cope with the others not being there yet.
- **By hand**, each service has its own settings and dependency injection, as when Windows runs them, but all have the rights of whoever starts them. When one fails, all stop, and the exit code shows it.
- **Do not rename or drop a service lightly.** An update is refused while a service is installed that the new version does not have, and shows the command that removes it with the installed version. The same happens when a program goes from one service to several.
- **Windows knows the services** as `example.watcher` and `example.cleaner`, and in an instance as `example.watcher$test`.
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
AfterInstall = async setup => await setup.Output.WriteLineAsync($"Put your settings into {setup.SharedDirectory}."),
BeforeUninstall = async setup =>
{
  if (setup.Purge || setup.WorkingDirectory is null || Console.IsInputRedirected)
  {
    return setup.Arguments;
  }
  await setup.Output.WriteAsync("Delete its files too? [y/n] ");
  return Console.ReadLine() == "y" ? [.. setup.Arguments, "--purge"] : setup.Arguments;
},
```

- **All four can be `async`.** One that is not returns `Task.CompletedTask`, or `Task.FromResult<IReadOnlyList<string>?>(...)`. Only setting up the work with `configure` cannot be `async`, and is refused then.
- **The two before** return the arguments to go on with, or `null` to cancel, which gives the exit code 1. Answers have to become arguments, as the rest runs in a copy with administrator rights that has no terminal. They should change nothing yet, as something can still go wrong. With `--install`, the arguments are also kept for the service.
- **New arguments replace all that were kept**, also when `BeforeInstall` adds a single answer in an update. `InstalledArguments` has what each service was installed with, so return those too, or only ask when `InstalledBefore` is empty.
- **Never return a password**, as every user of the PC can read the arguments of a program. A custom account gets its password from [`getAccount`](#choosing-an-account).
- **Scripts cannot answer questions.** Accept an argument for each answer, and check `Console.IsInputRedirected` before you ask.
- **The two after** write to `setup.Output`, as `Console` may lead nowhere. When one of them fails, that is reported and the exit code is 1, but nothing is undone. `AfterInstall` runs after the services have started, and not at all when one of them did not start, so it should not matter if it runs again later.
- **`WorkingDirectory` and `SharedDirectory`** say where the installed services keep their files, or are `null` as long as they do not exist, as before a first installation. Before approval, the program can usually not look inside.
- **`BeforeUninstall` can add `--purge`** to what it returns, and sees in `Purge` whether it was given. With `null`, nothing is deleted. `AfterUninstall` runs while the files are still there.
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
| `ServiceContext.cs`        | What a service is told when its work is set up                                 |
| `ServiceDirectories.cs`    | Finds, creates and deletes the directories where services work                 |
| `IProtectedDirectories.cs` | Directories with rights on one system                                          |
| `WindowsDirectories.cs`    | The implementation for Windows                                                 |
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
| `WindowsHiddenStart.cs`    | Lets windows be seen that the program opens in its approved copy               |
| `WindowsLifetime.cs`       | Remembers that Windows has asked the service to stop                           |
| `ExitCodes.cs`             | The exit codes                                                                 |
