using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Kil0bitSystemMonitor.Services
{
    internal static class DxgiAdapters
    {
        internal const uint NvidiaVendorId = 0x10DE;
        internal const uint AmdVendorId = 0x1002;

        internal sealed record Adapter(string Name, uint VendorId, uint LuidLow, int LuidHigh)
        {
            internal string CounterLuid => $"0x{unchecked((uint)LuidHigh):x8}_0x{LuidLow:x8}";
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct AdapterDescription
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string Name;
            public uint VendorId;
            public uint DeviceId;
            public uint SubsystemId;
            public uint Revision;
            public UIntPtr DedicatedVideoMemory;
            public UIntPtr DedicatedSystemMemory;
            public UIntPtr SharedSystemMemory;
            public uint LuidLow;
            public int LuidHigh;
            public uint Flags;
        }

        [DllImport("dxgi.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int CreateDXGIFactory1(in Guid interfaceId, out IntPtr factory);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int EnumerateAdapter(IntPtr factory, uint index, out IntPtr adapter);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int DescribeAdapter(IntPtr adapter, out AdapterDescription description);

        internal static List<Adapter> Enumerate()
        {
            const uint softwareAdapter = 2;
            var adapters = new List<Adapter>();
            var factoryInterface = new Guid("770AAE78-F26F-4DBA-A829-253C83D1B387");
            if (CreateDXGIFactory1(in factoryInterface, out IntPtr factory) < 0) return adapters;

            try
            {
                // IDXGIFactory1::EnumAdapters1 follows the nine inherited DXGI methods.
                var enumerate = GetMethod<EnumerateAdapter>(factory, 12);
                for (uint index = 0; enumerate(factory, index, out IntPtr adapter) >= 0; index++)
                {
                    try
                    {
                        // IDXGIAdapter1::GetDesc1 follows IDXGIAdapter::CheckInterfaceSupport.
                        var describe = GetMethod<DescribeAdapter>(adapter, 10);
                        if (describe(adapter, out var description) >= 0 && (description.Flags & softwareAdapter) == 0)
                            adapters.Add(new Adapter(description.Name.Trim(), description.VendorId, description.LuidLow, description.LuidHigh));
                    }
                    finally { Marshal.Release(adapter); }
                }
            }
            finally { Marshal.Release(factory); }

            return adapters;
        }

        private static T GetMethod<T>(IntPtr instance, int slot) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size));
    }
}
