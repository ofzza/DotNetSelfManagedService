# Specification

`approved 2026-12-26`: taken over from part 3 of the plan of the WindowsFamilyLink repository, where it was approved.

A small .NET library that lets one program run as a Windows service or from the command line, and manage itself as a service. It is the successor to `dotnet-standalone-service`, and knows nothing about the programs that use it.

## _`S1`_: Self-managed services

`approved 2026-12-26`

- _`D1`_ (live): the program detects whether the system started it as a service. It does the same work both ways.
- _`D2`_ (live): `--install`, `--uninstall`, `--start`, `--stop`, `--restart` and `--status` manage the service, and nothing else happens then.
- _`D3`_ (live): it works on Windows for now. Linux stays possible: the public API names nothing specific to Windows, except options openly marked as such, and everything specific to Windows sits behind one internal interface.
- _`D4`_ (live): the library is built on `Microsoft.Extensions.Hosting.WindowsServices`.
- _`D5`_ (live): out of scope are programs in a user's session, and anything about Family Link.

## Size

Small: a few classes, one dependency, and no settings beyond what its users need.
