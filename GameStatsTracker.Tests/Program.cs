using System.Buffers.Binary;
using GameStatsTracker.Core.Services;
using GameStatsTracker.Games.Gta3De.Services;
using GameStatsTracker.Games.Gta3De.Monitoring;

// Dependency-free regression checks. Run: dotnet run --project GameStatsTracker.Tests
string root = Path.GetFullPath(args.FirstOrDefault(a => !a.StartsWith("--")) ?? ".");
var service = new Gta3DeHiddenPackageService(new SaveFileReader());
var moneyService = new Gta3DeMoneyService(new SaveFileReader());
int checks = 0;
DetailedStatisticsChecks.Run(root, (condition, message) => { checks++; if (!condition) throw new Exception(message); });
if (args.Contains("--render-map"))
{
    MapUiChecks.RenderGameMap(Check);
    return;
}
var expectedMoney = new Dictionary<string, int>
{
    ["A_baseline.sav"] = 656884, ["B_control.sav"] = 656884,
    ["C_money.sav"] = 656898, ["D_money.sav"] = 656926,
    ["D_money_spent.sav"] = 656634, ["E_other_money.sav"] = 1514,
    ["E2_other_money_after.sav"] = 1533, ["F_variable_tail_2540.sav"] = 2540
};

void Check(bool condition, string message)
{
    checks++;
    if (!condition) throw new Exception(message);
}

void Reject(byte[] data, string description)
{
    bool rejected = false;
    try { service.Parse(data, "synthetic", DateTime.UnixEpoch); }
    catch (InvalidDataException) { rejected = true; }
    Check(rejected, $"Invalid save accepted: {description}");
}

void RejectMoney(byte[] data, string description)
{
    bool rejected = false;
    try { moneyService.Parse(data); }
    catch (InvalidDataException) { rejected = true; }
    Check(rejected, $"Invalid money accepted: {description}");
}

int[] expectedCollected = [3, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 22, 23, 26, 29, 30, 32];
foreach (string path in Directory.GetFiles(Path.Combine(root, "samples"), "*.sav"))
{
    var result = service.ReadSnapshot(path);
    Check(result.Success, result.Error ?? "Read failed");
    string name = Path.GetFileName(path);
    int[] collected = name.StartsWith("E") ? [] : name.StartsWith("F") ? [12] : expectedCollected;
    Check(result.CollectedCount == collected.Length, $"Wrong total: {path}");
    Check(result.TotalCount == 100 && result.Packages.Count == 100, "Wrong catalogue size");
    Check(result.Packages.Select(p => p.Number).SequenceEqual(Enumerable.Range(1, 100)), "Unstable numbering");
    Check(result.Packages.Where(p => p.IsCollected).Select(p => p.Number)
        .SequenceEqual(collected), $"Wrong package identities: {path}");
    var money = moneyService.ReadSnapshot(path);
    Check(money.Success && money.Money == expectedMoney[name], $"Wrong wallet: {name}: {money.Money}, {money.Error}");
    Console.WriteLine($"PASS {Path.GetFileName(path)}: {result.CollectedCount}/100");
}

byte[] original = File.ReadAllBytes(Path.Combine(root, "samples", "E_other_money.sav"));
int metadata = 40 + BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(36)) + 118;
int scripts = metadata + 4 + BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(metadata));
int cursor = scripts + 8 + BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(scripts + 4));
int pickups = 0, player = 0;
for (int i = 0; i < 19; i++)
{
    if (i == 6) pickups = cursor + 4;
    if (i == 15) player = cursor + 4;
    cursor += 4 + BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(cursor));
}

// Every individual package, including the last one, must be identified correctly.
for (int number = 1; number <= 100; number++)
{
    byte[] data = (byte[])original.Clone();
    data[pickups + (134 + number) * 28] = 0;
    BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(player + 0x13), 1);
    var result = service.Parse(data, "synthetic", DateTime.UnixEpoch);
    Check(result.CollectedCount == 1 && result.Packages.Single(p => p.IsCollected).Number == number,
        $"Wrong identity after collecting #{number}");
}

// Slot indices are NOT identities: moving a live pickup must not change progress.
byte[] moved = (byte[])original.Clone();
original.AsSpan(pickups + 135 * 28, 28).CopyTo(moved.AsSpan(pickups + 300 * 28));
moved[pickups + 135 * 28] = 0;
Check(service.Parse(moved, "synthetic", DateTime.UnixEpoch).CollectedCount == 0, "Slot-based identity detected");

byte[] all = (byte[])original.Clone();
for (int i = 135; i < 235; i++) all[pickups + i * 28] = 0;
BinaryPrimitives.WriteInt32LittleEndian(all.AsSpan(player + 0x13), 100);
Check(service.Parse(all, "synthetic", DateTime.UnixEpoch).Packages.All(p => p.IsCollected), "100/100 failed");

byte[] inconsistent = (byte[])original.Clone();
inconsistent[pickups + 135 * 28] = 0;
Reject(inconsistent, "counter mismatch");
byte[] unknown = (byte[])original.Clone();
BinaryPrimitives.WriteSingleLittleEndian(unknown.AsSpan(pickups + 135 * 28 + 16), 12345);
Reject(unknown, "unknown coordinates");
byte[] duplicate = (byte[])original.Clone();
original.AsSpan(pickups + 135 * 28, 28).CopyTo(duplicate.AsSpan(pickups + 136 * 28));
Reject(duplicate, "duplicate package");
foreach (int length in new[] { 0, 4, 39, 100, scripts + 4, pickups + 100, original.Length - 2000 })
{
    Reject(original.AsSpan(0, length).ToArray(), $"truncated to {length}");
    RejectMoney(original.AsSpan(0, length).ToArray(), $"truncated to {length}");
}
foreach (int offset in new[] { 0, 4, 24, 36, metadata, scripts + 4, pickups - 4, player - 4 })
{
    byte[] bad = (byte[])original.Clone();
    BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(offset), int.MaxValue);
    Reject(bad, $"invalid size/header at {offset}");
    RejectMoney(bad, $"invalid size/header at {offset}");
}

// HUD is an animated value: a mismatch must not override the actual wallet.
byte[] animatedHud = (byte[])original.Clone();
BinaryPrimitives.WriteInt32LittleEndian(animatedHud.AsSpan(player), 2000);
Check(moneyService.Parse(animatedHud).Money == 2000 && moneyService.Parse(animatedHud).HudMoney == 1514,
    "HUD animation overrode wallet");
foreach (int value in new[] { 0, 1, 999999999, int.MaxValue })
{
    BinaryPrimitives.WriteInt32LittleEndian(animatedHud.AsSpan(player), value);
    Check(moneyService.Parse(animatedHud).Money == value, $"Wallet range: {value}");
}
BinaryPrimitives.WriteInt32LittleEndian(animatedHud.AsSpan(player), -1);
RejectMoney(animatedHud, "negative wallet");

// Changing the tail or growing a preceding block must not change wallet identity.
byte[] longerTail = [.. original, .. new byte[137]];
BinaryPrimitives.WriteInt32LittleEndian(longerTail.AsSpan(longerTail.Length - 2323), 1162167621);
BinaryPrimitives.WriteInt32LittleEndian(longerTail.AsSpan(longerTail.Length - 2308), 1162167621);
Check(moneyService.Parse(longerTail).Money == 1514, "EOF-based fake pair was used");
byte[] shifted = [.. original.AsSpan(0, scripts).ToArray(), .. new byte[17], .. original.AsSpan(scripts).ToArray()];
BinaryPrimitives.WriteInt32LittleEndian(shifted.AsSpan(metadata),
    BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(metadata)) + 17);
var shiftedMoney = moneyService.Parse(shifted);
Check(shiftedMoney.Money == 1514 && shiftedMoney.MoneyOffset == player + 17,
    "Growing METADATA broke block traversal");
Check(service.Parse(shifted, "synthetic", DateTime.UnixEpoch).CollectedCount == 0,
    "Growing METADATA broke pickups");
byte[] badTaggedSize = (byte[])original.Clone();
int tagged = pickups - 4;
for (int i = 6; i < 8; i++) tagged += 4 + BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(tagged));
BinaryPrimitives.WriteInt32LittleEndian(badTaggedSize.AsSpan(tagged + 8), int.MaxValue);
RejectMoney(badTaggedSize, "invalid inner tagged-block size");
Reject(badTaggedSize, "invalid inner tagged-block size");

// CLI monitor uses exactly the same structural parser after every rewrite.
string temporary = Path.Combine(AppContext.BaseDirectory, $"money-regression-{Guid.NewGuid():N}.sav");
try
{
    var monitorReader = new MoneySnapshotReader(new StableSaveReader());
    File.WriteAllBytes(temporary, original);
    var first = await monitorReader.ReadAsync(temporary, CancellationToken.None);
    File.WriteAllBytes(temporary, shifted);
    var second = await monitorReader.ReadAsync(temporary, CancellationToken.None);
    Check(first.Value == 1514 && second.Value == 1514 && second.FirstOffset == first.FirstOffset + 17,
        "CLI failed to relocate PlayerInfo");
    File.WriteAllBytes(temporary, new byte[4096]);
    var invalid = moneyService.ReadSnapshot(temporary);
    Check(!invalid.Success && invalid.Money is null && invalid.Error is not null, "Failed save returned money");
    bool rejected = false;
    try { await monitorReader.ReadAsync(temporary, CancellationToken.None); }
    catch (InvalidDataException) { rejected = true; }
    Check(rejected, "CLI monitor used candidate fallback on an invalid save");
}
finally { File.Delete(temporary); }
// The reader must never modify its input, including when parsing fails.
Check(original.SequenceEqual(File.ReadAllBytes(Path.Combine(root, "samples", "E_other_money.sav"))), "Input changed");
RuntimeChecks.Run(root, Check);
MissionChecks.Run(root, Check);
MapChecks.Run(Check);
MapUiChecks.Run(Check);
AgreementChecks.Run(Check);
GameFolderChecks.Run(root, Check);
AchievementUiChecks.Run(Check);
LocalizationChecks.Run(Check, args.Contains("--translation-model"));
#if GST_INTEGRATION
DevToolsChecks.Run(Check);
#endif
#if GST_PACKAGES
PackageChecks.Run(Check);
#endif
BioShockChecks.Run(Check);
BioShockRuntimeChecks.Run(Check);
if (args.Contains("--bioshock-local")) BioShockChecks.RunLocal(Check);
// Headless UI installs a dispatcher context; asynchronous network/cache checks do not run a UI loop.
SynchronizationContext.SetSynchronizationContext(null);
await SteamChecks.RunAsync(Check);
await SteamCommunityChecks.RunAsync(Check);
await SteamCatalogChecks.RunAsync(Check);
if (args.Contains("--steam-catalog-live")) await SteamCatalogChecks.RunLiveAsync(Check);
if (args.Contains("--steam-live")) await SteamCommunityChecks.RunLiveAsync(Check);
if (args.Contains("--live")) await RuntimeChecks.RunLiveAsync(Check);
if (args.Contains("--bioshock-live")) await BioShockRuntimeChecks.RunLiveAsync(Check);
Console.WriteLine($"PASS: {checks} checks (8 real samples, wallets, CLI reader, save/runtime pickups, maps and headless UI).");
