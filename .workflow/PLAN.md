# Plan

`approved 2026-12-26`: the three segments, and _`P1`_. Each segment is planned, built and tested before the next. They are steps 3.1 to 3.3 of the plan of the WindowsFamilyLink repository.

## _`P1`_: One self-managed service

`implemented 2026-12-26`, approved 2026-12-26

Fulfils _`S1`_ for a single service.

- _`D6`_ (live): without a management flag, the work runs, and Ctrl+C ends it. Two different management flags at once are refused.
- _`D7`_ (live): `--install` makes the service start with the system, and starts it right away. `--uninstall` stops it first.
- _`D8`_ (live): services are created and removed by calling Windows directly. Rejected: `sc.exe`, as its errors are text in the PC's language, and a service user's password would show on its command line.
- _`D9`_ (live): the program's own arguments given with `--install` are kept, and passed to the service each time it starts. The README warns against putting secrets there. Rejected: refusing them.
- _`D10`_ (live): without administrator rights, changing anything fails with a clear message.
- _`D11`_ (live): the exit code is 0 when it worked, and not 0 when it failed.
- _`D12`_ (live): the test that installs a real service is skipped unless it is switched on. It runs in a virtual machine and in CI.

Works when the example program can be installed, restarted with Windows, stopped, started and removed in the virtual machine, using only its own flags.

## _`P2`_: Easy and safe to install

`draft`

Asks for administrator approval, copies itself to `Program Files`, updates an installed version, and never runs twice.

### Open points

- [ ] _`O1`_ (from _`P1`_): a service that crashes stays stopped. Should Windows start it again?
- [ ] _`O2`_ (from _`P1`_): a mistyped flag, such as `//install` or `--instal`, belongs to the program as far as the library knows, so the work runs. Should the library catch likely mistakes?

## _`P3`_: Several services, limited rights

`draft`

Several services in one program, and a service that runs as its own limited user.
