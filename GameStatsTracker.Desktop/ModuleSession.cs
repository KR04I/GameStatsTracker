using System;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using GameStatsTracker.Packages;
using GameStatsTracker.SDK;

namespace GameStatsTracker.Desktop;

// Only private, signed assemblies are loaded here. Framework, host and SDK types keep their identity.
internal sealed class ModuleSession : IDisposable
{
    private sealed class ModuleLoadContext(InstalledGame game) : AssemblyLoadContext(isCollectible: true)
    {
        public Assembly Read(string name)
        {
            string relative = "runtime/" + name;
            if (!game.Manifest.Files.TryGetValue(relative, out string? hash)) throw new InvalidDataException(relative);
            var bytes = File.ReadAllBytes(Path.Combine(game.Directory, relative));
            if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)) != hash)
                throw new InvalidDataException("Неверная контрольная сумма: " + name);
            return LoadFromStream(new MemoryStream(bytes, writable: false));
        }

        protected override Assembly? Load(AssemblyName name)
        {
            var file = name.Name + ".dll";
            if (!game.Manifest.Files.ContainsKey("runtime/" + file)) return null;
            return Read(file);
        }
    }

    private ModuleLoadContext? _loader;
    public IGamePage Module { get; private set; } = null!;
    public GameContext Context { get; private set; } = null!;

    public ModuleSession(InstalledGame game)
    {
        try
        {
            if (game.Project.Runtime is { } entry)
            {
                _loader = new(game);
                var type = _loader.Read(entry.Assembly).GetType(entry.EntryPoint, true)!;
#if GST_DEVELOPMENT
                // Keep the installed project's identity, content, folders and manifest checks. Only
                // substitute matching first-party entry points compiled into this development build.
                var localType = game.Project.GameId switch
                {
                    var id when id == Games.Gta3De.Services.Gta3DeObjectCatalog.GameId => typeof(ViewModels.GtaModule),
                    var id when id == Games.BioShock.BioShockGame.Id => typeof(Views.BioShockModule),
                    _ => null
                };
                if (localType != null && localType.FullName == type.FullName &&
                    localType.Assembly.GetName().Name == type.Assembly.GetName().Name)
                    type = localType;
#endif
                Module = Activator.CreateInstance(type) as IGamePage ?? throw new InvalidDataException("Модуль не реализует IGamePage.");
            }
            else Module = new Views.CatalogPage(game.Project.GameId);
            if (Module.GameId != game.Project.GameId) throw new InvalidDataException("ID модуля и проекта различаются.");
        }
        catch { Dispose(); throw; }
    }

    public void Start(GameContext context)
    {
        Context = context;
        Module.Start(context);
#if GST_DEVELOPMENT
        if (Module is ViewModels.GtaModule or Views.BioShockModule)
            context.Log($"Development · {Module.GameId}: {Module.GetType().Assembly.Location}");
#endif
        if (Module.Page is null || Module.Steam is null || Module.Steam.AppId != (context.Project.SteamAppId ?? 0))
            throw new InvalidDataException("Страница игры или Steam App ID не соответствуют проекту.");
    }

    public void Dispose()
    {
        try { Module?.Dispose(); }
        finally { _loader?.Unload(); _loader = null; }
    }
}
