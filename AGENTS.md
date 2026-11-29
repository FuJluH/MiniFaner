<!-- AGENTS-GENERATED-START -->
# AGENTS.md

> Совместимо со стандартом agents.md. Детальные правила: `.agents/rules/architecture.md`, `testing.md`, `localization.md`, `build-release.md`, `git-workflow.md`.

## Обзор проекта

MiniFaner — управление вентилятором ноутбуков **FIREBAT AM02** и **GMKtec M5 Plus** под Windows 10/11 x64. Доступ к контроллеру EC **ITE IT5570E** идёт через PawnIO и модуль `modules/LpcIO.bin`; собственного драйвера в проекте нет.

В поставку входят три исполняемых файла:

- `MiniFanerSvc.exe` — служба Windows, владеет вентилятором и продолжает работу после закрытия окна;
- `MiniFaner.exe` — WPF-интерфейс и значок в трее;
- `MiniFanerSetup.exe` — установщик Inno Setup по скрипту `installer/MiniFaner.iss`; собирается `build\publish.ps1` из готового `dist/MiniFaner`.

Служба и интерфейс общаются по именованному каналу `\\.\pipe\minifaner` (JSON-протокол, `src/MiniFaner.Core/Ipc/`). Если служба не установлена, интерфейс умеет управлять вентилятором автономно.

Документация: `README.md` (русский, основной), `README.en.md`, `docs/UserGuide.ru.md`, `docs/UserGuide.en.md` — от 200 до 392 строк каждый, целиком не импортировать. Лицензия — Apache-2.0 (`LICENSE`).

## Команды установки и сборки

- Восстановить пакеты: `dotnet restore MiniFaner.sln`
- Собрать всё: `dotnet build MiniFaner.sln -c Release`
- Прогнать тесты: `dotnet test tests/MiniFaner.Tests/MiniFaner.Tests.csproj -c Release`
- Собрать и подписать релиз: `powershell -ExecutionPolicy Bypass -File build\publish.ps1`
- Служба в консоли, без установки: `.\src\MiniFaner.Service\bin\x64\Release\net8.0-windows\win-x64\MiniFanerSvc.exe --console`
- Самопроверка без оборудования: `MiniFanerSvc.exe --selfcheck`, `MiniFaner.exe --selfcheck`

## Стек

| Слой | Технология | Версия |
| ---- | ---------- | ------ |
| Платформа | .NET, Windows | net8.0-windows, Windows 10/11 x64 |
| Язык | C# | LangVersion 12.0, Nullable enable |
| Интерфейс | WPF + WinForms (трей, иконки) | в составе .NET 8 Desktop Runtime |
| Тесты | xUnit, Microsoft.NET.Test.Sdk, xunit.runner.visualstudio | 2.7.0, 17.9.0, 2.5.7 |
| Оборудование | PawnIO + модуль `modules/LpcIO.bin` | PawnIO 2.2.0 |
| Связь UI и службы | System.IO.Pipes + System.Text.Json | в составе .NET 8 |
| Сборка | MSBuild, `Directory.Build.props` | RID win-x64, строгое имя `keys/Key.snk` |

Внешних NuGet-зависимостей у `MiniFaner.Core` нет: пакеты подключены только в тестовом проекте.

## Файлы проекта

```text
src/MiniFaner.Core/      конфигурация, движок, оборудование, IPC, калибровка, журналы
  Engine/                FanEngine.cs, FanCurves.cs, EngineProfile.cs, EngineLimits.cs, EngineCycle.cs
  Hardware/              EcController.cs, ModelCatalog.cs, ModelDetector.cs, MachineModel.cs, IFanHardware.cs
  Ipc/                   IpcProtocol.cs, IpcServer.cs, IpcClient.cs, IpcCodec.cs, PipeFactory.cs
  Config/                AppPaths.cs, AppConfig.cs, ConfigStore.cs, ProfileStore.cs
  Transport/             ITransport.cs, PawnTransport.cs, FakeEc.cs
  Native/                PawnIoTransport.cs, PawnIoInstaller.cs, NativeMethods.cs, SmfTimer.cs
  Setup/                 InstallTarget.cs, ServiceControl.cs, InstallArguments.cs, ServiceImagePath.cs
  Calibration/           CalibrationRunner.cs, CalibrationTypes.cs
  Diagnostics/ Logging/ Localization/ Security/ Hosting/
src/MiniFaner.Service/   служба: Program.cs, ServiceRunner.cs, ServiceInstaller.cs, ConsoleMode.cs
src/MiniFaner.App/       WPF: Program.cs, MainWindow.xaml(.cs), ViewModels/, Controls/, TrayIcon.cs
tests/MiniFaner.Tests/   13 файлов тестов, FakeFanHardware.cs, Usings.cs
build/                   publish.ps1, make-icon.ps1, package/diagnostics/README.txt
modules/                 LpcIO.bin — модуль PawnIO
keys/                    Key.snk, CodeSignKey.pfx, signing.password (в git не попадает)
docs/                    UserGuide.ru.md, UserGuide.en.md, screenshots/
installer/               MiniFaner.iss — скрипт Inno Setup 6, README.md/README.en.md
dist/                    результат публикации (в git не попадает)
```

## Карта задач

| Задача | Файлы |
| ------ | ----- |
| Кривая, режимы, защита, остановка вентилятора | `src/MiniFaner.Core/Engine/FanEngine.cs`, `FanCurves.cs`, `EngineLimits.cs` |
| Регистры EC, определение модели, калибровка | `src/MiniFaner.Core/Hardware/EcController.cs`, `ModelCatalog.cs`, `ModelDetector.cs`, `Calibration/CalibrationRunner.cs` |
| Протокол и канал служба-интерфейс | `src/MiniFaner.Core/Ipc/IpcProtocol.cs`, `IpcServer.cs`, `IpcClient.cs` |
| Служба Windows, установка и удаление | `src/MiniFaner.Service/Program.cs`, `ServiceRunner.cs`, `src/MiniFaner.Core/Setup/ServiceControl.cs` |
| Экраны и поведение интерфейса | `src/MiniFaner.App/MainWindow.xaml`, `ViewModels/MainViewModel.cs` |
| Тексты интерфейса | `src/MiniFaner.App/Localization/UiStrings.cs`, `src/MiniFaner.Core/Localization/L.cs` |
| Установщик | `installer/MiniFaner.iss`, `build/publish.ps1` |
| Каталог данных, config.json, профили | `src/MiniFaner.Core/Config/AppPaths.cs`, `ConfigStore.cs`, `ProfileStore.cs` |
| Релиз, подпись, версия | `build/publish.ps1`, `Directory.Build.props`, `keys/` |

## Цикл проверки

После каждой правки кода. Задача не считается выполненной, пока не прошли оба шага:

```
dotnet build MiniFaner.sln -c Release
dotnet test tests/MiniFaner.Tests/MiniFaner.Tests.csproj -c Release
```

Предупреждения считаются ошибками: `TreatWarningsAsErrors=true`, `EnableNETAnalyzers=true`, `AnalysisLevel=latest`. Отдельного линтера нет — анализаторы запускаются сборкой.

Точечно: `dotnet test tests/MiniFaner.Tests/MiniFaner.Tests.csproj -c Release --filter FullyQualifiedName~FanEngineTests`.

## Перед коммитом

- Сборка без предупреждений и зелёные тесты.
- Новая ветка поведения (порог, режим, команда IPC, шаг установки) закрыта тестом в `tests/MiniFaner.Tests/`.
- Пользовательские строки добавлены и по-русски, и по-английски; документация обновлена парой.
- В индекс не попали `keys/`, `dist/`, `bin/`, `obj/`.

## Стиль кода

- Файловые namespace (`namespace MiniFaner.Core.Engine;`), классы `sealed`, интерфейсы с префиксом `I`.
- Явные типы вместо `var`; `readonly`-поля с префиксом `_` объявляются после `const`; Nullable включён — для отсутствия значения `string?` и `is null`.
- Публичные члены — PascalCase, параметры и локальные — camelCase; без сокращений, кроме доменных (Duty, Rpm, Ec, Ipc).
- Комментариев в коде нет: ни XML-doc, ни строчных. Единственное исключение — шаблонные комментарии WPF в `src/MiniFaner.App/AssemblyInfo.cs`.
- JSON — System.Text.Json, модели с `init`, разбор тела запроса через помощники `IpcRequest` (`GetString`, `GetInt`, `GetBool`).
- Тексты интерфейса — только через `L.T("русский", "english")` в Core и через свойства `UiStrings` в App; литеральных строк в XAML нет.

## Жёсткие правила

1. Сборка обязана быть без предупреждений: любой warning — ошибка сборки.
2. Любая пользовательская строка существует на двух языках; любая правка `README.md` или руководства повторяется в английской версии.
3. `MiniFaner.Core` не получает NuGet-зависимостей: пакеты есть только в тестовом проекте, добавлять их без отдельного решения нельзя.
4. Тесты не обращаются к реальному оборудованию: только `FakeEc` и `FakeFanHardware`. Работа с EC — через `IFanHardware` и `ITransport`.
5. Пороги безопасности меняются только с подтверждением на живой машине: защита `GuardTemp` 86 °C по умолчанию (допустимо 70..95; при срабатывании включается обдув, повторная остановка не раньше 80 °C), жёсткий сброс `HardReleaseTemp` 95 °C, границы скважности 18..183 у обеих моделей, значения 200, 220 и 255 помечены как опасные, уровень `0x077D` = 6 только у M5 Plus.

## Запрещено

- **Никогда** не коммитить содержимое `keys/` (`Key.snk`, `CodeSignKey.pfx`, `signing.password`) и не выводить пароль подписи либо значение `MINIFANER_PFX_PASSWORD`.
- **Никогда** не править `bin/`, `obj/`, `dist/` и сгенерированные `*.g.cs` вручную — это результат сборки.
- **Никогда** не менять `<Version>` в `Directory.Build.props` в рамках обычной задачи: версия меняется на релизе и должна совпадать с именами файлов в `dist/` и с текстом документации.
- **Никогда** не запускать публикацию (`build\publish.ps1`), установку или удаление службы без просьбы пользователя.

## Границы

Сначала спросить:

- изменение записи в EC, регистров, таблиц оборотов, логики защиты и остановки вентилятора;
- установка, удаление и параметры службы Windows, перезапуск через UAC;
- формат IPC-протокола — он должен читаться службой и интерфейсом разных версий;
- подпись и установщик.

Ни при каких условиях:

- секреты из `keys/` и любые пароли в коде, журналах, тестах и коммитах;
- сброс и force-push в `main`, правки в чужой рабочей копии;
- удаление данных пользователя в `%ProgramData%\MiniFaner` без явной команды.

## Артефакты сборки

Исходники — в `src/` и `tests/`. Каталоги `bin/`, `obj/`, `dist/`, `publish/` игнорируются git и пересоздаются сборкой. В поставку файлы попадают только через `build/publish.ps1`.

## Подсистемные правила

### `src/MiniFaner.Core/`

Ядро не знает о WPF и о правах администратора. Работа с железом — только через `IFanHardware` и `ITransport`; журналирование — через `ILogSink`, не через `Console`. Ядро не ссылается на другие проекты решения.

### `src/MiniFaner.App/`

WPF плюс WinForms только для трея и иконок; глобальные usings `System.Drawing` и `System.Windows.Forms` убраны, предупреждение WFAC010 подавлено осознанно. Состояние экрана держать во `ViewModels/MainViewModel.cs`, code-behind оставлять тонким.

### `src/MiniFaner.Service/`

Служба не показывает интерфейс и не требует интерактивного сеанса; консольный режим (`--console`) — для отладки без установки службы.

## Документация

Меняя пользовательское поведение, обновить все поверхности:

1. `src/MiniFaner.App/Localization/UiStrings.cs` — тексты окна;
2. `README.md` и `README.en.md` — возможности, режимы, требования;
3. `docs/UserGuide.ru.md` и `docs/UserGuide.en.md` — подробные сценарии;
4. `docs/screenshots/` — пары `ru-*.png` и `en-*.png`, если менялся вид экрана.

## Подводные камни

- Только Windows x64: `Platforms` и `PlatformTarget` равны `x64`, RID `win-x64`; в решении конфигурации Any CPU и x86 сведены к x64. Другие платформы не поддерживаются.
- Установленный SDK — 10.0.402, файла `global.json` нет, цель — net8.0-windows. Анализаторы более нового SDK дают предупреждения, которые из-за `TreatWarningsAsErrors` валят сборку.
- `build\publish.ps1` требует `keys\CodeSignKey.pfx`: на чистом клоне файла нет, скрипт падает на шаге подписи. Пароль берётся из `MINIFANER_PFX_PASSWORD`, затем из `keys\signing.password`.
- Подпись Authenticode с меткой времени RFC3161 требует сети; на машине разработчика статус цепочки `UntrustedRoot` только предупреждает, остальные статусы прерывают публикацию.
- Строгое имя: `MiniFaner.Core` объявляет `InternalsVisibleTo` для `MiniFaner.Tests` с открытым ключом. Замена `keys\Key.snk` ломает и сборку, и доступ тестов к internal-членам.
- Каталог данных: рядом с exe, если он не защищён, иначе `%ProgramData%\MiniFaner`; переменная `MINIFANER_DATA` переопределяет путь. Служба ставится в `%ProgramFiles%\MiniFaner`.
- Второй экземпляр интерфейса не запускается: мьютекс `Local\MiniFaner.UI`, повторный запуск показывает уже открытое окно.

## Готово, когда

1. `dotnet build MiniFaner.sln -c Release` проходит без предупреждений.
2. `dotnet test tests/MiniFaner.Tests/MiniFaner.Tests.csproj -c Release` зелёный; для новой ветки поведения добавлен тест.
3. Пользовательские строки есть на двух языках, документация обновлена парой.
4. Новые комментарии в коде не появились, `<Version>` не менялась.
5. Изменение проверено на живом сценарии либо честно помечено как непроверенное на оборудовании.

## Релиз

1. Обновить `<Version>` в `Directory.Build.props` и упоминания версии в `README.md`, `README.en.md`, руководствах.
2. Запустить `powershell -ExecutionPolicy Bypass -File build\publish.ps1`.
3. Скрипт публикует службу и интерфейс в `dist/MiniFaner`, копирует `README.md`, `modules/LpcIO.bin`, `docs/` и `diagnostics/README.txt`, подписывает оба exe, собирает `dist/MiniFaner-<версия>.zip`, затем компилирует `installer/MiniFaner.iss` через ISCC, подписывает `dist/MiniFanerSetup-<версия>.exe` и печатает его SHA256.
4. Проверить, что имена совпадают с версией, а подпись валидна.

## Правила репозитория

Ветка по умолчанию — `main`, remote — `https://github.com/FuJluH/MiniFaner.git`. Наблюдаемый стиль истории — коммиты с версией в заголовке (`MiniFaner 1.5.0`); переход на Conventional Commits — отдельное решение. Подробнее в `.agents/rules/git-workflow.md`.

## Файлы правил

- `.agents/rules/architecture.md` — слои, зависимости, IPC, данные;
- `.agents/rules/testing.md` — xUnit, фейки, что покрывать;
- `.agents/rules/localization.md` — двуязычные строки и документы;
- `.agents/rules/build-release.md` — сборка, подпись, артефакты;
- `.agents/rules/git-workflow.md` — коммиты, ветки, проверки.
<!-- AGENTS-GENERATED-END -->
