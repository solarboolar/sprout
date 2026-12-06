using System.Runtime.InteropServices;
using static Sprout.Windows.Sensors.SensorNative;

namespace Sprout.Windows.Sensors;

/// <summary>One process as Windows reports it. Times are in 100 ns units.</summary>
/// <param name="CreateTime">FILETIME. Together with the PID it identifies a process even after the PID is reused.</param>
/// <param name="ImageName">File name such as <c>chrome.exe</c> (no folder).</param>
/// <param name="CpuTime">Kernel plus user time used since the process started.</param>
/// <param name="PrivateBytes">Committed private memory: Task Manager's "Commit size".</param>
/// <param name="PrivateWorkingSetBytes">Private memory in RAM: Task Manager's "Memory" column.</param>
internal readonly record struct ProcessRow(
    int Pid,
    int ParentPid,
    long CreateTime,
    int SessionId,
    string ImageName,
    long CpuTime,
    long PrivateBytes,
    long WorkingSetBytes,
    long PrivateWorkingSetBytes);

/// <summary>
/// Lists every process with one <c>NtQuerySystemInformation</c> call. No process handles
/// are opened, so it works for all processes without admin and costs about the same
/// however many there are. The buffer and name strings are reused between calls.
/// </summary>
internal sealed unsafe class ProcessTable : IDisposable
{
    private nint _buffer;
    private uint _size = 512 * 1024;
    private Dictionary<(int Pid, long CreateTime), string> _names = new(512);
    private Dictionary<(int Pid, long CreateTime), string> _nextNames = new(512);

    /// <summary>Fills <paramref name="into"/> (cleared first). Returns false if Windows refused the query.</summary>
    public bool Read(List<ProcessRow> into)
    {
        into.Clear();
        if (!Query())
        {
            return false;
        }

        _nextNames.Clear();
        var entry = (SYSTEM_PROCESS_INFORMATION*)_buffer;
        while (true)
        {
            var pid = (int)entry->UniqueProcessId;
            var key = (pid, entry->CreateTime);
            if (!_names.TryGetValue(key, out var name))
            {
                name = entry->ImageName.Buffer != 0 && entry->ImageName.Length > 0
                    ? new string((char*)entry->ImageName.Buffer, 0, entry->ImageName.Length / sizeof(char))
                    : pid == 0 ? "System Idle Process" : "Unknown";
            }

            _nextNames[key] = name;
            into.Add(new ProcessRow(
                pid,
                (int)entry->InheritedFromUniqueProcessId,
                entry->CreateTime,
                (int)entry->SessionId,
                name,
                entry->KernelTime + entry->UserTime,
                (long)entry->PrivatePageCount,
                (long)entry->WorkingSetSize,
                entry->WorkingSetPrivateSize));

            if (entry->NextEntryOffset == 0)
            {
                break;
            }

            entry = (SYSTEM_PROCESS_INFORMATION*)((byte*)entry + entry->NextEntryOffset);
        }

        (_names, _nextNames) = (_nextNames, _names);
        return true;
    }

    private bool Query()
    {
        for (var attempt = 0; attempt < 6; attempt++)
        {
            if (_buffer == 0)
            {
                _buffer = (nint)NativeMemory.Alloc(_size);
            }

            var status = NtQuerySystemInformation(SystemProcessInformation, _buffer, _size, out var needed);
            if (status == 0)
            {
                return true;
            }

            if (status != STATUS_INFO_LENGTH_MISMATCH)
            {
                return false;
            }

            // Processes and threads appear between calls, so ask for more than "needed".
            NativeMemory.Free((void*)_buffer);
            _buffer = 0;
            _size = Math.Max(needed, _size) + 128 * 1024;
        }

        return false;
    }

    public void Dispose()
    {
        if (_buffer != 0)
        {
            NativeMemory.Free((void*)_buffer);
            _buffer = 0;
        }
    }
}
