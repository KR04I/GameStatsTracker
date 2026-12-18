using System.Buffers.Binary;
using System.Text;
using GameStatsTracker.Games.BioShock;
using GameStatsTracker.Games.BioShock.Runtime;
using GameStatsTracker.Core.Statistics;

internal static class BioShockRuntimeChecks
{
    public static void Run(Action<bool, string> check)
    {
        var m = new Memory();
        var reader = new BioShockRuntimeReader(m);
        var zero = reader.Read("test");
        check(zero.Diaries.JournalEntries == 0 && zero.Diaries.CollectedClasses.Count == 0, "BioShock runtime empty journal");
        check(zero.Quests?.ActiveQuest == "LiftQuarantineA" && zero.Quests.Quests["LiftQuarantineA"].Active,
            "BioShock runtime active quest uses mask 2, not nonzero");
        check(zero.Quests!.Quests["GetRadio"].Completed && !zero.Quests.Quests["Inactive"].Active,
            "BioShock runtime completed and inactive masks");
        check(zero.Quests.Quests["LiftQuarantineA"].Hidden == false && zero.Quests.Quests["GetRadio"].Hidden == true &&
            zero.Quests.Quests["Inactive"].Hidden == true, "BioShock Hidden mask 1 independent of Active mask 2");
        m.Journal("Med_At_PickUpRadio", "Med_Cf_WishUWereHere");
        var one = reader.Read("test");
        check(one.Diaries.CollectedClasses.Contains("Med_Cf_WishUWereHere"), "BioShock runtime membership with Played=0");
        m.Journal("Med_At_PickUpRadio", "Med_Cf_WishUWereHere", "Med_Sb_BathroomWall");
        var two = reader.Read("test");
        check(two.Diaries.JournalEntries == 3 && two.Diaries.CollectedClasses.Contains("Med_Sb_BathroomWall"), "BioShock runtime collection without saving");
        m.Journal();
        check(reader.Read("test").Diaries.CollectedClasses.Count == 0, "BioShock runtime rollback is not a union");
        void Reject(Action<Memory> change, string message)
        {
            var fixture = new Memory(); change(fixture);
            bool rejected = false;
            try { new BioShockRuntimeReader(fixture).Read("test"); } catch (InvalidDataException) { rejected = true; }
            check(rejected, message);
        }
        Reject(f => f.Put(f.Player + 0xFC, 0), "BioShock runtime stale world rejected");
        Reject(f => f.Put(f.Player + 0x450, 0), "BioShock runtime stale possession rejected");
        Reject(f => f.Put(f.Player + 0xCC, 0x200), "BioShock runtime deleted pawn rejected");
        Reject(f => f.Put(f.Player + 0xB44, 5000), "BioShock runtime oversized journal rejected");
        Reject(f => f.Put(f.Player + 0xB48, 0xFFFFFFFF), "BioShock runtime invalid capacity rejected");
        Reject(f => f.Put(f.Objects + 4 * f.PlayerIndex, 0), "BioShock runtime unregistered pawn rejected");
        Reject(f => f.ChangingWorld = true, "BioShock runtime mid-read world replacement rejected");
        var badQuest = new Memory(); badQuest.Put(badQuest.Manager + 0x74, badQuest.CompletedQuest);
        var diariesOnly = new BioShockRuntimeReader(badQuest).Read("test");
        check(diariesOnly.Quests is null && diariesOnly.Diaries.JournalEntries == 0, "BioShock invalid active quest preserves diary data");
        var late = new Memory(); late.Put(late.Package + 40, late.NameIndex("1-Medical"));
        check(new BioShockRuntimeReader(late).Read("test").LevelId == "1-Medical", "BioShock runtime level comes from current package");
    }
    public static async Task RunLiveAsync(Action<bool, string> check)
    {
        var monitor = new BioShockRuntimeMonitor();
        var first = monitor.Poll();
        check(first.Running, "BioShock live test requires one running game");
        check(first.Availability == StatisticsAvailability.Loading && first.Progress is null, $"BioShock live first poll: {first.Message}");
        await Task.Delay(100);
        var result = monitor.Poll();
        check(result.Availability == StatisticsAvailability.Ready && result.Progress is not null, $"BioShock live poll: {result.Message}");
        var progress = result.Progress!;
        string config = BioShockProgressCatalog.FindConfiguration()!;
        var catalog = BioShockProgressCatalog.DiaryClasses;
        check(catalog.Count == 122, "BioShock live diary identities are independent of installed localization");
        string original = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(config)!, "..", "..", "Install_Rus", "backup", "ContentBaked", "pc", "Localizedint.lbf"));
        if (File.Exists(original))
        {
            var reference = BioShockDiaryReader.ReadCatalogClasses(File.ReadAllText(original));
            check(reference.Count == 122 && catalog.All(p => reference.TryGetValue(p.Key, out var cls) && cls == p.Value),
                "BioShock embedded class identities match all 122 original localization entries");
        }
        Console.WriteLine($"BioShock LIVE: {progress.LevelId}; journal={progress.Diaries.JournalEntries}; diaries={catalog.Values.Count(progress.Diaries.CollectedClasses.Contains)}; quests={progress.Quests?.Quests.Count}; active={progress.Quests?.ActiveQuest}");
        foreach (var pair in catalog.Where(p => progress.Diaries.CollectedClasses.Contains(p.Value))) Console.WriteLine($"  {pair.Key}: {pair.Value}");
        check(progress.Quests is not null, "BioShock live quest map validated");
        // Report a comparison, not assume that the newest file is the current session.
        var save = BioShockSaveLocator.ReadLatestSave();
        if (save is not null)
        {
            try
            {
            var saved = BioShockDiaryReader.ReadFile(save.Path);
            var savedQuests = BioShockDiaryReader.ReadQuests(BioShockDiaryReader.ReadSaveBytes(save.Path));
            Console.WriteLine($"BioShock newest save comparison (not an authority): journal match={saved.CollectedClasses.SetEquals(progress.Diaries.CollectedClasses)}; quests match={savedQuests.Quests.Count == progress.Quests!.Quests.Count && savedQuests.Quests.All(p => progress.Quests.Quests.TryGetValue(p.Key, out var s) && s == p.Value)}");
            }
            catch (InvalidDataException ex)
            {
                Console.WriteLine($"SKIP optional newest-save comparison: {save.Path}: {ex.Message}");
            }
        }
    }

    private sealed class Memory : IBioShockMemory
    {
        public uint ModuleBase => 0x10000000;
        private readonly Dictionary<uint, byte> _bytes = [];
        private readonly Dictionary<string, uint> _names = [];
        private uint _next = 0x20000000;
        private uint _objectCount;
        private readonly uint _namePointers;
        public uint Objects { get; }
        public uint Player { get; }
        public uint PlayerIndex { get; }
        public uint Package { get; }
        public uint Manager { get; }
        public uint CompletedQuest { get; }
        public bool ChangingWorld { get; set; }
        private uint _engine, _level;
        private int _engineReads;
        private uint Allocate(int size) { uint p = _next; _next += (uint)(size + 16); for (uint i = 0; i < size; i++) _bytes[p + i] = 0; return p; }
        public void Put(uint p, uint value) { byte[] b = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, value); for (uint i = 0; i < 4; i++) _bytes[p + i] = b[i]; }
        public byte[] Read(uint address, int length)
        {
            if (ChangingWorld && address == _engine + 0x118 && ++_engineReads > 1) Put(address, 0);
            byte[] result = new byte[length];
            for (uint i = 0; i < length; i++) if (!_bytes.TryGetValue(address + i, out result[i])) throw new InvalidDataException("Missing synthetic memory");
            return result;
        }
        private void Array(uint p, uint data, uint count, uint capacity) { Put(p, data); Put(p + 4, count); Put(p + 8, capacity); }
        public uint NameIndex(string name)
        {
            if (_names.TryGetValue(name, out uint n)) return n;
            n = (uint)_names.Count; _names.Add(name, n);
            byte[] bytes = Encoding.Unicode.GetBytes(name + '\0'); uint entry = Allocate(16 + bytes.Length);
            for (uint i = 0; i < bytes.Length; i++) _bytes[entry + 16 + i] = bytes[i];
            Put(_namePointers + n * 4, entry); Array(ModuleBase + BioShockRuntimeReader.NamesRva, _namePointers, (uint)_names.Count, 2000);
            return n;
        }
        private readonly Dictionary<string, uint> _classes = [];
        private uint Class(string name)
        {
            if (_classes.TryGetValue(name, out uint p)) return p;
            p = Allocate(256); _classes.Add(name, p); Register(p, name, name == "Class" ? p : Class("Class"), 0); return p;
        }
        private void Register(uint p, string name, uint cls, uint outer)
        {
            uint index = _objectCount++; Put(p + 4, index); Put(p + 40, NameIndex(name)); Put(p + 48, cls); Put(p + 28, outer);
            Put(Objects + index * 4, p); Array(ModuleBase + BioShockRuntimeReader.ObjectsRva, Objects, _objectCount, 2000);
        }
        private uint Object(string name, string cls, uint outer = 0) { uint p = Allocate(4096); Register(p, name, Class(cls), outer); return p; }
        public void Journal(params string[] entries)
        {
            uint data = Allocate(entries.Length * 8);
            for (int i = 0; i < entries.Length; i++) Put(data + (uint)i * 8, Class(entries[i]));
            Array(Player + 0xB40, data, (uint)entries.Length, (uint)entries.Length);
        }
        public Memory()
        {
            _namePointers = Allocate(8000); Objects = Allocate(8000);
            Package = Object("1-Welcome", "Package"); _level = Object("MyLevel", "Level", Package);
            _engine = Object("GameEngine", "GameEngine"); var client = Object("WindowsClient", "WindowsClient");
            var viewport = Object("WindowsViewport", "WindowsViewport"); var controller = Object("ShockPlayerController", "ShockPlayerController", Package);
            Player = Object("ShockPlayer", "ShockPlayer", Package); PlayerIndex = BinaryPrimitives.ReadUInt32LittleEndian(Read(Player + 4, 4));
            Put(ModuleBase + BioShockRuntimeReader.EngineRva, _engine); Put(_engine + 0x4C, client); Put(_engine + 0x118, _level);
            Put(client + 0xCC, viewport); Put(viewport + 0x48, controller); Put(controller + 0x450, Player);
            Put(controller + 0xFC, _level); Put(Player + 0xFC, _level); Put(Player + 0x450, controller);
            Manager = Object("QuestManager", "QuestManager", Package); Put(Player + 0x94C, Manager); Put(Manager + 0x4C, Player);
            var active = Object("LiftQuarantineA", "Quest", Package); CompletedQuest = Object("GetRadio", "Quest", Package);
            var inactive = Object("Inactive", "Quest", Package);
            Put(active + 0x10C, 2); Put(CompletedQuest + 0x104, 2); Put(CompletedQuest + 0x10C, 1); Put(inactive + 0x10C, 1);
            uint map = Allocate(48); uint[] qs = [active, CompletedQuest, inactive];
            for (int i = 0; i < qs.Length; i++) { Put(map + (uint)i * 16 + 4, BinaryPrimitives.ReadUInt32LittleEndian(Read(qs[i] + 40, 4))); Put(map + (uint)i * 16 + 12, qs[i]); }
            Array(Manager + 0x80, map, 3, 3); Put(Manager + 0x74, active); Journal();
        }
    }
}
