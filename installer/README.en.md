# MiniFaner installer (Inno Setup 6)

`installer/MiniFaner.iss` builds `dist\MiniFanerSetup-<version>.exe` from the `dist\MiniFaner` folder prepared by `build\publish.ps1`.

## Requirements

- Inno Setup 6.4 or newer (tested on 6.7.3) with the `ISCC.exe` compiler; the Russian wizard texts come from `Languages\Russian.isl`, and without that file the installer stays English-only.
- A prepared `dist\MiniFaner` folder from `build\publish.ps1`: the service, the interface, `README.md`, `modules\LpcIO.bin`, `docs`, `diagnostics`.

## Build

After publishing and signing the files, `build\publish.ps1` calls `ISCC.exe /DMyAppVersion=1.0.1 installer\MiniFaner.iss` and signs `dist\MiniFanerSetup-1.0.1.exe`. The version is passed only through `/DMyAppVersion`; the output folder, the file name and the `ISCC.exe` lookup (`INNO_SETUP_DIR` and the standard install paths) are defined in the script.

## What the wizard does

1. Language, license (`LICENSE`), the `C:\Program Files\MiniFaner` folder, the `MiniFaner` Start menu folder.
2. Tasks: the desktop icon (ticked) and "Install PawnIO 2.2.0 if it is missing" (cleared); without consent the installation stops with an explanation.
3. Closes the running interface, stops and removes the previous `MiniFanerSvc` service; `%ProgramData%\MiniFaner` is not touched.
4. Copies the files, creates the shortcuts, installs the service with a delayed automatic start, verifies the registration and offers to open the interface.

## Removal

`unins000.exe` from "Installed apps" or from the installation folder closes the interface, stops and removes the service, and deletes the files and shortcuts.

Inno Setup cannot add pages to the uninstall wizard, so the data question is asked by a dialog at the start: "Delete the MiniFaner settings and logs?", with "No" as the default button. `/SILENT` and `/VERYSILENT` keep the data, and `/REMOVEDATA` deletes `%ProgramData%\MiniFaner` without a question: `unins000.exe /VERYSILENT /REMOVEDATA`.
