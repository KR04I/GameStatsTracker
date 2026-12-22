# GameStatsTracker

Официальные сборки бесплатны. Опубликованный оригинальный код распространяется
под [MIT](LICENSE). Права на сторонние библиотеки, шрифты и игровые материалы
определяют их правообладатели. См. [соглашение](USER-AGREEMENT.md),
[конфиденциальность](PRIVACY.md), [название и происхождение сборок](BRANDING.md)
и [сторонние компоненты](THIRD-PARTY-NOTICES.md).

Приложение на .NET 10 и Avalonia 12 для отслеживания прохождения игр. Библиотека
показывает игры из подписанного каталога. Нажмите **Установить** на нужной карточке,
затем **Открыть**. Для установки с диска выберите **Из файла .gstgame**. Кнопка
**Удалить** убирает трекер, но сохраняет личные отметки и настройки карты.

## Быстрый запуск из исходников (PowerShell)

Из корня репозитория, с установленным .NET SDK с поддержкой `net10.0`:

```powershell
./Build-Feed.ps1
dotnet run --project GameStatsTracker.Desktop
```

Первая команда собирает опубликованные игры в `artifacts/release-feed` и создаёт
пару локальных ключей в `artifacts`. Debug-сборка автоматически находит каталог
и открытый ключ. Для выборочной сборки укажите `-Games Gta3De`. Сборка пакетов
не устанавливает их. Для нового выпуска нужна пустая выходная папка: старый
пакет или обложка не должны случайно попасть в раздачу. При повторной сборке
задайте новый `-Output` и укажите путь через `GST_FEED` либо предварительно
переместите старую папку.

| Трекер | Постоянный ID | Проект контента |
|---|---|---|
| GTA III — Definitive Edition | `gta3-de` | [game.gstproj](Modules/Gta3De/Project/game.gstproj) |
| BioShock - Legacy Edition | `bioshock-legacy` | [game.gstproj](Modules/BioShock/Project/game.gstproj) |

### Статус трекера

В [Modules/releases.json](Modules/releases.json) укажите `status` для каждого модуля:

- `released` — `Build-Feed.ps1` собирает модуль и включает подписанный пакет в каталог.
- `inDevelopment` — Desktop показывает название, издание и отметку **В разработке**.
  Скрипт пропускает сборку модуля и чтение его проекта. В каталоге и папке раздачи
  нет пакета, обложки, карт и DLL этой игры. Приложение блокирует в том числе
  установку из файла, загрузку из старого каталога и открытие ранее установленной
  версии. Данные на диске сохраняются.

Список встроен в приложение и в утилиту публикации. При изменении статуса
пересоберите **и Desktop, и каталог**. При публикации по HTTPS уберите старые
недоступные пакеты и обложки с сервера. Обычный `dotnet build` всего решения
по-прежнему проверяет исходники всех модулей.

Для локальной разработки и работы с GST-DevTools доступен отдельный каталог
`artifacts/feed` с локальным ключом. Пример для одной ещё не выпущенной игры:

```powershell
./Build-Feed.ps1 -Development -Games BioShock
$env:GST_DEVELOPMENT = '1'
try { dotnet run --project GameStatsTracker.Desktop -c Debug }
finally { Remove-Item Env:GST_DEVELOPMENT }
```

В этом режиме каталог обновляется по одной игре. Если задан `GST_FEED`, он
имеет приоритет над путём по умолчанию для Debug. Release игнорирует
`GST_DEVELOPMENT`. Каталог разработки не предназначен для распространения.

В окне игры отображаются цели по категориям и поиск **Объекты и связи**.
Ссылки позволяют переходить от задания или счётчика к достижению и обратно.
Показатели рассчитываются только по объектам заданного профиля. 100% одной
категории не означает полного прохождения игры. Отсутствие подтверждённых данных
обозначается отдельно. Получение достижения подтверждает Steam, а не счётчик игры.

## Состав приложения

- `GameStatsTracker.Desktop` — библиотека, управление установкой, сессия активной
  игры и универсальная страница для проектов без кода. При открытии игры её
  подписанные DLL загружаются в отдельный `AssemblyLoadContext`. При выходе
  сессия закрывает окна и останавливает опрос игры.
- `GameStatsTracker.Core`, `GameStatsTracker.Maps.Core`, `GameStatsTracker.Maps.Avalonia`
  — снимки состояния, Steam, формат карт и общие элементы карты.
- `GameStatsTracker.SDK` — контракты `IGameModule`, `GameContext`, `GameProject`,
  проверка содержимого, связей и целей. `GameStatsTracker.SDK.Avalonia` —
  `IGamePage`, карта и окна достижений, доступные всем играм.
- `GameStatsTracker.Packages` — загрузка, кэширование, проверка подписи, установка,
  обновление и удаление. `tools/GST.Publisher` — отдельная утилита сборки пакетов.
- `Modules/<игра>` — страница, код интеграции и контент; `GameStatsTracker.Games.*`
  — специализированные источники статистики. `Modules/Export` — утилита первичного
  переноса исходных каталогов в `.gstproj`, не этап обычной сборки.

В Windows данные находятся в `%LOCALAPPDATA%\GameStatsTracker`:

| Путь | Содержимое |
|---|---|
| `Catalog/` | Подписанный индекс и кэш обложек |
| `Games/<gameId>/<version>/` | Манифест, ресурсы и DLL установленного пакета |
| `Games/<gameId>/current` | Активная версия; `previous` хранит номер резервной версии при обновлении |
| `UserData/<gameId>/manual.json` | Ручные отметки универсальной страницы |
| `MapPreferences/`, `SteamCache/` | Настройки карт и кэш Steam |

## Создание трекера

В отдельном редакторе GST-DevTools создайте проект или откройте `game.gstproj`.
Формат — JSON, версия схемы и SDK — `1`. Идентификаторы объектов стабильны и не
зависят от отображаемых названий. Пример самостоятельного проекта без DLL:

```json
{
  "schemaVersion": 1,
  "sdkVersion": 1,
  "gameId": "island",
  "title": "Остров",
  "edition": "",
  "version": "1.0.0",
  "catalog": {
    "gameId": "island",
    "version": 1,
    "objects": [
      { "kind": "mission", "objectId": "tower", "title": "Открыть маяк", "trackingMode": "manual" },
      { "kind": "item", "objectId": "key", "title": "Ключ от маяка", "trackingMode": "manual" }
    ]
  },
  "sections": [ { "kind": "mission", "title": "Задания" }, { "kind": "item", "title": "Предметы" } ],
  "relationships": [ { "source": "mission:tower", "type": "Требуется", "target": "item:key" } ],
  "completion": [ { "title": "Остров", "groups": [ { "title": "Маяк", "kind": "mission" } ] } ]
}
```

`completion[].groups[]` выбирает все объекты `kind` или только указанные в `objects`
внутренние ID. `required` задаёт необходимое количество, `target` — числовой
порог для `statistic`. `trackingMode: manual` доступен для списков без адаптера.
Для `achievement` задайте `steamAppId` проекта и используйте Steam API name в
`objectId`. Связи описывают навигацию и сами по себе не засчитывают выполнение.

Для автоматического сбора реализуйте `IGamePage`. Укажите `runtime.assembly`
(имя DLL) и `runtime.entryPoint` (полное имя класса). Поместите сборку и её
частные управляемые зависимости в `runtime/`. Общие библиотеки SDK и Avalonia
предоставляет Desktop. Передавайте состояние в `context.States` с ID игры,
версией каталога и идентификатором сессии. При смене сохранения публикуйте
новый снимок. Неизвестные значения передавайте как `Unknown` или `null`.

Необязательные ресурсы рядом с `game.gstproj`: `cover.jpg` (до 2 МиБ),
`achievements.json`, `images/` и `BundledMaps/*.gstmap`. В редакторе карт
**Публикация…** указывает на папку проекта игры. Привязки `.gstmap` проверяются
по ID игры, версии каталога и ключам объектов. Руководство из карты имеет
приоритет над одноимённой записью `achievements.json`.

Для выпуска увеличьте `version` в формате `x.y.z` и укажите `released` в
`Modules/releases.json`. Используйте `Build-Feed.ps1` для каталога поставки.
Для отдельного подготовленного проекта доступен CLI:

```powershell
dotnet run --project tools/GST.Publisher -- pack C:\content\island\game.gstproj artifacts/feed artifacts/local-only.pem
```

## Публикация Desktop и каталога

### Каналы и документы

`-Channel ClosedBeta` (по умолчанию) — закрытый тест. В заголовке и нижней
части боковой панели отображаются общая отметка **CLOSED BETA** и версия,
например `v0.1.0-beta.1`. В дистрибутив входят [условия теста](BETA-TERMS.md).
`-Channel Stable` — открытый выпуск с `LICENSE` (MIT), без условий закрытого
теста и маркировки беты. Канал не зависит от конфигурации Debug/Release и не
меняет список трекеров. `-Version` задаёт базовую версию Desktop в формате
`x.y.z`, `-BetaNumber` — номер тестовой сборки. Версии `.gstgame` независимы.

При первом запуске до загрузки каталога показывается соглашение. В Windows
приложение сохраняет только хеш показанных условий в `%LOCALAPPDATA%\GameStatsTracker`
(`agreement-beta.sha256` или `agreement.sha256`). Изменение текста или удаление
этого файла приводит к повторному показу. Документы встроены в Desktop, доступны
офлайн из меню **О программе** и лежат рядом с EXE. Скрипт публикации также
копирует доступные файлы лицензий и уведомлений из пакетов NuGet в `licenses/`.
Упаковывайте папку поставки целиком. Код открытого проекта и его форки под MIT
не ограничиваются правилами передачи непубличных материалов тестирования.

### Автономная сборка Windows x64

Нужны .NET SDK с поддержкой `net10.0`, доступ к пакетам для `win-x64` при
первой сборке и отдельный закрытый RSA-ключ издателя (PEM, от 2048 бит).
Храните ключ вне папки поставки. Пример из корня репозитория:

```powershell
./Publish-Tracker.ps1 -Standalone -Key D:\keys\publisher-private.pem -Channel ClosedBeta -Version 0.1.0 -BetaNumber 1 -Output artifacts/GST-win-x64
Compress-Archive -Path artifacts/GST-win-x64 -DestinationPath artifacts/GST-win-x64.zip
Get-FileHash artifacts/GST-win-x64.zip -Algorithm SHA256
```

Пример публичного выпуска: `./Publish-Tracker.ps1 -Standalone -Channel Stable -Version 1.0.0 -Key D:\keys\publisher-private.pem -Output artifacts/GST-1.0.0`.

Для каждой публикации выберите новую папку. Скрипт собирает Desktop с .NET
Runtime, исключает `.pdb`, создаёт `publisher.pem` из открытой части ключа и
собирает каталог `feed/` непосредственно в поставку. Отправляйте только ZIP.
Пользователь распаковывает папку целиком, запускает `GameStatsTracker.Desktop.exe`
и нажимает **Установить** на нужной карточке. Установка трекера не требует сети.
Каталог `feed/` рядом с EXE имеет приоритет над `GST_FEED` и `feed.txt`.
Для обновления такой поставки нужен новый архив. Данные пользователя остаются
в `%LOCALAPPDATA%\GameStatsTracker`. Для сетевых функций Steam нужен интернет.

### Desktop с отдельным каталогом

Для локальной проверки Release-сборки после `Build-Feed.ps1`:

```powershell
./Publish-Tracker.ps1 -Feed (Resolve-Path artifacts/release-feed).Path -PublicKey artifacts/publisher.pem -Output artifacts/tracker-local
```

Для распространения подготовьте отдельную пару RSA-ключей издателя (от 2048 бит,
PEM, открытая часть в формате SPKI) и каталог на HTTPS-сервере. Например:

```powershell
./Build-Feed.ps1 -Key D:\keys\publisher-private.pem -Output artifacts/production-feed
./Publish-Tracker.ps1 -Feed https://example.org/gst/games -PublicKey D:\keys\publisher.pem -Output artifacts/release
```

1. Загрузите на сервер содержимое `artifacts/production-feed`: сначала версии
   `.gstgame` и обложки, последним `catalog.json`. Адрес каталога задаётся без
   имени файла. Для тестирования его можно переопределить через `GST_FEED`.
2. Распространяйте только папку публикации Desktop с `feed.txt` и `publisher.pem`.
   Это framework-dependent сборка, ей нужен .NET 10 Runtime. Скрипт ожидает
   новый выходной каталог и проверяет отсутствие пакетов игр и редактора.
3. Закрытый ключ не входит в дистрибутив и не загружается на сервер. Ключ из
   `artifacts/local-only.pem` предназначен только для локальной разработки.

Клиент проверяет RSA-PSS/SHA-256 для каталога и манифеста, размер и SHA-256
загрузки, допустимые пути, хеши файлов и совместимость проекта. Установка идёт
через временную папку. При ошибке запуска новой версии восстанавливается
предыдущая, после успешного запуска резервная копия удаляется. Обновление
загружает полный пакет конкретной игры. Подписанный код выполняется с правами
пользователя приложения; контекст загрузки не является песочницей.

## GST-DevTools и проверки

Редактор, его проверки и расширение диагностики находятся в отдельном репозитории
`../GST-DevTools`. Основной проект, сборка пакетов и тесты трекера работают без него.
Для автономного редактора подготовьте NuGet-пакеты версии из `Directory.Build.props`
редактора и соберите его решение:

```powershell
./Export-Sdk.ps1 -Destination ../GST-DevTools/.packages -Version 1.0.2
dotnet build ../GST-DevTools/GST-DevTools.slnx -c Release
dotnet run --project ../GST-DevTools/GST-DevTools.csproj -c Release --no-build
```

В редакторе карты **«Применить в GameStatsTracker»** сохраняет карту в проект и
устанавливает локальную проверочную версию через штатный установщик. Версии в
`game.gstproj` и `artifacts/feed` остаются прежними. **«Опубликовать обновление»**
увеличивает версию проекта и обновляет подписанный каталог. Для обоих действий
с проектами `Modules/<игра>/Project` нужны готовые DLL модуля в `bin/Release/net10.0`
или `Project/runtime`. Локальные ключи и каталог подготавливает `Build-Feed.ps1`.
Для совместной публикации и установки в локальной среде есть команда
`dotnet tools/GST.Publisher/bin/Release/net10.0/GST.Publisher.dll publish-local Modules/Gta3De/Project/game.gstproj artifacts`.

Проверки из корня GameStatsTracker:

```powershell
dotnet build GameStatsTracker.slnx -c Release
dotnet build Verification.slnx -c Release
dotnet GameStatsTracker.Tests/bin/Release/net10.0/GameStatsTracker.Tests.dll
dotnet Verification/bin/Release/net10.0/GST.Integration.dll
```

Для совместной проверки с исходниками редактора:

```powershell
$editor = (Resolve-Path ../GST-DevTools).Path
dotnet build Verification/GST.Integration.csproj -c Release "-p:TrackerRoot=$PWD" "-p:DevToolsRoot=$editor"
dotnet Verification/bin/Release/net10.0/GST.Integration.dll
```
