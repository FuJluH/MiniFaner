# MiniFaner User Guide

Version 1.0.2. The guide is meant for local use without internet access.

MiniFaner controls the fan of the FIREBAT AM02 and GMKtec M5 Plus laptops. The `MiniFanerSvc` service keeps the fan under control after the window is closed, and the `MiniFaner.exe` interface shows telemetry and changes settings.

Before changing settings, make sure the laptop stands on a firm surface. Do not leave it unattended during calibration.

## 1. Preparation

### 1.1 System

- Windows 10 or Windows 11, x64.
- .NET 8 Desktop Runtime x64. If the program reports that .NET is missing, install it from the Microsoft website.
- A few megabytes of free space for profiles and logs.

### 1.2 PawnIO

MiniFaner has no driver of its own: PawnIO 2.2.0 provides access to the controller. You do not install it by hand — the program installs PawnIO itself when it is needed for fan control.

1. Before installation the program asks for explicit consent ("Yes"/"No", "No" by default) and names version 2.2.0 and the official source.
2. After consent it takes the verified local `PawnIO_setup.exe` next to `MiniFaner.exe` or in the `drivers\` folder (next to the program or in the data directory), otherwise it downloads the pinned official 2.2.0 release; size and SHA-256 are verified. The installer runs hidden and requires administrator rights. If the `\.\PawnIO` device is still unavailable, a reboot may be needed; check with `sc query PawnIO`.

Declining leaves telemetry viewing without fan control. The `modules\LpcIO.bin` module already ships next to the program.

### 1.3 Rights

Viewing telemetry and switching the profile are available to a regular user. Administrator rights are needed to install and remove the service, install PawnIO, run calibration, import settings and use standalone mode.

### 1.4 Machines

FIREBAT AM02 and GMKtec M5 Plus are detected automatically. Other machines can be calibrated, but stability is not guaranteed.

## 2. Service installation

The service is installed by `MiniFanerSetup-1.0.2.exe` or from the interface when the program runs from the portable archive.

**Installer.** The recommended way; administrator rights are required.

1. Run `MiniFanerSetup-1.0.2.exe` and confirm the UAC prompt. Release files are Authenticode signed; SmartScreen may warn until the certificate gains reputation.
2. Choose the installer language and the folder: `C:\Program Files\MiniFaner` by default.
3. Tick "Install PawnIO 2.2.0 if it is missing" when the driver is absent; if the task is cleared, the wizard asks for consent in a separate dialog, and declining stops the installation with an explanation.
4. Click "Install": the installer closes the interface, removes the previous service, copies the files, creates the shortcuts and registers the service. Leave "Run MiniFaner" ticked to open the interface without a second UAC prompt.

**From the portable archive.** Unpack `MiniFaner-1.0.2.zip` completely to any location, run `MiniFaner.exe` and click "Install service" on the **Overview** screen or in **Settings → Service**, then confirm UAC.

The service is always registered in `%ProgramFiles%\MiniFaner`, even when the archive is unpacked into `Downloads`: the service is not installed from user folders. Running the installer again or clicking "Install service" again updates the files, and the data in `%ProgramData%\MiniFaner` is kept. The service starts automatically with a delay and restarts after a failure.

Installation without the installer and the interface, from the program folder:

```
MiniFanerSvc.exe --install --target "%ProgramFiles%\MiniFaner"
MiniFanerSvc.exe --status
```

Check: `sc query MiniFanerSvc`, state `RUNNING`.

## 3. First launch

1. Run `MiniFaner.exe` from the shortcut or the Start menu: the program requests elevation itself. Without UAC confirmation the window does not open; cancelling the prompt leaves no processes behind.
2. If the service channel is unavailable and `MiniFanerSvc` is not installed at all, the program offers standalone mode and enables it automatically (section 11). Declining the PawnIO installation leaves the regular interface; there are no repeated attempts.
3. If the service is installed but stopped, the **Overview** screen shows "Start service", "Remove service" and "Refresh"; if the channel does not answer, it shows "Stop service", "Standalone mode" and "Refresh". The "Install service" button (or "Restore service" when the files are gone) installs the service into `%ProgramFiles%\MiniFaner` regardless of where the program runs from.
4. Wait for the temperature and the rpm. By default the temperature is polled every 500 ms and the rpm every 1000 ms.

On the first launch the program creates `config.json` and the `profiles`, `models`, `logs` folders: next to the program in portable mode, and in `%ProgramData%\MiniFaner` after installation into `Program Files`. Once the service is installed the interface works with the service data, and "Open data folder" opens `%ProgramData%\MiniFaner`.

## 4. Overview screen

### 4.1 Indicators

- **Temperature** — °C, scale up to 100.
- **RPM** — rpm, scale up to 5000; a stopped fan shows 0.
- **Speed** — the current fan speed in percent: 10..100 %, where 100 % is the model maximum. 0 % means the fan is stopped.
- **Control source** — "MiniFaner controls" or "Firmware controls", with the uptime below.
- **History** — a chart of temperature, rpm and fan speed.

### 4.2 Controls

- The **Auto**, **Curve**, **Manual** chips switch the mode.
- The profile list and the **Apply** button make a profile active.
- The **Manual speed** slider is visible in manual mode only: 10..100 %, limited by the profile and model maximum.

### 4.3 Warnings

- **The MiniFaner service is not running** — control is unavailable.
- **Unsupported machine** — the reason is shown; in debug mode there is an "Open calibration" button here.
- **Temperature above the threshold** — the guard has tripped.
- **Fan stopped** — the temperature is below the stop threshold.

## 5. Modes

### 5.1 Auto

The firmware controls the fan itself. MiniFaner only reads data and never writes the speed. The safe default choice.

While the interface is closed and no clients are connected, the service does not touch the controller in this mode: temperature and rpm polling stops and CPU load is zero. Connecting the interface or any command resumes polling immediately.

### 5.2 Curve

The speed is computed from a "temperature → speed" curve. The profile minimum and maximum, smoothing, the rate limit, hysteresis and fan stop all apply. The rpm changes smoothly, without sawtooth at the threshold edge.

### 5.3 Manual

A constant speed from the slider. Changes apply immediately and the rate limit does not apply. Handy for checking the fan.

Switching is available on **Overview**, in the tray menu and through **MiniFaner controls the fan**: clearing the tick hands control to the firmware, that is the Auto mode, and ticking it returns the selected profile.

## 6. Profiles

A profile stores the mode, the curve, the speed range, the guard, the intervals and the behaviour. The package ships "Quiet", "Balanced" and "Maximum" (in the Russian interface — Тихий, Сбалансированный, Максимальный).

### 6.1 Creating and deleting

**New** creates a profile based on the current one, **Copy** duplicates the selected one, **Delete** removes a profile. If the active profile is deleted, the standard "Quiet" profile or the first available one is selected.

### 6.2 Main

**Profile name** is used in lists and by the hotkey, **Profile mode** is "Curve" or "Manual", and **Profile speed** is the value for manual mode.

### 6.3 Cooling curve

The editor supports up to 16 points:

- a double click on an empty spot adds a point;
- dragging moves a point;
- a right click deletes a point.

Points are sorted by temperature. The higher the curve, the earlier and stronger the fan spins up.

### 6.4 Speed range

- **Minimum** — 10..100 %.
- **Maximum** — 10..100 %; on both models (AM02 and M5 Plus) 100 % matches the maximum.

A minimum that is too low may give insufficient airflow under load, one that is too high makes the laptop noisy.

### 6.5 Guard and smoothing

- **Guard temperature** — 70..95 °C, 86 by default.
- **Release hysteresis** — 0..10 °C.
- **On guard** — "Auto" or "Fixed".
- **Guard speed** — 10..100 %, for the fixed variant only.
- **Rate limit** — 0..255 units per second, step 5; 0 disables the limit.
- **Temperature smoothing** — 0..10 samples; 0 disables smoothing.

### 6.6 Fan stop

Available in Curve mode only and not for the standard "Maximum" profile.

The "Quiet" profile ships with the stop enabled at 65 °C; in "Balanced" and "Maximum" it is off.

- **Stop threshold** — 30..70 °C.
- **Hysteresis** — 2..10 °C, 8 °C by default.

The fan stops when the temperature falls below the threshold minus the hysteresis, and starts again when the threshold is reached at once with the working speed, with no start-speed hold. The duty is rewritten about once a second, and the read-back runs once every 5 s and is needed only to detect a loss of control. After the guard, stopping is allowed only below 80 °C.

### 6.7 Polling intervals

- **Temperature polling** — 100..5000 ms, step 50, 500 by default.
- **RPM polling** — 250..10000 ms, step 250, 1000 by default.

Polling the temperature less often than every 850 ms delays the guard and the curve response, so 850 ms or faster is recommended.

### 6.8 Speed hold

The firmware periodically restores its own speed, so the service does not write the value once but holds the target: a mismatch is corrected immediately and a target change is applied without waiting for a poll. The hold is on by default and is disabled with the `sync.enabled` key in `config.json`.

- Three failed reads in a row make the read-back untrusted: the hold continues blindly and the target is rewritten every 900 ms so the firmware does not take the fan back. The hold returns after five successful reads in a row and 500 ms without errors.
- Controller bus contention is not treated as an error: the poll is skipped and the hold stays on. If the speed changes more than five times per second, a single warning is written to the log and polling slows down by half, to no more than 200 ms.
- If the temperature is untrusted, the safe speed 180 (100 %) is written and the stop is cancelled: zero speed at an unknown temperature is more dangerous than airflow. The profile target returns once communication is restored.
- The rpm is the proof of the hold: 900 ms after a write it is compared with the value expected for that speed. Rising rpm is not treated as a loss while normal spin-up is in progress. A loss is confirmed by two failed checks in a row (zero rpm counts immediately) and is written to the log as an "rpm loss" line with the reason; control returns to the firmware only if the rpm stays below 60 % of the expected value for more than three seconds or arrives as zero twice.
- Three failed writes in a row return the Auto mode.

Every effective write is visible in the log as a "speed write" line with the reason, the previous value and the rpm, and once a minute a "summary" line reports the number of checks, mismatches, corrections and rpm losses. The `--selfcheck` run counts the hold as proven only when read-back or the rpm confirms it; otherwise the check is printed as `DEGRADED`.

### 6.9 Behaviour and saving

- **On interface close** — "Keep control" or "Return to auto mode".
- **Service thread priority** — "Normal", "Above normal", "High".
- **Save profile** stores the changes, **Apply profile** makes it active; unsaved edits are lost.

## 7. Overheat protection

The guard works in Curve and Manual modes; in Auto the firmware is in charge anyway.

1. The guard trips when the threshold is reached (86 °C by default).
2. In the **Auto** variant control is handed to the firmware.
3. In the **Fixed** variant the utility holds the set speed until the temperature drops.
4. The guard clears when the temperature falls below the threshold by the hysteresis value, and the previous mode is restored.
5. At 95 °C control is always handed to the firmware, even in the fixed variant.

The guard uses the measured temperature, so smoothing does not delay it. After the guard trips, the stop is blocked until the temperature falls below 80 °C.

## 8. Calibration

Calibration is a debug feature. The **Calibration** tab and the button on the "Unsupported machine" card appear only when `MiniFaner.exe --debug` is used; in normal mode the interface does not mention it. If MiniFaner is already running without the key, a second instance does not start: the running program's window opens and a notification says that calibration requires launching with `--debug`.

### 8.1 When and how to prepare

Calibration is needed when the machine is not detected automatically or when the maximum speed and the rpm table must be refined. Connect the power supply, do not work on battery, close heavy programs and make sure the service is running, then launch `MiniFaner.exe --debug` and open the **Calibration** tab.

### 8.2 The procedure

Click **Start calibration** and confirm the warning. The stages are preparation, temperature sensor search, speed register search, fan response check, rpm table measurement, metric choice, model saving, done. The procedure takes about a minute: 9 speed steps from 20 to 180, a hold and a measurement; the fan changes speed several times and may be noisy. At 90 °C calibration aborts automatically, and the **Cancel** button stops it by hand.

### 8.3 Result and risks

The model is saved to `models\cal-*.json` with the name "Calibrated <model>" and is used automatically; if the procedure did not finish, a "Calibration not completed" message appears and the attempt can be repeated. With poor heat dissipation the temperature rises fast; cancelling does not damage profiles, but the model may not be saved.

## 9. Global hotkey

`Ctrl+Alt+F` by default. It switches between the standard "Quiet" and "Maximum" profiles from any application.

To change it: **Settings → Interface → Global hotkey**, then **Save settings**; if the combination is taken, the default one is used. The hotkey works while the interface is running.

## 10. Tray icon

Menu: the "Mode: … · profile: …" line, telemetry, **Show window**, **Profile**, **Mode**, **MiniFaner controls the fan** (the tick shows who controls the fan), **Run at sign-in** (a scheduled task, so no UAC prompt at sign-in), **Exit**; a double click opens the window.

Notifications appear when the guard trips and when the service connection is lost.

## 11. Standalone mode

Standalone mode runs fan control inside the interface process, without the service.

1. At launch, if the service channel is unavailable and `MiniFanerSvc` is not installed at all, the program offers standalone mode and enables it automatically; the `--minimized` and `--profile` arguments are kept and no second UAC prompt is needed.
2. If the service is installed but stopped or unavailable, the program does not take over control: the regular service screens stay. Declining the PawnIO installation leaves the regular interface without repeated attempts.
3. The mode is enabled by hand with the "Start standalone" button on the service card, the "Standalone mode" button or the `MiniFaner.exe --portable` command, with a confirmation. If the service channel is available, the request is ignored; after exit control returns to the firmware.
4. The service can be installed without leaving standalone mode: **Settings → Service** shows installation and restore, start, stop and removal according to the service state. Installation hands the fan to the service, the interface stays open and connects to it without a restart; the "Stop service" button is hidden because there is nothing to stop.

The log is written to `app.log` once the log level is enabled in the settings.

## 12. Settings

### 12.1 Service

Connection state, **Start the interface minimized to tray**, **Run MiniFaner at sign-in** (the scheduled task `MiniFaner`, "Highest privileges" level), **Service log level** ("Off", "Errors", "Information", "Debug"; "Off" by default), the **Save settings**, **Re-request state**, **Stop service** buttons.

### 12.2 Interface and language

**Global hotkey** and a hint about the format. Language: **Russian** or **English**. After saving, the program offers a restart; answering "No" applies the language on the next launch.

### 12.3 Data and about

**Open data folder**, **log**, **models folder**, **Export profile**, **Import profile**, **Export diagnostics**; below that the version and the `MiniFanerSvc` service name.

## 13. Export and import

**Export profile** saves `minifaner-config.json` with the common settings and the active profile name; the profiles themselves and the models are not included. **Import profile** reads the JSON and applies the settings through the service: administrator rights and a running service are required.

**Export diagnostics** (a running service is required) creates a `diagnostics\YYYYMMDD-HHMMSS` folder with logs, settings, profiles, models and hardware information. The package may contain hardware information — check it before sending.

## 14. Logs

- `logs\service.log` — the service, controller and guard errors.
- `logs\app.log` — the interface and standalone mode.
- Rotation: up to 2 MiB, 3 files kept.
- The log level is "Off" by default: until it is enabled in **Settings → Service**, the files stay empty.

An interface crash produces `ui-crash.log`. `MiniFanerSvc.exe --selfcheck` checks the installation without touching the hardware.

## 15. Uninstall

1. Open "Settings → Apps → Installed apps", find "MiniFaner" and click "Uninstall": the `unins000.exe` uninstaller starts with a UAC prompt. It also starts from the "Uninstall MiniFaner" Start menu shortcut or from the `unins000.exe` file in the installation folder.
2. Confirm UAC. The uninstaller closes the interface, stops and removes the service, and deletes the files, the shortcuts, the Start menu folder and the entry in "Installed apps".
3. After removing the files the uninstaller asks whether to delete the settings and logs. "No" is selected by default: the `%ProgramData%\MiniFaner` folder stays on disk. Answering yes deletes it entirely, including profiles, models, logs and calibration, with no way to restore.
4. Unattended removal: `unins000.exe /VERYSILENT` keeps the data, `unins000.exe /VERYSILENT /REMOVEDATA` deletes it without a question; the `/LOG` switch writes an uninstall log.

The service can also be removed from the interface: **Overview** → "Remove service"; the program files and shortcuts stay, and the "Start standalone" button restores control without the service.

## 16. Common problems

**PawnIO did not install.** Enable the log level in the settings and look at `logs\app.log` or `logs\service.log`. For an offline installation put the verified `PawnIO_setup.exe` next to `MiniFaner.exe` or into the `drivers\` folder. If the `\.\PawnIO` device is unavailable after installation, a reboot may be needed; check with `sc query PawnIO`.

**The service does not start.** Check `sc query MiniFanerSvc`, `logs\service.log` and the Windows event log; make sure PawnIO is running; reinstall the service.

**"Unsupported machine".** Check the model; launch `MiniFaner.exe --debug` and run calibration; the refusal reason is visible in the log.

**Calibration does not start or aborts.** It needs a `--debug` launch, administrator rights, a running service and a detectable controller; at 90 °C the procedure aborts — let the laptop cool down and check the power supply and cooling.

**Controller error.** Reboot the laptop and close monitoring and overclocking utilities.

**"Administrator rights are required".** Confirm the UAC prompt. If the prompt is cancelled the window does not open and no processes are left behind — start the program again.

**No rpm.** Check the calibration. Below speed 20 (11 %) the fan may stand still.

**The fan is noisy after exit.** The service keeps controlling it; choose "Auto" or stop the service.

**The language did not change.** The language applies after the application restarts.

**No rights to the data folder.** Writing is done by the service; for manual edits use export, edit and import with administrator rights.

## Appendix A. Ranges

| Parameter | Range | Default |
|---|---|---|
| Guard temperature | 70..95 °C | 86 °C |
| Release hysteresis | 0..10 °C | 3 °C |
| Minimum speed | 10..100 % | 10 % |
| Maximum speed | 10..100 % | 100 % |
| Manual speed | 10..100 % | 67 % |
| Curve points | up to 16 | — |
| Temperature polling | 100..5000 ms | 500 ms |
| RPM polling | 250..10000 ms | 1000 ms |
| Speed hold (`sync.enabled`) | on or off | on |
| Rate limit | 0..255 units/s | 20 units/s |
| Smoothing | 0..10 | 6 |
| Stop: threshold | 30..70 °C | 55 °C |
| Stop: hysteresis | 2..10 °C | 8 °C |
| Hard release | 95 °C | — |
| Stop blocking | 80 °C | — |

## Appendix B. Paths and commands

```
%ProgramFiles%\MiniFaner\MiniFaner.exe
%ProgramFiles%\MiniFaner\MiniFanerSvc.exe
%ProgramData%\MiniFaner\config.json
%ProgramData%\MiniFaner\profiles\
%ProgramData%\MiniFaner\models\
%ProgramData%\MiniFaner\logs\
%ProgramData%\MiniFaner\diagnostics\
```

In portable mode the data lives next to `MiniFaner.exe`. The `MINIFANER_DATA` variable moves the data to another folder.

Service commands: `MiniFanerSvc.exe --status`, `--start`, `--stop`, `--console`, `--selfcheck`, `--verify-model` (resets the model verification cache, so the next check runs in full).

## Appendix C. Safety

- Do not install the program from folders writable by every user.
- Do not disable the guard or raise the threshold above 95 °C.
- Do not run calibration on an unstable surface.
- Check the diagnostics before sending it.
