using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Potato;

// Keeps the game on processors that share one L3 cache while a chart plays. The script, render and driver threads hand each
// frame over several times, which takes longer between two caches. Only for processors made of equal groups.
// Loading keeps all processors. CPU sets, unlike an affinity mask, leave the last word to Windows.
internal static unsafe class CoreGroup
{
    [DllImport("kernel32")] private static extern bool GetSystemCpuSetInformation(byte* sets, int size, out int needed, IntPtr process, uint flags);
    [DllImport("kernel32")] private static extern bool GetProcessDefaultCpuSets(IntPtr process, uint* ids, int count, out int needed);
    [DllImport("kernel32")] private static extern bool SetProcessDefaultCpuSets(IntPtr process, uint* ids, int count);
    [DllImport("kernel32")] private static extern bool GetLogicalProcessorInformationEx(int relation, byte* data, ref int size);

    // Fewer processors than this would crowd the threads of the game and the driver.
    private const int Least = 12, Caches = 2;
    private static readonly IntPtr self = new(-1);
    private static uint[] ids;
    private static bool on;

    internal static void Enter()
    {
        if (on || Application.platform != RuntimePlatform.WindowsPlayer) return;
        ids ??= Find();
        if (ids.Length == 0) return;
        // Someone else's choice stays.
        if (!GetProcessDefaultCpuSets(self, null, 0, out int chosen) || chosen != 0) return;
        fixed (uint* first = ids) on = SetProcessDefaultCpuSets(self, first, ids.Length);
    }

    internal static void Leave()
    {
        if (!on) return;
        on = false;
        SetProcessDefaultCpuSets(self, null, 0);
    }

    private static uint[] Find()
    {
        try { return Equal() ? Pick() : Array.Empty<uint>(); }
        // Older systems do not have these functions.
        catch (EntryPointNotFoundException) { return Array.Empty<uint>(); }
    }

    // Whether all L3 caches have one size. A processor with one larger cache has its own rules in Windows.
    private static bool Equal()
    {
        int size = 0;
        GetLogicalProcessorInformationEx(Caches, null, ref size);
        var data = new byte[size];
        int cache = 0, count = 0;
        fixed (byte* start = data)
        {
            if (size == 0 || !GetLogicalProcessorInformationEx(Caches, start, ref size)) return false;
            for (byte* p = start; p < start + size; p += *(int*)(p + 4))
            {
                if (p[8] != 3) continue;
                if (count++ != 0 && cache != *(int*)(p + 12)) return false;
                cache = *(int*)(p + 12);
            }
        }
        return count > 1;
    }

    private static uint[] Pick()
    {
        var none = Array.Empty<uint>();
        GetSystemCpuSetInformation(null, 0, out int size, self, 0);
        var groups = new SortedDictionary<int, List<uint>>();
        var data = new byte[size];
        int speed = -1;
        fixed (byte* start = data)
        {
            if (size == 0 || !GetSystemCpuSetInformation(start, size, out size, self, 0)) return none;
            for (byte* p = start; p < start + size; p += *(int*)p)
            {
                // Slower cores beside faster ones: Windows places the threads better.
                if (speed >= 0 && speed != p[18]) return none;
                speed = p[18];
                int group = *(ushort*)(p + 12) << 8 | p[16];
                if (!groups.TryGetValue(group, out var list)) groups.Add(group, list = new List<uint>());
                list.Add(*(uint*)(p + 8));
            }
        }
        List<uint> last = null;
        foreach (var list in groups.Values)
        {
            if (list.Count < Least || last != null && last.Count != list.Count) return none;
            last = list;
        }
        // Not the first group: Windows itself keeps the first processors busy.
        return groups.Count > 1 ? last.ToArray() : none;
    }
}
