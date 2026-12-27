# Example

The smallest useful self-managed service. It writes the time, and the account it runs as, to a file every two seconds.

```powershell
.\Example.exe --file C:\Temp\example.log            # by hand, until Ctrl+C
.\Example.exe --install --file C:\Temp\example.log  # as a service
.\Example.exe --help
.\Example.exe --status
.\Example.exe --uninstall

.\Example.exe --install --instance test            # a second one, next to the first
.\Example.exe --uninstall --instance test
```

Without `--file`, it writes to `example.log` where it runs: by hand in the directory of the terminal, and as a service in `C:\ProgramData\SelfManagedServiceExample\main`, which only administrators can open. `--uninstall --purge` deletes that too. With `--fail-after 10`, its work fails after 10 seconds, to show how Windows starts it again. The service runs with a limited account, `NT SERVICE\SelfManagedServiceExample`. `Program.cs` holds everything the library needs, and `Worker.cs` does the work.
