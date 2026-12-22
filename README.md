# GameStatsTracker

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

Первая команда собирает два независимых пакета в `artifacts/feed` и создаёт пару
локальных ключей в `artifacts`. Debug-сборка автоматически находит каталог и
открытый ключ. Чтобы собрать одну игру, укажите `-Games Gta3De` или `-Games BioShock`.
Сборка пакетов не устанавливает их. Для проверки без сети достаточно абсолютного
пути к папке каталога. При недоступности сервера остаются ранее загруженный каталог
и установленные игры.

| Трекер | Постоянный ID | Проект контента |
|---|---|---|
| GTA III — Definitive Edition | `gta3-de` | [game.gstproj](Modules/Gta3De/Project/game.gstproj) |
| BioShock — Legacy Edition | `bioshock-legacy` | [game.gstproj](Modules/BioShock/Project/game.gstproj) |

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

Для выпуска увеличьте `version` в формате `x.y.z`, затем соберите `.gstgame`
через редактор, `Build-Feed.ps1` или CLI для подготовленной папки проекта:

```powershell
dotnet run --project tools/GST.Publisher -- pack C:\content\island\game.gstproj artifacts/feed artifacts/local-only.pem
```

## Публикация Desktop и каталога

Для локальной проверки Release-сборки после `Build-Feed.ps1`:

```powershell
./Publish-Tracker.ps1 -Feed (Resolve-Path artifacts/feed).Path -PublicKey artifacts/publisher.pem -Output artifacts/tracker-local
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
