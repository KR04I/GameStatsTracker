using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using GameStatsTracker.Core.Statistics;

namespace GameStatsTracker.Games.BioShock.Runtime;

public sealed record BioShockRuntimeResult(bool Running, StatisticsAvailability Availability,
    string Message, BioShockRuntimeProgress? Progress);

/// <summary>Requires a stable current-world identity on consecutive polls. No save fallback while running.</summary>
public sealed class BioShockRuntimeMonitor
{
    private string? _candidate;
    private string? _verifiedFile;
    public BioShockRuntimeResult Poll()
    {
        if (!OperatingSystem.IsWindows()) return Failed(false, StatisticsAvailability.Unavailable, "Live-чтение доступно только в Windows.");
        Process[] processes = Process.GetProcessesByName("BioshockHD");
        if (processes.Length != 1)
        {
            foreach (var p in processes) p.Dispose();
            return Failed(processes.Length > 0, StatisticsAvailability.Unavailable,
                processes.Length == 0 ? "Игра не запущена." : "Запущено несколько процессов BioShock.");
        }
        try
        {
            using var memory = new ProcessMemory(processes[0]);
            var info = new FileInfo(memory.Path);
            string fileKey = $"{memory.Path}:{info.Length}:{info.LastWriteTimeUtc.Ticks}:{memory.Session}";
            if (_verifiedFile != fileKey)
            {
                if (memory.Size != BioShockRuntimeReader.ModuleSize) return Failed(true, StatisticsAvailability.Unavailable, "Неподдерживаемый размер модуля BioShock. Live-профиль отключён.");
                using var file = File.OpenRead(memory.Path);
                if (Convert.ToHexString(SHA256.HashData(file)) != BioShockRuntimeReader.ExecutableHash)
                    return Failed(true, StatisticsAvailability.Unavailable, "Неизвестная сборка BioShock. Live-профиль отключён.");
                _verifiedFile = fileKey;
            }
            var progress = new BioShockRuntimeReader(memory).Read(memory.Session);
            if (_candidate != progress.SessionId)
            {
                _candidate = progress.SessionId;
                return new(true, StatisticsAvailability.Loading, "Новая игровая сессия: ожидается повторная проверка текущего мира.", null);
            }
            return new(true, StatisticsAvailability.Ready, "Источник: память текущего игрока · live. Последний файл сохранения не используется.", progress);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or Win32Exception or UnauthorizedAccessException or InvalidOperationException or OverflowException)
        { return Failed(true, StatisticsAvailability.Loading, ex.Message); }
    }
    private BioShockRuntimeResult Failed(bool running, StatisticsAvailability availability, string message)
    { _candidate = null; return new(running, availability, message, null); }

    private sealed class ProcessMemory : IBioShockMemory, IDisposable
    {
        private readonly Process _process;
        private readonly SafeProcessHandle _handle;
        public uint ModuleBase { get; }
        public int Size { get; }
        public string Path { get; }
        public string Session { get; }
        public ProcessMemory(Process process)
        {
            _process = process;
            try
            {
                var module = process.MainModule ?? throw new IOException("Нет главного модуля BioShock.");
                ModuleBase = checked((uint)module.BaseAddress.ToInt64()); Size = module.ModuleMemorySize; Path = module.FileName;
                Session = $"{process.Id}:{process.StartTime.ToUniversalTime().Ticks}";
                _handle = OpenProcess(0x0010 | 0x1000, false, process.Id);
                if (_handle.IsInvalid) { int error = Marshal.GetLastWin32Error(); _handle.Dispose(); throw new Win32Exception(error); }
            }
            catch { process.Dispose(); throw; }
        }
        public byte[] Read(uint address, int length)
        {
            byte[] data = new byte[length];
            if (!ReadProcessMemory(_handle, new IntPtr((long)address), data, (nuint)length, out nuint read) || read != (nuint)length)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Не удалось полностью прочитать память BioShock.");
            return data;
        }
        public void Dispose() { _handle.Dispose(); _process.Dispose(); }
        [DllImport("kernel32.dll", SetLastError = true)] private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ReadProcessMemory(SafeProcessHandle handle, IntPtr address, [Out] byte[] data, nuint length, out nuint read);
    }
}
