# MiniFaner

**MiniFaner 1.0.2** controls the fan of the **FIREBAT AM02** and **GMKtec M5 Plus** laptops under Windows 10/11 x64. The `MiniFanerSvc` service keeps controlling the fan after the window is closed, and the `MiniFaner.exe` interface shows telemetry and changes settings.

Full guide — [docs/UserGuide.en.md](docs/UserGuide.en.md); Russian version — [README.md](README.md) and [docs/UserGuide.ru.md](docs/UserGuide.ru.md). Sources and releases — [github.com/FuJluH/MiniFaner](https://github.com/FuJluH/MiniFaner).

## Features

- **Auto**, **Curve** and **Manual** modes;
- profiles with a cooling curve of up to 16 points, a speed range, a rate limit and smoothing;
- a temperature guard with hysteresis and a hard release at 95 °C;
- fan stop at low temperature (Curve mode only);
- calibration of unknown models and an rpm table — the debug mode `MiniFaner.exe --debug`;
- a global profile hotkey, a tray icon, a chart of temperature, rpm and speed;
- automatic PawnIO installation and standalone mode when the service is not installed;
- Russian and English interface.

## Screens

![Overview: temperature, rpm and fan speed](docs/screenshots/en-overview.png)

![Profiles: cooling curve and speed range](docs/screenshots/en-profiles.png)

![Settings: service, global hotkey, language and data](docs/screenshots/en-settings.png)

## Requirements

- Windows 10 or Windows 11, x64.
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) (x64), if it is not installed.
- PawnIO 2.2.0 — installed automatically after explicit consent, not needed by hand. The `modules\LpcIO.bin` module ships with the package.
- A FIREBAT AM02 or GMKtec M5 Plus laptop. Other machines need calibration, which is available only with `MiniFaner.exe --debug`.
- Administrator rights: UAC is requested on every launch. The rights are needed for the service, PawnIO, calibration, settings import and standalone mode.

## Installation

Release 1.0.2 contains `MiniFanerSetup-1.0.2.exe` (the installer) and `MiniFaner-1.0.2.zip` (the portable archive).

### Installer

The recommended way. A wizard with a Russian or English interface, the license, a folder choice and tasks; administrator rights are required. The files are Authenticode signed, and SmartScreen may warn until the certificate gains reputation.

1. Run `MiniFanerSetup-1.0.2.exe`, confirm UAC, choose the language and the folder (`C:\Program Files\MiniFaner` by default).
2. Tick "Install PawnIO 2.2.0 if it is missing" when the driver is absent: without consent the installer does not install it and stops the installation with an explanation.
3. Click "Install": the installer closes the interface, stops and removes the previous service, copies the files, creates the shortcuts and registers the service with a delayed automatic start and restart on failure.
4. Leave "Run MiniFaner" ticked: the interface opens without a second UAC prompt and shows "Service connected".

Shortcuts appear in the Start menu (the `MiniFaner` folder) and on the desktop when that task is ticked; removal goes through "Settings → Apps" or the `unins000.exe` file in the installation folder. Running the installer again updates the files and the service, and the data in `%ProgramData%\MiniFaner` is kept.

On removal the uninstaller closes the interface, stops and removes the service, deletes the files and shortcuts, and then asks whether to delete the settings and logs. "No" is selected by default: `%ProgramData%\MiniFaner` stays on disk, while a yes answer deletes it entirely, including profiles, models, logs and calibration, with no way to restore. An unattended removal (`/SILENT`, `/VERYSILENT`) keeps the data, and the `/REMOVEDATA` switch deletes it without a question.

### Portable archive

1. Unpack `MiniFaner-1.0.2.zip` completely into any local folder and run `MiniFaner.exe`.
2. Click "Install service" on the **Overview** tab or in **Settings → Service** and confirm UAC. The service is always registered in `%ProgramFiles%\MiniFaner`; it is not installed from user folders.
3. Wait for "Service connected". If "Unsupported machine" is shown, close MiniFaner, run `MiniFaner.exe --debug` and calibrate.

Installing again from the interface updates the files just like the installer and also tries to install PawnIO 2.2.0; a failure is reported as a warning and does not stop the installation.

## Modes

| Mode | What it does |
|---|---|
| **Auto** | The firmware controls the fan. The utility only reads the temperature and rpm and never writes the speed. |
| **Curve** | The speed is computed from a "temperature → speed" curve, taking the minimum, the maximum, smoothing and the rate limit into account. |
| **Manual** | A constant speed from the "Manual speed" slider, 10..100 % (limited by the model and profile maximum). |

The mode is switched on the "Overview" tab, in the tray icon menu or through "MiniFaner controls the fan": clearing the tick enables Auto, ticking it returns the selected profile.

In Auto mode the service does not touch the fan while no client is connected: temperature and rpm polling stops, nothing is written and CPU load is zero. Connecting the interface or any command resumes polling immediately.

## Profiles

The package ships three profiles: **Quiet**, **Balanced** and **Maximum** (in the Russian interface — Тихий, Сбалансированный, Максимальный). A profile defines the mode, the curve, the speed range, the guard settings, the polling intervals, smoothing and the rate limit. By default the temperature is polled every 500 ms and the rpm every 1000 ms.

- Curve: up to 16 points; a double click adds a point, dragging moves it, a right click deletes it.
- Speed: 10..100 %; 0 % is a stopped fan, and 100 % matches the model maximum.
- "Save profile" stores the changes, "Apply profile" makes a profile active; the global hotkey (`Ctrl+Alt+F` by default) switches between "Quiet" and "Maximum".

## Guard

- "Guard temperature": 70..95 °C, **86 °C** by default; the guard clears when the temperature falls below the threshold by the "Release hysteresis" (0..10 °C).
- "On guard": **Auto** hands control to the firmware; **Fixed** holds the "Guard speed" (10..100 %) until the temperature drops.
- At **95 °C** control is always handed to the firmware, even in the fixed variant.

Fan stop is available in Curve mode only: threshold 30..70 °C, hysteresis 2..10 °C (8 °C by default). After the guard, stopping is allowed only below 80 °C. The "Quiet" profile ships with the stop enabled at 65 °C, in "Balanced" and "Maximum" it is off, and in manual mode it does not apply.

## Speed hold

The firmware periodically restores its own speed, so the service rewrites the target once per tick, about once a second: the firmware does not take the fan back and the controller sees about three accesses per second. The hold is on by default and is disabled with the `sync.enabled` key in `config.json`.

- If the read-back is untrusted (three failed reads in a row), the target is still rewritten on every tick so the firmware does not take the fan back; the hold returns after five successful reads. The duty is read back once every 5 s and serves only as a control-loss detector.
- If the temperature is untrusted, the safe speed 180 (100 %) is written immediately and the stop is cancelled; the profile target returns once communication is restored.
- If the rpm does not match the written speed, the event goes to the log; control returns to the firmware only when the rpm stays below 60 % of the expected value for more than three seconds or arrives as zero twice. Three failed writes in a row return the Auto mode.

## Calibration

Calibration is a debug feature: the **Calibration** tab and the button on the "Unsupported machine" card appear only with `MiniFaner.exe --debug`, and a second instance started without the key does not start and opens the window of the running program.

It is needed when the machine is not detected automatically or the rpm table must be refined.

- It takes about a minute: 9 speed steps from 20 to 180, a hold and an rpm measurement.
- At 90 °C the procedure aborts automatically; administrator rights and mains power are required.
- The fan will be noisy; do not run calibration on low battery.
- The result is saved to `models\cal-*.json` and used automatically.

## Global hotkey

`Ctrl+Alt+F` by default; it is changed in **Settings → Interface → Global hotkey**. If the combination is taken, the default one is used. The hotkey works while the interface is running; the service keeps controlling the fan without it.

## Standalone mode

If `MiniFanerSvc` is not installed at all, the program offers standalone mode at launch and enables it automatically: the interface already runs with administrator rights, so control starts at once. If the service is installed but stopped or unavailable, the program does not take over control: the service screens with restore and start stay.

The mode is enabled by hand with the "Start standalone" button on the service card or the `MiniFaner.exe --portable` command; if the service channel is available, the request is ignored. After exit control returns to the firmware, and installing the service from **Settings → Service** hands the fan to it without restarting the interface.

## Interface language

**Settings → Language**: "Russian" or "English". The change applies after a restart, and the program offers one right away.

## Data and configuration

The data lives next to the program in portable mode and in `%ProgramData%\MiniFaner` after installation, shared by the service and the interface; the `MINIFANER_DATA` variable sets another folder.

- `config.json` — common settings, including the `sync` section of the speed hold; `profiles\` — profiles; `models\` — machine models, including calibrated ones.
- `logs\` — `service.log` and `app.log` (rotation at 2 MiB, 3 files kept); logging is off by default, the level is enabled in **Settings → Service**.
- `diagnostics\` — diagnostics packages.

## Command line

Service:

```
MiniFanerSvc.exe --install [--target "<folder>"] [--accept-pawnio]
MiniFanerSvc.exe --uninstall | --start | --stop | --status
MiniFanerSvc.exe --console | --selfcheck | --verify-model | --help
```

Interface:

```
MiniFaner.exe [--portable] [--minimized] [--debug] [--profile "Name"]
MiniFaner.exe --selfcheck | --install-service | --uninstall-service
MiniFaner.exe --start-service | --stop-service
```

Installer (Inno Setup) and removal:

```
MiniFanerSetup-1.0.2.exe                          installation wizard
MiniFanerSetup-1.0.2.exe /VERYSILENT /DIR="<folder>" /TASKS="desktopicon,pawnio"
MiniFanerSetup-1.0.2.exe /VERYSILENT /TASKS=""    no desktop icon and no PawnIO consent
unins000.exe /VERYSILENT                          removal, data is kept
unins000.exe /VERYSILENT /REMOVEDATA              removal together with %ProgramData%\MiniFaner
```

`/SILENT` shows the installation progress without questions, `/VERYSILENT` runs windowless, and `/LOG="<file>"` writes a wizard log. A silent run with an empty task list stops when the PawnIO driver is not installed.

## Troubleshooting

- **"The MiniFaner service is not running"** — check `sc query MiniFanerSvc`, run `MiniFanerSvc.exe --start` as administrator, enable the log level and look at `logs\service.log`.
- **"Unsupported machine"** — run `MiniFaner.exe --debug` and calibrate, or check that this is an AM02 / M5 Plus.
- **PawnIO did not install** — enable the log level and look at `logs\app.log` (standalone mode) or `logs\service.log` (service); for an offline installation put the verified `PawnIO_setup.exe` next to `MiniFaner.exe` or into the `drivers\` folder. If the `\.\PawnIO` device is unavailable, a reboot may be needed.
- **"Administrator rights are required"** — confirm the UAC prompt; after cancelling, the window does not open, so start the program again.
- **EC error** — reboot the laptop and close other programs that access the controller.
- **No rpm** — check the calibration. Below speed 20 (11 %) the fan may stand still.
- **The fan is noisy after exit** — the service keeps controlling it; choose "Auto" or stop the service.
- **The language did not change** — the language applies after the application restarts.

## License

Apache-2.0, see [LICENSE](LICENSE).
