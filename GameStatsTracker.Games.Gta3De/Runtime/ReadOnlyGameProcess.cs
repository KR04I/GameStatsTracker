using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace GameStatsTracker.Games.Gta3De.Runtime;

/// <summary>No write, injection, debug privileges or process suspension API.</summary>
internal sealed class ReadOnlyGameProcess : IDisposable
{
    private readonly SafeProcessHandle _handle;
    private readonly Process _process;
    public int ProcessId => _process.Id;
    public long BaseAddress { get; }
    public int ModuleSize { get; }
    public string ExecutablePath { get; }
    public string SessionId { get; }
    public bool HasExited => _process.HasExited;

    public ReadOnlyGameProcess(Process process)
    {
        _process = process;
        try
        {
            var module = process.MainModule ?? throw new IOException("Нет главного модуля игры.");
            BaseAddress = module.BaseAddress.ToInt64();
            ModuleSize = module.ModuleMemorySize;
            ExecutablePath = module.FileName;
            SessionId = $"{process.Id}:{process.StartTime.ToUniversalTime().Ticks}";
            _handle = OpenProcess(0x0010 | 0x1000, false, process.Id); // VM_READ | QUERY_LIMITED_INFORMATION
            if (_handle.IsInvalid)
            {
                int error = Marshal.GetLastWin32Error();
                _handle.Dispose();
                throw new Win32Exception(error);
            }
        }
        catch { process.Dispose(); throw; }
    }

    public byte[] Read(int rva, int length)
    {
        if (rva < 0 || length < 0 || rva > ModuleSize - length)
            throw new InvalidDataException("Runtime-адрес вне главного модуля.");
        return ReadAt(BaseAddress + rva, length);
    }

    public byte[] ReadPedMatrix(long pointer) => ReadAt(pointer, Gta3DePlayer.MatrixSize);

    private byte[] ReadAt(long address, int length)
    {
        byte[] data = new byte[length];
        if (!ReadProcessMemory(_handle, new IntPtr(address), data, (nuint)length, out nuint read) ||
            read != (nuint)length)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Не удалось полностью прочитать память игры.");
        return data;
    }

    public void Dispose() { _handle.Dispose(); _process.Dispose(); }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadProcessMemory(SafeProcessHandle process, IntPtr address,
        [Out] byte[] buffer, nuint size, out nuint bytesRead);
}
