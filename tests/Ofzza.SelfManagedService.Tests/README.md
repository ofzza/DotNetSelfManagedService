# Ofzza.SelfManagedService.Tests

| File                            | Tests                                                                                                                                               |
| ------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------- |
| `HelpTests.cs`                  | What `--help` shows, and that it never does anything else                                                                                           |
| `ManagementCommandLineTests.cs` | Which arguments belong to the library, and which to the program                                                                                     |
| `ServiceCommandsTests.cs`       | What each management flag does, with `FakeServiceManager` as Windows                                                                                |
| `ServiceProgramTests.cs`        | Running the work, and the exit codes                                                                                                                |
| `WindowsCommandLineTests.cs`    | Quoting. On Windows, also that Windows reads the same arguments back                                                                                |
| `InstallationTests.cs`          | Copying, updating, going back and removing, with real files in a temporary folder                                                                   |
| `AccountTests.cs`               | Choosing, changing and cleaning up accounts, with `FakeServiceManager` as Windows                                                                   |
| `SeveralServicesTests.cs`       | Installing, updating, going back and removing several services, with `FakeServices` as Windows                                                      |
| `SeveralByHandTests.cs`         | Running several services in one window                                                                                                              |
| `DirectoryTests.cs`             | Where services work, who can go there, and what happens to it, with `FakeDirectories` for the rights of Windows                                     |
| `WindowsDirectoryTests.cs`      | On Windows, whom a directory belongs to. Needs no administrator rights                                                                              |
| `CallbackTests.cs`              | What a program does before and after it is installed and uninstalled                                                                                |
| `ApprovedCopyTests.cs`          | Passing on what the copy with administrator rights says. The prompt itself is tested by hand                                                        |
| `WindowsServiceManagerTests.cs` | On Windows, finding installed services. Only reads                                                                                                  |
| `RealServiceTests.cs`           | Installing, controlling and removing the example as a real service, with updates, crashes and instances                                             |
| `RealAccountTests.cs`           | A real service with each kind of account and what it and other users can open, installed from [AccountTestProgram](../AccountTestProgram/README.md) |
| `RealSeveralServicesTests.cs`   | The two services of the second example as real services, together and one by one                                                                    |

The tests that start with `Real` change the PC they run on, so they are skipped unless `SELF_MANAGED_SERVICE_TESTS` is set to `1`. They need Windows and administrator rights, and remove their services even when they fail. `RealAccountTests` also creates a local user, `sms-account-test`. Windows keeps its profile in use until it is restarted, so the user usually stays. Delete it, with its profile, after a restart. Run them in a virtual machine:

```powershell
$env:SELF_MANAGED_SERVICE_TESTS = '1'
dotnet test --project tests/Ofzza.SelfManagedService.Tests
```
