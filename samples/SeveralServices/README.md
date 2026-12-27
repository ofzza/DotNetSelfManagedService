# Several services

One program with two services. `clock` writes the time to a file every second, and `cleaner` keeps that file short. Each has its own account: `clock` a limited one, and `cleaner` full rights.

```powershell
.\SeveralServices.exe                                    # both by hand, until Ctrl+C
.\SeveralServices.exe --service clock                    # only one of them
.\SeveralServices.exe --help

.\SeveralServices.exe --install                          # both as services
.\SeveralServices.exe --stop --service cleaner
.\SeveralServices.exe --install --service cleaner --keep 5
.\SeveralServices.exe --status
.\SeveralServices.exe --uninstall
```

Uninstalling asks whether to delete the files too, unless `--purge` already says so. A script is not asked, and keeps them.

As services, they write to `C:\ProgramData\SelfManagedServicePair\main`, or to the directory of their instance, unless `--folder` is given. Without `--keep`, the cleaner reads how many lines to keep from `keep.txt` in the `shared` directory next to it, which counts for all instances. `Program.cs` describes the services, and `Work.cs` does their work.
