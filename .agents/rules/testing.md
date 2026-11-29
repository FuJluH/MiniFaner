# Тесты

## Запуск

xUnit 2.7.0, Microsoft.NET.Test.Sdk 17.9.0, xunit.runner.visualstudio 2.5.7; `global using Xunit` в `Usings.cs`.

| Команда | Назначение |
| ------- | ---------- |
| `dotnet test tests/MiniFaner.Tests/MiniFaner.Tests.csproj -c Release` | все тесты |
| `dotnet test tests/MiniFaner.Tests/MiniFaner.Tests.csproj -c Release --filter FullyQualifiedName~FanEngineTests` | один класс |
| `dotnet test tests/MiniFaner.Tests/MiniFaner.Tests.csproj -c Release --filter FullyQualifiedName~FanCurvesTests` | подсистема кривых |

## Файлы

```text
tests/MiniFaner.Tests/
├── FanEngineTests.cs        29 тестов: решения движка, защита, сглаживание
├── InstallSetupTests.cs     24: аргументы, каталог установки, путь службы
├── ModelTests.cs            17: каталог моделей, определение, ремонт
├── IpcTests.cs              14: кодирование, сервер, клиент
├── CalibrationTests.cs      12: прогон калибровки, прерывания
├── ProfileTests.cs          11: хранение и применение профилей
├── FanStopTests.cs           7: остановка вентилятора и повторный пуск
├── FanCurvesTests.cs         6: интерполяция и стандартные кривые
├── ProfileLanguageTests.cs   5: переименование стандартных профилей
├── ConfigTests.cs            4: чтение и запись config.json
├── TransportTests.cs         4: транспорт и фейки
├── VerifyModelTests.cs       3: проверка модели
├── DiagnosticsTests.cs       2: пакет диагностики
├── FakeFanHardware.cs       фейк IFanHardware с картой регистров
└── Usings.cs                global using Xunit
```

Всего 138 тестов, все объявлены через `[Fact]`; `[Theory]` и `[InlineData]` в проекте не используются.

## Правила

- Класс тестов — `sealed`, имя файла `<Область>Tests.cs`, метод — фраза в PascalCase: `QuietCurveMatchesSpecification`, `EvaluateInterpolatesBetweenNeighbouringPoints`.
- Реальное оборудование не нужно и не используется: железо подменяется `FakeFanHardware` (`IFanHardware`) и `FakeEc` (`ITransport`). Тест, которому требуется EC или PawnIO, спроектирован неверно.
- Ожидаемые значения пишутся явно, с точностью: `Assert.Equal(0.12, curve[0].DutyFraction, 3)`.
- Тесты видят internal-члены Core через `InternalsVisibleTo` со строгим именем; ослаблять видимость публичными API ради тестов не нужно и не следует.
- Тесты не читают и не пишут `%ProgramData%\MiniFaner`, реальные профили и реестр службы: путь данных и фейки задаются явно внутри теста.

## Что покрывать

- Движок: новые режимы, пороги, гистерезис, сглаживание, защита, остановка и повторный пуск.
- Профили и конфиг: значения по умолчанию, повреждённый JSON.
- IPC: новые команды, некорректное тело запроса, закрытие соединения.
- Установка: разбор аргументов, целевой каталог, путь образа службы, удаление.
- Кривые: границы диапазона, точки вне диапазона, монотонность.

## Что тестами не проверяется

Реальная запись в EC, калибровка на живой машине, установка службы и работа установщика — только вручную на поддерживаемом ноутбуке. Отсутствие теста здесь не ошибка, но и утверждать работоспособность по зелёным тестам нельзя.
