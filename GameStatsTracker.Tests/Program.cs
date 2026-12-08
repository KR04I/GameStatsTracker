using System.Buffers.Binary;
using GameStatsTracker.Core.Services;
using GameStatsTracker.Games.Gta3De.Services;

// Dependency-free regression checks. Run: dotnet run --project GameStatsTracker.Tests
string root = Path.GetFullPath(args.FirstOrDefault() ?? ".");
var service = new Gta3DeHiddenPackageService(new SaveFileReader());
int checks = 0;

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

int[] expectedCollected = [3, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 22, 23, 26, 29, 30, 32];
foreach (string path in Directory.GetFiles(Path.Combine(root, "samples"), "*.sav"))
{
    var result = service.ReadSnapshot(path);
    Check(result.Success, result.Error ?? "Read failed");
    bool baseline = !Path.GetFileName(path).StartsWith("E");
    Check(result.CollectedCount == (baseline ? 20 : 0), $"Wrong total: {path}");
    Check(result.TotalCount == 100 && result.Packages.Count == 100, "Wrong catalogue size");
    Check(result.Packages.Select(p => p.Number).SequenceEqual(Enumerable.Range(1, 100)), "Unstable numbering");
    Check(result.Packages.Where(p => p.IsCollected).Select(p => p.Number)
        .SequenceEqual(baseline ? expectedCollected : []), $"Wrong package identities: {path}");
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
    Reject(original.AsSpan(0, length).ToArray(), $"truncated to {length}");
foreach (int offset in new[] { 0, 4, 24, 36, metadata, scripts + 4, pickups - 4, player - 4 })
{
    byte[] bad = (byte[])original.Clone();
    BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(offset), int.MaxValue);
    Reject(bad, $"invalid size/header at {offset}");
}
// The reader must never modify its input, including when parsing fails.
Check(original.SequenceEqual(File.ReadAllBytes(Path.Combine(root, "samples", "E_other_money.sav"))), "Input changed");
Console.WriteLine($"PASS: {checks} checks (7 real samples, 100 individual pickups, relocation, malformed saves).");
