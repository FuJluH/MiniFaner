# Сборка, подпись и релиз

## Общие свойства (Directory.Build.props)

| Свойство | Значение | Следствие |
| -------- | -------- | --------- |
| `TargetFramework` | net8.0-windows | только Windows |
| `LangVersion` | 12.0 | синтаксис C# 12 |
| `Nullable` | enable | предупреждения о null становятся ошибками |
| `Platforms`, `PlatformTarget` | x64 | x86 и Any CPU не поддерживаются |
| `RuntimeIdentifier` | win-x64 | публикация под win-x64 |
| `Version` | 1.0.1 | единственный источник версии |
| `SignAssembly`, `AssemblyOriginatorKeyFile` | true, `keys\Key.snk` | строгое имя обязательно |
| `TreatWarningsAsErrors` | true | любой warning валит сборку |
| `EnableNETAnalyzers`, `AnalysisLevel` | true, latest | анализаторы в сборке, отдельного линтера нет |
| `Deterministic` | true | воспроизводимые сборки |
| `NeutralLanguage` | ru-RU | русский — нейтральный язык |
| `SatelliteResourceLanguages` | en | английский поставляется сателлитом |
| `DebugType` | embedded | PDB внутри сборки |

## Команды

```
dotnet restore MiniFaner.sln
dotnet build MiniFaner.sln -c Release
dotnet test tests/MiniFaner.Tests/MiniFaner.Tests.csproj -c Release
powershell -ExecutionPolicy Bypass -File build\publish.ps1
```

Эти же команды зафиксированы в `README.md` (раздел «Сборка, тесты, публикация»).

## Публикация (build\publish.ps1)

1. Читает `Version` из `Directory.Build.props`.
2. Публикует `src/MiniFaner.Service` и `src/MiniFaner.App`: `-c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:PublishReadyToRun=true`.
3. Копирует `MiniFanerSvc.exe` и `MiniFaner.exe` в `dist/MiniFaner` и подписывает оба.
4. Добавляет `README.md`, `modules/LpcIO.bin`, `docs/*.md`, `docs/screenshots`, `diagnostics/README.txt`.
5. Собирает переносимый архив `dist/MiniFaner-<версия>.zip`.
6. Компилирует установщик: `ISCC.exe /DMyAppVersion=<версия> installer/MiniFaner.iss` даёт `dist/MiniFanerSetup-<версия>.exe`, скрипт подписывает его и печатает SHA256.

`ISCC.exe` разыскивается по порядку: переменная `INNO_SETUP_DIR`, `%LOCALAPPDATA%\Programs\Inno Setup 6`, `%ProgramFiles(x86)%\Inno Setup 6`, `%ProgramFiles%\Inno Setup 6`. Если компилятора нет, публикация прерывается с сообщением о недостающей зависимости.

## Подпись

- Сертификат: `keys\CodeSignKey.pfx`; каталог `keys/` в git не попадает, на чистом клоне файла нет.
- Пароль: переменная `MINIFANER_PFX_PASSWORD`, иначе `keys\signing.password`, иначе запасное значение из скрипта — только для локальной сборки, в документацию и коммиты его не переносить.
- Алгоритм SHA256, метка времени RFC3161 (`timestamp.digicert.com`) требует сети; без метки времени подпись считается неуспешной.
- Проверка через `Set-AuthenticodeSignature` и `Get-AuthenticodeSignature`; статус `UntrustedRoot` на машине разработчика только предупреждает, остальные статусы прерывают релиз.
- Подписываются `MiniFaner.exe`, `MiniFanerSvc.exe` и `MiniFanerSetup-<версия>.exe`.

## Установщик (installer/MiniFaner.iss)

Нужен Inno Setup 6.4 или новее. Скрипт упаковывает готовый `dist/MiniFaner` целиком, версию берёт только из `/DMyAppVersion` (без параметра компиляция останавливается), код выхода и подпись — как у остальных файлов релиза. Пейлоад `dist/_payload` и публикация `src/MiniFaner.Setup` в сборку больше не входят; каталог остаётся в дереве как прежний код. Служба устанавливается вызовом `MiniFanerSvc.exe --install --target "<каталог>"` в секции `[Run]`, останавливается и удаляется в `[UninstallRun]`; закрытие интерфейса, удаление прежней службы и прежней установки C#-установщика выполняются в `PrepareToInstall` до копирования файлов, данные в `%ProgramData%\MiniFaner` при обновлении не трогаются. Единственный правильный путь сборки установщика — `build\publish.ps1`; подробности в `installer/README.md`.

## Версия

Меняется только на релизе и в одном месте — `Directory.Build.props`. От неё зависят `dist/MiniFaner-<версия>.zip` и `dist/MiniFanerSetup-<версия>.exe`; в `README.md`, `README.en.md` и руководствах версия упоминается текстом и должна совпадать.

## Что не попадает в git

`bin/`, `obj/`, `dist/`, `publish/`, `keys/`, `*.zip`, `*.log`, `TestResults/`, `*.dmp` — см. `.gitignore`.
