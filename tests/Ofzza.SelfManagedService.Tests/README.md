# Ofzza.SelfManagedService.Tests

| File                            | Tests                                                                                                   |
| ------------------------------- | ------------------------------------------------------------------------------------------------------- |
| `ManagementCommandLineTests.cs` | Which arguments belong to the library, and which to the program                                         |
| `ServiceCommandsTests.cs`       | What each management flag does, with `FakeServiceManager` as Windows                                    |
| `ServiceProgramTests.cs`        | Running the work, and the exit codes                                                                    |
| `WindowsCommandLineTests.cs`    | Quoting. On Windows, also that Windows reads the same arguments back                                    |
| `InstallationTests.cs`          | Copying, updating, going back and removing, with real files in a temporary folder                       |
| `ApprovedCopyTests.cs`          | Passing on what the copy with administrator rights says. The prompt itself is tested by hand            |
| `WindowsServiceManagerTests.cs` | On Windows, finding installed services. Only reads                                                      |
| `RealServiceTests.cs`           | Installing, controlling and removing the example as a real service, with updates, crashes and instances |

`RealServiceTests` changes the PC it runs on, so it is skipped unless `SELF_MANAGED_SERVICE_TESTS` is set to `1`. It needs Windows and administrator rights, and removes the service again even when it fails. Run it in a virtual machine:

```powershell
$env:SELF_MANAGED_SERVICE_TESTS = '1'
dotnet test --project tests/Ofzza.SelfManagedService.Tests
```
