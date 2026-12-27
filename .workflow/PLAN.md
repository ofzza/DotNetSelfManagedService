# Plan

`approved 2026-12-26`, revised (_`R2`_, _`R4`_, _`R6`_, _`R7`_, _`R9`_) and approved again 2026-12-27: the segments _`P1`_, _`P4`_, _`P2`_, _`P3`_, _`P6`_, _`P5`_, _`P7`_ and _`P8`_. Each segment is planned, built and tested before the next.

_`R2`_ 2026-12-26: _`P4`_ is added. The order is now _`P1`_, _`P4`_, _`P2`_, _`P3`_. Caused by _`D24`_.

_`R4`_ 2026-12-26: _`P3`_ is now only about accounts, and leaves users to the program. Several services moved to _`P5`_. The order is now _`P1`_, _`P4`_, _`P2`_, _`P3`_, _`P5`_. Caused by _`D38`_.

_`R6`_ 2026-12-26: _`P6`_ (help) is added, and _`P5`_ is planned in detail. The order is now _`P1`_, _`P4`_, _`P2`_, _`P3`_, _`P6`_, _`P5`_. Caused by _`D51`_ (SPEC.md).

_`R7`_ 2026-12-26: _`P7`_ (before and after installing) is added, last in the order. Caused by _`O4`_ and _`O6`_.

_`R9`_ 2026-12-27: _`P8`_ (what the review found) is added, and _`P9`_ (a safe data folder) follows it, to be planned in detail afterwards. Caused by the review of the whole library.

_`R11`_ 2026-12-27: _`P9`_ is planned in detail, as directories to work in instead of a data folder. Caused by _`D88`_ (SPEC.md).

They are steps 3.1 (_`P1`_), 3.4 (_`P4`_), 3.2 (_`P2`_), 3.3 (_`P3`_), 3.6 (_`P6`_) and 3.5 (_`P5`_) of the plan of the FamilyLinkWindows repository.

## _`P1`_: One self-managed service

`implemented 2026-12-26`, approved 2026-12-26

Fulfils _`S1`_ for a single service.

- _`D6`_ (refined by _`D23`_): without a management flag, the work runs, and Ctrl+C ends it. Two different management flags at once are refused.
- _`D7`_ (refined by _`D14`_, changed by _`D17`_): `--install` makes the service start with the system, and starts it right away. `--uninstall` stops it first.
- _`D8`_ (live): services are created and removed by calling Windows directly. Rejected: `sc.exe`, as its errors are text in the PC's language, and a service user's password would show on its command line.
- _`D9`_ (refined by _`D17`_): the program's own arguments given with `--install` are kept, and passed to the service each time it starts. The README warns against putting secrets there. Rejected: refusing them.
- _`D10`_ (changed by _`D13`_): without administrator rights, changing anything fails with a clear message.
- _`D11`_ (live): the exit code is 0 when it worked, and not 0 when it failed.
- _`D12`_ (live): the test that installs a real service is skipped unless it is switched on. It runs in a virtual machine and in CI.

Works when the example program can be installed, restarted with Windows, stopped, started and removed in the virtual machine, using only its own flags.

## _`P4`_: Several instances of one service

`implemented 2026-12-26`, approved 2026-12-26. Built before _`P2`_, as the folders, updates and running by hand in _`P2`_ depend on the instance.

One program can be installed several times under different names, for example a web server on port 80, and a test copy of it on port 5080. Serves _`D31`_ (SPEC.md).

### Decisions

- _`D24`_ (live): the author switches instances on in the service definition (`AllowInstances`), as the program has to keep their ports, data and logs apart. While it is off, `--instance` belongs to the program, like any other argument.
- _`D25`_ (live): `--instance <name>` or `--instance=<name>` chooses the instance, together with any management flag, or when running by hand. It can be written in the same styles as a management flag (_`D23`_, which is built in this step too). A name has 1 to 32 letters, digits, `-` or `_`, and capitals make no difference. A missing name, or two names, are refused. Rejected: `--name`, which many programs use themselves.
- _`D26`_ (live): the instance `test` of the service `example` is known to Windows as `example$test`, and shown to people as `Example service (test)`. So a service name cannot contain `$` itself.
- _`D27`_ (live): the instance is passed to the service at each start. The program gets it when it sets up its work, as a second parameter next to the builder, so that it can choose its port or folder. Programs without instances keep using the builder alone.
- _`D28`_ (live): without `--instance`, a flag only affects the main service, which does not have to be installed for an instance to be. The exception is `--status`, which lists the main service and all installed instances. `--uninstall` of the main service names the instances that are left.

### Tests and documentation

- The decisions are tested on every system, with the stand-in for Windows.
- The test with a real service also installs an instance next to the main service, checks that both run with their own arguments, and removes one without touching the other.
- Updated: both READMEs, the example (which allows instances), the Glossary (Instance, Main service) and `AGENTS.md`.

Works when the main service and an instance of the example run side by side in the virtual machine, and each can be stopped, started and removed without affecting the other.

## _`P2`_: Easy and safe to install

`implemented 2026-12-26`, approved 2026-12-26

Asks for administrator approval, copies itself to `Program Files`, updates an installed version, starts again after a crash, and never runs next to the service. Serves _`S1`_.

### Decisions

- _`D13`_ (refined by _`D33`_, changes _`D10`_): without administrator rights, a flag that changes something shows Windows' approval prompt, and its result appears in the same terminal, with the same exit code. When the prompt is declined, or Windows cannot show one, it fails with a clear message. `--status` never asks. Rejected: showing the result in a second window, which stays the fallback if the spike fails.
  - Evidence. Spike 2026-12-26, in the virtual machine: the approved copy could reach the program that started it both by writing to its terminal and through a named pipe, and its exit code came back. Text written straight to the terminal was missing from a redirected output file, and text sent through the pipe was not. Declining the prompt is reported with its own error code (1223).
- _`D14`_ (refined by _`D29`_, refines _`D7`_): `--install` copies the program to `Program Files\<service name>`, and the service runs from there. The original can be deleted afterwards.
- _`D15`_ (live): the whole folder of the program is copied, or only the program file when it was built as a single file. Rejected: supporting single files only, as the service of FamilyLinkWindows needs a folder.
- _`D16`_ (live): when the service is not installed, but its folder in `Program Files` already exists and is not empty, `--install` refuses and names the folder, instead of overwriting files that may not be its own.
- _`D17`_ (live, changes _`D7`_, refines _`D9`_): `--install` over an installed version updates it: it stops the service, replaces the files and starts it. The old arguments are kept, unless new ones are given, which replace all of them. When the new version does not start, or stops again within 5 seconds, the old version is put back and started, and the update counts as failed. Rejected: no way back, and uninstalling first.
- _`D18`_ (live): an update replaces everything in the installed folder. The README tells programs to keep settings and data elsewhere, such as in `ProgramData`. The library itself neither creates nor deletes data.
- _`D19`_ (live): `--uninstall` also removes the installed folder. A program cannot delete its own files while it runs, so when it is started from the installed folder, Windows removes what is left at the next restart. Installing again before that restart works.
- _`D20`_ (changed by _`D30`_): the service wins over running by hand. Running by hand is refused while the service runs, and ends by itself within a few seconds when the service starts. For those few seconds both can run. Two copies run by hand are not prevented. Rejected: a system-wide lock, which any user could take to keep the service from starting.
- _`D21`_ (replaced by _`D23`_): an argument that is a management flag except for its dashes, slashes or capitals, such as `//install` or `-Install`, is refused, and the right flag is shown. Misspellings, such as `--instal`, still belong to the program. After `--install`, the program's own arguments are not checked.
- _`D22`_ (live): Windows starts the service again after a crash: after 5 seconds, then 30 seconds, then every 5 minutes. A day without a crash starts the count over. Work that ends with an error counts as a crash. `--stop` does not.
  - Evidence. Spike 2026-12-26, in the virtual machine, with 3 restarts allowed: failed work that ended the program normally was not started again. When it reported an exit code to Windows, it was started again all 3 times. Ending abruptly also worked, but slower. A service stopped by hand stayed stopped.
- _`D23`_ (live, replaces _`D21`_, refines _`D6`_): a management flag is its name in any capitals, with `--`, `-` or `/` in front: `--install`, `-Install` and `/INSTALL` mean the same. `/` counts only on Windows, as `/install` is a normal path on Linux. Other prefixes, such as `//install`, are refused, and the right flag is shown. Misspellings, such as `--instal`, still belong to the program. The documentation uses `--install`, and names the other styles once.
- _`D29`_ (live, refines _`D14`_): each instance has its own copy, in `Program Files\<service name>$<instance>`, so that updating or removing one never affects another.
- _`D30`_ (live, changes _`D20`_): the author can allow running by hand next to the service (`AllowRunningNextToService`), for example for a second web server on another port. By default it is refused. Only the service of the same instance counts, so `--instance debug` by hand is not refused because the main service runs.
- _`D33`_ (live, refines _`D13`_): the approved copy sends its result through a named pipe to the program that started it, which prints it, so redirecting the output works too. It never lets that program use its administrator rights. Rejected: writing straight to the terminal, as redirected output misses it.

### Spike

Done on 2026-12-26: both premises hold, see the evidence under _`D13`_ and _`D22`_. Neither fallback is needed.

Settles two premises before the rest is built, in the virtual machine:

1. Can the approved copy of a program write to the normal terminal it was started from, and return its exit code (_`D13`_)?
2. Does Windows start a service again when its work ends with an error, without the whole program crashing (_`D22`_)?

If 1 fails, the result is shown in a second window. If 2 fails, the program ends itself abruptly after logging the error, which Windows always sees as a crash.

### Tests and documentation

- The decisions are tested on every system, with the stand-in for Windows, and with real files in a temporary folder.
- The test with a real service also covers copying, updating, going back to the old version, and removing.
- By hand, in the virtual machine: the approval prompt, accepted and declined, uninstalling from the installed folder, and a restart.
- Updated: both READMEs, the example, the Glossary and `AGENTS.md`.

Works when a normal user can install, update and remove the example from any folder by only approving the prompt, a broken update leaves the old version running, and a crashed service comes back by itself.

### Open points

- [x] _`O1`_ (from _`P1`_): a service that crashes stays stopped. Should Windows start it again? Resolved by _`D22`_.
- [x] _`O2`_ (from _`P1`_): a mistyped flag, such as `//install` or `--instal`, belongs to the program as far as the library knows, so the work runs. Should the library catch likely mistakes? Resolved by _`D23`_.

## _`P3`_: The account of a service

`implemented 2026-12-26`, approved 2026-12-26

The author of a program chooses which account its service runs as. Serves _`D34`_ (SPEC.md).

```csharp
Account = ServiceAccount.FullRights
Account = ServiceAccount.Limited
Account = ServiceAccount.Custom(getAccount, afterUninstall)
```

### Decisions

- _`D36`_ (live): `Account` is a mandatory part of the service definition, so a program does not build without it. Rejected: full rights as the default, which nobody would notice, and limited rights as the default, which causes errors that are hard to understand.
- _`D37`_ (refined by _`D49`_): `FullRights` is Windows' `LocalSystem`. `Limited` is the account that Windows itself manages for each service (`NT SERVICE\<service name>`), which has no password and creates no user. Each instance has its own.
- _`D38`_ (live): with `Custom`, `--install` asks the program for the name and password of an account that exists by then. The library only passes them to Windows, and never stores or shows them. Creating users, asking for a password and choosing between accounts are up to the program. Rejected: users created by the library.
- _`D39`_ (live): both callbacks run in the approved copy, with administrator rights. They get the program arguments, the instance, and a way to write to the terminal, as the approved copy has none of its own. For the same reason they cannot read from the terminal, so a password needs a window.
- _`D40`_ (live): `getAccount` runs after all checks and before the first change, and can cancel the installation. When anything fails after it, including a first start that Windows refuses because of the account, everything is undone and `afterUninstall` is called, so that a program can remove a user it has just created.
- _`D41`_ (live): Windows only starts a service with an account that has the right to "log on as a service". The library gives a custom account that right when it installs, as Windows' own Services window does. It does not take it away again, as another service may need it.
- _`D42`_ (live): `afterUninstall` gets the arguments kept from `--install`, the arguments given with `--uninstall`, and the name of the account as Windows knows it. It runs once the service is gone and before the installed files are. With `Custom`, `--uninstall` therefore accepts program arguments. Otherwise it still refuses them. The README warns to delete only a user that the program has created itself.
- _`D43`_ (changed by _`D58`_): an update never calls `getAccount`, and keeps a custom account and its password. When a new version changes between `FullRights` and `Limited`, the update applies that, and going back to the old version restores it. A change to or from `Custom` is refused, with the advice to uninstall first.
- _`D44`_ (live): the account only matters for the service. By hand, the program runs as whoever starts it.
- _`D49`_ (live, refines _`D37`_): Windows creates a folder for a limited account in `C:\Windows\ServiceProfiles`, and none in `C:\Users`, and keeps it when the service is removed. `--uninstall` names that folder and leaves it, as the program may have stored data there. Rejected: removing it, which breaks the rule that the library never deletes data, and has to wait until Windows lets go of the folder.
  - Evidence. Virtual machine, 2026-12-26: more than a minute after the services were removed, and with none of their programs left, Windows still had the profiles of a limited and of a custom account loaded. After a restart it did not.
- _`D50`_ (live): the test user stays until it is deleted by hand after a restart, as Windows does not let go of its profile before. Its password is random, and nobody knows it.

### Tests and documentation

- The decisions are tested on every system, with the stand-in for Windows, including the order of the callbacks and undoing a failed installation.
- With real services, in the virtual machine: the account that each kind really runs as, an update that changes it, a custom account with a right and a wrong password, and whether Windows creates a profile folder for a limited account. The test creates its own local user, and deletes it again. Its password is random and only held in memory.
- The example becomes `Limited`, to show the safer choice.
- Updated: both READMEs, with a section on choosing an account, the example, the Glossary (Account) and `AGENTS.md`.

Works when the example runs with each of the three kinds in the virtual machine, and leaves no service, file or test user behind.

### Open points

- [x] _`O4`_ (from _`D42`_): a program that has to ask something before it is uninstalled, such as whether to keep its data, needs to be called before the service is removed, and to be able to stop. FamilyLinkWindows needs this. Resolved by _`D64`_.
- [x] _`O5`_ (from _`D43`_): when the password of a custom account changes, the service does not start until Windows is given the new one. Uninstalling and installing again works. Should there be a shorter way? Resolved by _`D69`_.
- [x] _`O6`_ (from FamilyLinkWindows): when nothing is installed any more, `--uninstall` ends without calling the program. A program whose clean-up can only finish after a restart, such as deleting the user it created, needs to be called again to check or finish it. Resolved by _`D67`_.

## _`P6`_: Help

`implemented 2026-12-26`, approved 2026-12-26. Built before _`P5`_, which adds its services to it.

`--help` shows what a program offers. Serves _`D51`_ (SPEC.md).

```
Example service: shows how a self-managed service works.

Usage: Example [flag] [--instance <name>] [arguments]

  --install     Install and start the service, or update it
  --uninstall   Stop and remove it
  ...

Arguments:
  --file <path>   Where to write
```

### Decisions

- _`D52`_ (live): `--help`, `-h` and `-?` show the help, in every style of a management flag, so also `/?` on Windows. It wins over everything else on the command line, so `--install --help` installs nothing. It needs no administrator rights, and its exit code is 0. A program can no longer use these flags itself. Rejected: a setting to switch it off, until a program needs one.
- _`D53`_ (live): it shows the name and description, the management flags and the service's account. It leaves out what the program does not support, such as `--instance`. It describes what the program offers, and `--status` what is installed.
- _`D54`_ (live): the library does not know the program's own arguments, so the author can describe them in `ArgumentsHelp`, which is shown as it is. Without it, that part is left out.
- When the library refuses a command line, it also names `--help`.

### Tests and documentation

- The decisions are tested on every system.
- Updated: both READMEs, the example, which describes its arguments, the Glossary (Management flag) and `AGENTS.md`.

Works when `Example.exe --help` and `Example.exe /?` explain the example in a normal PowerShell, without an approval prompt.

## _`P5`_: Several services in one program

`implemented 2026-12-26`, approved 2026-12-26. Built after _`P6`_.

Serves _`D35`_ (SPEC.md).

```csharp
return await ServiceProgram.RunAsync(args, new ProgramDefinition
{
  Name = "example",
  AllowSeparateInstall = true,
  Services =
  [
    new() { Name = "web", Account = ServiceAccount.Limited, Configure = (builder, instance) => ... },
    new() { Name = "jobs", Account = ServiceAccount.FullRights, Configure = (builder, instance) => ... },
  ],
});
```

### Decisions

- _`D45`_ (live): the name, description, account, work, and whether it can run by hand next to its service are set for each service separately. A program with one service keeps its simple form.
- _`D46`_ (refined by _`D57`_): all services of a program share its files and its instance. An update replaces the files for all of them, and when one does not start, all go back to the old version.
- _`D47`_ (changed by _`D55`_): `--install` always installs all services, with the same arguments. A program that needs different ones names them differently. All other flags, and running by hand, affect all services, or one with `--service <name>`.
- _`D48`_ (live): Windows knows the service `web` of the program `example` as `example.web`, and as `example.web$test` in the instance `test`.
- _`D55`_ (live, changes _`D47`_): every management flag, and running by hand, affects all services, or only one with `--service <name>`. `--install` therefore also adds services that are missing, and somebody who only wants some of them has to name them each time. Arguments go to the services that the flag affects, so each can have its own. Rejected: `--install` updating only what is installed, as the same command would then do different things.
- _`D56`_ (live): `--install` and `--uninstall` accept `--service` only when the author allows it with `AllowSeparateInstall`, which is off by default, as some services are useless without the others. The other flags always accept it. In a program with one service, `--service` belongs to the program.
- _`D57`_ (live, refines _`D46`_): as the files are shared, `--install --service web` also updates the other installed services, which keep their arguments, and says so. It does not add missing ones. When anything fails, the installed services go back to the old version, and the ones just added are removed. The files are removed with the last service.
- _`D58`_ (live, changes _`D43`_): when an update adds a service with a custom account, its `getAccount` is called. It is still never called for a service that is already installed.
- _`D59`_ (live): an update is refused when a service is installed that the new version does not have. The message shows how to remove it with the installed program, which still knows it and can clean up its account. This includes the service of a program that used to have only one.
- _`D60`_ (live): services start in the order in which the author lists them, and stop in reverse. The library does not wait until one is ready for the next.
- _`D61`_ (live): by hand, all services run in one window, and Ctrl+C stops them all. When one fails, the others stop too, and the exit code shows it. They all have the rights of whoever started them.
- _`D62`_ (live): when a service does not start in a first installation, everything is undone if any of the services has a custom account. Otherwise they all stay installed, so that somebody can find out why, as with one service.
- _`D63`_ (live): `--status` lists every service, including those that are not installed, and `--help` lists all services with their descriptions and accounts. An unknown name after `--service` is refused, with the names that exist.

### Tests and documentation

- The decisions are tested on every system, with the stand-in for Windows, above all going back when one of several services fails.
- With real services, in the virtual machine: two services with different accounts and arguments, adding and removing one of them, an update of both, and one that does not start.
- A second example shows a program with two services. It is also what the tests with real services install.
- Updated: both READMEs, the Glossary (Service, Program) and `AGENTS.md`.

Works when both services of the second example can be installed, updated, stopped and removed in the virtual machine, together and one by one, and nothing is left behind.

### Open points

- [x] _`O3`_ (from _`P4`_): a program with several services can also have instances. The names of its services have to leave room for that, such as `example.browser$test`. Resolved by _`D48`_.

## _`P7`_: Before and after installing

`implemented 2026-12-27`, approved 2026-12-26. Built after _`P5`_.

A program can ask questions before it is installed or uninstalled, and do its own part afterwards. Serves _`S1`_ (SPEC.md).

```csharp
BeforeInstall = setup => ...,    // returns the arguments to use, or null to stop
AfterInstall = setup => ...,
BeforeUninstall = setup => ...,  // returns the arguments to use, or null to stop
AfterUninstall = setup => ...,
```

### Decisions

- _`D64`_ (live): all four are optional, and belong to the whole program, in `ServiceDefinition` and in `ProgramDefinition`. They get the program arguments, the instance, the service chosen with `--service`, the names of the services that were installed before and that are installed now, and a way to write to the terminal.
- _`D65`_ (live): `BeforeInstall` and `BeforeUninstall` run before Windows asks for approval, in the terminal in which the command was given, so they can ask questions there, also over SSH. They return the program arguments to go on with, such as an added `--keep-data`. The approved copy gets those, and does not ask again. They should change nothing yet, as anything can still fail. The README warns against returning a password, as every user of the PC can read arguments.
- _`D66`_ (live): `AfterInstall` runs with administrator rights once an installation or update has worked and all chosen services run. When it fails, the services stay, and the exit code shows it.
- _`D67`_ (live): `AfterUninstall` runs with administrator rights once the last service of the program, or of the instance, is gone, and before its files are removed. When nothing is installed, `--uninstall` still calls `BeforeUninstall`. If that returns arguments, `AfterUninstall` runs again, so that a clean-up can be checked or finished later. If it returns null, or there is no `BeforeUninstall`, nothing happens, nobody is asked for approval, and the exit code is 0.
- _`D68`_ (live): returning null while there is something to do cancels it. Nothing is changed, and the exit code is 1. With one of the two uninstall callbacks, `--uninstall` accepts program arguments.
- _`D69`_ (live): there is no shorter way when the password of a custom account changes. Uninstalling and installing again works, and something shorter can be added later without breaking a program.

- _`D70`_ (live): the library stays on version 10 of Microsoft's packages, the long-term one, until a person decides otherwise. A program can use version 11 with it: the error of failed work, which version 11 passes on, is reported in the same way.

### Tests and documentation

- The decisions are tested on every system, with the stand-in for Windows, including which callback runs in which copy.
- In the virtual machine: a question before the approval prompt whose answer reaches the approved copy, and a second `--uninstall`.
- The second example asks whether to keep its files when it is uninstalled.
- Updated: both READMEs, the second example and `AGENTS.md`.

Works when the second example asks in the terminal, asks for approval once, does what was answered, and can check again afterwards without an approval prompt.

## _`P8`_: What the review found

`implemented 2026-12-27`, approved 2026-12-27. Built after _`P7`_.

Two fresh reviewers read and tried the whole library. This segment fixes what they found, and changes the public API where that would break programs later. Serves _`S1`_ (SPEC.md).

### Decisions

Callbacks:

- _`D72`_ (live): the four callbacks of _`D64`_ and the two of a custom account return a `Task`, and are waited for, so they can be `async`. Rejected: refusing `async` ones at the start. A callback that is not `async` returns `Task.CompletedTask` or `Task.FromResult(...)`.
- _`D73`_ (live): `Configure` stays as it is, as setting up a builder is not `async` in .NET either. An `async` one is refused at the start with a clear message, as its errors would get lost.
- _`D74`_ (live): `SetupContext` also has the program arguments that each installed service was installed with. An update can then keep them when it adds an answer, and a clean-up knows what to clean.
- _`D75`_ (live): `InstallContext` becomes `AccountContext`, and `UninstallContext` becomes `AccountRemovedContext`, as both are only about the account. Both get `init` properties, so that more can be added without breaking a program.

Installing and uninstalling:

- _`D76`_ (live): the old version stays set aside as `~old` until the new one was accepted, and is then renamed before it is deleted. An `~old` that is found later is therefore always the good one, and is put back first. While files and services change, Ctrl+C is ignored.
- _`D77`_ (live, refines _`D16`_): the library puts a small marker file into the folders that it creates. `--uninstall` removes a marked folder that no service uses any more, and `--install` may replace it. A folder without the marker is still refused. The clean-up of a custom account also runs when Windows has accepted the removal of the service, but only finishes it later.
- _`D78`_ (live): a program that is not inside its own folder, for example because it was started through a link, is refused with the path to use instead. Checked on 2026-12-27: Windows itself cannot start a program of several files through a link, so this is only a safeguard.
- _`D79`_ (live): stopping may take 90 seconds instead of 30, as 30 seconds is also the time after which .NET gives up on slow work.
- _`D80`_ (live): any error in the middle of an installation goes back, not only the expected ones. With `--start` and `--restart`, a service that does not start no longer keeps the others from starting.
- _`D81`_ (live, refines _`D67`_): `AfterUninstall` also waits for installed services that this version does not know.
- _`D82`_ (live): approval is only asked for when something will change, and never by a copy that already has the rights.
- _`D83`_ (live): `--stop` says so when a service has crashed, and Windows may therefore start it again. Rejected: cancelling that restart, as it relies on undocumented details of Windows.
- _`D84`_ (live): a window that a callback opens in the approved copy is visible. Measured on 2026-12-27: Windows hid it, as it hides the first ordinary window of a program that was started hidden. The approved copy now uses up that first time with a window nobody sees. A borderless one does not count, and starting it minimised would open the window minimised.

Running:

- _`D85`_ (live, refines _`D22`_): what counts is whether anybody had asked the program to stop by the time its work ended. If not, every error is a failure, with the exit code 1 and one clear line, also a cancellation, which is how .NET reports a web request that timed out. The same goes for errors while setting up or starting, and for work that stops the program after setting `Environment.ExitCode`. Once somebody has asked, nothing that happens afterwards is a failure, as the service should not be started again: the exit code is 0, and .NET logs the error. Rejected: leaving uncaught cancellations to the README. _Fragile:_ work that cancels itself at the moment the program begins to stop can look as if it had ended before. A test covers it.
- _`D86`_ (live): `--status` keeps the exit code 0 in every state, as the command itself worked. The README says so. Rejected: separate codes for stopped and not installed.
- _`D87`_ (live): names that cannot be the name of a folder, such as `..` or `a:b`, are refused.

Skipped: another signed-in user could keep the messages of the approved copy from arriving. They gain no rights, and the exit code stays right, so only a line is added that says when nothing arrived.

### Tests and documentation

- Each fix gets a test that fails without it, with the stand-in for Windows.
- In the virtual machine: all tests with real services, a password window after the approval prompt, `--stop` for a service that keeps crashing, and starting through a link.
- The README of the library says that it is made for background work (_`D71`_, SPEC.md). Its examples watch a folder instead of serving web pages, and so do the XML documentation and the names in the tests that follow them.
- The README also explains relative paths, the content root, where logs go, `%NAME%` in arguments, and installing from a folder that others cannot change. Its clean-up example no longer fails when there is nothing to delete, and shows a clean-up that is finished after a restart.
- Updated: both READMEs, the examples and `AGENTS.md`.

Works when all tests pass on both systems and in the virtual machine, and each finding of the review is fixed, or skipped with a reason.

## _`P9`_: Directories to work in

`implemented 2026-12-27`, approved 2026-12-27. Built after _`P8`_.

A service starts in `C:\Windows\System32`, and any user may create folders in `C:\ProgramData`. So `--install` gives every program protected directories of its own, and a service starts in one of them. Serves _`D88`_ (SPEC.md).

```
C:\ProgramData\example\
  .self-managed-service    says which program it belongs to
  shared\                  all instances
  main\                    the main service
  $test\                   the instance "test"
```

### Decisions

The directories:

- _`D89`_ (live, changes _`D18`_): every program gets them, without an option. All services of an instance share its working directory. Rejected: one for each service, as they often need to share something, and only for programs that ask, as files written without a path would then still end up in `System32`.
- _`D90`_ (live): only administrators, Windows itself and the services of the instance can open a working directory, and `shared` is open to the services of all instances. Other users can see that the directories exist, but not what is in them. The rights are set before the first start, and whenever services are added or removed.
- _`D91`_ (live): an existing directory is only used when its marker names the program, and an administrator or Windows owns it, as every user can copy a marker but not give a directory to somebody else. When the plain name is taken by anything else, that is left alone, and a new one is created as `example-<random>`. It is found again by the same check. When there are several that pass it, `--install` stops and names them.
- _`D92`_ (live): a service that does not find its directories does not start, and says to use `--install`. It never works somewhere else instead.

What the program sees:

- _`D93`_ (live): as a service, the current directory is the working directory, set before any work is set up. By hand it stays the directory of the terminal, and both paths then name that one.
- _`D94`_ (live): `Configure` gets a `ServiceContext` instead of the name of the instance, with `Instance`, `WorkingDirectory`, `SharedDirectory`, and `Installed`: the two directories of the installed service, also by hand, or null. A program that sets up its service by hand needs those. More can be added to it without breaking a program.
- _`D95`_ (live): the callbacks get the two directories too, or null as long as they do not exist, as before a first installation.

Uninstalling:

- _`D96`_ (live): `--uninstall` keeps the directories, says where they are, and that `--purge` deletes them. Empty ones are removed without a word. `--uninstall --purge` deletes the working directory of the instance, and `shared` and the rest with the last instance. It also works later, when only the directories are left.
- _`D97`_ (live): `--purge` only means something with `--uninstall`, and is the program's own argument otherwise. It is refused with `--service` while other services of the instance stay. `BeforeUninstall` sees whether it was given, and can add it to the arguments it returns, so that a program can ask first. `AfterUninstall` runs before anything is deleted.

Found while building:

- `shared` also stays while an uninstalled instance has files left, which somebody chose to keep (refines _`D96`_).
- A `null` from `BeforeUninstall` cancels when `--purge` was given and there is something to delete, as it may be the answer to a question (refines _`D97`_).
- Windows also looks for libraries in the current directory. A service no longer does, as another service of the instance could put one there.
- When one of several services failed by hand, the library could miss it and keep the others running, as it looked a moment too early. That came from _`D85`_, and is fixed.

_Fragile:_ rights on Windows are easy to get slightly wrong. The tests check them as a user without rights, and not only by reading them back.

### Tests and documentation

- The decisions are tested on every system, with a stand-in for the rights and owners of Windows.
- With real services, also in CI: where a service of each account starts, that it can write there and into `shared`, but not into the directory of another instance, and that updates keep everything.
- In the virtual machine, as `Child`: reading and changing the directories is refused, and a directory that `Child` has created first, with a copied marker, is not used.
- The first example writes next to where it runs, without choosing a folder. The second one uses `shared`, and `--purge` instead of its own arguments.
- Updated: both READMEs, the examples and `AGENTS.md`.

Works when a program that only writes `log.txt` finds it in its working directory as a service, in the terminal's directory by hand, and nobody else on the PC can change it.

### Open points

- [x] _`O7`_ (from the review): what happens to a folder that already exists, and may belong to somebody else? Resolved by _`D91`_.
- [x] _`O8`_ (from the review): what do running by hand, several services, instances and uninstalling mean for the folder? Resolved by _`D89`_, _`D90`_, _`D93`_ and _`D96`_.
