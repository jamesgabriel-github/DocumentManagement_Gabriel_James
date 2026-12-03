# Fixing LocalDB on disks with sectors larger than 4 KB

Some newer NVMe drives on Windows 11 report a sector size above 4 KB (for example 16 KB or 64 KB). SQL Server, including LocalDB, supports only 512-byte and 4 KB sectors, so the LocalDB instance crashes while starting.

This procedure follows Microsoft's article [Troubleshoot errors related to system disk sector size greater than 4 KB](https://learn.microsoft.com/en-us/troubleshoot/sql/database-engine/database-file-operations/troubleshoot-os-4kb-disk-sector-size).

> You do not need LocalDB to build the solution or run the tests. `dotnet test` uses an in-memory SQLite database.

## 1. Check that this is your problem

**Symptoms**

- `sqllocaldb start MSSQLLocalDB` fails with `SQL Server process failed to start`.
- `dotnet run` or `dotnet ef database update` fails to connect to `(localdb)\MSSQLLocalDB`.

**Look at the LocalDB error log** (normal PowerShell):

```powershell
Select-String -Path "$env:LOCALAPPDATA\Microsoft\Microsoft SQL Server Local DB\Instances\MSSQLLocalDB\error.log" -Pattern "misaligned|STACK_OVERFLOW"
```

A matching log contains lines like these:

```
There have been 256 misaligned log IOs which required falling back to synchronous IO.
... Exception c00000fd EXCEPTION_STACK_OVERFLOW ...
```

**Check the sector size:**

```powershell
Get-PhysicalDisk | Select-Object FriendlyName, LogicalSectorSize, PhysicalSectorSize
```

If `PhysicalSectorSize` is greater than `4096` for an NVMe drive and the log matches, continue. If not, this procedure is unlikely to help.

## 2. Apply the fix

> **Before you start:** this changes a setting of the Windows NVMe driver (`stornvme`), so it affects the whole machine, not only this project. It needs administrator rights and a restart. Editing the registry incorrectly can cause serious problems. On a work computer, check with your IT team first.

Open **PowerShell as administrator**.

1. Back up the driver's registry key:

   ```powershell
   reg export "HKLM\SYSTEM\CurrentControlSet\Services\stornvme" "$HOME\stornvme-backup.reg"
   ```

2. Check whether the value already exists:

   ```powershell
   Get-ItemProperty -Path "HKLM:\SYSTEM\CurrentControlSet\Services\stornvme\Parameters\Device" -Name "ForcedPhysicalSectorSizeInBytes"
   ```

   An error saying the property does not exist is the normal case. If it already shows `* 4095`, the fix is in place: restart if you have not done so, then go to step 3.

3. Add the value. It makes the driver report a 4 KB physical sector size:

   ```powershell
   New-ItemProperty -Path "HKLM:\SYSTEM\CurrentControlSet\Services\stornvme\Parameters\Device" -Name "ForcedPhysicalSectorSizeInBytes" -PropertyType MultiString -Force -Value "* 4095"
   ```

4. **Restart the computer.** The change has no effect until you do.

## 3. Verify the fix

1. In an administrator PowerShell, check the sector size:

   ```powershell
   fsutil fsinfo sectorinfo C:
   ```

   `PhysicalBytesPerSectorForAtomicity` and `PhysicalBytesPerSectorForPerformance` should be `4096`.

2. In a normal PowerShell, start LocalDB:

   ```powershell
   sqllocaldb start MSSQLLocalDB
   sqllocaldb info MSSQLLocalDB     # State should be: Running
   ```

   If it still reports `SQL Server process failed to start`, go to [step 4](#4-recreate-the-instance-if-it-still-fails), then come back here.

3. From the repository root, create the database and run the API:

   ```powershell
   dotnet ef database update --project src/DocsManagement.Api    # should end with "Done."
   dotnet dev-certs https --trust                                # once per machine
   dotnet run --project src/DocsManagement.Api
   ```

4. Open `https://localhost:7023/swagger` and upload, list, download and delete a document.

## 4. Recreate the instance if it still fails

An instance that crashed during its very first start can be left half set up. The sector size fix is then in place, but LocalDB still fails with the same `SQL Server process failed to start` message.

**Check the log** (normal PowerShell):

```powershell
Select-String -Path "$env:LOCALAPPDATA\Microsoft\Microsoft SQL Server Local DB\Instances\MSSQLLocalDB\error.log" -Pattern "FCB::Open failed"
```

This step applies if the system databases `model` or `MSDBData` are being opened from a folder that does not exist on your machine, such as a build path from Microsoft:

```
FCB::Open failed: Could not open file F:\dbs\sh\...\mkmastr.nativeproj\model.mdf for file number 1.  OS error: 3(The system cannot find the path specified.).
```

> **Warning:** deleting the instance removes it together with its system databases. If you have used this instance before, any databases you created in it will no longer be attached, and files stored inside the instance folder can be lost. Copy anything you need first.

1. Back up the instance folder:

   ```powershell
   Copy-Item -Recurse "$env:LOCALAPPDATA\Microsoft\Microsoft SQL Server Local DB\Instances\MSSQLLocalDB" "$HOME\MSSQLLocalDB-backup"
   ```

2. Delete the instance, create it again and start it:

   ```powershell
   sqllocaldb delete MSSQLLocalDB
   sqllocaldb create MSSQLLocalDB
   sqllocaldb start MSSQLLocalDB
   sqllocaldb info MSSQLLocalDB     # State should be: Running
   ```

3. Continue with step 3.3 above.

## 5. Undo the fix

In an administrator PowerShell, remove the value and restart:

```powershell
Remove-ItemProperty -Path "HKLM:\SYSTEM\CurrentControlSet\Services\stornvme\Parameters\Device" -Name "ForcedPhysicalSectorSizeInBytes"
```

If the value existed before you started, restore your earlier value instead. Importing the backup file alone does not remove a value that was added afterwards.

## If it still does not work

- Confirm that you restarted, and that the value is present (step 2.2).
- Check whether the instance needs to be recreated (step 4).
- Read the end of the log for a different error:

  ```powershell
  Get-Content "$env:LOCALAPPDATA\Microsoft\Microsoft SQL Server Local DB\Instances\MSSQLLocalDB\error.log" -Tail 40
  ```

- Use another SQL Server instance that you can reach, and change `ConnectionStrings:DefaultConnection` in `src/DocsManagement.Api/appsettings.json`.
