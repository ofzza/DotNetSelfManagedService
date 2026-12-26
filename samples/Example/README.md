# Example

The smallest useful self-managed service. It writes the time, and the account it runs as, to a file every two seconds.

```powershell
.\Example.exe --file C:\Temp\example.log            # by hand, until Ctrl+C
.\Example.exe --install --file C:\Temp\example.log  # as a service, needs administrator rights
.\Example.exe --status
.\Example.exe --uninstall
```

Without `--file`, it writes `example.log` next to the program. `Program.cs` holds everything the library needs, and `Worker.cs` does the work.
