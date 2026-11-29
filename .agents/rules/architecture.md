# Архитектура

## Состав решения

```text
MiniFaner.sln
├── src/MiniFaner.Core      библиотека: конфигурация, движок, оборудование, IPC, калибровка
├── src/MiniFaner.Service   служба Windows (MiniFanerSvc.exe)
├── src/MiniFaner.App       WPF-интерфейс и трей (MiniFaner.exe)
├── src/MiniFaner.Setup     установщик с встроенным пейлоадом
└── tests/MiniFaner.Tests   xUnit-тесты
```

## Направление зависимостей

App → Core, Service → Core, Tests → Core (через `InternalsVisibleTo`). Core не ссылается ни на один проект решения и не имеет `PackageReference`. Копирование общей логики между проектами не допускается: она живёт в Core.

## Каталоги Core

| Каталог | Ответственность |
| ------- | --------------- |
| `Config/` | `AppPaths` (каталог данных), `ConfigStore` (config.json), `ProfileStore` (profiles/), `AppConfig` (config.json) |
| `Engine/` | `FanEngine` (поток управления), `FanCurves` (кривая), `EngineProfile`, `EngineLimits` (пределы модели), `EngineCycle` |
| `Hardware/` | `EcController` (регистры EC), `ModelCatalog`, `ModelDetector`, `MachineModel`, `IFanHardware` |
| `Transport/` | `ITransport`, `PawnTransport` (PawnIO), `FakeEc` для тестов и самопроверки |
| `Native/` | `PawnIoTransport`, `PawnIoInstaller`, `NativeMethods`, `SmfTimer` |
| `Ipc/` | `IpcProtocol` (JSON), `IpcServer`, `IpcClient`, `IpcCodec`, `PipeFactory` |
| `Setup/` | `InstallArguments`, `InstallTarget`, `ServiceControl`, `ServiceImagePath` |
| `Calibration/` | `CalibrationRunner` (12 шагов скважности от 20 до 255), `CalibrationTypes` |
| `Calibration`, `Diagnostics`, `Logging`, `Localization`, `Security`, `Hosting` | `CalibrationRunner`, `SelfCheck`, `ILogSink`/`FileLogSink`, `L`, `DirectoryTrust`, `FanHost` |

## Поток данных

```text
MiniFaner.exe (WPF, ViewModels)
   │  IpcBridge / IpcClient
   ▼
\\.\pipe\minifaner  (JSON: Id, Cmd, Body)
   ▼
MiniFanerSvc.exe → FanHost → FanEngine (фоновый поток)
   │
   ▼
IFanHardware → EcController → PawnIO → IT5570E
```

## Потокобезопасность движка

`FanEngine` держит собственный фоновый поток: состояние в `volatile`-полях (`_mode`), счётчики и профиль — под `lock`-объектами `_sync`, `_cycleSync`, `_writeSync`, `_tempSync`. История циклов ограничена `CycleCapacity = 600`. Порядок захвата блокировок и работу с `_cts` менять нельзя без анализа остановки потока.

## Ключевые решения

- **Две программы вместо одной**: служба продолжает управлять вентилятором после закрытия окна, а интерфейс может работать автономно, когда служба не установлена.
- **Core без NuGet**: публикация single-file без зависимостей, строгое имя и отсутствие внешнего дрейфа версий.
- **PawnIO вместо своего драйвера**: не нужно подписывать kernel-драйвер, модуль `modules/LpcIO.bin` поставляется вместе с программой.
- **Каталог моделей и калибровка**: неподдерживаемая машина проходит калибровку и получает `models/cal-*.json` с таблицей оборотов и живым регистром скважности.
- **Локализация в рантайме**: строки выбираются через `L.T`, а не через .resx; в проекте `NeutralLanguage=ru-RU` и `SatelliteResourceLanguages=en`, поэтому обе локали живут в одной сборке.

## Совместимость IPC

`IpcRequest` содержит `Id`, `Cmd`, `Body`; тело разбирается через `TryGet`, `GetString`, `GetInt`, `GetBool` с запасными значениями. Служба и интерфейс разных версий должны понимать друг друга: неизвестные поля игнорируются. Изменение существующей команды или семантики поля — ломающее изменение.
