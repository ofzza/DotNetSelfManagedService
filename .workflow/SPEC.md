# Specification

`approved 2026-12-26`: taken over from part 3 of the plan of the FamilyLinkWindows repository, where it was approved.

A small .NET library that lets one program run as a Windows service or from the command line, and manage itself as a service. It is the successor to `dotnet-standalone-service`, and knows nothing about the programs that use it.

## _`S1`_: Self-managed services

`approved 2026-12-26`, revised (_`R1`_, _`R3`_, _`R5`_, _`R8`_) and approved again 2026-12-27

_`R1`_ 2026-12-26: several instances of one program can be installed, and whether it can run by hand next to its service is the author's choice. Caused by _`D24`_ and _`D30`_ (PLAN.md).

_`R3`_ 2026-12-26: the author chooses the account of each service, and a program can have several services. Caused by _`D36`_ and _`D45`_ (PLAN.md).

_`R5`_ 2026-12-26: a program can explain itself with `--help`. Caused by _`D35`_, as nobody could otherwise know which services there are.

_`R8`_ 2026-12-27: the library is made for background work. Caused by the review of the whole library.

_`R10`_ 2026-12-27: installing gives a program protected directories to work in, and uninstalling can delete them on request. Caused by the review, and the discussion of _`P9`_ (PLAN.md).

- _`D1`_ (live): the program detects whether the system started it as a service. It does the same work both ways.
- _`D2`_ (live): `--install`, `--uninstall`, `--start`, `--stop`, `--restart` and `--status` manage the service, and nothing else happens then.
- _`D3`_ (live): it works on Windows for now. Linux stays possible: the public API names nothing specific to Windows, except options openly marked as such, and everything specific to Windows sits behind one internal interface.
- _`D4`_ (live): the library is built on `Microsoft.Extensions.Hosting.WindowsServices`.
- _`D5`_ (live): out of scope are programs in a user's session, and anything about Family Link.
- _`D31`_ (live): one program can be installed several times, as separate instances with their own names, when its author allows it.
- _`D32`_ (live): the author decides whether the program can run by hand while its service runs. By default it cannot.
- _`D34`_ (live): the author has to choose which account each service runs as. There is no default, so that full rights are always a visible choice. The library never creates, changes or deletes users.
- _`D35`_ (live): one program can have several services, each with settings of its own.
- _`D51`_ (live): `--help` shows what a program offers: its management flags, its services, and its own arguments when the author describes them.
- _`D71`_ (live): it is made for programs that work in the background. A web server has to run as a host of its own inside such a program. Direct support can be added later without breaking a program.
- _`D88`_ (live): every installed service gets a directory to work in, and one that all instances of the program share. Only administrators and the services that need them can use them. They outlive updates and uninstalling, unless `--purge` asks to delete them.

## Size

Small: a few classes, one dependency, and no settings beyond what its users need.
