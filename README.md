# GameStatsTracker / GST-DevTools

Два отдельных desktop-приложения в одном репозитории, .NET 10 + Avalonia:

| Приложение | Solution | Назначение |
|---|---|---|
| **GameStatsTracker** | `GameStatsTracker.slnx` | Игры, внутриигровая статистика, достижения Steam и просмотр готовых карт |
| **GST-DevTools** | `GST-DevTools/GST-DevTools.slnx` | Разработка карт, маркеров, руководств достижений, скриншотов и связей с заданиями |

Приложения не ссылаются друг на друга. Они используют общие библиотеки формата
`GameStatsTracker.Maps.Core`, отображения `GameStatsTracker.Maps.Avalonia`, Core и
каталоги поддерживаемых игр. Поэтому исходники пока находятся в одном репозитории,
но собирать, публиковать и запускать приложения можно раздельно.

```powershell
dotnet build GameStatsTracker.slnx
dotnet build GST-DevTools/GST-DevTools.slnx

dotnet run --project GameStatsTracker.Desktop
dotnet run --project GST-DevTools/GST-DevTools.csproj
```

## Передача контента

1. Создайте или откройте `.gstmap` в GST-DevTools.
2. Укажите игру в левой вкладке **Проект**, настройте категории и маркеры.
3. В меню **Данные** загрузите каталог Steam по App ID (требуется Steam Web API
   Key) либо импортируйте прежний JSON-каталог. Steam-профиль редактору не нужен.
4. Добавьте руководства, скриншоты и связи с заданиями. Нажмите **Применить к карте**
   в окне руководств, затем **Сохранить** в редакторе.
5. **Публикация…** → выберите папку с исполняемым файлом GameStatsTracker.
   Редактор создаст `BundledMaps/<GameId>--<MapId>.gstmap`. Также можно вручную
   положить сохранённый пакет в `BundledMaps` рядом с приложением.
6. Перезапустите GameStatsTracker. Пакет выбирается по GameId, а не по имени файла.

**Пересборка GameStatsTracker для обновления карт не нужна.** Один `.gstmap`
содержит подложки, иконки, описания, скриншоты, руководства и связи с заданиями.
Desktop получает личный статус и время получения из Steam, а не из пакета.
Зелёный — получено, красный — не получено, серый — нет подтверждённых данных.

Для включения карт в будущий дистрибутив можно публиковать в папку проекта
`GameStatsTracker.Desktop`: содержимое `BundledMaps` копируется при сборке/публикации.

## Отдельные дистрибутивы

```powershell
dotnet publish GameStatsTracker.Desktop -c Release -o artifacts/tracker
dotnet publish GST-DevTools/GST-DevTools.csproj -c Release -o artifacts/devtools
```

Это framework-dependent сборки: для запуска нужен соответствующий .NET Runtime.
Для Windows без отдельно установленного .NET используйте `-r win-x64 --self-contained true`.
Распространяйте всю папку публикации, а не один `.exe`.

## Проверки

`Verification.slnx` — отдельное решение интеграционных проверок, не третье приложение:

```powershell
dotnet build Verification.slnx -p:OutputPath=bin/MarkerVerification/
dotnet GameStatsTracker.Tests/bin/MarkerVerification/GameStatsTracker.Tests.dll
```

Подробнее: [редактор и формат](reports/maps-and-editor.md),
[руководства достижений](reports/achievement-guides.md),
[GST-DevTools](GST-DevTools/README.md).
