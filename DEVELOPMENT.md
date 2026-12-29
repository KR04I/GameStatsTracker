# GameStatsTracker: разработка и форматы поставки

[Инструкция для игрока](README.md) · [Сборка установщика и публикация обновлений](RELEASING.md)

Ниже описаны также варианты для разработки и автономной поставки. Для обычного
выпуска с обновлениями укажите версию и ревизию в [Release.props](Release.props)
и запустите `Build-Release.cmd`. Он вызывает `Build-Release.ps1` с каналом Stable.

Официальные сборки бесплатны. Опубликованный оригинальный код распространяется
под [MIT](LICENSE). Права на сторонние библиотеки, шрифты и игровые материалы
определяют их правообладатели. См. [соглашение](USER-AGREEMENT.md),
[конфиденциальность](PRIVACY.md), [название и происхождение сборок](BRANDING.md)
и [сторонние компоненты](THIRD-PARTY-NOTICES.md).

Приложение на .NET 10 и Avalonia 12 для отслеживания прохождения игр. Библиотека
показывает игры из подписанного каталога. Нажмите **Установить** на нужной карточке,
затем **Открыть**. Для установки с диска выберите **Из файла .gstgame**. Кнопка
**Удалить** убирает трекер, но сохраняет личные отметки и настройки карты.

### Папки игры и сохранений

После установки трекера нажмите **Открыть**. Для GTA III DE и BioShock приложение
проверит ранее выбранные папки, путь запущенной игры, сведения Steam в Windows,
библиотеки из `libraryfolders.vdf`, манифесты игр и типовые каталоги на локальных
дисках. Сохранения ищутся отдельно в «Документах» (включая перенаправленные
папки и OneDrive) и в известных подпапках игры. Полного обхода дисков нет.

Если какой-либо путь не найден, вверху страницы развернётся панель настройки.
Укажите путь вручную или нажмите **Обзор…**, затем **Проверить и применить**.
Корень GTA III DE содержит `Gameface/Binaries/Win64/LibertyCity.exe` и данные
в `Gameface/Content/Paks`. Для BioShock нужны `Build/Final/BioshockHD.exe` и
`ContentBaked/pc/ConfigINI.IBF`. Проверка структуры не подтверждает совместимость
конкретной версии игры с Live. Игра при проверке не запускается.

Для перенесённых сохранений выберите папку `Profiles` или отдельный профиль с
`GTA3sf*.sav` для GTA III DE, папку с `.bsb` для BioShock. Вручную выбранная
папка сохранений должна содержать хотя бы одно распознаваемое сохранение.
Если ещё не сохранялись, оставьте поле пустым. Можно пользоваться картами и
доступными данными даже без установки игры. Чтобы сменить папки, разверните
панель или нажмите **Сбросить и найти заново**. Сброс затрагивает только пути.

## Быстрый запуск из исходников (PowerShell)

Из корня репозитория, с установленным .NET SDK с поддержкой `net10.0`:

```powershell
./Build-Feed.ps1 -Development
dotnet run --project GameStatsTracker.Desktop
```

Первая команда собирает все игры в `artifacts/feed`, включая незавершённые,
и создаёт локальные ключи в `artifacts`. Для выборочной сборки укажите
`-Games Gta3De`. Установить трекер можно с карточки игры в приложении.

Без явного `GSTChannel` конфигурация Debug использует **Development**. В заголовке
и боковой панели видны **DEVELOPMENT** и версия с суффиксом `-dev`. Если доступны
сведения Git, в боковой панели видны также ветка и короткий хеш коммита на момент
сборки. Библиотека открывается сразу, документы доступны в **О программе**.

Конфигурация Release по умолчанию использует **Stable** и показывает публичную
версию, например `v0.1.0`. Для запуска оптимизированной сборки с локальным
каталогом разработки явно задайте `dotnet run --project GameStatsTracker.Desktop -c Release -p:GSTChannel=Development`.
Ключ издателя, сетевой адрес и механизм обновления Desktop устанавливаются
при подготовке дистрибутива через `Build-Release.cmd`.

| Трекер | Постоянный ID | Проект контента |
|---|---|---|
| GTA III — Definitive Edition | `gta3-de` | [game.gstproj](Modules/Gta3De/Project/game.gstproj) |
| BioShock - Legacy Edition | `bioshock-legacy` | [game.gstproj](Modules/BioShock/Project/game.gstproj) |

### Статус трекера

В [Modules/releases.json](Modules/releases.json) укажите `status` для каждого модуля.
Статусы действуют при сборке **ClosedBeta и Stable**:

- `released` — `Build-Feed.ps1` собирает модуль и включает подписанный пакет в каталог.
- `testing` — доступен для установки в ClosedBeta. В Stable действуют все ограничения
  `inDevelopment`, включая запрет установки из файла и запуска старых копий.
- `inDevelopment` — Desktop показывает название, издание и отметку **В разработке**.
  Скрипт пропускает сборку модуля и чтение его проекта. В каталоге и папке раздачи
  нет пакета, обложки, карт и DLL этой игры. Приложение блокирует в том числе
  установку из файла, загрузку из старого каталога и открытие ранее установленной
  версии. Данные на диске сохраняются.

Список встроен в приложение и в утилиту публикации. При изменении статуса
пересоберите **и Desktop, и каталог**. Для каждого выпуска выбирайте пустую
папку, чтобы в раздачу не попали старые файлы. При публикации по HTTPS уберите старые
недоступные пакеты и обложки с сервера. Обычный `dotnet build` всего решения
по-прежнему проверяет исходники всех модулей.

Для локальной проверки BioShock статус менять не нужно. Обновите
пакет в каталоге разработки и запустите Desktop:

```powershell
./Build-Feed.ps1 -Development -Games BioShock
dotnet run --project GameStatsTracker.Desktop
```

В Development локальный каталог `artifacts/feed` обновляется по одной игре.
Если его нет, Desktop ищет `artifacts/release-feed`. Переменная `GST_FEED`
имеет приоритет над этими путями. `GST_PUBLIC_KEY` учитывается только в
Development. Каталог разработки не предназначен для распространения.

В публичный каталог входит только GTA III (`released`). BioShock (`inDevelopment`)
можно собирать и устанавливать для локальной проверки в Development.
Для отдельного каталога беты используйте `./Build-Feed.ps1 -Channel ClosedBeta -Key <ключ> -Output <папка>`.
Без указания канала `Build-Feed.ps1` собирает только `released` (Stable).
`Publish-Tracker.ps1 -Standalone` сам передаёт канал сборщику каталога.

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

Для Development и GST-DevTools пути `Catalog/` и `Games/` ниже отсчитываются от этой
папки. В выпусках Desktop они находятся в `Channels/ClosedBeta/` и `Channels/Stable/`
соответственно для беты и стабильной версии. Разные издатели и версии не мешают
установке друг друга. При первом запуске после перехода на отдельные папки
нажмите **Установить** заново. Папку разработки удалять не нужно. `UserData/`,
настройки карт и данные Steam остаются общими.

| Путь | Содержимое |
|---|---|
| `Catalog/` | Подписанный индекс и кэш обложек |
| `Games/<gameId>/<version>/` | Манифест, ресурсы и DLL установленного пакета |
| `Games/<gameId>/current` | Активная версия; `previous` хранит номер резервной версии при обновлении |
| `UserData/<gameId>/manual.json` | Ручные отметки универсальной страницы |
| `UserData/<gameId>/game-folders.json` | Выбранные пользователем папки игры и сохранений |
| `MapPreferences/`, `SteamCache/` | Настройки карт и кэш Steam |

Для версий из установщика внутри папки канала есть дополнительный уровень
`Setup/<ID издателя>/` для `Catalog/`, `Games/` и `Updates/`. Путь к личным
данным одинаков для переносимой и установленной версий.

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

Для поиска установки и сохранений реализуйте на том же классе `IGameFolderProvider`.
В `GameFolderProfile` задайте имена папок, относительные пути к EXE и обязательным
файлам, расположение сохранений, маску и функцию проверки формата файла.
Пример: `GtaModule.FolderProfile`. При запуске используйте `context.Folders.Installation`
и `context.Folders.Saves` (могут быть `null`). `context.GameDirectory` по-прежнему
указывает на каталог подписанного трекера. Старые модули без этого интерфейса
продолжат работать со своим прежним поиском, без панели настройки путей.

Необязательные ресурсы рядом с `game.gstproj`: `cover.jpg` (до 2 МиБ),
`achievements.json`, `images/` и `BundledMaps/*.gstmap`. В редакторе карт
**Публикация…** указывает на папку проекта игры. Привязки `.gstmap` проверяются
по ID игры, версии каталога и ключам объектов. Руководство из карты имеет
приоритет над одноимённой записью `achievements.json`.

Для тегов `achievements.json` поддерживает необязательный словарь, например
`"tags": { "ach27": ["collectible", "grind"] }`. Ключ — идентификатор достижения
Steam, сравнение без учёта регистра в пределах одного AppID. Список допустимых
идентификаторов тегов задаёт `GameStatsTracker.Core/Steam/AchievementTag.cs`.
В `map.json` у каждой записи `achievementGuides` есть необязательный массив
`tags`. Отсутствующее поле наследует теги проекта, `[]` явно отменяет их для карты.
При изменении списка тегов обновите общий SDK и автономный редактор.

Для выпуска увеличьте `version` в формате `x.y.z` и укажите `released` в
`Modules/releases.json`. Используйте `Build-Feed.ps1` для каталога поставки.
Для отдельного подготовленного проекта доступен CLI:

```powershell
dotnet run --project tools/GST.Publisher -- pack C:\content\island\game.gstproj artifacts/feed artifacts/local-only.pem
```

## Публикация Desktop и каталога

### Каналы и документы

`Publish-Tracker.ps1` и `Build-Release.ps1` по умолчанию выбирают `Stable`.
`-Channel ClosedBeta` — закрытый тест. В заголовке и нижней
части боковой панели отображаются общая отметка **CLOSED BETA** и версия,
например `v0.1.0-beta.1`. В дистрибутив входят [условия теста](BETA-TERMS.md).
`-Channel Stable` — открытый выпуск с `LICENSE` (MIT), без условий закрытого
теста и водяного знака. В **О программе** отображается только `v` и номер версии.
Значения для сборки берутся из [Release.props](Release.props). `GSTRevision`
попадает в четвёртое поле версии файла Desktop и в подписанный `desktop.json`.
При одной и той же `GSTVersion` обновление предлагается для большей ревизии.
`-Version` задаёт базовую версию Desktop в формате
`x.y.z`, `-BetaNumber` — номер тестовой сборки. Версии `.gstgame` независимы.

При первом запуске ClosedBeta и Stable до загрузки каталога показывается соглашение. В Windows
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
Для обновления только трекера можно передать тестировщику подписанный тем же
ключом беты `.gstgame` с увеличенной версией из нового `feed/`. Он установит его
через **Из файла .gstgame**. Для изменения статуса `inDevelopment` или обновления
приложения нужен новый архив. Данные пользователя остаются
в `%LOCALAPPDATA%\GameStatsTracker`. Для сетевых функций Steam нужен интернет.

### Переносимая версия с публичным каталогом (без обновлений Desktop)

Соберите каталог и приложение по отдельности. Пример для публичного репозитория:

```powershell
./Build-Feed.ps1 -Key D:\keys\stable-private.pem -Output artifacts/feed-1.0.0
./Publish-Tracker.ps1 -Standalone -Channel Stable -Version 1.0.0 -PublicKey D:\keys\publisher.pem -Feed https://api.github.com/repos/KR04I/GameStatsTracker/releases -Output artifacts/GST-online-1.0.0
```

В этом режиме `-Standalone` включает .NET для Windows x64, а адрес `-Feed` записывается
в `feed.txt`. Папки `feed` рядом с EXE быть не должно. Для переносимой версии
без установщика опубликуйте полный каталог `artifacts/feed-1.0.0` отдельными
вложениями служебного Pre-release `gst-feed-stable-<номер>` в том же репозитории.
Клиент получает каталог и обложки, а пакет — по нажатию **Установить** или
**Обновить**. Переносимая версия не обновляет Desktop. Если в канале уже есть
установка через Setup, публикуйте [полный комплект с desktop.json](RELEASING.md),
чтобы сохранить проверку обновлений для установленных копий.

`Pre-release` в публичном репозитории доступен всем. Для публикации через GitHub
см. [инструкцию владельцу](RELEASING.md).
Не помещайте токен в клиент, `feed.txt` или репозиторий.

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

Подключение OpenCode, проверка предложений и границы доступа описаны в [инструкции по ИИ в редакторе](reports/gst-devtools-ai.md).

Редактор, его проверки и расширение диагностики находятся в отдельном репозитории
`../GST-DevTools`. Основной проект, сборка пакетов и тесты трекера работают без него.
Для автономного редактора подготовьте NuGet-пакеты версии из `Directory.Build.props`
редактора и соберите его решение:

```powershell
./Export-Sdk.ps1 -Destination ../GST-DevTools/.packages -Version 1.0.3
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
